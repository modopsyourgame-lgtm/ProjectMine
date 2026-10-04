using System.Collections;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Player;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;
using SurfaceInteractor = ProjectMine.Player.SurfaceInteractor;

namespace ProjectMine.Tests
{
    /// <summary>
    /// B-2 광맥 · 추출기 — 새 지형(밀도 지형)에서 추출기가 광맥에 어떻게 붙는가.
    ///
    ///  - 추출기 자리 칸(<see cref="Extractor.CellOf"/> = 광맥 윗면 정중앙 위)은 **비어 있고 바닥이 평평하고 단단**해야 한다(<see cref="PlacementGround"/> 하나).
    ///    광맥 표본은 곡괭이도 평탄화도 못 건드리므로 바닥은 늘 광맥 윗면(정수 평면)이고, 흙·돌이 칸을 막았거나 광맥 위에 부분 밀도 껍질이 남아 있으면 거부된다.
    ///  - 진짜 미너로 광맥 위까지 파 내려가면 껍질이 남는다 → 설치 거부(사유) → 평탄화 도구가 칸을 비운다(광맥 표본 불변) → 설치 → 같은 광맥에 두 번째는 거부.
    ///  - 모델 API(<c>CanInstallExtractor</c>)는 (원점, 광종) 인자를 믿는다 — 월드의 광맥 재질을 다시 검증하지 않는다(가짜 광맥 통합 테스트가 기댄다).
    ///  - 자연 광맥 전수 조사: 추출기 칸이 암반인 광맥, 다른 광맥이 막은 광맥(영구 거부)의 거동을 센다.
    /// </summary>
    public class VeinExtractorTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        ConveyorNetwork Net => bootstrap.Yard.Conveyors;
        Inventory Inv => bootstrap.Inventory;
        Hotbar Bar => bootstrap.Hotbar;
        PlacementGhost Ghost => bootstrap.Yard.Ghost;
        SurfaceInteractor Interactor => bootstrap.Interactor;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            MiningRig.QuietBootstrap(bootstrap);   // Tick 은 테스트가 직접 부른다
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

        // ── 도우미 ───────────────────────────────────────────────────────────

        /// <summary>광맥 표본 216개의 (밀도, 재질) — 평탄화·설치가 광맥을 안 건드렸는지 비교한다.</summary>
        (ushort[] density, byte[] material) SnapshotVein(Vector3Int origin)
        {
            int n = VeinDistribution.VeinSize * WorldSettings.SamplesPerMeter;
            var density = new ushort[n * n * n];
            var material = new byte[n * n * n];
            int i0 = origin.x * WorldSettings.SamplesPerMeter, j0 = (origin.y - WorldSettings.MinY) * WorldSettings.SamplesPerMeter, k0 = origin.z * WorldSettings.SamplesPerMeter;
            int c = 0;
            for (int dk = 0; dk < n; dk++)
            for (int dj = 0; dj < n; dj++)
            for (int di = 0; di < n; di++, c++)
            {
                int idx = DensityField.Index(i0 + di, j0 + dj, k0 + dk);
                density[c] = World.Field.Density[idx];
                material[c] = World.Field.Material[idx];
            }
            return (density, material);
        }

        /// <summary>칸 안에 고체이면서 광맥 재질인 표본이 있는가 — 프로덕션 코드와 따로 쓴 검산(배열을 직접 읽는다. 맵 밖 칸은 공기).</summary>
        static bool CellHasSolidVeinSample(DensityField field, Vector3Int cell)
        {
            int n = WorldSettings.SamplesPerMeter;
            int i0 = cell.x * n, j0 = (cell.y - WorldSettings.MinY) * n, k0 = cell.z * n;
            for (int dk = 0; dk < n; dk++)
            for (int dj = 0; dj < n; dj++)
            for (int di = 0; di < n; di++)
            {
                int i = i0 + di, j = j0 + dj, k = k0 + dk;
                if (!DensityField.InRange(i, j, k)) continue;
                int idx = DensityField.Index(i, j, k);
                if (field.Density[idx] >= DensityScale.Iso && VeinDistribution.IsVein((BlockType)field.Material[idx])) return true;
            }
            return false;
        }

        FlattenContext SteelContext() => FlattenContext.Of(bootstrap.Miner, null);

        /// <summary>
        /// 가짜 광맥의 원점: 그 깊이에서 (원점 + (1,3,1)) 추출기 칸과 그 바닥·위 칸에 광맥 재질이 없는 곳 — 월드에 광맥이 없는데 인자로만 광맥이라고 우기는 원점이다.
        /// </summary>
        Vector3Int FakeVeinOrigin(int depth)
        {
            for (int z = 30; z < 58; z += 4)
            for (int x = 30; x < 58; x += 4)
            {
                var origin = new Vector3Int(x, WorldSettings.YOfDepth(depth), z);
                var cell = Extractor.CellOf(origin);
                if (!CellHasSolidVeinSample(World.Field, cell) && !CellHasSolidVeinSample(World.Field, cell + Vector3Int.down)
                    && !CellHasSolidVeinSample(World.Field, cell + Vector3Int.up)) return origin;
            }
            Assert.Fail($"깊이 {depth} 에 광맥이 없는 자리를 못 찾았다");
            return default;
        }

        // ── 1. 광맥 위 껍질 흐름 (진짜 미너) ─────────────────────────────────

        /// <summary>
        /// 진짜 곡괭이 파기 한 번의 조건. MinDepth: 추출기 칸이 이 깊이 이상인 가장 얕은 자연 광맥(깊이별로 다른 광맥을 쓴다),
        /// Offset: 파는 갱의 중심이 추출기 칸 중심에서 x 로 얼마나 비껴 있는가 (m) — 0 이면 갱 한가운데, 0.9 면 칸이 갱 가장자리에 걸친다.
        /// </summary>
        public sealed class DigCase
        {
            public int MinDepth;
            public float Offset;
            public override string ToString() => $"깊이 {MinDepth}+ / 갱 비껴남 {Offset:0.0}m";
        }

        static readonly DigCase[] DigCases =
        {
            new DigCase { MinDepth = 5, Offset = 0f },
            new DigCase { MinDepth = 5, Offset = 0.5f },
            new DigCase { MinDepth = 5, Offset = 0.9f },
            new DigCase { MinDepth = 15, Offset = 0f },
            new DigCase { MinDepth = 30, Offset = 0f },
            new DigCase { MinDepth = 45, Offset = 0f },
        };

        static bool IsBedrockLayer(BlockType layer) =>
            layer == BlockType.BedrockA || layer == BlockType.BedrockB || layer == BlockType.BedrockC || layer == BlockType.BedrockBottom;

        /// <summary>
        /// 추출기 칸이 minDepth 이상인 가장 얕은 자연 광맥 중 진짜 곡괭이(강철)로 칸 위 2m 를 팔 수 있는 것 — 칸과 그 위 칸이 암반층이 아니고 다른 광맥도 아니며,
        /// 갱을 낼 둘레 5x5 칸이 맵 안이고 입구 트렌치 밖이다.
        /// </summary>
        bool PickDiggableVein(int minDepth, out Vector3Int origin, out BlockType type)
        {
            var found = new List<Vector3Int>();
            var types = new Dictionary<Vector3Int, BlockType>();
            for (int y = WorldSettings.MinY; y < WorldSettings.MaxYExclusive; y++)
            for (int z = 0; z < WorldSettings.SizeZ; z++)
            for (int x = 0; x < WorldSettings.SizeX; x++)
                if (VeinDistribution.TryGetVeinOrigin(x, y, z, World.seed, out var o, out var t) && !types.ContainsKey(o)) { found.Add(o); types[o] = t; }

            found.Sort((a, b) => a.y != b.y ? b.y.CompareTo(a.y) : a.z != b.z ? a.z.CompareTo(b.z) : a.x.CompareTo(b.x));   // 얕은(높은) 것부터
            foreach (var o in found)
            {
                var cell = Extractor.CellOf(o);
                int depth = WorldSettings.DepthOf(cell.y);
                if (cell.y >= 0 || depth < minDepth) continue;
                if (cell.x < 3 || cell.x > WorldSettings.SizeX - 4 || cell.z < 3 || cell.z > WorldSettings.SizeZ - 4) continue;
                if (cell.x < 20 && cell.z > 24 && cell.z < 40) continue;   // 입구 트렌치 둘레
                if (IsBedrockLayer(WorldSettings.BlockAtDepth(depth)) || IsBedrockLayer(WorldSettings.BlockAtDepth(depth - 1))) continue;
                if (CellHasSolidVeinSample(World.Field, cell) || CellHasSolidVeinSample(World.Field, cell + Vector3Int.up)) continue;
                origin = o;
                type = types[o];
                return true;
            }
            origin = default;
            type = BlockType.Air;
            return false;
        }

        [UnityTest]
        public IEnumerator 곡괭이로_광맥_위까지_파면_껍질이_남거나_칸이_아직_막혀_거부되고_평탄화하면_놓이고_두_번째는_거부된다([ValueSource(nameof(DigCases))] DigCase digCase)
        {
            float offset = digCase.Offset;
            Assert.IsTrue(PickDiggableVein(digCase.MinDepth, out var origin, out var type), $"깊이 {digCase.MinDepth}+ 에 곡괭이로 팔 만한 광맥이 없다");
            var cell = Extractor.CellOf(origin);
            var miner = bootstrap.Miner;
            MiningRig.Equip(bootstrap, PickaxeTier.Steel);

            // 갱: 추출기 칸 둘레 5x5 칸을 cell.y+2 위로 비워 둔다 — 광맥 윗면 위에는 자연 지층이 두 칸(2m) 남는다. 그 두 칸을 진짜 곡괭이로 판다.
            int top = cell.y + 2;
            if (top < 0) CellStage.ClearBox(World, new Vector3Int(cell.x - 2, top, cell.z - 2), new Vector3Int(5, -top, 5));
            World.FlushDirtyChunks();
            var veinBefore = SnapshotVein(origin);

            var eye = new Vector3(cell.x + 0.5f + offset, top + 1.5f, cell.z + 0.5f);   // 비워 둔 갱 안, 남은 지층 위 1.5m 에서 내려다본다 (사거리 5m)
            var ledger = new MiningRig.Ledger(miner);
            string stopped = MiningRig.DigLine(bootstrap, ledger, eye, Vector3.down, null, 600);
            World.FlushDirtyChunks();

            // 광맥 윗면에 닿았다 — 미너는 광맥이라 못 깎는다
            Assert.IsTrue(miner.HasTarget);
            Assert.IsTrue(VeinDistribution.IsVein(miner.TargetType), $"갱 바닥이 광맥이 아니다: {miner.TargetType} ({stopped})");
            Assert.AreEqual(MiningBlocker.Unbreakable, miner.Blocker);
            Assert.AreEqual("[Q] 추출기", MiningBlockerText.Of(miner.Blocker, miner.TargetType));

            var verdict = PlacementGround.Evaluate(World.Field, cell, out float deviation);
            bool canBefore = Yard.CanInstallExtractor(origin, type, out string whyBefore);
            var sb = new StringBuilder($"[검증] 광맥 위까지 파고 추출기 ({digCase}) — 광맥 {type} @ {origin}, 추출기 칸 {cell} (깊이 {WorldSettings.DepthOf(cell.y)}, 칸 지층 {WorldSettings.BlockAtDepth(WorldSettings.DepthOf(cell.y))})\n");
            sb.AppendLine($"        판 틱 {ledger.Ticks}개, 부피 {ledger.Removed:0.00}m³, 멈춘 이유 \"{stopped}\" — 조준 재질 {miner.TargetType}, 사유 {miner.Blocker}");
            sb.AppendLine($"        판 직후: 지지 판정 {verdict}(바닥 어긋남 {deviation:0.000}m), 설치 가능={canBefore} \"{whyBefore}\"");

            // 껍질: 광맥 위에 부분 밀도 흙이 남아 칸이 평평하지 않다 (갱이 칸을 비껴 파면 아직 막혀 있다) → 거부, 사유는 지지 판정 문구.
            // 갱 한가운데(offset 0)는 칸 위 2m 를 곡괭이가 걷어낸 뒤에도 얇은 껍질이 광맥 윗면에 남는다 — 광맥은 못 깎으니 곡괭이로는 그 껍질을 마저 못 걷는다.
            if (offset == 0f) Assert.AreEqual(PlacementGround.Verdict.Uneven, verdict, "갱 한가운데를 판 뒤에는 광맥 위에 껍질(Uneven)이 남아야 한다");
            Assert.AreNotEqual(PlacementGround.Verdict.Ok, verdict, "진짜 곡괭이로 파고도 칸이 이미 평평하다 — 이 오프셋은 껍질 시험이 안 된다(무대 문제)");
            Assert.IsFalse(canBefore);
            Assert.IsTrue(whyBefore == PlacementGround.UnevenReason || whyBefore == MachineYard.ExtractorBuriedReason, $"예상 밖 사유: {whyBefore}");

            // 평탄화 도구: 칸·위 칸을 비운다. 광맥 표본은 하나도 안 바뀐다.
            var plan = TerrainFlattener.TryFlatten(World, cell, SteelContext());
            World.FlushDirtyChunks();
            var veinAfter = SnapshotVein(origin);
            Assert.IsTrue(plan.Ok, $"평탄화가 거부됐다: {plan.Reason}");
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(World.Field, cell), "평탄화한 칸이 설치 판정을 못 넘는다");
            CollectionAssert.AreEqual(veinBefore.density, veinAfter.density, "평탄화가 광맥 밀도를 바꿨다");
            CollectionAssert.AreEqual(veinBefore.material, veinAfter.material, "평탄화가 광맥 재질을 바꿨다");
            sb.AppendLine($"        평탄화: 변경 표본 {plan.ChangeCount}개(깎임 {plan.CarvedSamples} / 채움 {plan.FilledSamples}), 광맥 216표본 불변, 다듬은 뒤 판정 {PlacementGround.Evaluate(World.Field, cell)}");

            // 설치: 갱 위에서 광맥을 겨눈 채 Q (핫바에 든 휴대용 추출기)
            Inv.SetSlot(0, ItemType.ExtractorPortable, 2);
            Bar.Select(0);
            miner.Tick(false, 0f);
            Assert.IsTrue(Interactor.TryGetAimedVein(out var aimedOrigin, out var aimedType), "광맥 위를 겨눴는데 원점이 안 잡힌다");
            Assert.AreEqual(origin, aimedOrigin);
            Assert.AreEqual(type, aimedType);
            Assert.IsTrue(Interactor.TryGetPlan(out var okPlan));
            Interactor.UpdateGhost();
            Assert.IsTrue(okPlan.Allowed, $"평탄화했는데 계획이 거부다: {okPlan.Reason}");
            Assert.IsTrue(Ghost.Allowed, "평탄화했는데 고스트가 초록이 아니다");
            Interactor.HandlePlace();
            Assert.AreEqual(1, Yard.ExtractorCount, "Q 로 추출기가 안 놓였다");
            var extractor = Yard.ExtractorOn(origin);
            Assert.IsNotNull(extractor);
            Assert.AreEqual(Extractor.FootOf(origin), extractor.transform.position);

            // 두 번째: 같은 광맥은 거부 (모델·계획·Q 전부)
            bool secondOk = Yard.CanInstallExtractor(origin, type, out string whySecond);
            Assert.IsTrue(Interactor.TryGetPlan(out var secondPlan));
            Interactor.HandlePlace();
            Assert.IsFalse(secondOk);
            Assert.AreEqual("이미 추출기가 설치돼 있다", whySecond);
            Assert.IsFalse(secondPlan.Allowed);
            Assert.AreEqual(1, Yard.ExtractorCount, "같은 광맥에 두 대가 놓였다");
            Assert.AreEqual(1, Inv.GetSlot(0).Count, "거부됐는데 재고가 빠졌다");

            // 놓은 뒤: 그 칸은 평탄화가 거부하고(설치물), 겨눈 광맥 윗면이 칸 바로 아래면 굴착도 보호가 막는다
            var afterPlan = TerrainFlattener.Plan(World, cell, SteelContext());
            Assert.AreEqual(FlattenRefusal.Protected, afterPlan.Refusal, "추출기가 선 칸을 평탄화가 허용한다");
            miner.Tick(false, 0f);
            bool aimedUnder = TerrainCarver.TryNearestSolidSample(World.Field, miner.TargetPoint - miner.TargetNormalF * Extractor.AimDepth, out int si, out int sj, out int sk)
                              && TerrainCarver.CellOfSample(si, sj, sk) == cell + Vector3Int.down;
            if (aimedUnder) Assert.AreEqual(MiningBlocker.Protected, miner.Blocker, "추출기 바로 아래 광맥 윗면이 굴착 보호를 못 받는다");
            sb.AppendLine($"        설치: 추출기 {extractor.transform.position}, 두 번째 \"{whySecond}\", 설치 뒤 평탄화 {afterPlan.Refusal} (\"{afterPlan.Reason}\"), 추출기 바로 아래 조준={aimedUnder} 사유 {miner.Blocker}");
            Debug.Log(sb.ToString());
            yield return null;
        }

        // ── 2. 거부 사유 표 (모델 API) ───────────────────────────────────────

        [UnityTest]
        public IEnumerator 추출기_자리_판정은_점유_광맥_지지_순서로_사유를_가른다()
        {
            Assert.IsTrue(VeinStage.Find(World, out var origin, out var type), "월드에 광맥이 없다");   // 추출기 칸을 비워 준다 (광맥 윗면이 바닥)
            var cell = Extractor.CellOf(origin);
            var sb = new StringBuilder($"[검증] 추출기 자리 판정 사유 (광맥 {type} @ {origin}, 칸 {cell})\n");
            string Probe(string label)
            {
                bool ok = Yard.CanInstallExtractor(origin, type, out string why);
                sb.AppendLine($"        {label,-30} {(ok ? "OK" : "거부")} {why}");
                return ok ? null : why;
            }

            Assert.IsNull(Probe("비운 칸(광맥 윗면이 바닥)"));

            // 울퉁불퉁: 바닥 위 첫 표본층을 0.3 으로 (등치면 +0.107m)
            CellStage.HalfFill(World, cell, 0.3f);
            Assert.AreEqual(PlacementGround.UnevenReason, Probe("바닥 위 껍질(0.3)"));

            // 칸이 흙으로 막힘 (표본 하나라도 고체)
            CellStage.HalfFill(World, cell, 0.6f);
            Assert.AreEqual(MachineYard.ExtractorBuriedReason, Probe("칸이 막힘(0.6)"));
            StringAssert.Contains("파", MachineYard.ExtractorBuriedReason);

            // 다른 광맥이 막음: 고체 + 광맥 재질 — 파내라고 하면 안 된다 (못 파낸다)
            CellStage.SurfaceFill(World, cell, BlockType.CopperVein);
            string veinWhy = Probe("다른 광맥이 막음");
            Assert.AreEqual(MachineYard.ExtractorVeinBlockedReason, veinWhy);
            StringAssert.DoesNotContain("파내", veinWhy);

            // 광맥 재질이어도 밀도가 Iso 미만(껍질)이면 막은 게 아니다 — 비운 칸 + 광맥 재질 잔재
            CellStage.ClearCell(World, cell);
            Assert.IsNull(Probe("광맥 재질 잔재(밀도 0)"));

            // 바닥이 비었다: 광맥 윗면 표본 하나를 0 으로 (게임에선 못 만드는 모양 — 판정만 본다)
            CellStage.Notch(World, cell, 0);
            Assert.AreEqual(PlacementGround.NoFloorReason, Probe("바닥 표본이 빔"));

            Debug.Log(sb.ToString());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 점유는_지형_사유보다_먼저_보고_1대_규칙은_그_앞이다()
        {
            Assert.IsTrue(VeinStage.Find(World, out var origin, out var type));
            var cell = Extractor.CellOf(origin);

            // 칸에 벨트가 있다 — 지형이 울퉁불퉁해도 사유는 점유다 ("추출기 자리에 컨베이어가 있다")
            Assert.GreaterOrEqual(Net.Place(cell, ConveyorKind.Straight, Facing.East, true), 0, "무대: 추출기 자리에 벨트를 못 놓았다");
            CellStage.HalfFill(World, cell, 0.3f);
            Assert.IsFalse(Yard.CanInstallExtractor(origin, type, out string beltWhy));
            Assert.AreEqual("추출기 자리에 컨베이어가 있다", beltWhy);
            Net.Remove(cell);

            // 벨트를 걷고 다듬으면 놓인다
            Assert.IsFalse(Yard.CanInstallExtractor(origin, type, out string unevenWhy));
            Assert.AreEqual(PlacementGround.UnevenReason, unevenWhy);
            CellStage.ClearCell(World, cell);
            Inv.Add(ItemType.ExtractorFixed, 2);
            Assert.IsNotNull(Yard.InstallExtractor(origin, type, ExtractorTier.Fixed));

            // 1대 규칙이 지형보다 먼저다 — 지형이 다시 막혀도 사유는 "이미 설치"
            CellStage.HalfFill(World, cell, 0.6f);
            Assert.IsFalse(Yard.CanInstallExtractor(origin, type, out string secondWhy));
            Assert.AreEqual("이미 추출기가 설치돼 있다", secondWhy);
            Assert.IsNull(Yard.InstallExtractor(origin, type, ExtractorTier.Fixed));
            Assert.AreEqual(1, Yard.ExtractorCount);
            Debug.Log($"[검증] 점유 > 1대 규칙 순서: 벨트 \"{beltWhy}\" / 울퉁불퉁 \"{unevenWhy}\" / 설치 뒤 막힘 \"{secondWhy}\"");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 모델_API는_인자를_믿는다_광맥_재질이_없는_곳의_원점도_평평하면_놓이고_지상_칸은_지형을_안_본다()
        {
            // 가짜 광맥: 월드에 광맥이 없는 곳(깊이 20)의 원점 — 칸을 비우면 바닥이 그냥 돌이어도 평평하고 단단하다
            var fake = FakeVeinOrigin(20);
            var cell = Extractor.CellOf(fake);
            CellStage.ClearCell(World, cell);
            Assert.IsFalse(CellHasSolidVeinSample(World.Field, cell + Vector3Int.down), "무대: 바닥이 광맥이면 가짜 광맥이 아니다");
            Assert.IsTrue(Yard.CanInstallExtractor(fake, BlockType.GoldVein, out string fakeWhy), fakeWhy);
            CellStage.HalfFill(World, cell, 0.3f);
            Assert.IsFalse(Yard.CanInstallExtractor(fake, BlockType.GoldVein, out string fakeUneven));
            Assert.AreEqual(PlacementGround.UnevenReason, fakeUneven, "가짜 광맥도 바닥 판정은 받는다");

            // 광맥 종류가 아닌 인자는 거부
            Assert.IsFalse(Yard.CanInstallExtractor(fake, BlockType.Dirt, out string notVein));
            Assert.AreEqual("광맥이 아니다", notVein);

            // 광산 발자국 밖(지상 평지 x<0)은 밀도 장이 없다 — 지형을 안 본다
            var ground = new Vector3Int(-10, -3, 20);
            Assert.IsTrue(Yard.CanInstallExtractor(ground, BlockType.CopperVein, out string groundWhy), groundWhy);

            // 광산 윗면(y=0): 자연 윗면이 평평하다 — 광맥 윗면이 지표인 광맥(치트 광맥)의 추출기 칸
            Vector3Int surfaceOrigin = default;
            bool planted = false;
            for (int dx = 0; dx < 12 && !planted; dx += 4)
            {
                surfaceOrigin = new Vector3Int(26 + dx, -3, 26);
                planted = VeinStage.Plant(World, surfaceOrigin, BlockType.IronVein);
            }
            Assert.IsTrue(planted, "지표 광맥을 못 심었다");
            Assert.AreEqual(0, Extractor.CellOf(surfaceOrigin).y);
            Assert.IsTrue(Yard.CanInstallExtractor(surfaceOrigin, BlockType.IronVein, out string topWhy), topWhy);
            Debug.Log($"[검증] 모델 API 는 인자를 믿는다: 가짜 광맥 평평={fakeWhy ?? "OK"} / 울퉁불퉁 \"{fakeUneven}\" / 광맥 아님 \"{notVein}\" / 지상 x<0 {groundWhy ?? "OK"} / 지표 광맥 {topWhy ?? "OK"}");
            yield return null;
        }

        // ── 3. 안내 우선순위 ─────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 추출기를_든_설치_안내가_광맥_안내보다_먼저고_든_것이_없으면_광맥_안내가_뜬다()
        {
            Assert.IsTrue(VeinStage.Find(World, out var origin, out var type, VeinStage.Order.ShallowFirst, naturalOnly: true), "월드에 광맥이 없다");
            var cell = Extractor.CellOf(origin);
            bootstrap.Miner.enabled = true;   // 미너가 꺼져 있으면 상시 안내를 지운다
            bootstrap.Pickaxes.Restore(new[] { PickaxeTier.Steel }, PickaxeTier.Steel);
            Inv.SetSlot(0, ItemType.ExtractorPortable, 1);
            Bar.Select(0);

            VeinStage.AimAtVein(bootstrap, origin);
            yield return null;
            bootstrap.Miner.Tick(false, 0f);

            Interactor.UpdateBlockerNotice();
            string allowed = bootstrap.Hud.BlockerText;

            CellStage.HalfFill(World, cell, 0.3f);
            Interactor.UpdateBlockerNotice();
            string uneven = bootstrap.Hud.BlockerText;

            // 든 것이 없다 — 곡괭이를 든 상태(핫바의 곡괭이 칸을 고르면 장착된다)로 광맥을 겨눈다. 맨손이면 사유가 "곡괭이 필요" 다.
            Bar.Deselect();
            bootstrap.Miner.pickaxe = PickaxeTier.Steel;
            bootstrap.Miner.Tick(false, 0f);
            Interactor.UpdateBlockerNotice();
            string bare = bootstrap.Hud.BlockerText;

            Debug.Log($"[검증] 광맥 조준 안내 우선순위 (조준 재질 {bootstrap.Miner.TargetType})\n" +
                      $"        추출기를 든 채 / 평평: \"{allowed}\"\n" +
                      $"        추출기를 든 채 / 울퉁불퉁: \"{uneven}\"\n" +
                      $"        든 것 없음: \"{bare}\"");

            Assert.IsTrue(VeinDistribution.IsVein(bootstrap.Miner.TargetType), "광맥을 조준하지 못했다");
            Assert.AreEqual("[Q] 휴대용 추출기", allowed);
            Assert.AreEqual($"휴대용 추출기 — {PlacementGround.UnevenReason}", uneven, "거부 사유가 설치 안내에 안 떴다");
            Assert.AreEqual("[Q] 추출기", bare, "든 것이 없으면 광맥 조준 문구가 떠야 한다");
        }

        // ── 4. 복원은 판정을 안 거친다 ───────────────────────────────────────

        [UnityTest]
        public IEnumerator 복원한_추출기의_광맥이_월드에_없으면_경고만_남기고_세운다()
        {
            Assert.IsTrue(VeinStage.Find(World, out var realOrigin, out var realType, VeinStage.Order.ShallowFirst, naturalOnly: true), "월드에 광맥이 없다");
            int warnings = 0;
            void OnLog(string message, string stack, LogType logType)
            {
                if (logType == LogType.Warning && message.Contains("복원한 추출기의 광맥")) warnings++;
            }

            Application.logMessageReceived += OnLog;
            try
            {
                // 진짜 광맥: 경고 없음
                Assert.IsNotNull(Yard.RestoreExtractor(realOrigin, realType, ExtractorTier.Fixed));
                Assert.AreEqual(0, warnings, "진짜 광맥인데 경고가 났다");

                // 광맥이 없는 곳: 경고 한 번, 그래도 세워진다 (산 물건은 복원에서 사라지지 않는다 — 환불도 거부도 없음)
                var fake = FakeVeinOrigin(20);
                var restored = Yard.RestoreExtractor(fake, BlockType.GoldVein, ExtractorTier.Large);
                Assert.IsNotNull(restored, "광맥이 없는 곳의 추출기 복원이 거부됐다");
                Assert.AreEqual(1, warnings, "광맥이 없는데 경고가 안 났다");
                Assert.AreEqual(2, Yard.ExtractorCount);

                // 이미 있으면 null (경고 없음)
                Assert.IsNull(Yard.RestoreExtractor(fake, BlockType.GoldVein, ExtractorTier.Large));
                Assert.AreEqual(1, warnings);
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
            }
            yield return null;
        }

        // ── 5. 자연 광맥 전수 조사 ───────────────────────────────────────────

        [UnityTest]
        public IEnumerator 자연_광맥_전수_추출기_칸이_암반이거나_다른_광맥이_막은_광맥을_세고_평탄화_뒤_설치_가능을_확인한다()
        {
            var origins = new List<Vector3Int>();
            var types = new Dictionary<Vector3Int, BlockType>();
            for (int y = WorldSettings.MinY; y < WorldSettings.MaxYExclusive; y++)
            for (int z = 0; z < WorldSettings.SizeZ; z++)
            for (int x = 0; x < WorldSettings.SizeX; x++)
                if (VeinDistribution.TryGetVeinOrigin(x, y, z, World.seed, out var o, out var t) && !types.ContainsKey(o)) { origins.Add(o); types[o] = t; }
            Assert.AreEqual(436, origins.Count, "자연 광맥 수가 다르다(시드 20260902 는 436개)");

            var field = World.Field;
            var densityBefore = (ushort[])field.Density.Clone();
            var materialBefore = (byte[])field.Material.Clone();

            // 분류 — 칸이 광맥인지는 표본을 직접 읽어(프로덕션 코드와 따로) 정하고, 칸의 지층은 깊이 규칙(BlockAtDepth)으로 정한다
            int blockedByVein = 0, bedrockA = 0, bedrockB = 0, bedrockC = 0, upperVein = 0, plain = 0, shallowTop = 0, reasonMismatch = 0;
            var cellVeinOf = new Dictionary<Vector3Int, bool>();
            var refusals = new Dictionary<PickaxeTier, Dictionary<FlattenRefusal, int>>
            {
                [PickaxeTier.Wood] = new Dictionary<FlattenRefusal, int>(),
                [PickaxeTier.Iron] = new Dictionary<FlattenRefusal, int>(),
                [PickaxeTier.Steel] = new Dictionary<FlattenRefusal, int>(),
                [PickaxeTier.Drill] = new Dictionary<FlattenRefusal, int>(),
            };
            var reuse = new FlattenPlan();

            foreach (var origin in origins)
            {
                var cell = Extractor.CellOf(origin);
                bool cellVein = CellHasSolidVeinSample(field, cell);
                bool upVein = CellHasSolidVeinSample(field, cell + Vector3Int.up);
                cellVeinOf[origin] = cellVein;
                var layer = WorldSettings.BlockAtDepth(WorldSettings.DepthOf(cell.y));
                if (cell.y >= -1) shallowTop++;

                if (cellVein) blockedByVein++;
                else if (layer == BlockType.BedrockA) bedrockA++;
                else if (layer == BlockType.BedrockB) bedrockB++;
                else if (layer == BlockType.BedrockC) bedrockC++;
                else if (upVein) upperVein++;
                else plain++;

                // 모델 판정: 자연 상태에서는 칸이 늘 막혀 있다 — 다른 광맥이면 그 사유, 아니면 "파내야 한다"
                bool ok = Yard.CanInstallExtractor(origin, types[origin], out string why);
                string expected = cellVein ? MachineYard.ExtractorVeinBlockedReason : MachineYard.ExtractorBuriedReason;
                if (ok || why != expected) reasonMismatch++;

                foreach (var kv in refusals)
                {
                    var plan = TerrainFlattener.Plan(World, cell, new FlattenContext { Tier = kv.Key, HasPickaxe = true }, reuse);
                    kv.Value[plan.Refusal] = kv.Value.TryGetValue(plan.Refusal, out int n) ? n + 1 : 1;
                }
            }

            // 드릴로 전부 평탄화(적용)하고 추출기 설치 가능을 다시 묻는다
            int appliedOk = 0, installableAfter = 0, okButNotInstallable = 0, blockedYetFlattened = 0, blockedYetInstallable = 0, refusedWhileCellFree = 0;
            var drill = new FlattenContext { Tier = PickaxeTier.Drill, HasPickaxe = true };
            var freeButRefused = new Dictionary<FlattenRefusal, int>();
            var notInstallable = new StringBuilder();
            foreach (var origin in origins)
            {
                var cell = Extractor.CellOf(origin);
                var plan = TerrainFlattener.TryFlatten(World, cell, drill, reuse);
                bool installable = Yard.CanInstallExtractor(origin, types[origin], out string whyAfter);
                bool cellVein = cellVeinOf[origin];
                if (plan.Ok)
                {
                    appliedOk++;
                    if (installable) installableAfter++;
                    else { okButNotInstallable++; if (notInstallable.Length < 600) notInstallable.AppendLine($"          {origin} 칸 {cell}: {whyAfter}"); }
                    if (cellVein) blockedYetFlattened++;
                }
                else if (!cellVein)
                {
                    // 칸 자체는 막히지 않았는데 평탄화 도구가 거부 — 손으로 파야만 놓을 수 있는 광맥
                    refusedWhileCellFree++;
                    freeButRefused[plan.Refusal] = freeButRefused.TryGetValue(plan.Refusal, out int n) ? n + 1 : 1;
                }
                if (cellVein && installable) blockedYetInstallable++;
            }
            World.FlushDirtyChunks();

            // 광맥 표본은 평탄화 전부를 거치고도 비트까지 그대로다
            int veinSamples = 0, veinChanged = 0;
            for (int n = 0; n < materialBefore.Length; n++)
            {
                if (!VeinDistribution.IsVein((BlockType)materialBefore[n])) continue;
                veinSamples++;
                if (field.Density[n] != densityBefore[n] || field.Material[n] != materialBefore[n]) veinChanged++;
            }

            string Fmt(Dictionary<FlattenRefusal, int> d)
            {
                var parts = new List<string>();
                foreach (var kv in d) parts.Add($"{kv.Key} {kv.Value}");
                parts.Sort();
                return string.Join(", ", parts);
            }

            Debug.Log($"[검증] 자연 광맥 {origins.Count}개 전수 (시드 {World.seed}) — 추출기 자리 칸 분류\n" +
                      $"        다른 광맥이 칸을 막음(영구 거부) {blockedByVein} / 칸이 암반 A {bedrockA} · B {bedrockB} · C {bedrockC} (합 {bedrockA + bedrockB + bedrockC}) / 칸은 흙·돌이고 바로 위 칸이 광맥 {upperVein} / 그 밖 {plain} (추출기 칸이 지표 바로 아래(y ≥ -1) {shallowTop}개)\n" +
                      $"        자연 상태 모델 판정: 사유가 기대와 다른 것 {reasonMismatch}개 (광맥이 막으면 \"{MachineYard.ExtractorVeinBlockedReason}\", 아니면 \"{MachineYard.ExtractorBuriedReason}\")\n" +
                      $"        평탄화 계획(Plan) 거부 분포 — 나무: {Fmt(refusals[PickaxeTier.Wood])}\n" +
                      $"                                      철: {Fmt(refusals[PickaxeTier.Iron])}\n" +
                      $"                                      강철: {Fmt(refusals[PickaxeTier.Steel])}\n" +
                      $"                                      드릴: {Fmt(refusals[PickaxeTier.Drill])}\n" +
                      $"        드릴로 전부 평탄화 적용: 허용 {appliedOk}개 → 그중 추출기 설치 가능 {installableAfter}개 (허용인데 설치 불가 {okButNotInstallable}개)\n" +
                      $"        칸은 막히지 않았는데 평탄화 도구가 거부한 광맥 {refusedWhileCellFree}개 ({Fmt(freeButRefused)} — 칸 바로 위가 광맥이라 위 칸을 못 비운다) — 곡괭이만으로 껍질까지 걷어 낼 수 있는지는 측정하지 않았다\n" +
                      (notInstallable.Length > 0 ? notInstallable.ToString() : "") +
                      $"        광맥 표본 {veinSamples}개 중 평탄화 뒤 바뀐 것 {veinChanged}개");

            Assert.AreEqual(origins.Count * 216, veinSamples, "광맥 표본 수가 436 x 216 이 아니다");
            Assert.AreEqual(0, reasonMismatch, "자연 상태 추출기 거부 사유가 기대와 다르다");
            Assert.AreEqual(0, veinChanged, "평탄화가 광맥 표본을 바꿨다");
            Assert.Greater(blockedByVein, 0, "다른 광맥이 막은 광맥이 하나도 없다 — SPEC 11장은 약 2% 라고 한다");
            Assert.Less(blockedByVein, origins.Count / 20, "다른 광맥이 막은 광맥이 너무 많다");
            Assert.AreEqual(0, blockedYetFlattened, "다른 광맥이 막은 칸을 평탄화가 비웠다");
            Assert.AreEqual(0, blockedYetInstallable, "다른 광맥이 막은 광맥에 추출기를 놓을 수 있다고 한다");
            Assert.AreEqual(0, okButNotInstallable, "평탄화가 허용됐는데 추출기를 못 놓는 광맥이 있다");
            Assert.AreEqual(origins.Count - blockedByVein - refusedWhileCellFree, appliedOk, "드릴로 평탄화되지 않은 광맥은 광맥이 막았거나(영구 거부) 칸 위가 광맥인 경우뿐이어야 한다");
            yield return null;
        }
    }
}
