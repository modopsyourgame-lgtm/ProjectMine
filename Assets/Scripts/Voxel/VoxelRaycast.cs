using UnityEngine;

namespace ProjectMine.Voxel
{
    public struct VoxelHit
    {
        /// <summary>표면 위 맞은 점 (월드 좌표).</summary>
        public Vector3 Point;

        /// <summary>맞은 점의 표면 법선 (고체 바깥 = 공기 쪽, 길이 1). 시작점이 이미 고체 안이면 0 벡터.</summary>
        public Vector3 Normal;

        /// <summary>맞은 점 바로 안쪽 표본의 재질.</summary>
        public BlockType Type;

        public float Distance;

        /// <summary>
        /// 레거시 1m 칸 좌표 — 맞은 점 바로 안쪽(고체 쪽) 칸. 설치물 쪽 코드(B-2 대상)가 칸 단위로 조준을 읽는 호환용이다.
        /// 새 지형 코드(깎기·표시)는 <see cref="Point"/> 와 <see cref="Normal"/> 을 쓴다.
        /// </summary>
        public Vector3Int Block;

        /// <summary>레거시 칸 법선 — <see cref="Normal"/> 에서 절댓값이 가장 큰 축 하나만 남긴 ±1 벡터.</summary>
        public Vector3Int BlockNormal;
    }

    /// <summary>
    /// 밀도 장 직접 레이마칭. Physics.Raycast 를 쓰지 않는 이유는 옛 복셀 레이캐스트와 같다:
    ///  - 청크 콜라이더는 재생성 타이밍에 조준이 흔들린다 (깎는 순간 한 프레임 비어 있을 수 있다).
    ///  - 물리 레이는 지상 박스·상점·경사로·경계 벽까지 맞혀서, "지상은 굴착 대상이 아니다" 가 공짜로 지켜지던 성질이 깨진다.
    /// 밀도 장은 **맵 부피 안(x,z ∈ [0,64], y ∈ [-64, 0.5])** 만 본다 — 그 밖은 "맵 밖은 고체" 규칙이 있어서
    /// 제한 없이 마칭하면 지상 바닥이 조준된다.
    ///
    /// 0.1m 간격으로 보간 밀도를 훑다가 0.5 를 처음 넘는 구간을 이분법으로 좁힌다 (표본 간격 0.5m 라 0.1m 미만 특징은 없다).
    /// </summary>
    public static class VoxelRaycast
    {
        const float Step = 0.1f;
        const int Bisections = 10;

        public static bool Raycast(VoxelWorld world, Vector3 origin, Vector3 direction, float maxDistance, out VoxelHit hit)
        {
            hit = default;
            if (world == null || direction.sqrMagnitude < 1e-8f) return false;
            direction.Normalize();
            DensityField field = world.Field;

            // 이미 고체 안이면 거리 0, 법선 없음 (옛 DDA 와 같은 약속).
            if (Density(field, origin) >= 0.5f)
            {
                hit = new VoxelHit
                {
                    Point = origin, Normal = Vector3.zero, Distance = 0f,
                    Type = field.MaterialNear(origin),
                    Block = FloorToInt(origin), BlockNormal = Vector3Int.zero,
                };
                return true;
            }

            float lo = 0f;
            for (float t = Step; ; t += Step)
            {
                float hi = Mathf.Min(t, maxDistance);
                if (Density(field, origin + direction * hi) >= 0.5f)
                {
                    // [lo(공기), hi(고체)] 를 좁힌다.
                    for (int i = 0; i < Bisections; i++)
                    {
                        float mid = (lo + hi) * 0.5f;
                        if (Density(field, origin + direction * mid) >= 0.5f) hi = mid; else lo = mid;
                    }

                    Vector3 point = origin + direction * hi;
                    Vector3 normal = field.SurfaceNormal(point);
                    BlockType type = field.MaterialNear(point - normal * (WorldSettings.SampleSize * 0.3f));
                    Vector3Int axis = DominantAxis(normal);

                    hit = new VoxelHit
                    {
                        Point = point, Normal = normal, Type = type, Distance = hi,
                        BlockNormal = axis,
                        Block = new Vector3Int(
                            Mathf.FloorToInt(point.x - axis.x * 0.25f),
                            Mathf.FloorToInt(point.y - axis.y * 0.25f),
                            Mathf.FloorToInt(point.z - axis.z * 0.25f)),
                    };
                    return true;
                }

                lo = hi;
                if (hi >= maxDistance) return false;
            }
        }

        /// <summary>맵 부피 밖은 공기(0) — 지상 바닥이 조준되지 않게.</summary>
        static float Density(DensityField field, Vector3 p)
        {
            if (p.x < 0f || p.x > WorldSettings.SizeX || p.z < 0f || p.z > WorldSettings.SizeZ ||
                p.y < WorldSettings.MinY || p.y > 0.5f)
                return 0f;
            return field.Sample(p);
        }

        static Vector3Int FloorToInt(Vector3 p) =>
            new Vector3Int(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.y), Mathf.FloorToInt(p.z));

        static Vector3Int DominantAxis(Vector3 n)
        {
            float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
            if (ay >= ax && ay >= az) return new Vector3Int(0, n.y >= 0f ? 1 : -1, 0);
            if (ax >= az) return new Vector3Int(n.x >= 0f ? 1 : -1, 0, 0);
            return new Vector3Int(0, 0, n.z >= 0f ? 1 : -1);
        }
    }
}
