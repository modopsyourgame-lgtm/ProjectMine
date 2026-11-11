규칙의 원본은 AGENTS.md
# ProjectMine — 작업 규칙

이 저장소에서 작업하는 Claude Code가 지켜야 할 규칙이다. 어느 컴퓨터에서 이어서 작업하든 여기 적힌 대로 일한다.

## 환경

Unity 6000.3.14f1, URP 17.3.0, Input System 1.19.0 (activeInputHandler: 1 = New Input System 전용).
프로토타입 단계라 `.inputactions` 에셋을 거치지 않고 `Keyboard.current`/`Mouse.current` 를 직접 읽는다
(바인딩 관리 비용을 아끼려는 의도적 선택 — `FirstPersonController.cs` 주석 참고).

## SPEC.md 가 유일한 설계 근거다

`SPEC.md` 는 이 게임의 사양서다. **SPEC 에 없는 동작을 추측해서 만들지 않는다.** 요구사항이 SPEC 의 기존
규칙과 충돌하거나 SPEC 에 없는 선택지가 필요하면, 먼저 SPEC 을 찾아 읽고 그래도 판단이 서지 않을 때만
사용자에게 묻는다 — 그럴듯한 동작을 임의로 지어내지 않는다. 기능을 추가하거나 바꾸면 **같은 작업 안에서
SPEC.md 도 갱신**한다 (코드와 사양서가 따로 노는 순간 SPEC 은 거짓말이 된다).

## 검증 역할 분담

작업을 "완료" 로 보고하기 전에 아래를 스스로 나눠서 처리한다.

- **네가 직접 확인하는 것 (수치·성능·정합성):** 컴파일 에러/경고 0건, 관련 테스트 전부 통과(숫자로),
  새로 만든 동작이 실제로 그 값을 내는지(로그로 실측), 프레임 비용 등. Unity 배치모드로 직접 돌려서
  확인한다 — "될 것 같다" 로 끝내지 않는다.
- **사용자에게 물어보는 것 (감각·주관적 판단):** 조작감이 자연스러운지, 연출 타이밍(예: 몇 초 지연)이
  적절한지, 밸런스가 재미있는지처럼 **직접 Play 해봐야만 알 수 있는 것.** 이런 항목은 대신 판단하거나
  넘겨짚지 않고, 무엇을 확인해 달라는 것인지 구체적으로 짚어서 사용자에게 넘긴다.

## 테스트

- 테스트는 `Assets/Tests/EditMode`(EditMode), `Assets/Tests/PlayMode`(PlayMode), `Assets/Tests/Support`(공유 asmdef
  `ProjectMine.TestSupport` — 설치물 정수 칸 무대 `CellStage`·`VeinStage`·`SampleStage`, 세이브 버전 `SaveVersion`; 두 테스트
  어셈블리가 같이 참조한다)에 있다. 새 동작을 추가하면 그 동작을 검증하는 테스트도 같이 추가한다 — 기존 테스트가 있는 영역이라면 그 파일에 이어 쓴다.
- Unity 에디터를 GUI 로 열어 둔 채로도 배치모드 테스트를 돌릴 수 있게 `Tools/run-tests-mirror.ps1` 를 쓴다.
  Assets/Packages/ProjectSettings 를 별도 "미러" 폴더(기본 `%TEMP%\ProjectMine-mirror`)로 복사해 그쪽에서
  돌리므로 원본 프로젝트의 Library 락과 충돌하지 않는다. 처음 돌릴 땐 미러가 없어 Unity 가 새로 임포트하느라
  오래 걸린다(수 분) — 이후는 캐시가 남아 빠르다.
  ```powershell
  .\Tools\run-tests-mirror.ps1 -Platform EditMode
  .\Tools\run-tests-mirror.ps1 -Platform PlayMode
  .\Tools\run-tests-mirror.ps1 -Platform PlayMode -Filter "RailCartTests"   # 테스트 하나만 빠르게
  ```
  결과·로그는 기본 `%TEMP%\ProjectMine-test-logs\` 에 쌓인다(`-LogDir` 로 바꿀 수 있다).
  실패만 골라 보려면: `python Tools/extract-test-failures.py <results.xml>`
- `Unity.exe` 는 GUI 서브시스템이라 PowerShell 에서 그냥 `&` 로 부르면 기다리지 않고 바로 반환된다.
  `run-tests-mirror.ps1` 은 내부에서 `Start-Process -PassThru` + `WaitForExit()` 로 이미 처리해 뒀다 —
  직접 Unity 배치모드를 부를 일이 있으면 같은 방식을 써라.
- 2026-11-04 `terrain-density`(4단계 트럭 끝, 커밋 6f7e24a) 기준 EditMode 437 + PlayMode 923 = 1,360개 전부 통과, `[Ignore]` 0.
  (그 사이 B-2 끝 57c1f4e 938 → 입구 확장 b2ef731 1,008 → ATV d333a7e 1,180 → 트럭 6f7e24a 1,360.)
  이 숫자는 바뀐다 — 진실은 항상 방금 돌린 결과이지 이 문서가 아니다.
- **병렬로 Unity 를 여럿 돌릴 땐 서로 다른 `-MirrorPath`/`-LogDir` 를 줘라** (같은 미러를 같이 쓰면 Library 락이 충돌한다).
  새 미러의 첫 실행은 전부 새로 임포트해서 8분쯤 걸린다. 프레임 시간을 재는 테스트는 다른 Unity 가 CPU 를 나눠 쓰면
  10~30ms 로 튄다(측정은 조용할 때 다시).
- 스크린샷: `.\Tools\run-tests-mirror.ps1 -Shots -ShotMethod RunTerrainValidation -MirrorPath <미러> -LogDir <로그>`,
  환경변수 `SHOT_ONLY=entrance,tunnel` 처럼 장면 이름을 주면 그 장면만 찍는다(`MineValidation.CaptureTerrainScenes`).

## `terrain-density` 브랜치 (B-1 밀도 지형 + B-2 설치물 이식) 에서 알아둘 것

이 브랜치는 지형을 1m 블록에서 밀도 기반 둥근 지형으로 바꾼 3단계 대공사 중 B-1(지형)과 B-2(설치물 12종 이식, 평탄화 도구, 굴착 보호,
세이브 재질 변화분)를 끝냈다 (SPEC.md 20장). 그 위에 **광산 입구 3단계 확장(SPEC 21장)과 차량 3종 — ATV·소형 트럭·대형 트럭(SPEC 22장)** 도 끝냈다
(2026-11-04, DEVLOG 최상단 항목). 사용자의 Play 판정(평탄화 감각·라인 까는 흐름·입구 크기·운전감·차량 운반)을 기다리는 중이다. master 는 안 건드렸다.

- **설치물은 광산 안에서도 놓인다.** 지형이 답하는 부분(칸이 비었나, 바닥이 단단한가, 평평한가)은 `Voxel/PlacementGround.cs` 한 곳이다.
  울퉁불퉁한 바닥은 평탄화 도구(`Voxel/TerrainFlattener.cs`)로 다듬는다. 설치물이 선 칸과 그 바로 아래 지지 칸은 곡괭이·드릴·평탄화가
  못 건드린다(`IProtectionSource`, `MachineYard` 가 구현, `GameBootstrap` 이 `Miner.Protection = Yard` 로 연결 — 지우려면 철거 모드).
  조준 칸은 `AimCell.FromHit` 한 함수다. B-1 의 임시 호환 층(`VoxelWorld` 의 1m 칸 읽기·쓰기), `SurfaceInteractor.BlockMineInstalls`,
  `B1TestSetup`, `MineInstallGateTests`, `VoxelEdit`, `WorldDiagnostics` 는 삭제됐다(`Assets` 전체 검색 0줄).
- 지형을 읽고 쓰는 길: `VoxelWorld.Field`(`DensityField`) + `TerrainCarver`(깎기) + `TerrainFlattener`(채우기·비우기) + `SurfaceNetsMesher`.
  `BlockType` 이 재질 ID 다. 테스트에서 정수 1m 칸 무대가 필요하면 `Assets/Tests/Support` 의 `CellStage` 를 EditMode·PlayMode 가 같이 쓴다.
  균질한 지형은 EditMode 는 `TerrainTestHelpers`, PlayMode 는 `MiningRig`/`MovementRig`/`AimRig`(둘은 어셈블리가 달라 서로 못 쓰지만 대부분 Support 에
  위임한다). 지지 소실 무대는 보호를 우회해야 하므로 `CellStage.ClearCell(world, cell + down)` 처럼 밀도를 직접 쓴다.
- 세이브는 v16(밀도 구간 + 재질 변화분 구간 + 치트 광맥 원점 표 + `entranceStage` + `vehicles[]`, 15 이하는 거부) + 파일 이름 `save01-density.json` — master 의
  `save01.json`(v13)과 섞이지 않는다(`SaveFormat.CurrentVersion` 이 진실 — 버전이 오르면 `Tests/Support/SaveVersion.cs` 와 리터럴 버전 시험도 같이 올린다).
- **입구 확장:** 착지 끝 벽(x=15)에 파는 "문"(`World/EntranceStages.cs` 표 + `Voxel/EntranceExpander.cs` 원자적 plan/apply, 상점 `Shop.ExpandEntrance`).
  거부 우선순위·세이브·F7 은 SPEC 21장. 입구 단계는 "공식 통로" 기준이라 드릴 직굴·Q 설치로 우회된다(알려진 구멍).
- **차량:** 수치는 전부 `World/VehicleSpec.cs` 한 곳(충돌 몸체 = 명세 폭 × 0.85 — 사용자 결정 대기 항목, SPEC 22-7). `Vehicle`(몸체·인벤) · `VehicleMotor`(이동) ·
  `VehicleYard`(설치·철거·복원)는 수레 API 와 **병렬 경로**다(수레 테스트 약 270곳을 안 건드리려고). 종류당 한 대, `VehicleKind` 값은 세이브 값이다.
  테스트에서 실제 트럭이 필요하면 `VehicleTruck*Tests` 를 본보기로 삼는다(스탠드인 CC 가 아니라 부트스트랩이 만든 차량).
- `[Ignore]` 된 테스트는 없다(`TestVeinCheatTests` 는 B-2 에서 살아났다).

## DEVLOG.md — 작업 기록

`DEVLOG.md` 최상단에 작업 단위로 항목을 하나씩 쌓는다(과거 기록을 고치거나 지우지 않는다). 각 항목은
그것만 복사해도 말이 되도록 자기완결적으로 쓰고, 고정된 구성을 따른다: 만든 것(파일 표) / 설계 판단과
이유 / 성능 / 직접 검증한 것(숫자·로그 그대로) / 조절 가능한 값 / 안 만든 것 / 실행 방법 / 검증 재실행
명령 / 미해결. 파일 맨 위(3~4번째 줄)에 같은 안내가 있다.

**주의 — 이 파일은 매우 크다.** 새 항목을 맨 위에 추가할 때 `Write` 도구로 전체를 다시 쓰지 마라 — 파일이
커서 한 번에 다 읽지 못한 채 쓰면 못 읽은 뒷부분이 통째로 날아간다. 반드시 `Edit` 도구로 최상단의 구분선
바로 아래에 새 항목만 끼워 넣어라.

## 알아두면 좋은 함정들

- **차량(CharacterController 직립 캡슐 + 직접 짠 모터)의 함정들:** 충돌 레이어는 `PhysicsLayers`(8 Player / 9 Minecart / 10 Vehicle) — 물리 질의 마스크에 `~0` 을 쓰지 말고
  `PhysicsLayers.MaskFor(layer)` 를 써라(차량 캡슐이 플레이어 일어서기·하차 판정을 막는다). `Physics.IgnoreCollision` 짝 무시는 CC 를 껐다 켜면 잊히니 레이어 행렬만 쓴다.
  `enableOverlapRecovery` 를 끈 채로 두면 이후 차량이 겹침 복구를 잃는다(`Seat` 가 항상 켠다). 설치물에는 콜라이더가 없다 — 차량은 `MachineYard.HasObstacleAt` 점유 질의로 피한다.
  사람이 드릴로 판 굴 바닥은 구 모양 홈이라 접촉 법선 한 점으로 경사를 판단하면 오판한다(착지 판정은 발자국 규모 평균 경사 — `VehicleMotor.LandingWalkable`).
  타이밍 단언 테스트(`TerrainPerformance`·`TerrainProtection`·`VehicleFrameTime`)는 다른 Unity(예: ProjectMeteor)가 돌면 튄다 — 조용할 때 단독 재실행.

- **CharacterController 로 수레·플레이어를 움직인다** (물리·격자 이동이 아니다 — 좁은 갱도에서 끼거나
  벽을 뚫는 문제 때문에 기각됐다, `Minecart.cs`/`FirstPersonController.cs` 참고). 이 방식 특유의 함정들:
  `Physics.IgnoreCollision` 은 매 프레임 콜라이더를 껐다 켜면 잊혀지므로 다시 걸어야 한다, 주행 중엔
  `stepOffset` 을 0 으로 꺼야 경사로에서 옆 블록에 걸리지 않는다, `CharacterController` 가 켜진 채
  `transform.position` 을 대입하면 다음 `Move` 가 옛 위치로 되돌리므로 껐다 켜야 한다(`Minecart.Seat`,
  `FirstPersonController.PlaceFoot` 참고).
- **긴 텍스트를 셸 heredoc 으로 다루지 마라.** 10KB 근처에서 잘리고, 백슬래시가 풀리고, `sed -i` 가 CR 을
  지우는 등 여러 문제가 있다. 큰 파일을 쓰거나 고칠 땐 `Write`/`Edit` 도구를 써라.
- Unity 배치모드가 비정상 종료하면 `bee_backend`(컴파일러 IPC 데몬)가 자식으로 남아 다음 컴파일이
  "More than one copy of bee_backend" 로 멎을 수 있다. `Tools/run-tests-mirror.ps1` 이 이미 정리하지만,
  직접 Unity 를 배치모드로 부를 땐 이 프로세스가 남아 있는지 확인해라.

## Tools/

- `run-tests-mirror.ps1` — 위 "테스트" 절 참고.
- `extract-test-failures.py` — Unity 의 `-testResults` NUnit xml 에서 실패한 테스트만 뽑아 텍스트로 저장한다.
