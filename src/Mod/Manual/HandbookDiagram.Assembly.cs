namespace PCExpansion;

internal sealed partial class HandbookDiagram
{
    private void Disassembly()
    {
        Art(rows[0].Art, 94, 170, 116, 88);
        Text(rows[0].Heading, 78, 260, 148, 54, 18, PageInk.Accent, PageAlign.Center);
        Text("→", 226, 201, 29, 35, 22, PageInk.Heading, PageAlign.Center);
        Art(rows[1].Art, 271, 170, 116, 88);
        Text(rows[1].Heading, 255, 260, 148, 54, 18, PageInk.Accent, PageAlign.Center);
        Text("→", 403, 201, 29, 35, 22, PageInk.Heading, PageAlign.Center);
        Art(rows[2].Art, 448, 170, 116, 88);
        Text(rows[2].Heading, 432, 260, 148, 54, 18, PageInk.Accent, PageAlign.Center);
        FramedLabel("01", 79, 331, 38, 29, 17);
        Text(rows[0].Text, 133, 331, 450, 118, 19);
        Rule(447);
        FramedLabel("02", 79, 463, 38, 29, 17);
        Text(rows[1].Text, 133, 463, 450, 118, 19);
        Rule(579);
        FramedLabel("03", 79, 595, 38, 29, 17);
        Text(rows[2].Text, 133, 595, 450, 118, 19);
    }

    private void Workroom()
    {
        Art("component_cpu_t2", 107, 184, 78, 70);
        Text("↔", 198, 199, 39, 44, 27, PageInk.Heading, PageAlign.Center);
        Art("component_cpu_t2", 250, 184, 78, 70);
        Text(LanguageText.Get("workroom.convenience.inventory_main"), 79, 271, 132, 66, 18, PageInk.Accent, PageAlign.Center);
        Text(LanguageText.Get("workroom.layout.inventory"), 222, 271, 132, 66, 18, PageInk.Accent, PageAlign.Center);
        Text(rows[0].Heading, 366, 182, 215, 60, 21, PageInk.Heading);
        Text(rows[0].Text, 366, 246, 217, 137, 18);
        Rule(391);
        Art(rows[1].Art, 78, 411, 70, 77);
        Text(rows[1].Heading, 159, 413, 423, 45, 21, PageInk.Heading);
        Text(rows[1].Text, 159, 460, 423, 94, 18);
        Rule(563);
        Art(rows[2].Art, 465, 580, 114, 92);
        Text(rows[2].Heading, 79, 581, 368, 45, 21, PageInk.Heading);
        Text(rows[2].Text, 79, 630, 379, 94, 18);
    }

    private void Board()
    {
        Text(rows[0].Heading, 79, 169, 501, 38, 21, PageInk.Heading);
        Text(rows[0].Text, 79, 209, 500, 66, 18);
        Rule(279);
        Text(rows[1].Heading, 79, 288, 503, 39, 21, PageInk.Heading);
        Art("component_cpu_t2", 96, 332, 63, 49);
        Text(LanguageText.Get("workroom.machine.cpu"), 79, 385, 97, 38, 16, PageInk.Accent, PageAlign.Center);
        Art("component_cooler_t2", 197, 332, 63, 49);
        Text(LanguageText.Get("workroom.machine.cooler"), 180, 385, 97, 38, 16, PageInk.Accent, PageAlign.Center);
        Art("component_gpu_t2", 298, 332, 63, 49);
        Text(LanguageText.Get("workroom.machine.gpu"), 281, 385, 97, 38, 16, PageInk.Accent, PageAlign.Center);
        Art("component_ram_t2", 399, 332, 63, 49);
        Text(LanguageText.Get("workroom.machine.ram"), 382, 385, 97, 38, 16, PageInk.Accent, PageAlign.Center);
        Art("component_ssd_t2", 500, 332, 63, 49);
        Text(LanguageText.Get("workroom.machine.ssd"), 483, 385, 97, 38, 16, PageInk.Accent, PageAlign.Center);
        Text(rows[1].Text, 79, 428, 503, 62, 17);
        Rule(493);
        Text(rows[2].Heading, 79, 513, 271, 45, 21, PageInk.Heading);
        Text(rows[2].Text, 79, 560, 274, 162, 18);
        Art("component_motherboard_t2", 359, 516, 66, 68);
        Art("component_psu_t2", 438, 516, 60, 60);
        Art("component_fan_t2", 512, 516, 61, 61);
        Fill(383, 593, 164, 1, PageInk.Rule);
        Fill(463, 593, 1, 18, PageInk.Rule);
        Art(rows[2].Art, 414, 614, 98, 92);
    }

    private void RepairMaterials()
    {
        Text(LanguageText.Get("handbook.diagram.bill"), 78, 168, 505, 37, 17, PageInk.Heading, PageAlign.Center);
        Art(rows[0].Art, 195, 206, 73, 54);
        Text(rows[0].Heading, 126, 264, 212, 55, 18, PageInk.Heading, PageAlign.Center);
        Art(rows[1].Art, 434, 206, 73, 54);
        Text(rows[1].Heading, 365, 264, 212, 55, 18, PageInk.Heading, PageAlign.Center);
        Text("T1", 78, 328, 40, 32, 18, PageInk.Heading);
        Art("vanilla:electronic1", 143, 324, 44, 34);
        Art("vanilla:scrap_metal", 382, 324, 44, 34);
        Rule(364);
        Text("T2", 78, 374, 40, 32, 18, PageInk.Heading);
        Art("vanilla:electronic1", 143, 370, 44, 34);
        Art("vanilla:wire", 205, 370, 44, 34);
        Art("vanilla:scrap_metal", 382, 370, 44, 34);
        Art("vanilla:metal_ingot", 444, 370, 44, 34);
        Rule(410);
        Text("T3", 78, 420, 40, 32, 18, PageInk.Heading);
        Art("vanilla:electronic1", 143, 416, 44, 34);
        Art("vanilla:wire", 205, 416, 44, 34);
        Art("vanilla:nuts_metal_pile", 267, 416, 44, 34);
        Art("vanilla:scrap_metal", 382, 416, 44, 34);
        Art("vanilla:metal_ingot", 444, 416, 44, 34);
        Art("vanilla:printer_plastic", 506, 416, 44, 34);
        Rule(456);
        Fill(352, 209, 1, 248, PageInk.Rule);
        Text(rows[0].Text, 79, 474, 240, 114, 17);
        Text(rows[1].Text, 340, 474, 241, 114, 17);
        Rule(591);
        Text(rows[2].Heading, 79, 603, 504, 39, 21, PageInk.Heading);
        Text(rows[2].Text, 79, 647, 504, 81, 18);
    }

    private void Capacitors()
    {
        Art("part_psu_body", 79, 178, 88, 67);
        Text("+", 175, 192, 30, 40, 23, PageInk.Accent);
        Art("part_psu_power_ordinary", 207, 178, 71, 64);
        Text("→", 289, 195, 30, 35, 22, PageInk.Heading, PageAlign.Center);
        Art("component_psu_t2", 333, 169, 130, 87);
        Text("1–6", 192, 248, 95, 28, 16, PageInk.Accent, PageAlign.Center);
        Text(rows[0].Heading, 79, 284, 503, 45, 21, PageInk.Heading);
        Text(rows[0].Text, 79, 328, 503, 76, 18);
        Rule(408);
        Text(rows[1].Heading, 79, 418, 505, 42, 21, PageInk.Heading);
        Text(LanguageText.Get("handbook.diagram.each"), 80, 459, 184, 45, 16, PageInk.Accent, PageAlign.Center);
        Text("100/200 W", 267, 460, 105, 28, 16, PageInk.Accent, PageAlign.Center);
        Text("×1", 267, 487, 105, 33, 21, PageInk.Accent, PageAlign.Center);
        Text("400/600 W", 372, 460, 105, 28, 16, PageInk.Accent, PageAlign.Center);
        Text("×2", 372, 487, 105, 33, 21, PageInk.Accent, PageAlign.Center);
        Text("1000 W", 477, 460, 105, 28, 16, PageInk.Accent, PageAlign.Center);
        Text("×3", 477, 487, 105, 33, 21, PageInk.Accent, PageAlign.Center);
        Text(rows[1].Text, 79, 524, 504, 73, 17);
        Rule(595);
        Text(rows[2].Heading, 79, 605, 504, 41, 21, PageInk.Heading);
        Text(rows[2].Text, 79, 647, 504, 80, 18);
    }

    private void Boot()
    {
        Text(rows[0].Heading, 79, 169, 505, 45, 21, PageInk.Heading);
        Text(rows[0].Text, 79, 217, 505, 74, 18);
        Rule(302);
        Text(rows[1].Heading, 79, 315, 505, 45, 21, PageInk.Heading);
        FramedLabel(LanguageText.Get("handbook.diagram.mismatch"), 79, 362, 240, 32, 17);
        Art("component_ram_t2", 89, 408, 90, 55);
        Art("component_ram_t3", 215, 408, 90, 55);
        Text("T2 + T3", 79, 469, 240, 28, 16, PageInk.Accent, PageAlign.Center);
        FramedLabel(LanguageText.Get("handbook.diagram.match"), 330, 362, 240, 32, 17);
        Art("component_ram_t2", 340, 408, 90, 55);
        Art("component_ram_t2", 466, 408, 90, 55);
        Text("T2 + T2", 330, 469, 240, 28, 16, PageInk.Accent, PageAlign.Center);
        Text(rows[1].Text, 79, 510, 505, 84, 18);
        Rule(595);
        Text(rows[2].Heading, 79, 605, 504, 41, 21, PageInk.Heading);
        Text(rows[2].Text, 79, 647, 504, 80, 18);
    }

    private void Buyers()
    {
        Art("lower_assembler", 79, 166, 161, 160);
        Text(rows[0].Heading, 79, 337, 161, 67, 20, PageInk.Accent, PageAlign.Center);
        Fill(83, 409, 149, 3, PageInk.Solid);
        Text(rows[0].Text, 83, 428, 149, 280, 18);
        Art("phone_assembler", 249, 166, 161, 160);
        Text(rows[1].Heading, 249, 337, 161, 67, 20, PageInk.Accent, PageAlign.Center);
        Fill(253, 409, 149, 3, PageInk.Solid);
        Text(rows[1].Text, 253, 428, 149, 280, 18);
        Art("upper_computer_buyer", 419, 166, 161, 160);
        Text(rows[2].Heading, 419, 337, 161, 67, 20, PageInk.Accent, PageAlign.Center);
        Fill(423, 409, 149, 3, PageInk.Solid);
        Text(rows[2].Text, 423, 428, 149, 280, 18);
    }

    private void Purchase()
    {
        Art("computer_sign", 80, 183, 116, 89);
        Text(rows[0].Heading, 215, 169, 366, 45, 21, PageInk.Heading);
        Text(rows[0].Text, 215, 217, 366, 90, 18);
        Rule(314);
        Fill(78, 329, 505, 116, PageInk.Wash);
        Text(LanguageText.Get("handbook.diagram.earliest"), 81, 329, 158, 116, 16, PageInk.Accent, PageAlign.MiddleCenter);
        Text(LanguageText.Get("handbook.diagram.factory"), 245, 336, 156, 38, 16, PageInk.Accent, PageAlign.Center);
        Text("12", 245, 378, 156, 59, 32, PageInk.Accent, PageAlign.Center);
        Text(LanguageText.Get("handbook.diagram.company"), 410, 336, 156, 38, 16, PageInk.Accent, PageAlign.Center);
        Text("18", 410, 378, 156, 59, 32, PageInk.Accent, PageAlign.Center);
        Text(rows[1].Heading, 79, 466, 321, 48, 21, PageInk.Heading);
        Text("20 C", 431, 461, 150, 52, 28, PageInk.Heading, PageAlign.Right);
        Text(rows[1].Text, 79, 521, 505, 68, 18);
        Rule(592);
        Text(rows[2].Heading, 79, 602, 504, 41, 21, PageInk.Heading);
        Text(rows[2].Text, 79, 644, 504, 83, 18);
    }

    private void Gallery()
    {
        Art("collection_overview_background", 79, 166, 505, 175);
        Art(rows[0].Art, 96, 263, 61, 64);
        Text(rows[0].Heading, 79, 347, 505, 42, 21, PageInk.Heading);
        Text(rows[0].Text, 79, 393, 505, 65, 18);
        Rule(461);
        Art("collection_closeup_background", 79, 472, 194, 108);
        Art("collection_case_base", 106, 526, 139, 47);
        Art("collection_miku_plush_display_intact", 148, 485, 49, 52);
        Art("collection_case_glass", 108, 485, 135, 76);
        Text(rows[1].Heading, 288, 468, 295, 51, 21, PageInk.Heading);
        Text(rows[1].Text, 288, 522, 295, 103, 17);
        Rule(630);
        Text(rows[2].Heading, 79, 642, 171, 81, 21, PageInk.Heading);
        Text(rows[2].Text, 264, 637, 317, 91, 17);
    }

    private void Collectibles()
    {
        Art(rows[0].Art, 87, 173, 150, 105);
        Text(rows[0].Heading, 78, 280, 168, 38, 16, PageInk.Accent, PageAlign.Center);
        Art(rows[1].Art, 255, 173, 150, 105);
        Text(rows[1].Heading, 246, 280, 168, 38, 16, PageInk.Accent, PageAlign.Center);
        Art(rows[2].Art, 424, 173, 150, 105);
        Text(rows[2].Heading, 415, 280, 168, 38, 16, PageInk.Accent, PageAlign.Center);
        Fill(79, 349, 5, 63, PageInk.Solid);
        Text(rows[0].Text, 96, 345, 485, 111, 19);
        Rule(456);
        Fill(79, 474, 5, 63, PageInk.Solid);
        Text(rows[1].Text, 96, 470, 485, 111, 19);
        Rule(581);
        Fill(79, 599, 5, 63, PageInk.Solid);
        Text(rows[2].Text, 96, 595, 485, 111, 19);
    }
}
