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
    /// SPEC 2·6·7장 지상 구역 검증.
    /// 이동은 전부 실제 CharacterController.Move 를 매 프레임 호출한다.
    /// </summary>
    public class SurfaceZoneTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        CharacterController cc;
        Transform player;
        Transform camT;

        const float Speed = 4.5f;
        const float Gravity = -22f;
        const float Dt = 1f / 60f;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = Dt;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            player = bootstrap.PlayerController.transform;
            cc = bootstrap.PlayerController.GetComponent<CharacterController>();
            camT = bootstrap.PlayerCamera.transform;

            bootstrap.PlayerController.enabled = false;   // 배치모드엔 키보드가 없다
            bootstrap.Miner.enabled = false;
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        void Teleport(Vector3 position)
        {
            cc.enabled = false;
            player.position = position;
            cc.enabled = true;
            Physics.SyncTransforms();
        }

        /// <summary>진짜 FirstPersonController.Tick 으로 direction(수평) 방향으로 걷는다 — 그쪽을 바라보고 앞으로 간다.</summary>
        IEnumerator Walk(Vector3 direction, int frames)
        {
            float yaw = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;   // yaw 0 = +z, 90 = +x
            player.rotation = Quaternion.Euler(0f, yaw, 0f);
            for (int i = 0; i < frames; i++)
            {
                bootstrap.PlayerController.Tick(Vector2.up, false, false, false, Dt);
                yield return null;
            }
        }

        // --- 1. 지상 배치 ---

        [UnityTest]
        public IEnumerator 지상_네_구역이_한_줄로_이어져_있다()
        {
            var surface = bootstrap.Surface;
            yield return null;

            float shopToValley = SurfaceWorld.ValleyX - SurfaceWorld.ShopX;
            float valleyToMine = SurfaceWorld.EntranceX - SurfaceWorld.ValleyX;

            Debug.Log($"[검증] 지상 구역 배치 (모두 z={SurfaceWorld.LaneZ})\n" +
                      $"        상점 x={SurfaceWorld.ShopX} → 계곡 x={SurfaceWorld.ValleyX}: {shopToValley:0}m " +
                      $"(걷기 {shopToValley / Speed:0}초)\n" +
                      $"        계곡 → 광산 입구 x={SurfaceWorld.EntranceX}: {valleyToMine:0}m " +
                      $"(걷기 {valleyToMine / Speed:0}초)\n" +
                      $"        상점 → 광산 입구 전체: {SurfaceWorld.EntranceX - SurfaceWorld.ShopX:0}m " +
                      $"(편도 약 {(SurfaceWorld.EntranceX - SurfaceWorld.ShopX) / Speed:0}초)\n" +
                      $"        플레이어 시작 {surface.PlayerSpawn}, 상점 문 {surface.ShopDoor}, 웅덩이 {surface.PondCenter}");

            Assert.Less(SurfaceWorld.ShopX, SurfaceWorld.ValleyX, "상점이 계곡보다 광산에서 멀어야 한다");
            Assert.Less(SurfaceWorld.ValleyX, SurfaceWorld.EntranceX, "계곡이 광산 입구보다 멀어야 한다");
            Assert.Greater(surface.PlayerSpawn.y, -0.5f, "플레이어가 지상에서 시작해야 한다");
        }

        [UnityTest]
        public IEnumerator 플레이어가_지상에_착지한다()
        {
            for (int i = 0; i < 90; i++) yield return null;

            Debug.Log($"[검증] 시작 후 착지 위치 {player.position}");
            Assert.Greater(player.position.y, -0.3f, "지상 평지 위에 서 있어야 한다");
            Assert.Less(player.position.y, 0.3f);
            Assert.Less(player.position.x, 0f, "상점 쪽(지상 평지) 에서 시작해야 한다");
        }

        // --- 2. 지상 굴착 차단 ---

        [UnityTest]
        public IEnumerator 지상에서는_굴착이_되지_않는다()
        {
            var miner = bootstrap.Miner;
            miner.pickaxe = PickaxeTier.Steel;   // 곡괭이가 있어도 지상은 안 파여야 한다

            // 계곡 한복판에서 발밑을 겨눈다
            Teleport(new Vector3(SurfaceWorld.ValleyX, 0.2f, SurfaceWorld.LaneZ));
            camT.position = player.position + Vector3.up * 1.5f;
            camT.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
            yield return null;

            for (int i = 0; i < 60; i++) { miner.Tick(true, Dt); yield return null; }

            Debug.Log($"[검증] 지상(계곡 x={SurfaceWorld.ValleyX}) 에서 발밑 조준: " +
                      $"조준대상={miner.HasTarget}, 진행률={miner.Progress01}");

            Assert.IsFalse(miner.HasTarget, "지상에는 복셀이 없으므로 조준 대상이 잡히면 안 된다");
            Assert.AreEqual(0f, miner.Progress01);
        }

        [UnityTest]
        public IEnumerator 광산_안에서는_굴착이_된다()
        {
            var miner = bootstrap.Miner;
            miner.pickaxe = PickaxeTier.Steel;

            var target = new Vector3Int(40, WorldSettings.YOfDepth(3), 40);
            for (int i = 1; i <= 3; i++)
                bootstrap.World.SetBlock(target.x, target.y + i, target.z, BlockType.Air);
            bootstrap.World.FlushDirtyChunks();

            camT.position = new Vector3(target.x + 0.5f, target.y + 2.5f, target.z + 0.5f);
            camT.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
            yield return null;

            bool broken = false;
            for (int i = 0; i < 300 && !broken; i++)
            {
                miner.Tick(true, Dt);
                yield return null;
                broken = !BlockDatabase.IsSolid(bootstrap.World.GetBlock(target));
            }

            Debug.Log($"[검증] 광산 안(깊이 3) 굴착: 파괴={broken}");
            Assert.IsTrue(broken, "광산 내부는 파여야 한다");
        }

        [UnityTest]
        public IEnumerator 곡괭이가_없으면_광산에서도_못_판다()
        {
            var miner = bootstrap.Miner;
            Assert.IsFalse(miner.HasPickaxe, "시작 시 맨손이어야 한다");

            var target = new Vector3Int(44, WorldSettings.YOfDepth(3), 44);
            for (int i = 1; i <= 3; i++)
                bootstrap.World.SetBlock(target.x, target.y + i, target.z, BlockType.Air);
            bootstrap.World.FlushDirtyChunks();

            camT.position = new Vector3(target.x + 0.5f, target.y + 2.5f, target.z + 0.5f);
            camT.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
            yield return null;

            for (int i = 0; i < 120; i++) { miner.Tick(true, Dt); yield return null; }

            Debug.Log($"[검증] 맨손으로 굴착 시도: 조준={miner.TargetType}, 가능={miner.TargetBreakable}, " +
                      $"차단사유={miner.Blocker}, 하이라이트색={bootstrap.Highlight.CurrentColor}");

            Assert.IsTrue(miner.HasTarget);
            Assert.IsFalse(miner.TargetBreakable);
            Assert.AreEqual(MiningBlocker.NoPickaxe, miner.Blocker);
            Assert.IsTrue(BlockDatabase.IsSolid(bootstrap.World.GetBlock(target)), "맨손인데 블록이 파였다");

            // 못 캐는 상태이므로 하이라이트도 "캘 수 있음(흰색)" 이면 안 된다.
            var color = bootstrap.Highlight.CurrentColor;
            var blocked = bootstrap.Highlight.blockedColor;
            Assert.AreEqual(blocked.r, color.r, 0.01f, "맨손 하이라이트가 차단 색이 아니다");
            Assert.AreEqual(blocked.g, color.g, 0.01f);
            Assert.AreEqual(blocked.b, color.b, 0.01f);
        }

        // --- 3. 지상 <-> 광산 이동 ---

        [UnityTest]
        public IEnumerator 지상에서_광산_입구를_걸어_내려갔다_올라올_수_있다()
        {
            // 입구 트렌치 바로 앞(지상)에서 출발
            Teleport(new Vector3(SurfaceWorld.TrenchStartX - 4f, 0.5f, SurfaceWorld.LaneZ));
            for (int i = 0; i < 30; i++) yield return null;
            float startY = player.position.y;

            // +X 로 걸어 내려간다
            yield return Walk(Vector3.right, 240);
            Vector3 bottom = player.position;

            // 다시 -X 로 걸어 올라온다
            yield return Walk(Vector3.left, 300);
            Vector3 back = player.position;

            Debug.Log($"[검증] 광산 입구 왕복 (경사로 기울기 약 29도, slopeLimit 50도)\n" +
                      $"        출발 y={startY:0.00} → 내려간 곳 ({bottom.x:0.0}, {bottom.y:0.00}) " +
                      $"깊이 {WorldSettings.DepthOf(Mathf.FloorToInt(bottom.y)):0}\n" +
                      $"        돌아온 곳 ({back.x:0.0}, {back.y:0.00})");

            Assert.Less(bottom.y, -2f, "광산 안으로 내려가지 못했다 (경사로를 못 탄다)");
            Assert.Greater(back.y, -0.5f, "지상으로 걸어 올라오지 못했다");
            Assert.Less(back.x, SurfaceWorld.TrenchStartX, "입구 밖으로 나오지 못했다");
        }

        [UnityTest]
        public IEnumerator 상점에서_계곡까지_걸어갈_수_있다()
        {
            Teleport(new Vector3(SurfaceWorld.ShopX + 8f, 0.5f, SurfaceWorld.LaneZ));
            for (int i = 0; i < 30; i++) yield return null;
            float startX = player.position.x;

            int frames = Mathf.CeilToInt((SurfaceWorld.ValleyX - startX) / (Speed * Dt)) + 30;
            yield return Walk(Vector3.right, frames);

            float distanceToPond = Vector3.Distance(
                new Vector3(player.position.x, 0f, player.position.z), bootstrap.Surface.PondCenter);

            Debug.Log($"[검증] 상점 → 계곡 도보: x {startX:0.0} → {player.position.x:0.0} " +
                      $"({frames}프레임 = {frames * Dt:0.0}초), 웅덩이까지 {distanceToPond:0.0}m");

            Assert.Less(distanceToPond, SurfaceWorld.PondRadius + 2f, "계곡 웅덩이까지 걸어가지 못했다");
        }

        // --- 4. 계곡 사금 ---

        [UnityTest]
        public IEnumerator 웅덩이에서_E_홀드_5초에_사금이_1에서_3개_나온다()
        {
            var panning = bootstrap.Panning;
            float hold = panning.holdSeconds;
            Assert.AreEqual(5f, hold, "SPEC 6장 홀드 시간은 5초다");

            Teleport(new Vector3(SurfaceWorld.ValleyX, 0.2f, SurfaceWorld.LaneZ));
            yield return null;

            panning.Tick(false, 0f);
            Assert.IsTrue(panning.InRange, "웅덩이 안이라고 판정되지 않았다");

            // 홀드 시간의 60% 만 눌러본다. 아직 안 나와야 한다.
            int partialFrames = Mathf.RoundToInt(hold * 0.6f / Dt);
            for (int i = 0; i < partialFrames; i++) { panning.Tick(true, Dt); yield return null; }
            Assert.AreEqual(0, bootstrap.Inventory.TotalCount(ItemType.GoldDust), $"{hold}초 전에 나왔다");
            float partialProgress = panning.Progress01;

            // 나머지를 채운다
            int restFrames = Mathf.CeilToInt(hold / Dt) - partialFrames + 1;
            for (int i = 0; i < restFrames; i++) { panning.Tick(true, Dt); yield return null; }
            int gained = bootstrap.Inventory.TotalCount(ItemType.GoldDust);

            Debug.Log($"[검증] 사금 채취 (홀드 {panning.holdSeconds}초)\n" +
                      $"        {hold * 0.6f:0.0}초 시점 진행률 {partialProgress * 100f:0}% (기대 60%), " +
                      $"{hold}초 후 획득 {gained}개\n" +
                      $"        인벤: {bootstrap.Inventory}");

            Assert.AreEqual(0.6f, partialProgress, 0.03f, "진행률이 경과 시간 비율과 맞지 않는다");
            Assert.GreaterOrEqual(gained, 1, "사금이 1개 미만 나왔다");
            Assert.LessOrEqual(gained, 3, "사금이 3개를 넘게 나왔다");
        }

        [UnityTest]
        public IEnumerator 웅덩이를_벗어나면_진행률이_초기화된다()
        {
            var panning = bootstrap.Panning;
            Teleport(new Vector3(SurfaceWorld.ValleyX, 0.2f, SurfaceWorld.LaneZ));
            yield return null;

            int halfway = Mathf.RoundToInt(panning.holdSeconds * 0.5f / Dt);
            for (int i = 0; i < halfway; i++) { panning.Tick(true, Dt); yield return null; }
            Assert.Greater(panning.Progress01, 0.4f);

            Teleport(new Vector3(SurfaceWorld.ValleyX + 20f, 0.2f, SurfaceWorld.LaneZ));
            panning.Tick(true, Dt);
            yield return null;

            Debug.Log($"[검증] 웅덩이 이탈: 범위안={panning.InRange}, 진행률={panning.Progress01}");
            Assert.IsFalse(panning.InRange);
            Assert.AreEqual(0f, panning.Progress01);
        }

        [UnityTest]
        public IEnumerator 사금은_무한_반복할_수_있다()
        {
            var panning = bootstrap.Panning;
            Teleport(new Vector3(SurfaceWorld.ValleyX, 0.2f, SurfaceWorld.LaneZ));
            yield return null;

            // 홀드 시간 x 5회
            int framesPerRound = Mathf.CeilToInt(panning.holdSeconds / Dt) + 1;
            for (int round = 0; round < 5; round++)
                for (int i = 0; i < framesPerRound; i++) { panning.Tick(true, Dt); yield return null; }

            int total = bootstrap.Inventory.TotalCount(ItemType.GoldDust);
            Debug.Log($"[검증] 사금 5회 반복 채취: 총 {total}개 (회당 1~3개 → 5~15개 범위)");

            Assert.GreaterOrEqual(total, 5);
            Assert.LessOrEqual(total, 15);
        }

        [UnityTest]
        public IEnumerator 인벤이_가득_차면_사금을_못_캔다()
        {
            var panning = bootstrap.Panning;
            Teleport(new Vector3(SurfaceWorld.ValleyX, 0.2f, SurfaceWorld.LaneZ));
            bootstrap.Inventory.Add(ItemType.CopperOre, bootstrap.Inventory.Capacity);
            yield return null;

            for (int i = 0; i < 300; i++) { panning.Tick(true, Dt); yield return null; }

            Debug.Log($"[검증] 인벤 가득 참 + 사금 채취 시도: 차단={panning.Blocked}, " +
                      $"진행률={panning.Progress01}, 사금 {bootstrap.Inventory.TotalCount(ItemType.GoldDust)}개");

            Assert.IsTrue(panning.Blocked);
            Assert.AreEqual(0f, panning.Progress01);
            Assert.AreEqual(0, bootstrap.Inventory.TotalCount(ItemType.GoldDust));
        }
    }
}
