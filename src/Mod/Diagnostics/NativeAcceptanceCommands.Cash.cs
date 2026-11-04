#if FORMAL_DIAGNOSTICS
using System;
using System.Collections.Generic;

namespace PCExpansion;

internal sealed partial class NativeAcceptanceCommands
{
    private readonly record struct DiagnosticCashSession(IntPtr Owner, string? Run, int Slot)
    {
        internal bool Matches(IntPtr owner, string? run, int slot) =>
            owner == Owner && !string.IsNullOrEmpty(Run) && run == Run && slot == Slot;
    }
    /// <summary>现金维修的单次扣款凭据；异常后按实测余额补偿，恢复前禁止再次处理和保存。</summary>
    private sealed class DiagnosticCashProtocol
    {
        private sealed class Receipt
        {
            internal IDiagnosticCashAccount Owner = null!;
            internal DiagnosticCashSession Session;
            internal int Before, Fee;
            internal bool Recovery;
        }
        // Retain unmatched receipts without applying their balance to another save.
        // Only a receipt proven to belong to the active session blocks that session.
        private readonly List<Receipt> receipts = new();
        private long retryAt;
        private readonly Action wake;
        private readonly Func<long> clock;
        internal DiagnosticCashProtocol(Action wake, Func<long>? clock = null)
        {
            this.wake = wake;
    #if FORMAL_MONO
            this.clock = clock ?? (() => (long)(System.Diagnostics.Stopwatch.GetTimestamp() * (1000d / System.Diagnostics.Stopwatch.Frequency)));
    #else
            this.clock = clock ?? (() => Environment.TickCount64);
    #endif
        }
        internal bool HasReceipts => receipts.Count != 0;
        internal bool Pending
        {
            get
            {
                if (receipts.Count == 0) return false;
                try
                {
                    foreach (var receipt in receipts) if (SameOwner(receipt)) return true;
                    return false;
                }
                catch { return true; } // Unknown ownership must not permit another debit/save.
            }
        }

        internal bool AllowSessionChange()
        {
            wake();
            foreach (var receipt in receipts.ToArray()) if (receipt.Recovery) Recover(receipt);
            if (!Pending) return true;
            ModRuntime.Log?.Warning("当前存档现金维修仍待恢复，暂不切档；原凭据保留，稍后重试。");
            return false;
        }

        internal void Commit(IDiagnosticCashAccount owner, int fee, Action requireCurrent, Action publish)
        {
            if (Pending) throw new InvalidOperationException("此前现金维修仍待恢复。");
            requireCurrent();
            var before = owner.GetCash();
            if (fee < 0 || before < fee) throw new InvalidOperationException("现金不足或费用无效。");
            if (fee == 0) { requireCurrent(); publish(); return; }
            var receipt = new Receipt { Owner = owner, Session = owner.Session, Before = before, Fee = fee };
            receipts.Add(receipt);
            try
            {
                // Native calls may throw after changing cash. The receipt is installed
                // before calling, and recovery reads the balance rather than assuming.
                owner.Pay(fee);
                if (!SameOwner(receipt) || owner.GetCash() != before - fee)
                    throw new InvalidOperationException("扣款后余额或存档上下文不符合预期。");
                requireCurrent();
                publish();
                receipts.Remove(receipt);
            }
            catch
            {
                receipt.Recovery = true;
                Recover(receipt);
                wake();
                throw;
            }
        }

        internal void RetryRecovery()
        {
            if (receipts.Count == 0 || clock() < retryAt) return;
            retryAt = clock() + 500;
            foreach (var receipt in receipts.ToArray()) if (receipt.Recovery) Recover(receipt);
        }

        private bool SameOwner(Receipt receipt) => receipt.Owner.IsCurrent(receipt.Session);

        private void Recover(Receipt receipt)
        {
            try
            {
                if (!SameOwner(receipt)) return;
                var current = receipt.Owner.GetCash();
                if (current != receipt.Before)
                {
                    if (current < receipt.Before - receipt.Fee || current > receipt.Before)
                        throw new InvalidOperationException("余额超出本次扣款范围，无法自动补偿其他现金变化。");
                    var adjustment = checked(receipt.Before - current);
                    try { receipt.Owner.Refund(adjustment); }
                    catch (Exception ex)
                    {
                        // A refund can also throw after applying. Confirm the balance
                        // before treating that exception as an outstanding refund.
                        if (!SameOwner(receipt) || receipt.Owner.GetCash() != receipt.Before) throw;
                        ModRuntime.Log?.Warning("现金退款已到账，但原版接口报告异常：" + ex.Message);
                    }
                }
                if (!SameOwner(receipt) || receipt.Owner.GetCash() != receipt.Before)
                    throw new InvalidOperationException("现金退款尚未到账。");
                receipts.Remove(receipt);
            }
            catch (Exception ex)
            {
                retryAt = clock() + 500;
                ModRuntime.Log?.Error("现金维修恢复未完成，保留凭据并保护处理及保存：" + ex.Message);
            }
        }
    }

    // The owner must compare both the active session and its captured account object.
    // Calls may throw after changing the balance; the protocol always reads it back.
    private interface IDiagnosticCashAccount
    {
        DiagnosticCashSession Session { get; }
        bool IsCurrent(DiagnosticCashSession session);
        int GetCash();
        void Pay(int amount);
        void Refund(int amount);
    }
}
#endif
