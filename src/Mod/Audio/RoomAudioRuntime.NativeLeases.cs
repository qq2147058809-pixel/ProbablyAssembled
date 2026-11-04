using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PCExpansion;

internal sealed partial class RoomAudioRuntime
{
    private sealed class NativeLease
    {
        internal AudioSource Source = null!;
        internal UiReference Clip;
        internal int? Cursor;
    }
    private readonly List<NativeLease> leases = new();
    private bool nativeCaptured;

    private static bool SameTrack(RoomAudioNative.Observation observation, NativeLease lease) =>
        observation.Alive && UiElements.Alive(observation.Clip) &&
        observation.Clip!.ReferenceKey() == lease.Clip;

    private void Lease(AudioSource? source)
    {
        if (ReferenceEquals(source, null) ||
            leases.Any(lease => lease.Source.ReferenceKey() == source.ReferenceKey())) return;
        var before = RoomAudioNative.Observe(source!);
        if (!before.Alive || !before.Playing || !UiElements.Alive(before.Clip)) return;
        var lease = new NativeLease { Source = source!, Clip = before.Clip!.ReferenceKey() };
        // The receipt owns this attempt before Pause can mutate or call native code.
        leases.Add(lease);
        Exception? failure = null;
        try { RoomAudioNative.Pause(source!); }
        catch (Exception error) { failure = error; }
        try
        {
            var after = RoomAudioNative.Observe(source!);
            if (!SameTrack(after, lease) || after.Playing) leases.Remove(lease);
            else lease.Cursor = after.Cursor;
        }
        catch (Exception error) { failure = failure == null ? error : new AggregateException(failure, error); }
        if (failure != null) throw failure;
    }

    private void CaptureNative()
    {
        var manager = RoomAudioNative.Manager;
        var store = StoreSoundPlayer.Instance;
        Lease(manager?.audioSourceMusic); Lease(manager?.audioSourceAmbient);
        Lease(store?.musicAudioSource); Lease(store?.ambianceAudioSource);
        nativeCaptured = true;
    }

    internal bool HoldsNativePlayback(global::AudioManager? manager)
    {
        try
        {
            // Release runs after the business session and UI have retired. The
            // exact paused source remains ours independently of those lifetimes.
            if (!OnGameThread || manager == null || leases.Count == 0) return false;
            var current = RoomAudioNative.Manager;
            if (current == null || manager.ReferenceKey() != current.ReferenceKey()) return false;
            var source = manager.audioSourceMusic;
            if (ReferenceEquals(source, null)) return false;
            var observation = RoomAudioNative.Observe(source);
            return !observation.Playing && leases.Any(lease =>
                lease.Source.ReferenceKey() == source.ReferenceKey() && lease.Cursor.HasValue &&
                SameTrack(observation, lease) && lease.Cursor.Value == observation.Cursor);
        }
        catch (Exception error) { Warn(error); return false; }
    }

    private void RestoreNative()
    {
        var failures = new List<Exception>();
        foreach (var lease in leases.ToArray())
        {
            try
            {
                var before = RoomAudioNative.Observe(lease.Source);
                if (!SameTrack(before, lease) || before.Playing ||
                    (lease.Cursor.HasValue && before.Cursor != lease.Cursor.Value))
                { leases.Remove(lease); continue; }
                if (!lease.Cursor.HasValue)
                    throw new InvalidOperationException("原生暂停后的读回未完成，保留原音源凭据。");
                Exception? failure = null;
                try { RoomAudioNative.UnPause(lease.Source); }
                catch (Exception error) { failure = error; }
                var after = RoomAudioNative.Observe(lease.Source);
                if (!SameTrack(after, lease) || after.Playing || after.Cursor != lease.Cursor.Value)
                {
                    leases.Remove(lease);
                    if (failure != null) Warn(failure);
                }
                else throw failure ?? new InvalidOperationException("原生音源尚未恢复，保留原暂停凭据。");
            }
            catch (Exception error) { failures.Add(error); }
        }
        if (leases.Count == 0) nativeCaptured = false;
        else
        {
            cleanupPending = true;
            throw new AggregateException("原生区域音源仍待显式归还。", failures);
        }
    }
}
