using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace PCExpansion;

// Exact installed Mono members, shared by the book builder and its page hook.
internal static class ComputerManualNative
{
    private static readonly FieldInfo page = AccessTools.DeclaredField(typeof(MultiPageUIManager), "currentPage")
        ?? throw new MissingFieldException("MultiPageUIManager.currentPage");
    private static readonly FieldInfo book = AccessTools.DeclaredField(typeof(MultiPageUIManager), "currentBookIndex")
        ?? throw new MissingFieldException("MultiPageUIManager.currentBookIndex");
    private static readonly MethodInfo show = AccessTools.DeclaredMethod(typeof(MultiPageUIManager), "ShowPage", new[] { typeof(int) })
        ?? throw new MissingMethodException("MultiPageUIManager.ShowPage");
    private static readonly MethodInfo update = AccessTools.DeclaredMethod(typeof(MultiPageUIManager), "UpdateButtons", Type.EmptyTypes)
        ?? throw new MissingMethodException("MultiPageUIManager.UpdateButtons");
    private static readonly MethodInfo sprite = AccessTools.DeclaredMethod(typeof(GameItemElement), "ResolveItemSprite", Type.EmptyTypes)
        ?? throw new MissingMethodException("GameItemElement.ResolveItemSprite");
    static ComputerManualNative()
    {
        if (page.IsStatic || book.IsStatic || page.FieldType != typeof(int) || book.FieldType != typeof(int))
            throw new InvalidOperationException("原生手册页码或书号字段签名变化。");
    }
    internal static int Page(MultiPageUIManager owner) => (int)page.GetValue(owner)!;
    internal static void SetPage(MultiPageUIManager owner, int value) => page.SetValue(owner, value);
    internal static int Book(MultiPageUIManager owner) => (int)book.GetValue(owner)!;
    internal static void SetBook(MultiPageUIManager owner, int value) => book.SetValue(owner, value);
    internal static void Show(MultiPageUIManager owner, int value) => show.Invoke(owner, new object[] { value });
    internal static void UpdateButtons(MultiPageUIManager owner) => update.Invoke(owner, Array.Empty<object>());
    internal static Sprite? Sprite(GameItemElement? item) => item == null ? null : (Sprite?)sprite.Invoke(item, Array.Empty<object>());
}
