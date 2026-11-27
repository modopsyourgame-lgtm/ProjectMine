using System.Collections;
using System.Collections.Generic;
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
    /// **4단계 — 실제 소형·대형 트럭 (<see cref="Vehicle"/> + <see cref="VehicleMotor"/> + <see cref="VehicleYard.Step"/>)** 으로 3단계가 ATV 로 증명한 것을 되풀이한다.
    /// 3단계는 트럭 입구 게이트를 같은 치수의 스탠드인 CharacterController(EntrancePassageTests)로만 증명했고, 설치물·차량끼리는 ATV 로만 돌렸다. 이 파일이 그 빈 칸을 닫는다.
    ///  - 입구: 진짜 GameBootstrap 지형 + 상점에서 산 단계로, 트럭을 지상에서 전속으로 입구에 몬다 — 1단계 끝 벽 / 2단계 문틀(폭 2.2 &lt; 2r=2.50, 높이 2.2 &lt; CC 높이 3.00 둘 다) 막힘 / 3단계 통과, 되돌아 나오기
    ///    + 문 한 치수만 바꿔 임계 ±0.05 (폭 2r=2.50 / 높이 CC 높이 3.00)에서 문틀 막힘/통과 — 스탠드인(EntrancePassageTests)이 아니라 실제 Vehicle 의 모터로
    ///    + 1단계는 닫힌 벽 앞(13.73)에서 서고 문틀(14.1)이 아니다 / 2단계 문은 폭만 남겨도 높이만 남겨도 막는다(한 치수씩 3단계 값으로 풀어 몬다)
    ///  - 설치물은 장애물: 컨베이어 줄·상자 줄·평 레일 줄·경사 레일 줄에 전속 돌진 → 침투 ≤ 5mm · 설치물 불변, 트럭 키(2.65m → 칸 3층)의 **윗층 칸**(발 위 2m)도 막고 ATV 는 그 밑을 지난다
    ///  - 차량이 선 칸 · 설치물이 있는 칸: 트럭을 칸 경계(정수 중심)에 세워 발자국 반지름 1.275(12열 x 3층)가 맞는지, 그 칸의 설치 거부 · 설치물이 있는 칸에 트럭 설치 거부(옆 열 1.0m · 윗층 발 위 2m) · 같은 자리 ATV 대조
    ///  - 몸통 색이 명세(주황 · 짙은 빨강)이고 실제 Body 렌더러 재질에 입혀지는가
    ///  - 차량끼리: 세 종류 모든 ordered 쌍을 정면·옆으로 박는다 → 서로 막고 올라타지 않고 밀지 않는다
    /// 무대: 지상 평지(x &lt; 0)는 진짜 부트스트랩 그대로, 지하는 깊이 20 에 정수 평면 바닥의 방(CellStage.Room). 시간은 60fps 고정, Update 는 끄고 Step 을 직접 부른다.
    /// 판매 합산(세 대 동시 포함)은 4a 의 VehicleShopTests 가 이미 트럭으로 증명했다. 좁은 굴·드릴 경사 갱도는 VehicleTruckTunnelTests / VehicleShaftTests, Q/X/F/E 는 VehicleTruckInteractionTests.
    /// </summary>
    public class VehicleTruckTests
    {
        const float Dt = 1f / 60f;

        /// <summary>지하 방의 바닥 평면 y (방의 가장 낮은 공기 칸 y).</summary>
        const int FloorY = -20;

        /// <summary>입구 트렌치·문 중심선 z (칸 31 의 한가운데).</summary>
        const float LaneZ = 31.5f;

        // 방: x 20~55, z 22~41, 칸 y -20 ~ -16 (36 x 20 x 5)
        static readonly Vector3Int RoomMin = new Vector3Int(20, FloorY, 22);
        static readonly Vector3Int RoomSize = new Vector3Int(36, 5, 20);

        static readonly VehicleKind[] AllKinds = { VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck };

        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        VehicleYard Garage => bootstrap.Vehicles;
        Inventory Inv => bootstrap.Inventory;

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

        static string Name(VehicleKind kind) => VehicleSpec.DisplayName(kind);

        /// <summary>인벤에 이 종류의 아이템이 없으면 한 개 넣는다 (설치가 게임과 같은 길로 인벤에서 한 개를 쓴다 — 이미 있으면 더 주지 않는다).</summary>
        void GiveItem(VehicleKind kind)
        {
            var item = ItemDatabase.ItemOf(kind);
            if (Inv.TotalCount(item) == 0) Inv.Add(item, 1);
        }

        /// <summary>게임과 같은 경로(아이템 소비 · CanInstall · Install)로 놓고 40프레임 지면에 앉힌다.</summary>
        Vehicle Place(VehicleKind kind, Vector3 point, float yaw = 90f)
        {
            GiveItem(kind);
            Assert.IsTrue(Garage.CanInstall(kind, point, yaw, out string why), $"무대: {Name(kind)} 를 놓을 수 있어야 한다 — {why}");
            Assert.IsTrue(Garage.Install(kind, point, yaw), $"무대: {Name(kind)} 설치");
            Steps(40);
            return Garage.Get(kind);
        }

        /// <summary>설치된 모든 차량을 걷는다 (무대 정리 — 아이템이 인벤으로 돌아온다).</summary>
        void RemoveAllVehicles()
        {
            foreach (var kind in AllKinds)
            {
                if (!Garage.IsPlaced(kind)) continue;
                Garage.Get(kind).Halt();
                Assert.IsTrue(Garage.Remove(kind), $"무대 정리: {Name(kind)} 철거");
            }
        }

        // ═══ 입구 (진짜 트럭 · 진짜 부트스트랩 지형 · 상점에서 산 단계) ═══

        struct Run
        {
            public bool Reached, Blocked;
            public float EndX, EndY, EndZ, MaxSpeed, MinZ, MaxZ;
            public int BlockedFrames, MaxBlockedRun, Frames;
        }

        /// <summary>
        /// 지상 x=-22 에서 시선 +x 로 W 를 유지해 광산 안(x ≥ 17)에 닿거나 막힐 때까지(최대 1500프레임) 몬다. 트렌치 시작(x=2)까지 24m 를 달려와 트럭도 최고 속도(7 m/s)에 이른 채 입구를 만난다
        /// (대형 트럭이 7 m/s 에 이르는 데 8.2m). 막힘은 모터의 스톨 가드(<see cref="Vehicle.Blocked"/>)로 잡고, 막혀서 선 지 0.5초가 되면 멈춘다.
        /// </summary>
        Run DriveIntoMine(VehicleKind kind, float zOffset = 0f)
        {
            var start = new Vector3(-22f, 0f, LaneZ + zOffset);
            var v = Garage.Get(kind);
            if (v.IsPlaced) v.Seat(start + Vector3.up * VehicleSpec.SkinWidth(kind), 90f);
            else { GiveItem(kind); Assert.IsTrue(Garage.Install(kind, start, 90f), $"무대: 지상에 {Name(kind)} 를 놓는다"); }
            Steps(40);

            var run = new Run { MinZ = float.MaxValue, MaxZ = float.MinValue };
            v.Input = Forward();
            int blockedRun = 0;
            for (int f = 0; f < 1500; f++)
            {
                Garage.Step(Dt);
                run.Frames = f + 1;
                run.MaxSpeed = Mathf.Max(run.MaxSpeed, v.Speed);
                if (v.Foot.x > 2f) { run.MinZ = Mathf.Min(run.MinZ, v.Foot.z); run.MaxZ = Mathf.Max(run.MaxZ, v.Foot.z); }
                if (v.Blocked) { run.BlockedFrames++; blockedRun++; run.MaxBlockedRun = Mathf.Max(run.MaxBlockedRun, blockedRun); } else blockedRun = 0;
                if (v.Foot.x >= 17f) { run.Reached = true; break; }
                if (blockedRun > 30) break;   // 막혀서 선 지 0.5초
            }
            run.Blocked = v.Blocked;
            run.EndX = v.Foot.x;
            run.EndY = v.Foot.y;
            run.EndZ = v.Foot.z;
            return run;
        }

        /// <summary>상점에서 입구 단계를 산다 (진짜 구매 경로 — 돈 확인 · 거부 사유 · 광석 정산). 중간 단계부터 차례로.</summary>
        IEnumerator BuyEntranceStage(int stage)
        {
            bootstrap.Finances.Earn(30000);
            for (int s = World.EntranceStage + 1; s <= stage; s++)
            {
                Assert.IsTrue(bootstrap.Shop.TryBuyEntrance(out string reason), $"무대: {s}단계를 못 샀다 — {reason}");
                yield return Settle();
            }
            Assert.AreEqual(stage, World.EntranceStage);
        }

        static string Describe(Run r) =>
            $"도달 {r.Reached}, 끝 ({r.EndX:0.00}, {r.EndY:0.00}, z {r.EndZ:0.00}), 막힘 {r.Blocked}(총 {r.BlockedFrames}프레임, 최장 {r.MaxBlockedRun}), 최고 속도 {r.MaxSpeed:0.0}, 트렌치 안 z 범위 {r.MinZ:0.00}~{r.MaxZ:0.00}, {r.Frames}프레임";

        [UnityTest]
        public IEnumerator 입구_1단계에서_실제_트럭은_전속으로_끝_벽_앞까지_가서_막히고_광산_안에_못_들어간다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            Assert.AreEqual(1, World.EntranceStage);
            yield return Settle();

            var run = DriveIntoMine(kind);
            var v = Garage.Get(kind);
            float wallStop = 15f - v.Footprint;   // 끝 벽 면(x=15) 앞에 발자국 원이 닿는 자리
            Debug.Log($"[검증] 입구 1단계 — 실제 {Name(kind)}(최고 속도 {VehicleSpec.MaxSpeed(kind):0} m/s): {Describe(run)} (끝 벽 앞 기대 x={wallStop:0.00})");
            Assert.IsFalse(run.Reached, $"1단계인데 {Name(kind)} 가 광산 안(x≥17)에 들어갔다");
            Assert.IsTrue(run.Blocked, "막혔는데 스톨 가드(막힘 플래그)가 안 섰다");
            Assert.Less(run.EndX, 15f, "트럭이 끝 벽(x=15)을 넘었다");
            Assert.GreaterOrEqual(run.EndX, wallStop - 0.3f, $"끝 벽 앞({wallStop:0.00})까지 못 갔다 — 트렌치 중간에서 막혔다 (트렌치 폭 3.0 을 트럭(E {VehicleSpec.EffectiveWidth(kind):0.00})이 지나야 한다)");
            // 닫힌 벽과 "틀이 달린 문"을 가른다: 닫힌 벽(x=15 평면)이면 발자국 원이 벽 면에 정확히 닿는 wallStop(13.73)에 서고, 2.2 x 2.2 문이 뚫려 있으면 둥근 몸이 문 입구에 파고든 뒤(약 0.4m) 문틀에서 멈춘다(14.1).
            // 하한만(wallStop - 0.3) 보면 14.1 도 통과해서 "1단계에 문이 있어도" 이 시험이 통과한다 — 양쪽을 조인다. (1단계에 문이 없다는 사실은 ATV 시험(VehicleIntegrationTests)과 여기서 같이 지킨다.)
            Assert.AreEqual(wallStop, run.EndX, 0.1f, $"닫힌 벽 앞({wallStop:0.00})이 아니라 {run.EndX:0.00} 에서 멈췄다 — 1단계에 문틀(2단계 문은 약 14.1)이 있다");
            Assert.AreEqual(-SurfaceWorld.TrenchDepth, run.EndY, 0.25f, "트럭이 착지면(y=-5)에 서지 못했다");
            Assert.Greater(run.MaxSpeed, VehicleSpec.MaxSpeed(kind) - 0.5f, "전속으로 입구를 만나지 않았다 — 무대 문제");
            Assert.Greater(run.MinZ, 30.0f, "트렌치(z 30~33) 안에서 옆으로 샜다");
            Assert.Less(run.MaxZ, 33.0f, "트렌치(z 30~33) 안에서 옆으로 샜다");
        }

        [UnityTest]
        public IEnumerator 입구_2단계에서_실제_트럭은_문틀에서_막히고_ATV_는_같은_문으로_들어간다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            yield return BuyEntranceStage(2);
            // 문 2.2 x 2.2 — 트럭은 폭(2.2 < 2r=2.50)도 높이(2.2 < CC 높이 3.00)도 모자라 두 가지가 다 막는다.
            Assert.Less(EntranceStages.DoorWidth(2), VehicleSpec.PassThroughWidth(kind), "무대: 문 폭이 트럭 통과 임계보다 좁아야 한다");
            Assert.Less(EntranceStages.DoorHeight(2), VehicleSpec.PassThroughHeight(kind), "무대: 문 높이가 트럭 통과 임계보다 낮아야 한다");

            var run = DriveIntoMine(kind);
            var v = Garage.Get(kind);
            float wallStop = 15f - v.Footprint;
            Debug.Log($"[검증] 입구 2단계(문 {EntranceStages.DoorWidth(2):0.#} x {EntranceStages.DoorHeight(2):0.#}) — 실제 {Name(kind)}: {Describe(run)} (문틀 평면 x=15, 끝 벽 정지 기대 {wallStop:0.00})");
            Assert.IsFalse(run.Reached, $"2단계 문({EntranceStages.DoorWidth(2):0.#})에 {Name(kind)}(통과 임계 폭 {VehicleSpec.PassThroughWidth(kind):0.00} · 높이 {VehicleSpec.PassThroughHeight(kind):0.00})가 들어갔다");
            Assert.IsTrue(run.Blocked, "막혔는데 스톨 가드가 안 섰다");
            // 막힌 자리는 문틀 앞이다: 문 평면(x=15)을 넘지 않았고, 트렌치 중간이 아니라 착지 끝(끝 벽 앞)까지 왔다.
            Assert.Less(run.EndX, 15f, "트럭이 문 평면(x=15)을 넘었다");
            Assert.GreaterOrEqual(run.EndX, wallStop - 0.3f, $"문틀 앞({wallStop:0.00})까지도 못 갔다 — 문이 아니라 트렌치 어디선가 막혔다");
            // 문이 열려 있다는 증거: 1단계 닫힌 벽에서는 정확히 wallStop 에 서지만, 2단계에서는 둥근 몸(구)이 문 입구에 부분적으로 파고든 뒤(약 0.4m) 문틀에서 멈춘다.
            Assert.GreaterOrEqual(run.EndX, wallStop + 0.05f, $"끝 벽 앞({wallStop:0.00})에서 멈췄다 — 문이 안 열려 있다(벽에서 막힘). 문틀에서 막혀야 한다");
            Assert.Less(run.EndX, 14.6f, "문틀을 한참 지나 안으로 들어간 채 막혔다");
            Assert.AreEqual(-SurfaceWorld.TrenchDepth, run.EndY, 0.25f, "트럭이 착지면(y=-5)에 서지 못했다");
            Assert.Greater(run.MaxSpeed, VehicleSpec.MaxSpeed(kind) - 0.5f, "전속으로 입구를 만나지 않았다 — 무대 문제");

            // 같은 문으로 ATV 는 들어간다 (대조군 — 문이 막은 게 트럭 크기 때문이라는 증명). 먼저 트럭을 걷어 길을 비운다.
            RemoveAllVehicles();
            var atv = DriveIntoMine(VehicleKind.Atv);
            Debug.Log($"[검증] 입구 2단계 대조군 — 실제 ATV: {Describe(atv)}");
            Assert.IsTrue(atv.Reached, $"같은 2단계 문에 ATV 가 못 들어갔다: {Describe(atv)}");
            Assert.AreEqual(0, atv.BlockedFrames, "ATV 가 문을 지나며 막힘 플래그가 섰다");
        }

        [UnityTest]
        public IEnumerator 입구_2단계_문은_폭만으로도_높이만으로도_실제_트럭을_막는다_한_치수를_3단계_값으로_풀어도_다른_치수가_막는다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            // 위 시험은 2.2 x 2.2 문을 통째로 몬다 — 트럭을 막은 것이 폭인지 높이인지는 가르지 못한다(폭만 3.0 으로 풀어도, 높이만 3.5 로 풀어도 같은 문틀 앞에서 서서 위 단언이 그대로 통과한다).
            // 여기서는 2단계 문의 한 치수만 3단계 값으로 풀어 다른 치수 하나만 남기고 각각 몬다: 폭만 남은 문(2.2 x 3.5)과 높이만 남은 문(3.0 x 2.2) 모두 막아야 하고, 둘 다 푼 문(= 3단계 3.0 x 3.5)은 지나야 한다.
            // 치수는 입구 단계 표(EntranceStages)에서 읽는다 — 2단계 문 폭·높이가 바뀌면(폭 3.0 이나 높이 3.5 로) 이 시험이 실제 주행으로 깨진다.
            float w2 = EntranceStages.DoorWidth(2), h2 = EntranceStages.DoorHeight(2), w3 = EntranceStages.DoorWidth(3), h3 = EntranceStages.DoorHeight(3);
            Assert.Less(w2, VehicleSpec.PassThroughWidth(kind), "무대: 2단계 문 폭이 트럭 통과 임계보다 좁아야 한다");
            Assert.Less(h2, VehicleSpec.PassThroughHeight(kind), "무대: 2단계 문 높이가 트럭 통과 임계보다 낮아야 한다");
            Assert.Greater(w3, VehicleSpec.PassThroughWidth(kind), "무대: 풀어 주는 3단계 폭은 트럭이 지나야 한다");
            Assert.Greater(h3, VehicleSpec.PassThroughHeight(kind), "무대: 풀어 주는 3단계 높이는 트럭이 지나야 한다");

            yield return FreshDoor(w2, h3);   // 높이를 풀었다 — 폭 2.2 만 남는다
            var widthOnly = DriveIntoMine(kind);
            yield return FreshDoor(w3, h2);   // 폭을 풀었다 — 높이 2.2 만 남는다
            RemoveAllVehicles();
            var heightOnly = DriveIntoMine(kind);
            yield return FreshDoor(w3, h3);   // 둘 다 풀었다 — 3단계 문 (대조)
            RemoveAllVehicles();
            var both = DriveIntoMine(kind);

            float wallStop = 15f - Garage.Get(kind).Footprint;
            Debug.Log($"[검증] 입구 2단계 문 한 치수씩 — 실제 {Name(kind)} (통과 임계 폭 {VehicleSpec.PassThroughWidth(kind):0.00} · 높이 {VehicleSpec.PassThroughHeight(kind):0.00}, 끝 벽 정지 {wallStop:0.00})\n" +
                      $"        폭만 남은 문 {w2:0.0} x {h3:0.0}: {Describe(widthOnly)}\n" +
                      $"        높이만 남은 문 {w3:0.0} x {h2:0.0}: {Describe(heightOnly)}\n" +
                      $"        둘 다 푼 문 {w3:0.0} x {h3:0.0}: {Describe(both)}");
            Assert.IsFalse(widthOnly.Reached, $"{Name(kind)}: 폭 {w2:0.0}(< 2r={VehicleSpec.PassThroughWidth(kind):0.00})만 남은 문에 들어갔다: {Describe(widthOnly)}");
            Assert.IsTrue(widthOnly.Blocked, $"{Name(kind)}: 폭이 막았는데 스톨 가드가 안 섰다");
            Assert.GreaterOrEqual(widthOnly.EndX, wallStop + 0.05f, $"{Name(kind)}: 폭만 남은 문인데 끝 벽 앞에서 멈췄다 — 문이 안 열려 있다");
            Assert.Less(widthOnly.EndX, 15f, $"{Name(kind)}: 문 평면(x=15)을 넘었다");
            Assert.IsFalse(heightOnly.Reached, $"{Name(kind)}: 높이 {h2:0.0}(< CC 높이 {VehicleSpec.PassThroughHeight(kind):0.00})만 남은 문에 들어갔다: {Describe(heightOnly)}");
            Assert.IsTrue(heightOnly.Blocked, $"{Name(kind)}: 높이가 막았는데 스톨 가드가 안 섰다");
            Assert.GreaterOrEqual(heightOnly.EndX, wallStop + 0.05f, $"{Name(kind)}: 높이만 남은 문인데 끝 벽 앞에서 멈췄다 — 문이 안 열려 있다");
            Assert.Less(heightOnly.EndX, 15f, $"{Name(kind)}: 문 평면(x=15)을 넘었다");
            Assert.IsTrue(both.Reached, $"{Name(kind)}: 둘 다 푼 문({w3:0.0} x {h3:0.0})도 못 지났다 — 막힘이 문이 아니다: {Describe(both)}");
            Assert.AreEqual(0, both.BlockedFrames, $"{Name(kind)}: 둘 다 푼 문을 지나며 막힘 플래그가 섰다");
        }

        [UnityTest]
        public IEnumerator 입구_3단계에서_실제_트럭은_전속으로_문을_지나_안으로_들어가고_끼이지_않는다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            yield return BuyEntranceStage(3);

            var run = DriveIntoMine(kind);
            Debug.Log($"[검증] 입구 3단계(문 {EntranceStages.DoorWidth(3):0.#} x {EntranceStages.DoorHeight(3):0.#}) — 실제 {Name(kind)}: {Describe(run)} (여유: 폭 {(EntranceStages.DoorWidth(3) - VehicleSpec.PassThroughWidth(kind)) / 2f:0.000}/쪽, 높이 {EntranceStages.DoorHeight(3) - VehicleSpec.PassThroughHeight(kind):0.00})");
            Assert.IsTrue(run.Reached, $"3단계인데 {Name(kind)} 가 문을 못 지났다: {Describe(run)}");
            Assert.AreEqual(0, run.BlockedFrames, "문을 지나는 동안 막힘 플래그(스톨 가드)가 섰다 — 끼었다");
            Assert.AreEqual(-SurfaceWorld.TrenchDepth, run.EndY, 0.25f, "트럭이 문 안 바닥(y=-5)에 서지 못했다");
            Assert.Less(run.EndX, EntranceStages.DigEndX, "트럭이 문 끝(18.5)을 넘었다 — 지형 밖으로 샜다");
            Assert.Greater(run.MaxSpeed, VehicleSpec.MaxSpeed(kind) - 0.5f, "전속으로 문을 만나지 않았다 — 무대 문제");
        }

        [UnityTest]
        public IEnumerator 입구_3단계에서_트럭이_중심선에서_옆으로_어긋나도_여유_0점275_안이면_지나고_0점35_이상이면_못_들어간다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            // 사람이 모는 차는 정확히 중심선(z 31.5)에 서지 않는다. 트렌치·문 폭 3.0 에서 트럭 통과 폭 2r = 2.45 의 여유는 ±0.275.
            // ±0.2 는 여유 안이라 지나야 하고, ±0.35 는 여유 밖이라 광산 안(x≥17)에 못 들어가야 한다. ±0.3 은 경계 띠(0.275~0.325)라 로그로만 남긴다.
            // 여유를 넘은 트럭은 트렌치 벽과 경사로 가장자리 사이에 끼어 **경사로 위 허공에 뜬 채** 멈춘다 (발 y 가 -1.2~-1.6, 끝 벽 앞) —
            // 같은 자리에서 순정 CharacterController(모터 없음)도 똑같이 끼는 것을 실측으로 확인했다(오차 0.00m): 모터가 아니라 3.0m 트렌치 지오메트리의 성질이다.
            yield return BuyEntranceStage(3);
            var sb = new StringBuilder($"[검증] 입구 3단계 중심선 어긋남 — {Name(kind)} (트렌치/문 폭 3.0, 통과 폭 {VehicleSpec.PassThroughWidth(kind):0.00} → 여유 ±{(3.0f - VehicleSpec.PassThroughWidth(kind)) / 2f:0.000})" + System.Environment.NewLine);
            var failures = new List<string>();
            foreach (float offset in new[] { -0.2f, 0.2f, -0.3f, 0.3f, -0.35f, 0.35f })
            {
                var run = DriveIntoMine(kind, offset);
                sb.AppendLine($"        시작 z {LaneZ + offset:0.00} ({offset:+0.0#;-0.0#}): {Describe(run)}");
                if (Mathf.Abs(offset) <= 0.2f)
                {
                    if (!run.Reached) failures.Add($"어긋남 {offset:+0.0;-0.0}: 여유 안인데 못 들어갔다 — {Describe(run)}");
                    if (run.BlockedFrames > 0) failures.Add($"어긋남 {offset:+0.0;-0.0}: 들어갔지만 막힘 플래그가 {run.BlockedFrames}프레임 섰다");
                }
                else if (Mathf.Abs(offset) >= 0.35f)
                {
                    if (run.Reached) failures.Add($"어긋남 {offset:+0.00;-0.00}: 여유 밖인데 광산 안에 들어갔다 — {Describe(run)}");
                    if (!run.Blocked) failures.Add($"어긋남 {offset:+0.00;-0.00}: 못 들어가는데 막힘 플래그가 안 섰다");
                    if (run.EndX >= 15f) failures.Add($"어긋남 {offset:+0.00;-0.00}: 끝 벽 평면(x=15)을 넘었다 — {Describe(run)}");
                }
            }
            Debug.Log(sb.ToString());
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        [UnityTest]
        public IEnumerator 입구_3단계에서_문_안_트럭은_경사로를_올라_지상으로_나온다_들어간_길_그대로_되돌아(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            yield return BuyEntranceStage(3);

            // 문 안쪽 끝 가까이(x=16.5 — 발자국이 문 끝 18.5 에 닿지 않는 자리)에서 서쪽(yaw 270)을 보고 놓는다 — 제자리 회전이 없는 모델이라 안에서 돌아 나올 수 없다 (문 안에서 돌릴 폭도 없다).
            var v = Place(kind, new Vector3(16.5f, -SurfaceWorld.TrenchDepth, LaneZ), 270f);
            v.Input = Forward(270f);
            int blocked = 0, air = 0, frames = 0;
            float maxSpeed = 0f;
            for (; frames < 1500; frames++)
            {
                Garage.Step(Dt);
                maxSpeed = Mathf.Max(maxSpeed, v.Speed);
                if (v.Blocked) blocked++;
                if (!v.Controller.isGrounded) air++;
                if (v.Foot.y > -0.3f && v.Foot.x < 1.5f) break;
            }
            Debug.Log($"[검증] 입구 3단계 되돌아 나오기 — {Name(kind)}: {frames}프레임({frames * Dt:0.0}초) 만에 끝 ({v.Foot.x:0.00}, {v.Foot.y:0.00}), 막힘 {blocked}프레임, 공중 {air}프레임, 최고 속도 {maxSpeed:0.0}");
            Assert.Less(frames, 1500, $"{Name(kind)} 가 문 안에서 지상으로 못 나왔다: 끝 {v.Foot:0.00}");
            Assert.AreEqual(0, blocked, "나오는 동안 막힘 플래그가 섰다");
            Assert.Greater(v.Foot.y, -0.3f);
        }

        [UnityTest]
        public IEnumerator 입구_3단계에서_들어간_트럭은_제자리에서_못_도니_S_후진으로_같은_길을_거슬러_경사로를_올라_지상까지_나온다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            // 제자리 회전이 없는 모델이라(속도 0 이면 선회도 느리다) 문 안에서는 돌아 나올 수 없다 — 사람은 후진(S, heading 유지, 최대 속도 x 0.4)으로 빠져나와야 한다.
            // 앞으로 들어가 문 안(x≥17)에 선 트럭이 S 만 눌러 트렌치 → 29° 경사로를 뒤로 올라 지상에 나오는지 본다.
            yield return BuyEntranceStage(3);
            var run = DriveIntoMine(kind);
            Assert.IsTrue(run.Reached, $"무대: {Name(kind)} 가 문 안에 들어가야 한다 — {Describe(run)}");
            var v = Garage.Get(kind);
            v.Halt();
            Steps(30);
            Assert.Less(v.Speed, 0.01f, "무대: 문 안에서 멈췄어야 한다");

            float reverseMax = VehicleSpec.MaxReverseSpeed(kind);
            v.Input = new VehicleInput { Move = new Vector2(0f, -1f), RouteBearingDeg = 90f };   // 시선은 계속 +x (문 쪽) — 차체 방향도 +x 로 남는다
            int blocked = 0, air = 0, frames = 0;
            float minSpeed = 0f, headingDrift = 0f;
            for (; frames < 2400; frames++)
            {
                Garage.Step(Dt);
                minSpeed = Mathf.Min(minSpeed, v.Speed);
                headingDrift = Mathf.Max(headingDrift, Mathf.Abs(Mathf.DeltaAngle(90f, v.HeadingDeg)));
                if (v.Blocked) blocked++;
                if (!v.Controller.isGrounded) air++;
                if (v.Foot.y > -0.3f && v.Foot.x < 1.5f) break;
            }
            Debug.Log($"[검증] 입구 3단계 후진으로 나오기 — {Name(kind)}: {frames}프레임({frames * Dt:0.0}초) 만에 끝 ({v.Foot.x:0.00}, {v.Foot.y:0.00}), 막힘 {blocked}프레임, 공중 {air}프레임, 최고 후진 속도 {-minSpeed:0.00} (상한 {reverseMax:0.00}), 방향 편차 최대 {headingDrift:0.0}도");
            Assert.Less(frames, 2400, $"{Name(kind)} 가 후진으로 지상까지 못 나왔다: 끝 {v.Foot:0.00}");
            Assert.AreEqual(0, blocked, "후진해 나오는 동안 막힘 플래그가 섰다");
            Assert.Greater(v.Foot.y, -0.3f);
            Assert.AreEqual(-reverseMax, minSpeed, 0.1f, "후진 최대 속도가 아니다");
            Assert.Less(headingDrift, 1f, "후진하는데 차체 방향이 돌았다");
        }

        [UnityTest]
        public IEnumerator 입구_확장은_트럭_캡슐과_겹치면_거부하고_사유에_트럭_이름이_있으며_비키면_된다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            bootstrap.Finances.Earn(30000);
            var shop = bootstrap.Shop;
            yield return Settle();

            // 착지 끝 벽 바로 앞(x=13.6 → 발자국 원이 x=14.875 까지. 트럭 반지름이 커서 끝 벽 면 x=15 에 닿는 13.725 보다 안쪽이다)에 트럭이 서 있다 — 2단계 문 상자(x 14.5~)와 겹친다
            var v = Place(kind, new Vector3(13.6f, -SurfaceWorld.TrenchDepth, LaneZ));
            var density = (ushort[])World.Field.Density.Clone();
            int revision = World.Revision, moneyBefore = bootstrap.Finances.Money;

            string preview = shop.EntranceBuyBlock(2);
            bool ok = shop.TryBuyEntrance(out string reason);
            Debug.Log($"[검증] 입구 확장 vs {Name(kind)}: 트럭 @ {v.Foot:0.00} → 상점 2단계 구매 {(ok ? "성공" : "거부")} — \"{reason}\" (미리보기 \"{preview}\"), 돈 {moneyBefore:N0} → {bootstrap.Finances.Money:N0}");
            Assert.IsFalse(ok, "트럭이 파낼 자리에 서 있는데 구매됐다");
            StringAssert.Contains(Name(kind), reason);
            StringAssert.Contains("입구를 넓힐 수 없다", reason);
            Assert.AreEqual(reason, preview, "상점 미리보기 사유가 실제 거부 사유와 다르다");
            Assert.AreEqual(moneyBefore, bootstrap.Finances.Money, "거부됐는데 돈이 빠졌다");
            Assert.AreEqual(1, World.EntranceStage);
            Assert.IsTrue(density.SequenceEqual(World.Field.Density), "거부됐는데 밀도가 바뀌었다 (원자성)");
            Assert.AreEqual(revision, World.Revision);

            // 치트 F7 도 같은 규칙이다 — 파지 않고 사유만 남긴다
            bootstrap.Cheats.GrantEntranceStage();
            Assert.AreEqual(1, World.EntranceStage, "F7 이 트럭이 선 자리를 팠다");
            Assert.IsTrue(density.SequenceEqual(World.Field.Density));

            // 트럭 발자국 원(반지름 1.275)이 문 상자(x≥14.5)에 안 닿는 자리(x=11.5 → 12.775 까지)로 비키면 구매된다
            v.Seat(new Vector3(11.5f, -SurfaceWorld.TrenchDepth + VehicleSpec.SkinWidth(kind), LaneZ), 90f);
            Steps(10);
            Assert.IsNull(shop.EntranceBuyBlock(2), "겹치지 않는데 거부된다");
            Assert.IsTrue(shop.TryBuyEntrance(out reason), $"트럭이 비켰는데 거부 — {reason}");
            Assert.AreEqual(2, World.EntranceStage);
            Assert.AreEqual(moneyBefore - EntranceStages.Price(2), bootstrap.Finances.Money, "가격만큼 차감되지 않았다");
        }

        // ── 문 한 치수만 바꿔 가며 재는 경계 (실제 트럭 — EntrancePassageTests 의 스탠드인 경계 시험의 실제 Vehicle 판) ──

        /// <summary>
        /// 월드를 처음 상태로 되돌린 뒤 **임의 폭 x 높이** 문을 판다 (단계 문과 같은 상자·같은 부호 있는 거리 식 — <see cref="EntranceStages.SignedDistance(float,float,float,float,float)"/>).
        /// 단계 정수는 안 건드린다 (1단계 그대로) — 물리 임계를 재는 용도라 상점·세이브와 무관하다. EntrancePassageTests.FreshDoor 와 같은 식이다.
        /// </summary>
        IEnumerator FreshDoor(float width, float height)
        {
            Assert.LessOrEqual(width, EntranceStages.DoorWidth(EntranceStages.Last) + 1e-4f, "프로브 문이 3단계 상자보다 넓다");
            Assert.LessOrEqual(height, EntranceStages.DoorHeight(EntranceStages.Last) + 1e-4f, "프로브 문이 3단계 상자보다 높다");
            World.Generate();

            Bounds box = EntranceStages.DigBounds(EntranceStages.Last);
            int i0 = Mathf.Max(0, WorldSettings.SampleIndexOf(box.min.x - 1f));
            int i1 = Mathf.Min(DensityField.SX - 1, WorldSettings.SampleIndexOf(box.max.x + 1f));
            int k0 = Mathf.Max(0, WorldSettings.SampleIndexOf(box.min.z - 1f));
            int k1 = Mathf.Min(DensityField.SZ - 1, WorldSettings.SampleIndexOf(box.max.z + 1f));
            int j0 = Mathf.Max(0, WorldSettings.SampleIndexOfY(box.min.y - 1f));
            int j1 = Mathf.Min(DensityField.SY - 1, WorldSettings.SampleIndexOfY(box.max.y + 1f));
            DensityField field = World.Field;
            for (int j = j0; j <= j1; j++)
            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
            {
                float sd = EntranceStages.SignedDistance(width, height, WorldSettings.SampleCenter(i), WorldSettings.SampleCenterY(j), WorldSettings.SampleCenter(k));
                ushort cavity = DensityScale.FromFloat(0.5f + sd);
                int n = DensityField.Index(i, j, k);
                if (cavity < field.Density[n]) field.Density[n] = cavity;
            }
            World.MarkDirtyRange(i0, j0, k0, i1, j1, k1);
            yield return Settle();
        }

        const float ProbeMargin = 0.05f;   // 임계 앞뒤 간격 — 표본 간격(0.5)의 1/10 이라 모서리 둥글림(≈0.1)이 임계 한쪽으로 쏠려도 판정이 안 뒤집힌다

        [UnityTest]
        public IEnumerator 문_폭의_실제_통과_임계는_실제_트럭도_2r이다_0점05_좁으면_문틀에서_막히고_0점05_넓으면_지난다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            // 문 높이는 3단계(3.5)로 넉넉히 — 막는 건 오직 폭이다. 스탠드인 CharacterController 가 아니라 실제 Vehicle(턱 보조·서브스텝·접지 붙이기)이 문틀을 만난다.
            float threshold = VehicleSpec.PassThroughWidth(kind), e = VehicleSpec.EffectiveWidth(kind);
            float narrow = threshold - ProbeMargin, wide = threshold + ProbeMargin;
            float tallDoor = EntranceStages.DoorHeight(EntranceStages.Last);

            yield return FreshDoor(narrow, tallDoor);
            var blocked = DriveIntoMine(kind);
            yield return FreshDoor(wide, tallDoor);
            RemoveAllVehicles();
            var through = DriveIntoMine(kind);

            Debug.Log($"[검증] 문 폭 임계 — 실제 {Name(kind)} (r {VehicleSpec.ControllerRadius(kind):0.000}, 2r {threshold:0.000}, E {e:0.000}), 문 높이 {tallDoor:0.0}\n" +
                      $"        문 {narrow:0.000} (2r-{ProbeMargin}): {Describe(blocked)}\n" +
                      $"        문 {wide:0.000} (2r+{ProbeMargin}, E 보다 {e - wide:0.000} 좁다): {Describe(through)}");
            Assert.IsFalse(blocked.Reached, $"{Name(kind)}: 문 {narrow:0.000}(2r-{ProbeMargin})에 들어갔다: {Describe(blocked)}");
            Assert.IsTrue(blocked.Blocked, $"{Name(kind)}: 막혔는데 스톨 가드(막힘 플래그)가 안 섰다");
            Assert.GreaterOrEqual(blocked.EndX, 13f, $"{Name(kind)}: 문틀이 아니라 트렌치 어디선가 막혔다: {Describe(blocked)}");
            Assert.Less(blocked.EndX, EntranceStages.DigStartX + 2f, $"{Name(kind)}: 문 안 깊이 들어간 채 막혔다 — 문틀에서 막힌 게 아니다: {Describe(blocked)}");
            Assert.IsTrue(through.Reached, $"{Name(kind)}: 문 {wide:0.000}(2r+{ProbeMargin})에 못 들어갔다: {Describe(through)}");
            Assert.AreEqual(0, through.BlockedFrames, $"{Name(kind)}: 임계보다 넓은 문을 지나며 막힘 플래그가 섰다 (문틀에 끼었다)");
            Assert.Less(wide, e, $"{Name(kind)}: 통과한 문 폭이 E 보다 넓다 — 이 시험이 'E 는 보수적 기준' 을 보이지 못한다");
        }

        [UnityTest]
        public IEnumerator 문_높이의_실제_통과_임계는_실제_트럭도_CC_높이다_0점05_낮으면_문틀에서_막히고_0점05_높으면_지난다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            // 문 폭은 3단계(3.0)로 넉넉히 — 막는 건 오직 높이다.
            float threshold = VehicleSpec.PassThroughHeight(kind), eh = VehicleSpec.EffectiveHeight(kind);
            float low = threshold - ProbeMargin, high = threshold + ProbeMargin;
            float wideDoor = EntranceStages.DoorWidth(EntranceStages.Last);

            yield return FreshDoor(wideDoor, low);
            var blocked = DriveIntoMine(kind);
            yield return FreshDoor(wideDoor, high);
            RemoveAllVehicles();
            var through = DriveIntoMine(kind);

            Debug.Log($"[검증] 문 높이 임계 — 실제 {Name(kind)} (CC 높이 {threshold:0.000}, 유효 높이 {eh:0.000}), 문 폭 {wideDoor:0.0}\n" +
                      $"        문 {low:0.000} (CC-{ProbeMargin}): {Describe(blocked)}\n" +
                      $"        문 {high:0.000} (CC+{ProbeMargin}, 유효 높이보다 {eh - high:0.000} 낮다): {Describe(through)}");
            Assert.IsFalse(blocked.Reached, $"{Name(kind)}: 문 높이 {low:0.000}(CC-{ProbeMargin})에 들어갔다: {Describe(blocked)}");
            Assert.IsTrue(blocked.Blocked, $"{Name(kind)}: 막혔는데 스톨 가드(막힘 플래그)가 안 섰다");
            Assert.GreaterOrEqual(blocked.EndX, 13f, $"{Name(kind)}: 문틀이 아니라 트렌치 어디선가 막혔다: {Describe(blocked)}");
            Assert.Less(blocked.EndX, EntranceStages.DigStartX + 2f, $"{Name(kind)}: 문 안 깊이 들어간 채 막혔다 — 문틀에서 막힌 게 아니다: {Describe(blocked)}");
            Assert.IsTrue(through.Reached, $"{Name(kind)}: 문 높이 {high:0.000}(CC+{ProbeMargin})에 못 들어갔다: {Describe(through)}");
            Assert.AreEqual(0, through.BlockedFrames, $"{Name(kind)}: 임계보다 높은 문을 지나며 막힘 플래그가 섰다 (문틀에 끼었다)");
            Assert.Less(high, eh, $"{Name(kind)}: 통과한 문 높이가 유효 높이보다 높다 — 이 시험이 'EffectiveHeight 는 보수적 기준' 을 보이지 못한다");
        }


        // ═══ 설치물은 장애물 (진짜 MachineYard) ═══

        static List<Vector3Int> WallCells(int x, int z0, int z1, int y = FloorY)
        {
            var cells = new List<Vector3Int>();
            for (int z = z0; z <= z1; z++) cells.Add(new Vector3Int(x, y, z));
            return cells;
        }

        /// <summary>
        /// 차량 발자국 원(반지름 r+skin)이 이 칸들의 (x,z) 사각형 안으로 얼마나 파고들었나 (m) — 모터의 밀어내기와 같은 판정(원 vs 칸 AABB)이고 차량 y 구간이 칸 y 와 겹칠 때만 센다.
        /// 세로 겹침은 프로덕션 함수(Vehicle.CellYRange)를 빌리지 않고 몸의 실제 y 구간 [발, 발 + 유효 높이] 와 칸 [y, y+1) 로 독립하게 센다 (변이 C2 가 그렇게 통과했다). 0 이하면 닿지도 않은 것이다.
        /// </summary>
        static float Penetration(Vehicle v, IEnumerable<Vector3Int> cells)
        {
            Vector3 f = v.Foot;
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
            public float MaxPenetration, MaxSpeed, EndX, EndSpeed, MaxY;
            public bool Blocked;
        }

        /// <summary>
        /// 방 서쪽에서 x = wallX - 16 에 차량을 놓고 시선 +x 로 W 를 유지해 5초(300프레임) 돌진한다. 달려드는 거리 16m 면 대형 트럭(가속 3 m/s²)도 닿기 전에 최고 속도 7 m/s 에 이른다(8.2m).
        /// 프레임마다 벽 칸에 대한 침투를 잰다.
        /// </summary>
        Charge ChargeInto(VehicleKind kind, List<Vector3Int> wall, int frames = 300)
        {
            int wallX = wall[0].x;
            var v = Place(kind, FloorPoint(wallX - 16f, LaneZ));
            v.Input = Forward();
            var c = new Charge { MaxPenetration = float.NegativeInfinity, MaxY = float.NegativeInfinity };
            for (int f = 0; f < frames; f++)
            {
                Garage.Step(Dt);
                c.MaxPenetration = Mathf.Max(c.MaxPenetration, Penetration(v, wall));
                c.MaxSpeed = Mathf.Max(c.MaxSpeed, Mathf.Abs(v.Speed));
                c.MaxY = Mathf.Max(c.MaxY, v.Foot.y);
            }
            c.EndX = v.Foot.x;
            c.EndSpeed = v.Speed;
            c.Blocked = v.Blocked;
            return c;
        }

        /// <summary>돌진 결과를 단언하고 [검증] 한 줄을 남긴다: 전속이었다 · 침투 ≤ 5mm · 벽 앞에서 멈췄다 · 막힘 플래그 · 설치물 불변.</summary>
        void AssertWallHeld(VehicleKind kind, string label, List<Vector3Int> wall, Charge c, string before)
        {
            var v = Garage.Get(kind);
            float gap = wall[0].x - (c.EndX + v.Footprint);   // 벽 면과 발자국 원 사이의 틈
            string after = InstallState(wall);
            Debug.Log($"[검증] 설치물 장애물 — {Name(kind)} x {label}: 최고 속도 {c.MaxSpeed:0.0} m/s, 전 프레임 최대 침투 {c.MaxPenetration * 1000f:0.0}mm, 멈춘 자리 x={c.EndX:0.000} (벽 면과의 틈 {gap * 1000f:0.0}mm), " +
                      $"속도 {c.EndSpeed:0.00}, 막힘 플래그 {c.Blocked}, 설치물 {(before == after ? "불변" : "바뀜")}");
            Assert.Greater(c.MaxSpeed, VehicleSpec.MaxSpeed(kind) - 0.5f, $"{Name(kind)} x {label}: 전속으로 박지 않았다 — 무대 문제");
            Assert.LessOrEqual(c.MaxPenetration, 0.005f, $"{Name(kind)} x {label}: 설치물을 뚫었다 (침투 {c.MaxPenetration * 1000f:0.0}mm)");
            Assert.GreaterOrEqual(gap, -0.005f, $"{Name(kind)} x {label}: 벽 안으로 들어갔다");
            Assert.Less(gap, 0.05f, $"{Name(kind)} x {label}: 벽에 닿기 전에 멈췄다 (틈 {gap:0.000}m) — 막는 게 설치물이 아닌 다른 것이다");
            Assert.AreEqual(0f, c.EndSpeed, 0.1f, $"{Name(kind)} x {label}: 벽에 박고도 속도가 남았다");
            Assert.IsTrue(c.Blocked, $"{Name(kind)} x {label}: 못 가는데 막힘 플래그(스톨 가드)가 안 섰다");
            foreach (var cell in wall) Assert.IsTrue(Yard.HasObstacleAt(cell), $"{Name(kind)} x {label}: {cell} 가 장애물이 아니다");
            Assert.AreEqual(before, after, $"{Name(kind)} x {label}: 돌진이 설치물을 바꿨다 (밀거나 부쉈다)");
            Assert.Less(c.MaxY - (FloorY + VehicleSpec.SkinWidth(kind)), 0.1f, $"{Name(kind)} x {label}: 설치물을 타고 올라갔다");
        }

        [UnityTest]
        public IEnumerator 컨베이어_줄에_트럭이_전속_돌진하면_침투가_5mm_이내이고_컨베이어는_그대로다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            yield return BuildRoom();
            var wall = WallCells(40, 30, 32);   // 진행선(z 31.5)을 가로지르는 3줄
            foreach (var c in wall)
                Assert.GreaterOrEqual(Yard.Conveyors.Place(c, ConveyorKind.Straight, Facing.North, true), 0, $"무대: 컨베이어 {c}");
            yield return Settle();

            string before = InstallState(wall);
            var charge = ChargeInto(kind, wall);
            AssertWallHeld(kind, "컨베이어 줄", wall, charge, before);
            Assert.AreEqual(3, Yard.Conveyors.Count, "컨베이어가 부서졌다");
        }

        [UnityTest]
        public IEnumerator 상자_줄에_트럭이_전속_돌진하면_침투가_5mm_이내이고_상자는_제자리이며_내용물도_그대로다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            yield return BuildRoom();
            var wall = WallCells(40, 30, 32);
            Inv.Add(ItemType.StorageBox, 3);
            foreach (var c in wall) Assert.IsNotNull(Yard.InstallBox(c), $"무대: 상자 {c}");
            Yard.BoxAtCell(wall[1]).Inventory.Add(ItemType.CopperOre, 42);
            yield return Settle();

            string before = InstallState(wall);
            var charge = ChargeInto(kind, wall);
            AssertWallHeld(kind, "상자 줄", wall, charge, before);
            Assert.AreEqual(3, Yard.BoxCount);
            Assert.AreEqual(42, Yard.BoxAtCell(wall[1]).Inventory.TotalCount(ItemType.CopperOre), "상자 내용물이 바뀌었다");
        }

        [UnityTest]
        public IEnumerator 평_레일_줄에_트럭이_전속_돌진하면_0점08m_레일도_칸_전체_높이_벽이라_막힌다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            yield return BuildRoom();
            var wall = WallCells(40, 30, 32);
            foreach (var c in wall) Assert.IsTrue(Yard.Rails.Place(c, RailKind.Flat, Facing.North), $"무대: 평 레일 {c}");
            yield return Settle();

            string before = InstallState(wall);
            var charge = ChargeInto(kind, wall);
            AssertWallHeld(kind, "평 레일 줄", wall, charge, before);
            Assert.AreEqual(3, Yard.Rails.Count);
        }

        [UnityTest]
        public IEnumerator 경사_레일_줄에_트럭이_전속_돌진하면_침투가_5mm_이내이고_레일은_그대로다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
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
            var charge = ChargeInto(kind, wall);
            AssertWallHeld(kind, "경사 레일 줄", wall, charge, before);
            foreach (var c in wall) Assert.IsTrue(Yard.Rails.TryGet(c, out var piece) && piece.Kind == RailKind.Ramp && piece.Facing == Facing.East, $"{c} 경사 레일이 바뀌었다");
        }

        /// <summary>
        /// 공중에 뜬 상자 줄을 만든다: 받침 기둥(x, z 30~32 · 높이 layer 칸)을 세우고 그 위 칸(y = FloorY + layer)에 상자를 놓은 뒤 기둥을 치운다. 야드의 지지 소실 스윕은 꺼 둬서(Yard.enabled=false) 상자가 남는다.
        /// 받침이 있는 채로는 밑층도 막혀서 윗층만 따로 시험할 수 없다 — 설치 규칙(바닥 필요)을 지키며 윗층 칸에만 설치물을 두는 유일한 길이다.
        /// </summary>
        IEnumerator BuildFloatingBoxes(int x, int layer, List<Vector3Int> boxes)
        {
            Inv.Add(ItemType.StorageBox, 3);
            var pillar = new Vector3Int(x, FloorY, 30);
            CellStage.FillBox(World, pillar, new Vector3Int(1, layer, 3), BlockType.WeakStone);
            yield return Settle();
            for (int z = 30; z <= 32; z++)
            {
                var cell = new Vector3Int(x, FloorY + layer, z);
                Assert.IsNotNull(Yard.InstallBox(cell), $"무대: 받침 위 상자 {cell}");
                boxes.Add(cell);
            }
            CellStage.ClearBox(World, pillar, new Vector3Int(1, layer, 3));
            yield return Settle();
            foreach (var cell in boxes)
            {
                Assert.IsFalse(CellStage.IsSolid(World, cell + Vector3Int.down), $"무대: {cell} 아래 받침이 치워져야 한다");
                Assert.IsTrue(Yard.HasObstacleAt(cell), $"무대: {cell} 는 장애물이어야 한다");
            }
            Assert.IsFalse(Yard.HasObstacleAt(new Vector3Int(x, FloorY, 31)), "무대: 밑층 칸은 비어 있어야 한다");
        }

        [UnityTest]
        public IEnumerator 트럭_키_윗층_칸_발_위_2m의_설치물도_막고_ATV_는_그_밑을_지나간다()
        {
            // 트럭 유효 높이 2.65m → 발 위 0.25m 부터 칸 3층(FloorY, +1, +2)을 차지한다 (ATV 1.78m 는 2층). 윗층(+2, 발 위 2m)에만 설치물이 있어도 트럭은 막혀야 한다.
            yield return BuildRoom();
            var boxes = new List<Vector3Int>();
            yield return BuildFloatingBoxes(40, 2, boxes);

            string before = InstallState(boxes);
            foreach (var kind in new[] { VehicleKind.SmallTruck, VehicleKind.LargeTruck })
            {
                var charge = ChargeInto(kind, boxes);
                AssertWallHeld(kind, "윗층(발 위 2m) 상자 줄", boxes, charge, before);
                RemoveAllVehicles();
            }

            // 대조군: ATV(유효 높이 1.78 → 2층)는 같은 상자 밑을 막힘 없이 지난다 — 위 단언이 "아무거나 막아서" 통과한 게 아님을 보인다.
            var atv = Place(VehicleKind.Atv, FloorPoint(24f, LaneZ));
            atv.Input = Forward();
            bool blocked = false;
            for (int f = 0; f < 300 && atv.Foot.x < 46f; f++)   // 상자(x=40)를 지나 46 에 닿으면 멈춘다 — 방 동쪽 벽(x=55)에 박은 막힘이 섞이지 않게
            {
                Garage.Step(Dt);
                blocked |= atv.Blocked;
            }
            Debug.Log($"[검증] 윗층 상자 줄 대조군 — ATV: 끝 x={atv.Foot.x:0.00} (상자 x=40), 막힘 {blocked}, 설치물 {(before == InstallState(boxes) ? "불변" : "바뀜")}");
            Assert.Greater(atv.Foot.x, 42f, "ATV 가 윗층 상자 밑을 못 지났다 (ATV 는 그 높이에 안 닿는다)");
            Assert.IsFalse(blocked, "ATV 가 윗층 상자에 막혔다");
            Assert.AreEqual(before, InstallState(boxes));
        }

        [UnityTest]
        public IEnumerator 트럭_키_바로_위_칸_발_위_3m의_설치물은_안_막고_트럭은_그_밑을_지나간다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            // 경계의 반대쪽: 칸 +3(발 위 3m ~ 4m)은 트럭 몸(위 끝 2.7m)보다 위라 안 닿는다. 윗층 칸을 "너무 높게" 잡아 헛막는 일이 없어야 한다.
            yield return BuildRoom();
            var boxes = new List<Vector3Int>();
            yield return BuildFloatingBoxes(40, 3, boxes);

            string before = InstallState(boxes);
            var v = Place(kind, FloorPoint(24f, LaneZ));
            v.Input = Forward();
            bool blocked = false;
            for (int f = 0; f < 360 && v.Foot.x < 46f; f++)   // 상자(x=40)를 지나 46 에 닿으면 멈춘다 — 방 동쪽 벽(x=55)에 박은 막힘이 섞이지 않게
            {
                Garage.Step(Dt);
                blocked |= v.Blocked;
            }
            Debug.Log($"[검증] 발 위 3m 상자 줄 — {Name(kind)}: 끝 x={v.Foot.x:0.00} (상자 x=40), 막힘 {blocked}, 설치물 {(before == InstallState(boxes) ? "불변" : "바뀜")}");
            Assert.Greater(v.Foot.x, 42f, $"{Name(kind)} 가 몸 위(발 위 3m)의 상자에 막혔다");
            Assert.IsFalse(blocked);
            Assert.AreEqual(before, InstallState(boxes));
        }

        [UnityTest]
        public IEnumerator 입구_경사로_표면_레일은_트럭도_그대로_지나가고_착지의_보통_레일_앞에서는_막힌다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            // 입구 3단계 이전(1단계)이라도 트렌치(3.0)는 트럭이 지난다. 경사로에는 표면 추종 레일을 깔고 착지에는 보통 레일 한 칸을 둔다.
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

            var v = Place(kind, new Vector3(-22f, 0f, LaneZ));
            string before = InstallState(rampCells.Concat(new[] { landing }));
            v.Input = Forward();
            bool blockedOnRamp = false;
            float maxX = float.NegativeInfinity;
            float landingPenetration = float.NegativeInfinity;
            for (int f = 0; f < 900; f++)
            {
                Garage.Step(Dt);
                maxX = Mathf.Max(maxX, v.Foot.x);
                if (v.Foot.x < SurfaceWorld.TrenchEndX && v.Blocked) blockedOnRamp = true;
                landingPenetration = Mathf.Max(landingPenetration, Penetration(v, new[] { landing }));
            }
            float expectedStop = landing.x - v.Footprint;   // 착지 레일 면 앞
            Debug.Log($"[검증] 입구 경사로(표면 추종 레일 {rampCells.Count}개) 주행 — {Name(kind)}: 끝 x={v.Foot.x:0.000} y={v.Foot.y:0.00} (착지 레일 {landing} 앞 기대 {expectedStop:0.000}), 경사로 위 막힘 {blockedOnRamp}, 착지 레일 침투 {landingPenetration * 1000f:0.0}mm");
            Assert.IsFalse(blockedOnRamp, "경사로 표면 레일에 막혔다 (장애물로 센다)");
            Assert.Greater(maxX, SurfaceWorld.TrenchEndX + 0.2f, "경사로 끝까지 못 내려갔다");
            Assert.AreEqual(-SurfaceWorld.TrenchDepth, v.Foot.y, 0.25f, "착지면(y=-5)에 서지 못했다");
            Assert.AreEqual(expectedStop, v.Foot.x, 0.05f, "착지의 보통 레일 앞에서 멈추지 않았다");
            Assert.LessOrEqual(landingPenetration, 0.005f, "착지 레일을 뚫었다");
            Assert.AreEqual(before, InstallState(rampCells.Concat(new[] { landing })), "주행이 설치물을 바꿨다");
        }

        // ═══ 차량이 선 칸 · 설치물이 있는 칸 (트럭 크기 — 발자국 반지름 1.275, 몸 3층) ═══
        //
        // ATV 시험(VehicleIntegrationTests)은 차를 .5 칸 중심에 세워서 발자국 0.85 와 1.275 가 같은 3x3 열을 잡는다 — 반지름이 틀려도 안 드러난다. 트럭은 **칸 경계(정수 x, z) 중심**에 세워야
        // 반지름이 갈린다: 중심에서 칸 가장자리까지 1.0 인 열은 1.275 면 걸치고 0.85 면 안 걸친다. 층 수도 ATV 2층 / 트럭 3층이라 윗층(발 위 2m) 칸은 트럭에서만 의미가 있다.

        [UnityTest]
        public IEnumerator 트럭이_선_칸은_정수_중심에서_발자국_반지름_1점275의_12열_x_3층이고_그_칸에는_상자_컨베이어_레일을_못_놓는다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            yield return BuildRoom();
            Inv.Add(ItemType.StorageBox, 60);
            var v = Place(kind, FloorPoint(30f, 31f));
            Assert.AreEqual(30f, v.Foot.x, 0.01f, "무대: 중심 x 가 정수");
            Assert.AreEqual(31f, v.Foot.z, 0.01f, "무대: 중심 z 가 정수");
            Assert.AreEqual(FloorY + VehicleSpec.SkinWidth(kind), v.Foot.y, 0.06f, "무대: 방 바닥에 앉았다");

            // 기대 칸 — 프로덕션 함수를 빌리지 않고 손으로 센다. 중심 (30, 31), 반지름 1.275: x 칸 28~31, z 칸 29~32 의 4x4 열 중 모서리 4칸(중심까지 √2=1.41 > 1.275)만 빠진다 → 12열.
            // 층: 발 y = FloorY + 0.05, 몸 위 끝 = FloorY + 2.7 → 칸 FloorY, FloorY+1, FloorY+2 (3층). 발 위 0.25m 아래로 내려간 바닥 칸(FloorY-1)과 몸 위(FloorY+3)는 아니다.
            var expected = new HashSet<Vector3Int>();
            for (int cx = 28; cx <= 31; cx++)
            for (int cz = 29; cz <= 32; cz++)
            {
                bool corner = (cx == 28 || cx == 31) && (cz == 29 || cz == 32);
                if (corner) continue;
                for (int cy = FloorY; cy <= FloorY + 2; cy++) expected.Add(new Vector3Int(cx, cy, cz));
            }
            Assert.AreEqual(36, expected.Count);

            var cells = new List<Vector3Int>();
            Vehicle.OccupiedCells(v.Foot, kind, cells);
            Assert.AreEqual(36, cells.Count, $"{Name(kind)} 가 차지하는 칸 수 (12열 x 3층)");
            Assert.IsTrue(expected.SetEquals(cells), $"{Name(kind)} 가 차지하는 칸이 기대와 다르다: 기대에 없는 칸 [{string.Join(", ", cells.Where(c => !expected.Contains(c)))}] / 빠진 칸 [{string.Join(", ", expected.Where(c => !cells.Contains(c)))}]");

            string expectedReason = Name(kind) + "이 있는 칸이다";
            int wrong = 0;
            for (int cx = 26; cx <= 33; cx++)
            for (int cz = 27; cz <= 34; cz++)
            for (int cy = FloorY - 1; cy <= FloorY + 4; cy++)
            {
                var c = new Vector3Int(cx, cy, cz);
                bool shouldBe = expected.Contains(c);
                if (v.Occupies(c) != shouldBe || (Garage.ExtraOccupantName(c) == Name(kind)) != shouldBe || (Yard.OccupantOf(c) == Name(kind)) != shouldBe) wrong++;
            }
            Assert.AreEqual(0, wrong, "Occupies / ExtraOccupantName / OccupantOf 가 기대 칸과 다르다");

            // 아래층(바닥 위) 12열: 상자 · 컨베이어 · 레일 설치가 "트럭이 있는 칸이다" 로 거부되고 아이템을 안 뺀다.
            int boxesBefore = Inv.TotalCount(ItemType.StorageBox);
            var under = expected.Where(c => c.y == FloorY).ToList();
            Assert.AreEqual(12, under.Count);
            foreach (var c in under)
            {
                Assert.IsFalse(Yard.CanInstallBox(c, out string boxWhy), $"{c}: 상자가 트럭 칸에 놓인다");
                Assert.AreEqual(expectedReason, boxWhy, $"{c}: 상자 사유");
                Assert.IsFalse(Yard.Conveyors.CanPlace(c, out string beltWhy), $"{c}: 컨베이어가 트럭 칸에 놓인다");
                Assert.AreEqual(expectedReason, beltWhy, $"{c}: 컨베이어 사유");
                Assert.IsFalse(Yard.Rails.CanPlace(c, RailKind.Flat, Facing.East, out string railWhy), $"{c}: 레일이 트럭 칸에 놓인다");
                Assert.AreEqual(expectedReason, railWhy, $"{c}: 레일 사유");
                Assert.IsNull(Yard.InstallBox(c), $"{c}: 실제 상자 설치");
                Assert.AreEqual(-1, Yard.Conveyors.Place(c, ConveyorKind.Straight, Facing.East, true), $"{c}: 실제 컨베이어 설치");
                Assert.IsFalse(Yard.Rails.Place(c, RailKind.Flat, Facing.East), $"{c}: 실제 레일 설치");
            }
            Assert.AreEqual(boxesBefore, Inv.TotalCount(ItemType.StorageBox), "거부된 설치가 상자 아이템을 뺐다");
            Assert.IsFalse(Yard.HasAnyInstall, "거부된 설치가 뭔가를 남겼다");

            // 트럭 밖 칸은 놓인다: 모서리 4칸 · 한 열 더 바깥(x 27) — 발자국 원이 안 닿는다.
            foreach (var free in new[] { new Vector3Int(28, FloorY, 29), new Vector3Int(31, FloorY, 32), new Vector3Int(27, FloorY, 31), new Vector3Int(30, FloorY, 33) })
            {
                Assert.IsTrue(Yard.CanInstallBox(free, out string freeWhy), $"{free}: 트럭 밖인데 거부 — {freeWhy}");
                Assert.IsNull(Garage.ExtraOccupantName(free), $"{free}: 트럭 밖인데 트럭 칸이다");
            }
            Debug.Log($"[검증] 트럭이 선 칸 — {Name(kind)} @ ({v.Foot.x:0.00}, {v.Foot.z:0.00}) 정수 중심: 발자국 {v.Footprint:0.000} → {cells.Count}칸 (12열 x 3층), 아래층 12열에서 상자·컨베이어·레일 설치 전부 \"{expectedReason}\" 로 거부, 모서리·바깥 열은 놓임");
        }

        /// <summary>설치물이 있는 칸 때문에 트럭은 거부되고(사유 "…있는 칸이다", 아이템·상태 불변) 같은 자리에 ATV 는 놓이는지 본다 — ATV 발자국(0.85)·키(2층)였다면 그 칸에 안 닿기 때문이다.</summary>
        void AssertTruckRefusedAtvAllowed(VehicleKind kind, Vector3 point, string label)
        {
            var item = ItemDatabase.ItemOf(kind);
            int itemsBefore = Inv.TotalCount(item);
            Assert.IsFalse(Garage.CanInstall(kind, point, 90f, out string why), $"{label}: {Name(kind)} 가 설치물 칸에 놓인다");
            StringAssert.EndsWith("있는 칸이다", why, $"{label}: 거부 사유가 설치물 칸이 아니다 ({why})");
            Assert.IsFalse(Garage.Install(kind, point, 90f), $"{label}: 실제 설치가 통과했다");
            Assert.IsFalse(Garage.IsPlaced(kind), $"{label}: 거부됐는데 트럭이 켜졌다");
            Assert.AreEqual(itemsBefore, Inv.TotalCount(item), $"{label}: 거부된 설치가 트럭 아이템을 뺐다");
            Assert.IsTrue(Garage.CanInstall(VehicleKind.Atv, point, 90f, out string atvWhy), $"{label}: 같은 자리에 ATV 는 놓여야 한다 (대조 — 발자국 0.85 · 키 2층이면 그 칸에 안 닿는다) — {atvWhy}");
        }

        [UnityTest]
        public IEnumerator 설치물이_있는_칸에는_트럭을_못_놓는다_옆_열_1점0m와_윗층_발_위_2m_칸까지_그리고_ATV_는_같은_자리에_놓인다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            yield return BuildRoom();
            Inv.Add(ItemType.StorageBox, 20);
            GiveItem(kind);
            var truckItem = ItemDatabase.ItemOf(kind);
            Assert.AreEqual(1, Inv.TotalCount(truckItem), "무대: 트럭 아이템");

            // (a) 상자 — 트럭 중심 (30, 31) 에서 칸 가장자리까지 정확히 1.0 인 옆 열 (28, FloorY, 31). 발자국 1.275 는 닿고 ATV 0.85 는 안 닿는다 (설치 판정 ④ 가 반지름을 틀리면 놓인다).
            Assert.IsNotNull(Yard.InstallBox(new Vector3Int(28, FloorY, 31)), "무대: 상자");
            AssertTruckRefusedAtvAllowed(kind, FloorPoint(30.1f, 31f), "상자 옆 열(1.1m)");

            // (b) 컨베이어 — 같은 식으로 중심 (40, 31) 의 왼쪽 열 (38, FloorY, 31).
            Assert.GreaterOrEqual(Yard.Conveyors.Place(new Vector3Int(38, FloorY, 31), ConveyorKind.Straight, Facing.North, true), 0, "무대: 컨베이어");
            AssertTruckRefusedAtvAllowed(kind, FloorPoint(40.1f, 31f), "컨베이어 옆 열(1.1m)");

            // (c) 평 레일 — 0.08m 높이라도 칸 전체 높이 벽이다. 중심 (46, 31) 의 왼쪽 열 (44, FloorY, 31).
            Assert.IsTrue(Yard.Rails.Place(new Vector3Int(44, FloorY, 31), RailKind.Flat, Facing.East), "무대: 평 레일");
            AssertTruckRefusedAtvAllowed(kind, FloorPoint(46.1f, 31f), "평 레일 옆 열(1.1m)");

            // (d) 윗층 — 발 위 2m 칸(FloorY+2, 트럭 몸 3층째)에만 설치물(공중에 뜬 상자 줄)이 있어도 거부된다. ATV 는 2층이라 그 칸에 안 닿는다.
            var floating2 = new List<Vector3Int>();
            yield return BuildFloatingBoxes(50, 2, floating2);
            AssertTruckRefusedAtvAllowed(kind, FloorPoint(50.5f, 31.5f), "윗층(발 위 2m) 상자");

            // (e) 몸 위 — 칸 FloorY+3(발 위 3m)은 트럭 몸(위 끝 2.7m)에 안 닿는다: 헛막지 않는다.
            var floating3 = new List<Vector3Int>();
            yield return BuildFloatingBoxes(53, 3, floating3);
            Assert.IsTrue(Garage.CanInstall(kind, FloorPoint(53.5f, 31.5f), 90f, out string overWhy), $"몸 위(발 위 3m) 상자 때문에 트럭이 거부됐다 — {overWhy}");

            // 설치물이 없는 자리(위 상자들에서 떨어진 (34, 38))에는 같은 트럭이 놓인다 — 위 거부가 "트럭이 방에 안 들어가서" 가 아니라 설치물 칸 때문이라는 대조.
            Assert.IsTrue(Garage.CanInstall(kind, FloorPoint(34f, 38f), 90f, out string clearWhy), $"설치물이 없는 자리에 트럭이 거부됐다 — {clearWhy}");
            Assert.IsTrue(Garage.Install(kind, FloorPoint(34f, 38f), 90f), "설치물이 없는 자리에 트럭 설치");
            Debug.Log($"[검증] 설치물 칸 위에 {Name(kind)} — 상자·컨베이어·평 레일(옆 열 1.0m)·윗층 상자(발 위 2m) 때문에 거부, 같은 자리 ATV 는 허용, 몸 위(발 위 3m) 상자는 무시, 빈 자리는 설치");
        }

        [UnityTest]
        public IEnumerator 몸통_색은_명세_색이고_게임이_실제_Body_렌더러_재질에_그_색을_입힌다_종류마다()
        {
            // 명세 값을 문자 그대로 못 박는다: ATV 초록 / 소형 트럭 주황 / 대형 트럭 짙은 빨강. 서로 다르기만 하면 어떤 색이든 통과하던 EditMode 시험(Distinct)을 보강한다.
            var literal = new Dictionary<VehicleKind, Color>
            {
                { VehicleKind.Atv, new Color(0.28f, 0.58f, 0.26f) },
                { VehicleKind.SmallTruck, new Color(0.92f, 0.55f, 0.14f) },
                { VehicleKind.LargeTruck, new Color(0.55f, 0.10f, 0.09f) },
            };
            foreach (var kind in AllKinds)
            {
                var body = Garage.Get(kind).transform.Find("Body");
                Assert.IsNotNull(body, $"{Name(kind)}: Body 상자가 없다");
                var renderer = body.GetComponent<Renderer>();
                Assert.IsNotNull(renderer, $"{Name(kind)}: Body 렌더러가 없다");
                var material = renderer.sharedMaterial;
                Assert.IsNotNull(material, $"{Name(kind)}: Body 재질이 없다 (색이 안 입혀졌다)");
                Color applied = material.HasProperty("_BaseColor") ? material.GetColor("_BaseColor") : material.GetColor("_Color");
                Color spec = VehicleSpec.BodyColor(kind);
                Debug.Log($"[검증] 몸통 색 — {Name(kind)}: 명세 ({spec.r:0.00}, {spec.g:0.00}, {spec.b:0.00}) / 재질 ({applied.r:0.00}, {applied.g:0.00}, {applied.b:0.00}) / 문자 그대로 기대 ({literal[kind].r:0.00}, {literal[kind].g:0.00}, {literal[kind].b:0.00})");
                foreach (var (label, c) in new[] { ("명세", spec), ("재질", applied) })
                {
                    Assert.AreEqual(literal[kind].r, c.r, 1e-3f, $"{Name(kind)} {label} 색 R");
                    Assert.AreEqual(literal[kind].g, c.g, 1e-3f, $"{Name(kind)} {label} 색 G");
                    Assert.AreEqual(literal[kind].b, c.b, 1e-3f, $"{Name(kind)} {label} 색 B");
                }
            }
            // 사용자 명세 말: 소형 주황(빨강 높고 녹색 중간, 파랑 낮음) / 대형 어두운 빨강(전부 어둡고 빨강이 지배)
            Color orange = VehicleSpec.BodyColor(VehicleKind.SmallTruck), darkRed = VehicleSpec.BodyColor(VehicleKind.LargeTruck);
            Assert.Greater(orange.r, 0.8f); Assert.That(orange.g, Is.InRange(0.4f, 0.7f)); Assert.Less(orange.b, 0.3f);
            Assert.Less(darkRed.r, 0.7f); Assert.Greater(darkRed.r, 3f * Mathf.Max(darkRed.g, darkRed.b));
            yield return null;
        }

        // ═══ 차량끼리 (세 종류 모든 쌍, 정면·옆) ═══

        struct Clash
        {
            public float MinGap, MaxRise, ParkedMoved, EndX, EndZ;
            public bool Blocked;
        }

        /// <summary>
        /// 방 서쪽(x=24)에서 mover 가 시선 +x 로 W 를 유지해 x=40 에 선 parked 를 향해 5초 돌진한다. zOffset 은 parked 의 z 를 중심선(31.5)에서 옮긴 값 — 0 이면 정면, 아니면 옆으로 비껴 박는다.
        /// 프레임마다 두 발자국 원 사이의 틈(중심 거리 − 두 반지름 합)과 mover 의 상승(올라타기)을 잰다.
        /// </summary>
        Clash CollideInto(VehicleKind mover, VehicleKind parked, float zOffset)
        {
            RemoveAllVehicles();
            var p = Place(parked, FloorPoint(40f, LaneZ + zOffset));
            var m = Place(mover, FloorPoint(24f, LaneZ));
            // 세 번째 종류도 방 한쪽 구석에 세워 둔다 — 실제 게임처럼 세 대가 동시에 놓인 상태에서 모터의 Others 배열(세 모터)로 막는다.
            var third = AllKinds.First(k => k != mover && k != parked);
            var t = Place(third, FloorPoint(52f, 39f));
            Assert.AreEqual(3, Garage.PlacedCount, "무대: 세 대 동시");
            Vector3 thirdStart = t.Foot;
            Vector3 parkedStart = p.Foot;
            float floor = FloorY + VehicleSpec.SkinWidth(mover);
            var c = new Clash { MinGap = float.MaxValue };
            m.Input = Forward();
            for (int f = 0; f < 300; f++)
            {
                Garage.Step(Dt);
                float dx = m.Foot.x - p.Foot.x, dz = m.Foot.z - p.Foot.z;
                c.MinGap = Mathf.Min(c.MinGap, Mathf.Sqrt(dx * dx + dz * dz) - (m.Footprint + p.Footprint));
                c.MaxRise = Mathf.Max(c.MaxRise, m.Foot.y - floor);
            }
            c.ParkedMoved = Mathf.Max((p.Foot - parkedStart).magnitude, (t.Foot - thirdStart).magnitude);   // 선 두 대 모두 안 밀려야 한다
            c.EndX = m.Foot.x;
            c.EndZ = m.Foot.z;
            c.Blocked = m.Blocked;
            return c;
        }

        [UnityTest]
        public IEnumerator 차량끼리_정면_충돌은_세_종류_모든_쌍에서_서로_막고_올라타거나_밀지_않는다()
        {
            yield return BuildRoom();
            var failures = new List<string>();
            var sb = new StringBuilder("[검증] 차량끼리 정면 충돌 (진짜 Vehicle + VehicleYard.Step, 방 x=24 → 40, 5초)\n");
            foreach (var mover in AllKinds)
            foreach (var parked in AllKinds)
            {
                if (mover == parked) continue;   // 종류당 한 대뿐이라 같은 종류 쌍은 없다
                var c = CollideInto(mover, parked, 0f);
                string label = $"{Name(mover)} → {Name(parked)}";
                sb.AppendLine($"        {label}: 최소 틈 {c.MinGap * 1000f:0.0}mm, 멈춘 x={c.EndX:0.000}, 최고 상승 {c.MaxRise * 1000f:0}mm, 선 차 움직임 {c.ParkedMoved * 1000f:0.0}mm, 막힘 플래그 {c.Blocked}");
                if (c.MinGap < -0.005f) failures.Add($"{label}: 서로 겹쳤다 ({c.MinGap * 1000f:0.0}mm)");
                if (c.MinGap > 0.05f) failures.Add($"{label}: 맞닿지 않고 멈췄다 ({c.MinGap * 1000f:0.0}mm)");
                if (c.MaxRise > 0.1f) failures.Add($"{label}: 올라탔다 (상승 {c.MaxRise * 1000f:0}mm)");
                if (c.ParkedMoved > 0.01f) failures.Add($"{label}: 서 있는 차를 밀었다 ({c.ParkedMoved * 1000f:0.0}mm)");
                if (!c.Blocked) failures.Add($"{label}: 못 가는데 막힘 플래그가 안 섰다");
            }
            Debug.Log(sb.ToString());
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        [UnityTest]
        public IEnumerator 차량끼리_옆으로_비껴_박아도_서로_파고들거나_올라타지_않고_선_차는_안_밀린다()
        {
            yield return BuildRoom();
            var failures = new List<string>();
            var sb = new StringBuilder("[검증] 차량끼리 옆 충돌 (선 차를 중심선에서 z 로 비켜 놓고 5초 돌진)\n");
            foreach (var mover in AllKinds)
            foreach (var parked in AllKinds)
            {
                if (mover == parked) continue;
                // 두 반지름 합보다 안쪽으로 비껴 부분만 겹치게: 합의 절반 정도.
                float sum = VehicleSpec.EffectiveWidth(mover) * 0.5f + VehicleSpec.EffectiveWidth(parked) * 0.5f;
                foreach (float offset in new[] { sum * 0.5f, -sum * 0.5f })
                {
                    var c = CollideInto(mover, parked, offset);
                    string label = $"{Name(mover)} → {Name(parked)}(z {offset:+0.00;-0.00})";
                    sb.AppendLine($"        {label}: 최소 틈 {c.MinGap * 1000f:0.0}mm, 끝 ({c.EndX:0.00}, z {c.EndZ:0.00}), 최고 상승 {c.MaxRise * 1000f:0}mm, 선 차 움직임 {c.ParkedMoved * 1000f:0.0}mm, 막힘 {c.Blocked}");
                    if (c.MinGap < -0.005f) failures.Add($"{label}: 서로 겹쳤다 ({c.MinGap * 1000f:0.0}mm)");
                    if (c.MaxRise > 0.1f) failures.Add($"{label}: 올라탔다 (상승 {c.MaxRise * 1000f:0}mm)");
                    if (c.ParkedMoved > 0.01f) failures.Add($"{label}: 서 있는 차를 밀었다 ({c.ParkedMoved * 1000f:0.0}mm)");
                }
            }
            Debug.Log(sb.ToString());
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        [UnityTest]
        public IEnumerator 세_대가_동시에_서_있으면_나란히_선_두_대_사이의_넓은_틈은_지나고_틈이_좁으면_막힌다()
        {
            yield return BuildRoom();
            // 대형 트럭(z 28)과 소형 트럭(z 35)이 x=44 에 나란히 서 있다. 두 발자국 원 사이의 틈은 (35−28) − 2.55 = 4.45m.
            var large = Place(VehicleKind.LargeTruck, FloorPoint(44f, 28f));
            var small = Place(VehicleKind.SmallTruck, FloorPoint(44f, 35f));
            Vector3 largeStart = large.Foot, smallStart = small.Foot;
            float gap = (small.Foot.z - small.Footprint) - (large.Foot.z + large.Footprint);
            Assert.AreEqual(4.40f, gap, 0.02f, "무대: 두 트럭 사이 틈");

            // ATV 는 틈 한가운데(z 31.5)로 지나간다 (ATV 폭 1.7 < 4.45)
            var atv = Place(VehicleKind.Atv, FloorPoint(24f, 31.5f));
            Assert.AreEqual(3, Garage.PlacedCount, "무대: 세 대 동시");
            atv.Input = Forward();
            bool blocked = false;
            float minGapToTrucks = float.MaxValue;
            for (int f = 0; f < 360 && atv.Foot.x < 52f; f++)   // 두 트럭(x=44)을 지나 52 에 닿으면 멈춘다 — 방 동쪽 벽(x=55)에 박은 막힘이 섞이지 않게
            {
                Garage.Step(Dt);
                blocked |= atv.Blocked;
                foreach (var t in new[] { large, small })
                {
                    float dx = atv.Foot.x - t.Foot.x, dz = atv.Foot.z - t.Foot.z;
                    minGapToTrucks = Mathf.Min(minGapToTrucks, Mathf.Sqrt(dx * dx + dz * dz) - (atv.Footprint + t.Footprint));
                }
            }
            Debug.Log($"[검증] 세 대 동시 — ATV 가 두 트럭 사이(틈 {gap:0.00}m)를 달림: 끝 x={atv.Foot.x:0.00}, 막힘 {blocked}, 트럭과의 최소 틈 {minGapToTrucks * 1000f:0.0}mm, 트럭 움직임 {(large.Foot - largeStart).magnitude * 1000f:0.0}/{(small.Foot - smallStart).magnitude * 1000f:0.0}mm");
            Assert.Greater(atv.Foot.x, 48f, "넓은 틈을 ATV 가 못 지났다");
            Assert.IsFalse(blocked);
            Assert.GreaterOrEqual(minGapToTrucks, -0.005f, "ATV 가 서 있는 트럭을 파고들었다");
            Assert.Less((large.Foot - largeStart).magnitude, 0.01f);
            Assert.Less((small.Foot - smallStart).magnitude, 0.01f);

            // 트럭 둘 사이 틈을 줄이면(소형 트럭을 z 30.5 로 옮긴 틈 = 30.5−1.275 − (28+1.275) = −0.05 → 겹치므로 z 31.5 로: 틈 0.95) 대형 트럭(폭 2.55)은 못 지난다.
            RemoveAllVehicles();
            large = Place(VehicleKind.LargeTruck, FloorPoint(44f, 28f));
            small = Place(VehicleKind.SmallTruck, FloorPoint(44f, 31.5f));
            float narrowGap = (small.Foot.z - small.Footprint) - (large.Foot.z + large.Footprint);
            // 대형 트럭과 소형 트럭 사이에 ATV 를 끼운다 — ATV(1.7)는 0.95 틈에도 못 들어간다 (폭 모자람)
            var probe = Place(VehicleKind.Atv, FloorPoint(24f, 29.9f));
            probe.Input = Forward();
            for (int f = 0; f < 360; f++) Garage.Step(Dt);
            Debug.Log($"[검증] 세 대 동시 — ATV 가 좁은 틈({narrowGap:0.00}m < ATV 폭 {probe.Footprint * 2f:0.00})으로: 끝 x={probe.Foot.x:0.00}, 막힘 {probe.Blocked}");
            Assert.Less(probe.Foot.x, 44f - 1.0f, "좁은 틈을 ATV 가 지났다");
            Assert.IsTrue(probe.Blocked, "막혔는데 막힘 플래그가 안 섰다");
        }
    }
}
