#if PM_B1_LEGACY // B-1: 블록 지형 전제(세로 2칸 규칙·1m 청크 좌표) 테스트 — 새 지형 테스트로 교체될 때까지 컴파일에서 제외. DEVLOG B-1 항목의 제외 목록 참고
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
    /// SPEC 17장(2e-1) 드릴. 세로 2칸 굴착 방향, 두 번째 칸의 파괴 가능 여부, 인벤 동시 판정,
    /// 파괴 시간(둘 중 더 오래 걸리는 쪽), 하이라이트 두 번째 칸 표시를 실제 부트스트랩 위에서 확인한다.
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

            bootstrap.PlayerController.enabled = false;
            bootstrap.Panning.enabled = false;
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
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

        /// <summary>
        /// standCell 에 서서(발 높이 = standCell.y) standCell 에서 facing 방향으로 한 칸 나간 벽,
        /// 그 벽의 y 를 wallYOffset 만큼 올리거나 내린 위치를 조준한다. AimRig.AimAtWall 과 같은
        /// 방식이되 발 높이와 벽 높이를 따로 조절한다 — 머리 높이/발 높이 벽 케이스를 둘 다 만들려면 필요하다.
        /// </summary>
        static void StandAndAimAtWallOffset(GameBootstrap b, Vector3Int standCell, Facing facing, int wallYOffset, BlockType wallType)
        {
            Vector3Int back = facing.Opposite().Delta();
            Vector3Int wall = standCell + facing.Delta() + new Vector3Int(0, wallYOffset, 0);
            b.World.SetBlock(wall.x, wall.y, wall.z, wallType);
            AimRig.Clear(b.World, standCell + back, standCell);
            AimRig.Stand(b, standCell, facing);
            AimRig.LookAt(b, new Vector3(wall.x + 0.5f, wall.y + 0.5f, wall.z + 0.5f) - (Vector3)facing.Delta() * 0.5f);
        }

        void Hold(float seconds)
        {
            int frames = Mathf.CeilToInt(seconds / (1f / 60f));
            for (int i = 0; i < frames; i++) miner.Tick(true, 1f / 60f);
        }

        // ── 방향 판정 ────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 발_높이_벽을_조준하면_위_칸을_같이_판다()
        {
            var stand = new Vector3Int(10, WorldSettings.YOfDepth(5), 10);
            StandAndAimAtWallOffset(bootstrap, stand, Facing.North, 0, BlockType.WeakStone);
            miner.Tick(false, 0f);

            var wall = stand + Facing.North.Delta();
            Debug.Log($"[검증] 발 높이 벽 조준 — 조준={miner.TargetBlock}(발높이와 같음), " +
                      $"두번째칸={miner.HasSecondaryTarget}/{miner.SecondaryBlock}");

            Assert.AreEqual(wall, miner.TargetBlock);
            Assert.IsTrue(miner.HasSecondaryTarget, "발 높이 벽을 조준했는데 두 번째 칸이 없다");
            Assert.AreEqual(wall + Vector3Int.up, miner.SecondaryBlock, "발 높이 벽이면 위 칸을 같이 파야 한다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 머리_높이_벽을_조준하면_아래_칸을_같이_판다()
        {
            var stand = new Vector3Int(10, WorldSettings.YOfDepth(5), 10);
            StandAndAimAtWallOffset(bootstrap, stand, Facing.North, 1, BlockType.WeakStone);
            miner.Tick(false, 0f);

            var wall = stand + Facing.North.Delta() + Vector3Int.up;
            Debug.Log($"[검증] 머리 높이 벽 조준 — 조준={miner.TargetBlock}(발보다 한 칸 위), " +
                      $"두번째칸={miner.HasSecondaryTarget}/{miner.SecondaryBlock}");

            Assert.AreEqual(wall, miner.TargetBlock);
            Assert.IsTrue(miner.HasSecondaryTarget, "머리 높이 벽을 조준했는데 두 번째 칸이 없다");
            Assert.AreEqual(wall + Vector3Int.down, miner.SecondaryBlock, "머리 높이 벽이면 아래 칸을 같이 파야 한다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 바닥을_내려다보면_한_칸_더_아래를_같이_판다()
        {
            var target = new Vector3Int(10, WorldSettings.YOfDepth(6), 10);
            // 대각선으로 내려다보면(AimRig.AimAtFloor 처럼 옆에서) 눈높이 대비 이동거리에 따라 옆면을 맞힐 수
            // 있다(실측으로 확인함 — 법선이 (0,0,-1)로 나왔다). 수평 성분을 0으로 만들어야 확실히 윗면을 맞힌다 —
            // 바로 위에서 똑바로 내려다본다.
            // 자연 지형은 지표 바로 아래부터 꽉 차 있다 — 눈(발+1.56 위)까지 전부 비워야 위에서 똑바로 내려다볼 수 있다.
            for (int dy = 1; dy <= 8; dy++)
                bootstrap.World.SetBlock(target.x, target.y + dy, target.z, BlockType.Air);
            bootstrap.World.SetBlock(target.x, target.y, target.z, BlockType.WeakStone);
            bootstrap.World.FlushDirtyChunks();

            var player = bootstrap.PlayerController.transform;
            var cc = player.GetComponent<CharacterController>();
            bool wasEnabled = cc.enabled;
            if (wasEnabled) cc.enabled = false;
            player.position = new Vector3(target.x + 0.5f, target.y + 3f, target.z + 0.5f);
            if (wasEnabled) cc.enabled = true;
            player.rotation = Quaternion.identity;
            AimRig.LookAt(bootstrap, new Vector3(target.x + 0.5f, target.y, target.z + 0.5f));
            miner.Tick(false, 0f);

            Debug.Log($"[검증] 바닥 조준 — 조준={miner.TargetBlock}, 법선={miner.TargetNormal}, " +
                      $"두번째칸={miner.HasSecondaryTarget}/{miner.SecondaryBlock}");

            Assert.AreEqual(target, miner.TargetBlock);
            Assert.IsTrue(miner.HasSecondaryTarget);
            Assert.AreEqual(target + Vector3Int.down, miner.SecondaryBlock, "바닥을 보면 한 칸 더 아래를 파야 한다(수직 갱도 하강)");
            yield return null;
        }

        // ── 두 번째 칸이 파괴 불가능할 때 ────────────────────────────────────

        [UnityTest]
        public IEnumerator 조준_블록_바로_아래가_맵_최하단이면_그쪽은_안_판다()
        {
            // y 는 위로(+) 갈수록 얕아진다. 발 높이 = 맵 최하단(깊이 62)에 두고 머리 높이(한 칸 위 = 깊이 61,
            // AbyssalStone, 파괴 가능)를 조준하면 규칙상 두 번째 칸은 "아래"(다시 깊이 62 = BedrockBottom) 다.
            // 플레이어가 실제로 그 자리에 설 수 있는지는 이 합성 테스트와 무관하다 — Tick 은 물리를 안 돌린다.
            var stand = new Vector3Int(12, WorldSettings.YOfDepth(WorldSettings.Depth - 2), 12);   // 깊이 62
            StandAndAimAtWallOffset(bootstrap, stand, Facing.North, 1, BlockType.AbyssalStone);     // 벽은 한 칸 위(깊이 61)
            miner.Tick(false, 0f);

            var wall = stand + Facing.North.Delta() + Vector3Int.up;
            var secondary = wall + Vector3Int.down;   // = stand 의 y — 깊이 62, BedrockBottom
            Debug.Log($"[검증] 최하단 위 칸을 머리높이로 조준 — 조준={miner.TargetBlock}({bootstrap.World.GetBlock(wall)}), " +
                      $"두번째칸후보={secondary}({bootstrap.World.GetBlock(secondary)}), " +
                      $"두번째칸있음={miner.HasSecondaryTarget}, 파괴가능={miner.TargetBreakable}");

            Assert.AreEqual(wall, miner.TargetBlock);
            Assert.AreEqual(BlockType.BedrockBottom, bootstrap.World.GetBlock(secondary), "무대 전제 — 그 자리가 맵 최하단이어야 한다");
            Assert.IsTrue(miner.TargetBreakable, "조준 블록(AbyssalStone) 자체는 드릴로 파괴 가능해야 한다");
            Assert.IsFalse(miner.HasSecondaryTarget, "아래 칸이 맵 최하단(파괴 불가)인데 두 번째 칸으로 잡히면 안 된다");
            yield return null;
        }

        // ── 실제 파괴 + 드랍 ─────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 두_칸_모두_광석이면_둘_다_인벤에_들어간다()
        {
            var stand = new Vector3Int(14, WorldSettings.YOfDepth(5), 14);
            var wall = stand + Facing.North.Delta();
            var secondary = wall + Vector3Int.up;   // 발 높이 벽 -> 위 칸이 두 번째

            bootstrap.World.SetBlock(wall.x, wall.y, wall.z, BlockType.CopperOre);
            bootstrap.World.SetBlock(secondary.x, secondary.y, secondary.z, BlockType.IronOre);
            AimRig.Clear(bootstrap.World, stand + Facing.South.Delta(), stand);
            AimRig.Stand(bootstrap, stand, Facing.North);
            AimRig.LookAt(bootstrap, new Vector3(wall.x + 0.5f, wall.y + 0.5f, wall.z + 0.5f) - (Vector3)Facing.North.Delta() * 0.5f);
            miner.Tick(false, 0f);

            Assert.AreEqual(wall, miner.TargetBlock, "무대 전제 — 조준 블록이 구리 자리(wall)여야 한다");
            Assert.IsTrue(miner.HasSecondaryTarget);
            Assert.IsTrue(miner.TargetBreakable);

            int cuBefore = bootstrap.Inventory.TotalCount(ItemType.CopperOre);
            int feBefore = bootstrap.Inventory.TotalCount(ItemType.IronOre);

            Hold(2f);   // 드릴 8x 기준 두 광석(모암 경도 따름) 파괴에 충분한 시간

            int cuAfter = bootstrap.Inventory.TotalCount(ItemType.CopperOre);
            int feAfter = bootstrap.Inventory.TotalCount(ItemType.IronOre);
            Debug.Log($"[검증] 두 칸 동시 채굴 — 구리 {cuBefore}->{cuAfter}, 철 {feBefore}->{feAfter}, " +
                      $"블록 {bootstrap.World.GetBlock(wall)}/{bootstrap.World.GetBlock(secondary)}");

            Assert.AreEqual(BlockType.Air, bootstrap.World.GetBlock(wall), "조준 블록이 안 파였다");
            Assert.AreEqual(BlockType.Air, bootstrap.World.GetBlock(secondary), "두 번째 칸이 안 파였다");
            Assert.AreEqual(cuBefore + 1, cuAfter, "구리가 인벤에 안 들어갔다");
            Assert.AreEqual(feBefore + 1, feAfter, "철이 인벤에 안 들어갔다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 두_칸_다_들어갈_자리가_없으면_아예_안_판다()
        {
            // 빈 칸을 딱 하나만 남긴다 — 서로 다른 두 광종이 동시에 필요하면 자리가 모자라야 한다.
            var inv = bootstrap.Inventory;
            for (int i = 0; i < inv.SlotCount - 1; i++) inv.SetSlot(i, ItemType.StorageBox, 100);

            var stand = new Vector3Int(16, WorldSettings.YOfDepth(5), 16);
            var wall = stand + Facing.North.Delta();
            var secondary = wall + Vector3Int.up;

            bootstrap.World.SetBlock(wall.x, wall.y, wall.z, BlockType.CopperOre);
            bootstrap.World.SetBlock(secondary.x, secondary.y, secondary.z, BlockType.IronOre);
            AimRig.Clear(bootstrap.World, stand + Facing.South.Delta(), stand);
            AimRig.Stand(bootstrap, stand, Facing.North);
            AimRig.LookAt(bootstrap, new Vector3(wall.x + 0.5f, wall.y + 0.5f, wall.z + 0.5f) - (Vector3)Facing.North.Delta() * 0.5f);
            miner.Tick(false, 0f);

            Debug.Log($"[검증] 빈 칸 1개뿐 — 파괴가능={miner.TargetBreakable}, 사유={miner.Blocker}, " +
                      $"두번째칸={miner.HasSecondaryTarget}");

            Assert.IsFalse(miner.TargetBreakable, "구리+철 둘 다 새 종류인데 빈 칸이 하나뿐이면 막혀야 한다");
            Assert.AreEqual(MiningBlocker.InventoryFull, miner.Blocker);
            Assert.IsFalse(miner.HasSecondaryTarget, "안 파이는데 두 번째 칸 하이라이트가 남으면 안 된다");

            Hold(2f);

            Assert.AreEqual(BlockType.CopperOre, bootstrap.World.GetBlock(wall), "막혔는데 조준 블록이 파였다");
            Assert.AreEqual(BlockType.IronOre, bootstrap.World.GetBlock(secondary), "막혔는데 두 번째 칸이 파였다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 더_단단한_쪽이_전체_파괴_시간을_정한다()
        {
            // y 는 위로(+) 갈수록 깊이가 얕아진다 — "발 높이 = 옛 바닥 암반 깊이(38)" 로 서서 머리 높이(한 칸
            // 위 = 깊이 37, 얕은 쪽)를 조준하면, 규칙상 두 번째 칸은 "아래"(target-1 = 다시 깊이 38) 다.
            // 그 자리에 옛 바닥 암반(BedrockC, 드릴로 10/8=1.25초)을 심고 조준 블록은 약한 돌(빠름)로 둔다.
            var stand = new Vector3Int(18, WorldSettings.YOfDepth(WorldSettings.BedrockCDepth), 18);
            var wall = stand + Facing.North.Delta() + Vector3Int.up;   // 머리 높이, 깊이 37
            var secondary = wall + Vector3Int.down;                     // = stand 의 y — 깊이 38 (옛 바닥 암반)

            bootstrap.World.SetBlock(wall.x, wall.y, wall.z, BlockType.WeakStone);
            bootstrap.World.SetBlock(secondary.x, secondary.y, secondary.z, BlockType.BedrockC);
            AimRig.Clear(bootstrap.World, stand + Facing.South.Delta(), stand);
            AimRig.Stand(bootstrap, stand, Facing.North);
            AimRig.LookAt(bootstrap, new Vector3(wall.x + 0.5f, wall.y + 0.5f, wall.z + 0.5f) - (Vector3)Facing.North.Delta() * 0.5f);
            miner.Tick(false, 0f);

            Assert.IsTrue(miner.HasSecondaryTarget, "옛 바닥 암반은 드릴로 독립 파괴 가능해야 한다");

            float weakStoneTime = BlockDatabase.BreakTime(BlockType.WeakStone, PickaxeTier.Drill);
            float bedrockCTime = BlockDatabase.BreakTime(BlockType.BedrockC, PickaxeTier.Drill);
            Debug.Log($"[검증] 약한 돌 {weakStoneTime:0.00}초 vs 옛 바닥 암반 {bedrockCTime:0.00}초(드릴) — 더 긴 쪽이 전체 시간");
            Assert.Greater(bedrockCTime, weakStoneTime, "무대 전제가 깨졌다 — 옛 바닥 암반이 더 오래 걸려야 시험이 된다");

            // 약한 돌 혼자였다면 이미 끝났을 시간만큼만 쥔다 — 아직 파이면 안 된다(두 번째 칸이 시간을 늘렸다는 증거).
            Hold(weakStoneTime + 0.1f);
            Assert.AreEqual(BlockType.WeakStone, bootstrap.World.GetBlock(wall),
                "두 번째 칸(옛 바닥 암반)을 무시하고 약한 돌 시간만으로 파였다 — max() 규칙이 깨졌다");

            // 옛 바닥 암반 시간까지 마저 쥐면 그제서야 둘 다 파여야 한다.
            Hold(bedrockCTime - weakStoneTime + 0.2f);
            Assert.AreEqual(BlockType.Air, bootstrap.World.GetBlock(wall));
            Assert.AreEqual(BlockType.Air, bootstrap.World.GetBlock(secondary));
            yield return null;
        }

        // ── 하이라이트 ───────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 두_번째_칸이_있을_때만_하이라이트가_보인다()
        {
            var highlight = bootstrap.Highlight;
            highlight.miner = miner;

            var stand = new Vector3Int(20, WorldSettings.YOfDepth(5), 20);
            StandAndAimAtWallOffset(bootstrap, stand, Facing.North, 0, BlockType.WeakStone);
            miner.Tick(false, 0f);
            yield return null;   // LateUpdate 가 하이라이트를 갱신한다

            Debug.Log($"[검증] 두 번째 칸 하이라이트 — 보임={highlight.SecondaryVisible}, " +
                      $"위치={highlight.CurrentSecondaryBlock}, 기대={miner.SecondaryBlock}");

            Assert.IsTrue(highlight.SecondaryVisible);
            Assert.AreEqual(miner.SecondaryBlock, highlight.CurrentSecondaryBlock);

            // 곡괭이로 바꾸면(두 칸 굴착 자체가 없다) 두 번째 칸 하이라이트도 사라져야 한다.
            miner.pickaxe = PickaxeTier.Steel;
            miner.Tick(false, 0f);
            yield return null;

            Debug.Log($"[검증] 강철 곡괭이로 교체 후 두 번째 칸 하이라이트 보임={highlight.SecondaryVisible}");
            Assert.IsFalse(highlight.SecondaryVisible, "곡괭이는 두 칸 굴착이 없는데 하이라이트가 남아 있다");
        }

        // ── 다이아몬드·에메랄드 통합 ─────────────────────────────────────────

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
#endif
