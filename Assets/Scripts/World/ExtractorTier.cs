using ProjectMine.Items;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 2a 추출기 등급. 광맥에 설치해서 자원을 자동으로 뽑아낸다.
    /// byte 로 고정해 둔 이유는 세이브에 그대로 넣기 위해서다 (ItemType.ExtractorPortable + 값 으로도 쓰인다).
    /// </summary>
    public enum ExtractorTier : byte
    {
        Portable = 0,   // 휴대용
        Fixed = 1,      // 고정형
        Large = 2,      // 대형
    }

    /// <summary>
    /// 추출기 등급표. 속도와 이름만 담는 순수 데이터라 MonoBehaviour 가 아니다.
    ///
    /// **왜 느린가 — 추출기는 곡괭이를 이기면 안 된다.**
    /// 광맥은 무한이고 파괴되지 않는다. 추출기가 곡괭이만큼 벌면
    /// "광맥 하나 찾아 꽂고 방치" 가 최적해가 되어 굴착이라는 게임이 통째로 사라진다.
    ///
    /// 비교 단위가 중요하다. "초당 0.83블록" 은 **블록** 이고 추출기 산출은 **아이템** 이다.
    /// 플레이어에게 의미 있는 건 돈/초라서 그쪽으로 맞췄다.
    ///   깊이 20 철 광맥  : 대형 10.5/초  vs 손 채굴 11.36/초 → 0.92배
    ///   깊이 37 금 광맥  : 대형 35.0/초  vs 손 채굴 43.69/초 → 0.80배
    /// 이 두 지점이 **대형의 상한을 못 박는다.** 깊이 20 철이 0.92배라 대형은
    /// 0.108/초를 넘길 수 없다. 그래서 휴대용을 올려도 대형은 0.10 그대로 둔다.
    ///
    /// **속도 표** (2026-09-09 조정. 휴대용 0.02 는 한 통 채우는 데 83분이라 너무 느렸다):
    ///   휴대용 0.05 / 고정형 0.07 / 대형 0.10  (전: 0.02 / 0.05 / 0.10)
    /// 대형이 못 움직이고 휴대용이 0.05 로 지정됐으므로 티어 폭은 2배가 상한이다.
    /// 그 안에서 등비로 갈랐다 — 1.40배, 1.43배로 두 계단이 거의 같다.
    ///
    /// **그럼 왜 사는가 — 값어치는 속도가 아니라 무인 가동이다.**
    /// 플레이어가 다른 광맥을 파는 동안, 상점에 다녀오는 동안, 계곡에서 사금을 뜨는 동안에도 돈다.
    /// 즉 추출기의 수익은 "초당 산출" 이 아니라 "동시에 몇 대를 돌리는가" 로 늘어난다.
    ///
    /// **한 통을 채우는 데 걸리는 시간** (1칸 x 100개 기준):
    ///   휴대용 2,000초(33분) / 고정형 1,429초(24분) / 대형 1,000초(17분).
    /// 가득 차면 멈추므로, 방치 수익의 상한은 속도가 아니라 이 100개짜리 버퍼가 정한다.
    /// 자주 비우러 갈수록 이득이라 플레이어를 설치 지점으로 다시 불러들이는 역할도 한다.
    /// </summary>
    public static class ExtractorSpec
    {
        /// <summary>추출기 인벤 칸 수. 한 광맥에서는 한 종류만 나오므로 1칸이면 충분하다.</summary>
        public const int SlotCount = 1;

        /// <summary>가득 찼을 때 담겨 있는 개수. 1칸 x 스택 100 = 100개.</summary>
        public const int Capacity = SlotCount * Inventory.StackSize;

        /// <summary>초당 산출 개수.</summary>
        public static float ItemsPerSecond(ExtractorTier tier)
        {
            switch (tier)
            {
                case ExtractorTier.Portable: return 0.05f;
                case ExtractorTier.Fixed: return 0.07f;
                case ExtractorTier.Large: return 0.10f;
                default: return 0f;
            }
        }

        /// <summary>1개를 뽑는 데 걸리는 초. 20 / 14.3 / 10 초다.</summary>
        public static float SecondsPerItem(ExtractorTier tier)
        {
            float rate = ItemsPerSecond(tier);
            return rate > 0f ? 1f / rate : 0f;
        }

        // --- 화면 표시 ---
        // 전부 ItemsPerSecond 에서 계산한다. 어디에도 숫자를 다시 적지 않으므로
        // 위 표를 고치면 상점 문구도 추출기 패널 문구도 같이 따라온다.

        /// <summary>시간당 산출 개수. 180 / 252 / 360 개.</summary>
        public static float ItemsPerHour(ExtractorTier tier) => ItemsPerSecond(tier) * 3600f;

        /// <summary>지금 담긴 개수에서 가득 찰 때까지 걸리는 초. 이미 가득이면 0.</summary>
        public static float SecondsToFill(ExtractorTier tier, int current)
        {
            int remaining = Capacity - current;
            if (remaining <= 0) return 0f;
            float rate = ItemsPerSecond(tier);
            return rate > 0f ? remaining / rate : 0f;
        }

        /// <summary>가득 찰 때까지 남은 분. 반올림한다.</summary>
        public static int MinutesToFill(ExtractorTier tier, int current) =>
            Mathf.RoundToInt(SecondsToFill(tier, current) / 60f);

        /// <summary>"시간당 180개"</summary>
        public static string RateText(ExtractorTier tier) => $"시간당 {ItemsPerHour(tier):0}개";

        /// <summary>
        /// "가득 차기까지 33분". 담긴 만큼 줄어든다 — 50개가 차 있으면 절반이다.
        /// 가득이면 남은 시간이 아니라 멈췄다는 사실을 알려야 한다.
        /// </summary>
        public static string FillText(ExtractorTier tier, int current)
        {
            if (current >= Capacity) return "가득 참 (멈춤)";
            int minutes = MinutesToFill(tier, current);
            return minutes < 1 ? "가득 차기까지 1분 미만" : $"가득 차기까지 {minutes}분";
        }

        /// <summary>상점용 짧은 표기. 아직 설치 전이라 항상 빈 통 기준이다. "가득 33분"</summary>
        public static string ShopFillText(ExtractorTier tier) => $"가득 {MinutesToFill(tier, 0)}분";

        public static string DisplayName(ExtractorTier tier)
        {
            switch (tier)
            {
                case ExtractorTier.Portable: return "휴대용 추출기";
                case ExtractorTier.Fixed: return "고정형 추출기";
                case ExtractorTier.Large: return "대형 추출기";
                default: return "추출기";
            }
        }
    }
}
