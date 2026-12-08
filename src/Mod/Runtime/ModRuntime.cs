using System;
using System.Collections;
using System.IO;

namespace PCExpansion;

// These are the host capabilities used by the Mod, not a copy of a loader API.
// Implementations run on the game thread unless a caller explicitly owns a data-only job.
internal interface IModLog
{
    void Msg(string message);
    void Warning(string message);
    void Error(string message);
}

internal interface IModPreference<T>
{
    // Edits use the native in-memory entry. The group owns the explicit disk commit.
    T Value { get; set; }
    event Action<T> Changed;
    string DisplayName { get; set; }
    string Description { get; set; }
}

internal interface IModPreferenceGroup
{
    string DisplayName { get; set; }
    IModPreference<T> CreateEntry<T>(string key, T defaultValue, string displayName, string description = "");
    void Save();
}

internal interface IModPreferences
{
    IModPreferenceGroup CreateCategory(string key, string displayName);
}

internal interface IModCoroutines
{
    // Start may advance to the first yield immediately. Stop may throw or fail to
    // dispose the iterator; callers must still reject late work by their own identity.
    object Start(IEnumerator routine);
    void Stop(object handle);
    object WaitRealtime(float seconds);
}

internal sealed class ModPaths
{
    internal string Diagnostics { get; }
    internal string AudioCache { get; }

    internal ModPaths(string contentDirectory, string userDataDirectory)
    {
        Diagnostics = Path.Combine(userDataDirectory, "PCExpansion", "Diagnostics");
        AudioCache = Path.Combine(userDataDirectory, "PCExpansion", "AudioCache");
    }
}

internal static class ModRuntime
{
    internal static IModLog? Log { get; private set; }
    internal static IModPreference<bool>? DebugLogging { get; set; }
    private static IModPreferences? preferences;
    private static IModCoroutines? coroutines;
    private static ModPaths? paths;
    internal static IModPreferences Preferences => preferences ?? throw new InvalidOperationException("Mod偏好接入尚未初始化。");
    internal static IModCoroutines Coroutines => coroutines ?? throw new InvalidOperationException("Mod协程接入尚未初始化。");
    internal static ModPaths Paths => paths ?? throw new InvalidOperationException("Mod路径尚未初始化。");
    internal static bool CoroutinesReady => coroutines != null;

    internal static void Configure(IModLog log, IModPreferences settings, ModPaths locations)
    {
        if (log == null || settings == null || locations == null) throw new ArgumentNullException("Mod运行配置不能为空。");
        Log = log; preferences = settings; paths = locations;
    }
    internal static void BindCoroutines(IModCoroutines scheduler)
    {
        if (scheduler == null) throw new ArgumentNullException(nameof(scheduler));
        if (coroutines != null && !ReferenceEquals(coroutines, scheduler))
            throw new InvalidOperationException("旧协程宿主尚未释放。");
        coroutines = scheduler;
    }
    internal static void ReleaseCoroutines(IModCoroutines scheduler)
    { if (ReferenceEquals(coroutines, scheduler)) coroutines = null; }

    internal static void Debug(string message)
    {
        if (DebugLogging?.Value ?? false) Log?.Msg(message);
    }

    internal static string Clean(string? value) =>
        string.IsNullOrEmpty(value) ? string.Empty : value.Replace("\0", string.Empty).Trim();
}
