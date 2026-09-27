using System.Collections;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 지상 구조물 발자국 — 상점 건물 박스 안에는 레일·컨베이어·상자·레버·하역장을 놓을 수 없다 (2b 부터 있던 구멍).
    /// 건물 바로 옆·지상 평지·입구 경사로·웅덩이(레일만)는 그대로 놓인다.
    /// </summary>
    public class SurfaceFootprintTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        MachineYard Yard => bootstrap.Yard;
        RailNetwork Rails => bootstrap.Yard.Rails;
        ConveyorNetwork Net => bootstrap.Yard.Conveyors;
        Inventory Inv => bootstrap.Inventory;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;
            bootstrap.PlayerController.enabled = false;
            bootstrap.Miner.enabled = false;
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
            bootstrap.Yard.enabled = false;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        string Rail(Vector3Int c) { Rails.CanPlace(c, RailKind.Flat, Facing.East, out var r); return r ?? "ok"; }
        string Belt(Vector3Int c) { Net.CanPlace(c, out var r); return r ?? "ok"; }
        string Box(Vector3Int c) { Yard.CanInstallBox(c, out var r); return r ?? "ok"; }
        string Lever(Vector3Int c) { Yard.CanInstallLever(c, Facing.East, out var r); return r ?? "ok"; }
        string DockR(Vector3Int c) { Yard.CanInstallDock(c, Facing.East, out var r); return r ?? "ok"; }

        [UnityTest]
        public IEnumerator 상점_건물_안에는_아무것도_못_놓고_바로_옆_평지_경사로_웅덩이는_규칙대로다()
        {
            int z = (int)SurfaceWorld.LaneZ;
            int sx = (int)SurfaceWorld.ShopX;   // -70
            var inside = new[] { new Vector3Int(sx, 0, z), new Vector3Int(sx - 4, 0, z - 4), new Vector3Int(sx + 3, 0, z + 3) };   // 중심, 서남 모서리 칸, 동북 모서리 칸
            var eastDoor = new Vector3Int(sx + 4, 0, z);      // 박스 동쪽 면 바로 밖 (상점 문 앞)
            var westOut = new Vector3Int(sx - 5, 0, z);
            var northOut = new Vector3Int(sx, 0, z + 4);
            var plain = new Vector3Int(-40, 0, z);
            var pond = new Vector3Int((int)SurfaceWorld.ValleyX, 0, z);
            var rampCell = RailNetwork.SurfaceRampCell(5, z);

            var sb = new StringBuilder("[검증] 지상 구조물 발자국 (상점 박스 x -74~-66, z 27~35)" + System.Environment.NewLine);
            sb.AppendLine("        칸                     레일                      컨베이어                  상자                      레버                      하역장");
            void Row(string label, Vector3Int c) =>
                sb.AppendLine($"        {label,-20} {Rail(c),-25} {Belt(c),-25} {Box(c),-25} {Lever(c),-25} {DockR(c)}");
            foreach (var c in inside) Row($"안 {c}", c);
            Row($"동쪽 문 앞 {eastDoor}", eastDoor);
            Row($"서쪽 밖 {westOut}", westOut);
            Row($"북쪽 밖 {northOut}", northOut);
            Row($"평지 {plain}", plain);
            Row($"웅덩이 {pond}", pond);
            Row($"경사로 표면 {rampCell}", rampCell);
            Debug.Log(sb.ToString());

            foreach (var c in inside)
            {
                Assert.AreEqual("상점이 있는 칸이다", Rail(c), $"레일 {c}");
                Assert.AreEqual("상점이 있는 칸이다", Belt(c), $"컨베이어 {c}");
                Assert.AreEqual("상점이 있는 칸이다", Box(c), $"상자 {c}");
                Assert.AreEqual("상점이 있는 칸이다", Lever(c), $"레버 {c}");
                Assert.AreEqual("상점이 있는 칸이다", DockR(c), $"하역장 {c}");
            }
            foreach (var c in new[] { eastDoor, westOut, northOut, plain })
            {
                Assert.AreEqual("ok", Rail(c), $"레일 {c}");
                Assert.AreEqual("ok", Belt(c), $"컨베이어 {c}");
                Assert.AreEqual("ok", Box(c), $"상자 {c}");
            }
            Assert.AreEqual("ok", Rail(pond), "웅덩이 위 레일은 된다 (수레가 지나는 통로)");
            Assert.AreEqual(ConveyorNetwork.PondReason, Belt(pond), "웅덩이 위 컨베이어는 사유와 함께 거부");
            Assert.AreEqual(ConveyorNetwork.PondReason, Box(pond)); Assert.AreEqual(ConveyorNetwork.PondReason, Lever(pond)); Assert.AreEqual(ConveyorNetwork.PondReason, DockR(pond));
            Assert.AreEqual("ok", Rail(rampCell), "입구 경사로 표면 레일은 그대로");

            // 실제로 놓아 본다 — 안은 안 놓이고 문 앞은 놓인다
            Inv.Add(ItemType.Rail, 2); Inv.Add(ItemType.StorageBox, 2);
            bool railInside = Yard.PlaceRail(inside[0], RailKind.Flat, Facing.East);
            bool railDoor = Yard.PlaceRail(eastDoor, RailKind.Flat, Facing.East);
            var boxInside = Yard.InstallBox(inside[1]);
            var boxOut = Yard.InstallBox(westOut);
            Assert.IsFalse(railInside); Assert.IsTrue(railDoor);
            Assert.IsNull(boxInside); Assert.IsNotNull(boxOut);
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Rail)); Assert.AreEqual(1, Inv.TotalCount(ItemType.StorageBox));
            yield return null;
        }

        [UnityTest]
        public IEnumerator 구조물_판정은_상점_박스와_같은_상수를_쓴다()
        {
            // BuildShop: 중심 (ShopX, LaneZ), 크기 8 → 칸 중심이 박스 안이면 구조물
            int z = (int)SurfaceWorld.LaneZ; int sx = (int)SurfaceWorld.ShopX;
            var shop = bootstrap.Surface.ShopBuilding;
            var b = shop.GetComponent<Collider>().bounds;
            int hits = 0, total = 0, mismatches = 0;
            for (int x = sx - 6; x <= sx + 6; x++)
            for (int zz = z - 6; zz <= z + 6; zz++)
            {
                var c = new Vector3Int(x, 0, zz);
                bool byRule = SurfaceWorld.StructureAt(c) != null;
                bool byBounds = b.Contains(new Vector3(x + 0.5f, 0.5f, zz + 0.5f));
                total++; if (byRule) hits++; if (byRule != byBounds) mismatches++;
            }
            Debug.Log($"[검증] 구조물 판정 vs 상점 콜라이더 bounds {b.min}~{b.max}: 13x13 칸 중 구조물 {hits}개 (8x8=64 이어야), 어긋남 {mismatches}");
            Assert.AreEqual(64, hits); Assert.AreEqual(0, mismatches);
            yield return null;
        }
    }
}
