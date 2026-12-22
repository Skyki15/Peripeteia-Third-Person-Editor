# Third Person Editor

BepInEx mod for the game Peripeteia. Set up the third-person camera live in the game; Marie turns to face where you aim.

**Download:** [Third Person Editor on ModDB](https://www.moddb.com/games/peripeteia/addons/third-person-editor)

See [README.txt](README.txt) for the full guide, settings and changelog.

## Install

Requires BepInEx 6 bleeding edge build 793 (`BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793+dbc82f0.zip` from https://builds.bepinex.dev/projects/bepinex_be). BepInEx 5 and the Mono versions don't work: the game is IL2CPP.

Put `ThirdPerson.dll` into `Peripeteia\BepInEx\plugins\ThirdPerson\`.

## Building

```
dotnet build -c Release -p:GameDir="C:\path\to\Peripeteia"
```

The game folder must have BepInEx installed and started once (for the `BepInEx\interop` assemblies). The build copies the mod into `BepInEx\plugins\ThirdPerson`.

## License

MIT
