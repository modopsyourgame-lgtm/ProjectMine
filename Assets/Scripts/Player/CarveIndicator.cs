using System.Collections.Generic;
using UnityEngine;

namespace ProjectMine.Player
{
    /// <summary>
    /// 조준한 점에서 **깎일 구의 범위** 를 보여 준다 (옛 블록 12모서리 테두리를 대체). 굴착 중이 아니어도 조준만 하면 항상 보인다.
    ///
    /// 모양: 구의 큰 고리 3개. 하나는 표면 위에 누운 원(깎일 자국의 둘레 — 가장 중요한 단서)이고 나머지 둘은 표면 법선을
    /// 품은 수직 고리라 표면 밖으로 솟은 반쪽이 구의 높이를 보여 준다. 지형 속에 묻힌 쪽은 깊이 검사로 가려진다.
    ///
    /// 색의 의미는 옛 하이라이트와 같다:
    ///   조준만        -> 흰색
    ///   깎는 중       -> 진행률에 따라 흰색에서 노랑으로
    ///   곡괭이 없음/부족/광맥/바닥/설치물 보호 칸 -> 빨강 (변하지 않음)
    ///   인벤 가득 참  -> 파랑 (변하지 않음)
    ///
    /// 선은 MeshTopology.Lines 가 아니라 얇은 직육면체로 만든다. 하드웨어 라인은 대부분의 플랫폼에서 두께가 1픽셀로 고정이다.
    /// 셰이더는 기존 ProjectMine/BlockHighlight (불투명 단색)를 그대로 쓴다 — 새 에셋 없음.
    /// </summary>
    public class CarveIndicator : MonoBehaviour
    {
        [Tooltip("비워두면 수동 모드. SetTarget/Hide 로 직접 조작한다.")]
        public PlayerMiner miner;

        [Header("모양")]
        [Tooltip("고리 선 두께 (m).")]
        public float lineThickness = 0.025f;

        [Tooltip("표면 위에 누운 원을 법선 방향으로 띄우는 거리 (m). Z-파이팅 방지용.")]
        public float surfaceOffset = 0.03f;

        [Tooltip("고리를 이루는 선분 수.")]
        [Range(16, 96)] public int segments = 40;

        [Header("색 (SPEC 밖 튜닝값)")]
        [Tooltip("조준만 하고 있을 때")]
        public Color idleColor = new Color(0.95f, 0.95f, 0.95f, 1f);

        [Tooltip("깎기 진행률 100% 에 가까워질 때의 색")]
        public Color breakingColor = new Color(1f, 0.78f, 0.15f, 1f);

        [Tooltip("현재 도구로 못 깎는 곳. 좌클릭해도 진행률이 안 차는 이유를 알려준다.")]
        public Color blockedColor = new Color(0.95f, 0.22f, 0.18f, 1f);

        [Tooltip("인벤에 자리가 없어서 못 깎는 광석. 곡괭이 부족(빨강)과 원인이 다르므로 색을 나눈다.")]
        public Color inventoryFullColor = new Color(0.30f, 0.60f, 1f, 1f);

        static readonly int ColorId = Shader.PropertyToID("_Color");

        MeshRenderer meshRenderer;
        MeshFilter meshFilter;
        Material material;
        Mesh mesh;

        float builtRadius = float.NaN;
        float builtThickness = float.NaN;
        int builtSegments = -1;

        public bool Visible => meshRenderer != null && meshRenderer.enabled;

        /// <summary>마지막으로 보여 준 구 중심 / 반지름 / 색.</summary>
        public Vector3 CurrentPoint { get; private set; }
        public float CurrentRadius { get; private set; }
        public Color CurrentColor { get; private set; }

        void Awake() => EnsureVisual();

        void OnDestroy()
        {
            // 런타임에 만든 머티리얼/메쉬는 직접 지우지 않으면 남는다.
            if (material != null) DestroyRuntimeObject(material);
            if (mesh != null) DestroyRuntimeObject(mesh);
        }

        static void DestroyRuntimeObject(Object obj)
        {
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        void LateUpdate()
        {
            if (miner == null) return;   // 수동 모드: 외부에서 SetTarget/Hide 를 부른다

            if (!miner.HasTarget)
            {
                Hide();
                return;
            }

            // 깎는 동안에는 구 중심이 처음 겨눈 점에 고정되므로 고리도 거기에 둔다 (조준점은 깎는 만큼 물러난다).
            SetTarget(miner.CarveCenter, miner.CarveNormal, miner.CarveRadius, ColorFor(miner));
        }

        /// <summary>
        /// 조준만 하면 흰색, 깎는 중이면 노랑으로 차오르고, 못 깎으면 이유별로 색이 갈린다.
        /// 진행 중(노랑)과 못 깎음(빨강/파랑)이 헷갈릴 일은 없다 — 못 깎는 곳은 진행률이 영원히 0이라 색이 아예 움직이지 않는다.
        /// </summary>
        Color ColorFor(PlayerMiner m)
        {
            switch (m.Blocker)
            {
                case MiningBlocker.InventoryFull: return inventoryFullColor;
                case MiningBlocker.TierTooLow:
                case MiningBlocker.Unbreakable:
                case MiningBlocker.NoPickaxe:
                case MiningBlocker.Protected: return blockedColor;   // 보호 칸도 빨강 — default 로 떨어지면 흰→노랑이라 "깎이는 중" 이라는 거짓 안내가 된다
                default: return Color.Lerp(idleColor, breakingColor, m.Progress01);
            }
        }

        public void SetTarget(Vector3 point, Vector3 normal, float radius, Color color)
        {
            EnsureVisual();
            Rebuild(radius);

            CurrentPoint = point;
            CurrentRadius = radius;
            CurrentColor = color;

            if (normal.sqrMagnitude < 1e-6f) normal = Vector3.up;
            normal.Normalize();

            // 메쉬의 "위(+y)" 가 표면 법선이 되도록 돌린다. 점은 법선 쪽으로 살짝 띄워 표면과 겹치지 않게 한다.
            transform.SetPositionAndRotation(point + normal * surfaceOffset, Quaternion.FromToRotation(Vector3.up, normal));
            material.SetColor(ColorId, color);
            meshRenderer.enabled = true;
        }

        public void Hide()
        {
            if (meshRenderer != null) meshRenderer.enabled = false;
        }

        void EnsureVisual()
        {
            if (meshFilter == null)
            {
                meshFilter = GetComponent<MeshFilter>();
                if (meshFilter == null) meshFilter = gameObject.AddComponent<MeshFilter>();
            }

            if (meshRenderer == null)
            {
                meshRenderer = GetComponent<MeshRenderer>();
                if (meshRenderer == null) meshRenderer = gameObject.AddComponent<MeshRenderer>();
                meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                meshRenderer.receiveShadows = false;
            }

            if (material == null)
            {
                var shader = Shader.Find("ProjectMine/BlockHighlight");
                if (shader == null)
                {
                    Debug.LogWarning("[CarveIndicator] 셰이더 'ProjectMine/BlockHighlight' 를 찾지 못했다. URP Unlit 으로 대체한다.");
                    shader = Shader.Find("Universal Render Pipeline/Unlit");
                }
                material = new Material(shader) { name = "CarveIndicatorMaterial" };
                meshRenderer.sharedMaterial = material;
            }
        }

        void Rebuild(float radius)
        {
            if (mesh != null && Mathf.Approximately(builtRadius, radius) &&
                Mathf.Approximately(builtThickness, lineThickness) && builtSegments == segments) return;

            if (mesh == null) mesh = new Mesh { name = "CarveIndicatorRings" };
            BuildRings(mesh, radius, lineThickness, segments);
            meshFilter.sharedMesh = mesh;
            builtRadius = radius;
            builtThickness = lineThickness;
            builtSegments = segments;
        }

        // ── 고리 메쉬 ──

        static readonly List<Vector3> Vertices = new List<Vector3>(4096);
        static readonly List<int> Triangles = new List<int>(8192);

        /// <summary>
        /// 반지름 radius 인 큰 고리 3개. 로컬 +y 가 표면 법선이다.
        ///   A: xz 평면(표면에 누운 원) / B: xy 평면 / C: yz 평면 (수직 고리 둘).
        /// 고리마다 선분 하나가 얇은 직육면체(길이 방향이 접선)다.
        /// </summary>
        static void BuildRings(Mesh target, float radius, float thickness, int segments)
        {
            Vertices.Clear();
            Triangles.Clear();

            for (int ring = 0; ring < 3; ring++)
            {
                for (int s = 0; s < segments; s++)
                {
                    float a0 = s * Mathf.PI * 2f / segments;
                    float a1 = (s + 1) * Mathf.PI * 2f / segments;
                    Vector3 p0 = RingPoint(ring, a0, radius);
                    Vector3 p1 = RingPoint(ring, a1, radius);
                    AddSegment(p0, p1, thickness * 0.5f);
                }
            }

            target.Clear();
            target.SetVertices(Vertices);
            target.SetTriangles(Triangles, 0, true);
        }

        static Vector3 RingPoint(int ring, float angle, float radius)
        {
            float c = Mathf.Cos(angle) * radius, s = Mathf.Sin(angle) * radius;
            switch (ring)
            {
                case 0: return new Vector3(c, 0f, s);
                case 1: return new Vector3(c, s, 0f);
                default: return new Vector3(0f, s, c);
            }
        }

        static readonly int[] BoxIndices =
        {
            0, 1, 2, 0, 2, 3,
            5, 4, 7, 5, 7, 6,
            4, 0, 3, 4, 3, 7,
            1, 5, 6, 1, 6, 2,
            4, 5, 1, 4, 1, 0,
            3, 2, 6, 3, 6, 7,
        };

        /// <summary>두 점 사이를 잇는 정사각 단면 막대 (양 끝을 half 만큼 늘려 이웃 선분과 맞물리게).</summary>
        static void AddSegment(Vector3 a, Vector3 b, float half)
        {
            Vector3 dir = b - a;
            float len = dir.magnitude;
            if (len < 1e-5f) return;
            dir /= len;

            // 막대에 수직인 두 축 (임의의 보조 축으로 만든다)
            Vector3 helper = Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right;
            Vector3 u = Vector3.Cross(dir, helper).normalized * half;
            Vector3 v = Vector3.Cross(dir, u).normalized * half;

            Vector3 a2 = a - dir * half, b2 = b + dir * half;
            int v0 = Vertices.Count;
            Vertices.Add(a2 - u - v);
            Vertices.Add(a2 + u - v);
            Vertices.Add(a2 + u + v);
            Vertices.Add(a2 - u + v);
            Vertices.Add(b2 - u - v);
            Vertices.Add(b2 + u - v);
            Vertices.Add(b2 + u + v);
            Vertices.Add(b2 - u + v);
            for (int i = 0; i < BoxIndices.Length; i++) Triangles.Add(v0 + BoxIndices[i]);
        }
    }
}
