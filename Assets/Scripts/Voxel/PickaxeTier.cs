namespace ProjectMine.Voxel
{
    /// <summary>
    /// SPEC 4장 곡괭이 3티어 + 2e-1(17장) 드릴. 가격/상점은 여기서 안 다루고 속도와 통과 등급만 다룬다.
    /// 드릴은 곡괭이 다음 티어다 — 서수가 Steel 보다 커야 <see cref="ProjectMine.Economy.PickaxeRack"/> 의
    /// "가장 높은 서수 = 가장 좋은 것" 규칙이 그대로 맞는다.
    /// </summary>
    public enum PickaxeTier : byte
    {
        Wood = 0,
        Iron = 1,
        Steel = 2,
        Drill = 3,
    }

    public static class PickaxeTierExtensions
    {
        /// <summary>SPEC 4장 + 2e-1: 나무 1.0x / 철 2.0x / 강철 4.0x / 드릴 8.0x (배로 이어지는 기존 진행을 그대로 연장)</summary>
        public static float SpeedMultiplier(this PickaxeTier tier)
        {
            switch (tier)
            {
                case PickaxeTier.Wood: return 1f;
                case PickaxeTier.Iron: return 2f;
                case PickaxeTier.Steel: return 4f;
                case PickaxeTier.Drill: return 8f;
                default: return 1f;
            }
        }
    }
}
