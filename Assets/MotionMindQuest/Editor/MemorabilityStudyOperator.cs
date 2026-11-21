using System;
using System.IO;
using MotionMind.Study;
using UnityEditor;
using UnityEngine;

namespace MotionMind.Editor
{
    public class MemorabilityStudyOperator : EditorWindow
    {
        StudyConfiguration configuration = new StudyConfiguration { pairId = "", runId = "" };
        string note = "";
        string obsPassword = "", invalidReason = "";
        int manualRecordingIndex, manualPredictionIndex;
        string displayedTrialKey, selectedRecordingId;
        bool showRecordingSettings = true, showSessionDetails, showRecordingRecovery, showAssistanceRecovery, showLegacyCapture;
        string manualResponse = "", manualModel = "ChatGPT Plus", manualReason = "", manualConfidence = "Medium";
        string ffmpegPath = EditorPrefs.GetString("MotionMind.FfmpegExecutable", "");
        string researchRoot = EditorPrefs.GetString("MotionMind.ResearchDataDirectory", "");
        KeyCode recordingStartKey = (KeyCode)EditorPrefs.GetInt("MotionMind.ObsStartKey", (int)KeyCode.F8);
        KeyCode recordingStopKey = (KeyCode)EditorPrefs.GetInt("MotionMind.ObsStopKey", (int)KeyCode.F9);
        Vector2 scroll;
        int replayIndex;
        Texture2D replayTexture;
        string replayFile;
        bool replayPlaying;
        double replayLastStep;

        [MenuItem("Tools/MotionMind/Memorability Study Operator")]
        public static void Open()
        {
            var window = GetWindow<MemorabilityStudyOperator>("Memorability study");
            window.minSize = new Vector2(560, 620);
            window.Show();
        }
        void OnInspectorUpdate()
        {
            if (replayPlaying && EditorApplication.timeSinceStartup - replayLastStep >= 0.125) {
                var study = UnityEngine.Object.FindObjectOfType<MemorabilityStudyController>();
                var count = study?.Capture?.Frozen?.frames?.Length ?? 0;
                if (count > 0) replayIndex = (replayIndex + 1) % count;
                replayLastStep = EditorApplication.timeSinceStartup;
            }
            Repaint();
        }

        void OnGUI()
        {
            if (Event.current.type == EventType.KeyDown && EditorApplication.isPlaying) {
                var live = UnityEngine.Object.FindObjectOfType<MemorabilityStudyController>();
                if (live != null && live.Protocol != null) {
                    if (Event.current.keyCode == recordingStartKey && live.Recording.CanStart) { live.Recording.StartRecording(); Event.current.Use(); }
                    else if (Event.current.keyCode == recordingStopKey && live.Recording.CanStop) { live.Recording.StopAndSave(); Event.current.Use(); }
                }
            }
            scroll = EditorGUILayout.BeginScrollView(scroll);
            try { Draw(); } finally { EditorGUILayout.EndScrollView(); }
        }

        void DrawRecording(MemorabilityStudyController study)
        {
            var recording = study.Recording;
            EditorGUILayout.Space();
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("1  •  Record gesture", EditorStyles.boldLabel);
            showRecordingSettings = EditorGUILayout.Foldout(showRecordingSettings, "OBS connection and storage", true);
            if (showRecordingSettings) {
                EditorGUILayout.LabelField("Research Data Directory", study.Protocol.configuration.researchDataDirectory == "" ?
                    Path.Combine(Application.persistentDataPath, "MemorabilitySessions") : study.Protocol.configuration.researchDataDirectory);
                recording.Endpoint = EditorGUILayout.TextField("OBS endpoint", recording.Endpoint);
                obsPassword = EditorGUILayout.PasswordField("OBS password", obsPassword);
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(recording.Busy || recording.ConnectionStatus == "Connected"))
                if (GUILayout.Button("Connect OBS")) recording.Connect(obsPassword);
            using (new EditorGUI.DisabledScope(recording.Busy || recording.BlocksTrial || recording.ConnectionStatus != "Connected"))
                if (GUILayout.Button("Disconnect OBS")) recording.Disconnect();
            EditorGUILayout.EndHorizontal();
                ffmpegPath = EditorGUILayout.TextField("FFmpeg executable", ffmpegPath);
                if (GUILayout.Button("Select ffmpeg.exe")) {
                    var selected = EditorUtility.OpenFilePanel("Select ffmpeg.exe", Path.GetDirectoryName(ffmpegPath) ?? "", "exe");
                    if (!string.IsNullOrEmpty(selected)) ffmpegPath = selected;
                }
                EditorPrefs.SetString("MotionMind.FfmpegExecutable", ffmpegPath);
                study.ManualLlm.FfmpegExecutable = ffmpegPath;
                if (ManualLlmAssistance.ResolveFfmpeg(ffmpegPath, Environment.GetEnvironmentVariable("PATH")) == null)
                    EditorGUILayout.HelpBox("MKV preparation needs FFmpeg. Install the Windows FFmpeg build, add its bin folder to PATH and restart Unity, or select ffmpeg.exe above. MP4 recordings can be copied without FFmpeg.", MessageType.Info);
            }
            EditorGUILayout.LabelField("Connection", recording.ConnectionStatus);
            EditorGUILayout.LabelField("Recording", recording.RecordingStatus);
            EditorGUILayout.LabelField("Duration", TimeSpan.FromSeconds(recording.Duration).ToString(@"hh\:mm\:ss"));
            EditorGUILayout.LabelField("Current attempt", recording.CurrentAttemptNumber.ToString());
            EditorGUILayout.LabelField("Last saved", recording.LastFinalized == null ? "None" :
                "Attempt " + recording.LastFinalized.attemptNumber + " — " + Path.GetFileName(recording.LastSavedFile));
            if (!string.IsNullOrEmpty(recording.Error)) EditorGUILayout.HelpBox(recording.Error, MessageType.Error);
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(!recording.CanStart))
                if (GUILayout.Button("Start Recording (" + recordingStartKey + ")")) recording.StartRecording();
            using (new EditorGUI.DisabledScope(!recording.CanStop))
                if (GUILayout.Button("Stop & Save (" + recordingStopKey + ")")) recording.StopAndSave();
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(recording.LastSavedFile) || !File.Exists(recording.LastSavedFile)))
                if (GUILayout.Button("Preview Recording")) EditorUtility.OpenWithDefaultApp(recording.LastSavedFile);
            using (new EditorGUI.DisabledScope(!recording.CanRetry))
                if (GUILayout.Button("Record Another Attempt")) recording.RecordAnotherAttempt();
            EditorGUILayout.EndHorizontal();
            showRecordingRecovery = EditorGUILayout.Foldout(showRecordingRecovery, "Recording recovery and files", true);
            if (showRecordingRecovery) {
            invalidReason = EditorGUILayout.TextField("Invalid reason", invalidReason);
            using (new EditorGUI.DisabledScope(!recording.CanFlagInvalid || string.IsNullOrWhiteSpace(invalidReason)))
                if (GUILayout.Button("Flag Recording as Invalid")) { recording.FlagInvalid(invalidReason); invalidReason = ""; }
            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(recording.RecordingFolder) || !Directory.Exists(recording.RecordingFolder)))
                if (GUILayout.Button("Open Recording Folder")) EditorUtility.RevealInFinder(recording.RecordingFolder);
            }
            EditorGUILayout.EndVertical();
        }


        void DrawManualLlm(MemorabilityStudyController study)
        {
            var manual = study.ManualLlm;
            manual.FfmpegExecutable = ffmpegPath;
            EditorGUILayout.Space();
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("3  •  Manual LLM assistance", EditorStyles.boldLabel);
            if (study.Evaluation == null) EditorGUILayout.HelpBox("First save the gesture, then record the human recall evaluation above.", MessageType.Info);
            EditorGUILayout.LabelField("Status", manual.Status);
            EditorGUILayout.LabelField("Prediction", manual.PredictionRecorded ?
                (manual.PredictedId == 0 ? "Uncertain" : manual.PredictedId + " — " + ManualLlmAssistanceLabel(manual.PredictedId)) : "Pending");
            EditorGUILayout.LabelField("Feedback", manual.FeedbackVisible ? "Visible" : "Hidden");
            EditorGUILayout.LabelField("Object response", study.ResponseRecorded ? (study.ExecutedIntentId == 0 ? "None" : study.ExecutedIntentId.ToString()) : "Pending");
            var attempts = study.Recording.CurrentTrialSavedAttempts;
            string[] labels = new string[attempts.Count];
            for (int i = 0; i < attempts.Count; i++) labels[i] = "Attempt " + attempts[i].attemptNumber + " — " + attempts[i].recordingId;
            if (attempts.Count > 0) {
                int selected = -1;
                for (int i = 0; i < attempts.Count; i++) if (attempts[i].recordingId == selectedRecordingId) selected = i;
                if (selected < 0) selected = attempts.Count - 1;
                manualRecordingIndex = EditorGUILayout.Popup("Saved attempt", selected, labels);
                selectedRecordingId = attempts[manualRecordingIndex].recordingId;
            }
            else EditorGUILayout.HelpBox("No finalized recording for this trial.", MessageType.Info);
            using (new EditorGUI.DisabledScope(!manual.CanPrepare || attempts.Count == 0))
                if (GUILayout.Button("Prepare Video for ChatGPT")) {
                    try { manual.Prepare(attempts[manualRecordingIndex]); }
                    catch (Exception error) { EditorUtility.DisplayDialog("Video preparation unavailable", error.Message, "OK"); }
                }
            if (!string.IsNullOrEmpty(manual.Error)) EditorGUILayout.HelpBox(manual.Error, MessageType.Error);
            if (!string.IsNullOrEmpty(manual.PreparedPath)) {
                EditorGUILayout.SelectableLabel(manual.PreparedPath, GUILayout.Height(32));
                if (GUILayout.Button("Open Prepared Video Folder")) EditorUtility.RevealInFinder(Path.GetDirectoryName(manual.PreparedPath));
                if (GUILayout.Button("Open Prepared Video")) EditorUtility.OpenWithDefaultApp(manual.PreparedPath);
                EditorGUILayout.HelpBox("Preview the entire clip. Confirm it is suitable under the approved protocol and contains no visible target gesture, task label, object response, or identifying information.", MessageType.Warning);
                using (new EditorGUI.DisabledScope(manual.VideoReviewed))
                    if (GUILayout.Button("Confirm video reviewed and suitable for upload")) manual.ConfirmVideoReview();
                if (manual.VideoReviewed) EditorGUILayout.LabelField("Video review", "Confirmed and logged");
            }
            using (new EditorGUI.DisabledScope(!manual.VideoReviewed)) {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Copy Standardized Prompt")) EditorGUIUtility.systemCopyBuffer = ManualLlmAssistance.StandardPrompt;
                if (GUILayout.Button("Open ChatGPT")) Application.OpenURL("https://chatgpt.com");
                EditorGUILayout.EndHorizontal();
            }
            using (new EditorGUI.DisabledScope(!manual.VideoReviewed || manual.AnalysisStarted))
                if (GUILayout.Button("Manual analysis started")) manual.StartAnalysis();
            using (new EditorGUI.DisabledScope(!manual.AnalysisStarted || manual.ResultAvailable))
                if (GUILayout.Button("ChatGPT result available")) manual.ConfirmResultAvailable();
            string[] options = new string[24]; options[0] = "Select ChatGPT result…"; options[1] = "Uncertain";
            for (int i = 1; i <= 22; i++) options[i + 1] = i + " — " + ManualLlmAssistanceLabel(i);
            manualPredictionIndex = EditorGUILayout.Popup("Recognized Gesture", manualPredictionIndex, options);
            manualConfidence = EditorGUILayout.Popup("Confidence", manualConfidence == "High" ? 0 : manualConfidence == "Low" ? 2 : 1,
                new[] { "High", "Medium", "Low" }) switch { 0 => "High", 2 => "Low", _ => "Medium" };
            manualModel = EditorGUILayout.TextField("Model label / version", manualModel);
            EditorGUILayout.LabelField("Original LLM response");
            manualResponse = EditorGUILayout.TextArea(manualResponse, GUILayout.MinHeight(54));
            using (new EditorGUI.DisabledScope(!manual.CanRecord || !manual.ResultAvailable || manualPredictionIndex == 0 || string.IsNullOrWhiteSpace(manualModel))) {
                if (!manual.PredictionRecorded && GUILayout.Button("Record LLM Prediction")) manual.RecordPrediction(manualPredictionIndex - 1, manualConfidence, manualModel, manualResponse);
                if (manual.PredictionRecorded && GUILayout.Button("Correct Entered Prediction")) {
                    if (!manual.FeedbackShownThisTrial || EditorUtility.DisplayDialog("Correct a displayed prediction?", "The participant may already have seen the earlier result. Both entries will remain in the event log.", "Record correction", "Cancel"))
                        manual.RecordPrediction(manualPredictionIndex - 1, manualConfidence, manualModel, manualResponse, true);
                }
            }
            if (manual.FeedbackShownThisTrial) EditorGUILayout.HelpBox("The participant has seen feedback on this trial. Corrections remain in the audit log; hide and show again to display the corrected result.", MessageType.Warning);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("4  •  Participant feedback and object response", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(!manual.PredictionRecorded || manual.Skipped || manual.FeedbackVisible || study.Recording.BlocksTrial))
                if (GUILayout.Button("Show Recognized Gesture")) manual.Show();
            using (new EditorGUI.DisabledScope(!manual.FeedbackVisible))
                if (GUILayout.Button("Hide Recognized Gesture")) manual.Hide();
            EditorGUILayout.EndHorizontal();
            using (new EditorGUI.DisabledScope(!manual.FeedbackVisible))
                if (GUILayout.Button("Clear LLM Feedback")) manual.Hide();
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(!manual.PredictionRecorded || manual.PredictedId == 0 || study.ResponseRecorded))
                if (GUILayout.Button("Apply Predicted Action")) manual.Apply();
            using (new EditorGUI.DisabledScope(!manual.PredictionRecorded || study.ResponseRecorded))
                if (GUILayout.Button("No Object Response")) manual.NoResponse();
            EditorGUILayout.EndHorizontal();
            showAssistanceRecovery = EditorGUILayout.Foldout(showAssistanceRecovery, "Unavailable or skip recovery", true);
            if (showAssistanceRecovery) {
            manualReason = EditorGUILayout.TextField("Reason", manualReason);
            using (new EditorGUI.DisabledScope(!manual.Eligible || manual.Resolved || string.IsNullOrWhiteSpace(manualReason)))
                if (GUILayout.Button("Mark LLM Unavailable / Skip Assistance") &&
                    EditorUtility.DisplayDialog("Skip manual assistance?", "This reason will be logged. Record the object response separately before advancing.", "Skip assistance", "Cancel")) manual.Skip(manualReason);
            }
            EditorGUILayout.EndVertical();
        }
        static string ManualLlmAssistanceLabel(int id) => ManualLlmAssistance.ActionNames[id - 1];

        void DrawManualResponse(MemorabilityStudyController study)
        {
            var protocol = study.Protocol;
            EditorGUILayout.Space();
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(protocol.Phase == StudyPhase.Recall ? "2  •  Human recall evaluation" : "2  •  Gesture and object response", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Requested action", protocol.ReferentId + " — " + StudyReferents.DisplayPrompt(protocol.ReferentId));
            if (protocol.Phase == StudyPhase.Recall)
                EditorGUILayout.LabelField("Recall evaluation", study.Evaluation?.ToString() ?? "Pending");
            else EditorGUILayout.LabelField("Gesture status", study.AttemptStatus == "" ? "Pending" : study.AttemptStatus);
            EditorGUILayout.LabelField("Object response", study.ResponseRecorded ?
                (study.ExecutedIntentId == 0 ? "None" : study.ExecutedIntentId + " — " + StudyReferents.DisplayPrompt(study.ExecutedIntentId)) : "Pending");
            if (protocol.Phase == StudyPhase.Training && protocol.Source == GestureSource.UD) {
                using (new EditorGUI.DisabledScope(!study.CanManualRespond || study.NoGestureCreated))
                    if (GUILayout.Button("Demonstrate Object Animation")) study.DemonstrateObjectAnimation();
                using (new EditorGUI.DisabledScope(!study.CanManualRespond || study.GestureCreated || study.NoGestureCreated)) {
                    if (GUILayout.Button("Gesture Created")) study.MarkGestureCreated();
                    if (GUILayout.Button("No Gesture Created")) study.MarkNoGestureCreated();
                }
                using (new EditorGUI.DisabledScope(!study.CanManualRespond || !study.GestureCreated))
                    if (GUILayout.Button("Redefine Gesture")) study.RedefineGesture();
            } else if (protocol.Phase != StudyPhase.Recall) {
                using (new EditorGUI.DisabledScope(!study.CanManualRespond || study.GesturePerformed))
                    if (GUILayout.Button("Gesture Performed")) study.RecordGesturePerformed();
            } else {
                using (new EditorGUI.DisabledScope(!study.CanManualRespond || study.Evaluation != null)) {
                    EditorGUILayout.BeginHorizontal();
                    if (GUILayout.Button("Correct")) study.RecordEvaluation(GestureEvaluation.Correct);
                    if (GUILayout.Button("Incorrect")) study.RecordEvaluation(GestureEvaluation.Incorrect);
                    if (GUILayout.Button("Ambiguous")) study.RecordEvaluation(GestureEvaluation.Ambiguous);
                    if (GUILayout.Button("No Gesture")) study.RecordEvaluation(GestureEvaluation.NoGesture);
                    EditorGUILayout.EndHorizontal();
                }
            }
            if (protocol.Phase != StudyPhase.Recall || protocol.configuration.condition != "assisted" || study.ManualLlm.Skipped) {
                if (study.ManualLlm.Skipped) EditorGUILayout.LabelField("After skipped assistance — choose the object response", EditorStyles.miniBoldLabel);
                using (new EditorGUI.DisabledScope(!study.CanManualRespond || !study.CanExecuteObjectAction))
                    if (GUILayout.Button("Execute Requested Action")) study.ExecuteManualAction(protocol.ReferentId);
                using (new EditorGUI.DisabledScope(!study.CanManualRespond || !study.CanChooseObjectResponse))
                    if (GUILayout.Button("No Object Response")) study.NoObjectResponse();
            }

            if (protocol.Phase == StudyPhase.Recall && protocol.configuration.condition != "assisted")
            foreach (var category in new[] { "Movement", "Rotation", "Scaling", "Abstract Actions" }) {
                EditorGUILayout.LabelField(category, EditorStyles.boldLabel);
                int column = 0;
                for (int id = 1; id <= StudyReferents.Prompts.Length; id++) {
                    if (StudyReferents.Category(id) != category) continue;
                    if (column++ % 2 == 0) EditorGUILayout.BeginHorizontal();
                    var previous = GUI.backgroundColor;
                    if (id == protocol.ReferentId) GUI.backgroundColor = new Color(0.55f, 0.9f, 0.55f);
                    int actionId = id;
                    using (new EditorGUI.DisabledScope(!study.CanManualRespond || !study.CanExecuteObjectAction || study.ManualLlm.BlocksAdvance))
                        if (GUILayout.Button(id + " — " + StudyReferents.DisplayPrompt(id), GUILayout.MinWidth(250)))
                            study.ExecuteManualAction(actionId);
                    GUI.backgroundColor = previous;
                    if (column % 2 == 0) EditorGUILayout.EndHorizontal();
                }
                if (column % 2 != 0) EditorGUILayout.EndHorizontal();
            }
            using (new EditorGUI.DisabledScope(!study.CanResetObjects))
                if (GUILayout.Button("Reset Objects")) study.ResetObjects();
            if (study.AnimationPending && !study.CanResetObjects && !study.CanAdvanceTrial)
                EditorGUILayout.HelpBox("Waiting for the object animation to finish before the next cue.", MessageType.Info);
            EditorGUILayout.EndVertical();
        }

        void DrawNextStep(MemorabilityStudyController study)
        {
            var protocol = study.Protocol;
            string next;
            if (protocol.Paused) next = "Resume the session.";
            else if (study.Recording.Active || study.Recording.Busy) next = "Stop and save the OBS recording.";
            else if (study.Recording.BlocksTrial) next = "Resolve the OBS recording state.";
            else if (protocol.Phase == StudyPhase.Recall && protocol.configuration.recordGestures &&
                study.Recording.CurrentTrialSavedAttempts.Count == 0 && study.Evaluation == null)
                next = "Record and save the gesture, then score human recall.";
            else if (study.Evaluation == null && protocol.Phase == StudyPhase.Recall) next = "Record the human recall evaluation.";
            else if (protocol.Phase == StudyPhase.Recall && protocol.configuration.condition == "assisted" && !study.ManualLlm.Resolved) {
                var manual = study.ManualLlm;
                if (study.Recording.CurrentTrialSavedAttempts.Count == 0) next = "Save a valid gesture recording, or document why assistance is unavailable.";
                else if (manual.Preparing) next = "Wait for video preparation to finish.";
                else if (string.IsNullOrEmpty(manual.PreparedPath)) next = "Select an attempt and prepare the video.";
                else if (!manual.AnalysisStarted) next = "Review the prepared clip, then copy the prompt and open ChatGPT.";
                else if (!manual.ResultAvailable) next = "Wait for ChatGPT, then confirm that its result is available.";
                else if (!manual.PredictionRecorded) next = "Select and record ChatGPT's prediction.";
                else next = "Choose when to show feedback and whether to apply the predicted action.";
            }
            else if (!study.ResponseRecorded) next = "Record the object response.";
            else if (!study.CanAdvanceTrial) next = "Wait for the animation to finish.";
            else next = "Ready for the next cue.";
            EditorGUILayout.HelpBox("NEXT STEP  •  " + next, MessageType.Info);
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
                configuration.pairId = EditorGUILayout.TextField("Pair / study ID", configuration.pairId);
                configuration.runId = EditorGUILayout.TextField("Run ID", configuration.runId);
                configuration.runOrdinal = EditorGUILayout.IntSlider("Run ordinal", configuration.runOrdinal, 1, 2);
                configuration.assignedConditionOrder = EditorGUILayout.Popup("Assigned order", configuration.assignedConditionOrder == "assisted-first" ? 1 : 0,
                    new[] { "baseline-first", "assisted-first" }) == 1 ? "assisted-first" : "baseline-first";
                configuration.condition = EditorGUILayout.Popup("Condition", configuration.condition == "assisted" ? 1 : 0,
                    new[] { "baseline", "assisted" }) == 1 ? "assisted" : "baseline";
                configuration.approvedExternalProcessing = EditorGUILayout.Toggle("Approved recording + external processing", configuration.approvedExternalProcessing);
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
                if (configuration.condition == "assisted") {
                    showLegacyCapture = EditorGUILayout.Foldout(showLegacyCapture, "Legacy camera inference settings", true);
                    if (showLegacyCapture) {
                    configuration.captureSeconds = EditorGUILayout.IntSlider("Buffer seconds", configuration.captureSeconds, 3, 15);
                    configuration.captureFps = EditorGUILayout.IntSlider("Capture FPS", configuration.captureFps, 2, 15);
                    configuration.captureWidth = EditorGUILayout.IntField("Frame width", configuration.captureWidth);
                    configuration.captureHeight = EditorGUILayout.IntField("Frame height", configuration.captureHeight);
                    configuration.submittedFrameCap = EditorGUILayout.IntSlider("Submitted frame cap", configuration.submittedFrameCap, 2, 24);
                    EditorGUILayout.LabelField("Reference policy", "none (semantic only)");
                    }
                }
                configuration.recordingReference = EditorGUILayout.TextField("External video reference", configuration.recordingReference);
                researchRoot = EditorGUILayout.TextField("Research Data Directory", researchRoot);
                if (GUILayout.Button("Browse Storage Location")) {
                    var chosen = EditorUtility.OpenFolderPanel("Research Data Directory", researchRoot, "");
                    if (!string.IsNullOrEmpty(chosen)) researchRoot = chosen;
                }
                string shownRoot = string.IsNullOrWhiteSpace(researchRoot) ?
                    Path.Combine(Application.persistentDataPath, "MemorabilitySessions") : researchRoot;
                using (new EditorGUI.DisabledScope(!Directory.Exists(shownRoot)))
                    if (GUILayout.Button("Open Research Data Directory")) EditorUtility.RevealInFinder(shownRoot);
                EditorPrefs.SetString("MotionMind.ResearchDataDirectory", researchRoot);
                configuration.researchDataDirectory = researchRoot;
                if (configuration.pilot) configuration.recordGestures = EditorGUILayout.Toggle("Record gestures with OBS", configuration.recordGestures);
                else configuration.recordGestures = true;
                recordingStartKey = (KeyCode)EditorGUILayout.EnumPopup("Start recording key", recordingStartKey);
                recordingStopKey = (KeyCode)EditorGUILayout.EnumPopup("Stop recording key", recordingStopKey);
                if (recordingStartKey == recordingStopKey || recordingStartKey == KeyCode.UpArrow || recordingStopKey == KeyCode.UpArrow ||
                    recordingStartKey == KeyCode.RightArrow || recordingStopKey == KeyCode.RightArrow)
                    EditorGUILayout.HelpBox("Choose different recording keys; Up/Right Arrow are reserved for study controls.", MessageType.Error);
                else {
                    EditorPrefs.SetInt("MotionMind.ObsStartKey", (int)recordingStartKey);
                    EditorPrefs.SetInt("MotionMind.ObsStopKey", (int)recordingStopKey);
                }
                EditorGUILayout.HelpBox("Configure OBS to capture the physical gesture camera. Connect OBS after beginning the session; recordings are copied to the selected research directory.", MessageType.Info);
                bool shortcutConflict = recordingStartKey == recordingStopKey ||
                    recordingStartKey == KeyCode.UpArrow || recordingStopKey == KeyCode.UpArrow ||
                    recordingStartKey == KeyCode.RightArrow || recordingStopKey == KeyCode.RightArrow;
                using (new EditorGUI.DisabledScope(shortcutConflict))
                    if (GUILayout.Button("Begin participant session")) {
                        QuestCameraPreview.StopForStudySession();
                        study.Begin(configuration);
                    }
                return;
            }

            var protocol = study.Protocol;
            string trialKey = study.Log.sessionId + "/" + protocol.BlockIndex + "/" + protocol.Phase + "/" + protocol.TrialIndex;
            if (displayedTrialKey != trialKey) {
                displayedTrialKey = trialKey; selectedRecordingId = null; manualRecordingIndex = manualPredictionIndex = 0;
                manualResponse = manualReason = "";
            }
            EditorGUILayout.LabelField(protocol.configuration.pilot ? "PILOT SESSION" : "MEASURED SESSION", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(protocol.configuration.participantId + "  •  " + protocol.Source + "  •  " + protocol.Phase +
                (protocol.HasTrial ? "  •  Trial " + (protocol.TrialIndex + 1) + "/22" : ""), EditorStyles.largeLabel);
            if (protocol.Paused) EditorGUILayout.HelpBox("Session paused. Resume after the interruption is resolved.", MessageType.Warning);
            if (!study.HeadTracked) EditorGUILayout.HelpBox("Headset tracking unavailable. Participant actions are paused.", MessageType.Warning);
            if (protocol.HasTrial) DrawNextStep(study);
            showSessionDetails = EditorGUILayout.Foldout(showSessionDetails, "Session details and files", true);
            if (showSessionDetails) {
                EditorGUILayout.LabelField("Session ID", study.Log.sessionId);
                EditorGUILayout.LabelField("Run ID", protocol.configuration.runId);
                EditorGUILayout.LabelField("Condition / run", protocol.configuration.condition + " / " + protocol.configuration.runOrdinal);
                EditorGUILayout.LabelField("Block", (protocol.BlockIndex + 1) + " of 3");
                EditorGUILayout.LabelField("Responses", protocol.Responses + " / 198");
                EditorGUILayout.SelectableLabel(study.Log.directory, GUILayout.Height(28));
                if (GUILayout.Button("Open session folder")) EditorUtility.RevealInFinder(study.Log.directory);
            }
            if (protocol.HasTrial) {
                EditorGUILayout.LabelField("Trial / referent", (protocol.TrialIndex + 1) + " of 22 / " + protocol.ReferentId);
                EditorGUILayout.HelpBox(StudyReferents.DisplayPrompt(protocol.ReferentId), MessageType.None);
                DrawRecording(study);
                if (protocol.Phase == StudyPhase.Training && protocol.Source != GestureSource.UD && !protocol.TutorialShown) {
                    using (new EditorGUI.DisabledScope(study.TutorialPlaying || protocol.Paused)) {
                        if (GUILayout.Button("Play assigned gesture tutorial")) study.PlayTutorial();
                        if (protocol.configuration.pilot && GUILayout.Button("PILOT ONLY: use tutorial placeholder")) study.ConfirmPilotTutorial();
                    }
                }
                DrawManualResponse(study);
                if (protocol.Phase == StudyPhase.Recall && protocol.configuration.condition == "assisted") DrawManualLlm(study);
                EditorGUILayout.Space();
                using (new EditorGUI.DisabledScope(!study.CanAdvanceTrial || study.ManualLlm.BlocksAdvance))
                    if (GUILayout.Button("Next phase / cue (Up arrow)", GUILayout.Height(32))) study.Next();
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
