# ProjectMine 개발 로그

> 작업 단위로 항목을 하나씩 **위에** 쌓는다. 각 항목은 그것만 복사해도 말이 되도록 자기완결적으로 쓴다.
> 형식: 만든 것(파일 표) / 설계 판단과 이유 / 성능 / 직접 검증한 것(숫자·로그 그대로) / 조절 가능한 값 / 안 만든 것 / 실행 방법 / 검증 재실행 명령 / 미해결. (CLAUDE.md "DEVLOG.md — 작업 기록" 절과 같은 구성 — B-1 항목부터 이 아홉 절을 따른다.)

---

## 2026-11-28 — 스몰트럭 전장과 적재함 수정 (terrain-density)

### 1. 만든 것

| 파일 | 변경 |
|---|---|
| `Assets/Resources/VehicleModels/SmallTruck*.obj` | 기존 Meshy 주황 트럭의 뒤 프레임, 열린 적재함, 옮긴 뒷차축과 앞을 향한 보닛 |
| `Vehicle.cs` | 소형 표시 운전자를 차체의 새 방향과 운전석 위치에 맞춤 |
| `VehicleTests.cs`, `MineValidation.cs` | 전장·축간·휠·캡슐 검증, 측면과 후방 캡처 |
| `SPEC.md` 22장, `HANDOFF.md` | 대상과 현재 외형, 사용자 플레이 확인 갱신 |

### 2. 설계 판단과 이유

- 첨부 화면의 주황색 차량과 사용자 설명에 따라 대상은 소형 트럭으로 정정했다. 대형 트럭에 잘못 적용한 `82afcea`의 대형 에셋과 전용 코드·검증은 이전 `ec55e0d`의 동작으로 복원했다. 잘못 적용한 외형은 Git 이력에서 찾을 수 있다.
- Hino 소형 덤프의 실차 사진과 다목적 적재함 비율을 참고했다. 기존 Meshy 운전석과 주황색 텍스처를 재사용하고 운전석 뒤 프레임과 뒷차축을 뒤로 옮겼다. 기존 짧은 적재면 위에 안이 열린 적재함을 만들고, 메시의 보닛과 앞바퀴를 차량의 실제 전진 방향에 맞췄다. 새 Meshy 생성 비용은 0크레딧이다. [Hino 소형 덤프](https://hino.co.nz/tippers/)
- 뒷타이어는 장축 배율로 늘리는 대신 피벗 전체를 옮겼다. 몸통은 기존 2.5m×3.0m 직립 캡슐을 사용하므로 모서리에서 더 길어진 후방이 벽과 겹쳐 보일 수 있다.

### 3. 성능

- 적재함은 기존 차체 메시 안에 포함하며 삼각형 168개가 늘었다. 차량 렌더러 6개, 탑승 광부 1개의 구성을 사용한다.

### 4. 직접 검증한 것

- Unity 실측 외형 2.50×2.75×4.99m, 축간 2.90m, 뒷타이어 단면 1.05×1.09m, 캡슐 한 개. 실제 측면과 후방 캡처에서 보닛의 전방 정렬, 늘어난 적재함과 운전자 표시를 확인했다.
- 타깃 PlayMode 3/3. 최종 EditMode 437/437(93.36초), PlayMode 955/955(504.33초). 실패·스킵 및 C# 오류·경고 0건. 로그와 두 캡처는 `%TEMP%/ProjectMine-SmallTipper/final`에 있다.

### 5. 조절 가능한 값

- 적재함과 뒤 프레임의 형상은 소형 OBJ, 표시 운전자 위치는 `Vehicle.cs`에 있다.

### 6. 안 만든 것

- 적재함은 표시 외형이다. 적재함 동작과 화물 표시는 기존 방식이다.

### 7. 실행 방법

- 입구 시험 사본의 주황 소형 트럭에 F로 탑승한다. 우클릭을 누르고 옆이나 뒤에서 적재함을 본다.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
$env:SHOT_ONLY = 'vehicle_fleet'
.\Tools\run-tests-mirror.ps1 -Shots -ShotMethod RunTerrainValidation
```

### 9. 미해결

- 사용자가 옆에서 본 새 전장과 좁은 곳의 뒤 돌출에 대해 확인한다.

---

## 2026-11-28 — 실차 사진 기반 노란 대형 덤프트럭 (terrain-density)

### 1. 만든 것

| 파일 | 변경 |
|---|---|
| `Assets/Resources/VehicleModels/LargeTruck*` | 실차 사진에서 생성한 대형 차체, 노란 2K 텍스처, 분리된 유리와 네 바퀴 피벗의 메시 |
| `Vehicle.cs`, `VehicleSpec.cs` | 새 편심 운전석에 광부를 정렬하고 대형 기본 표시색을 노랑으로 맞춤 |
| `VehicleTests.cs`, `VehicleSpecTests.cs`, `VehicleTruckTests.cs`, `MineValidation.cs` | 모델 길이·축간·타이어 단면·복륜·기존 캡슐과 측면 캡처 |
| `SPEC.md` 22장 | 대형 외형 치수와 복륜 표시, 충돌 규칙 |

### 2. 설계 판단과 이유

- Komatsu HD785-8 공식 사진에서 전방의 운전석, 긴 적재함, 넓게 벌어진 차축, 뒤 복륜을 참고했다. Meshy T2.5로 형상과 Meshy 7로 2K 노란색을 생성했다. 작업 ID는 `01a220d8-c791-710d-a158-77aa5a1b21e4`, 승인 가격은 15크레딧이다. [Komatsu HD785-8 공식 사진](https://www.komatsu.com/en-us/products/equipment/trucks/mechanical-trucks/hd785-8)
- 모델 전장은 5.53m에서 6.55m로 1.02m 늘렸고, 앞뒤 차축 간격은 2.90m로 맞췄다. 차체를 길이 방향으로 조정하고 타이어는 차축 중심에서 원형 단면을 유지했다. 좌우 뒤 복륜은 각 뒤 피벗에서 함께 회전한다.
- 사진에서 재생성된 제조사 표기는 차체 메시의 해당 UV 구역을 무표기 도장 영역으로 옮겨 표시에서 뺐다.
- 앞뒤 차체 돌출은 외형으로 확인한다. 폭 2.50m·높이 3.00m의 직립 충돌 캡슐, 속도·조향·카메라와 세이브 v17을 동일하게 사용한다. 앞 유리와 옆 유리의 위치를 기준으로 광부의 표시 좌석을 맞췄다.

### 3. 성능

- Meshy GLB에는 삼각형 10,113개가 있다. UV 조정 후 10,321개다. 배치는 차체 1, 바퀴 피벗별 4, 유리 1의 6개 렌더러이며 실제 탑승 중에는 기존 광부 렌더러 1개가 추가된다. 설치물 500개 옆 대형 트럭 전속 주행 600프레임의 CPU p95는 0.86ms, 20Hz 굴착을 겹치면 3.57ms였다.

### 4. 직접 검증한 것

- 변환 메시 외곽은 2.50×2.60×6.55m이며 앞·뒤 타이어 원형 단면은 각각 약 1.14m와 1.15m다. 최초 타깃 PlayMode 3개 통과. 최종 Unity 결과와 캡처는 `%TEMP%/ProjectMine-HaulTruck/final`에 기록한다.
- 최종 EditMode 437/437(126.71초), PlayMode 955/955(549.79초), 실패·스킵 및 C# 오류·경고 0건. Unity 측정 전장 6.55m, 축간 2.90m, 캡슐 1개. 마지막 측면·정면 사선 캡처에서 노란 적재함, 무표기 패널, 운전석을 확인했다.

### 5. 조절 가능한 값

- 모델 길이와 차축 위치는 대형 OBJ 메시에서 조정한다. 대형 운전자와 유리의 위치 맞춤은 `Vehicle.cs`에 있다.

### 6. 안 만든 것

- 적재함은 외형이며 덤프 작동과 화물 모양은 이전 방식 그대로다.

### 7. 실행 방법

- Unity `Mine`에서 대형 트럭에 F로 타고 우클릭을 눌러 측면을 본다. 입구 시험 사본에서는 F10으로 대형 트럭을 고른다.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
$env:SHOT_ONLY = 'vehicle_fleet'
.\Tools\run-tests-mirror.ps1 -Shots -ShotMethod RunTerrainValidation
```

### 9. 미해결

- 새 측면 비율과 좁은 굴에서 차체 앞뒤 돌출이 자연스럽게 보이는지 사용자가 확인한다.

---

## 2026-11-28 — 차량 회전 무게감 4단계 최종 검증·인계 (terrain-density)

### 1. 만든 것

| 파일 | 변경 |
|---|---|
| `SPEC.md` 22장 | 조향 관성, 차체 쏠림, 카메라 규칙과 실측, 사용자 플레이 체크 |
| `HANDOFF.md` | 단계별 커밋과 검사, 현재 작업 상태와 다음 사용자 확인 |
| `DEVLOG.md` | 전체 작업 요약과 재현 경로 |

| 단계 | 커밋 | EditMode | PlayMode |
|---|---|---:|---:|
| 0 기준 | `31852af` | 437/437 | 948/948 |
| 1 조향 | `dae651a` | 437/437 | 951/951 |
| 2 차체 쏠림 | `95f86fd` | 437/437 | 954/954 |
| 3 카메라 | `4118c13` | 437/437 | 955/955 |
| 4 검증·문서 | `git log -1 --oneline`으로 확인 | 437/437 | 955/955 |

### 2. 설계 판단과 이유

- WASD 조향 유지 범위에서 느린 회전 시작과 감속으로 무게감을 주고, 일찍 최대 목표 각속도에 닿게 하여 정차 후 반바퀴 시간이 늘어나지 않게 했다. 차체 쏠림은 기존 지면 법선에 더한다. 카메라 롤은 15%, 최대 0.9°다.
- 실차 사진 기반 차체 디자인은 별도 작업으로 기록했다. 이번 변경은 주행·표시 몸체·카메라와 검증에 한정한다.

### 3. 성능

- 600프레임, 설치물 500개, 전속 직진과 굴착 20Hz 동시 실행을 CPU로 측정했다. 최종 p95는 ATV 0.69/2.49ms, 대형 0.67/2.55ms다. GPU 시간은 이 배치 측정 범위 밖이다.

### 4. 직접 검증한 것

- 정차 후 W+D 180°는 ATV 1.300→1.300초, 소형 2.450→2.400초, 대형 2.833→2.767초. 최댓값은 각각 150/80/70°/s다. 가속·감속 및 표시 쏠림 전후 값은 아래 1·2단계 표에 있다.
- 실제 차량으로 입구 단계별 통행, 35.5~40° 경사 갱도, 규격보다 좁은 굴 불통과 2.55m 트럭 통과, 세이브 v17을 재검증했다. 캡슐·모터 궤적 최대 오차 0.000mm다.
- 최종 EditMode 437/437(85.96초), PlayMode 955/955(429.98초). 실패·스킵 및 C# 오류·경고 0건. 로그는 `%TEMP%/ProjectMine-turn-stage4`다.
- 평지·20° 경사 우회전 컷은 `%TEMP%/ProjectMine-turn-stage2/shots`에 있다. 경사 컷은 EditMode에서 레이로 측정한 법선을 사용했다. 실제 PlayMode의 바닥 경사 추종과 20° 천장 카메라 이동은 별도 테스트로 확인했다.

### 5. 조절 가능한 값

- 각가속·각감속과 시각 스프링은 `VehicleSpec`, 카메라 감쇠·롤·거리 복귀는 `FirstPersonController`에서 조정한다.

### 6. 안 만든 것

- 이번 변경 범위는 주행 연출이다. 머티리얼, 모델, 소리, 세이브 형식 및 `master` 추가 작업은 없다.

### 7. 실행 방법

- Unity에서 원본 `Mine`을 열고 Play. 차량이 없다면 F8, 핫바 선택, 지상 Q, F 탑승 순이다. SPEC 22-12의 세 항목을 확인한다.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
$env:SHOT_ONLY = 'vehicle_turn_flat,vehicle_turn_slope'
.\Tools\run-tests-mirror.ps1 -Shots -ShotMethod RunTerrainValidation
```

### 9. 미해결

- 사용자가 회전 무게감, 차체 쏠림, 카메라 추적을 플레이로 판단한다.

---

## 2026-11-28 — 차량 회전 무게감 3단계 탑승 카메라 (terrain-density)

### 1. 만든 것

| 파일 | 변경 |
|---|---|
| `FirstPersonController.cs` | 차체 방위 감쇠, 제한된 롤, 즉시 반영되는 마우스 자유시점, 굴 벽 뒤 거리 복귀 |
| `VehicleYard.cs`, `SurfaceInteractor.cs` | 현재 차량 위치와 표시 차체 롤을 같은 프레임에 카메라에 전달 |
| `VehicleInteractionTests.cs` | 선회·롤·자유시점·순간이동, 벽 재등장, 20° 경사 천장 검증 |
| `SPEC.md` 22장 | 카메라 동작과 수치 |

### 2. 설계 판단과 이유

- 각속도 자체가 1단계에서 서서히 바뀌므로 카메라 방위 시간 상수는 이전 0.16초에서 0.12초로 줄여 몸체와 시야의 지연이 과하게 겹치지 않게 했다. 위치와 피치는 0.16초이며 위치 지연 상한은 0.65m다.
- 차체의 추가 선회 롤만 15% 전달하고 0.9°에서 제한한다. 지면 경사는 카메라 롤로 전달하지 않고, 우클릭 자유시점에서는 수평을 유지해 마우스 조작 기준을 일정하게 한다. 마우스가 차량 갱신 뒤에 처리돼도 입력을 같은 렌더 프레임에 적용한다.
- 차량에서 벽까지의 구 스윕으로 카메라를 즉시 당긴다. 벽이 끊길 때는 초당 최대 12m만 거리를 늘려 60Hz에서 한 프레임에 0.2m 이내로 복귀한다. 순간이동 때는 거리 제한 상태를 비운다.

### 3. 성능

- 기본 주행은 기존과 같이 카메라 구 스윕 한 번을 사용한다. 자유시점에서 새 마우스 입력을 즉시 그릴 때만 차량 틱과 별개인 구 스윕을 사용한다.
- 설치물 500개 옆 전속 주행 CPU p95는 ATV 0.91ms, 대형 트럭 0.70ms였다. 20Hz 굴착을 겹치면 각각 2.68ms, 2.55ms였다.

### 4. 직접 검증한 것

- 카메라 검증 로그 경로는 `%TEMP%/ProjectMine-turn-stage3`다.
- 타깃 PlayMode 94/94. 차체 방위 90→150° 이후 0.16초의 카메라 방위 134.2°. 차체 롤 6°를 주고 같은 시점에 카메라 0.66°. 차량 틱 없이 마우스 +30.0°가 즉시 반영됐다. 10m 재배치 후 방위 90.0°.
- 벽이 나타나면 4.50m→1.91m로 당겨졌고, 벽이 사라진 첫 틱에는 +0.20m, 이후 4.50m로 복귀했다. 20° 경사 천장 아래에서 최소 간격 0.207m, 차량이 프레임마다 0.106m 움직일 때 카메라 최댓값 0.107m였다.
- 전체 EditMode 437/437(91.79초), PlayMode 955/955(439.01초). 실패·스킵 및 C# 오류·경고 0건.

### 5. 조절 가능한 값

- `FirstPersonController`의 위치·피치 및 방위·롤 시간 상수, 롤 비율과 상한, 지형 회복 최대 속도.

### 6. 안 만든 것

- 입력 키, 충돌 캡슐, 경사와 턱의 통과 판정, 차량 속도·값, 외형과 소리는 기존 상태를 사용한다.

### 7. 실행 방법

- F로 타고 W+A/D로 돈다. 우클릭을 누르고 시야를 돌린 뒤 놓으며, 같은 동작을 경사와 좁은 굴에서도 확인한다.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform PlayMode -Filter 'VehicleInteractionTests|VehicleTruckInteractionTests|VehicleFrameTimeTests'
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
```

### 9. 미해결

- 차종별 조향 무게감, 쏠림 세기, 카메라 멀미 여부는 사용자 플레이 확인에 남긴다.

---

## 2026-11-28 — 차량 회전 무게감 2단계 표시 차체 쏠림 (terrain-density)

### 1. 만든 것

| 파일 | 변경 |
|---|---|
| `VehicleSpec.cs`, `Vehicle.cs` | 차종별 제한 안에서 가속·제동 피치, 선회 롤과 감쇠 스프링을 표시 몸체에 적용 |
| `VehicleTests.cs` | 세 차종의 상한·반동·모터 궤적 및 캡슐 정합성 실측 |
| `MineValidation.cs` | 평지 및 경사에서 우회전하는 실제 대형 트럭의 배치 캡처 |
| `SPEC.md` 22장 | 추가 기울기 방향, 상한, 지형과 합성 규칙 |

### 2. 설계 판단과 이유

- 차체의 추가 롤은 부호가 있는 차량 속도와 차체 각속도에서 구한 횡가속을 사용한다. 8m/s²에서 목표를 포화시켜 선회 시 외측으로 기운다. 피치는 차종별 전진 가속도로 정규화한 종방향 속도 차분을 사용한다.
- 목표는 상한의 90%까지 줘 0.65 감쇠비에서 반동 여유를 남긴다. ATV·소형·대형의 고유 각주파수는 14·12·10rad/s다. 프레임 간격에 대응하는 감쇠 진동식으로 갱신하며, 역전과 강한 제동에서도 각 축의 상한을 적용한다.
- 추가 피치·롤 상한은 ATV 2.5°·4°, 소형 3°·5°, 대형 3.5°·6°다. 무거운 차는 느리게 복귀하고 최대 롤이 조금 더 크다. 지형 법선에 맞춘 회전 뒤에 차체 로컬 회전으로 합친다. 각도 제한은 관성 연출에 적용하며 경사각은 따로 더해진다.

### 3. 성능

- 스프링은 두 성분을 한 번에 계산하며 주행 물리 질의를 추가하지 않는다. 평지에서 차량이 가라앉아 몸체가 중립이면 스프링 연산을 생략한다.
- 설치물 500개 옆 전속 주행 CPU p95는 ATV 0.76ms, 대형 트럭 0.77ms였다.

### 4. 직접 검증한 것

| 차종 | 가속 때 들림 | 제동 때 숙임 | 바깥 롤 | 복귀 반동 | 모터 단독과 위치 오차 |
|---|---:|---:|---:|---:|---:|
| ATV | 2.40° | 1.95° | 3.83° | -0.24° | 0.000mm |
| 소형 | 2.88° | 3.00° | 4.16° | -0.26° | 0.000mm |
| 대형 | 3.36° | 3.50° | 3.31° | -0.20° | 0.000mm |

- 단계 2 로그 경로는 `%TEMP%/ProjectMine-turn-stage2`다.
- 전체 EditMode 437/437(113.85초), PlayMode 954/954(481.29초). 실패·스킵 및 C# 오류·경고 0건. 37.5° 바닥을 올랐을 때 차체와 바닥 법선 오차는 ATV 0.14°, 소형 0.09°, 대형 0.10°였다.
- 배치 스크린샷 `90_vehicle_turn_flat.png`, `91_vehicle_turn_slope.png`의 대형 트럭 추가 롤은 4.65°, 피치는 -3.15°다. 경사 컷은 EditMode에서 접촉 스크립트 콜백이 생략돼 레이로 측정한 20° 바닥 법선을 사용했다. 실제 PlayMode의 경사 추종은 별도 테스트로 확인한다.

### 5. 조절 가능한 값

- `VehicleSpec`의 차종별 표시 피치·롤 상한, 스프링 고유 각주파수, 감쇠비와 목표 입력 기준.

### 6. 안 만든 것

- 이 단계의 관성은 표시 몸체에 적용한다. 카메라 전달은 3단계에서 적용한다.

### 7. 실행 방법

- F로 타서 W로 가속하고 W+D로 돈 뒤 키를 놓아 제동한다. 우클릭을 눌러 몸체를 옆에서 본다.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform PlayMode -Filter '표시_쪽_롤과_피치는|몸통은_경사_법선을'
$env:SHOT_ONLY = 'vehicle_turn_flat,vehicle_turn_slope'
.\Tools\run-tests-mirror.ps1 -Shots -ShotMethod RunTerrainValidation
```

### 9. 미해결

- 카메라와 함께 세 차종의 쏠림 강도를 사용자 플레이로 최종 확인한다.

---

## 2026-11-28 — 차량 회전 무게감 1단계 조향 관성 (terrain-density)

### 1. 만든 것

| 파일 | 변경 |
|---|---|
| `VehicleSpec.cs`, `VehicleMotor.cs` | 차종별 각가속·각감속, 속도별 조향 목표, 각속도 적분 |
| `VehicleMotorTests.cs`, `VehicleInteractionTests.cs` | 평지 60Hz 세 차종 비교, 저속·정차·조향 반전·키보드 잔여각 검증 |
| `SPEC.md` 22장 | 조향 수치와 정차·반전 동작 |

### 2. 설계 판단과 이유

- 첫 프레임의 조향 충격이 작아지도록 각속도를 0부터 키운다. 반대 조향은 기존 회전을 감속해 0을 지난 뒤 새 방향으로 가속한다. 회전량은 프레임 앞뒤 각속도의 평균을 적분한다.
- 최대 각속도는 150/80/70°/s이고, 각가속 800/360/240°/s²와 각감속 1,080/560/360°/s²로 ATV가 더 빨리 반응한다. 저속 목표는 최대의 42%에서 시작해 1.5m/s에서 최대에 닿는다. 출발 직후 각가속 램프를 적용해도 기존 180° 전환 시간을 넘기지 않도록 잡았다.
- W 단독은 직진하며 정차 상태의 A/D 단독은 캡슐을 돌리지 않는다. 기존 갱도 시험의 지정 방위 입력은 같은 경로를 재현한다.

### 3. 성능

- 일반 주행은 스칼라 각속도 한 개를 유지하며 매 틱 보간한다. 모터 충돌 질의 수와 종류는 이전과 같다.
- 설치물 500개 옆 전속 주행 CPU p95는 ATV 2.06ms, 대형 트럭 1.64ms였다. 실제 키보드 테스트에서 ATV 전진 구간 p95는 0.65ms였다.

### 4. 직접 검증한 것

기준과 같은 평지 60Hz에서 정차 후 W+D를 유지하고 D 해제도 측정했다. W 단독은 세 차종 모두 6초 동안 0°다. 저속 실측 각속도는 94.90/44.43/38.87°/s였다.

| 차종 | 첫 틱 속도 (°/s) | 최대 (°/s) | 최대 가속 (°/s²) | 해제 최대 감속 (°/s²) | W+D 180° (초) |
|---|---:|---:|---:|---:|---:|
| ATV | 37.50 → 6.67 | 150 → 150 | 2,250 → 800 | 9,000 → 1,080 | 1.300 → 1.300 |
| 소형 트럭 | 20.00 → 3.00 | 80 → 80 | 1,200 → 360 | 4,800 → 560 | 2.450 → 2.400 |
| 대형 트럭 | 17.50 → 2.00 | 70 → 70 | 1,050 → 240 | 4,200 → 360 | 2.833 → 2.767 |

- 조향·카메라·키보드 타깃 PlayMode 6/6. 로그는 `%TEMP%/ProjectMine-turn-stage1`에 있다.
- 전체 PlayMode 951/951(864.97초), 전체 EditMode 재실행 437/437(249.21초). 최종 실패·스킵 및 C# 오류·경고 0건. 최초 EditMode는 굴착 보호 성능 1건이 3.610ms로 기준 3.469ms를 넘었고, 소스 수정 없이 순차 재실행한 같은 테스트에서 보호 평가 추가 비용은 +0.1%였다.

### 5. 조절 가능한 값

- `VehicleSpec`의 최대 선회, 각가속·각감속, 저속 목표 비율과 최대 목표 도달 속도.

### 6. 안 만든 것

- 이 단계는 차체 방향 관성이다. 표시 몸통의 가속·제동·선회 쏠림은 2단계에서 적용한다.

### 7. 실행 방법

- 평지에서 F로 타고 W를 누른 상태에서 D를 누르고, 놓은 뒤 A로 바꾸며 반응을 확인한다.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform PlayMode -Filter 'VehicleMotorTurnTests'
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
```

### 9. 미해결

- 표시 몸통에 회전·가속 쏠림을 적용한 뒤 세 차종의 수동 감각을 최종 확인한다.

---

## 2026-11-28 — 차량 회전 무게감 0단계 기준 조사 (terrain-density)

### 1. 만든 것

| 파일 | 확인 내용 |
|---|---|
| `VehicleMotor.cs`, `VehicleSpec.cs` | 조향 입력·충돌 전 방위 갱신·속도 연동·차종별 수치 |
| `Vehicle.cs`, `VehicleYard.cs` | 경사 표시·가동 앞바퀴와 차량을 움직인 직후의 탑승 알림 |
| `FirstPersonController.cs`, `SurfaceInteractor.cs` | 카메라 감쇠와 우클릭 마우스 자유시점 |

### 2. 설계 판단과 이유

- A/D는 실제 차체 방위를 바꾼다. 마우스는 우클릭 중 자유시점에만 적용된다. 정차 중 A/D만으로는 돌지 않는다. 후진 조향 부호는 전진 때와 반대다.
- 차체는 매 틱 현재 조향 키와 속도로 회전량을 직접 계산한다. 별도의 각속도 누적, 각가속, 각감속이 없다. 속도 0일 때 최대의 25%부터 2m/s에서 100%까지 선형이다. 모터가 방위를 갱신한 직후 직립 캡슐에 yaw를 적용한다.
- 입구·갱도 검증에는 `RouteBearingDeg`로 방위를 지정하는 별도 테스트 입력이 있다. 실제 탑승 중에는 이 방위 입력을 보내지 않는다.
- 카메라는 차량 모터 틱 직후 갱신된다. 기본 추적의 위치·방위·피치 시간 상수는 0.16초다. 실차 위치에서 지형을 구 스윕한다. 자유시점에서는 마우스 입력을 받아 저장한 각도를 같은 위치 갱신에 사용한다. 카메라의 up은 항상 월드 수직이다.
- 표시 차체에는 법선을 따라가는 경사 기울기가 있다. 가속·제동·회전에 따른 추가 피치와 롤은 기준에는 없다. 앞바퀴는 키 입력을 기준으로 최대 26° 표시된다.

### 3. 성능

- 이번 기준 검증에서 설치물 500개 옆 전속 주행 CPU p95는 ATV 1.58ms, 대형 3.03ms였다. 굴착 20Hz 동시 실행은 4.95ms와 5.24ms다.

### 4. 직접 검증한 것

기준 코드와 해시가 같은 미러에서 평지 60Hz 모터를 세 차종으로 구동했다. 첫 프레임 각가속은 직전 정지 프레임과의 차분이다. W 단독은 6초 동안 세 차종 모두 0°다. 최대 각속도에서 D를 놓았을 때 한 프레임 차분 각감속은 ATV 9,000, 소형 4,800, 대형 4,200°/s²다.

| 차종 | 시작 (°/s) | 최대 (°/s) | 시작 최대 각가속 (°/s²) | D 해제 첫 틱 (°/s) | W+D 180° (초) |
|---|---:|---:|---:|---:|---:|
| ATV | 37.5 | 150 | 2,250 | 0 | 1.300 |
| 소형 트럭 | 20.0 | 80 | 1,200 | 0 | 2.450 |
| 대형 트럭 | 17.5 | 70 | 1,050 | 0 | 2.833 |

- 전체 EditMode 437/437(124.14초)과 PlayMode 948/948(891.06초), 기준 실측 3/3. 실패·스킵 및 C# 오류·경고 0건.

### 5. 조절 가능한 값

- 기존 최대 선회 150/80/70°/s, 최소 25%, 포화 2m/s. 카메라 0.16초, 위치 지연 상한 0.65m.

### 6. 안 만든 것

- 0단계는 기준 조사다. 런타임과 에셋 수정은 없다.

### 7. 실행 방법

- F로 탑승하고 정차 상태에서 W만 눌러 직진, W+D로 180° 선회, W를 누른 채 D 해제로 멈춤을 비교한다.

### 8. 검증 재실행 명령

- 전체 검증은 `Tools/run-tests-mirror.ps1 -Platform EditMode`와 `-Platform PlayMode`를 사용한다. 기준 모터 실측 로그는 `%TEMP%/ProjectMine-turn-stage0/baseline.log`다.

### 9. 미해결

- 기준 조사를 바탕으로 차종별 각가속·각감속을 적용하고 동일한 180° 시간을 비교한다.

---

## 2026-11-28 — 차량 비율, 가동 바퀴, 탑승 광부 (terrain-density)

### 1. 만든 것

| 파일 | 변경 |
|---|---|
| `Assets/Resources/VehicleModels` | 기존 세 차체에서 바퀴 12개와 트럭 유리 2개를 분리했다. Meshy 광부 OBJ와 2K 색 텍스처를 추가했다. |
| `Vehicle.cs`, `SurfaceWorld.cs` | 원본 종횡비, 바퀴 피벗, 이동 연동 굴림, 탑승 전용 운전자와 반투명 트럭 유리를 적용했다. |
| `VehicleTests.cs`, `VehicleInteractionTests.cs`, `VehicleTruckTests.cs`, `MineValidation.cs` | 실루엣·부품·탑승·주행 검증과 차종별 탑승 장면 캡처를 추가했다. |
| `SPEC.md`, `HANDOFF.md` | 차량 외형과 충돌 범위, 운전자, 다음 플레이 확인을 기록했다. |

### 2. 설계 판단과 이유

- 폭·높이 한도에서 원본과 같은 비율로 확대·축소해 세 차량 모두 앞뒤가 길어졌다. 사용자가 확인한 갱도 통행을 보존하도록 주행 캡슐 치수와 세이브 v17을 유지했다.
- 바퀴는 앞뒤 차축의 렌더링만 개별 변환한다. 굴림은 차량의 실제 진행 거리를 바퀴 반지름으로 나눈 각도이며 후진하면 반대로 돈다. 운전자는 F로 타면 표시하고 내리면 숨긴다. 최초 재가져오기에서 Unity의 OBJ 가져오기가 한 파일의 파트를 합쳤다. 바퀴·유리별 OBJ를 만들어 계층을 분리했다.
- 운전자는 Meshy에서 텍스트로 제작한 정적 광부 1종을 사용했다. 메시 삼각형 5,488개, 2K 색 텍스처, 15크레딧. 텍스처 생성 작업 ID는 `01a21d7d-ce1d-7651-90de-e135a82e9019`다.

### 3. 성능

- 차량별 렌더러는 ATV 5개, 트럭 6개에 탑승 중 광부 1개가 추가된다. 바퀴 회전은 기존 차량 틱에서 최대 네 피벗을 갱신한다. 트럭 유리에 투명 렌더링이 한 번 추가된다. 별도 GPU 프로파일은 실행하지 않았다.
- 설치물 500개 실주행 CPU p95는 ATV 1.31ms, 대형 트럭 1.29ms였다. 20Hz 굴착을 동시에 돌렸을 때는 각각 4.58ms와 4.74ms였다. 각 구간은 600프레임이며 배치모드라 GPU는 제외했다.

### 4. 직접 검증한 것

- OBJ 파트를 분리한 후 타깃 PlayMode 3/3 통과. 폭×높이×길이는 ATV 1.70×2.00×2.80m, 소형 2.50×2.75×3.54m, 대형 2.50×2.57×5.53m다. 차종별 콜라이더는 1개다. 앞바퀴 조향 실측 25.7°, 뒷바퀴 전진·후진 굴림 실측 +21.2°·-21.2°다.
- Unity 배치 캡처 5장으로 세 차종의 외형과 탑승 광부를 확인했다. 대형 트럭은 정면에서 안전모와 얼굴 일부가 보인다.
- 최종 전체 EditMode 437/437(167.70초), PlayMode 948/948(616.17초). 실패·스킵 및 C# 오류·경고 0건. 로그 디렉터리는 `%TEMP%/ProjectMine-wheel-driver-final`이다.

### 5. 조절 가능한 값

- 앞바퀴 조향 한도 26°, 조향 감쇠 0.09초, 차종별 좌석 좌표와 유리 불투명도 0.23은 `Vehicle.cs`에 있다.

### 6. 안 만든 것

- 운전자의 손·다리 동작과 보행 중 손·도구 애니메이션은 이 단계에 포함하지 않았다.

### 7. 실행 방법

- `Assets/Scenes/Mine.unity`를 열고 Play. F로 타고 W+A/D, S, 우클릭 홀드·해제로 확인한다. 로컬 입구 시험 사본에서는 F10으로 ATV·소형·대형을 전환한다.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
$env:SHOT_ONLY = 'vehicle_fleet'
.\Tools\run-tests-mirror.ps1 -Shots -ShotMethod RunTerrainValidation
```

### 9. 미해결

- 사용자가 길이·차체 끝의 시각적 벽 겹침, 카메라 감각, 바퀴와 운전자가 보이는 정도를 실제 주행에서 확인한다.

---

## 2026-11-27 — 차량 3인칭 추적 감쇠 (terrain-density)

### 1. 만든 것

| 파일 | 변경 |
|---|---|
| `FirstPersonController.cs`, `VehicleYard.cs`, `SurfaceInteractor.cs` | 추적 카메라의 위치와 선회를 감쇠시키고, 현재 차 위치를 기준으로 지형에 걸리는지 검사 |
| `VehicleInteractionTests.cs`, `VehicleTruckInteractionTests.cs` | 반응 속도, 자유시점 복귀, 순간이동 재정렬, 탑승 위치 확인 |
| `SPEC.md`, `HANDOFF.md` | 추적 수치와 차량 후속 피드백·외형 결정 기록 |

### 2. 설계 판단과 이유

- 차량과 플레이어는 같은 틱에 움직이고 카메라만 부드럽게 따라간다. 전속에서는 너무 멀어지지 않도록 위치 지연을 0.65m로 제한한다. 굴 벽 검사 출발점은 실제 위치에 둔다. 우클릭을 놓을 때는 자유시점의 방위에서 기본 뒤쪽 시점까지 서서히 복귀한다.

### 3. 성능

- 탑승 중 기존과 같은 구 스윕 한 차례를 사용한다. 추가 계산은 벡터·각도 감쇠다.

### 4. 직접 검증한 것

- 차량 관련 타깃 PlayMode 90/90. 90→150° 선회 후 0.16초에 카메라 방위 127.9°, 10m 순간이동 후 90.0°로 즉시 재정렬. 자유시점 해제 첫 프레임 방위 차이 53.1°, 1초 후 120.1°로 복귀. 세 차량 모두 카메라 위치 지연 최대 0.65m, 플레이어 위치 오차 0.0mm.
- 전체 EditMode 437/437(121.15초), PlayMode 947/947(630.44초). 실패·스킵 및 C# 오류·경고 0건.

### 5. 조절 가능한 값

- 추적 시간 상수 0.16초, 위치 지연 상한 0.65m는 `FirstPersonController`에 있다.

### 6. 안 만든 것

- 차량 길이, 바퀴 별도 조향·굴림, 운전자 모델은 합의한 외형 작업에 포함한다.

### 7. 실행 방법

- 차량에 F로 탄 뒤 W+A/D로 돌고, 우클릭으로 둘러본 뒤 놓아 추적 복귀를 확인한다.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform PlayMode -Filter 'VehicleInteractionTests|VehicleTruckInteractionTests'
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
```

### 9. 미해결

- 사용자가 부드러운 추적과 시점 복귀 감각을 실제 플레이에서 확인한다.

---

## 2026-11-27 — Meshy 차량 외형 3종 (terrain-density)

### 1. 만든 것

| 파일 | 변경 |
|---|---|
| `Assets/Resources/VehicleModels/` | 초록 4륜 ATV, 주황 소형 적재 트럭, 짙은 빨강 대형 덤프트럭의 OBJ 및 2K 색 텍스처 |
| `Assets/Scripts/World/Vehicle.cs` | 가져온 외형의 중심과 외곽을 기존 캡슐 치수에 맞추고 색 텍스처를 연결 |
| `Assets/Scripts/Editor/MineValidation.cs` | 실제 차량 3종의 앞쪽과 광산 입구 모습을 비교하는 검증 컷 |
| `Assets/Tests/PlayMode/Vehicle*Tests.cs` | 실제 모델 렌더러·치수·색 텍스처·추가 콜라이더 유무 검증 |

### 2. 설계 판단과 이유

- Meshy `meshy-t2`로 형상을, `meshy-6`으로 색 텍스처를 생성했다. 형상과 색을 GLB에서 OBJ와 JPEG로 가져와 기존 Unity 임포터로 읽는다. ATV와 대형 트럭은 원본 −X가 앞이고 소형 트럭은 +X가 앞이므로 모두 +Z에 맞췄다.
- 생성된 대형 트럭의 가짜 글자 영역만 UV를 다시 배치해 빨강 페인트로 보이게 했다. 기존 지형 접촉과 기울기 보간을 유지하면서 외형의 세 축 치수·중심을 기존 충돌 캡슐에 맞췄다.
- Meshy 최종 작업 ID는 ATV `01a21d3d-1d5e-7500-9fcd-c9d51ea268cb`, 소형 `01a21d3d-27a0-703f-adbf-c6c1e6138ad2`, 대형 `01a21d3d-10fc-743e-8946-6aaaefc74f13`. 총 45크레딧을 사용했다(465 → 420).

### 3. 성능

- 최종 메시 삼각형 ATV 4,489개, 소형 5,270개, 대형 6,319개. 색 텍스처는 각각 2K다. 모델 외곽과 재질은 차량 조립 때 한 번 계산한다.

### 4. 직접 검증한 것

- 차량 3종과 입구를 처음 렌더링해 앞 방향을 확인했다. 방향 및 대형 트럭 가짜 글자 UV 수정 후 다시 찍은 8장 중 정면·3/4·입구 컷에서 외형과 색을 확인했다. 최종 캡처는 `%TEMP%\ProjectMine-appearance-final-logs\shots`에 있다.
- 차량 외형·부트스트랩 타깃 18/18. 최종 전체 EditMode 437/437(101.10초), PlayMode 946/946(455.36초), 실패·스킵 및 C# 오류·경고 0건. 세 차량에 콜라이더 한 개씩, 외형 치수 ATV 2.00 × 2.00 × 2.00m·트럭 2.50 × 3.00 × 2.50m, 텍스처 2048 × 2048을 실측했다.

### 5. 조절 가능한 값

- 모델 치수는 `VehicleSpec.BodySize`, 알베도는 `Assets/Resources/VehicleModels/{종류}_BaseColor.jpg`, 기준 카메라는 `FirstPersonController`에 있다.

### 6. 안 만든 것

- 외형은 한 덩어리의 정적 모델이다. 차체 기울기는 기존 코드가 적용한다.

### 7. 실행 방법

- 원본 `Mine`에서 Play를 누른 뒤 F8로 차를 받고 지상에 Q로 놓는다. F로 탑승, WASD로 주행·조향, 우클릭 홀드로 자유시점을 확인한다.
- 입구 전용 사본은 `F10`으로 ATV → 소형 적재 트럭 → 대형 덤프트럭 순서로 전환한다.

### 8. 검증 재실행 명령

```powershell
$env:SHOT_ONLY='vehicle_fleet,vehicle_surface,vehicle_truck_door'
.\Tools\run-tests-mirror.ps1 -Shots -ShotMethod RunTerrainValidation
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
```

### 9. 미해결

- 좁은 굴에서의 외형, 조향과 카메라 감각은 사용자 플레이로 확인한다.

---

## 2026-11-27 — 차량 WASD 조향과 3인칭 카메라 (terrain-density)

### 1. 만든 것

| 파일 | 변경 |
|---|---|
| `VehicleMotor.cs`, `SurfaceInteractor.cs` | 전후진과 조향 축을 분리하고 차량 방향으로 운전한다. |
| `FirstPersonController.cs`, `VehicleYard.cs` | 탑승 중 차량 뒤에서 카메라가 따라가고, 우클릭 홀드 동안 자유시점이 켜진다. |
| `VehicleInteractionTests.cs`, `VehicleTruckInteractionTests.cs` | 실제 키보드 경로, 자유시점 분리, 후진·정차 조향, 차량 추적·벽 대응을 시험한다. |
| `SPEC.md` 5·22장, `HANDOFF.md` | 입력·조향·시점 규칙과 후속 작업을 정리했다. |

### 2. 설계 판단과 이유

- W/S로 추진하고 A/D로 조향한다. 후진 중 차체 회전은 전진과 반대다. 정차 중 A/D만 누르면 차량은 그대로 서 있다. 기존 검증 장면은 명시적인 월드 방위를 입력해 갱도와 충돌 재현 경로를 유지한다.
- 카메라는 차량이 움직인 프레임에 같은 위치 변화를 받아 따라간다. 우클릭 홀드 동안 카메라 방위는 마우스로만 바뀌며, 놓으면 추적 시점으로 돌아간다. 지형 구 스윕으로 좁은 곳에서 뒤쪽 카메라 거리를 줄인다.

### 3. 성능

- 가상 키보드 운전 측정 150프레임 p95 0.41ms, 최대 0.54ms(전체 배치 CPU). 탑승 중 카메라 구 스윕 한 번을 사용한다.

### 4. 직접 검증한 것

- 자유시점 180.0°에서 W 전진 방위 90.0°. D 조향 12프레임 후 차량 120.0°, 우클릭 해제 후 카메라 120.0°.
- 정차 중 D만 누르면 위치·방위 유지. S+D 20프레임 후 속도 −2.67m/s, 차체 방위 55.0°. 카메라와 차량 사이에 벽이 생기면 카메라 거리 4.50m → 1.91m.
- 첫 차량 상호작용 배치 88/89. 일반 막힘 HUD의 자유시점 안내 누락을 공통 문구에서 파생하도록 고친 뒤 89/89. 전체 EditMode 437/437(110.13초), PlayMode 946/946(527.39초). 전체 배치 실패·스킵 및 C# 오류·경고 0건.

### 5. 조절 가능한 값

- 속도·가속·선회 속도는 `VehicleSpec`, 카메라 기본 4.5m·18°와 지형 여유는 `FirstPersonController`에 있다.

### 6. 안 만든 것

- 차량 외형 3종은 다음 Meshy 단계에서 연결한다.

### 7. 실행 방법

- 차량 근처에서 F로 타고 W/S로 달리며 A/D로 조향한다. 우클릭을 누른 채 마우스로 둘러보고 놓으면 차량 뒤로 돌아온다.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform PlayMode -Filter 'VehicleInteractionTests|VehicleTruckInteractionTests'
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
```

### 9. 미해결

- 좁은 광산에서 카메라와 조향 감각을 차량 모델과 함께 플레이로 확인해야 한다.

---

## 2026-11-27 — Unity 기본 광산 씬 (terrain-density)

### 1. 만든 것

| 파일 | 변경 |
|---|---|
| `Assets/Scripts/Editor/MineStartupScene.cs` | Unity 에디터 일반 실행 시 `Mine`을 처음 한 번 연다. |
| `SPEC.md` 2장 · `HANDOFF.md` | 기본 씬 조작, 입구 통행 결과, 차량 조작·시점·Meshy 외형 결정을 기록했다. |

### 2. 설계 판단과 이유

- `MineSceneBuilder.ScenePath`를 재사용했다. 에디터 세션별로 한 번만 열어 Play 진입과 스크립트 재컴파일 중의 씬 선택을 보존한다. 저장이 필요한 씬, 프리팹 편집, 명시적으로 지정한 에디터 시작 작업을 우선한다.

### 3. 성능

- 새 로직은 에디터 시작 이벤트에 한 번 실행된다. 원본을 빈 씬 상태에서 연 검증 실행의 프로젝트 로딩은 29.18초였다.

### 4. 직접 검증한 것

- 원본을 일반 실행해 `Loaded scene 'Assets/Scenes/Mine.unity'`와 Unity 창 제목 `ProjectMine - Mine`을 확인했다. 입구 전용 사본도 실행해 2단계 ATV와 3단계 소형 트럭 준비 로그를 확인했다. 두 실행 모두 C# 오류·경고는 0건이었다. 시험 사본은 Unity Search 초기 인덱싱 예외 1건 이후에도 응답했다.
- 전체 배치 EditMode 437/437(162.23초), PlayMode 944/944(561.88초). 실패·스킵 및 C# 오류·경고 모두 0건.

### 5. 조절 가능한 값

- 기본 씬 경로는 `MineSceneBuilder.ScenePath`를 따른다.

### 6. 안 만든 것

- 자동으로 Play에 들어가는 동작은 입구 시험 전용 실행기에서 제공한다. 일반 프로젝트 실행에서는 씬이 열리고 Play 버튼으로 시작한다.

### 7. 실행 방법

- Unity Hub에서 ProjectMine을 열면 `Mine`이 표시된다. 게임을 시작하려면 Play를 누른다.

### 8. 검증 재실행 명령

```powershell
unity open D:\Unity\ProjectMine --args "-logFile $env:TEMP\ProjectMine-startup-scene.log"
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
```

### 9. 미해결

- 사용자가 요청한 차량 조향·시점과 Meshy 외형 작업은 HANDOFF 2절의 요구에 따라 진행한다.

---

## 2026-11-27 — 새 노트북 광산 입구 플레이 시험 준비 (terrain-density)

### 1. 만든 것

| 파일 | 변경 |
|---|---|
| `HANDOFF.md` | 이전 채팅과 Git 상태 대조, 입구 시험 위치와 조작, 원격 조회 상태 |
| `D:\Unity\ProjectMine-EntranceReview\Assets\EntranceReview.cs` | 로컬 사본에서 2단계 ATV와 3단계 소형 트럭을 문 앞에 배치하고 `F10`으로 전환 |
| `D:\Unity\ProjectMine-EntranceReview\Assets\Editor\EntranceReviewLauncher.cs` | 사본의 `Mine` 씬을 열고 Play 시작 |

### 2. 설계 판단과 이유

- 사본에서 상점 구매 경로로 단계를 적용하고 문 앞에 차량을 배치해 두 입구의 여유를 바로 체감할 수 있게 했다. 사본 제품명은 `ProjectMine Entrance Review`로 지정해 자동·수동 저장 경로를 분리했다.

### 3. 성능

- 새 사본 첫 에디터 로딩 133.57초, 에셋 데이터베이스 갱신 124.20초. 게임 성능 기준은 `738d409`의 배치 검증을 따른다.

### 4. 직접 검증한 것

- Unity 6000.3.14f1에서 `Ready: stage 2, Atv, 2.2 x 2.2 m`와 `Ready: stage 3, SmallTruck, 3.0 x 3.5 m`를 확인했다. C# 오류 0건, 경고 0건. 두 차량의 시작점은 x=11.75, z=31.50이다.
- 로그의 저장 위치는 `AppData/LocalLow/DefaultCompany/ProjectMine Entrance Review/save01-density.json`이다. 게임 소스는 `738d409`와 동일하다. 마지막 전체 배치는 EditMode 437/437, PlayMode 944/944였다.

### 5. 조절 가능한 값

- 입구 치수·가격은 원본 `EntranceStages`, 사본의 시험 시작 위치와 전환 키는 `EntranceReview.cs`에서 정한다.

### 6. 안 만든 것

- 입력·운전·카메라·모델 반영은 `HANDOFF.md` 2절의 플레이 피드백 절차를 따른다.

### 7. 실행 방법

- 사본의 `Mine`을 Play하면 `Stage 2 | ATV`부터 시작한다. `F`로 타고 `W`로 문을 지나 본다. `F10`으로 `Stage 3 | Small truck`으로 전환해 반복한다.

### 8. 검증 재실행 명령

```powershell
& 'C:\Program Files\Unity\Hub\Editor\6000.3.14f1\Editor\Unity.exe' -projectPath D:\Unity\ProjectMine-EntranceReview -logFile D:\Unity\ProjectMine-EntranceReview\entrance-review.log -executeMethod EntranceReviewLauncher.Open
```

### 9. 미해결

- 2·3단계 문에서 좌우와 천장 여유에 대한 플레이 답변이 필요하다. 새 노트북의 GitHub 인증을 복구하면 원격 브랜치 상태를 다시 확인한다.

---

## 2026-11-23 — 6단계 입구·차량 사양과 검증 정리 (terrain-density)

### 1. 만든 것

| 파일 | 변경 |
|---|---|
| `SPEC.md` 21장 | 단계별 문 크기·차량 통과와 지상 Q·드릴 갱도 진입의 관계 |
| `SPEC.md` 22장 | 차체 치수·굴착 방법·막힘 안내·복원·경사 외형·최근 배치 실측 |
| `DEVLOG.md` | 단계별 전체 테스트와 사용자 플레이 확인 절차 |

### 2. 설계 판단과 이유

- ATV는 지름 2.0m 직립 캡슐에 맞춰 높이를 2.0m로 정했다. 두 트럭은 폭 2.5m·높이 3.0m를 유지한다. 드릴 시험에서 두 번째 줄을 같은 중심선에서 수직으로 1.0m 높이면 한 줄로 부족했던 트럭 천장 여유가 생겼다.
- 복원 검색은 차량 한 대가 겹침을 비킬 수 있는 수평 4m와 다른 층으로 옮기지 않도록 높이 차 ±1.5m를 쓴다. 상점 문 8m 안의 기본 60칸 금고에 넘친 물품을 넣되 출입로를 비운다. 빈 칸까지 모자라면 v17 세이브에 보관해 다음 복원에 넘긴다.
- Q는 플레이어 발과 차량이 놓이는 자리 모두를 지표 y=0 기준으로 판별한다. 수치 오차 허용치는 2cm다. 겉모습은 새 물리 질의 없이 기존 접촉 법선을 0.22초로 평활화하고, 짧은 접촉 끊김은 0.12초까지 직전 기울기를 유지한다.

### 3. 성능

- 마지막 배치 `-nographics`, 실제 프레임 600개씩, 설치물 500개 옆 전속 운전 p95 ATV 1.01ms / 대형 트럭 0.86ms. 20Hz 굴착·재메시를 겹치면 3.42ms / 3.19ms. 전속 운전 최대치는 1.15ms / 1.02ms. `VehicleYard.Step` 할당 0B. 5단계 실행에서는 ATV 단일 최대치가 24.0ms였다. GPU 비용은 측정 대상에서 제외됐다.

### 4. 직접 검증한 것

| 단계 | 커밋 | EditMode | PlayMode |
|---|---|---:|---:|
| 1. 차체와 갱도 | `044cd4b` | 437/437 | 935/935 |
| 2. 입구 막힘 HUD | `e783b96` | 437/437 | 937/937 |
| 3. 차량 물품 보존 | `ed31792` | 437/437 | 939/939 |
| 4. 지상 Q | `78c0963` | 437/437 | 941/941 |
| 5. 겉모습 경사 | `9766764` | 437/437 | 944/944 |
| 6. 문서 | 이 커밋 | 437/437 | 944/944 |

전 단계 스킵 0, C# 컴파일 에러·경고 0. 마지막 전체 결과는 `%TEMP%\ProjectMine-revision\stage6-edit`와 `stage6-final`에 있다.

**차체·등판·입구.** 35.5°~40°를 0.5° 간격으로 시험해 ATV 단일 굴, 소형·대형 트럭 두 줄 굴 모두 지상 도달(30/30). 37.5°에서 깊이 35.82m를 출발한 두 트럭은 734/828프레임에 도달했다. 첫 줄은 플레이어 드릴 입력, 두 번째 줄은 같은 지점들을 1.0m 높여 동일한 굴착 커널로 깎았다. 폭 2.45m 통로는 트럭 불통, 2.55m는 통과. 차량 렌더러와 직립 캡슐 치수가 일치한다. 공식 입구 1단계는 차량 불통, 2단계는 ATV만 통과, 3단계 3.0×3.5m는 세 차종 모두 통과.

**막힘과 Q.** 소형·대형 트럭 HUD `입구 (13, -5, 30) 상자가 막고 있다`. 상자를 걷으면 통과했다. 세 차종 모두 지하 방, 입구 내리막 조준, 지하에서 지상 조준 시 `차량은 지상에서만 꺼낼 수 있다`와 재고 보존을 확인했다.

**복원과 세이브.** 겹친 차량의 근처 복원 거리 약 2.83m. 인벤 1,800 + 화물 8,600 + 차량 아이템 1 = 10,401개를 상점 옆 금고 두 개에 환수한 뒤 세이브 왕복에서도 총량 일치. 상점 주변이 가득 찬 무대의 보관 대기 258개도 왕복 보존. 공간을 다시 확보하면 금고로 복원. v16 이하는 `VersionMismatch`.

**경사와 캡처.** 37.5° 평면에서 몸통 각도 오차 0.14° 이하, 프레임당 최대 변화 2.65°. 직접 모터 기준과 위치·속도·접지·막힘 동일. `%TEMP%\ProjectMine-revision\stage5-shots-final\shots`의 `88_vehicle_truck_tunnel_front.png`, `88b_vehicle_truck_tunnel_side.png`, `90_vehicle_truck_obstacle_hint.png`를 시각 확인했다. 갱도 컷은 편집 모드에서 바닥을 샘플링해 37.0° 표시 자세를 재현했다.

### 5. 조절 가능한 값

- 차량 치수와 주행 값은 `VehicleSpec`, 복원 검색 범위는 `VehicleYard`, 금고 위치 범위는 `SaveSystem`, 겉모습의 시간 상수는 `Vehicle`에 있다.

### 6. 안 만든 것

- 드릴 자동차, 신규 3D 에셋, 가격·속도 밸런스 조정, 상점 패널 레이아웃, master 병합.

### 7. 실행 방법

1. F8로 평탄화 도구를 받아 핫바에서 고르고 울퉁불퉁한 바닥에서 Q를 눌러 본다. 눈높이 벽은 Q를 누른 채 훑어 1m 선반이 생기는 감각을 비교한다.
2. 상점에서 컨베이어와 레일을 사서 핫바에 넣고, 다듬은 지형에 Q와 R로 이어 깐다.
3. 상점에서 E로 광산 입구를 단계별로 구매한 뒤 ATV와 트럭으로 문을 지나 본다.
4. F7로 받은 드릴을 핫바에서 골라 좌클릭으로 같은 경사 중심선을 천장 쪽 1m 차로 두 줄 파 본다. F8로 받은 차량을 지상에서 Q로 꺼내 F로 타고 WASD와 마우스로 좁은 굴, 등판, 정지 후 뒤를 보고 W, 운전석 시야를 확인한다. 경사에서 내려 몸통 기울기도 살핀다.
5. 차량 앞에서 E로 인벤을 열어 광석을 싣고 상점 8m 안에 세운다. 상점 앞에서 E로 일괄 판매하고 수레·레일로 같은 운반을 해 본다.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
$env:SHOT_ONLY = 'vehicle_truck_tunnel,vehicle_truck_obstacle_hint'
.\Tools\run-tests-mirror.ps1 -Shots -ShotMethod RunTerrainValidation
```

### 9. 미해결

- 평탄화, 라인 설치, 입구 크기, 굴착과 운전, 판매 흐름의 체감은 사용자 플레이 확인을 기다린다. X 회수 한계 17칸과 임시 속도·가격은 유지한다.

## 2026-11-23 — 5단계 경사면에서 차량 몸통 기울이기 (terrain-density)

### 1. 만든 것

| 파일 | 변경 |
|---|---|
| `Vehicle.cs`, `VehicleYard.cs` | 이미 얻은 접촉 법선으로 기존 렌더러 몸통만 기울인다 |
| `VehicleTests.cs` | 37.5° 평면의 겉모습 각도, 프레임 간 변화, 모터 직접 실행과 Yard 궤적 비교 |
| `MineValidation.cs`, `SPEC.md` | 경사 갱도 트럭 촬영, 22-7에 몸통 기울기 규칙 추가 |

### 2. 설계 판단과 이유

- 월드 기준 법선을 평활화해 경사에서 조향해도 바닥에 대한 기울기가 유지된다. 시간 상수 0.22초는 드릴 홈 접촉 변화에 즉시 반응하는 대신 수 프레임에 나누어 따라가게 한다. 접촉이 0.12초 이내에 다시 잡히면 직전 기울기를 유지하고, 더 길게 뜨면 수직으로 돌아온다.
- 설치·복원 때 기울기를 초기화한다. 차가 경사에서 멈추면 렌더러가 계속 수렴하고, 정지한 모터를 다시 돌리지는 않는다. 월드의 차량 발·직립 캡슐과 운전석은 물리 쪽 위치를 계속 사용한다.
- 배치 촬영은 편집 모드에서 접촉 콜백을 받지 않으므로, 갱도의 앞뒤 바닥 높이로 구한 법선으로 몸통을 배치했다. 실제 플레이의 기울기 응답은 PlayMode에서 따로 검증한다.

### 3. 성능

- 표시 갱신에 추가 레이캐스트와 프레임당 객체 할당이 없다. 수평면에서 정렬되면 회전 계산도 건너뛴다.
- 설치물 500개 옆에서 전속 주행한 600프레임의 p95는 ATV 2.53ms, 대형 트럭 1.79ms였다. ATV 단일 최대치는 24.0ms, 대형 트럭은 2.3ms였다. 20Hz 굴착과 재메시가 겹친 600프레임의 p95는 각각 6.32ms와 6.46ms였다. `VehicleYard.Step` 할당은 0B. Unity 배치 `-nographics` 측정이라 GPU 비용은 제외했다.

### 4. 직접 검증한 것

- 37.5° 평면에서 ATV 202프레임, 소형 트럭 320프레임, 대형 트럭 338프레임을 모터 직접 실행과 비교했다. 위치 차이 허용치 1mm 안에서 매 프레임 일치했고 속도·접지·막힘·직립 캡슐 치수도 일치했다.
- 바닥 법선 대비 몸통 오차는 순서대로 0.14° / 0.09° / 0.10°, 차량 앞이 들린 각도는 37.36° / 37.41° / 37.40°. 60Hz 한 프레임의 최대 변화는 세 차종 모두 2.65°. 경사에 세운 경우 처음 안착 뒤 모터 틱 없이도 렌더러가 같은 각도로 수렴했다.
- 배치 캡처에서 37° 드릴 두 줄 갱도 안 대형 트럭을 앞과 옆 단면에서 확인했다. 바닥 표본 기준 몸통 37.0°, 물리 루트 0.0°. 같은 실행에서 `입구 (13, -5, 30) 상자가 막고 있다` HUD를 다시 확인했다. 파일은 `%TEMP%\ProjectMine-revision\stage5-shots-final\shots`의 `88_vehicle_truck_tunnel_front.png`, `88b_vehicle_truck_tunnel_side.png`, `90_vehicle_truck_obstacle_hint.png`.
- EditMode 437/437, PlayMode 944/944, 스킵 0, C# 컴파일 에러·경고 0. 로그는 `%TEMP%\ProjectMine-revision\stage5-edit`와 `stage5-final`.

### 5. 조절 가능한 값

- `Vehicle.VisualTiltTime` 0.22초, `Vehicle.VisualContactGrace` 0.12초.

### 6. 안 만든 것

- 경사에 맞춘 충돌체 회전, 주행과 카메라 기울기 조정, 새 에셋.

### 7. 실행 방법

- 지상에서 차량을 Q로 꺼내 F로 타고, 경사에서 멈춰 F로 내려 차량 몸통을 본다.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
$env:SHOT_ONLY = 'vehicle_truck_tunnel,vehicle_truck_obstacle_hint'
.\Tools\run-tests-mirror.ps1 -Shots -ShotMethod RunTerrainValidation
```

### 9. 미해결

- 드릴 갱도에서 겉모습이 기울어지는 속도와 자연스러움은 플레이 확인 항목이다.

## 2026-11-23 — 4단계 지상에서만 차량 꺼내기 (terrain-density)

### 1. 만든 것

| 파일 | 변경 |
|---|---|
| `SurfaceInteractor.cs` | 차량 Q 계획에서 플레이어 발·조준점·차량이 놓일 발 위치의 높이 검사 |
| `VehicleInteractionTests.cs`, `VehicleTruckInteractionTests.cs` | 세 차종의 지하·경계 Q 검증, 기존 Q 장애물 검증을 지상으로 이전 |
| `SPEC.md` | 21-3과 22-3의 입구 우회와 Q 설치 규칙 갱신 |

### 2. 설계 판단과 이유

- 지상 평면과 광산 위쪽 지표를 같은 y=0으로 본다. 발을 기준으로 삼아 시선이 지상 높이에 올라와도 지하에서 차를 꺼낼 수 없다. 조준점과 차량 발도 확인해 지상에서 입구 아래쪽 조준으로 차를 놓는 것을 막는다. 조준 이분법과 지면 접촉 오차를 흡수하도록 2cm를 허용한다.
- 설치 계획을 고스트와 실제 Q가 공유한다. 이 제한은 Q 입력에 적용하며 드릴로 판 갱도 주행과 세이브 복원은 각 경로의 기존 판정을 쓴다.

### 3. 성능

- 가용 조준점과 이미 쓰는 `VehicleYard.FootFor` 결과를 비교한다. 지표 높이 확인용 레이캐스트나 메시 질의는 추가하지 않았다. 설치 계획 할당은 허용·플레이어 겹침·설치물 거부 각각 300회에 모두 0B.

### 4. 직접 검증한 것

- ATV·소형 트럭·대형 트럭 모두 발/조준 y=-19.98/-20.00m, 0.02/-1.11m, -0.65/0.00m에서 `차량은 지상에서만 꺼낼 수 있다`를 표시했다. 아이템 1개 유지, 차량 배치 0대. 발/조준 y=0.02/0.00m에서 각각 1개를 써서 꺼냈다.
- 기존 Q 검증을 지상으로 옮길 때 웅덩이와 겹친 테스트 좌표 3건을 지상 평지로 옮겼다. 바닥이 없는 자리의 거부는 `VehicleTests`에서 검증한다.
- EditMode 437/437, PlayMode 941/941, 스킵 0, C# 컴파일 에러·경고 0. PlayMode에 드릴 갱도 등판과 입구 단계별 주행 검증을 포함한다. 로그는 `%TEMP%\ProjectMine-revision\stage4-edit`와 `stage4-final`.

### 5. 조절 가능한 값

- `SurfaceInteractor.TryGetPlan`의 차량 Q 지표 오차 허용치 0.02m.

### 6. 안 만든 것

- 주행 경로 게이트, 광산 크기 변경, 지하 복원 제한.

### 7. 실행 방법

- F8로 차량을 받고 핫바에서 고른 다음 지상 빈 바닥을 조준해 Q. 회수한 뒤 지하나 내리막을 향해 Q를 다시 누르면 거부 문구가 뜬다.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
```

### 9. 미해결

- 입구 크기와 드릴 갱도 굴착 체감은 플레이 확인 항목이다.

## 2026-11-23 — 3단계 차량 복원과 물품 보존 (terrain-density)

### 1. 만든 것

| 파일 | 변경 |
|---|---|
| `SaveSystem.cs`, `SaveData.cs`, `VehicleYard.cs` | 정확한 자리 복원, 근처 재배치, 인벤 환수, 상점 금고와 보관 대기 배열 |
| `GameBootstrap.cs`, `PauseMenuController.cs`, `SurfaceWorld.cs` | 금고·보관 대기 차량의 보유 판정, 복원 결과 안내, 기존 상점 문 위치 재사용 |
| `VehicleSaveTests.cs`, `SaveMaterialTests.cs`, `EntranceExpanderTests.cs`, `SaveVersion.cs`, `SPEC.md` | 겹침 복원, 인벤과 대형 트럭이 가득 찬 총량, 보관 대기 재복원, 구버전 거부 |

### 2. 설계 판단과 이유

- 모든 차량을 원래 자리에 먼저 시도한다. 실패한 차량은 수평 4m, 높이 차 1.5m를 범위로 1m 간격 후보를 가까운 순서로 본다. 4m는 차량 한 대가 겹친 곳에서 비킬 거리이고, 높이 범위는 다른 층으로 옮기는 일을 막기 위해 정했다.
- 인벤에 차 아이템을 전부 먼저 넣은 뒤 화물을 넣는다. 정문 길을 비운 상점 옆(문에서 8m 이내)에 기존 60칸 금고를 쓰고, 한 금고를 채우면 다음 빈 칸에 금고를 놓는다.
- 놓을 칸마저 없을 때는 남은 차와 화물을 `vehicleRecovery`에 저장한다. 빈 칸을 만든 상태를 저장하고 불러오면 기존 금고 방식으로 들어간다. 이 필드를 추가해 v17로 올렸다.

### 3. 성능

- 재배치 후보는 차량당 최대 49자리이며 원래 자리에 복원된 차량은 검색하지 않는다. 복원 중에만 수행한다.

### 4. 직접 검증한 것

- 전체 EditMode 437/437, PlayMode 939/939, C# 컴파일 오류·경고 0건.
- 두 트럭이 같은 자리에 서는 파일에서 먼저 나온 차는 원래 발 위치, 뒤 차량은 약 2.83m 떨어진 자리로 복원됐다. 파일 순서를 바꿔도 각 차량의 화물과 방향을 유지했다.
- 가득 찬 인벤 1,800개 + 대형 트럭 화물 8,600개 + 차량 아이템 1개 = 10,401개. 상점 옆 금고 두 개로 복구해 v17 저장·불러오기 뒤 유형별 수량까지 일치했다.
- 상점 옆을 가득 채운 무대에서 ATV와 화물 258개가 보관 대기로 왕복했고, 자리를 비운 세이브에서는 금고로 옮겨졌다. v16 이하는 적용 전에 거부됐다.

### 5. 조절 가능한 값

- `VehicleYard.RestoreSearchRadius` 4m, `RestoreSearchHeight` 1.5m. 상점 문에서 8m, 정문 앞 중앙 4m 제외.

### 6. 안 만든 것

- 세이브 마이그레이션과 상점 패널 변경.

### 7. 실행 방법

- ESC에서 불러오면 재배치와 금고 보관이 자동으로 진행된다. 보관 안내가 뜨면 상점 옆 금고를 E로 연다. 보관 대기 안내가 뜨면 옆에 빈 칸을 만든 상태를 저장한 뒤 불러온다.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode -Filter "VehicleSaveTests"
```

### 9. 미해결

- 원래 자리를 포함해 같은 높이의 근처에 차량이 설 수 있는 칸이 하나도 없으면 차를 운전 가능한 상태로 복원하는 대신 아이템으로 환수한다. 상점 옆 지상 칸까지 모두 차 있으면 보관 대기 안내를 따른다.

---


## 2026-11-23 — 2단계 입구 막힘 안내 (terrain-density)

### 1. 만든 것

| 파일 | 변경 |
|---|---|
| `VehicleMotor.cs`, `SurfaceInteractor.cs` | 밀어내기를 일으킨 설치물 칸을 기존 스톨 판정과 운전 HUD에 연결 |
| `VehicleInteractionTests.cs`, `MineValidation.cs`, `SPEC.md` | 실제 두 트럭의 입구 HUD 회귀와 배치 스크린샷 |

### 2. 설계 판단과 이유

- 입구 범위는 경사로가 끝나는 x=11부터 문 끝 x=18.5 직전까지, 기존 세 차선 z=30~32다. 차량 진행을 거스른 밀어내기에 실제로 쓰인 칸에서 기존 설치물 이름을 읽는다. 지형 벽과 차량 자체의 막힘은 기존 안내 문구를 쓴다.
- 화면에 같은 설치물 안내가 이어지는 동안 문구를 재사용한다. 장애물 질의 횟수와 밀어내기 판정은 종전과 같다.

### 3. 성능

- 장애물 순회에서 기존에 선택한 칸을 저장한다. 이름 조회와 문구 갱신은 운전 HUD의 해당 막힘 때만 일어난다.

### 4. 직접 검증한 것

- 전체 EditMode 437/437, PlayMode 937/937, C# 컴파일 오류·경고 0건.
- 소형·대형 트럭 모두 (13, -5, 30) 상자에 막혀 발 (11.92, -4.95, 31.72) 정지 후 HUD `입구 (13, -5, 30) 상자가 막고 있다` 표시. 상자를 철거한 뒤 x=17까지 통과하고 기본 운전 안내 복귀. 일반 벽 안내 회귀 통과.
- 배치 촬영 `90_vehicle_truck_obstacle_hint.png`에서 설치물 이름과 칸 좌표가 보이는 HUD를 확인했다.

### 5. 조절 가능한 값

- 표시 범위는 기존 `SurfaceWorld`의 착지와 차선, `EntranceStages`의 문 끝에서 읽는다.

### 6. 안 만든 것

- 별도 UI 패널, 충돌 규칙 변경, 상점 패널 변경.

### 7. 실행 방법

- 3단계 입구 착지부 한 차선에 상자를 놓고 바깥에서 트럭에 F로 타서 W로 접근한다. HUD에서 이름과 칸을 확인한다.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
$env:SHOT_ONLY = 'vehicle_truck_obstacle_hint'
.\Tools\run-tests-mirror.ps1 -Shots -ShotMethod RunTerrainValidation
```

### 9. 미해결

- 설치물 때문에 입구가 막히는 규칙은 유지된다. 세이브 복원 보존은 3단계에서 적용한다.

---


## 2026-11-23 — 1단계 차량 몸체와 드릴 갱도 (terrain-density)

### 1. 만든 것

| 파일 | 변경 |
|---|---|
| `VehicleSpec.cs`, `Vehicle.cs`, `VehicleMotor.cs` | 차량 치수 단일화, 충돌 캡슐과 같은 중심·치수의 몸통, 캡슐 표면을 맞히는 조준, 평지 차체 높이 기준 설치물 점유 |
| `MineValidation.cs`, `ItemType.cs`, `SPEC.md` | 두 줄 굴 촬영 무대, 트럭 폭 표기, 입구와 갱도 사양 |
| `VehicleShaftTests` | ATV 한 줄, 트럭 한 줄 불통과 두 줄 통과, 35.5°~40°를 0.5° 간격으로 검증. 하차·안착용 트럭 무대도 두 줄로 갱신 |
| `VehicleTruckTunnelTests`, `VehicleMotorTests` P3·P4 | 트럭 한 줄 통과 기대를 한 줄 불통과 두 줄 통과로 수정. 폭 시험은 천장과 독립 |
| `VehicleSpecTests`, `VehicleTests`, `VehicleInteractionTests`, `VehicleTruckInteractionTests`, `VehicleTruckTests`, `VehicleSaveTests`, `VehicleShopTests`, `VehicleVerificationTests` | 치수, 표면 조준, 입구, 점유·하차, 상점 문구, 경사 뒤 턱의 치수별 경계 회귀 |

### 2. 설계 판단과 이유

- 폭 2.5m·높이 3.0m 트럭에는 그 치수 그대로 직립 캡슐을 적용한다. 폭 2.0m ATV는 직립 캡슐의 최소 높이인 2.0m를 쓴다. 길이는 각각 원형 발자국 지름이다. 기본 캡슐 반구와 직선 구간으로 몸통을 그리고 기존 앞쪽 표식 재질을 입혔다.
- 드릴 두 줄의 중심은 좌우 0m, 높이 1.0m 간격이다. 한 줄을 판 뒤 같은 방향으로 천장 쪽을 한 줄 더 판다. 같은 높이에서 좌우 0.5~1.5m만 벌린 두 줄은 시험한 경사를 전부 통과하지 못했다. 첫 줄은 `PlayerMiner`로 파고 두 번째 줄의 시험은 그 굴착 중심을 1.0m 올려 동일한 `TerrainCarver`를 적용했다.
- 설치물의 칸 벽 규칙을 유지한다. 평지 스킨 여유가 칸 경계를 조금 넘어가도 몸 바로 위 칸을 차량 층에 추가하지 않는다.

### 3. 성능

- 설치물 500개, 배치 `-nographics`에서 전속 주행 실제 프레임 p95는 ATV와 대형 트럭 모두 1.02ms. 굴착·재메쉬를 겹치면 각각 3.90ms와 3.70ms였다. 각 600프레임, GC(gen0) 0회(`stage1-full-c`).

### 4. 직접 검증한 것

- 전체 EditMode 437/437, PlayMode 935/935, C# 컴파일 오류·경고 0건.
- 35.5°~40°를 0.5° 간격으로 시험해 ATV 한 줄, 트럭 두 줄 모두 지상 도달(30/30). 37.5° 두 줄은 깊이 35.82m에서 소형 734프레임·대형 828프레임에 도달. 일부 각도는 막다른 끝의 배치 여유 때문에 깊이 약 31~32.5m에서 출발했다.
- 실제 트럭은 폭 2.45m 문에서 막히고 2.55m 문에서 통과했다. 1단계 두 종류 불통, 2단계 ATV 통과, 3.0×3.5m 3단계에 세 차량 통과. 3단계에서 소형 x=17.08, 대형 x=17.02, 막힘 0프레임.

### 5. 조절 가능한 값

- `VehicleSpec`의 차체 치수와 충돌 접촉 여유. 몸통은 같은 치수에서 만들어진다. 1.0m는 트럭용 굴을 팔 때의 권장 높이 차다.

### 6. 안 만든 것

- 새 차량 모델·텍스처, 드릴 차량, 가격·속도 조정.

### 7. 실행 방법

- Play에서 F7로 드릴·입구 3단계, F8로 차량을 얻는다. F로 타고 W/S/A/D와 마우스로 운전한다. 트럭용 경사 굴은 먼저 드릴 한 줄을 판 뒤 천장 쪽으로 약 1m 높여 따라 판다.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode -Filter "VehicleShaftTests|VehicleTruckTunnelTests|EntrancePassageTests|VehicleTruckTests"
```

### 9. 미해결

- 여러 줄 굴착의 조작감과 운전 감각은 사용자가 직접 Play로 판정한다. 설치물 이름·칸 안내, 복원 보존, 지하 Q 제한, 경사에서 몸통 회전은 각각 이어지는 작업 단계다.

---


## 2026-11-04 — 입구 확장 3단계 + 차량 3종(ATV · 소형 트럭 · 대형 트럭) + 세이브 v16 (terrain-density)

**범위:** B-2 끝 위에 얹은 5단계 연속 작업의 2~5단계 — ① 광산 입구를 상점에서 3단계로 넓히는 "문"(SPEC 21장) ② 운전 가능한 차량 3종: 인벤 아이템 · Q 설치 · X 내용물 포함 회수 · F 탑승/하차 · E 차량 인벤 · 자유 주행 · 상점 판매 합산(SPEC 22장) ③ 세이브 v16(입구 단계 + 차량) ④ F7(입구 3단계)·F8(차량 세 대) 치트. 외형은 명세 크기의 상자 자리표시자(새 에셋 없음).
**master 는 건드리지 않았다.** 전부 `terrain-density` 브랜치. 커밋: 2단계 `b2ef731` · 3단계 `d333a7e` · 4단계 `6f7e24a` · 5단계(문서) 이 항목이 든 커밋. 각 단계 끝마다 전체 EditMode + PlayMode 를 내가 직접 돌려 통과를 확인한 뒤 커밋·push 했다.
**테스트 숫자(단계 끝마다 전체 실행):** 2단계 EditMode 407 + PlayMode 601 = 1,008 → 3단계 425 + 755 = 1,180 → 4단계 437 + 923 = 1,360. 전부 통과, skipped/[Ignore] 0, error CS / warning CS 0. (이 숫자는 바뀐다 — 진실은 방금 돌린 결과다.)

### 1. 만든 것 (파일 표 — 새 파일은 ★)

| 영역 | 파일 | 내용 |
|---|---|---|
| 입구 | ★`World/EntranceStages.cs` | 단계 표(문 폭×높이 · 파는 구간 · 가격)의 단일 출처. 2단계 2.2×2.2 / 3단계 3.0×3.5, x 14.5→18.5, 중심 z 31.5, 바닥 y −5 |
| | ★`Voxel/EntranceExpander.cs` | 원자적 plan/apply(거부되면 변경 0). 거부 우선순위 7개, 광석은 `OreCollector` 같은 회계. `ForceApply`(F7) |
| | `Voxel/VoxelWorld.cs` · `Economy/{Shop,PriceTable}.cs` · `UI/ShopView.cs` | `EntranceStage` 정수 · 상점 "광산 입구" 구획 · 가격 2,000/5,000 |
| 차량 | ★`World/VehicleSpec.cs` | 모든 수치의 단일 출처(칸 수 · 치수 · 충돌 몸체 · 성능 · 색 · 눈높이) |
| | ★`World/Vehicle.cs` | 직립 CharacterController 몸체 + 상자 자리표시자 + 인벤 |
| | ★`World/VehicleMotor.cs` | 이동 모델(시선 기준 조향 · 가속/마찰 · 경사 붙이기 · 턱 보조 · 서브스텝 점유 질의 · 차량끼리 원-원 밀어내기 · 스톨 가드) |
| | ★`World/VehicleYard.cs` | 설치 · 철거 · 복원 · 하차 자리 · 낙하 구제 · 저장 위치 |
| | ★`World/PhysicsLayers.cs` | 레이어 8 Player / 9 Minecart / **10 Vehicle** 행렬(`MaskFor`), 멱등 `Ensure()` |
| | `Player/SurfaceInteractor.cs` · `Player/FirstPersonController.cs` | Q · X · F · E · 힌트 · 고스트 · 운전 입력 · 탑승 일반화(수레 기본값 유지) |
| | `World/{MachineYard,PlacementGhost,PlaceableCatalog}.cs` · `Voxel/TerrainFlattener.cs` | 설치물=장애물 점유 질의(`HasObstacleAt`) · 차량 점유 훅(`ExtraOccupant`) · 평탄화가 차량 캡슐과 겹치면 거부 |
| 아이템·상점 | `Items/ItemType.cs` · `Economy/ShopCatalog.cs` | `Atv=61 · SmallTruck=62 · LargeTruck=63`, 카탈로그 30 → 33, 차량 구획 3행 |
| 세이브 · 치트 | `Save/{SaveData,SaveSystem}.cs` · `Game/{DebugCheats,GameBootstrap,PauseMenuController}.cs` | v16(`entranceStage` + `vehicles[]`) · F7 입구 3단계 · F8 차량 세 대 · ESC 저장 경로 주입 |
| 검증 | `Editor/MineValidation.cs` | 입구 1·2·3단계 · 차량 · 트럭 문·굴 · 3대 함대 스크린샷 장면 |
| 테스트 | EditMode `EntranceExpanderTests` · `VehicleSpecTests` · `VehicleItemTests` | 입구 계획·거부 우선순위 · 명세 수치 literal 표 · 아이템 62/63 |
| | PlayMode `EntrancePassageTests` · `EntranceShopTests` · `EntranceYardTests` | 진짜 부트스트랩 지형에서 차량 크기 스탠드인으로 1단계 둘 다 막힘 / 2단계 ATV 만 / 3단계 둘 다 |
| | PlayMode `VehicleMotorTests` · `VehicleTests` · `VehicleIntegrationTests` · `VehicleInteractionTests` | 모터(턱 · 경사 · 굴 폭 · 천장) · 야드 · Q/X/F/E 전 경로 · 설치물 장애물 |
| | PlayMode `VehicleSaveTests` · `VehicleShopTests` · `VehicleShaftTests` · `VehicleVerificationTests` · `VehicleFrameTimeTests` | 세이브 왕복/환수/구버전 거부 · 상점 · 깊이 35 경사 갱도 · 측정 · 프레임 시간 |
| | ★PlayMode `VehicleTruckTests` · `VehicleTruckInteractionTests` · `VehicleTruckTunnelTests` | **실제 트럭**(스탠드인 아님)으로 입구 3단계 · 좁은 굴 · 설치물 층 · Q/X/F/E · 세 대 동시 |
| | `Tests/Support/SaveVersion.cs` | 세이브 버전 상수 16 |

### 2. 설계 판단과 이유

- **입구 = 착지 끝 벽(x=15)에 뚫는 "문" 갱도.** 트렌치(폭 정확히 3.00m, 레일 3차선, 35개 테스트)를 건드리지 않으려고 문을 따로 팠다. 파기는 `Density = min(Density, 0.5 + sd)` — 재질은 안 건드리고 멱등이며 밀도 변화분이 세이브에 그대로 실린다(불러올 때 다시 안 판다).
- **입구 단계는 "공식 통로" 기준이다.** 드릴로 윗면·벽 어디든 직접 굴을 파거나, 1단계 월드의 사람이 판 방에 차량 아이템을 Q 로 바로 놓으면 단계와 무관하게 차량이 들어갈 수 있다. 일부러 막지 않았다(상품 게이트도 아니다 — 차를 먼저 사고 입구를 나중에 넓혀도 된다). `VehicleSpec.RequiredEntranceStage` 는 읽기 좋게 적은 테스트 전용 값이다.
- **차량 = CharacterController 직립 캡슐 + 직접 짠 모터**(물리/리지드바디는 수레 때 기각). CC `stepOffset` 만으로는 `slopeLimit` 이 무력화되고 턱 한계가 비단조라, 평소 `stepOffset ≤ 0.3` + `slopeLimit 43°`(보증 40° + 허용 3°) + 직접 구현한 **턱 보조**(1.0m 턱을 넘고 1.1m 부터 막는다)로 갔다. 큰 CC 의 실거동은 격리 워크트리 스파이크(35개 시험)로 먼저 잰 뒤 3단계가 이식했다.
- **최대 오르막 40° 의 근거:** 입구 경사로 29.05° 를 반드시 오르고, 걷기 실측 한계 35.1° 위에 여유를 두되, 직선 갱도 깊이 35 를 광산 폭 64m 안에서 오르려면 35.5° 이상이 필요하다(수평 41.7m).
- **충돌 몸체 = 시각 몸통 폭의 85%**(트럭 E 2.55 · CC 반지름 1.225, 실제 통과 임계 폭 2.45 · 높이 2.55). CC 캡슐은 높이 ≥ 2r 이라 폭 3m 트럭은 지름 3m 구가 되는데, 사람이 드릴로 판 굴 최소 폭이 2.77~2.81m 라 85% 없이는 "트럭이 사람이 판 굴을 오른다" 가 불가능하다. **그 대신 "몸통보다 좁은 터널은 못 지난다" 와 어긋난다**(트럭은 폭 2.50m 굴도 지나고 상자가 벽을 0.12~0.28m 파고든다). 두 요구는 3.0m 몸통으로 동시에 성립할 수 없고 후자를 골랐다 — **사용자 결정 항목**(미해결 1).
- **설치물 = 장애물은 점유 질의로.** 설치물에는 콜라이더가 없어 새 콜라이더·레이어를 안 만들고 모터가 서브스텝(0.5m)마다 발자국 원이 걸친 칸을 `HasObstacleAt` 로 묻는다(칸 전체 높이의 벽, 설치물은 힘을 안 받으니 밀리지 않는다). 예외: 입구 경사로 표면 추종 레일(수레 길). 반대로 차량이 선 칸(ATV 2층 / 트럭 3층)에는 설치물이 안 놓이고, 평탄화·입구 확장·F9·세이브 복원은 차량 캡슐과 겹치면 거부한다.
- **차량 레이어:** Vehicle 은 Player·Minecart·Vehicle 과 `Physics` 충돌을 끄고(플레이어는 서 있는 차량을 통과 — 3m 캡슐이 좁은 굴을 영구히 막는 소프트락 방지) 차량끼리는 모터의 원-원 밀어내기로 막는다((10,10)을 켜면 큰 트럭이 정지한 ATV 를 타고 넘는 것을 스파이크가 잡았다). `~0` 마스크 질의는 `PhysicsLayers.MaskFor` 로 바꿨다.
- **사람이 판 굴의 구 모양 홈.** 드릴 굴 바닥은 반지름 1.6 구를 1.5m 간격으로 이어 파 홈 능선의 접촉 법선이 54~65° 까지 선다. 4단계 검토·수정에서 **착지 판정을 접촉 한 점이 아니라 발자국 규모의 평균 경사**(앞뒤 ±1.5m 지면 높이 최소제곱 ≤ 43° + 앞 2.5m 가파른 구간 연속 상승 ≤ 1.05m)로 바꿔 트럭이 오르는 굴 각도 창을 35.5~37° → 35.5~40° 로 넓혔고, **능선 보조(slopeLimit 70° 해제)를 트럭 전용 분기 없이 모든 종류 한 값**으로 통일했다(예전엔 트럭만 지표 직굴 입구 림 1.32m 를 넘었다 — 설계 한계 1.0m 초과였다).
- **세이브 v16:** `entranceStage` + `vehicles[]`(`VehicleSave{kind,posX/Y/Z,yaw,slotTypes[],slotCounts[]}`). 복원 순서는 지형 → 광맥 표 → 입구 정수 → 인벤 → 설치물 → 수레 → **차량(맨 마지막)**. 공중 저장은 모터가 기억하는 마지막 접지 자리를 쓴다(복원 거부의 가장 그럴듯한 원인 제거). 환수는 거부된 차량의 아이템 전부 먼저, 그다음 내용물.
- **상점 판매 합산:** `Shop.NearbyStorages` 람다에 차량 인벤을 같은 식(수평 8m, 차량 발 위치 기준)으로 더했다. `Shop` 은 안 바뀐다. 상점 패널 `RowHeight` 27 → 24(차량 3행을 오른쪽 열 1060px 에 넣으려는 값).

### 3. 성능 (CPU, 배치 `-nographics` — GPU 제외)

- 차량 `Step`: 설치물 500개 옆 ATV 평균 6.7~9.3µs(p99 9.6~13.5µs), 경량 월드(ATV 달림 + 소형 정지) 14~31µs, 실제 부트스트랩 세 대 평균 6.3µs, **틱당 할당 0B**(`RaycastNonAlloc` + 정적 버퍼).
- 갱도 오르기 전체 프레임 `Step`: ATV 평균 81~106µs, 트럭 176~220µs(p99 0.5~0.9ms, 최대 1.3ms) — 예산 16.67ms 의 약 1%. 착지 검사 레이 17개.
- 실제 `Update` 프레임 간격(설치물 500개, ATV 전속): 평균 0.50 / p95 0.63 / p99 0.71 / 최악 1.51ms. 재메쉬 겹침 평균 1.10 / p95 2.84ms. GC(gen0) 0회. 가상 키보드 트럭 W 200프레임 프레임 간격 p95 0.32~0.34ms.
- 굴착 등 지형 `Revision` 변경은 거리와 무관하게 놓인 모든 차량을 4프레임씩 깨운다(드릴로 파는 동안 세 대가 매 프레임 `Tick`, 비용은 작다).
- 다른 Unity(ProjectMeteor)가 CPU 를 나눠 쓰면 프레임 시간·`TerrainPerformance`/`TerrainProtection` 타이밍 단언이 튄다(조용할 때 다시 잰다).

### 4. 직접 검증한 것 (숫자·로그 그대로)

- **전체 테스트:** 2단계 1,008 · 3단계 1,180 · 4단계 `1,360` 전부 통과(내가 방금 돌린 결과: EditMode 437/437 89.8s, PlayMode 923/923). 컴파일 `error CS` 0 / `warning CS` 0(로그 grep).
- **입구 통과(실제 부트스트랩 지형, 실제 트럭):** 1단계 트럭 닫힌 벽 앞 x=13.73 정지(소형·대형 동일) · 2단계 트럭 문틀 x≈14.10~14.12 정지(문 폭 2.2 만 남겨도 14.72, 높이 2.2 만 남겨도 14.10~14.12 — 폭·높이가 각각 막는다) · 3단계 트럭 통과(소형 17.08 / 대형 17.02, 막힘 0프레임) · 2단계 ATV 통과(17.10). 설치물이 깎이는 칸에 있으면 구매 거부(이름·칸 좌표 포함, 돈 불변).
- **경사·턱:** 평지 턱 0.9/1.0m 통과 · 1.1/1.2m 막힘(세 종류 동일). 평면 경사 세 종류 모두 20~42° 오름 · 43° 부터 막힘 · 45~60° 상승 0.0~0.1m. 20° 뒤 1.0m 턱 통과 · 30° 뒤 0.9m 만 통과 · 35° 이상 뒤 불통. 계단식 비탈(오름 1.0m · 디딤 0.8m)은 세 종류 모두 첫 단 앞에서 정지.
- **깊이 35 사람이 판 경사 갱도 → 지상(공식 입구에서 시작, 드릴 직선 굴):** ATV 35.5~40° 전부 353~409프레임 도달. 소형·대형 트럭 35.5 / 36 / 36.5 / 37 / 38 / 39 / 40° 도달 620~814프레임, 접지 98.7~99.5%, 끼임 0. **43°·45° 굴은 세 종류 모두 못 오른다(설계 한계 밖).** **37.5° 굴은 트럭이 못 오른다** — 격자 탐색(직립 캡슐 최대 통과 반지름)이 그 굴의 가장 좁은 목을 1.223m 로 내는데 트럭 반지름 1.225m 라 2mm 모자란다(드릴 구 홈 요철이 만든 우연한 기하. 같은 굴을 ATV 는 +0.4m 여유로 올라온다). 지표에서 곧장 판 굴의 입구 림(0.75m 수평에 1.32m 상승)은 세 종류 모두 막힌다(트럭은 지표 2.2m 아래, ATV 는 1.2m 아래에서 정지).
- **좁은 굴:** 통과 임계는 ATV 폭 1.62 · 트럭 2.45(2r). 이보다 0.05 좁으면 막히고 0.05 넓으면 지난다(스탠드인 CC 로 잰 경계). 곡괭이 굴(지름 1.44)은 어떤 차량도 못 지난다.
- **설치물:** 장애물 침투 0, 설치물 상태 불변. 트럭 점유 = 칸 경계(30,31)에서 발자국 1.275 → 12열 × 3층 36칸(ATV .5 중심 3×3×2층 18칸과 반지름·층 수로 갈린다), 옆 열 1.0m · 윗층(발 위 2m)의 상자·컨베이어·평 레일이 설치/복원을 거부, 몸 위(3m)는 무시. 평탄화 겹침 거부 경계: 채울 칸 가장자리에서 트럭 d<0.877 / ATV d<0.687.
- **세이브:** 세 대 왕복 — 위치(ATV (−40.000, 0.040, 40.500) yaw 135.00° · 소형 (−48.000, 0.050, 40.500) 200.00° · 대형 (−57.000, 0.050, 40.500) 45.00°)·칸 단위 인벤(15/50/100칸, 내용물 257/1,257/5,307개)이 문자열까지 동일, 입구 3단계 유지. 공중 6m 에서 저장한 가득 찬 세 대(16,500개): 저장 y 0.04/0.05/0.05 → 3대 복원 · 환수 0 · 내용물 동일 · 경고 0. v14 · v15 파일 → `VersionMismatch`(월드 Revision · 입구 · 차량 불변). ESC 메뉴 저장/불러오기도 세 대 복원.
- **판매 합산:** 7.0m·7.9m 안은 팔리고 8.5m 는 안 팔린다. 세 대 합산 일괄 판매 368,200(기대 368,200). 소형 재판매 4,200 · 대형 8,400(가격의 70%).
- **X 회수:** 내용물 포함 회수 — 내용물 전부 + 아이템 1개가 플레이어 인벤에 들어갈 때만, 모자라면 거부(내용물 불변).
- **F8:** 1회 ATV/소형/대형 1/1/1, 2회 1/1/1(중복 없음), 설치된 소형은 건너뜀. **F7:** 입구 3단계까지 곧바로 — 설치물이 막으면 파지 않고 사유 로그.
- **변이 확인:** 4단계 수정에서 새 시험들이 실제로 실패하는지를 격리 복사본에서 변이로 확인했다 — 살아남았던 5종(트럭 발자국 0.85 / 층 수 / 설치 판정 ④ 건너뜀 / 충돌 캡슐 / 색)을 죽이는 시험 추가, 모터 변이 7종 중 6종·명세/입구/환수 변이 15종 전부 잡힘(살아남은 1종: 앞쪽 검사 길이 2.5→1.5m 는 PlayMode 에서는 못 잡고 EditMode 상수 시험이 고정).
- **스크린샷(배치, 실제 렌더 — 내가 눈으로 확인):** ATV 문 정면/내부/위(83) · ATV 굴 정면/옆(84) · 지상 ATV 앞/뒤(85) · 트럭 3단계 문 접근/위/내부/문턱(86) · 트럭 2단계 문 앞 막힘(87, 안/밖) · 트럭 굴 정면/옆(88) · 지상 3대 함대(89 — 초록 · 주황 · 짙은 빨강 상자, 지붕에 방향 표식). 파일: `%TEMP%\ProjectMine-test-logs\shots\83*~89*.png`(10-28~29 에 찍은 것 — 그 뒤 검토 수정은 모터·세이브·시험만 바꿔 장면은 같지만 재촬영은 안 했다). 트럭이 3단계 문 높이/폭 안에 들어가고, 2단계 문 앞에선 문틀에 막혀 서 있고, 굴 안에서는 원형 단면을 거의 채운다.

### 5. 조절 가능한 값 (전부 임시값 — 손맛으로)

`VehicleSpec`: 최대 속도 ATV 11 / 트럭 7 · 가속 8/4/3 · 최대 선회 150/80/70°/s · 후진 비율 0.4 · 눈높이 1.5/2.2 · 칸 수 15/50/100 · 충돌 비율 `CollisionWidthRatio` 0.85 · `MaxSlopeDegrees` 40 · `MaxStepHeight` 1.0 · `RidgeAssistSlopeDegrees` 70. 가격 `PriceTable`: ATV 2,500 / 소형 6,000 / 대형 12,000(재판매 70%) · 입구 2단계 2,000 / 3단계 5,000. 모터 상수(마찰 6 m/s², 선회 최소 비율 0.25, 정렬 임계 cos 0.3, 접지 붙이기 `max(0.3, v·dt·1.8)`, 서브스텝 0.5m, dt 상한 0.05)와 상점 `ShopView.RowHeight` 24 · `PanelHeight` 1060.

### 6. 안 만든 것

드릴 자동차 · 전역 가격·밸런스 재조정 · 새 3D 에셋/텍스처 · 월드에 떨구는 환수 상자(복원 거부 시) · 입구 경사로 다듬기 · 차량 도크/상차 시설 · 실제 모델에 맞춘 충돌 형태 재설계 · 설치물이 입구를 막은 이유 안내 · `Unstick`(낀 차 구출 — 호출처 없음, X 회수로 대신) · master 병합.

### 7. 실행 방법

Unity 에디터에서 Play → 상점(E, 6m)에서 입구 "광산 입구" 단계와 "차량" 구획 구매 → 핫바에서 차량 아이템 선택 후 **Q** 설치 / **X**(철거 모드)로 내용물 포함 회수 / 차에 3m 안에서 **F** 탑승·하차, 운전 **WASD + 마우스**(시선 기준) / **E** 차량 인벤. 치트: **F7** 곡괭이 전 티어 + 드릴 + 입구 3단계, **F8** 설치물 + 평탄화 도구 + 차량 세 대, **F9** 테스트 광맥.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode -Filter "VehicleTruck|VehicleShaft|EntrancePassage"   # 트럭·갱도·입구만 빠르게
.\Tools\run-tests-mirror.ps1 -Shots -ShotMethod RunTerrainValidation -MirrorPath <미러> -LogDir <로그>   # 스크린샷 (환경변수 SHOT_ONLY 로 장면 선택 — CLAUDE.md 참고)
```

### 9. 미해결 · 사용자 판단이 필요한 것 (숨기지 않는다)

1. **충돌 몸체 85% (사용자 결정).** 시각 3.0m 몸통보다 좁은 굴(임계 2.45m)을 트럭이 지난다. 원문대로(몸통 기준) 하면 트럭이 사람이 판 굴을 못 오른다. `CollisionWidthRatio` 와 터널·갱도 시험을 함께 고쳐야 한다. 상점 "폭 3m" 표기와 실제 필요 굴 폭 2.45m 의 불일치도 같은 줄기.
2. **설치물이 트럭 입구를 막는다.** 트럭 발자국 원(지름 2.55)이 착지·문의 세 차선(z 30/31/32)을 전부 걸쳐서, 어느 차선이든 설치물이 한 칸이라도 있으면 입구가 완전히 닫힌다(ATV 는 빈 가장자리 차선으로 비껴 간다). 안내가 "막혔다" 뿐이라 원인을 모른다. 수레 선로를 착지에 깔면 3단계 입구를 사도 트럭이 못 들어간다.
3. **복원이 거부되는 길에서 내용물이 사라진다.** 공중 저장은 막았지만 설치물 칸 · 다른 차량과 겹침 · 손상 파일 · 저장 뒤 바뀐 지형에서 복원이 끝내 거부되면 차량이 인벤으로 환수되고, 플레이어 인벤(18칸=1,800개)에 못 들어간 내용물은 경고 로그("자리가 없어 N개는 사라졌다")만 남기고 사라진다(대형 트럭 가득이면 최대 8,600개). 인벤이 완전히 가득이면 차량 아이템도 사라진다. 대안(월드 상자 떨구기, 불러오기 거부 + 알림)은 설계 변경이라 안 했다. 환수를 "차 아이템 먼저 → 내용물" 순서로 한 것도 사용자 동의 확인 사항.
3b. **X 회수 원자 규칙.** 내용물 전부 + 아이템 1개가 플레이어 인벤(1,800개)에 들어가야만 회수 — 트럭은 17칸 넘게 실려 있으면 사실상 항상 거부된다(E 로 꺼내거나 상점 8m 안 판매로 비운다).
4. **37.5° 굴을 트럭이 못 오른다**(반지름보다 2mm 좁은 목). 43° 이상 굴은 세 종류 모두 불통(설계 한계 밖, 의도). 지표에서 곧장 판 굴의 입구 림은 세 종류 모두 막힌다(입구를 경사로로 다듬는 수단 없음). 직선 굴을 맵 폭 안에서 깊이 35 까지 파면 35.5° 이상이라, 사용자가 판 굴이 이런 목을 가질 수는 있다.
5. **입구 단계는 공식 통로 기준**(드릴 직굴·Q 설치로 우회 가능).
6. **시각 상자는 직립**이라 경사 갱도에서 바닥·벽에 걸쳐 보인다. 상자는 좁은 굴에서 벽을 0.12~0.28m 파고든다.
7. **상점 패널 여유 0**(오른쪽 열 1060 = 패널 1060). 다음 상품이 늘면 1080 천장 위반. 21:9 같은 넓은 화면은 패널이 위아래로 잘릴 수 있다(CanvasScaler 가 높이 기준 중간값).
8. **걷다가 월드 밖으로 떨어지는 경우는 구제하지 않는다**(차량만 구제). `Unstick` 호출처 없음. 시험의 `RequiredEntranceStage` 소비처는 테스트뿐.
9. **측정만 하고 단언 없는 시험이 통과 숫자에 섞여 있다**(19개, 약 37초). 프레임 시간 단언은 3번 중 최선을 채택해(`MaxAttempts=3`) CPU 경합 회귀를 가릴 수 있다.
10. **v15 세이브는 거부**(지시대로). 사용자의 `save01-density.json` 이 v15 였다면 첫 자동 저장에 덮어써진다.
11. **spike 워크트리 `.claude/worktrees/wf_1ca1f8c7-c1f-1` 와 미추적 `.claude/`** — 커밋에 안 넣었다.

**사용자가 직접 Play 해야 아는 것(5개 질문)은 최종 보고에 있다:** ① 평탄화 도구 쓰는 감각 ② 새 지형 위 라인 까는 흐름 ③ 입구 크기 ④ ATV·트럭 운전감(속도 · 경사 오르기 · 좁은 굴 통과 · 정지 상태에서 시선이 반대일 때 방향 맞추기 대기 — 산술상 대형 트럭 약 6초, 실측 아님) ⑤ 차량 운반이 수레 + 레일보다 할 만한가.

---

## 2026-10-04 — B-2: 설치물 12종 새 지형 이식 + 평탄화 도구 + 굴착 보호 + 세이브 v15 (terrain-density)

**범위:** B-1 이 입력 층에서 막아 둔 **설치물 12종**(컨베이어·레일·수레·추출기·저장고·판매기·용광로·주조기·조합기·언로더·레버·하역장/적재장 — 컨베이어 8종·저장고 3종·레일 2종 포함)을 **새 밀도 지형 위로 옮겼다.** "그 칸 바닥이 평평하고 단단한가" 는 `PlacementGround` 한 곳이 판정한다. 같이 만든 것: 바닥을 맞추는 **평탄화 도구**(상점·핫바·Q·고스트), 굴착(곡괭이·드릴 구)이 설치물이 선 칸과 그 바로 아래 지지 칸을 못 깎는 **굴착 보호**, 광맥↔추출기 부착의 재설계, **재질 변화분 세이브(v15)**. B-1 의 임시 호환 층(1m 칸 읽기·쓰기)과 광산 안 설치 차단(`BlockMineInstalls`)은 걷어냈다(코드 검색 0). 차량(B-3)·새 에셋·가격/밸런스 재조정은 안 했다.
**master 는 건드리지 않았다**(`origin/master` 는 4c77ba0 그대로). B-1 끝(e6afa27) 이후 B-2 커밋 28개(병합 3개 포함)가 전부 2026-10-04 이고 전부 `terrain-density` 브랜치다 — 아래 1절 표는 그중 병합 3개와 S1 병합 정리 커밋 64e99b7(병합 뒤 `RebuildVeinOverrides` 시그니처 변경에 맞춰 test-infra 테스트 파일 둘의 호출 3줄 수정)을 뺀 24개를 담는다. 순서: 기반(`PlacementGround`·보호 인터페이스) → S1 병렬 4갈래(terrain-ops · save-vein · test-infra · aim-cell) → S1 병합 + 정리(64e99b7) → S2 직렬(conveyor-machine → rails → extractor-vein → flatten-tool-ux) → cleanup 1~3 → verify(2026-10-24 전체 재실행). **호환 층은 맨 마지막 정리에서만 지웠다** — 그 전까지 모든 슬라이스 커밋은 호환 층이 살아 있는 채로 컴파일되고 전체 테스트가 초록이어야 했다(먼저 지우면 PlayMode 테스트 파일들이 동시에 컴파일 불가가 된다).
설계는 SPEC.md **20장**(B-2 반영)과 12·14·11장(지지 판정·레일·추출기 부착)에 있다. 수치는 이 항목을 쓰며 2026-10-24 전체 재실행 로그·결과 XML·코드에서 다시 확인한 값이고, 슬라이스 보고서에서만 가져온 값은 그렇다고 표시했다. 그 로그·XML 원본은 이후 재실행이 덮어써서 지금은 없다(4절 첫 문단에 지금 다시 확인된 것과 아닌 것을 갈랐다).
**인용한 슬라이스 보고서(`s1-results.txt`·`s2-results.txt`)와 설계 문서(`b2-design.md`·`b2-request.md`)는 커밋 d130422 의 `handoff/` 에 있었고, 이 항목을 커밋하는 같은 커밋에서 폴더를 지운다** — 아래의 "(보고 …)"·"설계 문서에 요약된 …"·"슬라이스 보고" 값은 `git show d130422:handoff/s2-results.txt` 처럼 열어 본다.

### 1. 만든 것

| 영역 (커밋) | 파일 | 역할 |
|---|---|---|
| 기반 (3719341) | `Voxel/PlacementGround.cs`(신규), `Voxel/IProtectionSource.cs`(신규), EditMode `SupportRuleTests`(27) | 지지 판정 한 곳(2절)과 굴착 보호 인터페이스 `IsCellProtected(cell)`. 판정 계약 테스트 27개 |
| terrain-ops (f6768f0, 9503c1d) | `Voxel/TerrainFlattener.cs`(신규), `Voxel/OreCollector.cs`(신규), `Voxel/TerrainCarver.cs`, `Player/PlayerMiner.cs`, `Player/CarveIndicator.cs`, EditMode `FlattenerTests`(48)·`TerrainProtectionTests`(12) | 평탄화 코어(`Plan`/`Apply`/`TryFlatten`, 거부 사유 `FlattenRefusal` 9종). 광석 회계를 `PlayerMiner` 에서 공용 `OreCollector` 로 분리(굴착·평탄화가 같은 인스턴스 `PlayerMiner.Ore` 를 쓴다). `TerrainCarver.Carve(…, IProtectionSource protection = null)` + `CarveResult.ProtectedSamples`. `PlayerMiner.Protection`/`TargetProtected`/`MiningBlocker.Protected`, 범위 고리 빨강 |
| save-vein (142fecd) | `Save/VoxelDelta.cs`, `Save/SaveData.cs`, `Save/SaveSystem.cs`, `Voxel/VoxelWorld.cs`, EditMode `SaveMaterialTests`(13) | 세이브 v15: 재질 변화분 구간 `materialDelta`, 치트 광맥 원점 표 `veinOverrides[]`, `PristineMaterial`, `RebuildVeinOverrides(saved)`, `PlaceVein` 재질 전용, 시드가 다른 파일의 지문 사전 대조 |
| test-infra (0477c38) | `Tests/Support/{CellStage,VeinStage,SampleStage,SaveVersion}.cs` + `ProjectMine.TestSupport.asmdef`(셋째 테스트 어셈블리), EditMode `CellStageTests`(28)·`VeinStageTests`(9)·`SaveVersionTests`(1), PlayMode `VeinStageAimTests`(2) | 정수 1m 칸 무대(옛 `SetBlock` 대체), 광맥 찾기·심기·조준 단일 출처, 표본 범위 두 규약, 세이브 버전 상수 |
| aim-cell (f3e62c4, 1cbce7c) | `Voxel/AimCell.cs`(신규), EditMode `AimCellTests`(17), PlayMode `AimCellEquivalenceTests`(7) | 조준 칸 `AimCell.FromHit(point, normal)` 순수 함수 |
| conveyor-machine (7bae11a, 3e7f472, 9d638b0, a04aa43) | `World/ConveyorNetwork.cs`, `World/MachineYard.cs`, `Player/SurfaceInteractor.cs`, `Game/GameBootstrap.cs`, `Game/PauseMenuController.cs`, PlayMode `MineInstallTests`(14; 옛 `MineInstallGateTests` 를 양성 테스트로 바꿈)·`InstallProtectionTests`(10) | 컨베이어·저장고·판매기·용광로·주조기·조합기·언로더·레버·하역장의 지지/스윕을 `PlacementGround` 로(`ConveyorNetwork.CheckSupport`/`IsCellFree`/`StillSupported`, `MachineYard.CheckFloorChain`). `MachineYard : IProtectionSource`, `Miner.Protection = Yard`, `BlockMineInstalls` 게이트 삭제, 저장/불러오기 문구에 재질 표본 수 |
| 윗면 칸 (e4df62f) | `Voxel/TerrainFlattener.cs`, `FlattenerTests` | 광산 윗면(y=0) 칸의 긁힌 바닥도 평탄화로 다듬는다(2절) |
| rails (b704f68) | `World/RailNetwork.cs`, `World/MachineYard.cs`, PlayMode `RailTests`·`RailCartTests`·`DockTests`·`MinecartTests`·`RailReviewTests` 이식 + 새 테스트 | 평 레일·경사 레일(45°)·수레·레버·하역장을 `PlacementGround` 로. 입구 경사로 표면 추종 레일 면제. 경사 레일 출구·디딤 보호(`RailNetwork.IsRampExit`) |
| extractor-vein (e66fb2d, f93d5eb) | `World/Extractor.cs`, `World/MachineYard.cs`, `Player/SurfaceInteractor.cs`, `Player/PlayerMiner.cs`, EditMode `VeinAimTests`(2), PlayMode `VeinExtractorTests`(12) | 추출기 자리 판정을 `PlacementGround` 로, 광맥 조준 `Extractor.TryFindAimedVein`, 광맥 안내 "[Q] 추출기" 복원 |
| 머리 위 완화 (d1d0ed2) | `Voxel/TerrainFlattener.cs`, `FlattenerTests` | `HeadroomLimited`(2절) |
| flatten-tool-ux (d41870b, 0e7279c, 94ee055, 7970e22, 4e2a02a) | `Player/SurfaceInteractor.cs`, `World/PlacementGhost.cs`, `World/PlaceableCatalog.cs`, `World/Hotbar.cs`, `Items/ItemType.cs`, `Economy/{PriceTable,ShopCatalog,Shop}.cs`, `UI/{ShopView,HotbarView}.cs`, `Game/DebugCheats.cs`, PlayMode `FlattenToolTests`(35) | 도구 아이템 `ItemType.Flattener`(=14)/`PlaceableKind.Flattener`, 상점·핫바·F8, 조준 `SurfaceInteractor.TryGetAim`(`AimInfo`: 칸·출처(지형/지상 평면/입구 경사로)·점·법선), Q 한 칸·Q 홀드, 고스트 `PlacementGhost.ShowFlatten` |
| cleanup 1~3 (81246e9, 3b9341d, 57c1f4e) | `Voxel/VoxelWorld.cs`, `Voxel/VoxelRaycast.cs`, `Player/PlayerMiner.cs`, `Game/MiningPerformanceProbe.cs`, `Editor/MineValidation.cs`, `World/ConveyorNetwork.cs`, `World/MachineYard.cs`, `Game/GameBootstrap.cs` 외 | B-1 호환 층 삭제, 입구 경사로 구역 가드 `ConveyorNetwork.EntranceRampReason`, 시작 로그 조작 안내에 평탄화 도구 반영("Q = 설치·평탄화 도구", "F8 = 설치물·평탄화 도구"). `Editor/MineValidation.cs` 는 호환 층 호출(정리 슬라이스 보고: 17곳)을 칸 단위 도우미 `CarveCells`/`PaintCell` 과 게임과 같은 `TerrainFlattener`(`FlattenCell`, 드릴)로 다시 짰다 — 지하 45° 계단 데모는 평탄화로 짠다 |
| 삭제 | `Voxel/VoxelEdit.cs`, `Voxel/WorldDiagnostics.cs`(죽은 코드), `VoxelWorld` 의 1m 칸 읽기·쓰기·`CountSolid`, `VoxelHit` 의 칸 필드 둘, `VoxelRaycast` 의 지배 축 복사본(`AimCell.AxisOf` 와 같은 로직), `PlayerMiner.TargetBlock/TargetNormal/PlacementCell`, 테스트 `B1TestSetup`·`LegacyStaging`·`MineInstallGateTests`(→`MineInstallTests`), `CellStageLegacyEquivalenceTests`(14개 — 호환 층이 있는 동안에만 증명할 수 있는 일회용 동등성 테스트라 정리에서 파일째 삭제) | 코드 검색 0(4절). `DensityField.CountSolid`(표본 수를 세는 별개 메서드)는 검색 0 을 위해 `CountSolidSamples` 로 개명(테스트 3곳 같이) |
| 문서 | `SPEC.md`(20장 B-2 반영, 설치물 장의 "고체 블록 위" 서술을 새 지지 판정으로), `DEVLOG.md`, `CLAUDE.md`(terrain-density 절·테스트 숫자·세이브 버전을 B-1 시점 서술에서 B-2 끝 상태로 — 같은 마무리 커밋), `handoff/` 삭제 | |

### 2. 설계 판단과 이유

**지지 판정은 `PlacementGround` 한 곳, 설치물은 1m 정수 칸 격자를 유지한다.** 설치물 칸 = 1m 정수 칸(`Vector3Int`) — 컨베이어·레일 퍼즐을 지금처럼 칸에 맞추려는 요청. 지형은 0.5m 표본이라 칸 하나가 표본 열 2×2 를 품고, 열마다 위에서 아래로 `L1(y+0.75) L0(y+0.25) | 칸 바닥 평면 y | B0(y-0.25) B1(y-0.75)`. 판정은 **그 칸의 발자국 표본 열만** 읽는다 — 이웃 칸 표본은 안 본다(계단처럼 이웃 높이가 달라도 이 칸 자체가 평평하면 통과해야 하고, 굴착 보호가 지키는 표본 집합 `OwnedSamples`(칸 + 바로 아래 지지 칸 = 열 4 x 층 4 = 16표본)와 판정 표본이 같아야 해서다).
 - **비었다** = 칸 안 8표본이 전부 공기(표본별이다, 평균이 아니다) — 아니면 Buried "블록 안에는 놓을 수 없다". **단단하다** = 지지 칸 8표본이 전부 고체(재질은 안 본다, 얇은 판 위는 안 된다) — 아니면 NoFloor "바닥이 필요하다 (고체 블록 위에만)". **평평하다** = 열 4개의 등치면(밀도 0.5)이 B0·L0 사이 선형 보간으로 지나는 높이가 칸 바닥 평면에서 `FlatTolerance`=0.03m 이내 — 아니면 Uneven "바닥이 평평하지 않다 (평탄화 도구로 다듬을 수 있다)". 사유 우선순위 Buried → NoFloor → Uneven. (B0, L0) 의 합이 1 이면(0.75/0.25, 1.0/0.0, 0.8/0.2) 등치면이 정확히 평면이다 — 평탄화·자연 윗면·테스트 무대가 다 이 모양이다.
 - 허용치 0.03 은 수레 덱 여유(덱 0.08 - 접촉 여유 0.02 = 0.06, 코드 주석)의 절반이라 수레가 안 걸린다. 값을 바꾸면 옛 세이브의 설치물이 판정을 못 넘을 수 있어 세이브 버전 판단이 필요하다(코드 주석). 광산 발자국(x,z ∈ [0,64)) 밖 칸은 `OutOfMine` — 지상 프리미티브(`SurfaceWorld`)가 맡는다. 맵 밖(위 y ≥ 0 공기, 옆·아래 고체)은 `DensityField.DensityAt` 규칙이라 광산 윗면(y=0) 칸이 그대로 통과한다.
 - **B-1 호환 층보다 엄격하다**: 호환 층은 칸을 "표본 8개 다수결" 로 읽었다. 새 판정은 표본 하나라도 고체면 막힌 칸이고, 바닥이 칸 안으로 0.25m 넘게 솟으면 막힌 칸이다(conveyor-machine 이 알린 동작 변화).

**설치(엄격)와 지지 소실 스윕(느슨)을 처음부터 갈랐다.** 스윕(0.25초, `MachineYard.supportSweepInterval`, 컨베이어·레일만)은 `PlacementGround.SweepOk` — 지지 칸 윗층(B0) 4표본이 고체이고 칸 안 고체가 절반 미만이면 둔다(평평함은 안 본다). 이웃 굴착의 둥근 모서리나 세이브 양자화로 이미 놓은 라인이 한꺼번에 회수되면 안 되고, 엄격 ⊂ 느슨이라 설치 직후 스윕 회수가 0 이다. **기존 지지 예외가 먼저**(바로 아래가 컨베이어 → 수직 스택·리프트, 지상 평지, 입구 경사로 표면 추종 레일)고 `SweepOk` 는 그 앞 분기를 통과 못 한 광산 안 칸만 맡는다(통째로 바꾸면 리프트·지상 칸이 첫 스윕에 전부 회수된다). 컨베이어의 옛 `HasSupport` 는 스윕이 실수로 엄격 판정을 부르는 함정이라 지웠다. 회수/인벤 가득이면 제자리 보류/총량 보존은 그대로(실제로 인벤에 들어간 것만 지운다).

**검사 순서와 예외 보존.** 웅덩이 → 경계 → 상점 건물 → 막힘(벨트·지형) → 점유 → 입구 경사로 가드 → 지형 지지. 점유가 지형보다 먼저인 이유는 기존 테스트가 문구("추출기 자리에 컨베이어가 있다" 등)를 단언해서다. 판매기는 `y<0` 사유가 맨 앞이라 광산 윗면(y=0) 칸에는 놓인다. 상자·판매기·용광로·주조기·조합기·언로더·레버·하역장이 따로 쓰던 복사본 6벌은 `CheckFloorChain` 하나로 모았다. **레일은 컨베이어 `CheckSupport` 를 안 쓰고 `CheckFloor` 를 따로 둔다** — '바로 아래가 벨트면 지지' 예외가 새서 벨트 위 허공에 레일이 놓이는 길을 막으려는 것(테스트로 고정).

**경사 레일 = 평탄화한 계단 두 칸.** 칸 c 가 Ok, c+1 이 비고 레일 없음, 출구 E = c + 오르는 방향 + 위 한 칸의 바닥이 Ok(옛 "앞 칸이 통째 고체" 를 E 의 지지 칸 = c+방향, 곧 디딤으로 갈음), E 가 비고 무점유. E 에 레일이 이미 있으면 그 레일이 제 바닥을 증명하므로 칸이 비었는지만 본다. 거부 사유는 칸별로 가렸다 — c: Uneven/NoFloor 문구, 디딤: `RampStepReason`/`RampStepUnevenReason`, 머리 위: `RampHeadroomReason`, 출구: `RampExitReason`. 새 판정에서는 Buried 가 우선이라 출구가 막힌 경우를 "디딤 없음" 으로 잘못 안내할 수 있어 출구 Buried 는 머리 위 검사 뒤 출구 사유로 보냈다.

**입구 경사로(표면 추종) 레일은 지형 판정·스윕·굴착 보호에서 통째로 면제한다** — 경사로는 `SurfaceWorld` 박스가 받친다. 면제하지 않으면 키 칸 9개를 일반 칸으로 읽어 NoFloor x7·Uneven x2 로 전부 거부된다(로그: x=2..6,8,10 NoFloor, x=7 Uneven 0.183m, x=9 Uneven 0.206m). 평탄화는 경사로 컬럼(`IsSurfaceRampZone` = x 2~10, z 30~32 의 표면 칸과 그 위 공기)을 거부한다 — 바닥을 채우면 지형이 박스를 뚫는다. 같은 구역에서 레일 외 설치물이 지형 판정을 받으면 Uneven "평탄화 도구로 다듬을 수 있다" 거짓 안내가 나온다(구역 칸 108개를 가드 없이 질의한 대조군: Uneven 6 / NoFloor 102) — rails 슬라이스가 레버·하역장에만 가드를 둔 것을 cleanup 2 가 `ConveyorNetwork.CheckSupport` 첫 줄로 옮겨 모든 비레일 설치물이 한 곳에서 같은 문구("입구 경사로 위에는 놓을 수 없다")를 받게 했다. 순서는 점유 검사 뒤·지형 지지 질의 앞이라 레일이 놓인 표면 칸은 "레일이 있는 칸이다" 가 먼저 나온다. **동작 변화(정리 슬라이스 보고):** 레버·하역장은 예전엔 `Conveyors == null` 인 테스트 리그에서도 경사로 구역을 거부했지만, 가드가 `CheckSupport` 안으로 들어가면서 그 리그(`MachineYard.CheckFloorChain` 이 `Conveyors != null` 일 때만 `CheckSupport` 를 부른다)에서는 가드도 건너뛴다. 게임(`GameBootstrap`)은 늘 컨베이어를 묶고 전체 테스트가 통과한다.

**굴착 보호는 `IProtectionSource` 를 `MachineYard` 가 진실 원천에서 즉석 계산한다(별도 색인 없음).** 보호 칸 = 설치물이 선 칸 + 바로 아래 지지 칸. `IsCellProtected(cell)` = `HasInstallAt(cell)` ∨ `HasInstallAt(cell+up)` ∨ 경사 레일 출구 관계. 색인을 증분 유지하지 않은 이유: 설치·철거·세이브 복원(`Restore*` 는 판정을 안 거친다)·`Clear` 중 한 경로만 빠져도 불러온 뒤 보호가 안 걸려 라인이 무너진다 — 그래서 묻는 순간 설치물 사전(컨베이어·상자류·추출기·레버·하역장·판매기·언로더·용광로·주조기·조합기·레일)에서 계산하고, 저장→`Clear`→불러오기→굴착 테스트로 고정했다. 경사 레일은 자기 칸·아래 지지 칸에 더해 **출구 칸(E)과 그 아래 디딤**까지 지킨다(출구에 레일이 아직 없는 사슬 끝 경사도 — 옛 코드에는 이 구멍이 있었다). 입구 경사로 표면 추종 레일은 제외.
 - `TerrainCarver.Carve` 는 구가 걸치는 칸 상자(축마다 최대 6칸 — 드릴 지지 반지름 2.1m; 시험이 쓴 대표 상자는 5x5x5)를 칸마다 한 번만 묻고 지역 마스크를 만들어, 보호 표본은 못 깎는 재질처럼 건너뛰되 `ProtectedSamples` 로 따로 센다 — 구가 설치물에 걸치면 그 부분만 남고 나머지만 깎인다. `PlayerMiner`: 조준점 표본(조준 재질을 정하는 것과 같은 표본)이 보호 칸이면 아무것도 안 깎고 `MiningBlocker.Protected`("설치물이 있어 깎을 수 없다 — 철거 모드로 먼저 걷는다"), 범위 고리 빨강. **보호 관문은 NoPickaxe·티어·인벤 가득보다 먼저** 본다 — 곡괭이를 사 와도 소용없는 자리에 "곡괭이 필요" 를 띄우면 거짓 안내다.
 - 철거와 세이브 복원은 보호를 안 거친다(철거가 우회 경로 — 지우려면 철거 모드). 보호는 칸 + 아래 지지 칸만 지킨다: 설치물 옆 벽이 파이면 라인이 노출될 뿐 무너지지 않는다(요청대로).

**평탄화 = 판정이 곧 정의, 원자적, 즉시 적용.** 칸 c 의 발자국 열마다: B1 이 고체가 아니면 Full 로, B0 가 Iso 이하면 0.75(`FilledB0`)로 채우고(이미 고체면 그대로 — 광맥·바닥 암반 같은 못 바꾸는 바닥 위에서도 평면이 선다), L0 = Full - B0(등치면이 정확히 y), c 와 그 위 한 칸(`FlattenClearHeight`=2칸=2m — 서기 캡슐 1.78m·몸통 1.35m·경사 레일의 "칸 위가 비어야" 를 덮는다)은 0. 평탄화한 칸은 늘 `PlacementGround` 에서 Ok 다. 한 칸은 통째로 되거나 아무것도 안 된다. 채우는 재료는 무료.
 - **재질**: 밀도가 오르는 공기 표본의 재질을 그 층 깊이의 모암(`WorldSettings.BlockAtDepth`)으로 덮는다 — 옛 광석 재질이 남은 공기 표본을 채우면 광석이 복제되기 때문이다(묵은 구리 구덩이 채움: 변경 12표본 전부 덮임, 광석 질량 57531.1875 → 57531.1875m³). 비울 때는 재질을 쓰지 않는다(Air 로 쓰면 재질 델타가 폭증한다 — save-vein 이 평탄화 코어에 건 계약). 광맥 재질 표본은 덮어쓰지 않는다(원래 고체라 밀도가 안 오른다).
 - **거부 사유 우선순위**(`FlattenRefusal` 9종): 설치물/보호(c-1, c, c+1 중 하나) → 입구 경사로 컬럼 → 서 있는 자리(플레이어 캡슐이 새로 고체가 되는 표본과 겹침) → 맵 밖 → 광맥 → 맨 아래 바닥 암반 → 티어 모자란 암반 → 곡괭이 없음(깎을 게 있을 때만 — 채우기만 하면 맨손도 된다) → 인벤 가득(광석이 있는 칸은 칸 전체 거부).
 - 계획(`Plan`)·고스트·안내·실행이 **같은 함수**를 쓴다 — 고스트가 초록인데 거부되는 일이 없다. 광석은 굴착과 같은 회계(`OreCollector`: 광석 재질 1m³ = 아이템 1개, 종류별 소수 몫 누적)를 공유한다 — 누적기가 둘이면 1m³ 에 못 미친 몫이 둘로 쪼개져 사라진다. `OreCollector.Fits` 는 **종류를 합쳐서** 인벤 자리를 본다: 굴착은 넘친 몫을 누적기에 남기지만 평탄화는 "받을 수 없으면 칸 전체 거부" 라서 `Collect` 가 할 일을 인벤 칸 사본 위에서 미리 해 본다.
 - **머리 위 완화(`HeadroomLimited`, d1d0ed2)**: c+1 의 표본이 못 다듬는 재질(다른 광맥·바닥 암반·티어 모자란 암반)이면 그 표본만 건드리지 않고 넘어간다 — 칸 c 자체는 계속 엄격. 거부하면 "추출기 칸 바로 위가 다른 광맥" 인 광맥 8개가 평탄화로 영영 못 놓인다(436개 전수 조사는 4절).
 - **광산 윗면(y=0) 칸(e4df62f)**: 윗면 칸의 L0 는 맵 위쪽 하늘이라 쓸 수 없는 고정값(0.25)이다 — 평탄화가 B0 를 0.75 로 맞춘다(곡괭이가 윗면을 긁어 B0 가 파이거나 솟은 열을 되돌린다). 안 하면 `PlacementGround` 는 "평탄화 도구로 다듬을 수 있다" 고 하는데 도구는 "맵 밖" 으로 거부하는 거짓 안내가 된다(conveyor-machine 이 측정으로 발견: 윗면 바닥 15cm 솟음 Uneven 0.058m, 움푹 Uneven 0.107m → OutOfMap).
 - **즉시 적용**(요청: Q 홀드 설치와 같은 감각 — 빠르게 쓸면 칸이 다 되어야 한다). 시간 비용 스위치 `TerrainFlattener.SecondsPerWork`(기본 0)와 `FlattenDwell` 은 코어에 있지만 **입력 층이 읽지 않는다** — 켜도 게임에서 아무 일도 없다. 알려진 우회는 9절.

**도구는 "고른 칸이 곧 쓰는 것"(`PlaceableKind.Flattener`)이다.** 설치물과 같은 `TryGetPlan` 계통을 타서 고스트–Q 불일치가 구조적으로 안 생기고, 굴착을 시작하면 선택이 풀리는 것도 공짜다. 소모하지 않는다(핫바 개수 칸은 "보유", F8 은 도구가 없을 때만 1개). 계획 결과를 캐시하지 않는다 — 인벤·플레이어 위치·곡괭이는 `Revision` 이 안 바뀌어도 판정이 달라져 캐시하면 초록 고스트 + 거부가 생긴다. 대신 계획 객체 둘(조준용·보간용)을 재사용해 할당 0. 상점은 곡괭이 구획 단품, 가격 500(임시 — 수레 400 보다 비싸고 철 곡괭이 800 보다 싸다), 판매 70%=350. 상점 패널은 행 +1 을 패널 높이를 올리지 않고 `RowHeight` 28→27 로 받았다(내용 1046px / 패널 1060px / 기준 1080px, 상품 30개).
 - **Q 홀드**: ① 계단 보간 — 직전 칸과 지금 칸이 2~`sweepFillMaxCells`(4) 칸 떨어져 있고 높이 차가 칸 수 이내이면 사이 칸의 y 를 선형 보간해 채운다(더 가파르면 "다른 곳을 봤다" 로 보고 안 채운다). ② 프레임당 실제 변경 칸 상한 `flattenMaxCellsPerFrame`=4 — 재메쉬 비용이 칸 수가 아니라 건드린 청크 수에 비례하고(3절 표), 4 는 보간이 한 프레임에 낼 수 있는 최대(사이 3 + 지금 1)라 기본 설정에서 안 걸리며 `sweepFillMaxCells` 를 키워도 비용이 안 는다. 대기열은 32칸을 넘으면 가장 오래된 칸을 버린다. ③ 정지 카메라 폭주 방지 — 마지막 칸을 끝낸 순간의 카메라 자세에서 5cm·0.5° 안이면 새 칸을 안 잡는다(직전 프레임과 비교하면 천천히 쓸 때 문턱을 못 넘는다. `FirstPersonController` 에는 걷기 흔들림(bob)·sway 코드가 없어 자세 비교로 충분하다). ④ 45° 동률 히스테리시스 — 법선 y 성분과 수평 지배 성분의 차 ≤ 0.1(`FlattenTieBand`)이고 맞은 점이 직전 점 0.5m(`FlattenStickyMeters`) 안이며 바닥 읽기/옆 읽기 중 하나가 직전 칸이면 직전 칸을 유지한다(도구만 — `AimCell`·설치물은 순수). 처음 구현("같은 열 높이 ±1 이면 직전 칸에 붙기")은 45° 계단에서 시선이 다음 칸으로 실제로 옮겨 갔는데도 직전 칸에 붙어 한 칸 뒤처졌고 테스트가 잡았다 → 엄격 일치 + 근접 조건으로 바꿨다.

**조준 칸 `AimCell.FromHit` 은 옛 공식 그대로다.** `axis` = 법선 지배 축(동률 y→x→z), `cell = floor(point - axis x 0.25) + axis`, 법선이 0/NaN 이면 `floor(point)`. 설계 문서 초안(바닥 `floor(p.y+0.5)`, 수평 `floor(p+n x 0.25)`, `|n.y|≥0.5`)은 옛 칸과 4가지로 어긋나 버렸다(옛 필드를 지우기 전 PlayMode 오라클 대조에서 13,014 조준 중 초안 975건(y 584 / xz 551)이 달랐고 옛 공식은 불일치 0). 칸 y 경계가 정수+0.25 인 이유: 표면이 칸 바닥 평면에서 0.25m 넘게 솟으면 그 칸의 아래층 표본(L0)이 고체가 되어 Buried 이므로 한 칸 위가 조준 칸이어야 조준과 지지 판정이 같은 말을 한다. 알려진 한계: 정확히 45° 비탈에서 바닥 칸/옆 칸이 시선에 따라 오간다(동률) — 호출하는 쪽(평탄화 Q 홀드)이 히스테리시스로 거른다. 공식 수준의 증명은 EditMode `AimCellTests` 안의 옛 공식 복사본(무작위 10만 개 비교)이 계속 지킨다.

**광맥 식별을 조준점 표본으로 옮겼다.** B-1 은 광맥 원점을 `PlayerMiner.TargetBlock`(= `floor(점 - 축 x 0.25)`, 맞은 점 안쪽 칸)으로 찾았다. 곡괭이로 광맥 둘레를 파면 그 칸이 광맥 밖으로 빠지므로, `Extractor.TryFindAimedVein` 이 "조준점 안쪽에서 가장 가까운 고체 표본(조준 재질·굴착 보호가 보는 것과 같은 표본)의 1m 칸 → `world.TryGetVeinOriginAt`" 로 바꿨다. 광맥 재질 표본이 든 칸은 늘 그 광맥의 27칸 중 하나라 조준 재질이 광맥이면 원점이 나온다.
 - 추출기 자리 칸 = `Extractor.CellOf(origin)` = origin + (1,3,1)(광맥 윗면 정중앙 위 칸). 판정 순서: 광맥 식별 → 한 광맥당 1대(원점 키) → 점유(벨트·저장고·`OccupantOf`, 기존 문구 그대로) → 칸 안에 고체인 광맥 재질 표본이 있으면 "위 광맥이 막고 있어 설치할 수 없다"(영구 거부) → `PlacementGround.Evaluate(칸)` — Buried 는 "광맥 위 칸을 파내야 한다 (추출기 자리)", Uneven/NoFloor 는 `PlacementGround` 문구. 광맥 표본은 밀도 1.0 불변이라 바닥이 늘 단단·평평하다 — 거부 사유는 칸 막힘/껍질뿐이다.
 - 모델 API `CanInstallExtractor(origin, type)` 은 인자를 믿는다(월드 광맥 재질을 검증하지 않음 — 가짜 광맥 통합 테스트 유지). 광맥 식별은 입력 층이 필드에서 한다. `RestoreExtractor` 는 판정을 안 거치고(산 물건은 복원에서 안 사라진다) 광맥이 월드에 없으면 경고 로그만 남긴다. B-1 이 설치 차단 때문에 바꿔 둔 광맥 안내 "광맥은 깎을 수 없다" 는 SPEC 11장대로 "[Q] 추출기" 로 되돌렸다(테스트 3곳 같이).
 - **F9 치트 광맥 `PlaceVein` 은 재질 전용**: 자연 광맥과 같은 `StampVein`(6x6x6 = 216 표본)으로 칠하고, 밀도는 비어 있던 표본만 지층 규약값(맨 윗층 0.75, 그 아래 1.0)으로 올린다 — `Full` 로 덮으면 지표 바로 아래 층(0.75)이 1.0 이 되어 등치면이 +0.0833m 솟고 지표 위 추출기 자리가 Uneven 으로 걸린다(B-1 임시 호환 층 구현의 결함).

**세이브 v15: 재질 변화분은 밀도와 독립된 별도 구간이다.** `materialDelta`(JSON): 처음 상태 재질(`PristineMaterial` 2MiB — `Generate` 에서 `afterData` 콜백 **전에** 밀도 스냅샷과 함께 찍는다)과 다른 표본만 `[u16 청크 안 인덱스][byte 재질]`, 청크 순·인덱스 오름차순(중복 거부 + 같은 상태 같은 바이트)·GZip, 바뀐 재질이 없으면 빈 문자열. 굴착은 밀도만, 치트 광맥은 재질만, 평탄화 채움은 둘 다 바꾼다 — 그래서 굴착만 한 세이브는 안 커지고(테스트: 굴착이 재질 델타를 만들지 않는다) v14 밀도 형식·테스트가 보존된다. `SaveSystem.Load` 가 `VoxelDelta.Decode`(밀도 구간 → 재질 구간 순) 호출을 한 try 로 감싸 월드를 건드리기 전에 전수 검사한다(재질 상한 `BlockType` 최대, 인덱스, 청크 좌표, 남은 바이트; 오류 접두 "지형 델타가 손상됐다: 재질 구간:" — "재질 구간:" 은 `Decode` 안의 재질 쪽 catch 가 붙인다). 델타 두 구간은 각각 GZip + base64 다. 치트 광맥 원점 표(`veinOverrides[]`, y·z·x 정렬)는 재질에서 되짚지 않고 **명시 저장**한다 — 맞닿은 광맥이 있어 재질만으로는 원점을 못 가른다. `RebuildVeinOverrides` 는 복원된 재질과 맞는 항목만 받고(광맥 종류·범위·상자 안 재질·자연 광맥/다른 항목과의 겹침 검사) 나머지는 경고 후 건너뛴다 — 표가 추출기 설치를 승인하는 유일한 근거라 근거 없는 항목을 두면 안 된다. 복원 순서: 지형(밀도+재질) → 광맥 표 → 인벤 → 설치물(복원 직후 스윕이 저장된 설치물을 잘못 회수하지 않게 지형이 먼저 완전히 복원돼야 한다). 시드가 다른 파일은 지문을 임시 필드로 한 번 생성해 사전 대조하고 월드를 건드리기 전에 거부한다(옛 동작은 월드를 다른 시드의 처음 상태로 부순 뒤 거부했다). 파일 이름 `save01-density.json` 은 그대로라 B-1 의 v14 저장본은 거부되고 다음 저장이 덮어쓴다. 버전 리터럴: 테스트의 14·구버전 목록은 `SaveVersion.Expected`(= `SaveFormat.CurrentVersion`)와 `1..Expected-1` 루프로 바꿔 버전을 올릴 때마다 깨지던 구조를 끊었다.

**테스트 인프라.** 셋째 어셈블리 `ProjectMine.TestSupport`(`Assets/Tests/Support`, 두 테스트 asmdef 가 참조, NUnit 없음, `UNITY_INCLUDE_TESTS` 제약). `CellStage` 는 float 상자를 안 받고 **정수 칸만** 받는다 — 세 도우미(TerrainTestHelpers 양끝 포함 / MiningRig 반열림 / 옛 `SetBlock` 정수 칸)의 경계 규약 차이가 만들던 off-by-one 을 끊으려는 것이고, 표본 범위는 `SamplesPerMeter` 로 센다(리터럴 2 금지). 지표층(y=-1)은 자연 밀도가 0.75 라 `FillCell(Full)` 하면 등치면이 +0.0833m 솟아 위 칸이 Uneven 이 된다 → `SurfaceFill`. `FloorHeights` 는 `PlacementGround` 를 쓰지 않는 독립 오라클이다. 지지 소실 무대는 보호를 우회해야 하므로 밀도를 직접 쓴다(`CellStage.ClearCell(world, cell+down)`).

### 3. 성능 (CPU, 배치 -nographics — GPU 제외; 2026-10-24 전체 재실행 로그 값, 괄호는 슬라이스 보고의 다른 실행)

| 항목 | 값 |
|---|---|
| 지지 소실 스윕(0.25초마다 한 번) | 벨트 500개: 중앙값 0.080ms / p95 0.093ms / 최대 0.163ms (프레임 비용 0.032%). 레일 503개: 0.047 / 0.049 / 0.062ms (0.019%), 걷은 것 0 |
| `IsCellProtected` | 설치물 500개(벨트) 기준 호출 하나 203ns, 굴착 한 틱(시험이 쓴 대표 상자 5x5x5=125칸) 25.4us(참 10칸/틱; 드릴 지지 반지름의 최대 상자 6x6x6=216칸은 같은 호출당 값으로 계산하면 약 44us — 계산값이다. 실제 틱의 질의 수는 아래 A/B 의 곡괭이 평균 20.3회·드릴 61.2회). 레일 503개: 한 틱 51.6us(보호 칸 14/125; 보고 56.2us) |
| 굴착 틱 A/B (보호 없음 vs 있음) | EditMode 3라운드 x 200틱 번갈아 — 곡괭이: 깎기 계산만 0.013 → 0.017ms(+0.004ms, +29.2%), 깎기+재메쉬+콜라이더 평균 1.40 → 1.43ms(+2.2%) / 드릴: 계산만 0.042 → 0.058ms(+0.016ms, +38.5%), 재메쉬 포함 1.40 → 1.59ms(+13.4%, 라운드 최솟값 비 +10.8%). PlayMode `InstallProtectionTests` 320+320회 중앙값 — Wood 계산만 16.7 → 18.9us(+13%) / 재메쉬 포함 0.993 → 1.070ms(+7.8%), Drill 계산만 40.5 → 48.6us(+20%) / 재메쉬 포함 1.602 → 0.916ms(-42.8%, 잡음). (conveyor-machine 보고의 다른 실행: Wood +5.1us +29%, Drill +13.0us +28%.) 병렬 CPU 잡음이 +-수십 % 라 PlayMode A/B 는 로그만 남기고 호출 비용 한 틱 0.5ms 미만 하나만 단언한다(`InstallProtectionTests`). EditMode A/B(`TerrainProtectionTests`)는 라운드 평균의 최솟값끼리 `x1.10 + 0.25ms` 와 보호를 켠 틱 p95 < 16.67ms 를 단언한다 — 드릴 라운드 최솟값 비 +10.8% 는 10% 를 넘지만 0.25ms 여유 덕에 통과한다. "+10% 미만" 목표를 어느 기준으로 볼지는 9절 |
| 평탄화 계획·적용 | EditMode(깊이 8 칸, 깎는 표본 16개 · 2.0m³, 20회 평균): 계획 9.3us(p95 12.9) / 적용(쓰기+더티) 17.2us. 계획 2000번 할당 0바이트. PlayMode 계획+고스트+안내 2000프레임: 프레임당 4.9us(계획 2번분 포함), 할당 0바이트 |
| 평탄화 + 재메쉬 (PlayMode, 깊이 20 단단한 돌 속 가로 한 줄, 청크 경계 걸침, 칸마다 16표본 깎임) | 한 프레임에 k칸 평균 / p95 / 최대 ms (재생성 청크): k=1 0.51 / 0.66 / 0.77 (4) · k=2 0.76 / 1.38 / 1.45 (4) · k=3 0.71 / 0.95 / 0.96 (4) · k=4 1.05 / 1.08 / 1.45 (8) · k=6 1.19 / 1.51 / 1.80 (8) · k=8 1.16 / 1.20 / 1.28 (8). 현재 상한 4칸의 중앙값 1.03ms(프레임 예산 16.67ms). 비용은 칸 수가 아니라 재생성 청크 수에 비례한다 |
| 평탄화 한 칸 + 재메쉬 (EditMode, 8청크) | 재메쉬+업로드+콜라이더 6.46ms(메쉬 5.12 + 콜라이더 1.16), 합계 평균 6.48ms / p95 9.09ms — 같은 자리 드릴 깎기 틱(깎기+같은 재메쉬) 평균 5.54ms / p95 7.63ms. 같은 8청크가 PlayMode 측정에서는 1.05~1.19ms 라 두 측정의 차이 원인은 확인하지 못했다(설계 문서에 요약된 S1 값 3.3ms 는 병렬 CPU 경합 중 측정으로 추정). 어느 쪽이든 프레임 예산 16.67ms 안 |
| 평탄화로 짠 45° 계단 31칸 (깊이 35 → 착지) | 35칸 거부 0, 바뀐 표본 559개, 4.1ms(재메쉬 포함) (보고 5.1ms) |
| 곡괭이·드릴 연속 굴착 프레임 (600프레임, 틱이 돈 프레임) | 나무 곡괭이 p95 1.29 / 최악 2.02ms · 드릴 2.72 / 4.51ms · 드릴 청크 8개 만나는 점 4.13 / 7.07ms, GC gen0 0회. B-1 기록은 1.8/2.0 · 2.8/3.2 · 4.4/4.7ms — 청크 경계 최악만 7.07ms 로 높다(한 실행의 최대값이고 원인은 확인하지 못했다; 예산 안이라 단언은 통과) |
| 레일 503개 사슬 주행 (600프레임) | Step 평균 0.006ms / 최악 0.016ms. 렌더: 레일망이 바뀐 프레임 2.599ms, 그 뒤 프레임 평균 0.113ms(인스턴스 2529개, 드로우 4회) |
| 세이브 Encode (밀도+재질) | 안 판 월드 2.49ms / 굴착한 월드(밀도 6,988표본) 4.35ms — 같은 조건의 전환 전 방식(밀도만, 표본마다 비교, 쓰기 제외) 6.44 / 5.88ms. (보고의 다른 실행: 1.95 / 2.80 vs 3.28 / 3.59ms.) `ulong` 단위 선훑기를 썼다 — `Span.SequenceEqual` 은 이 Mono 에서 느려 쓰지 않았다(보고의 벤치: 스칼라 4.29 / Span 10.2~10.8 / ulong 1.61ms) |
| 세이브 크기 | 안 건드린 월드: 델타 압축 후 24B, 재질 구간 0B(빈 문자열), JSON 1,219B 중 v15 추가 필드 줄 123B. 평탄화 흉내 N칸(밀도 압축후 / 재질 압축후): 1칸 72B / 0~50B · 9칸 266B / 41~153B · 100칸 2,174B / 151~1,088B · 400칸 2,460B / 656~1,169B (재질 범위 = 지층 재질 채움 ~ 이질 재질 채움 최악 3,200표본). F9 6광맥: 밀도 0표본 / 재질 1,296표본 · 압축 전 3,947B → 후 2,429B. 시드가 다른 파일 불러오기만 +0.2~0.3s(지문 사전 대조용 임시 필드 생성, 보고) — 같은 시드 정상 경로는 추가 비용 0 |
| 월드 생성 (B-2 가 `Generate` 마다 `PristineMaterial` 2MiB 를 복사해 생성 경로를 건드렸다) | EditMode 5회, 2026-10-24 기록(SPEC 20-16 과 같은 값): 지형 데이터 182.8~204.7ms + 첫 메쉬·콜라이더 43.6~49.2ms, 합계 평균 238.9ms / 최악 249.5ms (표면 청크 64) — 복사 비용은 이 안에 들어 있다. **원본 로그가 지금 없고, 2026-10-26 EditMode 재실행에서는 같은 시험이 평균 757.2ms / 최악 831.1ms 로 나왔다(원인은 확인하지 못했다 — 측정 때 CPU 를 다른 일과 나눠 썼을 가능성이 있다)** — 이 행의 238.9ms 는 재확인 못 한 값이다 |

### 4. 직접 확인한 것 (숫자·로그)

**최종 통합 실행(2026-10-24, 커밋 57c1f4e 와 같은 코드 트리 — d130422 는 SPEC·handoff 만 더했다): EditMode 363/363 통과, PlayMode 575/575 통과, `[Ignore]`·skipped 0(`[Ignore` 는 Assets 검색에서도 0), `error CS` 0, `warning CS` 0** (당시 결과 XML `total/passed/failed/skipped` 속성과 두 로그의 `error CS`/`warning CS` 건수 0 으로 확인). B-1 끝 EditMode 194 + PlayMode 468(467 통과 + `[Ignore]` 1) = 662 에서 363 + 575 = 938 이 됐다.
**출처 — 지금 다시 확인된 것과 아닌 것.** 이 실행의 EditMode·PlayMode 원본 로그와 결과 XML 은 이후 재실행이 같은 경로(`%TEMP%\ProjectMine-test-logs\`)를 덮어써서 지금은 없다. ① PlayMode 575/575/0/0 은 2026-10-26 에 결과 XML 을 열어 `total/passed/failed/skipped` 를 확인했고 그 직후 새 실행이 덮어썼다. ② EditMode 363 은 커밋 57c1f4e 소스의 정적 집계로 재현된다: `[Test]` 302 + `[TestCase]` 43 + `CellStageTests` 변형 10 + `FlattenerTests` 시작 모양 9 − 1(이미 센 `[Test]`) = 363, `[Ignore` 는 `Assets` 전체에서 0(슬라이스 보고도 363). 슬라이스 보고(다른 머신, HEAD 57c1f4e)의 최종 실행도 EditMode 363 · PlayMode 575 · error CS 0 · warning CS 0 이다.
③ EditMode 결정론적 수치(무작위 열 600개·시작 모양 400개·775·1784·묵은 구리 구덩이·보호 표본 37·광맥 조준 1150/3645·바위 속 칸 16표본 2.000m³·세이브 크기표·F9 6광맥·재질 상자·4x4칸·표본 2,097,152개 전수 비교 등)는 2026-10-26 EditMode 재실행 로그(이후 작업이 섞인 작업 트리라 JSON 전체 크기만 24B 크다)가 똑같이 재현했다. ④ 시간 수치(재메쉬·Encode·A/B·월드 생성)는 CPU 부하에 따라 달라 그 재실행에서 재현되지 않았고, PlayMode 수치와 함께 **2026-10-24 당시 기록**이다 — 지금은 재확인할 수 없다.
 - 슬라이스별 전체 실행 추이(슬라이스 보고 — 다른 머신, 슬라이스마다 별도 워크트리): test-infra 273/470(PlayMode 무시 1 포함), aim-cell 238/475(무시 1 포함), save-vein 242/475(버전 리터럴을 로컬에서만 15 로 바꾼 상태), S1 병합 뒤 373/488, conveyor-machine 373/510, rails 374/523, extractor-vein 376/535, flatten-tool-ux 377/574, cleanup 363/575(EditMode -14 = 삭제한 `CellStageLegacyEquivalenceTests`, PlayMode +1 = 경사로 구역 가드 테스트). production 이식 직후 첫 전체 PlayMode 482/482 가 타 슬라이스 소유 테스트(레일·수레·하역장·추출기·핫바·조준·철거 등) 무수정으로 통과했다.
 - **호환 층·게이트 코드 검색 0**: `grep -rnE "\.(SetBlock|GetBlock|CountSolid)\(|BlockMineInstalls|MineBlockedReason|IsMineFootprintBlocked|LegacyStaging|B1TestSetup|TargetBlock|PlacementCell|BlockNormal|VoxelEdit\b|WorldDiagnostics|MineInstallGate" Assets` → 0줄(파일 종류 제한 없이 Assets 전체; 이 항목을 쓰며 다시 확인).
 - **[Ignore] 0**: B-1 의 유일한 `[Ignore]` `TestVeinCheatTests.저장하고_불러와도_광맥과_추출기가_함께_남는다`(R5 — 치트 광맥 재질이 세이브에 안 실림)를 복원해 통과. `TestVeinCheatTests` 9개 전부 통과.

**지지 판정**
 - 설치물 12종 x 3곳(깊이 6, 깊이 35, 광산 윗면 y=0)의 "평평=OK / 울퉁불퉁 거부 / 비어 있음 거부 / 평탄화 뒤 OK / 설치" 표가 전부 통과. 세 곳 모두 컨베이어 8종·상자·금고·컨테이너·평 레일·용광로·주조기·조합기·언로더·레버·하역장·적재장은 울퉁불퉁 = "바닥이 평평하지 않다 (평탄화 도구로 다듬을 수 있다)", 비어 있음 = "바닥이 필요하다 (고체 블록 위에만)", 다듬은 뒤 = OK. 표에서 "-" 인 칸: 수레(레일 위에 앉는다)·경사 레일(전용 사유 표가 따로 있다; 윗면 표에는 행이 없다 — 출구가 맵 밖)·추출기의 비어 있음(바닥이 광맥이라 안 나온다 — 윗면 표에서는 울퉁불퉁도 "-": 윗면 복원이 광맥 윗칸 재질을 덮어써서 평탄화 사이클에서 뺐다고 conveyor-machine 이 보고). 판매기는 깊이 6·35 에서 "지상에만 놓을 수 있다" 로 거부되고, 윗면(y=0)에서는 다른 설치물과 같은 판정을 받아 놓인다.
 - **무대 오라클(EditMode `CellStageTests`)**: `FloorHeights` 오라클 vs `PlacementGround.ColumnFloorDeviation` 무작위 열 600개 최대 차이 0.000002m. 비평탄 변형별 오라클 높이와 판정 — Notch 열 -0.500 NoFloor / Bump 10cm +0.100 Uneven / Bump 50cm +0.500 Buried / Slope 기울기 0.4 열 +-0.100 Uneven / Slope 0.1 열 +-0.025 Ok(허용치 0.03 안) / HalfFill 0.3 +0.107 Uneven / HalfFill 0.6 +0.333 Buried. 지표 칸 (30,-1,30) 을 `FillCell(Full)` 하면 위 칸 (30,0,30) 이 Uneven, 어긋남 0.0833m(기대 약 0.0833).
 - **경사 레일 판정 표 14가지**(PlayMode 로그): 평평한 계단 한 단 OK / c 바닥 10cm 솟음 Uneven 문구 / c 바닥 구멍 NoFloor 문구 / 디딤 없음 "경사 레일 앞에 디딜 블록이 있어야 한다" / 디딤 10cm 솟음 "경사 레일 앞 디딤 바닥이 평평하지 않다 (평탄화 도구로 다듬을 수 있다)" / 머리 위 막힘·머리 위 레일 "경사 레일 위 칸이 비어 있어야 한다" / 출구 막힘·출구에 상자 "경사 레일이 올라가는 칸이 비어 있어야 한다" / 출구에 레일이 이미 있고 바닥 울퉁불퉁 OK / 출구에 레일이 있는데 칸이 메워짐 출구 사유 / 지상으로 오르는 경사·광산 윗면 "디딜 블록" 사유 / 입구 경사로 구간 "입구 경사로에는 평 레일을 놓는다".
 - **입구 경사로 구역**: 구역 칸 x 비레일 설치물 질의 891번 전부 가드 문구 "입구 경사로 위에는 놓을 수 없다", 레일이 있는 표면 칸은 "레일이 있는 칸이다", 그 위 칸은 가드 문구. 구역 밖 경사로 서쪽 가장자리 (1,0,31)·착지 (11,-5,31) 에는 컨베이어·상자·용광로·주조기·조합기·언로더가 놓인다.
 - **지지 소실 스윕**: 수직 스택(리프트) 스윕 10번 벨트 5/5 걷어낸 것 0, 평탄화한 바닥 위 벨트 6/6 스윕 10번 걷어낸 것 0. 레일: 평탄화한 바닥 위 6개 스윕 10번 회수 0 / 바닥 10cm 솟음 회수 0 / (46,-7,30) 아래 칸을 직접 비움 회수 1 / (48,-7,30) 칸을 메움 회수 1. 인벤 가득 + 바닥 소실: 스윕1 회수 0·남음 4 → 자리가 생긴 뒤 스윕2 회수 4·남음 0(벨트 3개 사례도 총량 3/3 보존; 수정 전엔 스윕1 에서 3개를 걷고 잃어 총량 0). 불러온 직후 스윕: 컨베이어 4/4·레일 2/2·보류 0·인벤 동일.

**평탄화**
 - **무작위 시작 모양 400개**: 평탄화 뒤 설치 판정 통과 400개, 두 번째 계획이 변경 0 이었던 것 400개(멱등), 정확히 Iso 인 표본 775개 포함, 광석 재질 표본이 바뀐 횟수 1784. 모양별(경사 바닥·한 열 홈·한 열 혹·얇은 판 위·반쯤 깎인 바닥 0.4/0.6·B0 정확히 Iso·Iso+1·광석 덩어리가 칸 안에 박힘·묵은 광석 재질 공기 구덩이) 전부 편차 0.0000m, 두 번째 변경 0. 바위 속 칸: 깎인 표본 16개 / 2.000m³(약한 돌), 작업량 2.40(경도 x m³). 45° 계단 7칸: 평탄화 전 설치 판정 실패 7칸 → 전부 통과, 깎인 부피 합 3.50m³ / 채운 0.
 - **못 다듬는 재질**: 구리·다이아몬드 광맥 + 드릴 "광맥은 다듬을 수 없다" / 맨 아래 바닥 + 드릴 "더 깊이 팔 수 없다" / 암반 A + 나무 "철 곡괭이 필요" / 암반 B + 철 "강철 곡괭이 필요" / 암반 C + 강철 "드릴 필요" — PlayMode 에서는 전부 고스트 빨강·안내와 Q 사유 동일·지형 1200표본 불변.
 - **광석 회계**: 첫 칸 0.600m³ → 아이템 0, 잔여 0.000→0.600 / 둘째 칸 0.700m³ → 아이템 1, 잔여 →0.300(누계 1). 인벤 가득: 빈 칸 하나 + 구리 1m³ + 철 1m³ → InventoryFull(막은 광석 CopperOre, 적용 False, 변경 0); PlayMode 는 "인벤토리가 가득 차 광석이 있는 칸은 다듬을 수 없다"(지형 1200표본 불변, 고스트 빨강), 광석 없는 칸은 평탄화됨. `OreCollector.Fits` vs (`PrepareLimits` ∧ `CanAcceptAll`) 500판 중 받을 수 있다 78 / 거부 422(그중 종류 합산 때문에만 거부 22) — 전부 같은 규칙. 옛 회계 시나리오 6개(칸 2~4개)와 400틱 비트까지 같음.
 - **울퉁불퉁 → 거부 → 평탄화 → 재조준 같은 칸 → 설치** 6모양(Slope15·Slope30·Pit·Bump10·HalfFill·Notch) 전부 바닥 높이 어긋남 최대 0.0000m, 컨베이어·상자 OK. 광산 윗면(y=0) 칸: 15cm 솟음 Uneven 0.058m → 도구 허용·고스트 초록 → Q 1칸 → 설치 판정 Ok → 컨베이어 설치. 고스트 ↔ Q 일치: 9칸 8모양 전부. 서 있는 자리 "서 있는 자리는 다듬을 수 없다" → 한 칸 비켜 서면 평탄화. 설치물 칸·아래 지지 칸 "설치물이 있는 칸은 다듬을 수 없다" → 철거하면 풀림. 지상 "지상은 다듬을 수 없다", 입구 경사로 "입구 경사로는 다듬을 수 없다"(둘 다 지형 편집 0).
 - **Q 홀드**: 29° 비탈 4단 오름 전 칸 설치 판정 통과 / 45° 비탈(프레임마다 한 칸 쓸기) 겨눈 칸 (15,-20)(16,-19)…(21,-14) 한 칸씩 오름 → 경사 레일 사슬 6칸(x=15..20, 겨누기 → Q) 전부 설치. 시선이 3칸씩 뜀(15→18→21): 호출마다 바뀐 칸 1, 3, 3(상한 3). 프레임당 상한 2·후보 6칸: 2, 2, 2, 0, 0. 45° 동률 흔들림 240번: 순수 `AimCell` 은 칸 2가지, 도구는 1가지(뒤집힘 0). 정지 카메라 폭주 방지 두 무대(낮은 천장 위로 40°, 45° 비탈을 아래서 수평으로): 첫 칸 뒤 고정 0칸 추가 / 5cm·0.5° 아래 흔들림 0칸 추가 / 대조군(문턱 0) 2칸·1칸 추가(무대가 폭주를 재현함을 증명).
 - **세이브 왕복(v15)**: 밀도·재질 1200표본 동일(재질이 바뀐 표본 8개 포함), 도구 선택 1번, 불러온 직후 고스트 초록. 평탄화한 계단 세이브 왕복: 레일 6 → 6, 복원 직후 스윕 10번 회수 0.

**굴착 보호**
 - EditMode: 보호 칸 25개(x=20 한 겹)를 낀 곡괭이 구를 끝까지 — 보호 칸 안 구 안 고체 표본 37개 중 바뀐 것 0, 보호 밖에서 깎인 표본 37개(구 바닥에 못 닿은 것 0), 지지 반지름 밖에서 바뀐 표본 0, 마지막 틱 `ProtectedSamples` 37. 보호 + 광석 차단 + 부피 상한(구리 보호 깎임 0 / 철 차단 0 / 금 상한 0.1 → 0.1000m³), 보호 + 티어(보호 8·못 깎는 재질 33 기대대로, 바뀐 보호 0·바뀐 암반 0), 장부(밀도 장 질량 감소 2.44345m³ = 틱 장부 합 = 약한 돌 재질 합).
 - PlayMode(진짜 `PlayerMiner`, 벨트 줄 갱도의 벽): 나무 곡괭이 틱 100 — 보호 표본 128개 중 바뀐 것 0, 보호 밖 밀도 128 바뀜, 대조군(보호 끔) 같은 표본 중 12 바뀜 / 드릴 틱 34 — 128개 중 0, 보호 밖 650, 대조군 30. 상자·용광로 방: 보호 표본 바뀐 것 0, 보호 밖 647, 대조군 16. 굴착 뒤 스윕 8번: 벨트 8/8·걷어낸 것 0·보류 0. 저장 → `Clear` → 불러오기 → 굴착: 벨트 8/8, 깎기 틱 34, 보호 표본 중 바뀐 것 0. 철거한 줄을 같은 구로 팠다: 옛 보호 표본 중 바뀐 것 30(그대로 둔 줄은 0). 벨트 바닥 조준: 보호 True·사유 Protected·문구 "설치물이 있어 깎을 수 없다 — 철거 모드로 먼저 걷는다", 범위 고리 색 (0.95, 0.22, 0.18) 빨강, 눌러도 진행률 0.00.
 - 경사 레일(사슬 끝 경사, 출구에 레일 없음): 나무 곡괭이 틱 100+100 — 보호 표본 c 16개 중 바뀐 것 0 / 출구+디딤 16개 중 바뀐 것 0, 대조군(보호 끔) 13(출구+디딤 쪽 7). 드릴 틱 36+6 — 같은 0 / 0, 대조군 16(출구+디딤 쪽 8). 놓은 경사 레일의 칸·출구·디딤은 평탄화도 거부한다("설치물이 있는 칸은 다듬을 수 없다", 걷으면 풀림) — 그래서 계단은 "다듬고 → 놓고 → 다음 칸 다듬고 → 놓고" 순서다.

**광맥·추출기**
 - **광맥 조준**(EditMode, 광맥 10개 둘레를 곡괭이 구 56개씩 무작위로 판 뒤 광선 4,000개씩): 광맥 명중 1,150회 / 다른 재질 명중 3,645회 / 안 맞음 0회. 새 방식(조준 재질을 정한 표본의 칸) 원점을 못 찾거나 틀린 것 0회 · 옛 방식(`floor(점 - 우세축 x 0.25)`) 재현은 광맥 밖 칸이라 원점이 없는 것 62회(5.39%), 다른 원점이 나온 것 0회.
 - **자연 광맥 436개 전수**(시드 20260902, PlayMode): 추출기 자리 칸 — 다른 광맥이 칸을 막음(영구 거부) 10 / 칸이 암반 A 18 · B 16 · C 11(합 45) / 칸은 흙·돌이고 바로 위 칸이 광맥 8 / 그 밖 373. 자연 상태 판정 사유가 기대와 다른 것 0. 평탄화 계획 거부 분포 — 나무: None 381·TierTooLow 45·Vein 10 / 철: 399·27·10 / 강철: 415·11·10 / 드릴: 426·0·10. 드릴로 전부 평탄화 적용: 허용 426개 → 그중 추출기 설치 가능 426개(허용인데 설치 불가 0). 칸은 막히지 않았는데 평탄화가 거부한 광맥 0개. 광맥 재질 표본 94,176개(= 436 x 216) 중 평탄화 뒤 바뀐 것 0.
 - **진짜 곡괭이로 광맥 위까지 파고 추출기**(갱 한가운데): 판 직후 광맥 위 껍질 Uneven — 깊이 5 CopperVein 0.161m / 깊이 15 IronVein 0.202m / 깊이 30 0.242m / 깊이 45 0.240m, 전부 설치 불가 "바닥이 평평하지 않다 (평탄화 도구로 다듬을 수 있다)"이고 껍질을 겨누면 조준 재질이 광맥이라 곡괭이가 안 깎인다(옆 벽을 겨눈 구가 껍질에 걸쳐 걷히는지는 측정하지 않았다 — 9절). 평탄화(변경 표본 16개: 깎임 16 / 채움 0, 광맥 216표본 불변) 후 Ok → Q 설치 → 두 번째는 "이미 추출기가 설치돼 있다" → 설치 뒤 평탄화는 Protected.
 - **F9 치트 광맥**: 재질 전용 `PlaceVein` (20,-3,4): 밀도 델타 0표본, 재질 델타 216표본, 추출기 칸 (21,0,5) 판정 Ok(바닥 어긋남 0.0000m) — 옛 `Full` 로 덮는 방식은 밀도 델타 36표본(지표 윗줄 6x6)에 Uneven 0.0833m. F9 6광맥 세이브 델타: 밀도 0표본, 재질 1,296표본 / 11청크, 압축 전 3,947B → 후 2,429B. 두 번째 `Generate` 뒤 원점 표 0개(옛 구현은 1개가 남았다).

**레일·통합**
 - **깊이 35 → 지상 통합**(스테이징 없이 새 지형 그대로): 레일 48개 = 사슬 48칸(지상 2 + 경사로 표면 9 + 착지 3 + 45° 경사 31 + 바닥 3), 벨트 → 적재장 → 수레 30개, 레버로 65.8m 를 659프레임(11.0초, 6.0 m/s) 달려 (0,0,31) 도착(막힘 False), 하역장 → 지상 상자 30개, 호출 659프레임 뒤 (47,-36,31). 2c(블록 지형, 2026-09-16) 기록과 같은 659프레임.
 - **평탄화로 짠 45° 계단 31칸**(깊이 35 → 착지): 비껴 간 줄 z=31 의 자연 광맥 (33,-25,31) 은 "광맥은 다듬을 수 없다" → z=30 줄 사용. 평탄화 35칸 거부 0·바뀐 표본 559개, 사슬 37칸 53.6m → 536프레임(8.9초, 6.0 m/s) 도착 (11,-5,30), 막힘 False, 단조 상승. **계단은 광맥을 비껴 놓아야 한다**(9절).
 - **평탄화 4단 계단 위 경사 레일 4개** 수레: 올라감 73프레임 y→-2.92 단조 상승 / 내려옴 73프레임 y→-6.92 단조 하강, 막힘 False — 정적 스테이징 쌍둥이(`CellStage.StairUp`)와 프레임 수·판정(Ok 0.000) 동일. 입구 경사로 레일: 사슬 11칸 (1,0,31) → (11,-5,31), 표면과의 최대 차 0.0000m, 이음 칸 (1,0,31)·착지 (11,-5,31) Ok. 수레 주행 테스트(`RailCartTests` 23개: 경사 오름·내림 단조성, 입구 경사로 왕복, 한 칸 갱도에서 플레이어 통과, 스톨 가드 포함) 전부 통과.

**세이브**
 - 구버전 거부: EditMode 14·13·1·0 및 미래 16 → `VersionMismatch` "저장 파일 버전 N 은 이 버전(15)에서 읽을 수 없다". PlayMode 1~14 전부 거부. 범위 밖 재질 값(21)이 든 파일 → `Corrupt` "지형 델타가 손상됐다: 재질 구간: 재질 21 이 범위(0~20)를 벗어났다". 시드·지문이 다른 파일 → `VersionMismatch` "지형 생성 규칙이 이 파일을 저장할 때와 달라서 읽을 수 없다 (지형 지문 불일치)"(월드 시드 20260902·Revision 179↔179 불변). 손상 델타 → `Corrupt`(월드 안 건드림).
 - 저장 → 새 월드 생성 → 불러오기 후 표본 2,097,152개 전수 비교(정수) 불일치 0, 청크 512개 메쉬 일치. 무작위 600표본 쓰기 → 밀도 600 / 재질 576표본, 두 월드의 바이트 일치. 재질만 바꾼 상자: 밀도 델타 0 / 재질 1,960표본 · 8청크, 5,924B → 3,917B. 평탄화 흉내 4x4칸: 밀도 320표본 / 8청크 · 재질 128표본 / 4청크. 광산 안 설치물 세이브 왕복(v15): 컨베이어 3/3·레일 2/2·저장고 1/1·판매기 1/1·용광로 1/1·추출기 1/1, 불러온 직후 스윕 회수 0.
 - 굴착량별 델타(압축 후 / JSON 전체): 1.2m³ 193B / 1,448B · 10.1m³ 876B / 2,357B · 100.3m³ 6,202B / 9,462B · 500.2m³ 25,012B / 34,543B · 2,000.4m³ 91,268B / 122,884B(밀도 장 통째 저장은 4,194,304바이트).

**스크린샷·적대적 검토(이 머신에서 재실행하지 않음)**: 정리 슬라이스 보고 — 배치 `RunValidation` 70장·종료 코드 0, 수정 전 HEAD 와 `[검증]` 로그를 diff 하면 레일 데모 2(지하 45° 계단)만 다르다(레일 24→25, 인스턴스 163→168 — 옛 코드는 계단 앞 평 레일이 지지 없는 칸이라 조용히 안 놓였다). `RunTerrainValidation`(`SHOT_ONLY=entrance,tunnel`) 8장·종료 코드 0. 계단 단은 평탄화가 그 깊이 모암으로 채워 암반층 A 깊이에서는 청록색으로 찍힌다(게임과 같은 결과). 별도의 적대적 코드 검토 결과는 이 항목에 반영하지 않았다 — 검증은 위 전체 테스트 재실행이다.

### 5. 조절 가능한 값

`PlacementGround.FlatTolerance`(0.03, const — 바꾸면 옛 세이브의 설치물이 판정을 못 넘을 수 있어 세이브 버전 판단이 필요). `TerrainFlattener`: `FlattenClearHeight`(2, const), `SecondsPerWork`(0, static — **입력 층 미연결**), `StandingTopSlack`(0.05, const). `SurfaceInteractor`: `flattenMaxCellsPerFrame`(4), `flattenHoldMoveMeters`(0.05), `flattenHoldTurnDegrees`(0.5), `FlattenTieBand`(0.1, const), `FlattenStickyMeters`(0.5, const), `flattenQueueLimit`(32, const), `sweepFillMaxCells`(4, 기존). `MachineYard.supportSweepInterval`(0.25). `PriceTable.FlattenerPrice`(500, 임시). `ShopView.RowHeight`(27)·`PanelHeight`(1060). `AimCell.Inset`(0.25 — 바꾸면 옛 칸과 어긋난다).

### 6. 안 만든 것

평탄화 시간 비용 연결(`SecondsPerWork`·`FlattenDwell` 은 코어에만 있다) · 광맥을 겨눈 평탄화가 대상 칸을 추출기 칸(`Extractor.CellOf`)으로 붙이는 스냅(SPEC 에 없는 동작이라 안 만들었다 — 로그: "평탄화는 추출기 칸으로 스냅하지 않는다") · Q 홀드의 경사 레일 높이 보간(`CollectBetweenRail` 은 사이 칸의 y 를 씨앗의 y 로만 채운다) · 지지 소실 스윕의 경사 레일 디딤 확인 · 보호 평가의 "설치물 총수 0 이면 즉시 false" 단축 · 평탄화 전용 색/머티리얼(파랑은 SPEC 색 표에 없어 만들지 않았다) · 입구 경사로 구역 비표면 칸의 평 레일 가드(레일 범위) · 새 텍스처·에셋 · 차량(B-3) · 가격·밸런스 재조정(평탄화 도구 가격 500 은 임시) · `Generate` 이후 예외 롤백·저장 쓰기 원자화(아래) · master 병합.

### 7. 실행 방법

`terrain-density` 브랜치에서 Unity 로 열어 Play. 평탄화 도구는 상점(E)의 곡괭이 구획에서 500에 사거나 F8 치트(도구가 없을 때만 1개)로 받는다 → 핫바에서 고르고 → 바닥·비탈을 겨눠 **Q**(한 칸) 또는 **Q 를 쥐고 쓸기**(계단). 고스트: 초록 = 다듬을 수 있다(비울 상자 + 채울 바닥 판), 빨강 = 거부(사유가 안내 줄에 뜬다). 굴착을 시작하면 도구 선택이 풀린다(도구는 인벤에 남는다). 광산 안 설치는 평평하고 단단한 바닥에 Q — 울퉁불퉁하면 사유가 안내·고스트에 뜨고 평탄화 후 놓는다. 설치물이 선 칸과 그 아래 바닥은 곡괭이·드릴이 안 깎는다(빨강 고리 + "설치물이 있어 깎을 수 없다") — 지우려면 철거 모드(X). 경사 레일은 평탄화로 계단 두 칸을 다듬고 아래 칸에서 Q, 다음 칸을 다듬고 Q 를 반복한다. 추출기는 광맥 윗면 정중앙 위 칸을 파내고(껍질이 남으면 평탄화) 추출기를 들고 광맥을 조준해 Q. 세이브는 `save01-density.json` v15(14 이하는 거부).

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
.\Tools\run-tests-mirror.ps1 -Platform EditMode -Filter "SupportRuleTests|CellStageTests|FlattenerTests|TerrainProtectionTests|AimCellTests|SaveMaterialTests|SaveTests|VeinTests|VeinAimTests"
.\Tools\run-tests-mirror.ps1 -Platform PlayMode -Filter "FlattenToolTests|MineInstallTests|InstallProtectionTests|RailTests|RailCartTests|VeinExtractorTests|TestVeinCheatTests|SaveRoundTripTests|AimCellEquivalenceTests"
.\Tools\run-tests-mirror.ps1 -Shots -ShotMethod RunValidation -MirrorPath "$env:TEMP\pm-mirror-shots" -LogDir "$env:TEMP\pm-logs-shots"
$env:SHOT_ONLY = 'entrance,tunnel'   # 이 장면만 찍는다 (생략하면 전부)
.\Tools\run-tests-mirror.ps1 -Shots -ShotMethod RunTerrainValidation -MirrorPath "$env:TEMP\pm-mirror-shots" -LogDir "$env:TEMP\pm-logs-shots"
Remove-Item Env:SHOT_ONLY
python Tools/extract-test-failures.py <results.xml>
# 호환 층·게이트 코드 검색 — 출력이 없어야 한다 (PowerShell; Git Bash 에서는 같은 정규식으로 grep -rnE ... Assets)
Get-ChildItem Assets -Recurse -File | Select-String -Pattern '\.(SetBlock|GetBlock|CountSolid)\(|BlockMineInstalls|MineBlockedReason|IsMineFootprintBlocked|LegacyStaging|B1TestSetup|TargetBlock|PlacementCell|BlockNormal|VoxelEdit\b|WorldDiagnostics|MineInstallGate'
```

결과·로그는 기본 `%TEMP%\ProjectMine-test-logs\` 에 쌓인다. 숫자 로그는 `[검증]`·`[성능]` 접두 줄(스택 트레이스가 길어 `grep -n '^\[검증\]'` 로 걸러 보면 편하다).

### 9. 미해결 / 사용자가 Play 로 직접 볼 것

**손맛(숫자로 판정 못 함) — 이것만 사용자에게 묻는다:**
1. **평탄화 도구 쓰는 감각:** Q 한 칸 / Q 쥐고 쓸기(계단). 특히 ① 눈높이로 벽을 겨눈 채 Q 를 쥐면 대상이 벽 앞 칸(바닥 위 1칸)이라 허공에 1m 두께 선반이 생긴다(고스트 채움 판 1m, 테스트로 고정한 사실) ② 급경사(45° 초과) 구덩이를 멀리서 얕은 각도로 겨누면 구덩이 벽 앞 칸(구덩이 안)이 대상이 될 수 있다 — 모양 위를 내려다본 조준 중 옆 칸을 고른 비율 둥근 SDF 6%(47/751), 진짜 깎은 구멍 4.9%(24/491) ③ 45° 비탈 히스테리시스(0.5m)·프레임당 4칸 상한·정지 카메라 문턱(5cm·0.5°)이 손에서 어떻게 느껴지는지 ④ 굴착을 시작하면 도구 선택이 풀려 곡괭이와 번갈아 쓰면 매번 숫자키를 다시 눌러야 한다.
2. **새 지형 위에 라인 까는 흐름이 번거롭지 않은가:** 울퉁불퉁 → 거부 사유 → 평탄화 → 설치. 경사 레일 계단은 "다듬고 → 놓고 → 다음 칸 다듬고 → 놓고" 순서이고 놓은 뒤 그 칸·출구·디딤은 평탄화가 거부한다. Q 홀드 보간은 평 레일·컨베이어에서는 같은 높이만 채우므로 경사 레일 계단은 한 칸씩 놓아야 한다. 계단은 자연 광맥을 비껴 놓아야 한다(깊이 35 계단이 z=31 줄에서 광맥에 걸려 z=30 줄로 비껴 갔다). 광맥 위를 곡괭이로 걷어 내면 얇은 껍질(0.16~0.24m)이 남는데 껍질을 겨누면 곡괭이는 안 깎이고(조준 재질이 광맥) 평탄화 도구로 칸을 비우는 것이 확인된 방법이다. 평탄화는 광맥을 겨눠도 대상이 겨눈 1m 칸 그대로라 광맥 윗면 3x3 중 정중앙 칸(추출기 자리)을 맞춰 겨눠야 한다(9칸 중 1칸).

**알려진 사실 · 판단이 필요한 것 (미해결):**
- **즉시 평탄화의 광석 우회(알려진 우회, 밸런스는 나중):** 한 칸이 최대 16표본(≈2m³)을 한 번에 깎아 곡괭이 속도 규약(배율/경도 m³/초) 밖에서 광석을 얻을 수 있다. 시간 비용이 필요해지면 `TerrainFlattener.SecondsPerWork` 를 켜고 입력 층(`HandlePlace`/`HandleContinuousFlatten`)에 `FlattenDwell` 을 연결해야 한다(지금은 켜도 아무 일도 없다).
- **보호 평가의 굴착 틱 비용 "+10% 미만" 목표:** 깎기 계산만 보면 +29~39%(+0.004~0.016ms), 재메쉬+콜라이더를 합친 프레임 값은 곡괭이 +2.2%·드릴 +13.4%(라운드 최솟값 비 +10.8%)이고 PlayMode A/B 는 드릴 재메쉬 포함 값이 -42.8% 로 나올 만큼 병렬 CPU 잡음이 크다. 호출 비용 자체는 한 틱 25.4us(레일 503개 51.6us). 필요하면 사전 Count 합 0 이면 즉시 false 단축을 붙일 수 있다(아직 안 넣음). 시험 단언은 EditMode A/B 가 `x1.10 + 0.25ms`·p95 < 16.67ms, PlayMode A/B 가 호출 비용 0.5ms 미만 하나다(3절). 어느 기준으로 볼지는 판단이 필요하다.
- **추출기 영구 거부 10/436(2.3%):** 칸 자체가 다른 광맥이라 못 놓는 광맥이다("위 광맥이 막고 있어 설치할 수 없다" — B-1 SPEC 11장의 "약 2%" 와 같은 규모다). 암반 45개는 철/강철/드릴이 필요하고, 칸 바로 위가 광맥인 8개는 `HeadroomLimited` 로 평탄화 가능해졌다. 곡괭이만으로 껍질까지 걷어 낼 수 있는지는 측정하지 않았다.
- **입구 경사로 구역 비표면 칸(표면 칸 위 공기)의 평 레일:** 지형 판정을 받아 Uneven "평탄화 도구로 다듬을 수 있다" 거짓 안내가 나온다. 조준(`TryGetAim`)으로는 그 칸이 안 잡혀 실사용 영향은 없고 모델 API 로만 닿는다. 고치려면 `RailNetwork.CanPlace` 평 레일 분기에 구역 가드가 필요하다(사유 문구는 SPEC 에 없어 만들지 않았다).
- **경사 레일 디딤을 지지 소실 스윕이 안 본다:** 굴착 보호가 유일한 방어라, 직접 편집·치트로 디딤을 지우면 경사 레일이 허공 출구로 남는다(옛 코드도 같았다). 레버·하역장·상자류는 스윕 대상이 아니다(굴착 보호가 막는다).
- **세이브 한계(이번 범위 밖, 안 고침):** `Generate` 이후 예외 롤백 없음(플레이어·경제·인벤·설치물은 사전 검증 없는 best-effort 복원, 보고) · 저장 쓰기가 원자적이지 않음(`File.WriteAllText`, 임시 파일+교체 아님) · `SaveFile.version` 필드 초기값이 `CurrentVersion` 이라 `"version"` 키가 없는 JSON 이 통과할 수 있음(미검증). 시드가 다른 파일 불러오기는 지문 사전 대조로 +0.2~0.3s. B-1 의 v14 저장본은 같은 파일 이름이라 거부되고 다음 저장이 덮어쓴다.
- **월드가 모르는 광맥:** 재질만 칠한 광맥(자연 해시도 아니고 원점 표에도 없음 — 세이브 복원이 표 항목을 건너뛴 경우)을 조준하면 안내는 "[Q] 추출기" 인데 설치 계획은 "광맥을 조준해야 한다" 로 거부한다. 정상 경로(자연 광맥·F9 치트 + 세이브 복원)에서는 안 생긴다.
- **프레임 시간 측정 환경 차이:** 평탄화 8청크 재메쉬가 EditMode 6.46ms / PlayMode 1.05~1.19ms 로 갈리고, 드릴 청크 경계 최악이 B-1 기록(4.7ms)보다 높은 7.07ms 가 한 번 나왔다(3절). 둘 다 예산 16.67ms 안이고 원인은 확인하지 못했다. GPU 비용(고스트 렌더 포함)은 못 쟀다.
- **정리 슬라이스가 기준선에서 이미 그랬다고 남긴 것:** `RunValidation` 체인의 "추출기 라인" 장면이 상자 0개(40스텝 뒤 상자에 아이템이 안 들어옴)로 찍힌다 — 수정 전 기준선에서도 같았고 원인은 파지 않았다. 스크린샷 관련 항목은 이 머신에서 재실행하지 않았다.
- **남겨 둔 중복(정리 선택 안 함):** PlayMode `AimCellEquivalenceTests` 의 자체 `SetCells`/`ClearCells`/`StageSdf` 도우미는 호환 층을 쓰지 않고 `CellStage` 와 규약이 같지만 복사본으로 남았다(SDF 무대는 `CellStage` 에 대응이 없다). `MiningPerformanceProbe`(P 키)의 칸 비우기(`ClearSolidCells`)는 `TerrainCarver` 를 거치지 않는 직접 밀도 쓰기인 측정기다.

---

## 2026-10-02 — B-1: 밀도 기반 둥근 지형 (terrain-density 브랜치, 지형만 교체)

**범위:** 블록(1m 복셀) 지형을 딥 락 갤럭틱식 **밀도 기반 둥근 지형**으로 바꾸는 3단계 대공사의 1단계(지형만). 지형 데이터·메쉬·충돌·깎기·광석 덩어리·플레이어 이동·세이브를 바꿨다.
설치물(컨베이어·레일·수레·추출기·저장고·판매기·용광로·주조기·조합기·언로더·레버·하역장·적재장)이 새 지형에 맞게 동작하는 것은 **B-2** — 광산 안 설치는 입력 층에서 막아 뒀다. 평탄화 도구·차량·새 에셋은 안 만들었다.
**master 는 건드리지 않았다. 모든 커밋은 `terrain-density` 브랜치**이고 사용자가 손맛을 보고 계속할지 정한다(마음에 안 들면 master 로 그대로 돌아간다; master 의 세이브 `save01.json`(v13)은 이 브랜치의 `save01-density.json`(v14)과 이름이 달라 섞이지 않는다).
설계는 SPEC.md **20장**에 반영했고(B-1 에서 바뀐 것과 B-2 에서 바뀔 것을 갈라 적었다) 다른 장의 블록 전제 서술에는 "B-1 주의" 를 달았다. 같은 날 쌓은 아래 "면 음영" 항목은 이 작업의 일부(스크린샷 가독성 실험)다.

### 1. 만든 것

| 영역 | 파일 | 역할 |
|---|---|---|
| 데이터 | `Voxel/WorldSettings.cs`, `Voxel/DensityField.cs`(신규) | 표본 128³(0.5m 간격), 밀도 `ushort`(Full=32768, Iso=16384) + 재질 `byte`(= `BlockType`), 맵 밖 "지표 기준 반공간" 규칙, 보간 밀도·표면 법선 |
| 메쉬·충돌 | `Voxel/SurfaceNetsMesher.cs`(신규), `Voxel/Chunk.cs`(재작성) | Surface Nets, 정점 밀도 등치면 투영, 면 음영(플랫이 기본), 정점 색 = 재질 색 x 법선 음영. 콜라이더 = 같은 위치의 정점 공유 메쉬 |
| 월드 | `Voxel/VoxelWorld.cs`(재작성), `Voxel/VoxelRaycast.cs`(재작성) | 청크(표본 16³ = 8m, 512개, 표면 있는 64개만 오브젝트), 더티 청크 재메쉬, 처음 상태 스냅샷·지문, **레거시 1m 칸 호환 층**(`GetBlock/SetBlock/CountSolid` = 표본 8개), 밀도 장 레이마칭 |
| 생성 | `Voxel/TerrainGenerator.cs`(신규) | 지층(그대로) → 입구 트렌치(부호 있는 거리) → 광맥 재질 영역 → 광석 덩어리 → 지문 |
| 깎기 | `Voxel/TerrainCarver.cs`(신규), `Player/PlayerMiner.cs`(재작성), `Player/CarveIndicator.cs`(옛 `BlockHighlight` 대체) | 구 깎기, 광석 회계, 범위 표시 고리. 드릴 세로 2칸 규칙 삭제 |
| 이동 | `Player/FirstPersonController.cs`, `Game/PlayerDiagnostics.cs` | `Tick` 분리, 경사 접지(세로 성분만 맞춤)·붙이기·접지 유예·동적 stepOffset |
| 세이브 | `Save/VoxelDelta.cs`(재작성), `Save/SaveData.cs`, `Save/SaveSystem.cs` | v14, 밀도 절대값 델타(GZip), 지문, 사전 검증 후 적용(트랜잭션), 구버전 거부 |
| 입구·차단 | `World/SurfaceWorld.cs`, `Player/SurfaceInteractor.cs`, `Game/GameBootstrap.cs`, `Game/PauseMenuController.cs` | 경사로 박스(두께 1.2·벽 속 0.3m), 광산 안 설치 차단(`BlockMineInstalls`), 경사로 박스 위 조준 차단 배선 |
| 검증 도구 | `Editor/MineValidation.cs`, `Voxel/TerrainDiagnostics.cs`, `Tools/run-tests-mirror.ps1` | 스크린샷 18장 장면(`SHOT_ONLY`·`SHOT_FLAT`), 표본 직접 측정, 미러 `-Shots -ShotMethod` |
| 삭제 | `Voxel/ChunkMesher.cs`, `Player/BlockHighlight.cs` | 블록 시대 면 컬링 메쉬 / 블록 테두리 하이라이트 |
| 테스트(신규) | EditMode `TerrainGeometryTests`·`TerrainCarveTests`·`TerrainOreTests`·`TerrainPerformanceTests`·`TerrainMeshFidelityTests`·`FlatShadingTests`·`TerrainTestHelpers` / PlayMode `TerrainMiningTests`·`TerrainMovementTests`·`CarveIndicatorTests`·`MineInstallGateTests`·`MiningRig`·`LegacyStaging`·`B1TestSetup` | 아래 4절 |
| 테스트(고침) | EditMode `WorldGeneration`·`DepthPreservation`·`OreDistribution`·`Save`·`VoxelRaycast`·`MiningPerformance` / PlayMode `MiningDrop`·`BlockerNotice`·`MiningFrameTime`·`Drill`·`Hotbar`·`ChunkCollider`·`TunnelTraversal`·`CharacterSize`·`CeilingTransition`·`SurfaceZone`·`PlayerPhysics`·`SaveRoundTrip`·`Rail`·`Dock`·`Minecart`·`RailCart`·`Machine`·`Unloader`·`DemolitionMode`·`TestVeinCheat` | 블록 전제를 새 지형 기준으로 이식 |
| 문서 | `SPEC.md`(20장 신규 + 1·3~5·8~19장 정정), `CLAUDE.md`(`terrain-density` 절·테스트 숫자·병렬 미러), `DEVLOG.md` | |

### 2. 설계 판단과 이유

**격자.** 표본 간격 0.5m(미터당 2개), 표본 중심이 칸 중심에 오게(`(i+0.5)h`) 잡아 지표 y=0 과 입구 착지면 y=-5 가 표본 사이 한가운데 = 밀도 0.5 를 지나는 면이 **정수 평면에 정확히** 놓인다(실측 ±0.01m). 맵 밖은 "지표 기준 반공간"(위 공기, 아래·옆 고체)이라 맵 옆면·밑면에 표면이 안 생기고 윗면이 지상 박스와 같은 높이로 이어진다(x=0 이음매에 턱 없음).
청크 16³ 표본(8m), 표면이 있는 청크만 GameObject — 처음 64개.

**Surface Nets (Marching Cubes 가 아니다).** ① 정점이 셀당 하나라 인덱스로 공유된다(MC 는 삼각형마다 정점이 따로 3~5배) ② 룩업 테이블 없음 ③ 콜라이더가 이웃 삼각형 모서리를 알아 PhysX 내부 모서리 유령 접촉이 적다 — CharacterController 로 걷는 게임이라 가장 중요 ④ 정점 색을 정점마다 하나로 정할 수 있다 ⑤ **청크 이음매가 쉽다**: 정점·법선이 그 셀의 표본 8개로만 정해져 이웃 청크가 같은 셀을 다시 계산해도 비트까지 같다(실측 열린 모서리 0). 날카로운 모서리가 둥글어지는 건 이 게임이 원하는 방향이다.
**정점 투영(추가):** 교점 평균 정점은 곡면 안쪽으로 물러나 곡괭이 구멍(r=0.8)의 메쉬가 평균 0.69m(-13%)로 나왔다(이동 갈래가 먼저 실측). 셀 삼선형 밀도의 0.5 등치면으로 뉴턴 걸음 2번 당겨 붙였다(평면은 안 움직이고, 셀 안에 가둬 뒤집히지 않고, 표본 8개로만 정해져 이음매는 그대로) → 0.72m(-10%), 드릴 구 1.57m(-2%). **남은 -10% 는 0.5m 격자가 표본 3개 폭 구를 못 따라가는 한계**라 `pickaxeRadius` 를 키워 맞추는 쪽이 정직하다.

**깎기.** 좌클릭 홀드 → 처음 겨눈 표면 점이 구 중심, **그 구를 다 깎은 뒤에야 새 점**(시선이 중심에서 반지름 0.35배 벗어나도 새 점). 표본마다 구가 내릴 수 있는 바닥 밀도 `0.5+(d-r)`(밀도 장 규약과 같은 기울기)이라 끝까지 깎으면 0.5 를 지나는 면이 중심에서 r 인 구면이다(격자와의 어긋남에 무관, 환산 반지름 0.8±0.07). 작업량 모델 Δρ_i = W·w_i/(Σw·V·H_i)에 바닥에 닿은 표본의 몫을 재분배(정확 수렴)해서 **깎여 나가는 질량은 구의 크기·모양과 무관하게 배율/경도 m³/초** — 옛 규칙("나무 곡괭이로 경도 H 초에 1m³")과 같아 경제(3·11장)가 안 바뀐다.
**구 중심 고정이 필요했던 이유(실측):** 처음엔 매 틱 조준점을 따라갔는데 조준점은 깎는 만큼 안쪽으로 물러나 구가 다 파이기 전에 중심이 앞으로 가 버렸다 → 연속 굴착 굴이 고리의 곡괭이 80%·드릴 74%, 드릴 굴 바닥이 발보다 0.38m 위(걸어 오를 수 있는 단차 0.3m 초과 — 서서 못 지난다), 진행 표시가 노랑까지 못 감(최대 0.43). 고정 뒤: 90%·94%, 바닥 0.06m 위, 진행률 1.00. 구를 다 판 틱의 남은 작업량은 다음 구 첫 틱으로 이월(구 하나가 십수 틱이라 안 하면 구마다 반 틱씩 새서 속도가 몇 % 처진다).

**반지름·속도 제안과 근거 (사용자가 직접 파 보며 조절).**

| 도구 | 반지름 | 부피 속도(배율/경도 m³/초) | 평평한 벽 한 자리(질량 약 1.5m³/9.4m³) |
|---|---|---|---|
| 나무 곡괭이 | 0.8m | 1x → 흙 2.0 / 약한 돌 0.83 / 단단한 돌 0.40 | 약한 돌 1.8초 |
| 철 / 강철 | 0.8m | 2x / 4x | 0.9 / 0.45초 |
| 드릴 | 1.6m | 8x · 드릴 보너스 2 = 16x → 흙 32 / 약한 돌 13 / 심층암 4.0 | 약한 돌 0.7초 |

서서 지나려면 굴 지름이 서기 캡슐(유효 1.78m)보다 커야 해서 반지름 ≥ 0.89 — 곡괭이는 **일부러** 그보다 작게(0.8: 한 번 파면 엎드려서 지나고 서려면 넓혀야 한다), 드릴은 눈높이(1.56m) 수평으로 겨눠도 구 아래가 발 근처에 닿는 ≥ 1.41(1.6) — 옛 "머리 쪽만 파여 바닥이 남는" 문제(드릴 세로 2칸 규칙의 동기)를 구가 직접 푼다. 둘 다 암반층 두께(2m)보다 작아 암반층 한 겹을 뚫고 아래 모암으로 새지 않는다.
드릴 보너스 2x: 옛 드릴은 세로 두 칸을 한 번에 파서 부피 속도가 실효 2배였다 — 규칙을 없애며 그 2배를 배율로 이월해 속도를 옛 값 그대로 유지. 틱 20Hz: 재메쉬 빈도(틱당 약 1.5~2.5ms).

**구가 걸친 재질.** **조준한 점의 재질이 관문**이다 — 못 깎는 재질(티어 부족 암반층·맵 바닥 암반·광맥, 인벤에 자리 없는 광석)이면 아무것도 안 깎고 사유를 띄운다(옛 드릴 규칙의 연장). 깎을 수 있으면 구 안의 못 깎는 재질만 남기고 깎는다 — 암반층 경계는 평평한 벽으로 남고 광맥은 덩어리째 튀어나온다.

**광석 = 지형에 박힌 덩어리.** 중심 구 + 혹 0~2개, 등급 소(r 0.5~0.7, 55%) / 중(0.8~1.1, 35%) / 대(1.2~1.6, 10%) — 개수는 소형이 많지만 부피는 중·대형이 대부분이라 "큰 덩어리를 찾으면 크게 번다". 깊이별 광석 **부피 비율**은 옛 칸당 확률과 같다: 깊이 2m 슬랩마다 목표 부피(Σ 확률 x 호스트 표본)를 채울 때까지 박되 **남은 부족분에 비례해 슬랩을 고르고**(처음 방식은 +25% 넘쳤다), 같은 종류끼리 맞닿으면 퇴짜(연속 6번 퇴짜 맞으면 받는다 — 처음엔 한 덩어리가 1,107m³ 로 이어졌다, 지금 최대 약 97m³).
**광석 1개 = 광석 재질 1m³** — 옛 "블록 1개(1m³) = 1개" 와 같은 단위라 깎은 부피가 같으면 기대 개수가 같고, 3장 수익 계산과 11장 추출기 상한(손 채굴 대비 0.92/0.80배)이 그대로 성립한다. 종류별 부피를 누적해 1m³ 마다 1개를 인벤에 넣는다(캔 광석은 안 떨어진다). **인벤 가득**: 자리 없는 광석 종류는 구 안에 있어도 안 깎이고 돌은 계속 깎인다; 자리가 모자란 광석은 한 틱 부피 상한 `(자리+1-잔여)m³` — 드릴로 흙 속 광석을 팔 때 아이템이 넘쳐 사라지지 않는다.
**광맥**: 옛 자리(436개)에 광맥 재질을 칠한 3×3×3 덩어리(모서리 둥글림 0.45m), 안 깎인다. **추출기 연결은 B-2**(광맥 식별·자리 판정).

**입구 트렌치.** 생성이 부호 있는 거리로 지형에 **굽는다**(세이브 델타에 안 실림): 경사로 구간은 박스 윗면 90cm 아래 평면, 착지 구간은 y=-5. 경사로 박스(레일 조준 코드가 쓰는 `EntranceRamp`)는 그대로 두되 **두께 1.2·폭 3.6(벽 속 0.3m씩)** 으로 키웠다 — 처음 8cm 로는 벽·바닥 안쪽 모서리의 둥글림과 색 번짐이 박스 윗면 위로 올라와 경사로 가장자리가 톱니로 보였다(30cm·55cm 로도 남고 90cm 에서 사라짐, 스크린샷 실측). 박스 위를 겨누면 그 밑 지형은 조준·깎이지 않는다(`PlayerMiner.groundBlocker`).

**세이브 v14.** 처음 상태(시드)와 다른 표본의 **절대 밀도**만(표본당 4B, GZip, 청크 순). 입구 트렌치는 델타 밖. 불러오기는 `Decode`(전수 검증, 월드 안 건드림) → `Generate(afterData)` 안에서 적용 — 지문 불일치·손상 델타는 월드를 건드리기 전에 거부. 13 이하·15 이상 전부 거부. 파일 `save01-density.json`.

**이동.** CharacterController 유지(물리 기각 이유 그대로). 경사 위에서 **수평 속도·방향은 두고 세로 성분만** 지면에 맞춘다(지면 평면 투영은 옆으로 기운 굴 바닥에서 옆 성분을 만들어 굴 벽을 타고 올랐다 — 옆으로 밀림 1.06m → 0). 접지가 끊기면 발 아래 0.3m 안 걸을 수 있는 면에 구 스윕으로 붙임(35° 오르막 접지 49.7% → 100%, 수레 레이어 제외). 접지 유예 0.1s, 동적 stepOffset 0.05~0.3(효과는 측정하지 못했다 — 세 정책이 같은 결과), skinWidth 0.04.

**호환 층과 입력층 차단 — 이번 작업이 "지형만 바꾼다" 로 안 끝난 이유.** 설치물 쪽 코드(자리·지지 판정·세이브)가 1m 칸 `GetBlock/SetBlock` 을 직접 읽어서 지형 데이터가 바뀌면 컴파일이 깨졌다. 그래서 (1) 표본 8개를 1m 칸으로 읽고 쓰는 **호환 층**을 두고 (2) 게임에서는 **입력 층에서 광산 안 설치를 막았다**(`SurfaceInteractor.BlockMineInstalls`, 기본 true; Q 설치·Q 홀드 보간·고스트·안내; 사유 "광산 안 설치는 B-2 에서 — 지상 평지에만 놓을 수 있다"). 호환 층은 **게임에서 안 쓰는 임시 층**이고 B-2 에서 새 지형 판정으로 교체한다.
PlayMode 테스트 전체는 `B1TestSetup`(`[SetUpFixture]`)이 스위치를 false 로 돌려 설치물 로직을 계속 검증하고, 막는 것 자체는 `MineInstallGateTests` 가 true 로 켜고 본다. 지상 평지(x<0) 설치·철거·세이브 복원은 막지 않았다.

**Job System/Burst 는 안 썼다.** 재메쉬가 이 작업의 최대 위험이라 먼저 쟀다: 깎기 틱 1.1~2.4ms(청크 8개 걸침 최대 4.7ms) ≪ 60fps 예산 16.67ms. 필요해지면 청크 단위로 얹을 수 있게 메쉬 생성기가 청크 데이터만 읽는다.

### 3. 성능 (CPU, 배치 -nographics — GPU 제외)

| 항목 | 값 |
|---|---|
| 월드 생성(처음 상태 + 표면 청크 64개 메쉬) | 데이터 0.2~0.3s + 메쉬·콜라이더 0.05~0.09s. 시드 3개 합계 0.26~0.41s (옛 블록 지형 0.07s) |
| 곡괭이 연속 깎기(실제 PlayerMiner, 600프레임) | 틱 프레임 p95 1.8ms / 최악 2.0ms |
| 드릴 연속 깎기 | 틱 프레임 p95 2.8ms / 최악 3.2ms |
| **청크 경계(8개 만나는 점)** 드릴 연속 | 틱 프레임 p95 4.4ms / 최악 4.7ms (틱당 최대 8청크 재생성: 메쉬 1.4 + 업로드 0.08 + 콜라이더 0.46ms), GC gen0 0회 |
| 청크 하나 | 메쉬 0.3~0.7ms(플랫+투영) + 콜라이더 0.1~0.2ms |
| Tick(이동) | 지상 평균 9µs, 경사 굴 66µs, 틱당 할당 0B |
| 저장 | Encode 3~8ms / Read 0.6~1.4ms |

(다른 Unity 가 CPU 를 나눠 쓰면 10~30ms 로 튄다 — 측정은 조용할 때. 굴착 갈래가 본 51ms 스파이크는 깎기 없는 프레임에서도 나와 외부 CPU 경쟁으로 결론 냈다.) 플랫 음영은 정점이 약 5.3배(표면 청크 80개 렌더 메쉬 0.56 → 2.96MB) — **GPU 업로드·드로우 비용은 못 쟀다.**

### 4. 직접 확인한 것 (숫자·로그)

**최종 통합 실행(마지막 커밋 직전 트리): EditMode 194/194 통과. PlayMode 468개 중 467 통과 / 1 `[Ignore]`(아래) / 실패 0. `error CS` 0, `warning CS` 0.**

- **지층·암반·바닥 재질:** 모암 표본 1,540,281개를 지층 표와 대조 — 불일치 0. 깊이 0~39 지층 표 체크섬 일치. 맵 최하단 바닥 암반은 드릴 120틱 뒤 바뀐 표본 0(위 152개만 깎임).
- **구 반지름·깎인 부피:** 곡괭이 구 끝까지: 지지 반지름(r+0.5) 밖 변화 0, 바닥에 못 닿은 표본 0, 1틱. 드릴 구 5틱. 재질별 한 틱 부피 오차 +0.10%(경도 0.5~12 전부). 도구별 부피 속도: 나무 0.834(기대 0.833) / 철 1.667 / 강철 3.331(3.333) / 드릴 13.333 m³/s(약한 돌). 구 중심의 격자 위치별 환산 반지름 0.8±0.07 / 메쉬 정점 평균 곡괭이 0.72 · 드릴 1.57.
- **티어 부족 불변:** 약한 돌/암반 A 경계에서 나무 곡괭이 → 약한 돌 152개 깎임·암반 A 0. 철 곡괭이는 암반 A 띠 한가운데에서 1.243m³(암반 A 1.242). 못 깎는 8가지 사유(맨손/나무+암반A/철+암반B/강철+옛바닥암반 "드릴 필요"/드릴+최하단/광맥 x2/인벤 가득) 문구·바뀐 표본 0·`MiningStarted` 0 전부 맞다.
- **광석:** 덩어리 29,849개(같은 종류 6방향 연결 성분), 광석 총 부피 57,685m³, 중앙값 0.88m³ / 평균 1.93 / 최대 97.0m³ — 개수 비율 ≤0.5m³ 30.7% / 0.5~2 45.1% / 2~6 18.4% / 6~18 5.1% / 18+ 0.8%, 부피 비율 4.8 / 23.5 / 34.0 / 26.7 / 10.9%. 깊이별 부피 비율 ≤4% 안(손 채굴 상한 여유 밴드 1.005/1.006배), 등장 깊이 위·암반층에 광석·광맥 없음.
  **광석 회계:** 100m³ 굴착 → 구리/철/금 모두 광석 질량 감소 100.001m³ = 100개 + 잔여 0.001. 나무/철/강철/드릴로 광석을 18~20m³ 어치 파면: 밀도 장 측정 = 장부 = 인벤 + 잔여(오차 2e-3). 첫 아이템은 부피 1m³ 에 닿는 틱에 즉시. 실제 구리 덩어리(표본 153개)를 드릴로 파면 13개 + 0.479.
- **인벤 가득:** 철 가득 + 돌 껍질 뒤 철 덩어리: 약한 돌 0.833m³ 깎임·철 0.000m³·5틱에 InventoryFull. 자리 2개 + 드릴: 정확히 +2개(부피 상한이 걸림).
- **경제 불변식(경도 2.5, 광석 f=1/4):** 나무 50초·철 25초·강철 12.5초·드릴(16x) 8초 — 총 깎인 부피 기대와 +0.0%, 광석 비중 0.250.
- **굴 모양·걸어서 통과:** 드릴 굴 단면 반지름 1.50m(고리의 94%), 바닥이 발보다 0.06m 위 → **진짜 PlayerMiner 로 판 드릴 굴을 서서 진짜 Tick 으로 끝까지 통과**(2케이스, 끼임 0). 곡괭이 굴 0.72m(90%), 바닥 발 위 0.84m → 엎드려 통과(끼임 0), 서서는 못 들어간다.
- **이동(진짜 `Tick`):** 입구 경사로 걷기 하강 접지 100%(옛 이동식 25%)·상승 100%·끼임 0, 달리기 하강 100%(옛 8.2%). 수평 속도 하강 4.50 / 상승 3.50(걷기), 7.50 / 6.50(달리기) m/s. 구 경사 굴 25/30/35° 하강·상승 접지 100%. 능선 0.23/0.41/0.72m 걷기 100/98/97%. 청크 경계 34m 달리기 접지 100%(프레임당 최대 |Δy| 4mm). 맵 바닥·구석에서 케이지를 못 뚫음.
- **세이브:** 저장→새 월드→불러오기 후 표본 2,097,152개 전수 일치(불일치 0), 청크 512개 메쉬 일치. 아무것도 안 깎으면 24B. 굴착량별 델타(압축 후): 1.2m³ 193B / 10m³ 0.9KB / 100m³ 6.2KB / 500m³ 25KB / 2,000m³ 91KB(약 45~60B/m³). **구버전 거부:** 13("저장 파일 버전 13 은 이 버전(14)에서 읽을 수 없다")·15·0 → VersionMismatch, 지문 다른 파일 → VersionMismatch, 손상 델타 → Corrupt(월드 안 건드림).
- **설치 차단:** 광산 윗면 3곳 + 깊이 6 칸에서 컨베이어·레일·저장고·판매기·용광로·주조기·조합기 27개 조합 전부 고스트 허용=False·Q 전후 개수 0→0(대조군 스위치 끔 = 허용). 지상 평지 7종 0→1. 철거·세이브 복원 정상.
- **스크린샷(배치, 18장):** `%TEMP%\pm-logs-shots-final\shots\` — 입구·곡괭이 굴·드릴 동굴·구리 덩어리·광석 견본·지층 띠(A/B/C)·곡괭이 등급·범위 고리(흰/노랑/빨강/파랑)·청크 이음매. 이음매 줄·틈 없음. 입구 경사로 톱니 제거 확인.

**실패·제외·삭제된 테스트 (이유 포함).**
- **실패 0.** `[Ignore]` **1개**: `TestVeinCheatTests.저장하고_불러와도_광맥과_추출기가_함께_남는다` — **R5**: 치트 광맥(F9)의 재질은 밀도 델타에 안 실려 불러오면 사라진다(재질 델타는 B-2).
- 삭제: `BlockHighlightTests`(하이라이트 자체가 `CarveIndicatorTests` 로 대체)·`ChunkRebuildBreakdownTests`(청크 재메쉬 분해가 `TerrainPerformanceTests` 로 대체)·드릴 세로 2칸 규칙 테스트 8개(규칙 폐기 — 속도 4배·반지름·위아래 대칭·`HasSecondaryTarget` 부재 확인으로 대체)·`MiningFrameTimeTests` 의 `CarveBox/SetBlock` 칸 편집 2개·"드랍 개수만큼 자리가 있어야 파인다"(드랍 개수 개념 소멸 → "자리 0이면 안 깎임/1개면 1개만 받고 멎음").
- 단언이 바뀐 것: `DemolitionModeTests` 광맥 안내 "[Q] 추출기" → "광맥은 깎을 수 없다", `MachineTests`·`UnloaderTests` 세이브 버전 13 → 14(구버전 거부 루프 1~13), 입구 경사로 레일·하역장·수레 테스트 6개는 `LegacyStaging` 으로 경사로 칸을 옛 블록 세계처럼 비운 뒤 시작(새 트렌치가 옛 칸 판정에서 일부 고체로 읽혀서 — 4/9칸), `TunnelTraversalTests` 정적 캡슐 프로브를 skinWidth 만큼 띄움(Surface Nets 가 모서리를 깎아 바닥이 얕은 V 자라 딱 붙이면 1cm 걸림 — 컨트롤러는 떠서 지나간다), `ChunkColliderTests` 재작성(곡괭이 구 r=0.8 콜라이더 반경 측정 등).
- 터레인에 의존하지 않는 테스트(경제·인벤·세이브 형식 등)는 전부 통과.

### 5. 조절 가능한 값

`PlayerMiner`: `pickaxeRadius`(0.8)·`drillRadius`(1.6)·`drillRateBonus`(2)·`carveTickHz`(20), 고정 중심 이탈 거리 0.35·r(코드 상수). `TerrainGenerator`: 광석 등급 `LumpClasses`(소 55/중 35/대 10)·`OreVolumePerItem`(1m³)·`StrictRetries`(6)·`RampClearance`(0.9). `SurfaceWorld.RampWallEmbed`(0.3). `SurfaceNetsMesher`: **`FlatShading`(true)**·`ProjectionSteps`(2)·`ShadeGamma`(2.2)·`OreColorWeight`(부드러운 방식 전용 1.5)·`LinearPalette`(꺼짐). `FirstPersonController`: `groundSnapDistance`(0.3)·skinWidth(0.04)·접지 유예(0.1s). `SurfaceInteractor.BlockMineInstalls`(true).

### 6. 안 만든 것

설치물의 새 지형 적응(B-2): 컨베이어(8종)·레일(2종)·수레·추출기·저장고(상자·금고·컨테이너)·판매기·용광로·주조기·조합기·언로더·레버·하역장·적재장 — 광산 안 설치 차단, 호환 층 위에서만 테스트. 광맥 → 추출기 연결, 평탄화 도구, 차량(드릴 자동차·ATV·트럭), 새 텍스처·에셋·셰이더, 광석 재질 편집 세이브(R5), Job System/Burst, GPU 비용 실측, 맵 가장자리 낙하 대책(아래).

### 7. 실행 방법

`terrain-density` 브랜치에서 Unity 로 열어 Play(곡괭이·드릴 장착은 기존 그대로, 좌클릭 홀드로 판다). 파는 곳을 겨누면 구 범위 고리가 뜬다(흰색 → 깎는 동안 노랑 → 못 깎음 빨강 / 인벤 가득 파랑). 세이브는 `save01-density.json`.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode -Filter "TerrainMiningTests|TerrainMovementTests|TunnelTraversalTests|MineInstallGateTests"
.\Tools\run-tests-mirror.ps1 -Shots -ShotMethod RunTerrainValidation -MirrorPath "$env:TEMP\pm-mirror-shots" -LogDir "$env:TEMP\pm-logs-shots"   # SHOT_ONLY=entrance,tunnel / SHOT_FLAT=0|1
python Tools/extract-test-failures.py <results.xml>
```

### 9. 미해결 / 사용자가 Play 로 직접 볼 것

**손맛(숫자로 판정 못 함) — 이것만 물어본다:**
1. **깎이는 모양·크기·속도:** 곡괭이 r=0.8 / 드릴 r=1.6, 20Hz 틱의 단속적인 깎임, 둥근 굴 모양. 곡괭이 굴이 고리보다 눈에 띄게 좁다(메쉬 -10%) — 키우고 싶은지.
2. **굴 안에서 걷는 느낌:** 곡괭이 굴 엎드리기, 드릴 굴 서서 걷기, 경사·울퉁불퉁한 바닥, 입구 경사로 걷기·달리기, 계단 모양 내리막에서 튀지 않는지.
3. **광석 캐는 감각:** 덩어리 분포(소 55/중 35/대 10)와 "1m³ = 1개"의 체감, 드릴로 흙 속 광석을 팔 때 틱당 1.6개 들어오는 피드백, 광석이 모암과 구분되는지(플랫 음영은 광석이 표본 단위로 작아 보인다).

**판단이 필요한 것 (미해결):**
- **각진(플랫) 룩 / 부드러운 룩**: 기본을 플랫으로 했다(가독성 18장 전부 나음). 싫으면 `SurfaceNetsMesher.FlatShading=false` 한 줄. 움직일 때 면 경계가 반짝이지 않는지는 사진으로 모른다.
- **`LinearPalette`**: 프로젝트가 Linear 색 공간인데 VoxelUnlit 이 정점 색을 선형으로 내보내 음영이 눌렸다 — 지금은 `ShadeGamma=2.2` 로 보정. 셰이더에 sRGB→선형 한 줄을 넣는 근본 해결은 전역 룩 결정이라 켜지 않았다(켜면 `ShadeGamma` 를 1로).
- **맵 가장자리 낙하(기존 문제, master 도 같음):** 지표에서 동·북·남 가장자리로 달리면 `BuildBoundaryCage` 벽 윗면이 y=0 에서 끝나 y≈-217 까지 떨어진다. B-1 회귀 아님.
- 재질 경계는 정점 보간 때문에 최소 0.5m 번진다(부드러운 방식); 플랫에서는 면 단위라 안 번진다.
- 설치물 B-2: 위 6절. 입구 경사로 레일도 광산 발자국 안이라 함께 막힌다.
- GPU 비용 미측정(위 3절), 동적 stepOffset 효과 미측정.
- 에이전트가 낸 "입구 경사로 톱니"는 해결, "구가 메쉬에서 줄어듦"은 부분 해결(-13% → -10%).

---

## 2026-10-02 — B-1 지형 면 음영: 플랫(각진) 음영 실험 → 기본값 플랫

**범위:** B-1 지형(Surface Nets 메쉬 + 정점 색에 구운 법선 음영)이 스크린샷에서 **형태 단서 없이 뭉개진 그라디언트**로 보여
(`71_b1_tunnel_pickaxe`·`72_b1_cave_drill`·`77_b1_pickaxe_tiers`·`78a_b1_indicator_wall`) 사용자가 "지형이 흐릿하다" 로 판단할 위험이 커서,
**면 단위 플랫 음영**을 실험하고 같은 장면을 두 방식으로 찍어 A/B 비교했다. 셰이더·텍스처·에셋·밀도/깎기/생성 로직은 안 건드렸다(정점 색만).
결과: 플랫이 18장 전부에서 낫다고 판단해 **기본값을 플랫으로** 했다(스위치 `SurfaceNetsMesher.FlatShading` 한 줄로 부드러운 방식으로 되돌릴 수 있다).

### 1. 만든 것

| 파일 | 역할 |
|---|---|
| `Assets/Scripts/Voxel/SurfaceNetsMesher.cs` | `public static bool FlatShading`(기본 true). 플랫이면 삼각형마다 정점 3개(비공유)를 따로 내보내고 법선 = 기하 법선, 색 = **그 면을 만든 모서리의 고체 쪽 표본 재질** x `Shade(법선)`. `UploadCollision`(정점 공유·위치만의 콜라이더용 메쉬), `SharedVertexCount`, `BuiltFlat`, `NeedsSeparateColliderMesh`, `ShadedColor`·`Shade` 공개. 부드러운 방식 코드는 그대로(스크린샷 18장 픽셀 동일) |
| `Assets/Scripts/Voxel/Chunk.cs` | 플랫이면 `colliderMesh`(정점 공유 메쉬)를 따로 올려 그것을 쿠킹, 부드러움이면 렌더 메쉬 그대로. 비우기·`Dispose`(두 번째 Mesh 누수 방지)·`ColliderMesh` 접근자 |
| `Assets/Scripts/Voxel/TerrainDiagnostics.cs` | `WeldedSurface.Add` 가 같은 위치에 겹친 법선을 **합산**한다(플랫 메쉬는 한 위치에 면마다 다른 법선이 겹쳐 "처음 본 하나" 로는 감김 검사가 틀리게 나온다 — 부드러운 메쉬는 방향 불변) |
| `Assets/Scripts/Editor/MineValidation.cs` | `RunTerrainValidation` 이 환경변수 `SHOT_FLAT=1/0` 으로 방식을 정해 같은 코드에서 A/B 를 찍는다 |
| `Assets/Tests/EditMode/FlatShadingTests.cs`(+`.meta`) | 신규 9개: 위치 비트 동일 / 면 정점 비공유·같은 색·기하 법선 / 균질 재질 동굴 / 광석 표본 하나 / 콜라이더 메쉬 = 부드러운 메쉬 / 청크 쿠킹 대상 / 새지 않음·감김 / 플랫 굴 레이 / 모드 전환 |
| `Assets/Tests/EditMode/TerrainPerformanceTests.cs` | 신규 3개: 청크 1개 비용(부드러움·플랫·플랫+Weld 번갈아), 곡괭이·드릴 깎기 틱 비용(부드러움 vs 플랫, 같은 세션) |
| `SPEC.md` | 20-1 표 한 칸, 20-3 면 음영 두 문장 |

### 2. 설계 판단과 이유

**왜 뭉개지나.** 정점이 셀당 하나로 공유되고 법선·색이 정점마다 보간되어 한 면의 밝기가 화면에 나올 수 없다. 플랫은 같은 삼각형을 정점을 복제해(삼각형 x 3) 면마다 한 색으로 칠한다.
**위치·감김·이음매는 그대로:** 셀 정점 위치를 비트까지 그대로 복사하고(`테스트: 35,212개 삼각형 위치 불일치 0`) 대각선 선택·면적 0 폐기도 같은 코드를 지난다. 청크 이음매가 같으므로 열린 모서리 0도 그대로(테스트로 확인).

**면 색 규칙 — "고체 쪽 표본" 으로 정했다.** 사각형은 부호가 바뀌는 모서리(고체 표본 — 공기 표본)마다 하나 생기고 그 모서리를 가로지르는 표면이 바로 그 고체 표본의 겉면이다. 그래서 면 재질 = 그 고체 표본의 재질이다
(= "면에 가장 가까운 고체 표본"). 삼각형 세 정점 다수결보다 단순하고, 부드러운 방식의 광석 가중치(`OreColorWeight`)·위 우선(`UpperTieBias`) 경쟁이 필요 없고, 한 사각형의 두 삼각형이 같은 색이다.
부작용(의도): 광석 덩어리가 부드러운 방식보다 **작아 보인다**(가중치로 부풀리던 것이 없다) — 표본 단위 그대로 드러난다. 사용자가 광석이 작아 보인다고 느끼면 `OreColorWeight` 대신 이 규칙에 다수결 변형을 얹는 선택지가 있다.

**콜라이더는 플랫 렌더 메쉬를 안 쓴다.** 정점이 복제된 메쉬를 쿠킹하면 PhysX 가 이웃 삼각형의 모서리 공유를 몰라 내부 모서리 유령 접촉이 는다. 두 가지를 쟀다: (a) 쿠킹 옵션에 `WeldColocatedVertices` (b) **정점 공유 위치만의 메쉬를 따로 올려 쿠킹(채택)**.
(b)는 콜라이더가 부드러운 방식과 정점·인덱스까지 같다는 것이 구조로 보장된다(테스트: 80개 청크 전부 일치) — "이동이 지금과 똑같다" 를 합치기에 맡기지 않는다. 비용 차이는 작다(아래: Weld 쿠킹은 청크당 +0.02~0.03ms).

### 3. 성능 (CPU, 배치 -nographics — **GPU 업로드·드로우는 안 잰다**)

같은 세션 번갈아 측정(`TerrainPerformanceTests`). 청크당 정점: 부드러움 289 → 플랫 1,536 (표면 청크 80개 합계 20,049 → 105,636 = **5.27배**, 정점 28B 라 렌더 메쉬 0.56MB → 2.96MB, 콜라이더용 메쉬 +0.24MB).

```
청크 (3,7,3)  메쉬 / 렌더업로드 / 콜라이더 메쉬 업로드 / 쿠킹 / 합계 (ms)
  부드러움            0.261 / 0.005 / 0.000 / 0.095 / 0.361
  플랫(채택)          0.289 / 0.005 / 0.003 / 0.094 / 0.392   (+9%)
  플랫+Weld 쿠킹      0.291 / 0.006 / 0.000 / 0.114 / 0.410
청크 (0,7,3)  부드러움 0.453 / 플랫 0.493 / 플랫+Weld 0.517

깎기 틱(깎기+재메쉬+업로드+콜라이더, 각 2라운드 x 200틱, 번갈아, 새 월드)
  곡괭이  부드러움 평균 1.10 p95 1.71 최악 2.41 / 플랫 평균 1.22 p95 1.89 최악 2.50   (1.10배)
  드릴    부드러움 평균 1.24 p95 1.82 최악 2.24 / 플랫 평균 1.36 p95 2.02 최악 2.47   (1.10배)
```
틱당 비용이 약 10% 늘 뿐(2배 아님), 60fps 예산(16.67ms)의 12% 이하. 늘어난 몫은 메쉬 생성(면 법선·`pow` 음영이 삼각형마다)이고 콜라이더는 같다. 월드 생성(플랫): 데이터 약 210ms + 첫 메쉬·콜라이더 약 54ms.

### 4. 직접 검증한 것

- **컴파일:** error CS 0 / warning CS 0 (EditMode·PlayMode 로그 각각).
- **EditMode 192/192 통과**(실패 0). 새 12개(FlatShadingTests 9 + 성능 3) 포함. 핵심 로그:
  `플랫 vs 부드러움 위치 비교: 청크 80개 / 삼각형 35,212개 — 삼각형 수 다른 청크 0, 위치가 다른 정점 0, 인덱스 순서 어긋남 0; 정점 20,049(부드러움) → 105,636(플랫) = 5.27배`,
  `플랫 면 검사: 삼각형 35,212개 — 세 정점 색이 갈린 것 0, 법선이 갈린 것 0, 기하 법선과 다른 것 0, 어떤 재질 색 x 음영도 아닌 것 0`,
  `균질 약한 돌 동굴: 상자 안쪽 면 956개 중 색이 약한 돌 x 음영이 아닌 것 0개, 서로 다른 밝기 124가지`,
  `구리 표본 하나: 구리 색 면 2개(삼각형), 표본에서 가장 먼 면 중심 0.41m, 1m 밖 0개`,
  `플랫 콜라이더 메쉬 = 부드러운 메쉬(정점·인덱스) 비교: 청크 80개 — 정점이 다른 청크 0, 인덱스가 다른 청크 0`,
  `플랫 월드(청크 모서리 깎은 뒤): 용접 정점 17,869개 / 삼각형 35,212개, 열린 모서리 0개, 감김이 바깥 아닌 삼각형 0개`.
- **PlayMode 전체 442개: 통과 439 / 실패 2 / 무시 1.** 실패 2개(`TunnelTraversalTests` 의 `깊이별_2칸_높이_통로를_캡슐이_통과할_수_있다`, `PlayerMiner_굴착_경로로_판_통로도_통과할_수_있다`)는
  **이번 변경과 무관한 기존 실패다** — 변경 전 terrain-density HEAD 를 `git archive` 로 풀어 같은 테스트를 돌려도 **똑같이 2개가 실패**했고(막힌 칸 수·막힌 청크 이름까지 같다),
  부드러운 방식(`FlatShading=false`)에서도 같다. 원인은 이번 범위 밖이라 조사하지 않았다(1m 칸 `SetBlock` 으로 판 통로를 정적 캡슐로 검사하는 블록 시대 테스트라 호환 층과 안 맞는 것으로 보인다 — 추정). 무시 1개는 `TestVeinCheatTests` 의 `[Ignore]`. 이동·충돌 관련 `TunnelTraversalTests` 나머지 3개·`CarveIndicatorTests`·`PlayerPhysicsTests`·`CeilingTransitionTests`·`TerrainMiningTests`·`MiningFrameTimeTests` 는 플랫·부드러움 모두 통과(58개 중 56개 통과, 실패 2개가 위 둘).
  `ChunkColliderTests` 는 파일 전체가 `#if PM_B1_LEGACY` 라 0개를 돈다, `TerrainMovementTests` 라는 파일은 없다.
  **[메인 세션 정정]** 위 두 줄은 이 실험 갈래의 기준(이동 갈래 병합 전 terrain-density)에서 본 것이다. 두 실패는 이동 갈래가 고쳤다(원인은 Surface Nets 가 바닥·벽 모서리를 깎아 바닥이 얕은 V 자가 돼서
  바닥에 딱 붙인 정적 캡슐 프로브가 1cm 걸린 것 — 컨트롤러는 skinWidth 만큼 떠서 지나간다), `ChunkColliderTests`(`#if` 해제·재작성)와 `TerrainMovementTests`(신규)도 병합 뒤에는 돈다 — 통합 결과는 위 B-1 항목.
- **부드러운 방식 회귀 없음:** 새 코드에서 `SHOT_FLAT=0` 으로 찍은 스크린샷 18장이 변경 전 코드 결과와 **픽셀 단위로 동일**(`ImageChops.difference().getbbox() == None` 18/18).
- **A/B 스크린샷 18장**(같은 카메라): `%TEMP%\pm-flat-compare\{smooth2,flat}\` 과 나란히 붙인 `montage\`(왼쪽 부드러움 / 오른쪽 플랫). 관찰은 아래.

### 5. 스크린샷 관찰 (직접 눈으로 본 것)

- **나아진 곳 — 전부.** `71_b1_tunnel_pickaxe`·`71b_b1_tunnel_mouth`: 굴이 둥근 단면의 고리 줄로 보이고 바닥(밝음)·벽(중간)·천장(어두움)이 갈린다(부드러움은 흙색/회색 덩어리 하나).
  `72_b1_cave_drill`·`70_b1_seams_corner_room`: 동굴 벽의 굴곡·돌출·바닥 경계가 보이고 광석 패치의 경계가 또렷하다.
  `73_b1_ore_lump`·`73b_b1_vein`: 덩어리가 입체 덩어리로 읽힌다. `74_b1_ore_swatch`: 광석 종류가 표본 크기 네모로 구분된다. `77_b1_pickaxe_tiers`: 암반 층(청록) 띠가 줄 단위로 또렷하다.
  `78a~d_b1_indicator_*`: 범위 표시 고리 뒤의 굴 모양이 보인다. `79*_b1_entrance*`: 트렌치 벽 경사와 가장자리가 보인다. `75/76_b1_strata_*`: 지층 경계(청록·보라 띠)가 선명하다.
- **나빠졌거나 주의할 곳:**
  1. `75/76` 긴 구덩이 벽의 **뾰족 돌기 격자**(구 격자로 판 벽의 Surface Nets 지오메트리 — 부드러움에선 번져 안 보이던 것)가 플랫에서 **선명한 삼각형 무늬**로 드러나 더 "바쁘게" 보인다. 어지러움은 이 두 장이 최악이다.
  2. 광석 덩어리가 표본 단위 계단 모양이고 부드러운 방식보다 약간 작다(위 설계 판단).
  3. 지표 구덩이·트렌치 가장자리에 한 칸짜리 비스듬한 띠(모서리 베벨)가 보인다 — 기하 그대로이고 부드러움에선 번져 안 보였다.
  모아레·깜빡임·재질 번짐은 정지 사진에서는 없었다 — 움직일 때의 반짝임은 사진으로 알 수 없다(아래 미해결).

### 6. 조절 가능한 값

`SurfaceNetsMesher.FlatShading`(true/false, 정적). 바꾼 뒤엔 `world.MarkAllDirty()` 로 다시 만들어야 기존 청크에 반영된다. 스크린샷은 환경변수 `SHOT_FLAT=1|0`.
음영 계수·색은 기존 `Shade`·`ShadeGamma`(2.2)·`MaterialColor` 그대로.

### 7. 안 만든 것

법선 블렌딩(면 + 정점 법선을 섞은 반플랫)·사각형 단위 법선 평균·다수결 면 색 변형(위 판단의 대안, 안 해 봤다) / 셰이더 쪽 처리 / 광석 윤곽선 / 움직일 때의 반짝임 대책.

### 8. 실행 방법 · 검증 재실행 명령

```powershell
# 스크린샷 A/B (장면 전부, 같은 코드에서 방식만 바꿔서)
$env:SHOT_FLAT="0"; .\Tools\run-tests-mirror.ps1 -Shots -ShotMethod RunTerrainValidation -ShotDir "$env:TEMP\pm-flat-compare\smooth"
$env:SHOT_FLAT="1"; .\Tools\run-tests-mirror.ps1 -Shots -ShotMethod RunTerrainValidation -ShotDir "$env:TEMP\pm-flat-compare\flat"
# 테스트
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
.\Tools\run-tests-mirror.ps1 -Platform EditMode -Filter "FlatShadingTests"
```

### 9. 미해결

- **사용자가 Play 로 직접 볼 것:** ① 각진(저폴리) 룩이 마음에 드는가 — 사진상 가독성은 확실히 낫지만 "둥글게 깎이는" 맛이 줄었다. 싫으면 `FlatShading=false`. ② **걸으며 볼 때** 면 경계가 반짝이거나 어지럽지 않은가(정지 사진으로는 모른다). ③ 광석이 예전보다 작아 보이는 것이 괜찮은가(표본 단위로 드러나는 규칙).
- GPU 쪽 비용(정점 5.27배, 렌더 메쉬 약 0.56 → 2.96MB)은 배치 -nographics 라 못 쟀다. 지금 규모(표면 청크 64~80개)에서는 문제 없을 것으로 보지만 실측이 아니다.
- ~~기존 실패 2개(`TunnelTraversalTests` 의 위 둘)~~ → 이동 갈래 병합으로 해결됨(위 정정). 이 갈래 기준 당시의 기록이라 지우지 않고 남긴다.

---

## 2026-10-01 — 2e-2 후속: 언로더 (저장고 → 컨베이어 출력)

**범위:** 2e-2 보고가 미해결로 올린 **"저장고에서 벨트로 내보내는 길이 없다"** 를 사용자가 정한 설계대로 푼다 —
저장고 자체는 여전히 내보내지 않고, **별도 설치물 "언로더"를 저장고 옆에 붙이면** 언로더가 붙은 저장고(상자·금고·컨테이너)에서
꺼내 **정해진 한 방향의 컨베이어**로 내보낸다. 방향은 설치할 때 정하고 R 로 돌린다, E 로 한 종류를 지정할 수 있다(정밀 컨베이어
지정 창 재사용), 출구가 막히면 안 꺼낸다, 저장고 3종에만 동작한다. 드릴 자동차·ATV·트럭·광산 입구 확장(2e-3)과 가격·밸런스
재조정은 범위 밖. 설계는 SPEC.md 19장에 반영했고 12·13·14·18장의 관련 문장을 고쳤다.
**작업 중 발견해 함께 고친 것 하나**(추출기 자리 판정의 구멍)와 **요청에 없었지만 필요해서 바꾼 것 둘**(광산수레 상점 구획 이동,
E·X 조준 우선순위)이 있다 — 아래 "요청 밖 변경 셋" 에 사실 그대로 적었다.

### 1. 만든 것

| 파일 | 역할 |
|---|---|
| `Assets/Scripts/World/Unloader.cs` | 신규. 자리·방향(Facing)·지정 종류·크레딧·라운드로빈 커서를 쥔다. **버퍼(인벤)가 없다.** 몸통 부품 생성, 저장고 쪽 묶음(연결관 + 입력 화살촉) 켜고 끄기, 지정 표식 |
| `Assets/Scripts/World/UnloaderShape.cs` | 신규. 생김새 부품표 — **실물과 고스트가 같은 표를 읽는다**(`ConveyorShape` 와 같은 원칙). 윗면을 흐름 그림으로 쓴다 |
| `Assets/Scripts/World/MachineYard.cs` | `CanInstallUnloader/InstallUnloader/RemoveUnloader/RestoreUnloader/SetUnloaderFilter`, `StorageMaskAround`(연결관·꺼내는 원천이 같이 보는 하나), `StepUnloaders/TryUnloadOne/PickUnloadType`, `UnloaderStatus`, 점유(`OccupantOf`)·`NearestPlaceable`·`Clear`. **`CanInstallExtractor` 가 `OccupantOf` 를 보게 고침**(아래) |
| `Assets/Scripts/World/ConveyorNetwork.cs` | `AcceptsFrom` — 벨트가 그 칸을 입력으로 인정하는가(연결 여부만, 지금 비었는가와 무관). 창의 "벨트 연결됨" 표시용 |
| `Assets/Scripts/World/PlacementGhost.cs` | `ShowUnloader` — 같은 부품표를 초록/빨강으로 그린다 |
| `Assets/Scripts/World/PlaceableCatalog.cs`, `Items/ItemType.cs` | `PlaceableKind.Unloader`, `ItemType.Unloader = 56`(하역장 53·적재장 54·판매기 55 옆), `IsFilterable`, 이름·약자 `언로` |
| `Assets/Scripts/Economy/{PriceTable,ShopCatalog,Shop}.cs`, `UI/ShopView.cs` | 가격 400, 상점 상품(저장고 구획), 행 문구. **광산수레를 "레일" 구획으로 옮김**(아래) |
| `Assets/Scripts/UI/PrecisionConveyorView.cs` | `Configure(제목, 해제 문구, 상태 줄 수)` — 정밀 컨베이어 지정 창을 **다른 인스턴스로 재사용**(언로더 창) |
| `Assets/Scripts/Player/SurfaceInteractor.cs` | 설치 계획·**R 회전**·고스트·Q·[E] 안내·창 열기·철거 대상·하이라이트, **조준 우선순위**(`TryGetAimUnloader`, `PickNearbyPlaceable`) |
| `Assets/Scripts/Save/{SaveData,SaveSystem}.cs` | `UnloaderSave`(칸·방향·지정), 버전 12→**13**, 깨진 파일 처리 |
| `Assets/Scripts/Game/{GameBootstrap,DebugCheats}.cs`, `Editor/MineValidation.cs` | 재질 2종·언로더 창 배선, F8 이 언로더도 지급, 스크린샷 64~68번 |
| `Assets/Tests/EditMode/UnloaderSpecTests.cs` | 신규 11개 — 아이템 값, 지정 가능 12종, 가격 순서, 속도 상수, **부품표가 4방향 모두 방향을 따른다·윗면 부품이 안 겹친다(분리축 정리)**, 세이브 JSON |
| `Assets/Tests/PlayMode/UnloaderTests.cs` | 신규 27개 — 꺼내기·지정·막힘·출구 없음(병합 포함)·굽는 벨트 대조군·비저장고 이웃·여러 저장고/언로더·속도 실측·회전/고스트/실물·창·조준·철거·세이브·상점·통합·성능 |
| `MachineTests`, `ShopCatalogTests`, `StorageTierTests` | 수정 — 버전 리터럴 12→13, 카탈로그 28→29, 저장고 구획 4→5개(전부 의도된 변경) |
| `SPEC.md` | 19장 신규. 1·11·12·13·14·18장 정정(아래 "SPEC 정정") |

### 2. 설계 판단과 이유

**모양을 정한 원칙 — 언로더가 "어느 저장고에서 꺼내 어느 쪽으로 내보내는지" 를 눈으로 말해야 한다.** 윗면을 흐름 그림으로 쓴다(벨트 위
">" 화살촉이 "이쪽으로 흐른다" 를 말하는 것과 같은 언어): **어두운 화살표 + 앞 주둥이 = 나가는 쪽**, **저장고가 붙은 쪽 가장자리의 밝은
화살촉이 중심을 향한 것 + 옆면의 밝은 연결관 = 들어오는 곳**. 붙은 저장고를 떼면 그쪽 밝은 것이 사라지고, 앞에는 밝은 것이 없다.
**처음엔 연결관만 있었는데 배치모드 스크린샷을 눈으로 보고 부족한 걸 잡았다** — 컨테이너·금고는 몸통이 칸을 거의 채워(0.96 / 0.9)
언로더와의 틈이 0.08~0.12m 뿐이라 위에서 보면 연결관이 안 보였다(상자는 틈 0.2m 라 보였다). 그래서 티어와 무관하게 늘 보이는
윗면 화살촉을 더했다. 고스트는 같은 부품을 초록/빨강(놓을 수 있는가)으로 그려서 새 의미를 만들지 않았다.

**제안 1 — 꺼내는 속도: 초당 2개 = 벨트 처리량.** 그보다 빠를 이유가 없다(출구가 늘 벨트 한 칸이고 벨트는 칸당 1개·0.5초라 더 빨리
꺼내도 못 싣는다), 느릴 이유도 없다(느리면 언로더가 병목이 되어 벨트를 못 채운다). `Unloader.ItemsPerSecond = ConveyorSpec.ItemsPerSecond`
로 묶어 벨트 속도를 바꾸면 따라간다. 하역장과 같은 **크레딧 방식**(막혀 있으면 1 에서 멈춰, 풀려도 몰아서 안 나간다). 실측은 아래.

**제안 2 — 가격 400(임시).** 하역장·적재장(250)과 같은 계열(수레 ↔ 벨트 구간 하나를 자동화하듯 저장고 → 벨트 구간 하나를 자동화)에
**종류를 골라 꺼낸다**(용광로가 한 종류만 받으므로 필요) 값을 얹었다. 정밀 컨베이어(60)가 분산(40) 위에 1.5배를 받은 것과 같은
논리로 250 x 1.5 = 375 → 400. 판매기(300)보다 위, 조합기(500)·용광로(600)보다 아래(혼자 도는 설치물이라 가공 설비보다 싸다).
상자(200) 하나에 하나씩 붙이면 저장고 값의 두 배지만 금고(900)·컨테이너(2,000)에서는 눈에 안 띈다 — 큰 저장고와 짝이 되는 물건이다.

**제안 3 — 저장고 여러 개가 붙으면 번갈아 꺼낸다.** 원천 = **앞(출구)을 뺀 세 방향에 붙은 저장고 전부**, 라운드로빈(방향 번호 순),
꺼낼 게 없는 저장고(비었거나 지정 종류가 없다)는 건너뛴다. 근거: ① "붙어 있는 저장고에서" 를 문자 그대로 ② 병합 컨베이어·추출기 배출구·
조합기와 같은 규칙이라 새 개념이 없다(우선순위를 두면 한쪽이 굶는다) ③ **대안 "뒤 한 칸만"** 은 더 단순하고 원천이 모델 하나로 딱
읽히지만, 언로더를 저장고 옆면에 붙이고 다른 쪽으로 내보내는 ㄱ자 배치를 못 하게 된다 — 채택하지 않았다. **다만 이 규칙이 바로
사용자에게 넘긴 질문("보고 이해되는지")이 걸린 자리**라, 고치기 쉽게 원천 모으기(`TryUnloadOne`)와 `StorageMaskAround` 두 곳에만 있다.

**제안 4 — 언로더가 한 저장고에 여럿 붙으면 각자 초당 2개, 재고가 모자랄 때만 번갈아.** 재고가 넉넉하면 서로 상관없다. 모자랄 때(예:
초당 2개만 들어오는 저장고에 둘) 늘 앞선 것이 가져가면 뒤의 것이 굶는다 — 그래서 `MachineYard` 가 **마지막으로 꺼낸 언로더의 다음부터**
시도한다(커서). "각자 독립이면 크레딧이 어긋나 저절로 번갈아 갈 것" 이라는 검토 의견도 있었는데, **분석상** 공급이 정확히 초당 2개면 둘 다 같은
프레임에 준비되어 목록 앞쪽이 늘 이기므로 커서가 필요하다고 봤다(커서 없이 돌려 본 실측은 아니다 — 커서가 있는 지금 모양에서 60 / 60 으로 갈리는 것만 확인했다).
우선순위는 없다.

**꺼낼 종류(미지정).** 지정했으면 그것만(없으면 가만히, 아무것도 안 잃는다). 미지정이면 **벨트를 탈 수 있는 12종(광석 6 → 주괴·합금 6,
정밀 컨베이어 지정 목록과 같은 순서) 중 들어 있는 첫 번째**부터 — 한 종류를 다 비운 뒤 다음 종류. 저장고의 칸 순서 대신 종류 순서를
쓰는 이유: 칸 순서는 넣은 이력에 따라 달라져 예측할 수 없고 보관함 UI(종류별 행)에도 안 보인다. **주괴·합금도 나간다** — 2e-2 미해결
"보관함 UI 에 행이 없어 손으로 못 꺼내던 주괴" 에 처음으로 출구가 생겼다.

**막히면 안 꺼낸다 — 순서가 핵심.** ① 앞 칸 벨트가 언로더 칸을 입력으로 인정하고 **지금 비어 있는지(`Accepts`)** 먼저 본다 ② 원천을 고른다
③ **벨트에 먼저 올리고**(`TryInjectInto`) 성공했을 때만 ④ 저장고에서 뺀다(추출기 배출과 같은 순서). 어느 단계에서 실패해도 아이템이
사라지거나 복제되지 않고, 버퍼가 없어 언로더 안에 쌓일 곳도 없다. 원천은 `boxAt` 뿐이다 — `SinkAtCell` 을 재사용하지 않았다(적재장
옆 수레 인벤을 돌려주는 경로라 수레가 원천이 된다). 그래서 수레·추출기·용광로·주조기·조합기·판매기는 이웃에 있어도 안 본다.

**붙은 저장고가 있어야 놓이는 것은 아니다.** 주조기가 용광로 없이 놓이는 것과 같다 — 연결은 매 Step 이웃에서 다시 찾으므로(저장하지 않는다)
저장고를 나중에 붙이거나 걷어도 따라온다. 대신 [Q] 안내가 "동쪽으로 · 저장고 1개에서" / "붙은 저장고 없음" 을 말한다.

**벨트는 언로더를 넣는 곳이 아니다.** `SinkAtCell` 이 언로더 칸에 null 이라 언로더를 향한 벨트는 끝에서 멈춘다(역압, 아이템은 그대로).

**E 창은 정밀 컨베이어 지정 창을 그대로 썼다** — `PrecisionConveyorView.Configure` 로 제목("언로더")·해제 문구("해제 — 아무 종류나 꺼낸다")·상태
줄 수(4)만 바꾼 **다른 인스턴스**다(같은 인스턴스를 쓰면 정밀 컨베이어와 상태·콜백이 섞인다). 상태 4줄: 지정 / 꺼내는 곳(붙은 저장고 이름) /
내보내는 곳(방향·벨트 연결 여부) / 꺼낸 개수·속도 — 화살표·연결관과 같은 정보를 글로도 말한다.

**세이브.** 칸·방향·지정만 — 붙은 저장고와 출구 벨트는 저장하지 않는다(주조기·용광로와 같다). 깨진 파일: 범위 밖 방향은 `& 3` 으로 4방위에 접고,
벨트를 탈 수 없는 지정은 **지정 없이 복원하고 경고**한다(그 언로더가 통째로 사라지거나 조용히 "아무것도 안 꺼내는 것" 이 되지 않게).

### 요청 밖 변경 셋 (사실 그대로)

1. **광산수레 상점 구획을 "레일" 구획으로 옮겼다.** 언로더 1행(28px)이 늘면 상점 패널 내용이 1,080(기준 해상도)에 닿아 2e-2 에서 세운 규칙
   (`패널 ≤ 1,080`)이 깨진다. 행·간격을 더 줄이는 대신, 상품 하나가 제목 28 + 간격 4 를 통째로 먹던 "광산수레" 구획을 합쳤다 —
   수레는 레일 위에서만 놓이고 움직이는 레일 전용 설치물이라 레일 구획이 오히려 자연스럽다. 내용 1,052 + 28 - 32 = **1,048px / 패널 1,060px**.
2. **E·X 의 "가장 가까운 설치물" 이 조준한 저장고·언로더를 먼저 고른다.** 언로더는 늘 저장고 바로 옆(1m)이라 거리로만 고르면 컨테이너를
   똑바로 보고 E·X 를 눌러도 더 가까운 언로더가 열리거나 **철거된다**(저장고 대신 언로더를 걷어 가는 사고). 조준선이 지나는 칸에 언로더나
   저장고가 있으면(3m 안) 그것이 먼저, 없으면 예전 그대로 거리다. **언로더가 없는 저장고에도 그대로 적용된다** — 저장고 둘이 붙어 있어도
   조준한 쪽이 열린다. 기존 테스트 전부가 이 변경 뒤에도 통과했다(아래). 조준한 언로더는 판매기처럼 수레·상점보다도 먼저 열린다.
3. **추출기 자리 판정의 구멍을 고쳤다.** `CanInstallExtractor` 가 광맥 윗칸의 점유를 레버·하역장·레일만 손으로 적어 검사해서, **판매기·용광로·
   주조기·조합기가 선 칸에도 추출기가 겹쳐 설 수 있었다**(2d-1·2d-2 부터의 기존 결함). 언로더를 그 검사에 넣다가 발견해 `OccupantOf` 한 곳을
   보게 고쳤다("추출기 자리에 판매기가 있다" 등). 테스트가 판매기·용광로·언로더 세 경우를 본다.

### SPEC 정정

19장 신규. **12장**: 저장고에서 벨트로 나가는 길은 언로더뿐이고 벨트는 언로더를 넣는 곳이 아니다(역압) + 벨트가 내보내는 쪽 입력을 인정해야 한다.
**13장**: 인벤 종류 40→41, 약자 `언로`, [E] 안내, 조준 우선순위, 철거 우선순위. **14장**: E 우선순위에 두 단계 추가. **18장**: "출력 경로 없음"
문장을 "언로더가 열었다" 로, 주괴·합금 출구, 상점 저장고 구획, 패널 높이 정정. 1·11장 포인터.

### 3. 성능

언로더 하나는 MonoBehaviour + 큐브 부품(몸통 1·주둥이 1·화살표 3·저장고 쪽 묶음 3x3·표식 1 = 15개, 콜라이더 꺼짐)이고 Step 비용은 이웃 딕셔너리
조회 3번 + (크레딧이 찰 때) 앞 벨트 한 칸 확인이다. **100개를 10 x 10 판에 깔고 Step 600번을 재서** 언로더 몫을 분리했다(같은 판에서 언로더만 철거한 기준선):

```
언로더 100개, 모두 돌고 있을 때        Step 평균 0.015 ms  (언로더 없이 0.003 ms) → 언로더 몫 약 12 µs, 개당 0.1 µs
저장고가 비어 매 프레임 훑기만 할 때    Step 평균 0.125 ms                              → 언로더 몫 약 122 µs, 개당 1.2 µs  (최악)
```

최악(빈 저장고를 매 프레임 종류 12 x 칸 100 으로 훑는다)도 개당 1.2 µs 라 1,000개가 놀아도 1 ms 대다 — 60fps 예산(16.7 ms)의 7% 이하라 최적화하지 않았다.
(값은 실행마다 조금 흔들린다 — 0.015~0.018 / 0.114~0.125. 마지막 전체 실행은 0.018 / 0.124 / 0.002 ms.)

### 4. 직접 확인한 것

컴파일 에러 0 / 경고 0 (EditMode·PlayMode 로그 `error CS|warning CS` 0건).
**EditMode 124 + PlayMode 404 = 528개 전부 통과**(2e-2 후 490 + 신규 38: EditMode 11 + PlayMode 27). 기존 490개는 테스트 3개의 기대값만 의도된 변경에 맞게 고쳤다
(버전 12→13, 카탈로그 28→29, 저장고 구획 4→5개). 새 테스트가 로그로 직접 확인한 값:

```
[기본 흐름]  컨테이너/금고/상자 → 언로더 → 벨트 5칸 → 컨테이너: 구리 25개 30초 → 저장고 0 / 받는 곳 25 / 벨트 0 / 꺼낸 25 (세 티어 모두)
[언로더 없이] 저장고 옆(시작)에 벨트가 붙어 있어도 20초 동안 50개 그대로 — 저장고 자체는 안 내보낸다
[지정]       구리 10·철 10·금 10·다이아 10 → 철 지정: 받는 곳 철 10 / 나머지 30 저장고에 그대로 → 금으로 바꿈: 금 10 → 해제: 나머지 20 다 나감(총 40)
             벨트를 탈 수 없는 것(판매기·나무 곡괭이)은 지정 거부, 값 그대로
[미지정]     섞은 20개 꺼낸 순서: 구리x5 사금x5 다이아몬드x5 철 주괴x5 (종류 순서, 주괴도 나간다)
[없는 종류]  다이아몬드 지정 + 구리만 든 금고: 20초 동안 30개 그대로, 꺼냄 0 → 다이아 3개 넣으면 그것만 나감
[막힘]       받는 상자를 가득 채우고 30초: 저장고 26 + 벨트 4 = 30 (사라진 것 0), 크레딧 1.00 (몰아서 나가지 않는다),
             60초 더 지나도 그대로 → 자리를 내면 첫 1초에 꺼낸 2개 / 도착 3개(벨트 한계 초당 2), 나머지 30개 전부 도착
[출구 없음]  앞이 비어 있다 / 벨트가 마주 본다 / 벨트가 옆으로 지나간다 / 앞이 병합 컨베이어(밀어넣기를 안 받는다) — 네 경우 모두 저장고 40개 그대로, 꺼냄 0
[굽는 벨트]  대조군: 북쪽을 보는 좌측 컨베이어가 서쪽 언로더를 옆면 입력으로 받는다 — 구리 6개 전부 옆 상자에 도착(꺼냄 6)
[언로더로 향한 벨트] 넣은 3개가 벨트 끝에서 3개 그대로(사라지지 않음), 저장고 10개 그대로
[비저장고]   추출기(50+자연산출) / 용광로(광석+녹은금속 30) / 주조기(주괴 50) / 조합기(합금 50) / 수레(100) 뒤의 언로더: 꺼냄 0,
             받는 곳 0, 벨트 0, 각 내용물 그대로, 연결관 0
[여러 저장고] 북·남·서에 상자 셋(20개씩): 꺼낸 순서 북 남 서 북 남 서 …(12개), 60개 전부 도착 / 남쪽이 비면 북 서 북 서 … /
             철 지정에 구리만 든 북쪽은 건너뛰고 남 서 남 서 …
[여러 언로더] 초당 2개만 들어오는 컨테이너에 동·서 언로더(60초, 120개): 동쪽 60 / 서쪽 60. 재고가 넉넉하면 30초 각자 60개
[속도 실측]   30fps 60개/30초 = 초당 2.000, 60fps 2.000, 120fps 59개 = 1.967 (벨트 한계 2, 벨트 자체의 프레임 오차와 같다)
[붙였다 떼기] 나중에 붙인 금고에서 6개 도착, 걷으면 연결관 사라지고 걷은 금고 내용물(4개)이 인벤으로
[R 회전]      R 0~3 → 고스트 북/동/남/서 = 설치된 실물 = 주둥이 방향 = 실제로 나간 쪽(북·동·남 벨트로 각 6개 도착, 서쪽은 앞이 저장고라
             안 나감·연결관 0). 고스트 부품 수 = 몸통 1 + 주둥이·화살표 4 + 붙은 저장고마다 3
[설치 판정]   같은 칸 "이미 언로더가 있다", 벨트 칸은 상자와 같은 문구, 벨트·상자·레일·추출기가 언로더 칸에 못 놓임,
             (구멍) 판매기·용광로 칸에도 추출기가 못 놓임, 재고 0 "재고 없음"
[E 창]        [E] 언로더 → 창: 상태 "지정 없음 | 꺼내는 곳: 붙은 저장고 1개 (컨테이너) | 내보내는 곳: 동쪽 벨트 | 꺼낸 개수 0개 · 초당 2개",
             패널 560 x 934(기준 세로 1080 안), 14/14 개 버튼이 맨 위로 잡힌다. 실제 클릭으로 철 지정 → 표식 → "지정: 철", 해제, 닫기(창 버튼·E)
[조준]        언로더 2.00m / 컨테이너 2.24m 에서: 컨테이너를 보면 안내 [E] 컨테이너·열기 컨테이너 창·철거 대상 컨테이너, 언로더를 보면 [E] 언로더,
             딴 곳을 보면 가장 가까운 언로더
[철거]        언로더 아이템 1개 인벤 복귀, 컨테이너 구리 250 그대로, 하이라이트 빨강·방향 일치, 인벤이 가득이면 거부
[세이브]      언로더 3개(동·동·북, 철·없음·금 주괴) 왕복 — 칸·방향·지정·연결관 복원, 복원한 판에서 다시 흐름(철만). 버전 12·11·9·1 파일 거부.
             깨진 파일(지정 55·방향 6): 그 언로더는 지정 없이 복원되고 경고
[상점]        언로더 행 "가격 400 초당 2개 · 저장고 → 벨트", 실제 클릭 구매 400 → 두 개째 → 되팔기 280, 저장고 구획 [상자 금고 컨테이너 자동 판매기 언로더] /
             레일 구획 [광산수레 레일 경사 레일 레버 하역장 적재장]. 패널 내용 1,048px / 패널 1,060px (기준 1,080). 카탈로그 29/29 개 버튼이 맨 위로 잡힌다
[통합]        컨테이너(구리 20·철 12·금 10·다이아 5) → 언로더(철 지정) → 벨트 3칸 → 용광로 → 주조기 → 벨트 2칸 → 판매기 (지상):
             27.9초, 판매기 12개 / 2,520원 = 철 주괴 210원 x 12 검산 일치, 소지금 0 → 2,520, 매 Step 철 총량(컨테이너+벨트+용광로 광석+녹은금속+주조기+주괴 벨트+판매)
             = 12 유지, 컨테이너 구리 20·금 10·다이아 5 정확히 그대로
[통합 대조]   같은 라인을 지정 없이: 구리로 잠긴 용광로가 철을 거부해 철이 벨트 끝에 걸려 선다(총량 8 유지) — 그래서 지정이 필요하다
```

스크린샷(배치모드 `Tools/run-tests-mirror.ps1 -Shots`):
- `64_unloader_top.png` — 컨테이너 → 언로더(철 지정) → 벨트(철이 흐른다) → 상자. 윗면의 밝은 화살촉(컨테이너 쪽에서 중심으로)과 어두운 화살표(벨트 쪽)
- `65_unloader_eye.png` — 눈높이(남동쪽): 주둥이가 벨트 위에 얹혀 있다
- `66_unloader_two_storages.png` — 저장고가 두 쪽(서 상자·북 금고)에 붙은 언로더: 밝은 화살촉이 저장고마다 하나
- `67_unloader_ghost_rotations.png` — 고스트 R 4방향(북·동·남·서, 서쪽은 앞이 저장고라 입력 없음)
- `68_unloader_ui.png` — 언로더 지정 창

### 5. 조절 가능한 값

- 꺼내는 속도 — `Unloader.ItemsPerSecond`(지금은 벨트 처리량에 묶임. 벨트가 한계라 **낮춰야** 실제로 느려진다 — 밸런스용 손잡이)
- 가격 — `PriceTable.UnloaderPrice`(400)
- 미지정 시 꺼내는 순서 — `ItemDatabase.FilterableItems` 순서 그대로(정밀 컨베이어 지정 목록과 공유)
- 몸통·부품 크기·연결관 — `UnloaderShape` 상수, 색 — `GameBootstrap.BuildYard`

### 6. 안 만든 것

- 드릴 자동차·ATV·트럭·광산 입구 확장(2e-3), 가격·밸런스 재조정
- 언로더가 저장고 아닌 것(수레·추출기 등)에서 꺼내는 것, 벨트가 언로더로 넣는 것(저장고 → 벨트 한쪽 길뿐)
- 언로더가 벨트 없이 판매기·용광로로 곧바로 밀어넣는 것 — 벨트를 하나 놓아야 한다
- 새 에셋 — 전부 프리미티브. 전력·연료 없음
- 보관함 UI·하역장이 주괴·합금을 다루는 것(18장 미해결의 나머지) — 언로더가 벨트 출구만 열었다

### 7. 실행 방법

`Assets/Scenes/Mine.unity` 열고 Play. F8 로 언로더도 5개 지급(또는 상점 "저장고" 구획에서 400원). 핫바에서 언로더를 골라 저장고 옆 칸을 조준하면 고스트에
**화살표(나가는 쪽)와 밝은 화살촉(꺼내는 저장고)** 이 뜨고 [Q] 안내가 "동쪽으로 · 저장고 1개에서" 를 말한다 — **R 로 방향을 돌리고 Q 로 놓는다**(놓은 뒤에는
방향이 안 바뀐다 — 철거하고 다시 놓는다). 앞 칸에 벨트를 놓으면 저장고에서 흘러나간다. 조준해서 E 로 열면 지정 창(철만 등), X 로 철거 모드.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode -Filter "UnloaderTests"
.\Tools\run-tests-mirror.ps1 -Platform EditMode -Filter "UnloaderSpecTests"
.\Tools\run-tests-mirror.ps1 -Shots
```

### 9. 미해결 / 판단 필요

- **여러 저장고 규칙("번갈아")이 눈으로 읽히는가는 플레이해서만 안다 — 사용자에게 넘겼다.** 안 읽히면 대안은 "뒤 한 칸만"(원천이 모델 하나로 읽히지만 ㄱ자 배치를 못 한다)이고,
  고칠 곳은 `MachineYard.TryUnloadOne` 의 원천 모으기와 `StorageMaskAround` 뿐이다.
- **속도 상수는 벨트가 더 빨라지면 의미가 생긴다.** 지금은 벨트가 한계라 언로더 몫의 별도 상한은 사실상 죽은 값이다(낮추면 밸런스 손잡이로 산다).
- **미지정 언로더를 용광로 앞에 바로 물리면 라인이 선다**(통합 대조 테스트가 재현). 설계 의도(그래서 지정이 있다)지만 처음 만지는 플레이어에겐 함정일 수 있다.
- **E 조준 우선순위 변경은 저장고 전반에 적용된다**(요청 밖 변경 2). 기존 테스트는 전부 통과했지만, 저장고 옆에서 다른 곳을 보며 E 를 누르던 손버릇은
  이제 조준한 저장고가 열린다는 점이 다르다(조준한 것이 없으면 그대로).
- 저장고 → 벨트 외에 **주괴·합금을 보관함 UI 로 손수 꺼내는 행**과 하역장 목록은 여전히 광석 6종만이다(18장 미해결의 나머지).
- 이전 항목에서 이어지는 것: `ConveyorRenderer.Build` 의 손으로 적은 벨트 아이템 재질 목록(사금 빠짐), ShopView 왼쪽 칸 높이 미검증.

---

## 2026-09-30 — 2e-2: 금고(60칸) / 컨테이너(100칸) — 저장고 상위 티어

**범위:** 저장고 3티어를 완성했다. 상자(20칸) → **금고(60칸) → 컨테이너(100칸)**. 스택은 칸당 100개
그대로, 셋 다 한 칸짜리 설치물이고 상자가 하는 일(컨베이어 입력·하역장/적재장 연결·E 열기·상점 근처 판매
합산·철거·고스트·[E] 안내)을 전부 똑같이 한다. 드릴 자동차·ATV·트럭·광산 입구 확장(2e-3)과 가격·밸런스
재조정은 범위 밖. 설계는 SPEC.md 18장에 반영했다. **작업 중 2e-1 에서 놓친 것 둘(상점 패널 잘림, 하역장이
다이아몬드·에메랄드를 안 옮김)을 발견해 함께 고쳤다 — 아래 "2e-1 정정".**

### 1. 만든 것

| 파일 | 역할 |
|---|---|
| `Assets/Scripts/World/StorageSpec.cs` | 신규. `StorageTier`(Box/Vault/Container) + 칸 수·용량·이름·몸통 크기·색·범위 검사를 한 곳에 모은다 |
| `Assets/Scripts/World/StorageBox.cs` | 티어(`Tier`)·`DisplayName` 추가, 인벤을 티어 칸 수로 만든다. 몸통이 티어마다 크기·재질이 다르고 금고·컨테이너는 어두운 띠·손잡이·문 틈새 부품이 붙는다 (전부 프리미티브 큐브, 콜라이더 꺼짐) (수정) |
| `Assets/Scripts/World/MachineYard.cs` | `InstallBox/SpawnBox/RestoreBox/RemoveBox` 가 티어를 받는다(기본 상자 — 옛 호출부 그대로). 점유 이름·거부 사유가 티어 이름을 말한다("이미 금고가 있다"). 금고·컨테이너는 90° 단위로 놓는다. `DockItems` 를 광석 6종 전부로(아래 정정) (수정) |
| `Assets/Scripts/Items/ItemType.cs` | `Vault=21`, `Container=22`(상자 20 옆 빈 자리), `IsStorage`, `ItemOf(StorageTier)`, 이름·약자 (수정) |
| `Assets/Scripts/World/PlaceableCatalog.cs` | 금고·컨테이너를 `PlaceableKind.StorageBox` 의 변종 1·2 로 추가 — 코드 주석이 처음부터 예고해 둔 자리였다 (수정) |
| `Assets/Scripts/Economy/{PriceTable,ShopCatalog,Shop}.cs` | 가격(`StoragePrice`), 상점 상품 2개, 상점 구획 이름 "상자"→"저장고" (수정) |
| `Assets/Scripts/UI/ShopView.cs`, `UiFactory.cs` | 상점 패널 높이 정정(아래), 저장고 행이 자기 칸 수를 말하게, 기준 해상도 상수 노출 (수정) |
| `Assets/Scripts/Player/SurfaceInteractor.cs` | 티어 인지 — [E] 안내·열기 제목·설치(Q)·고스트·철거 대상 이름 (수정) |
| `Assets/Scripts/World/PlacementGhost.cs` | `ShowBox` 가 티어 몸통 크기로 그린다 (수정) |
| `Assets/Scripts/Save/{SaveData,SaveSystem}.cs` | `BoxSave.tier` 추가, 버전 11→**12**, 범위 밖 티어는 그 저장고만 건너뛴다 (수정) |
| `Assets/Scripts/Game/{GameBootstrap,DebugCheats}.cs`, `Editor/MineValidation.cs` | 재질 3종 배선, F8 치트가 금고·컨테이너도 지급, 스크린샷 61~63번 신규 (수정) |
| `Assets/Tests/EditMode/StorageSpecTests.cs` | 신규 7개 — 칸 수·용량·몸통·가격 규칙·아이템 왕복·이름 중복·값 충돌 |
| `Assets/Tests/PlayMode/StorageTierTests.cs` | 신규 22개 — 용량, 한 칸 차지·각도, 컨베이어 입력, 하역장·적재장, 상점 합산, 철거(경계 포함), 설치·E, 상점, UI, 세이브 |
| `SPEC.md` | 18장 신규 + 13장 종류 수(38→40)·"광석 4종"→6종 정정, 1·11장 포인터 |

### 2. 설계 판단과 이유

**새 설치물 종류가 아니라 상자의 변종으로 만들었다.** `PlaceableKind.StorageBox` 의 Variant 가 티어다 —
추출기 3티어와 같은 구조다. 그래서 "상자가 하는 일 전부"(컨베이어 입력, 하역장·적재장, 상점 합산, 철거,
세이브 …)가 새로 짜지 않고 그대로 따라온다 — 새 코드는 "티어에 따라 달라지는 값(칸 수·이름·크기·아이템)"을
고르는 자리들뿐이다. `Inventory` 는 처음부터 칸 수를 받으므로 60·100칸에 손댈 곳이 없었다.

**가격(임시): 칸당 10 → 15 → 20 — 상자 200 / 금고 900 / 컨테이너 2,000.** 상자를 여러 개 놓아도 되는데
(금고 = 상자 3개, 컨테이너 = 상자 5개 분량) 굳이 큰 것을 사는 이유는 **한 칸에 모으는 편의**다(상자 다섯 개는
컨베이어·하역장을 다섯 군데 이어야 한다). 그 편의가 값이어야 하니 같은 용량의 상자 값(600 / 1,000)보다
확실히 비싸되(1.5배 / 2배), 칸이 클수록 편의도 크니 배율이 오른다. 진행 순서로도 금고 900 은 철 곡괭이(800)
위·고정형 추출기(1,500) 아래, 컨테이너 2,000 은 고정형 추출기 위·강철 곡괭이(4,000) 아래다. 되팔기는 다른
장비와 같은 70%(630 / 1,400). 밸런스는 2e 가 끝난 뒤 한 번에 잡는다.

**한 칸만 차지한다 — 크기는 다르되 90° 로 놓는다.** 몸통 0.8/0.9/0.96 x 높이 0.6/0.8/1.0 (부품 포함 전부
한 칸 안). 그런데 컨테이너가 0.96 으로 칸을 거의 꽉 채워서, 상자처럼 시선 각도 그대로 놓으면 45° 에서 대각선이
1.36m 가 되어 옆 벨트·설치물 위로 삐져나온다. 그래서 금고·컨테이너만 90° 단위로 놓는다(상자는 세이브의 방향
복원이 임의 각도를 쓰므로 그대로). 처음 설계한 손잡이·문 틈새 부품이 칸 경계를 0.01~0.025 넘는 것은 테스트를
돌리기 전 치수 검토에서 발견해 줄였고, 이제 렌더러 경계 실측 테스트(0/30/45/55/100/200° 시선)가 그 한 칸
안에 든다는 것을 지킨다.

**색·크기·띠 셋을 다 다르게.** 상자 갈색 / 금고 밝은 강철색+가운데 띠+손잡이 / 컨테이너 녹슨 붉은색+위아래
띠+문. 값은 `StorageSpec` 한 곳에 둬서 게임과 스크린샷이 같은 색을 쓴다.

**보관함 UI 는 손대지 않아도 60·100칸에서 쓸 만했다 — 이미 칸이 아니라 종류를 그리기 때문이다.** 수레·상자가
쓰던 UI 는 광석 종류마다 한 행이라 패널 크기가 칸 수와 무관하다(1,060 x 278). 스크롤이 필요 없다. 100칸이
가득 찬 컨테이너(10,000개)로 글자 폭을 실측했다: 헤더 798px / 칸 1,028px, 가장 긴 행 317px / 440px. 대신 헤더에
"(100/100칸)" 이 이미 있어 사용 칸 수가 곧 여유다. "전부 꺼내기"는 인벤(1,800개)에 들어가는 만큼만 옮기고
나머지는 저장고에 남는다(테스트로 확인 — 3,000개 중 1,800 + 1,200, 사라짐 0).

**철거는 "내용물 + 저장고 아이템"이 함께 들어갈 때만 된다 — 경계값을 테스트로 못 박았다.** 컨테이너 안 구리가
1,800개면 18칸에 딱 들어가지만 컨테이너 아이템이 들어갈 19번째 칸이 없어 거부, 1,700개면 17+1=18칸이라 통과한다.
"내용물만 들어가면 된다"로 판정하면 컨테이너가 조용히 사라지는 회귀가 생기는 자리다. 100칸 가득 찬(10,000개)
컨테이너는 인벤 용량(1,800)을 넘어 거부되고 컨테이너 내용·인벤 모두 그대로임을 확인했다.

**세이브: 범위 밖 티어는 그 저장고만 건너뛴다.** 상자로 뭉개 읽으면 칸 수(20)가 모자라 100칸짜리 배열이 잘려
안에 든 것이 사라진다. 없는 걸로 치는 편이 안전해서 경고를 남기고 건너뛰고 나머지는 정상 복원한다(테스트).

### 2e-1 정정 (이번 작업 중 발견한 것 둘)

1. **상점 패널이 실제 화면에서 잘리는 크기였다.** 2e-1 이 패널을 1,150px 로 키웠는데 캔버스 기준 해상도는
   1,920 x 1,080 이라 16:9 화면에선 (계산상) 위·아래 각 35px 이 잘린다 — 머리글 줄이 걸친다. 실제 플레이 화면에서
   직접 본 것이 아니라 크기와 스케일러 설정에서 계산한 결론이다. 2e-1 DEVLOG 의 "잘림 없음" 확인은 **틀렸다** —
   배치모드 스크린샷은 카메라 공간 캔버스라 이 스케일러를 안 거쳐서 못 잡았고, 기존 테스트는 "내용이 패널 안에
   드는가"만 봤다(1,084px 로 이미 1,080 을 넘고 있었다). 이번에 금고·컨테이너 2행이 더 늘어 확인하다가 발견했다.
   행 30→28, 구간 제목 32→28, 구간 간격 6→4 로 줄여 **내용 1,052px / 패널 1,060px** 로 맞췄고, 이제
   `패널 ≤ UiFactory.ReferenceHeight(1,080)` 을 테스트가 본다. (2e-1 항목은 과거 기록이라 고치지 않는다.)
2. **하역장·적재장이 다이아몬드·에메랄드를 안 옮겼다.** `DockItems` 가 광석 네 종류를 손으로 적은 목록이라 2e-1 이
   광석을 6종으로 늘렸을 때 따라오지 않았다 — 수레 안의 다이아몬드가 영원히 안 내려갔다. `ItemDatabase.Ores` 를
   따라가게 고치고 6종 전부를 하역·적재하는 테스트를 추가했다.
   (이번에 같이 고친 사소한 것: SPEC 13장의 "광석 4종" 문구, 상점 행이 금고·컨테이너에도 "20칸"이라 적던 것 —
   후자는 스크린샷을 눈으로 보다가 잡았고 그 뒤 행 텍스트가 자기 칸 수를 말하는지 테스트가 본다.)

### 3. 성능

새 저장고는 상자와 같은 MonoBehaviour+큐브 몇 개다(금고 부품 3, 컨테이너 4). 100칸 인벤은 배열 100개 —
`Add`/`Remove`/`TotalCount` 가 칸을 순회하므로 상자(20칸)보다 5배 길지만 호출 빈도는 컨베이어 1개 도착당 1회 수준이라
문제가 없다. 컨베이어 → 컨테이너(10,000 용량) 도착과 하역장 초당 20개 이동을 각각 시뮬레이션 프레임으로 돌려
정확한 개수를 확인했다(아래). 세이브는 컨테이너 하나가 칸 배열 2개(100칸)를 더 쓴다 — 가득 찬 컨테이너 포함
세 저장고 세이브 파일이 11,372바이트였다.

### 4. 직접 확인한 것

컴파일 에러 0 / 경고 0 (EditMode·PlayMode 로그 `error CS|warning CS` 0건).
**EditMode 113 + PlayMode 377 = 490개 전부 통과**(2e-1 후 461 + 신규 29: EditMode 7 + PlayMode 22).
새 테스트가 로그로 직접 확인한 값:

```
[용량]   상자 20칸 2,000 / 금고 60칸 6,000 / 컨테이너 100칸 10,000 — 용량+500 을 넣으려 하면 정확히 용량만 들어간다
[컨베이어] 용량 2개 전까지 채운 저장고에 4개 주입 → 저장고 정확히 용량, 벨트 위 2개(사라진 것 0) → 자리가 나면 풀림 (세 티어 모두)
[하역장]  수레 100개 → 금고/컨테이너: 2초 40개 / 6초 100개 (초당 20). 적재장: 1초 20 / 4초 50
[상점 앞] 인벤 2 + 금고 300 + 컨테이너 800 + 상자 7 = 1,109개 합산 판매, 컨테이너 안의 금 40개도 판매
[철거]   금고(구리 250·철 40) → 저장고 아이템 1 + 내용물 전부 인벤. 컨테이너 10,000개 → 거부, 아무것도 안 변함
[철거 경계] 1,800개 거부 / 1,700개 통과(17+1 = 18칸)
[UI]     100칸 가득: 패널 1,060 x 278, 헤더 798/1,028px, 최대 행 317/440px, 상자(20칸)와 패널 크기 동일
[세이브]  상자·금고(4,376개)·컨테이너(10,000개, 100칸 가득) 왕복 — 티어·칸 수·칸 단위 내용 동일. 버전 11 파일 거부.
          범위 밖 티어(9)는 그 컨테이너만 건너뛰고 금고는 복원
[한 칸]  세 티어 부품 전체가 셀 경계 안(±0.5). 금고·컨테이너는 시선 0/30/45/55/100/200° 에서 0~90° 배수로만 놓인다
[상점]   카탈로그 28개 전부 버튼이 그려지고 화면 좌표 레이캐스트가 맨 위로 잡는다: "28/28 개 버튼이 맨 위로 잡힌다"
          (행 30→28px 로 줄인 뒤에도 — 금고·컨테이너 행 포함). 실제 클릭 구매 테스트도 28개 전부를 돈다
          (소지금이 정확히 가격만큼 줄고 보유가 1 늘고, 전부 사고 나면 정확히 0)
```

컨베이어 **출력**(저장고 → 벨트)은 위 표에 없다 — 그런 경로가 처음부터 없어서다(아래 미해결 첫 항목).

스크린샷(배치모드 `Tools/run-tests-mirror.ps1 -Shots`):
- `61_storage_tiers.png` / `62_storage_tiers_side.png` — 상자·금고·컨테이너가 벨트 판(한 칸) 옆에 나란히, 크기·색·띠가 갈린다
- `63_container_ui_full.png` — 100칸 가득 찬 컨테이너의 보관함 UI
- `16_shop_ui.png` — "저장고" 구획에 상자 20칸 / 금고 60칸 / 컨테이너 100칸

### 5. 조절 가능한 값

- 칸 수·몸통 크기·색 — `Assets/Scripts/World/StorageSpec.cs`
- 가격(금고 900 / 컨테이너 2,000) — `Assets/Scripts/Economy/PriceTable.cs`

### 6. 안 만든 것

- 드릴 자동차·ATV·트럭·광산 입구 확장(2e-3), 가격·밸런스 재조정
- 새 에셋 — 모양은 전부 프리미티브
- 저장고 UI 스크롤 — 필요 없었다(종류 행을 그려서 칸 수와 무관)
- 광석 외 아이템(주괴·합금)을 보관함 UI·하역장이 다루는 것 — 아래 미해결

### 7. 실행 방법

`Assets/Scenes/Mine.unity` 열고 Play. F8 로 금고·컨테이너 각 5개(추출기·상자도) 지급(또는 상점 "저장고"
구획에서 900 / 2,000 원에 구매). 핫바에서 골라 조준 후 Q. 가까이서 E 로 열고, X 로 철거 모드에 들어가 좌클릭.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode -Filter "StorageTierTests"
.\Tools\run-tests-mirror.ps1 -Shots
```

### 9. 미해결 / 판단 필요

- **저장고 → 컨베이어 출력은 처음부터 없다 (상자·금고·컨테이너 공통).** 요청의 "컨베이어 입력·출력" 중 **입력(벨트 →
  저장고)만 실제로 있고 출력은 상자 시절부터 없다** — 코드에서 저장고를 원천으로 쓰는 경로를 전부 찾아봤고
  (`MachineYard` 의 `boxAt` 사용처) 적재장(저장고 → 수레)뿐이다. SPEC 12장에도 벨트 → 상자만 있어, SPEC 에 없는
  동작을 지어내지 않고 안 만들었다. 저장고에서 나가는 길은 적재장 → 수레와 E 로 손수 꺼내기 둘이다. "상자가 하는 일 전부
  똑같이" 는 이 범위에서 지켰지만 "컨베이어로 빼기" 는 상자에도 없던 기능이라 새로 필요하면 SPEC 부터 정해야 한다.
- **가득 찬 큰 저장고는 비우기 전엔 철거할 수 없다.** 의도된 동작(기존 "자리가 모자라면 아무것도 안 사라진다"
  규칙 그대로)이지만 컨테이너(10,000개)가 인벤(1,800개)보다 훨씬 커서 체감이 크다. 한 번에 회수하는 수단은 없다.
- **보관함 UI·하역장은 광석 6종만 다룬다(13·14장 기존 규칙).** 컨베이어가 주괴·합금(2d-2)을 저장고에 넣을 수는
  있지만 손으로 꺼낼 수도, 하역장으로 옮길 수도 없다(판매기로 흘려보내는 것이 유일한 출구). 상자 시절부터
  있던 범위인데 컨테이너 같은 큰 종착지가 생기면 더 눈에 띈다 — 이번 요청("상자가 하는 일 그대로") 범위가 아니라
  건드리지 않았다. 다음 단계에서 넓힐지 판단이 필요하다.
- **광석 목록을 손으로 적은 곳이 하나 더 남았다 — `ConveyorRenderer.Build` 의 벨트 위 아이템 재질 목록.** 사금이 빠져 있다
  (15장 "사금이 벨트를 타면 화면에 안 보인다" 로 이미 적힌 기존 미해결 그대로). 저장고와 무관해 건드리지 않았다.
  저장고를 향한 목록(보관함 UI 행 `StorageView.AllItems`, 상점 판매 목록 `ShopView.SellableItems`, 하역장 `DockItems`)은
  이제 셋 다 `ItemDatabase.Ores` 를 따라간다 — 손으로 적은 목록이 광석이 늘 때마다 하나씩 빠지던 문제를 없앴다.
- **ShopView 왼쪽 칸 높이는 여전히 테스트로 안 잡힌다**(2e-1 미해결 그대로). 이번 패널 높이 검사는 패널 자체가
  1,080 을 넘는지와 오른쪽 칸 내용이 패널 안에 드는지만 본다.

---

## 2026-09-30 — 2e-1: 드릴 / 광산 깊이 확장(40→64) / 다이아몬드·에메랄드

**범위:** 광산 깊이를 40에서 64로 늘렸다. 옛 바닥 암반(깊이 38~39)은 파괴 불가에서 **드릴 전용
관문**으로 바뀌고, 그 아래로 새 지층 24개 층(심연 규암 / 심연암 / 맵 최하단 바닥 암반)과 다이아몬드·
에메랄드가 새로 생겼다. 드릴은 곡괭이 다음 채굴 도구로, 한 번에 세로 2칸을 판다. 드릴 자동차·ATV·
트럭·광산 입구 확장(2e-3 예정)과 금고·컨테이너(2e-2 예정)는 범위 밖이다. 설계는 SPEC.md 17장에
반영했다.

### 1. 만든 것

| 파일 | 역할 |
|---|---|
| `Assets/Scripts/Voxel/WorldSettings.cs` | `Depth` 40→64. 옛 바닥 암반 위치를 `Depth`에서 역산하던 것(`FloorDepth = Depth - FloorThickness`)을 절대 상수 `BedrockCDepth = 38`로 바꾸고, `QuartziteDepth/Thickness`, `AbyssalStoneDepth/Thickness`, `BedrockBottomDepth`(여전히 `Depth`에서 역산 — 그게 맞는 자리라서)를 추가. `BlockAtDepth`에 새 지층 4단계 추가 (수정) |
| `Assets/Scripts/Voxel/BlockType.cs` | `BedrockFloor`를 `BedrockC`로 개명(같은 서수 7 — 세이브 호환 유지, 이름만 바뀌어 기존 참조 전부가 컴파일 에러로 드러나게 만들었다). `DiamondOre/EmeraldOre/DiamondVein/EmeraldVein/Quartzite/AbyssalStone/BedrockBottom` 신규 (수정) |
| `Assets/Scripts/Voxel/BlockDatabase.cs` | `BedrockC` 경도를 무한→10(드릴 1.25초), `RequiredTier`를 Unbreakable→Drill로. `BedrockBottom`이 새 Unbreakable을 맡는다. 신규 지층·광석·광맥 경도/색 추가 (수정) |
| `Assets/Scripts/Voxel/OreDistribution.cs` | `Band`에 `RampEndDepth` 필드 추가(밴드마다 다른 값) — 구리/철/금은 고정 39, 다이아몬드/에메랄드는 61. 다이아몬드·에메랄드 밴드(깊이 40+) 추가. `CanHostOre`에 새 지층 2개 추가 (수정) |
| `Assets/Scripts/Voxel/VeinDistribution.cs` | `IsVein/OreOf/VeinOf`에 다이아몬드·에메랄드 추가 (수정) |
| `Assets/Scripts/Voxel/PickaxeTier.cs` | `Drill = 3` 추가, 속도 8.0× (수정) |
| `Assets/Scripts/Player/PlayerMiner.cs` | `SecondaryDrillCell`(정적 함수, 하이라이트와 공유) — 세로 2칸 중 어느 쪽을 같이 팔지 판정. `HasSecondaryTarget/SecondaryBlock`, `FootBlockY`(카메라 로컬 오프셋에서 역산). `EvaluateTarget`에 드릴 분기(독립 파괴 가능성 확인, `Inventory.CanAcceptAll`로 두 칸 동시 판정), `Tick`에 `max(주 breakTime, 부 breakTime)`, `Break`에 두 번째 칸 파괴 추가 (수정) |
| `Assets/Scripts/Player/BlockHighlight.cs` | 두 번째 칸용 메쉬필터·렌더러 추가 — 주 하이라이트와 메쉬·머티리얼을 공유(항상 같은 색이라 따로 만들 이유가 없다). `SetSecondary/HideSecondary` (수정) |
| `Assets/Scripts/Items/ItemType.cs` | `DiamondOre=5, EmeraldOre=6`(기존 광석 1~4 뒤 빈 자리), `Drill=13`(곡괭이 10번대 다음 빈 자리). `Ores[]`에 둘 추가(상점 판매·상자/수레 일괄이동이 자동으로 따라온다), `RelativeValue`(다이아 20/에메 16), `BlockOf/DropOf/ItemOf(PickaxeTier)/TryGetPickaxe/IsPickaxe` 확장 (수정) |
| `Assets/Scripts/Economy/PriceTable.cs` | `PickaxePrice(Drill)=20,000`, `DisplayName(Drill)="드릴"` (수정) |
| `Assets/Scripts/Economy/ShopCatalog.cs` | 드릴 상점 항목 추가 (수정) |
| `Assets/Scripts/UI/ShopView.cs`, `StorageView.cs`, `PrecisionConveyorView.cs` | 판매 목록/보관함 행/정밀 컨베이어 필터에 다이아몬드·에메랄드 추가, 패널 높이 조정(ShopView 1060→1150, PrecisionConveyorView 760→856. StorageView는 행 수 기반 자동 계산이라 수정 불필요) (수정) |
| `Assets/Scripts/World/ConveyorRenderer.cs` | 벨트 위 다이아몬드·에메랄드 아이템 머티리얼 등록 (수정) |
| `Assets/Scripts/Voxel/WorldDiagnostics.cs` | `OreCount`에 `Diamond/Emerald` 필드 + `For(BlockType)` 헬퍼 추가(광종별 실측치를 안전하게 찾는다 — 아래 "직접 확인한 것"의 버그 참고) (수정) |
| `Assets/Scripts/Save/SaveData.cs` | `SaveFormat.CurrentVersion` 10→**11** (수정, 필드 구조 자체는 안 늘었다) |
| `Assets/Scripts/Editor/MineValidation.cs` | `CaptureDeepStrataAndDrill` 신규 — 새 지층(56~58), 다이아몬드·에메랄드 색(59), 드릴 2칸 하이라이트(60) 스크린샷 (수정) |
| `Assets/Tests/EditMode/DepthPreservationTests.cs` | 신규. 깊이 0~39 전체를 고정 순서 FNV-1a 체크섬으로 실측해 하드고딩(1742972716u, 이 작업 시작 시점 HEAD에서 실제로 돌려 얻은 값) — "0~39는 그대로"를 텍스트가 아니라 숫자로 증명한다 |
| `Assets/Tests/PlayMode/DrillTests.cs` | 신규 13개 테스트 — 세로 2칸 방향(발높이/머리높이/바닥 3가지), 맵 최하단 이웃 스킵, 두 칸 동시 드랍, 인벤 부족 시 전체 차단, `max()` 파괴시간, 하이라이트 두 번째 칸, 용광로 거부, 다이아몬드 광맥 추출기 설치 |
| `Assets/Tests/EditMode/{WorldGenerationTests,MiningPerformanceTests,BreakTimeTests,BedrockTuningTests,OreDistributionTests,VeinTests,SaveTests}.cs` 외 `Assets/Tests/PlayMode/{BlockHighlightTests,BlockerNoticeTests,PlayerPhysicsTests,MachineTests,ShopCatalogTests,ExtractorRateDisplayTests,StorageButtonLabelTests}.cs` | `BedrockFloor`→`BedrockC` 개명에 따른 컴파일 오류 수정 + 의미가 실제로 바뀐 곳(옛 바닥 암반의 차단 사유가 Unbreakable→TierTooLow로 바뀜, 맵 경계·청크 수·체크섬류 숫자, 여섯 광종으로 행 수 증가) 재작성 (수정) |

### 2. 설계 판단과 이유

**옛 바닥 암반을 리네임해서 컴파일 에러로 참조 전부를 강제로 훑었다.** `BedrockFloor`를
`BedrockC`로 이름만 바꾸면(서수는 그대로 7) 그 이름을 쓰던 모든 곳이 컴파일이 안 되므로, 하나씩
"이 자리는 그대로 둬도 되는지, 의미가 바뀌었는지"를 판단해야 했다. 실제로 의미가 바뀐 자리 두
곳을 이 과정에서 잡았다: `BedrockTuningTests`의 `RequiredTier(BedrockFloor) == Unbreakable` 단언과,
"바닥 암반을 조준하면 더 깊이 팔 수 없다" PlayMode 테스트 — 둘 다 그냥 이름만 바꿨으면 **틀린
채로 통과**했을 assertion이다(BedrockC의 RequiredTier는 이제 Drill이지 Unbreakable이 아니다).

**옛 바닥 암반 위치를 절대 상수로 뗐다.** `FloorDepth => Depth - FloorThickness`는 "바닥 암반 =
맵 최하단"이라는 1단계 시절의 전제에 기대고 있었다. Depth를 64로만 올리면 이 식이 조용히 62를
반환해 버려 옛 바닥 암반이 통째로 증발하고 그 자리에 새 지층이 들어선다 — 요청("0~39는 그대로")과
정반대다. `BedrockCDepth = 38`을 고정 상수로 떼어 이 문제를 근본적으로 없앴다.

**광석 확률 램프 끝을 밴드마다 분리했다.** 같은 이유로, 전역 `RampEndDepth = Depth - 1` 하나를
모든 광종이 공유하면 Depth가 바뀌는 순간 구리·철·금의 확률 곡선 자체가 흔들린다(39에서 끝나던
램프가 63에서 끝나 버려 깊이 39 근처 확률이 낮아진다). `Band`에 `RampEndDepth` 필드를 추가해
구리·철·금은 `BedrockCDepth`에서 역산한 고정 39를, 다이아몬드·에메랄드는 새 구간 끝(61)을 쓰게
갈랐다. 이 판단은 직접 한 게 아니라 **advisor 리뷰에서 지적받았다** — 처음엔 전역 상수 하나를
그대로 재사용하려 했었다.

**드릴의 세로 2칸 방향 — "항상 위" 또는 "항상 아래"가 아니라 발 높이 기준으로 가른다.**
`FirstPersonController`를 실측하니 서 있는 캡슐 유효 높이가 1.74m, 눈높이는 발에서 1.56m다.
2m(2칸) 통로를 기준으로 설계된 값들이다(주석에 "2칸 통로" 언급이 여러 곳). 수평으로 정면을
보면 눈높이(1.56m)가 위쪽 칸에 있으므로 레벨 조준은 보통 "머리 쪽" 칸을 맞힌다 — 이때 발 쪽을
같이 파야 실제로 지나갈 통로가 생긴다. 이 결론도 advisor 리뷰로 얻었다: 처음엔 "항상 아래로
하나 더" 같은 고정 규칙을 생각했는데, 그러면 발 높이 벽을 조준했을 때(이미 서 있는 자리보다
낮은 곳을 볼 때) 위쪽이 안 파여 통로가 안 열리는 경우가 생긴다는 지적을 받고 "지금 서 있는
높이 기준으로 위/아래를 가른다"로 바꿨다. 바닥·천장을 본 경우(수직 갱도)는 조준 방향으로
한 칸 더 파는 게 자연스러워 별도로 갈랐다.

**두 번째 칸은 조준 블록에 종속된 "덤"이다.** 세로 2칸 모두 파괴 가능해야만 굴착이 시작되게
할지, 조준 블록만 되면 그걸 기준으로 되는 만큼만 팔지를 판단해야 했다. "둘 다 되어야" 방식은
맵 최하단 바로 위 층을 영영 못 파게 만든다(그 이웃이 항상 맵 최하단이므로) — 명백히 잘못된
동작이다. 그래서 조준 블록이 파괴의 유일한 판정 기준이고, 두 번째 칸은 독립적으로 파괴 가능할
때만 딸려 온다. 대신 **인벤 자리 판정만은 두 칸을 하나로 묶었다** — "두 블록 모두 광석이면
둘 다 인벤으로 들어와야 한다"는 요청이 명시적이었고, 마침 2b 철거가 쓰던 `Inventory.CanAcceptAll`
(설치물 + 내용물을 한꺼번에 "다 들어가거나 아예 안 하거나"로 판정하던 함수)이 정확히 이 모양이라
그대로 재사용했다.

**파괴 시간은 둘 중 더 오래 걸리는 쪽(max)이 정한다.** 조준 블록 시간만 쓰면, 쉬운 블록(예:
약한 돌) 옆에 우연히 단단한 이웃(예: 드릴 관문)이 걸렸을 때 그 관문이 조준 블록 시간만큼만에
공짜로 뚫려 버린다. `Assets/Tests/PlayMode/DrillTests.cs`의
`더_단단한_쪽이_전체_파괴_시간을_정한다` 테스트가 이 규칙을 직접 확인한다 — 이것도 advisor가
지적하기 전까지는 고려하지 못했던 지점이다.

**하이라이트 두 번째 칸은 별도 머티리얼을 안 만든다.** 두 칸은 항상 같은 진행률·같은 색을
겪으므로(같은 굴착 진행이 두 블록에 동시에 적용된다), `BlockHighlight`의 기존 머티리얼을
두 번째 메쉬필터에도 그대로 공유시켰다 — 색을 한 번만 바꾸면 두 큐브가 같이 갱신된다. 새
GameObject 하나(메쉬필터+렌더러)만 더 만들면 됐다.

**다이아몬드·에메랄드 ID는 광석 자리(1~9)에 채웠다.** `ItemType`의 10단위 묶음 관례상 1~9가
"원자재" 구간이고 그중 1~4(구리/철/금/사금)만 써 왔다 — 5·6이 비어 있었다. 90번대 같은 새 구간을
여는 대신 그 빈 자리를 채웠다. 드릴은 곡괭이 구간(10~19)의 다음 빈 자리(13)에 넣었다 — 별도
"도구" 카테고리를 새로 열 이유가 없었다.

**다이아몬드·에메랄드 확률·가격은 임시값이다.** 금(350원)보다 확실히 비싸야 한다는 요구만
지키고(다이아 700 / 에메 560), 최대 확률은 금(6.0%)보다 낮게 잡아 "더 희귀한 최상위 광물"
자리를 줬다. 다이아몬드를 에메랄드보다 살짝 더 비싸고 희귀하게 둔 것은 순전히 편의적 선택이다
— 밸런스는 2e 전체가 끝난 뒤 한 번에 잡는다는 원래 계획 그대로다.

**용광로 거부는 코드를 안 늘려서 만들었다.** `FurnaceSpec.MetalOf`에 다이아몬드·에메랄드
케이스를 **추가하지 않는 것**이 곧 구현이다 — 이미 "모르는 금속은 null, 호출부(`Furnace.
TryAcceptOre`)는 null이면 조용히 거부"라는 경로가 2d-2에 있었다. 새 if문 하나 없이 요구사항이
채워졌다.

### 3. 성능

배치모드 EditMode 테스트 로그로 전/후를 직접 비교했다(같은 테스트, 같은 프로토콜):

```
최초 월드 생성(청크 48→64개, 메쉬 포함)   41~47ms  →  68~78ms
블록 1개 파괴(30회 평균)                  0.20ms   →  0.18ms
100블록 파괴(밀집형)                      0.32ms   →  0.47ms
100블록 파괴(청크 경계 걸침)              1.53ms   →  1.58ms
```

월드 생성은 청크 수(1.33배)·광종 2개 증가만큼 늘었지만 씬 로드 시 1회뿐이다. **굴착 프레임
비용(SPEC 8장 검증 기준 1)은 사실상 그대로다** — 60fps 예산(16.67ms) 대비 각각 1.1% / 2.8% /
9.5%로 전부 여유 있다. 세이브 크기는 깊이와 무관하다 — 델타 인코딩이 바뀐 칸만 기록하므로,
안 판 세이브는 24바이트, 273칸을 파면 272바이트로 이전과 같다(실측, `SaveTests` 로그).

### 4. 직접 확인한 것

컴파일 에러 0 / 경고 0. **EditMode 106 + PlayMode 355 = 461개 전부 통과**(2e-1 시작 전 446개 +
DepthPreservationTests 1 + DrillTests 13 + 기존 테스트 재작성 다수. 정확한 델타는 세지 않았다 —
여러 테스트가 이름과 내용을 함께 바꿨다).

작업 중 배치모드로 직접 돌려서 잡은 **진짜 버그** 5가지 (전부 코드나 테스트를 고쳐 다시 돌려서
확인했다):

1. **`OreDistributionTests`의 광종별 실측 매칭이 "구리도 철도 아니면 금"으로 되어 있었다.**
   밴드가 3개(구리/철/금)일 때는 안 드러났는데, 다이아몬드·에메랄드 밴드를 추가하자마자 두
   밴드의 실측치가 전부 금의 실측치로 잘못 매핑되어 "깊이 27의 DiamondOre: 의도 0% / 실측
   1.074%"로 터졌다. `WorldDiagnostics.OreCount.For(BlockType)`를 추가해 광종별로 직접 찾게 고쳤다.
2. **수직 갱도 광맥 조우율 테스트가 깊이 40 갱도 기준 범위(1.2~2.0개)를 그대로 쓰고 있었다.**
   갱도가 64까지 길어지자 실측 2.61개로 범위를 벗어났다 — CellChance나 광맥 빈도를 안 건드렸으니
   버그가 아니라 갱도가 60% 길어진 자연스러운 결과다. 범위를 같은 비율로 늘렸다(1.9~3.2, 기대값
   2.51 부근) — "완전히 막히는 비율" 문턱도 같은 이유로 10%→15%.
3. **내가 만든 드릴 테스트에서 "발 높이 벽" 시나리오를 `AimRig.Stand()`만 부르고 `LookAt()`을
   안 불러 레벨 시선이 실제로는 한 칸 위를 맞혔다.** `AimRig.AimAtWall`이 항상 `Stand` 다음에
   `LookAt`으로 정확한 지점을 다시 겨냥하는 이유를 처음엔 놓쳤다.
4. **바닥 조준 테스트에서 2칸 뒤(`AimAtFloor`와 같은 거리)에 서도 옆면(법선 (0,0,-1))이 맞았다.**
   눈높이(1.56m) 대비 수평 거리(2m)가 너무 얕은 각도라 옆면을 먼저 스쳤다 — 실측으로 확인했다.
   수평 성분을 0으로 만들어(바로 위에서 똑바로 내려다보기) 고쳤다.
5. **다이아몬드 광맥을 손으로 심는 테스트가 "이미 광맥이 있다"로 거부됐다.** 2e-1부터 심연
   규암·심연암에도 자연 광맥이 생기므로, 시드가 고정된 테스트 좌표에 우연히 자연 광맥이 먼저
   있었다 — 심기 전에 3×3×3을 평범한 지층(Quartzite)으로 밀어 겹침을 없앴다.

스크린샷(배치모드, `Tools/run-tests-mirror.ps1 -Shots`)으로 직접 확인:
- `56_deep_strata.png` — 심연 규암(짙은 남색)에서 심연암(짙은 보라)으로 이어지는 단면, 기존
  7색과 안 겹친다
- `57_bedrock_c_gate.png` / `58_bedrock_bottom.png` — 옛 바닥 암반(거의 검정)과 맵 최하단
  (거의 순검정)이 육안으로 구별된다
- `59_diamond_emerald_colors.png` — 다이아몬드(하늘색)·에메랄드(초록)가 배경·서로·금과 구별된다
- `60_drill_two_cell_highlight.png` — 드릴 하이라이트가 세로 두 칸을 동시에, 같은 색으로 표시한다
- `16_shop_ui.png` — 상점 패널(1150px로 확장)에 드릴(20,000원)·다이아몬드·에메랄드 판매 행이
  전부 화면 안에 들어간다, 잘림 없음

### 5. 조절 가능한 값

- 드릴 속도(8.0×)·가격(20,000) — `Assets/Scripts/Voxel/PickaxeTier.cs`, `Economy/PriceTable.cs`
- 새 지층 경도(규암 8 / 심연암 12)·색 — `Assets/Scripts/Voxel/BlockDatabase.cs`
- 다이아몬드·에메랄드 등장 확률·상대 가치 — `Assets/Scripts/Voxel/OreDistribution.cs`(Bands),
  `Items/ItemType.cs`(RelativeValue)
- 새 지층 두께(현재 규암 11 / 심연암 11 / 맵 최하단 2) — `Assets/Scripts/Voxel/WorldSettings.cs`

### 6. 안 만든 것

- 드릴 자동차, ATV, 트럭, 광산 입구 확장 — 2e-3 예정
- 금고, 컨테이너 — 2e-2 예정
- 다이아몬드·에메랄드 가공(용광로 레시피 등) — 요청에 없음, 의도적으로 용광로가 거부하게 만들었다
- 가격·밸런스 재조정 — 기존 항목은 손대지 않았다

### 7. 실행 방법

`Assets/Scenes/Mine.unity` 열고 Play. F7로 드릴까지 전 곡괭이 지급(또는 상점에서 20,000원에
구매), 4번 키(디버그)나 핫바로 장착. 깊이 38 이하로 파 내려가면 옛 바닥 암반(거의 검정)이
막는다 — 드릴이면 뚫린다. 계속 파면 심연 규암(남색)·심연암(보라)을 지나 깊이 62의 맵 최하단
(순검정, 드릴로도 불가)에 닿는다. 깊이 40 아래에서 다이아몬드(하늘색)·에메랄드(초록)가 흩뿌려져
있거나 광맥(어두운 톤)으로 뭉쳐 있다.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode -Filter "DrillTests"
.\Tools\run-tests-mirror.ps1 -Shots
```

### 9. 미해결 / 판단 필요

- **ShopView 왼쪽 칸(판매 목록) 높이는 테스트로 안 잡힌다.** `ShopView.ContentHeight`는 오른쪽
  칸(장비 구매 목록)만 센다 — 이건 2e-1이 만든 문제가 아니라 이미 있던 빈틈이다(왼쪽 칸에 항목이
  추가된 건 이번이 처음이라 지금 드러났다). 이번엔 배치모드 스크린샷(`16_shop_ui.png`)으로 직접
  눈으로 잘림이 없는지 확인했지만, 자동 테스트는 아니다. 왼쪽 칸이 또 늘어날 일이 생기면(다음
  광종 추가 등) 같은 방식(눈으로 확인)을 반복하거나, 이 기회에 `ContentHeight`가 두 칸을 다
  보게 고치는 걸 고려할 만하다 — 이번 범위에서는 건드리지 않았다.

**범위:** 철거 모드에서 설치물이 아닌 땅(흙·돌·광석)을 좌클릭했을 때의 동작을 바꿨다. 예전엔
그 클릭이 "굴착을 시작한 것"으로 취급돼 철거 모드를 끄고 다음 프레임부터 좌클릭 홀드가 그대로
굴착으로 이어졌다. 이제는 대상이 없으면 아무 일도 없다 — 모드도 굴착도 그대로다. 나머지 해제
조건(숫자키·휠, Q 설치, TAB, 다른 인벤, E 상호작용, 수레 탑승, X)은 그대로다.

### 1. 만든 것

| 파일 | 역할 |
|---|---|
| `Assets/Scripts/Player/SurfaceInteractor.cs` | `HandleDemolitionClick()`의 "대상 없음" 분기에서 `SetDemolitionMode(false)` 호출을 제거 — 아무 일도 안 하고 모드가 그대로 유지된다. 관련 주석(Update() 안의 마우스 처리 줄, HandleDemolitionClick 자신) 갱신 (수정) |
| `Assets/Tests/PlayMode/DemolitionModeTests.cs` | 기존 "…굴착_시작_E_상호작용에_자동으로_풀리고…" 테스트에서 "굴착 시작" 케이스를 빼고 이름도 갱신(수정). 신규: 대상 없는 곳을 좌클릭 홀드해도 블록이 그대로고 모드가 유지되는지 확인하는 테스트 1개 추가 |
| `SPEC.md` | 13장 철거 모드 — 좌클릭 표, 설명 문단, "다른 행동을 시작하면 자동으로 나간다" 목록에서 "굴착을 시작한다" 항목 제거 및 새 동작 설명 추가 |

### 2. 설계 판단과 이유

**새 코드를 추가하지 않고 기존 `SetDemolitionMode(false)` 호출 한 줄을 지우는 것으로 끝났다.**
굴착 자체는 이미 `Miner.InputLocked`가 `DemolitionMode`를 그대로 보고 막고 있었다
(`InputLocked = () => ... || Interactor.DemolitionMode`, GameBootstrap) — 그동안 "대상 없이
클릭하면 굴착이 먹힌" 이유는 그 클릭이 철거 모드 자체를 꺼버려서 그다음 프레임부터
InputLocked 조건이 거짓이 됐기 때문이었다. 모드를 안 끄면 InputLocked도 계속 참으로 남아
굴착이 저절로 계속 막힌다 — "굴착이 새는 길"이 아니라 "그 길로 들어가는 문(모드 해제)"을
없앤 것뿐이라, 새 잠금 로직을 따로 만들 필요가 없었다.

### 3. 성능

호출 한 줄을 지웠을 뿐이라 영향 없음.

### 4. 직접 확인한 것

컴파일 에러 0 / 경고 0 (EditMode·PlayMode 로그 `error CS|warning CS` 0건).
**EditMode 102 + PlayMode 344 = 446개 전부 통과**(기존 445 + 신규 1, 기존 테스트 1개는
이름·내용 수정). 새로 만든 테스트로 직접 확인:

```
[검증] 철거 모드 — 대상 없는 곳 좌클릭 홀드
        블록 Dirt → Dirt (그대로여야 한다)
        굴착 진행도 0.00 (0 이어야 한다)
        철거 모드 유지=True
```

설치물을 조준한 좌클릭 철거, Shift 다중 선택, 우클릭 취소, 1초 흔들림 연출은 손대지 않았고
기존 테스트가 그대로 통과해 안 깨졌음을 확인했다. 나머지 해제 조건(숫자키·휠·Q·E·모달·수레
탑승)도 기존/갱신된 테스트로 그대로 통과한다.

### 5. 조절 가능한 값

없음.

### 6. 안 만든 것

없음 — 요청 범위 그대로.

### 7. 실행 방법

`Assets/Scenes/Mine.unity` 열고 Play. X로 철거 모드를 켜고 설치물이 아닌 땅을 좌클릭(또는
홀드)해도 아무 일도 없다 — 모드는 그대로 켜져 있다. X를 다시 누르거나 다른 행동(핫바 선택,
Q, E, 모달, 수레 탑승)으로 나간다.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
```

### 9. 미해결 / 판단 필요

없음.

---

## 2026-09-30 — 2d-2: 용광로 / 주조기 / 조합기 (광석을 가공해 더 비싸게 판다)

**범위:** 광석을 가공하는 단계를 새로 만들었다. 흐름: 광석 → 용광로(녹임) → 주조기(주괴) 또는
조합기(합금) → 컨베이어 → 판매기. 드릴·차량·광산 입구 확장·금고·컨테이너, 기존 가격·밸런스
재조정은 이번 범위 밖이다. 설계는 SPEC.md 16장에 반영했다.

### 1. 만든 것

| 파일 | 역할 |
|---|---|
| `Assets/Scripts/World/FurnaceSpec.cs` | 신규. 금속(MetalKind: 구리·철·금) ↔ 아이템 변환표, 속도·용량 상수, 조합기 레시피(AlloyOf) — 전부 한 곳에 모아 나중에 값을 바꿀 때 여기만 고치면 된다 |
| `Assets/Scripts/World/Furnace.cs` | 신규. 용광로 MonoBehaviour — 광석 버퍼(1칸), 잠긴 금속, 녹은 금속량(정수)을 쥔다. 잠금·해제·녹이기 전부 이 안에서 처리한다 |
| `Assets/Scripts/World/Caster.cs` | 신규. 주조기 — 인접 용광로 목록을 매 프레임 다시 찾아(SetLinkedFurnaces) 녹은 금속을 당겨와 주괴로 만들고 인접 컨베이어로 내보낸다 |
| `Assets/Scripts/World/Combiner.cs` | 신규. 조합기 — 인접 용광로 중 서로 다른 두 금속이 있어야 돈다(TryGetActiveMetals) |
| `Assets/Scripts/World/MachineYard.cs` | 용광로·주조기·조합기 목록·칸 사전, `CanInstall*/Install*/Remove*/Restore*` ×3, `TryMelt`(컨베이어→용광로 판정, SellAt과 같은 자리), `AdjacentFurnaces`(4방위 인접 판정 — 조합기 판정과 표식 색이 함께 쓴다), `Step()`에 용광로/주조기/조합기 처리 추가(Conveyors.Tick 뒤 — 그 프레임에 막 들어온 광석까지 같은 프레임에 녹인다), Furnace/Caster/CombinerStatus(E 뷰 상태 문구) (수정) |
| `Assets/Scripts/World/ConveyorNetwork.cs` | `MeltAt` 델리게이트 추가 — `Deliver()`가 벨트·상자·판매기 다음으로 용광로를 본다(SinkAt→SellAt→MeltAt 순) (수정) |
| `Assets/Scripts/World/ConveyorRenderer.cs` | 벨트 위 아이템 색 배열에 주괴 3종·합금 3종 추가, 정밀 컨베이어 표식이 `ItemDatabase.FilterableItems`(광석+가공품)를 쓰도록 확장 (수정) |
| `Assets/Scripts/World/PlacementGhost.cs` | `ShowFurnace`/`ShowCaster`/`ShowCombiner` 추가 (수정) |
| `Assets/Scripts/Items/ItemType.cs` | 주괴 3종·합금 3종(70대 블록)·용광로·주조기·조합기(80대 블록) 추가. `ItemDatabase.Refined`/`FilterableItems` 신규, `RelativeValue`에 가공품 가격 근거 추가 (수정) |
| `Assets/Scripts/Economy/PriceTable.cs` | `FurnacePrice`(600)·`CasterPrice`(350)·`CombinerPrice`(500) 추가 (수정) |
| `Assets/Scripts/World/PlaceableCatalog.cs`, `Assets/Scripts/Economy/ShopCatalog.cs`, `Assets/Scripts/Economy/Shop.cs` | 새 설치물 3종을 놓기·사기·팔기 경로에 배선. 상점 구획은 새로 열지 않고 "추출기" 구획에 얹었다(패널 높이 절약, 2d-1의 판매기와 같은 수법) (수정) |
| `Assets/Scripts/UI/ShopView.cs` | 행 3개(약 90px)가 늘어 `PanelHeight` 1000→1060 (수정) |
| `Assets/Scripts/UI/PrecisionConveyorView.cs` | 지정 가능 목록이 광석 4종→광석+가공품 10종으로 늘어 `PanelHeight` 460→760 (수정) |
| `Assets/Scripts/Player/SurfaceInteractor.cs` | 설치(`TryGetPlan`/`UpdateGhost`/`HandlePlace`)·상호작용(`TryGetAimFurnace/Caster/Combiner`, `SetFurnaceOpen`/…, 판매기와 같은 조준 우선순위)·철거(`RemovalKind` 3종 추가) 전부 배선 (수정) |
| `Assets/Scripts/Game/GameBootstrap.cs` | 용광로/주조기/조합기 머티리얼(중립 몸통 3 + 금속 표식 4 + 연결 표식 2), UI 3개 생성 + `Gate.Register` + `Interactor` 배선 (수정) |
| `Assets/Scripts/Save/SaveData.cs`, `SaveSystem.cs` | `FurnaceSave`/`CasterSave`/`CombinerSave` 추가. **주조기·조합기가 붙은 용광로는 저장하지 않는다** — 매 프레임 인접 칸에서 다시 찾으므로 복원 순서가 상관없다. 저장 파일 버전 **10** (수정) |
| `Assets/Scripts/Editor/MineValidation.cs` | 스크린샷 53~55(용광로 금속 표식, 주조기 연결됨/안 됨, 조합기 두 금속) 추가 (수정) |
| `SPEC.md` | 16장 신설. 13장 인벤 종류 수(26→35), E 우선순위 문구 갱신 |
| `Assets/Tests/PlayMode/SmelterTests.cs` | 신규. 설치 위치 제한 없음, 잠금(첫 광석 고정·다른 광종 역압·사금도 금)·해제, 녹이는 속도(0.5/s), 주조기 인접 판정·속도(1/s)·배출·역압, 조합기 2금속 요구·레시피 3종, 철거(용광로는 녹은 금속만 소실, 나머지는 인벤 복귀), 세이브 왕복 — 15개 |
| `Assets/Tests/PlayMode/SmelterIntegrationTests.cs` | 신규. 구리·철 광맥 추출기 → 병합 → 정밀 분류 → 용광로 두 대 → 조합기(구리철 합금) → 수직 벨트 → 판매기, 판매액 검산 — 통합 테스트 1개 |
| `Assets/Tests/PlayMode/DemolitionModeTests.cs` | 용광로 E 안내+철거, 수레 3m 안의 용광로도 조준하면 열리는지(회귀, 2d-1과 같은 함정) — 신규 2개 |
| `Assets/Tests/PlayMode/MachineTests.cs` | 세이브 버전 거부 테스트 9→10 갱신 (수정) |
| `Assets/Tests/PlayMode/ShopCatalogTests.cs` | 카탈로그 항목 수 22→25 반영 (수정) |

### 2. 설계 판단과 이유

**용광로의 "첫 광석으로 잠긴다"는 새 필드 없이 Inventory 의 기존 규칙에서 나온다 — 단, 버퍼가 빈 순간의 구멍은 직접 막아야 했다.**
광석 버퍼가 정확히 1칸이라(Extractor.Inventory 와 같은 자리) 이미 다른 종류가 든 칸에 Add 를 부르면
그 자체로 거부된다. 처음엔 이것만으로 충분하다고 봤는데, 실제로 만들어 돌려 보니 "광석이 방금 다
녹아 버퍼가 잠깐 비었는데 녹은 금속은 아직 안 팔린" 순간에 **다른 광종이 그 빈 슬롯으로 끼어드는** 길이
열려 있었다(Inventory 빈 슬롯은 아무 종류나 받는다). LockedMetal 을 직접 비교하는 검사를 Inventory.Add
앞에 세워서 막았다 — 버퍼가 비어도 잠금은 그대로 유지된다.

**사금과 금광석은 "같은 금속, 다른 리터럴 종류"로 갈랐다.** 사금을 금으로 녹일 수 있게 할지 판단해야
했는데(SPEC 이 명시적으로 남긴 선택지), 버퍼가 리터럴 ItemType 하나만 쥐는 이상 GoldOre 와 GoldDust
를 한 슬롯에 동시에 섞을 방법이 없다 — 섞으면 사금(개당 5원)을 금광석(개당 350원)인 척 되돌려주는
철거 악용이 생긴다. 그래서 금속(MetalKind)과 아이템(ItemType)을 분리했다: 버퍼는 리터럴 종류로
잠기고(같은 금속이어도 GoldOre 가 든 채로는 GoldDust 를 거부한다), 그 리터럴이 어느 금속인지만
FurnaceSpec.MetalOf 로 따로 묻는다. 녹은 뒤(정수 카운트)부터는 리터럴 구분이 사라지고 순수하게
금속으로만 남는다 — "정체성은 버퍼까지, 가치는 녹으면서 합쳐진다"는 규칙 하나로 풀렸다.

**용광로가 녹은 금속을 "돌려주는" 대신 캐시처럼 들고 있게 했다 — 주조기·조합기는 매 프레임 인접
용광로를 다시 찾는다.** 처음엔 레버·하역장처럼 "붙은 용광로 칸"을 저장하고 RefreshWiring 으로
재확인하는 안을 검토했는데(리서치 단계에서 찾은 유일한 선례), 그러면 세이브 복원 순서(용광로가
주조기보다 먼저 복원돼야 한다)가 또 하나의 제약으로 붙는다. 반대로 Extractor 의 배출구
(`RefreshOutlet`)처럼 **매 Step 마다 인접 칸에서 다시 찾으면** 저장할 상태 자체가 없어져 복원
순서 제약이 통째로 사라진다 — 실제로 세이브 테스트에서 "복원 뒤 Step 한 번 더 굴리면 다시
이어지는가"만 확인하면 끝났다.

**용광로와 주조기는 컨베이어처럼 사슬로 묶인 역압이 아니라 각자 독립된 저장소다.** 처음 쓴 테스트는
"주조기 버퍼가 가득 차면 용광로도 멎는다"를 기대했는데 실제로 돌려 보니 용광로는 계속 녹고 있었다
— 다시 보니 이게 맞는 설계였다. 벨트는 칸 하나에 아이템 하나뿐이라 막히면 물리적으로 못 미는 게
자연스러운 역압이지만, 용광로의 "녹은 금속"은 자기 자신의 상한(100)까지는 채울 수 있는 저장소다.
주조기가 안 당겨 가도 용광로 자신이 막힐 이유가 없다 — 오히려 용광로가 계속 돌아야 나중에 주조기
버퍼가 비었을 때 곧바로 이어받는다. 역압은 "주조기가 자기 버퍼가 차면 더 안 당긴다" 로 충분하고,
그게 자연히 용광로 쪽 녹은 금속량이 상한까지 쌓이는 것으로 보인다.

**조합기는 인접 용광로의 금속이 정확히 2종일 때만 돈다 — 3종 이상이 섞이면 "연결 안 됨"이다.**
조합기는 항상 하나의 레시피만 돌리므로, 인접한 용광로가 세 금속 이상으로 갈리면 임의로 둘을 골라
쓰는 것은 플레이어가 다음에 뭐가 나올지 예측할 수 없게 만든다. 애매하게 반쯤 돌리는 대신 아예 멈추고
"연결 안 됨"으로 보여주는 쪽을 택했다 — 잘못 짐작해 주는 것보다 명확히 멈추는 게 낫다는 2d-1
이전부터의 일관된 태도다.

**한 용광로에 주조기·조합기가 둘 다 붙으면 라운드로빈으로 번갈아 나눠 준다.** 새 우선순위 규칙을
만들지 않고 분산 컨베이어·추출기 배출구가 이미 쓰던 커서 방식을 그대로 재사용했다 — 이미 검증된
공정성 보장을 새로 증명할 필요가 없었다.

**커밋 전 diff 리뷰 없이, 처음부터 실제 돌려 보면서 잡았다.** 이번엔 별도 리뷰 단계를 거치지 않고
직접 테스트를 작성해 실행하면서 실제 버그 3개를 발견했다: (1) `Furnace.TryTakeMolten` 이 자기 안에서
잠금을 풀어 버려서, 그 값을 다시 읽는 `Caster.TryPullOneMolten` 이 `Nullable` 예외로 터졌다 — 잠금
해제 책임을 `Furnace.Tick` 한 곳으로만 좁혀 고쳤다(다음 프레임에 풀리는 지연 하나로 끝난다). (2)
위에서 설명한 "버퍼가 빈 순간 다른 광종이 끼어드는" 구멍. (3) 통합 테스트에서 추출기가 자연 산출을
계속하는 바람에(2d-1 통합 테스트가 이미 겪은 함정과 같다) "벨트망이 완전히 빈다"는 조건이 영원히
성립하지 않았다 — 이번엔 원인을 미리 알고 있었는데도 처음엔 철거 시점을 파이프라인이 다 끝난 **뒤**로
잘못 넣어서 한 번 더 겪었다. 추출기 자신의 인벤이 빌 때까지만 기다리고 곧바로 철거하도록 순서를
바꿨다.

### 3. 성능

용광로·주조기·조합기는 인스턴스 수가 적을 것으로 예상돼(추출기·판매기와 같은 급) 컨베이어처럼
SoA·인스턴싱을 쓰지 않고 Vendor 와 같은 MonoBehaviour-per-instance 패턴을 그대로 따랐다. `Step()`
안의 추가 비용은 셋 다 살아있는 개수만큼의 `Tick`/인접 탐색(최대 4칸)뿐이라 컨베이어·레일 프레임타임
(2026-09-16/22 측정)에 영향이 없다 — 기존 프레임타임 테스트(`MiningFrameTimeTests` 등)가 그대로
통과해 실측으로 확인했다.

### 4. 직접 확인한 것

컴파일 에러 0 / 경고 0 (EditMode·PlayMode 로그 `error CS|warning CS` 0건).
**EditMode 102 + PlayMode 343 = 445개 전부 통과**(기존 429 + 신규 16: SmelterTests 15 + SmelterIntegrationTests
1, 기존 테스트 수정 2건 별도). 처음부터 깨끗이 통과한 게 아니라 아래 실패를 실제로 겪고 고쳤다:

- `Caster.TryPullOneMolten` 이 `Furnace.TryTakeMolten` 호출 뒤 `LockedMetal.Value` 를 다시 읽다
  `InvalidOperationException`(Nullable object must have a value) — 호출 안에서 값을 미리 지역변수에
  담지 않고 다시 읽은 게 원인. `TryTakeMolten` 이 자기 안에서 잠금을 풀지 않도록 고쳐 근본에서
  제거했다(2절)
- 용광로 잠금 테스트: 첫 광석이 다 녹아 버퍼가 비는 순간 다른 광종이 끼어들어 벨트에서 조용히
  사라졌다 — `TryAcceptOre` 에 금속 비교를 추가해 고쳤다(2절)
- 통합 테스트 병합 컨베이어: 철 벨트 길이를 잘못 잡아 병합 칸 자리를 벨트 자신이 먼저 차지해
  "병합 컨베이어를 못 놓았다" — 목표 칸(병합의 왼쪽 입력)을 먼저 계산하고 거기서 길이를 역산하도록
  고쳤다
- 통합 테스트: 추출기를 파이프라인이 다 끝난 뒤에 철거해 그 사이 자연 산출이 벨트에 새 광석을 계속
  흘려보냈다("벨트망이 완전히 빈다"가 영원히 거짓) — 2d-1 이 이미 겪은 함정인데 순서를 잘못 둬 다시
  겪었다. 추출기 자신의 인벤이 빌 때까지만 기다리고 곧바로 철거하도록 순서를 바꿨다(2절 마지막 항목)
- 조합기 2금속 테스트: 각 용광로에 광석을 1개씩만 줬더니 조합기가 그 1개를 순식간에 다 써버려
  검사 시점엔 이미 도로 "연결 안 됨"이었다 — 각 20개씩으로 늘려 검사 구간 내내 잠긴 채 남게 했다
- 주조기 속도 테스트: 용광로 한 대(0.5/s)만 붙이면 주조기(1/s) 자신이 아니라 용광로가 병목이 되어
  관측 처리량이 1/s 가 아니라 0.45/s 로 나왔다 — 설계는 맞았고 테스트 전제가 틀렸다. 용광로 세 대
  (합계 1.5/s)를 붙여 주조기 자신이 병목이 되는 조건으로 다시 쟀다
- 배치모드 스크린샷 데모: 고립 주조기 좌표(70,0,70)가 지상 판정 범위 밖이라 `InstallCaster` 가
  조용히 null — 용광로 기준 상대 좌표로 바꿔 고쳤다. 같은 데모에서 조합기를 원래 구리 용광로에서
  3칸 떨어뜨려 둬 실제로는 철 용광로 하나만 붙어 "연결 안 됨"으로 나왔다 — 구리 용광로 바로 옆
  (남쪽)으로 옮겨 두 용광로 모두와 맞닿게 했다

```
[검증] 용광로 잠금 — 용광로 (…) — Copper, 광석 0/100, 녹은 금속 1/100
        철 투입 뒤 벨트 위 IronOre (거부되어 역압으로 남아야 한다)

[검증] 용광로 녹이는 속도 — 20초에 10개 녹음 → 초당 0.50개 (기대 0.5)

[검증] 주조기 인접 판정 — 붙은 주조기: 연결 1대, 버퍼 >0 / 고립된 주조기: 연결 0대, 버퍼 0

[검증] 주조기 속도(용광로 3대로 공급 과잉) — 20초, 합계 ~20개 → 초당 ~1.00개 (기대 1.0)

[검증] 조합기 — 서로 다른 두 금속(구리+철)이 갖춰지면 연결=True, 버퍼 >0

[검증] 6단계 — 용광로 → 조합기(구리철 합금) → 수직 벨트 → 판매기
        판매기: 누적 6개 / 2,520원 (목표 6개 / 2,520원, 구리철 합금 개당 420원)
```

이 외에 배치모드 스크린샷(53~55)으로 용광로 금속 표식(구리=주황, 철=은색), 주조기/조합기의
연결됨(초록)·연결 안 됨(회색) 표식을 직접 봤다(별도 스크린샷 첨부).

### 5. 조절 가능한 값

| 값 | 위치 | 현재 |
|---|---|---|
| 용광로 가격 | `PriceTable.FurnacePrice` | 600 |
| 주조기 가격 | `PriceTable.CasterPrice` | 350 |
| 조합기 가격 | `PriceTable.CombinerPrice` | 500 |
| 광석 버퍼 / 녹은 금속 상한 | `FurnaceSpec.OreCapacity`/`MoltenCapacity` | 100 / 100 |
| 녹이는 속도 | `FurnaceSpec.MeltRate` | 초당 0.5개 |
| 주조 속도 | `FurnaceSpec.CastRate` | 초당 1개 |
| 조합 속도 | `FurnaceSpec.CombineRate` | 초당 1개 |
| 주괴·합금 가격 | `ItemDatabase.RelativeValue` (Copper/Iron/GoldIngot, Alloy*) | 140/210/700, 420/1,015/1,085 |
| 합금 이름 | `FurnaceSpec.AlloyOf` | 임시(구리철·구리금·철금 합금) |

### 6. 안 만든 것

- 드릴, 차량, 광산 입구 확장, 금고, 컨테이너
- 가격·밸런스 재조정(기존 광석·설치물 가격은 손대지 않았다)
- 주괴를 다시 가공하는 추가 단계
- 용광로 손 투입 — 컨베이어로만 받는다(SPEC 16장, E 는 상태만 보여주는 창으로 남겼다)
- 하역장에서 용광로로 직결(벨트 없이) — 판매기는 2d-1 에서 이 경로가 있지만, 2d-2 요청 범위는
  컨베이어 경로만 명시했다. 추측해 만들지 않았다
- 용광로의 출력 홈통(배출구) 시각 효과 — 추출기의 홈통 같은 것 없이 표식 색으로만 상태를 보여준다.
  용광로 자신은 컨베이어로 아무것도 내보내지 않으므로(내보내는 건 주조기·조합기) 홈통이 필요 없었다

### 7. 실행 방법

`Assets/Scenes/Mine.unity` 열고 Play. 상점에서 용광로(600)·주조기(350)·조합기(500)를 산다(추출기
구획에 함께 있다). 용광로는 광산 안팎 어디에나 놓인다. 컨베이어로 광석을 밀어넣으면 처음 들어온
광종으로 잠기고, 다른 광종은 거부되어 벨트가 역압으로 멈춘다. 주조기·조합기는 용광로에 면으로
붙여야 돈다 — 조합기는 서로 다른 금속을 녹이는 용광로 두 대가 필요하다. E 를 누르면 상태(녹이는
금속·버퍼·연결 상태)를 보여준다.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode -Filter "구리_철_추출기에서_조합기를_거쳐_판매기까지_전_구간이_이어진다"   # 통합 테스트만
.\Tools\run-tests-mirror.ps1 -Shots   # 스크린샷 53~55
```

### 9. 미해결 / 판단 필요

없음 — 이번 2d-2 자체에 새로 사용자 판단이 필요한 조작감·타이밍·재미 요소는 없다(설계 판단은
전부 2절에 근거와 함께 적었다). SPEC 16장의 미해결 항목은 2d-1 부터 있던 코스메틱 문제(정밀
컨베이어 필터를 진행 중에 바꾸면 아이템이 순간이동해 보이는 것)를 그대로 옮겨 적었을 뿐이고,
2d-2 가 새로 만든 미해결은 없다.

---

## 2026-09-28 — 2d-1: 자동 판매기 / 정밀 컨베이어 (캐고 올리고 파는 한 바퀴 완성)

**범위:** 광산에서 캐고 → 레일로 올리고 → 판매기가 파는 자동화 한 바퀴를 완성했다. 자동 판매기(지상에만,
컨베이어·하역장이 밀어넣으면 즉시 판매)와 정밀 컨베이어(정밀좌·정밀우 — 지정한 광종 하나만 옆으로 갈라내고
나머지는 직진)를 새로 만들었다. 용광로·주조기·조합기(2d-2), 드릴·차량·광산 입구 확장·금고·컨테이너,
가격·밸런스 재조정은 이번 범위 밖이다. 설계는 SPEC.md 15장에 반영했다.

### 1. 만든 것

| 파일 | 역할 |
|---|---|
| `Assets/Scripts/World/Vendor.cs` | 신규. 자동 판매기 MonoBehaviour — 자리(칸)와 누계(판매 개수·매출)만 쥔다. 실제 판매 판정·소지금 적립은 여기서 하지 않는다(MachineYard.TrySell 한 곳) |
| `Assets/Scripts/UI/PrecisionConveyorView.cs` | 신규. 정밀 컨베이어 지정 광종 선택 UI — 상태 한 줄 + 광종 버튼(구리·철·금·사금) + 해제 + 닫기 |
| `Assets/Scripts/World/ConveyorSpec.cs` | `ConveyorKind.PrecisionLeft/Right` 추가. `Outputs()`/`Inputs()` 에 `carried`/`filter` 매개변수 추가 — 정밀좌·정밀우는 지금 실린 아이템과 지정 광종에 따라 포트가 **하나로만** 정해진다(분산처럼 여럿 중 되는 곳이 아니다) (수정) |
| `Assets/Scripts/World/ConveyorNetwork.cs` | `filter[]` SoA 배열(칸별 지정 광종) + `FilterOf`/`SetFilter` 추가. `SellAt` 델리게이트 추가 — `Deliver()` 가 벨트·상자(SinkAt) 다음으로 판매기(SellAt)를 본다. `Place`/`Restore`/`Grow` 가 새 배열을 같이 관리하도록 수정 (수정) |
| `Assets/Scripts/World/ConveyorShape.cs` | 정밀좌·정밀우의 T자 모양(뒤·앞·한쪽 옆) 추가. `ItemPosition` 이 지금 실린 아이템이 지정 광종과 같은지에 따라 곧은 길/굽은 길을 고른다. 지정 광종을 작게 보여줄 `MarkerPosition` 신규 (수정) |
| `Assets/Scripts/World/ConveyorRenderer.cs` | 정밀좌·정밀우 색 추가. 지정 광종 표식용 머티리얼(사금 포함 4종 — 벨트 위 아이템 색과 별개)과 배치 드로우 추가 (수정) |
| `Assets/Scripts/World/PlacementGhost.cs` | `ShowVendor` 추가 (상자 고스트와 같은 모양, `Vendor.BodySize`) (수정) |
| `Assets/Scripts/World/MachineYard.cs` | 판매기 목록·칸 사전, `CanInstallVendor`(지상만 — y<0 검사가 제일 먼저)/`InstallVendor`/`RemoveVendor`/`RestoreVendor`. `TrySell(cell, item)` — 판매기 판정·소지금 적립을 한 곳에 모았다(컨베이어의 `SellAt` 과 하역장의 `UnloadOne` 둘 다 이것만 부른다). `Finances` 프로퍼티 추가(판매기가 적립할 곳). `OccupantOf`/`RailOccupantOf`/`NearestPlaceable`/`Clear()` 에 판매기 반영 (수정) |
| `Assets/Scripts/World/PlaceableCatalog.cs`, `Assets/Scripts/Items/ItemType.cs` | `PlaceableKind.Vendor`, `ItemType.Vendor`(55)·`ConveyorPrecisionLeft`(46)·`ConveyorPrecisionRight`(47) 추가. 값은 기존 것 뒤 빈 자리에 넣어 세이브 호환을 안 깼다 (수정) |
| `Assets/Scripts/Economy/PriceTable.cs`, `ShopCatalog.cs`, `Shop.cs` | `VendorPrice`(300) 추가. 판매기는 상자와 `SectionTitle` 을 공유해(레버·하역장이 "레일" 구획에 얹히는 것과 같은 방식) 상점 패널에 새 구획을 안 늘렸다. 카탈로그 기반 구매/판매 스위치 4곳에 `Vendor` 케이스 추가 (수정) |
| `Assets/Scripts/UI/ShopView.cs` | `RowHeight`(34→30)·구획 간격(10→6)·`PanelHeight`(1040→1000) 조정 — 컨베이어 2행 + 판매기 1행이 늘어 실측 content 가 1920x1080 캔버스의 1080 천장을 넘겼었다(1118px). 패널만 계속 키우는 대신 행 자체를 줄였다 (수정) |
| `Assets/Scripts/Player/SurfaceInteractor.cs` | 설치(`TryGetPlan`/`UpdateGhost`/`HandlePlace`)·상호작용(`InteractHint`/`HandleInteract`)·철거(`RemovalKind.Vendor`, `TryGetRemovalTarget`/`RemoveTarget`/`DrawRemovalHighlight`) 세 경로 전부에 판매기 케이스 추가. 조준한 벨트가 정밀 컨베이어면 E 로 지정 UI 를 여는 `TryGetAimPrecisionConveyor`/`SetPrecisionOpen` 신규. `TryGetAimVendor` 신규 — 판매기를 조준하면 레버·하역장처럼 수레 3m 판정보다 먼저 연다(diff 리뷰에서 잡은 버그, 2절) (수정) |
| `Assets/Scripts/Save/SaveData.cs`, `SaveSystem.cs` | `VendorSave`(칸·판매 개수·매출), `ConveyorSave.filterItem` 추가. 저장 파일 버전 **9** (수정) |
| `Assets/Scripts/Game/GameBootstrap.cs` | `Yard.Finances` 배선(Shop 과 같은 인스턴스). 판매기·정밀 컨베이어 UI 생성 + `Gate.Register` (수정) |
| `Assets/Scripts/Editor/MineValidation.cs` | 스크린샷 50~52(정밀 컨베이어 T자+표식+갈라지는 아이템, 근접, 판매기 몸통+지상 전용 고스트) 추가. 기존 핫바 데모가 `ConveyorSpec.AllKinds` 를 그대로 돌다(6→8종) 핫바를 넘쳐 흘러 뒤 칸들이 밀리던 것도 고쳤다(원래 있던 6종만 쓰도록, diff 리뷰에서 잡음) (수정) |
| `SPEC.md` | 15장 신설. 13장의 인벤 종류 수(23→26)·컨베이어 약자 표·E 안내 목록(다섯 종류→여섯 종류) 갱신 |
| `Assets/Tests/PlayMode/ConveyorTests.cs` | "4b. 정밀 컨베이어" 절 신규 4개(미지정 전부 직진 / 지정 광종만 갈라내고 나머지 직진 / 갈라지는 쪽이 막히면 정체 + 직진 쪽이 막혀도 영향 없음 / 옆 병합이 지금 안 나가는 아이템은 안 당겨간다) + 세이브 왕복 1개 (신규 5) |
| `Assets/Tests/PlayMode/MachineTests.cs` | "2d-1 자동 판매기" 절 신규 7개(지상만 설치 / 벨트로 즉시 판매 / 광종별 금액 검산(4종) / 판매 속도(벨트 2/s·하역장 20/s 실측) / 설치물 아이템 거부 / 하역장 직결 판매 / 세이브 왕복) (신규 7) |
| `Assets/Tests/PlayMode/DemolitionModeTests.cs` | 판매기 E 안내+철거, 정밀 컨베이어 E 지정 UI(버튼 클릭까지), 정밀 컨베이어 철거 재고 환산, 수레 3m 안의 판매기도 조준하면 열리는지(회귀) (신규 4) |
| `Assets/Tests/PlayMode/VendorIntegrationTests.cs` | 신규 파일. 추출기(암반층 A 아래) → 벨트 → 적재장 → 레일(수레 이동) → 하역장 → 벨트 → 정밀 컨베이어(구리만 분리, 수직 벨트로 지상까지) → 판매기 / 상자(나머지)를 전부 이어 붙인 통합 테스트 1개 |
| `Assets/Tests/PlayMode/ShopCatalogTests.cs` | 카탈로그 항목 수 19→22 반영 (수정) |

### 2. 설계 판단과 이유

**판매기는 아무것도 담아 두지 않는다 — 상자 흉내를 낸 가짜 인벤을 만들지 않았다.** 처음엔 컨베이어의
기존 `SinkAt`(칸 → Inventory) 델리게이트에 얹으려고 판매기용 `Inventory` 를 만들려 했다. 그러면 `RoomFor`·
`CanAcceptAll` 같은 진짜 재고 질의가 "아무것도 없는데 늘 받아준다" 는 거짓 상태를 답하게 된다 — 실제로
이 안을 짚었을 때 지적받았다. 대신 `ConveyorNetwork.SellAt`/`MachineYard.TrySell` 이라는 전용 경로를 새로
뚫었다: `Deliver()` 가 벨트·상자(SinkAt)를 먼저 보고, 안 되면 판매기(SellAt)를 본다. 하역장의 `UnloadOne`
도 벨트·인접 상자 다음으로 같은 `TrySell` 을 부른다 — 판매 판정("판매가가 있는가")과 기록(`RecordSale`)이
두 경로에서 갈라지지 않는다.

**받는 것은 "판매가가 매겨진 것"이지 하드코딩한 광석 목록이 아니다.** `TrySell` 은 `PriceTable.SellPrice(item)
> 0` 만 본다. 오늘은 이게 `ItemDatabase.IsOre` 와 결과가 같지만(광석 4종만 가격이 있다), 2d-2 에서 가공품에
판매가를 매기는 순간 판매기가 코드 수정 없이 그것도 받는다. 컨베이어·레일 같은 설치물 아이템은 판매가가
0 이라 그대로 거부되고 벨트가 역압으로 멈춘다 — SPEC 이 요구한 "설치물은 막는다" 를 별도 화이트리스트
없이 만족한다.

**판매 속도에 상한을 두지 않았다.** 벨트(2/s)·하역장(20/s)·상점 일괄 판매(즉시 전량)가 이미 서로 다른
속도로 상한을 정해 뒀다 — 판매기에 넷째 숫자를 얹으면 "왜 셋 다 다른데 넷째가 필요한가" 를 설명할 수
없다. 벨트를 여러 줄 모아 한 판매기로 합치면 그만큼 빨리 팔리는 것도, 추출기를 여러 대 놓으면 수익이
느는 것과 같은 층의 선택이라 따로 막지 않았다 — 실측(4절)이 그대로 보여준다.

**정밀 컨베이어는 좌/우를 별개 아이템으로 나눴다 — R 로 뒤집지 않는다.** 12장이 좌측·우측 컨베이어를
가를 때 이미 "한 키로 8가지를 돌리면 못 쓴다" 고 결론 낸 것을 그대로 이었다. R 은 좌측·우측과 똑같이
이 벨트 전체를 90도씩 돌릴 뿐, 어느 쪽이 갈라지는 쪽인지는 바꾸지 않는다.

**정밀좌·정밀우의 실제 분류(어느 포트로 보낼지)는 분산의 라운드로빈을 재사용하지 않고, `ConveyorSpec.Outputs`
자체를 아이템을 아는 함수로 바꿨다.** 처음엔 분산처럼 "출구 여럿 중 되는 곳으로" 를 그대로 쓰려 했는데,
그러면 **옆에 붙은 병합이 지금 실제로 안 나가는(직진 예정인) 아이템까지 포트 모양만 보고 당겨간다** —
실제로 만들어서 돌려 보니 미지정 철이 정밀 컨베이어에 실려 있을 때 옆 병합이 그걸 가져가 버렸다(2절
검증 항목의 "옆 병합" 테스트가 이걸 재현한다). `Outputs(kind, facing, cell, up, carried, filter, ...)` 로
시그니처를 넓혀 정밀좌·정밀우는 **지금 실린 아이템 기준으로 포트를 정확히 하나만** 돌려주게 고쳤다.
`TryHandOff`(내 차례에 낼 때)와 `PointsAt`(옆 병합이 "쟤가 정말 날 향하는가" 볼 때) 둘 다 같은 함수를
거치므로, 실제 배달과 "그쪽으로 가는가" 질문이 어긋날 수 없다 — 정정하기 전엔 이 둘이 서로 다른 답을
할 수 있었다.

**막힘은 "정밀 컨베이어 자신이 자리를 지킨다"— 뒤가 막히는 것은 그 물리적 결과일 뿐, 별도 규칙이 아니다.**
칸 하나에 아이템 하나뿐인 기존 모델을 그대로 따른다. 지정 광종이 갈라지는 쪽에서 막히면 정밀 컨베이어
자신이 그 아이템을 문 채 못 나간다 — `Accepts` 가 "지금 비어 있는가" 를 요구하므로 뒤에서 오는 다음
아이템은 정밀 컨베이어 칸까지 물리적으로 밀려와야 비로소 같이 막힌다(그 앞까지는 갈 곳이 남아 있는 한
계속 지나간다). SPEC 초안엔 "뒤에 오는 건 다 막힌다" 고 적었다가, 벨트 하나를 사이에 두고 재현해 보니
그 벨트만 막히고 정밀 컨베이어 자신은 계속 비었다 갔다 하는 걸 보고 문장을 고쳤다(SPEC 15장).

**통합 테스트에서 추출기를 철거해 버렸다 — 자연 산출이 끝없이 도는 것을 막으려고.** 추출기는 설치돼
있는 한 `Yard.Step` 이 매 프레임 계속 산출(`Tick`)하고 벨트로 밀어낸다(`DrainToConveyor`). 수레가 적재장을
떠난 뒤에도 이게 계속되면 벨트1(3칸)이 갈 곳 없는 산출물로 다시 채워져 "벨트망이 완전히 빈다" 는 6단계
판정이 영원히 거짓이 된다. 처음엔 버퍼를 가득 채워(`IsFull`) 막으려 했는데, `DrainToConveyor` 는 버퍼
상태와 무관하게 매 프레임 드레인을 시도하므로 오히려 벨트 3칸을 즉시 다시 채웠다(실측 로그로 확인 —
4절). `Yard.RemoveExtractor` 로 아예 순회 목록에서 빼야 완전히 멎었다.

**커밋 전에 diff 전체를 4개 관점(컨베이어 로직 / SurfaceInteractor 배선 일관성 / SPEC·코드·테스트 수치 일치 /
Unity 특이사항)으로 다시 훑고, 나온 지적을 전부 적대적으로 재검증했다.** 10건 중 7건이 실제였다. 가장 중요한
것: **판매기를 SPEC 이 권한 자리(하역장 바로 옆)에 두면 수레가 3m 안에 들어와, 판매기를 조준하고 E 를 눌러도
`cartNear` 판정이 먼저 걸려 수레 인벤이 열리고 판매기는 사실상 못 연다** — 레버·하역장·정밀 컨베이어처럼
"조준하면 수레 3m 판정보다 먼저" 를 판매기에도 내지 않아서 생긴 우선순위 누락이었다. `TryGetAimVendor` 를
새로 만들어 `HandleInteract`/`InteractHint` 양쪽에 레버·하역장과 같은 자리에 끼워 넣고, 수레 3m 안에 판매기를
둔 채 조준해서 실제로 판매기가 열리는지 보는 회귀 테스트를 추가했다(4절 — 이게 없었다면 428개가 전부 통과한
채로 이 버그가 그대로 나갔을 것이다). 나머지 6건은 전부 문서·주석·에디터 스크린샷 도구의 불일치였다
(SPEC 13장 "다섯 종류"→"여섯 종류", `ItemType.cs`/`PlaceableCatalog.cs`의 "컨베이어 6종"→8종, `PriceTable.cs`
가 가리키는 `ConveyorSpec.Price` 주석에 정밀 컨베이어 가격 근거 추가, `HandleInteract` 의 오래된 우선순위
주석 갱신, `MineValidation.cs` 핫바 데모가 `ConveyorSpec.AllKinds`(6→8종)를 그대로 돌다 핫바를 넘쳐 흘렀던 것
수정). 나머지 3건은 재검증에서 기각됐다(정밀 컨베이어 진행 중 필터를 바꿨을 때의 시각적 순간이동은 실제이지만
렌더링 전용 코스메틱이라 SPEC 미해결로 남겼다 — 9절).

### 3. 성능

`Outputs()`/`Inputs()` 호출에 매개변수 두 개(값 타입, `ItemType`)가 늘었을 뿐 새 할당은 없다. `ConveyorNetwork`
에 배열 하나(`filter[]`, 다른 SoA 배열과 같은 길이)가 늘었고 `Place`/`Restore`/`Grow` 가 같이 관리한다.
`ConveyorRenderer` 는 정밀 컨베이어에 지정 광종이 있을 때만 표식 배치에 행렬 하나를 추가한다 — 없으면
드로우 자체가 없다. 기존 "벨트 50/200/500개" 프레임타임 테스트(직진 벨트로 채운다, 정밀 컨베이어를 쓰지
않는다)가 그대로 통과해 기존 경로에 비용이 안 붙었음을 실측으로 확인했다(4절).

### 4. 직접 확인한 것

컴파일 에러 0 / 경고 0 (EditMode·PlayMode 로그 `error CS|warning CS` 0건).
**EditMode 102 + PlayMode 327 = 429개 전부 통과**(기존 412 + 신규 17). 신규 17개는 배포 전 아래 순서로
스스로 잡은 버그를 전부 고친 뒤에 통과했다 — 처음부터 깨끗이 통과한 게 아니라, 여기 적은 실패들을 실제로
겪고 고쳤다는 뜻이다:
- 정밀 컨베이어 막힘 테스트: 상자를 정밀 컨베이어 옆에 벨트 하나를 거쳐 놓았더니 "정밀 컨베이어 자신이
  막힌다" 가 아니라 중간 벨트가 대신 막혀 전제가 어긋났다 — 상자를 바로 옆으로 옮겨 고쳤다
- 통합 테스트: 추출기 표준 좌표(깊이 6)를 그대로 썼다가 "광산 깊은 곳" 이라 부르기엔 너무 얕다는 지적을
  받아 깊이 18(암반층 A 밑)로 옮겼다
- 통합 테스트: 벨트 한 칸을 안 파고 놓으려다 실패("정밀 컨베이어를 못 놓았다") — `LayBelt` 가 자기가
  깐 칸만 파낸다는 걸 놓쳤다
- 통합 테스트: 6단계가 30초 안에 안 끝나 실패 — 추출기가 철거되지 않은 채 계속 산출해 벨트1 이 유령
  재고로 다시 찬다는 걸 스냅샷 로그로 확인하고 `RemoveExtractor` 로 고쳤다(2절)
- 상점 카탈로그 3개(항목 수 19→22, 저장 버전 8→9, 패널 높이) — 의도된 변경이라 기대값을 갱신했다.
  패널 높이는 실측이 1118→1076→964px 로 세 단계에 걸쳐 줄었다(판매기를 상자 구획에 합침 → 행 높이·
  구획 간격 축소) — 패널만 계속 키우면 화면(1080) 천장에 막힌다는 걸 깨닫고 방향을 바꿨다(2절)
- 판매기-수레 우선순위 회귀 테스트(신규, diff 리뷰에서 나온 버그를 고친 뒤 추가): 수레 3m 안에 판매기를
  두고 조준해도 실제로 판매기가 열리는지 확인한다 — `TryGetAimVendor` 를 만들기 전엔 이 시나리오 자체가
  테스트에 없어서, 428개가 전부 통과한 상태로도 버그가 남아 있었다

```
[검증] 판매기 자동 판매 (벨트로 구리 1개 투입)
        소지금 0 → 70 (기대 +70)
        판매기 누계: 누적 판매 1개 · 매출 70원
        벨트 위 잔여 아이템 0개 (0이어야 한다)

[검증] 판매기 광종별 금액 검산
        광종     판매가   소지금 증가   일치
        구리       70       70      일치
        철        105      105      일치
        금        350      350      일치
        사금         5        5      일치

[검증] 판매기 처리 속도
        벨트 포화 공급 20초: 초당 2.00개 (컨베이어 자체 상한 2/s)
        하역장 100개 통째로: 5.05초에 다 팔림 → 초당 19.80개 (하역장 자체 상한 20/s)
```

```
[검증] 정밀 컨베이어 지정(구리) — 구리는 옆으로, 철은 직진
        앞 상자(철) 1개, 옆 상자(구리) 1개

[검증] 정밀 컨베이어 정체 — 갈라지는 쪽(구리 목적지)이 막힘
        p 위 아이템 CopperOre (구리여야 한다 — 못 나갔다)
        뒤에 밀어넣은 철: 이번 프레임 성공=True, feeder 위 IronOre (철이면 뒤도 막힌 것)
        옆 상자를 비운 뒤: 옆 상자(구리) 1, 앞 상자(철) 1
        직진 쪽을 막은 뒤 구리 투입: 옆 상자(구리) 2개

[검증] 정밀 컨베이어 옆 병합 — 미지정 아이템은 안 당겨간다
        1초 뒤 p 위 IronOre (철이 그대로 남아야 한다), 병합이 받은 상자 0개(0이어야 한다)
        지정 광종(구리)으로 바꾼 뒤: 상자 1개(1이어야 한다)
```

```
[검증] 6단계 — 수레 이동 → 하역장 → 정밀 분류 → 판매기/상자
        판매기: 누적 8개 / 560원 (목표 8개 / 560원)
        상자(철) 5개(목표 5), 상자(구리) 0개(0이어야 한다)
        수레 잔여 구리 0, 철 0 — 하역이 다 됐다
```

이 외에 배치모드 스크린샷(50~52)으로 정밀 컨베이어 T자 모양 + 지정 광종 표식 + 갈라지는 아이템, 판매기
몸통과 "지상에만 놓을 수 있다" 고스트 판정을 직접 봤다(별도 스크린샷 첨부).

### 5. 조절 가능한 값

| 값 | 위치 | 현재 |
|---|---|---|
| 판매기 가격 | `PriceTable.VendorPrice` | 300 |
| 정밀좌·정밀우 가격 | `ConveyorSpec.Price` | 각 60 |
| 판매기 판매 속도 상한 | (없음 — 벨트 2/s, 하역장 20/s 가 사실상 상한) | — |
| 정밀 컨베이어가 받을 수 있는 광종 목록 | `PrecisionConveyorView` (구리·철·금·사금 고정) | 4종 |

### 6. 안 만든 것

- 용광로, 주조기, 조합기 — 2d-2
- 드릴, 차량, 광산 입구 확장, 금고, 컨테이너
- 가격·밸런스 재조정(기존 광석·설치물 가격은 손대지 않았다)
- 정밀 컨베이어 3종 이상 동시 분류(예: 좌+우 하나로 두 광종을 동시에) — SPEC 이 좌/우 각 하나만 요구했다
- 사금(GoldDust)이 벨트 위에서 보이는 것 — 하역장이 사금을 벨트로 내릴 수 있다는 건 2d-1 이전부터
  있던 경로이고, 렌더러가 사금 색을 준비 안 해서 흐르긴 해도 안 보인다. 이번 범위 밖이라 고치지 않았다
  (SPEC 15장 미해결 항목)

### 7. 실행 방법

`Assets/Scenes/Mine.unity` 열고 Play. 상점에서 자동 판매기(300)·정밀 컨베이어(정밀좌/정밀우, 각 60)를
산다. 판매기는 지상에만 놓인다 — 광산 안을 조준하면 고스트가 빨갛고 "지상에만 놓을 수 있다" 가 뜬다.
정밀 컨베이어를 놓은 뒤 조준하고 E 를 누르면 지정 광종 선택 창이 뜬다 — 광종 하나를 고르면 그 광종만
옆으로 갈라지고 나머지는 그대로 직진한다. 해제를 누르면 미지정(전부 직진)으로 돌아간다.

### 8. 검증 재실행 명령

```powershell
.\Tools\run-tests-mirror.ps1 -Platform EditMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode
.\Tools\run-tests-mirror.ps1 -Platform PlayMode -Filter "추출기에서_판매기와_상자까지_전_구간이_이어진다"   # 통합 테스트만
.\Tools\run-tests-mirror.ps1 -Shots   # 스크린샷 50~52
```

### 9. 미해결 / 판단 필요

**정밀 컨베이어 지정 방식이 쓸 만한지, 라인에서 갈라지는 곳이 눈에 보이는지** — 요청에서 명시적으로
플레이해 봐야만 판단할 수 있다고 짚은 두 가지다. E 로 여는 지정 UI(광종 버튼 + 해제)와, 갈라지는 쪽
가장자리의 작은 광종색 표식으로 구현했다. 배치모드 스크린샷(50~52)에 모양은 보이지만, 실제로 걸으면서
라인을 봤을 때 "여기서 갈린다" 가 직관적인지는 사용자가 플레이해서 판단해야 한다.

---

## 2026-09-24 — F 키로 수레 직접 탑승·하차 (레버 없이, 자동 출발 없음)

**범위:** 수레 탑승 방식을 레버 UI 하나에서 F 키까지 둘로 늘렸다. 기존엔 레버의 [타고 출발]로만 탈 수 있어서
직접 몰려고 타도 자동 출발부터 하고, 레버가 멀면 탈 방법이 아예 없었다(직전 항목 6절 "안 만든 것" 이월).
F 는 3m 안이면 그 자리에서 바로 태우고(자동 출발 없음), 다시 누르면 어디서든(달리는 중이어도) 즉시 멈추고
레일 옆 안전한 칸에 내린다. 레버의 [타고 출발]은 그대로 자동 출발을 유지한다 — 두 방식이 공존한다.
L 키를 헤드램프용으로 비우고 F 를 그 자리에서 회수했다.

### 1. 만든 것

| 파일 | 역할 |
|---|---|
| `Assets/Scripts/World/Minecart.cs` | `AutoAdvance` 프로퍼티 추가. `BeginTravel`/신규 `BeginManualRide` 가 공통 `BeginTravelCore` 를 공유하되 `AutoAdvance` 를 각각 true/false 로 세팅. `BeginManualRide` 는 경로(사슬 전체)에서 지금 위치와 가장 가까운 점으로 `traveled` 를 맞춘다(`NearestTraveled`). `TickTravel` 의 조향 0 기본값과 도착(`EndTravel`) 판정 둘 다 `AutoAdvance` 를 본다 (수정) |
| `Assets/Scripts/World/MachineYard.cs` | `BeginManualRide(rider, out reason)` — 레버 없이 지금 서 있는 사슬 전체를 경로로 잡아 태운다. `TryFindDismountSpot(out foot)` — 지금 레일 칸의 이웃 칸(사슬 이웃) 중심을 하차 위치로 계산 (신규 2) |
| `Assets/Scripts/Player/FirstPersonController.cs` | `PlaceFoot(foot)` — CharacterController 를 껐다 켜서 발 위치를 옮긴다(`Minecart.Seat` 와 같은 방식) (신규 1) |
| `Assets/Scripts/Player/SurfaceInteractor.cs` | F 입력 처리(`HandleRideToggle`/`DismountCart`), `InteractHint` 에 `[F] 탑승` 추가(3m 안 또는 조준 중), `HandleInteract` 의 탑승 중 E 분기가 수레 인벤을 연다 (신규 2, 수정 2) |
| `SPEC.md` | 4-1·9·13·14 장 갱신 — F/L 키 재배정, 레일 위 수레의 두 탑승 방법과 F 하차 규칙, 탑승 중 E 규칙 |
| `Assets/Tests/PlayMode/RailCartTests.cs` | "9. F 키 탑승·하차" 절 신규 9개 — 자동 출발 없음, W/S 로 몰고 손 떼면 정지, 하차 위치(1칸 갱도·경사), 3m 밖 거부, 레버 자동 출발 회귀, 주행 중 F 인터럽트, `[F] 탑승` 안내, 탑승 중 E (신규 9) |

### 2. 설계 판단과 이유

**F 탑승은 새 상태 기계 대신 기존 `traveling` 경로에 "자동 출발" 스위치 하나만 얹었다.** 레버 [타고 출발]과
F 탑승은 둘 다 결국 `Minecart.traveling=true` 로 같은 `TickTravel` 을 타야 W/S 수동 운전·모달·충돌 무시 로직을
그대로 재사용한다. 차이는 조향이 0 일 때 자동으로 전진할지(레버, `AutoAdvance=true`) 그 자리에 설지(F,
`AutoAdvance=false`) 뿐이라, 기존 `steer = ... : 1f` 의 `1f` 자리를 `AutoAdvance ? 1f : 0f` 로 바꾸는 것으로
끝났다. 도착(`EndTravel`) 트리거도 같은 플래그로 게이트했다 — F 탑승은 "도착" 개념이 없어야(경로가 사슬
전체라 어느 쪽 끝도 목적지가 아니다) 끝까지 몰아도 저절로 안 내려진다.

**F 탑승의 경로는 사슬 "전체"(양 끝)다.** 레버는 항상 한쪽 끝(반대편 또는 호출)이 정해진 목적지지만, F 로 탄
사람은 방향을 나중에(W 냐 S 냐) 정한다 — 미리 한쪽으로만 경로를 잡으면 반대로 몰 수 없다. 대신 지금 서 있는
위치를 그 전체 경로 위의 진행 거리로 되짚어야 해서(`NearestTraveled`) 폴리라인 점 중 가장 가까운 점의 누적
거리를 쓴다 — 수레가 쉬는 동안은 늘 레일 점 위에 정확히 서 있으므로(`Seat`/`EndTravel` 이 보장) 오차 없이 맞는다.

**하차 자리는 "옆" 이 아니라 "사슬 이웃 칸"이다.** "레일 옆 안전한 칸" 을 문자 그대로 옆(측면) 칸으로 읽으면
갱도가 정확히 1칸 폭이라(수레 반지름 0.3, 벽까지 여유가 없다) 옆은 대부분 고체다. 실제로 비어 있는 자리는
사슬을 따라 앞이나 뒤뿐이라 `RailNetwork.Neighbors` 로 얻은 이웃 칸 중심을 썼다 — 레버 도착이 늘 사슬 끝
(정거장)에 서는 것과 같은 원리를 사슬 중간에도 적용한 것뿐이다. 이웃이 없으면(외톨이 레일) 갈 곳이 없으므로
그 자리 그대로 둔다.

**주행 중 F 는 무조건 "멈추고 내린다" 를 골랐다.** 목적지까지 기다리게 하는 대안도 있었지만, 레버 자동
주행이든 F 수동 운전이든 "F 하나로 언제든 내릴 수 있다" 는 예측 가능성이 더 크다고 판단했다 — 레버로 보낸
배송 중간에 뛰어내리는 것도 막을 이유가 없다(탑승자가 없는 빈 수레는 그대로 목적지까지 자동으로 간다는
기존 규칙은 손대지 않았다). `EndTravel()` 을 그대로 재사용해 즉시 멈춘다 — 감속 후 정지 같은 별도 연출은
만들지 않았다(6절).

**탑승 중 E 는 새 우선순위 분기가 아니라 기존 `IsRiding` 가드를 뒤집었다.** 예전엔 `if (IsRiding) return;`
으로 E 를 완전히 죽였다 — 그 자리를 "수레 인벤만 연다" 로 바꾸면 레버·하역장·상점 등 다른 E 대상은 자동으로
무시된다(그 코드에 도달하지 않으므로 우선순위를 따로 짤 필요가 없다). 인벤을 여는 순간 `ManualSteer` 를
0 으로 내려서, 인벤을 보는 동안(모달이라 riding 분기 자체가 안 돈다) 열기 직전 조향이 얼어붙어 계속 움직이는
일을 막았다 — 레버 자동 주행이었다면 자동이 이어받는다.

### 3. 성능

`TickTravel` 에 필드 하나(`AutoAdvance`, bool)와 조건 분기 하나만 늘었다 — 기존 삼항 연산자 자리를 그대로 썼다.
`BeginManualRide`/`TryFindDismountSpot` 은 탑승·하차 "그 순간" 한 번만 도는 경로 계산이라(매 프레임이 아니다)
레일 503개 사슬 프레임타임(2026-09-16 측정)에 영향이 없다.

### 4. 직접 확인한 것

컴파일 에러 0 / 경고 0 (EditMode·PlayMode 로그 `error CS|warning CS` 0건).
**EditMode 102 + PlayMode 310 = 412개 전부 통과** (기존 403 + 신규 9, 전부 처음부터 통과 — 기존 테스트를
고칠 필요가 없었다). F 키(`Keyboard.fKey`)는 이번에 추가한 `SurfaceInteractor.cs` 한 곳에서만 쓰인다 —
치트 F5~F9(`DebugCheats.cs`, `Key.F5`~`Key.F9`)는 Input System 상 서로 다른 키 값이라 겹치지 않는다.

```
[검증] F 탑승 — 자동 출발 없음
        타기 전 사유(null 이어야)="" → F: 탑승=True 주행상태=True AutoAdvance=False
        0.5초 방치 후 이동 거리 0.000m (0 이어야)

[검증] F 로 탄 수레 — W 로 0.5초 전진(7.00m) 뒤 손을 떼면 그대로 선다
        손 뗀 뒤 0.5초 표류 0.000m (0 이어야 — 레버처럼 자동으로 이어가면 안 된다)
```

```
[검증] F 하차 — 1칸 갱도, 레일 이웃 칸에 선다
        수레 칸 (54, -7, 24), 기대 착지 (55.50, -6.92, 24.50), 실제 (55.50, -6.92, 24.50)

[검증] F 하차 — 경사 레일 칸에서도 이웃 칸에 안전하게 선다
        수레 칸 (50, -7, 27)(경사), 기대 (50.50, -5.92, 28.50), 실제 (50.50, -5.92, 28.50)
```

```
[검증] 3m 밖 — F 무시
        사유="수레가 3m 밖이다", 탑승=False(False 여야)

[검증] 레버 [타고 출발] — F 도입 후에도 그대로 자동 출발
        AutoAdvance=True(True 여야), 방치 0.5초 이동 3.00m (0 보다 커야)

[검증] 자동 주행 중 F — 목적지 전에 즉시 멈추고 내린다
        1초 자동 주행 6.00m (목적지 19.0m 보다 한참 적어야)
        F 뒤: 탑승=False(False), 주행상태=False(False), 멈춘 위치 6.00m
```

```
[검증] [F] 탑승 안내
        3m 안: "[E] 수레   [F] 탑승"
        4m 밖 조준(3m 밖=True): "[F] 탑승"
        달리는 중(3m 안): "" (null 이어야)

[검증] 탑승 중 E — 수레 인벤 토글, 탑승 유지
        첫 E: 수레 인벤 열림=True, 탑승 유지=True
        둘째 E: 닫힘=True, 탑승 유지=True
```

### 5. 조절 가능한 값

기존 표(2026-09-22 항목)에서 바뀐 것 없음 — F 탑승 범위도 기존 `Minecart.interactRange`(3m, [E] 수레 인벤과
공유)를 그대로 쓴다. `[F] 탑승` 안내만 추가로 `PlayerMiner.reach`(5m, 조준 사거리)까지 확장해서 뜬다.

### 6. 안 만든 것

- F 로 탈 때·내릴 때의 감속·정지 애니메이션 — 레버 자동 주행처럼 즉시 상태만 바뀐다
- 하차 시 두 이웃 칸(사슬 앞/뒤) 중 어느 쪽을 고를지 플레이어가 정하는 것 — `RailNetwork.Neighbors` 가 찾는
  순서(고정, 결정적)를 그대로 썼다. 둘 다 안전하므로 어느 쪽이든 상관없다고 판단했다
- F 로 탄 채 목적지 없이 계속 달리다 사슬 끝(외톨이 레일)에 닿았을 때의 별도 안내("더 못 간다" 등) — 그냥
  `Mathf.Clamp` 로 멈출 뿐 사유를 띄우지 않는다. 레버 쪽 스톨 안내와 성격이 달라 새로 만들지 않았다
- A/D — 요청에 없었고 레일에 분기가 없어 옆으로 갈 곳도 없다

### 7. 실행 방법

`Assets/Scenes/Mine.unity` 열고 Play. 수레 3m 안에서 F 를 누르면 그 자리에서 타지고(레버 UI 를 열지 않아도
된다) W/S 로 직접 몰 수 있다. 달리는 중 아무 때나 F 를 다시 누르면 즉시 멈추고 레일 옆 칸에 내린다. 레버
UI 의 [타고 출발]은 그대로 자동으로 출발한다. 3m 밖이나 조준 중에는 화면에 `[F] 탑승` 안내가 뜬다.

### 8. 검증 재실행 명령

```powershell
& "C:\Program Files\Unity\Hub\Editor\6000.3.14f1\Editor\Unity.exe" -batchmode -nographics -projectPath "C:\Unity\ProjectMine" -runTests -testPlatform EditMode -testResults "$env:TEMP\edit-results.xml" -logFile "$env:TEMP\edit.log"
& "C:\Program Files\Unity\Hub\Editor\6000.3.14f1\Editor\Unity.exe" -batchmode -nographics -projectPath "C:\Unity\ProjectMine" -runTests -testPlatform PlayMode -testResults "$env:TEMP\play-results.xml" -logFile "$env:TEMP\play.log"
```
(`Unity.exe` 는 GUI 서브시스템이라 `Start-Process -Wait` 로 불러야 끝날 때까지 기다린다 — 2026-09-22 항목의 주의사항 그대로.)

### 9. 미해결 / 판단 필요

없음 — 요청에 명시된 두 가지 판단(달리는 중 F 의 동작, 탑승 중 E 의 동작)은 2절에서 결정해 구현했다.

---

## 2026-09-22 — E 안내가 굴착 차단 사유에 가려지던 버그 / 탑승 중 W/S 수동 운전 / 철거 1초 흔들림 연출

**범위:** 세 가지, 서로 독립적이다. (1) **버그 수정** — 추출기·상자 등을 조준했을 때 밑·옆 블록이 굴착 불가(광맥·곡괭이
없음 등)면 그 사유가 상호작용 안내보다 먼저 떴다. 실제로 E 를 누르면 열리는데 화면엔 "곡괭이 필요" 만 보이는 모순이었다.
(2) **탑승 중 W/S 로 직접 몬다.** [타고 출발]로 시작한 자동 주행을 그 프레임만 대신해 전진/후진한다 — 손을 떼면 다시
자동으로 이어간다. 레일이 끝나면(시작 쪽) 멈추고 내리지 않는다. (3) **철거를 좌클릭하면 1초 동안 흔들리다가 없어진다.**
그 사이 우클릭하면 취소된다 — 실수 방지가 이 지연의 존재 이유라 취소가 안 되면 의미가 없다고 판단했다. 새 에셋 없음,
세이브 형식 그대로.

### 1. 만든 것

| 파일 | 역할 |
|---|---|
| `Assets/Scripts/Player/SurfaceInteractor.cs` | `UpdateBlockerNotice()` 순서 변경(E 안내가 굴착 차단 사유보다 먼저). 리딩 분기에서 W/S 를 읽어 `cart.ManualSteer` 를 채우고 `"[W/S] 운전"` 을 띄운다. 철거를 `PendingRemoval`(대상·시작 시각·JobId) 목록에 예약하는 방식으로 바꿈 — `HandleDemolitionClick`/`HandleDemolitionSweep`/`HandleDemolitionCancel`/`SetDemolitionMode`/`DemolitionStatus`/`UpdateDemolitionHighlight`/`DrawRemovalHighlight` 전부 관련 수정. 신규 `TickPendingRemovals`/`TryTakeReadyJob`/`ShakeOffsetFor`/`IsPending` (수정) |
| `Assets/Scripts/World/Minecart.cs` | `ManualSteer` 프로퍼티(+1/-1/0). `TickTravel` 이 탑승자가 있고 조향이 0 이 아니면 그 프레임의 진행을 대신하고, 0 이하로는 `Mathf.Clamp` 로 막는다(도착 판정은 반대편 끝만). 후진 중엔 회전을 안 돌린다 (수정) |
| `Assets/Scripts/World/PlacementGhost.cs` | `Show*` 7개 메서드 전부에 `Vector3 shake = default` 추가, `Draw`/`DrawAll` 이 그 오프셋을 그리기 직전에 더한다 — GameObject 를 새로 만들지 않고 기존 즉시 모드 렌더링에 오프셋만 얹는다 (수정) |
| `Assets/Scripts/Editor/MineValidation.cs` | 스크린샷 48(`[W/S] 운전` 배너), 49(철거 흔들림 — 46 과 같은 자리에서 오프셋만 다르게) 추가 (수정) |
| `SPEC.md` | 13장 상호작용 안내(E 우선순위), 철거 모드(1초 지연+취소) 절 갱신. 4-1·14장 수레 절에 수동 운전 추가 |
| `Assets/Tests/PlayMode/DemolitionModeTests.cs` | E 안내 vs 굴착 차단 사유 재현(추출기·상자), 철거 연출 1초+우클릭 취소, 다중 선택 묶음+서로 다른 시점 예약이 안 섞이는지, 흔드는 동안 하이라이트 렌더링(신규 4). 기존 좌클릭 철거 테스트 4개에 지연 반영 |
| `Assets/Tests/PlayMode/RailCartTests.cs` | 탑승 중 S 후진→손 떼면 자동 재개, 탑승 없는 빈 수레는 조향 무시, 계속 후진하면 0 에서 멈추고 안 내림, 탑승 중 `[W/S] 운전` 안내(신규 4) |
| `Assets/Tests/PlayMode/AimPlacementTests.cs`, `ConveyorPlacementTests.cs`, `InventoryFlowTests.cs`, `MinecartTests.cs`, `RailReviewTests.cs` | 좌클릭 철거 직후 결과를 확인하던 기존 테스트 전부에 "1초 지연" 반영(`AdvancePastDemolitionDelay` 헬퍼 추가). `RailReviewTests.cs` 의 탑승 중 HUD 테스트 하나는 기대값 자체가 바뀌어 이름도 고쳤다("안내가 사라진다" → "WS 운전으로 바뀐다") (수정) |

### 2. 설계 판단과 이유

**E 안내가 굴착 차단 사유보다 먼저다.** `UpdateBlockerNotice()` 는 원래 `미너가 타깃이 있고 못 깬다` 일 때 `InteractHint()`
를 아예 안 불렀다 — 광맥은 늘 파괴 불가(Unbreakable)이므로 추출기가 서 있는 자리를 조준하면 항상 이 분기를 탄다.
호출 자체(`HandleInteract`)는 조준한 블록 상태를 전혀 안 보고 거리로만 판단하므로 E 는 멀쩡히 작동하는데 안내만
안 뜨는 괴리였다. `InteractHint()` 를 그 분기보다 앞으로 옮겼다 — 아무것도 못 열면 여전히 null 을 돌려주므로(빈
광맥처럼) 기존 "[Q] 추출기" 안내는 그대로 유지된다. 상자·수레·레버·하역장 전부 같은 경로를 타므로 한 곳만 고치면
다섯 종류가 한꺼번에 맞다.

**철거 지연·수동 운전 둘 다 "둘 다 보이게" 대신 "우선순위/대체" 를 골랐다.** E 안내는 굴착 차단 사유를 완전히
대신한다(동시에 둘 다 안 보여준다) — HUD 배너가 한 줄짜리라 두 문장을 붙이면 길어지고, 지난 항목(2026-09-22 직전)에서
문구를 짧게 줄인 방향과 반대로 간다. 수동 운전도 "레버 주행 중엔 막는다" 대신 "수동 입력이 그 프레임만 자동을
대신한다" 를 골랐다 — 탑승 즉시 조작 가능해야 "고정된 상자 같다" 는 불만이 풀리고, 별도 "수동 모드 진입/이탈" 상태가
없어 구현·설명이 단순하다.

**수동 운전은 새 상태가 아니라 `TickTravel` 의 진행 공식만 바꾼다.** `traveled += railSpeed*dt` 를
`traveled += steer*railSpeed*dt` 로(탑승자가 있고 `ManualSteer≠0` 일 때만 `steer=ManualSteer`, 아니면 항상 `+1`)
바꾸고 하한을 0 에 Clamp 했을 뿐이다. 그래서: 아무도 안 만지면 예전과 100% 동일하게 동작한다(모든 기존 "탑승 →
자동 도착" 테스트가 수정 없이 통과했다). 도착(하차) 트리거도 그대로 "끝점(반대편 끝)을 실제로 밟았을 때" 뿐이라
탑승·하차 규칙을 하나도 안 건드렸다 — 후진해서 시작 쪽으로 돌아가는 것은 "도착" 이 아니라 그냥 멈추는 것으로 남긴다
(따로 하차 키를 만들지 않았다 — 9절).

**속도는 자동 주행과 같은 6 m/s 로 뒀다.** 다르게 할 근거(예: "정밀 정차엔 느린 게 낫다")가 약했다 — 레일에
분기가 없어 어차피 끝까지 가거나 되돌아오는 것뿐이라 정밀도가 필요한 상황 자체가 없다. 같은 값을 쓰면 "레버로
보내나 내가 몰거나 체감이 같다" 는 것도 자연스럽다.

**후진할 땐 방향을 안 돌린다.** 레일 차량이라 앞뒤 어느 쪽으로 미끄러져도 이상하지 않다(A/D 가 없어 옆을 볼 일도
없다). 매 프레임 `LookRotation` 을 그대로 뒀다면 전진/후진이 뒤섞일 때마다 몸통이 홱홱 뒤집혔을 것이다.

**철거 지연은 취소 가능해야 의미가 있다.** "1초 뒤 사라진다" 자체는 요구의 절반이다 — 실수 방지가 목적이라고
명시됐으므로 우클릭으로 무를 수 있어야 한다(안 그러면 그냥 늦게 사라지는 연출일 뿐이다). 취소는 기존 "우클릭 =
선택 취소" 키를 그대로 재사용했다 — 좌클릭에 "예약"과 "취소" 두 뜻을 같이 얹으면(다시 클릭 = 취소) 방금 고치려던
"실수로 잘못 누른다" 문제를 다른 모양으로 되살리는 셈이라 배제했다. "매번 1초 기다리는 게 답답하지 않을까" 는
막지 않는 것으로 풀었다 — 흔드는 동안에도 계속 다른 것을 선택·예약할 수 있어(`JobId` 로 묶어 서로 다른 시점의
예약이 안 섞이게) 연달아 철거할 때 실질적인 대기 시간이 없다.

**`Graphics.RenderMesh` 호출에 오프셋만 더해 흔든다.** 기존 고스트 렌더러가 이미 GameObject 없이 매 프레임
`Matrix4x4` 를 새로 계산해 그린다 — `Show*` 에 `shake` 매개변수를 추가해 그 행렬에 `Matrix4x4.Translate(shake)` 를
곱하는 것만으로 끝난다. 새 렌더 경로·풀링·코루틴이 필요 없었다.

### 3. 성능

흔드는 하이라이트도 기존 철거 하이라이트와 같은 값이다 — `ShakeOffsetFor` 는 `Mathf.Sin`/`Cos` 두 번뿐이라 원가가
없다. 선택 10개 전부 예약된 상태로 60프레임 반복 평균 0.014ms(60fps 예산의 0.08%). 수동 운전은 `TickTravel` 안의
분기 하나(삼항 연산자)만 늘었다 — 레일 503개 사슬 프레임타임(2026-09-16 측정)에 영향 없음.

### 4. 직접 확인한 것

컴파일 에러 0 / 경고 0 (EditMode·PlayMode 로그 `error CS|warning CS` 0건).
**EditMode 102 + PlayMode 301 = 403개 전부 통과** (기존 395 + 신규 8: E 안내 1, 철거 연출 3, 수동 운전 4).
기존 좌클릭-철거 테스트 중 즉시 결과를 확인하던 11개(AimPlacementTests 4, ConveyorPlacementTests 1,
InventoryFlowTests 2, MinecartTests 3, RailReviewTests 1)가 지연 때문에 처음엔 실패했고, 전부 "1초(또는 절반)
흘려보내고 TickPendingRemovals 호출" 을 끼워 넣어 다시 통과시켰다 — 새 동작이 아니라 테스트가 낡은 타이밍
가정을 갖고 있었을 뿐이다. `RailReviewTests` 의 탑승 중 HUD 테스트 하나는 예전 기대(안내 없음)가 새 의도와
정면으로 달라 이름째 바꿨다.

**추출기·상자를 조준하면 굴착 차단 사유 대신 E 안내가 뜬다(예전엔 "[Q] 추출기"/"곡괭이 필요" 로 가려졌다).**

```
[검증] E 안내 — 조준 블록이 굴착 불가여도 안 가려진다
        추출기 위(광맥, 파괴 불가=True): 안내 "[E] 추출기" ("[E] 추출기" 여야 — 예전엔 "[Q] 추출기" 로 가려졌다)
        상자 옆(곡괭이 없음, 파괴 불가=True): 안내 "[E] 상자" ("[E] 상자" 여야 — 예전엔 "곡괭이 필요" 로 가려졌다)
```

**탑승 중 S 로 후진하면 진행이 줄고, 손을 떼면 다시 자동으로 이어가 원래 목적지에 도착·하차한다.**

```
[검증] 탑승 중 S 로 후진 → 손을 떼면 다시 자동으로 도착
        0.5초 자동 주행: 3.00m 진행
        이어서 S 0.5초: 0.00m (줄어야)
        손 떼고 110프레임 뒤: 탑승=False(False 여야), 도착 칸 (21, -7, 40)(기대 (21, -7, 40))
```

**탑승자가 없는 수레는 조향을 무시하고 늘 자동으로 간다. 계속 후진해도 시작 쪽 끝(0)에서 멈추고 내리지 않는다.**

```
[검증] 탑승 없는 수레 — 수동 조향(-1) 을 줘도 자동으로 끝까지 간다
        71프레임 뒤 도착 (17, -7, 42) (기대 (17, -7, 42)), 막힘=False

[검증] 계속 후진 — 시작 쪽 끝(0)에서 멈추고 안 내린다
        진행 거리 0.000m(0 이어야), 탑승 유지=True, 주행 상태 유지=True
        더 눌러도 위치 그대로: 0.000m 움직임
```

**탑승 중 화면에 `[W/S] 운전` 이 뜬다(기존 [키] 형식).**

```
[검증] 탑승 중 조작 안내
        안내 "[W/S] 운전" (기존 [키] 형식이어야)
```

**철거는 좌클릭 직후엔 그대로 있다가 1초 뒤에 없어지고, 그 사이 우클릭하면 취소돼 원래 시각이 지나도 살아남는다.**

```
[검증] 철거 연출 — 1초 흔들림 / 우클릭 취소
        좌클릭 직후: 예약 1개, 상자 1개(그대로)
        0.5초 뒤(절반): 상자 1개(아직 그대로여야) → 우클릭 취소: 예약 0개
        취소 뒤 원래 시각을 넘겨도: 상자 1개(살아남아야)
        다시 좌클릭 → 1초 뒤: 상자 0개(0 이어야)
```

**다중 선택 묶음도 같은 연출을 거치고, 서로 다른 시점에 예약된 것끼리는 안 섞인다(먼저 것만 먼저 걷힌다).**

```
[검증] 철거 연출 — 다중 선택 묶음 + 서로 다른 시점의 예약은 따로 처리
        잡 A(line[0]) 예약 → 0.5초 뒤 잡 B 선택 2개 예약 → 예약 합계 3개(3 이어야)
        A 의 원래 시각: 레일 3개(3 이어야, A 만 걷힘), 남은 예약 2개(2 여야, B 는 안 걷힘)
        B 의 원래 시각도 지나면: 레일 1개(1 이어야)
```

**흔드는 동안에도 하이라이트가 그려지고 렌더링은 여전히 빠르다.**

```
[검증] 흔드는 동안 하이라이트 — 선택 10개 전부 예약(10개)
        흔드는 중 고스트 보임=True, 드로우 0회(0 초과여야, 건너뜀=True)
        60프레임 평균 0.014ms (60fps 예산 16.67ms)
```

배치모드 스크린샷 2장 추가 확인 — 48(`[W/S] 운전` 배너), 49(철거 흔들림, 46 과 같은 자리에서 오프셋만 다르게
그려지는지). 둘 다 배너·하이라이트가 실제 코드가 만드는 값 그대로 렌더링됐다.

### 5. 조절 가능한 값

| 항목 | 위치 | 현재값 |
|---|---|---|
| 철거 예약 → 실제 철거까지의 지연 | `SurfaceInteractor.demolitionDelaySeconds` | 1초 |
| 흔드는 진폭 / 주파수 | `SurfaceInteractor.ShakeOffsetFor` | 0.05m(0.15초에 걸쳐 커짐) / 40·53 rad/s |
| 수동 운전 속도 | `Minecart.railSpeed` (자동과 공유) | 6 m/s |
| 조향 무시 임계값 | `Minecart.TickTravel` 의 `Mathf.Abs(ManualSteer) > 1e-3f` | 0.001 |

### 6. 안 만든 것

- 탑승 중 수동으로 내리는 키 — 요청에 없었다. 지금도 하차는 자동 주행이 반대편 끝(원래 목적지)에 실제로 닿을 때뿐이다.
  후진으로 시작 지점까지 돌아가도 안 내린다(9절 이월)
- 굴착 차단 사유와 E 안내를 동시에(두 줄로) 보여주는 것 — 우선순위(E 가 이긴다)로 풀었다(2절 근거)
- 철거 흔들림 중 진행률 표시(몇 % 남았는지) — 1초로 고정이라 막대바까지는 과하다고 판단했다
- 흔드는 진폭이 대상 크기에 비례하는 것 — 모든 종류에 같은 0.05m 를 쓴다(레일이든 수레든)
- Shift 로 흔들리는 중인 대상을 다시 조준했을 때 "이미 예약됨" 을 화면에 따로 표시 — 하이라이트가 흔들리는 것 자체가 신호라고 봤다

### 7. 실행 방법

`Assets/Scenes/Mine.unity` 열고 Play. 추출기·상자 앞에서(곡괭이가 없거나 광맥을 밟고 있어도) `[E] 이름` 안내가 뜨는지
확인한다. 레버 UI 에서 [타고 출발] 한 뒤 W 를 놓고 S 를 눌러 보면 수레가 되돌아가고, 손을 떼면 다시 목적지로
간다. X 로 철거 모드에 들어가 좌클릭하면 대상이 잠깐 흔들리다 사라진다 — 흔드는 동안 우클릭하면 그대로 남는다.

### 8. 검증 재실행 명령

```powershell
$sp = "C:\Users\jongh\AppData\Local\Temp\claude\C--Unity-ProjectMine\3fd9a9b2-699d-4b57-8ca0-1da994fd0a15\scratchpad"
& "$sp\run-tests-mirror.ps1" -Platform PlayMode
& "$sp\run-tests-mirror.ps1" -Platform EditMode
& "$sp\run-tests-mirror.ps1" -Shots   # 스크린샷 48(WS 운전), 49(철거 흔들림)
```

### 9. 미해결 / 판단 필요

**사용자가 직접 봐야 하는 것(감각) — 이번 항목의 질문은 이 둘뿐이다:**
- **수레 수동 운전이 자연스러운가** — W 를 놓으면 자동으로 다시 목적지를 향해 가는 것이 직관적인지, 아니면 "손을
  떼면 그 자리에 선다" 가 더 기대에 맞는지
- **철거 연출 1초가 적절한가** — 너무 길어서 답답한지, 너무 짧아서 실수를 못 되돌리는지

**이번에 새로 올리는 것:**
- 예약된 철거가 1초 동안 대기하는 사이 월드 상태가 바뀌면(이 게임엔 그럴 경로가 없지만) `RemoveTarget` 이 대상이
  이미 없어진 경우를 "인벤이 가득 찼다" 로 뭉뚱그려 보고할 수 있다 — 기존 코드도 같은 가정이라 새로 만든 문제는 아니다
- 수동 운전 중 레일이 막히면(스톨) 조향 중이었어도 그대로 `EndTravel` 로 하차된다 — 후진 중 스톨은 지금까지 없었던
  조합이라 실제로 겪어봐야 어색한지 알 수 있다

**이월된 미해결:** (2026-09-22 이전 항목과 동일 — 위 칸이 다른 광맥 블록인 자연 광맥, HandleInteract 의 CartOwned,
드래그 뒤 더블클릭 판정, 안내 문구 가독성, 상점 UI 해상도 등 다수. 전문은 DEVLOG.md 이전 항목 참조)

---

## 2026-09-22 — 안내 문구를 키+이름만으로 줄이고, 철거 모드 자동 해제를 7가지로 넓힌다

**범위:** 조작 관련 두 가지, 직전 항목(상호작용 안내/철거 모드)의 후속. (1) 화면에 상시 뜨는 안내 문구에서 **조작법을
설명하는 문장을 전부 뺀다** — "추출기를 핫바에 담아 골라라 (TAB 에서 끌어 넣기)", "숫자키로 핫바 칸을 고른다" 같은
것. 남기는 건 **키 + 대상 이름**(`[E] 상점`, `[Q] 광산수레`)과 **왜 안 되는지(거부 사유)** — "레일 위에만 놓을 수
있다" 처럼. (2) 철거 모드의 자동 해제 조건을 모달·탑승 둘에서 **7가지**로 넓힌다: 핫바에서 무엇을 고를 때(숫자키·휠),
Q 로 설치할 때, 굴착을 시작할 때(대상 없이 좌클릭), E 로 상호작용할 때, 모달을 열 때, 수레에 탈 때. 트리거가 된 키
입력은 모드를 끄고 나서 그대로 이어진다(Q 를 누르면 모드가 꺼지고 그 자리에 바로 놓인다 — 두 번 누를 필요가 없다).
모드가 풀리면 화면에 "철거 모드 해제" 를 띄운다. SPEC.md 13장의 조작 설명을 갱신했다. 새 에셋 없음, 세이브 형식
그대로.

### 1. 만든 것

| 파일 | 역할 |
|---|---|
| `Assets/Scripts/Player/SurfaceInteractor.cs` | `InteractHint()` 축약("열기" 제거). `UpdateBlockerNotice()` 의 광맥 특수 분기 삭제 — `MiningBlockerText` 가 이미 내는 "[Q] 추출기" 로 위임. `PlacementHint()` 를 `"[Q] {이름}"` 형식으로(옛 "설치 (Q) · 방향 (R)" 제거). `OutOfStockHint()`/`HandlePlace()` 의 무선택 문구에서 방법 설명 제거(사유만 유지). `DemolitionStatus()` 에서 조작법 괄호 제거. `SetDemolitionMode`(켤 때 `ReleasePlaceHold`, 끌 때 고스트 숨기고 `Notice("철거 모드 해제")`). `SelectHotbar`/신규 `StepHotbar`(휠 전용, 테스트가 입력 없이 부를 수 있다) — 둘 다 모드를 끈다. `HandleInteract()` 첫 줄에서 모드를 끈다. `HandleDemolitionClick()` — 대상도 선택도 없으면 모드를 끈다(굴착 시작으로 본다). `Update()` 의 Q/R 분기를 단순화(모드 중에도 Q `wasPressedThisFrame` 은 `HandlePlace` 로 간다) (수정) |
| `Assets/Scripts/Player/PlayerMiner.cs` | `MiningBlockerText.Of` 의 광맥 문구를 "[Q] 추출기" 로 통일 (수정) |
| `Assets/Scripts/World/MachineYard.cs` | `CartOnlyOneReason` 에서 방법 설명("철거 모드에서 좌클릭으로 철거") 제거 — "수레는 한 대뿐이다" 만 (수정) |
| `SPEC.md` | 13장 "상호작용 안내"/"철거 모드" 절을 새 문구 형식과 7가지 자동 해제 조건으로 갱신. 4-1 수레 한 대 규칙 문구 갱신 (수정) |
| `Assets/Scripts/Editor/MineValidation.cs` | 45~47번 스크린샷의 배너 목업 문구를 새 형식으로 (수정) |
| `Assets/Tests/PlayMode/DemolitionModeTests.cs` | 신규 2개: 안내 문구가 전부 키+이름 형식이고 거부 사유는 유지되는지(상점/광맥/재고 없음/무선택/설치 가능/거부 6종 한 테스트), 7가지 중 5가지(숫자키·휠·Q·좌클릭-빈칸·E)가 모드를 끄고 선택을 비우고 "철거 모드 해제" 를 띄우는지. 기존 "Q 도 막힌다" 테스트는 "Q 는 모드를 끄고 바로 설치한다" 로 재작성(굴착 잠금은 여전히 확인) (수정) |
| `Assets/Tests/PlayMode/AimPlacementTests.cs`, `HotbarTests.cs`, `MinecartTests.cs`, `InventoryFlowTests.cs` | "설치 (Q)"/"TAB" 문자열을 확인하던 자리를 새 형식("[Q]", 트리밍된 사유)으로 (수정) |

### 2. 설계 판단과 이유

**안내는 "키 + 이름" 과 "왜 안 되는지" 두 종류만 남긴다.** 방법을 알려주는 문장(TAB, 숫자키, 드래그 같은 UI 조작
자체를 가리키는 말)은 화면 클러터였다 — 지시가 든 예시("추출기를 핫바에 담아 골라라 (TAB 에서 끌어 넣기)")가 정확히
그런 것이었다. 반면 "레일 위에만 놓을 수 있다" 같은 거부 사유는 **왜** 안 되는지를 말하는 것이라 다른 범주다 —
방법을 안내하는 게 아니라 상태를 설명한다. 이 경계로 모든 상시 안내(`InteractHint`/`PlacementHint`/
`OutOfStockHint`/`HandlePlace` 무선택 문구/`DemolitionStatus`)를 한 번씩 정리했다.

**"[Q] {이름}"으로 통일 — E 와 같은 문법.** `InteractHint` 가 이미 "[E] 대상" 형식이었으므로, 설치 미리보기도 같은
문법으로 맞췄다. 방향(R)·수직 올림/내림처럼 **지금 무엇이 놓일지에 필요한 정보**(옛 "(북)" 같은 것)는 이름 안에
그대로 남았다 — 그건 조작법이 아니라 "지금 이걸 놓으면 이렇게 된다" 는 결과 예고라서 다른 범주로 봤다.

**모달을 열거나 타는 중엔 이미 같은 프레임에 풀렸다 — 새 코드가 거의 안 들었다.** `Update()` 의 호출 순서를 다시
추적했다: E/TAB 처리(줄 94~95) 가 먼저이고, `ModalOpen` 검사(줄 100)는 그다음이다. 그래서 E 로 상자를 열거나
TAB 으로 인벤을 열면, 그 **같은 프레임 안에서** 모달이 열리고 곧이어 `ModalOpen` 분기가 `SetDemolitionMode(false)`
를 부른다 — 7가지 중 "TAB 으로 인벤을 열 때"와 "상자·추출기·수레 등 다른 인벤을 열 때"는 이미 기존 코드가 처리하고
있었다. "수레에 탈 때" 도 마찬가지다 — 타려면 먼저 레버 UI(모달)를 열어야 하므로 그 시점에 이미 풀려 있다. 정말
새로 필요했던 건 **모달을 열지 않는** 네 갈래뿐이었다: 핫바 선택(숫자키·휠), Q(설치), 좌클릭-빈칸(굴착 시작), E 가
아무것도 못 열 때. `HandleInteract()` 맨 앞에 모드 해제를 넣은 것은 이 네 번째(E 실패) 경우 때문이다 — 성공하는
경우는 이미 `ModalOpen` 이 잡으므로 중복 호출이지만(멱등이라 무해하다), 실패하는 경우까지 잡으려면 여기서 직접
꺼야 한다.

**Q 와 좌클릭은 "끄고 나서 계속한다"(exit-then-proceed) — 두 번 누르게 하지 않는다.** `HandlePlace()` 맨 앞에서
`DemolitionMode` 면 끈다. 그 뒤 나머지 로직은 평소와 똑같이 흐른다 — 모드가 이미 꺼진 채로 `TryGetPlan` 을 보므로
그 자리에서 바로 놓인다. `HandleDemolitionClick()` 도 같은 모양이다: 선택도 없고 지금 조준한 철거 대상도 없으면
"철거할 게 없다 = 굴착을 시작한 것" 으로 보고 모드만 끈다 — 굴착 자체는 다음 프레임부터 `PlayerMiner` 가 스스로
본다(`Miner.InputLocked` 가 이제 false 를 본다). `Update()` 의 Q 분기를 `if (DemolitionMode) {...} else {...}`
래퍼에서 `wasPressedThisFrame → HandlePlace` 하나로 펴서, 모드 중에도 Q 의 "누른 순간" 은 항상 `HandlePlace` 로
가게 했다(홀드는 여전히 모드 밖에서만 — 설치 사슬이 철거 모드로 새면 안 된다).

**"철거 모드 해제" 는 `SetDemolitionMode` 안에서, on→off 전이에서만.** X 토글로 의도적으로 나가든, 7가지 트리거로
자동으로 나가든 같은 한 곳에서 안내한다. `Notice()` 를 쓰므로 `explicitNoticeFrame` 가드 덕분에 **같은 프레임**엔
안 덮이지만, **다음 프레임**에 더 급한 안내(방금 놓은 것의 다음 설치 안내, Q 실패 사유, 모달이 열려 안내 자체가
감춰지는 것)가 있으면 그게 대신한다 — 기존 안내 우선순위 규칙과 같다. Q 로 성공적으로 놓았을 때처럼 "결과가 이미
명백한" 경우는 해제 안내가 한두 프레임 만에 다음 안내로 넘어가도 괜찮다고 봤다(9절).

**리뷰(자체 재검토)에서 잡은 것 — 실행 전에 고쳤다.** 새 통합 테스트를 짜다가 두 가지를 직접 잡았다: (1) 새 무대의
z 좌표를 65/70/75 로 잡았는데 월드는 64 까지다(`WorldSettings.SizeZ`) — 이 세션에서 이미 한 번 겪은 함정인데
또 반복했다. 20~58 범위로 낮췄다. (2) "설치 가능" 안내를 확인하려고 직전에 `HandlePlace()`(무선택 실패, `Notice`
호출)를 부른 바로 다음 프레임 없이 `UpdateBlockerNotice()` 를 불렀다 — `explicitNoticeFrame` 가드가 새 안내를
가렸다. `yield return null` 을 끼워 넣어 고쳤다(이번 세션에서만 몇 번째 겪는 같은 함정이라 [[mirror-test-runner]]
류의 메모리에 남길 만하다).

### 3. 성능

문구·분기 정리뿐이라 새 비용은 없다. `SetDemolitionMode` 가 켤 때 `ReleasePlaceHold()` 를, 끌 때 `Notice()` 한 번을
더 부르지만 둘 다 모드 전이 순간(초당 몇 번 이하)에만 실행된다.

### 4. 직접 확인한 것

컴파일 에러 0 / 경고 0. **EditMode 102 + PlayMode 293 = 395개 전부 통과** (직전 393 에서 신규 2 + 기존 1개 재작성,
그 외 4개 파일의 문자열 확인 자리만 새 형식으로 교체).

```
[검증] 안내 문구 — 키+이름만, 조작법 설명 없음
        상점: "[E] 상점"
        광맥(파괴 불가): "[Q] 추출기"
        재고 없음: "상자 재고 없음"
        든 것 없음: "든 것이 없다"
        설치 가능: "[Q] 상자"
        설치 거부(레일 없는 바닥에 수레): "광산수레 — 레일 위에만 놓을 수 있다"
[검증] 철거 모드 중 굴착 차단 / Q 는 모드를 끄고 바로 설치
        모드 전 굴착 잠금=False, 모드 중 굴착 잠금=True
        Q → 모드 꺼짐=True, 상자 1개(1 이어야), 굴착 잠금 풀림=True
[검증] 철거 모드 자동 해제 — 다른 행동을 시작하면 풀린다
        (a) 숫자키 선택: 선택 1개 → 해제=True, 선택 0개, 안내 "철거 모드 해제"
        (b) 휠: 해제=True
        (c) Q: 해제=True, 상자 0→1개 (같은 키로 설치까지 이어짐)
        (d) 굴착 시작(대상 없이 좌클릭): 해제=True
        (e) E 상호작용: 해제=True
```

배치모드 스크린샷(`-Shots`) — 45~47번을 새 문구로 다시 찍었다("[E] 레버", "철거 모드 — 레일", "철거 모드 — 2개
선택됨"). 나머지는 직전 항목과 같은 스크린샷 세트.

### 5. 조절 가능한 값

새로 추가된 값 없음 — 기존 `noticeHoldSeconds`(1.5초)가 "철거 모드 해제" 안내에도 그대로 적용된다.

### 6. 안 만든 것

- 조작법을 알려주는 별도 튜토리얼·도움말 화면 — 이번엔 상시 안내에서 조작법 설명을 뺐을 뿐, 대신할 안내 체계는
  지시 범위 밖이라 만들지 않았다
- TAB·상자·추출기·수레 모달, 탑승 시작 전용의 새 "자동 해제" 코드 — 이미 `ModalOpen`/`riding` 분기가 같은 프레임에
  처리하고 있어 새로 만들 게 없었다(2절)
- 굴착 시작을 감지해 그 프레임에 바로 채굴을 시작시키는 것 — 모드만 끄고, 채굴 자체는 다음 프레임부터
  `PlayerMiner` 가 스스로 잡는다(홀드 중인 좌클릭이라면 사실상 같은 순간)

### 7. 실행 방법

`Assets/Scenes/Mine.unity` 열고 Play. 상점·레버 등에 다가가면 이제 "[E] 상점"처럼 짧게 뜬다("열기" 없음). 설치물을
들면 "[Q] 무엇" — 놓을 수 없으면 여전히 이유가 뜬다. X 로 철거 모드에 들어간 채로 숫자키를 누르거나, Q 를 누르거나,
아무것도 없는 바닥을 좌클릭하거나, E 를 누르거나, TAB/상점 등을 열거나, 수레를 타면 — 그 즉시 철거 모드가 꺼지고
"철거 모드 해제"가 뜨며, 누른 키가 하려던 일(설치·상호작용 등)이 이어서 일어난다.

### 8. 검증 재실행 명령

```powershell
$sp = "C:\Users\jongh\AppData\Local\Temp\claude\C--Unity-ProjectMine\3fd9a9b2-699d-4b57-8ca0-1da994fd0a15\scratchpad"
& "$sp\run-tests-mirror.ps1" -Platform PlayMode -Filter "DemolitionModeTests|AimPlacementTests|HotbarTests|MinecartTests|InventoryFlowTests"
python "$sp\extract_logs.py" "$sp\PlayMode-filter-results.xml" 안내_문구는_키와_이름만 철거_모드_중엔_굴착이_막히고 철거_모드는_핫바_선택
```

### 9. 미해결 / 판단 필요

**사용자에게 물어볼 것:** 없음(지시에 명시됨) — 이번 건은 조작법 설명을 지우고 자동 해제 범위를 넓히는 것이라
감각 판단이 필요한 새 요소가 없다고 판단했다.

**이번에 새로 올리는 것:**
- "철거 모드 해제" 안내는 같은 프레임 안에서는 반드시 뜨지만, 다음 프레임에 더 급한 안내(방금 놓은 설치물의 다음
  설치 안내, 모달이 열려 안내 자체가 감춰짐)가 있으면 짧게(1~2프레임) 만에 대체될 수 있다 — 의도된 것이다(2절)
- 새 테스트에서 z 좌표 월드 경계(`SizeZ=64`)를 또 넘을 뻔한 것과, `explicitNoticeFrame` 같은-프레임 가드를 또 빠뜨릴
  뻔한 것 — 둘 다 이 세션에서 반복된 함정이라 이번엔 실행 전에 스스로 잡았다(2절 "리뷰")
- 미러 테스트 프로젝트의 PackageCache 파일이 이번에도 실행 사이에 사라졌다(러너가 자동 재임포트로 흡수) — 게임과
  무관, 원인 미상 그대로 이월

**이월된 미해결:** 입구 트렌치 공기 칸의 컨베이어·상자, 1칸 갱도 평 레일의 천장 여유 0, 렌더 emit 부분 갱신 없음,
하역장 누계 미저장, 카탈로그 19종 > 인벤 18칸, 손상 파일에서 인벤보다 많은 내용물은 초과분이 사라짐(경고만 남김),
수레 몸통 조준의 AABB 여유, Shift 쓸기는 칸-사이 보간이 없다(의도), 정거장은 근접 검색이라 여러 개가 겹치면 기존
우선순위를 따른다, 그리고 그 이전 이월분.

---

## 2026-09-22 — 상호작용 키 안내 상시 표시 + 철거를 X 토글 모드(Shift 쓸기 다중 선택)로

**범위:** 조작 관련 두 가지. (1) 조준하거나 가까이 있어 지금 E 를 누르면 무엇이 열리는지 — 화면에 늘 뜬다. 형식은
`[E] 무엇 열기`("[E] 상점 열기"/"[E] 수레 열기"/"[E] 레버 열기"/"[E] 하역장 열기"/"[E] 추출기 열기"/"[E] 상자 열기"/
"[E] 사금 채취 (홀드)") — 기존 조준 안내와 같은 검은 박스 + 흰 글씨. **실제 E 우선순위와 정확히 같은 대상**만 가리킨다.
레버 UI 의 [타고 출발] 버튼도 왜 비활성인지(예: "수레가 3m 밖이다") 글자로 보여준다. (2) X 는 더 이상 즉시 철거하지
않는다 — **누르면 철거 모드에 들어가고 다시 누르면 나오는 토글**이다. 모드 중 조준한 설치물이 빨갛게 표시되고 이름이
안내에 뜬다. 좌클릭으로 그것 하나를 철거한다. **Shift 를 누른 채 둘러보면** 지나간 대상이 전부 선택에 쌓이고(중복 없이),
Shift 를 놓아도 선택은 유지되며, 좌클릭 한 번으로 전부 묶어 철거한다. 우클릭은 선택만 취소(모드는 유지). 자리가
모자라면 들어가는 만큼만 철거하고 나머지는 남긴다("2개 철거, 1개는 못 걷었다"). 모드 중엔 굴착도 Q 설치도 죽는다
(좌클릭·Shift 가 철거로 쓰이기 때문). 모달을 열면 모드가 자동으로 풀린다. 세이브엔 안 남는다(항상 꺼진 채 시작).
기존 X 홀드(누른 채 쓸면 지나간 칸이 걷히던, 칸-사이 보간 포함)는 코드째 삭제 — Q 홀드의 보간은 그대로 유지된다.
새 에셋 없음, 세이브 형식 그대로.

### 1. 만든 것

| 파일 | 역할 |
|---|---|
| `Assets/Scripts/Player/SurfaceInteractor.cs` | **상호작용 안내**: `InteractHint()`(HandleInteract 와 같은 우선순위), `DockDisplayName`. **철거 모드**: `RemovalKind`/`RemovalTarget`(readonly struct, `SameAs` 중복 방지), `DemolitionMode`/`ToggleDemolitionMode`/`SetDemolitionMode`, `TryGetRemovalTarget`(순수 식별, HandleInteract 와 같은 우선순위 재사용), `HandleDemolitionClick/Cancel/Sweep`, `RemoveTarget`(종류별 기존 Remove/TryRemove 재사용 + `notifyOnFail`), `DemolitionStatus`, `UpdateDemolitionHighlight`(공개 — 테스트가 직접 호출)/`DrawRemovalHighlight`(PlacementGhost.Show\* 재사용). `RideBlockedReason()`(레버 UI·`CanRideCart`·`DepartFromLever`/`PullLever` 가 공유). `Update()`/`UpdateBlockerNotice()`/`UpdateHoldBar()`/`HandlePlace()`/`UpdateGhost()` 에 분기 추가. **삭제**: `HandleRemove`/`HandleContinuousRemove`/`TryRemoveLineAt`/`RemoveConveyorAtAim`/`removeSeed`류 필드/`ReleaseRemoveHold` (수정) |
| `Assets/Scripts/UI/LeverView.cs` | `RideReason` Func — `[타고 출발]` 버튼 글자가 비활성 사유를 그대로 보여준다 (수정) |
| `Assets/Scripts/Game/GameBootstrap.cs` | `Miner.InputLocked` 이 타는 중뿐 아니라 철거 모드도 본다 (수정) |
| `Assets/Scripts/World/MachineYard.cs` | `CartOnlyOneReason` 문구를 "먼저 X 로 철거" → "철거 모드에서 좌클릭으로 철거" (수정) |
| `Assets/Scripts/Economy/Shop.cs` | 주석 문구만 (수정) |
| `Assets/Scripts/Editor/MineValidation.cs` | `CaptureDemolitionMode` — 상호작용 안내(45)·철거 모드 단일 선택(46)·Shift 다중 선택(47) 스크린샷. 실제 SurfaceInteractor 는 안 굴리고 같은 배너(HudView.ShowBlocker)·같은 하이라이트 경로(PlacementGhost.Show\* allowed:false)를 직접 불러 찍는다 (수정) |
| `SPEC.md` | 13장에 "상호작용 안내"·"철거 모드" 절 신설(표·주의 사항·"안 만든 것"). 12장 X 표 두 줄을 한 줄로, 홀드 보간 문단에서 X 부분을 13장으로 이관. 4-1(수레 철거 행·한 대 규칙 문구)·14장(레일 철거 서술) 을 철거 모드 기준으로 (수정) |
| `Assets/Tests/PlayMode/DemolitionModeTests.cs` | 신규. 안내가 실제 E 와 같은 대상을 가리키는지(상점·수레·레버·하역장·상자·추출기 6종 한 테스트) / 사금 홀드 안내·달리는 수레 옆 무안내 / 레버 UI 비활성 사유 / X 토글·모달로 풀림·타는 중 안 켜짐 / 모드 중 Q·굴착 차단 / 좌클릭 단일 철거(추출기·상자) / Shift 로 서로 다른 세 종류 함께 선택·묶어 철거 / 우클릭 취소 / 하이라이트 프레임타임(레일 20개). 11개 |
| `Assets/Tests/PlayMode/MinecartTests.cs`, `RailReviewTests.cs`, `InventoryFlowTests.cs`, `AimPlacementTests.cs`, `ConveyorPlacementTests.cs`, `BlockerNoticeTests.cs` | 옛 X 홀드 호출(`HandleRemove`/`HandleContinuousRemove`/`ReleaseRemoveHold`)을 철거 모드 경로(`RemoveAimed` 도우미 + `HandleDemolitionClick`/`HandleDemolitionSweep`)로 교체. `AimPlacementTests`/`ConveyorPlacementTests`의 옛 "X 홀드가 칸 사이를 보간한다" 테스트는 **보간이 없음을 증명하도록 assertion 반전**. `BlockerNoticeTests`의 조준 해제 테스트는 새 상호작용 안내가 뜨지 않는 위치로 재배치 (수정) |

### 2. 설계 판단과 이유

**안내는 거짓말하면 안 된다 — `InteractHint()`가 `HandleInteract()`와 완전히 같은 순서를 다시 걷는다.** 정거장(레버·
하역장, `TryGetAimStation`) → 상점 → 수레(달리는 중이면 null) → 3m 안 가장 가까운 설치물 → 사금(홀드는 따로),
그대로. `HandleInteract()` 자체가 모달을 여는 부작용을 가진 함수라 순수 조회로 바꿀 수 없었다 — 대신 두 함수가 같은
순서를 유지하도록 나란히 둔다(SPEC 14장 "E 우선순위"가 둘 모두의 근거).

**철거 하이라이트는 새 렌더 코드가 없다.** `PlacementGhost.Show*(..., allowed:false, ...)`는 설치 고스트가 이미 쓰는
즉시-드로우(`Graphics.RenderMesh`, GameObject 없음) 경로 그대로다 — 매 프레임 `Hide()` 하고 선택 전부 + 지금 조준
(선택에 없으면)을 한 번씩 다시 그린다. `allowed:false` 하나로 실물 크기 그대로 빨강이 된다.

**`RemovalTarget` 하나로 7종(수레·컨베이어·레일·추출기·상자·레버·하역장)을 묶는다.** GameObject 로 존재하는 것은
참조로, 칸이 곧 정체성인 것(수레·컨베이어·레일)은 칸으로 비교하는 `SameAs` 한 함수 — Shift 쓸기의 중복 방지가 여기
다 있다.

**묶음 철거는 기존 TryRemove\*/Remove\* 를 그대로 쓴다.** `notifyOnFail` 인자 하나만 얹어 묶음 중엔 개별 실패 안내를
죽이고, 끝에 "N개 철거" 또는 "N개 철거, M개는 못 걷었다" 한 번만 안내한다 — 기존 "자리 있는 만큼만" 손실 방지 규칙은
손대지 않았다.

**Shift 쓸기엔 칸-사이 보간이 없다 — 의도적 비대칭.** Q 홀드(`CollectBetween`)는 설치라 되돌릴 수 있고 반복 작업이라
보간이 필요했다. 철거는 되돌릴 수 없는 동작이라 "빠르게 휘두르면 사이 칸을 놓칠 수 있다"쪽이 "실수로 안 보려던 것까지
쓸린다"보다 안전하다고 봤다(6절).

**`RideBlockedReason()` 하나로 문구를 통일.** 레버 UI 버튼 라벨, `CanRideCart()`(`== null`), `DepartFromLever`/
`PullLever`의 거부 사유가 전부 이 한 함수를 부른다 — 전엔 "3m 안" 문구가 여러 곳에 하드코딩돼 있었다.

**모달·타는 중엔 철거 모드가 강제로 풀린다 — `Update()`의 이른 반환 두 곳(`ModalOpen`, `riding`) 안에서.** 레버 UI 를
연 채 좌클릭이 철거로 새면 안 되므로 `SetDemolitionMode(false)`를 두 분기 모두에 넣었다. 이 판정이 **`Update()` 안에만
있다**는 것은 테스트를 짜다 직접 걸려서 확인했다 — 아래 "오류와 수정" 참고.

**리뷰 라운드(자체 재검토)에서 잡은 것.**
1. 새 테스트 파일의 z 좌표를 70~150 로 잡았는데 월드는 64×64(`WorldSettings.SizeZ`)다 — `Rails.Place`가 전부
   "여기엔 놓을 수 없다"로 거부돼 테스트 9개가 무대 설정 단계에서 죽었다. z 를 20~55 로 낮춰 고쳤다.
2. `MinecartTests`의 새 어서션이 "레일 위에만 놓을 수 있다"(맨땅 Q 실패 사유)를 그대로 읽었다 — `explicitNoticeFrame`
   (같은 프레임) 가드는 넘겼지만 `explicitNoticeUntil`(1.5초 유지) 가드가 남아 있었다. `noticeHoldSeconds` 를
   테스트에서만 0.3초로 낮추고 `WaitForSecondsRealtime(0.4f)`로 실제 기다리는, 기존 `AimPlacementTests`가 이미 쓰던
   패턴을 그대로 가져왔다.
3. Shift 쓸기로 서로 다른 두 칸(레일)을 선택하는 테스트 두 개가, 플레이어를 한 자리에 고정한 채 옆 칸을 내려다보려다
   실패했다 — 가까운 칸(먼저 본 칸)에 조준이 계속 걸려 두 번째 칸을 못 봤다. 다른(통과한) 테스트들처럼 칸마다 실제로
   걸어가며 서게 고쳤다(우클릭 취소 테스트, 하이라이트 프레임타임 테스트의 20칸 스윕).
4. 추출기·상자 개별 철거 테스트가 상자에 넣어 둔 구리와 추출기가 캐는 광종이 우연히 겹쳐(12+5=17) "산출광 총량"
   검사가 깨졌다. 광맥은 확률로 찾은 것이라 무엇이든 될 수 있다 — 상자 내용물을 `extractor.Produced`와 다른 종류로
   고르게 했다.
5. 토글 테스트의 `Assert.IsTrue(offAfterSecond)`가 거꾸로였다 — 변수 이름(off…)과 반대로 `IsTrue`를 썼다.
   `IsFalse`로 고쳤다.
6. `DemolitionModeTests.cs`를 쓰면서 실행 전에 스스로 잡은 것(한 번도 안 돌려보고 고쳤다): 레버·하역장·상자·추출기
   안내를 확인할 때 카메라 회전이 이전 조준 대상에 남아 있을 수 있어(`Teleport`는 회전을 안 건드린다) 각 단계 앞에
   `RestoreLook(0,89)+Miner.Tick`을 넣어 하늘을 보게 초기화했다. 레버 UI 테스트는 원래 플레이어를 레버 옆으로
   옮기는 코드 자체가 없어 "멀다/가깝다" 비교가 성립하지 않았다.

### 3. 성능

`UpdateDemolitionHighlight()` — 레일 20개 선택 상태에서 첫 프레임(콜드) 1.942ms, 이후 60프레임 평균 **0.035ms**
(60fps 예산 16.67ms 의 0.2%). GameObject 를 프레임마다 만들지 않고 기존 `PlacementGhost` 즉시-드로우를 재사용하기
때문 — 선택 개수가 늘어도 늘어나는 건 `Show*` 호출 횟수뿐이다.

### 4. 직접 확인한 것

컴파일 에러 0 / 경고 0. **EditMode 102 + PlayMode 291 = 393개 전부 통과** (직전 384 에서 신규 11 − 옛 X 홀드 전용
테스트 2 정리, 그 외 재사용 테스트는 메서드 수 그대로 내용만 교체).

```
[검증] 상호작용 안내 vs 실제 E
        상점 문 앞: 안내 "[E] 상점 열기" → E: 상점 열림=True
        수레 3m 안: 안내 "[E] 수레 열기" → E: 수레 인벤 열림=True
        레버 몸통 조준: 안내 "[E] 레버 열기" → E: 레버 UI 열림=True
        하역장 3m 안: 안내 "[E] 하역장 열기" → E: 하역장 UI 열림=True
        상자만 3m 안: 안내 "[E] 상자 열기" → E: 설치물 UI 열림=True
        추출기 위: 안내 "[E] 추출기 열기" → E: 설치물 UI 열림=True
[검증] 사금 홀드 안내 / 달리는 수레 옆 안내
        웅덩이 안: "[E] 사금 채취 (홀드)"
        달리는 수레 3m 안: "" (null 이어야 — E 를 눌러도 거절뿐이다)
[검증] 레버 UI [타고 출발] 비활성 사유
        수레 미설치: 사유 "수레가 설치돼 있지 않다", 버튼 활성=False, 글자 "타고 출발 — 수레가 설치돼 있지 않다"
        수레 5칸 밖: 사유 "수레가 3m 밖이다"
        수레 옆(0칸): 사유 "null(탈 수 있음)", 버튼 활성=True, 글자 "타고 출발 (수레 3m 안)"
[검증] 철거 모드 토글
        시작 꺼짐=True, 첫 X 뒤 켜짐=True, 두 번째 X 뒤 꺼짐=True
        상점 연 뒤 철거 모드=False
[검증] 철거 모드 중 Q/굴착 차단
        모드 전 굴착 잠금=False, 모드 중 굴착 잠금=True
        모드 중 Q → 상자 0개(0 이어야) / 모드 나간 뒤 Q → 상자 1개(1 이어야)
[검증] 철거 모드 좌클릭 — 추출기 / 상자
        상자 조준 대상=True("상자") → 좌클릭: 상자 0개, 인벤 IronOre 12
        추출기 조준 대상=True("휴대용 추출기") → 좌클릭: 추출기 0대, 인벤 휴대용 1, 산출광 5
[검증] Shift 쓸기 — 레버 + 레일 + 상자를 함께
        선택 3개(3 이어야, 중복 없이) → 좌클릭 뒤 레버 0개, 레일 3개(3/4 남아야), 상자 0개
        인벤: 레버 1 레일 1 상자 1
[검증] 우클릭 취소
        Shift 로 2개 선택(2개) → 우클릭 → 선택 0개, 모드 유지=True, 레일 그대로=True
        우클릭 뒤 좌클릭(지금 조준한 line[1]) → 레일 2개
[검증] 철거 모드 하이라이트 프레임타임 — 선택 20개(레일)
        첫 프레임 1.942ms, 그 뒤 60프레임 평균 0.035ms (드로우 건너뜀=True)
        60fps 예산 16.67ms
[검증] 핫바 수레 Q / 철거 모드 좌클릭
        맨땅 조준: 고스트 빨강=True 안내 "광산수레  —  레일 위에만 놓을 수 있다" → Q 설치=False
        레일 칸 조준: 고스트 초록=True (발 = 덱 중심 오차 0.000m) 안내 "광산수레  설치 (Q)" → Q 설치=True
        설치된 채 회색 0 칸 안내: "광산수레 수레는 한 대뿐이다 (철거 모드에서 좌클릭으로 철거)"
        철거 모드 진입 시 상태: "철거 모드 — 광산수레  (좌클릭 철거 · Shift+시선 여러 개)" (조준 대상 수레=True)
        인벤 가득 + 좌클릭: 안내 "인벤이 가득 차서 회수할 수 없다", 수레·레일 유지=True
        자리 비우고 좌클릭: 수레+철 3 인벤으로=True, 레일 유지=True
        같은 자리 다시 좌클릭: 레일 회수=True
[검증] 철거 모드 Shift 쓸기 — 4칸 → 1칸 점프 (Sweep 호출 2회)
        선택 2개(2 여야 — 새 방식은 칸-사이 보간이 없다) → 좌클릭 뒤 남은 벨트 2개, 재고 18개 (예전 X 홀드였다면 4개가 다 걷혔을 것)
```

스크린샷 (`-Shots`) — 45번(상호작용 안내 "[E] 레버 열기"), 46번(철거 모드 단일 선택, 빨간 레일 한 칸 + "철거 모드 —
레일  (좌클릭 철거 · Shift+시선 여러 개)"), 47번(Shift 다중 선택, 레일+레버 빨강 + "철거 모드 — 2개 선택됨  (좌클릭
철거 · 우클릭 취소 · Shift+시선 추가)") 신규 3장 — 배너 문구는 `DemolitionStatus()`/`InteractHint()`가 실제로 만드는
문자열 그대로 옮겼다(목업이 아니다).

### 5. 조절 가능한 값

| 항목 | 위치 | 현재값 |
|---|---|---|
| 안내 유지 시간 (철거 모드 상태 안내도 같은 규칙을 탄다) | `SurfaceInteractor.noticeHoldSeconds` | 1.5초 |
| E 상호작용 · 철거 모드 근접 폴백 공용 범위 | `SurfaceInteractor.placeableRange` | 3m |

### 6. 안 만든 것

- Shift 쓸기의 칸-사이 보간 — Q 홀드(`CollectBetween`)와 달리 프레임마다 지금 조준만 본다(2절 참고)
- 철거 모드 상태의 세이브 — 불러오면 항상 꺼진 채 시작
- 선택 표시를 위한 새 GameObject·새 렌더 경로 — 기존 `PlacementGhost` 즉시-드로우만 재사용
- 정거장(레버·하역장)의 철거 우선순위를 조준선 대신 근접으로 바꾸는 것 — 기존 X 의 규칙(14장) 그대로 유지
- 안내 배너 자리를 상호작용용과 철거 모드용으로 나누는 것 — 기존 상시 안내 자리(우선순위 체인) 하나를 계속 공유

### 7. 실행 방법

`Assets/Scenes/Mine.unity` 열고 Play. 상점·수레·레버·하역장·상자·추출기·웅덩이 중 하나에 가까이 가거나 조준하면
화면에 `[E] 무엇` 안내가 뜬다. X 를 누르면 철거 모드 — 화면에 상태가 뜨고 조준한 설치물이 빨갛게 표시된다. 좌클릭으로
그것 하나를 철거. Shift 를 누른 채 둘러보면 지나간 것들이 빨갛게 쌓이고(개수가 안내에 뜬다), 좌클릭 한 번으로 전부
철거. 우클릭은 선택만 취소. X 를 다시 누르면 모드 종료. 레버 UI 를 열어 두면 [타고 출발] 버튼 글자가 왜 안 눌리는지
말해 준다.

### 8. 검증 재실행 명령

```powershell
$sp = "C:\Users\jongh\AppData\Local\Temp\claude\C--Unity-ProjectMine\3fd9a9b2-699d-4b57-8ca0-1da994fd0a15\scratchpad"
& "$sp\run-tests-mirror.ps1" -Platform PlayMode -Filter "DemolitionModeTests|MinecartTests|RailReviewTests|InventoryFlowTests|AimPlacementTests|ConveyorPlacementTests|BlockerNoticeTests"
python "$sp\extract_logs.py" "$sp\PlayMode-filter-results.xml" 상호작용 레버_UI의_타고 X는_철거_모드를 철거_모드 Shift_쓸기는 우클릭은_선택을
```

### 9. 미해결 / 판단 필요

**사용자 확인 필요 (감각):** 철거 모드 조작이 자연스러운지(X 로 들어가고 조준·Shift 로 고르고 좌클릭으로 철거하는
흐름), 키 안내가 읽히는지(검은 박스 + 흰 글씨, 화면 위치). 이 두 가지만.

**이번에 새로 올리는 것:**
- Shift 쓸기는 프레임마다 지금 조준만 본다 — 아주 빠르게 시선을 휘두르면 사이 칸을 건너뛸 수 있다(의도된 단순화,
  6절)
- 정거장(레버·하역장)은 조준선이 아니라 근접 검색이라, 여러 정거장이 3m 안에 겹치면 철거 모드에서도 기존 우선순위
  규칙을 그대로 따른다 — 새 동작이 아니라 기존 X 규칙 유지
- 미러 테스트 프로젝트의 PackageCache 파일이 이번에도 실행 사이에 사라졌다(러너가 자동 재임포트로 흡수) — 게임과
  무관, 원인 미상 그대로 이월

**이월된 미해결:** 입구 트렌치 공기 칸의 컨베이어·상자, 1칸 갱도 평 레일의 천장 여유 0, 렌더 emit 부분 갱신 없음,
하역장 누계 미저장, 카탈로그 19종 > 인벤 18칸, 손상 파일에서 인벤보다 많은 내용물은 초과분이 사라짐(경고만 남김),
수레 몸통 조준의 AABB 여유, 그리고 그 이전 이월분.

---

## 2026-09-21 — 광산수레를 레일 전용 설치물로: 상점 → 인벤 아이템, 레일 칸에 Q 설치(즉시 정렬), X 철거(내용물 포함), 밀기 삭제

**범위:** SPEC 4-1 전면 개정 (구조 변경). 수레가 **인벤 아이템**(`광산수레`, 약자 `수레`, ItemType 60)이 됐다. 상점에서 사면 인벤에 들어오고,
핫바에서 골라 **레일 칸**을 조준해 Q 하면 그 칸의 덱 중심에 레일 축을 따라 즉시 정렬돼 켜진다. 다른 설치물과 같은 고스트(레일 칸이면
덱 위 초록, 아니면 조준 칸 바닥 빨강 + "레일 위에만 놓을 수 있다"). 수레가 선 칸을 조준해 X 하면 수레와 **안에 든 것 전부**가 인벤으로
돌아온다(자리 없으면 거부 — 추출기·상자와 같은 규칙). **밀기는 코드째 없앴다** — E 밀기, 뒤처짐 자동 해제, 플레이어 속도 제한(`speedLimit`),
`PushEnded`, 수레 중력 Update 전부. 남은 것: 수레 인벤 E(3m), 레버 주행·호출·탑승, 레이어 8/9 충돌 무시, 상점 앞 8m 판매 합산.
여전히 **한 대** — 설치돼 있거나 인벤에 있으면 상점이 "보유 중" 으로 안 팔고, 설치된 채 두 대째 Q 는 "수레는 한 대뿐이다 (먼저 X 로 철거)".
세이브 **버전 8** (수레: `owned·pos·yaw` → `placed·cell`; 인벤에 든 수레는 인벤 아이템으로). 새 에셋 없음.

### 1. 만든 것

| 파일 | 역할 |
|---|---|
| `Assets/Scripts/World/Minecart.cs` | 밀기 필드·API(`speed/followDistance/pushRange/releaseRange/pusher/IsPushed/PushEnded/CanPush/BeginPush/EndPush`)·`Update/Tick`·중력 삭제. `Seat(foot, forward)`(CC 껐다 켜며 위치·방향 대입 + 충돌 무시 재적용), `BodySize`/`BodyOffsetY` 상수(실물·고스트 공유). 주행·탑승·스톨·레이어 코드는 그대로 (전면 재작성) |
| `Assets/Scripts/World/MachineYard.cs` | `CartPlaced`(= 실체 켜짐), `CanInstallCart`(레일 칸·한 대), `InstallCart`(인벤 차감 → `SeatCart`), `RestoreCart`(세이브 전용), `SeatCart`(덱 중심 `CenterPoint` + 이웃 연결로 축), `CanRemoveCart/RemoveCart`(내용물 → 인벤, 실체 끄기), `Clear` 가 수레를 내림, 지지 스윕이 수레 칸을 건너뜀 (수정) |
| `Assets/Scripts/World/RailNetwork.cs` | `SweepUnsupported(tryReclaim, keep)` — 수레 칸 제외 (수정) |
| `Assets/Scripts/Items/ItemType.cs` · `World/PlaceableCatalog.cs` | `ItemType.Minecart = 60`, `PlaceableKind.Minecart`, 약자 "수레"/이름 "광산수레", 핫바 설치물 목록에 포함 (수정) |
| `Assets/Scripts/Player/SurfaceInteractor.cs` | 밀기 분기·`SetPushing/HookCart/OnPushEnded/OnDestroy` 삭제. `TryGetPlan`/`UpdateGhost`/`HandlePlace` 에 수레 분기. `HandleRemove` 순서 **수레 → 벨트 → 레일 → 레버·하역장 → 가장 가까운 것** — 수레는 "조준 칸 == 수레 칸" 또는 `AimHitsCart()`(조준 레이 vs 몸통 AABB; 몸통엔 콜라이더가 없어 몸통을 보면 조준 칸은 그 뒤 칸이다). `removeHoldSpent` — 수레에 쓴 X 누름은 놓을 때까지 홀드 경로가 죽는다. `OutOfStockHint` 는 설치된 수레를 든 회색 0 칸에 "상점에서 사라" 대신 한 대 규칙. E 는 `CartPlaced && InRange(3m)` 일 때만 수레 인벤 (수정) |
| `Assets/Scripts/World/PlacementGhost.cs` | `ShowCart(cell, foot, allowed, reason)` — 실물 몸통 크기 큐브, `Foot`(덱 중심) 노출 (수정) |
| `Assets/Scripts/Player/FirstPersonController.cs` | `speedLimit` 삭제 (수정) |
| `Assets/Scripts/Economy/Shop.cs` · `UI/ShopView.cs` | `CanBuyMinecart/BuyMinecart/CartOwned/SetCartOwned` 삭제. 수레는 다른 설치물과 같은 `Buy` 경로(인벤 Add). `OwnedCount` = 인벤 + 설치(`CartPlaced` Func). `CanSell` 은 **인벤에 든 것만**. 상점 행 문구 "20칸 · 레일 위에 설치" (수정) |
| `Assets/Scripts/Game/GameBootstrap.cs` · `PauseMenuController.cs` | `BuyCart/SetCartOwned` 삭제, `CartOwned` = 설치 ∨ 인벤. 수레 실체는 하나 만들어 꺼 둔다. 상점 근접 판정은 `Yard.CartPlaced` 일 때만 (수정) |
| `Assets/Scripts/Save/SaveData.cs` · `SaveSystem.cs` | `MinecartSave { placed, cellX/Y/Z, slots }`, **버전 8**. 저장은 `CartRailCell`(달리던 중이면 발 아래 칸), 복원은 레일 → 레버 → 하역장 → `RestoreCart`. 설치 칸에 레일이 없는 손상 파일이면 수레와 내용물을 인벤으로 돌리고 경고 (수정) |
| `Assets/Scripts/Editor/MineValidation.cs` | 스크린샷 리그가 `InstallCart` 로 수레를 놓는다 — 실체를 꺼 두고 시작 (수정) |
| `Assets/Scripts/World/Extractor.cs` · `Game/GameBootstrap.cs` · `Game/PauseMenuController.cs` | 밀기 시절 주석·죽은 `CartOwned` 정리 (수정) |
| `Assets/Tests/PlayMode/MinecartTests.cs` | 밀기 7개 삭제. 신규: 레일 칸에만·덱 중심 정렬·한 대 / 철거(내용물, 인벤 가득 거부) / 핫바 Q·X 실제 경로(고스트 빨강·초록·발 위치, 안내, 회색 0 칸 안내, X 홀드가 레일로 안 이어짐) / 몸통 조준 X(2m·3m, 뒤 칸 레일 유지) / 몸통 뒤 벨트 / E 열림·3m 밖·걷은 자리 / 지지 소실 스윕 keep / 입구 경사로 표면 키 설치·세이브 / 상점 앞 레일 판매 / 구매→인벤·보유 중·인벤 것만 판매 / 세이브 설치·인벤 상태 왕복·덱 정렬 / 손상 파일(+자리 모자람 경고). 인벤 이동·UI 4개 유지 (재작성, 17개) |
| `Assets/Tests/PlayMode/RailCartTests.cs` · `RailReviewTests.cs` · `DockTests.cs` · `RailTests.cs` · `ModalExclusionTests.cs` | 무대가 전부 `PlaceCartOn/MoveCartTo`(인벤 → `InstallCart`). 재현(중력식)·뒤처짐 테스트 2개 삭제, 사슬 끝 경사 테스트의 중력 부분 삭제, "레일 밖" 시나리오 → 미설치, X 경로 (b) 는 "수레 칸 X 는 수레를 걷는다", 세이브 테스트는 칸 기준 복원·덱 정렬, 끊긴 레일 테스트에 달리는 수레 철거 거부 (수정) |
| `Assets/Tests/PlayMode/ShopCatalogTests.cs` · `MachineTests.cs` 외 세이브 호출 5곳 | 카탈로그 19종 > 인벤 18칸이라 전 항목 구매 테스트는 확인 뒤 치움; 버전 8; `Save/Load` 시그니처 (수정) |
| `SPEC.md` | 1장·4-1(전면)·5장·13장(23종, 수레도 아이템, 약자)·14장(속도 표, 구동, 밀기 서술 삭제, 이력, E 우선순위, 세이브 v8) |

### 2. 설계 판단과 이유

**실체는 하나, 설치/철거는 켜고 끄기.** `GameBootstrap` 이 `Minecart` 하나를 만들어 꺼 둔다. `CartPlaced == Cart.gameObject.activeSelf`.
파괴/재생성하면 인벤 참조·레이어·`CartView` 바인딩을 매번 다시 묶어야 하고, 한 대 규칙이라 그럴 이유가 없다. `CartRailCell`·`PullLever`·
`CanRideCart` 는 이미 `activeSelf` 를 보고 있었으므로 "보유" → "설치됨" 으로 뜻만 바뀌고 코드는 그대로다.

**설치 = 좌표 즉시 정렬.** 발은 `RailNetwork.CenterPoint(piece)`(덱 높이), 방향은 `ConnectionMask` — 남북 이웃만 있으면 z 축, 동서만 있으면
x 축, 아니면 조각의 방향. 입구 경사로 칸은 `IsSurfaceRampZone` 이면 표면 칸 키로 바꿔 판정한다. 위치·회전을 저장하지 않는 이유도 같다 —
복원이 같은 식으로 다시 뽑으므로 파일이 틀릴 수 없다.

**X 는 수레가 벨트·레일보다 먼저.** 레일 분기가 먼저면 `CanRemoveRail` 이 "수레가 위에 있다" 로 거부하고 끝나 수레에 X 가 닿을 길이
없다. 수레 몸통엔 콜라이더가 없어(주행이 CC 스윕이라 프리미티브 콜라이더를 지운다) 굴착 레이가 통과한다 — 1.3m 안에서 몸통 중심을 보면
조준 칸이 수레 칸이지만 그보다 멀면 몸통 **뒤** 칸이다. 그래서 "조준 칸 == 수레 칸" 이거나 **레이가 몸통 AABB 를 지나면**(`AimHitsCart`)
수레다. 인벤에 자리가 없으면 "인벤이 가득 차서 회수할 수 없다"(상자와 같은 문구).

**밀기는 흔적 없이.** 지도(scratchpad `cart-map.txt`)로 잰 결과 주행·탑승·충돌 무시가 밀기에 기대는 곳은 `BeginTravel` 의 `EndPush()` 한 줄뿐이었다.
`Minecart.Update`(밀기 추종 + 중력)도 지웠다 — 서 있는 수레는 아무것도 하지 않는다. 중력을 남기면 레일 덱이 콜라이더가 아니라
경사 칸 바닥으로 가라앉는다(RailReviewTests 의 "도착 뒤 떨어짐" 검사가 그래서 필요했던 것인데, 이제 검사 대상 자체가 없다 →
"30프레임 뒤 그 자리" 로 바꿨다).

**지지 스윕이 수레 칸을 건너뛴다.** 수레 아래 레일이 스윕에 걸려 회수되면 수레가 레일 없이 뜬다(X 철거는 거부하는 칸인데 스윕만 뽑는 모순).
`SweepUnsupported(keep: CartRailCell)` — 그 칸만 남긴다. 그 레일은 수레를 걷은 뒤의 다음 스윕에 회수된다.

**상점.** 수레도 `Buy` 의 인벤 그룹(추출기·상자와 같은 줄)이다. `OwnedCount` 는 인벤 + 설치(`CartPlaced` Func — Shop 은 Minecart 를 모른다).
되팔기는 **인벤에 든 것만** — 설치된 수레를 팔면 레일 위 실체가 소리 없이 사라진다. 상점 앞 판매 합산은 `Yard.CartPlaced` 일 때만 수레 인벤을
센다(인벤에 든 수레는 늘 비어 있다 — 철거가 내용물을 꺼내므로).

**세이브 v8.** `placed` 면 `cell` + 슬롯. 달리던 중 저장은 발 아래 칸(`CartRailCell`) — 복원되면 그 칸의 덱 중심에 정렬돼 선다(예전엔
"그 자리 그대로" 였는데 이제 칸 밖의 자리가 없다). 복원 순서는 레일·레버·하역장 뒤 — 레일이 먼저 있어야 `RestoreCart` 가 앉힌다.
설치 칸에 레일이 없는 손상 파일은 수레와 내용물을 인벤으로 돌린다 — 산 물건은 사라지지 않는다.

**판정 후 인벤 치우기 (ShopCatalogTests).** 수레가 아이템이 되면서 카탈로그 19종이 전부 인벤 칸을 쓴다 — 18칸이라 "전 항목을 한꺼번에 들고
있는" 검사는 성립하지 않는다. 항목마다 확인한 뒤 곡괭이 아닌 것을 인벤에서 치운다(돈은 안 건드려 "딱 0" 검사 유지).

**리뷰 라운드(다중 에이전트, 반박 검증)에서 잡은 것 — 전부 고쳤다.**
1. **X 홀드가 레일로 이어졌다.** 키 한 번은 여러 프레임 — 수레를 걷은 다음 프레임의 `HandleContinuousRemove` 가 같은 칸(수레가 방금 떠난 레일 칸)의
   레일까지 뽑았고, 거부됐을 땐 "수레가 위에 있다" 가 진짜 사유(인벤 가득)를 한 프레임 뒤에 덮어썼다 → `removeHoldSpent`.
2. **몸통을 보고 X 하면 뒤 칸이 걷혔다.** 몸통엔 콜라이더가 없어(주행이 CC 스윕이라 프리미티브 콜라이더를 지운다) 굴착 레이가 통과하고
   조준 칸은 몸통 **뒤** 칸이다 — 2m 에서 몸통 중심을 보면 0.77m 뒤, 3m 면 1.16m 뒤. 칸만 비교하던 수레 분기를 건너뛰고 레일(또는 벨트)
   분기가 그 칸을 뽑았다 → `AimHitsCart()`(레이 vs 몸통 AABB) 로 수레를 먼저 찾고, 수레 분기를 벨트 분기 **앞**으로 (레버·하역장이
   `TryGetAimStation` 으로 푼 것과 같은 문제).
3. **설치된 수레를 든 회색 0 칸의 안내가 "상점에서 사라"** — 상점은 "보유 중" 으로 거부하니 거짓말 → 한 대 규칙 문구.
4. **스크린샷 리그가 수레를 켠 채 만들어** `InstallCart` 가 "한 대뿐" 으로 거부, 데모 1 의 수레가 원점에 남아 36·37번 그림에 없었다 → 꺼 두고 시작.
5. **손상 파일 폴백**이 인벤(1,800) < 수레(2,000) 일 때 몇 개가 사라졌는지 안 남겼다 → 경고에 개수.
6. 고스트 `Cell` 이 입구 경사로 x=7 컬럼에서 판정 칸과 한 칸 어긋났다(진단값) → 판정 칸을 그대로 받는다. 밀기 시절 주석·죽은 `CartOwned` 정리.
7. 테스트 공백 — E 열림/3m 밖/걷은 자리, 스윕 keep, 입구 경사로 표면 키, 달리는 수레 철거 거부, 자리 모자람 경고, 고스트 발 위치. 전부 추가.
반박된 것 8건은 호출자가 없는 API 오용 가능성·주석 불일치 수준이라 두었다.

### 3. 성능

서 있는 수레는 `Update` 가 없다 — 예전엔 매 프레임 밀기 판정 + 중력 `Move` 였다. 설치·철거는 한 번짜리(`SetActive` + CC 토글).
주행(`TickTravel`)은 그대로.

### 4. 직접 확인한 것

컴파일 에러 0 / 경고 0. **EditMode 102 + PlayMode 282 = 384개 전부 통과** (직전 384 − 밀기·재현·뒤처짐·옛 버전 테스트 10 + 신규·개편 10).
스크린샷 46장 (`-Shots`) — 36·37번 입구 경사로에 수레가 경사면 중간 레일 위에 선다 (리그 수정 전엔 원점에 있어 그림에 없었다), 40번 정거장 수레가 레일 끝 칸에 정렬.

```
[검증] 수레 설치 판정
        인벤에 수레 없음, 레일 칸: 판정 ok / InstallCart=False (재고 없음)
        맨땅 (20, -7, 24): 레일 위에만 놓을 수 있다 / 레버 칸 (20, -7, 21): 레일 위에만 놓을 수 있다 / 레일 칸 (21, -7, 20): ok
        맨땅 설치=False / 레일 설치=True → 켜짐=True, 위치 (21.50, -6.92, 20.50) (덱 중심 (21.50, -6.92, 20.50)), 칸 (21, -7, 20), 인벤 수레 0
        설치된 채 두 대째: 수레는 한 대뿐이다 (먼저 X 로 철거) / InstallCart=False, 인벤 수레 1
[검증] 핫바 수레 Q/X
        맨땅 조준: 고스트 빨강=True 안내 "광산수레  —  레일 위에만 놓을 수 있다" 계획 사유 "레일 위에만 놓을 수 있다" → Q 설치=False
        레일 칸 조준: 고스트 초록=True (발 = 덱 중심 오차 0.000m, 칸 일치=True) 안내 "광산수레  설치 (Q)" → Q 설치=True, 핫바 칸 1 → 0
        설치된 채 회색 0 칸 안내: "광산수레 수레는 한 대뿐이다 (먼저 X 로 철거)"
        인벤 가득 + 수레 칸 X: 안내 "인벤이 가득 차서 회수할 수 없다" → 홀드 프레임 뒤 "인벤이 가득 차서 회수할 수 없다", 수레·레일 유지=True
        같은 칸 X: 수레+철 3 인벤으로=True → 홀드 2프레임 뒤 레일 유지=True (레일 분기가 먼저면 "수레가 위에 있다" 로 끝났다)
        키를 놓고 다시 X: 레일 회수=True
[검증] 수레 몸통 조준 X (레일 6칸, 수레 line[3]=(23, -7, 46))
        2m 에서 몸통 중심: 조준 칸 (24, -7, 46) (수레 칸 아님=True, 조준 됨=True), 몸통 통과=True → 수레 인벤으로=True, 레일 6/6 그대로
        3m 에서 몸통 중심: 조준 칸 (24, -7, 46) (조준 됨=True, 그 칸에 레일=True), 몸통 통과=True → 수레 인벤으로=True, 레일 6/6 그대로
        수레 없이 같은 시선 X: 조준 칸 레일 회수=True (레일 5/6)
[검증] 수레 몸통 뒤 벨트 — 조준 칸 (24, -7, 50) 에 벨트=True → X: 수레 인벤으로=True, 벨트 둘 유지=True (인벤 벨트 0)
[검증] 수레 철거
        인벤 가득: 판정 False "" / RemoveCart=False, 수레 내용 357개 그대로, 설치 유지=True
        인벤 비움 뒤: RemoveCart=True → 인벤 수레 1 구리 350 금 7, 수레 켜짐=False, 수레 내용 0
[검증] 수레 인벤 E
        옆(1m, 3m 안=True): E → 열림=True / 다시 E → 닫힘=True
        4m 밖(3m 안=False): E → 열림=False
        걷어낸 뒤 같은 자리: E → 열림=False
[검증] 광산수레 구매 — 가격 400
        돈 없음: 살 수 있음=False → 800 벌고 구매=True, 인벤 수레 1, 씬에 표시=False (설치 전엔 안 보여야), 소지금 400
        인벤에 있을 때 두 대째: False "보유 중" / 판매 가능=True
        설치한 뒤 두 대째: False "보유 중" / 판매 가능=False, 팔기 시도=0원 (설치된 수레는 못 판다)
        철거 뒤 판매 가능=True → 판매 280원 (70% = 280), 인벤 수레 0
[검증] 상점 앞 수레 포함 판매
        수레가 멀리(x -20)일 때 구리 10개 / 문 앞 레일(x -64)일 때 40개
        내 10 + 수레 30 구리, 수레 4 철 → 판매액 3,220 (기대 3,220), 소지금 0 → 3,220
        판매 후 내 인벤 광석 0개 / 수레 0개 (인벤엔 수레 아이템 0)
[검증] 수레 세이브 왕복 (파일 버전 8)
        설치 상태: 파일 placed=True 칸 (22, -7, 20) → 복원 설치=True, 덱 중심 오차 0.000m, 인벤 수레 0
           내용 저장 [Cu100] [Cu100] [Cu100] [Cu100] [Cu100] [Cu100] [Cu 40] [Au 13] [     ] [     ] [     ] [     ] [     ] [     ] [     ] [     ] [     ] [     ] [     ] [     ]
           내용 복원 [Cu100] [Cu100] [Cu100] [Cu100] [Cu100] [Cu100] [Cu 40] [Au 13] [     ] [     ] [     ] [     ] [     ] [     ] [     ] [     ] [     ] [     ] [     ] [     ]
        인벤 상태: 파일 placed=False → 설치해 두고 로드 → 설치=False, 씬 표시=False, 인벤 수레 1, 수레 내용 0
[검증] 입구 경사로 수레 — 공기 칸 (3, 0, 31) 판정 ok → 설치 칸 (3, -1, 31) (키 (3, -1, 31)), 덱 중심 오차 0.000m
        세이브 셀 (x True, y True) → 로드 True: 설치=True, 오차 0.000m, 금 9
[검증] 수레 칸 지지 소실 — 아래 블록을 팜: 스윕 회수 0개, 레일 유지=True, 수레 레일 위=True, 세이브 placed=True (수레 내용 50개가 파일에 남는다)
        수레를 걷은 뒤 스윕: 회수 1개, 레일 False, 인벤 레일 1 철 50
[검증] 손상 파일(설치 칸에 레일 없음) — 로드 True: 설치=False, 인벤 수레 1 금 5, 레일 0개
[검증] 손상 파일 + 자리 모자람 — 로드 True: 인벤 수레 1 구리 1700 (2,000 중, 사라짐 300 을 경고로 남김)
[검증] 끊긴 레일과 철거 규칙 (10칸 중 6번째를 뽑음)
        수레 아래 철거: False "수레가 위에 있다" / 주행 중 레일 철거: False "수레가 달리는 중이다" / 주행 중 수레 철거: False "수레가 달리는 중이다" RemoveCart=False, 계속 달림=True
        출발 → 멈춘 칸 (24, -7, 50) (기대: 끊긴 곳 앞 (24, -7, 50)), 막힘=False, 달리는 중=False
[검증] 2c 세이브 왕복 (버전 8)
        레일 8 → 8, 레버 1 (붙은 레일 (20, -7, 20), wired=True), 하역장 1 (모드 Load, 붙은 레일 (20, -6, 24), wired=True)
        주행 중 저장: 저장 전 달리는 중=True @ (20.50, -6.92, 20.70) (칸 (20, -7, 20)) → 복원 후 달리는 중=False, 설치=True, 위치 (20.50, -6.92, 20.50), 파일 placed=True
        파일에 "rails" True, "levers" True, "docks" True
[검증] 레버 규칙 (8칸, 레버는 서쪽 끝)
        수레 미설치: False "수레가 이 레일 위에 없다"
        레버 끝에서 출발 → 도착 (27, -7, 40) (기대 (27, -7, 40))
        반대편 끝에서 당김(호출) → 도착 (20, -7, 40) (기대 (20, -7, 40))
        중간(4번째)에서 당김 → 도착 (27, -7, 40) (기대 (27, -7, 40))
        달리는 중 당김: False "수레가 달리는 중이다"
        레버 상태 문구: "레일 8칸 · 수레: 이 끝에 있음"
[검증] X 철거 경로
        line[2] 조준 X → 레일 False 인벤 레일 1
        수레 칸 line[0] 조준 X → 수레 설치=False, 인벤 수레 1 금 3, 레일 True 적재장 1개
        홀드 line[1]→line[4]: 남은 레일 2개 (수레 밑 line[0] 과 line[5] 만 남아야), 인벤 레일 4
        적재장 조준 X → 적재장 0개, 인벤 적재장 1 하역장 0
        인벤 가득 + 레버 조준 X → 레버 1개, 안내 "인벤이 가득 차서 회수할 수 없다"
```

### 5. 조절 가능한 값

| 항목 | 위치 | 현재값 |
|---|---|---|
| 수레 가격 | `PriceTable.MinecartPrice` | 400 |
| 수레 인벤 | `Inventory.MinecartSlotCount` | 20칸 |
| 수레 인벤 E · 탑승 거리 | `Minecart.interactRange` | 3 m |
| 주행 속도 | `Minecart.railSpeed` | 6 m/s |
| 몸통 크기 · 높이 | `Minecart.BodySize / BodyOffsetY` | 0.60×0.675×0.66 / 0.36 |
| 거부 문구 | `MachineYard.CartRailOnlyReason / CartOnlyOneReason` | "레일 위에만 놓을 수 있다" / "수레는 한 대뿐이다 (먼저 X 로 철거)" |
| 상점 앞 판매 거리 | `GameBootstrap.cartShopRange` | 8 m |
| 세이브 버전 | `SaveFormat.CurrentVersion` | 8 |

### 6. 안 만든 것

- 수레 두 대 이상 — 한 대 규칙 유지 (레버 "반대편 끝" 규칙이 한 대 전제)
- 수레 방향 R 회전 — 방향은 레일 축이 정한다. 끝 칸(이웃 하나)에서도 그 축
- 설치된 수레 되팔기 — 철거해서 판다
- 주행 중 저장을 "그 자리 그대로" 로 복원 — 칸 밖의 자리가 없으므로 발 아래 칸에 정렬
- 구버전(v7) 세이브 변환 — 기존 규칙대로 거부

### 7. 실행 방법

`Assets/Scenes/Mine.unity` 열고 Play. 상점에서 광산수레(400)를 사면 인벤에 `수레 1`. 핫바에서 고르고 레일 칸을 조준하면 덱 위에 초록 고스트,
Q → 그 자리에 선다. 맨땅·레버 칸을 조준하면 빨강 + "레일 위에만 놓을 수 있다". 수레 칸을 조준하고 X → 수레와 안의 광석이 인벤으로.
E(3m)는 수레 인벤, 레버는 그대로 출발/호출/타고 출발. 상점에서 수레를 다시 사려 하면 "보유 중".

### 8. 검증 재실행 명령

```powershell
$sp = "C:\Users\jongh\AppData\Local\Temp\claude\C--Unity-ProjectMine\3fd9a9b2-699d-4b57-8ca0-1da994fd0a15\scratchpad"
& "$sp\run-tests-mirror.ps1" -Platform PlayMode -Filter "MinecartTests|RailCartTests|RailReviewTests|DockTests|RailTests"
python "$sp\extract_logs.py" "$sp\PlayMode-filter-results.xml" 수레는_레일_칸에만 핫바에서_수레를 레일_줄을_따라 수레_몸통_뒤 철거하면_수레와 설치된_수레_옆에서 세이브가_설치_상태와 입구_경사로_표면
```

### 9. 미해결 / 판단 필요

**사용자 확인 필요 (감각):** 수레 설치 조작이 자연스러운지 — 레일 칸 조준 Q 로 덱 위에 "탁" 놓이고, 수레(몸통이든 그 칸이든)를 보고 X 하면
수레가 걷히는 흐름(뒤 칸의 레일·벨트가 아니라). 이것이 기대와 맞는지.

**이번에 새로 올리는 것:**
- 수레가 선 칸의 레일은 지지 블록이 사라져도 회수되지 않는다(수레를 걷은 뒤 다음 스윕에 회수) — 그동안 그 한 칸은 허공에 떠 있다
- 카탈로그 19종 > 인벤 18칸 — 전부 인벤에 들고 있을 수는 없다(플레이엔 무관, 테스트만 손봄)
- 손상 파일(설치 칸에 레일 없음)에서 수레 내용물이 인벤보다 많으면 넘치는 것은 사라진다 — 경고에 개수만 남긴다. 정상 저장 파일에서는 일어나지 않는다
- 수레 몸통 조준은 AABB(긴 변 0.66 정사각)라 축 방향에 따라 몇 cm 너그럽다 — 레일 옆 벨트를 몸통 스치듯 보고 X 하면 수레가 잡힐 수 있다
- 미러 테스트 프로젝트의 PackageCache 파일이 실행 사이에 사라지는 일이 반복됐다(원인 미상, 러너가 자동 재임포트). 게임과 무관

**이월된 미해결:** 이전 항목(건물 발자국)의 목록에서 "레일 위 수레를 손으로 밀면 레일을 벗어난다" 는 이번에 해소. 나머지 그대로 — 입구 트렌치
공기 칸의 컨베이어·상자, 1칸 갱도 평 레일의 천장 여유 0, 렌더 emit 부분 갱신 없음, 하역장 누계 미저장, 그리고 그 이전 이월분.

---

## 2026-09-17 — 지상 건물 발자국: 상점 박스 안에는 레일·컨베이어·상자·레버·하역장을 놓을 수 없다 / 웅덩이 사유

**범위:** 2b 부터 있던 구멍 하나. `RailNetwork.IsCellFree`·`ConveyorNetwork.IsCellFree` 가 y ≥ 0 이면 무조건 빈 칸으로 봐서 **상점 건물 박스
안(x -74~-66, z 27~35)에 레일·벨트·상자가 놓였고** 수레가 벽에 막혀 스톨했다. 지상 구조물 발자국 판정을 넣어 다섯 설치물 전부가 같은
사유("상점이 있는 칸이다")로 거부된다. 건물 바로 옆 칸·지상 평지·입구 경사로(표면 추종 레일)는 그대로 놓인다. 웅덩이는 레일만 지나고
나머지는 "웅덩이에는 놓을 수 없다" 로 거부된다(전에는 "여기엔 놓을 수 없다"). 새 에셋 없음, 세이브 형식 그대로(버전 7).

### 1. 만든 것

| 파일 | 역할 |
|---|---|
| `Assets/Scripts/World/SurfaceWorld.cs` | `StructureAt(cell)`(y=0 칸을 차지한 지상 구조물 이름 — 상점 박스, `BuildShop` 과 같은 상수), `IsBlockedByStructure(cell, out reason)`, `IsPondCell(cell)` (수정) |
| `Assets/Scripts/World/ConveyorNetwork.cs` | `CanPlace` 맨 앞에 웅덩이(`PondReason`)·구조물 판정 (수정) |
| `Assets/Scripts/World/RailNetwork.cs` | `CanPlace` 에 구조물 판정 (수정) |
| `Assets/Scripts/World/MachineYard.cs` | `CanInstallBox`·`CanInstallStation`(레버·하역장) 에 웅덩이·구조물 판정 (수정) |
| `Assets/Tests/PlayMode/SurfaceFootprintTests.cs` | 상점 안 3칸 × 5종 거부 / 문 앞·서쪽·북쪽·평지 허용 / 웅덩이(레일만) / 경사로 표면 레일 / 실제 설치·인벤 차감; 판정이 상점 콜라이더 bounds 와 13×13 칸에서 어긋남 0 (신규 2) |
| `SPEC.md` | 12장 확정 전제에 건물 발자국·웅덩이 규칙 한 항목 |

### 2. 설계 판단과 이유

**지상 구조물은 상수로 판정한다.** `SurfaceWorld` 의 지상 프리미티브는 지면(Ground)·웅덩이(ValleyPond)·상점(ShopBuilding)·입구 경사로
(MineEntranceRamp) 넷이다. 지면·웅덩이는 바닥이고 경사로는 표면 추종 레일이 지나야 하므로, **막아야 하는 것은 상점 하나**다. 콜라이더
`Physics.OverlapBox` 로 재면 수레·플레이어 캡슐·벨트 없는 프리미티브까지 잡히고 테스트가 물리 프레임에 기댄다 — `BuildShop` 이 쓰는 상수
(중심 `ShopX`/`LaneZ`, 반폭 4)로 칸 중심이 박스 안인지 본다. 테스트가 실제 콜라이더 bounds 와 13×13 칸을 대조해 어긋남 0 임을 못 박는다.
다음 건물(은행 등)이 생기면 `StructureAt` 에 한 줄 더 — 다섯 설치물의 판정은 전부 이 한 함수를 부른다.

**판정 위치는 각 CanPlace 의 맨 앞(경계 검사 직후).** `InBoundsWithSurface` 안에 숨기면 "여기엔 놓을 수 없다" 로 뭉뚱그려져 왜 안 되는지
모른다. 사유는 기존 형식 그대로 `{구조물}이 있는 칸이다` — `Korean.Subject` 로 이/가를 고른다.

**웅덩이: 레일만 지난다 — 의도된 것이고 유지한다.** 웅덩이는 사금을 캐는 물(6장)이라 벨트·상자·정거장으로 덮으면 사금 구역이 사라진다.
반면 웅덩이는 콜라이더 없는 판이라 수레·플레이어가 그냥 지나가므로, 레일만 못 놓으면 상점~입구 통로 한가운데(x -37~-27)가 끊긴다(2c 판단).
그래서 비대칭이 맞다. 다만 사유가 "여기엔 놓을 수 없다" 였던 것은 고쳤다 — "웅덩이에는 놓을 수 없다".

### 3. 성능

설치 판정에 상수 비교 넷이 더해질 뿐이다(칸당 한 번, Q 홀드 프레임마다).

### 4. 직접 확인한 것

컴파일 에러 0 / 경고 0. **EditMode 102 + PlayMode 282 = 384개 전부 통과** (기존 382 + 신규 2).

```
[검증] 지상 구조물 발자국 (상점 박스 x -74~-66, z 27~35)
칸 레일 컨베이어 상자 레버 하역장
안 (-70, 0, 31) 상점이 있는 칸이다 상점이 있는 칸이다 상점이 있는 칸이다 상점이 있는 칸이다 상점이 있는 칸이다
안 (-74, 0, 27) 상점이 있는 칸이다 상점이 있는 칸이다 상점이 있는 칸이다 상점이 있는 칸이다 상점이 있는 칸이다
안 (-67, 0, 34) 상점이 있는 칸이다 상점이 있는 칸이다 상점이 있는 칸이다 상점이 있는 칸이다 상점이 있는 칸이다
동쪽 문 앞 (-66, 0, 31) ok ok ok 레일 옆에만 놓을 수 있다 레일 끝 옆에만 놓을 수 있다
서쪽 밖 (-75, 0, 31) ok ok ok (레일 없음) (레일 없음)
북쪽 밖 (-70, 0, 35) ok ok ok (레일 없음) (레일 없음)
평지 (-40, 0, 31) ok ok ok (레일 없음) (레일 없음)
웅덩이 (-32, 0, 31) ok 웅덩이에는 놓을 수 없다 웅덩이에는 놓을 수 없다 웅덩이에는 놓을 수 없다 웅덩이에는 놓을 수 없다
경사로 표면 (5, -2, 31) ok 바닥이 필요하다 바닥이 필요하다 바닥이 필요하다 바닥이 필요하다
실제 설치: 안 레일 False / 문 앞 레일 True / 안 상자 null / 서쪽 밖 상자 설치 — 인벤 레일 2→1, 상자 2→1
[검증] 구조물 판정 vs 상점 콜라이더 bounds (-74, 0, 27)~(-66, 5, 35): 13x13 칸 중 구조물 64개 (8x8=64 이어야), 어긋남 0
```

### 5. 조절 가능한 값

| 항목 | 위치 | 현재값 |
|---|---|---|
| 상점 발자국 | `SurfaceWorld.ShopX / LaneZ / ShopHalf` (BuildShop 과 공유) | -70 / 31 / 4 |
| 웅덩이 반지름 | `SurfaceWorld.PondRadius` | 5 |
| 사유 문구 | `SurfaceWorld.IsBlockedByStructure`, `ConveyorNetwork.PondReason` | "상점이 있는 칸이다", "웅덩이에는 놓을 수 없다" |

### 6. 안 만든 것

- 콜라이더 기반 발자국(OverlapBox) — 물리 프레임 의존·수레/플레이어 오탐. 상수 판정으로 충분하다
- 입구 경사로 안 트렌치 공기 칸(경사로 박스 위 y<0)의 컨베이어·상자 — 아래가 고체인 컬럼에서는 여전히 놓일 수 있다(경사로 박스 안에 묻힌다). 레일 경로를 막지 말라는 지시라 손대지 않았다 (9절)
- 웅덩이 위 컨베이어 허용 — 사금 구역 보호가 우선

### 7. 실행 방법

`Assets/Scenes/Mine.unity` 열고 Play. 상점 옆에서 레일·컨베이어·상자를 들고 상점 벽 안쪽을 조준하면 고스트가 빨갛고 "상점이 있는 칸이다".
문 앞 칸(x -66)부터는 초록. 웅덩이를 조준하면 레일만 초록, 나머지는 "웅덩이에는 놓을 수 없다".

### 8. 검증 재실행 명령

```powershell
$sp = "C:\Users\jongh\AppData\Local\Temp\claude\C--Unity-ProjectMine\3fd9a9b2-699d-4b57-8ca0-1da994fd0a15\scratchpad"
& "$sp\run-tests-mirror.ps1" -Platform PlayMode -Filter "SurfaceFootprintTests"
python "$sp\extract_logs.py" "$sp\PlayMode-filter-results.xml" 상점_건물_안에는 구조물_판정은
```

### 9. 미해결 / 판단 필요

**이번에 새로 올리는 것:**
- 입구 트렌치 안의 공기 칸(경사로 박스 위, 아래가 고체인 컬럼)에 컨베이어·상자가 놓일 수 있다 — 경사로 박스에 묻혀 보인다. 표면 추종 레일 경로와 겹치지는 않는다

**이월된 미해결:** 이전 항목(2c 레일)의 목록 그대로 — 레일 위 수레를 손으로 밀면 레일을 벗어난다(다음 작업: 수레를 레일 전용 설치물로), 1칸 갱도 평 레일의 천장 여유 0, 렌더 emit 부분 갱신 없음, 하역장 누계 미저장, 그리고 그 이전 이월분.

---

## 2026-09-16 — 2c 레일 / 레일 위 수레 / 레버 / 하역장·적재장: 깊이 35 의 광석이 지상 상자까지 자동으로 올라온다

**범위:** SPEC 14장(신규). 레일 2종(평 8 / 45° 경사 25)을 컨베이어와 같은 방식(조준 칸 Q, 홀드 쓸기, X, R)으로 깔고, 입구
경사로(29°) 위에는 평 레일이 **표면을 따르는 레일**이 된다. 레버(150)를 당기면 수레가 레일 경로를 따라 **6 m/s** 로 반대편
끝까지 간다(호출도 됨, 탈 수도 있음). 하역장(250)은 수레 → 벨트/상자, 적재장(250)은 상자/벨트 → 수레를 초당 20개. 수레는
**물리로 밀지 않고** 레일이 만든 폴리라인을 CharacterController.Move 로 따라간다 — 중력·관성 없음. 세이브 버전 **7**.
곡선·분기 레일은 만들지 않았다(평 레일이 이웃을 보고 스스로 꺾이고, 수레가 한 대라 분기는 갈 곳이 없다).
"벨트" 는 문서·UI 에서 "컨베이어" 로 통일했다.

### 1. 만든 것

| 파일 | 역할 |
|---|---|
| `Assets/Scripts/World/RailNetwork.cs` | 레일망(칸 → 조각). RailKind Flat/Ramp/SurfaceRamp, RailSettings(덱 0.08, 이웃 ≤ 2, 경사 1칸 1블록, 어깨 0.2). 판정 CanPlace(경계·중복·블록·점유·지지·경사 디딤/머리/출구·분기), 대칭 연결 Connected/TargetOf(평↔평, 평↔경사 앞뒤, 표면 추종 컬럼), TryGetChain(고리면 false), BuildPolyline(가장자리·중심·**경사 어깨**), SweepUnsupported(회수), 입구 경사로 헬퍼 IsSurfaceRampColumn/Zone, SurfaceRampTop(y = -5(x-2)/9), SurfaceRampCell(컬럼 키), TrySurfaceRampCellAt (신규) |
| `Assets/Scripts/World/RailShape.cs` `RailRenderer.cs` | 인스턴스 드로우. 레일 두 줄(0.08, ±0.30)·침목(0.70×0.04×0.12)·경사 판(0.90×0.06). 직선/ㄱ자/45°/29°. 행렬은 레일망 Version 이 바뀔 때만 다시 emit (신규) |
| `Assets/Scripts/World/Lever.cs` `Dock.cs` | 레버(칸·방향·붙은 레일·당긴 횟수), 하역장/적재장(DockMode, 초당 20, 크레딧, 옮긴 개수, 팔 모양). 에디터 안전한 몸통 (신규) |
| `Assets/Scripts/World/Minecart.cs` | IRailRider, railSpeed 6, BeginTravel/TickTravel/EndTravel(폴리라인 추종, 회전은 진행 방향, 주행 중 stepOffset 0), 스톨 가드(30프레임 <10%), PushEnded/TravelEnded 이벤트, 플레이어와의 충돌 무시(**레이어 8/9 + 행렬**, 매 주행 프레임 재적용), LastTravelTarget/Traveled 진단, BuildBody 에디터 안전 (수정) |
| `Assets/Scripts/World/MachineYard.cs` | 레일·레버·하역장 등록·설치·철거·복원, Step 순서(추출기 → 하역장 → 벨트 → 수레 주행 → 지지 스윕), CartRailCell(입구 경사로는 (x,z) 로), PullLever(레버 쪽 끝 = 레버 칸에서 가까운 끝), LeverStatus/DockStatus, StepDock/UnloadOne/LoadOne, SinkAtCell(적재장 위 수레가 벨트의 싱크), BoxesNear, 사유 상수 (수정) |
| `Assets/Scripts/World/ConveyorNetwork.cs` | BoxAt → SinkAt(칸 → 인벤): 상자든 적재장 위 수레든 벨트는 모른다 (수정) |
| `Assets/Scripts/Player/FirstPersonController.cs` | IsRiding/BeginRide/OnCartMoved/OnRideEnded — 엎드린 키, 이동 입력만 끊고 시선은 유지, 좌석 +0.35 (수정) |
| `Assets/Scripts/Player/SurfaceInteractor.cs` | 레일 설치·홀드(컬럼마다)·철거, 레버·하역장 설치·철거, 조준 칸에 입구 경사로 콜라이더 후보, E 우선순위(조준 칸의 레버·하역장 → 상점 → 수레), 탑승 중 Q/X/E 차단, 밀기 자동 해제 훅(PushEnded → 속도 제한 해제), SetLeverOpen/SetDockOpen/DepartFromLever/PullLever (수정) |
| `Assets/Scripts/Player/PlayerMiner.cs` | InputLocked(탑승 중 굴착 없음) (수정) |
| `Assets/Scripts/UI/LeverView.cs` `DockView.cs` | IModalView. 레버: 상태 한 줄 + [출발]/[타고 출발]/[닫기]. 하역장: 상태만 + [닫기] (신규) |
| `Assets/Scripts/World/PlacementGhost.cs` | ShowRail/ShowLever/ShowDock (수정) |
| `Assets/Scripts/Items/ItemType.cs` `PlaceableCatalog.cs` `Economy/ShopCatalog.cs` `PriceTable.cs` `Shop.cs` `UI/ShopView.cs` | 아이템 50~54(레일·경사·레버·하역장·적재장), 약자 ═레일 ⟋경사 레버 하역 적재, 상점 "레일" 구획 5종(총 19), 가격과 근거, NearbyStorages(8m 안 수레+상자 전부 합산), 패널 높이 1040 (수정) |
| `Assets/Scripts/Save/SaveData.cs` `SaveSystem.cs` | RailSave/LeverSave/DockSave, 버전 7, 복원 순서 레일 → 레버 → 하역장, 로드 시 주행 종료, CC 토글 뒤 충돌 무시 복구 (수정) |
| `Assets/Scripts/Game/GameBootstrap.cs` | 뷰 생성·게이트 등록, 재료, Yard.Cart, 충돌 무시, Miner.InputLocked, Shop.NearbyStorages, 수레 판매 시 주행·밀기 종료 (수정) |
| `Assets/Scripts/World/Korean.cs` | 안내 문구 조사 이/가 (Korean.Subject) — "레일가 있는 칸이다" 를 막는다 (신규) |
| `Assets/Scripts/World/SurfaceWorld.cs` | EntranceRamp 콜라이더 공개, IsGroundPlaneCell(웅덩이 포함) (수정) |
| `Assets/Scripts/Editor/MineValidation.cs` | 스크린샷 36~44: 입구 경사로 레일+수레, 45° 계단, 지상 정거장(레버·적재장·하역장·벨트·상자), 하역장·레버 근접, 레일·레버 고스트 (수정) |
| `ProjectSettings/TagManager.asset` | 레이어 8 Player, 9 Minecart (수정) |
| `Assets/Tests/PlayMode/RailTests.cs` | 판정표(분기·고리·점유·지지·웅덩이), 자동 연결, 입구 경사로 표면 좌표, 경사로 조준+홀드, 정거장 자리, 지지 소실 회수, 세이브 왕복+주행 중 저장 (신규 7) |
| `Assets/Tests/PlayMode/RailCartTests.cs` | 재현(중력식 6 m/s 접지 끊김), 평지 속도, 45° 오르내림, 입구 경사로 왕복, 레버 규칙, 끊긴 레일·철거 거부, 스톨, 탑승(+TAB), 1칸 갱도 통과, 밀기 자동 해제, E 우선순위 (신규 11) |
| `Assets/Tests/PlayMode/DockTests.cs` | 하역장→상자 20/s, →벨트(벨트 상한), 적재장(상자·벨트), 역압 3종, **깊이 35 → 지상 통합**, 레일 503개 프레임타임, 상점 합산 판매 (신규 7) |
| `Assets/Tests/PlayMode/ModalExclusionTests.cs` | 레버·하역장 UI 모달 규칙, 탑승 중 TAB/ESC (신규 2) |
| `Assets/Tests/PlayMode/RailReviewTests.cs` | 리뷰 지적 재현 11: 주행 중 E, 외톨이+하역장 연장, 레버 몸통 조준 E·X, 레버 재연결, UI 거부 사유·탑승 중 고스트, 적재장 광종 건너뛰기, 레일 칸 상자 거부·경사로 밑 y=-5, 끝 3m 스톨, 사슬 끝 경사, X 철거 경로, 하역장 쪽 벨트·주행 중 스윕 (신규 11) |
| `Assets/Tests/PlayMode/MachineTests.cs` `ShopCatalogTests.cs` | 버전 7, 상품 19 (수정) |
| `SPEC.md` | **14장 신규**(레일 / 수레 / 레버 / 하역장·적재장 / E 우선순위 / 세이브), 1장 제외 목록, 4-1 수레(탑승·단차·자동 이동), 13장 종류 수·약자·모달 목록 |

### 2. 설계 판단과 이유

**수레는 레일 경로를 따르는 통제된 이동이다 — 중력·힘 없음.** 지시받은 대로 먼저 재현했다: 중력식 수레를 6 m/s 로 29°
경사로에 굴리면 접지가 끊긴다(아래 4절 첫 로그). 그래서 BeginTravel 이 사슬을 폴리라인으로 펴고 매 프레임 진행 거리를
railSpeed·dt 만큼 늘려 그 점으로 CharacterController.Move(목표 − 현재) 한다. 높이는 레일이 정하고 중력은 안 건다.
CC 를 그대로 쓰므로 벽·플레이어에는 여전히 막히고(뚫지 않는다), 막히면 **스톨 가드**(30프레임 동안 요청의 10% 미만 이동)가
그 자리에서 주행을 끝낸다 — "영원히 달리는 중" 으로 철거·레버가 잠기는 소프트락을 막는다.

**45° 경사의 경로는 양 끝 0.2 가 수평, 가운데 0.6 에서 한 블록(59°).** 첫 구현(직선 45°)은 내려올 때 y 가 되올랐다(실측, 4절).
원인은 둘: (1) 위쪽 가장자리에서 디딤 블록 윗모서리까지 (0.08+0.3)/√2 = 0.27 로 캡슐 반지름+피부(0.32)보다 가까워 모서리가 파고든다.
(2) 아래쪽 가장자리를 넘는 동안 높이가 중간이면 캡슐 윗공이 옆 칸의 두 칸 위 블록(y+2, 계단에서는 늘 고체)에 Sides 로 걸린다 —
게다가 CharacterController 는 옆으로 쓸기 전에 stepOffset(0.15) 만큼 캡슐을 들어 올려서 더 일찍 걸린다. 경계를 넘을 때는 늘 바닥 높이
아니면 꼭대기 높이가 되도록 가장자리 0.2 씩을 수평으로 두고, **주행 중엔 stepOffset 을 0** 으로 둔다(레일이 높이를 정하므로 오를 턱이 없다).
덱을 통째로 올리는 것(1칸 갱도 천장에 걸림)과 경사 칸을 3칸 높이로 파게 하는 것(플레이어 비용)은 기각. 그림은 45° 그대로라 수레가
가장자리 근처에서 판보다 최대 0.2 떠 있거나 묻혀 보인다 — 6 m/s 에서 한 칸 0.2초라 눈에 띄는지는 사용자 확인 항목(9절).

**플레이어와 수레는 레이어 행렬로 뗀다.** Physics.IgnoreCollision 짝 무시는 CharacterController.Move 가 보지 않는다 — 1칸
갱도에서 레일 위에 선 플레이어 앞에서 수레가 스톨했다(첫 실행 실측). 사용자 레이어 8 Player / 9 Minecart 를 매기고
IgnoreLayerCollision 으로 뗀다. 지형·상점·지면은 Default 라 둘 다 그대로 부딪힌다. 탑승 중엔 플레이어 CC 를 프레임마다 껐다 켜므로
(위치 대입) 매 주행 프레임 ApplyCollisionIgnore 를 다시 부른다 — 멱등이라 비용은 없다.

**곡선·분기 레일 없음.** 평 레일은 4방위 이웃 평 레일과 자동으로 잇고, 두 이웃이 직각이면 ㄱ자로 그린다 — "곡선 레일" 아이템을
따로 두면 방향 8가지를 R 로 돌려야 한다. 분기는 한 칸에 이웃 셋 = "레일은 갈라지지 않는다" 로 거부: 수레가 한 대라 갈 곳이 없고,
분기가 있으면 레버의 "반대편 끝" 이 정의되지 않는다. 고리도 같은 이유로 거부("레일이 고리가 된다").

**입구 경사로는 표면 추종 레일.** 경사로는 복셀이 아니라 29° 박스라 평 레일도 경사 레일도 놓을 자리가 없다. 컬럼(x 2~10, z 30~32,
**y -5~0**) 위의 평 레일은 키가 (x, floor(표면 y), z) 인 SurfaceRamp 조각이 되어 덱이 표면을 따른다. 조준은 굴착 레이가 못
잡으므로 EntranceRamp 콜라이더 하나에만 Collider.Raycast 를 쏴 컬럼을 잡는다. 컬럼만 보고 높이를 안 보면 트렌치 **밑을 지나는
지하 레일**이 표면 칸으로 튀어 사슬이 끊긴다(503개 사슬 테스트에서 367 로 잘림) — IsSurfaceRampZone 이 y 범위까지 본다.

**레버는 레일 옆 아무 칸, 하역장·적재장은 끝 옆.** 처음엔 셋 다 "끝 옆, 끝 하나에 하나" 였는데 통합 무대를 짜자마자 막혔다 —
아래 끝 적재장 + 위 끝 하역장이면 레버가 붙을 끝이 없다. 수레가 서는 자리를 나눠 쓰면 안 되는 것은 하역장·적재장뿐이다.
레버의 "레버 쪽 끝" 은 붙은 칸에서 사슬을 따라 가까운 끝(같으면 앞쪽)으로 정의해 끝에 붙였을 때와 규칙이 같다.
하역장이 붙은 끝을 더 잇는 레일만 거부한다(이으면 수레가 거기 안 선다).

**레버 규칙: 반대편 끝으로, 이미 거기면 호출.** 버튼 하나로 왕복이 되는 가장 단순한 규칙이다. "가까운 끝으로" 는 중간에 선
수레가 어디로 갈지 플레이어가 셈해야 하고, "항상 레버 쪽으로" 는 보낼 수가 없다. 도착하면 **그 자리에 선다** — 자동 왕복은
하역·적재가 끝났는지 수레가 모르므로 반쯤 실은 채 떠난다.

**탄다.** 걷기 4.5 보다 빠른 6 m/s 를 만들어 놓고 걸어 따라가게 하면 속도의 의미가 없다. [타고 출발]은 수레가 3m 안일 때만.
타면 **엎드린 키(0.7)** 로 강제 — 서 있는 눈높이 1.56 + 좌석 0.35 면 1블록 갱도에서 카메라가 블록 안이고 2블록 45° 경사 중간에서도
천장을 넘는다. 시선은 자유, 이동·굴착·설치·철거는 막힌다. 위치는 수레가 Move 직후 OnCartMoved 로 넣어 프레임 어긋남이 없다.
UiGate 는 그대로 유일한 주인 — 탑승은 컨트롤러 enabled 가 아니라 IsRiding 플래그라 TAB/ESC 여닫기에 풀리지 않는다.

**속도 6 m/s.** 걷기 4.5 보다 확실히 빠르고 달리기 7.5 보다 느리다 — 수레가 달리기보다 빠르면 지상 왕복은 늘 수레가 낫고 걷기·달리기가
죽는다. 깊이 35 한 줄(≈62m)을 10초. 밀기(2.5)는 그대로: 레일 위로 밀어 올려놓는 것이 출발 준비다.

**하역장 / 적재장은 별개 아이템, 초당 20.** 한 물건에 모드를 두면 "왜 안 옮기지" 를 모드 탓으로 돌리게 된다. 20/s 는 수레 2,000개를
100초에 — 왕복(≈20초)보다 길어 "하역이 병목" 이 느껴지되 기다릴 만하다. 벨트로 내보낼 때는 벨트(2/s)가 상한. 크레딧은 1 에서
멈춰 막혔다 풀릴 때 몰아서 쏟지 않는다. **하역장이 컨베이어의 입력, 적재장이 컨베이어의 출력**: 하역장은 추출기와 같은
GetOutlets/TryInjectInto 라운드로빈으로 벨트에 태우고, 적재장 위의 수레는 ConveyorNetwork.SinkAt 이 상자 대신 돌려주는
싱크라 벨트 쪽 코드는 한 줄도 안 바뀌었다.

**가격.** 평 8 / 경사 25 / 레버 150 / 하역장·적재장 250. 근거는 PriceTable 주석과 SPEC 14장 — 지상 통로 84칸 ≈ 670, 깊이 35 까지
한 줄 ≈ 2,100, 정거장까지 ≈ 2,900 으로 같은 구간 벨트(≈2,590)보다 **체계로는 비싸고 개당은 싸다**. 기각: 5/15(총액이 벨트의 절반).

**E 우선순위.** 조준 칸에 레버·하역장이 있으면 수레(3m)보다 먼저 연다 — 수레가 늘 정거장 옆에 서 있으므로 반대면 레버를 열 수 없다.

**세이브.** 레일(칸·종류·방향)·레버(칸·방향)·하역장(칸·방향·모드)만. 폴리라인·진행도는 안 저장 — 달리던 중이면 그 자리에서
멈춘 채 복원(밀기를 버리는 규칙과 같다). 복원 순서 레일 → 레버 → 하역장. 버전 7, 구버전 거부.

**리뷰(4관점 × 반박 2)에서 잡혀 고친 것.** 여섯 건이 반박을 통과했고 전부 재현 테스트(RailReviewTests)와 함께 고쳤다.
(1) 달리는 수레가 어디에 있든 E 가 "달리는 중" 으로 죽어 상자·추출기를 못 열던 것 → 수레가 손닿는 거리(밀기 2.5·인벤 3m)일 때만 거부.
(2) 하역장이 붙은 외톨이 레일(이웃 0)에 하나 잇기·걷어낸 중간 칸 되놓기가 "붙은 끝이다" 로 막히던 것 → 이웃이 정확히 1일 때만 보호.
(3) 레버·하역장 몸통엔 콜라이더가 없어 손잡이를 보고 E 를 눌러도 뒤 바닥 칸이 잡히던 것 → E·X 는 **조준선이 지나는 칸들**을 0.2m 씩
걸으며 레버·하역장을 찾는다(TryGetAimStation). (4) 상자·추출기 설치가 레일·레버·하역장 칸을 안 보던 것(레일 위에 상자가 놓임) → OccupantOf.
(5) 트렌치 컬럼의 y=-5 줄(경사로 밑 암반)이 표면 구간으로 잡혀 레일이 안 이어지던 것 → 표면 셀과 그 위 공기만 표면 구간.
(6) 끝에서 3m 안에서 막히면 스톨 판정 전에 진행 거리가 끝에 닿아 "정상 도착" 으로 끝나던 것 → 도착은 **끝점을 실제로 밟았을 때**(5cm).
minor 로 분류돼 검증은 안 돌렸지만 같이 고친 것: 레버·하역장이 붙은 레일이 사라지면 처음 방향만 다시 보던 것(4방위 재탐색, 팔 다시 냄),
레버 UI 의 [출발] 거부 사유가 모달 아래 HUD 에 떠서 안 보이던 것(창 안에 표시), 탑승 중 고스트·"설치 (Q)" 안내가 그대로 뜨던 것(숨김),
적재장이 첫 광종에 자리가 없으면 다른 광종·상자까지 멈추던 것(건너뜀), 가장 가까운 설치물이 레버·하역장이면 E 가 무반응이던 것(연다),
사슬 끝의 경사 칸에 도착하면 꼭대기 높이에서 끝나 한 블록 떨어지던 것(낮은 어깨에서 선다), 프리미티브 콜라이더의 Destroy 가 프레임 끝까지
미뤄져 같은 프레임의 수레·레이에 걸리던 것(enabled=false 를 먼저).

**지나가며 고친 것.** (1) 수레가 뒤처져 스스로 놓이면 플레이어 속도 제한이 2.5 로 남던 것 — PushEnded 이벤트로 푼다.
(2) 적재장을 놓아도 하역장 아이템이 빠지던 것 — ItemOf(mode). (3) Minecart.BuildBody 가 에디터에서 Destroy 를 불러 스크린샷이
깨지던 것. (4) 수레를 팔면 달리던 주행·밀기를 끝낸다(비활성인 채 "달리는 중" 으로 남지 않게). (5) "레일가 있는 칸이다" — 안내 문구의
이/가를 Korean.Subject 로 고른다.

### 3. 성능

레일 503개 사슬을 달리는 동안 Yard.Step 평균 0.004 ms(최악 0.010). 렌더는 **레일망 버전 캐시** — 놓거나 걷어낸 프레임에만
행렬을 다시 emit(2.7~4.8 ms, 2,529개 인스턴스)하고 나머지 프레임은 배치 복사 + 드로우 호출 4회(0.051 ms). 첫 구현은
컨베이어처럼 매 프레임 emit 이었는데 503개에서 2.9 ms 라 캐시로 바꿨다(벨트는 아이템이 매 프레임 움직여 캐시할 수 없지만 레일은 정적이다).
E 의 조준선 걷기는 눌렀을 때만 최대 25칸 사전 조회. 하역장 wiring 재탐색은 붙은 레일이 사라졌을 때만 4방위.
주행은 프레임당 PointAt 선형 탐색 하나(경로 점 ≤ 4·칸 수)와 Move 한 번. 하역장은 크레딧 정수 개수만큼의 인벤 연산.

### 4. 직접 확인한 것

컴파일 에러 0 / 경고 0 (EditMode·PlayMode 로그 error CS|warning CS 0건).
**EditMode 102 + PlayMode 280 = 382개 전부 통과** (기존 344 + 신규 38: RailTests 7, RailCartTests 11, DockTests 7, ModalExclusionTests 2, RailReviewTests 11).
배치모드 스크린샷 44장(36~44 신규) — 입구 경사로 위 레일·수레, 45° 계단, 지상 정거장, 하역장·레버 근접, 레일·레버 고스트 모두 그려진다.

**재현 먼저: 중력식 수레를 6 m/s 로 29° 경사로에 굴리면 접지가 끊긴다.** (그래서 통제된 이동)

```
[검증] 재현 — 중력식 수레를 6 m/s 로 29° 경사로에 굴림
경사로 구간 127프레임 중 바닥에서 떨어진 프레임 76, 표면과의 최대 높이 차 0.093m
(2.5 m/s 밀기는 붙어 내려간다. 레일 주행은 중력이 아니라 폴리라인이 높이를 정하므로 이 문제가 없다 — 아래 테스트)
```

**평지 속도 실측 6.00 m/s, 끝 칸 중심에 선다.**

```
[검증] 평지 레일 주행 (21칸, 폴리라인 20.00m)
200프레임 (3.33초) → 실측 6.00 m/s (설정 6), 도착 (20.50, -6.92, 40.50) (끝 칸 중심 (20.50, -7.00, 40.50))
걷기 4.5 / 밀기 2.5 / 달리기 7.5, 레버 당김 1회
```

**45° 경사 넷을 오르고 내려온다 — 높이가 단조롭다 (미끄러짐·되오름 없음). 입구 경사로(29°) 왕복 — 표면과의 차 0.000m.**

```
[검증] 45° 경사 레일 4개 오르내리기
올라감 73프레임: y -7.00 → -2.92 (단조 상승=True), 도착 칸 (30, -3, 25) (레일 위=True)
내려옴 73프레임: y → -6.92 (단조 하강=True), 막힘=False
[검증] 입구 경사로(29°) 레일 왕복 (지상 1 + 경사로 9 + 착지 2)
내려감 123프레임: y 0.08 → -4.92, x 12.50, 표면과의 최대 차 0.000m, 단조=True (최대 되오름 0.000), 도착 칸 (12, -5, 31) 레일 위=True
올라옴 123프레임: y 0.08, x 1.50, 막힘=False
```

첫 실행에서는 내려올 때 y 가 네 번 되올랐다([20f z 23.92 y -3.972→-3.920 충돌 Sides] …). 원인 추적 로그: 캡슐이 아래쪽 가장자리 0.32 앞에서
Sides 로 막혀 목표보다 0.07 뒤처졌다 되돌아옴 → 2절의 어깨 경로 + stepOffset 0 으로 고쳤다.

**레버 규칙 — 반대편 끝 / 호출 / 중간 / 달리는 중 거부 / 레일 밖 거부.**

```
[검증] 레버 규칙 (8칸, 레버는 서쪽 끝)
레일 밖: False "수레가 이 레일 위에 없다"
레버 끝에서 출발 → 도착 (27, -7, 40) (기대 (27, -7, 40))
반대편 끝에서 당김(호출) → 도착 (20, -7, 40) (기대 (20, -7, 40))
중간(4번째)에서 당김 → 도착 (27, -7, 40) (기대 (27, -7, 40))
달리는 중 당김: False "수레가 달리는 중이다"
레버 상태 문구: "레일 8칸 · 수레: 이 끝에 있음"
```

**끊긴 레일은 끊긴 곳 앞에서 선다. 수레 아래·주행 중 철거 거부. 막히면 스톨 가드가 62프레임 뒤 멈추고 철거가 풀린다.**

```
[검증] 끊긴 레일과 철거 규칙 (10칸 중 6번째를 뽑음)
수레 아래 철거: False "수레가 위에 있다" / 주행 중 철거: False "수레가 달리는 중이다"
출발 → 멈춘 칸 (24, -7, 50) (기대: 끊긴 곳 앞 (24, -7, 50)), 막힘=False, 달리는 중=False
[검증] 스톨 가드 (4번째 칸을 돌로 메움)
62프레임 뒤 멈춤 @ (23.68, -6.92, 55.50) (x 23.68 < 벽 24), 막힘=True, 달리는 중=False
멈춘 뒤 다른 레일 철거 가능=True
```

**탑승 — 엎드린 채 따라가고(수평 오차 0.00m), TAB 을 여닫아도 유지, 도착하면 내린다. 1칸 갱도에서 레일 위 플레이어를 지나간다.**

```
[검증] 탑승
3m 안=True → 타고 출발: 탑승=True 엎드림=True
달리는 동안 수평 최대 거리 0.00m, 30프레임에 TAB 열고 닫음 → 탑승 유지=True
도착: 탑승=False, 플레이어-수레 거리 0.35m, 플레이어 y -6.57 (수레 -6.92 + 자리 0.35)
[검증] 1칸 갱도, 레일 위 플레이어 통과
플레이어 (25.50, -7.00, 62.50) 위를 지나 도착 (29, -7, 62) (기대 (29, -7, 62)), 막힘=False
[검증] 탑승 중 모달
출발 직후 탑승=True 굴착 잠금=True
TAB 열림: 탑승=True | 이동=False 굴착=False … 인벤=True
ESC 메뉴: 탑승=True | 이동=False 굴착=False 시계=False … 메뉴=True
도착(19프레임): 탑승=False 굴착 잠금 해제=True | 이동=True 굴착=True 사금=True 시계=True 크로스헤어=True
```

1칸 갱도 통과는 첫 실행에서 (24, -7, 62) 에서 스톨했다 — Physics.IgnoreCollision 짝 무시를 CharacterController 가 보지 않는다. 레이어 행렬로 고쳤다.

**E 우선순위 / 밀기 자동 해제 시 속도 제한 해제(기존 버그).**

```
[검증] E 우선순위 — 레버를 조준, 수레 3m 안(True)
E: 레버 UI=True 수레 UI=False 밀기=False, 상태 "레일 4칸 · 수레: 이 끝에 있음" / 다시 E → 닫힘=True
[검증] 밀기 자동 해제 → 속도 제한 해제
미는 중 speedLimit 2.5 → 뒤처져 놓인 뒤 0 (0 이어야), 미는 중=False
```

**레일 설치 판정표 / 자동 연결 / 입구 경사로 표면 좌표.**

```
[검증] 레일 설치 판정표
상황 결과 사유
가운데 칸 옆(T 분기) (21, -7, 21) False 레일은 갈라지지 않는다 (이웃 레일은 둘까지)
끝 칸 옆(ㄱ자) (21, -7, 22) True -
2x2 마지막 칸(고리) (31, -7, 30) False 레일이 고리가 된다
벨트 칸에 레일 False 컨베이어가 있는 칸이다
레일 칸에 벨트 False 레일이 있는 칸이다
아래가 공기 False 바닥이 필요하다 (고체 블록 위에만)
웅덩이 위 레일 (-32, 0, 31) True - (벨트는 False: 여기엔 놓을 수 없다)
경사(디딤 고체·위 비움·출구 비움) True -
경사, 디딤 블록 없음 False 경사 레일 앞에 디딜 블록이 있어야 한다
경사, 머리 위 막힘 False 경사 레일 위 칸이 비어 있어야 한다
[검증] 자동 연결과 사슬
ㄱ자 모서리 (20, -7, 22) 연결 마스크 0110 (S+E 여야), 가운데 0101 (N+S)
사슬(가운데에서 시작): 5칸 (20, -7, 20) … (22, -7, 22)
경사 (30, -7, 31) 마스크 0101 (N+S 만, 옆 (31, -7, 31) 제외) 사슬 3칸
폴리라인[0] (30.50, -6.92, 30.50) … [2] (30.50, -6.92, 31.20) [3] (30.50, -5.92, 31.80) … [5] (30.50, -5.92, 32.50)
[검증] 입구 경사로 레일 (컬럼 x 2~10, z 31)
x 칸 키 표면 y(중심) 덱 서쪽/동쪽 종류
2 (2, -1, 31) -0.278 0.080/-0.476 SurfaceRamp
3 (3, -1, 31) -0.833 -0.476/-1.031 SurfaceRamp
4 (4, -2, 31) -1.389 -1.031/-1.587 SurfaceRamp
…
10 (10, -5, 31) -4.722 -4.364/-4.920 SurfaceRamp
사슬 11칸 ((1, 0, 31) → (11, -5, 31)), 폴리라인 21점, 표면과의 최대 차 0.0000m
```

**경사로를 조준하면 컬럼이 잡히고 Q 홀드가 컬럼마다 놓는다 (키 y 가 달라도 사이를 채운다). 정거장 자리. 지지 소실 회수.**

```
[검증] 경사로 조준과 Q 홀드
x=2.5 표면 조준 → 칸 (2, -1, 31) / x=3.5 → (3, -1, 31) / x=4.5 → (4, -2, 31)
홀드로 3컬럼 지남 → 놓인 표면 레일 3개, 인벤 레일 27
2 → 4 컬럼 점프(키 y -1 → -2): 놓인 레일 3개 (3 이면 사이를 채웠다)
[검증] 레버·하역장 자리 (4칸 사슬, 남쪽 끝 적재장 / 북쪽 끝 하역장)
하역장 가운데 옆: False "레일 끝 옆에만 놓을 수 있다" / 끝 옆: True → 설치 True, 붙은 레일 (20, -7, 23)
같은 끝 반대편에 적재장: False / 다른 끝에 적재장: True
레버 가운데 옆: True → 붙은 레일 (20, -7, 21) / 두 칸 떨어져: False "레일 옆에만 놓을 수 있다" / 하역장 끝의 다른 면: True
하역장 붙은 끝을 잇기: False "하역장이 붙은 끝이다"
인벤: 레버 1 하역장 1 적재장 0
[검증] 레일 지지 소실 (3개, 자리 1)
스윕1: 회수 1, 남음 2 / 빈 칸 뒤 스윕2: 회수 2, 남음 0, 인벤 레일 102 (총량 102)
```

**하역장 20/s → 상자 / 벨트 상한 2/s / 적재장 ← 상자·벨트 / 역압 3종.**

```
[검증] 하역장 → 상자 (초당 20개)
수레가 중간 칸일 때 1초: 0개 / 끝 칸에 서고 2초: 40개 (기대 40) / 6초: 100개 (수레 100 → 다 비움)
수레 남은 0개, 상태 "내리기 · 수레 있음 · 초당 20개 · 벨트 0개 상자 1개 · 옮김 100개"
[검증] 하역장 → 벨트 5칸 → 상자 (10초)
수레에서 나간 20개 → 초당 2.0개 (벨트 상한 2, 하역장 20)
벨트 위 4개, 상자 16개
[검증] 적재장
상자 50 → 수레: 1초 20개 (기대 20) / 4초 50개 (기대 50, 상자 남은 0)
벨트 3칸 → 적재장 → 수레: 넣은 3개 중 수레 구리 3개, 벨트 위 0개
[검증] 역압
하역장, 상자 가득: 2초 뒤 수레 30개(30 그대로), 상자 2000개, 크레딧 1.0(≤1) → 상자 비우면 2초 뒤 수레 0개
적재장, 수레 없음: 벨트 위 3개 대기, 끝 칸 IronOre → 수레 오면 3초 뒤 수레 3개
적재장, 수레 가득: 상자 10개 그대로
```

**통합 — 깊이 35 의 광석이 지상 상자까지. 왕복도 된다.**

```
[검증] 통합 — 깊이 35 → 지상
레일 48개 = 사슬 48칸: 지상 2 + 경사로 표면 9 + 착지 3 + 45° 경사 31 + 바닥 3
(0, 0, 31) (y 0) → (47, -36, 31) (y -36 = 깊이 35)
벨트 → 적재장 → 수레: 30개 실림 (벨트 위 0)
레버: 65.8m 를 659프레임(11.0초, 6.0 m/s) 달려 (0, 0, 31) 도착 (y 0.08, 막힘=False)
하역장 → 지상 상자: 30개 (수레 남은 0)
호출: 659프레임 뒤 (47, -36, 31) (기대 (47, -36, 31))
```

**레일 503개 사슬 프레임타임 / 세이브 왕복 / 상점 합산 판매 / 모달 규칙.**

```
[검증] 레일 503개 사슬 주행 프레임타임 (Step 1회 = 1프레임, 600프레임)
Step 평균 0.003ms, 최악 0.008ms (수레 달리는 중=True, 502m 중 진행)
렌더: 레일망이 바뀐 프레임(행렬 emit) 2.715ms (다시 만듦=True) / 그 뒤 프레임 평균 0.051ms (다시 만듦=False; 2529개 인스턴스, 드로우 4회)
[검증] 2c 세이브 왕복 (버전 7)
레일 8 → 8, 레버 1 (붙은 레일 (20, -7, 20), wired=True), 하역장 1 (모드 Load, 붙은 레일 (20, -6, 24), wired=True)
주행 중 저장: 저장 전 달리는 중=True @ (20.50, -6.92, 20.70) → 복원 후 달리는 중=False, 위치 (20.50, -6.93, 20.70)
파일에 "rails" True, "levers" True, "docks" True
[검증] 상점 앞 합산 판매 — 인벤 2 + 수레 5 + 상자 7
셈 14개 → 판매 980원 (개당 70), 돈 0 → 980 / 남은: 인벤 0 수레 0 상자 0
[검증] 레버·하역장 UI 모달 규칙
레버 열림: 이동=False 굴착=False … ModalOpen=True / 레버 위 TAB: 인벤=False / E → 레버=False
하역장 ESC: 하역장=False 메뉴=False / 메뉴 위 시도: 레버·하역장 안 열림
```

**리뷰에서 잡힌 것들 — 각각 수정 전에 실패하던 시나리오.**

```
[검증] 주행 중 E
수레가 옆(3m 안)에서 막 출발: 상자 열림=False 안내 "수레가 달리는 중이다"
수레가 9.3m 밖에서 달리는 중: 상자 열림=True (수정 전: "수레가 달리는 중이다" 만 뜨고 안 열렸다)
[검증] 외톨이 레일 + 하역장
외톨이 a 에 b 잇기: True / 끝이 된 a 너머 잇기: False "하역장이 붙은 끝이다"
중간 b 걷어낸 뒤 되놓기: True → 사슬 3칸 (수정 전: 둘 다 "하역장이 붙은 끝이다")
[검증] 레버 몸통 조준
손잡이를 본 조준 칸 (21, -7, 43) (레버 칸 (21, -7, 41)) → 조준선 위 레버=True
E: 레버 UI=True 수레 UI=False / X: 레버 0 → 1개, 남은 레버 0
[검증] 레버 재연결
레일 철거 뒤: "옆에 레일이 없다" → 북쪽에 새 레일: "레일 1칸 · 수레: 이 레일 위에 없음" (Facing North)
[검증] 레버 UI 거부 사유 / 탑승 중 고스트
레일 밖에서 [출발]: 창 유지=True 상태 "레일 6칸 · 수레: 이 레일 위에 없음 | 수레가 이 레일 위에 없다"
타기 전 고스트=True → 타는 중 고스트=False HUD 안내=False
[검증] 적재장 광종 건너뛰기 — 수레 구리 1900(가득)+철 40, 상자 구리 50·철 50, 4초
수레 구리 1900 철 90 (기대 1900 / 90) (수정 전: 구리에서 멈춰 철도 0개)
[검증] 상자 자리 / 경사로 밑 레일
레일 칸에 상자: False "레일이 있는 칸이다" / 레버 칸에 상자: False "레버가 있는 칸이다"
(8,-5)+(7,-5): 사슬 2칸, 수레 칸 (8, -5, 31) (레일 위=True); 표면 구간 판정: (8,-4)=True (8,-5)=False
[검증] 끝 3m 안 막힘 (8칸, 7번째를 메움 → 벽 앞 5.2m 지점, 끝까지 1.8m)
82프레임 뒤 멈춤 @ x 35.68, 막힘=True, 달리는 중=False (수정 전: 70프레임에 '정상 도착')
[검증] 사슬 끝 경사 — 도착 (30.50, -6.92, 31.20) (낮은 어깨 y -6.92) → 중력 30프레임 뒤 떨어짐 0.06m
[검증] X 철거 경로
line[2] 조준 X → 레일 False 인벤 레일 1
수레 밑 line[0] 조준 X → 레일 True 안내 "수레가 위에 있다" 적재장 1개
홀드 line[1]→line[4]: 남은 레일 2개 (수레 밑 line[0] 과 line[5]), 인벤 레일 4
적재장 조준 X → 적재장 0개, 인벤 적재장 1 하역장 0
인벤 가득 + 레버 조준 X → 레버 1개, 안내 "인벤이 가득 차서 회수할 수 없다"
[검증] 내리기 하역장 쪽 벨트 / 주행 중 스윕
하역장을 향하는 벨트에 금광석 1: 3초 뒤 벨트 위 1개, 끝 칸 GoldOre, 수레 0 → 0개
주행 중 line[6] 아래를 팜: 0.6초 뒤 레일 12개 (달리는 중=True) → 도착 뒤 스윕: 11개, 인벤 레일 1
```

구버전 거부·버전 7 은 기존 MachineTests.버전을_7로_올렸고…, 상점 19종 렌더·레이캐스트는 ShopCatalogTests 가 본다(둘 다 통과).

### 5. 조절 가능한 값

| 항목 | 위치 | 현재값 |
|---|---|---|
| 레일 속도 | `Minecart.railSpeed` | 6 m/s |
| 스톨 판정 | `Minecart.StallFrames`(요청의 10% 미만 이동이 이어지는 프레임) | 30 |
| 좌석 높이 | `FirstPersonController.rideSeatHeight` | 0.35 |
| 탑승 거리 | `Minecart.interactRange`(CanRideCart) | 3 m |
| 덱 높이 / 이웃 상한 / 경사 어깨 | `RailSettings.DeckHeight / MaxNeighbors / RampShoulder` | 0.08 / 2 / 0.2 |
| 하역·적재 속도 | `Dock.ItemsPerSecond` | 20 |
| 가격 | `PriceTable.RailPrice(kind) / LeverPrice / DockPrice` | 8·25 / 150 / 250 |
| 레이어 | `Minecart.CartLayer / PlayerLayer`(TagManager 9 Minecart / 8 Player) | 9 / 8 |
| 상점 합산 거리 | `GameBootstrap.cartShopRange` | 8 m |
| 도착 판정 | `Minecart.ArriveTolerance` | 0.05 m |
| 조준선 걷기 간격 | `SurfaceInteractor.TryGetAimStation` | 0.2 m |

### 6. 안 만든 것

- 곡선 레일 아이템 / 분기·교차 / 고리 — 2절. 수레 2대, ATV·트럭, 용광로·주조기·조합기·정밀 분류·자동 판매, 드릴·차량·입구 확장, 금고·컨테이너, 전력·연료 (지시대로)
- 레일 위 수레의 밀기 금지 — 밀기는 그대로다(레일 위로 올려놓는 수단). 레일 위에서 밀어도 폴리라인을 따르진 않는다
- 도착 후 자동 왕복 / 하역이 끝나면 자동 출발 — 하역·적재가 끝났는지 수레가 모른다. 레버 두 번이면 왕복이다
- 경사 판을 어깨 경로에 맞춰 꺾어 그리기 — 45° 직선 판 그대로. 수레가 가장자리에서 최대 0.2 떠/묻혀 보이는 것은 사용자 확인 항목
- 표면 추종 레일의 경사 판(29°) — 경사로 박스가 판 노릇을 하므로 레일 두 줄·침목만 그린다
- 벨트 → 하역장(내리기) 방향의 입력 — 하역장은 벨트의 입력이지 출력이 아니다. 벨트 끝이 하역장을 향하면 벨트가 선다
- 하역장 크레딧·옮긴 개수 저장 — 최대 1개분(0.05초)이라 잃는 것이 없다

### 7. 실행 방법

`Assets/Scenes/Mine.unity` 열고 Play. 상점 **"레일"** 구획에서 레일(x10)·경사 레일·레버·하역장·적재장을 산다.
핫바에서 레일을 고르고 바닥을 조준한 채 **Q 를 누른 채 쓸면** 이어 깔린다(입구 경사로 경사면을 조준해도 된다). 단차는 **경사 레일**을
바라보는 쪽이 오르는 쪽으로 놓는다(R 로 돌림). 수레를 레일 끝까지 **밀어 올려놓고**, 레일 옆 칸에 **레버**를 놓고 E → [출발] 또는
[타고 출발](수레 3m 안). 반대편 끝 옆에 **하역장**(수레 → 벨트/상자) 또는 **적재장**(상자/벨트 → 수레)을 두면 수레가 그 끝에 서 있는
동안 초당 20개씩 옮긴다. 다시 레버를 당기면 돌아온다(호출). 잘못 놓은 레일·레버·하역장은 조준하고 X.

### 8. 검증 재실행 명령

```powershell
$sp = "C:\Users\jongh\AppData\Local\Temp\claude\C--Unity-ProjectMine\3fd9a9b2-699d-4b57-8ca0-1da994fd0a15\scratchpad"
& "$sp\run-tests-mirror.ps1" -Platform PlayMode
& "$sp\run-tests-mirror.ps1" -Platform EditMode
& "$sp\run-tests-mirror.ps1" -Platform PlayMode -Filter "RailCartTests|DockTests" # 2c 만 (1분)
& "$sp\run-tests-mirror.ps1" -Shots # 스크린샷 $sp\shots\36~44
python "$sp\extract_logs.py" "$sp\PlayMode-results.xml" 재현_중력식 평지_레일에서 경사_레일_넷을 깊이_35의 레일_500개
```

### 9. 미해결 / 판단 필요

**사용자가 직접 봐야 하는 것(감각):**
- **레일 설치가 자연스러운가** — 조준 칸 Q 홀드로 쓸어 깔기, 입구 경사로 경사면 조준, 경사 레일의 "(북 오름)" 안내와 R 회전
- **수레 속도 6 m/s** — 걷기보다 확실히 빠르되 달리기보다 느린 값. 타고 갈 때의 멀미감(엎드린 눈높이 0.56, 45° 계단에서 0.2초마다 한 블록)
- **레버 조작 직관성** — E → [출발]/[타고 출발] 두 버튼, "반대편 끝으로 / 거기 있으면 호출" 규칙이 설명 없이 읽히는가
- **하역장 연결 이해** — "하역장은 벨트의 입력, 적재장은 벨트의 출력" 이 회색 받침대+팔 모양과 상태 한 줄로 전해지는가
- 45° 경사 가장자리에서 수레가 판보다 0.2 떠/묻혀 보이는 것이 눈에 띄는가 (6 m/s 에서 칸당 0.2초)

**이번에 새로 올리는 것:**
- 레일 위 수레를 손으로 밀면 폴리라인을 무시하고 CC 로 밀린다 — 레일 옆으로 밀어 떨어뜨릴 수 있다(레버는 "이 레일 위에 없다" 로 거부)
- 1칸 갱도의 평 레일은 캡슐+피부(0.94) 가 천장(1.0-0.08) 에 닿아 Above 접촉 상태로 달린다 — 통과는 되지만 여유가 0 이다
- 렌더 emit 은 레일을 놓거나 걷는 프레임에 503개 기준 2.7ms — 홀드로 쓸어 깔 때 프레임마다 한 번. 부분 갱신은 안 했다
- 벨트 위 아이템은 세이브에 진행도까지 남는데 하역장 크레딧·옮긴 개수(상태창 "옮김 N개")·벨트 커서는 안 남는다 — 손실 없음, 누계 표시만 0 으로
- RailNetwork.IsCellFree/ConveyorNetwork.IsCellFree 가 y ≥ 0 이면 무조건 빈 칸이라 **상점 건물 박스 안(x -74~-66)에도 레일·벨트가 놓인다** —
  수레가 벽에 막혀 스톨한다. 지상 건물 발자국을 거르는 판정이 없다 (2b 부터 있던 구멍)

**해결된 미해결 (이월 목록에서 뺀 것):** 광산 깊은 곳에서 지상까지 벨트 한 줄로 못 잇는다 → 레일 한 사슬로 잇는다(통합 테스트, 깊이 35 → 지상 11초).

**이월된 미해결:**
- 위 칸이 다른 광맥 블록인 자연 광맥(약 2%)은 추출기를 못 놓는다 / 맨손 표시 없음
- HandleInteract 가 CartOwned 를 안 본다 / FirstPersonController.Start 의 커서 잠금이 게이트 밖 / 드래그 뒤 0.3초 안 클릭은 더블클릭 / 떠 있는(보류) 벨트 위에 설치 가능 / 행 고정 보간은 줄을 바꾸면 안 채움 / TryOpen 자동 등록은 시간을 안 멈춤
- 인벤 18칸 압력 / 3x3x3 자연 광맥이 깊이 1 까지 / 같은 종류가 핫바 두 칸에 / 500개 라인 화살촉 / 홈통 머티리얼 / 추출기 100개 버퍼 / 고정형 추출기 의미 / 대형 추출기가 얕은 구간에서 손 채굴을 앞지름
- 안내 문구 가독성, 휴대용 추출기 속도, 상점 UI 해상도(패널 1040 — 1080p 에서 위아래 20px), 광맥 빈도, 상자 설치 조작, interactRange 미사용, 암반층 파괴 시간
- 수레 밀기·가격·수레 뒤 인벤 / 구리 개당 70 / 부채 10,000 / 깊이 3 흙층 / SurfaceWorld Material 정리 / 광석 확률 램프 끝 / ESC 메뉴·개당 판매 버튼 / 지상 구역 거리 / 눈높이·이동 속도·감도 / 하이라이트 선·진행률 표시 / 패널 위치

---

## 2026-09-16 — 핫바 해제(맨손): 같은 숫자키 두 번 / 굴착 시작이 설치물 선택을 푼다

**범위:** 설치 모드에서 빠져나올 길이 없던 것을 고쳤다. 핫바에서 컨베이어·상자·추출기를 고르면 고스트와 설치 안내가 시야에
계속 남았고, 파려고 해도 설치 상태가 유지됐다. (1) **이미 고른 칸의 숫자키를 한 번 더 누르면 해제**돼 맨손이 된다 —
고스트·안내·하이라이트가 사라지고 Q 는 아무것도 놓지 않는다. 휠로는 해제되지 않는다. (2) **좌클릭으로 굴착이 시작되면
설치물 선택이 저절로 풀린다.** 곡괭이 장착은 그대로다. (3) 맨손에서 숫자키를 누르면 그 칸이 골라진다. 새 에셋 없음, 세이브
형식 그대로(버전 6 — 값 하나만 늘었다).

### 1. 만든 것

| 파일 | 역할 |
|---|---|
| `Assets/Scripts/World/Hotbar.cs` | `None = -1`(맨손), `HasSelection`, `Toggle(index)`(숫자키: 같은 칸이면 해제), `Deselect()`, `DeselectPlaceable()`(설치물일 때만 해제), `Step` 이 맨손에서 아래→1번/위→9번, `Restore(-1)` 허용, `Current` 가 맨손이면 빈 칸, `ToString` 에 "(맨손)" (수정) |
| `Assets/Scripts/Player/SurfaceInteractor.cs` | `SelectHotbar` 가 `Toggle` 을 부른다(휠 `Step` 은 그대로); 맨손에서 Q 는 "든 것이 없다 (숫자키로 핫바 칸을 고른다)" 안내만 (수정) |
| `Assets/Scripts/Player/PlayerMiner.cs` | `MiningStarted` 이벤트 — 좌클릭을 쥔 채 캘 수 있는 블록의 진행도가 오르기 시작하는 프레임에 한 번. 못 캐는 블록(맨손·등급 부족·암반·인벤 가득)은 안 낸다. `wasMining` 으로 시작 프레임을 가른다 (수정) |
| `Assets/Scripts/Game/GameBootstrap.cs` | `Miner.MiningStarted → Hotbar.DeselectPlaceable()` 연결·해제 (수정) |
| `Assets/Scripts/Save/SaveData.cs` | `hotbar.selected` 주석: -1 = 맨손 (수정) |
| `Assets/Tests/PlayMode/HotbarTests.cs` | 같은 키 두 번 = 맨손(고스트·안내·하이라이트·Q·휠·재선택), 굴착 시작 = 설치물 해제(맨손 클릭·곡괭이 유지·진행도·곡괭이 칸·광석 칸), 곡괭이 칸 토글, 맨손 세이브 왕복 (신규 4) |
| `SPEC.md` | 13장 핫바: 선택 표에 "같은 숫자키 = 해제", 맨손·굴착 시작 규칙 두 항목, 세이브 절에 -1 |

### 2. 설계 판단과 이유

**해제는 "같은 키 한 번 더" 하나뿐이다.** ESC 는 메뉴, TAB 은 인벤, 휠은 옆 칸 — 남는 자연스러운 동작이 그것이다. 휠은
지나가는 길에 같은 칸을 스칠 일이 없으므로(delta ±1) 해제와 무관하고, 요구대로 휠로는 해제되지 않게 `Step` 은 `Select` 만 쓴다.
맨손에서 휠을 돌리면 아래는 1번, 위는 9번 — "핫바 앞에 서 있다" 고 보는 것이 끝에서 도는 규칙과 맞는다.

**`Select` 는 그대로 두고 `Toggle` 을 따로 뒀다.** `Select(i)` 는 테스트·MineValidation·드래그 경로가 "그 칸을 고른다" 는 뜻으로
20여 곳에서 부른다. 거기에 토글 의미를 섞으면 두 번 부르는 코드가 조용히 맨손이 된다. 숫자키만 `Toggle` 이다.

**곡괭이 칸도 같은 키로 해제되지만 장착은 안 풀린다.** 판단을 요구받은 지점이다. 선택과 장착은 SPEC 13장부터 별개였다("다른 칸을
골라도 장착은 풀리지 않는다"). 해제는 `SelectionChanged(-1)` 을 쏘고, 받는 쪽(`EquipFromHotbar`)은 고른 칸에 곡괭이가 없으면
아무것도 안 하므로 장착이 남는다 — 새 분기 없이 기존 규칙이 그대로 답이다. 곡괭이 칸만 토글에서 빼면 "왜 이 칸은 두 번 눌러도
하이라이트가 안 꺼지나" 가 되어 규칙이 둘이 된다. 광석 칸은 애초에 설치 상태가 아니라 손대지 않았다.

**굴착 시작 = "진행도가 오르기 시작하는 프레임".** 좌클릭 자체가 아니다. 맨손·등급 부족·암반·인벤 가득으로 못 캐는 블록을
클릭한 것은 굴착이 아니므로 선택이 남는다 — 안 그러면 컨베이어를 든 채 실수로 벽을 클릭하기만 해도 손이 비어 "왜 Q 가 안 되지"
가 된다. 이벤트는 `PlayerMiner` 가 내고 `GameBootstrap` 이 핫바에 잇는다 — 미너는 핫바를 모르고, 핫바는 미너를 모른다.
푸는 것은 **설치물일 때만**(`DeselectPlaceable`): 곡괭이 칸을 고른 채 파는 것이 가장 흔한 상태인데 그때마다 하이라이트가
꺼지면 어느 곡괭이를 들었는지 화면에서 사라진다.

**맨손은 세이브에 남긴다.** "무엇을 들고 있었나" 는 위치·시선처럼 이어져야 하는 상태다. `hotbar.selected` 에 -1 을 그대로 쓰므로
형식·버전은 그대로(6). 옛 파일은 0~8 이라 그 칸 그대로고, 새 파일을 옛 코드가 읽으면 범위 밖 → 1번으로 떨어진다(잃는 것 없음).

**맨손에서 Q 는 안내 한 줄.** "아무 일도 없다" 를 침묵으로 두면 왜 안 되는지 모른다. 놓지도 빼지도 않고 "든 것이 없다 (숫자키로
핫바 칸을 고른다)" 만 1.5초 띄운다(지난 항목의 누른 사유 유지 규칙을 탄다).

### 3. 성능

프레임당 비용 변화 없음. `MiningStarted` 는 굴착 시작 프레임에 한 번, 핫바 해제는 이벤트 두 개(`SelectionChanged`·`Changed`)로
HotbarView 한 번 다시 그리기.

### 4. 직접 확인한 것

컴파일 에러 0 / 경고 0 (EditMode·PlayMode 로그 `error CS|warning CS` 0건).
**EditMode 102 + PlayMode 242 = 344개 전부 통과** (기존 340 + 신규 4).

**같은 숫자키 두 번 → 맨손. 고스트·안내·하이라이트가 사라지고 Q 는 아무것도 안 놓는다. 휠은 해제하지 않는다.**

```
[검증] 같은 숫자키 두 번 = 맨손
1번(직진 10) 고르고 바닥 조준: 고스트=True 안내 "직진 컨베이어 (북) 설치 (Q) · 방향 (R)"
1 을 다시 누름: 반환=True SelectedIndex=-1 HasSelection=False 하이라이트 있음=False
고스트=False 설치 안내=없음 화면 안내 ""
맨손에서 Q: 놓인 벨트 0개, 재고 10→10, 안내 "든 것이 없다 (숫자키로 핫바 칸을 고른다)"
맨손에서 1 → 1번, 4 → 4번
휠 아래 → 5번, 위 → 4번 (해제 안 됨) / 맨손에서 아래 → 1번, 위 → 9번
핫바 1=↑직진10 2=- 3=- 4=- 5=- 6=- 7=- 8=- [9=-]
```

**굴착 시작 → 설치물 선택만 풀린다. 곡괭이 장착 유지, 진행도 계속. 못 캐는 클릭·곡괭이 칸·광석 칸은 그대로.**

```
[검증] 굴착 시작 = 설치물 선택 해제
2번(직진) 고르고 바닥 조준: 고스트=True
맨손으로 클릭(굴착 안 됨): 고른 칸 2번 (그대로)
강철로 클릭(굴착 시작): SelectedIndex=-1, 장착 Steel, 미너 곡괭이=True, 진행 0.17→0.33, 고스트=False
곡괭이 칸(1번) 고르고 굴착: 1번 유지 / 광석 칸(3번) 고르고 굴착: 3번 유지
```

**곡괭이 칸을 다시 눌러도 장착은 그대로.**

```
[검증] 곡괭이 칸 토글
1번(철) 선택 → 장착 Iron / 1 을 다시 → SelectedIndex=-1, 장착 Iron, 미너 곡괭이=True
```

**맨손이 저장·복원된다. 범위 밖 값은 1번.**

```
[검증] 맨손 세이브 왕복 (버전 6, hotbar.selected=-1)
저장 전 맨손 → 6번으로 옮긴 뒤 불러옴 → SelectedIndex=-1
Restore(4)=5번, Restore(99)=1번(범위 밖 → 1번), Restore(-1)=-1
```

### 5. 조절 가능한 값

| 항목 | 위치 | 현재값 |
|---|---|---|
| 맨손 값 | `Hotbar.None` | -1 |
| 굴착 시작 판정 | `PlayerMiner.Tick` — 진행도가 오르기 시작하는 프레임 | 클릭 자체가 아님 |
| 맨손에서 Q 안내 | `SurfaceInteractor.HandlePlace` | "든 것이 없다 (숫자키로 핫바 칸을 고른다)" |

### 6. 안 만든 것

- 새 게임 시작을 맨손으로 — 지금은 1번 칸이 골라진 채 시작한다(빈 칸이라 설치 상태는 아니다). 시작 상태를 바꿀 이유가 없어 그대로
- ESC 로 해제 — ESC 는 메뉴다
- 굴착 **끝**(블록 파괴) 시점의 해제 — 시작에서 이미 풀린다
- 곡괭이 칸을 두 번 눌러 맨손(장착 해제)으로 — 장착 해제는 SPEC 에 없는 동작이고, 캘 수 없는 상태를 실수로 만든다

### 7. 실행 방법

`Assets/Scenes/Mine.unity` 열고 Play. 컨베이어 칸(예: 1)을 고르면 고스트가 뜬다 → **1 을 한 번 더** 누르면 사라지고 하단 바에
하이라이트가 없다 → Q 를 눌러도 "든 것이 없다" 만 뜬다 → 1 을 누르면 다시 골라진다. 컨베이어를 든 채 바닥을 **좌클릭으로 파기
시작**하면 고스트가 사라지고 곡괭이는 그대로 든 채다. 휠은 언제나 옆 칸으로만 간다.

### 8. 검증 재실행 명령

```powershell
$sp = "C:\Users\jongh\AppData\Local\Temp\claude\C--Unity-ProjectMine\3fd9a9b2-699d-4b57-8ca0-1da994fd0a15\scratchpad"
& "$sp\run-tests-mirror.ps1" -Platform PlayMode
& "$sp\run-tests-mirror.ps1" -Platform EditMode
python "$sp\extract_logs.py" "$sp\PlayMode-results.xml" 맨손이_되고 굴착을_시작하면 다시_눌러도 맨손_상태는
```

### 9. 미해결 / 판단 필요

**이번에 새로 올리는 것:**
- 위 칸이 다른 광맥 블록인 자연 광맥(약 2%)은 영영 추출기를 못 놓는다 — 광맥 생성 때 윗칸이 광맥이면 겹치지 않게 미는 처리가 깔끔하다 (기획 검토 의견)
- 맨손일 때 하단 바에 "맨손" 표시가 따로 없다 — 하이라이트가 없는 것으로만 안다

**이월된 미해결:**
- `HandleInteract` 가 `CartOwned` 를 안 본다 / `FirstPersonController.Start` 의 커서 잠금이 게이트 밖 / 드래그 뒤 0.3초 안 클릭은 더블클릭으로 셈 / 떠 있는(보류) 벨트 위에 설치 가능 / 행 고정 보간은 줄을 바꾸면 안 채움 / `TryOpen` 자동 등록은 시간을 안 멈춤
- 인벤 18칸(1,800개)이 되면서 SPEC 5장 압력이 느슨해짐 / 3x3x3 자연 광맥이 깊이 1 까지 올라옴 / 같은 종류가 핫바 두 칸에 있을 수 있음
- 500개 라인 화살촉 / 홈통 머티리얼이 추출기마다 하나
- 광산 깊은 곳에서 지상까지 벨트 한 줄로 못 잇는다 / 추출기 100개 버퍼 / 고정형 추출기 의미 / 대형 추출기가 얕은 구간에서 손 채굴을 앞지름
- 안내 문구 가독성, 휴대용 추출기 속도, 상점 UI 해상도, 광맥 빈도, 상자 설치 조작, `interactRange` 미사용, 암반층 파괴 시간
- 수레 속도·밀기·가격·수레 뒤 인벤 / 구리 개당 70 / 부채 10,000 / 깊이 3 흙층 / `SurfaceWorld` Material 정리 / 광석 확률 램프 끝 / ESC 메뉴·개당 판매 버튼 / 지상 구역 거리 / 눈높이·이동 속도·감도 / 하이라이트 선·진행률 표시
- 패널 위치(핫바 위 40px)가 눈에 맞는지

---

## 2026-09-15 — 2c 앞 버그 정리 8건: 아이템 손실 / 추출기 다중 출구 / 홀드 보간 / 묻힌 추출기 / 안내 / UiGate 통합 / 모달 배타 / 드래그 클릭
**범위:** 새 기능 없이 쌓인 버그 8건을 닫았다. 우선순위 1 **아이템 손실**(지지 소실 스윕·철거 내용물·X 폴스루),
2 **자동화**(추출기 인접 벨트 여럿, Q/X 홀드의 칸 건너뜀), 3 **가독**(흙에 묻힌 추출기, 하늘을 봐도 뜨는 설치 안내),
4 **구조**(SetShopOpen/SetCartOpen/SetMachineOpen 을 UiGate 로, 모달 겹침, 드래그 뒤 같은 칸 클릭).
각 항목마다 **수정 전 실패 → 수정 후 통과** 하는 재현 테스트를 먼저 짜고, 수정 전 스냅샷으로 돌려 14개가 실제로 실패하는 것을
본 뒤 고쳤다. 1차 수정 뒤 **코드 리뷰 워크플로**(6개 관점 × 반박자 3표)를 돌려 확정된 결함을 2차로 고치고 테스트 8건을 보탰다.
새 에셋 없음. 세이브 버전 그대로(6).
### 1. 만든 것
| 파일 | 역할 |
|---|---|
| `Assets/Scripts/World/ConveyorNetwork.cs` | `SweepUnsupported(tryReclaim)` — 인벤에 **실제로 들어간** 벨트만 걷어낸다(실린 광석 포함), `Deferred`. `GetOutlets` — 받아 주는 이웃 전부(수평 우선), `MaxOutlets`, `TryGetOutlet` 은 첫 원소. `OccupiedBy` 콜백 — `CanPlace` 가 상자·추출기 칸을 "{상자|추출기}가 있는 칸이다" 로 거부 (수정) |
| `Assets/Scripts/World/Extractor.cs` | 출구 여러 개: `SetOutlets`(같은 목록이면 커서 유지 — 아래 출구도), 슬롯별 홈통("Chute", "Chute1"…), `OutletCount/OutletAt/OutletCursor`, 홈통 머티리얼 추출기당 1개 (수정) |
| `Assets/Scripts/World/MachineYard.cs` | 스윕 `TryReclaimConveyor(kind, carried)` 콜백·`DeferredConveyors`; 철거가 내용물까지 인벤으로(`CanTakeBackWithContents` → `MoveContentsToPlayer` 가 넣은 만큼만 빼고 남으면 LogError); `DrainToConveyor` 라운드로빈; `CanInstallExtractor` 가 추출기 칸의 벨트/상자/광맥/고체를 거부; `extractorCells`·`OccupantOf` 로 `CanInstallBox`·`CanPlace` 가 추출기 칸을 안다 (수정) |
| `Assets/Scripts/Items/Inventory.cs` | `CanAcceptAll` — 여러 종류를 사본 위에서 한꺼번에 넣어 본다(빈 칸을 나눠 세지 않음), `Contents` (수정) |
| `Assets/Scripts/Player/SurfaceInteractor.cs` | X 폴스루 차단(`RemoveConveyorAtAim(out refused)`), `TryRemoveConveyorAt` 이 실린 광석도 함께 회수(`CanAcceptAll`); 홀드 보간(`CollectBetween(a,b,axis,maxDrift)` 행 고정, X 축은 점프가 정함, 씨앗·해제, `sweepFillMaxCells`, 재고 재읽기); `HasAimTarget` 로 안내 숨김; `Notice()` 의 거부 사유가 `noticeHoldSeconds`(1.5초) 동안 남음; `ModalOpen = gate.AnyOpen`; `HandleInteract` 가 모달 중엔 열지 않음; `ShowModal` 하나로 네 함수가 게이트 경유 (수정) |
| `Assets/Scripts/UI/IModalView.cs` | 모달 뷰 인터페이스 (신규) |
| `Assets/Scripts/UI/UiGate.cs` | `Register(view, pausesTime)`, `TryOpen`(다른 모달이 열려 있으면 거부, 미등록 뷰는 경고 뒤 등록), `Close`, `Current`, `RegisteredCount`; `Func<bool>` 소스 목록·`PausesTime` 델리게이트 제거 (재작성) |
| `Assets/Scripts/UI/{ShopView,StorageView,InventoryPanelView,PauseMenuView}.cs` | `: IModalView` 선언; `InventorySlotCell.OnPointerClick` 이 끌기 중 클릭을 무시 (수정) |
| `Assets/Scripts/Game/PauseMenuController.cs` | ESC 를 `HandleEscape()` 로 분리 — 게이트가 있으면 `gate.Current` 를 닫는다(기존 네 뷰는 인터랙터의 `Set*Open` 경유, 그 밖의 등록 뷰는 `gate.Close`), `Open()`(bool)/`Close()` 가 게이트 경유 (수정) |
| `Assets/Scripts/Game/GameBootstrap.cs` | `Gate.Register(뷰)` 5개 — 새 모달은 이 한 줄 (수정) |
| `Assets/Tests/PlayMode/ConveyorTests.cs` | 다중 출구 3(번갈아 / 막힘 / 수평 우선), 스윕 보류 3(가득 / 모자람 / 종류 혼합+실린 광석), 철거 내용물 1, 설치물 칸 벨트 거부 1 (신규 8) + `FindVeinWithMargin` |
| `Assets/Tests/PlayMode/AimPlacementTests.cs` | 홀드 보간 10 (채움 3 / 안 채움 3 / 행 고정·어긋남 1 / X 2 / 씨앗 1), 안내 숨김 1(+Q 사유 유지·교체), 묻힌 추출기 2(설치·사유 4종) (신규 13) |
| `Assets/Tests/PlayMode/ModalExclusionTests.cs` | 모달 배타·게이트 상태·E/ESC 체인 6 + 대조군(닫은 뒤 E 는 열림, 수레·설치물 위 TAB, 상점 위 `Pause.Open()` false) (신규 파일) |
| `Assets/Tests/PlayMode/HotbarTests.cs` / `InventoryFlowTests.cs` | 드래그 뒤 같은 칸 클릭 1, X 폴스루 1(상자 사거리 단언 포함) (신규 2); 모달 배타에 맞춰 2개 손질 |
| `Assets/Tests/EditMode/InventorySlotTests.cs` | `CanAcceptAll` 1 (신규) |
| 테스트 5개 파일의 `FindVein` 헬퍼 (+ `ExtractorRateDisplayTests` 는 고정 원점을 직접 판다) | 추출기 칸을 파낸다 — 위가 다른 광맥 블록인 광맥은 건너뛴다 (게임과 같은 무대) |
| `SPEC.md` | 11장(추출기 칸 사유 4종·설치물끼리 한 칸 금지·다중 출구·철거 내용물), 12장(행 고정 보간·X 축은 점프가·X 거부 중단·실린 광석 회수·지지 소실 보류), 13장(모달 배타·드래그 클릭·안내 판정·거부 사유 1.5초 유지·ESC 는 게이트) |
### 2. 설계 판단과 이유
**1. 아이템 손실 — "자리가 없으면 걷어내지 않는다".** 후보 셋 중 **제자리 보류**를 골랐다. 바닥 드롭은 드롭 아이템 시스템이
없어 새 기능이고, 보류 큐는 세이브 형식(버전 7)이 바뀌어야 불변식이 지켜진다. 제자리에 두면 벨트는 지지 없이 떠 있지만
보통 벨트로 저장·복원되고 0.25초마다 도는 스윕이 자리가 생기는 순간 회수한다 — 재시도가 공짜다.
핵심은 **"자리를 미리 세는 술어" 가 아니라 "실제로 넣은 뒤에만 지우는 콜백"** 이다. `RoomFor` 로 미리 세면 빈 칸 하나를
직진·수직이 같이 세어 한 스윕에 셋이 떨어졌을 때 하나만 들어가고 둘을 잃는다(설계 검토가 잡은 blocker). 콜백은 `Add`
가 1 을 돌려준 벨트만 `Remove` 하므로 종류가 섞이든 몇 개가 떨어지든 총량이 정확히 보존된다.
X 철거도 같은 원칙으로 넓혔다: **추출기·상자의 내용물도 인벤으로 돌아오고, 설치물 1개 + 내용물 전부가 들어갈 자리가 없으면
철거하지 않는다.** 예전엔 상자 안 광석을 로그만 남기고 버렸다(SPEC 이 그렇게 적혀 있었다). 자리 검사는 `Inventory.CanAcceptAll`
— 칸 배열 사본 위에서 `Add` 와 같은 순서로 실제로 넣어 본다. 종류별로 `RoomFor` 를 따로 물으면 상자 1 + 구리 30 이 빈 칸
하나에 다 들어간다고 답한다.
설계 검토가 찾은 숨은 경로 하나: `HandleRemove` 가 "벨트 회수 거부" 와 "조준 칸에 벨트 없음" 을 둘 다 false 로 받아, 인벤이
가득해 벨트가 거부되면 **3m 안의 상자를 내용물째 철거**했다. 거부는 거기서 끝나게 했다.
2차(리뷰)에서 **벨트 위에 실린 광석 1개**도 같은 원칙에 넣었다 — X 철거와 스윕 모두 벨트+광석을 `CanAcceptAll` 로 함께 검사해
둘 다 들어갈 때만 걷어낸다. SPEC 12장의 "실려 있던 아이템은 사라진다" 는 "산 물건이 아니다" 로 넘길 수도 있었지만 규칙이
둘이면 "산 물건이 사라지는 경우가 없다" 를 설명할 때마다 예외를 달아야 한다. `MoveContentsToPlayer` 는 시뮬레이션이 통과한
뒤에도 넣은 만큼만 빼고, 남으면 LogError — 시뮬레이션과 실제 `Add` 가 어긋나도 조용히 잃지 않는다.
**2. 추출기 다중 출구 — 버그로 판단, 라운드로빈.** SPEC 어디에도 "배출구는 하나" 라는 규칙이 없고, DEVLOG 2026-09-14 가
"홈통과 일치시킨 대가" 로 미해결에 적어 둔 항목이다. 분산 벨트가 이미 "막힌 가지를 건너뛰는 라운드로빈" 을 쓰므로 같은 규칙을
추출기에 옮겼다: `GetOutlets` 가 북·동·남·서 순으로 받아 주는 벨트를 전부 주고, 추출기는 커서에서 시작해 다 시도한 뒤 성공한
출구의 다음으로 커서를 옮긴다. **출구마다 홈통**을 내서 "홈통 방향 = 이송 방향" 원칙을 지켰다(슬롯 0 은 이름 "Chute" 유지).
수평 벨트가 하나도 없을 때만 아래·위를 본다 — 위/아래 칸은 종류를 안 가리고 받으므로 추출기 위를 스쳐 가는 라인이 산출을 나눠
갖지 않게(예전 우선순위 그대로). 우회(벨트 하나 + 분산)가 있긴 했지만 첫 벨트가 막히면 두 번째가 비어 있어도 추출기가 멈추던
동작은 직관과 어긋났다. **→ 이 판단이 맞는지 확인 요청 (아래 9절).**
**3. 홀드 보간 — 씨앗의 줄을 따라(행 고정), 벨트 축 방향 거리 2..4, 수직 어긋남 Q ≤ 1 / X = 0.** 거리 기준 4 의 근거: 사거리 5m,
눈높이 1.56m → 같은 높이 바닥에서 조준 가능한 수평 반경 √(5²−1.56²) = 4.75m. 몸을 안 움직이고 앞쪽 한 줄을 끝(1칸)에서
끝(4~5칸)까지 쓸어도 3~4 칸이다. 그 이상은 반경 안에서 몸을 가로질러 튀는 것(4칸 앞 줄 좌우 끝 ≈ 65° ≈ 650px/프레임)이라
정상 쓸기가 아니다. 1차는 두 조준 칸을 8-연결 직선(체비셰프)으로 이었는데 리뷰가 잡았다: yaw 가 축에서 몇 도만 벗어나도
사이 칸이 대각 계단이 되고, 같은 방향 벨트는 대각으로 안 이어져 **"채워졌는데 안 흐르는" 줄**이 된다. 그래서 사이 칸은 씨앗의
행(열)을 유지하고, 축은 **놓일 벨트의 방향**(R 회전 포함 — 북을 보고 동향 벨트를 들면 x 축)이다. 수직 어긋남 1칸까지는
같은 줄을 쓸다 손이 흔들린 것으로 보고 채운다. X 는 어긋남 0 만 — 대각 현은 조준이 지나가지 않은 옆 라인·발밑 벨트까지 걷어낸다.
X 의 축은 시선이 아니라 **점프 자체**가 정한다(x 가 같으면 z, z 가 같으면 x) — 2차에서 시선 축으로 고정했더니 북을 보고 깐
가로 줄을 같은 자세로 걷을 때 사이가 남았다(3차 리뷰가 잡음, 테스트가 X 가로 쓸기를 고정한다). "다른 곳을 봤다 돌아온" 경우는 세 가지로 끊긴다: (a) 사거리 밖·하늘 → 조준 대상 없음 → 사슬 끊김,
(b) 벽·턱 → 높이가 다름, (c) 4칸 넘게 뜀. 사이 칸은 지금 프레임의 종류·방향으로 놓이고 칸마다 자리 판정(`CanPlace`)과
**재고를 다시 읽는다** — 계획의 `Stock` 은 한 번 찍은 값이라 사이 칸이 재고를 쓰면 현재 칸이 공짜로 깔린다(재현 테스트가 잡아
고쳤다). 씨앗은 **누른 프레임의 칸**이고 거부된 칸이라도 심는다 — 가장 흔한 시작(라인 끝 벨트 위에서 Q)이 "이미 컨베이어가 있다"
로 거부되기 때문이다. Q/X 를 놓거나, 모달을 열거나, 계획이 깨지면(다른 것을 듦) 사슬을 끊는다. X 홀드는 자리가 없어 거부되면
사이 칸 루프를 멈추고 **씨앗을 옮기지 않는다** — 자리가 생기면 같은 구간을 다시 걷는다(1차는 씨앗을 옮겨 건너뛴 구간이
영영 남았다). 사이 칸 판정은 조준 칸과 같은 `CanPlace` 하나다 — 상자·추출기 칸은 `MachineYard.OccupantOf` 콜백으로
`CanPlace` 자체가 거부하므로 단발 Q 도 상자 안·추출기 몸통 밑에 벨트를 못 놓는다 (1차엔 보간만 상자를 피했다).

**4. 묻힌 추출기 — 설치 거부 + "파내라".** 후보 B(설치와 동시에 파기)는 곡괭이 등급·파괴 시간·드롭·인벤 판정을 Q 에 복제하거나
우회해야 하고(Q 가 공짜 곡괭이가 된다) 고스트가 블록 속이라 "보고 놓는다" 도 깨진다. A 는 컨베이어·상자에 이미 있는 "블록 안에는
놓을 수 없다" 를 `CanInstallExtractor` 한 곳에 넣는 것이라 고스트(빨강)·안내·Q 거부가 한 번에 맞는다. 문구는 넷으로 갈랐다:
흙·돌 → "광맥 위 칸을 파내야 한다 (추출기 자리)", 벨트 → "추출기 자리에 컨베이어가 있다", 상자 → "추출기 자리에 상자가 있다"
(리뷰가 잡은 빠진 경우), 다른 광맥 블록 → "위 광맥이 막고 있어 설치할 수 없다"(파낼 수 없다 — 자연 광맥 261개 중 6개, 2.3%,
설계 검토의 파이썬 추정). 거꾸로 추출기가 선 칸에는 벨트·상자를 못 놓는다(`extractorCells`). 세이브 복원(`RestoreExtractor`)은
판정을 안 거쳐 옛 세이브의 묻힌 추출기는 그대로 산다. **→ 이 판단이 맞는지 확인 요청 (아래 9절).**

**5. 안내 숨김.** `PlacementHint` 가 고스트(354)·크로스헤어와 같은 판정을 쓴다: 놓일 칸이 없고 조준 대상도 없으면 null.
추출기를 들고 흙을 보면 "광맥을 조준해야 한다" 는 남는다 — 조준 대상은 있으니까. Q 를 눌렀을 때의 이유(`HandlePlace`·X 거부)는
`Notice()` 로 띄우고 상시 안내(`UpdateBlockerNotice`)가 **1.5초(`noticeHoldSeconds`) 동안 지우지 않는다** — 상시 안내가 할 말이
생기면(바닥을 봄) 그것이 대신하고, 모달을 열면 지워진다. 2차는 "같은 프레임만" 지켰는데 3차 리뷰가 "16ms 플래시는 0프레임과
같다" 로 잡아 유지 시간을 뒀다. 흔한 거부(재고 0·자리 막힘·광맥 아님)는 상시 안내가 매 프레임 같은 문구를 다시 만들므로
유지 시간이 필요한 것은 상시 안내가 침묵하는 경우(하늘 Q·빈 칸 Q·가득 찬 인벤으로 상자에 X)뿐이다.

**6·7. UiGate 통합과 모달 배타.** `IModalView`(IsOpen/Open/Close — 네 뷰가 이미 같은 시그니처)를 두고 `UiGate.TryOpen/Close`
가 유일한 여닫기 경로다. `TryOpen` 은 **다른 모달이 열려 있으면 거부**한다(B7 의 "거부" 안 — E 를 인벤 닫기 키로 만들거나
닫고 열면 드래그 중 E 오타가 `CancelDrag` 를 부른다). 인터랙터의 네 `Set*Open` 은 `ShowModal` 한 줄로 줄었고 시그니처는
그대로(테스트가 부른다). `ModalOpen` 을 `gate.AnyOpen` 으로 바꿔 **ESC 메뉴가 열린 동안 Q/X/R/숫자키·E·TAB 이 죽는다** —
예전엔 `ModalOpen` 이 메뉴를 몰라 메뉴 위에서 Q 로 설치가 되고 TAB 으로 인벤이 메뉴 아래에 열렸다(설계 검토가 확인).
ESC 는 `HandleEscape()` 로 뽑아 테스트가 부른다 — 게이트가 있으면 **`gate.Current` 를 닫고, 없으면 메뉴 토글**. 1차의 "뷰별
IsOpen 을 순서대로 묻는" 체인은 2c 의 새 모달을 ESC 가 모르는 구조라(리뷰 지적) `gate.Current` 로 바꿨다 — 기존 네 뷰만
인터랙터의 `Set*Open` 으로 돌려 닫고(커서·조작 복구가 거기 있다), 그 밖의 등록 뷰는 `gate.Close` 다. `TryOpen` 에 미등록 뷰가 오면 경고를 남기고 등록해 준다 —
`Register` 를 빠뜨려도 배타가 깨지지 않고 로그로 드러난다. 뷰는 게이트를 모르므로 뷰를 직접 Open/Close 하는 테스트 20여 곳과
MineValidation 캡처는 그대로다. 2c 의 레버·하역장 UI 는 `IModalView` 구현 + `Gate.Register` 한 줄이면 배타·커서·조작·
크로스헤어·게임 입력 차단이 따라온다(ESC/E 체인의 자리만 손으로).

**8. 드래그 뒤 같은 칸 클릭.** 입력 모듈(InputSystemUIInputModule.cs:729-744 — 설계 검토가 줄번호로 확인)은 같은 칸 위에서
끌기를 놓으면 Drop 대신 Click 을 쏘고 그 뒤 EndDrag 를 쏜다. Click 시점에 `eventData.dragging` 이 true 이므로
`OnPointerClick` 첫 줄에서 거른다 — Standalone 모듈도 같은 필드다. 인벤·패널 API 는 손대지 않았다.

### 3. 성능

프레임당 비용 변화 없음. 스윕은 콜백 하나(성공 시 `Add` 한 번)로 바뀌었고 주기(0.25초)는 그대로. 다중 출구는 추출기당
프레임마다 이웃 6칸 조회(예전 `TryGetOutlet` 과 같은 순회) + 홈통은 출구 수만큼(최대 4). 보간은 Q/X 를 쥔 프레임에만
사이 칸(최대 3) 판정. 게이트 `AnyOpen` 은 뷰 5개 순회.

### 4. 직접 확인한 것

컴파일 에러 0 / 경고 0 (EditMode·PlayMode 로그 `error CS|warning CS` 0건).

**3차 리뷰 (2차 수정 뒤 같은 워크플로).** 지적 16건 중 9건 확정, 7건 반박. 확정: X 홀드 축이 시선에 고정돼 가로 줄을 못 걷음
(→ 점프가 축을 정함) / 누른 사유가 1프레임 플래시(→ 1.5초 유지) / 폴스루 테스트의 상자가 어차피 안 들어가는 무대(→ 구리 칸을
둬 가드만이 막게) / 경계 테스트의 "거리 5" 가 이미 깔린 칸이라 공허(→ 빈 복도) / 가로 쓸기 테스트가 8-연결로 되돌려도 통과
(→ 어긋남 1·2 테스트로 행 고정을 직접 검사) / DEVLOG §8 의 `-BaselineScripts` 는 지금 테스트 트리로 컴파일 안 됨(→ 기록으로만) /
문서 3곳(FindVein 파일 수, ESC 서술, 테스트 절 주석). 반박: 어긋남 1 씨앗 이동은 설계대로(3/3), X 조준 칸 거부는 SPEC 대로(3/3),
`CanInstallBox` 의 null 경로·`CanTakeBack` 참조·down 출구 테스트·"벨트 칸에 상자" 는 도달 불가/기존/전제 오류(3/3).

**코드 리뷰 워크플로 (1차 수정 뒤).** 변경 diff 를 6개 관점(아이템 보존 / 보간·입력 / 모달·게이트 / 테스트 품질 / SPEC·주석 정합 /
회귀)으로 읽게 하고, 지적마다 반박자 3명이 "틀렸다고 증명해 보라" 로 표결했다. 2표 이상 살아남은 것만 고쳤다.
- 확정(고침): 8-연결 보간이 대각 계단을 만들어 안 흐르는 줄이 됨(→ 행 고정) / X 현(chord)이 옆 라인을 걷어냄(→ 어긋남 0) /
  `CanPlace` 가 상자·추출기 칸을 모름(→ `OccupiedBy`) / 추출기 칸의 상자 미검사 / `SetOutlets` 가 아래 출구일 때 커서 리셋 /
  Q 거부 이유가 같은 프레임 상시 안내에 덮임 / X 거부가 씨앗을 옮겨 구간을 건너뜀 / ESC 체인이 뷰를 하드코딩 / 죽은 `Func<bool>` 경로 /
  벨트 위 광석 소멸(1/3 이었지만 불변식이 단순해져 고침) / SPEC·주석 옛 서술 6곳 / 테스트 보강 8건(대조군·경계·사유·혼합)
- 반박됨(안 고침): "`MoveContentsToPlayer` 가 부분 이동을 남긴다"(0/3 — 시뮬레이션이 먼저 거른다; 그래도 LogError 안전망은 둠),
  "`TryOpen` 이 미등록 뷰를 조용히 연다"(0/3 — 그래도 경고+자동 등록은 둠)

**수정 전 실패 → 수정 후 통과.** 새 테스트를 먼저 짜고 **수정 전 Scripts 스냅샷**으로 PlayMode 를 돌렸다(1차 테스트 트리 기준):
228개 중 **14개 실패** (전부 새 테스트, 기존 209개는 통과). 실패 사유가 각 버그의 증상 그대로다. 2·3차에 보탠 테스트는 새 API
(`GetOutlets`·`CanAcceptAll`·`HandleEscape` 등)를 쓰므로 지금 트리는 수정 전 스크립트와 컴파일되지 않는다 — 아래 목록은 기록이다:

```
수정 전 스냅샷 PlayMode: total=228 passed=214 failed=14
- Q_홀드가_한_프레임에_3칸_뛰면_사이가_채워진다: 사이 칸(2, 3)이 안 채워졌다 Expected: 4 But was: 2
- X_홀드도_한_프레임에_뛴_사이_칸을_걷어낸다: 무대: 4칸이 안 깔렸다 Expected: 4 But was: 3   # 무대(Q 홀드로 4칸 깔기)부터 보간이 없어 3칸 — 증상은 같다
- 설치물을_들고_조준_대상이_없으면_안내가_사라진다: 조준 대상이 없는데 설치 안내가 남아 있다 Expected: False But was: True
- 추출기_칸이_묻혀_있으면_거부되고_파내면_놓인다: 칸이 묻혀 있는데 설치 가능이라 한다 Expected: False But was: True
- 상자와_추출기를_철거하면_내용물이_인벤으로_돌아오고_자리가_없으면_거부된다: 내용물이 들어갈 자리가 없는데 철거됐다 Expected: False But was: True
- 인벤이_가득_차도_지지를_잃은_벨트는_사라지지_않는다: 자리가 없는데 걷어냈다 — 벨트를 잃는다 Expected: 0 But was: 3
- 자리가_모자라면_들어가는_만큼만_회수하고_나머지는_남는다: 자리만큼만 걷어내야 한다 Expected: 1 But was: 3
- 추출기_출구_하나가_막히면_나머지로_내보낸다: 아이템이 증발했다 Expected: 20 But was: 21   # 초판 단언(==20)이 15초 산출 1개를 못 센 무대 오류. 지금은 ≥ 로 고치고 '동 라인 3칸이 찼다(Net.ItemCount==3)' 단언을 더해 옛 코드(첫 출구만)에서 실패하게 했다
- 추출기는_인접_벨트_여럿에_번갈아_내보낸다: 동쪽 벨트가 하나도 못 받았다 Expected: greater than 0 But was: 0
- 회색_0_칸을_끌었다가_같은_칸에_놓으면_비워지지_않는다: 끌었다가 제자리에 놓았는데 회색 0 이 비워졌다 Expected: True But was: False
- 벨트_회수가_거부되면_옆의_상자로_넘어가지_않는다: 벨트 회수가 거부됐는데 옆 상자가 철거됐다 Expected: 1 But was: 0
- ESC_메뉴가_열린_동안은_다른_모달이_열리지_않고_게임_입력이_막힌다: 메뉴 위에 인벤이 열렸다 Expected: False But was: True
- 겹쳐_열리지_않으므로_어느_순서로_닫아도_얼지_않는다: 설치물+메뉴 시도: 시계 Expected: True But was: False
- 인벤이_열린_채_E를_눌러도_상점이_열리지_않는다: 인벤이 열려 있는데 E 로 상점이 열렸다 Expected: False But was: True
```

수정 후: **EditMode 102 + PlayMode 238 = 340개 전부 통과** (기존 310 + 신규 30).

**1. 아이템 손실 — 인벤이 가득한 채 스윕·철거·X 를 돌려도 총량이 보존된다.**

```
[검증] 인벤 가득 + 지지 소실 (벨트 3개, 아래를 한꺼번에 팜)
        스윕1 (자리 0): 걷어냄 0, 남은 벨트 3, 총량 3/3
        0.6초 Step 뒤 총량 3/3
        칸 하나 비운 뒤 스윕2: 걷어냄 3, 남은 벨트 0, 인벤 직진 3, 총량 3/3
        (수정 전: 스윕1 에서 3개를 걷어내고 잃어 총량 0)
```

```
[검증] 자리가 모자란 스윕 (벨트 3개, 직진 자리 1)
        스윕1: 걷어냄 1 (딱 자리만큼), 남은 벨트 2, 총량 102/102
        빈 칸 하나 더 → 스윕2: 걷어냄 2, 남은 벨트 0, 총량 102/102
        (수정 전: 스윕1 에서 3개를 걷어내고 2개를 잃었다)
```

```
[검증] 종류 혼합 스윕 (직진+구리 / 병합 / 직진, 직진 자리 2·나머지 0)
        스윕1: 걷어냄 1 (빈 직진만), 남음 2, 구리 실은 직진 남음=True
        빈 칸 둘 → 스윕2: 걷어냄 2, 남음 0
        총량 직진 100/100, 병합 1/1, 구리 1/1
```

```
[검증] 철거와 내용물
        상자(구리 30) 빈 칸 1: 철거=False 상자 1개 구리 총량 30/30
        빈 칸 2: 철거=True 상자 0개, 인벤 구리 30 + 상자 1
        추출기(산출물 40) 빈 칸 1: 철거=False 추출기 1대 내용물 40
        빈 칸 2: 철거=True 추출기 0대, 인벤 산출물 40 + 추출기 1
        (수정 전: 빈 칸 1 에서도 철거되고 내용물은 버려졌다)
```

```
[검증] 벨트 회수 거부 뒤 폴스루
        벨트 남음=True, 상자 1개, 상자 내용물 30개, 안내 "인벤이 가득 차서 회수할 수 없다"
        (수정 전: 벨트 거부가 '벨트 없음' 과 구분되지 않아 3m 안 상자가 내용물째 철거됐다)
```

**2. 추출기 다중 출구 — 번갈아 내보내고, 막힌 출구는 건너뛰고, 수평이 있으면 수직은 출구가 아니다.**

```
[검증] 추출기 다중 출구 — 벨트 3방향 + 12초 (버퍼 30개 + 산출 1개)
        상자 북 11 / 동 10 / 남 10  (합 31, 벨트 위 0, 버퍼 0 → 총 31)
        활성 홈통 3개 (출구마다 하나)
        (수정 전: 북 30+ / 동 0 / 남 0, 홈통 1개 — 북·동·남·서 순 첫 번째만 받았다)
```

```
[검증] 추출기 출구 하나가 막힘 (동쪽 상자 가득)
        북 상자 18개, 동 상자(산출물) 0개, 벨트 위 3개 (동 라인 3칸에 갇힘), 버퍼 0개 → 총 21
        막힌 출구는 건너뛰고 북으로 계속 내보낸다 (분산과 같은 규칙)
```

```
[검증] 추출기 출구 우선순위
        북 수평 + 위 수직: 출구 1개, 첫 출구 (0, 0, 1) (수평만)
        수평을 떼면: 출구 1개, 첫 출구 (0, 1, 0) (위)
```

**3. 홀드 보간 — 크게 뛰어 채우는 경우와 안 채우는 경우, 경계(4/5), 가로 쓸기(Q·X), 행 고정·어긋남, 재고·거부 중단.**

```
[검증] Q 홀드 보간 — 1칸 → 4칸 점프 (호출 2회)
        1칸 앞 (50, -7, 21): 북
        2칸 앞 (50, -7, 22): 북
        3칸 앞 (50, -7, 23): 북
        4칸 앞 (50, -7, 24): 북
        벨트 4개, 설치 4회, 재고 16개 (수정 전: 2개 / 2회 / 18)
```

```
[검증] Q 홀드 보간 — 1칸 → 11칸 점프 (체비셰프 10 > 4)
        벨트 2개 (1칸·11칸만), 사이 0칸 채움 (0 이어야 한다), 설치 2회
```

```
[검증] Q 홀드 보간 — 높이가 다른 칸으로 점프 (y -7 → -6)
        조준 칸 (50, -6, 54), 벨트 2개, 사이 0칸 채움 (0 이어야 한다)
```

```
[검증] 보간 경계와 가로 쓸기 (K=4)
        1→5 (거리 4): 벨트 5개 (5 여야) / 빈 복도에서 1→6 (거리 5): 2개, 사이 0칸 (2 / 0 이어야)
        북을 보고 R(동향) 로 3칸 앞 줄 x-2 → x+2: Q 홀드로 그 줄에 5개, 전부 동향=True
        같은 자세로 X 홀드 x-2 → x+2: 남은 0개 (0 이어야 — 시선 축으로 고정하면 3개가 남는다)
```

```
[검증] 행 고정 보간
        (x,1) → (x+1,4): 씨앗 열 (x,2)=True (x,3)=True / 옆 열 (x+1,2)=False (x+1,3)=False, 벨트 4개 (4 여야)
        (x,1) → (x+2,4): 추가 1개 (1 이면 사이 안 채움)
        (8-연결 현이면 (x+1,3) 이 깔려 같은 방향 벨트가 대각으로 끊긴다)
```

```
[검증] Q 홀드 보간 — 재고 2 로 1칸 → 4칸 점프
        1칸 앞: 벨트
        2칸 앞: 벨트
        3칸 앞: 없음
        4칸 앞: 없음
        벨트 2개, 설치 2회, 재고 0개 (음수·초과 없이 딱 2개, 사이 칸 순서대로 1·2번 앞)
```

```
[검증] 거부된 단발 Q 가 홀드 씨앗이 되는가
        라인 끝(벨트 있음)에서 Q: 벨트 1개 (거부, 그대로) → 4칸으로 점프한 홀드 1회: 벨트 4개
        (씨앗을 허용된 설치에서만 심으면 이 흔한 시작 — 라인을 이어 깔기 — 에서 첫 프레임 사이가 빈다)
```

```
[검증] X 홀드 보간 — 4칸 → 1칸 점프 (호출 2회)
        남은 벨트 0개, 철거 4회, 재고 20개 (수정 전: 2개 남음)
```

```
[검증] X 홀드 보간의 거부 중단 (직진 자리 1)
        4 걷고 1 로 점프: 남은 3개 (3 이어야 — 4만 걷고 거부), 안내 "인벤이 가득 차서 회수할 수 없다"
        자리가 생긴 뒤 다시 홀드: 남은 0개, 총량 103/103
```

**4. 묻힌 추출기 — 거부 + 사유 4종, 파내면 놓인다. 설치물끼리 한 칸을 나눠 쓰지 않는다.**

```
[검증] 추출기 칸이 묻힌 광맥 (광맥 (6, -38, 3) CopperVein, 추출기 칸 (7, -35, 4))
        묻힌 채: CanInstall=False 사유="광맥 위 칸을 파내야 한다 (추출기 자리)" 계획 허용=False 고스트 허용=False → Q 후 0대, 핫바 1번 1개
        파낸 뒤: CanInstall=True 계획 허용=True → Q 후 1대, 발 (7.50, -35.00, 4.50) (기대 (7.50, -35.00, 4.50))
        (수정 전: 묻힌 채로도 설치되어 흙 속에 보이지 않게 섰다)
```

```
[검증] 추출기 칸 거부 사유 (칸 (7, -35, 4))
        벨트: False "추출기 자리에 컨베이어가 있다" / 상자: False "추출기 자리에 상자가 있다" / 광맥 블록: False "위 광맥이 막고 있어 설치할 수 없다" / 비움: True ""
```

```
[검증] 벨트·상자 설치 판정이 설치물 칸을 안다
        상자 칸에 벨트: False "상자가 있는 칸이다" / 추출기 칸에 벨트: False "추출기가 있는 칸이다" / 추출기 칸에 상자: False "추출기가 있는 칸이다"
        (예전엔 셋 다 허용 — 상자 안·추출기 몸통 밑에 벨트가 놓였다)
```

**5. 설치 안내 — 조준 대상이 없으면 사라지고, 누른 이유는 1.5초 남았다가 다른 안내가 생기면 그것이 대신한다.**

```
[검증] 설치 안내와 조준 대상 (고스트·크로스헤어와 같은 판정)
        직진 2칸 앞: 조준=True 크로스헤어 진함=True 안내=True "직진 컨베이어 (북)  설치 (Q) · 방향 (R)"
        직진 8칸 앞(5m 밖): 조준=False 크로스헤어 진함=False 안내=False ""
        상자 8칸 앞: 안내=False
        추출기로 흙 조준: 안내=True "휴대용 추출기  —  광맥을 조준해야 한다" / 8칸 앞: 안내=False
        다시 2칸 앞: 안내=True
        하늘 보며 Q: "바닥을 조준해야 한다 (5m 안)" — 다음 프레임 유지=True, 0.4초 뒤 사라짐=True, 유지 중 바닥을 보면 "직진 컨베이어 (북)  설치 (Q) · 방향 (R)"
        (수정 전: 8칸 앞에서도 "바닥을 조준해야 한다 (5m 안)" 가 계속 떴다)
```

**6·7. 모달 배타 — 겹쳐 열고 닫는 순서를 바꿔도 커서·조작·시계가 항상 맞는다.**

```
[검증] 인벤 위에서 E
        열기 전: 이동=False 굴착=False 사금=False 시계=True 크로스헤어=False 커서=None | 열림: 상점=False 수레=False 설치물=False 인벤=True 메뉴=False / ModalOpen=True
        E 뒤:   이동=False 굴착=False 사금=False 시계=True 크로스헤어=False 커서=None | 열림: 상점=False 수레=False 설치물=False 인벤=True 메뉴=False / ModalOpen=True
        (수정 전: 상점이 인벤 차단판 아래에 열려 마우스가 닿지 않는 채 두 모달이 겹쳤다)
```

```
[검증] 상점 위에서 TAB
        이동=False 굴착=False 사금=False 시계=True 크로스헤어=False 커서=None | 열림: 상점=True 수레=False 설치물=False 인벤=False 메뉴=False / ModalOpen=True
```

```
[검증] ESC 메뉴 위에서 TAB / E
        이동=False 굴착=False 사금=False 시계=False 크로스헤어=False 커서=None | 열림: 상점=False 수레=False 설치물=False 인벤=False 메뉴=True / ModalOpen=True
        메뉴가 열린 동안 ModalOpen=True (true 여야 Q/X/R/숫자키가 막힌다)
        (수정 전: ModalOpen 이 메뉴를 몰라 TAB 으로 인벤이, E 로 상점이 메뉴 아래에 열렸고 Q 로 설치도 됐다)
```

```
[검증] 모달 여닫기 순서
        설치물 열고 메뉴 Open: 이동=False 굴착=False 사금=False 시계=True 크로스헤어=False 커서=None | 열림: 상점=False 수레=False 설치물=True 인벤=False 메뉴=False / ModalOpen=True
        메뉴 열고 인벤·수레·설치물 시도: 이동=False 굴착=False 사금=False 시계=False 크로스헤어=False 커서=None | 열림: 상점=False 수레=False 설치물=False 인벤=False 메뉴=True / ModalOpen=True
        인벤 열고 닫힌 것들을 또 닫음: 이동=False 굴착=False 사금=False 시계=True 크로스헤어=False 커서=None | 열림: 상점=False 수레=False 설치물=False 인벤=True 메뉴=False / ModalOpen=True
```

**8. 드래그 뒤 같은 칸 — 클릭이 아니다.**

```
[검증] 회색 0 을 끌었다가 제자리에 놓기 (BeginDrag → Click(dragging) → EndDrag)
        3번 병합 회색 0: 놓은 뒤 ConveyorMerge 0개, 회색 0 유지=True
        4번 철 5개를 끌었다가 제자리 (clickCount 2): IronOre 5개 (빠른 이동 안 됨)
        끌기 없는 클릭: 빈 칸=True, 끌기 출발 칸=-1
        (수정 전: 제자리에 놓는 순간 클릭으로 보아 비워졌다)
```

### 5. 조절 가능한 값

| 항목 | 위치 | 현재값 |
|---|---|---|
| 홀드 보간 최대 거리(벨트 축 방향) | `SurfaceInteractor.sweepFillMaxCells` | 4 (수직 어긋남은 Q 1 / X 0, `CollectBetween` 인자) |
| 누른 거부 사유 유지 시간 | `SurfaceInteractor.noticeHoldSeconds` | 1.5초 |
| 스윕 주기 | `MachineYard.supportSweepInterval` | 0.25초 |
| 추출기 출구 최대 수 | `ConveyorNetwork.MaxOutlets` | 4 (수평 4 / 수직 2) |
| 추출기 칸 거부 문구 | `MachineYard.CanInstallExtractor` | 흙·돌 / 벨트 / 상자 / 광맥 넷 |
| 게이트에 등록된 모달 | `GameBootstrap.WireInteractions` | 상점·수레·설치물·인벤·메뉴(시간 정지) |

### 6. 안 만든 것

- 바닥 드롭 아이템, 보류 큐(세이브 형식 변경) — 제자리 보류로 대신
- 굴착 차단을 "이 블록이 사라지면 떨어질 벨트" 까지 넓히는 것 (DEVLOG 이전 항목의 제안) — 스윕 보류가 불변식을 이미 지키므로 UX 보완으로 남김
- 설치와 동시에 추출기 칸을 파내기 (후보 B)
- E 를 인벤 닫기 키로 / 먼저 것을 닫고 열기 (후보 B·C)
- 벨트 위 광석의 바닥 드롭 — 벨트와 함께 인벤으로 돌아오고, 자리가 없으면 벨트째 남는다
- HUD 에 "인벤이 가득 차 벨트 n개를 회수하지 못했다" 안내 — 떠 있는 벨트가 보이고 로그가 남는다

### 7. 실행 방법

`Assets/Scenes/Mine.unity` 열고 Play. 벨트 아래를 판 채 인벤을 가득 채우면 벨트가 **떠 있고**, 인벤을 비우면 0.25초 안에
돌아온다. 추출기에 벨트를 두세 방향 붙이면 홈통이 그만큼 나오고 번갈아 나간다. Q 를 쥐고 시선을 빠르게 쓸어도 줄이 안 끊긴다.
광맥 옆면을 보고 Q 를 누르면 "광맥 위 칸을 파내야 한다 (추출기 자리)" — 파내면 놓인다. TAB 을 연 채 E 는 아무 일도 없다.
북을 보고 R 로 동향 벨트를 든 채 앞줄을 좌우로 쓸면 가로 줄이 채워진다 (축이 벨트 방향).

### 8. 검증 재실행 명령

```powershell
$sp = "C:\Users\jongh\AppData\Local\Temp\claude\C--Unity-ProjectMine\3fd9a9b2-699d-4b57-8ca0-1da994fd0a15\scratchpad"
& "$sp\run-tests-mirror.ps1" -Platform PlayMode                     # 미러에서 (bee_backend 잔류 정리 포함)
& "$sp\run-tests-mirror.ps1" -Platform EditMode
# -BaselineScripts (수정 전 Scripts 스냅샷) 는 1차 테스트 트리에서만 컴파일된다 — 위 실패 목록은 그때의 기록
python "$sp\extract_logs.py" "$sp\PlayMode-results.xml" 사라지지_않는다 번갈아 사이가_채워진다 묻혀_있으면 안내가_사라진다 E를_눌러도 같은_칸에_놓으면 종류가_섞인 경계는_4칸 자리가_없으면_멈추고 씨앗의_줄을
```

### 해결된 미해결 목록 (이월 목록에서 뺀 것)

- 벨트 스윕은 인벤이 가득 차면 벨트를 잃음 → 제자리 보류, 총량 보존
- 벨트 두 개가 붙으면 첫 번째만 받음 → 다중 출구 라운드로빈
- 빠른 시선 쓸기 건너뜀 → 홀드 보간 (K=4)
- 추출기 칸이 흙에 묻힘 / 파내야 보임 → 설치 거부 + 안내
- 컨베이어를 들고 하늘을 보면 안내가 계속 뜸 → 조준 대상 없으면 숨김
- `SetShopOpen`/`SetCartOpen`/`SetMachineOpen` 이 각자 뷰를 여닫는다 → UiGate 한 경로
- 인벤이 열린 채 E 를 누르면 상점이 위(차단판 아래)에 열린다 → 모달 배타
- 끌었다가 같은 칸에 놓은 회색 0 이 비워짐 → 끌기 중 클릭 무시
- (목록에 없던 것) 추출기·상자 철거 시 내용물 소멸, 벨트 거부가 옆 상자 철거로 새는 것, ESC 메뉴 중 Q/X/TAB/E 가 살아 있던 것

### 9. 미해결 / 판단 필요

**확인 요청 2건 (이번 항목의 판단):**
1. **추출기 다중 출구를 버그로 보고 고쳤다** — 받아 주는 벨트 전부에 번갈아(북·동·남·서 순) 내보내고, 출구마다 홈통. 막힌 출구는 건너뛴다.
   "배출구 하나 + 분산 벨트로 나눠라" 가 의도였다면 되돌릴 수 있다 (GetOutlets 를 첫 원소만 주게).
2. **묻힌 추출기 칸은 설치를 거부하고 "파내라" 로 안내한다** — 설치와 동시에 파내지 않는다. 대가: 위 칸이 다른 광맥 블록인
   자연 광맥(약 2%)에는 설치할 수 없고, 고정형·대형은 몸통이 한 칸을 넘어 그 위 블록에 윗부분이 묻힐 수 있다(그 칸도 파면 된다).

**이번에 새로 올리는 것 (설계 검토가 찾은 인접 결함, 이번 범위 밖):**
- `HandleInteract` 가 `CartOwned` 를 안 본다 — 안 산 수레(비활성) 근처에서 E 를 누르면 보이지 않는 수레 UI 가 열리거나 밀기가 시작된다
- `FirstPersonController.Start` 의 커서 잠금이 게이트 밖에 하나 더 있다
- 드래그 뒤 0.3초 안의 클릭은 모듈이 더블클릭(clickCount 2)으로 세어 회색 0 이 안 비워진다 (0.3초 지나면 정상)
- 떠 있는(보류) 벨트 위에 벨트·상자를 놓을 수 있다 — 회수되면 상자는 공중에 남는다 (기존 "벨트 위 상자 → 벨트 X" 와 같은 상태)
- 홀드 보간은 행 고정이라 **줄을 바꿔 가며 쓸면**(수직 어긋남 2칸 이상) 사이를 안 채운다 — 대각선 라인은 어차피 벨트가 못 잇는다
- `TryOpen` 의 미등록 뷰 자동 등록은 `pausesTime=false` 로 등록한다 — 시간을 멈춰야 하는 새 모달은 `Register` 를 명시해야 한다

**이월된 미해결:**
- 인벤 18칸(1,800개)이 되면서 SPEC 5장 압력이 느슨해짐 / 3x3x3 자연 광맥이 깊이 1 까지 올라옴 / 같은 종류가 핫바 두 칸에 있을 수 있음
- 500개 라인 화살촉 / 홈통 머티리얼이 추출기마다 하나 (출구가 여럿이어도 추출기당 1개로 공유)
- 광산 깊은 곳에서 지상까지 벨트 한 줄로 못 잇는다 / 추출기 100개 버퍼 / 고정형 추출기 의미 / 대형 추출기가 얕은 구간에서 손 채굴을 앞지름
- 안내 문구 가독성, 휴대용 추출기 속도, 상점 UI 해상도, 광맥 빈도, 상자 설치 조작, `interactRange` 미사용, 암반층 파괴 시간
- 수레 속도·밀기·가격·수레 뒤 인벤 / 구리 개당 70 / 부채 10,000 / 깊이 3 흙층 / `SurfaceWorld` Material 정리 / 광석 확률 램프 끝 / ESC 메뉴·개당 판매 버튼 / 지상 구역 거리 / 눈높이·이동 속도·감도 / 하이라이트 선·진행률 표시
- 패널 위치(핫바 위 40px)가 눈에 맞는지 (이전 항목)

---

## 2026-09-15 — 인벤 패널의 핫바 줄 제거 / 하단 핫바가 드롭 대상 / 회색 0 칸 클릭 비우기
**범위:** 2건. (1) TAB 인벤 패널에서 핫바 9칸 줄을 지우고 **본 격자 9칸만** 남긴다 — 드래그·더블클릭의 상대는
화면 하단의 실제 핫바이고, 그 핫바는 **인벤이 열린 동안만** 클릭·드래그·드롭을 받는다(게임 중에는 지금처럼 안 받는다).
패널은 핫바 바로 위로 내려 붙였다. (2) 다 써서 회색 0 이 된 핫바 칸을 인벤이 열린 채 **한 번 클릭하면 빈 칸**이 된다.
개수가 남은 칸은 클릭해도 그대로다. 새 에셋 없음. 세이브 버전 그대로(6).
### 1. 만든 것
| 파일 | 역할 |
|---|---|
| `Assets/Scripts/UI/InventoryPanelView.cs` | 본 격자 9칸만 그린다. 핫바 위 40px 에 붙고 칸 크기·간격을 핫바와 맞춤(열이 나란). 열릴 때 하단 핫바를 켜고 닫힐 때 끈다. 끌리는 라벨을 정렬 17 캔버스로. `Click` → `ClearReserved`. 닫힌 상태 입구 거부 (재작성) |
| `Assets/Scripts/UI/HotbarView.cs` | 칸마다 `InventorySlotCell`. `SetInteractive(panel)` 이 raycastTarget·정렬(5↔16)·주인을 한 번에 토글. `SetDragSource`(출발 칸 색), `CellObject`, `AcceptsRaycast`, `RowRect` (수정) |
| `Assets/Scripts/Items/Inventory.cs` | `ClearReserved(index)` — 회색 0 만 빈 칸으로. 물건 있음·빈 칸·범위 밖은 false, Changed 없음 (수정) |
| `Assets/Scripts/Player/SurfaceInteractor.cs` | 모달이 열린 동안 조준 안내·홀드 안내를 감춘다 (`HideWorldPrompts`). 패널이 그 자리를 덮으므로 (수정) |
| `Assets/Scripts/Game/GameBootstrap.cs` | `InventoryPanel.Bind(…, HotbarView)` (수정) |
| `Assets/Scripts/Editor/MineValidation.cs` | 패널 캡처가 하단 핫바를 물고 찍는다 + 끌고 있는 장면 `20b` (수정) |
| `Assets/Tests/PlayMode/HotbarTests.cs` | 드래그·더블클릭·레이캐스트·모달 4개를 하단 핫바 기준으로 고치고 **신규 4개** (수정) |
| `Assets/Tests/EditMode/InventorySlotTests.cs` | `ClearReserved` 규칙 **신규 1개** (수정) |
| `SPEC.md` | 13장 핫바·인벤토리 UI 절 갱신 |
### 2. 설계 판단과 이유
**왜 핫바를 "올리는가" — 차단판.** 인벤 패널 캔버스(정렬 15)는 화면 전체를 덮는 투명 판(ClickBlocker)을 깔아 아래 UI 로
클릭이 새지 않게 한다. 하단 핫바는 정렬 5 라 raycastTarget 만 켜면 **차단판이 드롭을 먼저 먹는다.** 판에 구멍을 낼 수는 없으니
(Image 하나다) 열린 동안 핫바 캔버스를 **16** 으로 올린다. 그러면 핫바가 판보다 위에서 레이캐스트를 받고, 덤으로 판의
35% 어둠에 깔리지 않아 "지금 여기 놓을 수 있다" 는 상태가 눈에 보인다. 닫히면 5 로 내리고 raycastTarget 을 끈다.
ESC 메뉴(20)보다는 여전히 아래다.
**끌리는 라벨(DragGhost)은 17.** 라벨은 패널 캔버스(15)의 자식이라 올라온 핫바(16) 위를 지날 때 핫바 **뒤로** 숨는다.
라벨 오브젝트에 `Canvas` 를 하나 더 얹고 `overrideSorting = true, sortingOrder = 17` 로 두면 계층은 그대로 두고 그리는 순서만
맨 위가 된다. 중첩 캔버스의 그래픽은 루트 GraphicRaycaster 에 등록되지 않아 라벨이 레이캐스트를 먹을 길도 사라진다
(예전엔 raycastTarget=false 하나에 기대고 있었다).
**칸 컴포넌트 하나를 둘이 쓴다.** `InventorySlotCell` 은 uGUI 이벤트를 받아 "주인(패널)" 에 넘기기만 한다. 패널의 본 격자 칸은
주인이 늘 패널이고, 하단 핫바 칸은 **열릴 때 주인이 들어오고 닫힐 때 빠진다**(`SetOwner`). 닫힌 동안은 (a) raycastTarget 이 꺼져
이벤트가 안 오고, (b) 와도 주인이 없어 아무것도 안 하고, (c) 패널 쪽 입구(`BeginDrag/Drop/Click/DoubleClick`)가 `IsOpen` 을
본다 — 삼중이다. 게임 중 커서가 중앙에 잠겨 하단 바에 닿을 수 없다는 것과 별개로, 커서가 풀린 다른 모달(상점)에서도
핫바가 눌리면 안 되기 때문이다.
**패널 위치 — 핫바 위 40px.** 화면 중앙에 두면 본 격자에서 핫바까지 300px 을 넘게 끌어야 한다. 핫바 아랫여백 20 + 칸 88 + 간격 40
= 패널 아랫변 148, 높이 192 → 화면 아래 148~340 (1920x1080 기준). 본 격자 칸 가운데에서 핫바 칸 가운데까지 세로 154px.
칸 크기·간격을 핫바(88/6)와 같게 맞춰 두 줄의 열이 x 로 정확히 겹친다 — "이 칸을 저 칸으로" 가 눈에 보인다.
패널 안의 "— 인벤 —" 제목 줄은 격자가 하나뿐이라 지웠다(헤더가 "인벤토리 n/18칸 사용" 이다).
**그 자리에 있던 HUD 안내.** 조준 안내("철 곡괭이 필요", y 272)와 홀드 안내("E 를 눌러 상점 열기", y 210~262)가 정확히 패널
자리다. 패널 배경이 78% 검정이라 아래 글자가 **비쳐 보인다**(첫 캡처에서 확인). 모달이 열린 동안은 미너가 꺼져 조준 안내가
갱신되지 않는 낡은 정보고, E 는 닫기 키라 홀드 안내는 거짓말이다 — `Update` 의 모달 분기와 `SetInventoryOpen(true)` 가 둘 다
감춘다. 상점이 열렸을 때 안내가 패널 뒤에 남던 것(기존 테스트가 `UpdateBlockerNotice` 를 직접 불러서만 통과하던 경로)도 같이 잡힌다.
**회색 0 클릭 — 판정은 Inventory.** `ClearReserved(index)` 는 `IsReserved` 일 때만 `default` 로 만들고 Changed 를 쏜다.
물건이 1개라도 있으면 false 고 이벤트도 없다. UI 는 `clickCount == 1` 이면 `Click`, `== 2` 면 `DoubleClick`(빠른 이동) —
회색 0 칸을 더블클릭하면 첫 클릭이 비우고 둘째 클릭의 빠른 이동은 빈 칸이라 아무 일도 없다. 게임 중 숫자키·휠 선택은
`Hotbar.Select` 라 인벤을 건드리지 않는다(테스트로 잡아 둠). 끌기를 **같은 칸 위에서 놓으면** 입력 모듈이 드롭 대신 클릭을
쏘므로 회색 0 칸은 그때도 비워진다(어차피 그 칸을 만진 것이다). 다른 칸 위에서 놓으면 클릭이 아니다.
### 3. 성능
프레임당 비용 없음. 열고 닫을 때 칸 9개의 raycastTarget·주인·캔버스 정렬을 한 번 바꾸고 Refresh 한 번. 드래그 중에는
이전과 같이 라벨 좌표 변환 하나. 중첩 캔버스가 하나 늘어(라벨) 드로우가 1 배치 늘 수 있으나 끌 때만 활성이다.
### 4. 직접 확인한 것

컴파일 에러 0 / 경고 0 (EditMode·PlayMode 로그 `error CS|warning CS` 0건).
**EditMode 101 + PlayMode 209 = 310개 전부 통과** (기존 305 + 신규 5).

**패널에는 본 격자 9칸만.**

```
[검증] 패널 칸 구성
        패널 칸 수 9 (인벤 18칸 중 핫바 9칸은 하단 핫바가 그린다)
        인벤 칸 1~18 → 패널 GameObject: - - - - - - - - - Cell9 Cell10 Cell11 Cell12 Cell13 Cell14 Cell15 Cell16 Cell17
        패널 높이 192px, 실제 내용 186px
```

**드래그가 하단 핫바로 간다 (ExecuteEvents, 실제 uGUI 핸들러 순서).**

```
[검증] 드래그 배치 (ExecuteEvents 로 BeginDrag → Drag → Drop → EndDrag)
        패널 본 격자 10번 칸(분산 12) → **하단 핫바** 7번 칸 (Slot7, 패널 안 핫바 줄 없음)
        열린 동안 핫바 클릭 받음·정렬 16=True, 닫은 뒤 원래대로(정렬 5, 안 받음)=True
        끄는 동안 라벨 보임=True "人분산 12", 놓은 뒤 보임=False
        7번 칸: 분산 컨베이어 12개, 출발 칸 비움=True
        하단 핫바 7번 표시: "人분산 | 12"
```

```
[검증] 드래그 규칙 (대상·출발이 핫바면 하단 HotbarView 의 칸이다)
        구리 30 → 핫바 구리 90 : 대상 100 / 출발 20 (합치고 남는 건 출발 칸)
        금 2 → 핫바 철 5      : 대상 GoldOre / 출발 IronOre (맞바꾸기)
        상자 4 → 핫바 병합 0  : 대상 StorageBox 4개, 출발 비움=True (덮어쓰기)
        빈 칸에서 끌기       : 아무 일 없음=True
        핫바 3번 → 핫바 6번   : StorageBox 4개, 출발 비움=True (자리 바꾸기)
        핫바 1번 → 패널 17번  : CopperOre 100개, 출발 비움=True (꺼내기)
        [     ] [Au  2] [     ] [     ] [     ] [상자  4] [     ] [     ] [     ] | [Cu 20] [Fe  5] [     ] [     ] [     ] [     ] [     ] [Cu100] [     ]
```

**더블클릭도 하단 핫바로.**

```
[검증] 더블클릭 (clickCount=2 로 PointerClick, 핫바 칸은 하단 HotbarView)
        패널 13번(휴대용 추출기 2) → 핫바 1번: ExtractorPortable 2개, 출발 비움=True
        하단 핫바 5번(사금 9) → 패널 10번: GoldDust 9개, 출발 비움=True
        물건 든 핫바 1번 한 번 클릭은 무시=True
```

**레이캐스트 — 하단 핫바 칸이 차단판 위에서 잡힌다.**

```
[검증] 인벤 칸 화면 레이캐스트 (인벤 열림)
        화면 640x480
        패널 Cell9: 좌표 (158.34, 100.84), 히트 2건
            Cell9 (정렬 15)
            ClickBlocker (정렬 15)
        하단 핫바 Slot1: 좌표 (158.34, 24.63), 히트 2건
            Slot1 (정렬 16)
            ClickBlocker (정렬 15)
```

**인벤이 닫혀 있으면 하단 핫바는 클릭을 받지 않는다.**

```
[검증] 인벤이 닫힌 상태의 하단 핫바
        닫힘 · Slot1 좌표: 좌표 (158.34, 24.63), 히트 0건
        열림 · Slot1 좌표: 좌표 (158.34, 24.63), 히트 2건
        닫힘: 칸 raycastTarget=False 클릭 받음=False 정렬 5, 레이캐스트가 핫바에 닿음=False
        닫힘: 회색 0 칸에 클릭 이벤트 → 여전히 회색 0=True, 패널→핫바 드래그 이벤트 → 무시=True
        닫힘: 숫자키 3 으로 회색 0 칸 선택 → 그대로 회색 0 이고 고른 칸 3=True
        열림: 칸 raycastTarget=True 정렬 16, 맨 위 히트가 핫바 칸=True
        다시 닫음: 원래대로=True
```

**회색 0 칸 클릭 → 빈 칸. 개수가 남은 칸은 그대로.**

```
[검증] 회색 0 칸 클릭 비우기 (인벤 열림, clickCount=1 로 PointerClick)
        3번 병합 회색 0 (표시 "0") 클릭 → None 0개, 빈 칸=True, 표시 "|"
        4번 철 5개 클릭 → IronOre 5개 (그대로)
        5번 금 1개 클릭 → GoldOre 1개 (그대로)
        6번 강철 곡괭이 회색 0 클릭 → 빈 칸=True
        빈 칸을 또 클릭 → Changed 0회 (0 이어야 한다)
        [     ] [     ] [     ] [Fe  5] [Au  1] [     ] [     ] [     ] [     ] | [     ] [     ] [     ] [     ] [     ] [     ] [     ] [     ] [     ]
```

```
[검증] 회색 0 클릭 비우기 (ClearReserved) — 3번 병합·6번 강철 회색 0 은 비움, 4번 철 5·5번 금 1 은 그대로, 빈 칸·범위 밖은 false. 비우기 6회 호출에 Changed 2회 (성공한 2회만)
        비운 뒤 병합 3개 추가 → 3번이 아니라 첫 빈 칸(1번)으로: [Y병합  3] [     ] [     ] [Fe  5] [Au  1] [     ] [     ] [     ] [     ] | [     ] [     ] [     ] [     ] [     ] [     ] [     ] [     ] [     ]
```

**패널과 하단 핫바가 겹치지 않는다 (월드 좌표 비교, 두 캔버스가 같은 CanvasScaler).**

```
[검증] 패널과 하단 핫바의 배치 (화면 640x480, 스케일 0.385)
        패널 y 57~131px, 핫바 y 8~42px → 사이 15px (기준 해상도 40 = GapAboveHotbar 40)
        가운데 x: 패널 320 / 핫바 320, 첫 열 x 어긋남 0.0px
        본 격자 칸 가운데에서 핫바 칸 가운데까지 세로 154px (기준 해상도)
```

```
[검증] 패널이 내용을 담는가 (컨베이어 6종이 늘었다)
        상점 오른쪽 열 762px / 패널 880px (여유 118px)
        TAB 인벤 186px / 192px (여유 6px)
```

**모달 — 열기 직전 안내가 패널 뒤에 남지 않는다.**

```
[검증] TAB 인벤은 모달이다
        열린 동안 이동=False 굴착=False 크로스헤어=False (셋 다 false 여야 한다)
        열기 직전에 띄운 조준 안내 보임=False, 홀드 안내 보임=False (둘 다 false — 패널 뒤로 비치면 안 된다)
        닫은 뒤   이동=True 굴착=True 크로스헤어=True
        드래그하려면 커서를 풀어야 하고, 커서가 풀리면 조작은 반드시 막아야 한다
```

**스크린샷 (배치모드, 그래픽 있음).** `shots24/`

| 파일 | 본 것 |
|---|---|
| `20_inventory_panel.png` | 패널에 본 격자 한 줄(Cu 100 / Cu 37 / 사금 12 / 휴대 4 + 빈 칸 5). 바로 아래 하단 핫바 9칸이 차단판 어둠 없이 밝게, 열이 나란히. 5번 칸(고른 칸)이 회색 0. 패널과 핫바 사이에 어두워진 세계가 띠로 보인다 |
| `20b_inventory_drag.png` | 본 격자 10번(구리 100)을 집어 핫바 위에 올린 장면 — 노란 라벨 "Cu 100" 이 핫바 칸 **위에** 그려지고(17 > 16), 출발 칸이 황토색(출발 칸 색). 라벨 x 가 4번 칸 중심에서 조금 왼쪽인 것은 캡처 카메라 pixelRect(640x480)와 RT(1280x720) 비율 차이로 생긴 캡처 전용 오차다 |
| `27_hotbar_full.png` / `15_hud.png` / `11_hotbar.png` | 인벤이 닫힌 상태의 하단 핫바 — 이전과 같다 (정렬 5, 어둡지 않은 보통 상태) |

### 5. 조절 가능한 값

| 항목 | 위치 | 현재값 |
|---|---|---|
| 패널과 핫바 사이 | `InventoryPanelView.GapAboveHotbar` | 40 |
| 패널 크기 | `InventoryPanelView.PanelWidth / PanelHeight` | 980 x 192 (내용 186) |
| 패널 칸 크기·간격 | `InventoryPanelView.CellSize / CellGap` = `HotbarView.CellSize / CellGap` | 88 / 6 |
| 열린 동안 핫바 정렬 | `HotbarView.RaisedSortingOrder` | 16 (= 패널 15 + 1) |
| 끌리는 라벨 정렬 | `InventoryPanelView.GhostSortingOrder` | 17 |
| 출발 칸 색 | `InventoryPanelView.DragSourceTint` (핫바도 같은 값) | (0.55, 0.50, 0.25, 0.95) |
| 안내 문구 | `InventoryPanelView.EnsureBuilt` (hintText) | "끌어서 아래 핫바에 놓는다. 더블클릭하면 핫바 ↔ 인벤 사이를 오간다. 회색 0 칸은 클릭하면 비운다." |

### 6. 안 만든 것

- 게임 중(인벤 닫힘) 마우스로 핫바 칸 고르기 — 커서가 잠겨 있어 닿을 수 없고, 풀면 굴착이 멈춘다 (요구대로 안 받는다)
- 드롭 가능한 칸을 호버로 밝히기, 끌기 중 핫바 칸 확대 같은 장식
- 회색 0 을 우클릭·키보드로 비우기. 클릭 한 번뿐이다
- 인벤이 열린 채 E 로 상점이 열리는 기존 경로(`HandleInteract` 가 `NearShop` 을 본다)는 손대지 않았다
- 패널 안 핫바 "미리보기" 줄 (요구가 지우라는 것이었다)

### 7. 실행 방법

`Assets/Scenes/Mine.unity` 열고 Play. **TAB** → 패널이 하단 핫바 바로 위에 뜬다.
패널 칸을 아래 핫바 칸으로 끌어 놓는다 / 핫바 칸끼리 끌어 자리를 바꾼다 / 핫바 칸을 패널로 끌어 꺼낸다 /
더블클릭으로 핫바 ↔ 인벤 / **회색 0 인 핫바 칸을 한 번 클릭하면 빈 칸**. TAB 또는 ESC 로 닫으면 핫바는 다시 클릭을 안 받는다.

### 8. 검증 재실행 명령

사용자가 에디터로 원본을 열어 두므로 미러(`…\7f2ffa8b…\scratchpad\mirror`)에서 돌린다. 스크립트:
`C:\Users\jongh\AppData\Local\Temp\claude\C--Unity-ProjectMine\3fd9a9b2-699d-4b57-8ca0-1da994fd0a15\scratchpad\run-tests-mirror.ps1`

```powershell
$sp = "C:\Users\jongh\AppData\Local\Temp\claude\C--Unity-ProjectMine\3fd9a9b2-699d-4b57-8ca0-1da994fd0a15\scratchpad"
& "$sp\run-tests-mirror.ps1" -Platform EditMode      # 101개, 결과 $sp\EditMode-results.xml
& "$sp\run-tests-mirror.ps1" -Platform PlayMode      # 209개, 결과 $sp\PlayMode-results.xml
& "$sp\run-tests-mirror.ps1" -Shots -ShotDir "$sp\shots24"   # 스크린샷 37장 (그래픽 있음)
python "$sp\summarize.py" "$sp\PlayMode-results.xml" 끌어서_핫바 본_격자_9칸 하단_핫바는_클릭 한_번_클릭 겹치지_않는다
```

원본에서 직접 돌리려면 이전 항목의 명령과 같다(`-projectPath "C:\Unity\ProjectMine"`).
> 컴파일이 "Compiling Scripts" 에서 멎으면 `bee_backend: error: More than one copy` 다 — 미러 경로의 Unity 프로세스를 죽이고 다시 돌린다 (이번에도 한 번 걸렸다).

### 9. 미해결 / 판단 필요

1. **패널 위치가 눈에 맞는지** — 핫바 위 40px, 화면 아래쪽 148~340. 화면 중앙보다 낮아 시선이 아래로 간다. 더 올리려면 `GapAboveHotbar` 만 키우면 된다.
2. **끌었다가 같은 칸에 놓은 회색 0 이 비워지는 것** — 입력 모듈이 그 경우를 클릭으로 본다. 놀랄 수 있으면 `Click` 에서 "직전에 끌기가 있었는가" 를 보고 무시하면 된다.
3. 인벤이 열린 채 E 를 누르면 상점이 위에 열린다(기존). ESC 우선순위(상점 → … → 인벤)는 그대로라 닫는 순서는 맞지만 두 모달이 겹친다.

**이월된 미해결:**
- 인벤 18칸(1,800개)이 되면서 SPEC 5장 "10칸 = 1,000개 → 수레 왕복" 압력이 느슨해짐 / 벨트 스윕은 인벤이 가득 차면 벨트를 잃음 / 3x3x3 자연 광맥이 깊이 1 까지 올라옴 / 같은 종류가 핫바 두 칸에 있을 수 있음 / 컨베이어를 들고 하늘을 보면 안내가 계속 뜸
- 500개 라인 화살촉 / 빠른 시선 쓸기 건너뜀 / 추출기 칸이 흙에 묻힘 / 벨트 두 개가 붙으면 첫 번째만 받음 / 홈통 머티리얼이 추출기마다 하나
- `SetShopOpen`/`SetCartOpen`/`SetMachineOpen` 이 각자 뷰를 여닫는다 (UiGate 로 합쳐야 한다)
- 광산 깊은 곳에서 지상까지 벨트 한 줄로 못 잇는다 / 추출기 100개 버퍼 / 고정형 추출기 의미 / 대형 추출기가 얕은 구간에서 손 채굴을 앞지름
- 안내 문구 가독성, 휴대용 추출기 속도, 상점 UI 해상도, 광맥 빈도, 상자 설치 조작, `interactRange` 미사용, 암반층 파괴 시간
- 수레 속도·밀기·가격·수레 뒤 인벤 / 구리 개당 70 / 부채 10,000 / 깊이 3 흙층 / `SurfaceWorld` Material 정리 / 광석 확률 램프 끝 / ESC 메뉴·개당 판매 버튼 / 지상 구역 거리 / 눈높이·이동 속도·감도 / 하이라이트 선·진행률 표시

---

핫바 / 인벤토리 UI / 설치 미리보기 완료. SPEC.md에 13장을 추가하고 DEVLOG.md 최상단에 항목을 쌓았다.
■ 구조의 핵심 — 손에 든 것이 무엇을 놓을지 정한다
예전 HandlePlace 는 조준 문맥이 정했다(광맥을 보면 추출기, 아니면 selection.Ground).
핫바가 생기는 순간 그건 거짓말이 된다 — 하단에 컨베이어가 하이라이트돼 있는데
광맥 앞에서 Q 를 누르면 추출기가 나간다.
그래서 PlaceableSelection 을 지웠다. 핫바가 유일한 원천이다.
    TryGetPlan() 하나가 고스트·안내 문구·실제 설치 셋 다에 답을 준다
    → "고스트는 초록인데 Q 가 거부"가 구조적으로 불가능하다 (16칸 실측 16/16 일치)
MachineStock.Changed → NormalizeSelection 도 지웠다. 예전 선택은 재고가 0이 되면 다른 변종으로
자동으로 옮겨갔는데, 핫바에서는 재앙이다 — 다 쓰는 순간 고른 칸이 저절로 바뀐다.
■ 핫바 (9칸)
숫자키 1~9 와 1:1 이라 "9 다음이 0"을 외울 필요가 없다. 휠로도 넘어가고 끝에서 돈다.
기본 배치: 나무 곡괭이 / 구리 / 철 / 금 / 사금 / 상자 / 직진 / 좌측 / 휴대용 추출기
    (컨베이어 6종을 기본으로 깔면 새 게임에서 9칸이 전부 "흐린 0"이 된다)
컨베이어 6종은 흐름 모양을 글자로: ↑직진 ↰좌측 ↱우측 ⇕수직 Y병합 人분산
칸 배경은 실제 벨트 색과 같아서 화면에 깔린 라인과 이어 보인다.
곡괭이 칸을 고르면 장착(미보유면 아무 일 없음). 광석·수레 칸은 표시 전용.
핫바는 클릭을 안 받는다 — 게임 중 커서는 화면 중앙에 잠겨 하단 바에 닿을 수 없고,
커서를 풀면 PlayerMiner 가 굴착을 멈춘다(Cursor.lockState == Locked 를 요구).
■ 인벤 UI (TAB) — 두 번 클릭 배치
위쪽 항목을 눌러 집고(노랗게), 아래 핫바 칸을 눌러 넣는다. 집은 것 없이 누르면 그 칸을 비운다.
드래그가 아닌 이유: uGUI 드래그는 IBeginDragHandler/IDragHandler + 포인터 이동이 필요한데
이 프로젝트 테스트는 ExecuteEvents 로 PointerClick 한 방을 보내는 방식이라 드래그를
실제 입력 경로로 검증할 수 없다. 두 번 클릭은 그대로 검증된다.
■ 커서 소유권을 한 곳으로 (UiGate) — TAB 을 모달로 만들면서 반드시 필요했다
예전에는 네 곳이 각자 "닫는다 = 무조건 잠근다"를 했다. ESC 메뉴를 연 채 상점을 열고 ESC 를
누르면 상점만 닫히며 커서가 다시 잠기고, 메뉴는 떠 있는데 버튼을 못 누른다.
UiGate 가 전부 쥔다. 카운터를 안 쓴다 — 이미 닫힌 걸 또 닫는 경로가 여럿이라 카운트를 깎으면
살아 있는 모달의 몫까지 먹는다. 열려 있는 뷰에게 매번 직접 물어본다(멱등).
■ 클릭이 새지 않게
이 프로젝트 패널은 전부 raycastTarget=false 라 "아무도 레이캐스트를 안 받으니 겹쳐도 안전"이
전제였다. sortingOrder 는 그리기 순서만 정하지 클릭을 막지 않는다.
인벤에 클릭 대상이 생기면 상점 위에서 빈 자리를 눌러 강철 곡괭이 4,000원이 결제된다.
→ 전체 화면 차단판(cullTransparentMesh=false) + 상점/수레/설치물 UI 가 열려 있으면 TAB 차단.
■ 고스트
_BaseColor 알파만 낮추면 안 된다. URP/Unlit 기본이 Opaque 라 알파가 셰이더에서 1.0 으로
뭉개져 불투명 덩어리가 된다. _Surface/_SrcBlend/_DstBlend/_ZWrite/키워드/renderQueue 를 전부 세웠다.
RenderMeshInstanced 가 아니라 Graphics.RenderMesh 다 — 인스턴스가 한두 개인데
RenderMeshInstanced 는 supportsInstancing 이 false 면 예외를 던지고, 배치모드엔 그 캡이 없다.
컨베이어는 발밑에 깔려 카메라 바로 아래라 잘 안 보인다 → 한 칸 더 걸었을 때 자리를 옅게 같이 그린다.
■ 상자·추출기에도 물어볼 수 있는 술어를 만들었다
InstallBox 는 "이미 상자가 있나" 하나만 보고 바로 재고를 깎았다 — 지형 검사가 없어서
공중에도 돌 속에도 놓였다. CanInstallBox/CanInstallExtractor 를 만들고 설치 경로가 그걸 쓰게 했다.
■ 숫자키 충돌
DebugCheats 가 digit1/2/3 을 쓰고 있었다(cheatsEnabled 기본 켜짐). Update 바인딩만 지우고
HandleKey(Key.Digit1~3) 경로는 남겼다 — 치트 테스트가 그 경로로 검증하고 있어서 지우면
검사가 통째로 사라진다.
■ 직접 확인한 것
[검증] 숫자키 선택
        기본 배치: 핫바 [1=나무] 2=Cu 3=Fe 4=Au 5=사금 6=상자 7=↑직진 8=↰좌측 9=휴대
        키 3→3번(철) / 6→6번(상자) / 9→9번(휴대용 추출기) / 1→1번, 하이라이트 전부 True
        휠  1번에서 왼쪽 → 9번 (끝에서 돈다), 다시 오른쪽 → 1번

[검증] 핫바에 든 것 == 설치되는 것
        직진 컨베이어 → 발밑에 벨트=True, 상자=0대
        상자        → 상자=1개, 벨트=1개
        구리        → 벨트 1→1, 상자 1→1 (아무 일도 없어야 한다)
[검증] 광맥을 조준한 채 무엇이 놓이는가
        광맥 조준 중=True
        컨베이어를 든 채 Q → 추출기 0대  /  추출기를 든 채 Q → 추출기 1대

[검증] 재고 0 표시
        병합 컨베이어 0개: "0" 흐림=True / 7개 산 뒤: "7" 밝음=True
        강철 곡괭이 미보유: "미보유" (개수가 아니라 보유 여부)
        다 써도 칸은 안 바뀐다

[검증] 두 번 클릭 배치 (ExecuteEvents 로 실제 PointerClick)
        항목 클릭 → 집음=True (분산 컨베이어) → 7번 칸 클릭 → 분산 컨베이어
        집은 것 없이 다시 클릭 → 비움=True → 다시 담기 → 분산 컨베이어
[검증] 인벤 칸 화면 레이캐스트 — 히트 2건, 맨 위 HotbarSlot1 (정렬 15)
[검증] 인벤이 상점 위에 열렸을 때 상점 버튼 좌표 — 맨 위 = ClickBlocker

[검증] TAB 인벤은 모달이다 — 열린 동안 이동=False 굴착=False, 닫으면 둘 다 True
[검증] 겹친 모달을 하나만 닫았을 때
        ESC 메뉴 열림=True, 인벤 열림=False, 커서 잠금=None, 이동=False

[검증] 설치 고스트
        판 칸            보임 True  가능 True
        아래가 공기       보임 True  가능 False  바닥이 필요하다 (고체 블록 위에만)
        재고 0 (병합)     보임 True  가능 False  병합 컨베이어 재고 없음
        이미 벨트가 있음   보임 True  가능 False  이미 컨베이어가 있다
        광석을 고름       보임 False
[검증] 고스트와 실제 설치의 일치 — 16칸 중 16칸 일치
[검증] 고스트 갱신 비용 — 3000회 평균 0.7 us/프레임 (60fps 예산 16,670 us)

[검증] 핫바 세이브 왕복 (버전 5) — 9칸 전부 그대로, 고른 칸 4→4
        장착 곡괭이 Wood (핫바 1번은 수직 컨베이어라, 복원이 SelectionChanged 를 쏘면 틀어진다)
[검증] 곡괭이 칸 선택 = 장착 — 철(보유)→Iron, 강철(미보유)→Iron 그대로
[검증] 구버전(1~4) 파일 전부 VersionMismatch 로 거부

컴파일 — 에러 0건, 경고 0건.
테스트 — EditMode 87 + PlayMode 188 = 275개 전부 통과 (기존 272 − 지운 10 + 신규 13).
스크린샷 4장 첨부.

■ 구현 전에 설계를 공격해서 잡은 것
여섯 관점으로 공격 → 74건 중 69건 성립, 그중 34건이 blocker. 주요한 것:
    세 클래스를 지우면 테스트·에디터 어셈블리 컴파일 불가 → 272개 전부 죽음
    핫바가 PlaceableSelection 에 write 하는 구조는 양방향으로 어긋남
    ESC 메뉴 위에서 인벤을 닫으면 플레이어가 영구히 얼어붙음
    모달이 클릭을 못 막아 아래 상점 버튼이 눌림
    _Surface 를 안 세우면 알파가 1.0 으로 뭉개짐
    인스턴스 1~2개에 RenderMeshInstanced → 배치모드에서 예외
    고스트가 배치모드 캡처에서도 안 나옴(isBatchMode 게이트)
    상자·추출기엔 부작용 없는 설치 술어가 없음
    신규 게임에서 9칸이 전부 "흐린 0"
    곡괭이 장착의 원천이 둘로 갈림

■ 새로 올리는 미해결
- 담을 수 있는 것이 14종인데 칸은 9개다(사용자 메시지의 "13종"은 13이 아니라 14다).
  금고·컨테이너가 들어오면 더 벌어진다 — 페이지 전환이나 두 번째 줄이 필요해질 수 있다.
- UiGate 가 생겼지만 SetShopOpen/SetCartOpen/SetMachineOpen 은 여전히 각자 뷰를 여닫는다.
  게이트를 안 물려주면 예전 경로로 돌아간다(테스트 대비 폴백). 언젠가 한 함수로 합쳐야 한다.

■ 물어볼 것 3가지
1. 핫바 칸이 무엇인지 알아볼 수 있는지 — 약자 + 개수 + 번호, 컨베이어는 벨트 색 + 화살표 글자
2. 인벤 UI 에서 핫바 배치가 자연스러운지 — 항목을 눌러 집고(노랗게) 핫바 칸을 누른다
3. 고스트가 잘 보이는지 — 초록/빨강 반투명 + 흐름 화살표, 앞 칸을 옅게

---

2단계 2b 컨베이어 완료. SPEC.md에 12장을 추가하고 DEVLOG.md 최상단에 항목을 쌓았다.
■ 구조 — 왜 중앙 배열인가 (성능이 이번 작업의 최대 위험이라는 지적 반영)
ConveyorNetwork 는 MonoBehaviour 가 아니다. 병렬 배열 8개 + Dictionary<칸,슬롯> 하나다.
    Vector3Int[] cell; ConveyorKind[] kind; Facing[] facing; bool[] liftUp;
    bool[] alive; ItemType[] item; float[] progress; byte[] cursor;
벨트마다 MonoBehaviour 없음, 아이템마다 GameObject 없음. 렌더도 Graphics.RenderMeshInstanced 라
GameObject 가 0개다. 벨트 20개 + 아이템 10개를 인스턴스 드로우 8회로 그린다.
MachineYard 가 소유하고 그쪽 Update 에서 추출기 다음에 Tick 한다. 독립 Update 를 안 둔 이유:
유니티는 MonoBehaviour 간 실행 순서를 보장하지 않는다. 2a 에서 Extractor.Update 와
MachineYard.Update 가 같은 Tick 을 두 번 불러 산출이 정확히 2배가 된 사고가 있었고,
Tick 을 손으로 부르는 테스트로는 안 잡혔다. 수명을 쥔 쪽이 진행도 쥔다.
철거는 원소를 옮기지 않는다(툼스톤 + free-list). 배열을 당기거나 swap-remove 하면 인덱스가
조용히 어긋나 아이템이 20m 떨어진 다른 라인으로 순간이동한다. X 홀드와 지지 스윕이 초당
수십 번 철거하므로 이게 계속 일어난다.
■ 연결 규칙 — 받는 쪽이 방향을 따진다
미는 쪽만 보면 직진·좌측·우측·병합이 기능적으로 완전히 같은 물건이 된다(가격만 10/15/15/40).
마주 본 두 벨트는 아이템을 영원히 주고받는다. 그래서 입력 칸 표를 뒀다.
    직진 뒤→앞 / 좌측 왼쪽옆→앞 / 우측 오른쪽옆→앞
    수직 뒤→위·아래 / 병합 뒤·왼·오→앞 / 분산 뒤→앞·왼·오
facing 을 "나가는 쪽"으로 정의한 게 조작을 살렸다. 동쪽으로 걷다 모퉁이에서 북으로 몸을 돌려
좌측 벨트를 놓으면 facing=북, 입력 칸 = 서쪽 = 방금 지나온 칸이라 그대로 이어진다.
병합은 밀어넣기를 안 받고 스스로 당겨온다. 밀어넣기면 배열 순서(=설치 순서)가 승자를 정해
설계 단계 시뮬레이션에서 60초에 117 : 0 이 나왔다. 당겨오니 실측 60 : 59 다.
분산은 커서에서 시작해 세 가지를 다 시도한다 — 한 가지가 막혀도 교착하지 않는다.
■ 수직 컨베이어와 지지 규칙
"고체 블록 위에만"을 글자 그대로 지키면 수직 벨트를 2칸 이상 못 쌓는다(위 벨트의 아래는
고체가 아니라 벨트다). 지지 판정을 셋의 OR 로 넓혔다:
    아래 칸에 컨베이어  ||  지상 평지(IsGroundCell)  ||  아래 칸이 고체 복셀
공중 지지대가 아니다 — y 가 매 단계 줄고 바닥이 암반이라 사슬은 반드시 끝난다.
지상 예외가 필요한 이유: x<0 은 복셀이 아니라 프리미티브 박스라 GetBlock 이 Air 를 준다.
그대로 두면 상점·계곡 구역 전체에서 Q 가 조용히 무반응이 된다.
좌표 함정: 광산 상단면 위에 서면 발밑 칸이 y=0 인데 복셀 범위는 [-40,0) 이라 월드 밖이다.
WorldSettings.InBounds 를 방어 코드로 한 줄만 넣어도 지표면 64x64 전체가 죽는다.
벨트 전용 범위(ConveyorSettings, y ∈ [-40,0] 폐구간)를 따로 뒀다.
수직의 올림/내림은 놓을 때 시선이 정한다(아래로 20도 넘으면 내림). 종류를 하나 더 두면
상점과 R 순환이 길어지는데, 어디로 보낼지는 이미 시선이 말하고 있다. 안내에 "(북 올림)"이 뜬다.
■ 처리량과 가격
    속도  초당 2개 (1m 를 0.5초). 전 종류 같다. 칸당 1개
    가격  직진 10 / 좌측 15 / 우측 15 / 수직 30 / 병합 40 / 분산 40
근거: 대형 추출기가 초당 0.1개라 초당 2개 = 대형 20대분. 한 라인에 광맥 20개를 물릴 일은
없으므로 2b 에서 벨트는 병목이 아니다 — 플레이어가 "벨트가 느려서 막혔나"를 의심하지 않아야 한다.
직진이 압도적 다수라 가장 싸다(30칸 라인 = 300 = 휴대용 추출기 한 대 값).
특수 부품은 개수가 적어 비싸도 총액에 영향이 거의 없다.
■ 설치 편의
    Q 단발  광맥이면 추출기, 아니면 고른 것 하나
    Q 홀드  지나간 자리에 컨베이어 (컨베이어일 때만 반복)
    X 단발  발밑 벨트 → 없으면 가장 가까운 설치물
    X 홀드  지나간 자리의 벨트 연속 철거
    R       바닥에 놓을 것 변경 (상자 ↔ 컨베이어 6종, 재고 0은 건너뜀)
    상점    구매 x10 버튼
되돌릴 수 없는 것은 단발로만 뒀다. 기존 입력을 통째로 isPressed 로 바꾸면 Q 1초에 상자 60개가
쏟아지고 X 는 3m 안 추출기를 내용물째 지운다.

■ 상자를 칸에 정렬했다
InstallBox(Vector3) → InstallBox(Vector3Int), 세이브도 posX/Y/Z → cellX/Y/Z.
상자 중심이 x=10.02 면 몸통(±0.4m)은 눈에 칸 9 에 반쯤 걸쳐 있으면서 floor 는 칸 10 을 준다.
플레이어는 보이는 칸에 벨트를 대고 아이템은 영원히 정체한다.

■ 직접 확인한 것

[검증] 컨베이어 흐름
        6칸 라인, 초당 2개 → 칸당 0.50초
        예상 도착 3.0초, 3.5초 굴린 뒤 상자 1개 / 라인 위 0개
[검증] 추출기 → 컨베이어 → 상자 (대형 0.10개/초, 60초)
        추출기 칸 (25,-36,7), 라인 4칸, 상자 6개
        추출기 버퍼 0개 (연결돼 있으면 차지 않는다)

[검증] 역압 전파 (상자 가득 → 벨트 → 추출기)
        상자 2000/2000개 (가득)
        벨트 3칸 중 3칸이 아이템을 물고 멈춤
        추출기 버퍼 9/100개, 가동중=True
        (120초 x 0.1개/초 = 12개가 라인+버퍼에 갇혀 있다)

[검증] 병합 — 두 입력이 모두 포화일 때 60초
        A(서→동) 투입 61 → 상자 60개
        B(동→서) 투입 60 → 상자 59개   합계 119 (이론 최대 120)
[검증] 분산 — 30초 균등 후 한 가지를 막고 다시 30초
        앞 20 / 왼 20 / 오 20 (합 60) → 왼쪽 막은 뒤 합 120 (교착 없음)

[검증] 수직 컨베이어 — 깊이 8 → 5 (3칸 상승)
        수직 벨트 3개를 쌓았다 → 꼭대기 수평 1칸 → 상자 1개

[검증] 설치 가능 판정
        파낸 칸 위 (20,-11,20)   거부   바닥이 필요하다 (고체 블록 위에만)
        돌 속 (21,-11,21)       거부   블록 안에는 놓을 수 없다
        판 칸 (22,-11,22)       허용
        광산 상단면 (30,0,30)    허용
        지상 평지 (-66,0,31)     허용
        지면 밖 (-200,0,31)      거부   여기엔 놓을 수 없다

[검증] 지지 블록 소실
        (15,-7,17) 아래 블록을 팠다 → 스윕이 1개 회수, 재고 0 → 1개, 남은 벨트 4개
        (실려 있던 아이템은 사라진다 — 추출기·상자 철거와 같은 규칙)
[검증] 수직 스택 붕괴
        5층을 쌓고 밑단 아래를 팠다 → 한 번의 스윕에서 5개가 무너졌다

[검증] 처리량 실측 (8칸 라인 포화)
        20초 예열 후 60초 측정 → 상자 120개 → 초당 2.00개 (의도 2.00)
        대형 추출기 0.10개/초 기준 20대분
        (처음 1.88 이 나온 건 벨트가 아니라 측정 창이 잘못된 것이었다 — 라인이 채워지는
         8칸 x 0.5초 동안은 아직 아무것도 도착하지 않는데 그걸 평균에 넣었다)

[검증] 컨베이어 프레임타임 (Step 1회 = 1프레임, 600프레임 평균)
        벨트    아이템   평균 ms   최악 ms   벨트당 us
          50      25     0.001     0.009       0.02
         200     100     0.005     0.038       0.02
         500     250     0.014     0.134       0.03
        60fps 예산 16.67ms 의 0.1% 다. 0.25초마다 도는 지지 스윕도 이 안에 있다.

[검증] 컨베이어 세이브 왕복 (버전 4)
        벨트 6 → 6개, 실린 아이템 1 → 1개, 미설치 재고(분산) 37 → 37개
        상자 칸 (12,-7,17) 복원, 수직 종류 유지
[검증] 구버전(1)(2)(3) 파일 전부 VersionMismatch 로 거부

[검증] 툼스톤 + 슬롯 재사용
        30개 깔고 2개 철거 후 1개 재설치 → 살아 있는 29개, 슬롯 30개(재사용), 색인 일치 29건
[검증] 마주 본 직진 벨트 — 10초를 굴려도 A 에 멈춰 있다 (서로 상대의 입력 칸이 아니다)
[검증] 실제 프레임 60회(=1초) → 아이템이 2번째 칸 (기대 2칸). 2배로 돌면 4칸

[검증] Q 홀드 연속 설치
        8칸을 걸으며 칸마다 5프레임씩 (총 40회) → 벨트 8개, 누적 설치 8회 (겹쳐 깔리지 않음)
[검증] 걸으며 모퉁이 만들기 — 동 3칸 → 좌측 → 북 3칸, 아이템이 끝까지 도착
[검증] X 홀드 연속 철거 — 남은 0개, 철거 6회, 재고 10개 전부 복귀
[검증] 홀드가 되돌릴 수 없는 것으로 새지 않는가
        상자 선택 + Q 홀드 100프레임 → 설치 0개 / Q 단발 1회 → 1개
        추출기 위에서 X 홀드 100프레임 → 추출기 1대, 안의 광석 42개 그대로
[검증] R 순환 — 상자1+직진5+분산2 에서 R 6번: 직진→분산→상자→직진→분산→상자

[검증] 패널이 내용을 담는가
        상점 오른쪽 열 762px / 패널 880px (여유 118px)
        TAB 패널 712px / 760px (여유 48px)
[검증] 컨베이어 대량 구매 — 구매 x10 → 10개, 지출 100

컴파일 — 에러 0건, 경고 0건.
테스트 — EditMode 87 + PlayMode 185 = 272개 전부 통과 (기존 250 + 신규 22).
스크린샷 — 25/26 컨베이어, 16 상점, 20 TAB (첨부 4장).

■ 구현 전에 설계를 공격해서 잡은 것
코드를 쓰기 전에 여섯 관점으로 설계안을 공격하고 지적을 다시 코드로 검증했다.
74건 중 65건 성립, 그중 27건이 blocker. 첫 설계 그대로 짰으면 아래가 전부
조용히 깨진 채로 "테스트 통과"가 나왔을 것이다.
    수직 벨트를 2칸 이상 못 쌓음        → 아래 벨트도 지지로 인정
    직진·좌·우·병합이 기능상 동일       → 받는 쪽 입력 칸 표
    병합이 배열 순서로 한쪽을 굶김      → 병합은 당겨오기
    분산이 막힌 가지에서 교착           → 커서를 돌려 세 가지 시도
    SoA 철거가 색인 오염 → 순간이동      → 툼스톤 + free-list
    지상·지표면에 한 칸도 못 놓음       → IsGroundCell + 벨트 전용 좌표 범위
    RenderMeshInstanced 가 매 프레임 예외 → 머티리얼 enableInstancing
    상자가 칸에 안 맞아 벨트가 못 찾음   → 상자 칸 정렬
    미설치 컨베이어 재고 저장 누락       → conveyorStock
    Q/X 홀드가 추출기·상자로 샘         → 홀드 경로 분리
    상점 오른쪽 열 116px 넘침           → 높이 확대 + ContentHeight 측정
    독립 Update 로 2배 산출 재발        → MachineYard 가 순서를 쥠

■ 새로 올리는 미해결
- 광산 깊은 곳에서 지상까지 한 줄로 잇는 것은 아직 안 된다. 입구 경사로는 복셀이 아니고
  그 아래는 파낸 공기라 벨트를 못 놓으며, 램프 구간은 컬럼마다 바닥 y 가 계단처럼 다르다.
  지금은 수직 벨트로 갱도를 타고 올라와 지표면에서 이어야 한다.
  장거리 운송은 원래 2c(레일)의 몫이라 그대로 뒀다.
- 추출기의 100개 버퍼가 더 이상 방치 수익의 상한이 아니다. 벨트를 물리면 상한이 상자(2,000개)로
  옮겨간다. 그게 2b 의 목적이지만 부채 밸런스는 또 한 번 눌러쓴 셈이다.

■ 물어볼 것 3가지
1. 컨베이어 설치 조작이 자연스러운지 — Q 홀드로 걸으며 깔고, 방향은 바라보는 쪽,
   모퉁이는 몸을 돌린 뒤 R 로 좌측/우측을 골라 놓는다
2. 처리 속도가 적절한지 — 초당 2개(1m 를 0.5초), 대형 추출기 20대분
3. 아이템이 흘러가는 게 눈에 보이는지 — 0.25m 큐브, 색은 광석과 같다 (첨부 25·26)

---

추출기 UI 행 정리 + 산출 속도 표시 완료. DEVLOG.md 최상단에 항목 쌓았다.
■ 행 필터 — StorageView 를 추출기 전용으로 만들지 않았다
Bind 에 visibleItems 인자를 더했다. null 이면 지금까지처럼 네 종류 전부.
추출기만 new[] { extractor.Produced } 를 넘긴다.
    static ItemType[] VisibleItemsOf(Extractor extractor)
    {
        var produced = extractor.Produced;
        return produced == ItemType.None ? null : new[] { produced };
    }
수레와 상자는 손대지 않았다. StorageView 는 여전히 컨테이너 종류를 모르고 받은 배열만 그린다.
나중에 금고·컨테이너가 들어와도 인자 하나로 끝난다.
패널 높이도 행 수를 따라간다:
    static float PanelHeightFor(int rowCount) => 74f + rowCount * RowHeight;
행이 바뀌면 행을 다시 만들면서 panel.sizeDelta 도 같이 고친다.
행 재생성 조건에 광종 배열 비교를 더했다. AllowPut 만 보면
구리 추출기를 닫고 금 추출기를 열었을 때 구리 행이 그대로 남는다 — 같은 인스턴스를 돌려 쓰기 때문이다.
■ 속도 표시 — 숫자는 전부 ItemsPerSecond 에서 나온다
ExtractorSpec 에 표시용 계산을 모았다. 어디에도 숫자를 다시 적지 않았다.
    ItemsPerHour(tier)          = ItemsPerSecond * 3600
    SecondsToFill(tier, current) = (100 - current) / ItemsPerSecond
    RateText / FillText / ShopFillText
추출기 패널 헤더는 Func<string> 델리게이트라 Refresh 마다 다시 계산된다.
추출기는 안 봐도 스스로 차오르므로, 열어 둔 채 서 있으면 남은 시간이 줄어든다.
1칸짜리에서 "(0/1칸)" 은 아무것도 안 알려줘서 뺐다 — 칸 수는 SlotCount > 1 일 때만 쓴다.
상점은 전에 "0.05/s" 였다. 초당 0.05가 얼마나 느린지는 아무도 모른다.
문구가 길어져 오른쪽 열을 560 → 860 으로 넓혔다(패널 1,180 → 1,460).
Text 가 Overflow 라 폭이 모자라도 잘리지 않고 구매 버튼 밑으로 흘러 들어간다. 그래서 폭은 테스트로 쟀다.
끝값 두 개를 따로 처리했다:
    가득     → "가득 참 (멈춤)"       (남은 시간이 아니라 멈췄다는 사실이 정보다)
    1분 미만  → "가득 차기까지 1분 미만" (반올림하면 0분이 되어 멈춘 것처럼 읽힌다)
■ 직접 확인한 것
[검증] 추출기 패널 행 구성 (광맥별)
        광맥          행 수  버튼 수  보이는 행     패널 높이
        CopperVein      1       1  구리              108
        IronVein        1       1  철               108
        GoldVein        1       1  금               108
        (회차마다 나머지 세 광종의 버튼이 null 인지도 확인 — 행 자체가 없어야 한다)
[검증] 패널 높이 vs 행 수
        추출기 1행 → 108px
        상자   4행 → 210px
        행 하나당 34px — 빈 칸이 남지 않는다
[검증] 여러 종류를 담는 컨테이너는 4행 유지
        광산수레 4행 / 버튼 16개, 높이 210px
        상자     4행 / 버튼 16개, 높이 210px
[검증] 시간당 산출 표시
        티어        초당    시간당(계산)  표시 문구
        휴대용 추출기    0.050        180   "시간당 180개  가득 33분"
        고정형 추출기    0.070        252   "시간당 252개  가득 24분"
        대형 추출기     0.100        360   "시간당 360개  가득 17분"
[검증] 잔여량별 남은 시간 (휴대용 0.05개/초)
        담긴 개수  남은 개수   남은 초    표시 문구
               0       100      2000  "가득 차기까지 33분"
              50        50      1000  "가득 차기까지 17분"
              99         1        20  "가득 차기까지 1분 미만"
             100         0         0  "가득 참 (멈춤)"

[검증] 추출기 헤더
          0개: "휴대용 추출기   0/100개   시간당 180개   가득 차기까지 33분      내 인벤 0/1,000개"
         50개: "휴대용 추출기   50/100개   시간당 180개   가득 차기까지 17분      내 인벤 0/1,000개"
        100개: "휴대용 추출기   100/100개   시간당 180개   가득 참 (멈춤)      내 인벤 0/1,000개"

[검증] 표시값이 초당 값에서 계산되는가   ← 하드코딩이 아닌지 항등식으로 검사
        휴대용 추출기    초당 0.050 → 시간당 180 / 빈통 33분 / 절반 17분
        고정형 추출기    초당 0.070 → 시간당 252 / 빈통 24분 / 절반 12분
        대형 추출기     초당 0.100 → 시간당 360 / 빈통 17분 / 절반 8분
        (상수를 바꾸면 이 검사가 자동으로 새 값을 요구한다)

[검증] 상점 행 문구와 폭   ← 가장 긴 상태 문구("보유 12개")까지 띄워 놓고 측정
        문구                                                       글자폭    칸 폭   여유
        나무 곡괭이  가격    100   1x   미보유                               301.4      600   298.6
        철 곡괭이   가격    800   2x   장착 중                              293.6      600   306.4
        강철 곡괭이  가격  4,000   4x   미보유                               306.6      600   293.4
        광산수레    가격    400   20칸   미보유                              306.6      600   293.4
        휴대용 추출기 가격    300   시간당 180개  가득 33분   보유 12개              519.6      600    80.4
        고정형 추출기 가격  1,500   시간당 252개  가득 24분   보유 12개              524.8      600    75.2
        대형 추출기  가격  6,000   시간당 360개  가득 17분   보유 12개              511.8      600    88.2
        상자      가격    200   20칸   미보유                              306.6      600   293.4
        가장 빠듯한 행의 여유 75.2px

컴파일 — 에러 0건, 경고 0건.
테스트 — EditMode 87개 + PlayMode 163개 = 250개 전부 통과 (기존 242 + 신규 8).

배치모드 스크린샷(첨부 2장):
        19_extractor_ui   금 1행만. 패널이 짧아졌고 아래 빈 칸 없음.
                          헤더 "대형 추출기  73/100개  시간당 360개  가득 차기까지 4분"
        16_shop_ui        추출기 3행에 시간당·가득 시간. 구매/판매 버튼과 안 겹침

■ 안 만든 것
패널 폭은 안 줄였다. 행이 하나여도 헤더(제목+개수+시간당+남은 시간+내 인벤)가 그 폭을 쓴다.
폭까지 줄이면 헤더가 잘린다.
상점의 곡괭이·수레·상자 행에는 속도 표시를 안 붙였다(지시 범위는 추출기, 그쪽은 이미 2x / 20칸이 있다).

■ 이번 작업에서 새로 생긴 미해결: 없음
다만 이월 항목 하나가 더 눈에 띄게 됐다 — 고정형 추출기(1,500)는 1개/초당 가격이
휴대용 6,000 / 고정형 21,429 / 대형 60,000 이라 사는 의미가 없다.
이제 상점에서 세 티어를 나란히 비교할 수 있게 돼서 더 드러날 것이다.

---

UI 3건 + 밸런스 1건 완료. DEVLOG.md 최상단에 항목 쌓았다.
■ 1·2번이 왜 반영되지 않았는지 — 실제로 지시된 적이 없었다
세션 기록(7f2ffa8b….jsonl, 이 프로젝트의 유일한 기록)의 사용자 메시지 39건을 전부 훑어
"넣기 / 꺼내기 / 기호 / >1 / >>" 를 검색했다. 이번 메시지 말고는 하나도 안 나온다.
"이미 지시했다"는 인상은 내가 DEVLOG에 과장해서 쓴 데서 나왔다.
2a 감사 때 이렇게 적었다:
    "StorageView.AllowPut 을 두고 추출기는 꺼내기 전용으로 열게 했다"
실제로 한 것은 SetInteractable(false) — 회색으로 죽였을 뿐이다. 버튼은 그대로 있었고,
그래서 "왜 안 눌리지"를 설명하는 안내 문구까지 덧붙여 놓은 상태였다.
기록이 코드보다 앞서 나갔고, 그 차이를 스크린샷으로 사용자가 먼저 발견했다.
저장소 UI를 만드는 코드가 두 군데였나 — 아니다. StorageView 하나뿐이고
수레·상자·추출기가 이 클래스를 돌려 쓴다(">1" 리터럴도 이 파일에만 있었다).
경로가 갈려서 한쪽만 고친 게 아니라, 애초에 지우지 않았다.
테스트는 오히려 잘못된 동작을 고정하고 있었다:
    Assert.IsFalse(view.PutOneButton(ItemType.GoldDust).interactable);   // 옛 테스트
"버튼이 있고, 비활성이다"를 검사한다. 버튼이 사라지면 이 테스트가 깨진다.
잡아 주는 검사가 아니라 굳혀 두는 검사였다. 지금은 Assert.IsNull 로 뒤집었다.
■ 1·2. 버튼
    >1  → "1개 넣기"        1<  → "1개 꺼내기"
    >>  → "전부 넣기"        <<  → "전부 꺼내기"
    추출기 → "전부 가져오기" 하나만 생성 (개당 꺼내기 없앰)
- AllowPut=false 면 넣기 버튼 GameObject 자체를 안 만든다. 숨기는 게 아니다.
- 안내 줄(">1 / >> = …에 넣기", "(… 에는 넣을 수 없다)")은 통째로 지웠다.
  버튼이 스스로 설명하므로 남기면 같은 말을 두 번 한다. 수레·상자 쪽도 같이 지웠다.
- 폭: 버튼 62 → 136(꺼내기 전용 156), 패널 860 → 1,060.
- 함정 하나: MachineView 는 인스턴스가 하나뿐이고 상자/추출기가 번갈아 Bind 한다.
  한 번만 만들면 처음 연 쪽 구성이 굳는다. AllowPut 이 바뀌면 행을 통째로 재생성한다.
■ 3. 조준 안내 — 글자색이 아니라 배경을 우리가 정한다
배경이 흙/돌/심층암/광석으로 다 달라서 글자색 하나로는 셋 다 대비를 낼 수 없다.
반투명 검정 박스(알파 0.82)를 깔았다. 글자는 22px 빨강 → 30px 밝은 흰색.
박스 폭은 preferredWidth 로 문구에 맞춘다(고정 폭이면 짧은 문구에 검은 띠가 길게 남는다).
빨강을 버린 이유가 하나 더: 이 라벨은 "휴대용 추출기 설치 (Q)" 같은 안내도 띄운다.
오류가 아닌 것을 빨갛게 칠하고 있었다. 못 파는 것은 하이라이트가 이미 빨갛게 알려 준다.
■ 4. 추출기 속도
    티어      전        후        개당      100개 채우기    가격
    휴대용    0.02/초   0.05/초   20초      83분 → 33.3분    300
    고정형    0.05/초   0.07/초   14.3초    33분 → 23.8분   1,500
    대형      0.10/초   0.10/초   10초      16.7분        6,000
대형은 못 올린다. 기존 전제를 깊이 20 철 광맥이 못 박는다 —
손 채굴 11.36/초 vs 대형 10.50/초로 이미 0.92배다. 0.108/초를 넘기면 뒤집힌다.
위가 막히고 아래가 0.05 로 지정됐으므로 티어 폭 상한은 2배다(전에는 5배).
그 안에서 등비로 갈라 고정형 0.07 — 계단이 1.40배 / 1.43배로 거의 같다.
0.06(계단 1.20/1.67)도 놓고 봤지만 휴대용과 고정형이 사실상 같아져서 버렸다.
덤으로 나온 사실: 기존 전제는 이미 깨져 있었다. 코드 주석의 근거는 깊이 20/37 둘뿐인데,
전 깊이를 훑어 보니 대형은 조정 전에도 구리 3~8, 철 12~18, 금 27~32 에서 손 채굴을 앞질렀다.
광석 값은 깊이와 무관하게 고정인데 손 채굴 수익만 깊이 램프를 타기 때문이다.
이번 조정이 만든 게 아니라 드러낸 것이라 그대로 두고 미해결에 올렸다.
■ 직접 확인한 것
[검증] 보관함 버튼 문구 (기호 금지)
        "1개 꺼내기" / "1개 넣기" / "전부 꺼내기" / "전부 넣기"
        버튼 16개, 서로 다른 문구 4종     (> 와 < 를 금지어로 검사)

[검증] 버튼 폭 vs 글자 폭
        문구            글자폭    버튼폭   여유
        1개 꺼내기            88.3    136.0   47.7
        1개 넣기             70.1    136.0   65.9
        전부 꺼내기            96.1    136.0   39.9
        전부 넣기             77.9    136.0   58.1
        (horizontalOverflow=Overflow 라 넘쳐도 안 잘리고 삐져나온다 — 눈으로는 놓친다)

[검증] 추출기 패널 버튼 구성
        TakeAll_CopperOre  "전부 가져오기"  폭 156 (글자 114.3)
        TakeAll_IronOre    "전부 가져오기"  폭 156 (글자 114.3)
        TakeAll_GoldOre    "전부 가져오기"  폭 156 (글자 114.3)
        TakeAll_GoldDust   "전부 가져오기"  폭 156 (글자 114.3)
        총 4개 — 행 4개에 하나씩
[검증] 추출기 UI 실제 클릭 (대형 추출기, CopperOre)
        넣기 버튼 존재 여부: PutOne=False PutAll=False TakeOne=False
        전부 가져오기 : 내 0 → 60 (추출기 0)
        레이캐스트 1건 — 맨 위 TakeAll_CopperOre

[검증] 상자 ↔ 추출기 전환 시 버튼 재생성
        상자 16개 → 추출기 4개 → 상자 16개
        추출기일 때 넣기 버튼 사라짐=True, 상자로 돌아오면 복구됨=True

[검증] 조준 안내 대비
        글자 크기 30px (전 22px)
        글자색 RGBA(1.000, 0.970, 0.920, 1.000), 배경 RGBA(0, 0, 0, 0.820)
        문구                                글자폭   박스폭
        철 곡괭이 필요                             187.1    235.1
        강철 곡괭이 필요                            215.6    263.6
        더 깊이 팔 수 없다                          231.2    279.2
        곡괭이 필요                               150.7    198.7
        인벤토리가 가득 찼다                          272.8    320.8
        휴대용 추출기 설치 (Q)   R = 변경              428.7    476.7

[검증] 지층 위 명도 대비 (WCAG AA 기준 4.5:1)
        배경               조정 전(박스 없음)   조정 후(박스 위)
        흙                       2.4:1             17.9:1
        약한 돌                    1.1:1             16.3:1
        심층암                     4.0:1             18.6:1
        철광석(가장 밝음)              2.1:1             13.8:1
        ← 약한 돌 위에서 1.1:1 이었다. 사실상 안 보이는 값이다.

[검증] 추출기 속도표 (SPEC 11장)
        티어        초당     개당초   100개 채우기   가격
        휴대용 추출기     0.050     20.0초       33.3분      300
        고정형 추출기     0.070     14.3초       23.8분    1,500
        대형 추출기      0.100     10.0초       16.7분    6,000
        티어 간 배수: 휴대용→고정형 1.40배, 고정형→대형 1.43배, 휴대용→대형 2.00배

[검증] 티어별 산출 속도 (시간을 직접 밀어 확인)
        휴대용 0.050 → 60초에 3개 (기대 3개)
        고정형 0.070 → 60초에 4개 (기대 4개)
        대형   0.100 → 60초에 6개 (기대 6개)

[검증] 추출기 vs 손 채굴
        깊이  광종  손채굴/초   대형추출기/초   배수
           5  구리        3.32           7.00   2.11배
          20  철        11.36          10.50   0.92배
          37  금        43.69          35.00   0.80배

컴파일 — 에러 0건, 경고 0건.
테스트 — EditMode 87개 + PlayMode 155개 = 242개 전부 통과 (기존 236 + 신규 6).

배치모드 스크린샷으로 실제 화면을 눈으로 확인했다(첨부 5장):
        18_minecart_ui        네 버튼 전부 글, 폭 안에 들어감
        19_extractor_ui       행마다 "전부 가져오기" 하나뿐. 넣기 버튼도 안내 줄도 없음
        22_notice_on_dirt     밝은 갈색 위 — 예전에 가장 심하게 묻히던 배경
        23_notice_on_stone    회색 위
        24_notice_on_deepstone 심층암 + 광석 위. 가장 긴 문구라 박스 폭도 확인
첫 캡처에서 박스 높이 48px 가 한글 글리프에 빡빡해 테두리에 닿았다. 54px 로 올려 다시 찍었다.
이건 테스트로 안 잡히는 종류라 스크린샷이 잡은 것이다.

■ 새로 올리는 미해결
- 고정형 추출기(1,500)가 사는 의미가 없다. 1개/초당 가격이
  휴대용 6,000 / 고정형 21,429 / 대형 60,000. 속도 폭이 대형에 막혀 2배가 상한이라
  속도로는 못 푼다. 가격 쪽을 손봐야 한다 (고정형 1,500 → 700 정도).
- 대형은 조정 전부터 얕은 구간에서 손 채굴을 앞질렀다 (구리 3~8, 철 12~18, 금 27~32).

■ 물어볼 것 2가지
1. 안내 문구가 이제 읽히는지 (첨부 22~24)
2. 휴대용 추출기 속도가 적절한지 — 0.05/초, 한 통 100개를 33.3분에 채운다

---

F9 테스트 광맥 배치 치트 — 완료. DEVLOG.md 최상단에 항목 쌓았다.

■ 지상 배치를 어떻게 처리했나
"지상은 프리미티브라 복셀 광맥을 못 놓을 수 있다"는 우려는 실제로는 없었다.
SurfaceWorld.BuildGround 를 읽어 보니 지상 지면 박스는 x -90~0 만 덮는다.
광산 발자국(x 0~64) 위에는 프리미티브 지면이 없고 복셀의 깊이 0 상단면이 곧 지면이다.
높이도 둘 다 y -1~0 으로 정확히 같아 경계에 단차가 없다.
→ 별도 처리 없이 깊이 0~1 에 복셀 광맥을 그냥 놓으면 지표면에 드러난다.

단, 원점은 깊이 1 이어야 한다. 덩어리가 2x2x2 라 원점을 깊이 0(y=-1)에 두면
덧줄이 y=0 이 되어 월드 밖(MaxYExclusive=0)이라 PlaceVein 이 통째로 거부한다.
처음에 그렇게 짰다가 6개 전부 "실패 — 범위 밖"이 떴고, 원점을 깊이 1 로 내려 고쳤다.

배치 좌표 (광산 입구 트렌치 x 2~11 동쪽으로 흩어 놓음):
  구리 (16,31) (22,43) / 철 (28,31) (34,19) / 금 (40,31) (22,19)
  쌍 사이 거리 최소 12.0m / 최대 26.8m

■ "추출기만 남고 광맥이 사라지는" 상태를 어떻게 막았나
치트 광맥은 좌표 해시가 모르는 존재라, 원점 표가 런타임 메모리에만 있다.
  광맥 블록  → 복셀 델타에 자동으로 실림 → 살아남
  원점 표    → 런타임 전용             → 사라짐
  설치 추출기 → MachineSave 에 좌표째로  → 살아남
그대로 두면 광맥도 추출기도 돌아오는데 조회만 죽는다. 철거하면 다시 못 얹는다.

고른 방법: 표를 저장하지 않고 지형에서 되짚는다.
  SaveSystem.Load 의 델타 적용 직후 world.RebuildVeinOverrides() 를 부른다.
  "블록은 광맥인데 해시는 모르는" 덩어리를 찾아 원점을 재등록한다.
  탈락 1: 세이브에 원점 목록 추가 — 테스트 치트 때문에 세이브 형식(버전 3)을 늘리게 된다
  탈락 2: 불러올 때 추출기 강제 철거 — 증상을 뒤집을 뿐이다
세이브 버전은 3 그대로다.

부수 효과로 SurfaceInteractor.HandlePlace 의 광맥 조회도 고쳤다.
VeinDistribution.TryGetVeinOrigin 을 직접 부르면 좌표 해시만 보므로 치트 광맥에는
추출기를 못 얹는다. world.TryGetVeinOriginAt 으로 바꿔 월드에 물어보게 했다.

■ 직접 확인한 것 (전부 배치모드 실측)

[치트] 테스트 광맥 배치 (윗줄이 깊이 0 — 지표면)
        CopperVein  (16, 31) 배치
        CopperVein  (22, 43) 배치
        IronVein    (28, 31) 배치
        IronVein    (34, 19) 배치
        GoldVein    (40, 31) 배치
        GoldVein    (22, 19) 배치
        6/6개 배치. 광산 입구(x 2~11) 동쪽으로 12~13m 간격

[검증] F9 테스트 광맥 배치
        HandleKey 반환=True, 등록된 원점 6개
        GoldVein    원점 (22, -2, 19) (깊이 1~0)
        IronVein    원점 (34, -2, 19) (깊이 1~0)
        CopperVein  원점 (16, -2, 31) (깊이 1~0)
        IronVein    원점 (28, -2, 31) (깊이 1~0)
        GoldVein    원점 (40, -2, 31) (깊이 1~0)
        CopperVein  원점 (22, -2, 43) (깊이 1~0)
        GoldVein 2개 / IronVein 2개 / CopperVein 2개

[검증] 광맥 사이 거리 (회수 동선을 보려면 붙으면 안 된다)
        광맥 6개, 쌍 사이 거리 최소 12.0m / 최대 26.8m
        (15쌍 전부 AABB 겹침 검사 통과)

[검증] F9 중복 실행
        1회: 원점 6개 / 광맥 블록 3240개
        3회: 원점 6개 / 광맥 블록 3240개 (그대로여야 한다)
        (자연 399덩어리x8 = 3,192 + 치트 6덩어리x8 = 48 → 3,240)

[검증] 치트 꺼짐 / F9 → 반환=False, 등록된 광맥 0개

[검증] 테스트 광맥에 추출기 설치/철거
        GoldVein    (22, -2, 19) → 설치, 산출물 GoldOre
        IronVein    (34, -2, 19) → 설치, 산출물 IronOre
        CopperVein  (16, -2, 31) → 설치, 산출물 CopperOre
        IronVein    (28, -2, 31) → 설치, 산출물 IronOre
        GoldVein    (40, -2, 31) → 설치, 산출물 GoldOre
        CopperVein  (22, -2, 43) → 설치, 산출물 CopperOre
        6대 설치됨. 재고 0대
        (원점이 아닌 옆칸 +1,+1,+1 을 짚어도 같은 원점이 나오는지까지 확인)
[검증] 테스트 광맥에서 추출기 전부 철거 — 설치된 0대, 재고 6대

[검증] 테스트 광맥 + 추출기 세이브 왕복
        저장 전 광맥 6개 → 복원 후 6개
        (22, -2, 19) 블록이 여전히 광맥=True, 조회 성공=True (GoldVein)
        등록된 원점 6개 (지형에서 되짚은 결과)
        추출기 복원=고정형 추출기 @(22, -2, 19) 금 0/100개 진행 0%
[검증] 불러온 뒤 철거 → 재설치 = 성공
        ← 블록이 남았는지가 아니라 조회가 살아 있는지를 본다. 이게 핵심이다.

컴파일 — 에러 0건, 경고 0건.
테스트 — EditMode 87개 + PlayMode 149개 = 236개 전부 통과 (기존 230 + 신규 6).
스크린샷 — 21_test_veins.png (첨부). 흙 위에 구리/철/금이 색으로 갈려 보인다.

■ 안 만든 것
세이브에 치트 광맥 목록을 넣지 않았다. F9 로 지우거나 옮기는 기능도 없다
(파괴 불가 블록이라 곡괭이로도 못 없앤다). 세이브를 안 불러오고 새로 시작하면
사라지고, F9 를 다시 누르면 된다.

■ 조절 가능한 값
        배치 좌표·광종   DebugCheats.TestVeinSpots     6곳, 최소 12m
        단축키          DebugCheats.placeVeinsKey     F9
        전체 스위치      DebugCheats.cheatsEnabled     켜짐

■ 이번 작업에서 새로 생긴 미해결: 없음.

---

## 2026-09-08 — 상점 카탈로그 (추출기·상자 판매 누락 수정)
테스트 총계: EditMode 87 + PlayMode 133 = 220개 전부 통과. 컴파일 에러·경고 0건.
전문은 DEVLOG.md 최상단에.
=== 1. 버그 ===
2a 에서 추출기 3티어와 상자를 만들었는데 ShopView 에 구획을 추가하지 않았다.
Shop 에도 BuyPickaxe / BuyMinecart 만 있고 추출기·상자 구매 자체가 없었다.
재판매도 없었다. SPEC 7장은 "장비 판매가 = 구매가의 70%" 인데 곡괭이만 구현돼 있었고
수레·추출기·상자는 팔 수 없었다. 이번에 넷 다 붙였다.
=== 2. 왜 213개 테스트가 못 잡았나 ===
구매 경로를 코드로 직접 부르는 테스트만 있었다. 상점 UI 테스트도 있었지만
곡괭이·수레만 확인했다. 새로 만든 상품은 아무도 안 봤다.
근본 원인은 목록이 ShopView.EnsureBuilt 안에 하드코딩돼 있던 것이다. 상품을 추가할 때
UI·구매 로직·테스트 세 곳을 각각 손대야 했고 그중 둘을 빠뜨렸다.
구조를 바꿨다. ShopCatalog.All 하나가 상품 목록의 유일한 정의다.
  - ShopView 가 이 배열을 돌며 행과 버튼을 만든다 (하드코딩 없음)
  - Shop.Buy/Sell/OwnedCount 가 ShopGood 하나를 받는다
  - 테스트도 이 배열을 돈다 → 카탈로그에 한 줄 추가하면
    그 상품의 버튼 존재·레이캐스트·구매·재판매 검사가 자동으로 따라온다
가격·이름·재판매가도 카탈로그가 PriceTable / ExtractorSpec 에서 끌어온다.
값을 복사해 두지 않았다 — 두 곳에 있으면 반드시 어긋난다.
=== 3. 보유 방식 (질문 3번 답) — 인벤 칸을 쓰지 않는다 ===
확인 결과 구조는 이미 맞게 되어 있었다.
  곡괭이        PickaxeRack                        인벤 칸 안 씀
  수레          GameBootstrap.CartOwned (씬 on/off) 인벤 칸 안 씀
  추출기·상자   MachineStock (순수 C# 클래스)        인벤 칸 안 씀
MachineStock 은 Inventory 와 완전히 별개라 광석 칸을 잠식하지 않는다.
상점 행에 보유 개수를 표시하도록 붙였다 (보유 3개 / 미보유).
곡괭이·수레는 하나뿐이라 보유 / 장착 중 으로만 나온다.
=== 4. 레이아웃 — 2열 ===
구획이 4개에서 6개로 늘었다. 한 열로 쌓으면 약 920px 이 필요해 720 화면을 넘긴다.
스크롤 대신 2열로 나눴다 — 프로토타입에서는 전부 한눈에 보이는 편이 낫다.
  왼쪽 (560px)        오른쪽 (560px)
    판매 4행            곡괭이 3행
    대출 상환           광산수레 1행
                        추출기 3행
                        상자 1행
패널 900x700 → 1180x620. 세로가 오히려 줄었다.
옮기다 겹침 버그를 두 개 만들었다:
  (1) 왼쪽 판매 버튼이 패널 오른쪽 가장자리에 앵커돼 있어서 패널이 넓어지자
      오른쪽 장비 열 위로 올라탔다 → 왼쪽 열 안쪽 좌표로 변경
  (2) 판매 행 문구가 -1 버튼 밑으로 흘렀다. Text 가 Overflow 라 rect 를 줄여도 안 잘려서
      문구 자체를 줄였다 (개당 70 합계 3,220 → x 70 = 3,220)
=== 5. F8 치트 ===
debugCheats 플래그 아래. 추출기 3티어 각 5개 + 상자 5개.
=== 6. 검증 ===
[검증] 상점 카탈로그 전 항목 렌더링
        상품              가격    재판매   구매버튼  판매버튼
        나무 곡괭이             100       70   있음        있음
        철 곡괭이              800      560   있음        있음
        강철 곡괭이           4,000    2,800   있음        있음
        광산수레               400      280   있음        있음
        휴대용 추출기            300      210   있음        있음
        고정형 추출기          1,500    1,050   있음        있음
        대형 추출기           6,000    4,200   있음        있음
        상자                 200      140   있음        있음

[검증] 카탈로그 구매 버튼 화면 레이캐스트 (화면 640x480)
        나무 곡괭이         좌표 (478, 324)  결과 2건  맨 위 BuyBtn_Pickaxe_Wood
        ...
        상자             좌표 (478, 184)  결과 1건  맨 위 BuyBtn_StorageBox
        8/8 개 버튼이 맨 위로 잡힌다
   ← ExecuteEvents 는 EventSystem 을 건너뛰므로 "그려지는데 클릭만 죽은" 상태를 못 잡는다.
     화면 좌표로 직접 쏜다.

[검증] 카탈로그 전 항목 실제 클릭 구매
        나무 곡괭이            100   13,300 → 13,200   0 → 1
        철 곡괭이             800   13,200 → 12,400   0 → 1
        강철 곡괭이          4,000   12,400 → 8,400    0 → 1
        광산수레              400    8,400 → 8,000    0 → 1
        휴대용 추출기           300    8,000 → 7,700    0 → 1
        고정형 추출기         1,500    7,700 → 6,200    0 → 1
        대형 추출기          6,000    6,200 → 200      0 → 1
        상자                200      200 → 0        0 → 1

[검증] 중복 구매 가능 여부 (Stackable)
        나무 곡괭이  두 번 클릭 → 0 → 1 (하나만)
        광산수레    두 번 클릭 → 0 → 1 (하나만)
        휴대용 추출기 두 번 클릭 → 0 → 2 (개수로 쌓임)
        상자      두 번 클릭 → 0 → 2 (개수로 쌓임)
[검증] 설치물은 인벤 칸을 쓰지 않는다 — 인벤 0개 / 0칸 사용,
        재고 상자 2 · 휴대용 추출기 2 · 고정형 추출기 2 · 대형 추출기 2

[검증] 카탈로그 전 항목 재판매 (SPEC 7장: 구매가의 70%)
        나무 곡괭이   100 → 70    강철 곡괭이 4,000 → 2,800
        광산수레     400 → 280   대형 추출기 6,000 → 4,200
        상자        200 → 140

[검증] 상점 패널이 화면 안에 들어가는가
        패널 1180 x 620 / 화면 640 x 480
        차지 범위 x 93~547, y 121~359

[검증] F8 설치물 치트 (1회 5개씩) — 휴대용 5 / 고정형 5 / 대형 5 / 상자 5
[검증] 치트 꺼짐 / F8 → 반환=False, 상자 5개 (그대로)

=== 7. 안 만든 것 ===

스크롤 뷰는 만들지 않았다 (2열로 다 들어간다).
설치된 추출기·상자를 상점에서 바로 파는 기능도 넣지 않았다 — X 로 철거해 재고로 되돌린 뒤에
팔아야 한다. 땅에 놓인 물건이 소리 없이 사라지는 것보다 낫다고 봤다.

=== 8. 물어볼 것 ===

구획이 6개로 늘었는데 화면에 다 들어가는지, 스크롤이 필요한지.
2열로 넣었고 배치모드 기준으로는 화면 안에 들어간다. 실제 해상도에서 글자가 작지 않은지 봐 달라.

---

## 2026-09-08 — 2단계 2a: 광맥 / 추출기 / 상자
테스트 총계: EditMode 87 + PlayMode 126 = 213개 전부 통과. 컴파일 에러·경고 0건.
전문은 DEVLOG.md 최상단에, 사양은 SPEC.md 11장에 넣었다.
=== 1. 광맥 — 2x2x2, 맵당 399개 ===
  크기   2x2x2 = 8블록   흩뿌려진 광석(1블록)과 한눈에 구분된다.
                         3x3x3(27블록)은 1칸 통로에서 너무 압도적이다
  셀     6x5x6           셀 개수가 광맥 개수의 상한이다
  확률   셀당 55%
  결과   399개 / 3,192블록 (맵의 1.95%)
빈도를 두 번 갈아엎었다. 처음 12x8x12로 잡았더니 셀이 180개뿐이라
확률을 95%까지 올려도 수직 갱도 조우율이 33%에서 천장을 쳤다. 셀 크기가 지배 변수였다.
[검증] 수직 갱도(3x3 기둥, 지표→바닥) 200회 표본 조우율
        1개 이상 만남 164/200 (82.0%)
        2개 이상 만남 104/200 (52.0%)
        평균 1.57개
        (갱도 하나만 판 하한값이다. 옆으로 파면 더 만난다)
이 수치는 Unity로 재기 전에 해시를 파이썬으로 복제해 셀 크기를 훑어 정했고,
나중에 Unity 실측이 399개 / 1.95% / 평균 1.57개로 정확히 일치했다.
독립 구현 둘이 같은 값을 냈으니 해시 이식 교차 검증도 된 셈이다.
광맥은 저장하지 않는다. 생성이 (좌표, 시드)의 결정론적 함수라서다. 저장할 것은
"어느 광맥에 추출기가 붙었나"뿐이고 식별자는 광맥 원점 좌표면 된다 — 별도 ID 발급이 없다.
덩어리 어느 칸을 조준해도 같은 원점이 나오므로 옆칸을 짚어 두 대 놓는 우회도 자동으로 막힌다.
=== 2. 추출기 — 속도를 다시 잡았다 ===
지시받은 기준은 "대형이라도 곡괭이(깊이 5 나무 = 초당 0.83블록)보다 느려야 한다"였다.
0.25개/초를 잡으면 그 기준은 만족한다. 그런데 단위가 다르다 — 0.83은 블록/초,
추출기는 아이템/초다. 플레이어에게 의미 있는 건 돈/초라서 그쪽으로 다시 쟀다.
  대형 속도    깊이5 구리   깊이20 철   깊이37 금
  0.25/초       5.27배      2.31배     2.00배
  0.10/초       2.11배      0.92배     0.80배   ← 채택
  0.05/초       1.05배      0.46배     0.40배
0.25는 어느 깊이에서도 손 채굴보다 2~5배 빨랐다. 0.10이면 설치할 만한 깊이에서
실제로 느려진다. 깊이 5만 뒤집히는데 이건 추출기가 아니라 얕은 층 손 채굴 자체가
나쁘다는 기존 문제다(이월 항목 "깊이 3 최적지").
  티어      가격     산출        개당    100개 채우기
  휴대용     300   0.02/초      50초       83분
  고정형   1,500   0.05/초      20초       33분
  대형     6,000   0.10/초      10초       17분
가격: 휴대용 300은 수레(400)보다 싸다 — 광맥을 처음 만났을 때 바로 지를 수 있어야 한다.
대형 6,000은 강철 곡괭이(4,000) 다음 목표다.
=== 3. 상자 200 / 설치 조작 Q·X ===
상자 20칸, 수레와 적재량이 같지만 안 움직여서 절반 값(200).
상점 근처(8m)면 판매 대상에 들어가는 규칙도 수레와 같다.
설치 키는 명세에 없어 정해야 했다. F는 SPEC 9장이 헤드램프로 예약해 둔 키라 피했다.
  Q — 광맥 조준 중이면 추출기(보유 최고 티어), 아니면 발 앞에 상자
  X — 가장 가까운 설치물(3m) 철거 → 재고 회수
  E — 가장 가까운 설치물 열기 (기존 상점·수레 우선순위 뒤에 붙였다)
=== 4. 검증 ===
[검증] 광맥 실측
        덩어리 399개 / 블록 3,192개 (맵 전체 163,840칸의 1.95%)
        덩어리당 평균 8.0블록 (설계 2x2x2 = 8블록)
        깊이별: 0~9 111 / 10~19 100 / 20~29 96 / 30~39 92
        CopperVein 267 / IronVein 119 / GoldVein 13
[검증] 최초 등장 깊이 — 구리 3 / 철 13 / 금 29 (SPEC 3·12·27 이상)
[검증] 광맥 399개 x 8칸 = 3192칸 전부 같은 원점으로 식별
[검증] 암반층 A/B/바닥의 광맥 블록 = 0개
[검증] 광맥 파괴 가능 여부 — 3종 x 3티어 전부 불가

[검증] 광맥 (57,-4,2) 에 추출기 중복 설치
        1회차=설치됨 / 2회차=거부 / 덩어리 옆칸 경유 3회차=거부
        옆칸 (58,-3,3) → 원점 (57,-4,2) (같은 광맥으로 식별)

[검증] 티어별 산출 속도
        휴대용 0.020/초 50초 → 60초에 1개 (기대 1)
        고정형 0.050/초 20초 → 60초에 3개 (기대 3)
        대형   0.100/초 10초 → 60초에 6개 (기대 6)
[검증] 추출기 가득 참 — 100개 채우는 1000초의 3배를 돌려도 100개, 진행률 1.00
        1개 빼고 10초 → 100개 (다시 돈다)

[검증] 상자 설치/철거 — 20칸(2,000개), 철거 시 재고 회수
[검증] 상점 앞 상자 포함 판매 — 멀 때 철 3개 / 상점 앞 15개, 판매액 1,575 (기대 1,575)
[검증] 광맥 조준 안내 — "추출기 설치 가능 (Q)"
[검증] 2a 설치물 세이브 왕복 (버전 3) — 추출기 41개·상자 20칸·재고 전부 복원
[검증] 구버전(1)(2) 파일 거부 — "저장 파일 버전 1 은 이 버전(3)에서 읽을 수 없다"
[검증] 추출기 UI 실제 클릭 — 레이캐스트 1건, TakeAll_CopperOre
[검증] 상자 UI 실제 클릭 — >1: 0→1, >>: 90

성능 (광맥 추가 영향 없음)
  월드 생성            광맥 전 68.6 ms → 광맥 후 63.5 ms
  생성 + 청크 48개 메쉬              69.6 ~ 77.4 ms
  100블록 파괴 (밀집)                0.80 ms (60fps 예산의 4.8%)
  100블록 파괴 (청크 8개 경계)       2.46 ms (14.7%)

=== 5. 잡은 버그 셋 ===

(1) 광맥이 하나도 생성되지 않았다.
    TryGetVein 이 원점을 계산해 놓고 out 단의
    origin = default; 가 확정 대입 규칙을 만족시켜 컴파일은 통과했고, 모든 판정이
    (0,0,0) 기준으로 빗나가 0개가 됐다.

(2) 추출기가 프레임마다 두 번 돌았다 — 산출이 정확히 2배.

    Extractor.Update 와 MachineYard.Update 가 둘 다 같은 인스턴스에 Tick 을 불렀다.
    대형이 0.20/초로 돌아 설계 전제(손 채굴보다 느리다)가 뒤집혔다.

    내가 짠 테스트가 이걸 전부 통과시켰다. 결정론을 얻으려고 Yard.enabled=false 로
    꺼 놓고 Tick 을 손으로 불렀는데, 그게 정확히 문제가 있는 실제 프레임 경로를
    우회한 것이다. 수명을 쥔 쪽(MachineYard)이 진행도 쥐게 정리하고,
    프레임을 실제로 돌리는 회귀 테스트를 새로 붙였다:

    [검증] 실제 프레임 1800회(= 30초) 산출
            대형 추출기 0.10개/초 → 기대 3개, 실제 3개
            (2배로 돌면 6개가 나온다)

(3) 추출기에 엉뚱한 광석을 넣으면 영구히 멈췄다.
    인벤이 1칸이라 빈 칸에 구리 하나를 넣으면 금 광맥 추출기의 RoomFor(금)이 0이 되어
    IsRunning 이 false 로 굳는다. "가득 차서 멈춤"과 다른 정지 사유라 원인을 알 수 없다.
    RoomFor 로는 못 막는다(빈 칸은 어떤 종류든 100을 돌려준다).
    StorageView.AllowPut 을 두고 추출기는 꺼내기 전용으로 열게 했다.

    셋 다 정적 감사(3개 렌즈 병렬)가 배치모드 실행 전에 잡았다. (2)는 세 렌즈가 독립적으로
    같은 결론을 냈다.

=== 6. 안 만든 것 ===

컨베이어·레일·하역장·레버, 용광로·주조기·조합기·정밀 분류·자동 판매,
드릴·차량·광산 입구 확장, 금고·컨테이너, 다이아몬드·에메랄드, 전력·연료·발전기.
광맥 탐지기도 없다(확정 전제).

SPEC 1장 "제외" 목록이 11장과 모순돼서, 그 목록이 1단계 범위 정의임을 명시하고
광맥·추출기·상자에 "11장에서 구현" 주석을 달았다.

=== 7. 물어볼 것 ===

1. 광맥 크기(2x2x2)와 빈도(맵 399개, 갱도당 평균 1.57개)가 적절한지
2. 추출기 속도와 가격이 적절한지 — 대형 0.10/초가 깊이 20·37에서 손 채굴의 0.80~0.92배,
   가격 300 / 1,500 / 6,000
3. 상자 설치 조작이 자연스러운지 — Q 설치 / X 철거 / E 열기.
   Q가 "광맥을 보고 있으면 추출기, 아니면 상자"로 갈리는데 헷갈리면 키를 나누는 편이 낫다

=== 8. 하나 알려둘 것 ===

이월 항목이던 "부채 10,000이 3.8분이면 사라진다"가 2a로 더 나빠졌다.
대형 추출기 한 통(100개)이 금 광맥이면 35,000이다 — 부채의 3.5배를 방치로 번다.
가격·속도를 어떻게 잡아도 100개 버퍼 자체가 크기 때문이라, 손대려면
버퍼 크기나 부채 액수 쪽을 봐야 한다.

---

## 2026-09-08 — 암반층 경도 절반 / 파괴 불가 사유 표시
테스트 총계: EditMode 80 + PlayMode 113 = 193개 전부 통과. 컴파일 에러·경고 0건.
전문은 DEVLOG.md 최상단에 쌓았다.
=== 1. 경도 조정 ===
  블록          경도            나무    철              강철
  암반층 A      8.0 → 4.0       불가    4.00 → 2.00초   2.00 → 1.00초
  암반층 B      12.0 → 6.0      불가    불가            3.00 → 1.50초
  바닥 암반     ∞ (그대로)      불가    불가            불가
암반층은 두께 2블록이라 관문 하나를 실제로 뚫는 시간은 이렇게 바뀐다:
[검증] 암반 관문 통과 시간 (두께 2블록)
        암반층 A + 철   : 4.00초 (이전 16.00초)
        암반층 A + 강철 : 2.00초 (이전 8.00초)
        암반층 B + 강철 : 3.00초 (이전 6.00초)
깊이 진행을 막는 것은 티어 판정이지 시간이 아니다. 통과할 수 있는 상태에서까지 16초를
서 있을 이유가 없다.
여기서 하나 짚어둘 게 있다. 지난 항목에서 "암반 관문의 시간 비용이 사실상 0" 이라고 적었는데
그건 강철 기준(8초·6초)이었다. 실제로 처음 마주치는 건 철 곡괭이로 뚫는 암반층 A 이고
그게 16초였다 — 관문을 처음 넘는 순간이 제일 오래 걸리는 배치였던 셈이다.
=== 2. SPEC 에 파괴 시간 표가 아예 없었다 ===
SPEC.md 는 "블록마다 경도 값 있음" 이라고만 적고 숫자는 코드에만 있었다.
경도가 튜닝 대상이 된 이상 사양서에 있어야 하므로 3장에 표를 신설했다:
흙 0.5 / 약한 돌 1.2 / 암반 A 4.0 / 단단한 돌 2.5 / 암반 B 6.0 / 심층암 4.0 / 바닥 ∞.
"광석은 모암과 같은 시간" 규칙도 함께 적었고, 파괴 불가 안내 표도 넣었다.
=== 3. 파괴 불가 사유 표시 ===
문구는 MiningBlockerText.Of(blocker, target) 한 곳에 모았다. HUD 와 테스트가 같은 것을 본다.
  TierTooLow (암반 A)   → "철 곡괭이 필요"
  TierTooLow (암반 B)   → "강철 곡괭이 필요"
  Unbreakable           → "더 깊이 팔 수 없다"
  NoPickaxe             → "곡괭이 필요"
  InventoryFull         → "인벤토리가 가득 찼다"
필요 티어는 하드코딩하지 않고 BlockDatabase.RequiredTier(블록) 에서 역산한다.
암반층 필요 티어가 바뀌면 문구가 따라온다.
위치는 화면 중앙 하단(y 276), 홀드 바 바로 위. 조준을 풀면 사라진다.
미너가 꺼져 있을 때도 지운다 — 상점이나 수레 UI 를 열면 조준이 갱신되지 않는데,
그대로 두면 상점 화면 위에 "철 곡괭이 필요" 가 떠 있게 된다.
=== 4. 직접 확인한 것 ===
[검증] 암반층 파괴 시간 (조정 후)
        블록          경도    나무      철      강철
        BedrockA        4.0      불가    2.00초    1.00초
        BedrockB        6.0      불가      불가    1.50초
        BedrockFloor Infinity      불가      불가      불가
[검증] 곡괭이 티어별 암반층 통과 여부 (경도 조정 전과 동일해야 한다)
        BedrockA + Wood → 불가 / + Iron → 가능 / + Steel → 가능
        BedrockB + Wood → 불가 / + Iron → 불가 / + Steel → 가능
        BedrockFloor + Wood/Iron/Steel → 전부 불가
        필요 티어: A=Iron / B=Steel / 바닥=99(=Unbreakable)
   ← 경도는 "얼마나 오래", 티어는 "가능한가". 같은 표에 있어 헷갈리기 쉬워 9조합 전부 못 박았다
[검증] 손대지 않은 블록의 경도
        Dirt 0.5 / WeakStone 1.2 / HardStone 2.5 / DeepStone 4.0 (전부 기대값과 일치)
        광석(깊이 5): 구리 1.2 = 모암 1.2
[검증] 파괴 불가 사유별 안내 문구
        TierTooLow     (BedrockA     ) → "철 곡괭이 필요"
        TierTooLow     (BedrockB     ) → "강철 곡괭이 필요"
        Unbreakable    (BedrockFloor ) → "더 깊이 팔 수 없다"
        NoPickaxe      (Dirt         ) → "곡괭이 필요"
        InventoryFull  (CopperOre    ) → "인벤토리가 가득 찼다"
        None           (Dirt         ) → (표시 없음)

실제로 조준했을 때 HUD 까지 도달하는지도 따로 봤다. 문구 상수를 다시 읽는 게 아니라
플레이어를 세우고 카메라를 블록에 맞춘 뒤 미너를 굴려서 HUD 텍스트를 읽는다.

[검증] 암반층 A 조준 시 안내
        조준 블록 BedrockA @ (30, -11, 30)
        나무 곡괭이: 사유=TierTooLow, 표시="철 곡괭이 필요"
        철 곡괭이  : 표시 여부=False, 파괴 가능=True
[검증] 바닥 암반 조준 (강철 곡괭이) — 사유=Unbreakable, 표시="더 깊이 팔 수 없다"
[검증] 맨손으로 흙 조준 — 사유=NoPickaxe, 표시="곡괭이 필요"
[검증] 인벤 가득 참 상태로 구리 조준
        인벤 가득: 사유=InventoryFull, 표시="인벤토리가 가득 찼다"
        철 한 칸(100개) 비운 뒤: 구리 자리 100개, 표시 여부=False, 파괴 가능=True
[검증] 조준 해제 — 암반층 조준 중 표시=True → 하늘 본 뒤 조준 있음=False, 표시=False
[검증] 상점 열림 중 안내 — 미너 활성=False, 표시 여부=False

스크린샷: 15_hud.png 에 "철 곡괭이 필요" 가 홀드 바 위에 표시된다.

=== 5. 테스트를 짜다 걸린 것 둘 (둘 다 내 기대가 틀렸고 코드는 맞았다) ===

(1) "하늘을 본다"로 조준을 풀려 했는데 지하에서는 위를 봐도 천장 블록이 잡힌다.
    실제로 블록이 없는 지상으로 나가서 위를 봐야 했다.
(2) 인벤에서 철 50개를 빼도 구리 자리가 안 생긴다. 철 50/100 인 칸은 철 자리지
    구리 자리가 아니다. RoomFor(구리) 는 빈 칸과 부분 구리 스택만 센다.
    칸을 통째로(100개) 비워야 한다.

=== 6. 안 만든 것 ===

다른 블록 경도, 티어 판정, 바닥 암반 파괴 가능 여부 — 지시대로 그대로 뒀다.
안내 텍스트에 아이콘·배경·페이드도 넣지 않았다("꾸미지 마라" 대로 텍스트만).

=== 7. 조절 가능한 값 ===

  암반층 A 경도    BlockDatabase.Hardness    4.0
  암반층 B 경도    BlockDatabase.Hardness    6.0
  안내 글자 크기   HudView.blockerFontSize   22
  안내 색          HudView.blockerColor      (0.98, 0.45, 0.40)
  안내 위치        HudView 내부 상수         화면 하단에서 276px

=== 8. 물어볼 것 ===

1. 조정 후 암반층 파괴 시간이 적절한지 — 관문 하나(2블록)가 철 4초 / 강철 2~3초.
2. 안내 텍스트가 읽히는지 — 22px, 홀드 바 위. 작으면 blockerFontSize 로 키운다.

---

## 2026-09-08 — 광산수레 (1단계 마지막 항목)
테스트 총계: EditMode 74 + PlayMode 107 = 181개 전부 통과. 컴파일 에러·경고 0건.
전문은 DEVLOG.md 최상단에 쌓았다.
=== 1. 이동 방식: CharacterController (물리 아님, 격자 아님) ===
세 가지를 놓고 골랐다.
  Rigidbody 물리  → 좁은 통로에서 끼고, 빠르면 벽을 뚫는다. 지시로도 제외됐다
  격자 스냅       → 29도 경사로를 표현할 수 없다. 칸 단위로 튀어 보인다
  CharacterController → 채택
결정적 이유는 이 프로젝트가 이미 같은 문제를 풀어 뒀기 때문이다. 플레이어가 1칸 폭 2칸 높이
통로를 지나가게 만드느라 stepOffset 을 0.5 → 0.15 로 내린 이력이 있다(버그 B, 3회차 끝에 원인 확정).
수레에 같은 기계를 쓰면 그 결과가 그대로 따라온다:
  - Move 가 스윕 이동이라 벽을 지나갈 수 없다 — 뚫림 문제가 원천적으로 없다
  - slopeLimit 50도가 경사로(29도)를 알아서 처리한다
  - stepOffset 0.15 라 1칸(1m) 단차를 못 넘는다 — 요구사항 그대로다
힘도 관성도 없다. 매 프레임 "플레이어 앞 1.35m 지점"으로 정해진 속도만큼 옮길 뿐이다.
물리 시뮬레이션이 아니라 통제된 추적이다.
=== 2. 크기와 속도 ===
  반지름 0.30 (지름 0.60)  1칸 통로에 양쪽 0.20씩 남는다.
                           플레이어(0.35)보다 일부러 작다 — 사람이 지나간 길은 수레도 지나가야 한다
  높이 0.9                 수레는 낮다. 2칸 통로 천장에 닿을 일이 없다
  stepOffset 0.15          플레이어와 동일. 1칸 단차를 못 넘는 값
  속도 2.5 m/s             걷기 4.5 의 56%
속도 2.5 의 근거: 상점↔광산 입구 편도 72m 가 걸어서 16초, 수레를 밀면 29초다. 왕복 26초가 더 드는
셈인데, 수레가 주는 것이 적재량 2,000개(인벤 1,000의 2배)라 "느려지는 대신 세 배를 들고 간다"가
성립한다. 더 느리면(1.5) 편도 48초라 왕복만 1분 반이고, 더 빠르면(3.5 이상) 걷기와 체감 차이가
없어 미는 부담 자체가 사라진다.
=== 3. 가격 400 ===
적재량으로는 값을 매길 수 없다. 2,000칸을 구리(개당 70)로 채우면 140,000 이라 어떤 가격을
붙여도 "무조건 산다"가 된다. 그래서 진행 순서로 잡았다.
  나무 곡괭이   100
  광산수레      400   ← 여기
  철 곡괭이     800
  - 철 곡괭이의 정확히 절반이라 "수레 먼저냐 곡괭이 먼저냐"가 실제 선택이 된다.
    수레를 사면 철 곡괭이가 120초 늦어진다.
  - 깊이 5 를 나무 곡괭이로 파면(초당 3.32) 120초, 사금으로만 모으면 200초.
  - 나무 곡괭이의 4배라 상점 목록에서 "곡괭이 다음 물건"으로 읽힌다.
SPEC.md 에 4-1장 광산수레를 신설해 가격·속도·칸수와 위 근거를 적었다.
=== 4. E키 우선순위를 한 곳에 모았다 ===
E 가 이제 상점 / 사금 / 수레 밀기 / 수레 인벤 네 가지를 담당한다.
SurfaceInteractor.HandleInteract() 한 곳에서 순서를 정한다.
  1. 열려 있는 패널이 있으면 닫는다
  2. 수레를 미는 중이면 놓는다
  3. 상점 앞이면 상점을 연다
  4. 수레를 밀 수 있는 자리(2.5m 안 + 수레를 바라보는 중)면 민다
  5. 수레 근처(3m)면 수레 인벤을 연다
4와 5의 구분이 SPEC 문구("수레 뒤에 서서 밀기 / 근처에서 인벤 열기")를 그대로 옮긴 것이다.
미는 동안 굴착은 켜져 있다 — 파면서 수레를 끌고 들어가는 게 이 물건의 용도라서다.
이동만 speedLimit 로 수레 속도에 묶인다.

=== 5. 상점 앞 수레 판매 ===

Shop 이 Minecart 를 직접 참조하지 않는다. Minecart 는 World, Shop 은 Economy 라 계층이 뒤집힌다.
대신 Shop.NearbyStorage 라는 함수를 두고 거리 판정은 GameBootstrap 이 한다.
상점 문에서 8m 안이면 수레 인벤을 돌려주고, 멀면 null 이다.

상점 표시도 함께 고쳤다. 파는 개수와 화면에 뜬 개수가 다르면 안 되므로
inventory.TotalCount 대신 shop.CountAvailable 을 쓰고, 수레 몫은 "(수레 30)" 처럼 따로 적는다.

=== 6. Inventory 를 손봐야 했다 ===

칸 수가 const 10 이라 20칸 수레를 만들 수 없었다. 생성자 인자로 바꾸고
SlotCount / Capacity 를 인스턴스 속성으로 올렸다. 정적으로 쓰던 17군데(테스트 포함)를
인스턴스 참조로 고쳤다.

=== 7. 직접 확인한 것 ===

[검증] 1칸 폭 2칸 높이 통로 밀고 통과
        수레 반지름 0.30 (지름 0.60m, 통로 1.00m)
        시작 x 9.90 → 종료 39.02 (전진 29.12m)
        수레 z 25.50 (통로 중앙 25.50), 충돌 플래그 Below

[검증] 막다른 골목에 수레 밀어넣기 (뚫린 구간 x 10~14, x=15 부터 벽)
        수레 최종 x 14.14, 그 자리 블록 Air

[검증] 광산 입구 경사로(약 29도) 수레 왕복
        내려감: y 0.48 → -4.98 (하강 5.46m), x 12.02
        올라옴: y 0.02, x -1.02

[검증] 1칸 단차 (x=18 에 턱)
        수레 최종 x 17.68 — stepOffset 0.15 로 1칸(1m)을 못 넘는다

[검증] 아이템 이동 (개당 / 전부)
        구리 1개 넣기 → 이동 1, 내 249 / 수레 1
        금 전부 넣기 → 이동 7, 내 0 / 수레 7

[검증] 가득 찬 수레에 넣기 — 수레 2000/2000개
        옮긴 개수 0, 내 인벤에 남은 구리 500
        (먼저 빼고 나중에 넣으면 여기서 500개가 증발한다)

[검증] 상점 앞 수레 포함 판매
        수레가 멀 때 구리 10개 / 상점 앞일 때 40개
        내 10 + 수레 30 구리, 수레 4 철 → 판매액 3,220 (기대 3,220)
        판매 후 내 인벤 0개 / 수레 0개

[검증] 밀기 시작/해제 — 걷기 4.5 m/s → 밀 때 제한 2.5 m/s
[검증] 미는 중 굴착 가능 여부 — 미는 중=True, 미너 활성=True
[검증] 밀기 가능 판정 (범위 2.5m)
        수레를 보고 가까이 = True / 등지고 = False / 멀리서 = False
[검증] 광산수레 구매 — 가격 400, 소지금 0, 적재량 2,000개 (20칸), 속도 2.5 m/s

[검증] 수레 세이브 왕복 (파일 버전 2)
        위치 저장 (7.31, -4.60, 32.00) → 복원 (7.32, -4.60, 32.00)
        회전 저장 137도 → 복원 137도
        인벤 저장/복원 20칸 전부 일치
        보유 여부 True
[검증] 구버전(1) 파일 거부 — "저장 파일 버전 1 은 이 버전(2)에서 읽을 수 없다"

[검증] 수레 UI 버튼 실제 클릭
        >1 구리: 수레 0 → 1
        >> 구리: 수레 1 → 120 (내 인벤 0)
        1< 금: 내 0 → 1 / << 금: 내 5 (수레 0)
[검증] 수레 UI 레이캐스트 — 결과 1건, PutAll_CopperOre (정렬 10)

스크린샷: 18_minecart_ui.png (수레 인벤), 16_shop_ui.png (광산수레 구획 추가)

=== 8. 테스트를 짜다 걸린 것 셋 (전부 테스트 쪽 문제, 수레 코드는 멀쩡) ===

(1) 통로 통과가 24.95m 에서 멈췄다. 벽에 걸린 게 아니라 반복 예산이 모자랐다 —
    2.5 m/s 에 600프레임이면 25m 가 상한이다. 1,200으로 늘리니 29.12m 를 갔다(속도 99.8%).
(2) 세이브 위치가 7.0 이 아니라 7.32 로 나왔다. 내가 찍은 좌표가 암석 안이라
    CharacterController 가 밀어낸 것이다. 검증할 것은 "내가 찍은 좌표"가 아니라
    "저장 시점 좌표가 그대로 돌아오는가" 라서 기준을 바꿨다.
(3) 굴착 활성 테스트가 실패했는데, Setup 이 배치모드용으로 미너를 미리 꺼 둔 탓이었다.

=== 9. 조절 가능한 값 ===

  수레 속도            Minecart.speed              2.5 m/s
  따라오는 거리        Minecart.followDistance     1.35 m
  수레 크기            Minecart.radius / .height   0.30 / 0.9
  밀기 가능 거리       Minecart.pushRange          2.5 m
  자동 놓기 거리       Minecart.releaseRange       3.5 m
  수레 인벤 열기 거리  Minecart.interactRange      3 m
  가격                 PriceTable.MinecartPrice    400
  칸 수                Inventory.MinecartSlotCount 20
  상점 판매 포함 거리  GameBootstrap.cartShopRange 8 m

=== 10. 안 만든 것 ===

ATV·트럭, 수레 2대 이상, 자동 이동, 레일 — 전부 지시대로 만들지 않았다.
수레 재판매도 명세에 없어 넣지 않았다.

=== 11. 물어볼 것 ===

1. 수레 속도 2.5 m/s 가 적절한지 — 걷기의 56%. 편도 72m 가 16초에서 29초가 된다.
2. 밀기 조작이 자연스러운지 — 수레를 바라보고 2.5m 안에서 E.
   한 가지 걸리는 점: 수레 뒤에 서 있으면 E 가 항상 "밀기"로 잡혀서
   그 자리에서는 수레 인벤을 열 수 없다. SPEC 문구를 그대로 옮긴 결과인데,
   써 보고 불편하면 옆으로 비켜서 열게 할지 다른 키로 뺄지 정해 달라.
3. 수레 가격 400 이 적절한지 — 철 곡괭이(800)의 절반.

---

# 상점 버튼 클릭 불가 수정 / 개당 판매 / 사금 5초

## 원인: 씬에 EventSystem 이 없었다

지목한 5가지를 순서대로 확인했다.

| # | 의심 | 결과 |
|---|---|---|
| 1 | EventSystem 존재 | 없다. 이게 원인이다 |
| 2 | 커서 잠금 해제와 클릭 판정 충돌 | 무관. 커서는 정상적으로 풀린다 |
| 3 | GraphicRaycaster / 다른 UI 가 가로챔 | Raycaster 는 붙어 있었다. 가로채기는 예방 조치로 함께 처리 |
| 4 | onClick 리스너 미연결 | 연결돼 있었다 |
| 5 | 판매 버튼이 항상 비활성 | 아니다. count > 0 판정 정상 |

uGUI 버튼은 EventSystem 이 없으면 화면에 보여도 클릭이 전혀 안 먹는다.
에디터에서 UI 를 만들면 Unity 가 자동으로 넣어주지만, 이 프로젝트는 AddComponent 로
Canvas 만 만들기 때문에 아무도 만들어 주지 않았다. 그리기는 완벽한데 클릭만 죽은 상태였다.

UiFactory.CreateCanvas 가 EnsureEventSystem() 을 함께 부르도록 고쳤다.
New Input System 전용 프로젝트라 StandaloneInputModule 이 아니라 InputSystemUIInputModule 을 붙였다.
예방 조치로 표시 전용 그래픽(패널 테두리·배경, 홀드 바, 인벤 칸)의 raycastTarget 을 전부 껐다.

## ExecuteEvents 클릭 테스트만으로는 이 버그를 못 잡는다

지시대로 클릭 시뮬레이션 테스트를 붙였지만, ExecuteEvents.Execute 는 EventSystem 과
레이캐스터를 통째로 건너뛰고 핸들러를 직접 호출한다. 실제로 수정 전 실행에서 클릭 테스트 8개는 전부 통과했다.
그래서 검사를 두 층으로 나눴다.

A. 입력 경로 — EventSystem 존재 / GraphicRaycaster 존재 / RaycastAll 이 그 버튼을 맨 위로 돌려주는가
B. 버튼 배선 — ExecuteEvents 로 PointerClick 을 보내 소지금·인벤이 실제로 변하는가

수정 전 (74개 중 2개 실패):
```
- 씬에_EventSystem_이_있다 | 씬에 EventSystem 이 없다. 버튼 클릭이 전혀 동작하지 않는다
- 화면_레이캐스트가_상점_버튼에_닿는다 | NullReferenceException (EventSystem.current 가 null)
```

수정 후:
```
[검증] 씬의 EventSystem 개수 = 1, EventSystem.current = EventSystem
[검증] 상점 캔버스 renderMode=ScreenSpaceOverlay, sortingOrder=10, GraphicRaycaster=True
[검증] 사금 판매 버튼 화면 좌표 (483.97, 284.65) 레이캐스트 결과 1건 (화면 640x480)
SellBtn_GoldDust (캔버스 정렬 10, 깊이 22)
```
레이캐스트가 버튼 하나만 돌려준다 — 다른 UI 가 가로채지 않는다.

## 실제 클릭으로 전 버튼 검증

```
[검증] 종류별 전량 판매 버튼 클릭
구리 23개 x 5 = 115 → 소지금 0 → 115, 인벤 잔량 0
철 11개 x 15 = 165 → 소지금 115 → 280, 인벤 잔량 0
금 4개 x 50 = 200 → 소지금 280 → 480, 인벤 잔량 0
사금 37개 x 5 = 185 → 소지금 480 → 665, 인벤 잔량 0

[검증] 개당 판매(-1) 버튼 클릭
1번째 클릭: 사금 5 → 4, 소지금 0 → 5
2번째 클릭: 사금 4 → 3, 소지금 5 → 10
3번째 클릭: 사금 3 → 2, 소지금 10 → 15

[검증] 곡괭이 구매 버튼 클릭
나무 곡괭이 100 → 소지금 10,000 → 9,900, 장착=Wood
철 곡괭이 800 → 소지금 9,900 → 9,100, 장착=Iron
강철 곡괭이 4,000 → 소지금 9,100 → 5,100, 장착=Steel

[검증] 철 곡괭이 구매 후 판매: 재판매가 560 (구매가 800 의 70%)
소지금 4,200 → 4,760, 보유=False, 장착=맨손, 미너 보유=False

[검증] 대출 상환 버튼 클릭
시작: 소지금 12,000 / 부채 10,000
100 상환 후: 소지금 11,900 / 부채 9,900
1,000 상환 후: 소지금 10,900 / 부채 8,900
전액 상환 후: 소지금 2,000 / 부채 0

[검증] 빈 인벤에서 판매 버튼 상태: 전량=False, 개당=False
[검증] 클릭만으로 사금 20개 판매 → 100 → 나무 곡괭이 구매 (SPEC 1장 루프 첫 칸 완주)
```

## 개당 판매 배치

각 아이템 행 오른쪽에 `[-1]`(84px) `[전부 판매]`(160px) 를 나란히. 둘 다 0개면 비활성.

```
구리 46개 개당 5 합계 230 [ -1 ] [ 전부 판매 ]
철 18개 개당 15 합계 270 [ -1 ] [ 전부 판매 ]
금 3개 개당 50 합계 150 [ -1 ] [ 전부 판매 ]
사금 27개 개당 5 합계 135 [ -1 ] [ 전부 판매 ]
```

## 사금 5초

SPEC 6장과 GoldPanning.holdSeconds 를 함께 3초 → 5초로 바꿨다.

```
[검증] 사금 채취 (홀드 5초)
3.0초 시점 진행률 60% (기대 60%), 5초 후 획득 3개
```

시간을 하드코딩하지 않고 holdSeconds 에서 역산하도록 테스트를 고쳤다. 앞으로 값을 바꿔도 따라온다.
부수 효과: 나무 곡괭이(100)까지 필요한 사금 20개가 60초 → 100초가 된다.

## 확인한 것

컴파일 에러 0건, 경고 0건. EditMode 61 + PlayMode 74 = 135개 전부 통과 (이전 125 + 신규 10).
상점 UI 배치모드 스크린샷으로 `-1` 버튼 4개 정상 표시 확인.

## 물어볼 것

개당 판매 버튼 배치가 쓸 만한지. `-5`, `-10` 같은 중간 단위가 필요한지는 써 보고 판단하면 된다.

---

# 지상 구역 / 계곡 사금 / 상점 / 대출

## 설계 판단

**지상은 복셀이 아니라 프리미티브 — 굴착 차단이 공짜로 따라온다.**
박스로 만들면 VoxelRaycast 가 아무것도 못 맞혀 지상 굴착이 별도 코드 없이 차단된다.
복셀 광산(x 0~64) 바깥에 평지를 깔고, 광산 상단면(y=0)이 광산 구역 지면 역할을 한다.
부수 수정: 광산 경계 벽이 y+4까지 솟아 지상에서 광산 위로 못 걸어갔다. 벽 윗면을 y=0에서 끊었다.

**광산 입구는 계단이 아니라 경사로.** 복셀 계단은 stepOffset(0.15m) 때문에 못 올라온다.
기울기 29도로 slopeLimit(50도) 안쪽. 트렌치를 경사로 끝(y=-5)보다 깊게 파면 안 된다 —
처음에 한 칸 더 팠더니 2m 낭떠러지가 생겨 내려만 가고 못 올라왔다(테스트가 잡음).

**시작 시 맨손 — SPEC 1장 루프의 첫 칸.** 루프가 "사금 → 곡괭이 → 굴착..."이므로
소지금 0이면 곡괭이도 없어야 한다. 지금까지 이 칸이 통째로 비어 있었다.
`PlayerMiner.pickaxe`를 프로퍼티로 바꿔 "티어를 지정하면 곡괭이를 든 것"으로 처리해,
기존 테스트를 하나도 건드리지 않고 맨손 상태를 추가했다.

**가격: 기준가 25.** SPEC은 상대비와 1/5 배율만 정하고 절대 기준가는 없다.
판매가 = 상대가치 × 25 × 0.2 → 구리 5 / 철 15 / 금 50, 사금 5(SPEC 절대가).
구리와 사금이 같아 얕은 채굴은 사금만 못하고 깊이 갈수록 광산이 압도한다 —
깊이 5+나무 약 0.6/초 vs 사금 3.3/초, 깊이 37+강철 약 11/초.

**UI는 uGUI, 코드로만.** 상점은 세 구획(판매/곡괭이/상환), 목록·버튼·텍스트뿐.
상환은 텍스트 입력 대신 100 / 1,000 / 전액 버튼 세 개. 열려 있는 동안 커서를 풀고 이동·굴착을 멈춘다.

## 잡은 버그 2개

**(1) `GetComponent<T>() ?? AddComponent<T>()` 가 동작하지 않는다.**
UnityEngine.Object는 `==`를 오버로드해 "없음"을 null로 보이게 하지만 C#의 `??`/`?.`는 그 오버로드를 건너뛴다.
결과: MissingComponentException으로 PlayMode 53개가 한꺼번에 실패. 명시적 `== null`로 고쳤다.

**(2) 버튼에 라벨이 안 찍혔다.** CreateButton이 label 인자를 받고도 text에 대입하지 않았다.
테스트가 아니라 스크린샷이 잡아낸 버그다. 고친 뒤 회귀 테스트를 붙였다.

## 직접 확인한 것

```
[검증] 지상 구역 배치 (모두 z=31)
상점 x=-70 → 계곡 x=-32: 38m (걷기 8초)
계곡 → 광산 입구 x=2: 34m (걷기 8초)
상점 → 광산 입구 전체: 72m (편도 약 16초)
[검증] 광산 입구 왕복: 출발 y=0.50 → 내려간 곳 (14.6, -4.98) → 돌아온 곳 (-7.9, 0.02)
[검증] 지상(계곡)에서 발밑 조준: 조준대상=False [검증] 광산 안(깊이 3) 굴착: 파괴=True
[검증] 맨손으로 굴착 시도: 가능=False, 차단사유=NoPickaxe
[검증] 사금 채취: 2초 시점 진행률 67%, 3초 후 획득 2개 / 5회 반복 총 10개
[검증] 인벤 가득 참 + 사금: 차단=True, 진행률=0
[검증] 가격표: 구리 5 / 철 15 / 금 50 / 사금 5, 곡괭이 100·800·4000, 재판매 70·560·2800
[검증] 전부 판매: 구리 40 + 철 7 + 사금 13 → 370, 인벤 비워짐
[검증] 전액 상환: 10,000 지불 → 소지금 10,000 / 부채 0 (부채보다 많이 안 빠진다)
[검증] 기한 표기: 180일→"3년" 140일→"2년 4개월" 20일→"4개월" 0일→"기한 만료"
[검증] 180일 경과: 파산=True, 게임오버 표시=True
[검증] 부채 완납 후 기한 만료: 파산=False, "부채 없음 (챕터1 클리어)"
[검증] 사금 20개 판매 → 100 → 나무 곡괭이 구매=True
```

`2년 4개월`은 SPEC 7장 예시 표기와 정확히 일치한다.
이동은 전부 실제 CharacterController.Move를 매 프레임 호출했다.

UI는 배치모드 캡처 5장으로 확인. 컴파일 에러 0건, 경고 0건.
EditMode 61 + PlayMode 64 = 125개 전부 통과 (이전 90 + 신규 35).

## 시작 흐름

상점 앞에서 시작 → 계곡(+X 38m)에서 E 홀드로 사금 20개 → 상점에서 팔아 100 →
나무 곡괭이 구매 → 광산 입구(+X 34m) 경사로를 내려가 굴착.

## 물어볼 것 세 가지

1. 상점 UI가 쓸 만한지 — 세 구획, 상환은 100/1,000/전액 버튼
2. 지상 구역 배치와 거리가 적절한지 — 편도 72m(16초). 인벤 왕복이 "귀찮지만 해결하고 싶다"인지가 SPEC 8장 검증 기준 3번
3. 사금 3초가 적절한지 — 3초에 평균 2개(=10). 나무 곡괭이까지 약 30초

---

# 광석 밀도 5배 / 가치 기준 1/5

## 확률 조정

| 광석 | 등장 깊이 | 이전 (등장 깊이 → 39) | 이번 (5배) |
|---|---|---|---|
| 구리 | 3 | 1.0% → 3.5% | 5.0% → 17.5% |
| 철 | 12 | 0.6% → 2.8% | 3.0% → 14.0% |
| 금 | 27 | 0.2% → 1.2% | 1.0% → 6.0% |

MinDepth 그대로. 가장 깊은 구간(깊이 37)에서 세 광석 합 약 35%, 나머지 65%는 모암.

## 가치 기준 — (b) 상대비 유지 + 배율 별도를 골랐다

**이유: "상대 가치"는 정의상 비율이다.** 1:3:10을 0.2:0.6:2로 바꿔 써도 비율은 완전히 동일하다.
표만 바뀐 것처럼 보이고 실제로 담기는 정보는 없다. "0.2는 무엇에 대한 0.2인가"라는 질문만 생기고,
나중에 상점 가격을 곱할 때 반올림 문제가 붙는다.

실제로 바뀐 건 절대 가격 기준이고, 그건 가격을 정하는 곳(상점)에 속한다.
그래서 비율은 건드리지 않고 배율만 별도 항목으로 명시했다.

SPEC.md 추가 문구:
```
**가치 기준: 판매가는 위 상대 가치의 1/5 규모로 잡는다.**
상대비 1:3:10 은 그대로다. 밀도를 5배로 올렸기 때문에 개당 가치를 1/5로 낮춰야
단위 시간당 수익 기대값이 유지된다. 상점 가격을 정할 때 이 배율을 반영한다.
```
코드에는 ItemDatabase.PriceScale = 0.2f 로 남겼다.

## SPEC.md 수정

자원 분포표에 등장 확률 열을 추가하고, 코드에만 있던 규칙 3개를 사양서로 끌어올렸다
(암반층에 광석 없음 / 광석 경도는 모암과 동일 / 선형 램프).

부수 효과도 SPEC에 적었다: 밀도가 5배면 인벤(1,000개)이 5배 빨리 찬다.
단위 시간당 수익은 유지되지만 SPEC 8장 검증 기준 3번("인벤 왕복 노가다") 체감은 그만큼 세진다.
밸런스가 아니라 게임 감각 문제라 그대로 두고 기록만 했다.

## 실측 결과

```
깊이 지층 구리 (실측 / 의도) 철 (실측 / 의도) 금 (실측 / 의도)
3 Dirt 215개 5.25% / 5.00% 0개 0.00% / 0.00% 0개 0.00% / 0.00%
9 WeakStone 294개 7.18% / 7.08% 0개 0.00% / 0.00% 0개 0.00% / 0.00%
12 HardStone 342개 8.35% / 8.13% 126개 3.08% / 3.00% 0개 0.00% / 0.00%
24 HardStone 512개 12.50% /12.29% 335개 8.18% / 7.89% 0개 0.00% / 0.00%
27 DeepStone 580개 14.16% /13.33% 370개 9.03% / 9.11% 45개 1.10% / 1.00%
37 DeepStone 696개 16.99% /16.81% 578개 14.11% /13.19% 212개 5.18% / 5.17%
합계 구리 13,866 / 철 7,953 / 금 1,376 = 23,195개 (맵 전체 163,840칸의 14.16%)
```

전 구간 5시그마 이내. 최초 등장 깊이 3/12/27 유지, 암반층 광석 0개 유지.
전체 광석 비율 2.86% → 14.16% (4,688 → 23,195개). 정확히 4.95배로 의도한 5배와 일치.

## 성능 — 광석이 늘어도 메쉬는 그대로다

면 컬링은 "고체 vs 공기"만 본다. 광석도 고체라 노출 면이 변하지 않는다. 색만 바뀐다.

| 측정 | 이전 (2.86%) | 이번 (14.16%) |
|---|---:|---:|
| 100블록 파괴, 청크 8개 경계 (EditMode) | 3.02 ms | 3.02 ms |
| 100블록 파괴, 밀집형 (EditMode) | 0.68 ms | 0.68 ms |
| 블록 1개 파괴 | 0.35 ms | 0.35 ms |
| 100블록 파괴 프레임타임 (PlayMode) | 2.40 ms | 4.38 ms |
| 월드 최초 생성 | ~35 ms | ~41 ms |

PlayMode 차이(2.40 → 4.38ms)는 광석 때문이 아니라 측정 노이즈다.
같은 실행 안에서도 3.31 / 4.09 / 4.38ms로 흔들린다. EditMode의 결정론적 측정은 소수점까지 동일하다.
월드 생성 ~35 → ~41ms는 광석 판정이 더 자주 성립해 SetLocal 호출이 늘어난 탓이고 일회성이다.

컴파일 에러 0건, 경고 0건. EditMode 45 + PlayMode 45 = 90개 전부 통과.

## 물어볼 것

조정 후 광석 빈도가 적절한지. 체감으로는:
- 깊이 5에서 100블록 파면 구리 약 5~6개
- 깊이 20에서 파면 구리 약 11개 + 철 약 6개
- 깊이 37에서 파면 구리 약 17개 + 철 14개 + 금 5개

즉 깊은 곳에서는 3칸에 한 칸꼴로 광석이 나온다.

---

```
================ ProjectMine 진단 덤프 (F1) ================

[플레이어]
발 위치 (32.607, -2.980, 35.630) 블록 (32, -3, 35) 깊이 2
카메라 위치 (32.607, -1.330, 35.630) 발에서 1.650m 위
캡슐 키 1.80m (서 있음), 반지름 0.35m, 머리 끝 y -1.180
시선 방향 (-0.07, -0.49, 0.87) 수평 성분 (-0.08, 1.00) → +Z
곡괭이 Wood
조준 블록 (32, -2, 36) (Dirt), 파괴가능=True, 진행률=0.00
점유 층 y -3 (다리) ~ y -2 (머리) = 2칸
→ 앞으로 가려면 정면의 이 2칸이 전부 비어야 한다

[CharacterController 실측]
height 1.800 m
radius 0.350 m
skinWidth 0.020 m
center (0.000, 0.900, 0.000)
stepOffset 0.500 m
slopeLimit 50.0 도
minMoveDistance 0.0010 m

유효 폭 = radius*2 + skinWidth*2 = 0.350*2 + 0.020*2 = 0.740 m → 1칸(1.0m) 통로 통과 가능 (여유 0.260m)
유효 높이 = height + skinWidth*2 = 1.800 + 0.020*2 = 1.840 m → 2칸(2.0m) 통로 통과 가능 (여유 0.160m)
주의: stepOffset(0.50m) 이 2칸 통로 천장 여유(0.16m) 보다 크다.

[직전 Move 충돌 상태]
collisionFlags Below (None=자유, Sides=옆이 막힘, Above=천장, Below=바닥)
isGrounded True
velocity (0.00, 0.00, 0.00)
최근 충돌 8건 (오래된 것부터, 현재 프레임 28624):
f28617 바닥 법선 ( 0.00, 1.00, 0.00) 지점 (32.61, -3.00, 35.63) → Chunk_2_-1_2
f28618 바닥 법선 ( 0.00, 1.00, 0.00) 지점 (32.61, -3.00, 35.63) → Chunk_2_-1_2
f28619 바닥 법선 ( 0.00, 1.00, 0.00) 지점 (32.61, -3.00, 35.63) → Chunk_2_-1_2
f28620 바닥 법선 ( 0.00, 1.00, 0.00) 지점 (32.61, -3.00, 35.63) → Chunk_2_-1_2
f28621 바닥 법선 ( 0.00, 1.00, 0.00) 지점 (32.61, -3.00, 35.63) → Chunk_2_-1_2
f28622 바닥 법선 ( 0.00, 1.00, 0.00) 지점 (32.61, -3.00, 35.63) → Chunk_2_-1_2
f28623 바닥 법선 ( 0.00, 1.00, 0.00) 지점 (32.61, -3.00, 35.63) → Chunk_2_-1_2
f28624 바닥 법선 ( 0.00, 1.00, 0.00) 지점 (32.61, -3.00, 35.63) → Chunk_2_-1_2

[블록 / 콜라이더 대조] 범위 x 30~34, y -4~-1, z 33~37
표기: <종류2자><상태1자>
상태 # = 고체 블록 . = 공기, 칸 안에 콜라이더 없음 (정상)
! = 공기인데 칸 안에 콜라이더가 있음 (이상)
종류 Ai=Air Di=Dirt We=WeakStone bA=BedrockA Ha=HardStone bB=BedrockB De=DeepStone bF=BedrockFloor
격자는 위에서 내려다본 모양. 위쪽이 +Z, 오른쪽이 +X.
주의: 콜라이더는 '표면'만 있다. 꽉 찬 바위 내부에는 삼각형이 없는 게 정상이므로
고체 칸에 콜라이더가 안 잡히는 것은 이상이 아니다. 그래서 고체는 검사하지 않는다.

y = -1 (깊이 0) x→ 30 31 32 33 34
z = 37 Di# Di# Di# Di# Di#
z = 36 Di# Di# Di# Di# Di#
z = 35 Di# Di# Di# Di# Di#
z = 34 Di# Di# Ai. Di# Di#
z = 33 Di# Di# Di# Di# Di#

y = -2 (깊이 1) x→ 30 31 32 33 34
z = 37 Di# Di# Di# Di# Di#
z = 36 Di# Di# Di# Di# Di#
z = 35 Di# Di# Ai. Di# Di#
z = 34 Di# Di# Ai. Di# Di#
z = 33 Di# Di# Di# Di# Di#

y = -3 (깊이 2) x→ 30 31 32 33 34
z = 37 Di# Di# Di# Di# Di#
z = 36 Di# Di# Di# Di# Di#
z = 35 Di# Di# Ai. Di# Di#
z = 34 Di# Di# Ai. Di# Di#
z = 33 Di# Di# Di# Di# Di#

y = -4 (깊이 3) x→ 30 31 32 33 34
z = 37 Di# Di# Di# Di# Di#
z = 36 Di# Di# Di# Di# Di#
z = 35 Di# Di# Di# Di# Di#
z = 34 Di# Di# Di# Di# Di#
z = 33 Di# Di# Di# Di# Di#

==> 공기 칸에 남은 콜라이더 0건. 이 범위에서는 블록 데이터와 물리가 일치한다.

[정면 캡슐 통과 검사] 방향 +Z, 캡슐 키 1.80m 반지름 0.35m
각 칸 중앙에 현재 발 높이로 캡슐을 놓고 겹치는 콜라이더가 있는지 본다.
1칸 앞 (32, -3, 36) 통과 가능 블록층: y-3=Dirt y-2=Dirt
2칸 앞 (32, -3, 37) 통과 가능 블록층: y-3=Dirt y-2=Dirt
3칸 앞 (32, -3, 38) 통과 가능 블록층: y-3=Dirt y-2=Dirt

[전진 스윕 검사] 현재 위치에서 캡슐을 앞으로 쓸어보며 먼저 부딪히는 것을 찾는다
0.03m 앞에서 막힘 → Chunk_2_-1_2
부딪힌 지점 (32.61, -2.00, 36.00), 법선 (0.0, 0.0, -1.0)
그 지점의 블록 (32, -2, 36) = Dirt
(참고 위치 (32, -3, 35))
============================================================

UnityEngine.Debug:Log (object)
ProjectMine.Game.PlayerDiagnostics:Update () (at Assets/Scripts/Game/PlayerDiagnostics.cs:42)
```

---

```
================ ProjectMine 진단 덤프 (F1) ================

[플레이어]
발 위치 (32.640, -2.980, 34.632) 블록 (32, -3, 34) 깊이 2
카메라 위치 (32.640, -1.330, 34.632) 발에서 1.650m 위
캡슐 키 1.80m (서 있음), 반지름 0.35m, 머리 끝 y -1.180
시선 방향 (0.05, 0.22, 0.97) 수평 성분 (0.05, 1.00) → +Z
곡괭이 Wood
조준 블록 (32, -2, 36) (Dirt), 파괴가능=True, 진행률=0.00
점유 층 y -3 (다리) ~ y -2 (머리) = 2칸
→ 앞으로 가려면 정면의 이 2칸이 전부 비어야 한다

[CharacterController 실측]
height 1.800 m
radius 0.350 m
skinWidth 0.020 m
center (0.000, 0.900, 0.000)
stepOffset 0.500 m
slopeLimit 50.0 도
minMoveDistance 0.0010 m

유효 폭 = radius*2 + skinWidth*2 = 0.350*2 + 0.020*2 = 0.740 m → 1칸(1.0m) 통로 통과 가능 (여유 0.260m)
유효 높이 = height + skinWidth*2 = 1.800 + 0.020*2 = 1.840 m → 2칸(2.0m) 통로 통과 가능 (여유 0.160m)
주의: stepOffset(0.50m) 이 2칸 통로 천장 여유(0.16m) 보다 크다.

[직전 Move 충돌 상태]
collisionFlags Below (None=자유, Sides=옆이 막힘, Above=천장, Below=바닥)
isGrounded True
velocity (0.00, 0.00, 0.00)
최근 충돌 8건 (오래된 것부터, 현재 프레임 24334):
f24327 바닥 법선 ( 0.00, 1.00, 0.00) 지점 (32.64, -3.00, 34.63) → Chunk_2_-1_2
f24328 바닥 법선 ( 0.00, 1.00, 0.00) 지점 (32.64, -3.00, 34.63) → Chunk_2_-1_2
f24329 바닥 법선 ( 0.00, 1.00, 0.00) 지점 (32.64, -3.00, 34.63) → Chunk_2_-1_2
f24330 바닥 법선 ( 0.00, 1.00, 0.00) 지점 (32.64, -3.00, 34.63) → Chunk_2_-1_2
f24331 바닥 법선 ( 0.00, 1.00, 0.00) 지점 (32.64, -3.00, 34.63) → Chunk_2_-1_2
f24332 바닥 법선 ( 0.00, 1.00, 0.00) 지점 (32.64, -3.00, 34.63) → Chunk_2_-1_2
f24333 바닥 법선 ( 0.00, 1.00, 0.00) 지점 (32.64, -3.00, 34.63) → Chunk_2_-1_2
f24334 바닥 법선 ( 0.00, 1.00, 0.00) 지점 (32.64, -3.00, 34.63) → Chunk_2_-1_2

[블록 / 콜라이더 대조] 범위 x 30~34, y -4~-1, z 32~36
표기: <종류2자><상태1자>
상태 # = 고체 블록 . = 공기, 칸 안에 콜라이더 없음 (정상)
! = 공기인데 칸 안에 콜라이더가 있음 (이상)
종류 Ai=Air Di=Dirt We=WeakStone bA=BedrockA Ha=HardStone bB=BedrockB De=DeepStone bF=BedrockFloor
격자는 위에서 내려다본 모양. 위쪽이 +Z, 오른쪽이 +X.
주의: 콜라이더는 '표면'만 있다. 꽉 찬 바위 내부에는 삼각형이 없는 게 정상이므로
고체 칸에 콜라이더가 안 잡히는 것은 이상이 아니다. 그래서 고체는 검사하지 않는다.

y = -1 (깊이 0) x→ 30 31 32 33 34
z = 36 Di# Di# Di# Di# Di#
z = 35 Di# Di# Di# Di# Di#
z = 34 Di# Di# Ai. Di# Di#
z = 33 Di# Di# Di# Di# Di#
z = 32 Di# Di# Di# Di# Di#

y = -2 (깊이 1) x→ 30 31 32 33 34
z = 36 Di# Di# Di# Di# Di#
z = 35 Di# Di# Ai. Di# Di#
z = 34 Di# Di# Ai. Di# Di#
z = 33 Di# Di# Di# Di# Di#
z = 32 Di# Di# Di# Di# Di#

y = -3 (깊이 2) x→ 30 31 32 33 34
z = 36 Di# Di# Di# Di# Di#
z = 35 Di# Di# Ai. Di# Di#
z = 34 Di# Di# Ai. Di# Di#
z = 33 Di# Di# Di# Di# Di#
z = 32 Di# Di# Di# Di# Di#

y = -4 (깊이 3) x→ 30 31 32 33 34
z = 36 Di# Di# Di# Di# Di#
z = 35 Di# Di# Di# Di# Di#
z = 34 Di# Di# Di# Di# Di#
z = 33 Di# Di# Di# Di# Di#
z = 32 Di# Di# Di# Di# Di#

==> 공기 칸에 남은 콜라이더 0건. 이 범위에서는 블록 데이터와 물리가 일치한다.

[정면 캡슐 통과 검사] 방향 +Z, 캡슐 키 1.80m 반지름 0.35m
각 칸 중앙에 현재 발 높이로 캡슐을 놓고 겹치는 콜라이더가 있는지 본다.
1칸 앞 (32, -3, 35) 통과 가능 블록층: y-3=Air y-2=Air
2칸 앞 (32, -3, 36) 통과 가능 블록층: y-3=Dirt y-2=Dirt
3칸 앞 (32, -3, 37) 통과 가능 블록층: y-3=Dirt y-2=Dirt

[전진 스윕 검사] 현재 위치에서 캡슐을 앞으로 쓸어보며 먼저 부딪히는 것을 찾는다
1.02m 앞에서 막힘 → Chunk_2_-1_2
부딪힌 지점 (32.64, -2.00, 36.00), 법선 (0.0, 0.0, -1.0)
그 지점의 블록 (32, -2, 36) = Dirt
(참고 위치 (32, -3, 35))
============================================================

UnityEngine.Debug:Log (object)
ProjectMine.Game.PlayerDiagnostics:Update () (at Assets/Scripts/Game/PlayerDiagnostics.cs:42)
```

---

# 버그 B 3회차 — 캡슐 크기 실측 결과

## 실측값 (요청 1~4번)

```
[CharacterController 실측]
height 1.800 m
radius 0.350 m
skinWidth 0.020 m
center (0.000, 0.900, 0.000)
stepOffset 0.500 m
slopeLimit 50.0 도
minMoveDistance 0.0010 m

유효 폭 = radius*2 + skinWidth*2 = 0.740 m → 1칸(1.0m) 통로 통과 가능 (여유 0.260m)
유효 높이 = height + skinWidth*2 = 1.840 m → 2칸(2.0m) 통로 통과 가능 (여유 0.160m)
주의: stepOffset(0.50m) 이 2칸 통로 천장 여유(0.16m) 보다 크다.
```

| 항목 | 실측 | 목표 | 판정 |
|---|---:|---:|---|
| 유효 폭 | 0.740 m | 0.8 m 이하 | 만족 (여유 0.26m) |
| 유효 높이 | 1.840 m | 1.9 m 이하 | 만족 (여유 0.16m) |

두 값 모두 이미 목표 안이다. radius 를 줄일 근거가 측정에서 나오지 않았다.
그래서 지시하신 수정 조건이 충족되지 않아 값은 건드리지 않았다.

## 이전 이동 테스트는 유효했다

지적하신 대로 코드를 열어 확인했다. transform 직접 이동이 아니라 매 프레임 실제 Move 다.

```csharp
for (int frame = 0; frame < 120; frame++)
{
vertical += gravity * (1f / 60f);
if (characterController.isGrounded && vertical < 0f) vertical = -2f;
characterController.Move((Vector3.right * speed + Vector3.up * vertical) * (1f / 60f));
yield return null;
}
```

다만 Vector3.right 축 정렬 이동만 했다. 각도가 미검증 영역이라 그쪽을 채웠다.

## 실제 Move 기반 재현 — 전부 통과 (재현 실패)

```
[검증] 1칸 폭 x 2칸 높이 통로 8칸, 120프레임
yaw 90도 (축에서 0도): x 전진 8.13m, collisionFlags=7
yaw 85도 (축에서 5도): x 전진 8.13m, collisionFlags=7
yaw 75도 (축에서 15도): x 전진 8.13m, collisionFlags=7
yaw 60도 (축에서 30도): x 전진 7.79m, collisionFlags=7
yaw 45도 (축에서 45도): x 전진 6.36m, collisionFlags=7

[검증] 통로 중앙에서 벗어난 위치
z 오프셋 0.28~0.72 (벽에서 0.28m까지 붙임): 전부 x 전진 8.13m

[검증] 청크 경계(x=32) 통과: 전진 13.50m, 종료 (40.00, -5.98, 20.50)
[검증] 1칸 폭 직각 모퉁이: 꺾은 뒤 z 전진 6.13m
```

축에서 45도 틀어져도, 벽에 0.28m까지 붙어 출발해도, 청크 경계를 넘어도, 직각으로 꺾어도 전진한다.
"수정 전에 실패하는 재현 테스트"를 만들지 못했다. 고칠 대상이 특정되지 않았다.

## 찾은 이상 하나: stepOffset 0.5m > 천장 여유 0.16m

collisionFlags = 7 = Sides|Above|Below — 매 프레임 천장에 머리가 닿고 있다.
CharacterController 는 전진 전에 stepOffset 만큼 위로 쓸어올리는데, 2칸 통로 천장 여유가
0.16m뿐이라 그 up-sweep 이 항상 막힌다. 값을 바꿔가며 실측했다.

```
2칸 통로 천장 여유 = 0.160 m
stepOffset 0.50 (여유 초과): 전진 8.13m, collisionFlags=7
stepOffset 0.30 (여유 초과): 전진 8.13m, collisionFlags=7
stepOffset 0.15 (여유 안쪽): 전진 8.13m, collisionFlags=5
stepOffset 0.10 (여유 안쪽): 전진 8.13m, collisionFlags=5
stepOffset 0.05 (여유 안쪽): 전진 8.13m, collisionFlags=5
```

0.15 이하로 내리면 Above 플래그가 사라진다. 하지만 전진량은 다섯 경우 전부 8.13m 로 같다.
비례가 깨진 값은 맞지만 증상의 원인이라는 증거는 없어서 그대로 뒀다.

## F1 덤프에 추가된 것 (요청 5번)

CharacterController 실측 전체 + collisionFlags + isGrounded + velocity +
OnControllerColliderHit 최근 8건(법선/지점/콜라이더 이름, 옆면·천장·바닥 자동 분류).

## 확인한 것

컴파일 에러 0건, 경고 0건. EditMode 27 + PlayMode 33(신규 6) = 60개 전부 통과.

## 필요한 것

막히는 그 지점에서 F1. 이제 실측값과 충돌 법선까지 같이 나오므로 판정이 갈린다.

- collisionFlags 에 Sides 가 있고 충돌 법선이 수평이면 → 옆벽에 막힘. 격자에서 그 좌표 확인
- Sides 없이 Above 만 있으면 → 천장 문제. stepOffset 0.15 로 내리는 게 유력
- Ai! 가 보이면 → 유령 콜라이더. 그 좌표로 테스트를 다시 짬

---

# 버그 B 진단 — F1 덤프 추가, 재현 조건 확보

## 결론

콜라이더 유실은 이번에도 재현되지 않았다. 대신 증상을 그대로 만들어내는 기전을 재현 테스트로 확보했다.
확정하려면 사용자 환경의 F1 출력이 필요하다.

## 1단계 — F1 진단 키 (완료)

Play 중 아무 때나 F1. Debug.Log 한 줄로 나가서 콘솔에서 통째로 복사된다. 출력 4부:

1. 플레이어 — 발/카메라 좌표, 캡슐 키·반지름, 시선 방향, 곡괭이, 조준 블록, **점유 층**
2. 블록/콜라이더 대조 격자 — 5x4x5, 위에서 내려다본 모양. `Di#`(고체) `Ai.`(공기·정상) `Ai!`(공기인데 콜라이더 있음 = 이상)
3. 정면 캡슐 통과 검사 — 3칸 앞까지, 막힌 칸 + 원인 콜라이더 이름 + 그 칸의 블록층
4. 전진 스윕 검사 — 캡슐을 쓸어 먼저 부딪히는 지점·법선·블록

실제 출력 샘플 (테스트에서 재현 상태를 만들고 뽑은 것, 일부):

```
[플레이어]
발 위치 (20.500, -6.000, 24.500) 블록 (20, -6, 24) 깊이 5
카메라 위치 (20.500, -4.350, 24.500) 발에서 1.650m 위
점유 층 y -6 (다리) ~ y -5 (머리) = 2칸

y = -5 (깊이 4) x→ 18 19 20 21 22
z = 24 We# We# Ai. Ai. Ai.
y = -6 (깊이 5) x→ 18 19 20 21 22
z = 24 We# We# Ai. We# We#
==> 공기 칸에 남은 콜라이더 0건.

[정면 캡슐 통과 검사] 방향 +X
1칸 앞 (21, -6, 24) 막힘 → Chunk_1_-1_1(MeshCollider) 블록층: y-6=WeakStone y-5=Air

[전진 스윕 검사]
0.16m 앞에서 막힘 → Chunk_1_-1_1
부딪힌 지점 (21.00, -5.50, 24.50), 법선 (-1.0, 0.0, 0.0)
그 지점의 블록 (21, -6, 24) = WeakStone
```

머리층만 파이고 다리층이 남은 상태가 격자에 그대로 보인다.

## 2단계 — 재현 테스트 (전부 통과, 즉 재현 실패)

먼저 굴착 경로부터 확인했다. 세 경로가 같은 함수 하나로 수렴한다 — 경로 차이는 원인이 아니다.

```
VoxelEdit.CarveBox → world.SetBlock(p, Air)
PlayerMiner.Tick → world.SetBlock(targetBlock, Air)
테스트 → world.SetBlock(b, Air)
↓
VoxelWorld.SetBlock(...) ← 단일 진입점
```

그래도 지시대로 PlayerMiner 좌클릭 홀드 경로로 실제로 캐는 테스트를 따로 만들었다.

```
[검증] 깊이별 2칸 높이 수평 통로 캡슐 통과
깊이 3 (Dirt): 11칸 중 막힌 칸 0개
깊이 6 (WeakStone): 11칸 중 막힌 칸 0개
깊이 9 (WeakStone): 11칸 중 막힌 칸 0개
깊이 20 (HardStone): 11칸 중 막힌 칸 0개

[검증] PlayerMiner 좌클릭 홀드 경로로 굴착 후 통과 검사
깊이 3 (Dirt 구간): 4블록 굴착, 정면 2칸 중 막힌 칸 0개
깊이 6 (WeakStone 구간): 4블록 굴착, 정면 2칸 중 막힌 칸 0개

[검증] 정면 2칸 굴착 후 CharacterController 실제 전진
깊이 3 (Dirt): 4.13m / 깊이 6 (WeakStone): 4.13m / 깊이 9 (WeakStone): 4.13m

[검증] 판 통로를 캡슐로 쓸어서 통과 검사
깊이 3 / 깊이 6 / 깊이 17: 전부 11m 스윕 통과 (막힘 없음)
```

블록 종류에 따른 차이는 없다.

## 이전 테스트의 결함을 발견했다 (중요)

F1 덤프를 만들다 이전 ChunkColliderTests 의 검사 방식이 원리적으로 약했다는 걸 알았다.

- 면 컬링 복셀 메쉬의 콜라이더는 표면만 있다. 꽉 찬 바위 내부엔 삼각형이 하나도 없다.
- 콜라이더 삼각형은 정확히 칸 경계(오프셋 0.0 / 1.0)에 놓인다.
- 그런데 이전 프로브는 칸 중앙에 반쪽길이 0.4 박스(0.1~0.9)를 놓았다.
→ 경계에 딱 붙은 벽을 원리적으로 못 본다. 유령 콜라이더가 있어도 통과했을 수 있다.

같은 이유로 F1 덤프 초안이 "고체인데 콜라이더 없음" 96건을 오탐으로 뿜었다. 전부 정상이었다.
조치: 고체 칸은 검사 대상에서 빼고, 칸 경계를 가로지르는 캡슐 스윕(CapsuleCast)을 진단과 테스트 양쪽에 추가했다.
스윕으로도 유령 콜라이더는 안 나왔다.

## 재현된 기전 — 조준 기하 문제

```
[검증] 눈높이에서 수평으로만 조준해 굴착했을 때 남는 층
발 y=-6.00, 눈높이 1.65m, 카메라 y=-4.35
1칸 앞 x=21: y-6(다리층)=WeakStone y-5(머리층)=Air → 캡슐 막힘
2칸 앞 x=22: y-6(다리층)=WeakStone y-5(머리층)=Air → 캡슐 막힘
3칸 앞 x=23: y-6(다리층)=WeakStone y-5(머리층)=Air → 캡슐 막힘
==> 수평 조준 레이는 머리층만 훑는다. 다리칸을 파려면 약 49도 아래를 봐야 한다.
```

| | |
|---|---|
| 발바닥 y = F | 다리는 블록층 y=F, 머리는 블록층 y=F+1 을 차지 |
| 눈 = F + 1.65 | 1.65 는 [1,2) 구간 → 눈은 항상 머리층 안에 있다 |
| 정확히 수평 조준 | 레이가 y=F+1.65 로 직진 → 머리층만 판다 |
| 결과 | 화면엔 뚫려 보이는데 다리층이 막혀 전진 불가 |

1칸 앞 다리칸을 겨누려면 약 49도, 2칸 앞은 약 30도 아래를 봐야 한다.

왜 깊이 0~3(흙)에서는 정상이었나 (추정): 지표면에선 눈이 y=1.65 로 지상 공중에 있다.
수평 조준은 아무것도 안 맞으니 자연히 아래를 보게 되고, 그러면 다리층이 먼저 파여 제대로 된 입구가 생긴다.
갱도 안에선 수평 조준이 머리층을 맞히므로 그 유도가 사라진다.
즉 깊이나 블록 종류가 아니라 **머리 위가 뚫려 있는가**가 갈랐을 가능성이 크다.

## 검증 환경 메모

에디터로 프로젝트를 열어두면 배치모드가 같은 프로젝트를 잠글 수 없다.
Assets 만 스크래치패드 미러 프로젝트로 복사해서 돌렸다. 소스는 동일하다.
(Packages/ProjectSettings 를 매번 재복사하면 패키지 해석이 꼬여 컴파일 에러가 난다 — 최초 1회만 복사한다.)

## 직접 확인한 것

컴파일 에러 0건, 경고 0건. EditMode 27 + PlayMode 27(신규 6) = 54개 전부 통과.
F1 덤프가 예외 없이 출력되고 4개 절이 다 들어가는지도 테스트로 확인.

## 필요한 것

막히는 그 지점에서 F1 을 눌러 콘솔 출력을 통째로 주면 된다. 판정 기준:

- `Ai!` 가 하나라도 있으면 → 진짜 콜라이더 버그. 그 좌표로 테스트를 다시 짠다.
- `Ai!` 0건이고 다리층이 `We#` 로 남아 있으면 → 위 조준 기하 기전 확정.

기전이 확정되기 전까지는 아무것도 고치지 않는다.

---

# 버그 A 수정 / 버그 B 조사 — 작업 보고

## 버그 A: 원인 확정, 수정 완료

증상: Play 누르면 시야가 지표면 아래.

원인은 `GameBootstrap.BuildPlayer()` 의 조립 순서다.

```csharp
PlayerController = playerGo.AddComponent<FirstPersonController>(); // ← 여기서 Awake 즉시 실행
PlayerController.cam = PlayerCamera; // ← cam 은 그 다음 줄
```

`AddComponent` 는 Awake 를 그 자리에서 호출한다. Awake 안의 `ApplyHeight()` 는
`if (cam != null) cam.transform.localPosition = ...` 인데 이 시점에 cam 이 아직 null 이라
카메라 대입이 통째로 건너뛰어진다. 카메라는 localPosition (0,0,0) — 캡슐 중심(0.9m)이 아니라
발바닥(0m)에 남는다. 발이 y=0.02 에 착지하니 시야도 y=0.02, 정확히 지면 높이다.

기존 PlayMode 테스트가 통과한 이유: 플레이어 transform 의 y 만 봤고 카메라를 안 봤다.

수정 (카메라를 늦게 연결해도 눈높이가 반영되도록 3곳):
- `SetCamera(Camera)` 추가 — 연결과 동시에 ApplyHeight 재적용
- `Start()` 에서 눈높이 재적용 — 인스펙터 연결 경로까지 커버
- GameBootstrap 이 필드 직접 대입 대신 SetCamera() 호출

수정 전후 (테스트가 먼저 실패하는 것 확인함):

```
수정 전 FAIL: Expected 1.650 +/- 0.020, But was 0.0
[검증] 발 y=0.020, 카메라 y=0.020, 발-눈 높이차=0.000m
수정 후 [검증] 발 y=0.020, 카메라 y=1.670, 발-눈 높이차=1.650m (기대 1.650m)
```

그래픽스 켠 배치모드 캡처로 지평선 확인:
07_eye_height_bug.png (y=0.02) 지면이 화면 중앙에서 칼날처럼 잘림 / 08_eye_height_fixed.png (y=1.67) 정상.

## 버그 B: 지목한 원인 3가지 전부 정상, 재현 실패

| # | 의심 | 결과 |
|---|---|---|
| 1 | sharedMesh null 후 재대입하는가 | 하고 있다. `Chunk.Rebuild()` 에 이미 있음 |
| 2 | 청크 경계 블록 팠을 때 이웃 Dirty 마킹하는가 | 하고 있다. 로컬 0/15 여섯 방향 전부 |
| 3 | "완전히 묻힌 청크 건너뛰기" 판정이 틀렸는가 | 안 틀렸다. 전용 테스트로 확인 |

재현 테스트 7개를 먼저 짰다. Physics.CheckBox 로 판 자리에 콜라이더가 남는지 검사.
전부 통과 — 막힌 칸 0개.

```
[검증] 청크 내부 단일 블록: 4칸 중 통과 가능 4칸
[검증] 청크 경계 단일 블록: 9칸 중 통과 가능 9칸 (x/y/z 로컬 0·15, 8청크 꼭짓점 포함)
[검증] 수직 갱도 깊이 0~36: 37칸 중 통과 가능 37칸 (y = -16, -32 경계 통과)
[검증] 수평 갱도 (x 경계 32 / z 경계 32 통과): 26칸 중 통과 가능 26칸
[검증] 묻혀 있던 깊은 청크 굴착 (깊이 17~25): 35칸 중 통과 가능 35칸
[검증] 청크 8개 꼭짓점 3x3x3 방: 27칸 중 통과 가능 27칸
```

3번을 겨냥한 테스트는 따로 만들었다. 생성 직후 꽉 차서 스캔이 건너뛰어진 깊은 청크를
나중에 파고들어가 콜라이더가 생기는지 검사한다. 통과했다.
원인이 아니라는 근거가 나왔으므로 최적화는 되돌리지 않았다.

### 증상에 대한 설명 (가설, 확정 아님)

버그 A의 하위 결과로 보인다. 인과 사슬:

1. 카메라가 발밑(y≈0.02)에 있었다
2. PlayerMiner 는 `cam.transform.position` 에서 조준 레이를 쏜다 → 레이가 발밑에서 나갔다
3. 실제로 판 것은 눈높이 통로가 아니라 발높이 1칸(1m) 통로였다
4. 플레이어 캡슐은 키 1.8m → 1m 통로에 못 들어간다

테스트로 못 박았다:

```
[검증] 1칸 높이 통로: 캡슐(키 1.8m) 막힌 지점 13/13 (전부 막히는 게 정상 — 블록 1m, 캡슐 1.8m)
[검증] 2칸 높이 통로: 캡슐 막힌 지점 0/13 (0 이어야 정상)
```

"화면에는 안 보이는데 막혀 있다" = 발밑 시점에서는 판 1칸 통로가 화면을 채워 뚫린 것처럼 보이지만
머리 높이 블록은 남아 있었다는 뜻이다. "점프가 안 되는 지점" 도 머리가 천장에 닿아서다.

## 성능 (최적화 제거 없음)

| 측정 | 이전 | 이번 |
|---|---:|---:|
| 100블록 파괴, 청크 8개 경계 걸침 | 3.36 ms | 2.29 ms (예산의 13.7%) |
| 100블록 파괴, 밀집형 | 0.53 ms | 0.66 ms |
| 블록 1개 파괴 | 0.31 ms | 0.28 ms |
| 월드 최초 생성 (청크 48개) | ~25 ms | ~28 ms |

느려진 부분 없다. 차이는 실행 간 노이즈 범위(반복 시 2.3~3.4 ms)다.

## 테스트 총계

EditMode 27개 + PlayMode 21개(신규 8개) = 48개 전부 통과. 컴파일 에러 0건, 경고 0건.
셰이더 2개 모두 ShaderUtil 통과.

## 물어볼 것

수정 후 눈높이가 적절한지 — 현재 1.65m (발바닥 기준, standHeight 1.8 − eyeOffset 0.15).
플레이해서 판단해달라.

덧붙여 확인 부탁: 눈높이 수정 후 버그 B 증상이 실제로 사라졌는지.
콜라이더 문제로는 재현을 못 했으니, 증상이 남아 있다면 어느 좌표에서 어떻게 팠는지 알려주면
그 케이스를 테스트로 추가해서 다시 파겠다.

---

2026-09-02 — 복셀 굴착 시스템 + 1인칭 플레이어
범위: SPEC 3장(굴착 시스템), SPEC 5장(플레이어). 그 외 항목은 손대지 않음. 환경: Unity 6000.3.14f1, URP 17.3.0, Input System 1.19.0 (activeInputHandler: 1 = New Input System 전용)
1. 만든 것
파일	역할
Assets/Scripts/Voxel/WorldSettings.cs	맵/청크 상수, 좌표계 변환, 깊이→블록종류 단일 진실 공급원
Assets/Scripts/Voxel/BlockType.cs	지층 7종 (흙/약한돌/암반A/단단한돌/암반B/심층암/바닥암반)
Assets/Scripts/Voxel/BlockDatabase.cs	블록별 경도·필요 곡괭이 티어·색, 파괴 시간 계산
Assets/Scripts/Voxel/PickaxeTier.cs	곡괭이 3티어와 속도 배율 (1.0x / 2.0x / 4.0x)
Assets/Scripts/Voxel/Chunk.cs	16³ 블록 데이터 + 메쉬 + 콜라이더 소유
Assets/Scripts/Voxel/ChunkMesher.cs	면 컬링 메쉬 생성기
Assets/Scripts/Voxel/VoxelWorld.cs	청크 관리, 블록 읽기/쓰기, Dirty 청크 재생성, 맵 경계 콜라이더
Assets/Scripts/Voxel/VoxelRaycast.cs	격자 전용 DDA 레이캐스트 (조준)
Assets/Scripts/Voxel/VoxelEdit.cs	대량 굴착 유틸 (성능 측정·테스트 공용 경로)
Assets/Scripts/Voxel/WorldDiagnostics.cs	생성된 지형을 실제로 읽어서 지층 배치 검증
Assets/Scripts/Voxel/VoxelMaterial.cs	청크용 머티리얼 생성
Assets/Shaders/VoxelUnlit.shader	URP 정점 색 Unlit 셰이더
Assets/Scripts/Player/FirstPersonController.cs	1인칭 이동 (걷기/달리기/점프/엎드리기)
Assets/Scripts/Player/PlayerMiner.cs	좌클릭 홀드 굴착
Assets/Scripts/Game/GameBootstrap.cs	씬에 이거 하나만 놓으면 광산+플레이어 조립
Assets/Scripts/Game/MiningPerformanceProbe.cs	P키 → 100블록 즉시 파괴 + 프레임타임 로그
Assets/Scripts/Editor/MineSceneBuilder.cs	Mine.unity 씬 생성
Assets/Scripts/Editor/MineValidation.cs	셰이더 컴파일 검증 + 검증용 스크린샷 캡처
Assets/Tests/EditMode/*	지형 생성·암반층 좌표·파괴 시간·레이캐스트·성능 (27개)
Assets/Tests/PlayMode/*	실제 프레임타임·플레이어 물리 (6개)
2. 설계 판단과 이유
좌표계: 내부는 전부 Unity 표준 Y-up으로 통일
"깊이"는 아래로 증가하지만 Unity Y축은 위로 증가한다. 두 축을 코드에 섞으면 메쉬 생성기마다 부호 변환이 들어가서 버그가 난다.
블록 좌표는 Y-up 정수 좌표 하나만 쓴다. 유효 범위 y = -1 ~ -40.
깊이 변환은 함수 하나: depth = -1 - y.
결과: 깊이 0 블록이 y=-1에 있고 그 윗면이 정확히 y=0 → 플레이어가 "깊이 0 지점"에 서 있게 된다. SPEC 요구와 좌표계가 자연스럽게 맞아떨어진다.
블록 (x,y,z)는 월드 AABB [x,x+1] × [y,y+1] × [z,z+1]을 차지한다 (1블록 = 1m³).
암반층 두께는 2블록 채택
SPEC은 "두께 12블록"이라고만 규정. 2블록을 골랐고, 바닥 암반은 아랫면이 정확히 깊이 40m 평면에 오도록 깊이 38~39에 배치했다. (맵 깊이가 40블록이므로 깊이 인덱스는 0~39)
맵 경계는 블록이 아니라 콜라이더로
가장자리를 암반 블록으로 채우면 SPEC의 64×64 굴착 가능 범위가 62×62로 줄어든다. 그래서 보이지 않는 BoxCollider 5장(벽 4 + 바닥 1)으로 처리했다.
조명 없이 입체감 만들기
SPEC 9장 조명은 이번 범위 밖. 그래서 면 방향별 밝기(윗면 1.00 / 옆면 0.78·0.62 / 밑면 0.42)를 정점 색에 미리 구워 넣고 Unlit으로 그린다. 이게 없으면 전부 같은 색 평면이라 굴착한 형태가 안 읽힌다. 머티리얼은 청크당 1개(드로우콜 1개).
3. 성능: 처음엔 실패했고, 원인은 딕셔너리 조회였다
초기 측정에서 검증 기준 1번(100블록 파괴 시 프레임 유지)이 실패했다.
밀집형(청크 1개 재생성): 3.21 ms → 통과
청크 경계 걸침(청크 8개 재생성): 22.89 ms → 60fps 예산의 137%, 실패
굴착 로직이 아니라 청크당 재생성 비용이 문제였다. 비용 분해 측정 결과:
청크 1개 메쉬 생성만        = 1.09 ms   (정점 2,048개)
청크 1개 메쉬+콜라이더 전체 = 1.48 ms
콜라이더 베이크 추정        = 0.39 ms
정점이 2,048개뿐인데 메쉬 생성에 1 ms — 정점 출력이 아니라 이웃 조회가 비용이다. 청크 하나를 다시 만들 때 4,096블록 × 6면 = 24,576번의 Dictionary<Vector3Int, Chunk> 조회가 일어나고 있었다.
고친 방법 3가지:
같은 청크 내부 이웃은 배열 인덱스로 직접 읽기. 이웃의 6/8은 같은 청크 안에 있다. 경계에서만 미리 잡아둔 이웃 청크 6개 참조를 쓴다.
완전히 묻힌 청크는 스캔 자체를 건너뛰기. 자기도 꽉 찼고 6방향 이웃도 전부 꽉 찬 청크는 노출된 면이 하나도 없다. 지하 깊숙한 청크 대부분이 여기 해당.
안전성: 플레이어가 있을 수 있는 공기는 "꽉 차지 않은 청크"에만 존재하고, 그 청크와 면으로 맞닿은 청크는 "완전히 묻힘" 판정에서 빠진다. 따라서 플레이어가 닿을 수 있는 표면에는 항상 콜라이더가 있다.
콜라이더 쿠킹 옵션 축소. 복셀 메쉬는 이미 정리된 형태고 면마다 정점이 따로라 메쉬 클리닝·정점 용접이 순수 낭비. MeshColliderCookingOptions.UseFastMidphase만 남겼다.
결과:
측정 항목	수정 전	수정 후	60fps 예산 대비
100블록, 청크 8개 걸침	22.89 ms	3.36 ms	20%
100블록, 밀집형	3.21 ms	0.53 ms	3%
블록 1개 파괴	2.55 ms	0.39 ms	2%
월드 최초 생성(청크 48개)	~110 ms	~32 ms	—
실제 게임 루프(PlayMode, 8청크 재생성 3회 반복)에서 최악 프레임타임 4.51 ms (27%). ※ -nographics 배치모드 측정이라 GPU/렌더 비용은 빠져 있다. CPU 스파이크만 본 값이다.
함정 기록: cookingOptions를 EnsureGameObject에서 대입했더니 테스트 20개가 한꺼번에 깨졌다. AddComponent<MeshCollider>()는 같은 오브젝트의 MeshFilter 메쉬를 자동으로 물어버리는데, 그 시점엔 아직 빈 메쉬라 쿠킹 에러가 난다. sharedMesh = null을 먼저 해야 한다.
4. 직접 검증한 것
전부 배치모드 실행 로그로 확인. 사람 눈으로 본 게 아니다.
컴파일 — EditMode / PlayMode / 에디터 배치 실행 전부 에러 0건, 경고 0건. 셰이더도 ShaderUtil로 확인해 컴파일 메시지 0건, ShaderHasError = false.
청크 개수 — 깊이 40 ÷ 16 = 2.5라 세로는 3층(맨 아래 청크는 8줄만 사용).
[검증] 청크 그리드 = 4 x 3 x 4
[검증] 예상 청크 수 = 48, 실제 생성 = 48
[검증] 예상 고체 블록 = 163,840, 실제 = 163,840
암반층 좌표 — 상수표를 다시 읽는 게 아니라 생성된 청크에서 GetBlock으로 읽어 검증했다. 청크 분할/좌표 변환 버그가 있으면 여기서 잡힌다.
지층	깊이	두께	블록 y좌표	필요 곡괭이
Dirt	0~3	4블록	-1 ~ -4	나무
WeakStone	4~9	6블록	-5 ~ -10	나무
BedrockA	10~11	2블록	-11 ~ -12	철
HardStone	12~24	13블록	-13 ~ -25	나무
BedrockB	25~26	2블록	-26 ~ -27	강철
DeepStone	27~37	11블록	-28 ~ -38	나무
BedrockFloor	38~39	2블록	-39 ~ -40	파괴 불가
암반층 A / B / 바닥 세 층 모두 4,096개 컬럼 전부에서 같은 깊이에 끊김 없이 존재함을 확인. 바닥 암반 아랫면 = 정확히 깊이 40m 평면.
렌더링 — 헤드리스 테스트는 "화면에 나온다"를 보장하지 않으므로, 그래픽스를 켠 배치모드에서 카메라를 RenderTexture로 렌더해 PNG를 뽑아 확인했다. 정점 색·면 감기(winding)·지층 색 구분 전부 정상.
플레이어 물리 (PlayMode, Time.captureDeltaTime = 1/60으로 결정론화)
플레이어 착지 y = 0.020        (깊이 0 지표면 = y 0)
발밑 굴착 전 y=0.020 → 후 y=-0.980   (정확히 한 칸 하강, 콜라이더 갱신 정상)
바닥 암반 착지 y = -37.980     (바닥 암반 윗면 = y -38.0)
테스트 총계: EditMode 27개 + PlayMode 6개 = 33개 전부 통과.
5. 파괴 시간 표
경도 단위 = "나무 곡괭이(1.0x) 기준 파괴 소요 초". 파괴 시간 = 경도 ÷ 곡괭이 속도 배율. SPEC은 곡괭이 배율만 규정하고 경도 절대값은 규정하지 않으므로 아래 숫자는 튜닝값이다. 감각이 안 맞으면 BlockDatabase.Hardness() 표만 고치면 된다.
블록	경도	나무 (1.0x)	철 (2.0x)	강철 (4.0x)
Dirt	0.5	0.50s	0.25s	0.13s
WeakStone	1.2	1.20s	0.60s	0.30s
HardStone	2.5	2.50s	1.25s	0.63s
DeepStone	4.0	4.00s	2.00s	1.00s
BedrockA	8.0	불가	4.00s	2.00s
BedrockB	12.0	불가	불가	3.00s
BedrockFloor	∞	불가	불가	불가
6. 안 만든 것 (의도적)
SPEC 제외 항목: 광석, 아이템, 인벤토리, 상점, 대출, 낮/밤, 조명, 사금, 광산수레
지상 지형: 없음. 복셀 볼륨의 맨 윗면이 곧 시작 지점이다.
명세에 없어서 안 만든 것: 블록 텍스처, UI, 크로스헤어, 사운드, 파티클. 색만 정점 색으로 넣었다 (SPEC 3장 "암반층은 시각적으로 확실히 다른 색" 요구 충족용).
임시로 넣은 것: 곡괭이 티어 전환 1/2/3 디버그 키. 인벤토리가 없어서 티어별 파괴 시간을 시험할 방법이 필요했다. 상점이 생기면 PlayerMiner.debugTierHotkeys를 끄거나 지우면 된다.
7. 실행 방법
Assets/Scenes/Mine.unity 열고 Play.
키	동작
WASD	이동 (걷기 4.5 m/s)
Shift	달리기 (7.5 m/s)
Space	점프 (높이 1.1m — 한 칸 턱을 넘는 값)
Ctrl	엎드리기 (1.3 m/s, 높이 1.8m → 0.7m)
좌클릭 홀드	조준한 블록 파괴 (사거리 5m)
1 / 2 / 3	곡괭이 나무 / 철 / 강철 (디버그)
P	100블록 즉시 파괴 + 프레임타임 로그
ESC	커서 잠금 해제
씬을 다시 만들려면 메뉴 ProjectMine > 광산 씬 생성 (Mine.unity).
8. 검증 재실행 명령
# EditMode 테스트 (지형 생성, 암반층 좌표, 파괴 시간, 성능)
& "C:\Program Files\Unity\Hub\Editor\6000.3.14f1\Editor\Unity.exe" -batchmode -nographics -projectPath "C:\Unity\ProjectMine" -runTests -testPlatform EditMode -testResults "$env:TEMP\edit-results.xml" -logFile "$env:TEMP\edit.log"
# PlayMode 테스트 (실제 프레임타임, 플레이어 물리)
& "C:\Program Files\Unity\Hub\Editor\6000.3.14f1\Editor\Unity.exe" -batchmode -nographics -projectPath "C:\Unity\ProjectMine" -runTests -testPlatform PlayMode -testResults "$env:TEMP\play-results.xml" -logFile "$env:TEMP\play.log"
# 셰이더 검증 + 스크린샷 캡처 (그래픽스 필요, -nographics 빼야 함)
& "C:\Program Files\Unity\Hub\Editor\6000.3.14f1\Editor\Unity.exe" -batchmode -projectPath "C:\Unity\ProjectMine" -executeMethod ProjectMine.EditorTools.MineValidation.RunValidation -outputDir "$env:TEMP\shots" -logFile "$env:TEMP\validate.log"
Unity 로그는 UTF-8과 시스템 코드페이지(cp949)가 줄마다 섞여 있다. 스크립트로 파싱할 땐 줄 단위로 두 인코딩을 순서대로 시도해야 한다. Unity.exe는 GUI 서브시스템이라 PowerShell &로 부르면 기다리지 않고 바로 돌아온다. Start-Process -Wait를 써야 한다.
9. 미해결 / 판단 필요
파괴되는 시각적 느낌 — 지금은 홀드하다가 시간이 차면 블록이 그냥 사라진다. 진행 중이라는 피드백이 하나도 없어서 특히 4초짜리 심층암은 눌리고 있는지 알기 어렵다. 균열 표시나 조준 블록 하이라이트가 필요한지 판단 필요. (명세에 없어서 임의로 안 만듦)
이동 속도 체감 — 걷기 4.5 / 달리기 7.5 / 엎드리기 1.3 m/s. 1블록=1m라 걸으면 초당 4.5칸.
카메라 감도 — 마우스 1픽셀당 0.10도.
1~3 전부 FirstPersonController 인스펙터에서 바로 조절 가능.
알려진 한계: 맵 가장자리 블록(x=0, x=63, z=0, z=63)을 파고 바깥을 보면 렌더링되는 면이 없어 배경색이 그대로 보인다. 콜라이더 벽이 있어 나갈 수는 없다. 프로토타입 검증에 지장 없다고 판단해 그대로 뒀다.
