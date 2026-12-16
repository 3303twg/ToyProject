using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace RoslynLab
{
    static partial class GeminiClient
    {
        public const string Model = "gemini-3.8-flash";

        const string Tools =
            "[{\"name\":\"list_scripts\",\"description\":\"워크스페이스의 C# 파일 이름을 한 줄씩 반환한다.\",\"parameters\":{\"type\":\"OBJECT\",\"properties\":{}}}," +
            "{\"name\":\"read_script\",\"description\":\"C# 파일 전체를 읽는다.\",\"parameters\":{\"type\":\"OBJECT\",\"properties\":{\"name\":{\"type\":\"STRING\",\"description\":\"Script1.cs 같은 파일 이름\"}},\"required\":[\"name\"]}}," +
            "{\"name\":\"write_script\",\"description\":\"C# 파일 전체를 덮어쓴다. 클래스 이름은 파일 이름과 같아야 한다.\",\"parameters\":{\"type\":\"OBJECT\",\"properties\":{\"name\":{\"type\":\"STRING\",\"description\":\"Player.cs 같은 파일 이름\"},\"content\":{\"type\":\"STRING\",\"description\":\"파일 전체 소스\"}},\"required\":[\"name\",\"content\"]}}," +
            "{\"name\":\"compile\",\"description\":\"현재 C# 파일들을 DLL로 컴파일만 한다. 씬에는 붙이지 않는다. 오류 문자열을 반환한다.\",\"parameters\":{\"type\":\"OBJECT\",\"properties\":{}}}," +
            "{\"name\":\"run\",\"description\":\"저장, 컴파일, 씬 초기화 후 DLL을 로드해 Stage에 붙인다.\",\"parameters\":{\"type\":\"OBJECT\",\"properties\":{}}}]";

        // The local implementation supplies the player key at compile time.
        static partial void SetEmbeddedKey(ref string key);

        public static string LoadKey(out string error)
        {
            error = null;
            var environmentKey = Environment.GetEnvironmentVariable("GEMINI_API_KEY")?.Trim();
            if (!string.IsNullOrEmpty(environmentKey))
                return environmentKey;

#if UNITY_EDITOR
            var path = Path.Combine(Application.dataPath, "00.Scripts", "000.Roslyn", "key.txt");
            try
            {
                var fileKey = ReadKeyFile(path);
                if (!string.IsNullOrEmpty(fileKey))
                    return fileKey;
            }
            catch (IOException)
            {
                error = "key.txt를 읽지 못했습니다. 파일을 열 수 있는지 확인하세요.";
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                error = "key.txt를 읽을 권한이 없습니다.";
                return null;
            }

            error = "Gemini API 키가 없습니다. Assets/00.Scripts/000.Roslyn/key.txt 또는 GEMINI_API_KEY를 확인하세요.";
            return null;
#else
            string key = null;
            SetEmbeddedKey(ref key);
            if (string.IsNullOrEmpty(key))
                error = "이 빌드에는 Gemini API 키가 내장되지 않았습니다. 키가 포함된 빌드를 사용하거나 GEMINI_API_KEY를 설정하세요.";
            return key;
#endif
        }

#if UNITY_EDITOR
        static string ReadKeyFile(string path)
        {
            if (!File.Exists(path))
                return null;
            var lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim().Trim('"');
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal) || line.StartsWith("//", StringComparison.Ordinal))
                    continue;
                int eq = line.IndexOf('=');
                if (eq >= 0)
                    line = line.Substring(eq + 1).Trim();
                if (line.Length > 0)
                    return line;
            }
            return null;
        }
#endif

        public static string BuildRequest(string systemPrompt, IList<string> contents, bool thinking)
        {
            var builder = new StringBuilder();
            builder.Append("{\"systemInstruction\":{\"parts\":[{\"text\":");
            builder.Append(JsonMini.Quote(systemPrompt));
            builder.Append("}]},\"contents\":[");
            for (int i = 0; i < contents.Count; i++)
            {
                if (i > 0)
                    builder.Append(',');
                builder.Append(contents[i]);
            }
            builder.Append("],\"tools\":[{\"functionDeclarations\":");
            builder.Append(Tools);
            builder.Append("}],\"generationConfig\":{\"maxOutputTokens\":8192");
            if (thinking)
                builder.Append(",\"thinkingConfig\":{\"thinkingLevel\":\"LOW\"}");
            builder.Append("}}");
            return builder.ToString();
        }

        public static IEnumerator Post(string apiKey, string model, string body, Action<long, string> done)
        {
            var url = "https://generativelanguage.googleapis.com/v1beta/models/" + model + ":generateContent";
            var request = new UnityWebRequest(url, "POST");
            var bytes = Encoding.UTF8.GetBytes(body ?? "");
            request.uploadHandler = new UploadHandlerRaw(bytes);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.timeout = 90;
            request.SetRequestHeader("Content-Type", "application/json");
            request.SetRequestHeader("x-goog-api-key", apiKey ?? "");
            yield return request.SendWebRequest();
            long code = request.responseCode;
            string text = request.downloadHandler != null ? request.downloadHandler.text : "";
            if (request.result != UnityWebRequest.Result.Success && string.IsNullOrEmpty(text))
                text = request.error ?? "요청 실패";
            request.Dispose();
            if (done != null)
                done(code, text);
        }
    }
}
