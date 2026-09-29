using UnityEngine;

namespace ProjectMine.Voxel
{
    /// <summary>
    /// 블록별 경도 / 통과 필요 곡괭이 / 색.
    ///
    /// 경도(Hardness) 단위는 "나무 곡괭이(1.0x) 기준 파괴에 걸리는 초" 다.
    /// SPEC 은 곡괭이 배율(1/2/4x)만 규정하고 경도 절대값은 규정하지 않으므로 아래 숫자는 튜닝값이다.
    /// 감각이 안 맞으면 이 표만 고치면 된다.
    ///
    /// 통과 필요 곡괭이는 SPEC 3장 암반층 표를 따른다.
    ///   암반층 A -> 철, 암반층 B -> 강철, 바닥 암반 -> 1단계에서는 불가.
    /// </summary>
    public static class BlockDatabase
    {
        /// <summary>어떤 곡괭이로도 못 캐는 블록을 표시하는 값.</summary>
        public const int Unbreakable = 99;

        public static bool IsSolid(BlockType type) => type != BlockType.Air;

        public static bool IsOre(BlockType type) => OreDistribution.IsOre(type);

        /// <summary>
        /// 나무 곡괭이(1.0x) 기준 파괴 소요 초.
        /// 광석은 자기 경도가 없다. 그 깊이의 모암과 같은 시간이 걸린다
        /// (파는 시간이 갑자기 달라지면 혼란스럽다). 그래서 depth 가 필요하다.
        /// </summary>
        public static float Hardness(BlockType type, int depth)
        {
            if (IsOre(type)) return Hardness(WorldSettings.BlockAtDepth(depth));
            return Hardness(type);
        }

        /// <summary>지층 블록 전용. 광석에는 쓰지 말 것 (깊이를 받는 오버로드를 써라).</summary>
        public static float Hardness(BlockType type)
        {
            switch (type)
            {
                case BlockType.Air: return 0f;
                case BlockType.Dirt: return 0.5f;
                case BlockType.WeakStone: return 1.2f;

                // 암반층은 깊이 진행을 막는 **관문**이지 시간을 잡아먹는 장치가 아니다.
                // 통과 여부는 RequiredTier 가 이미 가르므로, 통과할 수 있는 상태에서까지
                // 오래 걸릴 이유가 없다. 그래서 경도를 절반으로 낮췄다 (A 8→4, B 12→6).
                case BlockType.BedrockA: return 4f;    // 철 2.00초 / 강철 1.00초
                case BlockType.HardStone: return 2.5f;
                case BlockType.BedrockB: return 6f;    // 강철 1.50초
                case BlockType.DeepStone: return 4f;

                // 2e-1: 옛 바닥 암반은 이제 드릴 전용 관문이라 유한 경도가 필요하다(전엔 무한이었다).
                // 드릴 8x 기준 1.25초 — 위 관문들과 같은 "통과되면 오래 안 걸린다" 규칙을 잇는다.
                case BlockType.BedrockC: return 10f;   // 드릴 1.25초

                // 2e-1 신규 지층(깊이 40~63). 드릴로만 오는 구간이라 드릴 속도(8x) 기준으로 잡았다.
                // 규암은 심층암 대비 "깊을수록 단단해진다" 진행을 드릴 배율로 그대로 이어간다(1.00초).
                case BlockType.Quartzite: return 8f;      // 드릴 1.00초
                case BlockType.AbyssalStone: return 12f;  // 드릴 1.50초 (암반층 B가 강철에게 주던 무게감과 같다)

                case BlockType.BedrockBottom: return float.PositiveInfinity;

                // 2a 광맥은 곡괭이로 파괴할 수 없다. 추출기를 설치해서 뽑아 쓴다.
                case BlockType.CopperVein:
                case BlockType.IronVein:
                case BlockType.GoldVein:
                case BlockType.DiamondVein:
                case BlockType.EmeraldVein: return float.PositiveInfinity;

                default: return 1f;
            }
        }

        /// <summary>
        /// 이 블록을 캐는 데 필요한 최소 곡괭이 티어. Unbreakable 이면 불가.
        /// 광석은 암반층에 생기지 않으므로 항상 나무 곡괭이로 캘 수 있다.
        /// </summary>
        public static int RequiredTier(BlockType type)
        {
            switch (type)
            {
                case BlockType.BedrockA: return (int)PickaxeTier.Iron;
                case BlockType.BedrockB: return (int)PickaxeTier.Steel;

                // 2e-1: 옛 바닥 암반은 이제 "드릴로만 뚫는 암반층" 이다(더 이상 Unbreakable 이 아니다).
                case BlockType.BedrockC: return (int)PickaxeTier.Drill;

                // 2e-1 맵 최하단 — 드릴로도 못 뚫는다. 2e-1의 진짜 "파괴 불가" 는 여기뿐이다.
                case BlockType.BedrockBottom: return Unbreakable;

                // 광맥은 어떤 곡괭이로도 못 캔다. 추출기 설치 대상이다.
                case BlockType.CopperVein:
                case BlockType.IronVein:
                case BlockType.GoldVein:
                case BlockType.DiamondVein:
                case BlockType.EmeraldVein: return Unbreakable;

                default: return (int)PickaxeTier.Wood;
            }
        }

        public static bool CanBreak(BlockType type, PickaxeTier tier)
        {
            if (!IsSolid(type)) return false;
            return (int)tier >= RequiredTier(type);
        }

        /// <summary>
        /// 파괴 시간 = 경도 / 곡괭이 속도 배율.
        /// 티어가 모자라면 무한대를 반환한다 (= 영원히 못 캠).
        /// 광석은 모암 경도를 쓰므로 깊이가 필요하다.
        /// </summary>
        public static float BreakTime(BlockType type, PickaxeTier tier, int depth)
        {
            if (!CanBreak(type, tier)) return float.PositiveInfinity;
            return Hardness(type, depth) / tier.SpeedMultiplier();
        }

        /// <summary>지층 블록 전용.</summary>
        public static float BreakTime(BlockType type, PickaxeTier tier)
        {
            if (!CanBreak(type, tier)) return float.PositiveInfinity;
            return Hardness(type) / tier.SpeedMultiplier();
        }

        /// <summary>
        /// SPEC 3장 "암반층은 시각적으로 확실히 다른 색" 요구를 위해 지층별 색을 분리한다.
        /// 흙/돌 계열은 갈색~회색, 암반층 A/B 는 채도 있는 색으로 확실히 구분되게 잡았다.
        /// </summary>
        public static Color32 Color(BlockType type)
        {
            switch (type)
            {
                case BlockType.Dirt: return new Color32(122, 84, 52, 255);      // 갈색
                case BlockType.WeakStone: return new Color32(146, 146, 152, 255); // 밝은 회색
                case BlockType.BedrockA: return new Color32(40, 110, 118, 255);   // 청록 (확실히 다름)
                case BlockType.HardStone: return new Color32(98, 104, 118, 255);  // 청회색
                case BlockType.BedrockB: return new Color32(112, 44, 118, 255);   // 자주 (확실히 다름)
                case BlockType.DeepStone: return new Color32(60, 60, 74, 255);    // 어두운 회보라
                case BlockType.BedrockC: return new Color32(20, 20, 24, 255);     // 거의 검정 (옛 바닥 암반, 색은 그대로 둔다)

                // 2e-1 신규 지층(깊이 40~63). 기존 회/보라 계열과 겹치지 않게 채도 있는 남색·보라 계열로 잡았다 —
                // "더 깊을수록 색이 진해진다" 는 기존 진행을 이어가되 기존 7색 중 어느 것과도 안 겹친다.
                case BlockType.Quartzite: return new Color32(52, 58, 96, 255);       // 짙은 남색
                case BlockType.AbyssalStone: return new Color32(76, 34, 90, 255);    // 짙은 보라 (BedrockB 의 자주보다 어둡고 채도 낮음)
                case BlockType.BedrockBottom: return new Color32(8, 6, 10, 255);     // 거의 순검정, BedrockC 보다 확실히 더 어둡다

                // 광석. 지층(갈색/회색/청록/자주)과 겹치지 않게 밝고 채도 높은 색으로 잡았다.
                case BlockType.CopperOre: return new Color32(214, 112, 48, 255);  // 주황 구리
                case BlockType.IronOre: return new Color32(226, 226, 210, 255);   // 밝은 은백
                case BlockType.GoldOre: return new Color32(238, 198, 46, 255);    // 노랑 금
                case BlockType.DiamondOre: return new Color32(150, 235, 240, 255); // 밝은 하늘색 (얼음빛)
                case BlockType.EmeraldOre: return new Color32(55, 210, 120, 255);  // 선명한 초록

                // 광맥. 같은 계열이되 훨씬 어둡고 진하게 잡아 흩뿌려진 광석과 구분한다.
                // 덩어리(3x3x3)라 면적이 넓으므로 채도를 낮춰도 눈에 띈다.
                case BlockType.CopperVein: return new Color32(140, 62, 20, 255);   // 진한 구리
                case BlockType.IronVein: return new Color32(150, 152, 148, 255);   // 진한 은
                case BlockType.GoldVein: return new Color32(168, 126, 18, 255);    // 진한 금
                case BlockType.DiamondVein: return new Color32(85, 150, 155, 255); // 진한 하늘색
                case BlockType.EmeraldVein: return new Color32(30, 120, 68, 255);  // 진한 초록

                default: return new Color32(255, 0, 255, 255);
            }
        }
    }
}
