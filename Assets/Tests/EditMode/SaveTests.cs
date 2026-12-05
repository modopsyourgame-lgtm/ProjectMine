using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Text;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Items;
using ProjectMine.Save;
using ProjectMine.Voxel;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// SPEC 10장 세이브 (B-1: 지형 델타 = 밀도 표본 절대값, 버전 14). 지형 델타와 버전 검사는 씬 없이 확인할 수 있으므로 EditMode 에 둔다.
    /// 실제 게임 상태 왕복(플레이어 위치·인벤·상점)은 PlayMode 쪽 SaveRoundTripTests 가 본다.
    /// </summary>
    public class SaveTests
    {
        GameObject host;
        VoxelWorld world;
        string tempPath;

        [SetUp]
        public void Setup()
        {
            world = TerrainTestHelpers.NewWorld(out host);
            tempPath = Path.Combine(Path.GetTempPath(), $"projectmine-save-test-{Random.Range(100000, 999999)}.json");
        }

        [TearDown]
        public void TearDown()
        {
            if (host != null) Object.DestroyImmediate(host);
            if (tempPath != null)
            {
                File.Delete(tempPath);
                File.Delete(tempPath + ".bak");
            }
        }

        [Test]
        public void 보관한_본파일과_백업을_합쳐_종류별_최근_다섯_개만_남긴다()
        {
            string directory = Path.Combine(Path.GetTempPath(), System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string primary = Path.Combine(directory, SaveFormat.FileName);
                string unrelated = Path.Combine(directory, "other.rejected-20000101-000000-0000000.json");
                File.WriteAllText(unrelated, "unrelated");
                foreach (string reason in new[] { "new-game", "rejected" })
                {
                    for (int i = 1; i <= 6; i++)
                    {
                        string name = i % 2 == 0 ? $"save01-density.json.{reason}-2000010{i}-000000-0000000.bak"
                            : $"save01-density.{reason}-2000010{i}-000000-0000000.json";
                        File.WriteAllText(Path.Combine(directory, name), i.ToString());
                    }
                    File.WriteAllText(primary, "latest");
                    Assert.IsTrue(SaveSystem.TryArchive(primary, reason, out string error), error);
                    var remaining = Directory.GetFiles(directory, $"save01-density*.{reason}-*").Select(File.ReadAllText);
                    CollectionAssert.AreEquivalent(new[] { "3", "4", "5", "6", "latest" }, remaining);
                }
                Assert.AreEqual(11, Directory.GetFiles(directory).Length);
                Assert.AreEqual("unrelated", File.ReadAllText(unrelated));
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public void 임시_파일을_쓰는_도중_실패해도_본_파일이_그대로다()
        {
            Assert.IsTrue(SaveSystem.Save(world, null, null, null, null, null, null, tempPath).Ok);
            byte[] primary = File.ReadAllBytes(tempPath);

            Assert.Throws<IOException>(() => SaveSystem.WriteAtomically(tempPath, stream =>
            {
                stream.WriteByte((byte)'{');
                stream.Flush();
                throw new IOException("임시 파일 기록 중단");
            }));

            CollectionAssert.AreEqual(primary, File.ReadAllBytes(tempPath));
            Assert.IsFalse(File.Exists(tempPath + ".bak"));
            Assert.IsEmpty(Directory.GetFiles(Path.GetDirectoryName(tempPath), Path.GetFileName(tempPath) + ".tmp-*"));
        }

        [Test]
        public void 원자적_교체가_실패해도_본_파일과_이전_백업이_그대로다()
        {
            var finances = new Finances(1000);
            Assert.IsTrue(SaveSystem.Save(world, null, null, null, finances, null, null, tempPath).Ok);
            finances.Earn(1000);
            Assert.IsTrue(SaveSystem.Save(world, null, null, null, finances, null, null, tempPath).Ok);
            byte[] previous = File.ReadAllBytes(tempPath + ".bak");
            byte[] primary = File.ReadAllBytes(tempPath);
            finances.Earn(1000);

            // 본 파일은 읽기와 쓰기는 허용하고 삭제·교체만 막는다. 본 파일에 바로 쓰는 코드는 여기서 원본을 변경한다.
            using (File.Open(tempPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("저장 실패"));
                Assert.IsFalse(SaveSystem.Save(world, null, null, null, finances, null, null, tempPath).Ok);
            }
            CollectionAssert.AreEqual(primary, File.ReadAllBytes(tempPath));
            CollectionAssert.AreEqual(previous, File.ReadAllBytes(tempPath + ".bak"));
            Assert.IsEmpty(Directory.GetFiles(Path.GetDirectoryName(tempPath), Path.GetFileName(tempPath) + ".tmp-*"));
        }

        [Test]
        public void 저장할_때마다_바로_전_파일이_백업으로_남는다()
        {
            var finances = new Finances(1000);
            Assert.IsTrue(SaveSystem.Save(world, null, null, null, finances, null, null, tempPath).Ok);
            Assert.IsFalse(File.Exists(tempPath + ".bak"));

            for (int money = 2000; money <= 3000; money += 1000)
            {
                byte[] previous = File.ReadAllBytes(tempPath);
                finances.Earn(1000);
                Assert.IsTrue(SaveSystem.Save(world, null, null, null, finances, null, null, tempPath).Ok);

                CollectionAssert.AreEqual(previous, File.ReadAllBytes(tempPath + ".bak"));
                Assert.IsTrue(SaveSystem.Read(out var primary, tempPath).Ok);
                Assert.AreEqual(money, primary.economy.money);
                Assert.IsTrue(SaveSystem.Read(out var backup, tempPath + ".bak").Ok);
                Assert.AreEqual(money - 1000, backup.economy.money);
            }
        }

        [Test]
        public void 생성_직후에는_델타가_비어있다()
        {
            var delta = VoxelDelta.Encode(world);
            Debug.Log($"[검증] 아무것도 깎지 않은 월드의 델타: 바뀐 표본 {delta.ChangedSamples}개, " +
                      $"압축 전 {delta.RawBytes} 바이트, 압축 후 {delta.Bytes.Length} 바이트 " +
                      "(입구 트렌치는 생성의 일부라 델타에 안 실린다)");

            Assert.AreEqual(0, delta.ChangedSamples, "아무것도 깎지 않았는데 바뀐 표본이 있다. 스냅샷과 생성이 어긋났다는 뜻이다");
            Assert.AreEqual(0, delta.ChangedChunks);
        }

        [Test]
        public void 여러_청크에_걸쳐_깎은_뒤_복원하면_밀도가_정확히_같다()
        {
            // 청크 경계(8m 배수)를 일부러 가로지른다. 한 청크 안에서만 깎으면 경계 처리 버그를 놓친다.
            int carvedSamples = CarveTestPattern(world);
            var delta = VoxelDelta.Encode(world);

            Debug.Log($"[검증] 구로 깎은 뒤 델타 인코딩 → 바뀐 표본 {delta.ChangedSamples:N0}개 / 청크 {delta.ChangedChunks}개, " +
                      $"압축 전 {delta.RawBytes:N0} → 압축 후 {delta.Bytes.Length:N0} 바이트 (깎는 중 밀도가 바뀐 표본 {carvedSamples:N0}개)");
            Assert.Greater(delta.ChangedSamples, 0);
            Assert.GreaterOrEqual(delta.ChangedChunks, 6, "여러 청크에 걸치게 깎았는데 바뀐 청크가 적다");

            // 새 월드를 만들어 델타만 얹는다. 실제 불러오기와 같은 경로다 (Generate 의 afterData 콜백).
            var fresh = TerrainTestHelpers.NewWorld(out var freshHost);
            try
            {
                var decoded = VoxelDelta.Decode(delta.Bytes);
                fresh.Generate(w => VoxelDelta.Apply(decoded, w));

                Assert.IsTrue(TerrainTestHelpers.SameDensity(world, fresh, out string first), $"복원된 지형이 원본과 다르다: {first}");
                Assert.AreEqual(world.Field.CountSolidSamples(), fresh.Field.CountSolidSamples(), "고체 표본 수가 다르다");

                // 메쉬도 같아야 한다 — 청크별 삼각형 수·정점 수를 대조한다 (Dirty 전파 / 재메쉬 경로가 달라도 결과는 같다).
                int chunksCompared = 0;
                for (int c = 0; c < world.Chunks.Count; c++)
                {
                    var a = world.Chunks[c]; var b = fresh.Chunks[c];
                    Assert.AreEqual(a.TriangleCount, b.TriangleCount, $"청크 {a.Coord} 삼각형 수");
                    Assert.AreEqual(a.VertexCount, b.VertexCount, $"청크 {a.Coord} 정점 수");
                    chunksCompared++;
                }
                Debug.Log($"[검증] 저장→새 월드 생성→불러오기 후 표본 {WorldSettings.TotalSamples:N0}개 전수 비교(정수) 불일치 0, 청크 {chunksCompared}개 메쉬 일치");
            }
            finally { Object.DestroyImmediate(freshHost); }
        }

        [Test]
        public void 같은_상태는_같은_바이트로_저장된다()
        {
            CarveTestPattern(world);
            var a = VoxelDelta.Encode(world);
            var b = VoxelDelta.Encode(world);
            CollectionAssert.AreEqual(a.Bytes, b.Bytes, "같은 상태를 두 번 인코딩했더니 바이트가 다르다 (청크 순서가 고정이어야 한다)");
        }

        [Test]
        public void 저장_파일_크기가_굴착량에_따라_어떻게_늘어나는지_측정한다()
        {
            var sb = new StringBuilder("[검증] 굴착량별 저장 파일 크기 (곡괭이 구 반지름 0.8m, 약한 돌 층을 무작위로 걸으며 깎음)" + System.Environment.NewLine);
            sb.AppendLine("        깎은 부피(m³)   바뀐 표본   바뀐 청크   델타(압축전)  델타(압축후)  JSON 전체   Encode ms   Read ms");
            sb.AppendLine("        -----------------------------------------------------------------------------------------------");

            var carver = new TerrainCarver();
            var result = new CarveResult();
            var rng = new System.Random(1234);
            Vector3 p = new Vector3(20.3f, -7f, 20.3f);
            double carved = 0;

            double[] volumeTargets = { 0, 1, 10, 100, 500, 2000 };
            foreach (double target in volumeTargets)
            {
                int guard = 0;
                while (carved < target && guard++ < 200000)
                {
                    carver.Carve(world, p, 0.8f, 0.5f, PickaxeTier.Wood, null, null, result);
                    carved += result.RemovedVolume;
                    if (result.RemovedVolume < 1e-4f)   // 이 자리는 다 파였다 — 이웃으로 한 걸음 옮긴다 (층을 벗어나지 않게)
                    {
                        p += new Vector3((float)(rng.NextDouble() - 0.5) * 1.2f, (float)(rng.NextDouble() - 0.5) * 0.5f, (float)(rng.NextDouble() - 0.5) * 1.2f);
                        p.x = Mathf.Clamp(p.x, 2f, 62f); p.z = Mathf.Clamp(p.z, 2f, 62f); p.y = Mathf.Clamp(p.y, -9f, -5f);
                    }
                }
                world.FlushDirtyChunks();

                var watch = Stopwatch.StartNew();
                var file = SaveSystem.Capture(world, null, null, null, null, null, null, out var delta);
                watch.Stop();
                double encodeMs = watch.Elapsed.TotalMilliseconds;
                string json = JsonUtility.ToJson(file, prettyPrint: true);
                File.WriteAllText(tempPath, json);

                watch.Restart();
                SaveSystem.Read(out _, tempPath);
                watch.Stop();

                int jsonBytes = Encoding.UTF8.GetByteCount(json);
                sb.AppendLine($"        {carved,13:N1}   {delta.ChangedSamples,9:N0}   {delta.ChangedChunks,9}   " +
                              $"{delta.RawBytes,11:N0}   {delta.Bytes.Length,11:N0}   {jsonBytes,9:N0}   {encodeMs,9:0.0}   {watch.Elapsed.TotalMilliseconds,7:0.0}");
            }

            sb.AppendLine();
            sb.AppendLine($"        참고: 전체 밀도 장을 통째로 저장하면 {WorldSettings.TotalSamples * 2:N0}바이트(표본당 2바이트). 델타는 깎은 만큼만 커진다.");
            Debug.Log(sb.ToString());
            Assert.Pass();
        }

        [Test]
        public void 버전이_다른_파일은_거부한다()
        {
            var file = SaveSystem.Capture(world, null, null, null, null, null, null, out _);
            file.version = SaveFormat.CurrentVersion + 1;
            File.WriteAllText(tempPath, JsonUtility.ToJson(file, prettyPrint: true));

            var report = SaveSystem.Read(out var loaded, tempPath);
            Debug.Log($"[검증] 미래 버전({file.version}) 파일 불러오기 → {report.Status}: \"{report.Message}\"");

            Assert.AreEqual(LoadStatus.VersionMismatch, report.Status);
            Assert.IsNull(loaded, "버전이 다른데 내용을 넘겨줬다");
            StringAssert.Contains(file.version.ToString(), report.Message, "메시지에 파일 버전이 없다");

            // 옛 버전도 마찬가지로 거부한다
            file.version = 0;
            File.WriteAllText(tempPath, JsonUtility.ToJson(file, prettyPrint: true));
            var older = SaveSystem.Read(out _, tempPath);
            Debug.Log($"[검증] 옛 버전(0) 파일 불러오기 → {older.Status}: \"{older.Message}\"");
            Assert.AreEqual(LoadStatus.VersionMismatch, older.Status);
        }

        [Test]
        public void version_필드가_없는_JSON은_버전_0으로_거부한다()
        {
            Assert.AreEqual(0, new SaveFile().version);
            File.WriteAllText(tempPath, "{\"seed\":20260902,\"economy\":{\"money\":9000}}");

            var report = SaveSystem.Read(out var loaded, tempPath);

            Assert.AreEqual(LoadStatus.VersionMismatch, report.Status);
            Assert.AreEqual(0, report.FileVersion);
            Assert.IsNull(loaded);
        }

        [Test]
        public void B1_이전_버전_13_파일은_명시적으로_거부한다()
        {
            // B-1(밀도 지형)은 세이브 버전을 13 → 14 로 올렸다. 블록 지형 델타는 밀도 지형 위에 얹을 수 없다.
            Assert.GreaterOrEqual(SaveVersion.Expected, SaveVersion.DensityTerrain, "13 은 현재 버전보다 낮아야 한다");

            var file = SaveSystem.Capture(world, null, null, null, null, null, null, out _);
            file.version = 13;
            File.WriteAllText(tempPath, JsonUtility.ToJson(file, prettyPrint: true));

            var report = SaveSystem.Read(out var loaded, tempPath);
            Debug.Log($"[검증] 옛 버전(13, 블록 지형) 파일 → {report.Status}: \"{report.Message}\"");
            Assert.AreEqual(LoadStatus.VersionMismatch, report.Status);
            Assert.AreEqual(13, report.FileVersion);
            Assert.IsNull(loaded);
            StringAssert.Contains("13", report.Message);
        }

        [Test]
        public void 파일이_없거나_망가지면_상태로_알린다()
        {
            var missing = SaveSystem.Read(out _, tempPath);
            Debug.Log($"[검증] 없는 파일 → {missing.Status}: \"{missing.Message}\"");
            Assert.AreEqual(LoadStatus.NoFile, missing.Status);

            File.WriteAllText(tempPath, "{ 이건 JSON 이 아니다 ]]]");
            var corrupt = SaveSystem.Read(out _, tempPath);
            Debug.Log($"[검증] 망가진 파일 → {corrupt.Status}: \"{corrupt.Message}\"");
            Assert.AreEqual(LoadStatus.Corrupt, corrupt.Status);
        }

        [Test]
        public void 손상된_지형_델타는_월드를_건드리기_전에_거부한다()
        {
            CarveTestPattern(world);
            double massBefore = world.Field.TotalMass();
            int revisionBefore = world.Revision;

            var file = SaveSystem.Capture(world, null, null, null, null, null, null, out _);
            file.terrainDelta = System.Convert.ToBase64String(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });   // GZip 이 아니다
            File.WriteAllText(tempPath, JsonUtility.ToJson(file, prettyPrint: true));

            // 불러오기는 손상을 LogError 로 알린다 — 테스트 프레임워크가 처리 안 된 에러 로그를 실패로 보므로 기대한다고 선언한다.
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("지형 델타가 손상됐다"));
            var report = SaveSystem.Load(world, null, null, null, null, null, null, tempPath);
            Debug.Log($"[검증] 손상된 지형 델타 불러오기 → {report.Status}: \"{report.Message}\"");

            Assert.AreEqual(LoadStatus.Corrupt, report.Status);
            Assert.AreEqual(revisionBefore, world.Revision, "손상된 델타를 발견했는데 월드가 이미 다시 생성됐다 (Generate 가 먼저 불렸다)");
            Assert.AreEqual(massBefore, world.Field.TotalMass(), 1e-6, "월드 지형이 바뀌었다");
        }

        [Test]
        public void 범위를_벗어난_델타_값은_해독에서_걸러진다()
        {
            // 청크 좌표·인덱스·밀도 범위가 어긋난 델타를 손으로 만들어 Decode 가 던지는지 본다.
            byte[] Raw(byte cx, byte cy, byte cz, ushort index, ushort density)
            {
                using var ms = new MemoryStream();
                using var w = new BinaryWriter(ms);
                w.Write(1); w.Write(cx); w.Write(cy); w.Write(cz); w.Write((ushort)1); w.Write(index); w.Write(density);
                w.Flush();
                return VoxelDelta.Compress(ms.ToArray());
            }

            Assert.DoesNotThrow(() => VoxelDelta.Decode(Raw(7, 7, 7, 4095, DensityScale.Full)), "경계값은 받아들인다");
            Assert.Throws<InvalidDataException>(() => VoxelDelta.Decode(Raw(8, 0, 0, 0, 0)), "청크 좌표 8");
            Assert.Throws<InvalidDataException>(() => VoxelDelta.Decode(Raw(0, 0, 0, 4096, 0)), "인덱스 4096");
            Assert.Throws<InvalidDataException>(() => VoxelDelta.Decode(Raw(0, 0, 0, 0, DensityScale.Full + 1)), "밀도 32769");
        }

        [Test]
        public void 지형_생성_규칙이_달라진_파일은_지문으로_거부한다()
        {
            CarveTestPattern(world);
            double massBefore = world.Field.TotalMass();
            int revisionBefore = world.Revision;

            var file = SaveSystem.Capture(world, null, null, null, null, null, null, out _);
            Assert.AreEqual(world.PristineFingerprint.ToString("x8"), file.terrainFingerprint);
            file.terrainFingerprint = "deadbeef";   // 생성 규칙이 달라져 지문이 다르다고 가정
            File.WriteAllText(tempPath, JsonUtility.ToJson(file, prettyPrint: true));

            var report = SaveSystem.Load(world, null, null, null, null, null, null, tempPath);
            Debug.Log($"[검증] 지형 지문이 다른 파일 불러오기 → {report.Status}: \"{report.Message}\"");

            Assert.AreEqual(LoadStatus.VersionMismatch, report.Status);
            Assert.AreEqual(revisionBefore, world.Revision, "지문이 안 맞는데 월드가 다시 생성됐다");
            Assert.AreEqual(massBefore, world.Field.TotalMass(), 1e-6);
        }

        [Test]
        public void 불러오면_저장_뒤에_깎은_것은_되돌아온다()
        {
            // 저장 시점의 지형 위에 델타를 얹는다 — 그 뒤에 깎은 자리는 되돌아와야 한다.
            CarveTestPattern(world);
            SaveSystem.Save(world, null, null, null, null, null, null, tempPath);
            double massAtSave = world.Field.TotalMass();

            var carver = new TerrainCarver();
            var result = new CarveResult();
            for (int i = 0; i < 40; i++) carver.Carve(world, new Vector3(50.2f, -8f, 50.2f), 1.2f, 2f, PickaxeTier.Wood, null, null, result);
            world.FlushDirtyChunks();
            Assert.Less(world.Field.TotalMass(), massAtSave - 0.5, "저장 뒤에 더 깎았다");

            var report = SaveSystem.Load(world, null, null, null, null, null, null, tempPath);
            Assert.IsTrue(report.Ok, report.Message);
            Assert.AreEqual(massAtSave, world.Field.TotalMass(), 1e-6, "불러온 뒤 지형이 저장 시점과 다르다");
            Assert.Greater(report.RestoredSamples, 0);
        }

        [Test]
        public void 새_저장_파일은_현재_버전을_달고_나온다()
        {
            var file = SaveSystem.Capture(world, null, null, null, null, null, null, out _);
            string json = JsonUtility.ToJson(file, prettyPrint: true);

            Debug.Log($"[검증] 저장 파일 머리말 (버전이 첫 필드여야 한다)" + System.Environment.NewLine +
                      "        " + string.Join(System.Environment.NewLine + "        ",
                                                json.Split('\n'), 0, 6));

            Assert.AreEqual(SaveFormat.CurrentVersion, file.version);
            StringAssert.Contains("\"version\"", json);
            Assert.AreEqual(world.seed, file.seed, "시드를 저장하지 않으면 델타의 기준이 사라진다");
            Assert.AreEqual("save01-density.json", SaveFormat.FileName, "B-1 은 master 의 save01.json(v13)을 건드리지 않게 파일을 나눈다");
        }

        // --- 도우미 ---

        /// <summary>
        /// 청크 경계(8m 배수)를 여러 번 가로지르는 패턴으로 깎는다 (곡괭이·드릴 구, 칸 단위 비우기 포함).
        /// 밀도가 바뀐 표본 수(깎기 틱 합)를 돌려준다.
        /// </summary>
        public static int CarveTestPattern(VoxelWorld world)
        {
            var carver = new TerrainCarver();
            var result = new CarveResult();
            int changed = 0;

            void Dig(Vector3 p, float r, PickaxeTier tier)
            {
                for (int i = 0; i < 6; i++)
                {
                    carver.Carve(world, p, r, 3f, tier, null, null, result);
                    changed += result.ChangedSamples;
                }
            }

            // 1) x 축으로 길게 — 청크 8개(x 0~63 = 청크 0~7)를 가로지른다
            for (float x = 3f; x < 60f; x += 1.0f) Dig(new Vector3(x, -6f, 20.3f), 0.8f, PickaxeTier.Wood);

            // 2) z 축으로도 — z 방향 청크 경계를 넘는다
            for (float z = 3f; z < 60f; z += 1.0f) Dig(new Vector3(30.2f, -6.5f, z), 0.8f, PickaxeTier.Wood);

            // 3) 수직으로 깊이 0→8 — y 방향 청크 경계(-8)를 넘는다
            for (float y = -0.5f; y > -9.5f; y -= 0.8f) Dig(new Vector3(40.4f, y, 40.4f), 0.8f, PickaxeTier.Wood);

            // 4) 청크 모서리 — 8m 경계 교차점에서 큰 구 하나씩
            foreach (float cx in new[] { 8f, 16f, 40f })
            foreach (float cz in new[] { 8f, 24f, 56f })
                Dig(new Vector3(cx, -8f, cz), 1.6f, PickaxeTier.Wood);

            world.FlushDirtyChunks();
            return changed;
        }
    }
}
