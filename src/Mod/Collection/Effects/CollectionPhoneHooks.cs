using System;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace PCExpansion;

// Weak indexes route native callbacks to the instance which created the graph.
// They do not own calls or unlock state; the session retains all cleanup resources.
internal static class CollectionPhoneHooks
{
    private sealed class Ticket
    {
        internal CollectionPhoneSession? Owner;
        internal Ticket(CollectionPhoneSession owner) { Owner = owner; }
    }
    private static readonly ConditionalWeakTable<object, Ticket> sessions = new();
    internal static void Remember(object native, CollectionPhoneSession owner)
    { sessions.Remove(native); sessions.Add(native, new Ticket(owner)); }
    internal static void Retire(object? native, CollectionPhoneSession owner)
    {
        if (native != null && sessions.TryGetValue(native, out var ticket) && ReferenceEquals(ticket.Owner, owner))
            ticket.Owner = null;
    }
    private static Ticket? Find(object? native) =>
        native != null && sessions.TryGetValue(native, out var ticket) ? ticket : null;

    [HarmonyPatch(typeof(DialoguePhoneUIManager), nameof(DialoguePhoneUIManager.DisplayClientText), new[] { typeof(Dialogue) })]
    internal static class DisplayPatch
    {
        private static void Prefix(DialoguePhoneUIManager __instance, Dialogue __0)
        {
            var owner = Find(__0)?.Owner;
            if (owner == null) return;
            try { owner.Begin(__instance, __0); }
            catch (Exception error) { Report(error); }
        }
    }

    [HarmonyPatch(typeof(DialoguePhoneUIManager), nameof(DialoguePhoneUIManager.SelectChoice), new[] { typeof(int) })]
    internal static class ConfirmPatch
    {
        private static bool Prefix(DialoguePhoneUIManager __instance, int __0)
        {
            var ticket = Find(__instance.currentDialog) ?? (__instance.currentDialog == null ? Find(__instance) : null);
            if (ticket == null) return true;
            if (ticket.Owner == null) return false;
            try { return ticket.Owner.Select(__instance, __0); }
            catch (Exception error) { Report(error); return false; }
        }
    }

    [HarmonyPatch(typeof(PhoneUIManager), nameof(PhoneUIManager.StopCall), new Type[] { })]
    internal static class StopPatch
    {
        private static void Prefix(PhoneUIManager __instance, out CollectionPhoneSession? __state)
        { __state = Find(__instance)?.Owner; __state?.PhoneStopped(__instance); }
        private static Exception? Finalizer(PhoneUIManager __instance, bool __runOriginal,
            CollectionPhoneSession? __state, Exception? __exception)
        {
            if (__state != null)
                try { __state.StopFinished(__instance, __runOriginal, __exception); }
                catch (Exception error) { Report(error); }
            return __exception;
        }
    }

    private static void Report(Exception error)
    { try { Core.Log?.Warning("0512电话回调失败：" + error.Message); } catch { } }
}
