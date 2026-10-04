using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Save;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 2b 컨베이어. 흐름·역압·병합·분산·수직·지지·처리량·성능·세이브.
    ///
    /// 시간은 MachineYard.Step(dt) 을 직접 밀어 결정론적으로 굴린다.
    /// 프레임에 기대는 검사는 "실제 프레임에서도 한 번만 도는가" 를 볼 때만 쓴다 —
    /// 2a 에서 추출기가 두 곳에서 Tick 되어 정확히 2배로 산출한 사고가 있었고,
    /// Tick 을 손으로 부르는 테스트로는 그게 안 잡혔다.
    /// </summary>
    public class ConveyorTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        string savePath;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        ConveyorNetwork Net => bootstrap.Yard.Conveyors;

        /// <summary>시험용 통로를 낼 깊이. 약한 돌층이라 위아래가 전부 고체다.</summary>
        const int TestDepth = 6;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            savePath = Path.Combine(Path.GetTempPath(),
                                    $"projectmine-conveyor-{Random.Range(100000, 999999)}.json");

            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            bootstrap.PlayerController.enabled = false;
            bootstrap.Miner.enabled = false;
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
            bootstrap.Yard.enabled = false;      // 시간은 Step 으로 직접 민다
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

        // ── 무대 만들기 ───────────────────────────────────────────────────────

        /// <summary>한 칸을 비운다. 아래 칸은 그대로 두므로(자연 지층 = 정수 평면 바닥) 벨트가 설 자리가 된다.</summary>
        void Carve(Vector3Int cell) => CellStage.ClearCell(World, cell);

        /// <summary>
        /// 지지 소실 무대: 칸 아래 칸을 통째로 비운다. 굴착(보호를 거친다)이 아니라 **밀도를 직접 쓴다** — 굴착 보호가 생긴 뒤로는
        /// 곡괭이·드릴 구로는 설치물 바로 아래를 못 깎으므로, "평탄화·치트·직접 편집으로 바닥이 사라진 경우" 를 이 길로 만든다.
        /// </summary>
        void RemoveSupportUnder(Vector3Int cell) => CellStage.ClearCell(World, cell + Vector3Int.down);

        Vector3Int Cell(int x, int depth, int z) => new Vector3Int(x, WorldSettings.YOfDepth(depth), z);

        /// <summary>from 에서 dir 방향으로 length 칸을 비우고 직진 벨트를 깐다.</summary>
        List<Vector3Int> LayLine(Vector3Int from, Facing dir, int length,
                                 ConveyorKind kind = ConveyorKind.Straight)
        {
            var cells = new List<Vector3Int>(length);
            for (int i = 0; i < length; i++)
            {
                var c = from + dir.Delta() * i;
                Carve(c);
                cells.Add(c);
            }
            foreach (var c in cells)
                Assert.GreaterOrEqual(Net.Place(c, kind, dir, true), 0, $"{c} 에 벨트를 못 놓았다");
            return cells;
        }

        StorageBox PutBox(Vector3Int cell)
        {
            Carve(cell);
            bootstrap.Inventory.Add(ItemType.StorageBox, 1);
            var box = Yard.InstallBox(cell);
            Assert.IsNotNull(box, $"{cell} 에 상자를 못 놓았다");
            return box;
        }

        /// <summary>dt 를 잘게 나눠 seconds 만큼 민다. 프레임과 같은 간격이라 실기와 어긋나지 않는다.</summary>
        void Run(float seconds)
        {
            const float dt = 1f / 60f;
            int steps = Mathf.RoundToInt(seconds / dt);
            for (int i = 0; i < steps; i++) Yard.Step(dt);
        }

        // ── 1. 흐름 ──────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 컨베이어가_아이템을_상자까지_옮긴다()
        {
            var start = Cell(20, TestDepth, 20);
            var line = LayLine(start, Facing.North, 6);
            var box = PutBox(start + Facing.North.Delta() * 6);

            Net.TryInject(start - Facing.North.Delta(), ItemType.CopperOre);
            Assert.AreEqual(ItemType.CopperOre, Net.ItemAt(start), "첫 칸에 안 실렸다");

            // 6칸을 지나 상자까지. 칸당 0.5초 = 3초 + 여유
            float expected = line.Count * ConveyorSpec.SecondsPerCell;
            Run(expected + 0.5f);

            Debug.Log($"[검증] 컨베이어 흐름\n" +
                      $"        {line.Count}칸 라인, 초당 {ConveyorSpec.ItemsPerSecond:0.#}개 → 칸당 {ConveyorSpec.SecondsPerCell:0.00}초\n" +
                      $"        예상 도착 {expected:0.0}초, {expected + 0.5f:0.0}초 굴린 뒤 상자 {box.Inventory.TotalCount()}개\n" +
                      $"        라인 위에 남은 아이템 {Net.ItemCount}개");

            Assert.AreEqual(1, box.Inventory.TotalCount(ItemType.CopperOre), "상자에 안 들어갔다");
            Assert.AreEqual(0, Net.ItemCount, "벨트 위에 아이템이 남았다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 추출기가_인접_벨트로_자동_배출한다()
        {
            Assert.IsTrue(FindVein(out var origin, out var type), "시험용 광맥을 못 찾았다");

            bootstrap.Inventory.Add(ItemType.ExtractorLarge, 1);
            var e = Yard.InstallExtractor(origin, type, ExtractorTier.Large);
            Assert.IsNotNull(e);

            // 추출기 발밑 칸의 북쪽에 라인을 깔고 끝에 상자를 둔다
            var from = ConveyorSettings.CellOf(e.transform.position);
            var start = from + Facing.North.Delta();
            var line = LayLine(start, Facing.North, 4);
            var box = PutBox(start + Facing.North.Delta() * 4);

            // 대형 0.1개/초 → 60초에 6개
            Run(60f + line.Count * ConveyorSpec.SecondsPerCell + 1f);

            Debug.Log($"[검증] 추출기 → 컨베이어 → 상자 (대형 {ExtractorSpec.ItemsPerSecond(ExtractorTier.Large):0.00}개/초, 60초)\n" +
                      $"        추출기 칸 {from}, 라인 {line.Count}칸, 상자 {box.Inventory.TotalCount()}개\n" +
                      $"        추출기 버퍼 {e.Inventory.TotalCount()}개 (연결돼 있으면 차지 않는다)\n" +
                      $"        벨트 위 {Net.ItemCount}개");

            Assert.GreaterOrEqual(box.Inventory.TotalCount(e.Produced), 5, "상자에 거의 안 들어왔다");
            Assert.LessOrEqual(e.Inventory.TotalCount(), 1, "추출기 버퍼가 비워지지 않았다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 추출기는_인접_벨트_여럿에_번갈아_내보낸다()
        {
            Assert.IsTrue(FindVeinWithMargin(5, out var origin, out var type), "사방 5칸 여유가 있는 광맥을 못 찾았다");
            bootstrap.Inventory.Add(ItemType.ExtractorLarge, 1);
            var e = Yard.InstallExtractor(origin, type, ExtractorTier.Large);
            Assert.IsNotNull(e, "추출기를 못 놓았다");
            var from = Extractor.CellOf(origin);

            // 북·동·남 세 방향에 3칸 라인 + 끝에 상자. 서쪽은 비워 둔다 (출구가 아닌 이웃).
            var dirs = new[] { Facing.North, Facing.East, Facing.South };
            var boxes = new Dictionary<Facing, StorageBox>();
            foreach (var d in dirs)
            {
                LayLine(from + d.Delta(), d, 3);
                boxes[d] = PutBox(from + d.Delta() * 4);
            }

            // 산출(0.1개/초)을 기다리지 않고 버퍼에 미리 넣는다. 벨트 2개/초 x 3라인이면 5초 안에 다 빠진다.
            const int N = 30;
            e.Inventory.Add(e.Produced, N);
            Run(12f);

            int n = boxes[Facing.North].Inventory.TotalCount(), ea = boxes[Facing.East].Inventory.TotalCount(),
                so = boxes[Facing.South].Inventory.TotalCount();
            int total = n + ea + so + Net.ItemCount + e.Inventory.TotalCount();
            int chutes = 0;
            foreach (Transform t in e.transform)
                if (t.name.StartsWith("Chute") && t.gameObject.activeSelf) chutes++;

            Debug.Log($"[검증] 추출기 다중 출구 — 벨트 {dirs.Length}방향 + 12초 (버퍼 {N}개 + 산출 1개)\n" +
                      $"        상자 북 {n} / 동 {ea} / 남 {so}  (합 {n + ea + so}, 벨트 위 {Net.ItemCount}, 버퍼 {e.Inventory.TotalCount()} → 총 {total})\n" +
                      $"        활성 홈통 {chutes}개 (출구마다 하나)\n" +
                      $"        (수정 전: 북 {N}+ / 동 0 / 남 0, 홈통 1개 — 북·동·남·서 순 첫 번째만 받았다)");

            Assert.GreaterOrEqual(total, N, "아이템이 증발했다");
            Assert.Greater(ea, 0, "동쪽 벨트가 하나도 못 받았다");
            Assert.Greater(so, 0, "남쪽 벨트가 하나도 못 받았다");
            Assert.LessOrEqual(Mathf.Max(n, ea, so) - Mathf.Min(n, ea, so), 2, $"균등하지 않다 (북 {n} / 동 {ea} / 남 {so})");
            Assert.AreEqual(3, chutes, "홈통이 출구마다 없다");
            Assert.AreEqual(3, e.OutletCount, "출구가 셋이 아니다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 추출기_출구_하나가_막히면_나머지로_내보낸다()
        {
            Assert.IsTrue(FindVeinWithMargin(5, out var origin, out var type), "사방 5칸 여유가 있는 광맥을 못 찾았다");
            bootstrap.Inventory.Add(ItemType.ExtractorLarge, 1);
            var e = Yard.InstallExtractor(origin, type, ExtractorTier.Large);
            var from = Extractor.CellOf(origin);

            LayLine(from + Facing.North.Delta(), Facing.North, 3);
            var northBox = PutBox(from + Facing.North.Delta() * 4);
            LayLine(from + Facing.East.Delta(), Facing.East, 3);
            var eastBox = PutBox(from + Facing.East.Delta() * 4);

            // 동쪽 상자를 다른 광종으로 가득 채운다 → 동쪽 라인은 3칸까지 차고 막힌다
            var filler = e.Produced == ItemType.CopperOre ? ItemType.IronOre : ItemType.CopperOre;
            eastBox.Inventory.Add(filler, eastBox.Inventory.Capacity);

            const int N = 20;
            e.Inventory.Add(e.Produced, N);
            Run(15f);

            int n = northBox.Inventory.TotalCount(), ea = eastBox.Inventory.TotalCount(e.Produced);
            int total = n + ea + Net.ItemCount + e.Inventory.TotalCount();
            Debug.Log($"[검증] 추출기 출구 하나가 막힘 (동쪽 상자 가득)\n" +
                      $"        북 상자 {n}개, 동 상자(산출물) {ea}개, 벨트 위 {Net.ItemCount}개 (동 라인 3칸에 갇힘), 버퍼 {e.Inventory.TotalCount()}개 → 총 {total}\n" +
                      $"        막힌 출구는 건너뛰고 북으로 계속 내보낸다 (분산과 같은 규칙)");

            Assert.GreaterOrEqual(total, N, "아이템이 증발했다");   // 15초 동안 산출된 1개가 더해질 수 있다
            Assert.AreEqual(0, ea, "가득 찬 상자에 들어갔다");
            Assert.AreEqual(3, Net.ItemCount, "동 라인 3칸이 차지 않았다 — 동쪽을 시도하지 않았다 (첫 출구만 쓰던 동작)");
            Assert.GreaterOrEqual(n, N - 3, "막힌 출구 때문에 북쪽으로도 못 내보냈다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 추출기_출구는_수평이_우선이고_없을_때만_수직이다()
        {
            Assert.IsTrue(FindVeinWithMargin(5, out var origin, out var type));
            bootstrap.Inventory.Add(ItemType.ExtractorLarge, 1);
            var e = Yard.InstallExtractor(origin, type, ExtractorTier.Large);
            var from = Extractor.CellOf(origin);

            // 위 칸에 올림 수직 벨트 (지지: 아래가 추출기 칸이라 Air — CanPlace 로는 못 놓으므로 Restore 로 직접 놓는다)
            var above = from + Vector3Int.up;
            Carve(above);
            Assert.GreaterOrEqual(Net.Restore(above, ConveyorKind.Vertical, Facing.North, true, ItemType.None, 0f), 0);
            LayLine(from + Facing.North.Delta(), Facing.North, 2);
            Yard.Step(0.01f);
            int withHorizontal = e.OutletCount; var first = e.OutletAt(0);

            Net.Remove(from + Facing.North.Delta());
            Net.Remove(from + Facing.North.Delta() * 2);
            Yard.Step(0.01f);
            int verticalOnly = e.OutletCount; var firstV = e.OutletAt(0);

            Debug.Log($"[검증] 추출기 출구 우선순위\n" +
                      $"        북 수평 + 위 수직: 출구 {withHorizontal}개, 첫 출구 {first} (수평만)\n" +
                      $"        수평을 떼면: 출구 {verticalOnly}개, 첫 출구 {firstV} (위)");

            Assert.AreEqual(1, withHorizontal, "수평이 있는데 수직 벨트도 출구로 셌다 — 위를 스쳐 가는 라인이 산출을 나눠 갖는다");
            Assert.AreEqual(Facing.North.Delta(), first);
            Assert.AreEqual(1, verticalOnly);
            Assert.AreEqual(Vector3Int.up, firstV, "수평이 없으면 위 수직 벨트가 출구여야 한다");
            yield return null;
        }

        // ── 2. 역압 ──────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 상자가_가득_차면_역압이_추출기까지_올라간다()
        {
            Assert.IsTrue(FindVein(out var origin, out var type));
            bootstrap.Inventory.Add(ItemType.ExtractorLarge, 1);
            var e = Yard.InstallExtractor(origin, type, ExtractorTier.Large);

            var from = ConveyorSettings.CellOf(e.transform.position);
            var start = from + Facing.North.Delta();
            var line = LayLine(start, Facing.North, 3);
            var box = PutBox(start + Facing.North.Delta() * 3);

            // 상자를 가득 채운다 (다른 광종으로 20칸 전부)
            var filler = e.Produced == ItemType.CopperOre ? ItemType.IronOre : ItemType.CopperOre;
            box.Inventory.Add(filler, box.Inventory.Capacity);
            Assert.AreEqual(0, box.Inventory.RoomFor(e.Produced), "상자가 안 찼다");

            Run(120f);

            int onBelt = Net.ItemCount;
            Debug.Log($"[검증] 역압 전파 (상자 가득 → 벨트 → 추출기)\n" +
                      $"        상자 {box.Inventory.TotalCount()}/{box.Inventory.Capacity}개 (가득)\n" +
                      $"        벨트 {line.Count}칸 중 {onBelt}칸이 아이템을 물고 멈춤\n" +
                      $"        추출기 버퍼 {e.Inventory.TotalCount()}/{ExtractorSpec.Capacity}개, 가동중={e.IsRunning}\n" +
                      $"        (120초 x 0.1개/초 = 12개가 나왔어야 하는데 라인+버퍼에 갇혀 있다)");

            Assert.AreEqual(line.Count, onBelt, "벨트가 끝까지 밀리지 않았다");
            Assert.AreEqual(0, box.Inventory.TotalCount(e.Produced), "가득 찬 상자에 들어갔다");
            Assert.Greater(e.Inventory.TotalCount(), 0, "추출기 버퍼에 쌓이지 않았다 — 아이템이 증발했다");
            yield return null;
        }

        // ── 3. 병합 / 분산 ───────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 병합은_양쪽_입력을_공평하게_받는다()
        {
            // 두 라인이 남쪽에서 올라와 병합 칸으로 들어간다.
            //   A 라인: 서쪽에서 동쪽으로  /  B 라인: 동쪽에서 서쪽으로  →  병합 → 북쪽 상자
            var merge = Cell(30, TestDepth, 30);
            Carve(merge);
            Assert.GreaterOrEqual(Net.Place(merge, ConveyorKind.Merge, Facing.North, true), 0);

            var aFeed = merge + Facing.West.Delta();
            var bFeed = merge + Facing.East.Delta();
            Carve(aFeed); Carve(bFeed);
            Assert.GreaterOrEqual(Net.Place(aFeed, ConveyorKind.Straight, Facing.East, true), 0);
            Assert.GreaterOrEqual(Net.Place(bFeed, ConveyorKind.Straight, Facing.West, true), 0);

            var box = PutBox(merge + Facing.North.Delta());

            // 두 입력을 계속 포화 상태로 유지한다
            const float dt = 1f / 60f;
            int steps = Mathf.RoundToInt(60f / dt);
            int fedA = 0, fedB = 0;
            for (int i = 0; i < steps; i++)
            {
                if (Net.ItemAt(aFeed) == ItemType.None
                    && Net.TryInject(aFeed - Facing.East.Delta(), ItemType.CopperOre)) fedA++;
                if (Net.ItemAt(bFeed) == ItemType.None
                    && Net.TryInject(bFeed - Facing.West.Delta(), ItemType.IronOre)) fedB++;
                Yard.Step(dt);
            }

            int gotA = box.Inventory.TotalCount(ItemType.CopperOre);
            int gotB = box.Inventory.TotalCount(ItemType.IronOre);
            Debug.Log($"[검증] 병합 — 두 입력이 모두 포화일 때 60초\n" +
                      $"        A(서→동) 투입 {fedA} → 상자 {gotA}개\n" +
                      $"        B(동→서) 투입 {fedB} → 상자 {gotB}개\n" +
                      $"        합계 {gotA + gotB}개 (이론 최대 {60f * ConveyorSpec.ItemsPerSecond:0}개)\n" +
                      $"        밀어넣기로 받으면 배열 순서가 승자를 정해 한쪽이 0개가 된다 — 그래서 당겨온다");

            Assert.Greater(gotA, 0, "A 입력이 통째로 굶었다");
            Assert.Greater(gotB, 0, "B 입력이 통째로 굶었다");
            int diff = Mathf.Abs(gotA - gotB);
            Assert.LessOrEqual(diff, 2, $"한쪽으로 치우쳤다 (A {gotA} / B {gotB})");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 분산은_세_방향으로_고르게_나누고_한쪽이_막혀도_멈추지_않는다()
        {
            var split = Cell(40, TestDepth, 40);
            Carve(split);
            Assert.GreaterOrEqual(Net.Place(split, ConveyorKind.Split, Facing.North, true), 0);

            var boxes = new Dictionary<Facing, StorageBox>();
            foreach (var f in new[] { Facing.North, Facing.West, Facing.East })
                boxes[f] = PutBox(split + f.Delta());

            const float dt = 1f / 60f;
            for (int i = 0; i < Mathf.RoundToInt(30f / dt); i++)
            {
                if (Net.ItemAt(split) == ItemType.None)
                    Net.TryInject(split - Facing.North.Delta(), ItemType.CopperOre);
                Yard.Step(dt);
            }

            int n = boxes[Facing.North].Inventory.TotalCount();
            int w = boxes[Facing.West].Inventory.TotalCount();
            int e = boxes[Facing.East].Inventory.TotalCount();

            // 한 가지를 막는다 — 나머지로 계속 흘러야 한다
            boxes[Facing.West].Inventory.Add(ItemType.GoldOre, boxes[Facing.West].Inventory.Capacity);
            int before = n + w + e;
            for (int i = 0; i < Mathf.RoundToInt(30f / dt); i++)
            {
                if (Net.ItemAt(split) == ItemType.None)
                    Net.TryInject(split - Facing.North.Delta(), ItemType.CopperOre);
                Yard.Step(dt);
            }
            int after = boxes[Facing.North].Inventory.TotalCount(ItemType.CopperOre)
                      + boxes[Facing.West].Inventory.TotalCount(ItemType.CopperOre)
                      + boxes[Facing.East].Inventory.TotalCount(ItemType.CopperOre);

            Debug.Log($"[검증] 분산 — 30초 균등 분배 후 한 가지를 막고 다시 30초\n" +
                      $"        앞 {n} / 왼 {w} / 오 {e}  (합 {before})\n" +
                      $"        왼쪽 상자를 가득 채운 뒤: 합 {after} (막힌 가지에서 교착하지 않았다)");

            Assert.Greater(n, 0); Assert.Greater(w, 0); Assert.Greater(e, 0);
            Assert.LessOrEqual(Mathf.Max(n, w, e) - Mathf.Min(n, w, e), 2, "세 방향이 고르지 않다");
            Assert.Greater(after, before, "한 가지가 막히자 전체가 멈췄다");
            yield return null;
        }

        // ── 4. 수직 ──────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 수직_컨베이어가_높이를_넘긴다()
        {
            // 깊이 8 에서 깊이 5 까지 세 칸을 올린다
            var bottom = Cell(50, 8, 50);
            for (int d = 8; d >= 4; d--) Carve(Cell(50, d, 50));

            var lifts = new List<Vector3Int>();
            for (int d = 8; d >= 6; d--)
            {
                var c = Cell(50, d, 50);
                Assert.GreaterOrEqual(Net.Place(c, ConveyorKind.Vertical, Facing.North, up: true), 0,
                                      $"깊이 {d} 수직 벨트를 못 놓았다 — 지지 규칙이 벨트 위 벨트를 막고 있다");
                lifts.Add(c);
            }

            // 꼭대기에서 수평으로 한 칸 나가 상자로
            var top = Cell(50, 5, 50);
            Carve(top);
            Assert.GreaterOrEqual(Net.Place(top, ConveyorKind.Straight, Facing.North, true), 0);
            var box = PutBox(top + Facing.North.Delta());

            // 수직 벨트도 수평 입력(뒤 칸)으로 받는다. 아래에서 밀어넣는 것은 그 아래 수직 벨트의 몫이다.
            Net.TryInject(bottom - Facing.North.Delta(), ItemType.GoldOre);
            Assert.AreEqual(ItemType.GoldOre, Net.ItemAt(bottom), "맨 아래 수직 벨트에 안 실렸다");

            Run((lifts.Count + 2) * ConveyorSpec.SecondsPerCell + 1f);

            Debug.Log($"[검증] 수직 컨베이어 — 깊이 8 → 5 (3칸 상승)\n" +
                      $"        수직 벨트 {lifts.Count}개를 쌓았다 (아래 벨트가 위 벨트를 받친다)\n" +
                      $"        꼭대기 수평 1칸 → 상자 {box.Inventory.TotalCount()}개\n" +
                      $"        올린 높이 {lifts.Count}m");

            Assert.AreEqual(1, box.Inventory.TotalCount(ItemType.GoldOre), "높이를 못 넘었다");
            yield return null;
        }

        // ── 4b. 정밀 컨베이어 (2d-1) ─────────────────────────────────────────

        [UnityTest]
        public IEnumerator 정밀_컨베이어는_미지정_상태에서_전부_직진한다()
        {
            var p = Cell(60, TestDepth, 10);
            Carve(p); Carve(p + Facing.North.Delta()); Carve(p + Facing.West.Delta());
            int pi = Net.Place(p, ConveyorKind.PrecisionLeft, Facing.North, true);
            Assert.GreaterOrEqual(pi, 0);
            Assert.AreEqual(ItemType.None, Net.FilterOf(pi), "새로 놓은 정밀 컨베이어는 미지정이어야 한다");

            var frontBox = PutBox(p + Facing.North.Delta() * 2);
            var sideBox = PutBox(p + Facing.West.Delta() * 2);
            // 앞·옆 둘 다 벨트 한 칸을 거쳐야 조준·역압 판정과 같은 모양이 된다
            Assert.GreaterOrEqual(Net.Place(p + Facing.North.Delta(), ConveyorKind.Straight, Facing.North, true), 0);
            Assert.GreaterOrEqual(Net.Place(p + Facing.West.Delta(), ConveyorKind.Straight, Facing.West, true), 0);

            Net.TryInject(p - Facing.North.Delta(), ItemType.CopperOre);
            Run(2f * ConveyorSpec.SecondsPerCell + 0.5f);
            int frontAfterCopper = frontBox.Inventory.TotalCount(ItemType.CopperOre);

            Net.TryInject(p - Facing.North.Delta(), ItemType.IronOre);
            Run(2f * ConveyorSpec.SecondsPerCell + 0.5f);
            int frontAfterIron = frontBox.Inventory.TotalCount(ItemType.IronOre);

            Debug.Log($"[검증] 정밀 컨베이어 미지정 — 구리·철 둘 다 직진\n" +
                      $"        앞 상자: 구리 {frontAfterCopper}개, 철 {frontAfterIron}개 / 옆 상자: {sideBox.Inventory.TotalCount()}개 (0이어야 한다)");

            Assert.AreEqual(1, frontAfterCopper, "미지정인데 구리가 직진하지 않았다");
            Assert.AreEqual(1, frontAfterIron, "미지정인데 철이 직진하지 않았다");
            Assert.AreEqual(0, sideBox.Inventory.TotalCount(), "미지정인데 옆으로 갈라졌다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 정밀_컨베이어는_지정한_광종만_갈라내고_나머지는_직진한다()
        {
            var p = Cell(60, TestDepth, 20);
            Carve(p); Carve(p + Facing.North.Delta()); Carve(p + Facing.West.Delta());
            int pi = Net.Place(p, ConveyorKind.PrecisionLeft, Facing.North, true);
            Net.SetFilter(p, ItemType.CopperOre);
            Assert.AreEqual(ItemType.CopperOre, Net.FilterOf(pi));

            var frontBox = PutBox(p + Facing.North.Delta() * 2);
            var sideBox = PutBox(p + Facing.West.Delta() * 2);
            Assert.GreaterOrEqual(Net.Place(p + Facing.North.Delta(), ConveyorKind.Straight, Facing.North, true), 0);
            Assert.GreaterOrEqual(Net.Place(p + Facing.West.Delta(), ConveyorKind.Straight, Facing.West, true), 0);

            Net.TryInject(p - Facing.North.Delta(), ItemType.CopperOre);
            Run(2f * ConveyorSpec.SecondsPerCell + 0.5f);
            Net.TryInject(p - Facing.North.Delta(), ItemType.IronOre);
            Run(2f * ConveyorSpec.SecondsPerCell + 0.5f);

            Debug.Log($"[검증] 정밀 컨베이어 지정(구리) — 구리는 옆으로, 철은 직진\n" +
                      $"        앞 상자(철) {frontBox.Inventory.TotalCount(ItemType.IronOre)}개, " +
                      $"옆 상자(구리) {sideBox.Inventory.TotalCount(ItemType.CopperOre)}개");

            Assert.AreEqual(1, sideBox.Inventory.TotalCount(ItemType.CopperOre), "지정 광종(구리)이 옆으로 안 갈라졌다");
            Assert.AreEqual(0, frontBox.Inventory.TotalCount(ItemType.CopperOre), "지정 광종이 직진으로 새어 나갔다");
            Assert.AreEqual(1, frontBox.Inventory.TotalCount(ItemType.IronOre), "미지정 광종(철)이 직진하지 않았다");
            Assert.AreEqual(0, sideBox.Inventory.TotalCount(ItemType.IronOre), "미지정 광종이 옆으로 샜다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 정밀_컨베이어는_갈라지는_쪽이_막히면_거기서_기다리고_뒤도_막히며_직진_쪽이_막혀도_영향받지_않는다()
        {
            var p = Cell(60, TestDepth, 30);
            var feeder = p - Facing.North.Delta();
            Carve(p); Carve(feeder); Carve(p + Facing.North.Delta()); Carve(p + Facing.West.Delta());
            int pi = Net.Place(p, ConveyorKind.PrecisionLeft, Facing.North, true);
            Net.SetFilter(p, ItemType.CopperOre);
            Assert.GreaterOrEqual(Net.Place(feeder, ConveyorKind.Straight, Facing.North, true), 0);

            // 상자는 정밀 컨베이어 바로 옆(직결)이어야 한다 — 중간에 벨트를 하나 끼우면 막힌 상자 대신
            // 그 벨트가 대신 막혀서, "정밀 컨베이어 자신이 자리를 지킨다" 는 이 검증의 전제가 깨진다
            // (실제로 처음엔 중간에 직진 벨트를 하나씩 끼웠다가 p 가 아니라 그 벨트에서 멎는 바람에 실패했다).
            var frontBox = PutBox(p + Facing.North.Delta());
            var sideBox = PutBox(p + Facing.West.Delta());

            // 1) 옆(갈라지는 쪽) 상자를 가득 채운다 — 구리가 갈 곳이 없다
            sideBox.Inventory.Add(ItemType.IronOre, sideBox.Inventory.Capacity);

            Net.TryInject(feeder - Facing.North.Delta(), ItemType.CopperOre);
            Run(ConveyorSpec.SecondsPerCell + 0.3f);   // feeder → p 까지는 온다
            Assert.AreEqual(ItemType.CopperOre, Net.ItemAt(p), "구리가 정밀 컨베이어까지 못 왔다");

            // 뒤에서 두 번째 아이템(철, 미지정)을 밀어넣는다 — p 가 구리를 물고 있어 자리가 없어야 한다
            bool secondInjected = Net.TryInject(feeder - Facing.North.Delta(), ItemType.IronOre);
            Run(2f);   // 충분히 굴려도 구리가 빠지지 않는 한 철도 못 온다

            Debug.Log($"[검증] 정밀 컨베이어 정체 — 갈라지는 쪽(구리 목적지)이 막힘\n" +
                      $"        p 위 아이템 {Net.ItemAt(p)} (구리여야 한다 — 못 나갔다)\n" +
                      $"        뒤에 밀어넣은 철: 이번 프레임 성공={secondInjected}, feeder 위 {Net.ItemAt(feeder)} (철이면 뒤도 막힌 것)\n" +
                      $"        옆 상자(가득) {sideBox.Inventory.TotalCount()}/{sideBox.Inventory.Capacity}, 앞 상자 {frontBox.Inventory.TotalCount()}");

            Assert.AreEqual(ItemType.CopperOre, Net.ItemAt(p), "갈라지는 쪽이 막혔는데 자리를 떠났다(직진으로 샜다면 분류가 깨진 것이다)");
            Assert.AreEqual(0, frontBox.Inventory.TotalCount(), "막힌 지정 광종이 직진 쪽 상자로 들어갔다");
            // 뒤(feeder)도 막혀 있어야 한다 — p 의 자리가 안 비었으므로 철이 p 까지 못 오고 feeder 에 머문다
            Assert.AreEqual(ItemType.IronOre, Net.ItemAt(feeder), "정지된 정밀 컨베이어 뒤가 막히지 않았다 — 미지정 아이템까지 함께 대기해야 한다");

            // 2) 옆 상자를 비우면 곧바로 풀린다
            sideBox.Inventory.Remove(ItemType.IronOre, sideBox.Inventory.Capacity);
            Run(2f * ConveyorSpec.SecondsPerCell + 0.5f);   // p→옆상자, feeder→p 순서로 두 칸

            Debug.Log($"        옆 상자를 비운 뒤: 옆 상자(구리) {sideBox.Inventory.TotalCount(ItemType.CopperOre)}, " +
                      $"앞 상자(철) {frontBox.Inventory.TotalCount(ItemType.IronOre)}");
            Assert.AreEqual(1, sideBox.Inventory.TotalCount(ItemType.CopperOre), "자리가 생겼는데도 구리가 안 빠졌다");
            Assert.AreEqual(1, frontBox.Inventory.TotalCount(ItemType.IronOre), "구리가 빠진 뒤 철도 이어서 직진해야 한다");

            // 3) 반대로 직진 쪽을 막아도 지정 광종은 그대로 갈라지는 쪽으로 나가야 한다
            frontBox.Inventory.Add(ItemType.GoldOre, frontBox.Inventory.Capacity);
            Net.TryInject(feeder - Facing.North.Delta(), ItemType.CopperOre);
            Run(2f * ConveyorSpec.SecondsPerCell + 0.5f);
            Debug.Log($"        직진 쪽을 막은 뒤 구리 투입: 옆 상자(구리) {sideBox.Inventory.TotalCount(ItemType.CopperOre)}개");
            Assert.AreEqual(2, sideBox.Inventory.TotalCount(ItemType.CopperOre), "직진 쪽이 막혀도 지정 광종은 갈라지는 쪽으로 나가야 한다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 정밀_컨베이어_옆의_병합은_지금_그쪽으로_나가는_아이템만_당겨간다()
        {
            // p 는 북쪽을 보는 정밀좌(지정: 구리) — 좌측(서쪽) 이웃이 갈라지는 쪽이다.
            var p = Cell(60, TestDepth, 40);
            var m = p + Facing.West.Delta();   // 병합 칸 — p 의 갈라지는 쪽 이웃
            Carve(p); Carve(m); Carve(m + Facing.West.Delta());
            int pi = Net.Place(p, ConveyorKind.PrecisionLeft, Facing.North, true);
            Net.SetFilter(p, ItemType.CopperOre);
            // 병합은 뒤(behind = facing 의 반대)에서 받는다. facing=West 로 두면 behind = East = p 쪽이다.
            Assert.GreaterOrEqual(Net.Place(m, ConveyorKind.Merge, Facing.West, true), 0);
            var box = PutBox(m + Facing.West.Delta() * 2);
            Assert.GreaterOrEqual(Net.Place(m + Facing.West.Delta(), ConveyorKind.Straight, Facing.West, true), 0);

            // 1) p 에 미지정 광종(철)을 강제로 얹는다 — 이건 앞(북)으로 나가야 할 아이템이지 병합 몫이 아니다
            Net.PlaceItemForDisplay(pi, ItemType.IronOre, 1f);
            Run(1f);
            Debug.Log($"[검증] 정밀 컨베이어 옆 병합 — 미지정 아이템은 안 당겨간다\n" +
                      $"        1초 뒤 p 위 {Net.ItemAt(p)} (철이 그대로 남아야 한다), 병합이 받은 상자 {box.Inventory.TotalCount()}개(0이어야 한다)");
            Assert.AreEqual(ItemType.IronOre, Net.ItemAt(p), "병합이 자기 몫이 아닌(직진 예정) 아이템을 당겨갔다");
            Assert.AreEqual(0, box.Inventory.TotalCount(), "병합이 미지정 아이템을 잘못 당겨가 상자에 넣었다");

            // 2) 이번엔 지정 광종(구리) — 병합이 정상적으로 가져가야 한다
            Net.PlaceItemForDisplay(pi, ItemType.CopperOre, 1f);
            Run(2f);
            Debug.Log($"        지정 광종(구리)으로 바꾼 뒤: 상자 {box.Inventory.TotalCount(ItemType.CopperOre)}개(1이어야 한다)");
            Assert.AreEqual(1, box.Inventory.TotalCount(ItemType.CopperOre), "병합이 실제로 갈라지는 지정 광종은 당겨가야 한다");
            yield return null;
        }

        // ── 5. 설치 거부 ─────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 평평하고_단단한_바닥_위가_아니면_설치를_거부하고_사유를_준다()
        {
            var sb = new StringBuilder("[검증] 설치 가능 판정" + System.Environment.NewLine);
            sb.AppendLine("        자리                         결과   사유");

            // (1) 파낸 칸 위 — 아래가 공기다
            var floating = Cell(20, 10, 20);
            Carve(floating);
            Carve(floating + Vector3Int.down);
            bool okFloating = Net.CanPlace(floating, out string whyFloating);
            sb.AppendLine($"        파낸 칸 위 {floating}   {(okFloating ? "허용" : "거부")}   {whyFloating}");

            // (2) 돌 속
            var buried = Cell(21, 10, 21);
            bool okBuried = Net.CanPlace(buried, out string whyBuried);
            sb.AppendLine($"        돌 속 {buried}       {(okBuried ? "허용" : "거부")}   {whyBuried}");

            // (3) 정상 — 판 칸, 아래는 그대로 돌
            var good = Cell(22, 10, 22);
            Carve(good);
            bool okGood = Net.CanPlace(good, out string whyGood);
            sb.AppendLine($"        판 칸 {good}       {(okGood ? "허용" : "거부")}   {whyGood ?? "-"}");

            // (4) 광산 상단면 (y=0). 복셀 기준으로는 월드 밖이라 InBounds 로 걸러 버리기 쉬운 자리다
            var surfaceTop = new Vector3Int(30, 0, 30);
            bool okTop = Net.CanPlace(surfaceTop, out string whyTop);
            sb.AppendLine($"        광산 상단면 {surfaceTop}  {(okTop ? "허용" : "거부")}   {whyTop ?? "-"}");

            // (5) 지상 평지 (x < 0, 복셀이 없다)
            var ground = new Vector3Int(-66, 0, 31);
            bool okGround = Net.CanPlace(ground, out string whyGround);
            sb.AppendLine($"        지상 평지 {ground}  {(okGround ? "허용" : "거부")}   {whyGround ?? "-"}");

            // (6) 지면 사각형 밖
            var outside = new Vector3Int(-200, 0, 31);
            bool okOutside = Net.CanPlace(outside, out string whyOutside);
            sb.AppendLine($"        지면 밖 {outside}  {(okOutside ? "허용" : "거부")}   {whyOutside}");
            // (7) 바닥이 단단하지만 평평하지 않다 — 바닥 위 첫 표본층이 0.3 (등치면 +0.107m, 허용치 0.03 밖)
            var bumpy = Cell(23, 10, 22);
            Carve(bumpy);
            CellStage.HalfFill(World, bumpy, 0.3f);
            bool okBumpy = Net.CanPlace(bumpy, out string whyBumpy);
            sb.AppendLine($"        울퉁불퉁 {bumpy}       {(okBumpy ? "허용" : "거부")}   {whyBumpy}");

            // (8) 칸 안에 요철이 칸 바닥 평면에서 0.25m 넘게 솟았다 — 칸이 막힌 것으로 본다
            var tooHigh = Cell(24, 10, 22);
            Carve(tooHigh);
            CellStage.HalfFill(World, tooHigh, 0.6f);
            bool okTooHigh = Net.CanPlace(tooHigh, out string whyTooHigh);
            sb.AppendLine($"        0.25m 넘게 솟음 {tooHigh}  {(okTooHigh ? "허용" : "거부")}   {whyTooHigh}");
            Debug.Log(sb.ToString());

            // 사유 문구는 검사 순서(막힘 → 점유 → 지지)와 PlacementGround 의 문구 그대로다
            Assert.AreEqual(PlacementGround.NoFloorReason, whyFloating, "아래가 빈 칸의 사유");
            Assert.AreEqual(PlacementGround.BuriedReason, whyBuried, "돌 속의 사유");
            Assert.AreEqual(PlacementGround.UnevenReason, whyBumpy, "울퉁불퉁한 바닥의 사유");
            Assert.AreEqual(PlacementGround.BuriedReason, whyTooHigh, "칸 안으로 솟은 요철의 사유");
            Assert.IsFalse(okBumpy, "울퉁불퉁한 바닥에 설치됐다");
            Assert.IsFalse(okTooHigh, "칸 안으로 솟은 바닥에 설치됐다");
            Assert.IsFalse(okFloating, "아래가 공기인데 설치됐다");
            Assert.IsFalse(okBuried, "돌 속에 설치됐다");
            Assert.IsTrue(okGood, $"정상 자리인데 거부됐다: {whyGood}");
            Assert.IsTrue(okTop, $"광산 상단면인데 거부됐다: {whyTop}");
            Assert.IsTrue(okGround, $"지상 평지인데 거부됐다: {whyGround}");
            Assert.IsFalse(okOutside, "지면 밖인데 설치됐다");
            yield return null;
        }

        // ── 6. 지지 블록 소실 ────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 아래_블록을_파면_벨트가_재고로_돌아온다()
        {
            var line = LayLine(Cell(15, TestDepth, 15), Facing.North, 5);
            int before = bootstrap.Inventory.TotalCount(ItemType.ConveyorStraight);

            // 가운데 벨트 위에 아이템을 하나 올려 둔다 (사라지는 것을 확인하려고)
            Net.TryInject(line[0] - Facing.North.Delta(), ItemType.CopperOre);

            // 세 번째 벨트 아래 블록을 판다
            var victim = line[2];
            RemoveSupportUnder(victim);

            int removed = Yard.SweepConveyorSupports();
            int after = bootstrap.Inventory.TotalCount(ItemType.ConveyorStraight);

            Debug.Log($"[검증] 지지 블록 소실\n" +
                      $"        {victim} 아래 블록을 팠다 → 스윕이 {removed}개 회수\n" +
                      $"        재고 {before} → {after}개, 남은 벨트 {Net.Count}개\n" +
                      $"        (실려 있던 아이템은 사라진다 — 추출기·상자 철거와 같은 규칙)");

            Assert.AreEqual(1, removed, "지지를 잃은 벨트가 안 걷혔다");
            Assert.AreEqual(before + 1, after, "재고로 안 돌아왔다");
            Assert.IsFalse(Net.Has(victim), "지지를 잃었는데 남아 있다");
            Assert.AreEqual(4, Net.Count, "멀쩡한 벨트까지 걷혔다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 밑단을_파면_수직_스택_전체가_한_번에_무너진다()
        {
            for (int d = 9; d >= 4; d--) Carve(Cell(55, d, 55));
            for (int d = 9; d >= 5; d--)
                Assert.GreaterOrEqual(Net.Place(Cell(55, d, 55), ConveyorKind.Vertical, Facing.North, true), 0);

            int stacked = Net.Count;
            var bottom = Cell(55, 9, 55);
            RemoveSupportUnder(bottom);

            int removed = Yard.SweepConveyorSupports();
            Debug.Log($"[검증] 수직 스택 붕괴\n" +
                      $"        {stacked}층을 쌓고 밑단 아래를 팠다 → 한 번의 스윕에서 {removed}개가 무너졌다\n" +
                      $"        (위에서부터 훑으면 한 스윕에 한 층씩만 내려앉는다. 아래부터 훑는 이유다)\n" +
                      $"        남은 벨트 {Net.Count}개, 재고 {bootstrap.Inventory.TotalCount(ItemType.ConveyorVertical)}개");

            Assert.AreEqual(stacked, removed, "스택이 한 번에 무너지지 않았다");
            Assert.AreEqual(0, Net.Count);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 인벤이_가득_차도_지지를_잃은_벨트는_사라지지_않는다()
        {
            var inv = bootstrap.Inventory;
            var line = LayLine(Cell(15, TestDepth, 25), Facing.North, 3);   // Net.Place 직접 — 인벤을 안 쓴다
            for (int i = 0; i < inv.SlotCount; i++) inv.SetSlot(i, ItemType.IronOre, 100);   // 회색 0 없이 전부 덮는다
            Assert.AreEqual(0, inv.RoomFor(ItemType.ConveyorStraight), "인벤이 안 찼다");
            int Total() => inv.TotalCount(ItemType.ConveyorStraight) + Net.Count;
            int before = Total();

            // 세 칸 아래를 한꺼번에 판다 — 한 스윕에 셋이 지지를 잃는다
            foreach (var c in line) RemoveSupportUnder(c);
            int removed1 = Yard.SweepConveyorSupports();
            int countFull = Net.Count, totalFull = Total();

            // Step 경유로도 (타이머·Tick 순서) — 떠 있는 벨트가 굴러도 아무 일 없어야 한다
            Run(0.6f);
            int totalRun = Total();

            // 빈 칸 하나(= 100개 자리) → 셋 다 회수
            inv.SetSlot(17, ItemType.None, 0);
            int removed2 = Yard.SweepConveyorSupports();
            int totalRoom = Total();

            Debug.Log($"[검증] 인벤 가득 + 지지 소실 (벨트 3개, 아래를 한꺼번에 팜)\n" +
                      $"        스윕1 (자리 0): 걷어냄 {removed1}, 남은 벨트 {countFull}, 총량 {totalFull}/{before}\n" +
                      $"        0.6초 Step 뒤 총량 {totalRun}/{before}\n" +
                      $"        칸 하나 비운 뒤 스윕2: 걷어냄 {removed2}, 남은 벨트 {Net.Count}, 인벤 직진 {inv.TotalCount(ItemType.ConveyorStraight)}, 총량 {totalRoom}/{before}\n" +
                      $"        (수정 전: 스윕1 에서 3개를 걷어내고 잃어 총량 0)");

            Assert.AreEqual(0, removed1, "자리가 없는데 걷어냈다 — 벨트를 잃는다");
            Assert.AreEqual(3, countFull, "자리가 없는데 벨트가 사라졌다");
            Assert.AreEqual(before, totalFull, "총량이 보존되지 않았다");
            Assert.AreEqual(before, totalRun, "Step 을 거치며 총량이 변했다");
            Assert.AreEqual(3, removed2, "자리가 생겼는데 회수하지 않았다");
            Assert.AreEqual(0, Net.Count);
            Assert.AreEqual(before, totalRoom, "회수 뒤 총량이 다르다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 자리가_모자라면_들어가는_만큼만_회수하고_나머지는_남는다()
        {
            var inv = bootstrap.Inventory;
            var line = LayLine(Cell(15, TestDepth, 35), Facing.North, 3);
            for (int i = 0; i < inv.SlotCount; i++) inv.SetSlot(i, ItemType.IronOre, 100);
            inv.SetSlot(0, ItemType.ConveyorStraight, 99);   // 직진 자리 딱 1개
            Assert.AreEqual(1, inv.RoomFor(ItemType.ConveyorStraight));
            int Total() => inv.TotalCount(ItemType.ConveyorStraight) + Net.Count;
            int before = Total();

            foreach (var c in line) RemoveSupportUnder(c);
            int removed1 = Yard.SweepConveyorSupports();
            int leftAfter1 = Net.Count, total1 = Total();

            // 빈 칸 하나(100개 자리) → 남은 둘이 회수된다
            inv.SetSlot(1, ItemType.None, 0);
            int removed2 = Yard.SweepConveyorSupports();
            int total2 = Total();

            Debug.Log($"[검증] 자리가 모자란 스윕 (벨트 3개, 직진 자리 1)\n" +
                      $"        스윕1: 걷어냄 {removed1} (딱 자리만큼), 남은 벨트 {leftAfter1}, 총량 {total1}/{before}\n" +
                      $"        빈 칸 하나 더 → 스윕2: 걷어냄 {removed2}, 남은 벨트 {Net.Count}, 총량 {total2}/{before}\n" +
                      $"        (수정 전: 스윕1 에서 3개를 걷어내고 2개를 잃었다)");

            Assert.AreEqual(1, removed1, "자리만큼만 걷어내야 한다");
            Assert.AreEqual(2, leftAfter1);
            Assert.AreEqual(before, total1, "총량이 보존되지 않았다");
            Assert.AreEqual(2, removed2);
            Assert.AreEqual(0, Net.Count);
            Assert.AreEqual(before, total2);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 종류가_섞인_스윕도_자리가_있는_종류만_회수하고_총량을_보존한다()
        {
            var inv = bootstrap.Inventory;
            var a = Cell(25, TestDepth, 25);
            Carve(a); Carve(a + Facing.North.Delta()); Carve(a + Facing.North.Delta() * 2);
            Assert.GreaterOrEqual(Net.Place(a, ConveyorKind.Straight, Facing.North, true), 0);
            Assert.GreaterOrEqual(Net.Place(a + Facing.North.Delta(), ConveyorKind.Merge, Facing.North, true), 0);
            Assert.GreaterOrEqual(Net.Place(a + Facing.North.Delta() * 2, ConveyorKind.Straight, Facing.North, true), 0);
            // 직진 위에 광석 하나 — 벨트와 함께 돌아와야 한다
            Net.PlaceItemForDisplay(Net.IndexAt(a), ItemType.CopperOre, 0.5f);

            for (int i = 0; i < inv.SlotCount; i++) inv.SetSlot(i, ItemType.IronOre, 100);
            inv.SetSlot(0, ItemType.ConveyorStraight, 98);   // 직진 자리 2, 병합 0, 구리 0
            int Total(ItemType t) => inv.TotalCount(t) + CountKind(t);
            int straightBefore = Total(ItemType.ConveyorStraight), mergeBefore = Total(ItemType.ConveyorMerge);
            int copperBefore = inv.TotalCount(ItemType.CopperOre) + Net.ItemCount;

            foreach (var c in new[] { a, a + Facing.North.Delta(), a + Facing.North.Delta() * 2 })
                RemoveSupportUnder(c);
            int removed1 = Yard.SweepConveyorSupports();
            bool oreBeltKept = Net.Has(a);   // 구리를 실은 직진은 구리 자리가 없어 남아야 한다
            int left1 = Net.Count;

            inv.SetSlot(1, ItemType.None, 0); inv.SetSlot(2, ItemType.None, 0);   // 빈 칸 둘 → 병합 하나, 구리 하나
            int removed2 = Yard.SweepConveyorSupports();
            int copperAfter = inv.TotalCount(ItemType.CopperOre) + Net.ItemCount;

            Debug.Log($"[검증] 종류 혼합 스윕 (직진+구리 / 병합 / 직진, 직진 자리 2·나머지 0)\n" +
                      $"        스윕1: 걷어냄 {removed1} (빈 직진만), 남음 {left1}, 구리 실은 직진 남음={oreBeltKept}\n" +
                      $"        빈 칸 둘 → 스윕2: 걷어냄 {removed2}, 남음 {Net.Count}\n" +
                      $"        총량 직진 {Total(ItemType.ConveyorStraight)}/{straightBefore}, 병합 {Total(ItemType.ConveyorMerge)}/{mergeBefore}, 구리 {copperAfter}/{copperBefore}");

            Assert.AreEqual(1, removed1, "자리가 있는 종류(빈 직진)만 걷어내야 한다");
            Assert.IsTrue(oreBeltKept, "실린 구리가 들어갈 자리가 없는데 벨트를 걷어냈다 — 구리를 잃는다");
            Assert.AreEqual(2, removed2);
            Assert.AreEqual(0, Net.Count);
            Assert.AreEqual(straightBefore, Total(ItemType.ConveyorStraight));
            Assert.AreEqual(mergeBefore, Total(ItemType.ConveyorMerge));
            Assert.AreEqual(copperBefore, copperAfter, "실려 있던 구리가 사라졌다");
            Assert.AreEqual(1, inv.TotalCount(ItemType.CopperOre), "구리가 인벤으로 안 돌아왔다");
            yield return null;
        }

        // ── 6-2. 지지 소실 스윕의 새 판정 (B-2) ─────────────────────────────────
        // 설치는 엄격(평평해야 한다)하고 스윕은 느슨하다(받치는 게 남아 있으면 둔다) — 기존 지지 예외(벨트 위·지상 평지)가 먼저다.

        [UnityTest]
        public IEnumerator 수직_컨베이어_스택_리프트와_그_위_상자는_스윕이_열_번_돌아도_안_걷힌다()
        {
            for (int d = 9; d >= 4; d--) Carve(Cell(52, d, 52));
            for (int d = 9; d >= 5; d--)
                Assert.GreaterOrEqual(Net.Place(Cell(52, d, 52), ConveyorKind.Vertical, Facing.North, true), 0);
            var boxCell = Cell(52, 4, 52);   // 리프트 맨 위 칸 바로 위 — 지형이 아니라 벨트가 받친다
            bootstrap.Inventory.Add(ItemType.StorageBox, 1);
            Assert.IsNotNull(Yard.InstallBox(boxCell), "무대: 벨트 위 상자");
            int stacked = Net.Count;

            int removed = 0;
            for (int i = 0; i < 10; i++)
            {
                removed += Yard.SweepConveyorSupports();
                Yard.Step(0.25f);   // 주기 스윕(0.25초)도 같이 돈다
            }
            removed += Yard.SweepRailSupports();

            Debug.Log($"[검증] 수직 스택(리프트) 스윕 10번: 벨트 {Net.Count}/{stacked}, 걷어낸 것 {removed}, 위 상자 {Yard.BoxCount}개");
            Assert.AreEqual(0, removed, "받쳐진 리프트를 스윕이 걷었다");
            Assert.AreEqual(stacked, Net.Count);
            Assert.AreEqual(1, Yard.BoxCount, "벨트 위 상자가 사라졌다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 평탄화한_바닥_위_벨트는_스윕이_열_번_돌아도_안_걷힌다()
        {
            // 비탈진 바닥(칸마다 ±0.1m 어긋남 — 설치 허용치 0.03 밖)
            var cells = new List<Vector3Int>();
            var first = Cell(30, TestDepth, 52);
            CellStage.FillMaterial(World, new Vector3Int(first.x - 1, first.y - 3, first.z - 1), new Vector3Int(8, 7, 3), BlockType.WeakStone);
            CellStage.Room(World, first, new Vector3Int(6, 2, 1), BlockType.WeakStone);
            for (int i = 0; i < 6; i++)
            {
                var c = first + Vector3Int.right * i;
                CellStage.Slope(World, c, Facing.East, 0.4f);
                cells.Add(c);
            }
            World.FlushDirtyChunks();
            Assert.IsFalse(Net.CanPlace(cells[0], out string why), "무대: 비탈진 바닥에 놓인다");
            Assert.AreEqual(PlacementGround.UnevenReason, why, "비탈진 바닥의 거부 사유");

            bootstrap.Miner.pickaxe = PickaxeTier.Steel;
            var ctx = FlattenContext.Of(bootstrap.Miner, null);
            foreach (var c in cells)
            {
                var plan = TerrainFlattener.TryFlatten(World, c, ctx);
                Assert.IsTrue(plan.Ok, $"{c} 평탄화 거부: {plan.Reason}");
            }
            World.FlushDirtyChunks();
            foreach (var c in cells)
                Assert.GreaterOrEqual(Net.Place(c, ConveyorKind.Straight, Facing.East, true), 0, $"{c}: 평탄화한 바닥에 못 놓았다");

            int removed = 0;
            for (int i = 0; i < 10; i++)
            {
                removed += Yard.SweepConveyorSupports();
                Yard.Step(0.25f);
            }
            Debug.Log($"[검증] 평탄화한 바닥 위 벨트 {Net.Count}/{cells.Count}: 스윕 10번에 걷어낸 것 {removed}");
            Assert.AreEqual(0, removed, "평탄화한 바닥 위 벨트를 스윕이 걷었다");
            Assert.AreEqual(cells.Count, Net.Count);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 스윕은_설치보다_느슨해서_바닥이_울퉁불퉁해져도_두지만_받치는_바닥이_비면_걷는다()
        {
            var cell = Cell(40, TestDepth, 52);
            CellStage.Room(World, cell, new Vector3Int(1, 2, 1), BlockType.WeakStone);
            Assert.GreaterOrEqual(Net.Place(cell, ConveyorKind.Straight, Facing.North, true), 0);

            // 바닥 한 열이 10cm 솟았다 — 설치 판정이면 거부(Uneven)지만 이미 놓인 것은 둔다
            CellStage.Bump(World, cell, 0, 0.1f);
            Assert.AreEqual(PlacementGround.Verdict.Uneven, PlacementGround.Evaluate(World.Field, cell), "무대: 이 바닥은 설치 판정으로는 Uneven 이다");
            int keptUneven = Yard.SweepConveyorSupports();
            Assert.AreEqual(0, keptUneven, "바닥이 10cm 솟았다고 이미 놓인 벨트를 걷었다 — 스윕은 느슨해야 한다");
            Assert.IsTrue(Net.Has(cell));

            // 받치는 바닥 한 열이 사라졌다 — 이제는 걷는다
            CellStage.Notch(World, cell, 0);
            int removed = Yard.SweepConveyorSupports();
            Assert.AreEqual(1, removed, "받치는 바닥이 비었는데 안 걷혔다");
            Assert.IsFalse(Net.Has(cell));
            yield return null;
        }

        [UnityTest]
        public IEnumerator 유휴_벨트_500개의_스윕_비용을_잰다()
        {
            // 폭 1 갱도 25칸 x 20줄. 깊이 6 + (r%4)*6 에 3칸 간격 — 서로 안 겹친다.
            int placed = 0;
            for (int r = 0; r < 20; r++)
            {
                var first = Cell(20, 6 + (r % 4) * 6, 2 + r * 3);
                CellStage.Room(World, first, new Vector3Int(25, 2, 1), BlockType.WeakStone);
                for (int i = 0; i < 25; i++)
                    if (Net.Place(first + Vector3Int.right * i, ConveyorKind.Straight, Facing.East, true) >= 0) placed++;
            }
            World.FlushDirtyChunks();
            Assert.AreEqual(500, placed, "무대: 벨트 500개");

            for (int w = 0; w < 20; w++) Yard.SweepConveyorSupports();   // 워밍업
            var times = new List<double>();
            var sw = new Stopwatch();
            int removed = 0;
            for (int s = 0; s < 200; s++)
            {
                sw.Restart();
                removed += Yard.SweepConveyorSupports();
                sw.Stop();
                times.Add(sw.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            double median = times[times.Count / 2], p95 = times[(int)(times.Count * 0.95)];
            Debug.Log($"[성능] 유휴 벨트 {Net.Count}개 스윕 200회: 중앙값 {median:0.000}ms / p95 {p95:0.000}ms / 최대 {times[times.Count - 1]:0.000}ms (0.25초마다 한 번 — 프레임 비용 {median / 250.0 * 100:0.000}%)");
            Assert.AreEqual(0, removed);
            Assert.Less(p95, 4.0, "벨트 500개 스윕이 4ms(p95)를 넘는다");
            yield return null;
        }

        int CountKind(ItemType t)
        {
            int n = 0;
            foreach (int i in Net.AliveIndices())
                if (ItemDatabase.ItemOf(Net.KindOf(i)) == t) n++;
            return n;
        }

        [UnityTest]
        public IEnumerator 상자와_추출기_칸에는_벨트를_놓을_수_없다()
        {
            var box = PutBox(Cell(30, TestDepth, 30));
            bool onBox = Net.CanPlace(box.Cell, out string whyBox);

            Assert.IsTrue(FindVein(out var origin, out var type));
            bootstrap.Inventory.Add(ItemType.ExtractorPortable, 1);
            var e = Yard.InstallExtractor(origin, type, ExtractorTier.Portable);
            var eCell = Extractor.CellOf(origin);
            bool onExtractor = Net.CanPlace(eCell, out string whyE);

            // 추출기 칸에 상자도 못 놓고, 상자 칸에 추출기도 못 놓는다
            bool boxOnExtractor = Yard.CanInstallBox(eCell, out string whyBoxOnE);

            Debug.Log($"[검증] 벨트·상자 설치 판정이 설치물 칸을 안다\n" +
                      $"        상자 칸에 벨트: {onBox} \"{whyBox}\" / 추출기 칸에 벨트: {onExtractor} \"{whyE}\" / 추출기 칸에 상자: {boxOnExtractor} \"{whyBoxOnE}\"\n" +
                      $"        (예전엔 셋 다 허용 — 상자 안·추출기 몸통 밑에 벨트가 놓였다)");

            Assert.IsFalse(onBox, "상자 칸에 벨트가 놓인다");
            StringAssert.Contains("상자", whyBox);
            Assert.IsFalse(onExtractor, "추출기 칸에 벨트가 놓인다");
            StringAssert.Contains("추출기", whyE);
            Assert.IsFalse(boxOnExtractor, "추출기 칸에 상자가 놓인다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 상자와_추출기를_철거하면_내용물이_인벤으로_돌아오고_자리가_없으면_거부된다()
        {
            var inv = bootstrap.Inventory;

            // ── 상자: 구리 30개를 넣어 두고, 인벤은 빈 칸 하나만 남긴다 (상자 1 + 구리 30 은 두 칸이 필요) ──
            var box = PutBox(Cell(20, TestDepth, 20));
            box.Inventory.Add(ItemType.CopperOre, 30);
            for (int i = 0; i < inv.SlotCount - 1; i++) inv.SetSlot(i, ItemType.IronOre, 100);
            inv.SetSlot(inv.SlotCount - 1, ItemType.None, 0);
            int OreTotal() => inv.TotalCount(ItemType.CopperOre) + (box != null ? box.Inventory.TotalCount(ItemType.CopperOre) : 0);
            int oreBefore = OreTotal();

            bool tight = Yard.RemoveBox(box);
            int boxesTight = Yard.BoxCount, oreTight = OreTotal();

            inv.SetSlot(inv.SlotCount - 2, ItemType.None, 0);   // 두 칸
            bool ok = Yard.RemoveBox(box);
            yield return null;   // Destroy 반영
            int boxesOk = Yard.BoxCount;
            int oreOk = inv.TotalCount(ItemType.CopperOre), boxItems = inv.TotalCount(ItemType.StorageBox);

            // ── 추출기: 산출물 40개를 넣어 두고 같은 방식 ──
            Assert.IsTrue(FindVein(out var origin, out var type));
            inv.Clear();
            inv.Add(ItemType.ExtractorLarge, 1);
            var e = Yard.InstallExtractor(origin, type, ExtractorTier.Large);
            Assert.IsNotNull(e);
            e.Inventory.Add(e.Produced, 40);
            var filler = e.Produced == ItemType.IronOre ? ItemType.CopperOre : ItemType.IronOre;   // 산출물과 겹치면 셈이 틀린다
            for (int i = 0; i < inv.SlotCount - 1; i++) inv.SetSlot(i, filler, 100);
            inv.SetSlot(inv.SlotCount - 1, ItemType.None, 0);
            bool eTight = Yard.RemoveExtractor(e);
            int eCountTight = Yard.ExtractorCount, eContentsTight = e.Inventory.TotalCount();

            inv.SetSlot(inv.SlotCount - 2, ItemType.None, 0);
            bool eOk = Yard.RemoveExtractor(e);
            yield return null;
            int eCountOk = Yard.ExtractorCount;
            int producedBack = inv.TotalCount(e.Produced), extractorsBack = inv.TotalCount(ItemType.ExtractorLarge);

            Debug.Log($"[검증] 철거와 내용물\n" +
                      $"        상자(구리 30) 빈 칸 1: 철거={tight} 상자 {boxesTight}개 구리 총량 {oreTight}/{oreBefore}\n" +
                      $"        빈 칸 2: 철거={ok} 상자 {boxesOk}개, 인벤 구리 {oreOk} + 상자 {boxItems}\n" +
                      $"        추출기(산출물 40) 빈 칸 1: 철거={eTight} 추출기 {eCountTight}대 내용물 {eContentsTight}\n" +
                      $"        빈 칸 2: 철거={eOk} 추출기 {eCountOk}대, 인벤 산출물 {producedBack} + 추출기 {extractorsBack}\n" +
                      $"        (수정 전: 빈 칸 1 에서도 철거되고 내용물은 버려졌다)");

            Assert.IsFalse(tight, "내용물이 들어갈 자리가 없는데 철거됐다");
            Assert.AreEqual(1, boxesTight);
            Assert.AreEqual(oreBefore, oreTight, "거부됐는데 구리가 사라졌다");
            Assert.IsTrue(ok, "자리가 있는데 철거를 거부했다");
            Assert.AreEqual(0, boxesOk);
            Assert.AreEqual(30, oreOk, "상자 내용물이 인벤으로 안 돌아왔다");
            Assert.AreEqual(1, boxItems);
            Assert.IsFalse(eTight, "내용물이 들어갈 자리가 없는데 추출기가 철거됐다");
            Assert.AreEqual(1, eCountTight);
            Assert.AreEqual(40, eContentsTight);
            Assert.IsTrue(eOk);
            Assert.AreEqual(0, eCountOk);
            Assert.AreEqual(40, producedBack, "추출기 내용물이 인벤으로 안 돌아왔다");
            Assert.AreEqual(1, extractorsBack);
        }

        // ── 7. 처리량 ────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 처리량이_초당_2개다()
        {
            var start = Cell(10, TestDepth, 44);
            var line = LayLine(start, Facing.North, 8);
            var box = PutBox(start + Facing.North.Delta() * 8);

            const float dt = 1f / 60f;
            const float warmup = 20f;
            const float seconds = 60f;
            var feed = start - Facing.North.Delta();

            // **파이프라인을 먼저 채운다.** 라인이 비어 있는 동안은 아직 아무것도 도착하지 않으므로,
            // 처음부터 세면 8칸 x 0.5초의 채우는 시간이 그대로 평균을 끌어내린다
            // (그래서 초당 1.88 이 나왔다 — 벨트가 느린 게 아니라 측정 창이 잘못된 것이었다).
            void Pump(float duration)
            {
                for (int i = 0; i < Mathf.RoundToInt(duration / dt); i++)
                {
                    Yard.Step(dt);
                    // Step 뒤에 채운다. 앞에서 채우면 칸이 비는 프레임과 채우는 프레임 사이가 한 프레임 벌어진다.
                    if (Net.ItemAt(start) == ItemType.None) Net.TryInject(feed, ItemType.CopperOre);
                }
            }

            Pump(warmup);
            int atStart = box.Inventory.TotalCount(ItemType.CopperOre);
            Pump(seconds);
            int delivered = box.Inventory.TotalCount(ItemType.CopperOre) - atStart;
            float rate = delivered / seconds;

            Debug.Log($"[검증] 처리량 실측 ({line.Count}칸 라인 포화)\n" +
                      $"        {warmup:0}초 예열로 라인을 채운 뒤 {seconds:0}초 측정\n" +
                      $"        상자 도착 {delivered}개 → 초당 {rate:0.00}개 (의도 {ConveyorSpec.ItemsPerSecond:0.00})\n" +
                      $"        대형 추출기 {ExtractorSpec.ItemsPerSecond(ExtractorTier.Large):0.00}개/초 기준 " +
                      $"{ConveyorSpec.LargeExtractorsPerLine:0}대분\n" +
                      $"        (측정 끝 시점에 라인 위에 {Net.ItemCount}개가 흐르는 중)");

            Assert.AreEqual(ConveyorSpec.ItemsPerSecond, rate, 0.1f, "처리량이 의도와 다르다");
            Assert.AreEqual(20f, ConveyorSpec.LargeExtractorsPerLine, 0.01f,
                            "대형 추출기 대수 환산이 달라졌다");
            yield return null;
        }

        // ── 8. 성능 ──────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 벨트_50_200_500개에서_프레임타임을_잰다()
        {
            var sb = new StringBuilder("[검증] 컨베이어 프레임타임 (Step 1회 = 1프레임, 600프레임 평균)"
                                       + System.Environment.NewLine);
            sb.AppendLine("        벨트    아이템   평균 ms   최악 ms   벨트당 us");

            foreach (int target in new[] { 50, 200, 500 })
            {
                Net.Clear();
                BuildGrid(target);
                Assert.AreEqual(target, Net.Count, "요청한 만큼 안 깔렸다");

                // 절반쯤 아이템을 실어 둔다 — 빈 벨트는 순회만 하고 끝나서 최악이 아니다
                int loaded = 0;
                foreach (int i in Net.AliveIndices())
                    if ((loaded++ & 1) == 0) Net.TryInject(Net.CellOf(i) - Net.FacingOf(i).Delta(), ItemType.CopperOre);

                const float dt = 1f / 60f;
                for (int i = 0; i < 60; i++) Yard.Step(dt);   // 워밍업

                var sw = Stopwatch.StartNew();
                double worst = 0;
                for (int i = 0; i < 600; i++)
                {
                    long t0 = sw.ElapsedTicks;
                    Yard.Step(dt);
                    double ms = (sw.ElapsedTicks - t0) * 1000.0 / Stopwatch.Frequency;
                    if (ms > worst) worst = ms;
                }
                sw.Stop();

                double avg = sw.Elapsed.TotalMilliseconds / 600.0;
                sb.AppendLine($"        {target,4}  {Net.ItemCount,6}   {avg,7:0.000}   {worst,7:0.000}   " +
                              $"{avg * 1000.0 / target,8:0.00}");

                Assert.Less(avg, 1.0, $"벨트 {target}개에서 프레임당 {avg:0.00}ms 는 너무 느리다");
            }

            sb.AppendLine("        60fps 예산은 16.67ms 다. 0.25초마다 도는 지지 스윕도 이 안에 들어 있다.");
            sb.AppendLine("        렌더는 -nographics 라 여기 안 잡힌다 — 화면 확인은 배치모드 스크린샷으로 한다.");
            Debug.Log(sb.ToString());
            yield return null;
        }

        /// <summary>깊이 TestDepth 에 지그재그 라인을 깔아 n 개를 만든다.</summary>
        void BuildGrid(int n)
        {
            int placed = 0;
            for (int z = 4; z < 60 && placed < n; z++)
            {
                for (int x = 4; x < 60 && placed < n; x++)
                {
                    var c = Cell(x, TestDepth, z);
                    Carve(c);
                    if (Net.Place(c, ConveyorKind.Straight, Facing.East, true) >= 0) placed++;
                }
            }
        }

        // ── 9. 세이브 ────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 저장하고_불러오면_벨트와_실린_아이템이_그대로다()
        {
            var start = Cell(12, TestDepth, 12);
            var line = LayLine(start, Facing.North, 5);
            LayLine(start + Facing.East.Delta() * 2, Facing.North, 1, ConveyorKind.Vertical);
            var box = PutBox(start + Facing.North.Delta() * 5);

            bootstrap.Inventory.Add(ItemType.ConveyorSplit, 37);   // 미설치 재고(인벤 아이템)도 저장돼야 한다

            Net.TryInject(start - Facing.North.Delta(), ItemType.GoldOre);
            Run(0.3f);

            int beforeCount = Net.Count;
            int beforeItems = Net.ItemCount;
            int beforeStock = bootstrap.Inventory.TotalCount(ItemType.ConveyorSplit);
            var beforeCells = new List<Vector3Int>();
            foreach (int i in Net.AliveIndices()) beforeCells.Add(Net.CellOf(i));

            var save = SaveSystem.Save(World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, Yard);
            Assert.IsTrue(save.Ok, save.Message);

            var load = SaveSystem.Load(World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, Yard);
            yield return null;

            Assert.IsTrue(load.Ok, load.Message);

            var afterCells = new List<Vector3Int>();
            foreach (int i in Net.AliveIndices()) afterCells.Add(Net.CellOf(i));

            Debug.Log($"[검증] 컨베이어 세이브 왕복 (버전 {SaveFormat.CurrentVersion})\n" +
                      $"        벨트 {beforeCount} → {Net.Count}개, 실린 아이템 {beforeItems} → {Net.ItemCount}개\n" +
                      $"        미설치 재고(분산) {beforeStock} → {bootstrap.Inventory.TotalCount(ItemType.ConveyorSplit)}개\n" +
                      $"        상자 칸 {box.Cell} → 복원된 상자 {Yard.BoxCount}개\n" +
                      $"        종류 유지: 수직 {Yard.Conveyors.Count}개 중 " +
                      $"{CountKind(ConveyorKind.Vertical)}개");

            Assert.AreEqual(beforeCount, Net.Count, "벨트 수가 달라졌다");
            Assert.AreEqual(beforeItems, Net.ItemCount, "실려 있던 아이템이 사라졌다");
            Assert.AreEqual(beforeStock, bootstrap.Inventory.TotalCount(ItemType.ConveyorSplit), "미설치 재고가 사라졌다");
            Assert.AreEqual(1, CountKind(ConveyorKind.Vertical), "수직 벨트 종류가 안 살아났다");
            CollectionAssert.AreEquivalent(beforeCells, afterCells, "벨트 좌표가 달라졌다");

            // 불러온 뒤에도 계속 흘러야 한다.
            // 상자는 Load 가 통째로 새로 세우므로 옛 참조가 아니라 칸으로 다시 집는다
            // (옛 참조의 Inventory 는 살아 있어서 조용히 0 을 답한다).
            var restoredBox = Yard.BoxAtCell(box.Cell);
            Assert.IsNotNull(restoredBox, "상자가 같은 칸에 복원되지 않았다");

            Run(5f);
            Assert.AreEqual(1, restoredBox.Inventory.TotalCount(ItemType.GoldOre) + Net.ItemCount,
                            "복원 후 아이템이 증발하거나 늘었다");
        }

        [UnityTest]
        public IEnumerator 정밀_컨베이어의_지정_광종도_저장하고_불러오면_그대로다()
        {
            var p = Cell(12, TestDepth, 44);
            Carve(p);
            int pi = Net.Place(p, ConveyorKind.PrecisionRight, Facing.East, true);
            Net.SetFilter(p, ItemType.GoldOre);

            var save = SaveSystem.Save(World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, Yard);
            Assert.IsTrue(save.Ok, save.Message);

            var load = SaveSystem.Load(World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, Yard);
            yield return null;
            Assert.IsTrue(load.Ok, load.Message);

            int restoredIndex = Net.IndexAt(p);
            Debug.Log($"[검증] 정밀 컨베이어 지정 광종 세이브 왕복\n" +
                      $"        {p} 종류 {Net.KindOf(restoredIndex)}, 지정 {Net.FilterOf(restoredIndex)} (금이어야 한다)");

            Assert.AreEqual(ConveyorKind.PrecisionRight, Net.KindOf(restoredIndex));
            Assert.AreEqual(ItemType.GoldOre, Net.FilterOf(restoredIndex), "지정 광종이 복원되지 않았다");
        }

        int CountKind(ConveyorKind kind)
        {
            int n = 0;
            foreach (int i in Net.AliveIndices())
                if (Net.KindOf(i) == kind) n++;
            return n;
        }

        // ── 철거 후에도 인덱스가 어긋나지 않는가 ──────────────────────────────

        [UnityTest]
        public IEnumerator 가운데를_철거해도_남은_벨트의_좌표_대응이_유지된다()
        {
            var line = LayLine(Cell(8, TestDepth, 8), Facing.East, 30);

            Net.Remove(line[10]);
            Net.Remove(line[20]);
            Net.Place(line[10], ConveyorKind.TurnLeft, Facing.North, true);   // 슬롯 재사용

            int checkedCount = 0;
            foreach (int i in Net.AliveIndices())
            {
                Assert.AreEqual(i, Net.IndexAt(Net.CellOf(i)),
                                $"{Net.CellOf(i)} 의 색인이 어긋났다 — 아이템이 엉뚱한 라인으로 간다");
                checkedCount++;
            }

            Debug.Log($"[검증] 툼스톤 + 슬롯 재사용\n" +
                      $"        30개를 깔고 2개를 철거한 뒤 1개를 다시 놓았다\n" +
                      $"        살아 있는 벨트 {Net.Count}개, 슬롯 길이 {Net.SlotCount}개 (재사용해서 안 늘었다)\n" +
                      $"        색인 일치 검사 {checkedCount}건 통과");

            Assert.AreEqual(29, Net.Count);
            Assert.AreEqual(30, Net.SlotCount, "슬롯을 재사용하지 않고 배열이 늘었다");
            Assert.AreEqual(ConveyorKind.TurnLeft, Net.KindOf(Net.IndexAt(line[10])));
            yield return null;
        }

        // ── 마주 본 벨트 ─────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 마주_본_두_벨트는_아이템을_주고받지_않는다()
        {
            var a = Cell(35, TestDepth, 35);
            var b = a + Facing.East.Delta();
            Carve(a); Carve(b);
            Net.Place(a, ConveyorKind.Straight, Facing.East, true);
            Net.Place(b, ConveyorKind.Straight, Facing.West, true);

            Net.TryInject(a - Facing.East.Delta(), ItemType.CopperOre);
            Assert.AreEqual(ItemType.CopperOre, Net.ItemAt(a));

            Run(10f);

            Debug.Log($"[검증] 마주 본 직진 벨트\n" +
                      $"        A(동향) {Net.ItemAt(a)} / B(서향) {Net.ItemAt(b)}\n" +
                      $"        10초를 굴려도 A 에 그대로 멈춰 있다 (서로 상대의 입력 칸이 아니다)");

            Assert.AreEqual(ItemType.CopperOre, Net.ItemAt(a), "아이템이 넘어갔다 — 무한 왕복한다");
            Assert.AreEqual(ItemType.None, Net.ItemAt(b));
            yield return null;
        }

        // ── 실제 프레임에서 두 번 돌지 않는가 ─────────────────────────────────

        [UnityTest]
        public IEnumerator 실제_프레임에서도_한_번만_돈다()
        {
            var start = Cell(45, TestDepth, 10);
            var line = LayLine(start, Facing.North, 10);
            Net.TryInject(start - Facing.North.Delta(), ItemType.CopperOre);

            Yard.enabled = true;                       // 이번만 진짜 Update 로 돌린다
            int frames = 60;                           // 1초 = 2칸
            for (int i = 0; i < frames; i++) yield return null;
            Yard.enabled = false;

            int at = -1;
            for (int i = 0; i < line.Count; i++)
                if (Net.ItemAt(line[i]) != ItemType.None) at = i;

            Debug.Log($"[검증] 실제 프레임 {frames}회(= 1초) 진행\n" +
                      $"        아이템이 {at}번째 칸에 있다 (기대 {ConveyorSpec.ItemsPerSecond:0}칸)\n" +
                      $"        2배로 돌면 {ConveyorSpec.ItemsPerSecond * 2:0}칸까지 간다 — Step 을 손으로 부르는 테스트는 이걸 못 잡는다");

            Assert.AreEqual((int)ConveyorSpec.ItemsPerSecond, at, "프레임당 진행이 의도와 다르다");
        }

        // ── 광맥 찾기 (VeinStage — 추출기 칸을 파낸 '설치 가능한 무대' 까지 준비한다) ─────────────────────────────

        /// <summary>추출기 칸에서 사방 margin 칸이 맵 안에 드는 광맥. 라인·상자를 둘러 놓는 테스트용(윗면이 지표면이면 라인 지지가 지상 규칙으로 바뀐다).</summary>
        bool FindVeinWithMargin(int margin, out Vector3Int origin, out BlockType type) =>
            VeinStage.Find(World, out origin, out type, margin: margin);

        bool FindVein(out Vector3Int origin, out BlockType type) =>
            VeinStage.Find(World, out origin, out type);
    }
}
