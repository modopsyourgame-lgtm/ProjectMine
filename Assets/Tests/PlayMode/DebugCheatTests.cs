using System.Collections;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 개발용 치트(DebugCheats)가 실제로 동작하는지, 그리고 debugCheats 스위치 하나로
    /// 전부 죽는지 확인한다.
    ///
    /// 치트는 "출시 전에 끄면 그만"인 물건이라 껐을 때 정말 아무것도 안 하는지가 제일 중요하다.
    /// 시작 소지금까지 같이 죽어야 한다. 그래서 E 테스트가 이 파일의 본체다.
    ///
    /// 키 처리는 HandleKey() 로 몰아 뒀기 때문에 테스트 환경에 키보드 장치가 없어도 부를 수 있다.
    /// 일부러 AddMoney() 같은 메서드를 직접 부르지 않는다. 키 바인딩이 이어져 있는지가 검증 대상이다.
    /// </summary>
    public class DebugCheatTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        // 치트 플래그를 Awake 전에 바꿔야 하는 테스트에서 따로 만드는 부트스트랩
        GameObject extraGo;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            bootstrap.PlayerController.enabled = false;
            bootstrap.Miner.enabled = false;
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;
            // 에디터 Test Runner 로 돌리면 실제 키보드가 잡혀서 Update() 가 지나가는 키 입력을
            // 곡괭이 랙에 흘려 넣는다. HandleKey() 는 컴포넌트가 꺼져 있어도 그대로 부를 수 있다.
            bootstrap.Cheats.enabled = false;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (extraGo != null) Object.Destroy(extraGo);
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        /// <summary>
        /// debugCheats / debugStartMoney 는 GameBootstrap.Awake() 가 읽는다.
        /// 그래서 GameObject 를 비활성으로 만들어 두고 값을 넣은 뒤 켜야 한다.
        /// SetActive(true) 시점에 Awake 가 그 자리에서 돌기 때문에, 돌아온 직후 바로 만져도 된다.
        ///
        /// 이 동안에는 Setup 의 부트스트랩과 둘이 함께 살아 있다. 그대로 두면 씬에
        /// AudioListener 와 MainCamera 가 2개가 되어 "There are 2 audio listeners" 경고가
        /// 매 프레임 찍힌다. 이 프로젝트 기준은 경고 0 이므로 새 쪽을 꺼서 없앤다.
        /// TearDown 에서 둘 다 지운다.
        /// </summary>
        GameBootstrap 부트스트랩_만들기(string 이름, bool 치트, int 시작소지금)
        {
            var go = new GameObject(이름);
            go.SetActive(false);
            var b = go.AddComponent<GameBootstrap>();
            b.debugCheats = 치트;
            b.debugStartMoney = 시작소지금;

            // 켜기 전에 먼저 붙잡아 둔다. Awake 안에서 예외가 나도 TearDown 이 치울 수 있어야
            // 청크 48개짜리 월드가 씬에 남아 뒤 테스트를 전부 느리게 만드는 일이 없다.
            extraGo = go;

            go.SetActive(true);   // 여기서 Awake 가 동기로 돈다

            // 리스너/카메라가 둘이 되기 전에 같은 프레임 안에서 새 쪽을 끈다.
            // ?. 는 UnityEngine.Object 의 오버로드된 == 을 타지 않으므로 쓰지 않는다.
            var listener = b.PlayerCamera.GetComponent<AudioListener>();
            if (listener != null) listener.enabled = false;
            b.PlayerCamera.tag = "Untagged";
            b.PlayerCamera.enabled = false;   // 월드를 두 번 그리지 않게 한다

            // 공용 부트스트랩과 같은 이유로 입력을 읽는 컴포넌트는 꺼 둔다
            b.PlayerController.enabled = false;
            b.Miner.enabled = false;
            b.Panning.enabled = false;
            b.Interactor.enabled = false;
            b.Cheats.enabled = false;
            return b;
        }

        // --- A. F5 = 소지금 ---

        [UnityTest]
        public IEnumerator F5_키가_소지금을_올린다()
        {
            var cheats = bootstrap.Cheats;
            var finances = bootstrap.Finances;
            // UnityEngine.Object 는 Assert.IsNotNull 이 오버로드된 == 을 타지 않아 가짜 null 을 못 잡는다.
            Assert.IsTrue(cheats != null, "GameBootstrap 이 DebugCheats 를 만들지 않았다");
            Assert.AreEqual(10000, cheats.moneyPerPress, "1회 지급액이 10,000 이 아니다");
            yield return null;

            int before = finances.Money;
            bool handled = cheats.HandleKey(Key.F5);
            yield return null;
            int after1 = finances.Money;

            cheats.HandleKey(Key.F5);
            yield return null;
            int after2 = finances.Money;

            Debug.Log($"[검증] F5 소지금 치트 (1회 {cheats.moneyPerPress:N0})\n" +
                      $"        시작 {before:N0} → 1회 {after1:N0} → 2회 {after2:N0}\n" +
                      $"        HandleKey 반환={handled}, {finances}");

            Assert.IsTrue(handled, "HandleKey(F5) 가 처리되지 않았다 — 키 바인딩이 끊겼다");
            Assert.AreEqual(before + cheats.moneyPerPress, after1, "F5 한 번에 10,000 이 안 들어왔다");
            Assert.AreEqual(before + cheats.moneyPerPress * 2, after2, "F5 두 번에 20,000 이 안 들어왔다");
        }

        // --- B. F6 = 인벤 채우기 ---

        [UnityTest]
        public IEnumerator F6_키가_인벤을_광석으로_채운다()
        {
            var cheats = bootstrap.Cheats;
            var inv = bootstrap.Inventory;
            Assert.AreEqual(0, inv.TotalCount(), "시작 인벤은 비어 있어야 한다");

            bool handled = cheats.HandleKey(Key.F6);
            yield return null;

            int copper = inv.TotalCount(ItemType.CopperOre);
            int iron = inv.TotalCount(ItemType.IronOre);
            int gold = inv.TotalCount(ItemType.GoldOre);

            Debug.Log($"[검증] F6 인벤 채우기 (용량 {inv.Capacity}개 / {inv.SlotCount}칸)\n" +
                      $"        구리 {copper} / 철 {iron} / 금 {gold} = {inv.TotalCount()}개\n" +
                      $"        사용 칸 {inv.UsedSlots()}/{inv.SlotCount}\n" +
                      $"        {inv}");

            Assert.IsTrue(handled, "HandleKey(F6) 가 처리되지 않았다");
            Assert.AreEqual(inv.SlotCount, inv.UsedSlots(), $"{inv.SlotCount}칸이 전부 차지 않았다");
            Assert.AreEqual(inv.Capacity, inv.TotalCount(), $"인벤 용량({inv.Capacity:N0}개)만큼 들어오지 않았다");
            Assert.Greater(copper, 0, "구리가 하나도 없다");
            Assert.Greater(iron, 0, "철이 하나도 없다");
            Assert.Greater(gold, 0, "금이 하나도 없다");
        }

        // --- C. F7 = 곡괭이 전 티어 ---

        [UnityTest]
        public IEnumerator F7_키가_곡괭이_전_티어를_지급한다()
        {
            var cheats = bootstrap.Cheats;
            var rack = bootstrap.Pickaxes;
            Assert.IsFalse(rack.HasAny, "SPEC 1장대로 맨손으로 시작해야 한다");

            bool handled = cheats.HandleKey(Key.F7);
            yield return null;

            Debug.Log($"[검증] F7 곡괭이 전 티어 지급\n" +
                      $"        나무={rack.Owns(PickaxeTier.Wood)} / 철={rack.Owns(PickaxeTier.Iron)} " +
                      $"/ 강철={rack.Owns(PickaxeTier.Steel)}\n" +
                      $"        {rack}, 미너 보유={bootstrap.Miner.HasPickaxe}");

            Assert.IsTrue(handled, "HandleKey(F7) 가 처리되지 않았다");
            Assert.IsTrue(rack.Owns(PickaxeTier.Wood), "나무 곡괭이가 지급되지 않았다");
            Assert.IsTrue(rack.Owns(PickaxeTier.Iron), "철 곡괭이가 지급되지 않았다");
            Assert.IsTrue(rack.Owns(PickaxeTier.Steel), "강철 곡괭이가 지급되지 않았다");
            Assert.IsTrue(rack.HasAny, "전 티어를 줬는데 아무것도 장착되지 않았다");
        }

        // --- D. 1/2/3 = 티어 전환 ---

        [UnityTest]
        public IEnumerator 숫자키가_곡괭이_랙을_거쳐_티어를_바꾼다()
        {
            var cheats = bootstrap.Cheats;
            var rack = bootstrap.Pickaxes;

            // 통합의 핵심: 랙을 건너뛰던 PlayerMiner 쪽 1/2/3 경로는 꺼져 있어야 한다.
            // 그쪽이 켜져 있으면 상점 보유 목록과 실제 장착이 어긋난다.
            Assert.IsFalse(bootstrap.Miner.debugTierHotkeys,
                           "PlayerMiner.debugTierHotkeys 가 켜져 있다 — 랙을 건너뛰는 옛 경로가 살아 있다");

            cheats.HandleKey(Key.Digit1);
            yield return null;
            var afterKey1 = rack.Equipped;
            // 맨손에서 눌렀으므로 EquipTier 가 먼저 지급까지 해 줘야 한다 (Equip 이 아니라 Add 경로)
            Assert.IsTrue(rack.HasAny, "미보유 상태에서 1 을 눌렀는데 지급도 장착도 되지 않았다");

            cheats.HandleKey(Key.Digit2);
            yield return null;
            var afterKey2 = rack.Equipped;

            cheats.HandleKey(Key.Digit3);
            yield return null;
            var afterKey3 = rack.Equipped;

            // 이미 보유한 티어로 되돌아가는 경로(Add 가 아니라 Equip)도 확인한다
            cheats.HandleKey(Key.Digit1);
            yield return null;
            var backToKey1 = rack.Equipped;

            Debug.Log($"[검증] 1/2/3 티어 전환 (debugTierHotkeys={bootstrap.Miner.debugTierHotkeys})\n" +
                      $"        1 → {afterKey1} / 2 → {afterKey2} / 3 → {afterKey3} / 다시 1 → {backToKey1}\n" +
                      $"        {rack}, 미너 곡괭이={bootstrap.Miner.pickaxe}");

            Assert.AreEqual(PickaxeTier.Wood, afterKey1, "1 번 키가 나무를 장착하지 않았다");
            Assert.AreEqual(PickaxeTier.Iron, afterKey2, "2 번 키가 철을 장착하지 않았다");
            Assert.AreEqual(PickaxeTier.Steel, afterKey3, "3 번 키가 강철을 장착하지 않았다");
            Assert.AreEqual(PickaxeTier.Wood, backToKey1, "보유한 티어로 되돌아가지 못했다");
            Assert.AreEqual(PickaxeTier.Wood, bootstrap.Miner.pickaxe, "랙 변경이 미너에 반영되지 않았다");
        }

        // --- E. 스위치를 끄면 전부 죽는다 (이 파일의 본체) ---

        [UnityTest]
        public IEnumerator 치트를_끄면_시작소지금과_모든_단축키가_죽는다()
        {
            // debugStartMoney 에 일부러 값을 넣어 둔다. 치트가 꺼져 있으면 이 값은 무시되어야 한다.
            var b = 부트스트랩_만들기("Bootstrap_치트꺼짐", false, 5000);
            yield return null;

            var cheats = b.Cheats;
            Assert.IsTrue(cheats != null, "치트가 꺼져 있어도 DebugCheats 컴포넌트 자체는 만들어져야 한다");

            Debug.Log($"[검증] debugCheats=false, debugStartMoney=5000 으로 부팅\n" +
                      $"        {b.Finances}, cheatsEnabled={cheats.cheatsEnabled}");

            Assert.AreEqual(0, b.Finances.Money, "치트가 꺼졌는데 debugStartMoney 가 먹혔다");
            Assert.AreEqual(Finances.StartingDebt, b.Finances.Debt, "부채는 그대로 10,000 이어야 한다");
            Assert.IsFalse(cheats.cheatsEnabled, "부트스트랩의 debugCheats 가 치트에 전달되지 않았다");

            // F5 — 돈
            bool f5 = cheats.HandleKey(Key.F5);
            yield return null;
            Debug.Log($"[검증] 치트 꺼짐 / F5 → 반환={f5}, {b.Finances}");
            Assert.IsFalse(f5, "치트가 꺼졌는데 HandleKey(F5) 가 true 를 돌려줬다");
            Assert.AreEqual(0, b.Finances.Money, "치트가 꺼졌는데 F5 로 돈이 들어왔다");

            // F6 — 인벤
            bool f6 = cheats.HandleKey(Key.F6);
            yield return null;
            Debug.Log($"[검증] 치트 꺼짐 / F6 → 반환={f6}, 인벤 {b.Inventory.TotalCount()}개 " +
                      $"{b.Inventory.UsedSlots()}칸");
            Assert.IsFalse(f6, "치트가 꺼졌는데 HandleKey(F6) 가 true 를 돌려줬다");
            Assert.AreEqual(0, b.Inventory.TotalCount(), "치트가 꺼졌는데 인벤이 채워졌다");
            Assert.AreEqual(0, b.Inventory.UsedSlots(), "치트가 꺼졌는데 인벤 칸이 찼다");

            // F7 — 곡괭이 전 티어
            bool f7 = cheats.HandleKey(Key.F7);
            yield return null;
            Debug.Log($"[검증] 치트 꺼짐 / F7 → 반환={f7}, {b.Pickaxes}");
            Assert.IsFalse(f7, "치트가 꺼졌는데 HandleKey(F7) 가 true 를 돌려줬다");
            Assert.IsFalse(b.Pickaxes.HasAny, "치트가 꺼졌는데 곡괭이가 지급됐다");
            Assert.AreEqual(1, b.World.EntranceStage, "치트가 꺼졌는데 F7 로 광산 입구가 넓어졌다");

            // 2 — 티어 전환
            bool digit2 = cheats.HandleKey(Key.Digit2);
            yield return null;
            Debug.Log($"[검증] 치트 꺼짐 / 2 → 반환={digit2}, {b.Pickaxes}, " +
                      $"미너 보유={b.Miner.HasPickaxe}");
            Assert.IsFalse(digit2, "치트가 꺼졌는데 HandleKey(Digit2) 가 true 를 돌려줬다");
            Assert.IsFalse(b.Pickaxes.HasAny, "치트가 꺼졌는데 2 번 키로 곡괭이가 생겼다");
            Assert.IsFalse(b.Miner.HasPickaxe, "치트가 꺼졌는데 미너가 곡괭이를 들고 있다");
        }

        // --- F. 켜져 있을 때의 시작 소지금 ---

        [UnityTest]
        public IEnumerator 치트가_켜져_있으면_debugStartMoney_로_시작한다()
        {
            var b = 부트스트랩_만들기("Bootstrap_시작소지금", true, 7500);
            yield return null;

            Debug.Log($"[검증] debugCheats=true, debugStartMoney=7500 으로 부팅\n" +
                      $"        {b.Finances}, cheatsEnabled={b.Cheats.cheatsEnabled}");

            Assert.AreEqual(7500, b.Finances.Money, "debugStartMoney 가 시작 소지금에 반영되지 않았다");
            Assert.AreEqual(Finances.StartingDebt, b.Finances.Debt,
                            "시작 소지금을 줬다고 부채까지 바뀌면 안 된다");
            Assert.IsTrue(b.Cheats.cheatsEnabled);
        }

        // --- G. 기본값 ---

        [UnityTest]
        public IEnumerator 기본_시작소지금은_0_이다()
        {
            // debugStartMoney 는 반드시 0 이어야 한다. 실수로 값을 넣은 채 커밋하면
            // 밸런스 테스트가 전부 거짓말이 된다.
            //
            // 반대로 debugCheats 는 기본 true 로 둔다 (사용자 요구사항). 개발 중 편의가 목적이고,
            // 출시 전에 딱 이 스위치 하나만 끄면 시작 소지금과 F5/F6/F7/1/2/3 이 전부 죽는다.
            // 그게 죽는지는 위 E 테스트가 지킨다.
            yield return null;

            Debug.Log($"[검증] 기본값 — debugStartMoney={bootstrap.debugStartMoney}, " +
                      $"debugCheats={bootstrap.debugCheats}\n" +
                      $"        단축키 {bootstrap.Cheats.addMoneyKey}/{bootstrap.Cheats.fillInventoryKey}" +
                      $"/{bootstrap.Cheats.grantPickaxesKey}, 1회 지급 {bootstrap.Cheats.moneyPerPress:N0}\n" +
                      $"        {bootstrap.Finances}");

            Assert.AreEqual(0, bootstrap.debugStartMoney,
                            "debugStartMoney 기본값이 0 이 아니다 — 0 이 아닌 값이 커밋됐다");
            Assert.AreEqual(0, bootstrap.Finances.Money, "기본 설정에서 소지금 0 으로 시작해야 한다");
            Assert.AreEqual(Key.F5, bootstrap.Cheats.addMoneyKey);
            Assert.AreEqual(Key.F6, bootstrap.Cheats.fillInventoryKey);
            Assert.AreEqual(Key.F7, bootstrap.Cheats.grantPickaxesKey);
        }

        // --- H. F8 = 설치물 + 평탄화 도구 (B-2) ---

        [UnityTest]
        public IEnumerator F8_치트는_평탄화_도구를_한_개만_주고_두_번_눌러도_더_주지_않는다()
        {
            var cheats = bootstrap.Cheats;
            var inv = bootstrap.Inventory;
            Assert.AreEqual(0, inv.TotalCount(ItemType.Flattener), "시작 인벤에 도구가 있다");
            yield return null;

            Assert.IsTrue(cheats.HandleKey(Key.F8));
            int afterFirst = inv.TotalCount(ItemType.Flattener);
            Assert.IsTrue(cheats.HandleKey(Key.F8));
            int afterSecond = inv.TotalCount(ItemType.Flattener);
            int boxes = inv.TotalCount(ItemType.StorageBox);

            Debug.Log($"[검증] F8 평탄화 도구 지급: 1회 {afterFirst}개 / 2회 {afterSecond}개 (소모하지 않는 단품이라 더 안 준다), 상자 {boxes}개(5개씩 두 번)");
            Assert.AreEqual(1, afterFirst, "F8 이 평탄화 도구를 안 줬다");
            Assert.AreEqual(1, afterSecond, "도구는 단품인데 F8 을 두 번 누르니 더 들어왔다");
            Assert.AreEqual(cheats.machinesPerPress * 2, boxes, "상자 같은 설치물은 누를 때마다 는다");
        }

        [UnityTest]
        public IEnumerator F8_치트는_차량_세_대를_한_대씩만_주고_두_번_눌러도_중복_지급이_없다()
        {
            var cheats = bootstrap.Cheats;
            var inv = bootstrap.Inventory;
            var vehicleItems = new[] { ItemType.Atv, ItemType.SmallTruck, ItemType.LargeTruck };
            foreach (var item in vehicleItems) Assert.AreEqual(0, inv.TotalCount(item), $"시작 인벤에 {item} 이 있다");
            yield return null;

            Assert.IsTrue(cheats.HandleKey(Key.F8));
            var afterFirst = new int[3];
            for (int i = 0; i < 3; i++) afterFirst[i] = inv.TotalCount(vehicleItems[i]);
            Assert.IsTrue(cheats.HandleKey(Key.F8));
            var afterSecond = new int[3];
            for (int i = 0; i < 3; i++) afterSecond[i] = inv.TotalCount(vehicleItems[i]);

            Debug.Log($"[검증] F8 차량 지급: ATV/소형/대형 1회 {afterFirst[0]}/{afterFirst[1]}/{afterFirst[2]} · 2회 {afterSecond[0]}/{afterSecond[1]}/{afterSecond[2]} (종류당 한 대뿐이라 더 안 준다)");
            CollectionAssert.AreEqual(new[] { 1, 1, 1 }, afterFirst, "F8 이 차량 세 대를 한 대씩 주지 않았다");
            CollectionAssert.AreEqual(new[] { 1, 1, 1 }, afterSecond, "차량은 종류당 한 대뿐인데 F8 을 두 번 누르니 더 들어왔다");

            // 일부만 가진 상태에서 누르면 없는 종류만 채운다.
            inv.Remove(ItemType.SmallTruck, 1);
            Assert.IsTrue(cheats.HandleKey(Key.F8));
            Assert.AreEqual(1, inv.TotalCount(ItemType.Atv), "가진 ATV 가 더 불어났다");
            Assert.AreEqual(1, inv.TotalCount(ItemType.SmallTruck), "없어진 소형 트럭을 F8 이 다시 안 줬다");
            Assert.AreEqual(1, inv.TotalCount(ItemType.LargeTruck), "가진 대형 트럭이 더 불어났다");
        }

        // --- I. F7 = 곡괭이 + 광산 입구 3단계 직행 (입구 확장) ---

        /// <summary>문 단면 중심(z=31.5)에서 좌우로 쏴서 잰 폭. 문이 없으면 NaN.</summary>
        float DoorWidthAt(float x, float y)
        {
            var origin = new Vector3(x, y, EntranceStages.CenterZ);
            if (!VoxelRaycast.Raycast(bootstrap.World, origin, Vector3.back, 6f, out var lo)) return float.NaN;
            if (!VoxelRaycast.Raycast(bootstrap.World, origin, Vector3.forward, 6f, out var hi)) return float.NaN;
            return hi.Point.z - lo.Point.z;
        }

        [UnityTest]
        public IEnumerator F7_키가_입구를_돈과_순서_없이_3단계까지_파고_두_번_눌러도_안전하다()
        {
            var cheats = bootstrap.Cheats;
            var world = bootstrap.World;
            Assert.AreEqual(0, bootstrap.Finances.Money, "무대: 돈이 없어도 팔 수 있어야 한다");
            Assert.AreEqual(1, world.EntranceStage);
            yield return null;

            Assert.IsTrue(cheats.HandleKey(Key.F7));
            world.FlushDirtyChunks();
            float width = DoorWidthAt(16.5f, -3.5f);
            Debug.Log($"[검증] F7 입구 직행: 단계 {world.EntranceStage}, 소지금 {bootstrap.Finances.Money} (그대로), 문 폭 {width:0.00} (설계 {EntranceStages.DoorWidth(3):0.0})");
            Assert.AreEqual(3, world.EntranceStage, "F7 이 입구를 3단계로 안 팠다");
            Assert.AreEqual(0, bootstrap.Finances.Money, "치트가 돈을 가져갔다");
            Assert.AreEqual(EntranceStages.DoorWidth(3), width, 0.04f, "3단계 문 폭이 아니다");
            Assert.IsTrue(bootstrap.Pickaxes.Owns(PickaxeTier.Drill), "곡괭이 지급이 사라졌다");

            // 두 번 눌러도 지형이 안 바뀐다
            var density = (ushort[])world.Field.Density.Clone();
            int revision = world.Revision;
            Assert.IsTrue(cheats.HandleKey(Key.F7));
            Assert.AreEqual(3, world.EntranceStage);
            Assert.AreEqual(revision, world.Revision, "이미 3단계인데 F7 이 지형을 또 건드렸다");
            CollectionAssert.AreEqual(density, world.Field.Density);
        }

        [UnityTest]
        public IEnumerator F7_입구_직행은_설치물이_막으면_파지_않고_사유를_로그로_남긴다()
        {
            var world = bootstrap.World;
            var yard = bootstrap.Yard;
            // 문 위 칸의 상자 (지지 칸이 문 맨 윗 표본 행에 걸린다)
            var above = new Vector3Int(16, -2, (int)SurfaceWorld.LaneZ);
            CellStage.Room(world, above, new Vector3Int(1, 2, 1));
            world.FlushDirtyChunks();
            bootstrap.Inventory.Add(ItemType.StorageBox, 1);
            Assert.IsNotNull(yard.InstallBox(above), "무대: 문 위 상자");
            var density = (ushort[])world.Field.Density.Clone();
            int revision = world.Revision;
            yield return null;

            LogAssert.Expect(LogType.Log, new System.Text.RegularExpressions.Regex(@"\[치트\] 광산 입구를 3단계로 넓히지 못했다 — 상자가 있어서 입구를 넓힐 수 없다 \(칸 16, -2, 31\)"));
            Assert.IsTrue(bootstrap.Cheats.HandleKey(Key.F7));

            Assert.AreEqual(1, world.EntranceStage, "설치물이 막는데 F7 이 입구를 팠다");
            Assert.AreEqual(revision, world.Revision);
            CollectionAssert.AreEqual(density, world.Field.Density, "거부했는데 지형이 바뀌었다");
            Assert.IsTrue(bootstrap.Pickaxes.Owns(PickaxeTier.Drill), "입구가 거부돼도 곡괭이는 지급돼야 한다");
        }

    }
}
