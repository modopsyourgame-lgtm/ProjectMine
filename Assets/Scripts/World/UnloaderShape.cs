using System.Collections.Generic;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 언로더의 생김새 (SPEC 19장). **실물(<see cref="Unloader.BuildBody"/>)과 고스트(PlacementGhost.ShowUnloader)가 같은
    /// 부품표를 읽는다** — <see cref="ConveyorShape"/> 와 같은 이유다: 미리보기가 가리키는 방향과 실물이 가리키는 방향이
    /// 다르면 조준이 맞는지 알 길이 없다. 3D 모델 없이 프리미티브 큐브의 크기·위치·회전만으로 만든다.
    ///
    /// 읽어야 하는 것은 둘이다 — **어느 쪽으로 내보내는가**, **어느 저장고에서 꺼내는가**. 윗면을 **흐름 그림**으로 쓴다:
    /// 벨트 위의 화살촉(">")이 "이쪽으로 흐른다" 를 말하는 것과 같은 언어다.
    ///
    /// - 내보내는 쪽: 몸통 윗면의 **어두운 화살표**가 앞을 가리키고, 앞면에서 **주둥이**가 벨트 덱 높이로 칸 경계 너머까지
    ///   튀어나온다(추출기의 홈통과 같은 발상 — 벨트 위에 얹힌 것처럼 보인다). 벨트가 있든 없든 늘 보인다.
    /// - 꺼내는 저장고: 앞을 뺀 세 방향 중 **저장고가 붙은 쪽마다** 윗면 그 가장자리에 **밝은 화살촉이 몸통 중심을 향해** 놓이고
    ///   (위에서 내려다볼 때 "여기서 들어온다"), 옆면에는 **밝은 연결관**이 그 저장고 몸통까지 뻗는다(옆에서 볼 때). 저장고를 붙이면
    ///   생기고 떼면 사라진다(추출기 홈통과 같다). 밝은 화살촉이 없는 쪽에서는 꺼내지 않는다.
    ///   연결관만으로는 부족했다 — 컨테이너·금고는 몸통이 칸을 거의 채워(0.96 / 0.9) 언로더와의 틈이 0.08~0.12m 뿐이라 위에서 보면
    ///   연결관이 안 보였다(배치모드 스크린샷으로 확인). 윗면 화살촉은 저장고 티어와 상관없이 늘 보인다.
    /// - 지정한 종류가 있으면 윗면 **앞쪽 오른쪽 모서리**에 그 종류 색의 작은 표식(정밀 컨베이어의 지정 광종 표식과 같은 발상) —
    ///   나가는 쪽 가까이에 둬서 "무엇이 나가는가" 로 읽힌다.
    ///
    /// 좌표는 전부 **칸 바닥 한가운데** 기준이다(<see cref="ConveyorShape.FloorCenter"/>).
    /// </summary>
    public static class UnloaderShape
    {
        /// <summary>낮고 넓은 몸통. 저장고(0.6~1.0m)보다 낮아 "저장고에 딸린 부속" 으로 읽힌다.</summary>
        public static readonly Vector3 BodySize = new Vector3(0.80f, 0.40f, 0.80f);

        /// <summary>앞 주둥이 — 몸통 앞면(0.40)에서 칸 경계(0.50) 너머 0.06m 까지. 바닥은 벨트 덱(0.12)과 같다.</summary>
        public const float NozzleWidth = 0.34f;
        public const float NozzleHeight = 0.20f;
        public const float NozzleLength = 0.16f;

        /// <summary>윗면 출력 화살표(어두운 색). 몸통 윗면(±0.40) 안에 든다. 뒤쪽(-0.05 이하)은 입력 화살촉 자리라 비워 둔다.</summary>
        public const float ArrowThickness = 0.022f;
        public const float ArrowShaftWidth = 0.10f;
        public const float ArrowShaftLength = 0.16f;
        public const float ArrowShaftCenter = 0.03f;
        public const float ArrowHeadWidth = 0.09f;
        public const float ArrowHeadArm = 0.20f;
        /// <summary>칸 중심에서 화살촉 꼭짓점까지 (앞쪽으로).</summary>
        public const float ArrowTip = 0.26f;

        /// <summary>
        /// 윗면 입력 화살촉(밝은 색) — 저장고가 붙은 가장자리에서 **몸통 중심을 향한다**. 꼭짓점이 중심에서 0.14m,
        /// 두 팔은 그 바깥으로 벌어져 가장자리(0.40) 안쪽 0.25 까지 뻗는다. 출력 화살표(앞쪽)·지정 표식(앞 오른쪽 모서리)과 안 겹친다.
        /// </summary>
        public const float InArrowTip = 0.14f;
        public const float InArrowHeadArm = 0.16f;
        public const float InArrowHeadWidth = 0.08f;

        /// <summary>
        /// 연결관. 몸통 옆면(0.40)에서 옆 칸 저장고 몸통(가장 얇은 상자도 0.60)까지 이어 붙는다 — 몸통과 저장고 사이의
        /// 틈(상자 0.20 / 금고 0.10 / 컨테이너 0.08)을 메워 "이 저장고에 물려 있다" 로 읽히게 한다. 높이는 가장 낮은 저장고
        /// (상자 0.6m) 안에 든다.
        /// </summary>
        public const float PipeWidth = 0.22f;
        public const float PipeHeight = 0.14f;
        public const float PipeLength = 0.26f;
        public const float PipeCenter = 0.50f;
        public const float PipeY = 0.18f;

        /// <summary>지정 종류 표식. 윗면 앞 오른쪽 모서리 — 출력 화살표·오른쪽 입력 화살촉과 안 겹친다.</summary>
        public const float MarkerSize = 0.16f;
        public const float MarkerCorner = 0.28f;

        /// <summary>부품 하나 — 칸 바닥 한가운데 기준 위치·회전·크기.</summary>
        public readonly struct Part
        {
            public readonly Vector3 Position;
            public readonly Quaternion Rotation;
            public readonly Vector3 Scale;

            public Part(Vector3 position, Quaternion rotation, Vector3 scale)
            {
                Position = position;
                Rotation = rotation;
                Scale = scale;
            }

            /// <summary>월드 좌표의 행렬 — 고스트가 이걸로 그린다.</summary>
            public Matrix4x4 InCell(Vector3Int cell) =>
                Matrix4x4.TRS(ConveyorShape.FloorCenter(cell) + Position, Rotation, Scale);
        }

        public static Part Body() =>
            new Part(new Vector3(0f, BodySize.y * 0.5f, 0f), Quaternion.identity, BodySize);

        public static Part Nozzle(Facing facing)
        {
            Vector3 d = (Vector3)facing.Delta();
            float center = BodySize.z * 0.5f + NozzleLength * 0.5f;
            return new Part(d * center + new Vector3(0f, ConveyorShape.DeckHeight + NozzleHeight * 0.5f, 0f),
                            facing.Rotation(), new Vector3(NozzleWidth, NozzleHeight, NozzleLength));
        }

        static float ArrowY => BodySize.y + ArrowThickness * 0.5f;

        public static Part ArrowShaft(Facing facing)
        {
            Vector3 d = (Vector3)facing.Delta();
            return new Part(d * ArrowShaftCenter + new Vector3(0f, ArrowY, 0f), facing.Rotation(),
                            new Vector3(ArrowShaftWidth, ArrowThickness, ArrowShaftLength));
        }

        /// <summary>
        /// 화살촉 한 팔 — 흐름 방향(flow)을 가리키는 V 의 팔. arm = -1(왼쪽 팔) / +1(오른쪽 팔), 두 팔을 ±45° 로 벌려 꼭짓점(tip)을 맞춘다.
        /// 출력 화살표(<see cref="ArrowHead"/>)와 입력 화살촉(<see cref="InArrowHead"/>)이 같은 식을 쓴다 — 방향만 다르다.
        /// </summary>
        static Part Chevron(Facing flow, Vector3 tip, int arm, float length, float width)
        {
            var rot = Quaternion.Euler(0f, (int)flow * 90f + arm * 45f, 0f);
            Vector3 center = tip - rot * new Vector3(0f, 0f, length * 0.5f);
            return new Part(center, rot, new Vector3(width, ArrowThickness, length));
        }

        /// <summary>출력 화살촉 한 팔. side = -1(왼쪽 팔) / +1(오른쪽 팔). 꼭짓점은 앞쪽 <see cref="ArrowTip"/>.</summary>
        public static Part ArrowHead(Facing facing, int side) =>
            Chevron(facing, (Vector3)facing.Delta() * ArrowTip + new Vector3(0f, ArrowY, 0f), side, ArrowHeadArm, ArrowHeadWidth);

        /// <summary>
        /// 입력 화살촉 한 팔 — side 쪽(절대 방향) 저장고에서 **몸통 중심을 향해** 들어오는 V. arm = -1 / +1.
        /// 흐름 방향은 저장고 쪽의 반대(=중심 쪽)이고 꼭짓점은 저장고 쪽으로 <see cref="InArrowTip"/> 떨어진 자리다.
        /// </summary>
        public static Part InArrowHead(Facing side, int arm) =>
            Chevron(side.Opposite(), (Vector3)side.Delta() * InArrowTip + new Vector3(0f, ArrowY, 0f), arm, InArrowHeadArm, InArrowHeadWidth);

        /// <summary>side 쪽(절대 방향) 저장고로 뻗는 연결관.</summary>
        public static Part Intake(Facing side)
        {
            Vector3 d = (Vector3)side.Delta();
            return new Part(d * PipeCenter + new Vector3(0f, PipeY, 0f), side.Rotation(),
                            new Vector3(PipeWidth, PipeHeight, PipeLength));
        }

        /// <summary>지정 종류 표식 — 윗면 앞 오른쪽 모서리(나가는 쪽 가까이).</summary>
        public static Part Marker(Facing facing)
        {
            Vector3 d = (Vector3)facing.Delta();
            Vector3 right = (Vector3)facing.Right().Delta();
            return new Part((d + right) * MarkerCorner + new Vector3(0f, BodySize.y + MarkerSize * 0.5f, 0f), Quaternion.identity,
                            new Vector3(MarkerSize, MarkerSize, MarkerSize));
        }

        /// <summary>이 방향(절대)에 저장고가 붙었다고 마스크에 적혀 있는가. 비트 k = <see cref="Facing"/> k.</summary>
        public static bool HasIntake(int mask, Facing side) => (mask & (1 << (int)side)) != 0;

        public static int IntakeCount(int mask)
        {
            int n = 0;
            for (int k = 0; k < 4; k++) if ((mask & (1 << k)) != 0) n++;
            return n;
        }

        /// <summary>
        /// 고스트용 — 한 칸의 부품을 세 목록(월드 행렬)에 나눠 담는다. 몸통 / 어두운 부품(주둥이·화살표) / 밝은 부품(붙은 저장고마다
        /// 연결관 1 + 입력 화살촉 2). 고스트는 초록·빨강 세 재질(판·어두운 색·밝은 색)로 칠한다. 지정 표식은 그리지 않는다(설치 전엔 지정이 없다).
        /// </summary>
        public static void Emit(Vector3Int cell, Facing facing, int intakeMask,
                                List<Matrix4x4> body, List<Matrix4x4> dark, List<Matrix4x4> light)
        {
            body.Add(Body().InCell(cell));
            dark.Add(Nozzle(facing).InCell(cell));
            dark.Add(ArrowShaft(facing).InCell(cell));
            dark.Add(ArrowHead(facing, -1).InCell(cell));
            dark.Add(ArrowHead(facing, +1).InCell(cell));
            for (int k = 0; k < 4; k++)
            {
                var side = (Facing)k;
                if (side == facing) continue;   // 앞은 출구다 — 저장고를 꺼내는 쪽으로 세지 않는다
                if (!HasIntake(intakeMask, side)) continue;
                light.Add(Intake(side).InCell(cell));
                light.Add(InArrowHead(side, -1).InCell(cell));
                light.Add(InArrowHead(side, +1).InCell(cell));
            }
        }

        /// <summary>붙은 저장고 하나가 만드는 밝은 부품 수(연결관 1 + 입력 화살촉 2). 테스트·고스트 그리기 수가 본다.</summary>
        public const int PartsPerIntake = 3;

        /// <summary>몸통 1 + 주둥이·화살표 4. 저장고가 안 붙었을 때의 고스트 부품 수.</summary>
        public const int BasePartCount = 5;
    }
}
