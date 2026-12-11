using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Diagnostics;
using UnityEngine;

namespace MotionMind.Study
{
    [Serializable]
    public sealed class GestureRecordingRecord
    {
        public string recordingId, participantId, sessionId, runId, condition, source, phase, attemptId;
        public int block, trial, referentId, attemptNumber;
        public string startRequestedUtc, startedUtc, stopRequestedUtc, stoppedUtc;
        public double durationSeconds;
        public long fileSize;
        public string originalObsPath, relativePath, status, validity = "unreviewed", error;
    }

    [Serializable]
    public class GestureTutorial
    {
        public string source;
        public int referentId;
        public string description;
        public string video;
    }

    [Serializable]
    public class GestureMaterials
    {
        public static string BundledManifestPath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "StudyMaterials.json"));
        public string provenance;
        public GestureTutorial[] tutorials = Array.Empty<GestureTutorial>();
        [NonSerialized] public string root;
        [NonSerialized] public string sha256;
        [NonSerialized] public byte[] originalBytes;

        public static GestureMaterials Load(string path)
        {
            string full = Path.GetFullPath(path);
            string json = File.ReadAllText(full);
            var result = JsonUtility.FromJson<GestureMaterials>(json);
            if (result == null || result.tutorials == null) throw new InvalidDataException("Invalid gesture-material manifest.");
            result.root = Path.GetDirectoryName(full);
            result.originalBytes = File.ReadAllBytes(full);
            using (var hash = SHA256.Create())
                result.sha256 = BitConverter.ToString(hash.ComputeHash(result.originalBytes)).Replace("-", "").ToLowerInvariant();
            return result;
        }

        public GestureTutorial Find(GestureSource source, int referent) => tutorials.FirstOrDefault(item =>
            item != null && item.source == source.ToString() && item.referentId == referent);
        public string VideoPath(GestureTutorial item) => Path.GetFullPath(Path.Combine(root, item.video));

        public void ValidateMeasuredSession()
        {
            if (string.IsNullOrWhiteSpace(provenance)) throw new InvalidDataException("Record where the original gesture materials came from.");
            foreach (var source in new[] { GestureSource.ED, GestureSource.XD })
            for (int referent = 1; referent <= 22; referent++) {
                var matches = tutorials.Where(item => item != null && item.source == source.ToString() && item.referentId == referent).ToArray();
                if (matches.Length != 1 || string.IsNullOrWhiteSpace(matches[0].description)
                    || string.IsNullOrWhiteSpace(matches[0].video) || !File.Exists(VideoPath(matches[0])))
                    throw new InvalidDataException("Supply exactly one described tutorial video for " + source + " referent " + referent + ".");
            }
        }
    }

    public sealed class MemorabilitySessionLog
    {
        public readonly string sessionId;
        public readonly string directory;
        public readonly string participantRecordingDirectory;
        readonly string participant;
        readonly bool pilot;
        readonly double startedAt;
        readonly MemorabilityProtocol sessionProtocol;
        readonly string[] blockFolderNames;
        readonly bool[] initializedBlocks;
        readonly Stopwatch sessionClock = new Stopwatch();
        long previousTimingMs;
        int timingSequence;
        public string LastTimingEvent { get; private set; } = "";
        public string LastTimingUtc { get; private set; } = "";
        public string TimingStatus { get; private set; } = "Saving";
        public TimeSpan SessionElapsed => sessionClock.Elapsed;
        int sequence;
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        [Serializable]
        class Manifest
        {
            public int schemaVersion = 2;
            public string sessionId, startedUtc, unityVersion, applicationVersion, device, responseMethod, paperDoi;
            public string materialsSha256, materialsProvenance, orderMethod, tutorialPresentation;
            public string participantRecordingsRelativePath;
            public string gestureSourceCodes = "ED=0;UD=1;XD=2";
            public StudyConfiguration configuration;
            public BlockSchedule[] blocks;
            public string[] blockLogDirectories;
            public string[] deviations;
        }

        public MemorabilitySessionLog(MemorabilityProtocol protocol, GestureMaterials materials, double now, string outputRoot = null,
            string participantRecordingDirectory = null)
        {
            this.participantRecordingDirectory = participantRecordingDirectory;
            participant = protocol.configuration.participantId;
            pilot = protocol.configuration.pilot;
            startedAt = now;
            sessionProtocol = protocol;
            blockFolderNames = protocol.blocks.Select((block, index) =>
                "Block_" + (index + 1).ToString("D2", Invariant) + "_" + block.Label).ToArray();
            initializedBlocks = new bool[blockFolderNames.Length];
            sessionId = DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ", Invariant) + "_" + Guid.NewGuid().ToString("N");
            directory = Path.Combine(outputRoot ?? Path.Combine(Application.persistentDataPath, "MemorabilitySessions"),
                outputRoot == null ? sessionId : "Session_" + sessionId);
            Directory.CreateDirectory(directory);
            var manifest = new Manifest {
                sessionId = sessionId, startedUtc = DateTime.UtcNow.ToString("O", Invariant),
                unityVersion = Application.unityVersion, applicationVersion = Application.version,
                device = SystemInfo.deviceModel + " / " + Application.platform,
                responseMethod = "Researcher-triggered animations (Wizard of Oz)", paperDoi = "10.1109/TVCG.2026.3678203",
                materialsSha256 = materials?.sha256 ?? "", materialsProvenance = materials?.provenance ?? "Missing; pilot placeholders only",
                orderMethod = "Seeded Fisher-Yates; independently shuffled learning and recall orders per block",
                participantRecordingsRelativePath = participantRecordingDirectory == null ? "" : Path.GetRelativePath(directory, participantRecordingDirectory),
                tutorialPresentation = "ED/XD training presents the assigned video in the headset. The first gesture response is during reinforcement. UD training uses participant-created gestures.",
                configuration = protocol.configuration, blocks = protocol.blocks, blockLogDirectories = blockFolderNames,
                deviations = new[] { "Quest 3 video passthrough replaces HoloLens 2 optical see-through",
                    "Within-block randomization and tutorial presentation require confirmation with the authors",
                    protocol.configuration.includeLlmBlocks ? "Three regular blocks and three matching LLM blocks for manual video review, ordered by group" :
                    protocol.configuration.condition == "assisted" ? "Researcher-triggered semantic AI assistance; no automatic correctness scoring" : "No automated gesture recognizer or automatic correctness scoring" }
            };
            File.WriteAllText(Path.Combine(directory, "session.json"), JsonUtility.ToJson(manifest, true), new UTF8Encoding(false));
            if (materials?.originalBytes != null)
                File.WriteAllBytes(Path.Combine(directory, "materials-manifest.json"), materials.originalBytes);
            InitializeBlock(protocol.BlockIndex + 1);
            sessionClock.Start();
            Timing("session_started", "system", protocol);
            Append("session_started", protocol, now);
        }

        public string BlockDirectory(int blockNumber) => Path.Combine(directory, blockFolderNames[blockNumber - 1]);

        string InitializeBlock(int blockNumber)
        {
            int blockIndex = blockNumber - 1;
            string folder = BlockDirectory(blockNumber);
            if (initializedBlocks[blockIndex]) return folder;

            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "events.csv"),
                "sequence,session_id,participant_id,pilot,timestamp_utc,elapsed_seconds,block,source,phase,trial_index,referent_id,event,note\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(folder, "woz-events.csv"),
                "session_id,participant_id,timestamp_utc,elapsed_seconds,block,source,phase,trial_index,event,requested_action_id,gesture_evaluation,attempt_status,executed_action_id\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(folder, "manual-llm-events.csv"),
                "timestamp_utc,event,participant_id,session_id,run_id,condition,gesture_set,block,phase,trial,requested_referent_id,recording_id,prepared_path,human_evaluation,predicted_id,predicted_action,confidence,model_label,detail\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(folder, "recordings.csv"),
                "recording_id,participant_id,session_id,run_id,condition,source,block,phase,trial_number,referent_id,attempt_number,attempt_id,event,timestamp_utc,start_requested_utc,started_utc,stop_requested_utc,stopped_utc,duration_seconds,file_size,original_obs_path,session_relative_path,status,validity,error\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(folder, "timing-events.csv"),
                "event_sequence,participant_id,session_id,pilot,group,block_number,block_label,gesture_source,llm_enabled,phase,trial_index,referent_id,gesture_name,attempt_number,attempt_id,recording_id,event_flag,event_source,event_value,timestamp_utc,elapsed_ms,elapsed_seconds,delta_ms,human_evaluation,ai_evaluation,executed_action_id,recording_path,notes\n", new UTF8Encoding(false));
            WriteCodingTemplate(folder, sessionProtocol.blocks[blockIndex]);
            initializedBlocks[blockIndex] = true;
            return folder;
        }

        void AppendBlockLog(int blockNumber, string filename, string row) =>
            File.AppendAllText(Path.Combine(InitializeBlock(blockNumber), filename), row, new UTF8Encoding(false));

        // All timing rows use this single session clock. Snapshot before formatting or disk I/O.
        public void Timing(string flag, string source, MemorabilityProtocol protocol, string value = "",
            GestureRecordingRecord recording = null, GestureEvaluation? human = null, bool? ai = null,
            int? actionId = null, string notes = "")
        {
            long ms = sessionClock.ElapsedMilliseconds;
            string utc = DateTime.UtcNow.ToString("O", Invariant);
            int referent = protocol.HasTrial ? protocol.ReferentId : 0;
            string[] fields = {
                (++timingSequence).ToString(Invariant), participant, sessionId, pilot ? "true" : "false",
                protocol.configuration.group.ToString(Invariant), (protocol.BlockIndex + 1).ToString(Invariant),
                protocol.BlockLabel, protocol.Source.ToString(), protocol.blocks[protocol.BlockIndex].forLlm ? "true" : "false",
                protocol.Phase.ToString(), protocol.HasTrial ? (protocol.TrialIndex + 1).ToString(Invariant) : "",
                referent == 0 ? "" : referent.ToString(Invariant), referent == 0 ? "" : StudyReferents.DisplayPrompt(referent),
                recording == null ? "" : recording.attemptNumber.ToString(Invariant), recording?.attemptId ?? "",
                recording?.recordingId ?? "", flag, source, value ?? "", utc, ms.ToString(Invariant),
                (ms / 1000.0).ToString("F3", Invariant), (ms - previousTimingMs).ToString(Invariant),
                human?.ToString() ?? "", ai.HasValue ? (ai.Value ? "Correct" : "Incorrect") : "",
                actionId.HasValue ? actionId.Value.ToString(Invariant) : "", recording?.relativePath ?? "", notes ?? ""
            };
            try {
                AppendBlockLog(protocol.BlockIndex + 1, "timing-events.csv", Row(fields));
                previousTimingMs = ms;
                LastTimingEvent = flag; LastTimingUtc = utc; TimingStatus = "Saved";
                if (flag == "session_completed" || flag == "session_aborted" || flag == "session_interrupted")
                    sessionClock.Stop();
            } catch {
                TimingStatus = "SAVE FAILED";
                throw;
            }
        }

        public void Append(string eventName, MemorabilityProtocol protocol, double now, string note = "")
        {
            string[] fields = { (++sequence).ToString(Invariant), sessionId, participant, pilot ? "true" : "false",
                DateTime.UtcNow.ToString("O", Invariant), (now - startedAt).ToString("F6", Invariant),
                (protocol.BlockIndex + 1).ToString(Invariant), protocol.Source.ToString(), protocol.Phase.ToString(),
                protocol.HasTrial ? (protocol.TrialIndex + 1).ToString(Invariant) : "",
                protocol.HasTrial ? protocol.ReferentId.ToString(Invariant) : "", eventName, note };
            AppendBlockLog(protocol.BlockIndex + 1, "events.csv", Row(fields));
        }

        public void AppendWoZ(string eventName, MemorabilityProtocol protocol, double now, GestureEvaluation? evaluation, int executedId, string attemptStatus = null)
        {
            string[] fields = { sessionId, participant, DateTime.UtcNow.ToString("O", Invariant),
                (now - startedAt).ToString("F6", Invariant), (protocol.BlockIndex + 1).ToString(Invariant),
                protocol.Source.ToString(), protocol.Phase.ToString(),
                (protocol.TrialIndex + 1).ToString(Invariant), eventName, protocol.ReferentId.ToString(Invariant),
                evaluation?.ToString() ?? "", attemptStatus ?? (evaluation == null ? "" : evaluation == GestureEvaluation.NoGesture ? "not_attempted" : "attempted"),
                executedId == 0 ? "" : executedId.ToString(Invariant) };
            AppendBlockLog(protocol.BlockIndex + 1, "woz-events.csv", Row(fields));
        }

        public void AppendRecording(string eventName, GestureRecordingRecord record)
        {
            string[] fields = { record.recordingId, record.participantId, record.sessionId, record.runId,
                record.condition, record.source, record.block.ToString(Invariant), record.phase,
                record.trial.ToString(Invariant), record.referentId.ToString(Invariant),
                record.attemptNumber.ToString(Invariant), record.attemptId, eventName, DateTime.UtcNow.ToString("O", Invariant),
                record.startRequestedUtc, record.startedUtc, record.stopRequestedUtc, record.stoppedUtc,
                record.durationSeconds.ToString("F3", Invariant), record.fileSize.ToString(Invariant),
                record.originalObsPath, record.relativePath, record.status, record.validity, record.error };
            AppendBlockLog(record.block, "recordings.csv", Row(fields));
        }

        public void AppendManualLlm(int blockNumber, string[] fields) =>
            AppendBlockLog(blockNumber, "manual-llm-events.csv", Row(fields));

        public void AppendAiAudit(AiAudit item) =>
            AppendBlockLog(item.block, "ai-events-v1.jsonl", JsonUtility.ToJson(item) + "\n");

        void WriteCodingTemplate(string folder, BlockSchedule block)
        {
            var configuration = sessionProtocol.configuration;
            bool includeBlock = configuration.includeLlmBlocks;
            var csv = new StringBuilder("session_id,participant_id,pilot,source,referent_id,learning_index,recall_index,recording_reference,strict_score,relaxed_score,coder_id,notes");
            csv.Append(includeBlock ? ",block_label\n" : "\n");
            foreach (int referent in block.learningOrder.OrderBy(referent => referent)) {
                var fields = new[] { sessionId, participant, pilot ? "true" : "false", block.source.ToString(), referent.ToString(Invariant),
                    (Array.IndexOf(block.learningOrder, referent) + 1).ToString(Invariant),
                    (Array.IndexOf(block.recallOrder, referent) + 1).ToString(Invariant),
                    configuration.recordingReference, "", "", "", "" };
                csv.Append(Row(includeBlock ? fields.Append(block.Label).ToArray() : fields));
            }
            File.WriteAllText(Path.Combine(folder, "recall-coding.csv"), csv.ToString(), new UTF8Encoding(false));
        }

        static string Row(string[] fields) => string.Join(",", fields.Select(value => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"")) + "\n";
    }
}
