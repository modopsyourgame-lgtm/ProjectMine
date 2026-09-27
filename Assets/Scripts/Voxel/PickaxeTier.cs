namespace ProjectMine.Voxel
{
    /// <summary>SPEC 4장 곡괭이 3티어. 가격/상점은 이번 범위 밖이라 속도와 통과 등급만 다룬다.</summary>
    public enum PickaxeTier : byte
    {
        Wood = 0,
        Iron = 1,
        Steel = 2,
    }

    public static class PickaxeTierExtensions
    {
        /// <summary>SPEC 4장 채굴 속도 배율: 나무 1.0x / 철 2.0x / 강철 4.0x</summary>
        public static float SpeedMultiplier(this PickaxeTier tier)
        {
            switch (tier)
            {
                case PickaxeTier.Wood: return 1f;
                case PickaxeTier.Iron: return 2f;
                case PickaxeTier.Steel: return 4f;
                default: return 1f;
            }
        }
    }
}
