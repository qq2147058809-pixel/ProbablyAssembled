using System;

namespace PCExpansion;

internal enum RoomAudioRegion { Shop, Workroom, ServerRoom, Collection }

// Native playback is external. This owns only the existing gain/transition arithmetic.
internal sealed class RoomAudioMix
{
    private readonly float[] gain = new float[2], target = new float[2];
    private float fan, fans, room, ventilation;
    internal float FanTarget { get; set; }
    internal static int Percent(int value) => Math.Clamp(value, 0, 100);
    internal static float RunningGain(int running) => running == 0 ? 0 : running <= 2 ? .42f : running <= 5 ? .70f : 1;
    private static float Move(float value, float destination, float step) => Math.Abs(destination - value) <= step
        ? destination : value + Math.Sign(destination - value) * step;
    internal void SelectMusic(int index, bool newClip)
    {
        if (newClip) gain[index] = 0;
        target[0] = target[1] = 0;
        target[index] = 1;
    }
    internal void SilenceMusic()
    {
        FadeMusic();
        gain[0] = gain[1] = 0;
    }
    internal void FadeMusic() => target[0] = target[1] = 0;
    internal bool MusicSilent(int index) => gain[index] == 0 && target[index] == 0;
    internal bool Faded => MusicSilent(0) && MusicSilent(1) && room == 0 && ventilation == 0 && fans == 0;
    internal void Reset()
    {
        Array.Clear(gain, 0, gain.Length); Array.Clear(target, 0, target.Length);
        fan = fans = room = ventilation = FanTarget = 0;
    }
    internal readonly struct Frame
    {
        internal readonly float MusicA, MusicB, Room, Ventilation, Fans, Effects;
        internal Frame(float a, float b, float room, float ventilation, float fans, float effects)
        { MusicA = a; MusicB = b; Room = room; Ventilation = ventilation; Fans = fans; Effects = effects; }
    }
    internal static float NativeGain(float[] samples)
    {
        double squares = 0; float peak = 0;
        foreach (var value in samples) { squares += value * value; peak = Math.Max(peak, Math.Abs(value)); }
        var rms = Math.Sqrt(squares / samples.Length);
        return (float)Math.Min(.0631 / Math.Max(rms, .00001), .2512 / Math.Max(peak, .00001)) / .70f;
    }
    internal Frame Step(RoomAudioRegion region, float delta, bool paused, bool priority,
        float originalMusic, int musicPercent, int ambiencePercent, int effectsPercent)
    {
        delta = Math.Clamp(delta, 0, .1f);
        originalMusic = float.IsFinite(originalMusic) ? Math.Clamp(originalMusic, 0, 1) : 0;
        var musicScale = originalMusic * musicPercent / 100f * .82f;
        for (var index = 0; index < 2; index++) gain[index] = Move(gain[index], target[index], delta);
        fan = Move(fan, region == RoomAudioRegion.ServerRoom ? FanTarget : 0, delta);
        var ambienceScale = ambiencePercent / 100f;
        var workshop = region is RoomAudioRegion.Workroom or RoomAudioRegion.Collection;
        var mute = paused || priority;
        room = mute || ambiencePercent == 0 ? 0 : Move(room, workshop ? ambienceScale : 0, delta * 2);
        ventilation = mute || ambiencePercent == 0 ? 0 : Move(ventilation, region == RoomAudioRegion.ServerRoom ? ambienceScale : 0, delta * 2);
        fans = mute ? 0 : Math.Clamp(fan * ambienceScale, 0, 1);
        return new Frame(mute ? 0 : Math.Clamp(gain[0] * musicScale, 0, 1),
            mute ? 0 : Math.Clamp(gain[1] * musicScale, 0, 1), Math.Clamp(room, 0, 1),
            Math.Clamp(ventilation, 0, 1), fans,
            mute ? 0 : effectsPercent / 100f);
    }
}
