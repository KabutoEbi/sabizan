using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Sabizan.Editor
{
    public static class MvpBuild
    {
        [MenuItem("Sabizan/Build Windows MVP")]
        public static void Windows()
        {
            Directory.CreateDirectory("Builds/Windows");
            var options = new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/TitleScene.unity", "Assets/Scenes/SampleScene.unity" },
                locationPathName = "Builds/Windows/Sabizan.exe",
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.Development
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded) throw new InvalidOperationException("MVP build failed: " + report.summary.result);
            Debug.Log("MVP build succeeded: " + Path.GetFullPath(options.locationPathName));
        }
    }
}
