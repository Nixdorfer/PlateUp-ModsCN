# lib

Reference-only assemblies (API signatures, **no code**) generated with
[JetBrains Refasmer](https://github.com/JetBrains/Refasmer) from the PlateUp! game files and the
Workshop libraries (Harmony, KitchenLib, PreferenceSystem). They exist only so the project
compiles in CI; they cannot run and are never copied into the build output.

To regenerate them from your own PlateUp! install:

```sh
dotnet tool install -g JetBrains.Refasmer.CliTool
refasmer -c --all -O lib "<PlateUp>/PlateUp_Data/Managed/Kitchen*.dll" ...
```
