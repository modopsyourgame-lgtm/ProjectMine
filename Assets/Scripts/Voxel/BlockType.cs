namespace ProjectMine.Voxel
{
    /// <summary>
    /// SPEC 3장 + 2e-1(17장)의 지층과 광석.
    /// </summary>
    public enum BlockType : byte
    {
        Air = 0,
        Dirt = 1,          // 흙        (깊이 0~3)
        WeakStone = 2,     // 약한 돌   (깊이 4~9)
        BedrockA = 3,      // 암반층 A  (깊이 10~11) - 철 곡괭이 필요
        HardStone = 4,     // 단단한 돌 (깊이 12~24)
        BedrockB = 5,      // 암반층 B  (깊이 25~26) - 강철 곡괭이 필요
        DeepStone = 6,     // 심층암    (깊이 27~37)

        // 옛 "바닥 암반"(깊이 38~39). 2e-1 이전에는 파괴 불가였지만, 이제는 **드릴 전용 관문**이다 —
        // 곡괭이(강철까지)로는 여전히 못 뚫는다. 맵의 진짜 바닥은 BedrockBottom 이 새로 맡는다.
        BedrockC = 7,

        // SPEC 3장 자원 분포. 광석은 그 깊이의 모암을 대체하며, 경도도 모암을 따른다.
        CopperOre = 8,     // 구리 (깊이 3~)
        IronOre = 9,       // 철   (깊이 12~)
        GoldOre = 10,      // 금   (깊이 27~)

        // 2a 광맥. 여러 블록이 뭉친 덩어리이고 자원이 무한이다.
        // 곡괭이로 파괴되지 않는다. 추출기를 설치해서 뽑아 쓴다.
        CopperVein = 11,
        IronVein = 12,
        GoldVein = 13,

        // 2e-1(17장) 깊이 40 아래 전용 광석/광맥. 용광로에 못 들어간다(FurnaceSpec.MetalOf 미등록).
        DiamondOre = 14,
        EmeraldOre = 15,
        DiamondVein = 16,
        EmeraldVein = 17,

        // 2e-1 새 지층 (깊이 40~63). 40~50 규암, 51~61 심연암, 62~63 진짜 바닥(파괴 불가, 드릴도 못 뚫음).
        Quartzite = 18,      // 심연 규암 (깊이 40~50)
        AbyssalStone = 19,   // 심연암    (깊이 51~61)
        BedrockBottom = 20,  // 맵 최하단 바닥 암반 (깊이 62~63) - 드릴로도 파괴 불가
    }
}
