using UnityEngine;

namespace ProjectMine.Voxel
{
    /// <summary>
    /// SPEC 3장 + 2e-1(17장) "맵 크기: 가로세로 64x64 블록, 깊이 64 블록" 을 그대로 상수화한다.
    ///
    /// 좌표계 규약
    ///  - 월드 좌표는 Unity 표준 Y-up 미터다. 맵은 x,z ∈ [0,64) / y ∈ [-64,0) 를 차지한다.
    ///  - 맨 위 지층(깊이 0)의 윗면이 정확히 y = 0 이다. 플레이어는 그 위에서 시작한다.
    ///  - 깊이(depth) 는 아래로 증가하는 값으로 depth = -1 - floor(y) 로 환산한다 (깊이 d 의 층 = y ∈ [-d-1, -d)).
    ///  - B-1 이전에는 지형이 1m 블록이었고 블록 (x,y,z) 가 [x,x+1]x[y,y+1]x[z,z+1] 를 차지했다.
    ///    지금은 0.5m 간격 밀도 표본이 지형이다(아래 "밀도 격자"). 설치물은 여전히 1m 정수 칸에 놓이지만(칸 좌표 = 칸의 최소 모서리),
    ///    지형을 칸으로 읽지 않고 칸의 표본 열을 직접 읽는다(<see cref="PlacementGround"/>).
    /// </summary>
    public static class WorldSettings
    {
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

        // --- 밀도 격자 (B-1: 블록 -> 밀도 지형) ---
        // 지형은 더 이상 1m 블록이 아니라 0.5m 간격 표본의 밀도(0~1)와 재질이다. 맵 크기(미터)는 그대로고
        // 표본이 축마다 SamplesPerMeter 배 촘촘해졌다. 표본은 칸 중심에 놓인다 — 표본 (i,j,k) 의 월드 위치는
        // ((i+0.5)h, MinY+(j+0.5)h, (k+0.5)h) 이고 h = SampleSize. 그래서 지표면(y=0)이 표본 사이의 정확히
        // 한가운데에 와서, 밀도가 0.5 를 지나는 면이 y=0 에 그대로 놓인다(지상 박스·경사로 끝과 어긋나지 않는다).

        /// <summary>미터당 표본 수. 2 = 표본 간격 0.5m. 높이면 둥글지만 메쉬·충돌 비용이 표본 수에 비례해 는다.</summary>
        public const int SamplesPerMeter = 2;

        /// <summary>표본 간격 (m).</summary>
        public const float SampleSize = 1f / SamplesPerMeter;

        public const int SamplesX = SizeX * SamplesPerMeter;   // 128
        public const int SamplesZ = SizeZ * SamplesPerMeter;   // 128
        public const int SamplesY = Depth * SamplesPerMeter;   // 128
        public const int TotalSamples = SamplesX * SamplesY * SamplesZ;   // 2,097,152

        /// <summary>청크 한 변의 표본 수. 16 이면 청크 하나가 8m 다.</summary>
        public const int ChunkSamples = 16;

        /// <summary>청크 한 변의 길이 (m).</summary>
        public const float ChunkMeters = ChunkSamples * SampleSize;

        // --- 청크 그리드 ---
        public const int ChunksX = SamplesX / ChunkSamples;   // 8
        public const int ChunksZ = SamplesZ / ChunkSamples;   // 8
        public const int ChunksY = SamplesY / ChunkSamples;   // 8
        public const int TotalChunks = ChunksX * ChunksY * ChunksZ; // 512
        public static int TotalBlocks => SizeX * SizeZ * Depth;       // 262,144 (1m³ 단위 환산 부피, 옛 블록 수와 같다)

        /// <summary>가장 아래 청크 레이어의 청크 y 좌표 (= -ChunksY). 청크 y 는 -ChunksY .. -1 범위.</summary>
        public static int MinChunkY => -ChunksY;

        /// <summary>표본 하나가 대표하는 부피 (m³). 0.5m 간격이면 0.125.</summary>
        public const float SampleVolume = SampleSize * SampleSize * SampleSize;

        /// <summary>표본 i 의 월드 x/z 중심.</summary>
        public static float SampleCenter(int i) => (i + 0.5f) * SampleSize;

        /// <summary>표본 j 의 월드 y 중심.</summary>
        public static float SampleCenterY(int j) => MinY + (j + 0.5f) * SampleSize;

        /// <summary>월드 x/z 좌표를 가장 가까운 표본 인덱스로 (내림 기준 = 그 점을 품은 표본 칸).</summary>
        public static int SampleIndexOf(float worldCoord) => Mathf.FloorToInt(worldCoord / SampleSize);

        /// <summary>월드 y 좌표가 속한 표본 칸의 인덱스.</summary>
        public static int SampleIndexOfY(float worldY) => Mathf.FloorToInt((worldY - MinY) / SampleSize);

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
