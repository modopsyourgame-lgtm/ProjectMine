using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 물리 레이어 번호와 충돌 행렬의 **단일 출처**. 지금까지 레이어 8(플레이어)·9(수레)는 <see cref="Minecart"/> 의 상수와 <c>ApplyCollisionIgnore</c> 안에 흩어져 있었다.
    /// 차량(레이어 10)이 생기면서 행렬을 만지는 곳이 하나 더 늘어, 번호와 "누구와 충돌하지 않는가" 를 여기 한 곳에 모은다
    /// (<see cref="Minecart.PlayerLayer"/>·<see cref="Minecart.CartLayer"/> 와 같은 값이다 — 테스트가 못 박는다).
    ///
    /// **행렬은 전역이고 세션 동안 지속된다.** <see cref="Physics.IgnoreLayerCollision"/> 은 PlayMode 테스트 사이에도 남는다. 그래서 <see cref="Ensure"/> 는 멱등이고,
    /// 차량이 서고 움직이고 복원될 때마다 다시 불러도 된다(Minecart.ApplyCollisionIgnore 와 같은 이유).
    ///
    /// **왜 <see cref="Physics.IgnoreCollision"/>(짝 무시)이 아니라 레이어 행렬인가.** <see cref="CharacterController.Move"/> 는 짝 무시를 보지 않고 레이어 행렬만 본다.
    /// CC 를 껐다 켜면(Seat) 짝 무시는 잊힌다. 수레가 좁은 갱도에서 플레이어에 막혀 스톨했던 사고(DEVLOG)의 결론이다.
    /// </summary>
    public static class PhysicsLayers
    {
        /// <summary>지형 청크·지상·상점·경사로 박스·경계 케이지가 모두 이 레이어다.</summary>
        public const int Default = 0;

        /// <summary>플레이어 CharacterController 가 든 GameObject. <see cref="Minecart.PlayerLayer"/> 와 같은 값.</summary>
        public const int Player = 8;

        /// <summary>레일 위 광산수레. <see cref="Minecart.CartLayer"/> 와 같은 값.</summary>
        public const int Cart = 9;

        /// <summary>
        /// 차량(ATV·트럭) CharacterController 를 가진 GameObject. TagManager 에 이름 "Vehicle" 이 있다.
        /// 행렬: 플레이어·수레·차량끼리 **끔**, 기본 레이어(지형·지상·박스)와는 **켬**.
        /// </summary>
        public const int Vehicle = 10;

        /// <summary>
        /// 차량 레이어의 충돌 행렬을 세운다. 멱등이다.
        ///  - (Vehicle, Player) 끔 — 플레이어는 서 있는 차량을 **통과한다**. 3m 캡슐이 좁은 굴을 영구히 막는 소프트락을 피한다(수레와 같은 정책).
        ///  - (Vehicle, Cart) 끔 — 수레의 스톨 가드가 취약하다.
        ///  - (Vehicle, Vehicle) 끔 — 차량끼리는 CC↔CC 충돌로 막지 않는다. 측정 E10(VehicleMotorMeasureTests): 큰 트럭의 아랫구가 정지한 작은 ATV 캡슐 위를 걸을 만한 경사로 읽어 **타고 넘는다**.
        ///    차량끼리 막는 일은 <see cref="VehicleMotor.Others"/> 의 원-원 밀어내기가 한다.
        ///  - (Vehicle, Default) 는 건드리지 않는다 — 기본값이 "충돌" 이다.
        /// </summary>
        public static void Ensure()
        {
            Physics.IgnoreLayerCollision(Vehicle, Player, true);
            Physics.IgnoreLayerCollision(Vehicle, Cart, true);
            Physics.IgnoreLayerCollision(Vehicle, Vehicle, true);
        }

        /// <summary>
        /// 이 레이어가 **실제로 부딪히는** 레이어만 담은 물리 질의 마스크 (행렬에서 도출). 물리 질의(SphereCast·CheckCapsule·Raycast)는 레이어 충돌 행렬을 안 본다 —
        /// 그냥 <c>~0</c> 으로 쏘면 충돌하지 않게 해 둔 수레·차량을 지면으로 잘못 잡는다. <c>FirstPersonController.GroundQueryMask</c> 가 하던 계산을 일반화한 것이다.
        /// </summary>
        public static int MaskFor(int layer)
        {
            int mask = 0;
            for (int other = 0; other < 32; other++)
                if (!Physics.GetIgnoreLayerCollision(layer, other)) mask |= 1 << other;
            return mask;
        }

        /// <summary>차량이 부딪히는 레이어의 질의 마스크 — <see cref="Ensure"/> 를 먼저 부른다.</summary>
        public static int VehicleMask()
        {
            Ensure();
            return MaskFor(Vehicle);
        }
    }
}
