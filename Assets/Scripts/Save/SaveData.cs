using System;

namespace ProjectMine.Save
{
    /// <summary>
    /// 저장 파일의 최상위 구조. Unity JsonUtility 로 직렬화하므로
    /// 전부 [Serializable] 이고 public 필드만 쓴다 (프로퍼티는 직렬화되지 않는다).
    /// </summary>
    [Serializable]
    public class SaveFile
    {
        /// <summary>
        /// 저장 파일 형식 버전. **필드 순서상 맨 앞에 둔다** — 사람이 파일을 열었을 때
        /// 첫 줄에 보이는 게 버전이어야 한다.
        ///
        /// 읽을 때 필드가 없으면 0으로 남아 버전 검사에서 거부된다.
        /// 새 파일을 만들 때만 <see cref="SaveSystem.Capture"/>가 현재 버전을 넣는다.
        /// </summary>
        public int version = 0;

        /// <summary>
        /// 월드 생성 시드. 델타는 "생성 결과와의 차이" 라서 시드가 다르면 의미가 없어진다.
        /// 그래서 시드도 저장하고, 불러올 때 이 시드로 다시 생성한 위에 델타를 얹는다.
        /// </summary>
        public int seed;

        public PlayerSave player = new PlayerSave();
        public EconomySave economy = new EconomySave();
        public InventorySave inventory = new InventorySave();
        public PickaxeSave pickaxes = new PickaxeSave();
        public MinecartSave minecart = new MinecartSave();

        /// <summary>
        /// 2a. 광맥 자체는 결정론적이라 저장하지 않는다. 플레이어가 놓은 것만 남긴다.
        /// </summary>
        public MachineSave machines = new MachineSave();

        /// <summary>2b-UI 핫바. 어떤 칸에 무엇을 담아 뒀는지와 고른 칸.</summary>
        public HotbarSave hotbar = new HotbarSave();

        /// <summary>
        /// 처음 상태와 다른 밀도 표본(절대값)을 GZip + base64 로 담는다 (v14, 옛 이름 voxelDelta). 자세한 배치는 VoxelDelta 참고.
        /// 필드 이름을 바꾼 것은 스키마가 달라졌다는 걸 눈에 띄게 하려는 것이다 — 옛 파일은 버전 검사에서 먼저 걸러진다.
        /// </summary>
        public string terrainDelta = "";

        /// <summary>
        /// 처음 상태와 다른 **재질** 표본(절대값)을 GZip + base64 로 담는다 (v15). 밀도 델타와 독립된 별도 구간이다 —
        /// 평탄화가 채운 바닥 재질, 치트 광맥(F9) 재질처럼 지형 생성 규칙 밖에서 바뀐 재질이 실린다. 바뀐 재질이 없으면 빈 문자열.
        /// 자세한 배치는 VoxelDelta 참고.
        /// </summary>
        public string materialDelta = "";

        /// <summary>
        /// 치트 광맥(F9)의 원점 표 (v15). 광맥 재질 자체는 위 materialDelta 가 복원하지만, 어느 3x3x3 이 한 덩어리인지(원점)는
        /// 재질만으로 못 정한다 — 맞닿은 광맥이 있다. 그래서 표를 명시적으로 저장한다. 불러오기는 지형을 복원한 뒤 이 표를 재질과 대조해 되살린다.
        /// (원점 y, z, x 순으로 정렬해 쓴다 — 같은 상태는 같은 파일.)
        /// </summary>
        public VeinOverrideSave[] veinOverrides = Array.Empty<VeinOverrideSave>();

        /// <summary>
        /// 광산 입구 확장 단계 (v16, 1~3 — <c>VoxelWorld.EntranceStage</c>). 파낸 **모양**은 위 terrainDelta 가 이미 복원하므로 여기는 단계 정수 하나뿐이다:
        /// "몇 단계까지 샀나" 는 밀도로 역추정할 수 없다 (플레이어가 같은 자리를 손으로 파도 모양이 같다). 불러오기는 지형을 복원한 뒤 이 정수만 세운다 —
        /// **다시 파지 않는다** (확장 뒤에 평탄화로 채운 바닥을 도로 깎는다). 범위 밖이면 월드를 건드리기 전에 손상된 파일로 거부한다.
        /// </summary>
        public int entranceStage = ProjectMine.World.EntranceStages.First;

        /// <summary>
        /// 땅에 **설치된** 차량들 (v16, 종류당 한 대라 많아야 3개 — ATV·소형 트럭·대형 트럭). 인벤에 든 차량은 InventorySave 의 ItemType 61~63 한 개로 실리므로 여기 없다.
        /// 불러오기는 이 배열을 복원하기 전에 월드의 차량을 항상 전부 치운다 — 파일에 차량이 없으면 저장 후에 꺼낸 차량이 불러온 월드에 남지 않는다.
        /// </summary>
        public VehicleSave[] vehicles = Array.Empty<VehicleSave>();

        // 상점 주변에 놓을 금고 자리가 모두 차 있을 때 보관할 차량 물품 (v17).
        public InventorySave vehicleRecovery = new InventorySave();

        // VehicleKind 순서의 카메라 거리 (v18). 땅에 설치하지 않은 차종도 포함한다.
        public float[] vehicleCameraDistances = Array.Empty<float>();
        // VehicleKind 순서의 운전석 시점 선택 (v19). v17·18의 기본값은 3인칭이다.
        public bool[] vehicleFirstPerson = Array.Empty<bool>();

        /// <summary>
        /// 이 파일을 저장할 때의 "처음 상태 지형" 지문 (16진수 문자열, TerrainGenerator.Fingerprint).
        /// 델타는 그 지형 위의 변화분이라 생성 규칙(광석 덩어리 분포·밀도 규약 등)이 바뀌면 다른 지형 위에 얹힌다 —
        /// 손맛을 조절하느라 규칙을 바꾼 뒤 옛 v14 파일이 조용히 엉뚱한 지형을 만들지 않게 불러올 때 대조한다.
        /// </summary>
        public string terrainFingerprint = "";

        // --- 아래는 사람이 파일을 열어봤을 때 상황을 알 수 있게 남기는 값이다.
        //     불러오기는 이 값들을 쓰지 않는다.
        public int statChangedSamples;
        public int statChangedChunks;
        public int statChangedMaterialSamples;
        public int statChangedMaterialChunks;
        public string statSavedAt = "";
    }

    /// <summary>치트 광맥 하나 — 원점(3x3x3 의 최소 모서리 칸)과 광맥 종류(BlockType). JsonUtility 가 Vector3Int·튜플을 못 다뤄 풀어 쓴다.</summary>
    [Serializable]
    public class VeinOverrideSave
    {
        public int x, y, z;
        public int type;
    }

    [Serializable]
    public class PlayerSave
    {
        public float posX, posY, posZ;
        public float yaw, pitch;
    }

    [Serializable]
    public class EconomySave
    {
        public int money;
        public int debt;
        public bool bankrupt;

        /// <summary>GameClock.ElapsedGameSeconds. 남은 기한과 현재 날짜가 전부 여기서 나온다.</summary>
        public float elapsedGameSeconds;
    }

    /// <summary>
    /// 인벤은 칸 순서가 의미를 가지므로 (칸별 종류, 개수) 두 배열로 그대로 뜬다.
    /// JsonUtility 는 Dictionary 를 직렬화하지 못해서 배열 두 개로 나눴다.
    ///
        /// 플레이어 인벤 전부를 저장한다. 칸 0~8이 핫바이고, 광석·곡괭이·설치물이 한 배열에 든다.
    /// 핫바 칸은 개수 0 이어도 종류가 남는다("회색 0") — 복원할 때 그 종류를 살린다.
    /// </summary>
    [Serializable]
    public class InventorySave
    {
        public int[] slotTypes = Array.Empty<int>();
        public int[] slotCounts = Array.Empty<int>();
    }

    /// <summary>
    /// 곡괭이는 인벤 아이템이라 보유 목록은 인벤 배열이 말한다. 여기는 **장착**만 남는다.
    /// </summary>
    [Serializable]
    public class PickaxeSave
    {
        /// <summary>장착 중인 티어. 맨손이면 -1 이다.</summary>
        public int equipped = -1;
    }

    /// <summary>
    /// SPEC 4-1 광산수레. **레일 위에 설치돼 있을 때만** 뜻이 있다 — 설치 칸과 인벤. 한 대뿐이라 배열이 아니다.
    /// 인벤에 든 수레는 InventorySave 에 ItemType.Minecart(60) 한 개로 실리므로 여기 따로 없다.
    /// 위치·회전은 저장하지 않는다 — 복원이 그 칸의 레일 조각에서 덱 중심과 축을 다시 뽑는다(즉시 정렬).
    /// </summary>
    [Serializable]
    public class MinecartSave
    {
        /// <summary>레일 위에 설치돼 있는가. 아니면 아래 값들은 의미가 없다.</summary>
        public bool placed;

        /// <summary>설치된 레일 칸(정수). JSON에서 비유한 좌표가 들어와도 정수로 바뀌기 전에 걸러낸다.</summary>
        public double cellX, cellY, cellZ;

        public int[] slotTypes = Array.Empty<int>();
        public int[] slotCounts = Array.Empty<int>();
    }

    /// <summary>
    /// 땅에 설치된 차량 한 대 (v16). 수레와 달리 레일이 없는 자유 주행이라 **위치와 방향을 직접** 저장한다 — 발 위치(CharacterController 원점)와 차체 방향(yaw, 도).
    /// pitch/roll 은 없다 (직립 캡슐이라 차체는 기울지 않는다). 인벤은 그 차량의 칸 수(<c>VehicleSpec.SlotCount</c>)만큼의 평행 배열이다.
    /// 필드 이름에 <c>tier</c>/<c>facing</c>/<c>filterItem</c> 을 쓰지 않는다 — 다른 저장고·언로더 세이브 테스트가 JSON 전체를 문자열 치환해 그 이름을 찾는다.
    /// 탑승 상태·속도는 저장하지 않는다 — 불러오면 서 있는 차이고, 타고 있던 사람은 내린 상태다.
    /// </summary>
    [Serializable]
    public class VehicleSave
    {
        /// <summary>VehicleKind (0 ATV / 1 소형 트럭 / 2 대형 트럭). 범위 밖이면 불러올 때 그 차량만 건너뛰고 경고한다.</summary>
        public int kind;

        public float posX, posY, posZ;

        /// <summary>차체 방향 (도, 0~360 또는 모터의 HeadingDeg 그대로).</summary>
        public float yaw;

        public int[] slotTypes = Array.Empty<int>();
        public int[] slotCounts = Array.Empty<int>();
    }

    /// <summary>
    /// 2a 설치물. 광맥은 결정론적 생성이라 저장하지 않고, 플레이어가 놓은 것만 남긴다.
    /// JsonUtility 가 중첩 리스트를 잘 다루지 못해 항목마다 [Serializable] 클래스로 나눴다.
    /// </summary>
    [Serializable]
    public class MachineSave
    {
        // 미설치 재고(boxStock / extractorStock / conveyorStock)는 버전 6 에서 빠졌다.
        // 설치물이 인벤 아이템이 되어 InventorySave 가 그것까지 담는다.

        public ExtractorSave[] extractors = Array.Empty<ExtractorSave>();
        public BoxSave[] boxes = Array.Empty<BoxSave>();
        public ConveyorSave[] conveyors = Array.Empty<ConveyorSave>();

        // 2c (버전 7). 복원 순서: 레일 → 레버 → 하역장 (레버·하역장이 붙을 레일이 먼저 있어야 한다).
        public RailSave[] rails = Array.Empty<RailSave>();
        public LeverSave[] levers = Array.Empty<LeverSave>();
        public DockSave[] docks = Array.Empty<DockSave>();

        /// <summary>2d-1 (버전 9). 자동 판매기 — 광맥과 달리 결정론적이지 않으므로 저장한다.</summary>
        public VendorSave[] vendors = Array.Empty<VendorSave>();

        /// <summary>2d-2 (버전 10). 용광로/주조기/조합기. 주조기·조합기가 어느 용광로에 붙었는지는
        /// 저장하지 않는다 — 매 프레임 인접 칸에서 다시 찾으므로(Extractor 의 배출구와 같은 방식)
        /// 지형(용광로 배치)만 같으면 복원 순서와 무관하게 저절로 다시 이어진다.</summary>
        public FurnaceSave[] furnaces = Array.Empty<FurnaceSave>();
        public CasterSave[] casters = Array.Empty<CasterSave>();
        public CombinerSave[] combiners = Array.Empty<CombinerSave>();

        /// <summary>2e-2 후속 (버전 13). 언로더 — 자리·내보내는 방향·지정 종류. 붙은 저장고·출구 벨트는 저장하지 않는다(매 프레임 이웃에서 다시 찾는다).</summary>
        public UnloaderSave[] unloaders = Array.Empty<UnloaderSave>();
    }

    /// <summary>
    /// 2e-2 후속 언로더. 버퍼가 없어 내용물이 없다 — 자리(cell), **내보내는 방향(facing, Facing 0~3)**, 지정 종류(filterItem, ItemType).
    /// 지정이 없으면 0. 어느 저장고에서 꺼내는지는 저장하지 않는다 — 주조기가 용광로를 찾듯 매 프레임 이웃에서 다시 찾으므로
    /// 복원 순서가 상관없고 "끊어진 링크" 라는 상태가 없다.
    /// </summary>
    [Serializable]
    public class UnloaderSave
    {
        public int cellX, cellY, cellZ;
        public int facing;
        public int filterItem;
    }

    /// <summary>2d-1 자동 판매기. 상태가 없다 — 자리와 누계(팔린 개수·매출)뿐.</summary>
    [Serializable]
    public class VendorSave
    {
        public int cellX, cellY, cellZ;
        public int soldCount;
        public int revenue;
    }

    /// <summary>2d-2 용광로. 녹은 금속(moltenAmount)은 아이템이 아니라 여기서만 정수로 남는다.</summary>
    [Serializable]
    public class FurnaceSave
    {
        public int cellX, cellY, cellZ;

        /// <summary>투입 버퍼에 든 광석(ItemType). 없으면 0.</summary>
        public int oreItemType;
        public int oreCount;

        public int moltenAmount;

        /// <summary>MetalKind. 잠겨 있지 않으면 -1.</summary>
        public int lockedMetal = -1;
    }

    /// <summary>2d-2 주조기. 버퍼(만들어 둔 주괴)만 남는다 — 붙은 용광로는 저장하지 않는다(위 MachineSave 주석 참고).</summary>
    [Serializable]
    public class CasterSave
    {
        public int cellX, cellY, cellZ;
        public int outputItemType;
        public int outputCount;
    }

    /// <summary>2d-2 조합기. 주조기와 같은 모양(버퍼만 저장).</summary>
    [Serializable]
    public class CombinerSave
    {
        public int cellX, cellY, cellZ;
        public int outputItemType;
        public int outputCount;
    }

    /// <summary>2c 레일 한 칸. 표면 추종(kind 2)도 그대로 저장한다 — 복원은 판정 없이 놓으므로 종류를 다시 계산하지 않는다.</summary>
    [Serializable]
    public class RailSave
    {
        public int cellX, cellY, cellZ;

        /// <summary>RailKind (0 평 / 1 경사 / 2 입구 경사로 표면 추종).</summary>
        public int kind;

        /// <summary>Facing. 경사는 오르는 쪽, 평은 이웃이 없을 때 그리는 축.</summary>
        public int facing;
    }

    /// <summary>2c 레버. 상태가 없다 — 자리와 붙은 레일 쪽 방향뿐.</summary>
    [Serializable]
    public class LeverSave
    {
        public int cellX, cellY, cellZ;
        public int facing;
    }

    /// <summary>2c 하역장·적재장. mode 가 방향이다 (DockMode 0 내리기 / 1 싣기).</summary>
    [Serializable]
    public class DockSave
    {
        public int cellX, cellY, cellZ;
        public int facing;
        public int mode;
    }

    [Serializable]
    public class ExtractorSave
    {
        public int tier;

        /// <summary>붙어 있는 광맥의 원점 블록 좌표. 이게 광맥 식별자다.</summary>
        public int veinX, veinY, veinZ;

        /// <summary>광맥 종류 (BlockType). 광종을 좌표에서 다시 뽑지 않고 그대로 남긴다.</summary>
        public int veinType;

        public float posX, posY, posZ;

        /// <summary>추출기 인벤은 1칸이라 종류와 개수만 있으면 된다.</summary>
        public int itemType;
        public int itemCount;
    }

    [Serializable]
    public class BoxSave
    {
        /// <summary>
        /// 놓인 **칸**. 2b 부터 상자는 칸에 정렬된다 — 컨베이어가 "출력 칸에 상자가 있는가" 를
        /// 판정하려면 임의 좌표로는 안 된다. 구버전은 어차피 로드를 거부하므로 승격 코드는 없다.
        /// </summary>
        public int cellX, cellY, cellZ;
        public float yaw;

        /// <summary>2e-2 (버전 12). StorageTier — 0 상자(20칸) / 1 금고(60칸) / 2 컨테이너(100칸). 칸 수가 티어를 따라간다.</summary>
        public int tier;

        public int[] slotTypes = Array.Empty<int>();
        public int[] slotCounts = Array.Empty<int>();
    }

    /// <summary>
    /// 2b 설치된 컨베이어 한 칸. 위에 실린 아이템과 진행도까지 남긴다 —
    /// 라인 하나에 수십 개가 흘러가는 중에 저장하면 그게 전부 사라지는 게 눈에 보인다.
    /// </summary>
    [Serializable]
    public class ConveyorSave
    {
        public int cellX, cellY, cellZ;

        /// <summary>ConveyorKind.</summary>
        public int kind;

        /// <summary>Facing. 아이템이 나가는 방향이다.</summary>
        public int facing;

        /// <summary>수직 전용. 올림이면 true.</summary>
        public bool liftUp;

        /// <summary>실려 있는 아이템 (ItemType). 없으면 0.</summary>
        public int itemType;

        /// <summary>칸 안에서의 진행도 0~1.</summary>
        public float progress;

        /// <summary>
        /// 2d-1 (버전 9). 정밀좌·정밀우가 갈라내는 광종(ItemType). 없으면 0 — 미지정(전부 직진).
        /// 다른 종류는 항상 0이다.
        /// </summary>
        public int filterItem;
    }

    /// <summary>
    /// 핫바. 칸 내용은 인벤 배열(칸 0~8)이 담으므로 여기는 **고른 칸** 하나뿐이다.
    /// </summary>
    [Serializable]
    public class HotbarSave
    {
        /// <summary>고른 칸 번호 (0~8). -1 이면 맨손(고른 칸 없음) — 형식은 그대로, 값만 하나 늘었다.</summary>
        public int selected;
    }

    public static class SaveFormat
    {
        /// <summary>
        /// 형식이 바뀔 때마다 올린다. 저장 대상이 추가되면 반드시 함께 올려야 한다.
        /// 지형 **생성 규칙**(지층·광석 덩어리 분포·밀도 규약)이 바뀌어도 올린다 — 델타는 그 규칙으로 만든 처음 상태와의 차이라서다.
        /// (손맛 조절로 값을 바꾸는 동안에는 올리지 않아도 terrainFingerprint 가 어긋남을 잡는다.)
        ///
        /// 19 — 차종별 운전석 시점(vehicleFirstPerson). 17·18은 3인칭으로 복원한다.
        /// 18 — 차종별 카메라 거리(vehicleCameraDistances). 17은 기본 카메라 거리로 복원한다.
        /// 17 — 차량과 내용물을 기존 금고에 넣지 못했을 때 보관하는 vehicleRecovery.
        /// 16 — 입구 확장 + 차량. SaveFile.entranceStage(광산 입구 확장 단계 1~3 — 파낸 모양은 terrainDelta 가 이미 싣는다, 단계 정수만 따로 저장한다).
        ///     SaveFile.vehicles(땅에 설치된 차량 — VehicleSave{kind, 발 위치, yaw, 인벤 평행 배열})를 같은 16 에 얹었다 (3단계). 인벤에 든 차량은 InventorySave 의 ItemType 61(ATV)~63 한 개다.
        ///     불러오기는 항상 월드의 차량을 전부 치운 뒤 파일의 차량을 놓고, 놓을 수 없으면(벽·바닥 없음·설치물·다른 차량) 차량 아이템과 내용물을 인벤으로 돌린다.
        ///     지형 생성 규칙·처음 상태 지문은 14·15 와 같다 — 확장은 생성 뒤의 일반 편집(델타)이다.
        ///     15 이하 파일은 읽지 않는다(파일 이름 save01-density.json 은 그대로라 v15 저장본은 거부되고 다음 저장이 덮어쓴다).
        /// 15 — B-2. **재질 변화분**이 세이브에 실린다 — SaveFile.materialDelta(처음 상태 재질과 다른 표본, 밀도 델타와 독립된 별도 구간)와
        ///     SaveFile.veinOverrides(치트 광맥 원점 표). 평탄화가 채운 바닥 재질과 F9 치트 광맥이 불러온 뒤에도 남는다. 밀도 델타 형식은 14 와 같다.
        ///     14 이하 파일은 읽지 않는다(파일 이름 save01-density.json 은 그대로라 B-1 의 v14 저장본은 거부되고 다음 저장이 덮어쓴다).
        /// 14 — B-1 밀도 지형(terrain-density). 지형 델타가 블록 종류(칸당 3바이트)에서 **밀도 표본 절대값**(표본당 4바이트)으로 바뀌었다 —
        ///     voxelDelta → terrainDelta, statChangedBlocks → statChangedSamples, terrainFingerprint 추가. 지형 생성이 1m 블록 해시에서
        ///     0.5m 밀도 표본 + 광석 덩어리로 바뀌었고 입구 트렌치가 생성의 일부(델타 밖)가 됐다. 13 이하 파일은 읽지 않는다.
        /// 13 — 2e-2 후속. 언로더(칸·내보내는 방향·지정 종류) 추가 — MachineSave.unloaders. 옛 파일은 이 배열이 없어 언로더 없이
        ///     읽히지만(우연히 맞는다), 형식이 바뀌었으니 버전을 올려 거부한다(12 이전 파일은 읽지 않는다).
        /// 12 — 2e-2. 저장고 상위 티어(금고 60칸·컨테이너 100칸) 추가. BoxSave 에 tier 필드가 늘었다 —
        ///     칸 배열(slotTypes/slotCounts)의 길이가 티어의 칸 수와 같다. 옛 파일은 이 필드가 없어 상자로
        ///     읽히지만(우연히 맞는다), 형식이 바뀌었으니 버전을 올려 거부한다.
        /// 11 — 2e-1. 광산 깊이 40 → 64 확장(WorldSettings.Depth). 세이브 파일의 필드 구조 자체는
        ///     안 늘었다(드릴·다이아몬드·에메랄드는 전부 기존 InventorySave/PickaxeSave.equipped 로 그냥
        ///     들어가는 ItemType/PickaxeTier 값일 뿐이다) — 그래도 버전을 올린다. 옛 파일의 복셀 델타는
        ///     "그때의 WorldSettings.Depth=40 기준 PristineBlockAt" 과의 차이인데, 지금 코드는 Depth=64
        ///     기준으로 그 기준선을 다시 계산한다. 0~39 구간 자체는 안 바뀌었으니(DepthPreservationTests)
        ///     우연히 위치가 맞아떨어질 수는 있지만, 그건 우연이지 보장이 아니다 — 세이브 형식은 "그 버전의
        ///     생성 규칙과 짝을 이루는 스냅샷" 이라는 원칙(SaveFormat 자체의 존재 이유)을 지키려면 다르게
        ///     생성된 세계 위의 델타는 다른 버전으로 취급해야 한다.
        /// 10 — 2d-2. 용광로(칸·투입 광석·녹은 금속량·잠긴 금속) / 주조기·조합기(칸·주괴·합금 버퍼) 추가.
        ///     붙은 용광로는 저장하지 않는다 — 매 프레임 인접 칸에서 다시 찾는다(FurnaceSave 주석 참고).
        /// 9 — 2d-1. 자동 판매기(칸·누적 판매 개수·누적 매출) 추가. ConveyorSave 에 정밀좌·정밀우의
        ///     지정 광종(filterItem) 필드 추가 — 다른 종류는 항상 0.
        /// 8 — 수레가 레일 전용 설치물이 됐다. MinecartSave 의 owned·pos·yaw → placed·cell (복원이 레일 조각에서 정렬한다).
        ///     인벤에 든 수레는 InventorySave 의 ItemType.Minecart(60) 한 개. 밀기 삭제.
        /// 7 — 2c. 레일(칸·종류·방향) / 레버(칸·방향) / 하역장·적재장(칸·방향·모드) 추가. 수레는 그대로 —
        ///     주행 중 저장하면 그 자리에서 멈춘 채 복원됐다(당시 규칙).
        /// 6 — 인벤 단일화. 인벤 18칸(핫바 0~8 포함)에 광석·곡괭이·설치물이 함께 든다.
        ///     MachineSave 의 미설치 재고 셋과 HotbarSave 의 kinds/valuesA/valuesB, PickaxeSave.owned 삭제.
        /// 5 — 2b-UI. 핫바 9칸 구성과 고른 칸 추가.
        /// 4 — 2b. 설치된 컨베이어(칸·종류·방향·실린 아이템)와 미설치 컨베이어 재고 추가.
        ///     상자 위치를 임의 좌표에서 **칸**으로 바꿨다 (컨베이어가 칸으로 판정하므로).
        /// 3 — 2a. 설치된 추출기 / 상자 / 미설치 재고 추가. 광맥은 결정론적이라 저장 안 함.
        /// 2 — 광산수레(위치 + 인벤 20칸 + 보유 여부) 추가.
        /// 1 — 첫 형식. 플레이어 / 경제 / 인벤 / 곡괭이 / 복셀 델타.
        /// </summary>
        public const int CurrentVersion = 19;
        public const int MinimumReadableVersion = 17;

        /// <summary>
        /// 슬롯은 하나면 충분하다 (SPEC 10장).
        ///
        /// 밀도 지형 세이브는 기존 블록 지형의 save01.json(v13)과 파일명이 다르다.
        /// master 병합 뒤에도 새 파일명을 사용해 기존 슬롯을 보존한다.
        /// </summary>
        public const string FileName = "save01-density.json";
    }
}
