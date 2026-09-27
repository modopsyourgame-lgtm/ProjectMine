using UnityEngine;

namespace ProjectMine.Voxel
{
    public struct VoxelHit
    {
        public Vector3Int Block;   // 맞은 블록 좌표
        public Vector3Int Normal;  // 맞은 면의 바깥 방향
        public BlockType Type;
        public float Distance;
    }

    /// <summary>
    /// 복셀 격자 전용 레이캐스트 (Amanatides &amp; Woo DDA).
    ///
    /// Physics.Raycast 로 청크 메쉬콜라이더를 때려도 되지만, 그러면
    ///  - 어떤 블록인지 역산해야 하고 (면 위 좌표라 부동소수 오차로 옆 블록을 집는다)
    ///  - 콜라이더 재생성 타이밍에 조준이 흔들린다.
    /// 격자를 직접 훑으면 항상 정확한 블록 좌표가 나온다.
    /// </summary>
    public static class VoxelRaycast
    {
        public static bool Raycast(VoxelWorld world, Vector3 origin, Vector3 direction, float maxDistance, out VoxelHit hit)
        {
            hit = default;
            if (direction.sqrMagnitude < 1e-8f) return false;
            direction.Normalize();

            var p = new Vector3Int(
                Mathf.FloorToInt(origin.x),
                Mathf.FloorToInt(origin.y),
                Mathf.FloorToInt(origin.z));

            var step = new Vector3Int(
                direction.x > 0 ? 1 : (direction.x < 0 ? -1 : 0),
                direction.y > 0 ? 1 : (direction.y < 0 ? -1 : 0),
                direction.z > 0 ? 1 : (direction.z < 0 ? -1 : 0));

            Vector3 tDelta = new Vector3(
                step.x == 0 ? float.PositiveInfinity : Mathf.Abs(1f / direction.x),
                step.y == 0 ? float.PositiveInfinity : Mathf.Abs(1f / direction.y),
                step.z == 0 ? float.PositiveInfinity : Mathf.Abs(1f / direction.z));

            Vector3 tMax = new Vector3(
                FirstBoundary(origin.x, p.x, step.x, direction.x),
                FirstBoundary(origin.y, p.y, step.y, direction.y),
                FirstBoundary(origin.z, p.z, step.z, direction.z));

            float t = 0f;
            Vector3Int normal = Vector3Int.zero;

            // 최대 거리 5m 정도만 쓰지만, 안전하게 반복 상한을 둔다.
            int guard = Mathf.CeilToInt(maxDistance) * 3 + 8;
            for (int i = 0; i < guard; i++)
            {
                BlockType type = world.GetBlock(p.x, p.y, p.z);
                if (BlockDatabase.IsSolid(type))
                {
                    hit = new VoxelHit { Block = p, Normal = normal, Type = type, Distance = t };
                    return true;
                }

                if (tMax.x < tMax.y && tMax.x < tMax.z)
                {
                    t = tMax.x; p.x += step.x; tMax.x += tDelta.x;
                    normal = new Vector3Int(-step.x, 0, 0);
                }
                else if (tMax.y < tMax.z)
                {
                    t = tMax.y; p.y += step.y; tMax.y += tDelta.y;
                    normal = new Vector3Int(0, -step.y, 0);
                }
                else
                {
                    t = tMax.z; p.z += step.z; tMax.z += tDelta.z;
                    normal = new Vector3Int(0, 0, -step.z);
                }

                if (t > maxDistance) return false;
            }
            return false;
        }

        static float FirstBoundary(float originComponent, int blockComponent, int step, float dirComponent)
        {
            if (step == 0) return float.PositiveInfinity;
            float boundary = step > 0 ? blockComponent + 1 : blockComponent;
            return (boundary - originComponent) / dirComponent;
        }
    }
}
