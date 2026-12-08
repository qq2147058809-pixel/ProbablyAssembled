using System;
using System.Reflection;

namespace PCExpansion;

/// <summary>Applies the Jiang Bai seal to the contents previews of both optional tooltip mods.</summary>
internal sealed class SeizureBoxItemDetails
{
    private const string ModId = "item_details";
    private const string SkinId = "amres.sectioned_tooltips";
    private IDisposable? registration;
    internal static bool SkinLoaded { get; private set; }

    internal void Attach()
    {
        ModHook.OnModAssetsLoaded += OnAssetsLoaded;
        foreach (var mod in ModLoader.Mods)
            OnAssetsLoaded(mod);
    }

    internal void Detach()
    {
        ModHook.OnModAssetsLoaded -= OnAssetsLoaded;
        registration?.Dispose();
        registration = null;
        SkinLoaded = false;
    }

    private void OnAssetsLoaded(LoadedMod mod)
    {
        if (mod.Assembly == null) return;
        if (mod.Manifest.ID == SkinId)
        {
            SkinLoaded = true;
            return;
        }
        if (registration != null || mod.Manifest.ID != ModId) return;
        registration = Register(mod.Assembly);
        if (registration == null)
            Core.Log?.Warning("物品详情当前程序集没有逐件预览接口，江白盒屏蔽未接入。");
        else Core.Debug("已接入物品详情的江白盒内容物屏蔽。");
    }

    internal static bool IsSealedBox(GameItem item) =>
        item != null && item.IsTag(SeizureBoxes.SealedTag) && SeizureBoxes.IsBox(item);

    internal static IDisposable? Register(Assembly assembly)
    {
        var api = assembly.GetType("ItemDetails.ItemDetailsApi");
        var section = assembly.GetType("ItemDetails.ItemDetailsTooltipSection");
        if (api == null || section == null || !section.IsEnum || !Enum.IsDefined(section, "Contents")) return null;

        var filter = typeof(Func<,>).MakeGenericType(typeof(GameItem), section);
        var method = api.GetMethod("RegisterTooltipDisplay", BindingFlags.Public | BindingFlags.Static, null,
            new[] { filter }, null);
        if (method == null || method.ReturnType != typeof(IDisposable)) return null;

        // The callback uses Item Details' own enum type without referencing its DLL at build time.
        return (IDisposable)typeof(SeizureBoxItemDetails).GetMethod(nameof(RegisterTyped), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(section).Invoke(null, new object[] { method })!;
    }

    private static IDisposable RegisterTyped<TSection>(MethodInfo method) where TSection : struct, Enum
    {
        var register = (Func<Func<GameItem, TSection>, IDisposable>)method.CreateDelegate(
            typeof(Func<Func<GameItem, TSection>, IDisposable>));
        var contents = Enum.Parse<TSection>("Contents");
        return register(item => IsSealedBox(item) ? contents : default);
    }
}
