using ProjectMine.Economy;
using ProjectMine.Items;
using ProjectMine.Voxel;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectMine.Player
{
    /// <summary>왜 지금 이 곳을 못 깎는가.</summary>
    public enum MiningBlocker
    {
        None = 0,
        TierTooLow,      // 곡괭이 티어가 모자람 (암반층 A/B, 2e-1부터는 옛 바닥 암반도 — 드릴 필요)
        Unbreakable,     // 어떤 곡괭이로도(드릴 포함) 불가 — 맵 최하단 바닥 암반, 광맥
        InventoryFull,   // 광석 드랍을 받을 자리가 없음
        NoPickaxe,       // 곡괭이가 없다 (상점에서 사야 한다)
        Protected,       // 조준점이 설치물이 선 칸이거나 그 바로 아래 지지 바닥이다 (B-2) — 철거 모드로 먼저 걷어야 한다
    }

    /// <summary>
    /// 깎을 수 없는 사유를 화면에 띄울 한 줄로 바꾼다.
    ///
    /// 빨간 표시만으로는 "왜" 못 깎는지 알 수 없어 암반층을 버그로 오해하게 된다.
    /// 문구를 여기 한 곳에 모아 두면 HUD 와 테스트가 같은 것을 본다.
    /// </summary>
    public static class MiningBlockerText
    {
        /// <summary>조준점이 설치물이 서 있는 칸 / 그 아래 지지 바닥일 때 (B-2 굴착 보호).</summary>
        public const string ProtectedReason = "설치물이 있어 깎을 수 없다 — 철거 모드로 먼저 걷는다";

        /// <summary>사유가 없으면 빈 문자열.</summary>
        public static string Of(MiningBlocker blocker, BlockType target)
        {
            switch (blocker)
            {
                case MiningBlocker.NoPickaxe:
                    return "곡괭이 필요";

                case MiningBlocker.InventoryFull:
                    return "인벤토리가 가득 찼다";

                case MiningBlocker.Unbreakable:
                    // 광맥도 깎을 수 없지만 이유가 다르다. 못 깎는다는 말 대신 무엇을 할 수 있는지 알려준다 — 광맥에는 추출기를 놓는다(SPEC 11장).
                    // 추출기를 든 채 조준하면 설치 힌트(PlacementHint — "[Q] 휴대용 추출기" / 거부 사유)가 이 문구보다 먼저다.
                    return VeinDistribution.IsVein(target) ? "[Q] 추출기" : "더 깊이 팔 수 없다";

                case MiningBlocker.TierTooLow:
                    // 필요한 티어를 재질에서 역산한다. 암반층 A -> 철, B -> 강철.
                    int required = BlockDatabase.RequiredTier(target);
                    return $"{PriceTable.DisplayName((PickaxeTier)required)} 필요";

                case MiningBlocker.Protected:
                    return ProtectedReason;

                default:
                    return "";
            }
        }
    }

    /// <summary>
    /// SPEC 20장 구 깎기. 좌클릭 홀드 -> 조준한 표면 점을 중심으로 구 모양으로 밀도를 깎는다.
    ///
    /// 곡괭이는 작은 구, 드릴은 큰 구다(<see cref="pickaxeRadius"/> / <see cref="drillRadius"/>). 구 안의 재질마다 경도·티어 규칙은
    /// 그대로고(<see cref="TerrainCarver"/>), 깎는 속도는 "배율/경도 m³/s" 라 옛 블록 규칙(나무 곡괭이로 H 초에 1m³)과 같다.
    ///
    /// 판정 기준은 **조준한 점의 재질**이다 — 그게 깎을 수 없는 재질(티어 부족 암반·바닥·광맥·인벤이 가득 찬 광석)이면
    /// 아무것도 안 깎고 사유를 띄운다(옛 "주 블록이 유일한 판정 기준" 규칙의 연장). 조준점이 깎을 수 있는 재질이면 구 안에
    /// 깎을 수 없는 재질이 걸쳐 있어도 그것만 남기고 나머지를 깎는다 — 그래서 암반층은 평평한 벽으로 남는다.
    ///
    /// 광석은 깎아낸 광석 재질 부피를 종류별로 누적하다가 1m³ 가 될 때마다 아이템 1개로 인벤에 넣는다(캔 광석은 바닥에 안 떨어진다).
    /// 인벤에 자리가 없는 광석 종류는 구 안에 있어도 깎지 않고, 돌은 계속 깎는다. 그 회계는 <see cref="OreCollector"/> 한 곳이다 — 평탄화가 같은 것을 쓴다.
    ///
    /// **굴착 보호 (B-2).** <see cref="Protection"/> 이 있으면 설치물이 선 칸과 그 바로 아래 지지 바닥은 깎이지 않는다.
    /// 조준점의 표본(조준점 안쪽 가장 가까운 고체 표본)이 보호 칸이면 아무것도 안 깎고 <see cref="MiningBlocker.Protected"/> 를 띄운다 —
    /// 조준점이 보호 밖이고 구만 보호 칸에 걸치면 보호 표본만 남기고 나머지를 깎는다 (<see cref="TerrainCarver"/>). 철거는 이 보호를 거치지 않는다.
    ///
    /// 조준(레이마칭)은 좌클릭 여부와 무관하게 매 프레임 돈다.
    /// </summary>
    public class PlayerMiner : MonoBehaviour
    {
        public VoxelWorld world;
        public Camera cam;

        [Tooltip("조준 사거리 (m).")]
        public float reach = 5f;

        [Header("구 깎기 (SPEC 20장 — 손맛 조절 값)")]
        [Tooltip("곡괭이(나무·철·강철)가 깎는 구의 반지름 (m). 서서 지나려면 터널 지름이 1.74 이상이어야 해서(반지름 0.87) 한 번 파서는 엎드려야 지나간다.")]
        public float pickaxeRadius = 0.8f;

        [Tooltip("드릴이 깎는 구의 반지름 (m). 눈높이(1.56m)에서 수평으로 겨눠도 구 아래가 발 높이 근처에 닿으려면 1.41 이상이어야 한다.")]
        public float drillRadius = 1.6f;

        [Tooltip("드릴의 부피 속도 배율. 옛 드릴은 세로 두 칸을 한 번에 파서 실효 속도가 2배였다 — 두 칸 규칙을 없애며 그 2배를 속도로 이월했다.")]
        public float drillRateBonus = 2f;

        [Tooltip("깎기 틱 빈도 (Hz). 메쉬·콜라이더를 다시 만드는 빈도를 정한다. 높이면 부드럽지만 프레임 비용이 는다.")]
        public float carveTickHz = 20f;

        /// <summary>한 프레임에 몰아서 돌릴 수 있는 틱 상한 (긴 프레임 뒤 따라잡기로 연쇄 지연이 나지 않게).</summary>
        const int MaxTicksPerFrame = 4;

        [SerializeField]
        [Tooltip("현재 들고 있는 곡괭이 티어. 상점에서 사면 바뀐다.")]
        PickaxeTier pickaxeTier = PickaxeTier.Wood;

        [SerializeField]
        [Tooltip("곡괭이를 들고 있는가. SPEC 1장 루프상 게임 시작 시에는 맨손이다.")]
        bool hasPickaxe = true;

        [Tooltip("디버그용: 1/2/3 키로 곡괭이 티어 전환. 기본 꺼짐. " +
                 "실제 게임에서는 DebugCheats 가 이 역할을 대신한다. " +
                 "이 경로는 PickaxeRack 을 거치지 않아 상점 보유 목록과 어긋나므로, 미너 단독 테스트가 아니면 켜지 마라.")]
        public bool debugTierHotkeys = false;

        /// <summary>티어를 지정하면 그 곡괭이를 든 것으로 본다. 맨손으로 만들려면 Unequip() 을 쓴다.</summary>
        public PickaxeTier pickaxe
        {
            get => pickaxeTier;
            set { pickaxeTier = value; hasPickaxe = true; }
        }

        public bool HasPickaxe => hasPickaxe;

        /// <summary>맨손 상태로 만든다. 아무것도 깎을 수 없다.</summary>
        public void Unequip() => hasPickaxe = false;

        /// <summary>지금 들고 있는 도구가 깎는 구의 반지름 (m).</summary>
        public float CarveRadius => pickaxeTier == PickaxeTier.Drill ? drillRadius : pickaxeRadius;

        /// <summary>도구의 부피 속도 배율 (티어 배율 x 드릴 보너스). 깎는 속도 = 이 값 / 경도 m³/s.</summary>
        public float CarveSpeed => pickaxeTier.SpeedMultiplier() * (pickaxeTier == PickaxeTier.Drill ? drillRateBonus : 1f);

        /// <summary>
        /// 깎기가 **시작되는** 프레임에 한 번 — 좌클릭을 쥔 채 깎을 수 있는 곳을 조준해 깎이기 시작할 때.
        /// 못 깎는 곳(맨손·등급 부족·암반·광맥·인벤 가득)을 눌러도 나지 않는다.
        /// </summary>
        public event System.Action MiningStarted;

        /// <summary>직전 Tick 에서 깎이고 있었는가. 시작 프레임을 가리는 기준.</summary>
        bool wasMining;

        /// <summary>
        /// 지상 구조물(박스) 콜라이더 — 조준선이 이것을 먼저 지나면 그 뒤의 밀도 지형은 조준하지 않는다("지상은 깎이지 않는다").
        /// 지금 대상은 입구 경사로 박스(SurfaceWorld.EntranceRamp) 하나다: 트렌치 바닥(밀도 지형)이 경사로 윗면 90cm 아래(TerrainGenerator.RampClearance)에 깔려 있어서
        /// 밀도만 보고 조준하면 경사로를 겨눈 점이 그 밑 흙으로 잡혀 박스 밑을 파게 된다. 비워 두면 첫 조준 때 씬의 SurfaceWorld 에서 찾는다.
        /// </summary>
        public Collider groundBlocker;

        bool groundBlockerResolved;

        /// <summary>참이면 모드에서 굴착 입력을 받지 않는다.</summary>
        public System.Func<bool> InputLocked { get; set; }
        /// <summary>선택한 도구를 준비하고 굴착 입력을 받을 수 있는지 돌려준다.</summary>
        public System.Func<bool> PrepareInputTool { get; set; }
        /// <summary>도구가 없는 상태에서 새로 좌클릭한 경우의 안내.</summary>
        public System.Action InputToolRequired { get; set; }

        /// <summary>캔 광석이 들어갈 인벤토리. GameBootstrap 이 넣어준다. null 이면 자리 제한 없이 깎는다.</summary>
        public Inventory Inventory { get; set; }

        /// <summary>
        /// 굴착 보호 (B-2) — 설치물이 선 칸과 그 아래 지지 바닥을 알려 주는 쪽. null 이면 보호 없음(미너 단독 테스트 호환).
        /// MachineYard 가 구현해 GameBootstrap.WireInteractions 가 넣는다 (Yard 는 BuildPlayer 보다 늦게 만들어진다).
        /// </summary>
        public IProtectionSource Protection { get; set; }

        /// <summary>
        /// 광석 회계 — 굴착과 평탄화가 이 인스턴스 하나를 같이 쓴다 (누적기가 둘이면 1m³ 에 못 미친 소수 몫이 쪼개져 사라진다).
        /// 평탄화 컨텍스트(<see cref="FlattenContext.Ore"/>)에 이것을 넘겨라.
        /// </summary>
        public OreCollector Ore => oreCollector;

        // ── 조준 결과 ──

        public bool HasTarget { get; private set; }

        /// <summary>조준한 표면 위의 점 (월드 좌표). 구의 중심이다.</summary>
        public Vector3 TargetPoint { get; private set; }

        /// <summary>조준한 점의 표면 법선 (바깥 = 공기 쪽).</summary>
        public Vector3 TargetNormalF { get; private set; }

        // 조준 칸(설치·평탄화가 겨누는 1m 칸)은 미너가 아니라 AimCell.FromHit(TargetPoint, TargetNormalF) 한 함수가 정한다.

        /// <summary>카메라에서 조준점까지 거리(m). 없으면 +∞. 설치 조준이 지면 평면 교차와 비교한다.</summary>
        public float TargetDistance { get; private set; }

        /// <summary>조준점 안쪽 표본의 재질 — 깎을 수 있는지의 판정 기준이다.</summary>
        public BlockType TargetType { get; private set; }

        /// <summary>조준점의 표본이 보호 칸(설치물이 선 칸 / 지지 바닥)인가. <see cref="Protection"/> 이 없으면 늘 false.</summary>
        public bool TargetProtected { get; private set; }

        /// <summary>지금 조준점을 깎을 수 있는가.</summary>
        public bool TargetBreakable { get; private set; }

        /// <summary>못 깎는 이유. 표시 색을 이걸로 나눈다.</summary>
        public MiningBlocker Blocker { get; private set; }

        /// <summary>조준한 재질이 광석이면 그 아이템 (정보용). 광석이 아니면 None.</summary>
        public ItemType TargetDrop { get; private set; }

        /// <summary>
        /// 깎기 진행률 0~1 — 이번 "한 자리 파기"(고정된 구 하나) 동안 그 구 안의 깎을 수 있는 질량이 얼마나 줄었는가 (구가 다 파이거나
        /// 시선이 구 중심에서 반지름의 0.35배 이상 벗어나거나 손을 떼면 처음부터). 표시 색이 흰색에서 노랑으로 차오르는 데 쓴다.
        /// </summary>
        public float Progress01 { get; private set; }

        // ── 마지막 깎기 통계 (표시·테스트·측정용) ──

        /// <summary>직전 깎기 틱의 결과. 틱이 한 번도 없었으면 비어 있다.</summary>
        public CarveResult LastCarve { get; } = new CarveResult();

        /// <summary>지금까지 돈 깎기 틱 수와 깎아낸 총 부피 (m³).</summary>
        public int CarveTickCount { get; private set; }
        public float TotalCarvedVolume { get; private set; }

        readonly TerrainCarver carver = new TerrainCarver();
        readonly bool[] blocked = new bool[256];
        readonly float[] volumeCap = new float[256];
        readonly OreCollector oreCollector = new OreCollector();

        float carveClock;
        Vector3 sessionAnchor;
        Vector3 sessionNormal;
        bool sessionActive;
        float sessionMass0;

        /// <summary>직전 틱이 이 구에서 아무것도 못 깎았는가(구가 다 파였거나 남은 게 못 깎는 재질). 참이면 다음 프레임에 새 점을 잡는다.</summary>
        bool anchorSpent;

        /// <summary>앞 구를 다 파고 남은 작업량 (경도·m³). 다음 구의 첫 틱에 더한다.</summary>
        float carryWork;

        /// <summary>한 틱에 이 부피(m³) 이하밖에 못 깎으면 그 구는 다 판 것으로 본다 (밀도는 1/32768 단위라 그보다 작은 몫은 반올림에 먹힌다).</summary>
        const float SpentVolume = 1e-5f;

        /// <summary>
        /// 지금 깎는 구의 중심과 그 자리의 표면 법선. 깎는 동안에는 처음 겨눈 점에 고정되고(조준점은 깎는 만큼 물러난다), 아니면 조준점이다.
        /// 범위 표시 고리가 이것을 따라가야 "고리 = 실제로 파이는 구" 가 된다.
        /// </summary>
        public Vector3 CarveCenter => sessionActive ? sessionAnchor : TargetPoint;
        public Vector3 CarveNormal => sessionActive ? sessionNormal : TargetNormalF;

        void Update()
        {
            if (debugTierHotkeys) HandleTierHotkeys();

            var mouse = Mouse.current;
            bool hasPointer = mouse != null && Cursor.lockState == CursorLockMode.Locked;
            TickInput(hasPointer && mouse.leftButton.isPressed, hasPointer && mouse.leftButton.wasPressedThisFrame, Time.deltaTime);
        }

        /// <summary>좌클릭 입력을 현재 모드와 도구 선택으로 거른 뒤 굴착 틱에 전달한다.</summary>
        public void TickInput(bool held, bool pressed, float deltaTime)
        {
            bool mineHeld = held && !(InputLocked?.Invoke() ?? false);
            if (mineHeld && PrepareInputTool != null && !PrepareInputTool())
            {
                if (pressed) InputToolRequired?.Invoke();
                mineHeld = false;
            }
            Tick(mineHeld, deltaTime);
        }

        /// <summary>입력에서 분리해 뒀기 때문에 테스트에서 마우스 없이 직접 호출할 수 있다.</summary>
        public void Tick(bool mineHeld, float deltaTime)
        {
            if (world == null || cam == null) { ClearTarget(); return; }

            if (!VoxelRaycast.Raycast(world, cam.transform.position, cam.transform.forward, reach, out var hit)
                || BlockedByGround(cam.transform.position, cam.transform.forward, hit.Distance))
            {
                ClearTarget();
                return;
            }

            HasTarget = true;
            TargetPoint = hit.Point;
            TargetNormalF = hit.Normal;
            TargetDistance = hit.Distance;
            TargetType = hit.Type;
            EvaluateTarget(hit.Type, hit.Point, hit.Normal);

            if (!mineHeld || !TargetBreakable)
            {
                EndSession();
                wasMining = false;
                carveClock = 0f;
                carryWork = 0f;
                return;
            }

            if (!wasMining) { wasMining = true; MiningStarted?.Invoke(); }

            // 한 자리 파기는 처음 겨눈 점을 구 중심으로 고정해 그 구를 끝까지 깎는다. 조준점(밀도 0.5 면에 닿는 점)은 깎는 만큼 안쪽으로
            // 물러나므로 매 틱 조준점을 따라가면 구가 다 파이기 전에 중심이 앞으로 가 버려 굴이 고리보다 얇아졌다(곡괭이 80%, 드릴 74% — 실측).
            // 조준선이 그 중심 근처(반지름의 0.35배)를 계속 지나는 동안만 고정이고, 시선이 벗어나거나 구가 다 파이면 새 자리다.
            if (sessionActive && (anchorSpent || DistanceToRaySqr(sessionAnchor, cam.transform.position, cam.transform.forward) > Sqr(CarveRadius * 0.35f)))
                EndSession();

            float interval = 1f / Mathf.Max(1f, carveTickHz);
            carveClock += deltaTime;
            int ticks = 0;
            while (carveClock >= interval - 1e-5f && ticks < MaxTicksPerFrame)
            {
                CarveTick(sessionActive ? sessionAnchor : hit.Point, hit.Normal, interval);
                carveClock -= interval;
                ticks++;
                if (anchorSpent) break;   // 이 구는 다 팠다 — 남은 틱은 다음 프레임에 새로 겨눈 점에서 (조준점은 이미 안쪽으로 물러나 있다)
            }
            if (ticks == MaxTicksPerFrame) carveClock = 0f;   // 밀린 틱은 버린다 — 한 프레임에 몰아 깎지 않는다
        }

        static float Sqr(float v) => v * v;

        /// <summary>점 p 에서 광선(origin, 단위 dir)까지 거리의 제곱. 광선 뒤쪽이면 origin 까지 거리.</summary>
        static float DistanceToRaySqr(Vector3 p, Vector3 origin, Vector3 dir)
        {
            Vector3 v = p - origin;
            float t = Vector3.Dot(v, dir);
            return t <= 0f ? v.sqrMagnitude : (v - dir * t).sqrMagnitude;
        }

        /// <summary>조준선이 밀도 지형 앞에서 지상 구조물(<see cref="groundBlocker"/>)에 먼저 닿는가.</summary>
        bool BlockedByGround(Vector3 origin, Vector3 direction, float terrainDistance)
        {
            if (!groundBlockerResolved)
            {
                groundBlockerResolved = true;
                if (groundBlocker == null)
                {
                    var surface = FindFirstObjectByType<ProjectMine.World.SurfaceWorld>();
                    if (surface != null) groundBlocker = surface.EntranceRamp;
                }
            }

            if (groundBlocker == null || !groundBlocker.enabled) return false;
            return groundBlocker.Raycast(new Ray(origin, direction), out _, terrainDistance + 0.02f);
        }

        /// <summary>
        /// 조준점 재질로 깎을 수 있는지와 못 깎는 이유를 정한다. 보호 칸이면 도구와 상관없이 못 깎으므로 **가장 먼저** 본다
        /// (곡괭이를 사 와도 소용없는 자리인데 "곡괭이 필요" 를 띄우면 거짓 안내다).
        /// </summary>
        void EvaluateTarget(BlockType type, Vector3 point, Vector3 normal)
        {
            TargetDrop = ItemDatabase.DropOf(type);

            TargetProtected = Protection != null && IsAimProtected(point, normal);
            if (TargetProtected)
            {
                TargetBreakable = false;
                Blocker = MiningBlocker.Protected;
                return;
            }

            if (!hasPickaxe)
            {
                TargetBreakable = false;
                Blocker = MiningBlocker.NoPickaxe;
                return;
            }

            if (!BlockDatabase.CanBreak(type, pickaxeTier))
            {
                TargetBreakable = false;
                Blocker = BlockDatabase.RequiredTier(type) == BlockDatabase.Unbreakable
                    ? MiningBlocker.Unbreakable
                    : MiningBlocker.TierTooLow;
                return;
            }

            // 조준점이 광석이고 그 종류를 더 받을 자리가 없으면 깎지 않는다 (옛 규칙: 가득 차면 광석은 안 캐진다, 돌은 계속).
            if (Inventory != null && TargetDrop != ItemType.None && !Inventory.CanAccept(TargetDrop, 1))
            {
                TargetBreakable = false;
                Blocker = MiningBlocker.InventoryFull;
                return;
            }

            TargetBreakable = true;
            Blocker = MiningBlocker.None;
        }

        /// <summary>
        /// 조준점의 표본이 보호 칸인가. 조준점 재질을 정하는 것과 같은 표본(조준점에서 표면 안쪽으로 0.3 표본 간격 들어간 점 둘레 8개 중 가장 가까운
        /// 고체, <see cref="DensityField.MaterialNear"/> 와 같은 선택)을 쓴다 — "재질 관문" 과 "보호 관문" 이 같은 표본을 보도록.
        /// </summary>
        bool IsAimProtected(Vector3 point, Vector3 normal)
        {
            Vector3 inside = point - normal * (WorldSettings.SampleSize * 0.3f);
            if (!TerrainCarver.TryNearestSolidSample(world.Field, inside, out int i, out int j, out int k)) return false;
            return Protection.IsCellProtected(TerrainCarver.CellOfSample(i, j, k));
        }

        void CarveTick(Vector3 center, Vector3 normal, float dt)
        {
            oreCollector.PrepareLimits(Inventory, blocked, volumeCap);

            float baseWork = CarveSpeed * dt;
            float work = baseWork + carryWork;
            carryWork = 0f;
            carver.Carve(world, center, CarveRadius, work, pickaxeTier, blocked, volumeCap, LastCarve, Protection);
            CarveTickCount++;
            TotalCarvedVolume += LastCarve.RemovedVolume;

            // 이 구를 다 팠는가: 남은 깎을 질량이 처음의 0.1% 이하(밀도는 1/32768 단위라 그 이하는 반올림에 먹힌다)거나 아예 한 틱을 못 깎았다.
            float mass0 = sessionActive ? sessionMass0 : Mathf.Max(LastCarve.MassBefore, 1e-6f);
            bool exhausted = LastCarve.MassAfter <= Mathf.Max(mass0 * 1e-3f, 1e-4f);
            anchorSpent = exhausted || LastCarve.RemovedVolume <= SpentVolume;

            // 다 파서 남은 작업은 버리지 않고 다음 구의 첫 틱에 얹는다 — 구 하나 끝낼 때마다 반 틱씩 새면 드릴로 흙을 팔 때 속도가 몇 % 처진다
            // (속도 = 배율/경도 m³/초 규약, 20장). 인벤 상한(volumeCap)으로 깎이지 못한 몫은 일부러 버리는 것이라 여기 안 들어온다.
            if (exhausted && LastCarve.WorkSpent > 0f) carryWork = Mathf.Clamp(work - LastCarve.WorkSpent, 0f, baseWork);

            // 광석: 깎은 부피를 누적해 1m³ 마다 아이템 1개 (광석 1개 = 광석 재질 1m³, TerrainGenerator.OreVolumePerItem).
            if (LastCarve.RemovedVolume > 0f)
                oreCollector.Collect(Inventory, LastCarve.VolumeByMaterial);

            // 진행률: 이번 자리 파기를 시작할 때의 질량 대비 지금까지 줄어든 비율.
            if (!sessionActive)
            {
                sessionActive = true;
                sessionAnchor = center;
                sessionNormal = normal;
                sessionMass0 = Mathf.Max(LastCarve.MassBefore, 1e-6f);
            }
            Progress01 = Mathf.Clamp01(1f - LastCarve.MassAfter / sessionMass0);
        }

        /// <summary>이 광석 종류의 아이템이 되지 못한 부피 잔여 (0~1 아이템). 측정·테스트용. 회계는 <see cref="Ore"/> 가 든다.</summary>
        public float OreRemainder(BlockType ore) => oreCollector.Remainder(ore);

        void EndSession()
        {
            sessionActive = false;
            anchorSpent = false;
            Progress01 = 0f;
        }

        void ClearTarget()
        {
            wasMining = false;
            HasTarget = false;
            TargetDistance = float.PositiveInfinity;
            TargetPoint = default;
            TargetNormalF = default;
            TargetType = BlockType.Air;
            TargetProtected = false;
            TargetBreakable = false;
            Blocker = MiningBlocker.None;
            TargetDrop = ItemType.None;
            carveClock = 0f;
            carryWork = 0f;
            EndSession();
        }

        void HandleTierHotkeys()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            if (keyboard.digit1Key.wasPressedThisFrame) SetPickaxe(PickaxeTier.Wood);
            else if (keyboard.digit2Key.wasPressedThisFrame) SetPickaxe(PickaxeTier.Iron);
            else if (keyboard.digit3Key.wasPressedThisFrame) SetPickaxe(PickaxeTier.Steel);
        }

        void SetPickaxe(PickaxeTier tier)
        {
            pickaxe = tier;
            EndSession();
            Debug.Log($"[PlayerMiner] 곡괭이 = {tier} ({tier.SpeedMultiplier():0.#}x)");
        }
    }
}
