using ProjectMine.Items;
using ProjectMine.Player;
using ProjectMine.World;
using UnityEngine;

namespace ProjectMine.Voxel
{
    /// <summary>평탄화를 거부한 이유. 우선순위 순서다 (앞의 것이 있으면 뒤의 것은 안 본다). <see cref="TerrainFlattener.ReasonOf"/> 가 한국어 문구를 준다.</summary>
    public enum FlattenRefusal
    {
        None = 0,
        Protected,      // 설치물이 선 칸 / 그 지지 바닥이 다듬을 범위(바닥 한 칸 아래 ~ 비울 칸 끝)에 걸린다
        RampColumn,     // 입구 경사로 컬럼 — 바닥을 채우면 지형이 경사로 박스를 뚫는다
        StandingSpot,   // 플레이어 캡슐이 채울 자리와 겹친다
        VehicleInTheWay, // 설치된 차량의 충돌 캡슐이 채울 자리와 겹친다 — 몸 안에 고체가 생기면 차가 끼거나 껍질을 뚫고 떨어진다 (복구는 ATV 0.6m·트럭 1.0m 까지뿐)
        OutOfMap,      // 광산 발자국 밖(지상) · 맵 위쪽 · 맵 경계를 넘는 표본을 써야 한다
        Vein,           // 비우는 곳에 광맥이 있다
        Bottom,         // 비우는 곳에 맵 최하단 바닥 암반이 있다
        TierTooLow,     // 비우는 곳에 곡괭이 티어가 모자란 암반층이 있다 (<see cref="FlattenPlan.RefusalMaterial"/> 가 그 재질)
        NoPickaxe,      // 깎을 게 있는데 곡괭이가 없다 (채우기만 하면 곡괭이는 필요 없다)
        InventoryFull,  // 깎을 광석을 받을 자리가 모자라다 — 광석이 있는 칸은 통째로 거부한다
    }

    /// <summary>
    /// 서 있는 플레이어의 세운 캡슐 (발바닥 기준). 평탄화가 새로 채워 고체가 되는 자리와 겹치면 거부한다 — 몸 안에 고체가 생기면
    /// CharacterController 가 끼거나 뚫린다. <see cref="Present"/> 가 false 면 검사하지 않는다.
    /// </summary>
    public struct PlayerCapsule
    {
        public bool Present;
        public Vector3 Foot;
        public float Radius;
        public float Height;

        public static PlayerCapsule At(Vector3 foot, float radius, float height) =>
            new PlayerCapsule { Present = true, Foot = foot, Radius = radius, Height = height };

        /// <summary>CharacterController 의 현재 캡슐 (월드 좌표, 스케일 1 가정 — 플레이어 루트가 그렇다).</summary>
        public static PlayerCapsule Of(CharacterController controller)
        {
            if (controller == null) return default;
            Vector3 center = controller.transform.TransformPoint(controller.center);
            return At(center - Vector3.up * (controller.height * 0.5f), controller.radius, controller.height);
        }
    }

    /// <summary>평탄화 한 번이 읽는 바깥 상태. 구조체라 매 프레임 만들어도 할당이 없다.</summary>
    public struct FlattenContext
    {
        /// <summary>장착한 곡괭이 티어 (깎는 표본의 재질이 이 티어로 깎이는가). <see cref="HasPickaxe"/> 가 false 면 나무로 본다.</summary>
        public PickaxeTier Tier;

        public bool HasPickaxe;

        /// <summary>작업량을 초로 바꿀 때 쓰는 도구 속도 배율 (굴착의 <c>CarveSpeed</c>). 0 이하면 티어 배율을 쓴다.</summary>
        public float WorkSpeed;

        /// <summary>깎은 광석이 들어갈 인벤. null 이면 광석 자리 제한이 없다 (미너 단독 테스트와 같다).</summary>
        public Inventory Inventory;

        /// <summary>광석 회계 — 굴착과 같은 인스턴스(<see cref="PlayerMiner.Ore"/>)여야 소수 몫이 안 쪼개진다. null 이면 광석을 회계하지 않는다.</summary>
        public OreCollector Ore;

        public IProtectionSource Protection;
        public PlayerCapsule Player;

        /// <summary>
        /// 설치된 차량들의 충돌 캡슐 (<c>VehicleYard.Capsules</c> — 반지름 r+skin, 발 skin 아래부터 유효 높이). 새로 고체가 되는 자리가 이 캡슐과 겹치면
        /// <see cref="FlattenRefusal.VehicleInTheWay"/> 로 거부한다. null 이거나 비면 검사하지 않는다 (차량이 없는 리그). 호출자가 재사용하는 목록이라 할당이 없다.
        /// </summary>
        public System.Collections.Generic.List<PlayerCapsule> Vehicles;

        /// <summary>플레이어 미너에서 곡괭이·인벤·광석 회계·보호를 그대로 가져온 컨텍스트.</summary>
        public static FlattenContext Of(PlayerMiner miner, CharacterController player = null) => new FlattenContext
        {
            Tier = miner.pickaxe,
            HasPickaxe = miner.HasPickaxe,
            WorkSpeed = miner.CarveSpeed,
            Inventory = miner.Inventory,
            Ore = miner.Ore,
            Protection = miner.Protection,
            Player = PlayerCapsule.Of(player),
        };
    }

    /// <summary>바뀌는 표본 하나 (밀도·재질 전후).</summary>
    public struct FlattenChange
    {
        public int I, J, K;
        public int Index;
        public ushort OldDensity, NewDensity;
        public byte OldMaterial, NewMaterial;
    }

    /// <summary>
    /// 한 칸 평탄화 **계획 + 결과**. 안내·고스트·실행이 같은 계획(<see cref="TerrainFlattener.Plan"/>)을 쓴다 — 고스트가 초록인데 거부되는 일이 없게.
    /// 재사용 객체다 (매 프레임 2~3번 계산되므로 할당이 없어야 한다). 거부된 계획은 변경이 0 이다 (원자성).
    /// </summary>
    public sealed class FlattenPlan
    {
        /// <summary>칸 하나가 바꾸는 표본 최대 개수 = 발자국 열 4 x (바닥 2층 + 칸 아래층 1 + 위 비움 층 (2칸 x 2 - 1)).</summary>
        public const int MaxChanges = 4 * (3 + TerrainFlattener.FlattenClearHeight * WorldSettings.SamplesPerMeter - 1);

        public Vector3Int Cell;

        /// <summary>계획을 세울 때의 <see cref="VoxelWorld.Revision"/>. 적용 전에 지형이 바뀌었으면 다시 계획한다.</summary>
        public int Revision;

        public FlattenRefusal Refusal;

        /// <summary>거부 사유가 특정 재질 때문일 때 그 재질 (광맥 · 티어 모자란 암반 · 못 받는 광석).</summary>
        public BlockType RefusalMaterial;

        public bool Ok => Refusal == FlattenRefusal.None;

        /// <summary>다듬을 필요가 없다 — 바뀌는 표본이 0 (이미 설치할 수 있는 모양). 편집도 재메쉬도 없다.</summary>
        public bool AlreadyFlat => Ok && ChangeCount == 0;

        /// <summary>거부 사유 한국어 문구. 거부가 아니면 null.</summary>
        public string Reason => Ok ? null : TerrainFlattener.ReasonOf(Refusal, RefusalMaterial);

        // ── 바뀌는 표본 ──

        public readonly FlattenChange[] Changes = new FlattenChange[MaxChanges];
        public int ChangeCount;

        /// <summary>밀도가 줄어드는(깎이는) 표본 수 / 늘어나는 표본 수 / 재질 바이트가 바뀌는 표본 수 (세이브 재질 변화분의 대상).</summary>
        public int CarvedSamples, FilledSamples, MaterialChangeCount;

        /// <summary>공기였던 표본이 고체가 되는 수 (서 있는 자리 검사의 대상).</summary>
        public int SolidGainSamples;

        /// <summary>
        /// 머리 위 칸(c+1)의 일부를 못 비웠다 — 그 표본의 재질이 못 다듬는 것(다른 광맥 · 바닥 암반 · 티어 모자란 암반)이라 그대로 두었다.
        /// 칸 자체(c)는 설치 가능하게 다듬어진다. 위 칸은 서 있을 머리 공간·경사 레일의 위 칸일 뿐이라 이것 때문에 칸 전체를 거부하지 않는다
        /// (거부하면 "위 광맥이 막고 있는" 추출기 자리가 영영 평탄화가 안 된다).
        /// </summary>
        public bool HeadroomLimited;

        // ── 질량 회계 (밀도 변화 x 표본 부피, m³) ──

        public float RemovedVolume;
        public float FilledVolume;

        /// <summary>재질별로 깎인 부피. 인덱스 = (int)BlockType. 광석이면 <see cref="OreCollector"/> 가 이걸로 아이템을 센다.</summary>
        public readonly float[] RemovedByMaterial = new float[256];

        /// <summary>
        /// 채움으로 모암 재질에 덮여 사라지는 광석 재질 표본의 옛 질량 (m³). 광석이 공기 표본에 남은 채 다시 고체가 되면 광석이 복제되므로
        /// 재질을 덮어쓰는데, 그 표본에 남아 있던 광석 밀도는 아이템으로 안 쳐 준다 (깎은 게 아니라 덮은 것).
        /// </summary>
        public float OreOverwrittenVolume;

        /// <summary>작업량 = Σ(깎인 부피 x 경도) — 굴착 규약의 "경도 초" 단위. 나무 곡괭이(배율 1)로 이만큼 초가 걸린다.</summary>
        public float Work;

        /// <summary><see cref="TerrainFlattener.SecondsPerWork"/> 가 0 이 아니면 한 칸에 머물러야 하는 초. 0 이면 즉시.</summary>
        public float RequiredSeconds;

        /// <summary>지금 적용하면 광석 아이템이 몇 개 나오는가 (안내용 예측).</summary>
        public int PredictedOreItems;

        // ── 적용 결과 ──

        /// <summary>마지막 Apply 가 지형을 실제로 바꿨는가.</summary>
        public bool Applied;

        /// <summary>마지막 Apply 로 인벤에 들어간 광석 총 개수 / 광석 재질별 개수 (인덱스 = (int)BlockType).</summary>
        public int OreItemsGained;
        public readonly int[] OreItemsByMaterial = new int[256];

        /// <summary>계획 도중 맵 밖 표본을 목표값으로 써야 하는 경우가 있었는가 (그러면 OutOfMap 으로 거부).</summary>
        internal bool OutOfRangeWrite;

        internal void Begin(Vector3Int cell, int revision)
        {
            Cell = cell;
            Revision = revision;
            Refusal = FlattenRefusal.None;
            RefusalMaterial = BlockType.Air;
            ClearChanges();
            Applied = false;
            OreItemsGained = 0;
            System.Array.Clear(OreItemsByMaterial, 0, OreItemsByMaterial.Length);
        }

        internal void ClearChanges()
        {
            ChangeCount = 0;
            CarvedSamples = FilledSamples = MaterialChangeCount = SolidGainSamples = 0;
            RemovedVolume = FilledVolume = OreOverwrittenVolume = Work = RequiredSeconds = 0f;
            PredictedOreItems = 0;
            OutOfRangeWrite = false;
            HeadroomLimited = false;
            System.Array.Clear(RemovedByMaterial, 0, RemovedByMaterial.Length);
        }

        internal FlattenPlan Refuse(FlattenRefusal refusal, BlockType material = BlockType.Air)
        {
            ClearChanges();   // 거부된 계획은 아무것도 안 바꾼다
            Refusal = refusal;
            RefusalMaterial = material;
            return this;
        }
    }

    /// <summary>
    /// "한 칸에 머물러야 적용" 스위치(<see cref="TerrainFlattener.SecondsPerWork"/> != 0)용 시간 누적기. 기본(0)에서는 <see cref="Advance"/> 가 곧바로 true 다.
    /// 칸이 바뀌면 처음부터 센다. 호출한 쪽(입력 층)이 프레임마다 현재 조준 칸의 계획으로 <see cref="Advance"/> 를 부른다.
    /// </summary>
    public sealed class FlattenDwell
    {
        Vector3Int cell;
        bool active;
        float elapsed;

        public float Elapsed => elapsed;

        public void Reset()
        {
            active = false;
            elapsed = 0f;
        }

        /// <summary>이 계획의 칸에 <paramref name="deltaTime"/> 만큼 더 머물렀다. 적용해도 되면 true (그리고 처음부터 센다).</summary>
        public bool Advance(FlattenPlan plan, float deltaTime)
        {
            if (!plan.Ok || plan.AlreadyFlat) { Reset(); return false; }
            if (plan.RequiredSeconds <= 0f) return true;

            if (!active || cell != plan.Cell)
            {
                active = true;
                cell = plan.Cell;
                elapsed = 0f;
            }
            elapsed += deltaTime;
            if (elapsed < plan.RequiredSeconds) return false;
            Reset();
            return true;
        }
    }

    /// <summary>
    /// **평탄화 코어** (B-2) — 조준한 1m 칸을 "설치할 수 있는 상태"로 만든다. 그 칸의 바닥은 평평한 고체로 채우고, 그 칸과 위 한 칸(2m)은 비운다.
    /// 지지 판정(<see cref="PlacementGround.Evaluate"/>)이 곧 이 결과의 정의다: 평탄화한 칸은 늘 <c>Ok</c> 다.
    ///
    /// 칸의 발자국 표본 열 2x2 마다 위에서 아래로 (<see cref="PlacementGround"/> 주석 그림 참고):
    /// <code>
    ///   위 칸 L1, L0   → 0 (비움)               ┐ FlattenClearHeight(2)칸 = 칸 + 위 한 칸
    ///   칸 L1          → 0 (비움)               ┘
    ///   칸 L0 (y+0.25) → Full - B0   (등치면이 정확히 칸 바닥 y 에 놓이는 값: B0=0.75→0.25, 1.0→0)
    ///   ───────── 칸 바닥 평면 y ─────────
    ///   B0 (y-0.25)    → 0.5 이하면 0.75 로 채움, 이미 고체면 그대로 (못 바꾸는 단단한 바닥 위에서도 평면이 선다)
    ///   B1 (y-0.75)    → 고체가 아니면 Full 로 채움, 이미 고체면 그대로
    /// </code>
    /// 채움 재질은 **그 표본 층 깊이의 모암**(<see cref="WorldSettings.BlockAtDepth"/>)이다 — 공기 표본에 광석 재질이 남아 있다가 채움으로 되살아나면 광석이 복제된다.
    /// 밀도가 오르는 모든 공기 표본의 재질을 덮어쓴다 (그 재질 변화는 세이브 재질 변화분의 대상이다). 채우는 재료는 무료다.
    ///
    /// **원자적이다**: 한 칸은 통째로 되거나 아무것도 안 된다. 거부 우선순위는 <see cref="FlattenRefusal"/> 순서다. 광석(깎인 광석 재질 부피 1m³ = 아이템 1개)은
    /// 굴착과 같은 회계(<see cref="OreCollector"/>)로 받고, 자리가 모자라면 칸 전체를 거부한다 (굴착의 "그 재질만 안 깎음"과 다르다).
    ///
    /// **즉시 적용**이다 (<see cref="SecondsPerWork"/> 기본 0). 알려진 우회: 한 칸이 최대 16표본(≈2m³)을 한 번에 깎아 곡괭이 속도 규약(배율/경도 m³/초) 밖에서
    /// 광석을 더 빨리 얻을 수 있다 — 밸런스는 나중이라는 지시에 따라 스위치만 만들어 뒀다.
    /// </summary>
    public static class TerrainFlattener
    {
        /// <summary>비우는 칸 수 (그 칸 + 위 칸). 서기 캡슐 1.78m · 몸통 1.35m 를 덮고 경사 레일의 "칸 위가 비어야 한다" 를 만족한다.</summary>
        public const int FlattenClearHeight = 2;

        /// <summary>
        /// 0 이면 즉시 적용. 0 이 아니면 작업량 W=Σ(깎인 부피 x 경도)를 도구 속도 배율로 나눈 초(x 이 값)만큼 한 칸에 머물러야 적용한다
        /// (<see cref="FlattenPlan.RequiredSeconds"/> · <see cref="FlattenDwell"/>). 1 이면 굴착과 같은 속도 규약이다. 켜는 스위치만 만들어 둔 값이라 기본은 0.
        /// </summary>
        public static float SecondsPerWork = 0f;

        /// <summary>새로 채워지는 고체 윗면 쪽의 허용 틈 (m) — 플레이어 발바닥이 새 바닥 평면에 정확히 닿아 있어도 겹침으로 안 본다.</summary>
        public const float StandingTopSlack = 0.05f;

        const int Full = DensityScale.Full;
        const int Iso = DensityScale.Iso;

        /// <summary>B0 를 채울 때의 밀도 (0.75) — 아래 L0 = Full - 0.75 = 0.25 로 등치면이 칸 바닥에 놓인다.</summary>
        const int FilledB0 = Full * 3 / 4;

        // ── 문구 (MiningBlockerText 관례: 키·이름 없이 거부 사유만) ──

        public const string ProtectedReason = "설치물이 있는 칸은 다듬을 수 없다";
        public const string RampColumnReason = "입구 경사로는 다듬을 수 없다";
        public const string StandingSpotReason = "서 있는 자리는 다듬을 수 없다";
        public const string VehicleInTheWayReason = "차가 있어서 다듬을 수 없다";
        public const string OutOfMapReason = "맵 밖은 다듬을 수 없다";
        public const string VeinReason = "광맥은 다듬을 수 없다";
        public const string BottomReason = "더 깊이 팔 수 없다";
        public const string InventoryFullReason = "인벤토리가 가득 차 광석이 있는 칸은 다듬을 수 없다";

        static readonly string[] tierReasonCache = new string[256];

        public static string ReasonOf(FlattenRefusal refusal, BlockType material = BlockType.Air)
        {
            switch (refusal)
            {
                case FlattenRefusal.Protected: return ProtectedReason;
                case FlattenRefusal.RampColumn: return RampColumnReason;
                case FlattenRefusal.StandingSpot: return StandingSpotReason;
                case FlattenRefusal.VehicleInTheWay: return VehicleInTheWayReason;
                case FlattenRefusal.OutOfMap: return OutOfMapReason;
                case FlattenRefusal.Vein: return VeinReason;
                case FlattenRefusal.Bottom: return BottomReason;
                case FlattenRefusal.NoPickaxe: return MiningBlockerText.Of(MiningBlocker.NoPickaxe, material);
                case FlattenRefusal.InventoryFull: return InventoryFullReason;
                case FlattenRefusal.TierTooLow:
                    // "철 곡괭이 필요" — 굴착과 같은 문장을 재질별로 한 번만 만든다 (계획이 프레임마다 도니 문자열 할당을 피한다).
                    return tierReasonCache[(int)material] ??= MiningBlockerText.Of(MiningBlocker.TierTooLow, material);
                default: return null;
            }
        }

        // ── 계획 ──

        /// <summary>
        /// <paramref name="cell"/> 을 평탄화하면 어떻게 되는지 계획한다 (지형은 안 건드린다). <paramref name="plan"/> 을 주면 재사용한다 (할당 없음).
        /// 안내·고스트·실행이 전부 이 함수를 쓴다.
        /// </summary>
        public static FlattenPlan Plan(VoxelWorld world, Vector3Int cell, in FlattenContext ctx, FlattenPlan plan = null)
        {
            plan ??= new FlattenPlan();
            plan.Begin(cell, world.Revision);
            DensityField field = world.Field;

            // 1. 설치물 / 보호 칸: 채우는 칸 (c-1) · 바닥을 고치는 칸 (c) · 비우는 칸 (c+1). 위 칸의 설치물은 지지 칸 (c+1) 이 걸려 있으면 거기서 걸린다.
            if (ctx.Protection != null)
            {
                for (int h = -1; h < FlattenClearHeight; h++)
                    if (ctx.Protection.IsCellProtected(new Vector3Int(cell.x, cell.y + h, cell.z)))
                        return plan.Refuse(FlattenRefusal.Protected);
            }

            // 2. 입구 경사로 컬럼 — 바닥을 채우면 지형이 경사로 박스(RampClearance 0.9m 아래)를 뚫어 표면 추종 레일 주행이 막힌다.
            for (int h = -1; h < FlattenClearHeight; h++)
                if (RailNetwork.IsSurfaceRampZone(new Vector3Int(cell.x, cell.y + h, cell.z)))
                    return plan.Refuse(FlattenRefusal.RampColumn);

            // 이하 사유 판단이 바뀌는 표본 목록에 의존하므로 목표값을 먼저 전부 계산한다.
            PickaxeTier tier = ctx.HasPickaxe ? ctx.Tier : PickaxeTier.Wood;
            bool inMap = PlacementGround.InMine(cell) && cell.y >= WorldSettings.MinY && cell.y <= WorldSettings.MaxYExclusive;
            if (inMap) BuildChanges(field, cell, plan, tier);

            // 3. 서 있는 자리: 새로 고체가 되는 표본이 서 있는 캡슐과 겹치면 안 된다. 이미 평평한 칸 위에 서 있는 건 늘 괜찮다 (고체가 새로 안 생긴다).
            if (ctx.Player.Present && plan.SolidGainSamples > 0 && OverlapsSolidGain(ctx.Player, plan))
                return plan.Refuse(FlattenRefusal.StandingSpot);

            // 3b. 차량: 같은 검사를 설치된 차량 캡슐마다. 차는 서 있는 플레이어와 달리 굴러 나올 수 없으니(CC 겹침 복구는 0.6~1.0m 까지뿐, E5) 거부가 유일한 안전장치다.
            if (ctx.Vehicles != null && plan.SolidGainSamples > 0)
            {
                for (int v = 0; v < ctx.Vehicles.Count; v++)
                {
                    var capsule = ctx.Vehicles[v];
                    if (capsule.Present && OverlapsSolidGain(capsule, plan)) return plan.Refuse(FlattenRefusal.VehicleInTheWay);
                }
            }

            // 4. 맵 경계: 발자국이 광산 밖이거나 맵 높이 밖이거나, 맵 밖 표본을 지금 값과 다르게 써야 한다.
            if (!inMap || plan.OutOfRangeWrite)
                return plan.Refuse(FlattenRefusal.OutOfMap);

            // 5. 못 다듬는 재질: 밀도가 **깎이거나** 이미 고체인 표본이 바뀌는 곳의 재질만 본다 (채워지는 공기 표본의 옛 재질은 상관없다).
            //    광맥·바닥 암반은 어떤 곡괭이로도 안 되므로 티어 부족보다 앞이다. 티어 부족은 가장 높은 요구 티어를 알려 준다.
            //    (머리 위 칸 c+1 의 못 다듬는 표본은 BuildChanges 가 이미 계획에서 뺐다 — HeadroomLimited.)
            bool vein = false, bottom = false;
            BlockType veinMat = BlockType.Air, tierMat = BlockType.Air;
            int tierRequired = -1;
            for (int c = 0; c < plan.ChangeCount; c++)
            {
                ref readonly FlattenChange change = ref plan.Changes[c];
                if (change.NewDensity >= change.OldDensity && change.OldDensity < Iso) continue;

                var mat = (BlockType)change.OldMaterial;
                if (mat == BlockType.Air) continue;   // 재질 없는 표본 — 막을 이유가 없다
                int required = BlockDatabase.RequiredTier(mat);
                if (required == BlockDatabase.Unbreakable)
                {
                    if (VeinDistribution.IsVein(mat)) { vein = true; veinMat = mat; }
                    else bottom = true;
                }
                else if (!BlockDatabase.CanBreak(mat, tier) && required > tierRequired)
                {
                    tierRequired = required;
                    tierMat = mat;
                }
            }
            if (vein) return plan.Refuse(FlattenRefusal.Vein, veinMat);
            if (bottom) return plan.Refuse(FlattenRefusal.Bottom, BlockType.BedrockBottom);
            if (tierRequired >= 0) return plan.Refuse(FlattenRefusal.TierTooLow, tierMat);

            // 6. 곡괭이 없음: 깎을 게 있을 때만 (채우기만 하는 칸은 맨손으로도 된다).
            if (plan.CarvedSamples > 0 && !ctx.HasPickaxe)
                return plan.Refuse(FlattenRefusal.NoPickaxe);

            // 7. 인벤 가득: 깎을 광석을 받을 자리가 모자라면 칸 전체 거부.
            if (ctx.Ore != null && ctx.Inventory != null && !ctx.Ore.Fits(ctx.Inventory, plan.RemovedByMaterial, out BlockType blockingOre))
                return plan.Refuse(FlattenRefusal.InventoryFull, blockingOre);

            // 8. 요약: 작업량 · (스위치가 켜졌으면) 머물 시간 · 광석 예측.
            float work = 0f;
            for (int c = 0; c < plan.ChangeCount; c++)
            {
                ref readonly FlattenChange change = ref plan.Changes[c];
                if (change.NewDensity >= change.OldDensity || change.OldMaterial == (byte)BlockType.Air) continue;
                float volume = (change.OldDensity - change.NewDensity) * DensityScale.Inverse * WorldSettings.SampleVolume;
                work += volume * BlockDatabase.Hardness((BlockType)change.OldMaterial, TerrainGenerator.DepthOfLayer(change.J));
            }
            plan.Work = work;

            float speed = ctx.WorkSpeed > 0f ? ctx.WorkSpeed : tier.SpeedMultiplier();
            plan.RequiredSeconds = SecondsPerWork > 0f ? SecondsPerWork * work / speed : 0f;
            plan.PredictedOreItems = ctx.Ore != null ? ctx.Ore.PredictItems(plan.RemovedByMaterial) : 0;
            return plan;
        }

        /// <summary>발자국 열 4개의 목표 밀도를 계산해 바뀌는 표본만 계획에 올린다 (맵 안 칸 전용).</summary>
        static void BuildChanges(DensityField field, Vector3Int cell, FlattenPlan plan, PickaxeTier tier)
        {
            PlacementGround.Base(cell, out int i0, out int j0, out int k0);
            int n = WorldSettings.SamplesPerMeter;

            for (int dk = 0; dk < n; dk++)
            for (int di = 0; di < n; di++)
            {
                int i = i0 + di, k = k0 + dk;
                int b1 = field.DensityAt(i, j0 - 2, k);
                int b0 = field.DensityAt(i, j0 - 1, k);

                // B0 가 정확히 Iso 이면 "고체" 지만 L0 = Full - B0 = Iso 도 고체가 되어 칸이 막힌다 — Iso 이하는 전부 채운다.
                int newB1 = b1 < Iso ? Full : b1;
                int newB0 = b0 <= Iso ? FilledB0 : b0;
                int newL0 = Mathf.Max(0, Full - newB0);

                // 광산 윗면 칸(y=0): 칸 안 아래층(L0)이 맵 위쪽 하늘이라 쓸 수 없고 값이 고정이다(지표 평면의 연장, 0.25). 그 값이 이 열의 칸 바닥을 정한다 —
                // B0 = Full - L0(0.75) 로 맞춰야 등치면이 정확히 y=0 이다. 곡괭이가 윗면을 긁어 B0 가 파이거나 솟은 열을 이렇게 되돌린다
                // (안 그러면 PlacementGround 는 "평탄화 도구로 다듬을 수 있다" 고 하는데 도구가 "맵 밖" 이라며 거부하는 거짓 안내가 된다).
                if (!DensityField.InRange(i, j0, k))
                {
                    int outsideL0 = field.DensityAt(i, j0, k);
                    newB0 = Full - outsideL0;
                    newL0 = outsideL0;
                }

                Propose(field, plan, i, j0 - 2, k, newB1, true);
                Propose(field, plan, i, j0 - 1, k, newB0, true);
                Propose(field, plan, i, j0, k, newL0, true);
                for (int h = 1; h < FlattenClearHeight * n; h++)
                {
                    // 머리 위 칸(c+1)은 "할 수 있는 만큼" 비운다: 못 다듬는 재질(다른 광맥·바닥 암반·티어 모자란 암반)의 표본은 건드리지 않고 넘어간다.
                    // 칸 자체(c)는 그대로 엄격하다 — 거기서 못 다듬는 재질이 바뀌면 아래 5단계가 거부한다.
                    if (h >= n && !CanClearHeadroom(field, i, j0 + h, k, tier)) { plan.HeadroomLimited = true; continue; }
                    Propose(field, plan, i, j0 + h, k, 0, false);
                }
            }
        }

        /// <summary>머리 위 표본을 비워도 되는가 — 이미 공기(밀도 0)이거나, 재질이 이 티어로 깎을 수 있는 것이다.</summary>
        static bool CanClearHeadroom(DensityField field, int i, int j, int k, PickaxeTier tier)
        {
            if (!DensityField.InRange(i, j, k)) return true;   // 맵 위 하늘 — Propose 가 알아서 건너뛴다
            int index = DensityField.Index(i, j, k);
            if (field.Density[index] == 0) return true;
            var mat = (BlockType)field.Material[index];
            if (mat == BlockType.Air) return true;
            return BlockDatabase.CanBreak(mat, tier);
        }

        /// <summary>
        /// 표본 (i,j,k) 의 목표 밀도를 올린다. 지금 값과 같으면 없던 일. 맵 밖 표본은 쓸 수 없다 — 쓸 수 없는데 값이 달라야 하면 계획이 OutOfMap 으로 거부된다.
        /// 단 **비우기만 하는 층**(<paramref name="exact"/> 가 false)은 맵 밖 표본이 이미 공기(밀도 &lt; Iso)면 건드릴 필요가 없다: 지표 칸(y=-1)의 위 칸은 맵 위쪽 하늘이다.
        /// </summary>
        static void Propose(DensityField field, FlattenPlan plan, int i, int j, int k, int target, bool exact)
        {
            int old = field.DensityAt(i, j, k);
            if (target == old) return;
            if (!DensityField.InRange(i, j, k))
            {
                if (exact || old >= Iso) plan.OutOfRangeWrite = true;
                return;
            }

            int index = DensityField.Index(i, j, k);
            byte oldMat = field.Material[index];
            byte newMat = oldMat;

            // 공기였던 표본의 밀도가 오르면 (고체가 되든 칸 바닥 밀도 0.25 처럼 공기로 남든) 재질을 그 층 깊이의 모암으로 — 남은 광석 재질이 되살아나지 않게.
            if (target > old && old < Iso)
                newMat = (byte)WorldSettings.BlockAtDepth(TerrainGenerator.DepthOfLayer(j));

            ref FlattenChange change = ref plan.Changes[plan.ChangeCount++];
            change.I = i; change.J = j; change.K = k;
            change.Index = index;
            change.OldDensity = (ushort)old;
            change.NewDensity = (ushort)target;
            change.OldMaterial = oldMat;
            change.NewMaterial = newMat;

            float volume = Mathf.Abs(target - old) * DensityScale.Inverse * WorldSettings.SampleVolume;
            if (target < old)
            {
                plan.CarvedSamples++;
                plan.RemovedVolume += volume;
                plan.RemovedByMaterial[oldMat] += volume;
            }
            else
            {
                plan.FilledSamples++;
                plan.FilledVolume += volume;
                if (old < Iso && target >= Iso) plan.SolidGainSamples++;
            }

            if (newMat != oldMat)
            {
                plan.MaterialChangeCount++;
                if (BlockDatabase.IsOre((BlockType)oldMat))
                    plan.OreOverwrittenVolume += old * DensityScale.Inverse * WorldSettings.SampleVolume;
            }
        }

        /// <summary>새로 고체가 되는 표본의 상자(표본 하나의 부피)가 세운 캡슐과 겹치는가. 윗면은 <see cref="StandingTopSlack"/> 만큼 깎아 본다.</summary>
        static bool OverlapsSolidGain(in PlayerCapsule capsule, FlattenPlan plan)
        {
            float segLow = capsule.Foot.y + capsule.Radius;
            float segHigh = Mathf.Max(segLow, capsule.Foot.y + capsule.Height - capsule.Radius);
            float r2 = capsule.Radius * capsule.Radius;

            for (int c = 0; c < plan.ChangeCount; c++)
            {
                ref readonly FlattenChange change = ref plan.Changes[c];
                if (!(change.NewDensity >= Iso && change.OldDensity < Iso)) continue;

                float x0 = change.I * WorldSettings.SampleSize, x1 = x0 + WorldSettings.SampleSize;
                float z0 = change.K * WorldSettings.SampleSize, z1 = z0 + WorldSettings.SampleSize;
                float y0 = WorldSettings.MinY + change.J * WorldSettings.SampleSize;
                float y1 = y0 + WorldSettings.SampleSize - StandingTopSlack;

                // 세운 캡슐 = 세로 선분 + 반지름. 선분과 상자 사이의 거리를 축마다 나눠 잰다.
                float dx = Mathf.Max(0f, Mathf.Max(x0 - capsule.Foot.x, capsule.Foot.x - x1));
                float dz = Mathf.Max(0f, Mathf.Max(z0 - capsule.Foot.z, capsule.Foot.z - z1));
                float dy = Mathf.Max(0f, Mathf.Max(y0 - segHigh, segLow - y1));
                if (dx * dx + dy * dy + dz * dz < r2) return true;
            }
            return false;
        }

        // ── 적용 ──

        /// <summary>
        /// 계획을 지형에 쓴다 (밀도·재질·더티 표시·광석). 반환은 **지형이 실제로 바뀌었는가** (거부이거나 이미 평평하면 false — 편집도 재메쉬도 없다).
        /// 계획을 세운 뒤 지형이 바뀌었으면(<see cref="VoxelWorld.Revision"/>) 먼저 다시 계획한다 — 낡은 계획으로 쓰지 않는다.
        /// </summary>
        public static bool Apply(VoxelWorld world, FlattenPlan plan, in FlattenContext ctx)
        {
            if (plan.Revision != world.Revision) Plan(world, plan.Cell, ctx, plan);

            plan.Applied = false;
            plan.OreItemsGained = 0;
            System.Array.Clear(plan.OreItemsByMaterial, 0, plan.OreItemsByMaterial.Length);
            if (!plan.Ok || plan.ChangeCount == 0) return false;

            DensityField field = world.Field;
            int i0 = int.MaxValue, j0 = int.MaxValue, k0 = int.MaxValue;
            int i1 = int.MinValue, j1 = int.MinValue, k1 = int.MinValue;
            for (int c = 0; c < plan.ChangeCount; c++)
            {
                ref readonly FlattenChange change = ref plan.Changes[c];
                field.Density[change.Index] = change.NewDensity;
                field.Material[change.Index] = change.NewMaterial;
                if (change.I < i0) i0 = change.I; if (change.I > i1) i1 = change.I;
                if (change.J < j0) j0 = change.J; if (change.J > j1) j1 = change.J;
                if (change.K < k0) k0 = change.K; if (change.K > k1) k1 = change.K;
            }
            world.MarkDirtyRange(i0, j0, k0, i1, j1, k1);

            if (ctx.Ore != null)
                plan.OreItemsGained = ctx.Ore.Collect(ctx.Inventory, plan.RemovedByMaterial, plan.OreItemsByMaterial);

            plan.Applied = true;
            return true;
        }

        /// <summary>
        /// 계획하고, 허용이며 머물 시간이 없으면(<see cref="SecondsPerWork"/> == 0) 곧바로 적용한다. 머물러야 하는 설정이면 적용하지 않고 계획만 돌려준다
        /// (<see cref="FlattenDwell"/> 로 시간을 채운 뒤 <see cref="Apply"/> 를 부른다).
        /// </summary>
        public static FlattenPlan TryFlatten(VoxelWorld world, Vector3Int cell, in FlattenContext ctx, FlattenPlan plan = null)
        {
            plan = Plan(world, cell, ctx, plan);
            if (plan.Ok && plan.RequiredSeconds <= 0f) Apply(world, plan, ctx);
            return plan;
        }
    }
}
