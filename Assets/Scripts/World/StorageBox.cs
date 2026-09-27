using ProjectMine.Items;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 2a 상자. 20칸(스택 100 = 2,000개). 지상·광산 어디에나 놓을 수 있다.
    ///
    /// 움직이지 않으므로 수레와 달리 CharacterController 가 없다.
    /// 놓인 자리에 가만히 있고, 상호작용은 거리 판정으로만 한다.
    /// 상점 근처에 있으면 판매 대상에 들어가는 규칙도 수레와 같다.
    /// </summary>
    public class StorageBox : MonoBehaviour
    {
        /// <summary>수레와 같은 20칸.</summary>
        public Inventory Inventory { get; } = new Inventory(Inventory.MinecartSlotCount);

        /// <summary>
        /// 놓인 칸. 2b 에서 벨트가 "출력 칸에 상자가 있는가" 를 물으려면 상자도 칸에 정렬돼야 한다.
        /// 임의 Vector3 였을 때는 몸통이 눈에 보이는 칸과 floor 결과가 어긋나
        /// 아이템이 마지막 벨트에서 영원히 정체했다.
        /// </summary>
        public Vector3Int Cell { get; private set; }

        /// <summary>MachineYard 가 설치·복원 직후에 부른다 (AddComponent 는 Awake 를 먼저 돌린다).</summary>
        public void Bind(Vector3Int cell) => Cell = cell;

        [Tooltip("이 거리 안에서 E 를 누르면 상자가 열린다.")]
        public float interactRange = 3f;

        public bool InRange(Vector3 point)
        {
            Vector3 d = transform.position - point;
            d.y = 0f;
            return d.magnitude <= interactRange;
        }

        /// <summary>
        /// 눈에 보이는 몸통. 콜라이더는 지운다 — 상자는 밟고 올라서는 물건이 아니고,
        /// 콜라이더가 있으면 좁은 통로에서 플레이어가 끼는 원인이 된다.
        /// </summary>
        public void BuildBody(Material material)
        {
            if (transform.Find("Body") != null) return;

            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "Body";
            var collider = body.GetComponent<Collider>();
            if (collider != null)
            {
                collider.enabled = false;   // Destroy 는 프레임 끝까지 미뤄진다 — 그 사이 수레·레이가 걸리지 않게 바로 끈다
                if (Application.isPlaying) Destroy(collider);
                else DestroyImmediate(collider);   // 에디터 배치모드 스크린샷도 이걸 부른다
            }

            body.transform.SetParent(transform, false);
            body.transform.localScale = new Vector3(0.8f, 0.6f, 0.8f);
            body.transform.localPosition = new Vector3(0f, 0.3f, 0f);
            if (material != null) body.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        public override string ToString() =>
            $"상자 {Inventory.TotalCount()}/{Inventory.Capacity}개 " +
            $"({Inventory.UsedSlots()}/{Inventory.SlotCount}칸)";
    }
}
