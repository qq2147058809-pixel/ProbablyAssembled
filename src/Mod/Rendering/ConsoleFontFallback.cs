// Copyright © 2026 阿铭。复用须先取得作者书面许可，详见项目根目录COPYRIGHT.md。
using System.Collections.Generic;
using QFSW.QC;
using TMPro;

namespace PCExpansion
{
    // The console's OfficeCodePro font has no Chinese glyphs. Reuse the game's loaded Chinese asset.
    internal sealed class ConsoleFontFallback
    {
        private readonly List<(TMP_FontAsset Font, TMP_FontAsset Fallback)> additions =
            new List<(TMP_FontAsset, TMP_FontAsset)>();

        internal void Apply()
        {
            var console = QuantumConsole.Instance;
            var loader = FontLoader.Instance;
            if (console == null || loader == null || loader.simplifiedChineseFont == null) return;
            var chinese = loader.simplifiedChineseFont;
            var texts = console.GetComponentsInChildren<TMP_Text>(true);
            var changed = false;
            foreach (var text in texts)
            {
                var font = text.font;
                if (font == null || font == chinese) continue;
                var fallbacks = font.fallbackFontAssetTable;
                if (fallbacks == null) font.fallbackFontAssetTable = fallbacks = new List<TMP_FontAsset>();
                if (fallbacks.Contains(chinese)) continue;
                fallbacks.Add(chinese);
                additions.Add((font, chinese));
                changed = true;
            }
            if (changed)
                foreach (var text in texts) text.ForceMeshUpdate(true, true);
        }

        internal void Restore()
        {
            foreach (var addition in additions)
                if (addition.Font != null) addition.Font.fallbackFontAssetTable.Remove(addition.Fallback);
            additions.Clear();
        }
    }
}
