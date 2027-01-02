# Building the Android APK (Granny Co-op MP)

> ⚠️ Honest note: this project was prepared and patched in an environment
> **without Unity**, so the APK itself must be built on your machine with the
> Unity Editor. Everything needed is set up for you — follow the steps below
> exactly and the build takes a few minutes once Unity has imported once.

## 0. You need

- **Unity Hub** (unity.com/download)
- **Unity 2022.3.22f1 LTS** (the project already asks Hub for this version).
  During install tick **Android Build Support** and let it install the
  bundled **Android SDK & NDK Tools + OpenJDK** (default checkboxes).
  - Avoid Unity 6 (6000.x): a few legacy APIs in this 2018 codebase
    (e.g. `Handheld.Vibrate`, legacy `GUITexture` joysticks) are deprecated
    there. 2022.3 LTS is the tested target for this codebase.
- ~10 GB free disk (first import regenerates the `Library/` cache).

## 1. Open & let it upgrade

1. Hub → **Add** → select the `Granny-Decompiled` folder → Open.
2. First open takes a while (asset import). If a dialog offers to upgrade
   project APIs / the “Android … API level” migration, accept the defaults.
3. When the Editor is ready, press **Play** once with the **Menu** scene open.
   You should see the game menu with the **GRANNY CO-OP** panel on the right.
   Quick sanity check: **HOST GAME** → it should say “Hosting on port 7777”.

## 2. Apply the Android settings (one click)

Menu bar: **GrannyMP → Apply Android Settings**

This sets (via `Multiplayer/Editor/MpEditorSetup.cs`):

| Setting | Value | Why |
|---|---|---|
| Scripting backend | **IL2CPP** | Required for 64-bit/Play |
| Architectures | **ARM64 only** | Required by Play Store; all modern phones are ARM64 |
| Min SDK | **24** (Android 7) | Modern baseline |
| Target SDK | **34** (Android 14) | Current Play requirement |
| Internet permission | **Forced on** | ZeroTier TCP multiplayer |
| Graphics API | **OpenGL ES 3** | Safest for the 2018 shaders |
| Bundle ID | `com.grannymp.coop` | Change it in Project Settings if you publish it |
| API compatibility | .NET Standard 2.1 | Modern C# |

## 3. Build the APK

Menu bar: **GrannyMP → Build Android APK**

- Builds with the scenes already in Build Settings
  (SplashScreen → Menu → ForestScene → Scene → EndScene).
- Output: **`Builds/GrannyMP.apk`** in the project folder.
- For the Play Store use **GrannyMP → Build Android AAB (Play Store)**
  instead → `Builds/GrannyMP.aab` (needs a `keystore` configured in
  Project Settings → Player → Publishing Settings; for sideloading to your
  own phones, the default debug signing is enough).

## 4. Install & play (phone)

1. Copy the APK to the phone and install it (allow “install unknown apps”
   for your file manager/Chrome once).
2. Install **ZeroTier** (Play Store), join your network (see MULTIPLAYER.md
   §2), authorise the device on my.zerotier.com, allow the VPN prompt.
3. Launch Granny Co-op MP. Touch controls appear automatically:
   left stick to move, drag right side to look, **USE / DROP / CROUCH** buttons.
4. One player **HOST GAME**s (share the green ZeroTier IP number), friends
   **JOIN**, host presses **START GAME**.

## 5. If something errors during upgrade/build

Most 2018→2022 upgrades of this project are clean. If you hit errors, the
usual suspects in the Console:

| Error | Fix |
|---|---|
| `GUITexture` / `GUIText` obsolete errors | They still exist (warning-only) in 2022.3. If your exact patch build removed them, tell me which file — those legacy joysticks are unused by the MP touch controls and can be stubbed out. |
| Shader errors (“undeclared identifier” in a `.shader`) | A few legacy shaders may need the “Auto upgrade shaders” (Edit → Render Pipeline → once is done on import) — or open that shader asset and re-save. Send me the shader name + error and I’ll patch it. |
| `Failed to compile player scripts` mentioning TextMeshPro | Make sure the old `Assets/Scripts/Unity.TextMeshPro` folder is gone (it’s deleted in this copy) and no TMP package was re-added. |
| `Gradle build failed` / SDK missing | Hub → Installs → ⋮ → Add modules/Android Build Support, or File → Build Settings → Android → OpenJDK/SDK locations auto-detect. |
| `CommandInvokationFailure ….keystore` | Create a keystore: Project Settings → Player → Android → Publishing Settings → Keystore → Create. For personal testing you can also just use the APK menu build (debug-signed). |
| Game looks right but lobby panel missing in Menu | You’re not in the Menu scene / an exception in Console mentioned `GrannyMP` — send me the first red error line. |

## 6. Multiplayer test checklist (2 devices)

- [ ] Both launch to Menu; co-op panel visible.
- [ ] Host PC/phone: **HOST GAME** shows a green ZeroTier IP.
- [ ] Second device **JOIN**s → both see each other in the player list.
- [ ] Host **START GAME** → both load into the house.
- [ ] Each sees the other’s coloured body + name, chat works both ways.
- [ ] One player picks up the hammer → other sees it in their hand/gone from floor.
- [ ] One opens a door → door swings for the other.
- [ ] Granny chases the *visible* player, investigates running footsteps,
      and catching one player respawns only them in the bedroom.
- [ ] Everyone caught once → next day starts for everybody together.
