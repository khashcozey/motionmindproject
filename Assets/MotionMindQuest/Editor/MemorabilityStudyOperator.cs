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
            EditorGUILayout.LabelField("Gesture Recording — OBS WebSocket v5", EditorStyles.boldLabel);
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
            EditorGUILayout.LabelField("Connection", recording.ConnectionStatus);
            EditorGUILayout.LabelField("Recording", recording.RecordingStatus);
            EditorGUILayout.LabelField("Duration", TimeSpan.FromSeconds(recording.Duration).ToString(@"hh\:mm\:ss"));
            EditorGUILayout.LabelField("Current attempt", recording.CurrentAttemptNumber.ToString());
            EditorGUILayout.SelectableLabel("Last saved video: " + (recording.LastSavedFile ?? "None"), GUILayout.Height(34));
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
            invalidReason = EditorGUILayout.TextField("Invalid reason", invalidReason);
            using (new EditorGUI.DisabledScope(!recording.CanFlagInvalid || string.IsNullOrWhiteSpace(invalidReason)))
                if (GUILayout.Button("Flag Recording as Invalid")) { recording.FlagInvalid(invalidReason); invalidReason = ""; }
            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(recording.RecordingFolder) || !Directory.Exists(recording.RecordingFolder)))
                if (GUILayout.Button("Open Recording Folder")) EditorUtility.RevealInFinder(recording.RecordingFolder);
        }


        void DrawAssistance(MemorabilityStudyController study)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Assisted recall", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Camera", study.Capture.Source?.Status ?? "Not initialized");
            EditorGUILayout.LabelField("Backend", study.BackendStatus);
            study.BackendUrl = EditorGUILayout.TextField("PC backend", study.BackendUrl);
            if (GUILayout.Button("Check backend readiness")) study.CheckBackend();
            if (study.Capture.Source != null && !study.Capture.Source.Ready && GUILayout.Button("OFFLINE TEST: select recorded JPG folder")) {
                var path = EditorUtility.OpenFolderPanel("Replay frames (offline testing only)", "", "");
                if (!string.IsNullOrEmpty(path)) try { study.Capture.UseReplay(path); } catch (Exception e) { Debug.LogError(e.Message); }
            }
            var preview = study.Capture.Preview;
            if (preview != null) GUILayout.Label(preview, GUILayout.Width(320), GUILayout.Height(240));
            EditorGUILayout.LabelField("Buffered frames", study.Capture.BufferedFrames.ToString());
            if (!string.IsNullOrEmpty(study.Capture.Warning)) EditorGUILayout.HelpBox(study.Capture.Warning, MessageType.Warning);
            if (study.UnaidedObservation == null) {
                if (GUILayout.Button("Record unaided: incomplete")) study.RecordUnaided("incomplete");
                if (GUILayout.Button("Record unaided: unsuccessful")) study.RecordUnaided("unsuccessful");
                if (GUILayout.Button("Record unaided: no attempt")) study.RecordUnaided("no_attempt");
            } else EditorGUILayout.LabelField("Unaided observation", study.UnaidedObservation);
            if (study.Capture.Frozen == null) {
                if (GUILayout.Button("Freeze and save preceding gesture attempt")) study.FreezeAttempt();
            } else {
                var attempt = study.Capture.Frozen;
                EditorGUILayout.LabelField("Attempt", attempt.attemptId + " / " + attempt.provenance);
                replayIndex = EditorGUILayout.IntSlider("Replay frame", replayIndex, 0, attempt.frames.Length - 1);
                if (GUILayout.Button(replayPlaying ? "Pause replay" : "Play replay")) replayPlaying = !replayPlaying;
                var file = Path.Combine(study.Log.directory, "attempts", attempt.attemptId, attempt.frames[replayIndex].file);
                if (file != replayFile) {
                    if (replayTexture == null) replayTexture = new Texture2D(2, 2);
                    replayTexture.LoadImage(File.ReadAllBytes(file)); replayFile = file;
                }
                GUILayout.Label(replayTexture, GUILayout.Width(320), GUILayout.Height(240));
                EditorGUILayout.LabelField("Frame time", attempt.frames[replayIndex].monotonicMs.ToString("F1") + " ms");
                if (GUILayout.Button("Discard and re-record")) { study.DiscardAttempt(); replayFile = null; replayIndex = 0; replayPlaying = false; }
            }
            using (new EditorGUI.DisabledScope(!study.CanAskAi || study.AiResult != null))
                if (GUILayout.Button("Ask AI: identify intent")) study.AskAi();
            EditorGUILayout.LabelField("AI state", study.AiState);
            if (study.AiState == "analyzing" && GUILayout.Button("Cancel analysis")) study.CancelAi();
            if (!string.IsNullOrEmpty(study.AiError)) EditorGUILayout.HelpBox(study.AiError, MessageType.Error);
            if (study.AiResult != null) {
                var result = study.AiResult.result;
                EditorGUILayout.LabelField("Result", result.status == "predicted" ?
                    result.intent_id + " — " + StudyReferents.DisplayPrompt(result.intent_id) : result.status);
                EditorGUILayout.HelpBox(result.observable_evidence, MessageType.Info);
                if (result.status == "predicted" && GUILayout.Button("Apply predicted response")) study.ApplyPredictedResponse();
                if (GUILayout.Button("Dismiss")) study.DismissAi();
            }
            if (!study.ResponseRecorded && study.UnaidedObservation != null) {
                if (GUILayout.Button("Record attempted trial outcome (no animation)")) study.RecordAssistedOutcome(true);
                if (GUILayout.Button("Record no-attempt outcome")) study.RecordAssistedOutcome(false);
            }
        }

        void DrawManualResponse(MemorabilityStudyController study)
        {
            var protocol = study.Protocol;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Wizard of Oz controls", EditorStyles.boldLabel);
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
            using (new EditorGUI.DisabledScope(!study.CanManualRespond || !study.CanExecuteObjectAction))
                if (GUILayout.Button("Execute Requested Action")) study.ExecuteManualAction(protocol.ReferentId);
            using (new EditorGUI.DisabledScope(!study.CanManualRespond || !study.CanChooseObjectResponse))
                if (GUILayout.Button("No Object Response")) study.NoObjectResponse();

            if (protocol.Phase == StudyPhase.Recall)
            foreach (var category in new[] { "Movement", "Rotation", "Scaling", "Abstract Actions" }) {
                EditorGUILayout.LabelField(category, EditorStyles.boldLabel);
                int column = 0;
                for (int id = 1; id <= StudyReferents.Prompts.Length; id++) {
                    if (StudyReferents.Category(id) != category) continue;
                    if (column++ % 2 == 0) EditorGUILayout.BeginHorizontal();
                    var previous = GUI.backgroundColor;
                    if (id == protocol.ReferentId) GUI.backgroundColor = new Color(0.55f, 0.9f, 0.55f);
                    int actionId = id;
                    using (new EditorGUI.DisabledScope(!study.CanManualRespond || !study.CanExecuteObjectAction))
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
                    configuration.captureSeconds = EditorGUILayout.IntSlider("Buffer seconds", configuration.captureSeconds, 3, 15);
                    configuration.captureFps = EditorGUILayout.IntSlider("Capture FPS", configuration.captureFps, 2, 15);
                    configuration.captureWidth = EditorGUILayout.IntField("Frame width", configuration.captureWidth);
                    configuration.captureHeight = EditorGUILayout.IntField("Frame height", configuration.captureHeight);
                    configuration.submittedFrameCap = EditorGUILayout.IntSlider("Submitted frame cap", configuration.submittedFrameCap, 2, 24);
                    EditorGUILayout.LabelField("Reference policy", "none (semantic only)");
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
            EditorGUILayout.LabelField(protocol.configuration.pilot ? "PILOT SESSION" : "MEASURED SESSION", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Participant", protocol.configuration.participantId);
            EditorGUILayout.LabelField("Session", study.Log.sessionId);
            EditorGUILayout.LabelField("Condition / run", protocol.configuration.condition + " / " + protocol.configuration.runOrdinal);
            EditorGUILayout.LabelField("Gesture set / block", protocol.Source + " / " + (protocol.BlockIndex + 1) + " of 3");
            EditorGUILayout.LabelField("Phase", protocol.Phase.ToString());
            EditorGUILayout.LabelField("Responses", protocol.Responses + " / 198");
            EditorGUILayout.LabelField("Head tracking", study.HeadTracked ? "Ready" : "Not tracked");
            EditorGUILayout.SelectableLabel(study.Log.directory, GUILayout.Height(36));
            if (GUILayout.Button("Open session folder")) EditorUtility.RevealInFinder(study.Log.directory);
            DrawRecording(study);
            if (protocol.HasTrial) {
                EditorGUILayout.LabelField("Trial / referent", (protocol.TrialIndex + 1) + " of 22 / " + protocol.ReferentId);
                EditorGUILayout.HelpBox(StudyReferents.DisplayPrompt(protocol.ReferentId), MessageType.None);
                if (protocol.Phase == StudyPhase.Training && protocol.Source != GestureSource.UD && !protocol.TutorialShown) {
                    using (new EditorGUI.DisabledScope(study.TutorialPlaying || protocol.Paused)) {
                        if (GUILayout.Button("Play assigned gesture tutorial")) study.PlayTutorial();
                        if (protocol.configuration.pilot && GUILayout.Button("PILOT ONLY: use tutorial placeholder")) study.ConfirmPilotTutorial();
                    }
                }
                if (protocol.Phase == StudyPhase.Recall && protocol.configuration.condition == "assisted") DrawAssistance(study);
                DrawManualResponse(study);
                using (new EditorGUI.DisabledScope(!study.CanAdvanceTrial))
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
