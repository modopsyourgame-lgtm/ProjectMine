using System.Collections.Generic;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 레일망을 그린다. 컨베이어 렌더러와 같은 방식 — **GameObject 를 하나도 만들지 않고**
    /// 행렬 배열을 채워 Graphics.RenderMeshInstanced 로 부품별 한 번씩 그린다 (레일·침목·경사 판 = 최대 3번 x 배치).
    /// 생김새는 <see cref="RailShape"/> 가 정하고 고스트도 같은 표를 읽는다.
    /// 배치모드(-nographics)에서는 인스턴싱 캡이 없으므로 그리기만 건너뛴다.
    /// </summary>
    public class RailRenderer
    {
        const int BatchLimit = 1023;

        public static readonly Color BarColor = new Color(0.62f, 0.64f, 0.68f);     // 강철
        public static readonly Color TieColor = new Color(0.36f, 0.26f, 0.16f);     // 침목(나무)
        public static readonly Color PlateColor = new Color(0.44f, 0.34f, 0.22f);   // 경사 판

        Material barMaterial, tieMaterial, plateMaterial;
        readonly List<Matrix4x4> bars = new List<Matrix4x4>(512);
        readonly List<Matrix4x4> ties = new List<Matrix4x4>(768);
        readonly List<Matrix4x4> plates = new List<Matrix4x4>(64);
        Mesh cube;
        readonly Matrix4x4[] scratch = new Matrix4x4[BatchLimit];

        public bool RenderSkipped { get; private set; }
        public int DrawCalls { get; private set; }
        public int InstanceCount { get; private set; }

        /// <summary>행렬을 만든 레일망 버전. 같으면 다시 만들지 않는다 — 레일 500개면 emit 이 프레임당 ~3ms 라 매 프레임은 못 한다.</summary>
        int builtVersion = -1;
        RailNetwork builtFor;
        public bool RebuiltLastFrame { get; private set; }

        public void Build(SurfaceWorld surface)
        {
            if (surface == null) return;
            if (barMaterial == null) barMaterial = surface.CreateUnlitMaterial(BarColor, instanced: true);
            if (tieMaterial == null) tieMaterial = surface.CreateUnlitMaterial(TieColor, instanced: true);
            if (plateMaterial == null) plateMaterial = surface.CreateUnlitMaterial(PlateColor, instanced: true);
            EnsureCube();
        }

        void EnsureCube()
        {
            if (cube != null) return;
            var temp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube = temp.GetComponent<MeshFilter>().sharedMesh;
            if (Application.isPlaying) Object.Destroy(temp);
            else Object.DestroyImmediate(temp);
        }

        public void Render(RailNetwork net)
        {
            RenderSkipped = false;
            DrawCalls = 0;
            InstanceCount = 0;
            if (net == null || net.Count == 0) return;

            if (!SystemInfo.supportsInstancing || cube == null || barMaterial == null)
            {
                RenderSkipped = true;
                return;
            }

            RebuiltLastFrame = builtFor != net || builtVersion != net.Version;
            if (RebuiltLastFrame)
            {
                bars.Clear(); ties.Clear(); plates.Clear();
                foreach (var piece in net.All)
                    RailShape.Emit(piece, net.ConnectionMask(piece), bars, ties, plates);
                builtFor = net;
                builtVersion = net.Version;
            }

            Draw(tieMaterial, ties);
            Draw(plateMaterial, plates);
            Draw(barMaterial, bars);
        }

        void Draw(Material material, List<Matrix4x4> matrices)
        {
            if (material == null || matrices.Count == 0) return;
            var rp = new RenderParams(material)
            {
                shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off,
                receiveShadows = false,
            };
            for (int start = 0; start < matrices.Count; start += BatchLimit)
            {
                int n = Mathf.Min(BatchLimit, matrices.Count - start);
                matrices.CopyTo(start, scratch, 0, n);
                Graphics.RenderMeshInstanced(rp, cube, 0, scratch, n);
                DrawCalls++;
                InstanceCount += n;
            }
        }
    }
}
