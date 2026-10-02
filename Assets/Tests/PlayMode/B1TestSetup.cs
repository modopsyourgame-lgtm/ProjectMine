using NUnit.Framework;
using ProjectMine.Player;

namespace ProjectMine.Tests
{
    /// <summary>
    /// B-1: PlayMode 테스트 전체에서 "광산 안 설치 차단"(<see cref="SurfaceInteractor.BlockMineInstalls"/>)을 끄고 돈다.
    ///
    /// 설치물 테스트 수백 개가 광산 안 칸을 레거시 SetBlock 으로 파 놓고 컨베이어·레일·추출기·저장고를 설치하는 무대를 쓴다.
    /// 게임에서는 그 설치가 막혀 있지만(B-2 에서 새 지형에 맞춘다), 테스트에서는 그 무대가 레거시 칸 호환 층 위에서 설치 로직을
    /// 계속 검증하도록 스위치를 끈다 — B-2 가 새 지형에 맞출 때 회귀 안전망으로 남기려는 것이다.
    /// 차단이 실제로 동작하는지는 MineInstallGateTests 가 스위치를 켜고 따로 본다 (그 클래스는 끝에 원래 값으로 되돌린다).
    /// </summary>
    [SetUpFixture]
    public class B1TestSetup
    {
        bool previous;

        [OneTimeSetUp]
        public void DisableMineInstallGate()
        {
            previous = SurfaceInteractor.BlockMineInstalls;
            SurfaceInteractor.BlockMineInstalls = false;
        }

        [OneTimeTearDown]
        public void RestoreMineInstallGate() => SurfaceInteractor.BlockMineInstalls = previous;
    }
}
