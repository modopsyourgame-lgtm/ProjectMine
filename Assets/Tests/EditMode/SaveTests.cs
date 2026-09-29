using System.Diagnostics;
using System.IO;
using System.Text;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Items;
using ProjectMine.Save;
using ProjectMine.Voxel;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// SPEC 10장 세이브. 복셀 델타와 버전 검사는 씬 없이 확인할 수 있으므로 EditMode 에 둔다.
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
            host = new GameObject("SaveWorld");
            world = host.AddComponent<VoxelWorld>();
            world.logStatsOnGenerate = false;
            world.Generate();

            tempPath = Path.Combine(Path.GetTempPath(), $"projectmine-save-test-{Random.Range(100000, 999999)}.json");
        }

        [TearDown]
        public void TearDown()
        {
            if (host != null) Object.DestroyImmediate(host);
            if (tempPath != null && File.Exists(tempPath)) File.Delete(tempPath);
        }

        [Test]
        public void 생성_직후에는_델타가_비어있다()
        {
            var delta = VoxelDelta.Encode(world, world.seed);
            Debug.Log($"[검증] 아무것도 파지 않은 월드의 델타: 바뀐 칸 {delta.ChangedBlocks}개, " +
                      $"압축 전 {delta.RawBytes} 바이트, 압축 후 {delta.Bytes.Length} 바이트");

            Assert.AreEqual(0, delta.ChangedBlocks,
                "아무것도 파지 않았는데 바뀐 칸이 있다. 생성과 PristineBlockAt 이 어긋났다는 뜻이다");
        }

        /// <summary>
        /// FillChunk(생성 경로)와 PristineBlockAt(델타 기준값)은 같은 규칙이어야 한다.
        /// FillChunk 는 y층마다 지층·광석여부를 미리 뽑아 쓰는 최적화가 들어 있어 코드가 갈라져 있으므로,
        /// 둘이 어긋나면 세이브가 조용히 깨진다. 월드 전체를 대조해 못 박는다.
        /// </summary>
        [Test]
        public void 생성_경로와_델타_기준값이_모든_칸에서_같다()
        {
            int compared = 0;
            foreach (var chunk in world.Chunks)
            {
                Vector3Int origin = chunk.Origin;
                for (int ly = 0; ly < Chunk.Size; ly++)
                for (int lz = 0; lz < Chunk.Size; lz++)
                for (int lx = 0; lx < Chunk.Size; lx++)
                {
                    var actual = chunk.GetLocal(lx, ly, lz);
                    var pristine = VoxelWorld.PristineBlockAt(
                        origin.x + lx, origin.y + ly, origin.z + lz, world.seed);
                    if (actual != pristine)
                        Assert.Fail($"({origin.x + lx},{origin.y + ly},{origin.z + lz}) " +
                                    $"생성={actual} / PristineBlockAt={pristine}");
                    compared++;
                }
            }
            // 2e-1(깊이 64) 부터는 청크 격자와 월드가 정확히 일치한다 — 64 가 16 의 배수라 패딩이 없다
            // (64청크 x 4,096 = 262,144 칸 = 월드 64x64x64 = 262,144 칸). 1단계 시절(깊이 40)엔 마지막
            // 청크 층에 패딩이 남았었다(48청크 x 4,096 = 196,608 > 163,840). 패딩이 있든 없든 이 비교는
            // 그대로 유효하다 — 있으면 그 칸도 양쪽 다 Air 로 일치해야 하므로 같이 센다.
            int chunkCells = world.ChunkCount * Chunk.Size * Chunk.Size * Chunk.Size;
            Debug.Log($"[검증] 생성 결과와 PristineBlockAt 을 {compared:N0}칸 전부 대조 — 전부 일치 " +
                      $"(월드 {WorldSettings.SizeX * WorldSettings.SizeZ * WorldSettings.Depth:N0}칸 + 청크 패딩)");
            Assert.AreEqual(chunkCells, compared);
        }

        [Test]
        public void 여러_청크에_걸쳐_판_뒤_복원하면_블록이_정확히_같다()
        {
            // 청크 경계를 일부러 가로지른다. 한 청크 안에서만 파면 경계 처리 버그를 놓친다.
            var dug = DigTestPattern(world);
            var delta = VoxelDelta.Encode(world, world.seed);

            Debug.Log($"[검증] {dug}칸을 파고 델타 인코딩 → 바뀐 칸 {delta.ChangedBlocks}개 / " +
                      $"청크 {delta.ChangedChunks}개, 압축 전 {delta.RawBytes:N0} → 압축 후 {delta.Bytes.Length:N0} 바이트");
            Assert.AreEqual(dug, delta.ChangedBlocks, "판 칸 수와 델타의 칸 수가 다르다");

            // 새 월드를 만들어 델타만 얹는다. 실제 불러오기와 같은 경로다.
            var freshHost = new GameObject("FreshWorld");
            try
            {
                var fresh = freshHost.AddComponent<VoxelWorld>();
                fresh.logStatsOnGenerate = false;
                fresh.seed = world.seed;
                fresh.Generate();

                int applied = VoxelDelta.Apply(delta.Bytes, fresh);
                fresh.FlushDirtyChunks();
                Assert.AreEqual(dug, applied, "되돌린 칸 수가 판 칸 수와 다르다");

                // 월드 전체를 블록 단위로 대조한다. 표본이 아니라 전수다.
                int compared = 0, mismatched = 0;
                for (int y = WorldSettings.MinY; y < WorldSettings.MaxYExclusive; y++)
                for (int z = 0; z < WorldSettings.SizeZ; z++)
                for (int x = 0; x < WorldSettings.SizeX; x++)
                {
                    if (world.GetBlock(x, y, z) != fresh.GetBlock(x, y, z)) mismatched++;
                    compared++;
                }

                Debug.Log($"[검증] 저장→새 월드 생성→불러오기 후 {compared:N0}칸 전수 비교 — 불일치 {mismatched}칸");
                Assert.AreEqual(0, mismatched, "복원된 지형이 원본과 다르다");
                Assert.AreEqual(world.CountSolid(), fresh.CountSolid(), "고체 블록 수가 다르다");
            }
            finally
            {
                Object.DestroyImmediate(freshHost);
            }
        }

        [Test]
        public void 저장_파일_크기가_굴착량에_따라_어떻게_늘어나는지_측정한다()
        {
            var sb = new StringBuilder("[검증] 굴착량별 저장 파일 크기" + System.Environment.NewLine);
            sb.AppendLine("        판 칸수   바뀐청크   델타(압축전)  델타(압축후)  JSON 전체   저장 ms   불러오기 ms");
            sb.AppendLine("        ---------------------------------------------------------------------------------");

            int[] targets = { 0, 100, 1000, 5000, 20000 };
            int dugSoFar = 0;
            int scanIndex = 0;

            foreach (int target in targets)
            {
                dugSoFar += DigTunnel(world, ref scanIndex, target - dugSoFar);

                var watch = Stopwatch.StartNew();
                var file = SaveSystem.Capture(world, null, null, null, null, null, null, out var delta);
                string json = JsonUtility.ToJson(file, prettyPrint: true);
                File.WriteAllText(tempPath, json);
                watch.Stop();
                double saveMs = watch.Elapsed.TotalMilliseconds;

                watch.Restart();
                SaveSystem.Read(out _, tempPath);
                watch.Stop();

                int jsonBytes = Encoding.UTF8.GetByteCount(json);
                sb.AppendLine($"        {delta.ChangedBlocks,7:N0}   {delta.ChangedChunks,7}   " +
                              $"{delta.RawBytes,11:N0}   {delta.Bytes.Length,11:N0}   " +
                              $"{jsonBytes,9:N0}   {saveMs,7:0.0}   {watch.Elapsed.TotalMilliseconds,11:0.0}");
            }

            sb.AppendLine();
            sb.AppendLine($"        참고: 전체 월드를 통째로 저장하면 " +
                          $"{WorldSettings.SizeX * WorldSettings.SizeZ * WorldSettings.Depth:N0}바이트 " +
                          "(칸당 1바이트로 쳐도) 다. 델타는 판 만큼만 커진다.");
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
        }

        // --- 도우미 ---

        /// <summary>청크 경계를 여러 번 가로지르는 패턴으로 판다. 판 칸 수를 돌려준다.</summary>
        static int DigTestPattern(VoxelWorld world)
        {
            int dug = 0;

            // 1) x 축으로 길게 뚫어 청크 4개를 가로지른다 (x 0~63 = 청크 0~3)
            for (int x = 2; x < 60; x++)
            for (int y = -6; y >= -7; y--)
                if (world.SetBlock(x, y, 20, BlockType.Air)) dug++;

            // 2) z 축으로도 뚫어 z 방향 청크 경계를 넘는다
            for (int z = 2; z < 60; z++)
                if (world.SetBlock(30, -6, z, BlockType.Air)) dug++;

            // 3) 수직으로 파서 y 방향 청크 경계(-16, -32)를 넘는다
            for (int y = -2; y >= -37; y--)
                if (world.SetBlock(40, y, 40, BlockType.Air)) dug++;

            // 4) 청크 모서리 딱 한 칸씩 (경계 인덱스 오류를 잡는다)
            int[] edges = { 0, 15, 16, 31, 32, 47, 48, 63 };
            foreach (int x in edges)
            foreach (int z in edges)
                if (world.SetBlock(x, -3, z, BlockType.Air)) dug++;

            world.FlushDirtyChunks();
            return dug;
        }

        /// <summary>
        /// scanIndex 부터 훑으며 count 칸을 판다. 실제로 판 수를 돌려주고 scanIndex 를 진행시킨다.
        /// 이미 뚫린 칸(앞 단계에서 판 곳)은 건너뛰므로 호출을 이어 붙여도 개수가 정확하다.
        /// </summary>
        static int DigTunnel(VoxelWorld world, ref int scanIndex, int count)
        {
            if (count <= 0) return 0;

            int done = 0;
            int layer = WorldSettings.SizeX * WorldSettings.SizeZ;
            int limit = layer * 32;

            // 깊이 4 부터 아래로 훑는다.
            while (done < count && scanIndex < limit)
            {
                int i = scanIndex++;
                int x = i % WorldSettings.SizeX;
                int z = i / WorldSettings.SizeX % WorldSettings.SizeZ;
                int depth = 4 + i / layer;
                if (depth >= WorldSettings.Depth) break;

                int y = WorldSettings.YOfDepth(depth);
                if (world.GetBlock(x, y, z) == BlockType.Air) continue;
                if (world.SetBlock(x, y, z, BlockType.Air)) done++;
            }
            world.FlushDirtyChunks();
            return done;
        }
    }
}
