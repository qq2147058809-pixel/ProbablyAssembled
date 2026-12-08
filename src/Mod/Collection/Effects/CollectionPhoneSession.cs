using System;
using System.Collections.Generic;

namespace PCExpansion;

// A failed stop retains its original call. A newly admitted storage epoch retires
// the old callbacks without touching the new session's native phone.
internal sealed class CollectionPhoneSession
{
    internal const long Number = 512;
    internal const string Id = "pcrepair.collection.phone.0512";
    private readonly CollectionEffectsRuntime effects;
    private long storageEpoch = -1, generation, callGeneration;
    private StorePhoneClient? reportedConflict;
    private Dialogue? dialogue;
    private DialoguePhoneUIManager? activeManager;
    private PhoneUIManager? activePhone;
    private UiReference phonePointer, managerPointer, contactPointer;
    private int conversationEpoch;
    private bool unlocked, started, textComplete, cleanupPending, observedReady, stopAttempted;
    private CollectionPresentation.Snapshot? observedPresentation;
    internal bool CleanupPending => cleanupPending;
    private static string Name => LanguageText.Get("collection.phone.0512.name");
    internal CollectionPhoneSession(CollectionEffectsRuntime effects) { this.effects = effects; }

    internal void Refresh(CollectionEffectsRuntime.Projection projection)
    {
        var changedSession = storageEpoch != projection.Epoch;
        if (!changedSession && observedReady == projection.Ready && ReferenceEquals(observedPresentation, projection.Presentation)) return;
        var previousUnlock = unlocked;
        observedReady = projection.Ready; observedPresentation = projection.Presentation;
        unlocked = projection.Ready && System.Linq.Enumerable.Any(projection.Presentation.Slots, value => value.TypeId == "pcrepair.collection.seven_dreams" && value.EverObtained);
        if (changedSession || !projection.Ready)
        {
            Invalidate();
            if (changedSession && projection.Ready) Cancel();
            else if (activePhone != null) cleanupPending = true;
        }
        if (projection.Ready) storageEpoch = projection.Epoch;
        if (projection.Ready && (changedSession || previousUnlock != unlocked) && effects.Owner?.PhoneClientDict is { } contacts)
            Register(contacts);
    }

    private bool Accessible => unlocked && !cleanupPending && effects.IsCurrent && effects.Current.Ready &&
        storageEpoch == effects.Current.Epoch && OwnNumber();
    internal static bool IsOurs(StorePhoneClient? contact) => contact != null &&
        Core.Clean(contact.locID) == Id && Core.Clean(contact.dialogFuncId) == Id;
    private bool OwnNumber() => effects.Owner?.PhoneClientDict is { } contacts &&
        contacts.TryGetValue(Number, out var contact) && IsOurs(contact);

    internal void Register(Dictionary<long, StorePhoneClient>? contacts)
    {
        if (contacts == null) return;
        if (contacts.TryGetValue(Number, out var contact))
        {
            if (contact == null) throw new InvalidOperationException("0512电话簿记录为空，不能作为普通号码冲突处理。");
            if (!IsOurs(contact))
            {
                if (!ReferenceEquals(reportedConflict, contact))
                    effects.Report("phone-number/0512/number-conflict", new InvalidOperationException("0512对应入口暂不可用，保留原联系人。"));
                reportedConflict = contact; return;
            }
            reportedConflict = null;
            Sync(contact); return;
        }
        contact = new StorePhoneClient { locID = Id, dialogFuncId = Id,
            phoneClientType = StorePhoneClient.PhoneClientType.Supplier, dialedBefore = false };
        Sync(contact); contacts.Add(Number, contact); reportedConflict = null;
    }

    private static void Sync(StorePhoneClient contact)
    {
        contact.displayName = Name;
        contact.phoneState = StorePhoneClient.PhoneState.Regular;
        contact.cooldownDuration = 0; contact.currentCooldown = 0;
    }
    internal bool TryName(StorePhoneClient contact, out string result)
    { var ours = IsOurs(contact); result = ours ? Name : ""; return ours; }
    internal bool TryLocalizedName(string key, out string result)
    { var ours = Core.Clean(key) == Id; result = ours ? Name : ""; return ours; }
    internal void PhoneBook(StorePhoneClient contact, ref bool result)
    { if (IsOurs(contact)) { result = Accessible; if (result) Sync(contact); } }
    internal bool TryAtStore(long number, out bool result)
    { result = false; return number == Number && OwnNumber(); }
    internal bool TryAnswer(long number, out bool result)
    {
        result = false;
        if (number != Number || !OwnNumber()) return false;
        result = Accessible; return true;
    }
    internal bool AllowStart(long number) => number != Number || !OwnNumber() || Accessible;

    internal bool TryDialog(StorePhoneClient contact, out Dialogue result)
    {
        result = null!;
        if (!IsOurs(contact)) return false;
        CancelSceneCall();
        if (!Accessible) { result = PhoneDialogList.GenericCooldown(Name); return true; }
        Sync(contact);
        var current = new Dialogue().SetText(Name, LanguageText.Get("collection.phone.0512.body"));
        current.AddChoice(ItemDirectory.CreateEmptyItem("pcrepair_collection_phone_choice"),
            LanguageText.Get("collection.phone.0512.confirm"), "", new Dialogue(), null);
        dialogue = current; contactPointer = contact.ReferenceKey(); callGeneration = generation;
        storageEpoch = effects.Current.Epoch;
        CollectionPhoneHooks.Remember(current, this);
        result = current; return true;
    }

    internal void Begin(DialoguePhoneUIManager manager, Dialogue expected)
    {
        var phone = PhoneUIManager.Instance;
        if (dialogue?.ReferenceKey() != expected.ReferenceKey() || !Accessible ||
            phone == null || manager == null || phone.NpcNative().currentNumber != Number ||
            phone.currentPhoneClient?.ReferenceKey() != contactPointer || !IsOurs(phone.currentPhoneClient) ||
            manager.currentDialog?.ReferenceKey() != expected.ReferenceKey()) return;
        phonePointer = phone.ReferenceKey(); managerPointer = manager.ReferenceKey();
        activePhone = phone; activeManager = manager;
        conversationEpoch = manager.NpcNative().conversationEpoch;
        callGeneration = generation; started = true; textComplete = false;
        CollectionPhoneHooks.Remember(phone, this);
        CollectionPhoneHooks.Remember(manager, this);
    }
    private bool Current(DialoguePhoneUIManager manager)
    {
        var phone = activePhone;
        return started && callGeneration == generation && dialogue != null &&
            ReferenceEquals(manager, activeManager) && manager.ReferenceKey() == managerPointer &&
            manager.currentDialog?.ReferenceKey() == dialogue.ReferenceKey() &&
            manager.NpcNative().conversationEpoch == conversationEpoch && phone != null &&
            phone.ReferenceKey() == phonePointer && phone.NpcNative().isTalking &&
            phone.NpcNative().currentNumber == Number && phone.currentPhoneClient?.ReferenceKey() == contactPointer &&
            IsOurs(phone.currentPhoneClient) && Accessible;
    }
    internal void TextCompleted(DialoguePhoneUIManager manager)
    { if (Current(manager)) textComplete = true; }

    internal bool Select(DialoguePhoneUIManager manager, int index)
    {
        if (dialogue == null || manager.currentDialog?.ReferenceKey() != dialogue.ReferenceKey())
            return !ReferenceEquals(manager, activeManager) || manager.currentDialog != null;
        try
        {
            if (index == 0 && textComplete && Current(manager) && dialogue.choices?.Count == 1)
                CancelSceneCall();
        }
        catch (Exception error) { effects.Report("phone-confirm", error); }
        return false;
    }

    private void Invalidate()
    { generation = checked(generation + 1); started = textComplete = false; }
    internal void PhoneStopped(PhoneUIManager phone)
    {
        if (!ReferenceEquals(phone, activePhone)) return;
        Invalidate(); cleanupPending = true; stopAttempted = true;
    }
    internal void DialogueInterrupted(DialoguePhoneUIManager manager)
    {
        if (!ReferenceEquals(manager, activeManager)) return;
        Invalidate(); cleanupPending = true;
    }
    internal void StopFinished(PhoneUIManager phone, bool ran, Exception? error)
    {
        if (!ReferenceEquals(phone, activePhone)) return;
        if (ran && error == null && !phone.NpcNative().isTalking) Cancel();
    }

    internal void ResetSession()
    {
        unlocked = false;
        CancelSceneCall();
        storageEpoch = -1;
    }
    internal void CancelSceneCall()
    {
        Invalidate();
        var phone = activePhone;
        var oldDialogue = dialogue;
        try
        {
            if (phone != null)
            {
                var number = phone.NpcNative().currentNumber;
                var sameCall = phone.ReferenceKey() == phonePointer &&
                    phone.currentPhoneClient?.ReferenceKey() == contactPointer && IsOurs(phone.currentPhoneClient) &&
                    ReferenceEquals(DialoguePhoneUIManager.Instance, activeManager) &&
                    (activeManager?.currentDialog == null || activeManager.currentDialog.ReferenceKey() == dialogue?.ReferenceKey()) &&
                    (number == Number || stopAttempted && number == 0);
                if (!sameCall)
                    throw new InvalidOperationException("0512原电话清理上下文已变化，保留原调用并保护其他电话。");
                cleanupPending = true; stopAttempted = true;
                phone.StopCall();
                if (!ReferenceEquals(dialogue, oldDialogue)) return;
                if (ReferenceEquals(activePhone, phone))
                    throw new InvalidOperationException("0512原停止调用尚未确认完成，保留原调用等待清理。");
            }
            Cancel();
        }
        catch { if (ReferenceEquals(dialogue, oldDialogue)) cleanupPending = true; throw; }
    }

    private void Cancel()
    {
        CollectionPhoneHooks.Retire(dialogue, this);
        CollectionPhoneHooks.Retire(activePhone, this);
        CollectionPhoneHooks.Retire(activeManager, this);
        dialogue = null; activePhone = null; activeManager = null;
        phonePointer = managerPointer = contactPointer = UiReference.Zero;
        conversationEpoch = 0; started = textComplete = cleanupPending = stopAttempted = false;
    }
}
