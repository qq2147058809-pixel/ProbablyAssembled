using System;
using System.Collections;
using UnityEngine;

namespace PCExpansion;

// One environment owns this Unity host. A stopped host never restarts itself after failed disposal.
internal sealed class ModHost : MonoBehaviour, IModCoroutines
{
    private WorkroomDriver? driver;
    private bool processing;
    internal bool Processing => processing;

    internal static ModHost Create(WorkroomDriver driver, Action<GameObject> acquiredRoot)
    {
        var root = new GameObject("PCExpansion.ModHost");
        acquiredRoot(root); // The environment owns the root even if AddComponent or later initialization throws.
        UnityEngine.Object.DontDestroyOnLoad(root);
        var host = root.AddComponent<ModHost>() ?? throw new InvalidOperationException("Unity宿主组件创建失败。");
        host.driver = driver;
        return host;
    }
    internal void StartProcessing() => processing = true;
    internal void StopProcessing() => processing = false;
    private void Update() { if (processing) driver!.Tick(); }
    private void LateUpdate() { if (processing) driver!.LateTick(); }

    internal void Release()
    {
        StopProcessing();
        // Remove the static scheduler reference before Unity can destroy its object.
        ModRuntime.ReleaseCoroutines(this);
        StopAllCoroutines();
        driver = null;
    }
    internal static void DestroyRoot(GameObject root) => UnityEngine.Object.Destroy(root);
    object IModCoroutines.Start(IEnumerator routine) => StartCoroutine(routine);
    void IModCoroutines.Stop(object handle) => StopCoroutine((Coroutine)handle);
    object IModCoroutines.WaitRealtime(float seconds) => new WaitForSecondsRealtime(seconds);
}
