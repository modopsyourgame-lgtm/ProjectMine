using System;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// CharacterController 의 OnControllerColliderHit 은 **같은 GameObject 의 MonoBehaviour** 에만 온다.
    /// <see cref="VehicleMotor"/> 는 MonoBehaviour 가 아니므로 이 얇은 중계기가 그 이벤트를 모터로 넘긴다.
    /// (3단계 Vehicle 컴포넌트가 생기면 그쪽이 직접 모터에 넘기고 이 클래스는 필요 없어진다 — 모터 스파이크용.)
    /// </summary>
    public sealed class VehicleHitRelay : MonoBehaviour
    {
        public Action<ControllerColliderHit> Hit;

        void OnControllerColliderHit(ControllerColliderHit hit) => Hit?.Invoke(hit);
    }
}
