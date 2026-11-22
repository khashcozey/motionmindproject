using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace MotionMind.Study
{
    // Manual browser workflow. This component never contacts ChatGPT or uploads participant data.
    public sealed class ManualLlmAssistance : MonoBehaviour
    {
        public static readonly string[] ActionNames = { "Move Right", "Move Left", "Move Up", "Move Down", "Move Towards", "Move Away",
            "Roll Clockwise", "Roll Counterclockwise", "Spin Left", "Spin Right", "Rotate Up", "Rotate Down", "Enlarge", "Shrink",
            "Create", "Destroy", "Select", "Select Both", "Destroy Both", "Create Both", "Enlarge Both", "Shrink Both" };
        public static string StandardPrompt {
            get {
                var text = new StringBuilder("Analyze the hand gesture in the attached video using the complete temporal movement. Support one or two hands. Choose the most likely intended action from this list using only visible hand movements. Ignore target labels and object animations. Do not use previous trials. If evidence is insufficient, answer Uncertain.\n");
                for (int i = 0; i < ActionNames.Length; i++) text.AppendLine((i + 1) + ". " + ActionNames[i]);
                return text.Append("Respond briefly with exactly:\nPredicted ID: [1-22 or Uncertain]\nPredicted Action: [Action Name or Uncertain]\nConfidence: [High / Medium / Low]").ToString();
            }
        }
        MemorabilityStudyController owner;
        Text feedback;
        public string Status { get; private set; } = "Ready for LLM";
        public string Error { get; private set; }
        public string PreparedPath { get; private set; }
        public string RecordingId { get; private set; }
        public int PredictedId { get; private set; }
        public string Confidence { get; private set; }
        public string ModelLabel { get; private set; }
        public bool PredictionRecorded { get; private set; }
        public bool FeedbackVisible => feedbackPanel != null && feedbackPanel.activeSelf;
        public bool FeedbackShownThisTrial { get; private set; }
        public bool Resolved { get; private set; }
        public bool Skipped { get; private set; }
        public bool Preparing { get; private set; }
        public bool AnalysisStarted { get; private set; }
        public bool ResultAvailable { get; private set; }
        double preparationStart, analysisStart, predictionAt, feedbackAt;
        public string FfmpegExecutable { get; set; } = "";
        public bool VideoReviewed { get; private set; }
        PreparationIdentity activePreparation;
        CancellationTokenSource preparationCancellation;
        public sealed class PreparationIdentity
        {
            public readonly string sessionId, recordingId;
            public readonly int block, trial;
            public readonly Guid operationId;
            public PreparationIdentity(string sessionId, int block, int trial, string recordingId)
            { this.sessionId = sessionId; this.block = block; this.trial = trial; this.recordingId = recordingId; operationId = Guid.NewGuid(); }
            public bool Matches(string session, int blockIndex, int trialIndex, string recording, Guid operation) =>
                sessionId == session && block == blockIndex && trial == trialIndex && recordingId == recording && operationId == operation;
        }
        public static string ResolveFfmpeg(string configured, string pathVariable)
        {
            if (!string.IsNullOrWhiteSpace(configured)) {
                try {
                    string selected = Path.GetFullPath(configured.Trim().Trim('"'));
                    return File.Exists(selected) && Path.GetFileName(selected).Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase) ? selected : null;
                } catch (Exception error) when (error is ArgumentException || error is IOException || error is NotSupportedException) { return null; }
            }
            foreach (var folder in (pathVariable ?? "").Split(Path.PathSeparator)) {
                if (string.IsNullOrWhiteSpace(folder)) continue;
                try { string candidate = Path.Combine(folder.Trim().Trim('"'), "ffmpeg.exe"); if (File.Exists(candidate)) return candidate; }
                catch (ArgumentException) { }
            }
            return null;
        }
        // Windows CreateProcess quoting, including paths with spaces and trailing backslashes.
        public static string QuoteWindowsArgument(string value)
        {
            var result = new StringBuilder("\""); int slashes = 0;
            foreach (char character in value) {
                if (character == '\\') { slashes++; continue; }
                if (character == '"') { result.Append('\\', slashes * 2 + 1); result.Append('"'); slashes = 0; continue; }
                result.Append('\\', slashes); slashes = 0; result.Append(character);
            }
            result.Append('\\', slashes * 2); return result.Append('"').ToString();
        }
        bool Current(PreparationIdentity identity) => activePreparation != null &&
            activePreparation.Matches(identity.sessionId, identity.block, identity.trial, identity.recordingId, identity.operationId) &&
            owner?.Log?.sessionId == identity.sessionId && owner.Protocol.BlockIndex + 1 == identity.block &&
            owner.Protocol.TrialIndex + 1 == identity.trial && owner.Protocol.Phase == StudyPhase.Recall && RecordingId == identity.recordingId && !Skipped;
        void CancelPreparation()
        {
            activePreparation = null;
            preparationCancellation?.Cancel();
            preparationCancellation = null;
            Preparing = false;
        }
        public bool Eligible => owner != null && owner.Protocol != null && owner.Protocol.Phase == StudyPhase.Recall &&
            owner.Protocol.configuration.condition == "assisted" && !owner.Protocol.Paused;
        public bool CanPrepare => Eligible && owner.Evaluation != null && !owner.Recording.BlocksTrial && !Preparing && !AnalysisStarted && !PredictionRecorded && !owner.ResponseRecorded;
        public bool CanRecord => Eligible && owner.Evaluation != null && !Preparing && !owner.Recording.BlocksTrial && !Resolved;
        public bool BlocksAdvance => Eligible && !Resolved;

        GameObject feedbackPanel;

        public void Initialize(MemorabilityStudyController controller, Text promptLabel)
        {
            owner = controller;
            feedbackPanel = new GameObject("Manual LLM participant feedback", typeof(RectTransform), typeof(Image));
            feedbackPanel.SetActive(false);
            var panel = (RectTransform)feedbackPanel.transform;
            panel.SetParent(promptLabel.transform.parent, false);
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
            panel.anchoredPosition3D = new Vector3(0, -225, 0);
            panel.sizeDelta = new Vector2(1000, 180);
            var background = feedbackPanel.GetComponent<Image>();
            background.color = new Color(0.04f, 0.07f, 0.12f, 0.93f);
            background.raycastTarget = false;

            var label = new GameObject("Feedback text", typeof(RectTransform), typeof(Text));
            label.transform.SetParent(panel, false);
            feedback = label.GetComponent<Text>();
            feedback.font = promptLabel.font;
            feedback.fontSize = 42;
            feedback.fontStyle = FontStyle.Bold;
            feedback.alignment = TextAnchor.MiddleCenter;
            feedback.color = Color.white;
            feedback.horizontalOverflow = HorizontalWrapMode.Wrap;
            feedback.verticalOverflow = VerticalWrapMode.Overflow;
            feedback.raycastTarget = false;
            var rect = feedback.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
        void Event(string name, string detail = "")
        {
            if (owner?.Log == null) return;
            var p = owner.Protocol;
            string[] fields = { DateTime.UtcNow.ToString("O"), name, p.configuration.participantId, owner.Log.sessionId,
                p.configuration.runId, p.configuration.condition, p.Source.ToString(), (p.BlockIndex + 1).ToString(), p.Phase.ToString(),
                (p.TrialIndex + 1).ToString(), p.ReferentId.ToString(), RecordingId ?? "", PreparedPath ?? "",
                owner.Evaluation?.ToString() ?? "", PredictedId == 0 ? "Uncertain" : PredictedId.ToString(),
                PredictedId == 0 ? "Uncertain" : ActionNames[PredictedId - 1], Confidence ?? "", ModelLabel ?? "", detail };
            var line = new StringBuilder();
            foreach (var value in fields) { if (line.Length > 0) line.Append(','); line.Append('"').Append((value ?? "").Replace("\"", "\"\"")).Append('"'); }
            File.AppendAllText(Path.Combine(owner.Log.directory, "manual-llm-events.csv"), line.Append('\n').ToString());
        }
        public void ResetTrial()
        {
            CancelPreparation();
            if (feedbackPanel != null) feedbackPanel.SetActive(false);
            feedbackAt = 0; FeedbackShownThisTrial = false;
            Status = "Ready for LLM"; Error = null; PreparedPath = null; RecordingId = null; VideoReviewed = false;
            PredictedId = 0; Confidence = null; ModelLabel = null; PredictionRecorded = false;
            Resolved = Skipped = Preparing = AnalysisStarted = ResultAvailable = false;
        }
        public void Prepare(GestureRecordingRecord record)
        {
            if (!CanPrepare || record == null || record.status != "saved" || record.validity == "invalid" ||
                !System.Linq.Enumerable.Contains(owner.Recording.CurrentTrialSavedAttempts, record)) throw new InvalidOperationException("Select a finalized recording for this trial.");
            var source = Path.Combine(owner.Log.directory, record.relativePath);
            if (!File.Exists(source) || new FileInfo(source).Length == 0) throw new IOException("Saved recording is missing or empty.");
            string extension = Path.GetExtension(source).ToLowerInvariant();
            if (extension != ".mkv" && extension != ".mp4") throw new IOException("Only MKV and MP4 recordings can be prepared.");
            string ffmpeg = extension == ".mkv" ? ResolveFfmpeg(FfmpegExecutable, Environment.GetEnvironmentVariable("PATH")) : null;
            if (extension == ".mkv" && ffmpeg == null)
                throw new FileNotFoundException("FFmpeg is required for MKV. On Windows, install FFmpeg, add its bin folder to PATH, restart Unity, or select ffmpeg.exe in OBS Advanced Settings.");
            CancelPreparation();
            RecordingId = record.recordingId; PreparedPath = null; VideoReviewed = false;
            string folder = Path.Combine(owner.Log.directory, "UploadReady");
            Directory.CreateDirectory(folder);
            string target = Path.Combine(folder, "gesture_" + Guid.NewGuid().ToString("N") + ".mp4");
            var identity = new PreparationIdentity(owner.Log.sessionId, owner.Protocol.BlockIndex + 1, owner.Protocol.TrialIndex + 1, record.recordingId);
            activePreparation = identity; preparationCancellation = new CancellationTokenSource();
            Preparing = true; Status = "Preparing Video"; Error = null; preparationStart = owner.Now;
            Event("preparation_started", "source=" + source + "; attempt=" + record.attemptNumber + "; operation=" + identity.operationId);
            StartCoroutine(PrepareRoutine(identity, source, target, ffmpeg, preparationCancellation.Token));
        }
        public static string PrepareFile(string source, string target, string ffmpeg, CancellationToken token)
        {
            string partial = target + ".partial.mp4";
            try {
                token.ThrowIfCancellationRequested();
                if (ffmpeg == null) ResearchStorage.CopyVerified(source, partial);
                else {
                    using (var process = new Process()) {
                        process.StartInfo = new ProcessStartInfo(ffmpeg) {
                            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
                            Arguments = "-hide_banner -loglevel error -nostdin -i " + QuoteWindowsArgument(source) +
                                " -map_metadata -1 -map_chapters -1 -c copy " + QuoteWindowsArgument(partial)
                        };
                        process.Start();
                        while (!process.WaitForExit(100)) {
                            if (!token.IsCancellationRequested) continue;
                            try { process.Kill(); } catch (InvalidOperationException) { }
                            token.ThrowIfCancellationRequested();
                        }
                        string error = process.StandardError.ReadToEnd();
                        if (process.ExitCode != 0) throw new IOException("FFmpeg remux failed: " + error);
                    }
                }
                token.ThrowIfCancellationRequested();
                if (!File.Exists(partial) || new FileInfo(partial).Length == 0) throw new IOException("Prepared video is missing or empty.");
                if (File.Exists(target)) throw new IOException("Prepared destination already exists.");
                File.Move(partial, target);
                token.ThrowIfCancellationRequested();
                return target;
            } catch {
                if (File.Exists(partial)) File.Delete(partial);
                // A completed upload copy is retained for the session audit even if canceled.
                throw;
            }
        }
        IEnumerator PrepareRoutine(PreparationIdentity identity, string source, string target, string ffmpeg, CancellationToken token)
        {
            Task<string> task = Task.Run(() => PrepareFile(source, target, ffmpeg, token));
            while (!task.IsCompleted) yield return null;
            if (!Current(identity)) yield break;
            Preparing = false; activePreparation = null; preparationCancellation = null;
            if (task.IsFaulted || task.IsCanceled) {
                Error = task.Exception?.GetBaseException().Message ?? "Video preparation canceled.";
                Status = "Failed / Unavailable"; Event("preparation_failed", Error + "; operation=" + identity.operationId); yield break;
            }
            PreparedPath = task.Result; Status = "Video Ready";
            Event("preparation_completed", "duration_seconds=" + (owner.Now - preparationStart).ToString("F3") + "; operation=" + identity.operationId);
        }
        public void ConfirmVideoReview()
        {
            if (!Eligible || Preparing || string.IsNullOrEmpty(PreparedPath) || !File.Exists(PreparedPath) || VideoReviewed)
                throw new InvalidOperationException("Open and review the prepared video first.");
            VideoReviewed = true;
            Event("video_review_confirmed", "suitable_for_approved_upload=true; reviewed_utc=" + DateTime.UtcNow.ToString("O"));
        }
        public void StartAnalysis()
        {
            if (!Eligible || !VideoReviewed || string.IsNullOrEmpty(PreparedPath) || AnalysisStarted) throw new InvalidOperationException("Prepare and review a video first.");
            AnalysisStarted = true; analysisStart = owner.Now; Status = "Awaiting Manual Analysis"; Event("analysis_started");
        }
        public void ConfirmResultAvailable()
        {
            if (!AnalysisStarted || ResultAvailable) throw new InvalidOperationException("Start manual analysis first.");
            ResultAvailable = true; Status = "Prediction Available";
            Event("result_available", "manual_wait_seconds=" + (owner.Now - analysisStart).ToString("F3"));
        }
        public void RecordPrediction(int id, string confidence, string model, string response, bool correction = false)
        {
            if (!CanRecord || !ResultAvailable || id < 0 || id > 22 || (PredictionRecorded && !correction) || (!PredictionRecorded && correction))
                throw new InvalidOperationException("Confirm the manual result and select a valid prediction.");
            bool afterDisplay = FeedbackShownThisTrial;
            PredictedId = id; Confidence = confidence; ModelLabel = model; PredictionRecorded = true; predictionAt = owner.Now;
            Status = id == 0 ? "LLM Uncertain" : "Prediction Recorded";
            Event(correction ? "prediction_corrected" : "prediction_recorded", "response=" + response + "; after_feedback=" + afterDisplay +
                "; total_manual_assistance_seconds=" + (owner.Now - analysisStart).ToString("F3") +
                "; preparation_seconds=" + (analysisStart - preparationStart).ToString("F3"));
        }
        public void Show()
        {
            if (!Eligible || Skipped || !PredictionRecorded || owner.Recording.BlocksTrial) throw new InvalidOperationException("Record a prediction after stopping OBS first.");
            feedback.text = PredictedId == 0 ? "AI could not confidently recognize your gesture." :
                "AI recognized your gesture as:\n" + ActionNames[PredictedId - 1];
            feedbackPanel.SetActive(true); feedbackAt = owner.Now; FeedbackShownThisTrial = true; Status = "Feedback Displayed";
            Event("feedback_shown", feedback.text + "; prediction_to_feedback_seconds=" + (owner.Now - predictionAt).ToString("F3"));
        }
        public void Hide()
        {
            if (!FeedbackVisible) return;
            feedbackPanel.SetActive(false); Event("feedback_hidden", "visible_seconds=" + (owner.Now - feedbackAt).ToString("F3"));
        }
        public void Apply()
        {
            if (!Eligible || !PredictionRecorded || PredictedId == 0 || owner.ResponseRecorded || owner.Recording.BlocksTrial) throw new InvalidOperationException("A valid unapplied prediction is required.");
            owner.ExecuteManualPredictedAction(PredictedId);
            Resolved = true; Status = "Completed";
            Event("predicted_action_executed", "prediction_to_action_seconds=" + (owner.Now - predictionAt).ToString("F3"));
        }
        public void NoResponse()
        {
            if (!Eligible || !PredictionRecorded || owner.ResponseRecorded) throw new InvalidOperationException("Record the prediction first.");
            owner.RecordManualLlmNoResponse(); Resolved = true; Status = "Completed"; Event("no_object_response");
        }
        public void Skip(string reason)
        {
            if (!Eligible || Resolved || string.IsNullOrWhiteSpace(reason)) throw new InvalidOperationException("Enter an unavailable or skip reason.");
            CancelPreparation(); Hide(); Skipped = Resolved = true; Status = "Skipped"; Event("assistance_skipped", reason);
        }
        public void TrialCompleted() { if (Eligible) Event("trial_completed"); }
    }
}
