using UnityEditor;
using UnityEngine;

namespace MotionMind.Editor
{
    [InitializeOnLoad]
    public static class QuestStudySmokeTest
    {
        static QuestStudySmokeTest()
        {
            EditorApplication.playModeStateChanged += OnPlayMode;
            Application.logMessageReceived += OnLog;
        }

        public static void Run()
        {
            QuestProjectSetup.OpenDesktopScene();
            SessionState.SetInt("MotionMind.Smoke.Errors", 0);
            SessionState.SetString("MotionMind.Smoke.ErrorMessages", "");
            SessionState.SetBool("MotionMind.Smoke.Pending", true);
            EditorApplication.isPlaying = true;
        }

        private static void OnPlayMode(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("MotionMind.Smoke.Pending", false))
                new GameObject("Automated study smoke test").AddComponent<QuestStudySmokeDriver>();
        }

        private static void OnLog(string message, string stackTrace, LogType type)
        {
            if (SessionState.GetBool("MotionMind.Smoke.Pending", false)
                && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert))
            {
                SessionState.SetInt("MotionMind.Smoke.Errors", SessionState.GetInt("MotionMind.Smoke.Errors", 0) + 1);
                SessionState.SetString("MotionMind.Smoke.ErrorMessages",
                    SessionState.GetString("MotionMind.Smoke.ErrorMessages", "") + message + "\n");
            }
        }
    }
}
