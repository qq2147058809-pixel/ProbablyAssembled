using System;
using System.Collections.Generic;
using PCExpansion.Logic.Npc;

namespace PCExpansion;

/// <summary>Owns one Driver's 27571 call and ten-day security-service cooldown.</summary>
internal sealed class MysteriousContactRuntime
{
    internal const long PhoneNumber = 27571;
    internal const string Id = "pcrepair.mysterious_contact_27571";
    private readonly WorkroomDriver driver;
    private PlayerStore? owner;
    private string? run;
    private int slot;
    private MysteriousContactV1Codec.Document? document;
    private long warningAt;
    private Dialogue? first, last;
    private StorePhoneClient? callContact;
    private PhoneUIManager? callPhone;
    private DialoguePhoneUIManager? callManager;
    private int callEpoch;
    private bool firstComplete, lastComplete, callEnded;

    internal MysteriousContactRuntime(WorkroomDriver driver) { this.driver = driver; }
    internal bool Ready => document != null && SameOwner();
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
        owner = store; run = store.runID; slot = store.saveSlotId; document = next;
        // An unused service has no saved cooldown. Phone-book availability is a
        // retryable native presentation concern, not a failed record admission.
        WorldChanged(store);
    }

    internal void WorldChanged(PlayerStore store)
    {
        if (!driver.Enabled || !ReferenceEquals(owner, store) || !Ready || store.PhoneClientDict == null) return;
        if (MysteriousContactHooks.Ensure(store.PhoneClientDict) is { } contact) Sync(contact);
    }

    internal bool BeforeSave() => owner == null || Ready;
    internal void PrepareRelease()
    {
        if (!BeforeSave()) throw new InvalidOperationException("神秘人电话会话已变化，不能退役。");
    }
    internal void SessionLeaving()
    {
        CancelCall(); owner = null; run = null; document = null; slot = 0; warningAt = 0;
    }
    internal void Release() => SessionLeaving();

    private bool SameOwner() => ReferenceEquals(WorkroomDriver.Current, driver) && owner != null &&
        ReferenceEquals(NativeGameAccess.ExistingStore, owner) && owner.runID == run && owner.saveSlotId == slot &&
        driver.Storage.SessionMatches(owner) && driver.SaveSession.Current(owner);
    private static bool HasKey(PlayerStore store) => store.modData != null && store.modData.ContainsKey(MysteriousContactV1Codec.SaveKey);
    private static string? Read(PlayerStore store) => HasKey(store) ? store.modData[MysteriousContactV1Codec.SaveKey] : null;
    internal bool ValidateRaw() => Ready;

    internal bool OwnNumber() => owner?.PhoneClientDict != null &&
        owner.PhoneClientDict.TryGetValue(PhoneNumber, out var contact) && IsOurs(contact);
    internal bool Accessible() => driver.Enabled && ValidateRaw() && driver.JiangbaiStory.ContactUnlocked && OwnNumber();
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
            callEpoch = manager.NpcNative().conversationEpoch; callEnded = false;
        }
        if (manager.currentDialog.ReferenceKey() == last.ReferenceKey() && firstComplete &&
            ReferenceEquals(phone, callPhone) && ReferenceEquals(manager, callManager) &&
            manager.NpcNative().conversationEpoch == callEpoch)
            lastComplete = true;
    }

    private void Complete(Dialogue expectedFirst, Dialogue expectedLast)
    {
        var phone = PhoneUIManager.Instance; var manager = DialoguePhoneUIManager.Instance;
        if (first?.ReferenceKey() != expectedFirst.ReferenceKey() || last?.ReferenceKey() != expectedLast.ReferenceKey() ||
            !firstComplete || !lastComplete || manager == null || !ReferenceEquals(manager, callManager) ||
            manager.currentDialog?.ReferenceKey() != expectedLast.ReferenceKey() ||
            !(manager.NpcNative().conversationEpoch == callEpoch || callEnded && manager.NpcNative().conversationEpoch == unchecked(callEpoch + 1)) ||
            phone == null || !ReferenceEquals(phone, callPhone) || !phone.NpcNative().isTalking ||
            phone.NpcNative().currentNumber != PhoneNumber || !ReferenceEquals(phone.currentPhoneClient, callContact) ||
            !IsOurs(callContact) || !Accessible() ||
            MysteriousContactRules.Remaining(document!.ReadyDay, StoreStation.GetDayCounter()) != 0) return;
        CancelCall();
        var data = owner!.secData ?? throw new InvalidOperationException("治安数据未准备好。");
        var crimes = data.crimeAmount ?? throw new InvalidOperationException("犯罪记录未准备好。");
        if (!MysteriousContactRules.HasWork(crimes, data.evidenceLevel)) return;
        var day = StoreStation.GetDayCounter();
        var next = new MysteriousContactV1Codec.Document {
            Run = run!, Slot = slot, UsedDay = day, ReadyDay = MysteriousContactRules.CreateReadyDay(day)
        };
        MysteriousContactV1Codec.Validate(next, run!, slot);
        var encoded = MysteriousContactV1Codec.Serialize(next);
        owner.modData ??= new Dictionary<string, string>();
        // These are plain fields/list entries, with no native callbacks.
        // ResetCrime would also change unrelated dispatch/enforcement state.
        for (var i = 0; i < crimes.Count; i++) crimes[i] = 0;
        data.evidenceLevel = 0;
        owner.modData[MysteriousContactV1Codec.SaveKey] = encoded;
        document = next;
        BusinessRuntime.Wake();
    }

    internal MysteriousContactHooks.EndReceipt? BeginEnd(DialoguePhoneUIManager manager)
    {
        callEnded = false;
        if (!ValidateRaw() || !firstComplete || !lastComplete || last == null ||
            !ReferenceEquals(manager, callManager) ||
            manager.currentDialog?.ReferenceKey() != last.ReferenceKey() || manager.NpcNative().conversationEpoch != callEpoch)
            return null;
        return new MysteriousContactHooks.EndReceipt(this, last, callEpoch);
    }
    internal void Ended(DialoguePhoneUIManager manager, MysteriousContactHooks.EndReceipt receipt, bool ran)
    {
        if (ran && ReferenceEquals(receipt.Runtime, this) && ValidateRaw() && firstComplete && lastComplete &&
            last?.ReferenceKey() == receipt.Line.ReferenceKey() && ReferenceEquals(manager, callManager) &&
            callEpoch == receipt.Epoch &&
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
        firstComplete = lastComplete = callEnded = false; callEpoch = 0;
    }
    internal void Warn(Exception ex)
    {
        if (NativeGameAccess.Clock < warningAt) return;
        warningAt = NativeGameAccess.Clock + 5000; Core.Log?.Warning("神秘人电话暂未完成：" + ex);
    }
}
