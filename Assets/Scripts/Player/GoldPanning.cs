using ProjectMine.Items;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectMine.Player
{
    /// <summary>
    /// SPEC 6장 계곡 사금.
    ///   웅덩이에서 E키 홀드 5초 → 사금 1~3개. 무한 반복 가능.
    ///
    /// 홀드를 놓거나 웅덩이에서 벗어나면 진행도는 0으로 돌아간다.
    /// 인벤에 자리가 없으면 시작조차 하지 않는다(굴착과 같은 규칙).
    /// </summary>
    public class GoldPanning : MonoBehaviour
    {
        [Tooltip("SPEC 6장: 홀드 5초")]
        public float holdSeconds = 5f;

        [Tooltip("SPEC 6장: 사금 1~3개")]
        public int minYield = 1;
        public int maxYield = 3;

        [Tooltip("웅덩이 중심에서 이 거리 안이면 채취할 수 있다.")]
        public float pondRadius = 5f;

        public Vector3 PondCenter { get; set; }
        public Inventory Inventory { get; set; }

        /// <summary>지금 웅덩이 안에 있는가.</summary>
        public bool InRange { get; private set; }

        /// <summary>홀드 진행률 0~1.</summary>
        public float Progress01 { get; private set; }

        /// <summary>인벤이 가득 차서 채취할 수 없는가.</summary>
        public bool Blocked { get; private set; }

        /// <summary>지금까지 캔 사금 총량. 로그/테스트용.</summary>
        public int TotalPanned { get; private set; }

        float held;

        void Update()
        {
            var keyboard = Keyboard.current;
            bool holding = keyboard != null
                           && keyboard.eKey.isPressed
                           && Cursor.lockState == CursorLockMode.Locked;

            Tick(holding, Time.deltaTime);
        }

        /// <summary>입력에서 분리해 뒀다. 테스트에서 키보드 없이 부를 수 있다.</summary>
        public void Tick(bool holdPressed, float deltaTime)
        {
            InRange = IsInPond();

            // 최대 산출량만큼 자리가 있어야 시작한다. 캐고 나서 넘쳐 버리는 일이 없게.
            Blocked = Inventory != null && !Inventory.CanAccept(ItemType.GoldDust, maxYield);

            if (!InRange || !holdPressed || Blocked)
            {
                held = 0f;
                Progress01 = 0f;
                return;
            }

            held += deltaTime;
            Progress01 = Mathf.Clamp01(held / holdSeconds);

            if (held < holdSeconds) return;

            held = 0f;
            Progress01 = 0f;
            Collect();
        }

        bool IsInPond()
        {
            Vector3 flat = transform.position - PondCenter;
            flat.y = 0f;
            return flat.sqrMagnitude <= pondRadius * pondRadius;
        }

        void Collect()
        {
            int amount = Random.Range(minYield, maxYield + 1);
            int added = Inventory != null ? Inventory.Add(ItemType.GoldDust, amount) : 0;
            TotalPanned += added;
        }
    }
}
