using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using ProjectMine.Save;
using ProjectMine.Voxel;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ProjectMine.Tests
{
    /// <summary>
    /// B-2 세이브 v15: 재질 변화분(materialDelta)과 치트 광맥 원점 표. 밀도 델타 쪽 검증은 SaveTests 가 그대로 맡는다.
    ///
    /// 핵심 계약 (SPEC 10장):
    ///  - 재질 구간은 밀도 구간과 **독립**이다 (재질만 / 밀도만 / 둘 다 바뀐 표본이 각자 자기 구간에 실린다).
    ///  - 처음 상태 재질 스냅샷은 델타를 얹기 **전**에 찍는다 — 불러온 뒤 다시 저장해도 같은 바이트다.
    ///  - 해독은 월드를 건드리기 전에 전수 검사한다 (범위 밖 재질·인덱스 중복/역순·청크 좌표·남은 바이트 …).
    ///  - 같은 상태는 항상 같은 바이트다.
    /// </summary>
    public class SaveMaterialTests
    {
        GameObject host;
        VoxelWorld world;
        string tempPath;

        [SetUp]
        public void Setup()
        {
            world = TerrainTestHelpers.NewWorld(out host);
            tempPath = Path.Combine(Path.GetTempPath(), $"projectmine-savemat-test-{UnityEngine.Random.Range(100000, 999999)}.json");
        }

        [TearDown]
        public void TearDown()
        {
            if (host != null) Object.DestroyImmediate(host);
            if (tempPath != null && File.Exists(tempPath)) File.Delete(tempPath);
        }

        // ── 무대 도우미 ───────────────────────────────────────────────

        /// <summary>
        /// 평탄화로 다듬은 바닥을 흉내 낸다 (직접 표본 쓰기 — 평탄화 도구 본체는 다른 슬라이스의 일이다).
        /// 가로 w x 세로 d 칸(x0,z0 시작)에서 지지 칸(y-1)부터 칸 위 두 칸(y+1)까지를 비운 뒤, 바닥 칸 y 의 지지 칸을 채운다:
        /// 지지 칸 아랫층(B1) Full, 윗층(B0) 0.75, 칸 아래층(L0) = Full - B0(= 0.25, 등치면이 정확히 y), 그 위는 전부 0.
        /// 채움 재질이 null 이면 그 표본 층 깊이의 모암(지층 재질), 아니면 fill.
        /// </summary>
        public static void Room(VoxelWorld w, int x0, int z0, int width, int depth, int y, BlockType? fill)
        {
            var f = w.Field;
            int i0 = x0 * WorldSettings.SamplesPerMeter, i1 = (x0 + width) * WorldSettings.SamplesPerMeter - 1;
            int k0 = z0 * WorldSettings.SamplesPerMeter, k1 = (z0 + depth) * WorldSettings.SamplesPerMeter - 1;
            int jFloor = (y - WorldSettings.MinY) * WorldSettings.SamplesPerMeter;   // 칸 아래층 L0

            for (int k = k0; k <= k1; k++)
            for (int j = jFloor - 2; j <= jFloor + 3; j++)
            for (int i = i0; i <= i1; i++)
                f.Density[DensityField.Index(i, j, k)] = 0;

            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
            {
                int b1 = DensityField.Index(i, jFloor - 2, k);
                int b0 = DensityField.Index(i, jFloor - 1, k);
                f.Density[b1] = DensityScale.Full;
                f.Density[b0] = 24576;   // 0.75
                f.Material[b1] = FillMaterial(fill, jFloor - 2);
                f.Material[b0] = FillMaterial(fill, jFloor - 1);
                f.Density[DensityField.Index(i, jFloor, k)] = (ushort)(DensityScale.Full - 24576);   // 0.25
            }
            w.MarkDirtyRange(i0, jFloor - 2, k0, i1, jFloor + 3, k1);
        }

        /// <summary>지표에 윗줄이 닿는 자리(y=-3)를 훑어 자연 광맥을 피해 처음 놓이는 곳에 치트 광맥을 놓는다 (F9 와 같은 높이). 원점을 돌려준다.</summary>
        static Vector3Int PlaceAnyVein(VoxelWorld w, BlockType type)
        {
            for (int z = 4; z <= 58; z += 6)
            for (int x = 20; x <= 58; x += 6)
            {
                var origin = new Vector3Int(x, -3, z);
                if (w.PlaceVein(origin, type)) return origin;
            }
            Assert.Fail("치트 광맥을 놓을 자리를 못 찾았다");
            return default;
        }

        static byte FillMaterial(BlockType? fill, int j) =>
            fill.HasValue ? (byte)fill.Value : (byte)WorldSettings.BlockAtDepth(TerrainGenerator.DepthOfLayer(j));

        static bool SameMaterial(VoxelWorld a, VoxelWorld b, out string firstMismatch)
        {
            for (int n = 0; n < a.Field.Material.Length; n++)
            {
                if (a.Field.Material[n] == b.Field.Material[n]) continue;
                int j = n / (DensityField.SX * DensityField.SZ);
                int k = n / DensityField.SX % DensityField.SZ;
                int i = n % DensityField.SX;
                firstMismatch = $"표본 ({i},{j},{k}): {(BlockType)a.Field.Material[n]} != {(BlockType)b.Field.Material[n]}";
                return false;
            }
            firstMismatch = "";
            return true;
        }

        /// <summary>같은 시드로 새로 만든 월드에 인코딩된 델타(밀도+재질)만 얹는다 — 불러오기와 같은 경로(Generate 콜백).</summary>
        static VoxelWorld FreshWithDelta(VoxelDelta.EncodeResult delta, out GameObject freshHost)
        {
            var fresh = TerrainTestHelpers.NewWorld(out freshHost);
            var decoded = VoxelDelta.Decode(delta.Bytes, delta.MaterialBytes);
            fresh.Generate(w => VoxelDelta.Apply(decoded, w));
            return fresh;
        }

        static string Kb(int bytes) => bytes.ToString("N0");

        /// <summary>전환 전 Encode 의 밀도 비교 루프(표본마다 비교, 쓰기 제외)를 그대로 재현한 측정용 기준. 바뀐 표본 수를 돌려준다.</summary>
        static int LegacyDensityOnlyScan(VoxelWorld w)
        {
            var field = w.Field;
            var pristine = w.PristineDensity;
            var changes = new System.Collections.Generic.List<(ushort index, ushort density)>(256);
            int total = 0;
            for (int cy = 0; cy < WorldSettings.ChunksY; cy++)
            for (int cz = 0; cz < WorldSettings.ChunksZ; cz++)
            for (int cx = 0; cx < WorldSettings.ChunksX; cx++)
            {
                changes.Clear();
                int i0 = cx * Chunk.Size, j0 = cy * Chunk.Size, k0 = cz * Chunk.Size;
                for (int ly = 0; ly < Chunk.Size; ly++)
                for (int lz = 0; lz < Chunk.Size; lz++)
                {
                    int row = DensityField.Index(i0, j0 + ly, k0 + lz);
                    for (int lx = 0; lx < Chunk.Size; lx++)
                    {
                        ushort actual = field.Density[row + lx];
                        if (actual == pristine[row + lx]) continue;
                        changes.Add(((ushort)((ly * Chunk.Size + lz) * Chunk.Size + lx), actual));
                    }
                }
                total += changes.Count;
            }
            return total;
        }

        // ── 델타: 재질 구간 ──────────────────────────────────────────

        [Test]
        public void 재질을_안_건드린_월드는_재질_델타가_비어있고_파일에도_빈_문자열이다()
        {
            var delta = VoxelDelta.Encode(world);
            Assert.AreEqual(0, delta.ChangedMaterialSamples);
            Assert.AreEqual(0, delta.ChangedMaterialChunks);
            Assert.AreEqual(0, delta.MaterialRawBytes);
            Assert.AreEqual(0, delta.MaterialBytes.Length, "안 건드린 재질은 구간 자체가 없어야 한다 (안 판 세이브가 안 커진다)");

            var file = SaveSystem.Capture(world, null, null, null, null, null, null, out _);
            Assert.AreEqual("", file.materialDelta);
            Assert.AreEqual(0, file.veinOverrides.Length);
            Assert.AreEqual(0, file.statChangedMaterialSamples);

            // 굴착(밀도만)도 재질 구간을 만들지 않는다 — 깎기는 재질을 안 건드린다.
            SaveTests.CarveTestPattern(world);
            var dug = VoxelDelta.Encode(world);
            Assert.Greater(dug.ChangedSamples, 0);
            Assert.AreEqual(0, dug.ChangedMaterialSamples, "굴착이 재질 델타를 만들었다");
            Assert.AreEqual(0, dug.MaterialBytes.Length);
        }

        [Test]
        public void 재질만_바뀐_표본은_재질_구간에만_실리고_왕복한다()
        {
            var min = new Vector3(30.2f, -9.7f, 30.2f);
            var max = new Vector3(36.7f, -5.2f, 36.7f);
            int expected = 0;
            TerrainTestHelpers.ForEachSample(min, max, (n, i, j, k) =>
            {
                if (world.Field.Material[n] != (byte)BlockType.Quartzite) expected++;
            });
            TerrainTestHelpers.FillMaterial(world, min, max, BlockType.Quartzite);

            var delta = VoxelDelta.Encode(world);
            Debug.Log($"[검증] 재질만 바꾼 상자: 밀도 델타 {delta.ChangedSamples}표본, 재질 델타 {delta.ChangedMaterialSamples}표본 / 청크 {delta.ChangedMaterialChunks}개, " +
                      $"압축 전 {delta.MaterialRawBytes}B → 압축 후 {delta.MaterialBytes.Length}B");
            Assert.AreEqual(0, delta.ChangedSamples, "재질만 바꿨는데 밀도 델타가 생겼다");
            Assert.AreEqual(expected, delta.ChangedMaterialSamples, "처음 상태와 재질이 다른 표본 수가 다르다");
            Assert.Greater(delta.ChangedMaterialChunks, 0);

            var fresh = FreshWithDelta(delta, out var freshHost);
            try
            {
                Assert.IsTrue(SameMaterial(world, fresh, out string first), $"재질이 복원되지 않았다: {first}");
                Assert.IsTrue(TerrainTestHelpers.SameDensity(world, fresh, out string d), $"재질만 바꿨는데 밀도가 달라졌다: {d}");
            }
            finally { Object.DestroyImmediate(freshHost); }
        }

        [Test]
        public void 평탄화_흉내로_밀도와_재질이_같이_바뀐_월드가_왕복하고_복원된_바닥이_설치_판정을_넘는다()
        {
            // 처음 상태와 다른 재질(규암)로 바닥을 채운다 — 지층 재질로 채우면 재질 레코드가 거의 안 생기므로 일부러 어긋나게 한다.
            Room(world, x0: 30, z0: 30, width: 4, depth: 4, y: -8, fill: BlockType.Quartzite);
            world.FlushDirtyChunks();

            var delta = VoxelDelta.Encode(world);
            Debug.Log($"[검증] 평탄화 흉내 4x4칸: 밀도 델타 {delta.ChangedSamples}표본 / {delta.ChangedChunks}청크, 재질 델타 {delta.ChangedMaterialSamples}표본 / {delta.ChangedMaterialChunks}청크");
            Assert.Greater(delta.ChangedSamples, 0, "무대가 밀도를 안 바꿨다");
            Assert.Greater(delta.ChangedMaterialSamples, 0, "무대가 재질을 안 바꿨다 — 이 테스트가 재질 채널을 못 시험한다");

            var fresh = FreshWithDelta(delta, out var freshHost);
            try
            {
                Assert.IsTrue(TerrainTestHelpers.SameDensity(world, fresh, out string d), $"밀도: {d}");
                Assert.IsTrue(SameMaterial(world, fresh, out string m), $"재질: {m}");

                for (int z = 30; z < 34; z++)
                for (int x = 30; x < 34; x++)
                {
                    var cell = new Vector3Int(x, -8, z);
                    Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(fresh.Field, cell, out float dev),
                                    $"복원된 바닥 {cell} 이 설치 판정을 못 넘는다 (어긋남 {dev:0.0000}m)");
                    Assert.AreEqual(4, PlacementGround.CountSupportMaterial(fresh.Field, cell, BlockType.Quartzite), $"{cell} 지지 칸 재질이 복원되지 않았다");
                }

                // 재질 구간을 빼고 얹으면 재질이 처음 상태로 돌아간다 — 재질 채널이 실제로 일을 한다는 증거.
                var densityOnly = TerrainTestHelpers.NewWorld(out var densityOnlyHost);
                try
                {
                    var onlyDensity = VoxelDelta.Decode(delta.Bytes);
                    densityOnly.Generate(w => VoxelDelta.Apply(onlyDensity, w));
                    Assert.IsFalse(SameMaterial(world, densityOnly, out _), "재질 구간 없이도 재질이 같다 — 이 무대는 재질 채널을 시험하지 못한다");
                }
                finally { Object.DestroyImmediate(densityOnlyHost); }
            }
            finally { Object.DestroyImmediate(freshHost); }
        }

        [Test]
        public void 깎은_광석_자리를_모암으로_메워도_저장하면_광석이_되살아나지_않는다()
        {
            // 평탄화가 광석 재질을 깎고 그 자리를 다시 채우는 경우. 깎기는 밀도만 0 으로 만들고 재질(광석)은 남기므로,
            // 채움이 재질을 안 쓰면 불러온 뒤 그 자리가 광석으로 되돌아가 다시 깎을 때 광석이 또 나온다 (복사 버그).
            int ore = -1;
            for (int n = 0; n < world.Field.Material.Length && ore < 0; n++)
                if (world.Field.Density[n] == DensityScale.Full && ((BlockType)world.Field.Material[n] == BlockType.CopperOre
                                                                   || (BlockType)world.Field.Material[n] == BlockType.IronOre))
                    ore = n;
            Assert.GreaterOrEqual(ore, 0, "광석 표본이 없다");

            int j = ore / (DensityField.SX * DensityField.SZ);
            byte stratum = (byte)WorldSettings.BlockAtDepth(TerrainGenerator.DepthOfLayer(j));
            byte pristineMaterial = world.PristineMaterial[ore];
            Assert.AreNotEqual(stratum, pristineMaterial, "광석 표본의 처음 재질이 모암과 같다");

            world.Field.Density[ore] = 0;                              // 깎았다 (재질은 광석 그대로)
            Assert.AreEqual(pristineMaterial, world.Field.Material[ore], "깎기는 재질을 안 건드린다");
            world.Field.Density[ore] = DensityScale.Full;              // 모암으로 다시 채웠다
            world.Field.Material[ore] = stratum;

            var delta = VoxelDelta.Encode(world);
            Assert.AreEqual(0, delta.ChangedSamples, "깎았다 채웠으니 밀도는 처음과 같다");
            Assert.AreEqual(1, delta.ChangedMaterialSamples, "광석 → 모암 재질 변화 한 표본이 실려야 한다");

            var fresh = FreshWithDelta(delta, out var freshHost);
            try
            {
                Assert.AreEqual(stratum, fresh.Field.Material[ore], "불러온 뒤 메운 자리의 재질이 모암이 아니다");
                Assert.AreNotEqual(pristineMaterial, fresh.Field.Material[ore], "광석 재질이 되살아났다 (복사 버그)");
            }
            finally { Object.DestroyImmediate(freshHost); }

            // 재질 구간이 없던 v14 방식이면 광석이 돌아온다 — 이 채널이 필요한 이유.
            var v14 = TerrainTestHelpers.NewWorld(out var v14Host);
            try
            {
                var onlyDensity = VoxelDelta.Decode(delta.Bytes);
                v14.Generate(w => VoxelDelta.Apply(onlyDensity, w));
                Assert.AreEqual(pristineMaterial, v14.Field.Material[ore], "재질 구간 없이 얹었는데 광석이 아니다");
            }
            finally { Object.DestroyImmediate(v14Host); }
        }

        [Test]
        public void 저장하고_다른_월드에_불러온_뒤_다시_인코딩하면_밀도와_재질이_바이트까지_같다()
        {
            // 처음 상태 스냅샷을 델타를 얹기 전에 찍는지(afterData 앞) 시험한다. 뒤에 찍으면 불러온 월드의 스냅샷이 이미 델타를 품어
            // 다시 저장할 때 변화가 전부 사라진다.
            SaveTests.CarveTestPattern(world);
            Room(world, x0: 20, z0: 40, width: 3, depth: 3, y: -6, fill: BlockType.Quartzite);
            PlaceAnyVein(world, BlockType.GoldVein);
            world.FlushDirtyChunks();

            var before = VoxelDelta.Encode(world);
            Assert.Greater(before.ChangedSamples, 0);
            Assert.Greater(before.ChangedMaterialSamples, 0);
            var save = SaveSystem.Save(world, null, null, null, null, null, null, tempPath);
            Assert.IsTrue(save.Ok, save.Message);

            var other = TerrainTestHelpers.NewWorld(out var otherHost);
            try
            {
                var load = SaveSystem.Load(other, null, null, null, null, null, null, tempPath);
                Assert.IsTrue(load.Ok, load.Message);
                Assert.AreEqual(before.ChangedSamples, load.RestoredSamples);
                Assert.AreEqual(before.ChangedMaterialSamples, load.RestoredMaterialSamples);
                Assert.AreEqual(1, load.RestoredVeinOverrides);

                var after = VoxelDelta.Encode(other);
                CollectionAssert.AreEqual(before.Bytes, after.Bytes, "불러온 뒤 다시 인코딩한 밀도 구간이 다르다");
                CollectionAssert.AreEqual(before.MaterialBytes, after.MaterialBytes, "불러온 뒤 다시 인코딩한 재질 구간이 다르다 (스냅샷을 콜백 뒤에 찍었다?)");
                Assert.IsTrue(TerrainTestHelpers.SameDensity(world, other, out string d), d);
                Assert.IsTrue(SameMaterial(world, other, out string m), m);
                Assert.AreEqual(world.VeinOverrideCount, other.VeinOverrideCount);

                // 같은 월드에 다시 불러와도 같다 (저장 뒤에 더 바꿔 둔 상태에서).
                TerrainTestHelpers.FillMaterial(other, new Vector3(5f, -12f, 5f), new Vector3(9f, -10f, 9f), BlockType.BedrockBottom);
                var reload = SaveSystem.Load(other, null, null, null, null, null, null, tempPath);
                Assert.IsTrue(reload.Ok, reload.Message);
                CollectionAssert.AreEqual(before.MaterialBytes, VoxelDelta.Encode(other).MaterialBytes, "같은 월드에 다시 불러온 재질이 저장 시점과 다르다");
            }
            finally { Object.DestroyImmediate(otherHost); }
        }

        [Test]
        public void 같은_상태는_만든_순서와_상관없이_같은_바이트로_저장된다()
        {
            // 표본 쓰기 순서만 다른 두 월드(서로 다른 표본이라 최종 상태는 같다)가 밀도·재질 구간 모두 같은 바이트여야 한다.
            var rng = new System.Random(77);
            var writes = new (int n, ushort density, byte material)[600];
            var used = new System.Collections.Generic.HashSet<int>();
            for (int s = 0; s < writes.Length; s++)
            {
                int n;
                do { n = rng.Next(0, WorldSettings.TotalSamples); } while (!used.Add(n));
                writes[s] = (n, (ushort)rng.Next(0, DensityScale.Full + 1), (byte)rng.Next(0, VoxelDelta.MaxMaterial + 1));
            }

            var other = TerrainTestHelpers.NewWorld(out var otherHost);
            try
            {
                foreach (var w in writes) { world.Field.Density[w.n] = w.density; world.Field.Material[w.n] = w.material; }
                foreach (var w in writes.Reverse()) { other.Field.Density[w.n] = w.density; other.Field.Material[w.n] = w.material; }

                var a = VoxelDelta.Encode(world);
                var b = VoxelDelta.Encode(other);
                var again = VoxelDelta.Encode(world);
                CollectionAssert.AreEqual(a.Bytes, b.Bytes, "밀도 구간이 쓰기 순서에 따라 다르다");
                CollectionAssert.AreEqual(a.MaterialBytes, b.MaterialBytes, "재질 구간이 쓰기 순서에 따라 다르다");
                CollectionAssert.AreEqual(a.MaterialBytes, again.MaterialBytes, "같은 상태를 두 번 인코딩했더니 재질 구간이 다르다");
                Debug.Log($"[검증] 무작위 {writes.Length}표본 쓰기 → 밀도 {a.ChangedSamples} / 재질 {a.ChangedMaterialSamples}표본, 두 월드의 바이트 일치");
                Assert.Greater(a.ChangedMaterialSamples, 0);
            }
            finally { Object.DestroyImmediate(otherHost); }
        }

        [Test]
        public void Encode_는_배열_양끝과_단어_행_청크_경계의_한_표본_변화도_놓치지_않는다()
        {
            // Encode 는 두 배열을 ulong 단위(밀도 4표본·재질 8표본)로 먼저 훑어 다른 행만 표본 단위로 다시 본다.
            // 단어·행·청크 경계와 배열 맨 처음/맨 끝에서 한 표본만 달라도 잡혀야 한다.
            int last = world.Field.Density.Length - 1;
            int[] spots =
            {
                0, 1, 3, 4, 7, 8, 15, 16, 127, 128, 129,                       // 단어(4/8)·청크(16)·행(128) 경계
                DensityField.Index(0, 0, 1), DensityField.Index(127, 0, 0), DensityField.Index(127, 0, 127),
                DensityField.Index(0, 1, 0), DensityField.Index(0, 127, 0), DensityField.Index(127, 127, 127),
                last - 1, last,
            };

            foreach (var n in spots)
            {
                world.Field.Density[n] = (ushort)(world.PristineDensity[n] == 0 ? 1234 : 0);   // 처음과 반드시 다른 값
                world.Field.Material[n] = (byte)((world.PristineMaterial[n] + 1) % (VoxelDelta.MaxMaterial + 1));
            }

            var delta = VoxelDelta.Encode(world);
            int distinct = spots.Distinct().Count();   // 몇 자리는 모서리 인덱스와 겹친다
            Assert.AreEqual(distinct, delta.ChangedSamples, "밀도가 한 표본씩 달라진 자리를 놓쳤다");
            Assert.AreEqual(distinct, delta.ChangedMaterialSamples, "재질이 한 표본씩 달라진 자리를 놓쳤다");
            Assert.AreEqual(LegacyDensityOnlyScan(world), delta.ChangedSamples, "표본마다 비교한 개수와 다르다");

            var fresh = FreshWithDelta(delta, out var freshHost);
            try
            {
                Assert.IsTrue(TerrainTestHelpers.SameDensity(world, fresh, out string d), d);
                Assert.IsTrue(SameMaterial(world, fresh, out string m), m);
            }
            finally { Object.DestroyImmediate(freshHost); }
        }

        // ── 해독 검증 ────────────────────────────────────────────────

        static byte[] RawMaterialBytes(params (byte cx, byte cy, byte cz, ushort[] index, byte[] material)[] chunks)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(chunks.Length);
            foreach (var c in chunks)
            {
                w.Write(c.cx); w.Write(c.cy); w.Write(c.cz);
                w.Write((ushort)c.index.Length);
                for (int i = 0; i < c.index.Length; i++) { w.Write(c.index[i]); w.Write(c.material[i]); }
            }
            w.Flush();
            return ms.ToArray();
        }

        static byte[] RawMaterial(byte cx, byte cy, byte cz, ushort[] index, byte[] material) =>
            VoxelDelta.Compress(RawMaterialBytes((cx, cy, cz, index, material)));

        [Test]
        public void 범위를_벗어난_재질_구간은_해독에서_걸러지고_경계값은_받아들인다()
        {
            byte max = VoxelDelta.MaxMaterial;
            Assert.AreEqual((byte)BlockType.BedrockBottom, max, "재질 상한이 BlockType 의 최대 서수가 아니다");

            Assert.DoesNotThrow(() => VoxelDelta.Decode(null, RawMaterial(7, 7, 7, new ushort[] { 0, 4095 }, new byte[] { 0, max })), "경계값은 받아들인다");
            var ok = VoxelDelta.Decode(null, RawMaterial(1, 2, 3, new ushort[] { 5, 9 }, new byte[] { 3, 4 }));
            Assert.AreEqual(2, ok.TotalMaterialSamples);
            Assert.AreEqual(0, ok.TotalSamples, "재질 구간이 밀도 표본 수에 섞였다");

            void Throws(string why, byte[] material) =>
                Assert.Throws<InvalidDataException>(() => VoxelDelta.Decode(null, material), why);

            Throws("청크 좌표 8", RawMaterial(8, 0, 0, new ushort[] { 0 }, new byte[] { 1 }));
            Throws("청크 안 인덱스 4096", RawMaterial(0, 0, 0, new ushort[] { 4096 }, new byte[] { 1 }));
            Throws("재질 상한+1", RawMaterial(0, 0, 0, new ushort[] { 0 }, new byte[] { (byte)(max + 1) }));
            Throws("재질 255", RawMaterial(0, 0, 0, new ushort[] { 0 }, new byte[] { 255 }));
            Throws("인덱스 중복", RawMaterial(0, 0, 0, new ushort[] { 5, 5 }, new byte[] { 1, 2 }));
            Throws("인덱스 역순", RawMaterial(0, 0, 0, new ushort[] { 9, 3 }, new byte[] { 1, 2 }));
            Throws("표본 0개 청크", VoxelDelta.Compress(RawMaterialBytes((0, 0, 0, new ushort[0], new byte[0]))));
            Throws("같은 청크 두 번", VoxelDelta.Compress(RawMaterialBytes(
                ((byte)1, (byte)1, (byte)1, new ushort[] { 1 }, new byte[] { 1 }),
                ((byte)1, (byte)1, (byte)1, new ushort[] { 2 }, new byte[] { 1 }))));
            Throws("끝에 남는 바이트", VoxelDelta.Compress(RawMaterialBytes((0, 0, 0, new ushort[] { 1 }, new byte[] { 1 })).Concat(new byte[] { 0xFF }).ToArray()));
            Throws("잘린 데이터", VoxelDelta.Compress(RawMaterialBytes((0, 0, 0, new ushort[] { 1, 2 }, new byte[] { 1, 2 })).Take(10).ToArray()));
            Throws("GZip 이 아니다", new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
            Throws("청크 수 513", VoxelDelta.Compress(BitConverter.GetBytes(513)));

            // 오류 메시지가 구간을 알려 준다 (밀도 구간 예외와 구별).
            var e = Assert.Throws<InvalidDataException>(() => VoxelDelta.Decode(null, RawMaterial(0, 0, 0, new ushort[] { 0 }, new byte[] { 99 })));
            StringAssert.StartsWith("재질 구간:", e.Message);

            // 밀도 구간이 멀쩡해도 재질 구간이 깨졌으면 전체가 실패한다.
            var good = VoxelDelta.Encode(world);
            Assert.Throws<InvalidDataException>(() => VoxelDelta.Decode(good.Bytes, RawMaterial(0, 0, 0, new ushort[] { 0 }, new byte[] { 99 })));
        }

        [Test]
        public void 손상된_재질_구간은_월드를_건드리기_전에_거부한다()
        {
            SaveTests.CarveTestPattern(world);
            Room(world, x0: 20, z0: 40, width: 2, depth: 2, y: -6, fill: BlockType.Quartzite);
            world.FlushDirtyChunks();
            int revisionBefore = world.Revision;
            var densityBefore = (ushort[])world.Field.Density.Clone();
            var materialBefore = (byte[])world.Field.Material.Clone();

            var file = SaveSystem.Capture(world, null, null, null, null, null, null, out _);
            Assert.IsNotEmpty(file.materialDelta, "무대가 재질 델타를 안 만들었다");
            file.materialDelta = Convert.ToBase64String(RawMaterial(0, 0, 0, new ushort[] { 0 }, new byte[] { (byte)(VoxelDelta.MaxMaterial + 1) }));   // 범위 밖 재질
            File.WriteAllText(tempPath, JsonUtility.ToJson(file, prettyPrint: true));

            LogAssert.Expect(LogType.Error, new Regex("지형 델타가 손상됐다"));
            var report = SaveSystem.Load(world, null, null, null, null, null, null, tempPath);
            Debug.Log($"[검증] 범위 밖 재질 값이 든 파일 불러오기 → {report.Status}: \"{report.Message}\"");

            Assert.AreEqual(LoadStatus.Corrupt, report.Status);
            StringAssert.Contains("재질 구간", report.Message);
            Assert.AreEqual(revisionBefore, world.Revision, "손상된 재질 구간을 발견했는데 월드가 이미 다시 생성됐다 (Generate 가 먼저 불렸다)");
            Assert.IsTrue(densityBefore.SequenceEqual(world.Field.Density), "밀도가 바뀌었다");
            Assert.IsTrue(materialBefore.SequenceEqual(world.Field.Material), "재질이 바뀌었다");

            // base64 가 아닌 재질 문자열도 같은 길로 거부된다.
            file.materialDelta = "이건 base64 가 아니다!!";
            File.WriteAllText(tempPath, JsonUtility.ToJson(file, prettyPrint: true));
            LogAssert.Expect(LogType.Error, new Regex("지형 델타가 손상됐다"));
            var bad64 = SaveSystem.Load(world, null, null, null, null, null, null, tempPath);
            Assert.AreEqual(LoadStatus.Corrupt, bad64.Status);
            Assert.AreEqual(revisionBefore, world.Revision);
        }

        // ── 버전 · 지문 ──────────────────────────────────────────────

        [Test]
        public void 현재_세이브_버전은_19이고_16_이하_파일은_거부한다()
        {
            Assert.AreEqual(SaveVersion.VehicleFirstPerson, SaveFormat.CurrentVersion, "차종별 운전석 시점은 v19");
            Assert.AreEqual("save01-density.json", SaveFormat.FileName);

            var file = SaveSystem.Capture(world, null, null, null, null, null, null, out _);
            Assert.AreEqual(19, file.version);
            string json = JsonUtility.ToJson(file, prettyPrint: true);
            StringAssert.Contains("\"materialDelta\"", json);
            StringAssert.Contains("\"veinOverrides\"", json);
            StringAssert.Contains("\"entranceStage\"", json);
            StringAssert.Contains("\"vehicleRecovery\"", json);
            StringAssert.Contains("\"vehicleCameraDistances\"", json);
            StringAssert.Contains("\"vehicleFirstPerson\"", json);
            StringAssert.Contains("\"vehicles\"", json);   // 3단계 차량 배열도 같은 16 (비어 있어도 필드는 실린다)

            foreach (int old in new[] { 16, 15, 14, 13, 1 })
            {
                file.version = old;
                File.WriteAllText(tempPath, JsonUtility.ToJson(file, prettyPrint: true));
                var report = SaveSystem.Read(out var loaded, tempPath);
                Debug.Log($"[검증] 옛 버전({old}) 파일 → {report.Status}: \"{report.Message}\"");
                Assert.AreEqual(LoadStatus.VersionMismatch, report.Status, $"버전 {old} 파일이 거부되지 않았다");
                Assert.AreEqual(old, report.FileVersion);
                Assert.IsNull(loaded);
                StringAssert.Contains(old.ToString(), report.Message);
                StringAssert.Contains(SaveVersion.Expected.ToString(), report.Message);
            }
        }

        [Test]
        public void 시드가_다르고_지문도_안_맞는_파일은_월드를_건드리기_전에_거부한다()
        {
            // 옛 동작: 시드가 다르면 사전 지문 대조를 건너뛰어 Generate 가 월드를 다른 시드의 처음 상태로 부순 뒤에야 거부했다.
            SaveTests.CarveTestPattern(world);
            int revisionBefore = world.Revision;
            int seedBefore = world.seed;
            var densityBefore = (ushort[])world.Field.Density.Clone();
            var materialBefore = (byte[])world.Field.Material.Clone();

            var file = SaveSystem.Capture(world, null, null, null, null, null, null, out _);
            file.seed = 777;
            file.terrainFingerprint = "deadbeef";
            File.WriteAllText(tempPath, JsonUtility.ToJson(file, prettyPrint: true));

            var report = SaveSystem.Load(world, null, null, null, null, null, null, tempPath);
            Debug.Log($"[검증] 시드·지문이 다른 파일 불러오기 → {report.Status}: \"{report.Message}\" (월드 시드 {world.seed}, Revision {world.Revision}↔{revisionBefore})");

            Assert.AreEqual(LoadStatus.VersionMismatch, report.Status);
            Assert.AreEqual(seedBefore, world.seed, "거부했는데 월드 시드가 바뀌었다");
            Assert.AreEqual(revisionBefore, world.Revision, "거부했는데 월드가 다시 생성됐다");
            Assert.IsTrue(densityBefore.SequenceEqual(world.Field.Density), "거부했는데 밀도가 바뀌었다");
            Assert.IsTrue(materialBefore.SequenceEqual(world.Field.Material), "거부했는데 재질이 바뀌었다");
        }

        [Test]
        public void 시드가_다른_정상_파일은_그_시드로_다시_만들어_불러온다()
        {
            // 사전 대조가 임시 필드로 지문을 계산하므로 시드가 달라도 정상 파일은 막히지 않아야 한다.
            var other = TerrainTestHelpers.NewWorld(out var otherHost, seed: 424242);
            try
            {
                SaveTests.CarveTestPattern(other);
                Room(other, x0: 20, z0: 40, width: 2, depth: 2, y: -6, fill: BlockType.Quartzite);
                other.FlushDirtyChunks();
                var save = SaveSystem.Save(other, null, null, null, null, null, null, tempPath);
                Assert.IsTrue(save.Ok, save.Message);

                Assert.AreNotEqual(424242, world.seed);
                var report = SaveSystem.Load(world, null, null, null, null, null, null, tempPath);
                Assert.IsTrue(report.Ok, report.Message);
                Assert.AreEqual(424242, world.seed, "저장된 시드로 다시 만들지 않았다");
                Assert.IsTrue(TerrainTestHelpers.SameDensity(other, world, out string d), d);
                Assert.IsTrue(SameMaterial(other, world, out string m), m);
            }
            finally { Object.DestroyImmediate(otherHost); }
        }

        // ── 측정 ─────────────────────────────────────────────────────

        [Test]
        public void 재질_변화가_세이브_크기와_인코딩_시간에_주는_영향을_측정한다()
        {
            var sb = new StringBuilder("[검증] v15 재질 구간 크기·시간 측정 (시드 20260902)" + Environment.NewLine);

            // 안 건드린 월드
            var file0 = SaveSystem.Capture(world, null, null, null, null, null, null, out var d0);
            string json0 = JsonUtility.ToJson(file0, prettyPrint: true);
            int overhead = json0.Split('\n').Where(l => l.Contains("materialDelta") || l.Contains("veinOverrides")
                                                         || l.Contains("statChangedMaterial")).Sum(l => l.Length + 1);
            sb.AppendLine($"        안 건드린 월드: 재질 구간 {d0.MaterialBytes.Length}B(빈 문자열), JSON 전체 {Kb(json0.Length)}B 중 v15 추가 필드 줄 {overhead}B");
            Assert.AreEqual(0, d0.MaterialBytes.Length);

            // 시간. 전환 전 방식(밀도만, 표본마다 비교)을 같은 프로세스에서 재현해 같은 조건으로 나란히 잰다 — 다른 Unity 가 CPU 를 나눠 쓰면 절대값이 튄다.
            for (int w = 0; w < 3; w++) { VoxelDelta.Encode(world); LegacyDensityOnlyScan(world); }
            const int runs = 20;
            var sw = Stopwatch.StartNew();
            for (int r = 0; r < runs; r++) VoxelDelta.Encode(world);
            sw.Stop();
            double pristineMs = sw.Elapsed.TotalMilliseconds / runs;
            sw.Restart();
            for (int r = 0; r < runs; r++) LegacyDensityOnlyScan(world);
            sw.Stop();
            double pristineLegacyMs = sw.Elapsed.TotalMilliseconds / runs;

            SaveTests.CarveTestPattern(world);
            var dug = VoxelDelta.Encode(world);
            Assert.AreEqual(LegacyDensityOnlyScan(world), dug.ChangedSamples, "행 단위 건너뛰기 Encode 가 표본마다 비교한 개수와 다르다");
            sw.Restart();
            for (int r = 0; r < runs; r++) VoxelDelta.Encode(world);
            sw.Stop();
            double dugMs = sw.Elapsed.TotalMilliseconds / runs;
            sw.Restart();
            for (int r = 0; r < runs; r++) LegacyDensityOnlyScan(world);
            sw.Stop();
            double dugLegacyMs = sw.Elapsed.TotalMilliseconds / runs;
            sb.AppendLine($"        Encode(밀도+재질) 평균: 안 판 월드 {pristineMs:0.00}ms, 굴착한 월드(밀도 {Kb(dug.ChangedSamples)}표본) {dugMs:0.00}ms");
            sb.AppendLine($"        같은 조건의 전환 전 방식(밀도만, 표본마다 비교; 쓰기 제외): 안 판 월드 {pristineLegacyMs:0.00}ms, 굴착한 월드 {dugLegacyMs:0.00}ms");

            // F9 치트 광맥 6개: 재질 전용 → 밀도 델타 0, 재질 6 x 216
            var veinWorld = TerrainTestHelpers.NewWorld(out var veinHost);
            try
            {
                int placed = 0;
                for (int z = 4; z <= 58 && placed < 6; z += 6)
                for (int x = 20; x <= 58 && placed < 6; x += 6)
                    if (veinWorld.PlaceVein(new Vector3Int(x, -3, z), (BlockType)(11 + placed % 3))) placed++;   // 구리·철·금 광맥
                var dv = VoxelDelta.Encode(veinWorld);
                var fv = SaveSystem.Capture(veinWorld, null, null, null, null, null, null, out _);
                int vJson = JsonUtility.ToJson(fv, prettyPrint: true).Length;
                sb.AppendLine($"        F9 치트 광맥 {placed}개: 밀도 {dv.ChangedSamples}표본, 재질 {dv.ChangedMaterialSamples}표본 / {dv.ChangedMaterialChunks}청크, " +
                              $"압축 전 {dv.MaterialRawBytes}B → 압축 후 {dv.MaterialBytes.Length}B, 원점 표 {fv.veinOverrides.Length}개, JSON 전체 {Kb(vJson)}B");
                Assert.AreEqual(6, placed);
                Assert.AreEqual(0, dv.ChangedSamples);
                Assert.AreEqual(6 * 216, dv.ChangedMaterialSamples);
            }
            finally { Object.DestroyImmediate(veinHost); }

            // 평탄화 흉내: 칸 수별 (지층 재질로 채움 = 보통의 평탄화 / 이질 재질로 채움 = 최악)
            sb.AppendLine("        평탄화 흉내(바닥 칸 N개; 칸마다 지지 칸 채움 + 칸·위 1칸 비움)");
            sb.AppendLine("          칸     채움      밀도표본  밀도압축후  재질표본  재질압축전  재질압축후  JSON전체");
            foreach (int side in new[] { 1, 3, 10, 20 })
            foreach (bool oddFill in new[] { false, true })
            {
                var rw = TerrainTestHelpers.NewWorld(out var rh);
                try
                {
                    Room(rw, x0: 24, z0: 24, width: side, depth: side, y: -8, fill: oddFill ? BlockType.Quartzite : (BlockType?)null);
                    var f = SaveSystem.Capture(rw, null, null, null, null, null, null, out var d);
                    int json = JsonUtility.ToJson(f, prettyPrint: true).Length;
                    sb.AppendLine($"          {side * side,4}   {(oddFill ? "이질재질" : "지층재질")}  {d.ChangedSamples,8}  {d.Bytes.Length,10}  {d.ChangedMaterialSamples,8}  {d.MaterialRawBytes,10}  {d.MaterialBytes.Length,10}  {Kb(json),8}");
                    if (!oddFill) Assert.LessOrEqual(d.ChangedMaterialSamples, side * side * 8, "지층 재질로 채우면 재질 레코드는 칸당 8표본을 넘지 않는다");
                }
                finally { Object.DestroyImmediate(rh); }
            }
            Debug.Log(sb.ToString());
            Assert.Pass();
        }
    }
}
