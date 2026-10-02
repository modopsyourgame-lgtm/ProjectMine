using System.Collections;
using System.IO;
using System.Text;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Player;
using ProjectMine.Save;
using ProjectMine.Voxel;
using ProjectMine.UI;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 2a 추출기 / 상자. 설치·산출·회수·판매·세이브를 실제 부트스트랩 위에서 확인한다.
    /// </summary>
    public class MachineTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        string savePath;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            savePath = Path.Combine(Path.GetTempPath(),
                                    $"projectmine-machine-{Random.Range(100000, 999999)}.json");

            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            bootstrap.PlayerController.enabled = false;
            bootstrap.Miner.enabled = false;
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
            bootstrap.Yard.enabled = false;   // 추출기 진행을 테스트가 직접 굴린다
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

        /// <summary>월드에서 광맥 하나를 찾는다. 없으면 테스트를 세운다.</summary>
        bool FindVein(out Vector3Int origin, out BlockType type, int minDepth = 0)
        {
            var world = bootstrap.World;
            for (int y = -1; y >= WorldSettings.MinY; y--)
            {
                if (WorldSettings.DepthOf(y) < minDepth) continue;
                for (int z = 0; z < WorldSettings.SizeZ; z++)
                for (int x = 0; x < WorldSettings.SizeX; x++)
                {
                    if (!VeinDistribution.IsVein(world.GetBlock(x, y, z))) continue;
                    if (!VeinDistribution.TryGetVeinOrigin(x, y, z, world.seed, out origin, out type)) continue;
                    // 추출기가 서는 칸(광맥 윗면 정중앙 위)을 파낸다 — 파기 전엔 흙·돌이라 설치가 거부된다.
                    // 그 칸이 다른 광맥 블록이면 게임에서도 설치 불가이므로 그 광맥은 건너뛴다.
                    var c = Extractor.CellOf(origin);
                    if (c.y < 0 && WorldSettings.InBounds(c.x, c.y, c.z))
                    {
                        if (VeinDistribution.IsVein(world.GetBlock(c.x, c.y, c.z))) continue;
                        world.SetBlock(c.x, c.y, c.z, BlockType.Air);
                    }
                    return true;
                }
            }
            origin = default; type = BlockType.Air;
            return false;
        }

        // --- 설치 ---

        [UnityTest]
        public IEnumerator 광맥_하나에_추출기가_두_대_설치되지_않는다()
        {
            Assert.IsTrue(FindVein(out var origin, out var type), "월드에 광맥이 없다");
            var yard = bootstrap.Yard;
            bootstrap.Inventory.Add(ItemType.ExtractorPortable, 3);

            var first = yard.InstallExtractor(origin, type, ExtractorTier.Portable);
            var second = yard.InstallExtractor(origin, type, ExtractorTier.Portable);

            // 같은 덩어리의 다른 칸을 짚어도 같은 광맥이라 막혀야 한다
            var otherCell = new Vector3Int(origin.x + 1, origin.y + 1, origin.z + 1);
            VeinDistribution.TryGetVeinOrigin(otherCell.x, otherCell.y, otherCell.z,
                                              bootstrap.World.seed, out var sameOrigin, out _);
            var third = yard.InstallExtractor(sameOrigin, type, ExtractorTier.Portable);
            yield return null;

            Debug.Log($"[검증] 광맥 {origin} ({type}) 에 추출기 중복 설치\n" +
                      $"        1회차={(first != null ? "설치됨" : "거부")} / " +
                      $"2회차={(second != null ? "설치됨" : "거부")} / " +
                      $"덩어리 옆칸 경유 3회차={(third != null ? "설치됨" : "거부")}\n" +
                      $"        옆칸 {otherCell} → 원점 {sameOrigin} (같은 광맥으로 식별)\n" +
                      $"        설치된 추출기 {yard.ExtractorCount}대, 남은 재고 {bootstrap.Inventory.TotalCount(ItemType.ExtractorPortable)}대");

            Assert.IsTrue(first != null, "첫 설치가 실패했다");
            Assert.IsTrue(second == null, "같은 광맥에 두 대가 설치됐다");
            Assert.IsTrue(third == null, "덩어리 옆칸을 짚어 두 대가 설치됐다");
            Assert.AreEqual(origin, sameOrigin, "덩어리 안 다른 칸이 다른 광맥으로 잡힌다");
            Assert.AreEqual(1, yard.ExtractorCount);
            Assert.AreEqual(2, bootstrap.Inventory.TotalCount(ItemType.ExtractorPortable), "재고가 한 대만 빠져야 한다");
        }

        [UnityTest]
        public IEnumerator 재고가_없으면_설치되지_않고_철거하면_돌아온다()
        {
            Assert.IsTrue(FindVein(out var origin, out var type));
            var yard = bootstrap.Yard;

            var none = yard.InstallExtractor(origin, type, ExtractorTier.Large);
            Assert.IsTrue(none == null, "재고가 없는데 설치됐다");

            bootstrap.Inventory.Add(ItemType.ExtractorLarge, 1);
            var placed = yard.InstallExtractor(origin, type, ExtractorTier.Large);
            Assert.IsTrue(placed != null);
            Assert.AreEqual(0, bootstrap.Inventory.TotalCount(ItemType.ExtractorLarge));

            bool removed = yard.RemoveExtractor(placed);
            yield return null;

            Debug.Log($"[검증] 재고 판정과 철거 회수\n" +
                      $"        재고 0에서 설치 시도 → 거부\n" +
                      $"        재고 1 → 설치 후 재고 {0}, 설치된 {1}대\n" +
                      $"        철거 결과={removed}, 재고 {bootstrap.Inventory.TotalCount(ItemType.ExtractorLarge)}대, " +
                      $"설치된 {yard.ExtractorCount}대");

            Assert.IsTrue(removed);
            Assert.AreEqual(1, bootstrap.Inventory.TotalCount(ItemType.ExtractorLarge), "철거했는데 재고로 안 돌아왔다");
            Assert.AreEqual(0, yard.ExtractorCount);
            Assert.IsFalse(yard.HasExtractorOn(origin), "철거했는데 광맥이 아직 점유 중이다");
        }

        // --- 산출 ---

        [UnityTest]
        public IEnumerator 추출기_산출_속도가_의도한_값과_맞는다()
        {
            Assert.IsTrue(FindVein(out var origin, out var type));
            var yard = bootstrap.Yard;

            var sb = new StringBuilder("[검증] 티어별 산출 속도 (시간을 직접 밀어 확인)" + System.Environment.NewLine);
            sb.AppendLine("        티어        초당      개당초    60초 산출   기대");
            sb.AppendLine("        ------------------------------------------------");

            foreach (var tier in new[] { ExtractorTier.Portable, ExtractorTier.Fixed, ExtractorTier.Large })
            {
                bootstrap.Inventory.Add(ItemDatabase.ItemOf(tier), 1);
                var e = yard.InstallExtractor(origin, type, tier);
                Assert.IsTrue(e != null, $"{tier} 설치 실패");

                // 60초를 0.1초 단위로 민다. 프레임에 기대지 않는다.
                for (int i = 0; i < 600; i++) e.Tick(0.1f);

                float rate = ExtractorSpec.ItemsPerSecond(tier);
                int expected = Mathf.FloorToInt(rate * 60f);
                int actual = e.Inventory.TotalCount();

                sb.AppendLine($"        {ExtractorSpec.DisplayName(tier),-10} {rate,6:0.000} " +
                              $"{ExtractorSpec.SecondsPerItem(tier),9:0.#}초 {actual,10}개 {expected,7}개");
                Assert.AreEqual(expected, actual, $"{tier} 의 60초 산출이 기대와 다르다");

                yard.RemoveExtractor(e);
            }
            Debug.Log(sb.ToString());
            yield return null;
        }

        /// <summary>
        /// **실제 프레임으로** 산출 속도를 잰다.
        ///
        /// Tick 을 직접 부르는 테스트는 이중 구동을 못 잡는다. 실제로 Extractor.Update 와
        /// MachineYard.Update 가 둘 다 Tick 을 불러 모든 추출기가 2배로 돌던 버그가 있었고,
        /// Tick 을 손으로 부르는 테스트 전부가 그걸 통과시켰다.
        /// 그래서 여기서는 Yard 를 켜고 프레임을 돌린다.
        /// </summary>
        [UnityTest]
        public IEnumerator 실제_프레임으로_돌려도_산출_속도가_두_배가_되지_않는다()
        {
            Assert.IsTrue(FindVein(out var origin, out var type));
            var yard = bootstrap.Yard;
            yard.enabled = true;   // 실제 경로를 쓴다

            bootstrap.Inventory.Add(ItemType.ExtractorLarge, 1);
            var e = yard.InstallExtractor(origin, type, ExtractorTier.Large);
            Assert.IsTrue(e != null);

            // captureDeltaTime 이 1/60 로 고정돼 있으므로 프레임 수가 곧 시간이다.
            const int seconds = 30;
            int frames = seconds * 60;
            for (int i = 0; i < frames; i++) yield return null;

            float rate = ExtractorSpec.ItemsPerSecond(ExtractorTier.Large);
            int expected = Mathf.FloorToInt(rate * seconds);
            int actual = e.Inventory.TotalCount();

            Debug.Log($"[검증] 실제 프레임 {frames}회(= {seconds}초) 산출\n" +
                      $"        {ExtractorSpec.DisplayName(ExtractorTier.Large)} {rate:0.00}개/초 " +
                      $"→ 기대 {expected}개, 실제 {actual}개\n" +
                      $"        (2배로 돌면 {expected * 2}개가 나온다 — Tick 을 손으로 부르는 테스트는 이걸 못 잡는다)");

            Assert.AreEqual(expected, actual,
                            "프레임 기반 산출이 기대와 다르다. Update 가 두 곳에서 Tick 을 부르고 있지 않은지 보라");
            yard.enabled = false;
        }

        [UnityTest]
        public IEnumerator 인벤_100개에서_멈춘다()
        {
            Assert.IsTrue(FindVein(out var origin, out var type));
            var yard = bootstrap.Yard;
            bootstrap.Inventory.Add(ItemType.ExtractorLarge, 1);
            var e = yard.InstallExtractor(origin, type, ExtractorTier.Large);

            // 가득 채우고도 한참 더 돌린다
            float fillSeconds = ExtractorSpec.Capacity / ExtractorSpec.ItemsPerSecond(ExtractorTier.Large);
            for (int i = 0; i < Mathf.CeilToInt(fillSeconds * 3f); i++) e.Tick(1f);
            yield return null;

            int after = e.Inventory.TotalCount();
            float progress = e.Progress01;

            // 하나 빼면 다시 돌아야 한다
            e.Inventory.Remove(e.Produced, 1);
            e.Tick(ExtractorSpec.SecondsPerItem(ExtractorTier.Large));
            int refilled = e.Inventory.TotalCount();

            Debug.Log($"[검증] 추출기 가득 참 처리 ({ExtractorSpec.DisplayName(ExtractorTier.Large)}, " +
                      $"광맥 {type})\n" +
                      $"        용량 {ExtractorSpec.Capacity}개 채우는 데 {fillSeconds:0}초 → 그 3배를 돌림\n" +
                      $"        결과 {after}개, 진행률 {progress:0.00} (가득 차면 진행이 쌓이면 안 된다)\n" +
                      $"        1개 빼고 {ExtractorSpec.SecondsPerItem(ExtractorTier.Large):0}초 → {refilled}개 (다시 돈다)\n" +
                      $"        {e}");

            Assert.AreEqual(ExtractorSpec.Capacity, after, "100개를 넘겼거나 못 채웠다");
            Assert.IsTrue(e.IsFull);
            Assert.AreEqual(ExtractorSpec.Capacity, refilled, "자리를 비웠는데 다시 안 돈다");
        }

        [UnityTest]
        public IEnumerator 추출기가_손_채굴보다_느리다()
        {
            // 기준: 대형이라도 손으로 캐는 것보다 느려야 한다.
            // 사용자가 준 기준값 0.83 은 블록/초, 추출기는 아이템/초라 단위가 다르다.
            // 플레이어에게 의미 있는 건 돈/초이므로 그쪽으로도 함께 본다.
            float handBlocksPerSecond =
                1f / BlockDatabase.BreakTime(BlockType.WeakStone, PickaxeTier.Wood);

            var sb = new StringBuilder("[검증] 추출기 vs 손 채굴" + System.Environment.NewLine);
            sb.AppendLine($"        기준(블록/초): 깊이 5 나무 곡괭이 = {handBlocksPerSecond:0.00} 블록/초");
            foreach (var tier in new[] { ExtractorTier.Portable, ExtractorTier.Fixed, ExtractorTier.Large })
            {
                float rate = ExtractorSpec.ItemsPerSecond(tier);
                sb.AppendLine($"        {ExtractorSpec.DisplayName(tier),-10} {rate:0.000} 개/초 " +
                              $"→ 기준의 {rate / handBlocksPerSecond * 100f:0.0}%");
                Assert.Less(rate, handBlocksPerSecond, $"{tier} 이 손 채굴 블록 속도보다 빠르다");
            }

            sb.AppendLine();
            sb.AppendLine("        돈/초 비교 (설치할 만한 깊이에서)");
            sb.AppendLine("        깊이  광종  손채굴/초   대형추출기/초   배수");
            var rows = new (int depth, ItemType item, float hand)[]
            {
                (5, ItemType.CopperOre, 3.32f),
                (20, ItemType.IronOre, 11.36f),
                (37, ItemType.GoldOre, 43.69f),
            };
            float large = ExtractorSpec.ItemsPerSecond(ExtractorTier.Large);
            foreach (var (depth, item, hand) in rows)
            {
                float money = large * PriceTable.SellPrice(item);
                sb.AppendLine($"        {depth,4}  {ItemDatabase.DisplayName(item),-4} {hand,9:0.00} " +
                              $"{money,14:0.00} {money / hand,6:0.00}배");
            }
            sb.AppendLine("        깊이 5 만 1을 넘는데, 이건 추출기가 아니라");
            sb.AppendLine("        얕은 층 손 채굴 자체가 나쁘다는 기존 문제다 (DEVLOG '깊이 3 최적지')");
            Debug.Log(sb.ToString());

            // 설치할 만한 깊이(20, 37)에서는 확실히 느려야 한다
            Assert.Less(large * PriceTable.SellPrice(ItemType.IronOre), 11.36f,
                        "깊이 20 에서 대형 추출기가 손 채굴보다 빠르다");
            Assert.Less(large * PriceTable.SellPrice(ItemType.GoldOre), 43.69f,
                        "깊이 37 에서 대형 추출기가 손 채굴보다 빠르다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 추출기_속도표가_SPEC_과_같다()
        {
            // 값 자체를 못 박는다. 다른 테스트는 전부 ItemsPerSecond 에서 기대값을 끌어오므로
            // 상수가 통째로 틀려도 안 걸린다. SPEC 11장 표와 어긋나면 여기서만 걸린다.
            var expected = new (ExtractorTier tier, float rate)[]
            {
                (ExtractorTier.Portable, 0.05f),
                (ExtractorTier.Fixed, 0.07f),
                (ExtractorTier.Large, 0.10f),
            };

            var sb = new StringBuilder("[검증] 추출기 속도표 (SPEC 11장)" + System.Environment.NewLine);
            sb.AppendLine("        티어        초당     개당초   100개 채우기   가격");
            foreach (var (tier, rate) in expected)
            {
                float actual = ExtractorSpec.ItemsPerSecond(tier);
                float fill = ExtractorSpec.Capacity / actual;
                sb.AppendLine($"        {ExtractorSpec.DisplayName(tier),-10} {actual,6:0.000} " +
                              $"{ExtractorSpec.SecondsPerItem(tier),8:0.0}초 " +
                              $"{fill / 60f,10:0.0}분 {PriceTable.ExtractorPrice(tier),8:N0}");
                Assert.AreEqual(rate, actual, 0.0001f, $"{tier} 산출 속도가 SPEC 과 다르다");
            }

            float portable = ExtractorSpec.ItemsPerSecond(ExtractorTier.Portable);
            float fixedRate = ExtractorSpec.ItemsPerSecond(ExtractorTier.Fixed);
            float large = ExtractorSpec.ItemsPerSecond(ExtractorTier.Large);
            sb.AppendLine($"        티어 간 배수: 휴대용→고정형 {fixedRate / portable:0.00}배, " +
                          $"고정형→대형 {large / fixedRate:0.00}배, 휴대용→대형 {large / portable:0.00}배");
            Debug.Log(sb.ToString());

            // 티어 사이에 실제 격차가 있어야 한다. 위가 대형(손 채굴)에 막혀 있어서
            // 폭이 2배로 제한되므로, 두 계단을 등비로 갈랐다.
            Assert.Greater(fixedRate, portable, "고정형이 휴대용보다 빠르지 않다");
            Assert.Greater(large, fixedRate, "대형이 고정형보다 빠르지 않다");
            Assert.Greater(fixedRate / portable, 1.3f, "휴대용과 고정형의 차이가 없다시피 하다");
            Assert.Greater(large / fixedRate, 1.3f, "고정형과 대형의 차이가 없다시피 하다");
            yield return null;
        }

        // --- 상자 ---

        [UnityTest]
        public IEnumerator 상자를_설치하고_철거한다()
        {
            var yard = bootstrap.Yard;
            Assert.IsTrue(yard.InstallBox(Vector3Int.zero) == null, "재고가 없는데 설치됐다");

            bootstrap.Inventory.Add(ItemType.StorageBox, 2);
            // 계곡 웅덩이 위에는 못 놓는다(물 위다). 평지로 옮긴다.
            var spot = new Vector3Int((int)SurfaceWorld.ValleyX + 12, 0, (int)SurfaceWorld.LaneZ + 3);
            var box = yard.InstallBox(spot);
            yield return null;

            Assert.IsTrue(box != null);
            box.Inventory.Add(ItemType.CopperOre, 350);

            Debug.Log($"[검증] 상자 설치/철거\n" +
                      $"        설치 위치 {spot}, 칸 수 {box.Inventory.SlotCount} (용량 {box.Inventory.Capacity:N0}개)\n" +
                      $"        재고 {bootstrap.Inventory.TotalCount(ItemType.StorageBox)}개, 설치된 {yard.BoxCount}개\n" +
                      $"        {box}");

            Assert.AreEqual(20, box.Inventory.SlotCount, "상자는 20칸이어야 한다");
            Assert.AreEqual(2000, box.Inventory.Capacity);
            Assert.AreEqual(1, bootstrap.Inventory.TotalCount(ItemType.StorageBox), "재고가 하나 빠져야 한다");

            Assert.IsTrue(yard.RemoveBox(box));
            Assert.AreEqual(2, bootstrap.Inventory.TotalCount(ItemType.StorageBox), "철거했는데 재고로 안 돌아왔다");
            Assert.AreEqual(0, yard.BoxCount);
        }

        [UnityTest]
        public IEnumerator 상점_앞_상자의_아이템도_판매된다()
        {
            var yard = bootstrap.Yard;
            bootstrap.Inventory.Add(ItemType.StorageBox, 1);

            // 멀리 두면 포함되지 않는다.
            // 광산 입구 트렌치(x 2~14)는 파여 있어서 지지 블록이 없다 — 안 판 상단면에 놓는다.
            var box = yard.InstallBox(new Vector3Int(30, 0, (int)SurfaceWorld.LaneZ));
            box.Inventory.Add(ItemType.IronOre, 12);
            bootstrap.Inventory.Add(ItemType.IronOre, 3);
            yield return null;
            int far = bootstrap.Shop.CountAvailable(ItemType.IronOre);

            // 상점 앞으로 옮기면 포함된다
            box.transform.position = bootstrap.Surface.ShopDoor + new Vector3(2f, 0.2f, 0f);
            yield return null;
            int near = bootstrap.Shop.CountAvailable(ItemType.IronOre);

            int expected = 15 * PriceTable.SellPrice(ItemType.IronOre);
            int payout = bootstrap.Shop.SellAll(ItemType.IronOre);

            Debug.Log($"[검증] 상점 앞 상자 포함 판매 (수레와 같은 규칙, 8m)\n" +
                      $"        상자가 멀 때 철 {far}개 / 상점 앞일 때 {near}개\n" +
                      $"        내 3 + 상자 12 → 판매액 {payout:N0} (기대 {expected:N0})\n" +
                      $"        판매 후 내 인벤 {bootstrap.Inventory.TotalCount(ItemType.IronOre)}개 / " +
                      $"상자 {box.Inventory.TotalCount(ItemType.IronOre)}개");

            Assert.AreEqual(3, far, "상자가 먼데 판매 대상에 들어갔다");
            Assert.AreEqual(15, near, "상점 앞 상자가 판매 대상에 안 들어갔다");
            Assert.AreEqual(expected, payout);
            Assert.AreEqual(0, box.Inventory.TotalCount(ItemType.IronOre), "상자가 안 비었다");
        }

        // --- 조준 안내 / 설치 조작 ---

        [UnityTest]
        public IEnumerator 광맥을_조준하면_설치_가능_안내가_뜬다()
        {
            Assert.IsTrue(FindVein(out var origin, out var type));
            var world = bootstrap.World;

            // 광맥 앞을 비워 조준할 수 있게 한다
            for (int dz = 1; dz <= 3; dz++)
                world.SetBlock(origin.x, origin.y, origin.z - dz, BlockType.Air);
            world.FlushDirtyChunks();

            bootstrap.Miner.enabled = true;
            bootstrap.Pickaxes.Restore(new[] { PickaxeTier.Steel }, PickaxeTier.Steel);

            // 안내에 "설치될 티어 이름" 이 나오므로 재고가 있어야 설치 문구가 뜬다.
            // 무엇이 설치될지는 이제 조준 문맥이 아니라 **핫바**가 정한다.
            bootstrap.Inventory.SetSlot(0, ItemType.ExtractorPortable, 1);
            bootstrap.Hotbar.Select(0);

            var player = bootstrap.PlayerController.transform;
            var cc = player.GetComponent<CharacterController>();
            Vector3 center = origin + new Vector3(0.5f, 0.5f, 0.5f);
            Vector3 stand = center + new Vector3(0f, 0f, -2.2f);
            bool was = cc.enabled;
            if (was) cc.enabled = false;
            player.position = stand - new Vector3(0f, bootstrap.PlayerController.EyeHeight, 0f);
            if (was) cc.enabled = true;
            player.rotation = Quaternion.identity;
            bootstrap.PlayerCamera.transform.rotation = Quaternion.LookRotation(center - stand, Vector3.up);
            yield return null;

            bootstrap.Miner.Tick(false, 0f);
            bootstrap.Interactor.UpdateBlockerNotice();
            yield return null;

            Debug.Log($"[검증] 광맥 조준 안내\n" +
                      $"        조준 블록 {bootstrap.Miner.TargetType} @ {bootstrap.Miner.TargetBlock}\n" +
                      $"        파괴 가능={bootstrap.Miner.TargetBreakable}, 사유={bootstrap.Miner.Blocker}\n" +
                      $"        표시=\"{bootstrap.Hud.BlockerText}\"");

            Assert.IsTrue(VeinDistribution.IsVein(bootstrap.Miner.TargetType), "광맥을 조준하지 못했다");
            Assert.IsFalse(bootstrap.Miner.TargetBreakable, "광맥이 파괴 가능으로 나온다");
            // 무엇이 설치될지 이름으로 나와야 한다 (최고 티어 자동 선택을 없앤 뒤로 바뀐 요구사항).
            StringAssert.Contains("휴대용 추출기", bootstrap.Hud.BlockerText, "설치될 티어 이름이 없다");
            StringAssert.Contains("Q", bootstrap.Hud.BlockerText, "설치 키 안내가 없다");
        }

        // --- 세이브 ---

        [UnityTest]
        public IEnumerator 저장하고_불러오면_추출기와_상자가_복원된다()
        {
            Assert.IsTrue(FindVein(out var origin, out var type));
            var yard = bootstrap.Yard;

            bootstrap.Inventory.Add(ItemType.ExtractorFixed, 1);
            bootstrap.Inventory.Add(ItemType.ExtractorLarge, 2);
            bootstrap.Inventory.Add(ItemType.StorageBox, 3);

            var extractor = yard.InstallExtractor(origin, type, ExtractorTier.Fixed);
            extractor.Inventory.Add(extractor.Produced, 41);

            var boxSpot = new Vector3Int((int)SurfaceWorld.ValleyX + 12, 0, (int)SurfaceWorld.LaneZ + 4);
            var box = yard.InstallBox(boxSpot, 55f);
            box.Inventory.Add(ItemType.GoldOre, 17);
            box.Inventory.Add(ItemType.GoldDust, 9);
            string boxBefore = box.Inventory.ToString();
            yield return null;

            var save = SaveSystem.Save(bootstrap.World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, yard);
            Assert.IsTrue(save.Ok, save.Message);

            // 전부 망가뜨린다
            yard.Clear();
            bootstrap.Inventory.Clear();   // 미설치 재고(인벤 아이템)도 같이 날린다
            yield return null;
            Assert.AreEqual(0, yard.ExtractorCount);

            var load = SaveSystem.Load(bootstrap.World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, yard);
            yield return null;

            var restored = yard.ExtractorOn(origin);
            var restoredBox = yard.BoxCount > 0 ? yard.Boxes[0] : null;

            Debug.Log($"[검증] 2a 설치물 세이브 왕복 (파일 버전 {SaveFormat.CurrentVersion})\n" +
                      $"        추출기: 광맥 {origin} ({type}) / {ExtractorSpec.DisplayName(ExtractorTier.Fixed)} / 내용물 41개\n" +
                      $"                복원 → {(restored != null ? restored.ToString() : "없음")}\n" +
                      $"        상자  : 저장 {boxBefore}\n" +
                      $"                복원 {(restoredBox != null ? restoredBox.Inventory.ToString() : "없음")}\n" +
                      $"        재고  : 고정형 {bootstrap.Inventory.TotalCount(ItemType.ExtractorFixed)} / " +
                      $"대형 {bootstrap.Inventory.TotalCount(ItemType.ExtractorLarge)} / 상자 {bootstrap.Inventory.TotalCount(ItemType.StorageBox)}\n" +
                      $"        {yard}");

            Assert.IsTrue(load.Ok, load.Message);
            Assert.IsTrue(restored != null, "추출기가 복원되지 않았다");
            Assert.AreEqual(ExtractorTier.Fixed, restored.Tier);
            Assert.AreEqual(type, restored.VeinType, "광맥 종류가 다르다");
            Assert.AreEqual(41, restored.Inventory.TotalCount(), "추출기 내용물이 복원되지 않았다");

            Assert.IsTrue(restoredBox != null, "상자가 복원되지 않았다");
            Assert.AreEqual(boxBefore, restoredBox.Inventory.ToString(), "상자 내용이 칸 단위로 복원되지 않았다");
            // 2b 부터 상자는 칸에 정렬된다. 칸 x 의 몸통 중심은 x + 0.5 다.
            Assert.AreEqual(boxSpot.x + 0.5f, restoredBox.transform.position.x, 0.05f);
            Assert.AreEqual(boxSpot, restoredBox.Cell, "복원된 상자의 칸이 다르다");
            Assert.AreEqual(55f, restoredBox.transform.eulerAngles.y, 0.5f, "상자 방향이 다르다");

            Assert.AreEqual(0, bootstrap.Inventory.TotalCount(ItemType.ExtractorFixed), "미설치 재고가 복원되지 않았다");
            Assert.AreEqual(2, bootstrap.Inventory.TotalCount(ItemType.ExtractorLarge));
            Assert.AreEqual(2, bootstrap.Inventory.TotalCount(ItemType.StorageBox));
        }

        [UnityTest]
        public IEnumerator 버전을_14로_올렸고_구버전_파일을_거부한다()
        {
            Assert.AreEqual(14, SaveFormat.CurrentVersion,
                            "B-1 밀도 지형(terrainDelta)이 들어왔으면 버전이 14여야 한다 (13: 언로더, 12: 저장고 상위 티어)");

            var save = SaveSystem.Save(bootstrap.World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, bootstrap.Yard);
            Assert.IsTrue(save.Ok);

            // 버전 문자열을 상수에서 끌어온다. "3" 을 손으로 적어 두면 버전을 올리는 순간
            // 치환이 아무 데도 안 맞아 **검사가 조용히 무력화된다** (실제로 3 -> 4 에서 그랬다).
            string current = $"\"version\": {SaveFormat.CurrentVersion}";
            string original = File.ReadAllText(savePath);
            StringAssert.Contains(current, original, "저장 파일에서 버전 줄을 못 찾았다");

            for (int old = 1; old < SaveFormat.CurrentVersion; old++)
            {
                File.WriteAllText(savePath, original.Replace(current, $"\"version\": {old}"));

                var report = SaveSystem.Read(out var file, savePath);
                Debug.Log($"[검증] 구버전({old}) 파일 거부 — {report.Status}: \"{report.Message}\"");
                Assert.AreEqual(LoadStatus.VersionMismatch, report.Status,
                                $"버전 {old} 파일을 그대로 읽으면 설치물 상태가 조용히 비어 버린다");
                Assert.IsNull(file);
            }
            File.WriteAllText(savePath, original);
            yield return null;
        }

        // --- UI ---

        [UnityTest]
        public IEnumerator 추출기_UI_버튼을_실제로_클릭하면_아이템이_나온다()
        {
            Assert.IsTrue(EventSystem.current != null, "씬에 EventSystem 이 없다");
            Assert.IsTrue(FindVein(out var origin, out var type));

            var yard = bootstrap.Yard;
            bootstrap.Inventory.Add(ItemType.ExtractorLarge, 1);
            var e = yard.InstallExtractor(origin, type, ExtractorTier.Large);
            e.Inventory.Add(e.Produced, 60);

            var view = bootstrap.MachineView;
            bootstrap.Interactor.SetMachineOpen(
                true, e.Inventory, ExtractorSpec.DisplayName(e.Tier), allowPut: false,
                visibleItems: new[] { e.Produced },
                status: () => $"{ExtractorSpec.RateText(e.Tier)}   " +
                              $"{ExtractorSpec.FillText(e.Tier, e.Inventory.TotalCount())}");
            yield return null;

            // 추출기는 꺼내기 전용이다. 빈 1칸에 엉뚱한 광석을 넣으면 영구히 멈추기 때문이다.
            // 회색으로 죽여 두는 게 아니라 **버튼 자체를 만들지 않는다.**
            Assert.IsFalse(view.AllowPut, "추출기 패널이 넣기를 허용한다");
            foreach (var t in new[] { ItemType.CopperOre, ItemType.IronOre,
                                      ItemType.GoldOre, ItemType.GoldDust })
            {
                Assert.IsNull(view.PutOneButton(t), $"{t} 넣기 버튼이 그려져 있다");
                Assert.IsNull(view.PutAllButton(t), $"{t} 전부 넣기 버튼이 그려져 있다");
                Assert.IsNull(view.TakeOneButton(t), $"{t} 개당 꺼내기 버튼이 남아 있다");
            }
            // 행도 산출 광종 하나뿐이다. 나머지 셋은 영원히 0이라 그릴 이유가 없다.
            Assert.AreEqual(1, view.RowCount, "추출기 패널에 관련 없는 행이 남아 있다");
            Assert.AreEqual(1, view.ButtonCount, "추출기 패널 버튼이 하나가 아니다");

            int before = bootstrap.Inventory.TotalCount(e.Produced);
            Click(view.TakeAllButton(e.Produced));
            yield return null;
            int afterOne = bootstrap.Inventory.TotalCount(e.Produced);

            // 레이캐스트로 입력 경로도 본다 (ExecuteEvents 는 EventSystem 을 건너뛴다)
            var button = view.TakeAllButton(e.Produced);
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(null, button.transform.position);
            var data = new PointerEventData(EventSystem.current) { position = screen };
            var hits = new System.Collections.Generic.List<RaycastResult>();
            EventSystem.current.RaycastAll(data, hits);

            Debug.Log($"[검증] 추출기 UI 실제 클릭 ({ExtractorSpec.DisplayName(e.Tier)}, {e.Produced})\n" +
                      $"        헤더: \"{view.HeaderText}\"\n" +
                      $"        행 {view.RowCount}개 ({e.Produced}), 버튼 {view.ButtonCount}개 \"{StorageView.TakeAllOnlyLabel}\"\n" +
                      $"        넣기 버튼 존재 여부: PutOne={view.PutOneButton(ItemType.GoldDust) != null} " +
                      $"PutAll={view.PutAllButton(ItemType.GoldDust) != null} " +
                      $"TakeOne={view.TakeOneButton(ItemType.GoldDust) != null}\n" +
                      $"        전부 가져오기 : 내 {before} → {afterOne} (추출기 {e.Inventory.TotalCount()})\n" +
                      $"        레이캐스트 {hits.Count}건" +
                      (hits.Count > 0 ? $" — 맨 위 {hits[0].gameObject.name}" : ""));

            Assert.AreEqual(before + 60, afterOne, "전부 가져오기가 전부 안 꺼냈다");
            Assert.AreEqual(60, bootstrap.Inventory.TotalCount(e.Produced), "전부 가져오기가 전부 안 꺼냈다");
            Assert.AreEqual(0, e.Inventory.TotalCount(), "추출기가 안 비었다");
            Assert.Greater(hits.Count, 0, "추출기 UI 버튼에 레이캐스트가 안 닿는다");
            StringAssert.Contains("추출기", view.HeaderText, "헤더에 대상 이름이 안 나온다");
        }

        [UnityTest]
        public IEnumerator 상자_UI_버튼을_실제로_클릭하면_아이템이_옮겨진다()
        {
            var yard = bootstrap.Yard;
            bootstrap.Inventory.Add(ItemType.StorageBox, 1);
            var box = yard.InstallBox(new Vector3Int((int)SurfaceWorld.ValleyX + 12, 0, (int)SurfaceWorld.LaneZ));
            bootstrap.Inventory.Add(ItemType.CopperOre, 90);

            var view = bootstrap.MachineView;
            bootstrap.Interactor.SetMachineOpen(true, box.Inventory, "상자");
            yield return null;

            Click(view.PutOneButton(ItemType.CopperOre));
            yield return null;
            int one = box.Inventory.TotalCount(ItemType.CopperOre);

            Click(view.PutAllButton(ItemType.CopperOre));
            yield return null;

            Debug.Log($"[검증] 상자 UI 실제 클릭\n" +
                      $"        헤더: \"{view.HeaderText}\"\n" +
                      $"        {StorageView.PutOneLabel} : 상자 0 → {one}\n" +
                      $"        {StorageView.PutAllLabel} : 상자 {box.Inventory.TotalCount(ItemType.CopperOre)} (내 인벤 {bootstrap.Inventory.TotalCount(ItemType.CopperOre)})");

            Assert.AreEqual(1, one, $"{StorageView.PutOneLabel} 가 한 개를 안 넣었다");
            Assert.AreEqual(90, box.Inventory.TotalCount(ItemType.CopperOre), $"{StorageView.PutAllLabel} 가 전부 안 넣었다");
            Assert.AreEqual(0, bootstrap.Inventory.TotalCount(ItemType.CopperOre));
            StringAssert.Contains("상자", view.HeaderText);
        }

        // ── 2d-1 자동 판매기 ─────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 판매기는_지상에만_설치되고_광산_안에서는_거부된다()
        {
            var yard = bootstrap.Yard;
            bootstrap.Inventory.Add(ItemType.Vendor, 2);

            Assert.IsTrue(FindVein(out var origin, out _), "월드에 광맥이 없다");
            var mineCell = Extractor.CellOf(origin);   // y < 0, 광산 안
            bool okMine = yard.CanInstallVendor(mineCell, out string whyMine);

            var groundCell = new Vector3Int((int)SurfaceWorld.ValleyX + 12, 0, (int)SurfaceWorld.LaneZ);
            bool okGround = yard.CanInstallVendor(groundCell, out string whyGround);
            var installed = yard.InstallVendor(groundCell);

            Debug.Log($"[검증] 판매기 설치 자리\n" +
                      $"        광산 안 {mineCell} (y={mineCell.y}): {(okMine ? "허용" : "거부")} \"{whyMine}\"\n" +
                      $"        지상 {groundCell}: {(okGround ? "허용" : "거부")} \"{whyGround ?? "-"}\", 설치됨={installed != null}");

            Assert.IsFalse(okMine, "광산 안(y<0)인데 판매기가 설치된다");
            Assert.AreEqual(MachineYard.VendorGroundOnlyReason, whyMine);
            Assert.IsTrue(okGround, $"지상인데 거부됐다: {whyGround}");
            Assert.IsNotNull(installed);
            Assert.AreEqual(1, yard.VendorCount);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 판매기에_컨베이어로_광석을_밀어넣으면_즉시_팔리고_소지금이_오른다()
        {
            var yard = bootstrap.Yard;
            var net = yard.Conveyors;
            bootstrap.Inventory.Add(ItemType.Vendor, 1);

            var vendorCell = new Vector3Int((int)SurfaceWorld.ValleyX + 10, 0, (int)SurfaceWorld.LaneZ);
            var belt = vendorCell + Facing.North.Delta();
            var vendor = yard.InstallVendor(vendorCell);
            Assert.IsNotNull(vendor);
            Assert.GreaterOrEqual(net.Place(belt, ConveyorKind.Straight, Facing.South, true), 0);

            int moneyBefore = bootstrap.Finances.Money;
            net.TryInject(belt - Facing.South.Delta(), ItemType.CopperOre);
            for (int i = 0; i < 90; i++) yard.Step(1f / 60f);   // 2칸 이내로 넉넉히

            int expected = PriceTable.SellPrice(ItemType.CopperOre);
            Debug.Log($"[검증] 판매기 자동 판매 (벨트로 구리 1개 투입)\n" +
                      $"        소지금 {moneyBefore} → {bootstrap.Finances.Money} (기대 +{expected})\n" +
                      $"        판매기 누계: {yard.VendorStatus(vendor)}\n" +
                      $"        벨트 위 잔여 아이템 {net.ItemCount}개 (0이어야 한다)");

            Assert.AreEqual(moneyBefore + expected, bootstrap.Finances.Money, "판매가만큼 소지금이 안 올랐다");
            Assert.AreEqual(1, vendor.SoldCount);
            Assert.AreEqual(expected, vendor.Revenue);
            Assert.AreEqual(0, net.ItemCount, "팔린 아이템이 벨트 위에 남아 있다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 판매기는_광종별로_정확히_상점과_같은_가격을_쳐준다()
        {
            var yard = bootstrap.Yard;
            var net = yard.Conveyors;
            bootstrap.Inventory.Add(ItemType.Vendor, 1);

            var vendorCell = new Vector3Int((int)SurfaceWorld.ValleyX + 18, 0, (int)SurfaceWorld.LaneZ);
            var belt = vendorCell + Facing.North.Delta();
            var vendor = yard.InstallVendor(vendorCell);
            Assert.GreaterOrEqual(net.Place(belt, ConveyorKind.Straight, Facing.South, true), 0);

            var sb = new StringBuilder("[검증] 판매기 광종별 금액 검산" + System.Environment.NewLine);
            sb.AppendLine("        광종     판매가   소지금 증가   일치");
            int totalExpected = 0;

            foreach (var ore in ItemDatabase.Ores)   // 구리·철·금·사금·다이아몬드·에메랄드(2e-1) 전부
            {
                int before = bootstrap.Finances.Money;
                int price = PriceTable.SellPrice(ore);
                net.TryInject(belt - Facing.South.Delta(), ore);
                for (int i = 0; i < 90; i++) yard.Step(1f / 60f);
                int gained = bootstrap.Finances.Money - before;
                totalExpected += price;

                sb.AppendLine($"        {ItemDatabase.DisplayName(ore),-6} {price,6:N0}   {gained,6:N0}      {(gained == price ? "일치" : "!! 불일치 !!")}");
                Assert.AreEqual(price, gained, $"{ItemDatabase.DisplayName(ore)} 판매액이 PriceTable.SellPrice 와 다르다");
            }
            Debug.Log(sb.ToString());

            Assert.AreEqual(6, vendor.SoldCount, "6종을 다 팔았는데 누적 개수가 다르다");
            Assert.AreEqual(totalExpected, vendor.Revenue, "누적 매출이 여섯 광종 합계와 다르다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 판매기의_판매_속도는_벨트로는_초당_2개_하역장으로는_초당_20개다()
        {
            var yard = bootstrap.Yard;
            var net = yard.Conveyors;

            // ── 벨트로 포화 공급 — 상한은 벨트 자체(초당 2개)다 ──
            bootstrap.Inventory.Add(ItemType.Vendor, 1);
            var beltVendorCell = new Vector3Int((int)SurfaceWorld.ValleyX + 22, 0, (int)SurfaceWorld.LaneZ);
            var feed = beltVendorCell + Facing.North.Delta();
            var vendor = yard.InstallVendor(beltVendorCell);
            Assert.GreaterOrEqual(net.Place(feed, ConveyorKind.Straight, Facing.South, true), 0);

            const float warmup = 5f, measure = 20f;
            void Pump()
            {
                yard.Step(1f / 60f);
                if (net.ItemAt(feed) == ItemType.None) net.TryInject(feed - Facing.South.Delta(), ItemType.CopperOre);
            }
            for (int i = 0; i < Mathf.RoundToInt(warmup / (1f / 60f)); i++) Pump();
            int soldAtStart = vendor.SoldCount;
            for (int i = 0; i < Mathf.RoundToInt(measure / (1f / 60f)); i++) Pump();
            float beltRate = (vendor.SoldCount - soldAtStart) / measure;

            // ── 하역장으로 가득 찬 수레를 통째로 넘긴다 — 상한은 하역장(초당 20개) ──
            bootstrap.Inventory.Add(ItemType.Vendor, 1);
            bootstrap.Inventory.Add(ItemType.Rail, 1);
            bootstrap.Inventory.Add(ItemType.Dock, 1);
            bootstrap.Inventory.Add(ItemType.Minecart, 1);
            var railCell = new Vector3Int((int)SurfaceWorld.ValleyX + 26, 0, (int)SurfaceWorld.LaneZ);
            Assert.IsTrue(yard.Rails.Place(railCell, RailKind.Flat, Facing.North));
            Assert.IsTrue(yard.InstallCart(railCell));
            var dockCell = railCell + Facing.East.Delta();
            var dock = yard.InstallDock(dockCell, Facing.West, DockMode.Unload);
            Assert.IsNotNull(dock, "하역장을 못 놓았다 — 무대 오류");
            // 판매기는 하역장 칸에 바로 붙어야 한다 — UnloadOne 은 하역장 자신의 4이웃만 본다(레일 칸이 아니다).
            var dockVendorCell = dockCell + Facing.East.Delta();
            var dockVendor = yard.InstallVendor(dockVendorCell);
            Assert.IsNotNull(dockVendor);

            const int cartOre = 100;
            yard.Cart.Inventory.Add(ItemType.GoldOre, cartOre);
            float dockElapsed = 0f;
            const float dockCap = 15f;
            for (int i = 0; i < Mathf.RoundToInt(dockCap / (1f / 60f)); i++)
            {
                yard.Step(1f / 60f);
                dockElapsed += 1f / 60f;
                if (yard.Cart.Inventory.TotalCount(ItemType.GoldOre) == 0) break;
            }
            float dockRate = dockVendor.SoldCount / dockElapsed;

            Debug.Log($"[검증] 판매기 처리 속도\n" +
                      $"        벨트 포화 공급 {measure:0}초: 초당 {beltRate:0.00}개 (컨베이어 자체 상한 {ConveyorSpec.ItemsPerSecond:0.#}/s)\n" +
                      $"        하역장 {cartOre}개 통째로: {dockElapsed:0.00}초에 다 팔림 → 초당 {dockRate:0.00}개 (하역장 자체 상한 {Dock.ItemsPerSecond:0.#}/s)");

            Assert.AreEqual(ConveyorSpec.ItemsPerSecond, beltRate, 0.2f, "벨트 공급 판매 속도가 벨트 자체 처리량과 다르다");
            Assert.AreEqual(cartOre, dockVendor.SoldCount, "하역장이 수레를 다 못 비웠다");
            Assert.Less(dockElapsed, cartOre / Dock.ItemsPerSecond + 2f, "하역장이 자기 처리량보다 눈에 띄게 느렸다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 판매기는_설치물_아이템을_받지_않고_벨트가_역압으로_멈춘다()
        {
            var yard = bootstrap.Yard;
            var net = yard.Conveyors;
            bootstrap.Inventory.Add(ItemType.Vendor, 1);

            var vendorCell = new Vector3Int((int)SurfaceWorld.ValleyX + 14, 0, (int)SurfaceWorld.LaneZ);
            var belt = vendorCell + Facing.North.Delta();
            yard.InstallVendor(vendorCell);
            Assert.GreaterOrEqual(net.Place(belt, ConveyorKind.Straight, Facing.South, true), 0);

            int moneyBefore = bootstrap.Finances.Money;
            // 컨베이어 자체(설치물 아이템, 판매가 0)가 벨트를 타고 판매기 앞까지 왔다고 가정한다 —
            // 실제 플레이로는 거의 안 생기는 경로지만, "판매가가 없으면 막는다" 규칙은 이 경로로도 지켜야 한다.
            net.TryInject(belt - Facing.South.Delta(), ItemType.ConveyorStraight);
            for (int i = 0; i < 90; i++) yard.Step(1f / 60f);

            Debug.Log($"[검증] 판매기 — 판매가 없는 아이템(설치물)은 거부\n" +
                      $"        소지금 {moneyBefore} → {bootstrap.Finances.Money} (그대로여야 한다)\n" +
                      $"        벨트 끝 {belt} 위 아이템 {net.ItemAt(belt)} (역압으로 그대로 남아야 한다)");

            Assert.AreEqual(moneyBefore, bootstrap.Finances.Money, "판매가 없는 아이템인데 돈이 들어왔다");
            Assert.AreEqual(ItemType.ConveyorStraight, net.ItemAt(belt), "거부됐는데 벨트에서 사라졌다 — 증발했다");
            Assert.AreEqual(0, yard.VendorAtCell(vendorCell).SoldCount);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 하역장이_수레의_광석을_인접_판매기에_바로_판다()
        {
            var yard = bootstrap.Yard;
            bootstrap.Inventory.Add(ItemType.Vendor, 1);
            bootstrap.Inventory.Add(ItemType.Rail, 1);
            bootstrap.Inventory.Add(ItemType.Dock, 1);
            bootstrap.Inventory.Add(ItemType.Minecart, 1);

            var railCell = new Vector3Int((int)SurfaceWorld.ValleyX + 20, 0, (int)SurfaceWorld.LaneZ);
            Assert.IsTrue(yard.Rails.Place(railCell, RailKind.Flat, Facing.North));
            Assert.IsTrue(yard.InstallCart(railCell));

            var dockCell = railCell + Facing.East.Delta();
            var dock = yard.InstallDock(dockCell, Facing.West, DockMode.Unload);
            Assert.IsNotNull(dock, "하역장을 못 놓았다");

            var vendorCell = dockCell + Facing.East.Delta();
            var vendor = yard.InstallVendor(vendorCell);
            Assert.IsNotNull(vendor, "판매기를 못 놓았다");

            yard.Cart.Inventory.Add(ItemType.GoldOre, 5);
            int moneyBefore = bootstrap.Finances.Money;

            for (int i = 0; i < 600; i++) yard.Step(1f / 60f);   // 초당 20개 처리 — 5개는 금방 끝난다

            int expected = 5 * PriceTable.SellPrice(ItemType.GoldOre);
            Debug.Log($"[검증] 하역장 → 인접 판매기 직결(벨트 없이)\n" +
                      $"        수레 금 {yard.Cart.Inventory.TotalCount(ItemType.GoldOre)}개(0이어야 한다)\n" +
                      $"        소지금 {moneyBefore} → {bootstrap.Finances.Money} (기대 +{expected})\n" +
                      $"        판매기 누계: {yard.VendorStatus(vendor)}");

            Assert.AreEqual(0, yard.Cart.Inventory.TotalCount(ItemType.GoldOre), "수레의 금이 안 비워졌다");
            Assert.AreEqual(moneyBefore + expected, bootstrap.Finances.Money);
            Assert.AreEqual(5, vendor.SoldCount);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 판매기를_저장하고_불러오면_누적_판매가_그대로다()
        {
            var yard = bootstrap.Yard;
            var net = yard.Conveyors;
            bootstrap.Inventory.Add(ItemType.Vendor, 1);

            var vendorCell = new Vector3Int((int)SurfaceWorld.ValleyX + 16, 0, (int)SurfaceWorld.LaneZ);
            var vendor = yard.InstallVendor(vendorCell);
            var belt = vendorCell + Facing.North.Delta();
            Assert.GreaterOrEqual(net.Place(belt, ConveyorKind.Straight, Facing.South, true), 0);
            net.TryInject(belt - Facing.South.Delta(), ItemType.GoldOre);
            for (int i = 0; i < 90; i++) yard.Step(1f / 60f);

            int soldBefore = vendor.SoldCount, revenueBefore = vendor.Revenue;
            Assert.AreEqual(1, soldBefore, "판매기 준비 단계에서부터 안 팔렸다");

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
            Assert.IsTrue(load.Ok, load.Message);

            var restored = yard.VendorAtCell(vendorCell);
            Debug.Log($"[검증] 판매기 세이브 왕복 (버전 {SaveFormat.CurrentVersion})\n" +
                      $"        복원 전 {soldBefore}개/{revenueBefore}원 → 복원 후 {(restored != null ? restored.ToString() : "복원 안 됨")}");

            Assert.IsNotNull(restored, "판매기가 같은 칸에 복원되지 않았다");
            Assert.AreEqual(soldBefore, restored.SoldCount, "누적 판매 개수가 안 돌아왔다");
            Assert.AreEqual(revenueBefore, restored.Revenue, "누적 매출이 안 돌아왔다");
            Assert.AreEqual(vendorCell, restored.Cell);
        }

        static void Click(UnityEngine.UI.Button button)
        {
            ExecuteEvents.Execute(button.gameObject,
                                  new PointerEventData(EventSystem.current),
                                  ExecuteEvents.pointerClickHandler);
        }
    }
}
