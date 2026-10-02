using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Save;
using ProjectMine.UI;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 2e-2 금고(60칸)·컨테이너(100칸). 상자가 하는 일을 전부 똑같이 하는지 — 용량, 한 칸 차지, 컨베이어 입력,
    /// 하역장·적재장 연결, 상점 앞 판매 합산, 철거(내용물 회수·자리 부족 시 거부), 설치·E·고스트, 보관함 UI, 세이브.
    /// 상자(티어 Box)는 대조군으로 같이 돌린다.
    /// </summary>
    public class StorageTierTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        string savePath;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        RailNetwork Rails => bootstrap.Yard.Rails;
        ConveyorNetwork Net => bootstrap.Yard.Conveyors;
        Minecart Cart => bootstrap.Cart;
        Inventory Inv => bootstrap.Inventory;
        Hotbar Bar => bootstrap.Hotbar;
        ProjectMine.Player.SurfaceInteractor Interactor => bootstrap.Interactor;

        const int TestDepth = 6;
        const float Dt = 1f / 60f;

        static readonly StorageTier[] Tiers = { StorageTier.Box, StorageTier.Vault, StorageTier.Container };
        static readonly StorageTier[] BigTiers = { StorageTier.Vault, StorageTier.Container };

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = Dt;
            savePath = Path.Combine(Path.GetTempPath(), $"projectmine-storage-{Random.Range(100000, 999999)}.json");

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

        // ── 무대 ────────────────────────────────────────────────────────────

        Vector3Int Cell(int x, int depth, int z) => new Vector3Int(x, WorldSettings.YOfDepth(depth), z);
        void Carve(Vector3Int c) => World.SetBlock(c.x, c.y, c.z, BlockType.Air);
        void Carve2(Vector3Int c) { Carve(c); Carve(c + Vector3Int.up); }

        void Run(float seconds)
        {
            int steps = Mathf.RoundToInt(seconds / Dt);
            for (int i = 0; i < steps; i++) Yard.Step(Dt);
        }

        StorageBox PutStorage(Vector3Int cell, StorageTier tier)
        {
            Carve2(cell);
            Inv.Add(ItemDatabase.ItemOf(tier), 1);
            var box = Yard.InstallBox(cell, 0f, -1, tier);
            Yard.CanInstallBox(cell, out var why);
            Assert.IsNotNull(box, $"{cell} 에 {StorageSpec.DisplayName(tier)} 를 못 놓았다: {why}");
            return box;
        }

        void Teleport(Transform t, Vector3 position)
        {
            var cc = t.GetComponent<CharacterController>();
            bool was = cc != null && cc.enabled;
            if (was) cc.enabled = false;
            t.position = position;
            if (was) cc.enabled = true;
            Physics.SyncTransforms();
        }

        IEnumerator AdvancePastDemolitionDelay()
        {
            int frames = Mathf.CeilToInt(Interactor.demolitionDelaySeconds / Dt) + 1;
            for (int i = 0; i < frames; i++) yield return null;
            Interactor.TickPendingRemovals();
        }

        List<Vector3Int> RailLine(Vector3Int from, Facing dir, int n)
        {
            var cells = new List<Vector3Int>();
            for (int i = 0; i < n; i++)
            {
                var c = from + dir.Delta() * i;
                Carve2(c);
                Rails.CanPlace(c, RailKind.Flat, dir, out var why);
                Assert.IsTrue(Rails.Place(c, RailKind.Flat, dir), $"{c}: {why}");
                cells.Add(c);
            }
            return cells;
        }

        List<Vector3Int> BeltLine(Vector3Int from, Facing dir, int n)
        {
            var cells = new List<Vector3Int>();
            for (int i = 0; i < n; i++)
            {
                var c = from + dir.Delta() * i;
                Carve2(c);
                Assert.GreaterOrEqual(Net.Place(c, ConveyorKind.Straight, dir, true), 0, $"{c} 에 벨트를 못 놓았다");
                cells.Add(c);
            }
            return cells;
        }

        Dock PutDock(Vector3Int railEnd, Facing side, DockMode mode)
        {
            var cell = railEnd + side.Delta();
            Carve2(cell);
            Inv.Add(ItemDatabase.ItemOf(mode), 1);
            var d = Yard.InstallDock(cell, side.Opposite(), mode);
            Yard.CanInstallDock(cell, side.Opposite(), out var why);
            Assert.IsNotNull(d, $"{cell} 에 {mode} 를 못 놓았다: {why}");
            return d;
        }

        void MoveCartTo(Vector3Int railCell)
        {
            var stash = new List<Inventory.Slot>();
            if (Yard.CartPlaced)
            {
                stash.AddRange(Cart.Inventory.Contents());
                Cart.Inventory.Clear();
                Assert.IsTrue(Yard.RemoveCart(), "무대: 수레를 못 걷었다");
            }
            if (Inv.TotalCount(ItemType.Minecart) == 0) Inv.Add(ItemType.Minecart, 1);
            Yard.CanInstallCart(railCell, out var why);
            Assert.IsTrue(Yard.InstallCart(railCell), $"무대: {railCell} 에 수레를 못 놓았다: {why}");
            foreach (var slot in stash) Cart.Inventory.Add(slot.Type, slot.Count);
        }

        // ── 1. 용량 ─────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 티어별_칸수와_용량이_정확하고_가득_차면_더_안_들어간다()
        {
            var expected = new Dictionary<StorageTier, (int slots, int capacity)>
            {
                { StorageTier.Box, (20, 2000) },
                { StorageTier.Vault, (60, 6000) },
                { StorageTier.Container, (100, 10000) },
            };

            var sb = new StringBuilder("[검증] 저장고 용량 (구리로 가득 채운다)" + System.Environment.NewLine);
            int i = 0;
            foreach (var tier in Tiers)
            {
                var box = PutStorage(Cell(10 + i * 4, TestDepth, 10), tier);
                i++;
                var (slots, capacity) = expected[tier];

                Assert.AreEqual(tier, box.Tier);
                Assert.AreEqual(StorageSpec.DisplayName(tier), box.DisplayName);
                Assert.AreEqual(slots, box.Inventory.SlotCount, $"{box.DisplayName} 칸 수");
                Assert.AreEqual(capacity, box.Inventory.Capacity, $"{box.DisplayName} 용량");

                int put = box.Inventory.Add(ItemType.CopperOre, capacity + 500);
                sb.AppendLine($"        {box.DisplayName,-4} {slots,3}칸 — {capacity + 500}개를 넣으려 하면 {put}개 들어간다 " +
                              $"(사용 {box.Inventory.UsedSlots()}칸, 칸당 {box.Inventory.GetSlot(0).Count}개)");

                Assert.AreEqual(capacity, put, $"{box.DisplayName} 에 용량만큼 안 들어갔다");
                Assert.AreEqual(slots, box.Inventory.UsedSlots());
                Assert.AreEqual(Inventory.StackSize, box.Inventory.GetSlot(slots - 1).Count, "마지막 칸이 스택 100 으로 안 찼다");
                Assert.AreEqual(0, box.Inventory.Add(ItemType.CopperOre, 1), "가득 찼는데 더 들어갔다");
                Assert.AreEqual(0, box.Inventory.Add(ItemType.IronOre, 1), "가득 찼는데 다른 종류가 들어갔다");
                Assert.AreEqual(0, box.Inventory.RoomFor(ItemType.CopperOre));
            }
            Debug.Log(sb.ToString());
            yield return null;
        }

        // ── 2. 한 칸 차지·모양 ──────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 세_티어_모두_한_칸만_차지하고_크기와_재질이_서로_다르다()
        {
            var sb = new StringBuilder("[검증] 저장고 몸통 (한 칸 안에 드는가 / 서로 갈리는가)" + System.Environment.NewLine);
            var bodyMaterials = new List<Material>();
            var volumes = new List<float>();
            int i = 0;
            foreach (var tier in Tiers)
            {
                var cell = Cell(10 + i * 4, TestDepth, 20);
                i++;
                var box = PutStorage(cell, tier);

                var renderers = box.GetComponentsInChildren<MeshRenderer>();
                Assert.Greater(renderers.Length, 0, $"{box.DisplayName} 에 몸통이 없다");
                var bounds = renderers[0].bounds;
                foreach (var r in renderers) bounds.Encapsulate(r.bounds);

                const float eps = 1e-3f;
                Assert.GreaterOrEqual(bounds.min.x, cell.x - eps, $"{box.DisplayName} 이 옆 칸(-x)을 침범한다");
                Assert.LessOrEqual(bounds.max.x, cell.x + 1f + eps, $"{box.DisplayName} 이 옆 칸(+x)을 침범한다");
                Assert.GreaterOrEqual(bounds.min.z, cell.z - eps, $"{box.DisplayName} 이 옆 칸(-z)을 침범한다");
                Assert.LessOrEqual(bounds.max.z, cell.z + 1f + eps, $"{box.DisplayName} 이 옆 칸(+z)을 침범한다");
                Assert.GreaterOrEqual(bounds.min.y, cell.y - eps, $"{box.DisplayName} 이 아래 칸을 침범한다");
                Assert.LessOrEqual(bounds.max.y, cell.y + 1f + eps, $"{box.DisplayName} 이 위 칸을 침범한다");

                var body = box.transform.Find("Body");
                Assert.IsNotNull(body, $"{box.DisplayName} 에 Body 가 없다");
                // Destroy 는 프레임 끝까지 미뤄지므로 설치 직후엔 붙어 있되 꺼져 있다 — 꺼졌거나 없으면 된다(끼지 않는다).
                foreach (var col in box.GetComponentsInChildren<Collider>())
                    Assert.IsFalse(col.enabled, $"{box.DisplayName} 의 {col.name} 콜라이더가 켜져 있다(좁은 통로에서 플레이어가 낀다)");
                bodyMaterials.Add(body.GetComponent<MeshRenderer>().sharedMaterial);
                volumes.Add(body.localScale.x * body.localScale.y * body.localScale.z);

                sb.AppendLine($"        {box.DisplayName,-4} 몸통 {body.localScale.x:0.00}x{body.localScale.y:0.00}x{body.localScale.z:0.00}, " +
                              $"전체 {bounds.size.x:0.00}x{bounds.size.y:0.00}x{bounds.size.z:0.00}m, 부품 {renderers.Length}개, 칸 {cell}");
            }
            Debug.Log(sb.ToString());

            Assert.Less(volumes[0], volumes[1], "금고가 상자보다 커 보이지 않는다");
            Assert.Less(volumes[1], volumes[2], "컨테이너가 금고보다 커 보이지 않는다");
            Assert.AreNotEqual(bodyMaterials[0], bodyMaterials[1], "상자와 금고가 같은 색이다");
            Assert.AreNotEqual(bodyMaterials[1], bodyMaterials[2], "금고와 컨테이너가 같은 색이다");
            Assert.AreNotEqual(bodyMaterials[0], bodyMaterials[2], "상자와 컨테이너가 같은 색이다");
            Assert.AreEqual(3, Yard.BoxCount);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 같은_칸에_다른_티어를_겹쳐_놓을_수_없고_재고는_그대로다()
        {
            var cell = Cell(30, TestDepth, 30);
            var vault = PutStorage(cell, StorageTier.Vault);

            Inv.Add(ItemType.Container, 1);
            Inv.Add(ItemType.StorageBox, 1);
            bool canContainer = Yard.CanInstallBox(cell, out string why);
            var second = Yard.InstallBox(cell, 0f, -1, StorageTier.Container);
            var third = Yard.InstallBox(cell, 0f, -1, StorageTier.Box);

            Debug.Log($"[검증] 금고가 선 칸에 컨테이너/상자 설치 — 가능={canContainer} \"{why}\", 컨테이너={second != null}, 상자={third != null}, " +
                      $"저장고 {Yard.BoxCount}개, 재고 컨테이너 {Inv.TotalCount(ItemType.Container)} 상자 {Inv.TotalCount(ItemType.StorageBox)}");

            Assert.IsFalse(canContainer);
            StringAssert.Contains("금고", why, "거부 사유가 무엇이 막고 있는지 말하지 않는다");
            Assert.IsNull(second);
            Assert.IsNull(third);
            Assert.AreEqual(1, Yard.BoxCount);
            Assert.AreSame(vault, Yard.BoxAtCell(cell));
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Container), "실패했는데 재고가 줄었다");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.StorageBox), "실패했는데 재고가 줄었다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 재고가_없으면_금고를_못_놓는다()
        {
            var cell = Cell(32, TestDepth, 32);
            Carve2(cell);
            Inv.Clear();
            Assert.IsNull(Yard.InstallBox(cell, 0f, -1, StorageTier.Vault), "재고 없이 금고가 놓였다");
            Inv.Add(ItemType.StorageBox, 1);   // 상자 재고는 금고 재고가 아니다
            Assert.IsNull(Yard.InstallBox(cell, 0f, -1, StorageTier.Vault), "상자 재고로 금고가 놓였다");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.StorageBox));
            Assert.AreEqual(0, Yard.BoxCount);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 금고와_컨테이너는_90도_단위로_놓여_어떤_시선에서도_한_칸을_안_넘는다()
        {
            // 몸통이 칸을 거의 꽉 채워서(0.9 / 0.96) 45° 로 놓이면 대각선이 옆 칸으로 삐져나온다 — 90° 단위로 맞춘다.
            // 상자(0.8)는 예전 그대로 임의 각도다(세이브의 방향 복원이 쓴다 — MachineTests).
            var sb = new StringBuilder("[검증] 저장고 놓는 각도 (플레이어 시선 각도 → 실제 각도)" + System.Environment.NewLine);
            int i = 0;
            foreach (var tier in Tiers)
            {
                int j = 0;
                foreach (float look in new[] { 0f, 30f, 45f, 55f, 100f, 200f })
                {
                    var cell = Cell(8 + i * 3, TestDepth, 8 + j * 3);
                    j++;
                    Carve2(cell);
                    Inv.Add(ItemDatabase.ItemOf(tier), 1);
                    var box = Yard.InstallBox(cell, look, -1, tier);
                    Assert.IsNotNull(box, $"{tier} 를 못 놓았다 @ {cell}");
                    float actual = box.transform.eulerAngles.y;

                    var renderers = box.GetComponentsInChildren<MeshRenderer>();
                    var bounds = renderers[0].bounds;
                    foreach (var r in renderers) bounds.Encapsulate(r.bounds);
                    sb.AppendLine($"        {box.DisplayName,-4} {look,5:0}° → {actual,5:0}°, 전체 {bounds.size.x:0.00} x {bounds.size.z:0.00}m");

                    if (tier == StorageTier.Box)
                    {
                        Assert.AreEqual(look, actual, 0.5f, "상자는 시선 각도를 그대로 쓴다");
                    }
                    else
                    {
                        Assert.AreEqual(0f, Mathf.Repeat(actual, 90f) < 45f ? Mathf.Repeat(actual, 90f) : Mathf.Repeat(actual, 90f) - 90f, 0.5f,
                                        $"{box.DisplayName} 가 90° 배수가 아니다: {actual}");
                        Assert.LessOrEqual(bounds.size.x, 1.0f + 1e-3f, $"{box.DisplayName} 가 {look}° 에서 칸을 넘는다(x)");
                        Assert.LessOrEqual(bounds.size.z, 1.0f + 1e-3f, $"{box.DisplayName} 가 {look}° 에서 칸을 넘는다(z)");
                    }
                }
                i++;
            }
            Debug.Log(sb.ToString());
            yield return null;
        }

        // ── 3. 컨베이어 입력 ────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 컨베이어가_저장고로_넣고_용량이_차면_벨트가_뒤로_밀린다()
        {
            var sb = new StringBuilder("[검증] 컨베이어 → 저장고 (빈 채로 3개, 용량 직전까지 채운 뒤 4개)" + System.Environment.NewLine);
            int i = 0;
            foreach (var tier in Tiers)
            {
                int z = 10 + i * 8;
                i++;
                var belts = BeltLine(Cell(10, TestDepth, z), Facing.East, 3);
                var box = PutStorage(belts[2] + Facing.East.Delta(), tier);
                var entry = belts[0] - Facing.East.Delta();
                int capacity = box.Inventory.Capacity;

                // 빈 저장고: 넣은 것이 전부 들어간다
                for (int k = 0; k < 3; k++)
                {
                    Assert.IsTrue(Net.TryInject(entry, ItemType.IronOre), $"{box.DisplayName}: {k}번째 주입 실패");
                    Run(0.6f);
                }
                Run(3f);
                int arrived = box.Inventory.TotalCount(ItemType.IronOre);
                Assert.AreEqual(3, arrived, $"{box.DisplayName} 로 벨트가 못 넣었다");
                Assert.AreEqual(0, Net.ItemCount, "들어갔는데 벨트에 남았다");

                // 용량 2개 전: 2개는 들어가고 나머지는 벨트가 들고 기다린다(역압) — 사라지면 안 된다
                box.Inventory.Clear();
                box.Inventory.Add(ItemType.CopperOre, capacity - 2);
                for (int k = 0; k < 4; k++)
                {
                    Assert.IsTrue(Net.TryInject(entry, ItemType.CopperOre), $"{box.DisplayName}: 채운 뒤 {k}번째 주입 실패");
                    Run(0.6f);
                }
                Run(6f);

                sb.AppendLine($"        {box.DisplayName,-4} 빈 채 3개 → {arrived}개 도착 / 용량 {capacity} 직전에서 4개 → 저장고 {box.Inventory.TotalCount()}개, 벨트 위 {Net.ItemCount}개");
                Assert.AreEqual(capacity, box.Inventory.TotalCount(), $"{box.DisplayName} 이 정확히 용량까지 안 찼다");
                Assert.AreEqual(2, Net.ItemCount, "가득 찬 저장고 앞에서 넘친 2개가 벨트에서 사라졌다");

                // 자리가 나면 다시 들어간다
                box.Inventory.Remove(ItemType.CopperOre, 5);
                Run(4f);
                Assert.AreEqual(0, Net.ItemCount, "자리가 났는데 벨트가 안 풀렸다");
                Assert.AreEqual(capacity - 3, box.Inventory.TotalCount());
            }
            Debug.Log(sb.ToString());
            yield return null;
        }

        // ── 4. 하역장·적재장 ────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 하역장이_금고와_컨테이너로_초당_20개_내리고_적재장이_수레로_싣는다()
        {
            var sb = new StringBuilder("[검증] 하역장·적재장 ↔ 저장고" + System.Environment.NewLine);
            int i = 0;
            foreach (var tier in BigTiers)
            {
                // 하역장: 수레 → 저장고
                var line = RailLine(Cell(20, TestDepth, 12 + i * 20), Facing.North, 6);
                var unload = PutDock(line[5], Facing.East, DockMode.Unload);
                var box = PutStorage(unload.Cell + Facing.East.Delta(), tier);
                Cart.Inventory.Clear();   // 앞 회차에서 실려 남은 것이 있으면 비운다
                MoveCartTo(line[5]);
                Cart.Inventory.Add(ItemType.CopperOre, 100);
                Run(2f);
                int after2s = box.Inventory.TotalCount();
                Run(4f);
                int after6s = box.Inventory.TotalCount();

                // 적재장: 저장고 → 수레
                var line2 = RailLine(Cell(40, TestDepth, 12 + i * 20), Facing.North, 4);
                var load = PutDock(line2[3], Facing.East, DockMode.Load);
                var box2 = PutStorage(load.Cell + Facing.North.Delta(), tier);
                box2.Inventory.Add(ItemType.GoldOre, 50);
                MoveCartTo(line2[3]);
                Run(1f);
                int gold1s = Cart.Inventory.TotalCount(ItemType.GoldOre);
                Run(3f);
                int gold4s = Cart.Inventory.TotalCount(ItemType.GoldOre);
                i++;

                sb.AppendLine($"        {box.DisplayName,-4} 하역장 2초 {after2s}개(기대 40) / 6초 {after6s}개(기대 100) — 적재장 1초 {gold1s}개(기대 20) / 4초 {gold4s}개(기대 50)");
                Assert.AreEqual(40, after2s, 2, $"{box.DisplayName}: 초당 20개가 아니다");
                Assert.AreEqual(100, after6s);
                Assert.AreEqual(20, gold1s, 2);
                Assert.AreEqual(50, gold4s);
                Assert.AreEqual(0, box2.Inventory.TotalCount());
            }
            Debug.Log(sb.ToString());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 하역장과_적재장은_광석_여섯_종류를_전부_옮긴다_다이아몬드와_에메랄드_포함()
        {
            // 2e-1 이 다이아몬드·에메랄드를 광석에 추가했지만 하역장은 네 종류를 손으로 적은 목록을 써서
            // 새 광석만 안 옮겨졌다 — 컨테이너가 생기며 발견했다. 목록을 ItemDatabase.Ores 로 통일했다.
            var line = RailLine(Cell(20, TestDepth, 12), Facing.North, 6);
            var unload = PutDock(line[5], Facing.East, DockMode.Unload);
            var container = PutStorage(unload.Cell + Facing.East.Delta(), StorageTier.Container);
            Cart.Inventory.Clear();
            MoveCartTo(line[5]);
            foreach (var ore in ItemDatabase.Ores) Cart.Inventory.Add(ore, 10);
            Run(6f);

            var sb = new StringBuilder("[검증] 하역장 — 수레의 광석 여섯 종류 (각 10개) → 컨테이너" + System.Environment.NewLine);
            foreach (var ore in ItemDatabase.Ores)
            {
                sb.AppendLine($"        {ItemDatabase.DisplayName(ore),-6} 컨테이너 {container.Inventory.TotalCount(ore)} / 수레 {Cart.Inventory.TotalCount(ore)}");
                Assert.AreEqual(10, container.Inventory.TotalCount(ore), $"{ItemDatabase.DisplayName(ore)} 가 하역장으로 안 내려갔다");
                Assert.AreEqual(0, Cart.Inventory.TotalCount(ore));
            }

            // 적재장: 컨테이너 → 수레
            var line2 = RailLine(Cell(40, TestDepth, 12), Facing.North, 4);
            var load = PutDock(line2[3], Facing.East, DockMode.Load);
            var box2 = PutStorage(load.Cell + Facing.North.Delta(), StorageTier.Vault);
            foreach (var ore in ItemDatabase.Ores) box2.Inventory.Add(ore, 10);
            MoveCartTo(line2[3]);
            Run(6f);
            foreach (var ore in ItemDatabase.Ores)
            {
                sb.AppendLine($"        {ItemDatabase.DisplayName(ore),-6} 적재장 → 수레 {Cart.Inventory.TotalCount(ore)} / 금고 {box2.Inventory.TotalCount(ore)}");
                Assert.AreEqual(10, Cart.Inventory.TotalCount(ore), $"{ItemDatabase.DisplayName(ore)} 가 적재장으로 안 실렸다");
            }
            Debug.Log(sb.ToString());
            Assert.AreEqual(6, ItemDatabase.Ores.Length, "광석 목록이 여섯 종류가 아니다 — 이 테스트의 전제");
            yield return null;
        }

        // ── 5. 상점 앞 판매 합산 ────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 상점_앞_금고와_컨테이너의_내용물도_인벤과_합쳐_판다()
        {
            var door = bootstrap.Surface.ShopDoor;
            int dx = Mathf.FloorToInt(door.x) + 2, dz = Mathf.FloorToInt(door.z);
            var vault = PutStorage(new Vector3Int(dx, 0, dz + 2), StorageTier.Vault);
            var container = PutStorage(new Vector3Int(dx, 0, dz + 4), StorageTier.Container);
            var box = PutStorage(new Vector3Int(dx, 0, dz - 2), StorageTier.Box);

            vault.Inventory.Add(ItemType.CopperOre, 300);
            container.Inventory.Add(ItemType.CopperOre, 800);
            container.Inventory.Add(ItemType.GoldOre, 40);
            box.Inventory.Add(ItemType.CopperOre, 7);
            Inv.Add(ItemType.CopperOre, 2);

            int available = bootstrap.Shop.CountAvailable(ItemType.CopperOre);
            int copperPrice = PriceTable.SellPrice(ItemType.CopperOre);
            int before = bootstrap.Finances.Money;
            int paid = bootstrap.Shop.SellAll(ItemType.CopperOre);
            int paidGold = bootstrap.Shop.SellAll(ItemType.GoldOre);

            Debug.Log($"[검증] 상점 앞 금고·컨테이너·상자 합산 판매 — 인벤 2 + 금고 300 + 컨테이너 800 + 상자 7\n" +
                      $"        셈 {available}개 → 판매 {paid}원 (개당 {copperPrice}), 금 {paidGold}원, 돈 {before} → {bootstrap.Finances.Money}\n" +
                      $"        남은: 인벤 {Inv.TotalCount(ItemType.CopperOre)} 금고 {vault.Inventory.TotalCount()} 컨테이너 {container.Inventory.TotalCount()} 상자 {box.Inventory.TotalCount()}");

            Assert.AreEqual(1109, available);
            Assert.AreEqual(1109 * copperPrice, paid);
            Assert.AreEqual(40 * PriceTable.SellPrice(ItemType.GoldOre), paidGold, "컨테이너 안의 금이 안 팔렸다");
            Assert.AreEqual(0, Inv.TotalCount(ItemType.CopperOre) + vault.Inventory.TotalCount()
                               + container.Inventory.TotalCount() + box.Inventory.TotalCount());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 상점에서_멀리_있는_저장고는_판매에_안_들어간다()
        {
            var far = PutStorage(Cell(10, TestDepth, 10), StorageTier.Container);
            far.Inventory.Add(ItemType.CopperOre, 500);
            Assert.AreEqual(0, bootstrap.Shop.CountAvailable(ItemType.CopperOre), "지하 저 멀리 있는 컨테이너가 판매에 셈해졌다");
            yield return null;
        }

        // ── 6. 철거 ─────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 철거하면_저장고_아이템과_내용물이_전부_인벤으로_돌아온다()
        {
            int i = 0;
            foreach (var tier in BigTiers)
            {
                Inv.Clear();
                var box = PutStorage(Cell(10 + i * 4, TestDepth, 40), tier);
                i++;
                box.Inventory.Add(ItemType.CopperOre, 250);
                box.Inventory.Add(ItemType.IronOre, 40);

                bool removed = Yard.RemoveBox(box);
                Debug.Log($"[검증] {StorageSpec.DisplayName(tier)} 철거 — 성공={removed}, 남은 저장고 {Yard.BoxCount}개, " +
                          $"인벤: {ItemDatabase.DisplayName(ItemDatabase.ItemOf(tier))} {Inv.TotalCount(ItemDatabase.ItemOf(tier))}, " +
                          $"구리 {Inv.TotalCount(ItemType.CopperOre)}, 철 {Inv.TotalCount(ItemType.IronOre)}");

                Assert.IsTrue(removed);
                Assert.AreEqual(0, Yard.BoxCount, "철거했는데 저장고가 남아 있다");
                Assert.AreEqual(1, Inv.TotalCount(ItemDatabase.ItemOf(tier)), "저장고 아이템이 안 돌아왔다");
                Assert.AreEqual(250, Inv.TotalCount(ItemType.CopperOre));
                Assert.AreEqual(40, Inv.TotalCount(ItemType.IronOre));
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator 가득_찬_컨테이너_100칸은_자리가_없으면_철거되지_않고_아무것도_안_사라진다()
        {
            Inv.Clear();
            var cell = Cell(20, TestDepth, 50);
            var container = PutStorage(cell, StorageTier.Container);
            container.Inventory.Add(ItemType.CopperOre, container.Inventory.Capacity);
            Assert.AreEqual(100, container.Inventory.UsedSlots());
            string before = container.Inventory.ToString();

            bool removed = Yard.RemoveBox(container);

            Debug.Log($"[검증] 가득 찬 컨테이너(10,000개) 철거 — 성공={removed}, 컨테이너 {Yard.BoxCount}개 남음, " +
                      $"컨테이너 내용 {container.Inventory.TotalCount()}개, 인벤 {Inv.TotalCount()}개 (인벤 용량 {Inv.Capacity})");

            Assert.IsFalse(removed, "인벤에 다 못 들어가는데 철거됐다");
            Assert.AreEqual(1, Yard.BoxCount);
            Assert.AreSame(container, Yard.BoxAtCell(cell));
            Assert.AreEqual(before, container.Inventory.ToString(), "실패했는데 컨테이너 내용이 바뀌었다");
            Assert.AreEqual(0, Inv.TotalCount(), "실패했는데 인벤에 뭔가 들어왔다");
            Assert.AreEqual(0, Inv.TotalCount(ItemType.Container));
            yield return null;
        }

        [UnityTest]
        public IEnumerator 철거는_내용물과_저장고_아이템이_둘_다_들어갈_때만_된다_경계값()
        {
            // 플레이어 인벤은 18칸 = 1,800개. 컨테이너 안의 구리 1,800개는 18칸에 딱 들어가지만 컨테이너 아이템이 들어갈
            // 19번째 칸이 없다 — "내용물만 들어가면 된다" 로 판정하면 컨테이너가 사라진다. 1,700개면 17+1 = 18칸이라 된다.
            Inv.Clear();
            var cell = Cell(20, TestDepth, 55);
            var container = PutStorage(cell, StorageTier.Container);
            container.Inventory.Add(ItemType.CopperOre, 1800);

            bool tooMany = Yard.RemoveBox(container);
            Assert.IsFalse(tooMany, "내용물 18칸 + 컨테이너 1칸 = 19칸인데 철거됐다");
            Assert.AreEqual(1800, container.Inventory.TotalCount());
            Assert.AreEqual(0, Inv.TotalCount());

            container.Inventory.Remove(ItemType.CopperOre, 100);
            bool fits = Yard.RemoveBox(container);
            Debug.Log($"[검증] 철거 경계 — 1,800개: {(tooMany ? "됨" : "거부")} / 1,700개: {(fits ? "됨" : "거부")}, " +
                      $"인벤 구리 {Inv.TotalCount(ItemType.CopperOre)} 컨테이너 {Inv.TotalCount(ItemType.Container)}, 사용 {Inv.UsedSlots()}칸");

            Assert.IsTrue(fits, "17칸 + 1칸 = 18칸인데 거부됐다");
            Assert.AreEqual(0, Yard.BoxCount);
            Assert.AreEqual(1700, Inv.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Container));
            Assert.AreEqual(18, Inv.UsedSlots());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 철거_모드_좌클릭으로_금고와_컨테이너를_걷는다_이름이_안내에_뜬다()
        {
            int i = 0;
            foreach (var tier in BigTiers)
            {
                Inv.Clear();
                var boxCell = Cell(12 + i * 8, TestDepth, 20);
                i++;
                var stand = boxCell + Facing.South.Delta();
                Carve2(stand);
                var box = PutStorage(boxCell, tier);
                box.Inventory.Add(ItemType.GoldOre, 33);

                Teleport(bootstrap.PlayerController.transform, RailNetwork.FloorCenter(stand));
                Interactor.ToggleDemolitionMode();
                bool found = Interactor.TryGetRemovalTarget(out var target)
                             && target.Kind == ProjectMine.Player.SurfaceInteractor.RemovalKind.Box;
                string name = found ? target.DisplayName : "-";
                Interactor.HandleDemolitionClick();
                int rightAfter = Yard.BoxCount;
                yield return AdvancePastDemolitionDelay();
                Interactor.ToggleDemolitionMode();

                Debug.Log($"[검증] 철거 모드 — {StorageSpec.DisplayName(tier)}: 대상 \"{name}\", 좌클릭 직후 {rightAfter}개(흔드는 중) → 1초 뒤 {Yard.BoxCount}개, " +
                          $"인벤 {ItemDatabase.DisplayName(ItemDatabase.ItemOf(tier))} {Inv.TotalCount(ItemDatabase.ItemOf(tier))} / 금 {Inv.TotalCount(ItemType.GoldOre)}");

                Assert.IsTrue(found, $"{StorageSpec.DisplayName(tier)} 가 철거 대상으로 안 잡혔다");
                Assert.AreEqual(StorageSpec.DisplayName(tier), name);
                Assert.AreEqual(1, rightAfter, "좌클릭 직후 바로 없어졌다 — 흔드는 시간이 없다");
                Assert.AreEqual(0, Yard.BoxCount);
                Assert.AreEqual(1, Inv.TotalCount(ItemDatabase.ItemOf(tier)));
                Assert.AreEqual(33, Inv.TotalCount(ItemType.GoldOre));
            }
        }

        // ── 7. 설치(Q)·E 안내·열기 ──────────────────────────────────────────

        [UnityTest]
        public IEnumerator 핫바에서_금고를_고르고_Q로_놓으면_금고가_놓이고_E로_열린다()
        {
            Inv.Clear();
            Inv.SetSlot(0, ItemType.Vault, 2);
            Inv.SetSlot(1, ItemType.Container, 1);
            var cell = Cell(40, TestDepth, 40);

            Bar.Select(0);
            AimRig.AimAtFloor(bootstrap, cell, Facing.North);
            Assert.IsTrue(Interactor.TryGetPlan(out var plan));
            Interactor.UpdateGhost();
            bool ghostVisible = bootstrap.Yard.Ghost.Visible;
            var ghostCell = bootstrap.Yard.Ghost.Cell;
            string placementHint = Interactor.PlacementHint();

            Interactor.HandlePlace();
            var vault = Yard.BoxAtCell(cell);

            Bar.Deselect();   // 맨손 — 설치 안내가 E 안내를 가리지 않게
            string hint = Interactor.InteractHint();
            Interactor.HandleInteract();
            var view = bootstrap.MachineView;
            bool opened = view.IsOpen;
            string title = view.Title;
            Interactor.SetMachineOpen(false, null);

            Debug.Log($"[검증] 금고 Q 설치 — 계획 {plan.Pick.DisplayName}(변종 {plan.Pick.Variant}), 고스트 {ghostVisible}@{ghostCell}, 안내 \"{placementHint}\"\n" +
                      $"        놓임 {(vault != null ? vault.DisplayName : "안 놓임")}, 재고 금고 {Inv.TotalCount(ItemType.Vault)}, E 안내 \"{hint}\", E 로 열림={opened} 제목 \"{title}\"");

            Assert.AreEqual(PlaceableKind.StorageBox, plan.Pick.Kind);
            Assert.AreEqual((int)StorageTier.Vault, plan.Pick.Variant);
            Assert.IsTrue(plan.Allowed, plan.Reason);
            Assert.IsTrue(ghostVisible && ghostCell == cell, "고스트가 조준 칸에 안 떴다");
            StringAssert.Contains("금고", placementHint ?? "");
            Assert.IsNotNull(vault, "금고가 안 놓였다");
            Assert.AreEqual(StorageTier.Vault, vault.Tier);
            Assert.AreEqual(60, vault.Inventory.SlotCount);
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Vault), "핫바 칸에서 하나만 빠져야 한다");
            Assert.AreEqual("[E] 금고", hint);
            Assert.IsTrue(opened, "E 로 금고가 안 열렸다");
            Assert.AreEqual("금고", title);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 컨테이너_재고가_0이면_놓을_수_없고_안내가_컨테이너_재고_없음이다()
        {
            Inv.Clear();
            Inv.SetSlot(0, ItemType.Container, 0);   // 회색 0 — 재고 없음
            Bar.Select(0);
            AimRig.AimAtFloor(bootstrap, Cell(44, TestDepth, 44), Facing.North);
            Interactor.TryGetPlan(out var plan);
            Interactor.UpdateGhost();
            string hint = Interactor.PlacementHint();
            Interactor.HandlePlace();   // Q 를 눌러도 아무것도 안 놓인다

            Debug.Log($"[검증] 컨테이너 재고 0 — 허용={plan.Allowed}, 사유 \"{plan.Reason}\", 안내 \"{hint}\"");
            Assert.AreEqual(PlaceableKind.StorageBox, plan.Pick.Kind);
            Assert.AreEqual((int)StorageTier.Container, plan.Pick.Variant);
            Assert.IsFalse(plan.Allowed, "재고가 없는데 놓을 수 있다고 나온다");
            StringAssert.Contains("컨테이너", hint ?? "", "안내가 무엇의 재고가 없는지 말하지 않는다");
            StringAssert.Contains("재고", hint ?? "");
            Assert.IsNull(Yard.BoxAtCell(Cell(44, TestDepth, 44)), "재고 0 인데 Q 로 컨테이너가 놓였다");
            Assert.AreEqual(0, Yard.BoxCount);
            yield return null;
        }

        // ── 8. 상점 ─────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 상점에서_금고와_컨테이너를_사고_되팔_수_있다()
        {
            var shop = bootstrap.Shop;
            var vaultGood = new ShopGood(ShopGoodKind.StorageBox, (int)StorageTier.Vault);
            var containerGood = new ShopGood(ShopGoodKind.StorageBox, (int)StorageTier.Container);
            Inv.Clear();
            bootstrap.Finances.Earn(10000);
            int money = bootstrap.Finances.Money;

            Assert.IsTrue(shop.Buy(vaultGood));
            Assert.IsTrue(shop.Buy(containerGood));
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Vault));
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Container));
            Assert.AreEqual(money - PriceTable.VaultPrice - PriceTable.ContainerPrice, bootstrap.Finances.Money);

            // 여러 개 살 수 있다 (상자와 같다)
            Assert.AreEqual(2, shop.Buy(vaultGood, 2));
            Assert.AreEqual(3, Inv.TotalCount(ItemType.Vault));

            int sold = shop.Sell(containerGood) + shop.Sell(vaultGood);
            Debug.Log($"[검증] 금고 {PriceTable.VaultPrice} / 컨테이너 {PriceTable.ContainerPrice} — 되팔면 {sold}원 (70%: {vaultGood.Resale} + {containerGood.Resale})");
            Assert.AreEqual(630 + 1400, sold);
            Assert.AreEqual(0, Inv.TotalCount(ItemType.Container));
            Assert.AreEqual(2, Inv.TotalCount(ItemType.Vault));

            // 상자·금고·컨테이너는 "저장고" 구획에 판매기·언로더(2e-2 후속)와 함께 들어간다
            var inSection = new List<string>();
            foreach (var g in ShopCatalog.Of(ShopGoodKind.StorageBox)) inSection.Add(g.DisplayName);
            Assert.AreEqual(new[] { "상자", "금고", "컨테이너", "자동 판매기", "언로더" }, inSection.ToArray());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 상점_패널은_기준_해상도_1080을_넘지_않고_새_행이_전부_들어간다()
        {
            var view = bootstrap.ShopView;
            view.Open();
            yield return null;

            Debug.Log($"[검증] 상점 패널 — 내용 {view.ContentHeight:0}px / 패널 {view.PanelHeightValue:0}px / 기준 해상도 세로 {UiFactory.ReferenceHeight:0}px");

            Assert.LessOrEqual(view.PanelHeightValue, UiFactory.ReferenceHeight,
                "상점 패널이 기준 해상도(1080)보다 커서 실제 화면에서는 위·아래가 잘린다");
            Assert.LessOrEqual(view.ContentHeight, view.PanelHeightValue, "오른쪽 열 내용이 패널 밖으로 넘친다");

            foreach (var tier in Tiers)
            {
                var good = new ShopGood(ShopGoodKind.StorageBox, (int)tier);
                Assert.IsNotNull(view.BuyButtonOf(good), $"{good.DisplayName} 구매 버튼이 없다");
                string row = view.RowTextOf(good);
                Debug.Log($"[검증] 상점 행 — \"{row}\"");
                StringAssert.Contains(good.DisplayName, row);
                StringAssert.Contains(good.Price.ToString("N0"), row);
                // 배치모드 스크린샷에서 금고·컨테이너 행이 "20칸" 이라고 나온 것을 눈으로 잡았다(상자 값을 그대로 쓰고 있었다)
                StringAssert.Contains($"{StorageSpec.SlotCount(tier)}칸", row, $"{good.DisplayName} 행이 자기 칸 수를 말하지 않는다");
            }
            view.Close();
        }

        // ── 9. 보관함 UI ────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 컨테이너_100칸이_가득_차도_보관함_UI는_화면_안에_들어가고_글자가_안_넘친다()
        {
            // 100칸을 6종으로 정확히 채운다: 30 + 25 + 15 + 10 + 10 + 10 = 100칸, 10,000개.
            var full = new Inventory(StorageSpec.ContainerSlots);
            full.Add(ItemType.CopperOre, 3000);
            full.Add(ItemType.IronOre, 2500);
            full.Add(ItemType.GoldOre, 1500);
            full.Add(ItemType.GoldDust, 1000);
            full.Add(ItemType.DiamondOre, 1000);
            full.Add(ItemType.EmeraldOre, 1000);
            Assert.AreEqual(100, full.UsedSlots());
            Assert.AreEqual(10000, full.TotalCount());

            // 플레이어 인벤도 가득 — 헤더의 숫자가 가장 길어지는 경우다
            Inv.Clear();
            Inv.Add(ItemType.CopperOre, 900);
            Inv.Add(ItemType.IronOre, 900);

            Interactor.SetMachineOpen(true, full, "컨테이너");
            yield return null;

            var view = bootstrap.MachineView;
            Assert.IsTrue(view.IsOpen);
            var sb = new StringBuilder("[검증] 컨테이너 100칸 가득 — 보관함 UI" + System.Environment.NewLine);
            sb.AppendLine($"        헤더 \"{view.HeaderText}\"");
            sb.AppendLine($"        패널 {view.PanelSize.x:0} x {view.PanelSize.y:0} (기준 해상도 {UiFactory.ReferenceWidth:0} x {UiFactory.ReferenceHeight:0}), 행 {view.RowCount}, 버튼 {view.ButtonCount}");

            var texts = view.GetComponentsInChildren<Text>(true);
            int measured = 0;
            foreach (var t in texts)
            {
                if (t.name != "Header" && !t.name.StartsWith("Row_")) continue;
                float available = ((RectTransform)t.transform).rect.width;
                sb.AppendLine($"        {t.name,-18} 글자 {t.preferredWidth,7:0.0}px / 칸 {available,7:0.0}px");
                Assert.LessOrEqual(t.preferredWidth, available, $"{t.name} 글자가 칸을 넘친다 — 옆 버튼 밑으로 흘러 들어간다: \"{t.text}\"");
                measured++;
            }
            Debug.Log(sb.ToString());

            Assert.AreEqual(1 + 6, measured, "헤더 + 광석 6행을 다 재지 못했다");
            Assert.LessOrEqual(view.PanelSize.y, UiFactory.ReferenceHeight);
            Assert.LessOrEqual(view.PanelSize.x, UiFactory.ReferenceWidth);
            StringAssert.Contains("10,000/10,000개", view.HeaderText);
            StringAssert.Contains("100/100칸", view.HeaderText);

            // 패널 크기는 칸 수가 아니라 광석 종류(행)를 따라간다 — 상자 20칸과 같은 크기다
            Vector2 containerSize = view.PanelSize;
            Interactor.SetMachineOpen(false, null);
            yield return null;
            Interactor.SetMachineOpen(true, new Inventory(StorageSpec.BoxSlots), "상자");
            yield return null;
            Vector2 boxSize = bootstrap.MachineView.PanelSize;
            Debug.Log($"[검증] 패널 크기 — 컨테이너(100칸) {containerSize} / 상자(20칸) {boxSize}: 칸 수와 무관하게 행 수만 따라간다");
            Assert.AreEqual(containerSize.y, boxSize.y, 0.01f, "패널 높이가 칸 수에 따라 달라진다");
            Assert.AreEqual(containerSize.x, boxSize.x, 0.01f);
            Interactor.SetMachineOpen(false, null);
        }

        [UnityTest]
        public IEnumerator 컨테이너_UI에서_전부_꺼내기와_전부_넣기가_큰_수에서도_정확하다()
        {
            var container = PutStorage(Cell(20, TestDepth, 25), StorageTier.Container);
            container.Inventory.Add(ItemType.CopperOre, 3000);
            Inv.Clear();

            Interactor.SetMachineOpen(true, container.Inventory, container.DisplayName);
            yield return null;
            var view = bootstrap.MachineView;

            // 플레이어 인벤은 1,800개까지 — 전부 꺼내기는 들어가는 만큼만 옮긴다(넘치면 사라지면 안 된다)
            view.TakeAllButton(ItemType.CopperOre).onClick.Invoke();
            int inHand = Inv.TotalCount(ItemType.CopperOre);
            int inside = container.Inventory.TotalCount(ItemType.CopperOre);
            Debug.Log($"[검증] 전부 꺼내기 — 손 {inHand} + 컨테이너 {inside} = {inHand + inside} (처음 3,000)");
            Assert.AreEqual(3000, inHand + inside, "옮기다 아이템이 사라지거나 늘었다");
            Assert.AreEqual(1800, inHand, "인벤이 들어갈 만큼 가득 차지 않았다");

            // 전부 넣기 — 되돌아온다
            view.PutAllButton(ItemType.CopperOre).onClick.Invoke();
            Assert.AreEqual(0, Inv.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(3000, container.Inventory.TotalCount(ItemType.CopperOre));
            Interactor.SetMachineOpen(false, null);
        }

        // ── 10. 세이브 ──────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 저장하고_불러오면_금고와_컨테이너가_티어_칸수_내용_그대로_복원된다()
        {
            var yard = Yard;
            var boxCell = Cell(10, TestDepth, 30);
            var vaultCell = Cell(14, TestDepth, 30);
            var containerCell = Cell(18, TestDepth, 30);
            var box = PutStorage(boxCell, StorageTier.Box);
            var vault = PutStorage(vaultCell, StorageTier.Vault);
            var container = PutStorage(containerCell, StorageTier.Container);

            box.Inventory.Add(ItemType.GoldOre, 17);
            vault.Inventory.Add(ItemType.CopperOre, 4321);
            vault.Inventory.Add(ItemType.GoldDust, 55);
            container.Inventory.Add(ItemType.CopperOre, container.Inventory.Capacity);   // 100칸 가득
            string boxBefore = box.Inventory.ToString();
            string vaultBefore = vault.Inventory.ToString();
            string containerBefore = container.Inventory.ToString();
            Inv.Add(ItemType.Vault, 2);   // 미설치 재고도 같이 저장된다
            yield return null;

            var save = SaveSystem.Save(bootstrap.World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, yard);
            Assert.IsTrue(save.Ok, save.Message);
            long bytes = new FileInfo(savePath).Length;

            yard.Clear();
            Inv.Clear();
            yield return null;
            Assert.AreEqual(0, yard.BoxCount);

            var load = SaveSystem.Load(bootstrap.World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, yard);
            yield return null;

            var rBox = yard.BoxAtCell(boxCell);
            var rVault = yard.BoxAtCell(vaultCell);
            var rContainer = yard.BoxAtCell(containerCell);

            Debug.Log($"[검증] 저장고 세이브 왕복 (파일 버전 {SaveFormat.CurrentVersion}, 파일 {bytes:N0}바이트)\n" +
                      $"        상자 {(rBox != null ? rBox.Tier.ToString() : "없음")} / 금고 {(rVault != null ? $"{rVault.Tier} {rVault.Inventory.SlotCount}칸 {rVault.Inventory.TotalCount()}개" : "없음")} / " +
                      $"컨테이너 {(rContainer != null ? $"{rContainer.Tier} {rContainer.Inventory.SlotCount}칸 {rContainer.Inventory.TotalCount()}개" : "없음")}\n" +
                      $"        재고 금고 {Inv.TotalCount(ItemType.Vault)}");

            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(3, yard.BoxCount);
            Assert.IsNotNull(rBox); Assert.IsNotNull(rVault); Assert.IsNotNull(rContainer);
            Assert.AreEqual(StorageTier.Box, rBox.Tier);
            Assert.AreEqual(StorageTier.Vault, rVault.Tier);
            Assert.AreEqual(StorageTier.Container, rContainer.Tier);
            Assert.AreEqual(20, rBox.Inventory.SlotCount);
            Assert.AreEqual(60, rVault.Inventory.SlotCount);
            Assert.AreEqual(100, rContainer.Inventory.SlotCount);
            Assert.AreEqual(boxBefore, rBox.Inventory.ToString(), "상자 내용이 칸 단위로 복원되지 않았다");
            Assert.AreEqual(vaultBefore, rVault.Inventory.ToString(), "금고 내용이 칸 단위로 복원되지 않았다");
            Assert.AreEqual(containerBefore, rContainer.Inventory.ToString(), "컨테이너 100칸이 칸 단위로 복원되지 않았다");
            Assert.AreEqual(10000, rContainer.Inventory.TotalCount());
            Assert.AreEqual(2, Inv.TotalCount(ItemType.Vault), "미설치 재고가 복원되지 않았다");

            // 복원된 컨테이너가 진짜로 가득이다 (넣을 자리가 없다)
            Assert.AreEqual(0, rContainer.Inventory.RoomFor(ItemType.CopperOre), "복원된 컨테이너가 가득이 아니다");
        }

        [UnityTest]
        public IEnumerator 옛_버전_파일은_거부하고_망가진_티어_값은_그_저장고만_건너뛴다()
        {
            var vault = PutStorage(Cell(10, TestDepth, 35), StorageTier.Vault);
            vault.Inventory.Add(ItemType.CopperOre, 500);
            var container = PutStorage(Cell(14, TestDepth, 35), StorageTier.Container);
            container.Inventory.Add(ItemType.IronOre, 77);
            yield return null;

            var save = SaveSystem.Save(bootstrap.World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, Yard);
            Assert.IsTrue(save.Ok, save.Message);
            string original = File.ReadAllText(savePath);

            // 버전 11(2e-1) 파일은 거부한다 — 이 변경이 올린 바로 그 버전이다
            string current = $"\"version\": {SaveFormat.CurrentVersion}";
            StringAssert.Contains(current, original);
            File.WriteAllText(savePath, original.Replace(current, "\"version\": 11"));
            var oldReport = SaveSystem.Read(out var oldFile, savePath);
            Debug.Log($"[검증] 버전 11 파일 거부 — {oldReport.Status}: \"{oldReport.Message}\"");
            Assert.AreEqual(LoadStatus.VersionMismatch, oldReport.Status);
            Assert.IsNull(oldFile);

            // 범위 밖 티어(컨테이너 2 → 9)는 그 저장고만 건너뛰고 나머지는 복원한다 — 상자로 뭉개 놓으면 안의 것이 잘려 사라진다
            File.WriteAllText(savePath, original.Replace("\"tier\": 2", "\"tier\": 9"));
            Yard.Clear();
            Inv.Clear();
            var load = SaveSystem.Load(bootstrap.World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, Yard);
            yield return null;

            Debug.Log($"[검증] 티어 9(범위 밖) — 복원된 저장고 {Yard.BoxCount}개 (금고만 남아야 한다)");
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(1, Yard.BoxCount, "망가진 티어의 저장고가 복원됐거나 멀쩡한 금고까지 사라졌다");
            Assert.AreEqual(StorageTier.Vault, Yard.Boxes[0].Tier);
            Assert.AreEqual(500, Yard.Boxes[0].Inventory.TotalCount());
        }
    }
}
