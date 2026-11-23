using System;
using System.Collections.Generic;
namespace PCExpansion.Logic.Npc;

internal static class NpcStoryProgressRules
{
    internal sealed class Document
    {
        public int Version { get; set; } = 1;
        public string Run { get; set; } = "";
        public int Slot { get; set; }
        public long Revision { get; set; }
        public double LuoxiTurnover { get; set; }
        public bool SecurityReached25 { get; set; }
        // Keep the serialized v1 field name; this is now the 30-point core-story milestone.
        public bool SecurityReached50 { get; set; }
        // Explicit quest payments use stable, run-local operation keys. Native
        // transactions are measured once by their enclosing cash operation.
        public List<string> PaymentReceipts { get; set; } = new();
    }
    private static bool Finite(double n) => !double.IsNaN(n) && !double.IsInfinity(n);
    internal static Document Copy(Document d) => new() { Version=d.Version, Run=d.Run, Slot=d.Slot, Revision=d.Revision,
        LuoxiTurnover=d.LuoxiTurnover, SecurityReached25=d.SecurityReached25, SecurityReached50=d.SecurityReached50,
        PaymentReceipts=new List<string>(d.PaymentReceipts) };
    internal static void ObserveSecurity(Document value, double reputation)
    {
        if (!Finite(reputation)) throw new InvalidOperationException("治安部声望无效。");
        if (reputation >= 25) value.SecurityReached25 = true;
        if (reputation >= 30) value.SecurityReached50 = true;
    }
    internal static bool AddPayment(Document value, double amount, string? receipt)
    {
        if (!Finite(amount) || amount <= 0) throw new InvalidOperationException("成交金额必须为正数。");
        if (receipt != null)
        {
            if (string.IsNullOrWhiteSpace(receipt) || receipt.Length > 160) throw new InvalidOperationException("成交凭据无效。");
            if (value.PaymentReceipts.Contains(receipt)) return false;
        }
        var total = value.LuoxiTurnover + amount;
        if (!Finite(total) || total <= value.LuoxiTurnover) throw new InvalidOperationException("成交累计金额溢出。");
        value.LuoxiTurnover = total;
        if (receipt != null) value.PaymentReceipts.Add(receipt);
        return true;
    }
}
