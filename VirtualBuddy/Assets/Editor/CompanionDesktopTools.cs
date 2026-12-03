using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class CompanionDesktopTools
{
    [MenuItem("Paches/运行主房间（键鼠） _F5")]
    public static void RunDesktopRoom()
    {
        if (EditorApplication.isPlaying)
        { if (CompanionRuntime.Instance) CompanionRuntime.Instance.SelectDesktopAndEnterRoom(); return; }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene("Assets/Scenes/GameStart.unity");
        SessionState.SetBool("Paches.ForceDesktopNextPlay", true);
        EditorApplication.isPlaying = true;
    }
    [MenuItem("Paches/运行主房间（键鼠） _F5", true)]
    private static bool CanRun() { return !EditorApplication.isPlaying || (CompanionRuntime.Instance && CompanionRuntime.Instance.IsIntroScene); }

    [Serializable] private class InputSnapshot
    {
        public string scene;
        public bool hasPlayer, blocksGameplay, applicationFocused, desktopMode, handMenuVisible, tutorialVisible, serviceReady;
        public Vector3 position;
        public int movementFrames, mouseFrames;
    }
    [MenuItem("Paches/保存键鼠诊断快照 _F8")]
    public static void SaveInputSnapshot()
    {
        var runtime = CompanionRuntime.Instance;
        var snapshot = new InputSnapshot { scene = SceneManager.GetActiveScene().name,
            desktopMode = CompanionRuntime.IsDesktopMode,
            handMenuVisible = runtime && runtime.DesktopPanels && runtime.DesktopPanels.MenuVisible,
            tutorialVisible = runtime && runtime.DesktopPanels && runtime.DesktopPanels.TutorialVisible,
            serviceReady = runtime && runtime.Service && runtime.Service.Ready,
            hasPlayer = runtime && runtime.HasDesktopPlayer, blocksGameplay = CompanionRuntime.BlocksGameplay,
            applicationFocused = Application.isFocused, position = runtime ? runtime.DesktopPosition : Vector3.zero,
            movementFrames = runtime ? runtime.MovementInputFrames : 0, mouseFrames = runtime ? runtime.MouseInputFrames : 0 };
        string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "../Library/CompanionValidation"));
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "desktop-input.json"), JsonUtility.ToJson(snapshot, true));
        Debug.Log("Keyboard/mouse diagnostic saved in Library/CompanionValidation/desktop-input.json");
    }
}
