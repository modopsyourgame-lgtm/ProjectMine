using System.Collections;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.UI;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 보관함 UI 버튼 — 문구와 폭.
    ///
    /// 기호(&gt;1, &gt;&gt;, 1&lt;, &lt;&lt;)는 방향을 외워야 읽힌다. 글로 바꿨다.
    /// 그리고 추출기처럼 넣기가 막힌 저장소는 넣기 버튼을 **만들지 않는다** —
    /// 회색으로 죽여 두면 "왜 안 눌리지" 가 되고, 그걸 설명하는 안내 문구가 또 필요해진다.
    ///
    /// 폭도 함께 잰다. 글자가 버튼 밖으로 나가면 잘려 보이는데,
    /// horizontalOverflow=Overflow 라 잘리는 대신 삐져나오므로 눈으로만 보면 놓치기 쉽다.
    /// </summary>
    public class StorageButtonLabelTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        /// <summary>버튼 안쪽 여백. 글자가 테두리에 닿으면 잘린 것처럼 보인다.</summary>
        const float Padding = 8f;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            bootstrap.PlayerController.enabled = false;
            bootstrap.Miner.enabled = false;
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        static List<(Button button, Text label)> ButtonsOf(StorageView view)
        {
            var found = new List<(Button, Text)>();
            foreach (var b in view.GetComponentsInChildren<Button>(true))
                found.Add((b, b.GetComponentInChildren<Text>(true)));
            return found;
        }

        [UnityTest]
        public IEnumerator 보관함_버튼_문구가_기호가_아니라_글이다()
        {
            var view = bootstrap.CartView;
            view.Open();
            yield return null;

            var allowed = new HashSet<string>
            {
                StorageView.PutOneLabel, StorageView.PutAllLabel,
                StorageView.TakeOneLabel, StorageView.TakeAllLabel,
            };

            var buttons = ButtonsOf(view);
            var sb = new StringBuilder("[검증] 보관함 버튼 문구 (기호 금지)" + System.Environment.NewLine);
            var seen = new SortedSet<string>();
            foreach (var (b, label) in buttons) seen.Add(label.text);
            foreach (var text in seen) sb.AppendLine($"        \"{text}\"");
            sb.AppendLine($"        버튼 {buttons.Count}개, 서로 다른 문구 {seen.Count}종");
            Debug.Log(sb.ToString());

            Assert.AreEqual(24, buttons.Count, "행 6개(2e-1: 다이아몬드·에메랄드 추가) x 버튼 4개가 아니다");
            foreach (var (b, label) in buttons)
            {
                Assert.IsTrue(allowed.Contains(label.text), $"모르는 문구다: \"{label.text}\"");
                StringAssert.DoesNotContain(">", label.text, "아직 기호가 남아 있다");
                StringAssert.DoesNotContain("<", label.text, "아직 기호가 남아 있다");
            }
            CollectionAssert.AreEquivalent(allowed, seen, "네 가지 문구가 다 나오지 않는다");
        }

        [UnityTest]
        public IEnumerator 버튼_폭_안에_글자가_들어간다()
        {
            var view = bootstrap.CartView;
            view.Open();
            yield return null;

            var sb = new StringBuilder("[검증] 버튼 폭 vs 글자 폭" + System.Environment.NewLine);
            sb.AppendLine("        문구            글자폭    버튼폭   여유");

            var measured = new SortedDictionary<string, (float text, float box)>();
            foreach (var (b, label) in ButtonsOf(view))
            {
                float box = ((RectTransform)b.transform).rect.width;
                measured[label.text] = (label.preferredWidth, box);
            }
            foreach (var kv in measured)
                sb.AppendLine($"        {kv.Key,-14} {kv.Value.text,7:0.0} {kv.Value.box,8:0.0} {kv.Value.box - kv.Value.text,6:0.0}");
            Debug.Log(sb.ToString());

            foreach (var kv in measured)
            {
                Assert.Greater(kv.Value.text, 0f, $"\"{kv.Key}\" 글자 폭을 못 쟀다 — 폰트가 없다");
                Assert.LessOrEqual(kv.Value.text, kv.Value.box - Padding,
                                   $"\"{kv.Key}\" 가 버튼 폭을 넘는다 — 잘려 보인다");
            }
        }

        [UnityTest]
        public IEnumerator 추출기_패널은_넣기_버튼을_아예_만들지_않는다()
        {
            var view = bootstrap.MachineView;
            var contents = new Inventory(ExtractorSpec.SlotCount);
            contents.Add(ItemType.GoldOre, 30);

            view.Bind(bootstrap.Inventory, contents,
                      ExtractorSpec.DisplayName(ExtractorTier.Large), allowPut: false,
                      visibleItems: new[] { ItemType.GoldOre });
            view.Open();
            yield return null;

            var buttons = ButtonsOf(view);
            var sb = new StringBuilder("[검증] 추출기 패널 버튼 구성" + System.Environment.NewLine);
            foreach (var (b, label) in buttons)
                sb.AppendLine($"        {b.name,-18} \"{label.text}\"  폭 {((RectTransform)b.transform).rect.width:0} " +
                              $"(글자 {label.preferredWidth:0.0})");
            sb.AppendLine($"        총 {buttons.Count}개 — 산출 광종 1행에 하나여야 한다");
            Debug.Log(sb.ToString());

            Assert.AreEqual(1, buttons.Count, "추출기 패널 버튼이 하나가 아니다");
            foreach (var (b, label) in buttons)
            {
                Assert.AreEqual(StorageView.TakeAllOnlyLabel, label.text);
                StringAssert.DoesNotContain("Put", b.name, "넣기 버튼이 만들어졌다");
                StringAssert.DoesNotContain("TakeOne", b.name, "개당 꺼내기 버튼이 남아 있다");

                float box = ((RectTransform)b.transform).rect.width;
                Assert.LessOrEqual(label.preferredWidth, box - Padding,
                                   $"\"{label.text}\" 가 버튼 폭을 넘는다");
            }
        }

        [UnityTest]
        public IEnumerator 상자와_추출기가_같은_패널을_돌려_써도_버튼이_맞게_다시_만들어진다()
        {
            // MachineView 는 하나뿐이고 상자/추출기가 번갈아 쓴다.
            // 한 번 만들고 끝내면 처음 연 쪽의 버튼 구성이 그대로 굳는다.
            var view = bootstrap.MachineView;
            var box = new Inventory(20);
            var extractor = new Inventory(ExtractorSpec.SlotCount);

            view.Bind(bootstrap.Inventory, box, "상자");
            yield return null;
            int asBox = ButtonsOf(view).Count;

            view.Bind(bootstrap.Inventory, extractor, "대형 추출기", allowPut: false,
                      visibleItems: new[] { ItemType.GoldOre });
            yield return null;
            int asExtractor = ButtonsOf(view).Count;
            bool putGone = view.PutOneButton(ItemType.CopperOre) == null;

            view.Bind(bootstrap.Inventory, box, "상자");
            yield return null;
            int backToBox = ButtonsOf(view).Count;
            bool putBack = view.PutOneButton(ItemType.CopperOre) != null;

            Debug.Log($"[검증] 상자 ↔ 추출기 전환 시 버튼 재생성\n" +
                      $"        상자 {asBox}개 → 추출기 {asExtractor}개 → 상자 {backToBox}개\n" +
                      $"        추출기일 때 넣기 버튼 사라짐={putGone}, 상자로 돌아오면 복구됨={putBack}");

            Assert.AreEqual(24, asBox);
            Assert.AreEqual(1, asExtractor, "추출기로 바꿨는데 상자 버튼이 남아 있다");
            Assert.AreEqual(24, backToBox, "상자로 돌아왔는데 넣기 버튼이 안 돌아왔다");
            Assert.IsTrue(putGone);
            Assert.IsTrue(putBack);
        }

        [UnityTest]
        public IEnumerator 조준_안내가_어두운_박스_위에_크게_그려진다()
        {
            var hud = bootstrap.Hud;
            var messages = new[]
            {
                "철 곡괭이 필요", "강철 곡괭이 필요", "더 깊이 팔 수 없다",
                "곡괭이 필요", "인벤토리가 가득 찼다",
                "휴대용 추출기 설치 (Q)   R = 변경",
            };

            hud.ShowBlocker(messages[0]);
            yield return null;

            var box = hud.GetComponentInChildren<Image>(true);   // 안내 박스를 직접 찾는다
            foreach (var img in hud.GetComponentsInChildren<Image>(true))
                if (img.name == "BlockerNotice") box = img;

            var sb = new StringBuilder("[검증] 조준 안내 대비" + System.Environment.NewLine);
            sb.AppendLine($"        글자 크기 {hud.BlockerFontSize}px (전 22px)");
            sb.AppendLine($"        글자색 {hud.blockerColor}, 배경 {box.color} (알파 {box.color.a:0.00})");
            sb.AppendLine("        문구                                글자폭   박스폭");
            foreach (var m in messages)
            {
                hud.ShowBlocker(m);
                sb.AppendLine($"        {m,-34} {hud.BlockerTextWidth,7:0.0} {hud.BlockerBoxSize.x,8:0.0}");
                Assert.GreaterOrEqual(hud.BlockerBoxSize.x, hud.BlockerTextWidth,
                                      $"\"{m}\" 가 박스 밖으로 나간다");
            }
            Debug.Log(sb.ToString());

            Assert.AreEqual("BlockerNotice", box.name, "안내 배경 박스가 없다");
            Assert.GreaterOrEqual(hud.BlockerFontSize, 28, "글자가 아직 작다");
            Assert.GreaterOrEqual(box.color.a, 0.7f, "배경이 너무 투명해서 대비가 안 난다");

            // 진짜 물어야 할 것: **지형 위에서** 읽히는가.
            // 박스가 반투명이라 뒤 지형이 비쳐 들어온다. 지층 색과 합성해서 대비를 잰다.
            // 조정 전에는 박스가 없어서 글자색이 지형색과 직접 붙었다 — 그 값도 같이 낸다.
            var grounds = new (string name, BlockType block)[]
            {
                ("흙", BlockType.Dirt),
                ("약한 돌", BlockType.WeakStone),
                ("심층암", BlockType.DeepStone),
                ("철광석(가장 밝음)", BlockType.IronOre),
            };
            var old = new Color(0.98f, 0.45f, 0.40f);   // 조정 전 글자색

            var cs = new StringBuilder("[검증] 지층 위 명도 대비 (WCAG AA 기준 4.5:1)"
                                       + System.Environment.NewLine);
            cs.AppendLine("        배경               조정 전(박스 없음)   조정 후(박스 위)");
            foreach (var (name, block) in grounds)
            {
                Color ground = BlockDatabase.Color(block);
                float before = Contrast(old, ground);
                float after = Contrast(hud.blockerColor, Composite(box.color, ground));
                cs.AppendLine($"        {name,-16} {before,10:0.0}:1 {after,16:0.0}:1");
                Assert.Greater(after, 4.5f, $"{name} 위에서 대비가 부족하다");
            }
            Debug.Log(cs.ToString());

            hud.HideBlocker();
            Assert.IsFalse(hud.BlockerVisible, "감췄는데 박스가 남아 있다");
        }

        /// <summary>반투명 앞색을 뒷배경 위에 올렸을 때 실제로 보이는 색.</summary>
        static Color Composite(Color front, Color back) =>
            new Color(front.r * front.a + back.r * (1f - front.a),
                      front.g * front.a + back.g * (1f - front.a),
                      front.b * front.a + back.b * (1f - front.a));

        static float Contrast(Color a, Color b)
        {
            float la = Luminance(a), lb = Luminance(b);
            return (Mathf.Max(la, lb) + 0.05f) / (Mathf.Min(la, lb) + 0.05f);
        }

        /// <summary>WCAG 상대 휘도.</summary>
        static float Luminance(Color c)
        {
            float L(float v) => v <= 0.03928f ? v / 12.92f : Mathf.Pow((v + 0.055f) / 1.055f, 2.4f);
            return 0.2126f * L(c.r) + 0.7152f * L(c.g) + 0.0722f * L(c.b);
        }
    }
}
