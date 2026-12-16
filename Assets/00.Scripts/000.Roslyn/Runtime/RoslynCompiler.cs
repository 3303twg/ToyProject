using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEngine;

namespace RoslynLab
{
    public sealed class CompileDiagnostic
    {
        public bool IsError;
        public string Id;
        public string Message;
        public int Line;
        public int Column;
        public string FilePath;
    }

    public sealed class CompileResult
    {
        public bool Success;
        public string DllPath;
        public string RawLog;
        public double ElapsedSeconds;
        public List<CompileDiagnostic> Diagnostics = new List<CompileDiagnostic>();
    }

    /// <summary>
    /// Unity Mono 도메인 안에서 Roslyn을 직접 로드하면 System.Memory 같은 기존 어셈블리와 부딪친다.
    /// 그래서 Unity가 쓰는 Roslyn csc를 별도 프로세스로 돌리고, 결과 DLL만 이 런타임에 로드한다.
    /// </summary>
    public static class RoslynCompiler
    {
        public const string LanguageVersion = "10.0";

        static readonly Regex DiagnosticPattern = new Regex(
            @"^(?<file>.*)\((?<line>\d+),(?<col>\d+)(?:,\d+,\d+)?\):\s+(?<sev>error|warning)\s+(?<id>[A-Z0-9]+):\s+(?<msg>.*)$",
            RegexOptions.Compiled);

        static readonly Encoding Utf8Bom = new UTF8Encoding(true);

#if !UNITY_EDITOR
        static string playerWorkspace;
#endif

        public static string WorkspaceDirectory
        {
            get
            {
#if UNITY_EDITOR
                return Path.GetFullPath(Path.Combine(Application.dataPath, "00.Scripts/000.Roslyn/Generated~"));
#else
                return playerWorkspace ??= RoslynWorkspace.OpenPlayerWorkspace(Application.dataPath, Application.persistentDataPath);
#endif
            }
        }

        public static CompileResult Compile(IReadOnlyList<string> sourcePaths)
        {
            var clock = Stopwatch.StartNew();
            var result = new CompileResult();
            if (sourcePaths == null || sourcePaths.Count == 0)
            {
                Fail(result, "컴파일할 C# 파일이 없습니다.");
                result.ElapsedSeconds = clock.Elapsed.TotalSeconds;
                return result;
            }

            if (!Toolchain.TryFind(out var dotnet, out var csc, out var reason))
            {
                Fail(result, reason);
                result.ElapsedSeconds = clock.Elapsed.TotalSeconds;
                return result;
            }

            var workspace = WorkspaceDirectory;
            var bin = Path.Combine(workspace, "bin");
            Directory.CreateDirectory(bin);

            var asmName = "RoslynLive_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N");
            var dllPath = Path.Combine(bin, asmName + ".dll");
            var rspPath = Path.ChangeExtension(dllPath, ".rsp");

            var rsp = new StringBuilder();
            rsp.AppendLine("/target:library");
            rsp.AppendLine("/langversion:" + LanguageVersion);
            rsp.AppendLine("/optimize-");
            rsp.AppendLine("/debug:portable");
            rsp.AppendLine("/codepage:65001");
            rsp.AppendLine("/warn:4");
            if (ContainsUnsafe(sourcePaths))
                rsp.AppendLine("/unsafe+");
            rsp.Append("/define:");
            var defines = BuildDefines();
            for (int i = 0; i < defines.Count; i++)
            {
                if (i > 0) rsp.Append(';');
                rsp.Append(defines[i]);
            }
            rsp.AppendLine();
            rsp.AppendLine("/out:" + Quote(dllPath));

            var references = CollectReferences();
            for (int i = 0; i < references.Count; i++)
                rsp.AppendLine("/reference:" + Quote(references[i]));

            for (int i = 0; i < sourcePaths.Count; i++)
                rsp.AppendLine(Quote(Path.GetFullPath(sourcePaths[i])));

            File.WriteAllText(rspPath, rsp.ToString(), Utf8Bom);

            var log = new StringBuilder();
            log.AppendLine("compiler: " + dotnet);
            log.AppendLine("csc: " + csc);
            log.AppendLine("lang: C# " + LanguageVersion);
            log.AppendLine("refs: " + references.Count);
            log.AppendLine("dll: " + asmName);

            int exit;
            try
            {
                exit = RunCsc(dotnet, csc, rspPath, workspace, log);
            }
            catch (Exception ex)
            {
                log.AppendLine(ex.ToString());
                result.RawLog = log.ToString();
                result.DllPath = dllPath;
                ParseDiagnostics(result);
                result.Success = false;
                result.ElapsedSeconds = clock.Elapsed.TotalSeconds;
                return result;
            }

            log.AppendLine("exit: " + exit);
            result.RawLog = log.ToString();
            result.DllPath = dllPath;
            ParseDiagnostics(result);
            result.Success = exit == 0 && File.Exists(dllPath) && !HasError(result);
            result.ElapsedSeconds = clock.Elapsed.TotalSeconds;
            if (!result.Success && result.Diagnostics.Count == 0)
            {
                result.Diagnostics.Add(new CompileDiagnostic
                {
                    IsError = true,
                    Id = "CSC",
                    Message = "csc가 실패했습니다. 출력 로그를 확인하세요.",
                    Line = 0,
                    Column = 0
                });
            }
            return result;
        }

        static int RunCsc(string dotnet, string csc, string rspPath, string workingDirectory, StringBuilder log)
        {
            var psi = new ProcessStartInfo
            {
                FileName = dotnet,
                Arguments = "exec " + Quote(csc) + " /noconfig /nostdlib+ /utf8output @" + Quote(rspPath),
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            using (var process = new Process())
            {
                process.StartInfo = psi;
                if (!process.Start())
                    throw new InvalidOperationException("csc 프로세스를 시작하지 못했습니다.");

                string stdout = null;
                string stderr = null;
                var outThread = new Thread(() => stdout = process.StandardOutput.ReadToEnd());
                var errThread = new Thread(() => stderr = process.StandardError.ReadToEnd());
                outThread.Start();
                errThread.Start();

                if (!process.WaitForExit(60000))
                {
                    try { process.Kill(); } catch { }
                    outThread.Join(1000);
                    errThread.Join(1000);
                    log.AppendLine("시간 초과 (60s)");
                    return -1;
                }

                outThread.Join();
                errThread.Join();
                if (!string.IsNullOrWhiteSpace(stdout))
                    log.AppendLine(stdout.TrimEnd());
                if (!string.IsNullOrWhiteSpace(stderr))
                    log.AppendLine(stderr.TrimEnd());
                return process.ExitCode;
            }
        }

        static void ParseDiagnostics(CompileResult result)
        {
            if (string.IsNullOrEmpty(result.RawLog))
                return;

            var lines = result.RawLog.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                var match = DiagnosticPattern.Match(lines[i]);
                if (!match.Success)
                    continue;

                result.Diagnostics.Add(new CompileDiagnostic
                {
                    IsError = match.Groups["sev"].Value == "error",
                    Id = match.Groups["id"].Value,
                    Message = match.Groups["msg"].Value.Trim(),
                    Line = int.Parse(match.Groups["line"].Value),
                    Column = int.Parse(match.Groups["col"].Value),
                    FilePath = match.Groups["file"].Value.Trim()
                });
            }
        }

        static bool HasError(CompileResult result)
        {
            for (int i = 0; i < result.Diagnostics.Count; i++)
            {
                if (result.Diagnostics[i].IsError)
                    return true;
            }
            return false;
        }

        static void Fail(CompileResult result, string message)
        {
            result.Success = false;
            result.RawLog = message;
            result.Diagnostics.Add(new CompileDiagnostic
            {
                IsError = true,
                Id = "Roslyn",
                Message = message,
                Line = 0,
                Column = 0
            });
        }

        static bool ContainsUnsafe(IReadOnlyList<string> sourcePaths)
        {
            for (int i = 0; i < sourcePaths.Count; i++)
            {
                if (!File.Exists(sourcePaths[i]))
                    continue;
                var text = File.ReadAllText(sourcePaths[i]);
                if (text.IndexOf("unsafe", StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        static List<string> BuildDefines()
        {
            var defines = new List<string>
            {
                "UNITY_6000_3_OR_NEWER",
                "UNITY_6000_3",
                "UNITY_6000_2_OR_NEWER",
                "UNITY_6000_1_OR_NEWER",
                "UNITY_6000_0_OR_NEWER",
                "UNITY_6000",
                "UNITY_2023_3_OR_NEWER",
                "UNITY_2023_2_OR_NEWER",
                "UNITY_2023_1_OR_NEWER",
                "UNITY_2022_3_OR_NEWER",
                "UNITY_2022_2_OR_NEWER",
                "UNITY_2022_1_OR_NEWER",
                "UNITY_2021_3_OR_NEWER",
                "UNITY_2021_2_OR_NEWER",
                "UNITY_2021_1_OR_NEWER",
                "UNITY_2020_3_OR_NEWER",
                "UNITY_2020_2_OR_NEWER",
                "UNITY_2020_1_OR_NEWER",
                "UNITY_2019_4_OR_NEWER",
                "UNITY_2019_3_OR_NEWER",
                "UNITY_2019_2_OR_NEWER",
                "UNITY_2019_1_OR_NEWER",
                "UNITY_2018_4_OR_NEWER",
                "UNITY_2018_3_OR_NEWER",
                "UNITY_2018_2_OR_NEWER",
                "UNITY_2018_1_OR_NEWER",
                "UNITY_2017_4_OR_NEWER",
                "UNITY_2017_3_OR_NEWER",
                "UNITY_2017_2_OR_NEWER",
                "UNITY_2017_1_OR_NEWER",
                "UNITY_5_6_OR_NEWER",
                "UNITY_5_5_OR_NEWER",
                "UNITY_5_4_OR_NEWER",
                "UNITY_5_3_OR_NEWER",
                "CSHARP_7_OR_LATER",
                "CSHARP_7_3_OR_NEWER",
                "ENABLE_MONO"
            };

            var platform = Application.platform;
            if (platform == RuntimePlatform.WindowsEditor || platform == RuntimePlatform.WindowsPlayer)
            {
                defines.Add("UNITY_STANDALONE");
                defines.Add("UNITY_STANDALONE_WIN");
                defines.Add("UNITY_64");
            }

            if (Application.isEditor)
            {
                defines.Add("UNITY_EDITOR");
                if (platform == RuntimePlatform.WindowsEditor)
                    defines.Add("UNITY_EDITOR_WIN");
            }

            if (UnityEngine.Debug.isDebugBuild)
                defines.Add("ENABLE_PROFILER");

            return defines;
        }

        static List<string> CollectReferences()
        {
            var paths = new List<string>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            AddCorlib(paths, names);
            AddEngineModules(paths, names);

            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                // 프로젝트 경로에 한글이 있으면 Mono의 Assembly.GetName()이
                // CodeBase 변환 중 ExecutionEngineException을 낸다. 그 어셈블리는 건너뛴다.
                var name = AssemblyInfo.SimpleName(assemblies[i]);
                if (!IsReferenceNameAllowed(name))
                    continue;

                var location = AssemblyInfo.Location(assemblies[i]);
                if (string.IsNullOrEmpty(location) || !File.Exists(location))
                    continue;
                if (!IsReferencePathAllowed(location))
                    continue;
                AddReference(paths, names, location);
            }

            paths.Sort(StringComparer.OrdinalIgnoreCase);
            return paths;
        }

        static void AddCorlib(List<string> paths, HashSet<string> names)
        {
            var jit = FindMonoProfile();
            if (string.IsNullOrEmpty(jit))
                return;

            AddReference(paths, names, Path.Combine(jit, "mscorlib.dll"));
            AddReference(paths, names, Path.Combine(jit, "System.dll"));
            AddReference(paths, names, Path.Combine(jit, "System.Core.dll"));
            AddReference(paths, names, Path.Combine(jit, "System.Xml.dll"));
            AddReference(paths, names, Path.Combine(jit, "System.Numerics.dll"));
            AddReference(paths, names, Path.Combine(jit, "Facades", "netstandard.dll"));
            AddReference(paths, names, Path.Combine(jit, "Facades", "System.Memory.dll"));
            AddReference(paths, names, Path.Combine(jit, "Facades", "System.Threading.Tasks.Extensions.dll"));
        }

        static void AddEngineModules(List<string> paths, HashSet<string> names)
        {
            string directory = null;
            var contents = Toolchain.EditorDataPath();
            if (!string.IsNullOrEmpty(contents))
            {
                var editorModules = Path.Combine(contents, "Managed", "UnityEngine");
                if (Directory.Exists(editorModules))
                    directory = editorModules;
            }

            if (directory == null)
            {
                var playerModules = Path.Combine(Application.dataPath, "Managed");
                if (Directory.Exists(playerModules))
                    directory = playerModules;
            }

            if (directory == null)
                return;

            var files = Directory.GetFiles(directory, "UnityEngine*.dll");
            for (int i = 0; i < files.Length; i++)
                AddReference(paths, names, files[i]);
        }

        static string FindMonoProfile()
        {
            var contents = Toolchain.EditorDataPath();
            if (!string.IsNullOrEmpty(contents))
            {
                var editorJit = Path.Combine(contents, "MonoBleedingEdge", "lib", "mono", "unityjit-win32");
                if (File.Exists(Path.Combine(editorJit, "mscorlib.dll")))
                    return editorJit;
            }

            var managed = Path.Combine(Application.dataPath, "Managed");
            if (File.Exists(Path.Combine(managed, "mscorlib.dll")))
                return managed;

            var playerJit = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "MonoBleedingEdge", "lib", "mono", "unityjit-win32"));
            if (File.Exists(Path.Combine(playerJit, "mscorlib.dll")))
                return playerJit;

            var hub = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Unity", "Hub", "Editor", Application.unityVersion, "Editor", "Data",
                "MonoBleedingEdge", "lib", "mono", "unityjit-win32");
            if (File.Exists(Path.Combine(hub, "mscorlib.dll")))
                return hub;

            return null;
        }

        static bool IsReferenceNameAllowed(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            if (name == "UnityEngine" || name == "mscorlib" || name == "netstandard")
                return false;
            if (name.StartsWith("UnityEditor", StringComparison.Ordinal))
                return false;
            if (name.StartsWith("RoslynLive_", StringComparison.Ordinal))
                return false;
            if (name.StartsWith("nunit", StringComparison.OrdinalIgnoreCase))
                return false;
            if (name.IndexOf("Editor", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            if (name.IndexOf("Test", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            if (name.IndexOf("InternalAPI", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            return true;
        }

        static bool IsReferencePathAllowed(string location)
        {
            var normalized = location.Replace('/', '\\');
            if (normalized.IndexOf("\\PackageCache\\", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            if (normalized.IndexOf("\\Editor\\", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            return true;
        }

        static void AddReference(List<string> paths, HashSet<string> names, string location)
        {
            if (string.IsNullOrEmpty(location) || !File.Exists(location))
                return;
            var name = Path.GetFileNameWithoutExtension(location);
            if (name.Equals("UnityEngine", StringComparison.OrdinalIgnoreCase))
                return;
            if (!names.Add(name))
                return;
            paths.Add(location);
        }

        static string Quote(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }
    }

    static class AssemblyInfo
    {
        public static string SimpleName(Assembly assembly)
        {
            if (assembly == null)
                return null;
            try
            {
                if (assembly.IsDynamic)
                    return null;
            }
            catch (Exception)
            {
                return null;
            }

            try
            {
                var full = assembly.FullName;
                if (!string.IsNullOrEmpty(full))
                {
                    var comma = full.IndexOf(',');
                    return (comma >= 0 ? full.Substring(0, comma) : full).Trim();
                }
            }
            catch (Exception)
            {
            }

            var location = Location(assembly);
            if (string.IsNullOrEmpty(location))
                return null;
            return Path.GetFileNameWithoutExtension(location);
        }

        public static string Location(Assembly assembly)
        {
            if (assembly == null)
                return null;
            try
            {
                return assembly.Location;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    static class Toolchain
    {
        public static bool TryFind(out string dotnet, out string csc, out string reason)
        {
            if (TryBundled(out dotnet, out csc) ||
                TryEditorInstall(out dotnet, out csc) ||
                TryHub(out dotnet, out csc) ||
                TrySystemSdk(out dotnet, out csc))
            {
                reason = null;
                return true;
            }

            dotnet = null;
            csc = null;
            reason = "Roslyn csc를 찾지 못했습니다. Unity 에디터 설치 경로나 dotnet SDK가 필요합니다. Mono 플레이어 빌드는 빌드 후 처리로 컴파일러를 복사합니다.";
            return false;
        }

        static bool TryBundled(out string dotnet, out string csc)
        {
            var root = Path.Combine(Application.dataPath, "RoslynCompiler");
            dotnet = Path.Combine(root, "dotnet", "dotnet.exe");
            csc = Path.Combine(root, "roslyn", "csc.dll");
            return File.Exists(dotnet) && File.Exists(csc);
        }

        public static string EditorDataPath()
        {
            var editorType = Type.GetType("UnityEditor.EditorApplication, UnityEditor");
            var property = editorType?.GetProperty("applicationContentsPath", BindingFlags.Public | BindingFlags.Static);
            var contents = property?.GetValue(null, null) as string;
            if (!string.IsNullOrEmpty(contents))
                return contents;

            var hub = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Unity", "Hub", "Editor", Application.unityVersion, "Editor", "Data");
            if (Directory.Exists(hub))
                return hub;
            return null;
        }

        static bool TryEditorInstall(out string dotnet, out string csc)
        {
            dotnet = null;
            csc = null;
            var contents = EditorDataPath();
            if (string.IsNullOrEmpty(contents))
                return false;
            return TryDataFolder(contents, out dotnet, out csc);
        }

        static bool TryHub(out string dotnet, out string csc)
        {
            dotnet = null;
            csc = null;
            var hub = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Unity", "Hub", "Editor");
            var versionDir = Path.Combine(hub, Application.unityVersion, "Editor", "Data");
            if (TryDataFolder(versionDir, out dotnet, out csc))
                return true;

            if (!Directory.Exists(hub))
                return false;

            var editors = Directory.GetDirectories(hub);
            for (int i = 0; i < editors.Length; i++)
            {
                if (TryDataFolder(Path.Combine(editors[i], "Editor", "Data"), out dotnet, out csc))
                    return true;
            }
            return false;
        }

        static bool TrySystemSdk(out string dotnet, out string csc)
        {
            dotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
            csc = null;
            if (!File.Exists(dotnet))
                return false;

            var sdkRoot = Path.Combine(Path.GetDirectoryName(dotnet), "sdk");
            if (!Directory.Exists(sdkRoot))
                return false;

            string best = null;
            Version bestVersion = null;
            var dirs = Directory.GetDirectories(sdkRoot);
            for (int i = 0; i < dirs.Length; i++)
            {
                var candidate = Path.Combine(dirs[i], "Roslyn", "bincore", "csc.dll");
                if (!File.Exists(candidate))
                    continue;
                Version version;
                if (!Version.TryParse(Path.GetFileName(dirs[i]), out version))
                    version = new Version(0, 0);
                if (bestVersion == null || version > bestVersion)
                {
                    bestVersion = version;
                    best = candidate;
                }
            }

            csc = best;
            return csc != null;
        }

        static bool TryDataFolder(string dataFolder, out string dotnet, out string csc)
        {
            dotnet = Path.Combine(dataFolder, "NetCoreRuntime", "dotnet.exe");
            csc = Path.Combine(dataFolder, "DotNetSdkRoslyn", "csc.dll");
            return File.Exists(dotnet) && File.Exists(csc);
        }
    }
}
