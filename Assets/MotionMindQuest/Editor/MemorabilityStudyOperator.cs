using System;
using System.IO;
using MotionMind.Study;
using UnityEditor;
using UnityEngine;

namespace MotionMind.Editor
{
    public class MemorabilityStudyOperator : EditorWindow
    {
        StudyConfiguration configuration = new StudyConfiguration();
        string note = "";
        Vector2 scroll;

        [MenuItem("Tools/MotionMind/Memorability Study Operator")]
        public static void Open()
        {
            var window = GetWindow<MemorabilityStudyOperator>("Memorability study");
            window.minSize = new Vector2(560, 620);
            window.Show();
        }
        void OnInspectorUpdate() { Repaint(); }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            try { Draw(); } finally { EditorGUILayout.EndScrollView(); }
        }

        void Draw()
        {
            EditorGUILayout.HelpBox("UD / ED / XD memorability study. Participants perform gestures; the researcher triggers object responses. Direct grabbing is a separate practice mode.", MessageType.Info);
            var study = UnityEngine.Object.FindObjectOfType<MemorabilityStudyController>();
            if (!EditorApplication.isPlaying) {
                EditorGUILayout.HelpBox("Use Run Memorability Study, then enter the session details here. This does not start a participant record automatically.", MessageType.Info);
                if (GUILayout.Button("Run Memorability Study")) { MemorabilityStudySetup.RunStudy(); GUIUtility.ExitGUI(); }
                return;
            }
            if (study == null) { EditorGUILayout.HelpBox("The memorability scene is not active. Stop Play and use Run Memorability Study.", MessageType.Warning); return; }
            if (study.Error != null) EditorGUILayout.HelpBox(study.Error, MessageType.Error);
            if (study.Protocol == null) {
                configuration.participantId = EditorGUILayout.TextField("Participant ID (pseudonym)", configuration.participantId);
                configuration.group = EditorGUILayout.IntSlider("Latin-square group", configuration.group, 1, 3);
                configuration.seed = EditorGUILayout.IntField("Randomization seed", configuration.seed);
                if (GUILayout.Button("Choose a new seed")) configuration.seed = Guid.NewGuid().GetHashCode();
                configuration.pilot = EditorGUILayout.Toggle("PILOT / not measured data", configuration.pilot);
                if (configuration.pilot)
                    EditorGUILayout.HelpBox("Pilot sessions may use explicitly marked tutorial placeholders. They are not a replication with the original gesture sets.", MessageType.Warning);
                configuration.materialsManifest = EditorGUILayout.TextField("Tutorial manifest JSON", configuration.materialsManifest);
                if (GUILayout.Button("Select tutorial manifest")) {
                    var selected = EditorUtility.OpenFilePanel("Original gesture tutorial manifest", "", "json");
                    if (!string.IsNullOrEmpty(selected)) configuration.materialsManifest = selected;
                }
                configuration.recordingReference = EditorGUILayout.TextField("External video reference", configuration.recordingReference);
                EditorGUILayout.HelpBox("Start external gesture video/audio recording before beginning. This app writes event markers and coding templates, not participant video or automatic recall scores.", MessageType.Info);
                if (GUILayout.Button("Begin participant session")) study.Begin(configuration);
                return;
            }

            var protocol = study.Protocol;
            EditorGUILayout.LabelField(protocol.configuration.pilot ? "PILOT SESSION" : "MEASURED SESSION", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Participant", protocol.configuration.participantId);
            EditorGUILayout.LabelField("Session", study.Log.sessionId);
            EditorGUILayout.LabelField("Gesture set / block", protocol.Source + " / " + (protocol.BlockIndex + 1) + " of 3");
            EditorGUILayout.LabelField("Phase", protocol.Phase.ToString());
            EditorGUILayout.LabelField("Responses", protocol.Responses + " / 198");
            EditorGUILayout.LabelField("Head tracking", study.HeadTracked ? "Ready" : "Not tracked");
            EditorGUILayout.SelectableLabel(study.Log.directory, GUILayout.Height(36));
            if (GUILayout.Button("Open session folder")) EditorUtility.RevealInFinder(study.Log.directory);
            if (protocol.HasTrial) {
                EditorGUILayout.LabelField("Trial / referent", (protocol.TrialIndex + 1) + " of 22 / " + protocol.ReferentId);
                EditorGUILayout.HelpBox(StudyReferents.Prompts[protocol.ReferentId - 1], MessageType.None);
                if (protocol.Phase == StudyPhase.Training && protocol.Source != GestureSource.UD && !protocol.TutorialShown) {
                    using (new EditorGUI.DisabledScope(study.TutorialPlaying || protocol.Paused)) {
                        if (GUILayout.Button("Play assigned gesture tutorial")) study.PlayTutorial();
                        if (protocol.configuration.pilot && GUILayout.Button("PILOT ONLY: use tutorial placeholder")) study.ConfirmPilotTutorial();
                    }
                }
                using (new EditorGUI.DisabledScope(!protocol.CanRecordResponse || study.ResponseRecorded || !study.HeadTracked)) {
                    if (GUILayout.Button("Gesture performed → trigger object response (Right arrow)")) study.RecordResponse(true);
                    if (protocol.Phase == StudyPhase.Recall && GUILayout.Button("No gesture attempt → record without animation")) study.RecordResponse(false);
                }
                using (new EditorGUI.DisabledScope(protocol.Paused || !study.ResponseRecorded))
                    if (GUILayout.Button("Next phase / cue (Up arrow)")) study.Next();
            }
            else if (protocol.Phase == StudyPhase.Drawing) {
                double remaining = protocol.DrawingRemaining(study.Now);
                EditorGUILayout.HelpBox("Headset off: participant draws their favourite animal. Remaining: " + Math.Ceiling(remaining) + " seconds. Pausing does not stop the retention interval.", MessageType.Info);
                using (new EditorGUI.DisabledScope(protocol.Paused || remaining > 0))
                    if (GUILayout.Button("Drawing complete → show recall instructions")) study.Next();
            }
            else if (protocol.Phase == StudyPhase.RecallInstructions || protocol.Phase == StudyPhase.BetweenBlocks) {
                using (new EditorGUI.DisabledScope(protocol.Paused || !study.HeadTracked))
                    if (GUILayout.Button(protocol.Phase == StudyPhase.RecallInstructions ? "Instructions read aloud / questions answered → begin recall" : "Begin next gesture set")) study.Next();
            }
            if (protocol.Phase == StudyPhase.Completed || protocol.Phase == StudyPhase.Aborted) {
                EditorGUILayout.HelpBox("Session ended. Preserve the session folder and external recording. Code recall-coding.csv against each participant's learned/created gestures. Stop and restart Play for another participant.", MessageType.Info);
                return;
            }
            if (GUILayout.Button(protocol.Paused ? "Resume session" : "Pause session")) study.TogglePause();
            note = EditorGUILayout.TextField("Researcher note", note);
            if (GUILayout.Button("Record note / video synchronization marker")) { study.AddNote(note); note = ""; }
            if (GUILayout.Button("Abort session"))
                if (EditorUtility.DisplayDialog("End this session?", "Existing records will be retained and the session marked aborted.", "Abort", "Continue")) study.Abort();
        }
    }
}
