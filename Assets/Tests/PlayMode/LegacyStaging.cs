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
    /// 8개 표본 중 절반 넘게가 고체로 읽히는 컬럼이 있다(예: x=2 의 칸 y=-1 — 표본 6/8 이 고체) → "블록 안에는 놓을 수 없다".
    /// 옛 블록 세계에서는 그 칸과 그 위가 전부 공기 칸이었으므로, 테스트가 그 칸들을 칸 단위로 비워 옛 상태를 만든다.
    /// 경사로 박스(프리미티브 콜라이더)가 수레·플레이어를 받치므로 아래로 파낸 것은 주행에 영향이 없다.
    /// </summary>
    public static class LegacyStaging
    {
        /// <summary>
        /// 입구 경사로 구간(x 2~10, z 30~32)의 표면 레일 칸과 그 위 칸(y ≤ -1)을 전부 공기 칸으로 만든다 — 옛 블록 지형과 같은 판정이 되게.
        /// 호출 뒤 <see cref="VoxelWorld.FlushDirtyChunks"/> 까지 한다.
        /// </summary>
        public static void CarveEntranceRampCells(VoxelWorld world)
        {
            for (int x = SurfaceWorld.TrenchStartX; x < SurfaceWorld.TrenchEndX; x++)
            for (int z = SurfaceWorld.TrenchMinZ; z <= SurfaceWorld.TrenchMaxZ; z++)
            {
                int top = RailNetwork.SurfaceRampCell(x, z).y;
                for (int y = top; y <= -1; y++) world.SetBlock(x, y, z, BlockType.Air);
            }
            world.FlushDirtyChunks();
        }
    }
}
