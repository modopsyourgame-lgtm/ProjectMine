using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProjectMine.Voxel
{
    /// <summary>
    /// 밀도 장에서 청크 하나의 표면 메쉬를 뽑는다 — **Surface Nets** (Marching Cubes 가 아니다).
    ///
    /// 고른 이유 (DEVLOG 에도 같은 내용):
    ///  1. 정점이 셀당 최대 하나이고 인덱스로 공유된다. Marching Cubes 는 삼각형마다 정점이 따로라 정점 수가 3~5배고,
    ///     그 위에 256 칸 룩업 테이블 두 개(수 KB)가 필요하다. Surface Nets 는 테이블이 12개 모서리 쌍뿐이라 코드가 짧다.
    ///  2. 같은 이유로 메쉬 콜라이더가 유리하다. 인덱스 공유 메쉬는 PhysX 가 이웃 삼각형의 모서리를 알아서
    ///     "내부 모서리" 걸림(ghost contact)이 적다 — CharacterController 로 걷는 게임이라 이게 중요하다.
    ///     (플랫 음영이면 렌더 메쉬는 정점이 복제되므로 콜라이더만 이 공유 메쉬를 따로 올린다 — <see cref="FlatShading"/>, 아래 "면 음영".)
    ///  3. 정점 색을 정점마다 하나로 정할 수 있다 (재질별 색을 텍스처 없이 정점 색으로 — 요구사항). 플랫 음영이면 면마다 하나.
    ///  4. 청크 이음매가 쉽다. 정점 위치와 법선을 "그 셀의 표본 8개" 만으로 정하므로, 이웃 청크가 같은 셀을 다시 계산해도
    ///     비트까지 같은 정점이 나와 틈이 없다. 법선을 이웃 표본까지 보는 기울기로 구하면 경계에서 어긋난다.
    /// 단점은 날카로운 모서리가 둥글어지는 것인데, 이 게임은 "둥글게 깎이는" 지형을 원하므로 오히려 장점이다.
    ///
    /// 청크는 표본 16^3 을 소유한다. 이음매를 위해 표본 18^3(앞뒤로 1칸씩 패딩)을 읽고, 셀 17^3 의 정점을 만든다.
    /// 모서리(표본 p 와 p+축)의 면은 p 를 소유한 청크가 낸다 — 정확히 한 청크만 내므로 중복이 없다.
    ///
    /// 인스턴스는 버퍼를 재사용한다(재생성마다 GC 할당이 없다). 한 스레드에서만 쓴다.
    /// </summary>
    public sealed class SurfaceNetsMesher
    {
        const int N = WorldSettings.ChunkSamples;   // 16: 청크가 소유한 표본 수/변
        const int P = N + 2;                        // 18: 패딩 표본 수/변
        const int C = N + 1;                        // 17: 셀 수/변 (아래 모서리 표본 기준)
        const int StrideZ = P;
        const int StrideY = P * P;

        [StructLayout(LayoutKind.Sequential)]
        struct Vertex
        {
            public Vector3 position;
            public Vector3 normal;
            public Color32 color;
        }

        static readonly VertexAttributeDescriptor[] Layout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
        };

        // 셀의 모서리 12개: 꼭짓점 번호(bit0=x, bit1=y, bit2=z) 쌍.
        static readonly int[] EdgeA = { 0, 2, 4, 6, 0, 1, 4, 5, 0, 1, 2, 3 };
        static readonly int[] EdgeB = { 1, 3, 5, 7, 2, 3, 6, 7, 4, 5, 6, 7 };

        // ── 색 ──
        //
        // 정점 색 = 재질 색 x 법선 음영 (조명이 없는 씬이라 구워 넣는다). 스크린샷으로 확인한 사실 둘:
        //
        //  1) 이 프로젝트는 Linear 색 공간인데 VoxelUnlit 이 정점 색 바이트를 **선형 값 그대로** 출력하고 프레임버퍼가 sRGB 로 인코딩한다.
        //     그래서 화면 색은 재질 색보다 밝고 대비가 눌린다(BedrockA (40,110,118) x 음영 약 0.8 이 스크린샷에서 (98,157,162) 로 찍혔다).
        //     음영 계수는 그 위에서 s^0.45 로 눌려 보여서, 옛 6면 음영(위 1.00 / 아래 0.42 / ±x 0.78 / ±z 0.62)이 화면에서는
        //     1.00 / 0.67 / 0.89 / 0.80 으로 나왔다 — 입체감이 약한 이유 중 하나다. <see cref="ShadeGamma"/> 가 이를 보정한다.
        //  2) 정점 색은 삼각형 안에서 보간되므로 재질 경계는 정점 하나(0.5m)만큼은 번진다. 정점을 쪼개거나 셰이더가 재질을 알지 않는 한
        //     더 선명하게 할 수 없다. 대신 이 셀의 8 꼭짓점 색을 평균내지 않고(경계가 0.5~1m 로 번졌다) 정점에 가장 가까운 고체 꼭짓점의
        //     재질 하나를 고른다.

        /// <summary>
        /// 음영 계수를 이 값으로 거듭제곱해서 구워 넣는다. VoxelUnlit 이 정점 색을 선형으로 내보내 프레임버퍼가 다시 sRGB 로 올리므로(위 1),
        /// 2.2 제곱을 미리 해 두면 화면에서 음영 비율이 <see cref="Shade"/> 에 적은 값 그대로 보인다.
        /// **셰이더가 정점 색을 sRGB 로 보고 선형으로 바꾸는 한 줄(SRGBToLinear)을 갖게 되면 이 값을 1 로 되돌려야 한다** — 안 그러면 두 번 어두워진다.
        /// </summary>
        public const float ShadeGamma = 2.2f;

        /// <summary>
        /// 재질 색도 선형으로 바꿔 굽는다(켜면 화면에 BlockDatabase 색이 그대로 나온다 — 훨씬 어둡고 선명하다). 기본은 꺼짐:
        /// 지금까지 모든 화면이 밝은 팔레트였고, 켜면 지형 전체가 어두워져 설치물(컨베이어·기계 등 정상 색 공간으로 그려지는 것들)과의 색 대비도
        /// 달라지는 전역 룩 결정이다.
        /// 켤 때는 8비트라 아주 어두운 색(바닥 암반 등)에서 띠가 질 수 있다 — 근본 해결은 셰이더 쪽 변환이고, 그러면 이건 꺼 둔 채
        /// <see cref="ShadeGamma"/> 만 1 로 바꾸면 된다. 필드(const 아님)인 이유: 켜고 끄는 분기가 컴파일 경고(CS0162)를 안 내게.
        /// </summary>
        public static readonly bool LinearPalette = false;

        // 재질 -> 색 / 가중치. 광석·광맥은 가중치로 "가까운 승부" 에서 이긴다.
        static readonly Color32[] MaterialColor = BuildMaterialColors();
        static readonly float[] MaterialWeight = BuildMaterialWeights();

        static Color32[] BuildMaterialColors()
        {
            var table = new Color32[256];
            for (int i = 0; i < table.Length; i++) table[i] = new Color32(255, 0, 255, 255);
            foreach (BlockType t in System.Enum.GetValues(typeof(BlockType)))
            {
                Color32 c = BlockDatabase.Color(t);
                table[(int)t] = LinearPalette ? new Color32(ToLinearByte(c.r), ToLinearByte(c.g), ToLinearByte(c.b), 255) : c;
            }
            return table;
        }

        static byte ToLinearByte(byte srgb) => (byte)Mathf.RoundToInt(Mathf.GammaToLinearSpace(srgb / 255f) * 255f);

        static float[] BuildMaterialWeights()
        {
            var table = new float[256];
            for (int i = 0; i < table.Length; i++) table[i] = 1f;
            foreach (BlockType t in System.Enum.GetValues(typeof(BlockType)))
                if (OreDistribution.IsOre(t) || VeinDistribution.IsVein(t)) table[(int)t] = OreColorWeight;
            return table;
        }

        /// <summary>
        /// 광석/광맥 표본이 정점 색을 고르는 "거리 점수" 에 곱해지는 가중치 (모암 1). 1.5 면 모암 꼭짓점이 광석 꼭짓점보다 1.5배 가까워야 모암이 이긴다 —
        /// 작은 광석 덩어리가 모암에 먹히지 않을 만큼만 올렸다(3 으로 두면 덩어리가 실제보다 눈에 띄게 부풀어 보였다).
        /// </summary>
        public const float OreColorWeight = 1.5f;

        /// <summary>
        /// 정점에서 똑같이 가까운 꼭짓점끼리 겨룰 때(지층 경계 줄의 정점은 위·아래 꼭짓점이 정확히 같은 거리다) 위쪽 표본에 주는 덤.
        /// 안 두면 매번 같은 줄이 어느 쪽이 이길지 흔들리고, 평균으로 되돌리면 경계가 1m 로 번진다. 위쪽이 이기면 층 경계가
        /// 실제보다 0.25m 아래로 보인다(경계 줄이 위 재질이고, 보간 구간이 그 줄 아래 0.5m).
        /// </summary>
        const float UpperTieBias = 0.03f;

        // ── 면 음영 (부드러움 / 플랫) ──
        //
        // 위 "색" 절의 정점 색은 셀당 정점 하나(법선·재질·색)가 이웃 삼각형 전부에 보간되어 번진다 — 정점이 공유되는 한 면 하나하나의 밝기가
        // 화면에 나올 수 없어서, 굴 벽·바닥·천장이 형태 단서 없는 그라디언트로 보이기 쉽다(스크린샷 71·72·77·78a). 플랫 방식은 같은 삼각형을
        // 정점을 따로 내보내(삼각형마다 3개, 비공유) 면 단위로 칠한다:
        //  - 위치·삼각형 감김·짧은 대각선 선택·면적 0 삼각형 폐기는 부드러운 방식과 **똑같다**(셀 정점 위치를 그대로 복사한다 — 바뀌는 건 정점 복제와 색·법선뿐).
        //    청크 이음매도 같다(위치가 셀 표본 8개로만 정해지는 규칙 그대로).
        //  - 법선 = 삼각형의 기하 법선 normalize(cross(b-a, c-a)) (감김이 바깥이라 바깥쪽). 음영은 <see cref="Shade"/> 를 그 법선에 그대로 쓴다.
        //  - 재질 = 이 면(사각형)을 만든 모서리의 **고체 쪽 표본** 재질. 사각형은 부호가 바뀌는 모서리(고체 표본 — 공기 표본)마다 하나씩 생기고
        //    그 모서리를 가로지르는 표면이 바로 그 고체 표본의 겉면이다 — "면에 가장 가까운 고체 표본" 의 정의 그대로라 경쟁(<see cref="OreColorWeight"/>·
        //    <see cref="UpperTieBias"/>)이 없고, 한 사각형의 두 삼각형은 같은 색이다. 지층 경계는 사각형 줄 단위로 또렷하게 갈리고
        //    광석은 표본 단위 그대로 드러난다(부드러운 방식은 광석 가중치로 덩어리가 부풀고 경계가 번졌다).
        //  - 콜라이더는 플랫 렌더 메쉬를 쓰지 않는다. 정점이 복제된 메쉬를 그대로 쿠킹하면 PhysX 가 이웃 삼각형이 모서리를 공유하는 걸 몰라 내부 모서리
        //    유령 접촉이 늘어(걷기가 거칠어진다) — 정점 공유 메쉬(위치만)를 따로 올려 쿠킹한다 (<see cref="UploadCollision"/>). 그러면 콜라이더는
        //    부드러운 방식과 정점·인덱스까지 같아 이동 결과가 같다는 것이 구조로 보장된다. (WeldColocatedVertices 로 쿠킹 때 합치는 대안도 재 봤다 —
        //    청크당 쿠킹이 +0.02~0.03ms 로 비용 차이는 작다. 따로 올리는 쪽을 고른 이유는 "콜라이더가 지금과 똑같다" 를 합치기 허용오차에 맡기지 않으려는 것이다.)
        // 켜고 끄는 건 한 곳(<see cref="FlatShading"/>)이고, 메쉬를 만들 때의 값이 그 메쉬에 쓰인다.

        /// <summary>
        /// 면 음영 방식. false = 정점 공유 + 부드러운 정점 법선(셀당 정점 하나), true = 삼각형마다 정점을 따로 내는 플랫(각진) 음영 — 위 "면 음영" 절.
        /// 메쉬를 만드는 시점의 값이 쓰이므로 바꾼 뒤 이미 만들어진 청크에는 <c>MarkAllDirty</c> 로 다시 만들어야 반영된다.
        /// 기본값은 플랫이다 — 같은 장면 18장을 두 방식으로 찍어 비교한 결과 굴 모양·바닥/천장 구분·광석 경계가 플랫에서 훨씬 또렷했다(DEVLOG).
        /// 부드러운 방식이 필요하면 이 값 하나만 false 로 바꾸면 된다(코드 경로가 그대로 남아 있고 테스트가 두 방식을 다 덮는다).
        /// </summary>
        public static bool FlatShading = true;

        readonly ushort[] dens = new ushort[P * P * P];
        readonly byte[] mats = new byte[P * P * P];
        readonly int[] cellVertex = new int[C * C * C];

        Vertex[] vertices = new Vertex[1 << 13];
        int vertexCount;
        int[] indices = new int[1 << 15];
        int indexCount;

        // 플랫 방식 전용: 삼각형마다 정점 3개(비공유), 렌더 메쉬의 인덱스 버퍼(0,1,2,...), 콜라이더용 위치 버퍼.
        bool flat;                       // 직전 Build 가 플랫이었나 (Build 시점에 FlatShading 을 읽어 고정한다)
        int quadMat;                     // 지금 내보내는 사각형의 재질(고체 쪽 표본)
        Vertex[] flatVertices = new Vertex[1 << 14];
        int flatCount;
        int[] sequence = new int[1 << 14];
        int sequenceFilled;              // sequence[0..sequenceFilled) 가 i 로 채워져 있다
        Vector3[] colliderPositions = new Vector3[1 << 13];

        static readonly VertexAttributeDescriptor[] ColliderLayout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
        };

        /// <summary>렌더 메쉬의 정점 수 (플랫이면 삼각형 x 3).</summary>
        public int VertexCount => flat ? flatCount : vertexCount;

        /// <summary>정점을 공유하는 메쉬의 정점 수 — 부드러운 방식의 렌더 정점 수이자 플랫 방식의 콜라이더 정점 수.</summary>
        public int SharedVertexCount => vertexCount;

        public int TriangleCount => indexCount / 3;

        /// <summary>직전 <see cref="Build"/> 가 플랫이었나.</summary>
        public bool BuiltFlat => flat;

        /// <summary>
        /// 콜라이더를 렌더 메쉬와 따로 올려야 하나 — 플랫이면 참(렌더 메쉬는 정점이 복제돼 있어 쿠킹에 안 맞는다). 참이면 <see cref="UploadCollision"/> 을 쓴다.
        /// </summary>
        public bool NeedsSeparateColliderMesh => flat;

        /// <summary>
        /// 청크 (cx,cy,cz) 의 표면을 만든다. 표면이 없으면 false(내부가 전부 고체이거나 전부 공기).
        /// 결과는 인스턴스에 남아 <see cref="Upload"/> 로 메쉬에 올린다.
        /// </summary>
        public bool Build(DensityField field, int cx, int cy, int cz)
        {
            vertexCount = 0;
            indexCount = 0;
            flatCount = 0;
            flat = FlatShading;

            if (!FillPadded(field, cx * N - 1, cy * N - 1, cz * N - 1)) return false;

            // 1) 표면을 지나는 셀마다 정점 하나.
            for (int y = 0; y < C; y++)
            for (int z = 0; z < C; z++)
            for (int x = 0; x < C; x++)
                cellVertex[(y * C + z) * C + x] = BuildCellVertex(x, y, z);

            // 2) 부호가 바뀌는 모서리마다 사각형 하나 (모서리 아래 표본을 이 청크가 소유한 것만).
            for (int y = 1; y <= N; y++)
            for (int z = 1; z <= N; z++)
            for (int x = 1; x <= N; x++)
            {
                int p = y * StrideY + z * StrideZ + x;
                bool s0 = dens[p] >= DensityScale.Iso;

                // x 방향 모서리 (u=y, v=z). quadMat = 모서리 양 끝 중 고체 쪽 표본의 재질 (플랫 방식의 면 재질 — "면 음영" 절)
                if (s0 != (dens[p + 1] >= DensityScale.Iso))
                {
                    quadMat = mats[s0 ? p : p + 1];
                    EmitQuad(x, y - 1, z - 1, x, y, z - 1, x, y, z, x, y - 1, z, s0);
                }

                // y 방향 모서리 (u=z, v=x): (u,v) 오프셋 (-1,-1) (0,-1) (0,0) (-1,0) 순서
                if (s0 != (dens[p + StrideY] >= DensityScale.Iso))
                {
                    quadMat = mats[s0 ? p : p + StrideY];
                    EmitQuad(x - 1, y, z - 1, x - 1, y, z, x, y, z, x, y, z - 1, s0);
                }

                // z 방향 모서리 (u=x, v=y)
                if (s0 != (dens[p + StrideZ] >= DensityScale.Iso))
                {
                    quadMat = mats[s0 ? p : p + StrideZ];
                    EmitQuad(x - 1, y - 1, z, x, y - 1, z, x, y, z, x - 1, y, z, s0);
                }
            }

            return indexCount > 0;
        }

        /// <summary>
        /// 직전 <see cref="Build"/> 결과를 메쉬에 올린다. 정점은 청크 로컬(청크 최소 모서리가 원점)이다.
        /// 표면이 없었으면 메쉬를 비운다.
        /// </summary>
        public void Upload(Mesh mesh)
        {
            mesh.Clear();
            if (indexCount == 0) return;

            const MeshUpdateFlags flags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
            if (flat)
            {
                // 플랫: 삼각형마다 정점 3개 — 인덱스는 0,1,2,3,... (감김은 정점을 내보낸 순서가 곧 부드러운 방식의 삼각형 순서).
                EnsureSequence(flatCount);
                mesh.SetVertexBufferParams(flatCount, Layout);
                mesh.SetVertexBufferData(flatVertices, 0, 0, flatCount, 0, flags);
                mesh.SetIndexBufferParams(flatCount, IndexFormat.UInt32);
                mesh.SetIndexBufferData(sequence, 0, 0, flatCount, flags);
                mesh.subMeshCount = 1;
                mesh.SetSubMesh(0, new SubMeshDescriptor(0, flatCount, MeshTopology.Triangles), flags);
            }
            else
            {
                mesh.SetVertexBufferParams(vertexCount, Layout);
                mesh.SetVertexBufferData(vertices, 0, 0, vertexCount, 0, flags);
                mesh.SetIndexBufferParams(indexCount, IndexFormat.UInt32);
                mesh.SetIndexBufferData(indices, 0, 0, indexCount, flags);
                mesh.subMeshCount = 1;
                mesh.SetSubMesh(0, new SubMeshDescriptor(0, indexCount, MeshTopology.Triangles), flags);
            }

            // 정점은 경계 셀에서 표본 반 칸쯤 밖으로 나갈 수 있어 여유를 둔다.
            float size = WorldSettings.ChunkMeters + 1f;
            mesh.bounds = new Bounds(Vector3.one * (WorldSettings.ChunkMeters * 0.5f), Vector3.one * size);
        }

        /// <summary>
        /// 콜라이더용 메쉬 — 정점을 공유하는 위치만의 메쉬(부드러운 방식의 렌더 메쉬와 위치·인덱스가 같다). 플랫 방식에서만 필요하다
        /// (<see cref="NeedsSeparateColliderMesh"/>): 렌더 메쉬는 정점이 복제돼 있어 PhysX 가 이웃 삼각형의 모서리 공유를 몰라 유령 접촉이 늘기 때문이다.
        /// 표면이 없었으면 메쉬를 비운다.
        /// </summary>
        public void UploadCollision(Mesh mesh)
        {
            mesh.Clear();
            if (indexCount == 0) return;

            if (colliderPositions.Length < vertexCount) colliderPositions = new Vector3[Mathf.NextPowerOfTwo(vertexCount)];
            for (int i = 0; i < vertexCount; i++) colliderPositions[i] = vertices[i].position;

            const MeshUpdateFlags flags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
            mesh.SetVertexBufferParams(vertexCount, ColliderLayout);
            mesh.SetVertexBufferData(colliderPositions, 0, 0, vertexCount, 0, flags);
            mesh.SetIndexBufferParams(indexCount, IndexFormat.UInt32);
            mesh.SetIndexBufferData(indices, 0, 0, indexCount, flags);
            mesh.subMeshCount = 1;
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, indexCount, MeshTopology.Triangles), flags);

            float size = WorldSettings.ChunkMeters + 1f;
            mesh.bounds = new Bounds(Vector3.one * (WorldSettings.ChunkMeters * 0.5f), Vector3.one * size);
        }

        /// <summary>인덱스 버퍼 sequence[i] = i 를 count 개까지 보장한다 (플랫 렌더 메쉬용 — 채우는 건 늘어날 때 한 번뿐).</summary>
        void EnsureSequence(int count)
        {
            if (sequenceFilled >= count) return;
            if (sequence.Length < count) System.Array.Resize(ref sequence, Mathf.NextPowerOfTwo(count));
            for (int i = sequenceFilled; i < sequence.Length; i++) sequence[i] = i;
            sequenceFilled = sequence.Length;
        }

        // ── 표본 읽기 ──

        /// <summary>
        /// 패딩 표본(18^3)을 채운다. 표면이 없는 청크(전부 고체 / 전부 공기)면 false.
        /// 맵 안쪽 청크는 행 단위 Array.Copy 라 빠르고, 맵 가장자리 청크만 표본마다 맵 밖 규칙을 적용한다.
        /// </summary>
        bool FillPadded(DensityField field, int gi0, int gj0, int gk0)
        {
            int min = int.MaxValue, max = int.MinValue;
            bool inside = gi0 >= 0 && gj0 >= 0 && gk0 >= 0 &&
                          gi0 + P <= DensityField.SX && gj0 + P <= DensityField.SY && gk0 + P <= DensityField.SZ;

            for (int b = 0; b < P; b++)
            for (int c = 0; c < P; c++)
            {
                int row = b * StrideY + c * StrideZ;
                if (inside)
                {
                    int src = DensityField.Index(gi0, gj0 + b, gk0 + c);
                    System.Array.Copy(field.Density, src, dens, row, P);
                    System.Array.Copy(field.Material, src, mats, row, P);
                }
                else
                {
                    for (int a = 0; a < P; a++)
                    {
                        dens[row + a] = field.DensityAt(gi0 + a, gj0 + b, gk0 + c);
                        mats[row + a] = (byte)field.MaterialAt(gi0 + a, gj0 + b, gk0 + c);
                    }
                }

                for (int a = 0; a < P; a++)
                {
                    int d = dens[row + a];
                    if (d < min) min = d;
                    if (d > max) max = d;
                }
            }

            return min < DensityScale.Iso && max >= DensityScale.Iso;
        }

        // ── 정점 ──

        /// <summary>교점 평균 정점을 밀도 등치면으로 당겨 붙이는 뉴턴 걸음 수 (0 이면 순수 Surface Nets).</summary>
        public static int ProjectionSteps = 2;

        /// <summary>삼선형 밀도 기울기의 제곱이 이보다 작으면(밀도 단위/셀 변)² 투영하지 않는다 — 평평한 셀에서 0 으로 나누는 것을 막는다.</summary>
        const float MinProjectionGradientSqr = 1e4f;

        /// <summary>셀 (x,y,z) 의 정점 번호. 표면을 안 지나는 셀이면 -1.</summary>
        int BuildCellVertex(int x, int y, int z)
        {
            int b = y * StrideY + z * StrideZ + x;

            int d0 = dens[b], d1 = dens[b + 1];
            int d2 = dens[b + StrideY], d3 = dens[b + StrideY + 1];
            int d4 = dens[b + StrideZ], d5 = dens[b + StrideZ + 1];
            int d6 = dens[b + StrideZ + StrideY], d7 = dens[b + StrideZ + StrideY + 1];

            int mask = (d0 >= DensityScale.Iso ? 1 : 0) | (d1 >= DensityScale.Iso ? 2 : 0)
                     | (d2 >= DensityScale.Iso ? 4 : 0) | (d3 >= DensityScale.Iso ? 8 : 0)
                     | (d4 >= DensityScale.Iso ? 16 : 0) | (d5 >= DensityScale.Iso ? 32 : 0)
                     | (d6 >= DensityScale.Iso ? 64 : 0) | (d7 >= DensityScale.Iso ? 128 : 0);
            if (mask == 0 || mask == 255) return -1;

            // 위치: 부호가 갈리는 모서리의 0.5 교차점 평균.
            Span8 d = default;
            d.Set(d0, d1, d2, d3, d4, d5, d6, d7);

            float sx = 0f, sy = 0f, sz = 0f;
            int count = 0;
            for (int e = 0; e < 12; e++)
            {
                int a = EdgeA[e], c = EdgeB[e];
                bool sa = (mask >> a & 1) != 0, sc = (mask >> c & 1) != 0;
                if (sa == sc) continue;

                int da = d[a], dc = d[c];
                float t = (DensityScale.Iso - da) / (float)(dc - da);
                sx += (a & 1) + ((c & 1) - (a & 1)) * t;
                sy += (a >> 1 & 1) + ((c >> 1 & 1) - (a >> 1 & 1)) * t;
                sz += (a >> 2 & 1) + ((c >> 2 & 1) - (a >> 2 & 1)) * t;
                count++;
            }
            float inv = 1f / count;
            float px = sx * inv, py = sy * inv, pz = sz * inv;   // 정점의 셀 안 위치 (0..1)

            // 투영: 교점 평균은 곡면 안쪽(곡률 중심 쪽)으로 물러난다 — 반지름 0.8m 구멍의 메쉬가 0.69m(-13%)로 나왔다(TerrainMeshFidelityTests).
            // 이 셀의 삼선형 보간 밀도 f 의 0.5 등치면으로 뉴턴 걸음을 한두 번 당겨 붙인다. 평면은 이미 면 위라 안 움직이고(벽·착지면 그대로),
            // 셀 안에 가둬 이웃 셀 정점과 뒤집히지 않으며, 이 셀의 표본 8개로만 정해져 청크 이음매에서 이웃과 비트까지 같다.
            for (int it = 0; it < ProjectionSteps; it++)
            {
                float ix = 1f - px, iy = 1f - py, iz = 1f - pz;
                float f = d0 * ix * iy * iz + d1 * px * iy * iz + d2 * ix * py * iz + d3 * px * py * iz
                        + d4 * ix * iy * pz + d5 * px * iy * pz + d6 * ix * py * pz + d7 * px * py * pz;
                float fx = (d1 - d0) * iy * iz + (d3 - d2) * py * iz + (d5 - d4) * iy * pz + (d7 - d6) * py * pz;
                float fy = (d2 - d0) * ix * iz + (d3 - d1) * px * iz + (d6 - d4) * ix * pz + (d7 - d5) * px * pz;
                float fz = (d4 - d0) * ix * iy + (d5 - d1) * px * iy + (d6 - d2) * ix * py + (d7 - d3) * px * py;
                float g2 = fx * fx + fy * fy + fz * fz;
                if (g2 < MinProjectionGradientSqr) break;

                float k = (f - DensityScale.Iso) / g2;
                px = Mathf.Clamp01(px - k * fx);
                py = Mathf.Clamp01(py - k * fy);
                pz = Mathf.Clamp01(pz - k * fz);
            }

            var v = new Vertex();
            float h = WorldSettings.SampleSize;
            // 청크 로컬: 패딩 표본 a 는 청크 최소 표본보다 1 앞이고, 표본 중심은 +0.5 칸이다.
            v.position = new Vector3((x - 1 + 0.5f + px) * h, (y - 1 + 0.5f + py) * h, (z - 1 + 0.5f + pz) * h);

            // 법선: 이 셀 8개 표본의 기울기(고체 쪽 -> 바깥으로 뒤집기). 셀 안 표본만 써서 이웃 청크와 비트까지 같다.
            float gx = ((d1 + d3 + d5 + d7) - (d0 + d2 + d4 + d6)) * 0.25f;
            float gy = ((d2 + d3 + d6 + d7) - (d0 + d1 + d4 + d5)) * 0.25f;
            float gz = ((d4 + d5 + d6 + d7) - (d0 + d1 + d2 + d3)) * 0.25f;
            var n = new Vector3(-gx, -gy, -gz);
            float m = n.magnitude;
            n = m < 1e-3f ? Vector3.up : n / m;
            v.normal = n;

            // 색(부드러운 방식 전용 — 플랫 방식은 이 정점 색을 안 쓰고 면마다 따로 정한다, 아래 "면 음영" 절):
            // 이 셀의 고체 꼭짓점 중 정점에 가장 가까운 것의 재질 색 (위 "색" 절 2). 가까움 = 정점 위치에 대한 삼선형 가중치,
            // 광석·광맥은 OreColorWeight 배로 쳐 준다. 정점 위치는 이 셀의 표본 8개로만 정해지므로 이웃 청크와 같은 색이 나온다.
            if (!flat)
            {
                float vpx = px, vpy = py, vpz = pz;
                float bestScore = -1f;
                int bestMat = 0;
                for (int c = 0; c < 8; c++)
                {
                    if ((mask >> c & 1) == 0) continue;
                    int idx = b + (c & 1) + (c >> 1 & 1) * StrideY + (c >> 2 & 1) * StrideZ;
                    int mat = mats[idx];
                    float closeness = ((c & 1) != 0 ? vpx : 1f - vpx) * ((c >> 1 & 1) != 0 ? vpy : 1f - vpy) * ((c >> 2 & 1) != 0 ? vpz : 1f - vpz);
                    float score = MaterialWeight[mat] * (closeness + ((c >> 1 & 1) != 0 ? UpperTieBias : 0f));
                    if (score > bestScore) { bestScore = score; bestMat = mat; }
                }
                v.color = ShadedColor(bestMat, n);
            }

            if (vertexCount == vertices.Length) System.Array.Resize(ref vertices, vertices.Length * 2);
            vertices[vertexCount] = v;
            return vertexCount++;
        }

        /// <summary>
        /// 조명이 없는 씬이라(SPEC 9장) 법선으로 음영을 정점 색에 굽는다. 옛 블록 면 음영(위 1.00 / 아래 0.42 /
        /// ±x 0.78 / ±z 0.62)을 법선의 연속 함수로 이은 것이다 — 이 값들이 **화면에서** 그 비율로 보이도록
        /// <see cref="ShadeGamma"/> 로 거듭제곱해서 돌려준다 (위 "색" 절 1: 안 그러면 화면에서는 1.00 / 0.67 / 0.89 / 0.80 으로 눌린다).
        /// </summary>
        public static float Shade(Vector3 n)
        {
            float s = 0.70f + 0.30f * n.y + 0.08f * (n.x * n.x - n.z * n.z);
            s = s < 0.30f ? 0.30f : (s > 1f ? 1f : s);
            return Mathf.Pow(s, ShadeGamma);
        }

        /// <summary>재질 색 x 법선 음영 — 정점 색 하나(부드러운 방식은 정점마다, 플랫 방식은 면마다 하나).</summary>
        public static Color32 ShadedColor(int material, Vector3 normal)
        {
            Color32 col = MaterialColor[material];
            float shade = Shade(normal);
            return new Color32(ToByte(col.r * shade), ToByte(col.g * shade), ToByte(col.b * shade), 255);
        }

        static byte ToByte(float v) => (byte)(v < 0f ? 0 : (v > 255f ? 255 : v + 0.5f));

        // ── 면 ──

        /// <summary>
        /// 사각형 하나. 네 셀을 모서리 둘레 순서로 받는다. lowerSolid 면 바깥(공기)이 +축 쪽이라 이 순서가 앞면이고,
        /// 아니면 뒤집는다. 짧은 대각선으로 갈라 얇은 삼각형을 줄이고, 면적 0 에 가까운 삼각형은 버린다
        /// (콜라이더 쿠킹이 면적 0 삼각형에 경고를 낸다).
        /// </summary>
        void EmitQuad(int ax, int ay, int az, int bx, int by, int bz,
                      int cx, int cy, int cz, int dx, int dy, int dz, bool lowerSolid)
        {
            int va = cellVertex[(ay * C + az) * C + ax];
            int vb = cellVertex[(by * C + bz) * C + bx];
            int vc = cellVertex[(cy * C + cz) * C + cx];
            int vd = cellVertex[(dy * C + dz) * C + dx];
            if (va < 0 || vb < 0 || vc < 0 || vd < 0) return;   // 정상이면 없다. 안전장치.

            if (!lowerSolid)
            {
                // 뒤집기: a,d,c,b 순서
                int t = vb; vb = vd; vd = t;
            }

            Vector3 pa = vertices[va].position, pb = vertices[vb].position;
            Vector3 pc = vertices[vc].position, pd = vertices[vd].position;

            if ((pa - pc).sqrMagnitude <= (pb - pd).sqrMagnitude)
            {
                AddTriangle(va, vb, vc);
                AddTriangle(va, vc, vd);
            }
            else
            {
                AddTriangle(vb, vc, vd);
                AddTriangle(vb, vd, va);
            }
        }

        const float MinTriangleAreaSqr = 1e-10f;   // (m^2)^2 — 한 변 0.5m 삼각형 면적(0.125)의 1e-9 배

        void AddTriangle(int a, int b, int c)
        {
            Vector3 pa = vertices[a].position;
            Vector3 cross = Vector3.Cross(vertices[b].position - pa, vertices[c].position - pa);
            float areaSqr = cross.sqrMagnitude;
            if (areaSqr < MinTriangleAreaSqr * 4f) return;

            if (indexCount + 3 > indices.Length) System.Array.Resize(ref indices, indices.Length * 2);
            indices[indexCount++] = a;
            indices[indexCount++] = b;
            indices[indexCount++] = c;

            if (flat) EmitFlatTriangle(a, b, c, cross / Mathf.Sqrt(areaSqr));
        }

        /// <summary>
        /// 플랫 방식의 삼각형 하나: 정점 3개를 따로 내보낸다. 위치는 셀 정점을 그대로 복사하고(비트까지 같다), 법선은 면 법선, 색은 이 사각형의
        /// 재질(<see cref="quadMat"/>)을 면 법선으로 음영한 것 하나 — 세 정점이 같은 색이라 삼각형 안에서 밝기가 변하지 않는다.
        /// </summary>
        void EmitFlatTriangle(int a, int b, int c, Vector3 faceNormal)
        {
            if (flatCount + 3 > flatVertices.Length) System.Array.Resize(ref flatVertices, flatVertices.Length * 2);

            Color32 color = ShadedColor(quadMat, faceNormal);
            flatVertices[flatCount++] = new Vertex { position = vertices[a].position, normal = faceNormal, color = color };
            flatVertices[flatCount++] = new Vertex { position = vertices[b].position, normal = faceNormal, color = color };
            flatVertices[flatCount++] = new Vertex { position = vertices[c].position, normal = faceNormal, color = color };
        }

        /// <summary>꼭짓점 8개 밀도를 번호로 읽는 작은 값 묶음.</summary>
        struct Span8
        {
            int v0, v1, v2, v3, v4, v5, v6, v7;

            public void Set(int a0, int a1, int a2, int a3, int a4, int a5, int a6, int a7)
            {
                v0 = a0; v1 = a1; v2 = a2; v3 = a3; v4 = a4; v5 = a5; v6 = a6; v7 = a7;
            }

            public int this[int i]
            {
                get
                {
                    switch (i)
                    {
                        case 0: return v0;
                        case 1: return v1;
                        case 2: return v2;
                        case 3: return v3;
                        case 4: return v4;
                        case 5: return v5;
                        case 6: return v6;
                        default: return v7;
                    }
                }
            }
        }
    }
}
