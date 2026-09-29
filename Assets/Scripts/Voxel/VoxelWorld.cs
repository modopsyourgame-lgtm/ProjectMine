using System.Collections.Generic;
using UnityEngine;

namespace ProjectMine.Voxel
{
    /// <summary>
    /// 복셀 지형 전체. SPEC 3장 + 17장(2e-1): 1블록 = 1m^3, 청크 16x16x16, 맵 64x64x깊이64.
    ///
    /// 굴착은 SetBlock -> 청크 Dirty 표시 -> 프레임 끝에 Dirty 청크만 재생성 순서로 흐른다.
    /// 한 프레임에 100블록을 부숴도 청크당 메쉬 재생성은 최대 1회다.
    /// </summary>
    public class VoxelWorld : MonoBehaviour
    {
        [Tooltip("생성 직후 청크 수 / 지층 좌표를 콘솔에 출력한다.")]
        public bool logStatsOnGenerate = true;

        [Tooltip("광석 배치 시드. 같은 시드는 항상 같은 지형을 만든다.")]
        public int seed = 20260902;

        readonly Dictionary<Vector3Int, Chunk> chunks = new Dictionary<Vector3Int, Chunk>();
        readonly List<Chunk> dirtyChunks = new List<Chunk>();
        readonly ChunkMesher mesher = new ChunkMesher();

        Material material;
        Transform chunkRoot;

        public int ChunkCount => chunks.Count;
        public IReadOnlyCollection<Chunk> Chunks => chunks.Values;

        /// <summary>
        /// 손으로 놓은 광맥의 원점 → 종류.
        ///
        /// 자연 생성 광맥은 좌표 해시가 답을 주지만(VeinDistribution), 치트로 놓은 것은
        /// 해시가 모른다. 그래서 블록만 바꿔 놓으면 눈에는 보이는데 추출기를 못 얹는다.
        /// 조회를 여기로 모아 "해시가 모르면 이 표를 본다" 로 만든다.
        /// </summary>
        readonly Dictionary<Vector3Int, BlockType> veinOverrides = new Dictionary<Vector3Int, BlockType>();

        public int VeinOverrideCount => veinOverrides.Count;

        /// <summary>직전 FlushDirtyChunks 에서 실제로 다시 만든 청크 수. 성능 로그용.</summary>
        public int LastRebuiltChunkCount { get; private set; }

        /// <summary>
        /// 지금까지 재생성한 청크 누적 수.
        /// LateUpdate 가 매 프레임 Flush 를 부르기 때문에 LastRebuiltChunkCount 는 다음 프레임에 0으로 덮인다.
        /// 프레임을 넘겨서 확인해야 하는 측정에는 이 누적값의 차이를 써야 한다.
        /// </summary>
        public int TotalRebuiltChunks { get; private set; }

        public void Generate()
        {
            Clear();

            chunkRoot = new GameObject("Chunks").transform;
            chunkRoot.SetParent(transform, false);

            material = VoxelMaterial.Create();

            for (int cy = WorldSettings.MinChunkY; cy <= -1; cy++)
            for (int cz = 0; cz < WorldSettings.ChunksZ; cz++)
            for (int cx = 0; cx < WorldSettings.ChunksX; cx++)
            {
                var coord = new Vector3Int(cx, cy, cz);
                var chunk = new Chunk(coord);
                FillChunk(chunk, seed);
                chunks.Add(coord, chunk);
            }

            foreach (var chunk in chunks.Values)
            {
                chunk.EnsureGameObject(chunkRoot, material);
                MarkDirty(chunk);
            }

            FlushDirtyChunks();
            BuildBoundaryCage();

            if (logStatsOnGenerate) LogStats();
        }

        static void FillChunk(Chunk chunk, int seed)
        {
            Vector3Int origin = chunk.Origin;
            for (int ly = 0; ly < Chunk.Size; ly++)
            {
                int wy = origin.y + ly;
                if (wy < WorldSettings.MinY || wy >= WorldSettings.MaxYExclusive) continue;

                int depth = WorldSettings.DepthOf(wy);
                BlockType stratum = WorldSettings.BlockAtDepth(depth);
                if (!BlockDatabase.IsSolid(stratum)) continue;

                // 암반층은 광석을 품지 않는다. 그런 층은 좌표 해시를 아예 돌리지 않는다.
                bool hostsOre = OreDistribution.CanHostOre(stratum);

                for (int lz = 0; lz < Chunk.Size; lz++)
                {
                    int wz = origin.z + lz;
                    if (wz < 0 || wz >= WorldSettings.SizeZ) continue;

                    for (int lx = 0; lx < Chunk.Size; lx++)
                    {
                        int wx = origin.x + lx;
                        if (wx < 0 || wx >= WorldSettings.SizeX) continue;

                        BlockType type = stratum;
                        if (hostsOre)
                        {
                            // 광맥이 먼저다. PristineBlockAt 과 같은 순서여야 세이브가 어긋나지 않는다.
                            BlockType vein = VeinDistribution.VeinAt(wx, wy, wz, seed);
                            if (vein != BlockType.Air) type = vein;
                            else
                            {
                                BlockType ore = OreDistribution.Roll(wx, wy, wz, depth, seed);
                                if (ore != BlockType.Air) type = ore;
                            }
                        }
                        chunk.SetLocal(lx, ly, lz, type);
                    }
                }
            }
        }

        /// <summary>
        /// 아무도 파지 않은 상태에서 이 좌표에 무엇이 있어야 하는가.
        ///
        /// 세이브가 "변경된 칸"만 기록할 수 있는 근거다. 생성이 (좌표, 시드) 만의 결정론적 함수라
        /// 초기 상태는 언제든 다시 만들 수 있고, 저장할 것은 그 차이뿐이다.
        /// FillChunk 와 같은 규칙을 써야 하므로 여기 한 곳만 두고 양쪽이 함께 쓴다.
        /// </summary>
        // --- 광맥 조회 ---

        /// <summary>
        /// 이 좌표를 품은 광맥의 원점. 자연 생성이든 손으로 놓은 것이든 여기로 물어본다.
        ///
        /// **게임 코드는 VeinDistribution.TryGetVeinOrigin 을 직접 부르면 안 된다.**
        /// 그건 좌표 해시만 보므로 치트로 놓은 광맥을 모른다.
        /// </summary>
        public bool TryGetVeinOriginAt(int x, int y, int z, out Vector3Int origin, out BlockType type)
        {
            if (VeinDistribution.TryGetVeinOrigin(x, y, z, seed, out origin, out type)) return true;

            // 손으로 놓은 것. 덩어리가 VeinSize 라 원점 후보는 각 축에서 VeinSize 칸뿐이다.
            for (int dy = 0; dy < VeinDistribution.VeinSize; dy++)
            for (int dz = 0; dz < VeinDistribution.VeinSize; dz++)
            for (int dx = 0; dx < VeinDistribution.VeinSize; dx++)
            {
                var candidate = new Vector3Int(x - dx, y - dy, z - dz);
                if (veinOverrides.TryGetValue(candidate, out var t))
                {
                    origin = candidate;
                    type = t;
                    return true;
                }
            }

            origin = default;
            type = BlockType.Air;
            return false;
        }

        /// <summary>
        /// 3x3x3 광맥을 손으로 놓는다. 이미 광맥이 있거나 범위를 벗어나면 false.
        /// 블록을 바꾸고 원점을 등록까지 해야 추출기를 얹을 수 있다.
        /// </summary>
        public bool PlaceVein(Vector3Int origin, BlockType veinType)
        {
            if (!VeinDistribution.IsVein(veinType)) return false;

            for (int dy = 0; dy < VeinDistribution.VeinSize; dy++)
            for (int dz = 0; dz < VeinDistribution.VeinSize; dz++)
            for (int dx = 0; dx < VeinDistribution.VeinSize; dx++)
            {
                int wx = origin.x + dx, wy = origin.y + dy, wz = origin.z + dz;
                if (wx < 0 || wx >= WorldSettings.SizeX) return false;
                if (wz < 0 || wz >= WorldSettings.SizeZ) return false;
                if (wy < WorldSettings.MinY || wy >= WorldSettings.MaxYExclusive) return false;

                // 이미 광맥이면 겹치는 것이므로 그만둔다 (자연 생성과 겹칠 수 있다).
                if (VeinDistribution.IsVein(GetBlock(wx, wy, wz))) return false;
            }

            for (int dy = 0; dy < VeinDistribution.VeinSize; dy++)
            for (int dz = 0; dz < VeinDistribution.VeinSize; dz++)
            for (int dx = 0; dx < VeinDistribution.VeinSize; dx++)
                SetBlock(origin.x + dx, origin.y + dy, origin.z + dz, veinType);

            veinOverrides[origin] = veinType;
            return true;
        }

        /// <summary>
        /// 월드를 훑어 "블록은 광맥인데 해시는 모르는" 덩어리를 다시 등록한다.
        ///
        /// **세이브 복원 뒤에 반드시 불러야 한다.** 손으로 놓은 광맥의 블록은 복셀 델타에
        /// 저장되므로 불러오면 살아나지만, 원점 표는 런타임 전용이라 사라진다.
        /// 그대로 두면 광맥은 보이는데 추출기를 새로 못 얹는 상태가 된다 —
        /// 이미 붙어 있던 추출기는 저장된 원점으로 복원되므로, 눈에 더 안 띄고 더 나쁘다.
        /// 표를 저장하는 대신 지형에서 되짚는 쪽을 골랐다. 세이브 형식이 안 늘어난다.
        /// </summary>
        public int RebuildVeinOverrides()
        {
            veinOverrides.Clear();
            var seen = new HashSet<Vector3Int>();
            int found = 0;

            for (int y = WorldSettings.MinY; y < WorldSettings.MaxYExclusive; y++)
            for (int z = 0; z < WorldSettings.SizeZ; z++)
            for (int x = 0; x < WorldSettings.SizeX; x++)
            {
                var block = GetBlock(x, y, z);
                if (!VeinDistribution.IsVein(block)) continue;
                if (VeinDistribution.TryGetVeinOrigin(x, y, z, seed, out _, out _)) continue;   // 자연 생성
                if (seen.Contains(new Vector3Int(x, y, z))) continue;

                // 훑는 순서(y→z→x 오름차순)상 가장 먼저 만나는 칸이 곧 덩어리의 원점이다.
                var origin = new Vector3Int(x, y, z);
                veinOverrides[origin] = block;
                found++;

                for (int dy = 0; dy < VeinDistribution.VeinSize; dy++)
                for (int dz = 0; dz < VeinDistribution.VeinSize; dz++)
                for (int dx = 0; dx < VeinDistribution.VeinSize; dx++)
                    seen.Add(new Vector3Int(x + dx, y + dy, z + dz));
            }

            if (found > 0) Debug.Log($"[복셀] 손으로 놓은 광맥 {found}개를 지형에서 되짚어 등록했다");
            return found;
        }

        public static BlockType PristineBlockAt(int wx, int wy, int wz, int seed)
        {
            if (wy < WorldSettings.MinY || wy >= WorldSettings.MaxYExclusive) return BlockType.Air;
            if (wx < 0 || wx >= WorldSettings.SizeX) return BlockType.Air;
            if (wz < 0 || wz >= WorldSettings.SizeZ) return BlockType.Air;

            int depth = WorldSettings.DepthOf(wy);
            BlockType stratum = WorldSettings.BlockAtDepth(depth);
            if (!BlockDatabase.IsSolid(stratum)) return BlockType.Air;

            if (OreDistribution.CanHostOre(stratum))
            {
                // 광맥이 먼저다. 흩뿌려진 광석보다 우선해서 덩어리를 온전히 유지한다.
                BlockType vein = VeinDistribution.VeinAt(wx, wy, wz, seed);
                if (vein != BlockType.Air) return vein;

                BlockType ore = OreDistribution.Roll(wx, wy, wz, depth, seed);
                if (ore != BlockType.Air) return ore;
            }
            return stratum;
        }

        public void Clear()
        {
            foreach (var chunk in chunks.Values)
            {
                // Mesh 는 GameObject 와 별개의 에셋이라 따로 지워야 한다.
                chunk.Dispose();
                if (chunk.GameObject == null) continue;
                if (Application.isPlaying) Destroy(chunk.GameObject);
                else DestroyImmediate(chunk.GameObject);
            }
            chunks.Clear();
            dirtyChunks.Clear();

            if (material != null)
            {
                if (Application.isPlaying) Destroy(material);
                else DestroyImmediate(material);
                material = null;
            }
        }

        void OnDestroy() => Clear();

        // --- 블록 접근 ---

        public static Vector3Int ToChunkCoord(int x, int y, int z) => new Vector3Int(
            WorldSettings.FloorDiv(x, Chunk.Size),
            WorldSettings.FloorDiv(y, Chunk.Size),
            WorldSettings.FloorDiv(z, Chunk.Size));

        /// <summary>맵 밖은 공기로 취급한다. 덕분에 맵 외곽면이 정상적으로 메쉬로 만들어진다.</summary>
        public BlockType GetBlock(int x, int y, int z)
        {
            if (!WorldSettings.InBounds(x, y, z)) return BlockType.Air;
            if (!chunks.TryGetValue(ToChunkCoord(x, y, z), out var chunk)) return BlockType.Air;
            return chunk.GetLocal(
                WorldSettings.Mod(x, Chunk.Size),
                WorldSettings.Mod(y, Chunk.Size),
                WorldSettings.Mod(z, Chunk.Size));
        }

        public BlockType GetBlock(Vector3Int p) => GetBlock(p.x, p.y, p.z);

        /// <summary>없으면 null. 메쉬 생성기가 이웃 청크를 한 번만 잡아두려고 쓴다.</summary>
        public Chunk GetChunk(Vector3Int coord) => chunks.TryGetValue(coord, out var c) ? c : null;

        public bool SetBlock(int x, int y, int z, BlockType type)
        {
            if (!WorldSettings.InBounds(x, y, z)) return false;
            if (!chunks.TryGetValue(ToChunkCoord(x, y, z), out var chunk)) return false;

            int lx = WorldSettings.Mod(x, Chunk.Size);
            int ly = WorldSettings.Mod(y, Chunk.Size);
            int lz = WorldSettings.Mod(z, Chunk.Size);

            if (chunk.GetLocal(lx, ly, lz) == type) return false;

            chunk.SetLocal(lx, ly, lz, type);
            MarkDirty(chunk);

            // 청크 경계 블록이면 옆 청크의 면 컬링 결과도 바뀐다.
            if (lx == 0) MarkDirtyAt(x - 1, y, z);
            else if (lx == Chunk.Size - 1) MarkDirtyAt(x + 1, y, z);
            if (ly == 0) MarkDirtyAt(x, y - 1, z);
            else if (ly == Chunk.Size - 1) MarkDirtyAt(x, y + 1, z);
            if (lz == 0) MarkDirtyAt(x, y, z - 1);
            else if (lz == Chunk.Size - 1) MarkDirtyAt(x, y, z + 1);

            return true;
        }

        public bool SetBlock(Vector3Int p, BlockType type) => SetBlock(p.x, p.y, p.z, type);

        void MarkDirtyAt(int x, int y, int z)
        {
            if (chunks.TryGetValue(ToChunkCoord(x, y, z), out var chunk)) MarkDirty(chunk);
        }

        void MarkDirty(Chunk chunk)
        {
            if (chunk.Dirty) return;
            chunk.MarkDirty();
            dirtyChunks.Add(chunk);
        }

        void LateUpdate() => FlushDirtyChunks();

        /// <summary>Dirty 청크를 전부 재생성한다. 테스트에서 결정론적으로 호출하려고 public.</summary>
        public int FlushDirtyChunks()
        {
            LastRebuiltChunkCount = dirtyChunks.Count;
            if (dirtyChunks.Count == 0) return 0;
            TotalRebuiltChunks += dirtyChunks.Count;

            for (int i = 0; i < dirtyChunks.Count; i++)
                dirtyChunks[i].Rebuild(mesher, this);

            dirtyChunks.Clear();
            return LastRebuiltChunkCount;
        }

        // --- 맵 경계 ---

        /// <summary>
        /// 맵 밖으로 걸어 나가지 못하게 보이지 않는 벽/바닥을 세운다.
        /// 블록으로 만들면 SPEC 의 64x64 굴착 가능 범위가 줄어들어서 콜라이더로만 처리한다.
        ///
        /// 벽 윗면은 지표(y=0)에서 끊는다. 그 위로 올리면 지상 구역(SPEC 2장)에서
        /// 광산 위로 걸어 들어올 수 없게 된다. 지하에 가두는 게 목적이므로 이걸로 충분하다.
        /// </summary>
        void BuildBoundaryCage()
        {
            var root = new GameObject("Boundary").transform;
            root.SetParent(transform, false);

            const float t = 1f;
            float h = WorldSettings.Depth + 2f;              // y = -42 ~ 0
            float cy = -WorldSettings.Depth * 0.5f - 1f;
            float sx = WorldSettings.SizeX;
            float sz = WorldSettings.SizeZ;

            AddWall(root, "XMin", new Vector3(-t * 0.5f, cy, sz * 0.5f), new Vector3(t, h, sz + t * 2));
            AddWall(root, "XMax", new Vector3(sx + t * 0.5f, cy, sz * 0.5f), new Vector3(t, h, sz + t * 2));
            AddWall(root, "ZMin", new Vector3(sx * 0.5f, cy, -t * 0.5f), new Vector3(sx + t * 2, h, t));
            AddWall(root, "ZMax", new Vector3(sx * 0.5f, cy, sz + t * 0.5f), new Vector3(sx + t * 2, h, t));
            AddWall(root, "Bottom", new Vector3(sx * 0.5f, WorldSettings.MinY - t * 0.5f, sz * 0.5f), new Vector3(sx, t, sz));
        }

        static void AddWall(Transform parent, string name, Vector3 center, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.AddComponent<BoxCollider>().size = size;
        }

        // --- 검증 로그 ---

        public void LogStats()
        {
            int expected = WorldSettings.TotalChunks;
            Debug.Log($"[VoxelWorld] 맵 {WorldSettings.SizeX}x{WorldSettings.SizeZ}x깊이{WorldSettings.Depth}, " +
                      $"청크 {WorldSettings.ChunkSize}^3 -> 청크 그리드 {WorldSettings.ChunksX}x{WorldSettings.ChunksY}x{WorldSettings.ChunksZ} " +
                      $"= 예상 {expected}개 / 실제 {ChunkCount}개 " +
                      $"({(ChunkCount == expected ? "일치" : "불일치")})");

            Debug.Log($"[VoxelWorld] 총 블록 {WorldSettings.TotalBlocks:N0}개, 고체 {CountSolid():N0}개");

            foreach (var line in WorldDiagnostics.DescribeStrata(this))
                Debug.Log(line);

            Debug.Log(WorldDiagnostics.DescribeOreDistribution(this));
        }

        public int CountSolid()
        {
            int n = 0;
            foreach (var chunk in chunks.Values) n += chunk.SolidCount;
            return n;
        }
    }
}
