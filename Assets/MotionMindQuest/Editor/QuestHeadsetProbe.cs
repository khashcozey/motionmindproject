using UnityEditor;
using UnityEngine;

namespace MotionMind.Editor
{
    [InitializeOnLoad]
    public static class QuestHeadsetProbe
    {
        static QuestHeadsetProbe() { EditorApplication.playModeStateChanged += OnPlayMode; }
        public static void Run()
        {
            QuestProjectSetup.OpenLinkScene();
            SessionState.SetBool("MotionMind.Probe.Pending", true);
            EditorApplication.isPlaying = true;
        }
        static void OnPlayMode(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("MotionMind.Probe.Pending", false))
                new GameObject("Quest Link availability probe").AddComponent<QuestHeadsetProbeDriver>();
        }
    }
}
