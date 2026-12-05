using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Player;
using ProjectMine.Save;
using ProjectMine.UI;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ProjectMine.Tests
{
    /// <summary>
    /// **차량 조작 (3c)** — 진짜 <see cref="GameBootstrap"/> 위에서 진짜 <see cref="SurfaceInteractor"/> 의 공개 이음매(HandlePlace · HandleRideToggle · HandleInteract ·
    /// HandleDemolitionClick/TickPendingRemovals · UpdateVehicleInput)를 직접 부른다. 키보드는 배치모드에 없으므로 입력은 <see cref="VehicleInput"/> / 이음매로 준다.
    /// 무대: 지상 평지(x &lt; 0, 진짜 부트스트랩 그대로) · 지하 방(깊이 20 에 정수 평면 바닥) · 밀도 SDF 로 판 경사·좁은 갱도·벽장. 시간은 60fps 고정, Update 는 끄고 Step 을 직접 부른다.
    ///  - Q: 핫바 ATV → 조준한 점에 시선 방향으로 놓임, 고스트(초록/빨강+사유)가 실물과 같은 자리 · 방향, 아이템 1개 소비, 재고 0 안내, 상자로 새지 않는다, 계획 할당 0
    ///  - X: 내용물 포함 회수(보존), 인벤 가득이면 거부 · 아무것도 안 바뀜, 탑승 중/달리는 중 거부, 1초 지연 · 취소 · 하이라이트, 캡슐 가장자리 조준
    ///  - F: 3m 안 탑승 · 3m 밖 거부 사유 · 재차 F 하차 · 달리는 중 F 즉시 정지, 카메라 따라가기 어긋남 0, 하차 자리가 안전(평지 · 29° · 좁은 갱도 · 막히면 거부), 서기, 수레와 차량 우선순위 · 힌트 = 동작
    ///  - E: 탑승 중 E = 그 차량 인벤(탑승 유지), 근처 E, 달리는 차량 거부, 상점 6m 우선
    ///  - 탑승 중 굴착 · 설치 · 철거 차단 · 안내, 모달 중 입력 0, 조향 입력 매핑, 탑승 고착 방지, 탑승 중 저장 · 불러오기
    /// </summary>
    public class VehicleInteractionTests
    {
        const float Dt = 1f / 60f;
        const VehicleKind K = VehicleKind.Atv;

        // 지하 방: x 20~55, z 22~41, 칸 y -20 ~ -16 (36 x 20 x 5). 바닥 면 y = FloorY.
        const int FloorY = -20;
        static readonly Vector3Int RoomMin = new Vector3Int(20, FloorY, 22);
        static readonly Vector3Int RoomSize = new Vector3Int(36, 5, 20);

        // 밀도 SDF 실험 영역 (입구 트렌치와 겹치지 않는 깊은 곳). 바닥 높이 F0.
        static readonly Vector3 RegionMin = new Vector3(22f, -60f, 24f);
        static readonly Vector3 RegionMax = new Vector3(60f, -30f, 40f);
        const float F0 = -50f;

        const string DriveHint = "[W/A/S/D] 운전   [F] 하차   [우클릭 홀드] 자유시점   [휠] 거리";

        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        string savePath;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        VehicleYard Garage => bootstrap.Vehicles;
        Inventory Inv => bootstrap.Inventory;
        FirstPersonController Player => bootstrap.PlayerController;
        SurfaceInteractor Interactor => bootstrap.Interactor;
        Hotbar Hotbar => bootstrap.Hotbar;
        HudView Hud => bootstrap.Hud;
        PlacementGhost Ghost => bootstrap.Yard.Ghost;
        Vehicle Atv => Garage.Get(K);
        CharacterController PlayerCc => Player.GetComponent<CharacterController>();

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = Dt;
            savePath = Path.Combine(Path.GetTempPath(), $"projectmine-vehicleinteract-{UnityEngine.Random.Range(100000, 999999)}.json");
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            bootstrap.PlayerController.enabled = false;   // Tick 은 직접 부른다
            bootstrap.Miner.enabled = false;
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;         // 입력 대신 메서드를 직접 부른다
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
            bootstrap.Yard.enabled = false;               // 0.25초 지지 소실 스윕이 무대 사이에 끼지 않게
            bootstrap.Vehicles.enabled = false;           // Step 을 직접 부른다
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            if (savePath != null && File.Exists(savePath)) File.Delete(savePath);
            yield return null;
        }

        // ── 도우미 ──────────────────────────────────────────────────────

        /// <summary>지형을 바꾼 뒤 물리 질의 전에 거치는 3단 — 메쉬/콜라이더 재생성, 변환 동기화, 고정 업데이트 한 번 (autoSyncTransforms 꺼짐).</summary>
        IEnumerator Settle()
        {
            World.FlushDirtyChunks();
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
        }

        IEnumerator BuildRoom()
        {
            CellStage.Room(World, RoomMin, RoomSize);
            yield return Settle();
        }

        /// <summary>상자 안 표본의 밀도를 부호 있는 거리 함수 sd(x,y,z) (양수 = 공기)로 다시 쓴다 (재질은 균질한 약한 돌). 면이 sd=0 에 정확히 선다.</summary>
        void SetSdf(Vector3 min, Vector3 max, Func<float, float, float, float> sd)
        {
            SampleStage.InclusiveRange(min, max, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1);
            var material = World.Field.Material;
            var density = World.Field.Density;
            for (int j = j0; j <= j1; j++)
            {
                float y = WorldSettings.SampleCenterY(j);
                for (int k = k0; k <= k1; k++)
                {
                    float z = WorldSettings.SampleCenter(k);
                    for (int i = i0; i <= i1; i++)
                    {
                        int n = DensityField.Index(i, j, k);
                        material[n] = (byte)BlockType.WeakStone;
                        density[n] = DensityScale.FromSignedDistance(sd(WorldSettings.SampleCenter(i), y, z));
                    }
                }
            }
            World.MarkDirtyRange(i0, j0, k0, i1, j1, k1);
        }

        void Steps(int frames)
        {
            for (int i = 0; i < frames; i++) Garage.Step(Dt);
        }

        static VehicleInput Forward(float yaw = 90f) => new VehicleInput { Move = Vector2.up, RouteBearingDeg = yaw };

        void GiveAtvItem()
        {
            if (Inv.TotalCount(ItemType.Atv) == 0) Inv.Add(ItemType.Atv, 1);
        }

        /// <summary>ATV 를 게임과 같은 경로(아이템 소비 · CanInstall · Install)로 놓고 지면에 앉힌다.</summary>
        Vehicle PlaceAtv(Vector3 point, float yaw = 90f, Vector3? normal = null)
        {
            GiveAtvItem();
            Vector3 n = normal ?? Vector3.up;
            Assert.IsTrue(Garage.CanInstall(K, point, n, yaw, out string why), $"무대: ATV 를 놓을 수 있어야 한다 — {why}");
            Assert.IsTrue(Garage.Install(K, point, n, yaw), "무대: ATV 설치");
            Steps(40);
            return Atv;
        }

        /// <summary>플레이어를 이 발 위치에 세우고 시선을 맞춘다 (CC 가 켜진 채 변환을 옮기고 동기화한다 — Move 를 안 부르므로 되돌려지지 않는다).</summary>
        void PutPlayer(Vector3 foot, float yaw = 90f, float pitch = 0f)
        {
            Player.transform.position = foot;
            Player.RestoreLook(yaw, pitch);
            Physics.SyncTransforms();
        }

        void Aim(Vector3 point) => AimRig.LookAt(bootstrap, point);

        Vector3 BodyCenter(Vehicle v) => v.Foot + Vector3.up * Vehicle.BodyCenterOffsetY(v.Kind);

        static string Slots(Inventory inv)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < inv.SlotCount; i++)
            {
                var s = inv.GetSlot(i);
                sb.Append((int)s.Type).Append(':').Append(s.Count).Append(' ');
            }
            return sb.ToString();
        }

        /// <summary>철거 좌클릭 뒤 demolitionDelaySeconds 만큼 프레임을 흘려보내고 TickPendingRemovals 를 불러 실제로 걷는다(또는 거부한다).</summary>
        IEnumerator AdvancePastDemolitionDelay()
        {
            int frames = Mathf.CeilToInt(Interactor.demolitionDelaySeconds / Dt) + 1;
            for (int i = 0; i < frames; i++) yield return null;
            Interactor.TickPendingRemovals();
        }

        float GroundY(float x, float z, float fromY)
        {
            Assert.IsTrue(Physics.Raycast(new Vector3(x, fromY, z), Vector3.down, out var hit, 40f, PhysicsLayers.VehicleMask(), QueryTriggerInteraction.Ignore), $"({x},{z}) 아래에 지면이 없다");
            return hit.point.y;
        }

        /// <summary>내린 자리가 안전한가: 플레이어 캡슐이 지형과 안 겹침 · 발 아래 지면이 가깝다 · 차체 밖 · CC 켜짐 · 탑승 풀림.</summary>
        void AssertStandingSafe(string label, Vehicle v)
        {
            Vector3 foot = Player.transform.position;
            int mask = PhysicsLayers.VehicleMask();
            float r = Player.radius * 0.95f;
            bool overlapped = Physics.CheckCapsule(foot + Vector3.up * (r + 0.1f), foot + Vector3.up * (Player.standHeight - r), r, mask, QueryTriggerInteraction.Ignore);
            bool ground = Physics.Raycast(foot + Vector3.up * 0.3f, Vector3.down, out var hit, 0.6f, mask, QueryTriggerInteraction.Ignore);
            Vector3 d = foot - v.Foot;
            d.y = 0f;
            float clearance = d.magnitude - (v.Footprint + Player.radius);
            Debug.Log($"[검증] {label}: 하차 자리 {foot:0.00} (차 발 {v.Foot:0.00}) — 캡슐 겹침 {overlapped}, 발 아래 지면 {(ground ? $"{hit.distance - 0.3f:0.000}m" : "없음")}, 차체와의 틈 {clearance:0.00}m, CC 켜짐 {PlayerCc.enabled}, 탑승 {Player.IsRiding}");
            Assert.IsFalse(overlapped, $"{label}: 내린 자리에서 플레이어 캡슐이 지형과 겹친다");
            Assert.IsTrue(ground, $"{label}: 발 아래 지면이 없다");
            Assert.Less(Mathf.Abs(hit.distance - 0.3f), 0.15f, $"{label}: 발이 지면에서 떴거나 묻혔다");
            Assert.GreaterOrEqual(clearance, -0.01f, $"{label}: 차체 안에 내렸다");
            Assert.IsTrue(PlayerCc.enabled, $"{label}: 내렸는데 플레이어 CC 가 꺼져 있다");
            Assert.IsFalse(Player.IsRiding, $"{label}: 내렸는데 탑승 상태가 남았다");
            Assert.IsFalse(v.IsRidden, $"{label}: 내렸는데 차량이 탔다고 믿는다");
        }

        // ═══ Q 설치 ═══

        [UnityTest]
        public IEnumerator Q_핫바의_ATV는_조준한_점에_시선_방향으로_놓이고_고스트는_같은_자리에_초록이며_아이템_한_개를_쓴다()
        {
            Inv.SetSlot(0, ItemType.Atv, 1);
            Hotbar.Select(0);
            Assert.AreEqual(0, Hotbar.SelectedIndex);
            PutPlayer(new Vector3(-40f, 0.02f, 46f), 90f);
            Aim(new Vector3(-35.5f, 0f, 46.3f));   // 4.5m 앞 바닥 — 시선 yaw 는 90 이 아니다(자유 방향)

            Assert.IsTrue(Interactor.TryGetPlan(out var plan));
            Assert.AreEqual(PlaceableKind.Vehicle, plan.Pick.Kind);
            Assert.AreEqual((int)K, plan.Pick.Variant);
            Assert.IsTrue(plan.HasCell, "조준 점이 있어야 한다");
            Assert.IsTrue(plan.Allowed, $"놓을 수 있어야 한다 — {plan.Reason}");
            float lookYaw = Player.transform.eulerAngles.y;
            Assert.AreEqual(lookYaw, plan.VehicleYaw, 0.01f, "방향은 시선 yaw 다");
            Assert.Greater(Mathf.Abs(Mathf.DeltaAngle(lookYaw, 90f)), 1f, "무대: 시선이 정확히 90 도면 자유 방향 검증이 안 된다");
            Assert.AreEqual("[Q] ATV", Interactor.PlacementHint());

            Vector3 expectedFoot = VehicleYard.FootFor(K, plan.VehiclePoint, plan.VehicleNormal);

            // 고스트: 초록(허용) · 실물과 같은 중심 · 방향 · 크기
            Interactor.UpdateGhost();
            Assert.IsTrue(Ghost.Visible, "고스트가 안 떴다");
            Assert.IsTrue(Ghost.Allowed, "고스트가 허용(초록) 이어야 한다");
            Assert.AreEqual(lookYaw, Ghost.VehicleYaw, 0.01f);
            Assert.AreEqual(VehicleSpec.BodySize(K), Ghost.VehicleSize);
            Vector3 ghostCenter = Ghost.VehicleCenter;

            Interactor.HandlePlace();
            Assert.IsTrue(Garage.IsPlaced(K), "Q 가 ATV 를 안 놓았다");
            Steps(40);   // 지면에 앉는다

            var body = Atv.transform.Find("Body");
            Debug.Log($"[검증] Q 설치: 조준 점 {plan.VehiclePoint:0.00} 법선 {plan.VehicleNormal:0.00}, 예상 발 {expectedFoot:0.00} → 실제 발 {Atv.Foot:0.00}, 시선 yaw {lookYaw:0.0} → 차체 yaw {Atv.HeadingDeg:0.0}, " +
                      $"고스트 중심 {ghostCenter:0.000} vs 실물 상자 중심 {body.position:0.000}, 핫바 {Inv.GetSlot(0).Count}개, 상자 설치물 {Yard.BoxCount}개");
            Assert.AreEqual(expectedFoot.x, Atv.Foot.x, 0.05f);
            Assert.AreEqual(expectedFoot.z, Atv.Foot.z, 0.05f);
            Assert.AreEqual(expectedFoot.y, Atv.Foot.y, 0.1f);
            Assert.AreEqual(0f, Mathf.Abs(Mathf.DeltaAngle(lookYaw, Atv.HeadingDeg)), 0.5f, "차체 방향이 시선 방향이 아니다");
            Assert.AreEqual(0f, Mathf.Abs(Mathf.DeltaAngle(lookYaw, Atv.transform.eulerAngles.y)), 0.5f);
            Assert.Less(Vector3.Distance(ghostCenter, body.position), 0.12f, "고스트 자리와 실물 상자 자리가 다르다");
            Assert.AreEqual(0, Inv.GetSlot(0).Count, "아이템 한 개를 소비해야 한다");
            Assert.AreEqual(0, Inv.TotalCount(ItemType.Atv));
            Assert.AreEqual(0, Yard.BoxCount, "PlaceableKind.Vehicle 이 default(상자) 설치로 샜다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Q_지상_장애물마다_고스트는_빨강이고_Q는_사유를_알리며_아무것도_안_바뀐다()
        {
            var wall = new GameObject("Wall");
            wall.transform.SetParent(bootstrap.transform);
            wall.transform.position = new Vector3(-19.5f, 1.5f, 31.5f);
            wall.AddComponent<BoxCollider>().size = new Vector3(1f, 3f, 5f);
            yield return Settle();
            Inv.SetSlot(0, ItemType.Atv, 1);
            Hotbar.Select(0);

            string Rejected(string label, Vector3 stand, Vector3 aim, string expect)
            {
                PutPlayer(stand, 90f);
                Aim(aim);
                Assert.IsTrue(Interactor.TryGetPlan(out var plan), label);
                Assert.IsTrue(plan.HasCell, $"{label}: 조준 점이 없다 — 무대 문제");
                Assert.IsFalse(plan.Allowed, $"{label}: 놓을 수 있다고 나왔다");
                StringAssert.Contains(expect, plan.Reason, label);

                Interactor.UpdateGhost();
                Assert.IsTrue(Ghost.Visible, $"{label}: 고스트가 안 떴다");
                Assert.IsFalse(Ghost.Allowed, $"{label}: 고스트가 초록이다");
                Assert.AreEqual(plan.Reason, Ghost.Reason, $"{label}: 고스트 사유가 계획과 다르다");
                StringAssert.Contains(plan.Reason, Interactor.PlacementHint(), $"{label}: 안내에 사유가 없다");

                Hud.HideBlocker();
                Interactor.HandlePlace();
                StringAssert.Contains(plan.Reason, Hud.BlockerText, $"{label}: Q 가 사유를 안 알렸다");
                Assert.IsFalse(Garage.IsPlaced(K), $"{label}: 거부됐는데 놓였다");
                Assert.AreEqual(1, Inv.GetSlot(0).Count, $"{label}: 거부됐는데 아이템이 줄었다");
                return plan.Reason;
            }

            var sb = new StringBuilder("[검증] Q 거부 사유 (고스트 빨강 · Q 안내 · 불변)\n");

            sb.AppendLine("        벽: " + Rejected("벽", new Vector3(-24.5f, 0.02f, 31.5f), new Vector3(-20.3f, 0f, 31.5f), VehicleYard.NoRoomReason));

            Inv.Add(ItemType.StorageBox, 1);
            Assert.IsNotNull(Yard.InstallBox(new Vector3Int(-31, 0, 46)), "무대: 상자");
            string boxReason = Rejected("설치물", new Vector3(-34.5f, 0.02f, 46.5f), new Vector3(-30.5f, 0f, 46.5f), "있는 칸이다");
            StringAssert.Contains("상자", boxReason);
            sb.AppendLine("        설치물: " + boxReason);

            // ④ 다른 차량: 소형 트럭 옆 (4단계: 트럭도 아이템이 있어 먼저 인벤에 쥔다 — 3단계에서는 아이템이 없어 야드로 직접 놓았다)
            Inv.Add(ItemType.SmallTruck, 1);
            Assert.IsTrue(Garage.Install(VehicleKind.SmallTruck, new Vector3(-29.5f, 0f, 36.5f), 90f), "무대: 소형 트럭");
            Steps(40);
            string truckReason = Rejected("다른 차량", new Vector3(-31.5f, 0.02f, 36.5f), new Vector3(-27.45f, 0f, 36.5f), "있는 자리다");
            StringAssert.Contains("소형 트럭", truckReason);
            sb.AppendLine("        다른 차량: " + truckReason);

            // ⑤ 플레이어: 선 자리 1.1m 앞 (몸이 겹친다)
            sb.AppendLine("        플레이어: " + Rejected("플레이어", new Vector3(-45.5f, 0.02f, 28.5f), new Vector3(-44.4f, 0f, 28.5f), VehicleYard.PlayerReason));
            Debug.Log(sb.ToString());

            // 대조군: 비어 있는 바닥은 초록이고 Q 가 놓는다
            PutPlayer(new Vector3(-49.5f, 0.02f, 28.5f), 90f);
            Aim(new Vector3(-45.5f, 0f, 28.5f));
            Assert.IsTrue(Interactor.TryGetPlan(out var ok));
            Assert.IsTrue(ok.Allowed, ok.Reason);
            Interactor.UpdateGhost();
            Assert.IsTrue(Ghost.Allowed);
            Interactor.HandlePlace();
            Assert.IsTrue(Garage.IsPlaced(K), "대조군: 빈 바닥인데 안 놓였다");
        }

        [UnityTest]
        public IEnumerator Q_차량은_발과_놓을_자리가_지상일_때만_꺼낸다(
            [Values(VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            yield return BuildRoom();
            Inv.SetSlot(0, ItemDatabase.ItemOf(kind), 1);
            Hotbar.Select(0);
            const string reason = "차량은 지상에서만 꺼낼 수 있다";

            void Reject(Vector3 foot, Vector3 target, SurfaceInteractor.AimSource source)
            {
                PutPlayer(foot);
                Aim(target);
                Assert.IsTrue(Interactor.TryGetPlan(out var plan));
                Assert.IsTrue(plan.HasCell);
                Assert.AreEqual(source, plan.VehicleSource);
                Assert.IsFalse(plan.Allowed);
                Assert.AreEqual(reason, plan.Reason);
                Interactor.UpdateGhost();
                Assert.IsTrue(Ghost.Visible);
                Assert.IsFalse(Ghost.Allowed);
                Assert.AreEqual(reason, Ghost.Reason);

                Hud.HideBlocker();
                Interactor.HandlePlace();
                Assert.AreEqual(reason, Hud.BlockerText);
                Assert.IsFalse(Garage.IsPlaced(kind));
                Assert.AreEqual(1, Inv.GetSlot(0).Count);
                Debug.Log($"[검증] {VehicleSpec.DisplayName(kind)} Q: 발 y={foot.y:0.00}, 조준 y={plan.VehiclePoint.y:0.00} → {Hud.BlockerText}");
            }

            Reject(new Vector3(26.5f, FloorY + 0.02f, 28.5f), new Vector3(30.5f, FloorY, 28.5f), SurfaceInteractor.AimSource.Terrain);
            Reject(new Vector3(0.8f, 0.02f, 31.5f), new Vector3(4f, -5f * 2f / 9f, 31.5f), SurfaceInteractor.AimSource.EntranceRamp);
            Reject(new Vector3(-40f, -0.65f, 46f), new Vector3(-36f, 0f, 46f), SurfaceInteractor.AimSource.GroundPlane);

            PutPlayer(new Vector3(-40f, 0.02f, 46f));
            Aim(new Vector3(-36f, 0f, 46f));
            Assert.IsTrue(Interactor.TryGetPlan(out var ground) && ground.Allowed, ground.Reason);
            Interactor.HandlePlace();
            Assert.IsTrue(Garage.IsPlaced(kind));
            Assert.AreEqual(0, Inv.GetSlot(0).Count);
        }

        [UnityTest]
        public IEnumerator Q_재고_0은_안내하고_이미_놓여_있으면_한_대뿐이라고_하며_상자로_새지_않는다()
        {
            Inv.SetSlot(0, ItemType.Atv, 0);   // 핫바에 종류만 남은 회색 0
            Hotbar.Select(0);
            Assert.AreEqual(0, Hotbar.SelectedIndex);
            PutPlayer(new Vector3(-40f, 0.02f, 46f), 90f);
            Aim(new Vector3(-35.5f, 0f, 46f));

            Hud.HideBlocker();
            Interactor.HandlePlace();
            Debug.Log($"[검증] Q 재고 0: \"{Hud.BlockerText}\", 놓임 {Garage.IsPlaced(K)}, 상자 {Yard.BoxCount}");
            StringAssert.Contains("ATV", Hud.BlockerText);
            StringAssert.Contains("재고 없음", Hud.BlockerText);
            Assert.IsFalse(Garage.IsPlaced(K));
            Assert.AreEqual(0, Yard.BoxCount, "재고가 없는데 상자가 놓였다 (default 로 샜다)");
            StringAssert.Contains("재고 없음", Interactor.PlacementHint());

            // 하나 놓은 뒤 핫바에 한 개 더 있어도 두 대째는 거부 — 한 대뿐
            Inv.SetSlot(0, ItemType.Atv, 2);
            Interactor.HandlePlace();
            Assert.IsTrue(Garage.IsPlaced(K));
            Assert.AreEqual(1, Inv.GetSlot(0).Count);
            Aim(new Vector3(-37.5f, 0f, 49.5f));
            Interactor.TryGetPlan(out var second);
            Assert.IsFalse(second.Allowed);
            Assert.AreEqual(VehicleYard.OnlyOneReason, second.Reason);
            Hud.HideBlocker();
            Interactor.HandlePlace();
            Assert.AreEqual(VehicleYard.OnlyOneReason, Hud.BlockerText);
            Assert.AreEqual(1, Inv.GetSlot(0).Count, "두 대째가 아이템을 썼다");

            // 다 쓴 뒤(0) 놓여 있는 채로는 "상점에서 사라" 가 아니라 한 대뿐이라고 한다
            Inv.SetSlot(0, ItemType.Atv, 0);
            Hud.HideBlocker();
            Interactor.HandlePlace();
            StringAssert.Contains(VehicleYard.OnlyOneReason, Hud.BlockerText);
            Assert.AreEqual(0, Yard.BoxCount);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Q_설치_계획_계산은_프레임당_할당이_없다_허용_거부_둘_다()
        {
            Inv.SetSlot(0, ItemType.Atv, 1);
            Hotbar.Select(0);
            Inv.Add(ItemType.StorageBox, 1);
            Assert.IsNotNull(Yard.InstallBox(new Vector3Int(-20, 0, 70)), "무대: 설치물이 하나 있어 점유 질의 경로도 돈다");
            Inv.Add(ItemType.StorageBox, 1);
            Assert.IsNotNull(Yard.InstallBox(new Vector3Int(-33, 0, 46)), "무대: 거부 사유에 이름이 들어가는 설치물");

            long Measure(int n)
            {
                for (int i = 0; i < 20; i++) Interactor.TryGetPlan(out _);   // 워밍업
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < n; i++) Interactor.TryGetPlan(out _);
                return GC.GetAllocatedBytesForCurrentThread() - before;
            }

            PutPlayer(new Vector3(-37f, 0.02f, 46f), 90f);
            Aim(new Vector3(-34f, 0f, 49.5f));
            Interactor.TryGetPlan(out var allowed);
            Assert.IsTrue(allowed.Allowed, allowed.Reason);
            long allocAllowed = Measure(300);

            Aim(new Vector3(-37.8f, 0f, 46f));   // 서 있는 자리 — 고정 문구로 거부
            Interactor.TryGetPlan(out var playerCase);
            Assert.AreEqual(VehicleYard.PlayerReason, playerCase.Reason);
            long allocPlayer = Measure(300);

            Aim(new Vector3(-32.5f, 0f, 46.5f));   // 상자 칸 — 이름이 든 문장으로 거부 (캐시)
            Interactor.TryGetPlan(out var boxCase);
            StringAssert.Contains("있는 칸이다", boxCase.Reason);
            long allocBox = Measure(300);

            Debug.Log($"[검증] 설치 계획 할당: 허용 {allocAllowed}B / 서 있는 자리 거부 {allocPlayer}B / 설치물 칸 거부 {allocBox}B (각 300회)");
            Assert.AreEqual(0, allocAllowed, "허용 상태의 계획 계산이 할당한다");
            Assert.AreEqual(0, allocPlayer, "거부 상태(고정 문구)의 계획 계산이 할당한다");
            Assert.AreEqual(0, allocBox, "거부 상태(이름이 든 문구)의 계획 계산이 할당한다 — 문구 캐시가 안 먹는다");
            yield return null;
        }

        // ═══ X 철거 ═══

        /// <summary>ATV 를 (-30,0,46) 에 놓고 3m 뒤에서 몸통 한가운데를 겨누는 철거 무대.</summary>
        Vehicle StageRemovable()
        {
            var v = PlaceAtv(new Vector3(-30f, 0f, 46f), 90f);
            PutPlayer(new Vector3(-34f, 0.02f, 46f), 90f);
            Aim(v.Foot + Vector3.up * 0.8f);
            return v;
        }

        [UnityTest]
        public IEnumerator X_철거는_차량과_안에_든_것_전부를_인벤으로_돌려주고_고스트는_차량_자리에_빨강이다()
        {
            var v = StageRemovable();
            v.Inventory.Add(ItemType.CopperOre, 350);
            v.Inventory.Add(ItemType.GoldOre, 7);
            v.Inventory.Add(ItemType.IronOre, 100);
            int copperBefore = Inv.TotalCount(ItemType.CopperOre);

            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.DemolitionMode);
            Assert.IsTrue(Interactor.TryGetRemovalTarget(out var target), "차량을 겨눴는데 철거 대상이 없다");
            Assert.AreEqual(SurfaceInteractor.RemovalKind.Vehicle, target.Kind);
            Assert.AreSame(v, target.Object);
            Assert.AreEqual("ATV", target.DisplayName);
            Interactor.UpdateDemolitionHighlight();
            Assert.IsTrue(Ghost.Visible);
            Assert.IsFalse(Ghost.Allowed, "철거 하이라이트는 빨강이다");
            Assert.Less(Vector3.Distance(Ghost.VehicleCenter, BodyCenter(v)), 0.01f, "하이라이트가 차량의 실제 자리에 있지 않다");
            Assert.AreEqual(v.transform.eulerAngles.y, Ghost.VehicleYaw, 0.01f, "하이라이트가 차량의 실제 방향이 아니다");
            Assert.AreEqual(VehicleSpec.BodySize(K), Ghost.VehicleSize);

            Interactor.HandleDemolitionClick();
            Assert.AreEqual(1, Interactor.PendingRemovals.Count, "좌클릭이 예약을 안 했다");
            Interactor.TickPendingRemovals();
            Assert.IsTrue(v.IsPlaced, "1초 지연 전에 걷혔다");

            yield return AdvancePastDemolitionDelay();

            Debug.Log($"[검증] X 철거(내용물 보존): 설치 {v.IsPlaced}, 인벤 ATV {Inv.TotalCount(ItemType.Atv)} 구리 {Inv.TotalCount(ItemType.CopperOre)} 금 {Inv.TotalCount(ItemType.GoldOre)} 철 {Inv.TotalCount(ItemType.IronOre)}, 차량 안 {v.Inventory.TotalCount()}개");
            Assert.IsFalse(v.IsPlaced, "지연 뒤에 안 걷혔다");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Atv));
            Assert.AreEqual(copperBefore + 350, Inv.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(7, Inv.TotalCount(ItemType.GoldOre));
            Assert.AreEqual(100, Inv.TotalCount(ItemType.IronOre));
            Assert.AreEqual(0, v.Inventory.TotalCount(), "내용물이 차량에 남았다 (복제)");
        }

        [UnityTest]
        public IEnumerator X_인벤이_가득이면_거부하고_차량_내용물_인벤_모두_그대로다()
        {
            var v = StageRemovable();
            v.Inventory.Add(ItemType.CopperOre, 350);
            for (int i = 0; i < Inv.SlotCount; i++) Inv.SetSlot(i, ItemType.IronOre, 100);
            string playerBefore = Slots(Inv), vehicleBefore = Slots(v.Inventory);

            Interactor.ToggleDemolitionMode();
            Interactor.HandleDemolitionClick();
            Hud.HideBlocker();
            yield return AdvancePastDemolitionDelay();

            Debug.Log($"[검증] X 인벤 가득: 설치 {v.IsPlaced}, 안내 \"{Hud.BlockerText}\", 차량 안 {v.Inventory.TotalCount()}개");
            Assert.IsTrue(v.IsPlaced, "인벤이 가득인데 걷혔다");
            Assert.AreEqual(SurfaceInteractor.FullInventoryReason, Hud.BlockerText);
            Assert.AreEqual(playerBefore, Slots(Inv), "거부됐는데 플레이어 인벤이 바뀌었다");
            Assert.AreEqual(vehicleBefore, Slots(v.Inventory), "거부됐는데 차량 내용물이 바뀌었다");
        }

        [UnityTest]
        public IEnumerator X_탑승_중이거나_달리는_중이면_실행_시점에_거부하고_사유를_알린다()
        {
            var v = StageRemovable();
            Interactor.ToggleDemolitionMode();
            Interactor.demolitionDelaySeconds = 0f;

            // 탑승 중 (예약 뒤 타는 경우 — 실행 시점 재검증)
            Interactor.HandleDemolitionClick();
            v.IsRidden = true;
            Hud.HideBlocker();
            Interactor.TickPendingRemovals();
            Assert.IsTrue(v.IsPlaced, "탑승 중인데 걷혔다");
            Assert.AreEqual(VehicleYard.RiddenReason, Hud.BlockerText);
            v.IsRidden = false;

            // 달리는 중
            v.Input = Forward();
            Steps(14);
            v.Input = default;
            Assert.IsTrue(v.IsMoving, $"무대: 달리는 중이어야 한다 (속도 {v.Speed:0.00})");
            Aim(v.Foot + Vector3.up * 0.8f);
            Interactor.HandleDemolitionClick();
            Hud.HideBlocker();
            Interactor.TickPendingRemovals();
            Debug.Log($"[검증] X 달리는 중({v.Speed:0.0} m/s): 설치 {v.IsPlaced}, 안내 \"{Hud.BlockerText}\"");
            Assert.IsTrue(v.IsPlaced, "달리는 중인데 걷혔다");
            Assert.AreEqual(VehicleYard.MovingReason, Hud.BlockerText);

            // 멈춘 뒤에는 걷힌다
            Steps(60);
            Assert.IsFalse(v.IsMoving);
            Aim(v.Foot + Vector3.up * 0.8f);
            Interactor.HandleDemolitionClick();
            Interactor.TickPendingRemovals();
            Assert.IsFalse(v.IsPlaced, "멈췄는데 안 걷힌다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator X_좌클릭은_1초_흔들린_뒤_걷히고_우클릭은_취소하며_취소하면_그대로다()
        {
            var v = StageRemovable();
            Interactor.ToggleDemolitionMode();
            Interactor.HandleDemolitionClick();
            Assert.AreEqual(1, Interactor.PendingRemovals.Count);

            // 흔드는 동안 하이라이트가 차량 자리 근처(x/z 만 최대 0.05)에서 빨강으로 그려진다
            yield return null; yield return null; yield return null;
            Interactor.UpdateDemolitionHighlight();
            float shake = Vector3.Distance(Ghost.VehicleCenter, BodyCenter(v));
            Assert.IsFalse(Ghost.Allowed);
            Assert.LessOrEqual(shake, 0.075f, "흔들림이 너무 크다");
            Assert.Greater(shake, 0f, "흔들리지 않는다");

            Interactor.HandleDemolitionCancel();
            Assert.AreEqual(0, Interactor.PendingRemovals.Count, "우클릭이 취소를 안 했다");
            yield return AdvancePastDemolitionDelay();
            Assert.IsTrue(v.IsPlaced, "취소했는데 걷혔다");

            // 같은 대상을 다시 예약하면 이번엔 걷힌다
            Interactor.HandleDemolitionClick();
            Assert.AreEqual(1, Interactor.PendingRemovals.Count);
            yield return AdvancePastDemolitionDelay();
            Assert.IsFalse(v.IsPlaced);
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Atv));
        }

        [UnityTest]
        public IEnumerator X_보이는_캡슐_가장자리를_겨눠도_차량이_잡힌다()
        {
            var v = PlaceAtv(new Vector3(-30f, 0f, 46f), 90f);
            // 시각 캡슐 안, 작은 PhysX 레이 프록시 밖인 반지름의 90% 지점을 겨눈다.
            float radius = VehicleSpec.ControllerRadius(K);
            float z = v.Foot.z + radius * 0.9f;
            PutPlayer(new Vector3(-34f, 0.02f, z), 90f);
            Aim(new Vector3(-30f, v.Foot.y + radius, z));
            var cam = bootstrap.PlayerCamera.transform;
            var ray = new Ray(cam.position, cam.forward);

            bool capsuleHit = v.Controller.Raycast(ray, out _, 5f);
            bool vehicleHit = v.Raycast(ray, 5f, out var hit);
            Debug.Log($"[검증] 캡슐 가장자리 조준: CC 캡슐 맞음={capsuleHit}, Vehicle.Raycast 맞음={vehicleHit} (거리 {hit.distance:0.00}, 법선 {hit.normal:0.0}, collider {(hit.collider == null ? "없음(시각 캡슐 판정)" : hit.collider.name)})");
            Assert.IsFalse(capsuleHit, "무대: 캡슐이 맞히면 캡슐 가장자리 검증이 안 된다");
            Assert.IsTrue(vehicleHit, "보이는 캡슐의 가장자리를 겨눴는데 차량이 안 잡힌다");
            Vector3 center = v.Foot + Vector3.up * radius;
            Assert.AreEqual(radius, Vector3.Distance(ray.GetPoint(hit.distance), center), 0.003f, "비스듬한 조준선이 캡슐 표면을 맞힌다");
            Assert.Less(hit.normal.x, -0.35f, "서쪽을 향한 캡슐 법선");

            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.TryGetRemovalTarget(out var target), "캡슐 가장자리를 겨눴는데 철거 대상이 없다");
            Assert.AreSame(v, target.Object);

            // 상자 밖은 안 잡힌다 (아무거나 잡히는 게 아님)
            PutPlayer(new Vector3(-34f, 0.02f, 47.6f), 90f);
            Aim(new Vector3(-31f, 0.8f, 47.6f));
            Assert.IsFalse(Interactor.TryGetRemovalTarget(out _), "상자 밖(중심에서 1.6m)인데 대상이 잡혔다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator X_차_뒤_바닥_칸의_컨베이어_레일은_조준선이_차를_먼저_지나면_차가_대상이고_차를_비켜_겨누면_그_설치물이_대상이다()
        {
            // 차량은 수레 · 컨베이어 · 레일보다 먼저 본다 ("차 뒤 바닥 칸의 레일 · 벨트가 대신 뽑히지 않게"). 차가 선 칸에는 설치물을 못 놓으므로 설치물은 차 **뒤**(발자국 밖) 바닥 칸에 둔다.
            yield return BuildRoom();
            // 조준 사거리(굴착 reach 5m) 안에서 차 몸통을 지나 바닥 칸에 닿도록 가깝게 둔다.
            var v = PlaceAtv(new Vector3(30.5f, FloorY, 30.5f), 90f);
            var beltCell = new Vector3Int(32, FloorY, 30);
            var railCell = new Vector3Int(32, FloorY, 29);
            Assert.GreaterOrEqual(Yard.Conveyors.Place(beltCell, ConveyorKind.Straight, Facing.North, true), 0, "무대: 컨베이어");
            Assert.IsTrue(Yard.Rails.Place(railCell, RailKind.Flat, Facing.East), "무대: 평 레일");
            yield return Settle();
            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.DemolitionMode);
            var cam = bootstrap.PlayerCamera.transform;

            // 서서 쏜 시선(눈높이 1.58)이 차 몸통(높이 0~1.6)을 지나 뒤 바닥 칸으로 내려간다
            PutPlayer(new Vector3(28.2f, FloorY + 0.02f, 30.5f), 90f);

            Aim(new Vector3(32.5f, FloorY, 30.5f));
            Assert.IsTrue(Interactor.TryGetAimCell(out var aimBelt) && aimBelt == beltCell, "무대: 조준 칸은 컨베이어 칸이어야 한다 (차는 지형 레이에 안 보인다)");
            Assert.IsTrue(v.Raycast(new Ray(cam.position, cam.forward), 20f, out _), "무대: 같은 시선이 차 몸통을 먼저 지나가야 한다");
            Assert.IsTrue(Interactor.TryGetRemovalTarget(out var t1));
            Debug.Log($"[검증] X 우선순위 — 차 너머 컨베이어를 겨눔: 대상 {t1.Kind}");
            Assert.AreEqual(SurfaceInteractor.RemovalKind.Vehicle, t1.Kind, "컨베이어를 겨눴지만 시선이 차를 먼저 지난다 — 차가 대상이어야 한다");
            Assert.AreSame(v, t1.Object);

            Aim(new Vector3(32.5f, FloorY, 29.5f));
            Assert.IsTrue(Interactor.TryGetAimCell(out var aimRail) && aimRail == railCell, "무대: 조준 칸은 레일 칸이어야 한다");
            Assert.IsTrue(v.Raycast(new Ray(cam.position, cam.forward), 20f, out _), "무대: 같은 시선이 차 몸통을 먼저 지나가야 한다");
            Assert.IsTrue(Interactor.TryGetRemovalTarget(out var t2));
            Assert.AreEqual(SurfaceInteractor.RemovalKind.Vehicle, t2.Kind, "레일을 겨눴지만 시선이 차를 먼저 지난다 — 차가 대상이어야 한다");

            // 대조군: 차를 비켜(차 뒤쪽 옆에서) 같은 칸을 겨누면 각각 컨베이어 · 레일이 대상이다 — 위 단언이 "아무것도 안 잡혀서" 통과한 게 아니다
            PutPlayer(new Vector3(34.5f, FloorY + 0.02f, 33f), 90f);
            Aim(new Vector3(32.5f, FloorY, 30.5f));
            Assert.IsFalse(v.Raycast(new Ray(cam.position, cam.forward), 20f, out _), "무대: 비켜 선 시선은 차를 지나면 안 된다");
            Assert.IsTrue(Interactor.TryGetRemovalTarget(out var c1));
            Assert.AreEqual(SurfaceInteractor.RemovalKind.Conveyor, c1.Kind, "차를 비켜 컨베이어를 겨눴는데 컨베이어가 대상이 아니다");
            Aim(new Vector3(32.5f, FloorY, 29.5f));
            Assert.IsFalse(v.Raycast(new Ray(cam.position, cam.forward), 20f, out _));
            Assert.IsTrue(Interactor.TryGetRemovalTarget(out var c2));
            Assert.AreEqual(SurfaceInteractor.RemovalKind.Rail, c2.Kind, "차를 비켜 레일을 겨눴는데 레일이 대상이 아니다");
        }

        [UnityTest]
        public IEnumerator X_한_시선에_수레와_차량이_겹치면_가까운_쪽이_대상이다_수레가_앞이면_수레_차량이_앞이면_차량()
        {
            yield return BuildRoom();
            var a = new Vector3Int(30, FloorY, 30);
            var b = new Vector3Int(31, FloorY, 30);
            Assert.IsTrue(Yard.Rails.Place(a, RailKind.Flat, Facing.East), "무대: 레일");
            Assert.IsTrue(Yard.Rails.Place(b, RailKind.Flat, Facing.East), "무대: 레일");
            Inv.Add(ItemType.Minecart, 1);
            Assert.IsTrue(Yard.InstallCart(a), "무대: 수레");
            Vector3 cartCenter = bootstrap.Cart.transform.position + Vector3.up * Minecart.BodyOffsetY;

            // 수레는 낮아(몸통 높이 0.34) 서서 쏘는 시선은 차량을 지나치므로 엎드려(눈높이 0.56) 거의 수평으로 쏜다 (F_E_힌트 시험과 같은 기법).
            // C1. 수레(앞)·차량(뒤) → 가까운 수레.
            var v = PlaceAtv(new Vector3(33.2f, FloorY, 30.5f), 90f);
            PutPlayer(new Vector3(28f, FloorY + 0.02f, 30.5f), 90f);
            Player.Tick(Vector2.zero, false, false, true, Dt);
            Assert.IsTrue(Player.IsProne, "무대: 엎드려야 한다");
            Aim(cartCenter);
            var cam = bootstrap.PlayerCamera.transform;
            Assert.IsTrue(v.Raycast(new Ray(cam.position, cam.forward), 20f, out var vehicleHit), "C1 무대: 시선이 뒤의 차량도 맞혀야 한다");
            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.TryGetRemovalTarget(out var c1));
            Debug.Log($"[검증] X 우선순위 C1 수레(앞)·차량(뒤, 시선 거리 {vehicleHit.distance:0.00}m): 대상 {c1.Kind}");
            Assert.AreEqual(SurfaceInteractor.RemovalKind.Cart, c1.Kind, "C1: 앞에 있는 수레가 아니라 뒤의 차량이 대상이다");
            Interactor.ToggleDemolitionMode();

            // C2. 차량(앞)·수레(뒤) → 가까운 차량.
            Garage.Remove(K); GiveAtvItem();
            PutPlayer(new Vector3(23f, FloorY + 0.02f, 25f), 90f);   // 설치 자리에서 비킨다
            v = PlaceAtv(new Vector3(27.5f, FloorY, 30.5f), 90f);
            PutPlayer(new Vector3(25.5f, FloorY + 0.02f, 30.5f), 90f);
            Player.Tick(Vector2.zero, false, false, true, Dt);
            Aim(cartCenter);
            Assert.IsTrue(v.Raycast(new Ray(cam.position, cam.forward), 20f, out _), "C2 무대: 시선이 앞의 차량을 맞혀야 한다");
            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.TryGetRemovalTarget(out var c2));
            Debug.Log($"[검증] X 우선순위 C2 차량(앞)·수레(뒤): 대상 {c2.Kind}");
            Assert.AreEqual(SurfaceInteractor.RemovalKind.Vehicle, c2.Kind, "C2: 앞에 있는 차량이 아니라 뒤의 수레가 대상이다");
            Assert.AreSame(v, c2.Object);
        }

        // ═══ F 탑승 · 하차 ═══

        [UnityTest]
        public IEnumerator F_3m_안에서_타고_3m_밖은_사유를_알리고_달리는_중_F는_즉시_멈춰_내리며_카메라는_어긋남_없이_따라간다()
        {
            var v = PlaceAtv(new Vector3(-30f, 0f, 46f), 90f);

            // 3m 밖 (가장자리 3.15m): 조준 안 했으면 조용하고, 조준했으면 사유를 알린다
            PutPlayer(new Vector3(-34.15f, 0.02f, 46f), 90f);
            Aim(new Vector3(-40f, 0f, 52f));
            Hud.HideBlocker();
            Interactor.HandleRideToggle();
            Assert.IsFalse(Player.IsRiding);
            Assert.IsFalse(Hud.BlockerVisible, "차와 상관없는 곳을 보고 F 를 눌렀는데 안내가 떴다");
            Aim(v.Foot + Vector3.up * 0.8f);
            Interactor.HandleRideToggle();
            Debug.Log($"[검증] F 3m 밖(가장자리 {v.EdgeDistance(Player.transform.position):0.00}m) 조준: \"{Hud.BlockerText}\"");
            Assert.IsFalse(Player.IsRiding, "3m 밖인데 탔다");
            StringAssert.Contains("3m 밖", Hud.BlockerText);
            StringAssert.Contains("ATV", Hud.BlockerText);
            Assert.AreEqual("[F] 탑승", Interactor.InteractHint(), "조준만 한 3m 밖의 힌트");

            // 3m 안 (가장자리 2.15m): 탄다
            PutPlayer(new Vector3(-33f, 0.02f, 46f), 90f);
            Aim(v.Foot + Vector3.up * 0.8f);
            Assert.AreEqual("[E] ATV   [F] 탑승", Interactor.InteractHint());
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRiding && Player.IsRidingVehicle, "3m 안인데 못 탔다");
            Assert.IsTrue(v.IsRidden);
            Assert.IsFalse(PlayerCc.enabled, "차량 탑승 중 플레이어 CC 는 꺼져 있어야 한다");
            var cam = bootstrap.PlayerCamera.transform;
            Vector3 cameraOffset = cam.position - v.Foot;
            Assert.Less(Vector3.Dot(cameraOffset, v.transform.forward), -3f, "카메라가 차량 뒤에 있어야 한다");
            Assert.Greater(cameraOffset.y, v.EyeHeight, "카메라가 차량 위에서 내려다봐야 한다");

            // 플레이어는 차량에 붙고, 카메라만 제한된 거리 안에서 늦게 이동한다.
            float maxDeviation = 0f, maxCameraLag = 0f;
            for (int i = 0; i < 90; i++)
            {
                Interactor.UpdateVehicleInput(Vector2.up);
                Garage.Step(Dt);
                maxDeviation = Mathf.Max(maxDeviation, (Player.transform.position - v.Foot).magnitude);
                maxCameraLag = Mathf.Max(maxCameraLag, (cam.position - v.Foot - cameraOffset).magnitude);
            }
            float speedAtF = v.Speed;
            Vector3 footAtF = v.Foot;
            Debug.Log($"[검증] F 탑승 운전: 90프레임 뒤 속도 {speedAtF:0.0} m/s, 이동 {footAtF.x - (-30f):0.0}m, 플레이어 위치 오차 {maxDeviation * 1000f:0.0}mm, 카메라 최대 추적 지연 거리 {maxCameraLag:0.00}m");
            Assert.Greater(speedAtF, 10f, "W 를 유지했는데 전속이 안 난다");
            Assert.Greater(footAtF.x, -30f + 5f, "차가 안 나아갔다");
            Assert.Less(maxDeviation, 0.0001f, "플레이어가 차량을 한 프레임 늦게 따라간다");
            Assert.That(maxCameraLag, Is.InRange(0.1f, 0.66f));

            // 달리는 중 F: 즉시 멈추고 내린다
            Interactor.HandleRideToggle();
            Assert.IsFalse(Player.IsRiding, "달리는 중 F 로 안 내려졌다");
            Assert.IsFalse(v.IsRidden);
            Assert.AreEqual(0f, v.Speed, 0.0001f, "내렸는데 차가 계속 달린다");
            Assert.AreEqual(default(Vector2), v.Input.Move, "내렸는데 운전 입력이 남았다");
            Vector3 stop = v.Foot;
            Steps(45);
            Assert.Less(Vector3.Distance(stop, v.Foot), 0.03f, "내린 뒤 빈 차가 미끄러졌다");
            AssertStandingSafe("평지 달리는 중 하차", v);
            Assert.IsFalse(Player.IsProne, "하차 직후 서 있어야 한다");
            Assert.AreEqual(Player.standHeight - Player.eyeOffset, bootstrap.PlayerCamera.transform.localPosition.y, 0.001f, "카메라가 서 있는 눈높이로 안 돌아왔다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator F_하차_직후_서기는_차량_곁_위치에서_판정하고_엎드려_탔으면_엎드린_채_내리다_다음_틱에_일어선다()
        {
            var v = PlaceAtv(new Vector3(-30f, 0f, 46f), 90f);

            // 서서 타고 내리기
            PutPlayer(new Vector3(-33f, 0.02f, 46f), 90f);
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle);
            Interactor.HandleRideToggle();
            Assert.IsFalse(Player.IsRiding);
            Assert.IsFalse(Player.IsProne, "서서 탔는데 엎드려 내렸다 (차량 캡슐이 헤드룸 판정을 막았다)");
            Assert.AreEqual(1.7f, PlayerCc.height, 0.001f);

            // 엎드려 타고 내리기: 엎드린 채 내리고, 다음 Tick 에서 머리 위가 비었으니 일어선다
            Player.Tick(Vector2.zero, false, false, true, Dt);
            Assert.IsTrue(Player.IsProne, "무대: 엎드려야 한다");
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle);
            Assert.IsTrue(Player.IsProne, "엎드림 자세를 탑승이 건드리면 안 된다 (몸은 차 안)");
            Interactor.HandleRideToggle();
            Assert.IsFalse(Player.IsRiding);
            Assert.IsTrue(PlayerCc.enabled);
            Assert.IsTrue(Player.IsProne);
            Assert.AreEqual(Player.proneHeight - Player.eyeOffset, bootstrap.PlayerCamera.transform.localPosition.y, 0.001f, "엎드린 눈높이로 돌아와야 한다");
            Player.Tick(Vector2.zero, false, false, false, Dt);
            Assert.IsFalse(Player.IsProne, "하차 뒤 다음 Tick 에서 일어서지 못한다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator F_하차_자리는_29도_경사에서도_안전하다_위로_향해도_옆으로_향해도()
        {
            float tan = Mathf.Tan(29f * Mathf.Deg2Rad), cos = Mathf.Cos(29f * Mathf.Deg2Rad), sin = Mathf.Sin(29f * Mathf.Deg2Rad);
            const float slopeX = 34f;
            SetSdf(RegionMin, RegionMax, (x, y, z) => Mathf.Min(y - F0, (y - F0 - tan * (x - slopeX)) * cos));
            yield return Settle();
            Vector3 normal = new Vector3(-sin, cos, 0f);

            foreach (float heading in new[] { 90f, 0f })   // 90 = 경사 위쪽(+x)으로 향함, 0 = 경사를 가로질러(+z) 향함
            {
                float y = F0 + tan * (42f - slopeX);
                var v = PlaceAtv(new Vector3(42f, y, 32f), heading, normal);
                Assert.IsTrue(v.Controller.isGrounded || Mathf.Abs(v.Foot.y - y) < 0.3f, "무대: 경사에 앉아야 한다");
                float py = GroundY(40.5f, 32f, y + 3f);
                PutPlayer(new Vector3(40.5f, py + 0.02f, 32f), heading);
                Interactor.HandleRideToggle();
                Assert.IsTrue(Player.IsRidingVehicle, $"방향 {heading}: 못 탔다");
                Interactor.HandleRideToggle();
                AssertStandingSafe($"29도 경사 (차체 방향 {heading})", v);
                Assert.IsTrue(Garage.Remove(K), "무대 정리: 철거");
            }
        }

        [UnityTest]
        public IEnumerator F_하차_자리는_좁은_갱도에서_옆이_벽이면_갱도_방향_앞뒤에_잡힌다()
        {
            // 폭 2.2 x 높이 2.4 의 곧은 갱도 (ATV 통과 임계 2.0) — 오른쪽·왼쪽 후보는 벽 속이다
            SetSdf(RegionMin, RegionMax, (x, y, z) =>
            {
                float dz = Mathf.Abs(z - 32f) - 1.1f;
                float dy = Mathf.Abs(y - (F0 + 1.2f)) - 1.2f;
                return -Mathf.Max(dz, dy);
            });
            yield return Settle();

            var v = PlaceAtv(new Vector3(40f, F0, 32f), 90f);
            PutPlayer(new Vector3(40f, F0 + 0.02f, 32f), 90f);   // 차 한가운데 (플레이어는 차를 통과한다)
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle);
            Interactor.HandleRideToggle();
            Vector3 spot = Player.transform.position;
            AssertStandingSafe("좁은 갱도", v);
            Debug.Log($"[검증] 좁은 갱도 하차: 차 {v.Foot:0.00} 방향 {v.HeadingDeg:0}, 자리 {spot:0.00} (뒤 = x 감소)");
            Assert.Less(Mathf.Abs(spot.z - 32f), 0.5f, "갱도 가운데 줄에 내려야 한다 (옆은 벽)");
            Assert.Less(spot.x, v.Foot.x - 1.2f, "갱도 방향 뒤쪽에 내려야 한다");
        }

        [UnityTest]
        public IEnumerator F_하차_자리가_사방으로_막혀도_거부하지_않고_차_안에_내려_주며_안내하고_내린_뒤엔_철거할_수_있고_복도를_뚫으면_정상_자리에_내린다()
        {
            // 3 x 3 x 3 벽장 — 차 가운데, 네 방향 후보 모두 벽.
            // 예전엔 여기서 F 가 "내릴 자리가 없다" 로 거부하고 탑승을 유지했다 — 탑승 중에는 굴착 · X 철거 · Q 가 전부 막혀 있어 영영 못 내리는 소프트락이었다 (수직 드릴 갱도 바닥에서도 똑같다).
            Func<float, float, float, float> closet = (x, y, z) =>
                -Mathf.Max(Mathf.Abs(x - 41.5f) - 1.5f, Mathf.Max(Mathf.Abs(y - (F0 + 1.5f)) - 1.5f, Mathf.Abs(z - 32f) - 1.5f));
            SetSdf(RegionMin, RegionMax, closet);
            yield return Settle();

            var v = PlaceAtv(new Vector3(41.5f, F0, 32f), 90f);
            PutPlayer(new Vector3(41.5f, F0 + 0.02f, 32f), 90f);
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle, "벽장 안에서 못 탔다");
            Assert.IsFalse(Garage.TryFindDismountSpot(v, Player.radius, Player.standHeight, out _), "무대: 사방이 막혀 정상 하차 후보가 하나도 없어야 한다");

            Hud.HideBlocker();
            Interactor.HandleRideToggle();
            Vector3 spot = Player.transform.position;
            Debug.Log($"[검증] 벽장 하차: 탑승 {Player.IsRiding}, 자리 {spot:0.00} (차 발 {v.Foot:0.00}), 안내 \"{Hud.BlockerText}\", CC 켜짐 {PlayerCc.enabled}");
            Assert.IsFalse(Player.IsRiding, "내릴 자리가 없다고 거부했다 — 탑승 중엔 굴착 · 철거가 막혀 있어 갇힌다");
            Assert.IsFalse(v.IsRidden, "내렸는데 차량이 탔다고 믿는다");
            Assert.IsTrue(PlayerCc.enabled, "내렸는데 플레이어 CC 가 꺼져 있다");
            Assert.Less(Vector3.Distance(spot, v.Foot), 0.05f, "최후 수단 자리는 차 안(좌석)이다");
            Assert.AreEqual(VehicleYard.CrampedDismountNotice, Hud.BlockerText, "차 안에 내렸다고 알려야 한다");
            Assert.AreEqual(0f, v.Speed, 0.0001f);

            // 내린 뒤에는 탈출 수단이 다시 열린다: 철거 모드가 켜지고 (탑승 중엔 안 켜졌다) 차를 걷을 수 있다. 벽장 안이라 차와 겹쳐 서 있어도 된다 (플레이어는 차량을 통과한다).
            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.DemolitionMode, "내린 뒤에도 철거 모드가 안 켜진다");
            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Garage.CanRemove(K, out string why), $"내린 뒤 차를 걷을 수 없다 — {why}");

            // 다시 탈 수 있다 (차 안에 선 채 F)
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle, "차 안에 내린 뒤 다시 못 탄다");

            // 서쪽 벽에 폭 2 의 복도를 뚫는다 — 차는 동쪽(+x)을 보므로 "뒤" 후보가 복도 안이다. 이번엔 정상 자리에 내리고 최후 수단 안내는 없다.
            SetSdf(RegionMin, RegionMax, (x, y, z) =>
            {
                float corridor = -Mathf.Max(Mathf.Abs(z - 32f) - 1.0f, Mathf.Max(Mathf.Abs(y - (F0 + 1.2f)) - 1.2f, Mathf.Max(30f - x, x - 40.5f)));
                return Mathf.Max(closet(x, y, z), corridor);
            });
            yield return Settle();
            Hud.HideBlocker();
            Interactor.HandleRideToggle();
            AssertStandingSafe("벽장에서 복도를 뚫은 뒤", v);
            Assert.Less(Player.transform.position.x, 41.5f - 1.2f, "복도(서쪽) 안에 내려야 한다");
            Assert.AreNotEqual(VehicleYard.CrampedDismountNotice, Hud.BlockerText, "정상 자리에 내렸는데 좁다는 안내가 떴다");
        }

        [UnityTest]
        public IEnumerator F_수직_갱도_바닥의_차에서도_내려진다_후보가_전부_벽이어도_갇히지_않는다()
        {
            // 지름 3.1 의 수직 드릴 갱도 바닥 (반지름 1.55). ATV(발자국 0.85)의 하차 후보는 차 중심에서 1.5m — 플레이어 캡슐(반지름 0.33)이 벽에 걸리고, 바깥 한 겹(2.3m)은 벽 속이다.
            // 수직이라 후진으로도 못 나온다. 이 차는 지표에서 F 로 (수평 거리만 본다) 탈 수도 있어서 더 위험했다.
            const float cx = 41.5f, cz = 32f, shaftR = 1.55f;
            SetSdf(RegionMin, RegionMax, (x, y, z) => Mathf.Min(shaftR - Mathf.Sqrt((x - cx) * (x - cx) + (z - cz) * (z - cz)), y - F0));
            yield return Settle();

            var v = PlaceAtv(new Vector3(cx, F0, cz), 90f);
            PutPlayer(new Vector3(cx, F0 + 0.02f, cz), 90f);
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle, "수직 갱도 바닥에서 못 탔다");
            Assert.IsFalse(Garage.TryFindDismountSpot(v, Player.radius, Player.standHeight, out _), "무대: 수직 갱도에는 정상 하차 후보가 없어야 한다");

            Interactor.HandleRideToggle();
            Debug.Log($"[검증] 수직 갱도 바닥 하차: 탑승 {Player.IsRiding}, 자리 {Player.transform.position:0.00} (차 발 {v.Foot:0.00}), 안내 \"{Hud.BlockerText}\"");
            Assert.IsFalse(Player.IsRiding, "수직 갱도 바닥에서 못 내린다 — 소프트락");
            Assert.IsTrue(PlayerCc.enabled);
            Assert.Less(Vector3.Distance(Player.transform.position, v.Foot), 0.05f);
            Assert.AreEqual(VehicleYard.CrampedDismountNotice, Hud.BlockerText);

            // 내린 플레이어는 설 수 있고 (엎드림 아님 — 머리 위가 뚫려 있다) 굴착 · 철거 입력이 살아난다
            Player.Tick(Vector2.zero, false, false, false, Dt);
            Assert.IsFalse(Player.IsProne);
            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.DemolitionMode);
        }

        // ═══ 하차 후보 검사 — 검사마다 그 검사만 걸리는 무대 ═══
        //
        // TryDismountAt 은 후보마다 ① 지면 ② 플레이어 캡슐 ③ 시선 ④ 밀도(묻힘) ⑤ 설치물 칸 ⑥ 다른 차량 ⑦ 지면 법선을 본다. 시험 지형이 평지 · 경사 · 좁은 갱도뿐이면 ① 이 거의 모든 거부를 혼자 해내서
        // 나머지 검사를 하나씩 꺼도 스위트가 통과했다(변이 D2~D7). 여기서는 평지의 **오른쪽 후보 하나만** 검사 하나로 막고, 그 후보를 건너뛰고 **왼쪽**을 고르는지 본다.
        // 같은 무대에서 막기 전에는 오른쪽을 고른다는 것(대조군)까지 확인해서, 검사를 끄면 오른쪽을 고르게 되어 시험이 실패한다.

        const float DismountX = 41.5f, DismountZ = 32f;

        /// <summary>하차 시험의 평지 (바닥 y = F0). 차는 (41.5, F0, 32) 에서 +x 를 본다 — 오른쪽 후보는 (41.5, 30.5), 왼쪽은 (41.5, 33.5).</summary>
        IEnumerator FlatDismountStage()
        {
            SetSdf(RegionMin, RegionMax, (x, y, z) => y - F0);
            yield return Settle();
        }

        /// <summary>차체 앞(방향)에서 시계방향 angleDeg 인 첫 겹 후보 자리 (xz) — VehicleYard.TryFindDismountSpot 이 보는 그 자리다.</summary>
        Vector3 DismountCandidate(Vehicle v, float angleDeg)
        {
            float near = v.Footprint + Player.radius + 0.3f;
            return v.Foot + Quaternion.Euler(0f, v.transform.eulerAngles.y + angleDeg, 0f) * Vector3.forward * near;
        }

        void AssertDismountAt(string label, Vehicle v, Vector3 expected)
        {
            bool found = Garage.TryFindDismountSpot(v, Player.radius, Player.standHeight, out Vector3 foot);
            float off = Vector2.Distance(new Vector2(foot.x, foot.z), new Vector2(expected.x, expected.z));
            Debug.Log($"[검증] 하차 후보 검사 — {label}: {(found ? $"고른 자리 ({foot.x:0.00}, {foot.z:0.00})" : "자리 없음")}, 기대 ({expected.x:0.00}, {expected.z:0.00}), 차이 {off:0.000}m");
            Assert.IsTrue(found, $"{label}: 하차 자리를 하나도 못 찾았다");
            Assert.Less(off, 0.03f, $"{label}: 기대한 후보(xz {expected.x:0.00}, {expected.z:0.00})가 아니라 ({foot.x:0.00}, {foot.z:0.00}) 를 골랐다");
        }

        /// <summary>ATV 를 평지에 놓고 대조군을 본다: 아무것도 안 막았으면 첫 후보인 오른쪽을 고른다. (오른쪽, 왼쪽) 후보를 돌려준다.</summary>
        (Vehicle v, Vector3 right, Vector3 left) PlaceAtvForDismountChecks(string label, float centerZ = DismountZ)
        {
            var v = PlaceAtv(new Vector3(DismountX, F0, centerZ), 90f);
            Vector3 right = DismountCandidate(v, 90f), left = DismountCandidate(v, -90f);
            Assert.AreEqual(centerZ - 1.49f, right.z, 0.01f, "무대: 오른쪽 후보는 -z 쪽 1.49m다");
            Assert.AreEqual(centerZ + 1.49f, left.z, 0.01f, "무대: 왼쪽 후보는 +z 쪽 1.49m다");
            AssertDismountAt($"{label} 대조군(아무것도 안 막음)", v, right);
            return (v, right, left);
        }

        [UnityTest]
        public IEnumerator 하차_검사_1_지면_오른쪽_후보_밑이_깊은_구덩이면_그_후보를_건너뛰고_왼쪽에_내린다()
        {
            yield return FlatDismountStage();
            var (v, right, left) = PlaceAtvForDismountChecks("구덩이");

            // 오른쪽 후보 밑에 4m 구덩이 — 아래로 쏘는 레이(차 발 위 1.2m 에서 2.7m)가 바닥에 못 닿는다. 캡슐 · 시선 · 밀도는 멀쩡하다.
            const float pitDepth = 4f;
            SetSdf(RegionMin, RegionMax, (x, y, z) =>
            {
                float pit = Mathf.Min(Mathf.Min(0.9f - Mathf.Abs(x - DismountX), 0.8f - Mathf.Abs(z - 30.2f)), y - (F0 - pitDepth));
                return Mathf.Max(y - F0, pit);
            });
            yield return Settle();
            Assert.IsFalse(Physics.Raycast(new Vector3(right.x, v.Foot.y + 1.2f, right.z), Vector3.down, 2.7f, PhysicsLayers.VehicleMask(), QueryTriggerInteraction.Ignore),
                           "무대: 오른쪽 후보 밑에서 하차 레이가 지면을 맞히면 안 된다");
            AssertDismountAt("구덩이 위 오른쪽 후보", v, left);
        }

        [UnityTest]
        public IEnumerator 하차_검사_2_캡슐_오른쪽_후보_머리_위가_낮은_천장이면_캡슐이_겹쳐_건너뛰고_왼쪽에_내린다()
        {
            yield return FlatDismountStage();
            var (v, right, left) = PlaceAtvForDismountChecks("낮은 천장");

            // 오른쪽 후보 위 지면 + 1.6m 높이에 널빤지 (아래면 F0+1.6). 레이 시작점(+1.24)은 그 밑이고 시선(+0.9)도 밑이라 ① ③ 은 멀쩡하다. 플레이어 캡슐(윗면 ≈ +1.7)만 겹친다.
            // 몸 안 밀도 표본의 가장 높은 점(≈ +1.38)은 널빤지 밑이라 ④ 도 멀쩡하다.
            SetSdf(RegionMin, RegionMax, (x, y, z) =>
            {
                float slab = Mathf.Max(Mathf.Max(Mathf.Abs(x - 41.5f) - 0.7f, Mathf.Abs(z - 30.4f) - 0.6f), Mathf.Abs(y - (F0 + 2.3f)) - 0.7f);
                return Mathf.Min(y - F0, slab);
            });
            yield return Settle();

            Vector3 foot = new Vector3(right.x, F0 + 0.03f, right.z);
            float rr = Player.radius * 0.95f;
            Vector3 bottom = new Vector3(foot.x, F0 + rr + 0.04f, foot.z);
            Vector3 top = bottom + Vector3.up * (Player.standHeight - 2f * Player.radius);
            Assert.IsTrue(Physics.CheckCapsule(bottom, top, rr, PhysicsLayers.VehicleMask(), QueryTriggerInteraction.Ignore), "무대: 오른쪽 후보의 플레이어 캡슐이 널빤지와 겹쳐야 한다");
            Assert.IsTrue(Physics.Raycast(new Vector3(right.x, v.Foot.y + 1.2f, right.z), Vector3.down, 2.7f, PhysicsLayers.VehicleMask(), QueryTriggerInteraction.Ignore), "무대: 하차 레이는 바닥을 맞혀야 한다 (① 이 막으면 안 된다)");
            AssertDismountAt("낮은 천장 밑 오른쪽 후보", v, left);
        }

        [UnityTest]
        public IEnumerator 하차_검사_3_시선_차와_오른쪽_후보_사이에_얇은_벽이_있으면_건너뛰고_왼쪽에_내린다()
        {
            yield return FlatDismountStage();
            var (v, right, left) = PlaceAtvForDismountChecks("얇은 벽");

            // 차 발자국 가장자리와 후보 캡슐 사이의 틈에 두께 0.2m 판을 놓아 시선만 끊는다.
            // 지형(0.5m 격자 밀도)으로는 이렇게 얇은 벽을 못 만든다 — 표본 사이로 사라진다.
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                float wallZ = (v.Foot.z - v.Footprint + right.z + Player.radius) * 0.5f;
                wall.transform.position = new Vector3(DismountX, F0 + 1f, wallZ);
                wall.transform.localScale = new Vector3(3f, 2f, 0.2f);
                Physics.SyncTransforms();
                Assert.IsFalse(Physics.CheckCapsule(new Vector3(right.x, F0 + 0.37f, right.z), new Vector3(right.x, F0 + 1.37f, right.z), Player.radius * 0.95f, PhysicsLayers.VehicleMask(), QueryTriggerInteraction.Ignore),
                               "무대: 오른쪽 후보 캡슐이 벽과 겹치면 ② 가 막는다 — 틈이 있어야 한다");
                AssertDismountAt("얇은 벽 너머 오른쪽 후보", v, left);
            }
            finally { Object.Destroy(wall); }
            yield return null;
        }

        [UnityTest]
        public IEnumerator 하차_검사_4_밀도_콜라이더가_아직_안_바뀐_묻힌_자리는_건너뛰고_왼쪽에_내린다()
        {
            yield return FlatDismountStage();
            var (v, right, left) = PlaceAtvForDismountChecks("묻힘");

            // 방금 지형이 바뀐 상황: 밀도는 오른쪽 후보 둘레를 고체로 채웠지만 콜라이더(메쉬)는 한 프레임 늦어 아직 평지다 (Settle 안 부른다). ① ② ③ 은 낡은 평지를 보고 통과하고 밀도 보조 검사만 묻힘을 안다.
            SetSdf(new Vector3(40.4f, F0 - 1f, 29.4f), new Vector3(42.6f, F0 + 3f, 31.0f), (x, y, z) =>
            {
                float block = Mathf.Max(Mathf.Max(Mathf.Abs(x - 41.5f) - 0.9f, Mathf.Abs(z - 30.2f) - 0.7f), Mathf.Abs(y - (F0 + 1.2f)) - 1.7f);
                return Mathf.Min(y - F0, block);
            });
            // 콜라이더는 아직 낡았다 (메쉬 재생성 전): 후보 몸통 높이에서 블록 쪽으로 쏜 레이가 아무것도 못 맞힌다.
            Assert.IsFalse(Physics.Raycast(new Vector3(right.x, F0 + 0.9f, 29.0f), Vector3.forward, 2.0f, PhysicsLayers.VehicleMask(), QueryTriggerInteraction.Ignore), "무대: 콜라이더가 아직 안 바뀌어야 한다 (Settle 전)");
            Assert.GreaterOrEqual(World.Field.Sample(new Vector3(right.x, F0 + 0.9f, right.z)), 0.5f, "무대: 밀도는 오른쪽 후보 몸통을 고체로 봐야 한다");
            AssertDismountAt("밀도만 묻힌 오른쪽 후보", v, left);
            yield return Settle();   // 정리 — 콜라이더를 따라잡힌다
        }

        [UnityTest]
        public IEnumerator 하차_검사_5_설치물_오른쪽_후보가_설치물_칸이면_콜라이더가_없어도_건너뛰고_왼쪽에_내린다()
        {
            yield return FlatDismountStage();
            // 오른쪽 하차 칸은 ATV가 점유한 칸의 바깥이어야 상자를 놓을 수 있다.
            var (v, right, left) = PlaceAtvForDismountChecks("설치물", DismountZ + 0.1f);

            // 상자는 콜라이더가 없다 — 물리 질의(① ② ③)는 상자를 못 본다. 설치물 칸 점유 검사만 막는다.
            Inv.Add(ItemType.StorageBox, 1);
            var cell = new Vector3Int(Mathf.FloorToInt(right.x), (int)F0, Mathf.FloorToInt(right.z));
            Assert.IsNotNull(Yard.InstallBox(cell), $"무대: 오른쪽 후보 칸 {cell} 에 상자");
            Assert.IsTrue(Yard.HasObstacleAt(cell));
            AssertDismountAt("상자가 선 오른쪽 후보", v, left);
        }

        [UnityTest]
        public IEnumerator 하차_검사_6_다른_차량_오른쪽_후보가_다른_차의_발자국이면_건너뛰고_왼쪽에_내린다()
        {
            yield return FlatDismountStage();
            var (v, right, left) = PlaceAtvForDismountChecks("다른 차량");

            // 소형 트럭(레이어 10 이라 하차 질의 마스크에 안 잡힌다)을 후보 옆에 — 후보는 트럭 발자국(반지름 1.275) 밖이지만 플레이어 반지름 + 0.05 안으로 붙는다.
            Inv.Add(ItemType.SmallTruck, 1);   // 4단계: 트럭도 아이템이 있어 Install 이 인벤에서 한 개를 쓴다
            Assert.IsTrue(Garage.Install(VehicleKind.SmallTruck, new Vector3(DismountX, F0, 29.0f), 90f), "무대: 소형 트럭");
            var truck = Garage.Get(VehicleKind.SmallTruck);
            float gapToTruck = Vector2.Distance(new Vector2(right.x, right.z), new Vector2(truck.Foot.x, truck.Foot.z)) - truck.Footprint;
            Assert.Greater(gapToTruck, 0f, "무대: 후보가 트럭 발자국 안이면 안 된다 (물리 질의가 아니라 6번 검사만 걸려야 한다)");
            Assert.Less(gapToTruck, Player.radius + 0.05f);
            AssertDismountAt("트럭 곁 오른쪽 후보", v, left);
        }

        [UnityTest]
        public IEnumerator 하차_검사_7_지면_법선_오른쪽_후보가_50도_비탈이면_건너뛰고_왼쪽에_내린다()
        {
            yield return FlatDismountStage();
            var (v, right, left) = PlaceAtvForDismountChecks("가파른 비탈");

            // 차 발자국(z 31.15) 바로 앞에서 -z 쪽으로 50도 솟는 비탈 (법선 y ≈ 0.64 < 문턱 0.7). 수직 캡슐은 비탈 접선 위에 얹혀 지형과 안 겹치고(② 통과), 시선도 비탈 위로 지나며,
            // 몸 안 밀도 표본(오르막 쪽 0.245m, 발 위 0.35m)도 비탈 위 공기라 묻힘(④)도 아니다 — 법선 검사(≥ 0.7)만 막는다.
            // (60도로 하면 오르막 쪽 표본이 비탈 속에 들어가 ④ 가 대신 막는다 — 변이 D7 이 그렇게 살아남았다.)
            float tan = Mathf.Tan(50f * Mathf.Deg2Rad), cos = Mathf.Cos(50f * Mathf.Deg2Rad);
            SetSdf(RegionMin, RegionMax, (x, y, z) => Mathf.Min(y - F0, (y - F0 - tan * (31f - z)) * cos));
            yield return Settle();
            Assert.IsTrue(Physics.Raycast(new Vector3(right.x, v.Foot.y + 1.2f, right.z), Vector3.down, out var hit, 2.7f, PhysicsLayers.VehicleMask(), QueryTriggerInteraction.Ignore), "무대: 하차 레이가 비탈을 맞혀야 한다");
            Debug.Log($"[검증] 50도 비탈 후보의 지면 법선 y = {hit.normal.y:0.000} (문턱 {VehicleYard.DismountMinNormalY})");
            Assert.Less(hit.normal.y, VehicleYard.DismountMinNormalY, "무대: 비탈 법선이 문턱보다 가팔라야 한다");
            Assert.Greater(hit.normal.y, 0.55f, "무대: 너무 가파르면 몸 안 밀도 표본이 비탈에 묻혀 ④ 가 대신 막는다");
            AssertDismountAt("50도 비탈의 오른쪽 후보", v, left);
        }

        // ═══ 수레와 차량 ═══

        [UnityTest]
        public IEnumerator F_E_힌트는_수레와_차량_중_같은_대상을_고른다_조준이_우선_조준이_둘이면_가까운_쪽_없으면_범위_안_가까운_쪽()
        {
            yield return BuildRoom();
            var a = new Vector3Int(30, FloorY, 30);
            var b = new Vector3Int(31, FloorY, 30);
            Assert.IsTrue(Yard.Rails.Place(a, RailKind.Flat, Facing.East), "무대: 레일");
            Assert.IsTrue(Yard.Rails.Place(b, RailKind.Flat, Facing.East), "무대: 레일");
            Inv.Add(ItemType.Minecart, 1);
            Assert.IsTrue(Yard.InstallCart(a), "무대: 수레");
            Vector3 cartCenter = bootstrap.Cart.transform.position + Vector3.up * Minecart.BodyOffsetY;

            var sb = new StringBuilder("[검증] F·E 힌트 = 동작 (수레 vs 차량)\n");
            string Close()
            {
                if (Interactor.OpenVehicle != null || bootstrap.CartView.IsOpen) Interactor.HandleInteract();
                if (Player.IsRiding) Interactor.HandleRideToggle();
                return "";
            }

            // A. 차량이 더 가깝고 아무것도 겨누지 않음 → 차량
            var v = PlaceAtv(new Vector3(30.5f, FloorY, 36f), 90f);
            PutPlayer(new Vector3(30.5f, FloorY + 0.02f, 33f), 90f);
            Aim(new Vector3(40f, FloorY + 1f, 33f));
            string hintA = Interactor.InteractHint();
            Interactor.HandleInteract();
            bool eVehicleA = Interactor.OpenVehicle == v && !bootstrap.CartView.IsOpen;
            Close();
            Interactor.HandleRideToggle();
            bool fVehicleA = Player.IsRidingVehicle;
            Close();
            sb.AppendLine($"        A 차량 가까움·조준 없음: 힌트 \"{hintA}\" / E→차량 {eVehicleA} / F→차량 {fVehicleA}");
            Assert.AreEqual("[E] ATV   [F] 탑승", hintA);
            Assert.IsTrue(eVehicleA, "A: 힌트는 ATV 인데 E 가 다른 걸 열었다");
            Assert.IsTrue(fVehicleA, "A: 힌트는 ATV 인데 F 가 다른 걸 탔다");

            // B. 수레를 조준 (차량이 더 가까워도 조준한 쪽) → 수레
            PutPlayer(new Vector3(30.5f, FloorY + 0.02f, 33f), 90f);
            Aim(cartCenter);
            string hintB = Interactor.InteractHint();
            Interactor.HandleInteract();
            bool eCartB = bootstrap.CartView.IsOpen && Interactor.OpenVehicle == null;
            Close();
            Interactor.HandleRideToggle();
            bool fCartB = Player.IsRiding && !Player.IsRidingVehicle;
            Close();
            sb.AppendLine($"        B 수레 조준(차량이 더 가까움): 힌트 \"{hintB}\" / E→수레 {eCartB} / F→수레 {fCartB}");
            Assert.AreEqual("[E] 수레   [F] 탑승", hintB);
            Assert.IsTrue(eCartB, "B: 수레를 겨눴는데 E 가 수레를 안 열었다");
            Assert.IsTrue(fCartB, "B: 수레를 겨눴는데 F 가 수레를 안 탔다");

            // C. 한 시선 위에 둘이 다 있을 때 — 수레는 낮아(몸통 높이 0.34) 서서 쏘는 시선(눈높이 1.58)은 수레를 맞히는 각도로 내려가 차량을 지나치므로, 엎드려(눈높이 0.56) 거의 수평으로 쏜다
            //    C1. 수레(앞)·차량(뒤) → 가까운 수레.  C2. 차량(앞)·수레(뒤) → 가까운 차량.
            Garage.Remove(K); GiveAtvItem();
            PutPlayer(new Vector3(23f, FloorY + 0.02f, 25f), 90f);
            v = PlaceAtv(new Vector3(33.2f, FloorY, 30.5f), 90f);
            PutPlayer(new Vector3(28f, FloorY + 0.02f, 30.5f), 90f);
            Player.Tick(Vector2.zero, false, false, true, Dt);
            Assert.IsTrue(Player.IsProne, "무대: 엎드려야 한다");
            Aim(cartCenter);
            string hintC1 = Interactor.InteractHint();
            Interactor.HandleRideToggle();
            bool cartFirst = Player.IsRiding && !Player.IsRidingVehicle;
            Close();
            sb.AppendLine($"        C1 한 시선에 수레(앞)·차량(뒤): 힌트 \"{hintC1}\" / F→수레 {cartFirst}");
            Assert.AreEqual("[E] 수레   [F] 탑승", hintC1);
            Assert.IsTrue(cartFirst, "C1: 앞에 있는 수레가 아니라 뒤의 차량을 탔다");

            Garage.Remove(K); GiveAtvItem();
            PutPlayer(new Vector3(23f, FloorY + 0.02f, 25f), 90f);
            v = PlaceAtv(new Vector3(27.5f, FloorY, 30.5f), 90f);
            PutPlayer(new Vector3(25.5f, FloorY + 0.02f, 30.5f), 90f);
            Player.Tick(Vector2.zero, false, false, true, Dt);
            Aim(cartCenter);
            string hintC2 = Interactor.InteractHint();
            Interactor.HandleRideToggle();
            bool vehicleFirst = Player.IsRidingVehicle;
            Close();
            sb.AppendLine($"        C2 한 시선에 차량(앞)·수레(뒤): 힌트 \"{hintC2}\" / F→차량 {vehicleFirst}");
            Assert.AreEqual("[E] ATV   [F] 탑승", hintC2);
            Assert.IsTrue(vehicleFirst, "C2: 앞에 있는 차량이 아니라 뒤의 수레를 탔다");
            Debug.Log(sb.ToString());
        }

        // ═══ E 인벤 ═══

        [UnityTest]
        public IEnumerator E_탑승_중_E는_그_차량의_인벤을_열고_다시_E는_닫으며_탑승은_유지된다_운전_입력은_0으로_내린다()
        {
            var v = PlaceAtv(new Vector3(-30f, 0f, 46f), 90f);
            v.Inventory.Add(ItemType.CopperOre, 50);
            PutPlayer(new Vector3(-33f, 0.02f, 46f), 90f);
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle);

            Interactor.UpdateVehicleInput(Vector2.up);
            Steps(30);
            Assert.AreEqual(1f, v.Input.Move.y, "무대: 운전 입력이 들어 있어야 한다");

            Interactor.HandleInteract();
            Assert.IsTrue(bootstrap.MachineView.IsOpen, "탑승 중 E 가 인벤을 안 열었다");
            Assert.AreSame(v, Interactor.OpenVehicle, "열린 인벤이 탄 차량의 것이 아니다");
            Assert.AreEqual(default(Vector2), v.Input.Move, "인벤을 열기 직전 운전 입력을 0 으로 내려야 한다");
            Assert.IsTrue(Player.IsRiding && v.IsRidden, "인벤을 열었다고 탑승이 풀렸다");
            Assert.IsFalse(bootstrap.ShopView.IsOpen, "탑승 중엔 상점이 열리면 안 된다");

            Interactor.HandleInteract();
            Assert.IsFalse(bootstrap.MachineView.IsOpen, "다시 E 가 인벤을 안 닫았다");
            Assert.IsNull(Interactor.OpenVehicle);
            Assert.IsTrue(Player.IsRidingVehicle && v.IsRidden, "닫았다고 탑승이 풀렸다");

            // 열린 채 F: 내리면서 그 차량의 인벤 창도 닫힌다
            Interactor.HandleInteract();
            Assert.IsTrue(bootstrap.MachineView.IsOpen);
            Interactor.HandleRideToggle();
            Assert.IsFalse(Player.IsRiding, "인벤이 열려 있어도 F 로 내려져야 한다");
            Assert.IsFalse(bootstrap.MachineView.IsOpen, "내렸는데 차량 인벤 창이 남았다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator E_근처에서_차량_인벤을_열고_달리는_차량은_거부하며_힌트가_같은_말을_한다()
        {
            var v = PlaceAtv(new Vector3(-30f, 0f, 46f), 90f);
            PutPlayer(new Vector3(-33f, 0.02f, 46f), 90f);
            Aim(new Vector3(-40f, 0f, 52f));   // 차를 안 겨눈다 — 범위로만 고른다

            Assert.AreEqual("[E] ATV   [F] 탑승", Interactor.InteractHint());
            Interactor.HandleInteract();
            Assert.IsTrue(bootstrap.MachineView.IsOpen, "3m 안 E 가 인벤을 안 열었다");
            Assert.AreSame(v, Interactor.OpenVehicle);
            Interactor.HandleInteract();
            Assert.IsFalse(bootstrap.MachineView.IsOpen);

            // 달리는 중: E 거부 + 안내, 힌트는 [F] 탑승 뿐
            v.Input = Forward();
            Steps(10);
            v.Input = default;
            Assert.IsTrue(v.IsMoving, $"무대: 달리는 중이어야 한다 ({v.Speed:0.00} m/s)");
            Hud.HideBlocker();
            Interactor.HandleInteract();
            string hint = Interactor.InteractHint();
            Debug.Log($"[검증] E 달리는 차량({v.Speed:0.0} m/s): 안내 \"{Hud.BlockerText}\", 힌트 \"{hint}\", 인벤 열림 {bootstrap.MachineView.IsOpen}");
            Assert.IsFalse(bootstrap.MachineView.IsOpen, "달리는 차량 인벤이 열렸다");
            StringAssert.Contains("달리는 중", Hud.BlockerText);
            Assert.AreEqual("[F] 탑승", hint, "달리는 차량에 [E] 힌트가 떴다");

            // 3m 밖에서는 열리지 않는다
            Steps(60);
            PutPlayer(new Vector3(-24f, 0.02f, 52f), 90f);
            Aim(new Vector3(-20f, 0f, 55f));
            Interactor.HandleInteract();
            Assert.IsFalse(bootstrap.MachineView.IsOpen, "3m 밖인데 인벤이 열렸다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator E_상점_6m_안에서는_차량이_3m_안에_있어도_상점이_먼저이고_탑승_중에는_차량_인벤이다()
        {
            Vector3 door = Interactor.ShopDoor;
            PutPlayer(new Vector3(door.x + 12f, 0.02f, door.z + 12f), 90f);   // 시작 위치가 상점 문 앞이라 설치 자리와 겹친다 — 먼저 비킨다
            var v = PlaceAtv(new Vector3(door.x + 4f, 0f, door.z), 90f);
            PutPlayer(new Vector3(door.x + 2.5f, 0.02f, door.z), 90f);
            Aim(new Vector3(door.x + 8f, 0f, door.z + 4f));
            Assert.IsTrue(Interactor.NearShop, "무대: 상점 6m 안");
            Assert.IsTrue(v.InRange(Player.transform.position), "무대: 차량도 3m 안");

            Assert.AreEqual("[E] 상점", Interactor.InteractHint(), "상점 6m 안의 힌트는 상점이다");
            Interactor.HandleInteract();
            Assert.IsTrue(bootstrap.ShopView.IsOpen, "상점이 안 열렸다");
            Assert.IsNull(Interactor.OpenVehicle, "상점 6m 안인데 차량 인벤이 열렸다");
            Interactor.HandleInteract();
            Assert.IsFalse(bootstrap.ShopView.IsOpen);

            // 탑승 중이면 상점 6m 안이어도 E = 차량 인벤
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle);
            Interactor.HandleInteract();
            Assert.IsTrue(bootstrap.MachineView.IsOpen && Interactor.OpenVehicle == v, "탑승 중 E 는 차량 인벤이어야 한다");
            Assert.IsFalse(bootstrap.ShopView.IsOpen);
            yield return null;
        }

        // ═══ 탑승 중 차단 · 안내 · 입력 ═══

        [UnityTest]
        public IEnumerator 탑승_중에는_굴착_설치_철거가_막히고_안내는_WASD_운전이며_고스트가_사라진다()
        {
            var v = PlaceAtv(new Vector3(-30f, 0f, 46f), 90f);
            Inv.SetSlot(1, ItemType.StorageBox, 5);
            Hotbar.Select(1);
            PutPlayer(new Vector3(-33f, 0.02f, 46f), 90f);
            Aim(new Vector3(-36f, 0f, 49f));
            Interactor.UpdateGhost();
            Assert.IsTrue(Ghost.Visible, "무대: 타기 전에는 설치 고스트가 떠야 한다");

            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle);

            Interactor.HandlePlace();
            Assert.AreEqual(0, Yard.BoxCount, "탑승 중 Q 로 설치됐다");
            Assert.AreEqual(5, Inv.GetSlot(1).Count);
            Interactor.ToggleDemolitionMode();
            Assert.IsFalse(Interactor.DemolitionMode, "탑승 중 철거 모드가 켜졌다");
            Assert.IsTrue(bootstrap.Miner.InputLocked != null && bootstrap.Miner.InputLocked(), "탑승 중 굴착이 안 잠겼다");

            // 진짜 Update 경로: 안내 문구와 고스트
            Interactor.enabled = true;
            yield return null; yield return null;
            string hud = Hud.BlockerText;
            bool ghostShown = Ghost.Visible;
            Interactor.enabled = false;
            Debug.Log($"[검증] 탑승 중 안내 \"{hud}\" (보임 {Hud.BlockerVisible}), 고스트 보임 {ghostShown}, 굴착 잠금 {bootstrap.Miner.InputLocked()}, 상자 {Yard.BoxCount}");
            Assert.AreEqual(DriveHint, hud);
            Assert.IsFalse(ghostShown, "탑승 중인데 설치 고스트가 남았다");
        }

        [UnityTest]
        public IEnumerator 벽에_막히면_안내에_막혔다가_붙고_손을_떼면_사라진다_차는_벽을_뚫지_않는다()
        {
            // 상점 건물(x -74~-66, 진짜 콜라이더)을 향해 서쪽(yaw 270)으로 달린다
            Vector3 door = Interactor.ShopDoor;
            PutPlayer(new Vector3(door.x + 12f, 0.02f, door.z + 12f), 270f);   // 시작 위치가 상점 문 앞이라 설치 자리와 겹친다 — 먼저 비킨다
            var v = PlaceAtv(new Vector3(door.x + 4f, 0f, door.z), 270f);
            PutPlayer(new Vector3(door.x + 5.5f, 0.02f, door.z), 270f);
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle);
            Player.RestoreLook(270f, 0f);

            for (int i = 0; i < 200; i++) { Interactor.UpdateVehicleInput(Vector2.up); Garage.Step(Dt); }
            Assert.IsTrue(v.Blocked, $"건물에 박았는데 막힘 플래그가 안 섰다 (속도 {v.Speed:0.00}, x {v.Foot.x:0.00})");
            Assert.Greater(v.Foot.x, door.x + v.Footprint - 0.1f, "건물을 파고들었다");
            Assert.Less(v.Foot.x, door.x + v.Footprint + 0.5f, "무대: 건물 앞면까지 갔어야 한다");

            Interactor.enabled = true;
            yield return null;
            string blockedHint = Hud.BlockerText;
            Interactor.enabled = false;
            Debug.Log($"[검증] 막힘 안내: \"{blockedHint}\" (차 x {v.Foot.x:0.00}, 건물 앞면 {door.x:0.00}, 틈 {v.Foot.x - v.Footprint - door.x:0.000}m)");
            Assert.AreEqual(DriveHint + "   (막혔다)", blockedHint);

            // 손을 떼고(입력 0) 몇 프레임 지나면 막힘이 풀리고 안내가 평소 문구로 돌아온다
            for (int i = 0; i < 10; i++) { Interactor.UpdateVehicleInput(Vector2.zero); Garage.Step(Dt); }
            Assert.IsFalse(v.Blocked, "손을 뗐는데 막힘 플래그가 안 풀렸다");
            Interactor.enabled = true;
            yield return null;
            Interactor.enabled = false;
            Assert.AreEqual(DriveHint, Hud.BlockerText);
        }

        [UnityTest]
        public IEnumerator 트럭이_입구_설치물에_막히면_운전_HUD에_이름과_칸이_나온다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            bootstrap.Finances.Earn(30000);
            for (int stage = 2; stage <= EntranceStages.Last; stage++)
                Assert.IsTrue(bootstrap.Shop.TryBuyEntrance(out string reason), reason);
            yield return Settle();

            // 가장자리 차선의 상자도 트럭을 막는다.
            var cell = new Vector3Int(SurfaceWorld.TrenchEndX + 2, (int)EntranceStages.FloorY, SurfaceWorld.TrenchMinZ);
            Inv.Add(ItemType.StorageBox, 1);
            var box = Yard.InstallBox(cell);
            Assert.IsNotNull(box);
            Inv.Add(ItemDatabase.ItemOf(kind), 1);
            float z = EntranceStages.CenterZ;
            Assert.IsTrue(Garage.Install(kind, new Vector3(-4f, 0f, z), 90f));
            var truck = Garage.Get(kind);
            PutPlayer(new Vector3(-6f, 0.02f, z), 90f);
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle);
            Player.RestoreLook(90f, 0f);
            for (int i = 0; i < 600; i++)
            {
                Interactor.UpdateVehicleInput(Vector2.up);
                Garage.Step(Dt);
            }
            Assert.IsTrue(truck.Blocked);
            Assert.AreEqual(cell, truck.Motor.BlockingInstallCell);

            Interactor.enabled = true;
            yield return null;
            Interactor.enabled = false;
            string expected = $"{DriveHint}   입구 {cell} 상자가 막고 있다";
            Assert.AreEqual(expected, Hud.BlockerText);
            Debug.Log($"[검증] {truck.DisplayName} 입구 막힘 HUD: {Hud.BlockerText} ({truck.Foot:0.00})");

            Assert.IsTrue(Yard.RemoveBox(box));
            for (int i = 0; i < 160 && truck.Foot.x < 17f; i++)
            {
                Interactor.UpdateVehicleInput(Vector2.up);
                Garage.Step(Dt);
            }
            Assert.GreaterOrEqual(truck.Foot.x, 17f);
            Assert.IsFalse(truck.Blocked);
            Interactor.enabled = true;
            yield return null;
            Interactor.enabled = false;
            Assert.AreEqual(DriveHint, Hud.BlockerText);
        }

        [UnityTest]
        public IEnumerator 모달이_열리면_운전_입력은_0이고_차는_마찰로_서서히_선다_Update_경로도_같다()
        {
            var v = PlaceAtv(new Vector3(-30f, 0f, 46f), 90f);
            PutPlayer(new Vector3(-33f, 0.02f, 46f), 90f);
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle);
            Player.RestoreLook(90f, 0f);

            for (int i = 0; i < 90; i++) { Interactor.UpdateVehicleInput(Vector2.up); Garage.Step(Dt); }
            float cruise = v.Speed;
            Assert.Greater(cruise, 10f);
            Assert.AreEqual(1f, v.Input.Move.y);

            // 상점 모달이 열렸다 — 같은 입력을 줘도 0 이다
            Interactor.SetShopOpen(true);
            Assert.IsTrue(Interactor.ModalOpen, "무대: 모달");
            Interactor.UpdateVehicleInput(Vector2.up);
            Assert.AreEqual(default(Vector2), v.Input.Move, "모달 중에 운전 입력이 살아 있다");

            float previous = v.Speed;
            bool monotonic = true;
            int framesToStop = -1;
            for (int i = 1; i <= 150; i++)
            {
                Interactor.UpdateVehicleInput(Vector2.up);
                Garage.Step(Dt);
                if (v.Speed > previous + 0.0001f) monotonic = false;
                previous = v.Speed;
                if (framesToStop < 0 && v.Speed < 0.01f) framesToStop = i;
            }
            Debug.Log($"[검증] 모달 중 감속: 순항 {cruise:0.0} m/s → {framesToStop}프레임({framesToStop * Dt:0.00}초) 뒤 정지, 단조 감소 {monotonic}, 마찰 6 m/s² 기대 {cruise / 6f:0.00}초");
            Assert.IsTrue(monotonic, "모달 중 속도가 다시 올랐다");
            Assert.Greater(framesToStop, 0, "모달 중에 차가 안 선다");
            Assert.Greater(framesToStop * Dt, 1f, "서서히 서야 한다 (즉시 정지 아님)");
            Assert.Less(framesToStop * Dt, cruise / 6f + 0.4f);

            // Update 경로: 모달을 열어 둔 채 Interactor 를 켜면 Update 가 입력을 0 으로 쓴다
            v.Input = new VehicleInput { Move = Vector2.up, RouteBearingDeg = 90f };
            Interactor.enabled = true;
            yield return null;
            Interactor.enabled = false;
            Assert.AreEqual(default(Vector2), v.Input.Move, "Update 경로가 모달 중 입력을 안 비웠다");

            Interactor.SetShopOpen(false);
            Interactor.UpdateVehicleInput(Vector2.up);
            Assert.AreEqual(1f, v.Input.Move.y, "모달을 닫으면 입력이 돌아와야 한다");
        }

        [UnityTest]
        public IEnumerator 전후진과_조향은_독립이고_자유시점은_차량_방향을_바꾸지_않는다()
        {
            var v = PlaceAtv(new Vector3(-30f, 0f, 46f), 90f);
            PutPlayer(new Vector3(-33f, 0.02f, 46f), 90f);
            Inv.SetSlot(8, ItemType.Flattener, 1);
            Hotbar.Select(8);
            Interactor.HandleRideToggle();
            var cam = bootstrap.PlayerCamera.transform;
            float initialHeading = v.HeadingDeg;
            Player.UpdateVehicleLook(false, new Vector2(900f, -100f));
            Garage.Step(Dt);
            Assert.AreEqual(initialHeading, cam.eulerAngles.y, 0.01f, "우클릭을 떼면 마우스 회전을 적용하지 않는다");

            Player.UpdateVehicleLook(true, new Vector2(900f, -100f));
            int beforeFlatten = Interactor.flattenedCells;
            Interactor.HandleFlatten();
            Interactor.HandleContinuousFlatten();
            Assert.AreEqual(beforeFlatten, Interactor.flattenedCells);
            Assert.AreEqual(8, Hotbar.SelectedIndex);
            Interactor.UpdateVehicleInput(Vector2.up);
            for (int i = 0; i < 30; i++) Garage.Step(Dt);
            float freeYaw = cam.eulerAngles.y;
            Assert.AreEqual(90f, Mathf.DeltaAngle(initialHeading, freeYaw), 0.01f, "우클릭 홀드로 카메라가 회전한다");
            Assert.AreEqual(initialHeading, v.HeadingDeg, 0.01f, "자유시점 중 W는 차체 방향으로 전진한다");

            var forwardAndRight = new Vector2(1f, 1f);
            Interactor.UpdateVehicleInput(forwardAndRight);
            Assert.AreEqual(forwardAndRight, v.Input.Move);
            Assert.IsNull(v.Input.RouteBearingDeg);
            for (int i = 0; i < 12; i++) Garage.Step(Dt);
            float steer = Mathf.DeltaAngle(initialHeading, v.HeadingDeg);
            Assert.Greater(steer, 10f, "차량이 D로 우회전한다");
            Assert.AreEqual(freeYaw, cam.eulerAngles.y, 0.01f, "홀드 중 카메라 방위는 차체 회전과 독립이다");

            Player.UpdateVehicleLook(false, Vector2.zero);
            Interactor.UpdateVehicleInput(new Vector2(0f, -1f));
            Assert.AreEqual(-1f, v.Input.Move.y);
            Garage.Step(Dt);
            float releaseError = Mathf.Abs(Mathf.DeltaAngle(v.HeadingDeg, cam.eulerAngles.y));
            Assert.That(releaseError, Is.InRange(1f, Mathf.Abs(Mathf.DeltaAngle(v.HeadingDeg, freeYaw)) - 1f), "우클릭 해제 직후 카메라가 부드럽게 복귀한다");
            v.Halt();
            Steps(60);
            Assert.AreEqual(0f, Mathf.DeltaAngle(v.HeadingDeg, cam.eulerAngles.y), 0.2f, "카메라가 차량 방향에 수렴한다");
            Debug.Log($"[검증] 자유시점 {freeYaw:0.0}°, W 전진 방위 {initialHeading:0.0}°, D 조향 {steer:0.0}°, 해제 첫 프레임 방향 차이 {releaseError:0.0}°, 1초 후 {cam.eulerAngles.y:0.0}°");
            Interactor.UpdateVehicleInput(Vector2.zero);
            Assert.AreEqual(default(Vector2), v.Input.Move);

            // 타고 있지 않으면 아무 일도 안 한다
            Interactor.HandleRideToggle();
            var parked = Atv;
            parked.Input = default;
            Interactor.UpdateVehicleInput(Vector2.up);
            Assert.AreEqual(default(Vector2), parked.Input.Move, "내린 차에 운전 입력이 들어갔다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 차량_카메라가_선회에_늦게_따라가고_순간이동하면_즉시_재정렬한다()
        {
            var v = PlaceAtv(new Vector3(-30f, 0f, 46f), 90f);
            PutPlayer(new Vector3(-33f, 0.02f, 46f), 90f);
            Interactor.HandleRideToggle();
            var cam = bootstrap.PlayerCamera.transform;
            Vector3 offset = cam.position - v.Foot;

            Player.OnVehicleMoved(v.Foot, 150f, 0.16f, 6f);
            float yawAfterTurn = cam.eulerAngles.y;
            Assert.That(yawAfterTurn, Is.InRange(134f, 135f));
            float cameraRoll = Vector3.SignedAngle(Vector3.ProjectOnPlane(Vector3.up, cam.forward), cam.up, cam.forward);
            Assert.That(cameraRoll, Is.InRange(0.63f, 0.70f), "표시 롤 6°의 일부만 감쇠되어 전달된다");
            Player.UpdateVehicleLook(true, new Vector2(300f, 0f));
            float immediateOrbit = Mathf.DeltaAngle(yawAfterTurn, cam.eulerAngles.y);
            Assert.AreEqual(30f, immediateOrbit, 0.01f, "차량 틱을 더 돌리기 전에 마우스가 반영된다");
            Assert.AreEqual(0f, Mathf.DeltaAngle(0f, cam.eulerAngles.z), 0.01f, "자유시점은 수평");
            Player.UpdateVehicleLook(false, Vector2.zero);

            Vector3 relocated = v.Foot + Vector3.right * 10f;
            Player.OnVehicleMoved(relocated, 90f, Dt);
            Assert.AreEqual(90f, cam.eulerAngles.y, 0.01f);
            Assert.Less((cam.position - relocated - offset).magnitude, 0.01f);
            Debug.Log($"[Turn 3] 90→150° turn: after 0.16s camera yaw {yawAfterTurn:0.0}°, body roll 6° → camera {cameraRoll:0.00}°, immediate mouse {immediateOrbit:0.0}°, relocation yaw {cam.eulerAngles.y:0.0}°");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 정차_조향은_차량을_움직이지_않고_후진_조향은_반대로_돈다()
        {
            var v = PlaceAtv(new Vector3(-30f, 0f, 46f), 90f);
            PutPlayer(new Vector3(-33f, 0.02f, 46f), 90f);
            Interactor.HandleRideToggle();

            Interactor.UpdateVehicleInput(Vector2.right);
            Steps(30);
            Assert.AreEqual(0f, v.Speed, 0.01f);
            Assert.AreEqual(90f, v.HeadingDeg, 0.01f);

            Interactor.UpdateVehicleInput(new Vector2(1f, -1f));
            Steps(20);
            Assert.Less(v.Speed, -1f);
            Assert.Less(Mathf.DeltaAngle(90f, v.HeadingDeg), -10f);
            Assert.Less(v.Foot.x, -30f);
            Debug.Log($"[검증] S+D 후진 20프레임: 속도 {v.Speed:0.00}m/s, 차체 방위 {v.HeadingDeg:0.0}°");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 탑승하면_광부가_보이고_앞바퀴는_조향하며_이동한_방향으로_네_바퀴가_구른다()
        {
            var v = PlaceAtv(new Vector3(-30f, 0f, 46f), 90f);
            PutPlayer(new Vector3(-33f, 0.02f, 46f), 90f);
            var body = v.transform.Find("Body");
            var driver = body.Find("Driver");
            var front = body.Find("WheelFrontLeftPivot");
            var rear = body.Find("WheelRearLeftPivot");
            Assert.IsFalse(driver.gameObject.activeSelf);

            Interactor.HandleRideToggle();
            Assert.IsTrue(driver.gameObject.activeInHierarchy);
            Assert.IsNotNull(driver.GetComponentInChildren<MeshRenderer>());
            Assert.IsEmpty(driver.GetComponentsInChildren<Collider>(true));

            Interactor.UpdateVehicleInput(Vector2.right);
            Steps(25);
            float steer = Mathf.DeltaAngle(0f, front.localEulerAngles.y);
            Assert.That(steer, Is.InRange(22f, 26.01f));
            Assert.AreEqual(0f, Mathf.DeltaAngle(0f, rear.localEulerAngles.y), 0.01f);
            Assert.AreEqual(90f, v.HeadingDeg, 0.01f);

            Interactor.UpdateVehicleInput(Vector2.up);
            Steps(12);
            float forwardRoll = Mathf.DeltaAngle(0f, rear.localEulerAngles.x);
            Assert.Greater(forwardRoll, 5f);
            Assert.Greater(Mathf.Abs(Mathf.DeltaAngle(0f, front.localEulerAngles.x)), 5f);

            v.Halt();
            Interactor.UpdateVehicleInput(Vector2.down);
            Steps(12);
            float reverseRoll = Mathf.DeltaAngle(forwardRoll, rear.localEulerAngles.x);
            Assert.Less(reverseRoll, -5f);

            Interactor.HandleRideToggle();
            Assert.IsFalse(driver.gameObject.activeSelf);
            Debug.Log($"[검증] 운전자 탑승 표시, 앞바퀴 조향 {steer:0.0}°, 뒷바퀴 전진 굴림 {forwardRoll:0.0}° / 후진 {reverseRoll:0.0}°");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 운전자는_같은_사람_크기로_앉고_카메라는_차종별_얼굴_높이에_놓인다(
            [Values(VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            Inv.Add(ItemDatabase.ItemOf(kind), 1);
            Assert.IsTrue(Garage.Install(kind, new Vector3(-30f, 0f, 46f), 90f));
            Steps(40);
            var v = Garage.Get(kind);
            var driver = v.transform.Find("Body/Driver");
            Assert.IsNotNull(driver);
            var seat = v.transform.InverseTransformPoint(driver.position);
            Assert.Less(Vector3.Distance(VehicleSpec.DriverSeat(kind), seat), 0.01f);

            var bounds = driver.GetComponentInChildren<MeshRenderer>(true).bounds;
            // 헬멧 포함 포즈 높이 0.951m, 발목·무릎·엉덩이·맨정수리를 펴서 잰 원본 신장 1.281m.
            float standingHeight = bounds.size.y * (1.281f / 0.951f);
            Assert.That(standingHeight, Is.InRange(1.75f, 1.80f));
            float helmet = bounds.max.y - v.Foot.y;
            Vector3 eye = v.transform.InverseTransformPoint(v.DriverEye);
            Assert.AreEqual(0.876f, helmet - seat.y, 0.015f, "앉은 엉덩이부터 헬멧 끝까지의 높이");
            Assert.AreEqual(0.207f, helmet - eye.y, 0.015f, "카메라 눈은 헬멧 끝보다 한 얼굴 위쪽 반 길이 아래다");
            Assert.AreEqual(0.383f, eye.z - seat.z, 0.015f, "앉은 자세에서 눈은 엉덩이보다 앞에 있다");

            if (kind != VehicleKind.Atv)
            {
                var chassis = v.transform.Find("Body/Model/Chassis").GetComponentInChildren<MeshRenderer>();
                Assert.Less(bounds.max.y, chassis.bounds.max.y - 0.04f, "운전자의 헬멧이 운전석 지붕 아래에 있다");
            }

            PutPlayer(new Vector3(-33f, 0.02f, 46f), 90f);
            Garage.SetCameraDistance(kind, VehicleSpec.CameraDistances(kind).Min, firstPerson: true);
            Interactor.HandleRideToggle();
            Assert.IsTrue(v.IsRidden);
            Assert.IsFalse(driver.gameObject.activeInHierarchy);
            Assert.Less(Vector3.Distance(v.DriverEye, bootstrap.PlayerCamera.transform.position), 0.02f);
            Debug.Log($"[운전자 실측] {kind}: 서 있는 키 환산 {standingHeight:F3}m, 앉은 모델 높이 {bounds.size.y:F3}m, 차량 발→헬멧 {helmet:F3}m, 차량 발→눈 {eye.y:F3}m");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 탑승_휠은_카메라_거리를_부드럽게_바꾸고_하차_휠은_핫바를_고른다()
        {
            var v = PlaceAtv(new Vector3(-30f, 0f, 46f), 90f);
            PutPlayer(new Vector3(-33f, 0.02f, 46f), 90f);
            Hotbar.Restore(4);
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle);
            var cam = bootstrap.PlayerCamera.transform;
            var limits = VehicleSpec.CameraDistances(K);
            var body = v.transform.Find("Body");
            var driver = body.Find("Driver");
            float Distance() => Vector3.Distance(cam.position, v.Foot + Vector3.up * v.EyeHeight);
            Assert.AreEqual(limits.Default, Distance(), 0.02f);
            Assert.IsTrue(driver.gameObject.activeInHierarchy);

            var settings = InputSystem.settings;
            var previousBackground = settings.backgroundBehavior;
            var previousEditorInput = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var mouse = InputSystem.AddDevice<Mouse>();
            mouse.MakeCurrent();
            Interactor.enabled = true;
            try
            {
                void Scroll(float y) => InputSystem.QueueStateEvent(mouse, new MouseState { scroll = new Vector2(0f, y) });
                Scroll(120f);
                yield return null;
                Assert.AreEqual(limits.Default - VehicleSpec.CameraWheelStep, Garage.CameraDistance(K));
                Garage.Step(Dt);
                Assert.That(Distance(), Is.InRange(limits.Default - VehicleSpec.CameraWheelStep + 0.01f, limits.Default - 0.01f));
                for (int i = 0; i < 7; i++)
                {
                    Scroll(120f);
                    yield return null;
                }
                Assert.AreEqual(limits.Min, Garage.CameraDistance(K));
                Assert.IsTrue(Garage.CameraFirstPerson(K));
                Assert.IsFalse(driver.gameObject.activeInHierarchy, "운전석 시점으로 들어갈 때 운전자를 숨긴다");
                Assert.IsNotEmpty(body.GetComponentsInChildren<Renderer>(), "차체 렌더는 남긴다");
                Assert.Greater(Vector3.Distance(cam.position, v.DriverEye), 0.1f, "운전석으로 즉시 뛰지 않는다");
                Steps(90);
                Assert.Less(Vector3.Distance(cam.position, v.DriverEye), 0.02f);

                float heading = cam.eulerAngles.y;
                Player.UpdateVehicleLook(true, new Vector2(300f, -120f));
                Assert.AreEqual(30f, Mathf.DeltaAngle(heading, cam.eulerAngles.y), 0.01f);
                Assert.Less(Vector3.Distance(cam.position, v.DriverEye), 0.02f, "1인칭 자유시점은 운전석에서 움직이지 않는다");
                Player.UpdateVehicleLook(false, Vector2.zero);
                Garage.Step(Dt);
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(v.HeadingDeg, cam.eulerAngles.y)), Is.InRange(1f, 29f));
                Steps(90);
                Assert.AreEqual(0f, Mathf.DeltaAngle(v.HeadingDeg, cam.eulerAngles.y), 0.2f);

                Scroll(-120f);
                yield return null;
                Assert.IsFalse(Garage.CameraFirstPerson(K));
                Assert.AreEqual(limits.Min + VehicleSpec.CameraWheelStep, Garage.CameraDistance(K));
                Steps(90);
                Assert.IsTrue(driver.gameObject.activeInHierarchy, "3인칭으로 나오면 운전자 렌더가 돌아온다");
                Assert.AreEqual(limits.Min + VehicleSpec.CameraWheelStep, Distance(), 0.02f);
                for (int i = 0; i < 12; i++)
                {
                    Scroll(-120f);
                    yield return null;
                }
                Steps(90);
                Assert.AreEqual(limits.Max, Garage.CameraDistance(K));
                Assert.AreEqual(limits.Max, Distance(), 0.02f);
                Assert.AreEqual(4, Hotbar.SelectedIndex);
                Interactor.HandleRideToggle();
                Assert.IsFalse(Player.IsRidingVehicle);
                Scroll(120f);
                yield return null;
                Assert.AreEqual(3, Hotbar.SelectedIndex);
                Assert.AreEqual(limits.Max, Garage.CameraDistance(K));
                Debug.Log($"[차량 카메라] ATV 기본 {limits.Default:0.0}m / {limits.Min:0.0}m에서 운전석·자유시점 / 3인칭 복귀·최대 {limits.Max:0.0}m, 하차 후 핫바 4→3");
            }
            finally
            {
                Interactor.enabled = false;
                InputSystem.RemoveDevice(mouse);
                settings.backgroundBehavior = previousBackground;
                settings.editorInputBehaviorInPlayMode = previousEditorInput;
            }
        }

        [UnityTest]
        public IEnumerator 차량과_카메라_사이의_벽은_3인칭_카메라_거리를_줄인다()
        {
            var v = PlaceAtv(new Vector3(-30f, 0f, 46f), 90f);
            PutPlayer(new Vector3(-33f, 0.02f, 46f), 90f);
            Interactor.HandleRideToggle();
            var cam = bootstrap.PlayerCamera.transform;
            Vector3 target = v.Foot + Vector3.up * v.EyeHeight;
            float originalDistance = Vector3.Distance(cam.position, target);

            var wall = new GameObject("Camera obstruction");
            wall.transform.SetParent(bootstrap.transform);
            wall.transform.position = Vector3.Lerp(target, cam.position, 0.5f);
            wall.AddComponent<BoxCollider>().size = new Vector3(0.2f, 1f, 1f);
            Physics.SyncTransforms();
            Garage.Step(Dt);

            float clippedDistance = Vector3.Distance(cam.position, target);
            Assert.Greater(originalDistance, 4f);
            Assert.That(clippedDistance, Is.InRange(1.5f, 2.2f));
            Assert.Greater(cam.position.x, wall.transform.position.x);
            wall.SetActive(false);
            Physics.SyncTransforms();
            Garage.Step(Dt);
            float firstClearDistance = Vector3.Distance(cam.position, v.Foot + Vector3.up * v.EyeHeight);
            Assert.That(firstClearDistance - clippedDistance, Is.InRange(0.19f, 0.21f));
            wall.SetActive(true);
            Physics.SyncTransforms();
            Garage.Step(Dt);
            Assert.AreEqual(clippedDistance, Vector3.Distance(cam.position, target), 0.02f, "벽이 다시 생기면 즉시 안으로 당긴다");
            var settings = InputSystem.settings;
            var previousBackground = settings.backgroundBehavior;
            var previousEditorInput = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var mouse = InputSystem.AddDevice<Mouse>();
            mouse.MakeCurrent();
            Interactor.enabled = true;
            try
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { scroll = new Vector2(0f, -120f) });
                yield return null;
                float chosen = VehicleSpec.CameraDistances(K).Default + VehicleSpec.CameraWheelStep;
                Assert.AreEqual(chosen, Garage.CameraDistance(K));
                Garage.Step(Dt);
                Assert.AreEqual(clippedDistance, Vector3.Distance(cam.position, target), 0.02f);
                wall.SetActive(false);
                Physics.SyncTransforms();
                Steps(90);
                Assert.AreEqual(chosen, Vector3.Distance(cam.position, target), 0.02f);
                Debug.Log($"[차량 카메라] 벽 {originalDistance:0.00}m → {clippedDistance:0.00}m, 해제 첫 프레임 +{firstClearDistance - clippedDistance:0.00}m, 선택 거리 {Vector3.Distance(cam.position, target):0.00}m 복귀");
            }
            finally
            {
                Interactor.enabled = false;
                InputSystem.RemoveDevice(mouse);
                settings.backgroundBehavior = previousBackground;
                settings.editorInputBehaviorInPlayMode = previousEditorInput;
            }
        }

        [UnityTest]
        public IEnumerator 좁은_경사_천장을_따라갈_때_카메라는_천장과_거리를_유지한다()
        {
            const float slopeDeg = 20f;
            var v = PlaceAtv(new Vector3(-40f, 0f, 46f), 90f);
            PutPlayer(new Vector3(-43f, 0.02f, 46f), 90f);
            Interactor.HandleRideToggle();
            var cam = bootstrap.PlayerCamera.transform;
            var roof = new GameObject("Camera slope ceiling");
            roof.transform.SetParent(bootstrap.transform);
            roof.transform.SetPositionAndRotation(new Vector3(-40f, 3f, 46f), Quaternion.AngleAxis(slopeDeg, Vector3.forward));
            var roofCollider = roof.AddComponent<BoxCollider>();
            roofCollider.size = new Vector3(24f, 0.2f, 2.5f);
            Physics.SyncTransforms();

            Vector3 start = v.Foot;
            Player.OnVehicleMoved(start, 90f, Dt);
            Vector3 previous = cam.position;
            float maxStep = 0f, minimumClearance = float.PositiveInfinity;
            float slope = Mathf.Tan(slopeDeg * Mathf.Deg2Rad);
            for (int frame = 1; frame <= 60; frame++)
            {
                float run = 0.1f * frame;
                Vector3 foot = start + new Vector3(run, run * slope, 0f);
                Player.OnVehicleMoved(foot, 90f + 8f * Mathf.Sin(frame * 0.06f), Dt, 4f);
                maxStep = Mathf.Max(maxStep, Vector3.Distance(previous, cam.position));
                minimumClearance = Mathf.Min(minimumClearance,
                    Vector3.Distance(cam.position, roofCollider.ClosestPoint(cam.position)));
                Assert.Less(Vector3.Distance(cam.position, foot + Vector3.up * v.EyeHeight), 2.5f, "경사 천장 아래에서 거리를 줄인다");
                previous = cam.position;
            }
            Assert.Greater(minimumClearance, 0.17f, "카메라 구의 바깥도 천장과 겹치지 않는다");
            Assert.Less(maxStep, 0.25f, "경사 천장을 따라갈 때 카메라가 한 프레임에 튀지 않는다");
            Debug.Log($"[Turn 3] 20° ceiling: minimum camera clearance {minimumClearance:0.000}m, max frame step {maxStep:0.000}m at vehicle step 0.106m");
            yield return null;
        }

        // ═══ 탑승 고착 방지 · 세이브 ═══

        [UnityTest]
        public IEnumerator 탄_차량이_사라지면_탑승이_고착되지_않는다_야드_정리_비활성화_F_모두()
        {
            var v = PlaceAtv(new Vector3(-30f, 0f, 46f), 90f);
            PutPlayer(new Vector3(-33f, 0.02f, 46f), 90f);

            // 1) 야드 정리(세이브 불러오기가 하는 일): RiderReleased 가 플레이어를 일으켜 세운다
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle);
            Garage.Clear();
            Assert.IsFalse(Player.IsRiding, "야드를 치웠는데 플레이어가 차에 탄 채다");
            Assert.IsTrue(PlayerCc.enabled, "야드를 치웠는데 플레이어 CC 가 꺼진 채다");
            Assert.IsFalse(Garage.IsPlaced(K));

            // 2) 차량 오브젝트가 꺼졌다(낙하·철거 같은 경로) — 안전장치가 푼다
            PutPlayer(new Vector3(-24f, 0.02f, 52f), 90f);   // 풀린 플레이어는 좌석(옛 차 자리)에 남아 있다 — 새 차 자리에서 비킨다
            v = PlaceAtv(new Vector3(-30f, 0f, 46f), 90f);
            PutPlayer(new Vector3(-33f, 0.02f, 46f), 90f);
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle);
            v.gameObject.SetActive(false);
            Assert.IsTrue(Interactor.EnsureRideConsistent(), "차량이 사라졌는데 안전장치가 안 풀었다");
            Assert.IsFalse(Player.IsRiding);
            Assert.IsTrue(PlayerCc.enabled);
            Assert.IsFalse(Interactor.EnsureRideConsistent(), "정상 상태에서 안전장치가 일했다");

            // 3) F 를 눌러도 푼다
            v.gameObject.SetActive(true);
            PutPlayer(new Vector3(-33f, 0.02f, 46f), 90f);
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle);
            v.gameObject.SetActive(false);
            Interactor.HandleRideToggle();
            Assert.IsFalse(Player.IsRiding, "차량이 사라진 뒤 F 가 탑승을 못 풀었다");
            Assert.IsTrue(PlayerCc.enabled);

            // 4) 진짜 Update 경로
            v.gameObject.SetActive(true);
            PutPlayer(new Vector3(-33f, 0.02f, 46f), 90f);
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle);
            v.gameObject.SetActive(false);
            Interactor.enabled = true;
            yield return null;
            Interactor.enabled = false;
            Assert.IsFalse(Player.IsRiding, "Update 가 고착을 안 풀었다");
            Assert.IsTrue(PlayerCc.enabled);
        }

        [UnityTest]
        public IEnumerator 탑승_중_저장은_하차_자리를_적고_불러오면_차는_저장_자리에_내린_채_플레이어는_안전한_자리에_선다()
        {
            var v = PlaceAtv(new Vector3(-40f, 0f, 40.5f), 135f);
            v.Inventory.Add(ItemType.CopperOre, 123);
            PutPlayer(new Vector3(-42.5f, 0.02f, 40.5f), 90f);
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle);
            Vector3 savedFoot = v.Foot;
            float savedHeading = v.HeadingDeg;
            Vector3 seat = Player.transform.position;

            var report = SaveSystem.Save(World, Player.transform, Player, Inv, bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                         savePath, bootstrap.Cart, Yard, Hotbar, Garage);
            Assert.IsTrue(report.Ok);
            var file = JsonUtility.FromJson<SaveFile>(File.ReadAllText(savePath));
            var savedSpot = new Vector3(file.player.posX, file.player.posY, file.player.posZ);
            float away = Mathf.Sqrt((savedSpot.x - savedFoot.x) * (savedSpot.x - savedFoot.x) + (savedSpot.z - savedFoot.z) * (savedSpot.z - savedFoot.z));
            Debug.Log($"[검증] 탑승 중 저장: 좌석 {seat:0.00} → 저장된 플레이어 위치 {savedSpot:0.00} (차 발 {savedFoot:0.00}, 수평 거리 {away:0.00}m ≥ {v.Footprint + Player.radius:0.00})");
            Assert.Greater(away, v.Footprint + Player.radius - 0.01f, "저장된 플레이어 위치가 차체 안(좌석)이다");
            Assert.IsTrue(Player.IsRidingVehicle, "저장이 탑승 상태를 바꿨다");

            // 망친다: 내려서 멀리 가고, 차를 옮기고, 다시 탄다
            Interactor.HandleRideToggle();
            Garage.Remove(K);
            GiveAtvItem();
            var moved = PlaceAtv(new Vector3(-20f, 0f, 60f), 180f);
            moved.Inventory.Clear();
            PutPlayer(new Vector3(-22.5f, 0.02f, 60f), 0f);
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle, "무대: 다시 탄 상태에서 불러온다");

            var load = SaveSystem.Load(World, Player.transform, Player, Inv, bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, Yard, Hotbar, Garage);
            Assert.IsTrue(load.Ok, load.Message);
            Steps(10);

            Debug.Log($"[검증] 불러오기: 탑승 {Player.IsRiding}, CC 켜짐 {PlayerCc.enabled}, 차 {Atv.Foot:0.00} (저장 {savedFoot:0.00}) 방향 {Atv.HeadingDeg:0.0} (저장 {savedHeading:0.0}), 인벤 {Atv.Inventory.TotalCount()}개, 플레이어 {Player.transform.position:0.00} (저장 {savedSpot:0.00})");
            Assert.IsFalse(Player.IsRiding, "불러온 뒤 탑승이 남았다");
            Assert.IsTrue(PlayerCc.enabled, "불러온 뒤 플레이어 CC 가 꺼진 채다");
            Assert.IsTrue(Atv.IsPlaced);
            Assert.IsFalse(Atv.IsRidden);
            Assert.Less(Vector3.Distance(savedFoot, Atv.Foot), 0.05f);
            Assert.AreEqual(0f, Mathf.Abs(Mathf.DeltaAngle(savedHeading, Atv.HeadingDeg)), 0.5f);
            Assert.AreEqual(123, Atv.Inventory.TotalCount(ItemType.CopperOre));
            Assert.Less(Vector3.Distance(savedSpot, Player.transform.position), 0.05f, "플레이어가 저장된 안전한 자리에 안 섰다");
            AssertStandingSafe("불러온 뒤", Atv);
            yield return null;
        }

        // ═══ 비용 · 키보드 접착부 ═══

        static void Bench(string label, int n, Action action, out double avgUs, out double p99Us)
        {
            for (int i = 0; i < 100; i++) action();   // 워밍업
            var samples = new double[n];
            for (int i = 0; i < n; i++)
            {
                long start = Stopwatch.GetTimestamp();
                action();
                samples[i] = (Stopwatch.GetTimestamp() - start) * 1e6 / Stopwatch.Frequency;
            }
            Array.Sort(samples);
            avgUs = samples.Average();
            p99Us = samples[Mathf.Min(n - 1, (int)(n * 0.99))];
            Debug.Log($"[검증] 비용 — {label}: 평균 {avgUs:0.0}us, p99 {p99Us:0.0}us ({n}회)");
        }

        [UnityTest]
        public IEnumerator 비용_설치_계획_힌트_철거_조준_하차_자리_탐색은_프레임_예산_안이고_힌트는_할당이_없다()
        {
            // 최악 무대: 세 종류가 다 지상에 서 있다 (트럭 둘은 4단계에서 아이템이 생겨 먼저 인벤에 쥐고 놓는다). ATV 는 아직 인벤에 두고 설치 계획 비용부터 잰다.
            Inv.Add(ItemType.SmallTruck, 1);
            Inv.Add(ItemType.LargeTruck, 1);
            Assert.IsTrue(Garage.Install(VehicleKind.SmallTruck, new Vector3(-30f, 0f, 56f), 90f), "무대: 소형 트럭");
            Assert.IsTrue(Garage.Install(VehicleKind.LargeTruck, new Vector3(-30f, 0f, 64f), 90f), "무대: 대형 트럭");
            Steps(40);
            Inv.SetSlot(0, ItemType.Atv, 1);
            Hotbar.Select(0);
            PutPlayer(new Vector3(-37f, 0.02f, 46f), 90f);
            Aim(new Vector3(-34f, 0f, 49.5f));
            Assert.IsTrue(Interactor.TryGetPlan(out var plan) && plan.Allowed, plan.Reason);

            Bench("TryGetPlan(ATV 허용)", 2000, () => Interactor.TryGetPlan(out _), out double planAvg, out double planP99);
            Bench("UpdateGhost(ATV)", 2000, () => Interactor.UpdateGhost(), out double ghostAvg, out double ghostP99);

            // 세 대가 다 서 있는 상태의 힌트 · 철거 조준
            Interactor.HandlePlace();
            Assert.IsTrue(Garage.IsPlaced(K));
            Steps(40);
            Assert.AreEqual(3, Garage.PlacedCount);
            PutPlayer(new Vector3(-33f, 0.02f, 46f), 90f);
            Aim(Atv.Foot + Vector3.up * 0.8f);
            Assert.AreEqual("[E] ATV   [F] 탑승", Interactor.InteractHint());
            Bench("InteractHint(차량 3대·ATV 조준)", 2000, () => Interactor.InteractHint(), out double hintAvg, out double hintP99);

            for (int i = 0; i < 100; i++) Interactor.InteractHint();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) Interactor.InteractHint();
            long hintAlloc = GC.GetAllocatedBytesForCurrentThread() - before;

            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.TryGetRemovalTarget(out var target) && target.Kind == SurfaceInteractor.RemovalKind.Vehicle);
            Bench("TryGetRemovalTarget(차량 3대·ATV 조준)", 2000, () => Interactor.TryGetRemovalTarget(out _), out double removalAvg, out double removalP99);
            Bench("UpdateDemolitionHighlight", 1000, () => Interactor.UpdateDemolitionHighlight(), out double highlightAvg, out double highlightP99);
            Interactor.ToggleDemolitionMode();

            Bench("TryFindDismountSpot(평지)", 2000, () => Garage.TryFindDismountSpot(Atv, Player.radius, Player.standHeight, out _), out double spotAvg, out double spotP99);

            Debug.Log($"[검증] 비용 요약 — 계획 {planAvg:0.0}us(p99 {planP99:0.0}) / 고스트 {ghostAvg:0.0}us(p99 {ghostP99:0.0}) / 힌트 {hintAvg:0.0}us(p99 {hintP99:0.0}, 할당 {hintAlloc}B/1000회) / " +
                      $"철거 조준 {removalAvg:0.0}us(p99 {removalP99:0.0}) / 하이라이트 {highlightAvg:0.0}us(p99 {highlightP99:0.0}) / 하차 자리 {spotAvg:0.0}us(p99 {spotP99:0.0})");
            Assert.Less(planAvg, 300.0, "설치 계획이 프레임당 부르기엔 비싸다");
            Assert.Less(ghostAvg, 300.0);
            Assert.Less(hintAvg, 300.0);
            Assert.Less(removalAvg, 300.0);
            Assert.Less(spotAvg, 1000.0, "하차 자리 탐색은 F 를 누른 프레임 한 번이다");
            Assert.AreEqual(0, hintAlloc, "차량 힌트가 프레임마다 할당한다");
            yield return null;
        }

        /// <summary>
        /// 키보드 → 입력 접착부(<c>ReadDriveKeys</c> · F/E 키 처리)를 가상 키보드로 건드린다 — 지금까지 이 접착부는 배치모드에 키보드가 없어 검증된 적이 없다.
        /// 진짜 Update 경로(Interactor · VehicleYard 둘 다 켠다)로 F(탑승) → W(전진) → W+D / W+A(선회) → S(후진) → E(인벤) → F(하차)를 누르고, 달리는 동안의 실제 프레임 간격도 잰다.
        /// </summary>
        [UnityTest]
        public IEnumerator 가상_키보드의_F_W_A_D_S_E는_실제_Update_경로로_타고_달리고_돌고_인벤을_열고_내린다()
        {
            // 배치모드는 앱이 백그라운드·게임 뷰가 포커스 밖이라 가상 키보드 이벤트가 버려진다 — InputTestFixture 가 하는 것과 같게 포커스를 무시한다 (끝나면 되돌린다).
            var settings = InputSystem.settings;
            var previousBackground = settings.backgroundBehavior;
            var previousEditorBehavior = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var keyboard = InputSystem.AddDevice<Keyboard>("VehicleTestKeyboard");
            try
            {
                keyboard.MakeCurrent();
                Assert.AreSame(keyboard, Keyboard.current, "무대: 가상 키보드가 현재 키보드여야 한다");

                var v = PlaceAtv(new Vector3(-30f, 0f, 46f), 90f);
                PutPlayer(new Vector3(-33f, 0.02f, 46f), 90f);   // 시선 +x(90) — FirstPersonController 는 꺼 둬 시선이 고정이다
                Aim(new Vector3(-40f, 0f, 50f));
                Interactor.enabled = true;
                Garage.enabled = true;
                yield return null;

                void Hold(params Key[] keys) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));

                // F: 탄다
                Hold(Key.F); yield return null; Hold(); yield return null;
                Assert.IsTrue(Player.IsRidingVehicle && v.IsRidden, "가상 키보드 F 가 탑승을 못 시켰다 (Update 의 fKey 경로)");
                Assert.AreEqual(DriveHint, Hud.BlockerText);

                // W: 전진 (실제 프레임 간격을 잰다)
                var intervals = new System.Collections.Generic.List<double>();
                Hold(Key.W);
                yield return null;
                double last = Time.realtimeSinceStartupAsDouble;
                var trace = new StringBuilder();
                for (int i = 0; i < 150; i++)
                {
                    yield return null;
                    double now = Time.realtimeSinceStartupAsDouble;
                    intervals.Add((now - last) * 1000.0);
                    last = now;
                    if (i % 15 == 0) trace.Append($" [{i}: x {v.Foot.x:0.0} v {v.Speed:0.0} in {v.Input.Move.y:0.0} blocked {v.Blocked} gr {v.Controller.isGrounded}]");
                }
                Debug.Log($"[검증] 가상 키보드 W 추적:{trace}");
                float speedW = v.Speed;
                Assert.Greater(speedW, 8f, "가상 키보드 W 로 차가 안 달린다 (ReadDriveKeys 경로)");
                Assert.Greater(v.Foot.x, -30f + 3f);
                Assert.AreEqual(1f, v.Input.Move.y, 0.001f);
                Assert.AreEqual(0f, Mathf.Abs(Mathf.DeltaAngle(90f, v.HeadingDeg)), 2f, "W 만 눌렀는데 방향이 틀어졌다");
                Assert.Less((Player.transform.position - v.Foot).magnitude, 0.001f, "달리는 중 카메라가 차를 놓쳤다");

                intervals.Sort();
                double p50 = intervals[intervals.Count / 2], p95 = intervals[(int)(intervals.Count * 0.95)], max = intervals[intervals.Count - 1];

                // W+D: 오른쪽으로 돈다. 0/360도 경계를 넘어도 매 프레임 부호 있는 차이를 합산한다.
                float previousHeading = v.HeadingDeg;
                float afterD = 0f;
                Hold(Key.W, Key.D);
                for (int i = 0; i < 40; i++)
                {
                    yield return null;
                    afterD += Mathf.DeltaAngle(previousHeading, v.HeadingDeg);
                    previousHeading = v.HeadingDeg;
                }
                // W+A: 왼쪽으로 돈다.
                float afterA = 0f;
                Hold(Key.W, Key.A);
                for (int i = 0; i < 90; i++)
                {
                    yield return null;
                    afterA += Mathf.DeltaAngle(previousHeading, v.HeadingDeg);
                    previousHeading = v.HeadingDeg;
                }
                // S 단독: 잔여 각속도를 감쇠한 뒤 같은 방위로 후진한다.
                float headingBeforeS = v.HeadingDeg;
                float turnVelocityBeforeS = v.Motor.TurnVelocityDegPerSec;
                Hold(Key.S);
                for (int i = 0; i < 35; i++) yield return null;
                float settledHeading = v.HeadingDeg;
                for (int i = 35; i < 150; i++) yield return null;
                float speedS = v.Speed;
                Hold();
                for (int i = 0; i < 90; i++) yield return null;

                Debug.Log($"[검증] 가상 키보드 운전: W 150프레임 뒤 {speedW:0.0} m/s / 실제 프레임 간격 p50 {p50:0.00}ms p95 {p95:0.00}ms 최대 {max:0.00}ms (예산 16.67) / W+D 40프레임 뒤 방향 {afterD:+0.0;-0.0}° / W+A 90프레임 뒤 {afterA:+0.0;-0.0}° / S 단독 속도 {speedS:0.0} / 손 뗀 뒤 속도 {v.Speed:0.00}");
                Assert.Greater(afterD, 20f, "W+D 로 오른쪽으로 안 돈다");
                Assert.Less(afterA, -20f, "W+A 로 왼쪽으로 안 돈다");
                Assert.AreEqual(-VehicleSpec.MaxReverseSpeed(K), speedS, 0.05f, "S 단독이 후진 최대 속도에 못 이르렀다");
                float coastAngle = turnVelocityBeforeS * turnVelocityBeforeS / (2f * VehicleSpec.TurnDeceleration(K));
                Assert.LessOrEqual(Mathf.Abs(Mathf.DeltaAngle(headingBeforeS, settledHeading)), coastAngle + 3f, "조향을 놓은 뒤의 잔여 선회가 과하다");
                Assert.AreEqual(0f, Mathf.Abs(Mathf.DeltaAngle(settledHeading, v.HeadingDeg)), 0.1f, "각속도가 멎은 뒤 후진하면서 방향이 틀어졌다");
                Assert.AreEqual(0f, v.Speed, 0.05f, "손을 뗐는데 차가 안 선다");
                Assert.Less(p95, 16.67, $"달리는 동안 프레임 p95 {p95:0.00}ms 가 예산을 넘는다");

                // E: 인벤 열기/닫기 (탑승 유지)
                Hold(Key.E); yield return null; Hold(); yield return null;
                Assert.IsTrue(bootstrap.MachineView.IsOpen && Interactor.OpenVehicle == v, "가상 키보드 E 가 차량 인벤을 못 열었다");
                Assert.IsTrue(Player.IsRidingVehicle);
                Hold(Key.E); yield return null; Hold(); yield return null;
                Assert.IsFalse(bootstrap.MachineView.IsOpen, "다시 E 가 인벤을 못 닫았다");

                // F: 내린다
                Hold(Key.F); yield return null; Hold(); yield return null;
                Assert.IsFalse(Player.IsRiding, "가상 키보드 F 가 하차를 못 시켰다");
                Assert.IsTrue(PlayerCc.enabled);
                Assert.IsFalse(v.IsRidden);
                Interactor.enabled = false;
                Garage.enabled = false;
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                settings.backgroundBehavior = previousBackground;
                settings.editorInputBehaviorInPlayMode = previousEditorBehavior;
            }
        }

        /// <summary>
        /// 하차 안내가 **진짜 Update 경로**에서도 남는지. 예전엔 F → HandleRideToggle → Notice 가 안내를 쓴 직후 같은 Update 의 riding 분기가 운전 안내("[W/A/S/D] 운전   [F] 하차")로 덮어써서
        /// 사용자는 F 를 눌러도 아무 반응 · 이유도 못 봤다 (거부 시험은 HandleRideToggle 을 직접 불러 BlockerText 를 바로 읽었다). 이제는 사방이 막힌 벽장에서 가상 키보드 F 로
        /// 차 안에 내려 주고 그 안내가 힌트("[E] ATV   [F] 탑승")에 가려지지 않고 남아야 한다.
        /// </summary>
        [UnityTest]
        public IEnumerator 가상_키보드_F로_사방이_막힌_벽장에서_내리면_Update_경로에서도_차_안에_내려_주고_안내가_힌트에_안_덮인다()
        {
            var settings = InputSystem.settings;
            var previousBackground = settings.backgroundBehavior;
            var previousEditorBehavior = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var keyboard = InputSystem.AddDevice<Keyboard>("VehicleCrampedKeyboard");
            try
            {
                keyboard.MakeCurrent();
                SetSdf(RegionMin, RegionMax, (x, y, z) =>
                    -Mathf.Max(Mathf.Abs(x - 41.5f) - 1.5f, Mathf.Max(Mathf.Abs(y - (F0 + 1.5f)) - 1.5f, Mathf.Abs(z - 32f) - 1.5f)));
                yield return Settle();

                var v = PlaceAtv(new Vector3(41.5f, F0, 32f), 90f);
                PutPlayer(new Vector3(41.5f, F0 + 0.02f, 32f), 90f);
                Interactor.enabled = true;
                Garage.enabled = true;
                yield return null;

                void Hold(params Key[] keys) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));

                // F: 탄다
                Hold(Key.F); yield return null; Hold(); yield return null;
                Assert.IsTrue(Player.IsRidingVehicle && v.IsRidden, "가상 키보드 F 가 벽장 안에서 탑승을 못 시켰다");
                Assert.AreEqual(DriveHint, Hud.BlockerText);

                // F: 내린다 — 후보가 전부 막혀 있다
                Hold(Key.F); yield return null;
                string right = Hud.BlockerText;
                Hold(); yield return null;
                yield return null;
                string later = Hud.BlockerText;
                string hint = Interactor.InteractHint();
                Debug.Log($"[검증] Update 경로 벽장 하차: 탑승 {Player.IsRiding}, F 직후 안내 \"{right}\", 두 프레임 뒤 안내 \"{later}\", 지금 상시 힌트는 \"{hint}\"");
                Assert.IsFalse(Player.IsRiding, "가상 키보드 F 가 벽장에서 하차를 못 시켰다 (소프트락)");
                Assert.IsTrue(PlayerCc.enabled);
                Assert.AreEqual(VehicleYard.CrampedDismountNotice, right, "F 를 누른 프레임의 Update 가 하차 안내를 운전 안내로 덮어썼다");
                Assert.AreEqual("[E] ATV   [F] 탑승", hint, "무대: 차 안에 선 지금 상시 힌트는 탑승이어야 한다 — 이 힌트가 안내를 덮으면 안 된다");
                Assert.AreEqual(VehicleYard.CrampedDismountNotice, later, "안내가 다음 프레임에 상시 힌트에 덮였다");
                Interactor.enabled = false;
                Garage.enabled = false;
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                settings.backgroundBehavior = previousBackground;
                settings.editorInputBehaviorInPlayMode = previousEditorBehavior;
            }
        }

        // ═══ 월드 밖 낙하 구제 ═══

        /// <summary>지상 평지의 서쪽 가장자리(x = SurfaceWorld.GroundMinX) 앞에 ATV 를 놓는다 — 가장자리 너머는 허공이고 울타리가 없다.</summary>
        Vehicle PlaceAtvBeforeWestEdge()
        {
            var v = PlaceAtv(new Vector3(SurfaceWorld.GroundMinX + 10f, 0f, 46f), 270f);
            Assert.Less(v.Foot.y, 0.2f, "무대: 지상 평지에 앉았다");
            return v;
        }

        [UnityTest]
        public IEnumerator 낙하_구제_가장자리를_넘어_떨어진_차는_마지막_접지_자리로_되돌려지고_탄_사람은_따라가며_안내가_운전_안내에_안_덮인다()
        {
            var v = PlaceAtvBeforeWestEdge();
            int fell = 0;
            Garage.FellOutOfWorld += _ => fell++;
            PutPlayer(new Vector3(v.Foot.x + 2.5f, 0.02f, v.Foot.z), 270f);
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle, "무대: 탔다");

            float minY = 0f, deepestFootX = 0f;
            int frame = 0;
            for (; frame < 1200 && fell == 0; frame++)
            {
                Interactor.UpdateVehicleInput(Vector2.up);
                Garage.Step(Dt);
                minY = Mathf.Min(minY, v.Foot.y);
                deepestFootX = Mathf.Min(deepestFootX, v.Foot.x);
            }
            Vector3 after = v.Foot;
            Debug.Log($"[검증] 낙하 구제: {frame}프레임 뒤 구제 {fell}회, 가장 깊이 떨어진 y {minY:0.0} (구제선 {VehicleYard.FallRescueY:0}), 가장 서쪽 x {deepestFootX:0.0} (가장자리 {SurfaceWorld.GroundMinX}), 구제 뒤 발 {after:0.00} 속도 {v.Speed:0.00} 접지 {v.Controller.isGrounded}, " +
                      $"플레이어 {Player.transform.position:0.00}, 안내 \"{Hud.BlockerText}\"");
            Assert.AreEqual(1, fell, "월드 밖으로 떨어졌는데 구제가 안 일어났다 (영원히 떨어진다)");
            Assert.Less(deepestFootX, SurfaceWorld.GroundMinX - 0.3f, "무대: 가장자리를 넘어 떨어져야 한다");
            Assert.Less(minY, VehicleYard.FallRescueY + 1f, "무대: 구제선까지 떨어졌어야 한다");
            Assert.Greater(minY, VehicleYard.FallRescueY - 3f, "구제선을 한참 넘어 떨어진 뒤에야 구제됐다");
            Assert.Greater(after.y, -0.5f, "구제된 차가 다시 지면 높이에 있지 않다");
            Assert.GreaterOrEqual(after.x, SurfaceWorld.GroundMinX - 0.9f, "구제된 자리가 가장자리 너머 허공이다");
            Assert.AreEqual(0f, v.Speed, 0.0001f, "구제된 차는 선 채여야 한다");

            // 탄 사람은 차를 따라온다 (같은 Step 안에서)
            Assert.IsTrue(v.IsRidden && Player.IsRidingVehicle, "구제가 탑승을 풀었다");
            Assert.Less((Player.transform.position - v.Foot).magnitude, 0.001f, "탄 사람이 허공에 남았다");
            Assert.AreEqual(VehicleYard.FellNotice, Hud.BlockerText);

            // 진짜 Update 경로(riding 분기)가 안내를 운전 안내로 덮지 않는다
            Interactor.enabled = true;
            yield return null;
            Interactor.enabled = false;
            Assert.AreEqual(VehicleYard.FellNotice, Hud.BlockerText, "riding 분기가 방금 낸 사유를 운전 안내로 덮어썼다");

            // 되돌려진 차는 안정적으로 서 있다 (가장자리에 걸쳐 미끄러져 또 떨어지지 않는다): 입력 없이 5초
            Steps(300);
            Debug.Log($"[검증] 낙하 구제 뒤 5초: 발 {v.Foot:0.00} 접지 {v.Controller.isGrounded}");
            Assert.AreEqual(1, fell, "구제된 차가 입력 없이도 또 떨어졌다 (가장자리에 걸친 자리로 되돌렸다)");
            Assert.Greater(v.Foot.y, -0.5f);
            Assert.IsTrue(v.Controller.isGrounded || v.Foot.y > -0.1f);
        }

        [UnityTest]
        public IEnumerator 낙하_구제_빈_차도_구제되고_인벤_내용물은_그대로이며_저장은_허공_좌표를_안_적는다()
        {
            var v = PlaceAtvBeforeWestEdge();
            v.Inventory.Add(ItemType.CopperOre, 321);
            int fell = 0;
            Garage.FellOutOfWorld += _ => fell++;
            v.Input = new VehicleInput { Move = Vector2.up, RouteBearingDeg = 270f };
            for (int f = 0; f < 1200 && fell == 0; f++) Garage.Step(Dt);
            v.Input = default;
            Steps(30);

            var file = SaveSystem.Capture(World, Player.transform, Player, Inv, bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, out _, bootstrap.Cart, Yard, Hotbar, Garage);
            Debug.Log($"[검증] 빈 차 낙하 구제: 구제 {fell}회, 차 {v.Foot:0.00}, 인벤 구리 {v.Inventory.TotalCount(ItemType.CopperOre)}개, 저장된 차량 {file.vehicles?.Length ?? 0}대 y {(file.vehicles != null && file.vehicles.Length > 0 ? file.vehicles[0].posY : float.NaN):0.00}");
            Assert.AreEqual(1, fell);
            Assert.IsTrue(v.IsPlaced, "구제가 차를 없앴다");
            Assert.AreEqual(321, v.Inventory.TotalCount(ItemType.CopperOre), "구제가 내용물을 잃었다");
            Assert.Greater(v.Foot.y, -0.5f);
            Assert.AreEqual(1, file.vehicles.Length);
            Assert.Greater(file.vehicles[0].posY, -0.5f, "저장된 차량 위치가 허공 좌표다");
            Assert.AreEqual(VehicleYard.FellNotice, Hud.BlockerText);
            yield return null;
        }
    }
}
