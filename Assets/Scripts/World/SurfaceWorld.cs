using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// SPEC 2장 지상 구역. [상점/은행] - [계곡] - [광산 입구] - [광산 내부] 를 한 줄로 잇는다.
    ///
    /// 지상은 굴착 대상이 아니므로 복셀이 아니라 프리미티브(박스)로 만든다.
    /// 그래서 VoxelRaycast 가 아무것도 못 맞히고, 지상 굴착이 자동으로 차단된다.
    ///
    /// 복셀 광산은 x 0~64, z 0~64 를 차지한다. 지상 평지는 그 바깥(x < 0)에 깔고,
    /// 광산 상단면(y=0)이 광산 구역의 지면 역할을 한다. 두 면이 y=0 으로 같아 이어져 보인다.
    /// </summary>
    public class SurfaceWorld : MonoBehaviour
    {
        // --- 구역 배치 (SPEC 밖 튜닝값) ---
        public const float ShopX = -70f;      // 상점/은행
        public const float ValleyX = -32f;    // 계곡 웅덩이
        public const float EntranceX = 2f;    // 광산 입구 트렌치 시작
        public const float LaneZ = 31f;       // 네 구역을 잇는 통로의 중심 z

        public const float GroundMinX = -90f;

        /// <summary>지상 평지의 z 폭. BuildGround 와 IsGroundCell 이 같은 값을 봐야 한다.</summary>
        public const float GroundDepthZ = 96f;
        public const float PondRadius = 5f;

        // 광산 입구 트렌치: x 2~11 에서 지표(y=0)부터 깊이 5까지 내려가는 경사로
        public const int TrenchStartX = 2;
        public const int TrenchEndX = 11;
        public const int TrenchDepth = 5;
        public const int TrenchMinZ = 30;
        public const int TrenchMaxZ = 32;
        public const int LandingRun = 3;   // 경사로 끝에서 평평하게 이어지는 착지 구간 (블록)

        /// <summary>경사로 박스가 트렌치 벽 속으로 파고드는 깊이(양쪽 각각, m). 박스 옆면이 벽면과 같은 평면이면 벽 아래쪽이 겹쳐 깜박이고, 지형 둥근 모서리가 윗면을 뚫어 톱니로 보인다.</summary>
        public const float RampWallEmbed = 0.3f;

        [Header("색 (건물 모델링은 범위 밖 — 색만 다른 박스다)")]
        public Color groundColor = new Color(0.36f, 0.42f, 0.24f);
        public Color pondColor = new Color(0.18f, 0.40f, 0.62f);
        public Color shopColor = new Color(0.72f, 0.44f, 0.22f);
        public Color rampColor = new Color(0.48f, 0.46f, 0.42f);

        public Transform ShopBuilding { get; private set; }
        public Vector3 PondCenter { get; private set; }
        public Vector3 ShopDoor { get; private set; }

        /// <summary>
        /// 입구 경사로 박스의 콜라이더. 복셀 레이캐스트가 못 맞히는 유일한 지형이라, 레일 조준(SurfaceInteractor.TryGetAimCell)이
        /// 이 콜라이더 하나에만 Collider.Raycast 를 쏜다 — 레이어 없이도 다른 콜라이더(지면·상점·수레)에 안 걸린다.
        /// </summary>
        public Collider EntranceRamp { get; private set; }
        public Vector3 PlayerSpawn { get; private set; }

        Material sharedMaterial;

        /// <summary>지상 구조물을 만들고, 광산 입구 트렌치를 복셀 월드에서 파낸다.</summary>
        public void Build(VoxelWorld world)
        {
            BuildGround();
            BuildValley();
            BuildShop();
            CarveMineEntrance(world);
            BuildEntranceRamp();

            // 상점 앞에서 시작한다. 대출을 막 받은 상태라는 설정과 맞는다.
            PlayerSpawn = PlayerStartPoint;

            Debug.Log($"[지상] 상점 x={ShopX} / 계곡 x={ValleyX} / 광산 입구 x={EntranceX}~{TrenchEndX} (모두 z={LaneZ})\n" +
                      $"        상점→계곡 {ValleyX - ShopX:0}m, 계곡→입구 {EntranceX - ValleyX:0}m, " +
                      $"상점→입구 {EntranceX - ShopX:0}m (걷기 4.5m/s 기준 편도 약 {(EntranceX - ShopX) / 4.5f:0}초)\n" +
                      $"        플레이어 시작 {PlayerSpawn}");
        }

        // --- 구조물 ---

        void BuildGround()
        {
            // 광산 발자국(x 0~64) 바깥만 덮는다. 광산 위는 복셀 상단면이 지면이다.
            float width = 0f - GroundMinX;
            AddBox("Ground",
                   new Vector3(GroundMinX + width * 0.5f, -0.5f, LaneZ),
                   new Vector3(width, 1f, GroundDepthZ),
                   groundColor);
        }

        void BuildValley()
        {
            PondCenter = new Vector3(ValleyX, 0f, LaneZ);

            // "계곡 웅덩이 하나" 면 충분하다(SPEC 2장). 물은 지면에 살짝 얹은 얇은 판이다.
            // 콜라이더는 붙이지 않는다. 플레이어는 지면 위를 걷고, 상호작용은 거리로 판정한다.
            var pond = AddBox("ValleyPond",
                              new Vector3(ValleyX, 0.01f, LaneZ),
                              new Vector3(PondRadius * 2f, 0.02f, PondRadius * 2f),
                              pondColor);
            var collider = pond.GetComponent<Collider>();
            if (collider != null) DestroyRuntimeObject(collider);
        }

        void BuildShop()
        {
            // 건물 모델링은 범위 밖이다. 색만 다른 박스로 둔다.
            var shop = AddBox("ShopBuilding",
                              new Vector3(ShopX, 2.5f, LaneZ),
                              new Vector3(8f, 5f, 8f),
                              shopColor);
            ShopBuilding = shop.transform;
            ShopDoor = ShopDoorPoint;   // 광산 쪽 벽면
        }

        // --- 광산 입구 ---

        /// <summary>경사로 아래 착지면이 될 층. 이 층은 남겨야 발 디딜 바닥이 된다.</summary>
        const int LandingFloorDepth = TrenchDepth;          // 깊이 5 블록의 윗면이 y = -5
        const int DeepestCarveDepth = TrenchDepth - 1;      // 그래서 깊이 4 까지만 판다

        /// <summary>
        /// 지표에서 깊이 5까지 내려가는 트렌치를 복셀에서 파낸다.
        ///
        /// 중요: 경사로 끝(y = -5)보다 깊게 파면 안 된다. 그러면 경사로 끝에 낭떠러지가 생겨
        /// 내려갈 수는 있어도 걸어서 올라올 수 없다(stepOffset 0.15m). 착지면을 경사로 끝에 딱 맞춘다.
        /// 깊이 5 블록은 y -6~-5 를 차지하므로 그 윗면이 정확히 y = -5 = 경사로 끝이다.
        /// </summary>
        void CarveMineEntrance(VoxelWorld world)
        {
            if (world == null) return;

            // B-1: 트렌치는 이제 지형 생성(TerrainGenerator.CarveEntrance)이 밀도 장에 구워 넣는다 — 부호 있는 거리로 파서
            // 벽(z=30, 33, x=15)과 착지면(y=-5)이 정확한 평면에 놓이고, 세이브 델타에 실리지 않는다(처음 상태의 일부).
            // 여기서는 구워진 결과가 규약(착지면 y=-5)을 지키는지만 한 줄로 확인해 로그로 남긴다. 경사로 박스 아래 트렌치 바닥은
            // 박스 윗면보다 0.9m 아래에 깔린다(TerrainGenerator.RampClearance).
            float landing = LandingSurfaceHeight(world);
            Debug.Log($"[지상] 광산 입구 트렌치(지형에 구워짐): x {TrenchStartX}~{TrenchEndX + LandingRun + 1}, z {TrenchMinZ}~{TrenchMaxZ + 1}, " +
                      $"착지면 y={landing:0.00} (기대 -{TrenchDepth}.00)");
        }

        /// <summary>착지 구간 중앙(x=13, z=31.5) 위에서 아래로 밀도 장을 마칭해 바닥 높이를 잰다.</summary>
        static float LandingSurfaceHeight(VoxelWorld world)
        {
            var origin = new Vector3(TrenchEndX + 2f, 2f, (TrenchMinZ + TrenchMaxZ + 1) * 0.5f);
            return VoxelRaycast.Raycast(world, origin, Vector3.down, 20f, out var hit) ? hit.Point.y : float.NaN;
        }

        /// <summary>
        /// 트렌치 안에 경사로를 놓는다. 복셀 계단으로 만들면 stepOffset(0.15m) 때문에
        /// 1블록 턱을 걸어서 못 올라온다. 매끈한 경사면이어야 왕복이 된다.
        /// </summary>
        void BuildEntranceRamp()
        {
            // 경사로 z 중심은 블록 30~32 의 한가운데(31.5)다. LaneZ(31)와 다르다.
            float rampZ = (TrenchMinZ + TrenchMaxZ + 1) * 0.5f;
            var start = new Vector3(TrenchStartX, 0f, rampZ);
            var end = new Vector3(TrenchEndX, -TrenchDepth, rampZ);

            Vector3 delta = end - start;
            float length = delta.magnitude;
            float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;   // 약 -29도
            var rotation = Quaternion.Euler(0f, 0f, angle);

            // 두께 1.2: 아래 지형 바닥이 윗면보다 0.9m 아래(TerrainGenerator.RampClearance)에 묻혀야 벽 밑 둥근 모서리 색 번짐이 박스 윗면 위로 안 올라온다.
            const float thickness = 1.2f;
            // 경사면(윗면)이 start~end 선을 지나도록 두께의 절반만큼 아래로 내린다.
            Vector3 center = (start + end) * 0.5f - rotation * Vector3.up * (thickness * 0.5f);

            var ramp = AddBox("MineEntranceRamp", center,
                              new Vector3(length, thickness, TrenchMaxZ - TrenchMinZ + 1 + 2f * RampWallEmbed),
                              rampColor);
            ramp.transform.rotation = rotation;
            EntranceRamp = ramp.GetComponent<Collider>();

            Debug.Log($"[지상] 입구 경사로: 길이 {length:0.0}m, 기울기 {-angle:0.0}도 " +
                      $"(slopeLimit 50도 안쪽), 폭 {TrenchMaxZ - TrenchMinZ + 1}m");
        }

        // --- 유틸 ---

        GameObject AddBox(string name, Vector3 center, Vector3 size, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(transform, false);
            go.transform.position = center;
            go.transform.localScale = size;

            var renderer = go.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.material = MakeMaterial(color);
            return go;
        }

        /// <summary>
        /// 지상 구역과 같은 Unlit 머티리얼을 다른 곳(광산수레 몸통)에서도 쓸 수 있게 연다.
        /// 씬에 조명이 없어서 Lit 을 쓰면 새까맣게 나온다.
        /// </summary>
        /// <summary>
        /// 지상 평지가 이 칸을 받쳐 주는가.
        ///
        /// 지상(x &lt; 0)은 복셀이 아니라 프리미티브 박스라 밀도 장이 그 자리를 비어 있는 것으로 읽는다(맵 발자국 밖).
        /// 그래서 "아래가 고체 지형인가" 만 보면 상점·계곡 구역 전체에 컨베이어를 못 놓는다.
        /// 지면 박스와 **같은 상수**로 판정해서 그 구멍을 메운다.
        ///
        /// 웅덩이(ValleyPond)는 지면 위에 얹은 얇은 판이고 콜라이더도 없다. 물 위에 벨트를 놓는 것은
        /// 말이 안 되므로 원판 안쪽을 따로 제외한다.
        /// </summary>
        public static bool IsGroundCell(Vector3Int cell)
        {
            if (!IsGroundPlaneCell(cell)) return false;

            // 칸 중심이 웅덩이 원 안이면 제외
            float dx = (cell.x + 0.5f) - ValleyX;
            float dz = (cell.z + 0.5f) - LaneZ;
            return dx * dx + dz * dz > PondRadius * PondRadius;
        }

        /// <summary>
        /// 지상 평지 판(웅덩이 포함). 웅덩이는 콜라이더 없는 얇은 판이라 수레·플레이어가 그냥 지나간다 —
        /// 레일은 그 위를 지나도 된다(2c). 컨베이어·상자는 IsGroundCell(웅덩이 제외)을 그대로 쓴다.
        /// </summary>
        public static bool IsGroundPlaneCell(Vector3Int cell)
        {
            if (cell.y != 0) return false;
            if (cell.x < GroundMinX || cell.x >= 0f) return false;

            float halfZ = GroundDepthZ * 0.5f;
            return cell.z >= LaneZ - halfZ && cell.z < LaneZ + halfZ;
        }

        /// <summary>칸 중심이 웅덩이 원 안인가 (y 는 안 본다).</summary>
        public static bool IsPondCell(Vector3Int cell)
        {
            float dx = (cell.x + 0.5f) - ValleyX;
            float dz = (cell.z + 0.5f) - LaneZ;
            return dx * dx + dz * dz <= PondRadius * PondRadius;
        }

        // 상점 건물 박스(BuildShop 과 같은 상수). 중심 (ShopX, LaneZ), 가로세로 8 → x -74~-66, z 27~35 (끝 제외).
        const float ShopHalf = 4f;

        public static Vector3 ShopDoorPoint => new Vector3(ShopX + ShopHalf, 0f, LaneZ);
        public static Vector3 PlayerStartPoint => new Vector3(ShopX + 8f, 0.2f, LaneZ);

        /// <summary>
        /// 이 칸을 차지한 지상 구조물의 이름. 없으면 null. 설치 판정(레일·컨베이어·상자·레버·하역장)이 y=0 칸마다 묻는다 —
        /// 지상 프리미티브는 복셀이 아니라 "블록 안" 검사에 안 걸려서, 2b 부터 상점 건물 안에 벨트·레일이 놓였다.
        /// 지상 구조물은 상점(콜라이더 있는 박스) 하나다. 지면·웅덩이는 바닥이고, 입구 경사로는 표면 추종 레일이 지나야 하므로 여기 없다.
        /// </summary>
        public static string StructureAt(Vector3Int cell)
        {
            if (cell.y != 0) return null;
            if (cell.x + 0.5f > ShopX - ShopHalf && cell.x + 0.5f < ShopX + ShopHalf &&
                cell.z + 0.5f > LaneZ - ShopHalf && cell.z + 0.5f < LaneZ + ShopHalf)
                return "상점";
            return null;
        }

        /// <summary>설치 판정용 한 줄: 구조물 칸이면 사유를 주고 true.</summary>
        public static bool IsBlockedByStructure(Vector3Int cell, out string reason)
        {
            string s = StructureAt(cell);
            if (s == null) { reason = null; return false; }
            reason = $"{Korean.Subject(s)} 있는 칸이다";
            return true;
        }

        /// <param name="instanced">
        /// Graphics.RenderMeshInstanced 로 그릴 머티리얼이면 true.
        /// enableInstancing 이 false 인 채로 그 API 를 부르면 **예외를 던진다** (로그가 아니다).
        /// </param>
        public Material CreateUnlitMaterial(Color color, bool instanced = false)
        {
            var mat = MakeMaterial(color);
            if (instanced) mat.enableInstancing = true;
            return mat;
        }

        /// <summary>
        /// 설치 고스트용 반투명 머티리얼.
        ///
        /// **_BaseColor 의 알파만 낮추면 안 된다.** URP/Unlit 은 기본이 Opaque 라
        /// (_Surface=0, _SrcBlend=One, _DstBlend=Zero, _ZWrite=1, RenderType=Opaque)
        /// 알파가 셰이더 안에서 1.0 으로 뭉개져 불투명 덩어리로 그려진다.
        /// 블렌드 상태·렌더큐·키워드를 전부 손으로 세워야 실제로 비친다.
        /// </summary>
        public Material CreateGhostMaterial(Color color)
        {
            var mat = MakeMaterial(color);
            mat.name = "GhostMaterial";
            ConfigureTransparentMaterial(mat);
            return mat;
        }

        internal static void ConfigureTransparentMaterial(Material mat)
        {
            mat.SetFloat("_Surface", 1f);                     // 0=Opaque, 1=Transparent
            mat.SetFloat("_Blend", 0f);                       // 0=Alpha
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_AlphaClip", 0f);

            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHATEST_ON");

            // 불투명 큐에 남아 있으면 뒤 지형이 나중에 그려지며 고스트를 덮어쓴다.
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            mat.SetOverrideTag("RenderType", "Transparent");

            // 깊이·그림자 프리패스에 끼면 고스트가 SSAO 나 그림자에 실체처럼 잡힌다.
            mat.SetShaderPassEnabled("DepthOnly", false);
            mat.SetShaderPassEnabled("DepthNormals", false);
            mat.SetShaderPassEnabled("ShadowCaster", false);
        }

        Material MakeMaterial(Color color)
        {
            // 씬에 조명이 없다(SPEC 9장 조명은 범위 밖). Unlit 이어야 색이 보인다.
            if (sharedMaterial == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Unlit");
                if (shader == null) shader = Shader.Find("Unlit/Color");
                if (shader == null) Debug.LogWarning("[지상] Unlit 셰이더를 찾지 못했다. 지상 색이 안 나온다.");
                sharedMaterial = new Material(shader);
            }

            var mat = new Material(sharedMaterial) { name = "SurfaceMaterial" };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            return mat;
        }

        static void DestroyRuntimeObject(Object obj)
        {
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }
    }
}
