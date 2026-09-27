using UnityEngine;
using UnityEngine.Rendering;

namespace ProjectMine.Voxel
{
    /// <summary>
    /// SPEC 3장 "청크 단위: 16x16x16".
    /// 블록 데이터 + 렌더 메쉬 + 콜라이더를 한 덩어리로 소유한다.
    /// 굴착이 일어나면 Dirty 만 세우고, 실제 메쉬 재생성은 프레임 끝에 한 번만 한다.
    /// (100블록을 한 프레임에 부숴도 청크당 재생성은 1회다)
    /// </summary>
    public class Chunk
    {
        public const int Size = WorldSettings.ChunkSize;
        const int Volume = Size * Size * Size;

        public readonly Vector3Int Coord;     // 청크 좌표 (블록좌표 / 16, 내림)
        public readonly Vector3Int Origin;    // 이 청크의 최소 블록 좌표

        readonly BlockType[] blocks = new BlockType[Volume];

        public GameObject GameObject { get; private set; }
        public bool Dirty { get; private set; }

        Mesh mesh;
        MeshFilter meshFilter;
        MeshCollider meshCollider;

        /// <summary>공기가 아닌 블록 수. 0이면 메쉬/콜라이더를 만들 필요가 없다.</summary>
        public int SolidCount { get; private set; }

        /// <summary>16^3 전부가 고체인가. 메쉬 생성기가 "완전히 묻힌 청크" 를 건너뛰는 데 쓴다.</summary>
        public bool IsFull => SolidCount == Volume;

        /// <summary>메쉬 생성기 전용 직통 접근. 청크당 수만 번 읽히는 경로라 프로퍼티 호출을 피한다.</summary>
        internal BlockType[] RawBlocks => blocks;

        public Chunk(Vector3Int coord)
        {
            Coord = coord;
            Origin = coord * Size;
        }

        static int Index(int lx, int ly, int lz) => (ly * Size + lz) * Size + lx;

        public BlockType GetLocal(int lx, int ly, int lz) => blocks[Index(lx, ly, lz)];

        public void SetLocal(int lx, int ly, int lz, BlockType type)
        {
            int i = Index(lx, ly, lz);
            BlockType prev = blocks[i];
            if (prev == type) return;
            if (BlockDatabase.IsSolid(prev)) SolidCount--;
            if (BlockDatabase.IsSolid(type)) SolidCount++;
            blocks[i] = type;
        }

        public void MarkDirty() => Dirty = true;

        public void EnsureGameObject(Transform parent, Material material)
        {
            if (GameObject != null) return;

            GameObject = new GameObject($"Chunk_{Coord.x}_{Coord.y}_{Coord.z}");
            GameObject.transform.SetParent(parent, false);
            GameObject.transform.localPosition = Origin;

            mesh = new Mesh { name = GameObject.name, indexFormat = IndexFormat.UInt32 };
            // 청크 하나에 최대 4096블록 x 6면 x 4정점 = 98,304 정점 -> 16bit 인덱스로는 부족하다.

            meshFilter = GameObject.AddComponent<MeshFilter>();
            meshFilter.sharedMesh = mesh;

            var renderer = GameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            meshCollider = GameObject.AddComponent<MeshCollider>();
            // AddComponent 는 같은 오브젝트의 MeshFilter 메쉬를 자동으로 물어버린다.
            // 아직 비어 있는 메쉬라 그대로 두면 쿠킹 시점에 에러가 난다. 먼저 떼어낸다.
            meshCollider.sharedMesh = null;
            // 복셀 메쉬는 이미 정리된 형태고 면마다 정점이 따로라 메쉬 클리닝/정점 용접이 순수 낭비다.
            // 기본값에서 이 둘을 빼면 콜라이더 쿠킹 비용이 눈에 띄게 줄어든다.
            meshCollider.cookingOptions = MeshColliderCookingOptions.UseFastMidphase;
        }

        /// <summary>
        /// 런타임에 만든 Mesh 는 GameObject 를 지워도 같이 사라지지 않는다.
        /// 월드를 여러 번 만드는 테스트에서 이게 쌓이면 메모리가 터진다.
        /// </summary>
        public void Dispose()
        {
            if (mesh == null) return;
            if (Application.isPlaying) Object.Destroy(mesh);
            else Object.DestroyImmediate(mesh);
            mesh = null;
            meshFilter = null;
            meshCollider = null;
        }

        /// <summary>메쉬/콜라이더를 다시 만든다. Dirty 해제까지 여기서 처리.</summary>
        public void Rebuild(ChunkMesher mesher, VoxelWorld world)
        {
            Dirty = false;
            if (mesh == null) return;

            mesher.Build(this, world, mesh);

            // 콜라이더는 sharedMesh 를 다시 대입해야 물리 표현이 재생성된다.
            meshCollider.sharedMesh = null;
            if (mesh.vertexCount > 0) meshCollider.sharedMesh = mesh;
        }
    }
}
