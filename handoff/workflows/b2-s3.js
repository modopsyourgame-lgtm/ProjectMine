export const meta = {
  name: 'b2-s3',
  description: 'B-2 S3: 호환 층·게이트 잔재 완전 제거 + 남은 기계적 테스트 이식 + 입구 경사로 구역 거짓 안내 정리',
  phases: [{ title: 'Cleanup', detail: '정리 슬라이스 1개 — S2 병합본에서 시작' }],
}

const SP = 'C:\\Users\\ggame\\AppData\\Local\\Temp\\claude\\C--Unity-ProjectMine\\8816822c-e354-4afd-bc73-373dcc353666\\scratchpad'
const OLDTMP = 'C:\\Users\\ggame\\AppData\\Local\\Temp'
const NEWTMP = 'C:\\Users\\ggame\\AppData\\Local\\Temp-Fresh-20261004'

const PROMPT = `
너는 Unity 프로젝트 ProjectMine(C:\\Unity\\ProjectMine, 브랜치 terrain-density, Unity 6000.3.14f1)의 **B-2 정리 슬라이스(S3) 구현자**다. 한국어로 쓴다.
B-2 = B-1 에서 막아 둔 설치물 12종을 새 밀도 지형으로 옮기고, 지지 판정을 PlacementGround 한 곳에 모으고, 평탄화 도구·굴착 보호·재질 변화분 세이브(v15)를 만든 작업이다. 설치물 이식(S2 네 슬라이스)과 코어(S1)는 이미 terrain-density 에 병합됐다. 이제 **B-1 이 임시로 둔 호환 층과 잔재를 코드에서 완전히 걷어낸다.**

**먼저 읽어라:** ${SP}\\b2-request.md, ${SP}\\b2-design.md(§8 제거 목록·검색 기준), C:\\Unity\\ProjectMine\\CLAUDE.md, ${SP}\\s1-results.txt, ${SP}\\s2-results.txt(**각 슬라이스 openIssues 중 "cleanup 몫" 으로 넘겨진 것이 전부 적혀 있다 — 빠짐없이 처리**).

**규칙:** 워크트리 시작 시 \`git merge --ff-only terrain-density\`(안 되면 merge). 커밋은 이 워크트리 브랜치에, **push·master 금지**, \`Assets/Settings/Mobile_RPAsset.asset\`·\`AGENTS.md\` add 금지, 새 .cs 의 .meta 복사 커밋(삭제한 .cs 의 .meta 도 같이 삭제), 커밋 끝에 \`Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>\`. DEVLOG/SPEC/CLAUDE.md 는 건드리지 마라(문구를 보고에 적어라). 매 커밋이 컴파일되고 전체 테스트가 초록이어야 한다. 큰 텍스트를 셸 heredoc 으로 다루지 마라(Write/Edit). 테스트 실행: \`.\\Tools\\run-tests-mirror.ps1 -Platform EditMode|PlayMode [-Filter] -MirrorPath ${OLDTMP}\\pm-mirror-shots -LogDir ${NEWTMP}\\pm-logs-cleanup\` (미러는 네 전용, 이미 임포트됨; 다른 Unity 가 돌면 프레임 시간 단언이 튄다 — 조용할 때 재시도). 컴파일은 \`error CS\`/\`warning CS\` grep(0/0).

**할 일 (설계 §8):**
1. **호환 층 삭제:** VoxelWorld 의 GetBlock/SetBlock/CountSolid(+ 그 설명 주석), Voxel/VoxelEdit.cs(+.meta), Voxel/WorldDiagnostics.cs(+.meta — 죽은 코드), VoxelHit.Block/BlockNormal 과 VoxelRaycast 의 DominantAxis 중복(AimCell.AxisOf 와 같은 로직), PlayerMiner 의 TargetBlock/TargetNormal/PlacementCell, MiningPerformanceProbe 의 VoxelEdit 의존 등. 삭제 전에 각 사용처를 grep 으로 모두 이주했는지 확인.
2. **Editor MineValidation.cs** 의 호환 층 호출(VoxelEdit.CarveBox/SetBlock/GetBlock/PlaceVein 약 18곳)을 새 지형 도우미로 다시 짠다(Editor 어셈블리는 TestSupport 를 못 본다 → production API(TerrainFlattener/직접 밀도 쓰기 도우미를 MineValidation 안에 작게)로). 스크린샷 장면(광맥 데모·추출기 라인·레일 데모 입구 경사로 3+9+3·지하 45° 계단 8칸 등)이 새 판정 아래에서도 놓이게(레일 데모는 평탄화 계단으로). 컴파일만이 아니라 \`-Shots -ShotMethod RunTerrainValidation\` 이 돌아 PNG 를 내는지 확인(SHOT_ONLY=entrance 같은 일부 장면으로 충분).
3. **남은 기계적 테스트 이식:** grep 으로 SetBlock/GetBlock/CountSolid/TargetBlock/PlacementCell/BlockNormal/LegacyStaging/B1TestSetup 을 쓰는 모든 테스트(PlayMode TunnelTraversalTests·CharacterSizeTests·CeilingTransitionTests·PlayerPhysicsTests·ChunkColliderTests·SurfaceZoneTests·MiningDropTests·AimPlacementTests/HotbarTests 의 남은 줄, EditMode VoxelRaycastTests·MiningPerformanceTests·TerrainOreTests:169 등)를 CellStage/SampleStage/Field.MaterialAt/TotalMass 로 치환. **CellStageLegacyEquivalenceTests.cs 는 파일째 삭제**(호환 층이 있던 때만 의미 있는 일회용 증명; 포팅 금지). AimCellEquivalenceTests 의 옛 필드 비교(PlacementCell)는 걷고 분류·동률 집계는 AimCell.AxisOf 로. MovementRig(TerrainMovementTests.cs 안)의 자체 복사본 표본 도우미는 SampleStage 로 합치고, MiningRig/TerrainTestHelpers 위임도 점검. 테스트 수는 줄어도 된다(삭제 이유를 보고) — 단 검증하던 불변식이 사라지지 않게(대응하는 새 테스트가 이미 있는지 확인).
4. **낡은 주석·문구 정리:** TerrainGenerator.cs:13 "(B-1 은 추출기 연결 없음)", PlayerMiner.cs 의 "경사로 윗면 아래 8cm"(실제 90cm), SurfaceInteractor 의 남은 B-1 차단 언급, DensityField "재질 편집은 B-2 이후", WorldSettings/VoxelWorld 클래스 주석의 "호환 층" 서술, SurfaceWorld 의 8cm 서술 등.
5. **입구 경사로 구역 거짓 안내 수정:** 입구 경사로 구역(RailNetwork.IsSurfaceRampZone, x 2~10·z 30~32 근처)의 칸에서 컨베이어·상자·용광로 등은 PlacementGround 의 Uneven/NoFloor 를 받는데 Uneven 문구는 "평탄화 도구로 다듬을 수 있다" 라고 하지만 평탄화는 RampColumn 으로 거부한다. 레버·하역장만 MachineYard.StationOnRampReason 가드("입구 경사로 위에는 놓을 수 없다")가 있다 → **같은 가드를 ConveyorNetwork.CheckSupport / MachineYard.CheckFloorChain 의 공통 지점**으로 옮겨 모든 비레일 설치물에 적용(점유보다 뒤·지형 판정보다 앞이 맞는지 conveyor-machine 이 정한 순서를 읽고 판단해 보고). 테스트로 고정(경사로 구역에서 컨베이어/상자/용광로 거부 문구 = 그 가드, 경사로 가장자리 지상(x=1)·착지(x=11)는 놓임).
6. **PauseMenuController** 저장 상태 문구(재질 표본 수)가 이미 들어갔는지 확인, 안 들어갔으면 반영.
7. **검색 기준(반드시 보고에 그대로 붙여라):** \`grep -rnE "\\.(SetBlock|GetBlock|CountSolid)\\(|BlockMineInstalls|MineBlockedReason|IsMineFootprintBlocked|LegacyStaging|B1TestSetup|TargetBlock|PlacementCell|BlockNormal|VoxelEdit\\b|WorldDiagnostics|MineInstallGate" Assets\` 결과 = **0줄**(주석에서도 옛 이름을 직접 부르지 말고 "B-1 임시 호환 층" 처럼 풀어 써라 — 단 SPEC/DEVLOG 같은 문서는 검색 대상 밖). 0 이 안 되는 줄이 있으면 이유와 함께 보고.
8. 끝나면 **전체 EditMode + PlayMode** 숫자, 삭제된 테스트 목록과 이유, 이주 목록을 보고(JSON 스키마).
`

const SCHEMA = {
  type: 'object',
  properties: {
    name: { type: 'string' }, branch: { type: 'string' }, commitSha: { type: 'string' },
    summary: { type: 'string' },
    files: { type: 'array', items: { type: 'string' } },
    testResults: { type: 'string' },
    grepResult: { type: 'string', description: '검색 기준 명령과 결과(0줄이어야 한다)' },
    deletedTests: { type: 'array', items: { type: 'string' } },
    defectsFixed: { type: 'array', items: { type: 'string' } },
    openIssues: { type: 'array', items: { type: 'string' } },
    docNotes: { type: 'string' },
  },
  required: ['name', 'branch', 'commitSha', 'summary', 'files', 'testResults', 'grepResult', 'openIssues'],
}

phase('Cleanup')
const r = await agent(PROMPT, { label: 's3:cleanup', phase: 'Cleanup', isolation: 'worktree', schema: SCHEMA })
return r
