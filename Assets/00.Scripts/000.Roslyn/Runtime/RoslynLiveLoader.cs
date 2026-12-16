using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace RoslynLab
{
    public sealed class LiveLoadResult
    {
        public bool Ok;
        public string Summary;
    }

    public static class RoslynLiveLoader
    {
        static readonly List<Assembly> liveAssemblies = new List<Assembly>();
        static bool resolveHooked;

        public static LiveLoadResult Apply(GameObject stage, string dllPath)
        {
            var result = new LiveLoadResult();
            if (stage == null)
            {
                result.Summary = "Stage 오브젝트가 없습니다.";
                return result;
            }
            if (string.IsNullOrEmpty(dllPath) || !System.IO.File.Exists(dllPath))
            {
                result.Summary = "DLL을 찾지 못했습니다.";
                return result;
            }

            EnsureResolveHook();

            Assembly assembly;
            try
            {
                var pe = System.IO.File.ReadAllBytes(dllPath);
                var pdbPath = System.IO.Path.ChangeExtension(dllPath, ".pdb");
                assembly = LoadWithOptionalSymbols(pe, pdbPath);
            }
            catch (Exception ex)
            {
                result.Summary = "어셈블리 로드 실패: " + ex.Message;
                return result;
            }

            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types;
                var loader = new StringBuilder();
                if (ex.LoaderExceptions != null)
                {
                    for (int i = 0; i < ex.LoaderExceptions.Length; i++)
                    {
                        if (ex.LoaderExceptions[i] != null)
                            loader.AppendLine(ex.LoaderExceptions[i].Message);
                    }
                }
                if (loader.Length > 0)
                    Debug.LogWarning(loader.ToString());
            }

            liveAssemblies.Add(assembly);

            int behaviours = 0;
            var summary = new StringBuilder();
            summary.AppendLine(System.IO.Path.GetFileNameWithoutExtension(dllPath));
            if (types != null)
            {
                for (int i = 0; i < types.Length; i++)
                {
                    var type = types[i];
                    if (type == null || !type.IsVisible || type.IsAbstract || type.ContainsGenericParameters ||
                        !typeof(MonoBehaviour).IsAssignableFrom(type))
                        continue;
                    try
                    {
                        var existing = stage.GetComponent(type);
                        if (existing != null && existing.GetType() == type)
                        {
                            behaviours++;
                            continue;
                        }
                        if (stage.AddComponent(type) == null)
                        {
                            summary.AppendLine("attach 실패 " + type.FullName);
                            continue;
                        }
                        behaviours++;
                        summary.AppendLine("attached " + type.FullName);
                    }
                    catch (Exception ex)
                    {
                        summary.AppendLine("attach 실패 " + type.FullName + ": " + ex.Message);
                    }
                }
            }

            if (behaviours == 0)
            {
                int invoked = InvokeStaticEntry(types, summary);
                if (invoked == 0)
                {
                    result.Summary = "MonoBehaviour나 public static void Main/Run이 없습니다.\n" + summary;
                    return result;
                }
            }

            result.Ok = true;
            result.Summary = summary.ToString().TrimEnd();
            return result;
        }

        static Assembly LoadWithOptionalSymbols(byte[] pe, string pdbPath)
        {
            if (!string.IsNullOrEmpty(pdbPath) && System.IO.File.Exists(pdbPath))
            {
                try
                {
                    return Assembly.Load(pe, System.IO.File.ReadAllBytes(pdbPath));
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("심볼 없이 DLL을 로드합니다: " + ex.Message);
                }
            }
            return Assembly.Load(pe);
        }

        static int InvokeStaticEntry(Type[] types, StringBuilder summary)
        {
            if (types == null)
                return 0;

            int invoked = 0;
            for (int i = 0; i < types.Length; i++)
            {
                var type = types[i];
                if (type == null || !type.IsClass || type.IsAbstract)
                    continue;

                var method = type.GetMethod("Main", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                if (method == null)
                    method = type.GetMethod("Run", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                if (method == null)
                    continue;

                method.Invoke(null, null);
                invoked++;
                summary.AppendLine("invoked " + type.FullName + "." + method.Name);
            }
            return invoked;
        }

        public static void Clear()
        {
            if (liveAssemblies.Count == 0)
                return;

            // A generated script can also attach behaviours to the retained camera or UI.
            var behaviours = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = behaviours.Length - 1; i >= 0; i--)
            {
                var behaviour = behaviours[i];
                if (behaviour == null)
                    continue;
                if (IsLiveAssembly(behaviour.GetType().Assembly))
                    UnityEngine.Object.DestroyImmediate(behaviour);
            }
        }

        static void EnsureResolveHook()
        {
            if (resolveHooked)
                return;
            resolveHooked = true;
            AppDomain.CurrentDomain.AssemblyResolve += ResolveAlreadyLoaded;
        }

        static Assembly ResolveAlreadyLoaded(object sender, ResolveEventArgs args)
        {
            string requested;
            try
            {
                requested = new AssemblyName(args.Name).Name;
            }
            catch (Exception)
            {
                return null;
            }

            var loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length; i++)
            {
                if (AssemblyInfo.SimpleName(loaded[i]) == requested)
                    return loaded[i];
            }
            return null;
        }

        static bool IsLiveAssembly(Assembly assembly)
        {
            for (int i = 0; i < liveAssemblies.Count; i++)
            {
                if (liveAssemblies[i] == assembly)
                    return true;
            }
            return false;
        }
    }
}
