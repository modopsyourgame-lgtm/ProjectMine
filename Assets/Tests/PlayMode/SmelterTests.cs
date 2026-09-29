using System.Collections;
using System.IO;
using System.Text;
using NUnit.Framework;
using ProjectMine.Economy;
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
    /// 2d-2 용광로 / 주조기 / 조합기. 잠금·녹이는 속도·인접 판정·레시피·배출·철거·세이브를
    /// 실제 부트스트랩 위에서 확인한다 (MachineTests 의 "2d-1 자동 판매기" 절과 같은 형태).
    /// </summary>
    public class SmelterTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        string savePath;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            savePath = Path.Combine(Path.GetTempPath(),
                                    $"projectmine-smelter-{Random.Range(100000, 999999)}.json");

            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            bootstrap.PlayerController.enabled = false;
            bootstrap.Miner.enabled = false;
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
            bootstrap.Yard.enabled = false;   // 시간은 Step 으로 직접 민다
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

        Vector3Int Ground(int offset) => new Vector3Int((int)SurfaceWorld.ValleyX + offset, 0, (int)SurfaceWorld.LaneZ);

        void Run(int frames)
        {
            for (int i = 0; i < frames; i++) bootstrap.Yard.Step(1f / 60f);
        }

        // ── 설치 ─────────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 용광로는_지상과_광산_어디에나_설치된다()
        {
            var yard = bootstrap.Yard;
            var world = bootstrap.World;
            bootstrap.Inventory.Add(ItemType.Furnace, 2);

            var mineCell = new Vector3Int(10, WorldSettings.YOfDepth(5), 10);
            world.SetBlock(mineCell.x, mineCell.y, mineCell.z, BlockType.Air);   // 자리만 파낸다 — 아래는 그대로 두어 지지가 남는다
            bool okMine = yard.CanInstallFurnace(mineCell, out string whyMine);
            var installedMine = yard.InstallFurnace(mineCell);

            var groundCell = Ground(10);
            bool okGround = yard.CanInstallFurnace(groundCell, out string whyGround);
            var installedGround = yard.InstallFurnace(groundCell);

            Debug.Log($"[검증] 용광로 설치 위치 제한 없음 (판매기와 달리)\n" +
                      $"        광산 안 {mineCell}(y={mineCell.y}): {(okMine ? "허용" : "거부")} \"{whyMine ?? "-"}\", 설치={installedMine != null}\n" +
                      $"        지상 {groundCell}: {(okGround ? "허용" : "거부")} \"{whyGround ?? "-"}\", 설치={installedGround != null}");

            Assert.IsTrue(okMine, $"광산 안인데 거부됐다: {whyMine}");
            Assert.IsNotNull(installedMine);
            Assert.IsTrue(okGround, $"지상인데 거부됐다: {whyGround}");
            Assert.IsNotNull(installedGround);
            Assert.AreEqual(2, yard.FurnaceCount);
            yield return null;
        }

        // ── 잠금 ─────────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 용광로는_처음_받은_광석으로_잠기고_다른_광종은_역압으로_거부한다()
        {
            var yard = bootstrap.Yard;
            var net = yard.Conveyors;
            bootstrap.Inventory.Add(ItemType.Furnace, 1);

            var furnaceCell = Ground(10);
            var belt = furnaceCell + Facing.North.Delta();
            Assert.IsNotNull(yard.InstallFurnace(furnaceCell));
            Assert.GreaterOrEqual(net.Place(belt, ConveyorKind.Straight, Facing.South, true), 0);

            net.TryInject(belt - Facing.South.Delta(), ItemType.CopperOre);
            Run(90);   // 벨트 한 칸(0.5초) + 용광로 인도까지 넉넉히
            var furnace = yard.FurnaceAtCell(furnaceCell);
            Assert.AreEqual(MetalKind.Copper, furnace.LockedMetal, "첫 광석(구리)으로 안 잠겼다");
            Assert.AreEqual(0, net.ItemCount, "구리가 안 받아들여졌다");

            // 다른 광종(철) — 벨트에 그대로 남아 역압이 걸려야 한다.
            net.TryInject(belt - Facing.South.Delta(), ItemType.IronOre);
            Run(90);

            Debug.Log($"[검증] 용광로 잠금 — {furnace}\n" +
                      $"        철 투입 뒤 벨트 위 {net.ItemAt(belt)} (거부되어 역압으로 남아야 한다)");

            Assert.AreEqual(MetalKind.Copper, furnace.LockedMetal, "다른 광종이 들어와 잠금이 바뀌었다");
            Assert.AreEqual(ItemType.IronOre, net.ItemAt(belt), "다른 광종이 거부되지 않고 사라졌다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 용광로는_사금도_금으로_녹인다()
        {
            var yard = bootstrap.Yard;
            bootstrap.Inventory.Add(ItemType.Furnace, 1);
            var furnaceCell = Ground(10);
            Assert.IsNotNull(yard.InstallFurnace(furnaceCell));
            var furnace = yard.FurnaceAtCell(furnaceCell);

            bool accepted = furnace.TryAcceptOre(ItemType.GoldDust);
            Run(600);   // 10초 — 0.5/s 면 5개는 넉넉히 녹는다

            Debug.Log($"[검증] 사금도 금으로 녹는다 — 받음={accepted}, {furnace}");

            Assert.IsTrue(accepted, "사금을 용광로가 안 받았다");
            Assert.AreEqual(MetalKind.Gold, furnace.LockedMetal);
            Assert.Greater(furnace.MoltenAmount, 0, "사금이 녹지 않았다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 용광로는_광석과_녹은_금속이_모두_비면_잠금이_풀려_다른_광종을_받는다()
        {
            var yard = bootstrap.Yard;
            bootstrap.Inventory.Add(ItemType.Furnace, 1);
            bootstrap.Inventory.Add(ItemType.Caster, 1);
            var furnaceCell = Ground(10);
            var casterCell = furnaceCell + Facing.East.Delta();
            Assert.IsNotNull(yard.InstallFurnace(furnaceCell));
            Assert.IsNotNull(yard.InstallCaster(casterCell));   // 녹은 금속을 실제로 빼내 완전히 비우려면 필요하다
            var furnace = yard.FurnaceAtCell(furnaceCell);

            Assert.IsTrue(furnace.TryAcceptOre(ItemType.CopperOre));
            Run(600);   // 구리 1개 완전히 녹고 주조기가 가져갈 때까지 넉넉히
            Assert.AreEqual(0, furnace.OreBuffer.TotalCount(), "광석이 안 비었다 — 무대 준비 오류");
            Assert.AreEqual(0, furnace.MoltenAmount, "녹은 금속이 안 비었다 — 주조기가 못 가져갔다");
            Assert.IsNull(furnace.LockedMetal, "다 비었는데 잠금이 안 풀렸다");

            bool acceptedIron = furnace.TryAcceptOre(ItemType.IronOre);
            Debug.Log($"[검증] 용광로 잠금 해제 후 다른 광종 — 철 받음={acceptedIron}, {furnace}");

            Assert.IsTrue(acceptedIron, "잠금이 풀렸는데 철을 거부했다");
            Assert.AreEqual(MetalKind.Iron, furnace.LockedMetal);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 용광로는_초당_0_5개_속도로_녹인다()
        {
            var yard = bootstrap.Yard;
            bootstrap.Inventory.Add(ItemType.Furnace, 1);
            var furnaceCell = Ground(10);
            Assert.IsNotNull(yard.InstallFurnace(furnaceCell));
            var furnace = yard.FurnaceAtCell(furnaceCell);

            for (int i = 0; i < 60; i++) furnace.TryAcceptOre(ItemType.CopperOre);   // 버퍼(100)에 60개 채워 공급 걱정을 없앤다

            const float measure = 20f;
            Run(Mathf.RoundToInt(measure * 60f));
            float rate = furnace.MoltenAmount / measure;

            Debug.Log($"[검증] 용광로 녹이는 속도 — {measure:0}초에 {furnace.MoltenAmount}개 녹음 → 초당 {rate:0.00}개 (기대 {FurnaceSpec.MeltRate:0.0})");

            Assert.AreEqual(FurnaceSpec.MeltRate, rate, 0.1f, "녹이는 속도가 FurnaceSpec.MeltRate 와 다르다");
            yield return null;
        }

        // ── 주조기 ───────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 주조기는_인접한_용광로에서만_주괴를_만들고_안_붙으면_안_돈다()
        {
            var yard = bootstrap.Yard;
            bootstrap.Inventory.Add(ItemType.Furnace, 1);
            bootstrap.Inventory.Add(ItemType.Caster, 2);
            var furnaceCell = Ground(10);
            var linkedCasterCell = furnaceCell + Facing.East.Delta();
            var loneCasterCell = Ground(30);   // 어느 용광로와도 안 붙은 자리

            Assert.IsNotNull(yard.InstallFurnace(furnaceCell));
            var linkedCaster = yard.InstallCaster(linkedCasterCell);
            var loneCaster = yard.InstallCaster(loneCasterCell);
            Assert.IsNotNull(linkedCaster);
            Assert.IsNotNull(loneCaster);

            var furnace = yard.FurnaceAtCell(furnaceCell);
            for (int i = 0; i < 20; i++) furnace.TryAcceptOre(ItemType.CopperOre);
            Run(600);   // 10초 — 주조기(1/s)가 몇 개는 만들 시간

            Debug.Log($"[검증] 주조기 인접 판정 — 붙은 주조기: 연결 {linkedCaster.LinkedCount}대, 버퍼 {linkedCaster.OutputBuffer.TotalCount()}\n" +
                      $"        고립된 주조기: 연결 {loneCaster.LinkedCount}대, 버퍼 {loneCaster.OutputBuffer.TotalCount()}");

            Assert.AreEqual(1, linkedCaster.LinkedCount, "붙은 주조기가 용광로를 못 찾았다");
            Assert.Greater(linkedCaster.OutputBuffer.TotalCount(ItemType.CopperIngot), 0, "붙은 주조기가 주괴를 안 만들었다");
            Assert.AreEqual(0, loneCaster.LinkedCount, "고립된 주조기가 엉뚱하게 연결됐다");
            Assert.AreEqual(0, loneCaster.OutputBuffer.TotalCount(), "고립된 주조기가 주괴를 만들었다 — 연결 없이 돌면 안 된다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 주조기는_초당_1개_속도로_주괴를_만들어_컨베이어로_내보낸다()
        {
            // 주조기 자신의 처리량(1/s)을 재려면 녹은 금속 공급이 그보다 빨라야 한다 — 용광로 한 대(0.5/s)만
            // 붙이면 공급이 더 느려 용광로 쪽이 병목이 된다(다른 테스트가 이미 그걸 확인한다). 여기서는
            // 용광로 세 대(합계 1.5/s > 1/s)를 붙여 주조기 자신이 병목이 되게 만든다.
            var yard = bootstrap.Yard;
            var net = yard.Conveyors;
            bootstrap.Inventory.Add(ItemType.Furnace, 3);
            bootstrap.Inventory.Add(ItemType.Caster, 1);
            bootstrap.Inventory.Add(ItemType.StorageBox, 1);
            var casterCell = Ground(10);
            var furnaceN = casterCell + Facing.North.Delta();
            var furnaceS = casterCell + Facing.South.Delta();
            var furnaceW = casterCell + Facing.West.Delta();
            var outCell = casterCell + Facing.East.Delta();
            var boxCell = outCell + Facing.East.Delta();   // 벨트 끝이 갈 곳이 있어야 한다 — 없으면 벨트 한 칸에서 막혀 버퍼가 못 빠진다

            Assert.IsNotNull(yard.InstallCaster(casterCell));
            Assert.IsNotNull(yard.InstallFurnace(furnaceN));
            Assert.IsNotNull(yard.InstallFurnace(furnaceS));
            Assert.IsNotNull(yard.InstallFurnace(furnaceW));
            Assert.GreaterOrEqual(net.Place(outCell, ConveyorKind.Straight, Facing.East, true), 0);
            var box = yard.InstallBox(boxCell);
            Assert.IsNotNull(box, "무대: 상자를 못 놓았다");

            foreach (var f in new[] { furnaceN, furnaceS, furnaceW })
            {
                var furnace = yard.FurnaceAtCell(f);
                for (int i = 0; i < 30; i++) furnace.TryAcceptOre(ItemType.CopperOre);
            }

            const float measure = 20f;
            Run(Mathf.RoundToInt(measure * 60f));

            var caster = yard.CasterAtCell(casterCell);
            Assert.AreEqual(3, caster.LinkedCount, "용광로 세 대가 다 안 붙었다 — 무대 오류");
            int madeTotal = caster.OutputBuffer.TotalCount(ItemType.CopperIngot) + box.Inventory.TotalCount(ItemType.CopperIngot);
            float rate = madeTotal / measure;
            Debug.Log($"[검증] 주조기 속도(용광로 3대로 공급 과잉) — {measure:0}초, 주조기 버퍼 {caster.OutputBuffer.TotalCount()}, " +
                      $"상자 {box.Inventory.TotalCount(ItemType.CopperIngot)}, 합계 {madeTotal}개 → 초당 {rate:0.00}개 (기대 {FurnaceSpec.CastRate:0.0})");

            Assert.LessOrEqual(caster.OutputBuffer.TotalCount(), 2, "주조기 버퍼가 계속 쌓이기만 한다 — 컨베이어로 안 나갔다");
            Assert.Greater(box.Inventory.TotalCount(ItemType.CopperIngot), 0, "벨트를 거쳐 상자로 주괴가 하나도 안 왔다");
            Assert.AreEqual(FurnaceSpec.CastRate, rate, 0.15f, "주조기 처리량이 FurnaceSpec.CastRate 와 다르다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 주조기_버퍼가_가득_차면_넘치지_않고_용광로는_그대로_녹인다()
        {
            // 주조기 버퍼가 가득 차면 "주조기가 더 안 당긴다" 뿐이다 — 용광로 자신은 별개로
            // 자기 자신의 녹은 금속 상한(100)까지는 계속 녹인다(둘은 컨베이어처럼 사슬로 묶인 역압이
            // 아니라, 용광로가 독립된 저장소를 갖고 주조기가 필요할 때 꺼내 가는 구조라서다).
            var yard = bootstrap.Yard;
            bootstrap.Inventory.Add(ItemType.Furnace, 1);
            bootstrap.Inventory.Add(ItemType.Caster, 1);
            var furnaceCell = Ground(10);
            var casterCell = furnaceCell + Facing.East.Delta();
            Assert.IsNotNull(yard.InstallFurnace(furnaceCell));
            var caster = yard.InstallCaster(casterCell);
            Assert.IsNotNull(caster);
            caster.Restore(ItemType.CopperIngot, FurnaceSpec.OutputCapacity);   // 버퍼를 가득 채워 둔다(내보낼 벨트 없음)

            var furnace = yard.FurnaceAtCell(furnaceCell);
            for (int i = 0; i < 20; i++) furnace.TryAcceptOre(ItemType.CopperOre);
            Run(600);   // 10초 — 주조기 버퍼가 가득 찬 채 그대로인지, 그렇다고 용광로까지 멎지는 않는지 본다

            Debug.Log($"[검증] 주조기 버퍼 가득 참 — 역압 확인\n" +
                      $"        용광로 녹은 금속 {furnace.MoltenAmount} (주조기와 무관하게 계속 녹아야 한다)\n" +
                      $"        주조기 버퍼 {caster.OutputBuffer.TotalCount()}/{FurnaceSpec.OutputCapacity} (그대로 가득, 넘치지 않아야 한다)");

            Assert.Greater(furnace.MoltenAmount, 0, "용광로가 전혀 안 녹았다 — 주조기 버퍼가 가득 찬 것과 무관해야 하는데 멎었다");
            Assert.AreEqual(FurnaceSpec.OutputCapacity, caster.OutputBuffer.TotalCount(), "주조기 버퍼가 가득 찬 채 그대로여야 한다");
            yield return null;
        }

        // ── 조합기 ───────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 조합기는_서로_다른_금속_두_용광로가_있어야_돈다()
        {
            var yard = bootstrap.Yard;
            bootstrap.Inventory.Add(ItemType.Furnace, 3);
            bootstrap.Inventory.Add(ItemType.Combiner, 1);
            var combinerCell = Ground(10);
            var furnaceACell = combinerCell + Facing.North.Delta();
            Assert.IsNotNull(yard.InstallFurnace(furnaceACell));
            var combiner = yard.InstallCombiner(combinerCell);
            Assert.IsNotNull(combiner);
            var furnaceA = yard.FurnaceAtCell(furnaceACell);
            // 넉넉히 채운다 — 조합기가 돌기 시작하면 소모되므로, 검사 시점까지 "잠긴 채" 남아 있어야
            // (한 개만 주면 조합기가 그 한 개를 금방 다 써버려 검사 전에 도로 풀려 버린다).
            for (int i = 0; i < 20; i++) furnaceA.TryAcceptOre(ItemType.CopperOre);

            Run(120);
            bool activeWithOne = combiner.TryGetActiveMetals(out _, out _);
            Debug.Log($"[검증] 조합기 — 용광로 한 대(구리)뿐일 때 연결={activeWithOne} (false 여야 한다)");
            Assert.IsFalse(activeWithOne, "용광로가 한 대뿐인데 조합기가 돌 준비가 됐다고 한다");
            Assert.AreEqual(0, combiner.OutputBuffer.TotalCount(), "용광로 한 대로 합금이 만들어졌다");

            // 같은 금속(구리) 용광로를 하나 더 붙여도(1종만 있는 상태) 여전히 안 된다.
            var furnaceBCell = combinerCell + Facing.South.Delta();
            var furnaceB = yard.InstallFurnace(furnaceBCell);
            for (int i = 0; i < 20; i++) furnaceB.TryAcceptOre(ItemType.CopperOre);
            Run(120);
            bool activeWithSameMetal = combiner.TryGetActiveMetals(out _, out _);
            Assert.IsFalse(activeWithSameMetal, "같은 금속 용광로 두 대인데 조합기가 돈다고 한다");

            // 세 번째 용광로를 다른 금속(철)으로 붙이면 — 이제 구리 2대 + 철 1대, 서로 다른 종류는 정확히 2종.
            var furnaceCCell = combinerCell + Facing.East.Delta();
            var furnaceC = yard.InstallFurnace(furnaceCCell);
            for (int i = 0; i < 20; i++) furnaceC.TryAcceptOre(ItemType.IronOre);
            Run(600);
            bool activeWithTwo = combiner.TryGetActiveMetals(out var a, out var b);

            Debug.Log($"[검증] 조합기 — 서로 다른 두 금속(구리+철)이 갖춰지면 연결={activeWithTwo} ({a}+{b}), " +
                      $"버퍼 {combiner.OutputBuffer.TotalCount(ItemType.AlloyCopperIron)}");

            Assert.IsTrue(activeWithTwo, "서로 다른 두 금속이 있는데도 조합기가 안 된다고 한다");
            Assert.Greater(combiner.OutputBuffer.TotalCount(ItemType.AlloyCopperIron), 0, "합금이 안 만들어졌다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 조합기_레시피_세_가지가_전부_맞다()
        {
            var sb = new StringBuilder("[검증] 조합기 레시피 3종 — 구리+철 / 구리+금 / 철+금" + System.Environment.NewLine);
            var recipes = new (ItemType oreA, ItemType oreB, ItemType alloy)[]
            {
                (ItemType.CopperOre, ItemType.IronOre, ItemType.AlloyCopperIron),
                (ItemType.CopperOre, ItemType.GoldOre, ItemType.AlloyCopperGold),
                (ItemType.IronOre, ItemType.GoldOre, ItemType.AlloyIronGold),
            };

            var yard = bootstrap.Yard;
            // Clear() 는 철거 경로(Remove*)를 거치지 않고 바로 파괴하므로 재고를 안 돌려준다 —
            // 3번 반복하는 만큼(용광로 2대 + 조합기 1대씩) 미리 채워 둔다.
            bootstrap.Inventory.Add(ItemType.Furnace, 2 * recipes.Length);
            bootstrap.Inventory.Add(ItemType.Combiner, recipes.Length);
            foreach (var (oreA, oreB, alloy) in recipes)
            {
                yard.Clear();   // 이전 조합의 용광로·조합기를 걷어내고 새로 놓는다

                var combinerCell = Ground(10);
                var furnaceACell = combinerCell + Facing.North.Delta();
                var furnaceBCell = combinerCell + Facing.South.Delta();
                var fa = yard.InstallFurnace(furnaceACell);
                var fb = yard.InstallFurnace(furnaceBCell);
                var combiner = yard.InstallCombiner(combinerCell);
                fa.TryAcceptOre(oreA);
                fb.TryAcceptOre(oreB);

                Run(600);

                int made = combiner.OutputBuffer.TotalCount(alloy);
                sb.AppendLine($"        {ItemDatabase.DisplayName(oreA)}+{ItemDatabase.DisplayName(oreB)} → {ItemDatabase.DisplayName(alloy)} {made}개");
                Assert.Greater(made, 0, $"{oreA}+{oreB} 조합에서 {alloy} 가 안 나왔다");
            }
            Debug.Log(sb.ToString());
            yield return null;
        }

        // ── 철거 ─────────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 용광로를_철거하면_안_녹은_광석은_돌아오고_녹은_금속은_사라진다()
        {
            var yard = bootstrap.Yard;
            bootstrap.Inventory.Add(ItemType.Furnace, 1);
            var furnaceCell = Ground(10);
            var furnace = yard.InstallFurnace(furnaceCell);
            Assert.IsNotNull(furnace);

            furnace.TryAcceptOre(ItemType.CopperOre);   // 버퍼에 1개(아직 안 녹음 또는 막 녹기 시작)
            Run(1);   // 한 프레임만 — 완전히 녹기 전에 철거한다
            int oreBefore = furnace.OreBuffer.TotalCount();

            bool removed = yard.RemoveFurnace(furnace);
            Debug.Log($"[검증] 용광로 철거 — 철거 전 광석 {oreBefore}개, 녹은 금속 {furnace.MoltenAmount}개 → 철거={removed}, " +
                      $"인벤 구리광석 {bootstrap.Inventory.TotalCount(ItemType.CopperOre)}개, 용광로 아이템 {bootstrap.Inventory.TotalCount(ItemType.Furnace)}개");

            Assert.IsTrue(removed);
            Assert.AreEqual(oreBefore, bootstrap.Inventory.TotalCount(ItemType.CopperOre), "안 녹은 광석이 인벤으로 안 돌아왔다");
            Assert.AreEqual(1, bootstrap.Inventory.TotalCount(ItemType.Furnace), "용광로 아이템이 안 돌아왔다");
            Assert.AreEqual(0, yard.FurnaceCount);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 주조기를_철거하면_만든_주괴가_인벤으로_돌아온다()
        {
            var yard = bootstrap.Yard;
            bootstrap.Inventory.Add(ItemType.Caster, 1);
            var casterCell = Ground(10);
            var caster = yard.InstallCaster(casterCell);
            Assert.IsNotNull(caster);
            caster.Restore(ItemType.CopperIngot, 7);

            bool removed = yard.RemoveCaster(caster);
            Debug.Log($"[검증] 주조기 철거 — 철거={removed}, 인벤 구리 주괴 {bootstrap.Inventory.TotalCount(ItemType.CopperIngot)}개");

            Assert.IsTrue(removed);
            Assert.AreEqual(7, bootstrap.Inventory.TotalCount(ItemType.CopperIngot), "만든 주괴가 인벤으로 안 돌아왔다");
            Assert.AreEqual(1, bootstrap.Inventory.TotalCount(ItemType.Caster));
            yield return null;
        }

        // ── 세이브 ───────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 용광로_주조기_조합기를_저장하고_불러오면_상태가_그대로다()
        {
            var yard = bootstrap.Yard;
            bootstrap.Inventory.Add(ItemType.Furnace, 1);
            bootstrap.Inventory.Add(ItemType.Caster, 1);
            var furnaceCell = Ground(10);
            var casterCell = furnaceCell + Facing.East.Delta();
            var furnace = yard.InstallFurnace(furnaceCell);
            var caster = yard.InstallCaster(casterCell);
            Assert.IsNotNull(furnace);
            Assert.IsNotNull(caster);

            furnace.TryAcceptOre(ItemType.GoldOre);
            Run(30);   // 살짝 녹여 광석 버퍼 + 녹은 금속 + 잠금이 전부 값을 갖게 한다
            caster.Restore(ItemType.GoldIngot, 3);   // 미리 만들어 둔 주괴가 있다고 친다

            int oreBefore = furnace.OreBuffer.TotalCount();
            int moltenBefore = furnace.MoltenAmount;
            var lockedBefore = furnace.LockedMetal;
            int casterBufferBefore = caster.OutputBuffer.TotalCount(ItemType.GoldIngot);
            Assert.AreEqual(MetalKind.Gold, lockedBefore, "무대 준비 오류 — 금으로 안 잠겼다");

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

            var restoredFurnace = yard.FurnaceAtCell(furnaceCell);
            var restoredCaster = yard.CasterAtCell(casterCell);

            Debug.Log($"[검증] 용광로/주조기 세이브 왕복 (버전 {SaveFormat.CurrentVersion})\n" +
                      $"        용광로 복원 전 광석{oreBefore}/녹은금속{moltenBefore}/{lockedBefore} → 복원 후 {(restoredFurnace != null ? restoredFurnace.ToString() : "복원 안 됨")}\n" +
                      $"        주조기 복원 전 버퍼{casterBufferBefore} → 복원 후 {(restoredCaster != null ? restoredCaster.OutputBuffer.TotalCount(ItemType.GoldIngot).ToString() : "복원 안 됨")}");

            Assert.IsNotNull(restoredFurnace, "용광로가 복원되지 않았다");
            Assert.AreEqual(oreBefore, restoredFurnace.OreBuffer.TotalCount(), "투입 광석이 안 돌아왔다");
            Assert.AreEqual(moltenBefore, restoredFurnace.MoltenAmount, "녹은 금속량이 안 돌아왔다");
            Assert.AreEqual(lockedBefore, restoredFurnace.LockedMetal, "잠긴 금속이 안 돌아왔다");
            Assert.IsNotNull(restoredCaster, "주조기가 복원되지 않았다");
            Assert.AreEqual(casterBufferBefore, restoredCaster.OutputBuffer.TotalCount(ItemType.GoldIngot), "주조기 버퍼가 안 돌아왔다");
            // 붙은 용광로는 저장하지 않는다 — 복원 뒤 한 번 더 굴리면 다시 이어지는지도 확인한다.
            for (int i = 0; i < 5; i++) yard.Step(1f / 60f);
            Assert.AreEqual(1, restoredCaster.LinkedCount, "복원 뒤 용광로와의 연결이 다시 안 이어졌다");
        }
    }
}
