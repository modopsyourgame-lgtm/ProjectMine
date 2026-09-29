using UnityEngine;

namespace ProjectMine.Voxel
{
    /// <summary>
    /// 2a 광맥 분포. 커다란 돌덩이 형태로, 여러 블록이 뭉쳐 하나의 광맥을 이룬다.
    ///
    /// **결정론적이라 저장하지 않는다.** 좌표와 시드만 있으면 언제든 같은 결과가 나오므로
    /// 세이브에는 "어느 광맥에 추출기가 붙었나" 만 남기면 된다.
    /// 그 식별자로는 광맥의 원점 블록 좌표를 쓴다 — 따로 ID 를 발급할 필요가 없다.
    ///
    /// 배치 방식: 월드를 셀로 나누고 셀마다 최대 한 개를 넣는다.
    /// 광맥이 셀 경계를 넘지 않도록 원점을 제한해서, 어떤 블록이 광맥인지 판정할 때
    /// 자기 셀 하나만 보면 되게 했다 (이웃 셀까지 훑으면 지형 생성이 8배 느려진다).
    /// </summary>
    public static class VeinDistribution
    {
        /// <summary>
        /// 광맥 한 변의 블록 수. 3 x 3 x 3 = 27블록 덩어리다.
        ///
        /// 처음엔 2x2x2 였다 — 3x3x3 은 1칸 통로에서 너무 압도적이라는 판단이었다.
        /// 그런데 2x2x2 는 윗면이 네 칸이라 추출기가 어느 칸에도 "가운데" 로 앉지 못했다.
        /// 3x3x3 은 윗면 정중앙 칸이 있다. 우회 비용은 실측 평균 5.7블록 (2x2x2 는 4블록)이고
        /// 3x3 갱도가 한 층에서 완전히 막히는 비율은 5% 다 — DEVLOG 2026-09-15 항목 참고.
        /// </summary>
        public const int VeinSize = 3;

        /// <summary>
        /// 셀 크기. 이 안에 최대 하나가 들어간다.
        ///
        /// 셀 개수가 광맥 개수의 상한이라 이 값이 빈도를 지배한다.
        /// 12x8x12 로 잡았더니 셀이 180개뿐이라 확률을 95%까지 올려도
        /// 수직 갱도 조우율이 33% 에서 천장을 쳤다. 6x5x6 이면 셀이 8x8x8 = 512개다.
        /// </summary>
        public const int CellX = 6;
        public const int CellY = 5;
        public const int CellZ = 6;

        /// <summary>
        /// 셀에 광맥이 들어갈 확률.
        ///
        /// 기준은 "한 번 파고 내려가는 동안 최소 1~2개는 만나야 한다" 이고, 수치로는
        /// 2x2x2 시절의 **3x3 수직 갱도 평균 1.57개** 를 그대로 유지하는 것이다.
        /// 덩어리가 3x3x3 으로 커지면 갱도와 겹치는 xz 창이 4x4=16 에서 5x5=25 로 늘어
        /// 같은 밀도에서 조우가 1.56배가 된다. 그래서 0.55 → 0.38 로 내렸다:
        /// 맵 전체 약 260개(블록 기준 4.3%), 갱도 평균 1.55개 (1개 이상 82% / 2개 이상 46%).
        /// 옆으로 파지 않은 하한값이다.
        /// </summary>
        public const float CellChance = 0.38f;

        /// <summary>광맥 블록인가.</summary>
        public static bool IsVein(BlockType type) =>
            type == BlockType.CopperVein || type == BlockType.IronVein || type == BlockType.GoldVein
            || type == BlockType.DiamondVein || type == BlockType.EmeraldVein;

        /// <summary>광맥에서 나오는 아이템에 대응하는 광석 블록 종류.</summary>
        public static BlockType OreOf(BlockType vein)
        {
            switch (vein)
            {
                case BlockType.CopperVein: return BlockType.CopperOre;
                case BlockType.IronVein: return BlockType.IronOre;
                case BlockType.GoldVein: return BlockType.GoldOre;
                case BlockType.DiamondVein: return BlockType.DiamondOre;
                case BlockType.EmeraldVein: return BlockType.EmeraldOre;
                default: return BlockType.Air;
            }
        }

        /// <summary>
        /// 이 좌표에 놓일 광맥 블록. 광맥이 아니면 Air.
        /// 지형 생성이 칸마다 부르므로 빨라야 한다.
        /// </summary>
        public static BlockType VeinAt(int x, int y, int z, int seed)
        {
            if (!TryGetVein(CellOf(x, y, z), seed, out Vector3Int origin, out BlockType type))
                return BlockType.Air;

            if (x < origin.x || x >= origin.x + VeinSize) return BlockType.Air;
            if (y < origin.y || y >= origin.y + VeinSize) return BlockType.Air;
            if (z < origin.z || z >= origin.z + VeinSize) return BlockType.Air;
            return type;
        }

        /// <summary>
        /// 이 좌표를 품은 광맥의 원점. 광맥이 아니면 false.
        /// 추출기가 "어느 광맥에 붙었는지" 를 이 원점으로 식별한다 —
        /// 덩어리 어느 블록을 조준해도 같은 값이 나와야 하기 때문이다.
        /// </summary>
        public static bool TryGetVeinOrigin(int x, int y, int z, int seed,
                                            out Vector3Int origin, out BlockType type)
        {
            origin = default;
            type = BlockType.Air;

            if (!TryGetVein(CellOf(x, y, z), seed, out Vector3Int o, out BlockType t)) return false;
            if (x < o.x || x >= o.x + VeinSize) return false;
            if (y < o.y || y >= o.y + VeinSize) return false;
            if (z < o.z || z >= o.z + VeinSize) return false;

            origin = o;
            type = t;
            return true;
        }

        /// <summary>이 셀에 광맥이 있는가. 있으면 원점과 종류를 준다.</summary>
        public static bool TryGetVein(Vector3Int cell, int seed, out Vector3Int origin, out BlockType type)
        {
            origin = default;
            type = BlockType.Air;

            if (Unit(Hash(cell.x, cell.y, cell.z, seed, 0x51ED270Bu)) >= CellChance) return false;

            // 셀 안에서의 위치. 덩어리가 셀 밖으로 나가지 않게 여유를 뺀다.
            int spanX = CellX - VeinSize + 1;
            int spanY = CellY - VeinSize + 1;
            int spanZ = CellZ - VeinSize + 1;

            int ox = cell.x * CellX + (int)(Unit(Hash(cell.x, cell.y, cell.z, seed, 0xA3C59AC3u)) * spanX);
            int oy = cell.y * CellY + (int)(Unit(Hash(cell.x, cell.y, cell.z, seed, 0xB5297A4Du)) * spanY);
            int oz = cell.z * CellZ + (int)(Unit(Hash(cell.x, cell.y, cell.z, seed, 0x68E31DA4u)) * spanZ);

            // 덩어리 전체가 광석을 품을 수 있는 지층 안에 들어가야 한다.
            // 암반층을 물고 있으면 관문이 광맥으로 뚫려 버린다.
            for (int dy = 0; dy < VeinSize; dy++)
            for (int dz = 0; dz < VeinSize; dz++)
            for (int dx = 0; dx < VeinSize; dx++)
            {
                int wx = ox + dx, wy = oy + dy, wz = oz + dz;
                if (wx < 0 || wx >= WorldSettings.SizeX) return false;
                if (wz < 0 || wz >= WorldSettings.SizeZ) return false;
                if (wy < WorldSettings.MinY || wy >= WorldSettings.MaxYExclusive) return false;
                if (!OreDistribution.CanHostOre(WorldSettings.BlockAtDepth(WorldSettings.DepthOf(wy))))
                    return false;
            }

            // 광종은 원점 깊이에서 기존 광석 분포와 같은 규칙을 따른다 (구리 3+ / 철 12+ / 금 27+).
            type = PickType(ox, oy, oz, WorldSettings.DepthOf(oy), seed);
            if (type == BlockType.Air) return false;

            origin = new Vector3Int(ox, oy, oz);
            return true;
        }

        /// <summary>
        /// 그 깊이에 나올 수 있는 광종 중 하나를 고른다.
        /// 기존 광석 확률을 가중치로 써서, 깊을수록 좋은 광종이 섞일 확률이 오른다.
        /// </summary>
        static BlockType PickType(int x, int y, int z, int depth, int seed)
        {
            float total = 0f;
            for (int i = 0; i < OreDistribution.Bands.Length; i++)
                total += OreDistribution.ChanceAt(OreDistribution.Bands[i], depth);

            if (total <= 0f) return BlockType.Air;

            float r = Unit(Hash(x, y, z, seed, 0x27220A95u)) * total;
            float cumulative = 0f;
            for (int i = 0; i < OreDistribution.Bands.Length; i++)
            {
                cumulative += OreDistribution.ChanceAt(OreDistribution.Bands[i], depth);
                if (r < cumulative) return VeinOf(OreDistribution.Bands[i].Ore);
            }
            return VeinOf(OreDistribution.Bands[OreDistribution.Bands.Length - 1].Ore);
        }

        static BlockType VeinOf(BlockType ore)
        {
            switch (ore)
            {
                case BlockType.CopperOre: return BlockType.CopperVein;
                case BlockType.IronOre: return BlockType.IronVein;
                case BlockType.GoldOre: return BlockType.GoldVein;
                case BlockType.DiamondOre: return BlockType.DiamondVein;
                case BlockType.EmeraldOre: return BlockType.EmeraldVein;
                default: return BlockType.Air;
            }
        }

        public static Vector3Int CellOf(int x, int y, int z) =>
            new Vector3Int(FloorDiv(x, CellX), FloorDiv(y, CellY), FloorDiv(z, CellZ));

        /// <summary>y 가 음수라 내림 나눗셈이 필요하다. C# 의 / 는 0 쪽으로 자른다.</summary>
        static int FloorDiv(int a, int b) => a >= 0 ? a / b : -(((-a) + b - 1) / b);

        // --- 해시 (OreDistribution 과 같은 FNV-1a + 섞기) ---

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
