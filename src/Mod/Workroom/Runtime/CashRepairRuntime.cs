using System;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// A command owns one prepared replacement and the original native account.
// Inspect must observe publication only; it never repeats Publish.
internal interface ICashRepairCommand
{
    bool IsCurrent { get; }
    void RequireCurrent();
    int GetCash();
    void Pay(int amount);
    void Refund(int amount);
    void Publish();
    CashRepairOutcome Inspect();
}

// The driver keeps this owner across scene/UI changes. It retains at most one
// original command until both publication and any measured refund are settled.
internal sealed class CashRepairRuntime
{
    private sealed class Receipt
    {
        internal readonly ICashRepairCommand Command;
        internal readonly int Before, Fee;
        internal Receipt(ICashRepairCommand command, int before, int fee)
        { Command = command; Before = before; Fee = fee; }
    }
    private Receipt? pending;
    internal bool Pending => pending != null || InProgress;
    internal bool InProgress { get; private set; }
    internal Exception? LastError { get; private set; }

    internal CashRepairOutcome Execute(ICashRepairCommand command, int fee, int quotedCash)
    {
        if (Pending) return CashRepairOutcome.Rejected;
        // Quote/account reads can also invoke native Harmony hooks. Own the
        // entire attempt before calling any command capability.
        InProgress = true;
        LastError = null;
        try
        {
            command.RequireCurrent();
            var before = command.GetCash();
            if (fee < 0 || before != quotedCash || before < fee || !command.IsCurrent)
                throw new InvalidOperationException("Cash repair quote or account changed.");

            // Even a free repair owns a receipt before native Pay or Publish.
            pending = new Receipt(command, before, fee);
            try
            {
                if (fee != 0) command.Pay(fee);
                if (!command.IsCurrent || command.GetCash() != before - fee || !command.IsCurrent)
                    throw new InvalidOperationException("Cash repair debit did not match the original account.");
                command.RequireCurrent();
                command.Publish();
            }
            catch (Exception error) { LastError = error; }
            return Resolve();
        }
        finally { InProgress = false; }
    }

    // Explicit save/leave/processing requests may advance the same receipt. Never Pay or Publish here.
    internal bool RecoverPending()
    {
        if (InProgress) return false;
        if (pending == null) return true;
        InProgress = true;
        try { Resolve(); return pending == null; }
        finally { InProgress = false; }
    }

    private CashRepairOutcome Resolve()
    {
        var receipt = pending!;
        var command = receipt.Command;
        try
        {
            if (!command.IsCurrent) return CashRepairOutcome.Unknown;
            var publication = command.Inspect();
            if (!command.IsCurrent) return CashRepairOutcome.Unknown;
            if (publication == CashRepairOutcome.Committed)
            {
                pending = null;
                return CashRepairOutcome.Committed;
            }
            if (publication != CashRepairOutcome.NotCommitted)
                return CashRepairOutcome.Unknown;

            var current = command.GetCash();
            if (!command.IsCurrent || current < receipt.Before - receipt.Fee || current > receipt.Before)
                throw new InvalidOperationException("Cash repair refund cannot include unrelated account changes.");
            if (current != receipt.Before)
            {
                try { command.Refund(checked(receipt.Before - current)); }
                catch (Exception error)
                {
                    // Native refund hooks may report failure after applying it.
                    if (!command.IsCurrent || command.GetCash() != receipt.Before || !command.IsCurrent) throw;
                    LastError = error;
                }
            }
            if (!command.IsCurrent || command.GetCash() != receipt.Before || !command.IsCurrent)
                throw new InvalidOperationException("Cash repair refund is not confirmed.");
            pending = null;
            return CashRepairOutcome.NotCommitted;
        }
        catch (Exception error)
        {
            LastError = error;
            return CashRepairOutcome.Unknown;
        }
    }
}
