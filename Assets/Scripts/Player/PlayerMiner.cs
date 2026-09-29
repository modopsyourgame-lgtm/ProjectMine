using ProjectMine.Economy;
using ProjectMine.Items;
using ProjectMine.Voxel;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectMine.Player
{
    /// <summary>왜 지금 이 블록을 못 캐는가.</summary>
    public enum MiningBlocker
    {
        None = 0,
        TierTooLow,      // 곡괭이 티어가 모자람 (암반층 A/B, 2e-1부터는 옛 바닥 암반도 — 드릴 필요)
        Unbreakable,     // 어떤 곡괭이로도(드릴 포함) 불가 — 맵 최하단 바닥 암반, 광맥
        InventoryFull,   // 드랍을 받을 자리가 없음
        NoPickaxe,       // 곡괭이가 없다 (상점에서 사야 한다)
    }

    /// <summary>
    /// 파괴 불가 사유를 화면에 띄울 한 줄로 바꾼다.
    ///
    /// 빨간 하이라이트만으로는 "왜" 못 파는지 알 수 없어 암반층을 버그로 오해하게 된다.
    /// 문구를 여기 한 곳에 모아 두면 HUD 와 테스트가 같은 것을 본다.
    /// </summary>
    public static class MiningBlockerText
    {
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
                    // 광맥도 파괴 불가지만 이유가 다르다. 못 판다는 말 대신 무엇을 할 수 있는지 알려준다.
                    return VeinDistribution.IsVein(target) ? "[Q] 추출기" : "더 깊이 팔 수 없다";

                case MiningBlocker.TierTooLow:
                    // 필요한 티어를 블록에서 역산한다. 암반층 A -> 철, B -> 강철.
                    int required = BlockDatabase.RequiredTier(target);
                    return $"{PriceTable.DisplayName((PickaxeTier)required)} 필요";

                default:
                    return "";
            }
        }
    }

    /// <summary>
    /// SPEC 3장 조작: "마우스 좌클릭 홀드 -> 조준한 블록 파괴.
    /// 블록마다 경도 값 있음, 곡괭이 티어에 따라 파괴 시간 결정".
    ///
    /// 광석은 자기 경도가 없고 그 깊이의 모암 경도를 따른다(파는 시간이 갑자기 달라지지 않게).
    /// 캔 광석은 바닥에 떨어지지 않고 즉시 인벤토리에 들어간다.
    /// 인벤에 자리가 없으면 그 블록은 아예 파이지 않는다 (SPEC 5장 "인벤 꽉 차면 더 못 캠").
    ///
    /// 조준(레이캐스트)은 좌클릭 여부와 무관하게 매 프레임 돈다.
    ///
    /// 2e-1: 드릴을 들면 조준 블록과 세로 이웃 한 칸을 함께 판다(<see cref="SecondaryDrillCell"/>).
    /// 조준 블록이 이 채굴의 유일한 판정 기준이다 — 이웃은 독립적으로 파괴 가능할 때만 "덤"으로 딸려 온다.
    /// </summary>
    public class PlayerMiner : MonoBehaviour
    {
        public VoxelWorld world;
        public Camera cam;

        [Tooltip("조준 사거리 (m). 1블록 = 1m")]
        public float reach = 5f;

        [SerializeField]
        [Tooltip("현재 들고 있는 곡괭이 티어. 상점에서 사면 바뀐다.")]
        PickaxeTier pickaxeTier = PickaxeTier.Wood;

        [SerializeField]
        [Tooltip("곡괭이를 들고 있는가. SPEC 1장 루프상 게임 시작 시에는 맨손이다.")]
        bool hasPickaxe = true;

        [Tooltip("디버그용: 1/2/3 키로 곡괭이 티어 전환. 기본 꺼짐. " +
                 "실제 게임에서는 DebugCheats 가 이 역할을 대신한다 (debugCheats 플래그 아래로 통합됨). " +
                 "이 경로는 PickaxeRack 을 거치지 않아 상점 보유 목록과 어긋나므로, " +
                 "미너 단독 테스트가 아니면 켜지 마라.")]
        public bool debugTierHotkeys = false;

        /// <summary>
        /// 티어를 지정하면 그 곡괭이를 든 것으로 본다.
        /// 맨손으로 만들려면 Unequip() 을 쓴다.
        /// </summary>
        public PickaxeTier pickaxe
        {
            get => pickaxeTier;
            set { pickaxeTier = value; hasPickaxe = true; }
        }

        public bool HasPickaxe => hasPickaxe;

        /// <summary>맨손 상태로 만든다. 아무것도 캘 수 없다.</summary>
        public void Unequip() => hasPickaxe = false;

        /// <summary>
        /// 굴착이 **시작되는** 프레임에 한 번 — 좌클릭을 쥔 채 캘 수 있는 블록을 조준해 진행도가 오르기 시작할 때.
        /// 못 캐는 블록(맨손·등급 부족·암반·인벤 가득)을 눌러도 나지 않는다. 핫바가 이걸 듣고 설치물 선택을 푼다(SPEC 13장).
        /// </summary>
        public event System.Action MiningStarted;

        /// <summary>직전 Tick 에서 진행도가 오르고 있었는가. 시작 프레임을 가리는 기준.</summary>
        bool wasMining;

        /// <summary>참이면 좌클릭을 무시한다 (레일 위 수레를 타는 동안). GameBootstrap 이 넣어준다.</summary>
        public System.Func<bool> InputLocked { get; set; }

        /// <summary>캔 광석이 들어갈 인벤토리. GameBootstrap 이 넣어준다.</summary>
        public Inventory Inventory { get; set; }

        Vector3Int targetBlock;
        float progress;

        public bool HasTarget { get; private set; }
        public Vector3Int TargetBlock => targetBlock;

        /// <summary>
        /// 맞은 면의 바깥 방향. 설치는 **맞은 블록이 아니라 그 면 앞의 빈 칸**에 한다 —
        /// 바닥을 보면 바닥 위 칸, 벽을 보면 벽 앞 칸. 굴착과 같은 레이캐스트를 쓴다.
        /// </summary>
        public Vector3Int TargetNormal { get; private set; }

        /// <summary>조준한 면 바로 앞의 칸. 설치물이 놓이는 자리다.</summary>
        public Vector3Int PlacementCell => targetBlock + TargetNormal;

        /// <summary>카메라에서 조준 블록까지 거리(m). 설치 조준이 지면 평면 교차와 비교한다.</summary>
        public float TargetDistance { get; private set; }
        public BlockType TargetType { get; private set; }

        /// <summary>지금 이 블록을 캘 수 있는가.</summary>
        public bool TargetBreakable { get; private set; }

        /// <summary>못 캐는 이유. 하이라이트 색을 이걸로 나눈다.</summary>
        public MiningBlocker Blocker { get; private set; }

        /// <summary>조준한 블록이 떨어뜨릴 아이템과 개수. 광석이 아니면 None/0.</summary>
        public ItemType TargetDrop { get; private set; }
        public int TargetDropCount { get; private set; }

        /// <summary>파괴 진행률 0~1.</summary>
        public float Progress01 { get; private set; }

        /// <summary>
        /// 드릴(2e-1)이 조준 블록과 함께 팔 세로 이웃 칸이 있는가. 그 칸이 **독립적으로** 파괴 가능할 때만 참이다 —
        /// 조준 블록이 관문 하나를 열어도 이웃이 더 단단한(예: 맵 최하단) 블록이면 이웃은 안 판다.
        /// </summary>
        public bool HasSecondaryTarget { get; private set; }
        public Vector3Int SecondaryBlock { get; private set; }

        /// <summary>
        /// 드릴이 조준 블록과 함께 팔 세로 이웃 칸을 고른다.
        ///
        /// 옆면(벽)을 조준했으면 플레이어 몸 쪽으로 짝을 고른다 — 눈높이(1.56m)는 2칸 통로의 위쪽 칸에
        /// 있으므로 수평으로 정면을 보면 보통 "머리 쪽" 칸을 맞힌다. 그때 발 쪽(한 칸 아래)을 같이 파야
        /// 실제로 서서 지나갈 통로(2m)가 생긴다. 반대로 이미 발밑 높이의 벽을 조준했다면(웅크리거나
        /// 아래를 보고 파다가) 위쪽을 같이 파야 통로가 완성된다. 그래서 "조준 블록이 지금 서 있는 발
        /// 높이보다 위인가"로 가른다 — 항상 위/항상 아래로 고정하면 조준 각도에 따라 바닥만 파지는
        /// 구덩이가 생길 수 있다(SPEC 17장 "서서 지나갈 통로가 생기는 방향").
        ///
        /// 바닥이나 천장을 조준했으면(수직 갱도를 파는 중) 그냥 조준 방향으로 한 칸 더 판다 —
        /// 세로 갱도를 내려가거나 올라갈 때 자연스럽다.
        ///
        /// 하이라이트와 실제 파괴(Break)가 이 함수 하나만 공유한다 — 보이는 것과 실제로 파이는 것이
        /// 어긋날 수 없다(고스트 판정과 같은 원칙, SPEC 13장).
        /// </summary>
        public static Vector3Int SecondaryDrillCell(Vector3Int target, Vector3Int normal, int footBlockY)
        {
            if (normal.y == 0)
                return target.y > footBlockY ? target + Vector3Int.down : target + Vector3Int.up;
            return target - normal;
        }

        /// <summary>
        /// 플레이어 발이 지금 있는 블록 y. cam 은 항상 플레이어 트랜스폼(발이 원점)의 자식이라
        /// (FirstPersonController.ApplyHeight) world position 에서 local 오프셋을 빼면 발 y 가 나온다 —
        /// 별도 참조 배선 없이 카메라 하나로 계산된다.
        /// </summary>
        int FootBlockY => Mathf.FloorToInt(cam.transform.position.y - cam.transform.localPosition.y);

        void Update()
        {
            if (debugTierHotkeys) HandleTierHotkeys();

            var mouse = Mouse.current;
            bool mineHeld = mouse != null
                            && mouse.leftButton.isPressed
                            && Cursor.lockState == CursorLockMode.Locked
                            && !(InputLocked != null && InputLocked());

            Tick(mineHeld, Time.deltaTime);
        }

        /// <summary>입력에서 분리해 뒀기 때문에 테스트에서 마우스 없이 직접 호출할 수 있다.</summary>
        public void Tick(bool mineHeld, float deltaTime)
        {
            if (world == null || cam == null) { ClearTarget(); return; }

            if (!VoxelRaycast.Raycast(world, cam.transform.position, cam.transform.forward, reach, out var hit))
            {
                ClearTarget();
                return;
            }

            if (!HasTarget || hit.Block != targetBlock)
            {
                // 조준이 다른 블록으로 옮겨가면 진행도는 처음부터.
                targetBlock = hit.Block;
                progress = 0f;
            }

            HasTarget = true;
            TargetType = hit.Type;
            TargetNormal = hit.Normal;
            TargetDistance = hit.Distance;
            EvaluateTarget(hit.Block, hit.Type);

            if (!mineHeld || !TargetBreakable)
            {
                progress = 0f;
                Progress01 = 0f;
                wasMining = false;
                return;
            }

            if (!wasMining) { wasMining = true; MiningStarted?.Invoke(); }

            int depth = WorldSettings.DepthOf(targetBlock.y);
            float breakTime = BlockDatabase.BreakTime(hit.Type, pickaxeTier, depth);

            // 드릴 두 칸째: 더 단단한 쪽이 전체 시간을 정한다. 조준 블록 시간만 쓰면 쉬운 블록에
            // 묻어가는 단단한 이웃(예: 관문)이 공짜로 뚫리는 셈이 된다.
            if (HasSecondaryTarget)
            {
                int secondaryDepth = WorldSettings.DepthOf(SecondaryBlock.y);
                BlockType secondaryType = world.GetBlock(SecondaryBlock);
                float secondaryBreakTime = BlockDatabase.BreakTime(secondaryType, pickaxeTier, secondaryDepth);
                breakTime = Mathf.Max(breakTime, secondaryBreakTime);
            }

            progress += deltaTime;
            Progress01 = Mathf.Clamp01(progress / breakTime);

            if (progress >= breakTime) Break();
        }

        /// <summary>이 블록의 드랍과 캘 수 있는지 여부를 판정한다.</summary>
        void EvaluateTarget(Vector3Int block, BlockType type)
        {
            TargetDrop = ItemDatabase.DropOf(type);
            // SPEC 3장: 광석 한 블록당 아이템 1개. 개수가 고정이라 파기 전에 필요한 자리를 정확히 안다.
            TargetDropCount = TargetDrop == ItemType.None ? 0 : OreDistribution.DropPerOreBlock;

            HasSecondaryTarget = false;
            SecondaryBlock = default;
            ItemType secondaryDrop = ItemType.None;
            int secondaryDropCount = 0;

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

            // 드릴(2e-1): 조준 블록과 함께 세로 이웃 한 칸을 판다 — 그 칸이 독립적으로 파괴 가능할 때만.
            // 조준 블록 하나가 이미 관문을 열었다고 옆 칸(예: 맵 최하단)까지 억지로 파이면 안 된다.
            if (pickaxeTier == PickaxeTier.Drill)
            {
                Vector3Int secondary = SecondaryDrillCell(block, TargetNormal, FootBlockY);
                BlockType secondaryType = world.GetBlock(secondary);
                if (BlockDatabase.CanBreak(secondaryType, pickaxeTier))
                {
                    HasSecondaryTarget = true;
                    SecondaryBlock = secondary;
                    secondaryDrop = ItemDatabase.DropOf(secondaryType);
                    secondaryDropCount = secondaryDrop == ItemType.None ? 0 : OreDistribution.DropPerOreBlock;
                }
            }

            // 드랍이 있는 블록은 그 개수만큼 자리가 있어야 캘 수 있다. 두 칸이 다 광석이면 **둘 다** 한꺼번에
            // 들어갈 자리가 있어야 한다 — 각각 따로 물으면 빈 칸 하나를 두 종류가 같이 세는 거짓 양성이 난다
            // (Inventory.CanAcceptAll 의 존재 이유와 같다). 캐고 나서 넘쳐 사라지는 일이 없게 파기 전에 판정한다.
            if (Inventory != null && (TargetDrop != ItemType.None || secondaryDrop != ItemType.None))
            {
                bool fits = secondaryDrop != ItemType.None
                    ? Inventory.CanAcceptAll(new[]
                        {
                            new Inventory.Slot { Type = TargetDrop, Count = TargetDropCount },
                            new Inventory.Slot { Type = secondaryDrop, Count = secondaryDropCount },
                        })
                    : Inventory.CanAccept(TargetDrop, TargetDropCount);

                if (!fits)
                {
                    TargetBreakable = false;
                    Blocker = MiningBlocker.InventoryFull;
                    HasSecondaryTarget = false;   // 안 파이니 하이라이트도 두 번째 칸을 보이면 안 된다
                    return;
                }
            }

            TargetBreakable = true;
            Blocker = MiningBlocker.None;
        }

        void Break()
        {
            // 바닥에 떨어지는 아이템 오브젝트는 만들지 않는다. 파는 즉시 인벤으로 들어간다.
            if (TargetDrop != ItemType.None && Inventory != null)
                Inventory.Add(TargetDrop, TargetDropCount);

            world.SetBlock(targetBlock, BlockType.Air);

            if (HasSecondaryTarget)
            {
                // 프레임 사이 상태가 바뀌었을 수 있으니(예: 다른 경로로 이미 파임) 파괴 직전에 다시 확인한다.
                BlockType secondaryType = world.GetBlock(SecondaryBlock);
                if (BlockDatabase.CanBreak(secondaryType, pickaxeTier))
                {
                    ItemType secondaryDrop = ItemDatabase.DropOf(secondaryType);
                    if (secondaryDrop != ItemType.None && Inventory != null)
                        Inventory.Add(secondaryDrop, OreDistribution.DropPerOreBlock);
                    world.SetBlock(SecondaryBlock, BlockType.Air);
                }
            }

            ClearTarget();
        }

        void ClearTarget()
        {
            wasMining = false;
            HasTarget = false;
            TargetDistance = float.PositiveInfinity;
            progress = 0f;
            Progress01 = 0f;
            TargetType = BlockType.Air;
            TargetBreakable = false;
            Blocker = MiningBlocker.None;
            TargetDrop = ItemType.None;
            TargetDropCount = 0;
            HasSecondaryTarget = false;
            SecondaryBlock = default;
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
            progress = 0f;
            Progress01 = 0f;
            Debug.Log($"[PlayerMiner] 곡괭이 = {tier} ({tier.SpeedMultiplier():0.#}x)");
        }
    }
}
