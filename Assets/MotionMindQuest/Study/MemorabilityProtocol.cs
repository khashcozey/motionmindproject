using System;
using System.Linq;

namespace MotionMind.Study
{
    public enum GestureSource { ED, UD, XD }
    public enum StudyPhase { Training, Reinforcement, Drawing, RecallInstructions, Recall, BetweenBlocks, Completed, Aborted }
    public enum GestureEvaluation { Correct, Incorrect, Ambiguous, NoGesture }

    [Serializable]
    public class StudyConfiguration
    {
        public string participantId = "";
        public int group = 1;
        public int seed = 1;
        public bool pilot = true;
        public double drawingSeconds = 300;
        public string materialsManifest = "";
        public string recordingReference = "";
        public string pairId = "UNASSIGNED", runId = "UNASSIGNED";
        public int runOrdinal = 1;
        public string condition = "baseline", assignedConditionOrder = "baseline-first";
        public bool approvedExternalProcessing;
        public int captureSeconds = 8, captureFps = 8, captureWidth = 640, captureHeight = 480, submittedFrameCap = 20;
        public string referencePolicy = "none";
        public string researchDataDirectory = "";
        public bool recordGestures = true;
        public bool includeLlmBlocks = true;
    }

    [Serializable]
    public class BlockSchedule
    {
        public GestureSource source;
        public bool forLlm;
        public int[] learningOrder;
        public int[] recallOrder;
        public string Label => source + (forLlm ? "-LLM" : "");
    }

    // Pure protocol logic: no headset, recognizer, animation, or file access.
    public class MemorabilityProtocol
    {
        public const int FullStudyGroupCount = 6;
        public readonly StudyConfiguration configuration;
        public readonly BlockSchedule[] blocks;
        public StudyPhase Phase { get; private set; }
        public int BlockIndex { get; private set; }
        public int TrialIndex { get; private set; }
        public int Responses { get; private set; }
        public bool TutorialShown { get; private set; }
        public bool Paused { get; private set; }
        public double DrawingStartedAt { get; private set; }
        public GestureSource Source => blocks[BlockIndex].source;
        public string BlockLabel => blocks[BlockIndex].Label;
        public string RecordingCondition => blocks[BlockIndex].forLlm ? "llm" : configuration.condition;
        public int TotalResponses => blocks.Sum(block => block.learningOrder.Length * (block.source == GestureSource.UD ? 2 : 1) + block.recallOrder.Length);
        public bool HasTrial => Phase == StudyPhase.Training || Phase == StudyPhase.Reinforcement || Phase == StudyPhase.Recall;
        public bool IsTutorialTraining => Phase == StudyPhase.Training && Source != GestureSource.UD;
        public bool CanSkipToRecall => configuration.includeLlmBlocks && !Paused &&
            (Phase == StudyPhase.Training || Phase == StudyPhase.Reinforcement);
        public int ReferentId => !HasTrial ? 0 : (Phase == StudyPhase.Recall ? blocks[BlockIndex].recallOrder : blocks[BlockIndex].learningOrder)[TrialIndex];

        public MemorabilityProtocol(StudyConfiguration config)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (string.IsNullOrWhiteSpace(config.participantId)) throw new ArgumentException("Enter a pseudonymous participant ID.");
            int groupCount = config.includeLlmBlocks ? FullStudyGroupCount : 3;
            if (config.group < 1 || config.group > groupCount)
                throw new ArgumentException("Choose a Latin-square group from 1 to " + groupCount + ".");
            if (double.IsNaN(config.drawingSeconds) || double.IsInfinity(config.drawingSeconds) || config.drawingSeconds < 0
                || (!config.pilot && config.drawingSeconds != 300))
                throw new ArgumentException("Measured sessions require a 300-second drawing interval.");
            if (config.condition != "baseline" && config.condition != "assisted") throw new ArgumentException("Choose a valid condition.");
            if (config.includeLlmBlocks && config.condition == "assisted")
                throw new ArgumentException("The six-block study uses manual LLM review outside the trial workflow.");
            if (config.runOrdinal < 1 || config.runOrdinal > 2 || string.IsNullOrWhiteSpace(config.pairId) || string.IsNullOrWhiteSpace(config.runId))
                throw new ArgumentException("Pair ID, run ID, and run ordinal are required.");
            if (config.assignedConditionOrder != "baseline-first" && config.assignedConditionOrder != "assisted-first")
                throw new ArgumentException("Record the assigned condition order.");
            if ((config.runOrdinal == 1) != (config.condition == (config.assignedConditionOrder == "baseline-first" ? "baseline" : "assisted")))
                throw new ArgumentException("Condition and run ordinal conflict with assigned order.");
            if (config.condition == "assisted" && !config.approvedExternalProcessing)
                throw new ArgumentException("Confirm approved recording and external processing before assisted sessions.");
            if (config.referencePolicy != "none") throw new ArgumentException("Only semantic recognition without reference gestures is implemented.");
            configuration = new StudyConfiguration {
                participantId = config.participantId.Trim(), group = config.group, seed = config.seed,
                pilot = config.pilot, drawingSeconds = config.drawingSeconds,
                materialsManifest = config.materialsManifest, recordingReference = config.recordingReference,
                pairId = config.pairId, runId = config.runId, runOrdinal = config.runOrdinal,
                condition = config.condition, assignedConditionOrder = config.assignedConditionOrder,
                approvedExternalProcessing = config.approvedExternalProcessing,
                captureSeconds = config.captureSeconds, captureFps = config.captureFps,
                captureWidth = config.captureWidth, captureHeight = config.captureHeight,
                submittedFrameCap = config.submittedFrameCap, referencePolicy = config.referencePolicy,
                researchDataDirectory = config.researchDataDirectory, recordGestures = config.recordGestures,
                includeLlmBlocks = config.includeLlmBlocks
            };
            // Table II source orders are used for both halves of the study.
            GestureSource[][] groups = {
                new[] { GestureSource.ED, GestureSource.UD, GestureSource.XD },
                new[] { GestureSource.XD, GestureSource.ED, GestureSource.UD },
                new[] { GestureSource.UD, GestureSource.XD, GestureSource.ED }
            };
            var random = new Random(config.seed);
            var sources = groups[(config.group - 1) % groups.Length];
            var scheduledSources = config.includeLlmBlocks ? sources.Concat(sources) : sources;
            blocks = scheduledSources.Select((source, index) => new BlockSchedule {
                source = source, forLlm = index >= sources.Length,
                learningOrder = MakeOrder(random), recallOrder = MakeOrder(random)
            }).ToArray();
            if (config.group > groups.Length)
                blocks = blocks.Skip(sources.Length).Concat(blocks.Take(sources.Length)).ToArray();
            Phase = StudyPhase.Training;
        }

        static int[] MakeOrder(Random random)
        {
            var values = Enumerable.Range(1, 22).ToArray();
            for (int index = values.Length - 1; index > 0; index--) {
                int other = random.Next(index + 1);
                int value = values[index]; values[index] = values[other]; values[other] = value;
            }
            return values;
        }

        public void ConfirmTutorial()
        {
            RequireActive();
            if (!IsTutorialTraining || TutorialShown)
                throw new InvalidOperationException("Only the current ED/XD training video can be completed, once.");
            TutorialShown = true;
        }

        public bool CanRecordResponse => !Paused && HasTrial && !IsTutorialTraining;

        public void CompleteResponse(double now)
        {
            RequireActive();
            if (!CanRecordResponse) throw new InvalidOperationException("This phase does not take a gesture response.");
            Responses++;
            if (Phase == StudyPhase.Training) Phase = StudyPhase.Reinforcement;
            else if (Phase == StudyPhase.Reinforcement) {
                TutorialShown = false;
                TrialIndex++;
                if (TrialIndex == 22) { Phase = StudyPhase.Drawing; DrawingStartedAt = now; TrialIndex = 0; }
                else Phase = StudyPhase.Training;
            }
            else {
                TrialIndex++;
                if (TrialIndex == 22) {
                    TrialIndex = 0;
                    Phase = BlockIndex == blocks.Length - 1 ? StudyPhase.Completed : StudyPhase.BetweenBlocks;
                }
            }
        }

        public double DrawingRemaining(double now) => Phase == StudyPhase.Drawing
            ? Math.Max(0, configuration.drawingSeconds - (now - DrawingStartedAt)) : 0;

        public void SkipToRecall()
        {
            if (!CanSkipToRecall) throw new InvalidOperationException("Skip to test is available during training and reinforcement in the six-block study.");
            TrialIndex = 0;
            TutorialShown = false;
            Phase = StudyPhase.Recall;
        }

        public void AdvanceBoundary(double now)
        {
            RequireActive();
            if (IsTutorialTraining) {
                if (!TutorialShown) throw new InvalidOperationException("Wait for the assigned video to finish before reinforcement.");
                Phase = StudyPhase.Reinforcement;
            }
            else if (Phase == StudyPhase.Drawing) {
                if (DrawingRemaining(now) > 0) throw new InvalidOperationException("The drawing interval has not finished.");
                Phase = StudyPhase.RecallInstructions;
            }
            else if (Phase == StudyPhase.RecallInstructions) Phase = StudyPhase.Recall;
            else if (Phase == StudyPhase.BetweenBlocks) { BlockIndex++; Phase = StudyPhase.Training; TutorialShown = false; }
            else throw new InvalidOperationException("Complete the current gesture response before continuing.");
        }

        public void SetPaused(bool paused)
        {
            if (Phase == StudyPhase.Completed || Phase == StudyPhase.Aborted) throw new InvalidOperationException("The session has ended.");
            Paused = paused;
            // Drawing measures real elapsed time, including operator pauses.
        }

        public void Abort() { Phase = StudyPhase.Aborted; Paused = false; }
        void RequireActive()
        {
            if (Paused || Phase == StudyPhase.Completed || Phase == StudyPhase.Aborted)
                throw new InvalidOperationException("The session is paused or ended.");
        }
    }

    public static class StudyReferents
    {
        public static string Category(int id)
        {
            if (id < 1 || id > Prompts.Length) throw new ArgumentOutOfRangeException(nameof(id));
            if (id <= 6) return "Movement";
            if (id <= 12) return "Rotation";
            if (id == 13 || id == 14 || id == 21 || id == 22) return "Scaling";
            return "Abstract Actions";
        }
        // IDs and wording match the supplied elicitation project.
        public static readonly string[] Prompts = {
            "Move yellow cube to the right side of purple capsule", "Move yellow cube to the left side of blue cylinder",
            "Move yellow cube up", "Move yellow cube down", "Move yellow cube towards yourself", "Move yellow cube away from yourself",
            "Roll yellow cube clockwise", "Roll yellow cube counter clockwise", "Yaw yellow cube to left", "Yaw yellow cube to right",
            "Pitch yellow cube up", "Pitch yellow cube down", "Enlarge yellow cube", "Shrink yellow cube", "Create object",
            "Destroy yellow cube", "Select yellow cube", "Select both yellow cube and green sphere",
            "Destroy both yellow cube and green sphere", "Create two objects at the same time",
            "Enlarge both yellow cube and green sphere", "Shrink both yellow cube and green sphere"
        };
        public static string DisplayPrompt(int id) => id switch {
            9 => "Spin yellow cube left",
            10 => "Spin yellow cube right",
            11 => "Rotate yellow cube up",
            12 => "Rotate yellow cube down",
            _ => Prompts[id - 1]
        };

        // Researcher headset review found the four yaw/pitch object responses reversed in XD.
        // ED and UD retain their existing responses; the XD-LLM block shares the XD source.
        public static int CubeAnimationReferent(GestureSource source, int requestedId) => source == GestureSource.XD ? requestedId switch {
            9 => 10, 10 => 9, 11 => 12, 12 => 11, _ => requestedId
        } : requestedId;

        public static readonly string[] CubeTriggers = {
            "MoveToRight", "MoveToLeft", "MoveUp", "MoveDown", "MoveTowards", "MoveAway", "RollClockwise", "RollCounterClockwise",
            "YawLeft", "YawRight", "PitchUp", "PitchDown", "Enlarge", "Shrink", "Create", "Destory", "Select",
            "SelectWithSphere", "DestoryWithSphere", "CreateWithSphere", "EnlargeWithSphere", "ShrinkWithSphere"
        };
        public static readonly string[] SphereTriggers = { "SphereSelect", "SphereDestory", "SphereCreate", "SphereEnlarge", "SphereShrink" };
        public static readonly string[] CubeClipNames = {
            "cubeMoveRight", "cubeMoveLeft", "cubeMoveUp", "cubeMoveDown", "cubeMoveTowards", "cubeMoveAway",
            "cubeRollClockwise", "cubeRollCounterClockwise", "cubeYawLeft", "cubeYawRight", "cubePitchUp", "cubePitchDown",
            "cubeEnlarge", "cubeShrinkSolo", "cubeCreate", "cubeDestroy", "cubeSelect", "cubeSelect", "cubeDestroy",
            "cubeCreate", "cubeEnlarge", "cubeShrink"
        };
        public static readonly string[] SphereClipNames = { "sphereSelect", "sphereDestory", "sphereCreate", "sphereEnlarge", "sphereShrink" };
    }
}
