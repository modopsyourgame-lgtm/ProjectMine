using System.Collections.Generic;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Items;
using ProjectMine.Save;
using ProjectMine.World;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 2e-2 후속 언로더(SPEC 19장)의 값·모양 규칙 — 씬 없이 도는 것들. 아이템 값, 지정 가능한 종류, 가격 순서, 속도 상수,
    /// **부품표가 방향을 따르는가**(고스트와 실물이 같은 표를 읽으므로 이 표가 맞으면 둘 다 맞다), 세이브 형식.
    /// 동작(꺼내기·막힘·라운드로빈 등)은 PlayMode 의 UnloaderTests 가 본다.
    /// </summary>
    public class UnloaderSpecTests
    {
        static readonly Facing[] AllFacings = { Facing.North, Facing.East, Facing.South, Facing.West };

        // ── 아이템 / 카탈로그 ──

        [Test]
        public void 언로더_아이템은_설치물이고_기존_값과_안_겹친다()
        {
            Assert.AreEqual(56, (int)ItemType.Unloader, "값을 바꾸면 세이브가 깨진다 — 하역장(53)·적재장(54)·판매기(55) 옆 번호");
            Assert.IsTrue(ItemDatabase.IsPlaceable(ItemType.Unloader));

            var seen = new HashSet<int>();
            foreach (var item in ItemDatabase.AllItems)
                Assert.IsTrue(seen.Add((int)item), $"{item} 의 값 {(int)item} 이 다른 아이템과 겹친다");
            Assert.IsTrue(seen.Contains((int)ItemType.Unloader), "AllItems 에 언로더가 없다");

            Assert.IsTrue(ItemDatabase.TryGetPlaceable(ItemType.Unloader, out var placeable));
            Assert.AreEqual(PlaceableKind.Unloader, placeable.Kind);
            Assert.AreEqual(ItemType.Unloader, ItemDatabase.ItemOf(placeable), "설치물 → 아이템이 None 이면 Consume 이 조용히 실패한다");
            Assert.IsTrue(PlaceableCatalog.Contains(placeable), "PlaceableCatalog.All 에 언로더가 없다");

            Assert.AreEqual("언로더", ItemDatabase.DisplayName(ItemType.Unloader));
            Assert.AreEqual("언로더", placeable.DisplayName);
            Assert.AreEqual("언로더", placeable.KindName, "TAB 구획 제목이 영어(Unloader)로 나온다");
            Assert.IsFalse(string.IsNullOrEmpty(ItemDatabase.ShortName(ItemType.Unloader)));

            // 약자·이름이 다른 아이템과 겹치지 않는다
            foreach (var item in ItemDatabase.AllItems)
            {
                if (item == ItemType.Unloader) continue;
                Assert.AreNotEqual(ItemDatabase.ShortName(ItemType.Unloader), ItemDatabase.ShortName(item), $"{item} 와 약자가 겹친다");
                Assert.AreNotEqual(ItemDatabase.DisplayName(ItemType.Unloader), ItemDatabase.DisplayName(item), $"{item} 와 이름이 겹친다");
            }
        }

        [Test]
        public void 지정할_수_있는_것은_벨트를_타는_종류_열두_가지뿐이다()
        {
            Assert.AreEqual(12, ItemDatabase.FilterableItems.Length, "광석 6 + 주괴·합금 6");
            foreach (var item in ItemDatabase.FilterableItems)
                Assert.IsTrue(ItemDatabase.IsFilterable(item), $"{item} 은 지정할 수 있어야 한다");

            foreach (var notFilterable in new[]
                     {
                         ItemType.None, ItemType.WoodPickaxe, ItemType.Drill, ItemType.StorageBox, ItemType.Container,
                         ItemType.Unloader, ItemType.Vendor, ItemType.Furnace, ItemType.ConveyorStraight, ItemType.Minecart,
                     })
                Assert.IsFalse(ItemDatabase.IsFilterable(notFilterable), $"{notFilterable} 은 벨트를 타는 것이 아니다");
        }

        [Test]
        public void 상점_상품과_가격_순서가_근거대로다()
        {
            var good = new ShopGood(ShopGoodKind.Unloader);
            Assert.IsTrue(System.Array.Exists(ShopCatalog.All, g => g.Kind == ShopGoodKind.Unloader), "카탈로그에 없다");
            Assert.AreEqual(ItemType.Unloader, Shop.ItemOf(good));
            Assert.AreEqual("언로더", good.DisplayName);
            Assert.AreEqual("저장고", good.SectionTitle, "저장고 구획에 있어야 상점에 그려진다(ShopCatalog.Of 가 제목으로 묶는다)");
            Assert.IsTrue(good.Stackable, "여러 개 살 수 있어야 한다(저장고마다 하나씩)");
            Assert.AreEqual(PriceTable.UnloaderPrice, good.Price);
            Assert.AreEqual(Mathf.FloorToInt(PriceTable.UnloaderPrice * PriceTable.EquipmentResaleRate), good.Resale);

            // 근거: 적재장·하역장(250)·판매기(300) 위, 조합기(500) 아래 — 종류를 골라 꺼내는 값이 얹힌다
            Assert.Greater(PriceTable.UnloaderPrice, PriceTable.DockPrice);
            Assert.Greater(PriceTable.UnloaderPrice, PriceTable.VendorPrice);
            Assert.Less(PriceTable.UnloaderPrice, PriceTable.CombinerPrice);
            Assert.Less(PriceTable.UnloaderPrice, PriceTable.FurnacePrice);
            Assert.AreEqual(400, PriceTable.UnloaderPrice);

            // 광산수레는 "레일" 구획으로 옮겼다(상점 패널 높이) — 구획이 목록에서 사라지지 않고 상품이 어느 구획에도 빠지지 않는다
            Assert.AreEqual("레일", new ShopGood(ShopGoodKind.Minecart).SectionTitle);
            foreach (var g in ShopCatalog.All)
            {
                bool inSomeSection = false;
                foreach (var section in ShopCatalog.Sections)
                    foreach (var member in ShopCatalog.Of(section))
                        if (member.Id == g.Id) inSomeSection = true;
                Assert.IsTrue(inSomeSection, $"{g.Id} 가 어느 구획에도 안 그려진다 — 상점에서 살 수 없다");
            }
        }

        [Test]
        public void 속도는_벨트_처리량과_같은_초당_두_개다()
        {
            Assert.AreEqual(ConveyorSpec.ItemsPerSecond, Unloader.ItemsPerSecond, 1e-6f);
            Assert.AreEqual(2f, Unloader.ItemsPerSecond, 1e-6f);
        }

        // ── 부품표 (고스트·실물 공통) ──

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        [Test]
        public void 화살표와_주둥이가_네_방향_모두_내보내는_쪽을_가리킨다()
        {
            foreach (var f in AllFacings)
            {
                Vector3 d = (Vector3)f.Delta();

                var nozzle = UnloaderShape.Nozzle(f);
                Assert.Greater(Vector3.Dot(Flat(nozzle.Position), d), 0.40f, $"{f}: 주둥이가 앞면 밖에 있지 않다");
                Assert.AreEqual(0f, Vector3.Dot(Flat(nozzle.Position), (Vector3)f.Left().Delta()), 1e-5f, $"{f}: 주둥이가 옆으로 치우쳤다");

                // 화살촉 두 팔의 중심은 꼭짓점(ArrowTip)보다 뒤에 있고, 두 팔은 좌우 대칭이다
                var left = UnloaderShape.ArrowHead(f, -1);
                var right = UnloaderShape.ArrowHead(f, +1);
                Assert.Less(Vector3.Dot(Flat(left.Position), d), UnloaderShape.ArrowTip, $"{f}: 화살촉이 꼭짓점 앞에 있다");
                Assert.AreEqual(Vector3.Dot(Flat(left.Position), d), Vector3.Dot(Flat(right.Position), d), 1e-5f, $"{f}: 두 팔의 앞뒤 위치가 다르다");
                Assert.AreEqual(-Vector3.Dot(Flat(left.Position), (Vector3)f.Left().Delta()),
                                Vector3.Dot(Flat(right.Position), (Vector3)f.Left().Delta()), 1e-5f, $"{f}: 두 팔이 좌우 대칭이 아니다");

                // 화살대는 앞쪽으로 뻗는다 — 진행 방향의 길이가 폭보다 길다
                var shaft = UnloaderShape.ArrowShaft(f);
                Vector3 alongLocal = Quaternion.Inverse(shaft.Rotation) * d;
                Assert.AreEqual(1f, alongLocal.z, 1e-4f, $"{f}: 화살대의 길이 축이 방향과 안 맞는다");
                Assert.Greater(shaft.Scale.z, shaft.Scale.x);
            }
        }

        [Test]
        public void 연결관은_저장고가_붙은_방향에만_생기고_앞은_늘_뺀다()
        {
            foreach (var f in AllFacings)
            {
                var body = new List<Matrix4x4>();
                var dark = new List<Matrix4x4>();
                var light = new List<Matrix4x4>();
                UnloaderShape.Emit(Vector3Int.zero, f, 0b1111, body, dark, light);

                Assert.AreEqual(1, body.Count, "몸통은 하나");
                Assert.AreEqual(UnloaderShape.BasePartCount - 1, dark.Count, "주둥이 1 + 화살대 1 + 화살촉 2");
                Assert.AreEqual(3 * UnloaderShape.PartsPerIntake, light.Count,
                                $"{f}: 네 방향 모두 저장고여도 앞은 출구라 저장고 쪽 세 곳(연결관 1 + 입력 화살촉 2)만 있어야 한다");

                // 연결관이 어느 방향에 있는가 — 칸 중심 기준 위치로 되짚는다(연결관만 0.4 밖으로 나간다 — 윗면 화살촉은 안쪽)
                var seen = new HashSet<Facing>();
                foreach (var m in light)
                {
                    Vector3 p = new Vector3(m.m03 - 0.5f, 0f, m.m23 - 0.5f);
                    foreach (var side in AllFacings)
                        if (Vector3.Dot(p, (Vector3)side.Delta()) > 0.4f) seen.Add(side);
                }
                Assert.IsFalse(seen.Contains(f), $"{f}: 앞쪽에 연결관이 생겼다");
                Assert.AreEqual(3, seen.Count);

                // 마스크가 0 이면 연결관이 없다
                light.Clear();
                UnloaderShape.Emit(Vector3Int.zero, f, 0, new List<Matrix4x4>(), new List<Matrix4x4>(), light);
                Assert.AreEqual(0, light.Count);
            }

            Assert.AreEqual(0, UnloaderShape.IntakeCount(0));
            Assert.AreEqual(2, UnloaderShape.IntakeCount(0b0110));
            Assert.AreEqual(4, UnloaderShape.IntakeCount(0b1111));
            Assert.IsTrue(UnloaderShape.HasIntake(0b0100, Facing.South));
            Assert.IsFalse(UnloaderShape.HasIntake(0b0100, Facing.North));
        }

        [Test]
        public void 입력_화살촉은_저장고_쪽_가장자리에서_몸통_중심을_향하고_출력_화살표와_같은_언어다()
        {
            foreach (var f in AllFacings)
            {
                // 출력 화살표: 두 팔의 꼭짓점이 앞쪽 ArrowTip 에서 만난다
                foreach (int arm in new[] { -1, +1 })
                {
                    var head = UnloaderShape.ArrowHead(f, arm);
                    Vector3 tip = head.Position + head.Rotation * new Vector3(0f, 0f, head.Scale.z * 0.5f);
                    Assert.AreEqual(0f, Vector3.Distance(Flat(tip), (Vector3)f.Delta() * UnloaderShape.ArrowTip), 1e-4f, $"{f}: 출력 화살촉 꼭짓점");
                }

                foreach (var side in AllFacings)
                {
                    if (side == f) continue;
                    Vector3 e = (Vector3)side.Delta();
                    foreach (int arm in new[] { -1, +1 })
                    {
                        var head = UnloaderShape.InArrowHead(side, arm);
                        // 꼭짓점은 그 저장고 쪽으로 InArrowTip 떨어진 자리 — 두 팔이 같은 꼭짓점에서 만난다
                        Vector3 tip = head.Position + head.Rotation * new Vector3(0f, 0f, head.Scale.z * 0.5f);
                        Assert.AreEqual(0f, Vector3.Distance(Flat(tip), e * UnloaderShape.InArrowTip), 1e-4f, $"{side}: 입력 화살촉 꼭짓점");
                        // 흐름 방향(팔의 +z)이 중심 쪽이다 — 저장고에서 들어오지 밖으로 나가지 않는다
                        Vector3 flow = head.Rotation * Vector3.forward;
                        Assert.Greater(Vector3.Dot(flow, -e), 0.7f, $"{side}: 입력 화살촉이 중심을 향하지 않는다");
                        // 몸통 윗면(±0.4) 안, 높이는 출력 화살표와 같다
                        foreach (var corner in Corners(head))
                        {
                            Assert.LessOrEqual(Mathf.Abs(corner.x), UnloaderShape.BodySize.x * 0.5f + 1e-4f);
                            Assert.LessOrEqual(Mathf.Abs(corner.z), UnloaderShape.BodySize.z * 0.5f + 1e-4f);
                        }
                        Assert.AreEqual(UnloaderShape.ArrowShaft(f).Position.y, head.Position.y, 1e-5f);
                    }
                }
            }
        }

        [Test]
        public void 윗면의_출력_화살표_입력_화살촉_지정_표식은_서로_겹치지_않는다()
        {
            // 윗면이 흐름 그림이라 부품이 겹치면 읽히지 않는다. 같은 무리(한 화살표의 팔·화살대)끼리는 꼭짓점·이음매에서 붙는 것이 당연하다.
            foreach (var f in AllFacings)
            {
                var groups = new List<(string name, UnloaderShape.Part[] parts)>
                {
                    ("출력 화살표", new[] { UnloaderShape.ArrowShaft(f), UnloaderShape.ArrowHead(f, -1), UnloaderShape.ArrowHead(f, +1) }),
                    ("지정 표식", new[] { UnloaderShape.Marker(f) }),
                };
                foreach (var side in AllFacings)
                    if (side != f)
                        groups.Add(($"입력 {side}", new[] { UnloaderShape.InArrowHead(side, -1), UnloaderShape.InArrowHead(side, +1) }));

                for (int a = 0; a < groups.Count; a++)
                    for (int b = a + 1; b < groups.Count; b++)
                        foreach (var pa in groups[a].parts)
                            foreach (var pb in groups[b].parts)
                                Assert.IsFalse(Overlap2D(pa, pb), $"{f}: {groups[a].name} 와 {groups[b].name} 가 윗면에서 겹친다");
            }
        }

        /// <summary>윗면(x·z)에 투영한 두 직사각형이 겹치는가 — 분리축 정리(SAT). 닿기만 하는 것은 겹침이 아니다.</summary>
        static bool Overlap2D(UnloaderShape.Part a, UnloaderShape.Part b)
        {
            var ra = Rect2D(a);
            var rb = Rect2D(b);
            foreach (var axes in new[] { ra, rb })
                for (int i = 0; i < 2; i++)
                {
                    Vector2 axis = (axes[(i + 1) % 4] - axes[i]).normalized;
                    axis = new Vector2(-axis.y, axis.x);
                    Project(ra, axis, out float minA, out float maxA);
                    Project(rb, axis, out float minB, out float maxB);
                    if (maxA <= minB + 1e-4f || maxB <= minA + 1e-4f) return false;   // 분리축이 있다
                }
            return true;
        }

        static Vector2[] Rect2D(UnloaderShape.Part p)
        {
            var c = new List<Vector2>();
            foreach (int sx in new[] { -1, 1 })
                foreach (int sz in new[] { -1, 1 })
                {
                    Vector3 v = p.Position + p.Rotation * Vector3.Scale(p.Scale * 0.5f, new Vector3(sx, 0f, sz));
                    c.Add(new Vector2(v.x, v.z));
                }
            // 꼭짓점 순서를 둘레 순서(0,1,3,2)로
            return new[] { c[0], c[1], c[3], c[2] };
        }

        static void Project(Vector2[] rect, Vector2 axis, out float min, out float max)
        {
            min = float.MaxValue; max = float.MinValue;
            foreach (var v in rect) { float d = Vector2.Dot(v, axis); min = Mathf.Min(min, d); max = Mathf.Max(max, d); }
        }

        [Test]
        public void 연결관은_옆_칸_저장고_몸통까지_닿고_가장_낮은_상자_안에_든다()
        {
            // 상자(0.8 폭)의 가까운 면은 옆 칸 중심 기준 0.6 — 연결관이 거기까지 뻗어야 "물려 있다" 로 읽힌다.
            foreach (var side in AllFacings)
            {
                var pipe = UnloaderShape.Intake(side);
                float reach = Vector3.Dot(Flat(pipe.Position), (Vector3)side.Delta()) + UnloaderShape.PipeLength * 0.5f;
                float near = Vector3.Dot(Flat(pipe.Position), (Vector3)side.Delta()) - UnloaderShape.PipeLength * 0.5f;
                Assert.GreaterOrEqual(reach, 1f - StorageSpec.BodySize(StorageTier.Box).x * 0.5f, $"{side}: 상자 몸통까지 안 닿는다");
                Assert.LessOrEqual(near, UnloaderShape.BodySize.x * 0.5f, $"{side}: 연결관이 언로더 몸통에서 떨어져 있다");

                float top = pipe.Position.y + UnloaderShape.PipeHeight * 0.5f;
                float bottom = pipe.Position.y - UnloaderShape.PipeHeight * 0.5f;
                Assert.GreaterOrEqual(bottom, 0f);
                Assert.LessOrEqual(top, UnloaderShape.BodySize.y, "연결관이 몸통 높이 안에 들어야 한다");
                Assert.LessOrEqual(top, StorageSpec.BodySize(StorageTier.Box).y, "가장 낮은 저장고(상자) 안에 들어야 한다");
            }
        }

        [Test]
        public void 몸통과_화살표는_한_칸_안이고_주둥이만_경계를_조금_넘는다()
        {
            foreach (var f in AllFacings)
            {
                Vector3 d = (Vector3)f.Delta();
                Vector3 side = (Vector3)f.Left().Delta();

                // 몸통 윗면(±0.4) 안 — 화살대·화살촉 두 팔 끝·지정 표식
                var parts = new List<(string name, UnloaderShape.Part part)>
                {
                    ("화살대", UnloaderShape.ArrowShaft(f)),
                    ("왼팔", UnloaderShape.ArrowHead(f, -1)),
                    ("오른팔", UnloaderShape.ArrowHead(f, +1)),
                    ("표식", UnloaderShape.Marker(f)),
                };
                Assert.Greater(Vector3.Dot(Flat(UnloaderShape.Marker(f).Position), (Vector3)f.Delta()), 0.2f, $"{f}: 지정 표식이 앞쪽(나가는 쪽)에 있지 않다");
                Assert.Greater(Vector3.Dot(Flat(UnloaderShape.Marker(f).Position), (Vector3)f.Right().Delta()), 0.2f, $"{f}: 지정 표식이 오른쪽 모서리에 있지 않다");
                foreach (var (name, part) in parts)
                    foreach (var corner in Corners(part))
                    {
                        Assert.LessOrEqual(Mathf.Abs(corner.x), UnloaderShape.BodySize.x * 0.5f + 1e-4f, $"{f} {name}: 몸통 윗면 밖(x)");
                        Assert.LessOrEqual(Mathf.Abs(corner.z), UnloaderShape.BodySize.z * 0.5f + 1e-4f, $"{f} {name}: 몸통 윗면 밖(z)");
                    }

                // 주둥이 앞끝은 칸 경계 너머 0.06m — 추출기 홈통(0.10)보다 짧다
                var nozzle = UnloaderShape.Nozzle(f);
                float tip = float.MinValue;
                foreach (var corner in Corners(nozzle)) tip = Mathf.Max(tip, Vector3.Dot(Flat(corner), d));
                Assert.AreEqual(0.56f, tip, 1e-3f, $"{f}: 주둥이 앞끝");
                Assert.Less(tip - 0.5f, Extractor.ChuteOverhang);

                // 주둥이 바닥은 벨트 덱 높이 — 벨트 위에 얹힌 것처럼 보인다
                float bottom = float.MaxValue;
                foreach (var corner in Corners(nozzle)) bottom = Mathf.Min(bottom, corner.y);
                Assert.AreEqual(ConveyorShape.DeckHeight, bottom, 1e-4f);
                Assert.AreEqual(0f, Vector3.Dot(Flat(nozzle.Position), side), 1e-5f);
            }
        }

        /// <summary>부품 직육면체의 여덟 꼭짓점(칸 바닥 한가운데 기준).</summary>
        static IEnumerable<Vector3> Corners(UnloaderShape.Part part)
        {
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                        yield return part.Position + part.Rotation * Vector3.Scale(part.Scale * 0.5f, new Vector3(sx, sy, sz));
        }

        // ── 세이브 ──

        [Test]
        public void 세이브_형식은_언로더_배열을_담고_JSON_왕복으로_그대로_남는다()
        {
            Assert.GreaterOrEqual(SaveVersion.Expected, SaveVersion.UnloaderField);   // 언로더 필드는 13 에서 들어왔고 이후 버전에도 그대로다

            var file = new SaveFile { version = SaveFormat.CurrentVersion };
            file.machines.unloaders = new[]
            {
                new UnloaderSave { cellX = 10, cellY = -6, cellZ = 20, facing = (int)Facing.West, filterItem = (int)ItemType.IronOre },
                new UnloaderSave { cellX = -22, cellY = 0, cellZ = 31, facing = (int)Facing.North, filterItem = 0 },
            };

            string json = JsonUtility.ToJson(file, true);
            var back = JsonUtility.FromJson<SaveFile>(json);
            Assert.AreEqual(SaveVersion.Expected, back.version);
            Assert.AreEqual(2, back.machines.unloaders.Length);
            Assert.AreEqual(10, back.machines.unloaders[0].cellX);
            Assert.AreEqual(-6, back.machines.unloaders[0].cellY);
            Assert.AreEqual((int)Facing.West, back.machines.unloaders[0].facing);
            Assert.AreEqual((int)ItemType.IronOre, back.machines.unloaders[0].filterItem);
            Assert.AreEqual(0, back.machines.unloaders[1].filterItem, "지정 없음은 0 으로 남는다");
            Assert.AreEqual(-22, back.machines.unloaders[1].cellX);
        }
    }
}
