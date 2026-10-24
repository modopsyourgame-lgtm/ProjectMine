export const meta = {
  name: 'b2-s4-review',
  description: 'B-2 적대적 검토 7축 → 발견마다 독립 검증 2표 (읽기 전용, Unity 실행 안 함)',
  phases: [{ title: 'Review', detail: '7개 축이 코드·테스트·SPEC 을 읽고 결함 후보를 찾는다' },
           { title: 'Verify', detail: '후보마다 반박 시도 2명 (코드 추적 / 반례 시나리오)' }],
}

const SCRATCH = 'C:\\Users\\ggame\\AppData\\Local\\Temp\\claude\\C--Unity-ProjectMine\\8816822c-e354-4afd-bc73-373dcc353666\\scratchpad'

const CTX = `
너는 ProjectMine(Unity 6000.3, C:\\Unity\\ProjectMine, 브랜치 terrain-density) 의 B-2 작업을 적대적으로 검토하는 리뷰어다. 한국어로 답하라.
CLAUDE.md 는 이미 주입돼 있다. 이 작업은 "읽기 전용 검토" 다 — 어떤 파일도 수정·생성하지 말고(Write/Edit 금지), Unity·테스트를 실행하지 말고(배치 모드 금지, 다른 Unity 가 돌고 있다), git 은 읽기 명령(log/diff/show)만 쓴다. 근거는 코드를 직접 읽어 얻는다.

## B-2 가 무엇이었나
사용자 지시 원문 요약: ${SCRATCH}\\b2-request.md (반드시 먼저 읽어라 — 요구사항 전체). 확정 설계: ${SCRATCH}\\b2-design.md. 슬라이스 보고서(각 슬라이스가 한 일·열어 둔 문제): ${SCRATCH}\\s2-results.txt (S2·S3 4+1개) 와 C:\\Users\\ggame\\AppData\\Local\\TEMP-F~1\\claude\\C--Unity-ProjectMine\\8816822c-e354-4afd-bc73-373dcc353666\\scratchpad\\s1-results.txt (S1 3개).
요약: 밀도 지형(B-1) 위로 설치물 12종을 옮기고(1m 격자 유지, "그 칸 바닥이 평평하고 단단해야" 설치), 평탄화 도구를 만들고, 굴착이 설치물 칸·바로 아래 지지 칸을 못 깎게(굴착 보호) 하고, 광맥↔추출기를 새 지형에 맞추고, 레일(45° 경사·입구 경사로 표면 추종)을 옮기고, 세이브를 v15(설치물+밀도+재질)로 올렸다. B-1 의 임시 호환 층(VoxelWorld 1m 칸 읽기/쓰기)과 SurfaceInteractor.BlockMineInstalls 는 제거됐다.
B-2 변경 범위: \`git diff e6afa27..HEAD\` (B-1 끝 = e6afa27). 핵심 파일: Assets/Scripts/Voxel/{PlacementGround,TerrainFlattener,IProtectionSource,AimCell,TerrainCarver,OreCollector,VoxelWorld,DensityField,TerrainGenerator}.cs, Assets/Scripts/World/{ConveyorNetwork,MachineYard,RailNetwork,Extractor,PlacementGhost,Hotbar}.cs, Assets/Scripts/Player/{SurfaceInteractor,PlayerMiner}.cs, Assets/Scripts/Save/{SaveSystem,SaveData,VoxelDelta}.cs, Assets/Scripts/Economy/ShopCatalog.cs, Assets/Scripts/Game/{DebugCheats,GameBootstrap,PauseMenuController}.cs, Assets/Scripts/Editor/MineValidation.cs, 테스트 Assets/Tests/{EditMode,PlayMode,Support}.
SPEC.md 는 지금 리드가 20장·10장·2장 등을 다시 쓰는 중이다 — 20장의 낡은 서술(B-1 기준)은 지적하지 마라. 11~19장의 설치물 서술이 코드와 모순되는 것은 지적해도 된다.

## 규칙
- 결함 후보만 보고한다. 스타일 지적·취향·"이렇게 하면 더 좋다" 는 금지. 각 후보는 (a) 정확한 파일:줄 (b) 무엇이 틀렸나 (c) 구체적 입력/상태 → 잘못된 결과의 시나리오 (d) 근거(읽은 코드) 를 갖춘다.
- 이미 알려진 사실로 보고서에 적힌 것(예: 즉시 평탄화가 광석 속도 우회, 보호는 칸+아래 지지 칸만 지킴, 경사 레일 Q 홀드 보간 한 칸씩, SecondsPerWork 미연결, 평 레일 램프 구역 비표면 칸의 Uneven 안내)은 새 발견이 아니다. 단 그 사실이 실제로는 더 나쁘다는 증거가 있으면 보고하라.
- 확신이 낮으면 severity 를 low 로 두고 evidence 에 어디까지 확인했는지 적어라. 지어내지 마라 — 코드에서 못 찾았으면 "확인 못 함" 이라고 써라.
- 후보는 최대 12개, 중요한 순서. 없으면 빈 배열이 정답이다.
`

const FINDINGS = {
  type: 'object',
  properties: {
    summary: { type: 'string', description: '이 축에서 무엇을 어디까지 확인했는지 (확인한 것 / 못 한 것)' },
    findings: {
      type: 'array',
      items: {
        type: 'object',
        properties: {
          id: { type: 'string' },
          severity: { type: 'string', enum: ['high', 'medium', 'low'] },
          title: { type: 'string' },
          file: { type: 'string' },
          line: { type: 'number' },
          claim: { type: 'string', description: '무엇이 틀렸나' },
          scenario: { type: 'string', description: '구체적 입력/상태 → 잘못된 결과' },
          evidence: { type: 'string', description: '읽은 코드·테스트 근거' },
          fixHint: { type: 'string' },
        },
        required: ['id', 'severity', 'title', 'file', 'claim', 'scenario', 'evidence'],
      },
    },
  },
  required: ['summary', 'findings'],
}

const VERDICT = {
  type: 'object',
  properties: {
    real: { type: 'boolean', description: '결함이 실제로 있다(반박 실패)면 true' },
    severity: { type: 'string', enum: ['high', 'medium', 'low', 'none'] },
    reason: { type: 'string', description: '코드에서 직접 확인한 근거. 반박했다면 왜 틀렸는지' },
    fixHint: { type: 'string' },
  },
  required: ['real', 'severity', 'reason'],
}

const DIMS = [
  {
    key: 'requirements',
    prompt: CTX + `
## 네 축: 요구사항 추적
b2-request.md 의 모든 요구(번호별 하위 항목까지)를 한 줄씩 뽑아, 각각 (1) 구현 코드 위치 (2) 그것을 지키는 테스트 이름 (3) SPEC 반영 여부를 찾아라. 구현이 없거나 부분만 있거나, 테스트가 그 요구를 실제로 단언하지 않는 것(이름만 그럴듯한 테스트)을 결함 후보로 보고하라.
특히: "하지 말 것"(차량 B-3, 가격·밸런스 재조정, 새 에셋, master 병합) 위반 여부 — git diff e6afa27..HEAD 로 확인(가격표 변경은 평탄화 도구 신규 가격뿐이어야 한다; 새 .png/.mat/.prefab/.shader/.fbx 파일이 없어야 한다; git log master 는 4c77ba0 그대로).
"B-1 이 삭제·변경·제외한 테스트 중 B-2 로 미룬 것을 복원" 요구: DEVLOG.md 의 B-1 항목 4절 "실패·제외·삭제된 테스트" 목록을 현재 테스트와 대조하라(복원됐나, 아니면 이유 있게 대체됐나).
"검증 요청 목록"의 각 항목(평탄화로 설치 가능 / 광석 획득 / 암반·광맥·맨 아래 거부 / 연속 평탄화 계단 / 거친 바닥 거부→평탄화→설치 / 12종 광산 안 설치·동작 / 굴착이 설치물·지지를 안 깎음 / 광맥 추출기 + 광맥당 1대 / 45° 경사 레일·입구 경사로 레일 주행 / 깊이 35→지상 운송 통합 / 추출기→컨베이어→용광로→조합기→판매기 통합 / 세이브 왕복·구버전 거부 / 연속 평탄화·굴착 프레임 시간) 마다 그것을 실제로 단언하는 테스트가 있는지 표로 확인하라.`,
  },
  {
    key: 'support-protection',
    prompt: CTX + `
## 네 축: 지지 판정 · 굴착 보호 · 지지 소실 스윕의 일관성
PlacementGround.cs, ConveyorNetwork.CheckSupport/StillSupported/IsCellFree, MachineYard(CheckFloorChain·CanInstall*·IsCellProtected·HasInstallAt), RailNetwork(CheckFloor·IsRampExit·SweepOk 사용), Extractor 판정, TerrainCarver 의 protection 인자, PlayerMiner.Protected 순서, TerrainFlattener 의 Protected 판정을 읽고 다음을 따져라:
1. 불변식 "설치 통과 ⊂ 스윕 유지" 가 12종 전부에서 정말 성립하나(특히 벨트 위 벨트/수직 스택, 벨트 위 상자·판매기·용광로, 경사 레일, 지상 평지·웅덩이 경계, 광산 윗면 y=0, 맵 가장자리 x/z=0·63, 입구 경사로 구역).
2. 굴착 보호 표본 집합(OwnedSamples = 칸 + 바로 아래 칸의 16표본)이 설치물 종류마다 실제 점유 칸과 같은가 — 설치물이 칸을 둘 이상 차지하는 것(고정형·대형 추출기 몸통, 수레, 컨테이너? 언로더 방향, 하역장/적재장), 레버, 판매기, 리프트(벨트 스택)에서 보호가 새는 칸이 있나. 보호되는 칸 때문에 플레이어가 영영 못 지우거나 갇히는 경우(철거 모드로 항상 풀리는지).
3. 구가 보호 칸에 걸칠 때 "보호 표본만 남기고 나머지는 깎는다" 규칙이 TerrainCarver 에서 정말 지켜지나: 광석 회계(OreCollector)·작업량 이월·진행률(CarveResult)이 보호된 표본을 세지 않나, 조준점이 보호 칸일 때 아무것도 안 깎고 사유를 띄우는 순서(티어/곡괭이/인벤 검사보다 먼저인가), 보호 때문에 영원히 끝나지 않는 구(진행률 1 에 못 닿아 새 점을 못 잡는 교착)가 생기나.
4. 스윕이 인벤 가득이면 제자리 보류하고 총량이 보존되나, 스윕과 세이브 복원 직후의 상호작용.
5. 평탄화가 설치물 칸(c, c+1, 그 아래 지지 칸 B0/B1 에 해당하는 표본)을 건드리는 모든 경우에 Protected 로 거부하나 — 이웃 칸의 설치물에는 안 닿는 것을 표본 인덱스 수준에서 증명하라(평탄화가 쓰는 표본 집합 vs 이웃 칸이 소유한 표본 집합).
6. 서로 다른 곳에 복사된 판정(예: HasInstallAt 과 실제 점유 사전, 스윕과 설치)이 갈라질 수 있는 지점.`,
  },
  {
    key: 'flatten',
    prompt: CTX + `
## 네 축: 평탄화 정확성
TerrainFlattener.cs(Plan/Apply/TryFlatten/BuildChanges/CanClearHeadroom), OreCollector.cs, 호출부(SurfaceInteractor 의 UseFlattener/HandleContinuousFlatten)를 읽고:
1. 광석 회계: 칸을 비울 때 얻는 광석 부피가 실제 지운 광석 재질 부피와 정확히 같은가(이중 계산·누락 없음), 채움이 광석 재질을 다시 만들어 복제하는 경로가 없나(채움 재질 = 호스트 지층 재질), 인벤 가득 시 광석 칸 거부가 원자적인가(일부만 적용 금지), 여러 광석 종류가 섞인 칸에서 "자리 부족" 판정(Fits)이 맞나.
2. 원자성·부분 적용: Plan 이 허용했는데 Apply 중에 실패하거나 세이브/치트로 상태가 바뀌는 경우, 같은 프레임에 Plan→Apply 사이 월드가 변하는 경우(굴착 틱과 겹침).
3. 표본 범위: 칸이 맵 가장자리(x/z 0·63)·광산 윗면(y=0)·지표층(y=-1)·맨 아래 바닥(y=-64..)에 걸릴 때 인덱스 범위 초과, 이웃 칸 표본 침범(칸 밖 표본을 쓰는가), 청크 경계 걸침에서 더티 청크 표시가 이웃 청크까지 가나(메쉬 균열·콜라이더 미갱신 위험).
4. 거부 사유 9종이 모든 거부 경로에서 정확히 나오는지, 특히 "설치 거부 문구가 '평탄화 도구로 다듬을 수 있다' 라고 안내하는데 평탄화가 거부하는 경우" 를 찾아라: PlacementGround.UnevenReason 이 나오는 모든 상황(광맥 위 껍질, 입구 경사로 구역, 서 있는 자리, 설치물 칸, 인벤 가득 광석 칸, 티어 부족, 맵 아래 바닥, 이웃 설치물과 겹침 …) 대 TerrainFlattener 가 거부하는 경우의 교집합. 이런 "거짓 안내" 가 남아 있으면 구체적 입력으로 보고하라.
5. 플레이어가 서 있는 자리 판정(발/머리 캡슐과 칸 상자의 겹침), 수레·적재 중인 것, 고스트 상태와 실제 Apply 결과 불일치.
6. 평탄화가 만든 지형이 실제로 PlacementGround.Evaluate==Ok 를 보장하나: 모든 B0/B1/L0 조합과 부분 밀도 입력(기존 곡괭이 흔적), 지표층 칸, 칸 아래가 다른 광석/광맥 재질일 때 (CountSupportMaterial 와 추출기), 채움 재질이 Air 인 경우.
7. 재질 델타가 세이브에 실리는 형태: 채움이 쓴 재질 표본 전부가 PristineMaterial 과 비교돼 실리나, 비움(밀도 0)이 재질을 건드리지 않는 계약 (a)(b)(c) 가 지켜지나.`,
  },
  {
    key: 'save',
    prompt: CTX + `
## 네 축: 세이브 v15 왕복과 복원 경로
SaveSystem.cs, VoxelDelta.cs, SaveData.cs, VoxelWorld.cs(PristineMaterial·Generate·RebuildVeinOverrides·PlaceVein), PauseMenuController, MachineYard.Restore*, Hotbar.Restore, 인벤토리 저장을 읽고:
1. 저장→불러오기에서 빠지거나 어긋나는 상태: 평탄화 도구 아이템(ItemType.Flattener=14) 직렬화·핫바 선택 복원·인벤 슬롯 저장 형식에서 enum 값 14 가 구버전/신버전에서 안전한가, 평탄화로 채운/비운 지형(밀도+재질), 치트 광맥 원점 표, 설치물 전 종류(복원은 판정을 안 거치고 스윕이 유일한 판정이라는 불변식), 점유 중인 추출기/광맥 1대 규칙의 복원, 굴착 보호 상태(색인이 없으니 복원 후 즉시 유효).
2. 사전 검증 → 월드를 건드리지 않고 거부: 손상된 materialDelta(범위 밖 재질, 중복·역순 인덱스, 잘린 GZip, 남은 바이트), veinOverrides 의 비정상 항목, 시드 다른 파일의 지문 사전 대조(임시 필드 생성) 경로의 부작용과 예외 안전성. 거부 뒤 월드·인벤·설치물이 정말 그대로인가(Generate 이후 예외 시 롤백 없음은 알려진 한계 — 그 범위 밖 새 경로가 있나).
3. 버전 처리: 14 이하·미래 버전 거부, version 키 누락 JSON, 같은 파일 이름 save01-density.json 에 v14 가 있을 때 자동 덮어쓰기 흐름(불러오기 실패가 게임 시작을 막거나 의도치 않게 새 저장을 덮어쓰는가).
4. PristineMaterial 스냅샷 시점(afterData 앞)과 Generate 를 두 번 이상 부르는 경로(새 게임, 불러오기, 테스트)에서 스냅샷이 오염되는 경우, 재질 구간 인덱스 u16 이 청크 안 인덱스 4096(16³) 범위를 못 넘는지, 청크 순서 결정성.
5. 저장 크기·시간 폭주 가능성: 평탄화를 수천 번 한 월드의 재질/밀도 델타 크기, 인코딩 시간(프레임 히치), 메인 스레드에서의 동기 저장.
6. 불러온 직후 첫 스윕에서 설치물이 회수되는 경로(복원된 지형과 설치물 저장 시점의 지형이 어긋나는 모든 경우: 평탄화 모양 바닥, 부분 밀도, 입구 경사로, 광산 윗면).`,
  },
  {
    key: 'ux-input',
    prompt: CTX + `
## 네 축: 입력·고스트·안내·상점·핫바 (사용자가 직접 만지는 층)
SurfaceInteractor.cs(TryGetAim, TryGetPlan, UseFlattener, HandleContinuousFlatten, CollectBetweenFlatten, 45° 히스테리시스, 안내 문구), PlacementGhost.ShowFlatten, Hotbar.cs, ItemType.cs, ShopCatalog/Shop/ShopView, HotbarView, DebugCheats(F8/F9), PlayerMiner.MiningBlockerText 를 읽고:
1. 고스트와 Q 결과의 불일치(고스트 초록인데 거부되거나 반대), 안내 문구가 실제 동작과 다른 경우(거짓 안내): 거부 사유 문구 전부를 모아 각 문구가 나오는 조건에서 안내대로 하면 정말 해결되는지.
2. Q 홀드: 프레임당 상한, 대기열 32칸 폐기, 정지 카메라 문턱, 보간 조건(|dy|>n 이면 건너뜀)에서 의도치 않은 대량 평탄화(실수로 넓은 면적을 밀어 버리는)·무한 루프·GC·프레임 히치가 날 수 있나. 홀드를 놓았을 때 대기열이 남아 계속 적용되나.
3. 평탄화 도구 아이템 처리: 소모 안 함 규칙이 모든 경로(Hotbar.Consume/Select/Deselect, 철거 모드, 인벤 정렬, 판매, 드롭, 인벤 가득)에서 지켜지나, 도구를 팔고도 핫바에 남는 등의 상태 불일치, 상점 중복 구매, 가격/판매가, 구매 후 핫바 자동 배치, ShopView 높이(RowHeight 27) 변경이 다른 UI 를 깨는 곳, ItemType 숫자값 변경이 직렬화·테이블 배열 길이에 미치는 영향(switch 누락, 배열 인덱스, ItemType.Count 류).
4. 모드 간섭: 철거 모드(X)·굴착·설치물 선택·모달 UI(TAB/E 창)가 열려 있을 때 평탄화 입력이 새거나 막히는 경우, 도구 선택 상태에서 곡괭이 굴착 시작 시 선택 해제 동작, F8 치트가 이미 가진 상태.
5. AimCell 채택이 지상 평면/입구 경사로 후보 경쟁에서 바뀐 행동, 고스트가 칸 중심에 안 뜨는 경우.
6. 시작 로그·조작 안내 문구가 실제 키 바인딩과 맞는지.`,
  },
  {
    key: 'leftovers-tests',
    prompt: CTX + `
## 네 축: 잔재와 테스트 품질
1. 코드 검색: Assets 전체에서 호환 층·B-1 임시 흔적이 남았는지 — GetBlock/SetBlock/CountSolid( )/BlockMineInstalls/MineBlockedReason/B1TestSetup/LegacyStaging/MineInstallGate/VoxelEdit/WorldDiagnostics/PlacementCell/TargetBlock/BlockNormal, "B-2 에서" "B-1 주의" "임시 호환" 같은 낡은 주석·로그·문구(소스와 테스트, 에디터 스크립트 MineValidation 포함). 코드가 아니라 주석이 낡아 사실과 다르게 말하는 것도 결함이다.
2. 죽은 코드: B-2 에서 호출처가 없어진 public/internal 멤버(TerrainFlattener.SecondsPerWork 처럼 일부러 남긴 것은 제외), 쓰이지 않는 using/필드, 호출처 없는 테스트 도우미.
3. 테스트 품질(PlayMode/EditMode 신규·수정분 전부 대상, git diff e6afa27..HEAD --stat -- Assets/Tests): (a) 단언이 없거나 항상 참인 테스트, (b) 이름이 주장하는 것과 실제 단언이 다른 테스트, (c) B-1 때보다 단언을 약화한 변경(허용치 확대·Assert.GreaterOrEqual 로 완화·루프 범위 축소), (d) [Ignore]/Assume 로 조용히 건너뛰는 것, (e) 시간·성능 단언의 취약한 상수, (f) 삭제된 테스트(git diff --diff-filter=D) 각각이 정당한가 — CellStageLegacyEquivalenceTests 의 삭제는 정당한 것으로 이미 판단했으니 제외, (g) 테스트가 production 코드의 같은 함수를 오라클로 써서 항등식이 된 경우(독립 오라클이 아닌 자기 검증).
4. .meta 파일: 새로 만든 .cs/.asmdef/폴더에 .meta 가 있는지, 삭제된 파일의 .meta 가 남지 않았는지, asmdef 참조(ProjectMine.TestSupport 가 EditMode/PlayMode asmdef 에 들어갔는지, Editor asmdef 의 참조), 중복 GUID.
5. CLAUDE.md / SPEC.md(11~19장, 10장 제외한 비-20장)가 코드와 모순되는 서술(예: CLAUDE.md 가 아직 B1TestSetup 을 설명 — 이건 리드가 지금 고치는 중이므로 제외하고, 그 밖의 모순만).`,
  },
  {
    key: 'scenarios',
    prompt: CTX + `
## 네 축: 플레이어 시나리오 / 악용 / 갇힘 (코드를 읽어 머릿속으로 시뮬레이션)
다음 시나리오를 코드로 추적해 이상 동작을 찾아라. 각 시나리오는 구체적 순서로 쓰고, 결과가 이상하면 후보로 보고하라.
- 평탄화 → 같은 칸 위에 컨베이어 → 이웃 칸을 평탄화(칸 경계의 표본 공유/인접 표본이 이웃 보호 칸의 표본을 건드리는가) → 스윕이 컨베이어를 회수하나.
- 컨베이어 라인 옆 벽을 곡괭이로 팔 때(보호는 칸+아래 칸만) 라인이 공중에 뜨거나 지지 소실 회수가 연쇄(한 칸 회수 → 이웃 벨트가 "바로 아래가 벨트" 예외를 잃음)되는지. 벨트 스택(수직)에서 맨 아래 칸이 사라지면 위 칸들이 한 번에 회수되나, 인벤 가득이면 보류인지 일부만 회수인지.
- 광석 칸을 평탄화 → 채움 재질이 지층 재질 → 다시 파서 광석이 되살아나는 경로가 없나(깊이별 BlockAtDepth 가 광석 재질을 돌려주는 경우, 특히 광석이 지층 안에 박힌 곳에서 채움 호스트 선택).
- 평탄화로 갱도 바닥을 올리거나 천장을 비워서 플레이어 캡슐이 끼거나 맵 밖으로 나가는 경우, 입구 경사로 근처·맵 가장자리(x=0, x=63, z=0, z=63)·맨 위 y=0·맨 아래 바닥에서의 평탄화 후 이동.
- 수레가 달리는 레일 위/옆 칸을 평탄화·굴착, 적재 중인 하역장 칸, 저장고 위에서 서 있는 플레이어를 평탄화.
- 저장 → 불러오기 사이클을 반복할 때 평탄화로 바뀐 재질이 누적/복제되는지(PristineMaterial 이 불러오기마다 바뀌지 않는지).
- 인벤토리 가득 + 평탄화 도구/설치물 회수(스윕 보류) + 상점 판매의 총량 보존. 평탄화 도구를 파는 순간 핫바 선택이 어떻게 되나.
- 추출기: 같은 광맥에 두 번째 설치(Q 연타, 두 대 동시 설치 가능 경로 — 고정형/대형), 광맥 위 껍질 상태에서 철거 후 재설치, F9 치트 광맥 위 추출기를 저장/복원 후 철거해 다시 설치.
- 경제 악용: 설치물을 놓고 → 지지 소실 회수(전액 환급?) → 재설치 반복으로 아이템 복제, 평탄화 도구 구매/판매 반복(350/500) 차익, 판매 가능 아이템 목록에 새 항목이 끼어 기존 가격표/판매 루프가 깨지는 경우.`,
  },
]

phase('Review')
const results = await pipeline(
  DIMS,
  d => agent(d.prompt, { label: `review:${d.key}`, phase: 'Review', schema: FINDINGS }),
  (rev, d) => {
    if (!rev || !rev.findings || rev.findings.length === 0) return Promise.resolve({ dim: d.key, summary: rev ? rev.summary : '(에이전트 실패)', findings: [] })
    return parallel(rev.findings.map(f => () => {
      const brief = `[후보 ${d.key}/${f.id}] (${f.severity}) ${f.title}\n파일: ${f.file}:${f.line || '?'}\n주장: ${f.claim}\n시나리오: ${f.scenario}\n근거: ${f.evidence}`
      const base = CTX + `\n## 네 임무: 아래 결함 후보를 반박하라\n${brief}\n\n기본 입장은 "반박됨(real=false)" 이다. 코드를 직접 읽어 결함이 정말 있다고 확인될 때만 real=true. 확인한 코드 위치를 reason 에 적어라. 이미 고쳐졌거나, 호출되지 않는 경로이거나, 다른 곳에서 막혀 있으면 real=false.`
      return parallel([
        () => agent(base + '\n관점: 코드 추적 — 주장이 가리키는 코드와 그 호출 경로를 처음부터 끝까지 읽고, 도중에 이 결함을 막는 검사가 있는지 찾아라.', { label: `verify-trace:${d.key}/${f.id}`, phase: 'Verify', schema: VERDICT }),
        () => agent(base + '\n관점: 반례 — 테스트 코드를 읽어 이 시나리오가 이미 테스트로 고정돼 있는지(그렇다면 단언 내용 확인), 혹은 시나리오의 전제(상태)가 게임에서 실제로 만들어질 수 있는지 따져라.', { label: `verify-counter:${d.key}/${f.id}`, phase: 'Verify', schema: VERDICT }),
      ]).then(votes => ({ ...f, dim: d.key, votes: votes.filter(Boolean) }))
    })).then(fs => ({ dim: d.key, summary: rev.summary, findings: fs.filter(Boolean) }))
  },
)

const out = results.filter(Boolean).map(r => ({
  dim: r.dim,
  summary: r.summary,
  findings: (r.findings || []).map(f => ({
    id: f.id, dim: f.dim || r.dim, severity: f.severity, title: f.title, file: f.file, line: f.line,
    claim: f.claim, scenario: f.scenario, evidence: f.evidence, fixHint: f.fixHint,
    realVotes: (f.votes || []).filter(v => v.real).length, votes: (f.votes || []).length,
    verdicts: (f.votes || []).map(v => ({ real: v.real, severity: v.severity, reason: v.reason, fixHint: v.fixHint })),
  })),
}))
const survivors = out.flatMap(r => r.findings).filter(f => f.realVotes >= 1)
log(`후보 ${out.flatMap(r => r.findings).length}개 중 최소 1표 생존 ${survivors.length}개 (2표 생존 ${survivors.filter(f => f.realVotes === 2).length})`)
return { out }
