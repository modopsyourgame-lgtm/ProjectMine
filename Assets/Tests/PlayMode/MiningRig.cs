using System;
using ProjectMine.Game;
using ProjectMine.Player;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// B-1 구 깎기 PlayMode 테스트가 같이 쓰는 무대·조종 도우미.
    ///
    /// EditMode 의 TerrainTestHelpers 는 어셈블리가 달라 못 쓴다 — 필요한 만큼만 여기 옮겼다(표본 중심이 [min,max) 안인 표본을 고른다는
    /// 규약이 다르다: 경계가 표본 중심과 겹쳐도 개수가 안 흔들린다).
    ///
    /// 무대(<see cref="Stage"/>)는 "균질한 고체 덩어리 + 그 안의 공기 방" 이다. 방 안에서 +x 벽을 바라보면 지형 생성의 광석 덩어리·광맥·암반이
    /// 측정에 섞이지 않는다. 카메라는 직접 놓는다(이동 컨트롤러는 꺼 두고 PlayerMiner.Tick 을 손으로 부른다).
    /// </summary>
    public static class MiningRig
    {
        /// <summary>PlayerMiner 의 20Hz 틱 간격 (carveTickHz=20). 이 dt 로 Tick 을 한 번 부르면 깎기 틱이 정확히 한 번 돈다.</summary>
        public const float TickDt = 0.05f;

        // ── 표본 편집 ──

        /// <summary>표본 중심이 [min, max) 안인 표본의 인덱스 범위. 범위가 비면 false.</summary>
        public static bool SampleRange(Vector3 min, Vector3 max, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1)
        {
            const float h = WorldSettings.SampleSize;
            i0 = Mathf.Max(0, Mathf.CeilToInt(min.x / h - 0.5f));
            i1 = Mathf.Min(DensityField.SX - 1, Mathf.CeilToInt(max.x / h - 0.5f) - 1);
            j0 = Mathf.Max(0, Mathf.CeilToInt((min.y - WorldSettings.MinY) / h - 0.5f));
            j1 = Mathf.Min(DensityField.SY - 1, Mathf.CeilToInt((max.y - WorldSettings.MinY) / h - 0.5f) - 1);
            k0 = Mathf.Max(0, Mathf.CeilToInt(min.z / h - 0.5f));
            k1 = Mathf.Min(DensityField.SZ - 1, Mathf.CeilToInt(max.z / h - 0.5f) - 1);
            return i0 <= i1 && j0 <= j1 && k0 <= k1;
        }

        public static int ForEachSample(Vector3 min, Vector3 max, Action<int, int, int, int> action)
        {
            if (!SampleRange(min, max, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1)) return 0;
            int count = 0;
            for (int j = j0; j <= j1; j++)
            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
            {
                action(DensityField.Index(i, j, k), i, j, k);
                count++;
            }
            return count;
        }

        static void Dirty(VoxelWorld world, Vector3 min, Vector3 max)
        {
            if (SampleRange(min, max, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1))
                world.MarkDirtyRange(i0, j0, k0, i1, j1, k1);
        }

        /// <summary>상자 안 표본을 꽉 채우고(밀도 1) 재질을 mat 으로 — 균질한 고체.</summary>
        public static void SolidBox(VoxelWorld world, Vector3 min, Vector3 max, BlockType mat)
        {
            ForEachSample(min, max, (n, i, j, k) =>
            {
                world.Field.Density[n] = DensityScale.Full;
                world.Field.Material[n] = (byte)mat;
            });
            Dirty(world, min, max);
        }

        /// <summary>상자 안 표본의 밀도를 0 으로 — 공기 방. 재질은 그대로다(밀도 0 인 표본의 재질은 안 쓰인다).</summary>
        public static void ClearBox(VoxelWorld world, Vector3 min, Vector3 max)
        {
            ForEachSample(min, max, (n, i, j, k) => world.Field.Density[n] = 0);
            Dirty(world, min, max);
        }

        /// <summary>상자 안 표본의 재질만 바꾼다 (밀도는 그대로).</summary>
        public static void FillMaterial(VoxelWorld world, Vector3 min, Vector3 max, BlockType mat)
        {
            ForEachSample(min, max, (n, i, j, k) => world.Field.Material[n] = (byte)mat);
            Dirty(world, min, max);
        }

        /// <summary>상자 안에서 pick(i,j,k) 가 참인 표본의 재질만 바꾼다 — 광석을 가는 격자 무늬로 섞어 "부피 비율 f" 를 만든다.</summary>
        public static int FillMaterialWhere(VoxelWorld world, Vector3 min, Vector3 max, BlockType mat, Func<int, int, int, bool> pick)
        {
            int changed = 0;
            ForEachSample(min, max, (n, i, j, k) =>
            {
                if (!pick(i, j, k)) return;
                world.Field.Material[n] = (byte)mat;
                changed++;
            });
            Dirty(world, min, max);
            return changed;
        }

        /// <summary>이 재질 표본의 질량(밀도 합 x 표본 부피, m³) — 맵 전체. 깎기 전후의 차이가 "깎인 그 재질의 부피" 다 (정수 합이라 정확하다).</summary>
        public static double MaterialMass(VoxelWorld world, BlockType mat)
        {
            long sum = 0;
            var density = world.Field.Density;
            var material = world.Field.Material;
            byte m = (byte)mat;
            for (int n = 0; n < density.Length; n++)
                if (material[n] == m) sum += density[n];
            return sum * (double)DensityScale.Inverse * WorldSettings.SampleVolume;
        }

        public static double TotalMass(VoxelWorld world) => world.Field.TotalMass();

        // ── 카메라 ──

        public static void LookDir(GameBootstrap b, Vector3 eye, Vector3 dir)
        {
            Vector3 up = Mathf.Abs(Vector3.Dot(dir.normalized, Vector3.up)) > 0.99f ? Vector3.forward : Vector3.up;
            b.PlayerCamera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(dir, up));
        }

        public static void LookFrom(GameBootstrap b, Vector3 eye, Vector3 target) => LookDir(b, eye, target - eye);

        /// <summary>
        /// 플레이어 몸을 눈 위치 eye 아래로 옮긴다 (카메라는 몸의 자식이다). 조준만 따지는 테스트는 카메라만 옮기면 되지만, HUD 안내처럼
        /// 몸의 위치를 보는 것(상점 앞의 "[E] 상점" 상호작용 힌트가 굴착 사유보다 먼저다)이 끼는 테스트는 몸도 광산으로 옮겨야 한다.
        /// CharacterController 가 켜진 채 position 을 바꾸면 다음 Move 가 옛 위치로 되돌리므로 껐다 켠다.
        /// </summary>
        public static void PlacePlayer(GameBootstrap b, Vector3 eye)
        {
            var player = b.PlayerController.transform;
            var cc = player.GetComponent<CharacterController>();
            bool was = cc != null && cc.enabled;
            if (was) cc.enabled = false;
            player.position = eye - new Vector3(0f, b.PlayerController.EyeHeight, 0f);
            if (was) cc.enabled = true;
            Physics.SyncTransforms();
        }

        // ── 무대 ──

        /// <summary>
        /// 균질한 호스트 덩어리 안에 공기 방을 판 무대. 방의 +x 쪽 끝이 벽(x = WallX)이고 그 너머는 호스트 고체다.
        /// 카메라를 방 안에서 +x 로 겨누면 벽에 맞는다. 호스트 덩어리의 세로 폭은 구 지지 반지름(드릴 2.1m)보다 충분히 넓다.
        /// </summary>
        public sealed class Stage
        {
            public readonly GameBootstrap B;
            public readonly BlockType Host;
            public readonly float WallX, Yc, Zc;
            readonly float hostMaxX;

            public VoxelWorld World => B.World;

            /// <param name="yc">방 중심 높이. 호스트 재질이 그 깊이의 지층과 같은 곳을 골라야 광석 경도가 호스트와 같다(광석은 깊이의 지층 경도를 따른다).</param>
            public Stage(GameBootstrap b, BlockType host, float yc, float zc = 46f, float wallX = 30f,
                         float chamberLength = 14f, float halfHeight = 2.4f, float halfWidth = 3.5f, float hostHalfHeight = 5.5f)
            {
                B = b;
                Host = host;
                WallX = wallX;
                Yc = yc;
                Zc = zc;
                hostMaxX = 64f;

                SolidBox(World, new Vector3(wallX - chamberLength - 2f, yc - hostHalfHeight, zc - 8f),
                                new Vector3(hostMaxX, yc + hostHalfHeight, zc + 8f), host);
                ClearBox(World, new Vector3(wallX - chamberLength, yc - halfHeight, zc - halfWidth),
                                new Vector3(wallX, yc + halfHeight, zc + halfWidth));
            }

            /// <summary>벽 앞 standOff 미터에서 +x 를 보는 눈 위치 (dy/dz 만큼 비켜서).</summary>
            public Vector3 EyeAt(float standOff = 4f, float dy = 0f, float dz = 0f) => new Vector3(WallX - standOff, Yc + dy, Zc + dz);

            public Vector3 WallPoint(float dy = 0f, float dz = 0f) => new Vector3(WallX, Yc + dy, Zc + dz);

            /// <summary>호스트 덩어리 중 터널이 지나갈 구역(벽 뒤)의 경계.</summary>
            public Vector3 TunnelMin(float margin = 0f) => new Vector3(WallX + margin, Yc - 5.5f, Zc - 8f);
            public Vector3 TunnelMax => new Vector3(hostMaxX, Yc + 5.5f, Zc + 8f);

            /// <summary>눈을 e 에 두고 +x 를 겨눈다 (조준 한 번 갱신).</summary>
            public void Aim(Vector3 eye)
            {
                LookDir(B, eye, Vector3.right);
                B.Miner.Tick(false, 0f);
            }
        }

        // ── 조종 ──

        /// <summary>
        /// 카메라를 dir 방향으로 전진시켜 조준점까지 거리를 standOff 로 유지한다 — 터널을 파며 앞으로 걸어 나가는 사람.
        /// 지형만 보고 움직이므로(밀도 레이마칭) 메쉬·콜라이더 재생성을 기다릴 필요가 없다.
        /// </summary>
        public sealed class Pilot
        {
            readonly GameBootstrap b;
            readonly Vector3 dir;
            readonly float standOff;
            public Vector3 Eye { get; private set; }

            public Pilot(GameBootstrap b, Vector3 eye, Vector3 dir, float standOff = 1.5f)
            {
                this.b = b;
                this.dir = dir.normalized;
                this.standOff = standOff;
                Eye = eye;
                LookDir(b, Eye, this.dir);
            }

            /// <summary>눈을 앞으로 당기고 카메라를 놓는다. 조준할 지형이 있으면 true.</summary>
            public bool Follow()
            {
                bool hit = VoxelRaycast.Raycast(b.World, Eye, dir, 8f, out var h);
                if (hit && h.Distance > standOff) Eye += dir * (h.Distance - standOff);
                LookDir(b, Eye, dir);
                return hit;
            }
        }

        /// <summary>
        /// 깎기 틱을 장부에 모은다. PlayerMiner.LastCarve 는 틱마다 덮어쓰이므로 Tick 한 번에 깎기 틱이 정확히 한 번 도는
        /// dt(<see cref="TickDt"/>)로만 부른다 — 틱 수가 안 맞으면 알려 준다.
        /// </summary>
        public sealed class Ledger
        {
            readonly PlayerMiner miner;
            int lastTickCount;

            public int Ticks;
            public double Removed;
            public readonly double[] ByMaterial = new double[256];

            /// <summary>한 틱에 깎인 최대 부피 (m³) — 한 틱에 아이템이 여러 개 나올 만한 큰 틱이 있었는지 본다.</summary>
            public double MaxTickRemoved;

            /// <summary>한 번이라도 구 안에 못 깎은 고체 표본이 있었는가 (암반 걸침 확인용).</summary>
            public bool SawSkippedSolid;

            public Ledger(PlayerMiner miner)
            {
                this.miner = miner;
                lastTickCount = miner.CarveTickCount;
            }

            /// <summary>좌클릭을 쥔 채 깎기 틱 하나. 틱이 안 돌았으면(못 깎는 곳) false.</summary>
            public bool Step()
            {
                miner.Tick(true, TickDt);
                int now = miner.CarveTickCount;
                if (now == lastTickCount) return false;
                if (now != lastTickCount + 1)
                    throw new InvalidOperationException($"Tick 한 번에 깎기 틱이 {now - lastTickCount}번 돌았다 — 장부는 한 번일 때만 정확하다");
                lastTickCount = now;
                Ticks++;
                var r = miner.LastCarve;
                Removed += r.RemovedVolume;
                if (r.RemovedVolume > MaxTickRemoved) MaxTickRemoved = r.RemovedVolume;
                for (int m = 0; m < 256; m++) ByMaterial[m] += r.VolumeByMaterial[m];
                if (r.SkippedSolidSamples > 0) SawSkippedSolid = true;
                return true;
            }
        }

        /// <summary>
        /// eye 에서 dir 로 전진하며 판다. 조준이 없어지거나 못 깎는 곳이거나 stop 이 참이거나 maxTicks 에 닿으면 끝낸다.
        /// 끝낸 이유를 돌려준다.
        /// </summary>
        public static string DigLine(GameBootstrap b, Ledger ledger, Vector3 eye, Vector3 dir, Func<PlayerMiner, bool> stop, int maxTicks)
        {
            var pilot = new Pilot(b, eye, dir);
            var miner = b.Miner;
            for (int t = 0; t < maxTicks; t++)
            {
                pilot.Follow();
                ledger.Step();
                if (!miner.HasTarget) return "조준 없음";
                if (!miner.TargetBreakable) return $"못 깎음({miner.Blocker})";
                if (stop != null && stop(miner)) return "정지 조건";
            }
            return "틱 상한";
        }

        /// <summary>깎기 전용 장비를 맞춘다 — 곡괭이 티어를 쥐고 인벤을 비운다 (테스트 무대는 광석을 넉넉히 받을 수 있어야 한다).</summary>
        public static void Equip(GameBootstrap b, PickaxeTier tier)
        {
            b.Miner.pickaxe = tier;
            b.Inventory.Clear();
        }

        /// <summary>테스트가 쓰는 부트스트랩 셋업 — 입력·UI 쪽 갱신이 PlayerMiner.Tick 에 끼어들지 않게 끈다. Tick 은 테스트가 직접 부른다.</summary>
        public static void QuietBootstrap(GameBootstrap b)
        {
            b.PlayerController.enabled = false;
            b.Panning.enabled = false;
            b.Interactor.enabled = false;
            b.Cheats.enabled = false;
            b.Pause.enabled = false;
            b.Miner.enabled = false;   // Update 가 매 프레임 Tick(false) 를 불러 굴착 상태를 지우지 못하게
        }

        /// <summary>지형 한 점의 위(+y)로 눈을 올려 아래를 비스듬히 본다 — 지표(y=0) 위의 한 점을 겨눈다.</summary>
        public static void AimAtSurface(GameBootstrap b, Vector3 point, float back = 1.6f, float up = 1.6f)
        {
            LookFrom(b, point + new Vector3(0f, up, -back), point);
            b.Miner.Tick(false, 0f);
        }
    }
}
