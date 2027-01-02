GRANNY MP - FIXPACK v5 (supersedes v4)
=====================================

ROOT CAUSE (one single problem, not 999):
Packages/manifest.json must contain com.unity.ugui with the version YOUR
Unity ships embedded:
  - Unity 6.x ......... "com.unity.ugui": "2.0.0"
  - Unity 2022.3.x .... "com.unity.ugui": "1.0.0"
v4 wrongly used 1.0.0 for everyone. On Unity 6 that version does not
resolve, Package Manager fails, and UnityEngine.UI stays missing ->
all the CS0234/CS0246 errors. v5 fixes the version.

The [PathTracer] lines in the Console are NOT errors. Unity 6 pathfinding
messages while a scene loads. Ignore them.

OPTION A - let Unity do it (recommended, no file editing):
1. Open the project (ignore the errors for now).
2. Window > Package Manager.
3. Top-left dropdown: "Unity Registry". Search: Unity UI
4. Click Install. Wait for import/recompile. Errors -> 0.
(If a Package Manager error banner appears, screenshot that window.)

OPTION B - replace the manifest file:
1. Close Unity completely.
2. Check your version: Help > About (or Unity Hub).
   - Unity 6.x ....... use Packages\manifest.json from this pack (ugui 2.0.0)
   - Unity 2022.3.x .. use manifest-2022.3.json from this pack (ugui 1.0.0),
                         rename it to manifest.json
3. Copy it over  <project>\Packages\manifest.json
4. Delete  <project>\Packages\packages-lock.json  if it exists.
5. Reopen the project. No "Package Manager Error" dialog should appear.
   Wait for compile, press Ctrl+R, error counter should be 0.
6. Open Assets/Scene/1_Scenes/Menu.unity and press Play.

If you already applied v3, ONLY the manifest differs in v5 - the scripts
are unchanged.

STILL BROKEN? Send a screenshot of Window > Package Manager (In Project
list) - it shows exactly which packages Unity loaded.
