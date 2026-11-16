using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MotionMind.Editor
{
    // Researcher display only: no new trial logic, device recording, or scoring.
    public class QuestStudyOperator : EditorWindow
    {
        [MenuItem("Tools/MotionMind/Study Operator Guide and Hand Status")]
        public static void Open() { GetWindow<QuestStudyOperator>("MotionMind operator"); }
        void OnInspectorUpdate() { Repaint(); }

        void OnGUI()
        {
            EditorGUILayout.LabelField("Scene", SceneManager.GetActiveScene().name);
            bool sandbox = SceneManager.GetActiveScene().path == QuestProjectSetup.ManipulationScene;
            EditorGUILayout.HelpBox(sandbox
                ? "Manipulation sandbox: trial scripts and Animators are disabled. Stop Play and open Quest Link Study for participant sessions."
                : "This repository runs speech/gesture elicitation. It does not implement the supplied paper's UD/ED/XD recall study.", MessageType.Info);
            EditorGUILayout.LabelField("Original study: researcher keyboard", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("1: Speech > Speech+Gesture > Gesture");
            EditorGUILayout.LabelField("2: Gesture > Speech > Speech+Gesture");
            EditorGUILayout.LabelField("3: Speech+Gesture > Gesture > Speech");
            EditorGUILayout.LabelField("All assignments begin with 6 practice items.");
            EditorGUILayout.LabelField("Up: cue; Right: response/advance; Down: reset.");
            EditorGUILayout.LabelField("After final item: Up then Left to change block.");
            EditorGUILayout.HelpBox("Click Game view before using keys. The participant proposes a gesture; the researcher triggers the result. Prescribing sandbox pinch controls changes the elicitation task.", MessageType.None);
            if (EditorApplication.isPlaying && !sandbox && Initialization.HasActiveBlock) {
                EditorGUILayout.LabelField("Block", Initialization.order == 0 ? "Practice" : Initialization.order + " / 3");
                int index = Initialization.order == 0 ? Initialization.j : Initialization.i;
                EditorGUILayout.LabelField("Completed items", index + " / " + (Initialization.order == 0 ? 6 : 22));
            }
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Live optical hand tracking", EditorStyles.boldLabel);
            var adapter = Object.FindObjectOfType<QuestObjectManipulation>();
            if (EditorApplication.isPlaying && adapter != null) {
                EditorGUILayout.LabelField("App resets (includes startup)", adapter.ResetCount.ToString());
                EditorGUILayout.LabelField("Held: left / right", adapter.HeldObject(0) + " / " + adapter.HeldObject(1));
                EditorGUILayout.HelpBox("Reset uses keyboard R only. Pinch with your palm facing the object; a palm-facing-you pinch can invoke Meta's system menu and is excluded from grabbing.", MessageType.None);
            }
            if (!EditorApplication.isPlaying) {
                EditorGUILayout.LabelField("Press Play to inspect received hand data.");
            } else {
                var hands = Object.FindObjectsOfType<OVRHand>();
                if (hands.Length == 0) EditorGUILayout.HelpBox("No Meta hand sources in this scene. Regenerate the Quest scenes with the updated setup.", MessageType.Warning);
                foreach (var hand in hands) {
                    EditorGUILayout.LabelField(hand.name, EditorStyles.boldLabel);
                    EditorGUILayout.LabelField("Data valid / tracked", hand.IsDataValid + " / " + hand.IsTracked);
                    EditorGUILayout.LabelField("Confidence / pointer", hand.HandConfidence + " / " + hand.IsPointerPoseValid);
                    EditorGUILayout.LabelField("Index pinch / system gesture", hand.GetFingerIsPinching(OVRHand.HandFinger.Index) + " / " + hand.IsSystemGestureInProgress);
                    var skeleton = hand.GetComponent<OVRSkeleton>();
                    EditorGUILayout.LabelField("Skeleton data / bones", skeleton == null ? "Missing" : skeleton.IsDataValid + " / " + (skeleton.Bones == null ? 0 : skeleton.Bones.Count));
                }
            }
            EditorGUILayout.HelpBox("If data stays invalid: enable headset hand tracking and the PC app's Developer Runtime Features, put controllers down, and restart Play. Status is displayed here only; hand poses are not recorded.", MessageType.None);
            EditorGUILayout.LabelField("Original event log", Path.Combine(Application.persistentDataPath, "export_keyPress.csv"));
            EditorGUILayout.HelpBox("The original log appends across sessions and has no participant ID. Archive it between participants using your study's data procedure. This panel adds no recording.", MessageType.None);
        }
    }
}
