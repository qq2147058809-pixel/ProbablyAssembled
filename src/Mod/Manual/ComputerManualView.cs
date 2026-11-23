using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using System.Linq;
using PCExpansion.Presentation.Manual;

namespace PCExpansion;

/// <summary>Driver-owned native book, page rendering and borrowed font/icon references.</summary>
internal sealed partial class ComputerManualView
{
    private const string RootName = "PCREPAIR_ComputerManual";
    private readonly WorkroomDriver driver;
    private MultiPageUIManager? owner;
    private GameObject? book;
    private string edition = HandbookIds.Assembly;
    private string? renderedEdition, renderedLocale;
    private bool renderedEnglish, subscribed, releasing;
    private readonly Dictionary<string, Sprite> MaterialSprites = new(StringComparer.Ordinal);
    private readonly List<GameObject> owned = new();

    internal ComputerManualView(WorkroomDriver driver) { this.driver = driver; }

    internal bool Open(string id)
    {
        if (!ReferenceEquals(WorkroomDriver.Current, driver)) return false;
        if (releasing) Clear();
        edition = id;
        var manager = MultiPageUIManager.Instance;
        if (manager == null) return false;
        var index = Ensure(manager);
        if (index < 0) return false;
        manager.OpenUI(index);
        return true;
    }

    private void Subscribe()
    {
        if (subscribed) return;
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
            LanguageText.LanguageChanged -= RefreshLanguage;
            subscribed = false;
        }
        MaterialSprites.Clear();
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("manual.detach", DetachBook);
        foreach (var node in owned.ToArray())
            cleanup.Run("manual.root", () => Retire(node));
        cleanup.ThrowIfFailed();
        owner = null; book = null; renderedEdition = renderedLocale = null;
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
            ComputerManualNative.SetBook(owner, 0);
            ComputerManualNative.SetPage(owner, 0);
        }
        else if (current > index) ComputerManualNative.SetBook(owner, current - 1);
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
        var locale = LanguageText.LocaleCode;
        if (index >= 0 && renderedEdition == edition && renderedLocale == locale) return index;
        if (!Same(manager))
        {
            Clear();
            Subscribe();
            owner = manager;
        }
        var active = renderedEdition == edition && index >= 0 && book != null && book.activeSelf && manager.panel.activeSelf;
        var page = ComputerManualNative.Page(manager);
        var english = !LanguageText.IsChinese;
        GameObject? replacement = null;
        try
        {
            replacement = BuildBook(manager, english);
            var previous = book;
            if (index >= 0) manager.books[index] = replacement;
            else
            {
                manager.books.Add(replacement);
                index = manager.books.Count - 1;
            }
            book = replacement;
            renderedEnglish = english;
            renderedEdition = edition;
            renderedLocale = locale;
            replacement = null;
            if (!ReferenceEquals(previous, null)) Retire(previous);
            if (active)
            {
                page = Math.Clamp(page, 0, book.transform.childCount - 1);
                book.SetActive(true);
                ComputerManualNative.SetBook(manager, index);
                ComputerManualNative.SetPage(manager, page);
                ComputerManualNative.Show(manager, page);
                ComputerManualNative.UpdateButtons(manager);
            }
            return index;
        }
        catch
        {
            if (!ReferenceEquals(replacement, null)) Retire(replacement);
            throw;
        }
    }

    private GameObject BuildBook(MultiPageUIManager manager, bool english)
    {
        // Clone the vanilla book/page transforms, keeping the native header art.
        // Its first page is a 566x232 header, not the shared 628x804 paper.
        var original = FindBookTemplate(manager);
        var pageTemplate = original.transform.GetChild(0).gameObject;
        var pages = HandbookPages.Read(edition);
        var count = pages.Length;
        var title = HandbookPages.Title(edition);
        var font = english ? FindFontTemplate(manager).font : PrepareFont(pages, title);
        var headings = Array.ConvertAll(pages, page => page.Heading);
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
            for (var i = 0; i < count; i++)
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
                    decoration.enabled = false;
                }
                var area = CreatePaperArea(rect, paper);
                BuildHandbookPage(area, font, title, pages[i], i, count);
                AddContents(area, font, headings, edition == HandbookIds.Machine && i >= 2 && i <= 6);
            }
            if (root.transform.childCount != count)
                throw new InvalidOperationException("电脑手册直属页面数量无效。");
            return root;
        }
        catch { Retire(root); throw; }
    }

    private void JumpToPage(int index)
    {
        if (owner == null || book == null || !book.activeInHierarchy || FindIndex(owner) != ComputerManualNative.Book(owner)) return;
        ComputerManualNative.SetPage(owner, index);
        ComputerManualNative.Show(owner, index);
        ComputerManualNative.UpdateButtons(owner);
    }

    private void AddContents(RectTransform area, TMP_FontAsset font, string[] headings, bool machineIndex)
    {
        GameObject? menu = null;
        var label = LanguageText.Get("manual.contents");
        void Link(RectTransform parent, float x, float y, float w, float h, string caption, Action action)
        {
            var node = NewRect("PageLink", parent, Vector2.zero, Vector2.zero);
            Place(UiElements.Rect(node), parent, x, y, w, h);
            var face = Add<Image>(node);
            face.color = new Color(.80f, .79f, .69f, 1);
            var button = Add<Button>(node);
            button.targetGraphic = face;
            button.onClick.AddListener(NativeGameAccess.Action(action));
            var text = UiElements.Text(node.transform, "Caption", caption, font, 17);
            text.color = new Color(.16f, .19f, .17f);
            text.raycastTarget = false;
            text.alignment = TextAlignmentOptions.Center;
            text.enableAutoSizing = true; text.fontSizeMin = 11; text.fontSizeMax = 17;
            UiElements.Stretch(text.gameObject);
        }
        Link(area, .71f, .929f, .20f, .052f, label, () =>
        {
            if (machineIndex) { JumpToPage(1); return; }
            if (menu != null) { menu.SetActive(true); return; }
            menu = NewRect("Contents", area, Vector2.zero, Vector2.zero);
            var frame = UiElements.Rect(menu);
            Place(frame, area, .07f, .10f, .87f, .82f);
            Add<Image>(menu).color = new Color(.89f, .88f, .78f, 1);
            var columns = headings.Length > 11 ? 2 : 1;
            var rows = (headings.Length + columns - 1) / columns;
            for (var i = 0; i < headings.Length; i++)
            {
                var target = i;
                Link(frame, .02f + i / rows * .49f, .03f + i % rows * (.85f / rows),
                    .96f / columns, .80f / rows, (i + 1) + "  " + headings[i],
                    () => { menu.SetActive(false); JumpToPage(target); });
            }
            Link(frame, .39f, .90f, .22f, .075f, "×", () => menu.SetActive(false));
        });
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

    private Sprite? ResolveChineseIcon(string id)
    {
        var materialId = HandbookPages.VanillaItemId(id);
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
        if (!renderedEnglish) return;
        manager.pageNumberText.text = LanguageText.Get("manual.page.indicator", ComputerManualNative.Page(manager) + 1, book.transform.childCount);
    }

    private static TMP_FontAsset PrepareFont(HandbookPage[] pages, string title)
    {
        var loader = FontLoader.Instance;
        var font = loader == null ? null : loader.simplifiedChineseFont;
        if (font == null) throw new InvalidOperationException("原版简体中文手册字体尚未就绪。");

        var characters = new HashSet<char>();
        AddCharacters(characters, title + "ABC0123456789/+%−TMPSUGD");
        foreach (var page in pages)
        {
            AddCharacters(characters, page.Heading + page.Band + page.Note);
            foreach (var row in page.Rows) AddCharacters(characters, row.Heading + row.Text);
            foreach (var element in page.Diagram.Elements)
                if (element.Kind == PageMark.Text) AddCharacters(characters, element.Value);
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

}
