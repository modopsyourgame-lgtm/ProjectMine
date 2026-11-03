using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Player;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ProjectMine.Tests
{
    /// <summary>
    /// **차량 프레임 시간 (3d)** — 진짜 <see cref="GameBootstrap"/> 위에서 설치물 500개를 깔고 ATV 를 **전속으로** 모는 동안의 비용을 잰다.
    ///  - 진짜 Update 경로: 플레이어 컨트롤러·인터랙터·야드·차량 야드·HUD 가 전부 켜진 채, 가상 키보드의 F(탑승) → W(전진)로 몬다 (배치모드엔 키보드가 없다).
    ///    프레임 간격은 Stopwatch 로 잰다 (-nographics 배치모드라 GPU/렌더 비용은 빠져 있다 — CPU 스파이크만 본다).
    ///  - 지면: 지상 평지가 아니라 **광산 지표(복셀 메쉬 콜라이더)**를 달린다 — 재메쉬가 같은 청크 콜라이더를 다시 만드는 가장 나쁜 경우.
    ///  - 재메쉬(깎기 틱)와 겹치는 구간: 20Hz 드릴 깎기 틱(PlayerMiner.CarveTick 과 같은 인자의 TerrainCarver 호출)을 차량 곁 지하에서 돌려 매 틱 청크를 다시 만든다.
    ///    (실제 게임에선 타고 있는 동안 굴착이 막혀 있다 — 이건 "비용이 겹치면 어떻게 되는가" 를 보는 인위적 최악이다.)
    ///  - 잡음 바닥(차량이 서 있는 무작업 프레임)을 같이 재고, 프레임 예산 단언은 최대 3번 시도해 가장 좋은 시도로 본다 (MiningFrameTimeTests 와 같은 방식).
    ///  - 따로 <see cref="VehicleYard.Step"/> 을 직접 불러 Tick CPU(평균·p99·최대·틱당 할당)를 잰다.
    /// </summary>
    public class VehicleFrameTimeTests
    {
        const float Dt = 1f / 60f;
        const float FrameBudgetMs = 16.67f;
        const int WarmupFrames = 60;
        const int BaselineFrames = 300;
        const int DriveFrames = 600;
        const int MaxAttempts = 3;

        // 광산 지표 위 차선: x 6~58 (52m, 전속 약 4.7초), 차선 중심 z = LaneZ.
        const float LaneZ = 12.5f;
        const float LaneStartX = 6f, LaneEndX = 56f;
        const float CarveY = -3.5f, CarveZ = 14.5f;

        GameObject bootstrapGo;
        GameBootstrap b;
        Keyboard keyboard;
        InputSettings.BackgroundBehavior previousBackground;
        InputSettings.EditorInputBehaviorInPlayMode previousEditorBehavior;

        VoxelWorld World => b.World;
        VehicleYard Garage => b.Vehicles;
        Vehicle Atv => Garage.Get(VehicleKind.Atv);

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = Dt;
            bootstrapGo = new GameObject("Bootstrap");
            b = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;
            yield return null;   // 전 컴포넌트의 Start 가 한 번 돈다 — 아무것도 끄지 않는다 (진짜 Update 경로)

            // 배치모드는 앱이 백그라운드라 가상 키보드 이벤트가 버려진다 — InputTestFixture 와 같게 포커스를 무시한다 (끝나면 되돌린다).
            var settings = InputSystem.settings;
            previousBackground = settings.backgroundBehavior;
            previousEditorBehavior = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            keyboard = InputSystem.AddDevice<Keyboard>("VehicleFrameKeyboard");
            keyboard.MakeCurrent();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (keyboard != null)
            {
                InputSystem.RemoveDevice(keyboard);
                var settings = InputSystem.settings;
                settings.backgroundBehavior = previousBackground;
                settings.editorInputBehaviorInPlayMode = previousEditorBehavior;
            }
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        void Hold(params Key[] keys) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));

        static double Percentile(IEnumerable<double> values, double p)
        {
            var s = values.OrderBy(x => x).ToArray();
            if (s.Length == 0) return 0.0;
            return s[Mathf.Clamp(Mathf.CeilToInt((float)(p * s.Length)) - 1, 0, s.Length - 1)];
        }

        // ── 무대 ──

        /// <summary>차선 양옆 2.5m 바깥에 컨베이어 480개(6줄 x 40칸 x 양쪽)와 상자 20개를 깐다 — 진짜 MachineYard.HasObstacleAt 가 매 서브스텝 칸 열 몇 개를 묻는다.</summary>
        int PlaceInstalls()
        {
            var yard = b.Yard;
            int placed = 0;
            for (int x = 8; x < 48; x++)
            {
                for (int z = 15; z <= 20; z++) { yard.Conveyors.Place(new Vector3Int(x, 0, z), ConveyorKind.Straight, Facing.East, true); placed++; }
                for (int z = 4; z <= 9; z++) { yard.Conveyors.Place(new Vector3Int(x, 0, z), ConveyorKind.Straight, Facing.East, true); placed++; }
            }
            b.Inventory.Add(ItemType.StorageBox, 20);
            for (int i = 0; i < 20; i++)
            {
                var box = yard.InstallBox(new Vector3Int(8 + i * 2, 0, 24));
                Assert.IsNotNull(box, $"무대: 상자 {i} 를 광산 지표에 못 놓았다");
                placed++;
            }
            return placed;
        }

        /// <summary>ATV 를 차선 시작에 놓고, 플레이어를 3m 뒤에 세워 가상 키보드 F 로 태운다.</summary>
        IEnumerator BoardAtv() => Board(VehicleKind.Atv);

        /// <summary>kind 차량을 차선 시작에 놓고, 플레이어를 3m 뒤에 세워 가상 키보드 F 로 태운다 (4c: 대형 트럭도 같은 길로).</summary>
        IEnumerator Board(VehicleKind kind)
        {
            ItemType item = ItemDatabase.ItemOf(kind);
            if (b.Inventory.TotalCount(item) == 0) b.Inventory.Add(item, 1);
            Assert.IsTrue(Garage.CanInstall(kind, new Vector3(LaneStartX, 0f, LaneZ), 90f, out string why), $"무대: {VehicleSpec.DisplayName(kind)} 설치 — {why}");
            Assert.IsTrue(Garage.Install(kind, new Vector3(LaneStartX, 0f, LaneZ), 90f));
            for (int i = 0; i < 40; i++) yield return null;   // 안착 (진짜 Update)

            b.PlayerController.transform.position = new Vector3(LaneStartX - 3f, 0.02f, LaneZ);
            b.PlayerController.RestoreLook(90f, 0f);
            Physics.SyncTransforms();
            AimRig.LookAt(b, new Vector3(LaneStartX + 8f, 0f, LaneZ + 4f));
            yield return null;
            Hold(Key.F); yield return null; Hold(); yield return null;
            Assert.IsTrue(b.PlayerController.IsRidingVehicle && Garage.Get(kind).IsRidden, $"가상 키보드 F 가 {VehicleSpec.DisplayName(kind)} 탑승을 못 시켰다");
            b.PlayerController.RestoreLook(90f, 0f);   // 위 Aim 이 시선을 돌려 놓았다 — 차체(90)와 같은 방향을 다시 본다
        }

        /// <summary>차량을 광산 지표 한쪽(주행 차선 밖)에 세워 두고 안착시킨다 — 서 있는 차량은 Tick 을 건너뛰지만 VehicleYard.Step 의 순회·Others 목록에는 든다.</summary>
        IEnumerator Park(VehicleKind kind, Vector3 point, float yaw)
        {
            ItemType item = ItemDatabase.ItemOf(kind);
            if (b.Inventory.TotalCount(item) == 0) b.Inventory.Add(item, 1);
            Assert.IsTrue(Garage.CanInstall(kind, point, yaw, out string why), $"무대: 정지 {VehicleSpec.DisplayName(kind)} 설치 — {why}");
            Assert.IsTrue(Garage.Install(kind, point, yaw));
            for (int i = 0; i < 40; i++) yield return null;
            Assert.IsTrue(Garage.Get(kind).Controller.isGrounded, $"무대: 정지 {VehicleSpec.DisplayName(kind)} 가 안착하지 않았다");
        }

        // ── 달리기 ──

        sealed class Sample
        {
            public double Ms;
            public bool Carved;
            public int Rebuilt;
        }

        sealed class Run
        {
            public readonly List<Sample> Samples = new List<Sample>();
            public double StepAvgUs, StepP99Us, StepMaxUs, StepAllocBytes, FrameAllocBytes;
            public int Carves, Reseats, GcGen0;
            /// <summary>달린 차량의 모터가 이 구간에서 던진 설치물 점유 질의 수 — 설치물 500개 옆을 달렸다는 증거 (0 이면 질의가 안 돌았다).</summary>
            public long ObstacleQueries;
            public float MaxSpeed;
            public int BlockedFrames;
            public List<double> All => Samples.Select(s => s.Ms).ToList();
            public List<double> CarveFrames => Samples.Where(s => s.Carved).Select(s => s.Ms).ToList();
            public double P95 => Percentile(All, 0.95);
            public double CarveP95 => CarveFrames.Count > 0 ? Percentile(CarveFrames, 0.95) : 0.0;
        }

        readonly TerrainCarver carver = new TerrainCarver();
        readonly CarveResult carved = new CarveResult();

        /// <summary>
        /// frames 프레임 동안 W 를 쥐고 달린다 (진짜 Update 경로). 차선 끝에 닿으면 시작으로 되돌린다. withCarve 면 3프레임마다 차량 앞 지하에서 드릴 깎기 틱(20Hz) 하나 —
        /// 깎는 자리는 차선과 같은 청크의 2m 아래 옆이라 매 틱 그 청크(지표 콜라이더 포함)를 다시 만든다. manualStep 이면 VehicleYard.Update 를 끄고 Step 을 직접 불러 Tick CPU 를 잰다.
        /// </summary>
        IEnumerator RunOnce(Run run, int frames, bool drive, bool withCarve, bool manualStep, Vehicle driven = null)
        {
            var v = driven != null ? driven : Atv;
            float skin = VehicleSpec.SkinWidth(v.Kind);
            Garage.enabled = !manualStep;
            v.Seat(new Vector3(LaneStartX, skin, LaneZ), 90f);
            b.Miner.pickaxe = PickaxeTier.Drill;
            float work = b.Miner.CarveSpeed * (1f / 20f);   // PlayerMiner.CarveTick 의 baseWork (CarveSpeed x 틱 간격)
            if (drive) Hold(Key.W); else Hold();
            for (int i = 0; i < WarmupFrames; i++)
            {
                if (manualStep) Garage.Step(Time.deltaTime);
                yield return null;
            }

            var stepTimes = manualStep ? new List<double>(frames) : null;
            long stepAlloc = 0;
            double freq = Stopwatch.Frequency / 1e6;
            long gcBytes0 = GC.GetAllocatedBytesForCurrentThread();
            int gc0 = GC.CollectionCount(0);
            long last = Stopwatch.GetTimestamp();
            int rebuilt0 = World.TotalRebuiltChunks;
            long queries0 = v.Motor.ObstacleQueries;
            for (int f = 0; f < frames; f++)
            {
                if (drive && v.Foot.x > LaneEndX)
                {
                    v.Seat(new Vector3(LaneStartX, skin, LaneZ), 90f);
                    run.Reseats++;
                }
                bool carvedNow = false;
                if (withCarve && f % 3 == 0)
                {
                    float cx = Mathf.Clamp(v.Foot.x + 4f, LaneStartX + 2f, LaneEndX + 2f);
                    carver.Carve(World, new Vector3(cx, CarveY, CarveZ), 1.6f, work, PickaxeTier.Drill, null, null, carved);
                    run.Carves++;
                    carvedNow = true;
                }
                if (manualStep)
                {
                    long a0 = GC.GetAllocatedBytesForCurrentThread();
                    long t0 = Stopwatch.GetTimestamp();
                    Garage.Step(Time.deltaTime);
                    stepTimes.Add((Stopwatch.GetTimestamp() - t0) / freq);
                    stepAlloc += GC.GetAllocatedBytesForCurrentThread() - a0;
                }
                run.MaxSpeed = Mathf.Max(run.MaxSpeed, Mathf.Abs(v.Speed));
                if (v.Blocked) run.BlockedFrames++;
                int before = World.TotalRebuiltChunks;
                yield return null;   // 이 사이에 VoxelWorld.LateUpdate 가 더러운 청크를 다시 만든다
                long now = Stopwatch.GetTimestamp();
                run.Samples.Add(new Sample { Ms = (now - last) * 1000.0 / Stopwatch.Frequency, Carved = carvedNow, Rebuilt = World.TotalRebuiltChunks - before });
                last = now;
            }
            run.GcGen0 = GC.CollectionCount(0) - gc0;
            run.ObstacleQueries = v.Motor.ObstacleQueries - queries0;
            if (manualStep && stepTimes.Count > 0)
            {
                run.StepAllocBytes = stepAlloc / (double)frames;
                run.FrameAllocBytes = (GC.GetAllocatedBytesForCurrentThread() - gcBytes0) / (double)frames;   // 프레임 전체(HUD·인터랙터·깎기 포함)라 참고용이다
                stepTimes.Sort();
                run.StepAvgUs = stepTimes.Average();
                run.StepP99Us = stepTimes[(int)(stepTimes.Count * 0.99)];
                run.StepMaxUs = stepTimes[stepTimes.Count - 1];
            }
            Hold();
            Garage.enabled = true;
            yield return null;
        }

        IEnumerator IdleBaseline(List<double> into)
        {
            long last = Stopwatch.GetTimestamp();
            for (int f = 0; f < BaselineFrames; f++)
            {
                yield return null;
                long now = Stopwatch.GetTimestamp();
                into.Add((now - last) * 1000.0 / Stopwatch.Frequency);
                last = now;
            }
        }

        string Describe(string label, Run r, IList<double> baseline = null)
        {
            var all = r.All;
            var sb = new StringBuilder();
            sb.AppendLine($"        {label}: {all.Count}프레임  평균 {all.Average():0.00}  p50 {Percentile(all, 0.5):0.00}  p95 {r.P95:0.00}  p99 {Percentile(all, 0.99):0.00}  최악 {all.Max():0.00} ms  (예산 {FrameBudgetMs} ms), 최고 속도 {r.MaxSpeed:0.0} m/s, 차선 끝 되돌림 {r.Reseats}회, 막힘 플래그 {r.BlockedFrames}프레임, 설치물 점유 질의 {r.ObstacleQueries:N0}건 ({(all.Count > 0 ? r.ObstacleQueries / (double)all.Count : 0.0):0.0}건/프레임), GC(gen0) {r.GcGen0}회");
            if (r.Carves > 0)
            {
                var cf = r.CarveFrames;
                var other = r.Samples.Where(s => !s.Carved).Select(s => s.Ms).ToList();
                sb.AppendLine($"          깎기 틱 {r.Carves}번이 돈 프레임 평균 {cf.Average():0.00}  p95 {r.CarveP95:0.00}  최악 {cf.Max():0.00} ms / 틱 없는 프레임 평균 {(other.Count > 0 ? other.Average() : 0.0):0.00} ms; 다시 만든 청크: 틱 프레임당 평균 {r.Samples.Where(s => s.Carved).Average(s => (double)s.Rebuilt):0.0} · 최대 {r.Samples.Max(s => s.Rebuilt)}");
            }
            if (r.StepAvgUs > 0.0)
                sb.AppendLine($"          VehicleYard.Step CPU(직접 호출): 평균 {r.StepAvgUs:0.0}µs / p99 {r.StepP99Us:0.0}µs / 최대 {r.StepMaxUs:0.0}µs, Step 한 번당 할당 {r.StepAllocBytes:0.0}B; 프레임 전체 할당 평균 {r.FrameAllocBytes:0}B/프레임 (HUD·인터랙터·깎기 포함, 참고)");
            if (baseline != null)
                sb.AppendLine($"          잡음 바닥(차량이 서 있는 무작업 {BaselineFrames}프레임): 평균 {baseline.Average():0.00}  p95 {Percentile(baseline, 0.95):0.00}  p99 {Percentile(baseline, 0.99):0.00}  최악 {baseline.Max():0.00} ms");
            return sb.ToString();
        }

        [UnityTest]
        public IEnumerator 설치물_500개_옆을_ATV_전속으로_모는_동안_실제_프레임_p95가_예산_안이다_재메쉬와_겹쳐도()
        {
            yield return FrameScenario(VehicleKind.Atv, parked: false);
        }

        /// <summary>
        /// 4c — 가장 무거운 경우: **대형 트럭**(반지름 1.225 캡슐 — 점유 질의 칸 열이 ATV 보다 넓다)을 전속으로 몰고, 곁에 **정지한 차량 둘**(ATV·소형 트럭)이 서 있다.
        /// 정지 차량은 Tick 을 건너뛰지만 VehicleYard.Step 의 순회와 모터의 차량끼리 밀어내기 목록(Others)에는 든다.
        /// </summary>
        [UnityTest]
        public IEnumerator 설치물_500개_옆을_대형_트럭_전속으로_모는_동안_정지_차량_둘이_있어도_실제_프레임_p95가_예산_안이다_재메쉬와_겹쳐도()
        {
            yield return FrameScenario(VehicleKind.LargeTruck, parked: true);
        }

        IEnumerator FrameScenario(VehicleKind kind, bool parked)
        {
            string who = VehicleSpec.DisplayName(kind);
            int installs = PlaceInstalls();
            Assert.AreEqual(500, installs, "무대: 설치물 500개");
            Assert.AreEqual(500, b.Yard.Conveyors.Count + b.Yard.BoxCount);
            if (parked)
            {
                // 주행 차선(z 12.5)과 컨베이어 줄(z 4~9, 15~20)·상자 줄(z 24) 밖, 서로 6m 이상 떨어진 자리
                yield return Park(VehicleKind.Atv, new Vector3(30f, 0f, 30f), 0f);
                yield return Park(VehicleKind.SmallTruck, new Vector3(30f, 0f, 38f), 90f);
            }
            World.FlushDirtyChunks();
            yield return Board(kind);
            var driven = Garage.Get(kind);

            var baseline = new List<double>();
            yield return IdleBaseline(baseline);

            // ── A. 전속 주행만 (재메쉬 없음) ──
            // 정지 차량의 Tick 횟수 — 지형이 안 바뀌는 A 구간엔 한 번도 안 늘어야 한다 (서 있는 차량은 건너뛴다; 지형이 바뀌면(깎기 틱 = B·C) 4프레임씩 깨어난다).
            int parkedTicksBefore = parked ? Garage.Get(VehicleKind.Atv).TickCount + Garage.Get(VehicleKind.SmallTruck).TickCount : 0;
            Run bestDrive = null;
            var attemptsDrive = new StringBuilder();
            for (int attempt = 1; attempt <= MaxAttempts; attempt++)
            {
                var run = new Run();
                yield return RunOnce(run, DriveFrames, drive: true, withCarve: false, manualStep: false, driven);
                attemptsDrive.Append($"#{attempt}: p95 {run.P95:0.00} / 최악 {run.All.Max():0.0} ms   ");
                if (bestDrive == null || run.P95 < bestDrive.P95) bestDrive = run;
                if (run.P95 < FrameBudgetMs) break;
            }
            int parkedTicksInA = parked ? Garage.Get(VehicleKind.Atv).TickCount + Garage.Get(VehicleKind.SmallTruck).TickCount - parkedTicksBefore : 0;

            // ── B. 전속 주행 + 20Hz 깎기 틱(재메쉬)이 겹침 ──
            Run bestCarve = null;
            var attemptsCarve = new StringBuilder();
            for (int attempt = 1; attempt <= MaxAttempts; attempt++)
            {
                var run = new Run();
                yield return RunOnce(run, DriveFrames, drive: true, withCarve: true, manualStep: false, driven);
                attemptsCarve.Append($"#{attempt}: p95 {run.P95:0.00} / 깎기 프레임 p95 {run.CarveP95:0.00} / 최악 {run.All.Max():0.0} ms   ");
                if (bestCarve == null || run.CarveP95 < bestCarve.CarveP95) bestCarve = run;
                if (run.P95 < FrameBudgetMs && run.CarveP95 < FrameBudgetMs) break;
            }

            // ── C. 같은 조건에서 Step 을 직접 불러 CPU 를 잰다 ──
            var cpu = new Run();
            yield return RunOnce(cpu, DriveFrames, drive: true, withCarve: true, manualStep: true, driven);

            string others = parked ? $", 정지 차량 둘(ATV (30,0,30) · 소형 트럭 (30,0,38))" : "";
            var sb = new StringBuilder($"[검증] 차량 프레임 시간 — 진짜 GameBootstrap(Update 경로 전부 켬), 설치물 {installs}개(컨베이어 {b.Yard.Conveyors.Count} + 상자 {b.Yard.BoxCount}), 광산 지표 차선 x {LaneStartX:0}~{LaneEndX:0}, {who} 탑승 + 가상 키보드 W{others}, 60fps 고정(-nographics: GPU 제외)\n");
            sb.Append(Describe("A 전속 주행만", bestDrive, baseline));
            sb.AppendLine($"          시도: {attemptsDrive}");
            sb.Append(Describe("B 전속 주행 + 20Hz 깎기 틱(재메쉬 겹침)", bestCarve));
            sb.AppendLine($"          시도: {attemptsCarve}");
            sb.Append(Describe("C Step 직접 호출(같은 조건)", cpu));
            if (parked)
                foreach (var other in new[] { VehicleKind.Atv, VehicleKind.SmallTruck })
                    sb.AppendLine($"          정지 차량 {VehicleSpec.DisplayName(other)}: 발 {Garage.Get(other).Foot:0.00} 접지 {Garage.Get(other).Controller.isGrounded} 속도 {Garage.Get(other).Speed:0.00} Tick 총 {Garage.Get(other).TickCount}회");
            if (parked)
                sb.AppendLine($"          정지 차량 둘의 Tick: 지형이 안 바뀌는 A 구간({bestDrive.Samples.Count}프레임) 동안 합계 {parkedTicksInA}회 증가 (서 있으면 건너뛴다) / 깎기 틱이 지형을 바꾸는 B·C 구간엔 바뀔 때마다 {Vehicle.RestFrames}프레임씩 깨어나 재안착한다");
            Debug.Log(sb.ToString());

            Assert.Greater(bestDrive.MaxSpeed, VehicleSpec.MaxSpeed(kind) - 0.5f, "A: 전속으로 달리지 않았다 — 무대 문제");
            Assert.Greater(bestDrive.ObstacleQueries, 0L, "A: 설치물 점유 질의가 한 번도 안 돌았다 — 500개 옆을 달린 게 아니다");
            Assert.Greater(cpu.ObstacleQueries, 0L, "C: 설치물 점유 질의가 한 번도 안 돌았다");
            if (parked) Assert.LessOrEqual(parkedTicksInA, 2 * Vehicle.RestFrames, "A: 지형이 안 바뀌는 구간에서 정지 차량이 계속 Tick 을 돈다 (서 있는 차량은 건너뛰어야 한다)");
            Assert.Greater(bestCarve.Carves, DriveFrames / 3 - 2, "B: 깎기 틱이 안 돌았다");
            Assert.Greater(bestCarve.Samples.Where(s => s.Carved).Max(s => s.Rebuilt), 0, "B: 깎기 틱이 청크를 다시 만들지 않았다 — 겹침이 아니다");
            Assert.Less(bestDrive.P95, FrameBudgetMs, $"A: 95% 프레임이 60fps 예산을 넘는다 (시도 {MaxAttempts}번 중 가장 좋은 것)");
            Assert.Less(bestCarve.P95, FrameBudgetMs, $"B: 95% 프레임이 60fps 예산을 넘는다 (시도 {MaxAttempts}번 중 가장 좋은 것)");
            Assert.Less(bestCarve.CarveP95, FrameBudgetMs, $"B: 깎기 틱이 돈 프레임의 95% 가 예산을 넘는다 (시도 {MaxAttempts}번 중 가장 좋은 것)");
            Assert.Less(cpu.StepAvgUs, 500.0, "C: 평균 Step 비용");
            Assert.LessOrEqual(cpu.StepAllocBytes, 8.0, "C: 달리는 동안 Step 당 할당 (GC 0)");
        }
    }
}
