using UnityEngine;
using UnityEngine.Rendering;

namespace ProjectMine.Voxel
{
    /// <summary>
    /// 밀도 장의 한 구역(표본 16^3 = 8m^3)이 소유한 렌더 메쉬와 콜라이더.
    ///
    /// 데이터(밀도·재질)는 청크가 아니라 <see cref="DensityField"/> 한 곳에 있고, 청크는 "이 구역의 표면" 만 맡는다.
    /// 그래서 청크 경계를 넘는 깎기도 데이터는 한 번만 쓰고, 영향받은 청크의 메쉬만 다시 만든다.
    ///
    /// GameObject 는 표면이 처음 생길 때 만든다. 맨 처음 지형은 맵 위쪽 한 겹(약 64개)과 입구 트렌치만 표면이 있고
    /// 나머지 약 450개는 통째로 고체라 오브젝트가 필요 없다 — 월드를 만들 때마다 512개를 만들고 부수는 비용을 아낀다.
    /// </summary>
    public class Chunk
    {
        public const int Size = WorldSettings.ChunkSamples;

        /// <summary>청크 인덱스 (표본 인덱스 / 16). x,y,z 모두 0~7. y 는 맨 아래가 0 이다(월드 y 와 부호가 다르다).</summary>
        public readonly Vector3Int Coord;

        /// <summary>청크 최소 모서리의 월드 좌표.</summary>
        public readonly Vector3 Origin;

        public GameObject GameObject { get; private set; }
        public bool Dirty { get; private set; }

        /// <summary>직전 재생성에서 이 청크가 낸 삼각형 수. 0 이면 표면이 없다(전부 고체이거나 전부 공기).</summary>
        public int TriangleCount { get; private set; }

        public int VertexCount { get; private set; }

        public bool HasSurface => TriangleCount > 0;

        Mesh mesh;
        Mesh colliderMesh;   // 플랫 음영일 때만: 정점을 공유하는 위치만의 콜라이더용 메쉬 (SurfaceNetsMesher.FlatShading)
        MeshFilter meshFilter;
        MeshRenderer meshRenderer;
        MeshCollider meshCollider;

        public Chunk(Vector3Int coord)
        {
            Coord = coord;
            Origin = new Vector3(
                coord.x * WorldSettings.ChunkMeters,
                WorldSettings.MinY + coord.y * WorldSettings.ChunkMeters,
                coord.z * WorldSettings.ChunkMeters);
        }

        public void MarkDirty() => Dirty = true;

        void EnsureGameObject(Transform parent, Material material)
        {
            if (GameObject != null) return;

            GameObject = new GameObject($"Chunk_{Coord.x}_{Coord.y}_{Coord.z}");
            GameObject.transform.SetParent(parent, false);
            GameObject.transform.localPosition = Origin;

            mesh = new Mesh { name = GameObject.name };
            mesh.MarkDynamic();   // 자주 다시 올리는 메쉬 — 드라이버에 맡기는 버퍼를 갱신용으로 잡는다

            meshFilter = GameObject.AddComponent<MeshFilter>();
            meshFilter.sharedMesh = mesh;

            meshRenderer = GameObject.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterial = material;
            meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;

            meshCollider = GameObject.AddComponent<MeshCollider>();
            // AddComponent 는 같은 오브젝트의 MeshFilter 메쉬를 자동으로 물어버린다. 비어 있는 메쉬를 쿠킹하면
            // 에러가 나므로 먼저 뗀다.
            meshCollider.sharedMesh = null;
            // 쿠킹하는 메쉬는 항상 인덱스를 공유하는 Surface Nets 메쉬(부드러운 방식의 렌더 메쉬, 플랫이면 따로 올린 콜라이더용 메쉬)라
            // 정점 용접(WeldColocatedVertices)은 필요 없고(이미 하나다), 면적 0 삼각형은 만들 때 버린다.
            // 플랫 렌더 메쉬(정점 복제)를 그대로 쿠킹하게 바꾸려면 Weld 플래그가 반드시 있어야 한다 — 없으면 내부 모서리 유령 접촉이 늘어 걷기가 나빠진다.
            meshCollider.cookingOptions = MeshColliderCookingOptions.UseFastMidphase;
        }

        /// <summary>
        /// 메쉬 생성기의 직전 결과를 이 청크에 반영한다. 표면이 없어졌으면 메쉬와 콜라이더를 비운다.
        /// Dirty 해제도 여기서 한다.
        /// </summary>
        public void Apply(SurfaceNetsMesher mesher, bool hasSurface, Transform parent, Material material)
        {
            Dirty = false;

            if (!hasSurface)
            {
                TriangleCount = 0;
                VertexCount = 0;
                if (GameObject != null)
                {
                    meshCollider.sharedMesh = null;
                    mesh.Clear();
                    if (colliderMesh != null) colliderMesh.Clear();
                    GameObject.SetActive(false);
                }
                return;
            }

            EnsureGameObject(parent, material);
            if (!GameObject.activeSelf) GameObject.SetActive(true);

            mesher.Upload(mesh);
            TriangleCount = mesher.TriangleCount;
            VertexCount = mesher.VertexCount;

            // 콜라이더는 sharedMesh 를 다시 대입해야 물리 표현이 재생성된다 (같은 프레임 안이라 틈이 없다).
            // 플랫 음영이면 렌더 메쉬(정점 복제) 대신 정점을 공유하는 콜라이더용 메쉬를 올려 쿠킹한다 — 그 업로드도 콜라이더 비용으로 센다.
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Mesh cooked = mesh;
            if (mesher.NeedsSeparateColliderMesh)
            {
                if (colliderMesh == null) colliderMesh = new Mesh { name = GameObject.name + "_collider" };
                mesher.UploadCollision(colliderMesh);
                cooked = colliderMesh;
            }
            else if (colliderMesh != null) colliderMesh.Clear();   // 플랫 → 부드러움으로 바뀐 경우 옛 콜라이더 메쉬를 비운다
            meshCollider.sharedMesh = null;
            meshCollider.sharedMesh = cooked;
            ColliderTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        }

        /// <summary>콜라이더 쿠킹에 쓴 누적 시간(Stopwatch tick). VoxelWorld.FlushDirtyChunks 가 한 번의 Flush 안에서만 쓴다.</summary>
        public static long ColliderTicks { get; private set; }

        public static void ResetTimers() => ColliderTicks = 0;

        /// <summary>
        /// 런타임에 만든 Mesh 는 GameObject 를 지워도 같이 사라지지 않는다.
        /// 월드를 여러 번 만드는 테스트에서 이게 쌓이면 메모리가 터진다.
        /// </summary>
        public void Dispose()
        {
            if (mesh != null)
            {
                if (Application.isPlaying) Object.Destroy(mesh);
                else Object.DestroyImmediate(mesh);
            }
            if (colliderMesh != null)
            {
                if (Application.isPlaying) Object.Destroy(colliderMesh);
                else Object.DestroyImmediate(colliderMesh);
            }
            mesh = null;
            colliderMesh = null;
            meshFilter = null;
            meshRenderer = null;
            meshCollider = null;
            GameObject = null;
            TriangleCount = 0;
            VertexCount = 0;
        }

        /// <summary>이 청크의 콜라이더가 쿠킹 영향(정점 수 등)으로 비어 있지 않은가. 테스트용.</summary>
        public MeshCollider Collider => meshCollider;

        /// <summary>플랫 음영일 때 콜라이더가 쿠킹하는 정점 공유 메쉬. 부드러운 방식이거나 아직 없으면 null. 테스트용.</summary>
        public Mesh ColliderMesh => colliderMesh;
    }
}
