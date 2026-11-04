using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using System.Linq;
using PCExpansion.Presentation.Manual;

namespace PCExpansion;

/// <summary>Driver-owned native book, page rendering and borrowed font/icon references.</summary>
internal sealed class ComputerManualView
{
    private const string RootName = "PCREPAIR_ComputerManual";
    private readonly WorkroomDriver driver;
    private MultiPageUIManager? owner;
    private GameObject? book;
    private int revision = -1;
    private bool renderedEnglish, subscribed, releasing;
    private readonly Dictionary<string, Sprite> MaterialSprites = new(StringComparer.Ordinal);
    private readonly List<GameObject> owned = new();
    private GameObject? observedBook;
    private bool observedTitle, observedArrow;

    internal ComputerManualView(WorkroomDriver driver) { this.driver = driver; }

    internal void Open()
    {
        if (!ReferenceEquals(WorkroomDriver.Current, driver)) return;
        try
        {
            if (releasing) Clear();
            var manager = MultiPageUIManager.Instance;
            if (manager == null) return;
            var index = Ensure(manager);
            if (index >= 0) manager.OpenUI(index);
        }
        catch (Exception ex)
        {
            Core.Log?.Warning("打开电脑装机交易手册失败：" + ex.Message);
        }
    }

    private void Subscribe()
    {
        if (subscribed) return;
        ComputerManualPages.PagesChanged += RefreshLanguage;
        LanguageText.LanguageChanged += RefreshLanguage;
        subscribed = true;
    }

    internal void SessionLeaving() => Clear();
    internal void Release() => Clear();

    private void Clear()
    {
        releasing = true;
        if (subscribed)
        {
            ComputerManualPages.PagesChanged -= RefreshLanguage;
            LanguageText.LanguageChanged -= RefreshLanguage;
            subscribed = false;
        }
        MaterialSprites.Clear();
        observedBook = null; observedTitle = observedArrow = false;
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("manual.detach", DetachBook);
        foreach (var node in owned.ToArray())
            cleanup.Run("manual.root", () => Retire(node));
        cleanup.ThrowIfFailed();
        owner = null; book = null; revision = -1;
        releasing = false;
    }

    private void DetachBook()
    {
        if (ReferenceEquals(owner, null) || ReferenceEquals(book, null) || owner.books == null) return;
        var index = owner.books.FindIndex(value => ReferenceEquals(value, book));
        if (index < 0) return;
        var current = ComputerManualNative.Book(owner);
        // Removing our entry preserves the selected identity of every vanilla book.
        if (current == index)
        {
            if (OwnedUiCleanup.IsAlive(owner.panel)) owner.panel.SetActive(false);
            ComputerManualNative.Book(owner) = 0;
            ComputerManualNative.Page(owner) = 0;
        }
        else if (current > index) ComputerManualNative.Book(owner) = current - 1;
        owner.books.RemoveAt(index);
    }

    private GameObject Own(GameObject node)
    {
        owned.Add(node);
        return node;
    }

    private void Forget(GameObject node)
    {
        var index = owned.FindIndex(value => ReferenceEquals(value, node));
        if (index >= 0) owned.RemoveAt(index);
    }

    private void Retire(GameObject node)
    {
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("manual.hide", () => { if (OwnedUiCleanup.IsAlive(node)) node.SetActive(false); });
        cleanup.Run("manual.destroy", () =>
        {
            if (OwnedUiCleanup.IsAlive(node)) UnityEngine.Object.Destroy(node);
            Forget(node);
        });
        cleanup.ThrowIfFailed();
    }

    private bool Same(MultiPageUIManager manager) =>
        owner != null && manager != null && ReferenceEquals(owner, manager);

    private int FindIndex(MultiPageUIManager manager)
    {
        if (!Same(manager) || book == null || manager.books == null) return -1;
        for (var i = 0; i < manager.books.Count; i++)
            if (manager.books[i] != null && ReferenceEquals(manager.books[i], book)) return i;
        return -1;
    }

    private int Ensure(MultiPageUIManager manager)
    {

        try { return EnsureCore(manager); }
        catch (Exception ex)
        {
            Core.Log?.Warning("电脑手册管理器尚未就绪：" + ex.Message);
            return -1;
        }

    }

    private int EnsureCore(MultiPageUIManager manager)
    {
        if (manager == null || manager.panel == null || manager.books == null) return -1;
        if (Same(manager) && book is { } cachedBook)
        {
            var cachedReference = cachedBook;
            if (cachedBook == null)
            {
                // Unity 原生对象已销毁但托管包装仍存在，移除自己的死条目再重建。
                for (var dead = manager.books.Count - 1; dead >= 0; dead--)
                    if (!ReferenceEquals(manager.books[dead], null) && ReferenceEquals(manager.books[dead], cachedReference))
                        manager.books.RemoveAt(dead);
                Retire(cachedReference);
                book = null;
            }
        }
        var index = FindIndex(manager);
        var languageRevision = ComputerManualPages.Revision * 2 + (ComputerManualPages.UseEnglish ? 1 : 0);
        if (index >= 0 && revision == languageRevision) return index;
        if (!Same(manager))
        {
            Clear();
            Subscribe();
            owner = manager;
        }
        var active = index >= 0 && book != null && book.activeSelf && manager.panel.activeSelf;
        var page = Math.Clamp(ComputerManualNative.Page(manager), 0, ComputerManualPages.PageCount - 1);
        var english = ComputerManualPages.UseEnglish;
        GameObject? replacement = null;
        try
        {
            try { replacement = BuildBook(manager, english); }
            catch (Exception ex) when (english)
            {
                Core.Log?.Warning("电脑手册英文排版无法创建，整本回退中文：" + ex.Message);
                english = false;
                replacement = BuildBook(manager, false);
            }
            var previous = book;
            if (index >= 0) manager.books[index] = replacement;
            else
            {
                manager.books.Add(replacement);
                index = manager.books.Count - 1;
            }
            book = replacement;
            renderedEnglish = english;
            revision = languageRevision;
            replacement = null;
            if (!ReferenceEquals(previous, null)) Retire(previous);
            if (active)
            {
                book.SetActive(true);
                ComputerManualNative.Book(manager) = index;
                ComputerManualNative.Page(manager) = page;
                ComputerManualNative.Show(manager, page);
                ComputerManualNative.UpdateButtons(manager);
            }
            return index;
        }
        catch (Exception ex)
        {
            if (!ReferenceEquals(replacement, null)) Retire(replacement);
            Core.Log?.Warning("注册电脑手册页面失败：" + ex.Message);
            return -1;
        }
    }

    private GameObject BuildBook(MultiPageUIManager manager, bool english)
    {
        // Clone the vanilla book/page transforms, keeping the native header art.
        // Its first page is a 566x232 header, not the shared 628x804 paper.
        var original = FindBookTemplate(manager);
        var pageTemplate = original.transform.GetChild(0).gameObject;
        var chinese = english ? null : ChineseComputerManual.Content;
        var font = english ? FindFontTemplate(manager) : null;
        var chineseFont = english ? null : PrepareFont(chinese!);
        var paper = manager.panel.GetComponent<RectTransform>();
        if (paper == null || paper.rect.width <= 0 || paper.rect.height <= 0)
            throw new InvalidOperationException("原版手册纸张尚未就绪。");
        var root = Own(UnityEngine.Object.Instantiate(original, original.transform.parent));
        try
        {
            root.name = RootName;
            root.SetActive(false);
            root.transform.SetAsFirstSibling();
            ClearChildren(root.transform);
            for (var i = 0; i < ComputerManualPages.PageCount; i++)
            {
                var page = UnityEngine.Object.Instantiate(pageTemplate, root.transform);
                page.name = "Page" + (i + 1);
                page.SetActive(false);
                var rect = page.GetComponent<RectTransform>();
                if (rect == null || rect.rect.width <= 0 || rect.rect.height <= 0)
                    throw new InvalidOperationException("原版手册页面模板尺寸无效。");
                // Detaching before deferred Destroy keeps the native direct child count exact.
                // Destroy descendant LocBind components with their old content, never clone them into new labels.
                ClearChildren(rect);
                var decoration = page.GetComponent<Image>();
                if (decoration != null)
                {
                    if (decoration.sprite == null || !decoration.sprite.name.StartsWith("guide_logo", StringComparison.Ordinal))
                        throw new InvalidOperationException("原版燃料手册页顶装饰不匹配。");
                    decoration.raycastTarget = false;
                }
                var area = CreatePaperArea(rect, paper);
                if (english) BuildEnglishPage(area.gameObject, font!, ComputerManualPages.EnglishPage(i));
                else BuildChinesePage(area, chineseFont!, chinese!, i);
            }
            if (root.transform.childCount != ComputerManualPages.PageCount)
                throw new InvalidOperationException("电脑手册直属页面数量无效。");
            return root;
        }
        catch { Retire(root); throw; }
    }

    private GameObject FindBookTemplate(MultiPageUIManager manager)
    {
        foreach (var original in manager.books)
            if (original != null && original.name == "BookFuel" && original.transform.childCount > 0) return original;
        throw new InvalidOperationException("原版燃料手册页面模板尚未就绪。");
    }

    private void ClearChildren(Transform parent)
    {
        for (var i = parent.childCount - 1; i >= 0; i--)
        {
            var child = parent.GetChild(i);
            var node = Own(child.gameObject);
            node.SetActive(false);
            child.SetParent(null, false);
            Retire(node);
        }
    }

    private RectTransform CreatePaperArea(RectTransform page, RectTransform paper)
    {
        var topLeft = page.InverseTransformPoint(paper.TransformPoint(new Vector3(paper.rect.xMin, paper.rect.yMax, 0)));
        var bottomRight = page.InverseTransformPoint(paper.TransformPoint(new Vector3(paper.rect.xMax, paper.rect.yMin, 0)));
        var node = NewRect("PaperContent", page, new Vector2(bottomRight.x - topLeft.x, topLeft.y - bottomRight.y), Vector2.zero);
        var area = node.GetComponent<RectTransform>();
        area.anchorMin = area.anchorMax = area.pivot = new Vector2(0, 1);
        area.anchoredPosition = new Vector2(topLeft.x - page.rect.xMin, topLeft.y - page.rect.yMax);
        if (area.rect.width <= 0 || area.rect.height <= 0)
            throw new InvalidOperationException("原版手册纸张坐标映射失败。");
        return area;
    }

    private void BuildChinesePage(RectTransform area, TMP_FontAsset font, ComputerManualPresentation.Document content, int index)
    {
        var page = content.Pages[index];
        var title = ComputerManualPresentation.ChineseTitle;
        NativeText(area, font, "Title", content.Title, title.X, title.Y, title.Width, title.Height, title.FontSize, title.Style, title.Center);
        var heading = ComputerManualPresentation.ChineseHeading;
        NativeText(area, font, "Heading", page.Heading, heading.X, heading.Y, heading.Width, heading.Height, heading.FontSize, heading.Style, heading.Center);
        if (page.Heading.StartsWith("维修与单次回收", StringComparison.Ordinal)) RecipeTableRules(area, page);
        for (var i = 0; i < page.Elements.Length; i++)
        {
            var element = page.Elements[i];
            var name = "Element" + (i + 1);
            if (element.IsIcon)
            {
                var sprite = ResolveChineseIcon(element.Id);
                if (sprite == null) throw new InvalidOperationException("中文手册配图无法加载：" + element.Id);
                var node = NewRect(name, area, Vector2.zero, Vector2.zero);
                var rect = node.GetComponent<RectTransform>();
                Place(rect, area, element.X, element.Y, element.Width, element.Height);
                // preserveAspect uses the pivot when centering narrow sprites inside the box.
                rect.pivot = new Vector2(.5f, .5f);
                rect.anchoredPosition = new Vector2((element.X + element.Width / 2) * area.rect.width,
                    -(element.Y + element.Height / 2) * area.rect.height);
                var image = Add<Image>(node);
                image.sprite = sprite;
                image.color = Color.white;
                image.preserveAspect = true;
                image.raycastTarget = false;
            }
            else NativeText(area, font, name, element.Text, element.X, element.Y, element.Width, element.Height,
                element.FontSize, element.Style, element.Center);
        }
    }

    private void RecipeTableRules(RectTransform area, ComputerManualPresentation.Page page)
    {
        // The recipe may span multiple pages after enlarging its text.
        for (var i = 0; i < page.Elements.Length - 1; i++)
        {
            var node = NewRect("TableRule" + (i + 1), area, Vector2.zero, Vector2.zero);
            var frame = ComputerManualPresentation.TableRule(page.Elements[i].Y, page.Elements[i].Height);
            Place(node.GetComponent<RectTransform>(), area, frame.X, frame.Y, frame.Width, frame.Height);
            var rule = Add<Image>(node);
            rule.color = new Color(.51f, .53f, .49f, .6f);
            rule.raycastTarget = false;
        }
    }

    private Sprite? ResolveChineseIcon(string id)
    {
        var materialId = ChineseComputerManual.VanillaItemId(id);
        if (materialId == null)
            return ItemSprites.Get(ComponentCatalog.Find(id)!.SpriteKey);
        if (MaterialSprites.TryGetValue(id, out var cached) && cached != null) return cached;
        // Native item factory supplies the correct atlas. This transient unowned data
        // template never enters a store/inventory or invokes an activation callback.
        var item = DirectoryMaster.Item(materialId, false);
        var sprite = ComputerManualNative.Sprite(item as GameItemElement);
        if (sprite != null) MaterialSprites[id] = sprite;
        return sprite;
    }

    private void NativeText(RectTransform area, TMP_FontAsset font, string name, string value,
        float x, float y, float width, float height, float fontSize, string style, bool center)
    {
        var node = NewRect(name, area, Vector2.zero, Vector2.zero);
        var text = Add<TextMeshProUGUI>(node);
        Place(text.rectTransform, area, x, y, width, height);
        text.font = font;
        text.fontSharedMaterial = font.material;
        text.fontSize = ComputerManualPresentation.ChineseFontSize(fontSize, area.rect.width);
        text.fontStyle = FontStyles.Bold;
        var ink = ComputerManualPresentation.Ink(style);
        text.color = new Color(ink.R, ink.G, ink.B, ink.A);
        text.enableWordWrapping = style != "arrow";
        text.enableAutoSizing = false;
        text.margin = Vector4.zero;
        text.richText = false;
        text.alignment = center ? TextAlignmentOptions.Top : TextAlignmentOptions.TopLeft;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;
        text.text = value;
        var size = text.rectTransform.rect.size;
        var preferred = text.GetPreferredValues(value, size.x, float.PositiveInfinity);
        if (preferred.y > size.y + 1 || preferred.x > size.x + 1)
            throw new InvalidOperationException("中文手册固定字号文字超出元素边界：" + name + "，" + value);
    }

    private void Place(RectTransform rect, RectTransform area, float x, float y, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        var frame = ComputerManualPresentation.NormalizedFrame(x, y, width, height, area.rect.width, area.rect.height);
        rect.anchoredPosition = new Vector2(frame.X, frame.Y);
        rect.sizeDelta = new Vector2(frame.Width, frame.Height);
    }

    private TextMeshProUGUI FindFontTemplate(MultiPageUIManager manager)
    {
        foreach (var originalBook in manager.books)
        {
            if (originalBook == null || originalBook.name == RootName) continue;
            foreach (var text in originalBook.GetComponentsInChildren<TextMeshProUGUI>(true))
                if (text != null && text.font != null && text.text.Length > 50) return text;
        }
        if (manager.pageNumberText != null && manager.pageNumberText.font != null) return manager.pageNumberText;
        throw new InvalidOperationException("原版手册字体尚未就绪。");
    }

    private void BuildEnglishPage(GameObject page, TextMeshProUGUI template, ComputerManualPresentation.EnglishPage content)
    {
        var frame = ComputerManualPresentation.EnglishArea;
        var area = NewRect("Content", page.transform, new Vector2(frame.Width, frame.Height), new Vector2(frame.X, frame.Y));
        var title = ComputerManualPresentation.EnglishTitle;
        Text(area.transform, "Title", template, content.Title,
            new Vector2(title.Bounds.Width, title.Bounds.Height), new Vector2(title.Bounds.X, title.Bounds.Y),
            title.Minimum, title.Maximum, title.Center);
        var body = ComputerManualPresentation.EnglishBody(content.Illustrations.Length > 0);
        Text(area.transform, "Body", template, content.Body,
            new Vector2(body.Bounds.Width, body.Bounds.Height), new Vector2(body.Bounds.X, body.Bounds.Y),
            body.Minimum, body.Maximum, body.Center);
        for (var i = 0; i < content.Illustrations.Length; i++)
        {
            var id = content.Illustrations[i];
            var spriteKey = ComponentCatalog.Find(id)!.SpriteKey;
            var sprite = ItemSprites.Get(spriteKey);
            if (sprite == null) throw new InvalidOperationException("手册配图缺失：" + id);
            var iconFrame = ComputerManualPresentation.EnglishIllustration(i, content.Illustrations.Length);
            var icon = NewRect("Illustration" + (i + 1), area.transform,
                new Vector2(iconFrame.Width, iconFrame.Height), new Vector2(iconFrame.X, iconFrame.Y));
            var image = Add<Image>(icon);
            image.sprite = sprite;
            image.preserveAspect = true;
            image.raycastTarget = false;
        }
    }

    private void Text(Transform parent, string name, TextMeshProUGUI template, string value,
        Vector2 size, Vector2 position, float minSize, float maxSize, bool title)
    {
        // 新建真实 TMP 组件，只复制字体资源，避免克隆原版本地化绑定覆盖正文。
        var node = NewRect(name, parent, size, position);
        var text = Add<TextMeshProUGUI>(node);
        text.font = template.font;
        text.fontSharedMaterial = template.fontSharedMaterial;
        text.fontStyle = FontStyles.Bold;
        text.color = template.color;
        text.enableWordWrapping = true;
        text.enableAutoSizing = true;
        text.fontSize = maxSize;
        text.fontSizeMin = minSize;
        text.fontSizeMax = maxSize;
        text.richText = false;
        text.alignment = title ? TextAlignmentOptions.Center : TextAlignmentOptions.TopLeft;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;
        text.text = value;
        // 准备阶段以固定宽度测量最小字号，无法容纳时整本中文回退，避免静默裁字。
        text.enableAutoSizing = false;
        text.fontSize = minSize;
        if (text.GetPreferredValues(value, size.x, float.PositiveInfinity).y > size.y + 1)
            throw new InvalidOperationException("手册正文超出页面：" + name);
        text.enableAutoSizing = true;
        text.fontSize = maxSize;
    }

    private T Add<T>(GameObject node) where T : Component => node.AddComponent<T>();

    private GameObject NewRect(string name, Transform parent, Vector2 size, Vector2 position)
    {
        var node = Own(new GameObject(name));
        try
        {
            var rect = Add<RectTransform>(node);
            rect.SetParent(parent, false);
            Forget(node); // The owned root now holds this descendant.
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = size;
            rect.anchoredPosition = position;
            rect.localScale = Vector3.one;
            return node;
        }
        catch { Retire(node); throw; }
    }

    private void RefreshLanguage()
    {
        // An unopened/closed manual needs no Unity objects or font/icon work.
        // Open will compare the current page revision before calling native OpenUI;
        // never append a placeholder, since native Reset/ShowPage need real pages.
        if (releasing || !ReferenceEquals(WorkroomDriver.Current, driver) || owner == null || owner.panel == null || !owner.panel.activeSelf || book == null || !book.activeSelf)
            return;
        var index = FindIndex(owner);
        if (index < 0 || ComputerManualNative.Book(owner) != index) return;
        Ensure(owner);
    }

    internal void PageShown(MultiPageUIManager manager)
    {
        if (releasing || !ReferenceEquals(WorkroomDriver.Current, driver) ||
            manager.pageNumberText == null || FindIndex(manager) != ComputerManualNative.Book(manager) ||
            book == null || !book.activeSelf) return;
        if (!renderedEnglish)
        {
            ObserveVisiblePage(book, ComputerManualNative.Page(manager));
            return;
        }
        manager.pageNumberText.text = LanguageText.Get("manual.page.indicator", ComputerManualNative.Page(manager) + 1, ComputerManualPages.PageCount);
    }

    private static TMP_FontAsset PrepareFont(ComputerManualPresentation.Document content)
    {
        var loader = FontLoader.Instance;
        var font = loader == null ? null : loader.simplifiedChineseFont;
        if (font == null) throw new InvalidOperationException("原版简体中文手册字体尚未就绪。");

        var characters = new HashSet<char>();
        AddCharacters(characters, content.Title);
        foreach (var page in content.Pages)
        {
            AddCharacters(characters, page.Heading);
            foreach (var element in page.Elements)
                if (!element.IsIcon) AddCharacters(characters, element.Text);
        }
        var ordered = new List<char>(characters);
        ordered.Sort();
        var required = new string(ordered.ToArray());
        var before = Missing(font, required);
        // The real Chinese asset is dynamic; its source font supplies the glyphs
        // absent from the saved atlas, including arrows and several Chinese words.
        if (before.Count > 0) font.TryAddCharacters(required, out string _, true);
        var missing = Missing(font, required);
        if (missing.Count > 0)
            throw new InvalidOperationException("中文手册字体补字失败：" + Codepoints(missing));
        var material = font.material;
        if (material == null || material.mainTexture == null)
            throw new InvalidOperationException("原版简体中文手册字体图集材质尚未就绪。");
        Core.Debug("[电脑手册字体] 字体=" + font.name + "，材质=" + material.name +
            "，图集=" + material.mainTexture.name + "，模式=" + font.atlasPopulationMode +
            "，所需字符=" + required.Length + "，补字前缺字=" + before.Count + "，添加后缺字=0。");
        return font;
    }

    private static void AddCharacters(HashSet<char> characters, string value)
    {
        foreach (var character in value)
            if (!char.IsWhiteSpace(character)) characters.Add(character);
    }

    private static List<char> Missing(TMP_FontAsset font, string required)
    {
        var missing = new List<char>();
        foreach (var character in required)
            // Verify this asset after the batch addition; do not mask a failure
            // with another font or mutate global fallback tables.
            if (!font.HasCharacter(character, false, false)) missing.Add(character);
        return missing;
    }

    private static string Codepoints(List<char> characters)
    {
        var codes = new List<string>();
        foreach (var character in characters) codes.Add("U+" + ((int)character).ToString("X4"));
        return string.Join(",", codes);
    }

    private void ObserveVisiblePage(GameObject book, int pageIndex)
    {
        try
        {
            if (book == null || !book.activeInHierarchy || pageIndex < 0 || pageIndex >= book.transform.childCount) return;
            if (!ReferenceEquals(observedBook, book))
            {
                observedBook = book;
                observedTitle = observedArrow = false;
            }
            if (observedTitle && observedArrow) return;
            var page = book.transform.GetChild(pageIndex).gameObject;
            foreach (var text in page.GetComponentsInChildren<TextMeshProUGUI>(false))
            {
                var title = !observedTitle && text.gameObject.name == "Title";
                var arrow = !observedArrow && text.text.Contains('→');
                if (!title && !arrow) continue;
                text.ForceMeshUpdate(false, true);
                var info = text.textInfo;
                var visibleChinese = 0;
                var visibleArrows = 0;
                string glyphFont = "无", glyphMaterial = "无", glyphAtlas = "无";
                for (var i = 0; info != null && i < info.characterCount; i++)
                {
                    var character = info.characterInfo[i];
                    if (!character.isVisible) continue;
                    if (character.character >= '\u4e00' && character.character <= '\u9fff') visibleChinese++;
                    if (character.character == '→') visibleArrows++;
                    if (glyphFont != "无") continue;
                    glyphFont = character.fontAsset == null ? "无" : character.fontAsset.name;
                    var material = character.material;
                    glyphMaterial = material == null ? "无" : material.name;
                    glyphAtlas = material == null || material.mainTexture == null ? "无" : material.mainTexture.name;
                }
                Core.Debug("[电脑手册字形] 页=" + (pageIndex + 1) + "，元素=" + text.gameObject.name +
                    "，可见中文字形=" + visibleChinese + "，可见箭头=" + visibleArrows +
                    "，实际字形字体=" + glyphFont + "，材质=" + glyphMaterial + "，图集=" + glyphAtlas + "。");
                if (title) observedTitle = true;
                if (arrow) observedArrow = true;
            }
        }
        catch (Exception ex)
        {
            // A diagnostic must never interrupt the native reader's page switch.
            observedTitle = observedArrow = true;
            Core.Log?.Warning("电脑手册显示自检暂不可用：" + ex.Message);
        }
    }
}
