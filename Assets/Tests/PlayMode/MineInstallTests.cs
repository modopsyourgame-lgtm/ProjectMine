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
using UnityEngine.TestTools;
using SurfaceInteractor = ProjectMine.Player.SurfaceInteractor;

namespace ProjectMine.Tests
{
    /// <summary>
    /// B-2 "광산 안 설치" — B-1 에서 막아 두었던 설치물 12종(컨베이어 8종·레일 2종·수레·추출기·저장고 3종·판매기·용광로·주조기·조합기·언로더·레버·하역장/적재장)이
    /// 광산 안(윗면 y=0 · 깊이 6 · 깊이 35)에 **설치되고 짧게 동작한다**. (B-1 에는 이 무대가 "설치가 막힌다" 를 증명하는 차단 테스트였다 — 그 차단이 걷혔으니 같은 무대가 이제 양성 증명이다.)
    ///
    /// 설치물마다 같은 세 가지를 본다 — 평평한 바닥에 설치 OK / 울퉁불퉁하거나 비어 있는 바닥은 사유와 함께 거부 / 평탄화로 다듬으면 설치 OK.
    /// 평탄화는 TerrainFlattener 를 직접 부른다(도구 UX 는 flatten-tool-ux 몫). 지지 판정은 PlacementGround 한 곳이라 거부 사유 문구가 설치물마다 같다.
    ///
    /// 레일·경사 레일·수레·추출기도 같은 판정으로 옮겨졌다(rails·extractor-vein 슬라이스) — 추출기는 광맥 윗면 위 칸이 자리이고 바닥이 곧 광맥이라, 울퉁불퉁은
    /// 칸 바닥 위 첫 표본층을 0.3 으로 만들어 낸다(비어 있음 시험은 광맥 재질 표본이 바닥이라 하지 않는다). 경사 레일·수레는 평탄화 사이클을 안 돈다(SkipFlatten).
    /// 레버·하역장은 MachineYard 자리 판정 사슬이라 세 가지를 다 본다.
    /// 판매기는 지상(y ≥ 0) 전용이라 깊이 행은 "지상에만 놓을 수 있다" 를 확인하고, 광산 윗면 행에서 설치·판매를 본다.
    /// </summary>
    public class MineInstallTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        string savePath;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        ConveyorNetwork Net => bootstrap.Yard.Conveyors;
        RailNetwork Rails => bootstrap.Yard.Rails;
        Inventory Inv => bootstrap.Inventory;
        SurfaceInteractor Interactor => bootstrap.Interactor;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            savePath = Path.Combine(Path.GetTempPath(), $"projectmine-mineinstall-{Random.Range(100000, 999999)}.json");
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            bootstrap.PlayerController.enabled = false;
            bootstrap.Miner.enabled = false;        // Tick 은 AimRig 가 직접 부른다
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
            bootstrap.Yard.enabled = false;         // 시간은 Step 으로 직접 민다
            bootstrap.Miner.pickaxe = PickaxeTier.Steel;   // 평탄화가 깎을 것이 있어도 등급이 모자라지 않게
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

        // ── 무대 ─────────────────────────────────────────────────────────────

        enum Row { Top, Depth6, Depth35 }

        static int RowY(Row row) => row == Row.Top ? 0 : WorldSettings.YOfDepth(row == Row.Depth6 ? 6 : 35);
        static string RowName(Row row) => row == Row.Top ? "광산 윗면(y=0)" : row == Row.Depth6 ? "깊이 6" : "깊이 35";

        const float Dt = 1f / 60f;
        static readonly Vector3Int East = Vector3Int.right;

        /// <summary>지상 평지(x &lt; 0) 칸. 프리미티브 바닥이라 복셀과 무관하다.</summary>
        static Vector3Int Ground(int x, int z) => new Vector3Int(x, 0, z);

        static Vector3Int MineTop(int x, int z) => new Vector3Int(x, 0, z);

        void Run(float seconds)
        {
            int steps = Mathf.RoundToInt(seconds / Dt);
            for (int i = 0; i < steps; i++) Yard.Step(Dt);
        }

        /// <summary>
        /// 평평한 방: x 방향으로 width 칸, 칸 + 위 칸을 비우고 바닥을 정수 평면으로 채운다. 둘레 재질은 약한 돌로 통일한다 — 지층 경계의 암반·광석이
        /// 평탄화(티어·인벤)와 섞이지 않게. 광산 윗면 행은 자연 윗면이 이미 평평하니 아무것도 안 한다.
        /// </summary>
        void FlatRoom(Row row, Vector3Int min, int width, int depthCells = 1)
        {
            if (row == Row.Top) return;
            CellStage.FillMaterial(World, new Vector3Int(min.x - 1, min.y - 3, min.z - 1), new Vector3Int(width + 2, 7, depthCells + 2), BlockType.WeakStone);
            CellStage.Room(World, min, new Vector3Int(width, 2, depthCells), BlockType.WeakStone);
        }

        FlattenPlan Flatten(Vector3Int cell)
        {
            var ctx = FlattenContext.Of(bootstrap.Miner, null);
            var plan = TerrainFlattener.TryFlatten(World, cell, ctx);
            World.FlushDirtyChunks();
            return plan;
        }

        /// <summary>울퉁불퉁하게 만든다 — 깊이 행은 바닥 위 첫 표본층을 0.3 으로(등치면 +0.107m), 윗면 행은 바닥 칸(y=-1) 네 열을 15cm 솟게.</summary>
        void MakeUneven(Row row, Vector3Int site)
        {
            if (row == Row.Top)
                for (int column = 0; column < WorldSettings.SamplesPerMeter * WorldSettings.SamplesPerMeter; column++)
                    CellStage.Bump(World, site + Vector3Int.down, column, 1.15f);
            else
                CellStage.HalfFill(World, site, 0.3f);
        }

        /// <summary>바닥의 한 표본(칸 아래 지지 칸 윗층, 열 0)을 비운다. 원래 밀도를 돌려준다.</summary>
        ushort PunchHole(Vector3Int site)
        {
            PlacementGround.Base(site, out int i0, out int j0, out int k0);
            int n = DensityField.Index(i0, j0 - 1, k0);
            ushort old = World.Field.Density[n];
            World.Field.Density[n] = 0;
            World.MarkDirtyRange(i0, j0 - 1, k0, i0, j0 - 1, k0);
            return old;
        }

        void RestoreHole(Vector3Int site, ushort density)
        {
            PlacementGround.Base(site, out int i0, out int j0, out int k0);
            World.Field.Density[DensityField.Index(i0, j0 - 1, k0)] = density;
            World.MarkDirtyRange(i0, j0 - 1, k0, i0, j0 - 1, k0);
        }

        // ── 1. 12종 × (평평 OK / 울퉁불퉁 거부 / 평탄화 후 OK) ──────────────────

        /// <summary>설치물 한 종류(변종)의 판정·설치 한 벌. Site 는 설치할 칸이다.</summary>
        sealed class Variant
        {
            public string Name;
            public Vector3Int Site;
            /// <summary>
            /// 모델이 새 지지 판정(PlacementGround)을 쓰고 거부 사유가 그 문구 그대로 나오는가 — 켜져 있으면 울퉁불퉁/비어 있음 거부 사유를 정확한 문구로 단언한다.
            /// 전 변종이 켜져 있다 — 평 레일·경사 레일·수레(rails 슬라이스), 추출기(extractor-vein 슬라이스). 경사 레일·수레는 평탄화 사이클을 안 돌아(SkipFlatten) 이 단언까지 안 가지만,
            /// 경사 레일의 사유는 RailTests 가 칸별로 본다. 추출기는 방이 없어(NoRoom) 울퉁불퉁만 단언하고 빈 바닥(NoFloor)은 안 본다.
            /// </summary>
            public bool JudgesFloor = true;
            /// <summary>x 방향 방 크기(칸 수) — 레버·하역장은 옆 레일 칸까지 평평해야 한다.</summary>
            public int Width = 1;
            /// <summary>경사 레일 — 방 대신 평탄한 계단 두 칸(칸과 그 앞 한 칸 위)을 만든다.</summary>
            public bool Stair;
            /// <summary>평탄화 사이클을 못 돌리는 변종(칸에 이미 설치물이 서 있다 — 수레가 얹힌 레일 칸, 경사 레일).</summary>
            public bool SkipFlatten;
            /// <summary>방(바닥 포함)을 직접 만들지 않는다 — 추출기는 광맥이 바닥이다. 바닥 표본을 비우는 시험(구멍)도 안 한다(광맥 재질 표본이 바닥이다).</summary>
            public bool NoRoom;
            /// <summary>광산 윗면 행에는 없다 — 경사 레일은 한 칸 위로 오르는데 윗면(y=0)의 위는 맵 밖이다.</summary>
            public bool NotOnTop;
            public System.Action<Variant, Row> Prepare;
            public System.Func<Variant, string> Probe;   // 놓을 수 있으면 null, 아니면 사유
            public System.Func<Variant, bool> Install;
            public Vector3Int VeinOrigin;
            public BlockType VeinType;
        }

        List<Variant> BuildVariants(Row row)
        {
            var list = new List<Variant>();
            int index = 0;
            Vector3Int NextSite()
            {
                int i = index++;
                return new Vector3Int(6 + (i % 10) * 5, RowY(row), 6 + (i / 10) * 8);
            }

            foreach (ConveyorKind kind in System.Enum.GetValues(typeof(ConveyorKind)))
            {
                var k = kind;
                list.Add(new Variant
                {
                    Name = $"컨베이어 {ConveyorSpec.DisplayName(k)}", Site = NextSite(),
                    Probe = v => Net.CanPlace(v.Site, out var why) ? null : why,
                    Install = v => Net.Place(v.Site, k, Facing.East, true) >= 0,
                });
            }

            foreach (StorageTier tier in System.Enum.GetValues(typeof(StorageTier)))
            {
                var t = tier;
                list.Add(new Variant
                {
                    Name = StorageSpec.DisplayName(t), Site = NextSite(),
                    Probe = v => Yard.CanInstallBox(v.Site, out var why) ? null : why,
                    Install = v => { Inv.Add(ItemDatabase.ItemOf(t), 1); return Yard.InstallBox(v.Site, 0f, -1, t) != null; },
                });
            }

            list.Add(new Variant
            {
                Name = "평 레일", Site = NextSite(),
                Probe = v => Yard.CanPlaceRail(v.Site, RailKind.Flat, Facing.East, out var why) ? null : why,
                Install = v => { Inv.Add(ItemType.Rail, 1); return Yard.PlaceRail(v.Site, RailKind.Flat, Facing.East); },
            });

            list.Add(new Variant
            {
                Name = "경사 레일", Site = NextSite(), Stair = true, SkipFlatten = true, NotOnTop = true,
                Probe = v => Yard.CanPlaceRail(v.Site, RailKind.Ramp, Facing.East, out var why) ? null : why,
                Install = v => { Inv.Add(ItemDatabase.ItemOf(RailKind.Ramp), 1); return Yard.PlaceRail(v.Site, RailKind.Ramp, Facing.East); },
            });

            list.Add(new Variant
            {
                Name = "수레", Site = NextSite(), SkipFlatten = true,
                Prepare = (v, r) => Assert.IsTrue(Rails.Place(v.Site, RailKind.Flat, Facing.East), $"무대: 수레가 얹힐 레일 {v.Site}"),
                Probe = v => Yard.CanInstallCart(v.Site, out var why) ? null : why,
                Install = v => { Inv.Add(ItemType.Minecart, 1); return Yard.InstallCart(v.Site); },
            });

            list.Add(new Variant
            {
                Name = "추출기", Site = NextSite(), NoRoom = true,
                Prepare = PlantVeinUnder,
                Probe = v => Yard.CanInstallExtractor(v.VeinOrigin, v.VeinType, out var why) ? null : why,
                Install = v => { Inv.Add(ItemType.ExtractorFixed, 1); return Yard.InstallExtractor(v.VeinOrigin, v.VeinType, ExtractorTier.Fixed) != null; },
            });

            list.Add(new Variant
            {
                Name = "판매기", Site = NextSite(),
                Probe = v => Yard.CanInstallVendor(v.Site, out var why) ? null : why,
                Install = v => { Inv.Add(ItemType.Vendor, 1); return Yard.InstallVendor(v.Site) != null; },
            });

            list.Add(new Variant
            {
                Name = "용광로", Site = NextSite(),
                Probe = v => Yard.CanInstallFurnace(v.Site, out var why) ? null : why,
                Install = v => { Inv.Add(ItemType.Furnace, 1); return Yard.InstallFurnace(v.Site) != null; },
            });

            list.Add(new Variant
            {
                Name = "주조기", Site = NextSite(),
                Probe = v => Yard.CanInstallCaster(v.Site, out var why) ? null : why,
                Install = v => { Inv.Add(ItemType.Caster, 1); return Yard.InstallCaster(v.Site) != null; },
            });

            list.Add(new Variant
            {
                Name = "조합기", Site = NextSite(),
                Probe = v => Yard.CanInstallCombiner(v.Site, out var why) ? null : why,
                Install = v => { Inv.Add(ItemType.Combiner, 1); return Yard.InstallCombiner(v.Site) != null; },
            });

            list.Add(new Variant
            {
                Name = "언로더", Site = NextSite(),
                Probe = v => Yard.CanInstallUnloader(v.Site, out var why) ? null : why,
                Install = v => { Inv.Add(ItemType.Unloader, 1); return Yard.InstallUnloader(v.Site, Facing.East) != null; },
            });

            list.Add(new Variant
            {
                Name = "레버", Site = NextSite(), Width = 2,
                Prepare = (v, r) => Assert.IsTrue(Rails.Place(v.Site + East, RailKind.Flat, Facing.East), $"무대: 레버 옆 레일 {v.Site + East}"),
                Probe = v => Yard.CanInstallLever(v.Site, Facing.East, out var why) ? null : why,
                Install = v => { Inv.Add(ItemType.Lever, 1); return Yard.InstallLever(v.Site, Facing.East) != null; },
            });

            foreach (DockMode mode in System.Enum.GetValues(typeof(DockMode)))
            {
                var m = mode;
                list.Add(new Variant
                {
                    Name = m == DockMode.Unload ? "하역장" : "적재장", Site = NextSite(), Width = 2,
                    Prepare = (v, r) => Assert.IsTrue(Rails.Place(v.Site + East, RailKind.Flat, Facing.East), $"무대: 하역장 옆 레일 {v.Site + East}"),
                    Probe = v => Yard.CanInstallDock(v.Site, Facing.East, out var why) ? null : why,
                    Install = v => { Inv.Add(ItemDatabase.ItemOf(m), 1); return Yard.InstallDock(v.Site, Facing.East, m) != null; },
                });
            }
            return list;
        }

        /// <summary>
        /// 추출기 칸(Site) 바로 아래에 광맥을 심는다 — 자연 광맥과 겹치면 자기 몫 자리(x +0~3, z +0~5: 다른 설치물 자리와 안 겹친다) 안에서 한 칸씩 밀어 빈 자리를 찾는다.
        /// 심으면 추출기 칸도 비워 둔다(VeinStage).
        /// </summary>
        void PlantVeinUnder(Variant v, Row row)
        {
            for (int dz = 0; dz <= 5; dz++)
            for (int dx = 0; dx <= 3; dx++)
            {
                var site = v.Site + new Vector3Int(dx, 0, dz);
                var origin = site - new Vector3Int(1, 3, 1);
                if (!VeinStage.Plant(World, origin, BlockType.CopperVein)) continue;
                v.Site = site;
                v.VeinOrigin = origin;
                v.VeinType = BlockType.CopperVein;
                CellStage.FillMaterial(World, site, new Vector3Int(1, 2, 1), BlockType.WeakStone);   // 비워진 칸·위 칸의 재질(평탄화가 깎을 표본)
                return;
            }
            Assert.Fail($"광맥을 심을 빈 자리를 못 찾았다 ({v.Site} 부근)");
        }

        static string Where(Row row, Variant v) => $"[{RowName(row)}] {v.Name} {v.Site}";

        void RunMatrix(Row row)
        {
            var sb = new StringBuilder($"[검증] 설치물 12종 — {RowName(row)}: 평평 OK / 울퉁불퉁 거부 / 비어 있음 거부 / 평탄화 뒤 OK / 설치" + System.Environment.NewLine);
            var variants = BuildVariants(row);
            if (row == Row.Top) variants.RemoveAll(x => x.NotOnTop);

            // 1) 평평한 방 + 맥락
            foreach (var v in variants)
            {
                if (!v.NoRoom)
                {
                    if (v.Stair)
                    {
                        CellStage.FillMaterial(World, new Vector3Int(v.Site.x - 1, v.Site.y - 3, v.Site.z - 1), new Vector3Int(4, 8, 3), BlockType.WeakStone);
                        CellStage.StairUp(World, v.Site, Facing.East, 1, BlockType.WeakStone);
                    }
                    else FlatRoom(row, v.Site, v.Width);
                }
                v.Prepare?.Invoke(v, row);
            }
            World.FlushDirtyChunks();

            foreach (var v in variants)
            {
                // 판매기는 지상 전용: 깊이 행은 어떤 바닥이든 이 사유가 먼저다 — 윗면 행에서만 새 판정을 본다
                if (v.Name == "판매기" && row != Row.Top)
                {
                    string why = v.Probe(v);
                    Assert.AreEqual(MachineYard.VendorGroundOnlyReason, why, Where(row, v) + ": 깊이 칸 판매기는 지상 전용 사유가 먼저다");
                    Assert.IsFalse(v.Install(v), Where(row, v) + ": 깊이 칸에 판매기가 설치됐다");
                    sb.AppendLine($"        {v.Name,-8} 지상 전용: \"{why}\"");
                    continue;
                }

                // 2) 평평한 바닥 → 설치 가능
                string flat = v.Probe(v);
                if (flat != null) { Assert.Fail(Where(row, v) + $": 평평한 바닥인데 거부됐다 — {flat}"); }

                // 3) 울퉁불퉁 → 사유와 함께 거부 / 비어 있음 → 사유와 함께 거부 (그 칸에 설치물이 이미 서 있지 않은 변종만)
                string uneven = null, hole = null, afterFlatten = null;
                // 윗면 행의 추출기는 사이클을 안 돈다 — 윗면 복원(SurfaceFill)이 바닥인 광맥 윗칸의 재질을 덮어쓴다
                if (!v.SkipFlatten && !(v.NoRoom && row == Row.Top))
                {
                    MakeUneven(row, v.Site);
                    uneven = v.Probe(v);
                    if (v.JudgesFloor) Assert.AreEqual(PlacementGround.UnevenReason, uneven, Where(row, v) + ": 울퉁불퉁 바닥의 거부 사유");

                    // 되돌려서(평탄화 또는 윗면 복원) 평평 → 빈 바닥 만들기
                    if (row == Row.Top) CellStage.SurfaceFill(World, v.Site + Vector3Int.down, BlockType.WeakStone);
                    else
                    {
                        var plan = Flatten(v.Site);
                        Assert.IsTrue(plan.Ok, Where(row, v) + $": 울퉁불퉁 바닥 평탄화가 거부됐다 — {plan.Reason}");
                    }
                    afterFlatten = v.Probe(v);
                    Assert.IsNull(afterFlatten, Where(row, v) + $": 울퉁불퉁 바닥을 다듬었는데 거부됐다 — {afterFlatten}");

                    if (!v.NoRoom)
                    {
                        ushort old = PunchHole(v.Site);
                        hole = v.Probe(v);
                        if (v.JudgesFloor) Assert.AreEqual(PlacementGround.NoFloorReason, hole, Where(row, v) + ": 바닥이 빈 칸의 거부 사유");

                        // 4) 다듬어서 → 설치 가능. 윗면 행은 구멍을 직접 되메운다 — 측정(아래 "평탄화 계획을 잰다" 테스트): y=0 칸의 비어 있는 바닥은 평탄화가 허용하지만
                        //    솟거나 움푹한 바닥은 L0·L1 이 맵 밖이라 OutOfMap 으로 거부한다. 그래서 윗면 행의 "울퉁불퉁 → 다듬기" 는 윗면 복원(SurfaceFill)으로 만든다.
                        if (row == Row.Top) RestoreHole(v.Site, old);
                        else
                        {
                            var plan = Flatten(v.Site);
                            Assert.IsTrue(plan.Ok, Where(row, v) + $": 빈 바닥 평탄화가 거부됐다 — {plan.Reason}");
                        }
                        afterFlatten = v.Probe(v);
                        Assert.IsNull(afterFlatten, Where(row, v) + $": 빈 바닥을 다듬었는데 거부됐다 — {afterFlatten}");
                    }
                }

                // 5) 실제 설치
                Assert.IsTrue(v.Install(v), Where(row, v) + ": 설치가 안 됐다");
                sb.AppendLine($"        {v.Name,-8} {v.Site,-14} 평평={(flat ?? "OK")} / 울퉁불퉁=\"{uneven ?? "-"}\" / 비어 있음=\"{hole ?? "-"}\" / 다듬은 뒤={(afterFlatten ?? "OK")}");
            }
            Debug.Log(sb.ToString());
        }

        [UnityTest]
        public IEnumerator 광산_윗면에서_설치물_12종이_평평하면_놓이고_울퉁불퉁하거나_비면_사유와_함께_거부되고_다듬으면_놓인다()
        {
            RunMatrix(Row.Top);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 깊이_6에서_설치물_12종이_평평하면_놓이고_울퉁불퉁하거나_비면_사유와_함께_거부되고_평탄화하면_놓인다()
        {
            RunMatrix(Row.Depth6);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 깊이_35에서_설치물_12종이_평평하면_놓이고_울퉁불퉁하거나_비면_사유와_함께_거부되고_평탄화하면_놓인다()
        {
            RunMatrix(Row.Depth35);
            yield return null;
        }

        /// <summary>
        /// **측정만 한다(단언 없음).** 광산 윗면(y=0) 칸은 칸 안 표본(L0·L1)이 맵 밖이라 평탄화가 쓸 수 있는지 불확실했다 — 윗면 행은 그래서 평탄화 대신 윗면 복원(SurfaceFill)으로
        /// "다듬은 뒤" 를 만든다. 윗면 칸과 그 아래(y=-1) 칸에 TerrainFlattener.Plan 을 걸어 거부 사유를 로그로 남긴다 — 윗면에서 Uneven 이 "평탄화 도구로 다듬을 수 있다" 를 말하는데
        /// 그게 거짓이 아닌지 이 로그로 본다(결과는 보고서·DEVLOG 몫이고, 도구 쪽 동작은 flatten-tool-ux 슬라이스의 결정이다).
        /// </summary>
        [UnityTest]
        public IEnumerator 광산_윗면_칸과_그_아래_칸의_평탄화_계획을_잰다_로그만()
        {
            var ctx = FlattenContext.Of(bootstrap.Miner, null);   // Setup 이 강철 곡괭이를 들렸다
            var sb = new StringBuilder("[측정] 광산 윗면(y=0) 칸과 그 아래(y=-1) 칸의 평탄화 계획 (TerrainFlattener.Plan)" + System.Environment.NewLine);

            void Report(string label, Vector3Int cell)
            {
                var verdict = PlacementGround.Evaluate(World.Field, cell, out float dev);
                var plan = TerrainFlattener.Plan(World, cell, ctx);
                sb.AppendLine($"        {label,-30} 칸 {cell}: 설치 판정 {verdict}(어긋남 {dev:0.000}m) → 평탄화 " +
                              (plan.Ok ? $"허용 (변경 {plan.ChangeCount}개{(plan.AlreadyFlat ? ", 이미 평평" : "")})" : $"거부 {plan.Refusal} \"{plan.Reason}\""));
            }

            // 윗면 칸 (x, 0, z)
            var top = MineTop(46, 40);
            Report("자연 윗면", top);
            for (int column = 0; column < WorldSettings.SamplesPerMeter * WorldSettings.SamplesPerMeter; column++)
                CellStage.Bump(World, top + Vector3Int.down, column, 1.15f);
            Report("윗면 바닥이 15cm 솟음", top);
            CellStage.SurfaceFill(World, top + Vector3Int.down, BlockType.WeakStone);
            ushort natural = PunchHole(top);
            Report("윗면 바닥 한 표본이 비었음", top);
            RestoreHole(top, DensityScale.FromFloat(0.6f));   // 움푹 파인 바닥: 표본은 고체지만 0.75 가 아니라 0.6 (곡괭이가 윗면을 살짝 긁은 모양)
            Report("윗면 바닥이 움푹함(0.6)", top);
            RestoreHole(top, natural);

            // 윗면 아래 첫 칸 (x, -1, z) — 비울 칸 위쪽(y=0 칸)이 맵 밖이다
            var under = MineTop(50, 40) + Vector3Int.down;
            Report("y=-1 칸, 자연 지표층", under);
            for (int column = 0; column < WorldSettings.SamplesPerMeter * WorldSettings.SamplesPerMeter; column++)
                CellStage.Bump(World, under + Vector3Int.down, column, 1.15f);
            Report("y=-1 칸, 바닥(y=-2)이 15cm 솟음", under);
            Debug.Log(sb.ToString());
            yield return null;
        }

        // ── 2. 짧은 동작 ──────────────────────────────────────────────────────

        /// <summary>동작 무대 한 줄(lane)의 시작 칸. x 20 부터 동쪽으로 깐다 — 입구 트렌치(x 2~15)·위 행렬(z 6~22)과 안 겹친다.</summary>
        Vector3Int Lane(Row row, int lane) => new Vector3Int(20, RowY(row), 34 + lane * 3);

        void RunBehaviors(Row row)
        {
            var log = new StringBuilder($"[검증] 설치물 12종 짧은 동작 — {RowName(row)}" + System.Environment.NewLine);

            // 컨베이어 → 금고: 직진 3칸 + 금고. 광석 하나를 얹으면 상자에 닿는다
            {
                var a = Lane(row, 0);
                FlatRoom(row, a, 5);
                for (int i = 0; i < 3; i++) Assert.GreaterOrEqual(Net.Place(a + East * i, ConveyorKind.Straight, Facing.East, true), 0, $"{RowName(row)}: 벨트 {a + East * i}");
                Inv.Add(ItemDatabase.ItemOf(StorageTier.Vault), 1);
                var vault = Yard.InstallBox(a + East * 3, 0f, -1, StorageTier.Vault);
                Assert.IsNotNull(vault, $"{RowName(row)}: 금고");
                Assert.IsTrue(Net.TryInject(a - East, ItemType.CopperOre));
                Run(4f);
                Assert.AreEqual(1, vault.Inventory.TotalCount(ItemType.CopperOre), $"{RowName(row)}: 컨베이어가 광석을 금고까지 못 옮겼다");
                log.AppendLine($"        컨베이어 → 금고: 광석 1개 도착 ({a} → {a + East * 3})");
            }

            // 컨베이어 → 용광로: 광석이 녹는다
            Furnace furnace;
            {
                var a = Lane(row, 1);
                FlatRoom(row, a, 5);
                for (int i = 0; i < 2; i++) Assert.GreaterOrEqual(Net.Place(a + East * i, ConveyorKind.Straight, Facing.East, true), 0);
                Inv.Add(ItemType.Furnace, 1);
                furnace = Yard.InstallFurnace(a + East * 2);
                Assert.IsNotNull(furnace, $"{RowName(row)}: 용광로");
                Assert.IsTrue(Net.TryInject(a - East, ItemType.CopperOre));
                Run(4f);
                Assert.IsTrue(furnace.OreBuffer.TotalCount() > 0 || furnace.MoltenAmount > 0, $"{RowName(row)}: 용광로가 광석을 못 받았다");
                log.AppendLine($"        컨베이어 → 용광로: {furnace}");
            }

            // 용광로 옆 주조기·조합기가 용광로를 찾아 붙는다
            {
                var a = Lane(row, 2);
                FlatRoom(row, a - East, 5);
                Inv.Add(ItemType.Furnace, 1); Inv.Add(ItemType.Caster, 1); Inv.Add(ItemType.Combiner, 1);
                Assert.IsNotNull(Yard.InstallFurnace(a), "용광로");
                var caster = Yard.InstallCaster(a + East);
                var combiner = Yard.InstallCombiner(a - East);
                Assert.IsNotNull(caster, $"{RowName(row)}: 주조기"); Assert.IsNotNull(combiner, $"{RowName(row)}: 조합기");
                Run(0.1f);
                Assert.AreEqual(1, caster.LinkedCount, $"{RowName(row)}: 주조기가 옆 용광로에 안 붙었다");
                Assert.AreEqual(1, combiner.LinkedCount, $"{RowName(row)}: 조합기가 옆 용광로에 안 붙었다");
                log.AppendLine($"        주조기·조합기: 옆 용광로 {caster.LinkedCount}/{combiner.LinkedCount} 연결");
            }

            // 저장고 → 언로더 → 컨베이어 → 저장고
            {
                var a = Lane(row, 3);
                FlatRoom(row, a, 6);
                Inv.Add(ItemType.StorageBox, 2); Inv.Add(ItemType.Unloader, 1);
                var source = Yard.InstallBox(a);
                var unloader = Yard.InstallUnloader(a + East, Facing.East);
                Assert.IsNotNull(source, "원본 상자"); Assert.IsNotNull(unloader, $"{RowName(row)}: 언로더");
                for (int i = 2; i < 4; i++) Assert.GreaterOrEqual(Net.Place(a + East * i, ConveyorKind.Straight, Facing.East, true), 0);
                var sink = Yard.InstallBox(a + East * 4);
                Assert.IsNotNull(sink, "받는 상자");
                source.Inventory.Add(ItemType.IronOre, 3);
                Run(5f);
                Assert.Greater(sink.Inventory.TotalCount(ItemType.IronOre), 0, $"{RowName(row)}: 언로더가 저장고에서 컨베이어로 못 꺼냈다");
                log.AppendLine($"        저장고 → 언로더 → 컨베이어 → 저장고: 받는 상자 {sink.Inventory.TotalCount(ItemType.IronOre)}개 (원본 {source.Inventory.TotalCount(ItemType.IronOre)}개 남음)");
            }

            // 레일 + 레버 + 수레: 레버를 당기면 수레가 반대편 끝으로 간다 (하역장이 그 끝에 붙는다)
            {
                var a = Lane(row, 4);
                var lever = a;                              // 레버: 레일 사슬 서쪽 끝 옆
                var rail0 = a + East;
                FlatRoom(row, a, 9);
                var rails = new List<Vector3Int>();
                for (int i = 0; i < 6; i++)
                {
                    var c = rail0 + East * i;
                    Assert.IsTrue(Rails.Place(c, RailKind.Flat, Facing.East), $"{RowName(row)}: 레일 {c}");
                    rails.Add(c);
                }
                Inv.Add(ItemType.Lever, 1); Inv.Add(ItemType.Dock, 1); Inv.Add(ItemType.Minecart, 1);
                var leverObj = Yard.InstallLever(lever, Facing.East);
                Assert.IsNotNull(leverObj, $"{RowName(row)}: 레버");
                var dockObj = Yard.InstallDock(rails[rails.Count - 1] + East, Facing.West, DockMode.Unload);
                Assert.IsNotNull(dockObj, $"{RowName(row)}: 하역장");
                Assert.IsTrue(Yard.InstallCart(rails[0]), $"{RowName(row)}: 수레");
                Assert.IsTrue(leverObj.IsWired && dockObj.IsWired, "레버·하역장이 레일에 안 붙었다");

                Assert.IsTrue(Yard.PullLever(leverObj, null, out string why), why);
                int frames = 0;
                while (bootstrap.Cart.IsTraveling && frames < 2000) { Yard.Step(Dt); frames++; }
                Assert.IsFalse(bootstrap.Cart.IsTraveling, $"{RowName(row)}: 수레가 2000프레임 안에 안 섰다");
                Assert.IsTrue(Yard.CartRailCell(out var under) && under == rails[rails.Count - 1], $"{RowName(row)}: 수레가 반대편 끝 레일에 안 섰다 ({(Yard.CartRailCell(out var u2) ? u2.ToString() : "레일 밖")})");
                log.AppendLine($"        레일 6칸 + 레버 + 수레 + 하역장: 수레가 {frames}프레임에 반대편 끝 {under} 도착");
            }

            // 추출기 → 컨베이어 → 상자: 광맥에 붙은 추출기가 산출한다 (고정형 0.07개/초)
            {
                var v = new Variant { Site = Lane(row, 5) };
                PlantVeinUnder(v, row);
                // 벨트·상자 칸은 바닥(광맥 윗칸)을 건드리지 않고 칸만 비운다 — 바닥을 채우면 광맥 재질이 덮인다
                var belt = v.Site + East;
                var boxCell = v.Site + East * 2;
                CellStage.ClearCell(World, belt);
                CellStage.ClearCell(World, boxCell);
                CellStage.FillMaterial(World, belt, new Vector3Int(2, 1, 1), BlockType.WeakStone);
                Inv.Add(ItemType.ExtractorLarge, 1); Inv.Add(ItemType.StorageBox, 1);
                var extractor = Yard.InstallExtractor(v.VeinOrigin, v.VeinType, ExtractorTier.Large);
                Assert.IsNotNull(extractor, $"{RowName(row)}: 추출기");
                Assert.GreaterOrEqual(Net.Place(belt, ConveyorKind.Straight, Facing.East, true), 0, $"{RowName(row)}: 추출기 옆 벨트 {belt}");
                var sink = Yard.InstallBox(boxCell);
                Assert.IsNotNull(sink, $"{RowName(row)}: 추출기 앞 상자 {boxCell}");
                for (int i = 0; i < 130; i++) Yard.Step(0.1f);   // 13초 — 대형은 10초에 1개
                int got = sink.Inventory.TotalCount() + extractor.Inventory.TotalCount();
                Assert.Greater(got, 0, $"{RowName(row)}: 추출기가 아무것도 못 뽑았다");
                log.AppendLine($"        추출기(대형) → 컨베이어 → 상자: 13초 동안 {got}개 ({extractor.Produced})");
            }

            // 판매기 (윗면 행만): 컨베이어 → 판매기 — 광석이 팔려 소지금이 오른다
            if (row == Row.Top)
            {
                var a = Lane(row, 6);
                for (int i = 0; i < 2; i++) Assert.GreaterOrEqual(Net.Place(a + East * i, ConveyorKind.Straight, Facing.East, true), 0);
                Inv.Add(ItemType.Vendor, 1);
                var vendor = Yard.InstallVendor(a + East * 2);
                Assert.IsNotNull(vendor, "광산 윗면 판매기");
                int money = bootstrap.Finances.Money;
                Assert.IsTrue(Net.TryInject(a - East, ItemType.IronOre));
                Run(4f);
                Assert.AreEqual(1, vendor.SoldCount, "판매기가 광석을 못 팔았다");
                Assert.Greater(bootstrap.Finances.Money, money, "판 돈이 소지금에 안 들어왔다");
                log.AppendLine($"        컨베이어 → 판매기: {vendor} (소지금 {money} → {bootstrap.Finances.Money})");
            }
            Debug.Log(log.ToString());
        }

        [UnityTest]
        public IEnumerator 광산_윗면에서_설치한_12종이_짧게_동작한다()
        {
            RunBehaviors(Row.Top);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 깊이_6에서_설치한_12종이_짧게_동작한다()
        {
            RunBehaviors(Row.Depth6);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 깊이_35에서_설치한_12종이_짧게_동작한다()
        {
            RunBehaviors(Row.Depth35);
            yield return null;
        }

        // ── 3. 인터랙터 경로 — 같은 계획이 HUD·고스트·Q 에 나온다 ─────────────────

        void Hold(ItemType item, int stock)
        {
            Inv.Clear();
            Inv.SetSlot(0, item, stock);
            bootstrap.Hotbar.Select(0);
        }

        /// <summary>
        /// 핫바에 든 설치물을 조준 칸에 두고 세 가지를 같은 계획으로 본다: 평평 → 초록 / 울퉁불퉁 → 빨강+사유(안내 한 줄·고스트 사유가 같다) / 다듬기 → 초록 → Q 로 놓임.
        /// context 는 조준한 뒤(AimRig 가 칸을 비운 뒤) 옆 레일 같은 맥락을 만든다. count 는 이 종류가 몇 개 놓였나.
        /// </summary>
        void CheckAimedPlan(string name, ItemType item, Vector3Int cell, bool top, System.Action context, System.Func<int> count)
        {
            Hold(item, 3);
            AimRig.AimAtFloor(bootstrap, cell, Facing.East);
            context?.Invoke();
            AimRig.LookAtFloor(bootstrap, cell);

            // 1) 평평 → 초록
            Assert.IsTrue(Interactor.TryGetPlan(out var plan), $"{name}: 계획이 안 나온다");
            Assert.AreEqual(cell, plan.Cell, $"{name}: 조준 칸이 무대와 다르다");
            Assert.IsTrue(plan.Allowed, $"{name}: 평평한 바닥인데 거부됐다 — {plan.Reason}");
            Interactor.UpdateGhost();
            Assert.IsTrue(Yard.Ghost.Visible && Yard.Ghost.Allowed, $"{name}: 평평한 바닥인데 고스트가 초록이 아니다");

            // 2) 울퉁불퉁 → 빨강 + 사유 (HUD 안내 한 줄과 고스트가 같은 문구)
            MakeUneven(top ? Row.Top : Row.Depth6, cell);
            bootstrap.Miner.Tick(false, 0f);
            Assert.IsTrue(Interactor.TryGetPlan(out plan));
            Assert.AreEqual(cell, plan.Cell, $"{name}: 울퉁불퉁 바닥에서 조준 칸이 바뀌었다");
            Assert.IsFalse(plan.Allowed, $"{name}: 울퉁불퉁한 바닥인데 허용이다");
            Assert.AreEqual(PlacementGround.UnevenReason, plan.Reason, $"{name}: 거부 사유");
            StringAssert.Contains(PlacementGround.UnevenReason, Interactor.PlacementHint() ?? "", $"{name}: 안내 한 줄에 사유가 없다");
            Interactor.UpdateGhost();
            Assert.IsTrue(Yard.Ghost.Visible, $"{name}: 고스트가 안 뜬다");
            Assert.IsFalse(Yard.Ghost.Allowed, $"{name}: 울퉁불퉁한 바닥인데 고스트가 초록이다");
            Assert.AreEqual(PlacementGround.UnevenReason, Yard.Ghost.Reason, $"{name}: 고스트 사유");
            int before = count();
            Interactor.HandlePlace();
            Assert.AreEqual(before, count(), $"{name}: 울퉁불퉁한 바닥에 Q 로 놓였다");
            StringAssert.Contains(PlacementGround.UnevenReason, bootstrap.Hud.BlockerText, $"{name}: Q 를 눌렀는데 화면에 사유가 없다");
            Assert.AreEqual(3, Inv.TotalCount(item), $"{name}: 거부됐는데 재고가 줄었다");

            // 3) 다듬기 → 초록 → Q
            if (top) CellStage.SurfaceFill(World, cell + Vector3Int.down, BlockType.WeakStone);
            else Assert.IsTrue(Flatten(cell).Ok, $"{name}: 평탄화가 거부됐다");
            bootstrap.Miner.Tick(false, 0f);
            Assert.IsTrue(Interactor.TryGetPlan(out plan));
            Assert.IsTrue(plan.Allowed, $"{name}: 다듬었는데 거부됐다 — {plan.Reason}");
            Interactor.UpdateGhost();
            Assert.IsTrue(Yard.Ghost.Allowed, $"{name}: 다듬었는데 고스트가 초록이 아니다");
            Interactor.HandlePlace();
            Assert.AreEqual(before + 1, count(), $"{name}: 다듬은 바닥에 Q 로 안 놓였다");
        }

        [UnityTest]
        public IEnumerator 울퉁불퉁한_바닥의_거부_사유가_컨베이어_저장고_용광로_주조기_조합기_언로더_레버_하역장_모두에_HUD_고스트_Q_같은_계획으로_나온다()
        {
            // 깊이 6 — 칸을 x 로 5 간격으로 늘어놓는다. 레버·하역장은 조준 방향(동쪽) 옆 칸의 레일에 붙는다.
            Vector3Int Spot(int n) => new Vector3Int(30 + (n % 8) * 4, RowY(Row.Depth6), 40 + (n / 8) * 4);
            void RailContext(Vector3Int c)
            {
                var rail = c + East;
                CellStage.ClearColumn(World, rail);
                Assert.IsTrue(Rails.Place(rail, RailKind.Flat, Facing.East), $"무대: 옆 레일 {rail}");
            }

            int slot = 0;
            var spot = Spot(slot++); CheckAimedPlan("직진 컨베이어", ItemType.ConveyorStraight, spot, false, null, () => Net.Count);
            spot = Spot(slot++); CheckAimedPlan("평 레일", ItemType.Rail, spot, false, null, () => Rails.Count);
            spot = Spot(slot++); CheckAimedPlan("저장고", ItemType.StorageBox, spot, false, null, () => Yard.BoxCount);
            spot = Spot(slot++); CheckAimedPlan("용광로", ItemType.Furnace, spot, false, null, () => Yard.FurnaceCount);
            spot = Spot(slot++); CheckAimedPlan("주조기", ItemType.Caster, spot, false, null, () => Yard.CasterCount);
            spot = Spot(slot++); CheckAimedPlan("조합기", ItemType.Combiner, spot, false, null, () => Yard.CombinerCount);
            spot = Spot(slot++); CheckAimedPlan("언로더", ItemType.Unloader, spot, false, null, () => Yard.UnloaderCount);
            var leverSpot = Spot(slot++); CheckAimedPlan("레버", ItemType.Lever, leverSpot, false, () => RailContext(leverSpot), () => Yard.LeverCount);
            var dockSpot = Spot(slot++); CheckAimedPlan("하역장", ItemType.Dock, dockSpot, false, () => RailContext(dockSpot), () => Yard.DockCount);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 광산_윗면에서도_울퉁불퉁한_바닥은_같은_사유로_거부되고_판매기_컨베이어_저장고가_같은_계획을_본다()
        {
            var top = MineTop(46, 14);
            CheckAimedPlan("윗면 판매기", ItemType.Vendor, top, true, null, () => Yard.VendorCount);
            top = MineTop(50, 14);
            CheckAimedPlan("윗면 컨베이어", ItemType.ConveyorStraight, top, true, null, () => Net.Count);
            top = MineTop(54, 14);
            CheckAimedPlan("윗면 저장고", ItemType.StorageBox, top, true, null, () => Yard.BoxCount);
            yield return null;
        }

        // ── 4. 옛 차단 테스트 중 양성으로 살아남은 것 ────────────────────────────

        /// <summary>
        /// a 를 보고 Q 홀드 한 번, b(같은 줄, 두 칸 앞)를 보고 한 번 — 사이 칸은 보간(TryPlaceConveyorAt / TryPlaceRailAt)이 채운다.
        /// 놓였으면 3개(a, 사이, b), 사이 칸이 막혔으면 2개.
        /// </summary>
        int HoldSweep(Vector3Int a, Vector3Int b, Facing facing, System.Func<int> count)
        {
            int start = count();
            Interactor.ReleasePlaceHold();
            AimRig.AimAtFloor(bootstrap, a, facing);   // a 의 두 칸 뒤에서 a 를 본다
            Interactor.HandleContinuousPlace();
            AimRig.LookAtFloor(bootstrap, b);
            Interactor.HandleContinuousPlace();
            Interactor.ReleasePlaceHold();
            return count() - start;
        }

        [UnityTest]
        public IEnumerator Q_홀드와_사이_칸_보간이_광산_윗면에서도_컨베이어와_레일을_깐다_울퉁불퉁한_사이_칸만_건너뛴다()
        {
            var sb = new StringBuilder("[검증] Q 홀드 보간 (a → b 두 칸, 사이 한 칸을 보간이 채운다)" + System.Environment.NewLine);

            Hold(ItemType.ConveyorStraight, 20);
            int belts = HoldSweep(MineTop(30, 44), MineTop(32, 44), Facing.East, () => Net.Count);
            int groundBelts = HoldSweep(Ground(-30, 10), Ground(-28, 10), Facing.East, () => Net.Count);
            sb.AppendLine($"        컨베이어: 광산 윗면 {belts}개 / 지상 평지 {groundBelts}개");
            Assert.AreEqual(3, belts, "광산 윗면에서 a·사이·b 세 칸이 깔려야 한다");
            Assert.AreEqual(3, groundBelts, "지상 평지는 그대로 깔려야 한다");
            Assert.IsTrue(Net.Has(MineTop(31, 44)), "보간으로 채우는 사이 칸이 안 깔렸다");

            // 사이 칸(31, 0, 40) 바닥을 솟게 하면 보간이 그 칸을 건너뛴다 — 조준한 두 끝은 깔린다
            for (int column = 0; column < WorldSettings.SamplesPerMeter * WorldSettings.SamplesPerMeter; column++)
                CellStage.Bump(World, MineTop(31, 40) + Vector3Int.down, column, 1.15f);
            int skipped = HoldSweep(MineTop(30, 40), MineTop(32, 40), Facing.East, () => Net.Count);
            sb.AppendLine($"        컨베이어: 사이 칸 바닥이 울퉁불퉁 → {skipped}개 (사이 칸 건너뜀={!Net.Has(MineTop(31, 40))})");
            Assert.AreEqual(2, skipped, "울퉁불퉁한 사이 칸은 건너뛰고 두 끝만 깔려야 한다");
            Assert.IsFalse(Net.Has(MineTop(31, 40)), "울퉁불퉁한 사이 칸에 깔렸다");

            Hold(ItemType.Rail, 20);
            int rails = HoldSweep(MineTop(30, 54), MineTop(32, 54), Facing.East, () => Rails.Count);
            int groundRails = HoldSweep(Ground(-30, 14), Ground(-28, 14), Facing.East, () => Rails.Count);
            sb.AppendLine($"        레일:     광산 윗면 {rails}개 / 지상 평지 {groundRails}개");
            Debug.Log(sb.ToString());
            Assert.AreEqual(3, rails, "광산 윗면에서 레일 세 칸이 깔려야 한다");
            Assert.AreEqual(3, groundRails);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 지상_평지의_설치는_그대로_놓이고_광산_발자국_경계는_이제_x_음1도_x_0도_놓인다()
        {
            var sb = new StringBuilder("[검증] 설치 — 지상 평지(x<0)와 광산 경계" + System.Environment.NewLine);
            (string name, ItemType item, System.Func<int> count)[] pieces =
            {
                ("컨베이어", ItemType.ConveyorStraight, () => Net.Count),
                ("저장고", ItemType.StorageBox, () => Yard.BoxCount),
                ("판매기", ItemType.Vendor, () => Yard.VendorCount),
                ("용광로", ItemType.Furnace, () => Yard.FurnaceCount),
                ("주조기", ItemType.Caster, () => Yard.CasterCount),
                ("조합기", ItemType.Combiner, () => Yard.CombinerCount),
            };
            int k = 0;
            foreach (var piece in pieces)
            {
                var cell = Ground(-20 - k * 4, 10);
                k++;
                Hold(piece.item, 3);
                AimRig.AimAtFloor(bootstrap, cell, Facing.East);
                Assert.IsTrue(Interactor.TryGetPlan(out var plan));
                Assert.AreEqual(cell, plan.Cell, $"{piece.name}: 조준 칸");
                Assert.IsTrue(plan.Allowed, $"{piece.name}: 지상 평지가 막혔다: {plan.Reason}");
                int before = piece.count();
                Interactor.HandlePlace();
                Assert.AreEqual(before + 1, piece.count(), $"{piece.name}: 지상 평지에 안 놓였다");
                Assert.AreEqual(2, Inv.TotalCount(piece.item));
                sb.AppendLine($"        {piece.name,-5} {cell} → {before}→{piece.count()}개");
            }

            // 경계: 바로 밖(x=-1)도 안(x=0)도 놓인다 (옛 차단은 x=0 부터 막았다)
            foreach (var cell in new[] { Ground(-1, 20), MineTop(0, 20) })
            {
                Hold(ItemType.StorageBox, 3);
                AimRig.AimAtFloor(bootstrap, cell, Facing.East);
                Assert.IsTrue(Interactor.TryGetPlan(out var plan));
                Assert.AreEqual(cell, plan.Cell);
                Assert.IsTrue(plan.Allowed, $"{cell}: 막혔다 — {plan.Reason}");
                sb.AppendLine($"        경계 {cell}: Allowed={plan.Allowed}");
            }
            Debug.Log(sb.ToString());
            yield return null;
        }

        IEnumerator DemolishAimed(Vector3Int cell, Facing facing)
        {
            AimRig.AimAtFloor(bootstrap, cell, facing);
            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.DemolitionMode);
            Assert.IsTrue(Interactor.TryGetRemovalTarget(out var target), $"{cell}: 철거 대상이 안 잡힌다");
            Interactor.HandleDemolitionClick();
            Assert.AreEqual(1, Interactor.PendingRemovals.Count, "철거가 예약되지 않았다");
            int frames = Mathf.CeilToInt(Interactor.demolitionDelaySeconds / (1f / 60f)) + 1;
            for (int i = 0; i < frames; i++) yield return null;
            Interactor.TickPendingRemovals();
            Debug.Log($"        철거 {target.Kind} @ {target.Cell} (\"{target.DisplayName}\")");
            Interactor.ToggleDemolitionMode();
        }

        [UnityTest]
        public IEnumerator 광산_안에_놓인_컨베이어_레일_저장고는_철거_모드로_걷힌다_굴착_보호는_철거를_막지_않는다()
        {
            Debug.Log("[검증] 광산 안 철거");
            Inv.Clear();
            Inv.Add(ItemType.StorageBox, 1);   // 상자는 설치 때 재고가 빠진다 — 철거하면 이 한 개가 돌아와야 한다

            var beltCell = MineTop(30, 22);
            var railCell = MineTop(30, 28);
            var boxCell = MineTop(30, 34);
            Assert.GreaterOrEqual(Net.Place(beltCell, ConveyorKind.Straight, Facing.East, true), 0, "무대: 광산 윗면에 컨베이어를 못 깔았다");
            Assert.IsTrue(Rails.Place(railCell, RailKind.Flat, Facing.East), "무대: 광산 윗면에 레일을 못 깔았다");
            Assert.IsNotNull(Yard.InstallBox(boxCell), "무대: 광산 윗면에 저장고를 못 놓았다");
            Assert.AreEqual(0, Inv.TotalCount(ItemType.StorageBox));
            Assert.IsTrue(Yard.IsCellProtected(beltCell) && Yard.IsCellProtected(railCell) && Yard.IsCellProtected(boxCell), "설치물 칸은 굴착 보호다");

            yield return DemolishAimed(beltCell, Facing.East);
            Assert.IsFalse(Net.Has(beltCell), "광산 안 컨베이어가 철거되지 않았다 — 철거는 보호를 우회한다");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.ConveyorStraight), "철거한 컨베이어가 인벤으로 안 돌아왔다");

            yield return DemolishAimed(railCell, Facing.East);
            Assert.IsFalse(Rails.Has(railCell), "광산 안 레일이 철거되지 않았다");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Rail));

            yield return DemolishAimed(boxCell, Facing.East);
            Assert.AreEqual(0, Yard.BoxCount, "광산 안 저장고가 철거되지 않았다");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.StorageBox));
            Assert.IsFalse(Yard.IsCellProtected(beltCell) || Yard.IsCellProtected(railCell) || Yard.IsCellProtected(boxCell), "철거했는데 보호가 남아 있다");
        }

        [UnityTest]
        public IEnumerator 광맥을_조준한_추출기_계획은_허용이고_Q가_추출기를_놓는다()
        {
            Assert.IsTrue(VeinStage.Find(World, out var origin, out var type, VeinStage.Order.ShallowFirst, naturalOnly: true), "월드에 광맥이 없다");
            Hold(ItemType.ExtractorPortable, 2);

            VeinStage.AimAtVein(bootstrap, origin);

            Assert.IsTrue(Interactor.TryGetPlan(out var plan));
            Debug.Log($"[검증] 광맥 조준 추출기 — 광맥 {origin} ({type}), 조준 {bootstrap.Miner.TargetType}\n" +
                      $"        HasCell={plan.HasCell} Allowed={plan.Allowed} 칸 {plan.Cell} 사유 \"{plan.Reason}\"");
            Assert.IsTrue(VeinDistribution.IsVein(bootstrap.Miner.TargetType), "광맥을 조준하지 못했다");
            Assert.IsTrue(plan.HasCell);
            Assert.IsTrue(plan.Allowed, $"광맥을 조준했는데 추출기가 거부됐다: {plan.Reason}");

            int before = Yard.ExtractorCount;
            Interactor.HandlePlace();
            Assert.AreEqual(before + 1, Yard.ExtractorCount, "Q 로 추출기가 안 놓였다");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.ExtractorPortable), "추출기 재고가 하나 줄어야 한다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 광산_안에_놓인_설치물은_세이브를_불러오면_복원되고_복원_직후_스윕이_안_걷는다()
        {
            Assert.IsTrue(VeinStage.Find(World, out var veinOrigin, out var veinType, VeinStage.Order.ShallowFirst, naturalOnly: true), "월드에 광맥이 없다");

            var belt = new[] { MineTop(30, 10), MineTop(31, 10), new Vector3Int(20, WorldSettings.YOfDepth(6), 20) };
            var rail = new[] { MineTop(30, 12), MineTop(31, 12) };
            var boxCell = MineTop(30, 14);
            var vendorCell = MineTop(30, 16);
            var furnaceCell = MineTop(30, 18);

            AimRig.Clear(World, belt[2]);   // 깊이 6 칸은 파 놓는다 (윗면 칸은 원래 공기)
            Inv.Clear();
            Inv.Add(ItemType.StorageBox, 1); Inv.Add(ItemType.Vendor, 1); Inv.Add(ItemType.Furnace, 1);
            Inv.Add(ItemType.ExtractorFixed, 1);
            foreach (var c in belt) Assert.GreaterOrEqual(Net.Place(c, ConveyorKind.Straight, Facing.East, true), 0, $"무대: {c} 컨베이어");
            foreach (var c in rail) Assert.IsTrue(Rails.Place(c, RailKind.Flat, Facing.East), $"무대: {c} 레일");
            Assert.IsNotNull(Yard.InstallBox(boxCell), "무대: 저장고");
            Assert.IsNotNull(Yard.InstallVendor(vendorCell), "무대: 판매기");
            Assert.IsNotNull(Yard.InstallFurnace(furnaceCell), "무대: 용광로");
            var extractor = Yard.InstallExtractor(veinOrigin, veinType, ExtractorTier.Fixed);
            Assert.IsNotNull(extractor, "무대: 추출기");
            yield return null;

            var save = SaveSystem.Save(World, bootstrap.PlayerController.transform, bootstrap.PlayerController, Inv,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, bootstrap.Cart, Yard, bootstrap.Hotbar);
            Assert.IsTrue(save.Ok, save.Message);

            Yard.Clear();
            Assert.AreEqual(0, Net.Count); Assert.AreEqual(0, Rails.Count); Assert.AreEqual(0, Yard.BoxCount);
            Assert.AreEqual(0, Yard.VendorCount); Assert.AreEqual(0, Yard.FurnaceCount); Assert.AreEqual(0, Yard.ExtractorCount);

            var load = SaveSystem.Load(World, bootstrap.PlayerController.transform, bootstrap.PlayerController, Inv,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, bootstrap.Cart, Yard, bootstrap.Hotbar);
            yield return null;

            // 불러온 직후 스윕 두 번 — 저장된 설치물이 지형을 못 받친다고 오회수되면 안 된다
            int swept = 0;
            for (int i = 0; i < 2; i++) { Yard.Step(0.3f); swept += Yard.SweepConveyorSupports() + Yard.SweepRailSupports(); }

            Debug.Log($"[검증] 광산 안 설치물 세이브 왕복 (파일 버전 {SaveFormat.CurrentVersion})\n" +
                      $"        컨베이어 {Net.Count}/{belt.Length}, 레일 {Rails.Count}/{rail.Length}, 저장고 {Yard.BoxCount}/1, " +
                      $"판매기 {Yard.VendorCount}/1, 용광로 {Yard.FurnaceCount}/1, 추출기 {Yard.ExtractorCount}/1, 불러온 직후 스윕 회수 {swept}\n" +
                      $"        불러오기 보고: Ok={load.Ok} {load.Message}");

            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(0, swept, "불러온 직후 스윕이 저장된 설치물을 걷었다");
            foreach (var c in belt) Assert.IsTrue(Net.Has(c), $"{c} 컨베이어가 복원되지 않았다");
            foreach (var c in rail) Assert.IsTrue(Rails.Has(c), $"{c} 레일이 복원되지 않았다");
            Assert.IsNotNull(Yard.BoxAtCell(boxCell), "광산 안 저장고가 복원되지 않았다");
            Assert.AreEqual(1, Yard.VendorCount); Assert.AreEqual(vendorCell, Yard.Vendors[0].Cell, "판매기가 복원되지 않았다");
            Assert.AreEqual(1, Yard.FurnaceCount); Assert.AreEqual(furnaceCell, Yard.Furnaces[0].Cell, "용광로가 복원되지 않았다");
            Assert.IsNotNull(Yard.ExtractorOn(veinOrigin), "추출기가 복원되지 않았다");

            // 복원 API 는 판정(CanPlace)을 안 거친다 — 어느 칸에든 놓인다
            Assert.GreaterOrEqual(Net.Restore(MineTop(40, 10), ConveyorKind.Straight, Facing.East, true, ItemType.None, 0f), 0, "Net.Restore");
            Assert.IsTrue(Yard.RestoreRail(MineTop(40, 12), RailKind.Flat, Facing.East), "RestoreRail");
            Assert.IsNotNull(Yard.RestoreBox(MineTop(40, 14), 0f), "RestoreBox");
            Assert.IsNotNull(Yard.RestoreVendor(MineTop(40, 16), 0, 0), "RestoreVendor");
            Assert.IsNotNull(Yard.RestoreFurnace(MineTop(40, 18), ItemType.None, 0, 0, 0), "RestoreFurnace");

            // 복원과 설치는 다른 길이지만 새로 놓는 것도 이제 된다
            Hold(ItemType.StorageBox, 1);
            AimRig.AimAtFloor(bootstrap, MineTop(40, 40), Facing.East);
            Assert.IsTrue(Interactor.TryGetPlan(out var plan));
            Assert.IsTrue(plan.Allowed, plan.Reason);
        }
    }
}
