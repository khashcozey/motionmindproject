using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace MotionMind.Study
{
    [Serializable] public class InferenceFrame { public int t_ms; public string jpeg_base64; }
    [Serializable] public class InferenceRequest { public string request_id, attempt_id; public InferenceFrame[] frames; }
    [Serializable] public class InferenceResult
    {
        public string status, observable_evidence;
        public int intent_id;
        public int[] alternatives;
        public string[] limitations;
    }
    [Serializable] public class InferenceEnvelope
    {
        public string request_id, attempt_id, requested_model, returned_model, response_id, system_fingerprint;
        public string prompt_version, prompt_sha256, prompt, rawJson;
        public InferenceResult result;
        public int retry_count, network_inference_ms;
    }
    [Serializable] public class AiAudit
    {
        public int schemaVersion = 1;
        public string eventType, utc, sessionId, participantId, pairId, runId, condition, source, phase;
        public int block, trial, targetId, appliedIntentId, captureDurationMs, preparationMs, totalMs;
        public string attemptId, requestId, unaidedObservation, triggerReason, error, clipDirectory;
        public string[] submittedFiles, submittedHashes;
        public int[] submittedTimestampsMs;
        public InferenceEnvelope response;
    }
    public static class GestureInference
    {
        public const int MaxFrames = 64;
        public static bool Eligible(StudyConfiguration config, StudyPhase phase, bool paused, bool responseRecorded,
            bool observationRecorded, bool frozen, bool pending, bool applied)
        {
            return config != null && config.condition == "assisted" && phase == StudyPhase.Recall && !paused &&
                !responseRecorded && observationRecorded && frozen && !pending && !applied;
        }

        public static InferenceRequest Prepare(GestureAttempt attempt, int maxFrames = 20, int maxPayloadBytes = 5_000_000)
        {
            if (attempt == null || attempt.frames == null || attempt.frames.Length < 2) throw new InvalidOperationException("Freeze a multi-frame attempt first.");
            maxFrames = Mathf.Clamp(maxFrames, 2, MaxFrames);
            var selected = Enumerable.Range(0, Math.Min(maxFrames, attempt.frames.Length)).Select(i =>
                attempt.frames[(int)Math.Round((double)i * (attempt.frames.Length - 1) / (Math.Min(maxFrames, attempt.frames.Length) - 1))]).ToArray();
            if (selected.Any(f => f.jpeg == null || f.jpeg.Length > 450_000))
                throw new InvalidOperationException("An image exceeds the backend 450 KB per-frame cap. Lower capture resolution.");
            int bytes = selected.Sum(f => f.jpeg.Length);
            if (bytes > maxPayloadBytes) throw new InvalidOperationException("Sampled images exceed the configured payload cap. Lower resolution or frame count.");
            double start = selected[0].monotonicMs;
            return new InferenceRequest { request_id = Guid.NewGuid().ToString("N"), attempt_id = attempt.attemptId,
                frames = selected.Select(f => new InferenceFrame { t_ms = (int)Math.Round(f.monotonicMs - start), jpeg_base64 = Convert.ToBase64String(f.jpeg) }).ToArray() };
        }
        public static bool Valid(InferenceEnvelope e)
        {
            if (e?.result == null || e.requested_model != "chat-latest") return false;
            var r = e.result;
            if (r.status == "predicted") return r.intent_id >= 1 && r.intent_id <= 22;
            return (r.status == "ambiguous" || r.status == "insufficient_evidence") && r.intent_id == 0;
        }
        public static IEnumerator Send(string endpoint, InferenceRequest input, Action<InferenceEnvelope,string> done)
        {
            var data = Encoding.UTF8.GetBytes(JsonUtility.ToJson(input));
            using (var request = new UnityWebRequest(endpoint.TrimEnd('/') + "/analyze", "POST")) {
                request.uploadHandler = new UploadHandlerRaw(data);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");
                request.timeout = 65;
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success) {
                    done(null, "Backend HTTP " + request.responseCode + ": " + request.downloadHandler.text);
                    yield break;
                }
                InferenceEnvelope result;
                try { result = JsonUtility.FromJson<InferenceEnvelope>(request.downloadHandler.text); }
                catch (Exception e) { done(null, "Malformed backend response: " + e.Message); yield break; }
                if (!Valid(result) || result.request_id != input.request_id || result.attempt_id != input.attempt_id) {
                    done(null, "Invalid or mismatched model result");
                    yield break;
                }
                result.rawJson = request.downloadHandler.text;
                done(result, null);
            }
        }
    }
}
