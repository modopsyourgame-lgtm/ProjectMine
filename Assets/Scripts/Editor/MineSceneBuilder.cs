using System.Collections.Generic;
using System.Linq;
using ProjectMine.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ProjectMine.EditorTools
{
    /// <summary>
    /// 플레이 가능한 씬을 코드로 생성한다.
    /// 씬 안에는 GameBootstrap 오브젝트 하나만 들어가고, 나머지는 런타임에 조립된다.
    /// </summary>
    public static class MineSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Mine.unity";

        [MenuItem("ProjectMine/광산 씬 생성 (Mine.unity)")]
        public static void BuildScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var bootstrap = new GameObject("GameBootstrap");
            bootstrap.AddComponent<GameBootstrap>();

            EditorSceneManager.SaveScene(scene, ScenePath);
            RegisterInBuildSettings(ScenePath);

            Debug.Log($"[MineSceneBuilder] {ScenePath} 생성 완료. 이 씬을 열고 Play 하면 된다.");
        }

        static void RegisterInBuildSettings(string path)
        {
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (scenes.Any(s => s.path == path)) return;
            scenes.Insert(0, new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
