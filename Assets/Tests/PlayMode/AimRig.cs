using ProjectMine.Game;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 조준 설치 테스트용 조작 흉내. 설치는 **조준 칸**에 되므로 플레이어를 세우고 시선을 맞춘 뒤
    /// 미너의 레이캐스트를 한 번 돌려야 한다 — 게임이 매 프레임 하는 일을 손으로 한 번 하는 것이다.
    ///
    /// 레이가 지나는 칸은 비운다. 테스트 깊이는 땅속이라 안 비우면 눈앞 흙에 맞는다.
    /// </summary>
    public static class AimRig
    {
        /// <summary>눈에서 목표까지 시선을 맞추고 조준을 갱신한다. 위치는 그대로다.</summary>
        public static void LookAt(GameBootstrap b, Vector3 point)
        {
            Vector3 eye = b.PlayerCamera.transform.position;
            Vector3 d = point - eye;
            float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float pitch = -Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg;
            b.PlayerController.RestoreLook(yaw, pitch);
            b.Miner.Tick(false, 0f);
        }

        /// <summary>칸 바닥 한가운데를 본다.</summary>
        public static void LookAtFloor(GameBootstrap b, Vector3Int cell) =>
            LookAt(b, new Vector3(cell.x + 0.5f, cell.y, cell.z + 0.5f));

        /// <summary>칸 한가운데에 서서 수평으로 facing 을 본다.</summary>
        public static void Stand(GameBootstrap b, Vector3Int cell, Facing facing)
        {
            Clear(b.World, cell);
            var t = b.PlayerController.transform;
            t.position = new Vector3(cell.x + 0.5f, cell.y + 0.02f, cell.z + 0.5f);
            b.PlayerController.RestoreLook((int)facing * 90f, 0f);
            b.Miner.Tick(false, 0f);
        }

        /// <summary>
        /// cell 에서 facing 반대쪽으로 두 칸 뒤에 서서 cell 바닥을 내려다본다.
        /// 몸은 facing 을 향하므로 기본 벨트 방향도 facing 이다. 레이는 바닥 블록 윗면에 맞고
        /// 조준 칸은 cell 이 된다.
        /// </summary>
        public static void AimAtFloor(GameBootstrap b, Vector3Int cell, Facing facing)
        {
            Vector3Int back = facing.Opposite().Delta();
            var stand = cell + back * 2;
            Clear(b.World, stand, cell + back, cell);
            Stand(b, stand, facing);
            LookAtFloor(b, cell);
        }

        /// <summary>
        /// cell 앞의 벽(cell + facing, 돌로 채운다)의 옆면을 본다. 조준 칸은 벽 앞 칸 = cell 이다.
        /// 바닥이 없는 칸을 조준하려면 이 방법뿐이다 — 바닥을 보면 그 아래 칸이 잡힌다.
        /// </summary>
        public static void AimAtWall(GameBootstrap b, Vector3Int cell, Facing facing)
        {
            Vector3Int back = facing.Opposite().Delta();
            var wall = cell + facing.Delta();
            b.World.SetBlock(wall.x, wall.y, wall.z, BlockType.WeakStone);
            Clear(b.World, cell + back, cell);
            Stand(b, cell + back, facing);
            LookAt(b, new Vector3(wall.x + 0.5f, wall.y + 0.5f, wall.z + 0.5f) - (Vector3)facing.Delta() * 0.5f);
        }

        /// <summary>칸과 그 위 칸을 비운다 (사람 키 2칸).</summary>
        public static void Clear(VoxelWorld world, params Vector3Int[] cells)
        {
            foreach (var c in cells)
            {
                world.SetBlock(c.x, c.y, c.z, BlockType.Air);
                world.SetBlock(c.x, c.y + 1, c.z, BlockType.Air);
            }
        }

        /// <summary>from 에서 facing 으로 length 칸을 2단 높이로 비운다. 시선이 쓸고 갈 복도.</summary>
        public static void Corridor(VoxelWorld world, Vector3Int from, Facing facing, int length)
        {
            for (int i = 0; i <= length; i++)
                Clear(world, from + facing.Delta() * i);
        }
    }
}
