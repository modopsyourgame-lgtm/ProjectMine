using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace ProjectMine.Voxel
{
    /// <summary>
    /// 생성된 지형이 SPEC 3장 암반층 표대로 배치됐는지 실제 블록을 읽어서 검증한다.
    /// 상수 표를 다시 읽는 게 아니라 VoxelWorld.GetBlock 결과를 스캔하므로,
    /// 청크 분할/좌표 변환에 버그가 있으면 여기서 잡힌다.
    /// </summary>
    public static class WorldDiagnostics
    {
        public struct Stratum
        {
            public BlockType Type;
            public int MinDepth;
            public int MaxDepth;          // 포함
            public int Thickness => MaxDepth - MinDepth + 1;
            public int TopY => WorldSettings.YOfDepth(MinDepth);
            public int BottomY => WorldSettings.YOfDepth(MaxDepth);
        }

        /// <summary>깊이 0부터 아래로 훑으며 연속된 같은 종류 구간을 지층으로 묶는다.</summary>
        public static List<Stratum> ScanStrata(VoxelWorld world, int x = 0, int z = 0)
        {
            var result = new List<Stratum>();
            for (int depth = 0; depth < WorldSettings.Depth; depth++)
            {
                BlockType type = world.GetBlock(x, WorldSettings.YOfDepth(depth), z);
                if (result.Count > 0 && result[result.Count - 1].Type == type)
                {
                    var last = result[result.Count - 1];
                    last.MaxDepth = depth;
                    result[result.Count - 1] = last;
                }
                else
                {
                    result.Add(new Stratum { Type = type, MinDepth = depth, MaxDepth = depth });
                }
            }
            return result;
        }

        /// <summary>
        /// 지정한 지층이 맵 전체(64x64 컬럼 전부)에서 같은 깊이에 있는지 확인한다.
        /// 하나라도 어긋나면 false 와 어긋난 좌표를 돌려준다.
        /// </summary>
        public static bool VerifyLayerUniform(VoxelWorld world, int depth, BlockType expected, out Vector3Int firstMismatch)
        {
            int y = WorldSettings.YOfDepth(depth);
            for (int z = 0; z < WorldSettings.SizeZ; z++)
            for (int x = 0; x < WorldSettings.SizeX; x++)
            {
                if (world.GetBlock(x, y, z) != expected)
                {
                    firstMismatch = new Vector3Int(x, y, z);
                    return false;
                }
            }
            firstMismatch = default;
            return true;
        }

        public struct OreCount
        {
            public int Depth;
            public int Copper;
            public int Iron;
            public int Gold;
            public int Diamond;   // 2e-1
            public int Emerald;   // 2e-1
            public int HostBlocks;   // 그 깊이에서 광석이 놓일 수 있었던 칸 수

            /// <summary>이 밴드의 실측 개수. band.Ore 로 물어야 실수로 다른 광종을 세지 않는다(2e-1 이전엔
            /// Copper/Iron 이 아니면 무조건 Gold 라고 가정하는 실수가 있었다 — 밴드가 3개일 땐 안 드러났다).</summary>
            public int For(BlockType ore)
            {
                switch (ore)
                {
                    case BlockType.CopperOre: return Copper;
                    case BlockType.IronOre: return Iron;
                    case BlockType.GoldOre: return Gold;
                    case BlockType.DiamondOre: return Diamond;
                    case BlockType.EmeraldOre: return Emerald;
                    default: return 0;
                }
            }
        }

        /// <summary>
        /// 실제 생성된 지형을 전부 훑어 깊이별 광석 개수를 센다.
        /// 상수표를 다시 읽는 게 아니라 GetBlock 결과를 세므로, 배치 로직에 버그가 있으면 여기서 드러난다.
        /// </summary>
        public static List<OreCount> CountOreByDepth(VoxelWorld world)
        {
            var result = new List<OreCount>(WorldSettings.Depth);
            for (int depth = 0; depth < WorldSettings.Depth; depth++)
            {
                var row = new OreCount { Depth = depth };
                bool hostable = OreDistribution.CanHostOre(WorldSettings.BlockAtDepth(depth));
                if (hostable) row.HostBlocks = WorldSettings.SizeX * WorldSettings.SizeZ;

                int y = WorldSettings.YOfDepth(depth);
                for (int z = 0; z < WorldSettings.SizeZ; z++)
                for (int x = 0; x < WorldSettings.SizeX; x++)
                {
                    switch (world.GetBlock(x, y, z))
                    {
                        case BlockType.CopperOre: row.Copper++; break;
                        case BlockType.IronOre: row.Iron++; break;
                        case BlockType.GoldOre: row.Gold++; break;
                        case BlockType.DiamondOre: row.Diamond++; break;
                        case BlockType.EmeraldOre: row.Emerald++; break;
                    }
                }
                result.Add(row);
            }
            return result;
        }

        public static string DescribeOreDistribution(VoxelWorld world)
        {
            var rows = CountOreByDepth(world);
            var sb = new StringBuilder();
            sb.AppendLine("[광석] 깊이별 등장 비율 — 실제 생성된 지형을 센 값 / 의도한 확률");
            sb.AppendLine("  깊이  지층              구리 (실측 / 의도)          철 (실측 / 의도)           금 (실측 / 의도)" +
                          "           다이아 (실측 / 의도)       에메랄드 (실측 / 의도)");

            int totalCu = 0, totalFe = 0, totalAu = 0, totalDi = 0, totalEm = 0;
            foreach (var row in rows)
            {
                totalCu += row.Copper;
                totalFe += row.Iron;
                totalAu += row.Gold;
                totalDi += row.Diamond;
                totalEm += row.Emerald;
                if (row.HostBlocks == 0) continue;

                sb.AppendLine($"  {row.Depth,4}  {WorldSettings.BlockAtDepth(row.Depth),-14}" +
                              Cell(row.Copper, row.HostBlocks, BlockType.CopperOre, row.Depth) +
                              Cell(row.Iron, row.HostBlocks, BlockType.IronOre, row.Depth) +
                              Cell(row.Gold, row.HostBlocks, BlockType.GoldOre, row.Depth) +
                              Cell(row.Diamond, row.HostBlocks, BlockType.DiamondOre, row.Depth) +
                              Cell(row.Emerald, row.HostBlocks, BlockType.EmeraldOre, row.Depth));
            }

            int total = totalCu + totalFe + totalAu + totalDi + totalEm;
            sb.AppendLine($"  합계  구리 {totalCu:N0} / 철 {totalFe:N0} / 금 {totalAu:N0} / 다이아 {totalDi:N0} / 에메랄드 {totalEm:N0} " +
                          $"= {total:N0}개 (맵 전체 {WorldSettings.TotalBlocks:N0}칸의 {total * 100f / WorldSettings.TotalBlocks:0.00}%)");
            return sb.ToString();
        }

        static string Cell(int actual, int host, BlockType ore, int depth)
        {
            float expected = 0f;
            foreach (var band in OreDistribution.Bands)
                if (band.Ore == ore) expected = OreDistribution.ChanceAt(band, depth);

            float actualPct = host == 0 ? 0f : actual * 100f / host;
            return $"{actual,5}개 {actualPct,5:0.00}% /{expected * 100f,5:0.00}%   ";
        }

        public static IEnumerable<string> DescribeStrata(VoxelWorld world)
        {
            foreach (var s in ScanStrata(world))
            {
                bool isBedrock = s.Type == BlockType.BedrockA
                              || s.Type == BlockType.BedrockB
                              || s.Type == BlockType.BedrockC
                              || s.Type == BlockType.BedrockBottom;

                string tier = BlockDatabase.RequiredTier(s.Type) == BlockDatabase.Unbreakable
                    ? "파괴 불가"
                    : ((PickaxeTier)BlockDatabase.RequiredTier(s.Type)).ToString();

                yield return $"[지층] {(isBedrock ? "** " : "   ")}{s.Type,-12} 깊이 {s.MinDepth,2}~{s.MaxDepth,2} " +
                             $"(두께 {s.Thickness}블록, y {s.TopY}~{s.BottomY}) 필요곡괭이={tier}";
            }
        }
    }
}
