using System.Collections.Generic;
using ProjectMine.Items;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 벨트 한 칸의 생김새. **렌더러(실물)와 고스트(미리보기)가 같은 표를 읽는다** —
    /// 미리보기와 실물이 다르게 생기면 조준이 맞는지 알 길이 없다.
    ///
    /// 3D 모델이 아니라 프리미티브 큐브의 크기·위치·회전만으로 만든다. 세 층이다:
    ///
    /// - **판**: 칸을 꽉 채우는 1.0 x 1.0 판. 옆 칸 판과 모서리가 딱 맞닿아 라인이 끊기지 않는다
    ///   (예전 0.7 폭 판은 옆 칸과 0.3m 틈이 벌어져 꺾이는 자리가 이어져 보이지 않았다)
    /// - **줄무늬**: 판 위에 얹는 0.5 폭 띠. 흐름 경로를 그린다 — 직진은 한 줄, 꺾임은 ㄱ자,
    ///   병합·분산은 十자. 반 칸(가장자리→중심) 단위로 이어 붙이므로 옆 칸 줄무늬와 끝이 맞닿는다
    /// - **화살촉**: 출구 쪽을 가리키는 작은 V. 아이템이 안 흐를 때도 방향이 읽히도록 상시 표시한다.
    ///   0.3m 짜리라 화면을 어지럽히지 않는다 (판정은 스크린샷으로 했다)
    ///
    /// 수직 벨트는 판 + 뒤쪽 반 칸 줄무늬(들어오는 쪽) + 기둥. 기둥은 위·아래 반쪽으로 나눠
    /// **나가는 쪽 끝을 밝게** 칠한다 — 올림은 위가, 내림은 아래가 밝다.
    /// </summary>
    public static class ConveyorShape
    {
        public const float PlateHeight = ConveyorSettings.Thickness;   // 0.08
        public const float StripeHeight = 0.02f;
        public const float StripeWidth = 0.5f;

        /// <summary>판 + 줄무늬 + 화살촉을 다 얹은 높이. 아이템과 추출기 배출구가 이 면에 닿는다.</summary>
        public const float DeckHeight = PlateHeight + StripeHeight * 2f;   // 0.12

        public static readonly Vector3 PlateSize = new Vector3(1f, PlateHeight, 1f);
        public static readonly Vector3 FullStripe = new Vector3(StripeWidth, StripeHeight, 1f);
        public static readonly Vector3 HalfStripe = new Vector3(StripeWidth, StripeHeight, 0.5f);

        /// <summary>화살촉 한 팔. 두 팔을 ±45도로 벌려 꼭짓점을 맞춘다.</summary>
        public static readonly Vector3 ChevronArm = new Vector3(0.05f, StripeHeight, 0.30f);

        /// <summary>칸 중심에서 화살촉 꼭짓점까지 (출구 쪽으로).</summary>
        public const float ChevronTip = 0.20f;

        public const float PillarHeight = 0.9f;
        public static readonly Vector3 PillarHalf = new Vector3(0.35f, PillarHeight * 0.5f, 0.35f);

        /// <summary>칸 바닥 한가운데. 칸 중심(y+0.5)에 놓으면 벨트가 0.5m 뜬다.</summary>
        public static Vector3 FloorCenter(Vector3Int cell) => new Vector3(cell.x + 0.5f, cell.y, cell.z + 0.5f);

        /// <summary>
        /// 한 칸의 부품을 세 목록에 나눠 담는다. 렌더러는 종류별 색으로, 고스트는 초록/빨강으로 칠한다.
        /// </summary>
        public static void Emit(ConveyorKind kind, Facing facing, bool liftUp, Vector3Int cell,
                                List<Matrix4x4> plate, List<Matrix4x4> stripe, List<Matrix4x4> chevron)
        {
            Vector3 floor = FloorCenter(cell);

            plate.Add(Matrix4x4.TRS(floor + new Vector3(0f, PlateHeight * 0.5f, 0f),
                                    Quaternion.identity, PlateSize));

            switch (kind)
            {
                case ConveyorKind.Straight:
                    stripe.Add(Matrix4x4.TRS(floor + StripeLift, facing.Rotation(), FullStripe));
                    AddChevron(floor, facing, chevron);
                    break;

                case ConveyorKind.TurnLeft:
                    AddHalf(floor, facing.Left(), stripe);      // 들어오는 쪽
                    AddHalf(floor, facing, stripe);             // 나가는 쪽
                    AddChevron(floor, facing, chevron);
                    break;

                case ConveyorKind.TurnRight:
                    AddHalf(floor, facing.Right(), stripe);
                    AddHalf(floor, facing, stripe);
                    AddChevron(floor, facing, chevron);
                    break;

                case ConveyorKind.Merge:
                case ConveyorKind.Split:
                    AddHalf(floor, facing.Opposite(), stripe);
                    AddHalf(floor, facing.Left(), stripe);
                    AddHalf(floor, facing.Right(), stripe);
                    AddHalf(floor, facing, stripe);
                    AddChevron(floor, facing, chevron);
                    break;

                // 정밀좌·정밀우: 뒤(입력) + 앞(직진 출력) + 한쪽 옆(지정 광종 출력) — 분산의 十자에서
                // 반대쪽 팔 하나를 뺀 T자. 지정 여부와 무관하게 항상 이 모양으로 그린다(모양은 물리적
                // 형태고, 지금 뭐가 갈라지는지는 별도의 작은 표식이 말한다 — MarkerPosition).
                case ConveyorKind.PrecisionLeft:
                    AddHalf(floor, facing.Opposite(), stripe);
                    AddHalf(floor, facing, stripe);
                    AddHalf(floor, facing.Left(), stripe);
                    AddChevron(floor, facing, chevron);
                    break;

                case ConveyorKind.PrecisionRight:
                    AddHalf(floor, facing.Opposite(), stripe);
                    AddHalf(floor, facing, stripe);
                    AddHalf(floor, facing.Right(), stripe);
                    AddChevron(floor, facing, chevron);
                    break;

                case ConveyorKind.Vertical:
                {
                    AddHalf(floor, facing.Opposite(), stripe);   // 뒤에서 들어온다
                    var lower = Matrix4x4.TRS(floor + new Vector3(0f, PillarHeight * 0.25f, 0f),
                                              Quaternion.identity, PillarHalf);
                    var upper = Matrix4x4.TRS(floor + new Vector3(0f, PillarHeight * 0.75f, 0f),
                                              Quaternion.identity, PillarHalf);
                    // 나가는 쪽 끝이 밝다 (줄무늬 색)
                    (liftUp ? plate : stripe).Add(lower);
                    (liftUp ? stripe : plate).Add(upper);
                    break;
                }
            }
        }

        static readonly Vector3 StripeLift = new Vector3(0f, PlateHeight + StripeHeight * 0.5f, 0f);

        /// <summary>칸 가장자리에서 중심까지 오는 반 칸 띠. side 쪽 가장자리에 끝이 닿는다.</summary>
        static void AddHalf(Vector3 floor, Facing side, List<Matrix4x4> stripe)
        {
            Vector3 d = (Vector3)side.Delta();
            stripe.Add(Matrix4x4.TRS(floor + StripeLift + d * 0.25f, side.Rotation(), HalfStripe));
        }

        /// <summary>출구 쪽을 가리키는 V. 줄무늬 위에 얹는다.</summary>
        static void AddChevron(Vector3 floor, Facing facing, List<Matrix4x4> chevron)
        {
            float yaw = (int)facing * 90f;
            Vector3 tip = floor + (Vector3)facing.Delta() * ChevronTip
                          + new Vector3(0f, PlateHeight + StripeHeight * 1.5f, 0f);

            for (int s = -1; s <= 1; s += 2)
            {
                var rot = Quaternion.Euler(0f, yaw + s * 45f, 0f);
                Vector3 center = tip - rot * new Vector3(0f, 0f, ChevronArm.z * 0.5f);
                chevron.Add(Matrix4x4.TRS(center, rot, ChevronArm));
            }
        }

        /// <summary>
        /// 실려 가는 아이템의 자리. 꺾이는 벨트는 들어오는 팔을 따라 중심까지 온 뒤 나가는 팔로 꺾인다 —
        /// 나가는 축만 따라 미끄러지면 앞 반 칸 동안 아이템이 줄무늬 밖 판 위를 지나간다.
        /// </summary>
        public static Vector3 ItemPosition(ConveyorKind kind, Facing facing, bool liftUp, Vector3Int cell,
                                           float progress01, float itemHeight,
                                           ItemType carried = default, ItemType filter = default)
        {
            Vector3 floor = FloorCenter(cell);
            float t = Mathf.Clamp01(progress01);
            var lift = new Vector3(0f, DeckHeight + itemHeight * 0.5f, 0f);

            switch (kind)
            {
                case ConveyorKind.Vertical:
                {
                    float y = liftUp ? t : 1f - t;
                    return floor + new Vector3(0f, y + itemHeight * 0.5f, 0f);
                }

                case ConveyorKind.TurnLeft:
                case ConveyorKind.TurnRight:
                {
                    Facing side = kind == ConveyorKind.TurnLeft ? facing.Left() : facing.Right();
                    Vector3 inEdge = (Vector3)side.Delta() * 0.5f;     // 들어오는 가장자리
                    if (t < 0.5f) return floor + lift + inEdge * (1f - t * 2f);
                    return floor + lift + (Vector3)facing.Delta() * (t - 0.5f);
                }

                // 정밀좌·정밀우: 지금 실린 이 아이템이 지정 광종이 아니면(또는 미지정이면) 뒤→앞
                // 직선이고, 지정 광종이면 뒤에서 들어와 가운데를 지나 옆으로 꺾인다 — 좌측·우측 벨트와
                // 같은 곡선이되 입구가 옆이 아니라 뒤다.
                case ConveyorKind.PrecisionLeft:
                case ConveyorKind.PrecisionRight:
                {
                    if (carried == ItemType.None || carried != filter)
                        return floor + lift + (Vector3)facing.Delta() * (t - 0.5f);

                    Facing side = kind == ConveyorKind.PrecisionLeft ? facing.Left() : facing.Right();
                    Vector3 inEdge = (Vector3)facing.Opposite().Delta() * 0.5f;
                    if (t < 0.5f) return floor + lift + inEdge * (1f - t * 2f);
                    return floor + lift + (Vector3)side.Delta() * (t - 0.5f);
                }

                default:
                    return floor + lift + (Vector3)facing.Delta() * (t - 0.5f);
            }
        }

        /// <summary>
        /// 정밀좌·정밀우 위에 지정 광종을 작게 보여줄 자리. 갈라지는 쪽 가장자리 — 라인을 보고
        /// 어디서 무엇이 갈라지는지 알 수 있어야 한다(SPEC 15장). 미지정이면 호출하지 않는다.
        /// </summary>
        public static Vector3 MarkerPosition(ConveyorKind kind, Facing facing, Vector3Int cell, float markerHeight)
        {
            Facing side = kind == ConveyorKind.PrecisionLeft ? facing.Left() : facing.Right();
            return FloorCenter(cell) + (Vector3)side.Delta() * 0.32f
                   + new Vector3(0f, DeckHeight + markerHeight * 0.5f, 0f);
        }
    }
}
