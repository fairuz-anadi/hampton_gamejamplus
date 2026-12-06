using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Builds Scenes/Sandbox/UI_Workbench.unity from code (team rule: no hand-edited scene YAML). QA toolkit, Phase 1.
/// The scene is a camera and the UIWorkbench component, nothing else; it is not added to Build Settings.
///   Menu: Port > QA > Build UI Workbench       Command line: -executeMethod UIWorkbenchBuilder.BuildBatch
/// Port > QA > Open UI Workbench opens it and presses Play.
/// </summary>
public static class UIWorkbenchBuilder
{
    public const string ScenePath = "Assets/_Project/Scenes/Sandbox/UI_Workbench.unity";

    [MenuItem("Port/QA/Build UI Workbench")]
    public static void Build()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var camGo = new GameObject("Workbench Camera", typeof(Camera), typeof(AudioListener));
        camGo.tag = "MainCamera";
        var cam = camGo.GetComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.05f, 0.07f, 0.12f);
        // The scene has no world objects; everything stays visible so camera-space canvases (used for captures) draw.
        cam.transform.position = new Vector3(0f, 1f, -10f);

        new GameObject("[UI Workbench]", typeof(UIWorkbench));

        EditorSceneManager.SaveScene(scene, ScenePath);
        Debug.Log($"[UIWorkbench] Built {ScenePath}");
    }

    public static void BuildBatch()
    {
        Build();
        EditorApplication.Exit(0);
    }

    [MenuItem("Port/QA/Open UI Workbench")]
    public static void OpenAndPlay()
    {
        if (!System.IO.File.Exists(ScenePath)) Build();
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        EditorApplication.EnterPlaymode();
    }
}
