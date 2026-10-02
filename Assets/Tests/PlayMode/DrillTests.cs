using System.Collections;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Player;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// SPEC 17장(2e-1) 드릴 — B-1 구 깎기판. 옛 드릴의 "세로 2칸 굴착" 규칙(조준 칸 위/아래 한 칸 더, 두 칸 인벤 동시 판정, 더 단단한 쪽이 시간을 정함,
    /// 두 번째 칸 하이라이트)은 B-1 에서 폐기됐다 — 드릴은 곡괭이보다 큰 구(반지름 1.6m)를 8배 x 2(옛 두 칸 이월) 속도로 깎는다.
    /// 그 규칙을 검증하던 테스트는 지웠고(구 모양·반지름·대칭은 TerrainMiningTests, 속도·티어는 여기), 굴착과 무관한 용광로·추출기 통합 두 개는 그대로 살렸다.
    /// </summary>
    public class DrillTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        PlayerMiner miner;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            MiningRig.QuietBootstrap(bootstrap);
            miner = bootstrap.Miner;
            miner.pickaxe = PickaxeTier.Drill;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        // ── 속도 · 티어 ──

        [UnityTest]
        public IEnumerator 드릴은_같은_재질을_강철_곡괭이보다_4배_빨리_깎는다()
        {
            // 배율 8 x 옛 두 칸 규칙 이월 2 = 16 vs 강철 4 → 같은 시간에 4배 부피. 약한 돌(경도 1.2)에서 2초(40틱) 터널로 잰다.
            const int ticks = 40;
            double steel, drill;
            {
                var stage = new MiningRig.Stage(bootstrap, BlockType.WeakStone, -7f);
                MiningRig.Equip(bootstrap, PickaxeTier.Steel);
                var ledger = new MiningRig.Ledger(miner);
                var pilot = new MiningRig.Pilot(bootstrap, stage.EyeAt(4f), Vector3.right);
                for (int t = 0; t < ticks; t++) { pilot.Follow(); ledger.Step(); }
                steel = ledger.Removed;
            }
            {
                var stage = new MiningRig.Stage(bootstrap, BlockType.WeakStone, -7f);   // 밀도를 처음(균질)으로 되돌린다
                MiningRig.Equip(bootstrap, PickaxeTier.Drill);
                var ledger = new MiningRig.Ledger(miner);
                var pilot = new MiningRig.Pilot(bootstrap, stage.EyeAt(4f), Vector3.right);
                for (int t = 0; t < ticks; t++) { pilot.Follow(); ledger.Step(); }
                drill = ledger.Removed;
            }
            float hardness = BlockDatabase.Hardness(BlockType.WeakStone);
            Debug.Log($"[검증] 약한 돌 {ticks}틱({ticks * MiningRig.TickDt}초): 강철 {steel:0.00}m³ (기대 {4f / hardness * ticks * MiningRig.TickDt:0.00}) / 드릴 {drill:0.00}m³ (기대 {16f / hardness * ticks * MiningRig.TickDt:0.00}) → 비 {drill / steel:0.000} (기대 4)");
            Assert.AreEqual(4f / hardness * ticks * MiningRig.TickDt, steel, steel * 0.03);
            Assert.AreEqual(16f / hardness * ticks * MiningRig.TickDt, drill, drill * 0.03);
            Assert.AreEqual(4.0, drill / steel, 0.12, "드릴은 강철보다 정확히 4배(= 16/4) 빨라야 한다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 옛_바닥_암반은_드릴만_깎고_강철은_드릴_필요라고_멎는다()
        {
            var stage = new MiningRig.Stage(bootstrap, BlockType.WeakStone, -7f);
            MiningRig.FillMaterial(bootstrap.World, stage.TunnelMin(), stage.TunnelMax, BlockType.BedrockC);

            MiningRig.Equip(bootstrap, PickaxeTier.Steel);
            stage.Aim(stage.EyeAt(3f));
            var steelBlocker = miner.Blocker;
            var steelText = MiningBlockerText.Of(miner.Blocker, miner.TargetType);
            var steelLedger = new MiningRig.Ledger(miner);
            for (int t = 0; t < 20; t++) steelLedger.Step();

            MiningRig.Equip(bootstrap, PickaxeTier.Drill);
            stage.Aim(stage.EyeAt(3f));
            bool drillBreakable = miner.TargetBreakable;
            var drillLedger = new MiningRig.Ledger(miner);
            for (int t = 0; t < 20; t++) drillLedger.Step();

            Debug.Log($"[검증] 옛 바닥 암반(깊이 38~39, 경도 {BlockDatabase.Hardness(BlockType.BedrockC)}): 강철 → {steelBlocker} \"{steelText}\", 20틱 깎임 {steelLedger.Removed:0.000}m³ / " +
                      $"드릴 → 깎임 가능={drillBreakable}, 20틱(1초) 깎임 {drillLedger.Removed:0.000}m³ (기대 {16f / BlockDatabase.Hardness(BlockType.BedrockC):0.00})");
            Assert.AreEqual(MiningBlocker.TierTooLow, steelBlocker);
            Assert.AreEqual("드릴 필요", steelText);
            Assert.AreEqual(0.0, steelLedger.Removed, 1e-9, "강철로 옛 바닥 암반이 깎였다");
            Assert.IsTrue(drillBreakable, "드릴로는 옛 바닥 암반이 깎여야 한다");
            Assert.AreEqual(16.0 / BlockDatabase.Hardness(BlockType.BedrockC), drillLedger.Removed, 0.05);
            yield return null;
        }

        // ── 다이아몬드·에메랄드 통합 ──

        [UnityTest]
        public IEnumerator 용광로는_다이아몬드와_에메랄드를_받지_않는다()
        {
            var yard = bootstrap.Yard;
            bootstrap.Inventory.Add(ItemType.Furnace, 1);
            var cell = new Vector3Int(30, 0, 30);
            var furnace = yard.InstallFurnace(cell);
            Assert.IsNotNull(furnace);

            bool acceptedDiamond = furnace.TryAcceptOre(ItemType.DiamondOre);
            bool acceptedEmerald = furnace.TryAcceptOre(ItemType.EmeraldOre);
            Debug.Log($"[검증] 용광로 다이아몬드 투입={acceptedDiamond}, 에메랄드 투입={acceptedEmerald} (둘 다 거부여야 한다)");

            Assert.IsFalse(acceptedDiamond, "용광로가 다이아몬드를 받았다");
            Assert.IsFalse(acceptedEmerald, "용광로가 에메랄드를 받았다");

            // 대조군: 기존 광석은 그대로 받는다 — 이 테스트가 "용광로가 통째로 고장" 인지 "다이아·에메랄드만
            // 막힘" 인지 가른다.
            bool acceptedCopper = furnace.TryAcceptOre(ItemType.CopperOre);
            Assert.IsTrue(acceptedCopper, "대조군(구리)까지 막히면 용광로 자체가 고장난 것이다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 다이아몬드_에메랄드_광맥에_추출기를_설치할_수_있다()
        {
            var world = bootstrap.World;
            var yard = bootstrap.Yard;

            // 깊이 45(심연 규암, 2e-1) — 손으로 다이아몬드 광맥을 심는다(자연 생성 탐색 없이 결정적으로).
            // PlaceVein 은 자리에 이미 광맥이 있으면 거부한다 — 이 depth 대는 2e-1부터 자연 광맥도 생기므로
            // 먼저 3x3x3 을 평범한 지층(Quartzite)으로 밀어 겹침을 없앤다.
            int y = WorldSettings.YOfDepth(45);
            var origin = new Vector3Int(20, y, 20);
            for (int dy = 0; dy < VeinDistribution.VeinSize; dy++)
            for (int dz = 0; dz < VeinDistribution.VeinSize; dz++)
            for (int dx = 0; dx < VeinDistribution.VeinSize; dx++)
                world.SetBlock(origin.x + dx, origin.y + dy, origin.z + dz, BlockType.Quartzite);
            Assert.IsTrue(world.PlaceVein(origin, BlockType.DiamondVein), "다이아몬드 광맥을 못 심었다");

            var topCenter = origin + new Vector3Int(1, VeinDistribution.VeinSize, 1);
            world.SetBlock(topCenter.x, topCenter.y, topCenter.z, BlockType.Air);   // 추출기 자리를 파낸다

            bootstrap.Inventory.Add(ItemType.ExtractorPortable, 1);
            bool ok = yard.CanInstallExtractor(origin, BlockType.DiamondVein, out string reason);
            var extractor = yard.InstallExtractor(origin, BlockType.DiamondVein, ExtractorTier.Portable);

            Debug.Log($"[검증] 다이아몬드 광맥 추출기 설치 — 허용={ok}(\"{reason ?? "-"}\"), 설치됨={extractor != null}, " +
                      $"산출={(extractor != null ? extractor.Produced.ToString() : "-")}");

            Assert.IsTrue(ok, $"다이아몬드 광맥에 추출기를 못 놓는다: {reason}");
            Assert.IsNotNull(extractor);
            Assert.AreEqual(ItemType.DiamondOre, extractor.Produced, "추출기 산출물이 다이아몬드가 아니다");
            yield return null;
        }
    }
}
