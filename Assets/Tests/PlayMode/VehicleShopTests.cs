using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.UI;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ProjectMine.Tests
{
    /// <summary>
    /// **차량(3단계 ATV + 4단계 소형·대형 트럭)의 아이템·상점·핫바·판매 합산·F8 치트** — 진짜 <see cref="GameBootstrap"/> 위에서. 앞쪽 시험은 3단계에서 ATV 로 만든 것이고,
    /// "트럭" 이 이름에 든 시험이 4단계에서 소형·대형 트럭으로 같은 일을 되풀이한다 ([Values] 로 두 종류를 다 돈다).
    ///  - 구매: 실제 클릭으로 돈이 줄고(2,500 / 6,000 / 12,000) 인벤 한 칸에 들어오고 "보유 중" 이 된다 / 설치돼 있어도 "보유 중" / 70% 재판매(1,750 / 4,200 / 8,400)는 인벤에 든 것만
    ///  - 판매 합산: 상점 문에서 8m 안(차량 **발 위치** 수평거리)에 선 차량의 광석만 인벤과 합쳐 팔린다 — 세 대가 동시에 서 있어도 각자의 인벤(15 / 50 / 100칸)이 합산에 든다
    ///  - 상점 UI: 행 문구가 칸 폭 안에 들고("15칸 · 폭 1.6m" / "50칸 · 폭 2.5m" / "100칸 · 폭 2.5m"), 차량 3행이 들어와도 패널(1080 천장) 안이며 세 행의 구매·판매 버튼에 레이캐스트가 닿는다
    ///  - 핫바: 차량 칸을 고르면 차량 설치물로 읽히고(상자로 새지 않는다) 설치가 그 칸에서 아이템을 쓴다
    ///  - F8 치트: 세 대를 종류마다 한 대씩만 주고, 인벤에 있거나 설치돼 있으면 그 종류는 더 주지 않는다
    /// 세이브 왕복은 VehicleSaveTests. 시간은 60fps 고정, Update 는 끄고 Step 을 직접 부른다.
    /// </summary>
    public class VehicleShopTests
    {
        const float Dt = 1f / 60f;
        const VehicleKind K = VehicleKind.Atv;

        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        Shop Shop => bootstrap.Shop;
        ShopView View => bootstrap.ShopView;
        Inventory Inv => bootstrap.Inventory;
        VehicleYard Garage => bootstrap.Vehicles;
        Vehicle Atv => Garage.Get(K);
        static ShopGood AtvGood => new ShopGood(ShopGoodKind.Vehicle, (int)K);

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = Dt;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            bootstrap.PlayerController.enabled = false;
            bootstrap.Miner.enabled = false;
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
            bootstrap.Yard.enabled = false;
            bootstrap.Vehicles.enabled = false;   // Step 을 직접 부른다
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

        static void Click(Button button) =>
            ExecuteEvents.Execute(button.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);

        void Steps(int frames)
        {
            for (int i = 0; i < frames; i++) Garage.Step(Dt);
        }

        /// <summary>지상 평지(x &lt; 0)의 이 점에 ATV 를 놓는다 (인벤에서 아이템 한 개를 쓴다). 지면에 앉힌 뒤 돌려준다.</summary>
        Vehicle PlaceAtv(Vector3 point, float yaw = 90f, int fromSlot = -1)
        {
            Assert.IsTrue(Garage.CanInstall(K, point, yaw, out string why), $"무대: ATV 를 놓을 수 있어야 한다 — {why}");
            Assert.IsTrue(Garage.Install(K, point, yaw, fromSlot), "무대: ATV 설치");
            Steps(30);
            return Atv;
        }

        static ShopGood GoodOf(VehicleKind kind) => new ShopGood(ShopGoodKind.Vehicle, (int)kind);

        /// <summary>종류 → 기대 값. 가격은 임시값(PriceTable), 칸 수는 VehicleSpec 표 — 시험이 코드의 상수를 되읽어 우연히 맞는 일이 없게 숫자를 여기 따로 적는다.</summary>
        static (int price, int resale, int slots, string rowSlots, string name) Expect(VehicleKind kind)
        {
            switch (kind)
            {
                case VehicleKind.SmallTruck: return (6000, 4200, 50, "50칸", "소형 트럭");
                case VehicleKind.LargeTruck: return (12000, 8400, 100, "100칸", "대형 트럭");
                default: return (2500, 1750, 15, "15칸", "ATV");
            }
        }

        /// <summary>이 종류의 차량을 지상 평지의 이 점에 놓는다 (인벤에 아이템이 없으면 먼저 한 개 넣는다). 지면에 앉힌 뒤 돌려준다.</summary>
        Vehicle PlaceVehicle(VehicleKind kind, Vector3 point, float yaw = 90f, int fromSlot = -1)
        {
            var item = ItemDatabase.ItemOf(kind);
            if (Inv.TotalCount(item) == 0) Inv.Add(item, 1);
            Assert.IsTrue(Garage.CanInstall(kind, point, yaw, out string why), $"무대: {VehicleSpec.DisplayName(kind)} 를 놓을 수 있어야 한다 — {why}");
            Assert.IsTrue(Garage.Install(kind, point, yaw, fromSlot), $"무대: {VehicleSpec.DisplayName(kind)} 설치");
            Steps(30);
            return Garage.Get(kind);
        }

        /// <summary>단추 중심이 화면에서 맨 위로 잡히는가 (실제 EventSystem 레이캐스트).</summary>
        static bool RaycastHits(Button button, out int hitCount, out string top)
        {
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(null, button.transform.position);
            var data = new PointerEventData(EventSystem.current) { position = screen };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(data, hits);
            hitCount = hits.Count;
            top = hits.Count > 0 ? hits[0].gameObject.name : "(없음)";
            return hits.Count > 0
                   && (hits[0].gameObject == button.gameObject || hits[0].gameObject.transform.IsChildOf(button.transform));
        }

        // ═══ 구매 · 재판매 ═══

        [UnityTest]
        public IEnumerator 상점에서_ATV_를_클릭으로_사면_돈이_줄고_인벤_한_칸에_들어오고_보유_중이_된다()
        {
            bootstrap.Finances.Earn(10000);
            View.Open();
            yield return null;

            string rowBefore = View.RowTextOf(AtvGood);
            Assert.IsTrue(View.BuyButtonOf(AtvGood).interactable, "돈이 있고 자리가 있으면 살 수 있다");
            Assert.IsFalse(View.SellButtonOf(AtvGood).interactable, "없는 건 못 판다");
            Assert.AreEqual(0, Shop.OwnedCount(AtvGood));

            int slotsBefore = Inv.UsedSlots();
            int moneyBefore = bootstrap.Finances.Money;
            Click(View.BuyButtonOf(AtvGood));
            yield return null;

            string rowAfter = View.RowTextOf(AtvGood);
            Debug.Log($"[검증] ATV 구매 — 소지금 {moneyBefore:N0} → {bootstrap.Finances.Money:N0}, 인벤 칸 {slotsBefore} → {Inv.UsedSlots()}, ATV {Inv.TotalCount(ItemType.Atv)}개\n" +
                      $"        행(전) {rowBefore}\n        행(후) {rowAfter}");
            Assert.AreEqual(moneyBefore - 2500, bootstrap.Finances.Money, "ATV 2,500 이 정확히 빠져야 한다");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Atv));
            Assert.AreEqual(slotsBefore + 1, Inv.UsedSlots(), "인벤 한 칸");
            Assert.AreEqual(1, Shop.OwnedCount(AtvGood));
            Assert.AreEqual("보유 중", Shop.BuyBlockReason(AtvGood));
            Assert.IsFalse(View.BuyButtonOf(AtvGood).interactable, "보유 중이면 구매 버튼이 죽는다");
            Assert.IsTrue(View.SellButtonOf(AtvGood).interactable, "인벤에 든 것은 팔 수 있다");
            StringAssert.Contains("미보유", rowBefore);
            StringAssert.Contains("보유", rowAfter);
            StringAssert.DoesNotContain("미보유", rowAfter);

            // 두 번째 클릭은 아무 일도 없다 (한 대뿐).
            int moneyOnce = bootstrap.Finances.Money;
            Click(View.BuyButtonOf(AtvGood));
            yield return null;
            Assert.AreEqual(moneyOnce, bootstrap.Finances.Money, "두 대째 구매로 돈이 빠졌다");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Atv));
        }

        [UnityTest]
        public IEnumerator 설치돼_있어도_보유_중이라_못_사고_70퍼센트_재판매는_인벤에_든_것만_된다()
        {
            bootstrap.Finances.Earn(20000);
            View.Open();
            Assert.AreEqual(1, Shop.Buy(AtvGood, 1));
            var v = PlaceAtv(new Vector3(-40f, 0f, 40f));
            v.Inventory.Add(ItemType.CopperOre, 30);
            View.Refresh();
            yield return null;

            Assert.AreEqual(0, Inv.TotalCount(ItemType.Atv), "설치하면 인벤에서 아이템이 빠진다");
            Assert.IsTrue(Garage.IsPlaced(K));
            Assert.AreEqual(1, Shop.OwnedCount(AtvGood), "설치된 ATV 도 보유 1 이다 (인벤 0 + 설치 1)");
            Assert.AreEqual("보유 중", Shop.BuyBlockReason(AtvGood), "설치돼 있어도 \"보유 중\" — 두 번째 ATV 를 사면 한 대뿐 규칙이 깨진다");
            Assert.IsFalse(Shop.CanBuy(AtvGood));
            Assert.IsFalse(View.BuyButtonOf(AtvGood).interactable);
            Assert.AreEqual(0, Shop.Buy(AtvGood, 1));

            // 설치된 차는 못 판다 — 땅에 놓인 물건이 소리 없이 사라지면 안 된다.
            Assert.IsFalse(Shop.CanSell(AtvGood));
            Assert.IsFalse(View.SellButtonOf(AtvGood).interactable, "설치된 ATV 의 판매 버튼이 살아 있다");
            int moneyPlaced = bootstrap.Finances.Money;
            Assert.AreEqual(0, Shop.Sell(AtvGood));
            Assert.AreEqual(moneyPlaced, bootstrap.Finances.Money);
            Assert.IsTrue(Garage.IsPlaced(K), "판매가 설치된 차를 건드렸다");
            Assert.AreEqual(30, v.Inventory.TotalCount(ItemType.CopperOre));

            // 철거(X)로 걷으면 아이템 + 내용물이 인벤으로 온다 — 이제 팔 수 있고, 판매는 구매가의 70%다.
            Assert.IsTrue(Garage.Remove(K));
            View.Refresh();
            yield return null;
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Atv));
            Assert.AreEqual(30, Inv.TotalCount(ItemType.CopperOre), "안에 든 것이 인벤으로 돌아왔다");
            Assert.IsTrue(Shop.CanSell(AtvGood));
            Assert.IsTrue(View.SellButtonOf(AtvGood).interactable);

            int before = bootstrap.Finances.Money;
            Click(View.SellButtonOf(AtvGood));
            yield return null;
            int refund = bootstrap.Finances.Money - before;
            Debug.Log($"[검증] ATV 재판매 — 환급 {refund:N0} (기대 {Mathf.FloorToInt(PriceTable.AtvPrice * PriceTable.EquipmentResaleRate):N0} = 2,500 의 70%), 인벤 ATV {Inv.TotalCount(ItemType.Atv)}개");
            Assert.AreEqual(1750, refund, "구매가 2,500 의 70%");
            Assert.AreEqual(AtvGood.Resale, refund);
            Assert.AreEqual(0, Inv.TotalCount(ItemType.Atv));
            Assert.AreEqual(0, Shop.OwnedCount(AtvGood));
            Assert.IsTrue(Shop.CanBuy(AtvGood), "팔고 나면 다시 살 수 있다");
        }

        // ═══ 판매 합산 ═══

        [UnityTest]
        public IEnumerator 판매_합산은_상점_문에서_8m_안_차량_발_위치_기준으로만_차량_인벤의_광석을_합친다()
        {
            var door = bootstrap.Surface.ShopDoor;
            Assert.AreEqual(8f, bootstrap.cartShopRange, "수레와 같은 8m 를 쓴다");
            Inv.Add(ItemType.Atv, 1);

            // 7m 안: 문에서 동쪽(광산 쪽)으로 7m. ATV 발자국 반지름은 0.85 — 가장자리 기준이면 6.15m, 발 기준이면 7.0m.
            var v = PlaceAtv(new Vector3(door.x + 7f, 0f, door.z));
            v.Inventory.Add(ItemType.CopperOre, 30);
            v.Inventory.Add(ItemType.IronOre, 4);
            Inv.Add(ItemType.CopperOre, 10);
            yield return null;

            int copper = PriceTable.SellPrice(ItemType.CopperOre), iron = PriceTable.SellPrice(ItemType.IronOre);
            int inRange = Shop.CountAvailable(ItemType.CopperOre);
            View.Open();
            View.Refresh();
            string rowIn = View.SellRowText(ItemType.CopperOre);

            // 경계 안쪽 7.9m: 아직 안.
            v.Seat(new Vector3(door.x + 7.9f, 0.04f, door.z), 90f);
            Steps(10);
            int edgeIn = Shop.CountAvailable(ItemType.CopperOre);

            // 8.5m: 발은 8m 밖이지만 차체 가장자리(0.85)는 7.65m 라 가장자리 기준이면 안으로 셌을 자리다 — 발 기준이므로 밖이다.
            v.Seat(new Vector3(door.x + 8.5f, 0.04f, door.z), 90f);
            Steps(10);
            int outRange = Shop.CountAvailable(ItemType.CopperOre);
            Assert.Less(v.EdgeDistance(new Vector3(door.x, 0f, door.z)), 8f, "무대: 가장자리 기준으로는 8m 안이어야 이 시험이 의미가 있다");
            View.Refresh();
            string rowOut = View.SellRowText(ItemType.CopperOre);

            // 다시 안으로 들여 한꺼번에 판다.
            v.Seat(new Vector3(door.x + 5f, 0.04f, door.z), 90f);
            Steps(10);
            int before = bootstrap.Finances.Money;
            int payout = Shop.SellEverything();
            int expected = (10 + 30) * copper + 4 * iron;

            Debug.Log($"[검증] 판매 합산 (차량 인벤) — 구리 개수: 7.0m {inRange} / 7.9m {edgeIn} / 8.5m(가장자리 기준이면 안) {outRange}\n" +
                      $"        행 7.0m: {rowIn}\n        행 8.5m: {rowOut}\n" +
                      $"        일괄 판매 {payout:N0} (기대 {expected:N0}), 소지금 {before:N0} → {bootstrap.Finances.Money:N0}, " +
                      $"남은: 인벤 {Inv.TotalCount(ItemType.CopperOre) + Inv.TotalCount(ItemType.IronOre)} / 차량 {v.Inventory.TotalCount()}");
            Assert.AreEqual(40, inRange, "8m 안 차량 인벤이 합산에 안 들어갔다");
            Assert.AreEqual(40, edgeIn);
            Assert.AreEqual(10, outRange, "8m 밖(발 기준) 차량의 광석이 합산에 들어갔다");
            StringAssert.Contains("40개", rowIn);
            StringAssert.Contains("10개", rowOut);
            Assert.AreEqual(expected, payout, "판매 금액이 안 맞다");
            Assert.AreEqual(before + expected, bootstrap.Finances.Money);
            Assert.AreEqual(0, v.Inventory.TotalCount(), "차량 인벤이 안 비었다");
            Assert.AreEqual(0, Inv.TotalCount(ItemType.CopperOre) + Inv.TotalCount(ItemType.IronOre));
        }

        [UnityTest]
        public IEnumerator 판매_합산은_플레이어_인벤부터_비우고_밖에_선_차량의_것은_그대로_둔다()
        {
            var door = bootstrap.Surface.ShopDoor;
            Inv.Add(ItemType.Atv, 1);
            var v = PlaceAtv(new Vector3(door.x + 6f, 0f, door.z));
            v.Inventory.Add(ItemType.GoldOre, 5);
            Inv.Add(ItemType.GoldOre, 3);
            yield return null;

            // 한 개만 파는 경로(SellOne) — 내 인벤에 있으면 그쪽에서 뺀다.
            int gold = PriceTable.SellPrice(ItemType.GoldOre);
            Assert.AreEqual(gold, Shop.SellOne(ItemType.GoldOre));
            Assert.AreEqual(2, Inv.TotalCount(ItemType.GoldOre), "내 인벤부터 빼야 한다");
            Assert.AreEqual(5, v.Inventory.TotalCount(ItemType.GoldOre));

            // 전부 판다 — 내 것 2 + 차량 5.
            Assert.AreEqual(7 * gold, Shop.SellAll(ItemType.GoldOre));
            Assert.AreEqual(0, Inv.TotalCount(ItemType.GoldOre) + v.Inventory.TotalCount(ItemType.GoldOre));

            // 멀리 세운 차량의 것은 안 팔린다.
            v.Seat(new Vector3(door.x + 20f, 0.04f, door.z), 90f);
            Steps(10);
            v.Inventory.Add(ItemType.GoldOre, 9);
            Assert.AreEqual(0, Shop.CountAvailable(ItemType.GoldOre));
            Assert.AreEqual(0, Shop.SellAll(ItemType.GoldOre));
            Assert.AreEqual(9, v.Inventory.TotalCount(ItemType.GoldOre), "멀리 있는 차량의 광석이 팔렸다");
        }

        // ═══ 상점 UI ═══

        [UnityTest]
        public IEnumerator ATV_행_문구는_칸_폭_안에_들고_차량_구획이_늘어도_패널은_1080_천장_안이다()
        {
            View.Open();
            View.Refresh();
            yield return null;

            string row = View.RowTextOf(AtvGood);
            Debug.Log($"[검증] ATV 행: \"{row}\"");
            StringAssert.Contains("ATV", row);
            StringAssert.Contains("2,500", row);
            StringAssert.Contains("15칸", row);
            StringAssert.Contains("폭 1.6m", row);
            StringAssert.Contains("미보유", row);

            var sb = new StringBuilder("[검증] 상점 행 폭 (차량 포함 전 항목)" + System.Environment.NewLine);
            float tightest = float.MaxValue;
            foreach (var good in ShopCatalog.All)
            {
                Text label = View.GoodLabelOf(good);
                Assert.IsNotNull(label, $"{good.Id} 행이 없다");
                float box = ((RectTransform)label.transform).rect.width;
                tightest = Mathf.Min(tightest, box - label.preferredWidth);
                Assert.LessOrEqual(label.preferredWidth, box, $"\"{label.text}\" 가 칸 폭을 넘어 구매 버튼 밑으로 흘러 들어간다");
            }
            Text atvLabel = View.GoodLabelOf(AtvGood);
            sb.AppendLine($"        ATV 행 글자폭 {atvLabel.preferredWidth:0.0} / 칸 폭 {((RectTransform)atvLabel.transform).rect.width:0} , 전 항목 중 가장 빠듯한 여유 {tightest:0.0}px");
            Debug.Log(sb.ToString());

            // 패널 높이: 차량 구획(제목 28 + 간격 4 + ATV 1행)이 새로 생겨 RowHeight 27 -> 24 로 줄였다 (ShopView 주석).
            Debug.Log($"[검증] 상점 패널 — 오른쪽 열 {View.ContentHeight:0}px / 왼쪽 열 {View.LeftContentHeight:0}px / 패널 {View.PanelHeightValue:0}px / 기준 세로 {UiFactory.ReferenceHeight:0}px, 카탈로그 {ShopCatalog.All.Length}개");
            Assert.LessOrEqual(View.PanelHeightValue, UiFactory.ReferenceHeight, "패널이 기준 해상도 세로(1080)를 넘는다");
            Assert.LessOrEqual(View.ContentHeight, View.PanelHeightValue, "오른쪽 열이 패널 밖으로 넘친다");
            Assert.LessOrEqual(View.LeftContentHeight, View.PanelHeightValue, "왼쪽 열이 패널 밖으로 넘친다");
            // (3단계 판은 여기서 "ContentHeight + 2 x 24 <= 패널" 로 4단계 트럭 2행(행 24px)이 들어갈 자리를 **예약**해 뒀다. 4단계가 그 2행을 실제로 넣었으니
            //  예약 단언은 "ContentHeight <= 패널" (위, 이미 있다) 로 바뀌었다 — 트럭 2행이 든 지금 오른쪽 열은 ATV 만일 때의 1012 + 2 x 24 = 1060 으로 패널을 정확히 채운다.)
            Assert.AreEqual(VehicleSpec.KindCount, ShopCatalog.Of(ShopGoodKind.Vehicle).Count(), "차량 구획이 세 행이어야 한다");
        }

        [UnityTest]
        public IEnumerator ATV_구매_판매_버튼에_레이캐스트가_닿는다()
        {
            Assert.IsTrue(EventSystem.current != null, "씬에 EventSystem 이 없다");
            View.Open();
            yield return null;
            yield return null;

            var buy = View.BuyButtonOf(AtvGood);
            var sell = View.SellButtonOf(AtvGood);
            Assert.IsTrue(RaycastHits(buy, out int buyHits, out string buyTop), $"ATV 구매 버튼에 레이캐스트가 안 닿는다 — 맨 위 {buyTop} ({buyHits}건)");
            Assert.IsTrue(RaycastHits(sell, out int sellHits, out string sellTop), $"ATV 판매 버튼에 레이캐스트가 안 닿는다 — 맨 위 {sellTop} ({sellHits}건)");
            Debug.Log($"[검증] ATV 버튼 레이캐스트 — 구매 맨 위 {buyTop}({buyHits}건), 판매 맨 위 {sellTop}({sellHits}건)");

            // 차량 구획 아래에는 아무것도 없다 — 마지막 구획이라 다른 행의 버튼을 가리지도 않는다. 그리고 바로 위 레일 구획 마지막 행(적재장)과 겹치지 않는다.
            var loader = new ShopGood(ShopGoodKind.Dock, (int)DockMode.Load);
            Assert.IsTrue(RaycastHits(View.BuyButtonOf(loader), out _, out string loaderTop), $"레일 구획 마지막 행(적재장)이 가려졌다 — {loaderTop}");
        }

        // ═══ 핫바 · 설치 연결 ═══

        [UnityTest]
        public IEnumerator 핫바에서_ATV_칸을_고르면_차량_설치물로_읽히고_설치가_그_칸에서_아이템을_쓴다()
        {
            Inv.Add(ItemType.Atv, 1);
            Assert.AreEqual(ItemType.Atv, Inv.GetSlot(0).Type, "빈 인벤이라 핫바 첫 칸으로 들어간다");
            bootstrap.Hotbar.Select(0);   // 이미 0 번이면 무동작(false)일 수 있다 — 결과가 아니라 상태를 본다
            Assert.AreEqual(0, bootstrap.Hotbar.SelectedIndex);

            Assert.IsTrue(bootstrap.Hotbar.TryGetPlaceable(out var held), "고른 칸의 ATV 가 설치물로 안 읽힌다 (Q 가 \"설치할 수 없다\")");
            Assert.AreEqual(PlaceableKind.Vehicle, held.Kind, "차량이 default(상자)로 샜다");
            Assert.AreEqual((int)K, held.Variant);
            Assert.AreEqual("ATV", held.DisplayName);
            Assert.AreEqual(1, bootstrap.Hotbar.Current.Count);

            Assert.AreEqual(ItemType.Atv, Garage.ItemOf(K), "VehicleYard.ItemOf 가 아이템 단계에서 이어졌다");
            var v = PlaceAtv(new Vector3(-40f, 0f, 40f), fromSlot: 0);
            Assert.IsTrue(v.IsPlaced);
            Assert.AreEqual(0, Inv.TotalCount(ItemType.Atv), "핫바 칸에서 아이템 한 개가 빠졌다");
            Assert.AreEqual(ItemType.Atv, Inv.GetSlot(0).Type, "핫바 칸은 종류를 남긴다 (회색 0)");
            Assert.IsTrue(bootstrap.Hotbar.TryGetPlaceable(out _), "회색 0 이어도 종류가 설치물이면 true — 안내가 \"재고 없음\" 을 말해야 한다");
            Assert.AreEqual(0, bootstrap.Hotbar.Current.Count);

            // 철거는 아이템을 같은 종류 칸(핫바 첫 칸)으로 돌려준다.
            Assert.IsTrue(Garage.Remove(K));
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Atv));
            Assert.AreEqual(1, Inv.GetSlot(0).Count, "다시 그 핫바 칸으로 돌아온다");
            yield return null;
        }

        // ═══ F8 치트 ═══

        [UnityTest]
        public IEnumerator F8_치트는_ATV_를_한_대만_주고_인벤에_있거나_설치돼_있으면_더_주지_않는다()
        {
            var cheats = bootstrap.Cheats;
            Assert.IsTrue(cheats.cheatsEnabled);
            Assert.IsNotNull(cheats.VehiclePlaced, "GameBootstrap 이 설치 여부 콜백을 이었다");

            Assert.AreEqual(0, Inv.TotalCount(ItemType.Atv), "시작 인벤은 비어 있어야 한다");
            Assert.IsTrue(cheats.HandleKey(Key.F8));
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Atv), "F8 이 ATV 를 안 줬다");
            Assert.IsTrue(cheats.HandleKey(Key.F8));
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Atv), "ATV 는 한 대뿐인데 F8 을 두 번 누르니 더 들어왔다");
            Assert.AreEqual(cheats.machinesPerPress * 2, Inv.TotalCount(ItemType.StorageBox), "다른 설치물은 누를 때마다 5개씩 (기존 동작 그대로)");

            // 땅에 설치된 ATV 도 센다 — 인벤에 0 이어도 더 주지 않는다 (상점 "보유 중" 과 같은 규칙).
            PlaceAtv(new Vector3(-40f, 0f, 40f));
            Assert.AreEqual(0, Inv.TotalCount(ItemType.Atv));
            Assert.IsTrue(cheats.HandleKey(Key.F8));
            Assert.AreEqual(0, Inv.TotalCount(ItemType.Atv), "설치된 ATV 가 있는데 F8 이 한 대 더 줬다");

            // 철거해 인벤으로 돌아오면 다시 안 준다 (이미 있다).
            Assert.IsTrue(Garage.Remove(K));
            Assert.IsTrue(cheats.HandleKey(Key.F8));
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Atv));

            // 치트를 끄면 아무것도 안 한다.
            Inv.Remove(ItemType.Atv, 1);
            cheats.cheatsEnabled = false;
            Assert.IsFalse(cheats.HandleKey(Key.F8));
            Assert.AreEqual(0, Inv.TotalCount(ItemType.Atv), "치트를 껐는데 ATV 가 들어왔다");
            Debug.Log("[검증] F8 ATV 지급 — 첫 F8 1대, 두 번째 F8 그대로(1대), 설치된 동안 F8 은 0대 유지, 철거 후 1대, 치트 끄면 0대");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 구매한_ATV_가_상점_구매_치트_세이브_이름으로_같은_아이템이다()
        {
            // 한 종류의 아이템이 상점·치트·핫바·설치에서 같은 값으로 오간다 (61).
            bootstrap.Finances.Earn(10000);
            Assert.AreEqual(1, Shop.Buy(AtvGood, 1));
            Assert.AreEqual((int)ItemType.Atv, (int)Shop.ItemOf(AtvGood));
            Assert.AreEqual(61, (int)ItemType.Atv);
            Assert.AreEqual("ATV", ItemDatabase.DisplayName(Inv.GetSlot(0).Type));
            Assert.AreEqual("ATV", AtvGood.DisplayName);
            yield return null;
        }

        // ═════════════════════════════════════════════════════════════════
        //  4단계 — 소형 트럭 · 대형 트럭 (ATV 로 증명했던 것을 실제 트럭으로 되풀이)
        // ═════════════════════════════════════════════════════════════════

        /// <summary>트럭 시험이 각자 쓰는 지상 평지 자리. 서로 겹치지 않고(발자국 반지름 1.275) 플레이어 시작 자리(-62, 31)와도 멀다.</summary>
        static Vector3 SpotOf(VehicleKind kind)
        {
            switch (kind)
            {
                case VehicleKind.SmallTruck: return new Vector3(-48f, 0f, 40.5f);
                case VehicleKind.LargeTruck: return new Vector3(-56f, 0f, 40.5f);
                default: return new Vector3(-40f, 0f, 40.5f);
            }
        }

        // ── 구매 · 재판매 ──

        [UnityTest]
        public IEnumerator 상점에서_트럭을_클릭으로_사면_돈이_줄고_인벤_한_칸에_들어오고_보유_중이_된다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            var good = GoodOf(kind);
            var (price, _, _, rowSlots, name) = Expect(kind);
            var item = ItemDatabase.ItemOf(kind);
            bootstrap.Finances.Earn(20000);
            View.Open();
            yield return null;

            string rowBefore = View.RowTextOf(good);
            Assert.IsTrue(View.BuyButtonOf(good).interactable, "돈이 있고 자리가 있으면 살 수 있다");
            Assert.IsFalse(View.SellButtonOf(good).interactable, "없는 건 못 판다");
            Assert.AreEqual(0, Shop.OwnedCount(good));

            int slotsBefore = Inv.UsedSlots();
            int moneyBefore = bootstrap.Finances.Money;
            Click(View.BuyButtonOf(good));
            yield return null;

            string rowAfter = View.RowTextOf(good);
            Debug.Log($"[검증] {name} 구매 — 소지금 {moneyBefore:N0} → {bootstrap.Finances.Money:N0}, 인벤 칸 {slotsBefore} → {Inv.UsedSlots()}, {name} {Inv.TotalCount(item)}개\n" +
                      $"        행(전) {rowBefore}\n        행(후) {rowAfter}");
            Assert.AreEqual(moneyBefore - price, bootstrap.Finances.Money, $"{name} {price:N0} 이 정확히 빠져야 한다");
            Assert.AreEqual(1, Inv.TotalCount(item));
            Assert.AreEqual(slotsBefore + 1, Inv.UsedSlots(), "인벤 한 칸");
            Assert.AreEqual(1, Shop.OwnedCount(good));
            Assert.AreEqual("보유 중", Shop.BuyBlockReason(good));
            Assert.IsFalse(View.BuyButtonOf(good).interactable, "보유 중이면 구매 버튼이 죽는다");
            Assert.IsTrue(View.SellButtonOf(good).interactable, "인벤에 든 것은 팔 수 있다");
            StringAssert.Contains(name, rowBefore);
            StringAssert.Contains($"{price:N0}", rowBefore);
            StringAssert.Contains(rowSlots, rowBefore);
            StringAssert.Contains("폭 2.5m", rowBefore);
            StringAssert.Contains("미보유", rowBefore);
            StringAssert.Contains("보유", rowAfter);
            StringAssert.DoesNotContain("미보유", rowAfter);

            // 두 번째 클릭은 아무 일도 없다 (종류당 한 대뿐).
            int moneyOnce = bootstrap.Finances.Money;
            Click(View.BuyButtonOf(good));
            yield return null;
            Assert.AreEqual(moneyOnce, bootstrap.Finances.Money, "두 대째 구매로 돈이 빠졌다");
            Assert.AreEqual(1, Inv.TotalCount(item));

            // 다른 두 종류는 이 구매에 영향받지 않는다 — 아직 안 가졌고 돈이 되면 살 수 있다.
            foreach (VehicleKind other in new[] { VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck })
            {
                if (other == kind) continue;
                Assert.AreEqual(0, Shop.OwnedCount(GoodOf(other)), $"{name} 를 샀더니 {other} 가 보유로 센다");
                Assert.IsNull(Shop.BuyBlockReason(GoodOf(other)), $"{other} 가 {name} 때문에 막혔다");
            }
        }

        [UnityTest]
        public IEnumerator 트럭은_설치돼_있으면_보유_중이라_못_사고_못_팔며_걷으면_70퍼센트로_팔린다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            var good = GoodOf(kind);
            var (price, resale, _, _, name) = Expect(kind);
            var item = ItemDatabase.ItemOf(kind);
            bootstrap.Finances.Earn(30000);
            View.Open();
            Assert.AreEqual(1, Shop.Buy(good, 1));
            var v = PlaceVehicle(kind, SpotOf(kind));
            v.Inventory.Add(ItemType.CopperOre, 30);
            View.Refresh();
            yield return null;

            Assert.AreEqual(0, Inv.TotalCount(item), "설치하면 인벤에서 아이템이 빠진다");
            Assert.IsTrue(Garage.IsPlaced(kind));
            Assert.AreEqual(1, Shop.OwnedCount(good), $"설치된 {name} 도 보유 1 이다 (인벤 0 + 설치 1)");
            Assert.AreEqual("보유 중", Shop.BuyBlockReason(good));
            Assert.IsFalse(Shop.CanBuy(good));
            Assert.IsFalse(View.BuyButtonOf(good).interactable);
            Assert.AreEqual(0, Shop.Buy(good, 1));

            // 설치된 차는 못 판다 — 땅에 놓인 물건이 소리 없이 사라지면 안 된다.
            Assert.IsFalse(Shop.CanSell(good));
            Assert.IsFalse(View.SellButtonOf(good).interactable, $"설치된 {name} 의 판매 버튼이 살아 있다");
            int moneyPlaced = bootstrap.Finances.Money;
            Assert.AreEqual(0, Shop.Sell(good));
            Assert.AreEqual(moneyPlaced, bootstrap.Finances.Money);
            Assert.IsTrue(Garage.IsPlaced(kind), "판매가 설치된 차를 건드렸다");
            Assert.AreEqual(30, v.Inventory.TotalCount(ItemType.CopperOre));

            // 철거(X)로 걷으면 아이템 + 내용물이 인벤으로 온다 — 이제 팔 수 있고, 판매는 구매가의 70%다.
            Assert.IsTrue(Garage.Remove(kind));
            View.Refresh();
            yield return null;
            Assert.AreEqual(1, Inv.TotalCount(item));
            Assert.AreEqual(30, Inv.TotalCount(ItemType.CopperOre), "안에 든 것이 인벤으로 돌아왔다");
            Assert.IsTrue(Shop.CanSell(good));
            Assert.IsTrue(View.SellButtonOf(good).interactable);

            int before = bootstrap.Finances.Money;
            Click(View.SellButtonOf(good));
            yield return null;
            int refund = bootstrap.Finances.Money - before;
            Debug.Log($"[검증] {name} 재판매 — 환급 {refund:N0} (기대 {Mathf.FloorToInt(price * PriceTable.EquipmentResaleRate):N0} = {price:N0} 의 70%), 인벤 {name} {Inv.TotalCount(item)}개");
            Assert.AreEqual(resale, refund, $"구매가 {price:N0} 의 70%");
            Assert.AreEqual(good.Resale, refund);
            Assert.AreEqual(0, Inv.TotalCount(item));
            Assert.AreEqual(0, Shop.OwnedCount(good));
            Assert.IsTrue(Shop.CanBuy(good), "팔고 나면 다시 살 수 있다");
        }

        [UnityTest]
        public IEnumerator 세_종류를_함께_사고_설치하고_걷고_파는_동안_서로의_보유_상태가_섞이지_않는다()
        {
            var kinds = new[] { VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck };
            bootstrap.Finances.Earn(40000);
            View.Open();
            yield return null;

            int moneyBefore = bootstrap.Finances.Money;
            foreach (var kind in kinds)
            {
                Click(View.BuyButtonOf(GoodOf(kind)));
                yield return null;
            }
            Assert.AreEqual(moneyBefore - (2500 + 6000 + 12000), bootstrap.Finances.Money, "세 대 값이 정확히 빠져야 한다");
            Assert.AreEqual(3, Inv.UsedSlots(), "종류마다 인벤 한 칸");
            foreach (var kind in kinds)
            {
                Assert.AreEqual(1, Inv.TotalCount(ItemDatabase.ItemOf(kind)), $"{kind}: 인벤에 한 개");
                Assert.AreEqual("보유 중", Shop.BuyBlockReason(GoodOf(kind)));
                Assert.IsFalse(View.BuyButtonOf(GoodOf(kind)).interactable);
            }

            // 셋 다 놓는다 — 서로 겹치지 않는 자리.
            foreach (var kind in kinds) PlaceVehicle(kind, SpotOf(kind));
            View.Refresh();
            yield return null;
            Assert.AreEqual(3, Garage.PlacedCount);
            foreach (var kind in kinds)
            {
                Assert.AreEqual(0, Inv.TotalCount(ItemDatabase.ItemOf(kind)), $"{kind}: 설치하면 차량 아이템이 인벤에서 빠진다");
                Assert.AreEqual(1, Shop.OwnedCount(GoodOf(kind)), $"{kind}: 설치된 것도 보유 1");
                Assert.IsFalse(View.SellButtonOf(GoodOf(kind)).interactable, $"{kind}: 설치된 차는 못 판다");
                Assert.IsFalse(View.BuyButtonOf(GoodOf(kind)).interactable);
                StringAssert.DoesNotContain("미보유", View.RowTextOf(GoodOf(kind)));
            }

            // 대형 트럭만 걷는다: 걷은 것만 팔 수 있고, 다른 둘의 상태는 그대로다.
            Assert.IsTrue(Garage.Remove(VehicleKind.LargeTruck));
            View.Refresh();
            yield return null;
            Assert.IsTrue(View.SellButtonOf(GoodOf(VehicleKind.LargeTruck)).interactable);
            Assert.IsFalse(View.SellButtonOf(GoodOf(VehicleKind.SmallTruck)).interactable);
            Assert.IsFalse(View.SellButtonOf(GoodOf(VehicleKind.Atv)).interactable);
            Assert.IsTrue(Garage.IsPlaced(VehicleKind.Atv));
            Assert.IsTrue(Garage.IsPlaced(VehicleKind.SmallTruck));

            int before = bootstrap.Finances.Money;
            Click(View.SellButtonOf(GoodOf(VehicleKind.LargeTruck)));
            yield return null;
            int refund = bootstrap.Finances.Money - before;
            Debug.Log($"[검증] 세 종류 동시 — 구매 합계 {2500 + 6000 + 12000:N0}, 설치 3대, 대형만 걷어 환급 {refund:N0} (기대 8,400), 남은 설치 {Garage.PlacedCount}대");
            Assert.AreEqual(8400, refund);
            Assert.AreEqual(2, Garage.PlacedCount, "대형을 팔아도 ATV·소형은 그대로 서 있어야 한다");
            Assert.AreEqual(0, Shop.OwnedCount(GoodOf(VehicleKind.LargeTruck)));
            Assert.AreEqual(1, Shop.OwnedCount(GoodOf(VehicleKind.SmallTruck)));
            Assert.AreEqual(1, Shop.OwnedCount(GoodOf(VehicleKind.Atv)));
        }

        // ── 판매 합산 ──

        [UnityTest]
        public IEnumerator 판매_합산은_트럭_인벤도_상점_문에서_8m_안_차량_발_위치_기준으로만_합친다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            var door = bootstrap.Surface.ShopDoor;
            var name = Expect(kind).name;
            float skin = VehicleSpec.SkinWidth(kind);

            // 7m 안: 문에서 동쪽으로 7m. 트럭 발자국 반지름은 1.275 — 가장자리 기준이면 5.7m, 발 기준이면 7.0m.
            var v = PlaceVehicle(kind, new Vector3(door.x + 7f, 0f, door.z));
            v.Inventory.Add(ItemType.CopperOre, 30);
            v.Inventory.Add(ItemType.IronOre, 4);
            Inv.Add(ItemType.CopperOre, 10);
            yield return null;

            int copper = PriceTable.SellPrice(ItemType.CopperOre), iron = PriceTable.SellPrice(ItemType.IronOre);
            int inRange = Shop.CountAvailable(ItemType.CopperOre);
            View.Open();
            View.Refresh();
            string rowIn = View.SellRowText(ItemType.CopperOre);

            // 경계 안쪽 7.9m: 아직 안.
            v.Seat(new Vector3(door.x + 7.9f, skin, door.z), 90f);
            Steps(10);
            int edgeIn = Shop.CountAvailable(ItemType.CopperOre);

            // 8.5m: 발은 8m 밖이지만 차체 가장자리(1.275)는 7.2m 라 가장자리 기준이면 안으로 셌을 자리다 — 발 기준이므로 밖이다.
            v.Seat(new Vector3(door.x + 8.5f, skin, door.z), 90f);
            Steps(10);
            int outRange = Shop.CountAvailable(ItemType.CopperOre);
            Assert.Less(v.EdgeDistance(new Vector3(door.x, 0f, door.z)), 8f, "무대: 가장자리 기준으로는 8m 안이어야 이 시험이 의미가 있다");
            View.Refresh();
            string rowOut = View.SellRowText(ItemType.CopperOre);

            // 다시 안으로 들여 한꺼번에 판다.
            v.Seat(new Vector3(door.x + 5f, skin, door.z), 90f);
            Steps(10);
            int before = bootstrap.Finances.Money;
            int payout = Shop.SellEverything();
            int expected = (10 + 30) * copper + 4 * iron;

            Debug.Log($"[검증] 판매 합산 ({name} 인벤) — 구리 개수: 7.0m {inRange} / 7.9m {edgeIn} / 8.5m(가장자리 기준이면 안) {outRange}\n" +
                      $"        행 7.0m: {rowIn}\n        행 8.5m: {rowOut}\n" +
                      $"        일괄 판매 {payout:N0} (기대 {expected:N0}), 소지금 {before:N0} → {bootstrap.Finances.Money:N0}, " +
                      $"남은: 인벤 {Inv.TotalCount(ItemType.CopperOre) + Inv.TotalCount(ItemType.IronOre)} / 차량 {v.Inventory.TotalCount()}");
            Assert.AreEqual(40, inRange, $"8m 안 {name} 인벤이 합산에 안 들어갔다");
            Assert.AreEqual(40, edgeIn);
            Assert.AreEqual(10, outRange, $"8m 밖(발 기준) {name} 의 광석이 합산에 들어갔다");
            StringAssert.Contains("40개", rowIn);
            StringAssert.Contains("10개", rowOut);
            Assert.AreEqual(expected, payout, "판매 금액이 안 맞다");
            Assert.AreEqual(before + expected, bootstrap.Finances.Money);
            Assert.AreEqual(0, v.Inventory.TotalCount(), $"{name} 인벤이 안 비었다");
            Assert.AreEqual(0, Inv.TotalCount(ItemType.CopperOre) + Inv.TotalCount(ItemType.IronOre));
        }

        [UnityTest]
        public IEnumerator 판매_합산은_세_대의_인벤을_모두_더하고_8m_밖으로_나간_차량의_것은_그대로_둔다()
        {
            var door = bootstrap.Surface.ShopDoor;

            // 문 기준 (+5,-5) / (+5,+5) / (+7,0): 발 위치 거리 7.07 / 7.07 / 7.00 — 전부 8m 안이고 서로 겹치지 않으며 플레이어 시작 자리(문 서쪽 4m)와도 멀다.
            var atv = PlaceVehicle(VehicleKind.Atv, new Vector3(door.x + 5f, 0f, door.z - 5f));
            var small = PlaceVehicle(VehicleKind.SmallTruck, new Vector3(door.x + 5f, 0f, door.z + 5f));
            var large = PlaceVehicle(VehicleKind.LargeTruck, new Vector3(door.x + 7f, 0f, door.z));

            // 칸 수가 다른 인벤을 종류마다 다르게 채운다: ATV 15칸 가득(구리 1,500) / 소형 50칸 중 25칸(철 2,500) / 대형 100칸 중 50칸(금 5,000).
            Assert.AreEqual(15, atv.Inventory.SlotCount);
            Assert.AreEqual(50, small.Inventory.SlotCount);
            Assert.AreEqual(100, large.Inventory.SlotCount);
            Assert.AreEqual(1500, atv.Inventory.Add(ItemType.CopperOre, 1500), "ATV 15칸 가득");
            Assert.AreEqual(2500, small.Inventory.Add(ItemType.IronOre, 2500));
            Assert.AreEqual(5000, large.Inventory.Add(ItemType.GoldOre, 5000));
            Inv.Add(ItemType.CopperOre, 10);
            yield return null;

            int copper = PriceTable.SellPrice(ItemType.CopperOre), iron = PriceTable.SellPrice(ItemType.IronOre), gold = PriceTable.SellPrice(ItemType.GoldOre);
            Assert.AreEqual(1510, Shop.CountAvailable(ItemType.CopperOre), "ATV 인벤이 합산에 안 들어갔다");
            Assert.AreEqual(2500, Shop.CountAvailable(ItemType.IronOre), "소형 트럭 인벤이 합산에 안 들어갔다");
            Assert.AreEqual(5000, Shop.CountAvailable(ItemType.GoldOre), "대형 트럭 인벤이 합산에 안 들어갔다");

            // 대형 트럭을 문에서 20m 밖으로 치운다 — 이제 그 안의 금은 합산에서 빠지고 팔리지도 않는다.
            large.Seat(new Vector3(door.x + 20f, VehicleSpec.SkinWidth(VehicleKind.LargeTruck), door.z), 90f);
            Steps(10);
            Assert.AreEqual(0, Shop.CountAvailable(ItemType.GoldOre), "8m 밖으로 간 대형 트럭의 금이 합산에 남아 있다");
            Assert.AreEqual(1510, Shop.CountAvailable(ItemType.CopperOre));

            int before = bootstrap.Finances.Money;
            int payout = Shop.SellEverything();
            int expected = 1510 * copper + 2500 * iron;
            Debug.Log($"[검증] 판매 합산 (세 대) — 구리 1,510(ATV 1,500 + 내 10) · 철 2,500(소형) · 금 0(대형은 20m 밖): 일괄 판매 {payout:N0} (기대 {expected:N0}), 소지금 {before:N0} → {bootstrap.Finances.Money:N0}\n" +
                      $"        남은: ATV {atv.Inventory.TotalCount()} / 소형 {small.Inventory.TotalCount()} / 대형 {large.Inventory.TotalCount()} (금 {large.Inventory.TotalCount(ItemType.GoldOre)})");
            Assert.AreEqual(expected, payout, "판매 금액이 안 맞다");
            Assert.AreEqual(0, atv.Inventory.TotalCount(), "ATV 인벤이 안 비었다");
            Assert.AreEqual(0, small.Inventory.TotalCount(), "소형 트럭 인벤이 안 비었다");
            Assert.AreEqual(0, Inv.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(5000, large.Inventory.TotalCount(ItemType.GoldOre), "밖에 선 대형 트럭의 금이 팔렸다");

            // 다시 문 앞으로 들이면 그 금이 합산에 들어온다.
            large.Seat(new Vector3(door.x + 7f, VehicleSpec.SkinWidth(VehicleKind.LargeTruck), door.z), 90f);
            Steps(10);
            Assert.AreEqual(5000 * gold, Shop.SellValue(ItemType.GoldOre));
            Assert.AreEqual(5000 * gold, Shop.SellAll(ItemType.GoldOre));
            Assert.AreEqual(0, large.Inventory.TotalCount());
        }

        // ── 상점 UI ──

        [UnityTest]
        public IEnumerator 차량_세_행의_문구는_칸_폭_안에_들고_트럭_두_행이_늘어도_패널은_1080_천장_안이다()
        {
            View.Open();
            View.Refresh();
            yield return null;

            Assert.AreEqual(33, ShopCatalog.All.Length, "카탈로그 항목 수 (ATV 1행 31 + 트럭 2행)");
            var sb = new StringBuilder("[검증] 차량 세 행" + System.Environment.NewLine);
            foreach (var kind in new[] { VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck })
            {
                var (price, _, _, rowSlots, name) = Expect(kind);
                var good = GoodOf(kind);
                string row = View.RowTextOf(good);
                Text label = View.GoodLabelOf(good);
                float box = ((RectTransform)label.transform).rect.width;
                sb.AppendLine($"        \"{row}\"   글자폭 {label.preferredWidth:0.0} / 칸 폭 {box:0}");
                StringAssert.Contains(name, row);
                StringAssert.Contains($"{price:N0}", row);
                StringAssert.Contains(rowSlots, row);
                StringAssert.Contains(kind == VehicleKind.Atv ? "폭 1.6m" : "폭 2.5m", row);
                StringAssert.Contains("미보유", row);
                Assert.LessOrEqual(label.preferredWidth, box, $"\"{row}\" 가 칸 폭을 넘어 구매 버튼 밑으로 흘러 들어간다");
            }
            Debug.Log(sb.ToString());

            // 전 항목 행 폭 (차량 3행이 들어온 뒤에도 다른 행이 안 밀렸다).
            float tightest = float.MaxValue;
            foreach (var good in ShopCatalog.All)
            {
                Text label = View.GoodLabelOf(good);
                Assert.IsNotNull(label, $"{good.Id} 행이 없다");
                float box = ((RectTransform)label.transform).rect.width;
                tightest = Mathf.Min(tightest, box - label.preferredWidth);
                Assert.LessOrEqual(label.preferredWidth, box, $"\"{label.text}\" 가 칸 폭을 넘어 구매 버튼 밑으로 흘러 들어간다");
            }

            // 패널 높이: ATV 만일 때 3단계가 RowHeight 27 -> 24 로 줄여 둔 덕에 트럭 2행(+48px)을 더한 오른쪽 열이 패널(1060)을 정확히 채운다.
            Debug.Log($"[검증] 상점 패널 (차량 3행) — 오른쪽 열 {View.ContentHeight:0}px / 왼쪽 열 {View.LeftContentHeight:0}px / 패널 {View.PanelHeightValue:0}px / 기준 세로 {UiFactory.ReferenceHeight:0}px " +
                      $"(오른쪽 열 여유 {View.PanelHeightValue - View.ContentHeight:0}px), 카탈로그 {ShopCatalog.All.Length}개, 전 항목 중 가장 빠듯한 행 여유 {tightest:0.0}px");
            Assert.LessOrEqual(View.PanelHeightValue, UiFactory.ReferenceHeight, "패널이 기준 해상도 세로(1080)를 넘는다");
            Assert.LessOrEqual(View.ContentHeight, View.PanelHeightValue, "오른쪽 열이 패널 밖으로 넘친다");
            Assert.LessOrEqual(View.LeftContentHeight, View.PanelHeightValue, "왼쪽 열이 패널 밖으로 넘친다");
            Assert.Greater(View.ContentHeight, 1012f, "트럭 2행이 오른쪽 열 높이에 안 잡혔다 (ATV 만일 때 1012px)");
        }

        [UnityTest]
        public IEnumerator 차량_세_행의_구매_판매_버튼에_레이캐스트가_닿고_위_구획_마지막_행도_안_가려진다()
        {
            Assert.IsTrue(EventSystem.current != null, "씬에 EventSystem 이 없다");
            View.Open();
            yield return null;
            yield return null;

            var sb = new StringBuilder("[검증] 차량 세 행 버튼 레이캐스트" + System.Environment.NewLine);
            foreach (var kind in new[] { VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck })
            {
                var good = GoodOf(kind);
                var buy = View.BuyButtonOf(good);
                var sell = View.SellButtonOf(good);
                Assert.IsNotNull(buy, $"{kind} 구매 버튼이 없다");
                Assert.IsNotNull(sell, $"{kind} 판매 버튼이 없다");
                Assert.IsTrue(RaycastHits(buy, out int buyHits, out string buyTop), $"{kind} 구매 버튼에 레이캐스트가 안 닿는다 — 맨 위 {buyTop} ({buyHits}건)");
                Assert.IsTrue(RaycastHits(sell, out int sellHits, out string sellTop), $"{kind} 판매 버튼에 레이캐스트가 안 닿는다 — 맨 위 {sellTop} ({sellHits}건)");
                sb.AppendLine($"        {kind}: 구매 맨 위 {buyTop}({buyHits}건), 판매 맨 위 {sellTop}({sellHits}건)");
            }
            Debug.Log(sb.ToString());

            // 차량 구획 세 행이 서로 가리지 않는다: 이웃 행의 단추 중심은 서로 다른 점이고 각자 자기 단추가 맨 위다 (위에서 확인). 바로 위 레일 구획 마지막 행(적재장)도 그대로 맨 위다.
            var loader = new ShopGood(ShopGoodKind.Dock, (int)DockMode.Load);
            Assert.IsTrue(RaycastHits(View.BuyButtonOf(loader), out _, out string loaderTop), $"레일 구획 마지막 행(적재장)이 가려졌다 — {loaderTop}");

            // 세 행의 구매 단추는 위에서 아래로 ATV, 소형, 대형 순으로 줄지어 선다 (카탈로그 순서 = 화면 순서).
            float yAtv = View.BuyButtonOf(GoodOf(VehicleKind.Atv)).transform.position.y;
            float ySmall = View.BuyButtonOf(GoodOf(VehicleKind.SmallTruck)).transform.position.y;
            float yLarge = View.BuyButtonOf(GoodOf(VehicleKind.LargeTruck)).transform.position.y;
            Assert.Greater(yAtv, ySmall, "소형 트럭 행이 ATV 행 위에 있다");
            Assert.Greater(ySmall, yLarge, "대형 트럭 행이 소형 트럭 행 위에 있다");
        }

        // ── 핫바 · 설치 연결 ──

        [UnityTest]
        public IEnumerator 핫바에서_트럭_칸을_고르면_차량_설치물로_읽히고_설치가_그_칸에서_아이템을_쓴다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            var item = ItemDatabase.ItemOf(kind);
            var name = Expect(kind).name;
            Inv.Add(item, 1);
            Assert.AreEqual(item, Inv.GetSlot(0).Type, "빈 인벤이라 핫바 첫 칸으로 들어간다");
            bootstrap.Hotbar.Select(0);   // 이미 0 번이면 무동작(false)일 수 있다 — 결과가 아니라 상태를 본다
            Assert.AreEqual(0, bootstrap.Hotbar.SelectedIndex);

            Assert.IsTrue(bootstrap.Hotbar.TryGetPlaceable(out var held), $"고른 칸의 {name} 가 설치물로 안 읽힌다 (Q 가 \"설치할 수 없다\")");
            Assert.AreEqual(PlaceableKind.Vehicle, held.Kind, "차량이 default(상자)로 샜다");
            Assert.AreEqual((int)kind, held.Variant, "소형 트럭을 골랐는데 다른 종류로 읽힌다");
            Assert.AreEqual(name, held.DisplayName);
            Assert.AreEqual(1, bootstrap.Hotbar.Current.Count);

            Assert.AreEqual(item, Garage.ItemOf(kind), "VehicleYard.ItemOf 가 아이템 단계에서 이어졌다");
            var v = PlaceVehicle(kind, SpotOf(kind), fromSlot: 0);
            Assert.IsTrue(v.IsPlaced);
            Assert.AreEqual(kind, v.Kind);
            Assert.AreEqual(0, Inv.TotalCount(item), "핫바 칸에서 아이템 한 개가 빠졌다");
            Assert.AreEqual(item, Inv.GetSlot(0).Type, "핫바 칸은 종류를 남긴다 (회색 0)");
            Assert.IsTrue(bootstrap.Hotbar.TryGetPlaceable(out _), "회색 0 이어도 종류가 설치물이면 true — 안내가 \"재고 없음\" 을 말해야 한다");
            Assert.AreEqual(0, bootstrap.Hotbar.Current.Count);

            // 철거는 아이템을 같은 종류 칸(핫바 첫 칸)으로 돌려준다.
            Assert.IsTrue(Garage.Remove(kind));
            Assert.AreEqual(1, Inv.TotalCount(item));
            Assert.AreEqual(1, Inv.GetSlot(0).Count, "다시 그 핫바 칸으로 돌아온다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 핫바_약자는_세_종류가_서로_다르고_칸_글자로_구분된다()
        {
            // 인벤 앞 세 칸에 차량 아이템 세 개 — 핫바 칸에는 약자가 찍힌다 (아이콘 에셋이 없다).
            Inv.Add(ItemType.Atv, 1);
            Inv.Add(ItemType.SmallTruck, 1);
            Inv.Add(ItemType.LargeTruck, 1);
            var shorts = new HashSet<string>();
            for (int i = 0; i < 3; i++)
            {
                var slot = Inv.GetSlot(i);
                Assert.IsTrue(ItemDatabase.IsVehicle(slot.Type), $"핫바 {i} 번 칸이 차량이 아니다: {slot.Type}");
                Assert.IsTrue(shorts.Add(ItemDatabase.ShortName(slot.Type)), $"{slot.Type} 의 약자가 다른 차량과 같다");
                Assert.AreEqual(ItemDatabase.ShortName(slot.Type), bootstrap.HotbarView.NameText(i), $"핫바 {i} 번 칸에 {slot.Type} 의 약자가 안 찍혔다");
                Assert.AreEqual("1", bootstrap.HotbarView.CountText(i), "차량은 한 대뿐이라 개수 1 이 찍힌다");
                bootstrap.Hotbar.Select(i);
                Assert.IsTrue(bootstrap.Hotbar.TryGetPlaceable(out var held));
                Assert.AreEqual(PlaceableKind.Vehicle, held.Kind);
                Assert.AreEqual(slot.Type, ItemDatabase.ItemOf(held), "고른 칸의 아이템과 설치물이 서로 다른 차량이다");
            }
            Debug.Log($"[검증] 핫바 약자 — {string.Join(" / ", shorts)}");
            yield return null;
        }

        // ── F8 치트 ──

        [UnityTest]
        public IEnumerator F8_치트는_차량_세_대를_종류마다_한_대씩만_주고_인벤에_있거나_설치된_종류는_다시_주지_않는다()
        {
            var cheats = bootstrap.Cheats;
            var kinds = new[] { VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck };
            int Count(VehicleKind k) => Inv.TotalCount(ItemDatabase.ItemOf(k));
            foreach (var k in kinds) Assert.AreEqual(0, Count(k), $"시작 인벤에 {k} 가 있다");

            Assert.IsTrue(cheats.HandleKey(Key.F8));
            foreach (var k in kinds) Assert.AreEqual(1, Count(k), $"F8 이 {k} 를 안 줬다");
            Assert.IsTrue(cheats.HandleKey(Key.F8));
            foreach (var k in kinds) Assert.AreEqual(1, Count(k), $"{k} 는 한 대뿐인데 F8 을 두 번 누르니 더 들어왔다");
            Assert.AreEqual(cheats.machinesPerPress * 2, Inv.TotalCount(ItemType.StorageBox), "다른 설치물은 누를 때마다 5개씩 (기존 동작 그대로)");

            // 소형 트럭을 땅에 놓는다: 인벤에선 빠지지만 설치된 것도 센다 — F8 이 소형만 다시 주지 않는다.
            PlaceVehicle(VehicleKind.SmallTruck, SpotOf(VehicleKind.SmallTruck));
            Assert.AreEqual(0, Count(VehicleKind.SmallTruck));
            Assert.IsTrue(cheats.HandleKey(Key.F8));
            Assert.AreEqual(0, Count(VehicleKind.SmallTruck), "설치된 소형 트럭이 있는데 F8 이 한 대 더 줬다");
            Assert.AreEqual(1, Count(VehicleKind.Atv), "소형 트럭 때문에 ATV 가 더 불어났다");
            Assert.AreEqual(1, Count(VehicleKind.LargeTruck));

            // 대형 트럭을 인벤에서 없애면 F8 이 대형만 다시 준다 (일부만 가진 상태 — 있는 종류는 건드리지 않는다).
            Inv.Remove(ItemType.LargeTruck, 1);
            Assert.IsTrue(cheats.HandleKey(Key.F8));
            Assert.AreEqual(1, Count(VehicleKind.LargeTruck), "없어진 대형 트럭을 F8 이 다시 안 줬다");
            Assert.AreEqual(1, Count(VehicleKind.Atv));
            Assert.AreEqual(0, Count(VehicleKind.SmallTruck));

            // 철거해 인벤으로 돌아오면 다시 안 준다 (이미 있다).
            Assert.IsTrue(Garage.Remove(VehicleKind.SmallTruck));
            Assert.IsTrue(cheats.HandleKey(Key.F8));
            foreach (var k in kinds) Assert.AreEqual(1, Count(k), $"{k}: 철거 뒤 F8 이 한 대를 더 줬다");

            // 치트를 끄면 아무것도 안 한다.
            foreach (var k in kinds) Inv.Remove(ItemDatabase.ItemOf(k), 1);
            cheats.cheatsEnabled = false;
            Assert.IsFalse(cheats.HandleKey(Key.F8));
            foreach (var k in kinds) Assert.AreEqual(0, Count(k), $"치트를 껐는데 {k} 가 들어왔다");
            Debug.Log("[검증] F8 차량 세 대 — 첫 F8 각 1대, 두 번째 그대로, 설치된 종류는 건너뜀(나머지 둘은 유지), 없어진 종류만 다시 지급, 철거 뒤 중복 없음, 치트 끄면 0대");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 구매한_트럭이_상점_치트_세이브_이름으로_같은_아이템이다()
        {
            // 한 종류의 아이템이 상점·치트·핫바·설치에서 같은 값으로 오간다 (62 · 63).
            bootstrap.Finances.Earn(30000);
            var small = GoodOf(VehicleKind.SmallTruck);
            var large = GoodOf(VehicleKind.LargeTruck);
            Assert.AreEqual(1, Shop.Buy(small, 1));
            Assert.AreEqual(1, Shop.Buy(large, 1));
            Assert.AreEqual(62, (int)Shop.ItemOf(small));
            Assert.AreEqual(63, (int)Shop.ItemOf(large));
            Assert.AreEqual(ItemType.SmallTruck, Shop.ItemOf(small));
            Assert.AreEqual(ItemType.LargeTruck, Shop.ItemOf(large));
            Assert.AreEqual("소형 트럭", ItemDatabase.DisplayName(Inv.GetSlot(0).Type));
            Assert.AreEqual("대형 트럭", ItemDatabase.DisplayName(Inv.GetSlot(1).Type));
            Assert.AreEqual("소형 트럭", small.DisplayName);
            Assert.AreEqual("대형 트럭", large.DisplayName);
            yield return null;
        }
    }
}
