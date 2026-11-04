using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Npc;

namespace PCExpansion;

/// <summary>Owns one Driver's 27571 call, cooldown and original partially cleared security data.</summary>
internal sealed class MysteriousContactRuntime
{
    internal const long PhoneNumber = 27571;
    internal const string Id = "pcrepair.mysterious_contact_27571";
    private sealed class Service
    {
        internal SecData Data = null!;
        internal List<int> Crimes = null!;
        internal int[] Before = Array.Empty<int>();
        internal int Evidence;
        internal MysteriousContactV1Codec.Document Next = null!;
        internal string Encoded = "";
    }

    private readonly WorkroomDriver driver;
    private PlayerStore? owner;
    private string? run, raw;
    private int slot;
    private bool present, resolving;
    private MysteriousContactV1Codec.Document? document;
    private Service? pending;
    private long warningAt;
    private Dialogue? first, last;
    private StorePhoneClient? callContact;
    private PhoneUIManager? callPhone;
    private DialoguePhoneUIManager? callManager;
    private int callEpoch;
    private UiReference callUi;
    private bool firstComplete, lastComplete, callEnded;

    internal MysteriousContactRuntime(WorkroomDriver driver) { this.driver = driver; }
    internal bool Pending => pending != null || resolving;
    internal bool Ready
    {
        get { try { return document != null && !Pending && SameOwner(); } catch { return false; } }
    }
    internal static bool IsOurs(StorePhoneClient? contact) => contact != null && Core.Clean(contact.locID) == Id;

    internal void SessionReady(PlayerStore store)
    {
        if (!ReferenceEquals(WorkroomDriver.Current, driver) || !driver.Storage.SessionMatches(store))
            throw new InvalidOperationException("神秘人电话须等待原Driver库存会话接入。");
        if (owner != null)
        {
            if (!ReferenceEquals(owner, store) || run != store.runID || slot != store.saveSlotId)
                throw new InvalidOperationException("原神秘人电话会话尚未退役。");
            return;
        }
        var exists = HasKey(store);
        var encoded = Read(store);
        var next = exists ? MysteriousContactV1Codec.Parse(encoded!, store.runID, store.saveSlotId) :
            MysteriousContactV1Codec.New(store.runID, store.saveSlotId);
        owner = store; run = store.runID; slot = store.saveSlotId; raw = encoded; present = exists; document = next;
        // An unused service has no saved cooldown. Phone-book availability is a
        // retryable native presentation concern, not a failed record admission.
        WorldChanged(store);
    }

    internal void WorldChanged(PlayerStore store)
    {
        try
        {
            if (!ReferenceEquals(owner, store) || !SameOwner()) return;
            ResolveService();
            if (!ValidateRaw()) return;
            Sync(MysteriousContactHooks.Ensure(store.PhoneClientDict));
        }
        catch (Exception ex) { Warn(ex); }
    }

    internal bool BeforeSave()
    {
        if (owner == null) return true;
        ResolveService();
        return !Pending && ValidateRaw();
    }
    internal void PrepareRelease()
    {
        if (!BeforeSave()) throw new InvalidOperationException("神秘人服务结算未确认，不能退役。");
    }
    internal void SessionLeaving()
    {
        if (Pending) throw new InvalidOperationException("神秘人原治安结算凭据尚未确认。");
        CancelCall(); owner = null; run = raw = null; document = null; slot = 0; present = false; warningAt = 0;
    }
    internal void Release() => SessionLeaving();

    private bool SameOwner() => ReferenceEquals(WorkroomDriver.Current, driver) && owner != null &&
        ReferenceEquals(NativeGameAccess.ExistingStore, owner) && owner.runID == run && owner.saveSlotId == slot &&
        driver.Storage.SessionMatches(owner) && driver.SaveSession.Current(owner);
    private static bool HasKey(PlayerStore store) => store.modData != null && store.modData.ContainsKey(MysteriousContactV1Codec.SaveKey);
    private static string? Read(PlayerStore store) => HasKey(store) ? store.modData[MysteriousContactV1Codec.SaveKey] : null;
    private bool MatchesRaw() => owner != null && HasKey(owner) == present && Read(owner) == raw;
    internal bool ValidateRaw() { try { return Ready && MatchesRaw(); } catch { return false; } }

    internal bool OwnNumber() => owner?.PhoneClientDict != null &&
        owner.PhoneClientDict.TryGetValue(PhoneNumber, out var contact) && IsOurs(contact);
    internal bool Accessible() => ValidateRaw() && driver.JiangbaiStory.ValidateRaw() &&
        driver.JiangbaiStory.ContactUnlocked && OwnNumber();
    internal void Sync(StorePhoneClient contact)
    {
        if (!Ready) return;
        var remaining = MysteriousContactRules.Remaining(document!.ReadyDay, StoreStation.GetDayCounter());
        contact.cooldownDuration = 10; contact.currentCooldown = remaining;
        contact.phoneState = remaining == 0 ? StorePhoneClient.PhoneState.Regular : StorePhoneClient.PhoneState.Cooldown;
    }

    internal Dialogue Dialog(StorePhoneClient contact)
    {
        CancelCall();
        if (!Accessible()) return PhoneDialogList.GenericCooldown(LanguageText.Get("jiangbai.contact.name"));
        Sync(contact);
        if (MysteriousContactRules.Remaining(document!.ReadyDay, StoreStation.GetDayCounter()) != 0)
            return PhoneDialogList.GenericCooldown(LanguageText.Get("jiangbai.contact.name"));
        first = new Dialogue().SetText(LanguageText.Get("jiangbai.contact.name"), LanguageText.Get("jiangbai.contact.line1"));
        last = new Dialogue().SetText(LanguageText.Get("jiangbai.contact.name"), LanguageText.Get("jiangbai.contact.line2"));
        callContact = contact;
        var expectedFirst = first; var expectedLast = last;
        first.SetNextDialogue(last);
        // Native Continue may execute an action before the text completes.
        // Both text receipts and the exact original live call are required.
        last.SetEndAction((System.Action)(Action)(() => Complete(expectedFirst, expectedLast)));
        return first;
    }

    internal void TextCompleted(DialoguePhoneUIManager manager)
    {
        var phone = PhoneUIManager.Instance;
        if (!ValidateRaw() || first == null || last == null || manager.currentDialog == null ||
            phone == null || !phone.NpcNative().isTalking || phone.NpcNative().currentNumber != PhoneNumber ||
            !ReferenceEquals(phone.currentPhoneClient, callContact) || !IsOurs(callContact)) return;
        if (manager.currentDialog.ReferenceKey() == first.ReferenceKey())
        {
            firstComplete = true; callPhone = phone; callManager = manager;
            callEpoch = manager.NpcNative().conversationEpoch; callUi = manager.ReferenceKey(); callEnded = false;
        }
        if (manager.currentDialog.ReferenceKey() == last.ReferenceKey() && firstComplete &&
            ReferenceEquals(phone, callPhone) && ReferenceEquals(manager, callManager) &&
            manager.ReferenceKey() == callUi && manager.NpcNative().conversationEpoch == callEpoch)
            lastComplete = true;
    }

    private void Complete(Dialogue expectedFirst, Dialogue expectedLast)
    {
        try
        {
            var phone = PhoneUIManager.Instance; var manager = DialoguePhoneUIManager.Instance;
            if (first?.ReferenceKey() != expectedFirst.ReferenceKey() || last?.ReferenceKey() != expectedLast.ReferenceKey() ||
                !firstComplete || !lastComplete || manager == null || !ReferenceEquals(manager, callManager) ||
                manager.ReferenceKey() != callUi || manager.currentDialog?.ReferenceKey() != expectedLast.ReferenceKey() ||
                !(manager.NpcNative().conversationEpoch == callEpoch || callEnded && manager.NpcNative().conversationEpoch == unchecked(callEpoch + 1)) ||
                phone == null || !ReferenceEquals(phone, callPhone) || !phone.NpcNative().isTalking ||
                phone.NpcNative().currentNumber != PhoneNumber || !ReferenceEquals(phone.currentPhoneClient, callContact) ||
                !IsOurs(callContact) || !Accessible() ||
                MysteriousContactRules.Remaining(document!.ReadyDay, StoreStation.GetDayCounter()) != 0) return;
            CancelCall();
            var data = owner!.secData ?? throw new InvalidOperationException("治安数据未准备好。");
            var crimes = data.crimeAmount ?? throw new InvalidOperationException("犯罪记录未准备好。");
            var before = new int[crimes.Count];
            for (var i = 0; i < before.Length; i++) before[i] = crimes[i];
            var evidence = data.evidenceLevel;
            if (!MysteriousContactRules.HasWork(before, evidence)) return;
            var day = StoreStation.GetDayCounter();
            var next = new MysteriousContactV1Codec.Document {
                Run = run!, Slot = slot, UsedDay = day, ReadyDay = MysteriousContactRules.CreateReadyDay(day)
            };
            var encoded = MysteriousContactV1Codec.Serialize(next);
            MysteriousContactV1Codec.Parse(encoded, run!, slot);
            pending = new Service { Data = data, Crimes = crimes, Before = before, Evidence = evidence, Next = next, Encoded = encoded };
            ResolveService();
        }
        catch (Exception ex) { Warn(ex); }
    }

    private void ResolveService()
    {
        if (pending == null || resolving) return;
        resolving = true;
        try
        {
            var operation = pending;
            if (!SameOwner() || !ReferenceEquals(owner!.secData, operation.Data) ||
                !ReferenceEquals(operation.Data.crimeAmount, operation.Crimes) || operation.Crimes.Count != operation.Before.Length)
                throw new InvalidOperationException("神秘人结算时会话或治安记录变化。");
            // The original value or zero is valid after a setter throws.
            // Keep this original list and before-image across partial clearing.
            for (var i = 0; i < operation.Before.Length; i++)
                if (operation.Crimes[i] != 0 && operation.Crimes[i] != operation.Before[i])
                    throw new InvalidOperationException("结算期间出现新犯罪记录。");
            if (operation.Data.evidenceLevel != 0 && operation.Data.evidenceLevel != operation.Evidence)
                throw new InvalidOperationException("结算期间调查进度变化。");
            if (!MatchesRaw() && !(HasKey(owner) && Read(owner) == operation.Encoded))
                throw new InvalidOperationException("神秘人冷却原文变化，保留未决结算。");
            for (var i = 0; i < operation.Before.Length; i++)
                if (operation.Crimes[i] != 0) operation.Crimes[i] = 0;
            if (operation.Data.evidenceLevel != 0) operation.Data.evidenceLevel = 0;
            if (operation.Data.evidenceLevel != 0 || Enumerable.Range(0, operation.Before.Length).Any(i => operation.Crimes[i] != 0))
                throw new InvalidOperationException("治安数据尚未确认清零。");
            // ResetCrime also changes dispatch/enforcement state. Preserve state,
            // historical totals, trackers, assigned officers and all native queues.
            Exception? failure = null;
            try
            {
                owner.modData ??= new Dictionary<string, string>();
                owner.modData[MysteriousContactV1Codec.SaveKey] = operation.Encoded;
            }
            catch (Exception ex) { failure = ex; }
            if (!SameOwner() || !HasKey(owner) || Read(owner) != operation.Encoded)
                throw new InvalidOperationException("神秘人冷却发布尚未确认。", failure);
            document = operation.Next; raw = operation.Encoded; present = true; pending = null; BusinessRuntime.Wake();
        }
        catch (Exception ex) { Warn(ex); }
        finally { resolving = false; }
    }

    internal MysteriousContactHooks.EndReceipt? BeginEnd(DialoguePhoneUIManager manager)
    {
        callEnded = false;
        if (!ValidateRaw() || !firstComplete || !lastComplete || last == null ||
            !ReferenceEquals(manager, callManager) || manager.ReferenceKey() != callUi ||
            manager.currentDialog?.ReferenceKey() != last.ReferenceKey() || manager.NpcNative().conversationEpoch != callEpoch)
            return null;
        return new MysteriousContactHooks.EndReceipt(this, last, callUi, callEpoch);
    }
    internal void Ended(DialoguePhoneUIManager manager, MysteriousContactHooks.EndReceipt receipt, bool ran)
    {
        if (ran && ReferenceEquals(receipt.Runtime, this) && ValidateRaw() && firstComplete && lastComplete &&
            last?.ReferenceKey() == receipt.Line.ReferenceKey() && ReferenceEquals(manager, callManager) &&
            manager.ReferenceKey() == receipt.Ui && callUi == receipt.Ui && callEpoch == receipt.Epoch &&
            manager.currentDialog?.ReferenceKey() == receipt.Line.ReferenceKey() &&
            manager.NpcNative().conversationEpoch == unchecked(receipt.Epoch + 1))
            callEnded = true;
    }
    internal void Interrupted(DialoguePhoneUIManager manager)
    {
        if (ReferenceEquals(manager, callManager) || manager.currentDialog != null &&
            (manager.currentDialog.ReferenceKey() == first?.ReferenceKey() || manager.currentDialog.ReferenceKey() == last?.ReferenceKey()))
            CancelCall();
    }
    internal void PhoneStopped(PhoneUIManager phone)
    {
        if (ReferenceEquals(phone, callPhone) ||
            phone.NpcNative().currentNumber == PhoneNumber && ReferenceEquals(phone.currentPhoneClient, callContact))
            CancelCall();
    }
    private void CancelCall()
    {
        first = last = null; callContact = null; callPhone = null; callManager = null;
        firstComplete = lastComplete = callEnded = false; callEpoch = 0; callUi = UiReference.Zero;
    }
    internal void Warn(Exception ex)
    {
        if (NativeGameAccess.Clock < warningAt) return;
        warningAt = NativeGameAccess.Clock + 5000; Core.Log?.Warning("神秘人电话暂未完成：" + ex);
    }
}
