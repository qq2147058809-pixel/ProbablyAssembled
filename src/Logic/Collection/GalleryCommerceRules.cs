using System;

namespace PCExpansion.Logic.Collection;

internal static class GalleryCommerceRules
{
    internal const int BoxPrice = 8888;

    // The native till rounds the ordinary subtotal once, even when the cart
    // contains multiple ordinary lines. Each sealed box contributes its face price.
    internal static int Wholesale(int ordinarySubtotal, int boxes, int discount, Func<int, int, int> percentageOff) =>
        checked(percentageOff(ordinarySubtotal, discount) + boxes * BoxPrice);
}
