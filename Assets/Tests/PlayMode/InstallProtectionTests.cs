using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Player;
using ProjectMine.Save;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// B-2 굴착 보호 — 설치물이 서 있는 칸과 그 바로 아래 지지 바닥은 곡괭이·드릴 구가 깎지 않는다 (MachineYard.IsCellProtected).
    ///
    /// **진짜 PlayerMiner + 진짜 MachineYard** 로 본다 (EditMode TerrainProtectionTests 는 가짜 보호 쪽으로 카버만 본다).
    /// 증명 방식은 늘 같다: 벨트 줄을 깐 갱도의 벽을 파면 (1) 벨트 칸과 그 아래 지지 칸의 밀도·재질 표본이 한 개도 안 바뀌고
    /// (2) 인접한 보호 밖 표본은 깎인다. 그리고 **대조군** — 같은 구를 보호 없이 파면 그 표본이 깎인다는 것을 보여, 구가 실제로 거기까지 닿았음을 증명한다
    /// (닿지도 않은 무대에서 "안 깎였다" 는 아무것도 증명하지 못한다).
    ///
    /// 별도 색인이 없다는 점(철거·세이브 복원·Clear 어느 경로든 같은 답)도 여기서 본다 — 철거하면 깎이고, 불러오면(Restore 경로 — 판정 없이 놓는다) 다시 보호된다.
    /// </summary>
    public class InstallProtectionTests
    {
        GameObject bootstrapGo;
        GameBootstrap b;
        VoxelWorld world;
        PlayerMiner miner;
        string savePath;

        MachineYard Yard => b.Yard;
        ConveyorNetwork Net => b.Yard.Conveyors;
        Inventory Inv => b.Inventory;

        /// <summary>약한 돌 층(깊이 4~9) 한가운데. 벨트 줄 바닥 칸(깊이 7)도 같은 층이다.</summary>
        const int TestDepth = 6;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            savePath = Path.Combine(Path.GetTempPath(), $"projectmine-protect-{Random.Range(100000, 999999)}.json");
            bootstrapGo = new GameObject("Bootstrap");
            b = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            MiningRig.QuietBootstrap(b);
            b.Yard.enabled = false;   // 스윕·흐름은 Step 으로 직접 민다
            world = b.World;
            miner = b.Miner;
            miner.pickaxe = PickaxeTier.Wood;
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

        // ── 무대 ──

        static Vector3Int Cell(int x, int depth, int z) => new Vector3Int(x, WorldSettings.YOfDepth(depth), z);

        /// <summary>
        /// 폭 1 · 높이 2 · 길이 length 갱도를 파고(바닥 칸은 정수 평면으로 채운다) 그 바닥에 직진 벨트를 깐다. 갱도 둘레 재질은 약한 돌로 통일한다 —
        /// 광석·암반이 구에 섞이면 인벤·티어가 변수가 된다. 벨트 칸 목록(서→동)을 돌려준다.
        /// </summary>
        List<Vector3Int> BuildBeltLine(int x0, int z, int length, int depth = TestDepth)
        {
            var first = Cell(x0, depth, z);
            CellStage.FillMaterial(world, new Vector3Int(x0 - 3, first.y - 3, z - 3), new Vector3Int(length + 6, 8, 7), BlockType.WeakStone);
            CellStage.Room(world, first, new Vector3Int(length, 2, 1), BlockType.WeakStone);
            var cells = new List<Vector3Int>(length);
            for (int i = 0; i < length; i++)
            {
                var c = first + Vector3Int.right * i;
                Assert.GreaterOrEqual(Net.Place(c, ConveyorKind.Straight, Facing.East, true), 0, $"무대: {c} 에 벨트를 못 놓았다");
                cells.Add(c);
            }
            world.FlushDirtyChunks();
            return cells;
        }

        /// <summary>갱도 북쪽 벽(z+1 면)에서 벨트 칸 바닥 위 0.3m 를 겨눈다 — 구(반지름 0.8 / 1.6)가 바닥 지지 칸 윗층까지 걸친다.</summary>
        void AimWall(Vector3Int beltCell)
        {
            Vector3 eye = new Vector3(beltCell.x + 0.5f, beltCell.y + 1.0f, beltCell.z + 0.2f);
            Vector3 target = new Vector3(beltCell.x + 0.5f, beltCell.y + 0.3f, beltCell.z + 1.0f);
            MiningRig.LookFrom(b, eye, target);
            miner.Tick(false, 0f);
        }

        /// <summary>벨트 칸 한 곳의 벽을 ticks 번 깎는다 (틱마다 다시 겨눈다 — 벽이 깎여 물러나도 같은 자리를 본다). 돈 깎기 틱 수를 돌려준다.</summary>
        int DigWall(Vector3Int beltCell, int ticks)
        {
            var ledger = new MiningRig.Ledger(miner);
            for (int t = 0; t < ticks; t++)
            {
                AimWall(beltCell);
                ledger.Step();
            }
            return ledger.Ticks;
        }

        struct OwnedSnapshot
        {
            public Vector3Int Cell;
            public int[] Index;
            public ushort[] Density;
            public byte[] Material;
        }

        /// <summary>칸 + 그 아래 지지 칸(= PlacementGround.OwnedSamples, 표본 16개) 의 밀도·재질.</summary>
        OwnedSnapshot Own(Vector3Int cell)
        {
            PlacementGround.OwnedSamples(cell, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1);
            var idx = new List<int>();
            for (int k = k0; k <= k1; k++)
            for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
                idx.Add(DensityField.Index(i, j, k));
            var snap = new OwnedSnapshot { Cell = cell, Index = idx.ToArray(), Density = new ushort[idx.Count], Material = new byte[idx.Count] };
            for (int n = 0; n < snap.Index.Length; n++)
            {
                snap.Density[n] = world.Field.Density[snap.Index[n]];
                snap.Material[n] = world.Field.Material[snap.Index[n]];
            }
            return snap;
        }

        /// <summary>스냅샷 이후 바뀐 표본 수 (밀도 또는 재질).</summary>
        int ChangedSince(OwnedSnapshot snap)
        {
            int changed = 0;
            for (int n = 0; n < snap.Index.Length; n++)
                if (world.Field.Density[snap.Index[n]] != snap.Density[n] || world.Field.Material[snap.Index[n]] != snap.Material[n]) changed++;
            return changed;
        }

        List<OwnedSnapshot> OwnAll(List<Vector3Int> cells)
        {
            var list = new List<OwnedSnapshot>(cells.Count);
            foreach (var c in cells) list.Add(Own(c));
            return list;
        }

        int ChangedSince(List<OwnedSnapshot> snaps)
        {
            int total = 0;
            foreach (var s in snaps) total += ChangedSince(s);
            return total;
        }

        /// <summary>보호 표본(snaps 의 표본 전부)을 뺀 나머지에서 바뀐 밀도 표본 수.</summary>
        int ChangedOutside(ushort[] before, List<OwnedSnapshot> owned)
        {
            var skip = new HashSet<int>();
            foreach (var s in owned) foreach (int n in s.Index) skip.Add(n);
            int changed = 0;
            var now = world.Field.Density;
            for (int n = 0; n < now.Length; n++)
                if (now[n] != before[n] && !skip.Contains(n)) changed++;
            return changed;
        }

        // ── 1. 벨트 줄 ──────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 곡괭이와_드릴_구가_벨트_줄에_걸쳐도_벨트_칸과_바로_아래_지지_칸은_한_표본도_안_바뀌고_인접은_깎인다()
        {
            var sb = new StringBuilder("[검증] 굴착 보호 — 벨트 줄 갱도의 벽을 판다 (보호 있음 줄 / 대조군 줄: 같은 모양을 보호 없이)" + System.Environment.NewLine);
            var tools = new[] { PickaxeTier.Wood, PickaxeTier.Drill };
            int zBase = 44;

            foreach (var tool in tools)
            {
                // 대조군은 **다른 줄**이다 — 첫 구가 벽을 파 물러난 자리에서는 두 번째 구가 바닥 지지 칸에 안 닿는다
                var line = BuildBeltLine(22, zBase, 8);
                var controlLine = BuildBeltLine(34, zBase, 8);
                zBase += 8;
                var mid = line[line.Count / 2];
                var owned = OwnAll(line);
                var controlOwned = OwnAll(controlLine);
                var before = (ushort[])world.Field.Density.Clone();
                MiningRig.Equip(b, tool);
                miner.Protection = Yard;

                int ticks = DigWall(mid, 100);
                int changedProtected = ChangedSince(owned);
                int changedOutside = ChangedOutside(before, owned);
                sb.AppendLine($"        {tool}: 깎기 틱 {ticks}, 보호 표본 {owned.Count * owned[0].Index.Length}개 중 바뀐 것 {changedProtected}, 보호 밖에서 바뀐 밀도 표본 {changedOutside}");
                Assert.Greater(ticks, 5, $"{tool}: 깎기가 안 돌았다 — 무대 문제");
                Assert.AreEqual(0, changedProtected, $"{tool}: 보호 칸(벨트 칸 + 바로 아래 지지 칸)의 표본이 바뀌었다");
                Assert.Greater(changedOutside, 20, $"{tool}: 인접(보호 밖) 지형이 안 깎였다 — 구가 안 닿았거나 보호가 너무 넓다");

                // 대조군: 같은 구를 보호 없이 파면 그 표본이 깎인다 — 구가 실제로 보호 칸까지 닿았다는 증거
                miner.Protection = null;
                DigWall(controlLine[controlLine.Count / 2], 100);
                int control = ChangedSince(controlOwned);
                sb.AppendLine($"        {tool} 대조군(보호 끔): 같은 표본 중 바뀐 것 {control}");
                Assert.Greater(control, 0, $"{tool}: 보호를 꺼도 안 깎인다 — 구가 보호 칸에 안 닿는 무대라 위 단언이 아무것도 증명하지 못한다");
            }
            Debug.Log(sb.ToString());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 보호된_라인은_스윕이_여러_번_돌아도_안_걷힌다()
        {
            var line = BuildBeltLine(22, 44, 8);
            var mid = line[line.Count / 2];
            MiningRig.Equip(b, PickaxeTier.Drill);
            miner.Protection = Yard;
            int invBefore = Inv.TotalCount();

            DigWall(mid, 100);
            int removedByCall = 0;
            for (int i = 0; i < 8; i++)
            {
                Yard.Step(0.25f);                         // 0.25초 주기 스윕이 Step 안에서 돈다
                removedByCall += Yard.SweepConveyorSupports();
                removedByCall += Yard.SweepRailSupports();
            }

            Debug.Log($"[검증] 굴착 뒤 스윕 8번 (Step 8회 + 직접 호출 16회): 벨트 {Net.Count}/{line.Count}, 걷어낸 것 {removedByCall}, 보류 {Yard.DeferredConveyors}");
            Assert.AreEqual(0, removedByCall, "굴착 뒤 스윕이 보호된 벨트를 걷었다");
            Assert.AreEqual(line.Count, Net.Count);
            foreach (var c in line) Assert.IsTrue(Net.Has(c), $"{c} 벨트가 사라졌다");
            Assert.AreEqual(invBefore, Inv.TotalCount() - InventoryGainFromOre(), "스윕이 인벤을 건드렸다");
            yield return null;
        }

        /// <summary>깎은 광석은 인벤에 들어온다 — 이 무대는 약한 돌로 통일했으니 0 이지만, 무대가 바뀌어도 이 테스트가 오탐하지 않게 광석 아이템 수는 뺀다.</summary>
        int InventoryGainFromOre()
        {
            int n = 0;
            foreach (var item in new[] { ItemType.CopperOre, ItemType.IronOre, ItemType.GoldOre }) n += Inv.TotalCount(item);
            return n;
        }

        [UnityTest]
        public IEnumerator 철거한_뒤에는_같은_자리가_깎인다()
        {
            // 같은 모양의 두 줄 — 하나는 그대로 두고(보호), 하나는 철거한 뒤 판다
            var kept = BuildBeltLine(22, 44, 8);
            var removed = BuildBeltLine(34, 44, 8);
            var keptOwned = OwnAll(kept);
            var removedOwned = OwnAll(removed);
            MiningRig.Equip(b, PickaxeTier.Drill);
            miner.Protection = Yard;

            DigWall(kept[kept.Count / 2], 100);
            Assert.AreEqual(0, ChangedSince(keptOwned), "무대 전제: 설치물이 있는 동안은 안 깎인다");

            // 철거 — 모델 API(Remove). 철거 모드가 부르는 길이다(보호는 철거를 안 거친다)
            foreach (var c in removed) Assert.IsTrue(Net.Remove(c), $"{c} 철거 실패");
            foreach (var c in removed)
            {
                Assert.IsFalse(Yard.IsCellProtected(c), $"{c}: 철거했는데 아직 보호다");
                Assert.IsFalse(Yard.IsCellProtected(c + Vector3Int.down), $"{c + Vector3Int.down}: 철거했는데 지지 칸이 아직 보호다");
            }
            foreach (var c in kept) Assert.IsTrue(Yard.IsCellProtected(c), "남겨 둔 줄은 계속 보호다");

            DigWall(removed[removed.Count / 2], 100);
            int changed = ChangedSince(removedOwned);
            Debug.Log($"[검증] 철거한 줄을 같은 구로 팠다: 옛 보호 표본 중 바뀐 것 {changed} (그대로 둔 줄은 {ChangedSince(keptOwned)})");
            Assert.Greater(changed, 0, "철거했는데도 그 자리가 안 깎인다");
            Assert.AreEqual(0, ChangedSince(keptOwned), "그대로 둔 줄이 깎였다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 저장하고_불러온_뒤에도_보호가_걸린다_복원은_판정을_안_거치므로_색인이_아니라_설치물에서_계산해야_한다()
        {
            var line = BuildBeltLine(22, 44, 8);
            var mid = line[line.Count / 2];
            var owned = OwnAll(line);

            var save = SaveSystem.Save(world, b.PlayerController.transform, b.PlayerController, Inv, b.Finances, b.Pickaxes, b.Clock,
                                       savePath, b.Cart, Yard, b.Hotbar);
            Assert.IsTrue(save.Ok, save.Message);

            Yard.Clear();
            Assert.AreEqual(0, Net.Count);
            Assert.IsFalse(Yard.IsCellProtected(mid), "설치물을 비웠는데 보호가 남아 있다");

            var load = SaveSystem.Load(world, b.PlayerController.transform, b.PlayerController, Inv, b.Finances, b.Pickaxes, b.Clock,
                                       savePath, b.Cart, Yard, b.Hotbar);
            yield return null;
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(line.Count, Net.Count, "벨트가 복원되지 않았다");
            foreach (var c in line)
            {
                Assert.IsTrue(Yard.IsCellProtected(c), $"{c}: 불러왔는데 보호가 안 걸린다");
                Assert.IsTrue(Yard.IsCellProtected(c + Vector3Int.down), $"{c + Vector3Int.down}: 불러왔는데 지지 칸 보호가 안 걸린다");
            }

            // 실제로도 안 깎인다 (복원된 월드에서 새로 깎는다)
            owned = OwnAll(line);
            MiningRig.Equip(b, PickaxeTier.Drill);
            miner.Protection = Yard;
            int ticks = DigWall(mid, 100);
            int changed = ChangedSince(owned);
            Debug.Log($"[검증] 저장 → Clear → 불러오기 → 굴착: 벨트 {Net.Count}/{line.Count}, 깎기 틱 {ticks}, 보호 표본 중 바뀐 것 {changed}");
            Assert.Greater(ticks, 5, "복원된 월드에서 깎기가 안 돈다");
            Assert.AreEqual(0, changed, "불러온 뒤 보호가 안 걸려 지지 바닥이 깎였다");

            // 불러온 직후 스윕이 저장된 라인을 오회수하지 않는다
            int swept = 0;
            for (int i = 0; i < 4; i++) { Yard.Step(0.25f); swept += Yard.SweepConveyorSupports(); }
            Assert.AreEqual(0, swept);
            Assert.AreEqual(line.Count, Net.Count);
        }

        // ── 2. 조준점이 보호 칸이면 ──────────────────────────────────────────

        [UnityTest]
        public IEnumerator 조준점이_보호_칸이면_아무것도_안_깎고_Protected_사유가_나온다()
        {
            var line = BuildBeltLine(22, 44, 8);
            var mid = line[line.Count / 2];
            MiningRig.Equip(b, PickaxeTier.Drill);
            miner.Protection = Yard;

            // 벨트 바로 아래 바닥(= 지지 칸 윗면)을 내려다본다
            Vector3 floorPoint = new Vector3(mid.x + 0.5f, mid.y, mid.z + 0.5f);
            MiningRig.LookFrom(b, floorPoint + new Vector3(0f, 1.0f, -0.2f), floorPoint);
            miner.Tick(false, 0f);
            Assert.IsTrue(miner.HasTarget, "바닥을 못 겨눴다 — 무대 문제");
            Assert.IsTrue(TerrainCarver.TryNearestSolidSample(world.Field, miner.TargetPoint - miner.TargetNormalF * (WorldSettings.SampleSize * 0.3f), out int si, out int sj, out int sk));
            Assert.AreEqual(mid + Vector3Int.down, TerrainCarver.CellOfSample(si, sj, sk), "무대 전제: 조준 표본이 벨트 바로 아래 지지 칸에 있다");

            var owned = OwnAll(line);
            var ledger = new MiningRig.Ledger(miner);
            for (int t = 0; t < 40; t++) Assert.IsFalse(ledger.Step(), "보호 칸을 겨냥했는데 깎기 틱이 돌았다");

            Debug.Log($"[검증] 벨트 바닥 조준: 보호={miner.TargetProtected}, 사유 {miner.Blocker}, 문구 \"{MiningBlockerText.Of(miner.Blocker, miner.TargetType)}\", 깎임 가능 {miner.TargetBreakable}, 틱 {miner.CarveTickCount}");
            Assert.IsTrue(miner.TargetProtected);
            Assert.AreEqual(MiningBlocker.Protected, miner.Blocker);
            Assert.AreEqual(MiningBlockerText.ProtectedReason, MiningBlockerText.Of(miner.Blocker, miner.TargetType));
            Assert.AreEqual(0, ChangedSince(owned));

            // 대조군: 벨트가 없는 바닥(줄 끝에서 두 칸 밖의 갱도 바닥)은 같은 도구로 깎인다
            var emptyRoomCell = Cell(34, TestDepth, 44);
            CellStage.FillMaterial(world, new Vector3Int(32, emptyRoomCell.y - 3, 41), new Vector3Int(6, 8, 7), BlockType.WeakStone);
            CellStage.Room(world, emptyRoomCell, new Vector3Int(3, 2, 1), BlockType.WeakStone);
            world.FlushDirtyChunks();
            Vector3 freePoint = new Vector3(emptyRoomCell.x + 1.5f, emptyRoomCell.y, emptyRoomCell.z + 0.5f);
            MiningRig.LookFrom(b, freePoint + new Vector3(0f, 1.0f, -0.2f), freePoint);
            miner.Tick(false, 0f);
            Assert.IsTrue(miner.HasTarget);
            Assert.IsFalse(miner.TargetProtected, "설치물이 없는 바닥이 보호로 읽힌다");
            Assert.IsTrue(miner.TargetBreakable);
            Assert.AreEqual(MiningBlocker.None, miner.Blocker);
            yield return null;
        }

        // ── 3. 다른 설치물 종류 ──────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 상자_용광로_주조기_조합기_언로더_레일_레버_하역장은_자기_칸과_바로_아래_지지_칸이_보호다()
        {
            // 평평한 갱도에 설치물을 줄줄이 놓는다. 칸 사이를 두 칸씩 띄워 보호 영역이 서로 안 겹치게 한다.
            var origin = Cell(30, TestDepth, 20);
            CellStage.FillMaterial(world, new Vector3Int(origin.x - 3, origin.y - 3, origin.z - 3), new Vector3Int(30, 8, 7), BlockType.WeakStone);
            CellStage.Room(world, origin, new Vector3Int(24, 2, 1), BlockType.WeakStone);
            world.FlushDirtyChunks();

            Inv.Add(ItemType.StorageBox, 1); Inv.Add(ItemType.Furnace, 1); Inv.Add(ItemType.Caster, 1); Inv.Add(ItemType.Combiner, 1);
            Inv.Add(ItemType.Unloader, 1); Inv.Add(ItemType.Lever, 1); Inv.Add(ItemType.Dock, 1); Inv.Add(ItemType.Rail, 2);

            var boxCell = origin + Vector3Int.right * 0;
            var furnaceCell = origin + Vector3Int.right * 3;
            var casterCell = origin + Vector3Int.right * 6;
            var combinerCell = origin + Vector3Int.right * 9;
            var unloaderCell = origin + Vector3Int.right * 12;
            var railCell = origin + Vector3Int.right * 15;
            var leverCell = railCell + Vector3Int.right * 1;
            var dockCell = railCell + Vector3Int.right * -1;

            var placed = new List<(string name, Vector3Int cell)>();
            Assert.IsNotNull(Yard.InstallBox(boxCell), "무대: 상자"); placed.Add(("상자", boxCell));
            Assert.IsNotNull(Yard.InstallFurnace(furnaceCell), "무대: 용광로"); placed.Add(("용광로", furnaceCell));
            Assert.IsNotNull(Yard.InstallCaster(casterCell), "무대: 주조기"); placed.Add(("주조기", casterCell));
            Assert.IsNotNull(Yard.InstallCombiner(combinerCell), "무대: 조합기"); placed.Add(("조합기", combinerCell));
            Assert.IsNotNull(Yard.InstallUnloader(unloaderCell, Facing.North), "무대: 언로더"); placed.Add(("언로더", unloaderCell));
            Assert.IsTrue(Yard.PlaceRail(railCell, RailKind.Flat, Facing.East), "무대: 레일"); placed.Add(("레일", railCell));
            Assert.IsNotNull(Yard.InstallLever(leverCell, Facing.West), "무대: 레버"); placed.Add(("레버", leverCell));
            Assert.IsNotNull(Yard.InstallDock(dockCell, Facing.East, DockMode.Unload), "무대: 하역장"); placed.Add(("하역장", dockCell));

            var sb = new StringBuilder("[검증] 설치물 종류별 보호 칸 (자기 칸 / 아래 지지 칸 / 위 칸 / 두 칸 아래)" + System.Environment.NewLine);
            foreach (var (name, cell) in placed)
            {
                bool self = Yard.IsCellProtected(cell);
                bool below = Yard.IsCellProtected(cell + Vector3Int.down);
                bool above = Yard.IsCellProtected(cell + Vector3Int.up);
                bool below2 = Yard.IsCellProtected(cell + Vector3Int.down * 2);
                sb.AppendLine($"        {name,-4} {cell}: {self} / {below} / {above} / {below2}");
                Assert.IsTrue(self, $"{name}: 자기 칸이 보호가 아니다");
                Assert.IsTrue(below, $"{name}: 바로 아래 지지 칸이 보호가 아니다");
                Assert.IsFalse(above, $"{name}: 위 칸까지 보호다 (위 칸에 설치물이 없다)");
                Assert.IsFalse(below2, $"{name}: 두 칸 아래까지 보호다");
            }
            Debug.Log(sb.ToString());

            // 옆 칸(설치물이 없는 칸)은 보호가 아니다
            Assert.IsFalse(Yard.IsCellProtected(origin + new Vector3Int(1, 0, 0)));
            Assert.IsFalse(Yard.IsCellProtected(origin + new Vector3Int(1, -1, 0)));
            Assert.IsFalse(Yard.IsCellProtected(origin + new Vector3Int(0, 0, 1)));
            yield return null;
        }

        [UnityTest]
        public IEnumerator 상자와_용광로_갱도_벽을_드릴로_파도_자기_칸과_지지_칸은_안_깎인다()
        {
            // 같은 모양의 방 둘 — 하나는 보호 있이, 하나는 대조군(보호 없이)
            (Vector3Int boxCell, Vector3Int furnaceCell) Room(int z)
            {
                var origin = Cell(30, TestDepth, z);
                CellStage.FillMaterial(world, new Vector3Int(origin.x - 3, origin.y - 3, origin.z - 3), new Vector3Int(14, 8, 7), BlockType.WeakStone);
                CellStage.Room(world, origin, new Vector3Int(8, 2, 1), BlockType.WeakStone);
                world.FlushDirtyChunks();
                Inv.Add(ItemType.StorageBox, 1); Inv.Add(ItemType.Furnace, 1);
                var box = origin + Vector3Int.right * 3;
                var furnace = origin + Vector3Int.right * 4;
                Assert.IsNotNull(Yard.InstallBox(box), "무대: 상자");
                Assert.IsNotNull(Yard.InstallFurnace(furnace), "무대: 용광로");
                return (box, furnace);
            }

            var (boxCell, furnaceCell) = Room(20);
            var (controlBox, controlFurnace) = Room(28);
            var owned = new List<OwnedSnapshot> { Own(boxCell), Own(furnaceCell) };
            var controlOwned = new List<OwnedSnapshot> { Own(controlBox), Own(controlFurnace) };
            var before = (ushort[])world.Field.Density.Clone();
            MiningRig.Equip(b, PickaxeTier.Drill);
            miner.Protection = Yard;

            DigWall(boxCell, 80);
            int changedProtected = ChangedSince(owned);
            int outside = ChangedOutside(before, owned);

            miner.Protection = null;
            DigWall(controlBox, 80);
            int control = ChangedSince(controlOwned);
            Debug.Log($"[검증] 상자·용광로 보호: 보호 표본 중 바뀐 것 {changedProtected}, 보호 밖에서 바뀐 표본 {outside}, 대조군(보호 끈 같은 방) {control}");
            Assert.AreEqual(0, changedProtected, "상자·용광로 칸 또는 그 지지 칸이 깎였다");
            Assert.Greater(outside, 20, "인접 지형이 안 깎였다");
            Assert.Greater(control, 0, "대조군이 안 깎인다 — 구가 안 닿는 무대");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 광산_윗면의_판매기도_보호되고_추출기는_자기_칸과_지지_칸이_보호다()
        {
            // 판매기: 광산 윗면(y=0) 발자국 칸 — 아래 지지 칸은 y=-1
            Inv.Add(ItemType.Vendor, 1);
            var vendorCell = new Vector3Int(40, 0, 22);
            Assert.IsNotNull(Yard.InstallVendor(vendorCell), "무대: 광산 윗면 판매기");
            Assert.IsTrue(Yard.IsCellProtected(vendorCell));
            Assert.IsTrue(Yard.IsCellProtected(vendorCell + Vector3Int.down));
            Assert.IsFalse(Yard.IsCellProtected(vendorCell + Vector3Int.up));
            Assert.IsFalse(Yard.IsCellProtected(vendorCell + Vector3Int.down * 2));

            // 추출기: Extractor.CellOf(origin) 가 자기 칸, 그 아래(광맥 윗칸)가 지지 칸
            Assert.IsTrue(VeinStage.Find(world, out var origin, out var type), "월드에 광맥이 없다");
            Inv.Add(ItemType.ExtractorFixed, 1);
            var extractor = Yard.InstallExtractor(origin, type, ExtractorTier.Fixed);
            Assert.IsNotNull(extractor, "무대: 추출기");
            var cell = Extractor.CellOf(origin);
            Assert.IsTrue(Yard.IsCellProtected(cell), "추출기 자기 칸");
            Assert.IsTrue(Yard.IsCellProtected(cell + Vector3Int.down), "추출기 지지 칸(광맥 윗칸)");
            Assert.IsFalse(Yard.IsCellProtected(cell + Vector3Int.up));
            yield return null;
        }

        [UnityTest]
        public IEnumerator 입구_경사로_표면_추종_레일은_보호에서_빠진다()
        {
            // 표면 추종 레일은 경사로 박스(프리미티브)가 받친다 — 밀도 지형을 지킬 이유가 없다. 복원 경로(판정 없음)로 놓는다.
            int z = (int)SurfaceWorld.LaneZ;
            var rampCell = RailNetwork.SurfaceRampCell(5, z);
            Assert.IsTrue(Yard.RestoreRail(rampCell, RailKind.SurfaceRamp, Facing.East), "무대: 표면 추종 레일");
            Assert.IsTrue(Yard.Rails.Has(rampCell));
            Assert.IsFalse(Yard.IsCellProtected(rampCell), "표면 추종 레일 칸이 보호다");
            Assert.IsFalse(Yard.IsCellProtected(rampCell + Vector3Int.down), "표면 추종 레일의 아래 칸이 보호다");

            // 같은 방법으로 놓은 일반 레일은 보호다
            var plain = Cell(40, TestDepth, 50);
            Assert.IsTrue(Yard.RestoreRail(plain, RailKind.Flat, Facing.East));
            Assert.IsTrue(Yard.IsCellProtected(plain));
            Assert.IsTrue(Yard.IsCellProtected(plain + Vector3Int.down));
            yield return null;
        }

        // ── 4. 비용 ──────────────────────────────────────────────────────────

        static double Median(List<double> values)
        {
            values.Sort();
            return values[values.Count / 2];
        }

        /// <summary>
        /// 보호 평가의 비용: (a) IsCellProtected 호출 하나, (b) 굴착 한 틱이 묻는 칸 수(구가 걸치는 칸 상자 5x5x5)만큼, (c) 같은 갱도를 보호 있이/없이 팔 때 틱 시간의 중앙값(곡괭이·드릴 각각).
        /// 설치물은 벨트 500개 — 사전 조회가 가장 많이 걸리는 규모다. **단언은 (b) 한 틱분이 0.5ms 안이라는 것 하나뿐이다**(CPU 를 나눠 쓰는 병렬 실행에서도 안 튀는 값).
        /// (c) 의 A/B 중앙값은 로그로만 남긴다 — 실측값은 DEVLOG 몫이다.
        /// </summary>
        [UnityTest]
        public IEnumerator 보호_평가의_호출_비용은_틱당_0_5ms_안이고_곡괭이와_드릴_굴착_틱_비용을_로그로_잰다()
        {
            // 벨트 500개: 폭 1 갱도 25칸 x 20줄 (깊이 12~30, 3칸 간격 — 굴착 무대(깊이 6)·입구 트렌치와 안 겹친다). 보호 평가가 걸러야 하는 밀도를 만든다
            const int rows = 20, perRow = 25;
            int placed = 0;
            for (int r = 0; r < rows; r++)
            {
                var first = Cell(20, 12 + (r % 4) * 6, 2 + r * 3);
                CellStage.Room(world, first, new Vector3Int(perRow, 2, 1), BlockType.WeakStone);
                for (int i = 0; i < perRow; i++)
                    if (Net.Place(first + Vector3Int.right * i, ConveyorKind.Straight, Facing.East, true) >= 0) placed++;
            }
            world.FlushDirtyChunks();
            Assert.GreaterOrEqual(placed, 400, "무대: 벨트를 충분히 못 깔았다");

            // (a)+(b) IsCellProtected 호출 비용 — 벨트 줄 한가운데(칸 (30, 깊이 12, 38))를 중심으로 한 5x5x5
            var cells = new List<Vector3Int>();
            for (int dx = -2; dx <= 2; dx++) for (int dy = -2; dy <= 2; dy++) for (int dz = -2; dz <= 2; dz++)
                cells.Add(new Vector3Int(30 + dx, Cell(0, 12, 0).y + dy, 38 + dz));
            for (int w = 0; w < 200; w++) foreach (var c in cells) Yard.IsCellProtected(c);   // 워밍업
            const int rounds = 2000;
            var sw = Stopwatch.StartNew();
            int hits = 0;
            for (int r = 0; r < rounds; r++) foreach (var c in cells) if (Yard.IsCellProtected(c)) hits++;
            sw.Stop();
            double perCallNs = sw.Elapsed.TotalMilliseconds * 1e6 / (rounds * cells.Count);
            double perTickMs = sw.Elapsed.TotalMilliseconds / rounds;

            // (c) 같은 모양의 갱도를 보호 있이/없이 판다 — 곡괭이(반지름 0.8)와 드릴(1.6) 둘 다. 순서를 맞바꿔(없음·있음·있음·없음) 앞뒤 순서 편향(JIT·캐시)을 상쇄한다.
            // 틱 시간 = 깎기 틱(Tick) 만의 것과, 그 틱이 더럽힌 청크를 다시 만드는 것(FlushDirtyChunks — 게임에서는 프레임 끝에 한다)까지 합친 것을 따로 잰다.
            // **이 A/B 는 로그만 남긴다**(단언 없음): 두 갱도의 중앙값 비교는 다른 Unity 가 CPU 를 나눠 쓰면 몇십 % 튀어 오탐한다. 믿을 수 있는 가드는 위 (a)+(b)의 호출 비용 단언이다.
            var tickOnly = new Dictionary<(PickaxeTier, bool), List<double>>();
            var tickAndMesh = new Dictionary<(PickaxeTier, bool), List<double>>();
            foreach (var tool in new[] { PickaxeTier.Wood, PickaxeTier.Drill })
            foreach (var prot in new[] { false, true })
            {
                tickOnly[(tool, prot)] = new List<double>();
                tickAndMesh[(tool, prot)] = new List<double>();
            }
            void Dig(PickaxeTier tool, bool withProtection, int zBase)
            {
                var first = Cell(40, TestDepth, zBase);
                CellStage.FillMaterial(world, new Vector3Int(38, first.y - 3, zBase - 4), new Vector3Int(20, 8, 9), BlockType.WeakStone);
                CellStage.Room(world, first, new Vector3Int(2, 2, 1), BlockType.WeakStone);   // 눈이 들어갈 방 — 그 앞 +x 벽을 판다
                world.FlushDirtyChunks();
                MiningRig.Equip(b, tool);
                miner.Protection = withProtection ? (IProtectionSource)Yard : null;
                var eye = new Vector3(first.x + 0.5f, first.y + 1.2f, zBase + 0.5f);
                var pilot = new MiningRig.Pilot(b, eye, Vector3.right, 1.5f);
                var swTick = new Stopwatch();
                var swMesh = new Stopwatch();
                for (int t = 0; t < 160; t++)
                {
                    pilot.Follow();
                    int ticksBefore = miner.CarveTickCount;
                    swTick.Restart();
                    miner.Tick(true, MiningRig.TickDt);
                    swTick.Stop();
                    swMesh.Restart();
                    world.FlushDirtyChunks();
                    swMesh.Stop();
                    if (miner.CarveTickCount == ticksBefore) continue;   // 깎기 틱이 안 돈 호출(조준 없음 등)은 뺀다
                    tickOnly[(tool, withProtection)].Add(swTick.Elapsed.TotalMilliseconds);
                    tickAndMesh[(tool, withProtection)].Add(swTick.Elapsed.TotalMilliseconds + swMesh.Elapsed.TotalMilliseconds);
                }
            }
            Dig(PickaxeTier.Wood, false, 8);
            Dig(PickaxeTier.Wood, true, 15);
            Dig(PickaxeTier.Wood, true, 22);
            Dig(PickaxeTier.Wood, false, 29);
            Dig(PickaxeTier.Drill, false, 36);
            Dig(PickaxeTier.Drill, true, 43);
            Dig(PickaxeTier.Drill, true, 50);
            Dig(PickaxeTier.Drill, false, 57);

            var report = new StringBuilder($"[성능] IsCellProtected: 설치물 {Net.Count}개(벨트) 기준 호출 하나 {perCallNs:0}ns, 5x5x5 = {cells.Count}칸 한 틱분 {perTickMs * 1000:0.0}us (참 {hits / rounds}칸/틱)" + System.Environment.NewLine);
            foreach (var tool in new[] { PickaxeTier.Wood, PickaxeTier.Drill })
            {
                double tickWithout = Median(tickOnly[(tool, false)]), tickWith = Median(tickOnly[(tool, true)]);
                double fullWithout = Median(tickAndMesh[(tool, false)]), fullWith = Median(tickAndMesh[(tool, true)]);
                report.AppendLine($"       {tool} 깎기 틱 {tickOnly[(tool, false)].Count}+{tickOnly[(tool, true)].Count}회 중앙값 — 깎기 계산만: 보호 없음 {tickWithout * 1000:0.0}us / 있음 {tickWith * 1000:0.0}us (차 {(tickWith - tickWithout) * 1000:0.0}us, {(tickWithout > 0 ? (tickWith / tickWithout - 1) * 100 : 0):0}%)" +
                                  $" / 깎기 + 재메쉬: 없음 {fullWithout:0.000}ms / 있음 {fullWith:0.000}ms (차 {(fullWith - fullWithout) * 1000:0}us, {(fullWithout > 0 ? (fullWith / fullWithout - 1) * 100 : 0):0.0}%)");
                Assert.Greater(tickOnly[(tool, false)].Count, 20, $"무대({tool}): 깎기 틱이 너무 적다");
                Assert.Greater(tickOnly[(tool, true)].Count, 20, $"무대({tool}): 깎기 틱이 너무 적다");
            }
            Debug.Log(report.ToString());
            Assert.Less(perTickMs, 0.5, "보호 평가가 한 틱에 0.5ms 이상 걸린다");
            yield return null;
        }
    }
}
