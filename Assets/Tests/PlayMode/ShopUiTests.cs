using System.Collections;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>상단 상태바 / 상점 패널 / 게임 오버 표시가 실제로 갱신되는지.</summary>
    public class ShopUiTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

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
        public IEnumerator 상단_상태바가_소지금_부채_기한을_보여준다()
        {
            var hud = bootstrap.Hud;
            yield return null;

            string initial = hud.StatusText;
            Debug.Log($"[검증] 시작 상태바: \"{initial}\"");

            StringAssert.Contains("소지금 0", initial);
            StringAssert.Contains("부채 10,000", initial);
            StringAssert.Contains("남은 기한 3년", initial);

            bootstrap.Finances.Earn(2500);
            bootstrap.Shop.Repay(1500);
            yield return null;

            Debug.Log($"[검증] 2,500 벌고 1,500 상환 후: \"{hud.StatusText}\"");
            StringAssert.Contains("소지금 1,000", hud.StatusText);
            StringAssert.Contains("부채 8,500", hud.StatusText);
        }

        [UnityTest]
        public IEnumerator 기한이_지나면_게임_오버가_뜬다()
        {
            var hud = bootstrap.Hud;
            bootstrap.Interactor.enabled = true;
            yield return null;

            Assert.IsFalse(hud.GameOverVisible, "시작하자마자 게임 오버가 뜨면 안 된다");

            // 상환 기한(180일)을 넘긴다
            bootstrap.Clock.SkipToDay(GameClock.LoanTermDays);
            yield return null;
            yield return null;

            Debug.Log($"[검증] {GameClock.LoanTermDays}일 경과 (부채 {bootstrap.Finances.Debt:N0} 남음)\n" +
                      $"        파산={bootstrap.Finances.IsBankrupt}, 게임오버 표시={hud.GameOverVisible}\n" +
                      $"        상태바: \"{hud.StatusText}\"");

            Assert.IsTrue(bootstrap.Clock.TermExpired);
            Assert.IsTrue(bootstrap.Finances.IsBankrupt);
            Assert.IsTrue(hud.GameOverVisible, "게임 오버 표시가 뜨지 않았다");
        }

        [UnityTest]
        public IEnumerator 기한이_지나도_부채를_갚았으면_게임_오버가_아니다()
        {
            var hud = bootstrap.Hud;
            bootstrap.Interactor.enabled = true;
            bootstrap.Finances.Earn(10000);
            bootstrap.Shop.RepayAll();
            yield return null;

            bootstrap.Clock.SkipToDay(GameClock.LoanTermDays);
            yield return null;
            yield return null;

            Debug.Log($"[검증] 부채 완납 후 기한 만료: 파산={bootstrap.Finances.IsBankrupt}, " +
                      $"게임오버 표시={hud.GameOverVisible}\n        상태바: \"{hud.StatusText}\"");

            Assert.IsFalse(bootstrap.Finances.IsBankrupt);
            Assert.IsFalse(hud.GameOverVisible);
            StringAssert.Contains("부채 없음", hud.StatusText);
        }

        [UnityTest]
        public IEnumerator 상점_패널이_열리고_내용이_갱신된다()
        {
            var shopView = bootstrap.ShopView;
            var inv = bootstrap.Inventory;
            yield return null;

            Assert.IsFalse(shopView.IsOpen, "상점은 닫힌 채로 시작해야 한다");

            inv.Add(ItemType.CopperOre, 12);
            inv.Add(ItemType.GoldDust, 30);
            bootstrap.Finances.Earn(900);

            shopView.Open();
            yield return null;

            Debug.Log($"[검증] 상점 패널 내용\n" +
                      $"        머리글: {shopView.HeaderText}\n" +
                      $"        구리:   {shopView.SellRowText(ItemType.CopperOre)}\n" +
                      $"        사금:   {shopView.SellRowText(ItemType.GoldDust)}\n" +
                      $"        나무:   {shopView.TierRowText(PickaxeTier.Wood)}\n" +
                      $"        강철:   {shopView.TierRowText(PickaxeTier.Steel)}\n" +
                      $"        상환:   {shopView.RepayText}");

            Assert.IsTrue(shopView.IsOpen);
            StringAssert.Contains("소지금 900", shopView.HeaderText);
            StringAssert.Contains("12개", shopView.SellRowText(ItemType.CopperOre));
            StringAssert.Contains("30개", shopView.SellRowText(ItemType.GoldDust));
            StringAssert.Contains("미보유", shopView.TierRowText(PickaxeTier.Wood));

            shopView.Close();
            yield return null;
            Assert.IsFalse(shopView.IsOpen);
        }

        [UnityTest]
        public IEnumerator 상점_버튼에_글자가_찍혀_있다()
        {
            // 버튼을 만들 때 라벨을 대입하지 않으면 빈 사각형만 보인다. 실제로 그 버그가 있었다.
            var shopView = bootstrap.ShopView;
            shopView.Open();
            yield return null;

            var sb = new System.Text.StringBuilder("[검증] 상점 버튼 라벨" + System.Environment.NewLine);
            sb.AppendLine($"        판매 버튼(구리): \"{shopView.SellButtonText(ItemType.CopperOre)}\"");
            sb.AppendLine($"        구매 버튼(나무): \"{shopView.BuyButtonText(PickaxeTier.Wood)}\"");
            for (int i = 0; i < shopView.RepayButtonCount; i++)
                sb.AppendLine($"        상환 버튼 {i}: \"{shopView.RepayButtonText(i)}\"");
            Debug.Log(sb.ToString());

            Assert.IsNotEmpty(shopView.SellButtonText(ItemType.CopperOre), "판매 버튼에 글자가 없다");
            Assert.IsNotEmpty(shopView.BuyButtonText(PickaxeTier.Wood), "구매 버튼에 글자가 없다");
            Assert.Greater(shopView.RepayButtonCount, 0);
            for (int i = 0; i < shopView.RepayButtonCount; i++)
                Assert.IsNotEmpty(shopView.RepayButtonText(i), $"상환 버튼 {i} 에 글자가 없다");
        }

        [UnityTest]
        public IEnumerator 상점에서_산_곡괭이가_미너에_즉시_반영된다()
        {
            var miner = bootstrap.Miner;
            Assert.IsFalse(miner.HasPickaxe, "시작 시 맨손이어야 한다");

            bootstrap.Finances.Earn(1000);
            Assert.IsTrue(bootstrap.Shop.BuyPickaxe(PickaxeTier.Wood));
            yield return null;

            Debug.Log($"[검증] 나무 곡괭이 구매 후: 미너 곡괭이={miner.pickaxe}, 보유={miner.HasPickaxe}");
            Assert.IsTrue(miner.HasPickaxe);
            Assert.AreEqual(PickaxeTier.Wood, miner.pickaxe);

            // 팔면 다시 맨손
            bootstrap.Shop.SellPickaxe(PickaxeTier.Wood);
            yield return null;
            Debug.Log($"[검증] 곡괭이 판매 후: 보유={miner.HasPickaxe}");
            Assert.IsFalse(miner.HasPickaxe);
        }

        [UnityTest]
        public IEnumerator 상점_근처에서만_열_수_있다()
        {
            var interactor = bootstrap.Interactor;
            var cc = bootstrap.PlayerController.GetComponent<CharacterController>();
            interactor.enabled = true;
            yield return null;

            cc.enabled = false;
            bootstrap.PlayerController.transform.position = bootstrap.Surface.ShopDoor + Vector3.up * 0.2f;
            cc.enabled = true;
            yield return null;
            bool nearShop = interactor.NearShop;

            cc.enabled = false;
            bootstrap.PlayerController.transform.position =
                new Vector3(SurfaceWorld.ValleyX, 0.2f, SurfaceWorld.LaneZ);
            cc.enabled = true;
            yield return null;
            bool nearValley = interactor.NearShop;

            Debug.Log($"[검증] 상점 근접 판정 (사거리 {interactor.shopRange}m): " +
                      $"상점 문 앞={nearShop} / 계곡={nearValley}");

            Assert.IsTrue(nearShop, "상점 문 앞인데 근접 판정이 안 된다");
            Assert.IsFalse(nearValley, "계곡에서도 상점이 열린다");
        }

        [UnityTest]
        public IEnumerator 사금을_팔아_나무_곡괭이를_살_수_있다()
        {
            // SPEC 1장 루프의 첫 칸: 사금 -> 곡괭이
            var inv = bootstrap.Inventory;
            int needed = Mathf.CeilToInt(PriceTable.PickaxePrice(PickaxeTier.Wood)
                                         / (float)PriceTable.SellPrice(ItemType.GoldDust));
            inv.Add(ItemType.GoldDust, needed);
            yield return null;

            int payout = bootstrap.Shop.SellAll(ItemType.GoldDust);
            bool bought = bootstrap.Shop.BuyPickaxe(PickaxeTier.Wood);
            yield return null;

            Debug.Log($"[검증] SPEC 1장 루프 첫 칸: 사금 {needed}개 판매 → {payout} → 나무 곡괭이(100) 구매={bought}\n" +
                      $"        {bootstrap.Finances}, {bootstrap.Pickaxes}");

            Assert.IsTrue(bought);
            Assert.IsTrue(bootstrap.Miner.HasPickaxe);
            Assert.AreEqual(20, needed, "사금 개당 5 이므로 나무 곡괭이 100 에는 20개가 필요하다");
        }
    }
}
