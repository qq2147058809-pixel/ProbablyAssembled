using System;
using UnityEngine;

namespace PCExpansion;

// A view keeps this ticket, never a mutable global 'current view'.
internal sealed class WorkroomUiContext
{
    internal readonly WorkroomDriver Owner;
    internal readonly PlayerStore Store;
    internal readonly EmporiumEntry Scene;
    internal readonly string Run;
    internal readonly int Slot, SceneHandle;
    internal readonly long Epoch, Visit, Generation;
    internal WorkroomUiContext(WorkroomDriver owner, PlayerStore store, EmporiumEntry scene, long visit, long generation)
    { Owner = owner; Store = store; Scene = scene; Run = store.runID; Slot = store.saveSlotId;
      SceneHandle = ReadSceneHandle(scene);
      Epoch = owner.Storage.State.Epoch; Visit = visit; Generation = generation; }
    private static int ReadSceneHandle(EmporiumEntry scene) => scene.gameObject.scene.handle;
    internal bool IsCurrent => Owner.OwnsUi(this);
    internal Action Bind(Action action) => () =>
    {
        try { if (IsCurrent) action(); }
        catch (Exception error) { Owner.FaultUi(error, "ui-action"); }
    };
    internal void Attach(Canvas canvas)
    {
        var binding = canvas.gameObject.AddComponent<WorkroomUiOwner>();
        binding.Context = this;
    }
}
internal sealed class WorkroomUiOwner : MonoBehaviour
{
    internal WorkroomUiContext Context = null!;
}
