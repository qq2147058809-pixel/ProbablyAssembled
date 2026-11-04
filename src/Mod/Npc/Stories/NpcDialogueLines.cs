using System;

namespace PCExpansion;

/// <summary>Builds spoken lines before callers attach choices, actions and the next scene.</summary>
internal static class NpcDialogueLines
{
    // Returns the final line; the supplied object remains the first line.
    internal static Dialogue SetText(Dialogue first, string speaker, string text)
    {
        var last = first;
        var started = false;
        foreach (var sentence in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.IsNullOrWhiteSpace(sentence)) continue;
            if (started)
            {
                var next = new Dialogue();
                last.SetNextDialogue(next);
                last = next;
            }
            last.SetText(speaker, sentence);
            started = true;
        }
        return last;
    }
}