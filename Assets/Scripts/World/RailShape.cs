using System.Collections.Generic;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 레일 한 칸의 생김새. 컨베이어와 같은 원칙 — **렌더러(실물)와 고스트(미리보기)가 같은 표를 읽는다.**
    ///
    /// 프리미티브 큐브만으로 만든다. 세 부품이다:
    /// - **레일 두 줄**: 폭 0.08, 높이 0.08(= 덱 높이), 칸 길이. 중심에서 좌우 0.30 에 놓는다.
    /// - **침목**: 폭 0.7 x 두께 0.04 x 길이 0.12, 칸당 3개. 레일 아래 깔린다.
    /// - **경사 판**: 경사 레일에만. 칸을 채우는 0.9 폭의 얇은 판을 45° 로 기울여 계단 위에 걸친다 —
    ///   수레가 계단 모서리가 아니라 이 판 위를 달리는 것처럼 보인다(콜라이더는 없다, 수레는 폴리라인을 따른다).
    ///
    /// 평 레일은 이웃에 따라 모양이 정해진다: 이웃이 둘이고 마주 보면 직선, 직각이면 반쪽 둘(ㄱ자), 하나면 그 축,
    /// 없으면 놓을 때의 방향 축. 입구 경사로 위(SurfaceRamp)는 표면 기울기(29°)로 눕힌 직선이다.
    /// </summary>
    public static class RailShape
    {
        public const float BarWidth = 0.08f;
        public const float BarHeight = RailSettings.DeckHeight;   // 0.08
        public const float BarOffset = 0.30f;                       // 중심에서 좌우

        public const float TieWidth = 0.70f;
        public const float TieThickness = 0.04f;
        public const float TieLength = 0.12f;

        public const float PlateWidth = 0.90f;
        public const float PlateThickness = 0.06f;

        /// <summary>입구 경사로 기울기(라디안). tan = 5/9.</summary>
        public static readonly float SurfaceRampSlope =
            (float)SurfaceWorld.TrenchDepth / (SurfaceWorld.TrenchEndX - SurfaceWorld.TrenchStartX);

        /// <summary>
        /// 한 칸의 부품을 세 목록에 나눠 담는다. <paramref name="mask"/> 는 RailNetwork.ConnectionMask (bit d = Facing d 로 이웃).
        /// </summary>
        public static void Emit(in RailPiece piece, int mask,
                                List<Matrix4x4> bars, List<Matrix4x4> ties, List<Matrix4x4> plates)
        {
            Vector3 floor = RailNetwork.FloorCenter(piece.Cell);

            switch (piece.Kind)
            {
                case RailKind.Ramp:
                {
                    // 오르는 쪽으로 1블록: 길이 √2, 45°. 중심 높이는 칸 중심의 덱 높이.
                    Vector3 dir = ToVector(piece.Facing);
                    Vector3 center = new Vector3(floor.x, piece.Cell.y + RailSettings.RampRise * 0.5f, floor.z);
                    EmitSloped(center, dir, RailSettings.RampRise, bars, ties, plates, withPlate: true);
                    return;
                }
                case RailKind.SurfaceRamp:
                {
                    // 동쪽(+x)으로 갈수록 낮아진다 — 오르는 쪽은 서쪽.
                    float centerY = RailNetwork.SurfaceRampTop(piece.Cell.x + 0.5f);
                    Vector3 center = new Vector3(floor.x, centerY, floor.z);
                    EmitSloped(center, Vector3.left, SurfaceRampSlope, bars, ties, plates, withPlate: false);
                    return;
                }
            }

            // 평 레일 — 이웃으로 모양 결정
            bool n = (mask & (1 << (int)Facing.North)) != 0;
            bool e = (mask & (1 << (int)Facing.East)) != 0;
            bool s = (mask & (1 << (int)Facing.South)) != 0;
            bool w = (mask & (1 << (int)Facing.West)) != 0;
            int count = (n ? 1 : 0) + (e ? 1 : 0) + (s ? 1 : 0) + (w ? 1 : 0);

            if (count == 2 && !((n && s) || (e && w)))
            {
                // 직각 — 이웃 쪽으로 반쪽씩
                for (int d = 0; d < 4; d++)
                    if ((mask & (1 << d)) != 0) EmitHalf(floor, ToVector((Facing)d), bars, ties);
                return;
            }

            Vector3 axis;
            if (n || s) axis = Vector3.forward;
            else if (e || w) axis = Vector3.right;
            else axis = ToVector(piece.Facing);
            EmitStraight(floor, axis, 1f, bars, ties, 3);
        }

        static Vector3 ToVector(Facing f)
        {
            var d = f.Delta();
            return new Vector3(d.x, 0f, d.z);
        }

        /// <summary>바닥 중심을 지나는 수평 직선 부품. length 는 축 방향 총 길이, ties 는 침목 수.</summary>
        static void EmitStraight(Vector3 floorCenter, Vector3 axis, float length,
                                 List<Matrix4x4> bars, List<Matrix4x4> ties, int tieCount)
        {
            Vector3 lateral = Vector3.Cross(Vector3.up, axis).normalized;
            Quaternion rot = Quaternion.LookRotation(axis, Vector3.up);
            Vector3 barCenter = floorCenter + new Vector3(0f, BarHeight * 0.5f, 0f);
            bars.Add(Matrix4x4.TRS(barCenter + lateral * BarOffset, rot, new Vector3(BarWidth, BarHeight, length)));
            bars.Add(Matrix4x4.TRS(barCenter - lateral * BarOffset, rot, new Vector3(BarWidth, BarHeight, length)));

            for (int i = 0; i < tieCount; i++)
            {
                float t = tieCount == 1 ? 0f : (i / (float)(tieCount - 1) - 0.5f) * (length - TieLength * 2f);
                ties.Add(Matrix4x4.TRS(floorCenter + axis * t + new Vector3(0f, TieThickness * 0.5f, 0f),
                                       rot, new Vector3(TieWidth, TieThickness, TieLength)));
            }
        }

        /// <summary>중심에서 d 쪽 가장자리까지의 반쪽 (ㄱ자의 한 팔).</summary>
        static void EmitHalf(Vector3 floorCenter, Vector3 d, List<Matrix4x4> bars, List<Matrix4x4> ties)
        {
            Vector3 center = floorCenter + d * 0.25f;
            EmitStraight(center, d, 0.5f, bars, ties, 1);
        }

        /// <summary>
        /// 기울어진 직선 부품. center 는 판의 중심(바닥 기준 높이 포함), dir 은 오르는 수평 방향,
        /// rise 는 수평 1m 당 상승. 길이는 한 칸이 수평 1m 를 덮도록 √(1 + rise²).
        /// </summary>
        static void EmitSloped(Vector3 center, Vector3 dir, float rise,
                               List<Matrix4x4> bars, List<Matrix4x4> ties, List<Matrix4x4> plates, bool withPlate)
        {
            Vector3 along = (dir + Vector3.up * rise).normalized;
            float length = Mathf.Sqrt(1f + rise * rise);
            Quaternion rot = Quaternion.LookRotation(along, Vector3.up);
            Vector3 normal = rot * Vector3.up;   // 판에 수직
            Vector3 lateral = rot * Vector3.right;

            Vector3 barCenter = center + normal * (BarHeight * 0.5f);
            bars.Add(Matrix4x4.TRS(barCenter + lateral * BarOffset, rot, new Vector3(BarWidth, BarHeight, length)));
            bars.Add(Matrix4x4.TRS(barCenter - lateral * BarOffset, rot, new Vector3(BarWidth, BarHeight, length)));

            for (int i = 0; i < 3; i++)
            {
                float t = (i - 1) * (length * 0.5f - TieLength);
                ties.Add(Matrix4x4.TRS(center + along * t + normal * (TieThickness * 0.5f),
                                       rot, new Vector3(TieWidth, TieThickness, TieLength)));
            }

            if (withPlate)
                plates.Add(Matrix4x4.TRS(center - normal * (PlateThickness * 0.5f), rot,
                                         new Vector3(PlateWidth, PlateThickness, length)));
        }
    }
}
