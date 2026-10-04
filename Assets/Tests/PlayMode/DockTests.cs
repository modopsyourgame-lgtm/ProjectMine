using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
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
    /// 2c 하역장(내리기)·적재장(싣기) — 초당 20개, 벨트 속도 제한, 역압, 깊이 35 → 지상 통합, 레일 500개 프레임타임,
    /// 상점 앞 수레+상자 합산 판매. 전부 Yard.Step 으로 굴린다.
    /// </summary>
    public class DockTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        RailNetwork Rails => bootstrap.Yard.Rails;
        ConveyorNetwork Net => bootstrap.Yard.Conveyors;
        Minecart Cart => bootstrap.Cart;
        Inventory Inv => bootstrap.Inventory;

        const int TestDepth = 6;
        const float Dt = 1f / 60f;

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
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        // ── 무대 ────────────────────────────────────────────────────────────

        Vector3Int Cell(int x, int depth, int z) => new Vector3Int(x, WorldSettings.YOfDepth(depth), z);
        void Carve2(Vector3Int c) => CellStage.ClearColumn(World, c);

        /// <summary>
        /// 수레를 레일 칸으로 옮긴다 — 게임과 같은 경로(X 철거 → 인벤 → Q 설치). 철거가 내용물을 인벤으로 돌리므로
        /// 내용물은 따로 들고 갔다가 다시 싣는다 (정거장 테스트는 실린 광석이 무대다).
        /// </summary>
        void MoveCartTo(Vector3Int railCell)
        {
            // 아직 안 놓인 수레의 인벤은 그대로 남아 있으므로(설치는 인벤을 건드리지 않는다) 놓여 있을 때만 들고 간다
            var stash = new List<Inventory.Slot>();
            if (Yard.CartPlaced)
            {
                stash.AddRange(Cart.Inventory.Contents());
                Cart.Inventory.Clear();
                Assert.IsTrue(Yard.RemoveCart(), "무대: 수레를 못 걷었다");
            }
            if (Inv.TotalCount(ItemType.Minecart) == 0) Inv.Add(ItemType.Minecart, 1);
            Yard.CanInstallCart(railCell, out var why);
            Assert.IsTrue(Yard.InstallCart(railCell), $"무대: {railCell} 에 수레를 못 놓았다: {why}");
            foreach (var slot in stash) Cart.Inventory.Add(slot.Type, slot.Count);
        }

        string RailReason(Vector3Int c, RailKind k, Facing f) { Rails.CanPlace(c, k, f, out var r); return r ?? "ok"; }

        List<Vector3Int> RailLine(Vector3Int from, Facing dir, int n)
        {
            var cells = new List<Vector3Int>();
            for (int i = 0; i < n; i++)
            {
                var c = from + dir.Delta() * i;
                Carve2(c);
                Assert.IsTrue(Rails.Place(c, RailKind.Flat, dir), $"{c}: {RailReason(c, RailKind.Flat, dir)}");
                cells.Add(c);
            }
            return cells;
        }

        List<Vector3Int> BeltLine(Vector3Int from, Facing dir, int n)
        {
            var cells = new List<Vector3Int>();
            for (int i = 0; i < n; i++)
            {
                var c = from + dir.Delta() * i;
                Carve2(c);
                Assert.GreaterOrEqual(Net.Place(c, ConveyorKind.Straight, dir, true), 0, $"{c} 에 벨트를 못 놓았다");
                cells.Add(c);
            }
            return cells;
        }

        Dock PutDock(Vector3Int railEnd, Facing side, DockMode mode)
        {
            var cell = railEnd + side.Delta();
            Carve2(cell);
            Inv.Add(ItemDatabase.ItemOf(mode), 1);
            var d = Yard.InstallDock(cell, side.Opposite(), mode);
            Yard.CanInstallDock(cell, side.Opposite(), out var why);
            Assert.IsNotNull(d, $"{cell} 에 {mode} 를 못 놓았다: {why}");
            return d;
        }

        Lever PutLever(Vector3Int railCell, Facing side)
        {
            var cell = railCell + side.Delta();
            Carve2(cell);
            Inv.Add(ItemType.Lever, 1);
            var l = Yard.InstallLever(cell, side.Opposite());
            Yard.CanInstallLever(cell, side.Opposite(), out var why);
            Assert.IsNotNull(l, $"{cell} 에 레버를 못 놓았다: {why}");
            return l;
        }

        StorageBox PutBox(Vector3Int cell)
        {
            Carve2(cell);
            Inv.Add(ItemType.StorageBox, 1);
            var box = Yard.InstallBox(cell);
            Yard.CanInstallBox(cell, out var why);
            Assert.IsNotNull(box, $"{cell} 에 상자를 못 놓았다: {why}");
            return box;
        }

        void Run(float seconds)
        {
            int steps = Mathf.RoundToInt(seconds / Dt);
            for (int i = 0; i < steps; i++) Yard.Step(Dt);
        }

        int RunUntilStopped(int maxFrames)
        {
            int n = 0;
            while (Cart.IsTraveling && n < maxFrames) { Yard.Step(Dt); n++; }
            return n;
        }

        // ── 1. 하역장 → 상자 ────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 하역장은_수레가_그_끝에_섰을_때만_초당_20개를_옆_상자에_내린다()
        {
            var line = RailLine(Cell(20, TestDepth, 20), Facing.North, 6);
            var dock = PutDock(line[5], Facing.East, DockMode.Unload);
            var box = PutBox(dock.Cell + Facing.East.Delta());
            Cart.Inventory.Add(ItemType.CopperOre, 100);

            // 수레가 다른 칸에 있으면 아무것도 안 옮긴다
            MoveCartTo(line[2]);
            Run(1f);
            int movedElsewhere = box.Inventory.TotalCount();

            MoveCartTo(line[5]);
            Run(2f);
            int after2s = box.Inventory.TotalCount();
            Run(4f);
            int after6s = box.Inventory.TotalCount();

            Debug.Log($"[검증] 하역장 → 상자 (초당 {Dock.ItemsPerSecond:0}개)\n" +
                      $"        수레가 중간 칸일 때 1초: {movedElsewhere}개 / 끝 칸에 서고 2초: {after2s}개 (기대 40) / 6초: {after6s}개 (수레 100 → 다 비움)\n" +
                      $"        수레 남은 {Cart.Inventory.TotalCount()}개, 상태 \"{Yard.DockStatus(dock)}\"");

            Assert.AreEqual(0, movedElsewhere);
            Assert.AreEqual(40, after2s, 2, "초당 20개가 아니다");
            Assert.AreEqual(100, after6s);
            Assert.AreEqual(0, Cart.Inventory.TotalCount());
            StringAssert.Contains("옮김 100개", Yard.DockStatus(dock));
            yield return null;
        }

        // ── 2. 하역장 → 벨트 (벨트 속도가 상한) ──────────────────────────────

        [UnityTest]
        public IEnumerator 하역장은_벨트를_먼저_쓰고_벨트_속도에_맞춰_내린다()
        {
            var line = RailLine(Cell(20, TestDepth, 30), Facing.North, 4);
            var dock = PutDock(line[3], Facing.East, DockMode.Unload);
            var belts = BeltLine(dock.Cell + Facing.East.Delta(), Facing.East, 5);
            var box = PutBox(belts[4] + Facing.East.Delta());
            Cart.Inventory.Add(ItemType.IronOre, 100);
            MoveCartTo(line[3]);

            Run(10f);
            int onBelt = Net.ItemCount, inBox = box.Inventory.TotalCount(), left = Cart.Inventory.TotalCount();
            float rate = (100 - left) / 10f;

            Debug.Log($"[검증] 하역장 → 벨트 5칸 → 상자 (10초)\n" +
                      $"        수레에서 나간 {100 - left}개 → 초당 {rate:0.0}개 (벨트 상한 {ConveyorSpec.ItemsPerSecond:0}, 하역장 {Dock.ItemsPerSecond:0})\n" +
                      $"        벨트 위 {onBelt}개, 상자 {inBox}개");

            Assert.AreEqual(ConveyorSpec.ItemsPerSecond, rate, 0.35f, "벨트 속도에 맞춰 내리지 않는다");
            Assert.GreaterOrEqual(inBox, 15);
            Assert.AreEqual(100, left + onBelt + inBox, "아이템이 사라지거나 늘었다");
            yield return null;
        }

        // ── 3. 적재장 ← 상자 / ← 벨트 ──────────────────────────────────────

        [UnityTest]
        public IEnumerator 적재장은_옆_상자에서_수레로_초당_20개_싣고_벨트가_들어오면_수레에_바로_넣는다()
        {
            var line = RailLine(Cell(20, TestDepth, 40), Facing.North, 4);
            var loader = PutDock(line[3], Facing.East, DockMode.Load);
            var box = PutBox(loader.Cell + Facing.North.Delta());
            box.Inventory.Add(ItemType.GoldOre, 50);
            MoveCartTo(line[3]);

            Run(1f);
            int after1s = Cart.Inventory.TotalCount(ItemType.GoldOre);
            Run(3f);
            int after4s = Cart.Inventory.TotalCount(ItemType.GoldOre);

            // 벨트 → 적재장: 벨트 끝이 적재장 칸을 향한다. 수레가 있으면 바로 수레로 들어간다.
            var belts = BeltLine(loader.Cell + Facing.East.Delta() * 3, Facing.West, 3);   // 동쪽에서 서쪽(적재장)으로
            for (int i = 0; i < 3; i++)
            {
                Assert.IsTrue(Net.TryInject(belts[0] + Facing.East.Delta(), ItemType.CopperOre), $"{i}번째 주입 실패");
                Run(0.5f);
            }
            Run(4f);
            int copperInCart = Cart.Inventory.TotalCount(ItemType.CopperOre);
            int leftOnBelt = Net.ItemCount;

            Debug.Log($"[검증] 적재장\n" +
                      $"        상자 50 → 수레: 1초 {after1s}개 (기대 20) / 4초 {after4s}개 (기대 50, 상자 남은 {box.Inventory.TotalCount()})\n" +
                      $"        벨트 3칸 → 적재장 → 수레: 넣은 3개 중 수레 구리 {copperInCart}개, 벨트 위 {leftOnBelt}개, 상태 \"{Yard.DockStatus(loader)}\"");

            Assert.AreEqual(20, after1s, 2);
            Assert.AreEqual(50, after4s);
            Assert.AreEqual(0, box.Inventory.TotalCount());
            Assert.AreEqual(3, copperInCart, "벨트에서 온 것이 수레에 안 들어갔다");
            Assert.AreEqual(0, leftOnBelt);
            yield return null;
        }

        // ── 4. 역압 ─────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 받을_곳이_가득이면_멈추고_수레가_없는_적재장_앞_벨트는_선다()
        {
            // 하역장: 상자를 가득 채워 두면 수레 것이 남는다
            var line = RailLine(Cell(20, TestDepth, 50), Facing.North, 4);
            var dock = PutDock(line[3], Facing.East, DockMode.Unload);
            var box = PutBox(dock.Cell + Facing.East.Delta());
            box.Inventory.Add(ItemType.CopperOre, box.Inventory.Capacity);
            Cart.Inventory.Add(ItemType.CopperOre, 30);
            MoveCartTo(line[3]);
            Run(2f);
            int cartLeft = Cart.Inventory.TotalCount(), boxCount = box.Inventory.TotalCount();
            float creditHeld = dock.Credit;
            // 상자를 비우면 곧바로 흐른다
            box.Inventory.Remove(ItemType.CopperOre, box.Inventory.Capacity);
            Run(2f);
            int cartAfterDrain = Cart.Inventory.TotalCount();

            // 적재장: 수레 없음 → 벨트 끝에서 선다. 수레가 오면 이어서 흐른다.
            var line2 = RailLine(Cell(30, TestDepth, 50), Facing.North, 4);
            var loader = PutDock(line2[3], Facing.East, DockMode.Load);
            var belts = BeltLine(loader.Cell + Facing.East.Delta() * 3, Facing.West, 3);
            MoveCartTo(line[0]);   // 다른 사슬로 치운다
            for (int i = 0; i < 3; i++) { Net.TryInject(belts[0] + Facing.East.Delta(), ItemType.IronOre); Run(0.5f); }
            Run(3f);
            int waiting = Net.ItemCount;
            var endItem = Net.ItemAt(belts[2]);
            MoveCartTo(line2[3]);
            Cart.Inventory.Clear();
            Run(3f);
            int arrived = Cart.Inventory.TotalCount(ItemType.IronOre);

            // 수레 가득: 적재장이 멈추고 상자에 남는다
            Cart.Inventory.Clear();
            Cart.Inventory.Add(ItemType.GoldOre, Cart.Inventory.Capacity);
            var box2 = PutBox(loader.Cell + Facing.North.Delta());
            box2.Inventory.Add(ItemType.CopperOre, 10);
            Run(2f);
            int box2Left = box2.Inventory.TotalCount();

            Debug.Log($"[검증] 역압\n" +
                      $"        하역장, 상자 가득: 2초 뒤 수레 {cartLeft}개(30 그대로), 상자 {boxCount}개, 크레딧 {creditHeld:0.0}(≤1) → 상자 비우면 2초 뒤 수레 {cartAfterDrain}개\n" +
                      $"        적재장, 수레 없음: 벨트 위 {waiting}개 대기, 끝 칸 {endItem} → 수레 오면 3초 뒤 수레 {arrived}개\n" +
                      $"        적재장, 수레 가득: 상자 {box2Left}개 그대로");

            Assert.AreEqual(30, cartLeft); Assert.LessOrEqual(creditHeld, 1f);
            Assert.AreEqual(0, cartAfterDrain);
            Assert.AreEqual(3, waiting); Assert.AreEqual(ItemType.IronOre, endItem);
            Assert.AreEqual(3, arrived);
            Assert.AreEqual(10, box2Left);
            yield return null;
        }

        // ── 5. 통합: 깊이 35 → 지상 ─────────────────────────────────────────

        [UnityTest]
        public IEnumerator 깊이_35의_광석이_벨트_적재장_수레_경사_레일_입구_경사로를_거쳐_지상_상자에_닿는다()
        {
            int z = (int)SurfaceWorld.LaneZ;
            // 입구 경사로와 착지 구간은 **맨 트렌치 그대로** 쓴다 — 스테이징 없음 (B-1 에서는 경사로 칸을 미리 비우고 착지 칸마다 바닥을 채웠다)
            var sb = new StringBuilder("[검증] 통합 — 깊이 35 → 지상" + System.Environment.NewLine);

            // 지상: 하역장 + 상자 (입구 서쪽 평지)
            var top = new Vector3Int(SurfaceWorld.TrenchStartX - 2, 0, z);
            var top2 = new Vector3Int(SurfaceWorld.TrenchStartX - 1, 0, z);
            Assert.IsTrue(Rails.Place(top, RailKind.Flat, Facing.East), RailReason(top, RailKind.Flat, Facing.East));
            Assert.IsTrue(Rails.Place(top2, RailKind.Flat, Facing.East), RailReason(top2, RailKind.Flat, Facing.East));
            // 입구 경사로 표면
            for (int x = SurfaceWorld.TrenchStartX; x < SurfaceWorld.TrenchEndX; x++)
                Assert.IsTrue(Rails.Place(RailNetwork.SurfaceRampCell(x, z), RailKind.Flat, Facing.East));
            // 착지 구간 (깊이 5 = y -5) — 자연 트렌치 바닥(밀도 0.75/0.25, y=-5.00 평면)이 그대로 평평한 바닥이다
            int landingY = -SurfaceWorld.TrenchDepth;
            var landing = new List<Vector3Int>();
            for (int i = 0; i < SurfaceWorld.LandingRun; i++)
            {
                var c = new Vector3Int(SurfaceWorld.TrenchEndX + i, landingY, z);
                Assert.IsTrue(Rails.Place(c, RailKind.Flat, Facing.East), RailReason(c, RailKind.Flat, Facing.East));
                landing.Add(c);
            }
            // 45° 경사 계단: 착지 끝에서 동쪽으로 내려간다 (서쪽으로 오르는 경사). 깊이 35 = y -36 까지 31칸.
            // 정적 스테이징(CellStage.StairUp): 가장 깊은 칸에서 서쪽·위로 31칸을 걷는 칸으로 비우고 각 칸 바로 아래를 바닥으로 채운다 — 그 바닥이 곧 한 칸 아래 경사 레일의 디딤이다.
            int bottomY = WorldSettings.YOfDepth(35);
            var last = landing[landing.Count - 1];
            int rampCount = landingY - bottomY;   // 착지 아래 y -6 … y -36
            var deepest = new Vector3Int(last.x + (landingY - bottomY), bottomY, z);
            var walk = CellStage.StairUp(World, deepest, Facing.West, rampCount - 1);   // 가장 깊은 경사 … 착지 바로 아래 첫 경사 (출구는 착지 마지막 칸 = 자연 트렌치)
            var ramps = new List<Vector3Int>();
            for (int i = walk.Length - 1; i >= 0; i--)   // 위(착지 쪽)에서 아래로 놓는다 — 옛 순서 그대로
            {
                var c = walk[i];
                Assert.IsTrue(Rails.Place(c, RailKind.Ramp, Facing.West), $"{c}: {RailReason(c, RailKind.Ramp, Facing.West)}");
                ramps.Add(c);
            }
            var bottomRamp = ramps[ramps.Count - 1];
            var bottom = new List<Vector3Int>();
            for (int i = 1; i <= 3; i++)
            {
                var c = bottomRamp + Facing.East.Delta() * i;
                Carve2(c); CellStage.FlatFloor(World, c);
                Assert.IsTrue(Rails.Place(c, RailKind.Flat, Facing.East), RailReason(c, RailKind.Flat, Facing.East));
                bottom.Add(c);
            }
            var bottomEnd = bottom[bottom.Count - 1];
            World.FlushDirtyChunks();

            // 사슬이 하나로 이어졌나
            var chain = new List<Vector3Int>();
            Assert.IsTrue(Rails.TryGetChain(top, chain), "고리");
            sb.AppendLine($"        레일 {Rails.Count}개 = 사슬 {chain.Count}칸: 지상 2 + 경사로 표면 {SurfaceWorld.TrenchEndX - SurfaceWorld.TrenchStartX} + 착지 {landing.Count} + 45° 경사 {ramps.Count} + 바닥 {bottom.Count}");
            sb.AppendLine($"        {top} (y 0) → {bottomEnd} (y {bottomEnd.y} = 깊이 35)");

            // 정거장: 위 하역장 + 상자, 아래 적재장 + 벨트 3칸 (추출기 대신 주입), 레버는 아래 끝 옆 (사슬 중간이라도 됨)
            var dock = PutDock(top, Facing.North, DockMode.Unload);
            var surfaceBox = PutBox(dock.Cell + Facing.North.Delta());
            var loader = PutDock(bottomEnd, Facing.North, DockMode.Load);
            var feed = BeltLine(loader.Cell + Facing.North.Delta() * 3, Facing.South, 3);   // 북쪽에서 남쪽(적재장)으로
            var lever = PutLever(bottom[0], Facing.South);
            MoveCartTo(bottomEnd);

            // 광석 30개를 벨트 속도로 흘려 넣는다 (초당 2) — 추출기가 하는 일과 같다
            for (int i = 0; i < 30; i++) { Assert.IsTrue(Net.TryInject(feed[0] + Facing.North.Delta(), ItemType.CopperOre), $"{i}번째 주입 실패"); Run(0.5f); }
            Run(2f);
            int loaded = Cart.Inventory.TotalCount(ItemType.CopperOre);
            sb.AppendLine($"        벨트 → 적재장 → 수레: {loaded}개 실림 (벨트 위 {Net.ItemCount})");

            // 레버 → 위로
            Assert.IsTrue(Yard.PullLever(lever, null, out string why), why);
            float length = Cart.LastTravelLength;
            int frames = RunUntilStopped(4000);
            var cartEnd = Cart.transform.position;
            bool atTop = Yard.CartRailCell(out var endCell);
            sb.AppendLine($"        레버: {length:0.0}m 를 {frames}프레임({frames * Dt:0.0}초, {length / (frames * Dt):0.0} m/s) 달려 {endCell} 도착 (y {cartEnd.y:0.00}, 막힘={Cart.Stalled})");

            // 하역
            Run(3f);
            int unloaded = surfaceBox.Inventory.TotalCount(ItemType.CopperOre);
            sb.AppendLine($"        하역장 → 지상 상자: {unloaded}개 (수레 남은 {Cart.Inventory.TotalCount()})");

            // 되돌아 내려가서 다시 싣는다 (왕복)
            Assert.IsTrue(Yard.PullLever(lever, null, out why), why);
            int back = RunUntilStopped(4000);
            Yard.CartRailCell(out var backCell);
            sb.AppendLine($"        호출: {back}프레임 뒤 {backCell} (기대 {bottomEnd})");
            Debug.Log(sb.ToString());

            Assert.AreEqual(Rails.Count, chain.Count, "사슬이 끊겼다");
            Assert.AreEqual(30, loaded);
            Assert.IsTrue(atTop && endCell == top, "지상 끝에 도착하지 않았다");
            Assert.IsFalse(Cart.Stalled);
            Assert.AreEqual(30, unloaded, "지상 상자에 광석이 다 안 왔다");
            Assert.AreEqual(bottomEnd, backCell);
            yield return null;
        }

        // ── 5-b. 같은 계단을 평탄화 API 로 짠다 (B-2) ────────────────────────────────

        [UnityTest]
        public IEnumerator 평탄화_API_31번으로_짠_45도_계단_위를_수레가_깊이_35에서_착지까지_오른다()
        {
            var sb = new StringBuilder("[검증] 평탄화로 짠 45° 계단 31칸 — 깊이 35 → 착지" + System.Environment.NewLine);
            int landingY = -SurfaceWorld.TrenchDepth;
            int bottomY = WorldSettings.YOfDepth(35);
            int rampCount = landingY - bottomY;   // 31
            var ctx = new FlattenContext { Tier = PickaxeTier.Drill, HasPickaxe = true, Protection = Yard };

            // 위 통합 테스트와 같은 칸들 — 착지는 자연 트렌치 그대로, 계단·바닥·레버 칸은 **평탄화 도구로** 다듬는다 (정적 스테이징 없음).
            // 계단이 지나는 줄(z)은 광맥이 없는 줄을 고른다 — 광맥 표본은 어떤 곡괭이로도 못 다듬는다(자연 지형이 31 줄에 광맥을 놓았으면 다른 줄로 비껴 간다).
            List<Vector3Int> landing = null, bottom = null, all = null;
            Vector3Int[] walk = null;
            Vector3Int leverCell = default;
            int z = 0;
            var skipped = new List<string>();
            foreach (int lane in new[] { (int)SurfaceWorld.LaneZ, SurfaceWorld.TrenchMinZ, SurfaceWorld.TrenchMaxZ })
            {
                var l = new List<Vector3Int>();
                for (int i = 0; i < SurfaceWorld.LandingRun; i++) l.Add(new Vector3Int(SurfaceWorld.TrenchEndX + i, landingY, lane));
                var deepest = new Vector3Int(l[l.Count - 1].x + rampCount, bottomY, lane);
                var w = new Vector3Int[rampCount];   // w[0] = 가장 깊은 경사 … w[30] = 착지 바로 아래 첫 경사
                for (int i = 0; i < rampCount; i++) w[i] = deepest + (Facing.West.Delta() + Vector3Int.up) * i;
                var b = new List<Vector3Int>();
                for (int i = 1; i <= 3; i++) b.Add(deepest + Facing.East.Delta() * i);
                var lc = b[b.Count - 1] + (lane == SurfaceWorld.TrenchMaxZ ? Facing.South : Facing.North).Delta();
                var cells = new List<Vector3Int>(w);
                cells.AddRange(b);
                cells.Add(lc);

                string firstRefusal = null;
                foreach (var c in cells)
                {
                    var plan = TerrainFlattener.Plan(World, c, ctx);
                    if (!plan.Ok) { firstRefusal = $"{c}: {plan.Reason}"; break; }
                }
                if (firstRefusal != null) { skipped.Add($"z={lane} {firstRefusal}"); continue; }
                landing = l; walk = w; bottom = b; leverCell = lc; all = cells; z = lane;
                break;
            }
            Assert.IsNotNull(all, "계단을 낼 수 있는 줄이 없다: " + string.Join(" / ", skipped));
            if (skipped.Count > 0) sb.AppendLine($"        비껴 간 줄: {string.Join(" / ", skipped)} → z={z} 사용");

            int changed = 0; var sw = Stopwatch.StartNew();
            var refused = new List<string>();
            foreach (var c in all)
            {
                var plan = TerrainFlattener.TryFlatten(World, c, ctx);
                if (!plan.Ok) refused.Add($"{c}: {plan.Reason}"); else changed += plan.ChangeCount;
            }
            World.FlushDirtyChunks();
            sw.Stop();
            sb.AppendLine($"        평탄화 {all.Count}칸 (z={z}): 거부 {refused.Count}, 바뀐 표본 {changed}개, {sw.Elapsed.TotalMilliseconds:0.0}ms (재메쉬 포함)");
            Assert.AreEqual(0, refused.Count, "평탄화가 거부됐다: " + string.Join(" / ", refused));

            foreach (var c in landing) Assert.IsTrue(Rails.Place(c, RailKind.Flat, Facing.East), RailReason(c, RailKind.Flat, Facing.East));
            for (int i = walk.Length - 1; i >= 0; i--) Assert.IsTrue(Rails.Place(walk[i], RailKind.Ramp, Facing.West), $"{walk[i]}: {RailReason(walk[i], RailKind.Ramp, Facing.West)}");
            foreach (var c in bottom) Assert.IsTrue(Rails.Place(c, RailKind.Flat, Facing.East), $"{c}: {RailReason(c, RailKind.Flat, Facing.East)}");
            World.FlushDirtyChunks();

            var chain = new List<Vector3Int>();
            Assert.IsTrue(Rails.TryGetChain(landing[0], chain), "고리");
            Assert.AreEqual(Rails.Count, chain.Count, "사슬이 끊겼다");
            Assert.AreEqual(landing.Count + rampCount + bottom.Count, chain.Count);

            Inv.Add(ItemType.Lever, 1);
            var lever = Yard.InstallLever(leverCell, Facing.South);
            Assert.IsNotNull(lever, $"레버: {(Yard.CanInstallLever(leverCell, Facing.South, out var why0) ? "ok" : why0)}");
            MoveCartTo(bottom[bottom.Count - 1]);
            Assert.IsTrue(Yard.PullLever(lever, null, out string why), why);
            float length = Cart.LastTravelLength;
            float prevY = Cart.transform.position.y; bool monotonic = true;
            int frames = 0;
            while (Cart.IsTraveling && frames < 4000)
            {
                Yard.Step(Dt); frames++;
                float y = Cart.transform.position.y;
                if (y < prevY - 1e-3f) monotonic = false;
                prevY = y;
            }
            bool atEnd = Yard.CartRailCell(out var endCell);
            sb.AppendLine($"        사슬 {chain.Count}칸 {length:0.0}m → {frames}프레임({frames * Dt:0.0}초, {length / (frames * Dt):0.0} m/s), 도착 {endCell} (기대 {landing[0]}), 막힘={Cart.Stalled}, 단조 상승={monotonic}");
            Debug.Log(sb.ToString());

            Assert.IsFalse(Cart.Stalled, "평탄화한 계단에서 수레가 막혔다");
            Assert.IsTrue(monotonic, "오르는 중에 높이가 되돌아갔다");
            Assert.IsTrue(atEnd && endCell == landing[0], $"착지 서쪽 끝에 도착하지 않았다 ({endCell})");
            yield return null;
        }

        // ── 6. 레일 500개 프레임타임 ────────────────────────────────────────

        [UnityTest]
        public IEnumerator 레일_500개_사슬의_유휴_지지_스윕_비용을_잰다()
        {
            // 뱀 모양 한 사슬 503칸 (아래 프레임타임 테스트와 같은 무대) — 수레가 안 달리니 0.25초마다 도는 스윕이 실제로 전부 훑는다
            int y = WorldSettings.YOfDepth(TestDepth);
            var cells = new List<Vector3Int>();
            for (int row = 0; row < 8; row++)
            {
                int z = 20 + row * 2;
                bool east = (row & 1) == 0;
                for (int i = 0; i < 62; i++) cells.Add(new Vector3Int(east ? 1 + i : 62 - i, y, z));
                if (row < 7) cells.Add(new Vector3Int(east ? 62 : 1, y, z + 1));
            }
            foreach (var c in cells) Carve2(c);
            World.FlushDirtyChunks();
            foreach (var c in cells) Assert.IsTrue(Rails.Place(c, RailKind.Flat, Facing.East), $"{c}: {RailReason(c, RailKind.Flat, Facing.East)}");

            for (int i = 0; i < 20; i++) Yard.SweepRailSupports();   // 워밍업
            const int sweeps = 200;
            var times = new double[sweeps];
            int removed = 0;
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < sweeps; i++)
            {
                long t0 = sw.ElapsedTicks;
                removed += Yard.SweepRailSupports();
                times[i] = (sw.ElapsedTicks - t0) * 1000.0 / Stopwatch.Frequency;
            }
            System.Array.Sort(times);
            double median = times[sweeps / 2], p95 = times[(int)(sweeps * 0.95)], max = times[sweeps - 1];
            // 굴착 보호 평가: 구가 걸치는 칸 상자 5x5x5 = 125칸을 한 틱에 한 번씩 묻는다 (경사 레일 출구 확장이 더한 사전 조회까지 포함)
            var mid = cells[cells.Count / 2];
            const int ticks = 2000;
            int hits = 0;
            var psw = Stopwatch.StartNew();
            for (int t = 0; t < ticks; t++)
                for (int dz = -2; dz <= 2; dz++)
                for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    if (Yard.IsCellProtected(mid + new Vector3Int(dx, dy, dz))) hits++;
            psw.Stop();
            double perTick = psw.Elapsed.TotalMilliseconds / ticks;
            Debug.Log($"[성능] 유휴 레일 {Rails.Count}개 지지 스윕 {sweeps}회: 중앙값 {median:0.000}ms / p95 {p95:0.000}ms / 최대 {max:0.000}ms (0.25초마다 한 번 — 프레임 비용 {median / 250.0 * 100.0:0.000}%), 걷은 것 {removed}\n" +
                      $"        굴착 보호 평가(레일 {Rails.Count}개): 한 틱(5x5x5=125칸) {perTick * 1000.0:0.0}us, 보호 칸 {hits / ticks}/125");

            Assert.AreEqual(0, removed, "평평한 바닥 위의 레일이 스윕에 걷혔다");
            Assert.AreEqual(cells.Count, Rails.Count);
            Assert.Less(p95, 2.0, $"레일 500개 유휴 스윕 p95 {p95:0.000}ms 는 너무 느리다");
            Assert.Greater(hits / ticks, 0, "무대: 레일 한가운데 상자에 보호 칸이 하나도 없다");
            Assert.Less(perTick, 0.5, $"굴착 한 틱의 보호 평가 {perTick * 1000.0:0.0}us 는 너무 느리다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 레일_500개_사슬을_달리는_동안_프레임타임을_잰다()
        {
            // 뱀 모양 한 사슬: z=20,22,…,34 여덟 줄 × x 1..62 + 줄 사이 연결 7칸 = 503
            int y = WorldSettings.YOfDepth(TestDepth);
            var cells = new List<Vector3Int>();
            for (int row = 0; row < 8; row++)
            {
                int z = 20 + row * 2;
                bool east = (row & 1) == 0;
                for (int i = 0; i < 62; i++)
                {
                    int x = east ? 1 + i : 62 - i;
                    cells.Add(new Vector3Int(x, y, z));
                }
                if (row < 7) cells.Add(new Vector3Int(east ? 62 : 1, y, z + 1));
            }
            foreach (var c in cells) Carve2(c);
            World.FlushDirtyChunks();
            foreach (var c in cells) Assert.IsTrue(Rails.Place(c, RailKind.Flat, Facing.East), $"{c}: {RailReason(c, RailKind.Flat, Facing.East)}");
            var chain = new List<Vector3Int>();
            Assert.IsTrue(Rails.TryGetChain(cells[0], chain));
            Assert.AreEqual(cells.Count, chain.Count, "한 사슬이 아니다");
            var lever = PutLever(cells[0], Facing.South);
            MoveCartTo(cells[0]);
            Assert.IsTrue(Yard.PullLever(lever, null, out string why), why);

            for (int i = 0; i < 60; i++) Yard.Step(Dt);   // 워밍업
            var sw = Stopwatch.StartNew();
            double worst = 0;
            const int frames = 600;
            for (int i = 0; i < frames; i++)
            {
                long t0 = sw.ElapsedTicks;
                Yard.Step(Dt);
                double ms = (sw.ElapsedTicks - t0) * 1000.0 / Stopwatch.Frequency;
                if (ms > worst) worst = ms;
            }
            sw.Stop();
            double avg = sw.Elapsed.TotalMilliseconds / frames;

            // 렌더 준비도 잰다 — -nographics 라 실제 드로우는 안 나가지만 CPU 쪽 비용은 이게 전부다.
            // 행렬 emit 은 레일망이 바뀐 프레임에만 (버전 캐시), 나머지 프레임은 배치 복사 + 드로우 호출뿐이다.
            var csw = Stopwatch.StartNew();
            Yard.RailRenderer.Render(Rails);
            csw.Stop();
            double renderCold = csw.Elapsed.TotalMilliseconds;
            bool rebuiltCold = Yard.RailRenderer.RebuiltLastFrame;
            var rsw = Stopwatch.StartNew();
            for (int i = 0; i < 60; i++) Yard.RailRenderer.Render(Rails);
            rsw.Stop();
            double renderAvg = rsw.Elapsed.TotalMilliseconds / 60.0;
            bool rebuiltWarm = Yard.RailRenderer.RebuiltLastFrame;

            Debug.Log($"[검증] 레일 {Rails.Count}개 사슬 주행 프레임타임 (Step 1회 = 1프레임, {frames}프레임)\n" +
                      $"        Step 평균 {avg:0.000}ms, 최악 {worst:0.000}ms (수레 달리는 중={Cart.IsTraveling}, {Cart.LastTravelLength:0}m 중 진행)\n" +
                      $"        렌더: 레일망이 바뀐 프레임(행렬 emit) {renderCold:0.000}ms (다시 만듦={rebuiltCold}) / 그 뒤 프레임 평균 {renderAvg:0.000}ms (다시 만듦={rebuiltWarm}; {Yard.RailRenderer.InstanceCount}개 인스턴스, 드로우 {Yard.RailRenderer.DrawCalls}회, 건너뜀={Yard.RailRenderer.RenderSkipped})\n" +
                      $"        60fps 예산 16.67ms");

            Assert.Less(avg, 1.0, $"레일 500개에서 프레임당 {avg:0.00}ms 는 너무 느리다");
            Assert.IsTrue(rebuiltCold && !rebuiltWarm, "레일망이 안 바뀌었는데 행렬을 다시 만들었다 (또는 바뀌었는데 안 만들었다)");
            Assert.Less(renderAvg, 1.0, $"렌더 준비 {renderAvg:0.00}ms 는 너무 느리다");
            yield return null;
        }

        // ── 7. 상점 앞 수레 + 상자 합산 판매 ────────────────────────────────

        [UnityTest]
        public IEnumerator 상점_앞에_수레와_상자가_같이_있으면_둘_다_판다()
        {
            var door = bootstrap.Surface.ShopDoor;
            var boxCell = new Vector3Int(Mathf.FloorToInt(door.x) + 2, 0, Mathf.FloorToInt(door.z) + 2);
            var box = PutBox(boxCell);
            box.Inventory.Add(ItemType.CopperOre, 7);
            var cartCell = new Vector3Int(Mathf.FloorToInt(door.x) + 3, 0, Mathf.FloorToInt(door.z) - 2);
            Assert.IsTrue(Rails.Place(cartCell, RailKind.Flat, Facing.East), RailReason(cartCell, RailKind.Flat, Facing.East));
            MoveCartTo(cartCell);
            Cart.Inventory.Add(ItemType.CopperOre, 5);
            Inv.Add(ItemType.CopperOre, 2);

            int available = bootstrap.Shop.CountAvailable(ItemType.CopperOre);
            int before = bootstrap.Finances.Money;
            int paid = bootstrap.Shop.SellAll(ItemType.CopperOre);

            Debug.Log($"[검증] 상점 앞 합산 판매 — 인벤 2 + 수레 5 + 상자 7\n" +
                      $"        셈 {available}개 → 판매 {paid}원 (개당 {PriceTable.SellPrice(ItemType.CopperOre)}), 돈 {before} → {bootstrap.Finances.Money}\n" +
                      $"        남은: 인벤 {Inv.TotalCount(ItemType.CopperOre)} 수레 {Cart.Inventory.TotalCount()} 상자 {box.Inventory.TotalCount()}");

            Assert.AreEqual(14, available);
            Assert.AreEqual(14 * PriceTable.SellPrice(ItemType.CopperOre), paid);
            Assert.AreEqual(0, Inv.TotalCount(ItemType.CopperOre) + Cart.Inventory.TotalCount() + box.Inventory.TotalCount());
            yield return null;
        }
    }
}
