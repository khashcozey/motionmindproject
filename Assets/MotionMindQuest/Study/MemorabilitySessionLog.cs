using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace MotionMind.Study
{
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
        readonly string participant;
        readonly bool pilot;
        readonly double startedAt;
        int sequence;
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        [Serializable]
        class Manifest
        {
            public int schemaVersion = 1;
            public string sessionId, startedUtc, unityVersion, applicationVersion, device, responseMethod, paperDoi;
            public string materialsSha256, materialsProvenance, orderMethod, tutorialPresentation;
            public string gestureSourceCodes = "ED=0;UD=1;XD=2";
            public StudyConfiguration configuration;
            public BlockSchedule[] blocks;
            public string[] deviations;
        }

        public MemorabilitySessionLog(MemorabilityProtocol protocol, GestureMaterials materials, double now, string outputRoot = null)
        {
            participant = protocol.configuration.participantId;
            pilot = protocol.configuration.pilot;
            startedAt = now;
            sessionId = DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ", Invariant) + "_" + Guid.NewGuid().ToString("N");
            directory = Path.Combine(outputRoot ?? Path.Combine(Application.persistentDataPath, "MemorabilitySessions"), sessionId);
            Directory.CreateDirectory(directory);
            var manifest = new Manifest {
                sessionId = sessionId, startedUtc = DateTime.UtcNow.ToString("O", Invariant),
                unityVersion = Application.unityVersion, applicationVersion = Application.version,
                device = SystemInfo.deviceModel + " / " + Application.platform,
                responseMethod = "Researcher-triggered animations (Wizard of Oz)", paperDoi = "10.1109/TVCG.2026.3678203",
                materialsSha256 = materials?.sha256 ?? "", materialsProvenance = materials?.provenance ?? "Missing; pilot placeholders only",
                orderMethod = "Seeded Fisher-Yates; independently shuffled learning and recall orders per block",
                tutorialPresentation = "In-headset video panel; verify presentation location against original study materials",
                configuration = protocol.configuration, blocks = protocol.blocks,
                deviations = new[] { "Quest 3 video passthrough replaces HoloLens 2 optical see-through",
                    "Within-block randomization and tutorial presentation require confirmation with the authors",
                    protocol.configuration.condition == "assisted" ? "Researcher-triggered semantic AI assistance; no automatic correctness scoring" : "No automated gesture recognizer or automatic correctness scoring" }
            };
            File.WriteAllText(Path.Combine(directory, "session.json"), JsonUtility.ToJson(manifest, true), new UTF8Encoding(false));
            if (materials?.originalBytes != null)
                File.WriteAllBytes(Path.Combine(directory, "materials-manifest.json"), materials.originalBytes);
            File.WriteAllText(Path.Combine(directory, "events.csv"),
                "sequence,session_id,participant_id,pilot,timestamp_utc,elapsed_seconds,block,source,phase,trial_index,referent_id,event,note\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(directory, "woz-events.csv"),
                "session_id,participant_id,timestamp_utc,elapsed_seconds,block,source,phase,trial_index,event,requested_action_id,gesture_evaluation,attempt_status,executed_action_id\n", new UTF8Encoding(false));
            WriteCodingTemplate(protocol);
            Append("session_started", protocol, now);
        }

        public void Append(string eventName, MemorabilityProtocol protocol, double now, string note = "")
        {
            string[] fields = { (++sequence).ToString(Invariant), sessionId, participant, pilot ? "true" : "false",
                DateTime.UtcNow.ToString("O", Invariant), (now - startedAt).ToString("F6", Invariant),
                (protocol.BlockIndex + 1).ToString(Invariant), protocol.Source.ToString(), protocol.Phase.ToString(),
                protocol.HasTrial ? (protocol.TrialIndex + 1).ToString(Invariant) : "",
                protocol.HasTrial ? protocol.ReferentId.ToString(Invariant) : "", eventName, note };
            File.AppendAllText(Path.Combine(directory, "events.csv"), Row(fields), new UTF8Encoding(false));
        }

        public void AppendWoZ(string eventName, MemorabilityProtocol protocol, double now, GestureEvaluation? evaluation, int executedId, string attemptStatus = null)
        {
            string[] fields = { sessionId, participant, DateTime.UtcNow.ToString("O", Invariant),
                (now - startedAt).ToString("F6", Invariant), (protocol.BlockIndex + 1).ToString(Invariant),
                protocol.Source.ToString(), protocol.Phase.ToString(),
                (protocol.TrialIndex + 1).ToString(Invariant), eventName, protocol.ReferentId.ToString(Invariant),
                evaluation?.ToString() ?? "", attemptStatus ?? (evaluation == null ? "" : evaluation == GestureEvaluation.NoGesture ? "not_attempted" : "attempted"),
                executedId == 0 ? "" : executedId.ToString(Invariant) };
            File.AppendAllText(Path.Combine(directory, "woz-events.csv"), Row(fields), new UTF8Encoding(false));
        }

        void WriteCodingTemplate(MemorabilityProtocol protocol)
        {
            var csv = new StringBuilder("session_id,participant_id,pilot,source,referent_id,learning_index,recall_index,recording_reference,strict_score,relaxed_score,coder_id,notes\n");
            foreach (var block in protocol.blocks)
            for (int referent = 1; referent <= 22; referent++)
                csv.Append(Row(new[] { sessionId, participant, pilot ? "true" : "false", block.source.ToString(), referent.ToString(Invariant),
                    (Array.IndexOf(block.learningOrder, referent) + 1).ToString(Invariant),
                    (Array.IndexOf(block.recallOrder, referent) + 1).ToString(Invariant),
                    protocol.configuration.recordingReference, "", "", "", "" }));
            File.WriteAllText(Path.Combine(directory, "recall-coding.csv"), csv.ToString(), new UTF8Encoding(false));
        }

        static string Row(string[] fields) => string.Join(",", fields.Select(value => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"")) + "\n";
    }
}
