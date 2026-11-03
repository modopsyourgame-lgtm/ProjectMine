using System.Linq;
using System.Text;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.World;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// <see cref="VehicleSpec"/> — 차량 수치의 단일 출처. 계산식이 일관성을 지키는지(r = E/2 - skin, 유효 높이 = CC 높이 + 2 skin, CC 높이 >= 2r),
    /// 설계 확정본 §1-2 표의 값, 칸 수·속도·가속·가격의 순서, 그리고 **입구 문과의 관계(E < 문 < 다음 차량 E)** 를 못 박는다.
    /// "ATV 는 2단계 문(2.2 x 2.2)을 지나고 트럭은 못 지난다 / 트럭은 3단계 문(3.0 x 3.5)을 지난다" 가 이 숫자들로 정해진다.
    /// </summary>
    public class VehicleSpecTests
    {
        static readonly VehicleKind[] Kinds = { VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck };

        const float Eps = 1e-4f;

        [Test]
        public void 종류_값은_세이브_값이라_고정이다()
        {
            Assert.AreEqual(0, (int)VehicleKind.Atv);
            Assert.AreEqual(1, (int)VehicleKind.SmallTruck);
            Assert.AreEqual(2, (int)VehicleKind.LargeTruck);
            Assert.AreEqual(Kinds.Length, VehicleSpec.KindCount);
            Assert.IsTrue(VehicleSpec.IsValid(0) && VehicleSpec.IsValid(2));
            Assert.IsFalse(VehicleSpec.IsValid(-1));
            Assert.IsFalse(VehicleSpec.IsValid(3));
        }

        [Test]
        public void 인벤_칸_수는_15_50_100이다()
        {
            Assert.AreEqual(15, VehicleSpec.SlotCount(VehicleKind.Atv));
            Assert.AreEqual(50, VehicleSpec.SlotCount(VehicleKind.SmallTruck));
            Assert.AreEqual(100, VehicleSpec.SlotCount(VehicleKind.LargeTruck));
            foreach (var kind in Kinds)
                Assert.AreEqual(VehicleSpec.SlotCount(kind) * ProjectMine.Items.Inventory.StackSize, VehicleSpec.Capacity(kind), $"{kind} 용량");
            Assert.Less(VehicleSpec.SlotCount(VehicleKind.Atv), VehicleSpec.SlotCount(VehicleKind.SmallTruck));
            Assert.Less(VehicleSpec.SlotCount(VehicleKind.SmallTruck), VehicleSpec.SlotCount(VehicleKind.LargeTruck));
        }

        [Test]
        public void 충돌_몸체_수치는_계산식으로_일관된다()
        {
            var sb = new StringBuilder("[검증] 차량 충돌 몸체 (명세 폭 → 충돌 유효 폭 E → CC 반지름 r · 높이 → 유효 높이)" + System.Environment.NewLine);
            foreach (var kind in Kinds)
            {
                float e = VehicleSpec.EffectiveWidth(kind);
                float skin = VehicleSpec.SkinWidth(kind);
                float r = VehicleSpec.ControllerRadius(kind);
                float h = VehicleSpec.ControllerHeight(kind);
                float eh = VehicleSpec.EffectiveHeight(kind);

                Assert.AreEqual(VehicleSpec.BodyWidth(kind) * VehicleSpec.CollisionWidthRatio, e, Eps, $"{kind}: E = 명세 폭 x 0.85");
                Assert.AreEqual(e * 0.5f - skin, r, Eps, $"{kind}: r = E/2 - skin");
                Assert.AreEqual(2f * (r + skin), e, Eps, $"{kind}: E = 2(r + skin)");
                Assert.AreEqual(h + 2f * skin, eh, Eps, $"{kind}: 유효 높이 = CC 높이 + 2 skin");
                Assert.GreaterOrEqual(h + Eps, 2f * r, $"{kind}: CharacterController 높이는 지름(2r) 이상이어야 한다");
                Assert.Greater(skin, 0f);
                Assert.Less(skin, r, $"{kind}: skinWidth 는 반지름보다 작아야 한다");
                Assert.LessOrEqual(e, VehicleSpec.BodyWidth(kind), $"{kind}: 충돌 몸체는 시각 상자보다 크지 않다");
                sb.AppendLine($"        {VehicleSpec.DisplayName(kind),-6} 명세 폭 {VehicleSpec.BodyWidth(kind):0.00} → E {e:0.000}  r {r:0.000}  skin {skin:0.00}  CC 높이 {h:0.000}  유효 높이 {eh:0.000}");
            }
            Debug.Log(sb.ToString());
        }

        [Test]
        public void 설계_표의_값_그대로다()
        {
            // 설계 확정본 §1-2
            Assert.AreEqual(2.0f, VehicleSpec.BodyWidth(VehicleKind.Atv), Eps);
            Assert.AreEqual(3.0f, VehicleSpec.BodyWidth(VehicleKind.SmallTruck), Eps);
            Assert.AreEqual(3.0f, VehicleSpec.BodyWidth(VehicleKind.LargeTruck), Eps);
            Assert.AreEqual(1.6f, VehicleSpec.BodyHeight(VehicleKind.Atv), Eps);
            Assert.AreEqual(3.0f, VehicleSpec.BodyHeight(VehicleKind.SmallTruck), Eps);
            Assert.AreEqual(3.0f, VehicleSpec.BodyHeight(VehicleKind.LargeTruck), Eps);
            Assert.AreEqual(new Vector3(2f, 1.6f, 2f), VehicleSpec.BodySize(VehicleKind.Atv));
            Assert.AreEqual(new Vector3(3f, 3f, 3f), VehicleSpec.BodySize(VehicleKind.LargeTruck));

            Assert.AreEqual(1.70f, VehicleSpec.EffectiveWidth(VehicleKind.Atv), Eps);
            Assert.AreEqual(2.55f, VehicleSpec.EffectiveWidth(VehicleKind.SmallTruck), Eps);
            Assert.AreEqual(2.55f, VehicleSpec.EffectiveWidth(VehicleKind.LargeTruck), Eps);
            Assert.AreEqual(0.81f, VehicleSpec.ControllerRadius(VehicleKind.Atv), Eps);
            Assert.AreEqual(1.225f, VehicleSpec.ControllerRadius(VehicleKind.SmallTruck), Eps);
            Assert.AreEqual(1.70f, VehicleSpec.ControllerHeight(VehicleKind.Atv), Eps);
            Assert.AreEqual(2.55f, VehicleSpec.ControllerHeight(VehicleKind.LargeTruck), Eps);
            Assert.AreEqual(1.78f, VehicleSpec.EffectiveHeight(VehicleKind.Atv), Eps);
            Assert.AreEqual(2.65f, VehicleSpec.EffectiveHeight(VehicleKind.SmallTruck), Eps);

            Assert.AreEqual(40f, VehicleSpec.MaxSlopeDegrees, "최대 오르막 40° (입구 경사로 29.05° 를 오르고 직선 갱도 깊이 35 를 광산 폭 안에서 오르는 데 필요한 35.5° 보다 위)");
            Assert.AreEqual(1.0f, VehicleSpec.MaxStepHeight, "넘는 턱 높이 상한 1.0m");

            // RequiredEntranceStage 는 **테스트 전용 명세 값**이다 — 게임 코드가 읽는 곳이 없다(VehicleSpec 주석). 입구를 지나는지는 문 단면과 충돌 몸체의 지오메트리가 정하고,
            // 이 값은 "이 차량이 지나는 가장 낮은 단계 문" 을 사람이 읽는 표로 적어 둔 것이다 — 아래 입구_문_관계 · 실제_통과_임계 시험이 이 값을 문 크기와 맞춰 본다(값이 틀리면 거기서 깨진다).
            Assert.AreEqual(2, VehicleSpec.RequiredEntranceStage(VehicleKind.Atv));
            Assert.AreEqual(3, VehicleSpec.RequiredEntranceStage(VehicleKind.SmallTruck));
            Assert.AreEqual(3, VehicleSpec.RequiredEntranceStage(VehicleKind.LargeTruck));
        }

        [Test]
        public void 종류마다_명세_수치가_표의_글자_그대로다_반지름_높이_skin_차체_길이_통과_임계_눈높이()
        {
            // 설계 확정본 §1-2 표를 종류별 literal 로 한 줄씩 못 박는다. "충돌_몸체_수치는_계산식으로_일관된다" 는 식(r = E/2 − skin …)만 보므로 한 종류의 skin·반지름을 식이 맞게 같이 바꾸면 통과한다 —
            // 여기서는 값 자체를 본다 (대형 트럭 CC 반지름, 소형 트럭 CC 높이·차체 길이, 두 트럭의 skinWidth 가 듬성했다).
            var table = new (VehicleKind kind, float bodyW, float bodyH, float bodyL, float e, float skin, float r, float ccH, float effH, float passW, float passH, float eye)[]
            {
                (VehicleKind.Atv,        2.0f, 1.6f, 2.0f, 1.70f, 0.04f, 0.810f, 1.70f, 1.78f, 1.62f, 1.70f, 1.5f),
                (VehicleKind.SmallTruck, 3.0f, 3.0f, 3.0f, 2.55f, 0.05f, 1.225f, 2.55f, 2.65f, 2.45f, 2.55f, 2.2f),
                (VehicleKind.LargeTruck, 3.0f, 3.0f, 3.0f, 2.55f, 0.05f, 1.225f, 2.55f, 2.65f, 2.45f, 2.55f, 2.2f),
            };
            Assert.AreEqual(VehicleSpec.KindCount, table.Length);
            foreach (var row in table)
            {
                string n = row.kind.ToString();
                Assert.AreEqual(row.bodyW, VehicleSpec.BodyWidth(row.kind), Eps, $"{n}: 명세 폭");
                Assert.AreEqual(row.bodyH, VehicleSpec.BodyHeight(row.kind), Eps, $"{n}: 차체 높이");
                Assert.AreEqual(row.bodyL, VehicleSpec.BodyLength(row.kind), Eps, $"{n}: 차체 길이");
                Assert.AreEqual(new Vector3(row.bodyW, row.bodyH, row.bodyL), VehicleSpec.BodySize(row.kind), $"{n}: 차체 상자");
                Assert.AreEqual(row.e, VehicleSpec.EffectiveWidth(row.kind), Eps, $"{n}: 충돌 유효 폭 E");
                Assert.AreEqual(row.skin, VehicleSpec.SkinWidth(row.kind), Eps, $"{n}: skinWidth");
                Assert.AreEqual(row.r, VehicleSpec.ControllerRadius(row.kind), Eps, $"{n}: CC 반지름");
                Assert.AreEqual(row.ccH, VehicleSpec.ControllerHeight(row.kind), Eps, $"{n}: CC 높이");
                Assert.AreEqual(row.effH, VehicleSpec.EffectiveHeight(row.kind), Eps, $"{n}: 충돌 유효 높이");
                Assert.AreEqual(row.passW, VehicleSpec.PassThroughWidth(row.kind), Eps, $"{n}: 실제 통과 임계 폭 2r");
                Assert.AreEqual(row.passH, VehicleSpec.PassThroughHeight(row.kind), Eps, $"{n}: 실제 통과 임계 높이");
                Assert.AreEqual(row.eye, VehicleSpec.EyeHeight(row.kind), Eps, $"{n}: 운전석 눈높이");
                // 모터가 CharacterController 에 쓰는 값도 같은 표다 (VehicleMotorParams.For 가 명세에서 채운다)
                var p = VehicleMotorParams.For(row.kind);
                Assert.AreEqual(row.r, p.Radius, Eps, $"{n}: 모터 반지름");
                Assert.AreEqual(row.ccH, p.Height, Eps, $"{n}: 모터 CC 높이");
                Assert.AreEqual(row.skin, p.SkinWidth, Eps, $"{n}: 모터 skinWidth");
            }
            // 대형 트럭 CC 반지름이 소형과 같다는 것(1.225)과 눈높이가 차체 상자(3.0) 안이라는 것은 위 표가 지킨다. 둘 다 명세 폭 3m → 충돌 폭 2.55 (85%).
        }

        [Test]
        public void 몸통_색은_명세_색_그대로다_ATV_초록_소형_주황_대형_짙은_빨강()
        {
            // 사용자 명세의 트럭 색(소형 주황 · 대형 어두운 빨강)을 값으로 못 박는다 — 서로 다르기만 하면 어떤 색이든 통과하던 "이름_약자_색은_종류마다_다르다" 를 보강한다.
            // (게임이 이 색을 실제 Body 렌더러 재질에 입히는지는 PlayMode VehicleTruckTests.몸통_색은_명세_색이고…)
            AssertColor(new Color(0.28f, 0.58f, 0.26f), VehicleSpec.BodyColor(VehicleKind.Atv), "ATV 초록");
            AssertColor(new Color(0.92f, 0.55f, 0.14f), VehicleSpec.BodyColor(VehicleKind.SmallTruck), "소형 트럭 주황");
            AssertColor(new Color(0.55f, 0.10f, 0.09f), VehicleSpec.BodyColor(VehicleKind.LargeTruck), "대형 트럭 짙은 빨강");

            // 색 성격: 주황 = 빨강 높고 녹색 중간 파랑 낮음 (색상 약 30°), 짙은 빨강 = 빨강이 지배하고 전체가 어둡다 (색상 약 0°, 밝기 V 0.55)
            Color.RGBToHSV(VehicleSpec.BodyColor(VehicleKind.SmallTruck), out float orangeH, out float orangeS, out float orangeV);
            Assert.That(orangeH * 360f, Is.InRange(20f, 40f), "소형 트럭 색상(주황)");
            Assert.Greater(orangeS, 0.7f); Assert.Greater(orangeV, 0.85f);
            Color.RGBToHSV(VehicleSpec.BodyColor(VehicleKind.LargeTruck), out float redH, out float redS, out float redV);
            Assert.That(redH * 360f < 10f || redH * 360f > 350f, "대형 트럭 색상(빨강): " + redH * 360f);
            Assert.Greater(redS, 0.7f); Assert.Less(redV, 0.7f);
        }

        static void AssertColor(Color expected, Color actual, string label)
        {
            Assert.AreEqual(expected.r, actual.r, Eps, label + " R");
            Assert.AreEqual(expected.g, actual.g, Eps, label + " G");
            Assert.AreEqual(expected.b, actual.b, Eps, label + " B");
        }

        [Test]
        public void 속도_가속_선회는_ATV가_가장_빠르고_트럭은_중간_속도다()
        {
            Assert.Greater(VehicleSpec.MaxSpeed(VehicleKind.Atv), 7.5f, "ATV \"빠름\" 은 달리기(7.5)보다 확실히 빨라야 구분된다");
            Assert.AreEqual(11f, VehicleSpec.MaxSpeed(VehicleKind.Atv), Eps);
            Assert.AreEqual(7f, VehicleSpec.MaxSpeed(VehicleKind.SmallTruck), Eps);
            Assert.AreEqual(7f, VehicleSpec.MaxSpeed(VehicleKind.LargeTruck), Eps);
            Assert.Greater(VehicleSpec.MaxSpeed(VehicleKind.SmallTruck), 6f, "트럭 \"중간\" 7 은 수레(6)와 달리기(7.5) 사이");
            Assert.Less(VehicleSpec.MaxSpeed(VehicleKind.SmallTruck), 7.5f);

            Assert.Greater(VehicleSpec.Acceleration(VehicleKind.Atv), VehicleSpec.Acceleration(VehicleKind.SmallTruck));
            Assert.Greater(VehicleSpec.Acceleration(VehicleKind.SmallTruck), VehicleSpec.Acceleration(VehicleKind.LargeTruck));
            Assert.AreEqual(8f, VehicleSpec.Acceleration(VehicleKind.Atv), Eps);
            Assert.AreEqual(4f, VehicleSpec.Acceleration(VehicleKind.SmallTruck), Eps);
            Assert.AreEqual(3f, VehicleSpec.Acceleration(VehicleKind.LargeTruck), Eps);

            Assert.Greater(VehicleSpec.TurnRate(VehicleKind.Atv), VehicleSpec.TurnRate(VehicleKind.SmallTruck));
            Assert.Greater(VehicleSpec.TurnRate(VehicleKind.SmallTruck), VehicleSpec.TurnRate(VehicleKind.LargeTruck));

            foreach (var kind in Kinds)
                Assert.AreEqual(VehicleSpec.MaxSpeed(kind) * 0.4f, VehicleSpec.MaxReverseSpeed(kind), Eps, $"{kind} 후진 최대 속도 = 최대 속도 x 0.4");
        }

        [Test]
        public void 가격_순서는_ATV_소형_대형이고_입구_단계_가격과_이어진다()
        {
            Assert.Less(VehicleSpec.Price(VehicleKind.Atv), VehicleSpec.Price(VehicleKind.SmallTruck));
            Assert.Less(VehicleSpec.Price(VehicleKind.SmallTruck), VehicleSpec.Price(VehicleKind.LargeTruck));
            Assert.AreEqual(2500, VehicleSpec.Price(VehicleKind.Atv));
            Assert.AreEqual(6000, VehicleSpec.Price(VehicleKind.SmallTruck));
            Assert.AreEqual(12000, VehicleSpec.Price(VehicleKind.LargeTruck));
            foreach (var kind in Kinds)
                Assert.AreEqual(PriceTable.VehiclePrice(kind), VehicleSpec.Price(kind), "가격표와 스펙이 같은 값을 말한다");

            // 입구 단계: 2단계 < 3단계 < 소형 트럭 (차량보다 싸거나 같은 자리에서 시작하는 투자)
            Assert.Less(EntranceStages.Price(2), EntranceStages.Price(3));
            Assert.Less(EntranceStages.Price(3), VehicleSpec.Price(VehicleKind.SmallTruck));
            Assert.LessOrEqual(EntranceStages.Price(2), VehicleSpec.Price(VehicleKind.Atv));
            Assert.AreEqual(2000, EntranceStages.Price(2));
            Assert.AreEqual(5000, EntranceStages.Price(3));
            Assert.AreEqual(0, EntranceStages.Price(1), "1단계는 기본이라 값이 없다");
            // 수레(400)·컨테이너(2,000)·드릴(20,000) 사이
            Assert.Greater(VehicleSpec.Price(VehicleKind.Atv), PriceTable.MinecartPrice);
            Assert.Less(VehicleSpec.Price(VehicleKind.LargeTruck), PriceTable.PickaxePrice(ProjectMine.Voxel.PickaxeTier.Drill));
        }

        [Test]
        public void 입구_문_관계_E는_문보다_작고_문은_다음_차량_E보다_작다()
        {
            // 2단계 문 2.2 x 2.2: ATV(1.70 x 1.78) 통과, 트럭(2.55 x 2.65) 불통. 3단계 문 3.0 x 3.5: 트럭 통과.
            // 여기 E·유효 높이는 보수적 설계 기준이다 (실제 임계는 2r·CC 높이 — 바로 아래 시험과 EntrancePassageTests 의 경계 시험).
            var sb = new StringBuilder("[검증] 입구 문 대 차량 충돌 몸체 (폭 / 높이, 괄호는 양쪽 여유)" + System.Environment.NewLine);

            float atvE = VehicleSpec.EffectiveWidth(VehicleKind.Atv), atvH = VehicleSpec.EffectiveHeight(VehicleKind.Atv);
            float truckE = VehicleSpec.EffectiveWidth(VehicleKind.SmallTruck), truckH = VehicleSpec.EffectiveHeight(VehicleKind.SmallTruck);

            Assert.AreEqual(2.2f, EntranceStages.DoorWidth(2), Eps); Assert.AreEqual(2.2f, EntranceStages.DoorHeight(2), Eps);
            Assert.AreEqual(3.0f, EntranceStages.DoorWidth(3), Eps); Assert.AreEqual(3.5f, EntranceStages.DoorHeight(3), Eps);

            // E < 문
            Assert.Less(atvE, EntranceStages.DoorWidth(2), "ATV 는 2단계 문 폭을 지난다");
            Assert.Less(atvH, EntranceStages.DoorHeight(2), "ATV 는 2단계 문 높이를 지난다");
            Assert.Less(truckE, EntranceStages.DoorWidth(3), "트럭은 3단계 문 폭을 지난다");
            Assert.Less(truckH, EntranceStages.DoorHeight(3), "트럭은 3단계 문 높이를 지난다");
            // 문 < 다음 차량 E
            Assert.Greater(truckE, EntranceStages.DoorWidth(2), "트럭은 2단계 문 폭을 못 지난다");
            Assert.Greater(truckH, EntranceStages.DoorHeight(2), "트럭은 2단계 문 높이도 못 지난다");

            sb.AppendLine($"        2단계 문 {EntranceStages.DoorWidth(2):0.00} x {EntranceStages.DoorHeight(2):0.00} — ATV {atvE:0.00} x {atvH:0.00} 통과 (여유 {(EntranceStages.DoorWidth(2) - atvE) / 2:0.000} / {EntranceStages.DoorHeight(2) - atvH:0.000}), 트럭 {truckE:0.00} x {truckH:0.00} 불통");
            sb.AppendLine($"        3단계 문 {EntranceStages.DoorWidth(3):0.00} x {EntranceStages.DoorHeight(3):0.00} — 트럭 {truckE:0.00} x {truckH:0.00} 통과 (여유 {(EntranceStages.DoorWidth(3) - truckE) / 2:0.000} / {EntranceStages.DoorHeight(3) - truckH:0.000})");
            Debug.Log(sb.ToString());

            // 종류마다 "요구 단계 문은 지나고, 그보다 낮은 단계 문(있다면)은 못 지난다"
            foreach (var kind in Kinds)
            {
                int need = VehicleSpec.RequiredEntranceStage(kind);
                Assert.Less(VehicleSpec.EffectiveWidth(kind), EntranceStages.DoorWidth(need), $"{kind}: 요구 단계 {need} 문 폭");
                Assert.Less(VehicleSpec.EffectiveHeight(kind), EntranceStages.DoorHeight(need), $"{kind}: 요구 단계 {need} 문 높이");
                for (int lower = EntranceStages.First + 1; lower < need; lower++)
                {
                    bool fits = VehicleSpec.EffectiveWidth(kind) < EntranceStages.DoorWidth(lower) && VehicleSpec.EffectiveHeight(kind) < EntranceStages.DoorHeight(lower);
                    Assert.IsFalse(fits, $"{kind}: 요구 단계보다 낮은 {lower}단계 문을 지나면 안 된다");
                }
            }
            // 1단계는 문이 없다 — 어떤 차량도 못 지난다
            Assert.IsFalse(EntranceStages.HasDoor(1));
            Assert.AreEqual(0f, EntranceStages.DoorWidth(1));
        }

        [Test]
        public void 실제_통과_임계는_E보다_skin만큼_좁고_문_관계는_실제_임계로도_성립한다()
        {
            // E(= 2(r+skin))와 유효 높이(= CC 높이 + 2 skin)는 벽에 *서는* 자리로 잰 보수적 설계 기준이다. 실제로 틈을 지나는 데는 skin 이 안 든다
            // (스탠드인 CC 로 문 치수를 바꿔 잰 경계: EntrancePassageTests 의 문_폭/문_높이 시험). 그래서 위 시험의 "문 > E 면 지난다" 는 참이고
            // "문 < E 면 못 지난다" 는 거짓이다 — 여기선 그 사이(2r~E)를 임계 쪽으로 다시 계산해 설계 결론이 그대로인지 본다.
            var sb = new StringBuilder("[검증] 통과 임계 (실제 2r / CC 높이) 대 보수 기준 (E / 유효 높이)와 문 여유" + System.Environment.NewLine);
            foreach (var kind in Kinds)
            {
                float skin = VehicleSpec.SkinWidth(kind);
                float pw = VehicleSpec.PassThroughWidth(kind), ph = VehicleSpec.PassThroughHeight(kind);
                Assert.AreEqual(2f * VehicleSpec.ControllerRadius(kind), pw, Eps, $"{kind}: 임계 폭 = 2r");
                Assert.AreEqual(VehicleSpec.EffectiveWidth(kind) - 2f * skin, pw, Eps, $"{kind}: 임계 폭 = E − 2 skin");
                Assert.AreEqual(VehicleSpec.ControllerHeight(kind), ph, Eps, $"{kind}: 임계 높이 = CC 높이");
                Assert.AreEqual(VehicleSpec.EffectiveHeight(kind) - 2f * skin, ph, Eps, $"{kind}: 임계 높이 = 유효 높이 − 2 skin");
                Assert.Less(pw, VehicleSpec.EffectiveWidth(kind), $"{kind}: 실제 임계 폭은 보수 기준 E 보다 좁다");
                Assert.Less(ph, VehicleSpec.EffectiveHeight(kind), $"{kind}: 실제 임계 높이는 보수 기준보다 낮다");
            }

            float atvPw = VehicleSpec.PassThroughWidth(VehicleKind.Atv), atvPh = VehicleSpec.PassThroughHeight(VehicleKind.Atv);
            float truckPw = VehicleSpec.PassThroughWidth(VehicleKind.SmallTruck), truckPh = VehicleSpec.PassThroughHeight(VehicleKind.SmallTruck);

            // 설계 결론이 임계로도 그대로다: 2단계 문은 ATV 만, 3단계 문은 트럭도
            Assert.Less(atvPw, EntranceStages.DoorWidth(2)); Assert.Less(atvPh, EntranceStages.DoorHeight(2));
            Assert.Greater(truckPw, EntranceStages.DoorWidth(2), "트럭은 2단계 문 폭을 임계로도 못 지난다");
            Assert.Greater(truckPh, EntranceStages.DoorHeight(2), "트럭은 2단계 문 높이를 임계로도 못 지난다");
            Assert.Less(truckPw, EntranceStages.DoorWidth(3)); Assert.Less(truckPh, EntranceStages.DoorHeight(3));
            foreach (var kind in Kinds)
            {
                int need = VehicleSpec.RequiredEntranceStage(kind);
                Assert.Less(VehicleSpec.PassThroughWidth(kind), EntranceStages.DoorWidth(need), $"{kind}: 요구 단계 {need} 문 폭 (임계)");
                Assert.Less(VehicleSpec.PassThroughHeight(kind), EntranceStages.DoorHeight(need), $"{kind}: 요구 단계 {need} 문 높이 (임계)");
                for (int lower = EntranceStages.First + 1; lower < need; lower++)
                {
                    bool fits = VehicleSpec.PassThroughWidth(kind) < EntranceStages.DoorWidth(lower) && VehicleSpec.PassThroughHeight(kind) < EntranceStages.DoorHeight(lower);
                    Assert.IsFalse(fits, $"{kind}: 요구 단계보다 낮은 {lower}단계 문을 임계로도 지나면 안 된다");
                }
            }

            sb.AppendLine($"        2단계 문 {EntranceStages.DoorWidth(2):0.00} x {EntranceStages.DoorHeight(2):0.00} — ATV 통과 여유 폭 {(EntranceStages.DoorWidth(2) - atvPw) / 2:0.000}/쪽 · 높이 {EntranceStages.DoorHeight(2) - atvPh:0.000} " +
                          $"(E 기준 {(EntranceStages.DoorWidth(2) - VehicleSpec.EffectiveWidth(VehicleKind.Atv)) / 2:0.000} / {EntranceStages.DoorHeight(2) - VehicleSpec.EffectiveHeight(VehicleKind.Atv):0.000}), " +
                          $"트럭 불통 부족 폭 {(truckPw - EntranceStages.DoorWidth(2)) / 2:0.000}/쪽 · 높이 {truckPh - EntranceStages.DoorHeight(2):0.000}");
            sb.AppendLine($"        3단계 문 {EntranceStages.DoorWidth(3):0.00} x {EntranceStages.DoorHeight(3):0.00} — 트럭 통과 여유 폭 {(EntranceStages.DoorWidth(3) - truckPw) / 2:0.000}/쪽 · 높이 {EntranceStages.DoorHeight(3) - truckPh:0.000} " +
                          $"(E 기준 {(EntranceStages.DoorWidth(3) - VehicleSpec.EffectiveWidth(VehicleKind.SmallTruck)) / 2:0.000} / {EntranceStages.DoorHeight(3) - VehicleSpec.EffectiveHeight(VehicleKind.SmallTruck):0.000})");
            Debug.Log(sb.ToString());
        }

        [Test]
        public void 곡괭이_굴은_어떤_차량도_못_지나고_드릴_굴은_트럭도_지난다()
        {
            // 설계 확정본: 드릴 한 줄 굴 단면 지름 실측 ≈ 3.0, 곡괭이 굴 지름 1.44. (DEVLOG B-1)
            foreach (var kind in Kinds)
            {
                Assert.Greater(VehicleSpec.EffectiveWidth(kind), 1.44f, $"{kind}: 곡괭이 굴(지름 1.44)은 못 지난다");
                Assert.Less(VehicleSpec.EffectiveWidth(kind), 3.0f, $"{kind}: 드릴 굴(지름 ≈3.0)은 지난다");
            }
        }

        // ── 모터 파라미터 = 명세 표 (VehicleMotorParams.For) ──

        [Test]
        public void 모터_파라미터는_명세_표에서_채운다_종류마다()
        {
            foreach (var kind in Kinds)
            {
                var p = VehicleMotorParams.For(kind);
                Assert.AreEqual(VehicleSpec.ControllerRadius(kind), p.Radius, Eps, $"{kind}: 반지름");
                Assert.AreEqual(VehicleSpec.ControllerHeight(kind), p.Height, Eps, $"{kind}: CC 높이");
                Assert.AreEqual(VehicleSpec.SkinWidth(kind), p.SkinWidth, Eps, $"{kind}: skin");
                Assert.AreEqual(VehicleSpec.MaxSpeed(kind), p.MaxSpeed, Eps, $"{kind}: 최대 속도");
                Assert.AreEqual(VehicleSpec.Acceleration(kind), p.Accel, Eps, $"{kind}: 가속");
                Assert.AreEqual(VehicleSpec.TurnRate(kind), p.MaxTurnDegPerSec, Eps, $"{kind}: 선회");
                Assert.AreEqual(VehicleSpec.ReverseSpeedRatio, p.ReverseRatio, Eps, $"{kind}: 후진 비율");
                Assert.AreEqual(VehicleSpec.MaxStepHeight, p.StepMax, Eps, $"{kind}: 넘는 턱");
                Assert.AreEqual(VehicleSpec.MaxSlopeDegrees, p.ClimbLimitDeg, Eps, $"{kind}: 보증 오르막");
                // 모터가 쓰는 유효 폭·높이는 명세의 충돌 유효 폭·높이와 같아야 한다 — 입구 문 여유 계산이 이 값으로 되어 있다.
                Assert.AreEqual(VehicleSpec.EffectiveWidth(kind), p.EffectiveWidth, Eps, $"{kind}: 유효 폭");
                Assert.AreEqual(VehicleSpec.EffectiveHeight(kind), p.EffectiveHeight, Eps, $"{kind}: 유효 높이");
            }
        }

        [Test]
        public void 모터_cc_slopeLimit_은_보증_오르막_40도에_허용_3도를_더한_43도다()
        {
            // 측정 E1b: CC 는 slopeLimit 바로 위 각도부터 막는다. 43 이면 40° 는 오르고 44° 부터 막힌다. 보증 각도(명세)와 CC 값이 어긋나면 안 된다.
            foreach (var kind in Kinds)
            {
                var p = VehicleMotorParams.For(kind);
                Assert.AreEqual(40f, VehicleSpec.MaxSlopeDegrees, Eps);
                Assert.AreEqual(VehicleSpec.MaxSlopeDegrees + p.ClimbToleranceDeg, p.SlopeLimitDeg, Eps, $"{kind}: cc.slopeLimit");
                Assert.AreEqual(43f, p.SlopeLimitDeg, Eps, $"{kind}: cc.slopeLimit 43");
                Assert.Less(p.SlopeLimitDeg, 44f, $"{kind}: 44° 는 막혀야 한다");
                Assert.Greater(p.SlopeLimitDeg, 29.05f, $"{kind}: 입구 경사로 29.05° 는 오른다");
            }
        }

        [Test]
        public void 모터_보조_기능은_모두_켜져_있고_공통_상수는_측정값이다()
        {
            foreach (var kind in Kinds)
            {
                var p = VehicleMotorParams.For(kind);
                Assert.IsTrue(p.MatchSlope && p.Snap && p.DynamicStep && p.LedgeAssist && p.SideDamping && p.SnapRayFallback, $"{kind}: 보조 기능");
                Assert.IsFalse(p.EnforceClimb, $"{kind}: 접촉 법선 되돌림은 턱 올라서기와 충돌해 꺼 둔다 (측정 E2)");
                Assert.AreEqual(0.3f, p.BaseStepMax, Eps, "평소 stepOffset 상한");
                Assert.AreEqual(1.2f, p.LedgeStepOffset, Eps, "턱 올라서기 stepOffset");
                Assert.AreEqual(0.05f, p.MaxStepSeconds, Eps, "dt 상한");
                Assert.AreEqual(0.5f, p.SubstepMeters, Eps, "서브스텝 길이(칸 절반)");
                Assert.AreEqual(-22f, p.Gravity, Eps);
                Assert.AreEqual(-40f, p.TerminalVelocity, Eps);
                Assert.AreEqual(p.Radius + 1f, p.StepLookAhead, Eps, "앞보기 = r + 1.0");
            }
        }

        [Test]
        public void 차량_레이어_상수는_수레_플레이어_상수와_같은_번호다()
        {
            Assert.AreEqual(Minecart.PlayerLayer, PhysicsLayers.Player);
            Assert.AreEqual(Minecart.CartLayer, PhysicsLayers.Cart);
            Assert.AreEqual(8, PhysicsLayers.Player);
            Assert.AreEqual(9, PhysicsLayers.Cart);
            Assert.AreEqual(10, PhysicsLayers.Vehicle);
            Assert.AreEqual(0, PhysicsLayers.Default);
        }

        [Test]
        public void 모터_파라미터는_명세_표를_읽고_턱_보조의_작은_단은_넘는_턱_한계보다_충분히_작다()
        {
            // 3d: 사람이 드릴로 판 굴 바닥의 가파른 홈(0.3~0.8m)을 넘으려고 모터가 앞 윗면 높이를 못 쟀을 때 쓰는 작은 단(SmallAssistStep)을 뒀다.
            // 높이를 증명하지 못한 채 쓰므로 CC 가 stepOffset + 0.1~0.2m 까지 오른다(E2)는 점을 감안해도 넘는 턱 한계(1.0m)를 못 넘어야 한다.
            foreach (var kind in Kinds)
            {
                var p = VehicleMotorParams.For(kind);
                Assert.AreEqual(VehicleSpec.MaxStepHeight, p.StepMax, Eps, $"{kind}: 넘는 턱 한계는 명세 표 값이다");
                Assert.AreEqual(VehicleSpec.MaxSlopeDegrees, p.ClimbLimitDeg, Eps, $"{kind}: 보증 오르막은 명세 표 값이다");
                Assert.Greater(p.SmallAssistStep, p.BaseStepMax + 0.05f, $"{kind}: 작은 단은 평소 stepOffset 보다 커야 의미가 있다");
                Assert.LessOrEqual(p.SmallAssistStep + 0.2f, p.StepMax, $"{kind}: 작은 단 + CC 여유(0.2m)가 넘는 턱 한계를 넘지 않는다");
                Assert.Greater(p.LedgeStepOffset, p.StepMax, $"{kind}: 큰 단은 한계 높이 턱을 확실히 오르게 한계보다 크다");
                // 굵은 캡슐(트럭 반지름 1.225)이 사람이 판 굴 바닥의 구 모양 홈 능선(접촉 법선 54~63°)을 타넘으려면 올라서기 걸음에서만 slopeLimit 을 풀어야 한다 — 평소 43°보다 크고 수직 벽을 안 타게 90° 미만.
                // 이 보조는 **종류와 무관하다**(예전엔 트럭 70° / ATV 0° 로 갈려, 같은 지형에서 한계가 달랐다 — 지표 직굴 림을 트럭만 넘었다). 받아들임 기준은 착지의 발자국 규모 평균 경사 검사가 따로 막는다.
                Assert.AreEqual(VehicleSpec.RidgeAssistSlopeDegrees, p.AssistSlopeLimitDeg, Eps, $"{kind}: 능선 보조 각도는 명세 표 값이다");
                Assert.Greater(p.AssistSlopeLimitDeg, p.SlopeLimitDeg, $"{kind}: 턱 올라서기 걸음의 slopeLimit 은 평소보다 커야 능선을 타넘는다");
                Assert.Less(p.AssistSlopeLimitDeg, 90f, $"{kind}: 턱 올라서기 걸음의 slopeLimit 은 수직 벽을 타지 않게 90도 미만이다");
            }
        }

        [Test]
        public void 오르막_판정_상수는_차량_종류와_무관하다_종류별_분기가_없다()
        {
            // 3단계 ATV 와 4단계 트럭이 같은 지형에서 한계가 갈리지 않게 — 오르막·턱을 가르는 모터 상수는 몸 크기(반지름·높이)에서만 달라지고 규칙 값은 전 종류가 같다.
            var atv = VehicleMotorParams.For(VehicleKind.Atv);
            foreach (var kind in Kinds)
            {
                var p = VehicleMotorParams.For(kind);
                Assert.AreEqual(atv.AssistSlopeLimitDeg, p.AssistSlopeLimitDeg, Eps, $"{kind}: 능선 보조 각도");
                Assert.AreEqual(atv.SlopeLimitDeg, p.SlopeLimitDeg, Eps, $"{kind}: CC slopeLimit");
                Assert.AreEqual(atv.ClimbLimitDeg, p.ClimbLimitDeg, Eps, $"{kind}: 보증 오르막");
                Assert.AreEqual(atv.ClimbToleranceDeg, p.ClimbToleranceDeg, Eps, $"{kind}: 허용 여유");
                Assert.AreEqual(atv.StepMax, p.StepMax, Eps, $"{kind}: 넘는 턱 한계");
                Assert.AreEqual(atv.LedgeStepOffset, p.LedgeStepOffset, Eps, $"{kind}: 큰 단");
                Assert.AreEqual(atv.SmallAssistStep, p.SmallAssistStep, Eps, $"{kind}: 작은 단");
                Assert.AreEqual(atv.LandingWindow, p.LandingWindow, Eps, $"{kind}: 착지 평균 경사 창");
                Assert.AreEqual(atv.LandingAhead, p.LandingAhead, Eps, $"{kind}: 착지 앞쪽 가파른 구간 검사 길이");
                Assert.AreEqual(atv.LandingStep, p.LandingStep, Eps, $"{kind}: 착지 레이 간격");
            }
            // 착지 창은 드릴 구 홈 한 주기(수평 1.2m)의 두 배 이상이라야 홈 요철이 평균에 묻힌다 (한 주기 = 구 간격 1.5m x cos(37°)).
            Assert.GreaterOrEqual(atv.LandingWindow * 2f, 2f * 1.5f * Mathf.Cos(40f * Mathf.Deg2Rad), "평균 경사 창이 홈 주기 두 개를 못 덮는다");
            // 앞쪽 검사는 가장 굵은 차의 발자국 반지름 + 림(0.75m) 폭까지 봐야 막다른 림 전체가 한눈에 들어온다.
            Assert.GreaterOrEqual(atv.LandingAhead, VehicleSpec.ControllerRadius(VehicleKind.LargeTruck) + VehicleSpec.SkinWidth(VehicleKind.LargeTruck) + 0.75f, "앞쪽 검사가 림을 다 못 본다");
        }

        [Test]
        public void 이름_약자_색은_종류마다_다르다()
        {
            Assert.AreEqual(3, Kinds.Select(VehicleSpec.DisplayName).Distinct().Count());
            Assert.AreEqual(3, Kinds.Select(VehicleSpec.ShortName).Distinct().Count());
            Assert.AreEqual(3, Kinds.Select(VehicleSpec.BodyColor).Distinct().Count());
            Assert.AreEqual("ATV", VehicleSpec.DisplayName(VehicleKind.Atv));
            Assert.AreEqual("소형 트럭", VehicleSpec.DisplayName(VehicleKind.SmallTruck));
            Assert.AreEqual("대형 트럭", VehicleSpec.DisplayName(VehicleKind.LargeTruck));
            foreach (var kind in Kinds)
            {
                Assert.IsFalse(string.IsNullOrEmpty(VehicleSpec.ShortName(kind)));
                Assert.Greater(VehicleSpec.EyeHeight(kind), 0f);
                Assert.Less(VehicleSpec.EyeHeight(kind), VehicleSpec.EffectiveHeight(kind) + 0.2f, $"{kind}: 눈높이가 차체 위로 너무 솟지 않는다");
            }
        }
    }
}
