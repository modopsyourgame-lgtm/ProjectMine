using ProjectMine.Items;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 2a 추출기. 광맥(3x3x3 덩어리)에 설치해서 자원을 자동으로 뽑는다.
    ///
    /// **왜 광맥을 원점 좌표로 붙드는가.** 자연 광맥은 시드에서 결정론적으로 생성되므로 저장하지 않는다
    /// (VeinDistribution 주석 참고 — F9 치트 광맥은 원점 표와 재질 변화분이 세이브에 실린다). 그래서 "어느 광맥인가" 를 가리킬 ID 가 따로 없고,
    /// 덩어리의 원점 칸 좌표가 곧 식별자다. 덩어리 어느 칸(어느 표본)을 조준해도
    /// VoxelWorld.TryGetVeinOriginAt 이 같은 원점을 주므로 한 광맥에 한 대 규칙을 이걸로 판정한다(<see cref="TryFindAimedVein"/>).
    ///
    /// **새 지형에서 서는 곳.** 광맥 윗면은 정수 평면이고(광맥 표본은 밀도 1.0 불변) 추출기 자리 칸(<see cref="CellOf"/>)의 바닥이 곧 그 평면이다.
    /// 칸이 흙·돌로 막혔거나 광맥 위에 부분 밀도 껍질이 남아 바닥이 울퉁불퉁하면 설치가 거부되고(<c>MachineYard.CanInstallExtractor</c> — 지지 판정은
    /// <c>PlacementGround</c> 하나), 평탄화 도구가 그 칸을 비우면 놓인다. 광맥 표본 자체는 평탄화도 못 건드린다.
    ///
    /// **왜 Minecart 처럼 CharacterController 를 쓰지 않는가.** 추출기는 움직이지 않는다.
    /// 설치되면 광맥에 붙어 있고, 회수하면 씬에서 사라져 인벤의 추출기 아이템으로 돌아간다.
    /// 그래서 물리도 콜라이더도 필요 없고, 보이는 몸통(BuildBody)만 있으면 된다.
    ///
    /// 인벤은 정확히 1칸(100개)이고 가득 차면 **멈춘다.** 흘려보내지 않는 이유는
    /// 플레이어를 설치 지점으로 다시 불러오는 게 이 기계의 설계 의도이기 때문이다
    /// (근거는 ExtractorSpec 주석).
    /// </summary>
    public class Extractor : MonoBehaviour
    {
        [Header("상호작용 범위 (m)")]
        [Tooltip("이 거리 안이면 내용물을 꺼내거나 회수할 수 있다. 수레와 같은 3m.")]
        public float interactRange = 3f;

        /// <summary>설치된 등급. 설치 전에는 Portable(0)이지만 VeinType 이 Air 라 돌지 않는다.</summary>
        public ExtractorTier Tier { get; private set; }

        /// <summary>붙어 있는 광맥의 원점 블록 좌표. 한 광맥에 한 대 규칙의 열쇠다.</summary>
        public Vector3Int VeinOrigin { get; private set; }

        /// <summary>붙어 있는 광맥의 종류. CopperVein / IronVein / GoldVein.</summary>
        public BlockType VeinType { get; private set; }

        /// <summary>이 추출기가 뽑는 아이템. 광맥 종류에서 유도하므로 따로 저장하지 않는다.</summary>
        public ItemType Produced => ItemDatabase.DropOf(VeinDistribution.OreOf(VeinType));

        /// <summary>정확히 1칸. 종류가 하나뿐이라 그 이상이 필요 없다.</summary>
        public Inventory Inventory { get; } = new Inventory(ExtractorSpec.SlotCount);

        /// <summary>더 담을 수 없는가. 설치 전(Produced == None)에도 true 라 헛돌지 않는다.</summary>
        public bool IsFull
        {
            get
            {
                ItemType produced = Produced;
                return produced == ItemType.None || Inventory.RoomFor(produced) <= 0;
            }
        }

        /// <summary>다음 1개까지의 진행도 0~1. UI 게이지용.</summary>
        public float Progress01
        {
            get
            {
                if (IsFull) return 1f;
                double produced = runSeconds * ExtractorSpec.ItemsPerSecond(Tier);
                return Mathf.Clamp01((float)(produced - System.Math.Floor(produced)));
            }
        }

        /// <summary>설치되어 실제로 돌고 있는가.</summary>
        public bool IsRunning => Produced != ItemType.None && !IsFull;

        // 진행도를 "소수점 개수" 로 쌓지 않고 **가동 시간** 으로 쌓는다.
        //
        // 프레임마다 rate*dt 를 더하면 float 오차가 프레임 수만큼 누적된다.
        // 실제로 초당 0.05개를 0.1초씩 600번 돌렸더니 3.0 에 아주 살짝 못 미쳐 2개만 나왔다.
        // 시간만 쌓아 두고 개수는 한 번의 곱셈으로 뽑으면 오차가 곱셈 한 번치로 끝난다.
        double runSeconds;
        long emitted;

        // 위 곱셈이 경계에서 3.0 대신 2.9999... 로 떨어지는 것만 흡수한다.
        const double Epsilon = 1e-9;

        /// <summary>
        /// 광맥에 설치한다. 같은 광맥에 두 대가 붙지 않도록 막는 건 호출하는 쪽 책임이다
        /// (추출기 스스로는 다른 추출기를 알지 못한다).
        /// </summary>
        public void Install(ExtractorTier tier, Vector3Int veinOrigin, BlockType veinType)
        {
            Tier = tier;
            VeinOrigin = veinOrigin;
            VeinType = veinType;
            runSeconds = 0d;
            emitted = 0L;

            if (!VeinDistribution.IsVein(veinType))
            {
                // 광맥이 아니면 Produced 가 None 이 되어 조용히 멈춘다. 조용히 멈추면 원인을 못 찾으니 남긴다.
                Debug.LogWarning($"[추출기] 광맥이 아닌 블록({veinType})에 설치를 시도했다. " +
                                 $"원점 {veinOrigin} — 이 추출기는 아무것도 뽑지 않는다.");
            }
        }

        // Update 를 두지 않는다. 진행은 MachineYard.Update 가 한 곳에서 돌린다.
        //
        // 처음에는 여기에도 Update() => Tick(Time.deltaTime) 이 있었는데,
        // MachineYard 도 같은 인스턴스를 Tick 해서 **한 프레임에 두 번** 돌았다.
        // 설치된 모든 추출기가 정확히 2배로 산출했고, 설계 전제(대형이 손 채굴보다 느리다)가 뒤집혔다.
        // Tick 을 직접 부르는 테스트로는 안 잡히고 실제 프레임에서만 터진다.
        // 수명을 쥔 쪽(MachineYard)이 진행도 쥔다.

        /// <summary>
        /// 프레임에 기대지 않고 직접 굴릴 수 있는 이음매.
        /// 테스트가 Tick(ExtractorSpec.SecondsPerItem(tier)) 한 번으로 1개 산출을 확인할 수 있어야 하므로
        /// 프레임 진행은 MachineYard 가 이걸 부른다 (Minecart.TickTravel 과 같은 방식).
        /// 산출 속도는 여기 박아 두지 않고 ExtractorSpec 에서만 읽는다 — 밸런스 조정이 한 곳에서 끝나야 한다.
        ///
        /// 가득 차면 **누적 자체를 멈춘다.** 계속 쌓아 두면 비우는 순간 몇 개가 한꺼번에 튀어나와서
        /// "가득 차면 멈춘다" 는 규칙이 무의미해진다.
        /// </summary>
        public void Tick(float deltaTime)
        {
            if (deltaTime <= 0f) return;

            ItemType produced = Produced;
            if (produced == ItemType.None) return;   // 설치되지 않았거나 광맥이 아니다
            if (IsFull) return;                      // 가득 참 — 가동 시간을 쌓지 않는다

            runSeconds += deltaTime;

            long target = (long)(runSeconds * ExtractorSpec.ItemsPerSecond(Tier) + Epsilon);
            while (emitted < target)
            {
                if (Inventory.Add(produced, 1) <= 0) break;   // 방어용. IsFull 을 통과했으니 여기 오면 안 된다
                emitted++;

                if (IsFull)
                {
                    Debug.Log($"[추출기] {ExtractorSpec.DisplayName(Tier)} 가득 참 — " +
                              $"{ItemDatabase.DisplayName(produced)} {Inventory.TotalCount()}개, 원점 {VeinOrigin}. " +
                              "비우기 전까지 멈춘다.");
                    break;
                }
            }
        }

        /// <summary>
        /// 눈에 보이는 몸통. 등급마다 크기가 달라 셋을 멀리서도 구분할 수 있다.
        /// 프리미티브가 달고 오는 콜라이더는 지운다 — 광맥 조준 레이캐스트가 이 상자에 먼저 맞으면
        /// 광맥을 못 고르게 된다 (Minecart.BuildBody 와 같은 이유).
        ///
        /// **반드시 Install 뒤에 부른다.** 크기가 Tier 에서 나오는데 설치 전 Tier 는 0(휴대용)이라
        /// 순서를 바꾸면 대형 추출기가 휴대용 크기로 서 버린다. 한 번 만든 뒤에는 다시 만들지 않는다
        /// (AddComponent 가 Awake 를 즉시 돌리므로 Install 이 이 컴포넌트의 Bind 역할이다).
        /// </summary>
        public void BuildBody(Material material)
        {
            bodyMaterial = material;
            if (transform.Find("Body") != null) return;

            var body = MakeCube("Body", material);
            Vector3 size = BodySize(Tier);
            body.transform.localScale = size;
            body.transform.localPosition = new Vector3(0f, size.y * 0.5f, 0f);   // 발바닥이 원점
        }

        Material bodyMaterial;
        Material chuteMaterial;

        /// <summary>출구 방향들. 슬롯 k 의 홈통은 chutes[k]. 벨트 배치가 바뀌면 MachineYard 가 다시 넘긴다.</summary>
        readonly Vector3Int[] outlets = new Vector3Int[ConveyorNetwork.MaxOutlets];
        readonly Transform[] chutes = new Transform[ConveyorNetwork.MaxOutlets];
        int outletCount;

        /// <summary>
        /// 배출구. 아이템이 나가는 쪽으로 몸통에서 벨트 위까지 뻗는 납작한 홈통이다.
        /// 벨트가 붙지 않았으면 없다 — 붙는 순간 그쪽으로 튀어나오므로 "어느 쪽으로 나가는가" 가 보인다.
        /// **벨트가 여럿 붙으면 홈통도 여럿이다.** 아이템은 출구를 번갈아 나간다 (<see cref="OutletCursor"/>,
        /// MachineYard.DrainToConveyor). 예전엔 첫 번째 하나만 받아 광맥 하나에서 두 방향으로 못 내보냈다.
        ///
        /// 높이는 <see cref="ConveyorShape.DeckHeight"/> 에 맞춘다. 벨트 판 윗면과 같은 높이라
        /// 홈통 끝이 벨트 위에 얹힌 것처럼 보인다. 실제 이송은 MachineYard 가 같은 방향들로 한다.
        /// </summary>
        public Vector3Int Outlet => outletCount > 0 ? outlets[0] : Vector3Int.zero;

        public int OutletCount => outletCount;
        public Vector3Int OutletAt(int k) => k >= 0 && k < outletCount ? outlets[k] : Vector3Int.zero;

        /// <summary>다음에 내보낼 출구 슬롯. 성공한 출구의 다음으로 옮긴다 (분산 벨트의 커서와 같은 규칙).</summary>
        public int OutletCursor { get; set; }

        /// <summary>출구 하나. 호환용 — 여럿이면 <see cref="SetOutlets"/>.</summary>
        public void SetOutlet(Vector3Int direction)
        {
            if (direction == Vector3Int.zero) { SetOutlets(null, 0); return; }
            singleOutlet[0] = direction;
            SetOutlets(singleOutlet, 1);
        }

        readonly Vector3Int[] singleOutlet = new Vector3Int[1];
        bool outletsApplied;

        /// <summary>
        /// 출구 목록을 통째로 정한다. 같은 목록이면 아무것도 안 한다. 슬롯 k 마다 홈통 하나 —
        /// 슬롯 0 의 이름은 "Chute" (테스트·캡처가 찾는다), 나머지는 "Chute1", "Chute2"….
        /// 목록이 바뀌면 커서는 0 으로.
        /// </summary>
        public void SetOutlets(Vector3Int[] directions, int n)
        {
            if (directions == null) n = 0;
            if (n > outlets.Length) n = outlets.Length;

            bool same = n == outletCount;
            for (int k = 0; same && k < n; k++) same = outlets[k] == directions[k];
            if (same && outletsApplied) return;   // 홈통 유무로 추정하면 안 된다 — 아래(down) 출구는 홈통이 없다

            outletCount = n;
            for (int k = 0; k < n; k++) outlets[k] = directions[k];
            OutletCursor = 0;
            outletsApplied = true;

            for (int k = 0; k < chutes.Length; k++)
            {
                if (k >= n || outlets[k] == Vector3Int.down)   // 아래로 떨어뜨리는 출구는 홈통이 없다
                {
                    if (chutes[k] != null) chutes[k].gameObject.SetActive(false);
                    continue;
                }
                if (chutes[k] == null)
                {
                    if (chuteMaterial == null) chuteMaterial = DarkenedBody();
                    chutes[k] = MakeCube(k == 0 ? "Chute" : $"Chute{k}", chuteMaterial).transform;
                }
                chutes[k].gameObject.SetActive(true);
                PlaceChute(chutes[k], outlets[k]);
            }
        }

        void PlaceChute(Transform chute, Vector3Int direction)
        {
            Vector3 body = BodySize(Tier);
            if (direction == Vector3Int.up)
            {
                // 위 수직 벨트로 올려보낸다 — 지붕 한가운데 짧은 굴뚝
                chute.localRotation = Quaternion.identity;
                chute.localScale = new Vector3(ChuteWidth, 0.2f, ChuteWidth);
                chute.localPosition = new Vector3(0f, body.y + 0.1f, 0f);
                return;
            }

            // 몸통 옆면에서 칸 경계 너머(+0.1m)까지. 바닥은 벨트 덱 높이.
            float from = body.x * 0.5f;
            float to = 0.5f + ChuteOverhang;
            Vector3 d = direction;
            chute.localScale = new Vector3(ChuteWidth, ChuteHeight, to - from);
            chute.localRotation = Quaternion.LookRotation(d, Vector3.up);
            chute.localPosition = d * ((from + to) * 0.5f)
                                  + new Vector3(0f, ConveyorShape.DeckHeight + ChuteHeight * 0.5f, 0f);
        }

        /// <summary>
        /// 홈통 색. 몸통과 같은 색이면 몸통에 묻혀 안 보인다 — 같은 머티리얼을 어둡게 복제한다.
        /// 추출기당 한 번만 만들어 홈통들이 같이 쓴다.
        /// </summary>
        Material DarkenedBody()
        {
            if (bodyMaterial == null) return null;
            var m = new Material(bodyMaterial) { name = "ExtractorChute" };
            foreach (var prop in new[] { "_BaseColor", "_Color" })
            {
                if (!m.HasProperty(prop)) continue;
                Color c = m.GetColor(prop);
                m.SetColor(prop, new Color(c.r * ChuteShade, c.g * ChuteShade, c.b * ChuteShade, c.a));
            }
            return m;
        }

        const float ChuteShade = 0.5f;

        public const float ChuteWidth = 0.30f;
        public const float ChuteHeight = 0.06f;
        /// <summary>칸 경계를 넘어 벨트 위로 걸치는 길이.</summary>
        public const float ChuteOverhang = 0.10f;

        GameObject MakeCube(string name, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                col.enabled = false;   // Destroy 는 프레임 끝까지 미뤄진다 — 그 사이 수레·레이가 걸리지 않게 바로 끈다
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);   // 에디터 배치모드 스크린샷도 이걸 부른다
            }
            go.transform.SetParent(transform, false);
            if (material != null) go.GetComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        /// <summary>등급별 몸통 배율. 대형이라도 한 변 0.9m 라 자기 칸(1m) 안에 든다.</summary>
        public static float TierScale(ExtractorTier tier)
        {
            switch (tier)
            {
                case ExtractorTier.Portable: return 1f;    // 0.50 x 0.75 x 0.50
                case ExtractorTier.Fixed: return 1.4f;     // 0.70 x 1.05 x 0.70
                case ExtractorTier.Large: return 1.8f;     // 0.90 x 1.35 x 0.90
                default: return 1f;
            }
        }

        /// <summary>몸통 크기. 고스트가 같은 값을 읽는다.</summary>
        public static Vector3 BodySize(ExtractorTier tier)
        {
            float side = DefaultBodySize * TierScale(tier);
            return new Vector3(side, side * DefaultHeightRatio, side);
        }

        const float DefaultBodySize = 0.5f;
        const float DefaultHeightRatio = 1.5f;

        /// <summary>
        /// 추출기가 서는 칸. 3x3x3 덩어리 윗면 아홉 칸의 **정중앙** (원점 +1, +1).
        /// 2x2x2 시절엔 윗면이 네 칸이라 가운데가 없었고 +x+z 모서리 칸에 붙어 불편했다.
        /// 아이템을 넘기는 칸(DrainToConveyor)도 이 칸이다.
        /// </summary>
        public static Vector3Int CellOf(Vector3Int veinOrigin) =>
            new Vector3Int(veinOrigin.x + VeinDistribution.VeinSize / 2,
                           veinOrigin.y + VeinDistribution.VeinSize,
                           veinOrigin.z + VeinDistribution.VeinSize / 2);

        /// <summary>발바닥 위치 — 그 칸 바닥 한가운데. 벨트 판과 같은 바닥 기준이다.</summary>
        public static Vector3 FootOf(Vector3Int veinOrigin) => ConveyorShape.FloorCenter(CellOf(veinOrigin));

        /// <summary>
        /// 조준점 안쪽으로 들어가 표본을 고르는 깊이 (m) — <c>VoxelRaycast.Raycast</c> 가 조준 재질(<c>TargetType</c>)을 정하는 값, 굴착 보호가 조준 칸을 정하는 값과 **같다**.
        /// 이 값이 어긋나면 "광맥을 조준했다" 와 "그 광맥의 원점" 이 서로 다른 표본을 보게 된다.
        /// </summary>
        public static readonly float AimDepth = WorldSettings.SampleSize * 0.3f;

        /// <summary>
        /// 조준한 점(<paramref name="point"/>, 표면 법선 <paramref name="normal"/>)이 가리키는 광맥의 원점과 종류. 광맥이 아니면 false.
        ///
        /// **조준점에서 가장 가까운 고체 표본**(<see cref="DensityField.MaterialNear"/> 가 재질을 고르는 것과 같은 표본)의 재질이 광맥이면, 그 표본이 든 1m 칸으로
        /// <see cref="VoxelWorld.TryGetVeinOriginAt"/> 에 묻는다. 광맥 재질 영역은 칸에 정렬된 6x6x6 표본이라 광맥 재질 표본이 든 칸은 늘 그 광맥의 27칸 중 하나다 —
        /// 그래서 월드가 아는 광맥(자연 해시 · 치트 원점 표)이면 조준 재질이 광맥일 때 원점이 나온다(표에 없는 재질만의 광맥은 false).
        /// 옛 방식(레거시 칸 <c>floor(점 - 우세축 x 0.25)</c>)은 광맥 가장자리·구가 남긴 껍질 위의 조준점에서 칸이 광맥 밖으로 빠져 "재질은 광맥인데 원점이 없는" 어긋남이 났다.
        /// </summary>
        public static bool TryFindAimedVein(VoxelWorld world, Vector3 point, Vector3 normal, out Vector3Int origin, out BlockType type)
        {
            origin = default;
            type = BlockType.Air;
            if (world == null) return false;

            DensityField field = world.Field;
            if (!TerrainCarver.TryNearestSolidSample(field, point - normal * AimDepth, out int i, out int j, out int k)) return false;
            if (!VeinDistribution.IsVein(field.MaterialAt(i, j, k))) return false;

            Vector3Int cell = TerrainCarver.CellOfSample(i, j, k);
            return world.TryGetVeinOriginAt(cell.x, cell.y, cell.z, out origin, out type);
        }

        /// <summary>수레와 같은 판정 — 높이는 무시하고 XZ 평면 거리만 본다.</summary>
        public bool InRange(Vector3 point)
        {
            Vector3 d = transform.position - point;
            d.y = 0f;
            return d.magnitude <= interactRange;
        }

        public override string ToString()
        {
            ItemType produced = Produced;
            string what = produced == ItemType.None ? "미설치" : ItemDatabase.DisplayName(produced);
            string state = produced == ItemType.None
                ? ""
                : IsFull ? " 가득" : $" 진행 {Progress01 * 100f:F0}%";

            return $"{ExtractorSpec.DisplayName(Tier)} @{VeinOrigin} " +
                   $"{what} {Inventory.TotalCount()}/{Inventory.Capacity}개{state}";
        }
    }
}
