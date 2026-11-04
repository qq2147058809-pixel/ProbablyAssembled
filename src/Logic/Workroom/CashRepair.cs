using System;

namespace PCExpansion.Logic.Workroom;

internal enum CashRepairRefusal { None, NotCashPart, AlreadyIntact, CashLimit, MissingCash }
internal enum CashRepairOutcome { Rejected, NotCommitted, Committed, Unknown }

internal sealed class CashRepairQuote
{
    internal readonly bool IsCashRepair;
    internal readonly long IntactValue, Fee;
    internal readonly CashRepairRefusal Refusal;
    internal bool Allowed => Refusal == CashRepairRefusal.None;
    internal CashRepairQuote(bool isCashRepair, long intactValue, long fee, CashRepairRefusal refusal)
    { IsCashRepair = isCashRepair; IntactValue = intactValue; Fee = fee; Refusal = refusal; }
}

// Money is measured by the native adapter. Eligibility and the fee use copied facts only.
internal static class CashRepair
{
    internal static bool IsCashPart(string family, string kind) => kind == "body" ||
        family == "fan" && kind == "rotor" || family == "cooler" && (kind == "thermal" || kind == "fan");

    internal static CashRepairQuote Quote(string family, string kind, bool broken, long intactValue, long cash)
    {
        if (intactValue < 0) throw new ArgumentOutOfRangeException(nameof(intactValue));
        var cashPart = IsCashPart(family, kind);
        if (!broken) return new(cashPart, intactValue, 0, CashRepairRefusal.AlreadyIntact);
        if (!cashPart) return new(false, intactValue, 0, CashRepairRefusal.NotCashPart);
        var fee = intactValue == 0 ? 0 : Math.Max(1, intactValue / 4);
        return new(true, intactValue, fee, fee > int.MaxValue ? CashRepairRefusal.CashLimit :
            fee > cash ? CashRepairRefusal.MissingCash : CashRepairRefusal.None);
    }
}
