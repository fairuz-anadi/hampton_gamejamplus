using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Sets up the motion-captured work clips dropped into Art/ThirdParty/Mixamo/Work (mentor, incubation: "every job is
/// the same push, find a real shovelling animation"). Each FBX there is imported as a Humanoid, so it plays on the
/// Quaternius crew, looped and held in place (root motion baked into the pose), with no mesh or materials kept.
/// After an import (or Port > Use Mixamo Work Clips), each clip is copied as a loop to Art/Animations/Work/Mocap_*.anim
/// and put in the WorkAnimations set for its job, in place of WorkAnimationsBuilder's keyed loop for that job only.
/// This never touches WorkAnimationsBuilder or its Work_*.anim files (Rabib's), so the two never conflict: with no
/// files in the folder nothing changes, and running Build Work Animations again puts his loops back until the next
/// Use Mixamo Work Clips. Owner: Rabib.
///
/// Which job a file is for comes from its file name (any case):
///   shovel / dig            -> Boiler          lever / pull        -> Doors
///   wheel / steer           -> Wheel           typ / morse / telegraph -> Wireless
///   repair / fix / kneel    -> repairs         wipe / clean / stir -> bots' chores (tap)
///   pick / lift / box       -> bots' chores (pick up)
/// </summary>
public class WorkClipImporter : AssetPostprocessor
{
    public const string Folder = "Assets/_Project/Art/ThirdParty/Mixamo/Work";

    static bool InFolder(string path) => path.Replace('\\', '/').StartsWith(Folder + "/") && path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase);

    void OnPreprocessModel()
    {
        if (!InFolder(assetPath)) return;
        var mi = (ModelImporter)assetImporter;
        mi.animationType = ModelImporterAnimationType.Human;
        mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        mi.importAnimation = true;
        mi.materialImportMode = ModelImporterMaterialImportMode.None;
        mi.importBlendShapes = false;
        mi.importCameras = false;
        mi.importLights = false;
    }

    void OnPreprocessAnimation()
    {
        if (!InFolder(assetPath)) return;
        var mi = (ModelImporter)assetImporter;
        var clips = mi.defaultClipAnimations;
        if (clips == null || clips.Length == 0) return;
        string file = System.IO.Path.GetFileNameWithoutExtension(assetPath);
        for (int i = 0; i < clips.Length; i++)
        {
            var c = clips[i];
            c.name = clips.Length == 1 ? file : $"{file}_{i}";
            c.loopTime = true;
            c.loopPose = true;
            // Stay on the spot: the crew stand at a station, the clip must not walk them off it or turn them.
            c.lockRootRotation = true;
            c.lockRootHeightY = true;
            c.lockRootPositionXZ = true;
            c.keepOriginalOrientation = true;
            c.keepOriginalPositionY = false;   // feet on the ground, not the mocap's hip height
            c.heightFromFeet = true;
            c.keepOriginalPositionXZ = true;
            clips[i] = c;
        }
        mi.clipAnimations = clips;
    }

    static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
    {
        if (Application.isBatchMode) return;
        if (!imported.Concat(deleted).Concat(moved).Any(InFolder)) return;
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            Apply();
        };
    }

    const string SetPath = "Assets/_Project/Art/Animations/Resources/WorkAnimations.asset";
    const string MocapFolder = "Assets/_Project/Art/Animations/Work";

    /// <summary>Puts every motion-captured clip in the folder into the work set, each for its job.</summary>
    [MenuItem("Port/Use Mixamo Work Clips")]
    public static void Apply()
    {
        var set = AssetDatabase.LoadAssetAtPath<WorkAnimations>(SetPath);
        if (set == null) { Debug.LogWarning("[WorkClips] No WorkAnimations set yet: run Port > Build Work Animations first."); return; }
        var used = new System.Collections.Generic.List<string>();
        AnimationClip Use(AnimationClip current, string job, params string[] words)
        {
            var src = Find(words);
            if (src == null) return current;
            used.Add($"{job} <- {src.name}");
            return SaveLoop("Mocap_" + job, src);
        }
        set.shovel = Use(set.shovel, "Shovel", "shovel", "dig");
        set.lever = Use(set.lever, "Lever", "lever", "pull");
        set.wheel = Use(set.wheel, "Wheel", "wheel", "steer");
        set.morse = Use(set.morse, "Morse", "typ", "morse", "telegraph");
        set.repair = Use(set.repair, "Repair", "repair", "fix", "kneel");
        set.tap = Use(set.tap, "Tap", "wipe", "clean", "stir");
        set.pickUp = Use(set.pickUp, "PickUp", "pick", "lift", "box");
        if (used.Count == 0) { Debug.Log("[WorkClips] No Mixamo clips in " + Folder + "; the work loops are unchanged."); return; }
        EditorUtility.SetDirty(set);
        AssetDatabase.SaveAssets();
        Debug.Log("[WorkClips] Motion-captured work loops in use: " + string.Join(", ", used));
    }

    /// <summary>A looping copy of the clip in its own .anim (overwritten in place, so references survive).</summary>
    static AnimationClip SaveLoop(string name, AnimationClip source)
    {
        var clip = new AnimationClip { name = name, frameRate = source.frameRate };
        foreach (var b in AnimationUtility.GetCurveBindings(source))
            AnimationUtility.SetEditorCurve(clip, b, AnimationUtility.GetEditorCurve(source, b));
        var s = AnimationUtility.GetAnimationClipSettings(clip);
        s.loopTime = true;
        s.loopBlend = true;
        s.keepOriginalOrientation = s.keepOriginalPositionY = s.keepOriginalPositionXZ = true;
        s.loopBlendOrientation = s.loopBlendPositionY = s.loopBlendPositionXZ = true;
        AnimationUtility.SetAnimationClipSettings(clip, s);
        string path = $"{MocapFolder}/{name}.anim";
        var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (existing == null) { AssetDatabase.CreateAsset(clip, path); return clip; }
        EditorUtility.CopySerialized(clip, existing);
        existing.name = name;
        EditorUtility.SetDirty(existing);
        return existing;
    }

    /// <summary>The first motion-captured clip whose file name has one of these words, or null.</summary>
    public static AnimationClip Find(params string[] words)
    {
        if (!AssetDatabase.IsValidFolder(Folder)) return null;
        foreach (var guid in AssetDatabase.FindAssets("t:Model", new[] { Folder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            string file = System.IO.Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            if (!words.Any(w => file.Contains(w))) continue;
            var clip = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview__"));
            if (clip != null) return clip;
        }
        return null;
    }
}
