---
name: terrain-density-branch
description: "지형을 블록→밀도 기반(딥 락 갤럭틱식)으로 바꾸는 3단계 대공사(B-1/B-2/B-3). terrain-density 브랜치에서만 작업, master 는 건드리지 않는다"
metadata:
  node_type: memory
  type: project
  originSessionId: 8816822c-e354-4afd-bc73-373dcc353666
  modified: 2026-10-04T10:29:22.939Z
---

2026-10-02 사용자가 지형을 블록 방식에서 **밀도 기반 둥글게 깎이는 방식**으로 바꾸라고 지시했다. 지금까지 중 가장 큰 변경이라 3단계(B-1 → B-2 → B-3)로 나눈다.

- **B-1(지형만 교체)** 을 먼저 한다 — 밀도+재질 데이터, Surface Nets/Marching Cubes 메쉬, 같은 면의 충돌, 구 모양 깎기(곡괭이 작게·드릴 크게), 광석 덩어리(깎은 부피만큼 획득), 플레이어 이동(CharacterController), 성능, 세이브(밀도 변화분).
- 설치물(컨베이어·레일·수레·추출기·상자·판매기·용광로 등)을 새 지형에 맞추는 것은 **B-2**, 그 뒤가 B-3. B-1 에서는 손대지 않고, 컴파일만 되게 하고, 깨진 설치물은 설치를 막아 두고 DEVLOG 에 목록으로 남긴다. 지형 의존 테스트는 실패/제외해도 되지만 목록·이유를 DEVLOG 에 남긴다(지형 무관 테스트는 통과해야 한다). 광맥(추출기 자리)도 B-2.
- **브랜치 규칙:** `terrain-density` 브랜치에서만 작업하고 커밋·push 도 전부 그 브랜치로. **master 는 절대 건드리지 않는다.** 사용자가 B-1 손맛을 보고 계속할지 결정하며, 마음에 안 들면 master 로 그대로 돌아간다.
- B-1 에서 하지 않는 것: 평탄화 도구, 차량, 새 에셋. 지상은 프리미티브 그대로. Job System/Burst 는 이번엔 필요하면 써도 되지만(쓰면 이유 기록) 예전엔 금지였다.
- 사용자에게 물을 것은 손맛(깎이는 모양·크기·속도, 굴 안 걷는 느낌, 광석 캐는 감각)뿐이다.

**상태 (2026-10-02):** **B-1 완료, `origin/terrain-density` 까지 push 됨(e6afa27, master 4c77ba0 그대로).** EditMode 194/194, PlayMode 467 통과 + 1 Ignore(R5), 컴파일 0/0. DEVLOG 최상단 "B-1: 밀도 기반 둥근 지형" 항목과 SPEC.md 20장이 상세. 지금은 **사용자의 손맛 판정을 기다리는 중**(깎이는 모양·크기·속도 / 굴 안 걷기 / 광석 캐는 감각 + 플랫(각진) 음영 룩 유지 여부). 계속하라는 답이 오면 B-2(설치물을 새 지형에 맞춤, 호환 층·`BlockMineInstalls` 걷어내기), 아니면 master 로 그대로 돌아간다.

**B-2 진행 (2026-10-04~, 사용자가 B-1 전부 만족 → B-2 지시):** 설치물 12종을 새 지형으로 이식 + 평탄화 도구 + 굴착 보호 + 재질 변화분 세이브(v15). 계속 terrain-density 에서, master 병합은 사용자가 B-2 확인 뒤 따로. 설계 확정본·조사 지도는 scratchpad(`...\Temp\claude\C--Unity-ProjectMine\8816822c-...\scratchpad\b2-design.md`, `b2-map-*.md`, `s1-results.txt`, `b2-request.md`) — 세션이 끊기면 이 파일들과 `git log terrain-density` 를 먼저 읽어라. 구조: S1(terrain-ops·save-vein·test-infra·aim-cell — 병합 완료, EditMode 373/PlayMode 488 초록) → S2 직렬(conveyor-machine → rails → extractor-vein → flatten-tool-ux; 스크립트 `C:\Unity\ProjectMine\.claude\b2-s2.js`, args.slice) → S3 cleanup(호환 층·BlockMineInstalls 삭제, 코드 검색 0) → S4 verify(통합·프레임타임·스크린샷·적대적 검토). 핵심 결정: 지지 판정은 `Voxel/PlacementGround.cs` 한 곳(1m 칸 발자국 표본 열 2×2 + 지지 칸, FlatTolerance 0.03), 평탄화는 즉시 적용·칸+위 1칸 비움·`TerrainFlattener`, 보호는 `IProtectionSource`(MachineYard 가 진실 원천에서 즉석 계산), 조준 칸은 옛 공식 그대로 `AimCell`. 이 환경은 TEMP 가 `...\Local\Temp-Fresh-20261004`(= `TEMP-F~1`) 로 바뀌었고 옛 Unity 미러는 `...\Local\Temp\pm-mirror-*` 에 있다.

**Why:** 되돌릴 수 있는 실험이라 브랜치로 격리했고, 사용자가 직접 파 보고 판단한다.
**How to apply:** 이 작업 중에는 항상 `git branch --show-current` 가 terrain-density 인지 확인하고, master 로 전환·병합·push 하지 않는다. 같은 지시문을 이어받는 새 세션이면 DEVLOG 최상단과 이 브랜치의 커밋을 먼저 읽어 어디까지 했는지 본다. 관련: [[projectmine-context]]
