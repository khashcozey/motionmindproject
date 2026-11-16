using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using UnityEditor;
#endif

// Added only by the automated Editor smoke test, never saved in a study scene.
public class QuestStudySmokeDriver : MonoBehaviour
{
#if UNITY_EDITOR
    private KeyCode? pressed;
    private int assertions;
    private int trials;

    IEnumerator Start()
    {
        DontDestroyOnLoad(gameObject);
        var tests = RunStudy();
        while (true) {
            bool more = false;
            Exception failure = null;
            try { more = tests.MoveNext(); } catch (Exception error) { failure = error; }
            if (failure != null) { Finish(false, failure.ToString()); yield break; }
            if (!more) break;
            yield return tests.Current;
        }
        Finish(true, "");
    }

    IEnumerator RunStudy()
    {
        for (int assignment = 0; assignment < 3; assignment++) {
            if (assignment > 0)
                SceneManager.LoadScene("ElicitationDesktop");
            yield return null;
            yield return null;
            StudyControlInput.IsAutomatedTest = true;
            StudyControlInput.EditorKeyReader = key => pressed.HasValue && pressed.Value == key;
            Check(Initialization.i == 0 && Initialization.j == 0 && Initialization.order == 0,
                "New scene must reset study counters.");
            Check(!Initialization.HasActiveBlock, "New scene must await assignment.");
            yield return Pulse(KeyCode.UpArrow);
            yield return Pulse(KeyCode.RightArrow);
            yield return Pulse(KeyCode.DownArrow);
            yield return Pulse(KeyCode.LeftArrow);
            Check(Initialization.order == 0 && Initialization.i == 0 && Initialization.j == 0,
                "Input before selection must not change state.");
            yield return Pulse((KeyCode)((int)KeyCode.Alpha1 + assignment));
            Check(Initialization.HasActiveBlock, "Number key must select an order.");

            for (int block = 0; block < 4; block++) {
                int count = block == 0 ? Initialization.values_P.Length : Initialization.values_S.Length;
                for (int trial = 0; trial < count; trial++) {
                    yield return Pulse(KeyCode.UpArrow);
                    var cue = GameObject.Find("Referent").GetComponent<UnityEngine.UI.Text>().text;
                    Check(!string.IsNullOrEmpty(cue), "Referent cue must be visible.");
                    Check(!string.IsNullOrEmpty(changeModality.modality.text), "Modality cue must be set.");
                    if (assignment == 0 && block == 0 && trial == 0
                        && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                        CaptureDesktopPreview();
                    yield return Pulse(KeyCode.RightArrow);
                    Check((block == 0 ? Initialization.j : Initialization.i) == trial + 1,
                        "Each animation command must advance exactly one trial.");
                    trials++;
                    yield return Pulse(KeyCode.DownArrow);
                }
                yield return Pulse(KeyCode.UpArrow);
                Check(GameObject.Find("popupPanel").GetComponent<UnityEngine.UI.Text>().enabled,
                    "Completed block must show its reminder.");
                yield return Pulse(KeyCode.LeftArrow);
                Check(Initialization.order == block + 1 && Initialization.i == 0 && Initialization.j == 0,
                    "Block transition must reset trial counters.");
            }
            Check(!Initialization.HasActiveBlock, "Study must finish after its final block.");
            yield return Pulse(KeyCode.UpArrow);
            yield return Pulse(KeyCode.RightArrow);
            yield return Pulse(KeyCode.DownArrow);
            yield return Pulse(KeyCode.LeftArrow);
            Check(Initialization.order == 4 && Initialization.i == 0 && Initialization.j == 0,
                "Input after completion must not change state.");
        }
    }

    IEnumerator Pulse(KeyCode key)
    {
        pressed = key;
        yield return null;
        pressed = null;
        yield return null;
    }

    void Check(bool condition, string message)
    {
        assertions++;
        if (!condition) throw new InvalidOperationException(message);
    }

    void CaptureDesktopPreview()
    {
        var camera = Camera.main;
        var cube = GameObject.Find("Cube").GetComponent<Renderer>();
        Check(cube.enabled && GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(camera), cube.bounds),
            "Cube stimulus must be inside the desktop camera view.");
        Check(cube.sharedMaterials.Length > 0 && Array.TrueForAll(cube.sharedMaterials,
            material => material != null && material.shader != null && material.shader.isSupported),
            "Cube materials must have supported shaders.");
        var target = RenderTexture.GetTemporary(1280, 720, 24, RenderTextureFormat.ARGB32);
        var previousTarget = camera.targetTexture;
        var previousActive = RenderTexture.active;
        var image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        try {
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            image.Apply();
            int visiblePixels = 0;
            foreach (var pixel in image.GetPixels32())
                if (pixel.r > 16 || pixel.g > 16 || pixel.b > 16) visiblePixels++;
            Check(visiblePixels > 1000, "Desktop render must contain visible study content.");
            File.WriteAllBytes(Path.Combine(Directory.GetParent(Application.dataPath).Parent.FullName,
                "desktop-preview.png"), image.EncodeToPNG());
        }
        finally {
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(target);
            Destroy(image);
        }
    }

    void Finish(bool passed, string failure)
    {
        int errors = SessionState.GetInt("MotionMind.Smoke.Errors", 0);
        if (errors > 0) failure += SessionState.GetString("MotionMind.Smoke.ErrorMessages", "");
        passed = passed && errors == 0;
        StudyControlInput.Reset();
        SessionState.SetBool("MotionMind.Smoke.Pending", false);
        var result = new SmokeResult { passed = passed, assertions = assertions, animatedTrials = trials,
            loggedErrors = errors, failure = failure, headsetTested = false };
        var path = Path.Combine(Directory.GetParent(Application.dataPath).Parent.FullName, "smoke-result.json");
        File.WriteAllText(path, JsonUtility.ToJson(result, true));
        Debug.Log("MOTIONMIND_SMOKE_" + (passed ? "OK" : "FAILED") + ": " + assertions
            + " assertions, " + trials + " animated trials, " + errors + " logged errors. " + failure);
        if (Application.isBatchMode) EditorApplication.Exit(passed ? 0 : 1);
        else EditorApplication.isPlaying = false;
    }

    [Serializable]
    class SmokeResult {
        public bool passed;
        public int assertions;
        public int animatedTrials;
        public int loggedErrors;
        public string failure;
        public bool headsetTested;
    }
#endif
}
