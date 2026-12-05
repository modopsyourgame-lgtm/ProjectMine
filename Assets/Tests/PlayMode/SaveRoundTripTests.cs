using System.Collections;
using System.IO;
using System.Linq;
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
            // 시간 복원 시험이 넘는 하루 경계도 실제 슬롯이나 직접 왕복할 표본 파일을 바꾸지 않는다.
            bootstrap.Pause.savePath = savePath + ".autosave";
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            if (savePath != null)
            {
                File.Delete(savePath);
                File.Delete(savePath + ".bak");
                File.Delete(savePath + ".autosave");
                File.Delete(savePath + ".autosave.bak");
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator 저장하고_불러오면_굴착_지형이_그대로_돌아온다()
        {
            var world = bootstrap.World;

            // B-1: 광산 입구 트렌치는 지형 생성(처음 상태)의 일부라 델타에 실리지 않는다 — 안 깎은 월드의 델타는 0 이다.
            // 그래도 "불러온 뒤 입구가 안 막힌다" 는 남겨야 한다 (불러오기는 Generate 만 하고 SurfaceWorld.Build 를 다시 안 부른다).
            Assert.AreEqual(0, VoxelDelta.Encode(world).ChangedSamples, "안 깎은 월드의 델타가 0 이 아니다 — 트렌치가 생성에서 빠졌다");
            float landingBefore = TerrainSurface(world, 13f, 31.5f);
            Assert.AreEqual(-SurfaceWorld.TrenchDepth, landingBefore, 0.02f, "착지면 높이");

            // 청크를 여러 개 가로지르며 구로 깎는다
            var carver = new TerrainCarver();
            var cr = new CarveResult();
            for (float x = 5f; x < 50f; x += 1f)
                for (int t = 0; t < 4; t++) carver.Carve(world, new Vector3(x, -8.5f, 25.3f), 0.8f, 3f, PickaxeTier.Wood, null, null, cr);
            for (float y = -3f; y > -20f; y -= 0.8f)
                for (int t = 0; t < 4; t++) carver.Carve(world, new Vector3(33.4f, y, 33.4f), 0.8f, 3f, PickaxeTier.Steel, null, null, cr);
            world.FlushDirtyChunks();

            double massAfterDig = world.Field.TotalMass();
            int changedAtSave = VoxelDelta.Encode(world).ChangedSamples;
            Assert.Greater(changedAtSave, 0);
            var save = SaveSystem.Save(world, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath);
            Assert.IsTrue(save.Ok, save.Message);
            yield return null;

            // 저장한 뒤 더 깎는다. 불러오면 이 굴착은 없던 일이 되어야 한다.
            for (float x = 5f; x < 40f; x += 1f)
                for (int t = 0; t < 4; t++) carver.Carve(world, new Vector3(x, -12.5f, 40.3f), 0.8f, 3f, PickaxeTier.Iron, null, null, cr);
            world.FlushDirtyChunks();
            Assert.Less(world.Field.TotalMass(), massAfterDig - 1.0, "추가 굴착이 반영되지 않았다");

            var load = SaveSystem.Load(world, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath);
            yield return null;

            Debug.Log($"[검증] 굴착 지형 왕복\n" +
                      $"        저장 시점 바뀐 표본 {changedAtSave:N0}개 (트렌치는 델타 밖)\n" +
                      $"        저장 {save.Bytes:N0} 바이트 ({save.Milliseconds:0.0} ms)\n" +
                      $"        저장 후 추가 굴착 → 불러오기 → 되돌린 표본 {load.RestoredSamples}개 ({load.Milliseconds:0.0} ms)\n" +
                      $"        밀도 질량: 저장 시점 {massAfterDig:0.000}m³ / 불러온 뒤 {world.Field.TotalMass():0.000}m³");

            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(changedAtSave, load.RestoredSamples, "되돌린 표본 수가 바뀐 표본 수와 다르다");
            Assert.AreEqual(massAfterDig, world.Field.TotalMass(), 1e-6, "불러온 뒤 지형이 저장 시점과 다르다");

            // 판 자리는 비어 있고, 저장 후에 판 자리는 다시 막혀 있어야 한다
            Assert.Less(world.Field.Sample(new Vector3(20.2f, -8.5f, 25.3f)), 0.5f, "저장 시점에 판 자리가 메워졌다");
            Assert.GreaterOrEqual(world.Field.Sample(new Vector3(20.2f, -12.5f, 40.3f)), 0.5f, "저장 후에 판 자리가 남아 있다");

            // 입구 트렌치도 살아 있어야 한다 (생성의 일부).
            Assert.AreEqual(landingBefore, TerrainSurface(world, 13f, 31.5f), 0.02f, "불러온 뒤 광산 입구 착지면이 달라졌다");
        }

        /// <summary>(x,z) 위에서 아래로 밀도 장을 마칭해 표면 높이. 못 맞히면 NaN.</summary>
        static float TerrainSurface(VoxelWorld world, float x, float z) =>
            VoxelRaycast.Raycast(world, new Vector3(x, 5f, z), Vector3.down, 80f, out var hit) ? hit.Point.y : float.NaN;

        SaveReport SaveNow() =>
            SaveSystem.Save(bootstrap.World, bootstrap.PlayerController.transform, bootstrap.PlayerController, bootstrap.Inventory,
                            bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, bootstrap.Cart, bootstrap.Yard, bootstrap.Hotbar);

        LoadReport LoadNow() =>
            SaveSystem.Load(bootstrap.World, bootstrap.PlayerController.transform, bootstrap.PlayerController, bootstrap.Inventory,
                            bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, bootstrap.Cart, bootstrap.Yard, bootstrap.Hotbar);

        // ── B-2 v15: 재질 변화분 ─────────────────────────────────────────

        [UnityTest]
        public IEnumerator 평탄화한_바닥과_바뀐_재질이_저장하고_불러오면_밀도와_재질이_전수_그대로_돌아온다()
        {
            var world = bootstrap.World;

            // 처음 상태와 다른 재질(규암)로 채운 평탄화 바닥 + 굴착 + 재질만 바꾼 상자.
            SaveStage.Room(world, 30, 30, 4, 4, -8, BlockType.Quartzite);
            SaveStage.FillMaterial(world, new Vector3(10.2f, -14.7f, 10.2f), new Vector3(13.7f, -12.2f, 13.7f), BlockType.Quartzite);
            SaveStage.Dig(world, new Vector3(20.3f, -6.5f, 20.3f));
            world.FlushDirtyChunks();

            var density = (ushort[])world.Field.Density.Clone();
            var material = (byte[])world.Field.Material.Clone();
            var encodedBefore = VoxelDelta.Encode(world);
            Assert.Greater(encodedBefore.ChangedSamples, 0, "무대가 밀도를 안 바꿨다");
            Assert.Greater(encodedBefore.ChangedMaterialSamples, 0, "무대가 재질을 안 바꿨다 — 이 테스트가 재질 채널을 못 시험한다");

            var save = SaveNow();
            Assert.IsTrue(save.Ok, save.Message);
            Assert.AreEqual(encodedBefore.ChangedMaterialSamples, save.ChangedMaterialSamples);
            yield return null;

            // 망친다: 평탄화 바닥을 되파고(밀도), 재질을 전부 다른 값으로 덮는다.
            SaveStage.Dig(world, new Vector3(31.5f, -8.3f, 31.5f), 1.4f);
            SaveStage.FillMaterial(world, new Vector3(30.2f, -9.7f, 30.2f), new Vector3(33.7f, -8.3f, 33.7f), BlockType.Dirt);
            SaveStage.FillMaterial(world, new Vector3(10.2f, -14.7f, 10.2f), new Vector3(13.7f, -12.2f, 13.7f), BlockType.Dirt);
            world.FlushDirtyChunks();
            Assert.IsFalse(density.SequenceEqual(world.Field.Density), "망치기가 밀도를 안 바꿨다");
            Assert.IsFalse(material.SequenceEqual(world.Field.Material), "망치기가 재질을 안 바꿨다");

            var load = LoadNow();
            yield return null;

            Debug.Log($"[검증] 평탄화 바닥 + 재질 왕복 (v{SaveFormat.CurrentVersion})\n" +
                      $"        저장 시점 밀도 델타 {encodedBefore.ChangedSamples:N0}표본, 재질 델타 {encodedBefore.ChangedMaterialSamples:N0}표본 → " +
                      $"불러오기 되돌린 밀도 {load.RestoredSamples:N0} / 재질 {load.RestoredMaterialSamples:N0}표본, 저장 {save.Bytes:N0}B");
            Assert.IsTrue(load.Ok, load.Message);
            Assert.IsTrue(density.SequenceEqual(world.Field.Density), "불러온 뒤 밀도가 저장 시점과 다르다");
            Assert.IsTrue(material.SequenceEqual(world.Field.Material), "불러온 뒤 재질이 저장 시점과 다르다");

            // 불러온 월드를 다시 인코딩해도 같은 바이트 — 처음 상태 스냅샷이 델타를 얹기 전에 찍힌다.
            var encodedAfter = VoxelDelta.Encode(world);
            CollectionAssert.AreEqual(encodedBefore.Bytes, encodedAfter.Bytes, "다시 인코딩한 밀도 구간이 다르다");
            CollectionAssert.AreEqual(encodedBefore.MaterialBytes, encodedAfter.MaterialBytes, "다시 인코딩한 재질 구간이 다르다");

            // 복원된 바닥이 설치 판정(평평·단단·비어 있음)을 넘고 지지 칸 재질이 복원됐다.
            for (int z = 30; z < 34; z++)
            for (int x = 30; x < 34; x++)
            {
                var cell = new Vector3Int(x, -8, z);
                Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(world.Field, cell, out float dev), $"{cell} 복원된 바닥 (어긋남 {dev:0.0000}m)");
                Assert.AreEqual(4, PlacementGround.CountSupportMaterial(world.Field, cell, BlockType.Quartzite), $"{cell} 지지 칸 재질이 복원되지 않았다");
            }
        }

        [UnityTest]
        public IEnumerator 재질만_바뀐_월드는_밀도_델타_없이_재질만_저장하고_불러오면_돌아온다()
        {
            var world = bootstrap.World;
            SaveStage.FillMaterial(world, new Vector3(40.2f, -9.7f, 40.2f), new Vector3(46.7f, -5.2f, 46.7f), BlockType.Quartzite);
            world.FlushDirtyChunks();

            var delta = VoxelDelta.Encode(world);
            Assert.AreEqual(0, delta.ChangedSamples, "재질만 바꿨는데 밀도 델타가 생겼다");
            Assert.Greater(delta.ChangedMaterialSamples, 0);
            var density = (ushort[])world.Field.Density.Clone();
            var material = (byte[])world.Field.Material.Clone();

            var save = SaveNow();
            Assert.IsTrue(save.Ok, save.Message);
            yield return null;

            SaveStage.FillMaterial(world, new Vector3(40.2f, -9.7f, 40.2f), new Vector3(46.7f, -5.2f, 46.7f), BlockType.Dirt);
            Assert.IsFalse(material.SequenceEqual(world.Field.Material));

            var load = LoadNow();
            yield return null;

            Debug.Log($"[검증] 재질만 바뀐 월드 왕복 — 재질 {delta.ChangedMaterialSamples}표본, 밀도 델타 0, 되돌린 재질 {load.RestoredMaterialSamples}표본");
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(delta.ChangedMaterialSamples, load.RestoredMaterialSamples);
            Assert.AreEqual(0, load.RestoredSamples, "재질만 바뀐 파일이 밀도 표본을 되돌렸다");
            Assert.IsTrue(density.SequenceEqual(world.Field.Density));
            Assert.IsTrue(material.SequenceEqual(world.Field.Material), "불러온 뒤 재질이 저장 시점과 다르다");
        }

        [UnityTest]
        public IEnumerator 재질_구간이_손상된_파일은_불러오기를_거부하고_월드와_상태를_건드리지_않는다()
        {
            var world = bootstrap.World;
            SaveStage.Room(world, 30, 30, 2, 2, -8, BlockType.Quartzite);
            world.FlushDirtyChunks();
            bootstrap.Finances.Earn(321);
            bootstrap.Inventory.Add(ItemType.IronOre, 17);

            Assert.IsTrue(SaveNow().Ok);
            Assert.IsTrue(SaveSystem.Read(out var file, savePath).Ok);
            Assert.IsNotEmpty(file.materialDelta, "무대가 재질 델타를 안 만들었다");
            file.materialDelta = System.Convert.ToBase64String(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });   // GZip 이 아니다
            File.WriteAllText(savePath, JsonUtility.ToJson(file, prettyPrint: true));

            // 저장 뒤에 상태를 바꿔 둔다 — 거부되면 이 상태가 그대로여야 한다.
            bootstrap.Finances.Earn(1000);
            bootstrap.Inventory.Add(ItemType.GoldOre, 5);
            SaveStage.Dig(world, new Vector3(50.5f, -8.5f, 50.5f));
            world.FlushDirtyChunks();
            int money = bootstrap.Finances.Money;
            string inventory = bootstrap.Inventory.ToString();
            int revision = world.Revision;
            var density = (ushort[])world.Field.Density.Clone();
            var material = (byte[])world.Field.Material.Clone();

            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("지형 델타가 손상됐다"));
            var load = LoadNow();
            yield return null;

            Debug.Log($"[검증] 손상된 재질 구간 불러오기 → {load.Status}: \"{load.Message}\"");
            Assert.AreEqual(LoadStatus.Corrupt, load.Status);
            Assert.AreEqual(money, bootstrap.Finances.Money, "거부했는데 소지금이 바뀌었다");
            Assert.AreEqual(inventory, bootstrap.Inventory.ToString(), "거부했는데 인벤이 바뀌었다");
            Assert.AreEqual(revision, world.Revision, "거부했는데 월드가 다시 생성됐다");
            Assert.IsTrue(density.SequenceEqual(world.Field.Density), "거부했는데 밀도가 바뀌었다");
            Assert.IsTrue(material.SequenceEqual(world.Field.Material), "거부했는데 재질이 바뀌었다");
        }

        [UnityTest]
        public IEnumerator 불러온_직후_스윕이_평탄화한_바닥_위_컨베이어와_레일을_걷어내지_않는다()
        {
            // 복원 순서(지형 밀도+재질 → 광맥 표 → 인벤 → 설치물)와 "복원은 판정을 안 하고 스윕이 유일한 판정" 의 안전을 본다.
            // Yard 가 켜져 있어 프레임을 넘기면 0.25초 스윕이 돈다 — 지형을 망친 뒤 Load 까지 yield 없이 간다.
            var world = bootstrap.World;
            var yard = bootstrap.Yard;

            SaveStage.Room(world, 28, 28, 6, 4, -8, BlockType.Quartzite);
            world.FlushDirtyChunks();

            var belts = new[] { new Vector3Int(28, -8, 29), new Vector3Int(29, -8, 29), new Vector3Int(30, -8, 29), new Vector3Int(31, -8, 29) };
            var rails = new[] { new Vector3Int(28, -8, 31), new Vector3Int(29, -8, 31) };
            foreach (var c in belts)
            {
                Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(world.Field, c), $"{c} 무대 바닥이 설치 판정을 못 넘는다");
                Assert.GreaterOrEqual(yard.Conveyors.Place(c, ConveyorKind.Straight, Facing.East, true), 0, $"무대: {c} 컨베이어");
            }
            foreach (var c in rails)
                Assert.IsTrue(yard.Rails.Place(c, RailKind.Flat, Facing.East), $"무대: {c} 레일");

            string inventoryBefore = bootstrap.Inventory.ToString();
            Assert.IsTrue(SaveNow().Ok);

            // 망친다: 설치물 아래 바닥(지지 칸)을 걷어낸다. 이대로 한 프레임이 지나면 스윕이 벨트·레일을 회수한다.
            foreach (var c in belts.Concat(rails)) SaveStage.ClearSupport(world, c);
            foreach (var c in belts.Concat(rails)) Assert.IsFalse(PlacementGround.SweepOk(world.Field, c), $"{c} 바닥이 안 걷혔다 — 무대가 아무것도 시험하지 못한다");

            var load = LoadNow();
            Assert.IsTrue(load.Ok, load.Message);

            // 복원 직후: 바닥이 돌아왔고(필드만 읽는 판정), 스윕을 두 번 명시적으로 굴려도 그대로다.
            foreach (var c in belts.Concat(rails)) Assert.IsTrue(PlacementGround.SweepOk(world.Field, c), $"{c} 복원된 바닥이 지지 판정을 못 넘는다");
            yard.Step(0.3f);
            yard.Step(0.3f);
            Assert.AreEqual(0, yard.SweepConveyorSupports(), "복원 직후 스윕이 컨베이어를 걷어냈다");
            Assert.AreEqual(0, yard.SweepRailSupports(), "복원 직후 스윕이 레일을 걷어냈다");
            yield return null;
            yield return null;   // 자연 프레임 스윕도

            Debug.Log($"[검증] 불러온 직후 스윕 — 컨베이어 {yard.Conveyors.Count}/{belts.Length}, 레일 {yard.Rails.Count}/{rails.Length}, 보류 {yard.DeferredConveyors}, " +
                      $"인벤 동일={inventoryBefore == bootstrap.Inventory.ToString()}");
            Assert.AreEqual(belts.Length, yard.Conveyors.Count);
            Assert.AreEqual(rails.Length, yard.Rails.Count);
            foreach (var c in belts) Assert.IsTrue(yard.Conveyors.Has(c), $"{c} 컨베이어가 사라졌다");
            foreach (var c in rails) Assert.IsTrue(yard.Rails.Has(c), $"{c} 레일이 사라졌다");
            Assert.AreEqual(0, yard.DeferredConveyors);
            Assert.AreEqual(inventoryBefore, bootstrap.Inventory.ToString(), "스윕이 설치물을 인벤으로 회수했다");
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
            SaveStage.Dig(bootstrap.World, new Vector3(10.5f, -5.5f, 10.5f));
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
            int solidBefore = bootstrap.World.Field.CountSolidSamples();
            string invBefore = bootstrap.Inventory.ToString();

            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("불러오기 거부"));
            var load = SaveSystem.Load(bootstrap.World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath);
            yield return null;

            Debug.Log($"[검증] 버전 99 파일 거부\n" +
                      $"        결과 {load.Status}: \"{load.Message}\"\n" +
                      $"        거부 후 소지금 {bootstrap.Finances.Money:N0}(이전 {moneyBefore:N0}), " +
                      $"고체 표본 {bootstrap.World.Field.CountSolidSamples():N0}(이전 {solidBefore:N0}), 인벤 동일={invBefore == bootstrap.Inventory.ToString()}");

            Assert.AreEqual(LoadStatus.VersionMismatch, load.Status);
            Assert.AreEqual(moneyBefore, bootstrap.Finances.Money, "거부했는데 소지금이 바뀌었다");
            Assert.AreEqual(solidBefore, bootstrap.World.Field.CountSolidSamples(), "거부했는데 월드가 바뀌었다");
            Assert.AreEqual(invBefore, bootstrap.Inventory.ToString(), "거부했는데 인벤이 바뀌었다");
        }

        [UnityTest]
        public IEnumerator 하루가_끝나면_자동_저장된다()
        {
            string autoSavePath = bootstrap.Pause.savePath;
            bootstrap.Pause.enabled = true;
            Assert.AreEqual(-1, bootstrap.Pause.LastAutoSaveDay, "아직 자동 저장이 일어나면 안 된다");
            bootstrap.Clock.Advance(GameClock.RealSecondsPerDay + 1f);
            yield return null;

            Debug.Log($"[검증] 하루 경과 자동 저장 — 저장된 날짜 {bootstrap.Pause.LastAutoSaveDay}일차, " +
                      $"파일 존재={File.Exists(autoSavePath)}\n        {autoSavePath}");

            Assert.AreEqual(1, bootstrap.Pause.LastAutoSaveDay, "하루가 끝났는데 자동 저장이 안 걸렸다");
            Assert.IsTrue(File.Exists(autoSavePath), "자동 저장 파일이 만들어지지 않았다");
        }
    }

    public class SaveStartupTests
    {
        string directory;
        string path;
        GameBootstrap bootstrap;

        [SetUp]
        public void Setup()
        {
            directory = Path.Combine(Path.GetTempPath(), "ProjectMine-save-startup-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            path = Path.Combine(directory, SaveFormat.FileName);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (bootstrap != null) Object.Destroy(bootstrap.gameObject);
            yield return null;
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }

        void StartGame(bool autoLoad = true)
        {
            var root = new GameObject("Bootstrap");
            root.SetActive(false);
            bootstrap = root.AddComponent<GameBootstrap>();
            bootstrap.SavePath = path;
            bootstrap.loadSaveOnStartup = autoLoad;
            root.SetActive(true);
        }

        [UnityTest]
        public IEnumerator 시작할_때_이전_월드와_플레이어를_복원한다()
        {
            StartGame(autoLoad: false);
            bootstrap.Finances.Earn(2500);
            bootstrap.Inventory.Add(ItemType.IronOre, 31);
            bootstrap.Clock.RestoreElapsed(387f);
            var point = new Vector3(12.5f, -7.5f, 18.5f);
            SaveStage.Dig(bootstrap.World, point);
            int solid = bootstrap.World.Field.CountSolidSamples();
            Assert.IsTrue(bootstrap.Pause.DoSave().Ok);
            Object.Destroy(bootstrap.gameObject);
            yield return null;

            StartGame();

            Assert.AreEqual(2500, bootstrap.Finances.Money);
            Assert.AreEqual(31, bootstrap.Inventory.TotalCount(ItemType.IronOre));
            Assert.AreEqual(387f, bootstrap.Clock.ElapsedGameSeconds);
            Assert.AreEqual(solid, bootstrap.World.Field.CountSolidSamples());
            Assert.AreEqual(-1, bootstrap.Pause.LastAutoSaveDay);
        }

        [Test]
        public void 카메라_거리가_없는_v17을_차종별_기본값으로_시작한다()
        {
            File.WriteAllText(path, "{\"version\":17,\"economy\":{\"money\":7300}}");
            Assert.IsTrue(SaveSystem.Read(out var file, path).Ok);
            Assert.AreEqual(17, file.version);

            StartGame();

            Assert.AreEqual(7300, bootstrap.Finances.Money);
            foreach (VehicleKind kind in System.Enum.GetValues(typeof(VehicleKind)))
                Assert.AreEqual(VehicleSpec.CameraDistances(kind).Default, bootstrap.Vehicles.CameraDistance(kind));
            Assert.IsTrue(bootstrap.Pause.DoSave().Ok);
            Assert.IsTrue(SaveSystem.Read(out var upgraded, path).Ok);
            Assert.AreEqual(SaveFormat.CurrentVersion, upgraded.version);
            Assert.AreEqual(VehicleSpec.KindCount, upgraded.vehicleCameraDistances.Length);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void 겹친_설치물에서_복원하지_못한_물품을_인벤이나_금고에_보존한다(bool fullInventory)
        {
            var saved = new SaveFile { version = SaveFormat.CurrentVersion, seed = VoxelWorld.DefaultSeed };
            if (fullInventory)
            {
                saved.inventory.slotTypes = Enumerable.Repeat((int)ItemType.CopperOre, Inventory.PlayerSlotCount).ToArray();
                saved.inventory.slotCounts = Enumerable.Repeat(Inventory.StackSize, Inventory.PlayerSlotCount).ToArray();
            }
            saved.machines.extractors = new[]
            {
                new ExtractorSave { veinX = -200, veinType = (int)BlockType.CopperVein },
                new ExtractorSave { veinX = -200, veinType = (int)BlockType.CopperVein, itemType = (int)ItemType.CopperOre, itemCount = 7 },
            };
            saved.machines.boxes = new[]
            {
                new BoxSave { cellX = -30, cellZ = 35 },
                new BoxSave { cellX = -30, cellZ = 35, slotTypes = new[] { (int)ItemType.IronOre }, slotCounts = new[] { 9 } },
            };
            saved.machines.conveyors = new[]
            {
                new ConveyorSave { cellX = -28, cellZ = 35, facing = 1 },
                new ConveyorSave { cellX = -28, cellZ = 35, facing = 1, itemType = (int)ItemType.GoldOre },
            };
            File.WriteAllText(path, JsonUtility.ToJson(saved));
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("복원한 추출기의 광맥"));

            StartGame();

            var vaults = bootstrap.Yard.BoxesNear(bootstrap.Surface.ShopDoor, SaveSystem.RecoveryShopRadius);
            int Count(ItemType type) => fullInventory ? vaults.Sum(box => box.Inventory.TotalCount(type))
                : bootstrap.Inventory.TotalCount(type);
            Assert.AreEqual(7, Count(ItemType.CopperOre));
            Assert.AreEqual(9, Count(ItemType.IronOre));
            Assert.AreEqual(1, Count(ItemType.GoldOre));
            Assert.AreEqual(1, Count(ItemType.StorageBox));
            Assert.AreEqual(1, bootstrap.Yard.Conveyors.Count);
        }

        [Test]
        public void 세이브가_없으면_새_게임으로_시작한다()
        {
            StartGame();

            Assert.AreEqual(Finances.StartingMoney, bootstrap.Finances.Money);
            Assert.AreEqual(0f, bootstrap.Clock.ElapsedGameSeconds);
            Assert.AreEqual(bootstrap.Surface.PlayerSpawn, bootstrap.PlayerController.transform.position);
            Assert.IsEmpty(bootstrap.Hud.SaveNotice);
            Assert.IsFalse(File.Exists(path));
        }

        [TestCase("손상", "손상")]
        [TestCase("버전", "버전")]
        [TestCase("지문", "지문 불일치")]
        public void 거부된_파일은_원본을_보존하고_HUD에_이유를_알린다(string problem, string expectedNotice)
        {
            var save = new SaveFile { version = SaveFormat.CurrentVersion, terrainFingerprint = "rejected" };
            save.economy.money = 9999;
            if (problem == "버전") save.version = SaveFormat.MinimumReadableVersion - 1;
            string original = problem == "손상" ? "{ broken save" : JsonUtility.ToJson(save);
            File.WriteAllText(path, original);
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("불러오기 거부"));

            StartGame();

            Assert.AreEqual(Finances.StartingMoney, bootstrap.Finances.Money);
            Assert.IsFalse(File.Exists(path));
            string archived = Directory.GetFiles(directory, "save01-density.rejected-*.json").Single();
            Assert.AreEqual(original, File.ReadAllText(archived));
            StringAssert.Contains(expectedNotice, bootstrap.Hud.SaveNotice);
            bootstrap.Clock.Advance(GameClock.RealSecondsPerDay + 1f);
            Assert.IsTrue(File.Exists(path));
            Assert.AreEqual(original, File.ReadAllText(archived));
        }

        [Test]
        public void 보존하지_못한_세이브에는_자동과_수동_저장을_모두_막는다()
        {
            const string original = "{ broken save";
            File.WriteAllText(path, original);
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("불러오기 거부"));
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("파일 보존 실패"));
                StartGame();
                StringAssert.Contains("저장을 중지했다", bootstrap.Hud.SaveNotice);
            }

            bootstrap.Clock.Advance(GameClock.RealSecondsPerDay + 1f);
            Assert.AreEqual(-1, bootstrap.Pause.LastAutoSaveDay);
            Assert.IsFalse(bootstrap.Pause.DoSave().Ok);
            Assert.AreEqual(original, File.ReadAllText(path));
        }

        [Test]
        public void 첫_하루_경계_자동_저장에는_시작할_때_복원한_진행이_실린다()
        {
            var saved = new SaveFile { version = SaveFormat.CurrentVersion };
            saved.economy.money = 7200;
            saved.economy.elapsedGameSeconds = GameClock.RealSecondsPerDay - 0.1f;
            saved.inventory.slotTypes = new[] { (int)ItemType.CopperOre };
            saved.inventory.slotCounts = new[] { 12 };
            File.WriteAllText(path, JsonUtility.ToJson(saved));

            StartGame();

            Assert.AreEqual(-1, bootstrap.Pause.LastAutoSaveDay);
            Assert.AreEqual(saved.economy.elapsedGameSeconds, bootstrap.Clock.ElapsedGameSeconds);
            bootstrap.Clock.Advance(0.5f);
            Assert.AreEqual(1, bootstrap.Pause.LastAutoSaveDay);
            Assert.IsTrue(SaveSystem.Read(out var current, path).Ok);
            Assert.AreEqual(7200, current.economy.money);
            Assert.AreEqual(12, current.inventory.slotCounts[0]);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void 본_파일이_깨지면_백업을_복원하고_손상본은_보존한다(bool autoLoad)
        {
            var saved = new SaveFile { version = SaveFormat.CurrentVersion };
            saved.economy.money = 7200;
            File.WriteAllText(path + ".bak", JsonUtility.ToJson(saved));
            const string corrupt = "{ broken primary";
            File.WriteAllText(path, corrupt);

            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("불러오기 거부"));
            StartGame(autoLoad);
            if (!autoLoad) Assert.IsTrue(bootstrap.Pause.DoLoad().Ok);

            Assert.AreEqual(7200, bootstrap.Finances.Money);
            Assert.IsFalse(File.Exists(path));
            Assert.AreEqual(corrupt, File.ReadAllText(Directory.GetFiles(directory, "save01-density.rejected-*.json").Single()));
            StringAssert.Contains("백업(.bak)에서 복원했다", bootstrap.Hud.SaveNotice);
            Assert.IsTrue(bootstrap.Pause.DoSave().Ok);
            Assert.IsTrue(SaveSystem.Read(out var backup, path + ".bak").Ok);
            Assert.AreEqual(7200, backup.economy.money);
        }

        [Test]
        public void 본_파일이_없고_백업만_있어도_시작할_때_이어진다()
        {
            var saved = new SaveFile { version = SaveFormat.CurrentVersion };
            saved.economy.money = 7200;
            File.WriteAllText(path + ".bak", JsonUtility.ToJson(saved));

            StartGame();

            Assert.AreEqual(7200, bootstrap.Finances.Money);
            StringAssert.Contains("백업(.bak)에서 복원했다", bootstrap.Hud.SaveNotice);
            Assert.IsTrue(bootstrap.Pause.Open());
            Assert.IsTrue(bootstrap.PauseMenu.LoadButton.interactable);
        }

        [Test]
        public void 알_수_없는_열거값은_해당_항목만_건너뛰고_정상_아이템은_보존한다()
        {
            var saved = new SaveFile { version = SaveFormat.CurrentVersion, seed = VoxelWorld.DefaultSeed };
            saved.inventory.slotTypes = new[] { 257, 19, (int)ItemType.IronOre };
            saved.inventory.slotCounts = new[] { 80, 90, 7 };
            saved.machines.conveyors = new[]
            {
                new ConveyorSave { cellX = -30, cellZ = 35, kind = 256, facing = 1, itemType = (int)ItemType.CopperOre },
                new ConveyorSave { cellX = -29, cellZ = 35, kind = 1, facing = -1, itemType = (int)ItemType.IronOre },
                new ConveyorSave { cellX = -28, cellZ = 35, kind = 0, facing = 1, itemType = (int)ItemType.GoldOre },
                new ConveyorSave { cellX = -27, cellZ = 35, kind = 0, facing = 1, itemType = 257 },
            };
            saved.machines.rails = new[]
            {
                new RailSave { cellX = -30, cellZ = 39, kind = 257, facing = 1 },
                new RailSave { cellX = -29, cellZ = 39, kind = 1, facing = 256 },
                new RailSave { cellX = -28, cellZ = 39, kind = 0, facing = 1 },
            };
            saved.machines.unloaders = new[] { new UnloaderSave { cellX = -30, cellZ = 36, facing = 6 } };
            File.WriteAllText(path, JsonUtility.ToJson(saved));

            var expectedWarnings = new[] { "아이템 종류 257", "아이템 종류 19", "컨베이어.*종류 256", "컨베이어.*방향 -1",
                "컨베이어의 아이템 종류 257", "레일.*종류 257", "레일.*방향 256", "언로더 방향 6" };
            foreach (string warning in expectedWarnings) LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(warning));
            StartGame();

            Assert.AreEqual(0, bootstrap.Inventory.TotalCount((ItemType)19));
            Assert.AreEqual(ItemType.IronOre, bootstrap.Inventory.GetSlot(2).Type);
            Assert.AreEqual(8, bootstrap.Inventory.TotalCount(ItemType.IronOre), "정상 인벤 7개 + 알 수 있는 벨트 화물 1개");
            Assert.AreEqual(1, bootstrap.Inventory.TotalCount(ItemType.CopperOre), "알 수 있는 벨트 화물만 남는다");
            Assert.AreEqual(1, bootstrap.Inventory.TotalCount(ItemType.ConveyorTurnLeft));
            Assert.AreEqual(1, bootstrap.Inventory.TotalCount(ItemType.RailRamp));
            Assert.AreEqual(1, bootstrap.Inventory.TotalCount(ItemType.Unloader));
            Assert.AreEqual(2, bootstrap.Yard.Conveyors.Count);
            Assert.AreEqual(ItemType.GoldOre, bootstrap.Yard.Conveyors.ItemAt(new Vector3Int(-28, 0, 35)));
            Assert.AreEqual(ItemType.None, bootstrap.Yard.Conveyors.ItemAt(new Vector3Int(-27, 0, 35)));
            Assert.AreEqual(1, bootstrap.Yard.Rails.Count);
            Assert.IsTrue(bootstrap.Yard.Rails.Has(new Vector3Int(-28, 0, 39)));
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        public void 비유한_플레이어_차량_수레_좌표를_안전한_곳으로_옮긴다(float outside)
        {
            var saved = new SaveFile { version = SaveFormat.CurrentVersion, seed = VoxelWorld.DefaultSeed };
            saved.player.posX = outside;
            saved.minecart.placed = true;
            saved.minecart.cellX = outside;
            saved.minecart.slotTypes = new[] { (int)ItemType.IronOre };
            saved.minecart.slotCounts = new[] { 12 };
            saved.machines.rails = new[]
            {
                new RailSave { cellX = -46, cellZ = 30, kind = 0, facing = 1 },
                new RailSave { cellX = -60, cellZ = 31, kind = 0, facing = 1 },
            };
            saved.vehicles = new[] { new VehicleSave { kind = 0, posX = -55f, posY = outside, posZ = 34f, yaw = 90f,
                slotTypes = new[] { (int)ItemType.GoldOre }, slotCounts = new[] { 5 } } };
            File.WriteAllText(path, JsonUtility.ToJson(saved));
            Assert.IsTrue(SaveSystem.Read(out var parsed, path).Ok);
            Assert.IsFalse(float.IsFinite(parsed.player.posX));
            Assert.IsFalse(float.IsFinite(parsed.vehicles[0].posY));
            Assert.IsFalse(double.IsFinite(parsed.minecart.cellX));
            foreach (string warning in new[] { "플레이어 위치", "수레 좌표", "ATV 위치" })
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(warning));

            StartGame();

            Assert.AreEqual(bootstrap.Surface.PlayerSpawn, bootstrap.PlayerController.transform.position);
            Assert.IsTrue(bootstrap.Yard.CartRailCell(out var cell));
            Assert.AreEqual(new Vector3Int(-60, 0, 31), cell);
            Assert.AreEqual(12, bootstrap.Cart.Inventory.TotalCount(ItemType.IronOre));
            var atv = bootstrap.Vehicles.Get(VehicleKind.Atv);
            Assert.IsTrue(atv.IsPlaced);
            Assert.That(Vector3.Distance(bootstrap.Surface.PlayerSpawn, atv.Foot), Is.InRange(5f, 15f));
            Assert.AreEqual(5, atv.Inventory.TotalCount(ItemType.GoldOre));
        }

        [Test]
        public void 수레_환수_중_플레이어_인벤이_없으면_물품을_금고에_보존한다()
        {
            var saved = new SaveFile { version = SaveFormat.CurrentVersion, seed = VoxelWorld.DefaultSeed };
            saved.minecart.placed = true;
            saved.minecart.cellX = -70;
            saved.minecart.slotTypes = new[] { (int)ItemType.GoldOre };
            saved.minecart.slotCounts = new[] { 12 };
            File.WriteAllText(path, JsonUtility.ToJson(saved));
            StartGame(autoLoad: false);
            bootstrap.Pause.inventory = null;
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("레일이 없다"));

            var report = bootstrap.Pause.DoLoad();

            Assert.IsTrue(report.Ok, report.Message);
            Assert.IsFalse(bootstrap.Yard.CartPlaced);
            Assert.AreEqual(13, report.RecoveryStoredItems);
            var vault = bootstrap.Yard.Boxes.Single();
            Assert.AreEqual(1, vault.Inventory.TotalCount(ItemType.Minecart));
            Assert.AreEqual(12, vault.Inventory.TotalCount(ItemType.GoldOre));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void 복원_후반의_예외는_파일을_보존하고_가능한_상태를_초기화한다(bool canResetUi)
        {
            StartGame(autoLoad: false);
            bootstrap.World.seed++;
            bootstrap.World.Generate();
            bootstrap.Finances.Earn(5000);
            bootstrap.Clock.RestoreElapsed(601f);
            bootstrap.Inventory.Add(ItemType.GoldOre, 12);
            bootstrap.Yard.RestoreRail(new Vector3Int(-50, 0, 31), RailKind.Flat, Facing.East);
            var point = new Vector3(12.5f, -7.5f, 18.5f);
            SaveStage.Dig(bootstrap.World, point);
            Assert.IsTrue(bootstrap.Pause.DoSave().Ok);
            string original = File.ReadAllText(path);
            string failure = "후반 복원 예외 주입";
            var originalFinalize = bootstrap.Pause.AfterLoad;
            int calls = 0;
            bootstrap.Pause.AfterLoad = () =>
            {
                if (++calls == 1 || !canResetUi) throw new System.InvalidOperationException(failure);
                originalFinalize();
            };
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("불러오기 실패.*후반 복원 예외"));
            if (!canResetUi) LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("초기화 중 UI 동기화 실패"));

            var report = bootstrap.Pause.DoLoad();

            Assert.AreEqual(LoadStatus.Corrupt, report.Status);
            Assert.IsTrue(report.RestoreFailed);
            Assert.AreEqual(canResetUi, report.ResetToNewGame);
            Assert.AreEqual(VoxelWorld.DefaultSeed, bootstrap.World.seed);
            Assert.AreEqual(EntranceStages.First, bootstrap.World.EntranceStage);
            Assert.AreEqual(0, VoxelDelta.Encode(bootstrap.World).ChangedSamples);
            Assert.AreEqual(0, bootstrap.Yard.Rails.Count);
            Assert.AreEqual(Finances.StartingMoney, bootstrap.Finances.Money);
            Assert.AreEqual(Finances.StartingDebt, bootstrap.Finances.Debt);
            Assert.AreEqual(0f, bootstrap.Clock.ElapsedGameSeconds);
            Assert.AreEqual(0, bootstrap.Inventory.TotalCount());
            Assert.AreEqual(bootstrap.Surface.PlayerSpawn, bootstrap.PlayerController.transform.position);
            Assert.IsFalse(File.Exists(path));
            Assert.AreEqual(original, File.ReadAllText(Directory.GetFiles(directory, "save01-density.rejected-*.json").Single()));
            Assert.AreEqual(canResetUi, bootstrap.Pause.DoSave().Ok);
        }

        [UnityTest]
        public IEnumerator 새_게임은_확인을_받고_현재_파일을_백업한_뒤_빈_월드를_연다()
        {
            StartGame();
            bootstrap.Finances.Earn(2500);
            Assert.IsTrue(bootstrap.Pause.DoSave().Ok);
            string previous = File.ReadAllText(path);
            bootstrap.Finances.Earn(2500);
            Assert.IsTrue(bootstrap.Pause.DoSave().Ok);
            string original = File.ReadAllText(path);
            bool restartRequested = false;
            bootstrap.Pause.ReloadScene = () => restartRequested = true;
            Assert.IsTrue(bootstrap.Pause.Open());

            bootstrap.PauseMenu.NewGameButton.onClick.Invoke();
            Assert.IsTrue(bootstrap.PauseMenu.IsConfirmingNewGame);
            bootstrap.Pause.HandleEscape();
            Assert.IsFalse(bootstrap.PauseMenu.IsConfirmingNewGame);
            Assert.IsTrue(bootstrap.Pause.IsOpen);
            Assert.IsFalse(restartRequested);
            Assert.AreEqual(original, File.ReadAllText(path));

            bootstrap.PauseMenu.NewGameButton.onClick.Invoke();
            bootstrap.PauseMenu.ConfirmNewGameButton.onClick.Invoke();

            Assert.IsTrue(restartRequested);
            Assert.IsFalse(File.Exists(path));
            Assert.IsFalse(File.Exists(path + ".bak"));
            string archived = Directory.GetFiles(directory, "save01-density.new-game-*.json").Single();
            Assert.AreEqual(original, File.ReadAllText(archived));
            string archivedBackup = Directory.GetFiles(directory, "save01-density.json.new-game-*.bak").Single();
            Assert.AreEqual(previous, File.ReadAllText(archivedBackup));
            bootstrap.Clock.Advance(GameClock.RealSecondsPerDay + 1f);
            Assert.IsFalse(File.Exists(path), "이전 씬에서 재시작 직전에 저장했다");

            Object.Destroy(bootstrap.gameObject);
            yield return null;
            StartGame();
            Assert.AreEqual(Finances.StartingMoney, bootstrap.Finances.Money);
            Assert.AreEqual(0f, bootstrap.Clock.ElapsedGameSeconds);
        }
    }

    /// <summary>ESC 메뉴가 실제로 뜨고, 열린 동안 게임이 멈추는지.</summary>
    public class PauseMenuTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        string savePath;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            savePath = Path.Combine(Path.GetTempPath(), $"ProjectMine-pause-{System.Guid.NewGuid():N}.json");
            bootstrap.Pause.savePath = savePath;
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
            File.Delete(savePath);
            File.Delete(savePath + ".bak");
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

            bootstrap.Finances.Earn(2500);
            bootstrap.Inventory.Add(ItemType.IronOre, 31);
            SaveStage.Dig(bootstrap.World, new Vector3(12.5f, -7.5f, 18.5f));
            bootstrap.World.FlushDirtyChunks();

            bootstrap.Pause.Open();
            yield return null;

            Click(bootstrap.PauseMenu.SaveButton);
            yield return null;
            string afterSave = bootstrap.PauseMenu.StatusText;
            Assert.IsTrue(File.Exists(savePath), "저장 버튼을 눌렀는데 파일이 없다");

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

            Click(bootstrap.PauseMenu.ResumeButton);
            yield return null;
            Debug.Log($"[검증] 계속하기 버튼 클릭 → 메뉴 열림={bootstrap.Pause.IsOpen}");
            Assert.IsFalse(bootstrap.Pause.IsOpen, "계속하기를 눌렀는데 메뉴가 안 닫혔다");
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

        static void Click(UnityEngine.UI.Button button)
        {
            ExecuteEvents.Execute(button.gameObject,
                                  new PointerEventData(EventSystem.current),
                                  ExecuteEvents.pointerClickHandler);
        }
    }

    /// <summary>
    /// 세이브 테스트가 지형을 바꾸는 무대. 깎기와 표본 직접 쓰기만 쓴다.
    /// 평탄화 도구 본체는 다른 슬라이스의 일이라 "평탄화한 바닥" 은 같은 모양을 표본 쓰기로 흉내 낸다.
    /// </summary>
    static class SaveStage
    {
        /// <summary>곡괭이 구로 p 를 몇 틱 깎는다.</summary>
        public static void Dig(VoxelWorld world, Vector3 p, float radius = 0.8f)
        {
            var carver = new TerrainCarver();
            var result = new CarveResult();
            for (int t = 0; t < 4; t++) carver.Carve(world, p, radius, 3f, PickaxeTier.Wood, null, null, result);
        }

        /// <summary>
        /// 평탄화한 바닥을 흉내 낸다. 가로 w x 세로 d 칸(x0,z0 시작)에서 지지 칸(y-1)부터 칸 위 두 칸까지 비운 뒤 지지 칸을 채운다:
        /// B1(지지 칸 아랫층) Full, B0(윗층) 0.75, 칸 아래층 L0 = Full - B0(0.25 — 등치면이 정확히 y), 그 위는 전부 0.
        /// 채움 재질이 null 이면 그 표본 층 깊이의 모암(지층 재질) — 평탄화 도구의 규칙.
        /// 이 모양은 옛 칸 호환 판정(GetBlock 다수결)과 새 지지 판정(PlacementGround)이 둘 다 "비었다 / 단단하다 / 평평하다" 로 읽는다.
        /// </summary>
        public static void Room(VoxelWorld world, int x0, int z0, int width, int depth, int y, BlockType? fill)
        {
            var f = world.Field;
            int i0 = x0 * WorldSettings.SamplesPerMeter, i1 = (x0 + width) * WorldSettings.SamplesPerMeter - 1;
            int k0 = z0 * WorldSettings.SamplesPerMeter, k1 = (z0 + depth) * WorldSettings.SamplesPerMeter - 1;
            int jFloor = (y - WorldSettings.MinY) * WorldSettings.SamplesPerMeter;

            for (int k = k0; k <= k1; k++)
            for (int j = jFloor - 2; j <= jFloor + 3; j++)
            for (int i = i0; i <= i1; i++)
                f.Density[DensityField.Index(i, j, k)] = 0;

            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
            {
                int b1 = DensityField.Index(i, jFloor - 2, k);
                int b0 = DensityField.Index(i, jFloor - 1, k);
                f.Density[b1] = DensityScale.Full;
                f.Density[b0] = 24576;   // 0.75
                f.Material[b1] = fill.HasValue ? (byte)fill.Value : (byte)WorldSettings.BlockAtDepth(TerrainGenerator.DepthOfLayer(jFloor - 2));
                f.Material[b0] = fill.HasValue ? (byte)fill.Value : (byte)WorldSettings.BlockAtDepth(TerrainGenerator.DepthOfLayer(jFloor - 1));
                f.Density[DensityField.Index(i, jFloor, k)] = (ushort)(DensityScale.Full - 24576);   // 0.25
            }
            world.MarkDirtyRange(i0, jFloor - 2, k0, i1, jFloor + 3, k1);
        }

        /// <summary>칸 cell 의 지지 칸(바로 아래 칸 표본 8개)을 비운다 — 바닥이 사라지는 직접 편집(보호를 우회하는 길).</summary>
        public static void ClearSupport(VoxelWorld world, Vector3Int cell)
        {
            PlacementGround.Base(cell, out int i0, out int j0, out int k0);
            int n = WorldSettings.SamplesPerMeter;
            for (int dk = 0; dk < n; dk++)
            for (int di = 0; di < n; di++)
            for (int dj = 1; dj <= n; dj++)
                world.Field.Density[DensityField.Index(i0 + di, j0 - dj, k0 + dk)] = 0;
            world.MarkDirtyRange(i0, j0 - n, k0, i0 + n - 1, j0 - 1, k0 + n - 1);
        }

        /// <summary>표본 중심이 상자 안인 표본의 재질만 바꾼다 (밀도는 그대로).</summary>
        public static void FillMaterial(VoxelWorld world, Vector3 min, Vector3 max, BlockType material)
        {
            SampleStage.InclusiveRange(min, max, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1);
            SampleStage.ForEachInclusive(min, max, (n, i, j, k) => world.Field.Material[n] = (byte)material);
            world.MarkDirtyRange(i0, j0, k0, i1, j1, k1);
        }
    }
}
