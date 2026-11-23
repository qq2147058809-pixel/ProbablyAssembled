using System;
using System.Collections.Generic;

namespace PCExpansion;

internal static class RoomAudioCues
{
    private static readonly HashSet<string> cues = new(StringComparer.Ordinal)
    { "pickup", "drop", "insert", "remove", "open", "close", "store", "metal_drop", "metal_drag", "recycle", "assemble", "disassemble", "door", "ui", "confirm", "repair_complete", "lease_notice", "warning", "rotate", "machine_start", "machine_stop", "former_queue", "mill_queue", "packager_queue", "scanner_start",
      "storage_open", "storage_close", "item_store", "item_take", "panel_insert", "panel_remove", "quick_transfer",
      "component_open", "motherboard_open", "case_open", "panel_close", "component_close", "motherboard_close", "case_close" };
    internal static bool Supports(string cue) => cue != null && cues.Contains(cue);
    internal static bool ShopCue(string cue) => cue is "storage_open" or "storage_close" or
        "item_store" or "item_take" or "quick_transfer" or "disassemble" or "repair_complete" or
        "former_queue" or "mill_queue" or "packager_queue" or "scanner_start";
    internal static string Throttle(string cue) => cue switch
    {
        "collection_focus" or "collection_back" => "collection_walk",
        "open" or "close" or "storage_open" or "storage_close" => "window",
        "component_open" or "motherboard_open" or "case_open" or "panel_close" or
        "component_close" or "motherboard_close" or "case_close" => "panel_window",
        "item_store" or "item_take" or "quick_transfer" => "item_handling",
        "insert" or "remove" or "panel_insert" or "panel_remove" => "slot_handling",
        _ => cue
    };
    internal static bool Walking(string cue) => cue is "collection_focus" or "collection_back";
    internal static int Priority(string cue) => cue is "warning" or "collection_warning" or "collection_repair_failure" ? 3 :
        cue is "confirm" or "repair_complete" or "lease_notice" or "collection_repair" ? 2 :
        cue is "ui" or "collection_select" ? 0 : 1;
    internal static int Cooldown(string cue) => cue == "warning" ? 1800 : cue == "ui" ? 100 : 170;
    internal static string? Notice(string key) => key switch {
            "assembled" => "assemble",
            "disassembled" => "disassemble",
            "repair_complete" or "processing_repaired" => "repair_complete",
            "processing_recycled" => "recycle",
            "processing_discarded" => "confirm",
            "placed" or "selected" => "panel_insert",
            "returned" => "panel_remove",
            "stored" => "item_store",
            "taken" => "item_take",
            "transferred" => "quick_transfer",
            "auto_fill_complete" or "auto_fill_result" => "panel_insert",
            "full" or "failed" or "wrong_slot" or "missing" or "invalid_position" or "processing_missing_materials" or "processing_insufficient_value" or "processing_no_output" or "repair_missing_materials" or "unsupported_item" => "warning",
            "processing_zero_recycle" or "processing_missing_cash" or "processing_recycle_insufficient" or "processing_insufficient_quantity" => "warning",
            _ => null
        };
    internal readonly struct Clip
    {
        internal readonly string Name;
        internal readonly bool Native;
        internal Clip(string name, bool native = false) { Name = name; Native = native; }
    }
    internal static Clip SelectClip(string cue) => cue switch
    {
        "pickup" => new("module_drag", true), "drop" => new("module_drop", true),
        "insert" or "panel_insert" => new("module_install", true),
        "remove" or "panel_remove" => new("module_remove", true),
        "quick_transfer" => new("item_store"), "panel_close" => new("component_close"),
        "open" => new("open_machine", true), "close" => new("close_machine", true),
        "store" => new("box_click", true), "metal_drop" => new("metal_machine_drop", true),
        "metal_drag" => new("metal_machine_drag", true), "recycle" => new("metal_scrap_drop", true),
        "assemble" => new("modding1", true), "disassemble" => new("modding2", true),
        "door" => new("soft_airlock", true), "ui" => new("click_light", true),
        "confirm" or "repair_complete" or "lease_notice" or "warning" or "rotate" or "machine_start" or "machine_stop" or
        "collection_select" or "collection_focus" or "collection_back" or "collection_display" or "collection_withdraw" or
        "collection_repair" or "collection_repair_failure" or "collection_warning" or
        "storage_open" or "storage_close" or "item_store" or "item_take" or
        "component_open" or "motherboard_open" or "case_open" or
        "component_close" or "motherboard_close" or "case_close" or
        "former_queue" or "mill_queue" or "packager_queue" or "scanner_start" => new(cue),
        _ => new("")
    };
    internal static string? Fallback(string cue) =>
        cue is "pickup" or "drop" or "insert" or "remove" or "store" or "assemble" or "disassemble" or "recycle" ? "rotate" : null;

    internal readonly struct Voice
    {
        internal readonly bool Playing;
        internal readonly int Priority;
        internal Voice(bool playing, int priority) { Playing = playing; Priority = priority; }
    }
    internal static int ChooseVoice(IReadOnlyList<Voice> voices, int priority)
    {
        for (var index = 0; index < voices.Count; index++) if (!voices[index].Playing) return index;
        var selected = -1;
        for (var index = 0; index < voices.Count; index++)
            if (voices[index].Priority < priority && (selected < 0 || voices[index].Priority < voices[selected].Priority)) selected = index;
        return selected;
    }
}
