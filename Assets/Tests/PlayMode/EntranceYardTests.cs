using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Save;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 입구 확장이 **진짜 MachineYard** 와 맞물리는 곳 (GameBootstrap 위):
    ///  - <c>BlockingInstallName</c> — 컨베이어·상자·레일 이름을 돌려주고, 입구 경사로 표면 추종 레일까지 센다
    ///    (<c>OccupantOf</c> 는 컨베이어를 안 보고 <c>IsCellProtected</c> 는 표면 추종 레일을 일부러 뺀다)
    ///  - <c>HasObstacleAt</c> — 차량이 읽는 장애물 질의: 컨베이어 + 모든 설치물 + 레일, 단 입구 경사로 표면 추종 레일은 장애물이 아니다
    ///  - 확장 → 평탄화로 바닥을 올리고 컨베이어를 놓으면 3단계가 설치물 이름·칸 좌표를 말하며 거부 → 철거하면 성공
    ///  - 부트스트랩 세이브 왕복에서 입구 단계와 확장 지형이 돌아온다
    /// 단계 판정 자체(문 크기·거부 규칙·원자성)는 EditMode 의 EntranceExpanderTests 가 본다.
    /// </summary>
    public class EntranceYardTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        string savePath;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        Inventory Inv => bootstrap.Inventory;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            savePath = Path.Combine(Path.GetTempPath(), $"projectmine-entrance-{Random.Range(100000, 999999)}.json");
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            bootstrap.PlayerController.enabled = false;
            bootstrap.Miner.enabled = false;
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
            bootstrap.Yard.enabled = false;   // 0.25초 지지 소실 스윕이 무대 사이에 끼지 않게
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

        Vector3Int Cell(int x, int depth, int z) => new Vector3Int(x, WorldSettings.YOfDepth(depth), z);

        EntranceContext YardCtx() => new EntranceContext
        {
            Inventory = Inv, Ore = bootstrap.Miner.Ore,
            Protection = Yard, InstallNameAt = Yard.BlockingInstallName,
        };

        // ── 야드 질의 ──────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 야드_질의는_컨베이어_상자_레일의_이름을_말하고_장애물로_센다()
        {
            // 설치물이 하나도 없으면 질의는 얼리아웃이다
            Assert.IsFalse(Yard.HasAnyInstall);
            Assert.IsFalse(Yard.HasObstacleAt(Cell(20, 6, 20)));
            Assert.IsNull(Yard.BlockingInstallName(Cell(20, 6, 20)));

            var belt = Cell(20, 6, 20);
            var box = Cell(22, 6, 20);
            var rail = Cell(24, 6, 20);
            var empty = Cell(26, 6, 20);
            foreach (var c in new[] { belt, box, rail, empty }) CellStage.ClearColumn(World, c);
            World.FlushDirtyChunks();

            Assert.GreaterOrEqual(Yard.Conveyors.Place(belt, ConveyorKind.Straight, Facing.East, true), 0, "무대: 컨베이어");
            Inv.Add(ItemType.StorageBox, 1);
            Assert.IsNotNull(Yard.InstallBox(box), "무대: 상자");
            Assert.IsTrue(Yard.Rails.Place(rail, RailKind.Flat, Facing.East), "무대: 레일");

            var sb = new StringBuilder("[검증] MachineYard 설치물 질의 (이름 / 장애물 / 보호 / OccupantOf)" + System.Environment.NewLine);
            foreach (var (what, c, name) in new[] { ("컨베이어", belt, "컨베이어"), ("상자", box, "상자"), ("레일", rail, "레일") })
            {
                sb.AppendLine($"        {what} {c}: 이름 \"{Yard.BlockingInstallName(c)}\" / 장애물 {Yard.HasObstacleAt(c)} / 보호 {Yard.IsCellProtected(c)} / OccupantOf \"{Yard.OccupantOf(c) ?? "null"}\"");
                Assert.AreEqual(name, Yard.BlockingInstallName(c), what);
                Assert.IsTrue(Yard.HasObstacleAt(c), $"{what} 는 장애물이다");
                Assert.IsTrue(Yard.IsCellProtected(c), $"{what} 는 보호 칸이다");
            }
            Assert.IsNull(Yard.OccupantOf(belt), "OccupantOf 는 컨베이어를 안 본다 — 그래서 입구 확장은 BlockingInstallName 을 따로 쓴다");
            Assert.IsNull(Yard.BlockingInstallName(empty));
            Assert.IsFalse(Yard.HasObstacleAt(empty));
            Assert.IsTrue(Yard.HasAnyInstall);

            // 장애물은 "그 칸" 만이다 — 지지 칸(아래)은 보호지만 장애물이 아니다. 높이와 무관하게 칸 전체가 벽이므로 칸 하나가 단위다.
            var below = belt + Vector3Int.down;
            Assert.IsTrue(Yard.IsCellProtected(below), "지지 칸은 보호된다");
            Assert.IsFalse(Yard.HasObstacleAt(below), "지지 칸은 장애물이 아니다 (차량이 지나는 바닥)");
            Assert.IsFalse(Yard.HasObstacleAt(belt + Vector3Int.up));
            Debug.Log(sb.ToString());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 입구_경사로_표면_추종_레일은_이름은_있지만_장애물도_보호_칸도_아니다()
        {
            int z = (int)SurfaceWorld.LaneZ;
            var rampRail = RailNetwork.SurfaceRampCell(5, z);
            Assert.IsTrue(Yard.Rails.Place(rampRail, RailKind.Flat, Facing.East), "무대: 경사로 표면 추종 레일");
            Assert.AreEqual(RailKind.SurfaceRamp, Yard.Rails.TryGet(rampRail, out var piece) ? piece.Kind : RailKind.Flat, "경사로 컬럼의 평 레일은 표면 추종으로 바뀐다");

            string name = Yard.BlockingInstallName(rampRail);
            bool protectedCell = Yard.IsCellProtected(rampRail);
            bool obstacle = Yard.HasObstacleAt(rampRail);
            Debug.Log($"[검증] 입구 경사로 표면 추종 레일 {rampRail}: 이름 \"{name}\" / 보호 {protectedCell} / 장애물 {obstacle} / OccupantOf \"{Yard.OccupantOf(rampRail)}\"");

            Assert.AreEqual("레일", name, "입구 확장은 박스가 받치는 레일도 라인으로 센다");
            Assert.IsFalse(protectedCell, "표면 추종 레일은 굴착 보호에서 일부러 빠진다 (박스가 받친다)");
            Assert.IsFalse(obstacle, "표면 추종 레일은 장애물이 아니다 — 경사로는 차량이 지나가는 길이다");
            Assert.IsTrue(Yard.HasAnyInstall, "얼리아웃은 레일이 하나라도 있으면 꺼진다");

            // 같은 레일 줄의 착지 쪽 보통 레일은 장애물이다
            var landing = new Vector3Int(SurfaceWorld.TrenchEndX + 1, -SurfaceWorld.TrenchDepth, z);
            Assert.IsTrue(Yard.Rails.Place(landing, RailKind.Flat, Facing.East), "무대: 착지 레일");
            Assert.IsTrue(Yard.HasObstacleAt(landing), "착지의 보통 레일은 0.08m 짜리여도 칸 전체 높이의 장애물이다");
            Assert.AreEqual("레일", Yard.BlockingInstallName(landing));
            yield return null;
        }

        // ── 진짜 야드로 구매 판정 ──────────────────────────────────────

        [UnityTest]
        public IEnumerator 확장한_문_안에_바닥을_올려_컨베이어를_놓으면_3단계는_이름과_좌표를_말하며_거부하고_철거하면_된다()
        {
            // 착지 위 라인(x ≤ 14)은 구매를 안 막는다
            var landingBelt = new Vector3Int(13, -SurfaceWorld.TrenchDepth, (int)SurfaceWorld.LaneZ);
            Assert.GreaterOrEqual(Yard.Conveyors.Place(landingBelt, ConveyorKind.Straight, Facing.East, true), 0, "무대: 착지 컨베이어");

            var plan2 = EntranceExpander.TryExpand(World, 2, YardCtx());
            Assert.IsTrue(plan2.Applied, plan2.Reason);
            World.FlushDirtyChunks();
            Assert.AreEqual(2, World.EntranceStage);
            Assert.IsTrue(Yard.Conveyors.Has(landingBelt), "구매가 착지 컨베이어를 건드리지 않았다");

            // 문 안 바닥을 평탄화로 1m 올리고 컨베이어를 놓는다
            var cell = new Vector3Int(16, -4, (int)SurfaceWorld.LaneZ);
            var flatten = TerrainFlattener.TryFlatten(World, cell, new FlattenContext
            {
                Tier = PickaxeTier.Wood, HasPickaxe = true, Inventory = Inv, Ore = bootstrap.Miner.Ore, Protection = Yard,
            });
            Assert.IsTrue(flatten.Ok && flatten.Applied, $"문 안 바닥을 못 올렸다: {flatten.Reason}");
            World.FlushDirtyChunks();
            Assert.GreaterOrEqual(Yard.Conveyors.Place(cell, ConveyorKind.Straight, Facing.East, true), 0, "무대: 문 안 컨베이어");

            var density = (ushort[])World.Field.Density.Clone();
            int revision = World.Revision;
            var plan3 = EntranceExpander.Plan(World, 3, YardCtx());
            Debug.Log($"[검증] 문 안 컨베이어 {cell} 위에서 3단계: {plan3.Refusal} — \"{plan3.Reason}\"");
            Assert.AreEqual(EntranceRefusal.Installed, plan3.Refusal);
            Assert.AreEqual("컨베이어", plan3.RefusalName);
            Assert.AreEqual(cell, plan3.RefusalCell);
            StringAssert.Contains("컨베이어", plan3.Reason);
            StringAssert.Contains($"{cell.x}, {cell.y}, {cell.z}", plan3.Reason);

            var tried = EntranceExpander.TryExpand(World, 3, YardCtx());
            Assert.IsFalse(tried.Applied);
            Assert.AreEqual(2, World.EntranceStage);
            Assert.IsTrue(density.SequenceEqual(World.Field.Density), "거부했는데 밀도가 바뀌었다");
            Assert.AreEqual(revision, World.Revision);

            // 철거하면 된다 — 문 안에 올려 둔 바닥은 3단계 상자가 도로 판다 (min)
            Assert.IsTrue(Yard.Conveyors.Remove(cell));
            var plan3b = EntranceExpander.TryExpand(World, 3, YardCtx());
            Assert.IsTrue(plan3b.Applied, plan3b.Reason);
            Assert.AreEqual(3, World.EntranceStage);
            Assert.IsTrue(Yard.Conveyors.Has(landingBelt), "착지 컨베이어는 3단계 뒤에도 그대로다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 문_위_칸의_상자는_지지_칸_규칙으로_2단계를_거부한다()
        {
            // 문 윗면 바로 위 칸(y=-2)의 설치물: 칸 자체의 표본은 안 바뀌지만 아래 칸(y=-3, 문 맨 윗 판 표본 행)이 지지 칸이다 → MachineYard 의 IsCellProtected 가 그대로 이 규칙이다.
            var above = new Vector3Int(16, -2, (int)SurfaceWorld.LaneZ);
            CellStage.Room(World, above, new Vector3Int(1, 2, 1));   // 방: 칸 y=-2,-1 을 비우고 바닥은 y=-3
            World.FlushDirtyChunks();
            Inv.Add(ItemType.StorageBox, 1);
            Assert.IsNotNull(Yard.InstallBox(above), "무대: 문 위 상자");

            var plan = EntranceExpander.Plan(World, 2, YardCtx());
            Debug.Log($"[검증] 문 위 칸 {above} 의 상자 → 2단계: {plan.Refusal} — \"{plan.Reason}\"");
            Assert.AreEqual(EntranceRefusal.Installed, plan.Refusal);
            Assert.AreEqual(above, plan.RefusalCell);
            Assert.AreEqual("상자", plan.RefusalName);
            yield return null;
        }

        // ── 세이브 ─────────────────────────────────────────────────────

        SaveReport SaveNow() =>
            SaveSystem.Save(bootstrap.World, bootstrap.PlayerController.transform, bootstrap.PlayerController, bootstrap.Inventory,
                            bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, bootstrap.Cart, bootstrap.Yard, bootstrap.Hotbar);

        LoadReport LoadNow() =>
            SaveSystem.Load(bootstrap.World, bootstrap.PlayerController.transform, bootstrap.PlayerController, bootstrap.Inventory,
                            bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, bootstrap.Cart, bootstrap.Yard, bootstrap.Hotbar);

        [UnityTest]
        public IEnumerator 부트스트랩_세이브_왕복에서_입구_단계와_확장한_문이_돌아온다()
        {
            Assert.IsTrue(EntranceExpander.TryExpand(World, 2, YardCtx()).Applied);
            World.FlushDirtyChunks();
            var saved = (ushort[])World.Field.Density.Clone();
            var save = SaveNow();
            Assert.IsTrue(save.Ok, save.Message);
            yield return null;

            // 저장 뒤에 3단계를 사서 상태를 다르게 만든다
            Assert.IsTrue(EntranceExpander.TryExpand(World, 3, YardCtx()).Applied);
            World.FlushDirtyChunks();
            Assert.AreEqual(3, World.EntranceStage);
            Assert.IsFalse(saved.SequenceEqual(World.Field.Density));

            var load = LoadNow();
            yield return null;
            Assert.IsTrue(load.Ok, load.Message);
            Debug.Log($"[검증] 부트스트랩 세이브 왕복: 입구 {World.EntranceStage}단계 (보고 {load.RestoredEntranceStage}), 되돌린 표본 {load.RestoredSamples:N0}개, 저장 {save.Bytes:N0} 바이트");

            Assert.AreEqual(2, World.EntranceStage);
            Assert.IsTrue(saved.SequenceEqual(World.Field.Density), "불러온 지형이 저장 때와 다르다");

            // 문 폭이 2.2 로 돌아왔다
            var origin = new Vector3(16.5f, -3.9f, 31.5f);
            Assert.IsTrue(VoxelRaycast.Raycast(World, origin, Vector3.back, 6f, out var lo));
            Assert.IsTrue(VoxelRaycast.Raycast(World, origin, Vector3.forward, 6f, out var hi));
            Assert.AreEqual(2.2f, hi.Point.z - lo.Point.z, 0.03f, "불러온 문 폭");

            // 입구 경사로 박스·트렌치는 그대로다
            Assert.IsNotNull(bootstrap.Surface.EntranceRamp);
            Assert.AreEqual(EntranceRefusal.None, EntranceExpander.Plan(World, 3, YardCtx()).Refusal, "불러온 뒤 이어서 3단계를 살 수 있다");
        }
    }
}
