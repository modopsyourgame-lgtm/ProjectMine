using System.Text;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// B-1: 설치물 테스트가 레거시 칸 호환 층(VoxelWorld.GetBlock/SetBlock = 1m 칸 = 표본 8개) 위에서 옛 블록 세계를 흉내 낼 때 쓰는 스테이징 도우미.
    ///
    /// 설치물(레일·컨베이어 …)의 "칸이 비었나 / 아래 칸이 단단한가" 판정은 아직 1m 칸 기준이다(B-2 에서 새 지형에 맞춘다).
    /// 새 지형의 입구 트렌치는 경사로 박스 윗면 아래 8cm 에서 둥글게 파여 있어서, 표면 레일 칸(<see cref="RailNetwork.SurfaceRampCell"/>)의
    /// 8개 표본 평균 밀도가 0.5 를 넘는(= GetBlock 이 고체로 읽는) 컬럼이 있다 → "블록 안에는 놓을 수 없다".
    /// 어느 컬럼이 그런지는 <see cref="CarveEntranceRampCells"/> 가 비우기 전에 한 번 로그로 찍는다(측정값).
    /// 측정(2026-10-02, z=31): x=2·4·7·9 네 컬럼이 고체로 읽혔다 — 예) x=2 칸 (2,-1,31) 고체 표본 6/8·평균 밀도 0.624, x=4 칸 (4,-2,31) 4/8·0.527.
    /// 옛 블록 세계에서는 그 칸과 그 위가 전부 공기 칸이었으므로, 테스트가 그 칸들을 칸 단위로 비워 옛 상태를 만든다.
    /// 경사로 박스(프리미티브 콜라이더)가 수레·플레이어를 받치므로 아래로 파낸 것은 주행에 영향이 없다.
    /// </summary>
    public static class LegacyStaging
    {
        static bool reported;

        /// <summary>
        /// 입구 경사로 구간(x 2~10, z 30~32)의 표면 레일 칸과 그 위 칸(y ≤ -1)을 전부 공기 칸으로 만든다 — 옛 블록 지형과 같은 판정이 되게.
        /// 호출 뒤 <see cref="VoxelWorld.FlushDirtyChunks"/> 까지 한다.
        /// </summary>
        public static void CarveEntranceRampCells(VoxelWorld world)
        {
            if (!reported)
            {
                reported = true;
                ReportRampCells(world);
            }

            for (int x = SurfaceWorld.TrenchStartX; x < SurfaceWorld.TrenchEndX; x++)
            for (int z = SurfaceWorld.TrenchMinZ; z <= SurfaceWorld.TrenchMaxZ; z++)
            {
                int top = RailNetwork.SurfaceRampCell(x, z).y;
                for (int y = top; y <= -1; y++) world.SetBlock(x, y, z, BlockType.Air);
            }
            world.FlushDirtyChunks();
        }

        /// <summary>비우기 전, 표면 레일 칸(z=LaneZ)마다 고체 표본 수 / 평균 밀도 / GetBlock 판정을 한 번 찍는다.</summary>
        static void ReportRampCells(VoxelWorld world)
        {
            int z = (int)SurfaceWorld.LaneZ;
            var sb = new StringBuilder("[검증] 입구 경사로 표면 레일 칸의 옛 칸 판정 (비우기 전, z=" + z + ", 칸 8 표본 중 고체 수 / 평균 밀도 / GetBlock)" + System.Environment.NewLine);
            int solidCells = 0;
            for (int x = SurfaceWorld.TrenchStartX; x < SurfaceWorld.TrenchEndX; x++)
            {
                var c = RailNetwork.SurfaceRampCell(x, z);
                int i0 = x * WorldSettings.SamplesPerMeter;
                int j0 = (c.y - WorldSettings.MinY) * WorldSettings.SamplesPerMeter;
                int k0 = z * WorldSettings.SamplesPerMeter;
                int solid = 0, total = 0;
                long sum = 0;
                for (int dk = 0; dk < WorldSettings.SamplesPerMeter; dk++)
                for (int dj = 0; dj < WorldSettings.SamplesPerMeter; dj++)
                for (int di = 0; di < WorldSettings.SamplesPerMeter; di++)
                {
                    int d = world.Field.Density[DensityField.Index(i0 + di, j0 + dj, k0 + dk)];
                    sum += d; total++;
                    if (d >= DensityScale.Iso) solid++;
                }
                var block = world.GetBlock(c.x, c.y, c.z);
                bool isSolid = BlockDatabase.IsSolid(block);
                if (isSolid) solidCells++;
                sb.AppendLine($"        x={x,-2} 칸 {c,-12} 고체 표본 {solid}/{total}, 평균 밀도 {sum / (double)total / DensityScale.Full:0.000} -> {block} ({(isSolid ? "고체: 레일 설치 거부" : "공기: 설치 가능")})");
            }
            sb.AppendLine($"        고체로 읽히는 컬럼 {solidCells}개 / {SurfaceWorld.TrenchEndX - SurfaceWorld.TrenchStartX}개 -> 이 칸들을 비워야 옛 판정과 같아진다");
            Debug.Log(sb.ToString());
        }
    }
}
