using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>Builds the standalone Windows game: Tools > Shooter > Build Windows Game.</summary>
public static class ShooterBuild
{
    private const string OutputFolder = "Builds/Kingfisher";

    [MenuItem("Tools/Shooter/Build Windows Game")]
    public static void BuildWindows()
    {
        // If the game is open, its files cannot be replaced: build next to it instead.
        string folder = OutputFolder;
        string exe = folder + "/Kingfisher.exe";
        if (File.Exists(exe))
        {
            try { using (File.Open(exe, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } }
            catch (IOException) { folder = OutputFolder + "-new"; }
        }
        Directory.CreateDirectory(folder);
        string resultPath = Path.Combine("Builds", "build-result.txt");
        File.WriteAllText(resultPath, "running");

        PlayerSettings.productName = "Kingfisher Protocol";
        PlayerSettings.runInBackground = true;
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth = 1280;
        PlayerSettings.defaultScreenHeight = 720;
        PlayerSettings.resizableWindow = true;

        BuildPlayerOptions options = new BuildPlayerOptions
        {
            scenes = new[] { "Assets/Scenes/Shooter.unity" },
            locationPathName = folder + "/Kingfisher.exe",
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None,
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);
        BuildSummary summary = report.summary;
        string result = summary.result + " | errors " + summary.totalErrors + " | size " + (summary.totalSize / (1024 * 1024)) + " MB | time " + summary.totalTime + " | folder " + folder;
        File.WriteAllText(resultPath, result);
        Debug.Log("[Shooter] Windows build: " + result);
    }
}
