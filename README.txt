Third Person Editor 1.0.1 (Peripeteia)
======================================

Set up the game's third-person camera the way you like it, live, in an
editor (PageUp). Marie also turns to face where you aim.

CAMERA
- Distance, height and how far over her shoulder the camera sits.
- Her other shoulder, with an optional key to swap shoulders. Leaning
  (the game's lean keys) still puts the camera on the side you lean to.
- A separate camera position while aiming.
- Field of view.
- The camera stays where you set it while she runs. The game lets it
  drift up to half a metre behind her, and upward after she has dropped
  down from somewhere.
- The game still does the rest itself: keeping the camera out of walls,
  smoothing, and its zoom keys (= and -).

BODY AND HEAD
- Her whole body turns to face the crosshair, also while standing still
  (the game only turns her when she walks). While walking she steps
  sideways and backwards instead of turning away. You can make her face
  the crosshair only while standing, or turn it off.
- Sprinting only works while moving forward (also diagonally forward).
  Backwards or sideways she walks, still facing the crosshair. Running
  forward she faces the way she runs. This can be turned off.
- Her head looks along the crosshair, instead of turning to look into
  the camera when you swing it round in front of her.
- After a ledge grab she is stood up straight again (the game leaves her
  tipped over in third person).

BLOCKED SHOT X
- With a gun in third person, a red X shows where her shot would hit a
  wall or cover instead of what the crosshair is on. The camera over her
  shoulder can see past cover that her gun is still behind, and the shot
  starts at the gun. Move until the X goes away, then shoot.
- The gun's spread counts too: the X also shows when some of her shots
  could clip the edge of cover close to her.
- It can be switched off in the editor (Blocked shot X).

THE EDITOR (PageUp)
Open it in third person (opened in first person it switches to third
person until you close it). Everything changes live while you watch.
- Drag in the view to move the camera: left button = side and height,
  right button or mouse wheel = closer / further, middle button = look
  around. Or type metres into the X / Y / Z boxes (side, height, behind
  her).
- Arrow keys pick a line, Enter changes it, + and - nudge a value.
- H holds the aim, so you can set the aiming camera.
- T slows or stops time, C shows or hides the crosshair, M turns the mod
  on and off to compare with the game's own camera.
- R (or Delete) = Reset line, plus Reset all and Back to saved buttons.
- Save (Ctrl+S) writes your settings to the .cfg file. Unsaved changes
  last until you quit the game.

REQUIREMENTS
------------
- Peripeteia (Steam, PC).
- BepInEx 6 bleeding edge, build 793, Unity IL2CPP x64 (the version the
  mod was tested with). The file is
      BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793+dbc82f0.zip
  from https://builds.bepinex.dev/projects/bepinex_be
  BepInEx 5 and the "Unity.Mono" versions do NOT work: the game is IL2CPP.


INSTALLATION
------------
1. Open the game folder: in Steam, right-click Peripeteia > Manage >
   Browse local files (the folder with Peripeteia.exe in it).
2. Extract the BepInEx zip into that folder. Next to Peripeteia.exe there
   is now a BepInEx folder, a dotnet folder, winhttp.dll and
   doorstop_config.ini.
3. Start the game once, wait for the main menu, then quit. The first start
   takes a few minutes and needs an internet connection: BepInEx downloads
   Unity's engine libraries once and builds the files mods need from them.
   After that it works offline. A black console window with BepInEx's log
   opens together with the game; that is normal.
4. Extract this mod's zip into the game folder too, so the mod ends up at
       Peripeteia\BepInEx\plugins\ThirdPerson\ThirdPerson.dll
5. Start the game. The console (and BepInEx\LogOutput.log) now shows
       Third Person Editor 1.0.1 loaded - press PageUp in third person
       for the editor.

Steam Deck / Linux (Proton): BepInEx only loads with this in the game's
launch options (Steam > right-click Peripeteia > Properties > General >
Launch options):
    WINEDLLOVERRIDES="winhttp=n,b" %command%

To hide the console window: in BepInEx\config\BepInEx.cfg, under
[Logging.Console], set Enabled = false.


SETTINGS
--------
Everything is set in the editor (PageUp) and saved to
    BepInEx\config\community.peripeteia.thirdperson.cfg
The Mod Configurator (F9), if you have it, only shows the editor's key,
the size of its panel and the short messages at the top of the screen.


UNINSTALL
---------
Delete the folder BepInEx\plugins\ThirdPerson (and, if you like, the file
BepInEx\config\community.peripeteia.thirdperson.cfg).


CHANGELOG
---------
1.0.1  Works with the Metanoia game update of December 2026: the editor
       window and the blocked-shot marker work again.
1.0.0  First public release.
