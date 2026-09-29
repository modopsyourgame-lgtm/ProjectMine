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
    /// 조준한 블록이 파괴 불가일 때 화면에 이유가 뜨는지.
    ///
    /// 문구 자체는 EditMode 의 BedrockTuningTests 가 본다. 여기서는
    /// **실제로 조준했을 때 그 문구가 HUD 까지 도달하는가** 를 본다.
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

        /// <summary>
        /// 그 블록을 정면으로 조준한 상태를 만든다.
        /// 플레이어를 블록 옆에 세우고 블록 중심을 바라보게 한 뒤 미너를 한 번 굴린다.
        /// </summary>
        IEnumerator Aim(Vector3Int block)
        {
            var player = bootstrap.PlayerController.transform;
            var cc = player.GetComponent<CharacterController>();

            Vector3 center = block + new Vector3(0.5f, 0.5f, 0.5f);
            Vector3 stand = center + new Vector3(0f, 0f, -2.2f);

            bool was = cc.enabled;
            if (was) cc.enabled = false;
            player.position = stand - new Vector3(0f, bootstrap.PlayerController.EyeHeight, 0f);
            if (was) cc.enabled = true;

            // 부모(플레이어) 회전을 먼저 맞춘다. 나중에 바꾸면 카메라 월드 회전이 따라 돌아간다.
            player.rotation = Quaternion.Euler(0f, 0f, 0f);
            bootstrap.PlayerCamera.transform.rotation = Quaternion.LookRotation(center - stand, Vector3.up);
            yield return null;

            bootstrap.Miner.Tick(false, 0f);
            bootstrap.Interactor.UpdateBlockerNotice();
            yield return null;
        }

        [UnityTest]
        public IEnumerator 암반층을_조준하면_필요한_곡괭이를_알려준다()
        {
            var world = bootstrap.World;
            var hud = bootstrap.Hud;

            // 암반층 A 앞을 비워 조준할 수 있게 한다
            int ay = WorldSettings.YOfDepth(WorldSettings.BedrockADepth);
            var bedrockA = new Vector3Int(30, ay, 30);
            for (int dz = 1; dz <= 3; dz++)
                world.SetBlock(bedrockA.x, ay, bedrockA.z - dz, BlockType.Air);
            world.FlushDirtyChunks();

            // 나무 곡괭이로 암반층 A 조준
            bootstrap.Pickaxes.Restore(new[] { PickaxeTier.Wood }, PickaxeTier.Wood);
            yield return Aim(bedrockA);

            string woodOnA = hud.BlockerText;
            var blockerOnA = bootstrap.Miner.Blocker;

            // 철 곡괭이로 바꾸면 뚫린다 → 안내가 사라져야 한다
            bootstrap.Pickaxes.Restore(new[] { PickaxeTier.Wood, PickaxeTier.Iron }, PickaxeTier.Iron);
            yield return Aim(bedrockA);
            string ironOnA = hud.BlockerText;
            bool visibleWithIron = hud.BlockerVisible;

            Debug.Log($"[검증] 암반층 A 조준 시 안내\n" +
                      $"        조준 블록 {bootstrap.Miner.TargetType} @ {bedrockA}\n" +
                      $"        나무 곡괭이: 사유={blockerOnA}, 표시=\"{woodOnA}\"\n" +
                      $"        철 곡괭이  : 표시 여부={visibleWithIron}, 파괴 가능={bootstrap.Miner.TargetBreakable}");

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
            // 못 뚫는다는 걸 보이려고 일부러 강철이 아니라 드릴을 장착한다.
            var world = bootstrap.World;

            int fy = WorldSettings.YOfDepth(WorldSettings.Depth - 2);   // 맵 최하단 바닥 암반 첫 층
            var floor = new Vector3Int(30, fy, 30);
            for (int dz = 1; dz <= 3; dz++)
                world.SetBlock(floor.x, fy, floor.z - dz, BlockType.Air);
            world.FlushDirtyChunks();

            bootstrap.Pickaxes.Restore(
                new[] { PickaxeTier.Wood, PickaxeTier.Iron, PickaxeTier.Steel, PickaxeTier.Drill }, PickaxeTier.Drill);
            yield return Aim(floor);

            Debug.Log($"[검증] 맵 최하단 바닥 암반 조준 (드릴)\n" +
                      $"        조준 블록 {bootstrap.Miner.TargetType}, 사유={bootstrap.Miner.Blocker}\n" +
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
            var world = bootstrap.World;

            int fy = WorldSettings.YOfDepth(WorldSettings.BedrockCDepth);
            var gate = new Vector3Int(30, fy, 30);
            for (int dz = 1; dz <= 3; dz++)
                world.SetBlock(gate.x, fy, gate.z - dz, BlockType.Air);
            world.FlushDirtyChunks();

            bootstrap.Pickaxes.Restore(
                new[] { PickaxeTier.Wood, PickaxeTier.Iron, PickaxeTier.Steel }, PickaxeTier.Steel);
            yield return Aim(gate);

            Debug.Log($"[검증] 옛 바닥 암반 조준 (강철 곡괭이)\n" +
                      $"        조준 블록 {bootstrap.Miner.TargetType}, 사유={bootstrap.Miner.Blocker}\n" +
                      $"        표시=\"{bootstrap.Hud.BlockerText}\"");

            Assert.AreEqual(BlockType.BedrockC, bootstrap.Miner.TargetType);
            Assert.AreEqual(MiningBlocker.TierTooLow, bootstrap.Miner.Blocker);
            Assert.AreEqual("드릴 필요", bootstrap.Hud.BlockerText);
        }

        [UnityTest]
        public IEnumerator 맨손이면_곡괭이가_필요하다고_알려준다()
        {
            var world = bootstrap.World;
            var dirt = new Vector3Int(30, WorldSettings.YOfDepth(2), 30);
            for (int dz = 1; dz <= 3; dz++)
                world.SetBlock(dirt.x, dirt.y, dirt.z - dz, BlockType.Air);
            world.FlushDirtyChunks();

            bootstrap.Pickaxes.Restore(new PickaxeTier[0], null);   // 맨손 (SPEC 1장 시작 상태)
            yield return Aim(dirt);

            Debug.Log($"[검증] 맨손으로 흙 조준\n" +
                      $"        조준 블록 {bootstrap.Miner.TargetType}, 사유={bootstrap.Miner.Blocker}\n" +
                      $"        표시=\"{bootstrap.Hud.BlockerText}\", 미너 곡괭이 보유={bootstrap.Miner.HasPickaxe}");

            Assert.AreEqual(MiningBlocker.NoPickaxe, bootstrap.Miner.Blocker);
            Assert.AreEqual("곡괭이 필요", bootstrap.Hud.BlockerText);
        }

        [UnityTest]
        public IEnumerator 인벤이_가득_차면_그렇다고_알려준다()
        {
            var world = bootstrap.World;

            // 광석을 심어 두고 조준한다. 돌은 드랍이 없어 인벤이 차도 캘 수 있다.
            var ore = new Vector3Int(30, WorldSettings.YOfDepth(6), 30);
            world.SetBlock(ore.x, ore.y, ore.z, BlockType.CopperOre);
            for (int dz = 1; dz <= 3; dz++)
                world.SetBlock(ore.x, ore.y, ore.z - dz, BlockType.Air);
            world.FlushDirtyChunks();

            bootstrap.Pickaxes.Restore(new[] { PickaxeTier.Wood }, PickaxeTier.Wood);
            bootstrap.Inventory.Add(ItemType.IronOre, bootstrap.Inventory.Capacity);
            yield return Aim(ore);

            string full = bootstrap.Hud.BlockerText;
            var blockerFull = bootstrap.Miner.Blocker;

            // 자리를 비우면 안내가 사라진다.
            // 칸을 **통째로** 비워야 한다 — 철 50/100 칸은 철 자리지 구리 자리가 아니다.
            bootstrap.Inventory.Remove(ItemType.IronOre, Inventory.StackSize);
            yield return Aim(ore);

            Debug.Log($"[검증] 인벤 가득 참 상태로 구리 조준\n" +
                      $"        인벤 가득: 사유={blockerFull}, 표시=\"{full}\"\n" +
                      $"        철 한 칸(100개) 비운 뒤: 구리 자리 {bootstrap.Inventory.RoomFor(ItemType.CopperOre)}개, " +
                      $"표시 여부={bootstrap.Hud.BlockerVisible}, 파괴 가능={bootstrap.Miner.TargetBreakable}");

            Assert.AreEqual(MiningBlocker.InventoryFull, blockerFull);
            Assert.AreEqual("인벤토리가 가득 찼다", full);
            Assert.IsFalse(bootstrap.Hud.BlockerVisible, "자리를 비웠는데 안내가 남아 있다");
        }

        [UnityTest]
        public IEnumerator 조준을_풀면_안내가_사라진다()
        {
            var world = bootstrap.World;
            int ay = WorldSettings.YOfDepth(WorldSettings.BedrockADepth);
            var bedrockA = new Vector3Int(30, ay, 30);
            for (int dz = 1; dz <= 3; dz++)
                world.SetBlock(bedrockA.x, ay, bedrockA.z - dz, BlockType.Air);
            world.FlushDirtyChunks();

            bootstrap.Pickaxes.Restore(new[] { PickaxeTier.Wood }, PickaxeTier.Wood);
            yield return Aim(bedrockA);
            bool visibleWhileAiming = bootstrap.Hud.BlockerVisible;

            // 조준 대상을 없앤다. 지하에서 위를 보면 천장 블록이 잡히므로 소용이 없다 —
            // 실제로 블록이 없는 곳(지상)으로 나가서 하늘을 봐야 한다. 상점 문 앞(PlayerSpawn)은 이제 "[E] 상점 열기"
            // 상호작용 안내가 뜨는 자리라 이 검증(조준 잃으면 안내가 아예 없다)에 안 맞는다 — 상점·웅덩이 등 모든
            // 상호작용 사거리 밖으로 더 나간다.
            var player = bootstrap.PlayerController.transform;
            var cc = player.GetComponent<CharacterController>();
            bool was = cc.enabled;
            if (was) cc.enabled = false;
            player.position = new Vector3(SurfaceWorld.ShopX - 15f, 0.2f, SurfaceWorld.LaneZ);
            if (was) cc.enabled = true;
            bootstrap.PlayerCamera.transform.rotation = Quaternion.Euler(-80f, 0f, 0f);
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
            var world = bootstrap.World;
            int ay = WorldSettings.YOfDepth(WorldSettings.BedrockADepth);
            var bedrockA = new Vector3Int(30, ay, 30);
            for (int dz = 1; dz <= 3; dz++)
                world.SetBlock(bedrockA.x, ay, bedrockA.z - dz, BlockType.Air);
            world.FlushDirtyChunks();

            bootstrap.Pickaxes.Restore(new[] { PickaxeTier.Wood }, PickaxeTier.Wood);
            yield return Aim(bedrockA);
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
