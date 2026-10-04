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
    /// P 키를 누르면 발밑 5x4x5 = 100칸(1m 칸 = 표본 2x2x2)을 한 프레임에 비우고
    ///  - 굴착 + 메쉬 재생성에 실제로 쓴 CPU 시간
    ///  - 그 프레임의 실제 프레임타임 (다음 프레임에 읽어야 정확하다)
    ///  - 직전 60프레임 평균 프레임타임 (비교 기준)
    /// 을 로그로 남긴다.
    /// </summary>
    public class MiningPerformanceProbe : MonoBehaviour
    {
        public VoxelWorld world;
        public Camera cam;

        [Tooltip("한 번에 비울 1m 칸 수. SPEC 검증 기준은 100칸(옛 100블록).")]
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
            removedLastRun = ClearSolidCells(world, min, blockCount);
            world.FlushDirtyChunks();
            sw.Stop();

            digMilliseconds = sw.Elapsed.TotalMilliseconds;
            rebuiltChunksLastRun = world.LastRebuiltChunkCount;
            measuring = true;
        }

        /// <summary>
        /// min 에서 아래로 5x5 층씩 내려가며 고체인 1m 칸 blockCount 개를 비운다 — 칸 하나 = 표본 2x2x2 의 밀도를 0 으로. 메쉬 재생성은 호출한 쪽 몫이다.
        /// 고체 판정은 칸 표본의 평균 밀도가 Iso 이상인가(매끈한 표면 칸은 반쯤 찬 칸일 수 있다) — 성능 측정용이라 정확한 부피는 필요 없다.
        /// 지형을 깎는 게임 경로(TerrainCarver)가 아니라 측정기가 한 프레임에 칸 100개를 지우는 일을 흉내 내는 것이다.
        /// </summary>
        static int ClearSolidCells(VoxelWorld w, Vector3Int min, int blockCount, int width = 5, int depth = 5)
        {
            const int n = WorldSettings.SamplesPerMeter;
            const int cellSamples = n * n * n;
            var density = w.Field.Density;

            int layers = Mathf.CeilToInt(blockCount / (float)(width * depth));
            int removed = 0;
            for (int y = 0; y < layers && removed < blockCount; y++)
            for (int z = 0; z < depth && removed < blockCount; z++)
            for (int x = 0; x < width && removed < blockCount; x++)
            {
                int cx = min.x + x, cy = min.y - y, cz = min.z + z;
                if (!WorldSettings.InBounds(cx, cy, cz)) continue;

                int i0 = cx * n, j0 = (cy - WorldSettings.MinY) * n, k0 = cz * n;
                long sum = 0;
                for (int k = 0; k < n; k++)
                for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                    sum += density[DensityField.Index(i0 + i, j0 + j, k0 + k)];
                if (sum < (long)DensityScale.Iso * cellSamples) continue;

                for (int k = 0; k < n; k++)
                for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                    density[DensityField.Index(i0 + i, j0 + j, k0 + k)] = 0;
                w.MarkDirtyRange(i0, j0, k0, i0 + n - 1, j0 + n - 1, k0 + n - 1);
                removed++;
            }
            return removed;
        }
    }
}
