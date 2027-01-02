# Granny Co-op Multiplayer (ZeroTier) — Setup & How To Play

This project started from the **bug-fixed `vita` branch** of
BasHeemskerk/Granny-Decompiled (Granny v1.2 decompiled to a Unity project),
got a fix-up pass so it opens in a modern Unity, and then grew a full
host-authoritative co-op layer:

- **Host / join over ZeroTier** (or any LAN) — no accounts, no servers.
- **Granny hunts the whole party**: she sees/hears/checks every player, chases
  the one she spotted, investigates noises (running, drops, gunshots), and
  catching *you* no longer ends the day for everyone.
- **Full world sync**: player positions, Granny + Spider, items (keys, hammer,
  crossbow, shotgun parts…), doors, bear traps, day progression, escape.
- **Player models with colours, floating nameplates, and in-game chat.**
- **Android touch controls** (left stick + drag-to-look + USE/DROP/CROUCH).

Single-player is untouched: ignore the lobby panel and the game plays exactly
as before.

---

## 1. Open the project (read BUILD-ANDROID.md for the Android build)

1. Install **Unity Hub** and **Unity 2022.3.22f1 (LTS)** — the project version
   file already points there. Newer 2022.3 patch versions are fine too.
2. Open `Granny-Decompiled` in Hub. First import is slow (the repo ships
   without a `Library/` folder on purpose — Unity regenerates it).
3. If Unity asks about upgrading old APIs, accept. Warnings are ok; errors are
   listed in the troubleshooting section at the bottom of BUILD-ANDROID.md.

## 2. ZeroTier network (one-time, ~3 minutes)

ZeroTier puts every phone/PC in your game on the same private virtual network,
so “connect to the host” is just connecting to an IP address.

1. Go to **my.zerotier.com** → create an account → **Create A Network**.
   Copy the 16-character **Network ID**.
2. On **every device** (PC + phones):
   - Install the ZeroTier client (desktop from zerotier.com; phone app from
     Play Store / App Store).
   - Join the network: desktop `zerotier-cli join <NetworkID>` or the GUI;
     phone app → Networks → `+` → paste the Network ID → connect.
   - **Android:** when asked, allow the VPN connection. Also disable battery
     optimisation for ZeroTier + this game (Settings → Apps → Battery →
     Unrestricted) or Android may kill the tunnel mid-game.
3. Back at my.zerotier.com → your network → **Members**: tick **Auth?** for
   each device. Authorised devices receive an IP like `192.168.192.x`
   (that column shows it).
4. Quick check: on a friend’s device, ping the host’s ZeroTier IP.

> No ZeroTier handy? Any normal LAN works the same way (host and clients on
> the same Wi-Fi/router). ZeroTier just makes it work over the internet.

## 3. Hosting / joining a co-op game

1. Everyone launches the game to the **main Menu**. A panel titled
   **“GRANNY CO-OP (ZeroTier Multiplayer)”** appears on the right side.
   (Set difficulty in the normal options menu *before* hosting — the host’s
   difficulty is used for everyone.)
2. Type your **name**, optionally cycle your **colour**.
3. **Host:** press **HOST GAME**. The panel lists your IPs — share your
   **ZeroTier IP** (green, first one) + port `7777` with your friends.
   The host should stay on this Menu screen until everyone joined.
4. **Friends:** type the host IP (+port 7777) → **JOIN**. You’ll be taken
   straight into the house and receive the current world state.
5. **Host:** when the player list on the right shows everyone, press
   **START GAME (host)**. Everyone loads into the house together.
   (Use START GAME, not the normal single-player Play button, while hosting.)
6. **Leave:** the **LEAVE MP** button (top-left in game) or **LEAVE** in the
   lobby. If the host leaves, the session ends for everyone.

Practical limits: 2–5 players is the sweet spot. The **host runs Granny’s AI**,
so pick the strongest device/connection as host, and keep it plugged in.

## 4. Controls

### Android (touch, automatic on phones/tablets)

| Control | What |
|---|---|
| Left thumbstick (floating) | Move (push fully to go fast) |
| Drag on right side | Look around |
| **USE** button | Pick up / interact (same as E / JoystickButton0) |
| **DROP** button | Drop held item (same as Space) |
| **CROUCH** button | Crouch / stand (quieter + harder for Granny to see) |
| **CHAT** button | Open chat box (system keyboard pops up) |

### PC (for hosting/testing)

| Key | What |
|---|---|
| WASD + mouse | Move / look (original PC controls) |
| E / Space | Interact / drop (original) |
| C or Left Ctrl | Crouch toggle |
| T or Enter | Toggle chat · Enter sends |
| F9 | Show/hide the touch UI overlay (for testing on PC) |

## 5. Co-op rules (how Granny & the day system behave with friends)

- **One catch ≠ day over.** If Granny catches *you*, you fade out, **drop what
  you were carrying**, and respawn in the bedroom. Your friends keep playing;
  doors you unlocked stay unlocked; items stay where they are.
- **5 personal catches = spectating.** After being caught 5 times you spectate
  (grey model, can still chat) until the next day starts.
- **Team day:** when *every* active player has been caught at least once, the
  next day begins for the whole team (original day-reset: items/doors reset,
  day counter advances — synchronised by the host).
- **Escape:** if *anyone* gets out (front door / car), everyone wins and the
  run ends on the end screen together.
- **Granny’s co-op brain (`MpGrannyDirector`):**
  - Her eye now checks **every** player (crouching and hiding change how
    easily she spots each of you, per-player).
  - She chases whoever she currently sees; loses you and searches your last
    known spot.
  - Running feet, dropped/thrown items and shots are **heard** and pull her
    over to investigate.
  - Shotgun/crossbow stuns from any player apply on the host’s Granny and
    replicate to everyone.
  - Bed/coffin/car hiding works per-player against her.
- **Sync:** player bodies (coloured models, names overhead), held/dropped
  items, door swings, placed bear traps, Granny/Spider position + animation,
  catches, days and escape — all replicated. Items use “last writer wins”
  with the host relaying, which is robust for a friendly co-op game.

## 6. Chat & names

- Names float above every remote player, tinted with their colour, with
  `[DOWN]` / `[SPEC]` states.
- Chat box: **CHAT** button (touch), **T**, or **Enter**. Messages & system
  notices (joins, catches, day changes) appear bottom-left.

## 7. Troubleshooting

| Symptom | Fix |
|---|---|
| “Connect failed” on join | Same ZeroTier network? Member authorised on the website? Host IP is the **ZeroTier** IP (192.168.192.x), game hosting (host still in Menu, port 7777). Router/AP isolation off. |
| Join works but black screen / stuck | Both players on the **same build**. Host: press START GAME. Rejoin once. |
| Can’t hear Granny footsteps on a client | Known: client-side Granny sound cues are approximated (her body/animations are synced). Host hears everything normally. |
| Item looks wrong/stuck for one player | Last-writer-wins sync can fight over an item two people grab at once: drop/re-pick it, or have the host’s next day-reset/snapshot clean it. |
| Spider only hunts the host | Known limitation: the decompiled Spider AI targets one player. Its position is synced and it can still catch anyone who walks into it. |
| Game closes when phone locks/app switch | Android battery optimisation for the game + ZeroTier (see §2). |
| Host phone screen sleeps | Keep host device awake/plugged in — it simulates Granny for everyone. |

## 8. Code map (where everything lives)

All new code is in `Assets/Scripts/Assembly-CSharp/Multiplayer/` (namespace
`GrannyMP`), created at runtime — **no scene editing was needed**:

| File | Role |
|---|---|
| `NetTransport.cs` | TCP host/client transport (threads → main-thread queues) |
| `NetManager.cs` | Session, handshake, roster, STATE stream, catch/day/escape rules |
| `MpGrannyDirector.cs` | Host-only: retargets Granny at the seen/heard player, noise, catch handling |
| `MpGrannySync.cs` | Host→clients Granny/Spider transform + animation replication |
| `MpWorldSync.cs` | Items/doors/traps registry (reflection over PickUp) + snapshot/delta sync |
| `MpPlayerModel.cs` | Procedural remote player bodies (swing/crouch/down animation) |
| `MpNameplate.cs` | Floating coloured nameplates |
| `MpTouchControls.cs` | Android stick + look-drag + USE/DROP/CROUCH buttons |
| `MpLobbyUI.cs` | Menu lobby (host/join) + in-game chat UI + UI helpers |
| `Editor/MpEditorSetup.cs` | Editor menus: Android settings + APK/AAB build |

Surgical patches to original scripts (all no-ops in single-player):

- `EnemyEye.cs` — multi-target vision, reports nearest seen player (`seenTarget`).
- `EnemyAIGranny.cs` — `seenTarget` field; catch/bed-catch guards for remote players.
- `endDay.cs`, `playerCaughtUnderBed.cs` — in MP, a catch respawns only that player.
- `MouseLook.cs` — `TouchLookDelta` for touch-drag looking.
- `Screen.lockCursor` → `Cursor.lockState` (13 spots) so the project compiles on modern Unity.

## 9. Fixes applied during the cleanup (“fix it”, step 1)

- Based the project on the upstream **`vita` branch** (the one with bugfixes),
  per the repo README.
- Removed the committed Unity `Library/`, `obj/`, `.vs/` caches (regenerated
  on open; keeps the download sane) and added a `.gitignore`.
- **Modernised `Packages/manifest.json`**: dropped the ancient Ads / Analytics
  / Purchasing / PostProcessing / TextMeshPro packages (the decompiled game
  code doesn’t use any of those APIs — checked), keeping only engine modules.
- **Removed the unused legacy TextMeshPro source folder** (48 files, used by
  no script or scene; it predates modern Unity’s text core).
- Replaced removed `Screen.lockCursor` API with `Cursor.lockState`.
- Editor version bumped to **2022.3.22f1 LTS** (see `ProjectVersion.txt`) and
  an editor tool (`GrannyMP/Apply Android Settings`) sets the Android player
  settings correctly for today’s Android (see BUILD-ANDROID.md).
