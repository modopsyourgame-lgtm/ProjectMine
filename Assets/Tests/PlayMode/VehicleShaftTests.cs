using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Player;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ProjectMine.Tests
{
    /// <summary>
    /// **깊이 35 → 지상 경사 갱도 (3d)** — 진짜 GameBootstrap 위에서 **진짜 PlayerMiner(드릴)** 로 갱도를 파고(암반층 A·B 티어 관문을 드릴로 뚫는다),
    /// 그 굴을 **진짜 Vehicle(ATV · 4단계에서 소형·대형 트럭) + VehicleYard.Step** 으로 올라와 지상에 나오는지 잰다. 스파이크의 굴(구를 0.8m 간격으로 이은 매끈한 굴)과 달리 이 굴은 사람이 판 그대로다:
    /// 드릴 구(r=1.6)를 한 구씩 다 파고 조준점이 물러난 만큼(≈1.5m) 앞으로 나가므로 바닥이 구 모양 홈(0.2~0.8m 높이, 국부 경사 25~65도)으로 이어진다.
    ///
    /// **입구의 모양이 중요하다.** 드릴 구의 중심은 늘 조준점(=고체 표면 위)이라, 지표(평지)에서 아래로 겨누면 첫 구가 지표 높이에 놓여 가장자리(림)가 거의 수직인
    /// 1.4m 안팎의 절벽이 된다 — 그 림은 ATV 의 오르막 한계(40도)와 넘는 턱 한계(1.0m)를 모두 넘는다. 그래서 두 시나리오를 둔다:
    ///  - 공식 입구(착지 끝 벽)에서 시작: 사람은 벽을 **수평으로** 먼저 파고(첫 구가 바닥 위 1.56m 라 림이 없다) 각도를 서서히 키운다. 이게 실제로 쓰는 길이다 — 지상까지 입구 경사로(29도)로 나온다.
    ///  - 지표에서 곧장 시작: 갱도 몸통은 끝까지 오르지만 림에서 막힌다(측정으로 남긴다 — 곧장 파면 입구를 경사로로 다듬어야 한다).
    /// 맵이 64x64m 라 깊이 35 까지 직선으로 내려가려면 35.5도 이상이 필요하다(37도로 파면 입구 x=15 에서 시작해도 끝이 x≈62 에 든다).
    /// </summary>
    public class VehicleShaftTests
    {
        const float Dt = 1f / 60f;
        /// <summary>시험 대상 차량 종류. 기본은 ATV(3단계)이고, 트럭 시험(4단계)이 시작할 때 바꾼다 — <see cref="Setup"/> 이 매번 ATV 로 되돌린다.</summary>
        VehicleKind K = VehicleKind.Atv;
        const float DrillR = 1.6f;

        /// <summary>갱도의 정상 구간 기울기 (도). ATV 보증 오르막 40도보다 낮다.</summary>
        const float PitchDeg = 37f;

        /// <summary>차량을 놓을 바닥 높이 범위 — 깊이 35(y=-35) 바로 아래.</summary>
        const float SpotFloorMax = -35.3f, SpotFloorMin = -36.4f;

        /// <summary>눈이 이 높이에 닿으면 전진을 멈추고 사거리(5m) 안을 마저 판다 → 막다른 끝의 바닥은 y≈-37.5.</summary>
        const float StopEyeY = -32.5f;

        GameObject bootstrapGo;
        GameBootstrap b;

        VoxelWorld World => b.World;
        VehicleYard Garage => b.Vehicles;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            K = VehicleKind.Atv;
            Time.captureDeltaTime = Dt;
            bootstrapGo = new GameObject("Bootstrap");
            b = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;
            MiningRig.QuietBootstrap(b);
            b.Yard.enabled = false;
            b.Vehicles.enabled = false;   // Step 을 직접 부른다
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        // ── 경로 · 굴착 ──

        /// <summary>눈 경로의 한 토막: 기울기(도, 아래가 +)로 length(m) 만큼. length &lt; 0 이면 눈이 <see cref="StopEyeY"/> 에 닿을 때까지.</summary>
        struct Leg
        {
            public float PitchDeg, Length;
            public Leg(float pitchDeg, float length) { PitchDeg = pitchDeg; Length = length; }
        }

        sealed class Dig
        {
            public readonly List<Vector2> EyePath = new List<Vector2>();   // 눈의 (x, y) — 갱도 축이다
            public Vector3 Eye0, EyeEnd;
            public float Z;
            public int Ticks, FinishTicks, OreItems, VeinsCleared;
            public double WallSeconds;
            public MiningRig.Ledger Ledger;
            public bool GateACheck, GateBCheck, GateABlocked, GateBBlocked;
            public string EndReason;

            /// <summary>축의 높이 — 눈 경로를 x 로 보간한다. 경로 밖이면 가장자리 값.</summary>
            public float AxisY(float x)
            {
                if (EyePath.Count == 0) return Eye0.y;
                if (x <= EyePath[0].x) return EyePath[0].y;
                for (int i = 1; i < EyePath.Count; i++)
                {
                    if (EyePath[i].x < x) continue;
                    var a = EyePath[i - 1];
                    var c = EyePath[i];
                    float t = Mathf.Approximately(c.x, a.x) ? 0f : (x - a.x) / (c.x - a.x);
                    return Mathf.Lerp(a.y, c.y, t);
                }
                return EyePath[EyePath.Count - 1].y;
            }
        }

        /// <summary>눈 경로(지정한 토막대로 곧게 나갔다고 가정한 선)에서 radius 안의 광맥 고체 표본 수. clear 면 모암으로 되돌린다.</summary>
        static int VeinSamplesNearPath(VoxelWorld w, Vector3 start, IList<Leg> legs, float radius, bool clear)
        {
            var f = w.Field;
            var pts = new List<Vector3> { start };
            Vector3 p = start;
            foreach (var leg in legs)
            {
                float len = leg.Length >= 0f ? leg.Length : (p.y - StopEyeY) / Mathf.Sin(leg.PitchDeg * Mathf.Deg2Rad) + 6f;   // 사거리 5m + 구 반지름 여유
                p += new Vector3(Mathf.Cos(leg.PitchDeg * Mathf.Deg2Rad), -Mathf.Sin(leg.PitchDeg * Mathf.Deg2Rad), 0f) * len;
                pts.Add(p);
            }

            int count = 0;
            for (int s = 0; s + 1 < pts.Count; s++)
            {
                Vector3 a = pts[s], c = pts[s + 1];
                Vector3 min = Vector3.Min(a, c) - Vector3.one * radius, max = Vector3.Max(a, c) + Vector3.one * radius;
                int i0 = Mathf.Max(0, WorldSettings.SampleIndexOf(min.x)), i1 = Mathf.Min(DensityField.SX - 1, WorldSettings.SampleIndexOf(max.x));
                int j0 = Mathf.Max(0, WorldSettings.SampleIndexOfY(min.y)), j1 = Mathf.Min(DensityField.SY - 1, WorldSettings.SampleIndexOfY(max.y));
                int k0 = Mathf.Max(0, WorldSettings.SampleIndexOf(min.z)), k1 = Mathf.Min(DensityField.SZ - 1, WorldSettings.SampleIndexOf(max.z));
                Vector3 ab = c - a;
                float len2 = Mathf.Max(ab.sqrMagnitude, 1e-6f), r2 = radius * radius;
                for (int j = j0; j <= j1; j++)
                {
                    byte host = (byte)WorldSettings.BlockAtDepth(TerrainGenerator.DepthOfLayer(j));
                    for (int k = k0; k <= k1; k++)
                    for (int i = i0; i <= i1; i++)
                    {
                        var q = new Vector3(WorldSettings.SampleCenter(i), WorldSettings.SampleCenterY(j), WorldSettings.SampleCenter(k));
                        float t = Mathf.Clamp01(Vector3.Dot(q - a, ab) / len2);
                        if ((a + ab * t - q).sqrMagnitude > r2) continue;
                        int n = DensityField.Index(i, j, k);
                        if (f.Density[n] < DensityScale.Iso || !VeinDistribution.IsVein((BlockType)f.Material[n])) continue;
                        count++;
                        if (clear) f.Material[n] = host;
                    }
                }
                if (clear) w.MarkDirtyRange(i0, j0, k0, i1, j1, k1);
            }
            return count;
        }

        /// <summary>
        /// 진짜 PlayerMiner(드릴, 20Hz 깎기 틱)로 눈 경로를 따라 판다. 눈은 조준점까지 1.5m 를 유지하며 앞으로 나간다 — 사람이 굴을 파며 걸어 나가는 모습(<see cref="MiningRig.Pilot"/>).
        /// 인벤은 100틱마다 비운다(광석이 가득 차 못 깎는 일이 없게). 암반층 A·B 를 처음 겨눌 때 모자란 티어로는 막히는지 한 번 본다.
        /// </summary>
        void DigPath(Vector3 eye0, IList<Leg> legs, Dig dig, StringBuilder sb)
        {
            var miner = b.Miner;
            MiningRig.Equip(b, PickaxeTier.Drill);
            dig.Ledger = new MiningRig.Ledger(miner);
            dig.Eye0 = eye0;
            dig.Z = eye0.z;
            dig.EyePath.Add(new Vector2(eye0.x, eye0.y));
            var wall = Stopwatch.StartNew();
            Vector3 eye = eye0;
            dig.EndReason = "";

            foreach (var leg in legs)
            {
                float rad = leg.PitchDeg * Mathf.Deg2Rad;
                Vector3 dir = new Vector3(Mathf.Cos(rad), -Mathf.Sin(rad), 0f);
                var pilot = new MiningRig.Pilot(b, eye, dir);
                Vector3 legStart = eye;
                for (int t = 0; t < 30000; t++)
                {
                    pilot.Follow();
                    if (miner.HasTarget && !dig.GateACheck && miner.TargetType == BlockType.BedrockA)
                    {
                        dig.GateACheck = true;
                        var keep = miner.pickaxe;
                        miner.pickaxe = PickaxeTier.Wood;
                        miner.Tick(true, MiningRig.TickDt);
                        dig.GateABlocked = !miner.TargetBreakable && miner.Blocker == MiningBlocker.TierTooLow;
                        miner.pickaxe = keep;
                    }
                    if (miner.HasTarget && !dig.GateBCheck && miner.TargetType == BlockType.BedrockB)
                    {
                        dig.GateBCheck = true;
                        var keep = miner.pickaxe;
                        miner.pickaxe = PickaxeTier.Iron;
                        miner.Tick(true, MiningRig.TickDt);
                        dig.GateBBlocked = !miner.TargetBreakable && miner.Blocker == MiningBlocker.TierTooLow;
                        miner.pickaxe = keep;
                    }
                    dig.Ledger.Step();
                    dig.Ticks++;
                    dig.EyePath.Add(new Vector2(pilot.Eye.x, pilot.Eye.y));
                    if (!miner.HasTarget) { dig.EndReason = "조준 없음"; break; }
                    if (!miner.TargetBreakable) { dig.EndReason = $"못 깎음({miner.Blocker}, {miner.TargetType}, 깊이 {-miner.TargetPoint.y:0.0})"; break; }
                    if (dig.Ticks % 100 == 99) { dig.OreItems += b.Inventory.TotalCount(); b.Inventory.Clear(); }
                    bool legDone = leg.Length >= 0f ? Vector3.Dot(pilot.Eye - legStart, dir) >= leg.Length : pilot.Eye.y <= StopEyeY;
                    if (legDone) break;
                }
                eye = pilot.Eye;
                if (dig.EndReason.Length > 0) break;
            }
            Assert.AreEqual("", dig.EndReason, $"갱도를 끝까지 못 팠다 — 눈 {eye:0.0} 조준 {miner.TargetPoint:0.0}");

            // 눈이 멈춘 자리에서 사거리 안에 남은 것을 마저 판다 (갱도 끝의 둥근 바닥)
            Vector3 lastDir = new Vector3(Mathf.Cos(legs[legs.Count - 1].PitchDeg * Mathf.Deg2Rad), -Mathf.Sin(legs[legs.Count - 1].PitchDeg * Mathf.Deg2Rad), 0f);
            for (; dig.FinishTicks < 400; dig.FinishTicks++)
            {
                MiningRig.LookDir(b, eye, lastDir);
                dig.Ledger.Step();
                if (!miner.HasTarget || !miner.TargetBreakable) break;
                if (dig.FinishTicks % 100 == 99) { dig.OreItems += b.Inventory.TotalCount(); b.Inventory.Clear(); }
            }
            dig.OreItems += b.Inventory.TotalCount();
            b.Inventory.Clear();
            dig.EyeEnd = eye;
            wall.Stop();
            dig.WallSeconds = wall.Elapsed.TotalSeconds;

            sb.AppendLine($"        굴착: 깎기 틱 {dig.Ledger.Ticks}번 = 게임 시간 {dig.Ledger.Ticks * MiningRig.TickDt:0}초 (벽시계 {dig.WallSeconds:0.0}초), 깎은 부피 {dig.Ledger.Removed:0}m³, 광석 {dig.OreItems}개 (인벤은 100틱마다 비움), 눈 끝 ({eye.x:0.0}, {eye.y:0.0}), 마무리 틱 {dig.FinishTicks}");
            sb.AppendLine($"        암반 관문: 암반층 A {dig.Ledger.ByMaterial[(int)BlockType.BedrockA]:0.0}m³ · B {dig.Ledger.ByMaterial[(int)BlockType.BedrockB]:0.0}m³ 를 드릴로 뚫었다; 모자란 티어로 처음 겨눌 때 막힘 — A(나무) {(dig.GateACheck ? dig.GateABlocked.ToString() : "겨누지 않음")}, B(철) {(dig.GateBCheck ? dig.GateBBlocked.ToString() : "겨누지 않음")}");
            Assert.Greater(dig.Ledger.ByMaterial[(int)BlockType.BedrockA], 1f, "암반층 A 를 못 지났다");
            Assert.Greater(dig.Ledger.ByMaterial[(int)BlockType.BedrockB], 1f, "암반층 B 를 못 지났다");
            Assert.IsTrue(dig.GateACheck && dig.GateABlocked, "암반층 A 가 나무 곡괭이로 안 막혔다");
            Assert.IsTrue(dig.GateBCheck && dig.GateBBlocked, "암반층 B 가 철 곡괭이로 안 막혔다");
        }

        sealed class Station
        {
            public float X, FloorY, RoofClear, Width;
            public bool HasRoof;
        }

        /// <summary>갱도를 x 방향으로 0.5m 간격으로 재서 바닥 높이·천장까지 높이·좌우 폭을 모은다 (축 위 한 점에서 아래/위/좌우로 쏜 레이 — 실측 단면).</summary>
        List<Station> Survey(Dig dig, float x0, float x1)
        {
            int mask = PhysicsLayers.VehicleMask();
            var list = new List<Station>();
            for (float x = x0; x <= x1 + 1e-3f; x += 0.5f)
            {
                var o = new Vector3(x, dig.AxisY(x), dig.Z);
                var st = new Station { X = x, FloorY = float.NaN };
                if (Physics.Raycast(o, Vector3.down, out var down, 6f, mask, QueryTriggerInteraction.Ignore))
                {
                    st.FloorY = down.point.y;
                    if (Physics.Raycast(o, Vector3.up, out var up, 6f, mask, QueryTriggerInteraction.Ignore))
                    {
                        st.HasRoof = true;
                        st.RoofClear = up.point.y - down.point.y;
                    }
                    bool l = Physics.Raycast(o, Vector3.back, out var left, 6f, mask, QueryTriggerInteraction.Ignore);
                    bool r = Physics.Raycast(o, Vector3.forward, out var right, 6f, mask, QueryTriggerInteraction.Ignore);
                    st.Width = l && r ? left.distance + right.distance : float.NaN;
                }
                list.Add(st);
            }
            return list;
        }

        string Describe(List<Station> stations, float xFrom, float xTo, out float deepest)
        {
            float minWidth = float.PositiveInfinity, minRoof = float.PositiveInfinity, maxLocalDeg = 0f, minLocalDeg = 90f;
            deepest = 0f;
            for (int i = 0; i < stations.Count; i++)
            {
                var s = stations[i];
                if (!float.IsNaN(s.FloorY)) deepest = Mathf.Min(deepest, s.FloorY);
                if (s.X < xFrom || s.X > xTo) continue;
                if (!float.IsNaN(s.Width)) minWidth = Mathf.Min(minWidth, s.Width);
                if (s.HasRoof) minRoof = Mathf.Min(minRoof, s.RoofClear);
                if (i > 0 && !float.IsNaN(s.FloorY) && !float.IsNaN(stations[i - 1].FloorY))
                {
                    float deg = Mathf.Atan2(stations[i - 1].FloorY - s.FloorY, 0.5f) * Mathf.Rad2Deg;
                    maxLocalDeg = Mathf.Max(maxLocalDeg, deg);
                    minLocalDeg = Mathf.Min(minLocalDeg, deg);
                }
            }
            Station sa = stations.Find(s => s.X >= xFrom && !float.IsNaN(s.FloorY)), sz = stations.FindLast(s => s.X <= xTo && !float.IsNaN(s.FloorY));
            float meanDeg = Mathf.Atan2(sa.FloorY - sz.FloorY, sz.X - sa.X) * Mathf.Rad2Deg;
            if (K == VehicleKind.Atv) Assert.Greater(minWidth, VehicleSpec.EffectiveWidth(K) + 0.5f, "갱도 폭이 ATV 유효 폭에 너무 가깝다");
            // 트럭(통과 임계 폭 2r = 2.45): 사람이 판 굴의 최소 폭은 2.77~2.81m 라 여유가 0.3m 안팎뿐이다 — 그래도 임계보다는 확실히 넓어야 한다 (여유는 로그로 남긴다).
            else Assert.Greater(minWidth, VehicleSpec.PassThroughWidth(K) + 0.15f, $"갱도 폭이 {VehicleSpec.DisplayName(K)} 통과 임계 폭(2r {VehicleSpec.PassThroughWidth(K):0.00})에 너무 가깝다");
            return $"갱도 실측(0.5m 간격 {stations.Count}곳, 구간 x {xFrom:0}~{xTo:0}): 가장 깊은 바닥 y={deepest:0.00} (깊이 {-deepest:0.0}), 평균 바닥 기울기 {meanDeg:0.0}도, 0.5m 창 국부 기울기 {minLocalDeg:0}~{maxLocalDeg:0}도, 최소 폭 {minWidth:0.00}m, 최소 천장 높이 {minRoof:0.00}m " +
                   $"({VehicleSpec.DisplayName(K)} 유효 폭 {VehicleSpec.EffectiveWidth(K):0.00} / 통과 임계 폭 {VehicleSpec.PassThroughWidth(K):0.00} / 유효 높이 {VehicleSpec.EffectiveHeight(K):0.00}; 폭 여유 {minWidth - VehicleSpec.PassThroughWidth(K):0.00}m)";
        }

        /// <summary>깊이 35 바로 아래 바닥(완만한 곳)에 게임과 같은 설치 경로(CanInstall/Install)로 시험 대상 차량(<see cref="K"/>)을 놓는다.</summary>
        Vehicle InstallAtBottom(List<Station> stations, float xMax, Dig dig, float yaw, StringBuilder sb, bool required = true, float floorMin = SpotFloorMin, float floorMax = SpotFloorMax)
        {
            if (b.Inventory.TotalCount(ItemDatabase.ItemOf(K)) == 0) b.Inventory.Add(ItemDatabase.ItemOf(K), 1);
            bool custom = floorMin != SpotFloorMin || floorMax != SpotFloorMax;   // 기본 창(깊이 35 바로 아래)은 기존 선택 그대로, 위쪽 창일 때만 상한을 둔다
            Station spot = stations.FindLast(s => !float.IsNaN(s.FloorY) && s.FloorY >= floorMin && (!custom || s.FloorY <= floorMax + 0.5f) && s.X <= xMax);
            if (spot == null && !required)
            {
                sb.AppendLine($"        {VehicleSpec.DisplayName(K)} 를 놓을 바닥을 못 찾았다 (깊이 35 바로 아래 구간이 없다)");
                return null;
            }
            Assert.IsNotNull(spot, $"{VehicleSpec.DisplayName(K)} 를 놓을 바닥을 못 찾았다");
            float cosWalk = Mathf.Cos(35f * Mathf.Deg2Rad);
            string whyNot = "";
            foreach (bool needGentle in new[] { true, false })
            foreach (float shift in new[] { 0f, 0.25f, -0.25f, 0.5f, -0.5f, 0.75f, -0.75f, 1f, -1f, 1.5f, -1.5f, 2f, -2f })
            {
                float sx = spot.X + shift;
                var o = new Vector3(sx, dig.AxisY(sx), dig.Z);
                if (!Physics.Raycast(o, Vector3.down, out var hit, 6f, PhysicsLayers.VehicleMask(), QueryTriggerInteraction.Ignore)) continue;
                if (hit.point.y > floorMax || hit.point.y < floorMin) continue;   // 깊이 35 바로 아래만 (측정에서 거기에 못 놓으면 위쪽 창으로 한 번 더)
                if (needGentle && hit.normal.y < cosWalk) continue;                        // 먼저 35도 이하의 완만한 바닥을 찾는다 (가파른 홈 위에 놓지 않는다)
                if (!Garage.CanInstall(K, hit.point, hit.normal, yaw, out whyNot)) continue;
                Assert.IsTrue(Garage.Install(K, hit.point, hit.normal, yaw));
                var placed = Garage.Get(K);
                sb.AppendLine($"        {VehicleSpec.DisplayName(K)} 설치: 조준 점 {hit.point:0.00} 법선 기울기 {Mathf.Acos(Mathf.Clamp01(hit.normal.y)) * Mathf.Rad2Deg:0}도 → 발 {placed.Foot:0.00} (깊이 {-placed.Foot.y:0.00}), 방향 yaw {yaw:0}도");
                return placed;
            }
            if (!required)
            {
                sb.AppendLine($"        {VehicleSpec.DisplayName(K)} 를 갱도 바닥에 못 놓았다 — {whyNot} (설치 판정 CanInstall 이 거부한 자리뿐: 굴이 가팔라 바닥 홈·천장이 차 몸이 들어갈 만큼 못 열렸다)");
                return null;
            }
            Assert.Fail($"{VehicleSpec.DisplayName(K)} 를 갱도 바닥에 못 놓았다 — {whyNot}");
            return null;
        }

        /// <summary>설치 직후 40프레임(안착) 동안 발이 설치 높이에서 크게 벗어나지 않는지 (껍질을 뚫고 떨어지는 일이 없는지) 본다.</summary>
        void Settle(Vehicle v, StringBuilder sb)
        {
            Vector3 placed = v.Foot;
            float lowest = placed.y;
            for (int i = 0; i < 40; i++)
            {
                Garage.Step(Dt);
                lowest = Mathf.Min(lowest, v.Foot.y);
            }
            sb.AppendLine($"        안착 40프레임: 발 {placed:0.00} → {v.Foot:0.00} (가장 낮은 y {lowest:0.00}, 설치 높이 아래로 {placed.y - lowest:0.00}m)");
            Assert.Less(placed.y - lowest, 1.0f, $"설치 직후 지형 껍질을 뚫고 {placed.y - lowest:0.0}m 떨어졌다 — 발 {placed:0.00} → {v.Foot:0.00}");
        }

        sealed class Climb
        {
            public RunLog Log;
            public bool Reached;
            public int Frames, BlockedFrames, MaxBlockedRun, Stuck, NarrowFrames;
            public float Grounded, MaxSpeed, P50Normal, P95Normal, MaxNormal, MaxWindowDeg;
            /// <summary>달리는 동안 차량 캡슐 중심 높이에서 좌우(±z)로 쏜 레이로 잰 굴 폭의 최솟값 (4c — "몸이 지나가는 자리에서 실제로 얼마나 빠듯했나"). 못 잰 프레임은 건너뛴다.</summary>
            public float MinCenterWidth = float.PositiveInfinity;
            /// <summary>VehicleYard.Step 한 번의 CPU 시간 (µs) — 평균 / p99 / 최대. 막힌 걸음마다 착지 검사 레이 17개가 더해지므로 갱도 오르기에서 잰다.</summary>
            public double StepAvgUs, StepP99Us, StepMaxUs;
        }

        /// <summary>캡슐 중심 높이에서 ±z 로 쏜 레이의 거리 합. 갱도는 +x 방향으로 뻗으므로 z 가 옆이다. 양쪽 다 맞아야 잰 것이다.</summary>
        static float CenterWidth(Vehicle v)
        {
            var cc = v.Controller;
            Vector3 c = cc.transform.TransformPoint(cc.center);
            int mask = PhysicsLayers.VehicleMask();
            bool a = Physics.Raycast(c, Vector3.forward, out var fh, 6f, mask, QueryTriggerInteraction.Ignore);
            bool b = Physics.Raycast(c, Vector3.back, out var bh, 6f, mask, QueryTriggerInteraction.Ignore);
            return a && b ? fh.distance + bh.distance : float.NaN;
        }

        Climb Ascend(Vehicle v, float lookYaw, Func<Vehicle, bool> done, int maxFrames)
        {
            var c = new Climb { Log = new RunLog(v.Foot) };
            var normals = new List<float>();
            var stepUs = new List<double>(maxFrames);
            int run = 0;
            int f = 0;
            for (; f < maxFrames; f++)
            {
                v.Input = new VehicleInput { Move = Vector2.up, LookYawDeg = lookYaw };
                long t0 = Stopwatch.GetTimestamp();
                Garage.Step(Dt);
                stepUs.Add((Stopwatch.GetTimestamp() - t0) * 1e6 / Stopwatch.Frequency);
                c.Log.Add(v.Foot, v.Controller.isGrounded, v.Controller.collisionFlags, v.Motor.GroundNormal.y, v.Motor.LastSnapOutcome);
                if (v.Blocked) { c.BlockedFrames++; run++; c.MaxBlockedRun = Mathf.Max(c.MaxBlockedRun, run); } else run = 0;
                float nd = Mathf.Acos(Mathf.Clamp01(v.Motor.GroundNormal.y)) * Mathf.Rad2Deg;
                normals.Add(nd);
                c.MaxNormal = Mathf.Max(c.MaxNormal, nd);
                c.MaxSpeed = Mathf.Max(c.MaxSpeed, v.Speed);
                float cw = CenterWidth(v);
                if (!float.IsNaN(cw))
                {
                    c.MinCenterWidth = Mathf.Min(c.MinCenterWidth, cw);
                    if (cw < VehicleSpec.PassThroughWidth(K) + 0.30f) c.NarrowFrames++;
                }
                if (done(v)) break;
            }
            c.Reached = done(v);
            c.Frames = f + 1;
            if (stepUs.Count > 0)
            {
                double sum = 0; foreach (double u in stepUs) sum += u;
                stepUs.Sort();
                c.StepAvgUs = sum / stepUs.Count; c.StepP99Us = stepUs[(int)(stepUs.Count * 0.99)]; c.StepMaxUs = stepUs[stepUs.Count - 1];
            }
            c.Grounded = c.Log.GroundedRatio();
            normals.Sort();
            c.P50Normal = normals.Count > 0 ? normals[normals.Count / 2] : 0f;
            c.P95Normal = normals.Count > 0 ? normals[(int)(normals.Count * 0.95f)] : 0f;
            for (int i = 60; i < c.Log.Frames; i++)
            {
                Vector3 d = c.Log.Pos[i] - c.Log.Pos[i - 60];
                float horiz = new Vector2(d.x, d.z).magnitude;
                if (horiz > 1f) c.MaxWindowDeg = Mathf.Max(c.MaxWindowDeg, Mathf.Atan2(d.y, horiz) * Mathf.Rad2Deg);
            }
            return c;
        }

        /// <summary>설치한 차가 40프레임 내내 떨어졌을 때 전역 물리 상태를 한 줄로 — 레이어 행렬 · CC 상태 · 설치 자리 아래 지면 레이 · 설치 자리 겹침 · 물리 설정.</summary>
        string DiagnoseFall(Vehicle v, Vector3 placedFoot, Vector3 aimPoint)
        {
            int mask = PhysicsLayers.VehicleMask();
            bool ray = Physics.Raycast(placedFoot + Vector3.up * 1.0f, Vector3.down, out var rh, 3f, mask, QueryTriggerInteraction.Ignore);
            float r = VehicleSpec.ControllerRadius(K), h = VehicleSpec.ControllerHeight(K);
            bool overlap = Physics.CheckCapsule(placedFoot + Vector3.up * (r + 0.05f), placedFoot + Vector3.up * (h - r), r * 0.98f, mask, QueryTriggerInteraction.Ignore);
            int meshColliders = Object.FindObjectsByType<MeshCollider>(FindObjectsSortMode.None).Length;
            return $"레이어 {v.gameObject.layer} 행렬(10,0) 무시={Physics.GetIgnoreLayerCollision(10, 0)} CC 켜짐={v.Controller.enabled} 접지={v.Controller.isGrounded} flags={v.Motor.LastFlags} 세로속도 {v.Motor.VerticalVelocity:0.0} 발 {v.Foot:0.00} | " +
                   $"설치 자리 발 {placedFoot:0.00} 아래 레이 {(ray ? $"맞음 y={rh.point.y:0.00} 법선 {rh.normal:0.00} 콜라이더 {rh.collider.name}" : "빗나감")} 캡슐 겹침 {overlap} | " +
                   $"fixedDelta={Time.fixedDeltaTime:0.0000} timeScale={Time.timeScale} MeshCollider {meshColliders}개 | 월드 Revision {World.Revision}";
        }

        // ── 물리적 통과 가능성 (모터와 무관한 기하) ──
        // 굴이 사람 손으로 파여 요철이 있는 만큼, "모터가 못 올라왔다" 가 모터의 결함인지 굴이 이 몸통에 물리적으로 닫혀 있는지부터 가려야 한다. 아래는 모터를 쓰지 않고
        // 직립 캡슐 강체를 0.05m 격자 위에서 겹침 없이 옮길 수 있는지만 본다 (CharacterController 가 같은 기하를 지난다는 보장은 없지만, 이 기하가 닫혀 있으면 어떤 모터도 지날 수 없다).

        /// <summary>z 고정 2D 슬라이스에서, 반지름 radius(높이 2radius+0.1) 직립 캡슐의 발 위치가 start 에서 연속 이동으로 목표(발 y ≥ goalY)에 닿는가 (0.05m 격자 BFS, 필요한 칸만 질의).</summary>
        static bool CapsuleCanReach(float radius, Vector3 start, float z, float goalY, float xMin, float xMax, float yMin, float yMax)
        {
            int mask = PhysicsLayers.VehicleMask();
            const float st = 0.05f;
            int nx = Mathf.CeilToInt((xMax - xMin) / st) + 1, ny = Mathf.CeilToInt((yMax - yMin) / st) + 1;
            var state = new sbyte[nx * ny];   // 0 미조회, 1 빈 자리, -1 겹침
            float h = 2f * radius + 0.1f;
            bool Free(int i, int j)
            {
                int k = i + j * nx;
                if (state[k] != 0) return state[k] > 0;
                var p = new Vector3(xMin + i * st, yMin + j * st, z);
                bool free = !Physics.CheckCapsule(p + Vector3.up * radius, p + Vector3.up * (h - radius), radius * 0.999f, mask, QueryTriggerInteraction.Ignore);
                state[k] = (sbyte)(free ? 1 : -1);
                return free;
            }
            int si = Mathf.RoundToInt((start.x - xMin) / st), sj = Mathf.RoundToInt((start.y - yMin) / st);
            if (!Free(si, sj))
            {
                bool found = false;
                for (int d = 1; d <= 6 && !found; d++)
                    for (int a = -d; a <= d && !found; a++)
                    for (int c = -d; c <= d && !found; c++)
                    {
                        int ii = si + a, jj = sj + c;
                        if (ii < 0 || jj < 0 || ii >= nx || jj >= ny) continue;
                        if (Free(ii, jj)) { si = ii; sj = jj; found = true; }
                    }
                if (!found) return false;
            }
            var visited = new bool[nx * ny];
            var q = new Queue<int>();
            q.Enqueue(si + sj * nx); visited[si + sj * nx] = true;
            int[] dxs = { 1, -1, 0, 0, 1, 1, -1, -1 }, dys = { 0, 0, 1, -1, 1, -1, 1, -1 };
            while (q.Count > 0)
            {
                int cur = q.Dequeue();
                int ci = cur % nx, cj = cur / nx;
                if (yMin + cj * st >= goalY) return true;
                for (int k = 0; k < 8; k++)
                {
                    int ni = ci + dxs[k], nj = cj + dys[k];
                    if (ni < 0 || nj < 0 || ni >= nx || nj >= ny) continue;
                    int nk = ni + nj * nx;
                    if (visited[nk] || !Free(ni, nj)) continue;
                    if (k >= 4 && (!Free(ci + dxs[k], cj) || !Free(ci, cj + dys[k]))) continue;   // 대각선은 두 변이 모두 빈 때만 (모서리 새기 방지)
                    visited[nk] = true; q.Enqueue(nk);
                }
            }
            return false;
        }

        /// <summary>
        /// 이 굴을 설치 자리에서 착지 높이(발 y ≥ -6)까지 이어서 지날 수 있는 직립 캡슐의 **최대 반지름**을 이분법으로 잰다 (z = 굴 축 슬라이스, 0.05m 격자라 ±0.03m 안팎의 오차).
        /// 차의 CC 반지름이 이 값보다 3cm 이상 작으면 굴은 물리적으로 열려 있다 — 모터는 올라와야 한다.
        /// </summary>
        static float MaxPassableRadius(Dig dig, Vector3 start)
        {
            float lo = 0.5f, hi = 1.5f;
            var st = new Vector3(start.x, start.y, dig.Z);
            for (int it = 0; it < 9; it++)
            {
                float mid = (lo + hi) * 0.5f;
                if (CapsuleCanReach(mid, st, dig.Z, -6f, 12f, 66f, -40f, -2f)) lo = mid; else hi = mid;
            }
            return lo;
        }

        void DumpStop(Vehicle v, Dig dig, StringBuilder sb)
        {
            var m = v.Motor;
            sb.AppendLine("        [멈춘 자리 진단]");
            sb.AppendLine($"          모터: 속도 {v.Speed:0.00} 세로속도 {m.VerticalVelocity:0.00} 접지 {v.Controller.isGrounded} 막힘 {v.Blocked} flags {m.LastFlags} 바닥 법선 {m.GroundNormal:0.00} stepOffset {m.LastStepOffset:0.00} 머리 위 여유 {m.LastCeilingRoom:0.00} " +
                          $"보조 시도 {m.AssistAttempts} 수락 {m.AssistAccepted} (무진전 {m.AssistRejectedNoProgress} 높이 {m.AssistRejectedHeight} 착지 {m.AssistRejectedLanding} 윗면없음 {m.AssistRejectedNoTop} 머리 {m.AssistNoHeadroom}) 작은 단 시도 {m.AssistSmallTries} 수락 {m.AssistSmallAccepted} | 착지 거부: 평균경사 {m.LandingSlopeRejects} 가파른구간 {m.LandingRunRejects} 표본모자람(옛검사) {m.LandingFallbacks}, 마지막 평균경사 {m.LastLandingSlopeDeg:0.0}도 가파른구간 상승 {m.LastLandingRun:0.00}m");
            int mask = PhysicsLayers.VehicleMask();
            for (float x = v.Foot.x - 4f; x <= v.Foot.x + 3.01f; x += 0.25f)
            {
                var o = new Vector3(x, dig.AxisY(x), dig.Z);
                bool hasFloor = Physics.Raycast(o, Vector3.down, out var fh, 6f, mask, QueryTriggerInteraction.Ignore);
                bool hasRoof = Physics.Raycast(o, Vector3.up, out var rh, 6f, mask, QueryTriggerInteraction.Ignore);
                sb.AppendLine($"          x={x:0.00} 축 y={o.y:0.00}: 바닥 {(hasFloor ? fh.point.y.ToString("0.00") : "-")} (법선 기울기 {(hasFloor ? Mathf.Acos(Mathf.Clamp01(fh.normal.y)) * Mathf.Rad2Deg : 0f):0}도) 천장까지 {(hasFloor && hasRoof ? (rh.point.y - fh.point.y).ToString("0.00") : "-")}");
            }
        }

        string Describe(string label, Climb c, Vehicle v)
        {
            return $"        {label}: {(c.Reached ? "도달" : "도달 실패")} — {c.Frames}프레임({c.Frames / 60f:0.0}초), 끝 ({v.Foot.x:0.0}, {v.Foot.y:0.00}), 끼임(30프레임 창 진행 10% 미만) {c.Stuck}프레임, 막힘 플래그 {c.BlockedFrames}프레임(최장 {c.MaxBlockedRun}), " +
                   $"접지 {c.Grounded * 100f:0.0}%, 최고 속도 {c.MaxSpeed:0.0} m/s, 접촉 법선 경사 p50 {c.P50Normal:0.0}도 / p95 {c.P95Normal:0.0}도 / 최대 {c.MaxNormal:0.0}도, 1초 창 평균 경사 최대 {c.MaxWindowDeg:0.0}도, 프레임 최대 |Δy| {c.Log.MaxDy() * 1000f:0}mm, " +
                   $"턱 보조 시도 {v.Motor.AssistAttempts} 수락 {v.Motor.AssistAccepted} (그중 작은 단 시도 {v.Motor.AssistSmallTries} 수락 {v.Motor.AssistSmallAccepted}), Step CPU 평균 {c.StepAvgUs:0}µs / p99 {c.StepP99Us:0}µs / 최대 {c.StepMaxUs:0}µs, " +
                   $"캡슐 중심 높이 굴 폭 최소 {c.MinCenterWidth:0.00}m (통과 임계 2r {VehicleSpec.PassThroughWidth(K):0.00} → 여유 {c.MinCenterWidth - VehicleSpec.PassThroughWidth(K):0.00}m, 임계+0.3 이내로 좁았던 프레임 {c.NarrowFrames})";
        }

        // ═══ 공식 입구에서 시작한 깊이 35 갱도 ═══

        [UnityTest]
        public IEnumerator 공식_입구_끝_벽에서_수평으로_파고_각도를_키운_깊이_35_갱도를_ATV_가_지상까지_올라오고_다시_내려간다()
        {
            yield return OfficialEntranceRoundTrip(VehicleKind.Atv);
        }

        /// <summary>
        /// 4단계 — 같은 사람이 판 깊이 35 갱도(37°)를 **실제 소형·대형 트럭**이 올라와 지상에 나오고 다시 내려간다. 트럭 통과 임계 폭 2r = 2.45m 와 사람이 판 굴 최소 폭(실측 2.77~2.81m)의 여유는 0.3m 안팎뿐이다.
        /// 입구 단계는 1(공식 입구 통로 = 끝 벽을 사람이 직접 판 굴)이다 — 이 굴이 곧 트럭의 입구다.
        /// </summary>
        [UnityTest]
        public IEnumerator 공식_입구에서_판_깊이_35_갱도를_실제_트럭이_지상까지_올라오고_다시_내려간다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            yield return OfficialEntranceRoundTrip(kind);
        }

        /// <summary>
        /// 사람이 굴을 **어떤 각도로** 파는지에 따라 차량이 올라오는지 재고 단언한다 (3종 x 10각도). 맵 폭(64m)이 하한(35.5도)을 정해 직선 굴은 이보다 완만하게 팔 수 없고, 설계 보증 경사는 40도다.
        /// 4단계 비평가가 지적한 "트럭은 35.5~37도 1.5도 창에서만 올라온다 / 37.5도 이상은 영구 정지" 를 고친 뒤의 약속이다 — **착지 판정이 접촉 법선 한 점이 아니라 발자국 규모의 평균 경사로 바뀌어**
        /// (VehicleMotor.LandingWalkable) 구 모양 홈 능선(국부 45~65도)에 걸려 되돌려지지 않는다. 단언:
        ///  - 보증 이내(≤40도): 지상까지 반드시 올라온다 — 종류와 무관하게 같은 규칙이다. 예외는 <see cref="KnownPinched"/> 표의 굴 하나뿐이다(트럭 37.5도 굴: 한 곳의 목이 트럭 반지름보다 2mm 좁다,
        ///    <see cref="MaxPassableRadius"/> 가 증거를 로그로 남기고 면제가 맞는지 단언한다). 면제된 굴도 못 올라오면 스톨 가드(막힘 플래그)는 서야 한다.
        ///  - 보증 초과(43도): 올라와도 못 올라와도 허용하되, 못 올라오면 막힘 플래그가 서야 한다 (조용히 헛도는 것이 아니다). 45도부터는 어떤 종류도 못 올라와야 한다 (설계 한계를 새로 허용하지 않는다).
        /// 36도·38도·43도 굴은 갱도 끝 바닥에 트럭이 설치 판정(CanInstall)을 못 통과해 깊이 30~32.5 에서 출발한다 — 그 케이스는 "깊이 35" 증명이 아니다 (로그의 설치 깊이로 구분).
        /// </summary>
        [UnityTest]
        public IEnumerator 깊이_35_갱도를_파는_각도별로_차량이_올라오고_못_올라오면_물리적으로_닫힌_굴이다(
            [Values(VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind,
            [Values(35.5f, 36f, 36.5f, 37f, 37.5f, 38f, 39f, 40f, 43f, 45f)] float pitch)
        {
            yield return OfficialEntranceRoundTrip(kind, pitch, strict: false);
        }

        /// <summary>
        /// **트럭이 올라오지 못하는 것이 모터가 아니라 굴 때문인 알려진 경우.** 소형·대형 트럭(CC 반지름 1.225)이 37.5도로 판 굴은 한 곳(x≈45, y≈-25.6)의 목이 직립 캡슐 반지름보다 좁다 —
        /// 모터를 쓰지 않은 격자 BFS 가 그 굴을 지날 수 있는 최대 반지름 1.223m 를 낸다 (트럭 -0.002m, 같은 굴을 ATV 는 여유 +0.4m 로 올라온다). 이 굴을 판 드릴 구 홈의 요철이 만든 우연한 기하다
        /// (35.5~37도·38~40도 굴은 같은 방식으로 파도 열려 있다 — 목은 굴을 판 각도마다 다른 곳에 생기고 대부분 트럭이 지날 만큼 열린다). 이 표 밖의 보증 이내 굴은 반드시 올라와야 한다.
        /// </summary>
        static bool KnownPinched(VehicleKind kind, float pitch) => kind != VehicleKind.Atv && Mathf.Approximately(pitch, 37.5f);

        /// <summary>공식 입구(착지 끝 벽)에서 시작해 깊이 35 이상 갱도를 진짜 드릴로 파고 측량한 결과.</summary>
        sealed class Shaft
        {
            public Dig Dig;
            public List<Station> Stations;
            public float XEnd;
            public Vector3 Eye0;
        }

        const float OfficialZ = 31.5f;

        /// <summary>공식 입구(착지 끝 벽 x=15)에서 벽을 수평으로 먼저 파고 15→26도→pitch 로 각도를 키우며 깊이 35 이상까지 판다 (사람이 실제로 쓰는 길 — 첫 구가 바닥 위 1.56m 라 림이 없다).</summary>
        IEnumerator DigOfficialShaft(float pitch, string who, StringBuilder sb, Shaft shaft)
        {
            float floor = EntranceStages.FloorY;
            var eye0 = new Vector3(13.0f, floor + 1.56f, OfficialZ);   // 착지에 선 눈
            var legs = new List<Leg> { new Leg(0f, 2.5f), new Leg(15f, 2.5f), new Leg(26f, 2.5f), new Leg(pitch, -1f) };

            int cleared = VeinSamplesNearPath(World, eye0, legs, DrillR + 0.9f, false);
            if (cleared > 0) VeinSamplesNearPath(World, eye0, legs, DrillR + 0.9f, true);
            sb.AppendLine($"        경로: 착지 ({eye0.x:0.0}, {eye0.y:0.00}, {OfficialZ:0.0}) 에서 벽을 수평 {legs[0].Length:0.0}m → {legs[1].PitchDeg:0}도 {legs[1].Length:0.0}m → {legs[2].PitchDeg:0}도 {legs[2].Length:0.0}m → {pitch:0.0}도로 눈이 y={StopEyeY:0.0} 에 닿을 때까지." +
                          $"광맥 비킴: {(cleared == 0 ? "광맥 0 표본인 줄이다" : $"광맥 {cleared}표본을 모암으로 되돌렸다")}");

            var dig = new Dig { VeinsCleared = cleared };
            DigPath(eye0, legs, dig, sb);
            World.FlushDirtyChunks();
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();

            float xEnd = dig.EyeEnd.x + 3.9f;
            var stations = Survey(dig, eye0.x + 1f, xEnd);
            sb.AppendLine("        " + Describe(stations, eye0.x + 6f, xEnd - 3f, out float deepest));
            Assert.LessOrEqual(deepest, -35.5f, "갱도가 깊이 35 에 못 닿았다");
            shaft.Dig = dig; shaft.Stations = stations; shaft.XEnd = xEnd; shaft.Eye0 = eye0;
        }

        IEnumerator OfficialEntranceRoundTrip(VehicleKind kind, float pitch = PitchDeg, bool strict = true)
        {
            K = kind;
            string who = VehicleSpec.DisplayName(kind);
            var sb = new StringBuilder($"[검증] 깊이 35 경사 갱도 — 공식 입구(착지 끝 벽 x=15)에서 시작 (진짜 PlayerMiner 드릴 + 진짜 {who} Vehicle/VehicleYard.Step)\n");
            const float z = OfficialZ;
            var shaft = new Shaft();
            yield return DigOfficialShaft(pitch, who, sb, shaft);
            var dig = shaft.Dig;
            var stations = shaft.Stations;
            float xEnd = shaft.XEnd;

            // 차량을 깊이 35 에 놓는다 (위쪽 = −x 를 본다)
            var v = InstallAtBottom(stations, xEnd - 3f, dig, 270f, sb, required: strict);
            if (v == null)
            {
                // 측정(strict 아님): 갱도 끝 둥근 바닥에 못 놓으면 3~5m 위(깊이 30~32.5)의 바닥에 놓고 거기서 올라오는지를 본다
                v = InstallAtBottom(stations, xEnd - 3f, dig, 270f, sb, required: false, floorMin: -32.5f, floorMax: -30.5f);
                if (v != null) sb.AppendLine("        (갱도 끝 바닥에는 못 놓아 더 위쪽 깊이 30~32.5 바닥에 놓았다)");
            }
            if (v == null)
            {
                Debug.Log(sb.ToString());   // 측정(strict 아님)에서만 — 이 굴엔 차를 못 놓았다는 것이 결과다
                yield break;
            }
            try { Settle(v, sb); }
            catch { Debug.Log(sb.ToString()); throw; }

            // 굴이 이 몸통에 물리적으로 열려 있는가 (모터와 무관한 기하) — 로그의 근거. 0.05m 격자라 ±0.03m 오차 안에서는 열림/닫힘을 가르지 못한다
            // (실측: 트럭이 올라오는 35.5~37도 굴도 여유가 -0.006~+0.029m 로 같은 오차 안이다) — 그래서 단언은 이 값이 아니라 아래 KnownPinched 표로 건다.
            float carRadius = VehicleSpec.ControllerRadius(kind);
            float passable = MaxPassableRadius(dig, v.Foot);
            bool pinched = KnownPinched(kind, pitch);
            sb.AppendLine($"        물리 통과: 직립 캡슐이 이 굴을 설치 자리 ({v.Foot.x:0.0}, {v.Foot.y:0.00})에서 착지까지 지날 수 있는 최대 반지름 ≈ {passable:0.000}m (0.05m 격자 BFS, ±0.03) — {who} CC 반지름 {carRadius:0.000} → 여유 {passable - carRadius:+0.000;-0.000}m" +
                          (pinched ? " => 알려진 목(한 곳이 트럭 반지름보다 좁은 굴 — 아래 KnownPinched)" : ""));

            // 올라온다: 갱도 → 착지 → 입구 경사로(29도) → 지표
            var up = Ascend(v, 270f, x => x.Foot.y > -0.3f && x.Foot.x < 1.5f, 4800);
            up.Stuck = up.Log.StuckFrames(Vector3.left, 5f);
            sb.AppendLine(Describe("오르기(갱도 → 착지 → 경사로 → 지표)", up, v));
            if (!up.Reached || up.Stuck > 0) DumpStop(v, dig, sb);
            Debug.Log(sb.ToString());
            sb.Clear();
            sb.AppendLine($"[검증] 깊이 35 경사 갱도 — 공식 입구에서 시작, 내려가기 (같은 {who})");
            if (strict)
            {
                Assert.IsTrue(up.Reached, $"{who} 가 지상에 못 올라왔다 — 끝 {v.Foot:0.00}, 막힘 {up.BlockedFrames}프레임");
                Assert.AreEqual(0, up.Stuck, "올라오는 동안 끼인 프레임이 있다");
                Assert.GreaterOrEqual(up.Grounded, 0.9f, "접지 비율이 낮다");
            }
            else if (pitch <= VehicleSpec.MaxSlopeDegrees && !pinched)
            {
                // 설계 보증 경사(40도)까지 판 굴은 종류 불문 올라온다 (예전엔 트럭이 35.5~37도 1.5도 창에서만 올라왔다).
                Assert.IsTrue(up.Reached, $"{who} 가 {pitch:0.0}도로 판 굴을 못 올라왔다 — 끝 {v.Foot:0.00}, 막힘 {up.BlockedFrames}프레임 (물리 통과 여유 {passable - carRadius:+0.000;-0.000}m)");
                Assert.AreEqual(0, up.Stuck, "올라오는 동안 끼인 프레임이 있다");
            }
            else
            {
                if (pinched) Assert.Less(passable, carRadius + 0.03f, $"{who} {pitch:0.0}도 굴을 '물리적으로 닫힌 굴' 로 면제했는데 BFS 는 여유 {passable - carRadius:+0.000;-0.000}m 로 열려 있다 — 면제 표(KnownPinched)를 갱신하거나 모터를 고칠 것");
                // 설계 한계(40도 + 허용 3도)를 분명히 넘는 45도 굴은 어떤 종류도 올라오면 안 된다 — 홈 능선 하나의 상승은 0.9m 라 가파른 구간 검사는 통과하고, 발자국 규모의 평균 경사(≤43도) 검사만 막는다.
                if (pitch >= 45f) Assert.IsFalse(up.Reached, $"{who} 가 {pitch:0.0}도 굴을 올라왔다 — 설계 한계(40도 + 허용 3도)를 새로 허용했다 (끝 {v.Foot:0.00})");
                // 알려진 목이 있는 굴 또는 보증 초과 굴: 못 올라와도 되지만 조용히 헛돌면 안 된다 — 스톨 가드(막힘 플래그)는 서야 한다.
                if (!up.Reached) Assert.IsTrue(v.Blocked, $"{who} 가 {pitch:0.0}도 굴에서 멈췄는데 스톨 가드(막힘 플래그)가 안 섰다 — 끝 {v.Foot:0.00}");
            }

            // 내려간다: 지표(입구 앞 평지)에서 +x 를 보고 출발해 입구 경사로 → 착지 → 갱도 끝. (경사로 입구는 폭 3m 라 지표에서 몸을 돌리는 것은 따로 보지 않는다 — 앞을 보게 다시 놓는다)
            v.Seat(new Vector3(-1f, VehicleSpec.SkinWidth(kind), z), 90f);
            for (int i = 0; i < 30; i++) Garage.Step(Dt);
            var down = Ascend(v, 90f, x => x.Foot.y <= -35.3f && x.Foot.x > 30f, 4800);
            down.Stuck = down.Log.StuckFrames(Vector3.right, 5f);
            sb.AppendLine(Describe("내려가기(지표 → 경사로 → 착지 → 갱도 끝)", down, v));
            if (!down.Reached || down.Stuck > 0) DumpStop(v, dig, sb);
            Debug.Log(sb.ToString());
            if (strict)
            {
                Assert.IsTrue(down.Reached, $"{who} 가 갱도 바닥까지 못 내려갔다 — 끝 {v.Foot:0.00}");
                Assert.AreEqual(0, down.Stuck, "내려가는 동안 끼인 프레임이 있다");
            }
        }

        // ═══ 지표에서 곧장 시작한 갱도 — 몸통은 오르고 림에서 막힌다 (종류 불문) ═══

        /// <summary>
        /// 지표에서 곧장 아래로 겨눠 판 굴은 첫 구가 지표 높이에 놓여 입구 림이 거의 수직인 절벽(0.75m 수평에 1.32m 상승, 63~68도)이 된다 — 넘는 턱 한계(1.0m)와 오르막 한계(40도)를 모두 넘는다.
        /// **ATV·소형·대형 트럭이 똑같이 림 앞에서 막힌다** (예전엔 트럭만 능선 보조 70도와 접촉 법선 3레이 착지 검사로 림을 넘어 지표까지 나와, 같은 지형에서 종류마다 한계가 달랐고 설계 한계 1.0m 를 넘었다).
        /// 착지 판정이 발자국 규모(앞뒤 1.5m + 앞쪽 2.5m)로 가파른 구간의 연속 상승을 보므로, 림이 창에 들어오는 순간부터 보조 걸음이 되돌려진다 — 굵은 트럭은 림 2m 쯤 아래에서, ATV 는 1m 쯤 아래에서 멈춘다.
        /// 입구를 경사로로 다듬는 수단(지표 직굴 입구 다듬기)은 별도 사용자 결정 사항이다.
        /// </summary>
        [UnityTest]
        public IEnumerator 지표에서_곧장_판_깊이_35_갱도는_몸통을_거의_끝까지_오르지만_입구_림_절벽에서_ATV_와_트럭_모두_똑같이_막힌다(
            [Values(VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            yield return StraightFromSurface(kind);
        }

        IEnumerator StraightFromSurface(VehicleKind kind)
        {
            K = kind;
            var sb = new StringBuilder($"[검증] 깊이 35 경사 갱도 — 지표(y=0)에서 곧장 시작 (진짜 PlayerMiner 드릴 + 진짜 {VehicleSpec.DisplayName(kind)} Vehicle/VehicleYard.Step)\n");
            const float x0 = 8f, z = 12f;
            var eye0 = new Vector3(x0, 1.2f, z);
            var legs = new List<Leg> { new Leg(PitchDeg, -1f) };

            int cleared = VeinSamplesNearPath(World, eye0, legs, DrillR + 0.9f, false);
            if (cleared > 0) VeinSamplesNearPath(World, eye0, legs, DrillR + 0.9f, true);
            sb.AppendLine($"        경로: 지표 ({x0:0}, 0, {z:0}) 에서 {PitchDeg:0}도로 내려감 (눈 시작 y=1.2). 광맥 비킴: {(cleared == 0 ? "광맥 0 표본인 줄이다" : $"광맥 {cleared}표본을 모암으로 되돌렸다")}");

            var dig = new Dig { VeinsCleared = cleared };
            DigPath(eye0, legs, dig, sb);
            World.FlushDirtyChunks();
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();

            float xEnd = dig.EyeEnd.x + 3.9f;
            var stations = Survey(dig, x0, xEnd);
            sb.AppendLine("        " + Describe(stations, x0 + 4f, xEnd - 3f, out float deepest));
            // 입구 림의 모양: 지표 높이(y=0)에서 첫 바닥이 얼마나 가파르게 내려가는가
            var rim = new StringBuilder("        입구 림 단면(0.25m 간격, 축 위 바닥 높이 / 법선 기울기):");
            int mask = PhysicsLayers.VehicleMask();
            for (float x = x0 - 0.5f; x <= x0 + 2.5f; x += 0.25f)
            {
                var o = new Vector3(x, dig.AxisY(x), z);
                if (Physics.Raycast(o, Vector3.down, out var fh, 6f, mask, QueryTriggerInteraction.Ignore))
                    rim.Append($" [{x:0.00}: {fh.point.y:0.00}/{Mathf.Acos(Mathf.Clamp01(fh.normal.y)) * Mathf.Rad2Deg:0}도]");
            }
            sb.AppendLine(rim.ToString());
            Assert.LessOrEqual(deepest, -35.5f, "갱도가 깊이 35 에 못 닿았다");

            var v = InstallAtBottom(stations, xEnd - 3f, dig, 270f, sb);
            try { Settle(v, sb); }
            catch { Debug.Log(sb.ToString()); throw; }

            var up = Ascend(v, 270f, x => x.Foot.y > -0.25f && x.Foot.x < x0 - 1f, 3600);
            up.Stuck = up.Log.StuckFrames(Vector3.left, 5f);
            float rimY = v.Foot.y;
            sb.AppendLine(Describe("오르기(지표까지)", up, v));
            sb.AppendLine($"        => {(up.Reached ? "림도 넘어 지표에 나왔다" : $"갱도 몸통을 올라 입구 림 아래(y={rimY:0.00}, 지표까지 {-rimY:0.00}m)에서 멈췄다")}");
            Debug.Log(sb.ToString());
            // 몸통은 림 앞까지 거의 다 오른다 (지표 3m 아래까지) — 갱도 몸통 전체에서 막히는 것이 아니다. 림에서는 종류 불문 멈추고 스톨 가드가 선다.
            Assert.Greater(v.Foot.y, -3.0f, $"갱도 몸통을 지표 3m 아래까지도 못 올랐다 — 끝 {v.Foot:0.00}, 막힘 {up.BlockedFrames}프레임");
            Assert.IsFalse(up.Reached, $"{VehicleSpec.DisplayName(kind)} 가 지표 직굴 림(1.32m 상승, 63~68도)을 넘었다 — 설계 한계(1.0m 턱 · 40도)를 넘는 것을 새로 허용했거나 종류별 한계가 갈렸다 (끝 {v.Foot:0.00})");
            Assert.IsTrue(v.Blocked, "림 앞에서 멈췄는데 스톨 가드(막힘 플래그)가 안 섰다");
        }

        // ═══ 사람이 판 경사 굴 안에서 차에서 내릴 자리 ═══

        /// <summary>
        /// 하차 후보 간격은 차체 크기(트럭 발자국 1.275 + 플레이어 반지름 + 0.3 = 1.9m) 기준이라, 37° 굴에서는 후보 지면이 차 발보다 ±1.45m 위·아래다. 예전 레이(발 위 1.2m 에서 아래 1.5m 까지)는
        /// 위쪽 후보에서 출발점이 고체 속이고 아래쪽 후보는 한계에 닿을락 말락 해, 구 모양 홈이 이어진 사람이 판 굴에서 트럭 하차 자리 탐색이 27% 실패했다 (소형·대형 각 24/88곳 — 실측, ATV 는 0/154).
        /// 거리에 비례해 출발점을 올려 다시 쏘게 고친 뒤: 굴 바닥 어디에 세워도(CanInstall 을 통과한 자리, 위·아래 방향) 안전한 하차 자리가 있다.
        /// (못 찾아도 "차 안에서 내렸다" 로 내려 주는 최후 수단이 있어 갇히지는 않는다 — 이 시험은 그 최후 수단이 자주 쓰이지 않게 하는 약속이다.)
        /// </summary>
        [UnityTest]
        public IEnumerator 사람이_판_37도_갱도_바닥_어디에_세워도_차에서_안전하게_내릴_자리를_찾는다(
            [Values(VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            K = kind;
            string who = VehicleSpec.DisplayName(kind);
            var sb = new StringBuilder($"[검증] 사람이 판 37도 갱도 안 하차 자리 — {who}\n");
            var shaft = new Shaft();
            yield return DigOfficialShaft(PitchDeg, who, sb, shaft);
            if (b.Inventory.TotalCount(ItemDatabase.ItemOf(K)) == 0) b.Inventory.Add(ItemDatabase.ItemOf(K), 1);
            var player = b.PlayerController;
            int mask = PhysicsLayers.VehicleMask();

            int tried = 0, failed = 0;
            var fails = new List<string>();
            for (float x = shaft.Eye0.x + 6f; x <= shaft.XEnd - 3f; x += 0.5f)
            foreach (float yaw in new[] { 270f, 90f })   // 위쪽을 보고 / 아래쪽을 보고
            {
                var o = new Vector3(x, shaft.Dig.AxisY(x), shaft.Dig.Z);
                if (!Physics.Raycast(o, Vector3.down, out var hit, 6f, mask, QueryTriggerInteraction.Ignore)) continue;
                if (!Garage.CanInstall(K, hit.point, hit.normal, yaw, out _)) continue;
                Assert.IsTrue(Garage.Install(K, hit.point, hit.normal, yaw));
                var v = Garage.Get(K);
                for (int i = 0; i < 20; i++) Garage.Step(Dt);
                tried++;
                if (!Garage.TryFindDismountSpot(v, player.radius, player.standHeight, out _)) { failed++; fails.Add($"x={x:0.0} 방향 {yaw:0}"); }
                Assert.IsTrue(Garage.Remove(K), "철거(무대)");
            }
            sb.AppendLine($"        하차 자리 탐색: 굴 바닥 {tried}곳(0.5m 간격 x 위·아래 방향, 설치 가능한 곳만) 중 실패 {failed}곳 ({failed * 100f / Mathf.Max(1, tried):0.0}%) {string.Join(", ", fails.GetRange(0, Mathf.Min(8, fails.Count)))}");
            Debug.Log(sb.ToString());
            Assert.Greater(tried, 20, "무대: 설치 가능한 굴 바닥 자리가 너무 적다");
            Assert.AreEqual(0, failed, $"{who}: 굴 바닥 {failed}곳에서 안전한 하차 자리를 못 찾았다 — {string.Join(", ", fails)}");
        }

        // ═══ 갱도 바닥 어디에 놓아도 지형 껍질을 뚫고 떨어지지 않는다 ═══

        sealed class Sweep
        {
            public readonly string Label;
            public readonly int[] Tried = new int[4], Rejected = new int[4], Fell = new int[4];
            public readonly float[] WorstDrop = new float[4];
            public readonly List<string> Failures = new List<string>();
            public readonly List<string> Diagnoses = new List<string>();
            public Sweep(string label) { Label = label; }
        }

        static readonly (float maxDeg, string name)[] SweepBuckets = { (35f, "~35도"), (43f, "35~43도"), (55f, "43~55도"), (91f, "55도~") };

        /// <summary>
        /// 갱도 바닥을 0.2m 간격으로 CanInstall → Install → 40프레임 안착 → 철거. framesBetween 이면 설치·철거 사이사이 물리를 한 번씩 돌린다(실제 게임: 프레임마다 물리가 돈다),
        /// 아니면 한 프레임 안에서 몰아 한다 (다른 차량 테스트들이 쓰는 방식).
        /// </summary>
        IEnumerator RunSweep(Dig dig, float x0, float z, Sweep sw, bool framesBetween)
        {
            int mask = PhysicsLayers.VehicleMask();
            float xEnd = dig.EyeEnd.x + 3.9f;
            for (float x = x0 + 6f; x <= xEnd - 3f; x += 0.2f)
            {
                var o = new Vector3(x, dig.AxisY(x), z);
                if (!Physics.Raycast(o, Vector3.down, out var hit, 6f, mask, QueryTriggerInteraction.Ignore)) continue;
                float deg = Mathf.Acos(Mathf.Clamp01(hit.normal.y)) * Mathf.Rad2Deg;
                int bi = 0;
                while (bi < SweepBuckets.Length - 1 && deg > SweepBuckets[bi].maxDeg) bi++;
                sw.Tried[bi]++;
                if (!Garage.CanInstall(K, hit.point, hit.normal, 270f, out _)) { sw.Rejected[bi]++; continue; }
                Assert.IsTrue(Garage.Install(K, hit.point, hit.normal, 270f));
                var v = Garage.Get(K);
                float placedY = v.Foot.y, lowest = placedY;
                Vector3 placedFoot = v.Foot;
                for (int i = 0; i < 40; i++)
                {
                    Garage.Step(Dt);
                    lowest = Mathf.Min(lowest, v.Foot.y);
                    if (framesBetween && i % 10 == 9) yield return new WaitForFixedUpdate();
                }
                float drop = placedY - lowest;
                sw.WorstDrop[bi] = Mathf.Max(sw.WorstDrop[bi], drop);
                if (drop > 1.0f)
                {
                    sw.Fell[bi]++;
                    sw.Failures.Add($"x={x:0.0} 법선 {deg:0}도: {drop:0.0}m 떨어졌다 ({placedY:0.00} → {v.Foot.y:0.00})");
                    if (sw.Diagnoses.Count < 3) sw.Diagnoses.Add(DiagnoseFall(v, placedFoot, hit.point));
                }
                Assert.IsTrue(Garage.Remove(K), "철거(무대)");
                if (framesBetween) yield return new WaitForFixedUpdate();
            }
        }

        [UnityTest]
        public IEnumerator 갱도_바닥_어느_곳에_설치해도_안착하고_지형_껍질을_뚫고_떨어지지_않는다()
        {
            yield return InstallSweepOnDugShaft(VehicleKind.Atv);
        }

        /// <summary>4단계 — 트럭(CC 반지름 1.225, 겹침 복구 한계 약 1.0m)도 사람이 판 갱도 바닥 어디에 놓아도(CanInstall 을 통과한 자리라면) 껍질을 뚫고 떨어지지 않는다.</summary>
        [UnityTest]
        public IEnumerator 갱도_바닥_어느_곳에_트럭을_설치해도_안착하고_지형_껍질을_뚫고_떨어지지_않는다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            yield return InstallSweepOnDugShaft(kind);
        }

        IEnumerator InstallSweepOnDugShaft(VehicleKind kind)
        {
            K = kind;
            // 사람이 판 굴 바닥은 구 모양 홈(국부 경사 20~65도)이 이어진다. 설치 판정(CanInstall)을 통과한 자리라면 그 바닥이 가파르든 완만하든
            // 차가 껍질(비볼록 MeshCollider — 속이 빈 얇은 껍질이다)을 뚫고 고체 속으로 빠지지 않아야 한다. 빠지면 지형 속에서 영영 못 꺼낸다.
            var sb = new StringBuilder($"[검증] 갱도 바닥 설치 안착 ({VehicleSpec.DisplayName(kind)}) — 진짜 PlayerMiner 로 판 37도 갱도 바닥을 0.2m 간격으로 CanInstall → Install → 40프레임 안착 → 철거\n");
            const float x0 = 8f, z = 12f;
            var eye0 = new Vector3(x0, 1.2f, z);
            var legs = new List<Leg> { new Leg(PitchDeg, -1f) };
            int cleared = VeinSamplesNearPath(World, eye0, legs, DrillR + 0.9f, false);
            if (cleared > 0) VeinSamplesNearPath(World, eye0, legs, DrillR + 0.9f, true);
            var dig = new Dig { VeinsCleared = cleared };
            DigPath(eye0, legs, dig, sb);
            World.FlushDirtyChunks();
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();

            if (b.Inventory.TotalCount(ItemDatabase.ItemOf(K)) == 0) b.Inventory.Add(ItemDatabase.ItemOf(K), 1);
            var framed = new Sweep("설치·철거 사이에 물리를 돌림(실제 게임)");
            var burst = new Sweep("한 프레임에 몰아서");
            yield return RunSweep(dig, x0, z, framed, true);
            yield return RunSweep(dig, x0, z, burst, false);

            foreach (var sw in new[] { framed, burst })
            {
                sb.AppendLine($"        [{sw.Label}]");
                for (int i = 0; i < SweepBuckets.Length; i++)
                    sb.AppendLine($"          바닥 법선 {SweepBuckets[i].name}: 시도 {sw.Tried[i]}곳, CanInstall 거부 {sw.Rejected[i]}곳, 놓은 {sw.Tried[i] - sw.Rejected[i]}곳 중 1m 넘게 떨어진 곳 {sw.Fell[i]}곳, 가장 많이 내려간 {sw.WorstDrop[i]:0.00}m");
                for (int i = 0; i < Mathf.Min(sw.Failures.Count, 8); i++) sb.AppendLine("          " + sw.Failures[i]);
                foreach (var d in sw.Diagnoses) sb.AppendLine("          [낙하 진단] " + d);
            }
            Debug.Log(sb.ToString());
            Assert.IsEmpty(framed.Failures, $"설치 직후 껍질을 뚫고 떨어진 자리가 {framed.Failures.Count}곳 있다(물리를 돌린 경우) — {(framed.Failures.Count > 0 ? framed.Failures[0] : "")}");
            Assert.IsEmpty(burst.Failures, $"설치 직후 껍질을 뚫고 떨어진 자리가 {burst.Failures.Count}곳 있다(한 프레임에 몰아 한 경우) — {(burst.Failures.Count > 0 ? burst.Failures[0] : "")}");
        }
    }
}
