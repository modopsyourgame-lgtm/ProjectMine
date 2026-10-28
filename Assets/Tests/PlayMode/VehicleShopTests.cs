using System.Collections;
using System.Collections.Generic;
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
    /// **3단계 차량의 아이템·상점·핫바·판매 합산·F8 치트** — 진짜 <see cref="GameBootstrap"/> 위에서 (ATV 만 등록; 트럭은 4단계).
    ///  - 구매: 실제 클릭으로 돈이 줄고 인벤 한 칸에 들어오고 "보유 중" 이 된다 / 설치돼 있어도 "보유 중" / 70% 재판매는 인벤에 든 것만
    ///  - 판매 합산: 상점 문에서 8m 안(차량 **발 위치** 수평거리)에 선 차량의 광석만 인벤과 합쳐 팔린다
    ///  - 상점 UI: ATV 행 문구가 칸 폭 안에 들고, 차량 구획이 늘어도 패널(1080 천장) 안이며 구매·판매 버튼에 레이캐스트가 닿는다
    ///  - 핫바: ATV 칸을 고르면 차량 설치물로 읽히고(상자로 새지 않는다) 설치가 그 칸에서 아이템을 쓴다
    ///  - F8 치트: ATV 를 한 대만 주고 설치돼 있어도 더 주지 않는다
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
            StringAssert.Contains("폭 2m", row);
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
            // 4단계가 소형·대형 트럭 2행(행 24px)을 더해도 같은 패널 안이다 — 그래서 한 번에 24 로 줄였다.
            Assert.LessOrEqual(View.ContentHeight + 2f * 24f, View.PanelHeightValue, "4단계 트럭 2행이 들어갈 자리가 없다");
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
    }
}
