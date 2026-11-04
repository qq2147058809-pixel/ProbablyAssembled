using System;
using HarmonyLib;

namespace PCExpansion;

/// <summary>Native idle and portrait handling shared by the existing still-image merchants.</summary>
internal static class NpcMerchantVisualHooks
{
    private static bool UsesStillPortrait(StoreClient? client) =>
        AssemblerClients.IsAssembler(client) || UpperBuyerClients.IsBuyer(client) ||
        SecurityMerchantClients.IsMerchant(client) || CollectionShops.IsMerchant(client);

    [HarmonyPatch(typeof(StoreClientMono), "PlayIdleForCurrentClient", new Type[] { })]
    internal static class AssemblerIdleFreezePatch
    {
        private static bool Prefix(StoreClientMono __instance)
        {
            try
            {
                var client = PlayerStore.Instance?.currentClientInstance?.GetClientBlueprint();
                if (!UsesStillPortrait(client)) return true;
                __instance.NpcNative().idleDecisionClient = client;
                __instance.NpcNative().idleSuppressed = true;
                __instance.NpcNative().idleShakeHorizontal = false;
                __instance.NpcNative().idleAnimator?.Freeze();
                Core.Debug("电脑商人待机动画已停止（原版 Freeze 节点）：" + Core.Clean(client?.identifier));
                return false;
            }
            catch (Exception ex)
            {
                Core.Log?.Warning("停止电脑商人待机晃动失败：" + ex.Message);
                return true;
            }
        }
    }

    // 原版全局重新启用待机动画时会直接调用 IdleAnimator.Play，也需按人物和对象身份过滤。
    [HarmonyPatch(typeof(IdleAnimator), nameof(IdleAnimator.Play), new Type[] { })]
    internal static class AssemblerIdleRestartGuardPatch
    {
        private static bool Prefix(IdleAnimator __instance)
        {
            try
            {
                var animator = StoreClientMono.Instance?.NpcNative().idleAnimator;
                if (animator == null || animator.ReferenceKey() != __instance.ReferenceKey()) return true;
                var client = PlayerStore.Instance?.currentClientInstance?.GetClientBlueprint();
                if (!UsesStillPortrait(client)) return true;
                __instance.Freeze();
                return false;
            }
            catch (Exception ex)
            {
                Core.Log?.Warning("拦截电脑商人待机重启失败：" + ex.Message);
                return true;
            }
        }
    }


    [HarmonyPatch(typeof(SpriteDict), nameof(SpriteDict.GetSprite), new[] { typeof(string) })]
    internal static class PortraitSpritePatch
    {
        private static bool Prefix(string key, ref UnityEngine.Sprite __result)
        {
            var clean = Core.Clean(key);
            if (clean != AssemblerClients.LowerSpriteKey && clean != AssemblerClients.PhoneSpriteKey) return true;
            try
            {
                var sprite = ItemSprites.Get(clean);
                if (sprite == null) return true;
                __result = sprite; return false;
            }
            catch (Exception ex) { Core.Log?.Warning("加载装机佬立绘失败：" + ex.Message); return true; }
        }
    }
}
