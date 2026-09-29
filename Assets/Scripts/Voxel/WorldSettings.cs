namespace ProjectMine.Voxel
{
    /// <summary>
    /// SPEC 3장 + 2e-1(17장) "맵 크기: 가로세로 64x64 블록, 깊이 64 블록" 을 그대로 상수화한다.
    ///
    /// 좌표계 규약
    ///  - 블록 좌표는 Unity 표준 Y-up 정수 좌표를 쓴다.
    ///  - 블록 (x, y, z) 는 월드 AABB [x, x+1] x [y, y+1] x [z, z+1] 를 차지한다 (1블록 = 1m^3).
    ///  - 맨 위 지층(깊이 0)은 y = -1 이며 윗면이 정확히 y = 0 이다. 플레이어는 그 위, 즉 깊이 0 지점에서 시작한다.
    ///  - 깊이(depth) 는 아래로 증가하는 값으로 depth = -1 - y 로 환산한다.
    /// </summary>
    public static class WorldSettings
    {
        public const int ChunkSize = 16;

        public const int SizeX = 64;
        public const int SizeZ = 64;

        /// <summary>
        /// 2e-1: 40 -> 64. 옛 0~39 구간(지층·광석·광맥)은 손대지 않았다 — 아래(BedrockCDepth 부터)만 새로 늘렸다.
        /// 이 값이 바뀌어도 0~39 배치가 그대로인지는 DepthPreservationTests 의 실측 체크섬이 증명한다.
        /// </summary>
        public const int Depth = 64;

        /// <summary>가장 깊은 블록의 y (= -Depth). 유효 y 범위는 [MinY, MaxYExclusive).</summary>
        public const int MinY = -Depth;
        public const int MaxYExclusive = 0;

        // --- 지층 경계: 깊이 0~39 (SPEC 3장 암반층 표, 1단계 그대로) ---
        // 암반층 두께는 SPEC의 "두께 1~2블록" 중 2블록을 채택했다.
        public const int DirtDepth = 4;             // 깊이 0~3   : 흙
        public const int BedrockADepth = 10;        // 깊이 10~11 : 암반층 A
        public const int BedrockAThickness = 2;
        public const int BedrockBDepth = 25;        // 깊이 25~26 : 암반층 B
        public const int BedrockBThickness = 2;

        /// <summary>
        /// 옛 "바닥 암반"의 절대 위치(깊이 38~39) — **Depth 에서 역산하지 않는다.**
        /// 1단계 시절엔 `Depth - FloorThickness` 로 계산해도 결과가 38 이었지만(당시 Depth=40),
        /// 그 식은 "바닥 암반 = 맵 최하단"이라는 그때만 맞던 전제에 기대고 있었다. 2e-1 에서 그 전제가
        /// 깨졌으므로(맨 아래는 이제 BedrockBottom) 위치를 고정값으로 못 박는다 — 이래야 Depth 를
        /// 아무리 늘려도 0~39 구간이 흔들리지 않는다.
        /// </summary>
        public const int BedrockCDepth = 38;         // 깊이 38~39 : 옛 바닥 암반, 이제 드릴 전용 관문
        public const int BedrockCThickness = 2;

        // --- 지층 경계: 깊이 40~63 (2e-1 신규) ---
        public const int QuartziteDepth = BedrockCDepth + BedrockCThickness;      // 40, 심연 규암 시작
        public const int QuartziteThickness = 11;                                 // 깊이 40~50
        public const int AbyssalStoneDepth = QuartziteDepth + QuartziteThickness; // 51, 심연암 시작
        public const int AbyssalStoneThickness = 11;                              // 깊이 51~61
        public const int BedrockBottomThickness = 2;                              // 깊이 62~63

        /// <summary>맵 최하단 바닥 암반 시작 깊이. Depth 가 늘어나면 이 값도 같이 내려간다(항상 맨 아래 2블록).</summary>
        public static int BedrockBottomDepth => Depth - BedrockBottomThickness;

        // --- 청크 그리드 ---
        public static int ChunksX => CeilDiv(SizeX, ChunkSize);   // 4
        public static int ChunksZ => CeilDiv(SizeZ, ChunkSize);   // 4
        public static int ChunksY => CeilDiv(Depth, ChunkSize);   // 4 (64 / 16 = 4, 나머지 없음)
        public static int TotalChunks => ChunksX * ChunksY * ChunksZ; // 64
        public static int TotalBlocks => SizeX * SizeZ * Depth;       // 262,144

        /// <summary>가장 아래 청크 레이어의 청크 y 좌표 (= -ChunksY). 청크 y 는 -ChunksY .. -1 범위.</summary>
        public static int MinChunkY => -ChunksY;

        public static int DepthOf(int y) => -1 - y;
        public static int YOfDepth(int depth) => -1 - depth;

        public static bool InBounds(int x, int y, int z)
        {
            return x >= 0 && x < SizeX
                && z >= 0 && z < SizeZ
                && y >= MinY && y < MaxYExclusive;
        }

        /// <summary>깊이 -> 블록 종류. 지형 생성과 검증 테스트가 공유하는 단일 진실 공급원.</summary>
        public static BlockType BlockAtDepth(int depth)
        {
            if (depth < 0 || depth >= Depth) return BlockType.Air;
            if (depth < DirtDepth) return BlockType.Dirt;
            if (depth < BedrockADepth) return BlockType.WeakStone;
            if (depth < BedrockADepth + BedrockAThickness) return BlockType.BedrockA;
            if (depth < BedrockBDepth) return BlockType.HardStone;
            if (depth < BedrockBDepth + BedrockBThickness) return BlockType.BedrockB;
            if (depth < BedrockCDepth) return BlockType.DeepStone;
            if (depth < BedrockCDepth + BedrockCThickness) return BlockType.BedrockC;
            if (depth < AbyssalStoneDepth) return BlockType.Quartzite;
            if (depth < AbyssalStoneDepth + AbyssalStoneThickness) return BlockType.AbyssalStone;
            return BlockType.BedrockBottom;
        }

        static int CeilDiv(int a, int b) => (a + b - 1) / b;

        /// <summary>음수까지 올바르게 내림하는 정수 나눗셈. 청크 좌표 계산에 필수 (y 가 음수이므로).</summary>
        public static int FloorDiv(int a, int b)
        {
            int q = a / b;
            if ((a % b != 0) && ((a < 0) != (b < 0))) q--;
            return q;
        }

        public static int Mod(int a, int b)
        {
            int r = a % b;
            return r < 0 ? r + b : r;
        }
    }
}
