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
    private static bool preparedKorean;
    private static TMP_FontAsset preparedFallback;
    private static readonly List<(List<TMP_FontAsset> Table, TMP_FontAsset Fallback)> fallbackAdditions = new();

    internal static void Reset()
    {
        prepared = null;
        preparedText = null;
        preparedFallback = null;
        preparedKorean = false;
    }

    // Scene resets retain fonts used by surviving views. Only the environment,
    // after successful UI cleanup, retires the entries this owner added.
    internal static void Release()
    {
        for (var i = fallbackAdditions.Count - 1; i >= 0; i--)
        {
            var addition = fallbackAdditions[i];
            addition.Table.Remove(addition.Fallback);
            fallbackAdditions.RemoveAt(i);
        }
        Reset();
    }

    internal static TMP_FontAsset Require(string text)
    {
        var loader = FontLoader.Instance;
        var font = loader == null ? null : loader.simplifiedChineseFont;
        if (font == null) throw new InvalidOperationException("原版简体字体尚未就绪。");
        var korean = LanguageText.LocaleCode == "ko";
        var fallback = korean ? loader.koreanFont : null;
        if (fallback != null && !ReferenceEquals(font, fallback))
        {
            var table = font.fallbackFontAssetTable;
            if (table == null) font.fallbackFontAssetTable = table = new List<TMP_FontAsset>();
            if (!table.Contains(fallback))
            {
                table.Add(fallback);
                // Retain this exact list: another owner may later replace the
                // asset's table, which we must not edit during retirement.
                fallbackAdditions.Add((table, fallback));
                Reset();
            }
        }
        var required = text + "×";
        if (prepared != null && prepared.ReferenceKey() == font.ReferenceKey() && preparedText == required &&
            preparedKorean == korean && ReferenceEquals(preparedFallback, fallback) &&
            font.material != null && font.material.mainTexture != null) return font;
        var characters = new HashSet<char>();
        foreach (var c in required) if (!char.IsWhiteSpace(c)) characters.Add(c);
        var ordered = new List<char>(characters);
        ordered.Sort();
        var all = new string(ordered.ToArray());
        var missing = Missing(font, all, korean);
        if (missing.Length > 0 && !korean) font.TryAddCharacters(all, out string _, true);
        missing = Missing(font, all, korean);
        if (missing.Length > 0) throw new InvalidOperationException("装机调试字体仍缺字：" + missing);
        if (font.material == null || font.material.mainTexture == null)
            throw new InvalidOperationException("原版简体字体图集材质尚未就绪。");
        // Failed preparation never populates this cache: later UI updates may retry.
        prepared = font;
        preparedText = required;
        preparedKorean = korean;
        preparedFallback = fallback;
        return font;
    }

    private static string Missing(TMP_FontAsset font, string text, bool korean)
    {
        var missing = new List<string>();
        foreach (var c in text)
            if (!font.HasCharacter(c, korean, korean)) missing.Add("U+" + ((int)c).ToString("X4"));
        return string.Join(",", missing);
    }
}
