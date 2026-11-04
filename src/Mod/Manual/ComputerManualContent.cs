using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;
using PCExpansion.Presentation.Manual;
using Document = PCExpansion.Presentation.Manual.ComputerManualPresentation.Document;
using Page = PCExpansion.Presentation.Manual.ComputerManualPresentation.Page;
using Element = PCExpansion.Presentation.Manual.ComputerManualPresentation.Element;
using EnglishPage = PCExpansion.Presentation.Manual.ComputerManualPresentation.EnglishPage;

namespace PCExpansion;

/// <summary>版本受控的可选页面入口。本体没有英文正文或补丁引用。</summary>
public static class ComputerManualPages
{
    public const string ContractVersion = "pcexpansion-computer-manual-v33";
    internal const int PageCount = 22;
    private static EnglishPage[]? english;
    internal static int Revision { get; private set; }
    internal static event Action? PagesChanged;
    internal static bool UseEnglish => !LanguageText.IsChinese && english != null;

    internal static EnglishPage EnglishPage(int index) => english![index];

    public static void RemoveEnglishManualPages()
    {
        if (english == null) return;
        english = null; Revision++; PagesChanged?.Invoke();
    }

    public static bool InstallEnglishManualPages(string contract, string catalogFingerprint, string json)
    {
        english = null;
        try
        {
            if (contract != ContractVersion || catalogFingerprint != LanguageText.CatalogFingerprint ||
                LanguageText.IsChinese) throw new InvalidOperationException("手册语言版本不匹配。");
            
            var root = ContentJson.ParseObject(json);
            RequireFields(root, "contract", "pages");
            if (root.Required("contract").TextValue() != ContractVersion)
                throw new InvalidOperationException("手册页面契约不匹配。");
            var pages = root.Required("pages");
            if (pages.Type != JTokenType.Array || pages.Count() != PageCount)
                throw new InvalidOperationException("手册页面数量不匹配。");
            var accepted = new EnglishPage[PageCount];
            for (var i = 0; i < PageCount; i++)
            {
                var entry = pages[i];
                RequireFields(entry, "title", "body", "illustrations");
                var page = new EnglishPage
                {
                    Title = ReadText(entry.Required("title"), 100),
                    Body = ReadText(entry.Required("body"), 2600)
                };
                var illustrations = entry.Required("illustrations");
                if (illustrations.Type != JTokenType.Array || illustrations.Count() > 6)
                    throw new InvalidOperationException("手册配图列表无效。");
                var ids = new List<string>();
                foreach (var illustration in illustrations.Elements())
                {
                    var id = illustration.TextValue() ?? string.Empty;
                    if (ComponentCatalog.Find(id) == null)
                        throw new InvalidOperationException("手册配图物品未登记：" + id);
                    ids.Add(id);
                }
                page.Illustrations = ids.ToArray();
                accepted[i] = page;
            }
            english = accepted;
            return true;
        }
        catch (Exception ex)
        {
            Core.Log?.Warning("电脑手册英文页面不可用，整本回退中文：" + ex.Message);
            return false;
        }
        finally
        {
            Revision++;
            PagesChanged?.Invoke();
        }
    }

    private static string ReadText(JToken element, int maximum)
    {
        var text = element.TextValue() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text) || text.Length > maximum || text.Contains('\0') ||
            text.Contains('\uFFFD') || text.Contains('<') || text.Contains('>') ||
            Regex.IsMatch(text, @"[\u3400-\u9FFF]"))
            throw new InvalidOperationException("手册英文正文无效。");
        return text;
    }

    private static void RequireFields(JToken element, params string[] expected)
    {
        if (element.Type != JTokenType.Object) throw new InvalidOperationException("手册字段类型错误。");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.Properties())
            if (!names.Add(property.Name)) throw new InvalidOperationException("手册字段重复。");
        if (!names.SetEquals(expected)) throw new InvalidOperationException("手册字段不匹配。");
    }
}

/// <summary>中文本体独立加载原生图文布局；不依赖英文补丁或整页贴图。</summary>
internal static class ChineseComputerManual
{
    internal const string ResourceName = "PCExpansion.Manual.zh.json";
    private static Document? cached;
    internal static Document Content => cached ??= Load();

    // JSON uses exported sprite names; native factories use these stable item IDs.
    internal static string? VanillaItemId(string id) => id switch
    {
        "vanilla:electronic1" => "common_electronic",
        "vanilla:wire" => "wire",
        "vanilla:nuts_metal_pile" => "nuts_metal",
        "vanilla:printer_plastic" => "printer_plastic",
        "vanilla:scrap_metal" => "scrap_metal",
        "vanilla:metal_ingot" => "metal_ingot",
        "vanilla:energy_credit" => "energy_credit",
        _ => null
    };

    internal static bool IsIconId(string id) =>
        VanillaItemId(id) != null || ComponentCatalog.Find(id) != null;

    private static Document Load()
    {
        using var stream = typeof(ChineseComputerManual).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("缺少中文电脑手册布局资源。");
        using var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false, true));
        return Parse(reader.ReadToEnd());
    }

    // Also exercised directly by managed tests; Unity is deliberately outside parsing.
    internal static Document Parse(string json)
    {
        if (json == null || json.Length > 131072) throw new InvalidOperationException("中文手册资源大小无效。");
        
        var root = ContentJson.ParseObject(json);
        Fields(root, new[] { "contract", "title", "pages" });
        if (root.Required("contract").TextValue() != ComputerManualPages.ContractVersion)
            throw new InvalidOperationException("中文手册布局契约不匹配。");
        var title = Text(root.Required("title"), 80);
        if (title != "电脑装机与交易手册") throw new InvalidOperationException("中文手册标题不匹配。");
        var pages = root.Required("pages");
        if (pages.Type != JTokenType.Array || pages.Count() != ComputerManualPages.PageCount)
            throw new InvalidOperationException("中文手册页面数量不匹配。");
        var accepted = new Document { Title = title, Pages = new Page[ComputerManualPages.PageCount] };
        for (var i = 0; i < accepted.Pages.Length; i++)
        {
            var entry = pages[i];
            Fields(entry, new[] { "heading", "elements" });
            var elements = entry.Required("elements");
            if (elements.Type != JTokenType.Array || elements.Count() < 1 || elements.Count() > 160)
                throw new InvalidOperationException("中文手册页面元素数量无效。");
            var page = new Page
            {
                Heading = Text(entry.Required("heading"), 80),
                Elements = new Element[elements.Count()]
            };
            for (var j = 0; j < page.Elements.Length; j++)
            {
                var raw = elements[j];
                if (raw.Type != JTokenType.Object || !raw.TryField("type", out var kind))
                    throw new InvalidOperationException("中文手册元素类型缺失。");
                var type = kind.TextValue();
                var icon = type == "icon";
                if (!icon && type != "text") throw new InvalidOperationException("中文手册元素类型未知。");
                Fields(raw, icon
                    ? new[] { "type", "id", "x", "y", "width", "height" }
                    : new[] { "type", "text", "x", "y", "width", "height", "fontSize", "style", "align" },
                    icon ? new[] { "fontSize", "style", "align" } : Array.Empty<string>());
                var element = new Element
                {
                    IsIcon = icon, X = Number(raw, "x", 0, 1), Y = Number(raw, "y", 0, 1),
                    Width = Number(raw, "width", .001f, 1), Height = Number(raw, "height", .001f, 1)
                };
                if (element.X + element.Width > 1.00001f || element.Y + element.Height > 1.00001f)
                    throw new InvalidOperationException("中文手册元素超出纸张边界。");
                if (icon)
                {
                    element.Id = Text(raw.Required("id"), 120);
                    if (!IsIconId(element.Id)) throw new InvalidOperationException("中文手册配图未登记：" + element.Id);
                }
                else element.Text = Text(raw.Required("text"), 3200);
                if (raw.TryField("fontSize", out _)) element.FontSize = Number(raw, "fontSize", 9, 80);
                if (raw.TryField("style", out var style))
                {
                    element.Style = style.TextValue() ?? string.Empty;
                    if (element.Style != "body" && element.Style != "blue" && element.Style != "green" &&
                        element.Style != "caption" && element.Style != "arrow")
                        throw new InvalidOperationException("中文手册文字样式未知。");
                }
                if (raw.TryField("align", out var align))
                {
                    var alignment = align.TextValue();
                    if (alignment != "left" && alignment != "center") throw new InvalidOperationException("中文手册文字对齐未知。");
                    element.Center = alignment == "center";
                }
                page.Elements[j] = element;
            }
            accepted.Pages[i] = page;
        }
        return accepted;
    }

    private static float Number(JToken element, string name, float min, float max)
    {
        var raw = element.Required(name);
        var number = raw.Type == JTokenType.Integer || raw.Type == JTokenType.Float ? raw.Value<float>() : float.NaN;
        if (float.IsNaN(number) || float.IsInfinity(number) || number < min || number > max)
            throw new InvalidOperationException("中文手册布局数值无效：" + name);
        return number;
    }

    private static string Text(JToken element, int max)
    {
        if (element.Type != JTokenType.String) throw new InvalidOperationException("中文手册文本类型无效。");
        var text = element.TextValue() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text) || text.Length > max || text.Contains('\0') || text.Contains('\uFFFD') ||
            text.Contains('<') || text.Contains('>')) throw new InvalidOperationException("中文手册文本无效。");
        return text;
    }

    private static void Fields(JToken element, string[] required, string[]? optional = null)
    {
        if (element.Type != JTokenType.Object) throw new InvalidOperationException("中文手册字段类型错误。");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var allowed = new HashSet<string>(required, StringComparer.Ordinal);
        if (optional != null) allowed.UnionWith(optional);
        foreach (var property in element.Properties())
            if (!seen.Add(property.Name) || !allowed.Contains(property.Name)) throw new InvalidOperationException("中文手册字段重复或未知。");
        foreach (var name in required)
            if (!seen.Contains(name)) throw new InvalidOperationException("中文手册字段缺失：" + name);
    }
}
