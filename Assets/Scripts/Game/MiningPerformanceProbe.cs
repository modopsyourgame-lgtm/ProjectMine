using System.Diagnostics;
using ProjectMine.Voxel;
using UnityEngine;
using UnityEngine.InputSystem;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Game
{
    /// <summary>
    /// SPEC 8장 검증 기준 1번 "대형 굴착(한 번에 100블록 이상 파괴) 시 프레임 유지되는가" 측정기.
    ///
    /// P 키를 누르면 발밑 5x4x5 = 100블록을 한 프레임에 지우고
    ///  - 굴착 + 메쉬 재생성에 실제로 쓴 CPU 시간
    ///  - 그 프레임의 실제 프레임타임 (다음 프레임에 읽어야 정확하다)
    ///  - 직전 60프레임 평균 프레임타임 (비교 기준)
    /// 을 로그로 남긴다.
    /// </summary>
    public class MiningPerformanceProbe : MonoBehaviour
    {
        public VoxelWorld world;
        public Camera cam;

        [Tooltip("한 번에 지울 블록 수. SPEC 검증 기준은 100블록.")]
        public int blockCount = 100;

        public Key triggerKey = Key.P;

        const int BaselineWindow = 60;
        readonly float[] baseline = new float[BaselineWindow];
        int baselineIndex;
        int baselineFilled;

        bool measuring;
        int removedLastRun;
        int rebuiltChunksLastRun;
        double digMilliseconds;

        void Update()
        {
            if (measuring)
            {
                // 이 시점의 unscaledDeltaTime 이 굴착이 일어난 프레임의 실제 소요 시간이다.
                float spikeMs = Time.unscaledDeltaTime * 1000f;
                Debug.Log(
                    $"[Perf] 100블록 굴착 결과 | 제거 {removedLastRun}블록, 재생성 청크 {rebuiltChunksLastRun}개\n" +
                    $"        굴착+메쉬재생성 CPU 시간 = {digMilliseconds:0.00} ms\n" +
                    $"        해당 프레임 프레임타임   = {spikeMs:0.00} ms ({(spikeMs > 0f ? 1000f / spikeMs : 0f):0} FPS 환산)\n" +
                    $"        직전 {baselineFilled}프레임 평균     = {BaselineAverageMs():0.00} ms ({(BaselineAverageMs() > 0f ? 1000f / BaselineAverageMs() : 0f):0} FPS 환산)");
                measuring = false;
            }
            else
            {
                RecordBaseline(Time.unscaledDeltaTime);
            }

            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard[triggerKey].wasPressedThisFrame) RunProbe();
        }

        void RecordBaseline(float dt)
        {
            baseline[baselineIndex] = dt * 1000f;
            baselineIndex = (baselineIndex + 1) % BaselineWindow;
            if (baselineFilled < BaselineWindow) baselineFilled++;
        }

        float BaselineAverageMs()
        {
            if (baselineFilled == 0) return 0f;
            float sum = 0f;
            for (int i = 0; i < baselineFilled; i++) sum += baseline[i];
            return sum / baselineFilled;
        }

        /// <summary>발밑을 기준으로 100블록을 한 번에 지운다.</summary>
        public void RunProbe()
        {
            if (world == null) return;

            Vector3 p = transform.position;
            var min = new Vector3Int(
                Mathf.FloorToInt(p.x) - 2,
                Mathf.FloorToInt(p.y) - 1,
                Mathf.FloorToInt(p.z) - 2);

            var sw = Stopwatch.StartNew();
            removedLastRun = VoxelEdit.CarveColumn(world, min, blockCount);
            world.FlushDirtyChunks();
            sw.Stop();

            digMilliseconds = sw.Elapsed.TotalMilliseconds;
            rebuiltChunksLastRun = world.LastRebuiltChunkCount;
            measuring = true;
        }
    }
}
