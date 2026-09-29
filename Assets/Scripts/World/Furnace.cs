using ProjectMine.Items;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 2d-2 용광로. 컨베이어가 밀어넣는 광석 한 종류만 받아 녹인다.
    ///
    /// **잠금은 새 코드가 아니라 Inventory 의 기존 규칙에서 나온다.** 광석 버퍼는 정확히 1칸이라
    /// (Extractor.Inventory 와 같은 자리) 이미 다른 종류가 든 칸에 <see cref="Items.Inventory.Add"/> 를
    /// 부르면 그 자체로 거부된다 — 첫 광종으로 잠기고 다른 광종을 거부하는 동작에 별도 필드가 필요 없다.
    /// **사금과 광석은 서로 다른 리터럴 종류라 버퍼 안에서 섞이지 않는다** — 사금이 든 용광로는 금광석을
    /// 거부하고(반대도 마찬가지), 둘 다 "금" 이라는 금속으로 녹는다는 점만 같다. 버퍼가 완전히 비고
    /// 녹은 금속도 다 빠져나가야 비로소 잠금이 풀려 다른 광종을 받는다.
    ///
    /// **녹은 금속은 아이템이 아니다.** Inventory 슬롯이 아니라 그냥 정수(MoltenAmount)로 센다 —
    /// 컨베이어·수레·인벤으로 옮길 방법이 없다는 SPEC 16장 전제를 코드로 그대로 반영한다.
    /// 인접한 주조기·조합기(Caster/Combiner)만 <see cref="TryTakeMolten"/> 으로 꺼내 간다.
    /// </summary>
    public class Furnace : MonoBehaviour
    {
        public Vector3Int Cell { get; private set; }

        /// <summary>투입된 광석. 추출기와 같은 자리(1칸 x 스택 100) — 슬롯 하나가 잠금을 자동으로 만든다.</summary>
        public Inventory OreBuffer { get; } = new Inventory(1);

        /// <summary>지금 잠긴 금속. 비어 있으면 null(아직 아무것도 안 들어왔거나, 다 녹여서 완전히 비었다).</summary>
        public MetalKind? LockedMetal { get; private set; }

        /// <summary>녹은 금속 저장량.</summary>
        public int MoltenAmount { get; private set; }

        double runSeconds;
        long emitted;
        const double Epsilon = 1e-9;

        public void Bind(Vector3Int cell) => Cell = cell;

        /// <summary>세이브 복원 전용.</summary>
        public void Restore(ItemType oreType, int oreCount, int moltenAmount, int lockedMetal)
        {
            if (oreType != ItemType.None && oreCount > 0) OreBuffer.Restore(new[] { (int)oreType }, new[] { oreCount });
            MoltenAmount = Mathf.Max(0, moltenAmount);
            LockedMetal = lockedMetal < 0 ? (MetalKind?)null : (MetalKind)lockedMetal;
            runSeconds = 0d;
            emitted = 0L;
        }

        public bool IsMoltenFull => MoltenAmount >= FurnaceSpec.MoltenCapacity;

        /// <summary>
        /// 컨베이어가 이 칸으로 아이템 하나를 밀어넣는다. 광석/사금이 아니면 거부. 이미 다른 종류가
        /// 잠겨 있으면(버퍼가 그 종류로 차 있으면) Inventory.Add 자체가 거부한다.
        /// </summary>
        public bool TryAcceptOre(ItemType oreType)
        {
            var metal = FurnaceSpec.MetalOf(oreType);
            if (metal == null) return false;
            // 잠긴 금속과 다르면 거부한다 — **버퍼가 마침 비어 있어도** 그렇다. 슬롯이 하나뿐이라는 것만으로는
            // 이걸 못 막는다: 첫 광석이 다 녹아 버퍼가 잠깐 비면(아직 녹은 금속은 남아 있는데도) 빈 슬롯은
            // 아무 종류나 받아 주므로, 이 검사가 없으면 그 틈에 다른 금속이 끼어들어 잠금이 뚫린다.
            if (LockedMetal.HasValue && LockedMetal.Value != metal.Value) return false;
            if (OreBuffer.Add(oreType, 1) != 1) return false;
            if (!LockedMetal.HasValue) LockedMetal = metal.Value;
            return true;
        }

        /// <summary>
        /// 시간을 가동 시간으로 쌓아 정수 개수를 뽑는다(Extractor.Tick 과 같은 방식 — 프레임마다
        /// rate*dt 를 더하면 float 오차가 누적된다). 받을 광석이 없거나 녹은 금속 버퍼가 가득 차면
        /// 가동 시간 자체를 쌓지 않는다 — 나중에 뚫려도 몰아서 튀어나오지 않는다.
        /// </summary>
        public void Tick(float dt)
        {
            if (dt <= 0f || !LockedMetal.HasValue) return;

            var slot = OreBuffer.GetSlot(0);
            if (slot.Count <= 0)
            {
                // 광석도 녹은 금속도 다 빠졌으면 잠금을 푼다 — 다음 광종을 새로 받을 수 있다.
                if (MoltenAmount <= 0) LockedMetal = null;
                return;
            }
            if (IsMoltenFull) return;

            runSeconds += dt;
            long target = (long)(runSeconds * FurnaceSpec.MeltRate + Epsilon);
            while (emitted < target)
            {
                slot = OreBuffer.GetSlot(0);
                if (slot.Count <= 0 || IsMoltenFull) break;
                OreBuffer.Remove(slot.Type, 1);
                MoltenAmount++;
                emitted++;
            }
        }

        /// <summary>
        /// 인접 주조기·조합기가 녹은 금속 1을 당겨 간다. 금속이 안 맞거나 없으면 거부.
        /// **여기서 잠금을 풀지 않는다** — Tick() 이 다음 프레임에 "광석도 녹은 금속도 없다" 를 보고
        /// 푼다. 여기서 곧바로 풀면 이 호출 직후 <see cref="LockedMetal"/> 을 다시 읽는 호출부
        /// (Caster.TryPullOneMolten 등)가 null 이 된 값을 만나 터진다 — 실제로 그렇게 터졌었다.
        /// </summary>
        public bool TryTakeMolten(MetalKind metal)
        {
            if (!LockedMetal.HasValue || LockedMetal.Value != metal || MoltenAmount <= 0) return false;
            MoltenAmount--;
            return true;
        }

        /// <summary>다음 1단위까지의 진행도 0~1. E 상태 창용.</summary>
        public float Progress01
        {
            get
            {
                if (!LockedMetal.HasValue) return 0f;
                if (OreBuffer.GetSlot(0).Count <= 0) return MoltenAmount > 0 ? 1f : 0f;
                double produced = runSeconds * FurnaceSpec.MeltRate;
                return Mathf.Clamp01((float)(produced - System.Math.Floor(produced)));
            }
        }

        public static readonly Vector3 BodySize = new Vector3(0.9f, 1.0f, 0.9f);
        static readonly Vector3 IndicatorSize = new Vector3(0.26f, 0.14f, 0.26f);

        MeshRenderer indicatorRenderer;

        /// <summary>
        /// 몸통(중립색) + 위에 얹힌 작은 표식(지금 녹이는 금속 색, 비었으면 중립). 새 에셋 없이 프리미티브만
        /// 쓴다(SPEC 16장). 표식 색은 <see cref="SetIndicatorMaterial"/> 로 매 프레임 바꾼다 — 정밀 컨베이어의
        /// 지정 광종 표식(2d-1)과 같은 발상이다.
        /// </summary>
        public void BuildBody(Material bodyMaterial)
        {
            if (transform.Find("Body") != null) return;

            var body = MakePrimitive("Body", bodyMaterial);
            body.transform.localScale = BodySize;
            body.transform.localPosition = new Vector3(0f, BodySize.y * 0.5f, 0f);

            var indicator = MakePrimitive("Metal", bodyMaterial);
            indicator.transform.localScale = IndicatorSize;
            indicator.transform.localPosition = new Vector3(0f, BodySize.y + IndicatorSize.y * 0.5f, 0f);
            indicatorRenderer = indicator.GetComponent<MeshRenderer>();
        }

        public void SetIndicatorMaterial(Material material)
        {
            if (indicatorRenderer != null && material != null) indicatorRenderer.sharedMaterial = material;
        }

        GameObject MakePrimitive(string name, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                col.enabled = false;
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }
            go.transform.SetParent(transform, false);
            if (material != null) go.GetComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        public override string ToString()
        {
            string metal = LockedMetal.HasValue ? FurnaceSpec.DisplayName(LockedMetal.Value) : "비어 있음";
            return $"용광로 {Cell} — {metal}, 광석 {OreBuffer.TotalCount()}/{FurnaceSpec.OreCapacity}, " +
                   $"녹은 금속 {MoltenAmount}/{FurnaceSpec.MoltenCapacity}";
        }
    }
}
