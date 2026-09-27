namespace ProjectMine.Voxel
{
    /// <summary>
    /// SPEC 3장 "맵 크기 (프로토타입): 가로세로 64x64 블록, 깊이 40 블록" 을 그대로 상수화한다.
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
        public const int Depth = 40;

        /// <summary>가장 깊은 블록의 y (= -40). 유효 y 범위는 [MinY, MaxYExclusive).</summary>
        public const int MinY = -Depth;
        public const int MaxYExclusive = 0;

        // --- 지층 경계 (SPEC 3장 암반층 표) ---
        // 암반층 두께는 SPEC의 "두께 1~2블록" 중 2블록을 채택했다.
        public const int DirtDepth = 4;             // 깊이 0~3   : 흙
        public const int BedrockADepth = 10;        // 깊이 10~11 : 암반층 A
        public const int BedrockAThickness = 2;
        public const int BedrockBDepth = 25;        // 깊이 25~26 : 암반층 B
        public const int BedrockBThickness = 2;
        public const int FloorThickness = 2;        // 깊이 38~39 : 바닥 암반. 아랫면이 정확히 깊이 40m 평면.
        public static int FloorDepth => Depth - FloorThickness;

        // --- 청크 그리드 ---
        public static int ChunksX => CeilDiv(SizeX, ChunkSize);   // 4
        public static int ChunksZ => CeilDiv(SizeZ, ChunkSize);   // 4
        public static int ChunksY => CeilDiv(Depth, ChunkSize);   // 3 (40 / 16 = 2.5 -> 3)
        public static int TotalChunks => ChunksX * ChunksY * ChunksZ; // 48
        public static int TotalBlocks => SizeX * SizeZ * Depth;       // 163,840

        /// <summary>가장 아래 청크 레이어의 청크 y 좌표 (= -3). 청크 y 는 -ChunksY .. -1 범위.</summary>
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
            if (depth < FloorDepth) return BlockType.DeepStone;
            return BlockType.BedrockFloor;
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
