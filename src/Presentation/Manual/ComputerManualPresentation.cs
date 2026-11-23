
namespace PCExpansion.Presentation.Manual;

// The book content and measured page layout contain no native objects.
internal static class ComputerManualPresentation
{
    internal readonly struct Frame
    {
        internal readonly float X, Y, Width, Height;
        internal Frame(float x, float y, float width, float height)
        { X = x; Y = y; Width = width; Height = height; }
    }

    internal static Frame NormalizedFrame(float x, float y, float width, float height, float paperWidth, float paperHeight) =>
        new(x * paperWidth, -y * paperHeight, width * paperWidth, height * paperHeight);
}
