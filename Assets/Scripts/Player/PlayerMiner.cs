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
        TierTooLow,      // 곡괭이 티어가 모자람 (암반층)
        Unbreakable,     // 1단계에서는 어떤 곡괭이로도 불가 (바닥 암반)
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

            // 드랍이 있는 블록은 그 개수만큼 자리가 있어야 캘 수 있다.
            // 캐고 나서 넘쳐 사라지는 일이 없게 파기 전에 판정한다.
            if (TargetDrop != ItemType.None && Inventory != null &&
                !Inventory.CanAccept(TargetDrop, TargetDropCount))
            {
                TargetBreakable = false;
                Blocker = MiningBlocker.InventoryFull;
                return;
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
