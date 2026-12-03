using UnityEditor;
using UnityEditor.SceneManagement;

/// <summary>Opens Ship.unity and presses Play with the Game view maximized (full editor window).
/// Menu: Port > Play Ship. Command line: -executeMethod PlayShip.Run</summary>
[InitializeOnLoad]
public static class PlayShip
{
    // Touching Temp/PlayShip.request (e.g. from a terminal) starts the game in a running editor.
    const string Request = "Temp/PlayShip.request";
    static PlayShip() => EditorApplication.update += () =>
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || !System.IO.File.Exists(Request)) return;
        // Pick up scripts edited outside Unity first (it only refreshes on focus); play once that compile is done.
        AssetDatabase.Refresh();
        if (EditorApplication.isCompiling) return;
        System.IO.File.Delete(Request);
        Run();
    };

    [MenuItem("Port/Play Ship %#p")]
    public static void Run()
    {
        if (EditorApplication.isPlaying || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene("Assets/_Project/Scenes/Ship.unity");
        EditorApplication.playModeStateChanged -= Maximize;
        EditorApplication.playModeStateChanged += Maximize;
        EditorApplication.EnterPlaymode();
    }

    static void Maximize(PlayModeStateChange change)
    {
        if (change != PlayModeStateChange.EnteredPlayMode) return;
        EditorApplication.playModeStateChanged -= Maximize;
        var gameViewType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
        if (gameViewType == null) return;
        var game = EditorWindow.GetWindow(gameViewType, false, null, true);
        game.maximized = true;
        // Sharp picture: on a scaled laptop screen (125%) "Low Resolution Aspect Ratios" renders the game at the smaller
        // logical size and stretches it 1.25x, which blurs everything; then zoom back to 1x, since a zoomed Game view
        // also stretches the picture and crops the HUD's edges. Internal API, so best effort.
        try
        {
            const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            var lowRes = gameViewType.GetProperty("lowResolutionForAspectRatios", Any);
            if (lowRes != null && lowRes.CanWrite) lowRes.SetValue(game, false);
            gameViewType.GetMethod("SnapZoom", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public,
                null, new[] { typeof(float) }, null)?.Invoke(game, new object[] { 1f });
        }
        catch (System.Exception) { }
        game.Focus();
    }
}
