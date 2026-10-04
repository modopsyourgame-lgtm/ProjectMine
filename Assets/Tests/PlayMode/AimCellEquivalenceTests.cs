using System.Collections;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Player;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// **레거시 오라클 동등성** (B-2 aim-cell) — 새 조준 칸 함수 <see cref="AimCell.FromHit"/> 이, 진짜 PlayerMiner 가 낸 히트(점·법선)로
    /// 옛 <c>hit.Block + hit.BlockNormal</c>(= <see cref="PlayerMiner.PlacementCell"/>) 과 **모든 조준에서 같은 칸**을 내는지 수천 번의 조준으로 단언한다.
    ///
    /// 왜 필요한가: 옛 칸 필드(<c>VoxelHit.Block/BlockNormal</c>, <c>PlayerMiner.TargetBlock/TargetNormal/PlacementCell</c>)는 호환 층이라 B-2 끝에 지운다.
    /// 지우고 나면 y 정수 경계에서 한 칸 어긋나는 off-by-one 을 판정할 오라클이 없다 — 지우기 전에 여기서 못 박는다.
    /// 이 클래스는 옛 필드를 읽는 마지막 장소다. 호환 층을 지우는 슬라이스(cleanup)는 아래 <see cref="Probe"/> 에서 <c>m.PlacementCell</c> 비교를 걷어내고,
    /// 분류·동률 집계의 기준으로 쓰는 <c>m.TargetNormal</c> 을 <c>AimCell.AxisOf(n)</c> 으로 바꾸면 된다 — "겨눈 칸" 단언(<c>intended</c>)·
    /// 바닥 높이 스윕의 해석적 기대값·집계는 옛 필드 없이 그대로 돈다.
    ///
    /// 조준은 AimRig 가 하는 모양 그대로(AimAtFloor·LookAtFloor·AimAtWall·Corridor·Stand)와, 그 모양이 닿지 않는 곳(방 전방위·둥근 바닥·비탈·
    /// 광맥 면·입구 착지면·광산 윗면)을 카메라를 직접 놓아 훑는다. 칸 비우기는 밀도 표본을 직접 쓴다(호환 층 SetBlock 을 안 쓴다) —
    /// 단 AimRig 자체는 호환 층을 쓰므로 그 부분은 AimRig 가 새 도우미로 옮겨 갈 때 따라간다.
    ///
    /// 집계 표의 열: 조준 수 / 표적 없음(사거리 밖·지상 박스에 가림) / 비교한 수 / 불일치 / 법선 분류(바닥·벽·천장·고체 안) /
    /// 동률 근처(|n.y|≈max(|n.x|,|n.z|) 또는 |n.x|≈|n.z|, 차 &lt; 1e-3) / 바닥 y 경계 근처(p.y-0.25 가 정수 ±1e-3) /
    /// 첫 초안(설계 §5 의 floor(p.y+0.5) 안)과 어긋난 수.
    /// </summary>
    public class AimCellEquivalenceTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        VoxelWorld World => bootstrap.World;
        PlayerMiner Miner => bootstrap.Miner;
        DensityField Field => bootstrap.World.Field;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            bootstrap.PlayerController.enabled = false;
            bootstrap.Miner.enabled = false;        // Tick 은 직접 부른다
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
            bootstrap.Yard.enabled = false;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        [OneTimeSetUp]
        public void ResetTallies() => Tallies.Clear();

        [OneTimeTearDown]
        public void LogGrandTotal()
        {
            var sb = new StringBuilder("[검증] 조준 칸 레거시 오라클 — 전체 합계" + System.Environment.NewLine);
            var sum = new Tally("합계");
            foreach (var t in Tallies) sum.Add(t);
            sb.AppendLine(Tally.Header);
            sb.AppendLine(sum.Row());
            sb.AppendLine($"        옛 공식 대비 불일치 {sum.Mismatch} / 비교 {sum.Compared}");
            Debug.Log(sb.ToString());
        }

        // ── 집계 ─────────────────────────────────────────────────────────────

        static readonly List<Tally> Tallies = new List<Tally>();

        sealed class Tally
        {
            public const string Header =
                "        장면                                      조준  표적없음  비교  불일치  바닥  벽  천장  안  동률근처  경계근처  초안차이(y/xz)";

            public readonly string Name;
            public int Aims, NoTarget, Compared, Mismatch, IntendedChecked, IntendedMiss;
            public int Floor, Wall, Ceiling, Inside;
            public int NearTieYH, NearTieXZ, NearBoundary;
            public int DraftDiff, DraftDiffY, DraftDiffXZ;
            public int SideWhileLookingDown, LookingDown, SideWhileSteepBand;
            public readonly int[] SideVerdict = new int[5];   // 옆 칸(옛)이 PlacementGround 로 어떤 판정이었나 (Verdict 값 순서)
            public readonly int[] UpVerdict = new int[5];     // 같은 조준을 바닥으로 읽은 칸의 판정
            public readonly List<string> Examples = new List<string>();        // 불일치·겨눈 칸 어긋남 (단언 메시지에 쓴다)
            public readonly List<string> DraftExamples = new List<string>();   // 첫 초안과 어긋난 사례 (로그용)

            public Tally(string name) { Name = name; }

            public void Example(string text) { if (Examples.Count < 8) Examples.Add(text); }

            public void DraftExample(string text) { if (DraftExamples.Count < 3) DraftExamples.Add(text); }

            public void Add(Tally o)
            {
                Aims += o.Aims; NoTarget += o.NoTarget; Compared += o.Compared; Mismatch += o.Mismatch;
                IntendedChecked += o.IntendedChecked; IntendedMiss += o.IntendedMiss;
                Floor += o.Floor; Wall += o.Wall; Ceiling += o.Ceiling; Inside += o.Inside;
                NearTieYH += o.NearTieYH; NearTieXZ += o.NearTieXZ; NearBoundary += o.NearBoundary;
                DraftDiff += o.DraftDiff; DraftDiffY += o.DraftDiffY; DraftDiffXZ += o.DraftDiffXZ;
                SideWhileLookingDown += o.SideWhileLookingDown; LookingDown += o.LookingDown; SideWhileSteepBand += o.SideWhileSteepBand;
                for (int i = 0; i < 5; i++) { SideVerdict[i] += o.SideVerdict[i]; UpVerdict[i] += o.UpVerdict[i]; }
            }

            public string Row() =>
                $"        {Name,-36} {Aims,6} {NoTarget,8} {Compared,6} {Mismatch,6} {Floor,6} {Wall,4} {Ceiling,5} {Inside,3} {NearTieYH + NearTieXZ,8} {NearBoundary,8} {DraftDiff,6} ({DraftDiffY}/{DraftDiffXZ})";
        }

        Tally NewTally(string name)
        {
            var t = new Tally(name);
            Tallies.Add(t);
            return t;
        }

        /// <summary>설계 §5 의 첫 초안 — 버린 규칙. 옛 칸과 얼마나 어긋났는지 숫자로 남기려고 복사해 둔다.</summary>
        static Vector3Int Draft(Vector3 p, Vector3 n)
        {
            if (n.y >= 0.5f) return new Vector3Int(FloorI(p.x + n.x * 0.25f), FloorI(p.y + 0.5f), FloorI(p.z + n.z * 0.25f));
            if (n.y <= -0.5f) return new Vector3Int(FloorI(p.x + n.x * 0.25f), FloorI(p.y + n.y * 0.25f), FloorI(p.z + n.z * 0.25f));
            return new Vector3Int(FloorI(p.x + n.x * 0.25f), FloorI(p.y), FloorI(p.z + n.z * 0.25f));
        }

        static int FloorI(float v) => Mathf.FloorToInt(v);

        /// <summary>
        /// 미너의 현재 조준 하나를 검사한다. 표적이 없으면(사거리 밖·입구 경사로 박스에 가림) 센 뒤 넘어간다.
        /// <paramref name="intended"/> 가 있으면 "이 조준이 겨눈 칸" 도 단언한다(테스트 의도 — AimRig 가 겨눈다고 약속한 칸).
        /// <paramref name="lookingDown"/> 이면 바닥을 내려다본 조준으로 보고 옛 공식이 옆 칸을 고른 경우를 따로 센다 —
        /// <paramref name="region"/> 이 있으면 그 안에 맞은 점만 센다(방 벽·천장에 맞은 조준은 진짜 벽이라 빼야 모양 위의 선택만 남는다).
        /// </summary>
        void Probe(Tally t, Vector3Int? intended = null, bool lookingDown = false, Bounds? region = null)
        {
            t.Aims++;
            var m = Miner;
            if (!m.HasTarget) { t.NoTarget++; return; }
            t.Compared++;

            Vector3 p = m.TargetPoint, n = m.TargetNormalF;
            Vector3Int legacy = m.PlacementCell;
            Vector3Int legacyAxis = m.TargetNormal;
            Vector3Int cell = AimCell.FromHit(p, n);

            if (cell != legacy || AimCell.AxisOf(n) != legacyAxis)
            {
                t.Mismatch++;
                t.Example($"불일치 p={p:F4} n={n:F4}: 옛 {legacy}(축 {legacyAxis}), 새 {cell}(축 {AimCell.AxisOf(n)})");
            }

            if (intended.HasValue)
            {
                t.IntendedChecked++;
                if (cell != intended.Value)
                {
                    t.IntendedMiss++;
                    t.Example($"겨눈 칸 {intended.Value} 인데 새 {cell} (옛 {legacy}) p={p:F4} n={n:F4}");
                }
            }

            // 법선 분류 (옛 필드 기준 — 새 함수와 독립)
            bool horizontal = false;
            if (legacyAxis == Vector3Int.zero) t.Inside++;
            else if (legacyAxis.y > 0) t.Floor++;
            else if (legacyAxis.y < 0) t.Ceiling++;
            else { t.Wall++; horizontal = true; }

            // 동률·경계 근처 (잡음에 흔들릴 수 있는 조준)
            if (legacyAxis != Vector3Int.zero)
            {
                float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
                if (Mathf.Abs(ay - Mathf.Max(ax, az)) < 1e-3f) t.NearTieYH++;
                else if (horizontal && Mathf.Abs(ax - az) < 1e-3f) t.NearTieXZ++;
                if (legacyAxis.y > 0)
                {
                    float f = p.y - 0.25f;
                    if (Mathf.Abs(f - Mathf.Round(f)) < 1e-3f) t.NearBoundary++;
                }
            }

            // 첫 초안과의 차이
            Vector3Int draft = Draft(p, n);
            if (draft != legacy)
            {
                t.DraftDiff++;
                if (draft.y != legacy.y) t.DraftDiffY++;
                if (draft.x != legacy.x || draft.z != legacy.z) t.DraftDiffXZ++;
                t.DraftExample($"초안 차이 p={p:F4} n={n:F4}: 옛/새 {legacy}, 초안 {draft}");
            }

            // 바닥을 내려다봤는데 옛 공식이 옆 칸(벽 앞 칸)을 고른 경우: 두 후보를 지지 판정(PlacementGround)으로 비교한다.
            if (lookingDown && (!region.HasValue || region.Value.Contains(p)))
            {
                t.LookingDown++;
                if (horizontal)
                {
                    t.SideWhileLookingDown++;
                    if (n.y >= 0.5f) t.SideWhileSteepBand++;   // 기울기 45~60°: 초안은 바닥으로, 옛 공식은 벽으로 읽는 띠
                    Vector3Int up = AimCell.FromHit(p, Vector3.up);   // 같은 조준을 바닥으로 읽은 칸
                    t.SideVerdict[(int)PlacementGround.Evaluate(Field, legacy, out _)]++;
                    t.UpVerdict[(int)PlacementGround.Evaluate(Field, up, out _)]++;
                }
            }
        }

        // ── 조종·무대 도우미 ─────────────────────────────────────────────────

        static Vector3 Dir(float yawDeg, float pitchDeg) => Quaternion.Euler(-pitchDeg, yawDeg, 0f) * Vector3.forward;

        /// <summary>카메라를 눈 위치·방향으로 직접 놓고 미너의 조준을 한 번 돌린다 (AimRig.LookAt 은 위치를 못 옮긴다).</summary>
        void AimFrom(Vector3 eye, Vector3 dir)
        {
            bootstrap.PlayerCamera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(dir, Vector3.up));
            Miner.Tick(false, 0f);
        }

        void AimAt(Vector3 eye, Vector3 target) => AimFrom(eye, target - eye);

        /// <summary>정수 칸 범위 [min, min+size) 의 표본을 전부 같은 밀도로 쓴다 (칸 정렬 — 옛 SetBlock 과 같은 표본 범위).</summary>
        void SetCells(Vector3Int min, Vector3Int size, ushort density)
        {
            int n = WorldSettings.SamplesPerMeter;
            int i0 = min.x * n, j0 = (min.y - WorldSettings.MinY) * n, k0 = min.z * n;
            int i1 = (min.x + size.x) * n - 1, j1 = (min.y + size.y - WorldSettings.MinY) * n - 1, k1 = (min.z + size.z) * n - 1;
            for (int k = k0; k <= k1; k++)
            for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
                if (DensityField.InRange(i, j, k)) Field.Density[DensityField.Index(i, j, k)] = density;
            World.MarkDirtyRange(Mathf.Max(0, i0), Mathf.Max(0, j0), Mathf.Max(0, k0),
                Mathf.Min(DensityField.SX - 1, i1), Mathf.Min(DensityField.SY - 1, j1), Mathf.Min(DensityField.SZ - 1, k1));
        }

        void ClearCells(Vector3Int min, Vector3Int size) => SetCells(min, size, 0);

        /// <summary>
        /// 칸 범위 안 표본의 밀도를 부호 있는 거리 함수(양수 = 공기)로 다시 쓴다 — 지형 생성기가 둥근 면을 만드는 방식 그대로(표면이 0.5 등치면).
        /// 면에서 ±0.5m 안은 선형이라 표본 사이 보간이 표면 위치를 정확히 낸다.
        /// </summary>
        void StageSdf(Vector3Int min, Vector3Int size, System.Func<Vector3, float> sd)
        {
            int n = WorldSettings.SamplesPerMeter;
            int i0 = min.x * n, j0 = (min.y - WorldSettings.MinY) * n, k0 = min.z * n;
            int i1 = (min.x + size.x) * n - 1, j1 = (min.y + size.y - WorldSettings.MinY) * n - 1, k1 = (min.z + size.z) * n - 1;
            for (int k = k0; k <= k1; k++)
            for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                if (!DensityField.InRange(i, j, k)) continue;
                var c = new Vector3(WorldSettings.SampleCenter(i), WorldSettings.SampleCenterY(j), WorldSettings.SampleCenter(k));
                Field.Density[DensityField.Index(i, j, k)] = DensityScale.FromSignedDistance(sd(c));
            }
            World.MarkDirtyRange(Mathf.Max(0, i0), Mathf.Max(0, j0), Mathf.Max(0, k0),
                Mathf.Min(DensityField.SX - 1, i1), Mathf.Min(DensityField.SY - 1, j1), Mathf.Min(DensityField.SZ - 1, k1));
        }

        float EyeHeight => bootstrap.PlayerController.EyeHeight;

        static float Rnd(System.Random r, float a, float b) => a + (float)r.NextDouble() * (b - a);

        /// <summary>끝에서 표를 로그로 남기고 불일치·겨눈 칸 어긋남이 있으면 예시와 함께 실패시킨다.</summary>
        void Report(string title, params Tally[] tallies)
        {
            var sb = new StringBuilder("[검증] 조준 칸 레거시 오라클 — " + title + System.Environment.NewLine);
            sb.AppendLine(Tally.Header);
            foreach (var t in tallies)
            {
                sb.AppendLine(t.Row());
                if (t.IntendedChecked > 0) sb.AppendLine($"            └ 겨눈 칸 단언 {t.IntendedChecked}건 중 어긋남 {t.IntendedMiss}");
                if (t.LookingDown > 0 && t.SideWhileLookingDown > 0)
                    sb.AppendLine($"            └ 모양 위 내려다본 조준 {t.LookingDown} 중 옛 공식이 옆 칸(벽 앞 칸)을 고른 수 {t.SideWhileLookingDown} (그중 기울기 45~60° 띠 {t.SideWhileSteepBand})");
                foreach (var e in t.Examples) sb.AppendLine("            ! " + e);
                foreach (var e in t.DraftExamples) sb.AppendLine("            · " + e);
            }
            Debug.Log(sb.ToString());

            // 불일치를 먼저 전부 확인하고(이게 이 클래스의 본업이다) 그다음 겨눈 칸을 본다. 로그는 이미 찍었다.
            foreach (var t in tallies)
                Assert.AreEqual(0, t.Mismatch, $"[{t.Name}] 새 함수가 옛 칸과 다르다 — 예시: {string.Join(" | ", t.Examples)}");
            foreach (var t in tallies)
                Assert.AreEqual(0, t.IntendedMiss, $"[{t.Name}] 겨눈 칸과 다른 칸이 나왔다 — 예시: {string.Join(" | ", t.Examples)}");
        }

        // ══ 1. AimRig 바닥 조준 ═══════════════════════════════════════════════

        static readonly int[] FloorYs = { 0, -1, -2, -3, -5, -6, -10, -11, -12, -20, -25, -26, -35, -38, -45, -55, -62 };
        static readonly Facing[] Facings = { Facing.North, Facing.East, Facing.South, Facing.West };

        [UnityTest]
        public IEnumerator AimRig_바닥_조준은_모든_높이에서_옛_칸과_같고_겨눈_칸이다()
        {
            // 광산 윗면(y=0)부터 맵 최하단 바로 위(-62)까지, 4방위 — AimPlacementTests 가 쓰는 AimAtFloor 그대로.
            var tFloor = NewTally("AimAtFloor 4방위 × 17높이");
            for (int yi = 0; yi < FloorYs.Length; yi++)
            for (int fi = 0; fi < 4; fi++)
            {
                var cell = new Vector3Int(22 + (yi * 5 + fi * 11) % 34, FloorYs[yi], 26 + (fi % 2) * 12 + yi % 3);
                AimRig.AimAtFloor(bootstrap, cell, Facings[fi]);
                Probe(tFloor, cell);
            }

            // LookAtFloor 로 칸 안의 위치를 바꿔 가며 겨눈다: 안쪽(0.25~0.75)은 겨눈 칸이어야 하고, 가장자리·모서리(0.02, 0.98)는 옛 칸과 같기만 하면 된다 —
            // 칸 가장자리 2cm 는 복도 벽과 바닥이 만나는 모따기(둥글린 모서리)에 레이가 먼저 닿아 이웃 칸이 잡힐 수 있다(맞은 점이 이웃 칸 안이다).
            var tGrid = NewTally("LookAtFloor 칸 안쪽 3x3 격자");
            var tEdge = NewTally("LookAtFloor 칸 가장자리(2cm) 격자");
            var tNoise = NewTally("LookAtFloor 높이 ±1e-3 잡음");
            var tAbove = NewTally("바닥 위 점을 본 조준(레버 .74/.2)");
            float[] fr = { 0.02f, 0.25f, 0.5f, 0.75f, 0.98f };
            foreach (int y in new[] { 0, -7, -31 })
            {
                var cell = new Vector3Int(30, y, 30);
                AimRig.AimAtFloor(bootstrap, cell, Facing.North);
                foreach (float fx in fr)
                foreach (float fz in fr)
                {
                    bool edge = fx < 0.1f || fx > 0.9f || fz < 0.1f || fz > 0.9f;
                    AimRig.LookAt(bootstrap, new Vector3(cell.x + fx, cell.y, cell.z + fz));
                    if (edge) Probe(tEdge); else Probe(tGrid, cell);

                    AimRig.LookAt(bootstrap, new Vector3(cell.x + fx, cell.y + 0.74f, cell.z + fz));   // 레버를 보는 높이
                    Probe(tAbove);
                    AimRig.LookAt(bootstrap, new Vector3(cell.x + fx, cell.y + 0.2f, cell.z + fz));    // 언로더 칸을 보는 높이
                    Probe(tAbove);
                }
                foreach (float dy in new[] { -1e-3f, 1e-3f })
                {
                    AimRig.LookAt(bootstrap, new Vector3(cell.x + 0.5f, cell.y + dy, cell.z + 0.5f));
                    Probe(tNoise, cell);
                }
            }

            Report("AimRig 바닥 조준", tFloor, tGrid, tEdge, tNoise, tAbove);
            Assert.GreaterOrEqual(tFloor.Compared, 60, "AimAtFloor 조준이 대부분 표적이 없다 — 무대가 깨졌다");
            Assert.AreEqual(tFloor.Aims, tFloor.Compared, "AimAtFloor 는 항상 바닥을 맞혀야 한다");
            Assert.AreEqual(tFloor.Aims, tFloor.Floor, "AimAtFloor 는 항상 바닥(축 +y)으로 읽혀야 한다");
            Assert.AreEqual(0, tFloor.NearBoundary, "정수 평면 조준이 y 경계(정수+0.25) 근처에 걸렸다");
            Assert.AreEqual(0, tGrid.NearBoundary + tNoise.NearBoundary + tEdge.NearBoundary);
            Assert.AreEqual(3 * 9, tGrid.Compared, "칸 안쪽 조준은 항상 맞아야 한다");
            Assert.AreEqual(3 * 2, tNoise.Compared);
            Assert.GreaterOrEqual(tEdge.Compared, 3 * 16 - 2);
            yield return null;
        }

        // ══ 2. AimRig 벽 조준 · 복도 훑기 ════════════════════════════════════

        [UnityTest]
        public IEnumerator AimRig_벽_조준과_복도_훑기가_옛_칸과_같다()
        {
            // AimAtWall: 벽 앞 칸이 겨눈 칸 (바닥이 없는 칸을 조준하는 유일한 방법 — HotbarTests 가 쓴다).
            var tWall = NewTally("AimAtWall 4방위 × 6높이");
            int[] wallYs = { -1, -6, -12, -25, -40, -60 };
            for (int yi = 0; yi < wallYs.Length; yi++)
            for (int fi = 0; fi < 4; fi++)
            {
                var cell = new Vector3Int(24 + (yi * 7 + fi * 9) % 30, wallYs[yi], 27 + (fi % 2) * 12 + yi % 3);
                AimRig.AimAtWall(bootstrap, cell, Facings[fi]);
                Probe(tWall, cell);
            }

            // 복도 훑기: 폭 1 높이 2 의 좁은 복도 안에서 시선을 360° 가까이 돌린다. 바닥·천장·양옆 벽·끝 벽·그 모서리가 다 걸린다.
            var tCorr = NewTally("복도(북/동) 안 시선 훑기");
            foreach (var (from, facing) in new[] { (new Vector3Int(24, -6, 26), Facing.North), (new Vector3Int(30, -12, 40), Facing.East) })
            {
                AimRig.Corridor(World, from, facing, 8);
                AimRig.Stand(bootstrap, from, facing);
                Vector3 eye = bootstrap.PlayerCamera.transform.position;
                float baseYaw = (int)facing * 90f;
                for (int yaw = -80; yaw <= 80; yaw += 10)
                for (int pitch = -80; pitch <= 70; pitch += 10)
                {
                    AimFrom(eye, Dir(baseYaw + yaw, pitch));
                    Probe(tCorr);
                }
            }

            // 복도 한가운데에서 앞쪽 바닥을 거리별로 겨눈다 (AimPlacementTests 의 Q 홀드·보간 테스트 모양).
            var tAhead = NewTally("복도 앞 바닥 거리 1~4칸");
            {
                var from = new Vector3Int(44, -6, 40);
                AimRig.Corridor(World, from, Facing.North, 8);
                AimRig.Stand(bootstrap, from, Facing.North);
                for (int ahead = 1; ahead <= 4; ahead++)
                {
                    var cell = from + Facing.North.Delta() * ahead;
                    AimRig.LookAtFloor(bootstrap, cell);
                    Probe(tAhead, cell);
                }
            }

            // 한 단 높은 턱 윗면 (AimPlacementTests 의 Q 홀드 높이 점프 모양): 복도 4칸 앞에 칸 하나를 채우고 그 윗면 칸을 겨눈다 → 조준 칸 y 가 하나 높다.
            var tStep = NewTally("턱(한 단 솟은 칸) 윗면");
            foreach (var (stand, facing) in new[] { (new Vector3Int(44, -12, 26), Facing.North), (new Vector3Int(30, -20, 50), Facing.East) })
            {
                AimRig.Corridor(World, stand, facing, 5);
                AimRig.Stand(bootstrap, stand, facing);
                var stepBlock = stand + facing.Delta() * 4;
                SetCells(stepBlock, Vector3Int.one, DensityScale.Full);
                AimRig.LookAtFloor(bootstrap, stepBlock + Vector3Int.up);
                Probe(tStep, stepBlock + Vector3Int.up);
            }

            // 바닥이 없는 칸 (HotbarTests 의 "아래가 공기" 모양): 칸 아래를 비우고 앞 벽의 옆면을 본다 → 벽 앞 칸이 조준 칸이다.
            var tFloating = NewTally("바닥 없는 칸 (벽 옆면)");
            for (int fi = 0; fi < 4; fi++)
            for (int yi = 0; yi < 3; yi++)
            {
                var cell = new Vector3Int(22 + fi * 9 + yi * 2, -8 - yi * 9, 55 + (yi % 2));
                ClearCells(cell + Vector3Int.down, Vector3Int.one);
                AimRig.AimAtWall(bootstrap, cell, Facings[fi]);
                Probe(tFloating, cell);
            }

            Report("AimRig 벽 조준·복도", tWall, tCorr, tAhead, tStep, tFloating);
            Assert.AreEqual(2, tStep.Compared, "턱 윗면 조준이 빗나갔다");
            Assert.AreEqual(12, tFloating.Compared, "바닥 없는 칸 벽 조준이 빗나갔다");
            Assert.AreEqual(tWall.Aims, tWall.Compared);
            Assert.AreEqual(tWall.Aims, tWall.Wall, "AimAtWall 은 항상 옆면(축 ±x/±z)으로 읽혀야 한다");
            Assert.AreEqual(0, tWall.NearTieXZ + tWall.NearTieYH, "AimAtWall 조준이 동률 근처에 걸렸다");
            Assert.GreaterOrEqual(tCorr.Compared, 250, "복도 훑기가 표적을 충분히 못 맞혔다");
            Assert.Greater(tCorr.Floor, 0);
            Assert.Greater(tCorr.Wall, 0);
            Assert.Greater(tCorr.Ceiling, 0, "복도 훑기가 천장을 한 번도 안 맞혔다");
            yield return null;
        }

        // ══ 3. 방 안 전방위 ═══════════════════════════════════════════════════

        [UnityTest]
        public IEnumerator 방_안에서_사방을_훑어도_옛_칸과_같다_모서리와_천장_포함()
        {
            // 세 방(7x4x7 / 4x3x4 / 3x3x3), 방마다 눈 위치 셋(한가운데·벽 곁·모서리 곁), 시선을 yaw 10° × pitch 10° 간격으로.
            var rooms = new[]
            {
                (min: new Vector3Int(4, -12, 4), size: new Vector3Int(7, 4, 7), name: "방 7x4x7"),
                (min: new Vector3Int(16, -30, 4), size: new Vector3Int(4, 3, 4), name: "방 4x3x4"),
                (min: new Vector3Int(26, -45, 4), size: new Vector3Int(3, 3, 3), name: "방 3x3x3"),
            };
            var tallies = new List<Tally>();
            foreach (var room in rooms)
            {
                ClearCells(room.min, room.size);
                var t = NewTally(room.name + " (눈 3곳)");
                tallies.Add(t);
                float floorY = room.min.y;
                Vector3 c = new Vector3(room.min.x + room.size.x * 0.5f, floorY, room.min.z + room.size.z * 0.5f);
                Vector3[] eyes =
                {
                    new Vector3(c.x, floorY + EyeHeight, c.z),
                    new Vector3(room.min.x + 0.3f, floorY + 1.0f, c.z),
                    new Vector3(room.min.x + 0.25f, floorY + 0.5f, room.min.z + 0.25f),
                };
                foreach (var eye in eyes)
                for (int yaw = 0; yaw < 360; yaw += 10)
                for (int pitch = -80; pitch <= 80; pitch += 10)
                {
                    AimFrom(eye, Dir(yaw, pitch));
                    Probe(t);
                }
            }

            Report("방 안 전방위", tallies.ToArray());
            foreach (var t in tallies)
            {
                Assert.GreaterOrEqual(t.Compared, 1000, $"[{t.Name}] 표적을 충분히 못 맞혔다");
                Assert.Greater(t.Floor, 100, $"[{t.Name}] 바닥 조준이 적다");
                Assert.Greater(t.Wall, 100, $"[{t.Name}] 벽 조준이 적다");
                Assert.Greater(t.Ceiling, 50, $"[{t.Name}] 천장 조준이 적다");
            }
            yield return null;
        }

        // ══ 4. y 경계 · 광산 윗면 · 입구 착지면 ═══════════════════════════════

        [UnityTest]
        public IEnumerator 바닥_높이를_0_01m씩_바꿔도_조준_칸_y_가_정수_더하기_0_25_에서_갈린다()
        {
            // 평면 바닥의 높이 h 를 칸 바닥 평면 y0 에서 -0.8 ~ +0.9m 까지 바꿔 가며(밀도로 정확히 h 에 등치면을 놓는다) 위에서 내려다본다.
            // 기대 칸 y 는 레이캐스트와 무관하게 h 에서 직접 구한다: floor(h + 0.75). 경계(h = 0.25, -0.75)는 0.01m 이상 피해서 고른다.
            const int y0 = -18;
            var min = new Vector3Int(4, y0 - 2, 4);
            var size = new Vector3Int(9, 8, 9);
            float[] heights = { -0.80f, -0.76f, -0.74f, -0.60f, -0.50f, -0.30f, -0.10f, 0.00f, 0.10f, 0.20f, 0.24f, 0.26f, 0.30f, 0.40f, 0.50f, 0.60f, 0.74f, 0.76f, 0.90f };
            var t = NewTally("바닥 높이 h 스윕 (19단)");
            int notBuriedChecked = 0, draftBuried = 0, draftChecked = 0;
            var sb = new StringBuilder();
            sb.AppendLine("        h(m)    조준 칸 y   기대 y   y0+? 칸 판정(칸 y0)   초안 y");

            foreach (float h in heights)
            {
                float top = y0 + h;
                StageSdf(min, size, p => p.y - top);
                int expectY = y0 + FloorI(h + 0.75f);

                int rowAims = 0, rowY = int.MinValue;
                Vector3 eye = new Vector3(8.5f, top + 1.6f, 6.9f);   // 목표까지 사거리(5m) 안
                foreach (float tx in new[] { 6.2f, 7.3f, 8.5f, 9.7f, 10.8f })
                foreach (float tz in new[] { 6.4f, 7.5f, 8.6f, 9.7f, 10.7f })
                {
                    AimAt(eye, new Vector3(tx, top, tz));
                    var intended = new Vector3Int(FloorI(tx), expectY, FloorI(tz));
                    Probe(t, intended);
                    rowAims++;
                    if (!Miner.HasTarget) continue;
                    var cell = AimCell.FromHit(Miner.TargetPoint, Miner.TargetNormalF);
                    rowY = cell.y;

                    // 조준 칸과 지지 판정이 같은 말을 한다: 조준 칸은 절대 Buried 가 아니고, 표면이 0.25m 넘게 솟은 바닥이면 한 칸 아래(y0)가 Buried 다.
                    var verdict = PlacementGround.Evaluate(Field, cell, out _);
                    Assert.AreNotEqual(PlacementGround.Verdict.Buried, verdict, $"h={h}: 조준 칸 {cell} 이 Buried 다");
                    notBuriedChecked++;
                    if (h > 0.25f)
                    {
                        var below = new Vector3Int(cell.x, y0, cell.z);
                        Assert.AreEqual(PlacementGround.Verdict.Buried, PlacementGround.Evaluate(Field, below, out _), $"h={h}: 칸 y0 의 아래층 표본이 고체인데 Buried 가 아니다");
                        // 첫 초안은 이 파묻힌 칸을 겨눈다
                        var draft = Draft(Miner.TargetPoint, Miner.TargetNormalF);
                        draftChecked++;
                        if (PlacementGround.Evaluate(Field, draft, out _) == PlacementGround.Verdict.Buried) draftBuried++;
                    }
                }
                sb.AppendLine($"        {h,5:F2}   {rowY,8}   {expectY,6}   {PlacementGround.Evaluate(Field, new Vector3Int(8, y0, 8), out _),-10}   {(Miner.HasTarget ? Draft(Miner.TargetPoint, Miner.TargetNormalF).y : 0)}");
                Assert.AreEqual(25, rowAims);
            }
            sb.AppendLine($"        조준 칸이 Buried 가 아님을 확인한 조준 {notBuriedChecked}건 / 표면이 y0+0.25 보다 높은 바닥에서 초안 칸이 Buried 였던 수 {draftBuried}/{draftChecked}");
            Report("바닥 높이 h 스윕", t);
            Debug.Log(sb.ToString());

            Assert.AreEqual(19 * 25, t.Compared, "평면 바닥은 모든 조준이 맞아야 한다");
            Assert.AreEqual(t.Compared, t.IntendedChecked);
            Assert.Greater(draftBuried, 0, "초안이 어긋나는 사례(표면이 0.25~0.5m 솟은 바닥)가 재현되지 않았다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 광산_윗면_y0_과_입구_착지면을_겨눠도_옛_칸과_같고_겨눈_칸이다()
        {
            // 광산 윗면: 자연 지표(표본 0.75 + 맵 밖 0.25 → 등치면 y=0). 위에서 내려다본다.
            var tTop = NewTally("광산 윗면 y=0 (3곳 × 5x5)");
            foreach (var (bx, bz) in new[] { (10, 12), (33, 20), (58, 47) })
            foreach (float fx in new[] { 0.05f, 0.3f, 0.5f, 0.7f, 0.95f })
            foreach (float fz in new[] { 0.05f, 0.3f, 0.5f, 0.7f, 0.95f })
            {
                var target = new Vector3(bx + fx, 0f, bz + fz);
                AimAt(new Vector3(target.x, 1.7f, target.z - 1.6f), target);
                Probe(tTop, new Vector3Int(bx, 0, bz));
            }

            // 입구 착지면: 트렌치 x∈[11,15) z∈[30,33) 의 평평한 바닥 y=-5. 눈은 착지면 한가운데.
            var tLand = NewTally("입구 착지면 y=-5 격자");
            var eyeL = new Vector3(12.5f, -5f + 1.6f, 31.5f);
            // 목표 좌표는 정수가 아니게 둔다 — 수평 좌표가 칸 경계 정확히 위면 어느 이웃이 잡히든 맞는 조준이라 "겨눈 칸" 을 단언할 수 없다.
            // 경계 위 조준은 따로 옛 칸과 같기만 확인한다(아래 tLandBoundary).
            foreach (float tx in new[] { 11.3f, 12.3f, 13.6f, 14.7f })
            foreach (float tz in new[] { 30.3f, 30.7f, 31.3f, 31.7f, 32.4f, 32.8f })
            {
                AimAt(eyeL, new Vector3(tx, -5f, tz));
                Probe(tLand, new Vector3Int(FloorI(tx), -5, FloorI(tz)));
            }
            var tLandBoundary = NewTally("입구 착지면 칸 경계 위 조준(비교만)");
            foreach (float tx in new[] { 12f, 13f, 14f })
            foreach (float tz in new[] { 31f, 32f })
            {
                AimAt(eyeL, new Vector3(tx, -5f, tz));
                Probe(tLandBoundary);
            }

            // 입구 트렌치 안 전방위: 경사로 구간(박스에 가려 표적이 없을 수 있다)·옆 벽(z=30, 33)·끝 벽(x=15)·착지면이 다 걸린다.
            var tTrench = NewTally("입구 트렌치 안 전방위");
            for (int yaw = 0; yaw < 360; yaw += 10)
            for (int pitch = -80; pitch <= 60; pitch += 10)
            {
                AimFrom(eyeL, Dir(yaw, pitch));
                Probe(tTrench);
            }

            Report("광산 윗면·입구", tTop, tLand, tLandBoundary, tTrench);
            Assert.AreEqual(tTop.Aims, tTop.Compared, "광산 윗면은 항상 맞아야 한다");
            Assert.AreEqual(tTop.Aims, tTop.Floor);
            Assert.AreEqual(tLand.Aims, tLand.Compared, "착지면은 항상 맞아야 한다");
            Assert.AreEqual(tLandBoundary.Aims, tLandBoundary.Compared);
            Assert.AreEqual(0, tTop.NearBoundary + tLand.NearBoundary, "정수 평면 조준이 y 경계 근처에 걸렸다");
            Assert.Greater(tTrench.Compared, 150, "트렌치 안 훑기가 표적을 충분히 못 맞혔다");
            yield return null;
        }

        // ══ 5. 둥근 바닥 · 비탈 ═══════════════════════════════════════════════

        [UnityTest]
        public IEnumerator 둥근_바닥과_비탈에서도_옛_칸과_같다_옆_칸을_고르는_경우를_센다()
        {
            // 방 하나(9x14x9)에 모양을 바꿔 가며 쓰고 무작위로 훑는다. 모양은 전부 SDF(면 위 0.5 등치면)다.
            const int y0 = -28;
            var min = new Vector3Int(4, y0 - 7, 4);
            var size = new Vector3Int(9, 14, 9);
            const float cx = 8.5f, cz = 8.5f;
            Vector3 center = new Vector3(cx, y0, cz);

            // 세 번째 항목은 SDF 를 쓴 뒤 추가로 실행할 무대 작업(null 이면 없음) — 진짜 곡괭이·드릴 구 깎기(TerrainCarver)로 바닥에 구멍을 파는 데 쓴다.
            // SDF 구덩이는 이상적인 구라서, 플레이어가 실제로 만드는 울퉁불퉁한 구 모양(겹친 구, 밀도가 구 모양 바닥까지만 깎인 표면)은 이쪽으로 따로 본다.
            Vector3[] carveCenters =
            {
                new Vector3(cx - 1.0f, y0 + 0.1f, cz), new Vector3(cx + 0.3f, y0, cz + 0.6f),
                new Vector3(cx + 1.1f, y0 - 0.1f, cz - 0.7f), new Vector3(cx - 0.4f, y0 + 0.2f, cz - 1.5f),
            };
            float[] carveRadii = { Miner.CarveRadius, Miner.CarveRadius, Miner.CarveRadius, 1.6f };   // 곡괭이 구 셋 + 드릴 구 하나(겹친다)
            Vector3[] cornerCenters = { new Vector3(5.0f, y0 + 0.1f, 6.5f), new Vector3(6.5f, y0 + 0.1f, 5.0f) };   // 방 벽(x=4, z=4) 바닥 모서리를 물어뜯는 구
            float[] cornerRadii = { 1.6f, Miner.CarveRadius };

            System.Action CarveAll(Vector3[] centers, float[] radii) => () =>
            {
                var carver = new TerrainCarver();
                var result = new CarveResult();
                for (int c = 0; c < centers.Length; c++)
                {
                    carver.Carve(World, centers[c], radii[c], 1000f, PickaxeTier.Drill, null, null, result);
                    Assert.Greater(result.ChangedSamples, 0, $"구 깎기 {c} 가 아무것도 못 깎았다 — 무대 문제");
                }
            };

            var shapes = new List<(string name, System.Func<Vector3, float> sd, System.Action post)>
            {
                ("평면(정수 높이)", p => p.y - y0, null),
                ("구덩이 R=1.6 (반구)", p => Mathf.Max(p.y - y0, 1.6f - (p - center).magnitude), null),
                ("구덩이 R=0.9 (좁은 구멍)", p => Mathf.Max(p.y - y0, 0.9f - (p - center).magnitude), null),
                ("둔덕 R=1.2", p => Mathf.Min(p.y - y0, (p - (center + Vector3.down * 0.2f)).magnitude - 1.2f), null),
                ("비탈 15°", Slope(0.2679f, y0, cx), null),
                ("비탈 30°", Slope(0.5774f, y0, cx), null),
                ("비탈 45° (동률 경계)", Slope(1.0f, y0, cx), null),
                ("비탈 60°", Slope(1.7321f, y0, cx), null),
                ("비탈 75°", Slope(3.7321f, y0, cx), null),
                ("깎은 구멍 4개 (Carver, 겹침)", p => p.y - y0, CarveAll(carveCenters, carveRadii)),
                ("깎은 구멍 2개 (Carver, 벽 모서리)", p => p.y - y0, CarveAll(cornerCenters, cornerRadii)),
            };

            // 옆 칸 선택을 셀 때는 모양 위에 맞은 점만 본다 — 방 벽(x,z = 4, 13)·천장에 맞은 조준은 진짜 벽이다.
            var interior = new Bounds(new Vector3(cx, y0, cz), new Vector3(8f, 100f, 8f));

            var rng = new System.Random(20261004);
            var all = new List<Tally>();
            var downs = new List<Tally>();
            foreach (var shape in shapes)
            {
                StageSdf(min, size, shape.sd);
                shape.post?.Invoke();
                var tDown = NewTally(shape.name + " ↓");
                var tFree = NewTally(shape.name + " 전방위");
                var tIn = NewTally(shape.name + " 고체 안");
                all.Add(tDown); all.Add(tFree); all.Add(tIn);
                downs.Add(tDown);

                // 눈 위치: 방 안 무작위, 표면 아래(고체)는 걸러낸다.
                int guard = 0;
                for (int i = 0; i < 400 && guard < 100000; guard++)
                {
                    var eye = new Vector3(Rnd(rng, cx - 3.3f, cx + 3.3f), Rnd(rng, y0 - 1.2f, y0 + 4.5f), Rnd(rng, cz - 3.3f, cz + 3.3f));
                    if (Field.Sample(eye) >= 0.35f) continue;
                    AimFrom(eye, Dir(Rnd(rng, 0f, 360f), Rnd(rng, -85f, -8f)));
                    Probe(tDown, lookingDown: true, region: interior);
                    i++;
                }
                guard = 0;
                for (int i = 0; i < 200 && guard < 100000; guard++)
                {
                    var eye = new Vector3(Rnd(rng, cx - 3.3f, cx + 3.3f), Rnd(rng, y0 - 1.2f, y0 + 4.5f), Rnd(rng, cz - 3.3f, cz + 3.3f));
                    if (Field.Sample(eye) >= 0.35f) continue;
                    AimFrom(eye, Dir(Rnd(rng, 0f, 360f), Rnd(rng, -85f, 60f)));
                    Probe(tFree);
                    i++;
                }
                guard = 0;
                for (int i = 0; i < 30 && guard < 100000; guard++)
                {
                    var eye = new Vector3(Rnd(rng, cx - 3.3f, cx + 3.3f), Rnd(rng, y0 - 1.2f, y0 + 4.5f), Rnd(rng, cz - 3.3f, cz + 3.3f));
                    if (Field.Sample(eye) < 0.5f) continue;   // 고체 안에서 시작하는 조준 — 법선 0 으로 읽는다
                    AimFrom(eye, Dir(Rnd(rng, 0f, 360f), Rnd(rng, -85f, 60f)));
                    Probe(tIn);
                    i++;
                }
            }

            Report("둥근 바닥·비탈", all.ToArray());

            // 판단용 요약: 모양 위를 내려다본 조준이 옆 칸(벽 앞 칸)을 고른 경우, 두 후보 — 옛 칸(옆)과 같은 조준을 바닥으로 읽은 칸(위) — 의 지지 판정 분포.
            // 지지 판정이 "칸이 비었나 + 바닥이 있나" 를 말해 주므로, 어느 칸이 그 조준이 가리키려던 자리에 가까운지 가를 근거가 된다.
            var sb = new StringBuilder("[검증] 모양 위를 내려다본 조준이 옆 칸(벽 앞 칸)을 고른 경우 — 판단 자료 (방 벽·천장에 맞은 조준은 뺐다)" + System.Environment.NewLine);
            sb.AppendLine("        모양                      내려다봄  옆칸선택  45~60°띠 │ 옛(옆 칸)  Ok/Buried/NoFloor/Uneven │ 바닥으로 읽은 칸  Ok/Buried/NoFloor/Uneven");
            var roundSum = new Tally("둥근 모양 합계 (SDF)");
            var carvedSum = new Tally("깎은 구멍 합계 (Carver)");
            var slopeSum = new Tally("비탈 합계");
            foreach (var t in downs)
            {
                sb.AppendLine($"        {t.Name,-34} {t.LookingDown,6} {t.SideWhileLookingDown,8} {t.SideWhileSteepBand,8} │ {VerdictRow(t.SideVerdict),-28} │ {VerdictRow(t.UpVerdict)}");
                (t.Name.StartsWith("비탈") ? slopeSum : t.Name.StartsWith("깎은") ? carvedSum : t.Name.StartsWith("평면") ? new Tally("-") : roundSum).Add(t);
            }
            foreach (var sum in new[] { roundSum, carvedSum, slopeSum })
                sb.AppendLine($"        {sum.Name,-34} {sum.LookingDown,6} {sum.SideWhileLookingDown,8} {sum.SideWhileSteepBand,8} │ {VerdictRow(sum.SideVerdict),-28} │ {VerdictRow(sum.UpVerdict)}");
            Debug.Log(sb.ToString());

            var totalCompared = 0;
            foreach (var t in all) totalCompared += t.Compared;
            Assert.GreaterOrEqual(totalCompared, 4000, "둥근 바닥·비탈 훑기가 표적을 충분히 못 맞혔다");
            Assert.Greater(roundSum.SideWhileLookingDown, 0, "둥근 모양 위에서 옆 칸을 고르는 경우가 한 번도 없다 — 무대가 너무 평평하다");
            Assert.Greater(carvedSum.LookingDown, 300, "깎은 구멍 위를 내려다본 조준이 너무 적다");
            yield return null;
        }

        /// <summary>판정 분포 한 줄: Ok/Buried/NoFloor/Uneven (OutOfMine 은 광산 안 칸만 부르므로 늘 0 이다).</summary>
        static string VerdictRow(int[] v) => $"{v[0]}/{v[1]}/{v[2]}/{v[3]}";

        /// <summary>y = y0 + s·(x - cx) 비탈의 SDF (양수 = 공기, 위쪽).</summary>
        static System.Func<Vector3, float> Slope(float s, float y0, float cx)
        {
            float inv = 1f / Mathf.Sqrt(1f + s * s);
            return p => ((p.y - y0) - s * (p.x - cx)) * inv;
        }

        // ══ 6. 광맥 면 ════════════════════════════════════════════════════════

        [UnityTest]
        public IEnumerator 광맥_면을_2_2m_앞에서_훑어도_옛_칸과_같고_겨눈_칸이다()
        {
            // 자연 광맥 셋을 찾아(밀도 장 직접 스캔) 정면에 방을 파고, 광맥 면을 격자로 겨눈다. 광맥 면은 정수 평면 z=origin.z 의 벽이다.
            var veins = FindVeins(3);
            Assert.GreaterOrEqual(veins.Count, 2, "자연 광맥을 못 찾았다");

            var tallies = new List<Tally>();
            int veinHits = 0;
            foreach (var origin in veins)
            {
                var t = NewTally($"광맥 {origin} 면 격자");
                var tb = NewTally($"광맥 {origin} 칸 경계 위(비교만)");
                tallies.Add(t);
                tallies.Add(tb);
                ClearCells(new Vector3Int(origin.x - 1, origin.y - 1, origin.z - 5), new Vector3Int(5, 5, 5));
                var eye = new Vector3(origin.x + 1.5f, origin.y + 1.5f, origin.z - 2.2f);   // MachineTests 의 광맥 조준과 같은 거리·높이

                // 면 위 칸 안쪽(경계에서 0.25m)을 겨눈다 → 겨눈 칸은 면 앞 칸 (floor(x), floor(y), z-1).
                for (float fx = -0.25f; fx <= 3.25f; fx += 0.5f)
                for (float fy = -0.25f; fy <= 3.25f; fy += 0.5f)
                {
                    var target = new Vector3(origin.x + fx, origin.y + fy, origin.z);
                    AimAt(eye, target);
                    Probe(t, new Vector3Int(FloorI(target.x), FloorI(target.y), origin.z - 1));
                    if (Miner.HasTarget && VeinDistribution.IsVein(Miner.TargetType)) veinHits++;
                }

                // 칸 경계 정확히 위(수평 좌표가 정수)를 겨눈다 → 이웃 어느 쪽이든 맞는 조준이라 겨눈 칸은 단언하지 않고 옛 칸과 같기만 본다.
                for (float fx = 0f; fx <= 3f; fx += 1f)
                for (float fy = 0f; fy <= 3f; fy += 1f)
                {
                    AimAt(eye, new Vector3(origin.x + fx, origin.y + fy, origin.z));
                    Probe(tb);
                }
            }

            Report("광맥 면", tallies.ToArray());
            Debug.Log($"[검증] 광맥 면 조준 중 광맥 재질을 맞힌 수 {veinHits}");
            foreach (var t in tallies) Assert.AreEqual(t.Aims, t.Compared, $"[{t.Name}] 광맥 면 조준이 빗나갔다");
            Assert.Greater(veinHits, 50, "광맥 재질을 맞힌 조준이 너무 적다 — 광맥 면을 겨누지 못했다");
            yield return null;
        }

        /// <summary>
        /// 밀도 장을 직접 훑어 자연 광맥 원점을 최대 count 개 찾는다 — 얕은 데서부터, 서로 높이가 12칸 이상 다른 것만(깊이마다 지층·광맥 종류가 다르다).
        /// 깊이 4 이하·맵 안쪽·입구 트렌치 밖.
        /// </summary>
        List<Vector3Int> FindVeins(int count)
        {
            var found = new List<Vector3Int>();
            var seen = new HashSet<Vector3Int>();
            int n = WorldSettings.SamplesPerMeter;
            for (int j = DensityField.SY - 1; j >= 0 && found.Count < count; j -= n)
            for (int k = 8 * n; k < DensityField.SZ - 8 * n && found.Count < count; k += n)
            for (int i = 8 * n; i < DensityField.SX - 8 * n && found.Count < count; i += n)
            {
                int idx = DensityField.Index(i, j, k);
                if (Field.Density[idx] < DensityScale.Iso || !VeinDistribution.IsVein((BlockType)Field.Material[idx])) continue;
                int x = i / n, y = WorldSettings.MinY + j / n, z = k / n;
                if (y > -4) continue;
                if (x < 20 && z > 22 && z < 40) continue;   // 입구 트렌치 근처
                if (!VeinDistribution.TryGetVeinOrigin(x, y, z, World.seed, out var origin, out _)) continue;
                if (!seen.Add(origin)) continue;
                bool apart = true;
                foreach (var f in found) if (Mathf.Abs(f.y - origin.y) < 12) { apart = false; break; }
                if (apart && origin.x >= 8 && origin.x + 4 < WorldSettings.SizeX - 4 && origin.z >= 8 && origin.y >= WorldSettings.MinY + 4 && origin.y + 5 < -2)
                    found.Add(origin);
            }
            return found;
        }
    }
}
