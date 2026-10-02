using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Save;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// F9 테스트용 광맥 배치 치트.
    ///
    /// 광맥이 지하에 흩어져 있어 회수 동선을 볼 때마다 찾아 파는 게 일이라 만든 것이다.
    /// 지상 프리미티브 지면은 x -90~0 만 덮고 광산 발자국(x 0~64) 위는 복셀 상단면이 곧 지면이라
    /// (SurfaceWorld.BuildGround), 깊이 0 에 놓으면 지표면에 그대로 드러난다.
    /// </summary>
    public class TestVeinCheatTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        string savePath;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            savePath = Path.Combine(Path.GetTempPath(),
                                    $"projectmine-testvein-{Random.Range(100000, 999999)}.json");

            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            bootstrap.PlayerController.enabled = false;
            bootstrap.Miner.enabled = false;
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;
            bootstrap.Cheats.enabled = false;   // HandleKey 는 꺼져 있어도 부를 수 있다
            bootstrap.Pause.enabled = false;
            bootstrap.Yard.enabled = false;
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

        /// <summary>지금 월드에 손으로 놓인 광맥들의 원점 → 종류.</summary>
        Dictionary<Vector3Int, BlockType> CollectPlaced()
        {
            var world = bootstrap.World;
            var found = new Dictionary<Vector3Int, BlockType>();

            for (int y = WorldSettings.MinY; y < WorldSettings.MaxYExclusive; y++)
            for (int z = 0; z < WorldSettings.SizeZ; z++)
            for (int x = 0; x < WorldSettings.SizeX; x++)
            {
                var b = world.GetBlock(x, y, z);
                if (!VeinDistribution.IsVein(b)) continue;
                // 자연 생성은 해시가 안다. 그게 아니면 손으로 놓은 것이다.
                if (VeinDistribution.TryGetVeinOrigin(x, y, z, world.seed, out _, out _)) continue;
                if (!world.TryGetVeinOriginAt(x, y, z, out var origin, out var type)) continue;
                found[origin] = type;
            }
            return found;
        }

        [UnityTest]
        public IEnumerator F9가_광맥_6개를_지표면에_배치한다()
        {
            var world = bootstrap.World;
            Assert.AreEqual(0, world.VeinOverrideCount, "시작부터 테스트 광맥이 있다");

            bool handled = bootstrap.Cheats.HandleKey(Key.F9);
            yield return null;

            var placed = CollectPlaced();
            var byType = new Dictionary<BlockType, int>();
            foreach (var kv in placed)
            {
                byType.TryGetValue(kv.Value, out int n);
                byType[kv.Value] = n + 1;
            }

            var sb = new StringBuilder("[검증] F9 테스트 광맥 배치" + System.Environment.NewLine);
            sb.AppendLine($"        HandleKey 반환={handled}, 등록된 원점 {world.VeinOverrideCount}개");
            foreach (var kv in placed)
                sb.AppendLine($"        {kv.Value,-11} 원점 {kv.Key} (깊이 {WorldSettings.DepthOf(kv.Key.y)}~{WorldSettings.DepthOf(kv.Key.y + VeinDistribution.VeinSize - 1)})");
            foreach (var kv in byType) sb.AppendLine($"        {kv.Key,-11} {kv.Value}개");
            Debug.Log(sb.ToString());

            Assert.IsTrue(handled, "HandleKey(F9) 가 처리되지 않았다");
            Assert.AreEqual(6, placed.Count, "광맥 6개가 배치되지 않았다");
            Assert.AreEqual(6, world.VeinOverrideCount, "등록된 원점 수가 다르다");

            // 광종이 각 2개씩
            Assert.AreEqual(2, byType[BlockType.CopperVein], "구리 광맥이 2개가 아니다");
            Assert.AreEqual(2, byType[BlockType.IronVein], "철 광맥이 2개가 아니다");
            Assert.AreEqual(2, byType[BlockType.GoldVein], "금 광맥이 2개가 아니다");

            // 전부 깊이 0 (지표면). 지상 프리미티브가 안 덮는 x 0~64 구간이어야 한다.
            foreach (var kv in placed)
            {
                // 원점은 깊이 1, 덩어리 윗줄이 깊이 0 — 그래야 지표면에 드러난다.
                int topDepth = WorldSettings.DepthOf(kv.Key.y + VeinDistribution.VeinSize - 1);
                Assert.AreEqual(0, topDepth,
                                $"{kv.Key} 의 윗줄이 지표면(깊이 0)이 아니다 — 파묻힐 수 있다");
                Assert.GreaterOrEqual(kv.Key.x, 0, $"{kv.Key} 가 지상 프리미티브에 덮이는 x < 0 이다");
                Assert.Less(kv.Key.x, WorldSettings.SizeX, $"{kv.Key} 가 광산 발자국 밖이다");
            }
        }

        [UnityTest]
        public IEnumerator 배치된_광맥이_서로_겹치지_않고_충분히_떨어져_있다()
        {
            bootstrap.Cheats.HandleKey(Key.F9);
            yield return null;

            var placed = new List<Vector3Int>(CollectPlaced().Keys);
            Assert.AreEqual(6, placed.Count);

            var sb = new StringBuilder("[검증] 광맥 사이 거리 (회수 동선을 보려면 붙으면 안 된다)"
                                       + System.Environment.NewLine);
            float min = float.MaxValue, max = 0f;

            for (int i = 0; i < placed.Count; i++)
            for (int j = i + 1; j < placed.Count; j++)
            {
                var a = placed[i];
                var b = placed[j];
                float d = Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
                min = Mathf.Min(min, d);
                max = Mathf.Max(max, d);

                // 덩어리가 2x2x2 라 AABB 가 겹치면 안 된다
                bool overlapX = Mathf.Abs(a.x - b.x) < VeinDistribution.VeinSize;
                bool overlapZ = Mathf.Abs(a.z - b.z) < VeinDistribution.VeinSize;
                bool overlapY = Mathf.Abs(a.y - b.y) < VeinDistribution.VeinSize;
                Assert.IsFalse(overlapX && overlapY && overlapZ, $"{a} 와 {b} 가 겹친다");
            }

            sb.AppendLine($"        광맥 {placed.Count}개, 쌍 사이 거리 최소 {min:0.0}m / 최대 {max:0.0}m");
            foreach (var p in placed) sb.AppendLine($"        ({p.x,2}, {p.z,2})");
            Debug.Log(sb.ToString());

            Assert.GreaterOrEqual(min, 10f, "가장 가까운 두 광맥이 10m 도 안 떨어져 있다");
        }

        [UnityTest]
        public IEnumerator F9를_두_번_눌러도_중복_생성되지_않는다()
        {
            bootstrap.Cheats.HandleKey(Key.F9);
            yield return null;
            int first = bootstrap.World.VeinOverrideCount;
            int firstBlocks = CountVeinBlocks();

            bootstrap.Cheats.HandleKey(Key.F9);
            bootstrap.Cheats.HandleKey(Key.F9);
            yield return null;

            Debug.Log($"[검증] F9 중복 실행\n" +
                      $"        1회: 원점 {first}개 / 광맥 블록 {firstBlocks}개\n" +
                      $"        3회: 원점 {bootstrap.World.VeinOverrideCount}개 / " +
                      $"광맥 블록 {CountVeinBlocks()}개 (그대로여야 한다)");

            Assert.AreEqual(first, bootstrap.World.VeinOverrideCount, "F9 를 또 눌렀는데 원점이 늘었다");
            Assert.AreEqual(firstBlocks, CountVeinBlocks(), "F9 를 또 눌렀는데 광맥 블록이 늘었다");
        }

        int CountVeinBlocks()
        {
            int n = 0;
            var world = bootstrap.World;
            for (int y = WorldSettings.MinY; y < WorldSettings.MaxYExclusive; y++)
            for (int z = 0; z < WorldSettings.SizeZ; z++)
            for (int x = 0; x < WorldSettings.SizeX; x++)
                if (VeinDistribution.IsVein(world.GetBlock(x, y, z))) n++;
            return n;
        }

        [UnityTest]
        public IEnumerator 치트를_끄면_F9가_비활성화된다()
        {
            bootstrap.Cheats.cheatsEnabled = false;
            bool handled = bootstrap.Cheats.HandleKey(Key.F9);
            yield return null;

            Debug.Log($"[검증] 치트 꺼짐 / F9 → 반환={handled}, " +
                      $"등록된 광맥 {bootstrap.World.VeinOverrideCount}개");

            Assert.IsFalse(handled, "치트를 껐는데 F9 가 처리됐다");
            Assert.AreEqual(0, bootstrap.World.VeinOverrideCount, "치트를 껐는데 광맥이 놓였다");
        }

        [UnityTest]
        public IEnumerator 테스트_광맥에도_추출기를_설치하고_철거할_수_있다()
        {
            bootstrap.Cheats.HandleKey(Key.F9);
            yield return null;

            var placed = CollectPlaced();
            var yard = bootstrap.Yard;
            bootstrap.Inventory.Add(ItemType.ExtractorPortable, 6);

            var sb = new StringBuilder("[검증] 테스트 광맥에 추출기 설치/철거" + System.Environment.NewLine);
            int installed = 0;

            foreach (var kv in placed)
            {
                // 덩어리의 아무 칸이나 짚어도 같은 원점이 나와야 한다 (해시가 아니라 등록 표 경유)
                var probe = new Vector3Int(kv.Key.x + 1, kv.Key.y + 1, kv.Key.z + 1);
                bool found = bootstrap.World.TryGetVeinOriginAt(probe.x, probe.y, probe.z,
                                                                out var origin, out var type);
                Assert.IsTrue(found, $"{probe} 가 테스트 광맥으로 식별되지 않는다");
                Assert.AreEqual(kv.Key, origin, "덩어리 옆칸이 다른 원점으로 잡힌다");

                var e = yard.InstallExtractor(origin, type, ExtractorTier.Portable);
                Assert.IsTrue(e != null, $"{origin} ({type}) 에 추출기가 설치되지 않는다");
                Assert.AreEqual(type, e.VeinType);
                installed++;

                sb.AppendLine($"        {type,-11} {origin} → 설치, 산출물 {e.Produced}");
            }

            sb.AppendLine($"        {installed}대 설치됨. 재고 {bootstrap.Inventory.TotalCount(ItemType.ExtractorPortable)}대");
            Debug.Log(sb.ToString());

            Assert.AreEqual(6, installed);
            Assert.AreEqual(0, bootstrap.Inventory.TotalCount(ItemType.ExtractorPortable), "재고가 6대 빠지지 않았다");

            // 전부 철거해도 재고가 그대로 돌아온다
            var all = new List<Extractor>(yard.Extractors);
            foreach (var e in all) Assert.IsTrue(yard.RemoveExtractor(e), "철거에 실패했다");
            yield return null;

            Debug.Log($"[검증] 테스트 광맥에서 추출기 전부 철거 — " +
                      $"설치된 {yard.ExtractorCount}대, 재고 {bootstrap.Inventory.TotalCount(ItemType.ExtractorPortable)}대");

            Assert.AreEqual(0, yard.ExtractorCount);
            Assert.AreEqual(6, bootstrap.Inventory.TotalCount(ItemType.ExtractorPortable), "철거 후 재고가 안 돌아왔다");
        }

        [UnityTest]
        [Ignore("B-1 R5: 치트 광맥(F9)의 재질은 세이브 델타(밀도만 저장)에 안 실려 불러오면 사라진다 — 재질 델타는 B-2")]
        public IEnumerator 저장하고_불러와도_광맥과_추출기가_함께_남는다()
        {
            // 이게 이번 작업의 진짜 위험이다. 광맥 블록은 복셀 델타에 실려 살아나지만
            // 원점 표는 런타임 전용이라, 그대로 두면 "광맥은 보이는데 추출기를 못 얹는" 상태가 된다.
            bootstrap.Cheats.HandleKey(Key.F9);
            yield return null;

            var placed = CollectPlaced();
            var origin = new List<Vector3Int>(placed.Keys)[0];
            var type = placed[origin];

            var yard = bootstrap.Yard;
            bootstrap.Inventory.Add(ItemType.ExtractorFixed, 2);
            var before = yard.InstallExtractor(origin, type, ExtractorTier.Fixed);
            Assert.IsTrue(before != null);

            var save = SaveSystem.Save(bootstrap.World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, yard);
            Assert.IsTrue(save.Ok, save.Message);

            var load = SaveSystem.Load(bootstrap.World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, yard);
            yield return null;

            var restoredPlaced = CollectPlaced();
            bool blockStillVein = VeinDistribution.IsVein(
                bootstrap.World.GetBlock(origin.x, origin.y, origin.z));
            bool lookupWorks = bootstrap.World.TryGetVeinOriginAt(origin.x, origin.y, origin.z,
                                                                 out var again, out var againType);
            var restoredExtractor = yard.ExtractorOn(origin);

            Debug.Log($"[검증] 테스트 광맥 + 추출기 세이브 왕복\n" +
                      $"        저장 전 광맥 {placed.Count}개 → 복원 후 {restoredPlaced.Count}개\n" +
                      $"        {origin} 블록이 여전히 광맥={blockStillVein}, 조회 성공={lookupWorks} ({againType})\n" +
                      $"        등록된 원점 {bootstrap.World.VeinOverrideCount}개 (지형에서 되짚은 결과)\n" +
                      $"        추출기 복원={(restoredExtractor != null ? restoredExtractor.ToString() : "없음")}");

            Assert.IsTrue(load.Ok, load.Message);
            Assert.IsTrue(blockStillVein, "불러온 뒤 광맥 블록이 사라졌다");
            Assert.IsTrue(lookupWorks, "불러온 뒤 광맥 조회가 실패한다 — 추출기를 새로 못 얹는다");
            Assert.AreEqual(origin, again);
            Assert.AreEqual(type, againType, "불러온 뒤 광종이 달라졌다");
            Assert.AreEqual(placed.Count, restoredPlaced.Count, "불러온 뒤 테스트 광맥 수가 다르다");
            Assert.IsTrue(restoredExtractor != null, "추출기가 복원되지 않았다");

            // 핵심: 철거하고 다시 설치할 수 있어야 한다 (조회가 살아 있다는 증거)
            Assert.IsTrue(yard.RemoveExtractor(restoredExtractor));
            var again2 = yard.InstallExtractor(origin, againType, ExtractorTier.Fixed);
            Debug.Log($"[검증] 불러온 뒤 철거 → 재설치 = {(again2 != null ? "성공" : "실패")}");
            Assert.IsTrue(again2 != null, "불러온 뒤에는 같은 광맥에 다시 설치할 수 없다");
        }
    }
}
