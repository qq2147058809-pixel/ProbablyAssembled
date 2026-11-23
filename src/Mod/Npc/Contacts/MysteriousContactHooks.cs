using System;
using HarmonyLib;

namespace PCExpansion;

/// <summary>Shared native phone hooks preserve 0512 routing while 27571 calls stay with their original runtime.</summary>
internal static class MysteriousContactHooks
{
    internal sealed class EndReceipt
    {
        internal readonly MysteriousContactRuntime Runtime;
        internal readonly Dialogue Line;
        internal readonly int Epoch;
        internal EndReceipt(MysteriousContactRuntime runtime, Dialogue line, int epoch)
        { Runtime = runtime; Line = line; Epoch = epoch; }
    }
    private static StorePhoneClient? reportedConflict;
    internal static StorePhoneClient? Ensure(System.Collections.Generic.Dictionary<long, StorePhoneClient>? contacts)
    {
        if (contacts == null) throw new InvalidOperationException("电话簿尚未初始化。");
        if (contacts.ContainsKey(MysteriousContactRuntime.PhoneNumber))
        {
            var existing = contacts[MysteriousContactRuntime.PhoneNumber];
            if (existing == null) throw new InvalidOperationException("27571电话簿记录为空，不能作为普通号码冲突处理。");
            if (!MysteriousContactRuntime.IsOurs(existing))
            {
                if (!ReferenceEquals(reportedConflict, existing))
                    Report(new InvalidOperationException("[27571/registration/number-conflict] 对应入口暂不可用，保留原联系人；后续世界事件重试。"));
                reportedConflict = existing;
                return null;
            }
            reportedConflict = null;
            existing.displayName = LanguageText.Get("jiangbai.contact.name");
            return existing;
        }
        var created = new StorePhoneClient
        {
            locID = MysteriousContactRuntime.Id, dialogFuncId = MysteriousContactRuntime.Id, displayName = LanguageText.Get("jiangbai.contact.name"),
            phoneClientType = StorePhoneClient.PhoneClientType.Supplier,
            phoneState = StorePhoneClient.PhoneState.Regular, cooldownDuration = 10, currentCooldown = 0, dialedBefore = false,
        };
        contacts.Add(MysteriousContactRuntime.PhoneNumber, created);
        reportedConflict = null;
        return created;
    }
    private static bool OwnNumber()
    {
        var contacts = PlayerStore.Instance?.PhoneClientDict;
        return contacts != null && contacts.ContainsKey(MysteriousContactRuntime.PhoneNumber) && MysteriousContactRuntime.IsOurs(contacts[MysteriousContactRuntime.PhoneNumber]);
    }
    private static void Report(Exception ex)
    {
        var runtime = WorkroomDriver.Current?.MysteriousContact;
        if (runtime != null) runtime.Warn(ex);
        else Core.Log?.Warning("神秘人电话暂未完成：" + ex);
    }

    [HarmonyPatch(typeof(StorePhoneClient), nameof(StorePhoneClient.InitPhoneClientDict), new Type[] { })]
    internal static class RegistrationPatch
    {
        private static void Postfix(ref System.Collections.Generic.Dictionary<long, StorePhoneClient> __result)
        {
            try { Ensure(__result); }
            catch (Exception error) { Core.Log?.Warning("神秘人电话登记失败：" + error); }
            try { WorkroomDriver.Current?.CollectionEffects.Phone.Register(__result); }
            catch (Exception error) { Core.Log?.Warning("收藏电话登记失败：" + error); }
        }
    }
    [HarmonyPatch(typeof(StorePhoneClient), nameof(StorePhoneClient.GetLocalizedDisplayName), new Type[] { })]
    internal static class NamePatch
    {
        private static bool Prefix(StorePhoneClient __instance, ref string __result)
        {
            if (WorkroomDriver.Current?.CollectionEffects.Phone is { } collectionPhone && collectionPhone.TryName(__instance, out var name)) { __result = name; return false; }
            if (!MysteriousContactRuntime.IsOurs(__instance)) return true;
            __result = LanguageText.Get("jiangbai.contact.name"); return false;
        }
    }
    // Cooldown-ready night reports resolve locID directly through LocHelper.
    [HarmonyPatch(typeof(LocHelper), nameof(LocHelper.GetLocalizedClientName), new[] { typeof(System.String) })]
    internal static class ReportNamePatch
    {
        private static bool Prefix(string key, ref string __result)
        {
            if (WorkroomDriver.Current?.CollectionEffects.Phone is { } collectionPhone && collectionPhone.TryLocalizedName(key, out var name)) { __result = name; return false; }
            if (Core.Clean(key) != MysteriousContactRuntime.Id) return true;
            __result = LanguageText.Get("jiangbai.contact.name");
            return false;
        }
    }
    [HarmonyPatch(typeof(StorePhoneClient), nameof(StorePhoneClient.GetCallDialog), new Type[] { })]
    internal static class DialogPatch
    {
        private static bool Prefix(StorePhoneClient __instance, ref Dialogue __result)
        {
            if (WorkroomDriver.Current?.CollectionEffects is { } effects && CollectionPhoneSession.IsOurs(__instance))
            {
                // Native StartPhoneDialog returns immediately for a null dialog.
                // If the old call could not stop, keep its owner and do not open another.
                __result = null!;
                try { if (effects.Phone.TryDialog(__instance, out var dialogue)) __result = dialogue; }
                catch (Exception error)
                {
                    effects.Report("phone-dialog", error);
                    OperationNotices.Feedback(() => OperationNotices.Show(LanguageText.Get("collection.phone.0512.dialog_failed")));
                }
                return false;
            }
            if (!MysteriousContactRuntime.IsOurs(__instance)) return true;
            __result = WorkroomDriver.Current?.MysteriousContact.Dialog(__instance) ??
                PhoneDialogList.GenericCooldown(LanguageText.Get("jiangbai.contact.name")); return false;
        }
    }
    [HarmonyPatch(typeof(StorePhoneClient), nameof(StorePhoneClient.ShownInPhoneBook), new Type[] { })]
    internal static class BookPatch
    {
        private static void Postfix(StorePhoneClient __instance, ref bool __result)
        {
            if (MysteriousContactRuntime.IsOurs(__instance)) { __result = WorkroomDriver.Current?.MysteriousContact.Accessible() == true;
                if (__result) WorkroomDriver.Current?.MysteriousContact.Sync(__instance); }
            WorkroomDriver.Current?.CollectionEffects.Phone.PhoneBook(__instance, ref __result);
        }
    }
    [HarmonyPatch(typeof(StorePhoneClient), nameof(StorePhoneClient.IsPhoneClientAtStore), new[] { typeof(System.Int64) })]
    internal static class AtStorePatch
    {
        private static bool Prefix(long number, ref bool __result)
        {
            if (WorkroomDriver.Current?.CollectionEffects.Phone is { } collectionPhone && collectionPhone.TryAtStore(number, out var atStore)) { __result = atStore; return false; }
            if (number != MysteriousContactRuntime.PhoneNumber || !OwnNumber()) return true;
            __result = false; return false;
        }
    }
    [HarmonyPatch(typeof(PhoneUIManager), nameof(PhoneUIManager.WillAnswerCall), new[] { typeof(System.Int64) })]
    internal static class AnswerPatch
    {
        private static bool Prefix(long number, ref bool __result)
        {
            if (WorkroomDriver.Current?.CollectionEffects.Phone is { } collectionPhone && collectionPhone.TryAnswer(number, out var answer)) { __result = answer; return false; }
            if (number != MysteriousContactRuntime.PhoneNumber || !OwnNumber()) return true;
            var contact = WorkroomDriver.Current?.MysteriousContact;
            if (contact?.Accessible() == true && Ensure(PlayerStore.Instance.PhoneClientDict) is { } owned) { contact.Sync(owned); return true; }
            __result = false; return false;
        }
    }
    [HarmonyPatch(typeof(PhoneUIManager), nameof(PhoneUIManager.StartPhoneDialog), new[] { typeof(System.Int64) })]
    internal static class StartPatch
    { private static bool Prefix(long currentNumber) => (WorkroomDriver.Current?.CollectionEffects.Phone.AllowStart(currentNumber) ?? true) &&
        (currentNumber != MysteriousContactRuntime.PhoneNumber || !OwnNumber() || WorkroomDriver.Current?.MysteriousContact.Accessible() == true); }
    [HarmonyPatch(typeof(DialoguePhoneUIManager), nameof(DialoguePhoneUIManager.OnCurrentTextDisplayed), new Type[] { })]
    internal static class TextPatch
    { private static void Prefix(DialoguePhoneUIManager __instance) { WorkroomDriver.Current?.MysteriousContact.TextCompleted(__instance); WorkroomDriver.Current?.CollectionEffects.Phone.TextCompleted(__instance); } }
    [HarmonyPatch(typeof(DialoguePhoneUIManager), nameof(DialoguePhoneUIManager.EndConversation), new Type[] { })]
    internal static class EndPatch
    {
        // Native phone end retains currentDialog and advances epoch. Its delayed
        // end action may run afterwards; capture only this fully displayed call.
        private static void Prefix(DialoguePhoneUIManager __instance, out EndReceipt? __state)
        { __state = WorkroomDriver.Current?.MysteriousContact.BeginEnd(__instance); }
        private static void Postfix(DialoguePhoneUIManager __instance, bool __runOriginal, EndReceipt? __state)
        { if (__state != null) __state.Runtime.Ended(__instance, __state, __runOriginal); }
    }
    [HarmonyPatch(typeof(DialoguePhoneUIManager), nameof(DialoguePhoneUIManager.InterruptDialog), new Type[] { })]
    internal static class InterruptPatch
    { private static void Prefix(DialoguePhoneUIManager __instance) { WorkroomDriver.Current?.MysteriousContact.Interrupted(__instance); WorkroomDriver.Current?.CollectionEffects.Phone.DialogueInterrupted(__instance); } }
    [HarmonyPatch(typeof(PhoneUIManager), nameof(PhoneUIManager.StopCall), new Type[] { })]
    internal static class HangupPatch
    { private static void Prefix(PhoneUIManager __instance) => WorkroomDriver.Current?.MysteriousContact.PhoneStopped(__instance); }
}
