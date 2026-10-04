using System.Collections.Generic;
using ProjectMine.Items;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 2b 컨베이어망. 설치된 벨트 전부를 **배열 몇 개**로 들고 한 곳에서 굴린다.
    ///
    /// **MonoBehaviour 가 아니다.** MachineYard 가 소유하고 그쪽 Update 에서
    /// 추출기 Tick 다음에 Tick 을 부른다. 이유가 둘이다.
    ///  - 유니티는 MonoBehaviour 사이의 Update 순서를 보장하지 않는다. 독립 Update 를 두면
    ///    "추출기가 낸 것이 이번 프레임에 벨트를 타는가" 가 프레임마다 달라진다.
    ///    2a 에서 Extractor.Update 와 MachineYard.Update 가 같은 Tick 을 두 번 불러
    ///    산출이 정확히 2배가 된 사고가 있었다. 수명을 쥔 쪽이 진행도 쥔다.
    ///  - 씬 없이 테스트에서 그냥 돌아간다 (Inventory 와 같은 방침).
    ///
    /// **벨트마다 MonoBehaviour 를 두지 않고 아이템마다 GameObject 를 만들지 않는다.**
    /// 벨트 500개면 Update 500번 + 아이템 GameObject 500개 = 프레임마다 유니티 쪽 오버헤드가
    /// 실제 계산량의 수십 배가 된다. 여기서는 프레임당 비용이 배열 순회 한 번이고,
    /// 화면에 그리는 것도 Graphics.RenderMeshInstanced 로 종류당 한 번씩이다. GameObject 는 0개다.
    ///
    /// **슬롯은 고정이다(툼스톤 + free-list).** 철거해도 원소를 옮기지 않는다.
    /// 배열 중간을 지우고 뒤를 당기거나 마지막 것을 구멍에 넣으면, 다른 벨트가 들고 있던
    /// 인덱스와 cellToIndex 의 값이 조용히 어긋나 아이템이 엉뚱한 라인으로 순간이동한다.
    /// 죽은 슬롯은 alive=false 로 두고 다음 설치가 재사용한다.
    /// </summary>
    public class ConveyorNetwork
    {
        /// <summary>지형 조회용. 지지 블록 판정에 쓴다.</summary>
        public VoxelWorld World { get; set; }

        /// <summary>출력 끝의 상자를 찾는다. MachineYard 가 넣어준다.</summary>
        /// <summary>
        /// 벨트 끝이 넣을 수 있는 인벤(상자, 또는 싣기 모드 하역장 옆에 서 있는 수레). 없으면 null → 역압.
        /// MachineYard 가 물린다. 2c 전엔 상자만 돌려주던 BoxAt 이었다.
        /// </summary>
        public System.Func<Vector3Int, Items.Inventory> SinkAt { get; set; }

        /// <summary>
        /// 판매기 판정(2d-1). target 칸에 판매기가 있고 type 을 받아 주면 즉시 팔고 true.
        /// MachineYard 가 물린다. SinkAt 과 달리 실제 저장소를 흉내 낸 가짜 Inventory 를 만들지 않는다 —
        /// 판매기는 아무것도 담아 두지 않고 그 자리에서 소지금으로 바뀌므로, RoomFor·CanAcceptAll 같은
        /// 진짜 재고 질의를 오답하게 만드는 가짜 인벤보다 전용 델리게이트가 맞다.
        /// </summary>
        public System.Func<Vector3Int, ItemType, bool> SellAt { get; set; }

        /// <summary>
        /// 용광로 판정(2d-2). target 칸에 용광로가 있고 item 이 광석/사금이면 받아 녹이기 시작하고 true.
        /// SellAt 과 같은 자리 — 용광로도 아무것도 "쌓아 두는 인벤"을 흉내 내지 않는다(잠금·버퍼는
        /// Furnace 가 직접 관리하고, 여기서는 판정 결과만 받는다). MachineYard 가 물린다.
        /// </summary>
        public System.Func<Vector3Int, ItemType, bool> MeltAt { get; set; }

        /// <summary>
        /// 이 칸을 설치물(상자·추출기)이 차지하고 있는가. MachineYard 가 넣어준다.
        /// 벨트 설치 판정(CanPlace)이 이걸 보지 않으면 상자 안·추출기 몸통 밑에 벨트가 놓인다 —
        /// 상자는 GameObject 라 복셀 레이캐스트에 안 잡혀 조준으로 걸러지지 않는다.
        /// </summary>
        public System.Func<Vector3Int, string> OccupiedBy { get; set; }

        // --- 상태 (SoA) ---
        Vector3Int[] cell = new Vector3Int[64];
        ConveyorKind[] kind = new ConveyorKind[64];
        Facing[] facing = new Facing[64];
        bool[] liftUp = new bool[64];        // 수직 전용. true=올림
        bool[] alive = new bool[64];
        ItemType[] item = new ItemType[64];
        float[] progress = new float[64];
        byte[] cursor = new byte[64];        // 분산의 출력 순서 / 병합의 입력 순서
        ItemType[] filter = new ItemType[64]; // 정밀좌·정밀우 전용. None = 미지정(전부 직진)
        int count;                           // 배열에서 실제로 쓴 길이 (죽은 슬롯 포함)

        readonly List<int> freeSlots = new List<int>();

        /// <summary>
        /// 칸 → 슬롯. Vector3Int 는 IEquatable 이라 박싱은 없지만 기본 해시가 좌표에 약해
        /// 같은 y 평면의 칸들이 몰린다. 섞어 주는 비교자를 직접 넣는다.
        /// </summary>
        readonly Dictionary<Vector3Int, int> cellToIndex =
            new Dictionary<Vector3Int, int>(256, new CellComparer());

        sealed class CellComparer : IEqualityComparer<Vector3Int>
        {
            public bool Equals(Vector3Int a, Vector3Int b) => a.x == b.x && a.y == b.y && a.z == b.z;
            public int GetHashCode(Vector3Int c)
            {
                unchecked
                {
                    int h = c.x * 73856093;
                    h ^= c.y * 19349663;
                    h ^= c.z * 83492791;
                    return h;
                }
            }
        }

        // 포트 계산용 임시 버퍼. 프레임마다 새로 잡으면 그것만으로 GC 가 돈다.
        readonly Vector3Int[] portBuffer = new Vector3Int[ConveyorSpec.MaxPorts];
        readonly Vector3Int[] inputBuffer = new Vector3Int[ConveyorSpec.MaxPorts];

        /// <summary>살아 있는 벨트 수.</summary>
        public int Count { get; private set; }

        /// <summary>배열에서 쓰고 있는 길이. 순회 상한이자 테스트용.</summary>
        public int SlotCount => count;

        /// <summary>지금 벨트 위에 실려 있는 아이템 수.</summary>
        public int ItemCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < count; i++)
                    if (alive[i] && item[i] != ItemType.None) n++;
                return n;
            }
        }

        // ── 조회 ─────────────────────────────────────────────────────────────

        public bool Has(Vector3Int c) => cellToIndex.ContainsKey(c);

        public int IndexAt(Vector3Int c) => cellToIndex.TryGetValue(c, out int i) ? i : -1;

        public bool IsAlive(int i) => i >= 0 && i < count && alive[i];
        public Vector3Int CellOf(int i) => cell[i];
        public ConveyorKind KindOf(int i) => kind[i];
        public Facing FacingOf(int i) => facing[i];
        public bool LiftsUp(int i) => liftUp[i];
        public ItemType ItemOn(int i) => item[i];
        public float ProgressOf(int i) => progress[i];

        /// <summary>정밀좌·정밀우가 갈라내는 광종. None 이면 미지정(전부 직진). 다른 종류는 늘 None.</summary>
        public ItemType FilterOf(int i) => filter[i];

        /// <summary>
        /// 정밀좌·정밀우의 지정 광종을 바꾼다. 그 칸이 정밀 컨베이어가 아니면 아무 일도 없다 —
        /// E 뷰가 종류를 다시 확인하지 않고 칸만 넘겨도 안전하다.
        /// </summary>
        public void SetFilter(Vector3Int cell, ItemType newFilter)
        {
            int i = IndexAt(cell);
            if (i < 0) return;
            if (kind[i] != ConveyorKind.PrecisionLeft && kind[i] != ConveyorKind.PrecisionRight) return;
            filter[i] = newFilter;
        }

        public ItemType ItemAt(Vector3Int c)
        {
            int i = IndexAt(c);
            return i >= 0 ? item[i] : ItemType.None;
        }

        // ── 설치 / 철거 ───────────────────────────────────────────────────────

        /// <summary>
        /// 이 칸이 비어 있는가 — 벨트가 이미 있으면 아니다. 광산 발자국 안이면 지형이 칸 안에 없어야 한다
        /// (<see cref="PlacementGround.IsClear"/>: 칸 표본 8개가 전부 공기. 광산 윗면 y=0 칸은 맵 밖 표본이 공기라 그대로 비어 있다).
        /// 지상 평지·월드가 없는 리그는 지형을 안 본다 — 지상은 밀도 장이 아니라 프리미티브 박스다.
        /// 상자·판매기·용광로 …도 같은 질의를 쓴다(MachineYard 의 공통 자리 판정).
        /// </summary>
        public bool IsCellFree(Vector3Int c)
        {
            if (cellToIndex.ContainsKey(c)) return false;
            if (World == null || !PlacementGround.InMine(c)) return true;
            return PlacementGround.IsClear(World.Field, c);
        }

        /// <summary>
        /// 입구 경사로 위(박스 위 공기 칸)에 비레일 설치물을 놓으려 할 때의 거부 사유. 컨베이어·상자·판매기·용광로·주조기·조합기·언로더·레버·하역장이
        /// 전부 <see cref="CheckSupport"/> 한 곳에서 이 사유를 받는다. 경사로 구역의 지형 바닥은 박스 0.9m 아래라 <see cref="PlacementGround"/> 에 맡기면
        /// "평탄화 도구로 다듬을 수 있다" 는 거짓 안내가 나온다 — 평탄화가 경사로 컬럼을 거부하기 때문이다(<see cref="TerrainFlattener.RampColumnReason"/>).
        /// </summary>
        public const string EntranceRampReason = "입구 경사로 위에는 놓을 수 없다";

        /// <summary>
        /// 이 칸을 무언가가 받쳐 주는가 — **설치 판정(엄격)**. 안 되면 <paramref name="reason"/> 을 준다(HUD·고스트에 그대로 뜬다).
        ///
        /// 0. 입구 경사로 구역(<see cref="RailNetwork.IsSurfaceRampZone"/>: 표면 칸과 그 위 공기)은 무조건 거부한다 — <see cref="EntranceRampReason"/>.
        ///    표면 추종 레일만 박스가 받친다(레일은 이 판정을 안 탄다). 점유 검사(<see cref="CanPlace"/>·MachineYard 의 공통 사슬)보다 **뒤**에 오므로
        ///    레일이 있는 칸은 "레일이 있는 칸이다" 가 먼저 나오고, 지형 지지 질의보다 **앞**이라 Uneven/NoFloor 의 거짓 안내가 없다.
        ///
        /// 아래 셋 중 하나면 된다.
        ///  1. 바로 아래가 컨베이어 — 수직 벨트·벨트 위 상자/판매기/용광로를 쌓으려면 반드시 필요하다. 공중 지지대가 아니다:
        ///     사슬을 따라 내려가면 결국 3번(또는 지형)에서 끝난다. **지형 지지를 안 본다**(칸이 비었는지는 <see cref="IsCellFree"/> 의 몫).
        ///  2. 지상 평지 위 — 지상은 복셀이 아니라 프리미티브 박스다 (SurfaceWorld.IsGroundCell)
        ///  3. 광산 발자국 안 — 지형이 그 칸 바닥을 평평하고 단단하게 받쳐야 한다 (<see cref="PlacementGround.Evaluate"/>: 지지 칸 8표본이 고체이고
        ///     열 4개의 등치면이 칸 바닥 평면에서 <see cref="PlacementGround.FlatTolerance"/> 이내). 사유는 NoFloor / Uneven.
        ///
        /// 발자국 밖인데 지상 평지도 아니면(웅덩이·지면 밖) 받치는 게 없다. 칸이 막혔는지(Buried)는 먼저 <see cref="IsCellFree"/> 가 걸러야 하지만,
        /// 안 걸렀어도 여기서 Buried 사유를 돌려준다.
        /// </summary>
        public bool CheckSupport(Vector3Int c, out string reason)
        {
            reason = null;
            if (RailNetwork.IsSurfaceRampZone(c)) { reason = EntranceRampReason; return false; }
            if (cellToIndex.ContainsKey(c + Vector3Int.down)) return true;
            if (SurfaceWorld.IsGroundCell(c)) return true;
            if (World == null || !PlacementGround.InMine(c)) { reason = PlacementGround.NoFloorReason; return false; }

            var verdict = PlacementGround.Evaluate(World.Field, c);
            if (verdict == PlacementGround.Verdict.Ok) return true;
            reason = PlacementGround.ReasonOf(verdict);
            return false;
        }

        public const string PondReason = "웅덩이에는 놓을 수 없다";

        /// <summary>설치할 수 있는 자리인가. 안 되면 이유를 준다 (HUD 에 그대로 띄운다).</summary>
        public bool CanPlace(Vector3Int c, out string reason)
        {
            // 웅덩이는 사금을 캐는 물이다 — 벨트로 덮지 않는다 (레일은 지난다, 14장). 사유를 따로 준다.
            if (c.y == 0 && SurfaceWorld.IsGroundPlaneCell(c) && SurfaceWorld.IsPondCell(c)) { reason = PondReason; return false; }
            if (!ConveyorSettings.InBoundsWithSurface(c)) { reason = "여기엔 놓을 수 없다"; return false; }
            if (SurfaceWorld.IsBlockedByStructure(c, out reason)) return false;
            if (cellToIndex.ContainsKey(c)) { reason = "이미 컨베이어가 있다"; return false; }
            if (!IsCellFree(c)) { reason = PlacementGround.BuriedReason; return false; }
            string occupant = OccupiedBy?.Invoke(c);
            if (occupant != null) { reason = $"{Korean.Subject(occupant)} 있는 칸이다"; return false; }
            if (!CheckSupport(c, out reason)) return false;
            reason = null;
            return true;
        }

        /// <summary>놓는다. 자리를 못 쓰면 -1.</summary>
        public int Place(Vector3Int c, ConveyorKind k, Facing f, bool up)
        {
            if (!CanPlace(c, out _)) return -1;

            int i;
            if (freeSlots.Count > 0)
            {
                i = freeSlots[freeSlots.Count - 1];
                freeSlots.RemoveAt(freeSlots.Count - 1);
            }
            else
            {
                if (count == cell.Length) Grow();
                i = count++;
            }

            cell[i] = c;
            kind[i] = k;
            facing[i] = f;
            liftUp[i] = up;
            alive[i] = true;
            item[i] = ItemType.None;
            progress[i] = 0f;
            cursor[i] = 0;
            filter[i] = ItemType.None;

            cellToIndex[c] = i;
            Count++;
            return i;
        }

        /// <summary>
        /// 철거. 실려 있던 아이템은 여기서 그냥 지운다 — 인벤으로 돌려주는 것은 호출자(X 철거·스윕)가
        /// ItemAt 으로 먼저 읽어 처리한다. 슬롯은 재사용 목록으로 간다 — 배열을 줄이거나 당기지 않는다.
        /// </summary>
        public bool Remove(Vector3Int c)
        {
            if (!cellToIndex.TryGetValue(c, out int i)) return false;
            cellToIndex.Remove(c);
            alive[i] = false;
            item[i] = ItemType.None;
            freeSlots.Add(i);
            Count--;
            return true;
        }

        void Grow()
        {
            int n = cell.Length * 2;
            System.Array.Resize(ref cell, n);
            System.Array.Resize(ref kind, n);
            System.Array.Resize(ref facing, n);
            System.Array.Resize(ref liftUp, n);
            System.Array.Resize(ref alive, n);
            System.Array.Resize(ref item, n);
            System.Array.Resize(ref progress, n);
            System.Array.Resize(ref cursor, n);
            System.Array.Resize(ref filter, n);
        }

        public void Clear()
        {
            cellToIndex.Clear();
            freeSlots.Clear();
            for (int i = 0; i < count; i++) { alive[i] = false; item[i] = ItemType.None; }
            count = 0;
            Count = 0;
        }

        // ── 연결 규칙 ─────────────────────────────────────────────────────────

        /// <summary>
        /// <paramref name="i"/> 번 벨트가 <paramref name="from"/> 칸에서 오는 아이템을 받는가.
        ///
        /// 위/아래 칸은 종류와 무관하게 받는다. 수직으로 미는 것은 수직 벨트뿐이라
        /// 수평 벨트끼리 서로 밀어 무한 왕복하는 일이 여기서 생기지 않는다.
        /// 병합은 **밀어넣기를 받지 않는다** — 스스로 당겨온다(TryPull). 그래야 입력 사이가 공평하다.
        /// </summary>
        public bool Accepts(int i, Vector3Int from)
        {
            if (!alive[i] || item[i] != ItemType.None) return false;
            if (kind[i] == ConveyorKind.Merge) return false;

            Vector3Int c = cell[i];
            if (from == c + Vector3Int.up || from == c + Vector3Int.down) return true;

            ConveyorSpec.Inputs(kind[i], facing[i], c, inputBuffer, out int n);
            for (int k = 0; k < n; k++)
                if (inputBuffer[k] == from) return true;
            return false;
        }

        /// <summary>이 벨트의 b 번째 출력 칸. 없으면 false.</summary>
        public bool OutputCell(int i, int branch, out Vector3Int target)
        {
            ConveyorSpec.Outputs(kind[i], facing[i], cell[i], liftUp[i], item[i], filter[i], portBuffer, out int n);
            if (branch < 0 || branch >= n) { target = default; return false; }
            target = portBuffer[branch];
            return true;
        }

        public int OutputCount(int i)
        {
            ConveyorSpec.Outputs(kind[i], facing[i], cell[i], liftUp[i], item[i], filter[i], portBuffer, out int n);
            return n;
        }

        // ── 진행 ─────────────────────────────────────────────────────────────

        /// <summary>
        /// 한 틱. MachineYard.Update 가 추출기 다음에 부른다.
        ///
        /// 진행도는 넘친 만큼을 **버리지 않고 남긴다**. progress=1 로 잘라 버리면 처리량이
        /// 프레임레이트에 따라 달라지고(초당 1.93~2.00), 큰 dt 로 부르는 테스트가 실기와 어긋난다.
        /// 넘긴 뒤에도 못 넘어가면 그때 1 로 눌러 둔다 — 그게 역압이다.
        /// </summary>
        public void Tick(float deltaTime)
        {
            if (deltaTime <= 0f) return;
            float step = deltaTime * ConveyorSpec.ItemsPerSecond;

            for (int i = 0; i < count; i++)
            {
                if (!alive[i]) continue;

                // 병합은 스스로 당겨온다. 비어 있을 때만.
                if (kind[i] == ConveyorKind.Merge && item[i] == ItemType.None) TryPull(i);

                if (item[i] == ItemType.None) continue;

                progress[i] += step;
                if (progress[i] < 1f) continue;

                if (!TryHandOff(i)) progress[i] = 1f;   // 막혔다 — 여기서 기다린다
            }
        }

        /// <summary>
        /// 다음 칸으로 넘긴다. 분산은 커서에서 시작해 세 가지를 다 시도하고,
        /// 성공한 가지의 **다음** 가지로 커서를 옮긴다. 한 가지가 막혀 있어도 교착하지 않는다.
        /// </summary>
        bool TryHandOff(int i)
        {
            ConveyorSpec.Outputs(kind[i], facing[i], cell[i], liftUp[i], item[i], filter[i], portBuffer, out int n);
            if (n <= 0) return false;

            int start = n > 1 ? cursor[i] % n : 0;
            for (int k = 0; k < n; k++)
            {
                int b = (start + k) % n;
                if (!Deliver(i, portBuffer[b])) continue;

                if (n > 1) cursor[i] = (byte)((b + 1) % n);
                return true;
            }
            return false;
        }

        /// <summary>한 칸으로 실제로 넘긴다. 벨트면 자리를, 상자면 인벤을, 판매기면 소지금을 본다.</summary>
        bool Deliver(int i, Vector3Int target)
        {
            int dst = IndexAt(target);
            if (dst >= 0)
            {
                if (!Accepts(dst, cell[i])) return false;
                item[dst] = item[i];
                progress[dst] = progress[i] - 1f;   // 넘긴 만큼을 이어서 굴린다
                if (progress[dst] < 0f) progress[dst] = 0f;
                item[i] = ItemType.None;
                progress[i] = 0f;
                return true;
            }

            var box = SinkAt?.Invoke(target);
            if (box != null)
            {
                if (box.Add(item[i], 1) <= 0) return false;   // 가득 참 — 역압
                item[i] = ItemType.None;
                progress[i] = 0f;
                return true;
            }

            if (SellAt != null && SellAt(target, item[i]))
            {
                item[i] = ItemType.None;
                progress[i] = 0f;
                return true;
            }

            if (MeltAt != null && MeltAt(target, item[i]))
            {
                item[i] = ItemType.None;
                progress[i] = 0f;
                return true;
            }

            return false;
        }

        /// <summary>
        /// 병합이 입력 셋 중 하나에서 당겨온다. 커서를 돌려 한쪽이 굶지 않게 한다.
        ///
        /// 밀어넣기로 받으면 누가 먼저 시도하는지가 **배열 순서**(= 설치 순서)로 정해져
        /// 한 입력이 영구히 0개가 된다. 실제로 그렇게 짜고 60초를 돌리면 117 : 0 이 나온다.
        /// </summary>
        void TryPull(int i)
        {
            ConveyorSpec.Inputs(kind[i], facing[i], cell[i], inputBuffer, out int n);
            if (n <= 0) return;

            int start = cursor[i] % n;
            for (int k = 0; k < n; k++)
            {
                int b = (start + k) % n;
                int src = IndexAt(inputBuffer[b]);
                if (src < 0 || item[src] == ItemType.None || progress[src] < 1f) continue;

                // 상류가 정말 나를 향하고 있는지 확인한다 (옆 라인이 스쳐 지나가는 것뿐일 수 있다)
                if (!PointsAt(src, cell[i])) continue;

                item[i] = item[src];
                progress[i] = 0f;
                item[src] = ItemType.None;
                progress[src] = 0f;
                cursor[i] = (byte)((b + 1) % n);
                return;
            }
        }

        bool PointsAt(int src, Vector3Int target)
        {
            ConveyorSpec.Outputs(kind[src], facing[src], cell[src], liftUp[src], item[src], filter[src], portBuffer, out int n);
            for (int k = 0; k < n; k++)
                if (portBuffer[k] == target) return true;
            return false;
        }

        // ── 밖에서 밀어넣기 (추출기) ──────────────────────────────────────────

        /// <summary>
        /// <paramref name="from"/> 칸에 있는 기계가 인접 벨트로 아이템 하나를 내보낸다.
        /// 받아 줄 벨트는 "그 칸을 입력으로 인정하는" 벨트뿐이다 — 아무 이웃에나 밀어넣으면
        /// 옆을 지나가는 남의 라인을 거꾸로 오염시킨다.
        /// </summary>
        public bool TryInject(Vector3Int from, ItemType type)
        {
            if (type == ItemType.None) return false;

            for (int d = 0; d < 4; d++)
            {
                var f = (Facing)d;
                int i = IndexAt(from + f.Delta());
                if (i < 0 || !Accepts(i, from)) continue;
                item[i] = type;
                progress[i] = 0f;
                return true;
            }

            // 위/아래 칸도 본다. 추출기가 한 단 아래 라인에 떨어뜨리거나
            // 바로 위 수직 벨트에 올려 보내는 배치가 자연스럽게 성립해야 한다.
            foreach (var d in new[] { Vector3Int.down, Vector3Int.up })
            {
                int i = IndexAt(from + d);
                if (i < 0 || !Accepts(i, from)) continue;
                item[i] = type;
                progress[i] = 0f;
                return true;
            }
            return false;
        }

        /// <summary>
        /// from 칸에서 나갈 수 있는 방향 **전부** — from 을 입력으로 인정하는 이웃 벨트 쪽 (칸이 차 있어도 센다).
        /// 순서는 결정론적이다: 북·동·남·서. 수평 출구가 하나도 없을 때만 아래·위를 본다 —
        /// 위/아래 칸은 종류와 무관하게 받으므로(Accepts) 추출기 위를 스쳐 지나는 수평 라인이
        /// 상시 출구가 되는 것을 막는다 (예전 TryGetOutlet 의 우선순위 그대로).
        /// 추출기는 이 목록에 홈통을 하나씩 내고, 아이템은 목록을 번갈아 나간다 (MachineYard.DrainToConveyor).
        /// </summary>
        public int GetOutlets(Vector3Int from, Vector3Int[] buffer)
        {
            int n = 0;
            for (int d = 0; d < 4 && n < buffer.Length; d++)
            {
                var delta = ((Facing)d).Delta();
                int i = IndexAt(from + delta);
                if (i >= 0 && CouldAccept(i, from)) buffer[n++] = delta;
            }
            if (n > 0) return n;

            for (int k = 0; k < VerticalDeltas.Length && n < buffer.Length; k++)
            {
                int i = IndexAt(from + VerticalDeltas[k]);
                if (i >= 0 && CouldAccept(i, from)) buffer[n++] = VerticalDeltas[k];
            }
            return n;
        }

        /// <summary>출구가 될 수 있는 방향의 최대 수 (수평 4 또는 수직 2).</summary>
        public const int MaxOutlets = 4;

        /// <summary>from 칸의 첫 출구. 출구가 하나뿐이던 시절의 호환용 — 이제 GetOutlets 의 첫 원소다.</summary>
        public bool TryGetOutlet(Vector3Int from, out Vector3Int direction)
        {
            int n = GetOutlets(from, outletBuffer);
            direction = n > 0 ? outletBuffer[0] : Vector3Int.zero;
            return n > 0;
        }

        readonly Vector3Int[] outletBuffer = new Vector3Int[MaxOutlets];

        static readonly Vector3Int[] VerticalDeltas = { Vector3Int.down, Vector3Int.up };

        /// <summary>from 에서 target 칸의 벨트로 하나 밀어넣는다. 방향을 정해 놓고 넣는 TryInject.</summary>
        public bool TryInjectInto(Vector3Int target, Vector3Int from, ItemType type)
        {
            if (type == ItemType.None) return false;
            int i = IndexAt(target);
            if (i < 0 || !Accepts(i, from)) return false;
            item[i] = type;
            progress[i] = 0f;
            return true;
        }

        /// <summary>
        /// target 칸의 벨트가 from 칸에서 오는 것을 입력으로 **인정하는가** — 지금 자리가 있든 없든 상관없다(연결 여부만).
        /// 언로더의 출구가 벨트에 물려 있는지 화면에 알려 줄 때 쓴다. 실제로 지금 넣을 수 있는가는 <see cref="Accepts"/>.
        /// </summary>
        public bool AcceptsFrom(Vector3Int target, Vector3Int from)
        {
            int i = IndexAt(target);
            return i >= 0 && CouldAccept(i, from);
        }

        /// <summary>from 칸에 인접한, 받아 줄 수 있는 벨트가 하나라도 있는가 (칸이 차 있어도 true).</summary>
        public bool HasConnection(Vector3Int from)
        {
            for (int d = 0; d < 4; d++)
            {
                int i = IndexAt(from + ((Facing)d).Delta());
                if (i >= 0 && CouldAccept(i, from)) return true;
            }
            int b = IndexAt(from + Vector3Int.down);
            if (b >= 0 && CouldAccept(b, from)) return true;
            int u = IndexAt(from + Vector3Int.up);
            return u >= 0 && CouldAccept(u, from);
        }

        /// <summary>Accepts 에서 "지금 비어 있는가" 만 뺀 것. 연결 여부만 볼 때 쓴다.</summary>
        bool CouldAccept(int i, Vector3Int from)
        {
            if (!alive[i] || kind[i] == ConveyorKind.Merge) return false;
            Vector3Int c = cell[i];
            if (from == c + Vector3Int.up || from == c + Vector3Int.down) return true;
            ConveyorSpec.Inputs(kind[i], facing[i], c, inputBuffer, out int n);
            for (int k = 0; k < n; k++)
                if (inputBuffer[k] == from) return true;
            return false;
        }

        // ── 지지 검사 ────────────────────────────────────────────────────────

        /// <summary>
        /// 지지를 잃은 벨트를 걷어낸다. 걷어낸 개수를 돌려준다.
        ///
        /// **아래에서 위로 훑는다.** 밑단이 무너지면 그 위에 쌓인 수직 벨트도 같은 스윕에서
        /// 연쇄로 무너져야 한다. 위에서부터 훑으면 한 번에 한 층씩만 내려앉아
        /// 10층 라인이 사라지는 데 10번의 스윕이 걸린다.
        ///
        /// <paramref name="tryReclaim"/>(벨트 종류, 실려 있던 아이템) 은 "이 벨트와 그 위의 것을 인벤으로 **실제로**
        /// 받았는가" 다. 받지 못한 벨트는 걷어내지 않고 제자리에 둔다 — 지지 없이 떠 있지만 사라지지는 않는다.
        /// 자리가 생기면 다음 스윕이 다시 시도한다. 콜백이 받은 뒤에만 Remove 하므로 한 스윕에 여러 개가 떨어져도,
        /// 종류가 섞여도 총량이 정확히 보존된다 (자리를 "미리" 세는 술어로는 빈 칸 하나를 둘이 같이 세어 잃는다).
        /// null 이면 예전처럼 무조건 걷어낸다 (인벤이 없는 리그).
        /// 아래 벨트가 남으면 그 위 스택은 여전히 지지가 있으므로 그대로 서 있다 — 나중에 아래가 회수되면
        /// 같은 스윕에서(정렬 순) 이어서 무너진다.
        /// </summary>
        readonly List<int> sweepOrder = new List<int>();

        public int SweepUnsupported(System.Func<ConveyorKind, ItemType, bool> tryReclaim = null)
        {
            sweepOrder.Clear();
            for (int i = 0; i < count; i++)
                if (alive[i]) sweepOrder.Add(i);
            sweepOrder.Sort(CompareByHeight);

            int n = 0;
            Deferred = 0;
            foreach (int i in sweepOrder)
            {
                if (!alive[i]) continue;
                if (StillSupported(cell[i])) continue;
                if (tryReclaim != null && !tryReclaim(kind[i], item[i])) { Deferred++; continue; }
                Remove(cell[i]);
                n++;
            }
            return n;
        }

        /// <summary>마지막 스윕에서 지지를 잃었지만 받아 줄 자리가 없어 남겨 둔 벨트 수. 진단·테스트용.</summary>
        public int Deferred { get; private set; }

        int CompareByHeight(int a, int b) => cell[a].y.CompareTo(cell[b].y);

        /// <summary>
        /// 이미 놓인 벨트를 **계속 두어도 되는가** — 지지 소실 스윕의 판정. 설치 판정(<see cref="CheckSupport"/>)보다 **느슨하다**:
        /// 설치는 바닥이 평평해야 하지만 스윕은 받치는 게 남아 있기만 하면 둔다(이웃 굴착의 둥근 모서리·세이브 양자화로 라인이 통째로 사라지면 안 된다).
        /// 그래서 엄격(설치 통과) ⊂ 느슨(스윕 유지)이고, 설치 직후 스윕은 0개를 회수한다.
        ///
        /// **기존 지지 예외가 먼저고, 지형 판정은 그 앞 분기를 통과 못 한 칸에만 쓴다** — 지형 판정을 통째로 쓰면 수직 컨베이어 스택(리프트)과
        /// 지상 평지 칸이 첫 스윕에 전부 회수된다:
        ///  1. 바로 아래가 컨베이어 → 받쳐진 것이고, 칸이 블록으로 메워지지만 않았으면 둔다.
        ///  2. 지상 평지(<see cref="SurfaceWorld.IsGroundCell"/>) → 둔다.
        ///  3. 광산 발자국 안 → <see cref="PlacementGround.SweepOk"/> (지지 칸 윗층 열 4개가 고체이고 칸 안 고체가 절반 미만).
        /// </summary>
        bool StillSupported(Vector3Int c)
        {
            if (cellToIndex.ContainsKey(c + Vector3Int.down)) return NotBuried(c);
            if (SurfaceWorld.IsGroundCell(c)) return true;
            if (World == null || !PlacementGround.InMine(c)) return false;
            return PlacementGround.SweepOk(World.Field, c);
        }

        /// <summary>
        /// 벨트 칸이 나중에 블록으로 메워졌는가의 반대 — 칸 안 표본 8개 중 고체가 절반 미만이면 안 묻혔다(<see cref="PlacementGround.SweepOk"/> 의
        /// 두 번째 절반과 같은 기준). 지상 평지·월드 없는 리그는 지형이 없으니 늘 안 묻혔다.
        /// </summary>
        bool NotBuried(Vector3Int c)
        {
            if (World == null || !PlacementGround.InMine(c)) return true;
            PlacementGround.Base(c, out int i0, out int j0, out int k0);
            const int n = WorldSettings.SamplesPerMeter;
            int solid = 0;
            for (int dk = 0; dk < n; dk++)
            for (int di = 0; di < n; di++)
            for (int dj = 0; dj < n; dj++)
                if (World.Field.DensityAt(i0 + di, j0 + dj, k0 + dk) >= DensityScale.Iso) solid++;
            return solid * 2 < n * n * n;
        }

        // ── 세이브 ───────────────────────────────────────────────────────────

        /// <summary>살아 있는 슬롯을 순서대로 훑는다. 세이브와 렌더가 같은 열거를 쓴다.</summary>
        public IEnumerable<int> AliveIndices()
        {
            for (int i = 0; i < count; i++)
                if (alive[i]) yield return i;
        }

        /// <summary>세이브 복원 전용. 재고를 건드리지 않고 실린 아이템까지 그대로 놓는다.</summary>
        public int Restore(Vector3Int c, ConveyorKind k, Facing f, bool up, ItemType carried, float prog,
                            ItemType filterItem = default)
        {
            if (!ConveyorSettings.InBoundsWithSurface(c)) return -1;
            if (cellToIndex.ContainsKey(c)) return -1;

            int i;
            if (freeSlots.Count > 0)
            {
                i = freeSlots[freeSlots.Count - 1];
                freeSlots.RemoveAt(freeSlots.Count - 1);
            }
            else
            {
                if (count == cell.Length) Grow();
                i = count++;
            }

            cell[i] = c;
            kind[i] = k;
            facing[i] = f;
            liftUp[i] = up;
            alive[i] = true;
            item[i] = carried;
            progress[i] = Mathf.Clamp01(prog);
            cursor[i] = 0;
            filter[i] = filterItem;

            cellToIndex[c] = i;
            Count++;
            return i;
        }

        /// <summary>스크린샷·진단 전용. 흐름 규칙을 건너뛰고 그 칸에 아이템을 얹는다.</summary>
        public void PlaceItemForDisplay(int i, ItemType type, float prog)
        {
            if (!IsAlive(i)) return;
            item[i] = type;
            progress[i] = Mathf.Clamp01(prog);
        }

        public override string ToString() => $"컨베이어 {Count}개 (슬롯 {count}), 실린 아이템 {ItemCount}개";
    }
}
