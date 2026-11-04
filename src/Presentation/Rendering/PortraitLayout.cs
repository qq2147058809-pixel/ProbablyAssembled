namespace PCExpansion;

// Measured visible portrait bounds on the adopted full 288x211 source canvas.
// No texture cropping, resampling or Unity state belongs to this calculation.
internal static class PortraitLayout
{
    internal enum Role { None, LowerAssembler, UpperBuyer, PhoneAssembler, CollectionMerchant }

    internal readonly struct Metrics
    {
        internal readonly float PixelsPerUnit, PivotX, PivotY;
        internal Metrics(float pixelsPerUnit, float pivotX, float pivotY)
        { PixelsPerUnit = pixelsPerUnit; PivotX = pivotX; PivotY = pivotY; }
    }

    internal static Metrics Adjust(Role role, float pixelsPerUnit, float pivotX, float pivotY)
    {
        float left, width, scale;
        var bottom = 211f;
        switch (role)
        {
            case Role.LowerAssembler:
                left = 52; width = 184; scale = 0.85f;
                break;
            case Role.UpperBuyer:
                left = 50; width = 187; scale = 0.85f;
                break;
            case Role.PhoneAssembler:
                left = 30; width = 227; scale = 0.80f;
                break;
            case Role.CollectionMerchant:
                left = 45; width = 197; scale = 0.80f; bottom = 203;
                break;
            default:
                return new Metrics(pixelsPerUnit, pivotX, pivotY);
        }
        return new Metrics(pixelsPerUnit / scale,
            (left + width * 0.5f) / 288f - (0.5f - pivotX) / scale,
            (211f - bottom) / 211f + pivotY / scale);
    }
}
