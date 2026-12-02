# Incubation changes (Dec 2026)

Mentor feedback fixes and polish, kept out of the README so they don't collide with "Where we left off".
Not yet tested in Play mode: open the project and check each one.

## Mentor feedback
- **Floor flicker:** the hull body and stern no longer share a top face with the cream bands (they z-fought); the stokehold grates have a dark pit under them.
- **Cinematic subtitles:** `UI/ThickOutline.cs` gives the opening and ending lines a solid eight-way outline and halo; darker backing; 40 pt.
- **The furnace:** a real 3D firebox in the boiler (`ShipDeckBuilder.BuildFurnace`, flames in `Environment/FurnaceFlames.cs`), fitted to Rabib's shovel loop: the mouth's front is at the throw's end (station z 0.7), the opening spans both work spots (x -0.9..0.9, 0.3-1.2 m up), double doors swing clear of the coal heap. `Editor/FurnaceUpgrade.cs` swaps it into the ShipDeck prefab by itself on first open (or **Port → Samprity → Upgrade Boiler Furnace**).
- **Door levers:** each knob glows red to green as it comes down, a lamp lights while someone's on it, an arrow shows up or down, a clunk at the bottom (`Stations/Doors.cs`).
- **Bots against walls:** bots walk to the real work spot and face the way it faces (`AI/BotBrain.ReachStation`).
- **Meter sounds:** a rising chime when the meters went up, a falling sting when they went down (`Audio/UiStingers.cs`, `ChoiceFeedback.MetersMoved`).
- **Seeing through the roof:** `RoofFade` keeps the floors above while the camera is under the ceiling.
- **Overlaps:** saloon chairs, galley line and crates, corridor box stack, boiler-room crates and barrels, bow barrels moved clear (builder and prefab); the coffee table lies along the sofa; the book set inside the bridge cabinet is hidden.
- **Captain's dialogue box:** navy card, brass edge, round portrait, larger type, keycap prompt (`UI/CaptainTalk.cs`, shapes in `UI/UiShapes.cs`).
- **Main menu sliders:** thicker track, bigger handle.

## Polish
- **Colour grades (after Firewatch):** each part has its own palette: Part 1 golden hour, Part 2 overcast and sickly, Part 3 red and violet (`Editor/RenderLookSetup.cs`). Re-applies itself once per editor; commit the `Art/PostFX/Mood_*.asset` files it rewrites.
- **Fog (after Manifold Garden):** per-part haze, amber, grey-green, red (`PartMood`, saved on the ShipDeck prefab).
- **Ship roll:** the camera rides the swell, 0.45° in Part 1 up to 1.2° in Part 3 (`Environment/ShipRoll.cs`; `ShipRoll.Enabled = false` turns it off).
- **Consequence notes (after Detroit):** "The crew will remember that." and similar slide in when an answer moves a meter by 4 or more (`UI/RememberNotes.cs`).

## A livelier crew
- **More chores:** 7 more chore spots, added at runtime (no prefab change): saloon coffee table and side table, a picture to straighten, the mess table, the galley fridge, a starboard bunk, a stokehold valve (`AI/BotChores.cs`). Breaks between chores are 0.8-2.2 s instead of 2-5 s, and a bot doesn't repeat the chore it just did.
- **Bots talk to each other:** a free bot sometimes walks over to a free crewmate within 9 m; they meet halfway, face each other and play the talking gesture (`CrewGestures.talk`) for 6-10 s, then go back to work, with a 18-40 s gap before their next chat (`AI/BotSocial.cs`). Anything urgent (an order, a repair, an ice warning, a whisper to the player) ends a chat at once. `BotSocial.Enabled = false` turns it off.

## Work animations
Rabib's keyed loops and two-handed shovel grip are untouched. To use motion capture instead, drop Mixamo clips (FBX for Unity, Without Skin, In Place) into `Art/ThirdParty/Mixamo/Work`: `Editor/WorkClipImporter.cs` copies each to `Art/Animations/Work/Mocap_*.anim` and uses it for its job (by file name). It never changes `WorkAnimationsBuilder` or the `Work_*.anim` files; **Build Work Animations** puts the keyed loops back, **Port → Use Mixamo Work Clips** puts the clips back. Add Mixamo to the credits once clips are in.
