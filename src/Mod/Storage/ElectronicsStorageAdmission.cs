// Copyright © 2026 阿铭。复用须先取得作者书面许可，详见项目根目录COPYRIGHT.md。
namespace PCExpansion;

// Exact IDs audited against CyberElectronics 1.4.418 and the existing repair-item
// contract. Optional integration never loads or inspects another mod's assembly.
// New models require an explicit list update; unrelated ce_ items stay excluded.
internal static class ElectronicsStorageAdmission
{
    internal static bool Accepts(string identifier) => identifier is
        "ce_duanxiang_m1_phone" or "ce_gray_shell_rugged_phone" or "ce_foldlight_dual_phone" or
        "ce_inkpage_phone" or "ce_nightline_encrypted_phone" or "ce_silverring_holo_phone" or
        "ce_apple_16_pro" or "ce_samsung_s25_ultra" or "ce_xiaomi_15_ultra" or
        "ce_huawei_mate_70_pro" or "ce_redmagic_10_pro" or "ce_sia_personal_phone" or
        "ce_phone_mainboard" or "ce_phone_mainboard_brand" or
        "ce_repair_kit_t1" or "ce_repair_kit_t2" or "ce_repair_kit_t3" or "ce_repair_kit_t4" or
        "ce_repair_battery" or "ce_repair_board" or "ce_repair_charge" or "ce_repair_ribbon" or
        "ce_repair_screen" or "ce_repair_chip" or "ce_repair_camera" or "ce_repair_shell" or "ce_repair_shell_fullscreen";
}