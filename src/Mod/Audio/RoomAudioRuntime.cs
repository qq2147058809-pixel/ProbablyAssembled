using System;
using PCExpansion.Presentation.Workroom;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEngine;

namespace PCExpansion;

/// <summary>One region audio owner; all failures are isolated from item and cash transactions.</summary>
internal sealed partial class RoomAudioRuntime
{
    private sealed class Voice
    {
        internal AudioSource Source = null!;
        internal int Priority;
        internal float Gain, AppliedVolume;
        internal string Cue = "";
    }
    private GameObject? root;
    private readonly List<GameObject> unparented = new();
    private AudioSource[] music = Array.Empty<AudioSource>(), ambience = Array.Empty<AudioSource>();
    private static readonly string[] AmbienceLoops = { "workroom_loop", "ventilation_loop", "fan_loop" };
    private readonly float[] musicVolumes = new float[2], ambienceVolumes = new float[3];
    private readonly List<Voice> voices = new();
    private readonly Dictionary<string, long> cooldown = new(StringComparer.Ordinal);
    private readonly Dictionary<UiReference, float> nativeGains = new();
    private IModPreferenceGroup? preferences;
    private bool volumeChanged;
    private IModPreference<int>? musicSetting, ambienceSetting, effectsSetting;
    private WorkroomTransition.Region region;
    private int activeMusic, mainThread, batchDepth;
    private string? batchCue;
    private long batchGeneration;
    private long warnAt, observedRevision = -1, observedStorage = -1;
    private int running;
    private int observedCash = -1;
    private bool forecastKnown, forecastUnpaid;
    private bool paused, priorityTakeover;
    private bool cleanupPending, attached, faulted;
    private bool warningLatched;
    private string? dailyCue;
    private long dailyEpoch;
    private readonly WorkroomDriver driver;
    private readonly IRoomAudioFacts facts;
    private readonly RoomAudioAssets assets = new();
    private readonly RoomAudioMix mix = new();
    private readonly HashSet<string> seen = new(StringComparer.Ordinal);
    private readonly Queue<string> eventOrder = new();
    internal RoomAudioRuntime(WorkroomDriver driver, IRoomAudioFacts facts)
    { this.driver = driver; this.facts = facts; }
    private bool Live => attached && driver.Enabled && ReferenceEquals(WorkroomDriver.Current, driver);
    internal bool CleanupPending => cleanupPending;
    internal bool Active => UiElements.Alive(root) && region != WorkroomTransition.Region.Shop;
    internal bool OnGameThread => Thread.CurrentThread.ManagedThreadId == mainThread;
    internal int MusicPercent => Percent(musicSetting?.Value ?? 60);
    internal int AmbiencePercent => Percent(ambienceSetting?.Value ?? 35);
    internal int EffectsPercent => Percent(effectsSetting?.Value ?? 70);
    private int Percent(int value) => RoomAudioMix.Percent(value);

    internal void Initialize(IModPreferenceGroup category)
    {
        RoomAudioNativePlaybackPatch.ValidateInstalled();
        RoomAudioNative.ValidateBindings();
        mainThread = Thread.CurrentThread.ManagedThreadId;
        preferences = category;
        volumeChanged = false;
        musicSetting = category.CreateEntry("RoomMusicVolume", 60, Text("music"));
        ambienceSetting = category.CreateEntry("RoomAmbienceVolume", 35, Text("ambience"));
        effectsSetting = category.CreateEntry("RoomEffectsVolume", 70, Text("effects"));

    }
    internal void Attach()
    {
        try
        {
            if (cleanupPending) Reset(false);
            assets.Attach();
            attached = true; faulted = false;
        }
        catch (Exception error) { Fail(error); }
    }
    internal void EnterRegion(WorkroomTransition.Region next)
    {
        if (!Live || !OnGameThread) return;
        try
        {
            if (cleanupPending || faulted) { Reset(false); faulted = false; }
            if (next != WorkroomTransition.Region.Shop && !UiElements.Alive(root)) Build();
            if (next == region) return;
            if (region == WorkroomTransition.Region.Collection)
                foreach (var voice in voices)
                    if (voice.Cue.StartsWith("collection_", StringComparison.Ordinal)) RoomAudioNative.Stop(voice.Source);
            region = next;
            if (region == WorkroomTransition.Region.Shop) mix.FadeMusic();
            else
            {
                observedRevision = observedStorage = -1; forecastKnown = false;
                Play("door", false);
                if (dailyCue != null && dailyEpoch == driver.Storage.State.Epoch) Play(dailyCue, false);
                dailyCue = null;
            }
        }
        catch (Exception error) { Fail(error); }
    }
    private static string Text(string key) => LanguageText.Get("audio." + key);
    internal void RefreshLabels()
    {
        if (musicSetting == null) return;
        musicSetting.DisplayName = Text("music"); ambienceSetting!.DisplayName = Text("ambience"); effectsSetting!.DisplayName = Text("effects");
    }
    internal void Set(int channel, int value)
    {
        var entry = channel == 0 ? musicSetting : channel == 1 ? ambienceSetting : effectsSetting;
        var percent = Percent(value);
        if (entry == null || entry.Value == percent) return;
        entry.Value = percent;
        volumeChanged = true;
    }
    internal void SaveSettings()
    {
        if (!volumeChanged) return;
        try { preferences!.Save(); }
        catch (System.IO.IOException ex)
        {
            Warn(ex);
            OperationNotices.Feedback(() => OperationNotices.Show(LanguageText.Get("preferences.save_failed")));
            return;
        }
        volumeChanged = false;
    }
    private AudioSource Source(string name)
    {
        var go = new GameObject("PCExpansion.Audio." + name);
        unparented.Add(go);
        go.transform.SetParent(root!.transform, false);
        unparented.Remove(go);
        var source = go.AddComponent<AudioSource>()
            ?? throw new InvalidOperationException("区域音源创建失败。");
        source.playOnAwake = false; source.spatialBlend = 0; source.volume = 0;
        source.ignoreListenerPause = false;
        return source;
    }
    private static void ApplyVolume(AudioSource source, ref float applied, float target)
    {
        if (applied == target) return;
        source.volume = target;
        applied = target;
    }
    private void Build()
    {
        Array.Clear(musicVolumes, 0, musicVolumes.Length);
        Array.Clear(ambienceVolumes, 0, ambienceVolumes.Length);
        root = new GameObject("PCExpansion.RegionAudio");
        music = new[] { Source("MusicA"), Source("MusicB") };
        ambience = new[] { Source("Room"), Source("Ventilation"), Source("Fans") };
        foreach (var source in music) source.loop = true;
        foreach (var source in ambience) source.loop = true;
        for (var i = 0; i < 6; i++) voices.Add(new Voice { Source = Source("Effect" + i) });
    }
    private bool NativePriority()
    {
        foreach (var lease in leases)
            if (UiElements.Alive(lease.Source) && lease.Source.isPlaying) return true;
        var store = StoreSoundPlayer.Instance;
        return UiElements.Alive(store?.gameOverAudioSource) && store!.gameOverAudioSource.isPlaying;
    }
    private bool SameClip(AudioClip? current, AudioClip expected) =>
        UiElements.Alive(current) && current!.ReferenceKey() == expected.ReferenceKey();

    private void BindReadyLoops()
    {
        if (region == WorkroomTransition.Region.Shop || paused || priorityTakeover) return;
        var workshopAudio = region is WorkroomTransition.Region.Workroom or WorkroomTransition.Region.Collection;
        var themeName = region == WorkroomTransition.Region.Collection ? "collection_theme_loop" :
            workshopAudio ? "workroom_theme_loop" : "serverroom_theme_loop";
        var ambienceName = workshopAudio ? "workroom_loop" : "ventilation_loop";
        // Keep the native track while the current region's actual layers are loading.
        if (!assets.TryLoop(themeName, out var theme) ||
            !assets.TryLoop(ambienceName, out _) ||
            (region == WorkroomTransition.Region.ServerRoom && !assets.TryLoop("fan_loop", out _))) return;
        if (!nativeCaptured) CaptureNative();
        if (!cassettePriority) PlayTheme(theme!);
        for (var i = 0; i < ambience.Length; i++)
        {
            if (!assets.TryLoop(AmbienceLoops[i], out var clip) || SameClip(ambience[i].clip, clip!)) continue;
            ambience[i].Stop();
            ambience[i].clip = clip;
            ambience[i].Play();
        }
    }
    private void PlayTheme(AudioClip theme)
    {
        var target = 0;
        while (target < music.Length && !SameClip(music[target].clip, theme)) target++;
        var newClip = target == music.Length;
        if (newClip)
        {
            target = 1 - activeMusic;
            music[target].Stop();
            music[target].clip = theme;
        }
        mix.SelectMusic(target, newClip);
        activeMusic = target;
        if (!music[target].isPlaying) music[target].Play();
    }
    internal void Tick()
    {
        if (!Live || !OnGameThread || faulted || cleanupPending) return;
        try
        {
            if (!UiElements.Alive(root)) return;
            var isPaused = Time.timeScale <= 0 || global::Interactable.isPaused || AudioListener.pause;
            UpdateCassettePriority();
            priorityTakeover = NativePriority();
            if (paused != isPaused)
            {
                paused = isPaused;
                foreach (var source in music.Concat(ambience).Concat(voices.Select(voice => voice.Source)))
                    if (paused) RoomAudioNative.Pause(source); else RoomAudioNative.UnPause(source);
            }
            BindReadyLoops();
            ReadRunning();
            var frame = mix.Step((RoomAudioRegion)region, Time.unscaledDeltaTime, paused, priorityTakeover,
                EmporiumOption.Instance?.musicVolume ?? 1, MusicPercent, AmbiencePercent, EffectsPercent);
            ApplyVolume(music[0], ref musicVolumes[0], frame.MusicA);
            ApplyVolume(music[1], ref musicVolumes[1], frame.MusicB);
            for (var index = 0; index < music.Length; index++)
                if (mix.MusicSilent(index) && music[index].isPlaying) RoomAudioNative.Stop(music[index]);
            ApplyVolume(ambience[0], ref ambienceVolumes[0], frame.Room);
            ApplyVolume(ambience[1], ref ambienceVolumes[1], frame.Ventilation);
            ApplyVolume(ambience[2], ref ambienceVolumes[2], frame.Fans);
            foreach (var voice in voices)
                ApplyVolume(voice.Source, ref voice.AppliedVolume, Math.Clamp(frame.Effects * voice.Gain, 0, 1));
            if (region == WorkroomTransition.Region.Shop && !paused && mix.Faded)
            {
                RestoreNative();
                if (voices.All(voice => !voice.Source.isPlaying)) Reset(false);
            }
        }
        catch (Exception error) { Fail(error); }
    }
    private void ReadRunning()
    {
        if (region != WorkroomTransition.Region.ServerRoom) return;
        var provider = facts;
        var observation = provider.Observe();
        if (!observation.Ready)
        { running = 0; mix.FanTarget = 0; observedRevision = observedStorage = -1; return; }
        if (observation.MachineRevision == observedRevision && observation.StorageRevision == observedStorage && observation.Cash == observedCash) return;
        observedRevision = observation.MachineRevision; observedStorage = observation.StorageRevision;
        observedCash = observation.Cash;
        if (!observation.HasNetworkDay) { running = 0; mix.FanTarget = 0; return; }
        var forecast = provider.Evaluate(observation);
        running = forecast.Running;
        mix.FanTarget = RoomAudioMix.RunningGain(running);
        var unpaid = forecast.Unpaid;
        if (forecastKnown && !forecastUnpaid && unpaid) Play("warning");
        forecastUnpaid = unpaid; forecastKnown = true;
    }
    internal bool Play(string cue, bool allowBatch = true)
    {
        try
        {
            if (!Live || !OnGameThread || cleanupPending || faulted ||
                paused || priorityTakeover || Time.timeScale <= 0 || global::Interactable.isPaused || AudioListener.pause || EffectsPercent == 0) return false;
            var shop = region == WorkroomTransition.Region.Shop;
            if (shop && (!RoomAudioCues.ShopCue(cue) || NativePriority())) return false;
            if (!UiElements.Alive(root))
            {
                if (!shop) return false;
                Build();
            }
            if (allowBatch && batchDepth > 0)
            { if (batchCue == null || cue == "warning") batchCue = cue; return true; }
            var now = NativeGameAccess.Clock;
            var walking = RoomAudioCues.Walking(cue);
            var throttle = RoomAudioCues.Throttle(cue);
            if (cooldown.TryGetValue(throttle, out var until) && now < until) return false;
            if (cue == "warning" && warningLatched) return false;
            // A quick direction change replaces the old steps instead of stacking two walkers.
            if (walking)
                foreach (var old in voices)
                    if (old.Cue is "collection_focus" or "collection_back") old.Source.Stop();
            if (throttle is "item_handling" or "slot_handling")
                foreach (var old in voices)
                    if (RoomAudioCues.Throttle(old.Cue) == throttle) old.Source.Stop();
            var priority = RoomAudioCues.Priority(cue);
            var selected = RoomAudioCues.ChooseVoice(voices.Select(voice =>
                new RoomAudioCues.Voice(voice.Source.isPlaying, voice.Priority)).ToArray(), priority);
            if (selected < 0) return false;
            var voice = voices[selected];
            var request = RoomAudioCues.SelectClip(cue);
            AudioClip? clip = request.Name.Length == 0 ? null : request.Native ? assets.Native(request.Name) : assets.Get(request.Name);
            if (!UiElements.Alive(clip) && RoomAudioCues.Fallback(cue) is { } fallback) clip = assets.Get(fallback);
            if (!UiElements.Alive(clip)) return false;
            voice.Source.Stop(); voice.Source.clip = clip; voice.Source.loop = false;
            var original = !clip!.name.StartsWith("PCExpansion.", StringComparison.Ordinal);
            voice.Gain = original ? NativeGain(clip) : 1;
            if (cue is "ui" or "door") voice.Gain *= .65f;
            ApplyVolume(voice.Source, ref voice.AppliedVolume, Mathf.Clamp01(EffectsPercent / 100f * voice.Gain));
            voice.Priority = priority; voice.Cue = cue; voice.Source.Play();
            cooldown[throttle] = now + RoomAudioCues.Cooldown(cue);
            if (cue == "warning") warningLatched = true;
            else if (cue != "ui") warningLatched = false;
            return true;
        }
        catch (Exception ex) { Fail(ex); return false; }
    }
    private float NativeGain(AudioClip clip)
    {
        if (nativeGains.TryGetValue(clip.ReferenceKey(), out var gain)) return gain;
        gain = .35f;
        if (clip.samples * (long)clip.channels is > 0 and < 500000)
        {
            var data = new float[clip.samples * clip.channels];
            if (clip.GetData(data, 0))
            {
                gain = RoomAudioMix.NativeGain(data);
            }
        }
        nativeGains[clip.ReferenceKey()] = gain;
        return gain;
    }
    internal void Notice(string key)
    {
        if (RoomAudioCues.Notice(key) is { } cue) Play(cue);
    }
    internal bool TryPlay(string cue, string eventId)
    {
        if (!OnGameThread || !RoomAudioCues.Supports(cue) || string.IsNullOrWhiteSpace(eventId) ||
            eventId.Length > 160 || seen.Contains(eventId) || !Play(cue)) return false;
        seen.Add(eventId); eventOrder.Enqueue(eventId);
        if (eventOrder.Count > 256) seen.Remove(eventOrder.Dequeue());
        return true;
    }
    private sealed class BatchScope : IDisposable
    {
        private readonly RoomAudioRuntime owner;
        private readonly long generation;
        private bool done;
        internal BatchScope(RoomAudioRuntime owner) { this.owner = owner; generation = owner.batchGeneration; }
        public void Dispose()
        {
            if (done) return; done = true;
            if (generation != owner.batchGeneration || owner.batchDepth <= 0) return;
            if (--owner.batchDepth != 0) return;
            var cue = owner.batchCue; owner.batchCue = null;
            if (cue != null) owner.Play(cue, false);
        }
    }
    internal IDisposable Batch() { batchDepth++; return new BatchScope(this); }
    internal void DailyNotice(bool unpaid, bool expired)
    {
        if (!unpaid && !expired) return;
        dailyCue = unpaid ? "warning" : "lease_notice"; dailyEpoch = driver.Storage.State.Epoch;
        if (Active) { Play(dailyCue); dailyCue = null; }
    }
    internal void Reset(bool clearSession = true)
    {
        cleanupPending = true;
        region = WorkroomTransition.Region.Shop;
        batchDepth = 0; batchCue = null; batchGeneration++;
        if (clearSession) { dailyCue = null; seen.Clear(); eventOrder.Clear(); }
        var failures = new List<Exception>();
        foreach (var source in music.Concat(ambience).Concat(voices.Select(voice => voice.Source)))
            try { if (UiElements.Alive(source)) RoomAudioNative.Stop(source); }
            catch (Exception error) { failures.Add(error); }
        try { RestoreNative(); } catch (Exception error) { failures.Add(error); }
        if (!ReferenceEquals(root, null))
        {
            try
            {
                if (UiElements.Alive(root)) RoomAudioNative.DestroyRoot(root!);
                root = null;
            }
            catch (Exception error) { failures.Add(error); }
        }
        if (ReferenceEquals(root, null))
        {
            music = ambience = Array.Empty<AudioSource>(); voices.Clear();
            mix.Reset(); nativeGains.Clear(); cooldown.Clear();
            paused = priorityTakeover = warningLatched = false;
            observedRevision = observedStorage = -1; observedCash = -1;
            forecastKnown = forecastUnpaid = false;
        }
        foreach (var orphan in unparented.ToArray())
        {
            try
            {
                if (UiElements.Alive(orphan)) RoomAudioNative.DestroyRoot(orphan);
                unparented.Remove(orphan);
            }
            catch (Exception error) { failures.Add(error); }
        }
        cleanupPending = !ReferenceEquals(root, null) || unparented.Count != 0 || leases.Count != 0;
        if (cleanupPending)
            throw new AggregateException("区域音频原对象仍待显式清理。", failures);
        if (failures.Count > 0) Warn(new AggregateException("区域音频已释放，但原生停止曾报告错误。", failures));
    }
    internal void Release()
    {
        attached = false;
        var failures = new List<Exception>();
        try { assets.Detach(); } catch (Exception error) { failures.Add(error); }
        try { Reset(); } catch (Exception error) { failures.Add(error); }
        // A still-owned root may still use our WAVs; do not invalidate those clips.
        if (ReferenceEquals(root, null) && unparented.Count == 0)
            try { assets.Release(); } catch (Exception error) { failures.Add(error); }
        if (failures.Count > 0) throw new AggregateException("区域音频释放未完成。", failures);
    }
    private void Fail(Exception failure)
    {
        faulted = true;
        // A failed explicit Reset/Restore already attempted this receipt once.
        // Its original resources remain reachable for the next explicit boundary.
        if (!cleanupPending) Reset(false);
        Warn(failure);
    }
    private void Warn(Exception exception)
    {
        if (NativeGameAccess.Clock < warnAt) return;
        warnAt = NativeGameAccess.Clock + 5000;
        Core.Log?.Warning("区域音频暂不可用，玩法继续：" + exception.Message);
    }
}
