namespace PCExpansion;

internal sealed partial class HandbookDiagram
{
    private void CoinMemory()
    {
        Text(rows[0].Heading, 79, 166, 505, 45, 21, PageInk.Heading);
        Text(LanguageText.Get("handbook.diagram.minvram"), 79, 209, 505, 28, 16, PageInk.Accent, PageAlign.Center);
        Art("server_room_coin_anchor", 89, 254, 68, 57);
        Art("server_room_coin_singularity", 165, 254, 68, 57);
        Text("4 GB", 79, 319, 164, 42, 23, PageInk.Accent, PageAlign.Center);
        Art("server_room_coin_matrix", 258, 254, 68, 57);
        Art("server_room_coin_pulse", 334, 254, 68, 57);
        Text("8 GB", 248, 319, 164, 42, 23, PageInk.Accent, PageAlign.Center);
        Art("server_room_coin_stellar", 460, 254, 68, 57);
        Text("16 GB", 417, 319, 164, 42, 23, PageInk.Accent, PageAlign.Center);
        Text(rows[0].Text, 79, 367, 392, 88, 18);
        Art(rows[0].Art, 484, 365, 98, 94);
        Rule(470);
        Text(rows[1].Heading, 79, 485, 241, 45, 21, PageInk.Heading);
        Text(rows[1].Text, 79, 533, 241, 193, 18);
        Fill(329, 489, 1, 232, PageInk.Rule);
        Text(rows[2].Heading, 341, 485, 241, 45, 21, PageInk.Heading);
        Text(rows[2].Text, 341, 533, 241, 193, 18);
    }

    private void RigFaults()
    {
        FramedLabel("1", 79, 174, 36, 29, 17);
        Fill(96, 203, 1, 150, PageInk.Rule);
        Art(rows[0].Art, 128, 182, 91, 85);
        Text(rows[0].Heading, 235, 174, 346, 45, 21, PageInk.Heading);
        Text(rows[0].Text, 235, 224, 346, 124, 18);
        FramedLabel("2", 79, 354, 36, 29, 17);
        Fill(96, 383, 1, 150, PageInk.Rule);
        Art(rows[1].Art, 128, 362, 91, 85);
        Text(rows[1].Heading, 235, 354, 346, 45, 21, PageInk.Heading);
        Text(rows[1].Text, 235, 404, 346, 124, 18);
        FramedLabel("3", 79, 534, 36, 29, 17);
        Art(rows[2].Art, 128, 542, 91, 85);
        Text(rows[2].Heading, 235, 534, 346, 45, 21, PageInk.Heading);
        Text(rows[2].Text, 235, 584, 346, 124, 18);
    }

    private void Modes()
    {
        Text(rows[0].Heading, 79, 166, 505, 45, 21, PageInk.Heading);
        FramedLabel(LanguageText.Get("serverroom.hardcore.mode_0"), 229, 218, 115, 36, 17);
        FramedLabel(LanguageText.Get("serverroom.hardcore.mode_1"), 347, 218, 115, 36, 17);
        FramedLabel(LanguageText.Get("serverroom.hardcore.mode_2"), 465, 218, 115, 36, 17);
        Text(LanguageText.Get("handbook.diagram.hash"), 79, 260, 145, 38, 17, PageInk.Heading);
        Text("0.82×", 230, 260, 115, 34, 18, PageInk.Accent, PageAlign.Center);
        Text("1×", 348, 260, 115, 34, 18, PageInk.Accent, PageAlign.Center);
        Text("1.12×", 466, 260, 115, 34, 18, PageInk.Accent, PageAlign.Center);
        Rule(294);
        Text(LanguageText.Get("handbook.diagram.power"), 79, 299, 145, 38, 17, PageInk.Heading);
        Text("0.70×", 230, 299, 115, 34, 18, PageInk.Accent, PageAlign.Center);
        Text("1×", 348, 299, 115, 34, 18, PageInk.Accent, PageAlign.Center);
        Text("1.35×", 466, 299, 115, 34, 18, PageInk.Accent, PageAlign.Center);
        Rule(333);
        Text(LanguageText.Get("handbook.diagram.wear"), 79, 338, 145, 38, 17, PageInk.Heading);
        Text("0.6", 230, 338, 115, 34, 18, PageInk.Accent, PageAlign.Center);
        Text("1", 348, 338, 115, 34, 18, PageInk.Accent, PageAlign.Center);
        Text("2", 466, 338, 115, 34, 18, PageInk.Accent, PageAlign.Center);
        Rule(372);
        Text(rows[0].Text, 79, 385, 505, 82, 17);
        Rule(479);
        Text(rows[1].Heading, 79, 496, 241, 45, 21, PageInk.Heading);
        Text(rows[1].Text, 79, 544, 241, 182, 18);
        Fill(329, 500, 1, 221, PageInk.Rule);
        Text(rows[2].Heading, 341, 496, 241, 45, 21, PageInk.Heading);
        Text(rows[2].Text, 341, 544, 241, 182, 18);
    }

    private void Lease()
    {
        Art("server_room_server_case_t2", 79, 171, 162, 104);
        Text(rows[0].Heading, 255, 166, 328, 45, 21, PageInk.Heading);
        Text(rows[0].Text, 255, 214, 328, 88, 18);
        Rule(312);
        Text(rows[1].Heading, 79, 324, 505, 45, 21, PageInk.Heading);
        FramedLabel("3", 248, 374, 106, 32, 17);
        Text("0%", 248, 415, 106, 38, 20, PageInk.Accent, PageAlign.Center);
        FramedLabel("5", 359, 374, 106, 32, 17);
        Text("+3%", 359, 415, 106, 38, 20, PageInk.Accent, PageAlign.Center);
        FramedLabel("7", 470, 374, 106, 32, 17);
        Text("+5%", 470, 415, 106, 38, 20, PageInk.Accent, PageAlign.Center);
        Text(LanguageText.Get("handbook.diagram.term"), 80, 375, 154, 36, 17, PageInk.Heading);
        Text(LanguageText.Get("handbook.diagram.bonus"), 80, 415, 160, 36, 17, PageInk.Heading);
        Text(rows[1].Text, 79, 467, 505, 92, 18);
        Rule(572);
        Text(rows[2].Heading, 79, 582, 504, 41, 21, PageInk.Heading);
        Text(rows[2].Text, 79, 624, 504, 103, 18);
    }

    private void Quote()
    {
        Fill(79, 171, 505, 327, PageInk.Wash);
        Text(rows[0].Heading, 96, 187, 465, 45, 21, PageInk.Heading);
        Text(rows[0].Text, 96, 236, 464, 88, 18);
        Fill(96, 331, 467, 1, PageInk.Rule);
        Text(rows[1].Heading, 96, 345, 345, 45, 21, PageInk.Heading);
        Text("1%", 462, 340, 97, 48, 29, PageInk.Heading, PageAlign.Right);
        Text(rows[1].Text, 96, 396, 463, 93, 18);
        Text(rows[2].Heading, 79, 523, 505, 45, 21, PageInk.Heading);
        Text("0.0001", 78, 576, 188, 42, 25, PageInk.Accent, PageAlign.Center);
        Text("→", 286, 580, 52, 35, 22, PageInk.Heading, PageAlign.Center);
        Text("0.000001", 357, 576, 225, 42, 25, PageInk.Accent, PageAlign.Center);
        Text(rows[2].Text, 79, 640, 505, 86, 18);
    }

    private void AutoSale()
    {
        Text(rows[0].Heading, 79, 167, 505, 42, 21, PageInk.Heading);
        FramedLabel(LanguageText.Get("serverroom.hardcore.policy_0"), 79, 217, 159, 61, 16, PageInk.Wash);
        FramedLabel(LanguageText.Get("serverroom.hardcore.policy_1"), 251, 217, 159, 61, 16, PageInk.Wash);
        FramedLabel(LanguageText.Get("serverroom.hardcore.policy_2"), 423, 217, 159, 61, 16, PageInk.Wash);
        Text(rows[0].Text, 79, 293, 504, 92, 18);
        Rule(389);
        Text(rows[1].Heading, 79, 402, 504, 45, 21, PageInk.Heading);
        Text(rows[1].Text, 79, 450, 365, 113, 18);
        FramedLabel(LanguageText.Get("serverroom.hardcore.apply_draft"), 458, 463, 124, 65, 17);
        Rule(575);
        Text(rows[2].Heading, 79, 588, 504, 45, 21, PageInk.Heading);
        Text(rows[2].Text, 79, 636, 504, 90, 18);
    }

    private void Accounts()
    {
        FramedLabel(LanguageText.Get("handbook.diagram.yield"), 78, 172, 163, 39, 17);
        Text("+1", 78, 228, 163, 72, 34, PageInk.Accent, PageAlign.Center);
        Fill(244, 220, 1, 74, PageInk.Rule);
        FramedLabel(LanguageText.Get("handbook.diagram.cash"), 248, 172, 163, 39, 17);
        Text("−2 C", 248, 228, 163, 72, 34, PageInk.Accent, PageAlign.Center);
        Fill(414, 220, 1, 74, PageInk.Rule);
        FramedLabel(LanguageText.Get("handbook.diagram.wallet"), 418, 172, 163, 39, 17);
        Text("1", 418, 228, 163, 72, 34, PageInk.Accent, PageAlign.Center);
        Rule(305);
        Text(rows[0].Heading, 79, 323, 503, 43, 21, PageInk.Heading);
        Text(rows[0].Text, 79, 368, 502, 88, 18);
        Rule(449);
        Text(rows[1].Heading, 79, 460, 503, 43, 21, PageInk.Heading);
        Text(rows[1].Text, 79, 505, 502, 88, 18);
        Rule(586);
        Text(rows[2].Heading, 79, 597, 503, 43, 21, PageInk.Heading);
        Text(rows[2].Text, 79, 642, 502, 88, 18);
    }
}
