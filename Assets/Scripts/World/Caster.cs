using ProjectMine.Items;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 2d-2 주조기. 용광로와 면으로 맞닿아 녹은 금속을 받아 주괴로 만든다.
    ///
    /// **어느 용광로에 붙었는지는 저장하지 않는다.** 매 MachineYard.Step 마다 인접 칸에서 다시 찾는다
    /// (<see cref="SetLinkedFurnaces"/> — Extractor 의 배출구가 매 프레임 다시 계산되는 것과 같은 방식).
    /// 세이브를 왕복해도 지형(용광로 배치)만 같으면 연결이 저절로 복원되고, 레버·하역장의
    /// RefreshWiring 과 달리 "저장된 링크가 끊겼다" 는 상태 자체가 없다.
    /// </summary>
    public class Caster : MonoBehaviour
    {
        public Vector3Int Cell { get; private set; }

        /// <summary>완성된 주괴 버퍼. 추출기 버퍼와 같은 자리(1칸 x 스택 100).</summary>
        public Inventory OutputBuffer { get; } = new Inventory(1);

        readonly Furnace[] linked = new Furnace[4];
        int linkedCount;
        int pullCursor;

        double runSeconds;
        long emitted;
        const double Epsilon = 1e-9;

        public void Bind(Vector3Int cell) => Cell = cell;

        public void Restore(ItemType outputType, int outputCount)
        {
            if (outputType != ItemType.None && outputCount > 0) OutputBuffer.Restore(new[] { (int)outputType }, new[] { outputCount });
            runSeconds = 0d;
            emitted = 0L;
        }

        /// <summary>MachineYard 가 매 Step 마다 인접 용광로 목록을 다시 넣어준다.</summary>
        public void SetLinkedFurnaces(Furnace[] furnaces, int count)
        {
            linkedCount = Mathf.Min(count, linked.Length);
            for (int i = 0; i < linkedCount; i++) linked[i] = furnaces[i];
            if (pullCursor >= linkedCount) pullCursor = 0;
        }

        public int LinkedCount => linkedCount;
        public Furnace LinkedAt(int i) => i >= 0 && i < linkedCount ? linked[i] : null;

        public bool IsOutputFull => OutputBuffer.TotalCount() >= FurnaceSpec.OutputCapacity;

        /// <summary>다음에 만들 주괴의 금속. 버퍼에 이미 주괴가 있으면 그 금속, 비었으면 미정(아무 용광로나 된다).</summary>
        public MetalKind? TargetMetal
        {
            get
            {
                var slot = OutputBuffer.GetSlot(0);
                return slot.HasItem ? FurnaceSpec.MetalOfIngot(slot.Type) : (MetalKind?)null;
            }
        }

        /// <summary>
        /// Extractor.Tick 과 같은 시간-누적 방식. **받을 금속이 없으면 가동 시간을 쌓지 않는다** —
        /// 안 그러면 용광로가 나중에 다시 돌 때 그동안 쌓인 시간만큼 몰아서 튀어나온다.
        /// </summary>
        public void Tick(float dt)
        {
            if (dt <= 0f || linkedCount <= 0) return;
            if (IsOutputFull) return;
            if (!HasPullable()) return;

            runSeconds += dt;
            long target = (long)(runSeconds * FurnaceSpec.CastRate + Epsilon);
            while (emitted < target)
            {
                if (IsOutputFull) break;
                if (!TryPullOneMolten(out var metal)) break;
                if (OutputBuffer.Add(FurnaceSpec.IngotOf(metal), 1) != 1) break;   // 방어용 — IsOutputFull 을 통과했으니 정상 경로에서는 안 온다
                emitted++;
            }
        }

        bool HasPullable()
        {
            var want = TargetMetal;
            for (int i = 0; i < linkedCount; i++)
            {
                var f = linked[i];
                if (f == null || !f.LockedMetal.HasValue || f.MoltenAmount <= 0) continue;
                if (want.HasValue && f.LockedMetal.Value != want.Value) continue;
                return true;
            }
            return false;
        }

        /// <summary>인접 용광로 중 하나에서 녹은 금속 1을 당긴다. 커서를 돌려 여러 용광로가 붙어도 고르게 쓴다.</summary>
        bool TryPullOneMolten(out MetalKind metal)
        {
            metal = default;
            var want = TargetMetal;
            for (int k = 0; k < linkedCount; k++)
            {
                int idx = (pullCursor + k) % linkedCount;
                var f = linked[idx];
                if (f == null || !f.LockedMetal.HasValue) continue;
                if (want.HasValue && f.LockedMetal.Value != want.Value) continue;
                if (!f.TryTakeMolten(f.LockedMetal.Value)) continue;
                metal = f.LockedMetal.Value;
                pullCursor = (idx + 1) % linkedCount;
                return true;
            }
            return false;
        }

        // --- 배출구 (Extractor.DrainToConveyor 와 같은 방식 — 인접 벨트로 번갈아 내보낸다) ---

        readonly Vector3Int[] outlets = new Vector3Int[ConveyorNetwork.MaxOutlets];
        int outletCount;
        public int OutletCount => outletCount;
        public Vector3Int OutletAt(int k) => k >= 0 && k < outletCount ? outlets[k] : Vector3Int.zero;
        public int OutletCursor { get; set; }

        public void SetOutlets(Vector3Int[] directions, int n)
        {
            if (directions == null) n = 0;
            if (n > outlets.Length) n = outlets.Length;
            outletCount = n;
            for (int k = 0; k < n; k++) outlets[k] = directions[k];
        }

        public static readonly Vector3 BodySize = new Vector3(0.85f, 0.9f, 0.85f);
        static readonly Vector3 IndicatorSize = new Vector3(0.22f, 0.12f, 0.22f);

        MeshRenderer indicatorRenderer;

        /// <summary>몸통 + 연결 표식(용광로에 붙었으면 초록, 아니면 회색). 새 에셋 없이 프리미티브만 쓴다.</summary>
        public void BuildBody(Material bodyMaterial)
        {
            if (transform.Find("Body") != null) return;

            var body = MakePrimitive("Body", bodyMaterial);
            body.transform.localScale = BodySize;
            body.transform.localPosition = new Vector3(0f, BodySize.y * 0.5f, 0f);

            var indicator = MakePrimitive("Link", bodyMaterial);
            indicator.transform.localScale = IndicatorSize;
            indicator.transform.localPosition = new Vector3(0f, BodySize.y + IndicatorSize.y * 0.5f, 0f);
            indicatorRenderer = indicator.GetComponent<MeshRenderer>();
        }

        public void SetLinkColor(Material material)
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

        public override string ToString() =>
            $"주조기 {Cell} — 용광로 {linkedCount}대 연결, 버퍼 {OutputBuffer.TotalCount()}/{FurnaceSpec.OutputCapacity}";
    }
}
