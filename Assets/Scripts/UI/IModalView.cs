namespace ProjectMine.UI
{
    /// <summary>
    /// 열리면 커서를 풀고 플레이어 조작을 막는 화면 — 상점·수레·설치물·TAB 인벤·ESC 메뉴.
    /// 여닫기는 <see cref="UiGate"/> 를 거친다 (TryOpen / Close). 뷰 자신은 게이트를 모른다 —
    /// 테스트·캡처가 뷰의 Open/Close 를 직접 불러도 플레이어 조작이 흔들리지 않게.
    /// 2c 의 레버·하역장 UI 도 이걸 구현하고 GameBootstrap 에서 Gate.Register 하면
    /// 배타(한 번에 하나)·커서·조작·크로스헤어·게임 입력 차단이 같이 따라온다.
    /// </summary>
    public interface IModalView
    {
        bool IsOpen { get; }
        void Open();
        void Close();
    }
}
