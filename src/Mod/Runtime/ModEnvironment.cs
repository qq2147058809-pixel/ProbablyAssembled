using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using PCExpansion.FormalR02;
using QFSW.QC;
using UnityEngine;

namespace PCExpansion;

internal static class Core
{
    internal static IModLog? Log => ModRuntime.Log;
    internal static void Debug(string message) => ModRuntime.Debug(message);
    internal static string Clean(string? value) => ModRuntime.Clean(value);
}

// Configuration lives for the Entry lifetime. Each enable acquires one host and one set of subscriptions.
internal sealed class ModEnvironment
{
    private readonly ModManifest manifest;
    private readonly ModLog log;
    private readonly Func<bool> entryEnabled;
    private readonly ItemCatalog catalog = new();
    private readonly ConsoleFontFallback font = new();
    private WorkroomDriver? driver;
    private ModHost? host;
    private GameObject? hostRoot;
    private IModPreferenceGroup? audioPreferences;
    private bool initialized, cleanupPending, language, perks, driverStarted, hooks, audioLabels, audioAssets, hostReleased;
    private CommandData? statusCommand;
    private string? lastBarrierMessage;
#if FORMAL_DIAGNOSTICS
    private NativeAcceptanceCommands? diagnostics;
#endif
    internal bool CleanupPending => cleanupPending;
    internal NativeSaveRuntime SaveSession => driver?.SaveSession ?? throw new InvalidOperationException("保存运行时尚未配置。");
    internal ModEnvironment(ModManifest manifest, ModLog log, Func<bool> entryEnabled)
    { this.manifest = manifest; this.log = log; this.entryEnabled = entryEnabled; }

    internal void Initialize()
    {
        ConfigureNativeServices();
        driver = new WorkroomDriver(entryEnabled, TransactionsReady);
        driver.RoomAudio.Initialize(audioPreferences!);
#if FORMAL_DIAGNOSTICS
        diagnostics = new NativeAcceptanceCommands(driver, catalog, entryEnabled, TransactionsReady, Log);
        driver.Diagnostics = diagnostics;
#endif
        initialized = true;
    }

    // Native configuration is a single integration seam; it creates no GameObject or frame driver.
    private void ConfigureNativeServices()
    {
        var config = ModConfig.For(manifest.ID);
        var folder = Path.GetDirectoryName(typeof(PCExpansionEntry).Assembly.Location)!;
        ModRuntime.Configure(new NativeLog(log), new NativePreferences(config), new ModPaths(folder, Path.GetDirectoryName(config.FilePath)!));
        NativeGameAccess.ValidateBindings();
        ValidateWorkroomPatches();
        StoryContent.Initialize(ModRuntime.Paths.Stories, message => Core.Log?.Warning(message));
        var preferences = ModRuntime.Preferences.CreateCategory("PCExpansion", LanguageText.Get("preferences.category"));
        ModRuntime.DebugLogging = preferences.CreateEntry("DebugLogging", false,
            LanguageText.Get("preferences.debug.name"), LanguageText.Get("preferences.debug.description"));
        audioPreferences = preferences;
        ServerRoomBrowserTheme.Initialize(preferences);
    }

    internal void Enable()
    {
        if (!initialized || driver == null) throw new InvalidOperationException("Mod配置尚未完成。");
        if (cleanupPending) throw new InvalidOperationException("旧资源尚未清理；先显式调用禁用完成原清理。");
        hostReleased = false;
        host = ModHost.Create(driver, value => hostRoot = value);
        ModRuntime.BindCoroutines(host);
        var existingEvents = StoreStation.Instance?.storeEventManager;
        if (existingEvents != null) MarketEventCatalog.Register(existingEvents);
        audioAssets = true;
        driver.RoomAudio.Attach();
        driver.SaveSession.Activate();
        language = true; LanguageText.SetOwnerEnabled(true);
        perks = true; StartingPerks.Register();
        audioLabels = true; LanguageText.LanguageChanged += RefreshPreferenceLabels;
        driverStarted = true; driver.Enable();
        hooks = true;
        ModHook.OnModItemDirectoryInit += Register;
        ModHook.OnNewGameStarted += NewGame;
        ModHook.OnGameLoadedInit += LoadedInit;
        ModHook.OnGameLoadedLate += LoadedLate;
#if FORMAL_DIAGNOSTICS
        diagnostics!.Enable();
#endif
        statusCommand = new LambdaCommandData((Func<string>)Status, "pce-r04-status", "只读显示完整内部候选接入状态。");
        if (!QuantumConsoleProcessor.TryAddCommand(statusCommand))
        { statusCommand = null; throw new InvalidOperationException("正式状态命令已占用。"); }
        host.StartProcessing();
        Log("正式入口及保存事务校验已启用。");
    }

    internal bool TransactionsReady()
    {
        if (!WorkroomDriver.RecoverProcessing() || !WorkroomDriver.RecoverRepairPublication() || driver?.StartingGifts.Pending == true) return false;
        try
        {
#if FORMAL_DIAGNOSTICS
            diagnostics?.Recover();
            if (diagnostics?.Pending == true) return false;
#endif
            return !driver!.Storage.Pending
#if FORMAL_DIAGNOSTICS
                && diagnostics?.CashPending != true
#endif
                ;
        }
        catch (Exception error)
        {
            if (lastBarrierMessage != error.Message) { lastBarrierMessage = error.Message; Log("保存/切档屏障保留：" + error.Message); }
            return false;
        }
    }


    // Called after preflight accepts retirement, or after a failed initialization/enable.
    // Loader security stops may unpatch without invoking OnDisable; they are not intercepted here.
    internal void Release(bool discardConfiguration = false)
    {
#if FORMAL_DIAGNOSTICS
        diagnostics?.PrepareRelease();
#endif
        if (!WorkroomDriver.RecoverProcessing() || driver?.CollectionRewards.BeforeSessionChange() == false || driver?.Storage.BeforeSessionChange() == false)
            throw new InvalidOperationException("处理或奖励事务原凭据未决，不能释放有效环境。");
        cleanupPending = true;
        host?.StopProcessing();
        // Driver.Release ends its original source context while admission is
        // still enabled, then stops its own frame processing.
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("environment.business", BusinessWork.CancelAll);
        cleanup.Run("environment.driver", () =>
        {
            if (driverStarted) { driver!.Release(); driverStarted = false; }
        });
        cleanup.Run("environment.events", () =>
        {
            if (!hooks) return;
            ModHook.OnModItemDirectoryInit -= Register; ModHook.OnNewGameStarted -= NewGame;
            ModHook.OnGameLoadedInit -= LoadedInit; ModHook.OnGameLoadedLate -= LoadedLate; hooks = false;
        });
#if FORMAL_DIAGNOSTICS
        cleanup.Run("environment.diagnostics", () => diagnostics?.Release());
#endif
        cleanup.Run("environment.status", () => { if (statusCommand != null) { QuantumConsoleProcessor.TryRemoveCommand(statusCommand); statusCommand = null; } });
        cleanup.Run("environment.perks", () => { if (perks) { StartingPerks.Unregister(); perks = false; } });
        cleanup.Run("environment.language-event", () => { if (audioLabels) { LanguageText.LanguageChanged -= RefreshPreferenceLabels; audioLabels = false; } });
        cleanup.Run("environment.audio-assets", () => { if (audioAssets) { driver!.RoomAudio.Release(); audioAssets = false; } });
        cleanup.Run("environment.language", () => { if (language) { LanguageText.SetOwnerEnabled(false); language = false; } });
        cleanup.Run("environment.catalog", catalog.Unregister);
        cleanup.Run("environment.font", font.Restore);
        cleanup.Run("environment.host-coroutines", () => { if (host != null && !hostReleased) { host.Release(); hostReleased = true; } });
        cleanup.ThrowIfFailed();
        // Never destroy the root while a view/input owner still needs explicit cleanup.
        if (hostRoot != null) { ModHost.DestroyRoot(hostRoot); hostRoot = null; host = null; }
        driver?.SaveSession.Deactivate();
        if (discardConfiguration && driver != null) { driver.Detach(); driver = null; initialized = false; }
        cleanupPending = false;
    }

    private void RefreshPreferenceLabels()
    {
        driver!.RoomAudio.RefreshLabels();
        ServerRoomBrowserTheme.RefreshLabels();
    }

    private void Register(ModItemDirectory directory) { catalog.Register(directory); Log("正式物品工厂已注册：" + catalog.Count); }
    private void NewGame(string scenario)
    {
        driver!.Storage.BeginLoad();
#if FORMAL_DIAGNOSTICS
        diagnostics?.OnNewGame();
#endif
        Log("观察到原生新档；等待首次保存确认会话。场景=" + scenario);
    }
    private void LoadedInit()
    {
        driver!.Storage.BeginLoad();
#if FORMAL_DIAGNOSTICS
        diagnostics?.OnLoadedInit();
#endif
    }
    private void LoadedLate()
    {
        try
        {
            var owner = driver!.SaveSession.RequireCurrent();
            driver.SessionReady(owner);
#if FORMAL_DIAGNOSTICS
            diagnostics?.OnLoaded(owner);
#endif
            Log("工作间已绑定实际存档会话；原物保管保持。");
        }
        catch (Exception error) { Log("加载后接入停止；原文保留：" + error); }
    }
    private string Status()
    {
        font.Apply();
        var text = "正式启用=" + entryEnabled() + "；工厂=" + catalog.Ready + "/" + catalog.Count + "；" + driver!.SaveSession.Status +
            "；工作间=" + (driver?.Storage.Ready == true) + "；机房=" + (driver?.ServerRoom.Ready == true) + "；收藏=" + (WorkroomDriver.Current?.CollectionEffects.Current.Ready == true);
        Log(text); return text;
    }
    private void Log(string message) => log.Log("[PCExpansion] " + message);
    private static void ValidateWorkroomPatches()
    {
        var assembly = typeof(PCExpansionEntry).Assembly;
        var owners = Harmony.GetAllPatchedMethods().Select(Harmony.GetPatchInfo).Where(info => info != null)
            .SelectMany(info => info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers))
            .Where(patch => patch.PatchMethod.DeclaringType?.Assembly == assembly).Select(patch => patch.owner).Distinct().ToArray();
        if (owners.Length != 1) throw new InvalidOperationException("官方加载器的本程序集补丁归属不唯一。");
        NativeUiHooks.ValidateInstalled(owners[0]);
    }
        private sealed class NativeLog : IModLog
        {
            private readonly ModLog log;
            internal NativeLog(ModLog value) { log = value; }
            public void Msg(string message) => log.Log(message);
            public void Warning(string message) => log.Warning(message);
            public void Error(string message) => log.Error(message);
        }

        private sealed class NativePreferences : IModPreferences
        {
            private readonly ModConfig config;
            internal NativePreferences(ModConfig value) { config = value; }
            public IModPreferenceGroup CreateCategory(string key, string displayName) =>
                new NativePreferenceGroup(config, key, displayName);
        }

        private sealed class NativePreferenceGroup : IModPreferenceGroup
        {
            private readonly ModConfig config;
            private readonly string section;
            public string DisplayName { get; set; }
            internal NativePreferenceGroup(ModConfig config, string section, string displayName)
            { this.config = config; this.section = section; DisplayName = displayName; }
            public void Save() => config.Save();
            public IModPreference<T> CreateEntry<T>(string key, T defaultValue, string displayName, string description = "")
            {
                var result = new NativePreference<T>(displayName, description);
                Func<string> label = () => result.DisplayName;
                Func<string> tooltip = () => result.Description;
                ConfigEntry entry;
                if (typeof(T) == typeof(bool))
                    entry = config.Define(key, (bool)(object)defaultValue!, section, label, tooltip, false);
                else if (typeof(T) == typeof(int))
                    entry = config.Define(key, (int)(object)defaultValue!, section, label, null, null, tooltip, false);
                else if (typeof(T) == typeof(float))
                    entry = config.Define(key, (float)(object)defaultValue!, section, label, null, null, tooltip, false);
                else if (typeof(T) == typeof(string))
                    entry = config.Define(key, (string)(object)defaultValue!, section, label, null, tooltip, false);
                else throw new NotSupportedException("正式偏好类型未接入：" + typeof(T).FullName);
                result.Bind((ConfigEntry<T>)entry);
                return result;
            }
        }

        private sealed class NativePreference<T> : IModPreference<T>
        {
            private ConfigEntry<T> entry = null!;
            public string DisplayName { get; set; }
            public string Description { get; set; }
            internal NativePreference(string label, string description)
            { DisplayName = label; Description = description; }
            internal void Bind(ConfigEntry<T> value) { entry = value; }
            public T Value { get => entry.Value; set => entry.Set(value); }
        }
}
