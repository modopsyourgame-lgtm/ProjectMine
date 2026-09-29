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
    /// 2d-1 통합 — SPEC 15장이 완성한다는 자동화 한 바퀴를 전부 이어서 확인한다:
    /// 광산 깊은 곳 추출기 → 컨베이어 → 적재장 → 레일(수레 이동) → 하역장 → 컨베이어 →
    /// 정밀 컨베이어(한 광종만 분리, 수직 벨트로 지상까지) → 판매기(분리된 광종) / 상자(나머지).
    ///
    /// 각 구간 자체의 세부 규칙(레일 연결, 수레 탑승, 병합·분산 등)은 RailCartTests·ConveyorTests 등에서
    /// 이미 낱낱이 검증한다 — 여기서는 "이어 붙였을 때도 맞물리는가" 만 본다.
    /// </summary>
    public class VendorIntegrationTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        ConveyorNetwork Net => bootstrap.Yard.Conveyors;
        Inventory Inv => bootstrap.Inventory;

        // 암반층 A(깊이 10~11) 아래 — "광산 깊은 곳" 이라 부를 수 있는 최소 기준.
        // 추출기 몸통은 광맥 원점보다 VeinSize(3)만큼 얕게 서므로, 이 값이어야 몸통도 여전히 암반층 A 아래다.
        const int TestDepth = 18;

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
        void Carve2(Vector3Int c) { Carve(c); Carve(c + Vector3Int.up); }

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

        List<Vector3Int> LayRail(Vector3Int from, Facing dir, int length)
        {
            var cells = new List<Vector3Int>(length);
            for (int i = 0; i < length; i++)
            {
                var c = from + dir.Delta() * i;
                Carve2(c);
                cells.Add(c);
            }
            foreach (var c in cells)
                Assert.IsTrue(Yard.Rails.Place(c, RailKind.Flat, dir), $"{c} 에 레일을 못 놓았다");
            World.FlushDirtyChunks();
            return cells;
        }

        const float Dt = 1f / 60f;

        void Run(float seconds)
        {
            int steps = Mathf.RoundToInt(seconds / Dt);
            for (int i = 0; i < steps; i++) Yard.Step(Dt);
        }

        /// <summary>
        /// 고정 시간을 추측해 굴리는 대신, 조건이 될 때까지(또는 상한 시간까지) 굴린다.
        /// 파이프라인 구간이 늘어나도(수직 리프트가 깊어지는 등) 시간을 다시 계산할 필요가 없다.
        /// </summary>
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
        public IEnumerator 추출기에서_판매기와_상자까지_전_구간이_이어진다()
        {
            // ── 1. 광산 깊은 곳 추출기 (가짜 광맥 — CanInstallExtractor 는 veinType 파라미터만 보고
            //     실제 월드 블록은 안 본다. 좌표를 완전히 통제하려고 이 방법을 쓴다) ──
            var veinOrigin = Cell(10, TestDepth, 10);
            Carve(Extractor.CellOf(veinOrigin));
            Inv.Add(ItemType.ExtractorLarge, 1);
            var extractor = Yard.InstallExtractor(veinOrigin, BlockType.CopperVein, ExtractorTier.Large);
            Assert.IsNotNull(extractor, "추출기를 못 놓았다");
            var produced = extractor.Produced;   // 구리
            var otherOre = ItemType.IronOre;      // "나머지" 역할 — 수레에 이미 실려 있던 다른 광종이라 치고 직접 넣는다
            Assert.AreNotEqual(produced, otherOre);

            // ── 2. 컨베이어 3칸 → 적재장 ──
            var extractorFoot = ConveyorSettings.CellOf(extractor.transform.position);
            var belt1 = LayBelt(extractorFoot + Facing.North.Delta(), Facing.North, 3);
            var loaderCell = extractorFoot + Facing.North.Delta() * 4;

            // ── 3. 레일 6칸 (loader 옆 끝 ↔ 반대쪽 끝) + 적재장·레버·하역장 ──
            var railStart = loaderCell + Facing.East.Delta();
            var rail = LayRail(railStart, Facing.East, 6);
            var railEnd = rail[rail.Count - 1];

            Carve2(loaderCell);
            Inv.Add(ItemType.Loader, 1);
            var loader = Yard.InstallDock(loaderCell, Facing.East, DockMode.Load);
            Assert.IsNotNull(loader, "적재장을 못 놓았다");

            Inv.Add(ItemType.Lever, 1);
            var leverCell = railEnd + Facing.East.Delta();
            Carve2(leverCell);
            var lever = Yard.InstallLever(leverCell, Facing.West);
            Assert.IsNotNull(lever, "레버를 못 놓았다");

            var dockCell = railEnd + Facing.South.Delta();
            Carve2(dockCell);
            Inv.Add(ItemType.Dock, 1);
            var dock = Yard.InstallDock(dockCell, Facing.North, DockMode.Unload);
            Assert.IsNotNull(dock, "하역장을 못 놓았다");

            // ── 4. 수레를 적재장 쪽 끝에 세우고, 벨트로 구리를 흘려보내 싣는다. 철은 이미 실려 있던 것으로 친다 ──
            Inv.Add(ItemType.Minecart, 1);
            Assert.IsTrue(Yard.InstallCart(railStart), "수레를 레일에 못 놓았다");
            Yard.Cart.Inventory.Add(otherOre, 5);

            const int copperAmount = 8;
            extractor.Inventory.Add(produced, copperAmount);
            // 목표량이 실리거나(정상) 파이프라인이 완전히 비었는데도 목표에 못 미치면(비정상) 멈춘다 —
            // 고정 시간을 추측하지 않으므로 벨트 길이가 바뀌어도 이 줄을 다시 계산할 필요가 없다.
            RunUntil(() => Yard.Cart.Inventory.TotalCount(produced) >= copperAmount
                        || (extractor.Inventory.TotalCount() == 0 && Net.ItemCount == 0),
                     20f, "추출기 → 벨트 → 적재장 파이프라인이 끝나지 않았다");

            int loadedCopper = Yard.Cart.Inventory.TotalCount(produced);

            // 추출기는 "설치된" 채로 남아 있으면 그 뒤로도 계속 자기 속도(대형=초당 0.1개)로 산출해
            // 벨트1 로 흘려보낸다 — 수레가 적재장을 떠난 뒤(5단계)에는 갈 곳이 없어(적재장은 "수레가
            // 서 있을 때만" 받는다) 벨트1 의 3칸이 그 나머지로 다시 채워진다. **버퍼를 가득 채우는
            // 시도는 틀렸다** — Yard.Step 은 버퍼 상태와 무관하게 추출기를 매 프레임 계속 드레인
            // 시도하므로(DrainToConveyor), 가득 채우면 오히려 3칸을 즉시 다시 메운다. 이 통합
            // 테스트가 보려는 건 6단계(하역장 이후)지 추출기의 끝없는 산출이 아니므로, 아예 철거해
            // Yard.Step 의 순회 목록에서 빼 버린다 — 그래야 6단계 판정(Net.ItemCount == 0)이
            // 벨트1 의 유령 재입고를 절대 못 만난다.
            Assert.IsTrue(Yard.RemoveExtractor(extractor), "추출기를 못 치웠다 — 인벤 자리 부족?");

            Debug.Log($"[검증] 1~4단계 — 추출기 → 벨트 → 적재장 → 수레 (추출기는 이제 철거했다)\n" +
                      $"        수레: {produced} {loadedCopper}개(목표 {copperAmount}), {otherOre} {Yard.Cart.Inventory.TotalCount(otherOre)}개(직접 실음)\n" +
                      $"        벨트 위 잔여 {Net.ItemCount}개");
            Assert.GreaterOrEqual(loadedCopper, copperAmount - 1, "적재장이 구리를 거의 못 실었다");

            // ── 5. 레버를 당겨 수레를 하역장 쪽 끝으로 보낸다 ──
            Assert.IsTrue(Yard.PullLever(lever, null, out string pullWhy), pullWhy);
            float travelCap = rail.Count / Yard.Cart.railSpeed + 3f;
            RunUntil(() => !Yard.Cart.IsTraveling, travelCap, "수레가 하역장 쪽 끝에 도착하지 못했다");

            // ── 6. 하역장 → 벨트 → 정밀 컨베이어(구리만 분리) → 수직 벨트로 지상까지 → 판매기 / 나머지는 상자 ──
            var afterDock = dockCell + Facing.South.Delta();
            var belt2 = LayBelt(afterDock, Facing.South, 2);
            var precisionCell = afterDock + Facing.South.Delta() * 2;
            Carve(precisionCell);   // LayBelt 는 자기가 놓은 2칸만 파낸다 — 그다음 칸은 직접 파야 한다
            Assert.GreaterOrEqual(Net.Place(precisionCell, ConveyorKind.PrecisionLeft, Facing.South, true), 0,
                                  "정밀 컨베이어를 못 놓았다");
            Net.SetFilter(precisionCell, produced);

            // 직진(나머지=철) 쪽 — 상자
            var straightBoxCell = precisionCell + Facing.South.Delta();
            Carve(straightBoxCell);
            Inv.Add(ItemType.StorageBox, 1);
            var box = Yard.InstallBox(straightBoxCell);
            Assert.IsNotNull(box, "상자를 못 놓았다");

            // 갈라지는(지정=구리) 쪽 — 수직 벨트를 쌓아 지상(y=0)까지 올린 뒤 그 자리에 판매기.
            // PrecisionLeft + facing=South 이면 Left() = East 가 갈라지는 쪽이다.
            var sideColumn = precisionCell + Facing.East.Delta();
            int liftSteps = -sideColumn.y;   // y=0 까지 한 칸씩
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

            int moneyBefore = bootstrap.Finances.Money;

            // 수레가 완전히 비고 벨트망에도 아무것도 안 남을 때까지 — 수직 구간이 얼마나 길어지든
            // (liftSteps 는 깊이에 따라 달라진다) 이 조건 하나로 끝을 판단한다.
            bool drained = false;
            for (int i = 0; i < Mathf.CeilToInt(30f / Dt); i++)
            {
                if (Yard.Cart.Inventory.TotalCount(produced) == 0 && Yard.Cart.Inventory.TotalCount(otherOre) == 0
                    && Net.ItemCount == 0)
                { drained = true; break; }
                Yard.Step(Dt);
            }
            if (!drained)
            {
                var stuck = new System.Text.StringBuilder("[검증] 6단계가 30초 안에 안 끝났다 — 벨트망 스냅샷" + System.Environment.NewLine);
                foreach (int i in Net.AliveIndices())
                    if (Net.ItemOn(i) != ItemType.None)
                        stuck.AppendLine($"        {Net.CellOf(i)} 종류={Net.KindOf(i)} 실림={Net.ItemOn(i)} 진행={Net.ProgressOf(i):0.00} 필터={Net.FilterOf(i)}");
                Debug.Log(stuck.ToString());
                Debug.Log($"[검증] 수레 잔여 구리 {Yard.Cart.Inventory.TotalCount(produced)} 철 {Yard.Cart.Inventory.TotalCount(otherOre)}, " +
                          $"벨트 위 전체 {Net.ItemCount}개, 상자(구리/철) {box.Inventory.TotalCount(produced)}/{box.Inventory.TotalCount(otherOre)}, " +
                          $"판매기 누적 {vendor.SoldCount}개, precisionCell={precisionCell} sideColumn={sideColumn} vendorCell={vendorCell} liftSteps={liftSteps}");
            }
            Assert.IsTrue(drained, "하역장 → 정밀 컨베이어 → 판매기/상자 파이프라인이 30초 안에 끝나지 않았다 (위 스냅샷 참고)");

            int expectedRevenue = loadedCopper * PriceTable.SellPrice(produced);
            Debug.Log($"[검증] 5~6단계 — 수레 이동 → 하역장 → 정밀 분류 → 판매기/상자\n" +
                      $"        판매기: 누적 {vendor.SoldCount}개 / {vendor.Revenue:N0}원 (목표 {loadedCopper}개 / {expectedRevenue:N0}원)\n" +
                      $"        소지금 {moneyBefore} → {bootstrap.Finances.Money}\n" +
                      $"        상자(철) {box.Inventory.TotalCount(otherOre)}개(목표 5), 상자(구리) {box.Inventory.TotalCount(produced)}개(0이어야 한다)\n" +
                      $"        수레 잔여 구리 {Yard.Cart.Inventory.TotalCount(produced)}, 철 {Yard.Cart.Inventory.TotalCount(otherOre)}\n" +
                      $"        벨트 위 잔여 {Net.ItemCount}개");

            Assert.AreEqual(loadedCopper, vendor.SoldCount, "적재된 구리 전량이 판매기에서 안 팔렸다");
            Assert.AreEqual(expectedRevenue, vendor.Revenue);
            Assert.AreEqual(moneyBefore + expectedRevenue, bootstrap.Finances.Money);
            Assert.AreEqual(5, box.Inventory.TotalCount(otherOre), "나머지 광종(철)이 상자로 안 갔다");
            Assert.AreEqual(0, box.Inventory.TotalCount(produced), "지정 광종(구리)이 상자로 새어 나갔다 — 분류가 깨졌다");
            Assert.AreEqual(0, Yard.Cart.Inventory.TotalCount(produced) + Yard.Cart.Inventory.TotalCount(otherOre),
                            "수레에 아직 짐이 남아 있다 — 하역이 덜 됐다");
            yield return null;
        }
    }
}
