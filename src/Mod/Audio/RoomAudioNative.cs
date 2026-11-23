using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace PCExpansion;

internal static class RoomAudioNative
{
    private static readonly AccessTools.FieldRef<AudioManager> manager =
        AccessTools.StaticFieldRefAccess<AudioManager>(Field(AccessTools.DeclaredField(typeof(AudioManager), "mInstance"), typeof(AudioManager), "mInstance", typeof(AudioManager)));
    private static readonly AccessTools.FieldRef<AudioDirectory> directory =
        AccessTools.StaticFieldRefAccess<AudioDirectory>(Field(AccessTools.DeclaredField(typeof(AudioDirectory), "activeDirectory"), typeof(AudioDirectory), "activeDirectory", typeof(AudioDirectory)));

    // AudioManager.Instance creates a native manager. Borrow only the existing
    // manager; absence must never create a second music owner.
    internal static AudioManager? Manager => manager();
    internal static AudioDirectory? Directory => directory();
    internal static void ValidateBindings() { _ = manager; _ = directory; }

    internal readonly struct Observation
    {
        internal readonly bool Alive, Playing;
        internal readonly AudioClip? Clip;
        internal readonly int Cursor;
        internal Observation(bool alive, bool playing, AudioClip? clip, int cursor)
        { Alive = alive; Playing = playing; Clip = clip; Cursor = cursor; }
    }
    // Only native capabilities live here. Lease decisions stay in the original runtime.
    internal static Observation Observe(AudioSource source)
    {
        if (!UiElements.Alive(source)) return new Observation(false, false, null, 0);
        var clip = source.clip;
        return new Observation(true, source.isPlaying, clip,
            UiElements.Alive(clip) ? source.timeSamples : 0);
    }
    internal static void Pause(AudioSource source) => source.Pause();
    internal static void UnPause(AudioSource source) => source.UnPause();
    internal static void Stop(AudioSource source) => source.Stop();
    internal static void DestroyRoot(GameObject root)
    { root.SetActive(false); UnityEngine.Object.Destroy(root); }
    internal static void DestroyClip(AudioClip clip) => UnityEngine.Object.Destroy(clip);

    private static FieldInfo Field(FieldInfo? binding, Type owner, string name, Type value)
    {
        var field = binding ?? throw new MissingFieldException(owner.FullName, name);
        if (!field.IsStatic || field.FieldType != value)
            throw new InvalidOperationException("正式区域音频字段签名变化：" + owner.FullName + "." + name);
        return field;
    }
}
