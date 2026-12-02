using UnityEngine;

/// <summary>Runs BotSocial.Frame every frame. Spawns itself once and lives across scenes. Owner: Anadi.</summary>
public class BotSocialRunner : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Spawn()
    {
        if (FindAnyObjectByType<BotSocialRunner>() != null) return;
        var go = new GameObject("[BotSocial]") { hideFlags = HideFlags.HideInHierarchy };
        DontDestroyOnLoad(go);
        go.AddComponent<BotSocialRunner>();
    }

    void Update() => BotSocial.Frame();
}
