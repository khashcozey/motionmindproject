using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using MotionMind.Study;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MotionMind.Editor
{
    public static class MemorabilityStudyChecks
    {
        static int assertions;
        public static void Run()
        {
            assertions = 0;
            CheckProtocol();
            CheckSkipToRecall();
            CheckRecordsAndMaterials();
            CheckBundledTutorials();
            CheckRecordingStorage();
            CheckManualVideoPreparation();
            CheckScene();
            CheckMotionClips();
            CheckAssistanceGuards();
            Debug.Log("MOTIONMIND_MEMORABILITY_CHECKS_OK: " + assertions + " assertions across three- and six-block schedules.");
        }

        static void CheckSkipToRecall()
        {
            foreach (bool skipFromReinforcement in new[] { false, true }) {
                var protocol = new MemorabilityProtocol(new StudyConfiguration { participantId = "Skip-check" });
                for (int blockIndex = 0; blockIndex < protocol.blocks.Length; blockIndex++) {
                    if (protocol.IsTutorialTraining) {
                        protocol.ConfirmTutorial();
                        protocol.AdvanceBoundary(0);
                    } else protocol.CompleteResponse(0);
                    if (!skipFromReinforcement) protocol.CompleteResponse(0);

                    var expectedPhase = skipFromReinforcement ? StudyPhase.Reinforcement : StudyPhase.Training;
                    Check(protocol.Phase == expectedPhase && protocol.CanSkipToRecall, "The skip must be available in training and reinforcement in every block.");
                    protocol.SetPaused(true);
                    Reject(protocol.SkipToRecall, "Pausing must prevent a skip.");
                    protocol.SetPaused(false);
                    int responsesBeforeSkip = protocol.Responses;
                    protocol.SkipToRecall();
                    Check(protocol.Phase == StudyPhase.Recall && protocol.BlockIndex == blockIndex && protocol.TrialIndex == 0 &&
                        protocol.ReferentId == protocol.blocks[blockIndex].recallOrder[0] && !protocol.TutorialShown &&
                        protocol.Responses == responsesBeforeSkip, "A skip must open the current block's first recall cue and preserve completed responses.");
                    Reject(protocol.SkipToRecall, "The skip must be unavailable during recall.");

                    foreach (int referent in protocol.blocks[blockIndex].recallOrder) {
                        Check(protocol.ReferentId == referent, "Recall after a skip must follow the saved order.");
                        protocol.CompleteResponse(0);
                    }
                    if (protocol.Phase == StudyPhase.BetweenBlocks) protocol.AdvanceBoundary(0);
                }
                Check(protocol.Phase == StudyPhase.Completed, "A session must finish after the last block's recall even after skips.");
            }
        }

        static void CheckBundledTutorials()
        {
            var materials = GestureMaterials.Load(GestureMaterials.BundledManifestPath);
            materials.ValidateMeasuredSession();
            // The supplied filename numbers use a different order from the Unity referent IDs.
            string[] actionsByReferent = {
                "move_right", "move_left", "move_up", "move_down", "move_towards", "move_away",
                "roll_clockwise", "roll_counterclockwise", "yaw_left", "yaw_right", "pitch_up", "pitch_down",
                "enlarge", "shrink", "create", "destroy", "select", "select_both", "destroy_both",
                "create_both", "enlarge_both", "shrink_both"
            };
            Check(materials.tutorials.Length == 2 * StudyReferents.Prompts.Length, "Each ED and XD cue needs one bundled video.");
            foreach (var source in new[] { GestureSource.ED, GestureSource.XD }) {
                for (int id = 1; id <= StudyReferents.Prompts.Length; id++) {
                    var tutorial = materials.Find(source, id);
                    string path = materials.VideoPath(tutorial);
                    string filename = Path.GetFileNameWithoutExtension(path);
                    string action = filename.Substring(filename.IndexOf('_') + 1);
                    // Researcher review found that these two ED files contain the opposite vertical gestures.
                    string expectedAction = source == GestureSource.ED && id == 3 ? "move_down" :
                        source == GestureSource.ED && id == 4 ? "move_up" : actionsByReferent[id - 1];
                    Check(action == expectedAction + source && new FileInfo(path).Length > 0,
                        "Check the bundled video for " + source + " " + StudyReferents.DisplayPrompt(id));
                }
            }
        }

        static void CheckRecordingStorage()
        {
            Check(ObsV5Client.Authentication("supersecretpassword",
                "lM1GncleQOaCu9lT1yeUZhFYnqhsLLP1G5lAGo3ixaI=",
                "+IxH4CnCiqpX1rM9scsNynZzbOe4KhDeYcTNS3PDaeY=") ==
                "1Ct943GAT+6YQUUX47Ia/ncufilbe6+oD6lY+5kaCu4=", "OBS v5 authentication must match the independently calculated challenge response.");
            string root = Path.Combine(Path.GetTempPath(), "MotionMindRecordingChecks", Guid.NewGuid().ToString("N"));
            ResearchStorage.PrepareRoot(root);
            string session = Path.Combine(root, "P001", "Baseline", "Session_test");
            var record = new GestureRecordingRecord { participantId = "P001", source = "UD", phase = "Training",
                trial = 1, referentId = 18, attemptNumber = 1 };
            string original = Path.Combine(root, "obs-original.mkv");
            File.WriteAllBytes(original, new byte[] { 1, 2, 3, 4 });
            string destination = ResearchStorage.Destination(session, record, original);
            Check(destination.EndsWith("P001_UD_Training_T001_R18_A001.mkv"), "Recording filename must use locked trial and attempt IDs.");
            ResearchStorage.CopyVerified(original, destination);
            Check(File.Exists(original) && File.ReadAllBytes(destination).SequenceEqual(File.ReadAllBytes(original)),
                "Verified copy must preserve the OBS original and the exact bytes.");
            Reject(() => ResearchStorage.CopyVerified(original, destination), "An existing recording must never be overwritten.");
            record.attemptNumber++;
            Check(ResearchStorage.Destination(session, record, original) != destination, "Repeated recordings need unique attempt names.");
            Reject(() => ResearchStorage.CopyVerified(Path.Combine(root, "missing.mkv"),
                ResearchStorage.Destination(session, record, original)), "Missing OBS output must not be marked saved.");

            string participant = Path.Combine(root, "P001");
            var llmBlock = new BlockSchedule { source = GestureSource.UD, forLlm = true,
                learningOrder = Enumerable.Range(1, 22).Where(id => id != 18).Prepend(18).ToArray() };
            ResearchStorage.PrepareGestureDirectories(participant, new[] { llmBlock });
            Check(Directory.GetDirectories(Path.Combine(participant, "UD-LLM")).Length == 22 &&
                Directory.Exists(Path.Combine(participant, "UD-LLM", "01 - " + StudyReferents.DisplayPrompt(18))) &&
                Directory.Exists(Path.Combine(participant, "UD-LLM", "02 - " + StudyReferents.DisplayPrompt(1))),
                "Gesture folders must be numbered by the block learning order.");
            record.attemptId = Guid.NewGuid().ToString("N");
            string llmClip = ResearchStorage.Destination(session, record, original, participant, llmBlock);
            string gestureFolder = Path.Combine(participant, "UD-LLM", "01 - " + StudyReferents.DisplayPrompt(18));
            Check(Path.GetDirectoryName(llmClip) == gestureFolder, "LLM video must be filed under its participant, block and gesture name.");
            Check(Path.GetFullPath(Path.Combine(session, Path.GetRelativePath(session, llmClip))) == llmClip,
                "The session-relative recording path must resolve to the participant video.");
            ResearchStorage.CopyVerified(original, llmClip);
            record.phase = "Recall";
            Check(Path.GetDirectoryName(ResearchStorage.Destination(session, record, original, participant, llmBlock)) == gestureFolder,
                "Training and recall of the same gesture must share its folder.");
            record.phase = "Training";
            record.attemptId = Guid.NewGuid().ToString("N");
            Check(ResearchStorage.Destination(session, record, original, participant, llmBlock) != llmClip,
                "A later session can reuse participant, block and trial identifiers without overwriting recordings.");
            var changedOrder = new BlockSchedule { source = GestureSource.UD, forLlm = true,
                learningOrder = Enumerable.Range(1, 22).ToArray() };
            Reject(() => ResearchStorage.PrepareGestureDirectories(participant, new[] { changedOrder }),
                "A repeated participant ID with a different gesture order must not mix folders.");
        }

        static void CheckManualVideoPreparation()
        {
            string root = Path.Combine(Path.GetTempPath(), "MotionMind manual video " + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try {
                string source = Path.Combine(root, "original recording.mp4");
                string target = Path.Combine(root, "gesture_test.mp4");
                File.WriteAllBytes(source, new byte[] { 1, 2, 3, 4, 5 });
                string prepared = ManualLlmAssistance.PrepareFile(source, target, null, CancellationToken.None);
                Check(File.Exists(source) && File.Exists(prepared) && File.ReadAllBytes(source).SequenceEqual(File.ReadAllBytes(prepared)),
                    "MP4 preparation must preserve the original and verify the upload copy.");
                Reject(() => ManualLlmAssistance.PrepareFile(source, target, null, CancellationToken.None),
                    "Repeated preparation must not overwrite an existing prepared file.");
                var canceled = new CancellationTokenSource(); canceled.Cancel();
                string canceledTarget = Path.Combine(root, "gesture_canceled.mp4");
                Reject(() => ManualLlmAssistance.PrepareFile(source, canceledTarget, null, canceled.Token),
                    "Canceled preparation must not succeed.");
                Check(!File.Exists(canceledTarget), "Canceled preparation must not leave an upload-ready file.");
                var first = new ManualLlmAssistance.PreparationIdentity("session-1", 2, 8, "recording-1");
                var second = new ManualLlmAssistance.PreparationIdentity("session-1", 2, 8, "recording-1");
                Check(first.Matches("session-1", 2, 8, "recording-1", first.operationId), "The original preparation identity must match.");
                Check(!first.Matches("session-1", 2, 9, "recording-1", first.operationId) &&
                    !first.Matches("session-1", 2, 8, "recording-2", first.operationId) &&
                    !first.Matches("session-2", 2, 8, "recording-1", first.operationId) &&
                    !first.Matches("session-1", 2, 8, "recording-1", second.operationId),
                    "A later trial, recording, session, or retry must not accept a stale completion.");
                string ffmpeg = Path.Combine(root, "ffmpeg.exe"); File.WriteAllBytes(ffmpeg, new byte[] { 1 });
                Check(ManualLlmAssistance.ResolveFfmpeg(ffmpeg, "") == ffmpeg &&
                    ManualLlmAssistance.ResolveFfmpeg("", root) == ffmpeg,
                    "FFmpeg must resolve from an explicit location or PATH, including spaces.");
                Check(ManualLlmAssistance.QuoteWindowsArgument(@"C:\Research Videos\clip.mkv") ==
                    "\"C:\\Research Videos\\clip.mkv\"", "Windows path arguments must preserve spaces.");
            } finally { Directory.Delete(root, true); }
        }

        static void CheckMotionClips()
        {
            for (int id = 1; id <= StudyReferents.Prompts.Length; id++) {
                int expectedXd = id == 9 ? 10 : id == 10 ? 9 : id == 11 ? 12 : id == 12 ? 11 : id;
                Check(StudyReferents.CubeAnimationReferent(GestureSource.XD, id) == expectedXd &&
                    StudyReferents.CubeAnimationReferent(GestureSource.ED, id) == id &&
                    StudyReferents.CubeAnimationReferent(GestureSource.UD, id) == id,
                    "XD rotation correction must preserve every other object-response mapping.");
            }
            var sample = new GameObject("Animation check");
            try {
                var movements = new[] { new Vector3(3, 0, 0), new Vector3(-4.4f, 0, 0),
                    new Vector3(0, 1.1f, 0), new Vector3(0, -1.1f, 0), new Vector3(0, 0, -1.2f), new Vector3(0, 0, 1.2f) };
                var angles = new[] { new Vector3(0, 0, -45), new Vector3(0, 0, 75),
                    new Vector3(0, 75, 0), new Vector3(0, -45, 0), new Vector3(95, 0, 0), new Vector3(-35, 0, 0) };
                for (int i = 0; i < 6; i++) {
                    sample.transform.localScale = Vector3.one * 0.6f;
                    sample.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                    var movement = LoadClip(StudyReferents.CubeClipNames[i]);
                    if (i == 2 || i == 3) Check(Mathf.Abs(movement.length - 0.85f) < 0.001f, "Vertical movement takes 0.85 seconds.");
                    movement.SampleAnimation(sample, movement.length);
                    Check(Vector3.Distance(sample.transform.localPosition, movements[i]) < 0.001f &&
                        sample.transform.localScale == Vector3.one * 0.6f && sample.transform.localRotation == Quaternion.identity,
                        "Movement must reach the intended endpoint without scaling or rotating.");
                    sample.transform.localPosition = Vector3.zero;
                    var rotation = LoadClip(StudyReferents.CubeClipNames[i + 6]);
                    if (i == 4) Check(Mathf.Abs(rotation.length - 0.9f) < 0.001f, "Rotate up takes 0.9 seconds.");
                    rotation.SampleAnimation(sample, rotation.length);
                    Check(Quaternion.Angle(sample.transform.localRotation, Quaternion.Euler(angles[i])) < 0.1f &&
                        sample.transform.localPosition == Vector3.zero && sample.transform.localScale == Vector3.one * 0.6f,
                        "Rotation must use the intended axis and angle without translating or scaling.");
                }

                var cubeShrink = LoadClip("cubeShrink");
                var sphereShrink = LoadClip("sphereShrink");
                var create = LoadClip("cubeCreate");
                float previous = 1;
                for (int i = 0; i <= 20; i++) {
                    cubeShrink.SampleAnimation(sample, cubeShrink.length * i / 20);
                    float ratio = sample.transform.localScale.x / 0.6f;
                    sphereShrink.SampleAnimation(sample, cubeShrink.length * i / 20);
                    Check(ratio <= previous + 0.001f && Mathf.Abs(ratio - sample.transform.localScale.x / 0.7f) < 0.001f,
                        "Both shrink clips must decrease at the same rate from their original scales.");
                    previous = ratio;
                }
                Check(Mathf.Abs(previous - 0.5f) < 0.001f, "Shrink clips must end at half scale.");
                var soloShrink = LoadClip(StudyReferents.CubeClipNames[13]);
                soloShrink.SampleAnimation(sample, 0);
                Check(Mathf.Abs(sample.transform.localScale.x - 0.9f) < 0.001f, "Solo shrink starts at the larger cue scale.");
                previous = 0.9f;
                for (int i = 1; i <= 20; i++) {
                    soloShrink.SampleAnimation(sample, soloShrink.length * i / 20);
                    Check(sample.transform.localScale.x <= previous, "Solo shrink must decrease continuously.");
                    previous = sample.transform.localScale.x;
                }
                Check(Mathf.Abs(previous - 0.3f) < 0.001f, "Solo shrink preserves its final scale.");
                create.SampleAnimation(sample, 0);
                Check(sample.transform.localScale == Vector3.zero, "Creation starts hidden at zero scale.");
                create.SampleAnimation(sample, create.length);
                Check(Vector3.Distance(sample.transform.localScale, Vector3.one * 0.6f) < 0.001f,
                    "Creation ends at the original cube size.");
            }
            finally { UnityEngine.Object.DestroyImmediate(sample); }
        }

        static AnimationClip LoadClip(string name) => AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animation/" + name + ".anim");

        static void CheckAssistanceGuards()
        {
            Reject(() => new MemorabilityProtocol(new StudyConfiguration {
                participantId = "P", condition = "assisted", runOrdinal = 2, includeLlmBlocks = false
            }),
                "Assisted runs require approved external processing.");
            var config = new StudyConfiguration { participantId = "P", condition = "assisted", approvedExternalProcessing = true,
                pairId = "pair", runId = "run", runOrdinal = 2, assignedConditionOrder = "baseline-first", includeLlmBlocks = false };
            var protocol = new MemorabilityProtocol(config);
            Check(!GestureInference.Eligible(new StudyConfiguration { condition = "baseline" }, StudyPhase.Recall,
                false, false, true, true, false, false), "Baseline cannot request AI.");
            Check(!GestureInference.Eligible(config, StudyPhase.Training, false, false, true, true, false, false),
                "Assistance is restricted to recall.");
            Check(!GestureInference.Eligible(config, StudyPhase.Recall, false, false, false, true, false, false),
                "Unaided observation is required first.");
            Check(GestureInference.Eligible(config, StudyPhase.Recall, false, false, true, true, false, false),
                "Eligible assisted recall can request AI.");
            Check(protocol.Phase == StudyPhase.Training && protocol.configuration.condition == "assisted", "Assisted run starts in training.");
            Reject(() => GestureInference.Prepare(null), "Analysis requires a frozen attempt.");
            var fullClip = new GestureAttempt {
                attemptId = "test",
                frames = Enumerable.Range(0, 64).Select(index =>
                    new CapturedFrame { monotonicMs = 1000 + 125 * index, jpeg = new byte[] { 1 } }).ToArray()
            };
            var fullRequest = GestureInference.Prepare(fullClip, GestureInference.MaxFrames);
            Check(fullRequest.frames.Length == 64, "Full-buffer submission includes all 64 frames.");
            Check(fullRequest.frames[0].t_ms == 0 && fullRequest.frames[63].t_ms == 7875,
                "Full-buffer submission preserves relative timestamps.");
            Check(GestureInference.Prepare(fullClip).frames.Length == 20, "The default request still samples 20 frames.");
            Check(!GestureInference.Valid(new InferenceEnvelope { requested_model = "chat-latest",
                result = new InferenceResult { status = "predicted", intent_id = 23 } }), "Out-of-catalog prediction rejected.");
            Check(GestureInference.Valid(new InferenceEnvelope { requested_model = "chat-latest",
                result = new InferenceResult { status = "insufficient_evidence", intent_id = 0 } }), "Abstention accepted.");
        }

        static void CheckProtocol()
        {
            GestureSource[][] expected = {
                new[] { GestureSource.ED, GestureSource.UD, GestureSource.XD },
                new[] { GestureSource.XD, GestureSource.ED, GestureSource.UD },
                new[] { GestureSource.UD, GestureSource.XD, GestureSource.ED }
            };
            foreach (bool includeLlm in new[] { false, true })
            for (int group = 1; group <= (includeLlm ? 6 : 3); group++) {
                var protocol = new MemorabilityProtocol(new StudyConfiguration {
                    participantId = "P" + group, group = group, pilot = false, includeLlmBlocks = includeLlm
                });
                var sourceOrder = expected[(group - 1) % expected.Length];
                var regularBlocks = sourceOrder.Select(source => source.ToString());
                var llmBlocks = sourceOrder.Select(source => source + "-LLM");
                var expectedBlocks = !includeLlm ? regularBlocks : group <= 3 ?
                    regularBlocks.Concat(llmBlocks) : llmBlocks.Concat(regularBlocks);
                Check(protocol.blocks.Select(block => block.Label).SequenceEqual(expectedBlocks),
                    "Groups 1–3 must start with regular blocks and groups 4–6 with matching LLM blocks.");
                double now = 0;
                int trials = 0;
                int tutorials = 0;
                foreach (var block in protocol.blocks) {
                    Check(protocol.BlockLabel == block.Label && protocol.RecordingCondition == (block.forLlm ? "llm" : "baseline"),
                        "The active block must identify recordings for manual LLM review.");
                    Check(block.learningOrder.OrderBy(id => id).SequenceEqual(Enumerable.Range(1, 22)), "Every learning order must contain all 22 unique referents.");
                    Check(block.recallOrder.OrderBy(id => id).SequenceEqual(Enumerable.Range(1, 22)), "Every recall order must contain all 22 unique referents.");
                    for (int index = 0; index < 22; index++) {
                        Check(protocol.Phase == StudyPhase.Training && protocol.ReferentId == block.learningOrder[index], "Training must use the scheduled referent.");
                        if (block.source != GestureSource.UD) {
                            Check(protocol.IsTutorialTraining && !protocol.CanRecordResponse, "ED/XD training is a video viewing.");
                            Reject(() => protocol.AdvanceBoundary(now), "Reinforcement must wait for the full tutorial.");
                            protocol.ConfirmTutorial();
                            Reject(() => protocol.CompleteResponse(now), "Watching a tutorial must not count as a gesture.");
                            protocol.SetPaused(true);
                            Reject(() => protocol.AdvanceBoundary(now), "Pause must block advancement after playback.");
                            protocol.SetPaused(false);
                            protocol.AdvanceBoundary(now += 1); tutorials++;
                        } else {
                            Reject(protocol.ConfirmTutorial, "UD training must use the participant's own gesture.");
                            protocol.CompleteResponse(now += 1); trials++;
                        }
                        Check(protocol.CanRecordResponse && protocol.Phase == StudyPhase.Reinforcement && protocol.ReferentId == block.learningOrder[index], "Reinforcement must accept a gesture for the same referent.");
                        protocol.CompleteResponse(now += 1); trials++;
                    }
                    Check(protocol.Phase == StudyPhase.Drawing && !protocol.HasTrial, "All training/reinforcement pairs must precede drawing.");
                    Reject(() => protocol.CompleteResponse(now), "Drawing must not accept gesture responses.");
                    Reject(() => protocol.AdvanceBoundary(now + 299), "Drawing must not end before five minutes.");
                    protocol.SetPaused(true);
                    Reject(() => protocol.AdvanceBoundary(now + 300), "A paused session must not advance.");
                    protocol.SetPaused(false);
                    now += 300;
                    Check(protocol.DrawingRemaining(now) == 0, "Drawing time must reflect real elapsed time across pauses.");
                    protocol.AdvanceBoundary(now);
                    Check(protocol.Phase == StudyPhase.RecallInstructions, "Recall instructions must appear before recall trials.");
                    protocol.AdvanceBoundary(now);
                    for (int index = 0; index < 22; index++) {
                        Check(protocol.Phase == StudyPhase.Recall && protocol.ReferentId == block.recallOrder[index], "Recall must use its saved order without training tutorials.");
                        Reject(protocol.ConfirmTutorial, "Recall must not expose gesture tutorials.");
                        protocol.CompleteResponse(now += 1); trials++;
                    }
                    if (protocol.Phase == StudyPhase.BetweenBlocks) protocol.AdvanceBoundary(now);
                }
                int expectedResponses = includeLlm ? 308 : 154;
                Check(tutorials == (includeLlm ? 88 : 44) && trials == expectedResponses && protocol.Responses == expectedResponses &&
                    protocol.TotalResponses == expectedResponses && protocol.Phase == StudyPhase.Completed,
                    "The session must finish only after all scheduled blocks.");
                Reject(() => protocol.CompleteResponse(now), "Completed sessions must reject more responses.");
                Reject(() => protocol.AdvanceBoundary(now), "Completed sessions must reject block advances.");
            }

            Reject(() => new MemorabilityProtocol(new StudyConfiguration()), "Participant labels must not be empty.");
            Reject(() => new MemorabilityProtocol(new StudyConfiguration { participantId = "P", group = 7 }), "Invalid groups must be rejected.");
            Reject(() => new MemorabilityProtocol(new StudyConfiguration { participantId = "P", group = 4, includeLlmBlocks = false }),
                "The legacy three-block study must reject LLM-first groups.");
            Reject(() => new MemorabilityProtocol(new StudyConfiguration { participantId = "P", pilot = false, drawingSeconds = 1 }), "Measured sessions must not shorten retention.");
            var mutable = new StudyConfiguration { participantId = "P", pilot = false };
            var fixedConfig = new MemorabilityProtocol(mutable);
            mutable.drawingSeconds = 0;
            Check(fixedConfig.configuration.drawingSeconds == 300, "Session configuration must be snapshotted, not changed by setup UI edits.");
            var repeat = new MemorabilityProtocol(new StudyConfiguration { participantId = "P", seed = 42 });
            var repeatAgain = new MemorabilityProtocol(new StudyConfiguration { participantId = "P", seed = 42 });
            Check(repeat.blocks.Zip(repeatAgain.blocks, (a, b) => a.learningOrder.SequenceEqual(b.learningOrder) && a.recallOrder.SequenceEqual(b.recallOrder)).All(equal => equal), "A saved seed must reproduce both schedules.");
            repeat.SetPaused(true);
            Reject(repeat.ConfirmTutorial, "Pause must block tutorial confirmation.");
            repeat.Abort();
            Reject(() => repeat.AdvanceBoundary(0), "Aborted sessions must reject advances.");
        }

        static void CheckRecordsAndMaterials()
        {
            string root = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Library", "MemorabilityChecks", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var previous = CultureInfo.CurrentCulture;
            try {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-CA");
                var protocol = new MemorabilityProtocol(new StudyConfiguration {
                    participantId = "P,\"07/é", recordingReference = "recording,07.mp4", includeLlmBlocks = false
                });
                var log = new MemorabilitySessionLog(protocol, null, 10, root);
                string firstBlock = log.BlockDirectory(1);
                log.Append("researcher_note", protocol, 10.125, "quoted \"note\", with\na newline");
                var rows = ReadCsv(Path.Combine(firstBlock, "events.csv"));
                Check(rows.Count == 3 && rows.All(row => row.Length == 13), "CSV must preserve a multiline quoted field without corrupting rows.");
                Check(rows[2][2] == "P,\"07/é" && rows[2][12] == "quoted \"note\", with\na newline", "CSV text must round-trip intact.");
                Check(rows[2][5] == "0.125000", "CSV numbers must be locale-independent.");
                Check(rows[2][3] == "true", "Pilot events must be explicitly identified.");
                var coding = ReadCsv(Path.Combine(firstBlock, "recall-coding.csv"));
                Check(coding.Count == 23 && coding.Skip(1).All(row => row.Length == 12 && row[8] == "" && row[9] == ""), "Each block coding export must contain 22 recall rows with blank scores.");
                var recording = new GestureRecordingRecord { recordingId = "rec1", participantId = protocol.configuration.participantId,
                    sessionId = log.sessionId, runId = "run1", condition = "baseline", source = "UD", phase = "Training",
                    block = 1, trial = 1, referentId = 18, attemptNumber = 1, attemptId = "attempt1",
                    originalObsPath = "C:/OBS/original.mkv", relativePath = "Recordings/UD/Training/example.mkv", status = "saved" };
                log.AppendRecording("saved", recording);
                var recordingRows = ReadCsv(Path.Combine(firstBlock, "recordings.csv"));
                Check(recordingRows.Count == 2 && recordingRows.All(row => row.Length == 25) &&
                    recordingRows[1][0] == "rec1" && recordingRows[1][21].Contains("Recordings/UD/Training"),
                    "Recording CSV must preserve the locked attempt and session-relative path.");
                log.AppendWoZ("gesture_evaluated", protocol, 10.25, GestureEvaluation.Incorrect, 0);
                log.AppendWoZ("action_executed", protocol, 10.5, GestureEvaluation.Incorrect, 2);
                var woz = ReadCsv(Path.Combine(firstBlock, "woz-events.csv"));
                Check(woz.Count == 3 && woz.All(row => row.Length == 13), "WoZ events must have separate fixed columns.");
                Check(woz[1][9] == protocol.ReferentId.ToString() && woz[1][10] == "Incorrect" && woz[1][11] == "attempted" && woz[1][12] == "" &&
                    woz[2][12] == "2", "Requested action, evaluation, attempt, and executed action must be independent.");
                var other = new MemorabilitySessionLog(protocol, null, 10, root);
                Check(other.directory != log.directory && ReadCsv(Path.Combine(firstBlock, "events.csv")).Count == 3, "Repeated participant labels must not merge or overwrite sessions.");
                Check(File.ReadAllText(Path.Combine(log.directory, "session.json")).Contains("Quest 3"), "Hardware adaptations must be recorded in the session manifest.");

                var sixBlocks = new MemorabilityProtocol(new StudyConfiguration { participantId = "P007", group = 4 });
                string participant = Path.Combine(root, "P007");
                var sixBlockLog = new MemorabilitySessionLog(sixBlocks, null, 10, Path.Combine(root, "Study Sessions", "P007"), participant);
                Check(Path.GetFileName(sixBlockLog.BlockDirectory(1)) == "Block_01_ED-LLM" &&
                    !Directory.Exists(sixBlockLog.BlockDirectory(2)) && !File.Exists(Path.Combine(sixBlockLog.directory, "events.csv")),
                    "Folders must follow the assigned block order and appear as blocks start.");
                foreach (var block in sixBlocks.blocks) {
                    int blockNumber = sixBlocks.BlockIndex + 1;
                    string folder = sixBlockLog.BlockDirectory(blockNumber);
                    sixBlockLog.Append("block_check", sixBlocks, 10);
                    var blockCoding = ReadCsv(Path.Combine(folder, "recall-coding.csv"));
                    Check(blockCoding.Count == 23 && blockCoding[0][12] == "block_label" &&
                        blockCoding.Skip(1).All(row => row[12] == block.Label), "Each coding file must contain only its own block.");
                    sixBlocks.SkipToRecall();
                    sixBlockLog.AppendWoZ("block_check", sixBlocks, 10, null, 0);
                    sixBlockLog.Timing("block_check", "test", sixBlocks);
                    string blockId = blockNumber.ToString(CultureInfo.InvariantCulture);
                    Check(ReadCsv(Path.Combine(folder, "events.csv")).Skip(1).All(row => row[6] == blockId) &&
                        ReadCsv(Path.Combine(folder, "woz-events.csv")).Skip(1).All(row => row[4] == blockId) &&
                        ReadCsv(Path.Combine(folder, "timing-events.csv")).Skip(1).All(row => row[5] == blockId),
                        "Event, WoZ, and timing rows must match their block folder.");
                    foreach (int referent in block.recallOrder) sixBlocks.CompleteResponse(10);
                    if (sixBlocks.Phase == StudyPhase.BetweenBlocks) sixBlocks.AdvanceBoundary(10);
                }
                sixBlockLog.AppendRecording("late_recording_event", new GestureRecordingRecord { block = 1 });
                sixBlockLog.AppendManualLlm(3, new string[19]);
                sixBlockLog.AppendAiAudit(new AiAudit { block = 4, eventType = "test" });
                Check(ReadCsv(Path.Combine(sixBlockLog.BlockDirectory(1), "recordings.csv")).Count == 2 &&
                    ReadCsv(Path.Combine(sixBlockLog.BlockDirectory(6), "recordings.csv")).Count == 1 &&
                    ReadCsv(Path.Combine(sixBlockLog.BlockDirectory(3), "manual-llm-events.csv")).Count == 2 &&
                    File.Exists(Path.Combine(sixBlockLog.BlockDirectory(4), "ai-events-v1.jsonl")),
                    "Recording and assistance logs must use their recorded block identities.");
                string recordingRootPath = Path.GetRelativePath(sixBlockLog.directory, participant);
                Check(Path.GetFullPath(Path.Combine(sixBlockLog.directory, recordingRootPath)) == participant &&
                    File.ReadAllText(Path.Combine(sixBlockLog.directory, "session.json")).Contains("participantRecordingsRelativePath"),
                    "Session metadata must link to the participant recording directory.");

                var incomplete = new GestureMaterials { root = root, provenance = "fixture" };
                Reject(incomplete.ValidateMeasuredSession, "Incomplete original gesture sets must block measured sessions.");
                var items = new List<GestureTutorial>();
                File.WriteAllText(Path.Combine(root, "fixture.mp4"), "validation fixture, not a playable tutorial");
                foreach (var source in new[] { "ED", "XD" })
                for (int id = 1; id <= 22; id++) items.Add(new GestureTutorial { source = source, referentId = id, description = "Test schema entry", video = "fixture.mp4" });
                var complete = new GestureMaterials { root = root, provenance = "fixture", tutorials = items.ToArray() };
                complete.ValidateMeasuredSession();
                Check(true, "All 44 described video references must pass manifest structure validation.");
                string manifestPath = Path.Combine(root, "original-materials.json");
                File.WriteAllText(manifestPath, JsonUtility.ToJson(complete, true), new UTF8Encoding(true));
                var loaded = GestureMaterials.Load(manifestPath);
                loaded.ValidateMeasuredSession();
                using (var hash = System.Security.Cryptography.SHA256.Create())
                    Check(loaded.sha256 == BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(manifestPath))).Replace("-", "").ToLowerInvariant(),
                        "Material provenance hash must cover the original file bytes, including a UTF-8 BOM.");
                var archived = new MemorabilitySessionLog(protocol, loaded, 10, root);
                Check(File.ReadAllBytes(Path.Combine(archived.directory, "materials-manifest.json")).SequenceEqual(File.ReadAllBytes(manifestPath)),
                    "The exact original material manifest must be archived with the session.");
                complete.tutorials = items.Concat(new[] { items[0] }).ToArray();
                Reject(complete.ValidateMeasuredSession, "Duplicate gesture definitions must be rejected.");
            }
            finally { CultureInfo.CurrentCulture = previous; }
        }

        static void CheckScene()
        {
            if (!File.Exists(MemorabilityStudySetup.ScenePath)) MemorabilityStudySetup.CreateScene();
            else EditorSceneManager.OpenScene(MemorabilityStudySetup.ScenePath);
            var study = UnityEngine.Object.FindObjectOfType<MemorabilityStudyController>();
            Check(study != null && study.phaseLabel != null && study.promptLabel != null && study.tutorialSurface != null, "Study scene must contain its controller and participant displays.");
            Check(study.requiresHeadset && study.cube.enabled && study.sphere.enabled, "Measured apparatus must retain its headset requirement and response Animators.");
            Check(UnityEngine.Object.FindObjectsOfType<QuestObjectManipulation>().Length == 0, "Free grabbing must not control measured trial responses.");
            Check(UnityEngine.Object.FindObjectsOfType<Initialization>().All(component => !component.enabled)
                && UnityEngine.Object.FindObjectsOfType<changeReferent>().All(component => !component.enabled),
                "Legacy modality counters and keyboard handlers must be disabled in the new study scene.");
            var cubeTriggers = study.cube.parameters.Where(item => item.type == AnimatorControllerParameterType.Trigger).Select(item => item.name).ToArray();
            var sphereTriggers = study.sphere.parameters.Where(item => item.type == AnimatorControllerParameterType.Trigger).Select(item => item.name).ToArray();
            Check(StudyReferents.CubeTriggers.All(cubeTriggers.Contains) && StudyReferents.SphereTriggers.All(sphereTriggers.Contains), "Every referent must map to an existing Animator trigger.");
            Check(StudyReferents.Prompts.Length == 22 && StudyReferents.CubeTriggers.Length == 22 &&
                StudyReferents.CubeClipNames.Length == 22 && StudyReferents.SphereTriggers.Length == 5 &&
                StudyReferents.SphereClipNames.Length == 5, "All 22 manual actions must have complete mappings.");
            var clipNames = study.cube.runtimeAnimatorController.animationClips.Concat(study.sphere.runtimeAnimatorController.animationClips)
                .Select(clip => clip.name).ToArray();
            Check(StudyReferents.CubeClipNames.Concat(StudyReferents.SphereClipNames).All(clipNames.Contains),
                "Every manual action must map to an existing animation clip.");
            Check(Enumerable.Range(1, 22).Count(id => StudyReferents.Category(id) == "Movement") == 6 &&
                Enumerable.Range(1, 22).Count(id => StudyReferents.Category(id) == "Rotation") == 6 &&
                Enumerable.Range(1, 22).Count(id => StudyReferents.Category(id) == "Scaling") == 4 &&
                Enumerable.Range(1, 22).Count(id => StudyReferents.Category(id) == "Abstract Actions") == 6,
                "Manual action categories must cover each referent exactly once.");
            Check(study.cube.runtimeAnimatorController.animationClips.Concat(study.sphere.runtimeAnimatorController.animationClips)
                .All(clip => AnimationUtility.GetAnimationEvents(clip).All(item => !string.IsNullOrWhiteSpace(item.functionName))),
                "Response clips must not contain unnamed animation callbacks that fail during participant trials.");
            Check(GameObject.Find("Cylinder").transform.IsChildOf(Camera.main.transform), "The study must preserve the supplied source scene's camera-relative stimulus hierarchy.");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        static List<string[]> ReadCsv(string path)
        {
            var rows = new List<string[]>(); var fields = new List<string>(); var field = new StringBuilder(); bool quoted = false;
            string csv = File.ReadAllText(path);
            for (int index = 0; index < csv.Length; index++) {
                char value = csv[index];
                if (value == '"') {
                    if (quoted && index + 1 < csv.Length && csv[index + 1] == '"') { field.Append('"'); index++; }
                    else quoted = !quoted;
                }
                else if (!quoted && (value == ',' || value == '\n')) {
                    fields.Add(field.ToString()); field.Clear();
                    if (value == '\n') { rows.Add(fields.ToArray()); fields.Clear(); }
                }
                else field.Append(value);
            }
            return rows;
        }
        static void Check(bool success, string message) { assertions++; if (!success) throw new InvalidOperationException(message); }
        static void Reject(Action action, string message)
        {
            bool rejected = false;
            try { action(); } catch (ArgumentException) { rejected = true; } catch (InvalidOperationException) { rejected = true; } catch (InvalidDataException) { rejected = true; } catch (IOException) { rejected = true; } catch (OperationCanceledException) { rejected = true; }
            Check(rejected, message);
        }
    }
}
