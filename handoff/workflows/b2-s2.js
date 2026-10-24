export const meta = {
  name: 'b2-s2',
  description: 'B-2 S2: 설치물 이식 슬라이스 하나를 worktree 에서 구현 (args.slice = conveyor-machine | rails | extractor-vein | flatten-tool-ux)',
  phases: [{ title: 'Build', detail: '슬라이스 1개 — 직전 병합본에서 시작' }],
}

const SP = 'C:\\Users\\ggame\\AppData\\Local\\Temp\\claude\\C--Unity-ProjectMine\\8816822c-e354-4afd-bc73-373dcc353666\\scratchpad'
const OLDTMP = 'C:\\Users\\ggame\\AppData\\Local\\Temp'
const NEWTMP = 'C:\\Users\\ggame\\AppData\\Local\\Temp-Fresh-20261004'

const COMMON = `
너는 Unity 프로젝트 ProjectMine(C:\\Unity\\ProjectMine, 브랜치 terrain-density, Unity 6000.3.14f1)의 **B-2 구현 슬라이스 하나를 맡은 구현자**다. 한국어로 쓴다.
B-2 = B-1(밀도 기반 둥근 지형)에서 막아 둔 설치물 12종을 새 지형 위로 옮기고, 지지 판정을 한 곳(PlacementGround)에 모으고, 평탄화 도구와 굴착 보호를 만들고, 재질 변화분을 세이브하는 작업이다. S1(코어: 평탄화·보호 훅·세이브 v15·테스트 인프라·AimCell)은 이미 terrain-density 에 병합돼 있다. 너는 그 위에서 **설치물 이식**을 한다.

**먼저 읽어라(순서대로):** ${SP}\\b2-request.md(사용자 요청 전문), ${SP}\\b2-design.md(**확정 설계 — §0b 가 S1 이 만든 API 와 계약, §8-1 이 슬라이스 소유 표다. 이 문서와 어긋나게 만들지 마라**), C:\\Unity\\ProjectMine\\CLAUDE.md, ${SP}\\s1-results.txt(S1 세 슬라이스 보고), ${SP}\\s2-results.txt(앞선 S2 슬라이스 보고 — 있으면; **openIssues 에 네 슬라이스 몫으로 넘겨진 것이 적혀 있다**), 그리고 네 슬라이스의 조사 지도(아래). 코드가 진실이다 — 지도의 줄 번호는 S1 병합 전 기준이니 파일을 직접 열어 확인해라.
조사 지도: ${SP}\\b2-map-{conveyor-machine,rail,extractor-vein,interactor-ui,save,tests}.md

**작업 규칙(필수):**
- 워크트리가 구커밋에서 만들어졌을 수 있다. 시작할 때 \`git merge --ff-only terrain-density\`(안 되면 \`git merge terrain-density\`)로 최신 terrain-density 에 올린 뒤 시작한다. 커밋은 이 워크트리 브랜치에. **push 금지, master 금지.** \`Assets/Settings/Mobile_RPAsset.asset\`·\`AGENTS.md\` 는 add 하지 마라. 새 .cs 의 .meta 는 Unity 미러가 만든 것을 복사해 같이 커밋. 커밋 메시지 끝에 \`Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>\`.
- **자기 소유 파일만 고친다**(설계 §8-1 표 + 아래 목록). 소유 밖 문제는 고치지 말고 보고에 적는다. DEVLOG.md·SPEC.md·CLAUDE.md 는 건드리지 마라(메인이 쓴다) — SPEC/DEVLOG 에 붙일 문구는 보고(docNotes)에 적어라.
- **호환 층(VoxelWorld.GetBlock/SetBlock/CountSolid/VoxelEdit/VoxelHit.Block/…)은 지우지 마라**(마지막 정리 슬라이스의 일). 단 **네 도메인의 production 코드는 호환 층을 안 쓰게** 옮기고, **네 도메인의 테스트는 SetBlock/GetBlock/CountSolid 를 CellStage/VeinStage(Assets/Tests/Support)로 치환**한다. 매 커밋이 컴파일되고 전체 테스트가 초록이어야 한다.
- 지지 판정은 **PlacementGround 하나**다. 새로 복사하지 마라. 판정 표본 = 보호 표본(OwnedSamples).
- 기존 코드의 주석 밀도·이름 관례를 따른다. 큰 텍스트를 셸 heredoc 으로 다루지 마라(Write/Edit). 새 동작엔 테스트. 새 에셋 금지. 사유 문구는 기존 문구를 가능한 한 그대로 보존(테스트가 정확한 문자열을 단언한다 — 바꾸면 그 테스트도 같이 고치고 보고).
- **테스트 실행:** \`.\\Tools\\run-tests-mirror.ps1 -Platform EditMode|PlayMode [-Filter "정규식"] -MirrorPath <미러> -LogDir <로그>\`. **네 전용 미러**(아래 지정, 이미 임포트됨)를 \`-MirrorPath\` 로 그대로 써라. 환경 TEMP 가 바뀌어 기본 경로는 ${NEWTMP} 다 — **-LogDir 도 반드시 지정**(예: ${NEWTMP}\\pm-logs-<이름>). 다른 Unity 가 동시에 돌면 프레임 시간 단언이 튄다(조용할 때 재시도). 컴파일은 로그의 \`error CS\`/\`warning CS\` grep, 결과 요약은 \`python Tools/extract-test-failures.py <results.xml>\`(Ignore 를 failed 에 넣어 센다 — XML 을 직접 봐라).
- 끝나면 **전체 EditMode + PlayMode 를 한 번 돌려** 숫자를 보고에 적어라. 기준선은 S1 병합본(EditMode ≈ 283+, PlayMode ≈ 480 중 [Ignore] 0 — TestVeinCheatTests 는 save-vein 이 이미 살렸다) — 네 변경 때문에 새로 실패한 것이 없어야 한다.
- 보고(JSON 스키마): 한 일 파일 표 / 직접 확인한 수치(통과·실패 개수, error CS·warning CS, 핵심 로그 그대로) / 발견한 결함과 고친 것 / 못 한 것·설계자 판단 필요 / 커밋 SHA·브랜치 / SPEC·DEVLOG 에 붙일 문구(어느 장 몇째 줄을 어떻게).
`

const SCHEMA = {
  type: 'object',
  properties: {
    name: { type: 'string' },
    branch: { type: 'string' },
    commitSha: { type: 'string' },
    summary: { type: 'string' },
    files: { type: 'array', items: { type: 'string' } },
    testResults: { type: 'string' },
    defectsFixed: { type: 'array', items: { type: 'string' } },
    openIssues: { type: 'array', items: { type: 'string' } },
    docNotes: { type: 'string' },
  },
  required: ['name', 'branch', 'commitSha', 'summary', 'files', 'testResults', 'openIssues'],
}

const SLICES = {
  'conveyor-machine': {
    mirror: `${OLDTMP}\\pm-mirror-play`,
    maps: 'b2-map-conveyor-machine.md(전부), b2-map-tests.md(§1-1·§5·§8-2 묶음 A), b2-map-save.md(복원 직후 스윕 불변식)',
    task: `**슬라이스: placeables-conveyor-machine — 컨베이어 8종·저장고 3종·판매기·용광로·주조기·조합기·언로더·레버·하역장·적재장의 지지 판정 이식 + 굴착 보호 구현체 + 게이트 제거.**
소유 파일: Assets/Scripts/World/ConveyorNetwork.cs, Assets/Scripts/World/MachineYard.cs(레일·추출기 전용 구간은 건드리지 않는다 — 단 공통 헬퍼·IsCellProtected 는 네 일), Assets/Scripts/Player/SurfaceInteractor.cs(게이트 제거 + 이 설치물들의 계획 부분 — 레일·추출기·평탄화 UX 구간은 안 건드린다), Assets/Scripts/Game/GameBootstrap.cs(Miner.Protection 배선 한 줄), Assets/Scripts/Player/PauseMenuController.cs(저장 상태 문구에 재질 표본 수 — 선택), 테스트: PlayMode ConveyorTests·ConveyorPlacementTests·StorageTierTests·UnloaderTests·ModalExclusionTests·SmelterTests·SmelterIntegrationTests·VendorIntegrationTests·MineInstallGateTests(→ MineInstallTests 로 이름·용도 변경)·B1TestSetup(삭제), 새 InstallProtectionTests.

할 일 (설계 §2·§3, 지도 conveyor-machine):
1. **ConveyorNetwork**: IsCellFree/HasSupport/NotBuried/CanPlace 의 지형 질의를 PlacementGround 로. **검사 순서와 사유 문구 보존:** 웅덩이 → InBoundsWithSurface → 상점 → 벨트 중복 → (칸이 막힘 = Verdict.Buried, "블록 안에는 놓을 수 없다") → 점유 → (지지 = NoFloor "바닥이 필요하다 (고체 블록 위에만)" / Uneven "바닥이 평평하지 않다 (평탄화 도구로 다듬을 수 있다)"). **지지 예외 보존:** 바로 아래가 컨베이어면 지형 지지를 안 보고 IsClear 만(수직 스택·벨트 위 상자/용광로/판매기·리프트), 지상 평지(IsGroundCell)·웅덩이·상점은 기존 분기, 광산 발자국 밖에는 PlacementGround 를 부르지 않는다(InMine). 광산 윗면(y=0) 칸은 PlacementGround 가 그대로 받는다(0.75/0.25). 판매기는 VendorGroundOnlyReason(y<0 거부)이 다른 사유보다 먼저 — 광산 윗면 y=0 칸에는 놓인다.
2. **MachineYard 판정 사슬 6벌**(CanInstallBox/Vendor/Smelter(용광로·주조기·조합기)/CheckFloorCell(언로더)/CanInstallStation(레버·하역장) + 컨베이어): 전부 같은 새 판정을 쓰게 한다(공통 private 헬퍼로 모아 복사본 드리프트를 없애되 순서·문구·\`Conveyors==null\` 리그 분기(특히 CanInstallStation 의 부분 건너뜀)를 그대로 보존). 점유 검사가 지형 검사보다 **먼저**(UnloaderTests 가 문구를 정확히 단언). 추출기·레일 구간은 건드리지 않는다.
3. **지지 소실 스윕(컨베이어)**: 설계 §2.5 — **기존 지지 예외(벨트 아래·IsGroundCell)가 먼저, SweepOk 는 지형 분기만 대체**. 회수/인벤 가득 보류/총량 보존/아래→위 순서/0.25초 폴링은 그대로. 필수 테스트: 수직 컨베이어 스택(리프트)과 평탄화한 바닥 위 벨트가 스윕 10번을 견딘다 / 바닥을 직접 밀도 편집으로 없애면 회수된다 / 인벤 가득이면 제자리 보류 + 총량 보존.
4. **IProtectionSource 구현**: MachineYard.IsCellProtected(cell) — 진실 원천(OccupantOf·Conveyors.Has·Rails.Has·추출기 칸·수레 칸 …)에서 **즉석 계산**(별도 색인 금지): cell 에 설치물이 있거나 cell+up 에 설치물이 있으면 true(cell 이 그 지지 칸). 입구 경사로 표면 추종 레일은 제외. 경사 레일 출구 확장은 rails 슬라이스가 한다 — 확장 지점(예: Rails.AdditionalProtectedCells 같은 메서드 호출 자리)을 주석으로 남겨라. GameBootstrap.WireInteractions 에서 \`Miner.Protection = Yard\`.
   **InstallProtectionTests(PlayMode, 진짜 PlayerMiner)**: 벨트 줄(CellStage.Room 위, Net.Place)의 한가운데를 곡괭이·드릴 구로 파면 벨트 칸과 바로 아래 지지 칸의 밀도·재질이 불변이고 인접은 깎인다, 스윕이 안 걷는다(0.25초 스윕 여러 번), 철거(모델 API 의 Remove)한 뒤엔 깎인다, 저장→불러오기 뒤에도 보호가 걸린다(Restore 경로), 조준점이 보호 칸이면 MiningBlocker.Protected. 상자·판매기·용광로 등 다른 설치물 종류도 한두 개씩.
5. **게이트 제거(SurfaceInteractor)**: BlockMineInstalls·MineBlockedReason·IsMineFootprintBlocked·TryGetPlan 래퍼(TryGetPlanCore → TryGetPlan)·Q 홀드 보간의 게이트 두 줄·관련 주석(SurfaceInteractor.cs:270 근처 포함)을 걷어낸다. PlayMode 전체에서 B1TestSetup 을 삭제한다. **MineInstallGateTests → MineInstallTests**: 광산 안(윗면 y=0 + 깊이 6 + 깊이 35)에서 **설치물 12종이 설치되고 짧게 동작**하는 양성 테스트로 바꾼다(차단 검증은 삭제; 27개 조합 대신 12종×(평평한 바닥 설치 OK / 울퉁불퉁 바닥 거부 사유 / 평탄화 후 설치 OK)). 레일·추출기·수레·레버·하역장은 아직 옛 판정(호환 층)이지만 같은 테스트로 설치·동작이 돈다 — 그 부분은 다음 슬라이스가 새 판정으로 바꾼 뒤에도 같은 테스트가 통과해야 한다. 평탄화는 TerrainFlattener(S1)를 FlattenContext 로 직접 호출(UX 는 S2-4).
6. **도메인 테스트 이식**: 위 소유 테스트 파일의 SetBlock/GetBlock/CountSolid/Carve 도우미를 CellStage 로(지지 소실 무대 P4 는 보호 우회가 필요하므로 밀도 직접 편집 — CellStage.ClearCell 등이 보호를 거치지 않는다), FindVein 복사본은 VeinStage 로(deep-first/shallow-first·naturalOnly 차이 보존). 가짜 광맥 통합 테스트(R2)는 추출기 모델 API 가 인자를 신뢰하는 한 그대로 통과한다.
7. 새 지지 판정이 거부하는 새 경우(울퉁불퉁/비어 있음)와 사유 문구가 HUD(PlacementHint)·고스트(빨강)에 같은 계획으로 나오는지 확인하는 테스트(HotbarTests 의 "고스트가 설치 가능과 불가능을 가른다" 류 계약 유지).
8. 성능: 스윕 비용(유휴 500칸), IsCellProtected 평가 비용(곡괭이·드릴 틱 +10% 미만)을 실측해 로그로.`,
  },
  'rails': {
    mirror: `${OLDTMP}\\pm-mirror-mining`,
    maps: 'b2-map-rail.md(전부), b2-map-tests.md(§1-2·§5-1·§8-2 묶음 B), b2-map-conveyor-machine.md(§2.6 입구 경사로)',
    task: `**슬라이스: rails — 평 레일·경사 레일(45°)·입구 경사로 표면 추종 레일·수레·레버·하역장의 이식.**
소유 파일: Assets/Scripts/World/RailNetwork.cs·RailShape.cs·Minecart.cs(필요 시), Assets/Scripts/World/MachineYard.cs 의 레일·수레·레버·하역장·IsCellProtected 확장 구간, Assets/Scripts/Player/SurfaceInteractor.cs 의 레일 계획(TryPlaceRailAt·CollectBetweenRail·TryGetAimCell 의 입구 경사로 후보 — 추출기·평탄화 UX 구간은 안 건드린다), 테스트: PlayMode RailTests·RailCartTests·RailReviewTests·MinecartTests·DockTests·LegacyStaging(삭제).

할 일 (설계 §2.3·§2.4·§2.5, 지도 rail):
1. **평 레일** = PlacementGround.Evaluate==Ok(+ 기존 레일 규칙·벨트 아래 예외 없음). **경사 레일(c, 방향 d, 출구 E=c+d+up)** = Ok(c) ∧ IsClear(c+up) ∧ Evaluate(E)==Ok(E 에 이미 레일이 있으면 IsClear 로 갈음) ∧ E 무점유 — 옛 "앞 칸 통째 고체(디딤)" 는 버린다(E 의 지지 칸이 곧 디딤). 사유 문구는 옛 것을 최대한 보존(디딤 없음·머리 위·출구 막힘)하되 새 판정의 사유(Buried/NoFloor/Uneven)를 정확한 칸에 붙인다.
2. **입구 경사로 표면 추종 레일**: 경사로 박스가 받친다 — 지형 판정·스윕·보호에서 면제(기존 SurfaceRamp 분기 그대로). LegacyStaging.CarveEntranceRampCells 호출 6곳을 **삭제**하고 맨 트렌치에서 통과해야 한다(기록: x=2·4·7·9 컬럼에서 통과). IsSurfaceRampZone 구역의 레버·하역장은 행동이 달라질 수 있다(새 FlatFloor 에선 지형 지지를 못 읽음) — 지도 rail §risks 를 읽고 의도를 정해 테스트로 고정하고 보고.
3. **지지 소실 스윕(레일)**: 설계 §2.5 — 기존 예외(SurfaceRamp 제외)가 먼저, SweepOk 가 지형 분기만 대체. 수레가 선 칸/달리는 사슬 보호 유지. 필수 테스트: 평탄화한 바닥 위 레일이 스윕을 견딘다 / 바닥을 직접 편집으로 없애면 회수 / 인벤 가득 보류.
4. **굴착 보호 확장**: 경사 레일은 자기 칸 + 출구 E 칸과 각각의 아래 지지 칸까지 보호(MachineYard.IsCellProtected 의 확장 지점 — conveyor-machine 슬라이스가 남긴 주석 자리). 표면 추종 레일은 제외. 테스트(EditMode 가짜가 아니라 PlayMode 진짜 PlayerMiner): 경사 레일 줄의 디딤(출구 지지 칸)을 파도 안 깎임.
5. **평탄화 계단 경사 레일 변형 테스트**: TerrainFlattener(S1, FlattenContext 직접 호출)로 같은 경사 위에 계단(바닥 y, y+1, …)을 만들고 경사 레일을 한 칸씩 놓아 사슬이 이어지고(TryGetChain) 수레가 오르내린다 — 자연 비탈/울퉁불퉁에서 거부(사유) → 평탄화 후 허용 흐름 포함. 기존 정적 스테이징(CellStage.StairUp) 판과 같은 판정이 서는지 둘 다.
6. **통합 테스트 재통과**: DockTests 의 "깊이 35 광석 → 벨트 → 적재장 → 수레 → 경사 레일 → 입구 경사로 → 지상 상자"(31칸 45° 계단 포함)를 새 지형·새 판정에서 통과. 수레 물리(RailCartTests monotonicUp/Down, 한 칸 갱도에서 레일 위 플레이어를 수레가 지나감)는 Surface Nets 모서리에 민감 — 실측해 통과 확인(걸리면 원인 보고).
7. **도메인 테스트 이식**: 위 소유 테스트의 호환 층 호출을 CellStage 로(StairUp 등), 수레·레버·하역장 포함. 레버·하역장이 쓰는 Conveyors.IsCellFree/HasSupport 는 conveyor-machine 슬라이스가 이미 바꿨다.
8. Q 홀드 레일 보간(CollectBetweenRail)은 씨앗의 y 만 채워 경사 레일 계단은 한 칸씩 Q 로 놓아야 한다 — **고치지 말고** 보고에 사실로 적는다(사용자 손맛 질문 후보).`,
  },
  'extractor-vein': {
    mirror: `${OLDTMP}\\pm-mirror-movement`,
    maps: 'b2-map-extractor-vein.md(전부), b2-map-tests.md(P6~P8·R2·§8-2 묶음 C·D), b2-map-save.md(치트 광맥 부분)',
    task: `**슬라이스: extractor-vein — 추출기 새 지형 부착 + 광맥 조준 + 레거시 TargetBlock 이주 + 광맥 안내 문구 복원.**
소유 파일: Assets/Scripts/World/Extractor.cs, Assets/Scripts/World/MachineYard.cs 의 추출기 구간(CanInstallExtractor/Install/Restore/HasExtractorOn …), Assets/Scripts/Player/SurfaceInteractor.cs 의 광맥 조준(AimingAtVein·TryGetPlan 의 추출기 분기·TryGetPlanCore 548-570 근처), Assets/Scripts/Player/PlayerMiner.cs 의 MiningBlockerText(광맥 문구 + 낡은 주석), 테스트: PlayMode MachineTests·ExtractorRateDisplayTests·DrillTests·DemolitionModeTests·BlockerNoticeTests·TerrainMiningTests(광맥 문구 표)·AimPlacementTests/HotbarTests 의 광맥 조준 부분(그 파일은 flatten-tool-ux 가 주 소유 — 광맥 부분만 손댄다, 충돌 최소화), EditMode VeinTests(save-vein 이 이미 고침 — 필요한 것만).

할 일 (설계 §2.6, §6, 지도 extractor-vein):
1. **CanInstallExtractor**: 점유 검사 먼저(기존 문구 보존 — UnloaderTests 정확 단언), 쌓인 광맥/다른 광맥이 막음 기존 문구, 그다음 지형 = PlacementGround.Evaluate(Extractor.CellOf(origin)) — 사유(Buried/NoFloor/Uneven). 기존 "광맥 위 칸을 파내야 한다 (추출기 자리)" 문구는 Buried 사유로 보존(광맥이 아닌 흙/돌이 칸을 막은 경우). **모델 API 는 (원점,광종) 인자를 신뢰**(월드 광맥 재질을 검증하지 않는다 — 가짜 광맥 통합 테스트 15곳 유지). 광맥 하나당 1대(원점 키) 그대로. cell.y==0(광맥 윗면이 지표) 도 PlacementGround 가 받는다. RestoreExtractor 는 광맥 존재를 검증하지 않고 경고 로그만(원하면).
2. **광맥 조준(입력 층)**: 조준한 점이 광맥인지·원점이 무엇인지를 레거시 miner.TargetBlock 이 아니라 **조준점에서 가장 가까운 고체 표본의 1m 칸**(AimCell 과 별개 — DensityField.MaterialNear/표본 재질 사용)으로 world.TryGetVeinOriginAt 에 묻는다. 광맥 가장자리 흙 껍질(구 가장자리 부분 밀도)에서 TargetType 과 어긋나 '광맥을 조준해야 한다' 가 잘못 뜨는 경우를 줄여라. 이렇게 해서 cleanup 이 TargetBlock 을 지워도 되는 상태로 만든다(TargetBlock 사용처를 전부 이주하고 grep 으로 증명).
3. **"광맥 위 껍질" 흐름 테스트**: 곡괭이 구로 광맥 둘레를 파면 광맥 윗면에 최대 0.25m 흙 껍질(부분 밀도)이 남는다 — 광맥은 못 깎으므로 거부(Uneven/Buried) → **평탄화 도구**(TerrainFlattener, 바닥이 광맥이라 채움 생략·광맥 표본 불변)로 칸·위를 비움 → 추출기 설치 OK → 1대 규칙(두 번째 거부). 자연 광맥 여러 개(깊이별)와 시드 20260902 의 추출기 칸이 암반인 광맥 45개·다른 광맥이 막은 10개(영구 거부)의 거동도 로그로 센다.
4. **광맥 안내 문구 복원**: MiningBlockerText 의 광맥 문구를 SPEC 11장대로 "[Q] 추출기" 로 되돌린다(B-1 에서 설치 차단 때문에 '광맥은 깎을 수 없다' 로 바꿨던 것). 테스트 3곳(DemolitionModeTests ~797-836·BlockerNoticeTests ~146-170·TerrainMiningTests BlockerCases ~188-189)을 같이 고친다. 추출기를 든 PlacementHint 가 광맥 조준에서 우선인지 확인. 낡은 주석("B-1 에서는 추출기 설치가 막혀 있어 …"·SurfaceInteractor 의 "추출기 연결은 막혔다")도 정리.
5. **F9 치트 광맥 추출기**: TestVeinCheatTests(save-vein 이 Ignore 제거함)가 새 판정에서도 통과하는지(지표 위 치트 광맥 6개 추출기 설치 Ok — PlaceVein 재질 전용).
6. **도메인 테스트 이식**: 위 소유 테스트의 호환 층 호출·FindVein/DigExtractorCell 복사본을 VeinStage 로 통합(deep-first/shallow-first·naturalOnly 차이 보존), 가짜 광맥(R2)은 VeinStage.Plant 또는 그대로. 추출기 묻힘 테스트(AimPlacement L677-770 근처)는 새 판정으로.`,
  },
  'flatten-tool-ux': {
    mirror: `${OLDTMP}\\pm-mirror-legacy`,
    maps: 'b2-map-interactor-ui.md(전부), b2-map-tests.md(§1-3·§7 N1~N5·N14·§8-2 묶음 D), b2-map-save.md(§7 Hotbar.Restore)',
    task: `**슬라이스: flatten-tool-ux — 평탄화 도구(상점·핫바·Q 사용·고스트·Q 홀드 계단 보간) + 조준 칸 AimCell 채택 + 설치 계획 통합.**
소유 파일: Assets/Scripts/Player/SurfaceInteractor.cs(도구 사용·Q 홀드·AimCell 채택·TryGetAim), Assets/Scripts/World/PlacementGhost.cs·PlaceableCatalog.cs·Hotbar.cs, Assets/Scripts/Items/{ItemType,ItemDatabase}.cs·Inventory(필요 시), Assets/Scripts/Economy/{PriceTable,ShopCatalog,Shop}.cs, Assets/Scripts/UI/ShopView.cs, Assets/Scripts/Game/DebugCheats.cs, 필요한 HUD 문구, 테스트: PlayMode AimPlacementTests·HotbarTests·InventoryFlowTests·ShopCatalogTests·ShopUiTests·ShopClickTests·DebugCheatTests, 새 FlattenToolTests.

할 일 (설계 §4 도구 UX, §5 AimCell, 지도 interactor-ui):
1. **도구 아이템**: ItemType.Flattener(Drill 다음 빈 값; 도구 묶음), PlaceableKind.Flattener, ShopGoodKind.Flattener(단품 — "보유 중", 곡괭이 구획, 가격 **500 임시**, 판매 70% 규칙 그대로), 핫바 약자 \`평탄\`, 이름 "평탄화 도구". 상점 패널 높이 ≤ 1080 유지(행 하나가 +28px — 행 높이 축소/패널 키움 등 설계자 선택은 네가 하고 근거를 보고; ContentHeight<=PanelHeight 단언 3곳·ShopCatalogTests 상품 수(29→30)를 같이 고친다). 도구는 **소모하지 않는다**(Q 로 쓸 때 개수 안 빠짐). 세이브: 인벤 아이템이라 자동 — Hotbar.Restore 가 SelectionChanged 를 안 쏘는 점(불러온 뒤 선택 상태 반영)을 확인. DebugCheats 의 F8(설치물 지급)에 도구도 지급.
2. **조준 칸 AimCell 채택**: SurfaceInteractor.TryGetAimCell 의 \`miner.PlacementCell\` 을 \`AimCell.FromHit(miner.TargetPoint, miner.TargetNormalF)\` 로 바꾸고(지상 평면·입구 경사로 후보 경쟁 순서는 그대로), \`TryGetAim(out AimInfo{Cell, Source(Terrain/GroundPlane/EntranceRamp), Point, Normal})\` 를 추가(TryGetAimCell 은 래퍼로 유지). 평탄화는 Source 가 지형일 때만(지상 평면·입구 경사로는 거부 문구). **기존 조준 테스트(AimRig 겨눈 칸)가 그대로 통과**해야 한다.
3. **Q 사용**: 평탄화 도구를 고른 칸에서 Q = 조준 칸 평탄화(TerrainFlattener.TryFlatten, FlattenContext.Of(miner, controller) + Protection=Yard). 즉시 적용, 성공하면 안내("평탄화 — 광석 +n"), 거부면 사유 1.5초 안내(기존 거부 사유 관례). **굴착을 시작하면 설치물처럼 선택 해제**(SPEC 13장 규칙에 도구 포함).
4. **Q 홀드 연속 평탄화**: 컨베이어 Q 홀드와 같은 감각 — 조준이 지나가는 칸마다. ① **계단 보간**: 직전·현재 조준 칸이 같은 높이가 아니어도 2~4칸 떨어지면 사이 칸을 y 보간으로 채운다(CollectBetween 의 a.y!=b.y 거부를 평탄화 변종에서 풀고 칸마다 y 선형 보간) ② **프레임당 칸 수 상한**(평탄화 칸 하나 최악 재메쉬 3.3ms — 상한 값은 실측으로 정해 근거를 적는다) ③ **정지 카메라 폭주 방지**: 칸을 끝낸 뒤 카메라(위치·회전)가 안 움직였으면 새 칸을 안 잡는다(고정 카메라로 Q 를 쥐면 레이가 더 먼 면을 맞혀 사거리 끝까지 한 칸씩 행진하는 것 방지 — 60프레임 고정 카메라 테스트로 칸 수 상한을 못 박는다) ④ **45° 비탈 동률 흔들림**(aim-cell 보고 openIssues 1): 호출 쪽이 직전 칸을 기억하는 히스테리시스로 거른다 ⑤ 재사용 객체로 GC 0.
5. **고스트**: PlacementGhost 에 ShowFlatten — 비울 공간 상자(칸+위 1칸) + 채울 바닥 판(칸 아래 지지 칸 윗면) + 거부 사유 문구, 초록=다듬을 수 있다/빨강=거부, 같은 계획(TerrainFlattener.Plan)을 쓴다(고스트 초록인데 거부되는 일 없음 — HotbarTests "고스트 판정이 실제 설치와 어긋나지 않는다" 류 계약을 평탄화에도). 계획은 프레임당 2~3번 불리므로 (칸, world.Revision, 인벤/곡괭이 상태) 캐시 또는 재사용 객체.
6. **설치 흐름 안내**: 울퉁불퉁한 칸에 설치하려는 플레이어에게 거부 사유(Uneven 문구 "평탄화 도구로 다듬을 수 있다")가 보이는지, 평탄화 후 같은 곳을 다시 겨누면 같은 칸이고 설치가 허용되는지 왕복 테스트("평탄화 → 재조준 → 같은 칸 → 설치 허용").
7. **새 FlattenToolTests(PlayMode)**: 조준 칸을 설치 가능 상태로(자연 벽/경사/구덩이에서 조준→Q→FloorHeights 4열 평면±0.02·칸+위 칸 표본 전부 공기→설치물 CanPlace Ok), 광석 칸 평탄화 시 광석 획득(인벤 +n = 깎인 광석 부피 환산, 공용 누적기)·인벤 가득이면 광석 칸 거부(밀도 불변+사유), 암반·광맥·맨 아래 바닥은 못 다듬음(문구), 연속 평탄화로 29° 경사/45° 비탈을 계단으로 만들고 그 위에 경사 레일 체인, 서 있는 자리 거부, 설치물이 있는 칸 거부(MachineYard 보호), 도구 비소모, 굴착 시작하면 선택 해제, 저장→불러오기 왕복(평탄화한 바닥·재질·도구 선택), 프레임당 칸 상한.
8b. **FlattenPlan.HeadroomLimited**(머리 위 칸 c+1 의 못 다듬는 표본 — 다른 광맥·바닥 암반·티어 모자란 암반 — 은 거부하지 않고 넘어가고 칸 c 만 다듬는다)가 켜지면 성공 안내에 "머리 위 칸 일부는 못 비웠다" 류를 덧붙이고 고스트 사유 문구에도 같은 사실을 보인다(고스트는 초록). 고스트·안내·실행이 같은 계획이므로 문구 한 곳에서.
8c. **조준 칸이 광맥이면**(광맥을 겨눈 채 평탄화) 대상은 겨눈 1m 칸 그대로다 — 광맥 윗면 3×3 중 정중앙(추출기 칸)을 맞춰 겨눠야 한다(1/9). **Extractor.CellOf 로 스냅하는 것은 SPEC 에 없는 동작이므로 만들지 마라** — 대신 보고에 "광맥 위 평탄화 흐름 체감" 을 사용자 손맛 질문 후보로 적어라.
8. 호환 층 호출이 있는 소유 테스트(AimRig 소비 ~200곳은 이미 위임이라 무변경 — AimPlacementTests/HotbarTests/InventoryFlowTests 의 직접 SetBlock/Carve 호출)를 CellStage 로. 광맥 조준 부분(FindVein 복사본)은 extractor-vein 슬라이스가 이미 VeinStage 로 바꿨다 — 충돌하면 그쪽을 채택.`,
  },
}

phase('Build')
const key = (args && args.slice) || 'conveyor-machine'
const s = SLICES[key]
if (!s) throw new Error('알 수 없는 슬라이스: ' + key)
const r = await agent(COMMON + `\n**네 이름: ${key}**\n**네 전용 Unity 미러(-MirrorPath):** ${s.mirror}\n**읽을 지도:** ${s.maps}\n\n` + s.task,
  { label: `s2:${key}`, phase: 'Build', isolation: 'worktree', schema: SCHEMA })
return r
