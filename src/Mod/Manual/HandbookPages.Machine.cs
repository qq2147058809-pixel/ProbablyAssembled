namespace PCExpansion;

internal static partial class HandbookPages
{
    private static HandbookPage[] Machine() => new HandbookPage[]
    {
        new(LanguageText.Get("handbook.c1.title"), HandbookLayout.FirstRotor, string.Empty, new HandbookRow[] {
            new("parts_mill_idle", LanguageText.Get("handbook.c1.h1"), LanguageText.Get("handbook.c1.t1")),
            new("component_scanner_idle", LanguageText.Get("handbook.c1.h2"), LanguageText.Get("handbook.c1.t2")),
            new("part_fan_rotor_ordinary", LanguageText.Get("handbook.c1.h3"), LanguageText.Get("handbook.c1.t3")),
        }),
        new(LanguageText.Get("handbook.c2.title"), HandbookLayout.Index, LanguageText.Get("handbook.c2.band"), new HandbookRow[] {
            new("batch_service_tool_idle", LanguageText.Get("handbook.c2.h1"), LanguageText.Get("handbook.c2.t1")),
            new("component_scanner_idle", LanguageText.Get("handbook.c2.h2"), LanguageText.Get("handbook.c2.t2")),
            new("case_former_idle", LanguageText.Get("handbook.c2.h3"), LanguageText.Get("handbook.c2.t3")),
            new("parts_mill_idle", LanguageText.Get("handbook.c2.h4"), LanguageText.Get("handbook.c2.t4")),
            new("chip_packager_idle", LanguageText.Get("handbook.c2.h5"), LanguageText.Get("handbook.c2.t5")),
        }),
        new(LanguageText.Get("handbook.c3.title"), HandbookLayout.Batch, string.Empty, new HandbookRow[] {
            new("batch_service_tool_idle", LanguageText.Get("handbook.c3.h1"), LanguageText.Get("handbook.c3.t1")),
            new("deep_disassembly_module", LanguageText.Get("handbook.c3.h2"), LanguageText.Get("handbook.c3.t2")),
            new("part_fan_body_broken", LanguageText.Get("handbook.c3.h3"), LanguageText.Get("handbook.c3.t3")),
        }),
        new(LanguageText.Get("handbook.c4.title"), HandbookLayout.Scanner, string.Empty, new HandbookRow[] {
            new("part_fan_rotor_ordinary", LanguageText.Get("handbook.c4.h1"), LanguageText.Get("handbook.c4.t1")),
            new("component_scanner_idle", LanguageText.Get("handbook.c4.h2"), LanguageText.Get("handbook.c4.t2")),
            new("workroom_storage_chest", LanguageText.Get("handbook.c4.h3"), LanguageText.Get("handbook.c4.t3")),
        }),
        new(LanguageText.Get("handbook.c5.title"), HandbookLayout.Furnace, string.Empty, new HandbookRow[] {
            new("case_former_idle", LanguageText.Get("handbook.c5.h1"), LanguageText.Get("handbook.c5.t1")),
            new("computer_case_t2_broken", LanguageText.Get("handbook.c5.h2"), LanguageText.Get("handbook.c5.t2")),
            new("part_gpu_body_broken", LanguageText.Get("handbook.c5.h3"), LanguageText.Get("handbook.c5.t3")),
        }),
        new(LanguageText.Get("handbook.c6.title"), HandbookLayout.RotorRecipes, string.Empty, new HandbookRow[] {
            new("part_fan_rotor_ordinary", LanguageText.Get("handbook.c6.h1"), LanguageText.Get("handbook.c6.t1")),
            new("parts_mill_idle", LanguageText.Get("handbook.c6.h2"), LanguageText.Get("handbook.c6.t2")),
            new("workroom_storage_chest", LanguageText.Get("handbook.c6.h3"), LanguageText.Get("handbook.c6.t3")),
        }),
        new(LanguageText.Get("handbook.c7.title"), HandbookLayout.Dies, string.Empty, new HandbookRow[] {
            new("memory_die", LanguageText.Get("handbook.c7.h1"), LanguageText.Get("handbook.c7.t1")),
            new("gpu_die", LanguageText.Get("handbook.c7.h2"), ComponentCatalog.AmdEnabled ? LanguageText.Get("handbook.c7.amd") : LanguageText.Get("handbook.c7.t2")),
            new("chip_packager_idle", LanguageText.Get("handbook.c7.h3"), LanguageText.Get("handbook.c7.t3")),
        }),
        new(LanguageText.Get("handbook.c8.title"), HandbookLayout.Queue, string.Empty, new HandbookRow[] {
            new("parts_mill_idle", LanguageText.Get("handbook.c8.h1"), LanguageText.Get("handbook.c8.t1")),
            new("case_former_idle", LanguageText.Get("handbook.c8.h2"), LanguageText.Get("handbook.c8.t2")),
            new("material_supply_crate", LanguageText.Get("handbook.c8.h3"), ComponentCatalog.AmdEnabled ? LanguageText.Get("handbook.c8.amd") : LanguageText.Get("handbook.c8.t3")),
        }),
    };
}
