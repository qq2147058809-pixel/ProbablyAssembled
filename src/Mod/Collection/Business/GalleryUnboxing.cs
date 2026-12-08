using HarmonyLib;
using UnityEngine;

namespace PCExpansion;

internal static class GalleryUnboxing
{
    private static int Choose(int count) => Random.Range(0, count);

    internal static bool Open(WorkroomDriver owner, string recordId, long epoch)
    {
        if (!Current(owner, epoch)) return false;
        var opened = GalleryCustody.TryOpen(recordId, epoch, Choose, out var exhibit);
        Feedback(owner, epoch, opened, exhibit);
        return opened;
    }

    private static bool Current(WorkroomDriver owner, long epoch) =>
        ReferenceEquals(owner, WorkroomDriver.Current) && owner.Enabled &&
        owner.Storage.State.Epoch == epoch && owner.Storage.State.SameOwner();

    private static void Feedback(WorkroomDriver owner, long epoch, bool opened, (string Id, bool Warning) exhibit)
    {
        if (!Current(owner, epoch)) return;
        OperationNotices.Feedback(() => OperationNotices.Show(!opened ? LanguageText.Get("collection.ui.failed") :
            exhibit.Warning ? LanguageText.Get("collection.ui.committed_with_warning") :
            LanguageText.Get("collection.acquisition.unboxed", GalleryItemDefinitions.Name(GalleryCatalog.Find(exhibit.Id)))));
    }

    [HarmonyPatch(typeof(ItemMouseDoubleClickHandler), "DoubleClickAction", new[] { typeof(GameItem), typeof(Vector2) })]
    private static class NativeOpen
    {
        private static bool Prefix(GameItem __0)
        {
            if (__0?.identifier != GalleryCatalog.BoxId) return true;
            var owner = WorkroomDriver.Current;
            if (GalleryContent.Enabled && owner?.Enabled == true && owner.InputLease.AllowShopItem(__0) &&
                __0.parentInventory != null && GeneralHelper.IsItemOwned(__0))
            {
                var epoch = owner.Storage.State.Epoch;
                var opened = GalleryCustody.TryOpen(__0, Choose, out var exhibit);
                Feedback(owner, epoch, opened, exhibit);
            }
            return false;
        }
    }
}
