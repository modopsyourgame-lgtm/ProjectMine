using System.Collections;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>임시 자리표시 — 아래에서 설치물 12종 양성 테스트로 교체한다.</summary>
    public class MineInstallTests
    {
        [UnityTest]
        public IEnumerator 광산_윗면에_상자가_놓인다()
        {
            var go = new GameObject("Bootstrap");
            var bootstrap = go.AddComponent<GameBootstrap>();
            yield return null;
            bootstrap.Yard.enabled = false;
            Assert.IsTrue(bootstrap.Yard.CanInstallBox(new Vector3Int(30, 0, 22), out var why), why);
            Object.Destroy(go);
            yield return null;
        }
    }
}
