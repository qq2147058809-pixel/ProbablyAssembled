using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace PCExpansion;

/// <summary>Short WAV clips are owned; official Sounds loop clips and native game clips are borrowed.</summary>
internal sealed class RoomAudioAssets
{
    private readonly Dictionary<string, AudioClip> clips = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AudioClip> loops = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AudioClip> native = new(StringComparer.Ordinal);
    private bool observingAssets, loopsChecked, assetsLoaded;
    private readonly List<AudioClip> failedClips = new();
    private readonly Dictionary<string, string> nativeNames = new(StringComparer.Ordinal)
    {
        ["module_drag"] = "SFX_Module_Drag", ["module_drop"] = "SFX_Module_Drop",
        ["module_install"] = "SFX_Module_Install", ["module_remove"] = "SFX_Module_Remove",
        ["metal_machine_drag"] = "SFX_Metal_Machinery_Drag", ["metal_machine_drop"] = "SFX_Metal_Machinery_Drop",
        ["open_machine"] = "SFX_Open_Machine", ["close_machine"] = "SFX_Close_Machine",
        ["metal_scrap_drop"] = "SFX_Metal_Scrap_Drop"
    };
    internal AudioClip Get(string name)
    {
        if (RoomAudioCatalog.IsLoop(name))
            throw new InvalidOperationException("长循环必须通过异步加载接口取得：" + name);
        if (clips.TryGetValue(name, out var cached) && UiElements.Alive(cached)) return cached;
        using var resource = typeof(Core).Assembly.GetManifestResourceStream("PCExpansion.Audio." + name + ".wav")
            ?? throw new InvalidOperationException("缺少已采用音频：" + name);
        using var buffer = new MemoryStream();
        resource.CopyTo(buffer);
        var bytes = buffer.ToArray();
        using var stream = new MemoryStream(bytes, false);
        using var reader = new BinaryReader(stream);
        if (reader.ReadUInt32() != 0x46464952 || reader.ReadUInt32() != bytes.Length - 8 || reader.ReadUInt32() != 0x45564157)
            throw new InvalidDataException("音频不是完整RIFF/WAVE：" + name);
        ushort format = 0, channels = 0, bits = 0;
        int rate = 0, offset = 0, length = 0;
        while (stream.Position + 8 <= stream.Length)
        {
            var chunk = reader.ReadUInt32(); var count = reader.ReadInt32(); var start = stream.Position;
            if (count < 0 || start + count > stream.Length) throw new InvalidDataException("音频块越界。");
            if (chunk == 0x20746d66 && count >= 16)
            {
                format = reader.ReadUInt16(); channels = reader.ReadUInt16(); rate = reader.ReadInt32();
                reader.ReadInt32(); reader.ReadUInt16(); bits = reader.ReadUInt16();
            }
            else if (chunk == 0x61746164) { offset = checked((int)start); length = count; }
            stream.Position = start + count + (count & 1);
        }
        if (format != 1 || bits != 16 || channels is not (1 or 2) || rate is < 8000 or > 48000 ||
            length <= 0 || length % (channels * 2) != 0)
            throw new InvalidDataException("音频PCM格式不受支持：" + name);
        var values = new float[length / 2];
        // Assets carry headroom so the three 0–100 controls have useful range above their defaults.
        var gain = 1 / .70f;
        for (var i = 0; i < values.Length; i++)
            values[i] = Math.Clamp((short)(bytes[offset + i * 2] | bytes[offset + i * 2 + 1] << 8) / 32768f * gain, -1, 1);
        var clip = AudioClip.Create("PCExpansion." + name, values.Length / channels, channels, rate, false);
        try
        {
            if (!clip.SetData(values, 0)) throw new InvalidOperationException("音频PCM发布失败。");
            clips[name] = clip;
            return clip;
        }
        catch (Exception creationFailure)
        {
            try { RoomAudioNative.DestroyClip(clip); }
            catch (Exception cleanupFailure)
            {
                failedClips.Add(clip);
                throw new AggregateException("区域短音频创建失败，原片段仍待清理。", creationFailure, cleanupFailure);
            }
            throw;
        }
    }

    // Attach during Enable, before the official loader starts its asynchronous Sounds pass.
    // A later region entry can also borrow clips whose assets event has already fired.
    internal void Attach()
    {
        if (observingAssets) return;
        observingAssets = true;
        ModHook.OnModAssetsLoaded += OnAssetsLoaded;
        var mod = ModLoader.Mods.Find(value => value.Manifest.ID == "pcexpansion");
        if (mod != null && (assetsLoaded || RoomAudioCatalog.Profiles.All(profile => mod.Sounds.ContainsKey(profile.Name))))
            OnAssetsLoaded(mod);
    }

    private void OnAssetsLoaded(LoadedMod mod)
    {
        if (!observingAssets || mod.Manifest.ID != "pcexpansion" || loopsChecked) return;
        assetsLoaded = true;
        loopsChecked = true;
        try
        {
            var ready = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
            foreach (var profile in RoomAudioCatalog.Profiles)
            {
                if (!mod.Sounds.TryGetValue(profile.Name, out var clip) || !UiElements.Alive(clip))
                    throw new InvalidDataException("官方Sounds缺少区域音轨：" + profile.FileName);
                if (clip.loadState != AudioDataLoadState.Loaded || clip.channels != 2 || clip.frequency != 24000 ||
                    Math.Abs((long)clip.samples - profile.Frames) > 24)
                    throw new InvalidDataException("官方Sounds音轨元数据不符：" + profile.Name +
                        "，samples=" + clip.samples + "，channels=" + clip.channels + "，frequency=" + clip.frequency + "，state=" + clip.loadState);
                if (clip.samples != profile.Frames)
                    ModRuntime.Log?.Warning("压缩音频原生帧数有微小差异：" + profile.Name + "，预期=" + profile.Frames + "，实际=" + clip.samples);
                ready.Add(profile.Name, clip);
            }
            foreach (var pair in ready) loops.Add(pair.Key, pair.Value);
        }
        catch (Exception ex)
        {
            // Do not interrupt other mods' resource callbacks or publish a partial loop set.
            try { ModRuntime.Log?.Warning("区域循环音频暂不可用，玩法继续：" + ex.Message); }
            catch { }
        }
    }

    internal bool TryLoop(string name, out AudioClip? clip)
    {
        clip = null;
        if (!loops.TryGetValue(name, out var cached) || !UiElements.Alive(cached) ||
            cached.loadState != AudioDataLoadState.Loaded) return false;
        clip = cached;
        return true;
    }

    internal AudioClip? Native(string identifier)
    {
        if (native.TryGetValue(identifier, out var cached) && UiElements.Alive(cached)) return cached;
        var directory = RoomAudioNative.Directory;
        if (directory == null) return null;
        // HasAudioClip performs native initialization at this boundary.
        AudioClip? clip = directory.HasAudioClip(identifier) ? directory.GetAudioClip(identifier) : null;
        // Some native directory IDs differ from serialized clip names. Borrow the same audited native clip.
        if (!UiElements.Alive(clip))
        {
            var name = nativeNames.TryGetValue(identifier, out var assetName) ? assetName : identifier;
            foreach (var assets in new[] { directory.audioAsset, directory.audioAsset2, directory.audioAsset3, directory.item1, directory.item2 })
            {
                if (assets == null) continue;
                foreach (var asset in assets)
                    if (asset != null && UiElements.Alive(asset.sound) && asset.sound.name == name)
                    { clip = asset.sound; break; }
                if (UiElements.Alive(clip)) break;
            }
        }
        if (UiElements.Alive(clip)) native[identifier] = clip!;
        return clip;
    }

    internal void Detach()
    {
        if (observingAssets) ModHook.OnModAssetsLoaded -= OnAssetsLoaded;
        observingAssets = false;
    }
    internal void Release()
    {
        var failures = new List<Exception>();
        try { Detach(); } catch (Exception error) { failures.Add(error); }
        loopsChecked = false;
        loops.Clear(); native.Clear(); // Borrowed clips never become our destruction candidates.
        foreach (var pair in clips.ToArray())
        {
            try
            {
                if (UiElements.Alive(pair.Value)) RoomAudioNative.DestroyClip(pair.Value);
                clips.Remove(pair.Key);
            }
            catch (Exception error) { failures.Add(error); }
        }
        foreach (var clip in failedClips.ToArray())
        {
            try
            {
                if (UiElements.Alive(clip)) RoomAudioNative.DestroyClip(clip);
                failedClips.Remove(clip);
            }
            catch (Exception error) { failures.Add(error); }
        }
        if (failures.Count > 0) throw new AggregateException("区域短音频仍待释放。", failures);
    }
}
