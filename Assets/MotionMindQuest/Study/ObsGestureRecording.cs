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

        public static string GestureDirectory(string participantDirectory, BlockSchedule block, int referentId)
        {
            if (block?.learningOrder == null) throw new ArgumentException("A block learning order is required.", nameof(block));
            int position = Array.IndexOf(block.learningOrder, referentId);
            if (position < 0) throw new ArgumentOutOfRangeException(nameof(referentId), "The gesture is not in this block's learning order.");
            return Path.Combine(participantDirectory, block.Label,
                (position + 1).ToString("D2") + " - " + StudyReferents.DisplayPrompt(referentId));
        }

        public static void PrepareGestureDirectories(string participantDirectory, BlockSchedule[] blocks)
        {
            if (blocks == null) throw new ArgumentNullException(nameof(blocks));
            foreach (var block in blocks) {
                string blockDirectory = Path.Combine(participantDirectory, block.Label);
                var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (int referentId in block.learningOrder)
                    expected.Add(Path.GetFileName(GestureDirectory(participantDirectory, block, referentId)));
                if (expected.Count != StudyReferents.Prompts.Length)
                    throw new InvalidOperationException("Each block must contain 22 distinct gestures.");
                if (Directory.Exists(blockDirectory))
                    foreach (string existing in Directory.GetDirectories(blockDirectory))
                        if (!expected.Contains(Path.GetFileName(existing)))
                            throw new InvalidOperationException("Participant " + Path.GetFileName(participantDirectory) +
                                " already has a different gesture order or folder layout in " + block.Label +
                                ". Preserve the existing recordings and use a new participant ID for this session.");
            }
            foreach (var block in blocks)
                foreach (int referentId in block.learningOrder)
                    Directory.CreateDirectory(GestureDirectory(participantDirectory, block, referentId));
        }

        public static string Destination(string sessionDirectory, GestureRecordingRecord record, string original,
            string participantDirectory = null, BlockSchedule block = null)
        {
            string extension = Path.GetExtension(original).ToLowerInvariant();
            if (string.IsNullOrEmpty(extension) || extension.Length > 12 || !System.Text.RegularExpressions.Regex.IsMatch(extension, @"^\.[a-z0-9]+$"))
                throw new InvalidDataException("OBS returned an invalid recording extension.");
            if (participantDirectory != null) {
                string clip = record.phase + "_T" + record.trial.ToString("D3") + "_A" +
                    record.attemptNumber.ToString("D3") + "_" + record.attemptId + extension;
                return Path.Combine(GestureDirectory(participantDirectory, block, record.referentId), clip);
            }
            string file = SafeId(record.participantId) + "_" + record.source + "_" + record.phase +
                "_T" + record.trial.ToString("D3") + "_R" + record.referentId + "_A" + record.attemptNumber.ToString("D3") + extension;
            return Path.Combine(sessionDirectory, "Recordings", record.source, record.phase, file);
        }

        // Keep OBS's original. A verified copy is promoted only after its size and hash match.
        public static string CopyVerified(string original, string destination)
        {
            using (var source = File.OpenRead(original)) return CopyVerified(source, destination);
        }

        internal static string CopyVerified(FileStream source, string destination)
        {
            if (source.Length == 0) throw new IOException("OBS recording is empty: " + source.Name);
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            if (File.Exists(destination)) throw new IOException("Recording destination already exists: " + destination);
            string partial = destination + ".partial." + Guid.NewGuid().ToString("N");
            using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None)) source.CopyTo(output);
            if (new FileInfo(partial).Length != source.Length) throw new IOException("Recording copy size mismatch; partial copy retained: " + partial);
            using (var sha = SHA256.Create()) {
                source.Position = 0;
                byte[] first = sha.ComputeHash(source), second;
                using (var input = File.OpenRead(partial)) second = sha.ComputeHash(input);
                if (!StructuralComparisons.StructuralEqualityComparer.Equals(first, second))
                    throw new IOException("Recording copy hash mismatch; partial copy retained: " + partial);
            }
            if (File.Exists(destination)) throw new IOException("Recording destination appeared during copy: " + destination);
            File.Move(partial, destination);
            return destination;
        }
    }

    public sealed class ObsAuthenticationException : IOException
    {
        public ObsAuthenticationException() : base("Check the OBS WebSocket password in Advanced Settings.") { }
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
        [Serializable] public class SceneItem
        {
            public bool sceneItemEnabled;
            public string inputKind;
        }
        [Serializable] class SceneRequest { public string sceneName; }
        [Serializable] public class Payload
        {
            public bool outputActive;
            public long outputDuration;
            public string outputPath, recordDirectory, outputState, currentProgramSceneName;
            public SceneItem[] sceneItems;
        }
        ClientWebSocket socket;
        public int StopSequence { get; private set; }
        public int SceneSequence { get; private set; }
        public Task<Payload> SceneItemsAsync(string sceneName) =>
            RequestAsync("GetSceneItemList", JsonUtility.ToJson(new SceneRequest { sceneName = sceneName }));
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
                    if (string.IsNullOrEmpty(password)) throw new ObsAuthenticationException();
                    auth = ",\"authentication\":\"" + Authentication(password, hello.d.authentication.salt, hello.d.authentication.challenge) + "\"";
                }
                await SendAsync("{\"op\":1,\"d\":{\"rpcVersion\":1,\"eventSubscriptions\":68" + auth + "}}", timeout.Token);
                var identified = JsonUtility.FromJson<Packet>(await ReadAsync(timeout.Token));
                if (identified == null || identified.op != 2) throw new InvalidDataException("OBS identification failed; check the password.");
            }
        }
        public async Task<Payload> RequestAsync(string type, string requestData = null)
        {
            if (!Connected) throw new IOException("OBS WebSocket disconnected.");
            string id = Guid.NewGuid().ToString("N");
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8))) {
                await SendAsync("{\"op\":6,\"d\":{\"requestType\":\"" + type + "\",\"requestId\":\"" + id + "\"" +
                    (requestData == null ? "" : ",\"requestData\":" + requestData) + "}}", timeout.Token);
                while (true) {
                    var packet = JsonUtility.FromJson<Packet>(await ReadAsync(timeout.Token));
                    if (packet == null || packet.d == null) continue;
                    if (packet.op == 5 && packet.d.eventType == "RecordStateChanged") {
                        string state = packet.d.eventData?.outputState;
                        if (state == "OBS_WEBSOCKET_OUTPUT_STOPPING" || state == "OBS_WEBSOCKET_OUTPUT_STOPPED")
                            StopSequence++;
                    }
                    if (packet.op == 5 && packet.d.eventType == "CurrentProgramSceneChanged") SceneSequence++;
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
                    if (result.MessageType == WebSocketMessageType.Close) {
                        if ((int?)result.CloseStatus == 4009) throw new ObsAuthenticationException();
                        throw new IOException("OBS closed the WebSocket.");
                    }
                    if (result.MessageType != WebSocketMessageType.Text) throw new InvalidDataException("Unexpected OBS WebSocket frame.");
                    stream.Write(buffer, 0, result.Count);
                    if (stream.Length > 1_000_000) throw new InvalidDataException("OBS message exceeds size limit.");
                } while (!result.EndOfMessage);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }
        public void Dispose() { socket?.Dispose(); socket = null; }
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
        int ownedStopSequence, checkedSceneSequence, testSceneSequence, failures;
        double nextConnect;
        bool connectionEnabled, authenticationFailed, checking, ownsRecording, externalRecording, testRecording;
        [NonSerialized] string password;
        public string ConnectionDetails { get; private set; }
        public string SceneWarning { get; private set; }
        public string LastTestFile { get; private set; }
        public bool FootageVerified { get; private set; }
        public bool CanVerifyFootage => client.Connected && LastTestFile != null && !Busy && !checking;
        public void ConfirmFootage() { if (CanVerifyFootage) FootageVerified = true; }
        public bool CanConnect => !Busy && !checking;
        public bool ShowTestStatus { get; private set; }
        public bool CanStartTest => current == null && client.Connected && !checking && !BlocksTrial;
        public bool CanStopTest => testRecording && CanStopOutput;
        public void StartTest() { if (CanStartTest) StartCoroutine(StartRoutine(true)); }
        public void StopTest() { if (CanStopTest) StartCoroutine(StopRoutine(true)); }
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
        public const string DefaultEndpoint = "ws://127.0.0.1:4455";
        public string Endpoint { get; private set; } = DefaultEndpoint;
        public string ConnectionStatus { get; private set; } = "Disconnected";
        public string RecordingStatus { get; private set; } = "Disconnected";
        public string Error { get; private set; }
        public string LastSavedFile { get; private set; }
        public string RecordingFolder {
            get {
                if (log?.participantRecordingDirectory != null && protocol.HasTrial)
                    return ResearchStorage.GestureDirectory(log.participantRecordingDirectory,
                        protocol.blocks[protocol.BlockIndex], protocol.ReferentId);
                return LastSavedFile == null ? (log == null ? null : Path.Combine(log.directory, "Recordings")) : Path.GetDirectoryName(LastSavedFile);
            }
        }
        public GestureRecordingRecord LastFinalized { get; private set; } // Future local analysis input; no API request here.
        readonly List<GestureRecordingRecord> savedAttempts = new List<GestureRecordingRecord>();
        public IReadOnlyList<GestureRecordingRecord> CurrentTrialSavedAttempts => savedAttempts.FindAll(r => SameTrial(r) && r.status == "saved" && r.validity != "invalid");
        public bool Busy { get; private set; }
        public bool Active { get; private set; }
        public bool Uncertain { get; private set; }
        public bool NeedsResolution { get; private set; }
        public bool BlocksTrial => Busy || Active || Uncertain || externalRecording || NeedsResolution || loggingFailed;
        public double Duration => Active ? Math.Max(0, Time.realtimeSinceStartupAsDouble - startedAt) : lastDuration;
        public int CurrentAttemptNumber => current?.attemptNumber ?? NextAttemptNumber;
        public int NextAttemptNumber {
            get {
                if (protocol == null || !protocol.HasTrial) return 1;
                attempts.TryGetValue(Key(), out int count); return count + 1;
            }
        }
        bool AwaitingAttempt => protocol != null && owner != null && !owner.ResponseRecorded && !owner.AnimationPending &&
            protocol.configuration.recordGestures && protocol.CanRecordResponse && !BlocksTrial &&
            (LastFinalized == null || !SameTrial(LastFinalized) || repeatApproved);
        public bool AwaitingAutomaticAttempt => AwaitingAttempt && (!owner.CanChooseObjectResponse || repeatApproved);
        public bool CanStart => AwaitingAttempt && client.Connected && FootageVerified && !checking;
        bool CanStopOutput => !Busy && !checking && client.Connected && Active && ownsRecording;
        public bool CanStop => current != null && CanStopOutput;
        public bool CanRetrySave => !Busy && !Active && !Uncertain && !loggingFailed && NeedsResolution &&
            current?.status == "save_failed" && !string.IsNullOrEmpty(current.originalObsPath);
        public bool CanRetry => !Busy && !Active && !Uncertain && (current != null || SameTrial(LastFinalized));
        public bool CanFlagInvalid => !Busy && !Active && !Uncertain && (current != null || SameTrial(LastFinalized));
        string Key() => protocol.BlockIndex + "/" + protocol.Source + "/" + protocol.Phase + "/" + protocol.TrialIndex;
        bool SameTrial(GestureRecordingRecord record) => record != null && protocol != null && protocol.HasTrial &&
            record.block == protocol.BlockIndex + 1 && record.source == protocol.Source.ToString() &&
            record.phase == protocol.Phase.ToString() && record.trial == protocol.TrialIndex + 1;
        static string Utc() => DateTime.UtcNow.ToString("O");
        void Timing(string flag, string value = "", GestureRecordingRecord record = null)
        {
            if (log == null || protocol == null) return;
            try { log.Timing(flag, "obs", protocol, value, record ?? current); }
            catch (Exception error) {
                loggingFailed = true;
                Error = "Recording timing metadata could not be saved: " + error.Message;
                Debug.LogError(Error);
            }
        }
        static string Failure(Task task) => task.IsCanceled ? "OBS request timed out." : task.IsFaulted ? task.Exception.GetBaseException().Message : null;

        public void BeginSession(MemorabilitySessionLog sessionLog, MemorabilityProtocol sessionProtocol, MemorabilityStudyController controller)
        {
            log = sessionLog; protocol = sessionProtocol; owner = controller;
            if (log.participantRecordingDirectory != null) return;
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
            if (!connectionEnabled || Busy || checking) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (client.Connected) {
                if (now - lastCheck > 3) StartCoroutine(CheckStatus());
            } else if (!authenticationFailed && now >= nextConnect) {
                StartCoroutine(ConnectRoutine());
            }
        }

        public void Connect(string endpoint, string savedPassword)
        {
            if (!CanConnect) return;
            if (client.Connected && (Active || Uncertain)) LoseConnection("Connection restarted by the researcher.");
            if (Endpoint != endpoint || password != savedPassword) {
                FootageVerified = false;
                LastTestFile = null;
            }
            Endpoint = endpoint;
            password = savedPassword;
            connectionEnabled = true;
            authenticationFailed = false;
            failures = 0;
            StartCoroutine(ConnectRoutine());
        }

        static bool ObsRunning()
        {
            foreach (string name in new[] { "obs64", "obs32" }) {
                var processes = System.Diagnostics.Process.GetProcessesByName(name);
                foreach (var process in processes) process.Dispose();
                if (processes.Length > 0) return true;
            }
            return false;
        }

        IEnumerator ConnectRoutine()
        {
            checking = true;
            ConnectionStatus = "Connecting";
            var processCheck = Task.Run(ObsRunning);
            var task = client.ConnectAsync(Endpoint, password);
            while (!task.IsCompleted || !processCheck.IsCompleted) yield return null;
            Task result = task;
            if (Failure(task) == null) {
                var status = client.RequestAsync("GetRecordStatus");
                while (!status.IsCompleted) yield return null;
                result = status;
                if (Failure(status) == null) {
                    ConnectionStatus = "Connected";
                    ConnectionDetails = null;
                    failures = 0;
                    Reconcile(status.Result);
                    yield return CheckScene();
                }
            }
            string error = Failure(result);
            if (error == null && !client.Connected) error = "OBS disconnected during scene inspection.";
            if (error != null) {
                authenticationFailed = result.Exception?.GetBaseException() is ObsAuthenticationException;
                LoseConnection(error);
                if (authenticationFailed) ConnectionStatus = "Authentication Failed";
                else if (processCheck.Status == TaskStatus.RanToCompletion && !processCheck.Result)
                    ConnectionStatus = "OBS Not Running";
            }
            checking = false;
            lastCheck = Time.realtimeSinceStartupAsDouble;
        }

        void LoseConnection(string details)
        {
            client.Dispose();
            ConnectionStatus = "Disconnected";
            ConnectionDetails = details;
            nextConnect = Time.realtimeSinceStartupAsDouble + Math.Min(30, 2 << Math.Min(failures++, 4));
            if (Active || Uncertain) {
                Active = ownsRecording = false;
                Uncertain = true;
                RecordingStatus = "Connection lost. Wait for OBS to reconnect before resolving this recording.";
                if (current != null && current.status != "connection_lost") {
                    current.status = "connection_lost";
                    Write("connection_lost");
                    Timing("recording_failed", "connection_lost");
                }
            }
        }

        void Reconcile(ObsV5Client.Payload status)
        {
            externalRecording = false;
            if (ownsRecording && (!status.outputActive || ownedStopSequence != client.StopSequence)) {
                Active = ownsRecording = false;
                Uncertain = true;
            }
            if (ownsRecording) return;
            externalRecording = status.outputActive;
            if (Uncertain && status.outputActive) {
                RecordingStatus = "OBS is recording, but ownership is uncertain. Check and stop it directly in OBS if appropriate.";
            } else if (Uncertain) {
                Uncertain = false;
                testRecording = false;
                RecordingStatus = "Recording Failed. Check the original OBS file.";
                if (current != null && !NeedsResolution) {
                    current.status = "stopped_without_path";
                    current.error = "Recording continuity could not be verified. Check the original OBS output.";
                    current.stoppedUtc = Utc();
                    NeedsResolution = true;
                    Write("stopped_without_path");
                }
            } else if (externalRecording) {
                RecordingStatus = "OBS recording outside study";
            } else if (RecordingStatus == "OBS recording outside study" || RecordingStatus == "Disconnected") {
                RecordingStatus = "Ready to Record";
            }
        }

        string programScene;
        IEnumerator CheckScene()
        {
            int sequence = client.SceneSequence;
            var scene = client.RequestAsync("GetCurrentProgramScene");
            while (!scene.IsCompleted) yield return null;
            if (Failure(scene) == null && !string.IsNullOrEmpty(scene.Result.currentProgramSceneName)) {
                string name = scene.Result.currentProgramSceneName;
                if (programScene != null && programScene != name) {
                    FootageVerified = false;
                    LastTestFile = null;
                }
                programScene = name;
                var items = client.SceneItemsAsync(name);
                while (!items.IsCompleted) yield return null;
                if (Failure(items) == null && items.Result.sceneItems != null) {
                    bool capture = Array.Exists(items.Result.sceneItems, item => item != null && item.sceneItemEnabled &&
                        (item.inputKind == "dshow_input" || item.inputKind == "window_capture" ||
                         item.inputKind == "monitor_capture" || item.inputKind == "game_capture"));
                    SceneWarning = capture ? null : "No enabled capture source was detected in the OBS program scene. Check nested or custom sources in OBS.";
                    checkedSceneSequence = sequence;
                    yield break;
                }
            }
            SceneWarning = "The OBS program scene could not be inspected. Check its video sources in OBS.";
            checkedSceneSequence = sequence;
        }

        public void StartRecording()
        {
            if (CanStart) StartCoroutine(StartRoutine());
        }
        IEnumerator StartRoutine(bool test = false)
        {
            ShowTestStatus = test;
            Busy = true; Error = null; RecordingStatus = "Starting Recording";
            var before = client.RequestAsync("GetRecordStatus");
            while (!before.IsCompleted) yield return null;
            string error = Failure(before);
            if (error != null) {
                Error = error;
                RecordingStatus = "Recording Failed";
                if (!test) Timing("recording_failed", error);
                LoseConnection(error);
                Busy = false;
                yield break;
            }
            if (before.Result.outputActive) {
                Reconcile(before.Result);
                Busy = false;
                yield break;
            }
            if (checkedSceneSequence != client.SceneSequence) {
                FootageVerified = false;
                LastTestFile = null;
                yield return CheckScene();
                if (!test) {
                    RecordingStatus = "OBS scene changed. Verify a new test recording.";
                    Busy = false;
                    yield break;
                }
            }
            int stopSequence = client.StopSequence;
            if (!test) {
                string key = Key(); int number = NextAttemptNumber; attempts[key] = number;
                repeatApproved = false;
                current = new GestureRecordingRecord {
                    recordingId = Guid.NewGuid().ToString("N"), attemptId = Guid.NewGuid().ToString("N"),
                    participantId = protocol.configuration.participantId, sessionId = log.sessionId,
                    runId = protocol.configuration.runId, condition = protocol.RecordingCondition,
                    source = protocol.Source.ToString(), phase = protocol.Phase.ToString(), block = protocol.BlockIndex + 1,
                    trial = protocol.TrialIndex + 1, referentId = protocol.ReferentId, attemptNumber = number,
                    startRequestedUtc = Utc(), status = "start_requested"
                };
                Write("start_requested");
                Timing("obs_recording_requested");
                if (loggingFailed) { current = null; Busy = false; yield break; }
            } else {
                LastTestFile = null;
                FootageVerified = false;
            }
            testSceneSequence = client.SceneSequence;
            var start = client.RequestAsync("StartRecord");
            while (!start.IsCompleted) yield return null;
            error = Failure(start);
            if (error == null) {
                // OBS can acknowledge StartRecord before the output becomes active.
                double deadline = Time.realtimeSinceStartupAsDouble + 5;
                while (true) {
                    var status = client.RequestAsync("GetRecordStatus");
                    while (!status.IsCompleted) yield return null;
                    error = Failure(status);
                    if (error != null) break;
                    if (client.StopSequence != stopSequence) {
                        error = "OBS reported a stop before recording startup was confirmed.";
                        break;
                    }
                    if (status.Result.outputActive) break;
                    if (Time.realtimeSinceStartupAsDouble >= deadline) {
                        error = "OBS did not confirm recording startup in time.";
                        break;
                    }
                    yield return new WaitForSecondsRealtime(0.2f);
                }
            }
            if (error == null) {
                Active = ownsRecording = true;
                ownedStopSequence = stopSequence;
                testRecording = test;
                startedAt = Time.realtimeSinceStartupAsDouble;
                RecordingStatus = "Recording in Progress";
                if (current != null) { current.startedUtc = Utc(); current.status = "recording"; Write("started"); }
                if (!test) Timing("obs_recording_active");
            } else {
                Error = error; Uncertain = true; RecordingStatus = "Recording Failed. Start could not be confirmed.";
                if (current != null) { current.status = "start_unconfirmed"; current.error = error; Write("start_failed"); }
                if (!test) Timing("recording_failed", error);
                LoseConnection(error);
            }
            Busy = false; lastCheck = Time.realtimeSinceStartupAsDouble;
        }
        public void StopAndSave() { if (CanStop) StartCoroutine(StopRoutine()); }
        IEnumerator StopRoutine(bool test = false)
        {
            Busy = true; Error = null;
            var before = client.RequestAsync("GetRecordStatus");
            while (!before.IsCompleted) yield return null;
            string error = Failure(before);
            if (error != null) LoseConnection(error);
            else Reconcile(before.Result);
            if (!ownsRecording) { Busy = false; yield break; }

            RecordingStatus = "Saving Recording";
            if (current != null) {
                current.stopRequestedUtc = Utc(); current.status = "stop_requested"; Write("stop_requested");
                Timing("obs_recording_stop_requested");
            }
            var stop = client.RequestAsync("StopRecord");
            while (!stop.IsCompleted) yield return null;
            error = Failure(stop);
            string original = error == null ? stop.Result.outputPath : null;
            if (error != null) {
                Error = error;
                if (!test) Timing("recording_failed", error);
                LoseConnection(error);
                Busy = false;
                yield break;
            }

            Active = Uncertain = ownsRecording = testRecording = false;
            lastDuration = Math.Max(0, Time.realtimeSinceStartupAsDouble - startedAt);
            if (current != null) {
                current.stoppedUtc = Utc();
                current.originalObsPath = original;
                current.durationSeconds = lastDuration;
                Timing("obs_recording_stopped");
            }

            yield return SaveOutput(original, test);
        }

        public void RetrySave()
        {
            if (!CanRetrySave) return;
            Timing("recording_retry_save_requested");
            Busy = true;
            Error = null;
            RecordingStatus = "Saving Recording";
            StartCoroutine(SaveOutput(current.originalObsPath, false));
        }

        IEnumerator SaveOutput(string original, bool test)
        {
            string destination = null;
            string error = null;
            try {
                if (string.IsNullOrEmpty(original)) throw new IOException("OBS did not return an output path.");
                if (!test) destination = ResearchStorage.Destination(log.directory, current, original,
                    log.participantRecordingDirectory, protocol.blocks[current.block - 1]);
            } catch (Exception exception) { error = exception.Message; }
            if (error == null) {
                var save = Task.Run(() => VerifyOutput(original, destination));
                while (!save.IsCompleted) yield return null;
                error = Failure(save);
                if (error == null && test) {
                    if (testSceneSequence == client.SceneSequence) {
                        LastTestFile = original;
                        RecordingStatus = "Test recording saved";
                    } else {
                        RecordingStatus = "OBS changed scenes during the test. Record a new sample.";
                    }
                } else if (error == null) {
                    current.fileSize = save.Result;
                    current.relativePath = Path.GetRelativePath(log.directory, destination);
                    current.status = "saved";
                    current.error = null;
                    Write("saved");
                    Timing("recording_saved", "verified", current);
                    if (loggingFailed) { RecordingStatus = "Recording Failed. File copied, but metadata write failed."; NeedsResolution = true; }
                    else {
                        LastSavedFile = destination;
                        LastFinalized = current;
                        savedAttempts.Add(current);
                        RecordingStatus = "Recording Saved";
                        NeedsResolution = false;
                        current = null;
                    }
                }
            }
            if (error != null) {
                Error = error;
                RecordingStatus = "Recording Failed";
                if (current != null) {
                    current.status = "save_failed"; current.error = error; Write("failed");
                    Timing("recording_failed", error);
                    NeedsResolution = true;
                }
            }
            Busy = false; lastCheck = Time.realtimeSinceStartupAsDouble;
        }

        static long VerifyOutput(string original, string destination)
        {
            IOException lockError = null;
            for (int i = 0; i < 50; i++) {
                lockError = null;
                FileStream source = null;
                try { source = File.OpenRead(original); }
                catch (FileNotFoundException) { }
                catch (IOException exception) when ((exception.HResult & 0xffff) == 32 || (exception.HResult & 0xffff) == 33) {
                    lockError = exception;
                }
                using (source) {
                    if (source != null && source.Length > 0)
                        return destination == null ? source.Length : new FileInfo(ResearchStorage.CopyVerified(source, destination)).Length;
                }
                if (i < 49) Thread.Sleep(100);
            }
            if (lockError != null)
                throw new IOException("The OBS file is still locked. Close any app using it and try again.", lockError);
            throw new IOException("OBS file missing or empty: " + original);
        }

        IEnumerator CheckStatus()
        {
            checking = true;
            var status = client.RequestAsync("GetRecordStatus");
            while (!status.IsCompleted) yield return null;
            string error = Failure(status);
            if (error != null) LoseConnection(error);
            else {
                Reconcile(status.Result);
                if (checkedSceneSequence != client.SceneSequence) {
                    FootageVerified = false;
                    LastTestFile = null;
                    yield return CheckScene();
                }
            }
            checking = false;
            lastCheck = Time.realtimeSinceStartupAsDouble;
        }
        public void RecordAnotherAttempt()
        {
            if (!CanRetry) return;
            if (current != null) { current.status = "retry_requested"; Write("retry_requested"); Timing("recording_retry_requested"); current = null; }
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
            Timing("recording_invalidated", reason, target);
            repeatApproved = true;
            RecordingStatus = "Invalid recording flagged";
        }
        public IEnumerator StopForAbort(Action done)
        {
            while (Busy || checking) yield return null;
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
