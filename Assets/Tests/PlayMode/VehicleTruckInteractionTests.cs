using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Player;
using ProjectMine.UI;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ProjectMine.Tests
{
    /// <summary>
    /// **4단계 — 트럭 조작 (Q 설치 · X 철거 · F 탑승/하차 · E 인벤)와 세 대 동시 상황** — 3단계 <c>VehicleInteractionTests</c> 의 ATV 시나리오를 소형·대형 트럭 크기로 되풀이한다.
    /// 진짜 <see cref="GameBootstrap"/> 위에서 진짜 <see cref="SurfaceInteractor"/> 의 공개 이음매를 직접 부른다(키보드는 배치모드에 없어 입력은 <see cref="VehicleInput"/> / 이음매 / 가상 키보드).
    ///  - Q: 3m 캡슐이라 ATV 보다 넓은 자리가 필요하다(같은 자리에서 ATV 는 되고 트럭은 거부 — 벽·천장·서 있는 플레이어), 고스트가 3m 상자 그대로 실물과 같은 자리
    ///  - X: 내용물 포함 회수, 큰 차량의 가득 찬 인벤은 플레이어 인벤(18칸)에 안 들어가 거부(원자성) — 경계는 17칸, 달리는 중 거부
    ///  - F: 눈높이 2.2 · 하차 자리가 3m 폭에서 맞다(보이는 상자 밖) · 29° 경사 · 좁은 갱도 · 벽장/수직 갱도 최후 수단 하차
    ///  - E: 50/100칸 인벤 UI(헤더·행 글자가 패널 안, 가득 채워도 넣고 꺼낸다), 3m 경계, 달리는 중 거부
    ///  - 세 대 동시: 한 대씩 탑승·운전·하차·철거·재설치를 되풀이해도 아이템·위치·점유가 안 어긋나고 Step 비용이 예산 안, 서 있는 큰 차량의 지형 변경 재안착 · 평탄화 겹침 거부
    /// 무대: 지상 평지(x &lt; 0, 진짜 부트스트랩 그대로) · 지하 방(깊이 20 에 정수 평면 바닥) · 밀도 SDF 로 판 경사·좁은 갱도·벽장. 시간은 60fps 고정, Update 는 끄고 Step 을 직접 부른다.
    /// </summary>
    public class VehicleTruckInteractionTests
    {
        const float Dt = 1f / 60f;
        const string DriveHint = "[W/A/S/D] 운전   [F] 하차";

        // 지하 방: x 20~55, z 22~41, 칸 y -20 ~ -16 (36 x 20 x 5). 바닥 면 y = FloorY.
        const int FloorY = -20;
        static readonly Vector3Int RoomMin = new Vector3Int(20, FloorY, 22);
        static readonly Vector3Int RoomSize = new Vector3Int(36, 5, 20);

        // 밀도 SDF 실험 영역 (입구 트렌치와 겹치지 않는 깊은 곳). 바닥 높이 F0.
        static readonly Vector3 RegionMin = new Vector3(22f, -60f, 24f);
        static readonly Vector3 RegionMax = new Vector3(60f, -30f, 40f);
        const float F0 = -50f;

        static readonly VehicleKind[] AllKinds = { VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck };

        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        VehicleYard Garage => bootstrap.Vehicles;
        Inventory Inv => bootstrap.Inventory;
        FirstPersonController Player => bootstrap.PlayerController;
        SurfaceInteractor Interactor => bootstrap.Interactor;
        Hotbar Hotbar => bootstrap.Hotbar;
        HudView Hud => bootstrap.Hud;
        PlacementGhost Ghost => bootstrap.Yard.Ghost;
        CharacterController PlayerCc => Player.GetComponent<CharacterController>();

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = Dt;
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
            yield return null;
        }

        // ── 도우미 ──────────────────────────────────────────────────────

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

        static VehicleInput Forward(float yaw = 90f) => new VehicleInput { Move = Vector2.up, LookYawDeg = yaw };

        static string Name(VehicleKind kind) => VehicleSpec.DisplayName(kind);

        void GiveItem(VehicleKind kind)
        {
            var item = ItemDatabase.ItemOf(kind);
            if (Inv.TotalCount(item) == 0) Inv.Add(item, 1);
        }

        /// <summary>게임과 같은 경로(아이템 소비 · CanInstall · Install)로 놓고 지면에 앉힌다.</summary>
        Vehicle Place(VehicleKind kind, Vector3 point, float yaw = 90f, Vector3? normal = null)
        {
            GiveItem(kind);
            Vector3 n = normal ?? Vector3.up;
            Assert.IsTrue(Garage.CanInstall(kind, point, n, yaw, out string why), $"무대: {Name(kind)} 를 놓을 수 있어야 한다 — {why}");
            Assert.IsTrue(Garage.Install(kind, point, n, yaw), $"무대: {Name(kind)} 설치");
            Steps(40);
            return Garage.Get(kind);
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

        /// <summary>
        /// 내린 자리가 **눈에 보이는 명세 크기 상자(3m)** 밖인가. 충돌 몸체는 명세 폭의 85% 라 발자국 기준 하차 후보(r+skin+플레이어 반지름+0.3)가 ATV 에서는 상자 밖이었지만,
        /// 3m 트럭에서는 후보가 캡슐 가장자리(1.5m)에 얼마나 붙는지 따로 본다 — 차체 방향 축에 정렬한 후보라 상자의 한 면 밖에 있어야 한다.
        /// </summary>
        void AssertOutsideVisibleBox(string label, Vehicle v)
        {
            Vector3 local = Quaternion.Inverse(v.transform.rotation) * (Player.transform.position - v.Foot);
            Vector3 half = VehicleSpec.BodySize(v.Kind) * 0.5f;
            float outX = Mathf.Abs(local.x) - half.x - Player.radius;   // 옆 면 밖으로 얼마나 나갔나 (음수면 그 축으로는 상자와 겹친다)
            float outZ = Mathf.Abs(local.z) - half.z - Player.radius;   // 앞/뒤 면 밖
            Debug.Log($"[검증] {label}: 하차 자리의 차체 좌표 ({local.x:0.00}, {local.z:0.00}) — 보이는 상자({half.x * 2f:0.0} x {half.z * 2f:0.0}) 옆 면 밖 {outX:0.000}m / 앞뒤 면 밖 {outZ:0.000}m");
            Assert.IsTrue(outX >= -0.01f || outZ >= -0.01f, $"{label}: 내린 플레이어가 보이는 {half.x * 2f:0.0}m 상자 안에 겹친다 (옆 {outX:0.00} / 앞뒤 {outZ:0.00})");
        }

        // ═══ Q 설치 ═══

        [UnityTest]
        public IEnumerator Q_핫바의_트럭은_조준한_점에_시선_방향으로_놓이고_고스트는_명세_크기가_실물과_같은_자리에_초록이며_아이템_한_개를_쓴다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            var item = ItemDatabase.ItemOf(kind);
            Inv.SetSlot(0, item, 1);
            Hotbar.Select(0);
            Assert.AreEqual(0, Hotbar.SelectedIndex);
            PutPlayer(new Vector3(-40f, 0.02f, 46f), 90f);
            Aim(new Vector3(-35.6f, 0f, 46.3f));   // 4.4m 앞 바닥 — 시선 yaw 는 90 이 아니다(자유 방향)

            Assert.IsTrue(Interactor.TryGetPlan(out var plan));
            Assert.AreEqual(PlaceableKind.Vehicle, plan.Pick.Kind);
            Assert.AreEqual((int)kind, plan.Pick.Variant);
            Assert.IsTrue(plan.HasCell, "조준 점이 있어야 한다");
            Assert.IsTrue(plan.Allowed, $"놓을 수 있어야 한다 — {plan.Reason}");
            float lookYaw = Player.transform.eulerAngles.y;
            Assert.AreEqual(lookYaw, plan.VehicleYaw, 0.01f, "방향은 시선 yaw 다");
            Assert.Greater(Mathf.Abs(Mathf.DeltaAngle(lookYaw, 90f)), 1f, "무대: 시선이 정확히 90 도면 자유 방향 검증이 안 된다");
            Assert.AreEqual($"[Q] {Name(kind)}", Interactor.PlacementHint());

            Vector3 expectedFoot = VehicleYard.FootFor(kind, plan.VehiclePoint, plan.VehicleNormal);

            // 고스트: 초록(허용) · 실물과 같은 중심 · 방향 · 3m 상자
            Interactor.UpdateGhost();
            Assert.IsTrue(Ghost.Visible, "고스트가 안 떴다");
            Assert.IsTrue(Ghost.Allowed, "고스트가 허용(초록) 이어야 한다");
            Assert.AreEqual(lookYaw, Ghost.VehicleYaw, 0.01f);
            Assert.AreEqual(new Vector3(2.5f, 3f, 2.5f), Ghost.VehicleSize, $"{Name(kind)} 고스트는 명세 폭과 높이다");
            Vector3 ghostCenter = Ghost.VehicleCenter;

            Interactor.HandlePlace();
            var v = Garage.Get(kind);
            Assert.IsTrue(Garage.IsPlaced(kind), $"Q 가 {Name(kind)} 를 안 놓았다");
            Steps(40);   // 지면에 앉는다

            var body = v.transform.Find("Body");
            Debug.Log($"[검증] Q 설치 ({Name(kind)}): 조준 점 {plan.VehiclePoint:0.00} 법선 {plan.VehicleNormal:0.00}, 예상 발 {expectedFoot:0.00} → 실제 발 {v.Foot:0.00}, 시선 yaw {lookYaw:0.0} → 차체 yaw {v.HeadingDeg:0.0}, " +
                      $"고스트 중심 {ghostCenter:0.000} vs 실물 상자 중심 {body.position:0.000} (상자 크기 {body.localScale}), 핫바 {Inv.GetSlot(0).Count}개, 상자 설치물 {Yard.BoxCount}개");
            Assert.AreEqual(expectedFoot.x, v.Foot.x, 0.05f);
            Assert.AreEqual(expectedFoot.z, v.Foot.z, 0.05f);
            Assert.AreEqual(expectedFoot.y, v.Foot.y, 0.1f);
            Assert.AreEqual(0f, Mathf.Abs(Mathf.DeltaAngle(lookYaw, v.HeadingDeg)), 0.5f, "차체 방향이 시선 방향이 아니다");
            Assert.AreEqual(new Vector3(2.5f, 3f, 2.5f), body.localScale, "자리표시자 크기가 명세와 다르다");
            Assert.Less(Vector3.Distance(ghostCenter, body.position), 0.12f, "고스트 자리와 실물 상자 자리가 다르다");
            Assert.AreEqual(0, Inv.GetSlot(0).Count, "아이템 한 개를 소비해야 한다");
            Assert.AreEqual(0, Inv.TotalCount(item));
            Assert.AreEqual(0, Yard.BoxCount, "PlaceableKind.Vehicle 이 default(상자) 설치로 샜다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Q_트럭은_ATV_보다_넓은_자리가_필요하다_같은_자리에서_ATV_는_되고_트럭은_벽_천장_플레이어_사유로_거부된다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            var wallCollider = new GameObject("Wall");
            wallCollider.transform.SetParent(bootstrap.transform);
            wallCollider.transform.position = new Vector3(-19.5f, 1.5f, 31.5f);
            wallCollider.AddComponent<BoxCollider>().size = new Vector3(1f, 3f, 5f);
            yield return Settle();
            float rAtv = VehicleSpec.ControllerRadius(VehicleKind.Atv), rTruck = VehicleSpec.ControllerRadius(kind);
            Assert.Greater(rTruck, rAtv + 0.2f, "무대: 트럭이 ATV 보다 훨씬 굵어야 한다");
            Inv.SetSlot(0, ItemDatabase.ItemOf(kind), 1);
            Hotbar.Select(0);
            var sb = new StringBuilder($"[검증] Q 거부 — {Name(kind)} 는 ATV 보다 넓은 자리가 필요하다 (CC 반지름 ATV {rAtv:0.000} / 트럭 {rTruck:0.000})\n");

            // ① 벽: 동쪽 벽에서 1.1m 앞은 ATV에만 벽 여유가 있다.
            Vector3 wallSpot = new Vector3(-21.1f, 0f, 31.5f);
            Assert.IsTrue(Garage.CanInstall(VehicleKind.Atv, wallSpot, 90f, out string atvWhy), $"대조군: 같은 자리에 ATV 는 놓여야 한다 — {atvWhy}");
            PutPlayer(new Vector3(-24.5f, 0.02f, 31.5f), 90f);
            Aim(wallSpot);
            Assert.IsTrue(Interactor.TryGetPlan(out var wall));
            Assert.IsTrue(wall.HasCell, "무대: 조준 점이 있어야 한다");
            Assert.IsFalse(wall.Allowed, "트럭이 벽 1.1m 앞에 놓인다고 나왔다");
            Assert.AreEqual(VehicleYard.NoRoomReason, wall.Reason);
            Interactor.UpdateGhost();
            Assert.IsTrue(Ghost.Visible);
            Assert.IsFalse(Ghost.Allowed, "고스트가 초록이다");
            Assert.AreEqual(wall.Reason, Ghost.Reason);
            Hud.HideBlocker();
            Interactor.HandlePlace();
            StringAssert.Contains(VehicleYard.NoRoomReason, Hud.BlockerText);
            Assert.IsFalse(Garage.IsPlaced(kind));
            Assert.AreEqual(1, Inv.GetSlot(0).Count, "거부됐는데 아이템이 줄었다");
            sb.AppendLine($"        벽 1.1m 앞: ATV 허용 / {Name(kind)} \"{wall.Reason}\" (고스트 빨강, Q 안내 \"{Hud.BlockerText}\")");

            // ② 천장: 높이 2.5m에서 ATV는 앉고 트럭은 천장에 닿는다.
            var slab = new GameObject("Ceiling");
            slab.transform.SetParent(bootstrap.transform);
            slab.transform.position = new Vector3(-44f, 2.75f, 32f);
            slab.AddComponent<BoxCollider>().size = new Vector3(8f, 0.5f, 8f);
            yield return Settle();
            Vector3 roofSpot = new Vector3(-44f, 0f, 32f);
            Assert.IsTrue(Garage.CanInstall(VehicleKind.Atv, roofSpot, 90f, out atvWhy), $"대조군: 낮은 천장 밑에 ATV 는 놓여야 한다 — {atvWhy}");
            PutPlayer(new Vector3(-47.4f, 0.02f, 32f), 90f);   // 슬래브(x -48~-40) 가장자리 밑 — 키 1.7m 는 천장 2.5m 밑에 선다
            Aim(roofSpot);
            Assert.IsTrue(Interactor.TryGetPlan(out var roof));
            Assert.IsFalse(roof.Allowed, "트럭이 높이 2.5m 천장 밑에 놓인다고 나왔다");
            Assert.AreEqual(VehicleYard.NoRoomReason, roof.Reason);
            sb.AppendLine($"        천장 2.5m 밑: ATV 허용 / {Name(kind)} \"{roof.Reason}\"");

            // ③ 서 있는 플레이어: 선 자리에서 1.5m 앞. ATV는 되고 트럭은 겹친다.
            Object.Destroy(slab);
            yield return Settle();
            PutPlayer(new Vector3(-35.5f, 0.02f, 46.5f), 90f);
            Vector3 nearPlayer = new Vector3(-34.0f, 0f, 46.5f);
            Assert.IsTrue(Garage.CanInstall(VehicleKind.Atv, nearPlayer, 90f, out atvWhy), $"대조군: 플레이어 1.5m 앞에 ATV 는 놓여야 한다 — {atvWhy}");
            Aim(nearPlayer);
            Assert.IsTrue(Interactor.TryGetPlan(out var close));
            Assert.IsFalse(close.Allowed, "트럭이 서 있는 플레이어 1.5m 앞에 놓인다고 나왔다");
            Assert.AreEqual(VehicleYard.PlayerReason, close.Reason);
            sb.AppendLine($"        플레이어 1.5m 앞: ATV 허용 / {Name(kind)} \"{close.Reason}\"");

            // 대조군: 넓은 빈 바닥은 초록이고 Q 가 놓는다
            PutPlayer(new Vector3(-49.5f, 0.02f, 28.5f), 90f);
            Aim(new Vector3(-45f, 0f, 28.5f));
            Assert.IsTrue(Interactor.TryGetPlan(out var ok));
            Assert.IsTrue(ok.Allowed, ok.Reason);
            Interactor.HandlePlace();
            Assert.IsTrue(Garage.IsPlaced(kind), "대조군: 빈 바닥인데 안 놓였다");
            Debug.Log(sb.ToString());
        }

        [UnityTest]
        public IEnumerator Q_재고_0은_트럭_이름으로_안내하고_이미_놓여_있으면_한_대뿐이라고_하며_상자로_새지_않는다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            var item = ItemDatabase.ItemOf(kind);
            Inv.SetSlot(0, item, 0);   // 핫바에 종류만 남은 회색 0
            Hotbar.Select(0);
            PutPlayer(new Vector3(-40f, 0.02f, 46f), 90f);
            Aim(new Vector3(-35.6f, 0f, 46f));

            Hud.HideBlocker();
            Interactor.HandlePlace();
            StringAssert.Contains(Name(kind), Hud.BlockerText);
            StringAssert.Contains("재고 없음", Hud.BlockerText);
            Assert.IsFalse(Garage.IsPlaced(kind));
            Assert.AreEqual(0, Yard.BoxCount, "재고가 없는데 상자가 놓였다 (default 로 샜다)");

            Inv.SetSlot(0, item, 2);
            Interactor.HandlePlace();
            Assert.IsTrue(Garage.IsPlaced(kind));
            Assert.AreEqual(1, Inv.GetSlot(0).Count);
            PutPlayer(new Vector3(-34.5f, 0.02f, 52f), 90f);
            Aim(new Vector3(-30f, 0f, 52f));
            Interactor.TryGetPlan(out var second);
            Assert.IsFalse(second.Allowed);
            Assert.AreEqual(VehicleYard.OnlyOneReason, second.Reason);
            Hud.HideBlocker();
            Interactor.HandlePlace();
            Assert.AreEqual(VehicleYard.OnlyOneReason, Hud.BlockerText);
            Assert.AreEqual(1, Inv.GetSlot(0).Count, "두 대째가 아이템을 썼다");
            Assert.AreEqual(0, Yard.BoxCount);
            yield return null;
        }

        // ═══ X 철거 ═══

        /// <summary>트럭을 (-30,0,46) 에 놓고 4.5m 뒤에서 몸통 한가운데를 겨누는 철거 무대 (조준 사거리 안).</summary>
        Vehicle StageRemovable(VehicleKind kind)
        {
            var v = Place(kind, new Vector3(-30f, 0f, 46f), 90f);
            PutPlayer(new Vector3(-34.5f, 0.02f, 46f), 90f);
            Aim(v.Foot + Vector3.up * 1.2f);
            return v;
        }

        [UnityTest]
        public IEnumerator X_철거는_트럭과_안에_든_것_전부를_인벤으로_돌려주고_고스트는_명세_크기_자리에_빨강이다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            var v = StageRemovable(kind);
            v.Inventory.Add(ItemType.CopperOre, 650);
            v.Inventory.Add(ItemType.GoldOre, 7);
            v.Inventory.Add(ItemType.IronOre, 100);
            int copperBefore = Inv.TotalCount(ItemType.CopperOre);

            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.DemolitionMode);
            Assert.IsTrue(Interactor.TryGetRemovalTarget(out var target), "트럭을 겨눴는데 철거 대상이 없다");
            Assert.AreEqual(SurfaceInteractor.RemovalKind.Vehicle, target.Kind);
            Assert.AreSame(v, target.Object);
            Assert.AreEqual(Name(kind), target.DisplayName);
            Interactor.UpdateDemolitionHighlight();
            Assert.IsTrue(Ghost.Visible);
            Assert.IsFalse(Ghost.Allowed, "철거 하이라이트는 빨강이다");
            Assert.Less(Vector3.Distance(Ghost.VehicleCenter, BodyCenter(v)), 0.01f, "하이라이트가 트럭의 실제 자리에 있지 않다");
            Assert.AreEqual(new Vector3(2.5f, 3f, 2.5f), Ghost.VehicleSize);

            Interactor.HandleDemolitionClick();
            Assert.AreEqual(1, Interactor.PendingRemovals.Count, "좌클릭이 예약을 안 했다");
            Interactor.TickPendingRemovals();
            Assert.IsTrue(v.IsPlaced, "1초 지연 전에 걷혔다");

            yield return AdvancePastDemolitionDelay();

            Debug.Log($"[검증] X 철거 ({Name(kind)}, 내용물 보존): 설치 {v.IsPlaced}, 인벤 {Name(kind)} {Inv.TotalCount(ItemDatabase.ItemOf(kind))} 구리 {Inv.TotalCount(ItemType.CopperOre)} 금 {Inv.TotalCount(ItemType.GoldOre)} 철 {Inv.TotalCount(ItemType.IronOre)}, 차량 안 {v.Inventory.TotalCount()}개");
            Assert.IsFalse(v.IsPlaced, "지연 뒤에 안 걷혔다");
            Assert.AreEqual(1, Inv.TotalCount(ItemDatabase.ItemOf(kind)));
            Assert.AreEqual(copperBefore + 650, Inv.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(7, Inv.TotalCount(ItemType.GoldOre));
            Assert.AreEqual(100, Inv.TotalCount(ItemType.IronOre));
            Assert.AreEqual(0, v.Inventory.TotalCount(), "내용물이 차량에 남았다 (복제)");
        }

        [UnityTest]
        public IEnumerator X_큰_차량의_가득_찬_인벤은_플레이어_인벤_18칸에_못_들어가_거부된다_원자적이고_경계는_17칸이다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            var item = ItemDatabase.ItemOf(kind);
            var v = StageRemovable(kind);
            Interactor.demolitionDelaySeconds = 0f;
            Interactor.ToggleDemolitionMode();

            // 플레이어 인벤을 완전히 비운다: 18칸 전부 빈 칸. 트럭 아이템 한 개가 1칸을 쓰므로 내용물은 17칸(= 광석 1,700개)까지만 같이 돌아올 수 있다.
            Inv.Clear();
            int playerSlots = Inv.SlotCount, playerCapacity = Inv.Capacity;
            Assert.AreEqual(Inventory.PlayerSlotCount, playerSlots);
            int fit = (playerSlots - 1) * Inventory.StackSize;
            Assert.AreEqual(1700, fit, "무대: 같이 돌아올 수 있는 광석 수");

            string RemoveByX(out string notice)
            {
                Aim(v.Foot + Vector3.up * 1.2f);
                Interactor.HandleDemolitionClick();
                Hud.HideBlocker();
                Interactor.TickPendingRemovals();
                notice = Hud.BlockerText;
                return v.IsPlaced ? "거부" : "걷힘";
            }

            // 경계 바로 위: 1,701개(18칸) + 아이템 1칸 = 19칸 > 18 → 거부, 아무것도 안 바뀐다
            Assert.AreEqual(fit + 1, v.Inventory.Add(ItemType.CopperOre, fit + 1));
            string playerBefore = Slots(Inv), vehicleBefore = Slots(v.Inventory);
            Assert.IsFalse(Garage.CanRemove(kind, out string why), "경계 위인데 철거할 수 있다고 나왔다");
            Assert.AreEqual(VehicleYard.InventoryFullReason, why);
            string over = RemoveByX(out string overNotice);
            Assert.AreEqual("거부", over, "경계 위(1,701개)인데 걷혔다");
            Assert.AreEqual(SurfaceInteractor.FullInventoryReason, overNotice, "인벤 가득 사유가 안 떴다");
            Assert.AreEqual(playerBefore, Slots(Inv), "거부됐는데 플레이어 인벤이 바뀌었다");
            Assert.AreEqual(vehicleBefore, Slots(v.Inventory), "거부됐는데 차량 내용물이 바뀌었다");

            // 가득 채운 차량도 마찬가지 (칸 수 대 인벤 칸 수: 50/100칸 대 18칸)
            int capacity = VehicleSpec.Capacity(kind);
            v.Inventory.Add(ItemType.GoldOre, capacity);     // 빈 칸을 금으로 가득 채우고
            v.Inventory.Add(ItemType.CopperOre, capacity);   // 구리가 든 마지막 칸의 남은 자리를 구리로 채운다
            Assert.AreEqual(capacity, v.Inventory.TotalCount(), "무대: 차량이 가득 찼다");
            playerBefore = Slots(Inv); vehicleBefore = Slots(v.Inventory);
            string full = RemoveByX(out string fullNotice);
            Assert.AreEqual("거부", full, "가득 찬 차량이 걷혔다");
            Assert.AreEqual(SurfaceInteractor.FullInventoryReason, fullNotice);
            Assert.AreEqual(playerBefore, Slots(Inv));
            Assert.AreEqual(vehicleBefore, Slots(v.Inventory));
            Assert.AreEqual(capacity, v.Inventory.TotalCount(), "거부가 내용물을 줄였다");

            // 경계 위(1,700개 = 17칸): 차량을 정확히 17칸 내용물로 만든다
            v.Inventory.Clear();
            v.Inventory.Add(ItemType.CopperOre, fit);
            Assert.IsTrue(Garage.CanRemove(kind, out why), $"경계(1,700개 = 17칸)인데 철거할 수 없다고 나왔다 — {why}");
            string at = RemoveByX(out _);
            Debug.Log($"[검증] X 큰 차량 철거 경계 ({Name(kind)}): 차량 {VehicleSpec.SlotCount(kind)}칸 · 최대 {capacity:N0}개 대 플레이어 인벤 {playerSlots}칸 · {playerCapacity:N0}개. " +
                      $"1,701개(18칸+아이템 1칸) 거부(\"{overNotice}\") / 가득({capacity:N0}개) 거부 / 1,700개(17칸+아이템 1칸=18칸) {at}");
            Assert.AreEqual("걷힘", at, "정확히 17칸(1,700개)은 걷혀야 한다");
            Assert.AreEqual(fit, Inv.TotalCount(ItemType.CopperOre), "내용물이 인벤으로 다 안 왔다");
            Assert.AreEqual(1, Inv.TotalCount(item), "트럭 아이템이 안 돌아왔다");
            Assert.AreEqual(0, v.Inventory.TotalCount());
            yield return null;
        }

        [UnityTest]
        public IEnumerator X_탑승_중이거나_달리는_중이면_실행_시점에_거부하고_사유를_알린다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            var v = StageRemovable(kind);
            Interactor.ToggleDemolitionMode();
            Interactor.demolitionDelaySeconds = 0f;

            Interactor.HandleDemolitionClick();
            v.IsRidden = true;
            Hud.HideBlocker();
            Interactor.TickPendingRemovals();
            Assert.IsTrue(v.IsPlaced, "탑승 중인데 걷혔다");
            Assert.AreEqual(VehicleYard.RiddenReason, Hud.BlockerText);
            v.IsRidden = false;

            // 달리는 중 (가속이 느린 트럭이라 0.5 m/s 를 넘기려면 20프레임쯤 필요하다)
            v.Input = Forward();
            Steps(24);
            v.Input = default;
            Assert.IsTrue(v.IsMoving, $"무대: 달리는 중이어야 한다 (속도 {v.Speed:0.00})");
            Aim(v.Foot + Vector3.up * 1.2f);
            Interactor.HandleDemolitionClick();
            Hud.HideBlocker();
            Interactor.TickPendingRemovals();
            Debug.Log($"[검증] X 달리는 중 ({Name(kind)} {v.Speed:0.0} m/s): 설치 {v.IsPlaced}, 안내 \"{Hud.BlockerText}\"");
            Assert.IsTrue(v.IsPlaced, "달리는 중인데 걷혔다");
            Assert.AreEqual(VehicleYard.MovingReason, Hud.BlockerText);

            // 멈춘 뒤에는 걷힌다
            Steps(60);
            Assert.IsFalse(v.IsMoving);
            Aim(v.Foot + Vector3.up * 1.2f);
            Interactor.HandleDemolitionClick();
            Interactor.TickPendingRemovals();
            Assert.IsFalse(v.IsPlaced, "멈췄는데 안 걷힌다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator X_트럭의_보이는_캡슐_가장자리를_겨눠도_잡힌다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            var v = Place(kind, new Vector3(-30f, 0f, 46f), 90f);
            // z=47.12: 보이는 캡슐 반지름 1.25 안, 작은 PhysX 레이 프록시 밖.
            PutPlayer(new Vector3(-35.0f, 0.02f, 47.12f), 90f);
            Aim(new Vector3(-30f, 1.5f, 47.12f));
            var cam = bootstrap.PlayerCamera.transform;
            var ray = new Ray(cam.position, cam.forward);

            bool capsuleHit = v.Controller.Raycast(ray, out _, 6f);
            bool vehicleHit = v.Raycast(ray, 6f, out var hit);
            Debug.Log($"[검증] 캡슐 가장자리 조준 ({Name(kind)}): CC 캡슐 맞음={capsuleHit}, Vehicle.Raycast 맞음={vehicleHit} (거리 {hit.distance:0.00}, 법선 {hit.normal:0.0}, collider {(hit.collider == null ? "없음(시각 캡슐 판정)" : hit.collider.name)})");
            Assert.IsTrue(vehicleHit, "보이는 캡슐의 가장자리를 겨눴는데 차량이 안 잡힌다");

            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.TryGetRemovalTarget(out var target), "캡슐 가장자리를 겨눴는데 철거 대상이 없다");
            Assert.AreSame(v, target.Object);

            // 상자 밖은 안 잡힌다 (아무거나 잡히는 게 아님): 중심에서 1.8m
            PutPlayer(new Vector3(-35.5f, 0.02f, 47.8f), 90f);
            Aim(new Vector3(-31.5f, 1.2f, 47.8f));
            Assert.IsFalse(Interactor.TryGetRemovalTarget(out _), "상자 밖(중심에서 1.8m)인데 대상이 잡혔다");
            yield return null;
        }

        // ═══ F 탑승 · 하차 ═══

        [UnityTest]
        public IEnumerator F_차체_가장자리_3m_안에서_타고_3m_밖은_사유를_알리고_달리는_중_F는_즉시_멈춰_내리며_카메라는_눈높이_2점2m로_어긋남_없이_따라간다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            var v = Place(kind, new Vector3(-30f, 0f, 46f), 90f);
            float foot = v.Footprint;

            // 3m 밖 (가장자리 3.1m): 조준 안 했으면 조용하고, 조준했으면 사유를 알린다
            PutPlayer(new Vector3(-30f - foot - 3.1f, 0.02f, 46f), 90f);
            Aim(new Vector3(-40f, 0f, 52f));
            Hud.HideBlocker();
            Interactor.HandleRideToggle();
            Assert.IsFalse(Player.IsRiding);
            Assert.IsFalse(Hud.BlockerVisible, "차와 상관없는 곳을 보고 F 를 눌렀는데 안내가 떴다");
            Aim(v.Foot + Vector3.up * 1.2f);
            Interactor.HandleRideToggle();
            Debug.Log($"[검증] F 3m 밖 ({Name(kind)}, 가장자리 {v.EdgeDistance(Player.transform.position):0.00}m) 조준: \"{Hud.BlockerText}\"");
            Assert.IsFalse(Player.IsRiding, "3m 밖인데 탔다");
            StringAssert.Contains("3m 밖", Hud.BlockerText);
            StringAssert.Contains(Name(kind), Hud.BlockerText);

            // 3m 안 (가장자리 2.9m — 중심에서 4.2m, 발 기준 3m 였다면 밖이다): 탄다
            PutPlayer(new Vector3(-30f - foot - 2.9f, 0.02f, 46f), 90f);
            Aim(v.Foot + Vector3.up * 1.2f);
            Assert.Greater(Vector3.Distance(Player.transform.position, v.Foot), 3f, "무대: 발 기준 3m 였다면 밖인 자리여야 한다 (차체 가장자리 기준 증명)");
            Assert.AreEqual($"[E] {Name(kind)}   [F] 탑승", Interactor.InteractHint());
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRiding && Player.IsRidingVehicle, "3m 안인데 못 탔다");
            Assert.IsTrue(v.IsRidden);
            Assert.IsFalse(PlayerCc.enabled, "차량 탑승 중 플레이어 CC 는 꺼져 있어야 한다");
            var cam = bootstrap.PlayerCamera.transform;
            Assert.AreEqual(v.Foot.x, cam.position.x, 0.001f);
            Assert.AreEqual(v.Foot.z, cam.position.z, 0.001f);
            Assert.AreEqual(v.Foot.y + 2.2f, cam.position.y, 0.01f, "카메라가 운전석 눈높이(2.2m)에 있지 않다");
            Assert.AreEqual(VehicleSpec.EyeHeight(kind), v.EyeHeight);

            // 운전: 시선 +x, W 유지 4초. 매 프레임 카메라와 차량 발 위치의 차이를 본다 (Step 안에서 Tick 직후 따라가므로 0 이어야 한다)
            Player.RestoreLook(90f, 0f);
            float maxDeviation = 0f, maxEyeError = 0f;
            for (int i = 0; i < 240; i++)
            {
                Interactor.UpdateVehicleInput(Vector2.up);
                Garage.Step(Dt);
                maxDeviation = Mathf.Max(maxDeviation, (Player.transform.position - v.Foot).magnitude);
                maxEyeError = Mathf.Max(maxEyeError, Mathf.Abs(cam.position.y - (v.Foot.y + v.EyeHeight)));
            }
            float speedAtF = v.Speed;
            Vector3 footAtF = v.Foot;
            Debug.Log($"[검증] F 탑승 운전 ({Name(kind)}): 240프레임 뒤 속도 {speedAtF:0.0} m/s, 이동 {footAtF.x - (-30f):0.0}m, 카메라-차량 최대 어긋남 {maxDeviation * 1000f:0.0}mm, 눈높이 오차 {maxEyeError * 1000f:0.0}mm");
            Assert.AreEqual(VehicleSpec.MaxSpeed(kind), speedAtF, 0.1f, "W 를 유지했는데 전속이 안 난다");
            Assert.Greater(footAtF.x, -30f + 10f, "차가 안 나아갔다");
            Assert.Less(maxDeviation, 0.0001f, "카메라가 차량을 한 프레임 늦게 따라간다");
            Assert.Less(maxEyeError, 0.01f);

            // 달리는 중 F: 즉시 멈추고 내린다
            Interactor.HandleRideToggle();
            Assert.IsFalse(Player.IsRiding, "달리는 중 F 로 안 내려졌다");
            Assert.IsFalse(v.IsRidden);
            Assert.AreEqual(0f, v.Speed, 0.0001f, "내렸는데 차가 계속 달린다");
            Assert.AreEqual(default(Vector2), v.Input.Move, "내렸는데 운전 입력이 남았다");
            Vector3 stop = v.Foot;
            Steps(45);
            Assert.Less(Vector3.Distance(stop, v.Foot), 0.03f, "내린 뒤 빈 차가 미끄러졌다");
            AssertStandingSafe($"{Name(kind)} 평지 달리는 중 하차", v);
            AssertOutsideVisibleBox($"{Name(kind)} 평지 달리는 중 하차", v);
            Assert.IsFalse(Player.IsProne, "하차 직후 서 있어야 한다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator F_하차_자리_후보는_발자국_반지름_기준이라_3m_폭에서도_오른쪽_왼쪽_뒤_앞_순으로_보이는_상자_밖에_잡힌다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            // 후보 간격이 ATV 기준으로 짜여 있지 않은지: 후보는 v.Footprint(= E/2 = 1.275) + 플레이어 반지름 + 0.3 이라 종류를 따라간다.
            var v = Place(kind, new Vector3(-30f, 0f, 46f), 90f);
            PutPlayer(new Vector3(-30f, 0.02f, 46f), 90f);
            var sb = new StringBuilder($"[검증] 하차 후보 ({Name(kind)}, 발자국 {v.Footprint:0.000}, 플레이어 반지름 {Player.radius:0.00}, 후보 거리 {v.Footprint + Player.radius + 0.3f:0.000}m):\n");
            float near = v.Footprint + Player.radius + 0.3f;
            // 평지에서 아무것도 안 막으면 첫 후보(오른쪽, 차체 앞에서 시계방향 90°)를 고른다.
            Assert.IsTrue(Garage.TryFindDismountSpot(v, Player.radius, Player.standHeight, out Vector3 spot));
            Vector3 expected = v.Foot + Quaternion.Euler(0f, v.transform.eulerAngles.y + 90f, 0f) * Vector3.forward * near;
            Assert.AreEqual(expected.x, spot.x, 0.03f);
            Assert.AreEqual(expected.z, spot.z, 0.03f);
            sb.AppendLine($"        첫 후보(오른쪽): ({spot.x:0.00}, {spot.z:0.00}) = 기대 ({expected.x:0.00}, {expected.z:0.00})");

            // 탔다 내리기: 보이는 3m 상자 밖에 선다
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle);
            Interactor.HandleRideToggle();
            AssertStandingSafe($"{Name(kind)} 평지", v);
            AssertOutsideVisibleBox($"{Name(kind)} 평지(오른쪽 후보)", v);

            // 오른쪽 후보를 상자 칸으로 막으면 왼쪽(차체 앞에서 반시계 90°)에 내린다 — 왼쪽 후보도 보이는 상자 밖이다
            PutPlayer(new Vector3(-30f, 0.02f, 46f), 90f);   // 상자를 놓을 칸에서 비킨다 (방금 그 후보에 내렸다)
            Inv.Add(ItemType.StorageBox, 1);
            // 후보 칸 중 트럭 발자국이 안 걸치는(= 설치물을 놓을 수 있는) 칸을 고른다 — 후보(중심에서 1.93m)의 바로 그 칸은 트럭 발자국(1.275)이 걸쳐 "트럭이 있는 칸" 이라 상자를 못 놓는다.
            Vector3Int cell = default;
            bool found = false;
            for (int dx = -1; dx <= 1 && !found; dx++)
            for (int dz = -1; dz <= 1 && !found; dz++)
            {
                int cx = Mathf.FloorToInt(expected.x) + dx, cz = Mathf.FloorToInt(expected.z) + dz;
                if (Vehicle.FootprintTouchesColumn(expected, Player.radius, cx, cz) && !Vehicle.FootprintTouchesColumn(v.Foot, v.Footprint, cx, cz)) { cell = new Vector3Int(cx, 0, cz); found = true; }
            }
            Assert.IsTrue(found, "무대: 후보에 걸치고 트럭에는 안 걸치는 칸");
            Assert.IsNotNull(Yard.InstallBox(cell), $"무대: 오른쪽 후보에 걸친 칸 {cell} 에 상자");
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle);
            Interactor.HandleRideToggle();
            AssertStandingSafe($"{Name(kind)} 오른쪽 막힘", v);
            AssertOutsideVisibleBox($"{Name(kind)} 오른쪽 막힘(왼쪽 후보)", v);
            Vector3 left = v.Foot + Quaternion.Euler(0f, v.transform.eulerAngles.y - 90f, 0f) * Vector3.forward * near;
            Assert.AreEqual(left.z, Player.transform.position.z, 0.05f, "오른쪽이 막혔는데 왼쪽에 내리지 않았다");
            sb.AppendLine($"        오른쪽 후보 칸 {cell} 에 상자 → 왼쪽 ({Player.transform.position.x:0.00}, {Player.transform.position.z:0.00}), 기대 ({left.x:0.00}, {left.z:0.00})");
            Debug.Log(sb.ToString());
            yield return null;
        }

        [UnityTest]
        public IEnumerator F_하차_자리는_29도_경사에서도_안전하다_위로_향해도_옆으로_향해도(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            float tan = Mathf.Tan(29f * Mathf.Deg2Rad), cos = Mathf.Cos(29f * Mathf.Deg2Rad), sin = Mathf.Sin(29f * Mathf.Deg2Rad);
            const float slopeX = 30f;
            SetSdf(RegionMin, RegionMax, (x, y, z) => Mathf.Min(y - F0, (y - F0 - tan * (x - slopeX)) * cos));
            yield return Settle();
            Vector3 normal = new Vector3(-sin, cos, 0f);

            foreach (float heading in new[] { 90f, 0f })   // 90 = 경사 위쪽(+x)으로 향함, 0 = 경사를 가로질러(+z) 향함
            {
                float y = F0 + tan * (42f - slopeX);
                var v = Place(kind, new Vector3(42f, y, 32f), heading, normal);
                Assert.IsTrue(v.Controller.isGrounded || Mathf.Abs(v.Foot.y - y) < 0.3f, "무대: 경사에 앉아야 한다");
                float py = GroundY(40.5f, 32f, y + 3f);
                PutPlayer(new Vector3(40.5f, py + 0.02f, 32f), heading);
                Interactor.HandleRideToggle();
                Assert.IsTrue(Player.IsRidingVehicle, $"방향 {heading}: 못 탔다");
                Interactor.HandleRideToggle();
                AssertStandingSafe($"{Name(kind)} 29도 경사 (차체 방향 {heading})", v);
                Assert.IsTrue(Garage.Remove(kind), "무대 정리: 철거");
            }
        }

        [UnityTest]
        public IEnumerator F_하차_자리는_좁은_갱도에서_옆이_벽이면_갱도_방향_앞뒤에_잡힌다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            // 폭 3.0 x 높이 3.5m 갱도에서 좌우 하차 후보는 벽에 막힌다.
            SetSdf(RegionMin, RegionMax, (x, y, z) =>
            {
                float dz = Mathf.Abs(z - 32f) - 1.5f;
                float dy = Mathf.Abs(y - (F0 + 1.75f)) - 1.75f;
                return -Mathf.Max(dz, dy);
            });
            yield return Settle();

            var v = Place(kind, new Vector3(40f, F0, 32f), 90f);
            PutPlayer(new Vector3(40f, F0 + 0.02f, 32f), 90f);   // 차 한가운데 (플레이어는 차를 통과한다)
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle);
            Interactor.HandleRideToggle();
            Vector3 spot = Player.transform.position;
            AssertStandingSafe($"{Name(kind)} 좁은 갱도", v);
            Debug.Log($"[검증] 좁은 갱도 하차 ({Name(kind)}): 차 {v.Foot:0.00} 방향 {v.HeadingDeg:0}, 자리 {spot:0.00} (뒤 = x 감소)");
            Assert.Less(Mathf.Abs(spot.z - 32f), 0.5f, "갱도 가운데 줄에 내려야 한다 (옆은 벽)");
            Assert.Less(spot.x, v.Foot.x - 1.5f, "갱도 방향 뒤쪽에 내려야 한다");
        }

        [UnityTest]
        public IEnumerator F_하차_자리가_사방으로_막혀도_거부하지_않고_차_안에_내려_주며_내린_뒤엔_철거할_수_있다_벽장과_수직_갱도_바닥(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            // ① 3 x 3.5 x 3m 벽장에 트럭은 들어가고 네 하차 후보는 벽에 걸린다.
            Func<float, float, float, float> closet = (x, y, z) =>
                -Mathf.Max(Mathf.Abs(x - 41.5f) - 1.5f, Mathf.Max(Mathf.Abs(y - (F0 + 1.75f)) - 1.75f, Mathf.Abs(z - 32f) - 1.5f));
            SetSdf(RegionMin, RegionMax, closet);
            yield return Settle();

            var v = Place(kind, new Vector3(41.5f, F0, 32f), 90f);
            PutPlayer(new Vector3(41.5f, F0 + 0.02f, 32f), 90f);
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle, "벽장 안에서 못 탔다");
            Assert.IsFalse(Garage.TryFindDismountSpot(v, Player.radius, Player.standHeight, out _), "무대: 사방이 막혀 정상 하차 후보가 하나도 없어야 한다");

            Hud.HideBlocker();
            Interactor.HandleRideToggle();
            Vector3 spot = Player.transform.position;
            Debug.Log($"[검증] 벽장 하차 ({Name(kind)}): 탑승 {Player.IsRiding}, 자리 {spot:0.00} (차 발 {v.Foot:0.00}), 안내 \"{Hud.BlockerText}\", CC 켜짐 {PlayerCc.enabled}");
            Assert.IsFalse(Player.IsRiding, "내릴 자리가 없다고 거부했다 — 탑승 중엔 굴착 · 철거가 막혀 있어 갇힌다");
            Assert.IsFalse(v.IsRidden);
            Assert.IsTrue(PlayerCc.enabled);
            Assert.Less(Vector3.Distance(spot, v.Foot), 0.05f, "최후 수단 자리는 차 안(좌석)이다");
            Assert.AreEqual(VehicleYard.CrampedDismountNotice, Hud.BlockerText);

            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.DemolitionMode, "내린 뒤에도 철거 모드가 안 켜진다");
            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Garage.CanRemove(kind, out string why), $"내린 뒤 차를 걷을 수 없다 — {why}");
            Assert.IsTrue(Garage.Remove(kind), "무대 정리: 철거");
            PutPlayer(new Vector3(25f, F0 + 0.02f, 26f), 90f);   // 최후 수단 하차로 차 자리에 서 있다 — 다음 설치 자리에서 비킨다

            // ② 지름 3.1 의 수직 드릴 갱도 바닥 (반지름 1.55) — 트럭 발자국 1.275 가 들어가고 하차 후보(중심에서 1.93m)는 벽 속이다. 수직이라 후진으로도 못 나온다.
            const float cx = 41.5f, cz = 32f, shaftR = 1.55f;
            SetSdf(RegionMin, RegionMax, (x, y, z) => Mathf.Min(shaftR - Mathf.Sqrt((x - cx) * (x - cx) + (z - cz) * (z - cz)), y - F0));
            yield return Settle();
            v = Place(kind, new Vector3(cx, F0, cz), 90f);
            PutPlayer(new Vector3(cx, F0 + 0.02f, cz), 90f);
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle, "수직 갱도 바닥에서 못 탔다");
            Assert.IsFalse(Garage.TryFindDismountSpot(v, Player.radius, Player.standHeight, out _), "무대: 수직 갱도에는 정상 하차 후보가 없어야 한다");
            Hud.HideBlocker();
            Interactor.HandleRideToggle();
            Debug.Log($"[검증] 수직 갱도 바닥 하차 ({Name(kind)}): 탑승 {Player.IsRiding}, 자리 {Player.transform.position:0.00} (차 발 {v.Foot:0.00}), 안내 \"{Hud.BlockerText}\"");
            Assert.IsFalse(Player.IsRiding, "수직 갱도 바닥에서 못 내린다 — 소프트락");
            Assert.IsTrue(PlayerCc.enabled);
            Assert.Less(Vector3.Distance(Player.transform.position, v.Foot), 0.05f);
            Assert.AreEqual(VehicleYard.CrampedDismountNotice, Hud.BlockerText);
            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.DemolitionMode);
        }

        // ═══ E 인벤 ═══

        static float PreferredWidth(Text text) => text.preferredWidth;

        [UnityTest]
        public IEnumerator E_트럭_인벤_창은_50칸_100칸_헤더와_행이_패널_안에_들고_가득_채워도_넣고_꺼낸다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            var v = Place(kind, new Vector3(-30f, 0f, 46f), 90f);
            PutPlayer(new Vector3(-30f - v.Footprint - 1.5f, 0.02f, 46f), 90f);
            Aim(new Vector3(-40f, 0f, 52f));   // 차를 안 겨눈다 — 범위로만 고른다
            var view = bootstrap.MachineView;
            int slots = VehicleSpec.SlotCount(kind), capacity = VehicleSpec.Capacity(kind);

            Interactor.HandleInteract();
            Assert.IsTrue(view.IsOpen, "3m 안 E 가 인벤을 안 열었다");
            Assert.AreSame(v, Interactor.OpenVehicle);
            string emptyHeader = view.HeaderText;
            StringAssert.Contains(Name(kind), emptyHeader);
            StringAssert.Contains($"(0/{slots}칸)", emptyHeader, "헤더에 차량 칸 수가 안 든다");

            // 광석 종류마다 한 칸 이상 섞어 가득 채운다 (가득 = 칸 수 x 100개)
            foreach (var ore in ItemDatabase.Ores) v.Inventory.Add(ore, 400);
            v.Inventory.Add(ItemType.CopperOre, capacity);   // 남은 자리를 구리로
            Assert.AreEqual(capacity, v.Inventory.TotalCount(), "무대: 가득 차야 한다");
            Assert.AreEqual(slots, v.Inventory.UsedSlots(), "무대: 모든 칸이 차야 한다");
            Inv.Add(ItemType.IronOre, 250);
            view.Refresh();
            string fullHeader = view.HeaderText;

            // 헤더 · 행 글자가 패널 안에 든다 (한 줄 — 넘치면 줄바꿈이 아니라 잘린다)
            var panel = view.transform.Find("StoragePanel");
            Assert.IsNotNull(panel, "무대: StoragePanel");
            var header = panel.Find("Header").GetComponent<Text>();
            var headerRect = (RectTransform)header.transform;
            float headerWidth = PreferredWidth(header), headerSpace = headerRect.rect.width;
            Debug.Log($"[검증] E 인벤 창 ({Name(kind)}, {slots}칸): 비었을 때 \"{emptyHeader}\" / 가득 \"{fullHeader}\", 헤더 글자폭 {headerWidth:0}px / 헤더 칸 {headerSpace:0}px, 패널 {view.PanelSize.x:0} x {view.PanelSize.y:0}px, 행 {view.RowCount}개");
            StringAssert.Contains($"{capacity:N0}/{capacity:N0}개", fullHeader);
            StringAssert.Contains($"({slots}/{slots}칸)", fullHeader);
            Assert.LessOrEqual(headerWidth, headerSpace, $"헤더 글자({headerWidth:0}px)가 칸({headerSpace:0}px)보다 넓다 — 잘린다");
            Assert.LessOrEqual(view.PanelSize.y, 1080f, "패널이 화면(1080) 밖으로 넘친다");
            foreach (var ore in ItemDatabase.Ores)
            {
                var row = panel.Find($"Row_{ore}").GetComponent<Text>();
                Assert.LessOrEqual(PreferredWidth(row), ((RectTransform)row.transform).rect.width, $"{ore} 행 글자가 칸보다 넓다: \"{view.RowText(ore)}\"");
            }

            // 가득 찬 차에 넣기는 막히고(남은 자리 0) 꺼내기는 된다: 구리 전부 꺼내기 → 플레이어 인벤 칸 한도까지만
            Inv.Clear();
            Inv.Add(ItemType.CopperOre, 99);
            view.Refresh();
            Assert.IsFalse(view.PutAllButton(ItemType.CopperOre).interactable, "가득 찬 차인데 넣기가 눌린다");
            Assert.IsTrue(view.TakeAllButton(ItemType.CopperOre).interactable, "꺼내기가 막혔다");
            int truckCopperBefore = v.Inventory.TotalCount(ItemType.CopperOre);
            view.TakeAllButton(ItemType.CopperOre).onClick.Invoke();
            int moved = Inv.TotalCount(ItemType.CopperOre) - 99;
            Debug.Log($"[검증] E 인벤 꺼내기 ({Name(kind)}): 차 구리 {truckCopperBefore:N0}개 → 전부 꺼내기 → 플레이어 +{moved:N0}개 (플레이어 인벤 {Inv.SlotCount}칸 · 한도 {Inv.Capacity:N0}개), 차에 남은 구리 {v.Inventory.TotalCount(ItemType.CopperOre):N0}개");
            Assert.AreEqual(Inv.Capacity, Inv.TotalCount(), "플레이어 인벤이 가득 차지 않았다 (칸 한도까지 꺼내야 한다)");
            Assert.AreEqual(truckCopperBefore - moved, v.Inventory.TotalCount(ItemType.CopperOre), "꺼낸 만큼만 차에서 줄어야 한다 (복제·소실 없음)");
            Assert.Greater(v.Inventory.TotalCount(ItemType.CopperOre), 0, "무대: 한도 때문에 차에 구리가 남아야 한다");

            // 닫는다
            Interactor.HandleInteract();
            Assert.IsFalse(view.IsOpen);
            yield return null;
        }

        [UnityTest]
        public IEnumerator E_트럭은_차체_가장자리_3m_경계에서_열리고_밖은_안_열리며_달리는_트럭은_거부하고_탑승_중_E는_그_트럭이다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            var v = Place(kind, new Vector3(-30f, 0f, 46f), 90f);
            float foot = v.Footprint;
            Aim(new Vector3(-40f, 0f, 52f));

            // 가장자리 2.9m(중심에서 4.175m): 열린다. 3.1m: 안 열린다 (발 기준 3m 였다면 둘 다 밖이다).
            PutPlayer(new Vector3(-30f - foot - 2.9f, 0.02f, 46f), 90f);
            Aim(new Vector3(-40f, 0f, 52f));
            Assert.AreEqual($"[E] {Name(kind)}   [F] 탑승", Interactor.InteractHint());
            Interactor.HandleInteract();
            Assert.IsTrue(bootstrap.MachineView.IsOpen, "가장자리 2.9m 인데 인벤이 안 열렸다");
            Assert.AreSame(v, Interactor.OpenVehicle);
            Interactor.HandleInteract();
            Assert.IsFalse(bootstrap.MachineView.IsOpen);

            PutPlayer(new Vector3(-30f - foot - 3.1f, 0.02f, 46f), 90f);
            Aim(new Vector3(-40f, 0f, 52f));
            Interactor.HandleInteract();
            Assert.IsFalse(bootstrap.MachineView.IsOpen, "가장자리 3.1m 인데 인벤이 열렸다");

            // 달리는 중: E 거부 + 안내, 힌트는 [F] 탑승 뿐
            PutPlayer(new Vector3(-30f - foot - 1.5f, 0.02f, 46f), 90f);
            v.Input = Forward();
            Steps(24);
            v.Input = default;
            Assert.IsTrue(v.IsMoving, $"무대: 달리는 중이어야 한다 ({v.Speed:0.00} m/s)");
            PutPlayer(new Vector3(v.Foot.x - foot - 1.5f, 0.02f, 46f), 90f);
            Aim(new Vector3(-40f, 0f, 52f));
            Hud.HideBlocker();
            Interactor.HandleInteract();
            string hint = Interactor.InteractHint();
            Debug.Log($"[검증] E 달리는 {Name(kind)} ({v.Speed:0.0} m/s): 안내 \"{Hud.BlockerText}\", 힌트 \"{hint}\", 인벤 열림 {bootstrap.MachineView.IsOpen}");
            Assert.IsFalse(bootstrap.MachineView.IsOpen, "달리는 차량 인벤이 열렸다");
            StringAssert.Contains("달리는 중", Hud.BlockerText);
            Assert.AreEqual("[F] 탑승", hint, "달리는 차량에 [E] 힌트가 떴다");
            Steps(90);
            Assert.IsFalse(v.IsMoving);

            // 탑승 중 E = 그 트럭 인벤 (탑승 유지, 운전 입력 0)
            Interactor.HandleRideToggle();
            Assert.IsTrue(Player.IsRidingVehicle);
            Interactor.UpdateVehicleInput(Vector2.up);
            Interactor.HandleInteract();
            Assert.IsTrue(bootstrap.MachineView.IsOpen && Interactor.OpenVehicle == v, "탑승 중 E 가 그 트럭의 인벤을 안 열었다");
            Assert.AreEqual(default(Vector2), v.Input.Move, "인벤을 열기 직전 운전 입력을 0 으로 내려야 한다");
            Assert.IsTrue(Player.IsRiding && v.IsRidden);
            Interactor.HandleRideToggle();   // 열린 채 F: 내리면서 창도 닫힌다
            Assert.IsFalse(Player.IsRiding);
            Assert.IsFalse(bootstrap.MachineView.IsOpen, "내렸는데 차량 인벤 창이 남았다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 가상_키보드의_F_W_E_F는_트럭도_실제_Update_경로로_타고_달리고_인벤을_열고_내린다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            var settings = InputSystem.settings;
            var previousBackground = settings.backgroundBehavior;
            var previousEditorBehavior = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var keyboard = InputSystem.AddDevice<Keyboard>("TruckTestKeyboard");
            try
            {
                keyboard.MakeCurrent();
                Assert.AreSame(keyboard, Keyboard.current, "무대: 가상 키보드가 현재 키보드여야 한다");

                var v = Place(kind, new Vector3(-30f, 0f, 46f), 90f);
                PutPlayer(new Vector3(-33.0f, 0.02f, 46f), 90f);   // 차체 가장자리에서 1.7m — 시선 +x(90) — FirstPersonController 는 꺼 둬 시선이 고정이다
                Aim(new Vector3(-40f, 0f, 50f));
                Interactor.enabled = true;
                Garage.enabled = true;
                yield return null;

                void Hold(params Key[] keys) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));

                Hold(Key.F); yield return null; Hold(); yield return null;
                Assert.IsTrue(Player.IsRidingVehicle && v.IsRidden, "가상 키보드 F 가 트럭 탑승을 못 시켰다 (Update 의 fKey 경로)");
                Assert.AreEqual(DriveHint, Hud.BlockerText);
                Player.RestoreLook(90f, 0f);

                var intervals = new List<double>();
                Hold(Key.W);
                yield return null;
                double last = Time.realtimeSinceStartupAsDouble;
                for (int i = 0; i < 200; i++)
                {
                    yield return null;
                    double now = Time.realtimeSinceStartupAsDouble;
                    intervals.Add((now - last) * 1000.0);
                    last = now;
                }
                float speedW = v.Speed;
                intervals.Sort();
                double p50 = intervals[intervals.Count / 2], p95 = intervals[(int)(intervals.Count * 0.95)], max = intervals[intervals.Count - 1];
                Debug.Log($"[검증] 가상 키보드 ({Name(kind)}): W 200프레임 뒤 {speedW:0.0} m/s, x {v.Foot.x:0.0}, 막힘 {v.Blocked}, 실제 프레임 간격 p50 {p50:0.00}ms p95 {p95:0.00}ms 최대 {max:0.00}ms (예산 16.67)");
                Assert.AreEqual(VehicleSpec.MaxSpeed(kind), speedW, 0.1f, "가상 키보드 W 로 트럭이 전속이 안 난다 (ReadDriveKeys 경로)");
                Assert.AreEqual(0f, Mathf.Abs(Mathf.DeltaAngle(90f, v.HeadingDeg)), 2f, "W 만 눌렀는데 방향이 틀어졌다");
                Assert.Less((Player.transform.position - v.Foot).magnitude, 0.001f, "달리는 중 카메라가 트럭을 놓쳤다");

                Hold();
                for (int i = 0; i < 200; i++) yield return null;
                Assert.AreEqual(0f, v.Speed, 0.05f, "손을 뗐는데 트럭이 안 선다");

                Hold(Key.E); yield return null; Hold(); yield return null;
                Assert.IsTrue(bootstrap.MachineView.IsOpen && Interactor.OpenVehicle == v, "가상 키보드 E 가 트럭 인벤을 못 열었다");
                StringAssert.Contains($"({0}/{VehicleSpec.SlotCount(kind)}칸)", bootstrap.MachineView.HeaderText);
                Hold(Key.E); yield return null; Hold(); yield return null;
                Assert.IsFalse(bootstrap.MachineView.IsOpen);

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

        // ═══ 세 대 동시 · 큰 CC 의 지형 변경 ═══

        /// <summary>종류마다 지상 평지에 한 줄로 세운다 (ATV x=-44, 소형 x=-34, 대형 x=-24 — 발자국이 겹치지 않는다).</summary>
        static Vector3 ParkSpot(VehicleKind kind) =>
            kind == VehicleKind.Atv ? new Vector3(-44f, 0f, 46f) : kind == VehicleKind.SmallTruck ? new Vector3(-34f, 0f, 46f) : new Vector3(-24f, 0f, 46f);

        [UnityTest]
        public IEnumerator 세_대가_다_놓인_채_한_대씩_탑승_운전_하차_철거_재설치를_되풀이해도_아이템_위치_점유가_어긋나지_않는다()
        {
            foreach (var kind in AllKinds) Place(kind, ParkSpot(kind), 90f);
            Assert.AreEqual(3, Garage.PlacedCount, "무대: 세 대 동시");
            Interactor.demolitionDelaySeconds = 0f;
            var log = new StringBuilder("[검증] 세 대 동시 반복 (탑승 → 운전 → 달리는 중 하차 → 철거 → 재설치)\n");
            var stopped = AllKinds.ToDictionary(k => k, k => Garage.Get(k).Foot);

            for (int cycle = 0; cycle < 2; cycle++)
            foreach (var kind in AllKinds)
            {
                var v = Garage.Get(kind);
                Vector3 parkedAt = v.Foot;
                // 탑승: 차 뒤쪽(-x) 2.5m 에 서서 몸통을 겨눈다
                PutPlayer(new Vector3(v.Foot.x - v.Footprint - 1.5f, 0.02f, 46f), 90f);
                Aim(v.Foot + Vector3.up * 0.9f);
                Interactor.HandleRideToggle();
                Assert.IsTrue(Player.IsRidingVehicle && v.IsRidden, $"주기 {cycle} {Name(kind)}: 못 탔다");
                foreach (var other in AllKinds) if (other != kind) Assert.IsFalse(Garage.Get(other).IsRidden, "다른 차가 탔다고 믿는다");

                // 운전 (시선 +x). 앞차에 박기 전에 멈출 만큼만: ATV 는 1초(가속 8 m/s² → 4m, 앞의 소형 트럭까지 7.9m), 트럭은 1.5초.
                Player.RestoreLook(90f, 0f);
                int driveFrames = kind == VehicleKind.Atv ? 60 : 90;
                for (int i = 0; i < driveFrames; i++) { Interactor.UpdateVehicleInput(Vector2.up); Garage.Step(Dt); }
                float moved = v.Foot.x - parkedAt.x;
                foreach (var other in AllKinds)
                {
                    if (other == kind) continue;
                    var o = Garage.Get(other);
                    Assert.Less((o.Foot - stopped[other]).magnitude, 0.01f, $"주기 {cycle}: {Name(kind)} 운전 중 서 있는 {Name(other)} 가 밀렸다");
                    float dx = v.Foot.x - o.Foot.x, dz = v.Foot.z - o.Foot.z;
                    Assert.GreaterOrEqual(Mathf.Sqrt(dx * dx + dz * dz) - (v.Footprint + o.Footprint), -0.005f, $"주기 {cycle}: {Name(kind)} 가 {Name(other)} 를 파고들었다");
                }

                // 달리는 중 하차 → 멈춘 자리 기록 → 철거(예약 0초) → 아이템 확인 → 같은 자리에 재설치
                Interactor.HandleRideToggle();
                Assert.IsFalse(Player.IsRiding, $"주기 {cycle} {Name(kind)}: 못 내렸다");
                Assert.AreEqual(0f, v.Speed, 0.0001f);
                Steps(20);
                Vector3 endAt = v.Foot;
                PutPlayer(new Vector3(endAt.x - v.Footprint - 1.5f, 0.02f, 46f), 90f);
                Aim(endAt + Vector3.up * 0.9f);
                Interactor.ToggleDemolitionMode();
                Assert.IsTrue(Interactor.DemolitionMode, $"주기 {cycle} {Name(kind)}: 철거 모드가 안 켜진다");
                Interactor.HandleDemolitionClick();
                Interactor.TickPendingRemovals();
                Interactor.ToggleDemolitionMode();
                Assert.IsFalse(v.IsPlaced, $"주기 {cycle} {Name(kind)}: 안 걷혔다");
                Assert.AreEqual(1, Inv.TotalCount(ItemDatabase.ItemOf(kind)), $"주기 {cycle} {Name(kind)}: 아이템이 인벤으로 안 돌아왔다");
                Assert.AreEqual(2, Garage.PlacedCount);

                PutPlayer(new Vector3(endAt.x - 6f, 0.02f, 52f), 90f);   // 설치 자리에서 비킨다
                Assert.IsTrue(Garage.Install(kind, new Vector3(parkedAt.x, 0f, parkedAt.z), 90f), $"주기 {cycle} {Name(kind)}: 재설치 거부");
                Steps(40);
                Assert.AreEqual(3, Garage.PlacedCount);
                Assert.AreEqual(0, Inv.TotalCount(ItemDatabase.ItemOf(kind)), "재설치가 아이템을 안 썼다");
                stopped[kind] = v.Foot;
                log.AppendLine($"        주기 {cycle} {Name(kind),-5}: 운전 {driveFrames / 60f:0.0}초 {moved:0.0}m, 하차로 선 자리까지 {endAt.x - parkedAt.x:0.0}m, 철거·재설치 뒤 {v.Foot:0.00}");
            }
            Debug.Log(log.ToString());
            foreach (var kind in AllKinds)
            {
                Assert.IsTrue(Garage.IsPlaced(kind));
                Assert.IsFalse(Garage.Get(kind).IsRidden);
                Assert.AreEqual(0, Inv.TotalCount(ItemDatabase.ItemOf(kind)), $"{Name(kind)} 아이템이 복제됐다");
            }
            Assert.IsFalse(Player.IsRiding);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 세_대_중_한_대만_달릴_때_VehicleYard_Step_비용은_예산_안이고_할당이_없다()
        {
            foreach (var kind in AllKinds) Place(kind, ParkSpot(kind), 90f);
            // 달리는 차는 대형 트럭 (서쪽 -x 를 향해 달려 ATV·소형 트럭 쪽으로 가다 막히면 도로 돌아온다)
            var runner = Garage.Get(VehicleKind.LargeTruck);
            runner.Seat(new Vector3(-10f, 0.05f, 46f), 90f);   // 동쪽으로 달리는 빈 땅
            Steps(10);
            runner.Input = Forward();

            const int warm = 120, n = 600;
            var times = new double[n];
            double freq = Stopwatch.Frequency / 1e6;
            long bytes0 = 0;
            for (int f = -warm; f < n; f++)
            {
                if (f % 150 == 0 && f >= 0) { runner.Seat(new Vector3(-10f, 0.05f, 46f), 90f); runner.Input = Forward(); }
                if (f == 0) bytes0 = GC.GetAllocatedBytesForCurrentThread();
                long t0 = Stopwatch.GetTimestamp();
                Garage.Step(Dt);
                double us = (Stopwatch.GetTimestamp() - t0) / freq;
                if (f >= 0) times[f] = us;
            }
            double allocPerStep = (GC.GetAllocatedBytesForCurrentThread() - bytes0) / (double)n;
            double sum = 0; foreach (var t in times) sum += t;
            Array.Sort(times);
            double avg = sum / n, p99 = times[(int)(n * 0.99)];
            Debug.Log($"[검증] 차량 Step CPU (세 대 놓임: 대형 트럭 달림 + ATV·소형 트럭 정지, 실제 부트스트랩 월드): 평균 {avg:0.0}µs / p99 {p99:0.0}µs / 최대 {times[n - 1]:0.0}µs, 틱당 할당 {allocPerStep:0.0}B " +
                      $"(프레임 예산 16.67ms 의 {avg / 16670.0 * 100.0:0.00}%; 다른 Unity 가 동시에 돌면 p99·최대가 튄다 — 평균을 본다)");
            Assert.Less(avg, 500.0, "평균 Step 비용");
            Assert.LessOrEqual(allocPerStep, 8.0, "달리는 동안 틱당 할당 (GC 0)");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 서_있는_트럭_밑의_지형을_파내면_재안착하고_껍질을_뚫지_않는다_큰_캡슐도(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            // 평지(바닥 F0) 위에 서 있는 트럭 밑을 반지름 3m · 깊이 3m 로 파낸다 (굴착은 허용 — 차는 중력으로 재안착한다). 반지름 1.225 의 큰 캡슐이 구덩이 바닥에 얹히고 껍질을 뚫지 않아야 한다.
            SetSdf(RegionMin, RegionMax, (x, y, z) => y - F0);
            yield return Settle();
            var v = Place(kind, new Vector3(41.5f, F0, 32f), 90f);
            float skin = VehicleSpec.SkinWidth(kind);
            Assert.AreEqual(F0 + skin, v.Foot.y, 0.06f, "무대: 평지에 앉았다");
            Steps(10);
            int ticksStanding = v.TickCount;
            Steps(30);
            Assert.AreEqual(ticksStanding, v.TickCount, "서 있는 차가 Tick 을 돈다");

            const float craterR = 3f, craterDepth = 3f;
            SetSdf(RegionMin, RegionMax, (x, y, z) =>
            {
                float r = Mathf.Sqrt((x - 41.5f) * (x - 41.5f) + (z - 32f) * (z - 32f));
                float crater = Mathf.Min(craterR - r, y - (F0 - craterDepth));   // 원통 구덩이: 바닥 F0-3
                return Mathf.Max(y - F0, crater);
            });
            yield return Settle();
            float lowest = v.Foot.y;
            for (int i = 0; i < 90; i++)
            {
                Garage.Step(Dt);
                lowest = Mathf.Min(lowest, v.Foot.y);
            }
            Debug.Log($"[검증] 서 있는 {Name(kind)} 밑 구덩이(반지름 {craterR} 깊이 {craterDepth}): 발 y {F0 + skin:0.00} → {v.Foot.y:0.00} (가장 낮은 y {lowest:0.00}, 구덩이 바닥 {F0 - craterDepth:0.00}), 접지 {v.Controller.isGrounded}, 막힘 {v.Blocked}");
            Assert.Less(v.Foot.y, F0 - craterDepth + 0.5f, "구덩이 바닥까지 못 내려앉았다");
            Assert.GreaterOrEqual(lowest, F0 - craterDepth - 0.05f, "구덩이 바닥 껍질을 뚫고 더 떨어졌다");
            Assert.IsTrue(v.Controller.isGrounded, "내려앉은 뒤 접지가 아니다");
            int ticks = v.TickCount;
            Steps(30);
            Assert.AreEqual(ticks, v.TickCount, "재안착한 차가 계속 Tick 을 돈다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 평탄화는_트럭_캡슐과_겹치면_거부하고_트럭이_비키면_다듬는다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            yield return BuildRoom();
            bootstrap.Miner.pickaxe = PickaxeTier.Steel;
            Inv.SetSlot(0, ItemType.Flattener, 1);
            Hotbar.Select(0);

            // 3x3 칸 얕은 웅덩이(0.4m) — 가운데 칸을 평탄화하면 바닥이 0.4m 오른다. 트럭(발자국 2.55)은 웅덩이 가운데에 앉는다 (웅덩이 폭 3m 안)
            var target = new Vector3Int(30, FloorY, 31);
            for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            for (int column = 0; column < 4; column++)
                CellStage.Bump(World, new Vector3Int(target.x + dx, FloorY, target.z + dz), column, -0.4f);
            yield return Settle();
            var v = Place(kind, new Vector3(target.x + 0.5f, FloorY - 0.4f, target.z + 0.5f));
            Debug.Log($"[검증] 웅덩이 속 {Name(kind)}: 발 y={v.Foot.y:0.000} (웅덩이 바닥 {FloorY - 0.4f:0.00} + skin {VehicleSpec.SkinWidth(kind):0.00})");
            Assert.AreEqual(FloorY - 0.4f + VehicleSpec.SkinWidth(kind), v.Foot.y, 0.06f, "무대: 트럭이 웅덩이 바닥에 앉았다");

            void AimAtPit()
            {
                AimRig.AimAtFloor(bootstrap, target, Facing.East);
                AimRig.LookAt(bootstrap, new Vector3(target.x + 0.5f, target.y - 0.4f, target.z + 0.5f));
            }

            AimAtPit();
            Assert.IsTrue(Interactor.TryGetAimCell(out var aimed), "조준 칸이 없다 — 무대 문제");
            Assert.AreEqual(target, aimed, "무대: 조준 칸");

            var before = (ushort[])World.Field.Density.Clone();
            Interactor.TryGetPlan(out var plan);
            Assert.IsFalse(plan.Allowed, "트럭이 웅덩이에 서 있는데 평탄화 계획이 허용됐다");
            Assert.AreEqual(TerrainFlattener.VehicleInTheWayReason, plan.Reason);
            int pressed0 = Interactor.flattenedCells;
            Interactor.HandlePlace();
            World.FlushDirtyChunks();
            Assert.AreEqual(pressed0, Interactor.flattenedCells, "거부됐는데 칸이 다듬어졌다");
            Assert.AreEqual(TerrainFlattener.VehicleInTheWayReason, Hud.BlockerText, "Q 안내 문구");
            Assert.IsTrue(before.SequenceEqual(World.Field.Density), "거부했는데 지형이 바뀌었다 (원자성)");
            Debug.Log($"[검증] 평탄화 vs {Name(kind)}: \"{plan.Reason}\" (Q 안내 \"{Hud.BlockerText}\", 지형 {before.Length:N0}표본 불변)");

            // 트럭이 방 서쪽 끝으로 비키면 같은 칸이 다듬어진다
            v.Seat(new Vector3(25.5f, FloorY + VehicleSpec.SkinWidth(kind), 27.5f), 90f);
            Steps(10);
            AimAtPit();
            Assert.IsTrue(Interactor.TryGetAimCell(out aimed), "조준 칸이 없다 — 무대 문제");
            Interactor.TryGetPlan(out var plan2);
            Assert.IsTrue(plan2.Allowed, $"트럭이 비켰는데 거부 — {plan2.Reason}");
            Interactor.HandlePlace();
            World.FlushDirtyChunks();
            Assert.AreEqual(pressed0 + 1, Interactor.flattenedCells, "트럭이 비켰는데 안 다듬어졌다");
            Assert.IsFalse(before.SequenceEqual(World.Field.Density), "다듬었는데 지형이 그대로다");
        }

        [UnityTest]
        public IEnumerator 차량_충돌_캡슐은_종류의_크기다_트럭은_반지름_1점30_높이_3점10_발_skin_아래에서_시작한다_ATV_반지름이_아니다()
        {
            // 평탄화 거부·광맥 훅이 쓰는 캡슐(VehicleYard.CapsuleOf / Capsules / CapsulesNear)의 크기를 종류마다 못 박는다 — 트럭 캡슐이 ATV 반지름(0.85)으로 만들어지면 아래 고리 시험 전에 여기서 걸린다.
            yield return BuildRoom();
            var expected = new Dictionary<VehicleKind, (float radius, float height)>
            {
                { VehicleKind.Atv, (1.04f, 2.08f) },
                { VehicleKind.SmallTruck, (1.30f, 3.10f) },
                { VehicleKind.LargeTruck, (1.30f, 3.10f) },
            };
            float x = 24f;
            foreach (var kind in AllKinds)
            {
                var v = Place(kind, new Vector3(x, FloorY, 31.5f));
                x += 8f;
                var capsule = VehicleYard.CapsuleOf(v);
                Assert.IsTrue(capsule.Present, $"{Name(kind)}: 캡슐이 없다");
                Assert.AreEqual(expected[kind].radius, capsule.Radius, 1e-3f, $"{Name(kind)}: 캡슐 반지름 (E/2 = r + skin)");
                Assert.AreEqual(expected[kind].height, capsule.Height, 1e-3f, $"{Name(kind)}: 캡슐 높이 (CC 높이 + 2 skin)");
                Assert.AreEqual(v.Foot.y - VehicleSpec.SkinWidth(kind), capsule.Foot.y, 1e-3f, $"{Name(kind)}: 캡슐 발은 차 발 skin 아래");
                Assert.AreEqual(v.Foot.x, capsule.Foot.x, 1e-3f); Assert.AreEqual(v.Foot.z, capsule.Foot.z, 1e-3f);
            }
            var all = new List<PlayerCapsule>();
            Assert.AreEqual(3, Garage.Capsules(all));
            var radii = all.Select(c => c.Radius).OrderBy(r => r).ToArray();
            Assert.AreEqual(1.04f, radii[0], 1e-3f, "Capsules() 목록의 가장 작은 반지름(ATV)");
            Assert.AreEqual(1.30f, radii[1], 1e-3f, "Capsules() 목록의 반지름(소형 트럭)");
            Assert.AreEqual(1.30f, radii[2], 1e-3f, "Capsules() 목록의 반지름(대형 트럭)");
            Assert.AreEqual(1, Garage.CapsulesNear(Garage.Get(VehicleKind.LargeTruck).Foot, 0.5f, all), "대형 트럭 발 위치에서 0.5m 안의 캡슐은 대형 트럭뿐이다");
            Assert.AreEqual(1.30f, all[0].Radius, 1e-3f);
            Debug.Log("[검증] 차량 충돌 캡슐 — ATV 반지름 1.040 / 높이 2.08, 소형·대형 트럭 반지름 1.300 / 높이 3.10, 발은 차 발 skin 아래");
        }

        [UnityTest]
        public IEnumerator 평탄화는_채울_자리가_트럭_발자국_반지름_안쪽이면_거부한다_ATV_반지름_밖의_바깥_고리도_트럭은_거부하고_ATV_는_허용한다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            // 위 시험은 트럭을 웅덩이 정중앙(채울 칸 위)에 앉혀서 어떤 반지름이든 거부된다. 여기서는 채울 칸 가장자리에서 일정 거리 d 만큼 떨어진 곳에 트럭을 앉혀 "고리" 를 잰다.
            // 트럭이 웅덩이 바닥(채울 높이보다 0.4m 아래)에 서 있으면 채움 상자 윗면(바닥 FloorY − 0.05)과 캡슐 아래 구 중심의 높이 차 dy 는 트럭 0.925 / ATV 0.50 이다. 구와 상자가 겹치려면
            // d² + dy² < r² 이다 → 트럭(r 1.275)은 d < 0.877, ATV(r 0.85)는 d < 0.687. 그래서 d = 0.55 는 둘 다 거부, **d = 0.78 은 트럭만 거부(ATV 반지름이었다면 허용)**, d = 1.05 는 둘 다 허용이다.
            yield return BuildRoom();
            bootstrap.Miner.pickaxe = PickaxeTier.Steel;
            Inv.SetSlot(0, ItemType.Flattener, 1);
            Hotbar.Select(0);

            // 웅덩이 5x3 칸(x 29~33, z 30~32), 깊이 0.4m. 채울 칸은 (30, FloorY, 31) = x 30~31, z 31~32 — 차는 이 칸의 동쪽 가장자리(x=31)에서 d 만큼 동쪽, z 31.5 에 앉는다.
            for (int cx = 29; cx <= 33; cx++)
            for (int cz = 30; cz <= 32; cz++)
            for (int column = 0; column < 4; column++)
                CellStage.Bump(World, new Vector3Int(cx, FloorY, cz), column, -0.4f);
            yield return Settle();
            var target = new Vector3Int(30, FloorY, 31);
            float pitFloor = FloorY - 0.4f;

            bool AllowedWithVehicleAt(VehicleKind who, float d, out string reason)
            {
                var vv = Garage.Get(who);
                if (vv.IsPlaced) vv.Seat(new Vector3(31f + d, pitFloor + VehicleSpec.SkinWidth(who), 31.5f), 90f);
                else Place(who, new Vector3(31f + d, pitFloor, 31.5f));
                Steps(15);
                Assert.IsTrue(Garage.IsPlaced(who));
                Assert.AreEqual(31f + d, vv.Foot.x, 0.02f, $"무대: {Name(who)} 가 x={31f + d:0.00} 에 앉았다");
                AimRig.AimAtFloor(bootstrap, target, Facing.East);
                AimRig.LookAt(bootstrap, new Vector3(target.x + 0.5f, target.y - 0.4f, target.z + 0.5f));
                Assert.IsTrue(Interactor.TryGetAimCell(out var aimed), "조준 칸이 없다 — 무대 문제");
                Assert.AreEqual(target, aimed, "무대: 조준 칸");
                Interactor.TryGetPlan(out var plan);
                reason = plan.Reason;
                return plan.Allowed;
            }

            var before = (ushort[])World.Field.Density.Clone();
            var sb = new StringBuilder($"[검증] 평탄화 vs 차량 고리 (채울 칸 가장자리에서 d 만큼 동쪽, 웅덩이 바닥에 앉음) — 기대 문턱: {Name(kind)} d < 0.877 / ATV d < 0.687\n");
            var failures = new List<string>();
            foreach (float d in new[] { 0.55f, 0.83f, 1.05f })
            {
                bool allowed = AllowedWithVehicleAt(kind, d, out string reason);
                sb.AppendLine($"        {Name(kind)} d={d:0.00}: {(allowed ? "허용" : $"거부 \"{reason}\"")}");
                if (d < 0.85f && allowed) failures.Add($"{Name(kind)} d={d:0.00}: 캡슐(반지름 1.275)이 채울 칸에 겹치는데 평탄화가 허용됐다");
                if (!allowed && reason != TerrainFlattener.VehicleInTheWayReason) failures.Add($"{Name(kind)} d={d:0.00}: 거부 사유가 차량이 아니다 — {reason}");
                if (d > 1.0f && !allowed) failures.Add($"{Name(kind)} d={d:0.00}: 캡슐 밖인데 거부됐다 — {reason}");
            }
            Garage.Get(kind).Halt();
            Assert.IsTrue(Garage.Remove(kind), "무대 정리: 트럭 철거");
            foreach (float d in new[] { 0.55f, 0.83f, 1.05f })
            {
                bool allowed = AllowedWithVehicleAt(VehicleKind.Atv, d, out string reason);
                sb.AppendLine($"        ATV d={d:0.00}: {(allowed ? "허용" : $"거부 \"{reason}\"")}");
                if (d < 0.6f && allowed) failures.Add($"ATV d={d:0.00}: 캡슐(반지름 0.85)이 채울 칸에 겹치는데 평탄화가 허용됐다");
                if (d > 0.82f && !allowed) failures.Add($"ATV d={d:0.00}: 캡슐 밖인데 거부됐다 — {reason}");
            }
            Debug.Log(sb.ToString());
            Assert.IsEmpty(failures, string.Join(" / ", failures));
            Assert.IsTrue(before.SequenceEqual(World.Field.Density), "계획만 세웠는데 지형이 바뀌었다");
        }

        [UnityTest]
        public IEnumerator 광맥_상자_훅은_트럭_캡슐_크기로_겹침을_답한다_지표_트럭의_부풀린_캡슐_경계(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            var v = Place(kind, new Vector3(-40f, 0f, 46f), 90f);
            float h = VehicleSpec.EffectiveHeight(kind), rho = v.Footprint;
            // 발 위 높이 안, 중심에서 반지름 안쪽의 작은 상자는 트럭이다 / 발자국 밖 0.1m 상자는 아니다 / 몸 위(유효 높이 위 0.1m)의 상자도 아니다
            Assert.AreEqual(Name(kind), Garage.OverlapsBounds(new Bounds(v.Foot + Vector3.up * 1.0f, new Vector3(1f, 1f, 1f))));
            Assert.AreEqual(Name(kind), Garage.OverlapsBounds(new Bounds(v.Foot + new Vector3(rho + 0.4f, 1.0f, 0f), new Vector3(1f, 1f, 1f))), "발자국 가장자리에 걸친 상자가 트럭이 아니다");
            Assert.IsNull(Garage.OverlapsBounds(new Bounds(v.Foot + new Vector3(rho + 0.6f, 1.0f, 0f), new Vector3(1f, 1f, 1f))), "발자국 밖 상자가 트럭이다");
            Assert.IsNull(Garage.OverlapsBounds(new Bounds(v.Foot + new Vector3(0f, h + 0.6f, 0f), new Vector3(1f, 1f, 1f))), "몸 위 상자가 트럭이다");
            Debug.Log($"[검증] OverlapsBounds ({Name(kind)}): 발자국 반지름 {rho:0.000}, 유효 높이 {h:0.00} — 몸 안/가장자리 상자 → 이름, 발자국 밖/몸 위 상자 → 없음");
            yield return null;
        }

        [UnityTest]
        public IEnumerator F9_테스트_광맥은_구덩이_속_트럭_캡슐을_피해_비껴_놓인다_진짜_야드_훅으로(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            // 3a-2 의 F9 시험은 지표의 차는 광맥 상자(y -3~0)와 안 겹쳐 스텁 훅으로 대신했다. 여기서는 진짜 훅(Cheats.VehicleAt ← VehicleYard.OverlapsBounds)이 일하는 무대를 만든다:
            // 첫 금 광맥 자리 (44, 31)의 3x3x3 덩어리와 같은 크기의 구덩이를 파고 그 바닥에 트럭을 놓는다 — 트럭 캡슐(반지름 1.275)이 광맥 상자와 겹친다.
            int y = WorldSettings.YOfDepth(VeinDistribution.VeinSize - 1);
            const int vx = 44, vz = 31;
            CellStage.ClearBox(World, new Vector3Int(vx, y, vz), new Vector3Int(3, 3, 3));
            yield return Settle();
            var v = Place(kind, new Vector3(vx + 1.5f, y, vz + 1.5f), 90f);
            Assert.IsTrue(v.Controller.isGrounded, "무대: 구덩이 바닥에 앉았다");
            var firstBox = new Bounds();
            firstBox.SetMinMax(new Vector3(vx, y, vz), new Vector3(vx + 3, y + 3, vz + 3));
            Assert.AreEqual(Name(kind), bootstrap.Cheats.VehicleAt(firstBox), "무대: 첫 광맥 자리 상자가 트럭과 겹쳐야 한다 (진짜 훅)");
            float footBefore = v.Foot.y;

            bootstrap.Cheats.PlaceTestVeins();

            Assert.AreEqual(6, World.VeinOverrideCount, "6개 다 놓였어야 한다 (트럭 자리는 비켜서)");
            var sb = new StringBuilder($"[검증] F9 vs {Name(kind)} (구덩이 속, 진짜 훅): 광맥 6/6개\n");
            foreach (var (origin, type) in World.VeinOverrides)
            {
                var box = new Bounds();
                box.SetMinMax((Vector3)origin, (Vector3)(origin + Vector3Int.one * VeinDistribution.VeinSize));
                Assert.IsNull(Garage.OverlapsBounds(box), $"{type} 광맥 {origin} 이 트럭 캡슐과 겹치게 놓였다");
                if (Mathf.Abs(origin.x - vx) <= 3 && Mathf.Abs(origin.z - vz) <= 3) sb.AppendLine($"        {type} {origin} (원래 자리 ({vx}, {y}, {vz}) 에서 비킴)");
            }
            Assert.IsFalse(World.VeinOverrides.Any(o => o.origin.x == vx && o.origin.z == vz), "원래 자리에 광맥이 놓였다 — 비키지 않았다");
            Debug.Log(sb.ToString());

            // 트럭은 껍질 속에 파묻히지 않고 그대로 서 있다
            Steps(60);
            Assert.IsTrue(v.Controller.isGrounded);
            Assert.AreEqual(footBefore, v.Foot.y, 0.02f, "광맥이 놓인 뒤 트럭이 가라앉거나 떠올랐다");
        }
    }
}
