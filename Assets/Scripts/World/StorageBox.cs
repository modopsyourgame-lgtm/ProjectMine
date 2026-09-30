using ProjectMine.Items;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 저장고 설치물 — 상자(2a) / 금고 / 컨테이너(2e-2). 티어(<see cref="Tier"/>)만 다르고 하는 일은 같다.
    /// 상자 20칸, 금고 60칸, 컨테이너 100칸 (스택 100). 지상·광산 어디에나 놓을 수 있다.
    ///
    /// 움직이지 않으므로 수레와 달리 CharacterController 가 없다.
    /// 놓인 자리에 가만히 있고, 상호작용은 거리 판정으로만 한다.
    /// 상점 근처에 있으면 판매 대상에 들어가는 규칙도 수레와 같다.
    /// </summary>
    public class StorageBox : MonoBehaviour
    {
        /// <summary>
        /// 이 저장고의 인벤. Bind 가 티어를 정하면 그 칸 수로 다시 만든다 — AddComponent 는 Awake 를 먼저 돌리므로
        /// 티어를 알기 전에 기본(상자 20칸)으로 하나 만들어 두고, MachineYard 가 설치·복원 직후 Bind 로 바로잡는다.
        /// </summary>
        public Inventory Inventory { get; private set; } = new Inventory(StorageSpec.BoxSlots);

        public StorageTier Tier { get; private set; } = StorageTier.Box;

        public string DisplayName => StorageSpec.DisplayName(Tier);

        /// <summary>
        /// 놓인 칸. 2b 에서 벨트가 "출력 칸에 상자가 있는가" 를 물으려면 상자도 칸에 정렬돼야 한다.
        /// 임의 Vector3 였을 때는 몸통이 눈에 보이는 칸과 floor 결과가 어긋나
        /// 아이템이 마지막 벨트에서 영원히 정체했다.
        /// </summary>
        public Vector3Int Cell { get; private set; }

        /// <summary>MachineYard 가 설치·복원 직후에 부른다 (AddComponent 는 Awake 를 먼저 돌린다).</summary>
        public void Bind(Vector3Int cell, StorageTier tier = StorageTier.Box)
        {
            Cell = cell;
            if (tier != Tier || Inventory.SlotCount != StorageSpec.SlotCount(tier))
            {
                Tier = tier;
                Inventory = new Inventory(StorageSpec.SlotCount(tier));
            }
        }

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
        ///
        /// 티어마다 크기(<see cref="StorageSpec.BodySize"/>)와 재질이 다르고, 금고·컨테이너는 어두운 띠를
        /// 두른다(accent) — 색·크기·띠 세 가지로 한눈에 갈리게 했다. 전부 프리미티브 큐브다(새 에셋 없음).
        /// </summary>
        public void BuildBody(Material material, Material accent = null)
        {
            if (transform.Find("Body") != null) return;

            Vector3 size = StorageSpec.BodySize(Tier);
            AddCube("Body", size, new Vector3(0f, size.y * 0.5f, 0f), material);

            if (accent == null) return;

            switch (Tier)
            {
                case StorageTier.Vault:
                    // 금속 금고 — 가운데를 두르는 띠 하나 + 정면 손잡이 판(어느 쪽이 정면인지는 설치할 때의 시선).
                    // 부품은 전부 한 칸(±0.5) 안에 든다 — 손잡이 앞면이 0.485, 띠가 ±0.465.
                    AddCube("Band", new Vector3(size.x + 0.03f, 0.10f, size.z + 0.03f),
                            new Vector3(0f, size.y * 0.5f, 0f), accent);
                    AddCube("Handle", new Vector3(0.22f, 0.22f, 0.06f),
                            new Vector3(0f, size.y * 0.5f, size.z * 0.5f + 0.005f), accent);
                    break;

                case StorageTier.Container:
                    // 화물 컨테이너 — 위·아래 테두리 띠 + 정면 문 틈새(세로 줄 하나).
                    AddCube("BandTop", new Vector3(size.x + 0.03f, 0.08f, size.z + 0.03f),
                            new Vector3(0f, size.y - 0.04f, 0f), accent);
                    AddCube("BandBottom", new Vector3(size.x + 0.03f, 0.08f, size.z + 0.03f),
                            new Vector3(0f, 0.04f, 0f), accent);
                    AddCube("Door", new Vector3(0.05f, size.y - 0.20f, 0.03f),
                            new Vector3(0f, size.y * 0.5f, size.z * 0.5f), accent);   // 앞면 0.495 — 한 칸 안
                    break;
            }
        }

        GameObject AddCube(string name, Vector3 size, Vector3 localPosition, Material material)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            var collider = cube.GetComponent<Collider>();
            if (collider != null)
            {
                collider.enabled = false;   // Destroy 는 프레임 끝까지 미뤄진다 — 그 사이 수레·레이가 걸리지 않게 바로 끈다
                if (Application.isPlaying) Destroy(collider);
                else DestroyImmediate(collider);   // 에디터 배치모드 스크린샷도 이걸 부른다
            }

            cube.transform.SetParent(transform, false);
            cube.transform.localScale = size;
            cube.transform.localPosition = localPosition;
            if (material != null) cube.GetComponent<MeshRenderer>().sharedMaterial = material;
            return cube;
        }

        public override string ToString() =>
            $"{DisplayName} {Inventory.TotalCount()}/{Inventory.Capacity}개 " +
            $"({Inventory.UsedSlots()}/{Inventory.SlotCount}칸)";
    }
}
