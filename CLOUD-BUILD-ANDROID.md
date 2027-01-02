# Build GrannyMP.apk in the cloud (GitHub Actions + GameCI)

Your PC does **not** need to build anything. GitHub's servers run Unity
2022.3.22f1 and produce `GrannyMP.apk` as a downloadable artifact.
One-time setup ≈ 10 minutes. First build ≈ 20–40 minutes (later ones faster).

---

## Step 1 — Get your Unity Personal license file (on your PC, ~3 min)

1. Make sure **Unity Hub is installed and you are logged in** with your Unity ID.
2. Open **PowerShell** and run (this opens your browser to activate the free Personal license):

```powershell
& "C:\Program Files\Unity Hub\Unity Hub.exe" --headless license --activate
```

3. In the browser: sign in → activate the **Personal** license → return to PowerShell.
4. Encode the license file and copy it straight to your clipboard:

```powershell
[Convert]::ToBase64String([IO.File]::ReadAllBytes("C:\ProgramData\Unity\licenses\Unity_lic.ulf")) | Set-Clipboard
```

You now have the `UNITY_LICENSE` secret value on your clipboard.

> If the license file path differs, search for `Unity_lic.ulf` under
> `C:\ProgramData\Unity\licenses\` — that's the file to encode.

---

## Step 2 — Put the project on GitHub (~5 min)

1. Go to **github.com → New repository** → name it `GrannyMP` → Create (Private is fine).
2. Easiest upload: install **GitHub Desktop** → clone the empty repo →
   copy the **contents of the extracted FULL-READY folder** into it
   (including the hidden `.github` folder from this pack) →
   **Commit** everything → **Push**.
   - Do **not** include a `Library` folder (the FULL-READY zip has none — keep it that way).
   - Every single file must be under GitHub's 100 MB per-file limit (they are).

Alternative: push with git from a terminal if you prefer.

---

## Step 3 — Add the license secret (~1 min)

In your repo: **Settings → Secrets and variables → Actions → New repository secret**

- **Name:** `UNITY_LICENSE`
- **Value:** paste (Ctrl+V) — it's already on your clipboard from Step 1

---

## Step 4 — Run the build

**Actions tab → "Build Android APK" → Run workflow → Run workflow.**

Or just push to `main` — it triggers automatically.

When the run finishes green (~20–40 min first time), scroll to the bottom
of the run page → **Artifacts → GrannyMP-APK** → download → unzip →
you have **`GrannyMP.apk`**. Copy it to your phone and install.
(May need to allow "install from unknown sources" for your browser/files app.)

---

## Troubleshooting

| Symptom | Fix |
|---|---|
| `No valid license` / license errors in log | Secret missing or truncated. Re-run Step 1.4 and paste again — the whole string, one line. |
| `Unity license activation failed` on first run | Delete the secret and re-add; Personal licenses sometimes need one activation per machine profile. |
| Workflow not listed in Actions | The `.github/workflows/build-android.yml` file didn't get pushed (hidden folders are easy to miss when copying). Re-copy it and push again. |
| Build fails in `MpBuildAndroid` | Open the run log → search `MpBuildAndroid:` — it prints the BuildSummary result and error count. |
| Red `CS0234 UnityEngine.UI` errors | Wrong Unity version. This workflow pins **2022.3.22f1** + uGUI 1.0.0 in the manifest — don't change one without the other. |

## Local build instead (if you ever prefer your own PC)

Unity Hub → add **Android Build Support** module → open project →
menu **GrannyMP → Apply Android Settings** → **GrannyMP → Build Android APK**
→ output `Builds/GrannyMP.apk`. Same result, your machine does the work.
