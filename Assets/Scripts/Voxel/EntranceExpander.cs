using System;
using System.Collections.Generic;
using ProjectMine.Items;
using ProjectMine.World;
using UnityEngine;

namespace ProjectMine.Voxel
{
    /// <summary>입구 확장을 거부한 이유. 우선순위 순서다 (앞의 것이 있으면 뒤의 것은 안 본다). <see cref="EntrancePlan.Reason"/> 이 한국어 문구를 준다.</summary>
    public enum EntranceRefusal
    {
        None = 0,
        InvalidStage,          // 2~3 단계가 아니다 (1 은 처음부터 갖고 있다)
        AlreadyBuilt,          // 이미 그 단계 이상이다 ("보유 중")
        PreviousStageMissing,  // 앞 단계를 아직 안 샀다 (다음 단계만 살 수 있다)
        Installed,             // 깎이는 표본이 속한 칸(또는 그 칸이 지지 칸인 위 칸)에 설치물이 있다 — 이름·칸 좌표가 사유에 들어간다
        Vein,                  // 깎이는 표본 중에 광맥 재질이 있다 (광맥은 안 깎인다)
        Vehicle,               // 차량이 깎이는 자리와 겹친다 (차량 단계가 훅을 채운다)
        InventoryFull,         // 깎이는 광석을 받을 자리가 인벤에 모자라다
    }

    /// <summary>입구 확장 한 번이 읽는 바깥 상태. 구조체라 매번 만들어도 할당이 없다 (델리게이트는 한 번 만들어 두고 재사용).</summary>
    public struct EntranceContext
    {
        /// <summary>깎은 광석이 들어갈 인벤. null 이면 광석 자리 제한이 없다 (받아 줄 곳이 없으니 광석 지급도 없다).</summary>
        public Inventory Inventory;

        /// <summary>광석 회계 — 굴착·평탄화와 같은 인스턴스(<c>PlayerMiner.Ore</c>)여야 소수 몫이 안 쪼개진다. null 이면 광석을 회계하지 않는다.</summary>
        public OreCollector Ore;

        /// <summary>설치물이 선 칸과 그 지지 칸 (MachineYard). null 이면 보호 검사를 안 한다.</summary>
        public IProtectionSource Protection;

        /// <summary>
        /// 이 1m 칸을 차지한 설치물 이름 (MachineYard.BlockingInstallName — 컨베이어·입구 경사로 표면 추종 레일까지 센다). 없으면 null.
        /// <see cref="Protection"/> 은 사유에 이름을 못 싣고 표면 추종 레일을 일부러 빼므로 이름 질의를 따로 받는다. null 이면 이름 검사를 안 한다.
        /// </summary>
        public Func<Vector3Int, string> InstallNameAt;

        /// <summary>
        /// 차량 겹침 훅 — 월드 좌표 상자와 겹치는 차량의 이름을 돌려준다 (없으면 null). null 훅이면 차량 검사를 안 한다 (차량이 없는 리그).
        /// 3단계(차량)가 VehicleYard 로 채운다. 상자는 지형 콜라이더가 다시 만들어지는 영역(깎이는 표본 ±1 표본)이다.
        /// </summary>
        public Func<Bounds, string> VehicleAt;
    }

    /// <summary>
    /// 입구 확장 **계획 + 결과**. 거부된 계획은 변경이 0 이다 (원자성). 재사용 객체다 (<see cref="EntranceExpander.Plan"/> 에 넘기면 다시 쓴다).
    /// </summary>
    public sealed class EntrancePlan
    {
        /// <summary>만들려는 단계 (2~3).</summary>
        public int Stage;

        /// <summary>계획을 세울 때의 <see cref="VoxelWorld.Revision"/> · <see cref="VoxelWorld.EntranceStage"/>. 적용 전에 달라졌으면 다시 계획한다.</summary>
        public int Revision;
        public int OwnedStage;

        /// <summary>순서·인벤 가득 검사를 건너뛴 치트 계획인가 (<see cref="EntranceExpander.ForceApply"/>).</summary>
        public bool Force;

        public EntranceRefusal Refusal;

        /// <summary>설치물 거부일 때 그 설치물 이름과 칸 좌표 (이름이 없으면 "설치물").</summary>
        public string RefusalName;
        public Vector3Int RefusalCell;

        /// <summary>광맥 거부일 때 그 광맥 재질.</summary>
        public BlockType RefusalMaterial;

        public bool Ok => Refusal == EntranceRefusal.None;

        /// <summary>거부 사유 한국어 문구. 거부가 아니면 null.</summary>
        public string Reason { get; private set; }

        // ── 바뀌는 표본 (새 밀도 < 현재 밀도) ──

        public readonly List<FlattenChange> Changes = new List<FlattenChange>(1024);
        public int ChangeCount => Changes.Count;

        /// <summary>깎이는 부피 (m³) / 재질별 (인덱스 = (int)BlockType). 광석 재질이면 <see cref="OreCollector"/> 가 이걸로 아이템을 센다.</summary>
        public float RemovedVolume;
        public readonly float[] RemovedByMaterial = new float[256];

        /// <summary>지금 적용하면 광석 아이템이 몇 개 나오는가 (안내용 예측).</summary>
        public int PredictedOreItems;

        /// <summary>바뀌는 표본이 걸친 표본 범위(양 끝 포함)와 월드 상자 (표본 ±1 — 차량 훅에 넘기는 영역). 변경이 0 이면 단계 상자.</summary>
        public int I0, J0, K0, I1, J1, K1;
        public Bounds ChangedBounds;

        // ── 적용 결과 ──

        /// <summary>마지막 Apply 가 입구 단계를 올렸는가 (변경 표본이 0 이어도 — 이미 손으로 다 판 자리 — 단계는 오른다).</summary>
        public bool Applied;

        /// <summary>마지막 Apply 로 인벤에 들어간 광석 총 개수 / 재질별 개수.</summary>
        public int OreItemsGained;
        public readonly int[] OreItemsByMaterial = new int[256];

        internal void Begin(int stage, int revision, int ownedStage, bool force)
        {
            Stage = stage;
            Revision = revision;
            OwnedStage = ownedStage;
            Force = force;
            Refusal = EntranceRefusal.None;
            Reason = null;
            RefusalName = null;
            RefusalCell = default;
            RefusalMaterial = BlockType.Air;
            ClearChanges();
            Applied = false;
            OreItemsGained = 0;
            Array.Clear(OreItemsByMaterial, 0, OreItemsByMaterial.Length);
        }

        internal void ClearChanges()
        {
            Changes.Clear();
            RemovedVolume = 0f;
            PredictedOreItems = 0;
            Array.Clear(RemovedByMaterial, 0, RemovedByMaterial.Length);
            I0 = J0 = K0 = int.MaxValue;
            I1 = J1 = K1 = int.MinValue;
            ChangedBounds = default;
        }

        internal EntrancePlan Refuse(EntranceRefusal refusal, string reason)
        {
            ClearChanges();   // 거부된 계획은 아무것도 안 바꾼다
            Refusal = refusal;
            Reason = reason;
            return this;
        }
    }

    /// <summary>
    /// **입구 확장 코어** — 착지 끝 벽(x=15)에 단계별 문 단면(<see cref="EntranceStages"/>)을 뚫는다. <see cref="TerrainFlattener"/> 와 같은 **원자적 plan/apply** 구조다:
    /// 안내·상점·실행이 같은 계획(<see cref="Plan"/>)을 쓰고, 거부된 계획은 지형을 하나도 안 바꾼다.
    ///
    /// 파기는 <c>TerrainGenerator.CarveEntrance</c> 와 같은 방식이다 — 단계 상자의 부호 있는 거리로 <c>cavity = FromFloat(0.5 + sd)</c>, <c>Density = min(Density, cavity)</c>.
    /// 그래서 면이 정수에 가까운 평면에 정확히 서고, **밀도만 낮추고 재질은 안 건드리며**, 두 번 해도 같은 결과다 (멱등).
    /// 바뀌는 표본 = 새 밀도가 현재보다 낮아지는 표본. 파낸 모양은 밀도 델타가 세이브에 그대로 싣는다 — 처음 상태 지형(생성·지문)은 이 연산과 무관하다.
    ///
    /// 거부 사유 (우선순위 순, <see cref="EntranceRefusal"/>): 단계 번호 → 이미 그 단계 이상 → 앞 단계 미보유(다음 단계만) → <b>설치물</b>(바뀌는 표본이 속한 칸과 그 칸이
    /// 지지 칸인 위 칸 — 컨베이어·입구 경사로 표면 추종 레일 포함) → <b>광맥</b> 재질 표본 → <b>차량</b> 겹침(훅) → <b>광석</b>을 받을 자리 없음.
    /// 돈은 여기서 안 본다 — 상점이 확인하고, 월드 쪽 계획이 거부 사유를 돌려주면 돈은 안 빠진다.
    /// 광석 부피는 굴착·평탄화와 **같은 회계**(<see cref="OreCollector"/>, 1m³ = 아이템 1개)로 정산한다 (경제 보존).
    /// </summary>
    public static class EntranceExpander
    {
        // ── 문구 ──

        public const string InvalidStageReason = "넓힐 수 없는 단계다";
        public const string AlreadyBuiltReason = "이미 넓혔다";
        public const string PreviousStageMissingReason = "앞 단계를 먼저 넓혀야 한다";
        public const string VeinReason = "광맥이 있어서 입구를 넓힐 수 없다";
        public const string InventoryFullReason = "인벤이 가득 차서 광석을 받을 수 없다";

        /// <summary>설치물 이름이 없는 보호 칸(예: 경사 레일 출구 디딤)에 쓰는 이름.</summary>
        const string UnnamedInstall = "설치물";

        /// <summary>"상자가 있어서 입구를 넓힐 수 없다 (칸 16, -5, 31)".</summary>
        public static string InstalledReason(string name, Vector3Int cell) =>
            $"{Korean.Subject(name)} 있어서 입구를 넓힐 수 없다 (칸 {cell.x}, {cell.y}, {cell.z})";

        public static string VehicleReason(string name) => $"{Korean.Subject(name)} 있어서 입구를 넓힐 수 없다";

        // ── 계획 ──

        /// <summary>
        /// <paramref name="stage"/> 단계로 넓히면 어떻게 되는지 계획한다 (지형은 안 건드린다). <paramref name="plan"/> 을 주면 재사용한다.
        /// <paramref name="force"/> 는 치트용이다 — 순서(앞 단계 미보유)와 인벤 가득 검사를 건너뛰고 설치물·광맥·차량 거부는 그대로 지킨다.
        /// </summary>
        public static EntrancePlan Plan(VoxelWorld world, int stage, in EntranceContext ctx, EntrancePlan plan = null, bool force = false)
        {
            plan ??= new EntrancePlan();
            plan.Begin(stage, world.Revision, world.EntranceStage, force);

            // ① 단계 번호 · ② 이미 보유 · ③ 순서
            if (!EntranceStages.IsExpandable(stage)) return plan.Refuse(EntranceRefusal.InvalidStage, InvalidStageReason);
            if (world.EntranceStage >= stage) return plan.Refuse(EntranceRefusal.AlreadyBuilt, AlreadyBuiltReason);
            if (!force && stage != world.EntranceStage + 1) return plan.Refuse(EntranceRefusal.PreviousStageMissing, PreviousStageMissingReason);

            BuildChanges(world.Field, stage, plan);

            // ④ 설치물: 바뀌는 표본이 속한 칸 + 그 칸이 지지 칸인 위 칸.
            if (FindBlockingInstall(plan, ctx, out Vector3Int at, out string name))
            {
                plan.RefusalCell = at;
                plan.RefusalName = name;
                return plan.Refuse(EntranceRefusal.Installed, InstalledReason(name, at));
            }

            // ⑤ 광맥: 광맥은 안 깎인다 (굴착 규칙) — 바뀌는 표본 중에 광맥 재질이 있으면 거부.
            for (int c = 0; c < plan.Changes.Count; c++)
            {
                var mat = (BlockType)plan.Changes[c].OldMaterial;
                if (!VeinDistribution.IsVein(mat)) continue;
                plan.RefusalMaterial = mat;
                return plan.Refuse(EntranceRefusal.Vein, VeinReason);
            }

            // ⑥ 차량 (훅)
            if (ctx.VehicleAt != null && plan.Changes.Count > 0)
            {
                string vehicle = ctx.VehicleAt(plan.ChangedBounds);
                if (vehicle != null)
                {
                    plan.RefusalName = vehicle;
                    return plan.Refuse(EntranceRefusal.Vehicle, VehicleReason(vehicle));
                }
            }

            // ⑦ 광석: 평탄화와 같은 판정 — 종류별로 받을 자리 + 종류를 합쳐서 (OreCollector.Fits). 치트는 건너뛴다 (못 받은 몫은 회계에 남는다).
            if (!force && ctx.Ore != null && ctx.Inventory != null && !ctx.Ore.Fits(ctx.Inventory, plan.RemovedByMaterial, out BlockType blockingOre))
            {
                plan.RefusalMaterial = blockingOre;
                return plan.Refuse(EntranceRefusal.InventoryFull, InventoryFullReason);
            }

            plan.PredictedOreItems = ctx.Ore != null ? ctx.Ore.PredictItems(plan.RemovedByMaterial) : 0;
            return plan;
        }

        /// <summary>단계 상자의 부호 있는 거리로 새 밀도를 구해 현재보다 낮아지는 표본만 계획에 올린다 (재질은 그대로).</summary>
        static void BuildChanges(DensityField field, int stage, EntrancePlan plan)
        {
            Bounds box = EntranceStages.DigBounds(stage);
            // 선형 SDF 의 포화 띠(±0.5m) 밖은 바뀔 수 없다 — 1m 여유면 충분하다.
            int i0 = Mathf.Max(0, WorldSettings.SampleIndexOf(box.min.x - 1f));
            int i1 = Mathf.Min(DensityField.SX - 1, WorldSettings.SampleIndexOf(box.max.x + 1f));
            int k0 = Mathf.Max(0, WorldSettings.SampleIndexOf(box.min.z - 1f));
            int k1 = Mathf.Min(DensityField.SZ - 1, WorldSettings.SampleIndexOf(box.max.z + 1f));
            int j0 = Mathf.Max(0, WorldSettings.SampleIndexOfY(box.min.y - 1f));
            int j1 = Mathf.Min(DensityField.SY - 1, WorldSettings.SampleIndexOfY(box.max.y + 1f));

            for (int j = j0; j <= j1; j++)
            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
            {
                float sd = EntranceStages.SignedDistance(stage, WorldSettings.SampleCenter(i), WorldSettings.SampleCenterY(j), WorldSettings.SampleCenter(k));
                ushort cavity = DensityScale.FromFloat(0.5f + sd);   // 안쪽(sd<0)이면 0.5 미만 = 공기
                int n = DensityField.Index(i, j, k);
                ushort old = field.Density[n];
                if (cavity >= old) continue;

                byte mat = field.Material[n];
                plan.Changes.Add(new FlattenChange
                {
                    I = i, J = j, K = k, Index = n,
                    OldDensity = old, NewDensity = cavity,
                    OldMaterial = mat, NewMaterial = mat,   // 재질은 안 건드린다
                });

                float volume = (old - cavity) * DensityScale.Inverse * WorldSettings.SampleVolume;
                plan.RemovedVolume += volume;
                plan.RemovedByMaterial[mat] += volume;

                if (i < plan.I0) plan.I0 = i; if (i > plan.I1) plan.I1 = i;
                if (j < plan.J0) plan.J0 = j; if (j > plan.J1) plan.J1 = j;
                if (k < plan.K0) plan.K0 = k; if (k > plan.K1) plan.K1 = k;
            }

            if (plan.Changes.Count == 0)
            {
                plan.ChangedBounds = box;
                return;
            }

            // 차량 훅에 넘길 영역: 바뀌는 표본이 걸친 상자 + 표본 하나(콜라이더 메쉬가 다시 만들어지는 이웃).
            float h = WorldSettings.SampleSize;
            var min = new Vector3(plan.I0 * h - h, WorldSettings.MinY + plan.J0 * h - h, plan.K0 * h - h);
            var max = new Vector3((plan.I1 + 1) * h + h, WorldSettings.MinY + (plan.J1 + 1) * h + h, (plan.K1 + 1) * h + h);
            plan.ChangedBounds = new Bounds();
            plan.ChangedBounds.SetMinMax(min, max);
        }

        /// <summary>바뀌는 표본이 속한 칸(과 그 칸이 지지 칸인 위 칸)에 설치물이 있는가. 있으면 그 설치물의 칸과 이름 (표본 순서상 처음 걸린 것).</summary>
        static bool FindBlockingInstall(EntrancePlan plan, in EntranceContext ctx, out Vector3Int at, out string name)
        {
            at = default;
            name = null;
            if (ctx.Protection == null && ctx.InstallNameAt == null) return false;

            // 칸 하나가 표본 8개를 품고 변경은 j, k, i 순으로 모여 있어 같은 칸이 여러 번 나온다 — 칸마다 한 번만 묻는다 (구매 한 번에 한 번 도는 계획이라 집합 할당은 무시할 만하다).
            var seen = new HashSet<Vector3Int>();
            for (int c = 0; c < plan.Changes.Count; c++)
            {
                FlattenChange ch = plan.Changes[c];
                Vector3Int cell = TerrainCarver.CellOfSample(ch.I, ch.J, ch.K);
                if (!seen.Add(cell)) continue;

                if (ctx.InstallNameAt != null)
                {
                    string here = ctx.InstallNameAt(cell);
                    if (here != null) { at = cell; name = here; return true; }
                    Vector3Int above = cell + Vector3Int.up;   // 위 칸의 설치물은 이 칸이 지지 칸이다
                    string up = ctx.InstallNameAt(above);
                    if (up != null) { at = above; name = up; return true; }
                }
                if (ctx.Protection != null && ctx.Protection.IsCellProtected(cell))
                {
                    // 이름 질의가 없거나 못 찾은 보호 칸(경사 레일 출구 디딤 등) — 이름 없이 "설치물".
                    at = cell;
                    name = UnnamedInstall;
                    return true;
                }
            }
            return false;
        }

        // ── 적용 ──

        /// <summary>
        /// 계획을 지형에 쓰고 입구 단계를 올린다 (밀도·더티 표시·광석·단계). 반환은 **단계가 올랐는가** (거부면 false, 지형 불변).
        /// 변경 표본이 0 이어도(플레이어가 이미 그 자리를 손으로 다 팠다) 단계는 오른다.
        /// 계획을 세운 뒤 지형이 바뀌었으면(<see cref="VoxelWorld.Revision"/>) 또는 단계가 달라졌으면 먼저 다시 계획한다 — 낡은 계획으로 쓰지 않는다.
        /// </summary>
        public static bool Apply(VoxelWorld world, EntrancePlan plan, in EntranceContext ctx)
        {
            if (plan.Revision != world.Revision || plan.OwnedStage != world.EntranceStage)
                Plan(world, plan.Stage, ctx, plan, plan.Force);

            plan.Applied = false;
            plan.OreItemsGained = 0;
            Array.Clear(plan.OreItemsByMaterial, 0, plan.OreItemsByMaterial.Length);
            if (!plan.Ok) return false;

            DensityField field = world.Field;
            for (int c = 0; c < plan.Changes.Count; c++)
            {
                FlattenChange change = plan.Changes[c];
                field.Density[change.Index] = change.NewDensity;
            }
            if (plan.Changes.Count > 0)
                world.MarkDirtyRange(plan.I0, plan.J0, plan.K0, plan.I1, plan.J1, plan.K1);

            if (ctx.Ore != null)
                plan.OreItemsGained = ctx.Ore.Collect(ctx.Inventory, plan.RemovedByMaterial, plan.OreItemsByMaterial);

            world.SetEntranceStage(plan.Stage);
            plan.Applied = true;
            return true;
        }

        /// <summary>
        /// 계획하고 허용이면 곧바로 적용한다. 계획(거부 사유 포함)을 돌려준다 — 상점은 <c>plan.Ok</c> 면 돈을 빼고, 아니면 <c>plan.Reason</c> 을 안내한다.
        /// </summary>
        public static EntrancePlan TryExpand(VoxelWorld world, int stage, in EntranceContext ctx, EntrancePlan plan = null)
        {
            plan = Plan(world, stage, ctx, plan);
            if (plan.Ok) Apply(world, plan, ctx);
            return plan;
        }

        /// <summary>
        /// 치트(F7)용: 돈·순서를 무시하고 <paramref name="stage"/> 까지 곧바로 판다 (2단계를 건너뛴 3단계 직행도 된다 — 3단계 상자가 2단계를 포함한다).
        /// 설치물·광맥·차량 거부는 지킨다 — 파지 않고 사유를 돌려준다. 이미 그 단계 이상이면 아무것도 안 하고 null (치트는 몇 번 눌러도 안전하다).
        /// 광석은 인벤에 들어가는 만큼 받고 못 받은 몫은 회계에 남는다 (인벤 가득이어도 거부하지 않는다). 성공이면 null, 거부면 사유.
        /// </summary>
        public static string ForceApply(VoxelWorld world, int stage, in EntranceContext ctx, EntrancePlan plan = null)
        {
            if (!EntranceStages.IsExpandable(stage)) return InvalidStageReason;
            if (world.EntranceStage >= stage) return null;

            plan = Plan(world, stage, ctx, plan, force: true);
            if (!plan.Ok) return plan.Reason;
            Apply(world, plan, ctx);
            return null;
        }
    }
}
