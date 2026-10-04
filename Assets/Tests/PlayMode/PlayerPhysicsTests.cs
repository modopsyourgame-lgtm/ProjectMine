using System.Collections;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Voxel;
using UnityEngine;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 청크 메쉬콜라이더 위에 플레이어가 제대로 서는지 확인한다.
    /// 콜라이더 재생성 로직에 구멍이 있으면 여기서 바닥을 뚫고 떨어진다.
    /// </summary>
    public class PlayerPhysicsTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            // 배치모드는 프레임이 0.2ms 단위로 흘러서 실제 낙하 시간을 못 만든다.
            // 프레임당 게임 시간을 1/60초로 고정해서 결정론적으로 떨어뜨린다.
            Time.captureDeltaTime = 1f / 60f;

            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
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
        public IEnumerator 플레이어가_깊이0_지표면_위에_선다()
        {
            var player = bootstrap.PlayerController.transform;
            float startY = player.position.y;

            for (int i = 0; i < 90; i++) yield return null;

            float y = player.position.y;
            Debug.Log($"[검증] 플레이어 착지 y = {y:0.000} (시작 {startY:0.000}, 깊이 0 지표면 = y 0)");

            Assert.Greater(y, -0.2f, "플레이어가 지형을 뚫고 떨어졌다");
            Assert.Less(y, 0.3f, "플레이어가 공중에 떠 있다");
        }

        [UnityTest]
        public IEnumerator 카메라가_발밑이_아니라_눈높이에_있다()
        {
            var player = bootstrap.PlayerController;
            var camT = bootstrap.PlayerCamera.transform;

            for (int i = 0; i < 60; i++) yield return null;

            float feetY = player.transform.position.y;
            float eyeY = camT.position.y;
            float expectedEye = player.standHeight - player.eyeOffset;   // 발에서 눈까지 1.65m

            Debug.Log($"[검증] 발 y={feetY:0.000}, 카메라 y={eyeY:0.000}, " +
                      $"발-눈 높이차={eyeY - feetY:0.000}m (기대 {expectedEye:0.000}m)");

            Assert.AreEqual(expectedEye, eyeY - feetY, 0.02f,
                "카메라가 눈높이에 없다. 캡슐 발밑(0m)이나 중심(0.9m)에 붙어 있으면 시야가 땅에 묻힌다");
            Assert.Greater(eyeY, 1.0f, "시야가 지표면(y=0) 위로 충분히 올라와 있지 않다");
        }

        [UnityTest]
        public IEnumerator 발밑을_파면_한_칸_내려간다()
        {
            // 플레이어는 이제 지상(상점 앞)에서 시작한다. 지상은 복셀이 아니라 파이지 않으므로
            // 광산 상단면 위로 옮겨 놓고 검사한다.
            var player = bootstrap.PlayerController.transform;
            var cc = bootstrap.PlayerController.GetComponent<CharacterController>();
            cc.enabled = false;
            player.position = new Vector3(32.5f, 0.2f, 32.5f);
            cc.enabled = true;
            Physics.SyncTransforms();

            for (int i = 0; i < 60; i++) yield return null;
            float before = player.position.y;

            // 발밑 3x3 을 한 층 판다 (깊이 0 층).
            int px = Mathf.FloorToInt(player.position.x);
            int pz = Mathf.FloorToInt(player.position.z);
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
                CellStage.ClearCell(bootstrap.World, new Vector3Int(px + dx, WorldSettings.YOfDepth(0), pz + dz));

            for (int i = 0; i < 90; i++) yield return null;
            float after = player.position.y;

            Debug.Log($"[검증] 발밑 굴착 전 y={before:0.000} → 후 y={after:0.000} (기대: 약 1m 하강)");

            Assert.Less(after, before - 0.6f, "발밑을 팠는데 안 내려갔다 (콜라이더가 갱신되지 않았다)");
            Assert.Greater(after, before - 1.6f, "한 칸보다 더 깊이 떨어졌다");
        }

        [UnityTest]
        public IEnumerator 발밑을_곡괭이_구로_파면_구멍_바닥까지_내려가고_그_자리에_선다()
        {
            // B-1 새 지형: 깎기는 구다. 발밑 표면 점에 곡괭이 구(r=0.8)를 한 번 찍으면 구 바닥(y=-0.8)까지 파인다.
            // 플레이어(캡슐 반지름 0.35 + 접촉 여유)는 그 구덩이 한가운데로 떨어져 구 바닥 위(≈ -0.8 + skin 0.04)에 서야 한다.
            var player = bootstrap.PlayerController.transform;
            var cc = bootstrap.PlayerController.GetComponent<CharacterController>();
            cc.enabled = false;
            player.position = new Vector3(32.5f, 0.2f, 32.5f);
            cc.enabled = true;
            Physics.SyncTransforms();

            for (int i = 0; i < 60; i++) yield return null;
            float before = player.position.y;

            var carver = new TerrainCarver();
            var result = new CarveResult();
            carver.Carve(bootstrap.World, new Vector3(player.position.x, 0f, player.position.z), 0.8f, 1e6f, PickaxeTier.Drill, null, null, result);

            for (int i = 0; i < 90; i++) yield return null;   // LateUpdate 가 메쉬와 콜라이더를 다시 만든다
            float after = player.position.y;

            Debug.Log($"[검증] 곡괭이 구(r=0.8) 발밑 굴착 전 y={before:0.000} → 후 y={after:0.000} (구 바닥 -0.8 + skin 0.04 = -0.76 기대), 깎은 부피 {result.RemovedVolume:0.00}m³");

            Assert.Less(after, before - 0.5f, "발밑을 구로 팠는데 안 내려갔다 (콜라이더가 갱신되지 않았다)");
            Assert.Greater(after, -0.86f, "구 바닥보다 깊이 떨어졌다");
            Assert.Less(after, -0.55f, "구덩이 바닥까지 내려가지 못하고 가장자리에 걸렸다");
        }

        [UnityTest]
        public IEnumerator 바닥_암반_위에서는_더_안_떨어진다()
        {
            // 맵 바닥까지 뚫린 수직 갱도를 만들고 그 위에 플레이어를 떨어뜨린다.
            int px = 10, pz = 10;
            for (int d = 0; d < WorldSettings.BedrockCDepth; d++)
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
                CellStage.ClearCell(bootstrap.World, new Vector3Int(px + dx, WorldSettings.YOfDepth(d), pz + dz));

            var controller = bootstrap.PlayerController.GetComponent<CharacterController>();
            controller.enabled = false;
            bootstrap.PlayerController.transform.position = new Vector3(px + 0.5f, 0.5f, pz + 0.5f);
            controller.enabled = true;

            for (int i = 0; i < 180; i++) yield return null;

            float y = bootstrap.PlayerController.transform.position.y;
            float expected = WorldSettings.YOfDepth(WorldSettings.BedrockCDepth) + 1f;  // 옛 바닥 암반(드릴 관문) 윗면
            Debug.Log($"[검증] 바닥 암반 착지 y = {y:0.000} (바닥 암반 윗면 = y {expected:0.0}, 깊이 {WorldSettings.BedrockCDepth})");

            Assert.Greater(y, expected - 0.3f, "바닥 암반을 뚫고 떨어졌다");
            Assert.Less(y, expected + 0.3f, "바닥 암반까지 내려가지 못했다");
        }
    }
}
