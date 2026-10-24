export const meta = {
  name: 'b2-s1',
  description: 'B-2 S1: 파일이 겹치지 않는 4개 슬라이스(terrain-ops / save-vein / test-infra / aim-cell)를 worktree 에서 병렬 구현',
  phases: [{ title: 'Build', detail: '4개 에이전트, 각자 worktree + 이전 Unity 미러 재사용' }],
}

const SP = 'C:\\Users\\ggame\\AppData\\Local\\Temp\\claude\\C--Unity-ProjectMine\\8816822c-e354-4afd-bc73-373dcc353666\\scratchpad'
const OLDTMP = 'C:\\Users\\ggame\\AppData\\Local\\Temp'
const NEWTMP = 'C:\\Users\\ggame\\AppData\\Local\\Temp-Fresh-20261004'

const COMMON = `
너는 Unity 프로젝트 ProjectMine(C:\\Unity\\ProjectMine, 브랜치 terrain-density, Unity 6000.3.14f1)의 **B-2 구현 슬라이스 하나를 맡은 구현자**다. 한국어로 쓴다.
B-2 = B-1(밀도 기반 둥근 지형)에서 막아 둔 설치물 12종을 새 지형 위로 옮기고, 지지 판정을 한 곳에 모으고, 평탄화 도구와 굴착 보호를 만들고, 재질 변화분을 세이브하는 작업이다.

**먼저 읽어라(순서대로):** ${SP}\\b2-request.md(사용자 요청 전문), ${SP}\\b2-design.md(**확정 설계 — 조사 지도의 열린 질문에 대한 답이다. 이 문서와 어긋나게 만들지 마라**), C:\\Unity\\ProjectMine\\CLAUDE.md, 그리고 네 슬라이스에 해당하는 조사 지도(아래). 이미 커밋된 기반: Assets/Scripts/Voxel/PlacementGround.cs(지지 판정), Voxel/IProtectionSource.cs, Assets/Tests/EditMode/SupportRuleTests.cs — 읽고 이해해라.
조사 지도(줄 번호·분기 근거; 코드가 진실이다): ${SP}\\b2-map-{conveyor-machine,rail,extractor-vein,interactor-ui,save,tests}.md

**작업 규칙(필수):**
- 네 워크트리가 master/구커밋에서 만들어졌을 수 있다. 시작할 때 \`git merge --ff-only terrain-density\`(안 되면 \`git merge terrain-density\`)로 최신 terrain-density 에 올린 뒤 시작한다. 커밋은 이 워크트리 브랜치에. **push 금지, master 금지.** \`Assets/Settings/Mobile_RPAsset.asset\`·\`AGENTS.md\` 는 add 하지 마라. 새 .cs 의 .meta 는 Unity 미러가 만든 것을 복사해 같이 커밋. 커밋 메시지 끝에 \`Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>\`.
- **자기 소유 파일만 고친다**(아래 목록). 소유 밖 문제는 고치지 말고 보고에 적는다. DEVLOG.md·SPEC.md·CLAUDE.md 는 건드리지 마라(메인이 쓴다) — 붙일 문구는 보고에 적어라.
- 호환 층(VoxelWorld.GetBlock/SetBlock/CountSolid …)과 BlockMineInstalls 는 **지우지 마라**(마지막 정리 슬라이스의 일이다). 매 커밋이 컴파일되고 전체 테스트가 초록이어야 한다.
- 기존 코드의 주석 밀도·이름 관례를 따른다. 큰 텍스트를 셸 heredoc 으로 다루지 마라(Write/Edit 사용). 새 동작엔 테스트. 새 에셋·텍스처 금지.
- **테스트 실행:** \`.\\Tools\\run-tests-mirror.ps1 -Platform EditMode|PlayMode [-Filter "정규식"] -MirrorPath <미러> -LogDir <로그>\`. **네 전용 미러**: 아래에 지정한 이전 미러 경로를 \`-MirrorPath\` 로 그대로 써라(이미 임포트가 끝나 있어 첫 실행이 빠르다). 환경 TEMP 가 바뀌어 기본 경로는 새 폴더(${NEWTMP})다 — **-LogDir 도 반드시 지정**(예: ${NEWTMP}\\pm-logs-<이름>). 다른 Unity 가 동시에 돌므로 프레임 시간 단언은 튈 수 있다(재시도). 컴파일 에러/경고는 로그에서 \`error CS\`/\`warning CS\` grep, 결과 요약은 \`python Tools/extract-test-failures.py <results.xml>\`.
- 끝나면 **전체 EditMode + PlayMode 를 한 번 돌려** 숫자를 보고에 적어라(기준선: EditMode 194+SupportRuleTests / PlayMode 468 중 1 Ignore — 네 변경 때문에 새로 실패한 것이 없어야 한다).
- 보고 형식(JSON 스키마의 필드를 채운다): 한 일 파일 표 / 직접 확인한 수치(통과·실패 개수, error CS·warning CS, 핵심 로그 그대로) / 발견한 결함과 고친 것 / 못 한 것·판단이 필요한 것 / 커밋 SHA·브랜치 / SPEC·DEVLOG 에 붙일 문구.
`

const SCHEMA = {
  type: 'object',
  properties: {
    name: { type: 'string' },
    branch: { type: 'string' },
    commitSha: { type: 'string' },
    summary: { type: 'string', description: '무엇을 했는지 8줄 이내' },
    files: { type: 'array', items: { type: 'string' }, description: '변경·신규 파일' },
    testResults: { type: 'string', description: '전체 EditMode/PlayMode 통과·실패·무시 개수, error CS/warning CS 개수, 핵심 측정 로그' },
    defectsFixed: { type: 'array', items: { type: 'string' } },
    openIssues: { type: 'array', items: { type: 'string' }, description: '못 한 것·소유 밖에서 발견한 것·설계자 판단 필요' },
    docNotes: { type: 'string', description: 'SPEC/DEVLOG 에 붙일 문구' },
  },
  required: ['name', 'branch', 'commitSha', 'summary', 'files', 'testResults', 'openIssues'],
}

const SLICES = [
  {
    name: 'terrain-ops',
    mirror: `${OLDTMP}\\pm-mirror-mining`,
    maps: 'b2-map-interactor-ui.md(§굴착 보호·평탄화·OreCollector), b2-map-conveyor-machine.md(표본 집합 부분), b2-map-rail.md(Clear/FlatFloor 허용오차 부분)',
    task: `**슬라이스: terrain-ops — 평탄화 코어 + 굴착 보호 훅 + OreCollector.**
소유 파일: Assets/Scripts/Voxel/TerrainFlattener.cs(신규), Assets/Scripts/Voxel/OreCollector.cs(신규 — 네임스페이스는 PlayerMiner 가 쓰기 편한 곳), Assets/Scripts/Voxel/TerrainCarver.cs, Assets/Scripts/Player/PlayerMiner.cs, Assets/Scripts/Player/CarveIndicator.cs, EditMode 테스트 FlattenerTests·TerrainProtectionTests(신규) 와 기존 TerrainCarveTests·TerrainOreTests 의 필요한 수정, PlayMode TerrainMiningTests·CarveIndicatorTests 의 보호 관문 추가분.

할 일 (설계 문서 §3, §4):
1. **OreCollector**: PlayerMiner 의 oreAccum/PrepareOreLimits/CollectOre 로직을 공용 클래스로 분리한다. PlayerMiner 는 그것을 쓰도록 바꾼다 — **굴착 동작은 비트까지 그대로**여야 한다(TerrainMiningTests·MiningDropTests·DrillTests·경제 불변식 테스트가 수정 없이 통과). 평탄화가 같은 회계(1m³=1개, 종류별 잔여, 인벤 자리 상한)를 쓴다.
2. **TerrainFlattener**: 설계 §4 의 한 칸 평탄화를 구현한다 — 계획(Plan)과 적용(Apply) 분리, 같은 계획 함수를 고스트·안내·실행이 쓴다. 열마다 복수 규칙(B1<Iso→Full, B0<Iso→0.75, 이미 고체면 그대로, L0 = Full - d(B0), 위 FlattenClearHeight=2칸 전부 0, 채움 재질 = 그 표본 층 깊이의 모암 WorldSettings.BlockAtDepth; 밀도가 실제로 바뀌는 표본만 재질 검사), 원자성, 거부 사유 우선순위(설치물/보호 칸 → 경사로 컬럼(RailNetwork.IsSurfaceRampZone 가 있으면 사용) → 서 있는 자리(플레이어 캡슐 겹침, 컨텍스트로 받는다) → 맵 경계 → 못 다듬는 재질(광맥·BedrockBottom·티어 부족 암반) → 곡괭이 없음(깎을 게 있을 때만) → 인벤 가득(깎을 광석이 있고 자리가 모자라면 칸 전체 거부)). **즉시 적용**(SecondsPerWork 상수 기본 0 = 즉시; 0 이 아니면 작업량 W=Σ(부피×경도)/배율 초만큼 머물러야 적용 — 켜는 스위치만 만든다). 입력 컨텍스트(티어·곡괭이 유무·Inventory·IProtectionSource·플레이어 캡슐·OreCollector)는 구조체로 받는다. 결과: 변경 표본·재질별 깎인 부피·획득 광석·거부 사유(한국어 문구; MiningBlocker 문구 관례).
   정밀 검증: 평탄화 뒤 그 칸이 PlacementGround.Evaluate==Ok 이고(거친 바닥·구덩이·공중·광맥 위·광석 덩어리 포함 칸 등 다양한 시작 모양에서), 두 번 하면 두 번째는 변경 0(멱등), 질량 회계(깎인 부피·채운 부피)가 실제 밀도 변화와 일치, 광석 재질이 채움으로 부활하지 않음(공기였던 광석 표본을 채우면 재질이 모암으로 바뀜), 재질 바이트가 바뀐 곳이 세이브 재질 변화분 대상임을 테스트로 고정. 평탄화 비용(데이터+재메쉬 ms, 청크 경계 걸침)을 EditMode 로 실측해 로그로 남겨라.
3. **굴착 보호 훅**: TerrainCarver.Carve 에 선택 인자 \`IProtectionSource protection = null\`(기존 호출 무변경) — 구가 걸치는 칸 상자만 한 번 평가해 지역 마스크, 보호 표본은 깎지 않고 \`ProtectedSamples\` 로 센다, 장부(RemovedVolume 등)는 보호분 제외. PlayerMiner 에 \`IProtectionSource Protection { get; set; }\`, **조준점이 보호 칸이면 아무것도 안 깎고** 새 MiningBlocker.Protected(문구: "설치물이 있어 깎을 수 없다 — 철거 모드로 먼저 걷는다" 류) + CarveIndicator.ColorFor 의 case 추가(빨강; default 로 떨어지면 흰→노랑 거짓 안내). 조준점이 보호 밖이고 구만 걸치면 보호 밖만 깎는다. 가짜 IProtectionSource 로 EditMode/PlayMode 테스트(보호 표본 불변·나머지만 깎임·장부·티어/광석/인벤 가득과 조합·관문 문구·표시 색).
   (MachineYard 가 실제 구현체를 붙이는 것은 다음 슬라이스다 — 너는 인터페이스 소비자만.)
4. 새 파일의 .meta 커밋. 성능: 깎기 틱 비용이 보호 평가 때문에 눈에 띄게(>10%) 늘지 않는지 TerrainPerformanceTests 로 확인.`,
  },
  {
    name: 'save-vein',
    mirror: `${OLDTMP}\\pm-mirror-play`,
    maps: 'b2-map-save.md(전부), b2-map-extractor-vein.md(§광맥 재질·PlaceVein·원점 식별 부분)',
    task: `**슬라이스: save-vein — 재질 변화분 세이브(v15) + 광맥 원점 표 저장 + PlaceVein 재질 전용.**
소유 파일: Assets/Scripts/Save/VoxelDelta.cs, SaveData.cs, SaveSystem.cs, Assets/Scripts/Voxel/VoxelWorld.cs(PristineMaterial·광맥 표 저장 API·PlaceVein·Generate 의 표 초기화 — **호환 층(GetBlock/SetBlock/CountSolid)은 지우지 않는다**), Assets/Scripts/Voxel/TerrainGenerator.cs(StampVein 노출 정도), 테스트: EditMode SaveTests·VeinTests, PlayMode SaveRoundTripTests·TestVeinCheatTests(+ 필요하면 새 SaveMaterialTests). 버전 리터럴 14 를 쓰는 다른 테스트 파일(UnloaderTests·MachineTests·UnloaderSpecTests)은 test-infra 슬라이스가 SaveVersion.Expected 로 바꾼다 — 너는 건드리지 마라(그 때문에 네 브랜치의 그 테스트들이 버전 불일치로 실패하면, 보고에 어느 것이 그래서인지 적고 임시로 로컬에서만 통과를 확인하라. 병합 때 맞춘다).

할 일 (설계 문서 §6, §7):
1. **재질 델타**: VoxelWorld 에 PristineMaterial 스냅샷(Generate 에서 afterData 콜백 **전에**, 밀도 스냅샷과 같은 곳). VoxelDelta 에 재질 변화분 인코딩/디코딩 — 별도 구간(JSON 필드 materialDelta, GZip base64, 청크 순서, 레코드 [u16 청크 안 인덱스][byte 재질]), 밀도 형식·기존 EditMode 테스트 보존. Decode 는 밀도와 같은 사전 검증 흐름에서 전수 검사(재질 값 범위 ≤ BlockType 최대, 인덱스·청크 좌표·중복·남은 바이트) — 월드를 건드리기 전에 거부, 오류 접두 "지형 델타가 손상됐다" 유지. Apply 는 밀도와 재질을 같은 afterData 콜백에서 얹는다. 같은 상태는 항상 같은 바이트(결정론).
2. **버전 15**: SaveFormat.CurrentVersion 14 → 15. 구버전 거부는 기존 한 줄. 파일 이름 그대로. v14 거부 테스트 추가(SaveTests 의 버전 리터럴은 test-infra 가 일반화하므로 너는 "현재 버전이 15" 를 명시하는 테스트 하나만 새로 둔다).
3. **광맥 원점 표 저장**: VoxelWorld 가 치트 광맥 표(veinOverrides)를 읽고 복원하는 공개 API(예: IEnumerable<(Vector3Int origin, BlockType type)> VeinOverrides / RestoreVeinOverrides) — SaveFile 에 \`veinOverrides[]\` 필드로 명시 저장, Load 가 지형 복원 뒤 표를 되살린다(RebuildVeinOverrides 를 그 용도로 고친다 — 지금은 항상 0 을 돌려준다). Generate() 가 표를 지운다(두 번째 Generate 뒤 옛 원점이 남는 버그).
4. **PlaceVein 재질 전용(설계 §6)**: 3×3×3 에 TerrainGenerator.StampVein 규칙으로 광맥 재질을 칠하되 밀도는 기존이 Iso 미만이면 지층 규약값(FromSignedDistance(표본 y): 맨 윗층 0.75, 그 아래 1.0)으로만 올리고 Full 로 덮지 않는다(지표 3×3 이 +8cm 솟는 문제). 이미 광맥이 있거나 범위를 벗어나면 거부. 표에 등록. 현재 PlaceVein 이 SetBlock 으로 밀도도 바꾸는 점을 테스트로 고정해 새 동작과 비교하라.
5. **TestVeinCheatTests 의 [Ignore] 제거 → 통과**(저장→불러오기에서 치트 광맥·추출기가 함께 남는다; CollectPlaced/GetBlock 스캔·VeinOverrideCount 단언을 새 API 에 맞게). 이 테스트가 호환 층(SetBlock)을 쓰는 스테이징은 지금은 둬도 된다(호환 층이 살아 있다).
6. 복원 순서(지형 밀도+재질 → 광맥 표 → 인벤 → 설치물)·복원 직후 스윕 안전을 점검하고 SaveRoundTripTests 에 재질 왕복(평탄화 흉내 — 밀도와 재질을 직접 바꾼 월드)·재질만 바뀐 월드·손상/범위 밖 재질 값 거부·같은 상태 같은 바이트 테스트를 둔다. 세이브 크기 측정(재질 델타 레코드 수·압축 후 바이트, 안 판 세이브는 안 커진다)을 로그로.
7. 조사 지도 save §4~§8 의 위험(시드 다름+지문 불일치 분기, Generate 이후 예외 무롤백 등)은 **고치지 말고 보고**한다(요청 범위 밖) — 단 Q5 처럼 한 줄로 월드를 지키는 쉬운 방어가 있으면 판단해서 해라.`,
  },
  {
    name: 'test-infra',
    mirror: `${OLDTMP}\\pm-mirror-movement`,
    maps: 'b2-map-tests.md(전부 — 특히 §2 스테이징 패턴, §4 도우미 API 제안, §8 병렬 묶음)',
    task: `**슬라이스: test-infra — TestSupport 어셈블리 + CellStage/VeinStage/SaveVersion + AimRig/MiningRig/TerrainTestHelpers 위임.**
소유 파일: Assets/Tests/Support/*(신규 폴더·asmdef·.meta 전부), Assets/Tests/EditMode/ProjectMine.EditTests.asmdef·Assets/Tests/PlayMode/ProjectMine.PlayTests.asmdef(참조 추가), Assets/Tests/PlayMode/AimRig.cs·MiningRig.cs, Assets/Tests/EditMode/TerrainTestHelpers.cs, 새 EditMode CellStageTests, 그리고 **세이브 버전 리터럴**을 쓰는 테스트(EditMode SaveTests·UnloaderSpecTests, PlayMode MachineTests·UnloaderTests·StorageTierTests 등 grep 으로 찾아라)의 해당 줄만.

할 일 (설계 문서 §8~§9, 지도 tests §4):
1. 셋째 asmdef \`ProjectMine.TestSupport\`(Assets/Tests/Support/): references ["ProjectMine"], overrideReferences/defineConstraints ["UNITY_INCLUDE_TESTS"]/autoReferenced false/includePlatforms [] 등을 기존 두 테스트 asmdef 와 같은 조합으로, **NUnit 을 쓰지 않는 순수 도우미만**. 두 테스트 asmdef 의 references 에 추가. asmdef·폴더·cs 마다 .meta 를 같이 커밋. 미러 첫 컴파일로 제약이 에디터·플레이 양쪽에서 만족되는지 실측.
2. **CellStage**(정수 칸 Vector3Int 만 받는다 — SamplesPerMeter 상수 사용, 리터럴 2 금지; 호출 뒤 world.MarkDirtyRange 까지, FlushDirtyChunks 는 호출자): ClearCell/ClearColumn(c,height=2)/FillCell/ClearBox/FillBox/FillMaterial/Room/FlatFloor/StairUp/SurfaceFill + 읽기 TypeOf/IsSolid/CellMass(옛 GetBlock 의미 그대로: 칸 표본 8개 평균밀도 ≥ 0.5 면 고체, 재질 다수결·동률이면 광석/광맥 우선) + 비평탄 변형 Notch/Bump/Slope/HalfFill + 독립 오라클 FloorHeights(PlacementGround 를 쓰지 않고 DensityField.Sample 삼선형 보간으로 열마다 높이). Room/FlatFloor 는 옛 "칸 비우기 + 바닥 정수 평면 고체" 를 1:1 대체한다(지도 tests §4-3). 지표층(y=-1 칸)에 FillCell 을 쓰면 +8cm 솟는 함정은 SurfaceFill 로 피하고 주석으로 못 박아라.
3. **VeinStage**(Find/PrepareExtractorCell/Plant/AimAtVein; deep-first/shallow-first·naturalOnly·minDepth·margin 차이 보존 — 7개 복사본의 정확한 차이를 코드를 읽고 옮겨라; 스캔은 262k 칸 GetBlock 이 아니라 VeinDistribution 셀 격자 또는 Field.Material 직접). Plant(가짜 광맥)는 production PlaceVein 을 감싸면 되는데 그것은 save-vein 슬라이스가 재질 전용으로 바꾼다 — 지금은 현재 PlaceVein 을 감싸는 얇은 호출로 두고 주석에 "save-vein 병합 뒤 재질 전용" 이라 적어라.
4. **SaveVersion.Expected**: production 의 SaveFormat.CurrentVersion 을 읽는 동적 상수(고정 리터럴이 아님 — 병합 순서에 안 흔들린다). 모든 버전 리터럴(14) 대신 쓰고, 구버전 거부 루프를 1..Current-1 로 일반화(UnloaderTests 거부 목록 포함).
5. AimRig·MiningRig·TerrainTestHelpers 를 새 도우미 위임으로 바꾼다(공개 API 동일 — 소비하는 ~200곳이 안 깨진다). **호환 층을 쓰는 다른 테스트 파일은 이번 슬라이스에서 치환하지 않는다**(각 도메인 슬라이스가 한다).
6. **CellStageTests(EditMode)**: 호환 층이 살아 있는 지금만 가능한 동등성 증명 — 같은 월드 두 개(같은 시드)에서 옛 world.SetBlock(c, Air/재질) 과 새 CellStage 가 **표본 결과를 정수로 같게** 만드는지(밀도·재질 전 표본 비교), TypeOf == 옛 GetBlock, ClearCell 뒤 SurfaceY/벽 x 가 정수 ±0.01, FloorHeights 오라클이 PlacementGround 와 일치(Room/FlatFloor 결과는 Ok, Notch/Bump/Slope/HalfFill 결과는 기대 Verdict), 비평탄 변형의 어긋난 높이 값.
7. 전체 EditMode+PlayMode 가 초록(기존 테스트 수 불변 + 새 테스트).`,
  },
  {
    name: 'aim-cell',
    mirror: `${OLDTMP}\\pm-mirror-legacy`,
    maps: 'b2-map-interactor-ui.md(§조준 칸 AimCell/TryGetAimCell/레거시 Block·BlockNormal), b2-map-tests.md(P5 AimRig 조준, R5 y 경계)',
    task: `**슬라이스: aim-cell — AimCell.FromHit 순수 함수 + 레거시 오라클 동등성 테스트.**
소유 파일: Assets/Scripts/Voxel/AimCell.cs(신규, + .meta), Assets/Tests/PlayMode/AimCellEquivalenceTests.cs(신규), Assets/Tests/EditMode/AimCellTests.cs(신규 — 순수 함수 단위 테스트). **AimRig·SurfaceInteractor·PlayerMiner·VoxelRaycast 는 읽기만 한다(고치지 마라).**

할 일 (설계 문서 §5):
1. \`AimCell.FromHit(Vector3 point, Vector3 normal)\` → Vector3Int 칸. 규칙: 바닥 쪽(n.y ≥ 0.5): (floor(p.x+n.x·0.25), floor(p.y+0.5), floor(p.z+n.z·0.25)); 옆면(|n.y| < 0.5): 수평 floor(p+n·0.25)·수직 floor(p.y); 천장 쪽(n.y ≤ -0.5): floor(p+n·0.25). **이 초안이 옛 hit.Block+hit.BlockNormal 과 어긋나는 조준이 있으면 옛 쪽이 정답이다 — 규칙을 고쳐라**(옛 공식은 VoxelRaycast 의 Block/BlockNormal 산출, PlayerMiner.cs 의 PlacementCell/TargetBlock 을 읽고 정확히 파악). 경계(정수 평면에 맞은 조준, 정수+0.25 부근)가 반올림 잡음에 안 흔들려야 한다. 순수 정적 함수(Unity 월드 불필요)라 EditMode 단위 테스트: 정수 평면 ±1e-3 잡음·벽 면·천장·모서리·경사(법선 45°)에서 안정.
2. **레거시 오라클 동등성(핵심):** AimRig 의 조준 헬퍼들(Stand/AimAtFloor/LookAtFloor/AimAtWall/Corridor/광맥 조준 등 — AimRig.cs 와 AimPlacementTests·ConveyorPlacementTests·HotbarTests 가 쓰는 모든 모양)을 훑으며 진짜 PlayerMiner 가 낸 \`hit\`(VoxelRaycast 결과 Point/Normal)로 \`AimCell.FromHit(hit.Point, hit.Normal)\` 이 옛 \`hit.Block + hit.BlockNormal\`(= PlayerMiner.PlacementCell)과 **모든 조준에서 같은 칸**임을 PlayMode 테스트로 단언(수백 조준: 칸 y 경계·벽 앞·바닥 위·광산 윗면 y=0·입구 착지면·울퉁불퉁한 구 모양 바닥(깎은 구멍) 포함 — 둥근 바닥에서는 옛 공식이 옆 칸을 고를 수 있으니 그 경우를 따로 세어 로그로 남기고 어느 쪽이 맞는지 판단해 보고). 옛 필드를 지우기 전에 이 오라클로 y 경계 off-by-one 을 못 박는 것이 목적이다.
3. 지상 평면 칸·입구 경사로 표면 칸 후보 선택(SurfaceInteractor.TryGetAimCell 의 지상·경사로 분기)은 지형 밀도와 무관하므로 이 함수의 대상이 아니다 — 읽고 어떻게 공존할지 보고에 적어라(다음 슬라이스가 채택한다).`,
  },
]

phase('Build')
const results = await parallel(SLICES.map(s => () =>
  agent(COMMON + `\n**네 이름: ${s.name}**\n**네 전용 Unity 미러(-MirrorPath):** ${s.mirror}\n**읽을 지도:** ${s.maps}\n\n` + s.task,
    { label: `s1:${s.name}`, phase: 'Build', isolation: 'worktree', schema: SCHEMA })
))
return results.filter(Boolean)
