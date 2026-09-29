using ProjectMine.Items;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 2d-2 조합기. 서로 다른 금속을 녹이는 용광로 **두 대**와 맞닿아야 합금을 만든다.
    /// 한쪽 금속만 있거나(용광로 1대, 또는 여럿이어도 전부 같은 금속) 세 종류 이상이 섞여 있으면
    /// "연결 안 됨" 이다 — 조합기는 항상 정확히 하나의 레시피만 돌리므로, 셋 중 둘을 임의로
    /// 골라 쓰면 플레이어가 예측할 수 없다(<see cref="TryGetActiveMetals"/>).
    /// </summary>
    public class Combiner : MonoBehaviour
    {
        public Vector3Int Cell { get; private set; }

        /// <summary>완성된 합금 버퍼. 주조기와 같은 자리(1칸 x 스택 100).</summary>
        public Inventory OutputBuffer { get; } = new Inventory(1);

        readonly Furnace[] linked = new Furnace[4];
        int linkedCount;
        int pullCursorA, pullCursorB;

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

        public void SetLinkedFurnaces(Furnace[] furnaces, int count)
        {
            linkedCount = Mathf.Min(count, linked.Length);
            for (int i = 0; i < linkedCount; i++) linked[i] = furnaces[i];
        }

        public int LinkedCount => linkedCount;
        public Furnace LinkedAt(int i) => i >= 0 && i < linkedCount ? linked[i] : null;

        /// <summary>
        /// 지금 조합에 쓸 두 금속. 인접 용광로가 잠근 금속 중 **서로 다른 것이 정확히 둘**일 때만 true —
        /// 0종(용광로 없음)·1종(전부 같은 금속)·3종(셋 다 섞임)은 전부 "연결 안 됨" 이다.
        /// </summary>
        public bool TryGetActiveMetals(out MetalKind a, out MetalKind b)
        {
            a = default; b = default;
            bool[] seen = new bool[3];
            int found = 0;
            for (int i = 0; i < linkedCount; i++)
            {
                var f = linked[i];
                if (f == null || !f.LockedMetal.HasValue) continue;
                int idx = (int)f.LockedMetal.Value;
                if (seen[idx]) continue;
                seen[idx] = true;
                found++;
            }
            if (found != 2) return false;

            int assigned = 0;
            for (int k = 0; k < 3 && assigned < 2; k++)
            {
                if (!seen[k]) continue;
                if (assigned == 0) a = (MetalKind)k; else b = (MetalKind)k;
                assigned++;
            }
            return true;
        }

        public bool IsOutputFull => OutputBuffer.TotalCount() >= FurnaceSpec.OutputCapacity;

        public void Tick(float dt)
        {
            if (dt <= 0f || linkedCount <= 0) return;
            if (IsOutputFull) return;
            if (!TryGetActiveMetals(out var a, out var b)) return;
            if (!HasMolten(a) || !HasMolten(b)) return;

            runSeconds += dt;
            long target = (long)(runSeconds * FurnaceSpec.CombineRate + Epsilon);
            while (emitted < target)
            {
                if (IsOutputFull) break;
                if (!TryPullPair(a, b)) break;
                var alloy = FurnaceSpec.AlloyOf(a, b);
                if (alloy == ItemType.None) break;
                if (OutputBuffer.Add(alloy, 1) != 1) break;   // 방어용 — IsOutputFull 을 통과했으니 정상 경로에서는 안 온다
                emitted++;
            }
        }

        bool HasMolten(MetalKind m)
        {
            for (int i = 0; i < linkedCount; i++)
                if (linked[i] != null && linked[i].LockedMetal == m && linked[i].MoltenAmount > 0) return true;
            return false;
        }

        /// <summary>두 금속을 각 1씩 당긴다. 서로 다른 용광로에서 오므로 둘 다 성공하거나(같은 프레임 안에서는) 둘 다 실패한다.</summary>
        bool TryPullPair(MetalKind a, MetalKind b)
        {
            var fa = FindWithMolten(a, ref pullCursorA);
            if (fa == null) return false;
            var fb = FindWithMolten(b, ref pullCursorB);
            if (fb == null) return false;
            if (!fa.TryTakeMolten(a)) return false;
            if (!fb.TryTakeMolten(b)) return false;   // 단일 스레드라 실전에서는 안 오지만, 방어적으로 남긴다
            return true;
        }

        Furnace FindWithMolten(MetalKind m, ref int cursor)
        {
            for (int k = 0; k < linkedCount; k++)
            {
                int idx = (cursor + k) % linkedCount;
                var f = linked[idx];
                if (f != null && f.LockedMetal == m && f.MoltenAmount > 0) { cursor = (idx + 1) % linkedCount; return f; }
            }
            return null;
        }

        // --- 배출구 (Caster 와 같은 방식) ---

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

        public static readonly Vector3 BodySize = new Vector3(0.9f, 0.9f, 0.9f);
        static readonly Vector3 IndicatorSize = new Vector3(0.22f, 0.12f, 0.22f);

        MeshRenderer indicatorRenderer;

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
            $"조합기 {Cell} — 용광로 {linkedCount}대 연결, 버퍼 {OutputBuffer.TotalCount()}/{FurnaceSpec.OutputCapacity}";
    }
}
