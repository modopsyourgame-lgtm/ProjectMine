using System;

namespace ProjectMine.Economy
{
    /// <summary>
    /// SPEC 7장 경제 / 대출.
    ///   시작 소지금 0, 광산 인수 대출 10,000 자동 부채, 이자 없음.
    ///   기한 내 미상환 시 게임 오버.
    ///
    /// MonoBehaviour 가 아니라 순수 클래스다. 테스트에서 씬 없이 돌릴 수 있다.
    /// </summary>
    public class Finances
    {
        public const int StartingMoney = 0;
        public const int StartingDebt = 10000;

        public int Money { get; private set; }
        public int Debt { get; private set; }

        /// <summary>기한이 지났는데 부채가 남아 파산했는가.</summary>
        public bool IsBankrupt { get; private set; }

        /// <summary>부채를 다 갚았는가 (SPEC 7장 챕터1 클리어 조건).</summary>
        public bool IsDebtCleared => Debt <= 0;

        public event Action Changed;

        public Finances(int money = StartingMoney, int debt = StartingDebt)
        {
            Money = money;
            Debt = debt;
        }

        public void Earn(int amount)
        {
            if (amount <= 0) return;
            Money += amount;
            Changed?.Invoke();
        }

        /// <summary>돈이 모자라면 아무것도 하지 않고 false.</summary>
        public bool TrySpend(int amount)
        {
            if (amount < 0 || Money < amount) return false;
            Money -= amount;
            Changed?.Invoke();
            return true;
        }

        /// <summary>
        /// 대출 상환. 소지금과 남은 부채 중 작은 쪽까지만 갚는다.
        /// 실제로 갚은 금액을 돌려준다.
        /// </summary>
        public int Repay(int amount)
        {
            if (amount <= 0 || Debt <= 0 || Money <= 0) return 0;

            int paid = Math.Min(Math.Min(amount, Money), Debt);
            Money -= paid;
            Debt -= paid;
            Changed?.Invoke();
            return paid;
        }

        /// <summary>남은 부채 전액 상환에 필요한 금액(소지금 무관).</summary>
        public int RepayAllAmount => Math.Min(Money, Debt);

        /// <summary>
        /// 기한 만료를 알린다. 부채가 남아 있으면 파산.
        /// GameClock 을 직접 참조하지 않는 이유는 테스트에서 시간 없이 판정하기 위해서다.
        /// </summary>
        public void NotifyTermExpired()
        {
            if (IsBankrupt || IsDebtCleared) return;
            IsBankrupt = true;
            Changed?.Invoke();
        }

        /// <summary>세이브 복원 전용. 파산 여부까지 그대로 되돌린다.</summary>
        public void Restore(int money, int debt, bool bankrupt)
        {
            Money = Math.Max(0, money);
            Debt = Math.Max(0, debt);
            IsBankrupt = bankrupt;
            Changed?.Invoke();
        }

        public override string ToString() =>
            $"소지금 {Money:N0} / 부채 {Debt:N0}{(IsBankrupt ? " (파산)" : "")}";
    }
}
