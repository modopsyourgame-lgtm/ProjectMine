using System;
using System.Collections.Generic;
using ProjectMine.Items;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 차량 3종의 소유·설치·철거·복원·조회·틱. <see cref="MachineYard"/> 의 차량판이다 — 병렬 경로이고, 둘 사이 의존은 **VehicleYard → MachineYard 한 방향**(차량이 설치물 점유를 읽는다)이다.
    /// 반대 방향("차량이 선 칸에 설치물을 못 놓는다")은 MachineYard 쪽 훅이 <see cref="ExtraOccupantName"/> 을 부른다.
    ///
    /// **종류당 한 대.** <see cref="Build"/> 가 종류마다 하나씩 만들어 꺼 둔다(수레 <c>BuildCart</c> 선례). 설치 = 켜고 놓기, 철거 = 끄기. 만들어 두고 켜고 끄는 쪽이 세이브 복원이 단순하다.
    ///
    /// **설치 판정**(<see cref="CanInstall"/>, 사유는 한국어 짧은 문구): ① 캡슐이 지형·지상·박스 콜라이더와 안 겹침(<c>Physics.CheckCapsule</c>, 반지름 x0.98) ② 밀도 장 보조 검사(몸 안 표본이 전부 공기 — 상점·경사로 박스는 장 밖이라
    /// ①이 맡고, 통째 고체인 청크는 콜라이더가 없어 ①이 못 본다) ③ 바로 아래 지면이 있다(SphereCast) ④ 설치물 칸 점유 없음(<see cref="MachineYard.HasObstacleAt"/>; 입구 경사로 표면 레일은 장애물이 아니다)
    /// ⑤ 다른 차량·플레이어 캡슐과 안 겹침. 광산 밖 가장자리 낙하 방지는 범위 밖이다.
    ///
    /// **틱.** <c>Update → Step(Time.deltaTime)</c> — MachineYard 와 같다(테스트는 <c>enabled = false</c> 하고 <see cref="Step"/> 을 직접 부른다). 입력은 <see cref="Vehicle.Input"/> 에 이미 들어 있다.
    /// 서 있는 차량은 아무것도 안 한다. 단 <see cref="VoxelWorld.Revision"/> 이 바뀌면(굴착·평탄화) 몇 프레임 Tick 을 돌려 재안착한다 — 굴착은 허용이고 차는 중력으로 내려앉는다.
    /// </summary>
    public sealed class VehicleYard : MonoBehaviour
    {
        public VoxelWorld world;

        /// <summary>설치물 점유 질의 (<see cref="MachineYard.HasObstacleAt"/>). null 이면 설치물을 장애물로 보지 않는다 (설치물이 없는 리그).</summary>
        public MachineYard Machines { get; set; }

        /// <summary>
        /// 설치가 한 개를 빼고 철거가 한 개 + 내용물을 돌려주는 플레이어 인벤. null 이면(에디터 스크린샷 리그) 재고 검사 없이 놓고 철거한 것은 그냥 사라진다.
        /// <see cref="ItemOf"/> 가 비어 있어도 마찬가지다.
        /// </summary>
        public Inventory PlayerInventory { get; set; }

        /// <summary>
        /// 이 종류의 인벤 아이템 (차량 아이템은 개별 데이터가 없는 <c>Slot{Type,Count}</c> 라 종류당 ItemType 하나다). 아이템 등록(상점·핫바 단계)이 채운다.
        /// null 이거나 <see cref="ItemType.None"/> 을 돌려주면 아이템을 소비/회수하지 않는다.
        /// </summary>
        public Func<VehicleKind, ItemType> ItemOf { get; set; }

        /// <summary>플레이어 CharacterController — 설치 자리가 서 있는 플레이어와 겹치지 않게 한다. null 이면 검사하지 않는다.</summary>
        public CharacterController PlayerBody { get; set; }

        // ── 문구 ──

        public const string OnlyOneReason = "차량은 종류마다 한 대뿐이다";
        public const string NoRoomReason = "차가 들어갈 자리가 없다 (벽·천장)";
        public const string NoFloorReason = "바닥이 필요하다";
        public const string PlayerReason = "서 있는 자리에는 놓을 수 없다";
        public const string NotPlacedReason = "설치된 차량이 없다";
        public const string RiddenReason = "타고 있는 차량은 걷을 수 없다";
        public const string MovingReason = "달리는 중이다";
        public const string InventoryFullReason = "인벤이 가득 차서 회수할 수 없다";

        /// <summary>
        /// 하차 후보(<see cref="TryFindDismountSpot"/>)가 전부 막혔을 때 **그래도 내려 주면서** 띄우는 안내. 예전엔 "내릴 자리가 없다" 로 거부하고 탑승을 유지했는데, 탑승 중에는 굴착·철거(X)·Q 가
        /// 전부 막혀 있어서 좁은 굴(수직 드릴 갱도 바닥)에서 영원히 못 내리는 소프트락이 됐다. 이제는 차 안(좌석 자리)에 내려 준다 — 플레이어는 차량을 통과하므로 해롭지 않고, 내린 뒤엔 굴착·X 철거로 빠져나올 수 있다.
        /// </summary>
        public const string CrampedDismountNotice = "내릴 자리가 좁아 차 안에서 내렸다";

        /// <summary>낙하 구제 때 띄우는 안내 (<see cref="FellOutOfWorld"/>).</summary>
        public const string FellNotice = "월드 밖으로 떨어져 마지막 지면으로 되돌렸다";

        /// <summary>설치 자리 밑에서 지면을 찾는 거리 (m). 이보다 더 떠 있으면 "바닥이 필요하다".</summary>
        public const float FloorReach = 0.6f;

        /// <summary>충돌 캡슐 검사의 반지름 배율 — 캡슐을 바닥에 딱 붙이면 Surface Nets 모따기(얕은 V) 때문에 ~1cm 걸린다 (플레이어 진단과 같은 선례).</summary>
        public const float OverlapRadiusScale = 0.98f;

        readonly Vehicle[] vehicles = new Vehicle[VehicleSpec.KindCount];
        readonly float[] cameraDistances = new float[VehicleSpec.KindCount];
        readonly bool[] cameraFirstPerson = new bool[VehicleSpec.KindCount];

        public float CameraDistance(VehicleKind kind)
        {
            float distance = cameraDistances[(int)kind];
            return distance > 0f ? distance : VehicleSpec.CameraDistances(kind).Default;
        }

        public bool CameraFirstPerson(VehicleKind kind) => cameraFirstPerson[(int)kind];

        public float SetCameraDistance(VehicleKind kind, float distance, bool firstPerson = false)
        {
            var limits = VehicleSpec.CameraDistances(kind);
            float selected = float.IsNaN(distance) || float.IsInfinity(distance) || distance <= 0f
                ? limits.Default : Mathf.Clamp(distance, limits.Min, limits.Max);
            cameraDistances[(int)kind] = selected;
            cameraFirstPerson[(int)kind] = firstPerson && selected == limits.Min;
            return selected;
        }

        public float[] CaptureCameraDistances()
        {
            var distances = new float[VehicleSpec.KindCount];
            for (int i = 0; i < distances.Length; i++)
                distances[i] = CameraDistance((VehicleKind)i);
            return distances;
        }

        public bool[] CaptureCameraFirstPerson() => (bool[])cameraFirstPerson.Clone();

        public void RestoreCameraDistances(float[] distances, bool[] firstPerson = null)
        {
            for (int i = 0; i < cameraDistances.Length; i++)
                SetCameraDistance((VehicleKind)i, distances != null && i < distances.Length ? distances[i] : 0f,
                    firstPerson != null && i < firstPerson.Length && firstPerson[i]);
        }
        readonly VehicleMotor[] motors = new VehicleMotor[VehicleSpec.KindCount];
        readonly List<Vector3Int> cellBuffer = new List<Vector3Int>(64);
        Func<Vector3Int, bool> obstacleQuery;

        // ── 소유 ──

        /// <summary>
        /// 이 종류의 차량을 만들어 꺼 둔다. 이미 있으면 그 객체를 돌려준다 (종류당 한 대). 실체는 이 야드의 자식이라 월드(청크)와 수명이 다르다.
        /// <paramref name="bodyMaterial"/> 이 null 이면 상자가 기본 재질이다 (에디터 리그·테스트).
        /// </summary>
        public Vehicle Build(VehicleKind kind, Material bodyMaterial = null, Material markerMaterial = null)
        {
            int i = (int)kind;
            if (!VehicleSpec.IsValid(i)) return null;
            if (vehicles[i] != null) return vehicles[i];

            var go = new GameObject($"Vehicle_{VehicleSpec.DisplayName(kind)}");
            go.transform.SetParent(transform, false);
            var vehicle = go.AddComponent<Vehicle>();
            vehicle.Configure(kind, bodyMaterial, markerMaterial);
            go.SetActive(false);   // 설치되기 전엔 없는 것과 같다. 위치는 Install/Restore 가 정한다.

            vehicles[i] = vehicle;
            motors[i] = vehicle.Motor;
            return vehicle;
        }

        /// <summary>세 종류를 전부 만들어 꺼 둔다. <paramref name="bodyMaterialFor"/> 가 종류별 몸통 재질을 준다 (null 이면 기본 재질).</summary>
        public void BuildAll(Func<VehicleKind, Material> bodyMaterialFor = null, Material markerMaterial = null)
        {
            for (int i = 0; i < VehicleSpec.KindCount; i++)
            {
                var kind = (VehicleKind)i;
                Build(kind, bodyMaterialFor?.Invoke(kind), markerMaterial);
            }
        }

        /// <summary>이 종류의 실체 (설치 여부와 무관). <see cref="Build"/> 전이면 null.</summary>
        public Vehicle Get(VehicleKind kind)
        {
            int i = (int)kind;
            return VehicleSpec.IsValid(i) ? vehicles[i] : null;
        }

        public bool IsPlaced(VehicleKind kind)
        {
            var v = Get(kind);
            return v != null && v.IsPlaced;
        }

        /// <summary>지금 설치돼 있는 차량 수 (0~3).</summary>
        public int PlacedCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < vehicles.Length; i++)
                    if (vehicles[i] != null && vehicles[i].IsPlaced) n++;
                return n;
            }
        }

        // ── 설치 ──

        /// <summary>
        /// 조준한 점(<paramref name="point"/>)과 면의 법선(<paramref name="normal"/>)에서 차의 **발 위치**를 구한다. 캡슐은 면에서 법선 방향으로 (r + skin) 떨어진 곳에 중심 구가 오도록 놓는다:
        /// 평지(법선 위)에서는 발 = 점 + skin 이라 지면 위에 사뿐히 서고, 입구 경사로(29°)처럼 기운 면에서는 구가 면에 박히지 않고 면 위에 얹힌다.
        /// </summary>
        public static Vector3 FootFor(VehicleKind kind, Vector3 point, Vector3 normal)
        {
            float r = VehicleSpec.ControllerRadius(kind), skin = VehicleSpec.SkinWidth(kind);
            Vector3 n = normal.sqrMagnitude > 0.25f ? normal.normalized : Vector3.up;
            Vector3 center = point + n * (r + skin);
            return center - Vector3.up * r;
        }

        /// <summary>
        /// 이 자리에 차량을 놓을 수 있는가. 거부면 false 와 한국어 사유. <paramref name="normal"/> 은 조준면의 법선(지형·지상 평면·입구 경사로 모두 허용)이고,
        /// 캡슐이 직립 대칭이라 <paramref name="yawDeg"/> 는 판정에 영향이 없다 (설치할 때 차체 방향이 된다).
        /// </summary>
        public bool CanInstall(VehicleKind kind, Vector3 point, Vector3 normal, float yawDeg, out string reason)
        {
            var v = Get(kind);
            if (v == null) { reason = "차량이 없다"; return false; }
            if (v.IsPlaced) { reason = OnlyOneReason; return false; }
            return CheckSeat(v, FootFor(kind, point, normal), true, 0f, out reason);
        }

        /// <summary><see cref="CanInstall"/> 의 평지(법선 위) 판.</summary>
        public bool CanInstall(VehicleKind kind, Vector3 point, float yawDeg, out string reason) =>
            CanInstall(kind, point, Vector3.up, yawDeg, out reason);

        /// <summary>
        /// 차량을 놓는다. <paramref name="fromSlot"/> 이 지정되면 그 핫바 칸에서, 아니면 종류로 인벤에서 아이템 한 개를 뺀다 (<see cref="PlayerInventory"/>·<see cref="ItemOf"/> 가 있을 때).
        /// 판정(<see cref="CanInstall"/>)을 통과하지 못하거나 아이템을 못 빼면 false 이고 아무것도 안 바뀐다.
        /// </summary>
        public bool Install(VehicleKind kind, Vector3 point, Vector3 normal, float yawDeg, int fromSlot = -1)
        {
            if (!CanInstall(kind, point, normal, yawDeg, out _)) return false;
            if (!Consume(kind, fromSlot)) return false;
            Place(Get(kind), FootFor(kind, point, normal), yawDeg);
            Debug.Log($"[차량] 설치 — {VehicleSpec.DisplayName(kind)} @ {Get(kind).Foot:0.00}");
            return true;
        }

        /// <summary><see cref="Install"/> 의 평지 판.</summary>
        public bool Install(VehicleKind kind, Vector3 point, float yawDeg, int fromSlot = -1) =>
            Install(kind, point, Vector3.up, yawDeg, fromSlot);

        /// <summary>
        /// 세이브 복원 전용 — 재고 검사 없이 놓는다. 발 위치(<paramref name="foot"/>)가 저장된 값 그대로다. **놓을 수 없으면 false 이고 아무것도 안 바뀐다** — 호출자가 차량과 내용물을
        /// 인벤으로 환수한다 (수레 복원 선례): 캡슐이 벽에 묻힘 · 몸이 고체 속 · 바닥 없음 · 설치물 칸 · 다른 차량. (서 있는 플레이어와의 겹침은 보지 않는다 — 플레이어는 차량을 통과한다.)
        /// 설치물 칸 판정만 <see cref="RestoreObstacleTolerance"/> 만큼 너그럽다 — 벽에 바짝 붙여 세운 차(모터가 0.5mm 이내 침투를 풀린 것으로 본다)가 저장→불러오기에서 거부되지 않게.
        /// </summary>
        public bool Restore(VehicleKind kind, Vector3 foot, float yawDeg, int[] slotTypes, int[] slotCounts) =>
            Restore(kind, foot, yawDeg, slotTypes, slotCounts, out _);

        /// <summary><see cref="Restore(VehicleKind, Vector3, float, int[], int[])"/> 에 거부 사유(한국어 짧은 문구)를 더한 판. 불러오기 로그가 사유를 남긴다.</summary>
        public bool Restore(VehicleKind kind, Vector3 foot, float yawDeg, int[] slotTypes, int[] slotCounts, out string reason)
        {
            var v = Get(kind);
            if (v == null) { reason = "차량이 없다"; return false; }
            if (v.IsPlaced) { reason = OnlyOneReason; return false; }
            if (!CheckSeat(v, foot, false, RestoreObstacleTolerance, out reason)) return false;
            Place(v, foot, yawDeg);
            v.Inventory.Restore(slotTypes, slotCounts);
            return true;
        }

        public const int RestoreSearchRadius = 4;
        public const float RestoreSearchHeight = 1.5f;
        static readonly List<Vector2Int> RestoreOffsets = BuildRestoreOffsets();

        static List<Vector2Int> BuildRestoreOffsets()
        {
            var offsets = new List<Vector2Int>();
            for (int x = -RestoreSearchRadius; x <= RestoreSearchRadius; x++)
            for (int z = -RestoreSearchRadius; z <= RestoreSearchRadius; z++)
                if (x * x + z * z <= RestoreSearchRadius * RestoreSearchRadius)
                    offsets.Add(new Vector2Int(x, z));

            offsets.Sort((a, b) =>
            {
                int byDistance = a.sqrMagnitude.CompareTo(b.sqrMagnitude);
                if (byDistance != 0) return byDistance;
                int byX = a.x.CompareTo(b.x);
                return byX != 0 ? byX : a.y.CompareTo(b.y);
            });
            return offsets;
        }

        // 저장 위치와 비슷한 층에서만 바닥을 찾는다. 공중 좌표 아래 멀리 있는 굴까지 떨어뜨리지 않는다.
        internal bool RestoreNearby(VehicleKind kind, Vector3 savedFoot, float yaw, int[] types, int[] counts, out Vector3 foot)
        {
            var v = Get(kind);
            if (v != null && !v.IsPlaced)
            {
                int mask = PhysicsLayers.VehicleMask();
                foreach (Vector2Int offset in RestoreOffsets)
                {
                    Vector3 from = savedFoot + new Vector3(offset.x, RestoreSearchHeight, offset.y);
                    if (!Physics.Raycast(from, Vector3.down, out var ground, 2f * RestoreSearchHeight, mask, QueryTriggerInteraction.Ignore))
                        continue;

                    Vector3 candidate = FootFor(kind, ground.point, ground.normal);
                    Vector3 difference = candidate - savedFoot;
                    float distanceSquared = difference.x * difference.x + difference.z * difference.z;
                    if (Mathf.Abs(difference.y) > RestoreSearchHeight || distanceSquared > RestoreSearchRadius * RestoreSearchRadius)
                        continue;
                    if (!CheckSeat(v, candidate, false, 0f, out _)) continue;

                    Place(v, candidate, yaw);
                    v.Inventory.Restore(types, counts);
                    foot = candidate;
                    return true;
                }
            }
            foot = default;
            return false;
        }

        // 보관 공간이 비면 다음 불러오기에서 일반 금고에 담는다. 그전에는 세이브가 보존한다.
        internal readonly List<Inventory.Slot> PendingRecovery = new List<Inventory.Slot>();

        // 판매나 치트가 보관 중인 차량을 다시 지급하지 않도록 한다.
        public bool HasStoredVehicleItem(VehicleKind kind)
        {
            ItemType item = ItemDatabase.ItemOf(kind);
            foreach (var slot in PendingRecovery)
                if (slot.Type == item) return true;

            if (Machines != null)
                foreach (var box in Machines.Boxes)
                    if (box.Inventory.TotalCount(item) > 0) return true;
            return false;
        }

        /// <summary>복원 때 설치물 칸 판정에서 발자국 반지름에서 빼 주는 허용치 (m) — 모터의 설치물 침투 허용(0.5mm)보다 조금 크다.</summary>
        public const float RestoreObstacleTolerance = 0.0006f;

        void Place(Vehicle v, Vector3 foot, float yawDeg)
        {
            v.gameObject.SetActive(true);
            v.IsRidden = false;
            v.Seat(foot, yawDeg);
            v.SeenRevision = world != null ? world.Revision : 0;
        }

        /// <summary>핫바 칸(fromSlot ≥ 0)이나 종류로 아이템 한 개를 뺀다. 인벤이나 아이템 연결이 없으면 성공으로 친다 (리그).</summary>
        bool Consume(VehicleKind kind, int fromSlot)
        {
            if (PlayerInventory == null) return true;
            var item = ItemOf != null ? ItemOf(kind) : ItemType.None;
            if (item == ItemType.None) return true;
            if (fromSlot >= 0)
            {
                var slot = PlayerInventory.GetSlot(fromSlot);
                if (slot.Type != item || slot.Count <= 0) return false;
                return PlayerInventory.TakeFromSlot(fromSlot, 1) == 1;
            }
            return PlayerInventory.Remove(item, 1) == 1;
        }

        // ── 철거 ──

        /// <summary>
        /// 철거할 수 있는가 — 설치돼 있고, 탑승 중이 아니고, 달리는 중이 아니고, **내용물 전부 + 차량 아이템 한 개가 플레이어 인벤에 전부 들어간다**.
        /// 인벤이 모자라면 사유는 <see cref="InventoryFullReason"/> (내용물은 절대 사라지지 않는다).
        /// </summary>
        public bool CanRemove(VehicleKind kind, out string reason)
        {
            var v = Get(kind);
            if (v == null || !v.IsPlaced) { reason = NotPlacedReason; return false; }
            if (v.IsRidden) { reason = RiddenReason; return false; }
            if (v.IsMoving) { reason = MovingReason; return false; }
            if (!CanTakeBackWithContents(kind, v.Inventory)) { reason = InventoryFullReason; return false; }
            reason = null;
            return true;
        }

        /// <summary>
        /// 철거. 차량 아이템 한 개와 **안에 든 것까지** 인벤으로 돌아온다. 전부 들어갈 자리가 없으면 아무것도 안 바뀐다.
        /// 순서: 판정 → 내용물 이동 → (전부 옮겨졌을 때만) 끄고 아이템을 준다. 실체는 파괴하지 않고 끈다 — 종류당 하나뿐이라 다음 설치가 다시 켠다.
        /// </summary>
        public bool Remove(VehicleKind kind)
        {
            if (!CanRemove(kind, out _)) return false;
            var v = Get(kind);
            if (!MoveContentsToPlayer(v.Inventory, out int moved)) return false;

            v.IsRidden = false;
            v.Input = default;
            v.gameObject.SetActive(false);
            var item = ItemOf != null ? ItemOf(kind) : ItemType.None;
            if (PlayerInventory != null && item != ItemType.None) PlayerInventory.Add(item, 1);
            Debug.Log($"[차량] 철거 — {VehicleSpec.DisplayName(kind)}" + (moved > 0 ? $", 안에 있던 {moved}개도 인벤으로" : ""));
            return true;
        }

        /// <summary>차량 아이템 한 개와 내용물 전부가 한꺼번에 플레이어 인벤에 들어가는가 (<see cref="MachineYard.CanTakeBackWithContents"/> 와 같은 규칙).</summary>
        bool CanTakeBackWithContents(VehicleKind kind, Inventory contents)
        {
            if (PlayerInventory == null) return true;
            var wanted = contents != null ? contents.Contents() : new List<Inventory.Slot>();
            var item = ItemOf != null ? ItemOf(kind) : ItemType.None;
            if (item != ItemType.None) wanted.Insert(0, new Inventory.Slot { Type = item, Count = 1 });
            return PlayerInventory.CanAcceptAll(wanted);
        }

        /// <summary>
        /// 내용물을 플레이어 인벤으로 옮긴다. 실제로 들어간 만큼만 차량에서 빼므로 시뮬레이션(CanAcceptAll)과 어긋나도 남은 것은 차량 안에 그대로다 — 그때는 false.
        /// 플레이어 인벤이 없으면(리그) 옮길 곳이 없어 내용물은 그대로 남고 true 다.
        /// </summary>
        bool MoveContentsToPlayer(Inventory contents, out int moved)
        {
            moved = 0;
            if (PlayerInventory == null || contents == null) return true;
            foreach (var slot in contents.Contents())
            {
                int added = PlayerInventory.Add(slot.Type, slot.Count);
                contents.Remove(slot.Type, added);
                moved += added;
            }
            if (contents.TotalCount() > 0)
            {
                Debug.LogError($"[차량] 내용물 {contents.TotalCount()}개가 인벤에 못 들어갔다 — 철거를 멈춘다 (자리 검사와 실제 넣기가 어긋났다)");
                return false;
            }
            return true;
        }

        /// <summary>전부 치운다 (세이브 불러오기 직전). 꺼 두고 내용물을 비운다 — 환수 없음(세이브가 진실이다). 타고 있던 사람은 먼저 내린다(<see cref="ReleaseRiders"/>).</summary>
        public void Clear()
        {
            PendingRecovery.Clear();
            ReleaseRiders();
            for (int i = 0; i < vehicles.Length; i++)
            {
                var v = vehicles[i];
                if (v == null) continue;
                v.IsRidden = false;
                v.Input = default;
                v.Inventory.Clear();
                v.gameObject.SetActive(false);
            }
        }

        // ── 세이브 접점 ──

        /// <summary>
        /// 어떤 차량이 **탄 채로 사라지거나 옮겨질 때**(세이브 불러오기) 그 차량의 탑승이 끝났다고 알린다. 탑승의 나머지 절반 — 플레이어를 일으켜 세우는 것
        /// (<c>FirstPersonController.OnRideEnded</c>/<c>PlaceFoot</c>, 꺼 둔 플레이어 CC 켜기) — 은 인터랙터가 이 이벤트로 한다 (3c). 인자는 내린 차량.
        /// </summary>
        public event Action<Vehicle> RiderReleased;

        /// <summary>
        /// 이 차량에서 내릴 **안전한 발 자리**를 찾는다 (인터랙터가 채운다 — 3c). 저장 중 탑승 중이면 플레이어 위치로 이 자리를 적는다 (탑승 상태는 저장하지 않는다).
        /// 못 찾으면 false. 훅이 없으면(인터랙터 전·리그) <see cref="TryGetRiderSavePosition"/> 은 아무것도 못 준다.
        /// </summary>
        public delegate bool DismountSpotFinder(Vehicle vehicle, out Vector3 foot);

        public DismountSpotFinder DismountSpot { get; set; }

        /// <summary>
        /// 지금 타고 있는 차량이 있고 그 차량의 하차 자리를 찾을 수 있으면 true (저장이 플레이어 위치로 쓴다). 타고 있지 않거나 <see cref="DismountSpot"/> 훅이 없거나 자리가 없으면 false —
        /// 그때 저장은 플레이어의 현재 위치를 그대로 적는다 (불러오면 어차피 내린 상태다).
        /// </summary>
        public bool TryGetRiderSavePosition(out Vector3 foot)
        {
            foot = default;
            if (DismountSpot == null) return false;
            for (int i = 0; i < vehicles.Length; i++)
            {
                var v = vehicles[i];
                if (v == null || !v.IsPlaced || !v.IsRidden) continue;
                if (DismountSpot(v, out foot)) return true;
            }
            return false;
        }

        /// <summary>
        /// 타고 있는 차량의 탑승 상태를 푼다 (세이브 불러오기가 **플레이어 위치를 옮기기 전에** 부른다 — 탑승 중에는 플레이어 CC 가 꺼져 있어 위치 대입이 안 먹는다).
        /// 차량마다 <see cref="RiderReleased"/> 를 쏜다. 내린 차량 수를 돌려준다.
        /// </summary>
        public int ReleaseRiders()
        {
            int released = 0;
            for (int i = 0; i < vehicles.Length; i++)
            {
                var v = vehicles[i];
                if (v == null || !v.IsRidden) continue;
                v.IsRidden = false;
                v.Input = default;
                released++;
                RiderReleased?.Invoke(v);
            }
            return released;
        }

        // ── 탑승 ──

        /// <summary>지금 플레이어가 타고 있는 차량 (없으면 null). 설치돼 있고 <see cref="Vehicle.IsRidden"/> 인 것.</summary>
        public Vehicle Ridden
        {
            get
            {
                for (int i = 0; i < vehicles.Length; i++)
                {
                    var v = vehicles[i];
                    if (v != null && v.IsPlaced && v.IsRidden) return v;
                }
                return null;
            }
        }

        /// <summary>
        /// 타고 있는 차량이 이번 프레임 <see cref="Vehicle.Tick"/> 으로 움직인 **직후** 불린다 (<see cref="Step"/> 안). 인터랙터가 플레이어(카메라)를 좌석으로 옮긴다 —
        /// 차가 움직인 같은 호출 안에서 옮기므로 Update 순서가 어떻든 한 프레임 어긋나 보이지 않는다.
        /// </summary>
        public Action<Vehicle, float> RiderFollow { get; set; }

        /// <summary>하차 후보를 정할 때 바닥으로 인정하는 최소 법선 y (≈45°). 플레이어 slopeLimit(50°)보다 약간 보수적이다.</summary>
        public const float DismountMinNormalY = 0.7f;

        // 후보 방향 (차체 앞을 0° 로 시계방향): 오른쪽, 왼쪽, 뒤, 앞.
        static readonly float[] DismountAngles = { 90f, -90f, 180f, 0f };

        /// <summary>
        /// 이 차량에서 내릴 **안전한 발 자리**를 찾는다. 차체 둘레(발자국 반지름 + 플레이어 반지름 + 0.3m)의 후보를 오른쪽 · 왼쪽 · 뒤 · 앞 순으로 보고,
        /// 모두 안 되면 0.8m 더 바깥의 같은 네 후보를 본다. 후보마다:
        ///  ① 아래로 쏜 레이가 걸을 만한 지면(법선 y ≥ <see cref="DismountMinNormalY"/>)을 맞힌다 (차 발 위 1.2m 에서 아래 1.5m 까지 — 1m 턱과 내리막을 허용)
        ///  ② 그 지면 위 플레이어 캡슐(서 있는 키)이 지형·지상·박스와 안 겹친다 (<c>Physics.CheckCapsule</c>)
        ///  ③ 차 중심에서 후보까지 시선이 트여 있다 (벽 너머로 내려 주지 않는다)
        ///  ④ 밀도 장 보조 검사 — 몸 안 표본이 전부 공기 (통째 고체 청크는 콜라이더가 없어 ② 가 못 본다)
        ///  ⑤ 설치물 칸 점유 없음 (<see cref="MachineYard.HasObstacleAt"/>) ⑥ 다른 차량의 발자국과 안 겹침.
        /// 못 찾으면 false — 호출자는 하차를 **거부하지 않고** <see cref="CrampedDismountFoot"/>(차 안 좌석 자리)에 내려 주며 <see cref="CrampedDismountNotice"/> 를 안내한다. 판정은 차량이 선 자리(지금 위치·방향) 기준이다.
        /// </summary>
        public bool TryFindDismountSpot(Vehicle v, float playerRadius, float playerHeight, out Vector3 foot)
        {
            foot = default;
            if (v == null || !v.IsPlaced) return false;

            int mask = PhysicsLayers.VehicleMask();
            Vector3 origin = v.Foot;
            float yaw = v.transform.eulerAngles.y;
            float near = v.Footprint + playerRadius + 0.3f;

            for (int ring = 0; ring < 2; ring++)
            {
                float distance = near + ring * 0.8f;
                for (int a = 0; a < DismountAngles.Length; a++)
                {
                    Vector3 dir = Quaternion.Euler(0f, yaw + DismountAngles[a], 0f) * Vector3.forward;
                    if (TryDismountAt(v, origin + dir * distance, mask, playerRadius, playerHeight, out foot)) return true;
                }
            }
            foot = default;
            return false;
        }

        /// <summary>
        /// 하차 후보가 전부 막혔을 때의 **최후 수단 자리** — 차의 발 위치(좌석)다. 플레이어↔차량 레이어가 서로 통과라 차 몸 안에 서도 해롭지 않고,
        /// 차가 서 있을 수 있는 자리라 플레이어 캡슐(차 캡슐보다 가늘다)도 지형과 안 겹친다. 안전하게 비켜 내리는 게 아니라 "갇히지 않게" 하는 자리다.
        /// </summary>
        public static Vector3 CrampedDismountFoot(Vehicle v) => v.Foot;

        bool TryDismountAt(Vehicle v, Vector3 xz, int mask, float pr, float ph, out Vector3 foot)
        {
            foot = default;
            Vector3 vf = v.Foot;

            // ① 걸을 만한 지면 — 차 발 위 1.2m 에서 아래로 쏜다 (1m 턱과 내리막 1.5m 까지).
            var start = new Vector3(xz.x, vf.y + 1.2f, xz.z);
            bool found = Physics.Raycast(start, Vector3.down, out var ground, 2.7f, mask, QueryTriggerInteraction.Ignore) && ground.normal.y >= DismountMinNormalY;
            if (!found)
            {
                // 경사 굴: 후보는 차체 크기 기준 간격(트럭 1.9m)이라 지면이 차 발보다 거리 x tan(40°) 만큼 위·아래에 있다 (37° 굴에서 ±1.45m). 위쪽 후보는 지면이 레이 출발점(발 위 1.2m)보다 높아
                // 출발점이 고체 속이고, 아래쪽 후보는 아래 한계(발 아래 1.5m)에 닿을락 말락 한다 — 사람이 판 37° 홈 굴에서 트럭 하차 자리 탐색이 27% 실패했다(실측 24/88곳). 거리에 비례해 출발점을 올리고 길이를 늘려 다시 쏜다.
                // 처음 쏜 레이가 이미 걸을 만한 지면을 맞혔으면 건드리지 않는다 (평지·완만한 곳은 예전과 똑같다).
                float dx0 = xz.x - vf.x, dz0 = xz.z - vf.z;
                float slack = Mathf.Sqrt(dx0 * dx0 + dz0 * dz0) * 0.85f;
                start = new Vector3(xz.x, vf.y + 1.2f + slack, xz.z);
                found = Physics.Raycast(start, Vector3.down, out ground, 2.7f + 2f * slack, mask, QueryTriggerInteraction.Ignore) && ground.normal.y >= DismountMinNormalY;
            }
            if (!found) return false;

            // ② 플레이어 캡슐 — 아래 구는 지면에서 법선 방향으로 (반지름 + 0.04) 띄워 지면 자체에 걸리지 않게 한다 (기운 지면에서 수직으로 띄우면 걸린다)
            float rr = pr * 0.95f;
            Vector3 bottom = ground.point + ground.normal * (rr + 0.04f);
            Vector3 top = bottom + Vector3.up * Mathf.Max(0f, ph - 2f * pr);
            if (Physics.CheckCapsule(bottom, top, rr, mask, QueryTriggerInteraction.Ignore)) return false;

            Vector3 candidate = ground.point + Vector3.up * 0.03f;

            // ③ 차 중심에서 후보 가슴 높이까지 시선
            Vector3 from = vf + Vector3.up * 0.9f;
            Vector3 to = candidate + Vector3.up * (ph * 0.5f);
            Vector3 delta = to - from;
            float length = delta.magnitude;
            if (length > 0.01f && Physics.Raycast(from, delta / length, length, mask, QueryTriggerInteraction.Ignore)) return false;

            // ④ 밀도 장 보조
            if (world != null && world.Field != null && BodyBuried(world.Field, candidate, pr, ph)) return false;

            // ⑤ 설치물 칸
            if (Machines != null && Machines.HasAnyInstall)
            {
                int x0 = Mathf.FloorToInt(candidate.x - pr), x1 = Mathf.FloorToInt(candidate.x + pr);
                int z0 = Mathf.FloorToInt(candidate.z - pr), z1 = Mathf.FloorToInt(candidate.z + pr);
                int y0 = Mathf.FloorToInt(candidate.y + 0.25f), y1 = Mathf.FloorToInt(candidate.y + ph - 0.001f);
                for (int cx = x0; cx <= x1; cx++)
                for (int cz = z0; cz <= z1; cz++)
                {
                    if (!Vehicle.FootprintTouchesColumn(candidate, pr, cx, cz)) continue;
                    for (int cy = y0; cy <= y1; cy++)
                        if (Machines.HasObstacleAt(new Vector3Int(cx, cy, cz))) return false;
                }
            }

            // ⑥ 다른 차량 (이 차량 자신은 건너뛴다 — 후보는 늘 자기 발자국 밖이다)
            for (int i = 0; i < vehicles.Length; i++)
            {
                var o = vehicles[i];
                if (o == null || o == v || !o.IsPlaced) continue;
                float overlapY = Mathf.Min(candidate.y + ph, o.Foot.y + VehicleSpec.EffectiveHeight(o.Kind)) - Mathf.Max(candidate.y, o.Foot.y);
                if (overlapY <= 0.05f) continue;
                float dx = candidate.x - o.Foot.x, dz = candidate.z - o.Foot.z;
                float need = pr + o.Footprint + 0.05f;
                if (dx * dx + dz * dz < need * need) return false;
            }

            foot = candidate;
            return true;
        }

        // ── 안착 판정 (설치·복원 공통) ──

        /// <summary>
        /// foot 바로 아래 <see cref="FloorReach"/> 안에 지면이 있는가 (설치 판정 ③ 과 세이브가 같은 질의를 쓴다): 발 위 r+0.02 에서 반지름 0.95r 구를 아래로 쏜다.
        /// </summary>
        bool HasFloorBelow(VehicleKind kind, Vector3 foot)
        {
            float r = VehicleSpec.ControllerRadius(kind), skin = VehicleSpec.SkinWidth(kind);
            float castDistance = FloorReach + 0.02f + skin + r * 0.05f;
            return Physics.SphereCast(foot + Vector3.up * (r + 0.02f), r * 0.95f, Vector3.down, out _, castDistance, PhysicsLayers.VehicleMask(), QueryTriggerInteraction.Ignore);
        }

        /// <summary>
        /// **세이브가 찍을 발 위치.** 차가 지면 위(<see cref="FloorReach"/> 안)에 있으면 지금 발 위치 그대로이고, **공중이면**(낙하·큰 점프·가장자리를 넘는 중) 마지막으로 땅에 닿았던 자리
        /// (<see cref="Vehicle.LastGroundedFoot"/>)다. 공중 좌표를 그대로 찍으면 불러올 때 설치 판정 ③(바닥이 필요하다)에 걸려 차가 거부되고, 차량 아이템과 안에 든 내용물이 플레이어 인벤(18칸 = 1,800개)으로
        /// 환수되는데 차량은 근처 재배치나 내용을 옮기는 환수 절차를 거친다 — 하루(실시간 5분)마다 걸리는 자동 저장이 아무 때나 공중에서 찍힐 수 있어서 실제로 일어날 수 있는 길이다.
        /// </summary>
        public Vector3 SaveFootOf(Vehicle v)
        {
            if (v == null) return Vector3.zero;
            Vector3 foot = v.Foot;
            return HasFloorBelow(v.Kind, foot) ? foot : v.LastGroundedFoot;
        }

        /// <summary>
        /// foot 에 서는 차량을 놓을 수 있는가. CharacterController 의 물리 캡슐: 중심선 = 발 + r ~ 발 + (h - r), 반지름 r. 발은 지면 + skin 에 서므로 foot 이 지면에 닿은 자리여도 검사 구(0.98r)는 지면에서 뜬다.
        /// </summary>
        bool CheckSeat(Vehicle v, Vector3 foot, bool checkPlayer, float obstacleTolerance, out string reason)
        {
            var kind = v.Kind;
            float r = VehicleSpec.ControllerRadius(kind), h = VehicleSpec.ControllerHeight(kind);
            int mask = PhysicsLayers.VehicleMask();

            // ① 캡슐이 지형·지상·박스와 안 겹침
            Vector3 bottom = foot + Vector3.up * r, top = foot + Vector3.up * (h - r);
            if (Physics.CheckCapsule(bottom, top, r * OverlapRadiusScale, mask, QueryTriggerInteraction.Ignore))
            { reason = NoRoomReason; return false; }

            // ② 밀도 장 보조 검사: 몸 안 표본이 전부 공기. 통째 고체인 청크는 콜라이더(껍질 메쉬)가 없어 ① 이 못 본다 — 몸이 완전히 묻힌 자리를 여기서 거른다.
            if (world != null && world.Field != null && BodyBuried(world.Field, foot, r, h)) { reason = NoRoomReason; return false; }

            // ③ 바로 아래 지면 (FloorReach 안)
            if (!HasFloorBelow(kind, foot)) { reason = NoFloorReason; return false; }

            // ④ 설치물 칸 점유
            if (Machines != null && Machines.HasAnyInstall)
            {
                Vehicle.OccupiedCells(foot, kind, cellBuffer, obstacleTolerance);
                for (int i = 0; i < cellBuffer.Count; i++)
                {
                    var cell = cellBuffer[i];
                    if (!Machines.HasObstacleAt(cell)) continue;
                    string name = Machines.BlockingInstallName(cell) ?? "설치물";
                    reason = Cached(occupiedReasons, name, " 있는 칸이다");
                    return false;
                }
            }

            // ⑤ 다른 차량 (발자국 원 r+skin 합, 세로 구간이 겹칠 때만 — 모터의 원-원 밀어내기와 같은 판정)
            float rho = VehicleSpec.EffectiveWidth(kind) * 0.5f, effH = VehicleSpec.EffectiveHeight(kind);
            for (int i = 0; i < vehicles.Length; i++)
            {
                var o = vehicles[i];
                if (o == null || o == v || !o.IsPlaced) continue;
                Vector3 op = o.Foot;
                float overlapY = Mathf.Min(foot.y + effH, op.y + VehicleSpec.EffectiveHeight(o.Kind)) - Mathf.Max(foot.y, op.y);
                if (overlapY <= 0.05f) continue;
                float dx = foot.x - op.x, dz = foot.z - op.z;
                float need = rho + o.Footprint;
                if (dx * dx + dz * dz >= (need - 0.0005f) * (need - 0.0005f)) continue;
                reason = Cached(takenReasons, o.DisplayName, " 있는 자리다");
                return false;
            }

            // ⑥ 서 있는 플레이어 (설치 때만 — 복원은 플레이어가 차량을 통과한다는 규칙을 따른다)
            if (checkPlayer && PlayerBody != null && PlayerBody.enabled && PlayerBody.gameObject.activeInHierarchy)
            {
                var pc = PlayerCapsule.Of(PlayerBody);
                float overlapY = Mathf.Min(foot.y + effH, pc.Foot.y + pc.Height) - Mathf.Max(foot.y, pc.Foot.y);
                float dx = foot.x - pc.Foot.x, dz = foot.z - pc.Foot.z;
                float need = rho + pc.Radius + 0.05f;
                if (overlapY > 0.05f && dx * dx + dz * dz < need * need) { reason = PlayerReason; return false; }
            }

            reason = null;
            return true;
        }

        // 거부 사유 문구 캐시. 설치 판정(TryGetPlan)은 프레임당 2~3번 불리고 거부 사유에 설치물/차량 이름이 들어가는 문장은 만들 때마다 새 문자열이 된다 —
        // 이름은 몇 가지뿐이라 한 번 만든 문장을 다시 쓴다 (조준을 가만히 두고 거부 상태로 있어도 프레임당 할당 0).
        readonly Dictionary<string, string> occupiedReasons = new Dictionary<string, string>();
        readonly Dictionary<string, string> takenReasons = new Dictionary<string, string>();

        static string Cached(Dictionary<string, string> cache, string name, string tail)
        {
            if (!cache.TryGetValue(name, out string text))
            {
                text = Korean.Subject(name) + tail;
                cache[name] = text;
            }
            return text;
        }

        /// <summary>몸 안 표본이 하나라도 고체(밀도 ≥ 0.5)이면 true. 중심선을 따라 0.5m 간격 + 위·아래 구 중심에서 0.7r 둘레 8방향.</summary>
        static bool BodyBuried(DensityField field, Vector3 foot, float r, float h)
        {
            const float solid = 0.5f;
            float yLow = foot.y + r, yHigh = foot.y + h - r;
            int steps = Mathf.Max(1, Mathf.CeilToInt((yHigh - yLow) / 0.5f));
            for (int s = 0; s <= steps; s++)
            {
                float y = Mathf.Lerp(yLow, yHigh, s / (float)steps);
                if (field.Sample(new Vector3(foot.x, y, foot.z)) >= solid) return true;
            }
            float ring = r * 0.7f;
            for (int a = 0; a < 8; a++)
            {
                float ang = a * Mathf.PI * 0.25f;
                float dx = Mathf.Cos(ang) * ring, dz = Mathf.Sin(ang) * ring;
                if (field.Sample(new Vector3(foot.x + dx, yLow, foot.z + dz)) >= solid) return true;
                if (field.Sample(new Vector3(foot.x + dx, yHigh, foot.z + dz)) >= solid) return true;
            }
            return false;
        }

        // ── 조회 ──

        /// <summary>이 점에서 차체 가장자리 <see cref="Vehicle.InteractRange"/> 안에 있는 설치된 차량 중 가장 가까운 것 (E·F·X 후보). 없으면 null.</summary>
        public Vehicle NearestInRange(Vector3 point)
        {
            Vehicle best = null;
            float bestDist = float.MaxValue;
            for (int i = 0; i < vehicles.Length; i++)
            {
                var v = vehicles[i];
                if (v == null || !v.IsPlaced) continue;
                float d = v.EdgeDistance(point);
                if (d > Vehicle.InteractRange || d >= bestDist) continue;
                bestDist = d;
                best = v;
            }
            return best;
        }

        /// <summary>
        /// 조준 레이가 맞히는 가장 가까운 설치된 차량 (F·E·X 대상 판정에서 수레 쪽 <c>AimHitsCart</c> 와 거리를 견준다). 못 맞히면 null.
        /// CharacterController.Raycast 라 PhysX 운동학 프록시(CC 크기의 80%)를 맞힌다 — 캡슐 겉면보다 조금 안쪽에서 맞는다.
        /// </summary>
        public Vehicle RaycastNearest(Ray ray, float maxDistance, out RaycastHit hit)
        {
            Vehicle best = null;
            hit = default;
            float bestDist = float.MaxValue;
            for (int i = 0; i < vehicles.Length; i++)
            {
                var v = vehicles[i];
                if (v == null || !v.IsPlaced) continue;
                if (!v.Raycast(ray, maxDistance, out var h) || h.distance >= bestDist) continue;
                bestDist = h.distance;
                hit = h;
                best = v;
            }
            return best;
        }

        /// <summary>
        /// 이 점에서 **발 위치 수평 거리** range 안에 있는 설치된 차량들 (상점 판매 합산 — 수레와 같은 식 <c>cartShopRange</c>). into 를 비우고 채운다.
        /// 중심(발) 기준이라 차체 가장자리 기준인 <see cref="NearestInRange"/> 와 다르다.
        /// </summary>
        public int VehiclesNear(Vector3 point, float range, List<Vehicle> into)
        {
            into.Clear();
            for (int i = 0; i < vehicles.Length; i++)
            {
                var v = vehicles[i];
                if (v == null || !v.IsPlaced) continue;
                Vector3 d = v.Foot - point;
                d.y = 0f;
                if (d.magnitude <= range) into.Add(v);
            }
            return into.Count;
        }

        // ── 다른 시스템이 부르는 이음매 ──

        /// <summary>
        /// 이 칸에 차량이 서 있으면 그 차량 이름, 아니면 null. **MachineYard 의 설치 판정이 부르는 훅**이다 — 차량이 선 칸에는 설치물을 못 놓는다
        /// (사유 "ATV가 있는 칸이다"). 판정은 모터의 설치물 밀어내기와 같다(발자국 원 r+skin x 차량 y 구간).
        /// </summary>
        public string ExtraOccupantName(Vector3Int cell)
        {
            for (int i = 0; i < vehicles.Length; i++)
            {
                var v = vehicles[i];
                if (v != null && v.IsPlaced && v.Occupies(cell)) return v.DisplayName;
            }
            return null;
        }

        /// <summary>
        /// 이 상자와 겹치는 차량의 이름 (없으면 null). **입구 확장의 <c>EntranceContext.VehicleAt</c> 훅**이다 — 차량 때문에 파낼 자리가 막히면 구매를 거부한다.
        /// 차량은 발자국 원(r+skin) x [발, 발 + 유효 높이] 원기둥으로 본다.
        /// </summary>
        public string OverlapsBounds(Bounds bounds)
        {
            for (int i = 0; i < vehicles.Length; i++)
            {
                var v = vehicles[i];
                if (v == null || !v.IsPlaced) continue;
                Vector3 foot = v.Foot;
                float bottom = foot.y, topY = foot.y + VehicleSpec.EffectiveHeight(v.Kind);
                if (topY < bounds.min.y || bottom > bounds.max.y) continue;
                float qx = Mathf.Clamp(foot.x, bounds.min.x, bounds.max.x), qz = Mathf.Clamp(foot.z, bounds.min.z, bounds.max.z);
                float dx = foot.x - qx, dz = foot.z - qz;
                float rho = v.Footprint;
                if (dx * dx + dz * dz < rho * rho) return v.DisplayName;
            }
            return null;
        }

        /// <summary>
        /// 이 점에서 수평 range 안에 몸이 닿는 설치된 차량들의 **충돌 캡슐**(CharacterController 의 부풀린 캡슐: 반지름 r+skin, 발 skin 아래 ~ 유효 높이). **평탄화 거부용** —
        /// 새로 고체가 될 자리가 차량 몸과 겹치면 평탄화를 거부한다. into 에 덧붙이지 않고 비우고 채운다.
        /// </summary>
        public int CapsulesNear(Vector3 point, float range, List<PlayerCapsule> into)
        {
            into.Clear();
            for (int i = 0; i < vehicles.Length; i++)
            {
                var v = vehicles[i];
                if (v == null || !v.IsPlaced) continue;
                Vector3 d = v.Foot - point;
                d.y = 0f;
                if (d.magnitude - v.Footprint > range) continue;
                into.Add(CapsuleOf(v));
            }
            return into.Count;
        }

        /// <summary>
        /// 설치된 모든 차량의 충돌 캡슐 (<see cref="CapsulesNear"/> 의 거리 제한 없는 판). **평탄화 거부의 입력**이다 — 인터랙터가 프레임마다 <c>FlattenContext.Vehicles</c> 에 이 목록을 넣는다
        /// (차량은 많아야 3대라 거리로 거를 이유가 없고 칸을 모르는 컨텍스트가 쓰기 쉽다). into 를 비우고 채우므로 할당이 없다.
        /// </summary>
        public int Capsules(List<PlayerCapsule> into)
        {
            into.Clear();
            for (int i = 0; i < vehicles.Length; i++)
            {
                var v = vehicles[i];
                if (v == null || !v.IsPlaced) continue;
                into.Add(CapsuleOf(v));
            }
            return into.Count;
        }

        /// <summary>이 차량의 충돌 캡슐 (월드 좌표, 부풀린 모양): 발 skin 아래부터 유효 높이.</summary>
        public static PlayerCapsule CapsuleOf(Vehicle v)
        {
            float skin = VehicleSpec.SkinWidth(v.Kind);
            return PlayerCapsule.At(v.Foot - Vector3.up * skin, v.Footprint, VehicleSpec.EffectiveHeight(v.Kind));
        }

        // ── 틱 ──

        void Update() => Step(Time.deltaTime);

        /// <summary>
        /// 한 프레임. 설치된 차량마다 모터에 이번 프레임의 설치물 질의·다른 차량 목록을 이어 주고(없으면 모터가 빠른 길로 간다), 필요한 차량만 <see cref="Vehicle.Tick"/> 한다.
        /// 프레임에 기대지 않고 직접 굴릴 수 있는 이음매이기도 하다 — 테스트가 이걸 부른다.
        /// </summary>
        public void Step(float dt)
        {
            if (dt <= 0f) return;

            int placed = 0;
            for (int i = 0; i < vehicles.Length; i++)
                if (vehicles[i] != null && vehicles[i].IsPlaced) placed++;
            if (placed == 0) return;

            bool obstacles = Machines != null && Machines.HasAnyInstall;
            if (obstacles && obstacleQuery == null) obstacleQuery = cell => Machines != null && Machines.HasObstacleAt(cell);
            int revision = world != null ? world.Revision : 0;

            for (int i = 0; i < vehicles.Length; i++)
            {
                var v = vehicles[i];
                if (v == null || !v.IsPlaced) continue;

                v.Motor.Obstacle = obstacles ? obstacleQuery : null;
                v.Motor.Others = placed > 1 ? motors : null;

                // 지형이 바뀌었다 (굴착·평탄화·치트·복원). 콜라이더는 Revision 보다 한 프레임 늦게 갱신되므로 몇 프레임 더 본다.
                if (v.SeenRevision != revision) { v.SeenRevision = revision; v.Wake(); }

                if (v.NeedsTick)
                {
                    v.Tick(v.Input, dt);
                    if (v.Foot.y < FallRescueY) RescueFromVoid(v);   // 월드 밖으로 떨어졌다 — 되돌리고 나서 아래에서 카메라를 따라 보낸다
                }
                v.UpdateVisualTilt(dt);
                if (v.IsRidden) RiderFollow?.Invoke(v, dt);   // 이번 프레임의 실제 위치와 표시 롤을 카메라에 보낸다.
            }
        }

        // ── 낙하 구제 ──

        /// <summary>
        /// 이 높이(y) 아래로 떨어진 차량은 월드 밖으로 영영 떨어지는 중이다 — 지형의 가장 깊은 바닥(<see cref="WorldSettings.MinY"/>) 아래이고 거기서 <see cref="FallRescueMargin"/> 만큼 더 내려간 곳.
        /// 지상 평지(x -90 ~ 0)의 가장자리나 경계 케이지 윗면(지표와 같은 높이라 차가 그대로 타고 오른다) 밖은 허공이다 — 아래에 아무것도 없어서 종단 속도로 끝없이 떨어진다.
        /// </summary>
        public static float FallRescueY => WorldSettings.MinY - FallRescueMargin;

        /// <summary>가장 깊은 바닥 아래로 이만큼(m) 더 내려가면 월드 밖 낙하로 본다. 지형 속에서는 도달할 수 없는 값이다.</summary>
        public const float FallRescueMargin = 8f;

        /// <summary>월드 밖으로 떨어진 차량을 마지막 접지 자리로 되돌렸다. 인터랙터가 안내를 띄운다.</summary>
        public event Action<Vehicle> FellOutOfWorld;

        /// <summary>
        /// 낙하 구제: 차를 <see cref="Vehicle.LastGroundedFoot"/>(마지막으로 땅에 닿았던 자리, 못 닿았으면 놓은 자리)에 방향 그대로 다시 놓고 멈춘다. 탄 사람은 이어지는 <see cref="RiderFollow"/> 가 따라간다.
        /// 차를 인벤으로 거두지 않는 이유: 내용물과 아이템이 사라질 수 없고, 그 자리는 방금까지 차가 서 있던 자리라 막혀 있을 일이 거의 없다(막혔어도 CC 의 겹침 복구가 푼다).
        /// </summary>
        void RescueFromVoid(Vehicle v)
        {
            Vector3 fell = v.Foot;
            Vector3 back = v.LastGroundedFoot;
            v.Seat(back, v.HeadingDeg);
            v.SeenRevision = world != null ? world.Revision : 0;
            Debug.Log($"[차량] 낙하 구제 — {v.DisplayName}: 월드 밖({fell:0.0})으로 떨어져 마지막 지면 {back:0.00} 으로 되돌렸다");
            FellOutOfWorld?.Invoke(v);
        }
    }
}
