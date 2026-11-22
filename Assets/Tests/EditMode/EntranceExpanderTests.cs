using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using ProjectMine.Items;
using ProjectMine.Save;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 광산 입구 확장 코어(<see cref="EntranceExpander"/> · <see cref="EntranceStages"/> · <c>VoxelWorld.EntranceStage</c> · 세이브 v16 의 entranceStage)의 계약.
    ///  - 문 단면이 설계 숫자 그대로 서는가 (폭 x 높이를 밀도 장 레이로 실측), 3단계는 2단계를 포함하는가
    ///  - 멱등 / 원자성(거부하면 밀도 불변) / 델타 왕복 / 처음 상태(지문·델타 0)는 단계와 무관한가
    ///  - 거부 사유 각각: 설치물(이름·칸 좌표, 지지 칸에만 걸친 경우, 이름 없는 보호 칸) · 광맥 · 차량 훅 · 광석+인벤 가득 · 순서
    ///  - 광석 정산은 굴착·평탄화와 같은 회계 (광석 부피 = 지급 개수)
    ///  - 세이브: 단계 정수 왕복, Load 가 다시 파지 않는다 (평탄화로 채운 바닥이 살아남는다), 범위 밖 단계는 월드를 건드리기 전에 거부, v15 파일 거부
    /// EditMode 월드엔 입구 경사로 박스·GameBootstrap 이 없다 — 설치물은 스텁 질의로, MachineYard 쪽 질의(<c>BlockingInstallName</c>)는 PlayMode 테스트가 본다.
    /// </summary>
    public class EntranceExpanderTests
    {
        GameObject host;
        VoxelWorld world;
        string tempPath;

        [SetUp]
        public void Setup()
        {
            world = TerrainTestHelpers.NewWorld(out host);
            tempPath = Path.Combine(Path.GetTempPath(), $"projectmine-entrance-test-{UnityEngine.Random.Range(100000, 999999)}.json");
        }

        [TearDown]
        public void TearDown()
        {
            if (host != null) Object.DestroyImmediate(host);
            if (tempPath != null && File.Exists(tempPath)) File.Delete(tempPath);
        }

        // ── 도우미 ─────────────────────────────────────────────────────

        /// <summary>설치물 스텁: 이름이 있는 칸 사전 + 이름 없이 보호만 하는 칸. IsCellProtected 는 MachineYard 와 같은 뜻 (그 칸 + 그 칸이 지지 칸인 위 칸).</summary>
        sealed class StubInstalls : IProtectionSource
        {
            public readonly Dictionary<Vector3Int, string> Names = new Dictionary<Vector3Int, string>();
            public readonly HashSet<Vector3Int> Silent = new HashSet<Vector3Int>();

            public bool IsCellProtected(Vector3Int cell) =>
                Names.ContainsKey(cell) || Names.ContainsKey(cell + Vector3Int.up) || Silent.Contains(cell);

            public string NameAt(Vector3Int cell) => Names.TryGetValue(cell, out var n) ? n : null;
        }

        static EntranceContext Ctx(StubInstalls installs = null, Inventory inv = null, OreCollector ore = null, Func<Bounds, string> vehicle = null) =>
            new EntranceContext
            {
                Inventory = inv, Ore = ore,
                Protection = installs,
                InstallNameAt = installs != null ? (Func<Vector3Int, string>)installs.NameAt : null,
                VehicleAt = vehicle,
            };

        ushort[] SnapshotDensity() => (ushort[])world.Field.Density.Clone();

        byte[] SnapshotMaterial() => (byte[])world.Field.Material.Clone();

        void AssertUntouched(ushort[] densityBefore, byte[] materialBefore, int revisionBefore, int stageBefore, string what)
        {
            Assert.IsTrue(densityBefore.SequenceEqual(world.Field.Density), $"{what}: 거부했는데 밀도가 바뀌었다 (원자성)");
            Assert.IsTrue(materialBefore.SequenceEqual(world.Field.Material), $"{what}: 거부했는데 재질이 바뀌었다");
            Assert.AreEqual(revisionBefore, world.Revision, $"{what}: 거부했는데 지형 Revision 이 올랐다");
            Assert.AreEqual(stageBefore, world.EntranceStage, $"{what}: 거부했는데 입구 단계가 올랐다");
        }

        static void Expand(VoxelWorld w, int stage)
        {
            var plan = EntranceExpander.TryExpand(w, stage, default);
            Assert.IsTrue(plan.Ok && plan.Applied, $"{stage}단계를 못 팠다: {plan.Reason}");
        }

        /// <summary>문 단면 중심 (x, 높이 중간, z=31.5) 에서 좌우(z)·위·아래(y) 로 쏴서 잰 폭 · 위 높이 · 바닥 y.</summary>
        void MeasureDoor(int stage, float x, out float width, out float topY, out float floorY)
        {
            float midY = EntranceStages.FloorY + EntranceStages.DoorHeight(stage) * 0.5f;
            var origin = new Vector3(x, midY, EntranceStages.CenterZ);
            Assert.IsTrue(VoxelRaycast.Raycast(world, origin, Vector3.back, 6f, out var lo), $"x={x}: -z 벽을 못 맞혔다");
            Assert.IsTrue(VoxelRaycast.Raycast(world, origin, Vector3.forward, 6f, out var hi), $"x={x}: +z 벽을 못 맞혔다");
            Assert.IsTrue(VoxelRaycast.Raycast(world, origin, Vector3.up, 8f, out var up), $"x={x}: 천장을 못 맞혔다");
            Assert.IsTrue(VoxelRaycast.Raycast(world, origin, Vector3.down, 8f, out var down), $"x={x}: 바닥을 못 맞혔다");
            width = hi.Point.z - lo.Point.z;
            topY = up.Point.y;
            floorY = down.Point.y;
        }

        // ── 1. 단계표 ──

        [Test]
        public void 단계표는_설계_숫자_그대로다()
        {
            Assert.AreEqual(1, EntranceStages.First);
            Assert.AreEqual(3, EntranceStages.Last);
            Assert.IsTrue(EntranceStages.IsValid(1) && EntranceStages.IsValid(3));
            Assert.IsFalse(EntranceStages.IsValid(0) || EntranceStages.IsValid(4));
            Assert.IsFalse(EntranceStages.IsExpandable(1));
            Assert.IsTrue(EntranceStages.IsExpandable(2) && EntranceStages.IsExpandable(3));
            Assert.IsFalse(EntranceStages.IsExpandable(4));

            Assert.AreEqual(31.5f, EntranceStages.CenterZ, 1e-5f, "문 중심 z = 트렌치 중심");
            Assert.AreEqual(-5f, EntranceStages.FloorY, 1e-5f, "문 바닥 y = 착지면");
            Assert.AreEqual(-SurfaceWorld.TrenchDepth, EntranceStages.FloorY);
            Assert.AreEqual((SurfaceWorld.TrenchMinZ + SurfaceWorld.TrenchMaxZ + 1) * 0.5f, EntranceStages.CenterZ);
            Assert.AreEqual(14.5f, EntranceStages.DigStartX); Assert.AreEqual(18.5f, EntranceStages.DigEndX);
            Assert.Less(EntranceStages.DigStartX, SurfaceWorld.TrenchEndX + SurfaceWorld.LandingRun + 1, "파기는 끝 벽(x=15)보다 앞에서 시작해 착지 공기와 겹친다");
            Assert.GreaterOrEqual(19f - EntranceStages.DigEndX, 0.5f, "이 시드의 자연 광맥 (19,-4,31) 과 0.5m 이상 띄운다");

            Assert.AreEqual("사람 크기", EntranceStages.Name(1));
            Assert.AreEqual("ATV 크기", EntranceStages.Name(2));
            Assert.AreEqual("트럭 크기", EntranceStages.Name(3));
            Assert.AreEqual(2.2f, EntranceStages.DoorWidth(2)); Assert.AreEqual(2.2f, EntranceStages.DoorHeight(2));
            Assert.AreEqual(3.0f, EntranceStages.DoorWidth(3)); Assert.AreEqual(3.5f, EntranceStages.DoorHeight(3));
            Assert.IsFalse(EntranceStages.HasDoor(1)); Assert.IsTrue(EntranceStages.HasDoor(2) && EntranceStages.HasDoor(3));

            // 문은 트렌치 안에 든다 (폭이 트렌치 폭 3.0 이하) — 트렌치 벽을 건드리지 않는다
            Assert.LessOrEqual(EntranceStages.DoorWidth(3), SurfaceWorld.TrenchMaxZ - SurfaceWorld.TrenchMinZ + 1f);
            Assert.IsTrue(float.IsPositiveInfinity(EntranceStages.SignedDistance(1, 16f, -4f, 31.5f)), "1단계는 아무것도 안 판다");
            Assert.Less(EntranceStages.SignedDistance(2, 16f, -4f, 31.5f), 0f, "문 안은 음수");
            Assert.Greater(EntranceStages.SignedDistance(2, 16f, -4f, 33.5f), 0f, "문 밖은 양수");
        }

        // ── 2. 문 단면 실측 ──

        [Test]
        public void 단계_2와_3의_문_단면은_폭과_높이와_바닥이_설계_숫자_그대로다()
        {
            var sb = new StringBuilder("[검증] 입구 문 단면 실측 (밀도 장 레이, 중심 z=31.5)" + Environment.NewLine);
            foreach (int stage in new[] { 2, 3 })
            {
                Expand(world, stage);
                float w0 = EntranceStages.DoorWidth(stage), h0 = EntranceStages.DoorHeight(stage);
                foreach (float x in new[] { 15.5f, 16.5f, 17.5f })
                {
                    MeasureDoor(stage, x, out float width, out float topY, out float floorY);
                    float height = topY - floorY;
                    sb.AppendLine($"        {stage}단계 x={x}: 폭 {width:0.000} (기대 {w0:0.0}) / 높이 {height:0.000} (기대 {h0:0.0}) / 바닥 y {floorY:0.000} / 천장 y {topY:0.000}");
                    Assert.AreEqual(w0, width, 0.03f, $"{stage}단계 x={x}: 문 폭");
                    Assert.AreEqual(h0, height, 0.03f, $"{stage}단계 x={x}: 문 높이");
                    Assert.AreEqual(-5f, floorY, 0.02f, $"{stage}단계 x={x}: 바닥은 착지면 y=-5 와 같은 평면");
                }
            }
            Debug.Log(sb.ToString());
        }

        [Test]
        public void 문은_끝_벽을_열고_x_18_5에서_닫히며_바닥은_착지면과_이어진다()
        {
            var ahead = new Vector3(13f, -4f, EntranceStages.CenterZ);
            Assert.IsTrue(VoxelRaycast.Raycast(world, ahead, Vector3.right, 12f, out var before));
            Assert.AreEqual(15f, before.Point.x, 0.02f, "1단계: 착지에서 +x 로 쏘면 끝 벽 x=15");

            Expand(world, 2);
            Assert.IsTrue(VoxelRaycast.Raycast(world, ahead, Vector3.right, 12f, out var after2));
            Assert.AreEqual(18.5f, after2.Point.x, 0.03f, "2단계: 끝 벽이 열리고 문 안쪽 끝 x=18.5 에서 닫힌다");

            Expand(world, 3);
            Assert.IsTrue(VoxelRaycast.Raycast(world, ahead, Vector3.right, 12f, out var after3));
            Assert.AreEqual(18.5f, after3.Point.x, 0.03f, "3단계도 같은 깊이");

            // 착지 바닥(x=13)과 문 바닥(x=16.5, 18) 사이에 턱이 없다
            foreach (float x in new[] { 13f, 14.4f, 15.6f, 16.5f, 18f })
            {
                Assert.IsTrue(VoxelRaycast.Raycast(world, new Vector3(x, -4f, EntranceStages.CenterZ), Vector3.down, 3f, out var floor));
                Assert.AreEqual(-5f, floor.Point.y, 0.02f, $"x={x}: 바닥 높이");
            }

            // 문 옆 트렌치 벽(z=30, 33)은 문 앞(x<15)에서 그대로다
            Assert.IsTrue(VoxelRaycast.Raycast(world, new Vector3(13f, -4f, EntranceStages.CenterZ), Vector3.back, 5f, out var wallMin));
            Assert.AreEqual(30f, wallMin.Point.z, 0.02f);
            Assert.IsTrue(VoxelRaycast.Raycast(world, new Vector3(13f, -4f, EntranceStages.CenterZ), Vector3.forward, 5f, out var wallMax));
            Assert.AreEqual(33f, wallMax.Point.z, 0.02f);
        }

        [Test]
        public void 삼단계는_이단계를_포함하고_직행해도_같은_모양이다()
        {
            Expand(world, 2);
            var after2 = SnapshotDensity();
            Expand(world, 3);
            var after3 = SnapshotDensity();

            int lower = 0, equal = 0;
            for (int n = 0; n < after2.Length; n++)
            {
                Assert.LessOrEqual(after3[n], after2[n], $"표본 {n}: 3단계가 2단계가 판 곳을 다시 메웠다");
                if (after3[n] < after2[n]) lower++; else equal++;
            }
            Assert.Greater(lower, 0, "3단계가 2단계보다 더 팠다");

            // 2단계를 건너뛴 직행(치트)도 같은 최종 모양
            var direct = TerrainTestHelpers.NewWorld(out var directHost);
            try
            {
                Assert.IsNull(EntranceExpander.ForceApply(direct, 3, default));
                Assert.AreEqual(3, direct.EntranceStage);
                Assert.IsTrue(TerrainTestHelpers.SameDensity(world, direct, out string first), $"직행 3단계가 순서대로 판 3단계와 다르다: {first}");
                Assert.IsTrue(TerrainTestHelpers.SameMaterial(world, direct, out string firstMat), $"재질이 바뀌었다: {firstMat}");
            }
            finally { Object.DestroyImmediate(directHost); }
            Debug.Log($"[검증] 3단계는 2단계를 포함: 2→3 에서 더 낮아진 표본 {lower:N0}개, 나머지 {equal:N0}개는 같다 (더 높아진 표본 0). 직행(ForceApply 3) 과 순차(2→3) 의 밀도·재질 전수 일치");
        }

        // ── 3. 멱등 · 원자성 ──

        [Test]
        public void 두_번_적용해도_두_번째는_아무것도_안_바꾼다()
        {
            Expand(world, 2);
            var after = SnapshotDensity();
            int revision = world.Revision;

            // 같은 단계를 또 사려 하면 "보유 중" 으로 거부되고 아무것도 안 바뀐다
            var again = EntranceExpander.TryExpand(world, 2, default);
            Assert.AreEqual(EntranceRefusal.AlreadyBuilt, again.Refusal);
            Assert.AreEqual(0, again.ChangeCount);
            Assert.IsTrue(after.SequenceEqual(world.Field.Density));
            Assert.AreEqual(revision, world.Revision);

            // 파기 자체가 멱등이다 (min): 단계 정수만 되돌려 다시 계획해도 바뀌는 표본이 0 — 지형은 그대로, 단계만 오른다
            world.SetEntranceStage(1);
            var replan = EntranceExpander.Plan(world, 2, default);
            Assert.IsTrue(replan.Ok);
            Assert.AreEqual(0, replan.ChangeCount, "이미 판 자리를 다시 계획하면 바뀌는 표본이 0 이다 (min 이라 멱등)");
            Assert.IsTrue(EntranceExpander.Apply(world, replan, default));
            Assert.AreEqual(2, world.EntranceStage);
            Assert.IsTrue(after.SequenceEqual(world.Field.Density));
            Assert.AreEqual(revision, world.Revision, "바뀐 표본이 없으면 재메쉬도 없다");
        }

        [Test]
        public void 낡은_계획은_적용_전에_다시_세운다()
        {
            var plan = EntranceExpander.Plan(world, 2, default);
            Assert.IsTrue(plan.Ok);
            int expectedChanges = plan.ChangeCount;
            int planRevision = plan.Revision;
            float volumeBefore = plan.RemovedVolume;
            Assert.Greater(expectedChanges, 0);

            // 계획을 세운 뒤 지형이 바뀐다 (누군가 같은 자리를 먼저 팠다)
            var carver = new TerrainCarver();
            carver.Carve(world, new Vector3(16.5f, -4f, 31.5f), 0.8f, 5f, PickaxeTier.Drill, null, null, new CarveResult());
            Assert.AreNotEqual(planRevision, world.Revision);

            Assert.IsTrue(EntranceExpander.Apply(world, plan, default));
            Assert.AreEqual(2, world.EntranceStage);
            Assert.AreNotEqual(planRevision, plan.Revision, "Apply 가 낡은 계획을 다시 세웠다");
            Assert.LessOrEqual(plan.ChangeCount, expectedChanges);
            Assert.Less(plan.RemovedVolume, volumeBefore - 0.05f, "먼저 판 만큼은 입구 확장이 깎을 부피에서 빠진다 (낡은 계획의 부피로 광석을 주면 안 된다)");
        }

        // ── 4. 델타 왕복 · 처음 상태 불변 ──

        [Test]
        public void 확장한_지형은_델타로_왕복하고_크기를_잰다()
        {
            var sb = new StringBuilder("[검증] 입구 확장의 세이브 델타 크기 (밀도 구간, 처음 상태 대비)" + Environment.NewLine);
            foreach (int stage in new[] { 2, 3 })
            {
                Expand(world, stage);
                var delta = VoxelDelta.Encode(world);
                sb.AppendLine($"        {stage}단계: 바뀐 표본 {delta.ChangedSamples:N0}개 / 청크 {delta.ChangedChunks}개, 압축 전 {delta.RawBytes:N0} → 압축 후 {delta.Bytes.Length:N0} 바이트, 재질 변화 {delta.ChangedMaterialSamples}");
                Assert.AreEqual(0, delta.ChangedMaterialSamples, "입구 확장은 재질을 안 건드린다");
                Assert.Greater(delta.ChangedSamples, 0);
                Assert.Less(delta.Bytes.Length, 20000, "델타는 수 KB 안쪽이어야 한다");

                var fresh = TerrainTestHelpers.NewWorld(out var freshHost);
                try
                {
                    VoxelDelta.Apply(delta.Bytes, fresh, delta.MaterialBytes);
                    Assert.IsTrue(TerrainTestHelpers.SameDensity(world, fresh, out string first), $"{stage}단계: 델타로 복원한 지형이 원본과 다르다: {first}");
                    Assert.IsTrue(TerrainTestHelpers.SameMaterial(world, fresh, out string firstMat), $"{stage}단계: 재질이 다르다: {firstMat}");
                }
                finally { Object.DestroyImmediate(freshHost); }
            }
            sb.AppendLine($"        표본 {WorldSettings.TotalSamples:N0}개 전수 비교(정수) 불일치 0");
            Debug.Log(sb.ToString());
        }

        [Test]
        public void 처음_상태는_단계와_무관하다_델타_0_지문_불변()
        {
            Assert.AreEqual(1, world.EntranceStage, "새로 만든 월드는 1단계");
            Assert.AreEqual(0, VoxelDelta.Encode(world).ChangedSamples, "확장 전 월드의 델타는 0 이다 (트렌치는 생성의 일부)");

            uint fingerprint = world.PristineFingerprint;
            var pristine = (ushort[])world.PristineDensity.Clone();
            Expand(world, 2);
            Expand(world, 3);
            Assert.AreEqual(fingerprint, world.PristineFingerprint, "처음 상태 지문은 확장으로 안 바뀐다");
            Assert.IsTrue(pristine.SequenceEqual(world.PristineDensity), "처음 상태 스냅샷은 확장으로 안 바뀐다");
            Assert.AreNotEqual(0, VoxelDelta.Encode(world).ChangedSamples);

            // 다시 만들면 1단계 · 지문 같음
            world.Generate();
            Assert.AreEqual(1, world.EntranceStage, "Generate 가 단계를 1 로 되돌린다");
            Assert.AreEqual(fingerprint, world.PristineFingerprint);
            Assert.AreEqual(0, VoxelDelta.Encode(world).ChangedSamples);

            var other = TerrainTestHelpers.NewWorld(out var otherHost);
            try
            {
                Assert.AreEqual(fingerprint, other.PristineFingerprint, "다른 월드의 처음 상태 지문도 같다");
                Assert.AreEqual(fingerprint, TerrainGenerator.Fingerprint(other.Field));
            }
            finally { Object.DestroyImmediate(otherHost); }
        }

        [Test]
        public void 단계_정수만_세울_수_있고_범위_밖은_예외다()
        {
            world.SetEntranceStage(3);
            Assert.AreEqual(3, world.EntranceStage);
            world.SetEntranceStage(1);
            Assert.AreEqual(1, world.EntranceStage);
            Assert.Throws<ArgumentOutOfRangeException>(() => world.SetEntranceStage(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => world.SetEntranceStage(4));
            Assert.AreEqual(1, world.EntranceStage, "예외를 던진 시도는 값을 안 바꾼다");
        }

        // ── 5. 순서 · 단계 번호 ──

        [Test]
        public void 순서_다음_단계만_살_수_있다_치트는_직행한다()
        {
            var before = SnapshotDensity(); var matBefore = SnapshotMaterial(); int rev = world.Revision;

            var skip = EntranceExpander.Plan(world, 3, default);
            Assert.AreEqual(EntranceRefusal.PreviousStageMissing, skip.Refusal, "1단계에서 3단계 직행은 거부");
            StringAssert.Contains("앞 단계", skip.Reason);
            AssertUntouched(before, matBefore, rev, 1, "순서 거부");

            foreach (int bad in new[] { -1, 0, 1, 4, 9 })
            {
                var plan = EntranceExpander.Plan(world, bad, default);
                Assert.AreEqual(EntranceRefusal.InvalidStage, plan.Refusal, $"단계 {bad}");
                Assert.IsFalse(plan.Ok);
            }
            AssertUntouched(before, matBefore, rev, 1, "잘못된 단계 거부");

            // 치트: 같은 거부 규칙 중 순서는 무시
            Assert.IsNull(EntranceExpander.ForceApply(world, 3, default));
            Assert.AreEqual(3, world.EntranceStage);

            // 이미 그 단계 이상이면 거부 (일반) / 아무것도 안 함 (치트 — 몇 번 눌러도 안전)
            Assert.AreEqual(EntranceRefusal.AlreadyBuilt, EntranceExpander.Plan(world, 2, default).Refusal);
            Assert.AreEqual(EntranceRefusal.AlreadyBuilt, EntranceExpander.Plan(world, 3, default).Refusal);
            var final = SnapshotDensity(); int revFinal = world.Revision;
            Assert.IsNull(EntranceExpander.ForceApply(world, 3, default));
            Assert.IsNull(EntranceExpander.ForceApply(world, 2, default));
            Assert.IsTrue(final.SequenceEqual(world.Field.Density));
            Assert.AreEqual(revFinal, world.Revision);
            Assert.AreEqual(EntranceExpander.InvalidStageReason, EntranceExpander.ForceApply(world, 1, default));
        }

        // ── 6. 설치물 거부 ──

        [Test]
        public void 깎이는_칸에_설치물이_있으면_이름과_칸_좌표를_말하고_거부하며_지형은_불변이다()
        {
            var sb = new StringBuilder("[검증] 설치물 거부 (2단계, 스텁 설치물)" + Environment.NewLine);
            var cases = new (string what, Vector3Int cell, string name)[]
            {
                ("컨베이어", new Vector3Int(16, -4, 31), "컨베이어"),
                ("상자",     new Vector3Int(17, -5, 32), "상자"),
                ("레일(착지 끝 칸의 문 안쪽)", new Vector3Int(15, -5, 31), "레일"),
            };
            foreach (var (what, cell, name) in cases)
            {
                var before = SnapshotDensity(); var matBefore = SnapshotMaterial(); int rev = world.Revision;
                var installs = new StubInstalls();
                installs.Names[cell] = name;

                var plan = EntranceExpander.Plan(world, 2, Ctx(installs));
                sb.AppendLine($"        {what} {cell}: {plan.Refusal} — \"{plan.Reason}\"");
                Assert.AreEqual(EntranceRefusal.Installed, plan.Refusal, what);
                StringAssert.Contains(name, plan.Reason);
                StringAssert.Contains($"{cell.x}, {cell.y}, {cell.z}", plan.Reason, "사유에 칸 좌표가 들어간다");
                Assert.AreEqual(cell, plan.RefusalCell);
                Assert.AreEqual(name, plan.RefusalName);
                Assert.AreEqual(0, plan.ChangeCount, "거부된 계획은 변경이 0 이다");

                var tried = EntranceExpander.TryExpand(world, 2, Ctx(installs));
                Assert.IsFalse(tried.Applied);
                AssertUntouched(before, matBefore, rev, 1, what);
            }
            Debug.Log(sb.ToString());
        }

        [Test]
        public void 지지_칸에만_걸친_설치물도_거부한다_위_칸의_설치물은_아래_칸이_지지_칸이다()
        {
            // 2단계 문 윗면은 y=-2.8 — 맨 윗 판 표본 행(y=-2.75)이 칸 y=-3 에서 바뀐다. 칸 y=-2 의 표본은 안 바뀌지만 그 칸의 설치물은 칸 y=-3 이 지지 칸이다.
            var above = new Vector3Int(16, -2, 31);
            var installs = new StubInstalls();
            installs.Names[above] = "상자";
            var before = SnapshotDensity(); var matBefore = SnapshotMaterial(); int rev = world.Revision;

            var plan = EntranceExpander.Plan(world, 2, Ctx(installs));
            Debug.Log($"[검증] 지지 칸에만 걸친 설치물 {above}: {plan.Refusal} — \"{plan.Reason}\"");
            Assert.AreEqual(EntranceRefusal.Installed, plan.Refusal);
            Assert.AreEqual(above, plan.RefusalCell, "거부 칸은 설치물이 선 칸이다 (바뀌는 표본이 속한 지지 칸이 아니라)");
            StringAssert.Contains("상자", plan.Reason);
            AssertUntouched(before, matBefore, rev, 1, "지지 칸 거부");
        }

        [Test]
        public void 이름_없이_보호만_하는_칸은_설치물이라고_말한다()
        {
            var installs = new StubInstalls();
            installs.Silent.Add(new Vector3Int(17, -4, 32));
            var plan = EntranceExpander.Plan(world, 2, new EntranceContext { Protection = installs });   // 이름 질의 없음
            Assert.AreEqual(EntranceRefusal.Installed, plan.Refusal);
            Assert.AreEqual("설치물", plan.RefusalName);
            StringAssert.Contains("설치물이", plan.Reason);
            StringAssert.Contains("17, -4, 32", plan.Reason);
        }

        [Test]
        public void 깎이지_않는_칸의_설치물은_구매를_막지_않는다_착지_위_라인_멀리_있는_설치물()
        {
            var installs = new StubInstalls();
            // 착지 구간(x 11~14)은 이미 공기라 표본이 안 바뀐다 — 라인이 깔려 있어도 된다
            foreach (int x in new[] { 11, 12, 13, 14 }) installs.Names[new Vector3Int(x, -5, 31)] = "컨베이어";
            installs.Names[new Vector3Int(14, -5, 30)] = "상자";
            installs.Names[new Vector3Int(14, -5, 32)] = "상자";
            // 멀리 있는 설치물
            installs.Names[new Vector3Int(40, -20, 40)] = "상자";
            installs.Names[new Vector3Int(16, -5, 36)] = "추출기";   // 문 옆 벽 너머 (z 36)

            var plan = EntranceExpander.Plan(world, 2, Ctx(installs));
            Assert.IsTrue(plan.Ok, plan.Reason);
            Assert.Greater(plan.ChangeCount, 0);
            Assert.IsTrue(EntranceExpander.TryExpand(world, 2, Ctx(installs)).Applied);
            Debug.Log($"[검증] 착지 위 라인(x 11~14)·먼 설치물이 있어도 2단계 구매 성공 — 바뀐 표본 {plan.ChangeCount}개");
        }

        [Test]
        public void 단계마다_깎는_범위가_달라_거부도_단계별이다()
        {
            // z=29 칸은 3단계(폭 3.0 → z 30~33)의 바깥 띠(0.5m)에만 들고 2단계(z 30.4~32.6)의 띠에는 안 든다.
            var installs = new StubInstalls();
            var cell = new Vector3Int(16, -4, 29);
            installs.Names[cell] = "컨베이어";

            Assert.IsTrue(EntranceExpander.Plan(world, 2, Ctx(installs)).Ok, "2단계는 z=29 칸을 안 건드린다");
            Expand(world, 2);

            var stage3 = EntranceExpander.Plan(world, 3, Ctx(installs));
            Assert.AreEqual(EntranceRefusal.Installed, stage3.Refusal, "3단계는 z=29 칸의 표본을 깎는다");
            Assert.AreEqual(cell, stage3.RefusalCell);

            // 철거하면 된다
            installs.Names.Clear();
            Assert.IsTrue(EntranceExpander.TryExpand(world, 3, Ctx(installs)).Applied);
        }

        // ── 7. 광맥 거부 ──

        [Test]
        public void 깎이는_표본에_광맥_재질이_있으면_거부하고_바깥_광맥은_상관없다()
        {
            // 문 안 표본 하나를 광맥 재질로
            var veinSample = new Vector3(16.3f, -4f, 31.3f);
            TerrainTestHelpers.FillMaterial(world, veinSample, veinSample, BlockType.GoldVein);
            var before = SnapshotDensity(); var matBefore = SnapshotMaterial(); int rev = world.Revision;

            var plan = EntranceExpander.Plan(world, 2, default);
            Debug.Log($"[검증] 광맥 거부: {plan.Refusal} — \"{plan.Reason}\" (재질 {plan.RefusalMaterial})");
            Assert.AreEqual(EntranceRefusal.Vein, plan.Refusal);
            Assert.AreEqual(BlockType.GoldVein, plan.RefusalMaterial);
            StringAssert.Contains("광맥", plan.Reason);
            Assert.IsFalse(EntranceExpander.TryExpand(world, 2, default).Applied);
            AssertUntouched(before, matBefore, rev, 1, "광맥 거부");

            // 광맥 재질을 치우면 된다
            TerrainTestHelpers.FillMaterial(world, veinSample, veinSample, BlockType.Dirt);
            Assert.IsTrue(EntranceExpander.Plan(world, 2, default).Ok);
        }

        [Test]
        public void 이_시드의_자연_광맥은_3단계_상자에도_안_닿는다()
        {
            // 입구 주변 자연 광맥 (19,-4,31) 구리: 끝 벽에서 4m 뒤, 3단계 상자 끝 18.5 에서 0.5m 이상 떨어져 있다.
            Expand(world, 2);
            var plan = EntranceExpander.Plan(world, 3, default);
            Assert.IsTrue(plan.Ok, plan.Reason);
            foreach (var change in plan.Changes)
                Assert.IsFalse(VeinDistribution.IsVein((BlockType)change.OldMaterial), $"표본 ({change.I},{change.J},{change.K}) 이 광맥이다");
        }

        [Test]
        public void F9_치트_광맥_자리_16_31은_입구_확장과_겹친다_알려진_상호작용()
        {
            // 치트 F9 의 첫 자리 (16,31) 는 y -3..0 · x 16..19 · z 31..34 상자 — 문 윗면(y=-2.8) 바로 위 표본 행이 걸린다. 광맥은 안 깎이므로 거부된다.
            Assert.IsTrue(world.PlaceVein(new Vector3Int(16, -3, 31), BlockType.CopperVein), "치트 광맥을 놓을 수 없다 (자연 광맥과 겹침?)");
            var plan = EntranceExpander.Plan(world, 2, default);
            Debug.Log($"[검증] F9 치트 광맥 (16,-3,31) 위에서 2단계: {plan.Refusal} — \"{plan.Reason}\"");
            Assert.AreEqual(EntranceRefusal.Vein, plan.Refusal);
        }

        // ── 8. 차량 훅 ──

        [Test]
        public void 차량_훅이_이름을_돌려주면_거부하고_영역은_깎이는_자리와_이웃_표본이다()
        {
            Bounds? seen = null;
            var plan = EntranceExpander.Plan(world, 2, Ctx(vehicle: b => { seen = b; return "ATV"; }));
            Assert.AreEqual(EntranceRefusal.Vehicle, plan.Refusal);
            StringAssert.Contains("ATV", plan.Reason);
            Assert.IsTrue(seen.HasValue, "훅이 불리지 않았다");

            // 훅에 넘긴 영역은 문 상자(14.5~18.5, 폭 2.2, 높이 2.2)를 품고, 표본 ±1 (0.5m) 안쪽이다
            Bounds door = EntranceStages.DigBounds(2);
            Bounds b2 = seen.Value;
            Assert.IsTrue(b2.Contains(door.center));
            Assert.LessOrEqual(b2.max.x, door.max.x + 1.1f); Assert.GreaterOrEqual(b2.min.x, 14.5f - 0.1f);
            Assert.LessOrEqual(b2.max.z, door.max.z + 1.1f); Assert.GreaterOrEqual(b2.min.z, door.min.z - 1.1f);
            Assert.LessOrEqual(b2.max.y, door.max.y + 1.1f);
            Debug.Log($"[검증] 차량 훅에 넘긴 영역 center {b2.center} size {b2.size} (문 상자 {door.center} / {door.size})");

            // 훅이 null 을 돌려주거나 훅이 없으면 통과
            Assert.IsTrue(EntranceExpander.Plan(world, 2, Ctx(vehicle: _ => null)).Ok);
            Assert.IsTrue(EntranceExpander.Plan(world, 2, default).Ok);

            // 영역에 안 걸리는 차량(램프 위)은 통과, 문 안에 선 차량은 거부 — 훅 구현이 상자 교차로 판정하는 흔한 모양
            var onRamp = new Bounds(new Vector3(6f, -3f, 31.5f), new Vector3(1.7f, 1.78f, 1.7f));
            var inDoor = new Bounds(new Vector3(16.5f, -4.1f, 31.5f), new Vector3(1.7f, 1.78f, 1.7f));
            Assert.IsTrue(EntranceExpander.Plan(world, 2, Ctx(vehicle: b => b.Intersects(onRamp) ? "ATV" : null)).Ok);
            Assert.AreEqual(EntranceRefusal.Vehicle, EntranceExpander.Plan(world, 2, Ctx(vehicle: b => b.Intersects(inDoor) ? "ATV" : null)).Refusal);
        }

        // ── 8b. 거부 사유 우선순위 (원인이 겹칠 때 무엇이 먼저 말하는가) ──

        /// <summary>
        /// 설치물(스텁 "상자") · 광맥 · 차량 훅 · 가득 찬 인벤 + 광석을 한 무대에 같이 만든다. 광맥 표본은 광석을 심은 자리(x 16.1~17.9)와 겹치지 않는 문 안쪽 끝 (18.25, -3.75, 31.25).
        /// <see cref="Reset"/> 으로 네 원인을 전부 되살리고, 각 원인을 치우는 메서드로 하나씩 걷어 낸다.
        /// </summary>
        sealed class PileOfCauses
        {
            public static readonly Vector3Int InstallCell = new Vector3Int(16, -4, 31);
            public static readonly Vector3 VeinSample = new Vector3(18.2f, -4f, 31.3f);

            readonly VoxelWorld world;
            public StubInstalls Installs = new StubInstalls();
            public bool VehicleThere = true;
            public Inventory Inv;
            public readonly OreCollector Ore = new OreCollector();
            public readonly Func<Bounds, string> VehicleHook;

            public PileOfCauses(VoxelWorld w)
            {
                world = w;
                VehicleHook = _ => VehicleThere ? "ATV" : null;
                Reset();
            }

            public void Reset()
            {
                Installs = new StubInstalls();
                Installs.Names[InstallCell] = "상자";
                TerrainTestHelpers.FillMaterial(world, VeinSample, VeinSample, BlockType.GoldVein);
                VehicleThere = true;
                FillInventory();
            }

            public void FillInventory()
            {
                Inv = new Inventory(slotCount: 1);
                Inv.Add(ItemType.IronOre, Inventory.StackSize);   // 유일한 칸이 철광석으로 가득 — 구리 광석이 들어갈 자리가 없다
            }

            public void RemoveInstall() => Installs.Names.Clear();
            public void RemoveVein() => TerrainTestHelpers.FillMaterial(world, VeinSample, VeinSample, BlockType.Dirt);
            public void RemoveVehicle() => VehicleThere = false;
            public void EmptyInventory() => Inv = new Inventory();

            public EntranceContext Ctx() => new EntranceContext
            {
                Inventory = Inv, Ore = Ore,
                Protection = Installs, InstallNameAt = Installs.NameAt,
                VehicleAt = VehicleHook,
            };
        }

        [Test]
        public void 거부_원인이_겹치면_설치물_광맥_차량_인벤_순서로_하나씩_말한다()
        {
            PlantCopper();   // 광석 (인벤 가득 사유의 원인)
            var pile = new PileOfCauses(world);
            var sb = new StringBuilder("[검증] 거부 사유 우선순위 (2단계, 원인 4개를 한 무대에 — 하나씩 치울 때마다 다음 사유가 드러난다)" + Environment.NewLine);

            void Expect(EntranceRefusal expected, string reasonPart, string what)
            {
                var before = SnapshotDensity(); var matBefore = SnapshotMaterial(); int rev = world.Revision;
                var ctx = pile.Ctx();
                var plan = EntranceExpander.Plan(world, 2, ctx);
                sb.AppendLine($"        {what}: {plan.Refusal} — \"{plan.Reason}\"");
                Assert.AreEqual(expected, plan.Refusal, $"{what}: 사유 우선순위가 다르다 (\"{plan.Reason}\")");
                StringAssert.Contains(reasonPart, plan.Reason, what);
                Assert.AreEqual(0, plan.ChangeCount, $"{what}: 거부된 계획은 변경이 0 이다");
                Assert.IsFalse(EntranceExpander.TryExpand(world, 2, ctx).Applied, $"{what}: 적용되면 안 된다");
                AssertUntouched(before, matBefore, rev, 1, what);
            }

            Expect(EntranceRefusal.Installed, "상자", "설치물 + 광맥 + 차량 + 인벤 가득");
            pile.RemoveInstall();
            Expect(EntranceRefusal.Vein, "광맥", "광맥 + 차량 + 인벤 가득");
            pile.RemoveVein();
            Expect(EntranceRefusal.Vehicle, "ATV", "차량 + 인벤 가득");
            pile.RemoveVehicle();
            Expect(EntranceRefusal.InventoryFull, EntranceExpander.InventoryFullReason, "인벤 가득");

            // 원인을 다 치우면 된다 (인벤을 비우면 구리가 들어간다)
            pile.EmptyInventory();
            var ok = EntranceExpander.TryExpand(world, 2, pile.Ctx());
            sb.AppendLine($"        원인 없음: {(ok.Applied ? "적용" : "거부")} (구리 {pile.Inv.TotalCount(ItemType.CopperOre)}개 받음)");
            Assert.IsTrue(ok.Applied, ok.Reason);
            Assert.AreEqual(2, world.EntranceStage);
            Assert.Greater(pile.Inv.TotalCount(ItemType.CopperOre), 0, "광석을 받았다");
            Debug.Log(sb.ToString());
        }

        [Test]
        public void 단계_번호_사유는_원인이_전부_있어도_가장_먼저_말한다_치트는_순서만_건너뛴다()
        {
            PlantCopper();
            var pile = new PileOfCauses(world);   // 설치물·광맥·차량·인벤 가득이 전부 있다
            var sb = new StringBuilder("[검증] 거부 사유 우선순위 — 단계 번호·보유·순서가 월드 사유보다 앞 (원인 4개가 전부 있는 채로)" + Environment.NewLine);
            var before = SnapshotDensity(); var matBefore = SnapshotMaterial(); int rev = world.Revision;

            // 1단계는 "사람 크기" 라 살 수 없다. 이미 1단계를 갖고 있어도 "보유 중" 이 아니라 잘못된 단계다 (InvalidStage > AlreadyBuilt).
            // 4단계는 순서 사유(앞 단계 미보유)보다 잘못된 단계가 먼저다 (InvalidStage > PreviousStageMissing).
            foreach (int bad in new[] { 1, 4 })
            {
                var plan = EntranceExpander.Plan(world, bad, pile.Ctx());
                sb.AppendLine($"        {bad}단계 (보유 1): {plan.Refusal}");
                Assert.AreEqual(EntranceRefusal.InvalidStage, plan.Refusal, $"{bad}단계");
            }

            // 1단계에서 3단계 직행: 3단계 상자도 설치물·광맥을 걸치지만 순서가 먼저다 (PreviousStageMissing > 월드 사유)
            var skip = EntranceExpander.Plan(world, 3, pile.Ctx());
            sb.AppendLine($"        3단계 (보유 1): {skip.Refusal}");
            Assert.AreEqual(EntranceRefusal.PreviousStageMissing, skip.Refusal);
            Assert.AreEqual(0, skip.ChangeCount, "순서 사유는 바뀌는 표본을 세기 전에 나온다");

            // 이미 가진 단계: 월드 사유가 아니라 "보유 중" (AlreadyBuilt > 월드 사유). 단계 정수만 세운 상태라 지형엔 원인이 그대로 있다.
            // "보유 중" 과 "앞 단계 미보유" 는 서로 겹칠 수 없다 (stage <= 보유 vs stage > 보유+1) — 둘의 앞뒤는 관측할 수 없고, 보유 중이 월드 사유보다 앞이라는 것만 본다.
            world.SetEntranceStage(2);
            var have = EntranceExpander.Plan(world, 2, pile.Ctx());
            sb.AppendLine($"        2단계 (보유 2): {have.Refusal}");
            Assert.AreEqual(EntranceRefusal.AlreadyBuilt, have.Refusal);
            world.SetEntranceStage(3);
            Assert.AreEqual(EntranceRefusal.AlreadyBuilt, EntranceExpander.Plan(world, 2, pile.Ctx()).Refusal, "보유한 단계보다 낮은 단계도 순서 사유가 아니라 보유 중이다");
            Assert.AreEqual(EntranceRefusal.AlreadyBuilt, EntranceExpander.Plan(world, 3, pile.Ctx()).Refusal);
            world.SetEntranceStage(1);
            AssertUntouched(before, matBefore, rev, 1, "단계 번호 거부");

            // 치트(ForceApply)는 순서만 건너뛴다: 1단계에서 3단계 직행이라도 설치물 → 광맥 → 차량 순으로 거부 사유를 돌려주고 인벤 가득은 건너뛴다.
            // (원인을 치울 때마다 재질이 바뀌므로 스냅샷은 호출 직전에 다시 뜬다 — 거부가 지형을 안 바꿨는지만 본다.)
            void ForceRefused(string afterRemoving, string reasonPart)
            {
                var d = SnapshotDensity(); var m = SnapshotMaterial(); int r = world.Revision;
                string reason = EntranceExpander.ForceApply(world, 3, pile.Ctx());
                sb.AppendLine($"        치트 3단계 직행 — {afterRemoving}: \"{reason}\"");
                Assert.IsNotNull(reason, $"치트 ({afterRemoving}): 거부돼야 한다");
                StringAssert.Contains(reasonPart, reason, $"치트 ({afterRemoving})");
                AssertUntouched(d, m, r, 1, $"치트 거부 ({afterRemoving})");
            }
            ForceRefused("원인 4개", "상자");
            pile.RemoveInstall();
            ForceRefused("설치물 치움", "광맥");
            pile.RemoveVein();
            ForceRefused("광맥 치움", "ATV");
            pile.RemoveVehicle();
            string applied = EntranceExpander.ForceApply(world, 3, pile.Ctx());
            sb.AppendLine($"        치트 3단계 직행 — 차량 치움 (인벤 가득은 그대로): {(applied == null ? "적용" : applied)}, 입구 {world.EntranceStage}단계");
            Assert.IsNull(applied, "치트는 인벤 가득을 건너뛴다");
            Assert.AreEqual(3, world.EntranceStage);
            Debug.Log(sb.ToString());
        }

        // ── 9. 광석 정산 ──

        double MaterialMass(VoxelWorld w, BlockType mat)
        {
            long sum = 0;
            var d = w.Field.Density; var m = w.Field.Material;
            for (int n = 0; n < d.Length; n++) if (m[n] == (byte)mat) sum += d[n];
            return sum * (double)DensityScale.Inverse * WorldSettings.SampleVolume;
        }

        /// <summary>문 안과 벽 띠를 걸치는 상자에 구리 재질을 심는다 (밀도는 그대로) — 일부 표본은 통째로, 일부는 일부만 깎인다.</summary>
        void PlantCopper() => TerrainTestHelpers.FillMaterial(world, new Vector3(16.1f, -4.4f, 30.1f), new Vector3(17.9f, -3.1f, 31.9f), BlockType.CopperOre);

        [Test]
        public void 광석_부피는_굴착과_같은_회계로_정산되어_지급_개수와_같다()
        {
            PlantCopper();
            double before = MaterialMass(world, BlockType.CopperOre);

            var inv = new Inventory();
            var ore = new OreCollector();
            var plan = EntranceExpander.Plan(world, 2, Ctx(inv: inv, ore: ore));
            Assert.IsTrue(plan.Ok, plan.Reason);
            Assert.Greater(plan.PredictedOreItems, 0, "안내용 예측");
            int predicted = plan.PredictedOreItems;

            Assert.IsTrue(EntranceExpander.Apply(world, plan, Ctx(inv: inv, ore: ore)));
            double lost = before - MaterialMass(world, BlockType.CopperOre);
            int items = inv.TotalCount(ItemType.CopperOre);
            Debug.Log($"[검증] 입구 2단계 광석 정산: 구리 재질 부피 {before:0.000} → {before - lost:0.000} m³ (깎인 {lost:0.000}), 지급 {items}개, 회계 잔여 {ore.Remainder(BlockType.CopperOre):0.000}, 예측 {predicted}개, plan.RemovedByMaterial {plan.RemovedByMaterial[(int)BlockType.CopperOre]:0.000}");

            Assert.Greater(lost, 1.5, "정산할 광석이 충분히 있어야 시험이 된다");
            Assert.AreEqual(Mathf.FloorToInt((float)lost), items, "광석 1m³ = 아이템 1개 (굴착과 같은 회계)");
            Assert.AreEqual(items, plan.OreItemsGained);
            Assert.AreEqual(items, plan.OreItemsByMaterial[(int)BlockType.CopperOre]);
            Assert.AreEqual(predicted, items, "예측과 실제가 같다");
            Assert.AreEqual(lost - items, ore.Remainder(BlockType.CopperOre), 2e-3, "소수 몫은 회계에 남는다");
            Assert.AreEqual(lost, plan.RemovedByMaterial[(int)BlockType.CopperOre], 2e-3, "계획의 재질별 부피가 실제 깎인 양과 같다");
            Assert.AreEqual(0, inv.TotalCount(ItemType.IronOre));
        }

        [Test]
        public void 인벤이_가득_차면_광석이_있는_확장은_거부하고_치트는_받는_만큼만_받는다()
        {
            PlantCopper();
            var full = new Inventory(slotCount: 1);
            full.Add(ItemType.IronOre, Inventory.StackSize);   // 칸 1개를 철광석으로 채움
            var ore = new OreCollector();
            var before = SnapshotDensity(); var matBefore = SnapshotMaterial(); int rev = world.Revision;

            var plan = EntranceExpander.Plan(world, 2, Ctx(inv: full, ore: ore));
            Debug.Log($"[검증] 인벤 가득: {plan.Refusal} — \"{plan.Reason}\" (막은 광석 {plan.RefusalMaterial})");
            Assert.AreEqual(EntranceRefusal.InventoryFull, plan.Refusal);
            Assert.AreEqual(BlockType.CopperOre, plan.RefusalMaterial);
            Assert.AreEqual(EntranceExpander.InventoryFullReason, plan.Reason);
            Assert.IsFalse(EntranceExpander.TryExpand(world, 2, Ctx(inv: full, ore: ore)).Applied);
            AssertUntouched(before, matBefore, rev, 1, "인벤 가득 거부");
            Assert.AreEqual(0f, ore.Remainder(BlockType.CopperOre), "거부는 회계도 안 건드린다");

            // 광석이 없는 자리면 인벤이 가득이어도 된다 (플레이어 인벤이 가득 찬 채로 입구만 넓히기)
            var clean = TerrainTestHelpers.NewWorld(out var cleanHost);
            try
            {
                // 균질 약한 돌로 깔아 자연 광석 덩어리를 치운다
                TerrainTestHelpers.FillMaterial(clean, new Vector3(14f, -6f, 29f), new Vector3(19.5f, -1f, 34f), BlockType.WeakStone);
                Assert.IsTrue(EntranceExpander.Plan(clean, 2, Ctx(inv: full, ore: new OreCollector())).Ok, "광석이 없으면 인벤이 가득이어도 된다");
            }
            finally { Object.DestroyImmediate(cleanHost); }

            // 치트: 인벤 가득 거부를 건너뛴다. 못 받은 몫은 회계에 남는다
            Assert.IsNull(EntranceExpander.ForceApply(world, 2, Ctx(inv: full, ore: ore)));
            Assert.AreEqual(2, world.EntranceStage);
            Assert.AreEqual(0, full.TotalCount(ItemType.CopperOre));
            Assert.Greater(ore.Remainder(BlockType.CopperOre), 1f, "받지 못한 광석 몫은 회계에 남는다 (사라지지 않는다)");
        }

        // ── 10. 성능 (구매 한 번의 일회성 비용) ──

        [Test]
        public void 계획과_적용과_재메쉬의_일회성_비용을_잰다()
        {
            var sb = new StringBuilder("[검증] 입구 확장 일회성 비용 (EditMode, 청크 재메쉬 포함)" + Environment.NewLine);
            var plan = new EntrancePlan();
            var watch = new Stopwatch();
            foreach (int stage in new[] { 2, 3 })
            {
                // 워밍업 후 계획 20회 평균
                EntranceExpander.Plan(world, stage, default, plan);
                watch.Restart();
                for (int r = 0; r < 20; r++) EntranceExpander.Plan(world, stage, Ctx(new StubInstalls(), new Inventory(), new OreCollector()), plan);
                double planMs = watch.Elapsed.TotalMilliseconds / 20.0;
                Assert.IsTrue(plan.Ok, plan.Reason);

                int changes = plan.ChangeCount;
                watch.Restart();
                Assert.IsTrue(EntranceExpander.Apply(world, plan, Ctx(new StubInstalls(), new Inventory(), new OreCollector())));
                double applyMs = watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                int rebuilt = world.FlushDirtyChunks();
                double flushMs = watch.Elapsed.TotalMilliseconds;
                sb.AppendLine($"        {stage}단계: 바뀐 표본 {changes:N0}개, 계획 평균 {planMs:0.000} ms, 쓰기+Dirty 표시 {applyMs:0.000} ms, 재메쉬 {rebuilt}청크 {flushMs:0.0} ms (메쉬 {world.LastFlushMeshMs:0.0} / 업로드 {world.LastFlushUploadMs:0.0} / 콜라이더 {world.LastFlushColliderMs:0.0})");
                Assert.Less(planMs, 16.7, $"{stage}단계 계획이 한 프레임을 넘는다");
            }
            Debug.Log(sb.ToString());
        }

        // ── 11. 세이브 (v16) ──

        [Test]
        public void 세이브_파일에_입구_단계가_실리고_json을_왕복한다()
        {
            Assert.AreEqual(1, SaveSystem.Capture(world, null, null, null, null, null, null, out _).entranceStage, "확장 전 1단계");

            Expand(world, 2);
            var file = SaveSystem.Capture(world, null, null, null, null, null, null, out _);
            Assert.AreEqual(2, file.entranceStage);
            string json = JsonUtility.ToJson(file, prettyPrint: true);
            StringAssert.Contains("\"entranceStage\": 2", json);
            Assert.AreEqual(2, JsonUtility.FromJson<SaveFile>(json).entranceStage);

            Expand(world, 3);
            Assert.AreEqual(3, SaveSystem.Capture(world, null, null, null, null, null, null, out _).entranceStage);

            // 단계가 달라도 처음 상태 지문은 같다
            var f1 = SaveSystem.Capture(TerrainTestHelpers.NewWorld(out var h1), null, null, null, null, null, null, out _);
            Object.DestroyImmediate(h1);
            var f3 = SaveSystem.Capture(world, null, null, null, null, null, null, out _);
            Assert.AreEqual(f1.terrainFingerprint, f3.terrainFingerprint, "확장은 처음 상태 지문을 안 바꾼다");
            Assert.AreEqual(1, f1.entranceStage);
            Assert.AreEqual(3, f3.entranceStage);
        }

        [Test]
        public void 불러오기는_단계_정수만_세우고_다시_파지_않는다_평탄화로_채운_바닥이_살아남는다()
        {
            Expand(world, 2);

            // 문 안 바닥을 평탄화 도구로 1m 올려 채운다 (확장 뒤의 일반 편집)
            var cell = new Vector3Int(16, -4, 31);
            var flatten = TerrainFlattener.TryFlatten(world, cell, new FlattenContext { Tier = PickaxeTier.Wood, HasPickaxe = true });
            Assert.IsTrue(flatten.Ok && flatten.Applied, $"문 안 바닥을 못 채웠다: {flatten.Reason}");
            Assert.Greater(flatten.FilledSamples, 0);
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(world.Field, cell), "채운 칸은 설치할 수 있다");
            var saved = SnapshotDensity(); var savedMat = SnapshotMaterial();

            var save = SaveSystem.Save(world, null, null, null, null, null, null, tempPath);
            Assert.IsTrue(save.Ok, save.Message);

            // 저장 뒤에 3단계를 사 버려서 불러오기가 되돌려야 한다
            Expand(world, 3);
            Assert.AreEqual(3, world.EntranceStage);

            var load = SaveSystem.Load(world, null, null, null, null, null, null, tempPath);
            Assert.IsTrue(load.Ok, load.Message);
            Debug.Log($"[검증] 입구 2단계 + 평탄화 바닥 저장 → 3단계 구매 → 불러오기: 입구 {world.EntranceStage}단계 (보고 {load.RestoredEntranceStage}), 되돌린 표본 {load.RestoredSamples:N0}개, 재질 표본 {load.RestoredMaterialSamples:N0}개");

            Assert.AreEqual(2, world.EntranceStage, "저장한 단계로 돌아온다");
            Assert.AreEqual(2, load.RestoredEntranceStage);
            Assert.IsTrue(saved.SequenceEqual(world.Field.Density), "불러온 밀도가 저장 때와 다르다 — 다시 팠으면 채운 바닥이 깎였을 것이다");
            Assert.IsTrue(savedMat.SequenceEqual(world.Field.Material), "재질이 다르다");
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(world.Field, cell), "평탄화로 채운 바닥이 불러온 뒤에도 살아 있다");

            // 불러온 월드에서 이어서 3단계를 살 수 있다
            Assert.IsTrue(EntranceExpander.Plan(world, 3, default).Ok);
            Assert.AreEqual(EntranceRefusal.AlreadyBuilt, EntranceExpander.Plan(world, 2, default).Refusal);
        }

        [Test]
        public void 확장_전에_저장한_파일을_확장_뒤에_불러오면_1단계_처음_상태로_돌아온다()
        {
            var save = SaveSystem.Save(world, null, null, null, null, null, null, tempPath);
            Assert.IsTrue(save.Ok, save.Message);

            Expand(world, 2); Expand(world, 3);
            var load = SaveSystem.Load(world, null, null, null, null, null, null, tempPath);
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(1, world.EntranceStage);
            Assert.AreEqual(0, VoxelDelta.Encode(world).ChangedSamples, "확장이 델타에 남아 있지 않다");
        }

        [Test]
        public void 입구_단계가_범위_밖인_파일은_월드를_건드리기_전에_손상으로_거부한다()
        {
            Expand(world, 2);
            int revision = world.Revision;
            var density = SnapshotDensity(); var material = SnapshotMaterial();
            var file = SaveSystem.Capture(world, null, null, null, null, null, null, out _);

            foreach (int bad in new[] { 0, 4, -1, 99 })
            {
                file.entranceStage = bad;
                File.WriteAllText(tempPath, JsonUtility.ToJson(file, prettyPrint: true));
                LogAssert.Expect(LogType.Error, new Regex("입구 확장 단계가 손상됐다"));
                var report = SaveSystem.Load(world, null, null, null, null, null, null, tempPath);
                Debug.Log($"[검증] 입구 단계 {bad} 파일 불러오기 → {report.Status}: \"{report.Message}\"");
                Assert.AreEqual(LoadStatus.Corrupt, report.Status, $"단계 {bad}");
                StringAssert.Contains("입구 확장 단계", report.Message);
                AssertUntouched(density, material, revision, 2, $"손상된 입구 단계 {bad}");
            }
        }

        [Test]
        public void 버전_15_파일은_거부한다_16이_지금_버전이다()
        {
            Assert.GreaterOrEqual(SaveFormat.CurrentVersion, SaveVersion.EntranceStage);
            var file = SaveSystem.Capture(world, null, null, null, null, null, null, out _);
            file.version = 15;
            File.WriteAllText(tempPath, JsonUtility.ToJson(file, prettyPrint: true));

            var read = SaveSystem.Read(out var loaded, tempPath);
            Assert.AreEqual(LoadStatus.VersionMismatch, read.Status);
            Assert.AreEqual(15, read.FileVersion);
            Assert.IsNull(loaded);
            StringAssert.Contains("15", read.Message); StringAssert.Contains(SaveVersion.Expected.ToString(), read.Message);

            int revision = world.Revision;
            var load = SaveSystem.Load(world, null, null, null, null, null, null, tempPath);
            Assert.AreEqual(LoadStatus.VersionMismatch, load.Status);
            Assert.AreEqual(revision, world.Revision, "거부했는데 월드가 다시 생성됐다");
        }
    }
}
