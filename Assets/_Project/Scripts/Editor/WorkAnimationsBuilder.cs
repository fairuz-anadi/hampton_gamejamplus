using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Builds the crew's work loops (Resources/WorkAnimations) from the Quaternius UAL1 library, which has no shovel,
/// lever, wheel or Morse key animation. Owner: Rabib.
///   Port > Build Work Animations      (also runs by itself the first time the editor opens without the asset)
///   Headless: -executeMethod WorkAnimationsBuilder.BuildBatch
/// Shovel, lever, wheel and Morse are made here from a few keys each: a whole-body pose sampled from a library clip
/// (Idle_Loop, or Sword_Attack's stance for the shovel), with the spine, arms and hands set on top as humanoid muscles.
/// Repair, tap and pick-up are the library's Fixing_Kneeling, Interact and PickUp_Table, copied as loops (as imported
/// they play once and freeze). To tune: change a number below, run the menu, then Port > Preview Work Animations.
/// </summary>
public static class WorkAnimationsBuilder
{
    const string AnimFbx = "Assets/_Project/Art/ThirdParty/Quaternius/Animations/UAL1_Standard.fbx";
    const string ClipFolder = "Assets/_Project/Art/Animations/Work";
    const string AssetPath = "Assets/_Project/Art/Animations/Resources/WorkAnimations.asset";

    [InitializeOnLoadMethod]
    static void BuildIfMissing()
    {
        if (Application.isBatchMode) return;
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (AssetDatabase.LoadAssetAtPath<WorkAnimations>(AssetPath) == null) Build();
        };
    }

    public static void BuildBatch() => Build();

    [MenuItem("Port/Build Work Animations")]
    public static void Build()
    {
        var clips = AssetDatabase.LoadAllAssetsAtPath(AnimFbx).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview__")).ToArray();
        AnimationClip Lib(string n) => clips.FirstOrDefault(c => c.name == n || c.name.EndsWith("|" + n));
        var idle = Lib("Idle_Loop");
        if (idle == null) { Debug.LogError("[WorkAnimations] Idle_Loop not found in " + AnimFbx); return; }
        var sword = Lib("Sword_Attack");
        if (sword == null) { Debug.LogError("[WorkAnimations] Sword_Attack not found in " + AnimFbx); return; }

        MovementPrototypeBuilder.EnsureFolder(ClipFolder);
        MovementPrototypeBuilder.EnsureFolder(System.IO.Path.GetDirectoryName(AssetPath).Replace('\\', '/'));

        var set = AssetDatabase.LoadAssetAtPath<WorkAnimations>(AssetPath);
        if (set == null) { set = ScriptableObject.CreateInstance<WorkAnimations>(); AssetDatabase.CreateAsset(set, AssetPath); }

        set.shovel = Save(Keyed("Work_Shovel", 1.5f, Shovel(sword)));
        set.lever = Save(Keyed("Work_LeverPull", 1.0f, LeverPull(idle)));
        set.wheel = Save(Keyed("Work_Wheel", 1.6f, Wheel(idle)));
        set.morse = Save(Keyed("Work_Morse", 0.8f, Morse(idle)));
        set.repair = Save(Looped("Work_Repair", Lib("Fixing_Kneeling")));
        set.tap = Save(Looped("Work_Tap", Lib("Interact")));
        set.pickUp = Save(Looped("Work_PickUp", Lib("PickUp_Table")));

        EditorUtility.SetDirty(set);
        AssetDatabase.SaveAssets();
        Debug.Log("[WorkAnimations] Built shovel, lever, wheel, Morse, repair, tap and pick-up loops into " + AssetPath);
    }

    // ---------- The poses ----------
    // Each loop is a few keys. A key is a whole-body pose sampled from a library clip at a time (so hips, legs and the
    // body's rotation always belong together), with some muscles set on top. The numbers are read off real library
    // poses (Logs/WorkPreview/muscles.txt from Port > Preview Work Animations). For this rig:
    //   Arm Front-Back   -1 = straight out in front (Push_Loop), +0.2 = hanging at the side (Idle_Loop)
    //   Arm Down-Up      +0.9 with Front-Back -1 = level with the shoulder (Push_Loop), -0.5 = hanging (Idle_Loop)
    //   Forearm Stretch   1 = straight elbow, 0.1 = bent tight (Driving_Loop)
    //   Chest / UpperChest Front-Back: more negative bends forward (Idle -0.27/-0.53, Crouch_Idle -0.8/-1.6)
    //   Head Nod Down-Up: negative looks down
    // The library never moves Spine Front-Back; leave it alone. Bending the chest moves the body's centre, so a key that
    // bends it a lot can tilt the whole body forward (lean, degrees) to keep the hips and legs upright.
    // The loop closes on its own: the first key is repeated at the end.

    /// <summary>
    /// Boiler, both hands on the shovel (CrewVisual runs the handle from the right hand down through the left): drive the
    /// blade into the coal heap in front of the furnace, lift, pitch it forward into the firebox, back down.
    /// Targets (Logs/WorkPreview/muscles.txt prints the blade's end per frame, in metres from the feet): scoop, blade
    /// about 0.45 forward and 0.4 up, in the heap (ShipDeckBuilder's CoalHeap, top 0.42 m); throw, blade about 1 m
    /// forward at the firebox mouth (0.3-1.2 m up). The stance's shoulders sit at about 1.2 m, so a lower scoop would
    /// need a deeper crouch, not just arm muscles.
    /// For this rig's arms: Down-Up -1 with Front-Back -0.55..-1 points the arm forward and down in front of the body;
    /// Front-Back -1 is level with the shoulder. With the arm hanging, Front-Back only twists it.
    /// </summary>
    static Key[] Shovel(AnimationClip sword)
    {
        // Sword_Attack's first frame: knees bent, feet apart, leaning in. A worker's stance. A lean tilts the whole body,
        // legs too, so the thighs swing forward by about as much (the stance's own 0.05 / 0.47, + 0.3 at 18 degrees).
        Key Stance(float t, float lean = 0f) => new Key(t, sword, 0f, lean)
            .S("Left Upper Leg Front-Back", 0.05f + lean / 60f).S("Right Upper Leg Front-Back", 0.47f + lean / 60f);
        return new[]
        {
            // Scoop: bent over, right fist back by the hip, left arm reaching down the handle into the heap.
            Stance(0f, 18f).S("Spine Front-Back", -1f).S("Chest Front-Back", -1.1f).S("UpperChest Front-Back", -1.4f).S("Head Nod Down-Up", -0.3f)
                .S("Right Arm Down-Up", -0.4f).S("Right Arm Front-Back", 0.2f).S("Right Forearm Stretch", 0.3f).S("Right Hand Down-Up", 0f)
                .S("Left Arm Down-Up", -0.6f).S("Left Arm Front-Back", -0.62f).S("Left Forearm Stretch", 1f).S("Left Hand Down-Up", 0f),
            // Lift: straightening up, the load coming up level.
            Stance(0.45f, 8f).S("Spine Front-Back", -0.5f).S("Chest Front-Back", -0.8f).S("UpperChest Front-Back", -0.9f).S("Head Nod Down-Up", -0.2f)
                .S("Right Arm Down-Up", -0.4f).S("Right Arm Front-Back", 0.2f).S("Right Forearm Stretch", 0.3f).S("Right Hand Down-Up", 0f)
                .S("Left Arm Down-Up", -0.6f).S("Left Arm Front-Back", -0.7f).S("Left Forearm Stretch", 1f).S("Left Hand Down-Up", 0f),
            // Throw: right fist up by the chest, left arm out in front and below it, the blade pitched into the firebox.
            Stance(0.75f).S("Chest Front-Back", -0.5f).S("UpperChest Front-Back", -0.5f).S("Head Nod Down-Up", 0f)
                .S("Right Arm Down-Up", -0.05f).S("Right Arm Front-Back", -0.6f).S("Right Forearm Stretch", 0.45f).S("Right Hand Down-Up", 0f)
                .S("Left Arm Down-Up", -0.35f).S("Left Arm Front-Back", -0.9f).S("Left Forearm Stretch", 0.95f).S("Left Hand Down-Up", 0f),
            // Back down for the next load.
            Stance(1.1f, 10f).S("Spine Front-Back", -0.6f).S("Chest Front-Back", -0.9f).S("UpperChest Front-Back", -1.1f).S("Head Nod Down-Up", -0.25f)
                .S("Right Arm Down-Up", -0.4f).S("Right Arm Front-Back", 0.1f).S("Right Forearm Stretch", 0.35f).S("Right Hand Down-Up", 0f)
                .S("Left Arm Down-Up", -0.6f).S("Left Arm Front-Back", -0.68f).S("Left Forearm Stretch", 1f).S("Left Hand Down-Up", 0f),
        };
    }

    /// <summary>Doors: both hands up on the lever's knob, haul it down to the waist leaning into it, let it ride back up.</summary>
    static Key[] LeverPull(AnimationClip idle)
    {
        return new[]
        {
            new Key(0f, idle).Both("Arm Down-Up", 1.05f).Both("Arm Front-Back", -0.85f).Both("Forearm Stretch", 0.95f).Both("Hand Down-Up", 0f)
                .S("Chest Front-Back", -0.2f).S("Head Nod Down-Up", 0.1f),
            new Key(0.45f, idle).Both("Arm Down-Up", -0.6f).Both("Arm Front-Back", -0.45f).Both("Forearm Stretch", 0.55f).Both("Hand Down-Up", 0f)
                .S("Chest Front-Back", -0.6f).S("UpperChest Front-Back", -0.75f).S("Head Nod Down-Up", -0.25f),
            new Key(0.65f, idle).Both("Arm Down-Up", -0.15f).Both("Arm Front-Back", -0.65f).Both("Forearm Stretch", 0.55f).Both("Hand Down-Up", 0f)
                .S("Chest Front-Back", -0.55f).S("UpperChest Front-Back", -0.7f).S("Head Nod Down-Up", -0.2f),
        };
    }

    /// <summary>Wheel: both hands on the spokes at chest height, elbows bent, working it hand over hand.</summary>
    static Key[] Wheel(AnimationClip idle)
    {
        Key Grip(float t) => new Key(t, idle).Both("Arm Front-Back", -0.8f).Both("Forearm Stretch", 0.65f).Both("Hand Down-Up", 0f)
            .S("Head Nod Down-Up", -0.1f);
        return new[]
        {
            Grip(0f).S("Left Arm Down-Up", 0.4f).S("Right Arm Down-Up", 0.05f).S("Chest Twist Left-Right", 0.1f),
            Grip(0.8f).S("Left Arm Down-Up", 0.05f).S("Right Arm Down-Up", 0.4f).S("Chest Twist Left-Right", -0.1f),
        };
    }

    /// <summary>Wireless: bent over the desk, eyes on the set, the right hand tapping the key (dit, dit, dah), the left resting.</summary>
    static Key[] Morse(AnimationClip idle)
    {
        // Tilting the body forward keeps the feet under the hips while the chest bends over the desk.
        Key Desk(float t, float wrist) => new Key(t, idle, 0f, 15f)
            .S("Chest Front-Back", -0.8f).S("UpperChest Front-Back", -1.0f).S("Head Nod Down-Up", -0.45f)
            .S("Right Arm Down-Up", -0.45f).S("Right Arm Front-Back", -0.45f).S("Right Forearm Stretch", 0.35f).S("Right Hand Down-Up", wrist)
            .S("Left Arm Down-Up", -0.5f).S("Left Arm Front-Back", -0.4f).S("Left Forearm Stretch", 0.3f);
        const float Up = 0.4f, Down = -0.4f;
        return new[]
        {
            Desk(0f, Up), Desk(0.08f, Down), Desk(0.16f, Up), Desk(0.24f, Down), Desk(0.32f, Up),
            Desk(0.42f, Down), Desk(0.62f, Down), Desk(0.7f, Up),
        };
    }

    // ---------- Making the clips ----------

    /// <summary>One pose in a keyed loop: a library clip sampled at a time, some muscles set on top, an optional body lean.</summary>
    class Key
    {
        public readonly float t, at, lean;
        public readonly AnimationClip from;
        public readonly Dictionary<string, float> set = new Dictionary<string, float>();
        public Key(float t, AnimationClip from, float at = 0f, float lean = 0f) { this.t = t; this.from = from; this.at = at; this.lean = lean; }
        public Key S(string muscle, float v) { set[muscle] = v; return this; }
        public Key Both(string part, float v) => S("Left " + part, v).S("Right " + part, v);
        public Key At(float newT) { var k = new Key(newT, from, at, lean); foreach (var kv in set) k.set[kv.Key] = kv.Value; return k; }
    }

    static readonly string[] RootQ = { "RootQ.x", "RootQ.y", "RootQ.z", "RootQ.w" };

    /// <summary>Blends the keys into a loop: every curve the library clips have, plus every muscle a key sets.</summary>
    static AnimationClip Keyed(string name, float length, Key[] keys)
    {
        var all = keys.Append(keys[0].At(length)).ToArray();
        var clip = new AnimationClip { name = name, frameRate = 30f };

        var bindings = new Dictionary<string, EditorCurveBinding>();
        foreach (var k in all)
        {
            foreach (var b in AnimationUtility.GetCurveBindings(k.from)) bindings[b.path + "|" + b.propertyName] = b;
            foreach (var m in k.set.Keys) bindings["|" + m] = EditorCurveBinding.FloatCurve("", typeof(Animator), m);
        }

        // The body's rotation per key, with its lean, kept on the same side of the quaternion sphere as the key before.
        var rootQ = new Quaternion[all.Length];
        for (int i = 0; i < all.Length; i++)
        {
            var k = all[i];
            float C(string p)
            {
                var c = AnimationUtility.GetEditorCurve(k.from, EditorCurveBinding.FloatCurve("", typeof(Animator), p));
                return c != null ? c.Evaluate(k.at) : (p == "RootQ.w" ? 1f : 0f);
            }
            var q = Quaternion.Euler(k.lean, 0f, 0f) * new Quaternion(C("RootQ.x"), C("RootQ.y"), C("RootQ.z"), C("RootQ.w"));
            if (i > 0 && Quaternion.Dot(q, rootQ[i - 1]) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
            rootQ[i] = q;
        }

        foreach (var b in bindings.Values)
        {
            int rq = b.path == "" ? System.Array.IndexOf(RootQ, b.propertyName) : -1;
            var frames = new Keyframe[all.Length];
            for (int i = 0; i < all.Length; i++)
            {
                var k = all[i];
                float v;
                if (rq >= 0) v = rootQ[i][rq];
                else if (b.path == "" && k.set.TryGetValue(b.propertyName, out var s)) v = s;
                else { var c = AnimationUtility.GetEditorCurve(k.from, b); v = c != null ? c.Evaluate(k.at) : 0f; }
                frames[i] = new Keyframe(k.t, v);
            }
            var curve = new AnimationCurve(frames);
            for (int i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
            AnimationUtility.SetEditorCurve(clip, b, curve);
        }
        MakeLoop(clip);
        return clip;
    }

    /// <summary>An exact copy of a library clip, set to loop.</summary>
    static AnimationClip Looped(string name, AnimationClip source)
    {
        if (source == null) { Debug.LogWarning("[WorkAnimations] Missing library clip for " + name); return null; }
        var clip = new AnimationClip { name = name, frameRate = source.frameRate };
        foreach (var b in AnimationUtility.GetCurveBindings(source))
            AnimationUtility.SetEditorCurve(clip, b, AnimationUtility.GetEditorCurve(source, b));
        MakeLoop(clip);
        return clip;
    }

    static void MakeLoop(AnimationClip clip)
    {
        var s = AnimationUtility.GetAnimationClipSettings(clip);
        s.loopTime = true;
        s.loopBlend = true;
        s.keepOriginalOrientation = true;
        s.keepOriginalPositionY = true;
        s.keepOriginalPositionXZ = true;
        s.loopBlendOrientation = true;
        s.loopBlendPositionY = true;
        s.loopBlendPositionXZ = true;
        AnimationUtility.SetAnimationClipSettings(clip, s);
    }

    /// <summary>Writes (or overwrites in place, so references survive) the clip as an .anim asset.</summary>
    static AnimationClip Save(AnimationClip clip)
    {
        if (clip == null) return null;
        string path = $"{ClipFolder}/{clip.name}.anim";
        var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (existing == null) { AssetDatabase.CreateAsset(clip, path); return clip; }
        EditorUtility.CopySerialized(clip, existing);
        existing.name = clip.name;
        EditorUtility.SetDirty(existing);
        return existing;
    }
}
