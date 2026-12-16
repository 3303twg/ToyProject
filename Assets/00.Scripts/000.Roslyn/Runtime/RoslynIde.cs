using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace RoslynLab
{
    public sealed class CodeInputField : InputField
    {
        public void SetDocumentText(string source)
        {
            DeactivateInputField();
            var validator = onValidateInput;
            try
            {
                // Inserting a complete saved file should not run typing validation on every character.
                onValidateInput = null;
                SetTextWithoutNotify(source);
            }
            finally
            {
                onValidateInput = validator;
            }
            caretPosition = 0;
        }

        protected override void Append(string input)
        {
            if (string.IsNullOrEmpty(input))
                return;
            input = input.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ");
            base.Append(input);
        }
    }

    public sealed class RoslynIde : MonoBehaviour
    {
        const int CodeFontSize = 15;

        static readonly Encoding Utf8Bom = new UTF8Encoding(true);
        static Camera sceneFlyCamera;

        [UnityEngine.Scripting.Preserve]
        public static bool IsSceneCameraDriving(Camera camera)
        {
            return camera != null && sceneFlyCamera == camera;
        }

        readonly List<string> outputLines = new List<string>();
        readonly HashSet<int> keptRootIds = new HashSet<int>();

        Font uiFont;
        Font codeFont;
        CodeInputField codeField;
        Text lineText;
        Text header;
        Text dockLabel;
        Text status;
        Text outputText;
        RectTransform fileListContent;
        RectTransform errorContent;
        ScrollRect codeScroll;
        RectTransform codeContent;
        ScrollRect errorScroll;
        ScrollRect outputScroll;
        Button errorTab;
        Button outputTab;
        GameObject idePanel;
        GameObject dockBar;
        GameObject stage;
        GameObject floor;
        Material runtimeLit;
        Camera sceneCamera;
        string currentPath;
        string agentReport = "";
        bool dirty;
        bool suppress;
        bool busy;
        bool collapsed;
        bool flyEnabled = true;
        GameObject flyToggleRoot;
        int pendingCaret = -1;
        int shortcutTextLength = -1;
        int revealedCaret = -1;
        readonly TextGenerator codeLayout = new TextGenerator();
        string measuredCode;
        float measuredWidth;
        float measuredScale;
        float measuredHeight;

        Color fileButtonColor;
        Color selectedColor;
        Color errorColor;
        Color warningColor;
        Color okColor;
        Color mutedColor;
        Color tabOn;
        Color tabOff;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (SceneManager.GetActiveScene().name != "Roslyn")
                return;
            if (FindFirstObjectByType<RoslynIde>() != null)
                return;

            var host = new GameObject("RoslynHost");
            host.AddComponent<RoslynIde>();
        }

        void Awake()
        {
            fileButtonColor = Hex("#2D2D30");
            selectedColor = Hex("#094771");
            errorColor = Hex("#F14C4C");
            warningColor = Hex("#CCA700");
            okColor = Hex("#89D185");
            mutedColor = Hex("#9D9D9D");
            tabOn = Hex("#1E1E1E");
            tabOff = Hex("#2D2D2D");

            uiFont = LoadFont(new[] { "Malgun Gothic", "Segoe UI" }, 14, false);
            codeFont = LoadFont(new[] { "Cascadia Mono", "Cascadia Code", "Consolas", "D2Coding", "Courier New" }, CodeFontSize, true);

            Directory.CreateDirectory(RoslynCompiler.WorkspaceDirectory);
            EnsureEventSystem();
            runtimeLit = Resources.Load<Material>("RoslynLab/RuntimeLit");
            BuildStage();
            BuildUi();
            RememberRoots();
            Application.logMessageReceived += OnUnityLog;
        }

        void Start()
        {
            OpenInitialFile();
            SetStatus("저장된 코드 열림 · 실행 전", mutedColor);
            AppendOutput("Roslyn IDE  ·  C# " + RoslynCompiler.LanguageVersion + "  ·  Mono");
            AppendOutput(RoslynCompiler.WorkspaceDirectory);
            AppendOutput("실행하면 플레이 중에 만든 오브젝트와 카메라를 처음 상태로 되돌립니다.");
        }

        void OnDestroy()
        {
            Application.logMessageReceived -= OnUnityLog;
        }

        void OnDisable()
        {
            EndFly();
        }

        void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus)
                EndFly();
        }

        void Update()
        {
            var ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if (ctrl && Input.GetKeyDown(KeyCode.S))
            {
                shortcutTextLength = codeField != null && codeField.text != null ? codeField.text.Length : 0;
                SaveCurrent();
            }
            if (Input.GetKeyDown(KeyCode.F5))
                Run();
            if (Input.GetKeyDown(KeyCode.F2))
                SetCollapsed(!collapsed);

            if (codeField != null && codeField.isFocused && Input.GetKeyDown(KeyCode.Tab))
            {
                if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                    OutdentLine();
                else
                    InsertAtCaret("    ");
            }

            FlyCamera();
        }

        void FlyCamera()
        {
            if (!flyEnabled)
            {
                EndFly();
                return;
            }

            if (Input.GetMouseButtonDown(1))
            {
                var main = Camera.main;
                if (main == null || PointerOverUi())
                    return;
                sceneFlyCamera = main;
                if (codeField != null)
                    codeField.DeactivateInputField();
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }

            var camera = sceneFlyCamera;
            if (camera == null || !camera.isActiveAndEnabled || !Input.GetMouseButton(1))
            {
                EndFly();
                return;
            }

            var euler = camera.transform.eulerAngles;
            float pitch = euler.x > 180f ? euler.x - 360f : euler.x;
            float yaw = euler.y + Input.GetAxis("Mouse X") * 2.2f;
            pitch = Mathf.Clamp(pitch - Input.GetAxis("Mouse Y") * 2.2f, -89f, 89f);
            camera.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);

            var move = Vector3.zero;
            if (Input.GetKey(KeyCode.W))
                move += camera.transform.forward;
            if (Input.GetKey(KeyCode.S))
                move -= camera.transform.forward;
            if (Input.GetKey(KeyCode.D))
                move += camera.transform.right;
            if (Input.GetKey(KeyCode.A))
                move -= camera.transform.right;
            if (Input.GetKey(KeyCode.E))
                move += Vector3.up;
            if (Input.GetKey(KeyCode.Q))
                move -= Vector3.up;
            if (move.sqrMagnitude > 1f)
                move.Normalize();

            float speed = 4.5f;
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                speed *= 4f;
            camera.transform.position += move * speed * Time.deltaTime;
        }

        void EndFly()
        {
            // A destroyed Unity object can compare equal to null while the drag still owns the cursor.
            if (ReferenceEquals(sceneFlyCamera, null))
                return;
            sceneFlyCamera = null;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        bool PointerOverUi()
        {
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
                return true;
            var mouse = (Vector2)Input.mousePosition;
            if (idePanel != null && idePanel.activeInHierarchy && Covers(idePanel, mouse))
                return true;
            if (dockBar != null && dockBar.activeInHierarchy && Covers(dockBar, mouse))
                return true;
            if (RoslynChat.Covers(mouse))
                return true;
            if (flyToggleRoot != null && flyToggleRoot.activeInHierarchy && Covers(flyToggleRoot, mouse))
                return true;
            return false;
        }

        static bool Covers(GameObject go, Vector2 screen)
        {
            var rect = go.GetComponent<RectTransform>();
            return rect != null && RectTransformUtility.RectangleContainsScreenPoint(rect, screen, null);
        }

        void LateUpdate()
        {
            if (shortcutTextLength >= 0 && codeField != null)
            {
                var text = codeField.text ?? "";
                if (text.Length == shortcutTextLength + 1)
                {
                    int caret = Mathf.Clamp(codeField.caretPosition, 0, text.Length);
                    if (caret > 0)
                    {
                        suppress = true;
                        codeField.text = text.Remove(caret - 1, 1);
                        suppress = false;
                        pendingCaret = caret - 1;
                        dirty = true;
                        UpdateLineNumbers();
                        UpdateHeader();
                        SaveCurrent();
                    }
                }
                shortcutTextLength = -1;
            }

            if (pendingCaret >= 0 && codeField != null)
            {
                codeField.caretPosition = pendingCaret;
                codeField.selectionAnchorPosition = pendingCaret;
                codeField.selectionFocusPosition = pendingCaret;
                pendingCaret = -1;
            }

            SyncCodeScroll();
            RevealCaret();
        }

        void Run()
        {
            TryRunLatest();
        }

        bool TryRunLatest()
        {
            if (busy)
            {
                agentReport = "이미 작업 중입니다.";
                return false;
            }
            busy = true;
            try
            {
                if (!SaveCurrent())
                {
                    agentReport = "저장할 파일이 없습니다.";
                    SetStatus(agentReport, errorColor);
                    return false;
                }

                var sources = ListScripts();
                var result = RoslynCompiler.Compile(sources);
                Present(result);
                agentReport = FormatResult(result);
                if (!result.Success)
                {
                    agentReport += "\n새 코드를 적용하지 않았습니다. 이전 실행 상태를 유지합니다.";
                    return false;
                }

                ResetWorld();
                var applied = RoslynLiveLoader.Apply(stage, result.DllPath);
                AppendOutput(applied.Summary);
                agentReport = (applied.Ok ? "새 코드 적용 성공\n" : "새 코드 적용 실패\n") + applied.Summary;
                SetStatus(applied.Ok ? "실행됨  " + result.ElapsedSeconds.ToString("0.00") + "s" : "로드 실패", applied.Ok ? okColor : errorColor);
                if (!applied.Ok)
                    Debug.LogError(applied.Summary);
                return applied.Ok;
            }
            catch (Exception ex)
            {
                agentReport = "실행 실패: " + ex.Message;
                SetStatus("실행 실패", errorColor);
                Debug.LogException(ex);
                return false;
            }
            finally
            {
                busy = false;
            }
        }

        public string AgentList()
        {
            var files = ListScripts();
            if (files.Count == 0)
                return "(없음)";
            var builder = new StringBuilder();
            for (int i = 0; i < files.Count; i++)
            {
                if (i > 0)
                    builder.Append('\n');
                builder.Append(Path.GetFileName(files[i]));
            }
            return builder.ToString();
        }

        public string AgentRead(string name)
        {
            string path;
            string error;
            if (!TryScriptPath(name, out path, out error))
                return error;
            if (dirty && string.Equals(currentPath, path, StringComparison.OrdinalIgnoreCase))
                return codeField.text;
            if (!File.Exists(path))
                return "파일 없음: " + Path.GetFileName(path);
            return File.ReadAllText(path);
        }

        public string AgentWrite(string name, string content, out bool saved)
        {
            saved = false;
            string path;
            string error;
            if (!TryScriptPath(name, out path, out error))
                return error;
            if (content == null)
                return "저장 실패: 파일 내용이 없습니다.";

            if (dirty && !string.Equals(currentPath, path, StringComparison.OrdinalIgnoreCase))
                SaveCurrent();
            var text = content.Replace("\r\n", "\n").Replace('\r', '\n');
            File.WriteAllText(path, text, Utf8Bom);
            saved = true;
            Select(path, savePrevious: false);
            if (collapsed)
                SetCollapsed(false);
            SetStatus("AI가 저장함: " + Path.GetFileName(path), okColor);
            Debug.Log("Roslyn AI 저장: " + path + " (" + text.Length + "자)");
            return "저장함 " + Path.GetFileName(path);
        }

        public string AgentCompile()
        {
            if (busy)
                return "이미 작업 중입니다.";
            busy = true;
            try
            {
                if (!SaveCurrent())
                {
                    agentReport = "저장할 파일이 없습니다.";
                    SetStatus(agentReport, errorColor);
                    return agentReport;
                }

                var result = RoslynCompiler.Compile(ListScripts());
                Present(result);
                agentReport = FormatResult(result);
                return agentReport;
            }
            catch (Exception ex)
            {
                agentReport = "컴파일 실패: " + ex.Message;
                SetStatus("컴파일 실패", errorColor);
                Debug.LogException(ex);
                return agentReport;
            }
            finally
            {
                busy = false;
            }
        }

        public string AgentRun()
        {
            TryRunLatest();
            return agentReport ?? "";
        }

        static string FormatResult(CompileResult result)
        {
            if (result == null)
                return "컴파일 결과가 없습니다.";
            if (result.Success)
                return "컴파일 성공";
            var builder = new StringBuilder();
            builder.AppendLine("컴파일 실패");
            if (result.Diagnostics != null)
            {
                for (int i = 0; i < result.Diagnostics.Count; i++)
                {
                    var diag = result.Diagnostics[i];
                    var file = string.IsNullOrEmpty(diag.FilePath) ? "" : Path.GetFileName(diag.FilePath);
                    builder.Append(diag.IsError ? "error " : "warning ");
                    builder.Append(diag.Id);
                    builder.Append(' ');
                    builder.Append(file);
                    builder.Append('(');
                    builder.Append(diag.Line);
                    builder.Append(',');
                    builder.Append(diag.Column);
                    builder.Append("): ");
                    builder.AppendLine(diag.Message);
                }
            }
            if (builder.Length < 20 && !string.IsNullOrEmpty(result.RawLog))
                builder.Append(result.RawLog);
            return builder.ToString().TrimEnd();
        }

        bool TryScriptPath(string name, out string path, out string error)
        {
            path = null;
            error = null;
            var file = Path.GetFileName((name ?? "").Trim());
            if (file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                file = Path.GetFileNameWithoutExtension(file) + ".cs";
            else
                file += ".cs";
            var baseName = Path.GetFileNameWithoutExtension(file);
            if (!IsIdent(baseName) || baseName.StartsWith("_", StringComparison.Ordinal))
            {
                error = "파일 이름은 _로 시작하지 않는 C# 클래스 이름이어야 합니다.";
                return false;
            }
            path = Path.Combine(RoslynCompiler.WorkspaceDirectory, file);
            return true;
        }

        static bool IsIdent(string value)
        {
            if (string.IsNullOrEmpty(value))
                return false;
            if (!char.IsLetter(value[0]) && value[0] != '_')
                return false;
            for (int i = 1; i < value.Length; i++)
            {
                var c = value[i];
                if (!char.IsLetterOrDigit(c) && c != '_')
                    return false;
            }
            return true;
        }

        void CompileOnly()
        {
            if (busy)
                return;
            busy = true;
            try
            {
                if (!SaveCurrent())
                {
                    SetStatus("저장할 파일이 없습니다.", errorColor);
                    return;
                }
                Present(RoslynCompiler.Compile(ListScripts()));
            }
            catch (Exception ex)
            {
                SetStatus("컴파일 실패", errorColor);
                Debug.LogException(ex);
            }
            finally
            {
                busy = false;
            }
        }

        void Present(CompileResult result)
        {
            if (result.Success)
                Debug.Log(result.RawLog);
            else
                Debug.LogError(result.RawLog);

            RebuildErrors(result.Diagnostics);
            if (!result.Success)
            {
                SetCollapsed(false);
                ShowErrorsTab(true);
            }

            int errors = 0;
            int warnings = 0;
            if (result.Diagnostics != null)
            {
                for (int i = 0; i < result.Diagnostics.Count; i++)
                {
                    if (result.Diagnostics[i].IsError) errors++;
                    else warnings++;
                }
            }

            if (result.Success)
                SetStatus("컴파일 성공  경고 " + warnings + "  " + result.ElapsedSeconds.ToString("0.00") + "s", okColor);
            else
                SetStatus("컴파일 실패  오류 " + errors, errorColor);
        }

        void OpenInitialFile()
        {
            var files = ListScripts();
            if (files.Count == 0)
            {
                var path = Path.Combine(RoslynCompiler.WorkspaceDirectory, "Script1.cs");
                File.WriteAllText(path, Template("Script1"), Utf8Bom);
                files.Add(path);
            }
            var pathToOpen = files[0];
            try
            {
                pathToOpen = RoslynWorkspace.StartupSource(RoslynCompiler.WorkspaceDirectory, files) ?? pathToOpen;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Debug.LogWarning("마지막으로 연 파일을 복원하지 못했습니다: " + ex.Message);
            }
            Select(pathToOpen);
        }

        void DeleteCurrent()
        {
            if (busy)
                return;
            if (string.IsNullOrEmpty(currentPath) || !File.Exists(currentPath))
            {
                SetStatus("삭제할 파일이 없습니다.", errorColor);
                return;
            }

            var name = Path.GetFileName(currentPath);
            try
            {
                File.Delete(currentPath);
            }
            catch (Exception ex)
            {
                SetStatus("삭제 실패", errorColor);
                Debug.LogException(ex);
                return;
            }

            currentPath = null;
            dirty = false;
            var files = ListScripts();
            if (files.Count == 0)
            {
                var path = Path.Combine(RoslynCompiler.WorkspaceDirectory, "Script1.cs");
                File.WriteAllText(path, Template("Script1"), Utf8Bom);
                Select(path);
            }
            else
            {
                Select(files[0]);
            }

            ResetWorld();
            SetStatus(name + " 삭제됨", okColor);
        }

        void ResetGenerated()
        {
            if (busy)
                return;
            if (RoslynChat.IsBusy)
            {
                SetStatus("대화가 끝난 뒤에 초기화하세요.", errorColor);
                return;
            }

            var dir = RoslynCompiler.WorkspaceDirectory;
            Directory.CreateDirectory(dir);
            DeleteMatching(dir, "*.cs");
            var bin = Path.Combine(dir, "bin");
            if (Directory.Exists(bin))
            {
                DeleteMatching(bin, "*.dll");
                DeleteMatching(bin, "*.pdb");
                DeleteMatching(bin, "*.rsp");
            }

            var path = Path.Combine(dir, "Script1.cs");
            File.WriteAllText(path, Template("Script1"), Utf8Bom);
            Select(path, savePrevious: false);
            RebuildErrors(new List<CompileDiagnostic>());
            ClearOutput();
            RoslynChat.ClearConversation();
            ResetWorld();
            SetStatus("생성 코드를 초기화했습니다.", okColor);
        }

        static void DeleteMatching(string directory, string pattern)
        {
            var files = Directory.GetFiles(directory, pattern);
            for (int i = 0; i < files.Length; i++)
            {
                try
                {
                    File.Delete(files[i]);
                }
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogWarning(files[i] + " 삭제 실패: " + ex.Message);
                }
            }
        }

        void NewFile()
        {
            SaveCurrent();
            int n = 1;
            string path;
            do
            {
                path = Path.Combine(RoslynCompiler.WorkspaceDirectory, "Script" + n + ".cs");
                n++;
            } while (File.Exists(path));

            var className = MakeClassName(path);
            File.WriteAllText(path, Template(className), Utf8Bom);
            Select(path);
            if (codeField != null)
                codeField.ActivateInputField();
        }

        void Select(string path, bool savePrevious = true)
        {
            if (savePrevious && dirty && !string.IsNullOrEmpty(currentPath) &&
                !string.Equals(currentPath, path, StringComparison.OrdinalIgnoreCase))
                SaveCurrent();

            currentPath = Path.GetFullPath(path);
            var text = File.Exists(currentPath) ? File.ReadAllText(currentPath) : "";
            text = text.Replace("\r\n", "\n").Replace("\r", "\n");
            SetCode(text);
            try
            {
                RoslynWorkspace.RememberSource(RoslynCompiler.WorkspaceDirectory, currentPath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Debug.LogWarning("파일 선택을 기억하지 못했습니다: " + ex.Message);
            }
            RebuildFileButtons();
            UpdateHeader();
        }

        bool SaveCurrent()
        {
            if (string.IsNullOrEmpty(currentPath) || codeField == null)
                return false;
            if (!dirty && File.Exists(currentPath))
                return true;
            var text = (codeField.text ?? "").Replace("\r\n", "\n").Replace("\r", "\n");
            File.WriteAllText(currentPath, text, Utf8Bom);
            dirty = false;
            UpdateHeader();
            return true;
        }

        void SetCode(string text)
        {
            codeField.SetDocumentText(text ?? "");
            pendingCaret = 0;
            shortcutTextLength = -1;
            dirty = false;
            UpdateLineNumbers();
            codeField.ForceLabelUpdate();
            if (codeScroll != null && codeContent != null)
            {
                codeScroll.StopMovement();
                codeContent.anchoredPosition = Vector2.zero;
                codeScroll.verticalNormalizedPosition = 1f;
            }
            UpdateHeader();
        }

        void UpdateHeader()
        {
            if (header == null)
                return;
            var name = string.IsNullOrEmpty(currentPath) ? "(없음)" : Path.GetFileName(currentPath);
            header.text = dirty ? name + " *" : name;
            if (dockLabel != null)
                dockLabel.text = header.text;
        }

        void SetStatus(string message, Color color)
        {
            if (status == null)
                return;
            status.text = message;
            status.color = color;
        }

        List<string> ListScripts()
        {
            var dir = RoslynCompiler.WorkspaceDirectory;
            Directory.CreateDirectory(dir);
            return new List<string>(RoslynWorkspace.ListSources(dir));
        }

        void GoTo(CompileDiagnostic diag)
        {
            if (diag == null)
                return;
            if (!string.IsNullOrEmpty(diag.FilePath) && File.Exists(diag.FilePath))
            {
                var full = Path.GetFullPath(diag.FilePath);
                if (!string.Equals(full, currentPath, StringComparison.OrdinalIgnoreCase))
                    Select(full);
            }
            FocusLine(diag.Line, diag.Column);
        }

        void FocusLine(int line, int column)
        {
            if (codeField == null || line <= 0)
                return;
            var text = codeField.text ?? "";
            int index = 0;
            int current = 1;
            while (current < line && index < text.Length)
            {
                if (text[index] == '\n')
                    current++;
                index++;
            }
            int col = Mathf.Max(1, column);
            for (int i = 1; i < col && index < text.Length && text[index] != '\n'; i++)
                index++;

            pendingCaret = index;
            codeField.caretPosition = index;
            codeField.selectionAnchorPosition = index;
            codeField.selectionFocusPosition = index;
            codeField.ActivateInputField();
        }

        void InsertAtCaret(string insertion)
        {
            var text = codeField.text ?? "";
            int a = Mathf.Clamp(Mathf.Min(codeField.caretPosition, codeField.selectionAnchorPosition), 0, text.Length);
            int b = Mathf.Clamp(Mathf.Max(codeField.caretPosition, codeField.selectionAnchorPosition), 0, text.Length);
            suppress = true;
            codeField.text = text.Substring(0, a) + insertion + text.Substring(b);
            suppress = false;
            dirty = true;
            pendingCaret = a + insertion.Length;
            UpdateLineNumbers();
            UpdateHeader();
        }

        void OutdentLine()
        {
            var text = codeField.text ?? "";
            int caret = Mathf.Clamp(codeField.caretPosition, 0, text.Length);
            int lineStart = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1);
            lineStart = lineStart < 0 ? 0 : lineStart + 1;
            int remove = 0;
            while (remove < 4 && lineStart + remove < text.Length && text[lineStart + remove] == ' ')
                remove++;
            if (remove == 0)
                return;

            suppress = true;
            codeField.text = text.Remove(lineStart, remove);
            suppress = false;
            dirty = true;
            pendingCaret = Mathf.Max(lineStart, caret - remove);
            UpdateLineNumbers();
            UpdateHeader();
        }

        void UpdateLineNumbers()
        {
            if (lineText == null || codeField == null)
                return;
            var text = codeField.text ?? "";
            int count = 1;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n')
                    count++;
            }

            var builder = new StringBuilder(count * 4);
            for (int i = 1; i <= count; i++)
            {
                if (i > 1)
                    builder.Append('\n');
                builder.Append(i);
            }
            lineText.text = builder.ToString();
            revealedCaret = -1;
            SyncCodeScroll();
        }

        void SyncCodeScroll()
        {
            if (codeField == null || codeField.textComponent == null || codeContent == null)
                return;
            var label = codeField.textComponent;
            var textRt = label.rectTransform;
            float width = textRt.rect.width;
            float scale = label.pixelsPerUnit;
            if (width < 2f || label.font == null || scale <= 0f)
                return;

            // uGUI's Text only contains the slice that currently fits inside the InputField.
            // Measure the full document so the outer ScrollRect can fit the whole file.
            var source = codeField.text ?? "";
            if (!ReferenceEquals(measuredCode, source) || measuredWidth != width || measuredScale != scale)
            {
                var sample = source.Length == 0 || source[source.Length - 1] == '\n' ? source + " " : source;
                var settings = label.GetGenerationSettings(new Vector2(width, 0f));
                settings.verticalOverflow = VerticalWrapMode.Overflow;
                measuredHeight = Mathf.Max(CodeFontSize, Mathf.Ceil(codeLayout.GetPreferredHeight(sample, settings) / scale)) + 4f;
                measuredCode = source;
                measuredWidth = width;
                measuredScale = scale;
            }

            float preferred = measuredHeight;
            if (Mathf.Abs(textRt.sizeDelta.y - preferred) > 0.5f)
                textRt.sizeDelta = new Vector2(textRt.sizeDelta.x, preferred);
            if (lineText != null && Mathf.Abs(lineText.rectTransform.sizeDelta.y - preferred) > 0.5f)
                lineText.rectTransform.sizeDelta = new Vector2(40f, preferred);

            float contentH = preferred + 14f;
            if (Mathf.Abs(codeContent.sizeDelta.y - contentH) > 0.5f)
                codeContent.sizeDelta = new Vector2(codeContent.sizeDelta.x, contentH);
        }

        void RevealCaret()
        {
            if (codeScroll == null || codeField == null || codeScroll.viewport == null || codeScroll.content == null)
                return;
            var text = codeField.text ?? "";
            int caret = Mathf.Clamp(codeField.caretPosition, 0, text.Length);
            if (caret == revealedCaret)
                return;
            revealedCaret = caret;
            float lineHeight = CodeFontSize + 4f;
            int line = 0;
            for (int i = 0; i < caret; i++)
            {
                if (text[i] == '\n')
                    line++;
            }

            float view = codeScroll.viewport.rect.height;
            float contentH = codeScroll.content.rect.height;
            float span = contentH - view;
            if (span <= 1f)
                return;

            float top = line * lineHeight;
            float bottom = top + lineHeight + 8f;
            float offset = (1f - codeScroll.verticalNormalizedPosition) * span;
            if (top < offset)
                codeScroll.verticalNormalizedPosition = 1f - Mathf.Clamp01(top / span);
            else if (bottom > offset + view)
                codeScroll.verticalNormalizedPosition = 1f - Mathf.Clamp01((bottom - view) / span);
        }

        void RebuildFileButtons()
        {
            if (fileListContent == null)
                return;
            for (int i = fileListContent.childCount - 1; i >= 0; i--)
            {
                var previous = fileListContent.GetChild(i).gameObject;
                previous.SetActive(false);
                Destroy(previous);
            }

            var files = ListScripts();
            for (int i = 0; i < files.Count; i++)
            {
                var path = files[i];
                var selected = string.Equals(path, currentPath, StringComparison.OrdinalIgnoreCase);
                var button = CreateButton(fileListContent, Path.GetFileName(path), uiFont, 13, selected ? selectedColor : fileButtonColor, 24);
                var text = button.GetComponentInChildren<Text>();
                text.alignment = TextAnchor.MiddleLeft;
                var captured = path;
                button.onClick.AddListener(() => Select(captured));
            }
        }

        void RebuildErrors(List<CompileDiagnostic> diags)
        {
            if (errorContent == null)
                return;
            for (int i = errorContent.childCount - 1; i >= 0; i--)
                Destroy(errorContent.GetChild(i).gameObject);

            if (diags == null || diags.Count == 0)
            {
                CreateLabel(errorContent, "오류 없음", uiFont, 13, mutedColor, 22);
                return;
            }

            for (int i = 0; i < diags.Count; i++)
            {
                var diag = diags[i];
                var where = diag.Line > 0 ? " (" + diag.Line + "," + diag.Column + ")" : "";
                var file = string.IsNullOrEmpty(diag.FilePath) ? "" : Path.GetFileName(diag.FilePath);
                var label = (diag.IsError ? "error " : "warning ") + diag.Id + where + "  " + file + "\n" + diag.Message;
                var button = CreateButton(errorContent, label, uiFont, 12, Hex("#252526"), 42);
                var text = button.GetComponentInChildren<Text>();
                text.color = diag.IsError ? errorColor : warningColor;
                text.alignment = TextAnchor.UpperLeft;
                text.horizontalOverflow = HorizontalWrapMode.Wrap;
                var captured = diag;
                button.onClick.AddListener(() => GoTo(captured));
            }
        }

        void ShowErrorsTab(bool errors)
        {
            if (errorScroll != null)
                errorScroll.gameObject.SetActive(errors);
            if (outputScroll != null)
                outputScroll.gameObject.SetActive(!errors);
            if (errorTab != null)
                errorTab.image.color = errors ? tabOn : tabOff;
            if (outputTab != null)
                outputTab.image.color = errors ? tabOff : tabOn;
        }

        void AppendOutput(string message)
        {
            if (string.IsNullOrEmpty(message) || outputText == null)
                return;
            var lines = message.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Length == 0)
                    continue;
                outputLines.Add(lines[i]);
            }
            while (outputLines.Count > 200)
                outputLines.RemoveAt(0);

            var builder = new StringBuilder();
            for (int i = 0; i < outputLines.Count; i++)
            {
                if (i > 0)
                    builder.Append('\n');
                builder.Append(outputLines[i]);
            }
            outputText.text = builder.ToString();
        }

        void ClearOutput()
        {
            outputLines.Clear();
            if (outputText != null)
                outputText.text = "";
            if (outputScroll != null)
                outputScroll.verticalNormalizedPosition = 1f;
        }

        void OnUnityLog(string condition, string stackTrace, LogType type)
        {
            var prefix = type == LogType.Error || type == LogType.Exception || type == LogType.Assert
                ? "[error] "
                : type == LogType.Warning ? "[warn] " : "";
            AppendOutput(prefix + condition);
        }

        void BuildStage()
        {
            sceneCamera = Camera.main;
            ResetSceneCamera();
            CreateStageGeometry();
        }

        void ResetSceneCamera()
        {
            if (sceneCamera == null)
                sceneCamera = new GameObject("Main Camera").AddComponent<Camera>();
            var camera = sceneCamera;
            camera.transform.SetParent(null);
            camera.tag = "MainCamera";
            camera.gameObject.SetActive(true);
            camera.enabled = true;
            camera.transform.position = new Vector3(0.4f, 2.15f, -7.4f);
            camera.transform.rotation = Quaternion.LookRotation(new Vector3(3.4f, 0.45f, 0f) - camera.transform.position, Vector3.up);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Hex("#15171A");
            camera.orthographic = false;
            camera.fieldOfView = 48f;
            EnsureUrpCamera(camera);
            keptRootIds.Add(camera.gameObject.GetInstanceID());
        }

        void CreateStageGeometry()
        {
            floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "StageFloor";
            floor.transform.position = new Vector3(4.1f, 0f, 0f);
            floor.transform.localScale = new Vector3(0.55f, 1f, 0.55f);
            Paint(floor, Hex("#2A2E33"));
            keptRootIds.Add(floor.GetInstanceID());

            stage = GameObject.CreatePrimitive(PrimitiveType.Cube);
            stage.name = "Stage";
            stage.transform.position = new Vector3(4.15f, 0.55f, 0f);
            Paint(stage, Hex("#E0A15A"));
            keptRootIds.Add(stage.GetInstanceID());
        }

        void RememberRoots()
        {
            var roots = SceneManager.GetActiveScene().GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i] != null)
                    keptRootIds.Add(roots[i].GetInstanceID());
            }
        }

        void ResetWorld()
        {
            EndFly();
            RoslynLiveLoader.Clear();
            var roots = SceneManager.GetActiveScene().GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                var root = roots[i];
                if (root == null || keptRootIds.Contains(root.GetInstanceID()))
                    continue;
                DestroyImmediate(root);
            }

            if (sceneCamera != null)
                ClearChildren(sceneCamera.gameObject);
            ResetSceneCamera();
            DestroyStageGeometry(floor);
            DestroyStageGeometry(stage);
            CreateStageGeometry();
        }

        void DestroyStageGeometry(GameObject target)
        {
            if (target == null)
                return;
            keptRootIds.Remove(target.GetInstanceID());
            DestroyImmediate(target);
        }

        static void ClearChildren(GameObject go)
        {
            for (int i = go.transform.childCount - 1; i >= 0; i--)
                DestroyImmediate(go.transform.GetChild(i).gameObject);
        }

        void BuildUi()
        {
            var canvasGo = new GameObject("RoslynCanvas", typeof(RectTransform));
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1600f, 900f);
            scaler.matchWidthOrHeight = 0.35f;
            canvasGo.AddComponent<GraphicRaycaster>();

            var hint = CreateLabel(canvasGo.transform, "F2 접기    F5 실행", uiFont, 14, Hex("#C8C8C8"), 0);
            hint.alignment = TextAnchor.UpperRight;
            hint.raycastTarget = false;
            var hintLe = hint.GetComponent<LayoutElement>();
            if (hintLe != null)
                Destroy(hintLe);
            var hintRt = hint.rectTransform;
            hintRt.anchorMin = new Vector2(1f, 1f);
            hintRt.anchorMax = new Vector2(1f, 1f);
            hintRt.pivot = new Vector2(1f, 1f);
            hintRt.anchoredPosition = new Vector2(-16f, -12f);
            hintRt.sizeDelta = new Vector2(320f, 24f);

            var panel = CreatePanel(canvasGo.transform, Hex("#181818"));
            var panelRt = panel.rectTransform;
            panelRt.anchorMin = new Vector2(0f, 0f);
            panelRt.anchorMax = new Vector2(0.66f, 1f);
            panelRt.offsetMin = new Vector2(10f, 10f);
            panelRt.offsetMax = new Vector2(-6f, -10f);
            var panelLayout = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            panelLayout.padding = new RectOffset(8, 8, 8, 8);
            panelLayout.spacing = 6f;
            panelLayout.childAlignment = TextAnchor.UpperLeft;
            panelLayout.childControlWidth = true;
            panelLayout.childControlHeight = true;
            panelLayout.childForceExpandWidth = true;
            panelLayout.childForceExpandHeight = false;

            var toolbar = CreateRect("Toolbar", panel.transform);
            var toolbarLayout = toolbar.gameObject.AddComponent<HorizontalLayoutGroup>();
            toolbarLayout.spacing = 6f;
            toolbarLayout.childAlignment = TextAnchor.MiddleLeft;
            toolbarLayout.childControlWidth = true;
            toolbarLayout.childControlHeight = true;
            toolbarLayout.childForceExpandWidth = false;
            toolbarLayout.childForceExpandHeight = false;
            var toolbarLe = toolbar.gameObject.AddComponent<LayoutElement>();
            toolbarLe.preferredHeight = 36f;
            toolbarLe.minHeight = 36f;
            toolbarLe.flexibleHeight = 0f;

            FitToolbarButton(CreateButton(toolbar, "접기", uiFont, 13, Hex("#3C3C3C"), 28), 64f).onClick.AddListener(() => SetCollapsed(true));
            FitToolbarButton(CreateButton(toolbar, "채팅", uiFont, 13, Hex("#3C3C3C"), 28), 64f).onClick.AddListener(RoslynChat.Toggle);

            header = CreateLabel(toolbar, "Script1.cs", uiFont, 14, Hex("#D4D4D4"), 0);
            header.alignment = TextAnchor.MiddleLeft;
            header.horizontalOverflow = HorizontalWrapMode.Overflow;
            header.verticalOverflow = VerticalWrapMode.Truncate;
            var headerLe = header.gameObject.AddComponent<LayoutElement>();
            headerLe.flexibleWidth = 1f;
            headerLe.flexibleHeight = 0f;
            headerLe.minHeight = 28f;
            headerLe.preferredHeight = 28f;

            FitToolbarButton(CreateButton(toolbar, "저장", uiFont, 13, Hex("#3C3C3C"), 28), 64f).onClick.AddListener(SaveCurrentButton);
            FitToolbarButton(CreateButton(toolbar, "컴파일", uiFont, 13, Hex("#3C3C3C"), 28), 84f).onClick.AddListener(CompileOnly);
            FitToolbarButton(CreateButton(toolbar, "실행", uiFont, 13, Hex("#0E639C"), 28), 64f).onClick.AddListener(Run);

            var body = CreateRect("Body", panel.transform);
            var bodyLe = body.gameObject.AddComponent<LayoutElement>();
            bodyLe.flexibleHeight = 1f;
            bodyLe.minHeight = 240f;
            var bodyLayout = body.gameObject.AddComponent<HorizontalLayoutGroup>();
            bodyLayout.spacing = 6f;
            bodyLayout.childAlignment = TextAnchor.UpperLeft;
            bodyLayout.childControlWidth = true;
            bodyLayout.childControlHeight = true;
            bodyLayout.childForceExpandWidth = false;
            bodyLayout.childForceExpandHeight = true;

            var files = CreatePanel(body, Hex("#252526"));
            var filesLe = files.gameObject.AddComponent<LayoutElement>();
            filesLe.preferredWidth = 128f;
            filesLe.minWidth = 112f;
            filesLe.flexibleWidth = 0f;
            var filesLayout = files.gameObject.AddComponent<VerticalLayoutGroup>();
            filesLayout.padding = new RectOffset(6, 6, 6, 6);
            filesLayout.spacing = 6f;
            filesLayout.childControlWidth = true;
            filesLayout.childControlHeight = true;
            filesLayout.childForceExpandWidth = true;
            filesLayout.childForceExpandHeight = false;
            CreateLabel(files.transform, "스크립트", uiFont, 12, mutedColor, 18);
            CreateButton(files.transform, "새 파일", uiFont, 13, Hex("#3C3C3C"), 26).onClick.AddListener(NewFile);
            CreateButton(files.transform, "삭제", uiFont, 13, Hex("#3C3C3C"), 26).onClick.AddListener(DeleteCurrent);
            CreateButton(files.transform, "전체 초기화", uiFont, 13, Hex("#5A2A2A"), 26).onClick.AddListener(ResetGenerated);
            var fileScroll = CreateScroll(files.transform, Hex("#252526"));
            var fileScrollLe = fileScroll.gameObject.AddComponent<LayoutElement>();
            fileScrollLe.flexibleHeight = 1f;
            fileScrollLe.minHeight = 80f;
            PrepareListContent(fileScroll);
            fileListContent = fileScroll.content;

            var editor = CreatePanel(body, Hex("#1E1E1E"));
            var editorLe = editor.gameObject.AddComponent<LayoutElement>();
            editorLe.flexibleWidth = 1f;
            var editorLayout = editor.gameObject.AddComponent<VerticalLayoutGroup>();
            editorLayout.spacing = 4f;
            editorLayout.childControlWidth = true;
            editorLayout.childControlHeight = true;
            editorLayout.childForceExpandWidth = true;
            editorLayout.childForceExpandHeight = false;

            var codeArea = CreatePanel(editor.transform, Hex("#1E1E1E"));
            var codeLe = codeArea.gameObject.AddComponent<LayoutElement>();
            codeLe.flexibleHeight = 1f;
            codeLe.minHeight = 240f;
            BuildCodeField(codeArea.transform);

            var bottom = CreateRect("Bottom", editor.transform);
            var bottomLe = bottom.gameObject.AddComponent<LayoutElement>();
            bottomLe.preferredHeight = 108f;
            bottomLe.minHeight = 88f;
            var bottomLayout = bottom.gameObject.AddComponent<VerticalLayoutGroup>();
            bottomLayout.spacing = 0f;
            bottomLayout.childControlWidth = true;
            bottomLayout.childControlHeight = true;
            bottomLayout.childForceExpandWidth = true;
            bottomLayout.childForceExpandHeight = false;

            var tabs = CreateRect("Tabs", bottom);
            var tabsImage = tabs.gameObject.AddComponent<Image>();
            tabsImage.color = Hex("#252526");
            var tabsLe = tabs.gameObject.AddComponent<LayoutElement>();
            tabsLe.preferredHeight = 28f;
            tabsLe.minHeight = 28f;
            var tabsLayout = tabs.gameObject.AddComponent<HorizontalLayoutGroup>();
            tabsLayout.padding = new RectOffset(4, 4, 2, 2);
            tabsLayout.spacing = 4f;
            tabsLayout.childAlignment = TextAnchor.MiddleLeft;
            tabsLayout.childControlWidth = true;
            tabsLayout.childControlHeight = true;
            tabsLayout.childForceExpandWidth = false;
            tabsLayout.childForceExpandHeight = true;
            errorTab = CreateButton(tabs, "오류", uiFont, 12, tabOn, 24);
            outputTab = CreateButton(tabs, "출력", uiFont, 12, tabOff, 24);
            errorTab.onClick.AddListener(() => ShowErrorsTab(true));
            outputTab.onClick.AddListener(() => ShowErrorsTab(false));
            errorTab.GetComponent<LayoutElement>().preferredWidth = 64f;
            outputTab.GetComponent<LayoutElement>().preferredWidth = 64f;
            var spacer = CreateRect("Spacer", tabs);
            var spacerLe = spacer.gameObject.AddComponent<LayoutElement>();
            spacerLe.flexibleWidth = 1f;
            var clear = CreateButton(tabs, "지우기", uiFont, 12, Hex("#3C3C3C"), 24);
            clear.onClick.AddListener(ClearOutput);
            clear.GetComponent<LayoutElement>().preferredWidth = 64f;

            var pages = CreateRect("Pages", bottom);
            var pagesLe = pages.gameObject.AddComponent<LayoutElement>();
            pagesLe.flexibleHeight = 1f;
            pagesLe.minHeight = 56f;

            errorScroll = CreateScroll(pages, Hex("#1E1E1E"));
            Stretch(errorScroll.GetComponent<RectTransform>(), 0f, 0f, 0f, 0f);
            PrepareListContent(errorScroll);
            errorContent = errorScroll.content;

            outputScroll = CreateScroll(pages, Hex("#1E1E1E"));
            Stretch(outputScroll.GetComponent<RectTransform>(), 0f, 0f, 0f, 0f);
            outputText = CreateLabel(outputScroll.viewport, "", uiFont, 12, Hex("#D4D4D4"), 0);
            outputText.alignment = TextAnchor.UpperLeft;
            outputText.horizontalOverflow = HorizontalWrapMode.Wrap;
            outputText.verticalOverflow = VerticalWrapMode.Overflow;
            outputText.raycastTarget = false;
            var outputLe = outputText.GetComponent<LayoutElement>();
            if (outputLe != null)
                Destroy(outputLe);
            var outputRt = outputText.rectTransform;
            outputRt.SetParent(outputScroll.viewport, false);
            outputRt.anchorMin = new Vector2(0f, 1f);
            outputRt.anchorMax = new Vector2(1f, 1f);
            outputRt.pivot = new Vector2(0f, 1f);
            outputRt.anchoredPosition = new Vector2(6f, -4f);
            outputRt.sizeDelta = new Vector2(-12f, 0f);
            var outputFitter = outputText.gameObject.AddComponent<ContentSizeFitter>();
            outputFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            outputFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            outputScroll.content = outputRt;

            status = CreateLabel(panel.transform, "준비", uiFont, 12, mutedColor, 20);
            status.alignment = TextAnchor.MiddleLeft;
            var statusLe = status.gameObject.AddComponent<LayoutElement>();
            statusLe.preferredHeight = 20f;
            statusLe.minHeight = 20f;

            ShowErrorsTab(false);
            idePanel = panel.gameObject;
            BuildDock(canvasGo.transform);
            BuildFlyToggle(canvasGo.transform);
            RoslynChat.Create(canvasGo.transform, uiFont, this);
        }

        void BuildFlyToggle(Transform canvas)
        {
            var root = CreateRect("FlyToggle", canvas);
            var rootRt = root;
            rootRt.anchorMin = new Vector2(0.66f, 1f);
            rootRt.anchorMax = new Vector2(0.66f, 1f);
            rootRt.pivot = new Vector2(0f, 1f);
            rootRt.anchoredPosition = new Vector2(16f, -12f);
            rootRt.sizeDelta = new Vector2(168f, 30f);
            var background = root.gameObject.AddComponent<Image>();
            background.color = Hex("#1B1B1B");

            var box = CreateRect("Box", root);
            box.anchorMin = new Vector2(0f, 0.5f);
            box.anchorMax = new Vector2(0f, 0.5f);
            box.pivot = new Vector2(0f, 0.5f);
            box.anchoredPosition = new Vector2(8f, 0f);
            box.sizeDelta = new Vector2(16f, 16f);
            var boxImage = box.gameObject.AddComponent<Image>();
            boxImage.color = Hex("#3C3C3C");
            boxImage.raycastTarget = false;

            var mark = CreateRect("Check", box);
            Stretch(mark, 3f, 3f, 3f, 3f);
            var markImage = mark.gameObject.AddComponent<Image>();
            markImage.color = Hex("#4CC2FF");
            markImage.raycastTarget = false;

            var label = CreateLabel(root, "씬 카메라", uiFont, 13, Hex("#D4D4D4"), 0);
            label.alignment = TextAnchor.MiddleLeft;
            var labelLe = label.GetComponent<LayoutElement>();
            if (labelLe != null)
                Destroy(labelLe);
            var labelRt = label.rectTransform;
            labelRt.anchorMin = Vector2.zero;
            labelRt.anchorMax = Vector2.one;
            labelRt.offsetMin = new Vector2(30f, 0f);
            labelRt.offsetMax = new Vector2(-6f, 0f);

            var toggle = root.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = boxImage;
            toggle.graphic = markImage;
            toggle.isOn = true;
            flyEnabled = true;
            toggle.onValueChanged.AddListener(value =>
            {
                flyEnabled = value;
                if (!value)
                    EndFly();
            });
            flyToggleRoot = root.gameObject;
        }

        void BuildDock(Transform canvas)
        {
            var dock = CreatePanel(canvas, Hex("#1B1B1B"));
            var dockRt = dock.rectTransform;
            dockRt.anchorMin = new Vector2(0f, 1f);
            dockRt.anchorMax = new Vector2(0f, 1f);
            dockRt.pivot = new Vector2(0f, 1f);
            dockRt.anchoredPosition = new Vector2(12f, -12f);
            dockRt.sizeDelta = new Vector2(440f, 40f);
            var layout = dock.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(6, 6, 6, 6);
            layout.spacing = 6f;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = true;

            var open = CreateButton(dock.transform, "코드", uiFont, 13, Hex("#0E639C"), 28);
            open.onClick.AddListener(() => SetCollapsed(false));
            CreateButton(dock.transform, "채팅", uiFont, 13, Hex("#3C3C3C"), 28).onClick.AddListener(RoslynChat.Toggle);
            var openLe = open.GetComponent<LayoutElement>();
            openLe.minWidth = 64f;
            openLe.preferredWidth = 64f;

            dockLabel = CreateLabel(dock.transform, "Script1.cs", uiFont, 13, Hex("#D4D4D4"), 28);
            dockLabel.alignment = TextAnchor.MiddleLeft;
            var labelLe = dockLabel.gameObject.AddComponent<LayoutElement>();
            labelLe.flexibleWidth = 1f;
            labelLe.minHeight = 28f;

            var run = CreateButton(dock.transform, "실행", uiFont, 13, Hex("#3C3C3C"), 28);
            run.onClick.AddListener(Run);
            var runLe = run.GetComponent<LayoutElement>();
            runLe.minWidth = 64f;
            runLe.preferredWidth = 64f;

            dockBar = dock.gameObject;
            dockBar.SetActive(false);
        }

        void SetCollapsed(bool value)
        {
            collapsed = value;
            if (idePanel != null)
                idePanel.SetActive(!value);
            if (dockBar != null)
                dockBar.SetActive(value);
            if (value && codeField != null)
                codeField.DeactivateInputField();
        }

        void SaveCurrentButton()
        {
            if (SaveCurrent())
                SetStatus("저장됨", okColor);
        }

        void BuildCodeField(Transform parent)
        {
            parent.gameObject.AddComponent<RectMask2D>();

            var scrollRt = CreateRect("CodeScroll", parent);
            Stretch(scrollRt, 0f, 0f, 0f, 0f);
            codeScroll = scrollRt.gameObject.AddComponent<ScrollRect>();
            codeScroll.horizontal = false;
            codeScroll.movementType = ScrollRect.MovementType.Clamped;
            codeScroll.scrollSensitivity = 28f;
            codeScroll.verticalScrollbar = CreateVerticalScrollbar(scrollRt);
            codeScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;
            codeScroll.verticalScrollbarSpacing = 2f;

            var viewport = CreateRect("Viewport", scrollRt);
            Stretch(viewport, 0f, 0f, 0f, 0f);
            viewport.gameObject.AddComponent<RectMask2D>();
            codeScroll.viewport = viewport;

            codeContent = CreateRect("Content", viewport);
            codeContent.anchorMin = new Vector2(0f, 1f);
            codeContent.anchorMax = new Vector2(1f, 1f);
            codeContent.pivot = new Vector2(0f, 1f);
            codeContent.anchoredPosition = Vector2.zero;
            codeContent.sizeDelta = new Vector2(0f, 200f);
            codeScroll.content = codeContent;

            var inputGo = CreateRect("CodeInput", codeContent);
            Stretch(inputGo, 46f, 0f, 0f, 0f);
            var image = inputGo.gameObject.AddComponent<Image>();
            image.color = Hex("#1E1E1E");

            var textGo = CreateRect("Text", inputGo);
            var textRt = textGo;
            textRt.anchorMin = new Vector2(0f, 1f);
            textRt.anchorMax = new Vector2(1f, 1f);
            textRt.pivot = new Vector2(0f, 1f);
            textRt.anchoredPosition = new Vector2(8f, -6f);
            textRt.sizeDelta = new Vector2(-12f, 200f);
            var codeText = textGo.gameObject.AddComponent<Text>();
            codeText.font = codeFont;
            codeText.fontSize = CodeFontSize;
            codeText.color = Hex("#D4D4D4");
            codeText.supportRichText = false;
            codeText.alignment = TextAnchor.UpperLeft;
            codeText.horizontalOverflow = HorizontalWrapMode.Overflow;
            codeText.verticalOverflow = VerticalWrapMode.Overflow;
            codeText.raycastTarget = false;

            codeField = inputGo.gameObject.AddComponent<CodeInputField>();
            codeField.textComponent = codeText;
            codeField.targetGraphic = image;
            codeField.lineType = InputField.LineType.MultiLineNewline;
            codeField.caretColor = Color.white;
            codeField.customCaretColor = true;
            codeField.caretWidth = 2;
            codeField.selectionColor = new Color(0.22f, 0.44f, 0.76f, 0.45f);
            var navigation = codeField.navigation;
            navigation.mode = Navigation.Mode.None;
            codeField.navigation = navigation;
            codeField.onValidateInput = ValidateCode;
            codeField.onValueChanged.AddListener(OnCodeChanged);

            var gutter = CreateLabel(textGo, "1", codeFont, CodeFontSize, Hex("#858585"), 0);
            gutter.alignment = TextAnchor.UpperRight;
            gutter.supportRichText = false;
            gutter.horizontalOverflow = HorizontalWrapMode.Overflow;
            gutter.verticalOverflow = VerticalWrapMode.Overflow;
            gutter.raycastTarget = false;
            var gutterLe = gutter.GetComponent<LayoutElement>();
            if (gutterLe != null)
                Destroy(gutterLe);
            var gutterRt = gutter.rectTransform;
            gutterRt.anchorMin = new Vector2(0f, 1f);
            gutterRt.anchorMax = new Vector2(0f, 1f);
            gutterRt.pivot = new Vector2(1f, 1f);
            gutterRt.anchoredPosition = new Vector2(-12f, 0f);
            gutterRt.sizeDelta = new Vector2(40f, 40f);
            lineText = gutter;

            var codeLe = inputGo.gameObject.AddComponent<LayoutElement>();
            codeLe.flexibleHeight = 1f;
            codeLe.minHeight = 160f;
        }

        void OnCodeChanged(string value)
        {
            if (suppress)
                return;
            dirty = true;
            UpdateLineNumbers();
            UpdateHeader();
        }

        char ValidateCode(string text, int index, char added)
        {
            if (added == '\t')
                return '\0';
            return added;
        }

        static void EnsureEventSystem()
        {
            if (FindFirstObjectByType<EventSystem>() != null)
                return;
            var go = new GameObject("EventSystem");
            go.AddComponent<EventSystem>();
            go.AddComponent<StandaloneInputModule>();
        }

        static void EnsureUrpCamera(Camera camera)
        {
            var type = Type.GetType("UnityEngine.Rendering.Universal.UniversalAdditionalCameraData, Unity.RenderPipelines.Universal.Runtime");
            if (type == null || camera.GetComponent(type) != null)
                return;
            camera.gameObject.AddComponent(type);
        }

        void Paint(GameObject target, Color color)
        {
            var renderer = target.GetComponent<Renderer>();
            if (renderer == null)
                return;
            var shader = runtimeLit != null ? runtimeLit.shader : Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
                shader = Shader.Find("Sprites/Default");
            if (shader == null)
                return;
            var material = new Material(shader);
            if (material.HasProperty("_BaseColor"))
                material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color"))
                material.SetColor("_Color", color);
            renderer.sharedMaterial = material;
        }

        static string Template(string className)
        {
            return "using UnityEngine;\n\npublic class " + className + " : MonoBehaviour\n{\n}\n";
        }

        static string MakeClassName(string path)
        {
            var baseName = Path.GetFileNameWithoutExtension(path);
            var builder = new StringBuilder();
            for (int i = 0; i < baseName.Length; i++)
            {
                var c = baseName[i];
                if (char.IsLetterOrDigit(c) || c == '_')
                    builder.Append(c);
            }
            if (builder.Length == 0 || char.IsDigit(builder[0]))
                builder.Insert(0, "Script");
            return builder.ToString();
        }

        static Font LoadFont(string[] names, int size, bool mono)
        {
            var installed = new HashSet<string>(Font.GetOSInstalledFontNames());
            for (int i = 0; i < names.Length; i++)
            {
                if (!installed.Contains(names[i]))
                    continue;
                var font = Font.CreateDynamicFontFromOSFont(names[i], size);
                if (font != null)
                    return font;
            }
            var builtin = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (builtin != null)
                return builtin;
            return Font.CreateDynamicFontFromOSFont(mono ? "Courier New" : "Arial", size);
        }

        static Color Hex(string html)
        {
            Color color;
            if (ColorUtility.TryParseHtmlString(html, out color))
                return color;
            return Color.white;
        }

        static Image CreatePanel(Transform parent, Color color)
        {
            var rect = CreateRect("Panel", parent);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            return image;
        }

        static RectTransform CreateRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.localScale = Vector3.one;
            return rect;
        }

        static void Stretch(RectTransform rect, float left, float bottom, float right, float top)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
        }

        static Text CreateLabel(Transform parent, string value, Font font, int size, Color color, float height)
        {
            var rect = CreateRect("Label", parent);
            var text = rect.gameObject.AddComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.color = color;
            text.text = value;
            text.alignment = TextAnchor.MiddleLeft;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.raycastTarget = false;
            if (height > 0f)
            {
                var element = rect.gameObject.AddComponent<LayoutElement>();
                element.preferredHeight = height;
                element.minHeight = height;
            }
            return text;
        }

        static Button CreateButton(Transform parent, string value, Font font, int size, Color color, float height)
        {
            var rect = CreateRect("Button", parent);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.15f, 1.15f, 1.15f, 1f);
            colors.pressedColor = new Color(0.85f, 0.85f, 0.85f, 1f);
            colors.selectedColor = Color.white;
            button.colors = colors;

            var label = CreateLabel(rect, value, font, size, Hex("#F3F3F3"), 0);
            label.alignment = TextAnchor.MiddleCenter;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.raycastTarget = false;
            Stretch(label.rectTransform, 6f, 2f, 6f, 2f);

            var element = rect.gameObject.AddComponent<LayoutElement>();
            element.minHeight = height;
            element.preferredHeight = height;
            element.minWidth = 64f;
            element.flexibleHeight = 0f;
            return button;
        }

        static Button FitToolbarButton(Button button, float width)
        {
            var element = button.GetComponent<LayoutElement>();
            element.minWidth = width;
            element.preferredWidth = width;
            element.flexibleWidth = 0f;
            element.minHeight = 28f;
            element.preferredHeight = 28f;
            element.flexibleHeight = 0f;
            return button;
        }

        static Scrollbar CreateVerticalScrollbar(RectTransform parent)
        {
            var root = CreateRect("VScrollbar", parent);
            root.anchorMin = new Vector2(1f, 0f);
            root.anchorMax = new Vector2(1f, 1f);
            root.pivot = new Vector2(1f, 0.5f);
            root.sizeDelta = new Vector2(10f, 0f);
            root.anchoredPosition = Vector2.zero;
            var track = root.gameObject.AddComponent<Image>();
            track.color = Hex("#2A2A2A");

            var bar = root.gameObject.AddComponent<Scrollbar>();
            bar.direction = Scrollbar.Direction.BottomToTop;

            var sliding = CreateRect("Sliding Area", root);
            Stretch(sliding, 1f, 1f, 1f, 1f);

            var handle = CreateRect("Handle", sliding);
            Stretch(handle, 1f, 1f, 1f, 1f);
            var handleImage = handle.gameObject.AddComponent<Image>();
            handleImage.color = Hex("#6E6E6E");
            bar.handleRect = handle;
            bar.targetGraphic = handleImage;
            return bar;
        }

        static ScrollRect CreateScroll(Transform parent, Color color)
        {
            var root = CreateRect("Scroll", parent);
            var image = root.gameObject.AddComponent<Image>();
            image.color = color;
            var scroll = root.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 28f;

            var viewport = CreateRect("Viewport", root);
            Stretch(viewport, 0f, 0f, 0f, 0f);
            viewport.gameObject.AddComponent<RectMask2D>();

            var content = CreateRect("Content", viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = new Vector2(0f, 0f);

            scroll.viewport = viewport;
            scroll.content = content;
            return scroll;
        }

        static void PrepareListContent(ScrollRect scroll)
        {
            var content = scroll.content;
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(4, 4, 4, 4);
            layout.spacing = 3f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }
    }
}
