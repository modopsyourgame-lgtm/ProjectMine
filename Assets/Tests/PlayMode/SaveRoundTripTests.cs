using System.Collections;
using System.IO;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Save;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// SPEC 10장 세이브를 실제 게임 상태로 왕복시킨다.
    /// 저장 → 상태를 망가뜨림 → 불러오기 → 원래대로 돌아왔는지.
    ///
    /// "저장하고 바로 불러오기" 만 하면 아무것도 안 해도 통과하므로,
    /// 불러오기 전에 반드시 상태를 다르게 바꿔 둔다.
    /// </summary>
    public class SaveRoundTripTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        string savePath;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;

            savePath = Path.Combine(Path.GetTempPath(),
                                    $"projectmine-roundtrip-{Random.Range(100000, 999999)}.json");

            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            bootstrap.PlayerController.enabled = false;
            bootstrap.Miner.enabled = false;
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;   // ESC 를 테스트가 직접 부른다
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            if (savePath != null && File.Exists(savePath)) File.Delete(savePath);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 저장하고_불러오면_굴착_지형이_그대로_돌아온다()
        {
            var world = bootstrap.World;

            // SurfaceWorld.Build 가 광산 입구 트렌치를 이미 복셀 월드에 파 놓았다.
            // 그것도 "생성 결과와의 차이" 라 델타에 들어간다. 불러오기는 Generate() 만 하고
            // SurfaceWorld.Build 를 다시 부르지 않으므로, 이 트렌치가 델타로 복원되지 않으면
            // 광산 입구가 메워져 버린다. 그래서 기준선을 먼저 재고 그 위에서 센다.
            int baseline = VoxelDelta.Encode(world, world.seed).ChangedBlocks;
            Assert.Greater(baseline, 0, "지상 트렌치가 델타에 안 잡힌다");

            // 트렌치에서 실제로 뚫려 있는 칸 하나를 찾아 둔다. 좌표를 눈대중으로 박으면
            // 경사로 모양이 바뀔 때 테스트가 엉뚱한 이유로 깨진다.
            var trenchHole = new Vector3Int(-1, 0, 0);
            for (int x = SurfaceWorld.TrenchStartX; x <= SurfaceWorld.TrenchEndX && trenchHole.x < 0; x++)
            for (int y = -1; y >= -SurfaceWorld.TrenchDepth && trenchHole.x < 0; y--)
                if (world.GetBlock(x, y, (int)SurfaceWorld.LaneZ) == BlockType.Air)
                    trenchHole = new Vector3Int(x, y, (int)SurfaceWorld.LaneZ);
            Assert.GreaterOrEqual(trenchHole.x, 0, "트렌치에서 뚫린 칸을 못 찾았다");

            // 청크를 여러 개 가로지르며 판다
            int dug = 0;
            for (int x = 5; x < 50; x++)
            for (int y = -8; y >= -9; y--)
                if (world.SetBlock(x, y, 25, BlockType.Air)) dug++;
            for (int y = -3; y >= -20; y--)
                if (world.SetBlock(33, y, 33, BlockType.Air)) dug++;
            world.FlushDirtyChunks();

            int solidAfterDig = world.CountSolid();
            var save = SaveSystem.Save(world, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath);
            Assert.IsTrue(save.Ok, save.Message);
            yield return null;

            // 저장한 뒤 더 판다. 불러오면 이 굴착은 없던 일이 되어야 한다.
            for (int x = 5; x < 40; x++)
                world.SetBlock(x, -12, 40, BlockType.Air);
            world.FlushDirtyChunks();
            Assert.AreNotEqual(solidAfterDig, world.CountSolid(), "추가 굴착이 반영되지 않았다");

            var load = SaveSystem.Load(world, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath);
            yield return null;

            Debug.Log($"[검증] 굴착 지형 왕복\n" +
                      $"        지상 트렌치(기준선) {baseline}칸 + 직접 판 {dug}칸 = {baseline + dug}칸\n" +
                      $"        저장 {save.Bytes:N0} 바이트 ({save.Milliseconds:0.0} ms)\n" +
                      $"        저장 후 추가 굴착 → 불러오기 → 되돌린 칸 {load.RestoredBlocks}개 ({load.Milliseconds:0.0} ms)\n" +
                      $"        고체 블록: 저장 시점 {solidAfterDig:N0} / 불러온 뒤 {world.CountSolid():N0}");

            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(baseline + dug, load.RestoredBlocks, "되돌린 칸 수가 바뀐 칸 수와 다르다");
            Assert.AreEqual(solidAfterDig, world.CountSolid(), "불러온 뒤 지형이 저장 시점과 다르다");

            // 판 자리는 비어 있고, 저장 후에 판 자리는 다시 막혀 있어야 한다
            Assert.AreEqual(BlockType.Air, world.GetBlock(20, -8, 25), "저장 시점에 판 자리가 메워졌다");
            Assert.AreNotEqual(BlockType.Air, world.GetBlock(20, -12, 40), "저장 후에 판 자리가 남아 있다");

            // 지상 트렌치도 살아 있어야 한다. 불러오기가 SurfaceWorld.Build 를 다시 부르지 않으므로
            // 이게 델타로 복원되지 않으면 광산 입구가 막힌다.
            Assert.AreEqual(BlockType.Air, world.GetBlock(trenchHole.x, trenchHole.y, trenchHole.z),
                            $"불러온 뒤 광산 입구 트렌치 {trenchHole} 가 메워졌다");
        }

        [UnityTest]
        public IEnumerator 인벤_소지금_부채_날짜_곡괭이가_그대로_돌아온다()
        {
            var inv = bootstrap.Inventory;
            var fin = bootstrap.Finances;
            var rack = bootstrap.Pickaxes;
            var clock = bootstrap.Clock;

            inv.Add(ItemType.CopperOre, 137);
            inv.Add(ItemType.IronOre, 42);
            inv.Add(ItemType.GoldDust, 9);
            fin.Earn(3456);
            fin.Repay(1200);
            clock.SkipToDay(37);
            rack.Add(PickaxeTier.Wood);
            rack.Add(PickaxeTier.Iron);
            rack.Equip(PickaxeTier.Wood);   // 철을 갖고 있지만 나무를 들고 있는 상태

            string invBefore = inv.ToString();
            int moneyBefore = fin.Money, debtBefore = fin.Debt;
            int daysBefore = clock.TotalDays;
            string dateBefore = clock.FormatDate();

            var save = SaveSystem.Save(bootstrap.World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, inv, fin, rack, clock, savePath);
            Assert.IsTrue(save.Ok, save.Message);
            yield return null;

            // 전부 다르게 만든다
            inv.Clear();
            inv.Add(ItemType.GoldOre, 5);
            fin.Earn(99999);
            clock.SkipToDay(100);
            rack.Add(PickaxeTier.Steel);

            var load = SaveSystem.Load(bootstrap.World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, inv, fin, rack, clock, savePath);
            yield return null;

            Debug.Log($"[검증] 인벤/소지금/부채/날짜/곡괭이 왕복\n" +
                      $"        인벤   저장 {invBefore}\n" +
                      $"               복원 {inv}\n" +
                      $"        소지금 {moneyBefore:N0} → (망침 {moneyBefore + 99999:N0}) → {fin.Money:N0}\n" +
                      $"        부채   {debtBefore:N0} → {fin.Debt:N0}\n" +
                      $"        날짜   {dateBefore}({daysBefore}일) → (망침 100일) → {clock.FormatDate()}({clock.TotalDays}일)\n" +
                      $"        곡괭이 나무={rack.Owns(PickaxeTier.Wood)} 철={rack.Owns(PickaxeTier.Iron)} " +
                      $"강철={rack.Owns(PickaxeTier.Steel)}, {rack}");

            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(invBefore, inv.ToString(), "인벤이 칸 단위로 복원되지 않았다");
            Assert.AreEqual(moneyBefore, fin.Money);
            Assert.AreEqual(debtBefore, fin.Debt);
            Assert.AreEqual(daysBefore, clock.TotalDays);
            Assert.AreEqual(dateBefore, clock.FormatDate());

            Assert.IsTrue(rack.Owns(PickaxeTier.Wood), "나무 곡괭이가 사라졌다");
            Assert.IsTrue(rack.Owns(PickaxeTier.Iron), "철 곡괭이가 사라졌다");
            Assert.IsFalse(rack.Owns(PickaxeTier.Steel), "저장 후에 산 강철이 남아 있다");
            Assert.AreEqual(PickaxeTier.Wood, rack.Equipped, "장착 상태가 복원되지 않았다");
        }

        [UnityTest]
        public IEnumerator 플레이어_위치와_시선이_그대로_돌아온다()
        {
            var player = bootstrap.PlayerController.transform;
            var cc = player.GetComponent<CharacterController>();
            cc.enabled = false;

            var spot = new Vector3(21.5f, -6.2f, 44.25f);
            player.position = spot;
            bootstrap.PlayerController.RestoreLook(213f, -27f);
            cc.enabled = true;
            yield return null;

            var save = SaveSystem.Save(bootstrap.World, player, bootstrap.PlayerController,
                                       bootstrap.Inventory, bootstrap.Finances,
                                       bootstrap.Pickaxes, bootstrap.Clock, savePath);
            Assert.IsTrue(save.Ok, save.Message);

            // 멀리 옮겨 둔다
            cc.enabled = false;
            player.position = new Vector3(-60f, 3f, 5f);
            bootstrap.PlayerController.RestoreLook(0f, 0f);
            cc.enabled = true;
            yield return null;

            SaveSystem.Load(bootstrap.World, player, bootstrap.PlayerController,
                            bootstrap.Inventory, bootstrap.Finances,
                            bootstrap.Pickaxes, bootstrap.Clock, savePath);
            yield return null;

            Debug.Log($"[검증] 플레이어 위치/시선 왕복\n" +
                      $"        저장 위치 {spot} / 시선 yaw 213 pitch -27\n" +
                      $"        복원 위치 {player.position} / yaw {player.eulerAngles.y:0.#} " +
                      $"pitch {bootstrap.PlayerController.Pitch:0.#}");

            Assert.AreEqual(spot.x, player.position.x, 0.01f, "x 가 다르다");
            Assert.AreEqual(spot.y, player.position.y, 0.01f, "y 가 다르다");
            Assert.AreEqual(spot.z, player.position.z, 0.01f, "z 가 다르다");
            Assert.AreEqual(213f, player.eulerAngles.y, 0.1f, "시선 좌우가 다르다");
            Assert.AreEqual(-27f, bootstrap.PlayerController.Pitch, 0.1f, "시선 상하가 다르다");
        }

        [UnityTest]
        public IEnumerator 버전이_다른_파일은_불러오기를_거부하고_상태를_건드리지_않는다()
        {
            bootstrap.Finances.Earn(777);
            bootstrap.Inventory.Add(ItemType.CopperOre, 12);
            bootstrap.World.SetBlock(10, -5, 10, BlockType.Air);
            bootstrap.World.FlushDirtyChunks();

            var save = SaveSystem.Save(bootstrap.World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath);
            Assert.IsTrue(save.Ok);

            // 파일의 버전만 미래 값으로 바꿔치기한다
            string json = File.ReadAllText(savePath);
            json = json.Replace($"\"version\": {SaveFormat.CurrentVersion}", "\"version\": 99");
            File.WriteAllText(savePath, json);

            int moneyBefore = bootstrap.Finances.Money;
            int solidBefore = bootstrap.World.CountSolid();
            string invBefore = bootstrap.Inventory.ToString();

            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("불러오기 거부"));
            var load = SaveSystem.Load(bootstrap.World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath);
            yield return null;

            Debug.Log($"[검증] 버전 99 파일 거부\n" +
                      $"        결과 {load.Status}: \"{load.Message}\"\n" +
                      $"        거부 후 소지금 {bootstrap.Finances.Money:N0}(이전 {moneyBefore:N0}), " +
                      $"고체 {bootstrap.World.CountSolid():N0}(이전 {solidBefore:N0}), 인벤 동일={invBefore == bootstrap.Inventory.ToString()}");

            Assert.AreEqual(LoadStatus.VersionMismatch, load.Status);
            Assert.AreEqual(moneyBefore, bootstrap.Finances.Money, "거부했는데 소지금이 바뀌었다");
            Assert.AreEqual(solidBefore, bootstrap.World.CountSolid(), "거부했는데 월드가 바뀌었다");
            Assert.AreEqual(invBefore, bootstrap.Inventory.ToString(), "거부했는데 인벤이 바뀌었다");
        }

        [UnityTest]
        public IEnumerator 하루가_끝나면_자동_저장된다()
        {
            // 자동 저장은 기본 경로에 쓴다. 테스트가 남긴 파일을 정리하기 위해 경로를 기억해 둔다.
            string defaultPath = SaveSystem.DefaultPath;
            bool existedBefore = File.Exists(defaultPath);
            string backup = existedBefore ? File.ReadAllText(defaultPath) : null;

            try
            {
                bootstrap.Pause.enabled = true;
                Assert.AreEqual(-1, bootstrap.Pause.LastAutoSaveDay, "아직 자동 저장이 일어나면 안 된다");

                // 하루 경계를 넘긴다
                bootstrap.Clock.Advance(GameClock.RealSecondsPerDay + 1f);
                yield return null;

                Debug.Log($"[검증] 하루 경과 자동 저장 — 저장된 날짜 {bootstrap.Pause.LastAutoSaveDay}일차, " +
                          $"파일 존재={File.Exists(defaultPath)}\n        {defaultPath}");

                Assert.AreEqual(1, bootstrap.Pause.LastAutoSaveDay, "하루가 끝났는데 자동 저장이 안 걸렸다");
                Assert.IsTrue(File.Exists(defaultPath), "자동 저장 파일이 만들어지지 않았다");
            }
            finally
            {
                if (backup != null) File.WriteAllText(defaultPath, backup);
                else if (File.Exists(defaultPath)) File.Delete(defaultPath);
            }
        }
    }

    /// <summary>ESC 메뉴가 실제로 뜨고, 열린 동안 게임이 멈추는지.</summary>
    public class PauseMenuTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;
            bootstrap.Cheats.enabled = false;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 메뉴가_열리면_이동과_굴착이_멈추고_시간이_선다()
        {
            var pause = bootstrap.Pause;
            var clock = bootstrap.Clock;

            Assert.IsFalse(pause.IsOpen, "시작부터 메뉴가 열려 있다");
            clock.Advance(30f);
            float before = clock.ElapsedGameSeconds;

            pause.Open();
            yield return null;
            yield return null;

            Debug.Log($"[검증] ESC 메뉴 열림\n" +
                      $"        이동={bootstrap.PlayerController.enabled} 굴착={bootstrap.Miner.enabled} " +
                      $"사금={bootstrap.Panning.enabled} 시계={clock.enabled}\n" +
                      $"        커서 잠금={Cursor.lockState}, 게임 시간 {before:0.0}초 → {clock.ElapsedGameSeconds:0.0}초");

            Assert.IsTrue(pause.IsOpen);
            Assert.IsFalse(bootstrap.PlayerController.enabled, "메뉴가 열렸는데 이동이 살아 있다");
            Assert.IsFalse(bootstrap.Miner.enabled, "메뉴가 열렸는데 굴착이 살아 있다");
            Assert.IsFalse(bootstrap.Panning.enabled, "메뉴가 열렸는데 사금이 살아 있다");
            Assert.IsFalse(clock.enabled, "메뉴가 열렸는데 시계가 돈다");
            Assert.AreEqual(before, clock.ElapsedGameSeconds, 0.001f, "메뉴가 열린 동안 게임 시간이 흘렀다");

            // 커서 잠금은 단언하지 않는다. -nographics 배치모드에는 창이 없어서
            // Cursor.lockState = Locked 가 먹지 않고 항상 None 으로 남는다.
            // 실제로 커서가 풀리는지는 사람이 확인할 항목이다 (로그로만 남긴다).

            pause.Close();
            yield return null;

            Debug.Log($"[검증] 계속하기 후 — 이동={bootstrap.PlayerController.enabled} " +
                      $"굴착={bootstrap.Miner.enabled} 시계={clock.enabled} 커서={Cursor.lockState}");

            Assert.IsFalse(pause.IsOpen);
            Assert.IsTrue(bootstrap.PlayerController.enabled, "메뉴를 닫았는데 이동이 안 돌아왔다");
            Assert.IsTrue(bootstrap.Miner.enabled);
            Assert.IsTrue(clock.enabled, "메뉴를 닫았는데 시계가 안 돌아왔다");
        }

        [UnityTest]
        public IEnumerator 메뉴_버튼을_실제로_클릭하면_저장되고_불러와진다()
        {
            // ExecuteEvents 는 EventSystem 을 건너뛰므로, 입력 경로도 함께 본다.
            Assert.IsTrue(EventSystem.current != null, "씬에 EventSystem 이 없다. 버튼 클릭이 동작하지 않는다");

            string defaultPath = SaveSystem.DefaultPath;
            bool existedBefore = File.Exists(defaultPath);
            string backup = existedBefore ? File.ReadAllText(defaultPath) : null;

            try
            {
                bootstrap.Finances.Earn(2500);
                bootstrap.Inventory.Add(ItemType.IronOre, 31);
                bootstrap.World.SetBlock(12, -7, 18, BlockType.Air);
                bootstrap.World.FlushDirtyChunks();

                bootstrap.Pause.Open();
                yield return null;

                Click(bootstrap.PauseMenu.SaveButton);
                yield return null;
                string afterSave = bootstrap.PauseMenu.StatusText;
                Assert.IsTrue(File.Exists(defaultPath), "저장 버튼을 눌렀는데 파일이 없다");

                // 상태를 망가뜨린 뒤 불러오기 버튼
                bootstrap.Finances.Earn(50000);
                bootstrap.Inventory.Clear();
                Click(bootstrap.PauseMenu.LoadButton);
                yield return null;

                Debug.Log($"[검증] ESC 메뉴 버튼 실제 클릭\n" +
                          $"        저장 후 표시: \"{afterSave}\"\n" +
                          $"        불러오기 후 표시: \"{bootstrap.PauseMenu.StatusText}\"\n" +
                          $"        소지금 2,500 → (망침 52,500) → {bootstrap.Finances.Money:N0}, 인벤 {bootstrap.Inventory}");

                Assert.AreEqual(2500, bootstrap.Finances.Money, "불러오기 버튼이 소지금을 되돌리지 못했다");
                Assert.AreEqual(31, bootstrap.Inventory.TotalCount(ItemType.IronOre), "인벤이 되돌아오지 않았다");
                StringAssert.Contains("저장했다", afterSave);

                // 계속하기 버튼이 메뉴를 닫는다
                Click(bootstrap.PauseMenu.ResumeButton);
                yield return null;
                Debug.Log($"[검증] 계속하기 버튼 클릭 → 메뉴 열림={bootstrap.Pause.IsOpen}");
                Assert.IsFalse(bootstrap.Pause.IsOpen, "계속하기를 눌렀는데 메뉴가 안 닫혔다");
            }
            finally
            {
                if (backup != null) File.WriteAllText(defaultPath, backup);
                else if (File.Exists(defaultPath)) File.Delete(defaultPath);
            }
        }

        [UnityTest]
        public IEnumerator 메뉴가_화면_레이캐스트로_실제로_눌린다()
        {
            bootstrap.Pause.Open();
            yield return null;
            yield return null;

            var button = bootstrap.PauseMenu.SaveButton;
            var rect = (RectTransform)button.transform;
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(null, rect.position);

            var data = new PointerEventData(EventSystem.current) { position = screen };
            var hits = new System.Collections.Generic.List<RaycastResult>();
            EventSystem.current.RaycastAll(data, hits);

            Debug.Log($"[검증] 저장 버튼 화면 좌표 {screen} 레이캐스트 결과 {hits.Count}건 " +
                      $"(화면 {Screen.width}x{Screen.height})\n" +
                      string.Join("\n", hits.ConvertAll(h => $"        {h.gameObject.name}  (정렬 {h.sortingOrder}, 깊이 {h.depth})")));

            Assert.Greater(hits.Count, 0, "저장 버튼 위치에 레이캐스트가 아무것도 못 맞혔다");
            Assert.IsTrue(hits[0].gameObject == button.gameObject
                          || hits[0].gameObject.transform.IsChildOf(button.transform),
                          $"맨 위에 잡힌 것이 저장 버튼이 아니다: {hits[0].gameObject.name}");
        }

        [UnityTest]
        public IEnumerator 저장_파일이_없으면_불러오기_버튼이_비활성이다()
        {
            string defaultPath = SaveSystem.DefaultPath;
            bool existedBefore = File.Exists(defaultPath);
            string backup = existedBefore ? File.ReadAllText(defaultPath) : null;
            if (existedBefore) File.Delete(defaultPath);

            try
            {
                bootstrap.Pause.Open();
                yield return null;

                bool disabled = !bootstrap.PauseMenu.LoadButton.interactable;
                Click(bootstrap.PauseMenu.SaveButton);
                yield return null;
                bool enabledAfterSave = bootstrap.PauseMenu.LoadButton.interactable;

                Debug.Log($"[검증] 불러오기 버튼 상태 — 파일 없을 때 비활성={disabled}, " +
                          $"저장 후 활성={enabledAfterSave}");

                Assert.IsTrue(disabled, "저장 파일이 없는데 불러오기를 누를 수 있다");
                Assert.IsTrue(enabledAfterSave, "저장했는데 불러오기가 여전히 비활성이다");
            }
            finally
            {
                if (backup != null) File.WriteAllText(defaultPath, backup);
                else if (File.Exists(defaultPath)) File.Delete(defaultPath);
            }
        }

        static void Click(UnityEngine.UI.Button button)
        {
            ExecuteEvents.Execute(button.gameObject,
                                  new PointerEventData(EventSystem.current),
                                  ExecuteEvents.pointerClickHandler);
        }
    }
}
