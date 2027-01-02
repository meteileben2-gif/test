#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace GrannyMP.Editor
{
    /// <summary>
    /// One-click project configuration for the co-op Android build.
    /// Menu: GrannyMP/Apply Android Settings, then GrannyMP/Build Android APK.
    ///
    /// Why this exists: the original project targets Unity 2018 (32-bit Mono,
    /// API 16, ARMv7). Google Play and modern Android require 64-bit IL2CPP,
    /// ARM64 and a recent target SDK. These settings are applied through the
    /// PlayerSettings API (not by hand-editing YAML) so they survive the
    /// Unity-version upgrade whichever 2021/2022/2023 LTS you open it with.
    /// </summary>
    public static class MpEditorSetup
    {
        private const string BundleId = "com.grannymp.coop";

        [MenuItem("GrannyMP/Apply Android Settings")]
        public static void ApplyAndroidSettings()
        {
            // Identity
            PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, BundleId);
            PlayerSettings.bundleVersion = "1.2.0-mp1";
            PlayerSettings.Android.bundleVersionCode = 1;
            PlayerSettings.companyName = "GrannyMP";
            PlayerSettings.productName = "Granny Co-op MP";

            // SDK levels (cast of the API number keeps this compiling on every LTS).
            PlayerSettings.Android.minSdkVersion = (AndroidSdkVersions)24;   // Android 7.0
            PlayerSettings.Android.targetSdkVersion = (AndroidSdkVersions)34; // Android 14 (2022.3 supports up to 34)

            // 64-bit IL2CPP + ARM64 (required by Play Store; also runs on all modern phones).
            PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
#if UNITY_6000_0_OR_NEWER
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
#else
            PlayerSettings.SetArchitecture(BuildTargetGroup.Android, AndroidArchitecture.ARM64);
#endif
            PlayerSettings.Android.targetDevices = AndroidTargetDevices.Phone;

#if UNITY_2022_3_OR_NEWER
            PlayerSettings.SetApiCompatibilityLevel(BuildTargetGroup.Android, ApiCompatibilityLevel.NET_Standard_2_1);
#else
            PlayerSettings.SetApiCompatibilityLevel(BuildTargetGroup.Android, ApiCompatibilityLevel.NET_4_6);
#endif

            // ZeroTier multiplayer needs Internet permission in the manifest.
            PlayerSettings.Android.forceInternetPermission = true;

            // Keep the original mobile orientation behaviour (auto-rotate).
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = true;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.use32BitDisplayBuffer = false;

            // Old built-in shaders in this project are happiest on OpenGL ES 3.
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);

            AssetDatabase.SaveAssets();
            Debug.Log("[GrannyMP] Android settings applied: IL2CPP, ARM64, minApi 24, targetApi 34, bundle " + BundleId);
            EditorUtility.DisplayDialog("GrannyMP",
                "Android settings applied:\n- IL2CPP + ARM64\n- minSdk 24 / targetSdk 34\n- Internet permission forced (ZeroTier)\n- OpenGL ES 3\n\nNow use GrannyMP > Build Android APK.\n\nIcon/keystore: Project Settings > Player > Android (set your own keystore before distributing).",
                "OK");
        }

        [MenuItem("GrannyMP/Build Android APK")]
        public static void BuildApk()
        {
            ApplyAndroidSettingsSilent();
            Build("Builds/GrannyMP.apk", false);
        }

        [MenuItem("GrannyMP/Build Android AAB (Play Store)")]
        public static void BuildAab()
        {
            ApplyAndroidSettingsSilent();
            EditorUserBuildSettings.buildAppBundle = true;
            Build("Builds/GrannyMP.aab", true);
        }

        private static void ApplyAndroidSettingsSilent()
        {
            PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, BundleId);
            PlayerSettings.Android.minSdkVersion = (AndroidSdkVersions)24;
            PlayerSettings.Android.targetSdkVersion = (AndroidSdkVersions)34;
            PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
#if UNITY_6000_0_OR_NEWER
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
#else
            PlayerSettings.SetArchitecture(BuildTargetGroup.Android, AndroidArchitecture.ARM64);
#endif
            PlayerSettings.Android.forceInternetPermission = true;
            AssetDatabase.SaveAssets();
        }

        private static void Build(string relativePath, bool isAab)
        {
            try
            {
                string[] scenes = GetScenePaths();
                if (scenes.Length == 0)
                {
                    EditorUtility.DisplayDialog("GrannyMP", "No scenes in Build Settings!\nAdd at least SplashScreen, Menu, Scene, EndScene.", "OK");
                    return;
                }

                string outPath = Path.Combine(Directory.GetParent(Application.dataPath).FullName, relativePath);
                string dir = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                BuildPlayerOptions options = new BuildPlayerOptions();
                options.scenes = scenes;
                options.locationPathName = outPath;
                options.target = BuildTarget.Android;
                options.targetGroup = BuildTargetGroup.Android;
                // APK vs AAB is selected by EditorUserBuildSettings.buildAppBundle
                // (set in BuildAab) + the .apk/.aab extension of locationPathName.

                UnityEditor.Build.Reporting.BuildReport report = BuildPipeline.BuildPlayer(options);
                bool ok = report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded;
                Debug.Log("[GrannyMP] Build " + (ok ? "succeeded" : "FAILED") + ": " + outPath + " (" + report.summary.totalSize + " bytes)");
                EditorUtility.DisplayDialog("GrannyMP",
                    ok ? ("Build succeeded!\n\n" + outPath + "\n\nInstall on a phone, join the same ZeroTier network as the host, allow the VPN permission, then Host/Join from the main menu.")
                       : "Build FAILED. Open the Console for errors (most common: missing Android Build Support in Unity Hub, or shader errors after the version upgrade - see BUILD-ANDROID.md).",
                    "OK");
                if (ok) EditorUtility.RevealInFinder(outPath);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorUtility.DisplayDialog("GrannyMP", "Build failed with exception:\n" + e.Message, "OK");
            }
        }

        private static string[] GetScenePaths()
        {
            EditorBuildSettingsScene[] scenes = EditorBuildSettings.scenes;
            string[] paths = new string[scenes.Length];
            for (int i = 0; i < scenes.Length; i++) paths[i] = scenes[i].path;
            return paths;
        }
    }
}
#endif
