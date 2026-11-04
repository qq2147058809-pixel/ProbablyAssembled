#nullable disable
using System;
using System.Collections.Generic;
using TMPro;

namespace PCExpansion;

/// <summary>借用游戏简体字体及其材质/图集，为Mod界面准备实际文本字形；不拥有或销毁原生字体。</summary>
internal static class UiFonts
{
    private static TMP_FontAsset prepared;
    private static string preparedText;

    internal static void Reset()
    {
        prepared = null;
        preparedText = null;
    }

    internal static TMP_FontAsset Require(string text)
    {
        var loader = FontLoader.Instance;
        var font = loader == null ? null : loader.simplifiedChineseFont;
        if (font == null) throw new InvalidOperationException("原版简体字体尚未就绪。");
        var required = text + "×";
        if (prepared != null && prepared.ReferenceKey() == font.ReferenceKey() && preparedText == required &&
            font.material != null && font.material.mainTexture != null) return font;
        var characters = new HashSet<char>();
        foreach (var c in required) if (!char.IsWhiteSpace(c)) characters.Add(c);
        var ordered = new List<char>(characters);
        ordered.Sort();
        var all = new string(ordered.ToArray());
        var missing = Missing(font, all);
        if (missing.Length > 0) font.TryAddCharacters(all, out string _, true);
        missing = Missing(font, all);
        if (missing.Length > 0) throw new InvalidOperationException("装机调试字体仍缺字：" + missing);
        if (font.material == null || font.material.mainTexture == null)
            throw new InvalidOperationException("原版简体字体图集材质尚未就绪。");
        // Failed preparation never populates this cache: later UI updates may retry.
        prepared = font;
        preparedText = required;
        return font;
    }

    private static string Missing(TMP_FontAsset font, string text)
    {
        var missing = new List<string>();
        foreach (var c in text)
            if (!font.HasCharacter(c, false, false)) missing.Add("U+" + ((int)c).ToString("X4"));
        return string.Join(",", missing);
    }
}
