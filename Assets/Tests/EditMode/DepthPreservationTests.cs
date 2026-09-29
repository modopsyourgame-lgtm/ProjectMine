using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 2e-1(광산 깊이 40→64 확장) 안전망. 기존 깊이 0~39 지형 배치가 그대로인지 실측 체크섬으로 증명한다.
    ///
    /// PristineBlockAt(생성 로직 그대로, 청크 생성 없이 순수 함수로)으로 깊이 0~39 x 64(x) x 64(z) 전부를
    /// 고정 순서(depth -> z -> x)로 훑어 FNV-1a 로 누적한 값이다. 지층 경계, 광석 확률, 광맥 배치 중
    /// 하나라도 흔들리면 이 값이 바뀐다 — "기존 0~39 지층 배치는 그대로 두고 그 아래를 새로 만든다"는
    /// 요구를 숫자 하나로 증명한다.
    ///
    /// 기대값은 2e-1 작업 시작 시점(HEAD, WorldSettings.Depth=40)에서 이 테스트를 실제로 돌려 얻었다 —
    /// 추측값이 아니다. Depth=64 로 바뀐 뒤에도 이 값이 그대로 나와야 한다.
    /// </summary>
    public class DepthPreservationTests
    {
        const int Seed = 20260902;   // VoxelWorld.seed 기본값과 같다
        const int LegacyDepth = 40;  // 이 테스트는 항상 "예전 0~39 구간"만 본다 — WorldSettings.Depth 를 보면 안 된다

        [Test]
        public void 깊이_0에서_39까지_지형_체크섬이_기존값과_같다()
        {
            uint hash = 2166136261u;
            for (int depth = 0; depth < LegacyDepth; depth++)
            {
                int wy = WorldSettings.YOfDepth(depth);
                for (int wz = 0; wz < WorldSettings.SizeZ; wz++)
                for (int wx = 0; wx < WorldSettings.SizeX; wx++)
                {
                    BlockType type = VoxelWorld.PristineBlockAt(wx, wy, wz, Seed);
                    unchecked { hash = (hash ^ (byte)type) * 16777619u; }
                }
            }

            Debug.Log($"[검증] 깊이 0~39 체크섬 = {hash}u (0x{hash:X8})");
            Assert.AreEqual(1742972716u, hash, "깊이 0~39 지형 배치가 실측 기준값에서 벗어났다");
        }
    }
}
