using System;
using System.Collections.Generic;
using System.IO;
using ProjectMine.Items;
using ProjectMine.Economy;
using ProjectMine.Player;
using ProjectMine.UI;
using ProjectMine.Game;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;

namespace ProjectMine.EditorTools
{
    /// <summary>
    /// 배치모드에서 돌리는 검증 도구.
    ///  - 셰이더가 실제로 컴파일되는지 (헤드리스 테스트로는 확인 불가)
    ///  - 복셀 메쉬가 화면에 제대로 그려지는지 (면 감기 / 정점 색 / 지층 색 구분)
    /// 게임 기능이 아니라 개발 검증용이다.
    /// </summary>
    public static class MineValidation
    {
        const int Width = 1280;
        const int Height = 720;

        [MenuItem("ProjectMine/검증 스크린샷 캡처")]
        public static void CaptureFromMenu() => Capture(GetOutputDir());

        /// <summary>-executeMethod 진입점.</summary>
        public static void RunValidation()
        {
            int exitCode = 0;
            try
            {
                if (!ValidateAllShaders()) exitCode = 1;
                Capture(GetOutputDir());
            }
            catch (Exception e)
            {
                Debug.LogError($"[검증] 예외: {e}");
                exitCode = 1;
            }
            EditorApplication.Exit(exitCode);
        }

        /// <summary>
        /// B-1(밀도 지형) 스크린샷만 찍는 -executeMethod 진입점. 옛 11개 캡처 체인(블록 지형 전제)과 분리해 둔 이유:
        /// 체인 한 곳에서 예외가 나면 RunValidation 이 나머지를 건너뛰고 exit 1 로 끝난다 — B-1 장면이 그 영향을 받지 않게 한다.
        /// </summary>
        public static void RunTerrainValidation()
        {
            int exitCode = 0;
            try
            {
                // 환경변수 SHOT_FLAT=1/0 이면 면 음영 방식(SurfaceNetsMesher.FlatShading)을 그 값으로 두고 찍는다 — 같은 코드에서 A/B 를 찍으려는 것.
                // 안 주면 코드의 기본값 그대로. 장면은 이 줄 뒤에 월드를 만들므로 메쉬에 이 값이 반영된다.
                string flatEnv = Environment.GetEnvironmentVariable("SHOT_FLAT");
                if (!string.IsNullOrWhiteSpace(flatEnv))
                    SurfaceNetsMesher.FlatShading = flatEnv.Trim() == "1" || flatEnv.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
                Debug.Log($"[검증] 면 음영 방식: {(SurfaceNetsMesher.FlatShading ? "플랫(각진)" : "부드러움")}");

                if (!ValidateAllShaders()) exitCode = 1;
                if (CaptureTerrainScenes(GetOutputDir(), EnvList("SHOT_ONLY")) > 0) exitCode = 1;
            }
            catch (Exception e)
            {
                Debug.LogError($"[검증] 예외: {e}");
                exitCode = 1;
            }
            EditorApplication.Exit(exitCode);
        }

        /// <summary>쉼표로 나눈 환경변수. 비었으면 null.</summary>
        static string[] EnvList(string name)
        {
            string raw = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrWhiteSpace(raw)) return null;
            return Array.ConvertAll(raw.Split(','), s => s.Trim());
        }

        // ─────────────────────────────────────────────────────────────────────────────
        // B-1 밀도 지형 스크린샷 (번호 70번대)
        //
        // 장면마다 새 월드를 만들고 실제 깎기 코드(TerrainCarver)로 판다 — 사진이 게임에서 나올 수 있는 모양이어야 한다.
        // 광맥은 못 깎아서 구덩이 속에 기둥으로 남는다(게임에서도 그렇다). 그래서 굴·동굴은 광맥이 없는 자리를 찾아 파고,
        // 지층 띠를 보는 긴 구덩이만 광맥 재질을 모암으로 되돌린다(로그에 개수를 남긴다).
        // 환경변수 SHOT_ONLY=tunnel,cave 처럼 장면 이름을 쉼표로 주면 그 장면만 찍는다.
        // ─────────────────────────────────────────────────────────────────────────────

        /// <summary>플레이어 눈높이 (지면 위, m).</summary>
        const float EyeHeight = 1.56f;

        sealed class ShotSpec
        {
            public string File;        // "NN_이름.png"
            public string Caption;
            public Vector3 Position;
            public Vector3 LookAt;
            public float Fov = 60f;
            public Action Prepare;     // 촬영 직전 (표시기 놓기 등)
            public Action<Camera> PrepareCamera;
            public Action Cleanup;     // 촬영 직후
        }

        sealed class TerrainScene
        {
            public string Name;
            public GameObject Root;
            public VoxelWorld World;
            public readonly List<ShotSpec> Shots = new List<ShotSpec>();
        }

        static readonly (string name, Func<TerrainScene> build)[] TerrainSceneBuilders =
        {
            ("seams", BuildSeamsScene),
            ("tunnel", BuildTunnelScene),
            ("cave", BuildCaveScene),
            ("lump", BuildLumpScene),
            ("vein", BuildVeinScene),
            ("swatch", BuildSwatchScene),
            ("strata", BuildStrataScene),
            ("tiers", BuildTiersScene),
            ("entrance", BuildEntranceScene),
            ("entrance_stage1", () => BuildEntranceStageScene(1)),
            ("entrance_stage2", () => BuildEntranceStageScene(2)),
            ("entrance_stage3", () => BuildEntranceStageScene(3)),
            ("vehicle_door", BuildVehicleDoorScene),
            ("vehicle_tunnel", () => BuildVehicleTunnelScene()),
            ("vehicle_surface", BuildVehicleSurfaceScene),
            ("vehicle_truck_door", BuildTruckDoorScene),
            ("vehicle_truck_blocked", BuildTruckBlockedScene),
            ("vehicle_truck_obstacle_hint", BuildTruckObstacleHintScene),
            ("vehicle_truck_tunnel", () => BuildVehicleTunnelScene(VehicleKind.LargeTruck, "88", "vehicle_truck_tunnel")),
            ("vehicle_fleet", BuildVehicleFleetScene),
            ("vehicle_turn_flat", () => BuildVehicleCorneringScene(false)),
            ("vehicle_turn_slope", () => BuildVehicleCorneringScene(true)),
        };

        /// <summary>
        /// B-1 밀도 지형 장면 전부(번호 70~79) — 실제 깎기 코드로 굴·동굴·구덩이를 파고 사진을 찍는다. 진입점은 <see cref="RunTerrainValidation"/>.
        /// </summary>
        public static void CaptureTerrainB1(string outputDir) => CaptureTerrainScenes(outputDir, null);

        /// <summary>B-1 지형 장면을 전부(또는 only 에 적힌 것만) 찍는다. 파일 이름은 NN_이름.png.</summary>
        /// <returns>예외가 난 장면 수 (0 이면 정상).</returns>
        static int CaptureTerrainScenes(string outputDir, string[] only)
        {
            Directory.CreateDirectory(outputDir);

            var camGo = new GameObject("ValidationCamera");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.02f, 0.02f, 0.03f, 1f);
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 300f;

            int failures = 0;
            try
            {
                foreach (var (name, build) in TerrainSceneBuilders)
                {
                    if (only != null && Array.IndexOf(only, name) < 0) continue;

                    TerrainScene scene = null;
                    try
                    {
                        scene = build();
                        foreach (var shot in scene.Shots)
                        {
                            shot.Prepare?.Invoke();
                            shot.PrepareCamera?.Invoke(cam);
                            cam.fieldOfView = shot.Fov;
                            Shoot(cam, outputDir, shot.File, shot.Position, shot.LookAt, shot.Caption);
                            shot.Cleanup?.Invoke();
                        }
                    }
                    catch (Exception e)
                    {
                        failures++;
                        Debug.LogError($"[검증] 장면 '{name}' 예외: {e}");
                    }
                    finally
                    {
                        if (scene != null && scene.Root != null) UnityEngine.Object.DestroyImmediate(scene.Root);
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(camGo);
            }
            return failures;
        }

        // ─────────────────────────────────────────────────────────────────────────────
        // 칸 단위 지형 편집 (스크린샷 장면용)
        //
        // B-1 에서 임시로 두었던 칸 단위 호환 층(대량 굴착 유틸과 VoxelWorld 의 칸 읽기·쓰기)은 B-2 정리에서 걷었다. 장면이 쓰는 최소한만 여기에 둔다.
        // Editor 어셈블리는 테스트 도우미(CellStage)를 못 보므로 같은 규약 — 정수 칸 하나 = 표본 2x2x2, 쓰기는 직접 밀도·재질 — 을 production API 로 다시 쓴다.
        // 경사 레일 계단처럼 "바닥이 평평해야 놓이는" 장면은 게임과 같은 평탄화(TerrainFlattener)로 짠다.
        // ─────────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 칸 상자(min 에서 size 칸)의 고체 칸을 전부 비운다 — 표본 8개의 밀도를 0 으로, 재질은 그대로. 메쉬 재생성은 호출한 쪽 몫이다.
        /// 칸 표본의 평균 밀도가 Iso 이상이던 칸만 센다(옛 호환 층의 "고체였던 칸 수"). 맵 밖 칸은 건너뛴다.
        /// </summary>
        static int CarveCells(VoxelWorld world, Vector3Int min, Vector3Int size)
        {
            const int n = WorldSettings.SamplesPerMeter;
            var density = world.Field.Density;
            int count = 0;
            for (int y = 0; y < size.y; y++)
            for (int z = 0; z < size.z; z++)
            for (int x = 0; x < size.x; x++)
            {
                var c = new Vector3Int(min.x + x, min.y + y, min.z + z);
                if (!WorldSettings.InBounds(c.x, c.y, c.z)) continue;
                PlacementGround.Base(c, out int i0, out int j0, out int k0);

                long sum = 0;
                for (int dk = 0; dk < n; dk++)
                for (int dj = 0; dj < n; dj++)
                for (int di = 0; di < n; di++)
                    sum += density[DensityField.Index(i0 + di, j0 + dj, k0 + dk)];
                if (sum < (long)DensityScale.Iso * n * n * n) continue;

                for (int dk = 0; dk < n; dk++)
                for (int dj = 0; dj < n; dj++)
                for (int di = 0; di < n; di++)
                    density[DensityField.Index(i0 + di, j0 + dj, k0 + dk)] = 0;
                world.MarkDirtyRange(i0, j0, k0, i0 + n - 1, j0 + n - 1, k0 + n - 1);
                count++;
            }
            return count;
        }

        /// <summary>
        /// 칸 하나를 type 재질로 채운다 — 밀도는 자연 지층 규약값(<c>FromSignedDistance(표본 y)</c>)이라 깊은 칸은 Full 이고
        /// 지표 칸(y=-1)은 윗 표본층이 0.75 로 남는다(Full 로 덮으면 표면이 +8cm 솟아 그 위 칸이 "바닥이 평평하지 않다" 가 된다). 맵 밖이면 아무 일도 없다.
        /// </summary>
        static void PaintCell(VoxelWorld world, Vector3Int c, BlockType type)
        {
            const int n = WorldSettings.SamplesPerMeter;
            if (!WorldSettings.InBounds(c.x, c.y, c.z)) return;
            PlacementGround.Base(c, out int i0, out int j0, out int k0);
            for (int dk = 0; dk < n; dk++)
            for (int dj = 0; dj < n; dj++)
            for (int di = 0; di < n; di++)
            {
                int idx = DensityField.Index(i0 + di, j0 + dj, k0 + dk);
                world.Field.Density[idx] = DensityScale.FromSignedDistance(WorldSettings.SampleCenterY(j0 + dj));
                world.Field.Material[idx] = (byte)type;
            }
            world.MarkDirtyRange(i0, j0, k0, i0 + n - 1, j0 + n - 1, k0 + n - 1);
        }

        /// <summary>
        /// 게임과 같은 평탄화(<see cref="TerrainFlattener"/>)로 칸 하나를 설치 가능 상태로 다듬는다 — 드릴을 든 채, 인벤 제한·보호·서 있는 자리 검사 없음.
        /// 거부되면 사유를 경고로 남기고 false (장면이 조용히 빈 채로 찍히지 않게).
        /// </summary>
        static bool FlattenCell(VoxelWorld world, Vector3Int c)
        {
            var ctx = new FlattenContext { Tier = PickaxeTier.Drill, HasPickaxe = true };
            var plan = TerrainFlattener.TryFlatten(world, c, ctx);
            if (plan.Ok) return true;
            Debug.LogWarning($"[검증] 평탄화 {c} 거부: {plan.Reason}");
            return false;
        }

        // ── 장면 도구 ──

        static TerrainScene NewTerrainScene(string name)
        {
            var root = new GameObject("TerrainB1_" + name);
            var world = root.AddComponent<VoxelWorld>();
            world.logStatsOnGenerate = false;
            world.Generate();
            return new TerrainScene { Name = name, Root = root, World = world };
        }

        static readonly TerrainCarver SceneCarver = new TerrainCarver();
        static readonly CarveResult SceneResult = new CarveResult();

        /// <summary>Dig 누적 기록 — 로그에 숫자를 남기려는 것.</summary>
        sealed class DigStats
        {
            public int Calls;
            public int Changed;            // 밀도가 바뀐 표본 수의 합
            public float Removed;          // 깎인 부피 합 (m³)
            public float BedrockA;         // 그중 암반 A 부피
            public int SkippedAtEnd;       // 마지막 틱에서 구 안에 남은, 못 깎는 고체 표본 수
        }

        /// <summary>구 하나를 포화할 때까지 깎는다 (한 번 조준해서 다 파일 때까지 — 시간은 사진에 무의미해서 틱을 몰아 쓴다).</summary>
        static void Dig(VoxelWorld world, Vector3 p, float r, PickaxeTier tier, bool[] blocked = null, DigStats stats = null)
        {
            for (int i = 0; i < 12; i++)
            {
                SceneCarver.Carve(world, p, r, 40f, tier, blocked, null, SceneResult);
                if (stats != null)
                {
                    stats.Calls++;
                    stats.Changed += SceneResult.ChangedSamples;
                    stats.Removed += SceneResult.RemovedVolume;
                    stats.BedrockA += SceneResult.VolumeByMaterial[(int)BlockType.BedrockA];
                    stats.SkippedAtEnd = SceneResult.SkippedSolidSamples;
                }
                if (SceneResult.ChangedSamples == 0) break;
            }
        }

        /// <summary>
        /// 구 격자로 파낸 타원형 방 하나. floor 는 방 바닥 중심. 아래 층 구 중심이 바닥 + 1.6, 위 층(안쪽만)이 + 3.2 라
        /// 천장은 가운데가 4.8m, 가장자리가 3.2m 로 낮아지는 둥근 지붕이다. 구 중심에 결정적인 흔들림(±0.25m)을 줘서 벽이 한결같지 않게 한다.
        /// </summary>
        static void CarveRoom(VoxelWorld world, Vector3 floor, int halfX, int halfZ, bool[] blocked = null)
        {
            const float step = 1.6f;
            var rng = new System.Random(4242);
            float J() => ((float)rng.NextDouble() - 0.5f) * 0.5f;

            for (int iz = -halfZ; iz <= halfZ; iz++)
            for (int ix = -halfX; ix <= halfX; ix++)
            {
                float nx = ix / (halfX + 0.5f), nz = iz / (halfZ + 0.5f);
                float e = nx * nx + nz * nz;
                if (e > 1f) continue;

                Vector3 c = floor + new Vector3(ix * step, 0f, iz * step);
                Dig(world, c + new Vector3(J(), 1.6f, J()), 1.6f, PickaxeTier.Drill, blocked);
                if (e < 0.55f) Dig(world, c + new Vector3(J(), 3.2f, J()), 1.6f, PickaxeTier.Drill, blocked);
            }
        }

        /// <summary>범위 안의 광맥 고체 표본 수.</summary>
        static int CountVeinSamples(VoxelWorld world, Vector3 min, Vector3 max)
        {
            var f = world.Field;
            int i0 = Mathf.Max(0, WorldSettings.SampleIndexOf(min.x)), i1 = Mathf.Min(DensityField.SX - 1, WorldSettings.SampleIndexOf(max.x));
            int j0 = Mathf.Max(0, WorldSettings.SampleIndexOfY(min.y)), j1 = Mathf.Min(DensityField.SY - 1, WorldSettings.SampleIndexOfY(max.y));
            int k0 = Mathf.Max(0, WorldSettings.SampleIndexOf(min.z)), k1 = Mathf.Min(DensityField.SZ - 1, WorldSettings.SampleIndexOf(max.z));

            int count = 0;
            for (int j = j0; j <= j1; j++)
            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
            {
                int n = DensityField.Index(i, j, k);
                if (f.Density[n] >= DensityScale.Iso && VeinDistribution.IsVein((BlockType)f.Material[n])) count++;
            }
            return count;
        }

        /// <summary>범위 안의 광맥 재질을 그 깊이의 모암으로 되돌린다 (지층 띠 구덩이 전용). 바꾼 표본 수를 돌려준다.</summary>
        static int ClearVeins(VoxelWorld world, Vector3 min, Vector3 max)
        {
            var f = world.Field;
            int i0 = Mathf.Max(0, WorldSettings.SampleIndexOf(min.x)), i1 = Mathf.Min(DensityField.SX - 1, WorldSettings.SampleIndexOf(max.x));
            int j0 = Mathf.Max(0, WorldSettings.SampleIndexOfY(min.y)), j1 = Mathf.Min(DensityField.SY - 1, WorldSettings.SampleIndexOfY(max.y));
            int k0 = Mathf.Max(0, WorldSettings.SampleIndexOf(min.z)), k1 = Mathf.Min(DensityField.SZ - 1, WorldSettings.SampleIndexOf(max.z));

            int count = 0;
            for (int j = j0; j <= j1; j++)
            {
                byte host = (byte)WorldSettings.BlockAtDepth(TerrainGenerator.DepthOfLayer(j));
                for (int k = k0; k <= k1; k++)
                for (int i = i0; i <= i1; i++)
                {
                    int n = DensityField.Index(i, j, k);
                    if (!VeinDistribution.IsVein((BlockType)f.Material[n])) continue;
                    f.Material[n] = host;
                    count++;
                }
            }
            return count;
        }

        /// <summary>
        /// 광맥이 없는 터를 찾는다: prefer 에 가까운 순으로 (x,z 2m 격자) 반폭 halfX/halfZ, 높이 yMin~yMax 상자에
        /// 광맥 표본이 하나도 없는 첫 자리. 입구 트렌치 근처(x&lt;24, z 24~40)와 맵 가장자리는 피한다.
        /// </summary>
        static bool FindClearSite(VoxelWorld world, float halfX, float halfZ, float yMin, float yMax, Vector2 prefer, out Vector2 center)
        {
            var candidates = new List<Vector2>();
            for (float x = halfX + 2f; x <= WorldSettings.SizeX - halfX - 2f; x += 2f)
            for (float z = halfZ + 2f; z <= WorldSettings.SizeZ - halfZ - 2f; z += 2f)
            {
                if (x - halfX < 24f && z + halfZ > 24f && z - halfZ < 40f) continue;
                candidates.Add(new Vector2(x, z));
            }
            candidates.Sort((a, b) => (a - prefer).sqrMagnitude.CompareTo((b - prefer).sqrMagnitude));

            foreach (var c in candidates)
            {
                if (CountVeinSamples(world, new Vector3(c.x - halfX, yMin, c.y - halfZ), new Vector3(c.x + halfX, yMax, c.y + halfZ)) != 0) continue;
                center = c;
                return true;
            }
            center = prefer;
            return false;
        }

        /// <summary>(x,z) 위 start 높이에서 아래로 마칭해 닿는 바닥 높이. 못 찾으면 NaN.</summary>
        static float FloorYAt(VoxelWorld world, float x, float z, float startY)
        {
            return VoxelRaycast.Raycast(world, new Vector3(x, startY, z), Vector3.down, 12f, out var hit) ? hit.Point.y : float.NaN;
        }

        /// <summary>서 있는 눈 위치: (x,z) 의 바닥 + 눈높이. 바닥을 못 찾으면 fallbackY.</summary>
        static Vector3 EyeAt(VoxelWorld world, float x, float z, float startY, float fallbackY)
        {
            float floor = FloorYAt(world, x, z, startY);
            if (float.IsNaN(floor))
            {
                Debug.LogWarning($"[검증] 바닥을 못 찾았다 ({x:0.0},{startY:0.0},{z:0.0}) — 눈 높이 {fallbackY:0.00} 로 대신한다");
                return new Vector3(x, fallbackY, z);
            }
            return new Vector3(x, floor + EyeHeight, z);
        }

        /// <summary>고체 표본 중 구 안에 든 호스트 재질만 mat 로 바꾼다 (밀도는 그대로) — 이미 깎인 벽 뒤에 광석이 묻힌 것처럼 보이게.</summary>
        static int StampMaterialSphere(VoxelWorld world, Vector3 c, float r, BlockType mat)
        {
            var f = world.Field;
            int i0 = Mathf.Max(0, WorldSettings.SampleIndexOf(c.x - r)), i1 = Mathf.Min(DensityField.SX - 1, WorldSettings.SampleIndexOf(c.x + r));
            int j0 = Mathf.Max(0, WorldSettings.SampleIndexOfY(c.y - r)), j1 = Mathf.Min(DensityField.SY - 1, WorldSettings.SampleIndexOfY(c.y + r));
            int k0 = Mathf.Max(0, WorldSettings.SampleIndexOf(c.z - r)), k1 = Mathf.Min(DensityField.SZ - 1, WorldSettings.SampleIndexOf(c.z + r));

            int count = 0;
            for (int j = j0; j <= j1; j++)
            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
            {
                var p = new Vector3(WorldSettings.SampleCenter(i), WorldSettings.SampleCenterY(j), WorldSettings.SampleCenter(k));
                if ((p - c).sqrMagnitude >= r * r) continue;
                int n = DensityField.Index(i, j, k);
                if (f.Density[n] < DensityScale.Iso || !OreDistribution.CanHostOre((BlockType)f.Material[n])) continue;
                f.Material[n] = (byte)mat;
                count++;
            }
            if (count > 0) world.MarkDirtyRange(i0, j0, k0, i1, j1, k1);
            return count;
        }

        /// <summary>광석 덩어리 하나 (6방향 연결, 같은 재질).</summary>
        sealed class LumpInfo
        {
            public BlockType Type;
            public int Samples;
            public Vector3 Centroid, Min, Max;
            public List<int> Members;   // 표본 번호 (DensityField.Index)
        }

        /// <summary>
        /// 덩어리 표본의 재질을 깎기 금지용 임시 번호(255)로 바꾸거나 되돌린다 — 같은 종류의 다른 덩어리는 평소처럼 깎이고
        /// 이 덩어리만 벽에 혹으로 남게 하려는 것이다 (재질 전체를 막으면 방 안의 다른 구리 덩어리가 바닥에 남는다).
        /// </summary>
        const byte ProtectedMaterial = 255;

        static void SetLumpProtected(VoxelWorld w, LumpInfo lump, bool on)
        {
            var f = w.Field;
            foreach (int n in lump.Members) f.Material[n] = on ? ProtectedMaterial : (byte)lump.Type;
        }

        /// <summary>같은 광석 재질 표본의 연결 덩어리를 크기 내림차순으로 (minSamples 이상만).</summary>
        static List<LumpInfo> FindLumps(VoxelWorld world, int minSamples, Func<BlockType, bool> isTarget)
        {
            var f = world.Field;
            var visited = new bool[f.Density.Length];
            var stack = new Stack<int>();
            var result = new List<LumpInfo>();

            for (int n0 = 0; n0 < f.Density.Length; n0++)
            {
                if (visited[n0]) continue;
                var type = (BlockType)f.Material[n0];
                if (!isTarget(type) || f.Density[n0] < DensityScale.Iso) continue;

                var info = new LumpInfo { Type = type, Min = Vector3.one * float.MaxValue, Max = Vector3.one * float.MinValue, Members = new List<int>() };
                Vector3 sum = Vector3.zero;
                stack.Push(n0);
                visited[n0] = true;
                while (stack.Count > 0)
                {
                    int n = stack.Pop();
                    info.Members.Add(n);
                    int i = n % DensityField.SX, k = n / DensityField.SX % DensityField.SZ, j = n / (DensityField.SX * DensityField.SZ);
                    var p = new Vector3(WorldSettings.SampleCenter(i), WorldSettings.SampleCenterY(j), WorldSettings.SampleCenter(k));
                    info.Samples++;
                    sum += p;
                    info.Min = Vector3.Min(info.Min, p);
                    info.Max = Vector3.Max(info.Max, p);

                    TryVisit(f, visited, stack, type, i - 1, j, k);
                    TryVisit(f, visited, stack, type, i + 1, j, k);
                    TryVisit(f, visited, stack, type, i, j - 1, k);
                    TryVisit(f, visited, stack, type, i, j + 1, k);
                    TryVisit(f, visited, stack, type, i, j, k - 1);
                    TryVisit(f, visited, stack, type, i, j, k + 1);
                }
                if (info.Samples < minSamples) continue;
                info.Centroid = sum / info.Samples;
                result.Add(info);
            }
            result.Sort((a, b) => b.Samples.CompareTo(a.Samples));
            return result;
        }

        static void TryVisit(DensityField f, bool[] visited, Stack<int> stack, BlockType type, int i, int j, int k)
        {
            if (!DensityField.InRange(i, j, k)) return;
            int n = DensityField.Index(i, j, k);
            if (visited[n] || f.Material[n] != (byte)type || f.Density[n] < DensityScale.Iso) return;
            visited[n] = true;
            stack.Push(n);
        }

        // ── 장면: 이음매 (70) ──

        /// <summary>
        /// 청크 이음매·법선 점검. 청크는 8m 마다 갈라지므로 (32, -8, 32) 는 청크 8개가 만나는 한 점이다.
        /// 거기에 구 8개로 작은 방을 파서, 방 벽을 청크 경계 세 평면(x=32, y=-8, z=32)이 지나게 한다 — 틈이나 어두운 줄이 있으면 여기서 보인다.
        /// </summary>
        static TerrainScene BuildSeamsScene()
        {
            var s = NewTerrainScene("seams");
            var w = s.World;

            // 청크 모서리(8의 배수 좌표) 중 광맥이 없는 곳을 (32,-8,32) 에 가까운 순으로 찾는다.
            var corner = new Vector3(32f, -8f, 32f);
            float best = float.MaxValue;
            foreach (float cy in new[] { -8f, -16f, -24f })
            foreach (float cx in new[] { 24f, 32f, 40f, 48f })
            foreach (float cz in new[] { 32f, 40f, 48f, 24f })
            {
                if (cx < 24f + 0.1f && cz > 20f && cz < 44f) continue;
                var c = new Vector3(cx, cy, cz);
                if (CountVeinSamples(w, c - Vector3.one * 5f, c + Vector3.one * 5f) != 0) continue;
                float d = (c - new Vector3(32f, -8f, 32f)).sqrMagnitude;
                if (d < best) { best = d; corner = c; }
            }

            var stats = new DigStats();
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
            for (int sz = -1; sz <= 1; sz += 2)
                Dig(w, corner + new Vector3(sx * 1.0f, sy * 0.8f, sz * 1.0f), 1.6f, PickaxeTier.Drill, null, stats);

            // 지표의 구덩이도 한 점(32, 0, 32)에서 청크 네 개를 가른다. 드릴 구 하나를 지표에 얹어 판다.
            Dig(w, new Vector3(32f, -0.3f, 32f), 1.6f, PickaxeTier.Drill);
            w.FlushDirtyChunks();
            Debug.Log($"[검증] 이음매 장면: 모서리 {corner} (청크 8개의 공통 꼭짓점), 방 깎은 표본 {stats.Changed:N0}개 / {stats.Removed:0.0}m³, 주변 5m 광맥 표본 0개");

            Vector3 eyeCorner = EyeAt(w, corner.x - 1.1f, corner.z - 1.1f, corner.y, corner.y - 0.9f);
            s.Shots.Add(new ShotSpec
            {
                File = "70_b1_seams_corner_room.png",
                Position = eyeCorner,
                LookAt = corner + new Vector3(2f, eyeCorner.y - corner.y + 0.2f, 2f),
                Caption = $"청크 8개가 만나는 점 {corner} 에 판 방 안 — 벽을 청크 경계 평면 셋이 지나간다. 틈·어두운 줄·검은 면이 없어야 한다",
            });
            s.Shots.Add(new ShotSpec
            {
                File = "70b_b1_seams_surface_pit.png",
                Position = new Vector3(28.6f, 1.56f, 28.6f),
                LookAt = new Vector3(32f, -0.6f, 32f),
                Caption = "지표 구덩이(32,0,32, 드릴 1.6m) — x=32/z=32 청크 경계가 지표 평면과 구덩이 벽을 가른다",
            });
            return s;
        }

        // ── 장면: 곡괭이 갱도 (71) ──

        /// <summary>
        /// 곡괭이(반지름 0.8)로 입구 착지면에서 동쪽으로 파 내려간 갱도. 플레이어가 하듯 발치·허리·머리 높이를 번갈아 조준해
        /// 구 세 개를 한 단계로 판다(폭 약 2.6m, 높이 약 2.6m). 완만한 내리막(약 8도)이라 입구에서 갱도 끝이 한눈에 보인다.
        /// 광맥은 못 깎아 갱도를 막으므로 이 구간의 광맥만 모암으로 되돌렸다(개수는 로그).
        /// </summary>
        static TerrainScene BuildTunnelScene()
        {
            var s = NewTerrainScene("tunnel");
            var w = s.World;

            const float x0 = 15f, x1 = 38f, z = 31.5f, drop = 3.2f, startFloor = -5f;
            float FloorAt(float x) => startFloor - drop * (x - x0) / (x1 - x0);

            int cleared = ClearVeins(w, new Vector3(x0 - 1f, startFloor - drop - 2f, z - 3.5f), new Vector3(x1 + 2f, startFloor + 3f, z + 3.5f));

            var stats = new DigStats();
            for (float x = x0; x <= x1 + 0.01f; x += 0.5f)
            {
                float floor = FloorAt(x);
                Dig(w, new Vector3(x, floor + 0.8f, z - 0.55f), 0.8f, PickaxeTier.Iron, null, stats);
                Dig(w, new Vector3(x, floor + 0.8f, z + 0.55f), 0.8f, PickaxeTier.Iron, null, stats);
                Dig(w, new Vector3(x, floor + 1.8f, z), 0.8f, PickaxeTier.Iron, null, stats);
            }
            w.FlushDirtyChunks();

            float xe = x0 + 1.5f;
            Vector3 eye = EyeAt(w, xe, z, FloorAt(xe) + 1.8f, FloorAt(xe) + EyeHeight);
            Vector3 look = new Vector3(x0 + 16f, FloorAt(x0 + 16f) + 1.2f, z);
            Debug.Log($"[검증] 갱도: x {x0:0.0}~{x1:0.0} z {z:0.0}, 광맥 표본 {cleared}개를 모암으로 되돌림, 틱 {stats.Calls}회, 깎은 표본 {stats.Changed:N0}개 / {stats.Removed:0.0}m³, 눈 {eye}");

            s.Shots.Add(new ShotSpec
            {
                File = "71_b1_tunnel_pickaxe.png",
                Position = eye,
                LookAt = look,
                Caption = "곡괭이로 판 갱도 안 — 눈높이(바닥+1.56m), 입구 쪽에서 갱도 끝을 본다",
            });

            // 71b: 입구 착지면(경사로 끝)에 서서 갱도 입구를 본다 — 플레이어가 처음 만나는 모습.
            Vector3 eyeMouth = EyeAt(w, 12.6f, z, startFloor + 1.8f, startFloor + EyeHeight);
            s.Shots.Add(new ShotSpec
            {
                File = "71b_b1_tunnel_mouth.png",
                Position = eyeMouth,
                LookAt = new Vector3(x0 + 5f, FloorAt(x0 + 5f) + 1.0f, z),
                Caption = "입구 착지면(x=12.6, 바닥+1.56m)에서 갱도 입구를 본 모습",
            });

            // 78a~c: 같은 갱도의 막다른 끝에서, 깎일 범위 표시(곡괭이 반지름 0.8m)가 벽·바닥·천장에서 어떻게 보이는지.
            // 밝은 약한 돌 배경이라 흰 고리에 가장 불리하다. 게임에서는 표시기가 하나뿐이라 장면마다 하나만 놓는다.
            float xc = x1 - 3.4f;
            Vector3 eyeEnd = EyeAt(w, xc, z, FloorAt(xc) + 1.8f, FloorAt(xc) + EyeHeight);
            Vector3 lookEnd = new Vector3(x1 + 0.4f, eyeEnd.y - 0.1f, z);
            var indicators = new List<CarveIndicator>();

            void AddIndicatorShot(string file, string caption, string name, float az, float el, Color color)
            {
                Vector3 aim = AimPoint(w, eyeEnd, lookEnd, az, el);
                s.Shots.Add(new ShotSpec
                {
                    File = file,
                    Position = eyeEnd,
                    LookAt = aim,
                    Caption = caption,
                    Prepare = () => PlaceIndicators(w, eyeEnd, lookEnd, new[] { new IndicatorSpec(name, az, el, 0.8f, color) }, indicators),
                    Cleanup = () => ClearIndicators(indicators),
                });
            }

            AddIndicatorShot("78a_b1_indicator_wall.png", "깎일 범위 표시 — 막다른 벽에서 (흰색 = 조준만, 곡괭이 반지름 0.8m), 벽까지 약 4m",
                             "wall", 0f, 0f, IndicatorIdle);
            AddIndicatorShot("78b_b1_indicator_floor.png", "깎일 범위 표시 — 바닥에서 (노랑 = 깎는 중 70%)",
                             "floor", 0f, -24f, IndicatorBreaking);
            AddIndicatorShot("78c_b1_indicator_ceiling.png", "깎일 범위 표시 — 천장에서 (빨강 = 못 깎음)",
                             "ceiling", 0f, 24f, IndicatorBlocked);
            return s;
        }

        /// <summary>눈에서 base 를 향하는 방향을 (az, el)도 돌려 쏴서 닿는 점. 빗나가면 3m 앞.</summary>
        static Vector3 AimPoint(VoxelWorld w, Vector3 eye, Vector3 baseLook, float az, float el)
        {
            Quaternion facing = Quaternion.LookRotation((baseLook - eye).normalized, Vector3.up);
            Vector3 dir = facing * Quaternion.Euler(-el, az, 0f) * Vector3.forward;
            return VoxelRaycast.Raycast(w, eye, dir, 14f, out var hit) ? hit.Point : eye + dir * 3f;
        }

        // ── 깎일 범위 표시기 도구 ──

        static readonly Color IndicatorIdle = new Color(0.95f, 0.95f, 0.95f, 1f);
        static readonly Color IndicatorBreaking = Color.Lerp(new Color(0.95f, 0.95f, 0.95f, 1f), new Color(1f, 0.78f, 0.15f, 1f), 0.7f);
        static readonly Color IndicatorBlocked = new Color(0.95f, 0.22f, 0.18f, 1f);
        static readonly Color IndicatorFull = new Color(0.30f, 0.60f, 1f, 1f);

        /// <summary>눈에서 정면(look 방향)을 기준으로 az(오른쪽 +) / el(위 +) 도만큼 돌린 방향으로 쏴서 표시기 하나를 놓는다.</summary>
        struct IndicatorSpec
        {
            public string Name;
            public float Azimuth, Elevation, Radius;
            public Color Color;

            public IndicatorSpec(string name, float azimuth, float elevation, float radius, Color color)
            {
                Name = name; Azimuth = azimuth; Elevation = elevation; Radius = radius; Color = color;
            }
        }

        static void ClearIndicators(List<CarveIndicator> list)
        {
            foreach (var i in list) if (i != null) UnityEngine.Object.DestroyImmediate(i.gameObject);
            list.Clear();
        }

        static void PlaceIndicators(VoxelWorld w, Vector3 eye, Vector3 look, IndicatorSpec[] specs, List<CarveIndicator> list)
        {
            ClearIndicators(list);
            Quaternion facing = Quaternion.LookRotation((look - eye).normalized, Vector3.up);

            foreach (var sp in specs)
            {
                Vector3 dir = facing * Quaternion.Euler(-sp.Elevation, sp.Azimuth, 0f) * Vector3.forward;
                if (!VoxelRaycast.Raycast(w, eye, dir, 14f, out var hit))
                {
                    Debug.LogWarning($"[검증] 표시기 '{sp.Name}': 조준이 빗나갔다 ({eye} → {dir})");
                    continue;
                }
                var go = new GameObject("CarveIndicator_" + sp.Name);
                var ind = go.AddComponent<CarveIndicator>();
                ind.SetTarget(hit.Point, hit.Normal, sp.Radius, sp.Color);
                list.Add(ind);
                Debug.Log($"[검증] 표시기 '{sp.Name}': 점 {hit.Point}, 법선 {hit.Normal}, 반지름 {sp.Radius}, 거리 {hit.Distance:0.00}m, 재질 {hit.Type}");
            }
        }

        // ── 장면: 드릴 동굴 (72, 78d) ──

        static TerrainScene BuildCaveScene()
        {
            var s = NewTerrainScene("cave");
            var w = s.World;

            // 단단한 돌 층(깊이 12~24) 안의 방. 바닥 -19, 천장 약 -14.2 — 암반 A(-12~-10) 아래에 있어 드릴로 뚫어야 하는 위치다.
            float floorY = -19f;
            const int halfX = 3, halfZ = 2;
            float halfSizeX = halfX * 1.6f + 1.6f, halfSizeZ = halfZ * 1.6f + 1.6f;
            FindClearSite(w, halfSizeX + 1f, halfSizeZ + 1f, floorY - 1f, floorY + 6f, new Vector2(44f, 44f), out var site);
            Debug.Log($"[검증] 동굴 자리 ({site.x:0.0}, {site.y:0.0}), 광맥 표본 {CountVeinSamples(w, new Vector3(site.x - halfSizeX, floorY - 1f, site.y - halfSizeZ), new Vector3(site.x + halfSizeX, floorY + 6f, site.y + halfSizeZ))}개");

            var before = w.Field.TotalMass();
            CarveRoom(w, new Vector3(site.x, floorY, site.y), halfX, halfZ);
            w.FlushDirtyChunks();
            Debug.Log($"[검증] 동굴: 깎인 질량 {before - w.Field.TotalMass():0.0}m³ (드릴 구 반지름 1.6m)");

            // 눈은 방 서쪽 끝 바닥 위, 방 안쪽(동북동)을 본다.
            Vector3 eye = EyeAt(w, site.x - 3.4f, site.y - 1.6f, floorY + 3f, floorY + EyeHeight);
            Vector3 look = new Vector3(site.x + 2.5f, eye.y + 0.1f, site.y + 1.2f);

            s.Shots.Add(new ShotSpec
            {
                File = "72_b1_cave_drill.png",
                Position = eye,
                LookAt = look,
                Caption = "드릴(반지름 1.6m)로 판 큰 동굴 안 — 둥근 천장과 겹친 구 자국의 벽",
            });

            // 78d: 드릴(1.6)과 곡괭이(0.8) 고리의 크기 차이를 같은 벽에서 비교. 동쪽 벽 가까이 서서 본다.
            // 드릴 쪽은 흰색, 곡괭이 쪽은 파랑(인벤 가득)으로 칠해 색 하나를 더 보여 준다.
            Vector3 eyeWall = EyeAt(w, site.x + 2.6f, site.y - 0.8f, floorY + 3f, floorY + EyeHeight);
            Vector3 lookWall = new Vector3(site.x + 8f, eyeWall.y + 0.3f, site.y - 0.8f);
            var indicators = new List<CarveIndicator>();
            s.Shots.Add(new ShotSpec
            {
                File = "78d_b1_indicator_radius.png",
                Position = eyeWall,
                LookAt = lookWall,
                Caption = "깎일 범위 표시 반지름 비교: 같은 벽에 드릴(1.6m, 흰색, 왼쪽) / 곡괭이(0.8m, 파랑 = 인벤 가득, 오른쪽)",
                Prepare = () => PlaceIndicators(w, eyeWall, lookWall, new[]
                {
                    new IndicatorSpec("wall_drill", -18f, 2f, 1.6f, IndicatorIdle),
                    new IndicatorSpec("wall_pick", 16f, 0f, 0.8f, IndicatorFull),
                }, indicators),
                Cleanup = () => ClearIndicators(indicators),
            });
            return s;
        }

        // ── 장면: 광석 덩어리 (73) ──

        // 광석 덩어리는 깊이 12~24m(광석이 덜 빽빽한 단단한 돌 층)에서 높이 3m·폭 5.5m 이하인 것 중 가장 큰 것 —
        // 눈높이에서 벽 3m 앞이면 수직 시야가 3.5m, 수평 시야가 6m 라 그 안에 덩어리가 통째로 들어온다.
        static TerrainScene BuildLumpScene() =>
            BuildExposureScene("lump", "73_b1_ore_lump.png", "광석 덩어리", OreDistribution.IsOre, 40, int.MaxValue, 5.0f, 2.5f, 3.0f, 12f, 24f);

        // 광맥은 3m 정육면체라 3m 앞에서는 수직 시야(3.5m)를 거의 다 채운다 — "기둥이 화면을 다 가리지 않게" 4.8m 앞에서 본다.
        static TerrainScene BuildVeinScene() =>
            BuildExposureScene("vein", "73b_b1_vein.png", "광맥", VeinDistribution.IsVein, 100, int.MaxValue, 5.0f, 2.6f, 4.8f, 5f, 36f);

        /// <summary>
        /// 가장 큰 덩어리(광석 덩어리 또는 광맥)를 찾아 그 옆에 방을 판다 — 해당 재질은 깎지 않게 막아(blocked) 덩어리가 벽에서
        /// 혹처럼 드러나게 한다. 덩어리 목록은 TerrainDiagnostics.OreLumps 와 같은 연결 규칙(6방향·같은 재질)으로 이 파일에서 직접 센다(위치가 필요해서).
        /// 깊이 창(depthMin~depthMax m) 안에서 못 찾으면 창을 깊이 58 까지 넓힌다. 방 안에 다른 광맥이 걸리면 그 덩어리는 건너뛴다.
        /// </summary>
        static TerrainScene BuildExposureScene(string sceneName, string file, string label, Func<BlockType, bool> isTarget,
                                               int minSamples, int maxSamples, float maxWidth, float maxHeight, float faceDistance,
                                               float depthMin, float depthMax)
        {
            var s = NewTerrainScene(sceneName);
            var w = s.World;

            var lumps = FindLumps(w, minSamples, isTarget);
            lumps.RemoveAll(l => l.Samples > maxSamples || (l.Max - l.Min).x > maxWidth || (l.Max - l.Min).z > maxWidth || (l.Max - l.Min).y > maxHeight);
            var inWindow = lumps.FindAll(l => -l.Centroid.y >= depthMin && -l.Centroid.y <= depthMax);
            string Describe(LumpInfo l) => $"{l.Type} {l.Samples * WorldSettings.SampleVolume:0.0}m³ @({l.Centroid.x:0.0},{l.Centroid.y:0.0},{l.Centroid.z:0.0})";
            Debug.Log($"[검증] {label} {lumps.Count}개({minSamples}표본 이상), 깊이 {depthMin}~{depthMax}m 안 {inWindow.Count}개. 창 안 상위: " +
                      string.Join(", ", inWindow.GetRange(0, Mathf.Min(6, inWindow.Count)).ConvertAll(Describe)));

            // 방향: +x, -x, +z, -z. 방은 덩어리 면에서 바깥으로 타원 반길이 halfAlong 만큼 뻗는다.
            Vector3[] dirs = { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
            const int halfAlong = 3, halfLat = 2;
            float roomLen = halfAlong * 1.6f + 1.6f;   // 방 중심에서 끝까지 (m)
            float roomWid = halfLat * 1.6f + 1.6f;

            bool TryBuild(LumpInfo lump)
            {
                foreach (var d in dirs)
                {
                    bool alongX = Mathf.Abs(d.x) > 0.5f;
                    float ext = alongX ? (lump.Max.x - lump.Min.x) * 0.5f : (lump.Max.z - lump.Min.z) * 0.5f;
                    float floorY = lump.Centroid.y - 1.9f;
                    Vector3 roomCenter = lump.Centroid + d * (ext + roomLen - 0.9f);
                    roomCenter.y = floorY;

                    float hx = (alongX ? roomLen : roomWid) + 1f, hz = (alongX ? roomWid : roomLen) + 1f;
                    if (roomCenter.x - hx < 2f || roomCenter.x + hx > 62f || roomCenter.z - hz < 2f || roomCenter.z + hz > 62f) continue;
                    if (roomCenter.x - hx < 24f && roomCenter.z + hz > 24f && roomCenter.z - hz < 40f) continue;   // 입구 트렌치
                    var bmin = new Vector3(Mathf.Min(roomCenter.x - hx, lump.Min.x - 1f), floorY - 1f, Mathf.Min(roomCenter.z - hz, lump.Min.z - 1f));
                    var bmax = new Vector3(Mathf.Max(roomCenter.x + hx, lump.Max.x + 1f), floorY + 6f, Mathf.Max(roomCenter.z + hz, lump.Max.z + 1f));
                    // 방 상자에 걸린 광맥: 대상이 광맥이면 대상 자신 말고 다른 광맥이 걸린 방향은 건너뛰고,
                    // 대상이 광석 덩어리면 걸린 광맥을 모암으로 되돌린다(광맥은 못 깎아 방에 기둥으로 남기 때문 — 개수는 로그).
                    int veinSamples = CountVeinSamples(w, bmin, bmax);
                    int cleared = 0;
                    if (VeinDistribution.IsVein(lump.Type))
                    {
                        if (veinSamples > lump.Samples) continue;
                    }
                    else if (veinSamples > 0)
                    {
                        cleared = ClearVeins(w, bmin, bmax);
                    }

                    var blocked = new bool[256];
                    blocked[ProtectedMaterial] = true;
                    bool protect = !VeinDistribution.IsVein(lump.Type);   // 광맥은 어차피 못 깎는다
                    if (protect) SetLumpProtected(w, lump, true);
                    CarveRoom(w, roomCenter, alongX ? halfAlong : halfLat, alongX ? halfLat : halfAlong, blocked);
                    if (protect) SetLumpProtected(w, lump, false);
                    w.FlushDirtyChunks();

                    // 눈은 덩어리 면(중심에서 반 크기 떨어진 곳)에서 faceDistance 앞.
                    float standOff = ext + faceDistance;
                    Vector3 camXZ = lump.Centroid + d * standOff;
                    Vector3 eye = EyeAt(w, camXZ.x, camXZ.z, floorY + 3f, floorY + EyeHeight);
                    Debug.Log($"[검증] {label} 장면: {Describe(lump)}, 크기 {lump.Max - lump.Min}, 방 방향 {d}, 방 중심 {roomCenter}, 눈 {eye}, 덩어리까지 {standOff:0.0}m, 방에서 모암으로 되돌린 광맥 표본 {cleared}개");

                    s.Shots.Add(new ShotSpec
                    {
                        File = file,
                        Position = eye,
                        LookAt = new Vector3(lump.Centroid.x, Mathf.Max(lump.Centroid.y, eye.y - 1f), lump.Centroid.z),
                        Caption = $"{label}({lump.Type} {lump.Samples * WorldSettings.SampleVolume:0.0}m³)이 벽에서 드러난 모습 — 눈높이, 덩어리 중심까지 {standOff:0.0}m",
                    });
                    return true;
                }
                return false;
            }

            foreach (var lump in inWindow)
                if (TryBuild(lump)) return s;

            foreach (var lump in lumps)
            {
                if (-lump.Centroid.y > 58f) continue;
                if (TryBuild(lump)) return s;
            }

            Debug.LogWarning($"[검증] {label} 장면: 조건에 맞는 덩어리를 못 찾았다");
            return s;
        }

        // ── 장면: 광석 색 견본 (74) ──

        /// <summary>
        /// 구리·철·금·다이아·에메랄드를 단단한 돌 벽에 박아 모암 대비를 한 장에 본다. 진짜 덩어리는 깊이마다 종류가 달라(다이아·에메랄드는 40 아래)
        /// 한 장면에 다 못 모이므로 벽 뒤에 광석 재질 구를 묻은 견본이다 — 깎인 벽이 구를 자르는 자리에 원형 광석면이 드러난다.
        /// </summary>
        static TerrainScene BuildSwatchScene()
        {
            var s = NewTerrainScene("swatch");
            var w = s.World;

            float floorY = -17f;   // 단단한 돌(깊이 12~24)
            const int halfX = 3, halfZ = 1;
            float hx = halfX * 1.6f + 2.6f, hz = halfZ * 1.6f + 2.6f;
            FindClearSite(w, hx, hz, floorY - 1f, floorY + 6f, new Vector2(44f, 20f), out var site);

            CarveRoom(w, new Vector3(site.x, floorY, site.y), halfX, halfZ);
            w.FlushDirtyChunks();

            BlockType[] ores = { BlockType.CopperOre, BlockType.IronOre, BlockType.GoldOre, BlockType.DiamondOre, BlockType.EmeraldOre };
            float zEye = site.y - 0.2f;
            for (int n = 0; n < ores.Length; n++)
            {
                float x = site.x + (n - 2) * 1.4f;
                float y = floorY + 1.6f;
                if (!VoxelRaycast.Raycast(w, new Vector3(x, y, zEye), Vector3.forward, 8f, out var hit))
                {
                    Debug.LogWarning($"[검증] 견본 {ores[n]}: 벽을 못 찾았다");
                    continue;
                }
                // 벽이 휘어 구가 표본을 몇 개 못 거치면(다이아몬드가 2개였다) 6개 이상이 될 때까지 구를 키운다.
                int stamped = 0;
                float radius = 0.72f;
                for (; radius <= 1.12f && stamped < 6; radius += 0.1f)
                    stamped += StampMaterialSphere(w, hit.Point - hit.Normal * 0.25f, radius, ores[n]);
                Debug.Log($"[검증] 견본 {ores[n]}: 벽 (x {x:0.0}, z {hit.Point.z:0.00}), 칠한 표본 {stamped}개 (구 반지름 {radius - 0.1f:0.00}m)");
            }
            w.FlushDirtyChunks();

            Vector3 eye = EyeAt(w, site.x, zEye, floorY + 3f, floorY + EyeHeight);
            s.Shots.Add(new ShotSpec
            {
                File = "74_b1_ore_swatch.png",
                Position = eye,
                LookAt = new Vector3(site.x, eye.y - 0.1f, site.y + 3f),
                Caption = "광석 색 견본 — 왼쪽부터 구리·철·금·다이아·에메랄드가 단단한 돌 벽에서 구분되는가 (벽까지 약 3.4m)",
            });
            return s;
        }

        // ── 장면: 지층 띠 (75, 76, 77) ──

        /// <summary>
        /// 지표에서 깊이 44까지 판 길고 넓은 구덩이(x 24~46, z 약 29~38). 드릴 구를 격자로 겹쳐 판다.
        /// 한쪽 끝에서 반대쪽 끝 벽을 보면 구덩이 벽의 지층 띠(암반 A 깊이 10~11 / B 25~26 / C 38~39)가 수평으로 가로지른다.
        /// 광맥 재질은 이 구덩이 안에서만 모암으로 되돌렸다.
        /// </summary>
        static TerrainScene BuildStrataScene()
        {
            var s = NewTerrainScene("strata");
            var w = s.World;

            const float xa = 24f, xb = 46f;
            float[] lanes = { 30.5f, 32f, 33.5f, 35f, 36.5f };
            int cleared = ClearVeins(w, new Vector3(xa - 3f, -46f, 26f), new Vector3(xb + 3f, 1f, 41f));

            var drill = new DigStats();
            for (float y = -1.0f; y > -43.0f; y -= 1.5f)
                for (float x = xa; x <= xb + 0.01f; x += 1.5f)
                    foreach (float z in lanes)
                        Dig(w, new Vector3(x, y, z), 1.6f, PickaxeTier.Drill, null, drill);
            w.FlushDirtyChunks();
            Debug.Log($"[검증] 지층 구덩이: x {xa}~{xb}, z {lanes[0]}~{lanes[lanes.Length - 1]} (+-1.6), 깊이 0~43. 광맥 표본 {cleared}개를 모암으로 되돌림, " +
                      $"틱 {drill.Calls}회, 깎은 표본 {drill.Changed:N0}개 / {drill.Removed:0}m³ (그중 암반 A {drill.BedrockA:0.0}m³)");

            float zc = 33.5f;
            Vector3 farEnd(float y) => new Vector3(xb + 1.4f, y, zc);

            s.Shots.Add(new ShotSpec
            {
                File = "75_b1_strata_A_B.png",
                Position = new Vector3(xa + 0.6f, -17.5f, zc),
                LookAt = farEnd(-17.5f),
                Caption = "구덩이 벽 지층 띠(관찰용 카메라 — 구덩이 허공 깊이 17.5): 암반 A(청록, 깊이 10~11)와 암반 B(자주, 25~26)가 수평 띠로 보이는가",
            });
            s.Shots.Add(new ShotSpec
            {
                File = "76_b1_strata_B_C.png",
                Position = new Vector3(xa + 0.6f, -32f, zc),
                LookAt = farEnd(-32f),
                Caption = "구덩이 벽 지층 띠(관찰용 카메라 — 깊이 32): 암반 B(자주)와 암반 C(거의 검정, 38~39), 아래 규암(남색)",
            });

            return s;
        }

        // ── 장면: 곡괭이 등급 비교 (77) ──

        /// <summary>
        /// 눈높이(바닥 -12.6 + 1.56 = -11.04)가 암반 A 띠(y -12~-10)의 한가운데에 오도록 드릴로 판 작은 방 안에서, 그 벽의 띠 높이에
        /// 곡괭이(반지름 0.8m)를 세 번 조준한다 — 게임과 같이 조준점 재질을 그 티어가 못 깎으면 아무것도 안 깎는다.
        ///   왼쪽  나무로 띠 한가운데(y -11) 조준: 못 깎음 (빨강 고리)
        ///   가운데 나무로 띠 바로 위(y -9.7, 약한 돌) 조준: 위쪽 돌만 깎이고 띠는 평평하게 남음
        ///   오른쪽 철로 띠 한가운데 조준: 띠째 깎임
        /// </summary>
        static TerrainScene BuildTiersScene()
        {
            var s = NewTerrainScene("tiers");
            var w = s.World;

            const float floorY = -12.6f;
            const int halfX = 2, halfZ = 1;
            float hx = halfX * 1.6f + 1.6f + 1f, hz = halfZ * 1.6f + 1.6f + 1f;
            FindClearSite(w, hx, hz, floorY - 1f, floorY + 6f, new Vector2(44f, 20f), out var site);
            CarveRoom(w, new Vector3(site.x, floorY, site.y), halfX, halfZ);
            w.FlushDirtyChunks();

            float zEye = site.y + 0.8f;   // 벽(약 site.y+3.2)까지 2.4m
            Vector3 eye = EyeAt(w, site.x, zEye, floorY + 3f, floorY + EyeHeight);
            Debug.Log($"[검증] 곡괭이 비교 방: 자리 ({site.x:0.0},{site.y:0.0}), 눈 {eye} (띠 한가운데 y -11 과 {Mathf.Abs(eye.y + 11f):0.00}m 차이)");

            float[] tx = { site.x - 1.7f, site.x, site.x + 1.7f };
            float[] ty = { -11.0f, -9.7f, -11.0f };
            PickaxeTier[] tt = { PickaxeTier.Wood, PickaxeTier.Wood, PickaxeTier.Iron };
            string[] names = { "나무 @띠 한가운데", "나무 @띠 바로 위", "철 @띠 한가운데" };
            var wallHits = new Vector3[3];
            var stats = new DigStats[3];
            for (int n = 0; n < 3; n++)
            {
                stats[n] = new DigStats();
                if (!VoxelRaycast.Raycast(w, new Vector3(tx[n], ty[n], zEye), Vector3.forward, 8f, out var hit))
                {
                    Debug.LogWarning($"[검증] 곡괭이 비교 {names[n]}: 벽을 못 찾았다");
                    continue;
                }
                wallHits[n] = hit.Point;
                bool gate = BlockDatabase.CanBreak(hit.Type, tt[n]);
                if (gate) Dig(w, hit.Point, 0.8f, tt[n], null, stats[n]);
                Debug.Log($"[검증] 곡괭이 비교 {names[n]}: 조준점 {hit.Point} 재질 {hit.Type}, 거리 {hit.Distance:0.00}m, 관문 통과={gate}, " +
                          $"바뀐 표본 {stats[n].Changed}개, 깎인 부피 {stats[n].Removed:0.000}m³ (암반 A {stats[n].BedrockA:0.000}m³), 구 안에 남은 못 깎는 고체 {stats[n].SkippedAtEnd}개");
            }
            w.FlushDirtyChunks();

            var indicators = new List<CarveIndicator>();
            s.Shots.Add(new ShotSpec
            {
                File = "77_b1_pickaxe_tiers.png",
                Position = eye,
                LookAt = new Vector3(site.x, eye.y + 0.3f, site.y + 5f),
                Caption = "곡괭이 등급 비교(왼쪽부터): 나무로 암반 A 한가운데 조준=못 깎음(빨강 고리) / 나무로 띠 바로 위 조준=띠만 평평하게 남음 / 철로 조준=띠째 깎임 (눈높이, 벽까지 약 2.4m)",
                Prepare = () =>
                {
                    ClearIndicators(indicators);
                    if (wallHits[0] == Vector3.zero) return;
                    var go = new GameObject("CarveIndicator_wood_blocked");
                    var ind = go.AddComponent<CarveIndicator>();
                    ind.SetTarget(wallHits[0], w.Field.SurfaceNormal(wallHits[0]), 0.8f, IndicatorBlocked);
                    indicators.Add(ind);
                },
                Cleanup = () => ClearIndicators(indicators),
            });
            return s;
        }

        // ── 장면: 입구 (79) ──

        /// <summary>지상 평지에서 경사로 입구를 내려다보는 장면. 경사로 박스는 SurfaceWorld 가 만든다.</summary>
        static TerrainScene BuildEntranceScene()
        {
            var s = NewTerrainScene("entrance");

            var surfaceGo = new GameObject("SurfaceWorld");
            surfaceGo.transform.SetParent(s.Root.transform, false);
            surfaceGo.AddComponent<SurfaceWorld>().Build(s.World);

            float rampZ = 31.5f;
            s.Shots.Add(new ShotSpec
            {
                File = "79_b1_entrance.png",
                Position = new Vector3(0.6f, 1.56f, rampZ),
                LookAt = new Vector3(12f, -4.6f, rampZ),
                Caption = "광산 입구 앞(x=0.6, 트렌치 시작 1.4m 전)에서 경사로 아래를 내려다본 모습 (눈높이 1.56m): 경사로 박스, 트렌치 벽, 착지면",
            });
            s.Shots.Add(new ShotSpec
            {
                File = "79b_b1_entrance_rim.png",
                Position = new Vector3(3.2f, 1.56f, 29.2f),
                LookAt = new Vector3(11f, -4f, 31.8f),
                Caption = "트렌치 가장자리(z=29.2)에 서서 경사로 아래를 본 모습 (눈높이 1.56m)",
            });
            s.Shots.Add(new ShotSpec
            {
                File = "79c_b1_entrance_ground.png",
                Position = new Vector3(-12f, 1.56f, rampZ),
                LookAt = new Vector3(8f, -1.5f, rampZ),
                Caption = "지상 평지(x=-12)에서 광산 입구 쪽을 본 모습 — 지상 박스 바닥(초록)과 광산 지표(흙)가 y=0 에서 이어진다",
            });
            return s;
        }

        // ── 장면: 입구 확장 단계별 (80~82) ──

        /// <summary>
        /// 입구 확장 1/2/3단계 — 같은 카메라 자리(착지에서 끝 벽을 보는 각도 + 트렌치 위에서 내려다보는 각도 + 스케일 기준 상자 각도)를 단계마다 찍어 비교한다.
        /// 확장은 상점이 쓰는 것과 같은 코드(<see cref="EntranceExpander.TryExpand"/>, 순서대로)로 판다. 3컷째의 상자는 차량 자리표시자가 아니라
        /// **명세 크기(VehicleSpec.BodySize) 상자**다 — 문이 그 차량에게 얼마나 큰지 눈으로 보려는 스케일 기준이다 (실제 모델은 나중에 따로 만든다).
        /// </summary>
        static TerrainScene BuildEntranceStageScene(int stage)
        {
            var s = NewTerrainScene($"entrance_stage{stage}");

            var surfaceGo = new GameObject("SurfaceWorld");
            surfaceGo.transform.SetParent(s.Root.transform, false);
            var surface = surfaceGo.AddComponent<SurfaceWorld>();
            surface.Build(s.World);

            for (int st = EntranceStages.First + 1; st <= stage; st++)
            {
                var plan = EntranceExpander.TryExpand(s.World, st, default);
                if (!plan.Applied) throw new InvalidOperationException($"입구 {st}단계 확장이 거부됐다: {plan.Reason}");
                Debug.Log($"[검증] 입구 {st}단계({EntranceStages.Name(st)}): 문 {EntranceStages.DoorWidth(st):0.#} x {EntranceStages.DoorHeight(st):0.#}m, " +
                          $"바뀐 표본 {plan.ChangeCount:N0}개, 깎은 부피 {plan.RemovedVolume:0.0} m³");
            }
            s.World.FlushDirtyChunks();

            const float z = 31.5f;
            string tag = $"입구 {stage}단계({EntranceStages.Name(stage)})";
            string number = (80 + stage - 1).ToString();
            float eyeY = EntranceStages.FloorY + EyeHeight;   // 착지면 위 눈높이

            s.Shots.Add(new ShotSpec
            {
                File = $"{number}_entrance_stage{stage}_wall.png",
                Position = new Vector3(11.3f, eyeY, z),
                LookAt = new Vector3(15.2f, EntranceStages.FloorY + 1.1f, z),
                Fov = 70f,
                Caption = $"{tag}: 착지 시작(x=11.3, 눈높이 1.56m)에서 끝 벽(x=15)을 본 모습" +
                          (stage > 1 ? $" — 문 폭 {EntranceStages.DoorWidth(stage):0.#}m x 높이 {EntranceStages.DoorHeight(stage):0.#}m" : " — 문 없음, 닫힌 벽"),
            });
            s.Shots.Add(new ShotSpec
            {
                File = $"{number}b_entrance_stage{stage}_above.png",
                Position = new Vector3(5.0f, 4.5f, z),
                LookAt = new Vector3(15.3f, -4.2f, z),
                Fov = 65f,
                Caption = $"{tag}: 트렌치 위(x=5, 높이 4.5m)에서 경사로·착지·끝 벽을 내려다본 모습",
            });

            // 스케일 기준 상자: 단계가 맞는 차량의 명세 크기 상자를 문 입구에 세운다 (1단계는 트럭 — 문이 없어 벽 앞에 선다).
            VehicleKind kind = stage >= 3 ? VehicleKind.LargeTruck : stage == 2 ? VehicleKind.Atv : VehicleKind.LargeTruck;
            Vector3 body = VehicleSpec.BodySize(kind);                       // (폭, 높이, 길이)
            float centerX = stage == 1 ? 15f - body.z * 0.5f - 0.05f        // 벽 앞
                                       : 15f + body.z * 0.5f;               // 문 안쪽으로 한 차체 길이
            GameObject box = null;
            s.Shots.Add(new ShotSpec
            {
                File = $"{number}c_entrance_stage{stage}_scale.png",
                // 1단계는 문이 없어 상자(3m)가 끝 벽 바로 앞(x≈12~15)에 서므로 착지 시작(x=11.3)에서는 화면을 다 가린다 — 경사로 중턱(x=6, 눈높이 1.56m)에서 멀리 본다.
                Position = stage == 1 ? new Vector3(6.0f, -2.222f + EyeHeight, z - 0.4f) : new Vector3(11.3f, eyeY + 0.5f, z - 0.4f),
                LookAt = stage == 1 ? new Vector3(14.0f, EntranceStages.FloorY + 1.2f, z) : new Vector3(15.5f, EntranceStages.FloorY + 1.2f, z),
                Fov = 70f,
                Caption = $"{tag}: {VehicleSpec.DisplayName(kind)} 명세 크기 상자({body.x:0.#} x {body.y:0.#} x {body.z:0.#}m, 폭·높이·길이)를 " +
                          (stage == 1 ? "끝 벽 앞에 세우고 경사로 중턱(x=6)에서 본 모습 — 문이 없어 들어갈 수 없다" : "문 안에 세운 모습 — 스케일 기준일 뿐 충돌 몸체(폭의 85%)가 아니다"),
                Prepare = () =>
                {
                    box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    box.name = "ScaleBox";
                    box.transform.SetParent(s.Root.transform, false);
                    UnityEngine.Object.DestroyImmediate(box.GetComponent<Collider>());
                    box.GetComponent<Renderer>().sharedMaterial = surface.CreateUnlitMaterial(VehicleSpec.BodyColor(kind));
                    box.transform.localScale = body;
                    // 길이 축(local z)이 +X 를 보도록 yaw 90°, 발바닥 = 착지면
                    box.transform.SetPositionAndRotation(new Vector3(centerX, EntranceStages.FloorY + body.y * 0.5f, z), Quaternion.Euler(0f, 90f, 0f));
                },
                Cleanup = () =>
                {
                    if (box != null) UnityEngine.Object.DestroyImmediate(box);
                    box = null;
                },
            });
            return s;
        }

        // ── 장면: 차량 (83~85) ──

        /// <summary>장면에 SurfaceWorld(지상 박스·경사로·상점·머티리얼 공장)를 붙인다. 차량 몸통 머티리얼이 여기서 나온다.</summary>
        static SurfaceWorld AddSurface(TerrainScene s)
        {
            var surfaceGo = new GameObject("SurfaceWorld");
            surfaceGo.transform.SetParent(s.Root.transform, false);
            var surface = surfaceGo.AddComponent<SurfaceWorld>();
            surface.Build(s.World);
            return surface;
        }

        /// <summary>
        /// 진짜 <see cref="Vehicle"/>(충돌 크기의 캡슐 자리표시자 + 앞 표식)을 이 장면에 세운다. 게임이 쓰는 것과 같은 머티리얼 공장(<see cref="SurfaceWorld.CreateUnlitMaterial"/>)과 몸통 색을 쓴다.
        /// 배치모드(에디터, 재생 아님)라 물리 틱은 돌지 않는다 — 발 위치와 방향을 직접 놓는다. foot 은 CharacterController 원점(지면 + skin)이다.
        /// </summary>
        static Vehicle SpawnVehicle(TerrainScene s, SurfaceWorld surface, VehicleKind kind, Vector3 foot, float yawDeg)
        {
            var go = new GameObject("VehicleYard_" + kind);
            go.transform.SetParent(s.Root.transform, false);
            var yard = go.AddComponent<VehicleYard>();
            yard.enabled = false;
            yard.world = s.World;
            var marker = surface.CreateUnlitMaterial(new Color(0.95f, 0.93f, 0.80f));
            var v = yard.Build(kind, surface.CreateUnlitMaterial(VehicleSpec.BodyColor(kind)), marker);
            v.gameObject.SetActive(true);
            v.transform.SetPositionAndRotation(foot, Quaternion.Euler(0f, yawDeg, 0f));
            return v;
        }

        /// <summary>
        /// 입구 2단계 문(2.2 x 2.2m)과 **진짜 ATV**(차체 캡슐 2.0 x 2.0 x 2.0m). 문 폭 여유는 한쪽 0.1m, 높이 여유는 0.2m다.
        /// 컷 a: 문 앞에 선 모습(착지에서 비스듬히) / b: 문틀 안으로 들어간 모습(정면) / c: 트렌치 위에서 내려다본 모습.
        /// </summary>
        static TerrainScene BuildVehicleDoorScene()
        {
            var s = NewTerrainScene("vehicle_door");
            var surface = AddSurface(s);
            var plan = EntranceExpander.TryExpand(s.World, 2, default);
            if (!plan.Applied) throw new InvalidOperationException($"입구 2단계 확장이 거부됐다: {plan.Reason}");
            s.World.FlushDirtyChunks();

            const float z = 31.5f;
            float floor = EntranceStages.FloorY;
            float skin = VehicleSpec.SkinWidth(VehicleKind.Atv);
            var atv = SpawnVehicle(s, surface, VehicleKind.Atv, new Vector3(13.9f, floor + skin, z), 90f);
            Vector3 body = VehicleSpec.BodySize(VehicleKind.Atv);
            string size = $"ATV 차체 {body.x:0.#} x {body.y:0.#} x {body.z:0.#}m(폭·높이·길이), 2단계 문 {EntranceStages.DoorWidth(2):0.#} x {EntranceStages.DoorHeight(2):0.#}m";

            s.Shots.Add(new ShotSpec
            {
                File = "83_vehicle_door_front.png",
                Position = new Vector3(9.4f, floor + EyeHeight, 30.55f),
                LookAt = new Vector3(14.6f, floor + 0.9f, 31.6f),
                Fov = 70f,
                Caption = $"입구 2단계 문 앞에 선 ATV — 착지(x=9.4, 눈높이)에서 비스듬히. {size}",
            });
            s.Shots.Add(new ShotSpec
            {
                File = "83b_vehicle_door_inside.png",
                Position = new Vector3(10.8f, floor + EyeHeight, z),
                LookAt = new Vector3(16.6f, floor + 0.9f, z),
                Fov = 55f,
                Prepare = () => atv.transform.position = new Vector3(16.6f, floor + skin, z),
                Caption = $"문틀 안(차체 x 15.6~17.6)으로 들어간 ATV — 착지(x=10.8)에서 정면. {size}",
            });
            s.Shots.Add(new ShotSpec
            {
                File = "83c_vehicle_door_above.png",
                Position = new Vector3(6.2f, 4.2f, 28.4f),
                LookAt = new Vector3(15.2f, floor + 0.6f, 31.5f),
                Fov = 62f,
                Prepare = () => atv.transform.position = new Vector3(13.4f, floor + skin, z),
                Caption = $"트렌치 위(x=6.2, 높이 4.2m)에서 내려다본 문 앞 ATV (x=13.4). {size}",
            });
            return s;
        }

        /// <summary>
        /// 37도 굴과 실제 차량을 촬영한다. ATV는 한 줄, 트럭은 같은 중심선에서 1m 높여 두 줄을 판다.
        /// 앞면과 축 평면으로 자른 옆 단면에서 차체와 갱도의 여유를 확인한다.
        /// </summary>
        static TerrainScene BuildVehicleTunnelScene(VehicleKind kind = VehicleKind.Atv, string number = "84", string stem = "vehicle_tunnel")
        {
            string who = VehicleSpec.DisplayName(kind);
            var s = NewTerrainScene(stem);
            var w = s.World;
            var surface = AddSurface(s);

            const float angle = 37f, z = 18f, x0 = 14f, length = 26f, r = 1.6f;
            float sin = Mathf.Sin(angle * Mathf.Deg2Rad), cos = Mathf.Cos(angle * Mathf.Deg2Rad);
            Vector3 dir = new Vector3(cos, -sin, 0f);
            Vector3 eye0 = new Vector3(x0, 1.2f, z);

            int cleared = ClearVeins(w, new Vector3(x0 - 2f, -22f, z - 3.5f), new Vector3(x0 + 26f, 2f, z + 3.5f));
            var stats = new DigStats();
            int spheres = 0;
            bool needsRoofRow = kind != VehicleKind.Atv;
            for (float t = 1.5f; t <= length; t += 1.5f)
            {
                Dig(w, eye0 + dir * t, r, PickaxeTier.Drill, null, stats);
                spheres++;
                if (!needsRoofRow) continue;
                Dig(w, eye0 + dir * t + Vector3.up, r, PickaxeTier.Drill, null, stats);
                spheres++;
            }
            w.FlushDirtyChunks();
            Debug.Log($"[검증] 차량 갱도 장면: {angle:0}도 경사, 드릴 구 {spheres}개(r={r}, 간격 1.5m), 광맥 표본 {cleared}개를 모암으로 되돌림, 틱 {stats.Calls}회, 깎은 부피 {stats.Removed:0.0}m³");

            // 편집 모드에는 접촉 콜백이 없으므로 앞뒤 바닥 점에서 촬영용 평균 법선을 구한다.
            Vector3 axisPoint = eye0 + dir * 14f;
            float sampleOffset = 1.5f;
            if (!VoxelRaycast.Raycast(w, axisPoint, Vector3.down, 6f, out var floorHit)
                || !VoxelRaycast.Raycast(w, axisPoint - dir * sampleOffset, Vector3.down, 6f, out var high)
                || !VoxelRaycast.Raycast(w, axisPoint + dir * sampleOffset, Vector3.down, 6f, out var low))
                throw new InvalidOperationException($"갱도 바닥을 못 찾았다 ({axisPoint})");

            Vector3 groundUp = Vector3.Cross(Vector3.forward, low.Point - high.Point).normalized;
            Vector3 foot = VehicleYard.FootFor(kind, floorHit.Point, groundUp);
            var vehicle = SpawnVehicle(s, surface, kind, foot, 270f);
            var body = vehicle.transform.Find("Body");
            body.localRotation = Quaternion.FromToRotation(Vector3.up, vehicle.transform.InverseTransformDirection(groundUp));
            float visualTilt = Vector3.Angle(Vector3.up, body.up);
            Debug.Log($"[검증] 차량 갱도 장면: {who} 발 {foot:0.00}, 축 기울기 {angle:0}도, 바닥 표본으로 설정한 겉모습 {visualTilt:0.0}도, 물리 {Vector3.Angle(Vector3.up, vehicle.transform.up):0.0}도, 깊이 {-foot.y:0.0}m");
            Vector3 bodyCenter = body.position;

            Vector3 upAxis = eye0 + dir * 7f;   // 같은 축 위, 차보다 위쪽
            s.Shots.Add(new ShotSpec
            {
                File = $"{number}_{stem}_front.png",
                Position = upAxis + Vector3.up * 0.2f,
                LookAt = bodyCenter,
                Fov = 62f,
                Caption = $"{angle:0}도 드릴 {(needsRoofRow ? "두 줄" : "한 줄")} 갱도 안의 {who} — 위쪽에서 앞면을 본 모습. 차체 캡슐 폭 {VehicleSpec.BodyWidth(kind):0.#}m, 겉모습 {visualTilt:0.0}도, 충돌 캡슐은 직립",
            });

            int cutSamples = 0;
            s.Shots.Add(new ShotSpec
            {
                File = $"{number}b_{stem}_side.png",
                Position = new Vector3(foot.x, bodyCenter.y + 0.4f, z - 9.5f),
                LookAt = bodyCenter,
                Fov = 48f,
                Prepare = () =>
                {
                    // 축 평면(z)을 기준으로 가까운 쪽 반을 잘라 낸다 — 단면이 보이게. 표본 중심이 z 보다 작은 것만.
                    var f = w.Field;
                    int i0 = Mathf.Max(0, WorldSettings.SampleIndexOf(foot.x - 11f)), i1 = Mathf.Min(DensityField.SX - 1, WorldSettings.SampleIndexOf(foot.x + 11f));
                    int j0 = Mathf.Max(0, WorldSettings.SampleIndexOfY(foot.y - 8f)), j1 = Mathf.Min(DensityField.SY - 1, WorldSettings.SampleIndexOfY(foot.y + 9f));
                    int k0 = Mathf.Max(0, WorldSettings.SampleIndexOf(z - 11f)), k1 = Mathf.Min(DensityField.SZ - 1, WorldSettings.SampleIndexOf(z) - 1);
                    for (int j = j0; j <= j1; j++)
                    for (int k = k0; k <= k1; k++)
                    for (int i = i0; i <= i1; i++)
                    {
                        int n = DensityField.Index(i, j, k);
                        if (f.Density[n] != 0) { f.Density[n] = 0; cutSamples++; }
                    }
                    w.MarkDirtyRange(i0, j0, k0, i1, j1, k1);
                    w.FlushDirtyChunks();
                    Debug.Log($"[검증] 차량 갱도 단면: 축 평면 앞쪽 표본 {cutSamples:N0}개를 잘라 냈다");
                },
                Caption = $"{angle:0}도 갱도를 축 평면으로 반 잘라 옆에서 본 단면 — {who} 차체 캡슐(길이 {VehicleSpec.BodyLength(kind):0.#}m x 높이 {VehicleSpec.BodyHeight(kind):0.#}m)가 경사 바닥과 맺는 관계",
            });
            return s;
        }

        /// <summary>
        /// 지상(입구 앞 평지)에 선 진짜 ATV 전경. 같은 카메라 높이(눈높이 1.56m)에서 앞쪽 3/4 과 뒤쪽 3/4 두 각도 — 입구 경사로 쪽과 크기를 견준다.
        /// </summary>
        static TerrainScene BuildVehicleSurfaceScene()
        {
            var s = NewTerrainScene("vehicle_surface");
            var surface = AddSurface(s);
            s.World.FlushDirtyChunks();

            float skin = VehicleSpec.SkinWidth(VehicleKind.Atv);
            Vector3 foot = new Vector3(-4.2f, skin, 27.6f);
            const float yaw = 35f;
            SpawnVehicle(s, surface, VehicleKind.Atv, foot, yaw);
            Vector3 bodyCenter = foot + Vector3.up * Vehicle.BodyCenterOffsetY(VehicleKind.Atv);
            Vector3 body = VehicleSpec.BodySize(VehicleKind.Atv);
            string size = $"ATV 차체 {body.x:0.#} x {body.y:0.#} x {body.z:0.#}m, 초록 4륜 모델";

            s.Shots.Add(new ShotSpec
            {
                File = "85_vehicle_surface_front.png",
                Position = new Vector3(1.8f, EyeHeight, 32.5f),
                LookAt = bodyCenter,
                Fov = 62f,
                Caption = $"지상 평지의 ATV — 앞쪽 3/4 (눈높이 1.56m, 약 8m 거리). {size}",
            });
            s.Shots.Add(new ShotSpec
            {
                File = "85b_vehicle_surface_rear.png",
                Position = new Vector3(-10.5f, EyeHeight, 21.5f),
                LookAt = bodyCenter,
                Fov = 62f,
                Caption = $"같은 ATV 를 입구 쪽에서 본 뒤쪽 3/4 (눈높이 1.56m, 약 7m 거리) — 입구 경사로가 곁에 보인다. {size}",
            });
            return s;
        }

        // ── 장면: 트럭 (86~89, 4c) ──

        /// <summary>세운 입구 단계 stage 의 월드를 만든다 (상점이 쓰는 것과 같은 <see cref="EntranceExpander.TryExpand"/>, 순서대로).</summary>
        static TerrainScene NewEntranceVehicleScene(string name, int stage, out SurfaceWorld surface)
        {
            var s = NewTerrainScene(name);
            surface = AddSurface(s);
            for (int st = EntranceStages.First + 1; st <= stage; st++)
            {
                var plan = EntranceExpander.TryExpand(s.World, st, default);
                if (!plan.Applied) throw new InvalidOperationException($"입구 {st}단계 확장이 거부됐다: {plan.Reason}");
            }
            s.World.FlushDirtyChunks();
            return s;
        }

        /// <summary>
        /// 입구 3단계 문(3.0 x 3.5m)과 대형 트럭(차체 캡슐 2.5 x 3.0 x 2.5m). 문 폭 여유는 한쪽 0.25m다.
        /// 컷 a: 문 앞 착지에 선 트럭을 트렌치 옆 위(지표)에서 비스듬히 내려다본 모습 / b: 문 안으로 들어간 트럭을 착지에서 정면으로 / c: 문턱을 반쯤 넘은 트럭을 위에서.
        /// 문 안쪽(x>15)은 지표(y=0) 흙 속이라 위에서는 안 보인다 — b 컷이 문 안을 본다.
        /// </summary>
        static TerrainScene BuildTruckDoorScene()
        {
            var s = NewEntranceVehicleScene("vehicle_truck_door", 3, out var surface);
            const float z = 31.5f;
            const VehicleKind kind = VehicleKind.LargeTruck;
            float floor = EntranceStages.FloorY;
            float skin = VehicleSpec.SkinWidth(kind);
            var truck = SpawnVehicle(s, surface, kind, new Vector3(11.9f, floor + skin, z), 90f);
            Vector3 body = VehicleSpec.BodySize(kind);
            string size = $"대형 트럭 차체 {body.x:0.#} x {body.y:0.#} x {body.z:0.#}m(폭·높이·길이), 3단계 문 {EntranceStages.DoorWidth(3):0.#} x {EntranceStages.DoorHeight(3):0.#}m";

            s.Shots.Add(new ShotSpec
            {
                File = "86_truck_door3_approach.png",
                Position = new Vector3(17.6f, floor + EyeHeight, z),
                LookAt = new Vector3(11.9f, floor + 1.5f, z),
                Fov = 62f,
                Caption = $"입구 3단계 문 앞 착지(x=11.9)에 선 대형 트럭 — 문 안(x=17.6)에서 착지 쪽을 돌아본 모습. 문 3.0 x 3.5m 가 트럭 앞면(3 x 3m)을 둘러싼다. {size}",
            });
            s.Shots.Add(new ShotSpec
            {
                File = "86a_truck_door3_above.png",
                Position = new Vector3(9.3f, 6.0f, 28.4f),
                LookAt = new Vector3(13.6f, floor + 0.2f, z),
                Fov = 62f,
                Caption = $"같은 대형 트럭(x=11.9)을 지표(트렌치 옆 높이 6m)에서 비스듬히 내려다본 모습 — 차체 폭이 트렌치 폭(3.0m)을 꽉 채운다. {size}",
            });
            s.Shots.Add(new ShotSpec
            {
                File = "86b_truck_door3_inside.png",
                Position = new Vector3(11.3f, floor + EyeHeight, z),
                LookAt = new Vector3(16.5f, floor + 1.4f, z),
                Fov = 60f,
                Prepare = () => truck.transform.position = new Vector3(16.5f, floor + skin, z),
                Caption = $"문 안(차체 x 15~18)으로 들어간 대형 트럭 — 착지(x=11.3)에서 정면. 2.5m 차체가 3.0m 문을 지나며 한쪽 0.25m 여유가 있다. {size}",
            });
            s.Shots.Add(new ShotSpec
            {
                File = "86c_truck_door3_threshold.png",
                Position = new Vector3(9.4f, 6.5f, 28.2f),
                LookAt = new Vector3(14.6f, floor + 0.2f, z),
                Fov = 62f,
                Prepare = () => truck.transform.position = new Vector3(14.2f, floor + skin, z),
                Caption = $"문턱(x=15)을 반쯤 넘은 대형 트럭(차체 x 12.7~15.7) — 위에서 본 모습. 문 안쪽은 지표 흙 속이라 가려진다. {size}",
            });
            return s;
        }

        /// <summary>
        /// 입구 2단계 문(2.2 x 2.2m)에서 막힌 소형 트럭(차체 캡슐 2.5 x 3.0 x 2.5m, 주황). 2단계 문은 폭과 높이가 모두 부족하다 — 실제 Vehicle 로 돌린 시험
        /// (VehicleTruckTests 입구_2단계…)이 끝낸 자리(소형 14.12 · 대형 14.10)를 그대로 놓았다. 보이는 상자는 명세 크기라 문 폭(2.2)보다 넓어 문틀 흙 속을 파고든다 — 충돌 몸체가 상자보다 작아서 생기는 모습이다.
        /// 컷 a: 문 안쪽(x=17.9)에서 착지 쪽을 돌아본 모습 — 문틀 사이로 트럭 앞머리가 비집고 나온다 / b: 착지(x=10)에서 정면.
        /// </summary>
        static TerrainScene BuildTruckBlockedScene()
        {
            var s = NewEntranceVehicleScene("vehicle_truck_blocked", 2, out var surface);
            const float z = 31.5f;
            const VehicleKind kind = VehicleKind.SmallTruck;
            float floor = EntranceStages.FloorY;
            float skin = VehicleSpec.SkinWidth(kind);
            SpawnVehicle(s, surface, kind, new Vector3(14.12f, floor + skin, z), 90f);
            Vector3 body = VehicleSpec.BodySize(kind);
            string size = $"소형 트럭 차체 {body.x:0.#} x {body.y:0.#} x {body.z:0.#}m(폭·높이·길이), 2단계 문 {EntranceStages.DoorWidth(2):0.#} x {EntranceStages.DoorHeight(2):0.#}m";

            s.Shots.Add(new ShotSpec
            {
                File = "87_truck_door2_blocked_from_inside.png",
                Position = new Vector3(17.9f, floor + EyeHeight - 0.3f, z),
                LookAt = new Vector3(12.0f, floor + 1.3f, z),
                Fov = 62f,
                Caption = $"입구 2단계 문틀에서 막힌 소형 트럭(발 x=14.12) — 문 안(x=17.9)에서 착지 쪽을 돌아본 모습. {size}. 충돌 몸체는 문틀 모서리에 닿아 더 못 들어온다",
            });
            s.Shots.Add(new ShotSpec
            {
                File = "87b_truck_door2_blocked_front.png",
                Position = new Vector3(7.2f, floor + 3.4f, z),
                LookAt = new Vector3(13.5f, floor + 1.2f, z),
                Fov = 62f,
                Caption = $"같은 소형 트럭을 경사로(x=7.2) 위에서 본 모습 — 트럭 뒷면 너머로 문이 가려진다. {size}",
            });
            return s;
        }

        static TerrainScene BuildTruckObstacleHintScene()
        {
            var scene = NewEntranceVehicleScene("vehicle_truck_obstacle_hint", EntranceStages.Last, out var surface);
            var machinesGo = new GameObject("MachineYard");
            machinesGo.transform.SetParent(scene.Root.transform, false);
            var machines = machinesGo.AddComponent<MachineYard>();
            machines.world = scene.World;
            machines.boxMaterial = surface.CreateUnlitMaterial(new Color(0.52f, 0.40f, 0.24f));
            machines.BindConveyors(surface);
            var cell = new Vector3Int(SurfaceWorld.TrenchEndX + 2, (int)EntranceStages.FloorY, SurfaceWorld.TrenchMinZ);
            if (machines.InstallBox(cell) == null)
                throw new InvalidOperationException($"입구 상자를 {cell}에 설치하지 못했다");

            const VehicleKind kind = VehicleKind.LargeTruck;
            var start = new Vector3(-4f, VehicleSpec.SkinWidth(kind), EntranceStages.CenterZ);
            var truck = SpawnVehicle(scene, surface, kind, start, 90f);
            var vehicles = truck.GetComponentInParent<VehicleYard>();
            vehicles.Machines = machines;
            truck.Seat(start, 90f);
            for (int i = 0; i < 600; i++)
            {
                truck.Input = new VehicleInput { Move = Vector2.up, RouteBearingDeg = 90f };
                vehicles.Step(1f / 60f);
            }
            if (!truck.Blocked || truck.Motor.BlockingInstallCell != cell)
                throw new InvalidOperationException($"촬영 무대에서 트럭이 입구 상자에 막히지 않았다. 차 위치 {truck.Foot}");

            var interactor = machinesGo.AddComponent<ProjectMine.Player.SurfaceInteractor>();
            interactor.enabled = false;
            interactor.yard = machines;
            string hint = interactor.VehicleDriveHelp(truck);
            var hudGo = new GameObject("EntranceBlockerHUD");
            hudGo.transform.SetParent(scene.Root.transform, false);
            var hud = hudGo.AddComponent<HudView>();
            hud.Bind(new Finances(), null);

            scene.Shots.Add(new ShotSpec
            {
                File = "90_vehicle_truck_obstacle_hint.png",
                Position = truck.Foot + new Vector3(-2.6f, 5f, 0.8f),
                LookAt = (Vector3)cell + new Vector3(0.5f, 0.6f, 0.5f),
                Fov = 64f,
                PrepareCamera = camera =>
                {
                    hud.UseCameraSpace(camera);
                    hud.ShowBlocker(hint);
                    Canvas.ForceUpdateCanvases();
                },
                Caption = hint,
            });
            return scene;
        }

        /// <summary>
        /// 입구 앞에 나란히 선 ATV·소형 트럭·대형 트럭과 키 1.8m 기준 기둥을 찍는다.
        /// 차량 크기 비교를 위한 3/4·정면 컷과 차종별 탑승 컷을 남긴다.
        /// </summary>
        static TerrainScene BuildVehicleFleetScene()
        {
            var s = NewTerrainScene("vehicle_fleet");
            var surface = AddSurface(s);
            s.World.FlushDirtyChunks();

            const float x = -14f;
            var rows = new[] { (VehicleKind.Atv, 19.5f), (VehicleKind.SmallTruck, 25.0f), (VehicleKind.LargeTruck, 31.0f) };
            var fleet = new List<Vehicle>();
            foreach (var (kind, z) in rows)
                fleet.Add(SpawnVehicle(s, surface, kind, new Vector3(x, VehicleSpec.SkinWidth(kind), z), 90f));

            // 키 1.8m 사람 기준 기둥 (실린더 기본 높이 2m → y 스케일 0.9)
            var pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pole.name = "PersonRef";
            pole.transform.SetParent(s.Root.transform, false);
            UnityEngine.Object.DestroyImmediate(pole.GetComponent<Collider>());
            pole.GetComponent<Renderer>().sharedMaterial = surface.CreateUnlitMaterial(new Color(0.25f, 0.40f, 0.95f));
            pole.transform.localScale = new Vector3(0.5f, 0.9f, 0.5f);
            pole.transform.position = new Vector3(x, 0.9f, 22.2f);   // 세 대와 같은 x(같은 거리) — ATV 와 소형 트럭 사이 틈

            string size = "원본 비율의 ATV·소형 적재 트럭·대형 덤프트럭, 파란 기둥 = 키 1.8m";
            s.Shots.Add(new ShotSpec
            {
                File = "89_vehicle_fleet_3q.png",
                Position = new Vector3(x + 12.5f, 4.5f, 17.5f),
                LookAt = new Vector3(x, 1.4f, 25.2f),
                Fov = 48f,
                Caption = $"지상에 나란히 선 세 대의 앞쪽 3/4. {size}",
            });
            s.Shots.Add(new ShotSpec
            {
                File = "89b_vehicle_fleet_front.png",
                Position = new Vector3(x + 13.0f, EyeHeight, 25.5f),
                LookAt = new Vector3(x, 1.5f, 25.5f),
                Fov = 55f,
                Caption = $"세 대를 정면에서 — 크기 비교 (눈높이 1.56m, 13m 거리). {size}",
            });
            for (int i = 0; i < rows.Length; i++)
            {
                var (kind, z) = rows[i];
                var vehicle = fleet[i];
                s.Shots.Add(new ShotSpec
                {
                    File = $"89c_driver_{kind}.png",
                    Position = new Vector3(x + 5.2f, 2.8f, z + 2.8f),
                    LookAt = new Vector3(x, 1.55f, z),
                    Fov = 46f,
                    Prepare = () => fleet.ForEach(other => other.IsRidden = other == vehicle),
                    Caption = $"{VehicleSpec.DisplayName(kind)} 운전자 표시와 가동 바퀴",
                });
            }
            Vehicle smallTruck = fleet[1];
            Vector3 smallFoot = smallTruck.Foot;
            void ShowSmallTruck()
            {
                fleet.ForEach(vehicle => vehicle.gameObject.SetActive(vehicle == smallTruck));
                pole.SetActive(false);
                smallTruck.IsRidden = true;
            }
            s.Shots.Add(new ShotSpec
            {
                File = "89d_small_truck_side.png",
                Position = smallFoot + new Vector3(0f, 1.9f, -7.1f),
                LookAt = smallFoot + Vector3.up * 1.35f,
                Fov = 42f,
                Prepare = ShowSmallTruck,
                Caption = "주황 소형 트럭 측면 — 전장 약 4.99m, 축간 2.90m",
            });
            s.Shots.Add(new ShotSpec
            {
                File = "89e_small_truck_bed.png",
                Position = smallFoot + new Vector3(-5.4f, 3.6f, 5.3f),
                LookAt = smallFoot + Vector3.up * 1.45f,
                Fov = 45f,
                Prepare = ShowSmallTruck,
                Caption = "주황 소형 트럭 뒤쪽 — 새 열린 적재함과 운전석",
            });
            return s;
        }

        static TerrainScene BuildVehicleCorneringScene(bool onSlope)
        {
            string name = onSlope ? "vehicle_turn_slope" : "vehicle_turn_flat";
            var scene = NewTerrainScene(name);
            var surface = AddSurface(scene);
            scene.World.FlushDirtyChunks();

            float slope = onSlope ? 20f : 0f;
            if (onSlope)
            {
                var ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                ramp.name = "Cornering ramp";
                ramp.transform.SetParent(scene.Root.transform, false);
                ramp.transform.SetPositionAndRotation(new Vector3(-44f, 4f, 52f), Quaternion.AngleAxis(slope, Vector3.forward));
                ramp.transform.localScale = new Vector3(26f, 2f, 19f);
                ramp.GetComponent<Renderer>().sharedMaterial = surface.CreateUnlitMaterial(new Color(0.30f, 0.36f, 0.38f));
            }
            Physics.SyncTransforms();

            const VehicleKind kind = VehicleKind.LargeTruck;
            const float dt = 1f / 60f;
            var rayStart = onSlope ? new Vector3(-50f, 18f, 53f) : new Vector3(-52f, 18f, 27f);
            if (!Physics.Raycast(rayStart, Vector3.down, out var surfaceHit, 30f, Physics.DefaultRaycastLayers))
                throw new InvalidOperationException($"선회 장면의 바닥을 찾지 못했다: {name}");

            float contactOffset = VehicleSpec.ControllerRadius(kind)
                * (1f / surfaceHit.normal.y - 1f) + VehicleSpec.SkinWidth(kind);
            Vector3 start = surfaceHit.point + Vector3.up * contactOffset;
            var truck = SpawnVehicle(scene, surface, kind, start, 90f);
            truck.Seat(start, 90f);
            truck.IsRidden = true;
            var yard = truck.GetComponentInParent<VehicleYard>();
            truck.Input = new VehicleInput { Move = Vector2.up };
            for (int frame = 0; frame < 65; frame++) yard.Step(dt);
            truck.Input = new VehicleInput { Move = Vector2.one };
            for (int frame = 0; frame < 55; frame++) yard.Step(dt);

            Vector2 lean = truck.VisualLeanDegrees;
            if (lean.y < 0.5f) throw new InvalidOperationException($"선회 롤을 재현하지 못했다: {name}");
            if (onSlope && Vector3.Angle(truck.Motor.GroundNormal, surfaceHit.normal) > 2f)
            {
                // Edit mode에서는 CC의 스크립트 접촉 콜백이 생략될 수 있다. 측정한 경사 법선과 모터 주행의 실제 롤을 합쳐 캡처한다.
                Vector3 localUp = truck.transform.InverseTransformDirection(surfaceHit.normal);
                truck.transform.Find("Body").localRotation = Quaternion.FromToRotation(Vector3.up, localUp)
                    * Quaternion.Euler(lean.x, 0f, lean.y);
                Debug.Log("[Turn 2] EditMode 캡처에 레이로 측정한 경사 법선을 사용했다.");
            }

            Vector3 foot = truck.Foot;
            scene.Shots.Add(new ShotSpec
            {
                File = onSlope ? "91_vehicle_turn_slope.png" : "90_vehicle_turn_flat.png",
                Position = foot + truck.transform.forward * 6.7f + truck.transform.right * 2.6f + Vector3.up * 2.9f,
                LookAt = foot + Vector3.up * 1.5f,
                Fov = 46f,
                Caption = $"대형 트럭 우회전, 경사 {slope:0}°, 롤 {lean.y:0.00}°, 피치 {lean.x:0.00}°",
            });
            return scene;
        }

        static string GetOutputDir()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-outputDir") return args[i + 1];
            return Path.Combine(Directory.GetCurrentDirectory(), "Temp", "Validation");
        }

        public static bool ValidateAllShaders()
        {
            bool ok = ValidateShader(VoxelMaterial.ShaderName);
            ok &= ValidateShader("ProjectMine/BlockHighlight");
            return ok;
        }

        public static bool ValidateShader(string shaderName)
        {
            var shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogError($"[검증] 셰이더 '{shaderName}' 를 찾을 수 없다");
                return false;
            }

            int messages = ShaderUtil.GetShaderMessageCount(shader);
            if (messages == 0)
            {
                Debug.Log($"[검증] 셰이더 '{shaderName}' 컴파일 메시지 0건, 지원됨={!ShaderUtil.ShaderHasError(shader)}");
                return !ShaderUtil.ShaderHasError(shader);
            }

            bool ok = true;
            foreach (var m in ShaderUtil.GetShaderMessages(shader))
            {
                Debug.Log($"[검증] 셰이더 '{shaderName}' 메시지 [{m.severity}] {m.message} ({m.file}:{m.line})");
                if (m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error) ok = false;
            }
            return ok;
        }

        public static void Capture(string outputDir)
        {
            Directory.CreateDirectory(outputDir);

            var root = new GameObject("ValidationWorld");
            try
            {
                var world = root.AddComponent<VoxelWorld>();
                world.logStatsOnGenerate = false;
                world.Generate();

                // 모든 지층이 한 화면에 보이도록 단면을 낸다. 바닥 암반(깊이 38~39)은 남겨둔다.
                int carved = CarveCells(world,
                    new Vector3Int(24, WorldSettings.YOfDepth(37), 24),
                    new Vector3Int(16, 38, 16));
                world.FlushDirtyChunks();
                Debug.Log($"[검증] 스크린샷용 단면 굴착 {carved:N0}블록 (x 24~39, z 24~39, 깊이 0~37)");

                var camGo = new GameObject("ValidationCamera");
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.02f, 0.02f, 0.03f, 1f);
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 300f;
                cam.fieldOfView = 60f;

                Shoot(cam, outputDir, "01_overview.png",
                      new Vector3(6f, 26f, 6f), new Vector3(34f, -22f, 34f),
                      "맵 전체 + 단면. 지표면과 지층 색 구분 확인용");

                Shoot(cam, outputDir, "02_strata_wall.png",
                      new Vector3(32.5f, -8f, 32.5f), new Vector3(40f, -14f, 32.5f),
                      "단면 벽 근접. 암반층 A(깊이 10~11) 색 대비 확인용");

                Shoot(cam, outputDir, "03_deep_wall.png",
                      new Vector3(32.5f, -24f, 32.5f), new Vector3(40f, -29f, 32.5f),
                      "심층 벽. 암반층 B(깊이 25~26)와 바닥 암반 확인용");

                Shoot(cam, outputDir, "04_player_eye.png",
                      new Vector3(31.5f, -0.35f, 31.5f), new Vector3(36f, -6f, 36f),
                      "플레이어 눈높이(깊이 0 지점, 눈 y=-0.35)에서 갱도 내려다보기");

                CaptureBlockerContrast(cam, outputDir, root.transform);

                PlaceHighlights(root.transform);

                Shoot(cam, outputDir, "05_highlight_states.png",
                      new Vector3(34f, -7.5f, 32.5f), new Vector3(40f, -9.5f, 32.5f),
                      "하이라이트 3상태 비교 — 위부터 조준(흰색) / 진행 60%(노랑) / 파괴 불가(빨강)");

                Shoot(cam, outputDir, "06_highlight_closeup.png",
                      new Vector3(37.6f, -7.2f, 32.5f), new Vector3(40f, -8.2f, 32.5f),
                      "하이라이트 근접. 선 두께 확인용");

                CaptureVeins(cam, outputDir, world);
                CaptureEyeHeightComparison(cam, outputDir);
                CaptureOreAndInventory(cam, outputDir, world, root.transform);
                CaptureSurfaceAndShop(cam, outputDir, world, root.transform);
                CaptureTestVeins(cam, outputDir, root);
                CaptureConveyors(cam, outputDir, root);
                CaptureExtractorLine(cam, outputDir, root);
                CaptureRails(cam, outputDir, root);
                CaptureDemolitionMode(cam, outputDir, root);
                CaptureVendorAndPrecision(cam, outputDir, root);
                CaptureFurnaceCasterCombiner(cam, outputDir, root);
                CaptureDeepStrataAndDrill(cam, outputDir, root);
                CaptureStorageTiers(cam, outputDir, root);
                CaptureUnloader(cam, outputDir, root);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// 조준 안내 문구가 지층 위에서 읽히는지. 흙 / 약한 돌 / 심층암 세 배경에서 찍는다.
        ///
        /// 이전에는 배경 없이 빨간 글자 22px 이라 밝은 흙 위에서 묻혔다.
        /// 반투명 검정 박스를 깔았으므로 대비가 지형과 무관해야 한다 — 그걸 눈으로 확인하는 것이다.
        /// Capture 가 이미 x 24~39 / z 24~39 를 깊이 37까지 파 두었으므로,
        /// 그 수직 갱도 안에서 x=40 벽(안 판 자리)을 바라보면 지층이 화면을 가득 채운다.
        /// </summary>
        static void CaptureBlockerContrast(Camera cam, string outputDir, Transform parent)
        {
            var finances = new Finances();
            finances.Earn(2400);

            var hudGo = new GameObject("BlockerHudUI");
            hudGo.transform.SetParent(parent, false);
            var hud = hudGo.AddComponent<HudView>();
            hud.Bind(finances, null);
            hud.UseCameraSpace(cam);

            var shots = new (string file, int depth, string message, string caption)[]
            {
                ("22_notice_on_dirt.png", 2,
                 ProjectMine.Player.MiningBlockerText.Of(
                     ProjectMine.Player.MiningBlocker.InventoryFull, BlockType.Dirt),
                 "안내 문구 — 흙(밝은 갈색) 위. 예전 빨간 글자가 가장 심하게 묻히던 배경"),
                ("23_notice_on_stone.png", 6,
                 ProjectMine.Player.MiningBlockerText.Of(
                     ProjectMine.Player.MiningBlocker.TierTooLow, BlockType.BedrockA),
                 "안내 문구 — 약한 돌(회색) 위"),
                ("24_notice_on_deepstone.png", 32,
                 "휴대용 추출기 설치 (Q)   R = 변경",
                 "안내 문구 — 심층암(어두운 회보라) 위. 가장 긴 문구라 박스 폭도 함께 본다"),
            };

            foreach (var (file, depth, message, caption) in shots)
            {
                hud.ShowBlocker(message);
                float y = WorldSettings.YOfDepth(depth) + 0.5f;
                Shoot(cam, outputDir, file,
                      new Vector3(36f, y, 32f), new Vector3(42f, y, 32f), caption);
            }

            hud.HideBlocker();
            hudGo.SetActive(false);
        }

        /// <summary>
        /// 2b 컨베이어 라인이 실제로 화면에 그려지는지, 위에 실린 아이템이 보이는지.
        ///
        /// 광산 상단면(깊이 0 블록의 윗면 = y 0)에 깐다. 여기는 파낸 자리가 아니라
        /// 처음부터 지면이라 지지 블록이 그대로 있고, 위에서 내려다보면 라인 모양이 한눈에 들어온다.
        /// 렌더는 GameObject 가 아니라 Graphics.RenderMeshInstanced 라 Shoot 직전에 한 번 불러야 한다.
        /// </summary>
        static void CaptureConveyors(Camera cam, string outputDir, GameObject previousRoot)
        {
            previousRoot.SetActive(false);

            var root = new GameObject("ConveyorDemoWorld");
            try
            {
                var world = root.AddComponent<VoxelWorld>();
                world.logStatsOnGenerate = false;
                world.Generate();

                var surfaceGo = new GameObject("SurfaceWorld");
                surfaceGo.transform.SetParent(root.transform, false);
                var surface = surfaceGo.AddComponent<SurfaceWorld>();
                surface.Build(world);

                var net = new ConveyorNetwork { World = world };
                var renderer = new ConveyorRenderer();
                renderer.Build(surface);

                // ── L 자 라인: 동쪽으로 6칸 → 좌회전 → 북쪽으로 5칸 → 분산 ──
                var start = new Vector3Int(44, 0, 28);
                for (int i = 0; i < 6; i++)
                    net.Place(start + new Vector3Int(i, 0, 0), ConveyorKind.Straight, Facing.East, true);

                var corner = start + new Vector3Int(6, 0, 0);
                net.Place(corner, ConveyorKind.TurnLeft, Facing.North, true);

                for (int i = 1; i <= 4; i++)
                    net.Place(corner + new Vector3Int(0, 0, i), ConveyorKind.Straight, Facing.North, true);

                var split = corner + new Vector3Int(0, 0, 5);
                net.Place(split, ConveyorKind.Split, Facing.North, true);
                net.Place(split + new Vector3Int(0, 0, 1), ConveyorKind.Straight, Facing.North, true);
                net.Place(split + new Vector3Int(-1, 0, 0), ConveyorKind.Straight, Facing.West, true);
                net.Place(split + new Vector3Int(1, 0, 0), ConveyorKind.Straight, Facing.East, true);

                // ── 옆에 병합과 수직 스택 ──
                var merge = start + new Vector3Int(2, 0, 6);
                net.Place(merge, ConveyorKind.Merge, Facing.North, true);
                net.Place(merge + new Vector3Int(-1, 0, 0), ConveyorKind.Straight, Facing.East, true);
                net.Place(merge + new Vector3Int(1, 0, 0), ConveyorKind.Straight, Facing.West, true);
                net.Place(merge + new Vector3Int(0, 0, -1), ConveyorKind.Straight, Facing.North, true);

                var lift = start + new Vector3Int(-2, 0, 2);
                for (int i = 0; i < 3; i++)
                    net.Place(lift + new Vector3Int(0, i, 0), ConveyorKind.Vertical, Facing.North, true);

                // ── 아이템을 몇 칸에 실어 둔다. 색은 광석 색과 같다 ──
                var ores = new[] { ItemType.CopperOre, ItemType.IronOre, ItemType.GoldOre };
                int n = 0;
                foreach (int i in net.AliveIndices())
                {
                    if (i % 2 != 0) continue;
                    net.PlaceItemForDisplay(i, ores[n % ores.Length], (n % 4) * 0.25f + 0.1f);
                    n++;
                }

                Debug.Log($"[검증] 컨베이어 데모 — 벨트 {net.Count}개, 실린 아이템 {net.ItemCount}개 " +
                          $"(GameObject 0개, 인스턴스 드로우로 그린다)");

                var center = new Vector3(start.x + 3.5f, 0f, start.z + 4.5f);

                renderer.Render(net);
                Shoot(cam, outputDir, "25_conveyor_line.png",
                      center + new Vector3(-9f, 11f, -9f), center,
                      "컨베이어 라인 — 직진/좌회전/분산/병합/수직. 위 작은 큐브가 실려 가는 광석이다");

                renderer.Render(net);
                Shoot(cam, outputDir, "26_conveyor_closeup.png",
                      new Vector3(start.x - 1f, 1.4f, start.z - 2.5f),
                      new Vector3(start.x + 4f, 0.3f, start.z + 1f),
                      "눈높이에서 본 라인. 판의 긴 축이 진행 방향이고 색이 종류다");

                Debug.Log($"[검증] 인스턴스 드로우 {renderer.DrawCalls}회, 렌더 건너뜀={renderer.RenderSkipped}");

                // ── 설치 고스트 ──
                // 같은 월드에서 찍는다. 월드를 새로 만들면 앞에서 낸 인스턴스 드로우가
                // 같은 프레임에 남아 지워진 벨트가 화면에 겹쳐 나온다.
                var ghost = new PlacementGhost();
                ghost.Build(surface);

                var okCell = split + new Vector3Int(0, 0, 2);      // 분산 위쪽 라인의 다음 칸
                var badCell = corner;                               // 이미 좌회전 벨트가 있는 칸

                bool okAllowed = net.CanPlace(okCell, out string okWhy);
                bool badAllowed = net.CanPlace(badCell, out string badWhy);
                Debug.Log($"[검증] 고스트 — {okCell} 가능={okAllowed} / {badCell} 가능={badAllowed} ({badWhy})");

                renderer.Render(net);
                ghost.ShowConveyor(okCell, ConveyorKind.Straight, Facing.North, true, okAllowed, okWhy);
                Shoot(cam, outputDir, "28_ghost_ok.png",
                      new Vector3(okCell.x - 1.4f, 1.6f, okCell.z - 2.0f),
                      new Vector3(okCell.x + 0.5f, 0.1f, okCell.z + 0.5f),
                      "설치 고스트(초록) — 라인 끝 다음 칸. 실물과 같은 판·줄무늬·화살촉");

                renderer.Render(net);
                ghost.ShowConveyor(badCell, ConveyorKind.Straight, Facing.North, true, badAllowed, badWhy);
                Shoot(cam, outputDir, "29_ghost_blocked.png",
                      new Vector3(badCell.x - 1.4f, 1.6f, badCell.z - 2.0f),
                      new Vector3(badCell.x + 0.5f, 0.1f, badCell.z + 0.5f),
                      "설치 불가 고스트(빨강) — 이미 컨베이어가 있는 칸");

                // R 로 돌린 좌측 고스트 — ㄱ자와 화살촉이 지금 방향을 말한다
                renderer.Render(net);
                ghost.ShowConveyor(okCell, ConveyorKind.TurnLeft, Facing.West, true, okAllowed, okWhy);
                Shoot(cam, outputDir, "30_ghost_turn.png",
                      new Vector3(okCell.x - 1.4f, 1.6f, okCell.z - 2.0f),
                      new Vector3(okCell.x + 0.5f, 0.1f, okCell.z + 0.5f),
                      "좌측 컨베이어 고스트 (출구 서) — 북쪽을 본 채 놓은 기본 방향. 남쪽에서 들어와 서쪽으로 꺾인다. R 한 번이면 90도 돈다");

                Debug.Log($"[검증] 고스트 드로우 {ghost.DrawCalls}회, 건너뜀={ghost.RenderSkipped}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                previousRoot.SetActive(true);
            }
        }

        /// <summary>
        /// 추출기 → 직진 2 → 좌측 → 직진 2 → 상자. 추출기가 자기 칸 안에 앉고 배출구가 벨트 위에 걸치는지,
        /// 꺾이는 자리가 틈 없이 이어지는지 눈으로 본다. 실제 MachineYard 로 놓는다 — 렌더러에 직접 그리면
        /// 게임이 놓는 자리와 다를 수 있다.
        /// </summary>
        static void CaptureExtractorLine(Camera cam, string outputDir, GameObject previousRoot)
        {
            previousRoot.SetActive(false);

            var root = new GameObject("ExtractorLineWorld");
            try
            {
                var world = root.AddComponent<VoxelWorld>();
                world.logStatsOnGenerate = false;
                world.Generate();

                var surfaceGo = new GameObject("SurfaceWorld");
                surfaceGo.transform.SetParent(root.transform, false);
                var surface = surfaceGo.AddComponent<SurfaceWorld>();
                surface.Build(world);

                var yardGo = new GameObject("MachineYard");
                yardGo.transform.SetParent(root.transform, false);
                var yard = yardGo.AddComponent<MachineYard>();
                yard.world = world;
                yard.extractorMaterial = surface.CreateUnlitMaterial(new Color(0.22f, 0.55f, 0.62f));
                yard.boxMaterial = surface.CreateUnlitMaterial(new Color(0.52f, 0.40f, 0.24f));
                yard.BindConveyors(surface);

                // 광맥: 윗면이 지표(y=-1)에 오도록 깊이 VeinSize-1 에 원점. 추출기 칸은 윗면 정중앙 위 y=0.
                // 3x3x3 자연 광맥이 깊이 1 까지 올라오므로 겹치는 자리가 있다. 비켜 가며 놓는다.
                var origin = new Vector3Int(30, WorldSettings.YOfDepth(VeinDistribution.VeinSize - 1), 44);
                bool veinOk = false;
                foreach (int dx in new[] { 0, 4, -4, 8, -8, 12 })
                {
                    var candidate = origin + new Vector3Int(dx, 0, 0);
                    if (!world.PlaceVein(candidate, BlockType.CopperVein)) continue;
                    origin = candidate; veinOk = true;
                    break;
                }
                world.FlushDirtyChunks();

                // 이 리그에는 플레이어 인벤이 없다(PlayerInventory null) — 재고 검사 없이 놓인다.
                var extractor = yard.InstallExtractor(origin, BlockType.CopperVein, ExtractorTier.Fixed);
                var eCell = Extractor.CellOf(origin);

                var net = yard.Conveyors;
                net.Place(eCell + new Vector3Int(1, 0, 0), ConveyorKind.Straight, Facing.East, true);
                net.Place(eCell + new Vector3Int(2, 0, 0), ConveyorKind.Straight, Facing.East, true);
                var corner = eCell + new Vector3Int(3, 0, 0);
                net.Place(corner, ConveyorKind.TurnLeft, Facing.North, true);
                net.Place(corner + new Vector3Int(0, 0, 1), ConveyorKind.Straight, Facing.North, true);
                net.Place(corner + new Vector3Int(0, 0, 2), ConveyorKind.Straight, Facing.North, true);
                var boxCell = corner + new Vector3Int(0, 0, 3);
                var box = yard.InstallBox(boxCell);

                // 몇 개 흘려 보낸다 — 아이템이 꺾이는 자리를 도는지도 같이 보인다
                extractor.Inventory.Add(extractor.Produced, 6);
                yard.Step(0.05f);
                for (int k = 0; k < 40; k++) yard.Step(0.05f);

                Debug.Log($"[검증] 추출기 라인 — 광맥 배치={veinOk}, 추출기 칸 {eCell}, 발 {extractor.transform.position}, " +
                          $"배출구 {extractor.Outlet}, 벨트 {net.Count}개, 상자 {(box != null ? box.Inventory.TotalCount() : -1)}개");

                var chute = extractor.transform.Find("Chute");
                if (chute != null)
                {
                    float bottom = chute.position.y - chute.lossyScale.y * 0.5f;
                    Debug.Log($"[검증] 배출구 바닥 y={bottom:0.###} / 벨트 덱 윗면 y={eCell.y + ConveyorShape.DeckHeight:0.###} " +
                              $"/ 홈통 끝 x={chute.position.x + chute.lossyScale.z * 0.5f:0.###} (칸 경계 x={eCell.x + 1})");
                }

                var renderer = yard.ConveyorRenderer;
                var mid = new Vector3(corner.x + 0.5f, 0f, corner.z + 0.5f);

                renderer.Render(net);
                Shoot(cam, outputDir, "31_extractor_line.png",
                      mid + new Vector3(-4.5f, 3.2f, -4.5f), mid + new Vector3(-0.5f, 0.2f, 0.5f),
                      "추출기(고정형) → 직진 2 → 좌측 → 직진 2 → 상자. 홈통이 벨트 위에 걸치고 꺾이는 자리가 ㄱ자로 이어진다");

                renderer.Render(net);
                Shoot(cam, outputDir, "32_extractor_closeup.png",
                      new Vector3(eCell.x + 2.4f, 1.1f, eCell.z - 1.4f),
                      new Vector3(eCell.x + 0.9f, 0.15f, eCell.z + 0.5f),
                      "추출기 발치 (동남쪽에서). 몸통은 자기 칸 안, 어두운 홈통이 첫 벨트 위에 걸친다");

                renderer.Render(net);
                Shoot(cam, outputDir, "33_corner_closeup.png",
                      new Vector3(corner.x - 1.6f, 1.4f, corner.z - 1.6f),
                      new Vector3(corner.x + 0.5f, 0.1f, corner.z + 0.5f),
                      "꺾이는 자리. 판끼리 맞닿고 줄무늬가 ㄱ자로 이어진다. 화살촉이 출구 쪽");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                previousRoot.SetActive(true);
            }
        }

        /// <summary>
        /// 2c 레일 — 입구 경사로(29°) 위 표면 추종 레일과 수레, 지하 45° 경사 레일 계단, 레버·하역장·적재장이 붙은
        /// 지상 정거장, 레일·레버 고스트. 레일은 GameObject 가 아니라 인스턴스 드로우라 Shoot 직전에 Render 를 부른다.
        /// </summary>
        static void CaptureRails(Camera cam, string outputDir, GameObject previousRoot)
        {
            previousRoot.SetActive(false);

            var root = new GameObject("RailDemoWorld");
            try
            {
                var world = root.AddComponent<VoxelWorld>();
                world.logStatsOnGenerate = false;
                world.Generate();

                var surfaceGo = new GameObject("SurfaceWorld");
                surfaceGo.transform.SetParent(root.transform, false);
                var surface = surfaceGo.AddComponent<SurfaceWorld>();
                surface.Build(world);

                var yardGo = new GameObject("MachineYard");
                yardGo.transform.SetParent(root.transform, false);
                var yard = yardGo.AddComponent<MachineYard>();
                yard.world = world;
                yard.extractorMaterial = surface.CreateUnlitMaterial(new Color(0.22f, 0.55f, 0.62f));
                yard.boxMaterial = surface.CreateUnlitMaterial(new Color(0.52f, 0.40f, 0.24f));
                yard.leverMaterial = surface.CreateUnlitMaterial(new Color(0.70f, 0.20f, 0.18f));
                yard.dockMaterial = surface.CreateUnlitMaterial(new Color(0.30f, 0.34f, 0.40f));
                yard.BindConveyors(surface);

                var cartGo = new GameObject("Minecart");
                cartGo.transform.SetParent(root.transform, false);
                var cart = cartGo.AddComponent<Minecart>();
                cartGo.GetComponent<CharacterController>().enabled = false;   // 에디터에선 물리가 안 돈다 — 위치 대입이 먹게 끈다
                cart.BuildBody(surface.CreateUnlitMaterial(new Color(0.35f, 0.30f, 0.26f)));
                yard.Cart = cart;
                cartGo.SetActive(false);   // 설치 전엔 꺼져 있어야 InstallCart 의 "한 대뿐" 검사를 지난다 (GameBootstrap.BuildCart 와 같다)

                var rails = yard.Rails;
                var renderer = yard.RailRenderer;
                int z = (int)SurfaceWorld.LaneZ;

                // ── 1) 입구 경사로: 지상 평 레일 3 → 표면 추종 9 → 착지 3. 수레는 경사면 중간 ──
                for (int x = SurfaceWorld.TrenchStartX - 3; x < SurfaceWorld.TrenchStartX; x++)
                    rails.Place(new Vector3Int(x, 0, z), RailKind.Flat, Facing.East);
                for (int x = SurfaceWorld.TrenchStartX; x < SurfaceWorld.TrenchEndX; x++)
                    rails.Place(RailNetwork.SurfaceRampCell(x, z), RailKind.Flat, Facing.East);
                for (int i = 0; i < SurfaceWorld.LandingRun; i++)
                    rails.Place(new Vector3Int(SurfaceWorld.TrenchEndX + i, -SurfaceWorld.TrenchDepth, z), RailKind.Flat, Facing.East);
                float cx = SurfaceWorld.TrenchStartX + 4.5f;
                // 리그엔 플레이어 인벤이 없어(PlayerInventory null) 재고 검사 없이 놓인다. 게임과 같은 설치 경로 — 표면 칸의 덱 중심에 정렬.
                bool seated = yard.InstallCart(RailNetwork.SurfaceRampCell(SurfaceWorld.TrenchStartX + 4, z));
                Debug.Log($"[검증] 레일 데모 1 — 입구 경사로 레일 {rails.Count}개, 수레 설치={seated} {cart.transform.position} (표면 y {RailNetwork.SurfaceRampTop(cx):0.00})");

                renderer.Render(rails);
                Shoot(cam, outputDir, "36_rail_entrance_ramp.png",
                      new Vector3(SurfaceWorld.TrenchStartX + 8f, 8f, z - 3.5f),
                      new Vector3(SurfaceWorld.TrenchStartX + 4f, -2.5f, z + 0.5f),
                      "입구 경사로(29°) 위 표면 추종 레일 — 지상 평 레일에서 이어져 착지면까지 한 사슬. 수레가 경사면 중간에 얹혀 있다 (동남쪽 위에서)");
                Debug.Log($"[검증] 레일 데모 1 — 인스턴스 {renderer.InstanceCount}개 (드로우 {renderer.DrawCalls}회), 표면 레일 x=5 덱 중심 y {RailNetwork.SurfaceRampTop(5.5f) + RailSettings.DeckHeight:0.000}");

                renderer.Render(rails);
                Shoot(cam, outputDir, "37_rail_entrance_from_top.png",
                      new Vector3(SurfaceWorld.TrenchStartX - 2.5f, 1.5f, z + 0.5f),
                      new Vector3(SurfaceWorld.TrenchStartX + 6f, -3.5f, z + 0.5f),
                      "지상에서 경사로를 내려다본 눈높이. 레일 두 줄과 침목이 경사면에 붙어 내려간다");

                // ── 2) 지하 45° 경사 레일 계단: 보이도록 큰 공동을 파고, 게임과 같은 평탄화로 계단 칸을 다듬는다 ──
                // 칸 (29, baseY) 은 계단 앞 평 레일 자리, (30+i, baseY+i) 가 경사 레일 칸 i 이자 앞 칸의 디딤 — 바닥 평면이 칸 바닥(y)에 서고 칸 + 위 칸이 빈다.
                var pocketOrigin = new Vector3Int(28, WorldSettings.YOfDepth(14), 40);
                CarveCells(world, pocketOrigin, new Vector3Int(16, 13, 10));   // x 28~43, 깊이 2~14, z 40~49
                var stairs = new System.Collections.Generic.List<Vector3Int>();
                int baseY = WorldSettings.YOfDepth(13);
                int flattened = FlattenCell(world, new Vector3Int(29, baseY, 44)) ? 1 : 0;
                for (int i = 0; i <= 8; i++)
                    if (FlattenCell(world, new Vector3Int(30 + i, baseY + i, 44))) flattened++;
                world.FlushDirtyChunks();
                Debug.Log($"[검증] 레일 데모 2 — 평탄화로 계단 10칸 중 {flattened}칸을 다듬었다");
                rails.Place(new Vector3Int(29, baseY, 44), RailKind.Flat, Facing.East);
                for (int i = 0; i < 8; i++)
                {
                    var c = new Vector3Int(30 + i, baseY + i, 44);
                    bool ok = rails.Place(c, RailKind.Ramp, Facing.East);
                    if (!ok) { rails.CanPlace(c, RailKind.Ramp, Facing.East, out var why); Debug.LogWarning($"[검증] 경사 레일 {c} 실패: {why}"); }
                    stairs.Add(c);
                }
                rails.Place(new Vector3Int(38, baseY + 8, 44), RailKind.Flat, Facing.East);
                Debug.Log($"[검증] 레일 데모 2 — 45° 경사 계단 {stairs.Count}칸 (y {baseY} → {baseY + 8}), 레일 총 {rails.Count}개");

                renderer.Render(rails);
                Shoot(cam, outputDir, "38_rail_ramp_stairs.png",
                      new Vector3(34f, baseY + 6f, 40.5f), new Vector3(34f, baseY + 3.5f, 44.5f),
                      "지하 45° 경사 레일 8칸 — 한 칸에 한 블록씩 오른다. 경사 판(갈색) 위에 레일 두 줄, 각 칸 앞의 디딤 블록이 다음 칸 바닥");

                renderer.Render(rails);
                Shoot(cam, outputDir, "39_rail_ramp_closeup.png",
                      new Vector3(31.2f, baseY + 1.9f, 42.6f), new Vector3(32.5f, baseY + 2.4f, 44.5f),
                      "경사 레일 근접 — 평 레일에서 경사로 넘어가는 자리. 덱이 끊기지 않고 이어진다");

                // ── 3) 지상 정거장: 서쪽 평지에 평 레일 7칸, 서쪽 끝에 레버(북)·적재장(남)+상자, 동쪽 끝에 하역장(북)→벨트 3→상자 ──
                int sx = -14;
                for (int i = 0; i < 7; i++) rails.Place(new Vector3Int(sx + i, 0, z), RailKind.Flat, Facing.East);
                var lever = yard.InstallLever(new Vector3Int(sx, 0, z + 1), Facing.South);
                var loader = yard.InstallDock(new Vector3Int(sx, 0, z - 1), Facing.North, DockMode.Load);
                var loaderBox = yard.InstallBox(new Vector3Int(sx - 1, 0, z - 1));
                if (loaderBox != null) loaderBox.Inventory.Add(ItemType.CopperOre, 40);
                var dock = yard.InstallDock(new Vector3Int(sx + 6, 0, z + 1), Facing.South, DockMode.Unload);
                var net = yard.Conveyors;
                for (int i = 1; i <= 3; i++) net.Place(new Vector3Int(sx + 6, 0, z + 1 + i), ConveyorKind.Straight, Facing.North, true);
                var dockBox = yard.InstallBox(new Vector3Int(sx + 6, 0, z + 5));
                yard.RemoveCart();
                yard.InstallCart(new Vector3Int(sx + 6, 0, z));   // 하역장 끝 칸
                cart.Inventory.Add(ItemType.IronOre, 30);
                for (int k = 0; k < 60; k++) yard.Step(1f / 60f);   // 1초: 하역장이 벨트로 흘려 보낸다
                Debug.Log($"[검증] 레일 데모 3 — 정거장: 레버={lever != null} 적재장={loader != null} 하역장={dock != null}, " +
                          $"1초 뒤 수레 {cart.Inventory.TotalCount()}개 / 벨트 위 {net.ItemCount}개 / 상자 {(dockBox != null ? dockBox.Inventory.TotalCount() : -1)}개, " +
                          $"레버 상태 \"{yard.LeverStatus(lever)}\" / 하역장 \"{yard.DockStatus(dock)}\"");

                renderer.Render(rails);
                yard.ConveyorRenderer.Render(net);
                Shoot(cam, outputDir, "40_rail_stations.png",
                      new Vector3(sx - 2f, 5.5f, z - 7f), new Vector3(sx + 3f, 0f, z + 1.5f),
                      "지상 정거장 — 서쪽 끝: 빨간 레버(북) + 적재장(남, 상자에서 싣는다). 동쪽 끝: 하역장(북) → 벨트 3 → 상자. 수레는 하역장 끝에 서서 내리는 중");

                renderer.Render(rails);
                yard.ConveyorRenderer.Render(net);
                Shoot(cam, outputDir, "41_rail_dock_closeup.png",
                      new Vector3(sx + 8.2f, 1.5f, z - 1.6f), new Vector3(sx + 6.3f, 0.3f, z + 1.2f),
                      "하역장 근접 — 회색 받침대에서 레일 쪽으로 팔이 뻗는다. 수레 옆 칸, 벨트가 북쪽으로 이어진다");

                renderer.Render(rails);
                Shoot(cam, outputDir, "42_rail_lever_closeup.png",
                      new Vector3(sx - 1.6f, 1.4f, z + 2.8f), new Vector3(sx + 0.5f, 0.4f, z + 1.3f),
                      "레버 근접 — 빨간 손잡이가 레일 옆 칸에 선다. 당기면 수레가 반대편 끝으로 간다");

                // ── 4) 고스트: 레일(가능) / 레버(가능·불가) ──
                var ghost = new PlacementGhost();
                ghost.Build(surface);
                var railCell = new Vector3Int(sx - 1, 0, z);
                var piece = new RailPiece { Cell = railCell, Kind = RailKind.Flat, Facing = Facing.East };
                bool railOk = rails.CanPlace(railCell, RailKind.Flat, Facing.East, out string railWhy);
                renderer.Render(rails);
                ghost.ShowRail(piece, rails.ConnectionMask(piece), railOk, railWhy);
                Shoot(cam, outputDir, "43_rail_ghost.png",
                      new Vector3(sx - 2.6f, 1.6f, z - 2.0f), new Vector3(sx - 0.5f, 0.1f, z + 0.5f),
                      "레일 고스트(초록) — 사슬 끝 다음 칸. 실물과 같은 두 줄·침목이 이어질 방향으로 그려진다");

                var leverBad = new Vector3Int(sx + 3, 0, z + 2);   // 레일에서 두 칸 — 옆이 아니다
                bool leverOk = yard.CanInstallLever(leverBad, Facing.South, out string leverWhy);
                renderer.Render(rails);
                ghost.ShowLever(leverBad, leverOk, leverWhy);
                Shoot(cam, outputDir, "44_lever_ghost_blocked.png",
                      new Vector3(sx + 3.5f, 1.8f, z + 4.6f), new Vector3(sx + 3.5f, 0.2f, z + 2.5f),
                      $"레버 고스트(빨강) — 레일에서 두 칸 떨어진 자리. 안내: {leverWhy}");
                Debug.Log($"[검증] 레일 데모 4 — 고스트: 레일 {railCell} 가능={railOk} / 레버 {leverBad} 가능={leverOk} ({leverWhy}); 드로우 {ghost.DrawCalls}회");
                Debug.Log($"[검증] 레일 인스턴스 드로우 {renderer.DrawCalls}회 ({renderer.InstanceCount}개), 건너뜀={renderer.RenderSkipped}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                previousRoot.SetActive(true);
            }
        }

        /// <summary>
        /// 상호작용 안내([E] 힌트)와 철거 모드(빨간 하이라이트 + 선택 개수 안내)가 실제로 화면에 뜨는지.
        /// 실제 SurfaceInteractor/PlayerController 는 굴리지 않는다 — 같은 배너 경로(HudView.ShowBlocker)와
        /// 같은 하이라이트 경로(PlacementGhost.Show* allowed:false, 철거 모드가 재사용하는 바로 그 경로)를
        /// 직접 불러 찍는다. 안내 문구가 실제 E 동작과 같은 대상을 가리키는지는 PlayMode 테스트가 본다 —
        /// 여기는 그 결과가 화면에서 읽히는지만 눈으로 본다.
        /// </summary>
        static void CaptureDemolitionMode(Camera cam, string outputDir, GameObject previousRoot)
        {
            previousRoot.SetActive(false);

            var root = new GameObject("DemolitionDemoWorld");
            try
            {
                var world = root.AddComponent<VoxelWorld>();
                world.logStatsOnGenerate = false;
                world.Generate();

                var surfaceGo = new GameObject("SurfaceWorld");
                surfaceGo.transform.SetParent(root.transform, false);
                var surface = surfaceGo.AddComponent<SurfaceWorld>();
                surface.Build(world);

                var yardGo = new GameObject("MachineYard");
                yardGo.transform.SetParent(root.transform, false);
                var yard = yardGo.AddComponent<MachineYard>();
                yard.world = world;
                yard.boxMaterial = surface.CreateUnlitMaterial(new Color(0.52f, 0.40f, 0.24f));
                yard.leverMaterial = surface.CreateUnlitMaterial(new Color(0.70f, 0.20f, 0.18f));
                yard.BindConveyors(surface);

                int sx = 20, z = 30;
                var rails = yard.Rails;
                var renderer = yard.RailRenderer;
                for (int i = 0; i < 4; i++) rails.Place(new Vector3Int(sx + i, 0, z), RailKind.Flat, Facing.East);
                var lever = yard.InstallLever(new Vector3Int(sx, 0, z + 1), Facing.South);
                var box = yard.InstallBox(new Vector3Int(sx + 3, 0, z + 1));
                Debug.Log($"[검증] 철거 데모 — 레일 {rails.Count}개, 레버={lever != null}, 상자={box != null}");

                var finances = new Finances();
                var hudGo = new GameObject("DemolitionHudUI");
                hudGo.transform.SetParent(root.transform, false);
                var hud = hudGo.AddComponent<HudView>();
                hud.Bind(finances, null);
                hud.UseCameraSpace(cam);

                var ghost = new PlacementGhost();
                ghost.Build(surface);

                // ── 상호작용 안내 — 레버 옆에서 [E] 배너 (기존 조준 안내와 같은 검은 박스 + 흰 글씨) ──
                hud.ShowBlocker("[E] 레버");
                renderer.Render(rails);
                Shoot(cam, outputDir, "45_interact_hint.png",
                      new Vector3(sx - 1.6f, 1.4f, z + 2.8f), new Vector3(sx + 0.5f, 0.4f, z + 1.3f),
                      "상호작용 안내 — 레버 옆에 서면 뜬다. 실제 E 동작(레버 UI 열기)과 같은 대상을 가리킨다");

                // ── 철거 모드 — 단일 선택(조준만, 좌클릭 전) — 조준한 레일 한 칸이 빨갛게 ──
                var target = new Vector3Int(sx + 2, 0, z);
                var piece = new RailPiece { Cell = target, Kind = RailKind.Flat, Facing = Facing.East };
                hud.ShowBlocker("철거 모드 — 레일");
                renderer.Render(rails);
                ghost.ShowRail(piece, rails.ConnectionMask(piece), false, "철거 대상");
                Shoot(cam, outputDir, "46_demolition_single.png",
                      new Vector3(sx + 1.5f, 1.8f, z - 3.5f), new Vector3(sx + 1.5f, 0.2f, z + 0.5f),
                      "철거 모드 — 조준한 레일 한 칸이 빨갛게 표시된다. 안내가 무엇이 걷힐지 이름을 말한다 (좌클릭 전)");

                // ── 철거 모드 — Shift 로 레일 한 칸 + 레버를 함께 선택 (선택 개수 안내) ──
                var leverCell = new Vector3Int(sx, 0, z + 1);
                hud.ShowBlocker("철거 모드 — 2개 선택됨");
                renderer.Render(rails);
                ghost.ShowRail(piece, rails.ConnectionMask(piece), false, "철거 대상");
                ghost.ShowLever(leverCell, false, "철거 대상");
                Shoot(cam, outputDir, "47_demolition_multi.png",
                      new Vector3(sx - 3f, 4.5f, z - 5f), new Vector3(sx + 1.5f, 0f, z + 0.5f),
                      "철거 모드 — Shift 로 쓸어 레일과 레버를 함께 선택. 선택 개수가 뜨고 좌클릭 한 번에 묶어 철거된다");

                // ── 탑승 중 조작 안내 — [W/S] 운전 (2026-09-22) ──
                hud.ShowBlocker("[W/S] 운전");
                renderer.Render(rails);
                Shoot(cam, outputDir, "48_ride_controls.png",
                      new Vector3(sx - 1.6f, 1.4f, z + 2.8f), new Vector3(sx + 0.5f, 0.4f, z + 1.3f),
                      "탑승 중 조작 안내 — 레버로 타고 출발한 뒤에도 W/S 로 직접 몰 수 있다는 것을 알려준다");

                // ── 철거 연출 — 좌클릭 뒤 1초 흔드는 동안(46 과 같은 대상, 자리만 살짝 어긋나 있다) ──
                var shakeOffset = new Vector3(0.05f, 0f, -0.03f);
                hud.ShowBlocker("철거 모드 — 1개 철거 중 (우클릭 취소)");
                renderer.Render(rails);
                ghost.ShowRail(piece, rails.ConnectionMask(piece), false, "철거 대상", shakeOffset);
                Shoot(cam, outputDir, "49_demolition_shaking.png",
                      new Vector3(sx + 1.5f, 1.8f, z - 3.5f), new Vector3(sx + 1.5f, 0.2f, z + 0.5f),
                      "철거 연출 — 좌클릭 뒤 1초 동안 흔들리다 없어진다(46 과 같은 자리에서 살짝 어긋나 보이면 흔드는 오프셋이 실제로 적용된 것). 그 사이 우클릭하면 취소된다");

                Debug.Log($"[검증] 철거 하이라이트 드로우 {ghost.DrawCalls}회, 건너뜀={ghost.RenderSkipped}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                previousRoot.SetActive(true);
            }
        }

        /// <summary>
        /// 2d-1 — 정밀 컨베이어(T자 모양 + 지정 광종 표식 + 갈라지는 아이템)와 자동 판매기
        /// (몸통, 지상에만 놓이는 고스트 판정).
        /// </summary>
        static void CaptureVendorAndPrecision(Camera cam, string outputDir, GameObject previousRoot)
        {
            previousRoot.SetActive(false);

            var root = new GameObject("VendorPrecisionDemoWorld");
            try
            {
                var world = root.AddComponent<VoxelWorld>();
                world.logStatsOnGenerate = false;
                world.Generate();

                var surfaceGo = new GameObject("SurfaceWorld");
                surfaceGo.transform.SetParent(root.transform, false);
                var surface = surfaceGo.AddComponent<SurfaceWorld>();
                surface.Build(world);

                var yardGo = new GameObject("MachineYard");
                yardGo.transform.SetParent(root.transform, false);
                var yard = yardGo.AddComponent<MachineYard>();
                yard.world = world;
                yard.boxMaterial = surface.CreateUnlitMaterial(new Color(0.52f, 0.40f, 0.24f));
                yard.vendorMaterial = surface.CreateUnlitMaterial(new Color(0.20f, 0.46f, 0.28f));
                yard.BindConveyors(surface);
                var net = yard.Conveyors;
                var renderer = yard.ConveyorRenderer;

                // ── 정밀좌: 구리 지정, 옆으로 갈라지는 아이템 하나를 진행도 중간에 얹어 둔다 ──
                var p = new Vector3Int(46, 0, 20);
                net.Place(p, ConveyorKind.PrecisionLeft, Facing.East, true);
                net.SetFilter(p, ItemType.CopperOre);
                net.Place(p + Facing.East.Delta(), ConveyorKind.Straight, Facing.East, true);   // 직진(나머지) 쪽
                net.Place(p + Facing.North.Delta(), ConveyorKind.Straight, Facing.North, true);  // 갈라지는(구리) 쪽 — 정밀좌+동쪽 이면 Left()=북
                int pi = net.IndexAt(p);
                net.PlaceItemForDisplay(pi, ItemType.CopperOre, 0.7f);

                // ── 정밀우: 미지정 — 표식 없이 T자 모양만 비교되게 옆에 나란히 ──
                var p2 = p + Facing.South.Delta() * 3;
                net.Place(p2, ConveyorKind.PrecisionRight, Facing.East, true);
                net.Place(p2 + Facing.East.Delta(), ConveyorKind.Straight, Facing.East, true);
                net.Place(p2 + Facing.South.Delta(), ConveyorKind.Straight, Facing.South, true);

                Debug.Log($"[검증] 정밀 컨베이어 데모 — 정밀좌(구리 지정) 필터={net.FilterOf(pi)}, " +
                          $"벨트 {net.Count}개, 실린 아이템 {net.ItemCount}개");

                var mid = new Vector3(p.x + 0.5f, 0f, p.z + 1.5f);
                renderer.Render(net);
                Shoot(cam, outputDir, "50_precision_conveyor.png",
                      mid + new Vector3(-6f, 6f, -6f), mid,
                      "정밀좌(위, 구리 지정 — 옆에 작은 구리색 표식과 갈라지는 아이템) / 정밀우(아래, 미지정 — 표식 없음)");

                renderer.Render(net);
                Shoot(cam, outputDir, "51_precision_marker_closeup.png",
                      new Vector3(p.x - 1.2f, 1.1f, p.z - 1.6f),
                      new Vector3(p.x + 0.3f, 0.15f, p.z + 0.3f),
                      "정밀좌 근접 — T자(뒤·앞·좌) 줄무늬, 갈라지는 쪽 가장자리의 작은 구리색 표식, 옆으로 도는 중인 아이템");

                // ── 자동 판매기 — 지상 몸통 + 지상에만 놓이는 고스트 판정 ──
                // 이 리그에는 플레이어 인벤이 없다(PlayerInventory null) — 재고 검사 없이 놓인다.
                var vendorCell = new Vector3Int(30, 0, 46);
                var vendor = yard.InstallVendor(vendorCell);
                Debug.Log($"[검증] 판매기 데모 — 설치={vendor != null} @ {vendorCell}");

                var ghost = new PlacementGhost();
                ghost.Build(surface);

                var mineCell = new Vector3Int(30, WorldSettings.YOfDepth(6), 46);
                bool mineOk = yard.CanInstallVendor(mineCell, out string mineWhy);
                var groundCell2 = vendorCell + new Vector3Int(2, 0, 0);
                bool groundOk = yard.CanInstallVendor(groundCell2, out string groundWhy);

                ghost.ShowVendor(groundCell2, groundOk, groundWhy);
                Shoot(cam, outputDir, "52_vendor_body_and_ghost.png",
                      new Vector3(vendorCell.x - 2.5f, 1.6f, vendorCell.z - 3.2f),
                      new Vector3(vendorCell.x + 1f, 0.4f, vendorCell.z + 0.5f),
                      $"자동 판매기 — 설치된 몸통(왼쪽)과 지상 설치 고스트(초록, {groundWhy ?? "허용"})");

                Debug.Log($"[검증] 판매기 자리 판정 — 광산 안(y={mineCell.y}) 허용={mineOk} \"{mineWhy}\", " +
                          $"지상 허용={groundOk} \"{groundWhy ?? "-"}\"");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                previousRoot.SetActive(true);
            }
        }

        /// <summary>
        /// 2d-2 — 용광로가 녹이는 금속으로 표식 색이 바뀌는지, 주조기·조합기가 용광로에 붙었을 때(초록)와
        /// 안 붙었을 때(회색) 연결 표식이 실제로 갈리는지. 연결됨/안 됨 둘 다 한 화면에서 비교되게 배치한다.
        /// </summary>
        static void CaptureFurnaceCasterCombiner(Camera cam, string outputDir, GameObject previousRoot)
        {
            previousRoot.SetActive(false);

            var root = new GameObject("SmelterDemoWorld");
            try
            {
                var world = root.AddComponent<VoxelWorld>();
                world.logStatsOnGenerate = false;
                world.Generate();

                var surfaceGo = new GameObject("SurfaceWorld");
                surfaceGo.transform.SetParent(root.transform, false);
                var surface = surfaceGo.AddComponent<SurfaceWorld>();
                surface.Build(world);

                var yardGo = new GameObject("MachineYard");
                yardGo.transform.SetParent(root.transform, false);
                var yard = yardGo.AddComponent<MachineYard>();
                yard.world = world;
                yard.furnaceMaterial = surface.CreateUnlitMaterial(new Color(0.34f, 0.30f, 0.28f));
                yard.casterMaterial = surface.CreateUnlitMaterial(new Color(0.40f, 0.36f, 0.30f));
                yard.combinerMaterial = surface.CreateUnlitMaterial(new Color(0.36f, 0.32f, 0.38f));
                yard.furnaceIdleMaterial = surface.CreateUnlitMaterial(new Color(0.5f, 0.5f, 0.5f));
                yard.furnaceCopperMaterial = surface.CreateUnlitMaterial(new Color(0.878f, 0.541f, 0.235f));
                yard.furnaceIronMaterial = surface.CreateUnlitMaterial(new Color(0.784f, 0.784f, 0.808f));
                yard.furnaceGoldMaterial = surface.CreateUnlitMaterial(new Color(0.941f, 0.769f, 0.188f));
                yard.linkedMaterial = surface.CreateUnlitMaterial(new Color(0.30f, 0.80f, 0.35f));
                yard.unlinkedMaterial = surface.CreateUnlitMaterial(new Color(0.55f, 0.55f, 0.55f));
                yard.BindConveyors(surface);

                // ── 용광로(구리 잠김) + 붙은 주조기(연결됨=초록) + 안 붙은 주조기(연결 안 됨=회색) ──
                var furnaceCell = new Vector3Int(60, 0, 60);
                var furnace = yard.InstallFurnace(furnaceCell);
                furnace.TryAcceptOre(ItemType.CopperOre);   // 표식이 구리색으로 바뀌는 것까지 보여준다

                var casterConnectedCell = furnaceCell + Facing.East.Delta();
                var casterConnected = yard.InstallCaster(casterConnectedCell);

                var casterAloneCell = furnaceCell + new Vector3Int(0, 0, -10);   // 용광로와 충분히 떨어졌지만 여전히 유효한 지상 좌표
                var casterAlone = yard.InstallCaster(casterAloneCell);

                // ── 조합기 — 처음 놓은 구리 용광로 바로 옆(남쪽) + 새 철 용광로(그 남쪽) 사이.
                //     연결됨=초록, 서로 다른 두 금속이 조합기 양옆에서 면으로 맞닿아야 한다 ──
                var combinerCell = furnaceCell + Facing.South.Delta();
                var furnaceIronCell = combinerCell + Facing.South.Delta();
                var furnaceIron = yard.InstallFurnace(furnaceIronCell);
                furnaceIron.TryAcceptOre(ItemType.IronOre);
                var combiner = yard.InstallCombiner(combinerCell);

                // Step 한 번으로 인접 링크·표식 색을 실제 경로(MachineYard.Step)를 통해 갱신시킨다 —
                // 데모 코드가 직접 색을 칠하면 실물이 진짜 그 색으로 나오는지 확인하는 의미가 없다.
                yard.Step(0.05f);

                Debug.Log($"[검증] 용광로/주조기/조합기 데모 — 용광로 {yard.FurnaceCount}대(구리 잠김={furnace.LockedMetal}), " +
                          $"주조기 {yard.CasterCount}대(연결 {casterConnected.LinkedCount} / 고립 {casterAlone.LinkedCount}), " +
                          $"조합기 연결={combiner.TryGetActiveMetals(out var ma, out var mb)} ({ma}+{mb})");

                var renderer2 = yard.ConveyorRenderer;   // 컨베이어가 없어도 Render 는 안전하다(Count==0 이면 반환)
                renderer2.Render(yard.Conveyors);

                Shoot(cam, outputDir, "53_furnace_caster_link.png",
                      new Vector3(furnaceCell.x - 3f, 3.5f, furnaceCell.z - 3.5f),
                      new Vector3(furnaceCell.x + 0.5f, 0.4f, furnaceCell.z + 0.5f),
                      "용광로(구리 잠김 — 위 작은 표식이 구리색) + 바로 옆 주조기(연결됨, 표식 초록)");

                Shoot(cam, outputDir, "54_caster_not_linked.png",
                      new Vector3(casterAloneCell.x - 2f, 1.8f, casterAloneCell.z - 2.5f),
                      new Vector3(casterAloneCell.x + 0.5f, 0.4f, casterAloneCell.z + 0.5f),
                      "주조기 — 용광로 옆이 아니라 연결 안 됨(표식 회색). 53번의 초록 표식과 대비된다");

                Shoot(cam, outputDir, "55_combiner_two_metals.png",
                      new Vector3(combinerCell.x - 3f, 3.5f, combinerCell.z + 3.5f),
                      new Vector3(combinerCell.x + 0.5f, 0.4f, combinerCell.z - 0.5f),
                      "조합기 — 구리 용광로와 철 용광로 사이, 서로 다른 두 금속이라 연결됨(표식 초록)");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                previousRoot.SetActive(true);
            }
        }

        /// <summary>
        /// 2e-1(17장) 검증 — 새 지층(깊이 40~63), 다이아몬드·에메랄드 색, 드릴의 세로 2칸 하이라이트가
        /// 실제로 화면에 보이는지. 독립된 새 월드에서 깊은 단면을 파서 확인한다.
        /// </summary>
        static void CaptureDeepStrataAndDrill(Camera cam, string outputDir, GameObject previousRoot)
        {
            previousRoot.SetActive(false);

            var root = new GameObject("DeepStrataDemoWorld");
            try
            {
                var world = root.AddComponent<VoxelWorld>();
                world.logStatsOnGenerate = false;
                world.Generate();

                // 깊이 25(암반층 B 근처) ~ 63(맵 최하단) 전부가 한 화면에 보이도록 단면을 낸다.
                int carved = CarveCells(world,
                    new Vector3Int(24, WorldSettings.YOfDepth(63), 24),
                    new Vector3Int(16, 63 - 25 + 1, 16));
                world.FlushDirtyChunks();
                Debug.Log($"[검증] 2e-1 심연 단면 굴착 {carved:N0}블록 (x 24~39, z 24~39, 깊이 25~63)");

                Shoot(cam, outputDir, "56_deep_strata.png",
                      new Vector3(6f, WorldSettings.YOfDepth(38) + 4f, 6f),
                      new Vector3(34f, WorldSettings.YOfDepth(62) - 2f, 34f),
                      "2e-1 새 지층 — 옛 바닥 암반(드릴 관문) 아래로 심연 규암 / 심연암 / 맵 최하단 순");

                Shoot(cam, outputDir, "57_bedrock_c_gate.png",
                      new Vector3(32.5f, WorldSettings.YOfDepth(37), 32.5f),
                      new Vector3(40f, WorldSettings.YOfDepth(39), 32.5f),
                      "옛 바닥 암반(BedrockC, 거의 검정) — 곡괭이로는 그대로 못 뚫지만 드릴로는 뚫린다");

                Shoot(cam, outputDir, "58_bedrock_bottom.png",
                      new Vector3(32.5f, WorldSettings.YOfDepth(60), 32.5f),
                      new Vector3(40f, WorldSettings.YOfDepth(63), 32.5f),
                      "맵 최하단(BedrockBottom, 거의 순검정) — 드릴로도 못 뚫는 이 게임의 진짜 바닥");

                // 다이아몬드·에메랄드 색 비교용 — 단면 벽(x=40)에 심는다. 대조군으로 금도 함께 심는다.
                int z = 30;
                PaintCell(world, new Vector3Int(40, WorldSettings.YOfDepth(45), z), BlockType.DiamondOre);
                PaintCell(world, new Vector3Int(40, WorldSettings.YOfDepth(50), z), BlockType.EmeraldOre);
                PaintCell(world, new Vector3Int(40, WorldSettings.YOfDepth(55), z), BlockType.GoldOre);
                world.FlushDirtyChunks();

                Shoot(cam, outputDir, "59_diamond_emerald_colors.png",
                      new Vector3(34f, WorldSettings.YOfDepth(50), z + 0.5f),
                      new Vector3(40f, WorldSettings.YOfDepth(50), z + 0.5f),
                      "다이아몬드(하늘색) / 에메랄드(초록) 색 — 아래 금(노랑)과 대비, 배경은 심연 규암·심연암");

                // 드릴 범위 표시 — B-1 에서 세로 두 칸 규칙은 없어졌고, 큰 구(반지름 1.6m)가 그 자리를 대신한다.
                var drill = Add(root.transform, "Highlight_Drill");
                var drillColor = Color.Lerp(drill.idleColor, drill.breakingColor, 0.5f);
                drill.SetTarget(new Vector3(40f, WorldSettings.YOfDepth(43) + 0.5f, 34.5f), Vector3.left, 1.6f, drillColor);

                Shoot(cam, outputDir, "60_drill_two_cell_highlight.png",
                      new Vector3(36f, WorldSettings.YOfDepth(43) + 1f, 31f),
                      new Vector3(40.3f, WorldSettings.YOfDepth(43) - 0.3f, 34f),
                      "드릴 범위 표시 — 반지름 1.6m 구 (B-1: 옛 세로 두 칸 규칙을 대체)");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                previousRoot.SetActive(true);
            }
        }

        /// <summary>
        /// 2e-2(18장) 검증 — 상자 / 금고 / 컨테이너가 눈으로 갈리는지, 셋 다 한 칸(1m)만 차지하는지.
        /// 벨트 판이 칸을 꽉 채우므로(1.0 x 1.0) 저장고를 벨트 옆에 세워 두면 칸 크기가 눈금 노릇을 한다.
        /// </summary>
        static void CaptureStorageTiers(Camera cam, string outputDir, GameObject previousRoot)
        {
            previousRoot.SetActive(false);

            var root = new GameObject("StorageTiersDemoWorld");
            try
            {
                var world = root.AddComponent<VoxelWorld>();
                world.logStatsOnGenerate = false;
                world.Generate();

                var surfaceGo = new GameObject("SurfaceWorld");
                surfaceGo.transform.SetParent(root.transform, false);
                var surface = surfaceGo.AddComponent<SurfaceWorld>();
                surface.Build(world);

                var yardGo = new GameObject("MachineYard");
                yardGo.transform.SetParent(root.transform, false);
                var yard = yardGo.AddComponent<MachineYard>();
                yard.world = world;
                yard.boxMaterial = surface.CreateUnlitMaterial(StorageSpec.BodyColor(StorageTier.Box));
                yard.vaultMaterial = surface.CreateUnlitMaterial(StorageSpec.BodyColor(StorageTier.Vault));
                yard.containerMaterial = surface.CreateUnlitMaterial(StorageSpec.BodyColor(StorageTier.Container));
                yard.storageAccentMaterial = surface.CreateUnlitMaterial(StorageSpec.AccentColor);
                yard.BindConveyors(surface);

                // 한 칸씩 띄워 나란히. 뒤(z+1)에 벨트 한 줄을 깔아 칸 크기 눈금으로 쓴다.
                const int z = 50;
                var boxCell = new Vector3Int(58, 0, z);
                var vaultCell = new Vector3Int(60, 0, z);
                var containerCell = new Vector3Int(62, 0, z);
                var box = yard.InstallBox(boxCell, 0f, -1, StorageTier.Box);
                var vault = yard.InstallBox(vaultCell, 0f, -1, StorageTier.Vault);
                var container = yard.InstallBox(containerCell, 0f, -1, StorageTier.Container);
                for (int x = 57; x <= 63; x++)
                    yard.Conveyors.Place(new Vector3Int(x, 0, z + 1), ConveyorKind.Straight, Facing.East, true);

                Debug.Log($"[검증] 저장고 3티어 — 상자 {(box != null ? $"{box.Inventory.SlotCount}칸" : "실패")} / " +
                          $"금고 {(vault != null ? $"{vault.Inventory.SlotCount}칸" : "실패")} / " +
                          $"컨테이너 {(container != null ? $"{container.Inventory.SlotCount}칸" : "실패")}");

                yard.ConveyorRenderer.Render(yard.Conveyors);
                Shoot(cam, outputDir, "61_storage_tiers.png",
                      new Vector3(60.5f, 2.6f, z - 4.5f), new Vector3(60.5f, 0.4f, z + 0.5f),
                      "저장고 3티어 — 왼쪽부터 상자(갈색 20칸) / 금고(강철색 60칸, 띠+손잡이) / 컨테이너(붉은색 100칸, 위아래 띠+문). 뒤의 벨트 판이 한 칸(1m)");

                yard.ConveyorRenderer.Render(yard.Conveyors);
                Shoot(cam, outputDir, "62_storage_tiers_side.png",
                      new Vector3(55.5f, 1.3f, z - 2.2f), new Vector3(61.0f, 0.5f, z + 0.5f),
                      "눈높이에서 비스듬히 — 셋 다 자기 칸 안에 든다(컨테이너도 옆 칸을 안 넘는다). 크기·색·띠가 다 다르다");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                previousRoot.SetActive(true);
            }
        }

        /// <summary>
        /// 2e-2 후속(19장) 검증 — **언로더가 어느 저장고에서 꺼내 어느 쪽으로 내보내는지 눈으로 읽히는가.**
        /// 사용자에게 넘기는 유일한 질문이 이것이라, 실물(위에서 / 눈높이) · 저장고가 두 쪽에 붙은 모양 · 고스트의 네 방향 · 지정 창을 찍는다.
        /// 고스트와 실물은 같은 부품표(UnloaderShape)를 읽는다.
        /// </summary>
        static void CaptureUnloader(Camera cam, string outputDir, GameObject previousRoot)
        {
            previousRoot.SetActive(false);

            var root = new GameObject("UnloaderDemoWorld");
            try
            {
                var world = root.AddComponent<VoxelWorld>();
                world.logStatsOnGenerate = false;
                world.Generate();

                var surfaceGo = new GameObject("SurfaceWorld");
                surfaceGo.transform.SetParent(root.transform, false);
                var surface = surfaceGo.AddComponent<SurfaceWorld>();
                surface.Build(world);

                var yardGo = new GameObject("MachineYard");
                yardGo.transform.SetParent(root.transform, false);
                var yard = yardGo.AddComponent<MachineYard>();
                yard.world = world;
                yard.boxMaterial = surface.CreateUnlitMaterial(StorageSpec.BodyColor(StorageTier.Box));
                yard.vaultMaterial = surface.CreateUnlitMaterial(StorageSpec.BodyColor(StorageTier.Vault));
                yard.containerMaterial = surface.CreateUnlitMaterial(StorageSpec.BodyColor(StorageTier.Container));
                yard.storageAccentMaterial = surface.CreateUnlitMaterial(StorageSpec.AccentColor);
                yard.unloaderMaterial = surface.CreateUnlitMaterial(new Color(0.88f, 0.58f, 0.12f));
                yard.unloaderIntakeMaterial = surface.CreateUnlitMaterial(new Color(1.0f, 0.97f, 0.75f));
                yard.BindConveyors(surface);
                var net = yard.Conveyors;

                // ── 1. 컨테이너 → 언로더(철 지정) → 벨트 6칸 → 상자. 잠깐 돌려 벨트 위에 아이템이 실린 채로 찍는다 ──
                const int z = 40;
                var container = yard.InstallBox(new Vector3Int(46, 0, z), 0f, -1, StorageTier.Container);
                var unloader = yard.InstallUnloader(new Vector3Int(47, 0, z), Facing.East);
                for (int x = 48; x <= 53; x++) net.Place(new Vector3Int(x, 0, z), ConveyorKind.Straight, Facing.East, true);
                var sink = yard.InstallBox(new Vector3Int(54, 0, z), 0f, -1, StorageTier.Box);
                container.Inventory.Add(ItemType.IronOre, 40);
                container.Inventory.Add(ItemType.CopperOre, 40);
                yard.SetUnloaderFilter(unloader, ItemType.IronOre);
                for (int i = 0; i < 100; i++) yard.Step(0.05f);   // 5초 — 벨트에 철이 줄지어 흐른다
                Debug.Log($"[검증] 언로더 데모 — {unloader}, 컨테이너 철 {container.Inventory.TotalCount(ItemType.IronOre)} / 구리 {container.Inventory.TotalCount(ItemType.CopperOre)}, " +
                          $"받는 상자 {sink.Inventory.TotalCount()}개, 벨트 위 {net.ItemCount}개, 연결관 마스크 {unloader.IntakeMask} (북=1 동=2 남=4 서=8)");

                yard.ConveyorRenderer.Render(net);
                Shoot(cam, outputDir, "64_unloader_top.png",
                      new Vector3(47.9f, 2.7f, z - 3.0f), new Vector3(47.9f, 0.3f, z + 0.4f),
                      "컨테이너(왼쪽) → 언로더(호박색) → 벨트(철이 흐른다) → 상자. 윗면: 밝은 화살촉이 컨테이너 쪽에서 중심으로 들어오고(들어오는 곳), 어두운 화살표가 벨트 쪽을 가리킨다(나가는 곳). 앞 오른쪽 모서리의 작은 표식 = 철 지정");

                yard.ConveyorRenderer.Render(net);
                Shoot(cam, outputDir, "65_unloader_eye.png",
                      new Vector3(49.6f, 1.25f, z - 3.0f), new Vector3(47.2f, 0.4f, z + 0.5f),
                      "눈높이(남동쪽에서) — 몸통 앞의 주둥이가 벨트 위에 얹혀 있고, 윗면 화살표가 벨트 쪽을 가리키며, 컨테이너가 반대편(서)에 붙어 있다");

                // ── 2. 저장고가 두 쪽(서·북)에 붙은 언로더 — 밝은 입력 화살촉이 저장고마다 하나씩 ──
                const int z2 = 30;
                yard.InstallBox(new Vector3Int(29, 0, z2), 0f, -1, StorageTier.Box);
                yard.InstallBox(new Vector3Int(30, 0, z2 + 1), 0f, -1, StorageTier.Vault);
                var two = yard.InstallUnloader(new Vector3Int(30, 0, z2), Facing.East);
                for (int x = 31; x <= 34; x++) net.Place(new Vector3Int(x, 0, z2), ConveyorKind.Straight, Facing.East, true);
                yard.Step(0.05f);
                Debug.Log($"[검증] 언로더 데모 2 — 서(상자)·북(금고)에 저장고, 연결관 마스크 {two.IntakeMask} (북=1 동=2 남=4 서=8 → 북+서 = 9)");
                yard.ConveyorRenderer.Render(net);
                Shoot(cam, outputDir, "66_unloader_two_storages.png",
                      new Vector3(30.9f, 3.0f, z2 - 2.6f), new Vector3(30.7f, 0.3f, z2 + 0.4f),
                      "저장고가 두 쪽에 붙은 언로더(동쪽으로) — 서쪽 상자와 북쪽 금고 쪽에서 밝은 입력 화살촉이 하나씩 들어온다. 앞(동)은 늘 출구라 입력이 없고 어두운 화살표가 벨트를 가리킨다");

                // ── 3. 고스트 — R 로 돌린 네 방향을 2x2 로. 각 칸 서쪽에 상자, 앞쪽에 벨트 한 칸. 서쪽을 보면 앞이 저장고라 입력이 없다 ──
                //      배치: 위 줄 = 북·동, 아래 줄 = 남·서
                const int z3 = 20;
                var facings = new[] { Facing.North, Facing.East, Facing.South, Facing.West };
                var ghostCells = new[]
                {
                    new Vector3Int(10, 0, z3 + 6), new Vector3Int(16, 0, z3 + 6),
                    new Vector3Int(10, 0, z3), new Vector3Int(16, 0, z3),
                };
                for (int r = 0; r < 4; r++)
                {
                    var cell = ghostCells[r];
                    yard.InstallBox(cell + Facing.West.Delta(), 0f, -1, StorageTier.Box);
                    if (facings[r] != Facing.West) net.Place(cell + facings[r].Delta(), ConveyorKind.Straight, facings[r], true);
                    int mask = yard.StorageMaskAround(cell, facings[r]);
                    yard.Ghost.ShowUnloader(cell, facings[r], mask, true, null);
                }
                yard.ConveyorRenderer.Render(net);
                // ShowUnloader 는 그리기 명령만 낸다 — 같은 프레임에 카메라가 찍으므로 넷이 한 장에 담긴다
                Shoot(cam, outputDir, "67_unloader_ghost_rotations.png",
                      new Vector3(13.6f, 7.6f, z3 - 3.2f), new Vector3(13.6f, 0.0f, z3 + 3.4f),
                      "고스트 — R 로 돌린 네 방향(위 줄 북·동, 아래 줄 남·서). 초록 몸통 위: 어두운 화살표·주둥이 = 나가는 쪽, 밝은 화살촉·연결관 = 꺼내는 저장고(왼쪽 상자). 서쪽을 보면 앞이 저장고라 입력이 없다");

                // ── 4. 지정 창 — 정밀 컨베이어 지정 창을 재사용한 창(제목·해제 문구·상태 4줄만 다르다) ──
                var uiGo = new GameObject("UnloaderUI");
                uiGo.transform.SetParent(root.transform, false);
                var view = uiGo.AddComponent<PrecisionConveyorView>();
                view.Configure("언로더", "해제 — 아무 종류나 꺼낸다", 4);
                view.Status = () => yard.UnloaderStatus(unloader);
                view.UseCameraSpace(cam);
                view.Open();
                Shoot(cam, outputDir, "68_unloader_ui.png",
                      new Vector3(46f, 1.6f, z - 6f), new Vector3(50f, 0.5f, z),
                      "언로더 지정 창 — 상태 4줄(지정 / 꺼내는 곳 / 내보내는 곳 / 꺼낸 개수), 광석 6 + 주괴·합금 6 버튼, 해제, 닫기");
                view.Close();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                previousRoot.SetActive(true);
            }
        }

        /// <summary>
        /// F9 치트가 놓는 테스트 광맥이 지표면에 실제로 드러나는지.
        ///
        /// 앞 단계에서 단면을 파낸 월드에 놓으면 구덩이 위에 뜨므로 깨끗한 월드를 따로 만든다.
        /// 좌표는 DebugCheats 가 유일한 출처다 — 여기서 다시 적지 않는다.
        /// </summary>
        static void CaptureTestVeins(Camera cam, string outputDir, GameObject previousRoot)
        {
            // 같은 좌표에 복셸 월드가 둘이면 면이 격롬한다. 앞 월드를 잠재운다.
            previousRoot.SetActive(false);

            var root = new GameObject("TestVeinWorld");
            try
            {
                var world = root.AddComponent<VoxelWorld>();
                world.logStatsOnGenerate = false;
                world.Generate();

                var cheats = root.AddComponent<DebugCheats>();
                cheats.World = world;
                cheats.PlaceTestVeins();

                Shoot(cam, outputDir, "21_test_veins.png",
                      new Vector3(-4f, 20f, 31f), new Vector3(28f, -1f, 31f),
                      "F9 테스트 광맥 6개. 광산 입구 동쪽 지표면, 14~16m 간격");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                previousRoot.SetActive(true);
            }
        }

        /// <summary>
        /// 2a 광맥이 실제로 지형에 보이는지. 확률로 흩어져 있으므로 우연에 기대지 않고
        /// 단면 근처에서 실제로 생성된 광맥을 찾아 그 앞으로 카메라를 보낸다.
        /// </summary>
        static void CaptureVeins(Camera cam, string outputDir, VoxelWorld world)
        {
            // 광맥을 먼저 찾고, 그 앞을 파내서 보이게 만든다.
            // 단면(x 24~39) 안을 뒤지면 이미 파낸 자리라 광맥이 남아 있을 리 없다.
            for (int depth = 6; depth < 36; depth++)
            {
                int y = WorldSettings.YOfDepth(depth);
                for (int z = 8; z < WorldSettings.SizeZ - 8; z++)
                for (int x = 8; x < WorldSettings.SizeX - 8; x++)
                {
                    // 칸의 첫 표본 재질이 광맥인 칸만 (광맥은 칸에 정렬된 6x6x6 표본이라 광맥 안의 칸은 표본이 전부 광맥 재질이다)
                    if (!VeinDistribution.IsVein(world.Field.MaterialAt(x * WorldSettings.SamplesPerMeter, (y - WorldSettings.MinY) * WorldSettings.SamplesPerMeter, z * WorldSettings.SamplesPerMeter))) continue;
                    if (!VeinDistribution.TryGetVeinOrigin(x, y, z, world.seed, out var origin, out var type))
                        continue;

                    // 덩어리 앞(-z 쪽)을 파서 관람용 공간을 만든다.
                    int carved = CarveCells(world,
                        new Vector3Int(origin.x - 3, origin.y - 1, origin.z - 7),
                        new Vector3Int(8, 5, 7));
                    world.FlushDirtyChunks();

                    var center = new Vector3(origin.x + 1f, origin.y + 1f, origin.z);
                    Debug.Log($"[검증] 광맥 캡처 — {type} @ 원점 {origin} " +
                              $"(깊이 {WorldSettings.DepthOf(origin.y)}), 관람용 굴착 {carved}블록");

                    Shoot(cam, outputDir, "11b_ore_vein.png",
                          center + new Vector3(0f, 1.2f, -4.2f), center,
                          $"광맥 ({type}) 3x3x3 덩어리. 곡괭이로 못 캐고 추출기를 설치한다");

                    // "1칸 통로에서 압도적인가" — 1칸 폭·2칸 높이 통로를 광맥 정면(가운데 열)까지 파고
                    // 눈높이에서 본다. 통로 폭이 1 이라 2x2x2 든 3x3x3 이든 시야는 광맥 면으로 꽉 찬다.
                    int tx = origin.x + 1;                      // 가운데 열
                    int ty = origin.y;                          // 광맥 바닥 줄 = 통로 바닥
                    int carvedTunnel = CarveCells(world,
                        new Vector3Int(tx, ty, origin.z - 10),
                        new Vector3Int(1, 2, 10));
                    // 앞서 판 관람 공간(origin.z-7 ~ origin.z-1)이 통로 옆면을 뚫어 놓았으므로
                    // 벽을 다시 세운다 — 관람 공간 양옆 열을 돌로 되돌린다.
                    for (int zz = origin.z - 7; zz < origin.z; zz++)
                    for (int yy = origin.y - 1; yy < origin.y + 4; yy++)
                    for (int xx = origin.x - 3; xx < origin.x + 5; xx++)
                        if (xx != tx || yy < ty || yy >= ty + 2)
                            PaintCell(world, new Vector3Int(xx, yy, zz), WorldSettings.BlockAtDepth(WorldSettings.DepthOf(yy)));
                    world.FlushDirtyChunks();

                    Debug.Log($"[검증] 1칸 통로 캡처 — 통로 ({tx}, {ty}~{ty + 1}, {origin.z - 10}~{origin.z - 1}) 굴착 {carvedTunnel}블록, " +
                              $"통로 폭 1 / 광맥 폭 3: 정면 우회는 옆으로 1~2칸 + 앞으로 3칸");
                    Shoot(cam, outputDir, "35_vein_from_tunnel.png",
                          new Vector3(tx + 0.5f, ty + 1.56f, origin.z - 3.5f),
                          new Vector3(tx + 0.5f, ty + 1.0f, origin.z + 0.5f),
                          $"1칸 통로 안에서 3.5m 앞의 3x3x3 광맥 정면. 통로 폭이 1 이라 면이 시야를 채운다 — 2x2x2 도 같았다");
                    return;
                }
            }
            Debug.LogWarning("[검증] 광맥을 못 찾아 스크린샷을 건너뛴다");
        }

        /// <summary>
        /// SPEC 2장 지상 구역과 상점/상태바 UI 가 실제로 화면에 나오는지 확인한다.
        /// </summary>
        static void CaptureSurfaceAndShop(Camera cam, string outputDir, VoxelWorld world, Transform parent)
        {
            // 앞 단계(CaptureOreAndInventory)에서 만든 인벤 UI 가 남아 있으면 겹쳐 보인다.
            foreach (var name in new[] { "InventoryUI", "HotbarUI" })
            {
                var previous = parent.Find(name);
                if (previous != null) previous.gameObject.SetActive(false);
            }

            var surfaceGo = new GameObject("SurfaceWorld");
            surfaceGo.transform.SetParent(parent, false);
            var surface = surfaceGo.AddComponent<SurfaceWorld>();
            surface.Build(world);

            Shoot(cam, outputDir, "12_surface_overview.png",
                  new Vector3(-40f, 34f, -18f), new Vector3(-24f, 0f, 31f),
                  "지상 4개 구역 — 왼쪽 상점(주황) / 가운데 계곡 웅덩이(파랑) / 오른쪽 광산 입구 트렌치");

            Shoot(cam, outputDir, "13_valley_pond.png",
                  new Vector3(SurfaceWorld.ValleyX - 12f, 6f, SurfaceWorld.LaneZ - 10f),
                  new Vector3(SurfaceWorld.ValleyX, 0f, SurfaceWorld.LaneZ),
                  "계곡 웅덩이. E 홀드 3초로 사금을 캔다");

            Shoot(cam, outputDir, "14_mine_entrance.png",
                  new Vector3(SurfaceWorld.TrenchStartX - 10f, 7f, SurfaceWorld.LaneZ - 9f),
                  new Vector3(SurfaceWorld.TrenchEndX, -4f, SurfaceWorld.LaneZ + 1.5f),
                  "광산 입구 경사로 (기울기 29도). 지상에서 걸어 내려갔다 올라올 수 있다");

            // --- UI ---
            var finances = new Finances();
            var clockGo = new GameObject("GameClock");
            clockGo.transform.SetParent(parent, false);
            var clock = clockGo.AddComponent<GameClock>();
            clock.SkipToDay(40);            // 남은 기한 2년 4개월 (SPEC 7장 예시 표기)
            finances.Earn(2400);
            finances.Repay(1600);

            var hudGo = new GameObject("HudUI");
            hudGo.transform.SetParent(parent, false);
            var hud = hudGo.AddComponent<HudView>();
            hud.Bind(finances, clock);
            hud.UseCameraSpace(cam);
            hud.ShowHold("사금 채취 62%", 0.62f);
            hud.ShowBlocker(ProjectMine.Player.MiningBlockerText.Of(
                ProjectMine.Player.MiningBlocker.TierTooLow, BlockType.BedrockA));
            hud.SetCrosshairAimed(true);

            // 플레이어 인벤(핫바 9 + 본 격자). 곡괭이·상자·벨트가 광석과 한 인벤에 든다.
            var inventory = Inventory.CreatePlayer();
            var rack = new PickaxeRack(inventory);
            rack.Add(PickaxeTier.Wood);                      // 칸 1
            inventory.Add(ItemType.CopperOre, 46);           // 칸 2
            inventory.Add(ItemType.IronOre, 18);             // 칸 3
            inventory.Add(ItemType.GoldOre, 3);              // 칸 4
            inventory.Add(ItemType.GoldDust, 27);            // 칸 5
            inventory.Add(ItemType.StorageBox, 3);           // 칸 6
            inventory.Add(ItemType.ConveyorStraight, 64);    // 칸 7
            var shop = new Shop(inventory, finances, rack);

            var hotbar = new Hotbar(inventory);

            var invGo = new GameObject("HotbarUI2");
            invGo.transform.SetParent(parent, false);
            var invView = invGo.AddComponent<HotbarView>();
            invView.Bind(hotbar, inventory, rack);
            invView.UseCameraSpace(cam);

            Shoot(cam, outputDir, "15_hud.png",
                  new Vector3(SurfaceWorld.ValleyX - 8f, 1.6f, SurfaceWorld.LaneZ - 6f),
                  new Vector3(SurfaceWorld.ValleyX, 0.5f, SurfaceWorld.LaneZ),
                  "상단 상태바(소지금/부채/남은 기한/날짜) + 홀드 진행 바 + 하단 핫바 + 중앙 크로스헤어");
            CheckCrosshairPixels(Path.Combine(outputDir, "15_hud.png"));

            // 크로스헤어만 따로 — 조준 대상 있음(진함) / 없음(옅음)
            hud.HideBlocker();
            hud.HideHold();
            hud.SetCrosshairAimed(false);
            Shoot(cam, outputDir, "34_crosshair_idle.png",
                  new Vector3(SurfaceWorld.ValleyX - 8f, 1.6f, SurfaceWorld.LaneZ - 6f),
                  new Vector3(SurfaceWorld.ValleyX, 0.5f, SurfaceWorld.LaneZ),
                  "크로스헤어 — 조준 대상 없음(옅음). 화면 정중앙");
            hud.SetCrosshairAimed(true);
            hud.ShowBlocker(ProjectMine.Player.MiningBlockerText.Of(
                ProjectMine.Player.MiningBlocker.TierTooLow, BlockType.BedrockA));
            hud.ShowHold("사금 채취 62%", 0.62f);

            var shopGo = new GameObject("ShopUI");
            shopGo.transform.SetParent(parent, false);
            var shopView = shopGo.AddComponent<ShopView>();
            shopView.Bind(shop, inventory, finances, rack);
            shopView.UseCameraSpace(cam);
            shopView.Open();

            Debug.Log($"[검증] 상점 UI 캡처 내용: {finances}, {rack}, 인벤 {inventory}");

            Shoot(cam, outputDir, "16_shop_ui.png",
                  new Vector3(SurfaceWorld.ShopX + 10f, 1.6f, SurfaceWorld.LaneZ - 6f),
                  new Vector3(SurfaceWorld.ShopX, 2f, SurfaceWorld.LaneZ),
                  "상점/은행 패널 — 판매 / 곡괭이 구매·판매 / 대출 상환");

            // 광산수레 인벤 UI. 상점 위에 겹치지 않게 상점을 먼저 닫는다.
            shopView.Close();

            var cartInventory = new Inventory(Inventory.MinecartSlotCount);
            cartInventory.Add(ItemType.CopperOre, 830);
            cartInventory.Add(ItemType.IronOre, 240);
            cartInventory.Add(ItemType.GoldOre, 36);

            var cartUiGo = new GameObject("MinecartUI");
            cartUiGo.transform.SetParent(parent, false);
            var cartUi = cartUiGo.AddComponent<StorageView>();
            cartUi.Bind(inventory, cartInventory, "광산수레");
            cartUi.UseCameraSpace(cam);
            cartUi.Open();

            Shoot(cam, outputDir, "18_minecart_ui.png",
                  new Vector3(SurfaceWorld.ValleyX - 8f, 1.6f, SurfaceWorld.LaneZ - 6f),
                  new Vector3(SurfaceWorld.ValleyX, 0.5f, SurfaceWorld.LaneZ),
                  "광산수레 인벤 — 종류별로 \"1개 넣기 / 전부 넣기 / 1개 꺼내기 / 전부 꺼내기\"");

            cartUi.Close();

            // 2a 추출기 인벤 (꺼내기 전용)
            var extractorInventory = new Inventory(ExtractorSpec.SlotCount);
            extractorInventory.Add(ItemType.GoldOre, 73);

            var machineUiGo = new GameObject("MachineUI");
            machineUiGo.transform.SetParent(parent, false);
            var machineUi = machineUiGo.AddComponent<StorageView>();
            machineUi.Bind(inventory, extractorInventory,
                           ExtractorSpec.DisplayName(ExtractorTier.Large), allowPut: false,
                           visibleItems: new[] { ItemType.GoldOre },
                           statusText: () =>
                               $"{ExtractorSpec.RateText(ExtractorTier.Large)}   " +
                               $"{ExtractorSpec.FillText(ExtractorTier.Large, extractorInventory.TotalCount())}");
            machineUi.UseCameraSpace(cam);
            machineUi.Open();

            Shoot(cam, outputDir, "19_extractor_ui.png",
                  new Vector3(SurfaceWorld.ValleyX - 8f, 1.6f, SurfaceWorld.LaneZ - 6f),
                  new Vector3(SurfaceWorld.ValleyX, 0.5f, SurfaceWorld.LaneZ),
                  "추출기 인벤 — 산출 광종 1행만. 헤더에 시간당 산출과 가득 차기까지 남은 시간");

            machineUi.Close();

            // 2e-2 컨테이너 100칸 가득 — 보관함 UI 는 칸이 아니라 광석 종류(행)를 그리므로 상자(20칸)와 같은 크기다.
            var containerInventory = new Inventory(StorageSpec.ContainerSlots);
            containerInventory.Add(ItemType.CopperOre, 3000);
            containerInventory.Add(ItemType.IronOre, 2500);
            containerInventory.Add(ItemType.GoldOre, 1500);
            containerInventory.Add(ItemType.GoldDust, 1000);
            containerInventory.Add(ItemType.DiamondOre, 1000);
            containerInventory.Add(ItemType.EmeraldOre, 1000);

            var containerUiGo = new GameObject("ContainerUI");
            containerUiGo.transform.SetParent(parent, false);
            var containerUi = containerUiGo.AddComponent<StorageView>();
            containerUi.Bind(inventory, containerInventory, StorageSpec.DisplayName(StorageTier.Container));
            containerUi.UseCameraSpace(cam);
            containerUi.Open();
            Debug.Log($"[검증] 컨테이너 UI — {containerInventory.UsedSlots()}/{containerInventory.SlotCount}칸 {containerInventory.TotalCount():N0}개, " +
                      $"패널 {containerUi.PanelSize.x:0} x {containerUi.PanelSize.y:0}");

            Shoot(cam, outputDir, "63_container_ui_full.png",
                  new Vector3(SurfaceWorld.ValleyX - 8f, 1.6f, SurfaceWorld.LaneZ - 6f),
                  new Vector3(SurfaceWorld.ValleyX, 0.5f, SurfaceWorld.LaneZ),
                  "컨테이너 100칸 가득(10,000개) — 보관함 UI 는 칸이 아니라 광석 종류를 그려서 상자와 같은 크기. 헤더에 개수와 사용 칸 수");

            containerUi.Close();

            // TAB 인벤 패널. 핫바 9칸을 곡괭이 + 상자 + 벨트 6종 + 추출기로 꽉 채우고 본 격자엔 광석·여분.
            // 앞 단계에서 만든 핫바가 살아 있으면 여러 줄이 같은 자리에 겹쳐 그려진다.
            foreach (var name in new[] { "HotbarUI", "HotbarUI2" })
            {
                var old = parent.Find(name);
                if (old != null) old.gameObject.SetActive(false);
            }

            var panelInv = Inventory.CreatePlayer();
            var panelRack = new PickaxeRack(panelInv);
            panelRack.Add(PickaxeTier.Wood);                                 // 칸 1
            panelInv.Add(ItemType.StorageBox, 7);                            // 칸 2
            // 칸 3~8, 정확히 6칸 — AllKinds 를 전부 돌면(2d-1 이후 8종) 핫바(9칸)를 넘어 본 격자까지 밀린다.
            // 이 데모는 "핫바가 꽉 찼다" 를 보여주는 게 목적이라 원래 있던 6종만 쓴다.
            for (int i = 0; i < 6; i++)
                panelInv.Add(ItemDatabase.ItemOf(ConveyorSpec.AllKinds[i]), 24);
            panelInv.Add(ItemType.ExtractorLarge, 2);                        // 칸 9
            panelInv.Add(ItemType.CopperOre, 137);                           // 본 격자
            panelInv.Add(ItemType.GoldDust, 12);
            panelInv.Add(ItemType.ExtractorPortable, 4);
            panelInv.TakeFromSlot(4, 24);                                    // 5번(우측)을 다 써서 회색 0
            var panelHotbar = new Hotbar(panelInv);
            panelHotbar.Select(4);

            var hotbarUiGo = new GameObject("HotbarUI3");
            hotbarUiGo.transform.SetParent(parent, false);
            var hotbarUi = hotbarUiGo.AddComponent<HotbarView>();
            hotbarUi.Bind(panelHotbar, panelInv, panelRack);
            hotbarUi.UseCameraSpace(cam);

            Shoot(cam, outputDir, "27_hotbar_full.png",
                  new Vector3(SurfaceWorld.ValleyX - 8f, 1.6f, SurfaceWorld.LaneZ - 6f),
                  new Vector3(SurfaceWorld.ValleyX, 0.5f, SurfaceWorld.LaneZ),
                  "핫바 9칸에 곡괭이·상자·컨베이어 6종·추출기. 5번(우측)이 골라져 있고 다 써서 회색 0");

            // 패널은 본 격자 9칸만 그린다. 하단 핫바(HotbarUI3)를 넘겨 열리는 동안 드롭 대상으로 켠다 —
            // 실제 게임 배선(GameBootstrap)과 같다. 핫바 캔버스가 차단판 위(16)로 올라와 어둡게 깔리지 않는다.
            var stockUiGo = new GameObject("InventoryPanelUI");
            stockUiGo.transform.SetParent(parent, false);
            var stockUi = stockUiGo.AddComponent<InventoryPanelView>();
            stockUi.Bind(panelHotbar, panelInv, panelRack, hotbarUi);
            stockUi.UseCameraSpace(cam);
            stockUi.Open();
            // 게임에서는 SetInventoryOpen 이 조준 안내·홀드 안내를 감춘다 (패널이 그 자리를 덮는다). 캡처도 같게.
            hud.HideBlocker();
            hud.HideHold();

            Debug.Log($"[검증] TAB 인벤 캡처 내용 — {panelInv} / {panelHotbar}\n" +
                      $"        패널 칸 {stockUi.CellCount}개 (본 격자만), 하단 핫바 클릭 받음={hotbarUi.Interactive}, " +
                      $"핫바 정렬 {hotbarUi.Canvas.sortingOrder} (패널 {InventoryPanelView.SortingOrder})");

            Shoot(cam, outputDir, "20_inventory_panel.png",
                  new Vector3(SurfaceWorld.ValleyX - 8f, 1.6f, SurfaceWorld.LaneZ - 6f),
                  new Vector3(SurfaceWorld.ValleyX, 0.5f, SurfaceWorld.LaneZ),
                  "TAB 인벤 — 본 격자 9칸만. 바로 아래 하단 핫바가 차단판 위로 올라와 드롭 대상. 5번 칸(우측)이 다 써서 회색 0");

            // 끌고 있는 장면. 본 격자 10번(구리 100)을 집어 하단 핫바 4번 칸 위에 올린 채 찍는다 —
            // 라벨이 올라온 핫바 뒤로 숨지 않는지(정렬 17 > 16), 출발 칸이 다르게 칠해지는지 본다.
            var overSlot = hotbarUi.CellObject(3).transform.position;
            var dragData = new PointerEventData(EventSystem.current)
            {
                position = RectTransformUtility.WorldToScreenPoint(cam, overSlot),
            };
            stockUi.BeginDrag(Inventory.HotbarSlotCount, dragData);
            Shoot(cam, outputDir, "20b_inventory_drag.png",
                  new Vector3(SurfaceWorld.ValleyX - 8f, 1.6f, SurfaceWorld.LaneZ - 6f),
                  new Vector3(SurfaceWorld.ValleyX, 0.5f, SurfaceWorld.LaneZ),
                  "TAB 인벤 — 본 격자 10번(구리 100)을 끌어 하단 핫바 4번 위에 올린 장면. 라벨이 핫바 위에 그려진다");
            stockUi.EndDrag();

            stockUi.Close();
            hotbarUiGo.SetActive(false);

            var pauseGo = new GameObject("PauseMenuUI");
            pauseGo.transform.SetParent(parent, false);
            var pauseView = pauseGo.AddComponent<PauseMenuView>();
            pauseView.UseCameraSpace(cam);
            pauseView.Open();
            pauseView.ShowStatus("저장했다 — 바뀐 칸 1,284개, 6.1 KB");

            Shoot(cam, outputDir, "17_pause_menu.png",
                  new Vector3(SurfaceWorld.ValleyX - 8f, 1.6f, SurfaceWorld.LaneZ - 6f),
                  new Vector3(SurfaceWorld.ValleyX, 0.5f, SurfaceWorld.LaneZ),
                  "ESC 메뉴 — 저장 / 불러오기 / 계속하기 / 종료");
        }

        /// <summary>
        /// 광석 색 구분과 인벤 UI 가 실제로 화면에 나오는지 확인한다.
        /// 광석은 확률로 흩어져 있어 우연에 기대면 안 되므로, 벽면에 직접 심어 나란히 세운다.
        /// </summary>
        static void CaptureOreAndInventory(Camera cam, string outputDir, VoxelWorld world, Transform parent)
        {
            // 단면 벽(x=40)에 광석 3종을 세로로 심는다. 위부터 구리/철/금.
            int z = 30;
            PaintCell(world, new Vector3Int(40, WorldSettings.YOfDepth(14), z), BlockType.CopperOre);
            PaintCell(world, new Vector3Int(40, WorldSettings.YOfDepth(16), z), BlockType.IronOre);
            PaintCell(world, new Vector3Int(40, WorldSettings.YOfDepth(18), z), BlockType.GoldOre);
            // 모암 대비를 보려고 심층암 구간에도 하나씩
            PaintCell(world, new Vector3Int(40, WorldSettings.YOfDepth(30), z), BlockType.CopperOre);
            PaintCell(world, new Vector3Int(40, WorldSettings.YOfDepth(32), z), BlockType.IronOre);
            PaintCell(world, new Vector3Int(40, WorldSettings.YOfDepth(34), z), BlockType.GoldOre);
            world.FlushDirtyChunks();
            Debug.Log("[검증] 광석 색 비교용으로 x=40 벽면에 구리/철/금을 심었다 (깊이 14/16/18, 30/32/34)");

            Shoot(cam, outputDir, "09_ore_colors.png",
                  new Vector3(34f, -16f, z + 0.5f), new Vector3(40f, -18f, z + 0.5f),
                  "광석 색 구분 — 위부터 구리(주황)/철(은백)/금(노랑), 모암은 단단한 돌(청회색)");

            Shoot(cam, outputDir, "10_ore_colors_deep.png",
                  new Vector3(34f, -32f, z + 0.5f), new Vector3(40f, -34f, z + 0.5f),
                  "심층암(어두운 회보라) 위에서의 광석 색 대비");

            // 인벤 UI. ScreenSpaceOverlay 는 RenderTexture 캡처에 안 나오므로 카메라 공간으로 붙인다.
            // 캐면서 찬 인벤. 빈 칸에 순서대로 들어가므로 핫바 1~4 번에 광석이 온다.
            var inventory = Inventory.CreatePlayer();
            inventory.Add(ItemType.CopperOre, 100);
            inventory.Add(ItemType.CopperOre, 37);
            inventory.Add(ItemType.IronOre, 8);
            inventory.Add(ItemType.GoldOre, 2);

            var uiGo = new GameObject("HotbarUI");
            uiGo.transform.SetParent(parent, false);
            var view = uiGo.AddComponent<HotbarView>();
            var oreHotbar = new Hotbar(inventory);
            view.Bind(oreHotbar, inventory, new PickaxeRack(inventory));
            view.UseCameraSpace(cam);
            Debug.Log($"[검증] 핫바 캡처용 내용: {inventory} / {oreHotbar}");

            Shoot(cam, outputDir, "11_hotbar.png",
                  new Vector3(34f, -16f, z + 0.5f), new Vector3(40f, -18f, z + 0.5f),
                  "화면 하단 핫바 9칸. 빈 칸으로 시작해 캔 광석이 앞 칸부터 찬다. 약자 + 개수 + 숫자키 번호");
        }

        /// <summary>
        /// 버그 A(시야가 땅에 묻힘) 확인용. 같은 장면을 카메라 높이만 바꿔 두 번 찍는다.
        /// 발 위치(y = 0.02)는 플레이어가 지표면에 착지한 실제 값이고,
        /// 눈높이는 standHeight(1.7) - eyeOffset(0.14) = 1.56m 를 더한 값이다.
        /// </summary>
        static void CaptureEyeHeightComparison(Camera cam, string outputDir)
        {
            const float feetY = 0.02f;      // PlayMode 테스트에서 측정된 실제 착지 높이
            const float standHeight = 1.7f;  // FirstPersonController 기본값과 일치시킨다
            const float eyeOffset = 0.14f;
            float eyeY = feetY + standHeight - eyeOffset;

            Shoot(cam, outputDir, "07_eye_height_bug.png",
                  new Vector3(18f, feetY, 32.5f), new Vector3(40f, feetY, 32.5f),
                  $"[수정 전 재현] 카메라가 발밑(y={feetY:0.00})에 있을 때. 시야가 지표면에 묻힌다");

            Shoot(cam, outputDir, "08_eye_height_fixed.png",
                  new Vector3(18f, eyeY, 32.5f), new Vector3(40f, eyeY, 32.5f),
                  $"[수정 후] 카메라가 눈높이(y={eyeY:0.00})에 있을 때. 지평선이 화면 중앙에 온다");
        }

        /// <summary>
        /// 하이라이트 3상태를 단면 벽(x=40)에 세로로 나란히 배치한다.
        /// miner 를 비워 두면 수동 모드라 PlayerMiner 없이도 색을 직접 지정할 수 있다.
        /// </summary>
        static void PlaceHighlights(Transform parent)
        {
            // 깊이 6 = 약한 돌(조준), 깊이 8 = 약한 돌(진행 중), 깊이 10 = 암반층 A(나무 곡괭이로 불가)
            // 범위 표시는 벽(x=40, 바깥 법선 -x) 위 한 점을 중심으로 한 구의 고리다 (B-1: 블록 테두리 대체).
            const float radius = 0.8f;
            var normal = Vector3.left;

            var idle = Add(parent, "Highlight_Idle");
            idle.SetTarget(new Vector3(40f, WorldSettings.YOfDepth(6) + 0.5f, 32.5f), normal, radius, idle.idleColor);

            var breaking = Add(parent, "Highlight_Breaking");
            breaking.SetTarget(new Vector3(40f, WorldSettings.YOfDepth(8) + 0.5f, 32.5f), normal, radius,
                               Color.Lerp(breaking.idleColor, breaking.breakingColor, 0.6f));

            var blocked = Add(parent, "Highlight_Blocked");
            blocked.SetTarget(new Vector3(40f, WorldSettings.YOfDepth(10) + 0.5f, 32.5f), normal, radius, blocked.blockedColor);

            Debug.Log($"[검증] 범위 표시 3개 배치 (선 두께 {idle.lineThickness}m): " +
                      "깊이 6(조준) / 깊이 8(진행 60%) / 깊이 10(파괴 불가)");
        }

        /// <summary>miner 를 비워 두면 수동 모드라 PlayerMiner 없이도 색을 직접 지정할 수 있다.</summary>
        static CarveIndicator Add(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var highlight = go.AddComponent<CarveIndicator>();
            highlight.miner = null;
            return highlight;
        }

        /// <summary>
        /// 저장된 스크린샷의 정중앙 픽셀이 주변보다 밝은지 본다 — 크로스헤어가 실제로 화면 가운데 그려졌는지.
        /// 십자 팔이 7px 이므로 중앙에서 12px 떨어진 대각선 픽셀은 십자 밖이다.
        /// </summary>
        static void CheckCrosshairPixels(string path)
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGB24, false);
            try
            {
                tex.LoadImage(File.ReadAllBytes(path));
                int cx = tex.width / 2, cy = tex.height / 2;
                Color center = tex.GetPixel(cx, cy);
                Color arm = tex.GetPixel(cx + 5, cy);
                Color outside = tex.GetPixel(cx + 12, cy + 12);
                float Lum(Color c) => 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
                Debug.Log($"[검증] 크로스헤어 픽셀 ({tex.width}x{tex.height}) — 중앙 ({cx},{cy}) 밝기 {Lum(center):0.00}, " +
                          $"팔 (+5,0) {Lum(arm):0.00}, 십자 밖 (+12,+12) {Lum(outside):0.00} " +
                          $"→ 중앙이 밖보다 밝음={Lum(center) > Lum(outside) + 0.15f}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        static void Shoot(Camera cam, string dir, string fileName, Vector3 position, Vector3 lookAt, string caption)
        {
            cam.transform.position = position;
            cam.transform.rotation = Quaternion.LookRotation((lookAt - position).normalized, Vector3.up);

            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
            var tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            var previousActive = RenderTexture.active;

            try
            {
                var request = new RenderPipeline.StandardRequest { destination = rt };
                if (RenderPipeline.SupportsRenderRequest(cam, request))
                {
                    RenderPipeline.SubmitRenderRequest(cam, request);
                }
                else
                {
                    cam.targetTexture = rt;
                    cam.Render();
                    cam.targetTexture = null;
                }

                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                tex.Apply();

                string path = Path.Combine(dir, fileName);
                File.WriteAllBytes(path, tex.EncodeToPNG());
                Debug.Log($"[검증] 스크린샷 저장: {path} — {caption}");
            }
            finally
            {
                RenderTexture.active = previousActive;
                UnityEngine.Object.DestroyImmediate(tex);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }
        }
    }
}
