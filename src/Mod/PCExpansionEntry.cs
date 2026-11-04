using System;

namespace PCExpansion;

// The official loader discovers exactly this IMod. Configuration and active Unity resources have distinct lifetimes.
public sealed class PCExpansionEntry : IMod
{
    private static PCExpansionEntry? active;
    private ModEnvironment? environment;
    private bool initialized, discardConfiguration;
    internal bool Enabled { get; private set; }
    internal bool CleanupPending => environment?.CleanupPending == true;

    public void Init(ModManifest manifest)
    {
        if (initialized || environment != null) throw new InvalidOperationException("正式入口已经配置或仍持有失败资源。");
        if (active != null && !ReferenceEquals(active, this)) throw new InvalidOperationException("已有正式入口拥有当前配置。");
        // Claim configuration before touching global services. A rejected second Entry owns nothing to clean.
        active = this;
        discardConfiguration = true;
        try
        {
            environment = new ModEnvironment(manifest, new ModLog(manifest), () => Enabled);
            environment.Initialize(); initialized = true; discardConfiguration = false;
        }
        catch (Exception failure)
        {
            // The loader does not call OnDisable after a failed Init/OnEnable.
            try { environment?.Release(discardConfiguration: true); environment = null; active = null; }
            catch (Exception cleanup) { throw new AggregateException(failure, cleanup); }
            throw;
        }
    }

    public void OnEnable()
    {
        if (Enabled) return;
        if (!initialized || environment == null) throw new InvalidOperationException("正式入口配置尚未完成。");
        if (CleanupPending) throw new InvalidOperationException("原清理仍未完成；显式禁用可继续清理，不能重建业务宿主。");
        if (active != null && !ReferenceEquals(active, this)) throw new InvalidOperationException("已有正式入口持有资源。");
        active = this; Enabled = true;
        try { environment.Enable(); }
        catch (Exception failure)
        {
            Enabled = false;
            try { environment.Release(); }
            catch (Exception cleanup) { throw new AggregateException(failure, cleanup); }
            throw;
        }
    }

    public void OnDisable()
    {
        if (environment == null || !Enabled && !CleanupPending) return;
        // This preflight leaves our effective environment intact when called directly and refused.
        // Loader security stops may ignore this exception or skip OnDisable and unpatch externally.
        if (Enabled) environment.SaveSession.DisableSession(() =>
        {
            var released = false;
            try { environment.Release(discardConfiguration); released = true; }
            finally
            {
                // Admission checks still need the live owner. Once cleanup has
                // begun, a failure leaves a disabled entry for explicit retry.
                if (released || environment.CleanupPending) Enabled = false;
            }
        });
        else environment.Release(discardConfiguration);
        if (discardConfiguration) { environment = null; active = null; }
    }
}
