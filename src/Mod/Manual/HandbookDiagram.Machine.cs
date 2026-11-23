namespace PCExpansion;

internal sealed partial class HandbookDiagram
{
    private void FirstRotor()
    {
        Art("vanilla:wire", 88, 179, 93, 76);
        Text("→", 196, 201, 30, 35, 22, PageInk.Heading, PageAlign.Center);
        Art("parts_mill_idle", 245, 168, 148, 108);
        Text("→", 405, 201, 30, 35, 22, PageInk.Heading, PageAlign.Center);
        Art("part_fan_rotor_ordinary", 460, 179, 103, 80);
        Text(LanguageText.Get("material.wire"), 79, 278, 121, 28, 16, PageInk.Accent, PageAlign.Center);
        Text(LanguageText.Get("production.parts_mill.name"), 220, 278, 198, 48, 16, PageInk.Accent, PageAlign.Center);
        Text(LanguageText.Get("handbook.diagram.rotate"), 439, 278, 144, 45, 16, PageInk.Accent, PageAlign.Center);
        Rule(333);
        Text(rows[0].Heading, 79, 350, 241, 45, 21, PageInk.Heading);
        Text(rows[0].Text, 79, 398, 241, 153, 18);
        Fill(329, 354, 1, 192, PageInk.Rule);
        Text(rows[1].Heading, 341, 350, 241, 45, 21, PageInk.Heading);
        Text(rows[1].Text, 341, 398, 241, 153, 18);
        Rule(557);
        Text(rows[2].Heading, 79, 567, 504, 41, 21, PageInk.Heading);
        Text(rows[2].Text, 79, 609, 504, 118, 18);
    }

    private void Batch()
    {
        Art(rows[0].Art, 79, 179, 189, 125);
        Text(rows[0].Heading, 286, 169, 295, 45, 21, PageInk.Heading);
        Text(rows[0].Text, 286, 219, 296, 145, 18);
        FramedLabel(LanguageText.Get("production.service.repair"), 80, 318, 92, 33, 17);
        FramedLabel(LanguageText.Get("production.service.process"), 180, 318, 93, 33, 17);
        Rule(373);
        Art(rows[1].Art, 141, 394, 101, 78);
        Text(rows[1].Heading, 79, 489, 237, 59, 21, PageInk.Heading);
        Text(rows[1].Text, 79, 550, 237, 174, 18);
        Art(rows[2].Art, 400, 394, 101, 78);
        Text(rows[2].Heading, 338, 489, 237, 59, 21, PageInk.Heading);
        Text(rows[2].Text, 338, 550, 237, 174, 18);
        Fill(328, 394, 1, 313, PageInk.Rule);
    }

    private void Scanner()
    {
        Art("part_fan_rotor_ordinary", 94, 170, 116, 88);
        Text(LanguageText.Get("handbook.diagram.sample"), 78, 260, 148, 54, 18, PageInk.Accent, PageAlign.Center);
        Text("→", 226, 201, 29, 35, 22, PageInk.Heading, PageAlign.Center);
        Art("component_scanner_idle", 271, 170, 116, 88);
        Text(LanguageText.Get("production.cycle.start_scan"), 255, 260, 148, 54, 18, PageInk.Accent, PageAlign.Center);
        Text("→", 403, 201, 29, 35, 22, PageInk.Heading, PageAlign.Center);
        Art("workroom_storage_chest", 448, 170, 116, 88);
        Text(LanguageText.Get("handbook.diagram.scanback"), 432, 260, 148, 54, 18, PageInk.Accent, PageAlign.Center);
        Fill(79, 333, 505, 65, PageInk.Wash);
        Text("15 C", 79, 333, 250, 65, 25, PageInk.Accent, PageAlign.MiddleCenter);
        Fill(329, 343, 1, 40, PageInk.Rule);
        Text(LanguageText.Get("handbook.diagram.work50"), 330, 333, 254, 65, 25, PageInk.Accent, PageAlign.MiddleCenter);
        Text(rows[0].Heading, 79, 412, 156, 95, 19, PageInk.Heading);
        Text(rows[0].Text, 250, 412, 331, 98, 17);
        Rule(509);
        Text(rows[1].Heading, 79, 515, 156, 95, 19, PageInk.Heading);
        Text(rows[1].Text, 250, 515, 331, 98, 17);
        Rule(612);
        Text(rows[2].Heading, 79, 618, 156, 95, 19, PageInk.Heading);
        Text(rows[2].Text, 250, 618, 331, 98, 17);
    }

    private void Furnace()
    {
        Art("case_former_idle", 79, 177, 204, 151);
        Text(rows[0].Heading, 299, 169, 283, 45, 21, PageInk.Heading);
        Text(rows[0].Text, 299, 217, 283, 107, 18);
        Rule(336);
        Text(rows[1].Heading, 79, 348, 329, 45, 21, PageInk.Heading);
        Text("5000 mL", 411, 343, 171, 52, 24, PageInk.Heading, PageAlign.Right);
        Art("vanilla:metal_ingot", 87, 398, 150, 53);
        Text(LanguageText.Get("material.metal_ingot"), 78, 453, 168, 38, 16, PageInk.Accent, PageAlign.Center);
        Art("vanilla:scrap_metal", 255, 398, 150, 53);
        Text(LanguageText.Get("material.scrap_metal"), 246, 453, 168, 38, 16, PageInk.Accent, PageAlign.Center);
        Art("computer_case_t2_broken", 424, 398, 150, 53);
        Text(LanguageText.Get("handbook.diagram.case"), 415, 453, 168, 38, 16, PageInk.Accent, PageAlign.Center);
        Text(rows[1].Text, 79, 494, 505, 85, 18);
        Rule(581);
        Text(rows[2].Heading, 79, 591, 504, 41, 21, PageInk.Heading);
        Text(rows[2].Text, 79, 633, 504, 94, 18);
    }

    private void RotorRecipes()
    {
        FramedLabel(rows[0].Heading, 79, 175, 243, 57, 17);
        Art("vanilla:wire", 92, 253, 73, 59);
        Text("→", 173, 266, 42, 35, 22, PageInk.Heading, PageAlign.Center);
        Art("part_fan_rotor_ordinary", 230, 252, 74, 60);
        Text("0 mL", 79, 325, 243, 53, 24, PageInk.Accent, PageAlign.Center);
        Text(rows[0].Text, 79, 402, 239, 160, 18);
        FramedLabel(rows[1].Heading, 337, 175, 243, 57, 17);
        Art("vanilla:wire", 350, 253, 73, 59);
        Text("→", 431, 266, 42, 35, 22, PageInk.Heading, PageAlign.Center);
        Art("part_fan_rotor_ordinary", 488, 252, 74, 60);
        Text("20 mL", 337, 325, 243, 53, 24, PageInk.Accent, PageAlign.Center);
        Text(rows[1].Text, 337, 402, 239, 160, 18);
        Fill(329, 245, 1, 302, PageInk.Rule);
        Rule(580);
        Art("workroom_storage_chest", 79, 602, 108, 83);
        Text(rows[2].Heading, 205, 597, 378, 45, 21, PageInk.Heading);
        Text(rows[2].Text, 205, 645, 378, 81, 18);
    }

    private void Dies()
    {
        Art("memory_die", 119, 177, 80, 59);
        Text("↓", 123, 246, 72, 42, 23, PageInk.Accent, PageAlign.Center);
        Art("part_ssd_flash", 119, 298, 80, 65);
        Art("gpu_die", 288, 177, 80, 59);
        Text("↓", 292, 246, 72, 42, 23, PageInk.Accent, PageAlign.Center);
        Art("part_gpu_core_ordinary", 288, 298, 80, 65);
        Art("unlidded_cpu_t1", 457, 177, 80, 59);
        Text("↓", 461, 246, 72, 42, 23, PageInk.Accent, PageAlign.Center);
        Art("component_cpu_t1", 457, 298, 80, 65);
        Rule(380);
        Text(rows[0].Heading, 79, 396, 241, 45, 21, PageInk.Heading);
        Text(rows[0].Text, 79, 444, 241, 129, 18);
        Fill(329, 400, 1, 168, PageInk.Rule);
        Text(rows[1].Heading, 341, 396, 241, 45, 21, PageInk.Heading);
        Text(rows[1].Text, 341, 444, 241, 129, 18);
        Rule(578);
        Text(rows[2].Heading, 79, 588, 504, 41, 21, PageInk.Heading);
        Text(rows[2].Text, 79, 630, 504, 97, 18);
    }

    private void Queue()
    {
        Text(rows[0].Heading, 79, 166, 505, 45, 21, PageInk.Heading);
        FramedLabel("1", 79, 222, 88, 39, 17);
        Fill(167, 240, 13, 1, PageInk.Rule);
        FramedLabel("2", 180, 222, 88, 39, 17);
        Fill(268, 240, 13, 1, PageInk.Rule);
        FramedLabel("3", 281, 222, 88, 39, 17);
        Fill(369, 240, 13, 1, PageInk.Rule);
        FramedLabel("4", 382, 222, 88, 39, 17);
        Fill(470, 240, 13, 1, PageInk.Rule);
        FramedLabel("5", 483, 222, 88, 39, 17);
        Text(rows[0].Text, 79, 282, 505, 103, 19);
        Rule(391);
        Text(rows[1].Heading, 79, 407, 318, 45, 21, PageInk.Heading);
        Art(rows[1].Art, 456, 405, 124, 76);
        Text(rows[1].Text, 79, 461, 359, 104, 18);
        Rule(572);
        Art(rows[2].Art, 81, 594, 102, 85);
        Text(rows[2].Heading, 204, 591, 377, 45, 21, PageInk.Heading);
        Text(rows[2].Text, 204, 639, 377, 89, 18);
    }
}
