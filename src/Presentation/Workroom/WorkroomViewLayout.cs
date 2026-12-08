using System;

namespace PCExpansion.Presentation.Workroom;

internal static class WorkroomViewLayout
{
    internal readonly struct Frame
    {
        internal readonly float X, Y, Width, Height;
        internal Frame(float x, float y, float width, float height)
        { X = x; Y = y; Width = width; Height = height; }
    }
    // Native rotation preserves the item's graphics centre relative to the pointer.
    internal readonly struct DragGrip
    {
        internal readonly float X, Y;
        internal DragGrip(float x, float y) { X = x; Y = y; }

        internal DragGrip Turn(int width, int height, float cell) =>
            new(X + (height - width) * (cell * .5f), Y + (width - height) * (cell * .5f));

        // Only a grip displaced outside the rotated footprint can reach past that rim.
        internal bool ReachesPastMat(float x, float y, float matWidth, float matHeight, float width, float height) =>
            (x < 0 || x >= matWidth || y < 0 || y >= matHeight) &&
            (x >= 0 || X < 0) && (x < matWidth || X >= width) &&
            (y >= 0 || Y < 0) && (y < matHeight || Y >= height);

        internal (int X, int Y) Drop(float pointerX, float pointerY, float cell) =>
            (DropCell(pointerX - X, cell), DropCell(pointerY - Y, cell));
    }

    internal static int DropCell(float topLeft, float cell) => (int)Math.Round(topLeft / cell);

    internal readonly struct SpritePose
    {
        internal readonly float Width, Height, ScaleX, Rotation;
        internal SpritePose(float width, float height, float scaleX, float rotation)
        { Width = width; Height = height; ScaleX = scaleX; Rotation = rotation; }
    }
    internal static (int Height, int Top, int HintY) PopupLayout(int extraCount)
    {
        if (extraCount < 0 || extraCount > 8) throw new ArgumentOutOfRangeException(nameof(extraCount));
        var hintY = 106 + (extraCount + 1) / 2 * 32;
        var height = hintY + 38;
        return (height, 390 - height, hintY);
    }
    internal static SpritePose Pose(float width, float height, int orientation, bool flipped) =>
        orientation % 2 == 0 ? new(width, height, flipped ? -1 : 1, orientation * 90) :
            new(height, width, flipped ? -1 : 1, orientation * 90);
    internal static (float X, float Y) ClampWindow(float x, float y, float width, float height) =>
        (Clamp(x, 0, 1280-width), Clamp(y, -720+height, 0));
    internal static (float X, float Y) PlacePickerBeside(float machineLeft, float machineRight, float machineTop,
        float width, float height)
    {
        const float gap = 6;
        var rightSpace = 1280 - machineRight;
        var useRight = rightSpace >= width + gap || machineLeft < width + gap && rightSpace >= machineLeft;
        var x = useRight ? machineRight + gap : machineLeft - gap - width;
        return ClampWindow(x, machineTop, width, height);
    }
    private static float Clamp(float value, float minimum, float maximum) =>
        value < minimum ? minimum : value > maximum ? maximum : value;
    internal static Frame Workbench(int kind) => kind switch
    {
        1 => new(492, 342, 293, 67), 2 => new(905, 290, 158, 110),
        3 => new(1064, 188, 185, 214), _ => default
    };
}
