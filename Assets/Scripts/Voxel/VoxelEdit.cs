using System.Collections.Generic;
using UnityEngine;

namespace ProjectMine.Voxel
{
    /// <summary>대량 굴착 유틸. 성능 측정과 테스트가 같은 경로를 쓰도록 한 곳에 모아둔다.</summary>
    public static class VoxelEdit
    {
        /// <summary>
        /// 직육면체 범위의 고체 블록을 전부 공기로 바꾼다. 메쉬 재생성은 하지 않는다
        /// (호출한 쪽이 FlushDirtyChunks 타이밍을 통제할 수 있게).
        /// </summary>
        /// <returns>실제로 제거된 블록 수</returns>
        public static int CarveBox(VoxelWorld world, Vector3Int min, Vector3Int size, List<Vector3Int> removed = null)
        {
            int count = 0;
            for (int y = 0; y < size.y; y++)
            for (int z = 0; z < size.z; z++)
            for (int x = 0; x < size.x; x++)
            {
                var p = new Vector3Int(min.x + x, min.y + y, min.z + z);
                if (!BlockDatabase.IsSolid(world.GetBlock(p))) continue;
                if (!world.SetBlock(p, BlockType.Air)) continue;
                removed?.Add(p);
                count++;
            }
            return count;
        }

        /// <summary>정확히 blockCount 개를 지우고 싶을 때 쓰는 5x?x5 기둥 굴착.</summary>
        public static int CarveColumn(VoxelWorld world, Vector3Int min, int blockCount, int width = 5, int depth = 5)
        {
            int layers = Mathf.CeilToInt(blockCount / (float)(width * depth));
            int removedTotal = 0;
            for (int y = 0; y < layers && removedTotal < blockCount; y++)
            for (int z = 0; z < depth && removedTotal < blockCount; z++)
            for (int x = 0; x < width && removedTotal < blockCount; x++)
            {
                var p = new Vector3Int(min.x + x, min.y - y, min.z + z);
                if (!BlockDatabase.IsSolid(world.GetBlock(p))) continue;
                if (world.SetBlock(p, BlockType.Air)) removedTotal++;
            }
            return removedTotal;
        }
    }
}
