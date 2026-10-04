using System.Collections;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 2c 레일 위 광산수레 — 통제된 주행(속도·경사·입구 경사로·레버·끊긴 레일·스톨·탑승·플레이어 통과·E 우선순위).
    /// 수레는 레일 전용 설치물이라(SPEC 4-1) 무대는 늘 "레일 칸에 설치"(PlaceCartOn) 다 — 땅에 두는 경우가 없다.
    ///
    /// 구동은 전부 Yard.Step(1/60) — 주행은 MachineYard.Step 이 굴리고 Minecart 에는 Update 가 없다. 속도 측정은 폴리라인 거리/Step 횟수.
    /// </summary>
    public class RailCartTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        RailNetwork Rails => bootstrap.Yard.Rails;
        Minecart Cart => bootstrap.Cart;
        Inventory Inv => bootstrap.Inventory;
        ProjectMine.Player.SurfaceInteractor Interactor => bootstrap.Interactor;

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
            bootstrap.Yard.enabled = false;   // 이 파일은 Yard.Step 을 직접 부른다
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
        void Carve2(Vector3Int c) => CellStage.ClearColumn(World, c);

        /// <summary>수레를 레일 칸에 설치한다 (인벤 → 레일, 게임과 같은 경로). 놓여 있으면 먼저 걷는다.</summary>
        void PlaceCartOn(Vector3Int railCell)
        {
            if (Yard.CartPlaced) Assert.IsTrue(Yard.RemoveCart(), "무대: 먼저 놓인 수레를 못 걷었다");
            if (Inv.TotalCount(ItemType.Minecart) == 0) Inv.Add(ItemType.Minecart, 1);
            Yard.CanInstallCart(railCell, out var why);
            Assert.IsTrue(Yard.InstallCart(railCell), $"무대: {railCell} 에 수레를 못 놓았다: {why}");
        }

        /// <summary>플레이어를 CC 를 껐다 켜서 옮긴다. 토글하면 Unity 가 수레↔플레이어 충돌 무시를 잊으므로 다시 건다.</summary>
        void Place(Transform target, Vector3 position)
        {
            var cc = target.GetComponent<CharacterController>();
            bool was = cc != null && cc.enabled;
            if (was) cc.enabled = false;
            target.position = position;
            if (was) cc.enabled = true;
            Physics.SyncTransforms();
            Cart.ApplyCollisionIgnore();
        }

        string Reason(Vector3Int c, RailKind k, Facing f) { Rails.CanPlace(c, k, f, out var r); return r ?? "ok"; }

        List<Vector3Int> Line(Vector3Int from, Facing dir, int n)
        {
            var cells = new List<Vector3Int>();
            for (int i = 0; i < n; i++)
            {
                var c = from + dir.Delta() * i;
                Carve2(c);
                Assert.IsTrue(Rails.Place(c, RailKind.Flat, dir), $"{c}: {Reason(c, RailKind.Flat, dir)}");
                cells.Add(c);
            }
            World.FlushDirtyChunks();
            return cells;
        }

        Lever PutLever(Vector3Int railEnd, Facing side)
        {
            var cell = railEnd + side.Delta();
            Carve2(cell);
            Inv.Add(ItemType.Lever, 1);
            var lever = Yard.InstallLever(cell, side.Opposite());
            Assert.IsNotNull(lever, $"레버를 {cell} 에 못 놓았다: {LeverReason(cell, side.Opposite())}");
            return lever;
        }

        string LeverReason(Vector3Int c, Facing f) { Yard.CanInstallLever(c, f, out var r); return r ?? "ok"; }

        /// <summary>도착할 때까지 Step. 프레임 수를 돌려준다.</summary>
        int RunUntilStopped(int maxFrames, System.Action<int> onFrame = null)
        {
            int n = 0;
            while (Cart.IsTraveling && n < maxFrames)
            {
                Yard.Step(Dt);
                n++;
                onFrame?.Invoke(n);
            }
            return n;
        }

        // ── 1. 평지 속도 ─────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 평지_레일에서_레버로_보내면_6m_s_로_반대편_끝에_선다()
        {
            var a = Cell(20, TestDepth, 20);
            var line = Line(a, Facing.North, 21);   // 20 m
            var lever = PutLever(line[0], Facing.East);
            PlaceCartOn(line[0]);

            bool pulled = Yard.PullLever(lever, null, out string why);
            Assert.IsTrue(pulled, why);
            float length = Cart.LastTravelLength;
            int frames = RunUntilStopped(2000);
            Vector3 end = Cart.transform.position;
            float measured = length / (frames * Dt);
            var endCell = RailNetwork.FloorCenter(line[20]);

            Debug.Log($"[검증] 평지 레일 주행 (21칸, 폴리라인 {length:0.00}m)\n" +
                      $"        {frames}프레임 ({frames * Dt:0.00}초) → 실측 {measured:0.00} m/s (설정 {Cart.railSpeed}), 도착 {end} (끝 칸 중심 {endCell})\n" +
                      $"        걷기 4.5 / 달리기 7.5 (밀기는 없다), 레버 당김 {lever.Pulls}회");

            Assert.AreEqual(Cart.railSpeed, measured, Cart.railSpeed * 0.05f, "레일 속도가 설정값과 다르다");
            Assert.Less(Vector3.Distance(new Vector3(end.x, 0, end.z), new Vector3(endCell.x, 0, endCell.z)), 0.1f, "끝 칸 중심에 서지 않았다");
            Assert.IsFalse(Cart.IsTraveling);
            Assert.IsFalse(Cart.Stalled);
            Assert.IsTrue(Yard.CartRailCell(out var under) && under == line[20], "도착한 칸이 레일 위로 판정되지 않는다");
            yield return null;
        }

        // ── 2. 경사 ──────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 경사_레일_넷을_오르고_내려온다_높이가_단조롭다()
        {
            // 계단: 깊이 6 → 2 로 4칸 오른다. 경사 i 는 (30, y+i, 21+i) — 한 칸 앞으로 갈 때마다 한 블록 오른다.
            // 경사 i 의 앞 칸(30, y+i, 22+i)은 고체(디딤)이고 그 위가 경사 i+1 이다. 정적 스테이징(CellStage.StairUp): 걷는 칸을 비우고 각 칸 바로 아래를 정수 평면 바닥으로 채운다.
            var start = Cell(30, TestDepth, 20);
            Carve2(start);
            Assert.IsTrue(Rails.Place(start, RailKind.Flat, Facing.North));
            var cells = new List<Vector3Int> { start };
            var walk = CellStage.StairUp(World, start + Facing.North.Delta(), Facing.North, 4);   // 경사 4 + 꼭대기 1
            for (int i = 0; i < 4; i++)
            {
                var ramp = walk[i];
                Assert.AreEqual(new Vector3Int(30, start.y + i, 21 + i), ramp);
                Assert.IsTrue(Rails.Place(ramp, RailKind.Ramp, Facing.North), $"경사 {i}: {Reason(ramp, RailKind.Ramp, Facing.North)}");
                cells.Add(ramp);
            }
            var top = walk[4];
            Assert.AreEqual(new Vector3Int(30, start.y + 4, 25), top);
            Assert.IsTrue(Rails.Place(top, RailKind.Flat, Facing.North), Reason(top, RailKind.Flat, Facing.North));
            cells.Add(top);
            World.FlushDirtyChunks();
            var chainCheck = new List<Vector3Int>();
            Assert.IsTrue(Rails.TryGetChain(start, chainCheck) && chainCheck.Count == cells.Count, $"무대: 사슬 {chainCheck.Count}칸 (기대 {cells.Count})");
            var lever = PutLever(start, Facing.East);
            PlaceCartOn(start);

            Assert.IsTrue(Yard.PullLever(lever, null, out string why), why);
            float prevY = Cart.transform.position.y; bool monotonicUp = true;
            int up = RunUntilStopped(2000, _ =>
            {
                float y = Cart.transform.position.y;
                if (y < prevY - 1e-3f) monotonicUp = false;
                prevY = y;
            });
            Vector3 topPos = Cart.transform.position;
            bool atTop = Yard.CartRailCell(out var topCell);

            // 내려온다 (호출)
            Assert.IsTrue(Yard.PullLever(lever, null, out why), why);
            prevY = Cart.transform.position.y; bool monotonicDown = true;
            var rises = new StringBuilder();
            int down = RunUntilStopped(2000, n =>
            {
                var p = Cart.transform.position;
                if (p.y > prevY + 1e-3f)
                {
                    monotonicDown = false;
                    rises.Append($" [{n}f z {p.z:0.00} y {prevY:0.000}→{p.y:0.000} 충돌 {Cart.LastCollisionFlags}]");
                }
                prevY = p.y;
            });
            Vector3 bottomPos = Cart.transform.position;

            Debug.Log($"[검증] 45° 경사 레일 4개 오르내리기\n" +
                      $"        올라감 {up}프레임: y {start.y:0.00} → {topPos.y:0.00} (단조 상승={monotonicUp}), 도착 칸 {topCell} (레일 위={atTop})\n" +
                      $"        내려옴 {down}프레임: y → {bottomPos.y:0.00} (단조 하강={monotonicDown}), 막힘={Cart.Stalled}{rises}");

            Assert.IsTrue(monotonicUp, "오르는 중에 높이가 되돌아갔다 (미끄러짐)");
            Assert.AreEqual(cells[cells.Count - 1].y + RailSettings.DeckHeight, topPos.y, 0.05f, "꼭대기 높이가 안 맞는다");
            Assert.IsTrue(atTop && topCell == cells[cells.Count - 1]);
            Assert.IsTrue(monotonicDown);
            Assert.AreEqual(start.y + RailSettings.DeckHeight, bottomPos.y, 0.05f);
            Assert.IsFalse(Cart.Stalled);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 입구_경사로_레일을_내려갔다_올라온다()
        {
            int z = (int)SurfaceWorld.LaneZ;
            // 맨 트렌치 그대로 — 표면 추종 레일은 경사로 박스가 받쳐 지형 판정에서 면제다 (스테이징 없음)
            var top = new Vector3Int(SurfaceWorld.TrenchStartX - 1, 0, z);
            Assert.IsTrue(Rails.Place(top, RailKind.Flat, Facing.East), Reason(top, RailKind.Flat, Facing.East));
            for (int x = SurfaceWorld.TrenchStartX; x < SurfaceWorld.TrenchEndX; x++)
                Assert.IsTrue(Rails.Place(RailNetwork.SurfaceRampCell(x, z), RailKind.Flat, Facing.East));
            var landing = new Vector3Int(SurfaceWorld.TrenchEndX, -SurfaceWorld.TrenchDepth, z);
            var landing2 = landing + Facing.East.Delta();
            Assert.IsTrue(Rails.Place(landing, RailKind.Flat, Facing.East), Reason(landing, RailKind.Flat, Facing.East));
            Assert.IsTrue(Rails.Place(landing2, RailKind.Flat, Facing.East), Reason(landing2, RailKind.Flat, Facing.East));
            var lever = PutLever(top, Facing.North);   // 지상 끝 옆 (z+1)
            PlaceCartOn(top);

            Assert.IsTrue(Yard.PullLever(lever, null, out string why), why);
            float maxGap = 0f; float prevY = Cart.transform.position.y; bool monotonic = true; float maxRise = 0f;
            int down = RunUntilStopped(2000, n =>
            {
                var p = Cart.transform.position;
                if (p.x > SurfaceWorld.TrenchStartX + 0.3f && p.x < SurfaceWorld.TrenchEndX - 0.3f)
                    maxGap = Mathf.Max(maxGap, Mathf.Abs(p.y - (RailNetwork.SurfaceRampTop(p.x) + RailSettings.DeckHeight)));
                // 첫 프레임은 바닥(0)에서 덱(+0.08)으로 올라서는 프레임이라 뺀다
                if (n > 1 && p.y > prevY + 1e-3f) { monotonic = false; maxRise = Mathf.Max(maxRise, p.y - prevY); }
                prevY = p.y;
            });
            Vector3 bottom = Cart.transform.position;
            bool onLanding = Yard.CartRailCell(out var bottomCell);

            Assert.IsTrue(Yard.PullLever(lever, null, out why), why);   // 호출 — 다시 올라온다
            int up = RunUntilStopped(2000);
            Vector3 back = Cart.transform.position;

            Debug.Log($"[검증] 입구 경사로(29°) 레일 왕복 (지상 1 + 경사로 9 + 착지 2)\n" +
                      $"        내려감 {down}프레임: y {top.y + RailSettings.DeckHeight:0.00} → {bottom.y:0.00}, x {bottom.x:0.00}, 표면과의 최대 차 {maxGap:0.000}m, 단조={monotonic} (최대 되오름 {maxRise:0.000}), 도착 칸 {bottomCell} 레일 위={onLanding}\n" +
                      $"        올라옴 {up}프레임: y {back.y:0.00}, x {back.x:0.00}, 막힘={Cart.Stalled}");

            Assert.AreEqual(-SurfaceWorld.TrenchDepth + RailSettings.DeckHeight, bottom.y, 0.1f, "경사로 바닥에 닿지 않았다");
            Assert.Less(maxGap, 0.15f, "경사로 위에서 표면에서 떴거나 파묻혔다");
            Assert.IsTrue(monotonic, "내려가는 중에 튀어 올랐다");
            Assert.IsTrue(onLanding && bottomCell == landing2);
            Assert.AreEqual(top.y + RailSettings.DeckHeight, back.y, 0.1f, "경사로를 다시 올라오지 못했다");
            Assert.IsFalse(Cart.Stalled);
            yield return null;
        }

        // ── 2-b. 평탄화로 짠 계단 위의 경사 레일 (B-2) ───────────────────────────────

        /// <summary>평탄화 도구와 같은 컨텍스트 — 드릴을 쥐었고 인벤 제한은 없으며 설치물 보호는 Yard 가 본다.</summary>
        FlattenContext FlattenCtx() => new FlattenContext { Tier = PickaxeTier.Drill, HasPickaxe = true, Protection = Yard };

        FlattenPlan Flatten(Vector3Int cell)
        {
            var plan = TerrainFlattener.TryFlatten(World, cell, FlattenCtx());
            World.FlushDirtyChunks();
            return plan;
        }

        /// <summary>
        /// 45° 자연 비탈을 판다: z 가 1m 늘 때마다 표면이 1m 오른다 (표면 높이 = origin.y + (z - (origin.z + 0.5))) — origin 칸의 한가운데에서 정확히 칸 바닥 높이를 지난다.
        /// x 칸 [xMin, xMax], z 칸 [zMin, zMax], y 는 origin.y-4 … origin.y+9 의 표본을 표면과의 세로 거리(SDF)로 쓴다 — 평면 아래 고체, 위 공기, 재질 약한 돌.
        /// 지형 생성이 만드는 자연 표면과 같은 종류의 값(0.75/0.25 식으로 표면 둘레에서 선형 보간)이라 이진 스테이징(1.0/0)과 다른 모양이다.
        /// </summary>
        void BuildIncline(Vector3Int origin, int xMin, int xMax, int zMin, int zMax)
        {
            const int N = WorldSettings.SamplesPerMeter;
            int i0 = xMin * N, i1 = (xMax + 1) * N - 1;
            int k0 = zMin * N, k1 = (zMax + 1) * N - 1;
            int j0 = Mathf.Max(0, (origin.y - 4 - WorldSettings.MinY) * N), j1 = Mathf.Min(DensityField.SY - 1, (origin.y + 9 - WorldSettings.MinY) * N - 1);
            var density = World.Field.Density; var material = World.Field.Material;
            for (int k = k0; k <= k1; k++)
            {
                float surface = origin.y + (WorldSettings.SampleCenter(k) - (origin.z + 0.5f));
                for (int j = j0; j <= j1; j++)
                {
                    ushort d = DensityScale.FromSignedDistance(WorldSettings.SampleCenterY(j) - surface);
                    for (int i = i0; i <= i1; i++)
                    {
                        int n = DensityField.Index(i, j, k);
                        density[n] = d;
                        material[n] = (byte)BlockType.WeakStone;
                    }
                }
            }
            World.MarkDirtyRange(i0, j0, k0, i1, j1, k1);
            World.FlushDirtyChunks();
        }

        struct StairRun
        {
            public bool MonotonicUp, MonotonicDown, AtTop, Stalled;
            public int UpFrames, DownFrames;
            public float TopY, BottomY;
            public Vector3Int TopCell;
        }

        /// <summary>시작 칸의 레버로 꼭대기까지 보냈다가 호출해 내려오게 한다 (경사_레일_넷을_오르고_내려온다 와 같은 측정).</summary>
        StairRun RunUpAndDown(Lever lever, Vector3Int start)
        {
            var run = new StairRun { MonotonicUp = true, MonotonicDown = true };
            PlaceCartOn(start);
            Assert.IsTrue(Yard.PullLever(lever, null, out string why), why);
            float prevY = Cart.transform.position.y;
            run.UpFrames = RunUntilStopped(3000, _ =>
            {
                float y = Cart.transform.position.y;
                if (y < prevY - 1e-3f) run.MonotonicUp = false;
                prevY = y;
            });
            run.TopY = Cart.transform.position.y;
            run.AtTop = Yard.CartRailCell(out run.TopCell);

            Assert.IsTrue(Yard.PullLever(lever, null, out why), why);
            prevY = Cart.transform.position.y;
            run.DownFrames = RunUntilStopped(3000, _ =>
            {
                float y = Cart.transform.position.y;
                if (y > prevY + 1e-3f) run.MonotonicDown = false;
                prevY = y;
            });
            run.BottomY = Cart.transform.position.y;
            run.Stalled = Cart.Stalled;
            return run;
        }

        [UnityTest]
        public IEnumerator 자연_비탈은_거부되고_평탄화로_짠_계단_위에_경사_레일을_놓으면_사슬이_이어지고_수레가_오르내린다_정적_스테이징과_같은_판정이_선다()
        {
            var sb = new StringBuilder("[검증] 평탄화로 짠 계단 위 경사 레일 4개 (+ 정적 스테이징 쌍둥이)" + System.Environment.NewLine);
            var origin = Cell(30, TestDepth, 24);                                   // 첫 경사 칸 c0 (바닥 y)
            var start = origin + Facing.South.Delta();                              // 평 레일 시작 (c0 와 같은 높이)
            var leverCell = start + Facing.East.Delta();
            var walk = new Vector3Int[5];                                           // c0 … c3 = 경사, c4 = 꼭대기
            for (int i = 0; i < walk.Length; i++) walk[i] = origin + (Facing.North.Delta() + Vector3Int.up) * i;
            BuildIncline(origin, 27, 34, 20, 32);

            // 1) 자연 비탈 위: 전부 거부 — 사유가 칸마다 있다
            var before = new List<string>();
            var cellsToFlatten = new List<Vector3Int> { start, leverCell };
            cellsToFlatten.AddRange(walk);
            Assert.IsFalse(Rails.CanPlace(start, RailKind.Flat, Facing.North, out string startWhy), "무대: 자연 비탈에 평 레일이 놓였다");
            before.Add($"시작 평 {start}: \"{startWhy}\"");
            for (int i = 0; i < 4; i++)
            {
                Assert.IsFalse(Rails.CanPlace(walk[i], RailKind.Ramp, Facing.North, out string why), $"무대: 자연 비탈에 경사 {i} 가 놓였다");
                before.Add($"경사 {i} {walk[i]}: \"{why}\"");
            }
            sb.AppendLine("        자연 비탈(45°, 칸 가운데에서 바닥 높이를 지남) 위 설치 판정:");
            foreach (var line in before) sb.AppendLine("          " + line);

            // 2) 칸마다 평탄화 (바닥 y, y+1, …) — 설치물을 놓기 **전에** 다 다듬는다 (경사 레일이 서면 그 출구 칸은 보호돼 다듬을 수 없다)
            var plans = new StringBuilder();
            foreach (var c in cellsToFlatten)
            {
                var plan = Flatten(c);
                plans.Append($"{c}:{(plan.Ok ? $"ok(변경 {plan.ChangeCount})" : plan.Reason)} ");
                Assert.IsTrue(plan.Ok, $"{c} 평탄화가 거부됐다: {plan.Reason}");
            }
            sb.AppendLine("        평탄화: " + plans);

            // 3) 이제 놓인다: 평(시작) - 경사 x4 - 평(꼭대기), 사슬 한 줄
            Assert.IsTrue(Rails.Place(start, RailKind.Flat, Facing.North), Reason(start, RailKind.Flat, Facing.North));
            for (int i = 0; i < 4; i++) Assert.IsTrue(Rails.Place(walk[i], RailKind.Ramp, Facing.North), $"경사 {i}: {Reason(walk[i], RailKind.Ramp, Facing.North)}");
            Assert.IsTrue(Rails.Place(walk[4], RailKind.Flat, Facing.North), Reason(walk[4], RailKind.Flat, Facing.North));
            World.FlushDirtyChunks();
            var chain = new List<Vector3Int>();
            Assert.IsTrue(Rails.TryGetChain(start, chain), "고리");
            sb.AppendLine($"        사슬 {chain.Count}칸: {chain[0]} … {chain[chain.Count - 1]}");
            Assert.AreEqual(6, chain.Count, "평탄화한 계단 위 사슬이 안 이어졌다");

            // 4) 정적 스테이징 쌍둥이(CellStage.StairUp) — 같은 판정이 서야 한다
            var origin2 = Cell(44, TestDepth, 24);
            var start2 = origin2 + Facing.South.Delta();
            Carve2(start2);
            var walk2 = CellStage.StairUp(World, origin2, Facing.North, 4);
            World.FlushDirtyChunks();
            var verdicts = new StringBuilder();
            for (int i = 0; i < 5; i++)
            {
                var v1 = PlacementGround.Evaluate(World.Field, walk[i], out float dev1);
                var v2 = PlacementGround.Evaluate(World.Field, walk2[i], out float dev2);
                verdicts.Append($"[{i}] 평탄화 {v1}({dev1:0.000}) / 정적 {v2}({dev2:0.000})  ");
                Assert.AreEqual(PlacementGround.Verdict.Ok, v1, $"평탄화한 계단 {i}");
                Assert.AreEqual(PlacementGround.Verdict.Ok, v2, $"정적 계단 {i}");
            }
            sb.AppendLine("        지지 판정 Ok 쌍: " + verdicts);
            Assert.IsTrue(Rails.Place(start2, RailKind.Flat, Facing.North), Reason(start2, RailKind.Flat, Facing.North));
            for (int i = 0; i < 4; i++) Assert.IsTrue(Rails.Place(walk2[i], RailKind.Ramp, Facing.North), $"정적 경사 {i}: {Reason(walk2[i], RailKind.Ramp, Facing.North)}");
            Assert.IsTrue(Rails.Place(walk2[4], RailKind.Flat, Facing.North));
            var chain2 = new List<Vector3Int>();
            Assert.IsTrue(Rails.TryGetChain(start2, chain2));
            Assert.AreEqual(chain.Count, chain2.Count, "두 계단의 사슬 길이가 다르다");

            // 5) 수레: 둘 다 오르고 내려온다 (레버 칸도 같은 방식으로: 평탄화 계단은 다듬은 칸에, 정적은 비운 칸에)
            Inv.Add(ItemType.Lever, 2);
            var lever1 = Yard.InstallLever(leverCell, Facing.West);
            Assert.IsNotNull(lever1, $"평탄화 쪽 레버: {LeverReason(leverCell, Facing.West)}");
            var lever2 = PutLever(start2, Facing.East);
            var run1 = RunUpAndDown(lever1, start);
            var run2 = RunUpAndDown(lever2, start2);
            sb.AppendLine($"        평탄화 계단 수레: 올라감 {run1.UpFrames}프레임 y → {run1.TopY:0.00} (단조 상승={run1.MonotonicUp}, 도착 {run1.TopCell} 레일 위={run1.AtTop}), 내려옴 {run1.DownFrames}프레임 y → {run1.BottomY:0.00} (단조 하강={run1.MonotonicDown}), 막힘={run1.Stalled}");
            sb.AppendLine($"        정적 스테이징 수레: 올라감 {run2.UpFrames}프레임 y → {run2.TopY:0.00} (단조 상승={run2.MonotonicUp}, 도착 {run2.TopCell} 레일 위={run2.AtTop}), 내려옴 {run2.DownFrames}프레임 y → {run2.BottomY:0.00} (단조 하강={run2.MonotonicDown}), 막힘={run2.Stalled}");
            Debug.Log(sb.ToString());

            foreach (var (label, run, top, bottom) in new[] { ("평탄화", run1, walk[4], start), ("정적", run2, walk2[4], start2) })
            {
                Assert.IsFalse(run.Stalled, $"{label} 계단에서 수레가 막혔다");
                Assert.IsTrue(run.MonotonicUp, $"{label}: 오르는 중에 높이가 되돌아갔다");
                Assert.IsTrue(run.MonotonicDown, $"{label}: 내려오는 중에 튀어 올랐다");
                Assert.IsTrue(run.AtTop && run.TopCell == top, $"{label}: 꼭대기 레일 칸에 도착하지 않았다 ({run.TopCell})");
                Assert.AreEqual(top.y + RailSettings.DeckHeight, run.TopY, 0.05f, $"{label}: 꼭대기 높이가 안 맞는다");
                Assert.AreEqual(bottom.y + RailSettings.DeckHeight, run.BottomY, 0.05f, $"{label}: 시작 높이로 못 내려왔다");
            }
            yield return null;
        }

        // ── 3. 레버 규칙 ─────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 레버는_반대편_끝으로_보내고_거기_있으면_부르고_중간이면_반대편으로_보낸다()
        {
            var a = Cell(20, TestDepth, 40);
            var line = Line(a, Facing.East, 8);
            var lever = PutLever(line[0], Facing.North);
            var sb = new StringBuilder("[검증] 레버 규칙 (8칸, 레버는 서쪽 끝)" + System.Environment.NewLine);

            // 수레가 설치돼 있지 않으면 (인벤에 든 채)
            Assert.IsFalse(Yard.CartPlaced);
            bool none = Yard.PullLever(lever, null, out string whyNone);
            sb.AppendLine($"        수레 미설치: {none} \"{whyNone}\"");

            // 레버 쪽 끝 → 반대편 끝
            PlaceCartOn(line[0]);
            Assert.IsTrue(Yard.PullLever(lever, null, out string w1), w1);
            RunUntilStopped(2000);
            Yard.CartRailCell(out var afterFirst);
            sb.AppendLine($"        레버 끝에서 출발 → 도착 {afterFirst} (기대 {line[7]})");

            // 반대편 끝 → 호출
            Assert.IsTrue(Yard.PullLever(lever, null, out string w2), w2);
            RunUntilStopped(2000);
            Yard.CartRailCell(out var afterCall);
            sb.AppendLine($"        반대편 끝에서 당김(호출) → 도착 {afterCall} (기대 {line[0]})");

            // 중간에서 → 반대편 끝
            PlaceCartOn(line[3]);
            Assert.IsTrue(Yard.PullLever(lever, null, out string w3), w3);
            RunUntilStopped(2000);
            Yard.CartRailCell(out var afterMid);
            sb.AppendLine($"        중간(4번째)에서 당김 → 도착 {afterMid} (기대 {line[7]})");

            // 달리는 중엔 거부
            Assert.IsTrue(Yard.PullLever(lever, null, out string w4), w4);
            Yard.Step(Dt);
            bool whileMoving = Yard.PullLever(lever, null, out string whyMoving);
            sb.AppendLine($"        달리는 중 당김: {whileMoving} \"{whyMoving}\"");
            RunUntilStopped(2000);
            sb.AppendLine($"        레버 상태 문구: \"{Yard.LeverStatus(lever)}\"");
            Debug.Log(sb.ToString());

            Assert.IsFalse(none); StringAssert.Contains("레일 위에 없다", whyNone);
            Assert.AreEqual(line[7], afterFirst);
            Assert.AreEqual(line[0], afterCall);
            Assert.AreEqual(line[7], afterMid);
            Assert.IsFalse(whileMoving); StringAssert.Contains("달리는 중", whyMoving);
            yield return null;
        }

        // ── 4. 끊긴 레일 / 철거 규칙 / 스톨 ─────────────────────────────────

        [UnityTest]
        public IEnumerator 끊긴_레일은_그_끝에서_멈추고_수레_아래와_주행_중엔_철거가_거부된다()
        {
            var a = Cell(20, TestDepth, 50);
            var line = Line(a, Facing.East, 10);
            var lever = PutLever(line[0], Facing.North);
            PlaceCartOn(line[0]);

            // 수레 아래 레일은 못 뽑는다
            bool underOk = Yard.CanRemoveRail(line[0], out string underWhy);
            // 가운데를 뽑아 두 사슬로 나눈다 (5번째 칸)
            Assert.IsTrue(Yard.CanRemoveRail(line[5], out _));
            Inv.SetSlot(5, ItemType.None, 0);
            Assert.IsTrue(Yard.RemoveRail(line[5], out _));

            Assert.IsTrue(Yard.PullLever(lever, null, out string why), why);
            Yard.Step(Dt);
            bool movingOk = Yard.CanRemoveRail(line[2], out string movingWhy);   // 주행 중 철거 거부
            bool cartMovingOk = Yard.CanRemoveCart(out string cartMovingWhy);     // 달리는 수레 자체도 X 로 못 걷는다 (SPEC 4-1)
            bool cartMovingRemoved = Yard.RemoveCart();
            bool cartKeptRunning = Yard.CartPlaced && Cart.IsTraveling;
            RunUntilStopped(2000);
            Yard.CartRailCell(out var stopped);

            Debug.Log($"[검증] 끊긴 레일과 철거 규칙 (10칸 중 6번째를 뽑음)\n" +
                      $"        수레 아래 철거: {underOk} \"{underWhy}\" / 주행 중 레일 철거: {movingOk} \"{movingWhy}\" / 주행 중 수레 철거: {cartMovingOk} \"{cartMovingWhy}\" RemoveCart={cartMovingRemoved}, 계속 달림={cartKeptRunning}\n" +
                      $"        출발 → 멈춘 칸 {stopped} (기대: 끊긴 곳 앞 {line[4]}), 막힘={Cart.Stalled}, 달리는 중={Cart.IsTraveling}");

            Assert.IsFalse(underOk); StringAssert.Contains("위에 있다", underWhy);
            Assert.IsFalse(movingOk); StringAssert.Contains("달리는 중", movingWhy);
            Assert.IsFalse(cartMovingOk); StringAssert.Contains("달리는 중", cartMovingWhy); Assert.IsFalse(cartMovingRemoved); Assert.IsTrue(cartKeptRunning, "달리는 수레가 걷혔다");
            Assert.AreEqual(line[4], stopped, "끊긴 곳 앞 끝에서 멈추지 않았다");
            Assert.IsFalse(Cart.Stalled);
            Assert.IsFalse(Cart.IsTraveling);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 길이_막히면_스톨_가드가_멈추고_철거가_다시_풀린다()
        {
            var a = Cell(20, TestDepth, 55);
            var line = Line(a, Facing.East, 8);
            var lever = PutLever(line[0], Facing.North);
            PlaceCartOn(line[0]);
            // 레일을 놓은 뒤 4번째 칸을 돌로 메운다 (치트·굴착 복원이 그럴 수 있다)
            var wall = line[4];
            CellStage.FillCell(World, wall, BlockType.WeakStone);
            CellStage.FillCell(World, wall + Vector3Int.up, BlockType.WeakStone);
            World.FlushDirtyChunks();
            Physics.SyncTransforms();

            Assert.IsTrue(Yard.PullLever(lever, null, out string why), why);
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("레일이 막혀"));
            int frames = RunUntilStopped(2000);
            Vector3 stop = Cart.transform.position;
            bool canRemoveNow = Yard.CanRemoveRail(line[1], out _);

            Debug.Log($"[검증] 스톨 가드 (4번째 칸을 돌로 메움)\n" +
                      $"        {frames}프레임 뒤 멈춤 @ {stop} (x {stop.x:0.00} < 벽 {wall.x}), 막힘={Cart.Stalled}, 달리는 중={Cart.IsTraveling}\n" +
                      $"        멈춘 뒤 다른 레일 철거 가능={canRemoveNow}");

            Assert.IsTrue(Cart.Stalled, "막혔는데 스톨로 끝나지 않았다");
            Assert.IsFalse(Cart.IsTraveling, "영원히 달리는 중이다");
            Assert.Less(stop.x, wall.x, "벽을 뚫고 갔다");
            Assert.Less(frames, 200, "스톨 판정이 너무 늦다");
            Assert.IsTrue(canRemoveNow, "멈췄는데 철거가 잠겨 있다");
            yield return null;
        }

        // ── 5. 탑승 / 플레이어 통과 ─────────────────────────────────────────

        [UnityTest]
        public IEnumerator 타고_출발하면_플레이어가_따라가고_도착하면_내리며_TAB을_열어도_계속_탄다()
        {
            var a = Cell(20, TestDepth, 60);
            var line = Line(a, Facing.East, 12);
            var lever = PutLever(line[0], Facing.North);
            var player = bootstrap.PlayerController;
            PlaceCartOn(line[0]);
            Carve2(line[0] + Facing.West.Delta());
            Place(player.transform, RailNetwork.FloorCenter(line[0]) + new Vector3(-1.2f, 0f, 0f));   // 수레 3m 안

            bool canRide = Interactor.CanRideCart();
            Assert.IsTrue(Interactor.PullLever(lever, true, out string why), why);
            bool ridingAtStart = player.IsRiding; bool proneAtStart = player.IsProne;
            float maxDist = 0f;
            int half = 0;
            RunUntilStopped(2000, n =>
            {
                float d = Vector3.Distance(new Vector3(player.transform.position.x, 0, player.transform.position.z),
                                           new Vector3(Cart.transform.position.x, 0, Cart.transform.position.z));
                maxDist = Mathf.Max(maxDist, d);
                if (n == 30)
                {
                    // 달리는 중 TAB — 모달이 열려도(컨트롤러 enabled 토글) 탑승은 유지돼야 한다
                    Interactor.ToggleInventory();
                    half = player.IsRiding ? 1 : 0;
                    Interactor.SetInventoryOpen(false);
                }
            });
            bool ridingAtEnd = player.IsRiding;
            float endDist = Vector3.Distance(player.transform.position, Cart.transform.position);

            Debug.Log($"[검증] 탑승\n" +
                      $"        3m 안={canRide} → 타고 출발: 탑승={ridingAtStart} 엎드림={proneAtStart}\n" +
                      $"        달리는 동안 수평 최대 거리 {maxDist:0.00}m, 30프레임에 TAB 열고 닫음 → 탑승 유지={half == 1}\n" +
                      $"        도착: 탑승={ridingAtEnd}, 플레이어-수레 거리 {endDist:0.00}m, 플레이어 y {player.transform.position.y:0.00} (수레 {Cart.transform.position.y:0.00} + 자리 {player.rideSeatHeight})");

            Assert.IsTrue(canRide);
            Assert.IsTrue(ridingAtStart); Assert.IsTrue(proneAtStart, "타면 엎드린 키(0.7)여야 2블록 갱도 천장에 안 닿는다");
            Assert.Less(maxDist, 0.2f, "플레이어가 수레를 못 따라갔다");
            Assert.AreEqual(1, half, "TAB 을 여닫았더니 탑승이 풀렸다");
            Assert.IsFalse(ridingAtEnd, "도착했는데 안 내렸다");
            Assert.Less(endDist, 1.0f);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 한칸_갱도에서_레일_위에_선_플레이어를_수레가_지나간다()
        {
            // z=62 한 줄, 2칸 높이 — 좌우는 고체라 폭이 1칸이다
            var a = Cell(20, TestDepth, 62);
            var line = Line(a, Facing.East, 10);
            var lever = PutLever(line[0], Facing.North);   // 레버는 옆 칸(z+1)에 — 그 칸만 판다
            var player = bootstrap.PlayerController.transform;
            PlaceCartOn(line[0]);
            Place(player, RailNetwork.FloorCenter(line[5]));   // 레일 한가운데 서 있다

            Assert.IsTrue(Yard.PullLever(lever, null, out string why), why);
            RunUntilStopped(2000);
            Yard.CartRailCell(out var end);

            Debug.Log($"[검증] 1칸 갱도, 레일 위 플레이어 통과\n" +
                      $"        플레이어 {player.position} 위를 지나 도착 {end} (기대 {line[9]}), 막힘={Cart.Stalled}");
            Assert.AreEqual(line[9], end, "플레이어에 막혔다");
            Assert.IsFalse(Cart.Stalled);
            yield return null;
        }

        // ── 7. E 우선순위 ───────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 수레_옆_레버를_조준하고_E를_누르면_수레가_아니라_레버_UI가_열린다()
        {
            var a = Cell(20, TestDepth, 64 - 4);
            var line = Line(a, Facing.East, 4);
            var lever = PutLever(line[0], Facing.North);
            PlaceCartOn(line[0]);
            // 레버 남쪽 두 칸 뒤에 서서 레버 칸 바닥을 본다 (수레는 2.5m 안에 있다)
            AimRig.AimAtFloor(bootstrap, lever.Cell, Facing.North);
            Assert.IsTrue(Interactor.TryGetAimCell(out var aim) && aim == lever.Cell, $"무대: 레버 칸 조준 실패 ({aim})");
            bool cartNear = Cart.InRange(bootstrap.PlayerController.transform.position);

            Interactor.HandleInteract();
            yield return null;
            bool leverOpen = bootstrap.LeverView.IsOpen, cartOpen = bootstrap.CartView.IsOpen;
            string status = bootstrap.LeverView.StatusText;
            Interactor.HandleInteract();   // E 로 닫힌다
            yield return null;
            bool closed = !bootstrap.LeverView.IsOpen;

            Debug.Log($"[검증] E 우선순위 — 레버를 조준, 수레 3m 안({cartNear})\n" +
                      $"        E: 레버 UI={leverOpen} 수레 UI={cartOpen}, 상태 \"{status}\" / 다시 E → 닫힘={closed}");
            Assert.IsTrue(cartNear, "무대: 수레가 3m 안이어야 우선순위 검사가 된다");
            Assert.IsTrue(leverOpen, "레버를 보고 E 를 눌렀는데 레버 UI 가 안 열렸다");
            Assert.IsFalse(cartOpen);
            StringAssert.Contains("이 끝에 있음", status);
            Assert.IsTrue(closed);
        }

        // ── 8. 탑승 중 수동 운전(W/S) ───────────────────────────────────────

        [UnityTest]
        public IEnumerator 탑승_중_S를_누르면_후진하고_손을_떼면_다시_자동으로_목적지에_도착한다()
        {
            var a = Cell(10, TestDepth, 40);
            var line = Line(a, Facing.East, 12);
            var lever = PutLever(line[0], Facing.North);
            var player = bootstrap.PlayerController;
            PlaceCartOn(line[0]);
            Carve2(line[0] + Facing.West.Delta());
            Place(player.transform, RailNetwork.FloorCenter(line[0]) + new Vector3(-1.2f, 0f, 0f));

            Assert.IsTrue(Interactor.PullLever(lever, true, out string why), why);
            Assert.IsTrue(player.IsRiding, "무대: 타고 출발했는데 안 탔다");

            // 30프레임(0.5초) 그냥 자동으로 달리게 둔다.
            for (int i = 0; i < 30; i++) Yard.Step(Dt);
            float traveledBeforeReverse = Cart.Traveled;

            // 이어서 30프레임 동안 S 를 누른 것으로 조향한다 — 진행 거리가 줄어야 한다.
            for (int i = 0; i < 30; i++) { Cart.ManualSteer = -1f; Yard.Step(Dt); }
            float traveledAfterReverse = Cart.Traveled;

            // 손을 뗀다(조향 0) — 다시 목적지를 향해 자동으로 이어가 결국 도착·하차한다.
            Cart.ManualSteer = 0f;
            int frames = RunUntilStopped(3000);
            bool ridingAtEnd = player.IsRiding;
            Yard.CartRailCell(out var endCell);

            Debug.Log($"[검증] 탑승 중 S 로 후진 → 손을 떼면 다시 자동으로 도착\n" +
                      $"        0.5초 자동 주행: {traveledBeforeReverse:0.00}m 진행\n" +
                      $"        이어서 S 0.5초: {traveledAfterReverse:0.00}m (줄어야)\n" +
                      $"        손 떼고 {frames}프레임 뒤: 탑승={ridingAtEnd}(False 여야), 도착 칸 {endCell}(기대 {line[11]})");

            Assert.Greater(traveledBeforeReverse, 0f, "무대: 자동 주행이 아예 안 갔다");
            Assert.Less(traveledAfterReverse, traveledBeforeReverse, "S 를 눌렀는데 후진하지 않았다");
            Assert.IsFalse(ridingAtEnd, "도착했는데 안 내렸다");
            Assert.AreEqual(line[11], endCell);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 탑승하지_않은_빈_수레는_수동_조향을_무시하고_늘_자동으로_간다()
        {
            var a = Cell(10, TestDepth, 42);
            var line = Line(a, Facing.East, 8);
            var lever = PutLever(line[0], Facing.North);
            PlaceCartOn(line[0]);

            Assert.IsTrue(Yard.PullLever(lever, null, out string why), why);   // 탑승 없이 [출발]
            Assert.IsNull(Cart.Rider, "무대: 아무도 안 탔어야 한다");

            // 남은 값이 있더라도(예: 이전 탑승의 흔적) 탑승자가 없으면 무시되고 계속 전진해야 한다.
            Cart.ManualSteer = -1f;
            int frames = RunUntilStopped(2000);
            Yard.CartRailCell(out var endCell);

            Debug.Log($"[검증] 탑승 없는 수레 — 수동 조향(-1) 을 줘도 자동으로 끝까지 간다\n" +
                      $"        {frames}프레임 뒤 도착 {endCell} (기대 {line[7]}), 막힘={Cart.Stalled}");

            Assert.IsFalse(Cart.Stalled);
            Assert.AreEqual(line[7], endCell, "탑승자가 없는데 수동 조향이 반영돼 후진했다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 계속_후진하면_시작_쪽_끝에서_멈추고_내리지_않는다()
        {
            var a = Cell(10, TestDepth, 44);
            var line = Line(a, Facing.East, 6);
            var lever = PutLever(line[0], Facing.North);
            var player = bootstrap.PlayerController;
            PlaceCartOn(line[0]);
            Carve2(line[0] + Facing.West.Delta());
            Place(player.transform, RailNetwork.FloorCenter(line[0]) + new Vector3(-1.2f, 0f, 0f));

            Assert.IsTrue(Interactor.PullLever(lever, true, out string why), why);

            // 처음부터 끝까지 S 만 누른다 — 원래 출발점(0)에서 더 못 내려가고 거기 멈춰야 한다(내리지 않는다).
            for (int i = 0; i < 300; i++) { Cart.ManualSteer = -1f; Yard.Step(Dt); }
            float traveled = Cart.Traveled;
            bool stillRiding = player.IsRiding;
            bool stillTraveling = Cart.IsTraveling;
            Vector3 posAfterStop = Cart.transform.position;

            // 몇 프레임 더 눌러도 더 내려가지 않는다(0 에서 그대로).
            for (int i = 0; i < 10; i++) { Cart.ManualSteer = -1f; Yard.Step(Dt); }

            Debug.Log($"[검증] 계속 후진 — 시작 쪽 끝(0)에서 멈추고 안 내린다\n" +
                      $"        진행 거리 {traveled:0.000}m(0 이어야), 탑승 유지={stillRiding}, 주행 상태 유지={stillTraveling}\n" +
                      $"        더 눌러도 위치 그대로: {(Cart.transform.position - posAfterStop).magnitude:0.000}m 움직임");

            Assert.AreEqual(0f, traveled, 0.001f, "시작 쪽 끝을 넘어 진행 거리가 음수로 내려갔다(클램프 실패)");
            Assert.IsTrue(stillRiding, "출발점으로 후진했을 뿐인데 내려졌다");
            Assert.IsTrue(stillTraveling, "출발점 도달이 '도착'으로 처리돼 주행이 끝나 버렸다");
            Assert.Less((Cart.transform.position - posAfterStop).magnitude, 0.01f, "0 에 닿은 뒤에도 더 뒤로 움직였다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 탑승_중_화면에_WS_운전_안내가_뜬다()
        {
            var a = Cell(10, TestDepth, 46);
            var line = Line(a, Facing.East, 6);
            var lever = PutLever(line[0], Facing.North);
            var player = bootstrap.PlayerController;
            PlaceCartOn(line[0]);
            Carve2(line[0] + Facing.West.Delta());
            Place(player.transform, RailNetwork.FloorCenter(line[0]) + new Vector3(-1.2f, 0f, 0f));

            Assert.IsTrue(Interactor.PullLever(lever, true, out string why), why);
            Assert.IsTrue(player.IsRiding, "무대: 타고 출발했는데 안 탔다");

            // 이 파일의 다른 테스트와 달리 Update() 가 실제로 한 번 돌아야 리딩 분기의 HUD 갱신을 본다.
            Interactor.enabled = true;
            yield return null;
            string hint = bootstrap.Hud.BlockerText;
            Interactor.enabled = false;

            Debug.Log($"[검증] 탑승 중 조작 안내\n        안내 \"{hint}\" (기존 [키] 형식이어야)");

            Assert.AreEqual("[W/S] 운전", hint);
        }

        // ── 9. F 키 탑승·하차 ─────────────────────────────────────────────────

        /// <summary>사슬 안 이웃 칸 중심 — TryFindDismountSpot 이 골라야 할 자리를 프로덕션 API로 그대로 계산한다.</summary>
        Vector3 ExpectedDismountSpot(Vector3Int cartCell)
        {
            var neighbors = new List<Vector3Int>();
            int n = Rails.Neighbors(cartCell, neighbors);
            Assert.Greater(n, 0, "무대: 이웃 레일이 없다 — 사슬이 한 칸뿐인가?");
            Assert.IsTrue(Rails.TryGet(neighbors[0], out var neighborPiece));
            return RailNetwork.CenterPoint(neighborPiece);
        }

        [UnityTest]
        public IEnumerator F로_3m_안에서_타면_자동_출발하지_않고_그_자리에_선다()
        {
            var line = Line(Cell(50, TestDepth, 20), Facing.East, 8);
            var player = bootstrap.PlayerController;
            PlaceCartOn(line[4]);   // 사슬 한가운데 — 양쪽 다 갈 수 있다
            Place(player.transform, Cart.transform.position);   // 수레 위 — 3m 안

            string blocked = Interactor.RideBlockedReason();
            Interactor.HandleRideToggle();
            bool riding = player.IsRiding;
            bool traveling = Cart.IsTraveling;
            bool autoAdvance = Cart.AutoAdvance;
            Vector3 before = Cart.transform.position;

            // 아무 조향도 안 준 채 0.5초 — 레버 [타고 출발]이었다면 이미 움직였을 시간이다.
            for (int i = 0; i < 30; i++) Yard.Step(Dt);
            Vector3 after = Cart.transform.position;

            Debug.Log($"[검증] F 탑승 — 자동 출발 없음\n" +
                      $"        타기 전 사유(null 이어야)=\"{blocked}\" → F: 탑승={riding} 주행상태={traveling} AutoAdvance={autoAdvance}\n" +
                      $"        0.5초 방치 후 이동 거리 {(after - before).magnitude:0.000}m (0 이어야)");

            Assert.IsNull(blocked, "무대: 3m 안인데 탈 수 없다고 나온다");
            Assert.IsTrue(riding, "F 로 안 탔다");
            Assert.IsTrue(traveling, "탑승했는데 주행 상태가 아니다(레일 위에서 몰 수 없다)");
            Assert.IsFalse(autoAdvance, "F 로 탔는데 레버처럼 자동 출발로 표시됐다");
            Assert.Less((after - before).magnitude, 0.001f, "F 로 탔는데 손 안 대도 움직였다(자동 출발)");
            yield return null;
        }

        [UnityTest]
        public IEnumerator F로_탄_뒤_WS로_몰고_손을_떼면_그_자리에_선다()
        {
            var line = Line(Cell(50, TestDepth, 22), Facing.East, 8);
            var player = bootstrap.PlayerController;
            PlaceCartOn(line[4]);
            Place(player.transform, Cart.transform.position);

            Interactor.HandleRideToggle();
            Assert.IsTrue(player.IsRiding, "무대: F 로 못 탔다");

            for (int i = 0; i < 30; i++) { Cart.ManualSteer = 1f; Yard.Step(Dt); }
            float movedForward = Cart.Traveled;

            Cart.ManualSteer = 0f;
            Vector3 stopped = Cart.transform.position;
            for (int i = 0; i < 30; i++) Yard.Step(Dt);
            float driftAfterRelease = (Cart.transform.position - stopped).magnitude;

            Debug.Log($"[검증] F 로 탄 수레 — W 로 0.5초 전진({movedForward:0.00}m) 뒤 손을 떼면 그대로 선다\n" +
                      $"        손 뗀 뒤 0.5초 표류 {driftAfterRelease:0.000}m (0 이어야 — 레버처럼 자동으로 이어가면 안 된다)");

            Assert.Greater(movedForward, 0f, "무대: W 를 줬는데 안 움직였다");
            Assert.Less(driftAfterRelease, 0.001f, "손을 뗐는데 계속 갔다 — F 탑승은 자동 진행이 없어야 한다");
            Assert.IsTrue(player.IsRiding, "그냥 서 있을 뿐인데 내려졌다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator F로_내리면_1칸_갱도의_레일_이웃_칸에_안전하게_선다()
        {
            // Line() 은 지나가는 칸만 판다 — 옆은 그대로 고체라 이미 폭 1칸 갱도다.
            var line = Line(Cell(50, TestDepth, 24), Facing.East, 8);
            var player = bootstrap.PlayerController;
            PlaceCartOn(line[4]);
            Place(player.transform, Cart.transform.position);

            Interactor.HandleRideToggle();
            Assert.IsTrue(player.IsRiding, "무대: F 로 못 탔다");
            Yard.CartRailCell(out var cartCell);
            Vector3 expected = ExpectedDismountSpot(cartCell);

            Interactor.HandleRideToggle();   // 다시 F — 내린다
            bool stillRiding = player.IsRiding;
            Vector3 landed = player.transform.position;

            Debug.Log($"[검증] F 하차 — 1칸 갱도, 레일 이웃 칸에 선다\n" +
                      $"        수레 칸 {cartCell}, 기대 착지 {expected}, 실제 {landed}");

            Assert.IsFalse(stillRiding, "F 를 다시 눌렀는데 안 내렸다");
            Assert.IsFalse(Cart.IsTraveling);
            Assert.Less((landed - expected).magnitude, 0.05f, "레일 이웃 칸 중심에 서지 않았다 — 벽 속이나 수레 위에 내렸을 수 있다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator F로_경사_레일에서_내려도_안전한_이웃_칸에_선다()
        {
            // 평(시작) - 경사(오름 1블록) - 평(꼭대기), 경사_레일_넷을_오르고_내려온다 의 축소판.
            var start = Cell(50, TestDepth, 26);
            Carve2(start);
            Assert.IsTrue(Rails.Place(start, RailKind.Flat, Facing.North));
            var ramp = start + Facing.North.Delta();
            var top = CellStage.StairUp(World, ramp, Facing.North, 1)[1];   // 경사 칸 + 꼭대기 칸 (디딤 = 경사 칸 앞의 바닥)
            Assert.IsTrue(Rails.Place(ramp, RailKind.Ramp, Facing.North), Reason(ramp, RailKind.Ramp, Facing.North));
            Assert.IsTrue(Rails.Place(top, RailKind.Flat, Facing.North), Reason(top, RailKind.Flat, Facing.North));
            World.FlushDirtyChunks();

            var player = bootstrap.PlayerController;
            PlaceCartOn(ramp);   // 경사 칸 위에 세운다
            Place(player.transform, Cart.transform.position);

            Assert.IsNull(Interactor.RideBlockedReason(), "무대: 탈 수 있어야 한다");
            Interactor.HandleRideToggle();
            Assert.IsTrue(player.IsRiding, "무대: 경사 레일 위 수레에 F 로 못 탔다");
            Yard.CartRailCell(out var cartCell);
            Vector3 expected = ExpectedDismountSpot(cartCell);

            Interactor.HandleRideToggle();
            Vector3 landed = player.transform.position;

            Debug.Log($"[검증] F 하차 — 경사 레일 칸에서도 이웃 칸에 안전하게 선다\n" +
                      $"        수레 칸 {cartCell}(경사), 기대 {expected}, 실제 {landed}");

            Assert.IsFalse(player.IsRiding, "경사 칸에서 F 로 안 내려졌다");
            Assert.Less((landed - expected).magnitude, 0.05f, "경사 옆 이웃 칸에 정확히 서지 않았다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 수레가_3m_밖이면_F를_눌러도_타지지_않는다()
        {
            var line = Line(Cell(50, TestDepth, 28), Facing.East, 10);
            var player = bootstrap.PlayerController;
            PlaceCartOn(line[0]);
            Place(player.transform, RailNetwork.FloorCenter(line[9]));   // 9m 떨어진 반대편 끝

            string blocked = Interactor.RideBlockedReason();
            Interactor.HandleRideToggle();

            Debug.Log($"[검증] 3m 밖 — F 무시\n        사유=\"{blocked}\", 탑승={player.IsRiding}(False 여야)");

            StringAssert.Contains("3m", blocked);
            Assert.IsFalse(player.IsRiding, "3m 밖인데 F 로 탔다");
            Assert.IsFalse(Cart.IsTraveling);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 레버_타고_출발은_여전히_자동으로_출발한다()
        {
            var line = Line(Cell(50, TestDepth, 30), Facing.East, 10);
            var lever = PutLever(line[0], Facing.North);
            var player = bootstrap.PlayerController;
            PlaceCartOn(line[0]);
            Carve2(line[0] + Facing.West.Delta());
            Place(player.transform, RailNetwork.FloorCenter(line[0]) + new Vector3(-1.2f, 0f, 0f));

            Assert.IsTrue(Interactor.PullLever(lever, true, out string why), why);
            bool autoAdvance = Cart.AutoAdvance;
            Vector3 before = Cart.transform.position;
            for (int i = 0; i < 30; i++) Yard.Step(Dt);   // 손 안 대고 방치
            Vector3 after = Cart.transform.position;

            Debug.Log($"[검증] 레버 [타고 출발] — F 도입 후에도 그대로 자동 출발\n" +
                      $"        AutoAdvance={autoAdvance}(True 여야), 방치 0.5초 이동 {(after - before).magnitude:0.00}m (0 보다 커야)");

            Assert.IsTrue(autoAdvance, "레버로 출발했는데 F 탑승처럼 AutoAdvance 가 꺼졌다");
            Assert.Greater((after - before).magnitude, 0.1f, "레버 [타고 출발]인데 자동으로 안 갔다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 레버로_자동_주행_중_F를_누르면_목적지_전에도_즉시_멈추고_내린다()
        {
            var line = Line(Cell(15, TestDepth, 32), Facing.East, 20);
            var lever = PutLever(line[0], Facing.North);
            var player = bootstrap.PlayerController;
            PlaceCartOn(line[0]);
            Carve2(line[0] + Facing.West.Delta());
            Place(player.transform, RailNetwork.FloorCenter(line[0]) + new Vector3(-1.2f, 0f, 0f));

            Assert.IsTrue(Interactor.PullLever(lever, true, out string why), why);
            for (int i = 0; i < 60; i++) Yard.Step(Dt);   // 1초 자동 주행 — 아직 20m 목적지에 한참 못 미친다
            float traveledBeforeF = Cart.Traveled;

            Interactor.HandleRideToggle();   // F — 즉시 멈추고 내린다
            bool riding = player.IsRiding;
            bool traveling = Cart.IsTraveling;
            float traveledAfterF = Cart.Traveled;

            Debug.Log($"[검증] 자동 주행 중 F — 목적지 전에 즉시 멈추고 내린다\n" +
                      $"        1초 자동 주행 {traveledBeforeF:0.00}m (목적지 {Cart.LastTravelLength:0.0}m 보다 한참 적어야)\n" +
                      $"        F 뒤: 탑승={riding}(False), 주행상태={traveling}(False), 멈춘 위치 {traveledAfterF:0.00}m");

            Assert.Greater(traveledBeforeF, 0f);
            Assert.Less(traveledBeforeF, Cart.LastTravelLength * 0.9f, "무대: 1초 만에 거의 다 갔다 — 구간이 너무 짧다");
            Assert.IsFalse(riding, "F 를 눌렀는데 안 내렸다");
            Assert.IsFalse(traveling, "F 를 눌렀는데 수레가 계속 달리는 중이다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator F_탑승_안내는_3m_안이거나_조준_중이면_뜨고_달리는_중이면_안_뜬다()
        {
            var line = Line(Cell(50, TestDepth, 34), Facing.East, 10);
            var lever = PutLever(line[0], Facing.North);
            PlaceCartOn(line[4]);

            // 3m 안 — E 안내와 같이 뜬다.
            Place(bootstrap.PlayerController.transform, Cart.transform.position);
            string nearHint = Interactor.InteractHint();

            // 4m 밖(3m 밖, 사거리 5m 안)에서 조준만 한다.
            AimRig.Stand(bootstrap, line[0], Facing.East);
            AimRig.LookAt(bootstrap, Cart.transform.position + Vector3.up * Minecart.BodyOffsetY);
            bool farEnoughFor3m = !Cart.InRange(bootstrap.PlayerController.transform.position);
            string aimedHint = Interactor.InteractHint();

            // 달리는 중이면 3m 안이어도 아무 안내가 없다.
            Assert.IsTrue(Yard.PullLever(lever, null, out string why), why);
            Yard.Step(Dt);
            Place(bootstrap.PlayerController.transform, Cart.transform.position);
            string travelingHint = Interactor.InteractHint();

            Debug.Log($"[검증] [F] 탑승 안내\n" +
                      $"        3m 안: \"{nearHint}\"\n" +
                      $"        4m 밖 조준(3m 밖={farEnoughFor3m}): \"{aimedHint}\"\n" +
                      $"        달리는 중(3m 안): \"{travelingHint}\" (null 이어야)");

            StringAssert.Contains("[E] 수레", nearHint); StringAssert.Contains("[F] 탑승", nearHint);
            Assert.IsTrue(farEnoughFor3m, "무대: 4m 자리가 3m 안으로 잡혔다");
            Assert.AreEqual("[F] 탑승", aimedHint);
            Assert.IsNull(travelingHint, "달리는 수레 옆에서 [F] 탑승 안내가 떴다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 탑승_중_E는_수레_인벤을_열고_다시_E를_누르면_닫히며_탑승은_유지된다()
        {
            var line = Line(Cell(50, TestDepth, 36), Facing.East, 8);
            var player = bootstrap.PlayerController;
            PlaceCartOn(line[4]);
            Place(player.transform, Cart.transform.position);

            Interactor.HandleRideToggle();
            Assert.IsTrue(player.IsRiding, "무대: F 로 못 탔다");

            Interactor.HandleInteract();
            bool openedAfterFirstE = bootstrap.CartView.IsOpen;
            bool ridingWhileOpen = player.IsRiding;

            Interactor.HandleInteract();
            bool closedAfterSecondE = !bootstrap.CartView.IsOpen;
            bool ridingAfterClose = player.IsRiding;

            Debug.Log($"[검증] 탑승 중 E — 수레 인벤 토글, 탑승 유지\n" +
                      $"        첫 E: 수레 인벤 열림={openedAfterFirstE}, 탑승 유지={ridingWhileOpen}\n" +
                      $"        둘째 E: 닫힘={closedAfterSecondE}, 탑승 유지={ridingAfterClose}");

            Assert.IsTrue(openedAfterFirstE, "탑승 중 E 를 눌렀는데 수레 인벤이 안 열렸다");
            Assert.IsTrue(ridingWhileOpen, "인벤을 열었더니 탑승이 풀렸다");
            Assert.IsTrue(closedAfterSecondE, "다시 E 를 눌렀는데 안 닫혔다");
            Assert.IsTrue(ridingAfterClose, "인벤을 닫았더니 탑승이 풀렸다");
            yield return null;
        }
    }
}
