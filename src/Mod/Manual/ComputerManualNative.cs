using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace PCExpansion;

// Exact installed Mono members, shared by the book builder and its page hook.
internal static class ComputerManualNative
{
    private static readonly AccessTools.FieldRef<MultiPageUIManager, int> page = AccessTools.FieldRefAccess<MultiPageUIManager, int>("currentPage");
    private static readonly AccessTools.FieldRef<MultiPageUIManager, int> book = AccessTools.FieldRefAccess<MultiPageUIManager, int>("currentBookIndex");
    private static readonly MethodInfo show = AccessTools.DeclaredMethod(typeof(MultiPageUIManager), "ShowPage", new[] { typeof(int) })
        ?? throw new MissingMethodException("MultiPageUIManager.ShowPage");
    private static readonly MethodInfo update = AccessTools.DeclaredMethod(typeof(MultiPageUIManager), "UpdateButtons", Type.EmptyTypes)
        ?? throw new MissingMethodException("MultiPageUIManager.UpdateButtons");
    private static readonly MethodInfo sprite = AccessTools.DeclaredMethod(typeof(GameItemElement), "ResolveItemSprite", Type.EmptyTypes)
        ?? throw new MissingMethodException("GameItemElement.ResolveItemSprite");
    internal static ref int Page(MultiPageUIManager owner) => ref page(owner);
    internal static ref int Book(MultiPageUIManager owner) => ref book(owner);
    internal static void Show(MultiPageUIManager owner, int value) => show.Invoke(owner, new object[] { value });
    internal static void UpdateButtons(MultiPageUIManager owner) => update.Invoke(owner, Array.Empty<object>());
    internal static Sprite? Sprite(GameItemElement? item) => item == null ? null : (Sprite?)sprite.Invoke(item, Array.Empty<object>());
}
