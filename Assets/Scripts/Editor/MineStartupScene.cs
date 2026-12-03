using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ProjectMine.EditorTools
{
    static class MineStartupScene
    {
        const string HandledKey = "ProjectMine.MineStartupScene.Handled";

        [InitializeOnLoadMethod]
        static void Schedule()
        {
            if (Application.isBatchMode || SessionState.GetBool(HandledKey, false)) return;

            var arguments = Environment.GetCommandLineArgs();
            if (Array.Exists(arguments, argument =>
                string.Equals(argument, "-openfile", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(argument, "-executeMethod", StringComparison.OrdinalIgnoreCase))) return;

            EditorApplication.delayCall += OpenOnce;
        }

        static void OpenOnce()
        {
            SessionState.SetBool(HandledKey, true);
            if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null) return;

            string path = MineSceneBuilder.ScenePath;
            if (SceneManager.GetActiveScene().path == path || AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null) return;

            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                if (SceneManager.GetSceneAt(i).isDirty) return;
            }

            EditorSceneManager.OpenScene(path);
        }
    }
}
