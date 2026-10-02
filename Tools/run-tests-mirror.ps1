<#
.SYNOPSIS
    Unity 배치모드로 EditMode/PlayMode 테스트를 돌리거나(-Shots 없이) 검증 스크린샷을 찍는다(-Shots).

.DESCRIPTION
    Unity 에디터로 이 프로젝트를 열어 둔 채로도 테스트를 돌릴 수 있게, Assets/Packages/ProjectSettings 를
    별도의 "미러" 프로젝트 폴더로 복사해 그쪽에서 배치모드를 돌린다 — 원본 프로젝트는 건드리지 않으니
    Library 락 충돌이 없다. 미러는 처음 실행할 때 Unity 가 알아서 새로 임포트한다(수 분 소요, 이후는 캐시로 빠르다).

    이 스크립트는 여러 세션에 걸쳐 겪은 함정들을 그대로 담고 있다 (자세한 배경은 저장소 CLAUDE.md 참고):
    - ProjectSettings 는 매번 덮어쓴다 — 안 그러면 Unity 가 배치모드 재임포트 중 GraphicsSettings 의 URP
      파이프라인 참조를 지워 스크린샷이 마젠타로 나온다.
    - PackageCache 에 고아 .meta(대응하는 .cs 가 사라진 것)가 하나라도 있으면 Library 를 통째로 지우고 새로
      임포트한다 — 그냥 두면 "asset can't be found" 수백 건 + 패키지 컴파일 에러가 난다.
    - 이전 실행의 bee_backend(컴파일러 IPC 데몬)가 살아 있으면 다음 컴파일이 "More than one copy of
      bee_backend" 로 멎는다. 강제 종료 후 rsp 산출물이 잠긴 채 남으면 "Permission denied" 로도 멎는다.
      그래서 시작 전엔 고아만 정리하고(다른 프로젝트의 Unity 는 건드리지 않는다), 끝나면 이 실행이 띄운
      자식만 PID 로 정리한다.

.PARAMETER Platform
    "EditMode" 또는 "PlayMode" (기본 PlayMode).

.PARAMETER Clean
    미러의 Library 를 지우고 완전히 새로 임포트한다(≈8분). PackageCache 손상이 의심될 때만 켠다.

.PARAMETER Shots
    테스트 대신 Assets/Scripts/Editor/MineValidation.cs 의 검증 스크린샷을 찍는다(-nographics 를 뺀다 — 그래픽이 필요하다).

.PARAMETER ShotMethod
    -Shots 가 부를 MineValidation 의 정적 메서드 이름. 기본 RunValidation(옛 캡처 체인), B-1 밀도 지형 장면은 RunTerrainValidation.

.PARAMETER ShotDir
    스크린샷 출력 폴더. 기본은 -LogDir 아래 shots\.

.PARAMETER BaselineScripts
    미러의 Assets/Scripts 를 <LogDir>\baseline\Scripts 스냅샷으로 바꿔치기하고 돌린다 — "수정 전엔 이 테스트가
    실패했다" 를 증명할 때만 쓴다. 미리 그 스냅샷을 준비해 둬야 한다.

.PARAMETER Filter
    Unity 의 -testFilter 정규식. 테스트 하나만 빨리 돌릴 때. 결과 파일 이름에 "-filter" 가 붙는다.

.PARAMETER MirrorPath
    미러 프로젝트 폴더. 기본 $env:TEMP\ProjectMine-mirror. 여러 클론을 오가며 쓰면 클론마다 다르게 지정해라.

.PARAMETER LogDir
    로그·결과 xml·스크린샷을 쓸 폴더. 기본 $env:TEMP\ProjectMine-test-logs.

.PARAMETER UnityPath
    Unity.exe 전체 경로. 기본은 ProjectSettings\ProjectVersion.txt 의 버전으로 Unity Hub 기본 설치 경로를
    추정한다(Windows, Hub 기본 위치 기준). 설치 위치가 다르면 이 값으로 직접 지정해라.

.EXAMPLE
    .\Tools\run-tests-mirror.ps1 -Platform EditMode
    .\Tools\run-tests-mirror.ps1 -Platform PlayMode -Filter "RailCartTests"
    .\Tools\run-tests-mirror.ps1 -Shots
#>
param(
    [string]$Platform = "PlayMode",
    [switch]$Clean,
    [switch]$Shots,
    [string]$ShotMethod = "RunValidation",
    [string]$ShotDir = "",
    [switch]$BaselineScripts,
    [string]$Filter = "",
    [string]$MirrorPath = "",
    [string]$LogDir = "",
    [string]$UnityPath = ""
)

# 이 스크립트는 <저장소>\Tools\ 아래 있다고 가정한다 — 클론 위치가 어디든 저장소 루트를 스스로 찾는다.
$repoRoot = Split-Path -Parent $PSScriptRoot
$sp = if ($LogDir -ne "") { $LogDir } else { Join-Path $env:TEMP "ProjectMine-test-logs" }
$mirror = if ($MirrorPath -ne "") { $MirrorPath } else { Join-Path $env:TEMP "ProjectMine-mirror" }
New-Item -ItemType Directory -Force -Path $sp | Out-Null

if ($UnityPath -eq "") {
    $verFile = Join-Path $repoRoot "ProjectSettings\ProjectVersion.txt"
    if (-not (Test-Path $verFile)) { Write-Error "ProjectVersion.txt 를 못 찾았다: $verFile"; exit 1 }
    $verLine = Get-Content $verFile | Where-Object { $_ -match "^m_EditorVersion:\s*(\S+)" } | Select-Object -First 1
    $ver = ($verLine -replace "^m_EditorVersion:\s*", "").Trim()
    $UnityPath = "C:\Program Files\Unity\Hub\Editor\$ver\Editor\Unity.exe"
}
if (-not (Test-Path $UnityPath)) {
    Write-Error "Unity 에디터를 못 찾았다: $UnityPath`n  Unity Hub 에서 해당 버전을 설치하거나 -UnityPath 로 실제 경로를 지정해라."
    exit 1
}
$unity = $UnityPath

if ($Clean -and (Test-Path "$mirror\Library")) {
    Remove-Item "$mirror\Library" -Recurse -Force
    "Library 삭제 (전체 재임포트)"
}
# PackageCache 무결성: 실행 사이에 패키지 파일이 사라지는 일이 있다(.meta 만 남고 .cs 가 없어져
# "asset can't be found" 수백 건 + 패키지 컴파일 에러). 고아 .meta 가 하나라도 있으면 Library 를 지우고 재임포트한다(≈8분).
$pcache = "$mirror\Library\PackageCache"
if (Test-Path $pcache) {
    # 이름이 ~ 로 끝나는 폴더(Samples~ 등)는 Unity 가 임포트하지 않는다 — 그 안의 .meta 는 패키지 원본에 늘 고아로 들어 있어서
    # (com.unity.test-framework 의 Samples~\15_TestCases_15.meta) 검사에 걸리면 **매 실행마다** Library 를 지워 5~10분씩 재임포트했다.
    $orphan = Get-ChildItem $pcache -Recurse -Filter *.meta -File |
        Where-Object { $_.FullName -notmatch '~[\\/]' -and -not (Test-Path -LiteralPath $_.FullName.Substring(0, $_.FullName.Length - 5)) } |
        Select-Object -First 1
    if ($orphan) {
        "PackageCache 손상 (고아 .meta: $($orphan.FullName)) -> Library 삭제 후 재임포트"
        Remove-Item "$mirror\Library" -Recurse -Force
    }
}

New-Item -ItemType Directory -Force -Path $mirror | Out-Null
if (Test-Path "$mirror\Assets") { Remove-Item "$mirror\Assets" -Recurse -Force }
Copy-Item (Join-Path $repoRoot "Assets") -Destination "$mirror\Assets" -Recurse -Force
if ($BaselineScripts) {
    $baseline = Join-Path $sp "baseline\Scripts"
    if (-not (Test-Path $baseline)) { Write-Error "-BaselineScripts 스냅샷이 없다: $baseline"; exit 1 }
    Remove-Item "$mirror\Assets\Scripts" -Recurse -Force
    Copy-Item $baseline -Destination "$mirror\Assets\Scripts" -Recurse -Force
    "Scripts 를 수정 전 스냅샷으로 교체"
}
if (-not (Test-Path "$mirror\Packages")) {
    Copy-Item (Join-Path $repoRoot "Packages") -Destination "$mirror\Packages" -Recurse -Force
}
# ProjectSettings 는 매번 덮어쓴다. -nographics 로 깨끗이 재임포트하면 Unity 가 GraphicsSettings 의
# URP 파이프라인 참조를 {fileID: 0} 으로 지워 버려 이후 스크린샷이 전부 마젠타로 나온다.
New-Item -ItemType Directory -Force -Path "$mirror\ProjectSettings" | Out-Null
Copy-Item (Join-Path $repoRoot "ProjectSettings\*") -Destination "$mirror\ProjectSettings" -Recurse -Force

# 이전 실행의 bee_backend(--ipc 데몬)가 남아 있으면 다음 컴파일이 "More than one copy of bee_backend" 로 멎거나,
# 강제로 죽이면 rsp 파일 잠금이 남아 "Permission denied -> Scripts have compiler errors" 가 난다.
# 다른 세션(다른 프로젝트)의 Unity 도 bee_backend 를 띄우므로 프로세스는 건드리지 않는다.
# 대신 미러 Unity 가 아직 살아 있으면 기다리고, 미러의 Bee 산출물(rsp)을 지워 새로 만들게 한다.
$deadline = (Get-Date).AddSeconds(120)
$mirrorEscaped = [regex]::Escape($mirror)
while ((Get-Date) -lt $deadline) {
    $alive = Get-CimInstance Win32_Process | Where-Object { $_.Name -eq 'Unity.exe' -and $_.CommandLine -match $mirrorEscaped }
    if (-not $alive) { break }
    "이전 미러 Unity 가 아직 살아 있다 (PID $($alive.ProcessId)) — 기다린다"
    Start-Sleep -Seconds 10
}
# 미러 Unity 가 끝나도 그 bee_backend(--ipc 데몬)·ILPP.Trigger 가 계속 산다 — 명령줄엔 상대 경로뿐이라 프로젝트를 구분할 수
# 없다. 그래서 (1) 실행이 끝날 때 "우리 Unity 의 자식" 을 PID 로 정리하고(아래 Stop-Children), (2) 시작할 때는 부모가 이미
# 죽은 고아만 정리한다 — 살아 있는 Unity(다른 세션 프로젝트)의 자식은 건드리지 않는다. 고아를 두면 새 Unity 가
# "More than one copy of bee_backend" 로 컴파일에서 영원히 멎는다.
function Stop-Orphans {
    $alivePids = (Get-CimInstance Win32_Process | Select-Object -ExpandProperty ProcessId)
    Get-CimInstance Win32_Process | Where-Object { $_.Name -match '^(bee_backend|Unity\.ILPP\.Trigger|Unity\.ILPP\.Runner)\.exe$' -and ($alivePids -notcontains $_.ParentProcessId) } |
        ForEach-Object { "고아 $($_.Name) 정리 (PID $($_.ProcessId), 죽은 부모 $($_.ParentProcessId))"; Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
}
function Stop-Children([int]$parentPid) {
    Get-CimInstance Win32_Process | Where-Object { $_.ParentProcessId -eq $parentPid -and $_.Name -match '^(bee_backend|Unity\.ILPP\.Trigger|Unity\.ILPP\.Runner|UnityAutoQuitter)\.exe$' } |
        ForEach-Object { "미러 Unity 자식 정리: $($_.Name) (PID $($_.ProcessId))"; Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
}
Stop-Orphans
Start-Sleep -Seconds 2
$rsp = "$mirror\Library\Bee\artifacts\rsp"
$tries = 0
while ((Test-Path $rsp) -and $tries -lt 12) {
    try { Remove-Item $rsp -Recurse -Force -ErrorAction Stop; "Bee rsp 산출물 삭제" }
    catch { $tries++; "Bee rsp 삭제 실패 (잠김, $tries/12): $($_.Exception.Message)"; Start-Sleep -Seconds 5 }
}
# 지워진 rsp 파일에 아직 핸들이 남아 있으면(Windows 의 delete-pending) 새 Unity 가 같은 이름을 못 쓰고
# "Permission denied -> Scripts have compiler errors" 가 난다. 디렉터리에 실제로 쓸 수 있을 때까지 기다린다.
$probeOk = $false
for ($i = 0; $i -lt 12 -and -not $probeOk; $i++) {
    try {
        New-Item -ItemType Directory -Force -Path $rsp -ErrorAction Stop | Out-Null
        $probe = Join-Path $rsp "probe.tmp"
        [IO.File]::WriteAllText($probe, "x")
        Remove-Item $probe -Force -ErrorAction Stop
        $probeOk = $true
    } catch { "rsp 디렉터리에 아직 쓸 수 없다 ($($i+1)/12): $($_.Exception.Message)"; Start-Sleep -Seconds 5 }
}
Start-Sleep -Seconds 3

if ($Shots) {
    if ($ShotDir -eq "") { $ShotDir = Join-Path $sp "shots" }
    $log = Join-Path $sp "shots.log"
    if (Test-Path $log) { Remove-Item $log -Force }
    $p = Start-Process -FilePath $unity -ArgumentList @(
        "-batchmode",
        "-projectPath", $mirror,
        "-executeMethod", "ProjectMine.EditorTools.MineValidation.$ShotMethod",
        "-outputDir", $ShotDir,
        "-logFile", $log
    ) -PassThru -NoNewWindow
    $null = $p.Handle
    $p.WaitForExit()
    "UNITY_EXIT_CODE=$($p.ExitCode)"
    "로그: $log"
    "스크린샷: $ShotDir"
    Stop-Children $p.Id
    exit
}

$log = Join-Path $sp "$Platform.log"
$results = Join-Path $sp "$Platform-results.xml"
if ($Filter -ne "") { $log = Join-Path $sp "$Platform-filter.log"; $results = Join-Path $sp "$Platform-filter-results.xml" }
if (Test-Path $log) { Remove-Item $log -Force }
if (Test-Path $results) { Remove-Item $results -Force }

# -Wait 는 자식(bee_backend 데몬)까지 기다려 PowerShell 이 영원히 안 끝난다 -> WaitForExit 로 Unity 만 기다린다.
$unityArgs = @(
    "-batchmode", "-nographics",
    "-projectPath", $mirror,
    "-runTests",
    "-testPlatform", $Platform,
    "-testResults", $results,
    "-logFile", $log
)
if ($Filter -ne "") { $unityArgs += @("-testFilter", $Filter) }
$p = Start-Process -FilePath $unity -ArgumentList $unityArgs -PassThru -NoNewWindow
$null = $p.Handle   # 핸들을 잡아 둬야 종료 뒤 ExitCode 가 남는다 (PS 5.1 -PassThru 특성)
$p.WaitForExit()
"UNITY_EXIT_CODE=$($p.ExitCode)"
"로그: $log"
"결과: $results"
Stop-Children $p.Id
