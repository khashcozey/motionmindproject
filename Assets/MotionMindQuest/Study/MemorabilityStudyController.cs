using System;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;
using UnityEngine.XR;

namespace MotionMind.Study
{
    public class MemorabilityStudyController : MonoBehaviour
    {
        public Text phaseLabel, promptLabel;
        public Animator cube, sphere;
        public RawImage tutorialSurface;
        public bool requiresHeadset = true;
        public MemorabilityProtocol Protocol { get; private set; }
        public MemorabilitySessionLog Log { get; private set; }
        public string Error { get; private set; }
        public bool ResponseRecorded { get; private set; }
        public bool TutorialPlaying => video != null && (video.isPlaying || preparingVideo);
        // Used by automated Play-mode checks to isolate their pilot records.
        public string SessionOutputRoot { get; set; }
        public double Now => Time.realtimeSinceStartupAsDouble;
        public bool HeadTracked {
            get {
                if (!requiresHeadset) return true;
                var head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
                return head.isValid && head.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && tracked;
            }
        }

        GestureMaterials materials;
        VideoPlayer video;
        RenderTexture videoTexture;
        bool preparingVideo, fatalLoggingError, ending, drawingAlarmPlayed;

        void Awake()
        {
            StudyControlInput.Reset();
            video = gameObject.AddComponent<VideoPlayer>();
            video.playOnAwake = false;
            video.isLooping = false;
            video.renderMode = VideoRenderMode.RenderTexture;
            video.audioOutputMode = VideoAudioOutputMode.Direct;
            videoTexture = new RenderTexture(1280, 720, 0);
            video.targetTexture = videoTexture;
            tutorialSurface.texture = videoTexture;
            tutorialSurface.gameObject.SetActive(false);
            video.prepareCompleted += OnVideoPrepared;
            video.loopPointReached += OnVideoEnded;
            video.errorReceived += OnVideoError;
            phaseLabel.text = "Waiting for the researcher";
            promptLabel.text = "Please wait for session setup.";
        }

        void Update()
        {
            if (Protocol == null || fatalLoggingError) return;
            if (Protocol.HasTrial && !Protocol.Paused && !HeadTracked) {
                Act(() => {
                    Protocol.SetPaused(true);
                    video.Pause();
                    Log.Append("tracking_lost_session_paused", Protocol, Now);
                    RefreshLabels();
                });
            }
            if (Protocol.Phase == StudyPhase.Drawing && !drawingAlarmPlayed && Protocol.DrawingRemaining(Now) <= 0) {
                drawingAlarmPlayed = true;
                Act(() => {
                    Log.Append("drawing_interval_elapsed", Protocol, Now);
#if UNITY_EDITOR
                    if (!Application.isBatchMode) UnityEditor.EditorApplication.Beep();
#endif
                });
            }
            if (StudyControlInput.Pressed(KeyCode.RightArrow)) RecordResponse(true);
            if (StudyControlInput.Pressed(KeyCode.UpArrow)) Next();
        }

        public void Begin(StudyConfiguration configuration)
        {
            Act(() => {
                if (Protocol != null) throw new InvalidOperationException("A session already exists in this Play run. Stop and restart Play for a new participant.");
                if (!HeadTracked) throw new InvalidOperationException("The participant must wear the headset with Quest Link tracking active before the session begins.");
                if (!configuration.pilot && (!requiresHeadset || string.IsNullOrWhiteSpace(configuration.recordingReference)))
                    throw new InvalidOperationException("Measured sessions require the headset and an external video-recording reference.");
                materials = string.IsNullOrWhiteSpace(configuration.materialsManifest) ? null : GestureMaterials.Load(configuration.materialsManifest);
                if (!configuration.pilot) {
                    if (materials == null) throw new InvalidOperationException("Original ED/XD tutorial materials are missing. Use a pilot session until they are supplied.");
                    materials.ValidateMeasuredSession();
                }
                var protocol = new MemorabilityProtocol(configuration);
                var log = new MemorabilitySessionLog(protocol, materials, Now, SessionOutputRoot);
                Protocol = protocol;
                Log = log;
                EnterState();
            });
        }

        public void PlayTutorial()
        {
            Act(() => {
                RequireSession();
                if (Protocol.Paused || Protocol.Phase != StudyPhase.Training || Protocol.Source == GestureSource.UD)
                    throw new InvalidOperationException("Tutorials are available during ED/XD training only.");
                if (TutorialPlaying || Protocol.TutorialShown) throw new InvalidOperationException("This tutorial has already started or finished.");
                var item = materials?.Find(Protocol.Source, Protocol.ReferentId);
                if (item == null || string.IsNullOrWhiteSpace(item.video) || !File.Exists(materials.VideoPath(item)))
                    throw new InvalidOperationException("No tutorial video is available for this gesture. Pilot sessions can explicitly mark a placeholder.");
                Log.Append("tutorial_requested", Protocol, Now, item.video);
                video.url = new Uri(materials.VideoPath(item)).AbsoluteUri;
                preparingVideo = true;
                video.Prepare();
            });
        }

        public void ConfirmPilotTutorial()
        {
            Act(() => {
                RequireSession();
                if (!Protocol.configuration.pilot) throw new InvalidOperationException("Placeholder tutorials are forbidden in measured sessions.");
                if (TutorialPlaying) throw new InvalidOperationException("Wait for the tutorial to finish.");
                Protocol.ConfirmTutorial();
                Log.Append("pilot_tutorial_placeholder", Protocol, Now, "NOT original ED/XD gesture training");
                RefreshLabels();
            });
        }

        public void RecordResponse(bool performed)
        {
            Act(() => {
                RequireSession();
                if (!HeadTracked) throw new InvalidOperationException("Wear the headset and wait for head tracking before recording a response.");
                if (!Protocol.CanRecordResponse || ResponseRecorded) throw new InvalidOperationException("This trial is not ready for a response, or its response was already recorded.");
                if (!performed && Protocol.Phase != StudyPhase.Recall)
                    throw new InvalidOperationException("Training and reinforcement require a performed gesture. No-attempt responses belong to recall.");
                Log.Append(performed ? "response_performed" : "response_not_attempted", Protocol, Now);
                if (performed) {
                    if (Protocol.ReferentId == 15 || Protocol.ReferentId == 20) cube.GetComponent<Renderer>().enabled = true;
                    if (Protocol.ReferentId == 20) sphere.GetComponent<Renderer>().enabled = true;
                    cube.ResetTrigger("BackToIdle");
                    cube.SetTrigger(StudyReferents.CubeTriggers[Protocol.ReferentId - 1]);
                    if (Protocol.ReferentId >= 18) {
                        sphere.ResetTrigger("BackSphereIdle");
                        sphere.SetTrigger(StudyReferents.SphereTriggers[Protocol.ReferentId - 18]);
                    }
                    Log.Append("animation_command", Protocol, Now);
                }
                ResponseRecorded = true;
            });
        }

        public void Next()
        {
            Act(() => {
                RequireSession();
                Log.Append("advance_requested", Protocol, Now);
                if (Protocol.HasTrial) {
                    if (!ResponseRecorded) throw new InvalidOperationException("Record the performed gesture or no-attempt response before advancing.");
                    Protocol.CompleteResponse(Now);
                }
                else {
                    if ((Protocol.Phase == StudyPhase.RecallInstructions || Protocol.Phase == StudyPhase.BetweenBlocks) && !HeadTracked)
                        throw new InvalidOperationException("Wait for head tracking before beginning another trial block.");
                    Protocol.AdvanceBoundary(Now);
                }
                EnterState();
            });
        }

        public void TogglePause()
        {
            Act(() => {
                RequireSession();
                if (Protocol.Paused && !HeadTracked) throw new InvalidOperationException("Restore headset tracking before resuming a trial.");
                Protocol.SetPaused(!Protocol.Paused);
                if (Protocol.Paused) video.Pause();
                else if (tutorialSurface.gameObject.activeSelf && !Protocol.TutorialShown && !preparingVideo) video.Play();
                Log.Append(Protocol.Paused ? "paused" : "resumed", Protocol, Now);
                RefreshLabels();
            });
        }

        public void AddNote(string note) { Act(() => { RequireSession(); Log.Append("researcher_note", Protocol, Now, note); }); }

        public void Abort()
        {
            Act(() => {
                RequireSession();
                Protocol.Abort();
                video.Stop();
                preparingVideo = false;
                Log.Append("session_aborted", Protocol, Now);
                RefreshLabels();
            });
        }

        void EnterState()
        {
            ResponseRecorded = false;
            preparingVideo = false;
            drawingAlarmPlayed = false;
            video.Stop();
            tutorialSurface.gameObject.SetActive(false);
            // Clear every old action before restoring the original stimulus state.
            foreach (var trigger in StudyReferents.CubeTriggers) cube.ResetTrigger(trigger);
            foreach (var trigger in StudyReferents.SphereTriggers) sphere.ResetTrigger(trigger);
            cube.SetTrigger("BackToIdle");
            sphere.SetTrigger("BackSphereIdle");
            cube.GetComponent<Renderer>().enabled = !(Protocol.HasTrial && (Protocol.ReferentId == 15 || Protocol.ReferentId == 20));
            sphere.GetComponent<Renderer>().enabled = !(Protocol.HasTrial && Protocol.ReferentId == 20);
            Log.Append(Protocol.Phase == StudyPhase.Completed ? "session_completed" : "state_entered", Protocol, Now);
            RefreshLabels();
        }

        void RefreshLabels()
        {
            string prefix = Protocol.configuration.pilot ? "PILOT — " : "";
            if (Protocol.Paused) { phaseLabel.text = prefix + "Paused"; promptLabel.text = "Please wait for the researcher."; return; }
            switch (Protocol.Phase) {
                case StudyPhase.Training:
                    phaseLabel.text = prefix + (Protocol.Source == GestureSource.UD ? "Create your gesture" : "Learn the gesture shown in the tutorial"); break;
                case StudyPhase.Reinforcement: phaseLabel.text = prefix + "Repeat the same gesture"; break;
                case StudyPhase.Recall: phaseLabel.text = prefix + "Recall the gesture you learned"; break;
                case StudyPhase.Drawing:
                    phaseLabel.text = prefix + "Drawing break";
                    promptLabel.text = "Remove the headset and draw your favourite animal for five minutes. The researcher will tell you when to return."; return;
                case StudyPhase.RecallInstructions:
                    phaseLabel.text = prefix + "Recall instructions";
                    promptLabel.text = "For each command, perform the same gesture you learned earlier. Read these instructions aloud and ask any questions before continuing."; return;
                case StudyPhase.BetweenBlocks:
                    phaseLabel.text = prefix + "Block finished"; promptLabel.text = "Please wait for the next gesture set."; return;
                case StudyPhase.Completed:
                    phaseLabel.text = prefix + "Session complete"; promptLabel.text = "Thank you for participating."; return;
                default: phaseLabel.text = prefix + "Session stopped"; promptLabel.text = "Please wait for the researcher."; return;
            }
            promptLabel.text = StudyReferents.Prompts[Protocol.ReferentId - 1];
        }

        void OnVideoPrepared(VideoPlayer player)
        {
            if (!preparingVideo || Protocol == null || Protocol.Phase != StudyPhase.Training) return;
            preparingVideo = false;
            tutorialSurface.gameObject.SetActive(true);
            if (!Protocol.Paused) player.Play();
        }
        void OnVideoEnded(VideoPlayer player)
        {
            if (Protocol == null || Protocol.Phase != StudyPhase.Training || Protocol.TutorialShown) return;
            Act(() => {
                Protocol.ConfirmTutorial();
                Log.Append("tutorial_completed", Protocol, Now);
                tutorialSurface.gameObject.SetActive(false);
            });
        }
        void OnVideoError(VideoPlayer player, string message)
        {
            preparingVideo = false;
            player.Stop();
            tutorialSurface.gameObject.SetActive(false);
            if (Log != null) Act(() => Log.Append("tutorial_error", Protocol, Now, message));
            Error = "Tutorial playback failed: " + message;
        }

        void RequireSession() { if (Protocol == null) throw new InvalidOperationException("Start a session first."); }
        void Act(Action action)
        {
            if (fatalLoggingError) return;
            try { Error = null; action(); }
            catch (Exception error) {
                Error = error.Message;
                if (error is IOException || error is UnauthorizedAccessException) {
                    fatalLoggingError = true;
                    Error = "DATA LOGGING STOPPED: " + Error + ". End this run and recover storage before starting another session.";
                    video?.Pause();
                    phaseLabel.text = "Session stopped";
                    promptLabel.text = "Please wait for the researcher.";
                }
                Debug.LogError("Memorability study: " + Error);
            }
        }

        void OnDestroy()
        {
            if (!ending && Log != null && Protocol.Phase != StudyPhase.Completed && Protocol.Phase != StudyPhase.Aborted) {
                ending = true;
                try { Log.Append("session_interrupted", Protocol, Now, "Play stopped or scene unloaded; do not treat as complete"); }
                catch (Exception error) { Debug.LogError("Could not record session interruption: " + error.Message); }
            }
            if (videoTexture != null) { videoTexture.Release(); Destroy(videoTexture); }
        }
    }
}
