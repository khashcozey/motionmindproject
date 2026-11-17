using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MotionMind.Editor
{
    [InitializeOnLoad]
    public static class MemorabilityStudySmokeTest
    {
        static MemorabilityStudySmokeTest() { EditorApplication.playModeStateChanged += OnPlayMode; }
        public static void Run()
        {
            if (!File.Exists(MemorabilityStudySetup.ScenePath)) MemorabilityStudySetup.CreateScene();
            EditorSceneManager.OpenScene(MemorabilityStudySetup.ScenePath);
            var settings = UnityEditor.XR.Management.XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Standalone);
            SessionState.SetBool("MotionMind.Recall.PreviousXR", settings.InitManagerOnStart);
            settings.InitManagerOnStart = false;
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            SessionState.SetBool("MotionMind.Recall.Smoke", true);
            EditorApplication.isPlaying = true;
        }
        static void OnPlayMode(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("MotionMind.Recall.Smoke", false))
                new GameObject("Automated memorability pilot checks").AddComponent<MotionMind.Study.MemorabilityStudySmokeDriver>();
        }
    }
}
