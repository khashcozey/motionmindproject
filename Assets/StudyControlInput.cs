using System;
using UnityEngine;

// One key press is one researcher command; all handlers see the same frame.
public static class StudyControlInput
{
#if UNITY_EDITOR
    public static Func<KeyCode, bool> EditorKeyReader;
    public static bool IsAutomatedTest;
#else
    public static bool IsAutomatedTest { get { return false; } }
#endif

    public static bool Pressed(KeyCode key)
    {
#if UNITY_EDITOR
        if (EditorKeyReader != null) return EditorKeyReader(key);
#endif
        return Input.GetKeyDown(key);
    }

    public static void Reset()
    {
#if UNITY_EDITOR
        EditorKeyReader = null;
        IsAutomatedTest = false;
#endif
    }
}
