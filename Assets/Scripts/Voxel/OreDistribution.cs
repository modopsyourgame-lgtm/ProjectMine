namespace ProjectMine.Voxel
{
    /// <summary>
    /// SPEC 3장 자원 분포. 광석 배치와 드랍 개수를 좌표 해시로 결정한다.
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
        /// <summary>SPEC 3장 표 그대로. 최대 깊이는 맵 최하단(39)을 램프의 끝으로 쓴다.</summary>
        public struct Band
        {
            public BlockType Ore;
            public int MinDepth;
            public float MinChance;   // MinDepth 에서의 확률
            public float MaxChance;   // 깊이 39 에서의 확률
        }

        const int RampEndDepth = WorldSettings.Depth - 1;   // 39

        /// <summary>
        /// 희귀한 순서로 둔다. 한 블록에 대해 하나의 난수를 구간으로 나눠 배정하므로
        /// 앞쪽(희귀한 것)이 뒤쪽에 밀려나지 않는다.
        /// </summary>
        public static readonly Band[] Bands =
        {
            new Band { Ore = BlockType.GoldOre,   MinDepth = 27, MinChance = 0.010f, MaxChance = 0.060f },
            new Band { Ore = BlockType.IronOre,   MinDepth = 12, MinChance = 0.030f, MaxChance = 0.140f },
            new Band { Ore = BlockType.CopperOre, MinDepth = 3,  MinChance = 0.050f, MaxChance = 0.175f },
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
            if (depth >= RampEndDepth) return band.MaxChance;
            float t = (depth - band.MinDepth) / (float)(RampEndDepth - band.MinDepth);
            return band.MinChance + (band.MaxChance - band.MinChance) * t;
        }

        /// <summary>암반층은 통과 관문이므로 광석을 품지 않는다. 흙/돌 계열만 대체 대상이다.</summary>
        public static bool CanHostOre(BlockType stratum)
        {
            switch (stratum)
            {
                case BlockType.Dirt:
                case BlockType.WeakStone:
                case BlockType.HardStone:
                case BlockType.DeepStone:
                    return true;
                default:
                    return false;
            }
        }

        public static bool IsOre(BlockType type) =>
            type == BlockType.CopperOre || type == BlockType.IronOre || type == BlockType.GoldOre;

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
