namespace ProjectMine.Voxel
{
    /// <summary>
    /// SPEC 3장 + 2e-1(17장) 자원 분포. 광석 배치와 드랍 개수를 좌표 해시로 결정한다.
    ///
    /// 왜 난수가 아니라 해시인가:
    ///  - 같은 좌표는 언제 물어도 같은 답이 나온다. 청크를 나중에 만들어도 결과가 흔들리지 않는다.
    ///  - "깊이별 등장 비율이 의도와 맞는가" 를 테스트로 셀 수 있다.
    ///
    /// 확률 곡선은 SPEC 3장 자원 분포표의 "등장 확률" 열과 일치해야 한다.
    /// 가장 깊은 곳(깊이 37)에서 세 광석 합이 약 35% 다. 나머지 65% 는 모암으로 남는다.
    /// </summary>
    public static class OreDistribution
    {
        /// <summary>
        /// SPEC 3장 표 그대로. RampEndDepth 는 밴드마다 다르다 — 구리/철/금은 옛 0~39 구간의 끝(39)에서
        /// 예전과 똑같이 포화되고(2e-1로 Depth 가 늘어도 이 값은 절대 안 움직인다), 다이아몬드/에메랄드는
        /// 새 구간(40~61)의 끝에서 포화된다. 하나의 전역 상수를 공유하면 두 구간이 같이 늘어나 버려서
        /// (예: 전역값을 Depth-1 로 두면 39→63 이 되어 구리/철/금 기존 확률 곡선이 통째로 바뀐다) 밴드별 필드로 뺐다.
        /// </summary>
        public struct Band
        {
            public BlockType Ore;
            public int MinDepth;
            public float MinChance;      // MinDepth 에서의 확률
            public float MaxChance;      // RampEndDepth 에서의 확률
            public int RampEndDepth;
        }

        /// <summary>옛 0~39 구간의 마지막 깊이. Depth 가 아니라 BedrockCDepth(고정값 38)에서 역산한다 —
        /// 그래야 2e-1 로 Depth 가 늘어나도 이 값(39)은 절대 안 바뀐다.</summary>
        const int LegacyRampEndDepth = WorldSettings.BedrockCDepth + WorldSettings.BedrockCThickness - 1;   // 39

        /// <summary>2e-1 신규 구간(깊이 40~61, 암반층 직전까지)의 마지막 깊이.</summary>
        const int DeepRampEndDepth = WorldSettings.AbyssalStoneDepth + WorldSettings.AbyssalStoneThickness - 1;   // 61

        /// <summary>
        /// 희귀한 순서로 둔다(MaxChance 오름차순). 한 블록에 대해 하나의 난수를 구간으로 나눠 배정하므로
        /// 앞쪽(희귀한 것)이 뒤쪽에 밀려나지 않는다. 다이아몬드/에메랄드가 가장 희귀해서 맨 앞이다.
        /// </summary>
        public static readonly Band[] Bands =
        {
            // 2e-1: 깊이 40 아래에만. 금(6.0%)보다 확실히 비싸야 하므로(SPEC 17장) 금보다 희귀하게 잡았다.
            new Band { Ore = BlockType.DiamondOre,  MinDepth = 40, MinChance = 0.005f, MaxChance = 0.030f, RampEndDepth = DeepRampEndDepth },
            new Band { Ore = BlockType.EmeraldOre,  MinDepth = 40, MinChance = 0.006f, MaxChance = 0.035f, RampEndDepth = DeepRampEndDepth },
            new Band { Ore = BlockType.GoldOre,     MinDepth = 27, MinChance = 0.010f, MaxChance = 0.060f, RampEndDepth = LegacyRampEndDepth },
            new Band { Ore = BlockType.IronOre,     MinDepth = 12, MinChance = 0.030f, MaxChance = 0.140f, RampEndDepth = LegacyRampEndDepth },
            new Band { Ore = BlockType.CopperOre,   MinDepth = 3,  MinChance = 0.050f, MaxChance = 0.175f, RampEndDepth = LegacyRampEndDepth },
        };

        /// <summary>
        /// SPEC 3장: 광석 블록 하나를 캐면 아이템 정확히 1개가 나온다. 구리/철/금 모두 같다.
        /// (사금은 SPEC 6장에서 따로 1~3개로 규정한다. GoldPanning 이 별도로 다룬다)
        /// </summary>
        public const int DropPerOreBlock = 1;

        /// <summary>해당 깊이에서 이 광석이 나올 확률. 등장 깊이 미만이면 0.</summary>
        public static float ChanceAt(in Band band, int depth)
        {
            if (depth < band.MinDepth) return 0f;
            if (depth >= band.RampEndDepth) return band.MaxChance;
            float t = (depth - band.MinDepth) / (float)(band.RampEndDepth - band.MinDepth);
            return band.MinChance + (band.MaxChance - band.MinChance) * t;
        }

        /// <summary>암반층은 통과 관문이므로 광석을 품지 않는다. 흙/돌 계열(2e-1의 심연 규암·심연암 포함)만 대체 대상이다.</summary>
        public static bool CanHostOre(BlockType stratum)
        {
            switch (stratum)
            {
                case BlockType.Dirt:
                case BlockType.WeakStone:
                case BlockType.HardStone:
                case BlockType.DeepStone:
                case BlockType.Quartzite:
                case BlockType.AbyssalStone:
                    return true;
                default:
                    return false;
            }
        }

        public static bool IsOre(BlockType type) =>
            type == BlockType.CopperOre || type == BlockType.IronOre || type == BlockType.GoldOre
            || type == BlockType.DiamondOre || type == BlockType.EmeraldOre;

        /// <summary>이 좌표에 놓일 광석. 없으면 Air.</summary>
        public static BlockType Roll(int x, int y, int z, int depth, int seed)
        {
            float r = Unit(Hash(x, y, z, seed, 0x9E3779B9u));
            float cumulative = 0f;
            for (int i = 0; i < Bands.Length; i++)
            {
                cumulative += ChanceAt(Bands[i], depth);
                if (r < cumulative) return Bands[i].Ore;
            }
            return BlockType.Air;
        }

        // --- 해시 ---

        static uint Hash(int x, int y, int z, int seed, uint salt)
        {
            unchecked
            {
                uint h = 2166136261u;
                h = (h ^ (uint)seed) * 16777619u;
                h = (h ^ (uint)x) * 16777619u;
                h = (h ^ (uint)y) * 16777619u;
                h = (h ^ (uint)z) * 16777619u;
                h = (h ^ salt) * 16777619u;
                // 마지막 섞기. 이게 없으면 인접 좌표의 결과가 눈에 띄게 뭉친다.
                h ^= h >> 15;
                h *= 2246822519u;
                h ^= h >> 13;
                h *= 3266489917u;
                h ^= h >> 16;
                return h;
            }
        }

        static float Unit(uint h) => (h & 0xFFFFFFu) / (float)0x1000000;
    }
}
