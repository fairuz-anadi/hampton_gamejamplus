using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The crew talk to each other. A bot with nothing urgent to do (between chores, or idling) sometimes walks over to a
/// nearby crewmate who's also free; they meet halfway, face each other and talk (the library's Idle_Talking_Loop via
/// CrewGestures, laid over their own animator) for a few seconds, then go back to work. (Incubation: "increase
/// people's activities": the deck should feel lived in.) Anything urgent ends a chat at once: BotBrain only asks here
/// once orders, repairs, ice warnings and sabotage are dealt with. Owner: Anadi.
///   BotBrain.Think:  if (BotSocial.Tick(this)) return;   (busy talking)
///                    ... BotSocial.Offer(this);          (free: maybe start a chat)
/// </summary>
public static class BotSocial
{
    /// <summary>Turn chatting off (e.g. a test that needs bots to stay on their chores).</summary>
    public static bool Enabled = true;

    const float FreeWindow = 0.6f;          // seconds since a bot last reached the "free" branch: it counts as free
    const float Reach = 9f;                 // metres: how far a bot will walk to chat
    const float StartChance = 0.12f;        // per think (0.2 s) while free and rested
    const float MeetGap = 0.65f;            // half the distance between the two when they talk
    const float WalkPatience = 8f;          // give up if they can't meet in this long

    class State
    {
        public BotBrain partner;
        public Vector3 meet;
        public float lastFree = -10f, cooldownUntil, chatUntil = -1f, startedAt;
        public CrewGestures.Player gesture;
    }

    static readonly Dictionary<BotBrain, State> states = new Dictionary<BotBrain, State>();

    /// <summary>The bot is in a conversation (walking to it or talking). Call where an idle bot would do chores.</summary>
    public static bool Tick(BotBrain bot)
    {
        var s = Get(bot);
        s.lastFree = Time.time;
        if (s.partner == null) return false;
        if (!Enabled || s.partner == null || !Free(s.partner) || Time.time - s.startedAt > WalkPatience + 12f) { End(bot); return false; }

        var mover = bot.Mover;
        bool here = BotMover.FlatDistance(bot.transform.position, s.meet) <= 0.35f;
        if (!here)
        {
            mover?.GoTo(s.meet, 0.25f);
            if (Time.time - s.startedAt > WalkPatience) { End(bot); return false; }
            return true;
        }
        mover?.Stop();

        // Face the other one, and talk once both have arrived.
        var other = s.partner.transform.position - bot.transform.position;
        other.y = 0f;
        if (other.sqrMagnitude > 0.001f)
            bot.transform.rotation = Quaternion.RotateTowards(bot.transform.rotation, Quaternion.LookRotation(other), 400f * 0.2f);
        var ps = Get(s.partner);
        bool bothHere = BotMover.FlatDistance(s.partner.transform.position, ps.meet) <= 0.35f;
        if (bothHere && s.chatUntil < 0f)
        {
            s.chatUntil = ps.chatUntil = Time.time + Random.Range(6f, 10f);
        }
        if (s.chatUntil > 0f && s.gesture == null)
        {
            var g = CrewGestures.Load();
            var anim = bot.GetComponentInChildren<Animator>();
            if (g != null && g.talk != null && anim != null) s.gesture = new CrewGestures.Player(anim, g.talk, true, 0.3f);
        }
        if (s.chatUntil > 0f && Time.time > s.chatUntil) { End(bot); return false; }
        return true;
    }

    /// <summary>A free, rested bot may start a chat with the nearest free crewmate. Call where it would loiter.</summary>
    public static void Offer(BotBrain bot)
    {
        if (!Enabled || bot == null) return;
        var s = Get(bot);
        s.lastFree = Time.time;
        if (s.partner != null || Time.time < s.cooldownUntil || Random.value > StartChance) return;

        BotBrain best = null;
        float bestD = Reach;
        foreach (var kv in states)
        {
            var o = kv.Key;
            if (o == null || o == bot || kv.Value.partner != null || Time.time < kv.Value.cooldownUntil || !Free(o)) continue;
            if (Mathf.Abs(o.transform.position.y - bot.transform.position.y) > 0.5f) continue;
            float d = BotMover.FlatDistance(o.transform.position, bot.transform.position);
            if (d < bestD) { bestD = d; best = o; }
        }
        if (best == null) return;

        // Meet halfway, a little apart, each on the walkable deck.
        var a = bot.transform.position; var b = best.transform.position;
        var mid = (a + b) * 0.5f;
        var dir = b - a; dir.y = 0f;
        dir = dir.sqrMagnitude > 0.01f ? dir.normalized : bot.transform.forward;
        var os = Get(best);
        s.partner = best; os.partner = bot;
        s.meet = BotMover.OnNavMesh(mid - dir * MeetGap, 1.5f);
        os.meet = BotMover.OnNavMesh(mid + dir * MeetGap, 1.5f);
        s.startedAt = os.startedAt = Time.time;
        s.chatUntil = os.chatUntil = -1f;
    }

    /// <summary>Is in a chat with someone (CrewWhispers and the like can leave them alone).</summary>
    public static bool IsChatting(BotBrain bot) => bot != null && states.TryGetValue(bot, out var s) && s.partner != null;

    static bool Free(BotBrain b) => b != null && b.isActiveAndEnabled && states.TryGetValue(b, out var s) && Time.time - s.lastFree <= FreeWindow;

    static State Get(BotBrain bot)
    {
        if (!states.TryGetValue(bot, out var s)) states[bot] = s = new State();
        return s;
    }

    static void End(BotBrain bot)
    {
        if (bot == null || !states.TryGetValue(bot, out var s)) return;
        var partner = s.partner;
        Stop(s);
        if (partner != null && states.TryGetValue(partner, out var ps) && ps.partner == bot) Stop(ps);
    }

    static void Stop(State s)
    {
        s.gesture?.Dispose();
        s.gesture = null;
        s.partner = null;
        s.chatUntil = -1f;
        s.cooldownUntil = Time.time + Random.Range(18f, 40f);
    }

    static readonly List<BotBrain> ending = new List<BotBrain>();

    /// <summary>
    /// Every frame (BotSocialRunner): keeps the talking gestures blending smoothly (BotBrain only thinks every 0.2 s),
    /// and ends any chat whose bot was called away to something urgent, so nobody keeps talking while they work.
    /// </summary>
    public static void Frame()
    {
        ending.Clear();
        foreach (var kv in states)
        {
            var s = kv.Value;
            if (s.gesture != null && !s.gesture.Tick()) s.gesture = null;
            // Destroyed (a scene change), or called away to an order, a repair or an ice warning.
            if (kv.Key == null || (s.partner != null && !Free(kv.Key))) ending.Add(kv.Key);
        }
        foreach (var b in ending)
        {
            var s = states[b];
            var partner = s.partner;
            Stop(s);
            if (partner != null && states.TryGetValue(partner, out var ps)) Stop(ps);
            if (b == null) states.Remove(b); // a destroyed bot: forget it (the key object itself is still valid)
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        foreach (var s in states.Values) s.gesture?.Dispose();
        states.Clear();
    }
}
