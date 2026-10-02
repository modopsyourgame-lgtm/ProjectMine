using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Voxel
{
    /// <summary>
    /// 밀도 지형 전체. B-1 이전에는 1m 블록 복셀이었고, 지금은 0.5m 간격 표본의 밀도(0~1)와 재질이다.
    /// 클래스 이름이 아직 VoxelWorld 인 것은 설치물·테스트 쪽 참조 수십 곳을 B-2 까지 건드리지 않으려는 것이다.
    ///
    /// 구조:
    ///  - <see cref="Field"/>  표본 데이터 (밀도 ushort + 재질 byte). 표면(밀도 0.5 를 지나는 면)이 곧 지형 모양이다.
    ///  - <see cref="Chunk"/>  표본 16^3 구역마다 표면 메쉬 + 콜라이더. 표본이 바뀌면 그 구역이 Dirty 가 되고
    ///                         프레임 끝(LateUpdate)에 Dirty 청크만 다시 만든다.
    ///  - 깎기는 <see cref="TerrainCarver"/> 가 밀도를 줄이고 <see cref="MarkDirtyRange"/> 로 알린다.
    ///
    /// "레거시 칸 API"(GetBlock/SetBlock/CountSolid): 설치물(컨베이어·레일·추출기 …)과 옛 테스트가 1m 칸 단위로 지형을
    /// 묻고 쓴다. B-2 에서 설치물을 새 지형에 맞출 때까지 컴파일과 회귀 검증을 지키려고 남겨 둔 얇은 호환 층이다 —
    /// 1m 칸 하나 = 표본 8개(2x2x2) 의 묶음으로 읽고 쓴다. 새 지형 코드(깎기·조준·세이브)는 이 API 를 쓰지 않는다.
    /// </summary>
    public class VoxelWorld : MonoBehaviour
    {
        [Tooltip("생성 직후 지형 통계를 콘솔에 출력한다.")]
        public bool logStatsOnGenerate = true;

        [Tooltip("지형 생성 시드. 같은 시드는 항상 같은 지형을 만든다.")]
        public int seed = 20260902;

        /// <summary>표본 데이터. 깎기·세이브·조준이 직접 읽고 쓴다.</summary>
        public readonly DensityField Field = new DensityField();

        /// <summary>생성 직후의 밀도 스냅샷. 세이브가 "처음과 다른 표본" 만 저장하는 기준이다.</summary>
        public ushort[] PristineDensity { get; private set; }

        /// <summary>생성 직후의 지형 지문(밀도+재질 해시). 세이브에 넣어 두고 불러올 때 같은 규칙으로 만든 지형인지 대조한다.</summary>
        public uint PristineFingerprint { get; private set; }

        /// <summary>마지막 Generate() 가 걸린 시간 (ms). [지형 데이터 생성 / 메쉬+콜라이더 첫 빌드].</summary>
        public float LastGenerateDataMs { get; private set; }
        public float LastGenerateMeshMs { get; private set; }

        readonly Chunk[] chunks = new Chunk[WorldSettings.TotalChunks];
        readonly List<Chunk> dirtyChunks = new List<Chunk>();
        readonly SurfaceNetsMesher mesher = new SurfaceNetsMesher();

        Material material;
        Transform chunkRoot;
        Transform boundaryRoot;

        public int ChunkCount => chunks.Length;
        public IReadOnlyList<Chunk> Chunks => chunks;

        /// <summary>표면이 있는(= 메쉬 오브젝트가 있는) 청크 수.</summary>
        public int SurfaceChunkCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < chunks.Length; i++)
                    if (chunks[i] != null && chunks[i].HasSurface) n++;
                return n;
            }
        }

        /// <summary>
        /// 손으로 놓은 광맥의 원점 → 종류 (치트 F9 용). 자연 생성 광맥은 좌표 해시가 답을 주지만 치트로 놓은 것은 해시가 모른다.
        /// 조회를 여기로 모아 "해시가 모르면 이 표를 본다" 로 만든다. (B-2 대상: 광맥·추출기)
        /// </summary>
        readonly Dictionary<Vector3Int, BlockType> veinOverrides = new Dictionary<Vector3Int, BlockType>();

        public int VeinOverrideCount => veinOverrides.Count;

        /// <summary>직전 FlushDirtyChunks 에서 실제로 다시 만든 청크 수. 성능 로그용.</summary>
        public int LastRebuiltChunkCount { get; private set; }

        /// <summary>지금까지 재생성한 청크 누적 수. LateUpdate 가 매 프레임 Flush 를 불러 LastRebuiltChunkCount 가 덮이므로 누적값의 차이로 잰다.</summary>
        public int TotalRebuiltChunks { get; private set; }

        /// <summary>직전 Flush 의 시간 분해 (ms): 메쉬 생성 / GPU 업로드 / 콜라이더 쿠킹. 성능 측정용.</summary>
        public float LastFlushMeshMs { get; private set; }
        public float LastFlushUploadMs { get; private set; }
        public float LastFlushColliderMs { get; private set; }

        /// <summary>
        /// 지형이 바뀐 횟수. 깎기·세이브 복원이 올린다. 조준 캐시나 진단이 "지형이 달라졌나" 를 싸게 보는 용도.
        /// </summary>
        public int Revision { get; private set; }

        // ── 생성 ──

        /// <summary>
        /// 시드로 지형을 처음 상태로 만들고 메쉬·콜라이더를 만든다.
        /// <paramref name="afterData"/> 는 데이터 생성과 스냅샷 직후, 메쉬를 만들기 **전에** 불린다 — 세이브 복원이 델타를 여기서 얹으면
        /// 처음 상태 메쉬를 한 번 만들고 버리는 낭비 없이 최종 상태를 한 번에 만든다. 이 콜백에서 예외가 나면 월드는 생성된
        /// 처음 상태(메쉬 없음)로 남는다 — 호출한 쪽이 알아서 되돌려야 한다(세이브는 델타를 미리 검증해 이 경우를 막는다).
        /// </summary>
        public void Generate(System.Action<VoxelWorld> afterData = null)
        {
            Clear();

            var sw = Stopwatch.StartNew();
            TerrainGenerator.Generate(Field, seed);
            PristineDensity ??= new ushort[Field.Density.Length];
            System.Array.Copy(Field.Density, PristineDensity, Field.Density.Length);
            PristineFingerprint = TerrainGenerator.Fingerprint(Field);
            LastGenerateDataMs = (float)sw.Elapsed.TotalMilliseconds;

            afterData?.Invoke(this);

            chunkRoot = new GameObject("Chunks").transform;
            chunkRoot.SetParent(transform, false);
            material ??= VoxelMaterial.Create();

            for (int cy = 0; cy < WorldSettings.ChunksY; cy++)
            for (int cz = 0; cz < WorldSettings.ChunksZ; cz++)
            for (int cx = 0; cx < WorldSettings.ChunksX; cx++)
            {
                var chunk = new Chunk(new Vector3Int(cx, cy, cz));
                chunks[ChunkIndex(cx, cy, cz)] = chunk;
                MarkDirty(chunk);
            }

            sw.Restart();
            FlushDirtyChunks();
            LastGenerateMeshMs = (float)sw.Elapsed.TotalMilliseconds;

            BuildBoundaryCage();
            Revision++;

            if (logStatsOnGenerate) LogStats();
        }

        public static int ChunkIndex(int cx, int cy, int cz) =>
            (cy * WorldSettings.ChunksZ + cz) * WorldSettings.ChunksX + cx;

        public void Clear()
        {
            for (int i = 0; i < chunks.Length; i++)
            {
                var chunk = chunks[i];
                if (chunk == null) continue;

                GameObject go = chunk.GameObject;
                chunk.Dispose();   // Mesh 는 GameObject 와 별개의 에셋이라 따로 지워야 한다
                if (go != null)
                {
                    go.SetActive(false);   // Destroy 는 프레임 끝에 일어난다 — 그 사이 옛 콜라이더가 새것과 겹치지 않게 먼저 끈다
                    if (Application.isPlaying) Destroy(go);
                    else DestroyImmediate(go);
                }
                chunks[i] = null;
            }
            dirtyChunks.Clear();

            DestroyRoot(ref chunkRoot);
            DestroyRoot(ref boundaryRoot);
        }

        void DestroyRoot(ref Transform root)
        {
            if (root == null) return;
            root.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(root.gameObject);
            else DestroyImmediate(root.gameObject);
            root = null;
        }

        void OnDestroy()
        {
            Clear();
            if (material != null)
            {
                if (Application.isPlaying) Destroy(material);
                else DestroyImmediate(material);
                material = null;
            }
        }

        // ── Dirty 관리 / 재생성 ──

        /// <summary>
        /// 표본 범위(양 끝 포함)가 바뀌었음을 알린다. 표본 하나는 자기를 둘러싼 셀 8개의 정점을 바꾸므로, 청크는 자기 구역 바깥으로
        /// 표본 한 칸씩을 더 읽는다 — 그래서 범위를 한 칸 넓혀 걸치는 청크(대각선 이웃 포함)를 전부 Dirty 로 만든다.
        /// 청크 c 가 표본 q 를 읽는 조건은 16c-1 ≤ q ≤ 16c+16 이다 (<see cref="SurfaceNetsMesher"/>).
        /// </summary>
        public void MarkDirtyRange(int i0, int j0, int k0, int i1, int j1, int k1)
        {
            Revision++;
            int cx0 = Mathf.Max(0, WorldSettings.FloorDiv(i0 - 1, Chunk.Size));
            int cy0 = Mathf.Max(0, WorldSettings.FloorDiv(j0 - 1, Chunk.Size));
            int cz0 = Mathf.Max(0, WorldSettings.FloorDiv(k0 - 1, Chunk.Size));
            int cx1 = Mathf.Min(WorldSettings.ChunksX - 1, WorldSettings.FloorDiv(i1 + 1, Chunk.Size));
            int cy1 = Mathf.Min(WorldSettings.ChunksY - 1, WorldSettings.FloorDiv(j1 + 1, Chunk.Size));
            int cz1 = Mathf.Min(WorldSettings.ChunksZ - 1, WorldSettings.FloorDiv(k1 + 1, Chunk.Size));

            for (int cy = cy0; cy <= cy1; cy++)
            for (int cz = cz0; cz <= cz1; cz++)
            for (int cx = cx0; cx <= cx1; cx++)
            {
                var chunk = chunks[ChunkIndex(cx, cy, cz)];
                if (chunk != null) MarkDirty(chunk);
            }
        }

        /// <summary>모든 청크를 Dirty 로 만든다 (세이브 복원 직후 전체 재빌드).</summary>
        public void MarkAllDirty()
        {
            Revision++;
            for (int i = 0; i < chunks.Length; i++)
                if (chunks[i] != null) MarkDirty(chunks[i]);
        }

        void MarkDirty(Chunk chunk)
        {
            if (chunk.Dirty) return;
            chunk.MarkDirty();
            dirtyChunks.Add(chunk);
        }

        void LateUpdate() => FlushDirtyChunks();

        /// <summary>Dirty 청크를 전부 다시 만든다. 테스트에서 결정론적으로 호출하려고 public. 반환은 다시 만든 청크 수.</summary>
        public int FlushDirtyChunks()
        {
            LastRebuiltChunkCount = dirtyChunks.Count;
            if (dirtyChunks.Count == 0)
            {
                LastFlushMeshMs = LastFlushUploadMs = LastFlushColliderMs = 0f;
                return 0;
            }
            TotalRebuiltChunks += dirtyChunks.Count;

            long meshTicks = 0, applyTicks = 0;
            Chunk.ResetTimers();
            for (int i = 0; i < dirtyChunks.Count; i++)
            {
                Chunk chunk = dirtyChunks[i];
                long t0 = Stopwatch.GetTimestamp();
                bool surface = mesher.Build(Field, chunk.Coord.x, chunk.Coord.y, chunk.Coord.z);
                long t1 = Stopwatch.GetTimestamp();
                chunk.Apply(mesher, surface, chunkRoot, material);
                long t2 = Stopwatch.GetTimestamp();
                meshTicks += t1 - t0;
                applyTicks += t2 - t1;
            }
            dirtyChunks.Clear();

            float toMs = 1000f / Stopwatch.Frequency;
            LastFlushMeshMs = meshTicks * toMs;
            LastFlushColliderMs = Chunk.ColliderTicks * toMs;
            LastFlushUploadMs = applyTicks * toMs - LastFlushColliderMs;
            return LastRebuiltChunkCount;
        }

        // ── 청크 조회 ──

        /// <summary>청크 인덱스(0~7)로 조회. 범위 밖이면 null.</summary>
        public Chunk GetChunk(Vector3Int coord)
        {
            if ((uint)coord.x >= WorldSettings.ChunksX || (uint)coord.y >= WorldSettings.ChunksY || (uint)coord.z >= WorldSettings.ChunksZ)
                return null;
            return chunks[ChunkIndex(coord.x, coord.y, coord.z)];
        }

        /// <summary>월드 좌표(m)를 품은 청크 인덱스.</summary>
        public static Vector3Int ChunkCoordOfPoint(Vector3 p) => new Vector3Int(
            Mathf.FloorToInt(p.x / WorldSettings.ChunkMeters),
            Mathf.FloorToInt((p.y - WorldSettings.MinY) / WorldSettings.ChunkMeters),
            Mathf.FloorToInt(p.z / WorldSettings.ChunkMeters));

        // ── 레거시 칸 API (B-2 에서 설치물을 새 지형에 맞출 때까지의 호환 층) ──

        static int SampleBase(int blockCoord) => blockCoord * WorldSettings.SamplesPerMeter;
        static int SampleBaseY(int blockY) => (blockY - WorldSettings.MinY) * WorldSettings.SamplesPerMeter;

        /// <summary>
        /// 1m 칸 (x,y,z) 의 대표 재질. 칸 안 표본 8개의 평균 밀도가 0.5 이상이면 고체이고, 재질은 고체 표본 중 가장 많은 것(동률이면 광석·광맥 우선).
        /// 맵 밖은 공기다. 설치물 코드가 "이 칸이 비었나 / 아래 칸이 단단한가" 를 묻는 용도 — 매끈한 표면의 정확한 높이는 B-2 에서 다룬다.
        /// </summary>
        public BlockType GetBlock(int x, int y, int z)
        {
            if (!WorldSettings.InBounds(x, y, z)) return BlockType.Air;

            int i0 = SampleBase(x), j0 = SampleBaseY(y), k0 = SampleBase(z);
            int sum = 0;
            for (int dk = 0; dk < WorldSettings.SamplesPerMeter; dk++)
            for (int dj = 0; dj < WorldSettings.SamplesPerMeter; dj++)
            for (int di = 0; di < WorldSettings.SamplesPerMeter; di++)
                sum += Field.Density[DensityField.Index(i0 + di, j0 + dj, k0 + dk)];

            const int cellSamples = WorldSettings.SamplesPerMeter * WorldSettings.SamplesPerMeter * WorldSettings.SamplesPerMeter;
            if (sum < DensityScale.Iso * cellSamples) return BlockType.Air;

            // 재질 다수결 (고체 표본만)
            int bestCount = 0;
            BlockType best = BlockType.Air;
            for (int dk = 0; dk < WorldSettings.SamplesPerMeter; dk++)
            for (int dj = 0; dj < WorldSettings.SamplesPerMeter; dj++)
            for (int di = 0; di < WorldSettings.SamplesPerMeter; di++)
            {
                int n = DensityField.Index(i0 + di, j0 + dj, k0 + dk);
                if (Field.Density[n] < DensityScale.Iso) continue;
                var m = (BlockType)Field.Material[n];
                int count = 0;
                for (int ek = 0; ek < WorldSettings.SamplesPerMeter; ek++)
                for (int ej = 0; ej < WorldSettings.SamplesPerMeter; ej++)
                for (int ei = 0; ei < WorldSettings.SamplesPerMeter; ei++)
                {
                    int n2 = DensityField.Index(i0 + ei, j0 + ej, k0 + ek);
                    if (Field.Density[n2] >= DensityScale.Iso && Field.Material[n2] == (byte)m) count++;
                }
                bool special = OreDistribution.IsOre(m) || VeinDistribution.IsVein(m);
                bool bestSpecial = OreDistribution.IsOre(best) || VeinDistribution.IsVein(best);
                if (count > bestCount || (count == bestCount && special && !bestSpecial))
                {
                    bestCount = count;
                    best = m;
                }
            }
            return best;
        }

        public BlockType GetBlock(Vector3Int p) => GetBlock(p.x, p.y, p.z);

        /// <summary>
        /// 1m 칸을 통째로 쓴다. Air 면 칸 안 표본 8개를 비우고(깎기), 아니면 8개를 꽉 채워 그 재질로 칠한다.
        /// 칸 경계가 표본 경계와 일치해 평면 벽·바닥은 정수 좌표에 놓인다(모서리만 둥글게 모따기된다).
        /// 바뀐 게 없으면 false.
        /// </summary>
        public bool SetBlock(int x, int y, int z, BlockType type)
        {
            if (!WorldSettings.InBounds(x, y, z)) return false;
            if (GetBlock(x, y, z) == type) return false;

            int i0 = SampleBase(x), j0 = SampleBaseY(y), k0 = SampleBase(z);
            int i1 = i0 + WorldSettings.SamplesPerMeter - 1;
            int j1 = j0 + WorldSettings.SamplesPerMeter - 1;
            int k1 = k0 + WorldSettings.SamplesPerMeter - 1;

            bool air = type == BlockType.Air;
            for (int k = k0; k <= k1; k++)
            for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                int n = DensityField.Index(i, j, k);
                if (air)
                {
                    Field.Density[n] = 0;
                }
                else
                {
                    Field.Density[n] = DensityScale.Full;
                    Field.Material[n] = (byte)type;
                }
            }

            MarkDirtyRange(i0, j0, k0, i1, j1, k1);
            return true;
        }

        public bool SetBlock(Vector3Int p, BlockType type) => SetBlock(p.x, p.y, p.z, type);

        /// <summary>고체로 읽히는 1m 칸 수 (레거시 칸 API 기준).</summary>
        public int CountSolid()
        {
            int n = 0;
            for (int y = WorldSettings.MinY; y < WorldSettings.MaxYExclusive; y++)
            for (int z = 0; z < WorldSettings.SizeZ; z++)
            for (int x = 0; x < WorldSettings.SizeX; x++)
                if (BlockDatabase.IsSolid(GetBlock(x, y, z))) n++;
            return n;
        }

        // ── 광맥 조회 (B-2 대상 — B-1 은 광맥 재질 영역만 남기고 추출기 연결은 하지 않는다) ──

        /// <summary>
        /// 이 좌표를 품은 광맥의 원점. 자연 생성이든 손으로 놓은 것이든 여기로 물어본다.
        /// **게임 코드는 VeinDistribution.TryGetVeinOrigin 을 직접 부르면 안 된다** — 그건 좌표 해시만 보므로 치트로 놓은 광맥을 모른다.
        /// </summary>
        public bool TryGetVeinOriginAt(int x, int y, int z, out Vector3Int origin, out BlockType type)
        {
            if (VeinDistribution.TryGetVeinOrigin(x, y, z, seed, out origin, out type)) return true;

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

        /// <summary>3x3x3 광맥을 손으로 놓는다 (치트). 이미 광맥이 있거나 범위를 벗어나면 false.</summary>
        public bool PlaceVein(Vector3Int origin, BlockType veinType)
        {
            if (!VeinDistribution.IsVein(veinType)) return false;

            for (int dy = 0; dy < VeinDistribution.VeinSize; dy++)
            for (int dz = 0; dz < VeinDistribution.VeinSize; dz++)
            for (int dx = 0; dx < VeinDistribution.VeinSize; dx++)
            {
                int wx = origin.x + dx, wy = origin.y + dy, wz = origin.z + dz;
                if (!WorldSettings.InBounds(wx, wy, wz)) return false;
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
        /// 치트 광맥의 원점 표를 지운다. B-1 의 세이브는 밀도만 저장하고 재질을 저장하지 않으므로(재질 편집은 B-2)
        /// 치트로 놓은 광맥은 불러오면 사라진다 — 되짚을 것이 없다. 자연 광맥은 해시가 알려 준다.
        /// </summary>
        public int RebuildVeinOverrides()
        {
            veinOverrides.Clear();
            return 0;
        }

        // ── 맵 경계 ──

        /// <summary>
        /// 맵 밖으로 걸어 나가지 못하게 보이지 않는 벽/바닥을 세운다. 밀도 장은 맵 옆·아래를 고체로 읽어(표면이 안 생긴다)
        /// 굴이 맵 끝에 닿아도 벽 메쉬가 없으므로 충돌은 여전히 이 콜라이더가 맡는다.
        ///
        /// 벽 윗면은 지표(y=0)에서 끊는다. 그 위로 올리면 지상 구역(SPEC 2장)에서 광산 위로 걸어 들어올 수 없게 된다.
        /// </summary>
        void BuildBoundaryCage()
        {
            boundaryRoot = new GameObject("Boundary").transform;
            boundaryRoot.SetParent(transform, false);

            const float t = 1f;
            float h = WorldSettings.Depth + 2f;              // y = -66 ~ 0
            float cy = -WorldSettings.Depth * 0.5f - 1f;
            float sx = WorldSettings.SizeX;
            float sz = WorldSettings.SizeZ;

            AddWall(boundaryRoot, "XMin", new Vector3(-t * 0.5f, cy, sz * 0.5f), new Vector3(t, h, sz + t * 2));
            AddWall(boundaryRoot, "XMax", new Vector3(sx + t * 0.5f, cy, sz * 0.5f), new Vector3(t, h, sz + t * 2));
            AddWall(boundaryRoot, "ZMin", new Vector3(sx * 0.5f, cy, -t * 0.5f), new Vector3(sx + t * 2, h, t));
            AddWall(boundaryRoot, "ZMax", new Vector3(sx * 0.5f, cy, sz + t * 0.5f), new Vector3(sx + t * 2, h, t));
            AddWall(boundaryRoot, "Bottom", new Vector3(sx * 0.5f, WorldSettings.MinY - t * 0.5f, sz * 0.5f), new Vector3(sx, t, sz));
        }

        static void AddWall(Transform parent, string name, Vector3 center, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.AddComponent<BoxCollider>().size = size;
        }

        // ── 검증 로그 ──

        public void LogStats()
        {
            int tris = 0, verts = 0;
            for (int i = 0; i < chunks.Length; i++)
            {
                if (chunks[i] == null) continue;
                tris += chunks[i].TriangleCount;
                verts += chunks[i].VertexCount;
            }

            Debug.Log($"[VoxelWorld] 맵 {WorldSettings.SizeX}x{WorldSettings.SizeZ}x깊이{WorldSettings.Depth}m, " +
                      $"표본 간격 {WorldSettings.SampleSize}m ({DensityField.SX}x{DensityField.SY}x{DensityField.SZ} = {WorldSettings.TotalSamples:N0}개), " +
                      $"청크 {Chunk.Size}^3 표본 ({WorldSettings.ChunkMeters}m) -> 그리드 {WorldSettings.ChunksX}x{WorldSettings.ChunksY}x{WorldSettings.ChunksZ} = {ChunkCount}개");
            Debug.Log($"[VoxelWorld] 표면 청크 {SurfaceChunkCount}개, 삼각형 {tris:N0}개 / 정점 {verts:N0}개 " +
                      $"| 생성 {LastGenerateDataMs:0.0}ms + 첫 메쉬·콜라이더 {LastGenerateMeshMs:0.0}ms");
        }
    }
}
