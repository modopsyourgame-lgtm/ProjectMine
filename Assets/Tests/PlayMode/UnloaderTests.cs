using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Save;
using ProjectMine.UI;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 2e-2 후속 언로더(SPEC 19장) — 저장고 → 컨베이어 출력. 저장고 자체는 내보내지 않고, 붙은 언로더가 앞쪽 벨트로 꺼내 준다.
    /// 꺼내기(용량 티어 셋)·지정/미지정·출구가 막힐 때 보존·저장고가 아닌 기계 옆·여러 저장고/여러 언로더 규칙·속도 실측·
    /// R 회전과 고스트/실물 방향·설치/철거/E 창/조준 우선순위·세이브·상점·통합(컨테이너 → 언로더 → 용광로 → 주조기 → 판매기)·성능.
    /// </summary>
    public class UnloaderTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        string savePath;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        RailNetwork Rails => bootstrap.Yard.Rails;
        ConveyorNetwork Net => bootstrap.Yard.Conveyors;
        Minecart Cart => bootstrap.Cart;
        Inventory Inv => bootstrap.Inventory;
        Hotbar Bar => bootstrap.Hotbar;
        PlacementGhost Ghost => bootstrap.Yard.Ghost;
        ProjectMine.Player.SurfaceInteractor Interactor => bootstrap.Interactor;

        const int TestDepth = 6;
        const float Dt = 1f / 60f;
        static readonly string NL = System.Environment.NewLine;

        static readonly StorageTier[] Tiers = { StorageTier.Box, StorageTier.Vault, StorageTier.Container };
        static readonly Facing[] AllFacings = { Facing.North, Facing.East, Facing.South, Facing.West };

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = Dt;
            savePath = Path.Combine(Path.GetTempPath(), $"projectmine-unloader-{Random.Range(100000, 999999)}.json");

            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            bootstrap.PlayerController.enabled = false;
            bootstrap.Miner.enabled = false;        // 조준은 AimRig 가 직접 굴린다
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
            bootstrap.Yard.enabled = false;         // 시간은 Step 으로 직접 민다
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

        // ── 무대 ────────────────────────────────────────────────────────────

        Vector3Int Cell(int x, int depth, int z) => new Vector3Int(x, WorldSettings.YOfDepth(depth), z);
        Vector3Int Ground(int offset, int dz = 0) => new Vector3Int((int)SurfaceWorld.ValleyX + offset, 0, (int)SurfaceWorld.LaneZ + dz);
        void Carve(Vector3Int c) => World.SetBlock(c.x, c.y, c.z, BlockType.Air);
        void Carve2(Vector3Int c) { Carve(c); Carve(c + Vector3Int.up); }

        /// <summary>땅속 칸이면 사람 키 2칸을 판다. 지상(y ≥ 0)은 파지 않는다 — 복셀이 아니다.</summary>
        void Prep(Vector3Int c) { if (c.y < 0) Carve2(c); }

        void RunDt(float seconds, float dt)
        {
            int steps = Mathf.RoundToInt(seconds / dt);
            for (int i = 0; i < steps; i++) Yard.Step(dt);
        }

        void Run(float seconds) => RunDt(seconds, Dt);

        void RunUntil(System.Func<bool> done, float maxSeconds, string timeout)
        {
            int steps = Mathf.CeilToInt(maxSeconds / Dt);
            for (int i = 0; i < steps; i++)
            {
                if (done()) return;
                Yard.Step(Dt);
            }
            Assert.IsTrue(done(), $"{timeout} ({maxSeconds:0}초 안에 끝나지 않았다)");
        }

        StorageBox PutStorage(Vector3Int cell, StorageTier tier)
        {
            Prep(cell);
            Inv.Add(ItemDatabase.ItemOf(tier), 1);
            bool ok = Yard.CanInstallBox(cell, out var why);
            var box = Yard.InstallBox(cell, 0f, -1, tier);
            Assert.IsTrue(ok && box != null, $"{cell} 에 {StorageSpec.DisplayName(tier)} 를 못 놓았다: {why}");
            return box;
        }

        Unloader PutUnloader(Vector3Int cell, Facing facing)
        {
            Prep(cell);
            Inv.Add(ItemType.Unloader, 1);
            bool ok = Yard.CanInstallUnloader(cell, out var why);
            var u = Yard.InstallUnloader(cell, facing);
            Assert.IsTrue(ok && u != null, $"{cell} 에 언로더를 못 놓았다: {why}");
            return u;
        }

        List<Vector3Int> BeltLine(Vector3Int from, Facing dir, int n)
        {
            var cells = new List<Vector3Int>();
            for (int i = 0; i < n; i++)
            {
                var c = from + dir.Delta() * i;
                Prep(c);
                Assert.GreaterOrEqual(Net.Place(c, ConveyorKind.Straight, dir, true), 0, $"{c} 에 벨트를 못 놓았다");
                cells.Add(c);
            }
            return cells;
        }

        struct Line
        {
            public StorageBox Src;
            public Unloader U;
            public Vector3Int UCell;
            public List<Vector3Int> Belt;
            public StorageBox Sink;
        }

        /// <summary>저장고 → 언로더 → 벨트 beltLength 칸 → 받는 저장고, 한 줄. 방향은 dir 하나로 정해진다.</summary>
        Line BuildLine(Vector3Int srcCell, StorageTier tier, Facing dir, int beltLength, StorageTier sinkTier = StorageTier.Container)
        {
            var src = PutStorage(srcCell, tier);
            var uCell = srcCell + dir.Delta();
            var u = PutUnloader(uCell, dir);
            var belt = BeltLine(uCell + dir.Delta(), dir, beltLength);
            var sink = PutStorage(belt[belt.Count - 1] + dir.Delta(), sinkTier);
            return new Line { Src = src, U = u, UCell = uCell, Belt = belt, Sink = sink };
        }

        /// <summary>벨트 위에 실려 있는 type 의 개수(None 이면 전부).</summary>
        int OnBelts(ItemType type = ItemType.None)
        {
            int n = 0;
            foreach (int i in Net.AliveIndices())
            {
                var item = Net.ItemOn(i);
                if (item == ItemType.None) continue;
                if (type == ItemType.None || item == type) n++;
            }
            return n;
        }

        static void Click(Button button)
        {
            ExecuteEvents.Execute(button.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
        }

        IEnumerator AdvancePastDemolitionDelay()
        {
            int frames = Mathf.CeilToInt(Interactor.demolitionDelaySeconds / Dt) + 1;
            for (int i = 0; i < frames; i++) yield return null;
            Interactor.TickPendingRemovals();
        }

        /// <summary>핫바 0번 칸에 언로더를 stock 개 넣고 고른다.</summary>
        void HoldUnloader(int stock)
        {
            Inv.SetSlot(0, ItemType.Unloader, stock);
            Bar.Select(0);
        }

        // ── 1. 꺼내기 ────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 언로더가_저장고에서_꺼내_앞_컨베이어로_내보낸다_세_티어()
        {
            var sb = new StringBuilder("[검증] 저장고 → 언로더 → 벨트 5칸 → 받는 컨테이너 (구리 25개, 30초)" + NL);
            int row = 0;
            foreach (var tier in Tiers)
            {
                var line = BuildLine(Cell(10, TestDepth, 10 + row * 4), tier, Facing.East, 5);
                row++;
                line.Src.Inventory.Add(ItemType.CopperOre, 25);

                Run(30f);

                int atSink = line.Sink.Inventory.TotalCount(ItemType.CopperOre);
                sb.AppendLine($"        {StorageSpec.DisplayName(tier),-4} {StorageSpec.SlotCount(tier),3}칸 → 저장고에 남음 {line.Src.Inventory.TotalCount()} / 받는 곳 {atSink} / 벨트 위 {OnBelts()} / 언로더가 꺼낸 개수 {line.U.Moved}");

                Assert.AreEqual(0, line.Src.Inventory.TotalCount(), $"{tier}: 저장고에서 다 안 꺼냈다");
                Assert.AreEqual(25, atSink, $"{tier}: 받는 곳에 25개가 안 닿았다");
                Assert.AreEqual(25, line.U.Moved);
                Assert.AreEqual(0, OnBelts(), "벨트에 남았다");
            }
            Debug.Log(sb.ToString());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 저장고_자체는_붙은_벨트로_아무것도_내보내지_않는다()
        {
            // SPEC 19장 전제 — 언로더 없이는 출력이 없다. 저장고 옆(끝이 아니라 시작)에 벨트가 붙어 있어도 안 나간다.
            var src = PutStorage(Cell(10, TestDepth, 10), StorageTier.Container);
            var belt = BeltLine(Cell(11, TestDepth, 10), Facing.East, 4);
            var sink = PutStorage(Cell(15, TestDepth, 10), StorageTier.Box);
            src.Inventory.Add(ItemType.CopperOre, 50);

            Run(20f);

            Debug.Log($"[검증] 언로더 없는 저장고 → 벨트: 저장고 {src.Inventory.TotalCount()}개 그대로, 받는 곳 {sink.Inventory.TotalCount()}, 벨트 {OnBelts()}");
            Assert.AreEqual(50, src.Inventory.TotalCount());
            Assert.AreEqual(0, sink.Inventory.TotalCount());
            Assert.AreEqual(0, OnBelts());
            yield return null;
        }

        // ── 2. 지정 ──────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 지정한_종류만_꺼내고_지정을_바꾸거나_해제하면_그대로_따라간다()
        {
            var line = BuildLine(Cell(10, TestDepth, 10), StorageTier.Container, Facing.East, 5);
            var inv = line.Src.Inventory;
            inv.Add(ItemType.CopperOre, 10);
            inv.Add(ItemType.IronOre, 10);
            inv.Add(ItemType.GoldOre, 10);
            inv.Add(ItemType.DiamondOre, 10);

            Assert.IsTrue(Yard.SetUnloaderFilter(line.U, ItemType.IronOre));
            Assert.AreEqual(ItemType.IronOre, line.U.Filter);
            Run(25f);
            var sb = new StringBuilder("[검증] 언로더 지정" + NL);
            sb.AppendLine($"        철 지정 → 받는 곳 철 {line.Sink.Inventory.TotalCount(ItemType.IronOre)} 구리 {line.Sink.Inventory.TotalCount(ItemType.CopperOre)} 금 {line.Sink.Inventory.TotalCount(ItemType.GoldOre)} 다이아 {line.Sink.Inventory.TotalCount(ItemType.DiamondOre)} / 저장고에 남음 구리 {inv.TotalCount(ItemType.CopperOre)} 철 {inv.TotalCount(ItemType.IronOre)} 금 {inv.TotalCount(ItemType.GoldOre)} 다이아 {inv.TotalCount(ItemType.DiamondOre)}");
            Assert.AreEqual(10, line.Sink.Inventory.TotalCount(ItemType.IronOre));
            Assert.AreEqual(10, line.Sink.Inventory.TotalCount(), "철 말고 다른 것이 나갔다");
            Assert.AreEqual(0, inv.TotalCount(ItemType.IronOre));
            Assert.AreEqual(10, inv.TotalCount(ItemType.CopperOre), "지정하지 않은 구리가 줄었다");
            Assert.AreEqual(10, inv.TotalCount(ItemType.GoldOre));
            Assert.AreEqual(10, inv.TotalCount(ItemType.DiamondOre));

            // 다른 종류로 바꾸면 곧바로 그것만
            Assert.IsTrue(Yard.SetUnloaderFilter(line.U, ItemType.GoldOre));
            Run(25f);
            sb.AppendLine($"        금으로 바꿈 → 받는 곳 금 {line.Sink.Inventory.TotalCount(ItemType.GoldOre)}, 저장고 금 {inv.TotalCount(ItemType.GoldOre)}");
            Assert.AreEqual(10, line.Sink.Inventory.TotalCount(ItemType.GoldOre));
            Assert.AreEqual(10, inv.TotalCount(ItemType.CopperOre));

            // 해제하면 나머지를 전부 (구리 → 다이아몬드 순)
            Assert.IsTrue(Yard.SetUnloaderFilter(line.U, ItemType.None));
            Run(40f);
            sb.AppendLine($"        해제 → 저장고 남은 것 {inv.TotalCount()}개, 받는 곳 총 {line.Sink.Inventory.TotalCount()}개");
            Assert.AreEqual(0, inv.TotalCount(), "해제했는데 남았다");
            Assert.AreEqual(40, line.Sink.Inventory.TotalCount());
            Assert.AreEqual(10, line.Sink.Inventory.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(10, line.Sink.Inventory.TotalCount(ItemType.DiamondOre));

            // 벨트를 탈 수 없는 것은 지정할 수 없다 — 지정이 그대로 남는다
            Assert.IsTrue(Yard.SetUnloaderFilter(line.U, ItemType.IronIngot));
            Assert.IsFalse(Yard.SetUnloaderFilter(line.U, ItemType.Vendor), "설치물이 지정됐다");
            Assert.IsFalse(Yard.SetUnloaderFilter(line.U, ItemType.WoodPickaxe), "곡괭이가 지정됐다");
            Assert.AreEqual(ItemType.IronIngot, line.U.Filter, "거부된 지정이 값을 바꿨다");
            Debug.Log(sb.ToString());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 미지정이면_벨트를_탈_수_있는_종류를_순서대로_전부_꺼낸다_주괴도_나간다()
        {
            var line = BuildLine(Cell(10, TestDepth, 10), StorageTier.Container, Facing.East, 5);
            var inv = line.Src.Inventory;
            // 일부러 섞어서 넣는다 — 꺼내는 순서는 ItemDatabase.FilterableItems 순서(구리 · 철 · 금 · 사금 · 다이아 · 에메랄드 · 주괴 …)
            inv.Add(ItemType.IronIngot, 5);
            inv.Add(ItemType.DiamondOre, 5);
            inv.Add(ItemType.CopperOre, 5);
            inv.Add(ItemType.GoldDust, 5);
            Assert.AreEqual(ItemType.None, line.U.Filter);

            var order = new List<string>();
            int last = 0;
            var before = new Dictionary<ItemType, int>();
            foreach (var t in new[] { ItemType.CopperOre, ItemType.GoldDust, ItemType.DiamondOre, ItemType.IronIngot }) before[t] = 5;
            for (int step = 0; step < Mathf.CeilToInt(60f / Dt) && line.U.Moved < 20; step++)
            {
                Yard.Step(Dt);
                if (line.U.Moved == last) continue;
                last = line.U.Moved;
                foreach (var t in new List<ItemType>(before.Keys))
                {
                    int now = inv.TotalCount(t);
                    if (now < before[t]) { order.Add(ItemDatabase.DisplayName(t)); before[t] = now; }
                }
            }
            Run(10f);   // 벨트에 남은 것까지

            Debug.Log($"[검증] 미지정 언로더 — 꺼낸 순서 {string.Join(" ", order)}{NL}        받는 곳: 구리 {line.Sink.Inventory.TotalCount(ItemType.CopperOre)} 사금 {line.Sink.Inventory.TotalCount(ItemType.GoldDust)} 다이아 {line.Sink.Inventory.TotalCount(ItemType.DiamondOre)} 철 주괴 {line.Sink.Inventory.TotalCount(ItemType.IronIngot)}");
            Assert.AreEqual(20, order.Count);
            for (int i = 0; i < 5; i++) Assert.AreEqual("구리", order[i], $"{i + 1}번째가 구리가 아니다");
            for (int i = 5; i < 10; i++) Assert.AreEqual("사금", order[i], $"{i + 1}번째가 사금이 아니다");
            for (int i = 10; i < 15; i++) Assert.AreEqual("다이아몬드", order[i]);
            for (int i = 15; i < 20; i++) Assert.AreEqual("철 주괴", order[i], "주괴는 마지막이다(광석 6종 다음)");
            Assert.AreEqual(0, inv.TotalCount(), "다 안 꺼냈다");
            Assert.AreEqual(5, line.Sink.Inventory.TotalCount(ItemType.IronIngot), "주괴가 나가지 않았다 — 저장고에 갇힌 주괴의 출구가 생겨야 한다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 지정한_종류가_저장고에_없으면_가만히_있고_아무것도_잃지_않는다()
        {
            var line = BuildLine(Cell(10, TestDepth, 10), StorageTier.Vault, Facing.East, 4);
            line.Src.Inventory.Add(ItemType.CopperOre, 30);
            Assert.IsTrue(Yard.SetUnloaderFilter(line.U, ItemType.DiamondOre));

            Run(20f);

            Debug.Log($"[검증] 지정 종류(다이아몬드)가 없는 저장고 — 저장고 {line.Src.Inventory.TotalCount()}개 그대로, 받는 곳 {line.Sink.Inventory.TotalCount()}, 벨트 {OnBelts()}, 꺼냄 {line.U.Moved}");
            Assert.AreEqual(30, line.Src.Inventory.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(0, line.Sink.Inventory.TotalCount());
            Assert.AreEqual(0, OnBelts());
            Assert.AreEqual(0, line.U.Moved);

            // 그 종류가 들어오는 순간 나가기 시작한다
            line.Src.Inventory.Add(ItemType.DiamondOre, 3);
            Run(10f);
            Assert.AreEqual(3, line.Sink.Inventory.TotalCount(ItemType.DiamondOre));
            Assert.AreEqual(30, line.Src.Inventory.TotalCount(ItemType.CopperOre), "구리는 그대로여야 한다");
            yield return null;
        }

        // ── 3. 막힘 / 연결 ───────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 출구가_막히면_더_꺼내지_않고_아이템은_전부_보존되며_풀리면_다시_흐른다()
        {
            var line = BuildLine(Cell(10, TestDepth, 10), StorageTier.Container, Facing.East, 4, StorageTier.Box);
            line.Sink.Inventory.Add(ItemType.IronOre, 2000);   // 상자 20칸 x 100 = 가득 — 구리가 들어갈 자리가 없다
            Assert.AreEqual(0, line.Sink.Inventory.Add(ItemType.CopperOre, 1), "무대: 받는 곳이 가득 차지 않았다");
            line.Src.Inventory.Add(ItemType.CopperOre, 30);

            Run(30f);

            int srcAfter = line.Src.Inventory.TotalCount(ItemType.CopperOre);
            int onBelt = OnBelts(ItemType.CopperOre);
            Debug.Log($"[검증] 출구 막힘 — 30초 뒤 저장고 {srcAfter} / 벨트 {onBelt} / 받는 곳 구리 {line.Sink.Inventory.TotalCount(ItemType.CopperOre)} / 크레딧 {line.U.Credit:0.00}");
            Assert.AreEqual(4, onBelt, "벨트 4칸에 하나씩 서 있어야 한다");
            Assert.AreEqual(26, srcAfter, "벨트가 받은 4개만 빠져야 한다 — 언로더 안에 쌓이거나 사라지면 안 된다");
            Assert.AreEqual(30, srcAfter + onBelt, "총량이 안 맞는다(아이템이 사라졌거나 생겼다)");
            Assert.AreEqual(4, line.U.Moved);
            Assert.LessOrEqual(line.U.Credit, 1.0001f, "막힌 동안 크레딧이 1 을 넘어 쌓였다(풀리면 몰아서 나간다)");

            // 더 기다려도 그대로 — 멈춘 것이지 새어 나가는 것이 아니다
            Run(60f);
            Assert.AreEqual(26, line.Src.Inventory.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(4, OnBelts(ItemType.CopperOre));
            Assert.AreEqual(0, line.Sink.Inventory.TotalCount(ItemType.CopperOre));

            // 자리를 내면 다시 흐른다 — 처음 1초에 벨트 한계(초당 2개)를 넘겨 몰아서 나가지 않는다
            line.Sink.Inventory.Remove(ItemType.IronOre, 100);
            int delivered0 = line.Sink.Inventory.TotalCount(ItemType.CopperOre);
            int moved0 = line.U.Moved;
            Run(1f);
            int deliveredFirstSecond = line.Sink.Inventory.TotalCount(ItemType.CopperOre) - delivered0;
            int movedFirstSecond = line.U.Moved - moved0;
            Debug.Log($"[검증] 막힘이 풀린 첫 1초 — 받는 곳에 {deliveredFirstSecond}개, 새로 꺼낸 {movedFirstSecond}개 (벨트 한계 초당 2개)");
            Assert.LessOrEqual(movedFirstSecond, 3, "풀린 뒤 한꺼번에 몰아서 꺼냈다");
            Assert.LessOrEqual(deliveredFirstSecond, 6, "벨트 한계를 넘겨 들어갔다");

            Run(30f);
            Assert.AreEqual(0, line.Src.Inventory.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(30, line.Sink.Inventory.TotalCount(ItemType.CopperOre), "풀린 뒤 30개가 다 도착하지 않았다");
            Assert.AreEqual(1900, line.Sink.Inventory.TotalCount(ItemType.IronOre));
            Assert.AreEqual(0, OnBelts());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 앞에_벨트가_없거나_벨트가_받지_않는_방향이면_아무것도_꺼내지_않는다()
        {
            var sb = new StringBuilder("[검증] 출구가 없는 언로더" + NL);

            // (1) 앞에 아무것도 없다
            var src1 = PutStorage(Cell(10, TestDepth, 10), StorageTier.Container);
            var u1 = PutUnloader(Cell(11, TestDepth, 10), Facing.East);
            src1.Inventory.Add(ItemType.CopperOre, 40);

            // (2) 앞 벨트가 언로더를 마주 본다 (뒤가 아니라 앞이 언로더 쪽)
            var src2 = PutStorage(Cell(10, TestDepth, 14), StorageTier.Container);
            var u2 = PutUnloader(Cell(11, TestDepth, 14), Facing.East);
            BeltLine(Cell(12, TestDepth, 14), Facing.West, 1);   // 서쪽을 보는 벨트 — 입력(뒤)은 동쪽이다
            src2.Inventory.Add(ItemType.CopperOre, 40);

            // (3) 앞 벨트가 옆으로 지나간다 (북쪽을 보는 직진 — 입력은 남쪽 칸이지 언로더가 아니다)
            var src3 = PutStorage(Cell(10, TestDepth, 18), StorageTier.Container);
            var u3 = PutUnloader(Cell(11, TestDepth, 18), Facing.East);
            BeltLine(Cell(12, TestDepth, 18), Facing.North, 1);
            src3.Inventory.Add(ItemType.CopperOre, 40);

            // (4) 앞이 병합 컨베이어 — 병합은 밀어넣기를 받지 않고 스스로 당겨온다(12장). 추출기·하역장과 같다
            var src4 = PutStorage(Cell(10, TestDepth, 22), StorageTier.Container);
            var u4 = PutUnloader(Cell(11, TestDepth, 22), Facing.East);
            var mergeCell = Cell(12, TestDepth, 22);
            Carve2(mergeCell);
            Assert.GreaterOrEqual(Net.Place(mergeCell, ConveyorKind.Merge, Facing.East, true), 0, "무대: 병합 컨베이어");
            src4.Inventory.Add(ItemType.CopperOre, 40);

            Run(20f);

            foreach (var (name, src, u) in new[]
                     {
                         ("앞이 비어 있다", src1, u1), ("벨트가 마주 본다", src2, u2), ("벨트가 옆으로 지나간다", src3, u3), ("앞이 병합 컨베이어", src4, u4),
                     })
            {
                sb.AppendLine($"        {name,-18} 저장고 {src.Inventory.TotalCount()}개, 꺼냄 {u.Moved}");
                Assert.AreEqual(40, src.Inventory.TotalCount(), $"{name}: 저장고에서 빠졌다");
                Assert.AreEqual(0, u.Moved, name);
            }
            Assert.AreEqual(0, OnBelts(), "벨트로 새 나갔다");
            Debug.Log(sb.ToString());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 앞이_굽는_벨트여도_굽는_쪽_옆면이_언로더를_향하면_받는다()
        {
            // 대조군 — 위 테스트는 받지 않는 벨트만 봤다. 좌측 컨베이어는 **왼쪽 옆**에서 받는다(12장): 북쪽을 보는 좌측 벨트의 입력은 서쪽 칸이다.
            var src = PutStorage(Cell(10, TestDepth, 26), StorageTier.Box);
            var u = PutUnloader(Cell(11, TestDepth, 26), Facing.East);
            var curveCell = Cell(12, TestDepth, 26);
            Carve2(curveCell);
            Assert.GreaterOrEqual(Net.Place(curveCell, ConveyorKind.TurnLeft, Facing.North, true), 0, "무대: 좌측 컨베이어");
            var sink = PutStorage(Cell(12, TestDepth, 27), StorageTier.Box);   // 좌측 벨트가 북쪽으로 내보내는 자리
            src.Inventory.Add(ItemType.CopperOre, 6);

            Run(15f);

            Debug.Log($"[검증] 좌측 컨베이어(북쪽을 봄)가 서쪽 언로더에서 옆으로 받는다 — 저장고 {src.Inventory.TotalCount()}, 받는 곳 {sink.Inventory.TotalCount()}, 꺼냄 {u.Moved}");
            Assert.AreEqual(6, sink.Inventory.TotalCount(ItemType.CopperOre), "굽는 벨트가 옆면 입력을 못 받았다");
            Assert.AreEqual(6, u.Moved);
            Assert.AreEqual(0, src.Inventory.TotalCount());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 언로더를_향한_벨트는_끝에서_멈추고_아이템은_사라지지_않는다()
        {
            // SPEC 12·19장 — 언로더는 벨트가 넣는 곳이 아니다. SinkAtCell 이 null 이라 역압으로 선다.
            var beltStart = Cell(17, TestDepth, 10);
            var belt = BeltLine(beltStart, Facing.East, 3);        // 17,18,19 → 20 (언로더)
            var uCell = Cell(20, TestDepth, 10);
            var u = PutUnloader(uCell, Facing.North);              // 북쪽을 본다 — 앞에 벨트가 없다
            var box = PutStorage(Cell(21, TestDepth, 10), StorageTier.Box);   // 동쪽에 저장고 (꺼내는 곳)
            box.Inventory.Add(ItemType.CopperOre, 10);

            int injected = 0;
            for (int i = 0; i < 3; i++)
            {
                RunUntil(() => Net.TryInjectInto(belt[0], belt[0] - Vector3Int.right, ItemType.IronOre), 5f, "첫 벨트가 안 비었다");
                injected++;
                Run(1.2f);
            }
            Run(20f);

            Debug.Log($"[검증] 언로더로 향한 벨트 — 넣은 {injected}개, 벨트 위 {OnBelts()}개, 저장고 {box.Inventory.TotalCount()}개, 언로더 꺼냄 {u.Moved}");
            Assert.AreEqual(3, OnBelts(ItemType.IronOre), "벨트 끝에서 아이템이 사라졌다(또는 언로더가 받았다)");
            Assert.AreEqual(10, box.Inventory.TotalCount(), "저장고 내용이 바뀌었다");
            Assert.AreEqual(0, u.Moved);
            yield return null;
        }

        // ── 4. 저장고가 아닌 기계 옆 ──────────────────────────────────────────

        [UnityTest]
        public IEnumerator 저장고가_아닌_기계_옆에서는_동작하지_않는다_수레_추출기_용광로_주조기_조합기()
        {
            var sb = new StringBuilder("[검증] 저장고가 아닌 기계 뒤의 언로더 (뒤 = 서쪽, 앞 벨트 3칸 → 받는 상자)" + NL);
            int row = 0;

            // 각 줄: 기계(x=10) → 언로더(x=11, 동쪽) → 벨트 12~14 → 받는 상자(x=15)
            System.Func<Vector3Int, (Unloader u, StorageBox sink)> tail = machineCell =>
            {
                var u = PutUnloader(machineCell + Facing.East.Delta(), Facing.East);
                var belt = BeltLine(machineCell + Facing.East.Delta() * 2, Facing.East, 3);
                var sink = PutStorage(belt[belt.Count - 1] + Facing.East.Delta(), StorageTier.Box);
                return (u, sink);
            };

            // 추출기 — 광맥 원점을 그 칸에서 거꾸로 잡는다(가짜 광맥, SmelterIntegrationTests 와 같은 기법)
            var extractorCell = Cell(10, TestDepth, 10 + row++ * 5);
            Carve2(extractorCell);
            var origin = extractorCell - new Vector3Int(VeinDistribution.VeinSize / 2, VeinDistribution.VeinSize, VeinDistribution.VeinSize / 2);
            Inv.Add(ItemType.ExtractorLarge, 1);
            var extractor = Yard.InstallExtractor(origin, BlockType.CopperVein, ExtractorTier.Large);
            Assert.IsNotNull(extractor, "무대: 추출기를 못 놓았다");
            extractor.Inventory.Add(ItemType.CopperOre, 50);
            var (uE, sinkE) = tail(extractorCell);

            // 용광로
            var furnaceCell = Cell(10, TestDepth, 10 + row++ * 5);
            Prep(furnaceCell);
            Inv.Add(ItemType.Furnace, 1);
            var furnace = Yard.InstallFurnace(furnaceCell);
            Assert.IsNotNull(furnace);
            for (int i = 0; i < 30; i++) Assert.IsTrue(furnace.TryAcceptOre(ItemType.IronOre));
            var (uF, sinkF) = tail(furnaceCell);

            // 주조기 — 버퍼에 주괴를 직접 채운다(붙은 용광로가 없어 더 만들지도 않는다)
            var casterCell = Cell(10, TestDepth, 10 + row++ * 5);
            Prep(casterCell);
            Inv.Add(ItemType.Caster, 1);
            var caster = Yard.InstallCaster(casterCell);
            Assert.IsNotNull(caster);
            caster.Restore(ItemType.IronIngot, 50);
            var (uC, sinkC) = tail(casterCell);

            // 조합기
            var combinerCell = Cell(10, TestDepth, 10 + row++ * 5);
            Prep(combinerCell);
            Inv.Add(ItemType.Combiner, 1);
            var combiner = Yard.InstallCombiner(combinerCell);
            Assert.IsNotNull(combiner);
            combiner.Restore(ItemType.AlloyCopperIron, 50);
            var (uB, sinkB) = tail(combinerCell);

            // 수레 — 레일 한 칸 위에 서 있다
            var railCell = Cell(10, TestDepth, 10 + row++ * 5);
            Carve2(railCell);
            Assert.IsTrue(Rails.Place(railCell, RailKind.Flat, Facing.North), "무대: 레일");
            if (Inv.TotalCount(ItemType.Minecart) == 0) Inv.Add(ItemType.Minecart, 1);
            Assert.IsTrue(Yard.InstallCart(railCell), "무대: 수레를 못 놓았다");
            Cart.Inventory.Add(ItemType.CopperOre, 100);
            var (uK, sinkK) = tail(railCell);

            int furnaceOreBefore = furnace.OreBuffer.TotalCount() + furnace.MoltenAmount;
            Run(20f);

            sb.AppendLine($"        추출기 — 내용물 {extractor.Inventory.TotalCount()}개(50개 이상, 자연 산출만 늘어남), 언로더 꺼냄 {uE.Moved}, 받는 곳 {sinkE.Inventory.TotalCount()}");
            sb.AppendLine($"        용광로 — 광석+녹은금속 {furnace.OreBuffer.TotalCount() + furnace.MoltenAmount}(전 {furnaceOreBefore}), 꺼냄 {uF.Moved}, 받는 곳 {sinkF.Inventory.TotalCount()}");
            sb.AppendLine($"        주조기 — 버퍼 {caster.OutputBuffer.TotalCount()}개(50 그대로), 꺼냄 {uC.Moved}, 받는 곳 {sinkC.Inventory.TotalCount()}");
            sb.AppendLine($"        조합기 — 버퍼 {combiner.OutputBuffer.TotalCount()}개(50 그대로), 꺼냄 {uB.Moved}, 받는 곳 {sinkB.Inventory.TotalCount()}");
            sb.AppendLine($"        수레 — 인벤 {Cart.Inventory.TotalCount()}개(100 그대로), 꺼냄 {uK.Moved}, 받는 곳 {sinkK.Inventory.TotalCount()}");
            Debug.Log(sb.ToString());

            foreach (var (name, u, sink) in new[]
                     {
                         ("추출기", uE, sinkE), ("용광로", uF, sinkF), ("주조기", uC, sinkC), ("조합기", uB, sinkB), ("수레", uK, sinkK),
                     })
            {
                Assert.AreEqual(0, u.Moved, $"{name} 에서 꺼냈다");
                Assert.AreEqual(0, sink.Inventory.TotalCount(), $"{name} 뒤 언로더가 받는 곳에 아이템을 보냈다");
            }
            Assert.AreEqual(0, OnBelts(), "벨트에 뭔가 올라왔다");
            Assert.GreaterOrEqual(extractor.Inventory.TotalCount(ItemType.CopperOre), 50, "추출기 내용물이 줄었다");
            Assert.AreEqual(50, caster.OutputBuffer.TotalCount(ItemType.IronIngot), "주조기 버퍼가 줄었다");
            Assert.AreEqual(50, combiner.OutputBuffer.TotalCount(ItemType.AlloyCopperIron), "조합기 버퍼가 줄었다");
            Assert.AreEqual(100, Cart.Inventory.TotalCount(ItemType.CopperOre), "수레 인벤이 줄었다");
            Assert.AreEqual(0, UnloaderShape.IntakeCount(uE.IntakeMask) + UnloaderShape.IntakeCount(uF.IntakeMask)
                              + UnloaderShape.IntakeCount(uC.IntakeMask) + UnloaderShape.IntakeCount(uB.IntakeMask)
                              + UnloaderShape.IntakeCount(uK.IntakeMask), "저장고가 아닌 기계 쪽에 연결관이 생겼다");
            yield return null;
        }

        // ── 5. 여러 저장고 / 여러 언로더 ──────────────────────────────────────

        [UnityTest]
        public IEnumerator 저장고가_여럿_붙으면_번갈아_꺼내고_빈_저장고는_건너뛴다()
        {
            var sb = new StringBuilder("[검증] 저장고 셋(북·남·서)이 붙은 언로더(동쪽으로) — 꺼낸 순서" + NL);

            // 가운데 언로더(20,·,10) 동쪽으로. 북(z+1)·남(z-1)·서(x-1)에 상자, 벨트는 동쪽 4칸 → 받는 컨테이너
            System.Func<int, (StorageBox n, StorageBox s, StorageBox w, Unloader u, StorageBox sink)> build = z =>
            {
                var uCell = Cell(20, TestDepth, z);
                var n = PutStorage(uCell + Facing.North.Delta(), StorageTier.Box);
                var s = PutStorage(uCell + Facing.South.Delta(), StorageTier.Box);
                var w = PutStorage(uCell + Facing.West.Delta(), StorageTier.Box);
                var u = PutUnloader(uCell, Facing.East);
                var belt = BeltLine(uCell + Facing.East.Delta(), Facing.East, 4);
                var sink = PutStorage(belt[belt.Count - 1] + Facing.East.Delta(), StorageTier.Container);
                return (n, s, w, u, sink);
            };

            // (1) 셋 다 20개 — 북 → 남 → 서 → 북 … (방향 번호 순, 앞(동)은 뺀다)
            var a = build(10);
            foreach (var b in new[] { a.n, a.s, a.w }) b.Inventory.Add(ItemType.CopperOre, 20);
            Assert.AreEqual(0b1101, a.u.IntakeMask, "북(0)·남(2)·서(3) 비트");
            var seqA = TrackSources(a.u, new[] { a.n, a.s, a.w }, new[] { "북", "남", "서" }, 12);
            sb.AppendLine($"        셋 다 있음   {string.Join(" ", seqA)}");
            CollectionAssert.AreEqual(new[] { "북", "남", "서", "북", "남", "서", "북", "남", "서", "북", "남", "서" }, seqA);
            Run(30f);
            Assert.AreEqual(60, a.sink.Inventory.TotalCount(), "셋의 60개가 전부 도착해야 한다");
            Assert.AreEqual(0, a.n.Inventory.TotalCount() + a.s.Inventory.TotalCount() + a.w.Inventory.TotalCount());

            // (2) 남쪽이 비었다 — 북·서만 번갈아
            var b2 = build(18);
            b2.n.Inventory.Add(ItemType.CopperOre, 20);
            b2.w.Inventory.Add(ItemType.CopperOre, 20);
            var seqB = TrackSources(b2.u, new[] { b2.n, b2.s, b2.w }, new[] { "북", "남", "서" }, 8);
            sb.AppendLine($"        남쪽이 빔     {string.Join(" ", seqB)}");
            CollectionAssert.AreEqual(new[] { "북", "서", "북", "서", "북", "서", "북", "서" }, seqB);

            // (3) 철을 지정 — 철이 든 저장고(남·서)에서만 번갈아
            var c3 = build(26);
            c3.n.Inventory.Add(ItemType.CopperOre, 20);
            c3.s.Inventory.Add(ItemType.IronOre, 20);
            c3.w.Inventory.Add(ItemType.IronOre, 20);
            Assert.IsTrue(Yard.SetUnloaderFilter(c3.u, ItemType.IronOre));
            var seqC = TrackSources(c3.u, new[] { c3.n, c3.s, c3.w }, new[] { "북", "남", "서" }, 6);
            sb.AppendLine($"        철 지정       {string.Join(" ", seqC)}   (구리만 든 북쪽은 건너뛴다)");
            CollectionAssert.AreEqual(new[] { "남", "서", "남", "서", "남", "서" }, seqC);
            Assert.AreEqual(20, c3.n.Inventory.TotalCount(ItemType.CopperOre), "구리를 꺼냈다");
            Debug.Log(sb.ToString());
            yield return null;
        }

        /// <summary>언로더가 한 개 꺼낼 때마다 어느 저장고가 줄었는지 기록한다(한 Step 에 한 개씩이라 정확히 하나가 준다).</summary>
        List<string> TrackSources(Unloader u, StorageBox[] boxes, string[] names, int count)
        {
            var seq = new List<string>();
            var prev = new int[boxes.Length];
            for (int i = 0; i < boxes.Length; i++) prev[i] = boxes[i].Inventory.TotalCount();
            int last = u.Moved;
            for (int step = 0; step < Mathf.CeilToInt(120f / Dt) && seq.Count < count; step++)
            {
                Yard.Step(Dt);
                if (u.Moved == last) continue;
                last = u.Moved;
                for (int i = 0; i < boxes.Length; i++)
                {
                    int now = boxes[i].Inventory.TotalCount();
                    if (now < prev[i]) { seq.Add(names[i]); prev[i] = now; }
                }
            }
            return seq;
        }

        [UnityTest]
        public IEnumerator 앞쪽의_저장고는_꺼내는_곳이_아니다_연결관도_없다()
        {
            // 동쪽을 보는 언로더의 앞(동)에 저장고가 있으면 출구가 저장고라 아무 데로도 안 나간다 — 그 저장고에서 꺼내지도 않는다
            var uCell = Cell(20, TestDepth, 10);
            var front = PutStorage(uCell + Facing.East.Delta(), StorageTier.Box);
            var back = PutStorage(uCell + Facing.West.Delta(), StorageTier.Box);
            var u = PutUnloader(uCell, Facing.East);
            front.Inventory.Add(ItemType.CopperOre, 20);
            back.Inventory.Add(ItemType.IronOre, 20);

            Run(10f);

            Assert.AreEqual(UnloaderShape.IntakeCount(Yard.StorageMaskAround(uCell, Facing.East)), 1, "앞을 뺀 저장고는 서쪽 하나");
            Assert.AreEqual(0b1000, u.IntakeMask, "서쪽 비트만");
            Assert.IsTrue(u.IntakeVisible(Facing.West));
            Assert.IsFalse(u.IntakeVisible(Facing.East), "앞쪽에 연결관이 켜졌다");
            Assert.AreEqual(20, front.Inventory.TotalCount(ItemType.CopperOre), "앞 저장고에서 꺼냈다");
            Assert.AreEqual(20, back.Inventory.TotalCount(ItemType.IronOre), "출구(벨트)가 없는데 꺼냈다");
            Assert.AreEqual(0, u.Moved);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 한_저장고에_언로더가_여럿이면_재고가_모자랄_때_번갈아_나눠_가진다()
        {
            // 컨테이너 하나(10,·,30)의 동쪽·서쪽에 언로더 하나씩, 각자 자기 벨트 3칸 → 받는 상자.
            var sCell = Cell(20, TestDepth, 30);
            var storage = PutStorage(sCell, StorageTier.Container);
            var u1 = PutUnloader(sCell + Facing.East.Delta(), Facing.East);
            var belt1 = BeltLine(sCell + Facing.East.Delta() * 2, Facing.East, 3);
            var sink1 = PutStorage(belt1[2] + Facing.East.Delta(), StorageTier.Container);
            var u2 = PutUnloader(sCell + Facing.West.Delta(), Facing.West);
            var belt2 = BeltLine(sCell + Facing.West.Delta() * 2, Facing.West, 3);
            var sink2 = PutStorage(belt2[2] + Facing.West.Delta(), StorageTier.Container);

            // 재고가 모자란 경우: 저장고에 초당 2개(= 언로더 한 대의 속도)만 들어온다 — 둘이 나눠 가져야 한다. 0.5초(30프레임)마다 하나.
            int supplied = 0;
            for (int frame = 0; frame < 60 * 60; frame++)
            {
                if (frame % 30 == 0) { storage.Inventory.Add(ItemType.CopperOre, 1); supplied++; }
                Yard.Step(Dt);
            }
            Run(10f);   // 벨트에 남은 것까지

            int a = sink1.Inventory.TotalCount(), b = sink2.Inventory.TotalCount();
            Debug.Log($"[검증] 한 저장고에 언로더 둘 — 초당 2개만 들어오는 저장고(60초, {supplied}개): 동쪽 {a}개 / 서쪽 {b}개 (꺼낸 개수 {u1.Moved} / {u2.Moved})");
            Assert.AreEqual(supplied, a + b, "총량이 안 맞는다");
            Assert.LessOrEqual(Mathf.Abs(a - b), 2, "한쪽이 굶었다 — 늘 앞선 언로더가 가져가고 있다");
            Assert.Greater(a, supplied / 2 - 3);
            Assert.Greater(b, supplied / 2 - 3);

            // 재고가 넉넉하면 서로 상관없이 각자 초당 2개다
            storage.Inventory.Add(ItemType.IronOre, 2000);
            int m1 = u1.Moved, m2 = u2.Moved;
            Run(30f);
            int d1 = u1.Moved - m1, d2 = u2.Moved - m2;
            Debug.Log($"[검증] 재고가 넉넉할 때(30초) — 동쪽 {d1}개 / 서쪽 {d2}개 (각자 초당 2개면 60)");
            Assert.That(d1, Is.InRange(56, 61), "동쪽 언로더가 초당 2개가 아니다");
            Assert.That(d2, Is.InRange(56, 61), "서쪽 언로더가 초당 2개가 아니다");
            yield return null;
        }

        // ── 6. 속도 ──────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 속도를_실측하면_벨트_처리량_초당_2개를_넘지_않고_거의_다_채운다()
        {
            var line = BuildLine(Cell(10, TestDepth, 10), StorageTier.Container, Facing.East, 10);
            var sb = new StringBuilder("[검증] 언로더 속도 실측 (넉넉한 재고 → 벨트 10칸, 5초 예열 뒤 30초)" + NL);

            foreach (float dt in new[] { 1f / 30f, 1f / 60f, 1f / 120f })
            {
                line.Src.Inventory.Add(ItemType.CopperOre, 500);
                RunDt(5f, dt);
                int m0 = line.U.Moved;
                RunDt(30f, dt);
                int moved = line.U.Moved - m0;
                float rate = moved / 30f;
                sb.AppendLine($"        {1f / dt,4:0} fps → {moved}개 / 30초 = 초당 {rate:0.000}개 (벨트 한계 {ConveyorSpec.ItemsPerSecond:0.#})");
                Assert.LessOrEqual(moved, Mathf.CeilToInt(ConveyorSpec.ItemsPerSecond * 30f) + 1, $"{1f / dt:0}fps: 벨트 한계를 넘었다");
                Assert.GreaterOrEqual(rate, 1.85f, $"{1f / dt:0}fps: 벨트를 못 채운다");
            }
            Debug.Log(sb.ToString());
            yield return null;
        }

        // ── 7. 연결이 저장고를 붙이고 떼는 것을 따라간다 ──────────────────────

        [UnityTest]
        public IEnumerator 저장고를_나중에_붙이거나_떼도_연결관과_동작이_따라온다()
        {
            var uCell = Cell(20, TestDepth, 10);
            var u = PutUnloader(uCell, Facing.East);
            var belt = BeltLine(uCell + Facing.East.Delta(), Facing.East, 3);
            var sink = PutStorage(belt[2] + Facing.East.Delta(), StorageTier.Container);
            Yard.Step(Dt);
            Assert.AreEqual(0, u.IntakeMask, "저장고가 없는데 연결관이 있다");
            foreach (var f in AllFacings) Assert.IsFalse(u.IntakeVisible(f) && f != Facing.East);

            // 놓는 순간 붙은 저장고가 없어도 놓인다 — 나중에 붙인다
            var box = PutStorage(uCell + Facing.West.Delta(), StorageTier.Vault);
            box.Inventory.Add(ItemType.GoldOre, 6);
            Yard.Step(Dt);
            Assert.AreEqual(0b1000, u.IntakeMask);
            Assert.IsTrue(u.IntakeVisible(Facing.West), "저장고를 붙였는데 연결관이 안 생겼다");
            Run(15f);
            Assert.AreEqual(6, sink.Inventory.TotalCount(ItemType.GoldOre), "나중에 붙인 저장고에서 안 꺼냈다");

            // 저장고를 걷으면(철거) 연결관이 사라지고 아무 일도 안 한다
            box.Inventory.Add(ItemType.GoldOre, 4);
            Assert.IsTrue(Yard.RemoveBox(box));
            Yard.Step(Dt);
            Assert.AreEqual(0, u.IntakeMask);
            Assert.IsFalse(u.IntakeVisible(Facing.West));
            Assert.AreEqual(4, Inv.TotalCount(ItemType.GoldOre), "걷은 저장고의 내용물이 인벤으로 돌아오지 않았다");
            Run(10f);
            Assert.AreEqual(6, sink.Inventory.TotalCount(ItemType.GoldOre));
            yield return null;
        }

        // ── 8. 설치 · 회전 · 고스트 · 실물 ────────────────────────────────────

        [UnityTest]
        public IEnumerator R로_돌린_방향이_고스트와_설치된_실물과_실제_흐름에서_모두_같다()
        {
            var sb = new StringBuilder("[검증] 언로더 방향 — 바라보는 쪽(북) + R 횟수 → 고스트 / 실물 / 실제로 나간 쪽" + NL);
            sb.AppendLine("        R  기대      고스트(방향/연결관)  실물(방향/연결관)  주둥이 방향  나간 곳");

            for (int r = 0; r < 4; r++)
            {
                var expected = Facing.North;
                for (int k = 0; k < r; k++) expected = expected.Right();

                // 칸마다 저장고를 서쪽에 붙인다. 각 회전이 서로 안 겹치게 간격을 둔다.
                var cell = Cell(12 + r * 10, TestDepth, 20);
                var storageCell = cell + Facing.West.Delta();
                var storage = PutStorage(storageCell, StorageTier.Box);
                storage.Inventory.Add(ItemType.CopperOre, 6);
                // 벨트·받는 곳 — 나갈 수 있는 방향(앞)에만. 앞이 저장고(서쪽)인 경우는 깔 수 없다.
                StorageBox sink = null;
                if (expected != Facing.West)
                {
                    var belt = BeltLine(cell + expected.Delta(), expected, 3);
                    sink = PutStorage(belt[2] + expected.Delta(), StorageTier.Container);
                }

                HoldUnloader(3);
                AimRig.AimAtFloor(bootstrap, cell, Facing.North);   // 북쪽을 보고 선다 — 기본 방향은 북
                Interactor.ReleasePlaceHold();
                Interactor.HandleRotate();                            // 든 것이 바뀌었으면 회전은 0 부터다 — 아래에서 r 번이 될 때까지 돌린다
                while (Interactor.RotateSteps != r) Interactor.HandleRotate();

                Assert.IsTrue(Interactor.TryGetPlan(out var plan));
                Assert.AreEqual(PlaceableKind.Unloader, plan.Pick.Kind);
                Assert.AreEqual(cell, plan.Cell, "조준 칸");
                Assert.AreEqual(expected, plan.Facing, $"R {r}번: 계획 방향");
                Interactor.UpdateGhost();
                Assert.IsTrue(Ghost.Visible);
                Assert.AreEqual(cell, Ghost.Cell);
                Assert.AreEqual(expected, Ghost.Facing, "고스트가 계획과 다른 방향을 가리킨다");
                int ghostMask = Ghost.IntakeMask;
                int expectedMask = expected == Facing.West ? 0 : 0b1000;
                Assert.AreEqual(expectedMask, ghostMask, "고스트의 연결관(서쪽 저장고 — 앞이면 뺀다)");
                string hint = Interactor.PlacementHint();
                StringAssert.Contains($"{expected.DisplayName()}쪽으로", hint);
                StringAssert.Contains(expectedMask != 0 ? "저장고 1개에서" : "붙은 저장고 없음", hint);
                if (!Ghost.RenderSkipped)
                    Assert.AreEqual(UnloaderShape.BasePartCount + UnloaderShape.IntakeCount(ghostMask) * UnloaderShape.PartsPerIntake, Ghost.DrawCalls,
                                    "고스트 부품 수(몸통 1 + 주둥이·화살표 4 + 붙은 저장고마다 연결관 1·입력 화살촉 2)");

                Interactor.HandlePlace();
                var u = Yard.UnloaderAtCell(cell);
                Assert.IsNotNull(u, "안 놓였다");
                Assert.AreEqual(expected, u.Facing, "실물이 고스트와 다른 방향이다");
                Assert.AreEqual(ghostMask, u.IntakeMask, "실물의 연결관이 고스트와 다르다");
                foreach (var side in AllFacings)
                {
                    Assert.AreEqual(UnloaderShape.HasIntake(ghostMask, side), u.IntakeVisible(side), $"{side} 연결관 표시");
                    var group = u.transform.Find($"Intake_{side}");
                    if (side == expected) Assert.IsNull(group, "앞쪽에 저장고 쪽 묶음이 만들어졌다");
                    else Assert.AreEqual(UnloaderShape.PartsPerIntake, group.childCount, $"{side}: 연결관 1 + 입력 화살촉 2");
                }

                // 실물 부품 — 주둥이(Nozzle)와 화살대가 정말 그 방향에 붙어 있다
                Vector3 d = (Vector3)expected.Delta();
                var nozzle = u.transform.Find("Nozzle");
                var shaft = u.transform.Find("ArrowShaft");
                Assert.IsNotNull(nozzle);
                Assert.Greater(Vector3.Dot(nozzle.localPosition, d), 0.4f, "주둥이가 앞에 없다");
                Assert.AreEqual(1f, Vector3.Dot(shaft.localRotation * Vector3.forward, d), 1e-4f, "화살대의 길이 축이 앞을 향하지 않는다");
                Assert.Greater(Vector3.Dot(shaft.localPosition, d), -0.1f, "화살대가 몸통 뒤쪽에 치우쳤다");
                foreach (var arm in new[] { u.transform.Find("ArrowLeft"), u.transform.Find("ArrowRight") })
                {
                    Assert.IsNotNull(arm);
                    Vector3 tip = arm.localPosition + arm.localRotation * new Vector3(0f, 0f, arm.localScale.z * 0.5f);
                    Assert.AreEqual(UnloaderShape.ArrowTip, Vector3.Dot(new Vector3(tip.x, 0f, tip.z), d), 1e-3f, "화살촉 꼭짓점이 앞쪽 끝이 아니다");
                }
                foreach (var col in u.transform.GetComponentsInChildren<Collider>(true))
                    Assert.IsFalse(col.enabled, $"{col.name} 콜라이더가 켜져 있다 — 레이캐스트·좁은 통로에 걸린다");

                // 실제 흐름 — 그 방향의 벨트로만 나간다
                string went = "-";
                if (sink != null)
                {
                    Run(20f);
                    went = $"{expected.DisplayName()}쪽 벨트 → {sink.Inventory.TotalCount()}개 도착";
                    Assert.AreEqual(6, sink.Inventory.TotalCount(), $"R {r}번: 그 방향으로 6개가 안 나갔다");
                    Assert.AreEqual(0, storage.Inventory.TotalCount());
                }
                else
                {
                    Run(5f);
                    went = "앞이 저장고라 안 나감";
                    Assert.AreEqual(6, storage.Inventory.TotalCount(), "앞이 저장고인데 꺼냈다");
                    Assert.AreEqual(0, u.Moved);
                }

                sb.AppendLine($"        {r}  {expected.DisplayName(),-3}       {Ghost.Facing.DisplayName()}/{System.Convert.ToString(ghostMask, 2).PadLeft(4, '0')}          {u.Facing.DisplayName()}/{System.Convert.ToString(u.IntakeMask, 2).PadLeft(4, '0')}         {Vector3Int.RoundToInt(nozzle.localPosition.normalized)}  {went}");
                Bar.Deselect();
                yield return null;
            }
            Debug.Log(sb.ToString());
        }

        [UnityTest]
        public IEnumerator 설치_거부_사유와_재고_안내와_다른_설치물이_언로더_칸에_못_놓이는_것()
        {
            var sb = new StringBuilder("[검증] 언로더 자리 판정" + NL);
            var cell = Cell(20, TestDepth, 10);
            var u = PutUnloader(cell, Facing.East);

            // 같은 칸에 또 언로더
            Yard.CanInstallUnloader(cell, out var dup);
            sb.AppendLine($"        언로더 위에 언로더 → \"{dup}\"");
            Assert.AreEqual("이미 언로더가 있다", dup);

            // 벨트·저장고 칸에는 못 놓는다
            var beltCell = Cell(24, TestDepth, 10);
            BeltLine(beltCell, Facing.East, 1);
            Assert.IsFalse(Yard.CanInstallUnloader(beltCell, out var onBelt));
            // 벨트 칸의 거부 문구는 상자·판매기·용광로와 똑같다(IsCellFree 가 먼저 걸린다 — 기존 규칙 그대로, 언로더만 다르지 않다)
            Assert.IsFalse(Yard.CanInstallBox(beltCell, out var boxOnBelt));
            Assert.AreEqual(boxOnBelt, onBelt, "언로더의 벨트 칸 거부 판정이 다른 설치물과 다르다");
            var boxCell = Cell(24, TestDepth, 14);
            PutStorage(boxCell, StorageTier.Vault);
            Assert.IsFalse(Yard.CanInstallUnloader(boxCell, out var onBox));
            StringAssert.Contains("금고", onBox);
            sb.AppendLine($"        벨트 위 → \"{onBelt}\" / 금고 위 → \"{onBox}\"");

            // 거꾸로: 언로더가 선 칸에 벨트·저장고·추출기·판매기는 놓이지 않는다
            Assert.IsFalse(Net.CanPlace(cell, out var beltOn));
            StringAssert.Contains("언로더", beltOn);
            Assert.IsFalse(Yard.CanInstallBox(cell, out var boxOn));
            StringAssert.Contains("언로더", boxOn);
            Assert.IsFalse(Yard.CanPlaceRail(cell, RailKind.Flat, Facing.North, out var railOn));
            StringAssert.Contains("언로더", railOn);
            sb.AppendLine($"        벨트를 언로더 위에 → \"{beltOn}\" / 상자 → \"{boxOn}\" / 레일 → \"{railOn}\"");

            // 추출기 자리(광맥 윗면 정중앙 위 칸)가 언로더면 거부 — 예전엔 이 검사에 언로더(와 판매기·용광로·주조기·조합기)가 빠져 있었다
            var origin = cell - new Vector3Int(VeinDistribution.VeinSize / 2, VeinDistribution.VeinSize, VeinDistribution.VeinSize / 2);
            Assert.IsFalse(Yard.CanInstallExtractor(origin, BlockType.CopperVein, out var extractorOn));
            Assert.AreEqual("추출기 자리에 언로더가 있다", extractorOn);
            sb.AppendLine($"        추출기 자리 → \"{extractorOn}\"");

            // 판매기·용광로·주조기·조합기가 선 칸에도 추출기가 겹쳐 서지 않는다(같은 검사의 기존 구멍)
            var gv = Ground(14);
            Inv.Add(ItemType.Vendor, 1);
            Assert.IsNotNull(Yard.InstallVendor(gv));
            var vOrigin = gv - new Vector3Int(VeinDistribution.VeinSize / 2, VeinDistribution.VeinSize, VeinDistribution.VeinSize / 2);
            Assert.IsFalse(Yard.CanInstallExtractor(vOrigin, BlockType.CopperVein, out var vendorOn));
            Assert.AreEqual("추출기 자리에 판매기가 있다", vendorOn);
            var gf = Ground(16);
            Inv.Add(ItemType.Furnace, 1);
            Assert.IsNotNull(Yard.InstallFurnace(gf));
            var fOrigin = gf - new Vector3Int(VeinDistribution.VeinSize / 2, VeinDistribution.VeinSize, VeinDistribution.VeinSize / 2);
            Assert.IsFalse(Yard.CanInstallExtractor(fOrigin, BlockType.CopperVein, out var furnaceOn));
            Assert.AreEqual("추출기 자리에 용광로가 있다", furnaceOn);
            sb.AppendLine($"        (같은 구멍) 판매기 자리 → \"{vendorOn}\" / 용광로 자리 → \"{furnaceOn}\"");

            // 재고 0 안내 / 없는 것을 놓으려 함
            HoldUnloader(0);
            AimRig.AimAtFloor(bootstrap, Cell(30, TestDepth, 10), Facing.North);
            Interactor.UpdateGhost();
            string hint = Interactor.PlacementHint();
            sb.AppendLine($"        재고 0 → \"{hint}\", 고스트 허용={Ghost.Allowed}");
            StringAssert.Contains("재고 없음", hint);
            Assert.IsFalse(Ghost.Allowed);
            Interactor.HandlePlace();
            Assert.IsNull(Yard.UnloaderAtCell(Cell(30, TestDepth, 10)), "재고가 없는데 놓였다");

            Debug.Log(sb.ToString());
            yield return null;
        }

        // ── 9. E 창 / 조준 우선순위 / 철거 ───────────────────────────────────

        [UnityTest]
        public IEnumerator E로_열면_정밀_컨베이어_지정_창을_재사용한_창이_뜨고_실제_클릭으로_지정과_해제가_된다()
        {
            var line = BuildLine(Cell(20, TestDepth, 10), StorageTier.Container, Facing.East, 3);
            line.Src.Inventory.Add(ItemType.IronOre, 5);

            // 조준해서 E — 안내와 열리는 것이 같다 (서 있는 자리에서 언로더까지 시선이 지나는 칸은 비운다)
            Carve2(Cell(21, TestDepth, 9));
            AimRig.Stand(bootstrap, Cell(21, TestDepth, 8), Facing.North);
            AimRig.LookAt(bootstrap, new Vector3(line.UCell.x + 0.5f, line.UCell.y + 0.2f, line.UCell.z + 0.5f));
            string hint = Interactor.InteractHint();
            Assert.AreEqual("[E] 언로더", hint);
            Interactor.HandleInteract();
            var view = bootstrap.UnloaderView;
            Assert.IsTrue(view.IsOpen, "E 로 언로더 창이 안 열렸다");
            Assert.AreSame(line.U, Interactor.OpenUnloader);
            Assert.IsFalse(bootstrap.PrecisionView.IsOpen, "정밀 컨베이어 창이 열렸다");
            Assert.AreNotSame(bootstrap.PrecisionView, view, "같은 인스턴스를 재사용하면 정밀 컨베이어 창과 상태가 섞인다");
            yield return null;
            view.Refresh();

            var sb = new StringBuilder("[검증] 언로더 창" + NL);
            sb.AppendLine("        상태: " + view.StatusText.Replace("\n", " | "));
            var title = view.Canvas.transform.Find("PrecisionPanel/Title").GetComponent<Text>();
            var panel = (RectTransform)view.Canvas.transform.Find("PrecisionPanel");
            sb.AppendLine($"        제목 \"{title.text}\", 패널 {panel.sizeDelta.x:0} x {panel.sizeDelta.y:0} (기준 세로 {UiFactory.ReferenceHeight:0})");
            Assert.AreEqual("언로더", title.text);
            Assert.LessOrEqual(panel.sizeDelta.y, UiFactory.ReferenceHeight, "언로더 창이 화면 세로를 넘는다");
            StringAssert.Contains("지정 없음", view.StatusText);
            StringAssert.Contains("컨테이너", view.StatusText);       // 어느 저장고에서
            StringAssert.Contains("동쪽", view.StatusText);           // 어느 쪽으로
            StringAssert.Contains("꺼낸 개수 0개", view.StatusText);
            Assert.AreEqual("해제 — 아무 종류나 꺼낸다", view.ClearButton.GetComponentInChildren<Text>().text);

            // 모든 버튼에 실제로 클릭이 닿는다(화면 안·다른 UI 에 안 가려짐)
            var buttons = new List<Button>();
            for (int i = 0; i < ItemDatabase.FilterableItems.Length; i++) buttons.Add(view.OreButton(i));
            buttons.Add(view.ClearButton);
            buttons.Add(view.CloseButton);
            int hit = 0;
            foreach (var b in buttons)
            {
                Vector2 screen = RectTransformUtility.WorldToScreenPoint(null, b.transform.position);
                var data = new PointerEventData(EventSystem.current) { position = screen };
                var hits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(data, hits);
                bool onTop = hits.Count > 0 && (hits[0].gameObject == b.gameObject || hits[0].gameObject.transform.IsChildOf(b.transform));
                if (onTop) hit++;
                Assert.IsTrue(onTop, $"{b.name} 에 레이캐스트가 안 닿는다 — 화면 밖이거나 가려졌다 (좌표 {screen})");
            }
            sb.AppendLine($"        {hit}/{buttons.Count} 개 버튼이 맨 위로 잡힌다");

            // 철을 실제로 클릭 → 지정 / 표식 / 상태 문구
            int ironIndex = System.Array.IndexOf(ItemDatabase.FilterableItems, ItemType.IronOre);
            Click(view.OreButton(ironIndex));
            yield return null;
            view.Refresh();
            Assert.AreEqual(ItemType.IronOre, line.U.Filter);
            Assert.IsTrue(line.U.MarkerVisible, "지정한 종류 표식이 안 보인다");
            StringAssert.Contains("지정: 철", view.StatusText);
            sb.AppendLine("        철 클릭 → " + view.StatusText.Split('\n')[0]);

            // 정밀 컨베이어 쪽 지정은 건드리지 않는다
            Click(view.ClearButton);
            yield return null;
            Assert.AreEqual(ItemType.None, line.U.Filter);
            Assert.IsFalse(line.U.MarkerVisible, "해제했는데 표식이 남았다");

            // 닫기 — 창 안 버튼과 E 키(HandleInteract) 둘 다
            Click(view.CloseButton);
            yield return null;
            Assert.IsFalse(view.IsOpen);
            Assert.IsNull(Interactor.OpenUnloader);
            Interactor.HandleInteract();
            Assert.IsTrue(view.IsOpen);
            Interactor.HandleInteract();   // 열린 상태에서 E → 닫기
            Assert.IsFalse(view.IsOpen, "E 로 안 닫힌다");
            Debug.Log(sb.ToString());
        }

        [UnityTest]
        public IEnumerator 조준한_것이_먼저다_컨테이너를_보면_가까운_언로더가_아니라_컨테이너가_열리고_철거된다()
        {
            // 컨테이너(30) 바로 옆(31)에 언로더. 서 있는 자리(31,·,18)에서는 언로더가 더 가깝다(2.0m vs 2.24m).
            var room = new List<Vector3Int>();
            for (int x = 28; x <= 34; x++) for (int z = 16; z <= 23; z++) room.Add(Cell(x, TestDepth, z));
            foreach (var c in room) Carve2(c);
            var container = PutStorage(Cell(30, TestDepth, 20), StorageTier.Container);
            var u = PutUnloader(Cell(31, TestDepth, 20), Facing.East);
            container.Inventory.Add(ItemType.CopperOre, 30);

            var stand = Cell(31, TestDepth, 18);
            AimRig.Stand(bootstrap, stand, Facing.North);
            Vector3 eyeFlat = bootstrap.PlayerController.transform.position;
            float dU = Vector2.Distance(new Vector2(eyeFlat.x, eyeFlat.z), new Vector2(u.transform.position.x, u.transform.position.z));
            float dC = Vector2.Distance(new Vector2(eyeFlat.x, eyeFlat.z), new Vector2(container.transform.position.x, container.transform.position.z));
            Assert.Less(dU, dC, "무대: 언로더가 더 가깝지 않다");
            Assert.AreSame(u, Yard.NearestPlaceable(eyeFlat, Interactor.placeableRange), "무대: 거리로 고르면 언로더다");

            var sb = new StringBuilder("[검증] 조준 우선순위 (언로더는 늘 저장고 바로 옆)" + NL);
            sb.AppendLine($"        서 있는 곳에서 언로더 {dU:0.00}m / 컨테이너 {dC:0.00}m — 거리로만 고르면 언로더");

            // 컨테이너를 본다
            AimRig.LookAt(bootstrap, new Vector3(30.5f, container.transform.position.y + 0.4f, 20.5f));
            string hintC = Interactor.InteractHint();
            Assert.IsTrue(Interactor.TryGetRemovalTarget(out var targetC));
            sb.AppendLine($"        컨테이너를 봄 → 안내 \"{hintC}\", 철거 대상 {targetC.Kind}({targetC.DisplayName})");
            Assert.AreEqual("[E] 컨테이너", hintC);
            Assert.AreEqual(ProjectMine.Player.SurfaceInteractor.RemovalKind.Box, targetC.Kind);
            Assert.AreSame(container, targetC.Object);
            Interactor.HandleInteract();
            Assert.IsTrue(bootstrap.MachineView.IsOpen, "컨테이너 창이 안 열렸다");
            Assert.AreEqual("컨테이너", bootstrap.MachineView.Title);
            Assert.IsFalse(bootstrap.UnloaderView.IsOpen, "언로더 창이 열렸다");
            Interactor.HandleInteract();   // 닫기
            Assert.IsFalse(bootstrap.MachineView.IsOpen);

            // 언로더를 본다
            AimRig.LookAt(bootstrap, new Vector3(31.5f, u.transform.position.y + 0.2f, 20.5f));
            string hintU = Interactor.InteractHint();
            Assert.IsTrue(Interactor.TryGetRemovalTarget(out var targetU));
            sb.AppendLine($"        언로더를 봄   → 안내 \"{hintU}\", 철거 대상 {targetU.Kind}({targetU.DisplayName})");
            Assert.AreEqual("[E] 언로더", hintU);
            Assert.AreEqual(ProjectMine.Player.SurfaceInteractor.RemovalKind.Unloader, targetU.Kind);
            Assert.AreSame(u, targetU.Object);

            // 아무것도 안 보면(벽·하늘) 예전 그대로 가장 가까운 것
            AimRig.LookAt(bootstrap, new Vector3(33.5f, u.transform.position.y + 1.5f, 17.5f));
            string hintFar = Interactor.InteractHint();
            sb.AppendLine($"        딴 곳을 봄    → 안내 \"{hintFar}\" (가장 가까운 것)");
            Assert.AreEqual("[E] 언로더", hintFar);

            // 실제 철거 — 컨테이너를 보고 X → 좌클릭은 컨테이너(내용물 회수 규칙)를 겨눈다
            AimRig.LookAt(bootstrap, new Vector3(30.5f, container.transform.position.y + 0.4f, 20.5f));
            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.DemolitionMode);
            Interactor.HandleDemolitionClick();
            Assert.AreEqual(1, Interactor.PendingRemovals.Count);
            Assert.AreEqual(ProjectMine.Player.SurfaceInteractor.RemovalKind.Box, Interactor.PendingRemovals[0].Target.Kind, "컨테이너를 봤는데 다른 것이 예약됐다");
            Interactor.HandleDemolitionCancel();
            Debug.Log(sb.ToString());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 철거하면_언로더_아이템이_인벤으로_돌아오고_저장고_내용은_그대로이며_인벤이_가득이면_거부된다()
        {
            var room = new List<Vector3Int>();
            for (int x = 28; x <= 34; x++) for (int z = 16; z <= 23; z++) room.Add(Cell(x, TestDepth, z));
            foreach (var c in room) Carve2(c);
            var container = PutStorage(Cell(30, TestDepth, 20), StorageTier.Container);
            var u = PutUnloader(Cell(31, TestDepth, 20), Facing.East);
            container.Inventory.Add(ItemType.CopperOre, 250);
            int unloadersBefore = Inv.TotalCount(ItemType.Unloader);

            // 좌클릭 철거(1초 흔들림 뒤)
            AimRig.Stand(bootstrap, Cell(31, TestDepth, 18), Facing.North);
            AimRig.LookAt(bootstrap, new Vector3(31.5f, u.transform.position.y + 0.2f, 20.5f));
            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.TryGetRemovalTarget(out var target));
            Assert.AreEqual(ProjectMine.Player.SurfaceInteractor.RemovalKind.Unloader, target.Kind);
            Assert.AreEqual("언로더", target.DisplayName);
            Interactor.UpdateDemolitionHighlight();
            Assert.IsTrue(Ghost.Visible, "철거 대상 하이라이트가 안 그려졌다");
            Assert.IsFalse(Ghost.Allowed, "철거 하이라이트는 빨강이어야 한다");
            Assert.AreEqual(Facing.East, Ghost.Facing, "하이라이트가 실물 방향과 다르다");
            Interactor.HandleDemolitionClick();
            Assert.AreEqual(1, Interactor.PendingRemovals.Count);
            Assert.IsNotNull(Yard.UnloaderAtCell(u.Cell), "1초가 지나기 전에 없어졌다");
            yield return AdvancePastDemolitionDelay();

            Debug.Log($"[검증] 언로더 철거 — 언로더 {Yard.UnloaderCount}개, 인벤 언로더 {Inv.TotalCount(ItemType.Unloader)}개(전 {unloadersBefore}), 컨테이너 구리 {container.Inventory.TotalCount(ItemType.CopperOre)}");
            Assert.AreEqual(0, Yard.UnloaderCount);
            Assert.AreEqual(unloadersBefore + 1, Inv.TotalCount(ItemType.Unloader), "언로더 아이템이 인벤으로 안 돌아왔다");
            Assert.AreEqual(250, container.Inventory.TotalCount(ItemType.CopperOre), "철거가 저장고 내용을 건드렸다");
            Assert.IsNull(Yard.UnloaderAtCell(Cell(31, TestDepth, 20)));
            Assert.IsTrue(Yard.CanInstallUnloader(Cell(31, TestDepth, 20), out _), "철거한 칸을 다시 쓸 수 없다");

            // 인벤이 가득 — 새 언로더 하나 들어갈 자리도 없으면 거부하고 그대로 남는다
            var u2 = PutUnloader(Cell(31, TestDepth, 20), Facing.East);
            Inv.Clear();
            var fillers = new[] { ItemType.WoodPickaxe, ItemType.IronPickaxe, ItemType.SteelPickaxe, ItemType.Drill, ItemType.StorageBox, ItemType.Vault,
                                  ItemType.Container, ItemType.ExtractorPortable, ItemType.ExtractorFixed, ItemType.ExtractorLarge, ItemType.ConveyorStraight,
                                  ItemType.ConveyorTurnLeft, ItemType.ConveyorTurnRight, ItemType.ConveyorVertical, ItemType.ConveyorMerge,
                                  ItemType.ConveyorSplit, ItemType.Rail, ItemType.RailRamp };
            foreach (var f in fillers) Inv.Add(f, 1);
            Assert.AreEqual(0, Inv.RoomFor(ItemType.Unloader), "무대: 인벤이 가득 차지 않았다");
            Assert.IsFalse(Yard.RemoveUnloader(u2), "인벤이 가득인데 철거됐다");
            Assert.AreSame(u2, Yard.UnloaderAtCell(u2.Cell), "거부됐는데 언로더가 사라졌다");
            Assert.AreEqual(1, Yard.UnloaderCount);
            yield return null;
        }

        // ── 10. 세이브 ───────────────────────────────────────────────────────

        SaveReport SaveNow() => SaveSystem.Save(World, bootstrap.PlayerController.transform, bootstrap.PlayerController, Inv,
                                                bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, Cart, Yard, Bar);

        LoadReport LoadNow() => SaveSystem.Load(World, bootstrap.PlayerController.transform, bootstrap.PlayerController, Inv,
                                                bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, Cart, Yard, Bar);

        [UnityTest]
        public IEnumerator 세이브를_왕복하면_언로더의_칸_방향_지정이_그대로고_불러온_뒤에도_흐른다()
        {
            var lineA = BuildLine(Cell(10, TestDepth, 10), StorageTier.Container, Facing.East, 4);
            var lineB = BuildLine(Cell(10, TestDepth, 20), StorageTier.Vault, Facing.East, 4);
            Assert.IsTrue(Yard.SetUnloaderFilter(lineA.U, ItemType.IronOre));
            lineA.Src.Inventory.Add(ItemType.CopperOre, 8);
            lineA.Src.Inventory.Add(ItemType.IronOre, 8);
            lineB.Src.Inventory.Add(ItemType.GoldOre, 8);
            // 북쪽을 보는 세 번째 — 저장고는 남쪽(뒤)
            var cellC = Cell(40, TestDepth, 30);
            var srcC = PutStorage(cellC + Facing.South.Delta(), StorageTier.Box);
            var uC = PutUnloader(cellC, Facing.North);
            Assert.IsTrue(Yard.SetUnloaderFilter(uC, ItemType.GoldIngot));
            Run(2f);

            var save = SaveNow();
            Assert.IsTrue(save.Ok, save.Message);
            var text = File.ReadAllText(savePath);
            StringAssert.Contains("\"unloaders\"", text);

            var load = LoadNow();
            yield return null;
            Assert.IsTrue(load.Ok, load.Message);

            Assert.AreEqual(3, Yard.UnloaderCount, "언로더 세 개가 복원돼야 한다");
            var rA = Yard.UnloaderAtCell(lineA.UCell);
            var rB = Yard.UnloaderAtCell(lineB.UCell);
            var rC = Yard.UnloaderAtCell(cellC);
            Debug.Log($"[검증] 언로더 세이브 왕복 (버전 {SaveFormat.CurrentVersion})\n        {rA}\n        {rB}\n        {rC}");
            Assert.IsNotNull(rA); Assert.IsNotNull(rB); Assert.IsNotNull(rC);
            Assert.AreEqual(Facing.East, rA.Facing);
            Assert.AreEqual(ItemType.IronOre, rA.Filter);
            Assert.AreEqual(ItemType.None, rB.Filter);
            Assert.AreEqual(Facing.North, rC.Facing);
            Assert.AreEqual(ItemType.GoldIngot, rC.Filter);
            Assert.AreEqual(0b0100, rC.IntakeMask, "복원 뒤 남쪽 저장고에 연결관이 다시 안 이어졌다");
            Assert.IsTrue(rC.MarkerVisible, "복원된 지정 표식이 안 보인다");
            Assert.IsFalse(rB.MarkerVisible);

            // 복원된 판에서 다시 흐른다 — 철만 나가야 한다(구리는 저장고에 남음)
            var sinkA = Yard.BoxAtCell(lineA.Sink.Cell);
            var srcA = Yard.BoxAtCell(lineA.Src.Cell);
            Assert.IsNotNull(sinkA);
            Assert.AreEqual(8, srcA.Inventory.TotalCount(ItemType.IronOre) + sinkA.Inventory.TotalCount(ItemType.IronOre) + OnBelts(ItemType.IronOre),
                            "불러온 직후 철 총량이 바뀌었다(벨트 위의 것 포함)");
            Run(30f);
            Assert.AreEqual(0, srcA.Inventory.TotalCount(ItemType.IronOre));
            Assert.AreEqual(8, sinkA.Inventory.TotalCount(ItemType.IronOre), "철 8개가 다 도착하지 않았다");
            Assert.AreEqual(8, srcA.Inventory.TotalCount(ItemType.CopperOre), "지정하지 않은 구리가 나갔다");
            Assert.AreEqual(8, Yard.BoxAtCell(lineB.Sink.Cell).Inventory.TotalCount(ItemType.GoldOre), "복원된 지정 없음 언로더가 안 흘렀다");
        }

        [UnityTest]
        public IEnumerator 옛_버전_파일은_전부_거부한다()
        {
            // 거부는 설치물 없이 version 줄만 바꾼 파일로 증명한다 — 지형·설치 상태와 무관해야 한다. 1..현재-1 전부(13 은 B-1 직전 버전).
            var bare = SaveNow();
            Assert.IsTrue(bare.Ok);

            string current = $"\"version\": {SaveFormat.CurrentVersion}";
            string bareText = File.ReadAllText(savePath);
            StringAssert.Contains(current, bareText);
            Assert.GreaterOrEqual(SaveVersion.Expected, SaveVersion.DensityTerrain);

            for (int old = 1; old < SaveVersion.Expected; old++)
            {
                File.WriteAllText(savePath, bareText.Replace(current, $"\"version\": {old}"));
                var report = SaveSystem.Read(out var file, savePath);
                Debug.Log($"[검증] 구버전({old}) 파일 거부 — {report.Status}: \"{report.Message}\"");
                Assert.AreEqual(LoadStatus.VersionMismatch, report.Status, $"버전 {old} 파일을 읽었다");
                Assert.IsNull(file);
            }

            // 대조군: 언로더를 놓고 다시 저장한 현재 버전 파일은 읽히고 언로더 배열이 실려 있다.
            PutUnloader(Cell(10, TestDepth, 10), Facing.East);
            var save = SaveNow();
            Assert.IsTrue(save.Ok);
            string original = File.ReadAllText(savePath);
            StringAssert.Contains(current, original);
            var ok = SaveSystem.Read(out var good, savePath);
            Assert.AreEqual(LoadStatus.Ok, ok.Status);
            Assert.AreEqual(1, good.machines.unloaders.Length);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 깨진_파일의_벨트를_탈_수_없는_지정은_지정_없이_복원하고_경고를_남긴다()
        {
            var u = PutUnloader(Cell(10, TestDepth, 10), Facing.East);
            Assert.IsTrue(Yard.SetUnloaderFilter(u, ItemType.IronOre));
            var save = SaveNow();
            Assert.IsTrue(save.Ok);

            // 지정 종류를 판매기(55)로, 방향을 범위 밖(6)으로 망가뜨린다
            string text = File.ReadAllText(savePath);
            string broken = Regex.Replace(text, "\"filterItem\": \\d+", "\"filterItem\": 55");
            broken = Regex.Replace(broken, "\"facing\": 1,\\s*\"filterItem\"", "\"facing\": 6,\n                    \"filterItem\"");
            Assert.AreNotEqual(text, broken, "무대: 파일을 못 망가뜨렸다");
            // 두 군데를 다 망가뜨렸는지 따로 본다 — 방향 치환이 빗나가도 지정 치환만으로 위 검사는 통과하기 때문이다
            StringAssert.Contains("\"filterItem\": 55", broken);
            StringAssert.Contains("\"facing\": 6", broken, "방향 치환이 빗나갔다 — 아래 '4방위 밖' 검사가 헛돈다");
            File.WriteAllText(savePath, broken);

            LogAssert.Expect(LogType.Warning, new Regex("지정 종류 55"));
            var load = LoadNow();
            yield return null;
            Assert.IsTrue(load.Ok, load.Message);

            var restored = Yard.UnloaderAtCell(Cell(10, TestDepth, 10));
            Assert.IsNotNull(restored, "그 언로더까지 통째로 사라졌다");
            Assert.AreEqual(ItemType.None, restored.Filter, "벨트를 탈 수 없는 지정이 남았다");
            Assert.That((int)restored.Facing, Is.InRange(0, 3), "방향이 4방위 밖이다");
        }

        // ── 11. 상점 ─────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 상점에서_실제_클릭으로_사고_팔_수_있고_저장고_구획에_그려진다()
        {
            var view = bootstrap.ShopView;
            var shop = bootstrap.Shop;
            var good = new ShopGood(ShopGoodKind.Unloader);
            bootstrap.Finances.Earn(2000);
            view.Open();
            yield return null;

            Assert.IsNotNull(view.BuyButtonOf(good), "구매 버튼이 없다");
            Assert.IsNotNull(view.SellButtonOf(good));
            string row = view.RowTextOf(good);
            Debug.Log($"[검증] 상점 행 — \"{row}\"");
            StringAssert.Contains("언로더", row);
            StringAssert.Contains("400", row);
            StringAssert.Contains("초당 2개", row);

            int money = bootstrap.Finances.Money;
            Click(view.BuyButtonOf(good));
            yield return null;
            Assert.AreEqual(money - PriceTable.UnloaderPrice, bootstrap.Finances.Money);
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Unloader));
            Click(view.BuyButtonOf(good));
            yield return null;
            Assert.AreEqual(2, Inv.TotalCount(ItemType.Unloader), "여러 개 살 수 있어야 한다");

            int beforeSell = bootstrap.Finances.Money;
            Click(view.SellButtonOf(good));
            yield return null;
            Assert.AreEqual(beforeSell + good.Resale, bootstrap.Finances.Money, "되팔기는 구매가의 70%");
            Assert.AreEqual(280, good.Resale);
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Unloader));

            // 패널이 기준 해상도 안 — 상품이 늘어도 화면 밖으로 자라지 않는다(2e-2 정정)
            Debug.Log($"[검증] 상점 패널 — 내용 {view.ContentHeight:0}px / 패널 {view.PanelHeightValue:0}px / 기준 세로 {UiFactory.ReferenceHeight:0}px, 카탈로그 {ShopCatalog.All.Length}개");
            Assert.LessOrEqual(view.PanelHeightValue, UiFactory.ReferenceHeight);
            Assert.LessOrEqual(view.ContentHeight, view.PanelHeightValue, "오른쪽 열이 패널 밖으로 넘친다");

            // 저장고 구획에 상자·금고·컨테이너·판매기·언로더가, 레일 구획에 광산수레가 함께
            var storageSection = new List<string>();
            foreach (var g in ShopCatalog.Of(ShopGoodKind.StorageBox)) storageSection.Add(g.DisplayName);
            var railSection = new List<string>();
            foreach (var g in ShopCatalog.Of(ShopGoodKind.Rail)) railSection.Add(g.DisplayName);
            Debug.Log($"[검증] 저장고 구획: {string.Join(", ", storageSection)} / 레일 구획: {string.Join(", ", railSection)}");
            CollectionAssert.AreEqual(new[] { "상자", "금고", "컨테이너", "자동 판매기", "언로더" }, storageSection);
            CollectionAssert.AreEqual(new[] { "광산수레", "레일", "경사 레일", "레버", "하역장", "적재장" }, railSection);
        }

        // ── 12. 통합: 컨테이너에 섞인 광석 → 언로더(철) → 용광로 → 주조기 → 판매기 ─────

        [UnityTest]
        public IEnumerator 통합_컨테이너의_섞인_광석에서_철만_꺼내_용광로_주조기를_거쳐_판매기에서_팔고_판매액이_맞다()
        {
            // 지상(y=0) 한 줄. 동쪽으로: 컨테이너 → 언로더 → 벨트 3칸 → 용광로. 용광로 북쪽에 주조기, 주조기 동쪽으로 벨트 2칸 → 판매기.
            //   C U b b b F      (z = 31)
            //             K b b V (z = 32)   — 주조기는 용광로와 면으로 맞닿고, 벨트는 주조기만 받아 준다
            int x0 = (int)SurfaceWorld.ValleyX + 12;
            int z0 = (int)SurfaceWorld.LaneZ;
            var cCell = new Vector3Int(x0, 0, z0);
            var uCell = cCell + Facing.East.Delta();
            var beltFeed = new List<Vector3Int> { uCell + Facing.East.Delta(), uCell + Facing.East.Delta() * 2, uCell + Facing.East.Delta() * 3 };
            var fCell = uCell + Facing.East.Delta() * 4;
            var kCell = fCell + Facing.North.Delta();
            var beltOut = new List<Vector3Int> { kCell + Facing.East.Delta(), kCell + Facing.East.Delta() * 2 };
            var vCell = kCell + Facing.East.Delta() * 3;

            var container = PutStorage(cCell, StorageTier.Container);
            var unloader = PutUnloader(uCell, Facing.East);
            foreach (var c in beltFeed) Assert.GreaterOrEqual(Net.Place(c, ConveyorKind.Straight, Facing.East, true), 0, $"{c}");
            Inv.Add(ItemType.Furnace, 1);
            Yard.CanInstallFurnace(fCell, out var whyF);
            var furnace = Yard.InstallFurnace(fCell);
            Assert.IsNotNull(furnace, $"용광로: {whyF}");
            Inv.Add(ItemType.Caster, 1);
            Yard.CanInstallCaster(kCell, out var whyK);
            var caster = Yard.InstallCaster(kCell);
            Assert.IsNotNull(caster, $"주조기: {whyK}");
            foreach (var c in beltOut) Assert.GreaterOrEqual(Net.Place(c, ConveyorKind.Straight, Facing.East, true), 0, $"{c}");
            Inv.Add(ItemType.Vendor, 1);
            Yard.CanInstallVendor(vCell, out var whyV);
            var vendor = Yard.InstallVendor(vCell);
            Assert.IsNotNull(vendor, $"판매기: {whyV}");

            // 섞인 광석 — 철만 꺼내야 한다. 나머지는 정확히 그대로 남아야 한다.
            const int iron = 12;
            container.Inventory.Add(ItemType.CopperOre, 20);
            container.Inventory.Add(ItemType.IronOre, iron);
            container.Inventory.Add(ItemType.GoldOre, 10);
            container.Inventory.Add(ItemType.DiamondOre, 5);
            Assert.IsTrue(Yard.SetUnloaderFilter(unloader, ItemType.IronOre));

            int moneyBefore = bootstrap.Finances.Money;
            int step = 0;
            var log = new StringBuilder("[검증] 통합 — 컨테이너(구리 20·철 12·금 10·다이아 5) → 언로더(철 지정) → 벨트 → 용광로 → 주조기 → 벨트 → 판매기" + NL);
            System.Func<int> ironTotal = () =>
                container.Inventory.TotalCount(ItemType.IronOre) + OnBelts(ItemType.IronOre) + furnace.OreBuffer.TotalCount(ItemType.IronOre)
                + furnace.MoltenAmount + caster.OutputBuffer.TotalCount(ItemType.IronIngot) + OnBelts(ItemType.IronIngot) + vendor.SoldCount;

            int maxSteps = Mathf.CeilToInt(90f / Dt);
            for (; step < maxSteps && vendor.SoldCount < iron; step++)
            {
                Yard.Step(Dt);
                // 매 Step 총량 보존 — 어느 단계에서도 철이 사라지거나 생기지 않는다
                if (ironTotal() != iron) Assert.Fail($"{step} 스텝({step * Dt:0.00}초): 철 총량 {ironTotal()} ≠ {iron} — 컨테이너 {container.Inventory.TotalCount(ItemType.IronOre)} 벨트 {OnBelts(ItemType.IronOre)} 용광로 광석 {furnace.OreBuffer.TotalCount(ItemType.IronOre)} 녹은금속 {furnace.MoltenAmount} 주조기 {caster.OutputBuffer.TotalCount()} 주괴벨트 {OnBelts(ItemType.IronIngot)} 판매 {vendor.SoldCount}");
                if (step % 300 == 0)
                    log.AppendLine($"        {step * Dt,5:0.0}초  컨테이너 철 {container.Inventory.TotalCount(ItemType.IronOre),2} / 벨트 {OnBelts(),2} / 용광로 광석 {furnace.OreBuffer.TotalCount(),2}+녹은 {furnace.MoltenAmount,2} / 주조기 {caster.OutputBuffer.TotalCount(),2} / 팔림 {vendor.SoldCount,2}");
            }
            Assert.AreEqual(iron, vendor.SoldCount, $"{step * Dt:0}초 안에 철 {iron}개가 안 팔렸다");
            Run(3f);

            int expected = iron * PriceTable.SellPrice(ItemType.IronIngot);
            log.AppendLine($"        완료 {step * Dt:0.0}초 — 판매기 {vendor.SoldCount}개 / {vendor.Revenue:N0}원 (철 주괴 개당 {PriceTable.SellPrice(ItemType.IronIngot)}원 x {iron} = {expected:N0}), 소지금 {moneyBefore:N0} → {bootstrap.Finances.Money:N0}");
            log.AppendLine($"        남은 것 — 컨테이너 구리 {container.Inventory.TotalCount(ItemType.CopperOre)} 철 {container.Inventory.TotalCount(ItemType.IronOre)} 금 {container.Inventory.TotalCount(ItemType.GoldOre)} 다이아 {container.Inventory.TotalCount(ItemType.DiamondOre)}, 벨트 위 {OnBelts()}, 용광로 {furnace}");
            Debug.Log(log.ToString());

            Assert.AreEqual(expected, vendor.Revenue, "판매액 검산이 안 맞는다");
            Assert.AreEqual(moneyBefore + expected, bootstrap.Finances.Money);
            Assert.AreEqual(20, container.Inventory.TotalCount(ItemType.CopperOre), "지정하지 않은 구리가 줄었다");
            Assert.AreEqual(10, container.Inventory.TotalCount(ItemType.GoldOre));
            Assert.AreEqual(5, container.Inventory.TotalCount(ItemType.DiamondOre));
            Assert.AreEqual(0, container.Inventory.TotalCount(ItemType.IronOre));
            Assert.AreEqual(iron, unloader.Moved);
            Assert.AreEqual(0, OnBelts(), "벨트에 남았다");
            Assert.AreEqual(0, furnace.OreBuffer.TotalCount() + furnace.MoltenAmount);
            Assert.AreEqual(0, caster.OutputBuffer.TotalCount());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 통합_지정_없이_섞어_보내면_용광로가_한_종류만_받아_라인이_멈춘다_그래서_지정이_필요하다()
        {
            // 같은 라인을 지정 없이 — 용광로가 처음 받은 금속으로 잠겨 다른 광석을 거부하고, 벨트는 그 자리에서 선다(역압).
            int x0 = (int)SurfaceWorld.ValleyX + 12;
            int z0 = (int)SurfaceWorld.LaneZ + 6;
            var cCell = new Vector3Int(x0, 0, z0);
            var uCell = cCell + Facing.East.Delta();
            var container = PutStorage(cCell, StorageTier.Container);
            var unloader = PutUnloader(uCell, Facing.East);
            var belt = new List<Vector3Int> { uCell + Facing.East.Delta(), uCell + Facing.East.Delta() * 2 };
            foreach (var c in belt) Assert.GreaterOrEqual(Net.Place(c, ConveyorKind.Straight, Facing.East, true), 0);
            Inv.Add(ItemType.Furnace, 1);
            var furnace = Yard.InstallFurnace(uCell + Facing.East.Delta() * 3);
            Assert.IsNotNull(furnace);

            container.Inventory.Add(ItemType.CopperOre, 4);
            container.Inventory.Add(ItemType.IronOre, 4);
            Run(30f);

            int total = container.Inventory.TotalCount() + OnBelts() + furnace.OreBuffer.TotalCount() + furnace.MoltenAmount;
            Debug.Log($"[검증] 지정 없이 섞어 보냄 — 용광로 잠금 {furnace.LockedMetal}, 벨트에 서 있는 것 {OnBelts()}개, 컨테이너 {container.Inventory.TotalCount()}개, 총량 {total}");
            Assert.AreEqual(MetalKind.Copper, furnace.LockedMetal, "구리(순서상 첫 종류)로 잠겨야 한다");
            Assert.AreEqual(8, total, "아이템이 사라졌다(멈추는 것이지 버려지는 것이 아니다)");
            Assert.Greater(OnBelts(ItemType.IronOre), 0, "철이 벨트 끝에 걸려 서 있어야 한다 — 라인이 그 철 뒤로 막힌다");
            Assert.Greater(container.Inventory.TotalCount(ItemType.IronOre) + OnBelts(ItemType.IronOre), 0);
            yield return null;
        }

        // ── 13. 성능 ─────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 언로더_백_개가_돌아도_Step_비용이_작다()
        {
            // 10 x 10 줄: 저장고 → 언로더 → 벨트 1칸 → 받는 상자. 각 저장고에 구리 2000개(쉬지 않고 돈다).
            var unloaders = new List<Unloader>();
            var sources = new List<StorageBox>();
            for (int row = 0; row < 10; row++)
                for (int col = 0; col < 10; col++)
                {
                    var src = Cell(4 + col * 5, TestDepth, 6 + row * 3);
                    var box = PutStorage(src, StorageTier.Container);
                    sources.Add(box);
                    box.Inventory.Add(ItemType.CopperOre, 2000);
                    var u = PutUnloader(src + Facing.East.Delta(), Facing.East);
                    BeltLine(src + Facing.East.Delta() * 2, Facing.East, 1);
                    PutStorage(src + Facing.East.Delta() * 3, StorageTier.Container);
                    unloaders.Add(u);
                }
            Assert.AreEqual(100, Yard.UnloaderCount);

            for (int i = 0; i < 120; i++) Yard.Step(Dt);   // 예열

            const int steps = 600;
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < steps; i++) Yard.Step(Dt);
            watch.Stop();
            double withMs = watch.Elapsed.TotalMilliseconds / steps;
            int moved = 0;
            foreach (var u in unloaders) moved += u.Moved;

            // 최악의 낭비 — 저장고가 비어 벨트는 늘 비어 있는데 매 프레임 "꺼낼 게 있나" 를 훑는 상태(종류 12 x 칸 100 을 저장고마다)
            foreach (var box in sources) box.Inventory.Clear();
            for (int i = 0; i < 300; i++) Yard.Step(Dt);   // 벨트에 남은 것이 빠지고 안정될 때까지
            int movedIdle0 = 0;
            foreach (var u in unloaders) movedIdle0 += u.Moved;
            watch.Restart();
            for (int i = 0; i < steps; i++) Yard.Step(Dt);
            watch.Stop();
            double idleMs = watch.Elapsed.TotalMilliseconds / steps;
            int movedIdle1 = 0;
            foreach (var u in unloaders) movedIdle1 += u.Moved;
            Assert.AreEqual(movedIdle0, movedIdle1, "빈 저장고에서 뭔가 꺼냈다");

            // 같은 판에서 언로더만 없앤 기준선 (저장고·벨트·상자는 그대로)
            foreach (var u in new List<Unloader>(unloaders)) Assert.IsTrue(Yard.RemoveUnloader(u));
            Assert.AreEqual(0, Yard.UnloaderCount);
            for (int i = 0; i < 60; i++) Yard.Step(Dt);
            watch.Restart();
            for (int i = 0; i < steps; i++) Yard.Step(Dt);
            watch.Stop();
            double withoutMs = watch.Elapsed.TotalMilliseconds / steps;

            Debug.Log($"[성능] 언로더 100개 — Step 평균: 모두 돌고 있을 때 {withMs:0.000} ms / 저장고가 비어 매 프레임 훑기만 할 때(최악) {idleMs:0.000} ms / 언로더 없이 {withoutMs:0.000} ms{NL}" +
                      $"        → 언로더 몫: 돌 때 {(withMs - withoutMs) * 1000:0} µs ({(withMs - withoutMs) * 10:0.0} µs/개), 훑기만 할 때 {(idleMs - withoutMs) * 1000:0} µs ({(idleMs - withoutMs) * 10:0.0} µs/개)");
            Assert.Greater(moved, 100 * 2 * 10 - 400, "언로더들이 안 돌았다");
            Assert.Less(withMs, 2.0, "언로더 100개의 Step 비용이 너무 크다");
            Assert.Less(idleMs, 2.0, "빈 저장고를 훑는 언로더 100개의 Step 비용이 너무 크다");
            yield return null;
        }
    }
}
