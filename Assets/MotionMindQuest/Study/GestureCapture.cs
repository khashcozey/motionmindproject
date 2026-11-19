using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using UnityEngine;

namespace MotionMind.Study
{
    public interface IGestureFrameSource
    {
        string Status { get; }
        string Provenance { get; }
        Texture CurrentTexture { get; }
        string SourceTimestamp { get; }
        bool Ready { get; }
    }

    // Uses MRUK's public PassthroughCameraAccess API if a compatible MRUK is installed.
    // A missing component or permission is an explicit failure, never a desktop capture.
    public sealed class QuestCameraFrameSource : IGestureFrameSource
    {
        readonly MonoBehaviour camera;
        readonly PropertyInfo playing;
        readonly MethodInfo getTexture;
        readonly PropertyInfo timestamp;
        public QuestCameraFrameSource(MonoBehaviour owner)
        {
            var type = AppDomain.CurrentDomain.GetAssemblies().SelectMany(a => {
                try { return a.GetTypes().AsEnumerable(); } catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null); }
            }).FirstOrDefault(t => t.Name == "PassthroughCameraAccess");
            if (type == null) return;
            camera = (UnityEngine.Object.FindObjectOfType(type) as MonoBehaviour) ??
                (owner.gameObject.AddComponent(type) as MonoBehaviour);
            playing = type.GetProperty("IsPlaying");
            getTexture = type.GetMethod("GetTexture", Type.EmptyTypes);
            timestamp = type.GetProperty("Timestamp");
        }
        public string Provenance => "Quest PassthroughCameraAccess raw RGB texture (MRUK)";
        public string SourceTimestamp {
            get {
                var value = camera == null ? null : timestamp?.GetValue(camera);
                return value is DateTime dt && dt != default(DateTime) ? dt.ToUniversalTime().ToString("O") : null;
            }
        }
        public string Status => camera == null ? "Unavailable: install compatible MRUK and add PassthroughCameraAccess to the scene" :
            !camera.enabled ? "Camera component disabled or permission denied" :
            !Ready ? "Waiting for raw Quest camera texture / HEADSET_CAMERA permission / Link" : "Raw Quest camera ready";
        public bool Ready => camera != null && camera.enabled && playing != null && getTexture != null &&
            playing.GetValue(camera) is bool state && state && CurrentTexture != null;
        public Texture CurrentTexture => camera == null || getTexture == null ? null : getTexture.Invoke(camera, null) as Texture;
    }

    // Explicit offline replay provider. Source is labeled and never reported as live Quest capture.
    public sealed class ReplayFrameSource : IGestureFrameSource
    {
        readonly string[] files;
        int index;
        Texture2D texture;
        public ReplayFrameSource(string directory)
        {
            files = Directory.GetFiles(directory, "*.jpg").OrderBy(x => x).ToArray();
            if (files.Length == 0) throw new InvalidDataException("Replay folder has no JPG frames.");
        }
        public bool Ready => files.Length > 0;
        public string Status => "OFFLINE REPLAY: " + files.Length + " recorded frames";
        public string Provenance => "OFFLINE REPLAY (not live Quest acquisition)";
        public string SourceTimestamp => null;
        public Texture CurrentTexture {
            get {
                if (texture == null) texture = new Texture2D(2, 2);
                texture.LoadImage(File.ReadAllBytes(files[index++ % files.Length]));
                return texture;
            }
        }
    }

    [Serializable] public class CapturedFrame
    {
        public string sourceTimestampUtc;
        public double utcUnixMs;
        public double monotonicMs;
        public string file, sha256;
        public int width, height;
        [NonSerialized] public byte[] jpeg;
    }
    [Serializable] public class GestureAttempt
    {
        public int schemaVersion = 1;
        public string attemptId, provenance, orientation = "as-returned-by-camera-api";
        public string warning;
        public int targetFrameRate, targetWidth, targetHeight, gapCount;
        public CapturedFrame[] frames;
    }

    public sealed class GestureCapture
    {
        public IGestureFrameSource Source { get; private set; }
        public int BufferSeconds = 8, FrameRate = 8, Width = 640, Height = 480;
        readonly List<CapturedFrame> rolling = new List<CapturedFrame>();
        double armedAt, lastSample;
        string lastSourceTimestamp;
        int gaps;
        public GestureAttempt Frozen { get; private set; }
        public string Warning { get; private set; }
        public Texture Preview => Source != null && Source.Ready ? Source.CurrentTexture : null;
        public int BufferedFrames => rolling.Count;
        public void UseQuest(MonoBehaviour owner) { Source = new QuestCameraFrameSource(owner); Reset(); }
        public void UseReplay(string path) { Source = new ReplayFrameSource(path); Reset(); }
        public void Reset()
        {
            rolling.Clear(); Frozen = null; Warning = null; gaps = 0;
            armedAt = Time.realtimeSinceStartupAsDouble; lastSample = 0; lastSourceTimestamp = null;
        }
        public void Update()
        {
            if (Source == null || Frozen != null) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - lastSample < 1.0 / Mathf.Clamp(FrameRate, 1, 20)) return;
            if (lastSample > 0 && now - lastSample > 2.0 / Mathf.Clamp(FrameRate, 1, 20)) { gaps++; Warning = "Capture frame gap detected."; }
            lastSample = now;
            if (!Source.Ready) { gaps++; Warning = Source.Status; return; }
            try {
                string sourceTime = Source.SourceTimestamp;
                if (!string.IsNullOrEmpty(sourceTime) && sourceTime == lastSourceTimestamp) return;
                lastSourceTimestamp = sourceTime;
                var texture = Source.CurrentTexture;
                int w = Mathf.Clamp(Width, 160, 1280), h = Mathf.Clamp(Height, 120, 960);
                var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
                var old = RenderTexture.active;
                Texture2D copy = null;
                try {
                    Graphics.Blit(texture, rt);
                    RenderTexture.active = rt;
                    copy = new Texture2D(w, h, TextureFormat.RGB24, false);
                    copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                    copy.Apply();
                    rolling.Add(new CapturedFrame { sourceTimestampUtc = sourceTime, utcUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                        monotonicMs = now * 1000, width = w, height = h, jpeg = copy.EncodeToJPG(85) });
                } finally {
                    RenderTexture.active = old; RenderTexture.ReleaseTemporary(rt);
                    if (copy != null) UnityEngine.Object.Destroy(copy);
                }
                rolling.RemoveAll(f => f.monotonicMs < (now - BufferSeconds) * 1000);
                if (now - armedAt > BufferSeconds) Warning = "Rolling buffer covers only the latest " + BufferSeconds + " seconds; earlier movement was overwritten.";
            } catch (Exception e) { gaps++; Warning = "Camera frame read failed: " + e.Message; }
        }
        public GestureAttempt Freeze(string sessionDirectory)
        {
            if (Frozen != null) throw new InvalidOperationException("Discard the frozen attempt before re-recording.");
            if (rolling.Count < 2) throw new InvalidOperationException("At least two raw camera frames are required. " + Warning);
            var attempt = new GestureAttempt { attemptId = Guid.NewGuid().ToString("N"), provenance = Source.Provenance,
                warning = Warning, targetFrameRate = FrameRate, targetWidth = Width, targetHeight = Height,
                gapCount = gaps, frames = rolling.ToArray() };
            string path = Path.Combine(sessionDirectory, "attempts", attempt.attemptId);
            Directory.CreateDirectory(path);
            for (int i = 0; i < attempt.frames.Length; i++) {
                var frame = attempt.frames[i];
                frame.file = i.ToString("D4") + ".jpg";
                using (var sha = SHA256.Create()) frame.sha256 = BitConverter.ToString(sha.ComputeHash(frame.jpeg)).Replace("-", "").ToLowerInvariant();
                File.WriteAllBytes(Path.Combine(path, frame.file), frame.jpeg);
            }
            File.WriteAllText(Path.Combine(path, "clip.json"), JsonUtility.ToJson(attempt, true));
            Frozen = attempt;
            return attempt;
        }
        public void Discard() { Reset(); }
    }
}
