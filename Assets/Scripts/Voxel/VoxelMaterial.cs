using UnityEngine;

namespace ProjectMine.Voxel
{
    /// <summary>
    /// 청크 메쉬용 머티리얼 생성.
    /// 블록 색은 정점 색으로 굽혀 들어가므로 머티리얼은 종류별로 나눌 필요가 없다 (드로우콜 1개/청크).
    /// 텍스처는 SPEC 범위 밖이라 만들지 않는다.
    /// </summary>
    public static class VoxelMaterial
    {
        public const string ShaderName = "ProjectMine/VoxelUnlit";

        public static Material Create()
        {
            var shader = Shader.Find(ShaderName);
            if (shader == null)
            {
                Debug.LogWarning($"[VoxelMaterial] 셰이더 '{ShaderName}' 를 찾지 못해 URP Unlit 으로 대체한다. 블록 색 구분이 사라진다.");
                shader = Shader.Find("Universal Render Pipeline/Unlit");
            }
            return new Material(shader) { name = "VoxelMaterial" };
        }
    }
}
