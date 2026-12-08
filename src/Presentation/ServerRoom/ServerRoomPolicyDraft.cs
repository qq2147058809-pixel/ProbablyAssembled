using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PCExpansion;

// A view-local edit buffer. Closing a window does not apply or discard it.
internal sealed class ServerRoomPolicyDraft
{
    internal int Kind, Percent;
    internal List<int> Order { get; }
    internal string[] Minimum { get; }
    private readonly decimal[] savedMinimum;
    internal bool Dirty;
    internal ServerRoomPolicyDraft(int kind, int percent, IEnumerable<int> order, IEnumerable<decimal> minimum)
    {
        Kind = kind; Percent = percent; Order = new List<int>(order);
        savedMinimum = minimum.ToArray();
        Minimum = savedMinimum.Select(FormatMinimum).ToArray();
    }
    internal static string FormatMinimum(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
    internal void SetMinimum(int coin, string text) { Minimum[coin] = text; Dirty = true; }
    internal void Move(int row, int delta)
    {
        (Order[row], Order[row + delta]) = (Order[row + delta], Order[row]);
        Dirty = true;
    }
    internal bool ValidMinimum(int coin, out decimal value) =>
        decimal.TryParse(Minimum[coin], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) &&
        value >= 0 && value <= 15000000m;
    internal bool TryRead(out decimal[] prices, out int invalidCoin)
    {
        if (Kind == 0)
        {
            prices = (decimal[])savedMinimum.Clone();
            invalidCoin = -1;
            return true;
        }
        prices = new decimal[5];
        for (var coin = 0; coin < prices.Length; coin++)
            if (!ValidMinimum(coin, out prices[coin])) { invalidCoin = coin; return false; }
        invalidCoin = -1;
        return true;
    }
}
