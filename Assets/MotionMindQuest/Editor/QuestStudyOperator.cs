using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MotionMind.Editor
{
    // Mode launcher and researcher guide; no device recording or recall scoring.
    public class QuestStudyOperator : EditorWindow
    {
        [MenuItem("Tools/MotionMind/Study Operator Guide and Hand Status")]
        public static void Open() { GetWindow<QuestStudyOperator>("MotionMind operator"); }
        void OnInspectorUpdate() { Repaint(); }

        void OnGUI()
        {
            EditorGUILayout.LabelField("Scene", SceneManager.GetActiveScene().name);
            if (SceneManager.GetActiveScene().path == MemorabilityStudySetup.ScenePath) {
                EditorGUILayout.HelpBox("UD/ED/XD recall uses the Memorability Study Operator window.", MessageType.Info);
                if (GUILayout.Button("Open Memorability Study Operator")) MemorabilityStudyOperator.Open();
                return;
            }
            bool sandbox = SceneManager.GetActiveScene().path == QuestProjectSetup.ManipulationScene;
            EditorGUILayout.HelpBox(sandbox
                ? "Manipulation sandbox: trial scripts and Animators are disabled. Stop Play and open Quest Link Study for participant sessions."
                : "This scene runs speech/gesture elicitation. For UD/ED/XD recall, use Tools > MotionMind > Run Memorability Study.", MessageType.Info);
            if (!EditorApplication.isPlayingOrWillChangePlaymode && GUILayout.Button("Run Memorability Study (UD / ED / XD)")) {
                MemorabilityStudySetup.RunStudy();
                GUIUtility.ExitGUI();
            }
            if (!EditorApplication.isPlayingOrWillChangePlaymode
                && GUILayout.Button("Run Direct Interaction (grab, move, rotate, resize)")) {
                QuestProjectSetup.RunDirectInteraction();
                GUIUtility.ExitGUI();
            }
            if (sandbox) {
                EditorGUILayout.LabelField("Direct interaction controls", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("Hands: release your pinch, then pinch near an object or aim a grab ray.");
                EditorGUILayout.LabelField("Controllers: aim at an object and hold the grip button.");
                EditorGUILayout.LabelField("Move / rotate while holding; grab the same object with both hands to resize.");
                EditorGUILayout.LabelField("Keyboard R: bring objects back in front of your current position.");
            } else {
                EditorGUILayout.LabelField("Original study: researcher keyboard", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("1: Speech > Speech+Gesture > Gesture");
                EditorGUILayout.LabelField("2: Gesture > Speech > Speech+Gesture");
                EditorGUILayout.LabelField("3: Speech+Gesture > Gesture > Speech");
                EditorGUILayout.LabelField("All assignments begin with 6 practice items.");
                EditorGUILayout.LabelField("Up: cue; Right: response/advance; Down: reset.");
                EditorGUILayout.LabelField("After final item: Up then Left to change block.");
                EditorGUILayout.HelpBox("Click Game view before using keys. The participant proposes a gesture; the researcher triggers the result. Prescribing sandbox pinch controls changes the elicitation task.", MessageType.None);
                if (EditorApplication.isPlaying && Initialization.HasActiveBlock) {
                    EditorGUILayout.LabelField("Block", Initialization.order == 0 ? "Practice" : Initialization.order + " / 3");
                    int index = Initialization.order == 0 ? Initialization.j : Initialization.i;
                    EditorGUILayout.LabelField("Completed items", index + " / " + (Initialization.order == 0 ? 6 : 22));
                }
            }
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Live optical hand tracking", EditorStyles.boldLabel);
            var adapter = Object.FindObjectOfType<QuestObjectManipulation>();
            if (EditorApplication.isPlaying && adapter != null) {
                if (adapter.WaitingForHeadTracking)
                    EditorGUILayout.HelpBox("Waiting for a tracked headset pose. Wear the headset and keep Quest Link active; objects will be placed in front of you when tracking starts.", MessageType.Info);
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
