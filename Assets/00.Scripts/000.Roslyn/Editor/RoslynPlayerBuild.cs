using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace RoslynLab
{
    public sealed class RoslynPlayerBuild : IPostprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPostprocessBuild(BuildReport report)
        {
            var platform = report.summary.platform;
            if (platform != BuildTarget.StandaloneWindows && platform != BuildTarget.StandaloneWindows64)
                return;
            if (PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) != ScriptingImplementation.Mono2x)
                return;

            var exe = Path.GetFullPath(report.summary.outputPath);
            var data = Path.Combine(Path.GetDirectoryName(exe), Path.GetFileNameWithoutExtension(exe) + "_Data");
            var sources = RoslynWorkspace.WritePlayerSeed(RoslynCompiler.WorkspaceDirectory, data);
            Debug.Log("Roslyn 생성 C# 파일을 플레이어에 포함했습니다: " + sources);

            var contents = EditorApplication.applicationContentsPath;
            var dotnetSrc = Path.Combine(contents, "NetCoreRuntime");
            var roslynSrc = Path.Combine(contents, "DotNetSdkRoslyn");
            if (!File.Exists(Path.Combine(dotnetSrc, "dotnet.exe")) || !File.Exists(Path.Combine(roslynSrc, "csc.dll")))
            {
                Debug.LogWarning("Roslyn 컴파일러를 빌드에 복사하지 못했습니다. Unity NetCoreRuntime/DotNetSdkRoslyn이 없습니다.");
                return;
            }

            var compiler = Path.Combine(data, "RoslynCompiler");
            CopyDirectory(dotnetSrc, Path.Combine(compiler, "dotnet"));
            CopyDirectory(roslynSrc, Path.Combine(compiler, "roslyn"));
            Debug.Log("Roslyn 컴파일러를 플레이어에 복사했습니다: " + compiler);
        }

        static void CopyDirectory(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            var files = Directory.GetFiles(source);
            for (int i = 0; i < files.Length; i++)
            {
                var target = Path.Combine(destination, Path.GetFileName(files[i]));
                File.Copy(files[i], target, true);
            }

            var dirs = Directory.GetDirectories(source);
            for (int i = 0; i < dirs.Length; i++)
                CopyDirectory(dirs[i], Path.Combine(destination, Path.GetFileName(dirs[i])));
        }
    }
}
