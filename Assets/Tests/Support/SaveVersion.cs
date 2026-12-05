using ProjectMine.Save;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 테스트가 "지금 세이브 버전" 을 말하는 유일한 자리. 테스트 곳곳에 14 같은 리터럴을 두면 버전을 올릴 때마다
    /// 여러 파일을 고쳐야 하고 병합 순서에 따라 서로 어긋난다 — 그래서 production 의 <see cref="SaveFormat.CurrentVersion"/> 을 읽는다.
    /// (고정 리터럴이 아니다: 버전이 15 로 올라도 이 값이 따라간다.)
    /// </summary>
    public static class SaveVersion
    {
        /// <summary>현재 세이브 형식 버전 — <see cref="SaveFormat.CurrentVersion"/> 과 같다.</summary>
        public static int Expected => SaveFormat.CurrentVersion;

        /// <summary>B-1 밀도 지형(terrainDelta)이 들어온 버전. 이보다 작은 파일은 블록 지형 세이브다. 현재 버전이 이 아래로 내려가면 안 된다(하한 점검용).</summary>
        public const int DensityTerrain = 14;

        /// <summary>언로더 배열(MachineSave.unloaders)이 들어온 버전. 현재 버전의 하한 점검용.</summary>
        public const int UnloaderField = 13;

        /// <summary>재질 델타(materialDelta)·치트 광맥 표(veinOverrides)가 들어온 버전. 현재 버전의 하한 점검용.</summary>
        public const int MaterialDelta = 15;

        /// <summary>입구 확장 단계(SaveFile.entranceStage)가 들어온 버전. 현재 버전의 하한 점검용 (차량 배열은 같은 16 에 얹힌다).</summary>
        public const int EntranceStage = 16;

        /// <summary>설치된 차량 배열(SaveFile.vehicles)이 들어온 버전. 입구 단계와 같은 16 에 얹혔다 — 현재 버전의 하한 점검용.</summary>
        public const int Vehicles = 16;

        public const int VehicleRecovery = 17;
        public const int VehicleCameraDistance = 18;
        public const int VehicleFirstPerson = 19;
    }
}
