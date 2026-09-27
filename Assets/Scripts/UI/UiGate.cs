using System;
using System.Collections.Generic;
using ProjectMine.Economy;
using ProjectMine.Player;
using UnityEngine;

namespace ProjectMine.UI
{
    /// <summary>
    /// **커서와 플레이어 조작의 유일한 주인 — 그리고 모달을 여닫는 유일한 경로.**
    ///
    /// 예전에는 SetShopOpen / SetCartOpen / SetMachineOpen / SetPaused 네 곳이 각자
    /// `Cursor.lockState = open ? None : Locked` 를 무조건 썼다. "닫는다 = 무조건 잠근다" 라
    /// 다른 패널이 아직 열려 있는지 아무도 보지 않았다.
    ///
    /// 실제로 이렇게 얼어붙는다: ESC 메뉴를 연 채 상점을 열고 ESC 를 누르면
    /// 상점만 닫히면서 커서가 다시 잠기고, 메뉴는 떠 있는데 버튼을 누를 수 없다.
    /// TAB 인벤이 모달이 되는 순간 이 조합이 상시 경로가 되므로 먼저 한 곳으로 모은다.
    ///
    /// **카운터를 쓰지 않는다.** "몇 번 열렸나" 를 세면 이미 닫힌 것을 또 닫을 때
    /// (지금 코드에 그런 경로가 여럿 있다) 카운트가 깎여 살아 있는 모달의 몫까지 먹는다.
    /// 열려 있는 뷰에게 매번 직접 물어보면 몇 번을 불러도 결과가 같다.
    ///
    /// **모달은 한 번에 하나다.** <see cref="TryOpen"/> 은 다른 모달이 열려 있으면 열지 않는다.
    /// 그래서 여닫기 자체도 여기로 모았다 — 인터랙터의 SetShopOpen/SetCartOpen/SetMachineOpen/SetInventoryOpen 과
    /// PauseMenuController.Open/Close 가 전부 TryOpen/Close 를 거친다. 예전엔 셋이 뷰를 직접 여닫고
    /// Refresh 만 불러서, 인벤 위에 상점이 열리거나 ESC 메뉴 위에 인벤이 열렸다.
    /// </summary>
    public class UiGate : MonoBehaviour
    {
        public FirstPersonController controller;
        public PlayerMiner miner;
        public GoldPanning panning;
        public GameClock clock;
        public HudView hud;

        readonly List<IModalView> views = new List<IModalView>();
        readonly List<IModalView> timePausers = new List<IModalView>();

        /// <summary>
        /// 모달 뷰를 등록한다. 등록된 뷰가 열려 있는 동안 AnyOpen 이 참이 되고, 다른 뷰는 <see cref="TryOpen"/> 으로
        /// 열리지 않는다. <paramref name="pausesTime"/> 이면 열린 동안 게임 시계도 멈춘다 (ESC 메뉴).
        /// 열림 상태의 원천은 이 목록 하나다 — 델리게이트로 따로 등록하는 길은 없앴다.
        /// </summary>
        public void Register(IModalView view, bool pausesTime = false)
        {
            if (view == null) return;
            if (!views.Contains(view)) views.Add(view);
            if (pausesTime && !timePausers.Contains(view)) timePausers.Add(view);
        }

        /// <summary>등록된 뷰 수. 테스트용.</summary>
        public int RegisteredCount => views.Count;

        /// <summary>모달이 하나라도 열려 있는가.</summary>
        public bool AnyOpen
        {
            get
            {
                for (int i = 0; i < views.Count; i++)
                    if (views[i].IsOpen) return true;
                return false;
            }
        }

        /// <summary>지금 열려 있는 뷰. 없으면 null. 둘이 겹치는 일은 TryOpen 이 막지만, 직접 Open 된 뷰가 있을 수 있어 첫 것을 준다.</summary>
        public IModalView Current
        {
            get
            {
                for (int i = 0; i < views.Count; i++)
                    if (views[i].IsOpen) return views[i];
                return null;
            }
        }

        /// <summary>
        /// 연다. **다른 모달이 열려 있으면 열지 않고 false** — 이미 그 뷰가 열려 있으면 그대로 두고 true.
        /// 등록되지 않은 뷰는 그 자리에서 등록하고 경고를 남긴다 — 경고만 하고 열면 그 뷰가 열린 동안 커서·조작·배타가
        /// 하나도 안 따라온다 (2c 에서 Register 를 빠뜨려도 동작은 맞게, 로그로 드러나게).
        /// </summary>
        public bool TryOpen(IModalView view)
        {
            if (view == null) return false;
            if (!views.Contains(view))
            {
                Debug.LogWarning($"[UI] 게이트에 등록되지 않은 모달을 연다: {view}. GameBootstrap 에서 Gate.Register 해 두는 것이 맞다 — 지금 등록한다.");
                Register(view);
            }
            if (view.IsOpen) { Refresh(); return true; }
            if (AnyOpen) return false;

            view.Open();
            Refresh();
            return true;
        }

        /// <summary>닫는다. 이미 닫혀 있어도 Refresh 는 한다 — 몇 번을 불러도 결과가 같다. 항상 true.</summary>
        public bool Close(IModalView view)
        {
            if (view == null) return false;
            if (view.IsOpen) view.Close();
            Refresh();
            return true;
        }

        /// <summary>게임 시간까지 멈추는 모달(ESC 메뉴)이 열려 있는가.</summary>
        bool TimePaused
        {
            get
            {
                for (int i = 0; i < timePausers.Count; i++)
                    if (timePausers[i].IsOpen) return true;
                return false;
            }
        }

        /// <summary>
        /// 어떤 뷰든 열리거나 닫힌 **직후에** 부른다. 몇 번을 불러도 결과가 같다.
        /// </summary>
        public void Refresh()
        {
            bool blocked = AnyOpen;

            Cursor.lockState = blocked ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = blocked;

            // controller 를 끄면 FirstPersonController.Update 가 안 돌고, 그 안의 HandleCursor
            // (좌클릭으로 커서 재잠금)도 함께 멈춘다. 패널 위에서 클릭해도 커서가 도로 잠기지 않는다.
            if (controller != null) controller.enabled = !blocked;
            if (miner != null) miner.enabled = !blocked;
            if (panning != null) panning.enabled = !blocked;

            if (clock != null) clock.enabled = !TimePaused;

            // 커서가 풀린 화면에 십자가 남아 있으면 "저게 뭐지" 가 된다.
            if (hud != null) hud.SetCrosshairVisible(!blocked);
        }
    }
}
