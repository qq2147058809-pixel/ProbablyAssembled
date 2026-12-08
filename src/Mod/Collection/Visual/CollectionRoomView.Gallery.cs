#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PCExpansion.Presentation.Collection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PCExpansion;

internal sealed partial class CollectionRoomView
{
    private byte[] galleryPackage;
    private CollectionRoomAssets galleryArt;
    private GameObject galleryRowRoot, signRight, signLeft, copyControls;
    private EntryOutlineView signHover;
    private TextMeshProUGUI copyLabel;
    private readonly List<CaseView> galleryCases = new();
    private GalleryCabinet[] cabinets;
    private string selectedGalleryRecord;
    private long cabinetEpoch, cabinetRevision;
    private bool cabinetReady;

    // Accept clones its images. The same sign byte array identifies one accepted catalog.
    private void ObserveGalleryPackage()
    {
        var package = GalleryContent.TryImage("gallery_sign_right.png", out var bytes) ? bytes : null;
        if (ReferenceEquals(package, galleryPackage)) return;
        runtime.ResetPreviews();
        roomPreview = null;
        ClearGallerySigns();
        galleryArt?.Dispose();
        galleryArt = null;
        cabinets = null;
        galleryPackage = package;
        if (package != null)
        {
            var glyphs = new List<string>();
            foreach (var model in GalleryCatalog.All)
                foreach (var suffix in new[] { "name", "appearance", "title", "story" })
                    glyphs.Add(LanguageText.Get("gallery." + model.Key + "." + suffix));
            foreach (var key in new[] { "first_hall", "second_hall", "source_aye", "source_box" })
                glyphs.Add(GalleryText(key));
            foreach (var model in GalleryCatalog.All) glyphs.Add(CabinetAlias(model));
            glyphs.Add(GalleryText("copy", 123, 1, 2));
            glyphs.Add(LanguageText.Get("gallery.exhibit.note"));
            UiFonts.Require(string.Concat(glyphs) + "0123456789-");
            galleryArt = new CollectionRoomAssets();
            if (galleryRowRoot == null) BuildGalleryControls();
            signHover = new EntryOutlineView(hoverColor: new Color(1f, .82f, .2f, 1f));
            signRight = Sign(true);
            signLeft = Sign(false);
            appliedControls = null;
        }
        else if (navigation.Gallery)
        {
            navigation.Reset();
            ClearFocus();
        }
        selectedGalleryRecord = null;
        storySlot = -1;
        dirty = true;
    }

    private static string GalleryText(string key, params object[] args) =>
        LanguageText.Get("gallery.ui." + key, args);

    private void BuildGalleryControls()
    {
        galleryRowRoot = UiElements.New("GalleryCases", overview.transform);
        UiElements.Stretch(galleryRowRoot);
        foreach (var model in GalleryCatalog.All)
        {
            var index = model.Index;
            var p = CollectionRoomPresentation.GalleryCase(index);
            galleryCases.Add(BuildCase(galleryRowRoot.transform, "GalleryCase" + index,
                p.X, p.Y, p.Width, false, () => Select(index), gallery: true));
        }
        copyControls = UiElements.New("GalleryCopies", closeup.transform);
        UiElements.Place(copyControls, 612, 593, 540, 32);
        MakeButton(copyControls.transform, "PreviousCopy", "◀", 0, 0, 52, 32, () => StepCopy(-1));
        copyLabel = Label(copyControls.transform, "CopyNumber", "", 54, 0, 432, 32, 16);
        copyLabel.alignment = TextAlignmentOptions.Center;
        MakeButton(copyControls.transform, "NextCopy", "▶", 488, 0, 52, 32, () => StepCopy(1));
        appliedControls = null;
    }

    private void ClearGallerySigns()
    {
        signHover?.Dispose();
        signHover = null;
        if (!ReferenceEquals(signLeft, null)) ReleaseSign(signLeft);
        if (!ReferenceEquals(signRight, null)) ReleaseSign(signRight);
        signRight = signLeft = null;
    }

    private void ReleaseSign(GameObject sign)
    {
        if (!OwnedUiCleanup.IsAlive(sign)) return;
        buttons.Remove(sign.GetComponent<Button>());
        sign.SetActive(false);
        UnityEngine.Object.Destroy(sign);
    }

    private GameObject Sign(bool right)
    {
        var f = CollectionRoomPresentation.HallSign(right);
        var root = MakeButton(overview.transform, right ? "SecondHall" : "FirstHall", "",
            f.X, f.Y, f.Width, f.Height, () => SwitchHall(right), true);
        var sprite = galleryArt.GallerySprite(right ? "gallery_sign_right" : "gallery_sign_left");
        var image = Panel(root.transform, "Sign", 0, 0, f.Width, f.Height, Color.white);
        image.sprite = sprite;
        image.preserveAspect = true;
        var button = root.GetComponent<Button>();
        var hitBox = UiElements.Rect(root);
        var outlineRect = new Rect(f.X, f.Y, f.Width, f.Height);
        // The destination is printed on the sign. Register only its outline with the existing UI button.
        signHover.AddUiSprite(root, sprite, overview.transform,
            () => button.IsInteractable() && Input.mousePresent &&
                RectTransformUtility.RectangleContainsScreenPoint(hitBox, Input.mousePosition, null) &&
                UiPointer.Target() == root,
            () => outlineRect);
        var label = Label(root.transform, "Destination", GalleryText(right ? "second_hall" : "first_hall"),
            right ? 7 : 17, 2, f.Width - 24, f.Height - 4, 13);
        label.color = new Color(.94f, .88f, .66f, 1f);
        label.alignment = TextAlignmentOptions.Center;
        label.enableAutoSizing = true;
        label.fontSizeMin = 8;
        label.fontSizeMax = 13;
        return root;
    }

    private void SwitchHall(bool gallery)
    {
        if (gallery && !GalleryContent.Enabled || !navigation.SwitchHall(gallery)) return;
        ClearFocus();
        runtime.OpenPreview();
        selectedGalleryRecord = null;
        storySlot = -1;
        dirty = true;
        owner.RoomAudio.Play(gallery ? "collection_focus" : "collection_back");
    }

    private void UpdateHallControls()
    {
        if (galleryRowRoot == null) return;
        var enabled = galleryPackage != null;
        var second = navigation.Gallery;
        var signs = navigation.OverviewSigns(enabled);
        if (signRight != null) signRight.SetActive(signs.Right);
        if (signLeft != null) signLeft.SetActive(signs.Left);
        galleryRowRoot.SetActive(second);
        foreach (var view in cases) view.Root.SetActive(!second);
        copyControls.SetActive(false);
    }

    private void RefreshGalleryCases()
    {
        var ready = owner.CollectionEffects.Current.Ready;
        if (cabinets == null || cabinetEpoch != renderedEpoch || cabinetRevision != renderedRevision || cabinetReady != ready)
        {
            cabinets = GalleryCatalog.All.Select(_ => new GalleryCabinet()).ToArray();
            if (ready)
            {
                var state = owner.Storage.State;
                var ledger = state.Collection;
                foreach (var model in GalleryCatalog.All)
                    cabinets[model.Index].Discovered = GalleryCustody.Discovered(ledger, model.Id);
                foreach (var record in state.Items)
                {
                    var model = GalleryCatalog.Find(record.Item.Identifier);
                    if (model == null) continue;
                    var cabinet = cabinets[model.Index];
                    if (record.Place == GalleryCustody.DisplayPlace && record.Slot == model.Index.ToString(CultureInfo.InvariantCulture))
                        cabinet.Displayed = new GalleryCabinet.Copy(record.Id, record.Item.Nodes[0].UniqueId);
                    else if (record.Place is "box" or "room")
                        cabinet.Stored.Add(new GalleryCabinet.Copy(record.Id, record.Item.Nodes[0].UniqueId));
                }
            }
            cabinetEpoch = renderedEpoch;
            cabinetRevision = renderedRevision;
            cabinetReady = ready;
        }
        foreach (var model in GalleryCatalog.All)
            PaintGalleryCase(galleryCases[model.Index], model, cabinets[model.Index]);
    }

    private static string CabinetAlias(GalleryCatalog.Definition model) => model.Key switch
    {
        "raptor_x" => LanguageText.Get("gallery.raptor_x.plaque"),
        "phenom_x3_720" => LanguageText.Get("gallery.phenom_x3_720.plaque"),
        "titan_x_maxwell" => LanguageText.Get("gallery.titan_x_maxwell.plaque"),
        "gtx_1080_ti" => LanguageText.Get("gallery.gtx_1080_ti.plaque"),
        "threadripper_3990x" => LanguageText.Get("gallery.threadripper_3990x.plaque"),
        "rtx_3060_launch" => LanguageText.Get("gallery.rtx_3060_launch.plaque"),
        "rtx_5090_dual_signed" => LanguageText.Get("gallery.rtx_5090_dual_signed.plaque"),
        _ => ""
    };

    private void PaintGalleryCase(CaseView view, GalleryCatalog.Definition model, GalleryCabinet cabinet)
    {
        var year = model.Year.ToString(CultureInfo.InvariantCulture);
        var title = year;
        if (cabinet.Known)
        {
            title = year + "-" + LanguageText.Get("gallery." + model.Key + ".name");
            if (view != nearCase)
            {
                var alias = CabinetAlias(model);
                var faceWidth = view.Name.rectTransform.rect.width;
                float WidthAt(string text, float size) =>
                    view.Name.GetPreferredValues(text, float.PositiveInfinity, float.PositiveInfinity).x * size / view.Name.fontSizeMax;
                if (alias.Length > 0 && (LanguageText.LocaleCode == "zh" || WidthAt(title, 8) > faceWidth))
                    title = year + "-" + alias;
                // Keep a long full model name intact even on the narrow back row.
                var wrap = WidthAt(title, 7) > faceWidth;
                view.Name.enableWordWrapping = wrap;
                view.Name.fontSizeMin = wrap ? 5 : 7;
            }
        }
        view.Name.text = title;
        view.Unknown.gameObject.SetActive(!cabinet.Known);
        view.Silhouette.gameObject.SetActive(false);
        var displayed = cabinet.Displayed != null;
        view.Item.gameObject.SetActive(displayed);
        view.Item.sprite = displayed ? galleryArt.GallerySprite("gallery_exhibit_" + model.Key) : null;
        if (displayed) PlaceExhibit(view.Item, view.Width);
    }

    private void StepCopy(int direction)
    {
        var cabinet = cabinets[navigation.Selected];
        if (!navigation.Gallery || !navigation.Closeup || cabinet.Displayed != null || cabinet.Stored.Count < 2) return;
        selectedGalleryRecord = cabinet.Select(selectedGalleryRecord, direction).RecordId;
        runtime.OpenPreview();
        RefreshGallerySelection();
    }

    private void RefreshGallerySelection()
    {
        var model = GalleryCatalog.All[navigation.Selected];
        foreach (var entry in GalleryCatalog.All)
            galleryCases[entry.Index].Selection.SetActive(navigation.HasSelection && entry.Index == model.Index);
        if (!navigation.Closeup && !navigation.Moving) return;
        var cabinet = cabinets[model.Index];
        var copy = cabinet.Select(selectedGalleryRecord);
        selectedGalleryRecord = copy?.RecordId;
        PaintGalleryCase(nearCase, model, cabinet);
        var displayed = cabinet.Displayed != null;
        var source = GalleryText(model.Index < 3 ? "source_aye" : "source_box");
        var prefix = "gallery." + model.Key + ".";
        var status = displayed ? "Displayed" : copy != null ? "Stored" : cabinet.Known ? "External" : "Missing";
        nearStatus.text = Text(status) + " · " + source;
        if (copy != null) nearStatus.text += " · " + LanguageText.Get("workroom.convenience.instance", copy.ItemNumber);
        var section = displayed
            ? new CollectionRoomPresentation.StorySection(LanguageText.Get(prefix + "title"), LanguageText.Get(prefix + "story"))
            : cabinet.Known
                ? new CollectionRoomPresentation.StorySection(nearCase.Name.text,
                    LanguageText.Get(prefix + "appearance") + "\n\n" + LanguageText.Get("gallery.exhibit.note"))
                : new CollectionRoomPresentation.StorySection(model.Year.ToString(CultureInfo.InvariantCulture), source);
        roomPreview = copy != null && navigation.HasSelection ? runtime.Preview(model.Id, copy.RecordId, renderedEpoch) : null;
        display.gameObject.SetActive(copy != null && !displayed);
        withdraw.gameObject.SetActive(displayed);
        copyControls.SetActive(!displayed && cabinet.Stored.Count > 1);
        if (copyControls.activeSelf)
            copyLabel.text = GalleryText("copy", copy.ItemNumber, cabinet.Stored.IndexOf(copy) + 1, cabinet.Stored.Count);
        notice.text = copy == null && cabinet.Known ? Text("store_first") : "";
        LayoutCollectionActions();
        SetStory(CollectionRoomPresentation.GalleryStory(section), cases.Count + model.Index);
    }
}
