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

        /// <summary>
        /// 지금 월드에 손으로 놓인 광맥들의 원점 → 종류. **지형 재질 표본**에서 시작한다(광맥 재질인데 자연 광맥(해시)이 아닌 표본) —
        /// 원점 표만 읽으면 재질 델타가 깨져도 런타임 표만 살아 있어 불러오기 시험이 거짓 통과한다. 원점은 그 표본의 칸을 표에 물어 얻는다.
        /// </summary>
        Dictionary<Vector3Int, BlockType> CollectPlaced()
        {
            var world = bootstrap.World;
            var found = new Dictionary<Vector3Int, BlockType>();

            ForEachPlacedVeinSample(world, (x, y, z) =>
            {
                if (!world.TryGetVeinOriginAt(x, y, z, out var origin, out var type)) return;
                found[origin] = type;
            });
            return found;
        }

        /// <summary>광맥 재질이면서 자연 광맥(해시가 아는 칸)이 아닌 표본마다 그 표본의 1m 칸 좌표로 부른다.</summary>
        static void ForEachPlacedVeinSample(VoxelWorld world, System.Action<int, int, int> visit)
        {
            var material = world.Field.Material;
            for (int j = 0; j < DensityField.SY; j++)
            for (int k = 0; k < DensityField.SZ; k++)
            for (int i = 0; i < DensityField.SX; i++)
            {
                if (!VeinDistribution.IsVein((BlockType)material[DensityField.Index(i, j, k)])) continue;
                int x = i / WorldSettings.SamplesPerMeter, y = WorldSettings.MinY + j / WorldSettings.SamplesPerMeter, z = k / WorldSettings.SamplesPerMeter;
                // 자연 생성은 해시가 안다. 그게 아니면 손으로 놓은 것이다.
                if (VeinDistribution.TryGetVeinOrigin(x, y, z, world.seed, out _, out _)) continue;
                visit(x, y, z);
            }
        }

        /// <summary>손으로 놓인(자연이 아닌) 광맥 재질 표본 수. 광맥 하나는 6x6x6 = 216 표본이다.</summary>
        int CountPlacedVeinSamples()
        {
            int n = 0;
            ForEachPlacedVeinSample(bootstrap.World, (x, y, z) => n++);
            return n;
        }

        const int SamplesPerVein = 216;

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
            int firstSamples = CountPlacedVeinSamples();

            bootstrap.Cheats.HandleKey(Key.F9);
            bootstrap.Cheats.HandleKey(Key.F9);
            yield return null;

            Debug.Log($"[검증] F9 중복 실행\n" +
                      $"        1회: 원점 {first}개 / 치트 광맥 재질 표본 {firstSamples}개\n" +
                      $"        3회: 원점 {bootstrap.World.VeinOverrideCount}개 / " +
                      $"치트 광맥 재질 표본 {CountPlacedVeinSamples()}개 (그대로여야 한다)");

            Assert.AreEqual(first, bootstrap.World.VeinOverrideCount, "F9 를 또 눌렀는데 원점이 늘었다");
            Assert.AreEqual(firstSamples, CountPlacedVeinSamples(), "F9 를 또 눌렀는데 광맥 재질 표본이 늘었다");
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
        public IEnumerator F9_광맥은_재질만_바꾼다_밀도_델타는_0이고_재질_델타는_광맥_수_곱하기_216이다()
        {
            // 치트 광맥은 지형 생성 규칙 밖에서 바뀐 재질이다 — 세이브가 재질 델타로 실어야 한다.
            // 옛 PlaceVein(Full 쓰기)은 지표 윗줄 6x6 밀도도 바꿨다. 지금은 재질만이다.
            Assert.AreEqual(0, VoxelDelta.Encode(bootstrap.World).ChangedMaterialSamples, "치트 전에 재질 델타가 있다");
            bootstrap.Cheats.HandleKey(Key.F9);
            yield return null;

            var delta = VoxelDelta.Encode(bootstrap.World);
            Debug.Log($"[검증] F9 6광맥의 세이브 델타 — 밀도 {delta.ChangedSamples}표본, 재질 {delta.ChangedMaterialSamples}표본 / {delta.ChangedMaterialChunks}청크, " +
                      $"재질 압축 전 {delta.MaterialRawBytes}B → 후 {delta.MaterialBytes.Length}B");
            Assert.AreEqual(0, delta.ChangedSamples, "F9 가 밀도를 바꿨다 (재질 전용이어야 한다)");
            Assert.AreEqual(6 * SamplesPerVein, delta.ChangedMaterialSamples, "재질 델타가 6 x 216 표본이 아니다");
            Assert.AreEqual(6 * SamplesPerVein, CountPlacedVeinSamples(), "필드의 치트 광맥 재질 표본이 6 x 216 이 아니다");
        }

        [UnityTest]
        public IEnumerator F9_광맥_위_추출기_자리는_지표_칸이라_바닥이_평평하다()
        {
            // 광맥 윗면이 정확히 지표(y=0)에 놓여야 추출기 자리(원점+(1,3,1))의 바닥 판정이 평평으로 나온다 (옛 방식은 +8cm 솟았다).
            bootstrap.Cheats.HandleKey(Key.F9);
            yield return null;

            var placed = CollectPlaced();
            Assert.AreEqual(6, placed.Count);
            var sb = new StringBuilder("[검증] F9 광맥 위 추출기 자리 판정" + System.Environment.NewLine);
            foreach (var kv in placed)
            {
                var cell = Extractor.CellOf(kv.Key);
                var verdict = PlacementGround.Evaluate(bootstrap.World.Field, cell, out float dev);
                sb.AppendLine($"        {kv.Value,-11} 원점 {kv.Key} → 칸 {cell}: {verdict} (바닥 어긋남 {dev:0.0000}m)");
                Assert.AreEqual(PlacementGround.Verdict.Ok, verdict, $"{kv.Key} 광맥 위 추출기 자리가 설치 판정을 못 넘는다 (어긋남 {dev:0.0000}m)");
            }
            Debug.Log(sb.ToString());
        }

        [UnityTest]
        public IEnumerator 저장하고_불러와도_광맥과_추출기가_함께_남는다()
        {
            // 이게 이번 작업의 진짜 위험이다. 광맥 재질은 재질 델타에 실려 살아나지만
            // 원점 표는 런타임 전용이라, 그대로 두면 "광맥은 보이는데 추출기를 못 얹는" 상태가 된다 — 세이브가 표도 따로 저장한다.
            // 지형을 처음 상태로 되돌려(광맥·표가 전부 사라진다) 불러오기가 두 가지를 다 되살리는지 본다.
            bootstrap.Cheats.HandleKey(Key.F9);
            yield return null;

            var placed = CollectPlaced();
            Assert.AreEqual(6, placed.Count);
            Assert.AreEqual(6 * SamplesPerVein, CountPlacedVeinSamples());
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
            Assert.AreEqual(6 * SamplesPerVein, save.ChangedMaterialSamples, "저장 보고의 재질 표본 수가 다르다");

            // 망친다: 월드를 처음 상태로 다시 만든다 — 치트 광맥 재질도, 원점 표도 사라진다 (Generate 가 표를 비운다).
            bootstrap.World.Generate();
            Assert.AreEqual(0, CollectPlaced().Count, "무대: 광맥이 안 사라졌다");
            Assert.AreEqual(0, bootstrap.World.VeinOverrideCount, "무대: 표가 안 비워졌다");

            var load = SaveSystem.Load(bootstrap.World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, yard);
            yield return null;

            var restoredPlaced = CollectPlaced();
            int veinSamples = CountPlacedVeinSamples();
            bool lookupWorks = bootstrap.World.TryGetVeinOriginAt(origin.x, origin.y, origin.z,
                                                                 out var again, out var againType);
            var restoredExtractor = yard.ExtractorOn(origin);

            Debug.Log($"[검증] 테스트 광맥 + 추출기 세이브 왕복 (v{SaveFormat.CurrentVersion})\n" +
                      $"        저장 전 광맥 {placed.Count}개 → 복원 후 {restoredPlaced.Count}개, 광맥 재질 표본 {veinSamples}개 (6 x 216)\n" +
                      $"        {origin} 조회 성공={lookupWorks} ({againType})\n" +
                      $"        등록된 원점 {bootstrap.World.VeinOverrideCount}개 (세이브의 원점 표에서 복원 {load.RestoredVeinOverrides}개), 재질 표본 복원 {load.RestoredMaterialSamples}개\n" +
                      $"        추출기 복원={(restoredExtractor != null ? restoredExtractor.ToString() : "없음")}");

            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(6 * SamplesPerVein, veinSamples, "불러온 뒤 광맥 재질 표본이 6 x 216 이 아니다 (재질 델타가 안 복원됐다)");
            Assert.AreEqual(6, load.RestoredVeinOverrides);
            Assert.AreEqual(6, bootstrap.World.VeinOverrideCount, "불러온 뒤 원점 표가 다시 안 세워졌다");
            Assert.IsTrue(lookupWorks, "불러온 뒤 광맥 조회가 실패한다 — 추출기를 새로 못 얹는다");
            Assert.AreEqual(origin, again);
            Assert.AreEqual(type, againType, "불러온 뒤 광종이 달라졌다");
            Assert.AreEqual(placed.Count, restoredPlaced.Count, "불러온 뒤 테스트 광맥 수가 다르다");
            foreach (var kv in placed)
            {
                Assert.IsTrue(restoredPlaced.TryGetValue(kv.Key, out var t), $"{kv.Key} 광맥이 복원되지 않았다");
                Assert.AreEqual(kv.Value, t, $"{kv.Key} 광종이 달라졌다");
            }
            Assert.IsTrue(restoredExtractor != null, "추출기가 복원되지 않았다");

            // 핵심: 철거하고 다시 설치할 수 있어야 한다 (조회가 살아 있다는 증거)
            Assert.IsTrue(yard.RemoveExtractor(restoredExtractor));
            var again2 = yard.InstallExtractor(origin, againType, ExtractorTier.Fixed);
            Debug.Log($"[검증] 불러온 뒤 철거 → 재설치 = {(again2 != null ? "성공" : "실패")}");
            Assert.IsTrue(again2 != null, "불러온 뒤에는 같은 광맥에 다시 설치할 수 없다");
        }

        [UnityTest]
        public IEnumerator 원점_표가_재질과_안_맞는_세이브는_그_항목만_건너뛰고_나머지는_복원한다()
        {
            // 표(veinOverrides)가 추출기 설치를 승인하는 유일한 근거라, 복원된 재질과 안 맞는 항목은 받지 않는다.
            bootstrap.Cheats.HandleKey(Key.F9);
            yield return null;
            var placed = CollectPlaced();
            Assert.AreEqual(6, placed.Count);

            Assert.IsTrue(SaveSystem.Save(bootstrap.World, bootstrap.PlayerController.transform, bootstrap.PlayerController, bootstrap.Inventory,
                                          bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, bootstrap.Cart, bootstrap.Yard).Ok);
            Assert.IsTrue(SaveSystem.Read(out var file, savePath).Ok);
            Assert.AreEqual(6, file.veinOverrides.Length);

            // 한 항목은 광맥이 없는 곳(자연 광맥 아닌 평범한 지층)을, 한 항목은 광맥이 아닌 종류를 가리키게 고친다.
            file.veinOverrides[0].x = 5; file.veinOverrides[0].z = 5;    // 재질이 광맥이 아닌 자리
            file.veinOverrides[1].type = (int)BlockType.Dirt;           // 광맥 종류가 아니다
            File.WriteAllText(savePath, JsonUtility.ToJson(file, prettyPrint: true));

            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("치트 광맥 원점"));
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("치트 광맥 원점"));
            var load = SaveSystem.Load(bootstrap.World, bootstrap.PlayerController.transform, bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, bootstrap.Cart, bootstrap.Yard);
            yield return null;

            Debug.Log($"[검증] 원점 표 항목 2개를 어긋나게 고친 파일 불러오기 → 복원 {load.RestoredVeinOverrides}개 / 표 {bootstrap.World.VeinOverrideCount}개");
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(4, load.RestoredVeinOverrides);
            Assert.AreEqual(4, bootstrap.World.VeinOverrideCount);
        }

        // ── 입구 확장(F7)과 함께 쓰기 ──

        [UnityTest]
        public IEnumerator F9는_입구_문_자리를_피해_놓이고_6개가_그대로_배치된다()
        {
            // 첫 자리 (16,31) 은 끝 벽 1m 뒤라 3단계 문(x 14.5~18.5, y -5~-1.5, z 30~33)의 천장을 걸친다 — 비켜 놓여야 한다.
            bootstrap.Cheats.HandleKey(Key.F9);
            yield return null;

            var placed = CollectPlaced();
            var door = EntranceStages.DigBounds(EntranceStages.Last);
            var sb = new StringBuilder($"[검증] F9 광맥과 입구 문 (3단계 문 상자 {door.min} ~ {door.max})\n");
            foreach (var kv in placed)
            {
                var box = new Bounds();
                box.SetMinMax(new Vector3(kv.Key.x, kv.Key.y, kv.Key.z), kv.Key + Vector3.one * VeinDistribution.VeinSize);
                bool overlap = door.Intersects(box);
                sb.AppendLine($"        {kv.Value,-11} 원점 {kv.Key} 문과 겹침 {overlap}");
                Assert.IsFalse(overlap, $"{kv.Key} 의 광맥이 입구 문 상자와 겹친다");
            }
            Debug.Log(sb.ToString());
            Assert.AreEqual(6, placed.Count, "문을 피하느라 광맥 6개가 다 놓이지 못했다");
        }

        [UnityTest]
        public IEnumerator F9를_먼저_눌러도_F7이_입구를_판다_F7_뒤에_F9를_눌러도_문이_안_메워진다()
        {
            // 순서 1: F9 → F7 (광맥이 먼저 있어도 입구 확장이 "광맥이 있어서" 로 거부되지 않는다)
            var cheats = bootstrap.Cheats;
            var world = bootstrap.World;
            cheats.HandleKey(Key.F9);
            cheats.HandleKey(Key.F7);
            world.FlushDirtyChunks();
            Debug.Log($"[검증] F9 → F7: 입구 {world.EntranceStage}단계, 치트 광맥 {world.VeinOverrideCount}개");
            Assert.AreEqual(3, world.EntranceStage, "F9 로 광맥이 놓인 뒤 F7 이 입구를 못 팠다");
            Assert.AreEqual(6, world.VeinOverrideCount);
            yield return null;

            // 순서 2: 새 월드에서 F7 → F9 (입구를 판 뒤 F9 가 문을 광맥으로 메우지 않는다)
            world.Generate();
            Assert.AreEqual(1, world.EntranceStage);
            Assert.AreEqual(0, world.VeinOverrideCount);
            cheats.HandleKey(Key.F7);
            Assert.AreEqual(3, world.EntranceStage);
            var doorOnly = (ushort[])world.Field.Density.Clone();
            cheats.HandleKey(Key.F9);

            // 문 상자 안 표본은 F9 가 하나도 안 건드렸다 (F9 는 문 상자 바깥의 표본만 올린다)
            var door = EntranceStages.DigBounds(EntranceStages.Last);
            int changedInDoor = 0;
            for (int j = 0; j < DensityField.SY; j++)
            for (int k = 0; k < DensityField.SZ; k++)
            for (int i = 0; i < DensityField.SX; i++)
            {
                var c = new Vector3(WorldSettings.SampleCenter(i), WorldSettings.SampleCenterY(j), WorldSettings.SampleCenter(k));
                if (!door.Contains(c)) continue;
                int n = DensityField.Index(i, j, k);
                if (world.Field.Density[n] != doorOnly[n]) changedInDoor++;
            }
            Debug.Log($"[검증] F7 → F9: 문 상자 안에서 F9 가 바꾼 표본 {changedInDoor}개, 치트 광맥 {world.VeinOverrideCount}개");
            Assert.AreEqual(6, world.VeinOverrideCount);
            Assert.AreEqual(0, changedInDoor, "F9 가 입구 문 안을 광맥으로 메웠다");
        }
    }
}
