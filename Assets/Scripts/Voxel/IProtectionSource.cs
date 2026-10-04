using UnityEngine;

namespace ProjectMine.Voxel
{
    /// <summary>
    /// 굴착(<see cref="TerrainCarver"/>)과 평탄화가 **건드리면 안 되는 1m 칸**을 알려 주는 쪽 (B-2).
    ///
    /// 설치물이 서 있는 칸과 그 바로 아래 지지 칸(= <see cref="PlacementGround.OwnedSamples"/> 가 가리키는 표본 전부)은 보호된다.
    /// 구가 설치물에 걸치면 그 칸의 표본만 남기고 나머지만 깎인다 — 실수로 라인을 무너뜨리지 않게 하려는 것이다.
    /// 지우려면 철거 모드로 먼저 걷어야 한다. MachineYard 가 구현한다(진실 원천에서 즉석으로 계산 — 별도 색인을 증분 유지하지 않는다).
    /// </summary>
    public interface IProtectionSource
    {
        /// <summary>이 칸의 표본을 깎거나 다듬으면 안 되는가.</summary>
        bool IsCellProtected(Vector3Int cell);
    }
}
