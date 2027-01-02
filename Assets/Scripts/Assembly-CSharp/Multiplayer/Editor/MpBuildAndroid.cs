using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;

// Cloud/local Android build entry point (GameCI + manual menu).
// Called by .github/workflows/build-android.yml via customBuildMethod,
// and available locally as: GrannyMP > Build Android APK (cloud-safe path).
public static class MpBuildAndroid
{
    public static void BuildAndroid()
    {
        // --- Player settings (same values as MpEditorSetup) ---
        PlayerSettings.bundleIdentifier = "com.grannymp.coop";
        PlayerSettings.companyName = "GrannyMP";
        PlayerSettings.productName = "GrannyMP";
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel24;
        PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevel34;
        PlayerSettings.Android.forceInternetPermission = true; // ZeroTier/VPN networking
        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;

        // --- Scenes from Build Settings, with fallback to the known order ---
        string[] scenes = EditorBuildSettings.scenes
            .Where(s => s.enabled)
            .Select(s => s.path)
            .ToArray();
        if (scenes.Length == 0)
        {
            scenes = new[]
            {
                "Assets/Scene/1_Scenes/SplashScreen.unity",
                "Assets/Scene/1_Scenes/Menu.unity",
                "Assets/Scene/1_Scenes/ForestScene.unity",
                "Assets/Scene/1_Scenes/Scene.unity",
                "Assets/Scene/1_Scenes/EndScene.unity",
            }.Where(File.Exists).ToArray();
        }
        if (scenes.Length == 0)
            throw new Exception("MpBuildAndroid: no scenes found to build.");

        Directory.CreateDirectory("Builds");
        string apkPath = "Builds/GrannyMP.apk";

        var options = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = apkPath,
            target = BuildTarget.Android,
            options = BuildOptions.None,
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);
        BuildSummary summary = report.summary;
        UnityEngine.Debug.Log($"MpBuildAndroid: result={summary.result} size={summary.totalSize} errors={summary.totalErrors} time={summary.totalTime}");
        if (summary.result != BuildResult.Succeeded)
            throw new Exception($"MpBuildAndroid: Android build failed with result {summary.result}. See log above.");
    }
}
