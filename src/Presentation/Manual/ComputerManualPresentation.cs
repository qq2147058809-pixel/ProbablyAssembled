using System;

namespace PCExpansion.Presentation.Manual;

// The book content and measured page layout contain no native objects.
internal static class ComputerManualPresentation
{
    internal const float PaperWidth = 628, PaperHeight = 804;

    internal sealed class Document
    {
        internal string Title = string.Empty;
        internal Page[] Pages = Array.Empty<Page>();
    }

    internal sealed class Page
    {
        internal string Heading = string.Empty;
        internal Element[] Elements = Array.Empty<Element>();
    }

    internal sealed class Element
    {
        internal bool IsIcon;
        internal string Text = string.Empty, Id = string.Empty;
        internal float X, Y, Width, Height, FontSize;
        internal string Style = "body";
        internal bool Center;
    }

    internal sealed class EnglishPage
    {
        internal string Title = string.Empty, Body = string.Empty;
        internal string[] Illustrations = Array.Empty<string>();
    }

    internal readonly struct Frame
    {
        internal readonly float X, Y, Width, Height;
        internal Frame(float x, float y, float width, float height)
        { X = x; Y = y; Width = width; Height = height; }
    }

    internal readonly struct TextLayout
    {
        internal readonly Frame Bounds;
        internal readonly float Minimum, Maximum;
        internal readonly bool Center;
        internal TextLayout(Frame bounds, float minimum, float maximum, bool center)
        { Bounds = bounds; Minimum = minimum; Maximum = maximum; Center = center; }
    }

    internal readonly struct InkColor
    {
        internal readonly float R, G, B, A;
        internal InkColor(float r, float g, float b, float a = 1)
        { R = r; G = g; B = b; A = a; }
    }

    internal static readonly Element ChineseTitle = new() {
        X = .127f, Y = .09f, Width = .81f, Height = .033f,
        FontSize = 20, Style = "blue", Center = true
    };
    internal static readonly Element ChineseHeading = new() {
        X = .127f, Y = .133f, Width = .81f, Height = .045f,
        FontSize = 27.5f, Center = true
    };
    internal static readonly Frame EnglishArea = new(9, 6, 480, 580);
    internal static readonly TextLayout EnglishTitle = new(new Frame(0, 255, 480, 62), 30, 40, true);

    internal static Frame NormalizedFrame(float x, float y, float width, float height, float paperWidth, float paperHeight) =>
        new(x * paperWidth, -y * paperHeight, width * paperWidth, height * paperHeight);

    internal static float ChineseFontSize(float points, float paperWidth) => points * paperWidth / PaperWidth;

    internal static Frame TableRule(float y, float height) => new(.127f, y + height + .004f, .823f, 1 / PaperHeight);

    internal static InkColor Ink(string style) => style switch
    {
        "blue" => new(.19f, .33f, .47f),
        "green" => new(.18f, .43f, .35f),
        "arrow" => new(.18f, .56f, .60f),
        "caption" => new(.47f, .48f, .44f),
        _ => new(.32f, .32f, .31f)
    };

    internal static TextLayout EnglishBody(bool illustrated) =>
        new(new Frame(0, illustrated ? 8 : -28, 480, illustrated ? 430 : 502), 15, 25, false);

    internal static Frame EnglishIllustration(int index, int count)
    {
        var width = Math.Min(100f, 460f / count);
        return new Frame((index - (count - 1) / 2f) * width, -256, width - 8, 62);
    }
}
