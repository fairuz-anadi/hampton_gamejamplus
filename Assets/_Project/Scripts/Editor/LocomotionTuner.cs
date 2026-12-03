using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// Stops the crew's and the Captain's feet sliding (incubation: "the animations need to be more realistic"). Their
/// Locomotion blend trees put Walk_Loop at 1.4 m/s and Jog_Fwd_Loop at 3.4 m/s by hand, whatever speed those clips
/// really stride at, so at most speeds the feet skate over the deck. This measures each clip's own root speed
/// (AnimationClip.averageSpeed) and moves its blend point there, and adds one more point at the fastest anyone moves
/// (players 3.4 m/s, bots 3.5 m/s) that plays the jog sped up to match, so the stride keeps pace at full speed too.
/// Runs by itself whenever the editor loads and the trees don't match (so a rebuild by CrewCharacterBuilder or
/// CaptainCharacterBuilder is corrected again), and on Port > Tune Locomotion. Changes nothing else in the
/// controllers. Owner: Samprity.
/// </summary>
public static class LocomotionTuner
{
    static readonly string[] Controllers =
    {
        "Assets/_Project/Art/Animations/CrewCinematic.controller",
        "Assets/_Project/Art/Animations/Captain.controller",
    };

    /// <summary>The fastest anyone walks the deck (BotMover 3.5 m/s, ThirdPersonMover 3.4 m/s), plus a little room.</summary>
    const float TopSpeed = 3.6f;
    const string FastTag = "(stride-matched)";

    [InitializeOnLoadMethod]
    static void TuneIfNeeded()
    {
        if (Application.isBatchMode) return;
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (Controllers.Any(NeedsTuning)) Tune();
        };
    }

    [MenuItem("Port/Tune Locomotion")]
    public static void Tune()
    {
        var report = new List<string>();
        foreach (var path in Controllers)
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (controller == null) continue;
            foreach (var tree in LocomotionTrees(controller))
            {
                var changed = TuneTree(tree, out string line);
                report.Add($"{System.IO.Path.GetFileNameWithoutExtension(path)}/{tree.name}: {line}");
                if (changed) EditorUtility.SetDirty(tree);
            }
            EditorUtility.SetDirty(controller);
        }
        AssetDatabase.SaveAssets();
        Debug.Log("[Locomotion] Blend points set to the clips' own stride speeds:\n  " + string.Join("\n  ", report));
    }

    static bool NeedsTuning(string path)
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
        if (controller == null) return false;
        foreach (var tree in LocomotionTrees(controller))
        {
            var kids = tree.children;
            if (!kids.Any(c => c.motion is AnimationClip clip && Speed(clip) > 0.2f)) continue;   // nothing measurable
            foreach (var c in kids)
                if (c.motion is AnimationClip clip && Speed(clip) > 0.2f && c.timeScale == 1f && Mathf.Abs(c.threshold - Speed(clip)) > 0.05f)
                    return true;
            // No stride-matched top point yet, though the fastest clip strides slower than people move.
            float fastest = kids.Where(c => c.motion is AnimationClip).Select(c => Speed((AnimationClip)c.motion)).DefaultIfEmpty(0f).Max();
            if (fastest > 0.2f && fastest < TopSpeed - 0.05f && !kids.Any(c => c.timeScale != 1f)) return true;
        }
        return false;
    }

    /// <summary>Every 1D blend tree on "Speed" named Locomotion (the crew have one, the Captain a plain and a formal one).</summary>
    static IEnumerable<BlendTree> LocomotionTrees(AnimatorController controller)
    {
        foreach (var layer in controller.layers)
            foreach (var st in layer.stateMachine.states)
                if (st.state.motion is BlendTree t && t.blendType == BlendTreeType.Simple1D && t.blendParameter == "Speed")
                    yield return t;
    }

    static float Speed(AnimationClip clip) => new Vector3(clip.averageSpeed.x, 0f, clip.averageSpeed.z).magnitude;

    static bool TuneTree(BlendTree tree, out string line)
    {
        // Rebuild the child list: idle at 0, each moving clip at its own speed (once), then the fastest one again,
        // sped up, at TopSpeed. Clips that don't move (in place) keep the old threshold.
        var kids = tree.children.Where(c => c.timeScale == 1f).ToList(); // drop an earlier stride-matched copy
        var parts = new List<string>();
        for (int i = 0; i < kids.Count; i++)
        {
            var k = kids[i];
            if (k.motion is AnimationClip clip)
            {
                float s = Speed(clip);
                if (s > 0.2f) k.threshold = Mathf.Round(s * 100f) / 100f;
                parts.Add($"{clip.name} {k.threshold:0.00}");
            }
            kids[i] = k;
        }
        kids = kids.OrderBy(k => k.threshold).ToList();
        var fastest = kids.LastOrDefault(k => k.motion is AnimationClip c && Speed(c) > 0.2f);
        if (fastest.motion != null && fastest.threshold < TopSpeed - 0.05f)
        {
            var top = fastest;
            top.threshold = TopSpeed;
            top.timeScale = TopSpeed / fastest.threshold;
            kids.Add(top);
            parts.Add($"{fastest.motion.name} x{top.timeScale:0.00} at {TopSpeed:0.0} {FastTag}");
        }
        tree.useAutomaticThresholds = false;
        tree.children = kids.ToArray();
        line = string.Join(", ", parts);
        return true;
    }
}
