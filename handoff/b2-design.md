# B-2 설계 확정본 (구현자 공통 — 이 문서가 6개 조사 지도의 열린 질문에 대한 답이다)

- 요청 전문: `scratchpad\b2-request.md` / B-1 구현 요약: `scratchpad\b1-design.md` / 조사 지도: `scratchpad\b2-map-{conveyor-machine,rail,extractor-vein,interactor-ui,save,tests}.md` (줄 번호·분기 근거 — 코드가 진실이다, 의심스러우면 파일을 읽어라).
- 이미 커밋된 기반(additive, 호환 층은 아직 살아 있다): `Voxel/PlacementGround.cs`(지지 판정), `Voxel/IProtectionSource.cs`, `Tests/EditMode/SupportRuleTests.cs`.
- 브랜치 `terrain-density` 계속. master 는 절대 건드리지 마라(병합은 사용자가 따로). 새 에셋·새 텍스처·차량·가격/밸런스 재조정 금지.

## 0b. S1 결과 (이미 terrain-density 에 병합됨 — S2 슬라이스가 쓰는 API 와 지켜야 할 계약)

상세 보고: `scratchpad\s1-results.txt`(test-infra·aim-cell·save-vein) + terrain-ops 보고(이 문서 아래 요약). 코드가 진실이다.
- **terrain-ops**: `Voxel/TerrainFlattener.cs`(`TerrainFlattener.Plan(world, cell, in FlattenContext, reuse)`/`Apply`/`TryFlatten`, `FlattenPlan`{Cell, Refusal, Reason, Changes, RemovedVolume, FilledVolume, PredictedOreItems …}, `FlattenContext.Of(miner, controller)`(티어·곡괭이 유무·Inventory·OreCollector·IProtectionSource·플레이어 캡슐), `FlattenRefusal` 9종, `SecondsPerWork`(=0 즉시)·`FlattenDwell`(켜는 스위치만)), `Voxel/OreCollector.cs`(`PlayerMiner.Ore` 공유 인스턴스), `TerrainCarver.Carve(…, IProtectionSource protection=null)`·`CarveResult.ProtectedSamples`, `PlayerMiner.Protection`/`TargetProtected`/`MiningBlocker.Protected`("설치물이 있어 깎을 수 없다 — 철거 모드로 먼저 걷는다")·`CarveIndicator` 빨강. 보호는 NoPickaxe·티어·인벤 가득보다 **먼저** 본다(실제로 못 깎는 자리라 "곡괭이 필요" 가 거짓 안내). 평탄화 계획은 **c-1, c, c+1** 세 칸의 보호를 묻고, 입구 경사로(`IsSurfaceRampZone`)를 c-1..c+1 에 적용해 거부한다. 평탄화 칸 하나 최악(청크 경계 8청크) 재메쉬 3.3ms → **Q 홀드는 프레임당 칸 수 상한이 필요**. 서 있는 자리 검사는 `FlattenContext.Player` 를 채워야 켜진다. **GameBootstrap 에서 `Miner.Protection = Yard` 배선은 아직 안 됐다 — S2-1(conveyor-machine)이 한다.** `MachineYard.IsCellProtected(cell)` 계약: cell 에 설치물이 있거나 cell+up 에 설치물이 있어 cell 이 그 지지 칸이면 true; 경사 레일은 출구 E 칸과 각각의 아래 지지 칸까지(rails 슬라이스).
- **save-vein**: 세이브 v15(`materialDelta`, `veinOverrides[]`), `VoxelWorld.PristineMaterial`·`VeinOverrides`·`RebuildVeinOverrides(saved)`, `PlaceVein` 재질 전용(밀도 델타 0), 시드 다른 파일 사전 대조. **계약:** 평탄화는 비울 때 재질을 쓰지 않고(밀도만), 채울 때는 재질을 쓰며(그 표본 층 깊이 모암), **광맥 재질 표본을 덮어쓰지 않는다.** 복원 직후 스윕은 저장된 설치물을 회수하지 않는다(시험함). `Restore*` 는 `CanPlace` 를 안 거친다(스윕이 유일한 판정) — `IsCellProtected` 는 진실 원천에서 즉석 계산해야 Restore 경로에서 안 빠진다. PauseMenuController 의 저장 상태 문구는 아직 밀도 표본 수만 보여 준다(`SaveReport.ChangedMaterialSamples`/`LoadReport.RestoredMaterialSamples` 준비됨 — cleanup).
- **test-infra**: `Tests/Support/`(`CellStage`, `VeinStage`, `SampleStage`, `SaveVersion.Expected`=현재 버전) — **S2 슬라이스는 자기 도메인 테스트의 `SetBlock/GetBlock/CountSolid` 를 이걸로 치환한다.** 주의: ① `CellStage.ClearCell/FillCell` 은 옛 `SetBlock` 과 달리 항상 8표본을 쓴다(부분 밀도 칸 — 입구 트렌치 경계 — 에서 결과가 다름, R10) ② 지표층(y=-1 칸)에 `FillCell` 금지(+8cm 솟음) → `SurfaceFill`/`Room`/`FlatFloor`/`StairUp` ③ `CellStageLegacyEquivalenceTests.cs` 는 호환 층이 있는 동안만 의미 있는 일회용 증명 — cleanup 이 파일째 삭제 ④ `MovementRig`(TerrainMovementTests.cs 안)는 자체 복사본(cleanup 몫) ⑤ AimRig 의 `Clear/AimAtWall` 은 CellStage 위임.
- **aim-cell**: 위 §5 정정. TryGetAimCell 844줄 `miner.PlacementCell` → `AimCell.FromHit(miner.TargetPoint, miner.TargetNormalF)` 로 바꾸면 된다(지상 평면·입구 경사로 후보 경쟁은 그대로). 광맥 원점은 `miner.TargetBlock`(= floor(p − axis·0.25), 맞은 점 안쪽 고체 칸)으로 찾고 있다 — **extractor-vein 슬라이스가 "조준점에서 가장 가까운 고체 표본의 1m 칸" 으로 옮긴 뒤에야 cleanup 이 `TargetBlock` 을 지울 수 있다.** `TryGetAim(out AimInfo{Cell, Source(지형/지상 평면/경사로), Point, Normal})` 제안 — flatten-tool-ux 가 지상·경사로 거부에 쓴다.

## 1. 모델 — 1m 칸과 표본 층

설치물 칸 = 1m 정수 칸 `Vector3Int c` = [c.x,c.x+1]×[c.y,c.y+1]×[c.z,c.z+1]. 칸 하나가 표본 열 2×2(i0..i0+1, k0..k0+1)를 품고, 열마다 위에서 아래로
`L1(y+0.75) L0(y+0.25) | 칸 바닥 평면 y | B0(y-0.25) B1(y-0.75)`. 표본 인덱스 j0 = (c.y - MinY)*2 가 L0 이다 (`PlacementGround.Base`). 맵 밖(위 y≥0 공기·옆 아래 고체)은 `DensityField.DensityAt/MaterialAt` 가 규칙대로 돌려준다.

## 2. 지지 판정 한 곳 — `PlacementGround` (구현됨)

- `Evaluate(field, cell, out worstDev)` → `Ok | Buried(칸 안 고체) | NoFloor(지지 칸 B0/B1 중 비었음) | Uneven(등치면 높이가 칸 바닥에서 FlatTolerance=0.03m 초과) | OutOfMine`. 사유 우선순위 Buried → NoFloor → Uneven. 문구 상수는 `PlacementGround.*Reason`(B-1 문구 그대로 + `UnevenReason`).
- 열마다 등치면 높이는 (B0,L0) 두 표본 사이 선형 보간. (B0,L0) = (0.75,0.25)·(1.0,0.0)·(0.8,0.2)… **합이 1이면 정확히 평면**(평탄화 도구·이진 스테이징·자연 윗면이 다 이 모양).
- `SweepOk(field,cell)` = 지지 스윕용 **느슨한** 판정(B0 열 4개 고체 ∧ 칸 안 고체가 절반 미만). 설치 판정은 엄격(평평), 스윕은 느슨.
- 광산 발자국(x,z ∈ [0,64)) 밖 칸에는 부르지 마라(지상 프리미티브·웅덩이·상점·경사로는 `SurfaceWorld`/기존 예외가 맡는다). `OutOfMine` 이면 호출자 책임.
- **모든 설치물이 이 함수 하나를 쓴다.** 호출 지점마다 복사하지 마라. 호환 층 `VoxelWorld.GetBlock/IsSolid` 로 "칸이 비었나/아래가 단단한가" 를 묻던 곳(ConveyorNetwork.IsCellFree/HasSupport, MachineYard 추출기 판정, RailNetwork 등)은 전부 이쪽으로 옮긴다.

### 설치물 12종에 적용하는 규칙 (조사 지도의 열린 질문 확정)
1. **컨베이어/저장고/판매기/용광로/주조기/조합기/언로더/레버/하역장·적재장** — 기존 검사 사슬(경계 → 구조물 → 중복 → 칸 비었나 → 점유 → 지지) 순서 그대로, "칸 비었나 + 지지" 두 단계를 `PlacementGround` 로 대체. **지지 예외 보존:** ① 바로 아래가 컨베이어면 지지(수직 스택, 판매기를 리프트 위에) — 이때는 지형 지지를 안 보고 `IsClear` 만 ② 지상 평지(`SurfaceWorld.IsGroundCell`)·웅덩이·상점 건물은 기존 분기 그대로 ③ 판매기는 `VendorGroundOnlyReason`(y≥0 지상 전용) 그대로 → "광산 안" 은 광산 윗면(y=0) 발자국까지 ④ 점유 검사가 지형 검사보다 **먼저**(UnloaderTests 문구 단언).
2. **머리 위 여유:** 설치 판정은 그 칸만 본다(1칸). 평탄화가 위 칸까지 비운다(§4). 몸통이 1m 를 넘는 것(고정형 1.05/대형 1.35)은 SPEC 11장대로 허용(검사 안 함).
3. **평 레일** = `Evaluate==Ok` (+ 기존 레일 규칙). **경사 레일(45°)** at c, 방향 d, 출구 E = c+d+up:
   `Ok(c) ∧ IsClear(c+up) ∧ Evaluate(E)==Ok(바닥 평면 y+1, 칸 비었음; E 에 이미 레일이 있으면 IsClear 로 갈음) ∧ E 무점유`. 디딤 블록 = E 의 지지 칸 = (c+d) 의 고체 — 따로 안 본다(E 의 B0/B1 이 곧 디딤). 평탄화한 계단 두 칸(바닥 y, y+1)이 곧 경사 레일 한 개의 정의다.
4. **입구 경사로 표면 추종 레일**은 박스(프리미티브 `EntranceRamp`)가 받친다 — 지형 판정·스윕·굴착 보호에서 면제(기존 `RailNetwork.SurfaceRamp*` 그대로). 평탄화는 경사로 컬럼(`IsSurfaceRampZone`: x 2~10, z 30~32 근처)을 거부.
5. **지지 소실 스윕**(0.25초, 컨베이어·레일만 — 기존 범위 유지): **기존 지지 예외가 먼저 오고(① 바로 아래가 컨베이어 ② `SurfaceWorld.IsGroundCell`/지상 평지 ③ 입구 경사로 표면 추종 레일), `SweepOk` 는 그 앞 분기를 통과 못 한 칸의 "지형 지지" 분기만 대체한다.** `SweepOk` 는 지형 B0 가 고체여야 하므로 통째로 바꾸면 수직 리프트·지상 칸이 첫 스윕에 전부 회수된다. 회수/인벤 가득 시 제자리 보류/총량 보존 규칙은 그대로. 다른 설치물로 넓히지 않는다(굴착 보호가 막는다). **필수 테스트:** 수직 컨베이어 스택(리프트)과 평탄화한 바닥 위 벨트가 스윕 10번을 견딘다; 바닥을 직접 편집으로 없애면 회수된다; 인벤 가득이면 제자리 보류.
6. **추출기**: 자리 칸 = `Extractor.CellOf(origin)` = origin+(1,3,1)(그대로). 판정 = 점유 검사(먼저) → "쌓인 광맥/다른 광맥이 막음" 기존 문구 → `PlacementGround.Evaluate(cell)`(지지 칸 = 광맥 3×3×3 의 윗 칸). **모델 API `CanInstallExtractor(origin,type,…)` 는 인자를 신뢰**(월드 광맥 재질을 검증하지 않는다 — 가짜 광맥 통합 테스트 15곳 유지). 광맥 식별은 입력 층(조준)이 필드에서 한다: 조준점 가장 가까운 고체 표본의 재질이 광맥 → 그 표본의 1m 칸으로 `world.TryGetVeinOriginAt`. 광맥 하나당 1대(원점 키) 그대로. 광맥 조준 안내는 **"[Q] 추출기" 복원**(SPEC 11장, `MiningBlockerText`) + 테스트 3곳(DemolitionModeTests·BlockerNoticeTests·TerrainMiningTests) 같이 복원.
7. **수레·주행**은 코드 변경 없음(레일 폴리라인 + 지형 MeshCollider). 평탄 허용치(0.03)가 수레 덱 여유(0.06)보다 작아 걸리지 않는다.

## 3. 굴착 보호 — `IProtectionSource`

- 보호 칸 = 설치물이 선 칸 + 그 바로 아래 지지 칸 (= `PlacementGround.OwnedSamples` 의 표본 16개). 경사 레일은 자기 칸 + 출구 E 칸과 각각의 아래 지지 칸까지. 입구 경사로 표면 레일은 제외.
- **MachineYard 가 구현**한다(`IsCellProtected(cell)` — 컨베이어·레일·상자류·판매기·용광로·주조기·조합기·언로더·추출기·레버·하역장·수레 칸 어느 하나가 `cell` 이거나 `cell+up`(= cell 이 그 지지 칸)이거나 경사 레일 출구 관계면 true). **별도 색인을 증분 유지하지 않는다**(설치/철거/복원/Clear 경로 하나만 빠져도 라인이 무너진다) — 진실 원천(`OccupantOf`, `Conveyors.Has`, `Rails.Has` …)에서 즉석 계산.
- `TerrainCarver.Carve(…, IProtectionSource protection = null)`(선택 인자, 호출 ~38곳 무변경): 구가 걸치는 칸 상자(≤5×5×5)만 한 번 평가해 지역 마스크를 만들고 보호 표본은 `carvable` 이 아닌 것처럼 건너뛴다(`SkippedSolidSamples` 에 세지 않고 `ProtectedSamples` 로 센다). 남은 표본만 깎이고 장부(RemovedVolume 등)는 보호분을 제외.
- `PlayerMiner`: 조준점의 표본(가장 가까운 고체 표본)이 보호 칸이면 **아무것도 안 깎고** 새 `MiningBlocker.Protected`("설치물이 있어 깎을 수 없다 — 철거 모드로 먼저 걷는다") + `CarveIndicator.ColorFor` 에 case 추가(빨강 — default 로 떨어져 흰→노랑이 되면 거짓 안내). 조준점은 보호 밖이고 구만 걸치면 보호 밖만 깎는다. `GameBootstrap.WireInteractions` 가 `Miner.Protection = Yard`.
- 철거는 막지 않는다(보호 우회 경로). 복원 API(`Restore*`)는 `CanPlace` 를 안 거친다(그대로).

## 4. 평탄화 — `TerrainFlattener` (+ 도구 UX)

**대상 칸 = 조준 칸**: 설치할 때와 같은 `AimCell.FromHit`(§6). 한 칸 평탄화 = 그 칸 발자국 표본 열 2×2 에서:
- **바닥 평면 y = c.y.** 지지 칸(B0,B1)을 단단하게: B1 < Iso 이면 Full 로, B0 < Iso 이면 0.75 로 채운다(이미 고체면 **그대로** — 광맥·바닥 암반 같은 못 바꾸는 단단한 바닥도 그 위에서 평면이 선다).
- **칸 안(L0)** = `Full - d(B0)` (등치면이 정확히 y 가 되는 보수값; B0=0.75→0.25, 1.0→0.0), **칸 위쪽 FlattenClearHeight(=2)칸 전체(L1 및 위 칸의 L0,L1)** = 0. 즉 칸 + 위 1칸 = 2m 를 비운다(서기 캡슐 1.78m·몸통 1.35m 를 덮고 경사 레일의 `c+up` 요구를 만족).
- 채움 재질: 밀도가 Iso 미만이던 표본이 고체가 될 때 재질 = **그 표본 층 깊이의 모암**(`WorldSettings.BlockAtDepth`) — 옛 광석 재질이 남은 공기 표본을 채우면 광석이 복제되므로 비광석으로 덮어쓴다. 원래 고체인 표본은 재질 유지. 채우는 재료는 무료.
- **원자적**: 칸 하나는 통째로 되거나 아무것도 안 된다. 거부 사유(우선순위, 문구는 구현자가 `FlattenRefusal` 로 정의하되 MiningBlocker 문구 관례를 따른다): 설치물/보호 칸(c, c+up, c-1 중 하나가 보호) → 경사로 컬럼 → 서 있는 자리(플레이어 캡슐이 채울 칸과 겹침) → 맵 경계(c.y < MinY+2 등 B1 이 맵 밖/최하단 바닥이 닿음) → **바뀌는 표본의 재질이 못 다듬음**(광맥, BedrockBottom → "더 깊이 팔 수 없다"/"광맥은 …", 티어 부족 암반 → "철 곡괭이 필요"; `BlockDatabase.CanBreak(mat, tier)` 로 판정, 밀도가 실제로 바뀌는 표본만 검사) → 곡괭이 없음("곡괭이 필요", 깎을 게 있을 때만) → **인벤 가득**(깎을 광석 재질이 있고 `Inventory` 자리가 모자라면 칸 전체 거부, "광석이 있는 칸은 다듬지 않는다").
- 광석: 깎인 광석 재질 부피 1m³ = 아이템 1개, 종류별 누적(잔여 보관) — `PlayerMiner.oreAccum/CollectOre` 로직을 **공용 `OreCollector`(신규 클래스)로 분리**해 굴착과 평탄화가 같이 쓴다(경제 규약 그대로).
- **시간 비용 없음 — 한 칸은 즉시 적용된다**(요청: "Q 홀드 설치와 같은 감각" — 빠르게 쓸면 칸이 다 되어야 한다. 진행 상태·진행 색은 없다). 광석은 굴착과 같은 회계(`OreCollector`)로 받는다. **알려진 우회(사실로 기록, 밸런스는 나중이라는 사용자 지시):** 한 칸 최대 16표본(칸+위 1칸 ≈ 2m³)을 즉시 깎을 수 있어 곡괭이 속도 규약(배율/경도 m³/초) 밖에서 광석을 더 빨리 얻을 수 있다 — DEVLOG 미해결에 그대로 적는다. 시간 비용이 필요해지면 상수 `TerrainFlattener.SecondsPerWork`(기본 0 = 즉시)로 켜게만 해 둔다(0 이 아니면 작업량 W=Σ(깎인 부피×경도)를 장착 곡괭이 배율로 나눈 초만큼 한 칸에 머물러야 적용).
- 결과: `FlattenPlan`(대상 칸·변경 표본 목록·깎일 부피 재질별·작업량·거부 사유) 과 `Apply`. 계획은 고스트·안내·실행이 **같은 함수**를 쓴다(고스트가 초록인데 거부되는 일이 없게). 적용은 `world.MarkDirtyRange` 로 더티, 같은 틱 재메쉬 비용은 굴착과 같은 수준.
- 세이브: 밀도 변화분 + **재질 변화분**(§7).

**도구 UX(핫바에서 고른 칸 + Q 로 쓴다, 소모 안 함)**: `ItemType.Flattener`(Drill 다음 빈 값) · `PlaceableKind.Flattener` · 상점(곡괭이 구획, 단품 "보유 중", 가격 **500 임시** — 판매 70% 규칙 그대로, 상점 패널 높이 ≤1080 유지) · 핫바 약자 `평탄`. 좌클릭은 굴착 그대로(도구를 들고 파기 시작하면 설치물처럼 선택 해제). Q 홀드 = 조준 칸을 따라 연속 평탄화(칸마다 위 시간 규칙), **계단용 보간**: 직전·현재 조준 칸이 2~4칸 떨어져 있고 높이가 달라도 사이 칸을 y 보간으로 채운다(`CollectBetween` 변종). **정지 카메라 폭주 방지**: 칸을 끝낸 뒤 카메라(위치·회전)가 안 움직였으면 새 칸을 안 잡는다.
- **고스트**(`PlacementGhost`, GameObject 없이 `Graphics.RenderMesh`): 비울 공간 상자(칸+위 1칸) + 채울 바닥 판(칸 아래 지지 칸 윗면) + 거부 사유 문구. 초록=다듬을 수 있다 / 빨강=거부. 재사용 객체로 GC 0.

## 5. 조준 칸 — `AimCell.FromHit(point, normal)` 한 함수

옛 `VoxelHit.Block/BlockNormal`·`PlayerMiner.TargetBlock/TargetNormal/PlacementCell` 은 호환 층이라 제거한다. 새 규칙(설치·고스트·평탄화가 전부 같은 함수):
- **[정정 — aim-cell 슬라이스가 구현·13,014 조준 오라클로 증명]** 첫 초안(바닥 floor(p.y+0.5) 등)은 폐기했다(옛 칸과 4가지로 어긋남: 표면이 0.25~0.5m 솟은 바닥에서 Buried 칸을 겨눔 등). **정답 = 옛 공식 그대로**: `axis` = 법선 지배 축(동률 y→x→z), `cell = floor(point − axis·0.25) + axis`, 법선 0/NaN 이면 `floor(point)`. 바닥(법선 위쪽 45° 안)=맞은 점 위 칸, 벽=벽 앞 칸(조준 높이), 천장=천장 아래 칸. 칸 y 경계는 정수+0.25m(= `PlacementGround` 의 Buried 와 같은 말). 구현: `Voxel/AimCell.cs`(`FromHit`·`AxisOf`). 알려진 한계: 정확히 45° 비탈에서 바닥 칸/옆 칸이 시선에 따라 오간다(동률) — 호출하는 쪽(Q 홀드·고스트)이 직전 칸을 기억하는 히스테리시스로 거른다(flatten-tool-ux 슬라이스의 일).
- 기존 테스트(`AimRig.LookAtFloor/AimAtWall` 등)가 겨눈 칸과 **같은 칸**이 나와야 한다(조사 지도 interactor R5 — AimRig 는 production 쪽이 맞춘다). 지상 평면 칸·입구 경사로 표면 칸 후보 선택 순서는 그대로 둔다.
- 순수 정적 함수 + 왕복 테스트("평탄화 → 같은 곳 재조준 → 같은 칸 → 설치 허용").
- **레거시 오라클 동등성 테스트 (옛 필드를 지우기 전에 반드시):** `AimRig` 의 조준들(`LookAtFloor`·`AimAtWall`·복도·광맥 조준)을 훑어 `AimCell.FromHit(hit.Point, hit.Normal)` 이 옛 `hit.Block + hit.BlockNormal`(= `PlayerMiner.PlacementCell`)과 **모든 조준에서 같은 칸**임을 단언한다. 옛 필드가 사라지면 y 경계 off-by-one 을 검증할 오라클이 없다.

## 6. 광맥·재질 변화분·치트

- 광맥은 재질 영역일 뿐(밀도는 안 바꾼다): `TerrainGenerator.StampVein`(재질 3×3×3, 모서리 둥글림 0.45m 는 0.5m 표본에서 효과 없어 6×6×6=216 표본 전부 광맥). 광맥 윗면은 정수 평면 origin.y+3.
- **F9 치트 `PlaceVein`**: 재질 전용 스탬프(`StampVein` 재사용) — 밀도는 기존이 Iso 미만이면 지층 규약값(`FromSignedDistance(sampleY)`: 맨 윗층 0.75, 그 아래 1.0)으로 올리되 `Full` 로 덮지 않는다(지표 3×3 이 +8cm 솟는 문제). 이미 광맥이 있으면 거부. 원점 표 `veinOverrides` 에 등록. `Generate()` 가 `veinOverrides` 를 지운다.
- **원점 식별**: 자연(해시 `VeinDistribution`) → 치트(override 표) 두 갈래 유지(맞닿은 광맥이 있어 재질만으로는 원점을 못 가른다).
- 세이브가 치트 광맥을 **재질 변화분 + 원점 표(SaveFile 에 `veinOverrides[]` 명시 저장)** 로 복원한다. `RebuildVeinOverrides` 는 그 표로 되살린다(재질에서 되짚지 않는다 — 단순·견고).

## 7. 세이브 v15

- `SaveFormat.CurrentVersion` 14 → **15**, 구버전(≤14) 거부(기존 `version != Current` 한 줄). 파일 이름 `save01-density.json` 그대로(B-1 세이브 v14 는 거부된다 — 보고에 명시).
- 지형 델타(밀도, 기존 포맷·테스트 보존) + **재질 델타**(별도 구간, JSON `materialDelta`): 처음 상태 재질 스냅샷 `PristineMaterial`(2MiB, `Generate` 에서 `afterData` 콜백 **전에** 밀도 스냅샷과 함께) 대비 바뀐 표본만 `[u16 청크 안 인덱스][byte 재질]`(청크 순서·GZip, 밀도와 같은 방식). `Decode` 는 밀도와 같은 try 에서 전수 검사(재질 ≤ BedrockBottom 범위, 인덱스, 남은 바이트) — 월드를 건드리기 전 거부, 오류 접두 "지형 델타가 손상됐다" 유지. 지문은 이미 밀도+재질을 해시한다(무변경).
- 복원 순서 지형(밀도+재질) → 광맥 표 → 인벤 → 설치물. 복원 직후 스윕이 저장된 설치물을 잘못 회수하지 않게 지형이 먼저 완전히 복원돼야 한다(현재도 동기).
- 안 판 세이브는 안 커진다. 평탄화 칸 하나는 압축 전 ≤~150B 추정(실측해 DEVLOG 에).

## 8. 호환 층·게이트 제거 (최종 단계) — 코드 검색 0 이어야 하는 것

`VoxelWorld.GetBlock/SetBlock/CountSolid/PlaceVein(옛 SetBlock 기반)/…` · `VoxelEdit` · `WorldDiagnostics`(죽은 코드) · `VoxelHit.Block/BlockNormal` · `PlayerMiner.TargetBlock/TargetNormal/PlacementCell` · `SurfaceInteractor.BlockMineInstalls/MineBlockedReason/IsMineFootprintBlocked/TryGetPlan 래퍼` · `B1TestSetup` · `LegacyStaging` · `MineInstallGateTests`(→ 양성 `MineInstallTests` 로 용도 변경) · Editor `MineValidation` 의 호환 층 호출 18곳. 검색: `grep -rnE "\.(SetBlock|GetBlock|CountSolid)\(|BlockMineInstalls|MineBlockedReason|LegacyStaging|B1TestSetup|TargetBlock|PlacementCell|BlockNormal" Assets` → 0.
**래칫 순서(컴파일 게이트):** 호환 층·게이트는 **맨 마지막 슬라이스(정리)에서만** 삭제한다. 그 전까지 모든 커밋은 호환 층이 살아 있는 채로 컴파일되고 전체 테스트가 초록이어야 한다. 호환 층을 먼저 지우면 PlayMode 36 파일이 동시에 컴파일 불가가 된다.

## 8-1. 작업 분할 — 수직 슬라이스 (파일 소유가 안 겹치게)

각 슬라이스가 **자기 도메인의 production + 그 도메인의 테스트(호환 층 호출을 `CellStage`/`VeinStage` 로 치환 + 새 테스트)** 를 함께 소유한다. 같은 파일을 두 슬라이스가 건드리지 않는다. `MachineYard.cs`·`SurfaceInteractor.cs` 를 건드리는 슬라이스는 **직렬**(각자 직전 병합본에서 시작) — 세 갈래 병합이 가장 잘 깨지는 두 파일이다.

| 단계 | 슬라이스 | 소유 파일 |
|---|---|---|
| S1 병렬 | **terrain-ops** | `Voxel/TerrainFlattener.cs`·`Voxel/OreCollector.cs`(신규), `TerrainCarver.cs`, `PlayerMiner.cs`(OreCollector 채택·보호 관문·`MiningBlocker.Protected`·`MiningBlockerText`), `CarveIndicator.cs`; EditMode `FlattenerTests`·`TerrainProtectionTests`·`TerrainCarveTests`·`TerrainOreTests` 수정분 |
| S1 병렬 | **save-vein** | `VoxelDelta.cs`·`SaveData.cs`·`SaveSystem.cs`, `VoxelWorld.cs`(PristineMaterial·광맥 표 저장 API·PlaceVein 재질 전용·Generate 가 표를 지움 — 호환 층 삭제는 안 한다), `TerrainGenerator.cs`(StampVein 노출); 테스트 `SaveTests`·`SaveRoundTripTests`·`TestVeinCheatTests`(Ignore 제거)·`VeinTests`(EditMode) |
| S1 병렬 | **test-infra** | `Tests/Support/*`(신규 asmdef+meta), 두 테스트 asmdef 참조, `AimRig`·`MiningRig`·`TerrainTestHelpers` 위임, `CellStageTests`(옛 `SetBlock` 과 같은 표본 결과를 같은 월드에서 둘 다 호출해 정수 비교 — 호환 층이 살아 있는 지금만 증명 가능), `SaveVersion` 상수. EditMode/PlayMode 의 버전 리터럴 14→`SaveVersion.Expected`(구버전 루프 `1..Current-1`) |
| S1 병렬 | **aim-cell** | `Voxel/AimCell.cs`(신규) + `AimCellEquivalenceTests`(PlayMode, 새 파일 — AimRig 공개 API 를 읽기만 한다). 옛 필드는 아직 지우지 않는다(오라클) |
| S2 직렬 1 | **placeables-conveyor-machine** | `ConveyorNetwork.cs`, `MachineYard.cs`(컨베이어·저장고·판매기·용광로·주조기·조합기·언로더·레버·하역장 지지/스윕·`IsCellProtected` 뼈대), `SurfaceInteractor.cs`(그 설치물의 계획 부분 + **`BlockMineInstalls` 게이트 제거**), `PlaceableCatalog`; 테스트 `ConveyorTests`·`ConveyorPlacementTests`·`StorageTierTests`·`UnloaderTests`·`ModalExclusionTests`·`SmelterTests`·`SmelterIntegrationTests`·`VendorIntegrationTests`·`MineInstallGateTests`(→ 양성 `MineInstallTests`)·`B1TestSetup`(삭제) + 새 `InstallProtectionTests` |
| S2 직렬 2 | **rails** | `RailNetwork.cs`·`RailShape.cs`, `MachineYard.cs`/`SurfaceInteractor.cs` 의 레일 부분; 테스트 `RailTests`·`RailCartTests`·`RailReviewTests`·`MinecartTests`·`DockTests`·`LegacyStaging`(삭제) + 평탄화 계단 경사 레일 변형 |
| S2 직렬 3 | **extractor-vein** | `Extractor.cs`, `MachineYard.cs` 의 추출기 부분, `SurfaceInteractor.cs` 광맥 조준(`AimingAtVein`·`TryGetPlanCore` 추출기 분기), `PlayerMiner.MiningBlockerText`("[Q] 추출기" 복원); 테스트 `MachineTests`·`ExtractorRateDisplayTests`·`DrillTests`·`DemolitionModeTests`·`BlockerNoticeTests`·`TerrainMiningTests` 광맥 문구·`VeinStage` 사용 |
| S2 직렬 4 | **flatten-tool-ux** | `SurfaceInteractor.cs`(도구 사용·Q 홀드·AimCell 채택), `PlacementGhost.cs`, `ItemType`·`ItemDatabase`·`PriceTable`·`ShopCatalog`·`Shop`·`ShopView`·`Hotbar`·`PlaceableCatalog`·`DebugCheats`; 테스트 `AimPlacementTests`·`HotbarTests`·`InventoryFlowTests`·`ShopCatalogTests`·`ShopUiTests`·`ShopClickTests`·`DebugCheatTests` + 새 `FlattenToolTests` |
| S3 | **cleanup** | 호환 층·`VoxelEdit`·`WorldDiagnostics`·`VoxelHit.Block/BlockNormal`·`PlayerMiner.TargetBlock/…`·`MineValidation` 호환 호출 18곳 삭제, 남은 기계적 테스트(이동·충돌·세이브·EditMode: `TunnelTraversal`·`CharacterSize`·`CeilingTransition`·`PlayerPhysics`·`ChunkCollider`·`SurfaceZone`·`VoxelRaycast`·`MiningPerformance`) 치환, 코드 검색 0 확인 |
| S4 | **verify** | 새 통합·프레임타임 테스트, 스크린샷, 적대적 검토, 전체 실행 |

**S2 슬라이스가 지켜야 할 것:** ① 시작할 때 직전 슬라이스까지 병합된 `terrain-density` 에서 시작 ② 호환 층을 지우지 않는다(마지막 슬라이스) — 단 자기 도메인 테스트는 `CellStage`/`VeinStage` 로 옮긴다 ③ 끝나면 **전체 EditMode + PlayMode 가 초록**(컴파일 0/0)이어야 보고한다.

## 9. 테스트 인프라 (지도 tests §4 채택)

- 셋째 asmdef `ProjectMine.TestSupport`(`Assets/Tests/Support/`, includePlatforms=[], references=["ProjectMine"], `UNITY_INCLUDE_TESTS` 제약, 순수 도우미만) — 두 테스트 asmdef 가 참조. **asmdef·폴더·cs 마다 `.meta` 를 같이 커밋**.
- `CellStage`(정수 칸만 받는다 — `SamplesPerMeter` 리터럴 2 금지): `ClearCell/ClearColumn/FillCell/ClearBox/FillBox/FillMaterial/Room/FlatFloor/StairUp/TypeOf/IsSolid/CellMass` + 비평탄 변형 `Notch/Bump/Slope/HalfFill` + 독립 오라클 `FloorHeights`. `Room`/`FlatFloor` 가 옛 "칸 비우기 + 바닥 정수 평면" 을 1:1 대체. 지표층(y=-1 칸)을 `Full` 로 채우면 +8cm 솟으니 표면 칸 채우기는 `SurfaceFill`.
- `VeinStage`(`Find/PrepareExtractorCell/Plant/AimAtVein` — 7개 복사본·가짜 광맥 4곳 단일 출처, deep-first/shallow-first·naturalOnly 차이 보존). `SaveVersion.Expected` 상수 한 곳.

## 10. 새로 써야 하는 테스트 (지도 tests §7 N1~N16 채택, 이름은 구현자가 정한다)

평탄화(칸을 설치 가능 상태로/광석 획득/인벤 가득 거부/암반·광맥·바닥 거부/연속 평탄화 경사→계단), 울퉁불퉁 → 거부(사유) → 평탄화 → 설치, 지지 판정 한 곳(`PlaceableCatalog.All` 전부 같은 사유), 12종 광산 안 설치·동작, 굴착 보호(EditMode 카버 + PlayMode 진짜 PlayerMiner 로 벨트 한가운데를 팜 → 밀도 불변·인접 깎임·스윕이 안 걷음·철거 후 깎임), 광맥+1대 규칙+평탄화 흐름, 45° 경사 레일(평탄화 계단 변형)/입구 경사로 레일(스테이징 없이), 세이브 왕복(설치물+밀도+재질)·v14 거부·치트 광맥(`TestVeinCheatTests` [Ignore] 제거), 지지 소실 규칙 유지(보호 우회 직접 편집으로), 도구 상점/핫바, 평탄화·굴착 연속 프레임타임(p95 < 16.67ms), 통합 테스트(깊이 35 → 지상 레일 운송, 추출기 → 컨베이어 → 용광로 → 조합기 → 판매기) 재통과.

## 11. 작업 규칙 (모든 에이전트)

- 한국어 주석·보고. 기존 코드의 주석 밀도·이름 관례를 따른다. 새 동작엔 테스트. 기존 파일은 `Edit`(큰 텍스트를 셸 heredoc 으로 다루지 마라).
- 컴파일 에러·경고 0. 테스트는 `Tools\run-tests-mirror.ps1` — **병렬이므로 반드시 서로 다른 `-MirrorPath "$env:TEMP\pm-mirror-<이름>"` / `-LogDir "$env:TEMP\pm-logs-<이름>"`** (첫 실행은 새로 임포트해 8분쯤). 프레임 시간 단언은 다른 Unity 가 돌면 튄다.
- 워크트리가 master/구커밋에서 만들어졌을 수 있다 — 시작할 때 `git merge --ff-only terrain-density`(안 되면 `git merge terrain-density`)로 최신 `terrain-density` 에 올린 뒤 시작한다. 커밋은 그 워크트리 브랜치에. **push 금지, master 금지.** `Assets/Settings/Mobile_RPAsset.asset`·`AGENTS.md` 는 add 하지 마라. 새 `.cs` 의 `.meta` 는 미러가 만든 것을 복사해 같이 커밋. 커밋 메시지 끝에 `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`.
- 자기 소유 파일만 고친다(소유 목록은 프롬프트에 있다). 소유 밖에서 문제를 발견하면 고치지 말고 보고. `DEVLOG.md`/`SPEC.md`/`CLAUDE.md` 는 메인이 쓴다 — 에이전트는 붙일 문구를 보고에 적는다.
- 보고 형식: (1) 한 일 파일 표 (2) 직접 확인한 수치(통과/실패 개수, error CS/warning CS, 로그 그대로) (3) 발견한 결함과 고친 것 (4) 못 한 것/판단이 필요한 것 (5) 커밋 SHA·브랜치.
