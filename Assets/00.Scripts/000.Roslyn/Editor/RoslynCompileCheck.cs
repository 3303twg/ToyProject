using System;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace RoslynLab
{
    public static class RoslynCompileCheck
    {
        const string Source =
            "using System.Collections.Generic;\n" +
            "using UnityEngine;\n" +
            "\n" +
            "public class BatchProbe : MonoBehaviour\n" +
            "{\n" +
            "    void Start()\n" +
            "    {\n" +
            "        List<int> numbers = new();\n" +
            "        numbers.Add(7);\n" +
            "        var span = new System.Span<int>(new[] { numbers[0] });\n" +
            "        Debug.Log(span[0]);\n" +
            "    }\n" +
            "}\n";

        [MenuItem("Roslyn/컴파일 테스트")]
        public static void RunMenu()
        {
            Run(false);
        }

        public static void RunBatch()
        {
            Run(true);
        }

        static void Run(bool exit)
        {
            string probe = null;
            try
            {
                var dir = RoslynCompiler.WorkspaceDirectory;
                Directory.CreateDirectory(dir);
                probe = Path.Combine(dir, "_BatchProbe.cs");
                File.WriteAllText(probe, Source, new UTF8Encoding(true));

                var result = RoslynCompiler.Compile(new[] { probe });
                if (!result.Success)
                {
                    Debug.LogError(result.RawLog);
                    Finish(exit, 1);
                    return;
                }

                var assembly = Assembly.Load(File.ReadAllBytes(result.DllPath));
                Type behaviour = null;
                var types = assembly.GetTypes();
                for (int i = 0; i < types.Length; i++)
                {
                    if (types[i] != null && typeof(MonoBehaviour).IsAssignableFrom(types[i]) && !types[i].IsAbstract)
                    {
                        behaviour = types[i];
                        break;
                    }
                }

                if (behaviour == null)
                {
                    Debug.LogError("MonoBehaviour 타입을 찾지 못했습니다.\n" + result.RawLog);
                    Finish(exit, 1);
                    return;
                }

                Debug.Log("Roslyn batch ok: " + behaviour.FullName + " -> " + result.DllPath);
                Finish(exit, 0);
            }
            catch (Exception ex)
            {
                Debug.LogError(ex);
                Finish(exit, 1);
            }
            finally
            {
                if (!string.IsNullOrEmpty(probe) && File.Exists(probe))
                {
                    try { File.Delete(probe); } catch { }
                }
            }
        }

        static void Finish(bool exit, int code)
        {
            try
            {
                var dir = RoslynCompiler.WorkspaceDirectory;
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "_batch_result.txt"), code == 0 ? "ok" : "fail");
            }
            catch
            {
            }

            if (!exit)
                return;
            EditorApplication.Exit(code);
        }
    }
}
