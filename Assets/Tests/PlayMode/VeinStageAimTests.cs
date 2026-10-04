using System.Collections;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// <see cref="VeinStage.AimAtVein"/> — GameBootstrap 이 필요해 EditMode(VeinStageTests)에서 못 보는 단 하나의 도우미를 진짜 부트스트랩 위에서 증명한다.
    /// 옛 4개 복사본(MachineTests/HotbarTests/AimPlacementTests/MineInstallGateTests)이 하던 "광맥 앞 터널 + 2.2m 뒤에서 조준" 과 같은 결과여야 한다:
    /// 조준이 광맥 재질을 잡고 맞은 점이 광맥 남쪽 면(z = origin.z) 위다.
    /// </summary>
    public class VeinStageAimTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;
            MiningRig.QuietBootstrap(bootstrap);   // Tick 은 AimAtVein 이 직접 부른다
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        [UnityTest]
        public IEnumerator AimAtVein_은_광맥_남쪽_면을_조준한다()
        {
            Assert.IsTrue(VeinStage.Find(bootstrap.World, out var origin, out var type), "월드에 광맥이 없다");

            VeinStage.AimAtVein(bootstrap, origin);

            var miner = bootstrap.Miner;
            Debug.Log($"[검증] AimAtVein: 광맥 {type} @ {origin}\n" +
                      $"        조준 {miner.HasTarget}, 재질 {miner.TargetType}, 맞은 점 {miner.TargetPoint}, 파괴 가능={miner.TargetBreakable}, 사유={miner.Blocker}");

            Assert.IsTrue(miner.HasTarget, "아무것도 조준하지 못했다");
            Assert.IsTrue(VeinDistribution.IsVein(miner.TargetType), $"광맥이 아니라 {miner.TargetType} 를 조준했다");
            Assert.IsFalse(miner.TargetBreakable, "광맥은 깎을 수 없다");
            Assert.AreEqual(origin.z, miner.TargetPoint.z, 0.05f, "맞은 점이 광맥 남쪽 면(z = origin.z)이 아니다");
            Assert.GreaterOrEqual(miner.TargetPoint.x, origin.x - 0.05f);
            Assert.LessOrEqual(miner.TargetPoint.x, origin.x + VeinDistribution.VeinSize + 0.05f);
            Assert.GreaterOrEqual(miner.TargetPoint.y, origin.y - 0.05f);
            Assert.LessOrEqual(miner.TargetPoint.y, origin.y + VeinDistribution.VeinSize + 0.05f);
            yield return null;
        }

        [UnityTest]
        public IEnumerator AimAtVein_은_광맥_앞_세_칸만_비우고_광맥은_그대로_둔다()
        {
            Assert.IsTrue(VeinStage.Find(bootstrap.World, out var origin, out var type, prepare: false));
            var world = bootstrap.World;
            double veinMassBefore = CellStage.CellMass(world, origin);

            VeinStage.AimAtVein(bootstrap, origin);

            for (int dz = 1; dz <= 3; dz++)
                Assert.AreEqual(0.0, CellStage.CellMass(world, new Vector3Int(origin.x, origin.y, origin.z - dz)), 1e-12, $"광맥 앞 {dz}번째 칸이 안 비었다");
            Assert.AreEqual(veinMassBefore, CellStage.CellMass(world, origin), 1e-12, "광맥 자체가 깎였다");
            Assert.AreEqual(type, CellStage.TypeOf(world, origin));
            yield return null;
        }
    }
}
