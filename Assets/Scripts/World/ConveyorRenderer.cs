using System.Collections.Generic;
using ProjectMine.Items;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 컨베이어와 그 위의 아이템을 그린다. **GameObject 를 하나도 만들지 않는다.**
    ///
    /// 벨트 500개에 아이템 500개를 GameObject 로 만들면 Transform 1,000개가 매 프레임
    /// 계층 갱신·컬링·배칭을 탄다. 여기서는 행렬 배열을 채워 Graphics.RenderMeshInstanced 로
    /// 층·종류당 한 번씩 그린다 — 판 6색 + 줄무늬 6색 + 화살촉 1색 + 아이템 3색 = 최대 16번의 드로우다.
    ///
    /// 생김새(부품의 크기·위치)는 <see cref="ConveyorShape"/> 가 정한다. 고스트도 같은 표를 읽는다.
    ///
    /// **머티리얼에 enableInstancing 이 켜져 있어야 한다.** 꺼져 있으면 이 API 는 로그가 아니라
    /// **예외를 던진다.** SurfaceWorld.CreateUnlitMaterial(color, instanced: true) 로 만든다.
    /// 배치모드(-nographics)에서는 인스턴싱 캡이 없으므로 그리기만 건너뛴다 —
    /// Tick 은 그대로 돌아야 자동화 테스트가 의미를 가진다.
    /// </summary>
    public class ConveyorRenderer
    {
        /// <summary>한 번에 그릴 수 있는 인스턴스 상한. Unity 가 정한 값이다.</summary>
        const int BatchLimit = 1023;

        public const float ItemSize = 0.25f;
        static readonly Vector3 ItemScale = new Vector3(ItemSize, ItemSize, ItemSize);

        /// <summary>화살촉 색. 어느 종류 위에서도 보이도록 어둡게 한 색으로 통일한다.</summary>
        public static readonly Color ChevronColor = new Color(0.10f, 0.10f, 0.11f);

        readonly Dictionary<ConveyorKind, Material> plateMaterials = new Dictionary<ConveyorKind, Material>();
        readonly Dictionary<ConveyorKind, Material> stripeMaterials = new Dictionary<ConveyorKind, Material>();
        readonly Dictionary<ItemType, Material> itemMaterials = new Dictionary<ItemType, Material>();
        Material chevronMaterial;

        /// <summary>2d-1 정밀 컨베이어의 지정 광종 표식용. 실제로 벨트를 타는 아이템(itemMaterials)과
        /// 달리 사금까지 4종 전부 만든다 — 표식은 "무엇을 갈라내는가" 를 보여주는 것이라 사금도 지정할
        /// 수 있어야 한다(SPEC 15장). 실제로 벨트 위를 흐르는 사금이 안 보이는 것은 별개의 기존 문제다.</summary>
        readonly Dictionary<ItemType, Material> markerMaterials = new Dictionary<ItemType, Material>();

        public const float MarkerSize = 0.16f;
        static readonly Vector3 MarkerScale = new Vector3(MarkerSize, MarkerSize, MarkerSize);

        readonly Dictionary<ConveyorKind, List<Matrix4x4>> plateBatches =
            new Dictionary<ConveyorKind, List<Matrix4x4>>();
        readonly Dictionary<ConveyorKind, List<Matrix4x4>> stripeBatches =
            new Dictionary<ConveyorKind, List<Matrix4x4>>();
        readonly List<Matrix4x4> chevronBatch = new List<Matrix4x4>(256);
        readonly Dictionary<ItemType, List<Matrix4x4>> itemBatches =
            new Dictionary<ItemType, List<Matrix4x4>>();
        readonly Dictionary<ItemType, List<Matrix4x4>> markerBatches =
            new Dictionary<ItemType, List<Matrix4x4>>();

        Mesh cube;
        Matrix4x4[] scratch = new Matrix4x4[BatchLimit];

        /// <summary>이번 프레임에 그리기를 건너뛰었는가. 테스트가 배치모드 동작을 단언한다.</summary>
        public bool RenderSkipped { get; private set; }

        /// <summary>이번 프레임에 실제로 낸 드로우 콜 수.</summary>
        public int DrawCalls { get; private set; }

        /// <summary>이번 프레임에 제출한 인스턴스 수 (판+줄무늬+화살촉+아이템). 성능 표에 적는다.</summary>
        public int InstanceCount { get; private set; }

        /// <summary>종류별 색. 꾸미지 않는다 — 서로 구분되기만 하면 된다.</summary>
        public static Color ColorOf(ConveyorKind kind)
        {
            switch (kind)
            {
                case ConveyorKind.Straight: return new Color(0.36f, 0.38f, 0.42f);
                case ConveyorKind.TurnLeft: return new Color(0.28f, 0.48f, 0.40f);
                case ConveyorKind.TurnRight: return new Color(0.46f, 0.42f, 0.24f);
                case ConveyorKind.Vertical: return new Color(0.30f, 0.44f, 0.58f);
                case ConveyorKind.Merge: return new Color(0.50f, 0.32f, 0.30f);
                case ConveyorKind.Split: return new Color(0.42f, 0.30f, 0.50f);
                case ConveyorKind.PrecisionLeft: return new Color(0.24f, 0.46f, 0.50f);
                case ConveyorKind.PrecisionRight: return new Color(0.50f, 0.40f, 0.22f);
                default: return Color.magenta;
            }
        }

        /// <summary>줄무늬 색. 판 색을 밝게 튼 것이라 종류 구분은 그대로 남는다.</summary>
        public static Color StripeColorOf(ConveyorKind kind) => Color.Lerp(ColorOf(kind), Color.white, 0.45f);

        /// <summary>
        /// 벨트 위 아이템·정밀 컨베이어 표식에 쓰는 색. 광석은 지층 블록 색과 맞춘다(같은 광종이 벨트
        /// 위와 지층에서 다르게 보이면 안 된다). 사금·주괴·합금(2d-2)은 광석 블록이 없어 직접 정한다.
        /// </summary>
        public static Color ItemColorOf(ItemType item) => BeltItemColor(item);

        static Color32 BeltItemColor(ItemType item)
        {
            switch (item)
            {
                case ItemType.GoldDust: return new Color32(0xC9, 0xA8, 0x3A, 0xFF);
                case ItemType.CopperIngot: return new Color32(0xE0, 0x8A, 0x3C, 0xFF);
                case ItemType.IronIngot: return new Color32(0xC8, 0xC8, 0xCE, 0xFF);
                case ItemType.GoldIngot: return new Color32(0xF0, 0xC4, 0x30, 0xFF);
                case ItemType.AlloyCopperIron: return new Color32(0xA8, 0x7A, 0x4A, 0xFF);
                case ItemType.AlloyCopperGold: return new Color32(0xE0, 0xA0, 0x50, 0xFF);
                case ItemType.AlloyIronGold: return new Color32(0xD8, 0xC8, 0x80, 0xFF);
                default: return BlockDatabase.Color(ItemDatabase.BlockOf(item));
            }
        }

        /// <summary>
        /// 머티리얼과 메쉬를 만든다. SurfaceWorld 가 Unlit 셰이더를 쥐고 있어서 그쪽을 거친다.
        /// 조명이 없는 씬이라 Unlit 이어야 색이 보인다.
        /// </summary>
        public void Build(SurfaceWorld surface)
        {
            if (surface == null) return;

            foreach (var kind in ConveyorSpec.AllKinds)
            {
                if (plateMaterials.ContainsKey(kind)) continue;
                plateMaterials[kind] = surface.CreateUnlitMaterial(ColorOf(kind), instanced: true);
                stripeMaterials[kind] = surface.CreateUnlitMaterial(StripeColorOf(kind), instanced: true);
                plateBatches[kind] = new List<Matrix4x4>(64);
                stripeBatches[kind] = new List<Matrix4x4>(128);
            }

            if (chevronMaterial == null)
                chevronMaterial = surface.CreateUnlitMaterial(ChevronColor, instanced: true);

            foreach (var ore in new[]
                     {
                         ItemType.CopperOre, ItemType.IronOre, ItemType.GoldOre,
                         // 2e-1: 다이아몬드·에메랄드도 광석이라 BlockOf 로 지층 색을 그대로 따라간다.
                         ItemType.DiamondOre, ItemType.EmeraldOre,
                         // 2d-2: 주괴·합금도 벨트를 탄다 — 광석 블록이 없는 가공품은 아래에서 직접 색을 준다.
                         ItemType.CopperIngot, ItemType.IronIngot, ItemType.GoldIngot,
                         ItemType.AlloyCopperIron, ItemType.AlloyCopperGold, ItemType.AlloyIronGold,
                     })
            {
                if (itemMaterials.ContainsKey(ore)) continue;
                Color32 c = BeltItemColor(ore);
                itemMaterials[ore] = surface.CreateUnlitMaterial(c, instanced: true);
                itemBatches[ore] = new List<Matrix4x4>(64);
            }

            foreach (var ore in ItemDatabase.FilterableItems)
            {
                if (markerMaterials.ContainsKey(ore)) continue;
                Color32 c = BeltItemColor(ore);
                markerMaterials[ore] = surface.CreateUnlitMaterial(c, instanced: true);
                markerBatches[ore] = new List<Matrix4x4>(16);
            }

            EnsureCube();
        }

        void EnsureCube()
        {
            if (cube != null) return;

            var temp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube = temp.GetComponent<MeshFilter>().sharedMesh;   // 내장 공유 메쉬라 오브젝트를 지워도 산다
            if (Application.isPlaying) Object.Destroy(temp);
            else Object.DestroyImmediate(temp);
        }

        /// <summary>망 전체를 한 프레임 그린다.</summary>
        public void Render(ConveyorNetwork net)
        {
            RenderSkipped = false;
            DrawCalls = 0;
            InstanceCount = 0;

            if (net == null || net.Count == 0) return;

            // 널 그래픽 디바이스에서는 인스턴싱 캡이 없다. 그리기만 건너뛴다 — Tick 은 이미 돌았다.
            if (!SystemInfo.supportsInstancing || cube == null)
            {
                RenderSkipped = true;
                return;
            }

            foreach (var list in plateBatches.Values) list.Clear();
            foreach (var list in stripeBatches.Values) list.Clear();
            foreach (var list in itemBatches.Values) list.Clear();
            foreach (var list in markerBatches.Values) list.Clear();
            chevronBatch.Clear();

            foreach (int i in net.AliveIndices())
            {
                var kind = net.KindOf(i);
                if (!plateBatches.TryGetValue(kind, out var plates)) continue;

                Vector3Int c = net.CellOf(i);
                Facing facing = net.FacingOf(i);
                bool up = net.LiftsUp(i);
                var carried = net.ItemOn(i);
                var filter = net.FilterOf(i);

                ConveyorShape.Emit(kind, facing, up, c, plates, stripeBatches[kind], chevronBatch);

                if ((kind == ConveyorKind.PrecisionLeft || kind == ConveyorKind.PrecisionRight)
                    && filter != ItemType.None && markerBatches.TryGetValue(filter, out var markers))
                {
                    markers.Add(Matrix4x4.TRS(ConveyorShape.MarkerPosition(kind, facing, c, MarkerSize),
                                              Quaternion.identity, MarkerScale));
                }

                if (carried == ItemType.None) continue;
                if (!itemBatches.TryGetValue(carried, out var items)) continue;

                items.Add(Matrix4x4.TRS(
                    ConveyorShape.ItemPosition(kind, facing, up, c, net.ProgressOf(i), ItemSize, carried, filter),
                    Quaternion.identity, ItemScale));
            }

            foreach (var pair in plateBatches) Draw(plateMaterials[pair.Key], pair.Value);
            foreach (var pair in stripeBatches) Draw(stripeMaterials[pair.Key], pair.Value);
            Draw(chevronMaterial, chevronBatch);
            foreach (var pair in itemBatches) Draw(itemMaterials[pair.Key], pair.Value);
            foreach (var pair in markerBatches) Draw(markerMaterials[pair.Key], pair.Value);
        }

        void Draw(Material material, List<Matrix4x4> matrices)
        {
            if (material == null || matrices.Count == 0) return;

            var rp = new RenderParams(material)
            {
                shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off,
                receiveShadows = false,
            };

            for (int start = 0; start < matrices.Count; start += BatchLimit)
            {
                int n = Mathf.Min(BatchLimit, matrices.Count - start);
                matrices.CopyTo(start, scratch, 0, n);
                Graphics.RenderMeshInstanced(rp, cube, 0, scratch, n);
                DrawCalls++;
                InstanceCount += n;
            }
        }
    }
}
