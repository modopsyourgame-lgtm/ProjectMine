using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 2d-1 자동 판매기. 지상에만 설치할 수 있다 — 광산 안(y &lt; 0)에서 바로 팔 수 있으면
    /// 레일을 깔 이유가 사라진다 (SPEC 15장).
    ///
    /// 상자와 달리 **아무것도 담아 두지 않는다.** 컨베이어나 하역장이 밀어넣는 순간 그 자리에서
    /// 소지금으로 바뀐다 — MachineYard.TrySell 이 실제 판매를 하고, 이 컴포넌트는 자리와
    /// 누계(팔린 개수·매출)만 쥔다. 판매 여부·가격 판정은 여기서 하지 않는다 —
    /// PriceTable.SellPrice 가 0보다 큰 것만 받는다는 규칙이 MachineYard 쪽에 한 곳뿐이다.
    /// </summary>
    public class Vendor : MonoBehaviour
    {
        [Tooltip("이 거리 안에서 E 를 누르면 누적 판매 현황이 뜬다.")]
        public float interactRange = 3f;

        public Vector3Int Cell { get; private set; }

        /// <summary>지금까지 팔린 개수(전 광종 합계).</summary>
        public int SoldCount { get; private set; }

        /// <summary>지금까지 벌어들인 돈(전 광종 합계).</summary>
        public int Revenue { get; private set; }

        /// <summary>MachineYard 가 설치·복원 직후에 부른다.</summary>
        public void Bind(Vector3Int cell) => Cell = cell;

        /// <summary>세이브 복원 전용 — 누계를 그대로 되돌린다.</summary>
        public void Restore(int soldCount, int revenue)
        {
            SoldCount = Mathf.Max(0, soldCount);
            Revenue = Mathf.Max(0, revenue);
        }

        /// <summary>실제로 하나 팔렸다. MachineYard.TrySell 이 가격을 확인한 뒤에만 부른다.</summary>
        public void RecordSale(int price)
        {
            SoldCount++;
            Revenue += price;
        }

        public bool InRange(Vector3 point)
        {
            Vector3 d = transform.position - point;
            d.y = 0f;
            return d.magnitude <= interactRange;
        }

        public static readonly Vector3 BodySize = new Vector3(0.8f, 1.1f, 0.8f);

        /// <summary>
        /// 눈에 보이는 몸통. 상자보다 키가 커서(1.1m) 자동 기계라는 게 멀리서도 읽힌다.
        /// 콜라이더는 지운다 — 상자와 같은 이유(레이캐스트·좁은 통로 끼임).
        /// </summary>
        public void BuildBody(Material material)
        {
            if (transform.Find("Body") != null) return;

            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "Body";
            var collider = body.GetComponent<Collider>();
            if (collider != null)
            {
                collider.enabled = false;
                if (Application.isPlaying) Destroy(collider);
                else DestroyImmediate(collider);
            }

            body.transform.SetParent(transform, false);
            body.transform.localScale = BodySize;
            body.transform.localPosition = new Vector3(0f, BodySize.y * 0.5f, 0f);
            if (material != null) body.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        public override string ToString() => $"판매기 {Cell} — 누적 {SoldCount}개 / {Revenue:N0}원";
    }
}
