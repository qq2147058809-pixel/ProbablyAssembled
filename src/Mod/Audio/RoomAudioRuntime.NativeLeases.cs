using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using PCExpansion.Presentation.Workroom;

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
    private bool nativeCaptured, cassettePriority;

    private void UpdateCassettePriority()
    {
        // State 1 persists while the native deck advances to the next track.
        var deck = region == WorkroomTransition.Region.ServerRoom ? EmporiumEntry.Instance?.cassettePlayer : null;
        var playing = deck?.GetTagReadonly("CASETTE_PLAYER_STATE_INT").GetInt() == 1;
        if (playing == cassettePriority) return;
        cassettePriority = playing;
        nativeCaptured = false;
        if (!playing) return;
        var source = RoomAudioNative.Manager?.audioSourceMusic;
        var held = leases.FirstOrDefault(lease => ReferenceEquals(lease.Source, source));
        if (held != null)
        {
            var state = RoomAudioNative.Observe(held.Source);
            if (SameTrack(state, held) && !state.Playing && held.Cursor == state.Cursor)
                RoomAudioNative.UnPause(held.Source);
            leases.Remove(held);
        }
        mix.SilenceMusic();
    }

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
        RoomAudioNative.Pause(source!);
        var after = RoomAudioNative.Observe(source!);
        if (!SameTrack(after, lease) || after.Playing) leases.Remove(lease);
        else lease.Cursor = after.Cursor;
    }

    private void CaptureNative()
    {
        var manager = RoomAudioNative.Manager;
        var store = StoreSoundPlayer.Instance;
        var cassette = cassettePriority ? manager?.audioSourceMusic : null;
        if (!cassettePriority) Lease(manager?.audioSourceMusic);
        if (!ReferenceEquals(manager?.audioSourceAmbient, cassette)) Lease(manager?.audioSourceAmbient);
        if (!ReferenceEquals(store?.musicAudioSource, cassette)) Lease(store?.musicAudioSource);
        if (!ReferenceEquals(store?.ambianceAudioSource, cassette)) Lease(store?.ambianceAudioSource);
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
                // A failed pause/readback owns only a source, not an invented cursor.
                // One explicit unpause is sufficient cleanup; failures retain that source.
                RoomAudioNative.UnPause(lease.Source);
                leases.Remove(lease);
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
