using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Items;
using ProjectMine.World;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 2e-2 저장고 3티어(상자 20칸 / 금고 60칸 / 컨테이너 100칸)의 순수 규칙 — 칸 수·용량·가격·아이템 대응.
    /// 씬 없이 확인할 수 있는 것만 여기 둔다. 실제 설치·컨베이어·철거·세이브는 PlayMode 의 StorageTierTests.
    /// </summary>
    public class StorageSpecTests
    {
        static readonly StorageTier[] Tiers = { StorageTier.Box, StorageTier.Vault, StorageTier.Container };

        [Test]
        public void 칸_수와_용량이_기획_그대로다()
        {
            Assert.AreEqual(20, StorageSpec.SlotCount(StorageTier.Box));
            Assert.AreEqual(60, StorageSpec.SlotCount(StorageTier.Vault));
            Assert.AreEqual(100, StorageSpec.SlotCount(StorageTier.Container));

            // 스택은 티어와 무관하게 칸당 100개 — 칸 수만 다르다.
            Assert.AreEqual(2000, StorageSpec.Capacity(StorageTier.Box));
            Assert.AreEqual(6000, StorageSpec.Capacity(StorageTier.Vault));
            Assert.AreEqual(10000, StorageSpec.Capacity(StorageTier.Container));

            foreach (var tier in Tiers)
                Assert.AreEqual(StorageSpec.SlotCount(tier) * Inventory.StackSize, new Inventory(StorageSpec.SlotCount(tier)).Capacity);
        }

        [Test]
        public void 상자는_수레와_같은_20칸이다()
        {
            // SPEC 4-1·11장: 상자는 수레와 같은 20칸. 두 상수가 따로 놀면 "수레가 상자보다 작다" 같은 일이 생긴다.
            Assert.AreEqual(Inventory.MinecartSlotCount, StorageSpec.SlotCount(StorageTier.Box));
        }

        [Test]
        public void 세_티어_몸통이_모두_한_칸_안에_들고_티어가_오를수록_커진다()
        {
            float previous = 0f;
            foreach (var tier in Tiers)
            {
                Vector3 size = StorageSpec.BodySize(tier);
                Assert.LessOrEqual(size.x, 1f, $"{tier} 몸통이 한 칸(1m)을 넘는다 (x)");
                Assert.LessOrEqual(size.z, 1f, $"{tier} 몸통이 한 칸(1m)을 넘는다 (z)");
                Assert.LessOrEqual(size.y, 1f, $"{tier} 몸통이 한 칸(1m)을 넘는다 (y)");

                float volume = size.x * size.y * size.z;
                Assert.Greater(volume, previous, $"{tier} 가 이전 티어보다 커 보이지 않는다");
                previous = volume;
            }
        }

        [Test]
        public void 가격은_칸당_10_15_20으로_오르고_한_줄_규칙으로_설명된다()
        {
            Assert.AreEqual(200, PriceTable.StoragePrice(StorageTier.Box));
            Assert.AreEqual(900, PriceTable.StoragePrice(StorageTier.Vault));
            Assert.AreEqual(2000, PriceTable.StoragePrice(StorageTier.Container));

            Assert.AreEqual(StorageSpec.SlotCount(StorageTier.Box) * 10, PriceTable.StoragePrice(StorageTier.Box));
            Assert.AreEqual(StorageSpec.SlotCount(StorageTier.Vault) * 15, PriceTable.StoragePrice(StorageTier.Vault));
            Assert.AreEqual(StorageSpec.SlotCount(StorageTier.Container) * 20, PriceTable.StoragePrice(StorageTier.Container));

            // 큰 것이 같은 용량의 상자 여러 개보다 확실히 비싸야 "한 칸에 모으는 편의" 가 값이 된다.
            int boxesForVault = StorageSpec.SlotCount(StorageTier.Vault) / StorageSpec.SlotCount(StorageTier.Box);
            int boxesForContainer = StorageSpec.SlotCount(StorageTier.Container) / StorageSpec.SlotCount(StorageTier.Box);
            Assert.Greater(PriceTable.StoragePrice(StorageTier.Vault), boxesForVault * PriceTable.StorageBoxPrice);
            Assert.Greater(PriceTable.StoragePrice(StorageTier.Container), boxesForContainer * PriceTable.StorageBoxPrice);
        }

        [Test]
        public void 아이템과_설치물이_서로_정확히_대응한다()
        {
            foreach (var tier in Tiers)
            {
                ItemType item = ItemDatabase.ItemOf(tier);
                Assert.AreNotEqual(ItemType.None, item, $"{tier} 의 아이템이 없다");
                Assert.IsTrue(ItemDatabase.IsStorage(item));
                Assert.IsTrue(ItemDatabase.IsPlaceable(item), $"{tier} 가 설치물로 안 잡힌다");

                Assert.IsTrue(ItemDatabase.TryGetPlaceable(item, out var placeable));
                Assert.AreEqual(PlaceableKind.StorageBox, placeable.Kind);
                Assert.AreEqual((int)tier, placeable.Variant);
                Assert.AreEqual(item, ItemDatabase.ItemOf(placeable), $"{tier} 왕복 변환이 어긋난다");
                Assert.IsTrue(PlaceableCatalog.Contains(placeable), $"{tier} 가 PlaceableCatalog 에 없다");
                Assert.AreEqual(StorageSpec.DisplayName(tier), placeable.DisplayName);
            }

            Assert.AreEqual(ItemType.None, ItemDatabase.ItemOf((StorageTier)9), "범위 밖 티어는 아이템이 없어야 한다");
            Assert.IsFalse(StorageSpec.IsValid(-1));
            Assert.IsFalse(StorageSpec.IsValid(3));
            Assert.IsTrue(StorageSpec.IsValid(2));
        }

        [Test]
        public void 이름과_약자가_서로_겹치지_않는다()
        {
            var names = new System.Collections.Generic.HashSet<string>();
            var shorts = new System.Collections.Generic.HashSet<string>();
            foreach (var tier in Tiers)
            {
                var item = ItemDatabase.ItemOf(tier);
                Assert.IsTrue(names.Add(ItemDatabase.DisplayName(item)), $"{tier} 이름이 겹친다");
                Assert.IsTrue(shorts.Add(ItemDatabase.ShortName(item)), $"{tier} 약자가 겹친다");
                Assert.AreEqual(StorageSpec.DisplayName(tier), ItemDatabase.DisplayName(item));
            }
        }

        [Test]
        public void 세_티어_모두_광석과_섞여_인벤에_들어가는_아이템이다()
        {
            // 새 아이템 값이 기존과 안 겹치는지(세이브가 (int) 로 그대로 쓴다) — 전 종류의 값이 서로 다르다.
            var seen = new System.Collections.Generic.HashSet<int>();
            foreach (var item in ItemDatabase.AllItems)
                Assert.IsTrue(seen.Add((int)item), $"{item} 의 값 {(int)item} 이 다른 아이템과 겹친다");

            Assert.AreEqual(20, (int)ItemType.StorageBox, "기존 값이 바뀌었다 — 세이브가 깨진다");
            Assert.AreEqual(21, (int)ItemType.Vault);
            Assert.AreEqual(22, (int)ItemType.Container);
        }
    }
}
