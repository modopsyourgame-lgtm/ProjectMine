using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 2d-2 통합 — SPEC 16장이 요구하는 전체 한 바퀴를 이어서 확인한다:
    /// 구리 광맥 추출기 + 철 광맥 추출기 → 한 라인으로 합침(병합 컨베이어) → 정밀 컨베이어로
    /// 구리만 분리 → 용광로 두 대(구리 전용 / 철 전용) → 조합기(구리철 합금) → 수직 벨트로
    /// 지상까지 → 판매기, 판매액 검산.
    ///
    /// 각 부품 자체의 세부 규칙(병합·정밀 분류, 용광로 잠금, 조합기 레시피 등)은 SmelterTests·
    /// ConveyorTests 에서 이미 낱낱이 검증한다 — 여기서는 "이어 붙였을 때도 맞물리는가" 만 본다
    /// (VendorIntegrationTests 와 같은 목적).
    /// </summary>
    public class SmelterIntegrationTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        ConveyorNetwork Net => bootstrap.Yard.Conveyors;
        Inventory Inv => bootstrap.Inventory;

        const int TestDepth = 18;   // 암반층 A 아래 — VendorIntegrationTests 와 같은 기준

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
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
            bootstrap.Yard.enabled = false;   // 시간은 Step 으로 직접 민다
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        Vector3Int Cell(int x, int depth, int z) => new Vector3Int(x, WorldSettings.YOfDepth(depth), z);
        void Carve(Vector3Int c) => World.SetBlock(c.x, c.y, c.z, BlockType.Air);

        List<Vector3Int> LayBelt(Vector3Int from, Facing dir, int length)
        {
            var cells = new List<Vector3Int>(length);
            for (int i = 0; i < length; i++)
            {
                var c = from + dir.Delta() * i;
                Carve(c);
                cells.Add(c);
            }
            foreach (var c in cells)
                Assert.GreaterOrEqual(Net.Place(c, ConveyorKind.Straight, dir, true), 0, $"{c} 에 벨트를 못 놓았다");
            return cells;
        }

        const float Dt = 1f / 60f;

        void Run(float seconds)
        {
            int steps = Mathf.RoundToInt(seconds / Dt);
            for (int i = 0; i < steps; i++) Yard.Step(Dt);
        }

        void RunUntil(System.Func<bool> done, float maxSeconds, string timeoutMessage)
        {
            int steps = Mathf.CeilToInt(maxSeconds / Dt);
            for (int i = 0; i < steps; i++)
            {
                if (done()) return;
                Yard.Step(Dt);
            }
            Assert.IsTrue(done(), $"{timeoutMessage} ({maxSeconds:0}초 안에 끝나지 않았다)");
        }

        [UnityTest]
        public IEnumerator 구리_철_추출기에서_조합기를_거쳐_판매기까지_전_구간이_이어진다()
        {
            // ── 1. 구리 광맥 추출기 + 철 광맥 추출기 (가짜 광맥 좌표 — VendorIntegrationTests 와 같은 기법) ──
            // 두 추출기의 발 좌표가 나중에 놓을 병합 컨베이어의 "뒤"·"왼쪽" 입력 칸과 각각 일직선이 되도록
            // 광맥 원점을 미리 골라 둔다 — 그러면 꺾는 컨베이어(좌측/우측) 없이 직진만으로 이어진다.
            var veinOriginCopper = Cell(10, TestDepth, 19);
            var veinOriginIron = Cell(16, TestDepth, 38);
            Carve(Extractor.CellOf(veinOriginCopper));
            Carve(Extractor.CellOf(veinOriginIron));
            Inv.Add(ItemType.ExtractorLarge, 2);
            Inv.Add(ItemType.Furnace, 2);
            Inv.Add(ItemType.Combiner, 1);
            var extractorCopper = Yard.InstallExtractor(veinOriginCopper, BlockType.CopperVein, ExtractorTier.Large);
            var extractorIron = Yard.InstallExtractor(veinOriginIron, BlockType.IronVein, ExtractorTier.Large);
            Assert.IsNotNull(extractorCopper, "구리 추출기를 못 놓았다");
            Assert.IsNotNull(extractorIron, "철 추출기를 못 놓았다");
            Assert.AreEqual(ItemType.CopperOre, extractorCopper.Produced);
            Assert.AreEqual(ItemType.IronOre, extractorIron.Produced);

            var footCopper = ConveyorSettings.CellOf(extractorCopper.transform.position);
            var footIron = ConveyorSettings.CellOf(extractorIron.transform.position);

            // ── 2. 각자 컨베이어로 — 구리는 동쪽으로, 철은 남쪽으로 — 병합 컨베이어 한 칸으로 합류 ──
            var beltCopper = LayBelt(footCopper + Facing.East.Delta(), Facing.East, 5);
            var mergeCell = beltCopper[beltCopper.Count - 1] + Facing.East.Delta();
            // 철 벨트는 병합 칸의 "북쪽 이웃"(= 병합의 왼쪽 입력)에서 끝나 남쪽으로 향해야 한다 —
            // 병합 칸 자신을 지나쳐 그 너머까지 깔면(길이를 잘못 잡으면) 병합 칸 자리를 벨트가 먼저 차지해 버린다.
            var beltIronTarget = mergeCell + Facing.North.Delta();
            int beltIronLength = footIron.z - beltIronTarget.z;
            var beltIron = LayBelt(footIron + Facing.South.Delta(), Facing.South, beltIronLength);
            Assert.AreEqual(beltIronTarget, beltIron[beltIron.Count - 1],
                            "무대 오류 — 철 벨트가 병합 칸의 북쪽 입력 자리에서 안 끝난다");
            Carve(mergeCell);
            Assert.GreaterOrEqual(Net.Place(mergeCell, ConveyorKind.Merge, Facing.East, true), 0, "병합 컨베이어를 못 놓았다");

            // ── 3. 정밀 컨베이어 — 구리만 갈라내고 철은 직진 ──
            var precisionCell = mergeCell + Facing.East.Delta();
            Carve(precisionCell);
            Assert.GreaterOrEqual(Net.Place(precisionCell, ConveyorKind.PrecisionLeft, Facing.East, true), 0,
                                  "정밀 컨베이어를 못 놓았다");
            Net.SetFilter(precisionCell, ItemType.CopperOre);

            // ── 4. 용광로 두 대 — 정밀 컨베이어가 갈라내는 자리(구리)와 직진 자리(철)에 바로 ──
            var furnaceCopperCell = precisionCell + Facing.North.Delta();   // PrecisionLeft + East 면 Left()=North
            var furnaceIronCell = precisionCell + Facing.East.Delta();
            Carve(furnaceCopperCell);
            Carve(furnaceIronCell);
            var furnaceCopper = Yard.InstallFurnace(furnaceCopperCell);
            var furnaceIron = Yard.InstallFurnace(furnaceIronCell);
            Assert.IsNotNull(furnaceCopper, "구리 용광로를 못 놓았다");
            Assert.IsNotNull(furnaceIron, "철 용광로를 못 놓았다");

            // ── 5. 조합기 — 두 용광로 모두와 면으로 맞닿는 자리 ──
            var combinerCell = furnaceIronCell + Facing.North.Delta();
            Assert.AreEqual(combinerCell, furnaceCopperCell + Facing.East.Delta(),
                            "무대 오류 — 조합기 자리가 두 용광로 모두와 안 맞닿는다");
            Carve(combinerCell);
            var combiner = Yard.InstallCombiner(combinerCell);
            Assert.IsNotNull(combiner, "조합기를 못 놓았다");

            // ── 6. 조합기 배출 — 수직 벨트로 지상(y=0)까지 올려 그 자리에 판매기 ──
            var sideColumn = combinerCell + Facing.East.Delta();
            int liftSteps = -sideColumn.y;
            Assert.Greater(liftSteps, 0, "무대 준비 오류 — 이미 지상이다");
            for (int i = 0; i < liftSteps; i++)
            {
                var c = new Vector3Int(sideColumn.x, sideColumn.y + i, sideColumn.z);
                Carve(c);
                Assert.GreaterOrEqual(Net.Place(c, ConveyorKind.Vertical, Facing.East, true), 0,
                                      $"수직 벨트 {c} 를 못 놓았다");
            }
            var vendorCell = new Vector3Int(sideColumn.x, 0, sideColumn.z);
            Inv.Add(ItemType.Vendor, 1);
            bool vendorOk = Yard.CanInstallVendor(vendorCell, out string vendorWhy);
            Assert.IsTrue(vendorOk, $"판매기 자리 {vendorCell} 가 거부됐다: {vendorWhy}");
            var vendor = Yard.InstallVendor(vendorCell);
            Assert.IsNotNull(vendor, "판매기를 못 놓았다");

            // ── 7. 광석 주입 — 추출기 인벤에 직접 채워 자연 산출(느림)을 기다리지 않는다 ──
            const int oreAmount = 6;
            extractorCopper.Inventory.Add(ItemType.CopperOre, oreAmount);
            extractorIron.Inventory.Add(ItemType.IronOre, oreAmount);

            // 추출기 자신의 인벤(방금 채운 6개)이 벨트로 다 빠질 때까지만 기다린다 — **그 뒤에 바로 철거한다.**
            // 설치된 채로 두면 대형 추출기가 계속(초당 0.1개) 자연 산출해 벨트에 새 광석을 계속 흘려보내서,
            // "벨트망이 완전히 빈다" 를 기다리는 다음 단계가 영원히 안 끝난다 — 2d-1 통합 테스트가 이미
            // 겪은 것과 같은 함정이라, 여기서도 같은 순서(6개가 빠지면 즉시 철거)로 피한다.
            bool drainedFromExtractor = false;
            for (int i = 0; i < Mathf.CeilToInt(15f / Dt); i++)
            {
                if (extractorCopper.Inventory.TotalCount() == 0 && extractorIron.Inventory.TotalCount() == 0)
                { drainedFromExtractor = true; break; }
                Yard.Step(Dt);
            }
            Assert.IsTrue(drainedFromExtractor, "추출기에서 벨트로 광석을 다 못 내보냈다 (15초 안에)");
            Assert.IsTrue(Yard.RemoveExtractor(extractorCopper), "구리 추출기를 못 치웠다");
            Assert.IsTrue(Yard.RemoveExtractor(extractorIron), "철 추출기를 못 치웠다");

            // 이제부터는 이미 벨트에 실린 것뿐이다 — 병합 → 정밀 분류 → 용광로 투입까지 마저 흘러가길 기다린다.
            bool stage1Done = false;
            for (int i = 0; i < Mathf.CeilToInt(30f / Dt); i++)
            {
                if (Net.ItemCount == 0) { stage1Done = true; break; }
                Yard.Step(Dt);
            }
            if (!stage1Done)
            {
                var stuck = new System.Text.StringBuilder("[검증] 1단계가 30초 안에 안 끝났다 — 벨트망 스냅샷" + System.Environment.NewLine);
                foreach (int i in Net.AliveIndices())
                    if (Net.ItemOn(i) != ItemType.None)
                        stuck.AppendLine($"        {Net.CellOf(i)} 종류={Net.KindOf(i)} 실림={Net.ItemOn(i)} 진행={Net.ProgressOf(i):0.00} 필터={Net.FilterOf(i)}");
                Debug.Log(stuck.ToString());
                Debug.Log($"[검증] 용광로 상태 — 구리: {furnaceCopper}\n        철: {furnaceIron}\n" +
                          $"        mergeCell={mergeCell} precisionCell={precisionCell} furnaceCopperCell={furnaceCopperCell} furnaceIronCell={furnaceIronCell}");
            }
            Assert.IsTrue(stage1Done, "병합 → 정밀 분류 → 용광로 투입이 30초 안에 끝나지 않았다 (위 스냅샷 참고)");

            Debug.Log($"[검증] 1~4단계 — 추출기 2대 → 병합 → 정밀 분류 → 용광로 투입 (추출기는 이제 철거했다)\n" +
                      $"        구리 용광로: {furnaceCopper}\n        철 용광로: {furnaceIron}");

            int moneyBefore = bootstrap.Finances.Money;

            // ── 8. 녹고 → 조합되고 → 벨트로 올라가 → 판매기에서 팔릴 때까지 ──
            RunUntil(() => vendor.SoldCount >= oreAmount, 60f,
                     "용광로 → 조합기 → 수직 벨트 → 판매기 파이프라인이 끝나지 않았다");

            int expectedRevenue = oreAmount * PriceTable.SellPrice(ItemType.AlloyCopperIron);
            Debug.Log($"[검증] 5~8단계 — 용광로 → 조합기(구리철 합금) → 수직 벨트 → 판매기\n" +
                      $"        판매기: 누적 {vendor.SoldCount}개 / {vendor.Revenue:N0}원 (목표 {oreAmount}개 / {expectedRevenue:N0}원)\n" +
                      $"        소지금 {moneyBefore} → {bootstrap.Finances.Money}\n" +
                      $"        용광로 잔여 — 구리: 광석 {furnaceCopper.OreBuffer.TotalCount()} 녹은금속 {furnaceCopper.MoltenAmount}, " +
                      $"철: 광석 {furnaceIron.OreBuffer.TotalCount()} 녹은금속 {furnaceIron.MoltenAmount}\n" +
                      $"        조합기 버퍼 {combiner.OutputBuffer.TotalCount()}, 벨트 위 잔여 {Net.ItemCount}개");

            Assert.AreEqual(oreAmount, vendor.SoldCount, "투입한 광석 전량이 합금으로 안 팔렸다");
            Assert.AreEqual(expectedRevenue, vendor.Revenue);
            Assert.AreEqual(moneyBefore + expectedRevenue, bootstrap.Finances.Money);
            Assert.AreEqual(0, furnaceCopper.OreBuffer.TotalCount() + furnaceCopper.MoltenAmount, "구리 용광로에 남은 게 있다");
            Assert.AreEqual(0, furnaceIron.OreBuffer.TotalCount() + furnaceIron.MoltenAmount, "철 용광로에 남은 게 있다");
            yield return null;
        }
    }
}
