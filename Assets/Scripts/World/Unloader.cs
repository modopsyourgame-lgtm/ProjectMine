using ProjectMine.Items;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 2e-2 후속 — 언로더. **붙어 있는 저장고(상자·금고·컨테이너)에서 아이템을 꺼내 앞쪽 컨베이어로 내보낸다** (SPEC 19장).
    /// 저장고 자체는 어느 쪽으로도 내보내지 않는다 — 벨트로 나가는 길은 이 설치물 하나뿐이다.
    ///
    /// 이 컴포넌트는 **자리·방향·지정 종류·진행 상태**만 쥔다. 실제로 꺼내는 일은 MachineYard.StepUnloaders 가 한다
    /// (Dock·Extractor 와 같은 자리 — 벨트가 움직이기 전에, 수명을 쥔 쪽이 진행도 쥔다).
    /// **인벤(버퍼)이 없다** — 꺼낸 것은 그 자리에서 벨트로 나가거나, 아예 꺼내지 않는다. 그래서 출구가 막혀도
    /// 아이템이 언로더 안에 쌓이거나 사라질 수 없다(막히면 저장고에 그대로 남는다).
    ///
    /// 방향(<see cref="Facing"/>)은 **내보내는 쪽**이다 — 컨베이어와 같은 규약이라 바라보는 쪽이 곧 물건이 가는 쪽이다.
    /// 저장고를 꺼내는 쪽은 방향이 아니라 **붙은 곳**이다(앞을 뺀 세 방향). 자세한 규칙은 SPEC 19장.
    /// </summary>
    public class Unloader : MonoBehaviour
    {
        /// <summary>
        /// 초당 꺼내는 개수 = 벨트 처리량(<see cref="ConveyorSpec.ItemsPerSecond"/>, 2/s). **그보다 빠를 이유가 없다** —
        /// 출구는 늘 벨트 한 칸이고 벨트는 칸당 1개·초당 2개가 한계라, 더 빨리 꺼내도 못 실어 간다. 그렇다고 느릴 이유도
        /// 없어서(느리면 벨트를 채우지 못해 언로더가 병목이 된다) 같은 값으로 묶었다 — 벨트 속도를 바꾸면 이 값도 따라간다.
        /// 나중에 밸런스로 낮추고 싶으면 여기만 고친다(2b 는 "벨트는 병목이 되지 않는다" 였고, 언로더는 그 위에서 벨트를 꽉
        /// 채우는 쪽이다).
        /// </summary>
        public const float ItemsPerSecond = ConveyorSpec.ItemsPerSecond;

        public Vector3Int Cell { get; private set; }

        /// <summary>내보내는 쪽. 설치할 때 정해지고 저장된다.</summary>
        public Facing Facing { get; private set; }

        /// <summary>
        /// 지정한 종류. None 이면 미지정 — 아무 종류나 꺼낸다(벨트를 탈 수 있는 것 중 <see cref="ItemDatabase.FilterableItems"/>
        /// 순서로 첫 번째). 지정하면 그 종류만 꺼낸다. 용광로가 한 번에 한 종류의 금속만 받기 때문에 필요한 기능이다(SPEC 16·19장).
        /// </summary>
        public ItemType Filter { get; private set; }

        /// <summary>처리 크레딧. 1 이 쌓일 때마다 한 개 꺼낸다. 막혀 있으면 1 에서 멈춘다 — 풀릴 때 한꺼번에 몰아 꺼내지 않게(Dock 과 같다).</summary>
        public float Credit;

        /// <summary>진단 누계: 지금까지 꺼낸 개수.</summary>
        public int Moved;

        /// <summary>붙은 저장고가 여럿일 때 다음에 볼 저장고 번호(라운드로빈). 저장하지 않는다.</summary>
        public int SourceCursor;

        public string DisplayName => "언로더";

        /// <summary>지금 표시 중인 연결관 마스크(비트 k = 절대 방향 k 에 저장고가 붙었다). 테스트가 본다.</summary>
        public int IntakeMask { get; private set; }

        public void Bind(Vector3Int cell, Facing facing)
        {
            Cell = cell;
            Facing = facing;
        }

        /// <summary>
        /// 지정 종류를 바꾼다. 벨트를 탈 수 없는 것(설치물·곡괭이 등)은 거부하고 false — 깨진 세이브·잘못된 호출이
        /// 엉뚱한 값을 넣어도 "아무것도 안 꺼내는 언로더" 가 되지 않게 여기서 막는다.
        /// </summary>
        public bool SetFilter(ItemType item)
        {
            if (item != ItemType.None && !ItemDatabase.IsFilterable(item)) return false;
            Filter = item;
            return true;
        }

        // ── 몸통 ──

        readonly Transform[] intakes = new Transform[4];
        Transform marker;
        MeshRenderer markerRenderer;

        /// <summary>
        /// 몸통을 만든다. 부품 위치는 전부 <see cref="UnloaderShape"/> 가 정한다 — 고스트와 같은 표다. 콜라이더는 지운다
        /// (상자·판매기와 같은 이유: 레이캐스트와 좁은 통로 끼임). 저장고 쪽 묶음(연결관 + 입력 화살촉)은 앞을 뺀 세 방향에 처음부터
        /// 만들어 두고 꺼 둔다 — 저장고가 붙는 쪽만 <see cref="SetIntakeMask"/> 가 켠다.
        /// </summary>
        public void BuildBody(Material body, Material dark, Material light)
        {
            if (transform.Find("Body") != null) return;

            Attach("Body", UnloaderShape.Body(), body);
            Attach("Nozzle", UnloaderShape.Nozzle(Facing), dark);
            Attach("ArrowShaft", UnloaderShape.ArrowShaft(Facing), dark);
            Attach("ArrowLeft", UnloaderShape.ArrowHead(Facing, -1), dark);
            Attach("ArrowRight", UnloaderShape.ArrowHead(Facing, +1), dark);

            // 저장고 쪽마다 묶음 하나(연결관 + 윗면 입력 화살촉 둘) — 묶음째 켜고 끈다. 위치는 전부 언로더 기준이라 묶음은 원점에 둔다.
            for (int k = 0; k < 4; k++)
            {
                var side = (Facing)k;
                if (side == Facing) continue;   // 앞은 출구 — 연결관도 입력 화살촉도 없다
                var group = new GameObject($"Intake_{side}");
                group.transform.SetParent(transform, false);
                Attach("Pipe", UnloaderShape.Intake(side), light, group.transform);
                Attach("ArrowLeft", UnloaderShape.InArrowHead(side, -1), light, group.transform);
                Attach("ArrowRight", UnloaderShape.InArrowHead(side, +1), light, group.transform);
                group.SetActive(false);
                intakes[k] = group.transform;
            }

            var m = Attach("Marker", UnloaderShape.Marker(Facing), null);
            m.SetActive(false);
            marker = m.transform;
            markerRenderer = m.GetComponent<MeshRenderer>();
        }

        GameObject Attach(string name, UnloaderShape.Part part, Material material, Transform parent = null)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            var collider = go.GetComponent<Collider>();
            if (collider != null)
            {
                collider.enabled = false;   // Destroy 는 프레임 끝까지 미뤄진다 — 그 사이 레이가 걸리지 않게 바로 끈다
                if (Application.isPlaying) Destroy(collider);
                else DestroyImmediate(collider);
            }
            go.transform.SetParent(parent != null ? parent : transform, false);
            go.transform.localPosition = part.Position;
            go.transform.localRotation = part.Rotation;
            go.transform.localScale = part.Scale;
            if (material != null) go.GetComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        /// <summary>
        /// 저장고가 붙은 쪽의 연결관만 켠다. MachineYard 가 매 Step 실제 이웃에서 다시 계산해 넘긴다 — 저장하지 않는다
        /// (주조기·조합기의 연결 표식과 같은 방식). 같은 값이면 아무것도 안 한다.
        /// </summary>
        public void SetIntakeMask(int mask)
        {
            mask &= ~(1 << (int)Facing);   // 앞은 늘 뺀다
            if (mask == IntakeMask && built) return;
            IntakeMask = mask;
            built = true;
            for (int k = 0; k < 4; k++)
                if (intakes[k] != null) intakes[k].gameObject.SetActive((mask & (1 << k)) != 0);
        }

        bool built;

        /// <summary>지정 종류 표식. 재질이 null 이면 지정이 없다는 뜻이라 감춘다.</summary>
        public void SetMarker(Material material)
        {
            if (marker == null) return;
            marker.gameObject.SetActive(material != null);
            if (material != null && markerRenderer != null) markerRenderer.sharedMaterial = material;
        }

        /// <summary>테스트가 부품을 찾는다 — 연결관이 켜져 있는가.</summary>
        public bool IntakeVisible(Facing side)
        {
            var t = intakes[(int)side];
            return t != null && t.gameObject.activeSelf;
        }

        public bool MarkerVisible => marker != null && marker.gameObject.activeSelf;

        public override string ToString() =>
            $"언로더 {Cell} → {Facing.DisplayName()}쪽, 지정 {(Filter == ItemType.None ? "없음" : ItemDatabase.DisplayName(Filter))}, 꺼냄 {Moved}";
    }
}
