using System.Collections;
using NUnit.Framework;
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
    /// 조준한 곳을 못 깎을 때 화면에 이유가 뜨는지.
    ///
    /// 문구 자체는 EditMode 의 BedrockTuningTests 가 본다. 여기서는
    /// **실제로 조준했을 때 그 문구가 HUD 까지 도달하는가** 를 본다 (B-1: 균질한 벽을 겨누는 무대 위에서).
    /// </summary>
    public class BlockerNoticeTests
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

            // 미너와 인터랙터는 켜 둔다 — 안내(UpdateBlockerNotice)가 미너 상태를 읽고, 미너가 꺼져 있으면 안내를 지운다.
            bootstrap.PlayerController.enabled = false;
            bootstrap.Panning.enabled = false;
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        /// <summary>호스트(약한 돌) 방의 벽 재질을 wall 로 칠한 무대.</summary>
        MiningRig.Stage WallOf(BlockType wall)
        {
            var stage = new MiningRig.Stage(bootstrap, BlockType.WeakStone, -7f);
            MiningRig.FillMaterial(bootstrap.World, stage.TunnelMin(), stage.TunnelMax, wall);
            return stage;
        }

        /// <summary>벽을 정면으로 조준한 상태를 만든다 — 카메라를 놓고 미너를 한 번 굴린 뒤 안내를 갱신한다.</summary>
        IEnumerator Aim(MiningRig.Stage stage)
        {
            // 몸도 광산으로 옮긴다 — 상점 앞에 서 있으면 "[E] 상점" 힌트가 굴착 사유보다 먼저 뜬다.
            MiningRig.PlacePlayer(bootstrap, stage.EyeAt(3f));
            stage.Aim(stage.EyeAt(3f));
            yield return null;

            bootstrap.Miner.Tick(false, 0f);
            bootstrap.Interactor.UpdateBlockerNotice();
            yield return null;
        }

        [UnityTest]
        public IEnumerator 암반층을_조준하면_필요한_곡괭이를_알려준다()
        {
            var hud = bootstrap.Hud;
            var stage = WallOf(BlockType.BedrockA);

            // 나무 곡괭이로 암반층 A 조준
            bootstrap.Pickaxes.Restore(new[] { PickaxeTier.Wood }, PickaxeTier.Wood);
            yield return Aim(stage);

            string woodOnA = hud.BlockerText;
            var blockerOnA = bootstrap.Miner.Blocker;

            // 철 곡괭이로 바꾸면 뚫린다 → 안내가 사라져야 한다
            bootstrap.Pickaxes.Restore(new[] { PickaxeTier.Wood, PickaxeTier.Iron }, PickaxeTier.Iron);
            yield return Aim(stage);
            string ironOnA = hud.BlockerText;
            bool visibleWithIron = hud.BlockerVisible;

            Debug.Log($"[검증] 암반층 A 조준 시 안내\n" +
                      $"        조준 재질 {bootstrap.Miner.TargetType} @ {bootstrap.Miner.TargetPoint}\n" +
                      $"        나무 곡괭이: 사유={blockerOnA}, 표시=\"{woodOnA}\"\n" +
                      $"        철 곡괭이  : 표시 여부={visibleWithIron}, 깎을 수 있음={bootstrap.Miner.TargetBreakable}");

            Assert.AreEqual(BlockType.BedrockA, bootstrap.Miner.TargetType, "암반층 A 를 조준하지 못했다");
            Assert.AreEqual(MiningBlocker.TierTooLow, blockerOnA);
            Assert.AreEqual("철 곡괭이 필요", woodOnA);
            Assert.IsFalse(visibleWithIron, "철 곡괭이로 뚫리는데 안내가 남아 있다");
            Assert.AreEqual("", ironOnA);
        }

        [UnityTest]
        public IEnumerator 맵_최하단_바닥_암반을_드릴로_조준해도_더_깊이_팔_수_없다고_알려준다()
        {
            // 2e-1: "파괴 불가" 안내는 이제 맵 최하단(BedrockBottom)의 것이다 — 드릴(최상위 도구)로도
            // 못 뚫는다는 걸 보이려고 일부러 강철이 아니라 드릴을 장착한다. 자연 상태의 바닥(깊이 62)을 방 모양으로 드러내서 겨눈다.
            MiningRig.ClearBox(bootstrap.World, new Vector3(20f, -61.9f, 40f), new Vector3(36f, -58f, 54f));

            bootstrap.Pickaxes.Restore(
                new[] { PickaxeTier.Wood, PickaxeTier.Iron, PickaxeTier.Steel, PickaxeTier.Drill }, PickaxeTier.Drill);
            MiningRig.PlacePlayer(bootstrap, new Vector3(25.5f, -59f, 47f));
            MiningRig.LookFrom(bootstrap, new Vector3(25.5f, -59f, 47f), new Vector3(28f, -62f, 47f));
            bootstrap.Miner.Tick(false, 0f);
            yield return null;
            bootstrap.Miner.Tick(false, 0f);
            bootstrap.Interactor.UpdateBlockerNotice();
            yield return null;

            Debug.Log($"[검증] 맵 최하단 바닥 암반 조준 (드릴)\n" +
                      $"        조준 재질 {bootstrap.Miner.TargetType}, 사유={bootstrap.Miner.Blocker}\n" +
                      $"        표시=\"{bootstrap.Hud.BlockerText}\"");

            Assert.AreEqual(BlockType.BedrockBottom, bootstrap.Miner.TargetType);
            Assert.AreEqual(MiningBlocker.Unbreakable, bootstrap.Miner.Blocker);
            Assert.AreEqual("더 깊이 팔 수 없다", bootstrap.Hud.BlockerText);
        }

        [UnityTest]
        public IEnumerator 옛_바닥_암반을_강철_곡괭이로_조준하면_드릴_필요라고_알려준다()
        {
            // 2e-1: 옛 바닥 암반(BedrockC, 깊이 38~39)은 더 이상 "파괴 불가"가 아니라 "드릴 필요" 다 —
            // TierTooLow 로 갈리는 일반 암반 관문(A/B)과 같은 경로를 탄다.
            var stage = WallOf(BlockType.BedrockC);

            bootstrap.Pickaxes.Restore(
                new[] { PickaxeTier.Wood, PickaxeTier.Iron, PickaxeTier.Steel }, PickaxeTier.Steel);
            yield return Aim(stage);

            Debug.Log($"[검증] 옛 바닥 암반 조준 (강철 곡괭이)\n" +
                      $"        조준 재질 {bootstrap.Miner.TargetType}, 사유={bootstrap.Miner.Blocker}\n" +
                      $"        표시=\"{bootstrap.Hud.BlockerText}\"");

            Assert.AreEqual(BlockType.BedrockC, bootstrap.Miner.TargetType);
            Assert.AreEqual(MiningBlocker.TierTooLow, bootstrap.Miner.Blocker);
            Assert.AreEqual("드릴 필요", bootstrap.Hud.BlockerText);
        }

        [UnityTest]
        public IEnumerator 광맥을_조준하면_추출기를_놓을_수_있다고_알려준다()
        {
            // 광맥은 어떤 도구로도 못 깎는다 — 못 깎는다는 말 대신 할 수 있는 일(추출기 설치, SPEC 11장)을 알려준다. 종류를 가리지 않는다.
            // (B-1 에서는 추출기 설치가 막혀 있어 "광맥은 깎을 수 없다" 로 바꿔 뒀었다 — B-2 가 설치를 되살리며 되돌렸다.)
            var stage = WallOf(BlockType.CopperVein);
            bootstrap.Pickaxes.Restore(
                new[] { PickaxeTier.Wood, PickaxeTier.Iron, PickaxeTier.Steel, PickaxeTier.Drill }, PickaxeTier.Drill);
            yield return Aim(stage);
            string copper = bootstrap.Hud.BlockerText;
            var copperBlocker = bootstrap.Miner.Blocker;
            var copperType = bootstrap.Miner.TargetType;

            MiningRig.FillMaterial(bootstrap.World, stage.TunnelMin(), stage.TunnelMax, BlockType.DiamondVein);
            yield return Aim(stage);
            string diamond = bootstrap.Hud.BlockerText;

            Debug.Log($"[검증] 광맥 조준 (드릴)\n" +
                      $"        구리 광맥: 조준 재질 {copperType}, 사유={copperBlocker}, 표시=\"{copper}\"\n" +
                      $"        다이아몬드 광맥: 표시=\"{diamond}\"");

            Assert.AreEqual(BlockType.CopperVein, copperType);
            Assert.AreEqual(MiningBlocker.Unbreakable, copperBlocker);
            Assert.AreEqual("[Q] 추출기", copper);
            Assert.AreEqual("[Q] 추출기", diamond);
        }

        [UnityTest]
        public IEnumerator 맨손이면_곡괭이가_필요하다고_알려준다()
        {
            var stage = WallOf(BlockType.Dirt);

            bootstrap.Pickaxes.Restore(new PickaxeTier[0], null);   // 맨손 (SPEC 1장 시작 상태)
            yield return Aim(stage);

            Debug.Log($"[검증] 맨손으로 흙 조준\n" +
                      $"        조준 재질 {bootstrap.Miner.TargetType}, 사유={bootstrap.Miner.Blocker}\n" +
                      $"        표시=\"{bootstrap.Hud.BlockerText}\", 미너 곡괭이 보유={bootstrap.Miner.HasPickaxe}");

            Assert.AreEqual(MiningBlocker.NoPickaxe, bootstrap.Miner.Blocker);
            Assert.AreEqual("곡괭이 필요", bootstrap.Hud.BlockerText);
        }

        [UnityTest]
        public IEnumerator 인벤이_가득_차면_그렇다고_알려준다()
        {
            // 광석 벽을 조준한다. 돌은 드랍이 없어 인벤이 차도 깎을 수 있다.
            var stage = WallOf(BlockType.CopperOre);

            bootstrap.Pickaxes.Restore(new[] { PickaxeTier.Wood }, PickaxeTier.Wood);
            bootstrap.Inventory.Add(ItemType.IronOre, bootstrap.Inventory.Capacity);
            yield return Aim(stage);

            string full = bootstrap.Hud.BlockerText;
            var blockerFull = bootstrap.Miner.Blocker;

            // 자리를 비우면 안내가 사라진다.
            // 칸을 **통째로** 비워야 한다 — 철 50/100 칸은 철 자리지 구리 자리가 아니다.
            bootstrap.Inventory.Remove(ItemType.IronOre, Inventory.StackSize);
            yield return Aim(stage);

            Debug.Log($"[검증] 인벤 가득 참 상태로 구리 조준\n" +
                      $"        인벤 가득: 사유={blockerFull}, 표시=\"{full}\"\n" +
                      $"        철 한 칸(100개) 비운 뒤: 구리 자리 {bootstrap.Inventory.RoomFor(ItemType.CopperOre)}개, " +
                      $"표시 여부={bootstrap.Hud.BlockerVisible}, 깎을 수 있음={bootstrap.Miner.TargetBreakable}");

            Assert.AreEqual(MiningBlocker.InventoryFull, blockerFull);
            Assert.AreEqual("인벤토리가 가득 찼다", full);
            Assert.IsFalse(bootstrap.Hud.BlockerVisible, "자리를 비웠는데 안내가 남아 있다");
        }

        [UnityTest]
        public IEnumerator 조준을_풀면_안내가_사라진다()
        {
            var stage = WallOf(BlockType.BedrockA);

            bootstrap.Pickaxes.Restore(new[] { PickaxeTier.Wood }, PickaxeTier.Wood);
            yield return Aim(stage);
            bool visibleWhileAiming = bootstrap.Hud.BlockerVisible;

            // 조준 대상을 없앤다. 지하에서 위를 보면 천장이 잡히므로 소용이 없다 —
            // 실제로 지형이 없는 곳(지상)으로 나가서 하늘을 봐야 한다. 상점 문 앞(PlayerSpawn)은 이제 "[E] 상점 열기"
            // 상호작용 안내가 뜨는 자리라 이 검증(조준 잃으면 안내가 아예 없다)에 안 맞는다 — 상점·웅덩이 등 모든
            // 상호작용 사거리 밖으로 더 나간다.
            var player = bootstrap.PlayerController.transform;
            var cc = player.GetComponent<CharacterController>();
            bool was = cc.enabled;
            if (was) cc.enabled = false;
            player.position = new Vector3(SurfaceWorld.ShopX - 15f, 0.2f, SurfaceWorld.LaneZ);
            if (was) cc.enabled = true;
            MiningRig.LookDir(bootstrap, player.position + new Vector3(0f, bootstrap.PlayerController.EyeHeight, 0f), new Vector3(0f, 1f, 0.2f));
            yield return null;
            bootstrap.Miner.Tick(false, 0f);
            bootstrap.Interactor.UpdateBlockerNotice();
            yield return null;

            Debug.Log($"[검증] 조준 해제\n" +
                      $"        암반층 조준 중 표시={visibleWhileAiming}\n" +
                      $"        하늘을 본 뒤: 조준 있음={bootstrap.Miner.HasTarget}, " +
                      $"표시 여부={bootstrap.Hud.BlockerVisible}");

            Assert.IsTrue(visibleWhileAiming, "암반층을 조준했는데 안내가 안 떴다");
            Assert.IsFalse(bootstrap.Miner.HasTarget, "하늘을 봤는데 조준이 남아 있다");
            Assert.IsFalse(bootstrap.Hud.BlockerVisible, "조준을 풀었는데 안내가 남아 있다");
        }

        [UnityTest]
        public IEnumerator 상점이_열리면_안내가_사라진다()
        {
            var stage = WallOf(BlockType.BedrockA);

            bootstrap.Pickaxes.Restore(new[] { PickaxeTier.Wood }, PickaxeTier.Wood);
            yield return Aim(stage);
            Assert.IsTrue(bootstrap.Hud.BlockerVisible);

            // 상점을 열면 미너가 꺼진다 → 조준이 갱신되지 않으므로 안내를 지워야 한다
            bootstrap.Interactor.SetShopOpen(true);
            bootstrap.Interactor.UpdateBlockerNotice();
            yield return null;

            Debug.Log($"[검증] 상점 열림 중 안내 — 미너 활성={bootstrap.Miner.enabled}, " +
                      $"표시 여부={bootstrap.Hud.BlockerVisible}\n" +
                      $"        (상점 화면 위에 \"철 곡괭이 필요\" 가 떠 있으면 안 된다)");

            Assert.IsFalse(bootstrap.Hud.BlockerVisible, "상점이 열렸는데 안내가 남아 있다");
        }
    }
}
