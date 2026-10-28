using System.Collections;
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
    /// **세이브 v16 — 설치된 차량 (SaveFile.vehicles) 과 입구 단계의 왕복** (ATV 만; 트럭은 4단계). 진짜 <see cref="GameBootstrap"/> + 진짜 <see cref="SaveSystem"/> + 임시 파일.
    /// 관례대로 **저장 → 상태를 망침 → 불러오기 → 같은지**: 불러오기 전에 반드시 달라지게 만든다.
    ///  - 왕복: 차량 위치·yaw·인벤·입구 단계가 허용오차 0.01 안에서 돌아온다 (이동 · 철거해 인벤으로 간 상태 둘 다) / 달리던 중 저장해도 선 채 돌아온다
    ///  - 안 놓인 차량은 인벤 아이템(61)으로 실리고, 불러올 때 월드에 있던 차량은 파일에 없어도 먼저 전부 치워진다 (복제 없음: 불러온 뒤 ATV 는 정확히 한 대)
    ///  - 복원 실패(공중 · 설치물 칸 · 인벤 가득)는 차량 아이템 + 내용물을 인벤으로 환수한다 / 범위 밖·중복 종류는 그 항목만 건너뛰고 경고
    ///  - 벽에 바짝 붙여 세운 차도 복원된다 (설치물 칸 판정 허용치) / v15 파일은 거부하고 월드를 안 건드린다
    ///  - 탑승 중 저장은 하차 자리를 플레이어 위치로 적고, 불러오면 탑승이 풀린다 (RiderReleased)
    ///  - 복원 직후 스윕이 차량을 안 옮긴다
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

        void Steps(int frames)
        {
            for (int i = 0; i < frames; i++) Garage.Step(Dt);
        }

        static VehicleInput Forward(float yaw = 90f) => new VehicleInput { Move = Vector2.up, LookYawDeg = yaw };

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
            Assert.IsTrue(SaveNow().Ok);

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
        public IEnumerator 차량이_서야_할_자리를_설치물이_막고_있으면_환수되고_상자는_그대로_선다()
        {
            var file = StageAndCapture(out var foot);
            // 저장 파일에 그 자리 칸의 상자를 얹는다 — 정상 플레이로는 못 만드는 상태(차가 선 칸엔 설치물을 못 놓는다)라 파일을 직접 만든다.
            var cell = new Vector3Int(Mathf.FloorToInt(foot.x), 0, Mathf.FloorToInt(foot.z));
            file.machines.boxes = file.machines.boxes.Concat(new[] { new BoxSave { cellX = cell.x, cellY = cell.y, cellZ = cell.z, tier = 0, slotTypes = new int[0], slotCounts = new int[0] } }).ToArray();
            WriteFile(file);

            LogAssert.Expect(LogType.Warning, new Regex("ATV.*놓을 수 없다.*상자.*있는 칸이다.*인벤으로 돌렸다"));
            var load = LoadNow();

            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(0, load.RestoredVehicles);
            Assert.AreEqual(1, load.ReturnedVehicles);
            Assert.IsTrue(Yard.HasObstacleAt(cell), "무대: 그 칸에 상자가 복원됐어야 한다");
            Assert.IsFalse(Garage.IsPlaced(K));
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Atv));
            Assert.AreEqual(250, Inv.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(7, Inv.TotalCount(ItemType.GoldOre));
            yield return null;
        }

        [UnityTest]
        public IEnumerator 환수할_인벤_자리가_모자라면_사라진_개수를_경고에_남긴다()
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

            LogAssert.Expect(LogType.Warning, new Regex("ATV.*놓을 수 없다.*사라짐.*자리가 없어 .*개는 사라졌다"));
            var load = LoadNow();

            Debug.Log($"[검증] 자리 없는 환수 — 인벤 ATV {Inv.TotalCount(ItemType.Atv)} 구리 {Inv.TotalCount(ItemType.CopperOre)} 금 {Inv.TotalCount(ItemType.GoldOre)}");
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(1, load.ReturnedVehicles);
            Assert.IsFalse(Garage.IsPlaced(K));
            Assert.AreEqual(0, Inv.TotalCount(ItemType.Atv), "자리가 없는데 아이템이 들어갔다");
            Assert.AreEqual(Inv.SlotCount * Inventory.StackSize, Inv.TotalCount(ItemType.CopperOre), "인벤이 파일 시점 그대로여야 한다 (넘치는 것은 버려진다)");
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
            Assert.AreEqual(0, Inv.TotalCount(ItemType.GoldOre) + Inv.TotalCount(ItemType.IronOre), "건너뛴 항목의 내용물이 인벤에 들어왔다 (복제)");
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
            StringAssert.Contains("16", load.Message);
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
    }
}
