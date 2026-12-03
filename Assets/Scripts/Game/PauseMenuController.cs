using ProjectMine.Economy;
using ProjectMine.Items;
using ProjectMine.Player;
using ProjectMine.Save;
using ProjectMine.UI;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectMine.Game
{
    /// <summary>
    /// ESC 메뉴를 열고 닫고, 저장/불러오기를 실제로 부른다.
    /// 게임 내 하루가 끝날 때의 자동 저장도 여기서 건다 (SPEC 10장).
    ///
    /// 메뉴가 열려 있는 동안:
    ///   - 이동/굴착/사금 컴포넌트를 끈다 (상점 UI 와 같은 방식)
    ///   - GameClock 을 꺼서 게임 시간을 멈춘다
    ///   - 커서를 푼다
    ///
    /// ESC 는 이 클래스가 단독으로 처리한다. FirstPersonController 와 SurfaceInteractor 에서
    /// ESC 처리를 뺀 이유가, 두 곳에서 커서를 잡거나 같은 프레임에 상점이 닫히고 메뉴가 열리는
    /// 일이 생기기 때문이다. 유니티는 스크립트 실행 순서를 보장하지 않는다.
    /// 우선순위는 여기 한 곳에서 정한다(HandleEscape): 게이트에 열린 모달(상점·수레·설치물·인벤 — 한 번에 하나)이
    /// 있으면 그것을 닫고, 아니면 메뉴를 토글한다. 여닫기는 전부 UiGate 를 거쳐 커서·조작이 따라온다.
    /// </summary>
    public class PauseMenuController : MonoBehaviour
    {
        public PauseMenuView view;
        public HudView hud;
        public ShopView shopView;
        public StorageView cartView;
        public StorageView machineView;
        public SurfaceInteractor interactor;
        public InventoryPanelView inventoryPanel;

        /// <summary>커서·조작 소유권. 메뉴가 열리고 닫힐 때 Refresh 를 부른다.</summary>
        public UiGate gate;

        public VoxelWorld world;
        public Transform player;
        public FirstPersonController controller;
        public PlayerMiner miner;
        public GoldPanning panning;
        public GameClock clock;

        public Inventory inventory;
        public Finances finances;
        public PickaxeRack pickaxes;

        [Header("광산수레")]
        public Minecart cart;
        public MachineYard yard;

        /// <summary>자유 주행 차량 (v16 세이브 — 설치된 차량의 위치·인벤을 싣고 불러올 때 먼저 전부 치운다). 없으면 차량을 안 다룬다.</summary>
        public VehicleYard vehicles;

        /// <summary>핫바 구성도 저장 대상이다.</summary>
        public Hotbar hotbar;

        /// <summary>
        /// 저장 파일 경로. null 이면 기본 경로(<see cref="SaveSystem.DefaultPath"/>) — 게임은 늘 이쪽이다. 테스트가 ESC 메뉴 저장/불러오기·하루 자동 저장을
        /// 진짜 세이브 파일을 덮어쓰지 않고 돌릴 수 있게 주입한다.
        /// </summary>
        public string savePath;

        /// <summary>불러온 뒤 곡괭이 장착 상태를 미너에 다시 물려주기 위한 콜백.</summary>
        public System.Action AfterLoad;
        public System.Action ReloadScene;

        /// <summary>테스트에서 실제 종료 대신 확인만 하기 위한 것.</summary>
        public bool QuitRequested { get; private set; }

        public bool IsOpen => view != null && view.IsOpen;

        /// <summary>마지막 자동 저장이 일어난 게임 내 날짜. -1 이면 아직 없다.</summary>
        public int LastAutoSaveDay { get; private set; } = -1;

        bool bound;
        bool saveBlocked;
        string saveBlockReason;
        bool restarting;

        /// <summary>
        /// 필드를 다 채운 뒤에 반드시 불러야 한다.
        ///
        /// Awake / OnEnable 에서 하지 않는 이유: AddComponent 는 그 자리에서 Awake 와 OnEnable 을
        /// 돌리기 때문에, 호출한 쪽이 view 나 clock 을 대입하기 **전에** 실행된다.
        /// 거기서 구독하면 clock 이 아직 null 이라 자동 저장이 조용히 안 걸린다.
        /// (이 프로젝트가 FirstPersonController.SetCamera 로 같은 문제를 한 번 겪었다.)
        /// </summary>
        public void Bind(bool loadOnStartup = false)
        {
            if (bound) return;
            bound = true;

            if (view != null)
            {
                // DoSave/DoLoad 는 보고를 돌려주므로 Action 에 그대로 못 붙인다.
                view.OnSave = () => DoSave();
                view.OnLoad = () => DoLoad();
                view.OnResume = Close;
                view.OnQuit = DoQuit;
                view.OnConfirmNewGame = StartNewGame;
            }

            if (loadOnStartup) LoadCurrent(onStartup: true);
            if (clock != null) clock.DayEnded += OnDayEnded;
        }

        void OnDestroy()
        {
            if (clock != null) clock.DayEnded -= OnDayEnded;
        }

        void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.escapeKey.wasPressedThisFrame) return;
            HandleEscape();
        }

        /// <summary>
        /// ESC. 이 클래스가 전부 처리한다. SurfaceInteractor 에도 ESC 처리를 두면
        /// 스크립트 실행 순서에 따라 "상점이 닫히고 같은 프레임에 메뉴가 열리는" 일이 생긴다.
        /// 실행 순서는 보장되지 않으므로 한 곳에서 정한다 (SPEC 13장): 게이트에 열린 것(<see cref="UiGate.Current"/>)을
        /// 닫고, 아무것도 없으면 메뉴를 토글한다. 모달은 한 번에 하나만 열리므로 우선순위 목록이 필요 없다.
        /// 게이트가 없는 옛 리그에서만 상점 → 수레 → 설치물 → 인벤토리 → 메뉴 순서를 직접 돈다.
        /// 테스트가 키보드 없이 부를 수 있게 입력에서 분리해 뒀다 (HandleInteract 와 같은 이유).
        /// 닫기는 전부 인터랙터(= UiGate)를 거친다 — 뷰만 닫으면 커서·조작이 안 돌아온다.
        /// </summary>
        public void HandleEscape()
        {
            if (view != null && view.IsConfirmingNewGame)
            {
                view.ShowNewGameConfirmation(false);
                return;
            }

            // 게이트가 있으면 "지금 열린 것" 을 닫는다 — 등록된 어떤 모달이든 (2c 의 새 UI 포함). 메뉴 자신이면 아래로.
            if (gate != null)
            {
                var open = gate.Current;
                if (open != null && !ReferenceEquals(open, view))
                {
                    if (ReferenceEquals(open, shopView) && interactor != null) interactor.SetShopOpen(false);
                    else if (ReferenceEquals(open, cartView) && interactor != null) interactor.SetCartOpen(false);
                    else if (ReferenceEquals(open, machineView) && interactor != null) interactor.SetMachineOpen(false, null);
                    else if (ReferenceEquals(open, inventoryPanel) && interactor != null) interactor.SetInventoryOpen(false);
                    else gate.Close(open);
                    return;
                }
                if (IsOpen) Close();
                else Open();
                return;
            }

            // 게이트가 없는 리그: 예전 체인 그대로
            if (shopView != null && shopView.IsOpen)
            {
                if (interactor != null) interactor.SetShopOpen(false);
                else shopView.Close();
                return;
            }
            if (cartView != null && cartView.IsOpen)
            {
                if (interactor != null) interactor.SetCartOpen(false);
                else cartView.Close();
                return;
            }
            if (machineView != null && machineView.IsOpen)
            {
                if (interactor != null) interactor.SetMachineOpen(false, null);
                else machineView.Close();
                return;
            }
            if (inventoryPanel != null && inventoryPanel.IsOpen)
            {
                if (interactor != null) interactor.SetInventoryOpen(false);
                else inventoryPanel.Close();
                return;
            }

            if (IsOpen) Close();
            else Open();
        }

        /// <summary>
        /// 메뉴를 연다. 다른 모달이 열려 있으면 열리지 않는다(UiGate.TryOpen) — ESC 는 HandleEscape 가
        /// 먼저 그것을 닫으므로 실제 플레이에서는 늘 열린다. 열렸으면 true.
        /// </summary>
        public bool Open()
        {
            if (view == null || restarting) return false;
            if (gate != null)
            {
                if (!gate.TryOpen(view)) return false;
                view.ShowStatus("");
                RefreshLoadButton();
                return true;
            }
            view.ShowStatus("");
            view.Open();
            RefreshLoadButton();
            SetPausedFallback(true);
            return true;
        }

        public void Close()
        {
            if (view == null) return;
            if (gate != null) { gate.Close(view); return; }
            view.Close();
            SetPausedFallback(false);
        }

        /// <summary>게이트를 안 물려준 테스트 대비 (예전 동작 그대로). 커서·조작·시간의 주인은 UiGate 다.</summary>
        void SetPausedFallback(bool paused)
        {
            Cursor.lockState = paused ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = paused;
            if (controller != null) controller.enabled = !paused;
            if (miner != null) miner.enabled = !paused;
            if (panning != null) panning.enabled = !paused;
            if (clock != null) clock.enabled = !paused;
        }

        // --- 저장 / 불러오기 ---

        void RefreshLoadButton() => view?.SetLoadAvailable(SaveSystem.Exists(savePath) || SaveSystem.Exists(SaveSystem.BackupPath(savePath)));

        SaveReport SaveCurrent()
        {
            if (saveBlocked || restarting)
                return new SaveReport { Path = savePath ?? SaveSystem.DefaultPath, Message = saveBlockReason ?? "새 게임을 여는 중에는 저장할 수 없다" };

            return SaveSystem.Save(world, player, controller, inventory, finances, pickaxes, clock,
                                   savePath, cart, yard, hotbar, vehicles);
        }

        public SaveReport DoSave()
        {
            var report = SaveCurrent();
            if (view != null)
            {
                view.ShowStatus(report.Ok
                    ? $"저장했다 — 바뀐 표본 {report.ChangedSamples:N0}개" +
                      (report.ChangedMaterialSamples > 0 ? $", 바뀐 재질 표본 {report.ChangedMaterialSamples:N0}개" : "") +
                      $", {report.Bytes / 1024f:0.0} KB"
                    : report.Message);
                RefreshLoadButton();
            }
            return report;
        }

        LoadReport LoadFrom(string path) => SaveSystem.Load(world, player, controller, inventory, finances, pickaxes, clock,
                                                           path, cart, yard, hotbar, vehicles, AfterLoad);

        LoadReport LoadCurrent(bool onStartup = false)
        {
            var report = LoadFrom(savePath);
            if (report.Ok)
            {
                saveBlocked = false;
                saveBlockReason = null;
                return report;
            }

            var restoreFailure = report;
            bool hasPrimary = report.Status != LoadStatus.NoFile;
            string backupPath = SaveSystem.BackupPath(savePath);
            bool hasRejectedBackup = false;
            if (report.Status == LoadStatus.Corrupt || !hasPrimary)
            {
                var backup = LoadFrom(backupPath);
                if (backup.Ok)
                {
                    saveBlocked = hasPrimary && !SaveSystem.TryArchive(savePath, "rejected", out _);
                    saveBlockReason = saveBlocked ? "손상된 본 파일을 보존할 때까지 저장할 수 없다" : null;
                    backup.Message = saveBlocked
                        ? "백업(.bak)에서 복원했다. 본 파일 보존 실패로 저장을 중지했다"
                        : "백업(.bak)에서 복원했다";
                    hud?.ShowSaveNotice(backup.Message);
                    return backup;
                }
                hasRejectedBackup = backup.Status != LoadStatus.NoFile;
                if (backup.RestoreFailed) restoreFailure = backup;
                if (!hasPrimary && hasRejectedBackup) report = backup;
            }

            if (hasPrimary || hasRejectedBackup)
            {
                bool primaryPreserved = !hasPrimary || SaveSystem.TryArchive(savePath, "rejected", out _);
                bool preserveBackup = hasRejectedBackup || report.Status == LoadStatus.VersionMismatch;
                bool backupPreserved = !preserveBackup || SaveSystem.TryArchive(backupPath, "rejected", out _);
                bool resetIncomplete = restoreFailure.RestoreFailed && !restoreFailure.ResetToNewGame;
                saveBlocked = !primaryPreserved || !backupPreserved || resetIncomplete;
                saveBlockReason = resetIncomplete ? "초기화를 끝내지 못했다. 새 게임을 시작할 때까지 저장을 중지했다"
                    : saveBlocked ? "파일 보존 실패로 저장을 중지했다" : null;
                string outcome = saveBlockReason ?? (onStartup || restoreFailure.RestoreFailed
                    ? "파일을 보존하고 새 게임으로 시작했다" : "읽지 못한 파일을 보존했다. 현재 게임을 계속할 수 있다");
                if (restoreFailure.RestoreFailed) report = restoreFailure;
                report.Message = $"{report.Message}\n{outcome}";
                hud?.ShowSaveNotice(report.Message);
            }
            return report;
        }

        public LoadReport DoLoad()
        {
            var report = LoadCurrent();

            if (report.Ok)
            {
                if (view != null)
                    view.ShowStatus($"{report.Message} — 되돌린 표본 {report.RestoredSamples:N0}개" +
                                    (report.RestoredMaterialSamples > 0 ? $", 되돌린 재질 표본 {report.RestoredMaterialSamples:N0}개" : ""));
            }
            else if (view != null)
            {
                view.ShowStatus(report.Message);
            }
            RefreshLoadButton();
            return report;
        }

        void StartNewGame()
        {
            if (restarting || view == null || !view.IsConfirmingNewGame) return;
            view.ShowNewGameConfirmation(false);
            if (ReloadScene == null)
            {
                view.ShowStatus("이 씬을 다시 열 수 없다");
                return;
            }
            // 백업부터 보존해야 이전 씬을 다시 켜도 거기서 복원되지 않는다.
            if (!SaveSystem.TryArchive(SaveSystem.BackupPath(savePath), "new-game", out _) ||
                !SaveSystem.TryArchive(savePath, "new-game", out _))
            {
                view.ShowStatus("이전 세이브를 보존하지 못했다. 새 게임을 시작할 수 없다");
                return;
            }

            restarting = true;
            ReloadScene();
        }

        void DoQuit()
        {
            QuitRequested = true;
            Debug.Log("[세이브] 종료 요청");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        /// <summary>SPEC 10장: 게임 내 하루가 끝날 때 자동 저장.</summary>
        void OnDayEnded(int day)
        {
            var report = SaveCurrent();
            if (report.Ok) LastAutoSaveDay = day;
            Debug.Log($"[세이브] 자동 저장 ({(clock != null ? clock.FormatDate() : $"{day}일차")}) — " +
                      $"{(report.Ok ? $"{report.Bytes:N0} 바이트" : report.Message)}");
        }
    }
}
