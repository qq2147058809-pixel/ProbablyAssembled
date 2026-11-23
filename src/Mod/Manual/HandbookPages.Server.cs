namespace PCExpansion;

internal static partial class HandbookPages
{
    private static HandbookPage[] Server() => new HandbookPage[]
    {
        new(LanguageText.Get("handbook.b1.title"), HandbookLayout.Steps, LanguageText.Get("handbook.b1.band"), new HandbookRow[] {
            new("server_room_mining_case_t2", LanguageText.Get("handbook.b1.h1"), LanguageText.Get("handbook.b1.t1")),
            new("component_gpu_t2", LanguageText.Get("handbook.b1.h2"), LanguageText.Get("handbook.b1.t2")),
            new("", LanguageText.Get("handbook.b1.h3"), LanguageText.Get("handbook.b1.t3")),
            new("", LanguageText.Get("handbook.b1.h4"), LanguageText.Get("handbook.b1.t4")),
        }, LanguageText.Get("handbook.b1.note")),
        new(LanguageText.Get("handbook.b2.title"), HandbookLayout.CoinMemory, string.Empty, new HandbookRow[] {
            new("component_gpu_t2", LanguageText.Get("handbook.b2.h1"), LanguageText.Get("handbook.b2.t1")),
            new("server_room_coin_anchor", LanguageText.Get("handbook.b2.h2"), LanguageText.Get("handbook.b2.t2")),
            new("server_room_coin_matrix", LanguageText.Get("handbook.b2.h3"), LanguageText.Get("handbook.b2.t3")),
        }),
        new(LanguageText.Get("handbook.b3.title"), HandbookLayout.RigFaults, string.Empty, new HandbookRow[] {
            new("component_gpu_t2_broken", LanguageText.Get("handbook.b3.h1"), LanguageText.Get("handbook.b3.t1")),
            new("server_room_server_case_t2", LanguageText.Get("handbook.b3.h2"), LanguageText.Get("handbook.b3.t2")),
            new("server_room_mining_case_t2", LanguageText.Get("handbook.b3.h3"), LanguageText.Get("handbook.b3.t3")),
        }),
        new(LanguageText.Get("handbook.b4.title"), HandbookLayout.Modes, string.Empty, new HandbookRow[] {
            new("server_room_mining_case_t2", LanguageText.Get("handbook.b4.h1"), LanguageText.Get("handbook.b4.t1")),
            new("component_psu_t2", LanguageText.Get("handbook.b4.h2"), LanguageText.Get("handbook.b4.t2")),
            new("component_gpu_t2", LanguageText.Get("handbook.b4.h3"), LanguageText.Get("handbook.b4.t3")),
        }),
        new(LanguageText.Get("handbook.b5.title"), HandbookLayout.Lease, string.Empty, new HandbookRow[] {
            new("server_room_server_case_t2", LanguageText.Get("handbook.b5.h1"), LanguageText.Get("handbook.b5.t1")),
            new("component_cpu_t3", LanguageText.Get("handbook.b5.h2"), LanguageText.Get("handbook.b5.t2")),
            new("component_ram_t2", LanguageText.Get("handbook.b5.h3"), LanguageText.Get("handbook.b5.t3")),
        }),
        new(LanguageText.Get("handbook.b6.title"), HandbookLayout.Quote, string.Empty, new HandbookRow[] {
            new("server_room_coin_anchor", LanguageText.Get("handbook.b6.h1"), LanguageText.Get("handbook.b6.t1")),
            new("server_room_coin_matrix", LanguageText.Get("handbook.b6.h2"), LanguageText.Get("handbook.b6.t2")),
            new("server_room_coin_stellar", LanguageText.Get("handbook.b6.h3"), LanguageText.Get("handbook.b6.t3")),
        }),
        new(LanguageText.Get("handbook.b7.title"), HandbookLayout.AutoSale, string.Empty, new HandbookRow[] {
            new("server_room_coin_pulse", LanguageText.Get("handbook.b7.h1"), LanguageText.Get("handbook.b7.t1")),
            new("server_room_coin_anchor", LanguageText.Get("handbook.b7.h2"), LanguageText.Get("handbook.b7.t2")),
            new("server_room_coin_stellar", LanguageText.Get("handbook.b7.h3"), LanguageText.Get("handbook.b7.t3")),
        }),
        new(LanguageText.Get("handbook.b8.title"), HandbookLayout.Accounts, string.Empty, new HandbookRow[] {
            new("server_room_coin_anchor", LanguageText.Get("handbook.b8.h1"), LanguageText.Get("handbook.b8.t1")),
            new("server_room_server_case_t2", LanguageText.Get("handbook.b8.h2"), LanguageText.Get("handbook.b8.t2")),
            new("server_room_coin_matrix", LanguageText.Get("handbook.b8.h3"), LanguageText.Get("handbook.b8.t3")),
        }),
    };
}
