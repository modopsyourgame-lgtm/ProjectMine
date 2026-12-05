using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Player;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ProjectMine.Tests
{
    /// <summary>
    /// **차량 코어 통합** — 진짜 <see cref="GameBootstrap"/> 위에서 실제 <see cref="Vehicle"/>(ATV)·<see cref="VehicleYard"/>·<see cref="MachineYard"/>·플레이어·입구 확장이 맞물리는 곳.
    /// 모터 단독 증명(경사·턱·굴·크레스트·원-원 밀어내기)은 VehicleMotorTests 가, 경량 월드의 Vehicle/VehicleYard 단위(설치·철거·복원·Tick 이음매·레이어 행렬)는 VehicleTests 가 본다. 여기서는:
    ///  - 배선: 야드가 GameBootstrap 의 자식으로 3대를 꺼 둔 채 서고, 훅(설치물 점유 · 입구 확장 · 평탄화 · 치트)이 전부 이어졌다. 플레이어는 레이어 8 이다
    ///  - 플레이어 ↔ 차량: 서 있는 차량을 걸어서 통과한다(대조군: 레이어가 다르면 막힌다) · 차량 캡슐 안에서도 일어선다(머리 위 질의가 차량 레이어를 안 본다)
    ///  - 설치물은 장애물: 진짜 MachineYard 로 놓은 컨베이어 줄·상자·평 레일·경사 레일에 전속 돌진 → 침투 0 · 설치물 불변 · 밀지 않음. 입구 경사로 표면 레일은 지나간다. 총수 0 이면 점유 질의를 안 한다. 설치물 500개 옆 비용
    ///  - 차가 선 칸에는 설치물을 못 놓는다 (컨베이어·상자·레일·용광로, 사유에 차량 이름)
    ///  - 평탄화는 차량 캡슐과 겹치면 거부한다 (인터랙터 경로, 차를 치우거나 비키면 다듬는다)
    ///  - 입구 통과/불통: 1단계 끝 벽에서 막히고 2단계에서 지난다 (스탠드인 캡슐이 아닌 실제 차량). 입구 확장 · F7 · F9 가 차량을 피한다
    ///  - 결정성: Step 경로 전체(설치물 질의 + 입구 경사로 + 차량 정렬)가 같은 입력에 같은 궤적을 낸다
    /// 무대: 지상 평지(x &lt; 0)는 진짜 부트스트랩 그대로, 지하는 깊이 20 에 정수 평면 바닥의 방을 판다(CellStage.Room). 시간은 60fps 고정, Update 는 끄고 Step 을 직접 부른다.
    /// </summary>
    public class VehicleIntegrationTests
    {
        const float Dt = 1f / 60f;
        const VehicleKind K = VehicleKind.Atv;

        /// <summary>지하 방의 바닥 평면 y (방의 가장 낮은 공기 칸 y).</summary>
        const int FloorY = -20;

        /// <summary>입구 트렌치·문 중심선 z (칸 31 의 한가운데).</summary>
        const float LaneZ = 31.5f;

        // 방: x 20~55, z 22~41, 칸 y -20 ~ -16 (36 x 20 x 5)
        static readonly Vector3Int RoomMin = new Vector3Int(20, FloorY, 22);
        static readonly Vector3Int RoomSize = new Vector3Int(36, 5, 20);

        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        VehicleYard Garage => bootstrap.Vehicles;
        Inventory Inv => bootstrap.Inventory;
        FirstPersonController Player => bootstrap.PlayerController;
        Vehicle Atv => Garage.Get(K);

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

        static Vector3 FloorPoint(float x, float z) => new Vector3(x, FloorY, z);

        void Steps(int frames)
        {
            for (int i = 0; i < frames; i++) Garage.Step(Dt);
        }

        static VehicleInput Forward(float yaw = 90f) => new VehicleInput { Move = Vector2.up, RouteBearingDeg = yaw };

        /// <summary>
        /// 3b 에서 GameBootstrap 이 <c>VehicleYard.ItemOf</c> 를 이어(ATV = 인벤 아이템 61) 설치가 인벤에서 아이템 한 개를 쓴다 — 무대용 설치도 아이템을 먼저 쥔다.
        /// 이미 있으면 더 주지 않는다 (한 대뿐).
        /// </summary>
        void GiveAtvItem()
        {
            if (Inv.TotalCount(ItemType.Atv) == 0) Inv.Add(ItemType.Atv, 1);
        }

        Vehicle PlaceAtv(Vector3 point, float yaw = 90f)
        {
            GiveAtvItem();
            Assert.IsTrue(Garage.CanInstall(K, point, yaw, out string why), $"무대: ATV 를 놓을 수 있어야 한다 — {why}");
            Assert.IsTrue(Garage.Install(K, point, yaw), "무대: ATV 설치");
            Steps(40);   // 지면에 앉힌다
            return Atv;
        }

        static List<Vector3Int> WallCells(int x, int z0, int z1)
        {
            var cells = new List<Vector3Int>();
            for (int z = z0; z <= z1; z++) cells.Add(new Vector3Int(x, FloorY, z));
            return cells;
        }

        /// <summary>
        /// 차량 발자국 원(반지름 r+skin)이 이 칸들의 (x,z) 사각형 안으로 얼마나 파고들었나 (m) — 모터의 밀어내기와 같은 판정(원 vs 칸 AABB)이고 차량 y 구간이 칸 y 와 겹칠 때만 센다.
        /// 0 이하면 닿지도 않은 것이다.
        /// </summary>
        static float Penetration(Vehicle v, IEnumerable<Vector3Int> cells)
        {
            Vector3 f = v.Foot;
            // 세로 겹침은 프로덕션 함수(Vehicle.CellYRange)를 빌리지 않고 몸의 실제 y 구간 [발, 발 + 유효 높이] 와 칸 [y, y+1) 로 독립하게 센다 —
            // 빌려 쓰면 모터가 윗층 칸을 안 봐도 이 도우미가 같은 식으로 안 센다 (변이 C2 가 그렇게 통과했다).
            float bodyTop = f.y + VehicleSpec.EffectiveHeight(v.Kind);
            float worst = float.NegativeInfinity;
            foreach (var c in cells)
            {
                if (c.y + 1 <= f.y || c.y >= bodyTop) continue;
                float qx = Mathf.Clamp(f.x, c.x, c.x + 1), qz = Mathf.Clamp(f.z, c.z, c.z + 1);
                float d = Mathf.Sqrt((f.x - qx) * (f.x - qx) + (f.z - qz) * (f.z - qz));
                worst = Mathf.Max(worst, v.Footprint - d);
            }
            return worst;
        }

        /// <summary>설치물 상태를 한 줄로 — 총수와 벽 칸마다 이름·레일 종류/방향, 상자 위치. 돌진 전후가 같아야 "밀지 않았다".</summary>
        string InstallState(IEnumerable<Vector3Int> cells)
        {
            var sb = new StringBuilder($"컨베이어 {Yard.Conveyors.Count} 레일 {Yard.Rails.Count} 상자 {Yard.BoxCount} |");
            foreach (var c in cells)
            {
                sb.Append($" {c.x},{c.y},{c.z}={Yard.BlockingInstallName(c) ?? "-"}");
                if (Yard.Rails.TryGet(c, out var piece)) sb.Append($"/{piece.Kind}/{piece.Facing}");
            }
            foreach (var box in Yard.Boxes) sb.Append($" 상자@{box.transform.position.x:0.0000},{box.transform.position.y:0.0000},{box.transform.position.z:0.0000}");
            return sb.ToString();
        }

        struct Charge
        {
            public float MaxPenetration, MaxSpeed, EndX, EndSpeed;
            public bool Blocked;
        }

        /// <summary>
        /// 방 서쪽에서 x = wallX - 16 에 ATV 를 놓고 시선 +x 로 W 를 유지해 4초(240프레임) 돌진한다. 달려드는 거리가 16m 라 닿기 전에 최고 속도(11 m/s)에 이른다.
        /// 프레임마다 벽 칸에 대한 침투를 잰다.
        /// </summary>
        Charge ChargeInto(List<Vector3Int> wall)
        {
            int wallX = wall[0].x;
            var v = PlaceAtv(FloorPoint(wallX - 16f, LaneZ));
            v.Input = Forward();
            var c = new Charge { MaxPenetration = float.NegativeInfinity };
            for (int f = 0; f < 240; f++)
            {
                Garage.Step(Dt);
                c.MaxPenetration = Mathf.Max(c.MaxPenetration, Penetration(v, wall));
                c.MaxSpeed = Mathf.Max(c.MaxSpeed, Mathf.Abs(v.Speed));
            }
            c.EndX = v.Foot.x;
            c.EndSpeed = v.Speed;
            c.Blocked = v.Blocked;
            return c;
        }

        /// <summary>돌진 결과를 단언하고 [검증] 한 줄을 남긴다: 전속이었다 · 침투 0 · 벽 앞에서 멈췄다 · 막힘 플래그 · 설치물 불변.</summary>
        void AssertWallHeld(string label, List<Vector3Int> wall, Charge c, string before)
        {
            float gap = wall[0].x - (c.EndX + Atv.Footprint);   // 벽 면과 발자국 원 사이의 틈
            string after = InstallState(wall);
            Debug.Log($"[검증] 설치물 장애물 — {label}: 최고 속도 {c.MaxSpeed:0.0} m/s, 전 프레임 최대 침투 {c.MaxPenetration * 1000f:0.0}mm, 멈춘 자리 x={c.EndX:0.000} (벽 면과의 틈 {gap * 1000f:0.0}mm), " +
                      $"속도 {c.EndSpeed:0.00}, 막힘 플래그 {c.Blocked}, 설치물 {(before == after ? "불변" : "바뀜")}");
            Assert.Greater(c.MaxSpeed, VehicleSpec.MaxSpeed(K) - 0.5f, $"{label}: 전속으로 박지 않았다 — 무대 문제");
            Assert.LessOrEqual(c.MaxPenetration, 0.005f, $"{label}: 설치물을 뚫었다 (침투 {c.MaxPenetration * 1000f:0.0}mm)");
            Assert.GreaterOrEqual(gap, -0.005f, $"{label}: 벽 안으로 들어갔다");
            Assert.Less(gap, 0.05f, $"{label}: 벽에 닿기 전에 멈췄다 (틈 {gap:0.000}m) — 막는 게 설치물이 아닌 다른 것이다");
            Assert.AreEqual(0f, c.EndSpeed, 0.1f, $"{label}: 벽에 박고도 속도가 남았다");
            Assert.IsTrue(c.Blocked, $"{label}: 못 가는데 막힘 플래그(스톨 가드)가 안 섰다");
            foreach (var cell in wall) Assert.IsTrue(Yard.HasObstacleAt(cell), $"{label}: {cell} 가 장애물이 아니다");
            Assert.AreEqual(before, after, $"{label}: 돌진이 설치물을 바꿨다 (밀거나 부쉈다)");
        }

        // ═══ 배선 ═══

        [UnityTest]
        public IEnumerator 부트스트랩은_차량_야드를_부트스트랩의_자식으로_세_대를_꺼_둔_채_만들고_훅을_모두_잇는다()
        {
            Assert.IsNotNull(Garage, "GameBootstrap.Vehicles");
            Assert.AreSame(bootstrapGo.transform, Garage.transform.parent, "야드는 GameBootstrap 의 자식이다");
            Assert.IsFalse(Garage.transform.IsChildOf(World.transform), "청크(VoxelWorld) 아래에 두면 청크 재생성에 휩쓸린다");
            Assert.AreSame(World, Garage.world);
            Assert.AreSame(Inv, Garage.PlayerInventory);
            Assert.AreSame(Player.GetComponent<CharacterController>(), Garage.PlayerBody, "설치 자리가 서 있는 플레이어와 안 겹치게");
            Assert.IsNotNull(Garage.Machines, "차량이 설치물을 장애물로 본다");
            Assert.AreEqual(0, Garage.PlacedCount, "시작할 땐 하나도 안 놓여 있다");

            foreach (var kind in new[] { VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck })
            {
                var v = Garage.Get(kind);
                Assert.IsNotNull(v, $"{kind} 실체");
                Assert.IsFalse(v.gameObject.activeSelf, $"{kind}: 꺼 둔다");
                Assert.AreEqual(PhysicsLayers.Vehicle, v.gameObject.layer, $"{kind}: 레이어 10");
                Assert.AreSame(Garage.transform, v.transform.parent, $"{kind}: 야드의 자식");
                Assert.AreEqual(VehicleSpec.SlotCount(kind), v.Inventory.SlotCount);
            }
            Assert.AreNotEqual(Garage.Get(VehicleKind.Atv).transform.Find("Body").GetComponentInChildren<MeshRenderer>(true).sharedMaterial.mainTexture,
                               Garage.Get(VehicleKind.LargeTruck).transform.Find("Body").GetComponentInChildren<MeshRenderer>(true).sharedMaterial.mainTexture, "종류마다 모델 색 텍스처가 따로다");

            // 훅
            Assert.IsNotNull(Yard.ExtraOccupant, "MachineYard.ExtraOccupant (차량이 선 칸에 설치물 금지)");
            Assert.AreSame(Garage, bootstrap.Interactor.vehicles, "인터랙터가 평탄화에서 차량 캡슐을 모은다");
            Assert.AreSame(Garage, bootstrap.Pause.vehicles, "ESC 메뉴 저장 · 불러오기 · 하루 자동 저장이 차량을 싣는다 (이 배선이 빠지면 설치된 ATV 와 안의 광석이 저장 때 사라진다)");
            Assert.IsNull(bootstrap.Pause.savePath, "게임은 기본 세이브 슬롯을 쓴다 — savePath 는 테스트 주입용이다");
            Assert.IsNotNull(bootstrap.Cheats.VehicleAt, "치트 F7/F9 가 차를 피한다");

            // 플레이어 레이어와 행렬 — 수레 배선이 아니라 차량 배선도 직접 8 을 매긴다
            Assert.AreEqual(PhysicsLayers.Player, Player.gameObject.layer, "플레이어는 레이어 8");
            Assert.AreEqual(Minecart.PlayerLayer, PhysicsLayers.Player);
            Assert.AreEqual(Minecart.CartLayer, PhysicsLayers.Cart);
            Assert.IsTrue(Physics.GetIgnoreLayerCollision(PhysicsLayers.Vehicle, PhysicsLayers.Player));
            Assert.IsFalse(Physics.GetIgnoreLayerCollision(PhysicsLayers.Vehicle, PhysicsLayers.Default));
            yield return null;
        }

        // ═══ 플레이어 ↔ 차량 ═══

        [UnityTest]
        public IEnumerator 플레이어는_서_있는_차량을_걸어서_통과하고_차량도_서_있는_플레이어를_지난다_레이어가_다르지_않으면_막힌다_대조군()
        {
            var atv = PlaceAtv(new Vector3(-40f, 0f, 46f));   // 지상 평지
            Assert.AreEqual(PhysicsLayers.Vehicle, atv.gameObject.layer);
            Assert.IsTrue(atv.Foot.y < 0.2f, "무대: 지면에 앉았다");

            var start = new Vector3(-46f, 0.02f, 46f);
            (float endX, float worstWindow) WalkEast()
            {
                Player.PlaceFoot(start);
                Player.RestoreLook(90f, 0f);
                for (int i = 0; i < 20; i++) Player.Tick(Vector2.zero, false, false, false, Dt);
                var xs = new List<float>();
                for (int i = 0; i < 240; i++)
                {
                    Player.Tick(Vector2.up, false, false, false, Dt);
                    xs.Add(Player.transform.position.x);
                }
                float worst = float.MaxValue;
                for (int i = 30; i < xs.Count; i++) worst = Mathf.Min(worst, xs[i] - xs[i - 30]);
                return (xs[xs.Count - 1], worst);
            }

            // 플레이어(레이어 8) 가 ATV 한가운데(x=-40)를 지나 끝까지 걷는다 — 4초 x 4.5 m/s = 18 m
            var (endX, worst) = WalkEast();
            Debug.Log($"[검증] 플레이어가 서 있는 ATV(x=-40, 반지름 {atv.Footprint:0.00})를 걸어서 통과: 시작 x={start.x} → 끝 x={endX:0.00}, 30프레임 창 최소 진행 {worst:0.00}m (기대 {Player.walkSpeed * 0.5f:0.00})");
            Assert.Greater(endX, -40f + 5f, "ATV 를 지나지 못했다");
            Assert.Greater(worst, Player.walkSpeed * 0.5f * 0.8f, "걷는 도중 속도가 줄었다 (몸에 걸렸다)");

            // 대조군: 플레이어가 기본 레이어면 같은 길이 막힌다 (차량 CC 와 플레이어 CC 가 서로 막는다)
            Player.gameObject.layer = PhysicsLayers.Default;
            var (blockedX, _) = WalkEast();
            Debug.Log($"[검증] 대조군(플레이어를 기본 레이어로): 끝 x={blockedX:0.00}");
            Assert.Less(blockedX, -40f - 0.3f, "레이어를 풀었는데도 통과한다 — 이 시험이 레이어 무시를 증명하지 못한다");
            Player.gameObject.layer = PhysicsLayers.Player;

            // 반대 방향: 차량이 서 있는 플레이어를 지나간다 (전속으로)
            Player.PlaceFoot(new Vector3(-34f, 0.02f, 46f));
            for (int i = 0; i < 5; i++) Player.Tick(Vector2.zero, false, false, false, Dt);
            atv.Seat(new Vector3(-44f, 0.04f, 46f), 90f);
            Steps(20);
            atv.Input = Forward();
            Steps(180);
            Debug.Log($"[검증] ATV 가 서 있는 플레이어(x=-34)를 지나감: ATV 끝 x={atv.Foot.x:0.00}, 속도 {atv.Speed:0.0}");
            Assert.Greater(atv.Foot.x, -34f + 3f, "서 있는 플레이어에 막혔다");
            Assert.IsFalse(atv.Blocked);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 플레이어는_차량_몸_안에서도_일어선다_머리_위_질의가_차량_레이어를_안_본다()
        {
            var atv = PlaceAtv(new Vector3(-40f, 0f, 46f));
            // 플레이어를 ATV 한가운데에 세운다 (플레이어는 차량을 통과하므로 겹쳐 서도 된다)
            Player.PlaceFoot(new Vector3(-40f, 0.02f, 46f));
            Player.RestoreLook(90f, 0f);
            for (int i = 0; i < 5; i++) Player.Tick(Vector2.zero, false, false, false, Dt);

            // 일어서기 헤드룸 질의(HasHeadroom)와 같은 캡슐 — ~0 으로 쏘면 차량 CC 가 걸리고, 플레이어 마스크로 쏘면 안 걸린다
            float r = Player.radius * 0.95f;
            Vector3 feet = Player.transform.position;
            Vector3 bottom = feet + Vector3.up * (Player.proneHeight + r * 0.6f), top = feet + Vector3.up * (Player.standHeight - r);
            var all = Physics.OverlapCapsule(bottom, top, r, ~0, QueryTriggerInteraction.Ignore);
            var masked = Physics.OverlapCapsule(bottom, top, r, Player.GroundQueryMask, QueryTriggerInteraction.Ignore);
            Debug.Log($"[검증] 차량 몸 안 헤드룸 질의: ~0 마스크 {all.Length}개 ({string.Join(", ", all.Select(c => c.name))}) / 플레이어 마스크 {masked.Length}개 ({string.Join(", ", masked.Select(c => c.name))})");
            Assert.IsTrue(all.Contains(atv.Controller), "무대: ~0 질의에 차량 CC 가 안 걸린다 — 이 시험이 마스크를 증명하지 못한다");
            Assert.IsFalse(masked.Contains(atv.Controller), "플레이어 질의 마스크에 차량 레이어가 있다");
            Assert.AreEqual(0, Player.GroundQueryMask & (1 << PhysicsLayers.Vehicle), "GroundQueryMask 에 차량 레이어 없음");

            // 엎드렸다가 일어선다 — 헤드룸이 막히지 않아야 한다
            Player.Tick(Vector2.zero, false, false, true, Dt);
            Assert.IsTrue(Player.IsProne, "무대: 엎드려야 한다");
            for (int i = 0; i < 10; i++) Player.Tick(Vector2.zero, false, false, false, Dt);
            Assert.IsFalse(Player.IsProne, "차량 몸 안에서 일어서지 못한다 — 머리 위 질의가 차량 CC 를 천장으로 읽는다");

            // 진단 덤프도 차량 CC 를 "막힘" 으로 안 센다 (정면 캡슐 검사·스윕)
            string report = bootstrap.Diagnostics.BuildReport();
            StringAssert.DoesNotContain(atv.name, report, "진단 덤프가 차량을 장애물로 적었다");
            yield return null;
        }

        // ═══ 설치물은 장애물 (진짜 MachineYard) ═══

        [UnityTest]
        public IEnumerator 컨베이어_줄에_전속_돌진하면_침투_0이고_컨베이어는_그대로다()
        {
            yield return BuildRoom();
            var wall = WallCells(40, 30, 32);   // 진행선(z 31.5)을 가로지르는 3줄
            foreach (var c in wall)
                Assert.GreaterOrEqual(Yard.Conveyors.Place(c, ConveyorKind.Straight, Facing.North, true), 0, $"무대: 컨베이어 {c}");
            yield return Settle();

            string before = InstallState(wall);
            var charge = ChargeInto(wall);
            AssertWallHeld("컨베이어 줄", wall, charge, before);
            Assert.AreEqual(3, Yard.Conveyors.Count, "컨베이어가 부서졌다");
        }

        [UnityTest]
        public IEnumerator 상자_줄에_전속_돌진하면_침투_0이고_상자는_제자리다_내용물도_그대로다()
        {
            yield return BuildRoom();
            var wall = WallCells(40, 30, 32);
            Inv.Add(ItemType.StorageBox, 3);
            foreach (var c in wall) Assert.IsNotNull(Yard.InstallBox(c), $"무대: 상자 {c}");
            Yard.BoxAtCell(wall[1]).Inventory.Add(ItemType.CopperOre, 42);
            yield return Settle();

            string before = InstallState(wall);
            var charge = ChargeInto(wall);
            AssertWallHeld("상자 줄", wall, charge, before);
            Assert.AreEqual(3, Yard.BoxCount);
            Assert.AreEqual(42, Yard.BoxAtCell(wall[1]).Inventory.TotalCount(ItemType.CopperOre), "상자 내용물이 바뀌었다");
        }

        [UnityTest]
        public IEnumerator 평_레일_줄에_전속_돌진하면_0점08m_레일도_칸_전체_높이_벽이라_막힌다()
        {
            yield return BuildRoom();
            var wall = WallCells(40, 30, 32);
            foreach (var c in wall) Assert.IsTrue(Yard.Rails.Place(c, RailKind.Flat, Facing.North), $"무대: 평 레일 {c}");
            yield return Settle();

            string before = InstallState(wall);
            var charge = ChargeInto(wall);
            AssertWallHeld("평 레일 줄", wall, charge, before);
            Assert.AreEqual(3, Yard.Rails.Count);
        }

        [UnityTest]
        public IEnumerator 경사_레일_줄에_전속_돌진하면_침투_0이고_레일은_그대로다()
        {
            yield return BuildRoom();
            var wall = WallCells(40, 30, 32);
            // 칸마다 동쪽으로 한 칸 오르는 계단(디딤 블록 + 위 칸)을 만들고 경사 레일을 놓는다
            foreach (var c in wall) CellStage.StairUp(World, c, Facing.East, 1);
            yield return Settle();
            foreach (var c in wall)
            {
                Assert.IsTrue(Yard.Rails.CanPlace(c, RailKind.Ramp, Facing.East, out string why), $"무대: 경사 레일 {c} — {why}");
                Assert.IsTrue(Yard.Rails.Place(c, RailKind.Ramp, Facing.East));
            }

            string before = InstallState(wall);
            var charge = ChargeInto(wall);
            AssertWallHeld("경사 레일 줄", wall, charge, before);
            foreach (var c in wall) Assert.IsTrue(Yard.Rails.TryGet(c, out var piece) && piece.Kind == RailKind.Ramp && piece.Facing == Facing.East, $"{c} 경사 레일이 바뀌었다");
        }

        [UnityTest]
        public IEnumerator 입구_경사로_표면_레일은_차가_그대로_지나가고_착지의_보통_레일에서는_막힌다()
        {
            int z = (int)SurfaceWorld.LaneZ;   // 경사로 컬럼의 레일은 z 31 (트렌치 z 30~32 의 가운데)
            var rampCells = new List<Vector3Int>();
            for (int x = SurfaceWorld.TrenchStartX; x < SurfaceWorld.TrenchEndX; x++)
            {
                var cell = RailNetwork.SurfaceRampCell(x, z);
                Assert.IsTrue(Yard.Rails.Place(cell, RailKind.Flat, Facing.East), $"무대: 경사로 표면 추종 레일 {cell}");
                rampCells.Add(cell);
            }
            var landing = new Vector3Int(SurfaceWorld.TrenchEndX + 2, -SurfaceWorld.TrenchDepth, z);
            Assert.IsTrue(Yard.Rails.Place(landing, RailKind.Flat, Facing.East), "무대: 착지의 보통 레일");
            foreach (var c in rampCells)
            {
                Assert.IsTrue(Yard.Rails.TryGet(c, out var piece) && piece.Kind == RailKind.SurfaceRamp, $"{c}: 표면 추종으로 바뀐다");
                Assert.IsFalse(Yard.HasObstacleAt(c), $"{c}: 표면 추종 레일은 장애물이 아니다");
            }
            Assert.IsTrue(Yard.HasObstacleAt(landing), "착지의 보통 레일은 장애물이다");
            yield return Settle();

            var v = PlaceAtv(new Vector3(-3f, 0f, LaneZ));
            string before = InstallState(rampCells.Concat(new[] { landing }));
            v.Input = Forward();
            bool blockedOnRamp = false;
            float maxX = float.NegativeInfinity, minDipY = float.PositiveInfinity;
            float landingPenetration = float.NegativeInfinity;
            for (int f = 0; f < 600; f++)
            {
                Garage.Step(Dt);
                maxX = Mathf.Max(maxX, v.Foot.x);
                if (v.Foot.x < SurfaceWorld.TrenchEndX && v.Blocked) blockedOnRamp = true;
                landingPenetration = Mathf.Max(landingPenetration, Penetration(v, new[] { landing }));
                minDipY = Mathf.Min(minDipY, v.Foot.y);
            }
            float expectedStop = landing.x - v.Footprint;   // 착지 레일 면 앞
            Debug.Log($"[검증] 입구 경사로(표면 추종 레일 {rampCells.Count}개) 주행: 끝 x={v.Foot.x:0.000} y={v.Foot.y:0.00} (착지 레일 {landing} 앞 기대 {expectedStop:0.000}), 경사로 위 막힘 {blockedOnRamp}, 최저 y {minDipY:0.00}, 착지 레일 침투 {landingPenetration * 1000f:0.0}mm");
            Assert.IsFalse(blockedOnRamp, "경사로 표면 레일에 막혔다 (장애물로 센다)");
            Assert.Greater(maxX, SurfaceWorld.TrenchEndX + 0.2f, "경사로 끝까지 못 내려갔다");
            Assert.AreEqual(-SurfaceWorld.TrenchDepth, v.Foot.y, 0.25f, "착지면(y=-5)에 서지 못했다");
            Assert.AreEqual(expectedStop, v.Foot.x, 0.05f, "착지의 보통 레일 앞에서 멈추지 않았다");
            Assert.LessOrEqual(landingPenetration, 0.005f, "착지 레일을 뚫었다");
            Assert.AreEqual(before, InstallState(rampCells.Concat(new[] { landing })), "주행이 설치물을 바꿨다");
        }

        [UnityTest]
        public IEnumerator 설치물이_하나도_없으면_모터는_점유_질의를_아예_안_하고_하나라도_있으면_한다()
        {
            yield return BuildRoom();
            Assert.IsFalse(Yard.HasAnyInstall, "무대: 설치물 총수 0");

            var v = PlaceAtv(FloorPoint(24f, LaneZ));
            v.Input = Forward();
            Steps(120);
            Assert.Greater(v.Speed, 8f, "무대: 달리고 있다");
            Assert.IsNull(v.Motor.Obstacle, "총수 0 인데 점유 질의가 이어졌다");
            Assert.AreEqual(0L, v.Motor.ObstacleQueries, "총수 0 인데 칸을 물었다 (서브스텝 얼리아웃)");

            // 멀리(z 40) 상자 하나 — 진행선과 상관없어도 총수가 1 이면 질의가 켜진다
            Inv.Add(ItemType.StorageBox, 1);
            Assert.IsNotNull(Yard.InstallBox(new Vector3Int(30, FloorY, 40)));
            Assert.IsTrue(Yard.HasAnyInstall);
            v.Seat(FloorPoint(24f, LaneZ) + Vector3.up * 0.04f, 90f);
            Steps(10);
            v.Input = Forward();
            Steps(120);
            Debug.Log($"[검증] 점유 질의 얼리아웃: 총수 0 → 질의 0건 / 총수 1 → 질의 {v.Motor.ObstacleQueries}건 (120프레임), 밀어내기 {v.Motor.ObstaclePushes}회");
            Assert.IsNotNull(v.Motor.Obstacle, "설치물이 생겼는데 점유 질의가 안 이어졌다");
            Assert.Greater(v.Motor.ObstacleQueries, 0L);
            Assert.AreEqual(0, v.Motor.ObstaclePushes, "멀리 있는 상자를 밀어냈다");
            Assert.IsFalse(v.Blocked);
        }

        [UnityTest]
        public IEnumerator 설치물_500개_옆을_달리는_Step_의_CPU_비용과_할당()
        {
            // 지상 평지(x<0)에 컨베이어 480개(진행선 양쪽 6줄씩)와 상자 20개를 깐다 — 진짜 MachineYard.HasObstacleAt 의 사전 조회가 매 서브스텝 칸 열몇 개를 묻는다.
            int placed = 0;
            for (int x = -60; x <= -21; x++)
            {
                for (int z = 38; z <= 43; z++) { Yard.Conveyors.Place(new Vector3Int(x, 0, z), ConveyorKind.Straight, Facing.East, true); placed++; }
                for (int z = 19; z <= 24; z++) { Yard.Conveyors.Place(new Vector3Int(x, 0, z), ConveyorKind.Straight, Facing.East, true); placed++; }
            }
            Inv.Add(ItemType.StorageBox, 20);
            for (int i = 0; i < 20; i++) Assert.IsNotNull(Yard.InstallBox(new Vector3Int(-60 + i * 2, 0, 46)), $"무대: 상자 {i}");
            int total = Yard.Conveyors.Count + Yard.BoxCount;
            Assert.AreEqual(500, total, "무대: 설치물 500개");

            var v = PlaceAtv(new Vector3(-60f, 0f, LaneZ));
            v.Input = Forward();
            const int warm = 120, n = 600;
            var times = new double[n];
            double freq = Stopwatch.Frequency / 1e6;
            long bytes0 = 0;
            for (int f = -warm; f < n; f++)
            {
                if (f % 150 == 0 && f >= 0) { v.Seat(new Vector3(-60f, 0.04f, LaneZ), 90f); v.Input = Forward(); }   // 영역 끝(x=-21)에 닿기 전에 되돌린다
                if (f == 0) bytes0 = System.GC.GetAllocatedBytesForCurrentThread();
                long t0 = Stopwatch.GetTimestamp();
                Garage.Step(Dt);
                double us = (Stopwatch.GetTimestamp() - t0) / freq;
                if (f >= 0) times[f] = us;
            }
            double allocPerStep = (System.GC.GetAllocatedBytesForCurrentThread() - bytes0) / (double)n;
            double sum = 0; foreach (var t in times) sum += t;
            System.Array.Sort(times);
            double avg = sum / n, p99 = times[(int)(n * 0.99)];
            Debug.Log($"[검증] 차량 Step CPU (실제 MachineYard 설치물 {total}개 옆, ATV 달림): 평균 {avg:0.0}µs / p99 {p99:0.0}µs / 최대 {times[n - 1]:0.0}µs, 틱당 할당 {allocPerStep:0.0}B, " +
                      $"점유 질의 {v.Motor.ObstacleQueries:N0}건 ({v.Motor.ObstacleQueries / (double)(n + warm):0.0}건/프레임), 밀어내기 {v.Motor.ObstaclePushes}회 (다른 Unity 가 동시에 돌면 p99·최대가 튄다 — 평균을 본다)");
            Assert.Greater(v.Motor.ObstacleQueries, 0L, "무대: 점유 질의가 안 돌았다");
            Assert.AreEqual(0, v.Motor.ObstaclePushes, "무대: 진행선이 설치물에 닿았다 (측정 오염)");
            Assert.Less(avg, 500.0, "평균 Step 비용");
            Assert.LessOrEqual(allocPerStep, 8.0, "달리는 동안 틱당 할당 (GC 0)");
            yield return null;
        }

        // ═══ 차가 선 칸에는 설치물을 못 놓는다 ═══

        [UnityTest]
        public IEnumerator 차량이_선_칸에는_설치물을_못_놓는다_사유에_차량_이름이_있고_차가_비키면_놓인다()
        {
            yield return BuildRoom();
            var v = PlaceAtv(FloorPoint(30.5f, LaneZ));
            var cells = new List<Vector3Int>();
            Vehicle.OccupiedCells(v.Foot, K, cells);
            Assert.AreEqual(18, cells.Count, "무대: ATV 가 3x3 열 x 2층을 차지한다");
            var under = cells.Where(c => c.y == FloorY).ToList();
            Assert.AreEqual(9, under.Count);
            Inv.Add(ItemType.StorageBox, 5);
            const string expected = "ATV가 있는 칸이다";

            var sb = new StringBuilder("[검증] 차량이 선 칸의 설치물 거부 (사유 문구)\n");
            foreach (var c in under)
            {
                Assert.AreEqual("ATV", Yard.OccupantOf(c), $"{c}: OccupantOf");
                Assert.IsTrue(Garage.ExtraOccupantName(c) == "ATV");

                Assert.IsFalse(Yard.CanInstallBox(c, out string boxWhy), $"{c}: 상자");
                Assert.AreEqual(expected, boxWhy, $"{c}: 상자 사유");
                Assert.IsFalse(Yard.Conveyors.CanPlace(c, out string beltWhy), $"{c}: 컨베이어");
                Assert.AreEqual(expected, beltWhy, $"{c}: 컨베이어 사유");
                Assert.IsFalse(Yard.Rails.CanPlace(c, RailKind.Flat, Facing.East, out string railWhy), $"{c}: 레일");
                Assert.AreEqual(expected, railWhy, $"{c}: 레일 사유");
                Assert.IsFalse(Yard.CanInstallFurnace(c, out string furnaceWhy), $"{c}: 용광로");
                Assert.AreEqual(expected, furnaceWhy, $"{c}: 용광로 사유");

                // 실제 설치도 거부되고 아이템을 안 뺀다
                Assert.AreEqual(-1, Yard.Conveyors.Place(c, ConveyorKind.Straight, Facing.East, true));
                Assert.IsNull(Yard.InstallBox(c));
                Assert.IsFalse(Yard.Rails.Place(c, RailKind.Flat, Facing.East));
                if (c == under[0]) sb.AppendLine($"        {c}: 상자 \"{boxWhy}\" / 컨베이어 \"{beltWhy}\" / 레일 \"{railWhy}\" / 용광로 \"{furnaceWhy}\"");
            }
            Assert.AreEqual(5, Inv.TotalCount(ItemType.StorageBox), "거부된 설치가 상자 아이템을 뺐다");
            Assert.IsFalse(Yard.HasAnyInstall, "거부된 설치가 뭔가를 남겼다");

            // 차량은 설치물이 아니다 — 이름 질의·굴착 보호·장애물에는 안 잡힌다 (입구 확장은 자기 차량 훅으로 따로 본다)
            var probe = under[4];
            Assert.IsNull(Yard.BlockingInstallName(probe), "차량이 설치물 이름 질의에 잡힌다");
            Assert.IsFalse(Yard.IsCellProtected(probe), "차량 칸이 굴착 보호 칸이다");
            Assert.IsFalse(Yard.HasObstacleAt(probe), "차량 칸이 설치물 장애물이다");

            // 차량 밖 칸은 놓인다
            var free = new Vector3Int(34, FloorY, 31);
            Assert.IsTrue(Yard.CanInstallBox(free, out string freeWhy), freeWhy);
            Assert.IsNotNull(Yard.InstallBox(free), "차 옆 칸에는 놓인다");

            // 차가 비키면 같은 칸에 놓인다 (훅은 매번 현재 위치를 본다)
            v.Seat(FloorPoint(44.5f, LaneZ) + Vector3.up * 0.04f, 90f);
            Steps(10);
            Assert.IsNull(Yard.OccupantOf(under[0]));
            Assert.IsTrue(Yard.CanInstallBox(under[0], out string movedWhy), movedWhy);
            Assert.IsNotNull(Yard.InstallBox(under[0]), "차가 비킨 칸에 안 놓인다");
            // 철거하면 칸을 안 차지한다
            Assert.IsTrue(Garage.Remove(K));
            Assert.IsNull(Yard.OccupantOf(new Vector3Int(44, FloorY, 31)));
            Debug.Log(sb.ToString());
        }

        // ═══ 평탄화는 차량 캡슐과 겹치면 거부한다 (인터랙터 경로) ═══

        /// <summary>
        /// 두 칸 서쪽에 서서 cell 의 **웅덩이 바닥**(정수 평면보다 0.4m 낮다)을 정확히 겨눈다. <c>AimRig.AimAtFloor</c> 는 정수 평면(cell.y)을 겨누는데 웅덩이 바닥은 그 아래라
        /// 시선이 한참 더 가서 옆 칸을 맞힌다 — 조준 칸이 cell 이 되도록 맞은 점을 직접 겨눈다 (AimCell.FromHit: y -20.4 → 칸 y -20).
        /// </summary>
        void AimAtPitFloor(Vector3Int cell)
        {
            AimRig.AimAtFloor(bootstrap, cell, Facing.East);
            AimRig.LookAt(bootstrap, new Vector3(cell.x + 0.5f, cell.y - 0.4f, cell.z + 0.5f));
        }

        [UnityTest]
        public IEnumerator 평탄화는_차량_캡슐과_겹치면_거부하고_차가_비키면_다듬는다()
        {
            yield return BuildRoom();
            bootstrap.Miner.pickaxe = PickaxeTier.Steel;
            Inv.SetSlot(0, ItemType.Flattener, 1);
            bootstrap.Hotbar.Select(0);
            var interactor = bootstrap.Interactor;

            // 3x3 칸 얕은 웅덩이(0.4m) — 가운데 칸을 평탄화하면 바닥이 0.4m 오른다. ATV 는 웅덩이 가운데에 앉는다 (몸 폭 1.7m 라 가운데 칸 위에 걸쳐 있다)
            var target = new Vector3Int(30, FloorY, 31);
            for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            for (int column = 0; column < 4; column++)
                CellStage.Bump(World, new Vector3Int(target.x + dx, FloorY, target.z + dz), column, -0.4f);
            yield return Settle();
            var v = PlaceAtv(new Vector3(target.x + 0.5f, FloorY - 0.4f, target.z + 0.5f));
            Debug.Log($"[검증] 웅덩이 속 ATV: 발 y={v.Foot.y:0.000} (웅덩이 바닥 {FloorY - 0.4f:0.00} + skin {VehicleSpec.SkinWidth(K):0.00})");
            Assert.AreEqual(FloorY - 0.4f + VehicleSpec.SkinWidth(K), v.Foot.y, 0.06f, "무대: ATV 가 웅덩이 바닥에 앉았다");

            // 두 칸 서쪽에서 target 의 (웅덩이) 바닥을 본다
            AimAtPitFloor(target);
            Assert.IsTrue(interactor.TryGetAimCell(out var aimed), "조준 칸이 없다 — 무대 문제");
            Assert.AreEqual(target, aimed, "무대: 조준 칸");

            var before = (ushort[])World.Field.Density.Clone();
            interactor.TryGetPlan(out var plan);
            Assert.IsFalse(plan.Allowed, "차가 웅덩이에 서 있는데 평탄화 계획이 허용됐다");
            Assert.AreEqual(TerrainFlattener.VehicleInTheWayReason, plan.Reason);
            int pressed0 = interactor.flattenedCells;
            interactor.HandleFlatten();
            World.FlushDirtyChunks();
            Assert.AreEqual(pressed0, interactor.flattenedCells, "거부됐는데 칸이 다듬어졌다");
            Assert.AreEqual(TerrainFlattener.VehicleInTheWayReason, bootstrap.Hud.BlockerText, "우클릭 안내 문구");
            Assert.IsTrue(before.SequenceEqual(World.Field.Density), "거부했는데 지형이 바뀌었다 (원자성)");
            Debug.Log($"[검증] 평탄화 vs 차량: 웅덩이 속 ATV → \"{plan.Reason}\" (Q 안내 \"{bootstrap.Hud.BlockerText}\", 지형 {before.Length:N0}표본 불변)");

            // 차가 비켜 서면(방 서쪽 끝) 같은 칸이 다듬어진다 — 차가 있어도 겹치지 않으면 허용이다
            v.Seat(FloorPoint(24.5f, 27.5f) + Vector3.up * 0.04f, 90f);
            Steps(10);
            Assert.IsTrue(v.IsPlaced);
            AimAtPitFloor(target);
            Assert.IsTrue(interactor.TryGetAimCell(out aimed), "조준 칸이 없다 — 무대 문제");
            Assert.AreEqual(target, aimed, "무대: 조준 칸");
            interactor.TryGetPlan(out var plan2);
            Assert.IsTrue(plan2.Allowed, $"차가 비켰는데 거부 — {plan2.Reason}");
            interactor.HandleFlatten();
            World.FlushDirtyChunks();
            Assert.AreEqual(pressed0 + 1, interactor.flattenedCells, "차가 비켰는데 안 다듬어졌다");
            Assert.IsFalse(before.SequenceEqual(World.Field.Density), "다듬었는데 지형이 그대로다");
        }

        // ═══ 입구 ═══

        struct Run
        {
            public bool Reached, Blocked;
            public float EndX, EndY, MaxSpeed;
        }

        /// <summary>지상 x=-3 에서 시선 +x 로 W 를 유지해 광산 안(x ≥ 17)에 닿거나 막힐 때까지(최대 900프레임) 몬다. 막힘은 모터의 스톨 가드(Blocked)로 잡는다.</summary>
        Run DriveIntoMine()
        {
            var start = new Vector3(-3f, 0f, LaneZ);
            if (Atv.IsPlaced) Atv.Seat(start + Vector3.up * 0.04f, 90f);
            else { GiveAtvItem(); Assert.IsTrue(Garage.Install(K, start, 90f), "무대: 지상에 ATV 를 놓는다"); }
            Steps(30);

            var run = new Run();
            Atv.Input = Forward();
            int blockedFrames = 0;
            for (int f = 0; f < 900; f++)
            {
                Garage.Step(Dt);
                run.MaxSpeed = Mathf.Max(run.MaxSpeed, Atv.Speed);
                if (Atv.Foot.x >= 17f) { run.Reached = true; break; }
                if (Atv.Blocked && ++blockedFrames > 30) break;   // 막혀서 선 지 0.5초
            }
            run.Blocked = Atv.Blocked;
            run.EndX = Atv.Foot.x;
            run.EndY = Atv.Foot.y;
            return run;
        }

        [UnityTest]
        public IEnumerator 입구_1단계에서_실제_ATV는_끝_벽_앞에서_막히고_2단계_구매_뒤에는_들어간다()
        {
            Assert.AreEqual(1, World.EntranceStage);
            yield return Settle();

            var one = DriveIntoMine();
            float wallStop = 15f - Atv.Footprint;   // 끝 벽 면(x=15) 앞에 발자국 원이 닿는 자리
            Debug.Log($"[검증] 입구 1단계 — 실제 ATV(최고 속도 {VehicleSpec.MaxSpeed(K):0} m/s): 도달 {one.Reached}, 끝 x={one.EndX:0.00} y={one.EndY:0.00} (벽에서 {(15f - one.EndX) * 100f:0.0}cm 앞, 기대 x={wallStop:0.00}), 막힘 플래그 {one.Blocked}, 최고 속도 {one.MaxSpeed:0.0}");
            Assert.IsFalse(one.Reached, "1단계인데 ATV 가 광산 안(x≥17)에 들어갔다");
            Assert.IsTrue(one.Blocked, "막혔는데 스톨 가드가 안 섰다");
            Assert.Less(one.EndX, 15f, "ATV 가 끝 벽(x=15)을 넘었다");
            Assert.GreaterOrEqual(one.EndX, wallStop - 0.3f, $"끝 벽 앞({wallStop:0.00})까지 못 갔다 — 트렌치 중간에서 막혔다 (트렌치 폭 3.0 을 ATV(E {VehicleSpec.EffectiveWidth(K):0.00})가 지나야 한다)");
            Assert.AreEqual(-SurfaceWorld.TrenchDepth, one.EndY, 0.25f, "ATV 가 착지면(y=-5)에 서지 못했다");
            Assert.Greater(one.MaxSpeed, 8f, "경사로를 내려올 때 속도가 안 붙었다");

            // ATV 를 지상으로 되돌린 뒤 상점에서 2단계를 산다 (차가 파낼 자리를 막고 있으면 거부되니까)
            Atv.Seat(new Vector3(-3f, 0.04f, LaneZ), 90f);
            Steps(10);
            bootstrap.Finances.Earn(10000);
            Assert.IsTrue(bootstrap.Shop.TryBuyEntrance(out string reason), reason);
            Assert.AreEqual(2, World.EntranceStage);
            yield return Settle();

            var two = DriveIntoMine();
            Debug.Log($"[검증] 입구 2단계(문 {EntranceStages.DoorWidth(2):0.#} x {EntranceStages.DoorHeight(2):0.#}) — 실제 ATV: 도달 {two.Reached}, 끝 x={two.EndX:0.00} y={two.EndY:0.00}, 최고 속도 {two.MaxSpeed:0.0}");
            Assert.IsTrue(two.Reached, $"2단계인데 ATV 가 못 들어갔다 (끝 x={two.EndX:0.00}, 막힘 {two.Blocked})");
            Assert.AreEqual(-SurfaceWorld.TrenchDepth, two.EndY, 0.25f, "ATV 가 문 안 바닥(y=-5)에 서지 못했다");
            Assert.Less(two.EndX, EntranceStages.DigEndX, "ATV 가 문 끝을 넘었다 — 지형 밖으로 샜다");
        }

        [UnityTest]
        public IEnumerator 입구_확장이_차량과_겹치면_상점_구매와_F7이_모두_거부하고_차가_비키면_된다()
        {
            bootstrap.Finances.Earn(20000);
            var shop = bootstrap.Shop;
            yield return Settle();

            // 착지 끝 벽 바로 앞(x=14.0 → 발자국 원이 x=14.85 까지)에 ATV 가 서 있다 — 2단계 문 상자(x 14.5~)와 겹친다
            var v = PlaceAtv(new Vector3(14f, -SurfaceWorld.TrenchDepth, LaneZ));
            var density = (ushort[])World.Field.Density.Clone();
            int revision = World.Revision, moneyBefore = bootstrap.Finances.Money;

            var preview = shop.EntranceBuyBlock(2);
            bool ok = shop.TryBuyEntrance(out string reason);
            Debug.Log($"[검증] 입구 확장 vs 차량: ATV @ {v.Foot:0.00} → 상점 2단계 구매 {(ok ? "성공" : "거부")} — \"{reason}\" (미리보기 \"{preview}\"), 돈 {moneyBefore:N0} → {bootstrap.Finances.Money:N0}");
            Assert.IsFalse(ok, "차가 파낼 자리에 서 있는데 구매됐다");
            StringAssert.Contains("ATV", reason);
            StringAssert.Contains("입구를 넓힐 수 없다", reason);
            Assert.AreEqual(reason, preview, "상점 미리보기 사유가 실제 거부 사유와 다르다");
            Assert.AreEqual(moneyBefore, bootstrap.Finances.Money, "거부됐는데 돈이 빠졌다");
            Assert.AreEqual(1, World.EntranceStage);
            Assert.IsTrue(density.SequenceEqual(World.Field.Density), "거부됐는데 밀도가 바뀌었다 (원자성)");
            Assert.AreEqual(revision, World.Revision);

            // 치트 F7 도 같은 규칙이다 — 파지 않고 사유만 남긴다
            bootstrap.Cheats.GrantEntranceStage();
            Assert.AreEqual(1, World.EntranceStage, "F7 이 차가 선 자리를 팠다");
            Assert.IsTrue(density.SequenceEqual(World.Field.Density));
            Assert.IsTrue(v.IsPlaced);

            // 차가 겹치지 않는 자리(착지 입구 쪽, 발자국 원이 x=12.35 까지)에 서 있는 건 구매를 안 막는다
            v.Seat(new Vector3(11.5f, -SurfaceWorld.TrenchDepth + 0.04f, LaneZ), 90f);
            Steps(10);
            Assert.IsNull(shop.EntranceBuyBlock(2), "겹치지 않는데 거부된다");
            Assert.IsTrue(shop.TryBuyEntrance(out reason), $"차가 비켰는데 거부 — {reason}");
            Assert.AreEqual(2, World.EntranceStage);
            Assert.AreEqual(moneyBefore - EntranceStages.Price(2), bootstrap.Finances.Money, "가격만큼 차감되지 않았다");
            yield return Settle();

            // 3단계는 F7 로 — 이번에도 차를 문 자리에 세우면 거부, 치우면 판다
            v.Seat(new Vector3(14f, -SurfaceWorld.TrenchDepth + 0.04f, LaneZ), 90f);
            Steps(10);
            bootstrap.Cheats.GrantEntranceStage();
            Assert.AreEqual(2, World.EntranceStage, "F7 이 차가 선 자리를 3단계로 팠다");
            Assert.IsTrue(Garage.Remove(K));
            bootstrap.Cheats.GrantEntranceStage();
            Assert.AreEqual(EntranceStages.Last, World.EntranceStage, "차를 치웠는데 F7 이 못 팠다");
        }

        [UnityTest]
        public IEnumerator F9_테스트_광맥은_차가_선_자리를_피해_옮겨_놓인다()
        {
            // 배선: 치트가 쥔 훅은 진짜 야드의 OverlapsBounds 다 — 지상에 선 ATV 를 감싼 상자를 물으면 이름이 돌아온다.
            var parked = PlaceAtv(new Vector3(-40f, 0f, 46f));
            Assert.AreEqual("ATV", bootstrap.Cheats.VehicleAt(new Bounds(parked.Foot + Vector3.up, new Vector3(1f, 2f, 1f))), "Cheats.VehicleAt 가 야드에 안 이어졌다");
            Assert.IsNull(bootstrap.Cheats.VehicleAt(new Bounds(parked.Foot + new Vector3(5f, 1f, 0f), new Vector3(1f, 2f, 1f))), "멀리 있는 상자에 차가 걸린다");

            // 광맥 (24, 45) 덩어리(3x3x3, x 24~27 · z 45~48)의 한가운데에 ATV 가 서 있다고 친다 — 스텁이지만 크기는 ATV 발자국(지름 1.7)과 높이(1.78)다.
            // 광맥이 놓이는 지표면 높이(y 0)의 차는 광맥 상자와 안 겹쳐 이 경로를 못 타므로(상자는 y -3~0, 차의 발은 y ≥ 0.04), 구덩이 속 차를 스텁으로 대신한다.
            var blocked = new Bounds(new Vector3(25.5f, -1.5f, 46.5f), new Vector3(1.7f, 1.78f, 1.7f));
            bootstrap.Cheats.VehicleAt = b => b.Intersects(blocked) ? "ATV" : null;
            bootstrap.Cheats.PlaceTestVeins();

            Assert.AreEqual(6, World.VeinOverrideCount, "6개 다 놓였어야 한다 (차 자리는 비켜서)");
            foreach (var (origin, type) in World.VeinOverrides)
            {
                var b = new Bounds();
                b.SetMinMax((Vector3)origin, (Vector3)(origin + Vector3Int.one * VeinDistribution.VeinSize));
                Assert.IsFalse(b.Intersects(blocked), $"{type} 광맥 {origin} 이 차가 선 자리에 놓였다");
            }
            var spot = World.VeinOverrides.Where(v => Mathf.Abs(v.origin.x - 24) <= 3 && Mathf.Abs(v.origin.z - 45) <= 3).ToList();
            Assert.IsFalse(spot.Any(s => s.origin.x == 24 && s.origin.z == 45), "원래 자리 (24,45) 에 광맥이 놓였다 — 비키지 않았다");
            Debug.Log($"[검증] F9 vs 차량: 차 자리 (24,45) 근처 광맥 {string.Join(", ", spot.Select(s => s.origin.ToString()))} — 모두 차 상자 밖, 6/6개 배치");
            yield return null;
        }

        // ═══ 결정성 ═══

        [UnityTest]
        public IEnumerator Step_경로_전체는_결정적이다_설치물_질의와_입구_경사로와_차량_정렬을_거쳐도_같은_입력은_같은_궤적이다()
        {
            // 경사로 표면 레일 + 착지 레일(장애물 질의가 켜진다), 조작 대기 중인 소형 트럭(차량끼리 밀어내기가 켜진다)
            int z = (int)SurfaceWorld.LaneZ;
            for (int x = SurfaceWorld.TrenchStartX; x < SurfaceWorld.TrenchEndX; x++)
                Assert.IsTrue(Yard.Rails.Place(RailNetwork.SurfaceRampCell(x, z), RailKind.Flat, Facing.East));
            Assert.IsTrue(Yard.Rails.Place(new Vector3Int(SurfaceWorld.TrenchEndX + 2, -SurfaceWorld.TrenchDepth, z), RailKind.Flat, Facing.East));
            yield return Settle();
            PlaceAtv(new Vector3(-3f, 0f, LaneZ));
            Inv.Add(ItemType.SmallTruck, 1);   // 4단계: 소형 트럭도 아이템이 있어 Install 이 인벤에서 한 개를 쓴다 (3단계에서는 아이템이 없어 야드로 직접 놓았다)
            Assert.IsTrue(Garage.Install(VehicleKind.SmallTruck, new Vector3(-12f, 0f, 40f), 90f), "무대: 소형 트럭");
            Steps(20);

            // 입력 대본: 직진 → 오른쪽으로 꺾으며 → 후진 → 정지 → 시선을 돌리며 직진
            var script = new List<VehicleInput>();
            for (int i = 0; i < 400; i++)
            {
                if (i < 150) script.Add(Forward(90f));
                else if (i < 200) script.Add(new VehicleInput { Move = new Vector2(1f, 1f).normalized, RouteBearingDeg = 120f });
                else if (i < 260) script.Add(new VehicleInput { Move = Vector2.down, RouteBearingDeg = 120f });
                else if (i < 300) script.Add(new VehicleInput { Move = Vector2.zero, RouteBearingDeg = 120f });
                else script.Add(new VehicleInput { Move = Vector2.up, RouteBearingDeg = 60f });
            }

            (List<Vector3> trace, Vector3 end, float speed, float heading) Run()
            {
                var v = Atv;
                v.Seat(new Vector3(-3f, 0.04f, LaneZ), 90f);
                Steps(30);   // 앉히기
                var trace = new List<Vector3>(script.Count);
                foreach (var input in script)
                {
                    v.Input = input;
                    Garage.Step(Dt);
                    trace.Add(v.Foot);
                }
                return (trace, v.Foot, v.Speed, v.HeadingDeg);
            }

            var a = Run();
            var b = Run();
            float worst = 0f;
            for (int i = 0; i < a.trace.Count; i++) worst = Mathf.Max(worst, (a.trace[i] - b.trace[i]).magnitude);
            Debug.Log($"[검증] Step 결정성: 400프레임 두 번 — 끝 {a.end:0.000} / {b.end:0.000}, 프레임별 최대 차이 {worst * 1000f:0.000}mm, 속도 {a.speed:0.000}/{b.speed:0.000}, 방향 {a.heading:0.00}/{b.heading:0.00}");
            Assert.Less(Vector3.Distance(a.trace[0], a.end), 100f);
            Assert.Greater((a.end - new Vector3(-3f, 0f, LaneZ)).magnitude, 8f, "무대: 실제로 달렸다");
            Assert.LessOrEqual(worst, 0.0001f, "같은 입력인데 궤적이 다르다 — Step 경로에 비결정이 있다");
            Assert.AreEqual(a.speed, b.speed, 1e-4f);
            Assert.AreEqual(a.heading, b.heading, 1e-3f);
        }
    }
}
