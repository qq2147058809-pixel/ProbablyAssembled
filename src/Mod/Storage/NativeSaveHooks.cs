// Copyright © 2026 阿铭。复用须先取得作者书面许可，详见项目根目录COPYRIGHT.md。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using SaveAttempt = PCExpansion.NativeSaveRuntime.SaveAttempt;
using LoadAttempt = PCExpansion.NativeSaveRuntime.LoadAttempt;
using TransitionAttempt = PCExpansion.NativeSaveRuntime.TransitionAttempt;
using SaveRefusedException = PCExpansion.NativeSaveRuntime.SaveRefusedException;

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
        internal Call(NativeSaveRuntime runtime, bool saving = false, bool loading = false)
        {
            Runtime = runtime; previous = currentCall; previousSave = saveCall; previousLoad = loadCall;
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
            currentCall.Runtime.Report("原生保存/加载调用尚未退出，已拒绝另一Driver的重入。");
            return false;
        }
        if (runtime?.Enabled != true) return true;
        call = new Call(runtime, saving, loading);
        return true;
    }
    private static void MarkLoadMutation() => loadCall?.Runtime.MarkLoadMutation();
    private static void BeforeRotation(PlayerStore store)
    {
        if (saveCall != null) saveCall.Runtime.BeforeRotation(store);
        else if (Active?.Enabled == true) throw new SaveRefusedException();
    }
    private static void RememberRotation(string? history) => saveCall?.Runtime.RememberRotation(history);
    // Deliberate refusal must bypass the game's quarantine-and-rewrite catch.
    private static void RethrowRefusal(Exception error) { if (error is SaveRefusedException) throw error; }
    private static MethodInfo Native(string name) => AccessTools.DeclaredMethod(typeof(PlayerStore), name, Type.EmptyTypes)
        ?? throw new MissingMethodException(typeof(PlayerStore).FullName, name);
    private static MethodInfo Helper(string name) => AccessTools.DeclaredMethod(typeof(NativeSaveHooks), name)
        ?? throw new MissingMethodException(typeof(NativeSaveHooks).FullName, name);
    private static MethodInfo SaveClosure() => typeof(PlayerStore).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
        .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        .Single(method => method.Name == "<SaveGame>b__0" && method.ReturnType == typeof(void) && method.GetParameters().Length == 0);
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
            yield return AccessTools.DeclaredMethod(target.Item1, target.Item2, target.Item3)
                ?? throw new MissingMethodException(target.Item1.FullName, target.Item2);
    }

    internal static void ValidateBindings()
    {
        var targets = new[]
        {
            (Native("PreLoadStore"), typeof(PreloadPatch)),
            (Native("StartNewGame"), typeof(SessionPatch)), (Native("LoadGame"), typeof(SessionPatch)),
            (Native("LoadGame"), typeof(LoadMutationPatch)),
            (Native("Reset"), typeof(MenuResetPatch)),
            (Native("InitialSave"), typeof(InitialPatch)), (Native("SaveGame"), typeof(SavePatch)),
            (Native("WriteSlotFile"), typeof(WritePatch)), (SaveClosure(), typeof(RotationPatch)),
            (AccessTools.DeclaredMethod(typeof(PlayerStore), "DecodeSaveItem", new[] { typeof(string), typeof(GameInventory) }), typeof(DecodePatch)),
            (AccessTools.DeclaredMethod(typeof(ModHook), "FireOnGameLoadedEarly", Type.EmptyTypes), typeof(EarlyPatch)),
            (AccessTools.DeclaredMethod(typeof(ModHook), "FireOnGameLoadedLate", Type.EmptyTypes), typeof(LatePatch))
        };
        foreach (var target in targets.Concat(TransitionTargets().Select(method => (method, typeof(TransitionPatch)))))
        {
            var installed = Harmony.GetPatchInfo(target.Item1);
            var methods = installed == null ? Array.Empty<MethodInfo>() : installed.Prefixes.Concat(installed.Postfixes)
                .Concat(installed.Transpilers).Concat(installed.Finalizers).Select(patch => patch.PatchMethod).ToArray();
            foreach (var method in target.Item2.GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                .Where(method => method.Name is "Prefix" or "Postfix" or "Transpiler" or "Finalizer"))
                if (!methods.Contains(method)) throw new InvalidOperationException("保存门禁补丁未完整安装：" + target.Item2.Name + "." + method.Name);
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
    private static class PreloadPatch
    {
        private static MethodBase TargetMethod() => Native("PreLoadStore");
        private static bool Prefix(out Call? __state) => Capture(out __state);
        private static void Postfix(PlayerStore __result, Call? __state) => __state?.Runtime.CheckPreload(__result);
        private static Exception? Finalizer(Exception? __exception, Call? __state)
        { __state?.Dispose(); return __exception; }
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
    private static class LoadMutationPatch
    {
        private static MethodBase TargetMethod() => Native("LoadGame");
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var field = AccessTools.DeclaredField(typeof(PlayerStore), "saveSlotId")
                ?? throw new MissingFieldException(typeof(PlayerStore).FullName, "saveSlotId");
            var writes = 0;
            foreach (var instruction in instructions)
            {
                if (instruction.opcode == OpCodes.Stfld && Equals(instruction.operand, field))
                {
                    if (++writes == 1)
                    {
                        var marker = new CodeInstruction(OpCodes.Call, Helper(nameof(MarkLoadMutation)));
                        marker.labels.AddRange(instruction.labels); instruction.labels.Clear();
                        marker.blocks.AddRange(instruction.blocks); instruction.blocks.Clear();
                        yield return marker;
                    }
                }
                yield return instruction;
            }
            if (writes != 3) throw new InvalidOperationException("正式版LoadGame首个原生修改标记结构与已审计版本不符。");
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
            return __state == null || __state.Runtime.BeginInitialSave(__instance, out __state.Flag);
        }
        private static Exception? Finalizer(Exception? __exception, Call? __state, PlayerStore __instance)
        {
            if (__state == null) return __exception;
            try { return __state.Runtime.EndInitialSave(__exception, __state.Flag, __instance); }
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
        private static bool Prefix(PlayerStore __instance, out Call? __state)
        {
            if (!Capture(out __state)) return false;
            if (__state != null) __state.Runtime.BeginDecode(__instance, out __state.Decode);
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
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var found = 0;
            foreach (var instruction in instructions)
            {
                if (instruction.blocks.Any(block => block.blockType == ExceptionBlockType.BeginCatchBlock && block.catchType == typeof(Exception)))
                {
                    var first = new CodeInstruction(OpCodes.Dup);
                    first.labels.AddRange(instruction.labels); instruction.labels.Clear();
                    first.blocks.AddRange(instruction.blocks); instruction.blocks.Clear();
                    yield return first;
                    yield return new CodeInstruction(OpCodes.Call, Helper(nameof(RethrowRefusal)));
                    found++;
                }
                yield return instruction;
            }
            if (found != 1) throw new InvalidOperationException("正式版SaveGame通用异常处理结构与已审计版本不符。");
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
            if (__state != null) __state.Runtime.EndWrite(__state.Flag && __runOriginal);
        }
        private static Exception? Finalizer(Exception? __exception, Call? __state)
        { __state?.Dispose(); return __exception; }
    }
    [HarmonyPatch]
    private static class RotationPatch
    {
        private static MethodBase TargetMethod() => SaveClosure();
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var method = SaveClosure();
            var field = method.DeclaringType!.GetField("<>4__this", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new MissingFieldException(method.DeclaringType.FullName, "<>4__this");
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            yield return new CodeInstruction(OpCodes.Ldfld, field);
            yield return new CodeInstruction(OpCodes.Call, Helper(nameof(BeforeRotation)));
            var found = 0;
            foreach (var instruction in instructions)
            {
                yield return instruction;
                if (instruction.opcode == OpCodes.Call && instruction.operand is MethodInfo called &&
                    called.DeclaringType == typeof(SaveFiles) && called.Name == "RotateIntoHistory")
                {
                    yield return new CodeInstruction(OpCodes.Dup);
                    yield return new CodeInstruction(OpCodes.Call, Helper(nameof(RememberRotation)));
                    found++;
                }
            }
            if (found != 1) throw new InvalidOperationException("正式版保存闭包轮转结构与已审计版本不符。");
        }
    }
}
