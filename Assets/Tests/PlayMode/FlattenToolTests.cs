using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Save;
using ProjectMine.UI;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;
using MiningBlocker = ProjectMine.Player.MiningBlocker;
using MiningBlockerText = ProjectMine.Player.MiningBlockerText;
using PlayerMiner = ProjectMine.Player.PlayerMiner;
using SurfaceInteractor = ProjectMine.Player.SurfaceInteractor;

namespace ProjectMine.Tests
{
    /// <summary>
    /// B-2 평탄화 도구 — 핫바에서 고르고 우클릭으로 쓴다. 코어는 EditMode FlattenerTests가 검증한다.
    ///  - 조준 칸을 설치 가능 상태로 만든다 → 같은 곳을 다시 겨누면 **같은 칸**이고 설치가 허용된다 (왕복)
    ///  - 광석을 깎으면 굴착과 같은 누적기로 얻고, 인벤이 가득이면 광석 칸을 거부한다. 암반·광맥·바닥·설치물·서 있는 자리는 사유와 함께 거부한다
    ///  - 고스트가 초록이면 우클릭으로 다듬고 빨강이면 거부한다
    ///  - 우클릭 홀드: 경사를 계단으로 / 사이 칸 높이 보간 / 프레임당 상한 / 정지 카메라 폭주 방지 / 45° 비탈 흔들림 거르기
    ///  - 도구는 소모하지 않고, 세이브를 왕복해도 바닥·재질·선택이 남는다
    /// 무대는 깊이 20 의 약한 돌 방이다 — 방 둘레 재질을 약한 돌로 통일해 광석·암반이 측정에 안 섞인다. 설치는 입력 메서드를 직접 부른다(Update 를 안 돌린다).
    /// </summary>
    public class FlattenToolTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        string savePath;

        VoxelWorld World => bootstrap.World;
        DensityField Field => bootstrap.World.Field;
        MachineYard Yard => bootstrap.Yard;
        ConveyorNetwork Net => bootstrap.Yard.Conveyors;
        RailNetwork Rails => bootstrap.Yard.Rails;
        Inventory Inv => bootstrap.Inventory;
        Hotbar Bar => bootstrap.Hotbar;
        SurfaceInteractor Interactor => bootstrap.Interactor;
        PlayerMiner Miner => bootstrap.Miner;

        const int FloorDepth = 20;
        static readonly int Floor = WorldSettings.YOfDepth(FloorDepth);                       // 바닥 평면 y = -21 (칸 y = -21 의 아래가 바닥)
        static readonly Vector3Int RoomMin = new Vector3Int(10, Floor, 10);
        static readonly Vector3Int RoomSize = new Vector3Int(18, 10, 10);                      // x 10~27, z 10~19, 칸 y -21 ~ -12

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            savePath = Path.Combine(Path.GetTempPath(), $"projectmine-flatten-{Random.Range(100000, 999999)}.json");
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            bootstrap.PlayerController.enabled = false;
            bootstrap.Miner.enabled = false;        // Tick 은 직접 부른다
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;   // 입력 대신 메서드를 직접 부른다
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
            bootstrap.Yard.enabled = false;
            bootstrap.Miner.pickaxe = PickaxeTier.Steel;   // 약한 돌을 깎는 데 모자라지 않게
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            TerrainFlattener.SecondsPerWork = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            if (savePath != null && File.Exists(savePath)) File.Delete(savePath);
            yield return null;
        }

        // ── 무대 ─────────────────────────────────────────────────────────────

        /// <summary>균질한 약한 돌 방: 둘레 재질을 통일하고, 방 안을 비우고, 바로 아래 한 층을 정수 평면 바닥으로 채운다.</summary>
        void BuildRoom()
        {
            CellStage.FillMaterial(World, new Vector3Int(RoomMin.x - 1, Floor - 3, RoomMin.z - 1),
                                   new Vector3Int(RoomSize.x + 2, RoomSize.y + 4, RoomSize.z + 2), BlockType.WeakStone);
            CellStage.Room(World, RoomMin, RoomSize, BlockType.WeakStone);
            World.FlushDirtyChunks();
        }

        /// <summary>도구를 0번 칸에 넣고 든다.</summary>
        void HoldTool()
        {
            Inv.SetSlot(0, ItemType.Flattener, 1);
            Bar.Select(0);
        }

        void Hold(ItemType type, int count = 5)
        {
            Inv.SetSlot(1, type, count);
            Bar.Select(1);
        }

        /// <summary>플레이어를 칸 한가운데 발바닥 높이로 세우고 facing 을 본다 (칸을 비우지 않는다 — AimRig.Stand 와 다르다).</summary>
        void StandAt(Vector3Int cell, Facing facing = Facing.East)
        {
            bootstrap.PlayerController.transform.position = new Vector3(cell.x + 0.5f, cell.y + 0.02f, cell.z + 0.5f);
            bootstrap.PlayerController.RestoreLook((int)facing * 90f, 0f);
            Miner.Tick(false, 0f);
        }

        /// <summary>칸 바닥 한가운데를 겨눈다 (눈 위치는 그대로).</summary>
        void LookAtFloor(Vector3Int cell) => AimRig.LookAtFloor(bootstrap, cell);

        Vector3Int Aimed()
        {
            Assert.IsTrue(Interactor.TryGetAimCell(out var cell), "조준 칸이 없다 — 무대 문제");
            return cell;
        }

        /// <summary>우클릭 한 번. 지형이 실제로 바뀐 칸 수의 변화를 돌려준다.</summary>
        int Press()
        {
            int before = Interactor.flattenedCells;
            Interactor.HandleFlatten();
            World.FlushDirtyChunks();
            return Interactor.flattenedCells - before;
        }

        string Hud => bootstrap.Hud.BlockerText;

        /// <summary>칸 8표본의 밀도를 d(0~1)로, 재질을 mat 으로 쓴다.</summary>
        void SetCell(Vector3Int cell, float d, BlockType mat)
        {
            PlacementGround.Base(cell, out int i0, out int j0, out int k0);
            ushort value = DensityScale.FromFloat(d);
            for (int dk = 0; dk < 2; dk++)
            for (int dj = 0; dj < 2; dj++)
            for (int di = 0; di < 2; di++)
            {
                int n = DensityField.Index(i0 + di, j0 + dj, k0 + dk);
                Field.Density[n] = value;
                Field.Material[n] = (byte)mat;
            }
            World.MarkDirtyRange(i0, j0, k0, i0 + 1, j0 + 1, k0 + 1);
        }

        /// <summary>칸 상자 [min, min+size) 의 표본 (밀도, 재질)을 통째로 복사한다 — 거부가 지형을 하나도 안 바꿨는지 비교용.</summary>
        (ushort[] density, byte[] material) Snapshot(Vector3Int min, Vector3Int size)
        {
            var d = new List<ushort>();
            var m = new List<byte>();
            for (int x = min.x; x < min.x + size.x; x++)
            for (int y = min.y; y < min.y + size.y; y++)
            for (int z = min.z; z < min.z + size.z; z++)
            {
                PlacementGround.Base(new Vector3Int(x, y, z), out int i0, out int j0, out int k0);
                for (int dk = 0; dk < 2; dk++)
                for (int dj = 0; dj < 2; dj++)
                for (int di = 0; di < 2; di++)
                {
                    int n = DensityField.Index(i0 + di, j0 + dj, k0 + dk);
                    d.Add(Field.Density[n]);
                    m.Add(Field.Material[n]);
                }
            }
            return (d.ToArray(), m.ToArray());
        }

        static bool SameSnapshot((ushort[] density, byte[] material) a, (ushort[] density, byte[] material) b) =>
            a.density.SequenceEqual(b.density) && a.material.SequenceEqual(b.material);

        /// <summary>칸 안 표본 8개가 전부 공기(밀도 &lt; Iso)인가.</summary>
        bool AllAir(Vector3Int cell)
        {
            PlacementGround.Base(cell, out int i0, out int j0, out int k0);
            for (int dk = 0; dk < 2; dk++)
            for (int dj = 0; dj < 2; dj++)
            for (int di = 0; di < 2; di++)
                if (Field.DensityAt(i0 + di, j0 + dj, k0 + dk) >= DensityScale.Iso) return false;
            return true;
        }

        static string CellText(Vector3Int c) => $"({c.x},{c.y},{c.z})";

        // ── 1. 조준 칸을 설치 가능 상태로 ────────────────────────────────────

        public enum Shape { Slope15, Slope30, Pit, Bump10, HalfFill, Notch }

        void Deform(Shape shape, Vector3Int cell)
        {
            switch (shape)
            {
                case Shape.Slope15: CellStage.Slope(World, cell, Facing.East, 0.27f); break;
                case Shape.Slope30: CellStage.Slope(World, cell, Facing.East, 0.58f); break;
                case Shape.Pit:
                    for (int column = 0; column < 4; column++) CellStage.Bump(World, cell, column, -0.4f);
                    break;
                case Shape.Bump10:
                    for (int column = 0; column < 4; column++) CellStage.Bump(World, cell, column, 0.1f);
                    break;
                case Shape.HalfFill: CellStage.HalfFill(World, cell, 0.3f); break;
                case Shape.Notch: CellStage.Notch(World, cell, 2); break;
            }
        }

        [UnityTest]
        public IEnumerator 평탄화는_조준_칸을_설치_가능_상태로_만들고_다시_겨눠도_같은_칸이다([ValueSource(nameof(AllShapes))] Shape shape)
        {
            BuildRoom();
            HoldTool();
            var target = new Vector3Int(18, Floor, 15);
            Deform(shape, target);
            World.FlushDirtyChunks();
            StandAt(target + Vector3Int.left * 4);
            LookAtFloor(target);

            var aimed = Aimed();
            var before = PlacementGround.Evaluate(Field, aimed, out float deviation);
            Interactor.TryGetPlan(out var plan);
            Assert.IsTrue(plan.Allowed, $"{shape}: 도구가 거부했다 — {plan.Reason}");
            Assert.IsFalse(plan.Flatten.AlreadyFlat, $"{shape}: 모양이 이미 평평해서 시험이 못 된다");

            int changedCells = Press();
            Assert.AreEqual(1, changedCells, $"{shape}: 우클릭 한 번이 한 칸을 안 바꿨다 ({Hud})");

            // 바닥 평면 ±0.02 (독립 오라클), 칸 + 위 칸 표본 전부 공기, 지지 판정 통과
            var heights = CellStage.FloorHeights(World, aimed);
            float worst = heights.Max(h => Mathf.Abs(h - aimed.y));
            var after = PlacementGround.Evaluate(Field, aimed);
            Assert.AreEqual(PlacementGround.Verdict.Ok, after, $"{shape}: 평탄화한 칸이 지지 판정을 못 넘는다");
            Assert.LessOrEqual(worst, 0.02f, $"{shape}: 바닥 높이가 평면에서 {worst:0.000}m 어긋난다");
            Assert.IsTrue(AllAir(aimed), $"{shape}: 칸 안이 안 비었다");
            Assert.IsTrue(AllAir(aimed + Vector3Int.up), $"{shape}: 위 칸이 안 비었다");

            // 설치물이 놓인다 — 컨베이어(망)와 상자(MachineYard) 둘 다 같은 판정
            Assert.IsTrue(Net.CanPlace(aimed, out string why1), $"{shape}: 컨베이어가 거부된다 — {why1}");
            Assert.IsTrue(Yard.CanInstallBox(aimed, out string why2), $"{shape}: 상자가 거부된다 — {why2}");

            // 왕복: 같은 곳을 다시 겨누면 같은 칸, 설치가 허용된다
            StandAt(target + Vector3Int.left * 4);
            LookAtFloor(target);
            Assert.AreEqual(aimed, Aimed(), $"{shape}: 평탄화한 뒤 다시 겨눈 칸이 달라졌다");
            Hold(ItemType.ConveyorStraight);
            Interactor.TryGetPlan(out var beltPlan);
            Assert.IsTrue(beltPlan.Allowed, $"{shape}: 평탄화 뒤 컨베이어 계획이 거부된다 — {beltPlan.Reason}");

            Debug.Log($"[검증] 평탄화 → 설치 가능 ({shape}): 조준 {CellText(aimed)} 전 판정 {before}({deviation:0.000}m) → 바닥 높이 어긋남 최대 {worst:0.0000}m, " +
                      $"깎임 {plan.Flatten.CarvedSamples}표본/채움 {plan.Flatten.FilledSamples}표본, 컨베이어·상자 OK, 재조준 같은 칸");
            yield return null;
        }

        static IEnumerable<Shape> AllShapes() => (Shape[])System.Enum.GetValues(typeof(Shape));

        [UnityTest]
        public IEnumerator 울퉁불퉁한_칸은_설치가_거부되고_사유가_평탄화를_가리키고_다듬은_뒤엔_놓인다()
        {
            BuildRoom();
            var target = new Vector3Int(18, Floor, 15);
            CellStage.HalfFill(World, target, 0.3f);   // 등치면이 0.107m 솟은 바닥 (Uneven)
            World.FlushDirtyChunks();
            StandAt(target + Vector3Int.left * 4);
            LookAtFloor(target);
            Assert.AreEqual(target, Aimed());

            // (1) 컨베이어를 든 채 Q — 거부 + 사유. 사유는 상시 안내에도 뜬다
            Hold(ItemType.ConveyorStraight);
            Interactor.TryGetPlan(out var plan);
            string hint = Interactor.PlacementHint();
            Interactor.HandlePlace();
            string pressNotice = Hud;
            Assert.IsFalse(plan.Allowed);
            Assert.AreEqual(PlacementGround.UnevenReason, plan.Reason);
            StringAssert.Contains("평탄화 도구로 다듬을 수 있다", plan.Reason);
            StringAssert.Contains(PlacementGround.UnevenReason, hint, "상시 안내가 사유를 안 보여 준다");
            StringAssert.Contains(PlacementGround.UnevenReason, pressNotice, "Q 가 사유를 안 띄웠다");
            Assert.IsFalse(Net.Has(target));

            // (2) 도구로 다듬는다
            HoldTool();
            Assert.AreEqual(1, Press(), "도구가 칸을 안 다듬었다");

            // (3) 같은 곳을 다시 겨눠 컨베이어 — 같은 칸이고 놓인다
            StandAt(target + Vector3Int.left * 4);
            LookAtFloor(target);
            Assert.AreEqual(target, Aimed(), "다듬은 뒤 겨눈 칸이 달라졌다");
            Hold(ItemType.ConveyorStraight);
            Interactor.HandlePlace();
            Assert.IsTrue(Net.Has(target), $"평탄화한 칸에 컨베이어가 안 놓였다 — {Hud}");

            Debug.Log($"[검증] 울퉁불퉁 → 거부(\"{plan.Reason}\") → 평탄화 → 재조준 같은 칸 {CellText(target)} → 컨베이어 설치");
            yield return null;
        }

        // ── 2. 광석 ──────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 광석을_깎으면_굴착과_같은_누적기로_얻고_소수_몫은_다음_칸에_이어진다()
        {
            BuildRoom();
            HoldTool();
            Inv.Clear();
            Inv.SetSlot(0, ItemType.Flattener, 1);
            Bar.Select(0);

            // 두 칸의 위 칸(c+1)에 구리 광석 덩어리 — 부피 0.6 / 0.7 m³ (표본 8개 x 0.125 x 밀도)
            var first = new Vector3Int(16, Floor, 15);
            var second = new Vector3Int(18, Floor, 15);
            SetCell(first + Vector3Int.up, 0.6f, BlockType.CopperOre);
            SetCell(second + Vector3Int.up, 0.7f, BlockType.CopperOre);
            World.FlushDirtyChunks();

            // 첫 칸: 0.6m³ → 아이템 0개, 소수 0.6 이 공용 누적기에 남는다
            StandAt(new Vector3Int(14, Floor, 15));
            LookAtFloor(first);
            Assert.AreEqual(first, Aimed());
            Interactor.TryGetPlan(out var plan1);
            float volume1 = plan1.Flatten.RemovedByMaterial[(int)BlockType.CopperOre];
            Assert.AreEqual(0.6f, volume1, 0.01f, "무대: 깎일 구리 부피");
            Assert.IsTrue(plan1.Allowed, plan1.Reason);
            Assert.AreEqual("[우클릭] 평탄화 도구", Interactor.PlacementHint(), "0.6m³ 는 아이템이 안 나오니 안내에 광석 수가 없다");
            int copperBefore = Inv.TotalCount(ItemType.CopperOre);
            float remBefore = Miner.Ore.Remainder(BlockType.CopperOre);
            Assert.AreEqual(1, Press());
            int gained1 = Inv.TotalCount(ItemType.CopperOre) - copperBefore;
            float rem1 = Miner.Ore.Remainder(BlockType.CopperOre);

            // 둘째 칸: 0.7m³ → 누적 1.3 → 아이템 1개, 소수 0.3
            LookAtFloor(second);
            Assert.AreEqual(second, Aimed());
            Interactor.TryGetPlan(out var plan2);
            float volume2 = plan2.Flatten.RemovedByMaterial[(int)BlockType.CopperOre];
            Assert.AreEqual(1, plan2.Flatten.PredictedOreItems, "예측: 누적 0.6 + 0.7 = 1.3 → 1개");
            StringAssert.Contains("광석 +1", Interactor.PlacementHint() ?? "", "광석이 나오는 칸인데 안내가 말이 없다");
            Assert.AreEqual(1, Press());
            int gained2 = Inv.TotalCount(ItemType.CopperOre) - copperBefore - gained1;
            float rem2 = Miner.Ore.Remainder(BlockType.CopperOre);

            Debug.Log($"[검증] 평탄화 광석 회계 (공용 누적기): 첫 칸 {volume1:0.000}m³ → 아이템 {gained1}, 잔여 {remBefore:0.000}→{rem1:0.000} / 둘째 칸 {volume2:0.000}m³ → 아이템 {gained2}, 잔여 →{rem2:0.000} (누계 {Interactor.flattenedOreItems})");
            Assert.AreEqual(0, gained1, "0.6m³ 로 아이템이 나왔다");
            Assert.AreEqual(remBefore + volume1, rem1, 1e-3f);
            Assert.AreEqual(1, gained2, "누적 1.3m³ 에 아이템 1개");
            Assert.AreEqual(rem1 + volume2 - 1f, rem2, 1e-3f, "소수 몫이 이어지지 않았다");
            Assert.AreEqual(1, Interactor.flattenedOreItems);
            StringAssert.Contains("광석 +1", Hud, "쓴 뒤 결과 안내");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 인벤이_가득하면_광석이_있는_칸은_거부되고_지형은_그대로이며_광석이_없는_칸은_된다()
        {
            BuildRoom();
            HoldTool();
            var withOre = new Vector3Int(16, Floor, 15);
            var plain = new Vector3Int(18, Floor, 15);
            SetCell(withOre + Vector3Int.up, 1f, BlockType.CopperOre);
            CellStage.HalfFill(World, plain, 0.3f);
            World.FlushDirtyChunks();

            Inv.Add(ItemType.CopperOre, Inv.Capacity);
            Assert.AreEqual(0, Inv.RoomFor(ItemType.CopperOre), "무대: 구리 자리가 없어야 한다");
            var box = (min: new Vector3Int(15, Floor - 2, 13), size: new Vector3Int(5, 6, 5));
            var snapshot = Snapshot(box.min, box.size);

            StandAt(new Vector3Int(14, Floor, 15));
            LookAtFloor(withOre);
            Interactor.TryGetPlan(out var plan);
            Interactor.UpdateGhost();
            Assert.IsFalse(plan.Allowed);
            Assert.AreEqual(TerrainFlattener.InventoryFullReason, plan.Reason);
            Assert.IsTrue(Yard.Ghost.Visible && !Yard.Ghost.Allowed, "인벤 가득인데 고스트가 초록이다");
            Assert.AreEqual(TerrainFlattener.InventoryFullReason, Yard.Ghost.Reason);
            Assert.AreEqual(0, Press());
            Assert.AreEqual(TerrainFlattener.InventoryFullReason, Hud);
            Assert.IsTrue(SameSnapshot(snapshot, Snapshot(box.min, box.size)), "거부된 평탄화가 지형을 바꿨다");
            Assert.AreEqual(0, Interactor.flattenedOreItems);

            // 광석이 없는 칸은 인벤이 가득이어도 다듬는다
            LookAtFloor(plain);
            Interactor.TryGetPlan(out var plainPlan);
            Assert.IsTrue(plainPlan.Allowed, plainPlan.Reason);
            Assert.AreEqual(1, Press(), "광석 없는 칸이 인벤 가득 때문에 거부됐다");

            Debug.Log($"[검증] 인벤 가득: 광석 칸 거부(\"{plan.Reason}\", 지형 {snapshot.density.Length}표본 불변, 고스트 빨강) / 광석 없는 칸은 평탄화됨");
            yield return null;
        }

        // ── 3. 못 다듬는 것 ──────────────────────────────────────────────────

        public struct HardCase
        {
            public string Name;
            public BlockType Material;
            public PickaxeTier Tier;
            public string Expected;
            public override string ToString() => Name;
        }

        static IEnumerable<HardCase> HardCases()
        {
            yield return new HardCase { Name = "암반 A + 나무", Material = BlockType.BedrockA, Tier = PickaxeTier.Wood, Expected = MiningBlockerText.Of(MiningBlocker.TierTooLow, BlockType.BedrockA) };
            yield return new HardCase { Name = "암반 B + 철", Material = BlockType.BedrockB, Tier = PickaxeTier.Iron, Expected = MiningBlockerText.Of(MiningBlocker.TierTooLow, BlockType.BedrockB) };
            yield return new HardCase { Name = "암반 C + 강철", Material = BlockType.BedrockC, Tier = PickaxeTier.Steel, Expected = MiningBlockerText.Of(MiningBlocker.TierTooLow, BlockType.BedrockC) };
            yield return new HardCase { Name = "구리 광맥 + 드릴", Material = BlockType.CopperVein, Tier = PickaxeTier.Drill, Expected = TerrainFlattener.VeinReason };
            yield return new HardCase { Name = "맨 아래 바닥 + 드릴", Material = BlockType.BedrockBottom, Tier = PickaxeTier.Drill, Expected = TerrainFlattener.BottomReason };
        }

        [UnityTest]
        public IEnumerator 암반_광맥_맨_아래_바닥은_못_다듬고_사유를_말하며_지형은_그대로다([ValueSource(nameof(HardCases))] HardCase c)
        {
            BuildRoom();
            HoldTool();
            Miner.pickaxe = c.Tier;
            var target = new Vector3Int(18, Floor, 15);
            CellStage.HalfFill(World, target, 0.3f);                                   // 살짝 솟은 바닥 (깎아야 하는 표본이 있다)
            CellStage.FillMaterial(World, target, Vector3Int.one, c.Material);          // 그 칸의 재질이 못 다듬는 것
            World.FlushDirtyChunks();
            var box = (min: new Vector3Int(16, Floor - 2, 13), size: new Vector3Int(5, 6, 5));
            var snapshot = Snapshot(box.min, box.size);

            StandAt(target + Vector3Int.left * 4);
            LookAtFloor(target);
            Assert.AreEqual(target, Aimed());
            Interactor.TryGetPlan(out var plan);
            Interactor.UpdateGhost();
            Assert.IsFalse(plan.Allowed, $"{c.Name}: 도구가 허용했다");
            Assert.AreEqual(c.Expected, plan.Reason);
            Assert.IsTrue(Yard.Ghost.Visible && !Yard.Ghost.Allowed, $"{c.Name}: 고스트가 초록이다");
            Assert.AreEqual(c.Expected, Yard.Ghost.Reason);
            StringAssert.Contains(c.Expected, Interactor.PlacementHint(), $"{c.Name}: 상시 안내에 사유가 없다");

            Assert.AreEqual(0, Press());
            Assert.AreEqual(c.Expected, Hud, $"{c.Name}: 우클릭 사유");
            Assert.IsTrue(SameSnapshot(snapshot, Snapshot(box.min, box.size)), $"{c.Name}: 거부했는데 지형이 바뀌었다");

            // 대조군: 충분한 도구(드릴)이고 광맥·바닥이 아니면(암반) 다듬어진다
            if (!VeinDistribution.IsVein(c.Material) && c.Material != BlockType.BedrockBottom)
            {
                Miner.pickaxe = PickaxeTier.Drill;
                Interactor.TryGetPlan(out var control);
                Assert.IsTrue(control.Allowed, $"{c.Name}: 드릴로도 거부 — {control.Reason}");
                Assert.AreEqual(1, Press());
            }
            Debug.Log($"[검증] 못 다듬는 재질 — {c.Name}: \"{c.Expected}\" (고스트 빨강, 안내·우클릭 사유 같음, 지형 {snapshot.density.Length}표본 불변)");
            yield return null;
        }

        // ── 4. 서 있는 자리 · 설치물 · 지상/경사로 ───────────────────────────

        [UnityTest]
        public IEnumerator 서_있는_자리는_거부하고_비켜서면_다듬는다()
        {
            BuildRoom();
            HoldTool();
            var target = new Vector3Int(18, Floor, 15);
            for (int column = 0; column < 4; column++) CellStage.Bump(World, target, column, -0.4f);   // 바닥이 0.4m 내려앉은 칸
            World.FlushDirtyChunks();

            // 내려앉은 바닥 위에 발을 대고 서서(발 y = 바닥 -0.4) 발밑을 본다 → 채우면 몸에 고체가 생긴다
            bootstrap.PlayerController.transform.position = new Vector3(target.x + 0.5f, target.y - 0.4f, target.z + 0.5f);
            bootstrap.PlayerController.RestoreLook(90f, 80f);
            Miner.Tick(false, 0f);
            Assert.AreEqual(target, Aimed(), "무대: 발밑 조준 칸");
            Interactor.TryGetPlan(out var plan);
            Assert.IsFalse(plan.Allowed);
            Assert.AreEqual(TerrainFlattener.StandingSpotReason, plan.Reason);
            Assert.AreEqual(0, Press());
            Assert.AreEqual(TerrainFlattener.StandingSpotReason, Hud);

            // 한 칸 비켜서 같은 칸을 본다 → 된다 (멀리서 얕게 보면 구덩이 동쪽 비탈이 45° 에 걸려 "벽 앞 칸" 이 겨눠진다 — 아래 45° 시험의 이야기다. 가까이서 내려다본다)
            StandAt(target + Vector3Int.left);
            LookAtFloor(target);
            Assert.AreEqual(target, Aimed());
            Assert.AreEqual(1, Press(), $"비켜섰는데도 거부 — {Hud}");
            Debug.Log($"[검증] 서 있는 자리: 발밑 칸 \"{plan.Reason}\" → 한 칸 비켜 서면 평탄화");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 설치물이_있는_칸과_그_지지_칸은_거부한다_철거하면_풀린다()
        {
            BuildRoom();
            HoldTool();
            var belt = new Vector3Int(16, Floor, 15);
            var above = new Vector3Int(18, Floor, 15);
            // belt 칸에는 벨트가, above 칸 바로 위 칸에는 공중에 뜬 벨트가 있다 (평평한 방 바닥 — 벨트는 모델 API 로 놓는다. 위 칸은 아래 벨트에 얹어 놓은 뒤 아래 벨트만 걷는다)
            Assert.GreaterOrEqual(Net.Place(belt, ConveyorKind.Straight, Facing.East, true), 0, "무대: 컨베이어");
            Assert.GreaterOrEqual(Net.Place(above, ConveyorKind.Straight, Facing.East, true), 0, "무대: 아래 컨베이어");
            Assert.GreaterOrEqual(Net.Place(above + Vector3Int.up, ConveyorKind.Straight, Facing.East, true), 0, "무대: 위 칸 컨베이어");
            Assert.IsTrue(Net.Remove(above), "무대: 아래 컨베이어만 걷는다");
            World.FlushDirtyChunks();
            var box = (min: new Vector3Int(15, Floor - 2, 13), size: new Vector3Int(5, 6, 5));
            var snapshot = Snapshot(box.min, box.size);

            StandAt(new Vector3Int(14, Floor, 15));
            foreach (var (cell, label) in new[] { (belt, "벨트가 선 칸"), (above, "벨트 아래 지지 칸") })
            {
                LookAtFloor(cell);
                Assert.AreEqual(cell, Aimed(), label);
                Interactor.TryGetPlan(out var plan);
                Interactor.UpdateGhost();
                Assert.IsFalse(plan.Allowed, $"{label}: 평탄화가 설치물을 건드린다");
                Assert.AreEqual(TerrainFlattener.ProtectedReason, plan.Reason, label);
                Assert.IsTrue(Yard.Ghost.Visible && !Yard.Ghost.Allowed, $"{label}: 고스트가 초록이다");
                Assert.AreEqual(0, Press(), label);
                Assert.AreEqual(TerrainFlattener.ProtectedReason, Hud, label);
            }
            Assert.IsTrue(SameSnapshot(snapshot, Snapshot(box.min, box.size)), "거부했는데 지형이 바뀌었다");

            // 철거하면 풀린다 (바닥이 이미 평평해서 거부가 아니라 "이미 평평" 이다)
            Assert.IsTrue(Net.Remove(belt));
            LookAtFloor(belt);
            Interactor.TryGetPlan(out var after);
            Assert.IsTrue(after.Allowed, $"철거 뒤에도 거부 — {after.Reason}");
            Assert.IsTrue(after.Flatten.AlreadyFlat);
            Debug.Log($"[검증] 설치물 보호: 벨트 칸·벨트 아래 지지 칸 거부 \"{TerrainFlattener.ProtectedReason}\" (고스트 빨강, 지형 {snapshot.density.Length}표본 불변) → 철거하면 풀림");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 도구는_소모되지_않고_고스트와_안내가_쓰기_전후로_말이_맞다()
        {
            BuildRoom();
            HoldTool();
            Interactor.noticeHoldSeconds = 0f;   // 방금 쓴 결과 안내가 "(이미 평평)" 을 가리지 않게 (이 시험은 상시 안내 문구를 본다)
            var cells = new[] { new Vector3Int(15, Floor, 15), new Vector3Int(16, Floor, 15), new Vector3Int(17, Floor, 15) };
            foreach (var c in cells) CellStage.HalfFill(World, c, 0.3f);
            World.FlushDirtyChunks();
            StandAt(new Vector3Int(13, Floor, 15));

            int used = 0;
            foreach (var c in cells)
            {
                LookAtFloor(c);
                Interactor.UpdateGhost();
                Assert.IsTrue(Yard.Ghost.Visible && Yard.Ghost.Allowed, $"{CellText(c)}: 고스트가 초록이 아니다");
                Assert.AreEqual(c, Yard.Ghost.Cell);
                Assert.AreEqual(TerrainFlattener.FlattenClearHeight, Yard.Ghost.FlattenClearCells);
                Assert.AreEqual("[우클릭] 평탄화 도구", Interactor.PlacementHint());
                used += Press();
            }
            Assert.AreEqual(3, used);
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Flattener), "도구가 소모됐다");
            Assert.AreEqual(1, Inv.GetSlot(0).Count, "고른 칸의 개수가 줄었다");
            Assert.AreEqual(0, Bar.SelectedIndex, "쓰는 동안 선택이 풀렸다");

            // 이미 평평한 칸은 편집과 재메쉬 없이 "이미 평평하다"를 안내한다.
            int revision = World.Revision;
            LookAtFloor(cells[0]);
            Interactor.UpdateGhost();
            Assert.IsTrue(Yard.Ghost.Allowed);
            StringAssert.Contains("이미 평평", Interactor.PlacementHint());
            Assert.AreEqual(0, Press());
            Assert.AreEqual(SurfaceInteractor.FlattenAlreadyFlatNotice, Hud);
            Assert.AreEqual(revision, World.Revision, "이미 평평한 칸이 지형을 편집했다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 지상_평면과_입구_경사로를_겨누면_사유를_말하고_고스트가_빨갛다()
        {
            HoldTool();
            // 지상 평지 (x < 0): 눈을 지면 위 1.6m 에 두고 앞쪽 지면을 본다
            bootstrap.PlayerCamera.transform.SetPositionAndRotation(new Vector3(-6f, 1.6f, SurfaceWorld.LaneZ + 0.5f),
                                                                    Quaternion.LookRotation(new Vector3(-1f, -0.5f, 0f), Vector3.up));
            Miner.Tick(false, 0f);
            Assert.IsTrue(Interactor.TryGetAim(out var ground));
            Assert.AreEqual(SurfaceInteractor.AimSource.GroundPlane, ground.Source);
            Interactor.TryGetPlan(out var groundPlan);
            Interactor.UpdateGhost();
            Assert.IsFalse(groundPlan.Allowed);
            Assert.IsNull(groundPlan.Flatten);
            Assert.AreEqual(SurfaceInteractor.FlattenGroundReason, groundPlan.Reason);
            Assert.IsTrue(Yard.Ghost.Visible && !Yard.Ghost.Allowed);
            Assert.AreEqual(0, Press());
            Assert.AreEqual(SurfaceInteractor.FlattenGroundReason, Hud);

            // 입구 경사로 박스 위: 경사로 윗면 위에서 아래로 쏜다
            var ramp = bootstrap.Surface.EntranceRamp;
            Assert.IsNotNull(ramp, "입구 경사로 콜라이더가 없다");
            Assert.IsTrue(ramp.Raycast(new Ray(new Vector3(6.5f, 10f, 31.5f), Vector3.down), out var rampHit, 40f), "경사로 윗면을 못 맞혔다");
            Vector3 from = rampHit.point + Vector3.up * 2f;   // 윗면 위 2m — 사거리(5m) 안
            bootstrap.PlayerCamera.transform.SetPositionAndRotation(from, Quaternion.LookRotation(Vector3.down + Vector3.right * 0.01f, Vector3.right));
            Miner.Tick(false, 0f);
            Assert.IsTrue(Interactor.TryGetAim(out var rampAim));
            Assert.AreEqual(SurfaceInteractor.AimSource.EntranceRamp, rampAim.Source);
            Interactor.TryGetPlan(out var rampPlan);
            Assert.IsFalse(rampPlan.Allowed);
            Assert.AreEqual(TerrainFlattener.RampColumnReason, rampPlan.Reason);
            Assert.AreEqual(0, Press());
            Debug.Log($"[검증] 평탄화 거부 출처: 지상 \"{groundPlan.Reason}\" / 입구 경사로 \"{rampPlan.Reason}\" (둘 다 고스트 빨강, 지형 편집 0)");
            yield return null;
        }

        // ── 5. 실제 평탄화 입력 ─────────────────────────────────

        [UnityTest]
        public IEnumerator 평탄화는_Q를_무시하고_우클릭_홀드로_이어지며_철거_중에는_작동하지_않는다()
        {
            BuildRoom();
            HoldTool();
            var first = new Vector3Int(15, Floor, 15);
            var second = first + Vector3Int.right;
            var third = second + Vector3Int.right;
            foreach (var cell in new[] { first, second, third }) CellStage.HalfFill(World, cell, 0.3f);
            World.FlushDirtyChunks();
            StandAt(first + Vector3Int.left * 2);
            LookAtFloor(first);
            Assert.AreEqual(first, Aimed());
            int before = Interactor.flattenedCells;
            int revision = World.Revision;
            var settings = InputSystem.settings;
            var previousBackground = settings.backgroundBehavior;
            var previousEditorInput = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();
            keyboard.MakeCurrent();
            mouse.MakeCurrent();
            Interactor.enabled = true;
            try
            {
                void Right(bool down) => InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right, down));
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Q));
                yield return null;
                LookAtFloor(second);
                yield return null;
                Assert.AreEqual(before, Interactor.flattenedCells);
                Assert.AreEqual(revision, World.Revision);
                Assert.AreEqual(0, Bar.SelectedIndex);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());

                LookAtFloor(first);
                Right(true);
                yield return null;
                Assert.AreEqual(before + 1, Interactor.flattenedCells);
                LookAtFloor(second);
                yield return null;
                Assert.AreEqual(before + 2, Interactor.flattenedCells);
                Right(false);
                yield return null;

                LookAtFloor(third);
                Interactor.ToggleDemolitionMode();
                Right(true);
                yield return null;
                Assert.IsTrue(Interactor.DemolitionMode);
                Assert.AreEqual(before + 2, Interactor.flattenedCells);
                Interactor.ToggleDemolitionMode();
                yield return null;
                Assert.AreEqual(before + 2, Interactor.flattenedCells, "철거에서 시작한 우클릭은 평탄화 홀드로 이어지지 않는다");
                Right(false);
                yield return null;
                Right(true);
                yield return null;
                Assert.AreEqual(before + 3, Interactor.flattenedCells);
                Assert.AreEqual(1, Inv.GetSlot(0).Count);
            }
            finally
            {
                Interactor.enabled = false;
                InputSystem.RemoveDevice(mouse);
                InputSystem.RemoveDevice(keyboard);
                settings.backgroundBehavior = previousBackground;
                settings.editorInputBehaviorInPlayMode = previousEditorInput;
            }
        }

        // ── 6. 비탈 무대와 우클릭 홀드 ────────────────────────────────────────────

        const float SlopeStartX = 14.5f;
        const float Rise45 = 1f;
        const float Rise29 = 0.5543f;   // tan 29°

        /// <summary>비탈 윗면의 높이 — 방 안 x ≥ 14.5 에서 +x 쪽으로 rise 만큼 오른다 (그 앞은 평평한 방 바닥).</summary>
        static float SurfaceY(float rise, float x) => Floor + Mathf.Max(0f, rise * (x - SlopeStartX));

        /// <summary>방 바닥에 비탈을 얹는다 — 부호 있는 거리 함수로 표본을 다시 쓴다 (지형 생성기가 둥근 면을 만드는 방식 그대로). 재질은 약한 돌.</summary>
        void StageSlope(float rise)
        {
            BuildRoom();
            float c = 1f / Mathf.Sqrt(1f + rise * rise);
            int n = WorldSettings.SamplesPerMeter;
            int i0 = 11 * n, i1 = 28 * n - 1;
            int j0 = (Floor - 2 - WorldSettings.MinY) * n, j1 = (Floor + 10 - WorldSettings.MinY) * n - 1;
            int k0 = 11 * n, k1 = 19 * n - 1;
            for (int k = k0; k <= k1; k++)
            for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                float x = WorldSettings.SampleCenter(i), y = WorldSettings.SampleCenterY(j);
                float sd = Mathf.Min(y - Floor, (y - Floor - rise * (x - SlopeStartX)) * c);   // 평평한 바닥 ∪ 비탈
                int index = DensityField.Index(i, j, k);
                Field.Density[index] = DensityScale.FromSignedDistance(sd);
                Field.Material[index] = (byte)BlockType.WeakStone;
            }
            World.MarkDirtyRange(i0, j0, k0, i1, j1, k1);
            World.FlushDirtyChunks();
        }

        /// <summary>비탈 위 x 열의 윗면 한가운데를 겨눈다 — 눈은 2.5칸 뒤 비탈 위에서 (카메라가 칸마다 움직인다).</summary>
        void LookAtSlope(float rise, int x)
        {
            float px = x + 0.5f - 2.5f;
            bootstrap.PlayerController.transform.position = new Vector3(px, SurfaceY(rise, px) + 0.02f, 15.5f);
            bootstrap.PlayerController.RestoreLook(90f, 0f);
            AimRig.LookAt(bootstrap, new Vector3(x + 0.5f, SurfaceY(rise, x + 0.5f), 15.5f));
        }

        /// <summary>첫 칸은 우클릭을 누른 프레임, 나머지는 우클릭을 쥔 프레임이다.</summary>
        List<Vector3Int> SweepSlope(float rise, int fromX, int toX, int stepX)
        {
            var aimed = new List<Vector3Int>();
            for (int x = fromX; x <= toX; x += stepX)
            {
                LookAtSlope(rise, x);
                Interactor.TryGetPlan(out var plan);   // 고스트가 매 프레임 하는 계획 — 45° 히스테리시스 기억이 이걸로 이어진다
                aimed.Add(plan.Cell);
                if (x == fromX) Press(); else Interactor.HandleContinuousFlatten();
                World.FlushDirtyChunks();
            }
            return aimed;
        }

        /// <summary>x 열(z=15)에서 설치 판정이 통과하는 칸의 y. 없으면 int.MinValue.</summary>
        int StairY(int x)
        {
            for (int y = Floor - 1; y <= Floor + 9; y++)
                if (PlacementGround.Evaluate(Field, new Vector3Int(x, y, 15)) == PlacementGround.Verdict.Ok) return y;
            return int.MinValue;
        }

        [UnityTest]
        public IEnumerator Q_홀드로_45도_비탈을_쓸면_한_칸씩_오르는_계단이_되고_그_위에_경사_레일_사슬이_놓인다()
        {
            StageSlope(Rise45);
            HoldTool();
            var aimed = SweepSlope(Rise45, 15, 21, 1);

            var sb = new StringBuilder("[검증] 45° 비탈 우클릭 홀드 (프레임마다 한 칸 쓸기): 겨눈 칸 ");
            foreach (var a in aimed) sb.Append(CellText(a)).Append(' ');
            sb.AppendLine().Append($"        계단 y(x=15..21): ");
            for (int x = 15; x <= 21; x++) sb.Append(StairY(x) - Floor).Append(' ');
            Debug.Log(sb.ToString());

            // 겨눈 칸이 비탈 위 칸으로 일정하다 (45° 동률에서 옆 칸으로 안 뒤집힌다) — x 가 1 늘 때 y 도 1 는다
            for (int i = 0; i < aimed.Count; i++)
                Assert.AreEqual(new Vector3Int(15 + i, Floor + 1 + i, 15), aimed[i], $"{i}번째 겨눈 칸 (45° 동률 흔들림)");

            for (int x = 15; x <= 21; x++)
            {
                int y = StairY(x);
                Assert.AreEqual(Floor + (x - 14), y, $"x={x} 열 계단 높이");
                var cell = new Vector3Int(x, y, 15);
                Assert.IsTrue(AllAir(cell) && AllAir(cell + Vector3Int.up), $"{CellText(cell)}: 칸과 위 칸이 비어야 한다");
                Assert.LessOrEqual(CellStage.FloorHeights(World, cell).Max(h => Mathf.Abs(h - y)), 0.02f, $"{CellText(cell)}: 바닥이 평면이 아니다");
            }
            Assert.AreEqual(7, Interactor.flattenedCells, "칸 7개가 정확히 한 번씩 다듬어졌어야 한다");

            // 그 위에 경사 레일 사슬 — 칸 y 와 출구(c + 동쪽 + 위)가 계단의 다음 칸이다. 이전 칸에 서서 다음 칸을 내려다본다
            Hold(ItemType.RailRamp, 10);
            int placedBefore = Interactor.placedRails;
            for (int x = 15; x <= 20; x++)
            {
                var cell = new Vector3Int(x, Floor + (x - 14), 15);
                StandAt(cell + new Vector3Int(-1, -1, 0));
                LookAtFloor(cell);
                Assert.AreEqual(cell, Aimed(), $"경사 레일 조준 칸 x={x}");
                Interactor.HandlePlace();
                Assert.IsTrue(Rails.Has(cell), $"경사 레일이 {CellText(cell)} 에 안 놓였다 — {Hud}");
            }
            Assert.AreEqual(6, Interactor.placedRails - placedBefore);
            Debug.Log($"[검증] 평탄화 계단 위 경사 레일 사슬 6칸 (x=15..20, 입력 경로: 겨누기 → Q): 전부 설치됨");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Q_홀드로_29도_비탈을_쓸면_높이_차_0_또는_1_계단이_되고_전_칸이_설치_판정을_넘는다()
        {
            StageSlope(Rise29);
            HoldTool();
            var aimed = SweepSlope(Rise29, 15, 22, 1);

            var sb = new StringBuilder("[검증] 29° 비탈 우클릭 홀드: 겨눈 칸 ");
            foreach (var a in aimed) sb.Append(CellText(a)).Append(' ');
            Debug.Log(sb.ToString());

            int previous = int.MinValue;
            int rises = 0;
            for (int x = 15; x <= 22; x++)
            {
                int y = StairY(x);
                Assert.AreNotEqual(int.MinValue, y, $"x={x} 열에 설치 판정이 통과하는 칸이 없다");
                var cell = new Vector3Int(x, y, 15);
                Assert.IsTrue(AllAir(cell + Vector3Int.up), $"{CellText(cell)}: 위 칸이 비어야 한다");
                if (previous != int.MinValue)
                {
                    int step = y - previous;
                    Assert.IsTrue(step == 0 || step == 1, $"x={x}: 높이 차 {step} (29° 에서는 0 또는 1 이어야 한다)");
                    rises += step;
                }
                previous = y;
            }
            Assert.GreaterOrEqual(rises, 3, "29° 비탈 8칸이면 적어도 3단은 올라야 한다");
            Debug.Log($"[검증] 29° 계단: x=15..22 에서 {rises}단 오름, 전 칸 설치 판정 통과");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 시선이_세_칸_뛰면_사이_칸을_높이_보간으로_채우고_프레임당_상한_안이다()
        {
            StageSlope(Rise45);
            HoldTool();
            Interactor.flattenMaxCellsPerFrame = 3;
            Interactor.sweepFillMaxCells = 4;

            var perCall = new List<int>();
            for (int x = 15; x <= 21; x += 3)
            {
                LookAtSlope(Rise45, x);
                int before = Interactor.flattenedCells;
                if (x == 15) Press(); else Interactor.HandleContinuousFlatten();
                World.FlushDirtyChunks();
                perCall.Add(Interactor.flattenedCells - before);
            }
            Debug.Log($"[검증] 시선이 3칸씩 뜀(15→18→21): 호출마다 바뀐 칸 {string.Join(", ", perCall)} (상한 3)");

            // 건너뛴 칸(16,17,19,20)까지 전부 다듬어졌고, 높이는 한 칸에 1씩 오른다 (보간)
            for (int x = 15; x <= 21; x++)
            {
                Assert.AreEqual(Floor + (x - 14), StairY(x), $"x={x} 열 계단 높이 (사이 칸 보간)");
                Assert.IsTrue(AllAir(new Vector3Int(x, StairY(x), 15) + Vector3Int.up));
            }
            CollectionAssert.AreEqual(new[] { 1, 3, 3 }, perCall, "첫 칸 1 + 사이 둘·현재 칸 3 + 3");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 프레임당_상한을_넘는_칸은_다음_프레임으로_미뤄지고_카메라가_멈춰도_대기열은_비워진다()
        {
            StageSlope(Rise45);
            HoldTool();
            Interactor.sweepFillMaxCells = 8;       // 한 번에 후보가 상한보다 많게 (사이 5칸 + 현재 1칸)
            Interactor.flattenMaxCellsPerFrame = 2;

            LookAtSlope(Rise45, 15);
            Assert.AreEqual(1, Press());
            LookAtSlope(Rise45, 21);                  // 카메라가 움직였다 → 6칸 후보
            var perFrame = new List<int>();
            for (int frame = 0; frame < 5; frame++)   // 카메라는 더 안 움직인다 (같은 자세로 호출만)
            {
                int before = Interactor.flattenedCells;
                Interactor.HandleContinuousFlatten();
                World.FlushDirtyChunks();
                perFrame.Add(Interactor.flattenedCells - before);
            }
            Debug.Log($"[검증] 프레임당 상한 2, 후보 6칸: 프레임마다 바뀐 칸 {string.Join(", ", perFrame)}");
            CollectionAssert.AreEqual(new[] { 2, 2, 2, 0, 0 }, perFrame, "한 프레임에 상한(2)보다 많이 다듬었거나 대기열이 안 비워진다");
            for (int x = 15; x <= 21; x++) Assert.AreEqual(Floor + (x - 14), StairY(x), $"x={x}");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 카메라를_고정한_채_Q를_쥐어도_행진하지_않고_조금_흔들려도_안_간다([Values("낮은 천장 위로 40°", "45° 비탈을 아래서 수평으로")] string scene)
        {
            // 행진 무대 둘 (평탄화가 비운 자리 너머의 더 먼 면을 레이가 다시 맞힌다): 낮은 천장을 올려다보면 칸을 다듬을 때마다 천장이 위로 물러난다 /
            // 비탈을 아래서 수평으로 보면 다듬은 계단 너머 비탈이 드러난다. 둘 다 카메라가 안 움직이면 한 칸에서 멈춰야 한다.
            if (scene.StartsWith("낮은"))
            {
                BuildRoom();
                CellStage.FillBox(World, new Vector3Int(RoomMin.x, Floor + 3, RoomMin.z), new Vector3Int(RoomSize.x, 7, RoomSize.z), BlockType.WeakStone);
                World.FlushDirtyChunks();
                HoldTool();
                StandAt(new Vector3Int(12, Floor, 15));
                bootstrap.PlayerController.RestoreLook(90f, -40f);
                Miner.Tick(false, 0f);
            }
            else
            {
                StageSlope(Rise45);
                HoldTool();
                StandAt(new Vector3Int(12, Floor, 15));
                bootstrap.PlayerController.RestoreLook(90f, 0f);
                Miner.Tick(false, 0f);
            }
            Assert.AreEqual(1, Press(), $"{scene}: 첫 칸이 안 다듬어졌다 — {Hud}");
            var camera = bootstrap.PlayerCamera.transform;
            Vector3 basePosition = camera.position;
            Quaternion baseRotation = camera.rotation;

            // (1) 완전히 고정된 카메라로 60프레임
            for (int frame = 0; frame < 60; frame++)
            {
                Miner.Tick(false, 0f);
                Interactor.HandleContinuousFlatten();
            }
            World.FlushDirtyChunks();
            int stillCells = Interactor.flattenedCells;

            // (2) 문턱(5cm · 0.5°) 아래로 흔들리는 카메라로 60프레임
            for (int frame = 0; frame < 60; frame++)
            {
                camera.SetPositionAndRotation(basePosition + Vector3.up * (frame % 2 == 0 ? 0.015f : -0.015f),
                                              baseRotation * Quaternion.Euler(0.2f * (frame % 2 == 0 ? 1 : -1), 0f, 0f));
                Miner.Tick(false, 0f);
                Interactor.HandleContinuousFlatten();
            }
            World.FlushDirtyChunks();
            int jitterCells = Interactor.flattenedCells;

            // (3) 대조군: 문턱을 0 으로 낮추면 같은 흔들림이 "움직임" 이라 행진한다 — 무대가 실제로 행진하는 무대임을 증명한다
            Interactor.flattenHoldMoveMeters = 0f;
            Interactor.flattenHoldTurnDegrees = 0f;
            for (int frame = 0; frame < 60; frame++)
            {
                camera.SetPositionAndRotation(basePosition + Vector3.up * (frame % 2 == 0 ? 0.015f : -0.015f),
                                              baseRotation * Quaternion.Euler(0.2f * (frame % 2 == 0 ? 1 : -1), 0f, 0f));
                Miner.Tick(false, 0f);
                Interactor.HandleContinuousFlatten();
            }
            World.FlushDirtyChunks();
            int marchCells = Interactor.flattenedCells;

            Debug.Log($"[검증] 정지 카메라 폭주 방지 ({scene}, 우클릭 60프레임씩 홀드): 첫 칸 뒤 고정 {stillCells - 1}칸 추가 / 5cm·0.5° 아래 흔들림 {jitterCells - stillCells}칸 추가 / 대조군(문턱 0) {marchCells - jitterCells}칸 추가");
            Assert.AreEqual(1, stillCells, $"{scene}: 고정 카메라로 우클릭을 쥐었더니 칸이 더 다듬어졌다");
            Assert.AreEqual(stillCells, jitterCells, $"{scene}: 문턱 아래 흔들림이 새 칸을 잡았다");
            Assert.GreaterOrEqual(marchCells - jitterCells, 1, $"{scene}: 대조군이 행진하지 않는다 — 무대가 폭주를 재현하지 못해 위 단언이 헐렁하다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 정확히_45도_비탈을_겨누는_시선이_흔들려도_평탄화_칸은_뒤집히지_않는다()
        {
            StageSlope(Rise45);
            HoldTool();
            var rng = new System.Random(20261004);
            float x = 15.3f, z = 15.5f;
            var raw = new HashSet<Vector3Int>();
            var stable = new HashSet<Vector3Int>();
            int flips = 0;
            Vector3Int previousStable = default;
            bool havePrevious = false;

            for (int i = 0; i < 240; i++)
            {
                // 손떨림: 프레임마다 맞은 점이 몇 cm 씩 움직이는 무작위 보행 (한 칸 안에 머문다). 높이가 정수(칸 경계)에 걸치지 않는 자리 — 옆 읽기 높이는 floor(p.y) 라 정수에서 저절로 뒤집힌다
                x = Mathf.Clamp(x + (float)(rng.NextDouble() - 0.5) * 0.08f, 15.2f, 15.4f);
                z = Mathf.Clamp(z + (float)(rng.NextDouble() - 0.5) * 0.24f, 15.2f, 15.8f);
                bootstrap.PlayerController.transform.position = new Vector3(13.2f, SurfaceY(Rise45, 13.2f) + 0.02f, 15.5f);
                bootstrap.PlayerController.RestoreLook(90f, 0f);
                AimRig.LookAt(bootstrap, new Vector3(x, SurfaceY(Rise45, x), z));
                raw.Add(Aimed());
                Interactor.TryGetPlan(out var plan);
                stable.Add(plan.Cell);
                if (havePrevious && plan.Cell != previousStable) flips++;
                previousStable = plan.Cell;
                havePrevious = true;
            }
            Debug.Log($"[검증] 45° 동률 흔들림: 240번 흔든 시선 — 순수 AimCell 은 서로 다른 칸 {raw.Count}가지, 도구가 쓰는 칸은 {stable.Count}가지 (뒤집힘 {flips}번)");
            Assert.GreaterOrEqual(raw.Count, 2, "무대가 45° 동률을 재현하지 못한다 — 순수 AimCell 이 한 칸만 고른다");
            Assert.AreEqual(1, stable.Count, "히스테리시스가 평탄화 칸을 한 칸으로 안 모았다");
            Assert.AreEqual(0, flips);
            yield return null;
        }

        // ── 7. 고스트와 우클릭 일치, 머리 위 일부, 세이브, 비용 ───────────────────

        [UnityTest]
        public IEnumerator 고스트가_초록이면_Q가_거부하지_않고_빨강이면_같은_사유로_거부한다()
        {
            BuildRoom();
            HoldTool();
            Interactor.noticeHoldSeconds = 0f;
            Miner.pickaxe = PickaxeTier.Wood;   // 암반 A 는 티어 부족으로 거부된다

            // 9칸 (x 15~17 x z 13·15·17 — 사거리 5m 안: 구덩이는 눈에서 목표 너머 바닥까지 가야 해서 4칸 밖은 못 닿는다), 칸마다 다른 모양
            var kinds = new System.Action<Vector3Int>[]
            {
                c => { },                                                               // 이미 평평
                c => CellStage.HalfFill(World, c, 0.3f),                                // 솟음
                c => CellStage.Notch(World, c, 1),                                      // 한 열 파임
                c => { for (int k = 0; k < 4; k++) CellStage.Bump(World, c, k, -0.4f); },   // 구덩이
                c => { CellStage.HalfFill(World, c, 0.3f); CellStage.FillMaterial(World, c, Vector3Int.one, BlockType.CopperVein); },    // 광맥
                c => { CellStage.HalfFill(World, c, 0.3f); CellStage.FillMaterial(World, c, Vector3Int.one, BlockType.BedrockA); },     // 티어 부족
                c => CellStage.Slope(World, c, Facing.North, 0.4f),                     // 비탈
                c => { CellStage.HalfFill(World, c, 0.3f); SetCell(c + Vector3Int.up, 0.6f, BlockType.CopperOre); },                   // 위 칸에 광석
            };
            var cells = new List<Vector3Int>();
            for (int x = 15; x <= 17; x++)
            for (int z = 13; z <= 17; z += 2)
                cells.Add(new Vector3Int(x, Floor, z));
            for (int i = 0; i < cells.Count; i++) kinds[i % kinds.Length](cells[i]);
            World.FlushDirtyChunks();

            int green = 0, red = 0;
            var sb = new StringBuilder("[검증] 고스트와 우클릭 일치 (9칸, 8가지 모양)" + System.Environment.NewLine);
            for (int i = 0; i < cells.Count; i++)
            {
                var cell = cells[i];
                StandAt(new Vector3Int(14, Floor, 15));
                LookAtFloor(cell);
                Interactor.UpdateGhost();
                var ghost = Yard.Ghost;
                Assert.IsTrue(ghost.Visible, $"{CellText(cell)}: 고스트가 안 뜬다");
                bool ghostGreen = ghost.Allowed;
                string ghostReason = ghost.Reason;
                var ghostCell = ghost.Cell;
                Interactor.TryGetPlan(out var plan);
                bool alreadyFlat = plan.Flatten != null && plan.Flatten.AlreadyFlat;

                int changed = Press();
                if (ghostGreen)
                {
                    green++;
                    Assert.IsTrue(changed == 1 || alreadyFlat, $"{CellText(ghostCell)} (모양 {i % kinds.Length}): 고스트가 초록인데 우클릭으로 다듬지 못했다 — {Hud}");
                    Assert.IsFalse(Hud.Contains("다듬을 수 없다"), $"{CellText(ghostCell)}: 초록인데 거부 사유가 떴다 — {Hud}");
                }
                else
                {
                    red++;
                    Assert.AreEqual(0, changed, $"{CellText(ghostCell)} (모양 {i % kinds.Length}): 고스트가 빨강인데 우클릭으로 다듬었다");
                    Assert.AreEqual(ghostReason, Hud, $"{CellText(ghostCell)}: 고스트 사유와 우클릭 사유가 다르다");
                }
                sb.AppendLine($"        {CellText(ghostCell)} 모양 {i % kinds.Length}: 고스트 {(ghostGreen ? "초록" : "빨강")} → {(ghostGreen ? (changed == 1 ? "다듬음" : "이미 평평") : $"거부 \"{ghostReason}\"")}");
            }
            Debug.Log(sb.ToString() + $"        초록 {green} / 빨강 {red}");
            Assert.Greater(green, 0);
            Assert.Greater(red, 0);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 머리_위_칸_일부를_못_비우면_초록으로_남고_안내와_결과와_고스트가_같은_문구를_말한다()
        {
            BuildRoom();
            HoldTool();
            var target = new Vector3Int(17, Floor, 15);
            CellStage.HalfFill(World, target, 0.3f);                              // 다듬을 것이 있다
            SetCell(target + Vector3Int.up, 1f, BlockType.CopperVein);            // 위 칸이 광맥 — 못 비운다
            World.FlushDirtyChunks();
            var veinCell = Snapshot(target + Vector3Int.up, Vector3Int.one);

            StandAt(new Vector3Int(14, Floor, 15));
            LookAtFloor(target);
            Assert.AreEqual(target, Aimed());
            Interactor.TryGetPlan(out var plan);
            Interactor.UpdateGhost();
            Assert.IsTrue(plan.Allowed, plan.Reason);
            Assert.IsTrue(plan.Flatten.HeadroomLimited);
            Assert.IsTrue(Yard.Ghost.Allowed, "머리 위 일부 제한은 거부가 아니다 — 고스트는 초록이어야 한다");
            Assert.IsTrue(Yard.Ghost.FlattenHeadroomLimited);
            Assert.AreEqual(SurfaceInteractor.FlattenHeadroomReason, Yard.Ghost.Reason, "고스트 사유");
            StringAssert.Contains(SurfaceInteractor.FlattenHeadroomReason, Interactor.PlacementHint(), "상시 안내");

            Assert.AreEqual(1, Press());
            StringAssert.Contains(SurfaceInteractor.FlattenHeadroomReason, Hud, "쓴 뒤 결과 안내");
            StringAssert.Contains("평탄화", Hud);
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(Field, target), "칸 자체는 다듬어져야 한다");
            Assert.IsTrue(SameSnapshot(veinCell, Snapshot(target + Vector3Int.up, Vector3Int.one)), "못 비우는 위 칸의 광맥이 바뀌었다");
            Debug.Log($"[검증] 머리 위 일부 제한: 고스트(초록) \"{Yard.Ghost.Reason}\" / 쓴 뒤 안내 \"{Hud}\" / 칸 판정 Ok, 광맥 표본 불변");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 채울_바닥이_있으면_고스트가_바닥_판을_두께와_함께_그린다()
        {
            BuildRoom();
            HoldTool();
            var flat = new Vector3Int(16, Floor, 15);
            var pit = new Vector3Int(18, Floor, 15);
            for (int k = 0; k < 4; k++) CellStage.Bump(World, pit, k, -0.4f);   // B0 가 비었다 → 반 칸(0.5m)을 채운다
            World.FlushDirtyChunks();
            StandAt(new Vector3Int(14, Floor, 15));

            LookAtFloor(flat);
            Interactor.UpdateGhost();
            Assert.AreEqual(0f, Yard.Ghost.FlattenFillDepth, 1e-4f, "이미 평평한 바닥에 채울 판을 그렸다");
            Assert.AreEqual(TerrainFlattener.FlattenClearHeight, Yard.Ghost.FlattenClearCells);

            LookAtFloor(pit);
            Assert.AreEqual(pit, Aimed());
            Interactor.UpdateGhost();
            Assert.IsTrue(Yard.Ghost.Allowed);
            Assert.AreEqual(0.5f, Yard.Ghost.FlattenFillDepth, 1e-4f, "구덩이 채움 두께");
            Debug.Log($"[검증] 평탄화 고스트: 평평한 칸 채움 판 {0f}m / 구덩이 칸 채움 판 {Yard.Ghost.FlattenFillDepth}m, 비울 칸 {Yard.Ghost.FlattenClearCells}");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 광산_윗면_y0_칸의_긁힌_바닥도_도구로_다듬어_설치_판정을_넘는다_거짓_안내가_아니다()
        {
            // conveyor-machine 이 넘긴 열린 문제: 광산 윗면 칸의 Uneven 사유가 "평탄화 도구로 다듬을 수 있다" 인데 도구가 맵 밖이라며 거부했다.
            // 윗면 조준에서 우클릭 평탄화와 Q 설치까지 확인한다.
            HoldTool();
            var top = new Vector3Int(30, 0, 22);
            for (int column = 0; column < 4; column++) CellStage.Bump(World, top + Vector3Int.down, column, 1.15f);   // 윗면이 15cm 솟은 칸 (곡괭이가 긁은 윗면의 한 모양)
            World.FlushDirtyChunks();
            Assert.AreEqual(PlacementGround.Verdict.Uneven, PlacementGround.Evaluate(Field, top, out float deviation), "무대: 윗면이 솟았다");

            // 눈을 윗면(y=0) 위 1.6m 에, 광산 발자국 안(x 26.5)에서 3.5m 떨어져 칸 바닥 한가운데를 본다
            bootstrap.PlayerController.transform.position = new Vector3(top.x + 0.5f - 3.5f, 0.02f, top.z + 0.5f);
            bootstrap.PlayerController.RestoreLook(90f, 0f);
            AimRig.LookAt(bootstrap, new Vector3(top.x + 0.5f, 0.15f, top.z + 0.5f));

            Assert.IsTrue(Interactor.TryGetAim(out var aim));
            Assert.AreEqual(SurfaceInteractor.AimSource.Terrain, aim.Source, "광산 윗면은 지형이다 (지상 평면이 아니다)");
            Assert.AreEqual(top, aim.Cell);
            Interactor.TryGetPlan(out var plan);
            Interactor.UpdateGhost();
            Assert.IsTrue(plan.Allowed, $"윗면 칸을 도구가 거부했다 — {plan.Reason} (UnevenReason 은 '다듬을 수 있다' 고 했다)");
            Assert.IsTrue(Yard.Ghost.Visible && Yard.Ghost.Allowed, "고스트가 초록이 아니다");

            Assert.AreEqual(1, Press(), $"윗면 칸이 안 다듬어졌다 — {Hud}");
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(Field, top), "다듬은 윗면 칸이 설치 판정을 못 넘는다");

            // 설치까지
            Hold(ItemType.ConveyorStraight);
            Interactor.HandlePlace();
            Assert.IsTrue(Net.Has(top), $"다듬은 윗면 칸에 컨베이어가 안 놓였다 — {Hud}");
            Debug.Log($"[검증] 광산 윗면(y=0) 칸: 15cm 솟음 {deviation:0.000}m(Uneven) → 도구 허용·고스트 초록 → 우클릭 1칸 → 설치 판정 Ok → 컨베이어 설치");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 벽을_눈높이로_겨누면_벽_앞_칸이_대상이고_바닥이_비었으면_한_칸_두께_선반이_된다_사실_그대로_고정한다()
        {
            // 설계가 정한 동작(기본: 벽 앞 칸 · 조준 높이)의 귀결을 고정한다 — 사용자 손맛 질문 후보다. 눈높이 벽을 보면 칸은 바닥에서 한 칸 위라 아래가 허공이고,
            // 평탄화는 그 칸의 바닥(= 아래 한 칸)을 채워 벽에 붙은 1m 선반을 만든다.
            BuildRoom();
            HoldTool();
            StandAt(new Vector3Int(24, Floor, 15));          // 방 동쪽 끝(x=27)의 벽까지 3.5m
            Miner.Tick(false, 0f);
            var aimed = Aimed();
            Assert.AreEqual(new Vector3Int(27, Floor + 1, 15), aimed, "눈높이(바닥+1.58m)로 동쪽 벽을 보면 벽 앞 칸의 높이는 바닥 한 칸 위다");

            Interactor.TryGetPlan(out var plan);
            Assert.IsTrue(plan.Allowed, plan.Reason);
            Assert.AreEqual(PlacementGround.Verdict.NoFloor, PlacementGround.Evaluate(Field, aimed), "무대: 아래가 허공");
            Interactor.UpdateGhost();
            Assert.AreEqual(1.0f, Yard.Ghost.FlattenFillDepth, 1e-4f, "선반 두께: 아래 한 칸(표본 두 층)");

            Assert.AreEqual(1, Press());
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(Field, aimed));
            Assert.IsFalse(AllAir(aimed + Vector3Int.down), "선반이 안 생겼다");
            Debug.Log($"[검증] 벽 눈높이 조준: 대상 {CellText(aimed)} (벽 앞 칸, 바닥 위 1칸) → 고스트 채움 {Yard.Ghost.FlattenFillDepth}m → 평탄화하면 벽에 붙은 1m 선반 (손맛 질문 후보)");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 광맥_윗면을_겨누면_평탄화_대상은_겨눈_1m_칸_그대로다_추출기_칸으로_붙지_않는다()
        {
            // SPEC 에 없는 동작(추출기 칸으로 스냅)은 안 만들었다 — 그 사실을 고정한다. 추출기를 든 같은 조준은 추출기 칸이 된다.
            BuildRoom();
            Vector3Int origin = default;
            bool planted = false;
            foreach (var candidate in new[] { new Vector3Int(21, Floor, 13), new Vector3Int(23, Floor, 13), new Vector3Int(19, Floor, 13), new Vector3Int(21, Floor, 16) })
                if (VeinStage.Plant(World, candidate, BlockType.CopperVein)) { origin = candidate; planted = true; break; }
            Assert.IsTrue(planted, "무대: 광맥을 심지 못했다");
            World.FlushDirtyChunks();

            Vector3 topEdge = new Vector3(origin.x + 0.3f, origin.y + 3f, origin.z + 0.3f);     // 윗면 모서리 쪽 (정중앙이 아니다)
            var extractorCell = Extractor.CellOf(origin);
            var aimedColumn = new Vector3Int(origin.x, origin.y + 3, origin.z);
            // 윗면을 내려다보려면 눈이 윗면보다 높아야 한다 — 방 안 공중에 띄워 서 있는다 (물리 없음)
            bootstrap.PlayerController.transform.position = new Vector3(origin.x - 1.5f, origin.y + 2.6f, origin.z - 0.5f);
            AimRig.LookAt(bootstrap, topEdge);
            Assert.IsTrue(Miner.HasTarget && VeinDistribution.IsVein(Miner.TargetType), "무대: 광맥 윗면을 못 맞혔다");

            HoldTool();
            Interactor.TryGetPlan(out var toolPlan);
            Assert.AreEqual(aimedColumn, toolPlan.Cell, "평탄화 도구는 겨눈 칸 그대로여야 한다");
            Assert.AreNotEqual(extractorCell, toolPlan.Cell);

            Hold(ItemType.ExtractorPortable, 1);
            Interactor.TryGetPlan(out var extractorPlan);
            Assert.AreEqual(extractorCell, extractorPlan.Cell, "추출기는 광맥 윗면 정중앙 위 칸에 붙는다");
            Debug.Log($"[검증] 광맥 윗면 모서리 조준: 평탄화 대상 {CellText(toolPlan.Cell)} (겨눈 칸 그대로) / 같은 조준에서 추출기 칸 {CellText(extractorPlan.Cell)} — 평탄화는 추출기 칸으로 스냅하지 않는다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 평탄화한_바닥과_재질과_도구_선택이_저장하고_불러와도_남는다()
        {
            BuildRoom();
            HoldTool();
            var target = new Vector3Int(18, Floor, 15);
            for (int k = 0; k < 4; k++) CellStage.Bump(World, target, k, -0.4f);   // 구덩이 — 채우면 깊이 20 모암으로 재질이 바뀐다
            World.FlushDirtyChunks();
            StandAt(target + Vector3Int.left);
            LookAtFloor(target);
            Assert.AreEqual(target, Aimed());
            Interactor.TryGetPlan(out var plan);
            int materialChanges = plan.Flatten.MaterialChangeCount;
            Assert.AreEqual(1, Press());
            Assert.Greater(materialChanges, 0, "무대: 채움이 재질을 바꾸지 않으면 재질 왕복을 못 본다");

            var box = (min: new Vector3Int(16, Floor - 2, 13), size: new Vector3Int(5, 6, 5));
            var saved = Snapshot(box.min, box.size);
            Assert.AreEqual(0, Bar.SelectedIndex);

            var save = SaveSystem.Save(World, bootstrap.PlayerController.transform, bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, bootstrap.Cart, Yard, Bar);
            Assert.IsTrue(save.Ok, save.Message);

            // 망가뜨린다: 평탄화한 칸을 도로 구덩이로·재질도 바꾸고, 도구 선택을 옮긴다
            for (int k = 0; k < 4; k++) CellStage.Bump(World, target, k, -0.4f);
            CellStage.FillMaterial(World, target + Vector3Int.down, Vector3Int.one, BlockType.Dirt);
            CellStage.FillCell(World, target + Vector3Int.up, BlockType.IronOre);
            Bar.Select(5);
            Assert.IsFalse(SameSnapshot(saved, Snapshot(box.min, box.size)), "무대: 망가뜨리지 못했다");

            var load = SaveSystem.Load(World, bootstrap.PlayerController.transform, bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, bootstrap.Cart, Yard, Bar);
            yield return null;
            Assert.IsTrue(load.Ok, load.Message);

            Assert.IsTrue(SameSnapshot(saved, Snapshot(box.min, box.size)), "불러온 지형(밀도·재질)이 저장할 때와 다르다");
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(Field, target), "불러온 바닥이 평탄화한 모양이 아니다");
            Assert.AreEqual(0, Bar.SelectedIndex, "도구 선택이 안 돌아왔다");
            Assert.AreEqual(ItemType.Flattener, Bar.Current.Type);

            // 불러온 직후에도 도구가 바로 쓰인다 (선택 이벤트 없이도 켜져 있다 — Hotbar.Restore 는 SelectionChanged 를 안 쏜다)
            StandAt(target + Vector3Int.left);
            LookAtFloor(target);
            Interactor.TryGetPlan(out var after);
            Assert.IsTrue(after.Allowed, after.Reason);
            Assert.IsTrue(after.Flatten.AlreadyFlat);
            Interactor.UpdateGhost();
            Assert.IsTrue(Yard.Ghost.Visible && Yard.Ghost.Allowed, "불러온 직후 고스트가 안 뜬다");
            Debug.Log($"[검증] 평탄화 세이브 왕복 (v{SaveFormat.CurrentVersion}): 밀도·재질 {saved.density.Length}표본 동일, 재질이 바뀐 표본 {materialChanges}개 포함, 도구 선택 {Bar.SelectedIndex + 1}번, 불러온 직후 고스트 초록");
        }

        [UnityTest]
        public IEnumerator 평탄화_계획과_고스트를_프레임마다_돌려도_할당이_없다()
        {
            BuildRoom();
            HoldTool();
            var target = new Vector3Int(17, Floor, 15);
            CellStage.HalfFill(World, target, 0.3f);
            World.FlushDirtyChunks();
            StandAt(new Vector3Int(14, Floor, 15));
            LookAtFloor(target);
            Assert.IsTrue(Interactor.TryGetPlan(out var warm) && warm.Allowed);

            for (int i = 0; i < 300; i++) { Interactor.TryGetPlan(out _); Interactor.UpdateGhost(); Interactor.PlacementHint(); }   // 워밍업 (JIT · 안내 문구 캐시)
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            const int frames = 2000;
            for (int i = 0; i < frames; i++)
            {
                Interactor.TryGetPlan(out _);
                Interactor.UpdateGhost();
                Interactor.PlacementHint();
            }
            long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;

            var sw = Stopwatch.StartNew();
            for (int i = 0; i < frames; i++) { Interactor.TryGetPlan(out _); Interactor.UpdateGhost(); }
            sw.Stop();
            double usPerFrame = sw.Elapsed.TotalMilliseconds * 1000.0 / frames;
            Debug.Log($"[검증] 평탄화 계획+고스트+안내 {frames}프레임: 할당 {allocated}바이트, 프레임당 {usPerFrame:0.0}us (계획 2번분 포함)");
            Assert.Less(allocated, 2048, "평탄화 계획·고스트·안내가 프레임마다 할당한다");
            Assert.Less(usPerFrame, 500.0, "평탄화 계획+고스트가 프레임 예산에 비해 비싸다");
            yield return null;
        }

        /// <summary>
        /// 프레임당 칸 수 상한(<see cref="SurfaceInteractor.flattenMaxCellsPerFrame"/>)의 근거 — 칸을 k 개 한 프레임에 다듬고 재메쉬까지(FlushDirtyChunks) 잰다.
        /// 최악 모양: 단단한 돌 속의 칸(깎을 표본 16개)이 청크 경계(x 15|16, z 15|16, 칸 y -17|-16 = 표본 j 95|96)에 걸쳐 있다.
        /// </summary>
        [UnityTest]
        public IEnumerator 한_프레임에_k칸을_다듬는_비용을_재서_상한의_근거를_남긴다()
        {
            const int floorY = -17;
            var min = new Vector3Int(8, floorY - 3, 8);
            var size = new Vector3Int(20, 8, 12);
            var ctx = FlattenContext.Of(Miner, null);
            var plan = new FlattenPlan();
            var sb = new StringBuilder("[검증] 한 프레임에 k칸 평탄화 + 재메쉬 (단단한 돌 속 가로 한 줄, 청크 경계 걸침, 칸마다 16표본 깎임)" + System.Environment.NewLine);
            sb.AppendLine("        k   평균ms  p95ms  최대ms   재생성 청크(평균/최대)   메쉬ms  콜라이더ms");

            double medianAtCap = 0;
            foreach (int k in new[] { 1, 2, 3, 4, 6, 8 })
            {
                var totals = new List<double>(); var chunks = new List<int>(); var meshMs = new List<double>(); var colMs = new List<double>();
                for (int rep = 0; rep < 24; rep++)
                {
                    CellStage.FillBox(World, min, size, BlockType.WeakStone);
                    World.FlushDirtyChunks();
                    long t0 = Stopwatch.GetTimestamp();
                    for (int i = 0; i < k; i++)
                    {
                        var p = TerrainFlattener.TryFlatten(World, new Vector3Int(12 + i, floorY, 15), ctx, plan);
                        Assert.IsTrue(p.Applied, $"k={k} i={i}: {p.Reason}");
                    }
                    int rebuilt = World.FlushDirtyChunks();
                    totals.Add((Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency);
                    chunks.Add(rebuilt); meshMs.Add(World.LastFlushMeshMs); colMs.Add(World.LastFlushColliderMs);
                }
                totals.Sort();
                double median = totals[totals.Count / 2];
                if (k == Interactor.flattenMaxCellsPerFrame) medianAtCap = median;
                sb.AppendLine($"        {k,-3} {totals.Average(),6:0.00} {totals[Mathf.CeilToInt(0.95f * totals.Count) - 1],6:0.00} {totals.Max(),7:0.00}   {chunks.Average(),6:0.0} / {chunks.Max(),-4}          {meshMs.Average(),6:0.00}  {colMs.Average(),6:0.00}");
            }
            Debug.Log(sb.ToString() + $"        현재 상한 {Interactor.flattenMaxCellsPerFrame}칸의 중앙값 {medianAtCap:0.00}ms (프레임 예산 16.67ms)");
            Assert.Less(medianAtCap, 8.0, "상한 칸 수를 한 프레임에 다듬는 비용이 프레임 예산의 절반에 가깝다");
            yield return null;
        }
    }
}
