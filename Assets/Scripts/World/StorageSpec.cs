using ProjectMine.Items;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 저장고 3티어 — 상자(20칸) / 금고(60칸) / 컨테이너(100칸). 셋 다 한 칸짜리 설치물이고, 하는 일은 전부 같다
    /// (컨베이어 입출력·하역장 연결·E 열기·상점 근처 판매·철거). 다른 것은 칸 수, 이름, 몸통 크기, 가격뿐이다 —
    /// 그래서 새 설치물 종류가 아니라 <see cref="PlaceableKind.StorageBox"/> 의 변종(Variant = 티어)으로 만들었다
    /// (추출기 3티어와 같은 구조, PlaceableCatalog 주석이 처음부터 예고해 둔 자리다).
    /// </summary>
    public enum StorageTier
    {
        Box = 0,
        Vault = 1,
        Container = 2,
    }

    public static class StorageSpec
    {
        public const int BoxSlots = Inventory.MinecartSlotCount;   // 20
        public const int VaultSlots = 60;
        public const int ContainerSlots = 100;

        /// <summary>스택은 티어와 무관하게 칸당 100개다(Inventory.StackSize). 칸 수만 다르다.</summary>
        public static int SlotCount(StorageTier tier)
        {
            switch (tier)
            {
                case StorageTier.Vault: return VaultSlots;
                case StorageTier.Container: return ContainerSlots;
                default: return BoxSlots;
            }
        }

        public static int Capacity(StorageTier tier) => SlotCount(tier) * Inventory.StackSize;

        public static string DisplayName(StorageTier tier)
        {
            switch (tier)
            {
                case StorageTier.Vault: return "금고";
                case StorageTier.Container: return "컨테이너";
                default: return "상자";
            }
        }

        /// <summary>
        /// 몸통 크기(m). 상자보다 금고가, 금고보다 컨테이너가 크게 보인다 — 그래도 **전부 한 칸(1m) 안에 든다**
        /// (XZ 0.96 이하, 높이 1.0 이하). 차지하는 칸은 셋 다 1칸이다.
        /// </summary>
        public static Vector3 BodySize(StorageTier tier)
        {
            switch (tier)
            {
                case StorageTier.Vault: return new Vector3(0.9f, 0.8f, 0.9f);
                case StorageTier.Container: return new Vector3(0.96f, 1.0f, 0.96f);
                default: return new Vector3(0.8f, 0.6f, 0.8f);
            }
        }

        /// <summary>
        /// 몸통 색. 상자(갈색) / 금고(밝은 강철색) / 컨테이너(녹슨 붉은색) — 크기·색·띠 셋이 다 달라 한눈에 갈린다.
        /// 게임(GameBootstrap)과 배치모드 스크린샷(MineValidation)이 같은 값을 쓰도록 여기 한 곳에만 둔다.
        /// 판매기 초록·하역장 청회색·레버 빨강·추출기 청록과도 안 겹치게 잡았다.
        /// </summary>
        public static Color BodyColor(StorageTier tier)
        {
            switch (tier)
            {
                case StorageTier.Vault: return new Color(0.58f, 0.64f, 0.72f);
                case StorageTier.Container: return new Color(0.62f, 0.22f, 0.16f);
                default: return new Color(0.52f, 0.40f, 0.24f);
            }
        }

        /// <summary>금고·컨테이너의 띠·손잡이·문 틈새 색. 어두워서 몸통 색과 무관하게 눈에 띈다.</summary>
        public static readonly Color AccentColor = new Color(0.12f, 0.12f, 0.14f);

        /// <summary>범위 밖 값(깨진 세이브 등)이면 false.</summary>
        public static bool IsValid(int tier) => tier >= (int)StorageTier.Box && tier <= (int)StorageTier.Container;
    }
}
