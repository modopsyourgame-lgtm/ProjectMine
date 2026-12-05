using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Player;
using ProjectMine.Save;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ProjectMine.Tests
{
    /// <summary>
    /// **세이브 v17 — 설치된 차량 (SaveFile.vehicles) 과 입구 단계의 왕복**. 앞쪽 시험은 3단계에서 ATV 한 대로 만든 것이고, 파일 끝의 "4단계" 절이 **세 종류(ATV·소형·대형 트럭)가 동시에 놓인**
    /// 상태로 같은 일을 되풀이한다 — 인벤 칸 수가 종류마다 다르다(15 / 50 / 100). 진짜 <see cref="GameBootstrap"/> + 진짜 <see cref="SaveSystem"/> + 임시 파일.
    /// 관례대로 **저장 → 상태를 망침 → 불러오기 → 같은지**: 불러오기 전에 반드시 달라지게 만든다.
    ///  - 왕복: 차량 위치·yaw·인벤·입구 단계가 허용오차 0.01 안에서 돌아온다 (이동 · 철거해 인벤으로 간 상태 둘 다) / 달리던 중 저장해도 선 채 돌아온다
    ///  - 안 놓인 차량은 인벤 아이템(61)으로 실리고, 불러올 때 월드에 있던 차량은 파일에 없어도 먼저 전부 치워진다 (복제 없음: 불러온 뒤 ATV 는 정확히 한 대)
    ///  - 복원 실패(공중 · 설치물 칸 · 인벤 가득)는 차량 아이템 + 내용물을 인벤으로 환수한다 / 범위 밖·중복 종류는 그 항목만 건너뛰고 경고
    ///  - 벽에 바짝 붙여 세운 차도 복원된다 (설치물 칸 판정 허용치) / v15 파일은 거부하고 월드를 안 건드린다
    ///  - 탑승 중 저장은 하차 자리를 플레이어 위치로 적고, 불러오면 탑승이 풀린다 (RiderReleased)
    ///  - 복원 직후 스윕이 차량을 안 옮긴다
    ///  - (4단계) **공중에서 저장해도**(낙하·큰 점프 중 자동 저장) 마지막 접지 자리가 찍혀 가득 찬 세 대(1,500/5,000/10,000개)가 내용물 하나 안 잃고 복원된다 /
    ///    두 대가 함께 환수돼도 차량 아이템이 내용물보다 먼저 자리를 얻는다 / 트럭이 서야 할 칸(발자국 1.275 안쪽 열)에 설치물이 있으면 환수된다.
    ///    원래 자리가 막히면 근처 재배치, 환수, 상점 금고 순으로 차량 물품을 보존한다.
    /// </summary>
    public class VehicleSaveTests
    {
        const float Dt = 1f / 60f;
        const VehicleKind K = VehicleKind.Atv;

        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        string savePath;

        MachineYard Yard => bootstrap.Yard;
        VehicleYard Garage => bootstrap.Vehicles;
        Inventory Inv => bootstrap.Inventory;
        FirstPersonController Player => bootstrap.PlayerController;
        Vehicle Atv => Garage.Get(K);

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = Dt;
            savePath = Path.Combine(Path.GetTempPath(), $"projectmine-vehiclesave-{Random.Range(100000, 999999)}.json");

            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            bootstrap.PlayerController.enabled = false;
            bootstrap.Miner.enabled = false;
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
            bootstrap.Yard.enabled = false;        // 0.25초 지지 소실 스윕이 무대 사이에 끼지 않게
            bootstrap.Vehicles.enabled = false;    // Step 을 직접 부른다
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

        SaveReport SaveNow() =>
            SaveSystem.Save(bootstrap.World, Player.transform, Player, Inv, bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                            savePath, bootstrap.Cart, Yard, bootstrap.Hotbar, Garage);

        LoadReport LoadNow() =>
            SaveSystem.Load(bootstrap.World, Player.transform, Player, Inv, bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                            savePath, bootstrap.Cart, Yard, bootstrap.Hotbar, Garage);

        SaveFile CaptureNow() =>
            SaveSystem.Capture(bootstrap.World, Player.transform, Player, Inv, bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                               out _, bootstrap.Cart, Yard, bootstrap.Hotbar, Garage);

        void WriteFile(SaveFile file) => File.WriteAllText(savePath, JsonUtility.ToJson(file, prettyPrint: true));

        [Test]
        public void 카메라_거리는_차종별로_설치_여부와_무관하게_저장_복원한다()
        {
            PlaceAtv(new Vector3(-30f, 0f, 46f));
            Assert.IsFalse(Garage.IsPlaced(VehicleKind.SmallTruck));
            Assert.IsFalse(Garage.IsPlaced(VehicleKind.LargeTruck));
            Garage.SetCameraDistance(VehicleKind.Atv, 6f);
            Garage.SetCameraDistance(VehicleKind.SmallTruck, 3.5f);
            Garage.SetCameraDistance(VehicleKind.LargeTruck, 8.5f);
            Assert.IsTrue(SaveNow().Ok);
            Garage.RestoreCameraDistances(null);
            Assert.AreEqual(VehicleSpec.CameraDistances(VehicleKind.Atv).Default, Garage.CameraDistance(VehicleKind.Atv));
            Assert.IsTrue(LoadNow().Ok);
            CollectionAssert.AreEqual(new[] { 6f, 3.5f, 8.5f }, Garage.CaptureCameraDistances());
            Assert.IsTrue(Garage.IsPlaced(VehicleKind.Atv));
            Assert.IsFalse(Garage.IsPlaced(VehicleKind.SmallTruck));
            Assert.IsFalse(Garage.IsPlaced(VehicleKind.LargeTruck));
        }

        [Test]
        public void 운전석_시점은_차종별로_저장되고_v18_최소_거리는_삼인칭으로_열린다()
        {
            var min = VehicleSpec.CameraDistances(VehicleKind.SmallTruck).Min;
            Garage.SetCameraDistance(VehicleKind.SmallTruck, min, firstPerson: true);
            Assert.IsTrue(SaveNow().Ok);
            Garage.RestoreCameraDistances(null);
            Assert.IsTrue(LoadNow().Ok);
            Assert.AreEqual(min, Garage.CameraDistance(VehicleKind.SmallTruck));
            CollectionAssert.AreEqual(new[] { false, true, false }, Garage.CaptureCameraFirstPerson());

            var legacy = CaptureNow();
            legacy.version = SaveVersion.VehicleCameraDistance;
            string json = JsonUtility.ToJson(legacy, prettyPrint: true);
            int property = json.IndexOf(",\n    \"vehicleFirstPerson\"", System.StringComparison.Ordinal);
            Assert.GreaterOrEqual(property, 0);
            int endArray = json.IndexOf(']', property);
            File.WriteAllText(savePath, json.Remove(property, endArray - property + 1));
            Assert.IsTrue(LoadNow().Ok);
            Assert.AreEqual(min, Garage.CameraDistance(VehicleKind.SmallTruck));
            CollectionAssert.AreEqual(new[] { false, false, false }, Garage.CaptureCameraFirstPerson());
        }

        void Steps(int frames)
        {
            for (int i = 0; i < frames; i++) Garage.Step(Dt);
        }

        static VehicleInput Forward(float yaw = 90f) => new VehicleInput { Move = Vector2.up, RouteBearingDeg = yaw };

        /// <summary>지상 평지에 ATV 를 놓는다 (인벤에 아이템이 없으면 먼저 한 개 넣는다). 지면에 앉힌 뒤 돌려준다.</summary>
        Vehicle PlaceAtv(Vector3 point, float yaw = 90f)
        {
            if (Inv.TotalCount(ItemType.Atv) == 0) Inv.Add(ItemType.Atv, 1);
            Assert.IsTrue(Garage.CanInstall(K, point, yaw, out string why), $"무대: ATV 를 놓을 수 있어야 한다 — {why}");
            Assert.IsTrue(Garage.Install(K, point, yaw), "무대: ATV 설치");
            Steps(30);
            return Atv;
        }

        /// <summary>인벤 칸 내용을 한 줄로 (종류:개수, 빈 칸 포함) — 칸 순서까지 같은지 본다.</summary>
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

        static void AssertPose(Vector3 foot, float heading, Vehicle v, float tolerance, string label)
        {
            Assert.AreEqual(foot.x, v.Foot.x, tolerance, $"{label}: x");
            Assert.AreEqual(foot.y, v.Foot.y, tolerance, $"{label}: y");
            Assert.AreEqual(foot.z, v.Foot.z, tolerance, $"{label}: z");
            Assert.AreEqual(0f, Mathf.Abs(Mathf.DeltaAngle(heading, v.HeadingDeg)), tolerance, $"{label}: yaw {heading:0.00} → {v.HeadingDeg:0.00}");
        }

        // ═══ 왕복 ═══

        [UnityTest]
        public IEnumerator 저장_망침_불러오기로_차량_위치_yaw_인벤_입구_단계가_왕복한다()
        {
            var v = PlaceAtv(new Vector3(-40f, 0f, 40.5f), 135f);
            v.Inventory.Add(ItemType.CopperOre, 250);   // 3칸
            v.Inventory.Add(ItemType.GoldOre, 7);
            v.Inventory.Add(ItemType.IronOre, 100);

            Assert.IsTrue(bootstrap.Cheats.HandleKey(Key.F7), "F7 로 입구를 3단계까지 판다");
            Assert.AreEqual(3, bootstrap.World.EntranceStage, "무대: 입구 3단계");

            Vector3 foot = v.Foot;
            float heading = v.HeadingDeg;
            string vehicleSlots = Slots(v.Inventory);
            string playerSlots = Slots(Inv);
            Assert.AreEqual(135f, heading, 0.01f);
            // 예전 2m ATV가 선 위치와 화물을 당시 형식으로 기록한다. 차 크기는 저장 파일에 없다.
            var legacy = v.Motor.P;
            legacy.Radius = 1f;
            legacy.Height = 2f;
            v.Motor.Reconfigure(legacy);
            var legacySave = CaptureNow();
            legacySave.version = SaveVersion.VehicleCameraDistance;
            WriteFile(legacySave);

            // 망친다: 다른 곳·다른 방향으로 옮기고, 인벤을 비우고, 내 인벤도 바꾼다.
            v.Seat(new Vector3(-20f, 0.04f, 60f), 10f);
            Steps(5);
            v.Inventory.Clear();
            Inv.Add(ItemType.CopperOre, 3);
            Assert.Greater(Vector3.Distance(v.Foot, foot), 5f, "무대: 차가 옮겨졌어야 한다");

            var load = LoadNow();
            Assert.IsTrue(load.Ok, load.Message);
            Debug.Log($"[검증] 차량 왕복 — 저장 {foot:0.000} yaw {heading:0.00}° → 불러온 뒤 {v.Foot:0.000} yaw {v.HeadingDeg:0.00}°, " +
                      $"차량 {load.RestoredVehicles}대 복원 / {load.ReturnedVehicles}대 환수, 입구 {load.RestoredEntranceStage}단계, 차량 인벤 {v.Inventory.TotalCount()}개");

            Assert.AreEqual(1, load.RestoredVehicles);
            Assert.AreEqual(0, load.ReturnedVehicles);
            Assert.IsTrue(v.IsPlaced);
            Assert.AreEqual(VehicleSpec.ControllerRadius(K), v.Controller.radius, 0.001f);
            Assert.AreEqual(VehicleSpec.ControllerHeight(K), v.Controller.height, 0.001f);
            AssertPose(foot, heading, v, 0.01f, "불러온 직후");
            Assert.AreEqual(vehicleSlots, Slots(v.Inventory), "차량 인벤이 칸 단위로 안 같다");
            Assert.AreEqual(playerSlots, Slots(Inv), "플레이어 인벤이 안 돌아왔다");
            Assert.AreEqual(3, bootstrap.World.EntranceStage, "입구 단계가 안 돌아왔다");
            Assert.AreEqual(3, load.RestoredEntranceStage);
            Assert.IsFalse(v.IsRidden);
            Assert.AreEqual(0f, v.Speed, 1e-4f, "불러오면 선 채다");

            // 복원 직후 몇 프레임을 굴려도 제자리다 (재안착이 위치를 옮기지 않는다).
            Steps(90);
            AssertPose(foot, heading, v, 0.02f, "90프레임 뒤");
            Assert.AreEqual(vehicleSlots, Slots(v.Inventory));
            yield return null;
        }

        [UnityTest]
        public IEnumerator 철거해_인벤으로_간_차량도_불러오면_저장_시점_자리에_다시_서고_아이템은_한_대뿐이다()
        {
            var v = PlaceAtv(new Vector3(-36f, 0f, 44f), 200f);
            v.Inventory.Add(ItemType.GoldOre, 12);
            Vector3 foot = v.Foot;
            float heading = v.HeadingDeg;
            string vehicleSlots = Slots(v.Inventory);
            Assert.AreEqual(0, Inv.TotalCount(ItemType.Atv), "설치하면 인벤에서 아이템이 빠진다");
            Assert.IsTrue(SaveNow().Ok);

            // 망친다: 걷어서 (아이템 + 내용물이 인벤으로) 인벤에 둔다.
            Assert.IsTrue(Garage.Remove(K));
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Atv));
            Assert.IsFalse(v.IsPlaced);

            var load = LoadNow();
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(1, load.RestoredVehicles);
            Assert.IsTrue(v.IsPlaced, "저장 시점에 설치돼 있던 차가 안 돌아왔다");
            AssertPose(foot, heading, v, 0.01f, "불러온 직후");
            Assert.AreEqual(vehicleSlots, Slots(v.Inventory));
            Assert.AreEqual(0, Inv.TotalCount(ItemType.Atv), "ATV 가 두 대가 됐다 (인벤 1 + 설치 1) — 저장 시점 인벤으로 돌아와야 한다");
            Assert.AreEqual(0, Inv.TotalCount(ItemType.GoldOre), "걷으며 인벤에 온 내용물이 저장 시점대로 되돌려지지 않았다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 달리는_중에_저장해도_불러오면_선_채_그_자리에_돌아온다()
        {
            var v = PlaceAtv(new Vector3(-50f, 0f, 40.5f), 90f);
            v.Input = Forward();
            Steps(40);
            Assert.Greater(v.Speed, 3f, "무대: 달리는 중에 저장해야 한다");
            Assert.IsTrue(v.IsMoving);
            Vector3 foot = v.Foot;
            float heading = v.HeadingDeg;
            Assert.IsTrue(SaveNow().Ok);

            Steps(40);
            Assert.Greater(Vector3.Distance(v.Foot, foot), 2f, "무대: 저장 뒤에도 달렸다");

            var load = LoadNow();
            Assert.IsTrue(load.Ok, load.Message);
            AssertPose(foot, heading, v, 0.01f, "달리던 자리");
            Assert.AreEqual(0f, v.Speed, 1e-4f, "속도는 저장하지 않는다 — 서 있어야 한다");
            Assert.IsFalse(v.IsMoving);
            Assert.IsFalse(v.Blocked, "막힘 상태도 비워진다");
            Assert.AreEqual(Vector2.zero, v.Input.Move, "입력도 비워진다");
            Steps(60);
            AssertPose(foot, heading, v, 0.02f, "60프레임 뒤");
            yield return null;
        }

        // ═══ 안 놓인 차량 · 치우기 ═══

        [UnityTest]
        public IEnumerator 안_놓인_차량은_인벤_아이템으로_실리고_파일에_차량_항목이_없다()
        {
            Inv.Add(ItemType.Atv, 1);
            Assert.IsTrue(SaveNow().Ok);

            var report = SaveSystem.Read(out var file, savePath);
            Assert.IsTrue(report.Ok, report.Message);
            Assert.AreEqual(0, file.vehicles.Length, "인벤에 든 차량은 vehicles[] 에 없다");
            Assert.AreEqual(1, file.inventory.slotTypes.Count(t => t == (int)ItemType.Atv), "인벤 배열에 ATV(61) 한 칸");

            Inv.Remove(ItemType.Atv, 1);
            Assert.AreEqual(0, Inv.TotalCount(ItemType.Atv));

            var load = LoadNow();
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Atv), "인벤의 ATV 가 안 돌아왔다");
            Assert.IsFalse(Garage.IsPlaced(K));
            Assert.AreEqual(0, load.RestoredVehicles);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 불러올_때_월드에_있던_차량은_파일에_차량이_없어도_먼저_전부_치워지고_ATV_는_한_대뿐이다()
        {
            // 저장 시점: ATV 는 인벤에 있고 땅에는 없다.
            Inv.Add(ItemType.Atv, 1);
            Assert.IsTrue(SaveNow().Ok);

            // 저장 뒤: 꺼내서 놓고 내용물을 채운다.
            var v = PlaceAtv(new Vector3(-40f, 0f, 40.5f), 45f);
            v.Inventory.Add(ItemType.CopperOre, 500);
            Assert.IsTrue(Garage.IsPlaced(K));
            Assert.AreEqual(0, Inv.TotalCount(ItemType.Atv));

            var load = LoadNow();
            Assert.IsTrue(load.Ok, load.Message);
            Debug.Log($"[검증] 저장 후 꺼낸 차량 — 불러온 뒤 설치 {Garage.PlacedCount}대, 차량 인벤 {v.Inventory.TotalCount()}개, 내 인벤 ATV {Inv.TotalCount(ItemType.Atv)}개");
            Assert.IsFalse(Garage.IsPlaced(K), "저장 후에 꺼낸 차량이 불러온 월드에 남았다");
            Assert.AreEqual(0, Garage.PlacedCount);
            Assert.AreEqual(0, v.Inventory.TotalCount(), "치워진 차량의 내용물이 비워지지 않았다 (다음 설치에 딸려 나온다)");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Atv), "ATV 가 한 대뿐이어야 한다 (인벤 1, 설치 0)");
            Assert.AreEqual(0, load.RestoredVehicles);
            Assert.IsFalse(v.gameObject.activeSelf);
            yield return null;
        }

        // ═══ 복원 실패 → 환수 ═══

        /// <summary>ATV 를 놓고 내용물(구리 250 · 금 7)을 채운 뒤 현재 상태를 파일 객체로 뜬다 (파일은 안 쓴다).</summary>
        SaveFile StageAndCapture(out Vector3 foot)
        {
            var v = PlaceAtv(new Vector3(-40f, 0f, 40.5f), 90f);
            v.Inventory.Add(ItemType.CopperOre, 250);
            v.Inventory.Add(ItemType.GoldOre, 7);
            foot = v.Foot;
            var file = CaptureNow();
            Assert.AreEqual(1, file.vehicles.Length, "무대: 차량 한 대가 실린다");
            return file;
        }

        [UnityTest]
        public IEnumerator 복원할_바닥이_없으면_차량_아이템과_내용물이_인벤으로_환수된다()
        {
            var file = StageAndCapture(out _);
            file.vehicles[0].posY += 6f;   // 공중 — 바닥이 필요하다
            WriteFile(file);

            Atv.Inventory.Clear();
            LogAssert.Expect(LogType.Warning, new Regex("ATV.*놓을 수 없다.*바닥이 필요하다.*인벤으로 돌렸다"));
            var load = LoadNow();

            Debug.Log($"[검증] 복원 실패 환수 — 차량 {load.RestoredVehicles}대 복원 / {load.ReturnedVehicles}대 환수, 인벤: ATV {Inv.TotalCount(ItemType.Atv)} 구리 {Inv.TotalCount(ItemType.CopperOre)} 금 {Inv.TotalCount(ItemType.GoldOre)}");
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(0, load.RestoredVehicles);
            Assert.AreEqual(1, load.ReturnedVehicles);
            Assert.IsFalse(Garage.IsPlaced(K), "놓을 수 없는 차가 공중에 켜졌다");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Atv), "차량 아이템이 인벤으로 안 돌아왔다");
            Assert.AreEqual(250, Inv.TotalCount(ItemType.CopperOre), "내용물이 인벤으로 안 돌아왔다");
            Assert.AreEqual(7, Inv.TotalCount(ItemType.GoldOre));
            Assert.AreEqual(0, Atv.Inventory.TotalCount(), "치워진 차량 안에 내용물이 남았다 (복제)");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 차량이_서야_할_자리를_설치물이_막으면_근처로_옮기고_상자는_그대로_선다()
        {
            var file = StageAndCapture(out var foot);
            // 저장 파일에 그 자리 칸의 상자를 얹는다 — 정상 플레이로는 못 만드는 상태(차가 선 칸엔 설치물을 못 놓는다)라 파일을 직접 만든다.
            var cell = new Vector3Int(Mathf.FloorToInt(foot.x), 0, Mathf.FloorToInt(foot.z));
            file.machines.boxes = file.machines.boxes.Concat(new[] { new BoxSave { cellX = cell.x, cellY = cell.y, cellZ = cell.z, tier = 0, slotTypes = new int[0], slotCounts = new int[0] } }).ToArray();
            WriteFile(file);

            var load = LoadNow();
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(1, load.RestoredVehicles);
            Assert.AreEqual(1, load.RelocatedVehicles);
            Assert.AreEqual(0, load.ReturnedVehicles);
            Assert.IsTrue(Yard.HasObstacleAt(cell));
            Assert.IsTrue(Atv.IsPlaced);
            Assert.That(Vector3.Distance(Atv.Foot, foot), Is.InRange(0.5f, 4.1f));
            Assert.AreEqual(0, Inv.TotalCount(ItemType.Atv));
            Assert.AreEqual(250, Atv.Inventory.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(7, Atv.Inventory.TotalCount(ItemType.GoldOre));
            yield return null;
        }

        [UnityTest]
        public IEnumerator 환수할_인벤_자리가_모자라면_차량_아이템과_화물을_상점_옆_금고에_둔다()
        {
            var file = StageAndCapture(out _);
            // 인벤을 구리로 꽉 채운다 (18칸 x 100) — 차량 아이템 한 칸도, 내용물 구리도 넣을 곳이 없다.
            // (설치하며 ATV 를 뺀 핫바 칸이 종류를 남긴 "회색 0" 으로 있으면 그 칸은 구리가 못 쓰므로 먼저 비운다.)
            Inv.Clear();
            Inv.Add(ItemType.CopperOre, Inv.SlotCount * Inventory.StackSize);
            Assert.AreEqual(0, Inv.RoomFor(ItemType.Atv), "무대: 인벤이 꽉 차야 한다");
            file = CaptureNow();
            file.vehicles[0].posY += 6f;
            WriteFile(file);

            LogAssert.Expect(LogType.Warning, new Regex("ATV.*놓을 수 없다.*인벤으로 돌렸다"));
            var load = LoadNow();

            Debug.Log($"[검증] 자리 없는 환수 — 인벤 ATV {Inv.TotalCount(ItemType.Atv)} 구리 {Inv.TotalCount(ItemType.CopperOre)} 금 {Inv.TotalCount(ItemType.GoldOre)}");
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(1, load.ReturnedVehicles);
            Assert.IsFalse(Garage.IsPlaced(K));
            Assert.AreEqual(0, Inv.TotalCount(ItemType.Atv), "자리가 없는데 아이템이 들어갔다");
            Assert.AreEqual(Inv.SlotCount * Inventory.StackSize, Inv.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(1, load.RecoveryVaults);
            Assert.AreEqual(258, load.RecoveryStoredItems);
            Assert.AreEqual(0, load.RecoveryPendingItems);
            var vault = Yard.Boxes.Single();
            Assert.AreEqual(StorageTier.Vault, vault.Tier);
            Assert.AreEqual(1, vault.Inventory.TotalCount(ItemType.Atv));
            Assert.AreEqual(250, vault.Inventory.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(7, vault.Inventory.TotalCount(ItemType.GoldOre));
            yield return null;
        }

        [UnityTest]
        public IEnumerator 범위_밖_종류와_같은_종류_중복은_그_항목만_건너뛰고_경고하며_나머지_차량은_복원된다()
        {
            var file = StageAndCapture(out var foot);
            var good = file.vehicles[0];
            var bad = new VehicleSave { kind = 7, posX = 1f, posY = 2f, posZ = 3f, yaw = 0f, slotTypes = new[] { (int)ItemType.GoldOre }, slotCounts = new[] { 99 } };
            var dup = new VehicleSave { kind = good.kind, posX = good.posX + 8f, posY = good.posY, posZ = good.posZ, yaw = 0f, slotTypes = new[] { (int)ItemType.IronOre }, slotCounts = new[] { 50 } };
            file.vehicles = new[] { bad, good, dup };
            WriteFile(file);

            Atv.Inventory.Clear();
            LogAssert.Expect(LogType.Warning, new Regex("차량 종류 7 은 범위 밖"));
            LogAssert.Expect(LogType.Warning, new Regex("둘 이상"));
            var load = LoadNow();

            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(1, load.RestoredVehicles, "좋은 항목 하나는 복원돼야 한다");
            Assert.AreEqual(0, load.ReturnedVehicles, "건너뛴 항목은 환수하지 않는다 (복제가 된다)");
            Assert.IsTrue(Atv.IsPlaced);
            Assert.AreEqual(foot.x, Atv.Foot.x, 0.01f, "중복의 뒤 항목이 아니라 첫 항목이 쓰여야 한다");
            Assert.AreEqual(250, Atv.Inventory.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(99, Inv.TotalCount(ItemType.GoldOre), "차량 종류를 알 수 없어도 확인된 화물은 남는다");
            Assert.AreEqual(0, Inv.TotalCount(ItemType.IronOre), "중복 차량의 화물은 복제하지 않는다");
            yield return null;
        }

        // ═══ 벽에 붙은 차 · 설치물 칸 허용치 ═══

        [UnityTest]
        public IEnumerator 벽에_바짝_붙여_세운_ATV_도_저장_불러오기에서_복원된다()
        {
            // 지상 칸 x=-30, z 38~43 에 상자 6개로 벽을 쌓고 시선 +x 로 돌진해 벽에 붙인다 (모터는 설치물에 0.5mm 이내 침투를 풀린 것으로 본다).
            Inv.Add(ItemType.StorageBox, 6);
            for (int z = 38; z <= 43; z++) Assert.IsNotNull(Yard.InstallBox(new Vector3Int(-30, 0, z)), $"무대: 상자 z={z}");
            var v = PlaceAtv(new Vector3(-42f, 0f, 40.5f), 90f);
            v.Input = Forward();
            Steps(240);
            v.Input = default;
            Steps(30);
            float gap = -30f - (v.Foot.x + v.Footprint);
            Debug.Log($"[검증] 벽에 붙인 ATV — 발 x {v.Foot.x:0.0000}, 벽 면과의 틈 {gap * 1000f:0.00}mm, 막힘 {v.Blocked}");
            Assert.Less(Mathf.Abs(gap), 0.005f, "무대: 벽에 붙어야 한다");

            Vector3 foot = v.Foot;
            float heading = v.HeadingDeg;
            Assert.IsTrue(SaveNow().Ok);
            v.Seat(new Vector3(-45f, 0.04f, 40.5f), 0f);
            Steps(5);

            var load = LoadNow();
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(1, load.RestoredVehicles, "벽에 붙여 세운 차가 \"설치물 칸\" 으로 거부됐다");
            Assert.AreEqual(0, load.ReturnedVehicles);
            AssertPose(foot, heading, Atv, 0.01f, "벽 앞");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Restore_는_설치물_침투_허용치_안쪽은_받고_그_밖은_설치물_칸으로_거부한다()
        {
            Inv.Add(ItemType.StorageBox, 6);
            for (int z = 38; z <= 43; z++) Assert.IsNotNull(Yard.InstallBox(new Vector3Int(-30, 0, z)), $"무대: 상자 z={z}");
            float rho = Atv.Footprint;
            var none = new int[0];

            // 벽 면(x=-30)보다 0.4mm 파고든 자리 — 모터가 풀린 것으로 보는 범위(0.5mm). 받는다.
            var inside = new Vector3(-30f - rho + 0.0004f, 0.04f, 40.5f);
            Assert.IsTrue(Garage.Restore(K, inside, 90f, none, none, out string why1), $"0.4mm 침투는 받아야 한다 — {why1}");
            Assert.IsTrue(Atv.IsPlaced);
            Garage.Clear();

            // 2mm 파고든 자리 — 설치물 칸이다. 거부하고 아무것도 안 바뀐다.
            var outside = new Vector3(-30f - rho + 0.002f, 0.04f, 40.5f);
            Assert.IsFalse(Garage.Restore(K, outside, 90f, none, none, out string why2), "2mm 침투는 벽 안이다");
            StringAssert.Contains("있는 칸이다", why2);
            Assert.IsFalse(Atv.IsPlaced, "거부했는데 켜졌다");

            // 설치(Install)는 엄격한 채다 — 같은 0.4mm 침투 자리에 점을 줘도 설치 판정은 설치물 칸으로 거부한다.
            Assert.IsFalse(Garage.CanInstall(K, new Vector3(-30f - rho + 0.0004f, 0f, 40.5f), 90f, out string why3), "설치 판정은 허용치 없이 엄격해야 한다");
            StringAssert.Contains("있는 칸이다", why3);
            yield return null;
        }

        // ═══ 버전 · 탑승 · 스윕 ═══

        [UnityTest]
        public IEnumerator v15_파일은_거부하고_월드를_안_건드린다()
        {
            var v = PlaceAtv(new Vector3(-40f, 0f, 40.5f), 90f);
            v.Inventory.Add(ItemType.CopperOre, 9);
            var file = CaptureNow();
            file.version = 15;
            WriteFile(file);

            int revision = bootstrap.World.Revision;
            Vector3 foot = v.Foot;
            string vehicleSlots = Slots(v.Inventory);
            string playerSlots = Slots(Inv);

            LogAssert.Expect(LogType.Warning, new Regex("불러오기 거부"));
            var load = LoadNow();

            Debug.Log($"[검증] v15 파일 → {load.Status}: \"{load.Message}\"");
            Assert.AreEqual(LoadStatus.VersionMismatch, load.Status);
            Assert.AreEqual(15, load.FileVersion);
            StringAssert.Contains("15", load.Message);
            StringAssert.Contains(SaveVersion.Expected.ToString(), load.Message);
            Assert.AreEqual(revision, bootstrap.World.Revision, "거부했는데 월드가 다시 생성됐다");
            Assert.IsTrue(v.IsPlaced, "거부했는데 차량이 치워졌다");
            Assert.AreEqual(foot, v.Foot);
            Assert.AreEqual(vehicleSlots, Slots(v.Inventory));
            Assert.AreEqual(playerSlots, Slots(Inv));
            yield return null;
        }

        [UnityTest]
        public IEnumerator 탑승_중_저장은_하차_자리를_플레이어_위치로_적고_불러오면_탑승이_풀린다()
        {
            var v = PlaceAtv(new Vector3(-40f, 0f, 40.5f), 90f);
            Vector3 seatWorld = Player.transform.position;

            // 훅이 없으면 (3c 전·리그) 플레이어의 현재 위치 그대로다.
            v.IsRidden = true;
            var plain = CaptureNow();
            Assert.AreEqual(seatWorld.x, plain.player.posX, 1e-4f, "하차 훅이 없으면 플레이어 위치 그대로");

            // 훅이 있으면 그 차량의 하차 자리.
            Vector3 spot = v.Foot + new Vector3(0f, 0f, 2.5f);
            Garage.DismountSpot = (Vehicle veh, out Vector3 f) => { f = veh == Atv ? spot : default; return veh == Atv; };
            var withHook = CaptureNow();
            Assert.AreEqual(spot.x, withHook.player.posX, 1e-4f);
            Assert.AreEqual(spot.y, withHook.player.posY, 1e-4f);
            Assert.AreEqual(spot.z, withHook.player.posZ, 1e-4f, "탑승 중 저장은 하차 자리를 플레이어 위치로 적는다");
            Assert.AreEqual(1, withHook.vehicles.Length);

            // 타고 있지 않으면 훅이 있어도 플레이어 위치 그대로.
            v.IsRidden = false;
            var notRiding = CaptureNow();
            Assert.AreEqual(seatWorld.z, notRiding.player.posZ, 1e-4f);

            // 불러오기: 타고 있던 차는 RiderReleased 로 알리고 탑승이 풀린다.
            Assert.IsTrue(SaveNow().Ok);
            v.IsRidden = true;
            int released = 0;
            Vehicle releasedVehicle = null;
            Garage.RiderReleased += rv => { released++; releasedVehicle = rv; };
            var load = LoadNow();
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(1, released, "탑승이 풀렸다고 알리지 않았다");
            Assert.AreSame(v, releasedVehicle);
            Assert.IsFalse(v.IsRidden);
            Assert.IsTrue(v.IsPlaced, "탑승을 풀었을 뿐 차는 저장 시점대로 복원된다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 불러온_직후_스윕이_복원된_차량과_설치물을_옮기거나_걷어내지_않는다()
        {
            // 설치물(상자)이 있어 차량 모터의 설치물 질의가 켜진 상태에서, 복원 직후 두 야드의 스윕을 yield 없이 굴린다.
            Inv.Add(ItemType.StorageBox, 1);
            Assert.IsNotNull(Yard.InstallBox(new Vector3Int(-38, 0, 40)));
            var v = PlaceAtv(new Vector3(-44f, 0f, 41f), 90f);
            v.Inventory.Add(ItemType.CopperOre, 60);
            Vector3 foot = v.Foot;
            float heading = v.HeadingDeg;
            Assert.IsTrue(SaveNow().Ok);

            v.Seat(new Vector3(-20f, 0.04f, 60f), 180f);
            v.Inventory.Clear();
            Steps(3);

            var load = LoadNow();   // 이후 yield 없이:
            Assert.IsTrue(load.Ok, load.Message);
            Yard.Step(0.3f);
            Yard.Step(0.3f);
            Steps(120);
            Debug.Log($"[검증] 복원 직후 스윕 — 저장 {foot:0.000} → 120프레임 뒤 {v.Foot:0.000}, 상자 {Yard.Boxes.Count}개, 차량 인벤 {v.Inventory.TotalCount()}개");
            AssertPose(foot, heading, v, 0.02f, "스윕 뒤");
            Assert.AreEqual(1, Yard.Boxes.Count, "복원 직후 스윕이 상자를 걷어냈다");
            Assert.AreEqual(60, v.Inventory.TotalCount(ItemType.CopperOre));
            yield return null;
        }

        // ═══ 실제 게임의 저장 경로 (ESC 메뉴 저장 · 불러오기, 하루 자동 저장) ═══

        /// <summary>
        /// 위 시험들은 <c>SaveSystem.Save/Load(..., Garage)</c> 를 직접 불러 차량 인자를 시험이 대신 넘긴다 — 진짜 게임이 쓰는 <see cref="ProjectMine.Game.PauseMenuController"/> 의
        /// <c>vehicles</c> 배선(<c>Pause.vehicles = Vehicles</c>)이 빠져도 전부 통과했다(변이 P1: 설치된 ATV 와 안에 든 광석이 저장 때 통째로 사라진다 — 인벤에 없는 물건이라 환수도 안 된다).
        /// 여기서는 컨트롤러의 <c>DoSave</c> · <c>DoLoad</c> · 하루 경계 자동 저장을 그대로 부른다. 파일 경로는 <c>Pause.savePath</c> 로 임시 파일을 주입한다(null 이면 진짜 세이브 슬롯).
        /// </summary>
        [UnityTest]
        public IEnumerator ESC_메뉴_저장_불러오기와_하루_자동_저장은_진짜_배선으로_설치된_차량_위치_방향_내용물을_싣고_복원한다()
        {
            var pause = bootstrap.Pause;
            Assert.AreSame(Garage, pause.vehicles, "PauseMenuController 가 차량 야드를 안 물고 있다 — 저장이 차량을 빼먹는다");
            pause.savePath = savePath;
            Assert.IsFalse(File.Exists(savePath));

            var v = PlaceAtv(new Vector3(-38f, 0f, 43f), 200f);
            v.Inventory.Add(ItemType.CopperOre, 250);
            v.Inventory.Add(ItemType.GoldOre, 7);
            Vector3 foot = v.Foot;
            float heading = v.HeadingDeg;
            string vehicleSlots = Slots(v.Inventory);

            // ESC 메뉴 저장
            var save = pause.DoSave();
            Assert.IsTrue(save.Ok, save.Message);
            Assert.IsTrue(File.Exists(savePath), "DoSave 가 주입한 경로에 안 썼다");
            var onDisk = JsonUtility.FromJson<SaveFile>(File.ReadAllText(savePath));
            Assert.AreEqual(1, onDisk.vehicles.Length, "ESC 메뉴 저장이 설치된 차량을 안 실었다");
            Assert.AreEqual((int)K, onDisk.vehicles[0].kind);
            Assert.AreEqual(250 + 7, onDisk.vehicles[0].slotCounts.Sum(), "ESC 메뉴 저장이 차량 내용물을 안 실었다");

            // 망친다 → ESC 메뉴 불러오기
            v.Seat(new Vector3(-20f, 0.04f, 60f), 10f);
            Steps(5);
            v.Inventory.Clear();
            var load = pause.DoLoad();
            Assert.IsTrue(load.Ok, load.Message);
            Debug.Log($"[검증] ESC 메뉴 저장/불러오기 왕복 — 저장 {foot:0.000} yaw {heading:0.00}° → 불러온 뒤 {v.Foot:0.000} yaw {v.HeadingDeg:0.00}°, 차량 {load.RestoredVehicles}대 복원 / {load.ReturnedVehicles}대 환수, 인벤 {v.Inventory.TotalCount()}개");
            Assert.AreEqual(1, load.RestoredVehicles);
            AssertPose(foot, heading, v, 0.01f, "DoLoad 직후");
            Assert.AreEqual(vehicleSlots, Slots(v.Inventory), "DoLoad 가 차량 내용물을 못 되살렸다");

            // 하루 자동 저장: 파일을 지우고 하루 경계를 넘긴다 — OnDayEnded 가 같은 배선으로 저장한다
            File.Delete(savePath);
            Assert.AreEqual(-1, pause.LastAutoSaveDay);
            bootstrap.Clock.Advance(GameClock.RealSecondsPerDay + 1f);
            Assert.AreEqual(1, pause.LastAutoSaveDay, "하루가 끝났는데 자동 저장이 안 걸렸다");
            Assert.IsTrue(File.Exists(savePath), "자동 저장이 주입한 경로에 안 썼다");
            var auto = JsonUtility.FromJson<SaveFile>(File.ReadAllText(savePath));
            Assert.AreEqual(1, auto.vehicles.Length, "하루 자동 저장이 설치된 차량을 안 실었다");
            Assert.AreEqual(250 + 7, auto.vehicles[0].slotCounts.Sum());
            Assert.AreEqual(foot.x, auto.vehicles[0].posX, 0.01f);
            Assert.AreEqual(foot.z, auto.vehicles[0].posZ, 0.01f);
            yield return null;
        }

        // ═════════════════════════════════════════════════════════════════
        //  4단계 — 세 종류(ATV · 소형 트럭 · 대형 트럭)가 동시에 놓인 상태의 저장 · 불러오기 · 환수
        // ═════════════════════════════════════════════════════════════════

        static readonly VehicleKind[] AllKinds = { VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck };

        /// <summary>세 대를 한꺼번에 놓는 자리 — 지상 평지, 서로 8m 이상 떨어져 있고(트럭 발자국 반지름 1.275) 플레이어 시작 자리(-62, 31)와도 멀다.</summary>
        static Vector3 SpotOf(VehicleKind kind)
        {
            switch (kind)
            {
                case VehicleKind.SmallTruck: return new Vector3(-48f, 0f, 40.5f);
                case VehicleKind.LargeTruck: return new Vector3(-57f, 0f, 40.5f);
                default: return new Vector3(-40f, 0f, 40.5f);
            }
        }

        static float YawOf(VehicleKind kind)
        {
            switch (kind)
            {
                case VehicleKind.SmallTruck: return 200f;
                case VehicleKind.LargeTruck: return 45f;
                default: return 135f;
            }
        }

        Vehicle VehicleOf(VehicleKind kind) => Garage.Get(kind);

        /// <summary>저장된 플레이어 인벤 배열에서 **개수가 1 이상인** 차량 아이템 칸 수 (핫바의 "회색 0" 칸은 종류만 남고 개수가 0 이라 센 것이 아니다).</summary>
        static int VehicleItemsHeld(InventorySave inventory) =>
            Enumerable.Range(0, inventory.slotTypes.Length).Count(i => ItemDatabase.IsVehicle((ItemType)inventory.slotTypes[i]) && inventory.slotCounts[i] > 0);

        /// <summary>이 종류의 차량을 지상 평지에 놓는다 (인벤에 아이템이 없으면 먼저 한 개 넣는다). 지면에 앉힌 뒤 돌려준다.</summary>
        Vehicle PlaceVehicle(VehicleKind kind, Vector3 point, float yaw)
        {
            var item = ItemDatabase.ItemOf(kind);
            if (Inv.TotalCount(item) == 0) Inv.Add(item, 1);
            Assert.IsTrue(Garage.CanInstall(kind, point, yaw, out string why), $"무대: {VehicleSpec.DisplayName(kind)} 를 놓을 수 있어야 한다 — {why}");
            Assert.IsTrue(Garage.Install(kind, point, yaw), $"무대: {VehicleSpec.DisplayName(kind)} 설치");
            Steps(30);
            return VehicleOf(kind);
        }

        /// <summary>세 대를 놓고 내용물을 채운다: ATV 구리 250·금 7 (3칸+) / 소형 철 1,250·금 7 (13칸+, 마지막 쪽 칸에도 하나) / 대형 구리 5,300 (53칸) + 높은 칸 번호(80)에 금 7.</summary>
        void StageThree(out Vehicle atv, out Vehicle small, out Vehicle large)
        {
            atv = PlaceVehicle(VehicleKind.Atv, SpotOf(VehicleKind.Atv), YawOf(VehicleKind.Atv));
            small = PlaceVehicle(VehicleKind.SmallTruck, SpotOf(VehicleKind.SmallTruck), YawOf(VehicleKind.SmallTruck));
            large = PlaceVehicle(VehicleKind.LargeTruck, SpotOf(VehicleKind.LargeTruck), YawOf(VehicleKind.LargeTruck));

            Assert.AreEqual(15, atv.Inventory.SlotCount);
            Assert.AreEqual(50, small.Inventory.SlotCount);
            Assert.AreEqual(100, large.Inventory.SlotCount);

            Assert.AreEqual(250, atv.Inventory.Add(ItemType.CopperOre, 250));
            Assert.AreEqual(7, atv.Inventory.Add(ItemType.GoldOre, 7));
            Assert.AreEqual(1250, small.Inventory.Add(ItemType.IronOre, 1250));
            small.Inventory.SetSlot(49, ItemType.GoldOre, 7);   // 마지막 칸 — 칸 수가 15 로 잘리면 여기서 드러난다
            Assert.AreEqual(5300, large.Inventory.Add(ItemType.CopperOre, 5300));
            large.Inventory.SetSlot(80, ItemType.GoldOre, 7);   // 18 번 칸을 훨씬 넘는 자리 — 플레이어 인벤 크기로 잘리면 여기서 드러난다
        }

        // ═══ 세 대 동시 왕복 ═══

        [UnityTest]
        public IEnumerator 세_대를_동시에_놓고_저장_망침_불러오면_위치_yaw_인벤_칸_단위_입구_단계가_종류마다_왕복한다()
        {
            StageThree(out var atv, out var small, out var large);
            var vehicles = new[] { atv, small, large };

            Assert.IsTrue(bootstrap.Cheats.HandleKey(Key.F7), "F7 로 입구를 3단계까지 판다");
            Assert.AreEqual(3, bootstrap.World.EntranceStage, "무대: 입구 3단계");

            var foots = vehicles.Select(v => v.Foot).ToArray();
            var headings = vehicles.Select(v => v.HeadingDeg).ToArray();
            var slotStrings = vehicles.Select(v => Slots(v.Inventory)).ToArray();
            string playerSlots = Slots(Inv);
            for (int i = 0; i < 3; i++) Assert.AreEqual(YawOf(AllKinds[i]), headings[i], 0.01f, $"{AllKinds[i]}: 무대 방향");
            Assert.AreEqual(3, Garage.PlacedCount);
            Assert.IsTrue(SaveNow().Ok);

            // 파일 모양: 종류 순서(0,1,2)로 세 항목, 평행 배열 길이가 종류의 칸 수와 같다.
            var read = SaveSystem.Read(out var onDisk, savePath);
            Assert.IsTrue(read.Ok, read.Message);
            CollectionAssert.AreEqual(new[] { 0, 1, 2 }, onDisk.vehicles.Select(v => v.kind).ToArray(), "차량 항목이 종류 순서가 아니다 (같은 상태는 같은 파일이어야 한다)");
            CollectionAssert.AreEqual(new[] { 15, 50, 100 }, onDisk.vehicles.Select(v => v.slotTypes.Length).ToArray(), "저장된 칸 수가 종류의 인벤 칸 수와 다르다");
            CollectionAssert.AreEqual(new[] { 15, 50, 100 }, onDisk.vehicles.Select(v => v.slotCounts.Length).ToArray());
            Assert.AreEqual(3, onDisk.entranceStage);
            Assert.AreEqual(0, VehicleItemsHeld(onDisk.inventory), "설치된 차량의 아이템이 인벤 배열에도 실렸다 (복제)");

            // 망친다: 세 대 모두 다른 곳·다른 방향으로 옮기고 인벤을 비우고, 내 인벤도 바꾼다.
            for (int i = 0; i < 3; i++)
            {
                vehicles[i].Seat(new Vector3(-20f - 8f * i, VehicleSpec.SkinWidth(AllKinds[i]), 60f), 10f);
                vehicles[i].Inventory.Clear();
            }
            Inv.Add(ItemType.CopperOre, 3);
            Steps(5);
            for (int i = 0; i < 3; i++) Assert.Greater(Vector3.Distance(vehicles[i].Foot, foots[i]), 5f, $"무대: {AllKinds[i]} 가 옮겨졌어야 한다");

            var load = LoadNow();
            Assert.IsTrue(load.Ok, load.Message);
            Debug.Log($"[검증] 세 대 왕복 — 차량 {load.RestoredVehicles}대 복원 / {load.ReturnedVehicles}대 환수, 입구 {load.RestoredEntranceStage}단계\n" +
                      string.Join("\n", Enumerable.Range(0, 3).Select(i =>
                          $"        {VehicleSpec.DisplayName(AllKinds[i])}: 저장 {foots[i]:0.000} yaw {headings[i]:0.00}° → 불러온 뒤 {vehicles[i].Foot:0.000} yaw {vehicles[i].HeadingDeg:0.00}°, " +
                          $"칸 {vehicles[i].Inventory.SlotCount}, 내용물 {vehicles[i].Inventory.TotalCount()}개")));

            Assert.AreEqual(3, load.RestoredVehicles);
            Assert.AreEqual(0, load.ReturnedVehicles);
            Assert.AreEqual(3, Garage.PlacedCount);
            Assert.AreEqual(3, bootstrap.World.EntranceStage, "입구 단계가 안 돌아왔다");
            Assert.AreEqual(3, load.RestoredEntranceStage);
            for (int i = 0; i < 3; i++)
            {
                var v = vehicles[i];
                var kind = AllKinds[i];
                Assert.IsTrue(v.IsPlaced, $"{kind}: 저장 시점에 설치돼 있던 차가 안 돌아왔다");
                Assert.IsFalse(v.IsRidden);
                Assert.AreEqual(0f, v.Speed, 1e-4f, $"{kind}: 불러오면 선 채다");
                Assert.AreEqual(VehicleSpec.SlotCount(kind), v.Inventory.SlotCount, $"{kind}: 인벤 칸 수");
                AssertPose(foots[i], headings[i], v, 0.01f, $"{kind} 불러온 직후");
                Assert.AreEqual(slotStrings[i], Slots(v.Inventory), $"{kind}: 차량 인벤이 칸 단위로 안 같다");
            }
            Assert.AreEqual(250, atv.Inventory.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(1250, small.Inventory.TotalCount(ItemType.IronOre));
            Assert.AreEqual(7, small.Inventory.GetSlot(49).Count, "소형 트럭 마지막 칸(49)의 금이 안 돌아왔다");
            Assert.AreEqual(5300, large.Inventory.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(7, large.Inventory.GetSlot(80).Count, "대형 트럭 80 번 칸의 금이 안 돌아왔다");
            Assert.AreEqual(playerSlots, Slots(Inv), "플레이어 인벤이 안 돌아왔다");

            // 복원 직후 몇 프레임을 굴려도 세 대 모두 제자리다 (재안착이 위치를 옮기지 않는다).
            Steps(90);
            for (int i = 0; i < 3; i++)
            {
                AssertPose(foots[i], headings[i], vehicles[i], 0.02f, $"{AllKinds[i]} 90프레임 뒤");
                Assert.AreEqual(slotStrings[i], Slots(vehicles[i].Inventory));
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator 세_대_중_일부만_인벤에_들고_있어도_설치된_것은_설치로_들고_있는_것은_인벤_아이템으로_왕복한다()
        {
            // ATV 는 땅에, 소형은 인벤에, 대형은 땅에 — 섞인 상태.
            var atv = PlaceVehicle(VehicleKind.Atv, SpotOf(VehicleKind.Atv), YawOf(VehicleKind.Atv));
            atv.Inventory.Add(ItemType.CopperOre, 30);
            Inv.Add(ItemType.SmallTruck, 1);
            var large = PlaceVehicle(VehicleKind.LargeTruck, SpotOf(VehicleKind.LargeTruck), YawOf(VehicleKind.LargeTruck));
            large.Inventory.Add(ItemType.IronOre, 600);
            Vector3 atvFoot = atv.Foot, largeFoot = large.Foot;
            Assert.IsTrue(SaveNow().Ok);

            SaveSystem.Read(out var onDisk, savePath);
            CollectionAssert.AreEqual(new[] { 0, 2 }, onDisk.vehicles.Select(v => v.kind).ToArray(), "설치된 ATV·대형 트럭만 vehicles[] 에 실려야 한다");
            Assert.AreEqual(1, VehicleItemsHeld(onDisk.inventory), "인벤에 든 소형 트럭 한 개만 인벤 배열에 아이템(62)으로 실린다");
            Assert.AreEqual(1, Enumerable.Range(0, onDisk.inventory.slotTypes.Length).Count(i => onDisk.inventory.slotTypes[i] == (int)ItemType.SmallTruck && onDisk.inventory.slotCounts[i] == 1));

            // 망친다: 소형을 꺼내 놓고, 대형을 걷고, ATV 를 옮긴다.
            PlaceVehicle(VehicleKind.SmallTruck, SpotOf(VehicleKind.SmallTruck), 10f);
            Assert.IsTrue(Garage.Remove(VehicleKind.LargeTruck));
            atv.Seat(new Vector3(-20f, 0.04f, 60f), 10f);
            Steps(5);
            Assert.IsTrue(Garage.IsPlaced(VehicleKind.SmallTruck));
            Assert.IsFalse(Garage.IsPlaced(VehicleKind.LargeTruck));

            var load = LoadNow();
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(2, load.RestoredVehicles);
            Assert.AreEqual(0, load.ReturnedVehicles);
            Assert.IsFalse(Garage.IsPlaced(VehicleKind.SmallTruck), "저장 후에 꺼낸 소형 트럭이 불러온 월드에 남았다");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.SmallTruck), "인벤의 소형 트럭이 안 돌아왔다 (소형 트럭은 한 대뿐: 인벤 1, 설치 0)");
            Assert.AreEqual(0, Inv.TotalCount(ItemType.Atv));
            Assert.AreEqual(0, Inv.TotalCount(ItemType.LargeTruck));
            Assert.IsTrue(Garage.IsPlaced(VehicleKind.Atv));
            Assert.IsTrue(Garage.IsPlaced(VehicleKind.LargeTruck), "저장 시점에 설치돼 있던 대형 트럭이 안 돌아왔다");
            AssertPose(atvFoot, YawOf(VehicleKind.Atv), atv, 0.01f, "ATV");
            AssertPose(largeFoot, YawOf(VehicleKind.LargeTruck), large, 0.01f, "대형 트럭");
            Assert.AreEqual(30, atv.Inventory.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(600, large.Inventory.TotalCount(ItemType.IronOre));
            Assert.AreEqual(0, Garage.Get(VehicleKind.SmallTruck).Inventory.TotalCount(), "치워진 소형 트럭 안에 내용물이 남았다");
            yield return null;
        }

        // ═══ 한 대만 환수되는 경우 · 같은 자리 · 큰 차량의 자리 부족 ═══

        [UnityTest]
        public IEnumerator 세_대_중_대형_트럭만_바닥이_없으면_그것만_환수되고_높은_칸_번호의_내용물까지_돌아온다()
        {
            StageThree(out var atv, out var small, out var large);
            large.Inventory.Clear();
            Assert.AreEqual(300, large.Inventory.Add(ItemType.CopperOre, 300));   // 환수가 플레이어 인벤(18칸)에 들어갈 만큼만
            large.Inventory.SetSlot(80, ItemType.GoldOre, 7);                     // 18 번 칸을 훨씬 넘는 자리의 내용물 — 칸 수가 플레이어 인벤 크기로 잘리면 사라진다
            string atvSlots = Slots(atv.Inventory), smallSlots = Slots(small.Inventory);
            Vector3 atvFoot = atv.Foot, smallFoot = small.Foot;

            var file = CaptureNow();
            Assert.AreEqual(3, file.vehicles.Length);
            Assert.AreEqual((int)VehicleKind.LargeTruck, file.vehicles[2].kind);
            // 손으로 고친 파일: 공중 좌표. 정상 저장은 공중이면 마지막 접지 자리를 찍으므로(VehicleYard.SaveFootOf, 아래 "공중에서 저장해도…" 시험) 이런 파일은 플레이로는 안 나온다 —
            // 이 시험은 "복원이 끝내 거부되는 길(설치물 칸·겹침·손상 파일)에서 그 차만 환수되고 나머지는 멀쩡하다" 를 지킨다.
            file.vehicles[2].posY += 6f;   // 공중 — 바닥이 필요하다
            WriteFile(file);

            large.Inventory.Clear();
            LogAssert.Expect(LogType.Warning, new Regex("대형 트럭.*놓을 수 없다.*바닥이 필요하다.*인벤으로 돌렸다"));
            var load = LoadNow();

            Debug.Log($"[검증] 대형만 환수 — 차량 {load.RestoredVehicles}대 복원 / {load.ReturnedVehicles}대 환수, 인벤: 대형 트럭 {Inv.TotalCount(ItemType.LargeTruck)} 구리 {Inv.TotalCount(ItemType.CopperOre)} 금 {Inv.TotalCount(ItemType.GoldOre)}, " +
                      $"ATV {(atv.IsPlaced ? "설치" : "없음")} 소형 {(small.IsPlaced ? "설치" : "없음")} 대형 {(large.IsPlaced ? "설치" : "없음")}");
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(2, load.RestoredVehicles, "나머지 둘은 복원돼야 한다");
            Assert.AreEqual(1, load.ReturnedVehicles);
            Assert.IsTrue(atv.IsPlaced);
            Assert.IsTrue(small.IsPlaced);
            Assert.IsFalse(large.IsPlaced, "놓을 수 없는 대형 트럭이 공중에 켜졌다");
            AssertPose(atvFoot, YawOf(VehicleKind.Atv), atv, 0.01f, "ATV");
            AssertPose(smallFoot, YawOf(VehicleKind.SmallTruck), small, 0.01f, "소형 트럭");
            Assert.AreEqual(atvSlots, Slots(atv.Inventory), "환수와 무관한 ATV 인벤이 바뀌었다");
            Assert.AreEqual(smallSlots, Slots(small.Inventory), "환수와 무관한 소형 트럭 인벤이 바뀌었다");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.LargeTruck), "대형 트럭 아이템이 인벤으로 안 돌아왔다");
            Assert.AreEqual(0, Inv.TotalCount(ItemType.Atv) + Inv.TotalCount(ItemType.SmallTruck), "환수가 다른 종류의 아이템을 만들었다 (복제)");
            Assert.AreEqual(300, Inv.TotalCount(ItemType.CopperOre), "내용물이 인벤으로 안 돌아왔다");
            Assert.AreEqual(7, Inv.TotalCount(ItemType.GoldOre), "80 번 칸의 금이 사라졌다 — 환수가 칸 수를 100 이 아니라 플레이어 인벤 크기로 잘랐다");
            Assert.AreEqual(0, large.Inventory.TotalCount(), "치워진 대형 트럭 안에 내용물이 남았다 (복제)");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 같은_자리에_두_차량이_복원되면_뒤_차량은_근처에_화물까지_그대로_선다()
        {
            StageThree(out _, out var small, out var large);
            small.Inventory.Clear();
            large.Inventory.Clear();
            small.Inventory.Add(ItemType.IronOre, 120);
            large.Inventory.Add(ItemType.CopperOre, 340);
            var file = CaptureNow();
            var smallSave = file.vehicles[1];
            var largeSave = file.vehicles[2];
            largeSave.posX = smallSave.posX; largeSave.posY = smallSave.posY; largeSave.posZ = smallSave.posZ;
            Vector3 original = new Vector3(smallSave.posX, smallSave.posY, smallSave.posZ);

            foreach (bool smallFirst in new[] { true, false })
            {
                file.vehicles = smallFirst
                    ? new[] { file.vehicles[0], smallSave, largeSave }
                    : new[] { file.vehicles[0], largeSave, smallSave };
                WriteFile(file);
                var load = LoadNow();
                Assert.IsTrue(load.Ok, load.Message);
                Assert.AreEqual(3, load.RestoredVehicles);
                Assert.AreEqual(1, load.RelocatedVehicles);
                Assert.AreEqual(0, load.ReturnedVehicles);
                var first = smallFirst ? small : large;
                var second = smallFirst ? large : small;
                Assert.AreEqual(original, first.Foot);
                Assert.That(Vector3.Distance(second.Foot, original), Is.InRange(2.6f, 4.1f));
                Assert.AreEqual(120, small.Inventory.TotalCount(ItemType.IronOre));
                Assert.AreEqual(340, large.Inventory.TotalCount(ItemType.CopperOre));
                Assert.AreEqual(0, Inv.TotalCount(ItemType.SmallTruck) + Inv.TotalCount(ItemType.LargeTruck));
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator 가득_찬_대형_트럭과_인벤의_총량이_두_금고와_세이브_왕복에서_보존된다()
        {
            var large = PlaceVehicle(VehicleKind.LargeTruck, SpotOf(VehicleKind.LargeTruck), YawOf(VehicleKind.LargeTruck));
            for (int i = 0; i < large.Inventory.SlotCount; i++)
                large.Inventory.SetSlot(i, i % 2 == 0 ? ItemType.CopperOre : ItemType.GoldOre, 86);
            Assert.AreEqual(8600, large.Inventory.TotalCount());
            Inv.Clear();
            Assert.AreEqual(1800, Inv.Add(ItemType.IronOre, 1800));

            var file = CaptureNow();
            file.vehicles[0].posY += 6f;
            WriteFile(file);
            LogAssert.Expect(LogType.Warning, new Regex("대형 트럭.*놓을 수 없다.*바닥이 필요하다.*인벤으로 돌렸다"));
            var load = LoadNow();
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(1, load.ReturnedVehicles);
            Assert.AreEqual(2, load.RecoveryVaults);
            Assert.AreEqual(8601, load.RecoveryStoredItems);
            Assert.AreEqual(0, load.RecoveryPendingItems);
            StringAssert.Contains("상점 옆 금고", load.Message);
            Assert.IsFalse(large.IsPlaced);
            Assert.AreEqual(0, large.Inventory.TotalCount());

            void AssertConserved()
            {
                Assert.AreEqual(1800, Inv.TotalCount(ItemType.IronOre));
                Assert.AreEqual(2, Yard.Boxes.Count);
                Assert.AreEqual(4300, Yard.Boxes.Sum(v => v.Inventory.TotalCount(ItemType.CopperOre)));
                Assert.AreEqual(4300, Yard.Boxes.Sum(v => v.Inventory.TotalCount(ItemType.GoldOre)));
                Assert.AreEqual(1, Yard.Boxes.Sum(v => v.Inventory.TotalCount(ItemType.LargeTruck)));
                Assert.IsTrue(bootstrap.Shop.VehiclePlaced(VehicleKind.LargeTruck), "금고에 든 차도 보유 중이다");
                Assert.AreEqual(10401, Inv.TotalCount() + Yard.Boxes.Sum(v => v.Inventory.TotalCount()));
                foreach (var vault in Yard.Boxes)
                {
                    Assert.AreEqual(StorageTier.Vault, vault.Tier);
                    var center = (Vector3)vault.Cell + new Vector3(0.5f, 0f, 0.5f);
                    Assert.LessOrEqual(Vector3.Distance(center, bootstrap.Interactor.ShopDoor), 8f);
                }
            }

            AssertConserved();
            WriteFile(CaptureNow());
            var roundTrip = LoadNow();
            Assert.IsTrue(roundTrip.Ok, roundTrip.Message);
            Assert.AreEqual(0, roundTrip.ReturnedVehicles);
            AssertConserved();
            Debug.Log("[검증] 가득 찬 인벤 1800 + 대형 트럭 화물 8600 + 차량 아이템 1 = 10401개, 상점 금고 2개, 저장 왕복 총량 보존");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 상점_옆_금고_자리가_없어도_보관_대기로_저장되고_자리를_비우면_금고에_옮긴다()
        {
            var file = StageAndCapture(out _);
            Inv.Clear();
            Assert.AreEqual(1800, Inv.Add(ItemType.IronOre, 1800));
            file = CaptureNow();
            file.vehicles[0].posY += 6f;
            var door = bootstrap.Interactor.ShopDoor;
            var boxes = new List<BoxSave>();
            for (int x = (int)door.x - 8; x < (int)door.x + 8; x++)
            for (int z = (int)door.z - 8; z < (int)door.z + 8; z++)
            {
                var cell = new Vector3Int(x, 0, z);
                if (!SurfaceWorld.IsGroundCell(cell) || SurfaceWorld.StructureAt(cell) != null) continue;
                boxes.Add(new BoxSave { cellX = x, cellY = 0, cellZ = z });
            }
            file.machines.boxes = boxes.ToArray();
            WriteFile(file);
            LogAssert.Expect(LogType.Warning, new Regex("ATV.*놓을 수 없다.*인벤으로 돌렸다"));
            var load = LoadNow();
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(0, load.RecoveryVaults);
            Assert.AreEqual(258, load.RecoveryPendingItems);
            Assert.IsTrue(bootstrap.Shop.VehiclePlaced(VehicleKind.Atv), "보관 대기 중인 차량도 보유 중이다");
            StringAssert.Contains("보관 대기", load.Message);
            Assert.AreEqual(1800, Inv.TotalCount());

            var saved = CaptureNow();
            Assert.AreEqual(258, saved.vehicleRecovery.slotCounts.Sum());
            WriteFile(saved);
            var pendingRoundTrip = LoadNow();
            Assert.AreEqual(258, pendingRoundTrip.RecoveryPendingItems);
            saved.machines.boxes = System.Array.Empty<BoxSave>();
            WriteFile(saved);
            var recovered = LoadNow();
            Assert.IsTrue(recovered.Ok, recovered.Message);
            Assert.AreEqual(0, recovered.RecoveryPendingItems);
            Assert.AreEqual(258, recovered.RecoveryStoredItems);
            Assert.AreEqual(1, Yard.Boxes.Single().Inventory.TotalCount(ItemType.Atv));
            Assert.AreEqual(2058, Inv.TotalCount() + Yard.Boxes.Single().Inventory.TotalCount());
            yield return null;
        }

        // ═══ 공중에서 저장해도 내용물이 안 사라진다 — 저장은 공중이면 마지막 접지 자리를 찍는다 (VehicleYard.SaveFootOf) ═══

        /// <summary>
        /// 차량을 공중으로 들어 올린다. 모터의 Teleport 는 마지막 접지 자리(<see cref="Vehicle.LastGroundedFoot"/>)를 안 건드리고 Tick 이 접지해야만 갱신되므로,
        /// 낙하·큰 점프 한가운데에서 자동 저장이 걸린 것과 같은 상태가 된다 (Seat 는 그 자리를 새로 적으므로 쓰지 않는다).
        /// </summary>
        void LiftIntoAir(Vehicle v, float meters)
        {
            v.Motor.Teleport(v.Foot + Vector3.up * meters, v.HeadingDeg);
            v.Wake();   // 서 있는 차량은 Tick 을 건너뛴다 — 깨워서 공중에서 떨어지는 중(Tick 은 도는데 접지가 없다)으로 만든다
        }

        [UnityTest]
        public IEnumerator 가득_찬_세_대가_공중에_떠_있을_때_저장해도_마지막_접지_자리로_찍혀_불러오면_전부_서고_내용물은_하나도_안_사라진다()
        {
            // 예전엔 공중 좌표(발 아래 지면이 0.6m 넘게 먼 자리)를 그대로 찍어 불러올 때 "바닥이 필요하다" 로 거부됐고, 거부된 차량의 내용물은 플레이어 인벤(18칸 = 1,800개)에 들어가는 만큼만 돌아와
            // 나머지가 경고 로그만 남기고 사라졌다. 트럭은 최대 5,000/10,000개라 대형 트럭 한 대에서 8,200개 이상이 사라졌다. 자동 저장은 하루(실시간 5분)마다 아무 때나 걸린다.
            StageThree(out var atv, out var small, out var large);
            var vehicles = new[] { atv, small, large };
            var fill = new[] { ItemType.CopperOre, ItemType.IronOre, ItemType.CopperOre };
            for (int i = 0; i < 3; i++)
            {
                vehicles[i].Inventory.Clear();
                int capacity = VehicleSpec.Capacity(AllKinds[i]);
                Assert.AreEqual(capacity, vehicles[i].Inventory.Add(fill[i], capacity), $"무대: {AllKinds[i]} 가득 ({capacity:N0}개)");
            }
            Inv.Clear();
            int totalInTrucks = vehicles.Sum(v => v.Inventory.TotalCount());
            Assert.Greater(totalInTrucks, Inv.SlotCount * Inventory.StackSize * 5, "무대: 세 대 내용물이 플레이어 인벤(1,800개)에 비해 아주 커야 한다");

            var groundFoots = vehicles.Select(v => v.Foot).ToArray();
            var headings = vehicles.Select(v => v.HeadingDeg).ToArray();
            var slotStrings = vehicles.Select(v => Slots(v.Inventory)).ToArray();
            foreach (var v in vehicles) LiftIntoAir(v, 6f);
            Steps(4);   // 4프레임 떨어져도 아직 한참 공중이다
            for (int i = 0; i < 3; i++)
            {
                Assert.Greater(vehicles[i].Foot.y - groundFoots[i].y, 5.5f, $"{AllKinds[i]}: 무대 — 공중이어야 한다 (발 아래 지면이 FloorReach {VehicleYard.FloorReach} m 보다 훨씬 멀다)");
            }

            Assert.IsTrue(SaveNow().Ok);
            Assert.IsTrue(SaveSystem.Read(out var onDisk, savePath).Ok);
            Assert.AreEqual(3, onDisk.vehicles.Length);
            for (int i = 0; i < 3; i++)
            {
                var s = onDisk.vehicles[i];
                Assert.AreEqual(groundFoots[i].x, s.posX, 0.02f, $"{AllKinds[i]}: 저장 x 가 마지막 접지 자리가 아니다");
                Assert.AreEqual(groundFoots[i].y, s.posY, 0.02f, $"{AllKinds[i]}: 저장 y 가 공중 좌표다 (마지막 접지 자리여야 한다)");
                Assert.AreEqual(groundFoots[i].z, s.posZ, 0.02f, $"{AllKinds[i]}: 저장 z 가 마지막 접지 자리가 아니다");
                Assert.AreEqual(VehicleSpec.Capacity(AllKinds[i]), s.slotCounts.Sum(), $"{AllKinds[i]}: 저장된 내용물 개수");
            }

            // 망친다: 내용물을 비우고 다른 곳으로 옮긴다.
            for (int i = 0; i < 3; i++)
            {
                vehicles[i].Inventory.Clear();
                vehicles[i].Motor.Teleport(new Vector3(-20f - 8f * i, VehicleSpec.SkinWidth(AllKinds[i]), 60f), 10f);
            }

            var warnings = new List<string>();
            void Capture(string message, string stack, LogType type) { if (type == LogType.Warning) warnings.Add(message); }
            Application.logMessageReceived += Capture;
            LoadReport load;
            try { load = LoadNow(); }
            finally { Application.logMessageReceived -= Capture; }

            Debug.Log($"[검증] 공중에서 저장한 가득 찬 세 대 — 차량 {load.RestoredVehicles}대 복원 / {load.ReturnedVehicles}대 환수, 내용물 {string.Join("/", vehicles.Select(v => v.Inventory.TotalCount().ToString("N0")))}개 (저장 때 {totalInTrucks:N0}개), " +
                      $"저장 y {string.Join("/", onDisk.vehicles.Select(s => s.posY.ToString("0.00")))} (공중이던 y {string.Join("/", Enumerable.Range(0, 3).Select(i => (groundFoots[i].y + 6f).ToString("0.00")))}), 환수 경고 {warnings.Count(w => w.Contains("놓을 수 없다"))}건");
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(3, load.RestoredVehicles, "공중에서 저장한 차량이 복원되지 않았다");
            Assert.AreEqual(0, load.ReturnedVehicles, "접지 자리의 차량이 복원되지 않았다");
            Assert.AreEqual(0, warnings.Count(w => w.Contains("놓을 수 없다")), "복원 거부 경고가 떴다: " + string.Join(" / ", warnings));
            Assert.AreEqual(0, warnings.Count(w => w.Contains("사라졌다")), "사라진 개수 경고가 떴다");
            Assert.AreEqual(0, Inv.TotalCount(ItemType.Atv) + Inv.TotalCount(ItemType.SmallTruck) + Inv.TotalCount(ItemType.LargeTruck), "서야 할 차량이 아이템으로 환수됐다");
            for (int i = 0; i < 3; i++)
            {
                Assert.IsTrue(vehicles[i].IsPlaced, $"{AllKinds[i]}: 안 섰다");
                AssertPose(groundFoots[i], headings[i], vehicles[i], 0.02f, $"{AllKinds[i]} 불러온 직후");
                Assert.AreEqual(slotStrings[i], Slots(vehicles[i].Inventory), $"{AllKinds[i]}: 내용물이 칸 단위로 안 같다");
                Assert.AreEqual(VehicleSpec.Capacity(AllKinds[i]), vehicles[i].Inventory.TotalCount(), $"{AllKinds[i]}: 가득이던 내용물이 줄었다");
            }
            Steps(90);
            for (int i = 0; i < 3; i++) AssertPose(groundFoots[i], headings[i], vehicles[i], 0.03f, $"{AllKinds[i]} 90프레임 뒤");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 두_대가_함께_환수돼_인벤이_모자라도_차량_아이템은_둘_다_내용물보다_먼저_자리를_얻는다()
        {
            // 환수가 차량마다 "아이템 → 내용물" 을 차례로 하면(ATV → 소형 → 대형 순) 앞 차량의 내용물이 플레이어 인벤(18칸)을 다 써서 뒤 차량의 **아이템 자체**가 들어갈 자리가 없어 차를 통째로 잃는다.
            // 아이템을 전부 먼저 돌려준 뒤 내용물을 돌려준다 — 차는 사라지면 안 된다. 넘친 내용물은 금고에 보존한다.
            StageThree(out var atv, out var small, out var large);
            small.Inventory.Clear();
            large.Inventory.Clear();
            Assert.AreEqual(1700, small.Inventory.Add(ItemType.CopperOre, 1700));   // 17칸 — 소형 아이템 1칸과 합치면 인벤 18칸을 다 쓴다 (예전 순서라면 대형 아이템이 들어갈 칸이 없다)
            Assert.AreEqual(1000, large.Inventory.Add(ItemType.IronOre, 1000));
            Inv.Clear();
            var file = CaptureNow();
            Assert.AreEqual(3, file.vehicles.Length);
            // 손으로 고친 파일: 소형·대형을 공중 좌표로 (정상 저장은 공중이면 마지막 접지 자리를 찍으므로 이런 파일은 안 나온다 — 복원이 끝내 거부되는 길의 환수 순서만 본다).
            file.vehicles[1].posY += 6f;
            file.vehicles[2].posY += 6f;
            WriteFile(file);

            var warnings = new List<string>();
            void Capture(string message, string stack, LogType type) { if (type == LogType.Warning) warnings.Add(message); }
            Application.logMessageReceived += Capture;
            LogAssert.Expect(LogType.Warning, new Regex("소형 트럭.*놓을 수 없다.*바닥이 필요하다.*인벤으로 돌렸다"));
            LogAssert.Expect(LogType.Warning, new Regex("대형 트럭.*놓을 수 없다.*바닥이 필요하다.*인벤으로 돌렸다"));
            LoadReport load;
            try { load = LoadNow(); }
            finally { Application.logMessageReceived -= Capture; }

            string smallWarning = warnings.FirstOrDefault(w => w.Contains("소형 트럭")), largeWarning = warnings.FirstOrDefault(w => w.Contains("대형 트럭"));
            Debug.Log($"[검증] 두 대 동시 환수 (인벤 18칸) — 소형 트럭 {Inv.TotalCount(ItemType.SmallTruck)} 대형 트럭 {Inv.TotalCount(ItemType.LargeTruck)}, 구리 {Inv.TotalCount(ItemType.CopperOre)} 철 {Inv.TotalCount(ItemType.IronOre)} ({Inv.UsedSlots()}/{Inv.SlotCount}칸)\n" +
                      $"        경고(소형): {smallWarning}\n        경고(대형): {largeWarning}");
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(1, load.RestoredVehicles, "ATV 만 서야 한다");
            Assert.AreEqual(2, load.ReturnedVehicles);
            Assert.IsTrue(atv.IsPlaced);
            Assert.IsFalse(small.IsPlaced);
            Assert.IsFalse(large.IsPlaced);
            Assert.AreEqual(1, Inv.TotalCount(ItemType.SmallTruck), "소형 트럭 아이템이 사라졌다");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.LargeTruck), "대형 트럭 아이템이 사라졌다 — 앞 차량 내용물이 인벤을 다 써서 뒤 차량의 아이템이 못 들어갔다");
            Assert.AreEqual(Inv.SlotCount, Inv.UsedSlots(), "인벤은 가득 차야 한다 (들어갈 수 있는 만큼은 넣는다)");
            Assert.AreEqual(1600, Inv.TotalCount(ItemType.CopperOre), "차량 아이템 2칸을 빼고 남은 16칸이 소형의 구리로 찬다");
            Assert.AreEqual(0, Inv.TotalCount(ItemType.IronOre), "대형의 철은 들어갈 칸이 없다");
            Assert.AreEqual(1100, load.RecoveryStoredItems);
            Assert.AreEqual(0, load.RecoveryPendingItems);
            Assert.AreEqual(100, Yard.Boxes.Sum(v => v.Inventory.TotalCount(ItemType.CopperOre)));
            Assert.AreEqual(1000, Yard.Boxes.Sum(v => v.Inventory.TotalCount(ItemType.IronOre)));
            yield return null;
        }

        [UnityTest]
        public IEnumerator 트럭이_서야_할_자리를_설치물이_막으면_근처로_옮기고_상자는_그대로_선다_발자국_반지름_1점30_안쪽_열도_막는다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            // 3단계 ATV 시험(차량이_서야_할_자리를_설치물이_막고_있으면…)의 트럭판. 트럭을 칸 경계(정수 x, z)에 세우면 발자국 반지름 1.275 가 중심에서 칸 가장자리까지 1.0 인 열까지 걸친다 —
            // ATV 의 0.85 였다면 안 닿는 칸이다. 그 칸에 상자가 있는 파일을 불러오면 트럭은 빈 자리로 옮겨야 한다.
            string name = VehicleSpec.DisplayName(kind);
            var v = PlaceVehicle(kind, kind == VehicleKind.SmallTruck ? new Vector3(-47.9f, 0f, 41f) : new Vector3(-56.9f, 0f, 41f), 90f);
            v.Inventory.Add(ItemType.CopperOre, 250);
            v.Inventory.Add(ItemType.GoldOre, 7);
            Vector3 foot = v.Foot;
            Assert.AreEqual(Mathf.Round(foot.z), foot.z, 0.01f, "무대: 트럭 중심이 정수 z");
            var file = CaptureNow();
            Assert.AreEqual(1, file.vehicles.Length);

            var cell = new Vector3Int(Mathf.RoundToInt(foot.x) - 2, 0, Mathf.RoundToInt(foot.z));   // [x-2, x-1] 칸: 중심에서 칸 가장자리까지 정확히 1.0
            Assert.AreEqual(1.1f, foot.x - (cell.x + 1), 0.01f, "무대: 상자 칸 가장자리까지 1.1m");
            Assert.Less(VehicleSpec.EffectiveWidth(VehicleKind.Atv) * 0.5f, 1.1f, "무대: ATV 발자국(1.04)이라면 이 칸에 안 닿는다");
            Assert.Greater(v.Footprint, 1.1f, "무대: 트럭 발자국(1.30)은 이 칸에 닿는다");
            file.machines.boxes = file.machines.boxes.Concat(new[] { new BoxSave { cellX = cell.x, cellY = cell.y, cellZ = cell.z, tier = 0, slotTypes = new int[0], slotCounts = new int[0] } }).ToArray();
            WriteFile(file);

            var load = LoadNow();
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(1, load.RestoredVehicles);
            Assert.AreEqual(1, load.RelocatedVehicles);
            Assert.AreEqual(0, load.ReturnedVehicles);
            Assert.IsTrue(Yard.HasObstacleAt(cell));
            Assert.IsTrue(v.IsPlaced);
            Assert.That(Vector3.Distance(v.Foot, foot), Is.InRange(0.5f, 4.1f));
            Assert.AreEqual(0, Inv.TotalCount(ItemDatabase.ItemOf(kind)));
            Assert.AreEqual(250, v.Inventory.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(7, v.Inventory.TotalCount(ItemType.GoldOre));
            yield return null;
        }

        // ═══ 구버전 거부 · 탑승 ═══

        [UnityTest]
        public IEnumerator v14_v15_v16_파일은_세_대가_서_있어도_거부하고_월드_차량_인벤을_안_건드린다([Values(14, 15, 16)] int oldVersion)
        {
            StageThree(out var atv, out var small, out var large);
            var vehicles = new[] { atv, small, large };
            Assert.IsTrue(bootstrap.Cheats.HandleKey(Key.F7));
            var file = CaptureNow();
            file.version = oldVersion;
            WriteFile(file);

            int revision = bootstrap.World.Revision;
            var foots = vehicles.Select(v => v.Foot).ToArray();
            var slotStrings = vehicles.Select(v => Slots(v.Inventory)).ToArray();
            string playerSlots = Slots(Inv);

            LogAssert.Expect(LogType.Warning, new Regex("불러오기 거부"));
            var load = LoadNow();

            Debug.Log($"[검증] v{oldVersion} 파일 → {load.Status}: \"{load.Message}\" (세 대 설치 상태 유지)");
            Assert.AreEqual(LoadStatus.VersionMismatch, load.Status);
            Assert.AreEqual(oldVersion, load.FileVersion);
            StringAssert.Contains(oldVersion.ToString(), load.Message);
            StringAssert.Contains(SaveVersion.Expected.ToString(), load.Message);
            Assert.AreEqual(revision, bootstrap.World.Revision, "거부했는데 월드가 다시 생성됐다");
            Assert.AreEqual(3, bootstrap.World.EntranceStage, "거부했는데 입구 단계가 바뀌었다");
            Assert.AreEqual(3, Garage.PlacedCount, "거부했는데 차량이 치워졌다");
            for (int i = 0; i < 3; i++)
            {
                Assert.IsTrue(vehicles[i].IsPlaced, $"{AllKinds[i]}: 거부했는데 치워졌다");
                Assert.AreEqual(foots[i], vehicles[i].Foot, $"{AllKinds[i]}: 거부했는데 옮겨졌다");
                Assert.AreEqual(slotStrings[i], Slots(vehicles[i].Inventory), $"{AllKinds[i]}: 거부했는데 인벤이 바뀌었다");
            }
            Assert.AreEqual(playerSlots, Slots(Inv));
            yield return null;
        }

        [UnityTest]
        public IEnumerator ESC_메뉴_저장과_불러오기는_세_대의_위치_방향_내용물을_모두_싣고_복원한다()
        {
            var pause = bootstrap.Pause;
            pause.savePath = savePath;
            StageThree(out var atv, out var small, out var large);
            var vehicles = new[] { atv, small, large };
            var foots = vehicles.Select(v => v.Foot).ToArray();
            var headings = vehicles.Select(v => v.HeadingDeg).ToArray();
            var slotStrings = vehicles.Select(v => Slots(v.Inventory)).ToArray();

            var save = pause.DoSave();
            Assert.IsTrue(save.Ok, save.Message);
            var onDisk = JsonUtility.FromJson<SaveFile>(File.ReadAllText(savePath));
            Assert.AreEqual(3, onDisk.vehicles.Length, "ESC 메뉴 저장이 설치된 차량 세 대를 다 안 실었다");
            CollectionAssert.AreEqual(new[] { 15, 50, 100 }, onDisk.vehicles.Select(v => v.slotTypes.Length).ToArray());

            for (int i = 0; i < 3; i++)
            {
                vehicles[i].Seat(new Vector3(-20f - 8f * i, VehicleSpec.SkinWidth(AllKinds[i]), 60f), 10f);
                vehicles[i].Inventory.Clear();
            }
            Steps(5);
            var load = pause.DoLoad();
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(3, load.RestoredVehicles);
            for (int i = 0; i < 3; i++)
            {
                AssertPose(foots[i], headings[i], vehicles[i], 0.01f, $"{AllKinds[i]} DoLoad 직후");
                Assert.AreEqual(slotStrings[i], Slots(vehicles[i].Inventory), $"{AllKinds[i]}: DoLoad 가 차량 내용물을 못 되살렸다");
            }
            Debug.Log($"[검증] ESC 메뉴 저장/불러오기 — 세 대 {load.RestoredVehicles}대 복원 (칸 {string.Join("/", vehicles.Select(v => v.Inventory.SlotCount))}, 내용물 {string.Join("/", vehicles.Select(v => v.Inventory.TotalCount()))}개)");
            yield return null;
        }
    }
}
