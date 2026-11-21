using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace MotionMind.Study
{
    public static class ResearchStorage
    {
        public static string SafeId(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Participant ID is required.");
            var chars = value.Trim().ToCharArray();
            for (int i = 0; i < chars.Length; i++)
                if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '-' && chars[i] != '_') chars[i] = '_';
            return new string(chars);
        }

        public static string PrepareRoot(string selected)
        {
            string root = Path.GetFullPath(string.IsNullOrWhiteSpace(selected) ?
                Path.Combine(Application.persistentDataPath, "MemorabilitySessions") : selected);
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, "..")) + Path.DirectorySeparatorChar;
            if (root.Equals(project.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase) ||
                root.StartsWith(project, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Research data must be stored outside the Git project.");
            Directory.CreateDirectory(root);
            string probe = Path.Combine(root, ".motionmind_write_test_" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "test"); File.Delete(probe);
            var drive = new DriveInfo(Path.GetPathRoot(root));
            if (drive.IsReady && drive.AvailableFreeSpace < 256L * 1024 * 1024)
                throw new IOException("Research storage has less than 256 MB free.");
            return root;
        }

        public static string Destination(string sessionDirectory, GestureRecordingRecord record, string original)
        {
            string extension = Path.GetExtension(original).ToLowerInvariant();
            if (string.IsNullOrEmpty(extension) || extension.Length > 12 || !System.Text.RegularExpressions.Regex.IsMatch(extension, @"^\.[a-z0-9]+$"))
                throw new InvalidDataException("OBS returned an invalid recording extension.");
            string file = SafeId(record.participantId) + "_" + record.source + "_" + record.phase +
                "_T" + record.trial.ToString("D3") + "_R" + record.referentId + "_A" + record.attemptNumber.ToString("D3") + extension;
            return Path.Combine(sessionDirectory, "Recordings", record.source, record.phase, file);
        }

        // Keep OBS's original. A verified copy is promoted only after its size and hash match.
        public static string CopyVerified(string original, string destination)
        {
            var source = new FileInfo(original);
            if (!source.Exists || source.Length == 0) throw new IOException("OBS recording is missing or empty: " + original);
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            if (File.Exists(destination)) throw new IOException("Recording destination already exists: " + destination);
            string partial = destination + ".partial." + Guid.NewGuid().ToString("N");
            using (var input = File.OpenRead(original))
            using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None)) input.CopyTo(output);
            if (new FileInfo(partial).Length != source.Length) throw new IOException("Recording copy size mismatch; partial copy retained: " + partial);
            using (var sha = SHA256.Create()) {
                byte[] first, second;
                using (var input = File.OpenRead(original)) first = sha.ComputeHash(input);
                using (var input = File.OpenRead(partial)) second = sha.ComputeHash(input);
                if (!StructuralComparisons.StructuralEqualityComparer.Equals(first, second))
                    throw new IOException("Recording copy hash mismatch; partial copy retained: " + partial);
            }
            if (File.Exists(destination)) throw new IOException("Recording destination appeared during copy: " + destination);
            File.Move(partial, destination);
            return destination;
        }
    }

    public sealed class ObsV5Client : IDisposable
    {
        [Serializable] class Packet { public int op; public Data d; }
        [Serializable] class Data {
            public int rpcVersion;
            public Auth authentication;
            public string requestId, eventType;
            public RequestStatus requestStatus;
            public Payload responseData, eventData;
        }
        [Serializable] class Auth { public string challenge, salt; }
        [Serializable] class RequestStatus { public bool result; public string comment; }
        [Serializable] public class Payload { public bool outputActive; public long outputDuration; public string outputPath, recordDirectory; }
        ClientWebSocket socket;
        public bool? LastRecordEventActive { get; private set; }
        public string LastRecordEventPath { get; private set; }
        public int RecordEventSequence { get; private set; }
        public bool Connected => socket != null && socket.State == WebSocketState.Open;
        public static string Authentication(string password, string salt, string challenge)
        {
            using (var sha = SHA256.Create()) {
                string secret = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(password + salt)));
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(secret + challenge)));
            }
        }
        public async Task ConnectAsync(string endpoint, string password)
        {
            Dispose();
            var uri = new Uri(endpoint);
            if (uri.Scheme != "ws" || !uri.IsLoopback) throw new InvalidOperationException("Use a local ws:// OBS WebSocket address.");
            socket = new ClientWebSocket(); socket.Options.AddSubProtocol("obswebsocket.json");
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8))) {
                await socket.ConnectAsync(uri, timeout.Token);
                var hello = JsonUtility.FromJson<Packet>(await ReadAsync(timeout.Token));
                if (hello == null || hello.op != 0 || hello.d == null || hello.d.rpcVersion < 1)
                    throw new InvalidDataException("OBS WebSocket v5 Hello was not received.");
                string auth = "";
                if (hello.d.authentication != null) {
                    if (string.IsNullOrEmpty(password)) throw new InvalidOperationException("OBS WebSocket password is required.");
                    auth = ",\"authentication\":\"" + Authentication(password, hello.d.authentication.salt, hello.d.authentication.challenge) + "\"";
                }
                await SendAsync("{\"op\":1,\"d\":{\"rpcVersion\":1" + auth + "}}", timeout.Token);
                var identified = JsonUtility.FromJson<Packet>(await ReadAsync(timeout.Token));
                if (identified == null || identified.op != 2) throw new InvalidDataException("OBS identification failed; check the password.");
            }
        }
        public async Task<Payload> RequestAsync(string type)
        {
            if (!Connected) throw new IOException("OBS WebSocket disconnected.");
            string id = Guid.NewGuid().ToString("N");
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8))) {
                await SendAsync("{\"op\":6,\"d\":{\"requestType\":\"" + type + "\",\"requestId\":\"" + id + "\"}}", timeout.Token);
                while (true) {
                    var packet = JsonUtility.FromJson<Packet>(await ReadAsync(timeout.Token));
                    if (packet == null || packet.d == null) continue;
                    if (packet.op == 5 && packet.d.eventType == "RecordStateChanged") {
                        LastRecordEventActive = packet.d.eventData != null && packet.d.eventData.outputActive;
                        LastRecordEventPath = packet.d.eventData?.outputPath;
                        RecordEventSequence++;
                    }
                    if (packet.op != 7 || packet.d.requestId != id) continue;
                    if (packet.d.requestStatus == null || !packet.d.requestStatus.result)
                        throw new InvalidOperationException("OBS " + type + " failed: " + packet.d.requestStatus?.comment);
                    return packet.d.responseData ?? new Payload();
                }
            }
        }
        async Task SendAsync(string json, CancellationToken token)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, token);
        }
        async Task<string> ReadAsync(CancellationToken token)
        {
            byte[] buffer = new byte[4096];
            using (var stream = new MemoryStream()) {
                WebSocketReceiveResult result;
                do {
                    result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                    if (result.MessageType == WebSocketMessageType.Close) throw new IOException("OBS closed the WebSocket.");
                    if (result.MessageType != WebSocketMessageType.Text) throw new InvalidDataException("Unexpected OBS WebSocket frame.");
                    stream.Write(buffer, 0, result.Count);
                    if (stream.Length > 1_000_000) throw new InvalidDataException("OBS message exceeds size limit.");
                } while (!result.EndOfMessage);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }
        public void Dispose() { socket?.Dispose(); socket = null; LastRecordEventActive = null; LastRecordEventPath = null; }
    }

    public sealed class ObsGestureRecording : MonoBehaviour
    {
        readonly ObsV5Client client = new ObsV5Client();
        readonly Dictionary<string,int> attempts = new Dictionary<string,int>();
        MemorabilitySessionLog log;
        MemorabilityProtocol protocol;
        MemorabilityStudyController owner;
        GestureRecordingRecord current;
        double startedAt, lastDuration, lastCheck;
        int observedRecordEvent;
        bool loggingFailed;
        bool repeatApproved;
        public sealed class AnalysisClipInput
        {
            public string recordingId, localPath, validity;
            public double durationSeconds;
        }
        // Intentionally omits requested referent, correctness, and identifying filename metadata from any future request payload.
        public AnalysisClipInput LastAnalysisClip => LastFinalized == null || LastSavedFile == null ? null :
            new AnalysisClipInput { recordingId = LastFinalized.recordingId, localPath = LastSavedFile,
                validity = LastFinalized.validity, durationSeconds = LastFinalized.durationSeconds };
        public string Endpoint = "ws://127.0.0.1:4455";
        public string ConnectionStatus { get; private set; } = "Disconnected";
        public string RecordingStatus { get; private set; } = "Idle";
        public string Error { get; private set; }
        public string LastSavedFile { get; private set; }
        public string RecordingFolder => LastSavedFile == null ? (log == null ? null : Path.Combine(log.directory, "Recordings")) : Path.GetDirectoryName(LastSavedFile);
        public GestureRecordingRecord LastFinalized { get; private set; } // Future local analysis input; no API request here.
        readonly List<GestureRecordingRecord> savedAttempts = new List<GestureRecordingRecord>();
        public IReadOnlyList<GestureRecordingRecord> CurrentTrialSavedAttempts => savedAttempts.FindAll(r => SameTrial(r) && r.status == "saved" && r.validity != "invalid");
        public bool Busy { get; private set; }
        public bool Active { get; private set; }
        public bool Uncertain { get; private set; }
        public bool NeedsResolution { get; private set; }
        public bool BlocksTrial => Busy || Active || Uncertain || NeedsResolution || loggingFailed;
        public double Duration => Active ? Math.Max(0, Time.realtimeSinceStartupAsDouble - startedAt) : lastDuration;
        public int CurrentAttemptNumber => current?.attemptNumber ?? NextAttemptNumber;
        public int NextAttemptNumber {
            get {
                if (protocol == null || !protocol.HasTrial) return 1;
                attempts.TryGetValue(Key(), out int count); return count + 1;
            }
        }
        public bool CanStart => protocol != null && owner != null && !owner.ResponseRecorded && !owner.AnimationPending && !loggingFailed &&
            protocol.configuration.recordGestures && protocol.CanRecordResponse &&
            !protocol.Paused && client.Connected && !BlocksTrial &&
            (LastFinalized == null || !SameTrial(LastFinalized) || repeatApproved);
        public bool CanStop => !Busy && client.Connected && current != null && (Active || Uncertain);
        public bool CanRetry => !Busy && !Active && !Uncertain && (current != null || SameTrial(LastFinalized));
        public bool CanFlagInvalid => !Busy && !Active && !Uncertain && (current != null || SameTrial(LastFinalized));
        string Key() => protocol.BlockIndex + "/" + protocol.Source + "/" + protocol.Phase + "/" + protocol.TrialIndex;
        bool SameTrial(GestureRecordingRecord record) => record != null && protocol != null && protocol.HasTrial &&
            record.block == protocol.BlockIndex + 1 && record.source == protocol.Source.ToString() &&
            record.phase == protocol.Phase.ToString() && record.trial == protocol.TrialIndex + 1;
        static string Utc() => DateTime.UtcNow.ToString("O");
        static string Failure(Task task) => task.IsCanceled ? "OBS request timed out." : task.IsFaulted ? task.Exception.GetBaseException().Message : null;

        public void BeginSession(MemorabilitySessionLog sessionLog, MemorabilityProtocol sessionProtocol, MemorabilityStudyController controller)
        {
            log = sessionLog; protocol = sessionProtocol; owner = controller;
            foreach (var source in new[] { "UD", "ED", "XD" })
            foreach (var phase in new[] { "Training", "Reinforcement", "Recall" })
                Directory.CreateDirectory(Path.Combine(log.directory, "Recordings", source, phase));
        }
        void Write(string eventName)
        {
            if (log == null || current == null) return;
            try {
                log.AppendRecording(eventName, current);
                log.Append("obs_" + eventName, protocol, Time.realtimeSinceStartupAsDouble, current.recordingId);
            } catch (Exception error) {
                loggingFailed = true; Error = "Recording metadata could not be saved: " + error.Message;
                Debug.LogError(Error);
            }
        }
        void Update()
        {
            if (log == null || Busy) return;
            if (client.RecordEventSequence != observedRecordEvent) {
                observedRecordEvent = client.RecordEventSequence;
                if (current != null) Write("record_state_changed");
                if (Active && client.LastRecordEventActive == false) {
                    Active = false; Uncertain = true;
                    RecordingStatus = "OBS reported a stop; verifying saved file path";
                }
            }
            if (Active && !client.Connected) { Active = false; Uncertain = true; RecordingStatus = "Connection lost; recording state unknown"; Error = RecordingStatus; Write("connection_lost"); }
            if (client.Connected && Time.realtimeSinceStartupAsDouble - lastCheck > 3) StartCoroutine(CheckStatus());
        }
        public void Connect(string password) { if (!Busy && !client.Connected) StartCoroutine(ConnectRoutine(password)); }
        IEnumerator ConnectRoutine(string password)
        {
            Busy = true; Error = null; ConnectionStatus = "Connecting";
            var task = client.ConnectAsync(Endpoint, password);
            while (!task.IsCompleted) yield return null;
            string error = Failure(task);
            if (error == null) {
                var status = client.RequestAsync("GetRecordStatus");
                while (!status.IsCompleted) yield return null;
                error = Failure(status);
                if (error == null) {
                    ConnectionStatus = "Connected";
                    Active = status.Result.outputActive && current != null;
                    if (Active) startedAt = Time.realtimeSinceStartupAsDouble - status.Result.outputDuration / 1000.0;
                    Uncertain = status.Result.outputActive && current == null;
                    if (!status.Result.outputActive && current != null) {
                        current.status = "stopped_without_path"; current.error = "Stopped during disconnection; find OBS output manually.";
                        current.stoppedUtc = Utc(); Write("stopped_without_path"); Uncertain = false; NeedsResolution = true;
                    }
                    RecordingStatus = NeedsResolution ? "Stopped during disconnection; resolve attempt" :
                        status.Result.outputActive ? (current == null ? "OBS recording outside study" : "Recording") : "Idle";
                }
            }
            if (error != null) { client.Dispose(); ConnectionStatus = "Disconnected"; Error = error; if (current != null) Uncertain = true; }
            Busy = false; lastCheck = Time.realtimeSinceStartupAsDouble;
        }
        public void Disconnect()
        {
            if (Busy || Active || Uncertain) return;
            client.Dispose(); ConnectionStatus = "Disconnected";
        }
        public void StartRecording()
        {
            if (CanStart) StartCoroutine(StartRoutine());
        }
        IEnumerator StartRoutine()
        {
            Busy = true; Error = null; RecordingStatus = "Starting";
            var before = client.RequestAsync("GetRecordStatus");
            while (!before.IsCompleted) yield return null;
            string error = Failure(before);
            if (error == null && before.Result.outputActive) error = "OBS is already recording outside this study.";
            if (error != null) {
                Error = error; RecordingStatus = before.IsCompleted && !before.IsFaulted && !before.IsCanceled && before.Result.outputActive ?
                    "OBS recording outside study" : "Start failed";
                if (RecordingStatus == "OBS recording outside study") Uncertain = true;
                Busy = false; yield break;
            }
            string key = Key(); int number = NextAttemptNumber; attempts[key] = number;
            repeatApproved = false;
            current = new GestureRecordingRecord {
                recordingId = Guid.NewGuid().ToString("N"), attemptId = Guid.NewGuid().ToString("N"),
                participantId = protocol.configuration.participantId, sessionId = log.sessionId,
                runId = protocol.configuration.runId, condition = protocol.configuration.condition,
                source = protocol.Source.ToString(), phase = protocol.Phase.ToString(), block = protocol.BlockIndex + 1,
                trial = protocol.TrialIndex + 1, referentId = protocol.ReferentId, attemptNumber = number,
                startRequestedUtc = Utc(), status = "start_requested"
            };
            Write("start_requested");
            if (loggingFailed) { current = null; Busy = false; yield break; }
            var start = client.RequestAsync("StartRecord");
            while (!start.IsCompleted) yield return null;
            error = Failure(start);
            if (error == null) {
                var status = client.RequestAsync("GetRecordStatus");
                while (!status.IsCompleted) yield return null;
                error = Failure(status);
                if (error == null && !status.Result.outputActive) error = "OBS did not confirm recording started.";
            }
            if (error == null) {
                Active = true; startedAt = Time.realtimeSinceStartupAsDouble;
                current.startedUtc = Utc(); current.status = "recording"; RecordingStatus = "Recording"; Write("started");
            } else {
                Error = error; Uncertain = true; RecordingStatus = "Start unconfirmed";
                current.status = "start_unconfirmed"; current.error = error; Write("start_failed");
            }
            Busy = false; lastCheck = Time.realtimeSinceStartupAsDouble;
        }
        public void StopAndSave() { if (CanStop) StartCoroutine(StopRoutine()); }
        IEnumerator StopRoutine()
        {
            Busy = true; Error = null; RecordingStatus = "Saving";
            current.stopRequestedUtc = Utc(); current.status = "stop_requested"; Write("stop_requested");
            var stop = client.RequestAsync("StopRecord");
            while (!stop.IsCompleted) yield return null;
            string error = Failure(stop);
            string original = error == null ? stop.Result.outputPath : null;
            if (error == null) {
                var status = client.RequestAsync("GetRecordStatus");
                while (!status.IsCompleted) yield return null;
                error = Failure(status);
                if (error == null && status.Result.outputActive) error = "OBS still reports recording active.";
            }
            if (error == null) {
                Active = Uncertain = false; current.stoppedUtc = Utc();
                current.originalObsPath = original; current.durationSeconds = Math.Max(0, Time.realtimeSinceStartupAsDouble - startedAt);
                lastDuration = current.durationSeconds;
                if (string.IsNullOrEmpty(original)) error = "OBS did not return an output path.";
            }
            if (error == null) {
                // OBS may take a moment to expose the finalized file after StopRecord returns.
                double deadline = Time.realtimeSinceStartupAsDouble + 5;
                while ((!File.Exists(original) || new FileInfo(original).Length == 0) && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
                if (!File.Exists(original) || new FileInfo(original).Length == 0) error = "OBS file missing or empty: " + original;
            }
            if (error == null) {
                string destination = null;
                try { destination = ResearchStorage.Destination(log.directory, current, original); }
                catch (Exception exception) { error = exception.Message; }
                if (error == null) {
                    var copy = Task.Run(() => ResearchStorage.CopyVerified(original, destination));
                    while (!copy.IsCompleted) yield return null;
                    error = Failure(copy);
                    if (error == null) {
                        current.fileSize = new FileInfo(copy.Result).Length;
                        current.relativePath = Path.Combine("Recordings", current.source, current.phase, Path.GetFileName(copy.Result));
                        current.status = "saved"; LastSavedFile = copy.Result; LastFinalized = current; savedAttempts.Add(current);
                        Write("saved");
                        if (loggingFailed) { RecordingStatus = "File saved; metadata write failed"; NeedsResolution = true; }
                        else { RecordingStatus = "Saved"; current = null; }
                    }
                }
            }
            if (error != null) {
                Error = error; current.status = Active || Uncertain ? "stop_unconfirmed" : "save_failed";
                current.error = error; RecordingStatus = current.status; Write("failed");
                if (!Active && !Uncertain) NeedsResolution = true;
            }
            Busy = false; lastCheck = Time.realtimeSinceStartupAsDouble;
        }
        IEnumerator CheckStatus()
        {
            Busy = true;
            var status = client.RequestAsync("GetRecordStatus");
            while (!status.IsCompleted) yield return null;
            string error = Failure(status);
            if (error != null) {
                client.Dispose(); ConnectionStatus = "Disconnected"; Error = error;
                if (current != null) { Active = false; Uncertain = true; current.status = "connection_lost"; Write("connection_lost"); }
            } else if (current != null && !status.Result.outputActive && (Active || Uncertain)) {
                Active = Uncertain = false; current.status = "stopped_without_path";
                current.stoppedUtc = Utc(); NeedsResolution = true;
                current.error = "OBS stopped externally; recover original output manually.";
                RecordingStatus = current.status; Write("unexpected_stop");
            } else if (current == null && status.Result.outputActive) {
                Uncertain = true; RecordingStatus = "OBS recording outside study";
            } else if (current == null) Uncertain = false;
            Busy = false; lastCheck = Time.realtimeSinceStartupAsDouble;
        }
        public void RecordAnotherAttempt()
        {
            if (!CanRetry) return;
            if (current != null) { current.status = "retry_requested"; Write("retry_requested"); current = null; }
            NeedsResolution = false; repeatApproved = true; Error = null;
            RecordingStatus = "Ready for another attempt";
        }
        public void FlagInvalid(string reason)
        {
            if (!CanFlagInvalid) return;
            var target = current ?? LastFinalized;
            target.validity = "invalid"; target.error = reason;
            try { log.AppendRecording("invalidated", target); }
            catch (Exception error) { loggingFailed = true; Error = "Recording invalidation could not be saved: " + error.Message; return; }
            if (target == current) current = null;
            NeedsResolution = false;
            RecordingStatus = "Invalid recording flagged";
        }
        public IEnumerator StopForAbort(Action done)
        {
            while (Busy) yield return null;
            if (CanStop) {
                StopAndSave();
                while (Busy) yield return null;
            }
            if (current != null) { current.status = "abort_unconfirmed"; current.error = "Check OBS and original output manually."; Write("abort_unconfirmed"); }
            done();
        }
        void OnDestroy()
        {
            if (current != null) {
                current.status = "interrupted"; current.error = "Unity exited; check OBS and original output manually.";
                try { Write("interrupted"); } catch (Exception error) { Debug.LogError(error); }
            }
            client.Dispose();
        }
    }
}
