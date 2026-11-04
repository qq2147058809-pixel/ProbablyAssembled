using System;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace PCExpansion;

/// <summary>Shared three-channel sound controls, with a neutral input tail before returning ownership.</summary>
internal sealed class RoomAudioSettingsUi
{
    private readonly WorkroomDriver owner;
    internal RoomAudioSettingsUi(WorkroomDriver owner) => this.owner = owner;
    private Canvas? canvas;
    private GameObject? reference, blocker, panel;
    private readonly Slider?[] sliders = new Slider?[3];
    private readonly TextMeshProUGUI?[] values = new TextMeshProUGUI?[3];
    private bool open, tail;
    private bool cleanupPending;
    private int neutralFrames;
    private long generation;
    private bool canRequest;
    internal bool BlocksInput => open || tail;
    internal bool CanOpen => canRequest && !cleanupPending && !BlocksInput && owner.UiStatus == WorkroomDriver.UiPhase.Active;

    internal void Open()
    {
        if (!CanOpen || owner.UiContext?.IsCurrent != true) return;
        var context = owner.UiContext;
        try
        {
            if (ReferenceEquals(canvas, null)) Build();
            if (!context.IsCurrent) return;
            EventSystem.current?.SetSelectedGameObject(null);
            if (!context.IsCurrent) return;
            Refresh();
            canvas!.gameObject.SetActive(true);
            open = true; blocker!.SetActive(true); panel!.SetActive(true);
            owner.RoomAudio.Play("open");
        }
        catch (Exception error) { owner.FaultUi(error, "audio-settings-open"); }
    }
    private static string Text(string key) => LanguageText.Get("audio." + key);
    private T Add<T>(GameObject go) where T : UnityEngine.Component =>
        go.AddComponent<T>() ?? throw new InvalidOperationException("声音设置组件未创建。");

    internal void Tick(bool visible, bool canOpen)
    {
        canRequest = visible && canOpen && !cleanupPending;
        try
        {
            if (cleanupPending) return;
            if (tail)
            {
                neutralFrames = WorkroomNativeContext.InputNeutral() ? neutralFrames + 1 : 0;
                if (neutralFrames >= 2) { tail = false; neutralFrames = 0; }
            }
            if (!visible)
            {
                if (open) Close();
                if (UiElements.Alive(canvas)) canvas!.gameObject.SetActive(false);
                return;
            }
            if (ReferenceEquals(canvas, null)) return; // Built only by the explicit speaker action.
            if (!OwnedUiCleanup.IsAlive(canvas)) throw new InvalidOperationException("声音设置界面已失效。");
            canvas!.gameObject.SetActive(true);
            WorkroomView.Fit(reference!, new Rect(0, 0, Screen.width, Screen.height));
            if (open && Input.GetKeyDown(KeyCode.Escape)) Close();
        }
        catch (Exception error) { owner.FaultUi(error, "audio-settings-frame"); }
    }
    private void Build()
    {
        owner.BeginUiBuild();
        try
        {
            var text = string.Join("", Text("entry"), Text("title"), Text("music"),
                Text("ambience"), Text("effects"), Text("hint"), Text("reset"), Text("close"), Text("speaker_hint"), "0123456789%");
            var font = UiFonts.Require((text) + (text));
            // Canvas stores sortingOrder as signed 16 bits. Above panels (32650), below transition (32700).
            canvas = UiElements.NewCanvas("PCExpansion.AudioSettings", 32690);
            owner.UiContext.Attach(canvas);
            reference = UiElements.New("AudioSettingsReference", canvas.transform);
            var referenceRect = UiElements.Rect(reference);
            referenceRect.anchorMin = referenceRect.anchorMax = referenceRect.pivot = new Vector2(.5f, .5f);
            referenceRect.sizeDelta = new Vector2(1280, 720); referenceRect.anchoredPosition = Vector2.zero;
            blocker = UiElements.Image(reference.transform, "AudioModalBlocker", new Color(0, 0, 0, .55f), true).gameObject;
            UiElements.Place(blocker, 0, 0, 1280, 720);
            panel = UiElements.Image(reference.transform, "AudioSettingsPanel", new Color(.10f, .16f, .16f, 1), true).gameObject;
            UiSurfaceAssets.Fill(panel.GetComponent<Image>(), RenderingGeometry.WindowRadius);
            UiElements.Place(panel, 390, 224, 500, 272);
            var title = UiElements.Text(panel.transform, "Title", Text("title"), font, 23, true);
            UiElements.Place(title.gameObject, 22, 10, 390, 35);
            Button(panel.transform, "CloseAudio", Text("close"), font, 418, 12, 60, 30, Close);
            var labels = new[] { "music", "ambience", "effects" };
            var context = owner.UiContext;
            for (var i = 0; i < 3; i++)
            {
                var channel = i;
                var sliderGeneration = generation;
                var y = 62 + i * 48;
                var label = UiElements.Text(panel.transform, "Channel" + i, Text(labels[i]), font, 16);
                UiElements.Place(label.gameObject, 22, y, 136, 30);
                values[i] = UiElements.Text(panel.transform, "Volume" + i, "", font, 16);
                UiElements.Place(values[i]!.gameObject, 422, y, 56, 30);
                var track = UiElements.Image(panel.transform, "Slider" + i, new Color(.27f, .35f, .32f, 1), true);
                UiSurfaceAssets.Fill(track);
                UiElements.Place(track.gameObject, 165, y + 10, 240, 12);
                var fill = UiElements.Image(track.transform, "Fill", new Color(.64f, .69f, .55f, 1), false);
                UiSurfaceAssets.Fill(fill);
                UiElements.Stretch(fill.gameObject);
                var handle = UiElements.Image(track.transform, "Handle", new Color(.82f, .82f, .68f, 1), true);
                UiSurfaceAssets.Fill(handle);
                UiElements.Place(handle.gameObject, 0, -4, 12, 20);
                var slider = Add<Slider>(track.gameObject);
                slider.direction = Slider.Direction.LeftToRight; slider.minValue = 0; slider.maxValue = 100; slider.wholeNumbers = true;
                slider.fillRect = UiElements.Rect(fill.gameObject); slider.handleRect = UiElements.Rect(handle.gameObject);
                slider.targetGraphic = handle; slider.transition = Selectable.Transition.None;
                slider.onValueChanged.AddListener(NativeGameAccess.Action<float>((Action<float>)(value =>
                    context.Bind(() =>
                    {
                        if (sliderGeneration != generation || !open) return;
                        owner.RoomAudio.Set(channel, Mathf.RoundToInt(value)); Refresh();
                    })())));
                sliders[i] = slider;
            }
            var hint = UiElements.Text(panel.transform, "Hint", Text("hint"), font, 13);
            UiElements.Place(hint.gameObject, 22, 214, 334, 40); hint.enableWordWrapping = true;
            Button(panel.transform, "ResetAudio", Text("reset"), font, 364, 220, 114, 30,
                () => { owner.RoomAudio.Set(0, 60); owner.RoomAudio.Set(1, 35); owner.RoomAudio.Set(2, 70); Refresh(); });
            Refresh(); blocker.SetActive(false); panel.SetActive(false);
            EnsureOverlay();

        }
        finally { owner.EndUiBuild(); }
    }
    internal void EnsureOverlay()
    {
        if (cleanupPending || !UiElements.Alive(canvas)) return;
        WorkroomNativeContext.ForgetLetterboxCanvases(canvas, null, null);
        WorkroomView.Overlay(canvas!);
        canvas!.sortingOrder = 32690;
    }
    private GameObject Button(Transform parent, string name, string text, TMP_FontAsset font,
        float x, float y, float width, float height, Action action)
    {
        var buttonGeneration = generation;
        var context = owner.UiContext;
        var go = UiElements.Button(canvas!, parent, name, new Color(.28f, .35f, .29f, 1), context.Bind(() =>
        {
            if (buttonGeneration != generation || !UiElements.Alive(canvas) || !canvas!.gameObject.activeInHierarchy) return;
            action();
        }));
        UiSurfaceAssets.Fill(go.GetComponent<Image>());
        UiElements.Place(go, x, y, width, height);
        var label = UiElements.Text(go.transform, "Label", text, font, 16);
        UiElements.Stretch(label.gameObject);
        return go;
    }
    private void Refresh()
    {
        var amounts = new[] { owner.RoomAudio.MusicPercent, owner.RoomAudio.AmbiencePercent, owner.RoomAudio.EffectsPercent };
        for (var i = 0; i < amounts.Length; i++)
        {
            if (sliders[i] == null || values[i] == null) continue;
            sliders[i]!.SetValueWithoutNotify(amounts[i]); values[i]!.text = amounts[i] + "%";
        }
    }
    private void Close()
    {
        if (!open) return;
        open = false; tail = true; neutralFrames = 0;
        if (UiElements.Alive(blocker)) blocker!.SetActive(false);
        if (UiElements.Alive(panel)) panel!.SetActive(false);
        owner.RoomAudio.SaveSettings(); owner.RoomAudio.Play("close");
    }
    internal void Reset()
    {
        generation++;
        canRequest = false;
        cleanupPending = true;
        if (open) owner.RoomAudio.SaveSettings();
        open = tail = false; neutralFrames = 0;
        try
        {
            if (OwnedUiCleanup.IsAlive(canvas))
            {
                canvas!.gameObject.SetActive(false);
                WorkroomNativeContext.ForgetLetterboxCanvases(canvas, null, null);
                UiElements.Forget(canvas);
                UnityEngine.Object.Destroy(canvas.gameObject);
            }
            cleanupPending = false;
        }
        catch
        {
            // The lifecycle owner must retain this UI and its input protection.
            // Returning normally would falsely report that the canvas was released.
            cleanupPending = true;
            throw;
        }
        canvas = null; reference = blocker = panel = null;
        Array.Clear(sliders, 0, sliders.Length); Array.Clear(values, 0, values.Length);
    }
}
