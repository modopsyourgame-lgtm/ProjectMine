using NUnit.Framework;
using ProjectMine.Save;

namespace ProjectMine.Tests
{
    /// <summary>
    /// <see cref="SaveVersion"/> — 테스트가 세이브 버전을 말하는 유일한 자리. 리터럴(14)이 아니라 production 상수를 읽는 값이라
    /// 버전을 올려도(병합 순서가 어떻든) 테스트 곳곳을 고치지 않는다는 성질만 못 박는다.
    /// </summary>
    public class SaveVersionTests
    {
        [Test]
        public void Expected_는_production_현재_버전을_그대로_읽는다()
        {
            Assert.AreEqual(SaveFormat.CurrentVersion, SaveVersion.Expected);
            Assert.GreaterOrEqual(SaveVersion.Expected, SaveVersion.DensityTerrain, "현재 버전이 B-1 밀도 지형 버전 아래로 내려갈 수 없다");
            Assert.Greater(SaveVersion.DensityTerrain, SaveVersion.UnloaderField);
            Assert.Greater(SaveVersion.MaterialDelta, SaveVersion.DensityTerrain);
            Assert.Greater(SaveVersion.EntranceStage, SaveVersion.MaterialDelta);
            Assert.GreaterOrEqual(SaveVersion.Expected, SaveVersion.EntranceStage, "현재 버전이 입구 단계 버전 아래로 내려갈 수 없다");
            Assert.GreaterOrEqual(SaveVersion.Expected, SaveVersion.Vehicles, "현재 버전이 차량 배열 버전 아래로 내려갈 수 없다");
            Assert.AreEqual(SaveVersion.EntranceStage, SaveVersion.Vehicles, "차량 배열은 입구 단계와 같은 16 에 얹혔다");
        }
    }
}
