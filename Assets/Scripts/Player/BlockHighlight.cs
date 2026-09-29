using System.Collections.Generic;
using UnityEngine;

namespace ProjectMine.Player
{
    /// <summary>
    /// 조준한 블록의 12개 모서리를 테두리로 표시한다. 굴착 중이 아니어도 조준만 하면 항상 보인다.
    ///
    /// 진행 표시는 "테두리 색 변화" 방식이다.
    ///   조준만        -> 흰색
    ///   굴착 중       -> 진행률에 따라 흰색에서 노랑으로
    ///   곡괭이 없음/부족 -> 빨강 (변하지 않음)
    ///   인벤 가득 참  -> 파랑 (변하지 않음)
    /// 파괴 불가와 진행 중이 색으로 헷갈릴 일은 없다. 파괴 불가 블록은 진행률이 영원히 0이라
    /// 색이 아예 움직이지 않기 때문이다.
    ///
    /// 선은 MeshTopology.Lines 가 아니라 얇은 직육면체 12개로 만든다.
    /// 하드웨어 라인은 대부분의 플랫폼에서 두께가 1픽셀로 고정이라 두께 조절이 안 된다.
    /// </summary>
    public class BlockHighlight : MonoBehaviour
    {
        [Tooltip("비워두면 수동 모드. SetTarget/Hide 로 직접 조작한다.")]
        public PlayerMiner miner;

        [Header("모양")]
        [Tooltip("테두리 선 두께 (m). 1블록 = 1m 이므로 0.03 은 블록 한 변의 3%.")]
        public float lineThickness = 0.03f;

        [Tooltip("블록 표면에서 바깥으로 띄우는 거리 (m). Z-파이팅 방지용.")]
        public float surfaceOffset = 0.004f;

        [Header("색 (SPEC 밖 튜닝값)")]
        [Tooltip("조준만 하고 있을 때")]
        public Color idleColor = new Color(0.95f, 0.95f, 0.95f, 1f);

        [Tooltip("파괴 진행률 100% 에 가까워질 때의 색")]
        public Color breakingColor = new Color(1f, 0.78f, 0.15f, 1f);

        [Tooltip("현재 곡괭이로 못 캐는 블록. 좌클릭해도 진행률이 안 차는 이유를 알려준다.")]
        public Color blockedColor = new Color(0.95f, 0.22f, 0.18f, 1f);

        [Tooltip("인벤에 자리가 없어서 못 캐는 블록. 곡괭이 부족(빨강)과 원인이 다르므로 색을 나눈다.")]
        public Color inventoryFullColor = new Color(0.30f, 0.60f, 1f, 1f);

        static readonly int ColorId = Shader.PropertyToID("_Color");

        MeshRenderer meshRenderer;
        MeshFilter meshFilter;
        Material material;
        Mesh mesh;

        // 2e-1: 드릴의 두 번째(세로 이웃) 칸. 같은 메쉬·머티리얼을 공유한다 — 항상 주 하이라이트와
        // 같은 색이라(둘 다 "이번에 파일 칸") 따로 만들 이유가 없고, 색을 한 번만 바꾸면 둘 다 갱신된다.
        GameObject secondaryGo;
        MeshRenderer secondaryRenderer;
        MeshFilter secondaryMeshFilter;

        float builtThickness = float.NaN;
        float builtOffset = float.NaN;

        public bool Visible => meshRenderer != null && meshRenderer.enabled;
        public Vector3Int CurrentBlock { get; private set; }
        public Color CurrentColor { get; private set; }

        /// <summary>드릴 두 번째 칸 하이라이트가 지금 보이는가.</summary>
        public bool SecondaryVisible => secondaryRenderer != null && secondaryRenderer.enabled;
        public Vector3Int CurrentSecondaryBlock { get; private set; }

        void Awake() => EnsureVisual();

        void OnDestroy()
        {
            // 런타임에 만든 머티리얼/메쉬는 직접 지우지 않으면 남는다.
            if (material != null) DestroyRuntimeObject(material);
            if (mesh != null) DestroyRuntimeObject(mesh);
            if (secondaryGo != null) DestroyRuntimeObject(secondaryGo);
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

            SetTarget(miner.TargetBlock, ColorFor(miner));

            // 2e-1: 드릴이 함께 팔 두 번째 칸이 있으면 같은 색으로 같이 보여준다 — 안 그러면
            // "왜 갑자기 옆 블록도 파였지"가 된다(SPEC 17장 "조준 하이라이트가 두 칸을 다 표시").
            if (miner.HasSecondaryTarget) SetSecondary(miner.SecondaryBlock, ColorFor(miner));
            else HideSecondary();
        }

        /// <summary>
        /// 조준만 하면 흰색, 캐는 중이면 노랑으로 차오르고, 못 캐면 이유별로 색이 갈린다.
        /// 진행 중(노랑)과 못 캠(빨강/파랑)이 헷갈릴 일은 없다. 못 캐는 블록은 진행률이 영원히 0이라
        /// 색이 아예 움직이지 않기 때문이다.
        /// </summary>
        Color ColorFor(PlayerMiner m)
        {
            switch (m.Blocker)
            {
                case MiningBlocker.InventoryFull: return inventoryFullColor;
                case MiningBlocker.TierTooLow:
                case MiningBlocker.Unbreakable:
                case MiningBlocker.NoPickaxe: return blockedColor;
                default: return Color.Lerp(idleColor, breakingColor, m.Progress01);
            }
        }

        public void SetTarget(Vector3Int block, Color color)
        {
            EnsureVisual();

            CurrentBlock = block;
            CurrentColor = color;

            transform.position = block;
            material.SetColor(ColorId, color);
            meshRenderer.enabled = true;
        }

        public void Hide()
        {
            if (meshRenderer != null) meshRenderer.enabled = false;
            HideSecondary();
        }

        /// <summary>드릴 두 번째 칸을 보여준다. 주 하이라이트와 같은 메쉬·머티리얼(그래서 항상 같은 색)을 쓴다.</summary>
        public void SetSecondary(Vector3Int block, Color color)
        {
            EnsureVisual();
            CurrentSecondaryBlock = block;
            secondaryGo.transform.position = block;
            material.SetColor(ColorId, color);   // 주 하이라이트와 같은 머티리얼이라 이걸로 둘 다 갱신된다
            secondaryRenderer.enabled = true;
        }

        public void HideSecondary()
        {
            if (secondaryRenderer != null) secondaryRenderer.enabled = false;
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
                    Debug.LogWarning("[BlockHighlight] 셰이더 'ProjectMine/BlockHighlight' 를 찾지 못했다. URP Unlit 으로 대체한다.");
                    shader = Shader.Find("Universal Render Pipeline/Unlit");
                }
                material = new Material(shader) { name = "BlockHighlightMaterial" };
                meshRenderer.sharedMaterial = material;
            }

            if (secondaryGo == null)
            {
                secondaryGo = new GameObject("BlockHighlight_Drill2nd");
                secondaryMeshFilter = secondaryGo.AddComponent<MeshFilter>();
                secondaryRenderer = secondaryGo.AddComponent<MeshRenderer>();
                secondaryRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                secondaryRenderer.receiveShadows = false;
                secondaryRenderer.sharedMaterial = material;
                secondaryRenderer.enabled = false;
            }

            // 두께/오프셋을 인스펙터에서 바꾸면 다음 프레임에 반영된다.
            if (mesh == null || !Mathf.Approximately(builtThickness, lineThickness) || !Mathf.Approximately(builtOffset, surfaceOffset))
            {
                if (mesh == null) mesh = new Mesh { name = "BlockHighlightWire" };
                BuildWireCube(mesh, lineThickness, surfaceOffset);
                meshFilter.sharedMesh = mesh;
                secondaryMeshFilter.sharedMesh = mesh;
                builtThickness = lineThickness;
                builtOffset = surfaceOffset;
            }
        }

        // --- 테두리 메쉬 ---

        static readonly List<Vector3> Vertices = new List<Vector3>(96);
        static readonly List<int> Triangles = new List<int>(432);

        /// <summary>
        /// [0,1]^3 블록의 12개 모서리를 얇은 직육면체로 만든다.
        /// 블록보다 surfaceOffset 만큼 바깥으로 부풀려서 표면과 겹치지 않게 한다.
        /// </summary>
        static void BuildWireCube(Mesh target, float thickness, float offset)
        {
            Vertices.Clear();
            Triangles.Clear();

            float lo = -offset;
            float hi = 1f + offset;
            float mid = (lo + hi) * 0.5f;
            float half = (hi - lo) * 0.5f;
            float h = Mathf.Max(thickness, 0.001f) * 0.5f;

            // 막대를 양 끝으로 h 만큼 늘려서 모서리 12개가 꼭짓점에서 서로 맞물리게 한다.
            float longHalf = half + h;

            for (int a = 0; a < 2; a++)
            for (int b = 0; b < 2; b++)
            {
                float p = a == 0 ? lo : hi;
                float q = b == 0 ? lo : hi;

                AddBox(new Vector3(mid, p, q), new Vector3(longHalf, h, h)); // X 방향 모서리 4개
                AddBox(new Vector3(p, mid, q), new Vector3(h, longHalf, h)); // Y 방향 모서리 4개
                AddBox(new Vector3(p, q, mid), new Vector3(h, h, longHalf)); // Z 방향 모서리 4개
            }

            target.Clear();
            target.SetVertices(Vertices);
            target.SetTriangles(Triangles, 0, true);
        }

        static readonly int[] BoxIndices =
        {
            0, 1, 2, 0, 2, 3,   // -Z
            5, 4, 7, 5, 7, 6,   // +Z
            4, 0, 3, 4, 3, 7,   // -X
            1, 5, 6, 1, 6, 2,   // +X
            4, 5, 1, 4, 1, 0,   // -Y
            3, 2, 6, 3, 6, 7,   // +Y
        };

        static void AddBox(Vector3 center, Vector3 halfSize)
        {
            int v0 = Vertices.Count;

            Vertices.Add(center + new Vector3(-halfSize.x, -halfSize.y, -halfSize.z));
            Vertices.Add(center + new Vector3(+halfSize.x, -halfSize.y, -halfSize.z));
            Vertices.Add(center + new Vector3(+halfSize.x, +halfSize.y, -halfSize.z));
            Vertices.Add(center + new Vector3(-halfSize.x, +halfSize.y, -halfSize.z));
            Vertices.Add(center + new Vector3(-halfSize.x, -halfSize.y, +halfSize.z));
            Vertices.Add(center + new Vector3(+halfSize.x, -halfSize.y, +halfSize.z));
            Vertices.Add(center + new Vector3(+halfSize.x, +halfSize.y, +halfSize.z));
            Vertices.Add(center + new Vector3(-halfSize.x, +halfSize.y, +halfSize.z));

            for (int i = 0; i < BoxIndices.Length; i++)
                Triangles.Add(v0 + BoxIndices[i]);
        }
    }
}
