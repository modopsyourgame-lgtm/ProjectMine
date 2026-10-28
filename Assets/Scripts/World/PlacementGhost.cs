using System.Collections.Generic;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 설치 미리보기. 지금 Q 를 누르면 무엇이 어디에 놓일지 반투명으로 그린다.
    ///
    /// **GameObject 를 만들지 않는다.** 매 프레임 하나씩 만들고 지우면 그것만으로 GC 가 돈다.
    /// 인스턴스가 십여 개뿐이라 <see cref="Graphics.RenderMesh"/> 를 쓴다 —
    /// RenderMeshInstanced 는 SystemInfo.supportsInstancing 이 false 면 **예외를 던지고**,
    /// 배치모드(-nographics)에는 그 캡이 없다. 컨베이어 렌더러가 500개를 그릴 때만 인스턴싱이 값을 한다.
    ///
    /// 판정은 여기서 하지 않는다. "어디에 / 무엇을 / 놓을 수 있는가" 는 설치를 실제로 하는 쪽
    /// (ConveyorNetwork.CanPlace, MachineYard.CanInstallBox/CanInstallExtractor)이 정하고
    /// 여기는 받은 것을 그리기만 한다. 그래야 고스트가 초록인데 Q 가 거부하는 일이 없다.
    ///
    /// 벨트 생김새도 여기서 정하지 않는다. <see cref="ConveyorShape"/> 가 실물과 같은 부품을 내준다 —
    /// 고스트가 ㄱ자로 보였는데 실물은 일자면 방향을 맞춘 게 맞는지 알 수 없다.
    /// </summary>
    public class PlacementGhost
    {
        /// <summary>놓을 수 있을 때. 초록 반투명.</summary>
        public static readonly Color OkColor = new Color(0.25f, 1f, 0.45f, 0.40f);
        public static readonly Color OkStripeColor = new Color(0.70f, 1f, 0.80f, 0.70f);
        public static readonly Color OkChevronColor = new Color(0.02f, 0.30f, 0.10f, 0.85f);

        /// <summary>놓을 수 없을 때. 빨강 반투명.</summary>
        public static readonly Color BlockedColor = new Color(1f, 0.25f, 0.18f, 0.40f);
        public static readonly Color BlockedStripeColor = new Color(1f, 0.70f, 0.65f, 0.70f);
        public static readonly Color BlockedChevronColor = new Color(0.35f, 0.02f, 0.02f, 0.85f);

        Material okPlate, okStripe, okChevron;
        Material blockedPlate, blockedStripe, blockedChevron;
        Mesh cube;

        readonly List<Matrix4x4> plateParts = new List<Matrix4x4>(4);
        readonly List<Matrix4x4> stripeParts = new List<Matrix4x4>(4);
        readonly List<Matrix4x4> chevronParts = new List<Matrix4x4>(2);

        /// <summary>이번 프레임에 그리기를 건너뛰었는가. 배치모드 테스트가 단언한다.</summary>
        public bool RenderSkipped { get; private set; }

        /// <summary>이번 프레임에 낸 드로우 수. 0이면 아무것도 안 그린 것이다.</summary>
        public int DrawCalls { get; private set; }

        /// <summary>지금 그리고 있는 자리와 상태. 테스트가 이걸 본다.</summary>
        public bool Visible { get; private set; }
        public Vector3Int Cell { get; private set; }
        public bool Allowed { get; private set; }
        public string Reason { get; private set; }

        /// <summary>수레 고스트의 발 위치(덱 중심). 다른 설치물은 칸이 곧 자리라 없다. 테스트가 본다.</summary>
        public Vector3 Foot { get; private set; }

        /// <summary>컨베이어 미리보기일 때 그린 종류·방향. R 회전이 고스트에 반영됐는지 테스트가 본다.</summary>
        public ConveyorKind Kind { get; private set; }
        public Facing Facing { get; private set; }
        public bool LiftUp { get; private set; }

        /// <summary>언로더 미리보기일 때 그린 연결관 마스크(비트 k = 절대 방향 k 에 저장고가 붙었다). 테스트가 본다.</summary>
        public int IntakeMask { get; private set; }

        public void Build(SurfaceWorld surface)
        {
            if (surface == null) return;
            if (okPlate == null) okPlate = surface.CreateGhostMaterial(OkColor);
            if (okStripe == null) okStripe = surface.CreateGhostMaterial(OkStripeColor);
            if (okChevron == null) okChevron = surface.CreateGhostMaterial(OkChevronColor);
            if (blockedPlate == null) blockedPlate = surface.CreateGhostMaterial(BlockedColor);
            if (blockedStripe == null) blockedStripe = surface.CreateGhostMaterial(BlockedStripeColor);
            if (blockedChevron == null) blockedChevron = surface.CreateGhostMaterial(BlockedChevronColor);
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

        /// <summary>이번 프레임에는 아무것도 안 그린다.</summary>
        public void Hide()
        {
            Visible = false;
            DrawCalls = 0;
            RenderSkipped = false;
        }

        /// <summary>
        /// 컨베이어 미리보기. 조준 칸에 실물과 같은 모양(판·줄무늬·화살촉)으로 그린다.
        /// 꺾임은 ㄱ자, 수직은 기둥이라 지금 방향이 어디로 나가는지 보인다.
        /// </summary>
        public void ShowConveyor(Vector3Int cell, ConveyorKind kind, Facing facing,
                                 bool lift, bool allowed, string reason, Vector3 shake = default)
        {
            Visible = true;
            Cell = cell;
            Allowed = allowed;
            Reason = reason;
            Kind = kind;
            Facing = facing;
            LiftUp = lift;

            if (!Begin()) return;

            plateParts.Clear();
            stripeParts.Clear();
            chevronParts.Clear();
            ConveyorShape.Emit(kind, facing, lift, cell, plateParts, stripeParts, chevronParts);

            DrawAll(plateParts, allowed ? okPlate : blockedPlate, shake);
            DrawAll(stripeParts, allowed ? okStripe : blockedStripe, shake);
            DrawAll(chevronParts, allowed ? okChevron : blockedChevron, shake);
        }

        /// <summary>레일 미리보기일 때의 종류·방향. 테스트가 본다.</summary>
        public RailKind RailKind { get; private set; }

        readonly List<Matrix4x4> railBars = new List<Matrix4x4>(4);
        readonly List<Matrix4x4> railTies = new List<Matrix4x4>(6);
        readonly List<Matrix4x4> railPlates = new List<Matrix4x4>(1);

        /// <summary>
        /// 레일 미리보기. 실물과 같은 부품(RailShape) — 이웃에 따라 직선/ㄱ자, 경사는 기울인 판. mask 는 RailNetwork.ConnectionMask.
        /// </summary>
        public void ShowRail(in RailPiece piece, int mask, bool allowed, string reason, Vector3 shake = default)
        {
            Visible = true;
            Cell = piece.Cell;
            Allowed = allowed;
            Reason = reason;
            RailKind = piece.Kind;
            Facing = piece.Facing;

            if (!Begin()) return;

            railBars.Clear(); railTies.Clear(); railPlates.Clear();
            RailShape.Emit(piece, mask, railBars, railTies, railPlates);
            DrawAll(railTies, allowed ? okPlate : blockedPlate, shake);
            DrawAll(railPlates, allowed ? okPlate : blockedPlate, shake);
            DrawAll(railBars, allowed ? okStripe : blockedStripe, shake);
        }

        /// <summary>레버 미리보기. 받침 크기(Lever.BaseSize) 그대로.</summary>
        public void ShowLever(Vector3Int cell, bool allowed, string reason, Vector3 shake = default)
        {
            Visible = true;
            Cell = cell;
            Allowed = allowed;
            Reason = reason;

            if (!Begin()) return;

            Draw(cube, allowed ? okPlate : blockedPlate,
                 ConveyorShape.FloorCenter(cell) + new Vector3(0f, Lever.BaseSize.y * 0.5f, 0f) + shake,
                 Quaternion.identity, Lever.BaseSize);
        }

        /// <summary>하역장·적재장 미리보기. 몸통 크기(Dock.BodySize) 그대로.</summary>
        public void ShowDock(Vector3Int cell, bool allowed, string reason, Vector3 shake = default)
        {
            Visible = true;
            Cell = cell;
            Allowed = allowed;
            Reason = reason;

            if (!Begin()) return;

            Draw(cube, allowed ? okPlate : blockedPlate,
                 ConveyorShape.FloorCenter(cell) + new Vector3(0f, Dock.BodySize.y * 0.5f, 0f) + shake,
                 Quaternion.identity, Dock.BodySize);
        }

        /// <summary>상자 미리보기. 실제 몸통(0.8 x 0.6 x 0.8, 칸 바닥 기준)과 같은 크기다.</summary>
        /// <summary>
        /// 수레 고스트 — 실물 몸통(Minecart.BodySize)을 발 위치 foot 위에. 레일 칸이면 덱 중심, 아니면 조준 칸 바닥.
        /// cell 은 판정 칸(입구 경사로면 표면 칸 키) — foot 을 내림해서 얻으면 경사로 x=7 컬럼에서 한 칸 어긋난다.
        /// </summary>
        public void ShowCart(Vector3Int cell, Vector3 foot, bool allowed, string reason, Vector3 shake = default)
        {
            Visible = true;
            Cell = cell;
            Foot = foot;
            Allowed = allowed;
            Reason = reason;
            if (!Begin()) return;
            Draw(cube, allowed ? okPlate : blockedPlate, foot + new Vector3(0f, Minecart.BodyOffsetY, 0f) + shake, Quaternion.identity, Minecart.BodySize);
        }

        /// <summary>차량 고스트가 그린 상자의 중심(흔들림 포함) · 방향(yaw, 도) · 크기. 테스트가 본다.</summary>
        public Vector3 VehicleCenter { get; private set; }
        public float VehicleYaw { get; private set; }
        public Vector3 VehicleSize { get; private set; }

        /// <summary>
        /// 차량 고스트 (3단계) — 명세 크기 상자(<see cref="VehicleSpec.BodySize"/>)를 **차체 방향(yaw)으로 돌려** 그린다. 칸 상자와 달리 칸에 정렬되지 않고 조준한 점에 놓이므로
        /// 중심(<paramref name="center"/>)을 그대로 받는다 — 설치되는 실물과 같은 자리·방향이라 고스트가 초록인데 Q 가 거부하는 일이 없다 (판정은 <c>VehicleYard.CanInstall</c> 하나).
        /// 철거 하이라이트는 같은 함수에 실제 위치·방향을 주고 <c>allowed:false</c> 로 부른다. GameObject 도 할당도 없다.
        /// </summary>
        public void ShowVehicle(Vector3 center, float yawDeg, Vector3 size, bool allowed, string reason, Vector3 shake = default)
        {
            Visible = true;
            Cell = new Vector3Int(Mathf.FloorToInt(center.x), Mathf.FloorToInt(center.y), Mathf.FloorToInt(center.z));
            Allowed = allowed;
            Reason = reason;
            VehicleCenter = center + shake;   // 실제로 그린 중심 (철거 예약의 흔들림 포함)
            VehicleYaw = yawDeg;
            VehicleSize = size;
            if (!Begin()) return;
            Draw(cube, allowed ? okPlate : blockedPlate, center + shake, Quaternion.Euler(0f, yawDeg, 0f), size);
        }

        /// <summary>저장고 미리보기. 티어마다 실물 몸통 크기(StorageSpec.BodySize) 그대로다 — 상자·금고·컨테이너가 고스트에서도 갈린다.</summary>
        public void ShowBox(Vector3Int cell, bool allowed, string reason, Vector3 shake = default,
                            StorageTier tier = StorageTier.Box)
        {
            Visible = true;
            Cell = cell;
            Allowed = allowed;
            Reason = reason;

            if (!Begin()) return;

            Vector3 size = StorageSpec.BodySize(tier);
            Draw(cube, allowed ? okPlate : blockedPlate,
                 ConveyorShape.FloorCenter(cell) + new Vector3(0f, size.y * 0.5f, 0f) + shake,
                 Quaternion.identity, size);
        }

        /// <summary>판매기 미리보기. 실물 몸통(Vendor.BodySize) 그대로.</summary>
        public void ShowVendor(Vector3Int cell, bool allowed, string reason, Vector3 shake = default)
        {
            Visible = true;
            Cell = cell;
            Allowed = allowed;
            Reason = reason;

            if (!Begin()) return;

            Draw(cube, allowed ? okPlate : blockedPlate,
                 ConveyorShape.FloorCenter(cell) + new Vector3(0f, Vendor.BodySize.y * 0.5f, 0f) + shake,
                 Quaternion.identity, Vendor.BodySize);
        }

        /// <summary>
        /// 언로더 미리보기(SPEC 19장). 실물과 **같은 부품표**(<see cref="UnloaderShape"/>)로 그린다 — 몸통은 판, 주둥이·화살표는
        /// 어두운 색, 붙은 저장고 쪽 연결관은 밝은 색이다. 그래서 고스트에서도 "화살표·주둥이 쪽으로 나가고, 연결관이 뻗은 저장고에서
        /// 꺼낸다" 가 읽힌다. 색은 다른 고스트와 같은 초록/빨강(놓을 수 있는가)이라 새 의미를 만들지 않는다.
        /// </summary>
        public void ShowUnloader(Vector3Int cell, Facing facing, int intakeMask, bool allowed, string reason, Vector3 shake = default)
        {
            Visible = true;
            Cell = cell;
            Allowed = allowed;
            Reason = reason;
            Facing = facing;
            IntakeMask = intakeMask & ~(1 << (int)facing);

            if (!Begin()) return;

            plateParts.Clear();
            stripeParts.Clear();
            chevronParts.Clear();
            UnloaderShape.Emit(cell, facing, IntakeMask, plateParts, chevronParts, stripeParts);

            DrawAll(plateParts, allowed ? okPlate : blockedPlate, shake);
            DrawAll(chevronParts, allowed ? okChevron : blockedChevron, shake);
            DrawAll(stripeParts, allowed ? okStripe : blockedStripe, shake);
        }

        /// <summary>용광로 미리보기. 실물 몸통(Furnace.BodySize) 그대로.</summary>
        public void ShowFurnace(Vector3Int cell, bool allowed, string reason, Vector3 shake = default)
        {
            Visible = true;
            Cell = cell;
            Allowed = allowed;
            Reason = reason;

            if (!Begin()) return;

            Draw(cube, allowed ? okPlate : blockedPlate,
                 ConveyorShape.FloorCenter(cell) + new Vector3(0f, Furnace.BodySize.y * 0.5f, 0f) + shake,
                 Quaternion.identity, Furnace.BodySize);
        }

        /// <summary>주조기 미리보기. 실물 몸통(Caster.BodySize) 그대로.</summary>
        public void ShowCaster(Vector3Int cell, bool allowed, string reason, Vector3 shake = default)
        {
            Visible = true;
            Cell = cell;
            Allowed = allowed;
            Reason = reason;

            if (!Begin()) return;

            Draw(cube, allowed ? okPlate : blockedPlate,
                 ConveyorShape.FloorCenter(cell) + new Vector3(0f, Caster.BodySize.y * 0.5f, 0f) + shake,
                 Quaternion.identity, Caster.BodySize);
        }

        /// <summary>조합기 미리보기. 실물 몸통(Combiner.BodySize) 그대로.</summary>
        public void ShowCombiner(Vector3Int cell, bool allowed, string reason, Vector3 shake = default)
        {
            Visible = true;
            Cell = cell;
            Allowed = allowed;
            Reason = reason;

            if (!Begin()) return;

            Draw(cube, allowed ? okPlate : blockedPlate,
                 ConveyorShape.FloorCenter(cell) + new Vector3(0f, Combiner.BodySize.y * 0.5f, 0f) + shake,
                 Quaternion.identity, Combiner.BodySize);
        }

        /// <summary>
        /// 추출기 미리보기. 실물과 같은 칸(광맥 윗면의 한 칸) 한가운데에 등급 크기 그대로 세운다 —
        /// Extractor.FootOf / BodySize 를 그대로 읽으므로 MachineYard.InstallExtractor 와 어긋날 수 없다.
        /// </summary>
        public void ShowExtractor(Vector3Int veinOrigin, ExtractorTier tier, bool allowed, string reason, Vector3 shake = default)
        {
            Visible = true;
            Cell = Extractor.CellOf(veinOrigin);
            Allowed = allowed;
            Reason = reason;

            if (!Begin()) return;

            Vector3 size = Extractor.BodySize(tier);
            Draw(cube, allowed ? okPlate : blockedPlate,
                 Extractor.FootOf(veinOrigin) + new Vector3(0f, size.y * 0.5f, 0f) + shake,
                 Quaternion.identity, size);
        }

        /// <summary>평탄화 미리보기일 때 비우는 칸 수(칸 + 위 칸 = 2) / 채울 바닥 판의 두께(m, 0 이면 판을 안 그린다) / 머리 위 칸 일부를 못 비우는가. 테스트가 본다.</summary>
        public int FlattenClearCells { get; private set; }
        public float FlattenFillDepth { get; private set; }
        public bool FlattenHeadroomLimited { get; private set; }

        /// <summary>
        /// 평탄화 도구 미리보기 (B-2). 같은 계획(<c>TerrainFlattener.Plan</c>)을 그린다 — 비울 공간은 칸 바닥에서 <paramref name="clearCells"/> 칸 높이의 상자,
        /// 채울 바닥은 칸 바닥 평면 아래 <paramref name="fillDepth"/> 두께의 얇은 판(0 이면 안 그린다). 색은 다른 고스트와 같은 초록(다듬을 수 있다) / 빨강(거부)이고,
        /// 판은 줄무늬 색이라 상자와 갈린다 — 새 색을 만들면 SPEC 13장의 "초록/빨강" 표에 없는 뜻이 생긴다.
        /// 거부 사유와 머리 위 일부를 못 비운다는 사실은 <paramref name="reason"/> 이 말한다 (초록이어도 사실을 보인다).
        /// </summary>
        public void ShowFlatten(Vector3Int cell, bool allowed, string reason, int clearCells, float fillDepth,
                                bool headroomLimited, Vector3 shake = default)
        {
            Visible = true;
            Cell = cell;
            Allowed = allowed;
            Reason = reason;
            FlattenClearCells = clearCells;
            FlattenFillDepth = fillDepth;
            FlattenHeadroomLimited = headroomLimited;

            if (!Begin()) return;

            Vector3 floor = ConveyorShape.FloorCenter(cell);
            Draw(cube, allowed ? okPlate : blockedPlate,
                 floor + new Vector3(0f, clearCells * 0.5f, 0f) + shake,
                 Quaternion.identity, new Vector3(1f, clearCells, 1f));
            if (fillDepth > 0f)
                Draw(cube, allowed ? okStripe : blockedStripe,
                     floor - new Vector3(0f, fillDepth * 0.5f, 0f) + shake,
                     Quaternion.identity, new Vector3(1f, fillDepth, 1f));
        }

        bool Begin()
        {
            DrawCalls = 0;

            // 널 그래픽 디바이스(-nographics)에서만 건너뛴다.
            // Application.isBatchMode 로 막으면 **스크린샷 캡처도 배치모드**라 고스트가 한 장도 안 나온다.
            RenderSkipped = okPlate == null || cube == null
                            || SystemInfo.graphicsDeviceType
                               == UnityEngine.Rendering.GraphicsDeviceType.Null;
            return !RenderSkipped;
        }

        void DrawAll(List<Matrix4x4> parts, Material material, Vector3 shake = default)
        {
            if (material == null || cube == null) return;
            var rp = new RenderParams(material)
            {
                shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off,
                receiveShadows = false,
            };
            bool shaking = shake != Vector3.zero;
            for (int i = 0; i < parts.Count; i++)
            {
                Graphics.RenderMesh(rp, cube, 0, shaking ? Matrix4x4.Translate(shake) * parts[i] : parts[i]);
                DrawCalls++;
            }
        }

        void Draw(Mesh mesh, Material material, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            if (mesh == null || material == null) return;

            var rp = new RenderParams(material)
            {
                shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off,
                receiveShadows = false,
            };
            Graphics.RenderMesh(rp, mesh, 0, Matrix4x4.TRS(position, rotation, scale));
            DrawCalls++;
        }

        public override string ToString() =>
            Visible ? $"고스트 {Cell} {(Allowed ? "설치 가능" : $"불가 — {Reason}")}" : "고스트 없음";
    }
}
