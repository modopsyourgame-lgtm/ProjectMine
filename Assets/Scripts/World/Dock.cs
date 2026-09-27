using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>하역장의 모드. byte — 세이브에 그대로 들어간다.</summary>
    public enum DockMode : byte
    {
        /// <summary>내리기: 수레 → 붙은 컨베이어 / 상자.</summary>
        Unload = 0,

        /// <summary>싣기: 붙은 컨베이어의 끝 / 상자 → 수레.</summary>
        Load = 1,
    }

    /// <summary>
    /// 2c 하역장(내리기) / 적재장(싣기). 레일 사슬의 **끝 칸** 옆(4방위)에 놓는 1칸 설치물 — 수레가 그 끝 칸에 서 있을 때
    /// (주행 중 아님)만 일한다. 방향은 핫바 아이템이 정한다(하역장 = 수레 → 밖, 적재장 = 밖 → 수레) — 좌측/우측
    /// 컨베이어처럼 별개 아이템이라 세계에서 보이고 숨은 모드가 없다. E → 상태 UI(옮긴 개수·붙은 벨트·상자·수레 유무).
    ///
    /// 버퍼가 없다. 수레가 없으면 아무 일도 안 하고, 벨트가 적재장에 넣으려던 것은 벨트에 남는다(역압).
    /// 처리는 MachineYard.Step 이 초당 <see cref="ItemsPerSecond"/> 개씩 크레딧으로 돌린다.
    /// </summary>
    public class Dock : MonoBehaviour
    {
        /// <summary>
        /// 초당 처리 개수. 벨트로 낼 때는 벨트가 받는 만큼(칸당 0.5초 = 2/s)만 나가므로 이 값이 상한이 아니다 —
        /// 이 값은 **상자로 붓거나 상자에서 실을 때**의 속도다. 수레 2,000개를 100초에 비운다: 수레 왕복(편도 25초)과
        /// 같은 자릿수라야 "하역장이 병목" 이 되지 않는다. 손으로 상자 UI 에서 옮기는 것(즉시)보다는 느리다.
        /// </summary>
        public const float ItemsPerSecond = 20f;

        public Vector3Int Cell { get; private set; }
        public Facing Facing { get; set; }   // wiring 이 다른 쪽 레일을 찾으면 바뀐다
        public DockMode Mode { get; set; } = DockMode.Unload;

        /// <summary>붙어 있는 레일 칸. MachineYard 가 설치·복원 때 찾아 넣는다.</summary>
        public Vector3Int RailCell { get; private set; }
        public bool IsWired { get; private set; }

        /// <summary>처리 크레딧. 1 이 쌓일 때마다 한 개 옮긴다. 받을 곳이 없으면 1 에서 멈춘다(밀리지 않게).</summary>
        public float Credit;

        /// <summary>진단 누계: 옮긴 개수 (내리기 + 싣기).</summary>
        public int Transferred;

        /// <summary>벨트 출력을 하역장에 넣을 때 도는 출구 커서 (내리기용 라운드로빈).</summary>
        public int OutletCursor;

        public string ModeName => Mode == DockMode.Unload ? "내리기" : "싣기";

        public void Bind(Vector3Int cell, Facing facing)
        {
            Cell = cell;
            Facing = facing;
        }

        public void Wire(Vector3Int railCell, bool wired)
        {
            RailCell = railCell;
            IsWired = wired;
        }

        public static readonly Vector3 BodySize = new Vector3(0.9f, 0.5f, 0.9f);
        public static readonly Vector3 ArmSize = new Vector3(0.25f, 0.12f, 0.5f);

        /// <summary>몸통: 낮고 넓은 받침 + 레일 쪽으로 뻗은 팔. 콜라이더는 지운다.</summary>
        public void BuildBody(Material material)
        {
            if (transform.Find("Body") != null) return;

            var body = MakeCube("Body", material);
            body.transform.SetParent(transform, false);
            body.transform.localScale = BodySize;
            body.transform.localPosition = new Vector3(0f, BodySize.y * 0.5f, 0f);
        }

        /// <summary>레일 쪽으로 팔을 낸다. 설치·복원 뒤 Wire 가 정해진 다음 부른다.</summary>
        public void BuildArm(Material material, Facing toRail)
        {
            var old = transform.Find("Arm");
            if (old != null)
            {
                if (Application.isPlaying) Destroy(old.gameObject);
                else DestroyImmediate(old.gameObject);
            }
            var arm = MakeCube("Arm", material);
            arm.transform.SetParent(transform, false);
            var d = toRail.Delta();
            arm.transform.localScale = ArmSize;
            arm.transform.localRotation = Quaternion.LookRotation(new Vector3(d.x, 0f, d.z), Vector3.up);
            arm.transform.localPosition = new Vector3(d.x * 0.6f, BodySize.y + ArmSize.y * 0.5f, d.z * 0.6f);
        }

        static GameObject MakeCube(string name, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            var collider = go.GetComponent<Collider>();
            if (collider != null)
            {
                collider.enabled = false;   // Destroy 는 프레임 끝까지 미뤄진다 — 그 사이 수레·레이가 걸리지 않게 바로 끈다
                if (Application.isPlaying) Destroy(collider);
                else DestroyImmediate(collider);
            }
            if (material != null) go.GetComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        public override string ToString() =>
            $"하역장 {Cell} [{ModeName}] → 레일 {(IsWired ? RailCell.ToString() : "없음")}, 옮김 {Transferred}";
    }
}
