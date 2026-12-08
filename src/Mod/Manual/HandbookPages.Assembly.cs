namespace PCExpansion;

internal static partial class HandbookPages
{
    private static HandbookPage[] Assembly() => new HandbookPage[]
    {
        new(LanguageText.Get("handbook.a1.title"), HandbookLayout.Disassembly, string.Empty, new HandbookRow[] {
            new("computer_case_t2_broken", LanguageText.Get("handbook.a1.h1"), LanguageText.Get("handbook.a1.t1")),
            new("component_motherboard_t2", LanguageText.Get("handbook.a1.h2"), LanguageText.Get("handbook.a1.t2")),
            new("computer_case_t2", LanguageText.Get("handbook.a1.h3"), LanguageText.Get("handbook.a1.t3")),
        }),
        new(LanguageText.Get("handbook.a2.title"), HandbookLayout.Workroom, string.Empty, new HandbookRow[] {
            new("workroom_storage_chest", LanguageText.Get("handbook.a2.h1"), LanguageText.Get("handbook.a2.t1")),
            new("component_ram_t2", LanguageText.Get("handbook.a2.h2"), LanguageText.Get("handbook.a2.t2")),
            new("component_motherboard_t2", LanguageText.Get("handbook.a2.h3"), LanguageText.Get("handbook.a2.t3")),
        }),
        new(LanguageText.Get("handbook.a3.title"), HandbookLayout.Board, string.Empty, new HandbookRow[] {
            new("computer_case_t2_broken", LanguageText.Get("handbook.a3.h1"), LanguageText.Get("handbook.a3.t1")),
            new("component_motherboard_t2", LanguageText.Get("handbook.a3.h2"), ComponentCatalog.AmdEnabled ? LanguageText.Get("handbook.a3.amd") : LanguageText.Get("handbook.a3.t2")),
            new("computer_case_t2", LanguageText.Get("handbook.a3.h3"), LanguageText.Get("handbook.a3.t3")),
        }),
        new(LanguageText.Get("handbook.a4.title"), HandbookLayout.RepairMaterials, string.Empty, new HandbookRow[] {
            new("component_motherboard_t2_broken", LanguageText.Get("handbook.a4.h1"), LanguageText.Get("handbook.a4.t1")),
            new("computer_case_t2_broken", LanguageText.Get("handbook.a4.h2"), LanguageText.Get("handbook.a4.t2")),
            new("part_fan_rotor_ordinary", LanguageText.Get("handbook.a4.h3"), LanguageText.Get("handbook.a4.t3")),
        }),
        new(LanguageText.Get("handbook.a5.title"), HandbookLayout.Capacitors, string.Empty, new HandbookRow[] {
            new("component_psu_t2", LanguageText.Get("handbook.a5.h1"), LanguageText.Get("handbook.a5.t1")),
            new("component_psu_t2_broken", LanguageText.Get("handbook.a5.h2"), LanguageText.Get("handbook.a5.t2")),
            new("workroom_storage_chest", LanguageText.Get("handbook.a5.h3"), LanguageText.Get("handbook.a5.t3")),
        }),
        new(LanguageText.Get("handbook.a6.title"), HandbookLayout.Boot, string.Empty, new HandbookRow[] {
            new("computer_case_t2", LanguageText.Get("handbook.a6.h1"), LanguageText.Get("handbook.a6.t1")),
            new("component_ram_t2", LanguageText.Get("handbook.a6.h2"), LanguageText.Get("handbook.a6.t2")),
            new("component_psu_t2", LanguageText.Get("handbook.a6.h3"), ComponentCatalog.AmdEnabled ? LanguageText.Get("handbook.a6.amd") : LanguageText.Get("handbook.a6.t3")),
        }),
        new(LanguageText.Get("handbook.a7.title"), HandbookLayout.Comparison, LanguageText.Get("handbook.a7.band"), new HandbookRow[] {
            new("", LanguageText.Get("handbook.a7.h1"), LanguageText.Get("handbook.a7.t1")),
            new("", LanguageText.Get("handbook.a7.h2"), LanguageText.Get("handbook.a7.t2")),
            new("", LanguageText.Get("handbook.a7.h3"), LanguageText.Get("handbook.a7.t3")),
        }),
        new(LanguageText.Get("handbook.a8.title"), HandbookLayout.Buyers, string.Empty, new HandbookRow[] {
            new("lower_assembler", LanguageText.Get("handbook.a8.h1"), LanguageText.Get("handbook.a8.t1")),
            new("contact_card_0504", LanguageText.Get("handbook.a8.h2"), LanguageText.Get("handbook.a8.t2")),
            new("upper_computer_buyer", LanguageText.Get("handbook.a8.h3"), LanguageText.Get("handbook.a8.t3")),
        }),
        new(LanguageText.Get("handbook.a9.title"), HandbookLayout.Purchase, string.Empty, new HandbookRow[] {
            new("computer_sign", LanguageText.Get("handbook.a9.h1"), LanguageText.Get("handbook.a9.t1")),
            new("component_gpu_t3", LanguageText.Get("handbook.a9.h2"), LanguageText.Get("handbook.a9.t2")),
            new("computer_case_t3", LanguageText.Get("handbook.a9.h3"), ComponentCatalog.AmdEnabled ? LanguageText.Get("handbook.a9.amd") : LanguageText.Get("handbook.a9.t3")),
        }),
        new(LanguageText.Get("handbook.a10.title"), HandbookLayout.Gallery, string.Empty, new HandbookRow[] {
            new("collection_entry_key", LanguageText.Get("handbook.a10.h1"), LanguageText.Get("handbook.a10.t1")),
            new("collection_miku_plush_item_intact", LanguageText.Get("handbook.a10.h2"), LanguageText.Get("handbook.a10.t2")),
            new("workroom_storage_chest", LanguageText.Get("handbook.a10.h3"), LanguageText.Get("handbook.a10.t3")),
        }),
        new(LanguageText.Get("handbook.a11.title"), HandbookLayout.Collectibles, string.Empty, new HandbookRow[] {
            new("collection_luoxi_toolbox_item_intact", LanguageText.Get("handbook.a11.h1"), LanguageText.Get("handbook.a11.t1")),
            new("collection_doctor_machine_item_broken", LanguageText.Get("handbook.a11.h2"), LanguageText.Get("handbook.a11.t2")),
            new("collection_plaque", LanguageText.Get("handbook.a11.h3"), LanguageText.Get("handbook.a11.t3")),
        }),
    };
}
