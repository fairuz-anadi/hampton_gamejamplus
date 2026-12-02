Motion-captured work animations from Mixamo (mixamo.com, Adobe). Free for use in games; the raw files must not be
redistributed on their own, only inside the game.

How to add one:
1. On mixamo.com, pick any character, search the animation, tick "In Place" if it has that option.
2. Download: Format "FBX for Unity (.fbx)", Skin "Without Skin", 30 fps.
3. Drop the .fbx in this folder. Unity imports it as a looping Humanoid clip and rebuilds the work loops by itself
   (WorkClipImporter, or Port > Use Mixamo Work Clips). The Console lists which job got which clip.

The file name says which job it is for:
  shovel / dig -> Boiler      lever / pull -> Doors      wheel / steer -> Wheel
  typ / morse / telegraph -> Wireless      repair / fix / kneel -> fixing a broken station
  wipe / clean / stir -> bots' chores      pick / lift / box -> bots picking things up
A job without a file keeps its old hand-keyed or library animation.
