using ProjectMine.Items;
using UnityEngine;

namespace ProjectMine.Voxel
{
    /// <summary>
    /// 깎아낸 광석 부피를 아이템으로 바꾸는 **회계 한 곳** (B-2: PlayerMiner 안에 있던 oreAccum / PrepareOreLimits / CollectOre 를 그대로 분리했다).
    /// 굴착(<see cref="TerrainCarver"/> 틱)과 평탄화(<see cref="TerrainFlattener"/>)가 같은 인스턴스를 쓴다 — 누적기가 둘이면 1m³ 에 못 미친
    /// 소수 몫이 둘로 쪼개져 사라진다.
    ///
    /// 규약 (SPEC 3·11·20장, 바뀐 것 없음):
    ///  - 광석 재질 부피 <see cref="TerrainGenerator.OreVolumePerItem"/> (1m³) = 아이템 1개. 종류별로 소수 몫을 누적한다.
    ///  - 인벤에 자리가 없는 광석 종류는 깎지 않는다 (<see cref="PrepareLimits"/>). 자리가 있는 광석도 이번에 받을 수 있는 부피로 상한을 건다.
    ///  - 넘친 몫은 버리지 않고 남겨 둔다 — 자리가 나면 이어서 받는다. Inventory 가 null 이면(미너 단독 테스트) 누적만 한다.
    /// 인스턴스 하나가 광석 종류 256칸의 float 누적기를 든다 (BlockType 값이 인덱스).
    /// </summary>
    public sealed class OreCollector
    {
        readonly float[] accum = new float[256];

        /// <summary>이 광석 종류의 아이템이 되지 못한 부피 잔여 (0~1 아이템). 측정·테스트용.</summary>
        public float Remainder(BlockType ore) => accum[(int)ore];

        /// <summary>
        /// 인벤에 자리가 없는 광석은 깎기에서 뺀다 (<paramref name="blocked"/>). 자리가 있는 광석도 이번 틱에 받을 수 있는 부피로 상한을 건다
        /// (<paramref name="volumeCap"/>) — 드릴이 흙을 파는 속도(틱당 1m³ 이상)에서는 한 틱에 아이템이 여러 개 나올 수 있어서,
        /// 자리가 하나 남았을 때 넘쳐 사라지는 일이 없게 한다. 두 배열은 길이 256, 인덱스 = (int)BlockType.
        /// </summary>
        public void PrepareLimits(Inventory inventory, bool[] blocked, float[] volumeCap)
        {
            for (int m = 0; m < 256; m++) { blocked[m] = false; volumeCap[m] = float.PositiveInfinity; }
            if (inventory == null) return;

            foreach (var band in OreDistribution.Bands)
            {
                ItemType item = ItemDatabase.DropOf(band.Ore);
                int room = inventory.RoomFor(item);
                int mat = (int)band.Ore;
                if (room <= 0)
                {
                    blocked[mat] = true;
                    continue;
                }

                // 아이템 floor(누적 + 깎은 부피/단위) 개가 room 을 넘지 않을 최대 부피.
                float cap = (room + 1f - accum[mat]) * TerrainGenerator.OreVolumePerItem - 1e-4f;
                volumeCap[mat] = Mathf.Max(0f, cap);
            }
        }

        /// <summary>
        /// 이 부피(<paramref name="volumeByMaterial"/>, 인덱스 = (int)BlockType)를 **한꺼번에** 받을 자리가 있는가. 평탄화가 칸 전체를 통째로 거부할지 정하는 데 쓴다.
        /// <see cref="PrepareLimits"/> 와 같은 규칙이다: 깎을 광석 부피가 있는데 그 종류를 받을 자리가 0 이면 안 되고(소수 몫만 나와도),
        /// 자리가 있어도 부피가 상한(<see cref="PrepareLimits"/> 의 volumeCap)을 넘으면 안 된다. 안 되면 막은 광석을 알려 준다.
        /// </summary>
        public bool Fits(Inventory inventory, float[] volumeByMaterial, out BlockType blockingOre)
        {
            blockingOre = BlockType.Air;
            if (inventory == null) return true;

            foreach (var band in OreDistribution.Bands)
            {
                int mat = (int)band.Ore;
                float volume = volumeByMaterial[mat];
                if (volume <= 0f) continue;

                int room = inventory.RoomFor(ItemDatabase.DropOf(band.Ore));
                bool fits = room > 0
                            && volume <= Mathf.Max(0f, (room + 1f - accum[mat]) * TerrainGenerator.OreVolumePerItem - 1e-4f);
                if (fits) continue;
                blockingOre = band.Ore;
                return false;
            }
            return true;
        }

        /// <summary>
        /// 깎아낸 부피를 누적해 1m³ 마다 아이템 1개를 인벤에 넣는다. 인벤이 넘겨 못 받은 몫은 누적기에 남는다.
        /// <paramref name="itemsByMaterial"/> 이 있으면 광석 재질별로 **이번에 인벤에 들어간 개수**를 더해 준다 (인덱스 = (int)BlockType). 들어간 총 개수를 돌려준다.
        /// </summary>
        public int Collect(Inventory inventory, float[] volumeByMaterial, int[] itemsByMaterial = null)
        {
            int total = 0;
            foreach (var band in OreDistribution.Bands)
            {
                int mat = (int)band.Ore;
                float volume = volumeByMaterial[mat];
                if (volume <= 0f) continue;

                accum[mat] += volume / TerrainGenerator.OreVolumePerItem;
                int whole = Mathf.FloorToInt(accum[mat]);
                if (whole <= 0) continue;

                // Inventory 가 null 이면(미너 단독 테스트) 받아 줄 곳이 없으므로 누적만 한다.
                if (inventory == null) continue;
                int added = inventory.Add(ItemDatabase.DropOf(band.Ore), whole);
                accum[mat] -= added;   // 넘친 몫은 남겨 둔다 — 자리가 나면 이어서 받는다
                total += added;
                if (itemsByMaterial != null) itemsByMaterial[mat] += added;
            }
            return total;
        }

        /// <summary>이 부피를 지금 Collect 하면 아이템이 몇 개 나오는가 (누적기는 안 건드린다). 평탄화 안내·고스트의 "광석 N개".</summary>
        public int PredictItems(float[] volumeByMaterial)
        {
            int total = 0;
            foreach (var band in OreDistribution.Bands)
            {
                int mat = (int)band.Ore;
                float volume = volumeByMaterial[mat];
                if (volume <= 0f) continue;
                total += Mathf.Max(0, Mathf.FloorToInt(accum[mat] + volume / TerrainGenerator.OreVolumePerItem));
            }
            return total;
        }
    }
}
