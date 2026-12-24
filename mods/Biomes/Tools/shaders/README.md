# Biomes.shaders

Biomes' own shaders (`mods/Biomes/Shaders/*.shader`) are built by the Unity editor into one asset bundle, shipped inside
`Biomes.dll` (`tools/package-biomes.sh`; a `Biomes.shaders` file next to the plugin is used instead). Without it Biomes falls back to the game's Standard
shader (and duplicated leaf backs).

- Editor: Unity **2022.3.12f1** (the game's version) with **Windows Build Support (Mono)**. A Linux editor works: it
  compiles the D3D11 programs the Windows game (also under Proton) uses.
- Project: an empty Unity project with `Assets/Shaders/` = `mods/Biomes/Shaders/` and `Assets/Editor/Build.cs` =
  `Tools/shaders/Editor/Build.cs`.
- `BiomesFade.cginc` is shared by two of them and lies beside them.
- Build (batchmode, needs a signed-in Unity licence):

      Unity -batchmode -nographics -quit -projectPath <project> -buildTarget Win64 -executeMethod Build.Bundles -logFile build.log

  The log ends with `BIOMES BUILD OK ...`; the bundle is `<project>/Bundles/biomesshaders`: copy it as `Biomes.shaders`.
