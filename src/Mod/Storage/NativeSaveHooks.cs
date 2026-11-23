// Copyright © 2026 阿铭。复用须先取得作者书面许可，详见项目根目录COPYRIGHT.md。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SaveAttempt = PCExpansion.NativeSaveRuntime.SaveAttempt;
using LoadAttempt = PCExpansion.NativeSaveRuntime.LoadAttempt;
using TransitionAttempt = PCExpansion.NativeSaveRuntime.TransitionAttempt;

namespace PCExpansion;

// The official loader patches before configuration. An absent/inactive Driver
// leaves native behaviour alone. Thread-static fields below are native call
// domains, not admission owners; each captured call returns only its own scope.
internal static class NativeSaveHooks
{
    internal static NativeSaveRuntime? Active => WorkroomDriver.Current?.SaveSession;
    internal static NativeSaveRuntime RequireActive() => Active ?? throw new InvalidOperationException("保存运行时尚未配置。");
    [ThreadStatic] private static Call? currentCall;
    [ThreadStatic] private static Call? saveCall;
    [ThreadStatic] private static Call? loadCall;

    internal sealed class Call : IDisposable
    {
        internal readonly NativeSaveRuntime Runtime;
        private readonly Call? previous, previousSave, previousLoad;
        internal SaveAttempt? Save;
        internal LoadAttempt? Load;
        internal TransitionAttempt? Transition;
        internal IDisposable? Decode;
        internal bool Flag;
        private readonly object sessionToken;
        internal object? InitialOperation;
        internal bool IsCurrent => Runtime.OwnsDriver &&
            ReferenceEquals(Load?.SessionToken ?? sessionToken, Runtime.SessionToken);
        internal bool IsCurrentInitial => IsCurrent && ReferenceEquals(InitialOperation, Runtime.InitialOperation);
        internal Call(NativeSaveRuntime runtime, bool saving = false, bool loading = false)
        {
            Runtime = runtime; sessionToken = runtime.SessionToken; InitialOperation = runtime.InitialOperation;
            previous = currentCall; previousSave = saveCall; previousLoad = loadCall;
            currentCall = this;
            if (saving) saveCall = this;
            if (loading) loadCall = this;
        }
        public void Dispose()
        {
            if (ReferenceEquals(saveCall, this)) saveCall = previousSave;
            if (ReferenceEquals(loadCall, this)) loadCall = previousLoad;
            if (ReferenceEquals(currentCall, this)) currentCall = previous;
        }
    }
    internal static Call Enter(NativeSaveRuntime runtime)
    {
        if (currentCall != null && !ReferenceEquals(currentCall.Runtime, runtime))
            throw new InvalidOperationException("原生保存/加载调用尚未退出，不能借用另一Driver。");
        return new Call(runtime);
    }
    private static bool Capture(out Call? call, bool saving = false, bool loading = false)
    {
        call = null;
        var runtime = Active;
        if (currentCall != null && !ReferenceEquals(currentCall.Runtime, runtime))
        {
            currentCall.Runtime.Report("忽略已退役Driver的迟到模组回调；原版流程继续。");
            return true;
        }
        // An explicit same-Driver load may open a new call domain. Other late
        // callbacks retain their old identity and cannot borrow the new session.
        if (!loading && currentCall != null && !currentCall.IsCurrent) return true;
        if (runtime?.Enabled != true) return true;
        call = new Call(runtime, saving, loading);
        return true;
    }
    private static MethodInfo Native(string name) => AccessTools.DeclaredMethod(typeof(PlayerStore), name, Type.EmptyTypes)
        ?? throw new MissingMethodException(typeof(PlayerStore).FullName, name);
    private static IEnumerable<MethodInfo> TransitionTargets()
    {
        var targets = new[]
        {
            (typeof(EscapeUIManager), "OnMainMenu", Type.EmptyTypes),
            (typeof(GameOverUIManager), "GoToMainMenu", Type.EmptyTypes),
            (typeof(LoadGameUI), "LoadSlot", new[] { typeof(int), typeof(string) }),
            (typeof(SaveSlotElement), "LoadSlot", Type.EmptyTypes),
            (typeof(MainMenuUIController), "StartNewGameClick", Type.EmptyTypes),
            (typeof(SceneSwitcher), "StartGame", Type.EmptyTypes)
        };
        foreach (var target in targets)
            yield return (MethodInfo)ModReflect.Target(target.Item1, target.Item2, target.Item3)
                ?? throw new MissingMethodException(target.Item1.FullName, target.Item2);
    }

    internal static void ValidateBindings()
    {
        var targets = new[]
        {
            (Native("StartNewGame"), typeof(SessionPatch).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)), (Native("LoadGame"), typeof(SessionPatch).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)),
            (Native("Reset"), typeof(MenuResetPatch).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)),
            (Native("InitialSave"), typeof(InitialPatch).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)), (Native("SaveGame"), typeof(SavePatch).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)),
            (Native("WriteSlotFile"), typeof(WritePatch).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)),
            (AccessTools.DeclaredMethod(typeof(PlayerStore), "DecodeSaveItem", new[] { typeof(string), typeof(GameInventory) }), typeof(DecodePatch).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)),
            (AccessTools.DeclaredMethod(typeof(ModHook), "FireOnGameLoadedEarly", Type.EmptyTypes), typeof(EarlyPatch).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)),
            (AccessTools.DeclaredMethod(typeof(ModHook), "FireOnGameLoadedLate", Type.EmptyTypes), typeof(LatePatch).GetMethods(BindingFlags.Static | BindingFlags.NonPublic))
        };
        foreach (var target in targets.Concat(TransitionTargets().Select(method => (method, typeof(TransitionPatch).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)))))
        {
            var installed = Harmony.GetPatchInfo(target.Item1);
            var methods = installed == null ? Array.Empty<MethodInfo>() : installed.Prefixes.Concat(installed.Postfixes)
                .Concat(installed.Transpilers).Concat(installed.Finalizers).Select(patch => patch.PatchMethod).ToArray();
            foreach (var method in target.Item2
                .Where(method => method.Name is "Prefix" or "Postfix" or "Transpiler" or "Finalizer"))
                if (!methods.Contains(method)) throw new InvalidOperationException("存档接入补丁未完整安装：" + method.DeclaringType!.Name + "." + method.Name);
        }
    }

    [HarmonyPatch]
    private static class TransitionPatch
    {
        private static IEnumerable<MethodBase> TargetMethods() => TransitionTargets();
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(MethodBase __originalMethod, out Call? __state)
        {
            if (!Capture(out __state)) return false;
            return __state == null || __state.Runtime.BeginTransition(__originalMethod, out __state.Transition);
        }
        private static Exception? Finalizer(Exception? __exception, Call? __state)
        {
            if (__state == null) return __exception;
            try { return __state.Runtime.EndTransition(__exception, __state.Transition); }
            finally { __state.Dispose(); }
        }
    }

    [HarmonyPatch]
    private static class SessionPatch
    {
        private static IEnumerable<MethodBase> TargetMethods() { yield return Native("StartNewGame"); yield return Native("LoadGame"); }
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(PlayerStore __instance, MethodBase __originalMethod, out Call? __state)
        {
            if (!Capture(out __state, loading: true)) return false;
            return __state == null || __state.Runtime.BeginSession(__instance, __originalMethod, out __state.Load);
        }
        private static Exception? Finalizer(Exception? __exception, Call? __state, MethodBase __originalMethod)
        {
            if (__state == null) return __exception;
            try { return __state.Runtime.EndSession(__exception, __state.Load, __originalMethod); }
            finally { __state.Dispose(); }
        }
    }

    [HarmonyPatch]
    private static class MenuResetPatch
    {
        private static MethodBase TargetMethod() => Native("Reset");
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(PlayerStore __instance, out Call? __state)
        {
            if (!Capture(out __state)) return false;
            if (__state != null) __state.Runtime.BeginMenuReset(__instance, out __state.Flag);
            return true;
        }
        private static Exception? Finalizer(Exception? __exception, Call? __state)
        {
            if (__state == null) return __exception;
            try { return __state.Runtime.EndMenuReset(__exception, __state.Flag); }
            finally { __state.Dispose(); }
        }
    }
    [HarmonyPatch]
    private static class InitialPatch
    {
        private static MethodBase TargetMethod() => Native("InitialSave");
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(PlayerStore __instance, out Call? __state)
        {
            if (!Capture(out __state)) return false;
            if (__state == null) return true;
            var allowed = __state.Runtime.BeginInitialSave(__instance, out __state.Flag);
            if (__state.Flag) __state.InitialOperation = __state.Runtime.InitialOperation;
            return allowed;
        }
        private static Exception? Finalizer(Exception? __exception, Call? __state, PlayerStore __instance)
        {
            if (__state == null) return __exception;
            try { return __state.IsCurrentInitial ? __state.Runtime.EndInitialSave(__exception, __state.Flag, __instance) : __exception; }
            finally { __state.Dispose(); }
        }
    }
    [HarmonyPatch(typeof(ModHook), "FireOnGameLoadedEarly")]
    private static class EarlyPatch
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(out Call? __state)
        {
            if (!Capture(out __state)) return false;
            __state?.Runtime.LoadEarly(); return true;
        }
        private static Exception? Finalizer(Exception? __exception, Call? __state)
        { __state?.Dispose(); return __exception; }
    }
    [HarmonyPatch(typeof(ModHook), "FireOnGameLoadedLate")]
    private static class LatePatch
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(out Call? __state)
        {
            if (!Capture(out __state)) return false;
            __state?.Runtime.LoadLate(); return true;
        }
        private static Exception? Finalizer(Exception? __exception, Call? __state)
        { __state?.Dispose(); return __exception; }
    }
    [HarmonyPatch(typeof(PlayerStore), "DecodeSaveItem", new[] { typeof(string), typeof(GameInventory) })]
    private static class DecodePatch
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(PlayerStore __instance, out Call? __state, ref string __0)
        {
            if (!Capture(out __state)) return false;
            if (__state != null) __state.Runtime.BeginDecode(__instance, out __state.Decode, ref __0);
            return true;
        }
        private static Exception? Finalizer(Exception? __exception, Call? __state)
        {
            if (__state == null) return __exception;
            try { return __state.Runtime.EndDecode(__exception, __state.Decode); }
            finally { __state.Dispose(); }
        }
    }
    [HarmonyPatch]
    private static class SavePatch
    {
        private static MethodBase TargetMethod() => Native("SaveGame");
        [HarmonyPriority(Priority.First + 100)]
        private static bool Prefix(PlayerStore __instance, out Call? __state)
        {
            if (!Capture(out __state, saving: true)) return false;
            return __state == null || __state.Runtime.BeginSave(__instance, out __state.Save);
        }

        private static Exception? Finalizer(Exception? __exception, Call? __state)
        {
            if (__state == null) return __exception;
            try { return __state.Runtime.EndSave(__exception, __state.Save); }
            finally { __state.Dispose(); }
        }
    }
    [HarmonyPatch]
    private static class WritePatch
    {
        private static MethodBase TargetMethod() => Native("WriteSlotFile");
        [HarmonyPriority(Priority.First + 100)]
        private static bool Prefix(PlayerStore __instance, out Call? __state)
        {
            if (!Capture(out __state)) return false;
            return __state == null || __state.Runtime.BeginWrite(__instance, out __state.Flag);
        }
        private static void Postfix(Call? __state, bool __runOriginal)
        {
            if (__state?.IsCurrentInitial == true) __state.Runtime.EndWrite(__state.Flag && __runOriginal);
        }
        private static Exception? Finalizer(Exception? __exception, Call? __state)
        { __state?.Dispose(); return __exception; }
    }

}
