using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using ProjectMine.Economy;
using ProjectMine.Items;
using ProjectMine.Player;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using Debug = UnityEngine.Debug;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("ProjectMine.EditTests")]

namespace ProjectMine.Save
{
    public enum LoadStatus
    {
        Ok,
        NoFile,
        VersionMismatch,
        Corrupt,
    }

    public struct SaveReport
    {
        public bool Ok;
        public string Path;
        public int Bytes;
        public int ChangedSamples;
        public int ChangedChunks;
        public int RawDeltaBytes;
        public int ChangedMaterialSamples;   // v15 재질 구간 (밀도 수치와 따로 센다)
        public int MaterialRawBytes;
        public double Milliseconds;
        public string Message;
    }

    public struct LoadReport
    {
        public LoadStatus Status;
        public string Path;
        public int Bytes;
        public int RestoredSamples;
        public int RestoredMaterialSamples;   // v15 재질 구간
        public int RestoredVeinOverrides;     // v15 치트 광맥 원점 표
        public int RestoredEntranceStage;     // v16 입구 확장 단계 (월드를 복원했을 때만; 아니면 0)
        public int RestoredVehicles;          // v16 땅에 다시 세운 차량 수
        public int ReturnedVehicles;          // 설치 대신 차량 물품을 환수한 차량 수
        public int RelocatedVehicles;
        public int RecoveryVaults;
        public int RecoveryStoredItems;
        public int RecoveryPendingItems;
        public int FileVersion;
        public double Milliseconds;
        public string Message;
        public bool RestoreFailed;
        public bool ResetToNewGame;

        public bool Ok => Status == LoadStatus.Ok;
    }

    /// <summary>
    /// SPEC 10장 세이브. 슬롯 1개, <see cref="Application.persistentDataPath"/> 아래에 둔다.
    ///
    /// 형식은 **JSON 한 파일 + 지형 델타(밀도 구간·재질 구간)만 GZip base64** 다.
    /// 스칼라 상태(소지금·부채·날짜·위치·인벤)는 디버깅할 때 눈으로 봐야 하는 값이라 평문 JSON 으로 두고,
    /// 사람이 절대 읽지 않을 지형 델타만 압축한다. 델타를 JSON 객체 배열로 적으면 표본당 30바이트쯤
    /// 되는데, 지금 방식은 압축 전 밀도 4바이트·재질 3바이트다. 치트 광맥 원점 표(소수)는 평문 배열이다.
    ///
    /// 참조를 들고 있지 않고 필요한 것을 인자로 받는다. 테스트에서 씬 없이 부를 수 있어야 한다.
    /// </summary>
    public static class SaveSystem
    {
        public static string DefaultPath =>
            Path.Combine(Application.persistentDataPath, SaveFormat.FileName);

        public static bool Exists(string path = null) => File.Exists(path ?? DefaultPath);

        internal static string BackupPath(string path) => (path ?? DefaultPath) + ".bak";

        const int ArchiveLimit = 5;
        const string ArchiveTimestampFormat = "yyyyMMdd-HHmmss-fffffff";

        internal static bool TryArchive(string path, string reason, out string error)
        {
            path ??= DefaultPath;
            string timestamp = DateTime.UtcNow.ToString(ArchiveTimestampFormat, System.Globalization.CultureInfo.InvariantCulture);
            string archive = Path.Combine(Path.GetDirectoryName(path) ?? "",
                $"{Path.GetFileNameWithoutExtension(path)}.{reason}-{timestamp}{Path.GetExtension(path)}");
            error = null;
            try
            {
                File.Move(path, archive);
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                error = e.Message;
                Debug.LogWarning($"[세이브] 파일 보존 실패 — {error}");
                return false;
            }
            if (File.Exists(archive))
            {
                Debug.Log($"[세이브] 파일 보존 — {archive}");
                TrimArchives(path, reason);
            }
            return true;
        }

        static void TrimArchives(string path, string reason)
        {
            try
            {
                string primary = path.EndsWith(".bak", StringComparison.Ordinal) ? path.Substring(0, path.Length - 4) : path;
                string directory = Path.GetDirectoryName(Path.GetFullPath(primary));
                var archives = new List<(string Path, DateTime Date)>();
                foreach (string slot in new[] { primary, BackupPath(primary) })
                {
                    string prefix = $"{Path.GetFileNameWithoutExtension(slot)}.{reason}-";
                    string extension = Path.GetExtension(slot);
                    foreach (string file in Directory.EnumerateFiles(directory, $"{prefix}*{extension}"))
                    {
                        string name = Path.GetFileNameWithoutExtension(file);
                        if (name.StartsWith(prefix, StringComparison.Ordinal) &&
                            DateTime.TryParseExact(name.Substring(prefix.Length), ArchiveTimestampFormat,
                                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date))
                            archives.Add((file, date));
                    }
                }

                archives.Sort((a, b) => b.Date.CompareTo(a.Date));
                for (int i = ArchiveLimit; i < archives.Count; i++) File.Delete(archives[i].Path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogWarning($"[세이브] 오래된 보관본 정리 실패 — {e.Message}");
            }
        }

        public static bool Delete(string path = null)
        {
            path ??= DefaultPath;
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }

        // --- 저장 ---

        /// <summary>
        /// 지금 상태를 SaveFile 로 뜬다. 파일로 쓰지는 않는다.
        /// <paramref name="vehicles"/> (v16)는 위치 인자 맨 뒤의 선택 인자다 — 기존 호출(테스트 81곳 포함)이 한 줄도 안 바뀌게 hotbar 뒤에 붙였다. 없으면 차량을 안 싣는다.
        /// </summary>
        public static SaveFile Capture(VoxelWorld world, Transform player, FirstPersonController controller,
                                       Inventory inventory, Finances finances, PickaxeRack rack, GameClock clock,
                                       out VoxelDelta.EncodeResult delta,
                                       Minecart cart = null,
                                       MachineYard yard = null, Hotbar hotbar = null,
                                       VehicleYard vehicles = null)
        {
            var file = new SaveFile
            {
                version = SaveFormat.CurrentVersion,
                seed = world != null ? world.seed : 0,
            };

            if (player != null)
            {
                Vector3 p = player.position;
                // 차량을 타고 있었다면 플레이어 위치는 그 차량의 하차 자리로 적는다 — 탑승 상태는 저장하지 않으므로 불러오면 내린 채 서고,
                // 좌석 좌표(차 몸 한가운데)에 서는 일이 없게 한다. 하차 자리 훅이 없거나 자리를 못 찾으면 플레이어의 현재 위치 그대로다.
                if (vehicles != null && vehicles.TryGetRiderSavePosition(out var dismountSpot)) p = dismountSpot;
                file.player.posX = p.x;
                file.player.posY = p.y;
                file.player.posZ = p.z;
                file.player.yaw = player.eulerAngles.y;
                file.player.pitch = controller != null ? controller.Pitch : 0f;
            }

            if (finances != null)
            {
                file.economy.money = finances.Money;
                file.economy.debt = finances.Debt;
                file.economy.bankrupt = finances.IsBankrupt;
            }
            if (clock != null) file.economy.elapsedGameSeconds = clock.ElapsedGameSeconds;

            if (inventory != null)
            {
                var types = new int[inventory.SlotCount];
                var counts = new int[inventory.SlotCount];
                for (int i = 0; i < inventory.SlotCount; i++)
                {
                    var slot = inventory.GetSlot(i);
                    types[i] = (int)slot.Type;
                    counts[i] = slot.Count;
                }
                file.inventory.slotTypes = types;
                file.inventory.slotCounts = counts;
            }

            // 보유 곡괭이는 위 인벤 배열이 담는다. 여기는 장착만.
            if (rack != null)
                file.pickaxes.equipped = rack.Equipped.HasValue ? (int)rack.Equipped.Value : -1;

            CaptureMachines(file, yard);

            if (hotbar != null) file.hotbar.selected = hotbar.SelectedIndex;

            // 수레: 설치돼 있을 때만 칸과 인벤. 달리던 중이면 발 위치의 칸(CartRailCell) — 복원되면 그 칸에 정렬돼 선다.
            file.minecart.placed = yard != null && yard.CartPlaced && yard.CartRailCell(out var cartCell);
            if (file.minecart.placed && cart != null)
            {
                yard.CartRailCell(out cartCell);
                file.minecart.cellX = cartCell.x;
                file.minecart.cellY = cartCell.y;
                file.minecart.cellZ = cartCell.z;

                var cartTypes = new int[cart.Inventory.SlotCount];
                var cartCounts = new int[cart.Inventory.SlotCount];
                for (int i = 0; i < cart.Inventory.SlotCount; i++)
                {
                    var slot = cart.Inventory.GetSlot(i);
                    cartTypes[i] = (int)slot.Type;
                    cartCounts[i] = slot.Count;
                }
                file.minecart.slotTypes = cartTypes;
                file.minecart.slotCounts = cartCounts;
            }

            CaptureVehicles(file, vehicles);
            if (vehicles != null)
            {
                file.vehicleCameraDistances = vehicles.CaptureCameraDistances();
                file.vehicleFirstPerson = vehicles.CaptureCameraFirstPerson();
            }
            if (vehicles != null && vehicles.PendingRecovery.Count > 0)
            {
                var recovery = vehicles.PendingRecovery;
                file.vehicleRecovery.slotTypes = new int[recovery.Count];
                file.vehicleRecovery.slotCounts = new int[recovery.Count];
                for (int i = 0; i < recovery.Count; i++)
                {
                    file.vehicleRecovery.slotTypes[i] = (int)recovery[i].Type;
                    file.vehicleRecovery.slotCounts[i] = recovery[i].Count;
                }
            }

            delta = world != null
                ? VoxelDelta.Encode(world)
                : new VoxelDelta.EncodeResult { Bytes = Array.Empty<byte>(), MaterialBytes = Array.Empty<byte>() };

            file.terrainDelta = Convert.ToBase64String(delta.Bytes);
            file.materialDelta = delta.MaterialBytes != null ? Convert.ToBase64String(delta.MaterialBytes) : "";   // 바뀐 재질이 없으면 ""
            file.terrainFingerprint = world != null ? world.PristineFingerprint.ToString("x8") : "";
            file.statChangedSamples = delta.ChangedSamples;
            file.statChangedChunks = delta.ChangedChunks;
            file.statChangedMaterialSamples = delta.ChangedMaterialSamples;
            file.statChangedMaterialChunks = delta.ChangedMaterialChunks;
            file.statSavedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

            // 치트 광맥 원점 표 — 정렬된 목록이라 같은 상태는 같은 파일이다.
            if (world != null)
            {
                var veins = world.VeinOverrides;
                file.veinOverrides = new VeinOverrideSave[veins.Count];
                for (int i = 0; i < veins.Count; i++)
                    file.veinOverrides[i] = new VeinOverrideSave
                    {
                        x = veins[i].origin.x, y = veins[i].origin.y, z = veins[i].origin.z,
                        type = (int)veins[i].type,
                    };
            }

            // 입구 확장 단계 (v16) — 파낸 모양은 위 델타가 싣고 여기는 단계 정수만이다. 월드가 없으면(리그) 기본 1단계.
            file.entranceStage = world != null ? world.EntranceStage : EntranceStages.First;

            return file;
        }

        /// <summary>
        /// 땅에 설치된 차량만 (발 위치 · yaw · 인벤). 인벤에 든 차량은 플레이어 인벤 배열에 아이템으로 실린다. 종류 순서(ATV, 소형, 대형)로 써서 같은 상태는 같은 파일이다.
        /// 달리는 중에 저장해도 그 프레임의 위치가 그대로 찍힌다 — 속도는 저장하지 않으므로 불러오면 선 채다.
        /// **단 공중이면**(낙하·큰 점프 중) 마지막으로 땅에 닿았던 자리를 찍는다(<see cref="VehicleYard.SaveFootOf"/>) — 공중 좌표를 찍으면 불러올 때 "바닥이 필요하다" 로 거부돼
        /// 근처 재배치나 환수 절차가 필요해진다. 자동 저장은 아무 때나 걸린다.
        /// </summary>
        static void CaptureVehicles(SaveFile file, VehicleYard vehicles)
        {
            if (vehicles == null) return;   // file.vehicles 는 빈 배열 그대로

            var list = new List<VehicleSave>(VehicleSpec.KindCount);
            for (int i = 0; i < VehicleSpec.KindCount; i++)
            {
                var v = vehicles.Get((VehicleKind)i);
                if (v == null || !v.IsPlaced) continue;

                Vector3 foot = vehicles.SaveFootOf(v);
                int n = v.Inventory.SlotCount;
                var types = new int[n];
                var counts = new int[n];
                for (int s = 0; s < n; s++)
                {
                    var slot = v.Inventory.GetSlot(s);
                    types[s] = (int)slot.Type;
                    counts[s] = slot.Count;
                }
                list.Add(new VehicleSave
                {
                    kind = i,
                    posX = foot.x, posY = foot.y, posZ = foot.z,
                    yaw = v.HeadingDeg,
                    slotTypes = types,
                    slotCounts = counts,
                });
            }
            file.vehicles = list.ToArray();
        }

        /// <summary>
        /// 2a 설치물. 광맥은 결정론적이라 저장하지 않고, 어느 광맥에 무엇이 붙었는지만 남긴다.
        /// </summary>
        static void CaptureMachines(SaveFile file, MachineYard yard)
        {
            if (yard == null) return;

            var extractors = new List<ExtractorSave>();
            foreach (var e in yard.Extractors)
            {
                if (e == null) continue;
                var slot = e.Inventory.GetSlot(0);
                Vector3 p = e.transform.position;
                extractors.Add(new ExtractorSave
                {
                    tier = (int)e.Tier,
                    veinX = e.VeinOrigin.x, veinY = e.VeinOrigin.y, veinZ = e.VeinOrigin.z,
                    veinType = (int)e.VeinType,
                    posX = p.x, posY = p.y, posZ = p.z,
                    itemType = (int)slot.Type,
                    itemCount = slot.Count,
                });
            }
            file.machines.extractors = extractors.ToArray();

            var boxes = new List<BoxSave>();
            foreach (var b in yard.Boxes)
            {
                if (b == null) continue;
                var types = new int[b.Inventory.SlotCount];
                var counts = new int[b.Inventory.SlotCount];
                for (int i = 0; i < b.Inventory.SlotCount; i++)
                {
                    var slot = b.Inventory.GetSlot(i);
                    types[i] = (int)slot.Type;
                    counts[i] = slot.Count;
                }
                boxes.Add(new BoxSave
                {
                    cellX = b.Cell.x, cellY = b.Cell.y, cellZ = b.Cell.z,
                    yaw = b.transform.eulerAngles.y,
                    tier = (int)b.Tier,
                    slotTypes = types, slotCounts = counts,
                });
            }
            file.machines.boxes = boxes.ToArray();

            CaptureConveyors(file, yard);
            CaptureRails(file, yard);
            CaptureVendors(file, yard);
            CaptureUnloaders(file, yard);
            CaptureSmelters(file, yard);
        }

        /// <summary>2e-2 후속 언로더. 자리·내보내는 방향·지정 종류뿐 — 붙은 저장고는 저장하지 않는다(UnloaderSave 주석 참고).</summary>
        static void CaptureUnloaders(SaveFile file, MachineYard yard)
        {
            var unloaders = new List<UnloaderSave>();
            foreach (var u in yard.Unloaders)
                if (u != null)
                    unloaders.Add(new UnloaderSave
                    {
                        cellX = u.Cell.x, cellY = u.Cell.y, cellZ = u.Cell.z,
                        facing = (int)u.Facing,
                        filterItem = (int)u.Filter,
                    });
            file.machines.unloaders = unloaders.ToArray();
        }

        /// <summary>2d-1 자동 판매기. 상태가 없다 — 자리와 누계뿐.</summary>
        static void CaptureVendors(SaveFile file, MachineYard yard)
        {
            var vendors = new List<VendorSave>();
            foreach (var v in yard.Vendors)
                if (v != null)
                    vendors.Add(new VendorSave
                    {
                        cellX = v.Cell.x, cellY = v.Cell.y, cellZ = v.Cell.z,
                        soldCount = v.SoldCount, revenue = v.Revenue,
                    });
            file.machines.vendors = vendors.ToArray();
        }

        /// <summary>2d-2 용광로/주조기/조합기. 붙은 용광로는 저장하지 않는다(FurnaceSave 주석 참고).</summary>
        static void CaptureSmelters(SaveFile file, MachineYard yard)
        {
            var furnaces = new List<FurnaceSave>();
            foreach (var f in yard.Furnaces)
            {
                if (f == null) continue;
                var slot = f.OreBuffer.GetSlot(0);
                furnaces.Add(new FurnaceSave
                {
                    cellX = f.Cell.x, cellY = f.Cell.y, cellZ = f.Cell.z,
                    oreItemType = (int)slot.Type, oreCount = slot.Count,
                    moltenAmount = f.MoltenAmount,
                    lockedMetal = f.LockedMetal.HasValue ? (int)f.LockedMetal.Value : -1,
                });
            }
            file.machines.furnaces = furnaces.ToArray();

            var casters = new List<CasterSave>();
            foreach (var c in yard.Casters)
            {
                if (c == null) continue;
                var slot = c.OutputBuffer.GetSlot(0);
                casters.Add(new CasterSave
                {
                    cellX = c.Cell.x, cellY = c.Cell.y, cellZ = c.Cell.z,
                    outputItemType = (int)slot.Type, outputCount = slot.Count,
                });
            }
            file.machines.casters = casters.ToArray();

            var combiners = new List<CombinerSave>();
            foreach (var c in yard.Combiners)
            {
                if (c == null) continue;
                var slot = c.OutputBuffer.GetSlot(0);
                combiners.Add(new CombinerSave
                {
                    cellX = c.Cell.x, cellY = c.Cell.y, cellZ = c.Cell.z,
                    outputItemType = (int)slot.Type, outputCount = slot.Count,
                });
            }
            file.machines.combiners = combiners.ToArray();
        }

        /// <summary>2c 레일·레버·하역장.</summary>
        static void CaptureRails(SaveFile file, MachineYard yard)
        {
            var rails = new List<RailSave>();
            if (yard.Rails != null)
                foreach (var p in yard.Rails.All)
                    rails.Add(new RailSave { cellX = p.Cell.x, cellY = p.Cell.y, cellZ = p.Cell.z, kind = (int)p.Kind, facing = (int)p.Facing });
            file.machines.rails = rails.ToArray();

            var levers = new List<LeverSave>();
            foreach (var l in yard.Levers)
                if (l != null) levers.Add(new LeverSave { cellX = l.Cell.x, cellY = l.Cell.y, cellZ = l.Cell.z, facing = (int)l.Facing });
            file.machines.levers = levers.ToArray();

            var docks = new List<DockSave>();
            foreach (var d in yard.Docks)
                if (d != null) docks.Add(new DockSave { cellX = d.Cell.x, cellY = d.Cell.y, cellZ = d.Cell.z, facing = (int)d.Facing, mode = (int)d.Mode });
            file.machines.docks = docks.ToArray();
        }

        /// <summary>
        /// 설치된 컨베이어. 실린 아이템과 진행도까지 남긴다 —
        /// 라인에 아이템 수십 개가 흘러가는 중에 저장했다가 불러오면 그게 사라지는 것이 눈에 띈다.
        /// </summary>
        static void CaptureConveyors(SaveFile file, MachineYard yard)
        {
            var net = yard.Conveyors;
            if (net == null) { file.machines.conveyors = System.Array.Empty<ConveyorSave>(); return; }

            var list = new List<ConveyorSave>(net.Count);
            foreach (int i in net.AliveIndices())
            {
                var c = net.CellOf(i);
                list.Add(new ConveyorSave
                {
                    cellX = c.x, cellY = c.y, cellZ = c.z,
                    kind = (int)net.KindOf(i),
                    facing = (int)net.FacingOf(i),
                    liftUp = net.LiftsUp(i),
                    itemType = (int)net.ItemOn(i),
                    progress = net.ProgressOf(i),
                    filterItem = (int)net.FilterOf(i),
                });
            }
            file.machines.conveyors = list.ToArray();
        }

        static bool ValidByteEnum<T>(int value) where T : struct, Enum =>
            (uint)value <= byte.MaxValue && Enum.IsDefined(typeof(T), (byte)value);

        static ItemType ReadItem(int value, string location)
        {
            if (ItemDatabase.TryReadSavedType(value, out var type)) return type;
            Debug.LogWarning($"[세이브] {location}의 아이템 종류 {value}는 알 수 없다 — 건너뛴다");
            return ItemType.None;
        }

        static void AddRecoveredItem(List<Inventory.Slot> recovered, ItemType type, int count)
        {
            if (type != ItemType.None && count > 0) recovered.Add(new Inventory.Slot { Type = type, Count = count });
        }

        static void RecoverSlots(List<Inventory.Slot> recovered, int[] types, int[] counts, string location)
        {
            if (types == null || counts == null) return;
            int slots = Math.Min(types.Length, counts.Length);
            for (int i = 0; i < slots; i++)
                AddRecoveredItem(recovered, ReadItem(types[i], location), counts[i]);
        }

        static void RestoreMachines(SaveFile file, MachineYard yard, List<Inventory.Slot> recovered)
        {
            if (yard == null) return;

            // 지금 놓여 있는 것을 전부 치우고 파일 내용으로 다시 세운다.
            // 남겨 두면 저장 후에 설치한 것이 그대로 남는다.
            yard.Clear();
            if (file.machines == null) return;

            if (file.machines.extractors != null)
            {
                foreach (var e in file.machines.extractors)
                {
                    if (e == null) continue;
                    bool knownTier = ValidByteEnum<ExtractorTier>(e.tier);
                    if (!knownTier || !ValidByteEnum<BlockType>(e.veinType))
                    {
                        Debug.LogWarning($"[세이브] 추출기 티어 {e.tier} 또는 광맥 종류 {e.veinType}가 범위 밖이다 — 건너뛴다");
                        if (knownTier) AddRecoveredItem(recovered, ItemDatabase.ItemOf((ExtractorTier)e.tier), 1);
                        AddRecoveredItem(recovered, ReadItem(e.itemType, "추출기"), e.itemCount);
                        continue;
                    }
                    // 저장된 posX/Y/Z 는 읽지 않는다 — 자리는 광맥 원점에서 다시 계산한다 (MachineYard.RestoreExtractor).
                    var restored = yard.RestoreExtractor(
                        new Vector3Int(e.veinX, e.veinY, e.veinZ),
                        (BlockType)e.veinType,
                        (ExtractorTier)e.tier);
                    if (restored == null)
                    {
                        AddRecoveredItem(recovered, ReadItem(e.itemType, "추출기"), e.itemCount);
                        continue;
                    }

                    restored.Inventory.Restore(new[] { e.itemType }, new[] { e.itemCount });
                }
            }

            if (file.machines.boxes != null)
            {
                foreach (var b in file.machines.boxes)
                {
                    if (b == null) continue;
                    // 깨진 파일의 범위 밖 티어는 건너뛴다 — 상자로 뭉개 놓으면 칸 수가 모자라 안의 것이 잘려 사라진다.
                    if (!StorageSpec.IsValid(b.tier))
                    {
                        Debug.LogWarning($"[세이브] 알 수 없는 저장고 티어 {b.tier} @ ({b.cellX},{b.cellY},{b.cellZ}) — 건너뛴다");
                        RecoverSlots(recovered, b.slotTypes, b.slotCounts, "저장고");
                        continue;
                    }
                    var box = yard.RestoreBox(new Vector3Int(b.cellX, b.cellY, b.cellZ), float.IsFinite(b.yaw) ? b.yaw : 90f, (StorageTier)b.tier);
                    if (box != null) box.Inventory.Restore(b.slotTypes, b.slotCounts);
                    else
                    {
                        AddRecoveredItem(recovered, ItemDatabase.ItemOf((StorageTier)b.tier), 1);
                        RecoverSlots(recovered, b.slotTypes, b.slotCounts, "저장고");
                    }
                }
            }

            var net = yard.Conveyors;
            if (net != null && file.machines.conveyors != null)
            {
                foreach (var c in file.machines.conveyors)
                {
                    if (c == null) continue;
                    var cell = new Vector3Int(c.cellX, c.cellY, c.cellZ);
                    bool knownKind = ValidByteEnum<ConveyorKind>(c.kind);
                    if (!knownKind || !ValidByteEnum<Facing>(c.facing))
                    {
                        Debug.LogWarning($"[세이브] 컨베이어 {cell}의 종류 {c.kind} 또는 방향 {c.facing}이 범위 밖이다 — 건너뛴다");
                        if (knownKind) AddRecoveredItem(recovered, ItemDatabase.ItemOf((ConveyorKind)c.kind), 1);
                        AddRecoveredItem(recovered, ReadItem(c.itemType, "컨베이어"), 1);
                        continue;
                    }
                    var item = ReadItem(c.itemType, "컨베이어");
                    var filter = ReadItem(c.filterItem, "컨베이어 지정");
                    if (net.Restore(cell, (ConveyorKind)c.kind, (Facing)c.facing, c.liftUp, item,
                                float.IsFinite(c.progress) ? c.progress : 0f, filter) < 0)
                        AddRecoveredItem(recovered, item, 1);
                }
            }

            // 2c: 레일 → 레버 → 하역장. 레버·하역장은 붙을 레일 칸을 다시 찾는다 (RefreshWiring).
            if (file.machines.rails != null)
                foreach (var r in file.machines.rails)
                {
                    if (r == null) continue;
                    var cell = new Vector3Int(r.cellX, r.cellY, r.cellZ);
                    bool knownKind = ValidByteEnum<RailKind>(r.kind);
                    if (!knownKind || !ValidByteEnum<Facing>(r.facing))
                    {
                        Debug.LogWarning($"[세이브] 레일 {cell}의 종류 {r.kind} 또는 방향 {r.facing}이 범위 밖이다 — 건너뛴다");
                        if (knownKind) AddRecoveredItem(recovered, ItemDatabase.ItemOf((RailKind)r.kind), 1);
                        continue;
                    }
                    yard.RestoreRail(cell, (RailKind)r.kind, (Facing)r.facing);
                }
            if (file.machines.levers != null)
                foreach (var l in file.machines.levers)
                {
                    if (l == null) continue;
                    if (ValidByteEnum<Facing>(l.facing)) yard.RestoreLever(new Vector3Int(l.cellX, l.cellY, l.cellZ), (Facing)l.facing);
                    else
                    {
                        Debug.LogWarning($"[세이브] 레버 방향 {l.facing}이 범위 밖이다 — 건너뛴다");
                        AddRecoveredItem(recovered, ItemType.Lever, 1);
                    }
                }
            if (file.machines.docks != null)
                foreach (var d in file.machines.docks)
                {
                    if (d == null) continue;
                    bool knownMode = ValidByteEnum<DockMode>(d.mode);
                    if (knownMode && ValidByteEnum<Facing>(d.facing)) yard.RestoreDock(new Vector3Int(d.cellX, d.cellY, d.cellZ), (Facing)d.facing, (DockMode)d.mode);
                    else
                    {
                        Debug.LogWarning($"[세이브] 하역·적재장 모드 {d.mode} 또는 방향 {d.facing}이 범위 밖이다 — 건너뛴다");
                        if (knownMode) AddRecoveredItem(recovered, ItemDatabase.ItemOf((DockMode)d.mode), 1);
                    }
                }

            // 2d-1: 판매기는 레일에 의존하지 않으므로 순서가 상관없다.
            if (file.machines.vendors != null)
                foreach (var v in file.machines.vendors)
                    if (v != null) yard.RestoreVendor(new Vector3Int(v.cellX, v.cellY, v.cellZ), v.soldCount, v.revenue);

            // 2e-2 후속: 언로더도 순서가 상관없다 — 붙은 저장고·출구 벨트를 저장하지 않고 매 Step 이웃에서 다시 찾는다.
            // 벨트를 탈 수 없는 지정 종류는 경고 후 미지정으로 복원한다.
            if (file.machines.unloaders != null)
                foreach (var u in file.machines.unloaders)
                {
                    if (u == null) continue;
                    if (!ValidByteEnum<Facing>(u.facing))
                    {
                        Debug.LogWarning($"[세이브] 언로더 방향 {u.facing}이 범위 밖이다 — 건너뛴다");
                        AddRecoveredItem(recovered, ItemType.Unloader, 1);
                        continue;
                    }
                    var filter = ReadItem(u.filterItem, "언로더 지정");
                    if (filter != ItemType.None && !ItemDatabase.IsFilterable(filter))
                    {
                        Debug.LogWarning($"[세이브] 언로더 @ ({u.cellX},{u.cellY},{u.cellZ}) 의 지정 종류 {u.filterItem} 는 벨트를 탈 수 없다 — 지정 없이 복원한다");
                        filter = ItemType.None;
                    }
                    yard.RestoreUnloader(new Vector3Int(u.cellX, u.cellY, u.cellZ), (Facing)u.facing, filter);
                }

            // 2d-2: 용광로/주조기/조합기도 순서가 상관없다 — 주조기·조합기는 붙은 용광로를 저장하지 않고
            // 매 프레임 인접 칸에서 다시 찾으므로(FurnaceSave 주석), 용광로가 먼저 복원되지 않아도 된다.
            if (file.machines.furnaces != null)
                foreach (var f in file.machines.furnaces)
                {
                    if (f == null) continue;
                    int metal = f.lockedMetal;
                    if (metal != -1 && !Enum.IsDefined(typeof(MetalKind), metal))
                    {
                        Debug.LogWarning($"[세이브] 용광로의 금속 종류 {metal}은 알 수 없다 — 녹은 금속은 건너뛴다");
                        metal = -1;
                    }
                    yard.RestoreFurnace(new Vector3Int(f.cellX, f.cellY, f.cellZ), ReadItem(f.oreItemType, "용광로"),
                                        f.oreCount, metal == -1 ? 0 : f.moltenAmount, metal);
                }
            if (file.machines.casters != null)
                foreach (var c in file.machines.casters)
                    if (c != null) yard.RestoreCaster(new Vector3Int(c.cellX, c.cellY, c.cellZ), ReadItem(c.outputItemType, "주조기"), c.outputCount);
            if (file.machines.combiners != null)
                foreach (var c in file.machines.combiners)
                    if (c != null) yard.RestoreCombiner(new Vector3Int(c.cellX, c.cellY, c.cellZ), ReadItem(c.outputItemType, "조합기"), c.outputCount);
        }

        public static SaveReport Save(VoxelWorld world, Transform player, FirstPersonController controller,
                                      Inventory inventory, Finances finances, PickaxeRack rack, GameClock clock,
                                      string path = null, Minecart cart = null,
                                      MachineYard yard = null, Hotbar hotbar = null,
                                      VehicleYard vehicles = null)
        {
            path ??= DefaultPath;
            var watch = Stopwatch.StartNew();
            try
            {
                var file = Capture(world, player, controller, inventory, finances, rack, clock, out var delta,
                                   cart, yard, hotbar, vehicles);
                string json = JsonUtility.ToJson(file, prettyPrint: true);

                WriteAtomically(path, stream =>
                {
                    using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false), 4096, leaveOpen: true);
                    writer.Write(json);
                });
                watch.Stop();

                var report = new SaveReport
                {
                    Ok = true,
                    Path = path,
                    Bytes = System.Text.Encoding.UTF8.GetByteCount(json),
                    ChangedSamples = delta.ChangedSamples,
                    ChangedChunks = delta.ChangedChunks,
                    RawDeltaBytes = delta.RawBytes,
                    ChangedMaterialSamples = delta.ChangedMaterialSamples,
                    MaterialRawBytes = delta.MaterialRawBytes,
                    Milliseconds = watch.Elapsed.TotalMilliseconds,
                    Message = "저장했다",
                };
                Debug.Log($"[세이브] 저장 완료 — {report.Bytes:N0} 바이트, " +
                          $"바뀐 표본 {report.ChangedSamples:N0}개 / 청크 {report.ChangedChunks}개, " +
                          $"바뀐 재질 표본 {report.ChangedMaterialSamples:N0}개, " +
                          $"{report.Milliseconds:0.0} ms\n        {path}");
                return report;
            }
            catch (Exception e)
            {
                watch.Stop();
                Debug.LogError($"[세이브] 저장 실패 — {e.GetType().Name}: {e.Message}");
                return new SaveReport { Ok = false, Path = path, Message = $"저장 실패: {e.Message}" };
            }
        }

        internal static void WriteAtomically(string path, Action<Stream> write)
        {
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            // 같은 폴더에 임시 파일을 써야 파일 교체가 볼륨을 가로지르지 않는다.
            string tempPath = $"{path}.tmp-{Guid.NewGuid():N}";
            bool ownsTemp = false;
            try
            {
                using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ownsTemp = true;
                    write(stream);
                    stream.Flush(flushToDisk: true);
                }

                if (File.Exists(path)) File.Replace(tempPath, path, BackupPath(path));
                else File.Move(tempPath, path);
            }
            finally
            {
                if (ownsTemp)
                {
                    try { File.Delete(tempPath); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                    {
                        Debug.LogWarning($"[세이브] 임시 파일 정리 실패 — {e.Message}");
                    }
                }
            }
        }

        // --- 불러오기 ---

        /// <summary>
        /// 파일을 읽어 검사만 한다. 월드를 건드리지 않는다.
        /// 호환 범위 밖의 버전은 여기서 걸러진다.
        /// </summary>
        public static LoadReport Read(out SaveFile file, string path = null)
        {
            path ??= DefaultPath;
            file = null;

            try
            {
                string json = File.ReadAllText(path);
                var parsed = JsonUtility.FromJson<SaveFile>(json);
                if (parsed == null)
                    return new LoadReport
                    {
                        Status = LoadStatus.Corrupt, Path = path,
                        Message = "저장 파일을 읽을 수 없다",
                    };

                if (parsed.version < SaveFormat.MinimumReadableVersion || parsed.version > SaveFormat.CurrentVersion)
                    return new LoadReport
                    {
                        Status = LoadStatus.VersionMismatch, Path = path,
                        FileVersion = parsed.version,
                        Bytes = System.Text.Encoding.UTF8.GetByteCount(json),
                        Message = $"저장 파일 버전 {parsed.version} 은 이 버전({SaveFormat.CurrentVersion})에서 읽을 수 없다",
                    };

                file = parsed;
                return new LoadReport
                {
                    Status = LoadStatus.Ok, Path = path,
                    FileVersion = parsed.version,
                    Bytes = System.Text.Encoding.UTF8.GetByteCount(json),
                };
            }
            catch (Exception e) when (e is FileNotFoundException || e is DirectoryNotFoundException)
            {
                return new LoadReport { Status = LoadStatus.NoFile, Path = path, Message = "저장된 게임이 없다" };
            }
            catch (Exception e)
            {
                return new LoadReport
                {
                    Status = LoadStatus.Corrupt, Path = path,
                    Message = $"저장 파일이 손상됐다: {e.Message}",
                };
            }
        }

        /// <summary>
        /// 시드 <paramref name="seed"/> 로 만든 처음 상태 지형의 지문. 월드가 이미 그 시드로 만들어져 있으면 그 값을 쓰고, 아니면 임시 필드에
        /// 한 번 만들어 잰다(월드를 건드리지 않는다).
        /// </summary>
        static string FingerprintForSeed(VoxelWorld world, int seed)
        {
            if (world.PristineDensity != null && world.seed == seed)
                return world.PristineFingerprint.ToString("x8");

            var scratch = new DensityField();
            TerrainGenerator.Generate(scratch, seed);
            return TerrainGenerator.Fingerprint(scratch).ToString("x8");
        }

        /// <summary>파일의 치트 광맥 표를 (원점, 종류) 목록으로. 종류 값이 BlockType 범위 밖이면 Air 로 읽어 복원 검증에서 걸러진다.</summary>
        static List<(Vector3Int origin, BlockType type)> ReadVeinOverrides(SaveFile file)
        {
            var list = new List<(Vector3Int origin, BlockType type)>();
            if (file.veinOverrides == null) return list;
            foreach (var v in file.veinOverrides)
            {
                if (v == null) continue;
                BlockType type = v.type >= 0 && v.type <= byte.MaxValue ? (BlockType)v.type : BlockType.Air;
                list.Add((new Vector3Int(v.x, v.y, v.z), type));
            }
            return list;
        }

        /// <summary>
        /// 파일의 차량 항목 중 쓸 수 있는 것 (종류 순서는 파일 그대로). 월드를 건드리기 **전에** 거른다 — 종류가 범위 밖이거나(<see cref="VehicleSpec.IsValid"/>) 같은 종류가 둘이면
        /// 그 항목만 건너뛰고 경고한다 (같은 종류를 둘 다 복원하면 두 번째가 "이미 설치됨" 으로 실패해 없는 차량을 환수하는 복제가 된다).
        /// 종류를 알 수 없는 차량 본체는 건너뛰고, 정체가 확인되는 화물은 따로 보관한다.
        /// </summary>
        static List<VehicleSave> ReadVehicles(SaveFile file, List<Inventory.Slot> displaced)
        {
            var list = new List<VehicleSave>(VehicleSpec.KindCount);
            if (file.vehicles == null) return list;

            var seen = new HashSet<int>();
            foreach (var s in file.vehicles)
            {
                if (s == null) continue;
                if (!VehicleSpec.IsValid(s.kind))
                {
                    Debug.LogWarning($"[세이브] 차량 종류 {s.kind} 은 범위 밖이다 (0~{VehicleSpec.KindCount - 1}) — 그 차량은 건너뛴다");
                    RecoverSlots(displaced, s.slotTypes, s.slotCounts, "차량 화물");
                    continue;
                }
                if (!seen.Add(s.kind))
                {
                    Debug.LogWarning($"[세이브] 차량 종류 {s.kind}({VehicleSpec.DisplayName((VehicleKind)s.kind)})가 파일에 둘 이상이다 — 첫 번째만 쓰고 나머지는 건너뛴다 (종류당 한 대)");
                    continue;
                }
                list.Add(s);
            }
            return list;
        }

        static bool IsFinitePosition(float x, float y, float z) => float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z);

        static Vector3 SavedVehicleFoot(VehicleSave save) => new Vector3(save.posX, save.posY, save.posZ);

        static void RestoreVehicles(VehicleYard vehicles, List<VehicleSave> entries,
                                    Inventory inventory, List<Inventory.Slot> recovered, ref LoadReport report)
        {
            vehicles.Clear();
            var refused = new List<(VehicleSave save, string reason)>();
            // 유효한 원래 자리를 전부 먼저 복원한다. 재배치가 뒤 차량의 원래 자리를 선점하지 않는다.
            foreach (var save in entries)
            {
                var kind = (VehicleKind)save.kind;
                string reason = "위치가 손상됐다";
                if (!float.IsFinite(save.yaw))
                {
                    Debug.LogWarning($"[세이브] {VehicleSpec.DisplayName(kind)}의 방향이 NaN 또는 무한대다 — 90°를 사용한다");
                    save.yaw = 90f;
                }
                if (IsFinitePosition(save.posX, save.posY, save.posZ) &&
                    vehicles.Restore(kind, SavedVehicleFoot(save), save.yaw, save.slotTypes, save.slotCounts, out reason))
                {
                    report.RestoredVehicles++;
                    continue;
                }
                refused.Add((save, reason));
            }

            var toReturn = new List<(VehicleSave save, string reason)>();
            foreach (var (save, reason) in refused)
            {
                var kind = (VehicleKind)save.kind;
                bool valid = IsFinitePosition(save.posX, save.posY, save.posZ);
                Vector3 origin = valid ? SavedVehicleFoot(save) : SurfaceWorld.PlayerStartPoint + new Vector3(8f, 0f, 5f + 4f * save.kind);
                if (!valid)
                    Debug.LogWarning($"[세이브] {VehicleSpec.DisplayName(kind)} 위치가 NaN 또는 무한대다 — 지상 시작점 주변을 찾는다");

                if (vehicles.RestoreNearby(kind, origin, save.yaw, save.slotTypes, save.slotCounts, out var foot))
                {
                    report.RestoredVehicles++;
                    report.RelocatedVehicles++;
                    Debug.Log($"[세이브] {VehicleSpec.DisplayName(kind)} 근처 복원 — {origin:0.00} → {foot:0.00} ({reason})");
                    continue;
                }
                toReturn.Add((save, reason));
            }

            // 모든 차량 아이템에 먼저 인벤 자리를 준 뒤 화물을 돌린다.
            foreach (var (save, _) in toReturn)
                ReturnItem(ItemDatabase.ItemOf((VehicleKind)save.kind), 1, inventory, recovered);

            foreach (var (save, reason) in toReturn)
            {
                var kind = (VehicleKind)save.kind;
                var cargo = new Inventory(VehicleSpec.SlotCount(kind));
                cargo.Restore(save.slotTypes, save.slotCounts);
                int moved = 0;
                foreach (var slot in cargo.Contents())
                    moved += ReturnItem(slot.Type, slot.Count, inventory, recovered);

                report.ReturnedVehicles++;
                Debug.LogWarning($"[세이브] {VehicleSpec.DisplayName(kind)}을(를) {SavedVehicleFoot(save):0.0} 에 놓을 수 없다 ({reason}) — "
                    + $"차량과 내용물을 환수했다. 내용물 {moved}개를 인벤으로 돌렸다");
            }

        }

        static bool IsCartCoordinate(double value) => value >= int.MinValue && value <= int.MaxValue && Math.Truncate(value) == value;

        static bool TrySeatCartAtStart(MachineYard yard)
        {
            if (yard?.Rails == null) return false;
            Vector3 start = SurfaceWorld.PlayerStartPoint;
            float nearest = float.PositiveInfinity;
            Vector3Int target = default;
            foreach (var rail in yard.Rails.All)
            {
                var cell = rail.Cell;
                if (rail.Kind != RailKind.Flat || !SurfaceWorld.IsGroundCell(cell) || SurfaceWorld.StructureAt(cell) != null) continue;
                float distance = (RailNetwork.CenterPoint(rail) - start).sqrMagnitude;
                if (distance >= nearest) continue;
                target = cell;
                nearest = distance;
            }
            return float.IsFinite(nearest) && yard.RestoreCart(target);
        }

        static void RestoreCart(Minecart cart, MachineYard yard, MinecartSave saved, List<Inventory.Slot> displaced)
        {
            if (cart == null) return;
            cart.EndTravel();
            if (saved != null && saved.placed)
            {
                bool seated;
                if (IsCartCoordinate(saved.cellX) && IsCartCoordinate(saved.cellY) && IsCartCoordinate(saved.cellZ))
                {
                    var cell = new Vector3Int((int)saved.cellX, (int)saved.cellY, (int)saved.cellZ);
                    seated = yard != null && yard.RestoreCart(cell);
                    if (!seated) Debug.LogWarning($"[세이브] 수레 칸 {cell}에 레일이 없다 — 수레와 내용물을 환수한다");
                }
                else
                {
                    seated = TrySeatCartAtStart(yard);
                    string outcome = seated ? "시작점에 가까운 지상 평레일에 놓았다" : "안전한 지상 평레일이 없어 수레와 내용물을 환수한다";
                    Debug.LogWarning($"[세이브] 수레 좌표가 잘못됐다 ({saved.cellX}, {saved.cellY}, {saved.cellZ}) — {outcome}");
                }

                if (seated)
                {
                    cart.Inventory.Restore(saved.slotTypes, saved.slotCounts);
                    return;
                }
                AddRecoveredItem(displaced, ItemType.Minecart, 1);
                RecoverSlots(displaced, saved.slotTypes, saved.slotCounts, "수레");
            }
            cart.Inventory.Clear();
            cart.gameObject.SetActive(false);
        }

        static void RestorePlayer(Transform player, FirstPersonController controller, Vector3 position, float yaw, float pitch)
        {
            if (player == null) return;
            var cc = player.GetComponent<CharacterController>();
            bool enabled = cc != null && cc.enabled;
            if (enabled) cc.enabled = false;
            try
            {
                player.position = position;
                player.rotation = Quaternion.Euler(0f, yaw, 0f);
                controller?.RestoreLook(yaw, pitch);
            }
            finally { if (enabled) cc.enabled = true; }
        }

        static bool ResetAfterRestoreFailure(VoxelWorld world, Transform player, FirstPersonController controller,
                                             Inventory inventory, Finances finances, PickaxeRack rack, GameClock clock,
                                             Minecart cart, MachineYard yard, Hotbar hotbar, VehicleYard vehicles, Action finalizeRestore)
        {
            bool ok = true;
            void Reset(string label, Action action)
            {
                try { action(); }
                catch (Exception error)
                {
                    ok = false;
                    Debug.LogError($"[세이브] 새 게임 초기화 중 {label} 실패 — {error.Message}");
                }
            }

            Reset("차량", () => vehicles?.Clear());
            Reset("차량 카메라", () => vehicles?.RestoreCameraDistances(null));
            Reset("설치물", () => yard?.Clear());
            if (cart != null)
            {
                Reset("수레", () =>
                {
                    cart.EndTravel();
                    cart.gameObject.SetActive(false);
                    cart.Inventory.Clear();
                });
            }
            if (world != null)
            {
                Reset("지형", () =>
                {
                    world.seed = VoxelWorld.DefaultSeed;
                    world.Generate();
                });
            }
            Reset("플레이어", () =>
            {
                if (controller != null) controller.ResetForNewGame(SurfaceWorld.PlayerStartPoint);
                else RestorePlayer(player, null, SurfaceWorld.PlayerStartPoint, 90f, 0f);
            });
            Reset("시간", () => clock?.RestoreElapsed(0f));
            Reset("경제", () => finances?.Restore(Finances.StartingMoney, Finances.StartingDebt, false));
            Reset("인벤", () => inventory?.Clear());
            Reset("도구", () => rack?.Restore(null, null));
            Reset("핫바", () => hotbar?.Restore(-1));
            Reset("UI 동기화", () => finalizeRestore?.Invoke());
            return ok;
        }

        static int ReturnItem(ItemType type, int count, Inventory inventory, List<Inventory.Slot> recovery)
        {
            int moved = inventory?.Add(type, count) ?? 0;
            if (moved < count) recovery.Add(new Inventory.Slot { Type = type, Count = count - moved });
            return moved;
        }

        public const int RecoveryShopRadius = 8;
        static readonly List<Vector3Int> RecoveryCells = BuildRecoveryCells();

        static List<Vector3Int> BuildRecoveryCells()
        {
            Vector3 door = SurfaceWorld.ShopDoorPoint;
            var cells = new List<Vector3Int>();
            for (int x = (int)door.x - RecoveryShopRadius; x < (int)door.x + RecoveryShopRadius; x++)
            for (int z = (int)door.z - RecoveryShopRadius; z < (int)door.z + RecoveryShopRadius; z++)
            {
                var cell = new Vector3Int(x, 0, z);
                Vector3 offset = (Vector3)cell + new Vector3(0.5f, 0f, 0.5f) - door;
                // 상점 정문으로 이어지는 중앙 4m를 비운다.
                if (Mathf.Abs(offset.z) >= 2f && offset.sqrMagnitude <= RecoveryShopRadius * RecoveryShopRadius &&
                    SurfaceWorld.IsGroundCell(cell) && SurfaceWorld.StructureAt(cell) == null)
                    cells.Add(cell);
            }
            cells.Sort((a, b) =>
            {
                var center = new Vector3(0.5f, 0f, 0.5f);
                int byDistance = ((Vector3)a + center - door).sqrMagnitude.CompareTo(((Vector3)b + center - door).sqrMagnitude);
                if (byDistance != 0) return byDistance;
                int byX = a.x.CompareTo(b.x);
                return byX != 0 ? byX : a.z.CompareTo(b.z);
            });
            return cells;
        }

        static void StoreRecovery(VehicleYard vehicles, MachineYard yard, List<Inventory.Slot> items, ref LoadReport report)
        {
            StorageBox vault = null;
            int nextCell = 0;
            foreach (var slot in items)
            {
                int remaining = slot.Count;
                while (remaining > 0)
                {
                    if (vault != null)
                    {
                        int stored = vault.Inventory.Add(slot.Type, remaining);
                        report.RecoveryStoredItems += stored;
                        remaining -= stored;
                        if (remaining == 0) break;
                    }

                    vault = null;
                    while (yard != null && nextCell < RecoveryCells.Count && vault == null)
                    {
                        var cell = RecoveryCells[nextCell++];
                        if (!yard.CanInstallBox(cell, out _)) continue;
                        vault = yard.RestoreBox(cell, 90f, StorageTier.Vault);
                        if (vault != null) report.RecoveryVaults++;
                    }

                    if (vault != null) continue;
                    if (vehicles != null)
                    {
                        vehicles.PendingRecovery.Add(new Inventory.Slot { Type = slot.Type, Count = remaining });
                        report.RecoveryPendingItems += remaining;
                    }
                    else Debug.LogWarning($"[세이브] {slot.Type} {remaining}개를 보관할 인벤·금고·보관 대기가 없다");
                    break;
                }
            }
        }

        static LoadReport FingerprintMismatch(LoadReport report, SaveFile file)
        {
            string message = "지형 생성 규칙이 이 파일을 저장할 때와 달라서 읽을 수 없다 (지형 지문 불일치)";
            Debug.LogWarning($"[세이브] 불러오기 거부 — {message}: 파일 {file.terrainFingerprint}");
            report.Status = LoadStatus.VersionMismatch;
            report.Message = message;
            return report;
        }

        /// <summary>
        /// 파일을 읽어 월드와 상태에 적용한다.
        ///
        /// 월드는 저장된 시드로 **다시 생성한 뒤** 델타를 얹는다.
        /// 지금 화면에 있는 월드에 그냥 덮어쓰면, 저장 후에 판 자리가 남아 있게 된다.
        ///
        /// **복원 순서(규칙)**: 지형 → 광맥 표 → 입구 단계 → 플레이어 → 경제 → 인벤 → 설치물 → 핫바 → 수레 → **차량(맨 마지막)**.
        /// 차량은 지형 콜라이더가 있어야 설 바닥이 있고, 설치물이 있어야 "설치물은 장애물" 칸 검사가 맞으며, 플레이어 위치가 정해진 뒤라야 탑승/하차를 정리할 수 있다.
        /// <paramref name="vehicles"/> 가 있으면 파일에 차량이 없어도 월드의 차량을 **항상 먼저 전부 치운다** (저장 후에 꺼낸 차량이 불러온 월드에 남으면 안 된다).
        /// </summary>
        public static LoadReport Load(VoxelWorld world, Transform player, FirstPersonController controller,
                                      Inventory inventory, Finances finances, PickaxeRack rack, GameClock clock,
                                      string path = null, Minecart cart = null,
                                      MachineYard yard = null, Hotbar hotbar = null,
                                      VehicleYard vehicles = null, Action finalizeRestore = null)
        {
            var watch = Stopwatch.StartNew();
            var report = Read(out var file, path);
            if (!report.Ok)
            {
                watch.Stop();
                if (report.Status != LoadStatus.NoFile) Debug.LogWarning($"[세이브] 불러오기 거부 — {report.Message}");
                return report;
            }

            // 입구 확장 단계(v16)도 월드를 건드리기 전에 거른다 — Generate 뒤에 발견하면 월드는 이미 새로 만들어져 굴착이 날아간 뒤다.
            if (!EntranceStages.IsValid(file.entranceStage))
            {
                watch.Stop();
                string message = $"입구 확장 단계가 손상됐다: {file.entranceStage} ({EntranceStages.First}~{EntranceStages.Last} 이어야 한다)";
                Debug.LogError($"[세이브] 불러오기 거부 — {message}");
                return new LoadReport { Status = LoadStatus.Corrupt, Path = report.Path, FileVersion = file.version, Message = message };
            }

            // 월드를 건드리기 **전에** 델타를 전부 해독·검증한다. 깨진 델타를 Generate 뒤에 발견하면 월드는 이미
            // 처음 상태로 돌아가 굴착이 날아가고 경제·플레이어만 그대로인 어정쩡한 상태가 된다.
            VoxelDelta.Decoded decoded = null;
            if (world != null)
            {
                try
                {
                    // 밀도 구간과 재질 구간(v15)을 같은 try 에서 전부 풀어 검증한다 — 둘 다 Generate 전에 거부해야 월드가 안 다친다.
                    byte[] blob = string.IsNullOrEmpty(file.terrainDelta)
                        ? Array.Empty<byte>()
                        : Convert.FromBase64String(file.terrainDelta);
                    byte[] materialBlob = string.IsNullOrEmpty(file.materialDelta)
                        ? Array.Empty<byte>()
                        : Convert.FromBase64String(file.materialDelta);
                    decoded = VoxelDelta.Decode(blob, materialBlob);
                }
                catch (Exception e)
                {
                    watch.Stop();
                    Debug.LogError($"[세이브] 불러오기 거부 — 지형 델타가 손상됐다: {e.Message}");
                    return new LoadReport
                    {
                        Status = LoadStatus.Corrupt, Path = report.Path,
                        Message = $"지형 델타가 손상됐다: {e.Message}",
                    };
                }

                // 지문을 월드를 건드리기 전에 대조한다. 같은 시드의 지형이 이미 만들어져 있으면 그 지문을 쓰고,
                // 시드가 다르면(= 현재 월드는 다른 시드라 지문이 없다) 임시 필드에 그 시드로 한 번 만들어 대조한다 — 0.2~0.3초지만
                // 시드가 다른 파일일 때만 든다. 안 그러면 Generate 가 옛 월드를 부순 뒤에야 지문 불일치를 알게 되어
                // 플레이어·설치물은 옛 게임인데 지형만 다른 시드의 처음 상태가 된다.
                string expected = file.terrainFingerprint;
                if (!string.IsNullOrEmpty(expected))
                {
                    string actual = FingerprintForSeed(world, file.seed);
                    if (expected != actual)
                    {
                        watch.Stop();
                        return FingerprintMismatch(report, file);
                    }
                }
            }

            // 차량 항목(v16)도 월드를 건드리기 전에 거른다: 종류가 범위 밖이거나 같은 종류가 둘이면 그 항목만 건너뛰고 경고한다 (상자 티어 범위 검사와 같은 패턴 — 파일 전체를 거부하지 않는다).
            var displaced = new List<Inventory.Slot>();
            var vehicleEntries = ReadVehicles(file, displaced);

            try
            {
                if (world != null)
                {
                    bool mismatch = false;
                    world.seed = file.seed;
                    // 저장된 시드로 처음 상태를 되만들고, 메쉬를 만들기 전에 델타를 얹는다 (처음 상태 메쉬를 한 번 만들고 버리지 않는다).
                    world.Generate(w =>
                    {
                        string expected = file.terrainFingerprint;
                        if (!string.IsNullOrEmpty(expected) && expected != w.PristineFingerprint.ToString("x8"))
                        {
                            mismatch = true;   // 시드가 달라 사전 대조를 못 한 경우 — 델타를 얹지 않고 처음 상태로 둔다
                            return;
                        }
                        report.RestoredSamples = VoxelDelta.Apply(decoded, w);   // 밀도와 재질을 같은 콜백에서 얹는다
                        report.RestoredMaterialSamples = decoded.TotalMaterialSamples;
                    });

                    if (mismatch) throw new InvalidDataException("재생성된 지형의 지문이 저장 파일과 다르다");

                    // 치트 광맥 원점 표: 지형(밀도+재질)이 다 복원된 **뒤**에, 인벤·설치물(추출기가 이 표로 광맥을 찾는다)보다 **앞**에서 되살린다.
                    // Generate 가 표를 비웠으므로 저장된 목록으로 다시 세운다 — 재질과 안 맞는 항목은 경고하고 건너뛴다.
                    report.RestoredVeinOverrides = world.RebuildVeinOverrides(ReadVeinOverrides(file));

                    // 입구 확장 단계 (v16): 지형은 위 델타가 이미 복원했다 — **정수만 세운다, 다시 파지 않는다.** 다시 파면(min 이라 멱등이긴 하지만)
                    // 확장 뒤에 평탄화로 채운 바닥을 도로 깎는다. Generate 가 1 로 되돌려 둔 값을 파일 값으로 다시 세운다.
                    world.SetEntranceStage(file.entranceStage);
                    report.RestoredEntranceStage = file.entranceStage;
                }

                // 차를 타고 있었다면 먼저 내린다 — 탑승 중에는 플레이어 CC 가 꺼져 있어 아래 위치 대입이 먹히지 않는다. 일으켜 세우는 쪽은 RiderReleased 구독자(인터랙터)다.
                vehicles?.ReleaseRiders();

                if (player != null)
                {
                    var p = file.player;
                    if (p == null || !IsFinitePosition(p.posX, p.posY, p.posZ))
                    {
                        Debug.LogWarning("[세이브] 플레이어 위치가 없거나 NaN 또는 무한대다 — 지상 시작점에 놓는다");
                        RestorePlayer(player, controller, SurfaceWorld.PlayerStartPoint, 90f, 0f);
                    }
                    else
                    {
                        float yaw = float.IsFinite(p.yaw) ? p.yaw : 90f;
                        float pitch = float.IsFinite(p.pitch) ? p.pitch : 0f;
                        if (yaw != p.yaw || pitch != p.pitch) Debug.LogWarning("[세이브] 플레이어 시선이 NaN 또는 무한대다 — 시작 시선을 사용한다");
                        RestorePlayer(player, controller, new Vector3(p.posX, p.posY, p.posZ), yaw, pitch);
                    }
                }

                if (file.economy != null) finances?.Restore(file.economy.money, file.economy.debt, file.economy.bankrupt);
                float elapsed = file.economy?.elapsedGameSeconds ?? 0f;
                if (!float.IsFinite(elapsed)) Debug.LogWarning("[세이브] 경과 시간이 NaN 또는 무한대다 — 0일차로 복원한다");
                clock?.RestoreElapsed(float.IsFinite(elapsed) ? elapsed : 0f);
                // 인벤(핫바 0~8 + 곡괭이 + 설치물 재고)을 먼저 되돌리고, 그 위에 장착을 얹는다.
                // 인벤 복원이 Changed 를 쏘면 랙이 "장착 곡괭이가 아직 있나" 를 스스로 맞추지만,
                // 파일에 적힌 장착 티어가 최종이다.
                inventory?.Restore(file.inventory?.slotTypes, file.inventory?.slotCounts);

                if (rack != null)
                {
                    int savedTier = file.pickaxes?.equipped ?? -1;
                    bool knownTier = ValidByteEnum<PickaxeTier>(savedTier);
                    if (!knownTier && savedTier != -1) Debug.LogWarning($"[세이브] 장착 도구 종류 {savedTier}는 알 수 없다 — 장착하지 않는다");
                    PickaxeTier? equipped = knownTier
                        ? (PickaxeTier)savedTier
                        : (PickaxeTier?)null;
                    rack.Restore(null, equipped);
                }

                RestoreMachines(file, yard, displaced);

                // 고른 칸만 되돌린다. 칸 내용은 인벤이 이미 복원했다.
                // SelectionChanged 를 안 쏘는 이유는 Hotbar.Restore 주석에 있다 (곡괭이 장착의 원천은 하나여야 한다).
                hotbar?.Restore(file.hotbar?.selected ?? -1);

                // 수레: RestoreMachines 가 레일을 다시 세운 뒤에 그 칸에 놓는다(Yard.Clear 가 내려 두었다).
                // 달리던 중이었어도 그 칸에 정렬돼 선다 — 폴리라인은 옛것이라 이어 달리지 않는다 (탄 사람은 내린다).
                RestoreCart(cart, yard, file.minecart, displaced);

                // 차량: 맨 마지막. 지형 콜라이더·설치물·플레이어 위치가 다 정해진 뒤에, 월드의 차량을 항상 전부 치우고 파일의 것을 다시 세운다.
                var overflow = new List<Inventory.Slot>();
                if (vehicles != null)
                {
                    Physics.SyncTransforms();   // Generate 가 방금 만든 지형 콜라이더를 아래 설치 판정 질의가 보게 한다
                    RestoreVehicles(vehicles, vehicleEntries, inventory, overflow, ref report);
                    vehicles.RestoreCameraDistances(file.vehicleCameraDistances, file.vehicleFirstPerson);
                }
                foreach (var slot in displaced) ReturnItem(slot.Type, slot.Count, inventory, overflow);
                if (vehicles != null) RecoverSlots(overflow, file.vehicleRecovery?.slotTypes, file.vehicleRecovery?.slotCounts, "보관 대기");
                if (overflow.Count > 0) StoreRecovery(vehicles, yard, overflow, ref report);
                finalizeRestore?.Invoke();

                watch.Stop();
                report.Milliseconds = watch.Elapsed.TotalMilliseconds;
                report.Message = "불러왔다";
                if (report.RecoveryStoredItems > 0)
                    report.Message += $" · 상점 옆 금고에 환수 물품 {report.RecoveryStoredItems:N0}개 보관";
                if (report.RecoveryPendingItems > 0)
                    report.Message += $" · 환수 물품 {report.RecoveryPendingItems:N0}개 보관 대기. 상점 옆 자리를 비운 뒤 저장하고 불러오면 금고에 옮긴다";
                Debug.Log($"[세이브] 불러오기 완료 — 되돌린 표본 {report.RestoredSamples:N0}개, 재질 표본 {report.RestoredMaterialSamples:N0}개, " +
                          $"치트 광맥 {report.RestoredVeinOverrides}개, 입구 {report.RestoredEntranceStage}단계, 차량 {report.RestoredVehicles}대" +
                          (report.ReturnedVehicles > 0 ? $"(환수 {report.ReturnedVehicles}대)" : "") +
                          $", {report.Milliseconds:0.0} ms\n        {report.Path}");
                return report;
            }
            catch (Exception e)
            {
                Debug.LogError($"[세이브] 불러오기 실패 — {e.GetType().Name}: {e.Message}");
                bool reset = ResetAfterRestoreFailure(world, player, controller, inventory, finances, rack, clock, cart, yard, hotbar, vehicles, finalizeRestore);
                watch.Stop();
                return new LoadReport
                {
                    Status = LoadStatus.Corrupt, Path = report.Path,
                    FileVersion = report.FileVersion, Milliseconds = watch.Elapsed.TotalMilliseconds,
                    RestoreFailed = true, ResetToNewGame = reset,
                    Message = $"불러오기 실패: {e.Message}",
                };
            }
        }
    }
}
