using System.Collections.Generic;
using ProjectMine.Game;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 광맥·추출기 테스트 무대 — 7개 테스트 파일에 복사돼 있던 <c>FindVein</c>/<c>DigExtractorCell</c>/광맥 조준과 가짜 광맥 심기의 **단일 출처**.
    /// 복사본들은 두 갈래였고 그 차이가 선택되는 광맥(광종)을 바꾸므로 그대로 옵션으로 보존했다:
    ///
    /// <code>
    ///   갈래            스캔 순서                  광맥 원점 조회                         쓰는 곳(옛)
    ///   DeepFirst      y = MinY → -1, z, x         World.TryGetVeinOriginAt (치트 포함)    Conveyor/Placement/Demolition/Hotbar/AimPlacement
    ///   ShallowFirst   y = -1 → MinY, z, x         VeinDistribution.TryGetVeinOrigin(해시)  MachineTests, MineInstallGateTests (minDepth 옵션)
    /// </code>
    ///
    /// 선택 규칙은 옛 스캔과 같다 — 칸을 그 순서로 훑어 **옛 GetBlock 이 광맥으로 읽는 첫 칸**이 속한 광맥(설치 불가한 광맥은 건너뛴다).
    /// 다만 옛 구현은 262k 칸 x 표본 8개를 읽었고(광맥이 없는 깊은 쪽까지 전부), 여기는 재질 배열의 광맥 표본에서 후보 칸만 모아 정렬한다.
    /// 호환 층이 살아 있는 동안은 CellStageLegacyEquivalenceTests 가 옛 스캔과 같은 광맥·같은 밀도를 고르는지 증명한다(정리 슬라이스가 그 파일과 함께 지운다).
    /// AimAtVein 은 VeinStageAimTests(PlayMode) 가 진짜 부트스트랩으로 증명한다.
    /// </summary>
    public static class VeinStage
    {
        public enum Order
        {
            /// <summary>가장 깊은 칸부터(y = MinY 위로). 옛 5개 복사본.</summary>
            DeepFirst,
            /// <summary>가장 얕은 칸부터(y = -1 아래로). 옛 MachineTests/MineInstallGateTests.</summary>
            ShallowFirst,
        }

        struct Hit
        {
            public Vector3Int Cell;     // 옛 스캔이 광맥으로 읽은 칸
            public Vector3Int Origin;   // 그 칸이 속한 광맥 원점
            public BlockType Type;
        }

        static readonly bool[] VeinByte = BuildVeinTable();

        static bool[] BuildVeinTable()
        {
            var table = new bool[256];
            for (int b = 0; b < 256; b++) table[b] = VeinDistribution.IsVein((BlockType)b);
            return table;
        }

        /// <summary>
        /// 월드에서 광맥 하나를 고른다 (없으면 false).
        /// </summary>
        /// <param name="order">스캔 방향. 선택되는 광맥이 달라진다.</param>
        /// <param name="naturalOnly">true 면 좌표 해시가 아는 자연 광맥만(옛 MachineTests/Gate). false 면 치트로 놓은 것도 포함(<c>World.TryGetVeinOriginAt</c>).</param>
        /// <param name="minDepth">ShallowFirst 에서 깊이(DepthOf(y)) 가 이보다 얕은 칸은 건너뛴다 — 칸이 기준이라 광맥 윗부분이 얕아도 아랫칸이 깊으면 그 광맥이 뽑힌다(옛 동작).</param>
        /// <param name="margin">&gt; 0 이면 추출기 칸 사방 margin 칸이 맵 안이고 추출기 칸이 지하(y &lt; 0)인 광맥만(옛 FindVeinWithMargin — 라인·상자를 둘러 놓는 테스트용).</param>
        /// <param name="prepare">true 면 고른 광맥의 추출기 칸을 <see cref="PrepareExtractorCell"/> 로 '설치 가능한 무대'로 만든다. false 면 건드리지 않되 위 광맥이 막은 광맥은 똑같이 건너뛴다.</param>
        public static bool Find(VoxelWorld w, out Vector3Int origin, out BlockType type,
                                Order order = Order.DeepFirst, bool naturalOnly = false, int minDepth = 0, int margin = 0, bool prepare = true)
        {
            var hits = Collect(w, naturalOnly);
            hits.Sort(order == Order.DeepFirst ? (System.Comparison<Hit>)CompareDeepFirst : CompareShallowFirst);

            var rejected = new HashSet<Vector3Int>();
            for (int h = 0; h < hits.Count; h++)
            {
                Hit hit = hits[h];
                if (order == Order.ShallowFirst && WorldSettings.DepthOf(hit.Cell.y) < minDepth) continue;
                if (rejected.Contains(hit.Origin)) continue;

                if (margin > 0 && !HasMargin(hit.Origin, margin)) { rejected.Add(hit.Origin); continue; }
                if (ExtractorCellBlocked(w, hit.Origin)) { rejected.Add(hit.Origin); continue; }

                if (prepare) PrepareExtractorCell(w, hit.Origin);
                origin = hit.Origin;
                type = hit.Type;
                return true;
            }
            origin = default;
            type = BlockType.Air;
            return false;
        }

        /// <summary>
        /// 추출기가 서는 칸(<see cref="Extractor.CellOf"/> = 광맥 윗면 정중앙 위)을 비운다. 자연 광맥은 파기 전엔 이 칸이 흙·돌이라 설치가 거부된다 —
        /// 플레이어가 파낸 뒤 놓는 것과 같은 무대다. 그 칸이 다른 광맥이면 게임에서도 못 파내 설치 불가이므로 false(그 광맥은 쓰지 않는다).
        /// 칸이 지표(y ≥ 0)거나 맵 밖이면 비울 게 없어 true. 광맥을 쓰는 설치 규칙이 바뀌어도 무대 준비는 이 한 곳만 고친다.
        /// 비운 칸의 바닥은 광맥 윗면(밀도 Full → 등치면이 정확히 칸 바닥 평면)이라 추출기 자리 판정(PlacementGround)을 그대로 통과한다 —
        /// 곡괭이로 팠을 때 남는 껍질(부분 밀도)은 일부러 재현하지 않는다(그 흐름은 VeinExtractorTests 가 진짜 미너로 판다).
        /// </summary>
        public static bool PrepareExtractorCell(VoxelWorld w, Vector3Int origin)
        {
            var c = Extractor.CellOf(origin);
            if (c.y >= 0 || !WorldSettings.InBounds(c.x, c.y, c.z)) return true;
            if (ExtractorCellBlocked(w, origin)) return false;
            CellStage.ClearCell(w, c);
            return true;
        }

        /// <summary>
        /// 월드에 원점 origin 의 3x3x3 광맥을 심고(원점 표 등록 포함) 추출기 칸을 준비한다. 심기에 실패하면(범위 밖·이미 광맥이 있음) false.
        /// production <c>VoxelWorld.PlaceVein</c> 을 그대로 감싼 얇은 호출이다. PlaceVein 은 **재질 전용**이다(밀도는 비어 있던 표본만 지층 규약값으로 — 고체는 그대로).
        /// 광맥이 없는 곳의 원점으로 <c>InstallExtractor</c> 를 부르는 '가짜 광맥'(모델 API 는 인자를 믿는다)과 달리 이쪽은 진짜 광맥이라 조준·평탄화·세이브까지 탄다.
        /// </summary>
        public static bool Plant(VoxelWorld w, Vector3Int origin, BlockType vein)
        {
            if (!w.PlaceVein(origin, vein)) return false;
            PrepareExtractorCell(w, origin);
            return true;
        }

        /// <summary>
        /// 광맥 정면 2.2m 앞(남쪽, -z)에서 광맥 원점 칸(남서쪽 맨 아래 칸)의 한가운데를 본다: 광맥 앞 세 칸(dz 1..3, 원점 칸과 같은 높이·열)을 비워
        /// 눈이 들어갈 자리와 시선을 만들고 플레이어를 눈높이 = 원점 칸 중심으로 세운 뒤 조준을 한 번 갱신한다(<c>Miner.Tick(false, 0)</c>).
        /// 옛 4개 복사본의 공통부 그대로다. 청크 재생성은 호출 안에서 즉시 한다. EditMode 에서는 못 쓴다(GameBootstrap 필요) — VeinStageAimTests(PlayMode)가 증명한다.
        /// </summary>
        public static void AimAtVein(GameBootstrap b, Vector3Int origin)
        {
            var world = b.World;
            for (int dz = 1; dz <= 3; dz++)
                CellStage.ClearCell(world, new Vector3Int(origin.x, origin.y, origin.z - dz));
            world.FlushDirtyChunks();

            Vector3 center = origin + new Vector3(0.5f, 0.5f, 0.5f);
            Vector3 eye = center + new Vector3(0f, 0f, -2.2f);

            var player = b.PlayerController.transform;
            var cc = player.GetComponent<CharacterController>();
            bool was = cc != null && cc.enabled;
            if (was) cc.enabled = false;   // CharacterController 가 켜진 채 position 을 바꾸면 다음 Move 가 옛 위치로 되돌린다
            player.position = eye - new Vector3(0f, b.PlayerController.EyeHeight, 0f);
            player.rotation = Quaternion.identity;
            if (was) cc.enabled = true;
            Physics.SyncTransforms();

            b.PlayerController.RestoreLook(0f, 0f);
            b.PlayerCamera.transform.rotation = Quaternion.LookRotation(center - eye, Vector3.up);
            b.Miner.Tick(false, 0f);
        }

        // ── 내부 ──

        /// <summary>추출기 칸이 지하이고 그 칸이 (옛 GetBlock 기준) 광맥이면 막힌 광맥이다.</summary>
        static bool ExtractorCellBlocked(VoxelWorld w, Vector3Int origin)
        {
            var c = Extractor.CellOf(origin);
            if (c.y >= 0 || !WorldSettings.InBounds(c.x, c.y, c.z)) return false;
            return VeinDistribution.IsVein(CellStage.TypeOf(w, c));
        }

        static bool HasMargin(Vector3Int origin, int margin)
        {
            var c = Extractor.CellOf(origin);
            if (c.x - margin < 0 || c.z - margin < 0) return false;
            if (c.x + margin >= WorldSettings.SizeX || c.z + margin >= WorldSettings.SizeZ) return false;
            return c.y < 0;   // 윗면이 지표면이면 라인 지지가 지상 규칙으로 바뀐다
        }

        /// <summary>
        /// 광맥 재질 표본이 있는 칸을 모아 옛 스캔 조건(칸이 광맥으로 읽힘 + 원점 조회 성공)을 통과한 것만 돌려준다.
        /// 재질 배열을 한 번 훑는 비용(약 2M 바이트)이 전부다 — 칸 262k x 표본 8 읽기가 아니다.
        /// </summary>
        static List<Hit> Collect(VoxelWorld w, bool naturalOnly)
        {
            var hits = new List<Hit>(8192);
            var seen = new HashSet<int>();
            var material = w.Field.Material;
            const int n = WorldSettings.SamplesPerMeter;

            int index = 0;
            for (int j = 0; j < DensityField.SY; j++)
            for (int k = 0; k < DensityField.SZ; k++)
            for (int i = 0; i < DensityField.SX; i++, index++)
            {
                if (!VeinByte[material[index]]) continue;

                int cx = i / n, cy = WorldSettings.MinY + j / n, cz = k / n;
                int key = ((cy - WorldSettings.MinY) * WorldSettings.SizeZ + cz) * WorldSettings.SizeX + cx;
                if (!seen.Add(key)) continue;

                var cell = new Vector3Int(cx, cy, cz);
                if (!VeinDistribution.IsVein(CellStage.TypeOf(w, cell))) continue;

                Vector3Int origin;
                BlockType type;
                bool found = naturalOnly
                    ? VeinDistribution.TryGetVeinOrigin(cx, cy, cz, w.seed, out origin, out type)
                    : w.TryGetVeinOriginAt(cx, cy, cz, out origin, out type);
                if (!found) continue;

                hits.Add(new Hit { Cell = cell, Origin = origin, Type = type });
            }
            return hits;
        }

        static int CompareDeepFirst(Hit a, Hit b)
        {
            int c = a.Cell.y.CompareTo(b.Cell.y);
            if (c != 0) return c;
            c = a.Cell.z.CompareTo(b.Cell.z);
            return c != 0 ? c : a.Cell.x.CompareTo(b.Cell.x);
        }

        static int CompareShallowFirst(Hit a, Hit b)
        {
            int c = b.Cell.y.CompareTo(a.Cell.y);   // 얕은(높은) y 먼저
            if (c != 0) return c;
            c = a.Cell.z.CompareTo(b.Cell.z);
            return c != 0 ? c : a.Cell.x.CompareTo(b.Cell.x);
        }
    }
}
