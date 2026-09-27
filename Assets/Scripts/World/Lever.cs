using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 2c 레버. 레일 칸 옆(4방위)에 놓는 1칸 설치물. E → 레버 UI 에서 [출발] / [타고 출발].
    /// 누르면 붙은 레일이 속한 사슬 위의 수레가 **레버 반대편 끝**으로 간다(이미 거기 있으면 레버 쪽으로 온다).
    ///
    /// 상태가 없다 — 레버는 누르는 순간의 명령일 뿐, 켜짐/꺼짐이 없다. 그래서 세이브는 자리와 방향뿐이다.
    /// 상자처럼 콜라이더 없이 거리·조준으로만 상호작용한다.
    /// </summary>
    public class Lever : MonoBehaviour
    {
        public Vector3Int Cell { get; private set; }

        /// <summary>몸통이 향하는 쪽 (놓을 때 시선). 판정엔 안 쓰고 보기용이다.</summary>
        public Facing Facing { get; set; }   // wiring 이 다른 쪽 레일을 찾으면 바뀐다

        /// <summary>붙어 있는 레일 칸. MachineYard 가 설치·복원 때 찾아 넣는다. 없으면 default 이고 IsWired 가 false.</summary>
        public Vector3Int RailCell { get; private set; }
        public bool IsWired { get; private set; }

        /// <summary>진단 누계: 이 레버로 출발시킨 횟수.</summary>
        public int Pulls;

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

        public static readonly Vector3 BaseSize = new Vector3(0.5f, 0.5f, 0.5f);
        public static readonly Vector3 HandleSize = new Vector3(0.08f, 0.6f, 0.08f);

        /// <summary>몸통: 받침 큐브 + 비스듬한 손잡이. 콜라이더는 지운다 (상자와 같은 이유).</summary>
        public void BuildBody(Material material)
        {
            if (transform.Find("Body") != null) return;

            var body = MakeCube("Body", material);
            body.transform.SetParent(transform, false);
            body.transform.localScale = BaseSize;
            body.transform.localPosition = new Vector3(0f, BaseSize.y * 0.5f, 0f);

            var handle = MakeCube("Handle", material);
            handle.transform.SetParent(transform, false);
            handle.transform.localScale = HandleSize;
            handle.transform.localPosition = new Vector3(0f, BaseSize.y + HandleSize.y * 0.4f, 0f);
            handle.transform.localRotation = Quaternion.Euler(0f, 0f, 30f);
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

        public override string ToString() => $"레버 {Cell} → 레일 {(IsWired ? RailCell.ToString() : "없음")}";
    }
}
