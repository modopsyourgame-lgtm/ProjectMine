using UnityEngine;

namespace ProjectMine.Economy
{
    /// <summary>
    /// SPEC 7장 게임 내 시간.
    ///   실시간 5분 = 게임 내 1일 / 1년 = 60일 / 상환 기한 3년 = 180일 (실시간 약 15시간)
    ///
    /// 낮/밤 사이클은 이번 범위 밖이다. 날짜 카운터만 돈다.
    /// </summary>
    public class GameClock : MonoBehaviour
    {
        public const float RealSecondsPerDay = 300f;   // 실시간 5분
        public const int DaysPerYear = 60;
        public const int MonthsPerYear = 12;
        public const int DaysPerMonth = DaysPerYear / MonthsPerYear;   // 5
        public const int LoanTermYears = 3;
        public const int LoanTermDays = LoanTermYears * DaysPerYear;   // 180

        [Tooltip("테스트/디버그용 시간 배속. 1이 정상.")]
        public float timeScale = 1f;

        /// <summary>게임 시작부터 흐른 게임 내 시간(초 단위, 실시간 아님).</summary>
        public float ElapsedGameSeconds { get; private set; }

        /// <summary>경과 일수. 0일차부터 시작한다.</summary>
        public int TotalDays => Mathf.FloorToInt(ElapsedGameSeconds / RealSecondsPerDay);

        public int RemainingDays => Mathf.Max(0, LoanTermDays - TotalDays);
        public bool TermExpired => TotalDays >= LoanTermDays;

        /// <summary>
        /// 게임 내 하루가 끝날 때 발생한다. 인자는 새로 시작된 날짜(TotalDays).
        /// SPEC 10장의 자동 저장이 이걸 듣는다.
        /// </summary>
        public event System.Action<int> DayEnded;

        int lastDay;

        void Update() => Advance(Time.deltaTime * timeScale);

        /// <summary>테스트에서 시간을 직접 밀 수 있게 열어둔다.</summary>
        public void Advance(float realSeconds)
        {
            if (realSeconds <= 0f) return;
            ElapsedGameSeconds += realSeconds;
            RaiseDayEndedIfNeeded();
        }

        public void SkipToDay(int day)
        {
            ElapsedGameSeconds = day * RealSecondsPerDay;
            RaiseDayEndedIfNeeded();
        }

        /// <summary>
        /// 불러오기 전용. 저장된 경과 시간을 그대로 되돌린다.
        /// 하루 경계를 다시 넘은 것으로 치면 불러오자마자 자동 저장이 도니까 이벤트는 쏘지 않는다.
        /// </summary>
        public void RestoreElapsed(float seconds)
        {
            ElapsedGameSeconds = Mathf.Max(0f, seconds);
            lastDay = TotalDays;
        }

        void RaiseDayEndedIfNeeded()
        {
            int day = TotalDays;
            if (day == lastDay) return;

            // 배속을 크게 주면 한 프레임에 여러 날이 지날 수 있다. 그래도 저장은 한 번이면 된다.
            lastDay = day;
            DayEnded?.Invoke(day);
        }

        /// <summary>SPEC 7장 UI 표기: "2년 4개월". 한 달은 5일이다.</summary>
        public static string FormatTerm(int days)
        {
            if (days <= 0) return "기한 만료";
            int years = days / DaysPerYear;
            int months = (days % DaysPerYear) / DaysPerMonth;
            if (years > 0 && months > 0) return $"{years}년 {months}개월";
            if (years > 0) return $"{years}년";
            if (months > 0) return $"{months}개월";
            return $"{days}일";
        }

        /// <summary>"1년차 3월 2일" 같은 현재 날짜 표기.</summary>
        public string FormatDate()
        {
            int d = TotalDays;
            return $"{d / DaysPerYear + 1}년차 {d % DaysPerYear / DaysPerMonth + 1}월 {d % DaysPerMonth + 1}일";
        }
    }
}
