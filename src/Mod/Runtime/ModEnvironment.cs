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
    private readonly SeizureBoxItemDetails seizureBoxDetails = new();
    private readonly ConsoleFontFallback font = new();
    private WorkroomDriver? driver;
    private ModHost? host;
    private GameObject? hostRoot;
    private IModPreferenceGroup? audioPreferences;
    private const string AmdChannel = AmdPlatformContent.ModId + ":platform_v1";
    private bool amdSubscribed, gallerySubscribed;
    private bool initialized, cleanupPending, language, perks, driverStarted, hooks, audioLabels, audioAssets, hostReleased, waterLocale;
#if FORMAL_DIAGNOSTICS
    private CommandData? statusCommand;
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
        StoryContent.Initialize();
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
        if (!NativeUiHooks.Ready) ValidateWorkroomPatches();
        hostReleased = false;
        host = ModHost.Create(driver, value => hostRoot = value);
        ModRuntime.BindCoroutines(host);
        var existingEvents = StoreStation.Instance?.storeEventManager;
        if (existingEvents != null) MarketEventCatalog.Register(existingEvents);
        audioAssets = true;
        driver.RoomAudio.Attach();
        driver.SaveSession.Activate();
        audioLabels = true; LanguageText.LanguageChanged += RefreshPreferenceLabels;
        waterLocale = true; WaterDisplayLocaleSync.Attach();
        language = true; LanguageText.SetOwnerEnabled(true);
        perks = true; StartingPerks.Register();
        driverStarted = true; driver.Enable();
        SubscribeToAddonCatalogs();
        hooks = true;
        ModHook.OnModItemDirectoryInit += Register;
        ModHook.OnNewGameStarted += NewGame;
        ModHook.OnGameLoadedInit += LoadedInit;
        ModHook.OnGameLoadedLate += LoadedLate;
        seizureBoxDetails.Attach();
#if FORMAL_DIAGNOSTICS
        diagnostics!.Enable();
        statusCommand = new LambdaCommandData((Func<string>)Status, "pce-r04-status", "只读显示完整内部候选接入状态。");
        if (!QuantumConsoleProcessor.TryAddCommand(statusCommand))
        { statusCommand = null; throw new InvalidOperationException("正式状态命令已占用。"); }
#endif
        host.StartProcessing();
        Log("正式入口及保存事务校验已启用。");
    }

    internal bool TransactionsReady() => driver?.Storage.Busy != true;


    // Called after preflight accepts retirement, or after a failed initialization/enable.
    // Loader security stops may unpatch without invoking OnDisable; they are not intercepted here.
    internal void Release(bool discardConfiguration = false)
    {
#if FORMAL_DIAGNOSTICS
        diagnostics?.PrepareRelease();
#endif
        cleanupPending = true;
        host?.StopProcessing();
        // Driver.Release ends its original source context while admission is
        // still enabled, then stops its own frame processing.
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("environment.business", BusinessWork.CancelAll);
        cleanup.Run("environment.seizure-box-details", seizureBoxDetails.Detach);
        cleanup.Run("environment.driver", () =>
        {
            if (driverStarted) { driver!.Release(); driverStarted = false; }
        });
        cleanup.Run("environment.gallery-subscription", () =>
        {
            if (gallerySubscribed)
            {
                ModHelper.OffMessage(manifest.ID, GalleryContent.Channel, RegisterGallery);
                gallerySubscribed = false;
            }
            GalleryContent.Disable();
        });
        cleanup.Run("environment.amd-subscription", () =>
        {
            if (amdSubscribed) { ModHelper.OffMessage(manifest.ID, AmdChannel, RegisterAmdPlatform); amdSubscribed = false; }
        });
        cleanup.Run("environment.events", () =>
        {
            if (!hooks) return;
            ModHook.OnModItemDirectoryInit -= Register; ModHook.OnNewGameStarted -= NewGame;
            ModHook.OnGameLoadedInit -= LoadedInit; ModHook.OnGameLoadedLate -= LoadedLate; hooks = false;
        });
#if FORMAL_DIAGNOSTICS
        cleanup.Run("environment.diagnostics", () => diagnostics?.Release());
        cleanup.Run("environment.status", () => { if (statusCommand != null) { QuantumConsoleProcessor.TryRemoveCommand(statusCommand); statusCommand = null; } });
#endif
        cleanup.Run("environment.perks", () => { if (perks) { StartingPerks.Unregister(); perks = false; } });
        cleanup.Run("environment.language-event", () => { if (audioLabels) { LanguageText.LanguageChanged -= RefreshPreferenceLabels; audioLabels = false; } });
        cleanup.Run("environment.audio-assets", () => { if (audioAssets) { driver!.RoomAudio.Release(); audioAssets = false; } });
        cleanup.Run("environment.water-locale", () => { if (waterLocale) { WaterDisplayLocaleSync.Detach(); waterLocale = false; } });
        cleanup.Run("environment.language", () => { if (language) { LanguageText.SetOwnerEnabled(false); language = false; } });
        cleanup.Run("environment.catalog", catalog.Unregister);
        cleanup.Run("environment.font", font.Restore);
        cleanup.Run("environment.host-coroutines", () => { if (host != null && !hostReleased) { host.Release(); hostReleased = true; } });
        cleanup.ThrowIfFailed();
        // Retained UI may still use borrowed fallback fonts after a failed
        // cleanup. Retire our additions only once every view has released.
        UiFonts.Release();
        // Never destroy the root while a view/input owner still needs explicit cleanup.
        if (hostRoot != null) { ModHost.DestroyRoot(hostRoot); hostRoot = null; host = null; }
        driver?.SaveSession.Deactivate();
        NativeUiHooks.Invalidate();
        if (discardConfiguration && driver != null) { driver.Detach(); driver = null; initialized = false; }
        cleanupPending = false;
    }

    private void RefreshPreferenceLabels()
    {
        audioPreferences!.DisplayName = LanguageText.Get("preferences.category");
        ModRuntime.DebugLogging!.DisplayName = LanguageText.Get("preferences.debug.name");
        ModRuntime.DebugLogging.Description = LanguageText.Get("preferences.debug.description");
        driver!.RoomAudio.RefreshLabels();
        ServerRoomBrowserTheme.RefreshLabels();
    }

    private void SubscribeToAddonCatalogs()
    {
        // Prerequisites start first. Mods contains only completed loads at this point.
        if (ModLoader.IsModEnabled(GalleryContent.ModId))
        {
            ModHelper.OnMessage(manifest.ID, GalleryContent.Channel, RegisterGallery);
            gallerySubscribed = true;
        }
        ModHelper.OnMessage(manifest.ID, AmdChannel, RegisterAmdPlatform);
        amdSubscribed = true;
    }

    private void RegisterGallery(string sender, object payload)
    {
        if (sender != GalleryContent.ModId) return;
        if (payload is false) GalleryContent.Disable();
        else if (payload is IReadOnlyDictionary<string, byte[]> files)
        {
            var firstCatalog = !GalleryContent.Enabled;
            GalleryContent.Accept(files);
            ModHelper.SendMessage(manifest.ID, GalleryContent.Accepted, true);
            if (firstCatalog) driver?.NpcCommerce.GalleryEnabled();
        }
    }

    private void RegisterAmdPlatform(string sender, object payload)
    {
        if (sender != AmdPlatformContent.ModId) return;
        if (payload is false) catalog.DisableAmd();
        else if (payload is IReadOnlyDictionary<string, byte[]> files)
        {
            catalog.StageAmd(files);
            ModHelper.SendMessage(manifest.ID, "amd_platform_accepted_v1", true);
            Log("AMD 平台型号已接收。");
        }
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
        var owner = driver!.SaveSession.RequireCurrent();
        try { driver.SessionReady(owner); }
        catch (Exception error) { driver.SaveSession.Failed("模组会话接入", error); }
#if FORMAL_DIAGNOSTICS
        diagnostics?.OnLoaded(owner);
#endif
        if (driver.SessionAdmissionFailure == null) Log("工作间已绑定实际存档会话；原物保管保持。");
    }
#if FORMAL_DIAGNOSTICS
    private string Status()
    {
        font.Apply();
        var owner = driver!;
        var active = owner.Enabled && owner.SessionAdmissionFailure == null;
        var text = "正式启用=" + entryEnabled() + "；工厂=" + catalog.Ready + "/" + catalog.Count + "；" + owner.SaveSession.Status +
            "；工作间=" + (active && owner.Storage.Ready) + "；机房=" + (active && owner.ServerRoom.Ready) + "；收藏=" + (active && owner.CollectionEffects.Current.Ready);
        Log(text); return text;
    }
#endif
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
            public void Save()
            {
                // The native writer catches I/O errors and reports them synchronously through Unity.
                var prefix = "[ModConfig] " + config.ModId + ": could not write " + config.FilePath + ": ";
                string? failure = null;
                void Observe(string message, string stack, LogType type)
                {
                    if (type == LogType.Error && message.StartsWith(prefix, StringComparison.Ordinal))
                        failure = message;
                }
                Application.logMessageReceived += Observe;
                try { config.Save(); }
                finally { Application.logMessageReceived -= Observe; }
                if (failure != null) throw new IOException(failure);
            }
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
            // Same validation and OnChanged notification as the native settings window.
            // ConfigEntry.Set also writes the entire file, before our group's observed Save.
            private static readonly Func<ConfigEntry<T>, T, bool> ApplyValue =
                (Func<ConfigEntry<T>, T, bool>)(AccessTools.DeclaredMethod(typeof(ConfigEntry<T>), "ApplyValue", new[] { typeof(T) })
                    ?? throw new MissingMethodException(typeof(ConfigEntry<T>).FullName, "ApplyValue"))
                    .CreateDelegate(typeof(Func<ConfigEntry<T>, T, bool>));
            public T Value { get => entry.Value; set => ApplyValue(entry, value); }
            public event Action<T> Changed { add => entry.OnChanged += value; remove => entry.OnChanged -= value; }
        }
}
