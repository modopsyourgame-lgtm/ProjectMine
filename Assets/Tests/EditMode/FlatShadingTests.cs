using System.Collections.Generic;
using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 플랫(각진) 면 음영(<see cref="SurfaceNetsMesher.FlatShading"/>)의 계약. 이 테스트들이 지키는 것:
    ///   1. 위치 — 플랫 메쉬의 삼각형 위치(순서까지)가 부드러운 메쉬와 **비트까지** 같다 (그래서 청크 이음매·감김·짧은 대각선·면적 0 폐기가 같다).
    ///   2. 면 — 삼각형마다 정점 3개가 비공유이고, 세 정점의 법선·색이 같고, 법선은 삼각형의 기하 법선이다.
    ///   3. 색 — 면 색은 한 재질 색 x 법선 음영이고, 그 재질은 그 면을 만든 모서리의 고체 쪽 표본 재질이다 (균질한 영역은 그 재질, 광석 표본 하나는 그 둘레 면만).
    ///   4. 콜라이더 — 플랫이어도 쿠킹하는 메쉬는 부드러운 방식과 정점·인덱스가 같은 정점 공유 메쉬다 (이동이 안 달라지게).
    ///   5. 켜고 끄기 — 모드를 바꿔 다시 만들면 콜라이더 메쉬가 생기고/비워진다.
    /// 모드는 정적 값이라 매 테스트가 SetUp 에서 부드러움으로 고정하고 TearDown 에서 원래 값을 되돌린다.
    /// </summary>
    public class FlatShadingTests
    {
        bool savedFlat;
        GameObject host;
        VoxelWorld world;

        [SetUp]
        public void Setup()
        {
            savedFlat = SurfaceNetsMesher.FlatShading;
            SurfaceNetsMesher.FlatShading = false;
        }

        [TearDown]
        public void TearDown()
        {
            SurfaceNetsMesher.FlatShading = savedFlat;
            if (host != null) Object.DestroyImmediate(host);
        }

        [Test]
        public void 이름으로_찾는_런타임_셰이더는_빌드에_포함한다()
        {
            var graphics = UnityEditor.AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            Assert.IsNotEmpty(graphics);
            using var settings = new UnityEditor.SerializedObject(graphics[0]);
            var included = settings.FindProperty("m_AlwaysIncludedShaders");
            Assert.IsNotNull(included);
            var names = new HashSet<string>();
            for (int i = 0; i < included.arraySize; i++)
            {
                var shader = included.GetArrayElementAtIndex(i).objectReferenceValue as Shader;
                if (shader != null) names.Add(shader.name);
            }

            CollectionAssert.IsSubsetOf(new[] { VoxelMaterial.ShaderName, "ProjectMine/BlockHighlight",
                "Universal Render Pipeline/Unlit", "Unlit/Color" }, names);
        }

        // ── 도우미 ──

        sealed class MeshData
        {
            public readonly List<Vector3> P = new List<Vector3>();
            public readonly List<Vector3> N = new List<Vector3>();
            public readonly List<Color32> C = new List<Color32>();
            public readonly List<int> T = new List<int>();
            public int Vertices => P.Count;
            public int Triangles => T.Count / 3;
            public bool HasNormals, HasColors;
        }

        static MeshData Read(Mesh m)
        {
            var d = new MeshData();
            m.GetVertices(d.P);
            d.HasNormals = m.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Normal);
            d.HasColors = m.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Color);
            if (d.HasNormals) m.GetNormals(d.N);
            if (d.HasColors) m.GetColors(d.C);
            m.GetTriangles(d.T, 0);
            return d;
        }

        /// <summary>청크 하나를 지정한 모드로 새 메쉬 생성기에서 만들어 읽는다. 표면이 없으면 null. flat 이면 콜라이더용 메쉬도 돌려준다.</summary>
        static MeshData BuildChunk(DensityField field, Vector3Int c, bool flat, out MeshData collider)
        {
            bool saved = SurfaceNetsMesher.FlatShading;
            SurfaceNetsMesher.FlatShading = flat;
            var mesh = new Mesh();
            var colMesh = new Mesh();
            try
            {
                var mesher = new SurfaceNetsMesher();
                collider = null;
                if (!mesher.Build(field, c.x, c.y, c.z)) return null;
                Assert.AreEqual(flat, mesher.BuiltFlat);
                Assert.AreEqual(flat, mesher.NeedsSeparateColliderMesh);
                mesher.Upload(mesh);
                if (flat)
                {
                    mesher.UploadCollision(colMesh);
                    collider = Read(colMesh);
                }
                return Read(mesh);
            }
            finally
            {
                SurfaceNetsMesher.FlatShading = saved;
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(colMesh);
            }
        }

        static bool SameBits(Vector3 a, Vector3 b) => a.x == b.x && a.y == b.y && a.z == b.z;

        /// <summary>청크 경계(8m 모서리)와 지표·입구 근처를 드릴 구로 깎아 이음매가 있는 월드를 만든다.</summary>
        VoxelWorld CarvedWorld()
        {
            world = TerrainTestHelpers.NewWorld(out host);
            var carver = new TerrainCarver();
            var r = new CarveResult();
            foreach (var p in new[]
            {
                new Vector3(8f, -8f, 8f), new Vector3(16f, -16f, 24f), new Vector3(24f, -0.4f, 24f), new Vector3(32f, -8f, 40f), new Vector3(15.9f, -3f, 31.5f),
            })
            {
                for (int i = 0; i < 25; i++) carver.Carve(world, p, 1.6f, 4f, PickaxeTier.Drill, null, null, r);
            }
            world.FlushDirtyChunks();
            return world;
        }

        /// <summary>범위(월드 좌표)에 걸친 청크 좌표 전부.</summary>
        static IEnumerable<Vector3Int> ChunksOver(Vector3 min, Vector3 max)
        {
            float m = WorldSettings.ChunkMeters;
            for (int cy = Mathf.Max(0, Mathf.FloorToInt((min.y - WorldSettings.MinY) / m)); cy <= Mathf.Min(7, Mathf.FloorToInt((max.y - WorldSettings.MinY) / m)); cy++)
            for (int cz = Mathf.Max(0, Mathf.FloorToInt(min.z / m)); cz <= Mathf.Min(7, Mathf.FloorToInt(max.z / m)); cz++)
            for (int cx = Mathf.Max(0, Mathf.FloorToInt(min.x / m)); cx <= Mathf.Min(7, Mathf.FloorToInt(max.x / m)); cx++)
                yield return new Vector3Int(cx, cy, cz);
        }

        // ── 1. 위치 ──

        [Test]
        public void 플랫_삼각형_위치는_부드러운_메쉬와_비트까지_같다()
        {
            CarvedWorld();

            int chunks = 0, tris = 0, countMismatch = 0, posMismatch = 0, sequenceBroken = 0;
            long smoothVerts = 0, flatVerts = 0;
            foreach (var chunk in world.Chunks)
            {
                if (chunk == null || !chunk.HasSurface) continue;
                var smooth = BuildChunk(world.Field, chunk.Coord, false, out _);
                var flat = BuildChunk(world.Field, chunk.Coord, true, out _);
                Assert.IsNotNull(smooth, $"청크 {chunk.Coord}");
                Assert.IsNotNull(flat, $"청크 {chunk.Coord}");

                chunks++;
                smoothVerts += smooth.Vertices;
                flatVerts += flat.Vertices;
                if (smooth.Triangles != flat.Triangles) { countMismatch++; continue; }
                Assert.AreEqual(flat.Triangles * 3, flat.Vertices, $"청크 {chunk.Coord}: 플랫 정점 수는 삼각형 x 3 이어야 한다");

                for (int t = 0; t < smooth.Triangles; t++)
                {
                    tris++;
                    for (int k = 0; k < 3; k++)
                    {
                        if (flat.T[3 * t + k] != 3 * t + k) sequenceBroken++;
                        if (!SameBits(flat.P[3 * t + k], smooth.P[smooth.T[3 * t + k]])) posMismatch++;
                    }
                }
            }

            Debug.Log($"[검증] 플랫 vs 부드러움 위치 비교: 청크 {chunks}개 / 삼각형 {tris:N0}개 — 삼각형 수 다른 청크 {countMismatch}, 위치가 다른 정점 {posMismatch}, 인덱스 순서 어긋남 {sequenceBroken}; " +
                      $"정점 {smoothVerts:N0}(부드러움) → {flatVerts:N0}(플랫) = {flatVerts / (double)smoothVerts:0.00}배");
            Assert.Greater(chunks, 64, "깎은 청크까지 포함해 표면 청크가 64개를 넘어야 한다");
            Assert.AreEqual(0, countMismatch, "플랫과 부드러운 방식의 삼각형 수가 다르다");
            Assert.AreEqual(0, posMismatch, "플랫 삼각형 위치가 부드러운 메쉬와 비트까지 같지 않다");
            Assert.AreEqual(0, sequenceBroken, "플랫 렌더 메쉬의 인덱스가 0,1,2,... 순서가 아니다");
            Assert.Greater(flatVerts, smoothVerts, "플랫은 정점이 복제돼 부드러운 방식보다 많아야 한다");
        }

        // ── 2. 면 ──

        [Test]
        public void 플랫_면은_세_정점의_법선과_색이_같고_법선은_기하_법선이다()
        {
            CarvedWorld();

            int tris = 0, colorSplit = 0, normalSplit = 0, notGeometric = 0, notUnit = 0, notShadedMaterial = 0;
            var types = (BlockType[])System.Enum.GetValues(typeof(BlockType));
            foreach (var chunk in world.Chunks)
            {
                if (chunk == null || !chunk.HasSurface) continue;
                var flat = BuildChunk(world.Field, chunk.Coord, true, out _);
                for (int t = 0; t < flat.Triangles; t++)
                {
                    tris++;
                    int a = 3 * t, b = a + 1, c = a + 2;
                    if (!flat.C[a].Equals(flat.C[b]) || !flat.C[a].Equals(flat.C[c])) colorSplit++;
                    if (!SameBits(flat.N[a], flat.N[b]) || !SameBits(flat.N[a], flat.N[c])) normalSplit++;

                    Vector3 n = flat.N[a];
                    if (Mathf.Abs(n.magnitude - 1f) > 1e-4f) notUnit++;
                    Vector3 geo = Vector3.Cross(flat.P[b] - flat.P[a], flat.P[c] - flat.P[a]).normalized;
                    if (Vector3.Dot(n, geo) < 0.9999f) notGeometric++;

                    bool matches = false;
                    foreach (var type in types)
                        if (SurfaceNetsMesher.ShadedColor((int)type, n).Equals(flat.C[a])) { matches = true; break; }
                    if (!matches) notShadedMaterial++;
                }
            }

            Debug.Log($"[검증] 플랫 면 검사: 삼각형 {tris:N0}개 — 세 정점 색이 갈린 것 {colorSplit}, 법선이 갈린 것 {normalSplit}, 기하 법선과 다른 것 {notGeometric}, 단위 길이 아닌 것 {notUnit}, 어떤 재질 색 x 음영도 아닌 것 {notShadedMaterial}");
            Assert.Greater(tris, 1000);
            Assert.AreEqual(0, colorSplit, "한 삼각형의 세 정점 색이 다르다 — 면 안에서 밝기가 변한다");
            Assert.AreEqual(0, normalSplit, "한 삼각형의 세 정점 법선이 다르다");
            Assert.AreEqual(0, notUnit);
            Assert.AreEqual(0, notGeometric, "정점 법선이 삼각형의 기하 법선이 아니다");
            Assert.AreEqual(0, notShadedMaterial, "면 색이 어떤 재질 색 x Shade(법선) 도 아니다");
        }

        // ── 3. 색 ──

        // 균질한 약한 돌 상자 안에 드릴 구 여러 개로 판 동굴. 상자 안쪽의 면은 전부 약한 돌 색이어야 한다.
        static readonly Vector3 BoxMin = new Vector3(12f, -14f, 12f);
        static readonly Vector3 BoxMax = new Vector3(28f, -2f, 28f);
        static readonly Vector3 CaveCenter = new Vector3(20f, -8f, 20f);

        void HomogeneousCave()
        {
            world = TerrainTestHelpers.NewWorld(out host);
            TerrainTestHelpers.SolidBox(world, BoxMin, BoxMax, BlockType.WeakStone);
            var carver = new TerrainCarver();
            var r = new CarveResult();
            foreach (var offset in new[] { Vector3.zero, new Vector3(1.4f, 0.6f, 0f), new Vector3(-0.8f, -0.9f, 1.5f), new Vector3(0.5f, 1.2f, -1.4f) })
            {
                int guard = 0;
                do { carver.Carve(world, CaveCenter + offset, 1.6f, 5f, PickaxeTier.Drill, null, null, r); }
                while (r.ChangedSamples > 0 && guard++ < 300);
            }
        }

        static Vector3 Centroid(MeshData d, int t, Vector3 origin) =>
            (d.P[3 * t] + d.P[3 * t + 1] + d.P[3 * t + 2]) / 3f + origin;

        [Test]
        public void 균질한_재질_영역의_면은_전부_그_재질의_음영_색이다()
        {
            HomogeneousCave();

            int inside = 0, wrong = 0;
            var inner = new Bounds((BoxMin + BoxMax) * 0.5f, (BoxMax - BoxMin) - Vector3.one * 3f);   // 상자에서 1.5m 안쪽
            var shades = new HashSet<int>();
            foreach (var c in ChunksOver(BoxMin, BoxMax))
            {
                var flat = BuildChunk(world.Field, c, true, out _);
                if (flat == null) continue;
                var origin = new Vector3(c.x * WorldSettings.ChunkMeters, WorldSettings.MinY + c.y * WorldSettings.ChunkMeters, c.z * WorldSettings.ChunkMeters);
                for (int t = 0; t < flat.Triangles; t++)
                {
                    if (!inner.Contains(Centroid(flat, t, origin))) continue;
                    inside++;
                    if (!SurfaceNetsMesher.ShadedColor((int)BlockType.WeakStone, flat.N[3 * t]).Equals(flat.C[3 * t])) wrong++;
                    shades.Add(flat.C[3 * t].r);
                }
            }

            Debug.Log($"[검증] 균질 약한 돌 동굴: 상자 안쪽 면 {inside}개 중 색이 약한 돌 x 음영이 아닌 것 {wrong}개, 서로 다른 밝기 {shades.Count}가지");
            Assert.Greater(inside, 200, "검사할 면이 너무 적다 — 동굴이 안 파였다");
            Assert.AreEqual(0, wrong);
            Assert.Greater(shades.Count, 8, "동굴 벽 법선이 다양한데 밝기가 거의 안 갈린다 — 음영이 안 걸렸다");
        }

        [Test]
        public void 광석_표본_하나는_그_둘레의_면만_광석_색으로_드러난다()
        {
            HomogeneousCave();

            // 동굴 벽(고체 표본이 공기 표본과 맞닿은 곳) 한 표본을 구리로 바꾼다.
            var f = world.Field;
            int ci = -1, cj = -1, ck = -1;
            for (int j = WorldSettings.SampleIndexOfY(CaveCenter.y - 2f); j <= WorldSettings.SampleIndexOfY(CaveCenter.y + 2f) && ci < 0; j++)
            for (int k = WorldSettings.SampleIndexOf(CaveCenter.z - 2f); k <= WorldSettings.SampleIndexOf(CaveCenter.z + 2f) && ci < 0; k++)
            for (int i = WorldSettings.SampleIndexOf(CaveCenter.x - 2f); i <= WorldSettings.SampleIndexOf(CaveCenter.x + 2f) && ci < 0; i++)
            {
                if (f.DensityAt(i, j, k) < DensityScale.Iso) continue;
                if (f.DensityAt(i + 1, j, k) < DensityScale.Iso && f.DensityAt(i - 1, j, k) >= DensityScale.Iso &&
                    f.DensityAt(i, j + 1, k) >= DensityScale.Iso && f.DensityAt(i, j - 1, k) >= DensityScale.Iso &&
                    f.DensityAt(i, j, k + 1) >= DensityScale.Iso && f.DensityAt(i, j, k - 1) >= DensityScale.Iso)
                { ci = i; cj = j; ck = k; }
            }
            Assert.GreaterOrEqual(ci, 0, "공기와 한 면만 맞닿은 벽 표본을 못 찾았다");
            f.Material[DensityField.Index(ci, cj, ck)] = (byte)BlockType.CopperOre;
            var sample = new Vector3(WorldSettings.SampleCenter(ci), WorldSettings.SampleCenterY(cj), WorldSettings.SampleCenter(ck));

            int copper = 0, far = 0;
            float maxDistance = 0f;
            foreach (var c in ChunksOver(sample - Vector3.one * 3f, sample + Vector3.one * 3f))
            {
                var flat = BuildChunk(f, c, true, out _);
                if (flat == null) continue;
                var origin = new Vector3(c.x * WorldSettings.ChunkMeters, WorldSettings.MinY + c.y * WorldSettings.ChunkMeters, c.z * WorldSettings.ChunkMeters);
                for (int t = 0; t < flat.Triangles; t++)
                {
                    if (!SurfaceNetsMesher.ShadedColor((int)BlockType.CopperOre, flat.N[3 * t]).Equals(flat.C[3 * t])) continue;
                    copper++;
                    float d = (Centroid(flat, t, origin) - sample).magnitude;
                    maxDistance = Mathf.Max(maxDistance, d);
                    if (d > 1.0f) far++;
                }
            }

            Debug.Log($"[검증] 구리 표본 하나 {sample}: 구리 색 면 {copper}개(삼각형), 표본에서 가장 먼 면 중심 {maxDistance:0.00}m, 1m 밖 {far}개");
            Assert.GreaterOrEqual(copper, 2, "구리 표본이 공기와 맞닿았는데 구리 색 면이 없다");
            Assert.LessOrEqual(copper, 12, "구리 색이 한 표본 둘레를 넘어 번졌다");
            Assert.AreEqual(0, far, "구리 색 면이 구리 표본에서 1m 넘게 떨어져 있다");
        }

        // ── 4. 콜라이더 ──

        [Test]
        public void 플랫의_콜라이더용_메쉬는_부드러운_메쉬와_정점_인덱스가_같다()
        {
            CarvedWorld();

            int chunks = 0, vertexMismatch = 0, indexMismatch = 0;
            foreach (var chunk in world.Chunks)
            {
                if (chunk == null || !chunk.HasSurface) continue;
                var smooth = BuildChunk(world.Field, chunk.Coord, false, out _);
                var flat = BuildChunk(world.Field, chunk.Coord, true, out var collider);
                Assert.IsNotNull(collider);
                chunks++;

                if (collider.Vertices != smooth.Vertices || collider.T.Count != smooth.T.Count) { vertexMismatch++; continue; }
                for (int v = 0; v < smooth.Vertices; v++)
                    if (!SameBits(collider.P[v], smooth.P[v])) { vertexMismatch++; break; }
                for (int i = 0; i < smooth.T.Count; i++)
                    if (collider.T[i] != smooth.T[i]) { indexMismatch++; break; }

                Assert.IsFalse(collider.HasNormals || collider.HasColors, "콜라이더용 메쉬는 위치만 있어야 한다");
                Assert.Less(collider.Vertices, flat.Vertices, "콜라이더용 메쉬는 정점을 공유해 플랫 렌더 메쉬보다 정점이 적어야 한다");
            }

            Debug.Log($"[검증] 플랫 콜라이더 메쉬 = 부드러운 메쉬(정점·인덱스) 비교: 청크 {chunks}개 — 정점이 다른 청크 {vertexMismatch}, 인덱스가 다른 청크 {indexMismatch}");
            Assert.AreEqual(0, vertexMismatch);
            Assert.AreEqual(0, indexMismatch);
        }

        [Test]
        public void 플랫_월드의_청크는_정점_공유_메쉬를_쿠킹하고_부드러운_월드는_렌더_메쉬를_쿠킹한다()
        {
            SurfaceNetsMesher.FlatShading = true;
            world = TerrainTestHelpers.NewWorld(out host);
            int flatChunks = 0;
            foreach (var chunk in world.Chunks)
            {
                if (chunk == null || !chunk.HasSurface) continue;
                flatChunks++;
                var render = chunk.GameObject.GetComponent<MeshFilter>().sharedMesh;
                Assert.IsNotNull(chunk.ColliderMesh, $"플랫 청크 {chunk.Coord}: 콜라이더용 메쉬가 없다");
                Assert.AreSame(chunk.ColliderMesh, chunk.Collider.sharedMesh, $"청크 {chunk.Coord}: 콜라이더가 콜라이더용 메쉬를 안 쓴다");
                Assert.AreEqual(render.vertexCount, chunk.VertexCount, $"청크 {chunk.Coord}: VertexCount 는 렌더 정점 수여야 한다");
                Assert.AreEqual(chunk.TriangleCount * 3, render.vertexCount);
                Assert.Less(chunk.ColliderMesh.vertexCount, render.vertexCount);
                Assert.AreEqual(chunk.TriangleCount * 3, (int)chunk.ColliderMesh.GetIndexCount(0), $"청크 {chunk.Coord}: 콜라이더와 렌더의 삼각형 수가 다르다");
            }
            Assert.Greater(flatChunks, 0);
            Object.DestroyImmediate(host);

            SurfaceNetsMesher.FlatShading = false;
            world = TerrainTestHelpers.NewWorld(out host);
            foreach (var chunk in world.Chunks)
            {
                if (chunk == null || !chunk.HasSurface) continue;
                var render = chunk.GameObject.GetComponent<MeshFilter>().sharedMesh;
                Assert.IsNull(chunk.ColliderMesh, $"부드러운 청크 {chunk.Coord}: 따로 올린 콜라이더 메쉬가 있다");
                Assert.AreSame(render, chunk.Collider.sharedMesh, $"청크 {chunk.Coord}: 부드러운 방식은 렌더 메쉬를 그대로 쿠킹해야 한다");
            }
        }

        [Test]
        public void 플랫_월드_메쉬는_새지_않고_감김이_바깥을_향한다()
        {
            SurfaceNetsMesher.FlatShading = true;
            CarvedWorld();

            var surface = TerrainDiagnostics.CollectSurface(world);
            int open = TerrainDiagnostics.CountOpenEdges(surface, 0.7f, out string firstOpen);
            int wrong = 0, total = 0;
            for (int t = 0; t < surface.Indices.Count; t += 3)
            {
                Vector3 a = surface.Positions[surface.Indices[t]], b = surface.Positions[surface.Indices[t + 1]], c = surface.Positions[surface.Indices[t + 2]];
                Vector3 avg = surface.Normals[surface.Indices[t]] + surface.Normals[surface.Indices[t + 1]] + surface.Normals[surface.Indices[t + 2]];
                total++;
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), avg) <= 0f) wrong++;
            }
            Debug.Log($"[검증] 플랫 월드(청크 모서리 깎은 뒤): 용접 정점 {surface.Positions.Count:N0}개 / 삼각형 {total:N0}개, 열린 모서리 {open}개 {firstOpen}, 감김이 바깥 아닌 삼각형 {wrong}개");
            Assert.AreEqual(0, open, $"플랫 메쉬에 열린 모서리가 있다 (청크 이음매 틈). 첫 위치 {firstOpen}");
            Assert.AreEqual(0, wrong, "플랫 메쉬에 안쪽을 향한 삼각형이 있다");
        }

        [Test]
        public void 플랫_월드에서도_깎은_굴_안의_여섯_방향_레이가_모두_충돌에_맞는다()
        {
            SurfaceNetsMesher.FlatShading = true;
            world = TerrainTestHelpers.NewWorld(out host);
            var carver = new TerrainCarver();
            var r = new CarveResult();
            Vector3 c = new Vector3(20.3f, -7f, 20.3f);
            TerrainTestHelpers.SolidBox(world, c - Vector3.one * 4f, c + Vector3.one * 4f, BlockType.WeakStone);
            for (int i = 0; i < 60; i++) carver.Carve(world, c, 1.6f, 4f, PickaxeTier.Drill, null, null, r);
            world.FlushDirtyChunks();
            Physics.SyncTransforms();

            Assert.Less(world.Field.Sample(c), 0.5f, "구 중심이 비어 있지 않다 — 깎기가 안 됐다");
            foreach (var dir in new[] { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back })
            {
                Assert.IsTrue(Physics.Raycast(c, dir, out var hit, 4f), $"플랫 굴 안에서 {dir} 방향 레이가 충돌에 안 맞는다");
                Assert.Less(hit.distance, 2.1f, $"{dir}: 굴 벽까지 거리가 구 반지름(1.6) 근처여야 한다");
            }
        }

        // ── 5. 켜고 끄기 ──

        [Test]
        public void 모드를_바꿔_다시_만들면_콜라이더_메쉬가_생기고_되돌리면_비워진다()
        {
            world = TerrainTestHelpers.NewWorld(out host);
            var probe = FirstSurfaceChunk(world);
            Assert.IsNull(probe.ColliderMesh);
            int smoothTris = probe.TriangleCount, smoothVerts = probe.VertexCount;

            SurfaceNetsMesher.FlatShading = true;
            world.MarkAllDirty();
            world.FlushDirtyChunks();
            Assert.IsNotNull(probe.ColliderMesh, "플랫으로 다시 만들었는데 콜라이더 메쉬가 없다");
            Assert.AreEqual(smoothTris, probe.TriangleCount, "모드가 바뀌어도 삼각형 수는 같아야 한다");
            Assert.AreEqual(smoothTris * 3, probe.VertexCount);
            Assert.AreEqual(smoothVerts, probe.ColliderMesh.vertexCount, "콜라이더 메쉬 정점 수 = 부드러운 방식의 정점 수");
            Assert.AreSame(probe.ColliderMesh, probe.Collider.sharedMesh);

            SurfaceNetsMesher.FlatShading = false;
            world.MarkAllDirty();
            world.FlushDirtyChunks();
            Assert.AreEqual(smoothVerts, probe.VertexCount, "부드러움으로 되돌렸는데 정점 수가 처음과 다르다");
            Assert.AreEqual(0, probe.ColliderMesh.vertexCount, "부드러움으로 되돌렸는데 옛 콜라이더용 메쉬가 안 비워졌다");
            Assert.AreSame(probe.GameObject.GetComponent<MeshFilter>().sharedMesh, probe.Collider.sharedMesh);
        }

        static Chunk FirstSurfaceChunk(VoxelWorld w)
        {
            foreach (var c in w.Chunks)
                if (c != null && c.HasSurface) return c;
            Assert.Fail("표면 청크가 없다");
            return null;
        }
    }
}
