using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace RoslynLab
{
    public sealed class RoslynChat : MonoBehaviour
    {
        const string SystemPrompt =
            "너는 유니티 런타임 C# 실험실의 코딩 도우미다. 답은 한국어로 짧게 한다. 코드는 채팅에 길게 붙이지 말고 write_script로 파일에 쓴다.\n" +
            "구조:\n" +
            "- 사용자가 저장한 .cs는 Generated 폴더에 있고, 실행 때 그 파일들을 하나의 DLL로 컴파일한다. 언어는 C# 10이다.\n" +
            "- 실행하면 플레이 중에 만든 오브젝트는 지워지고, 카메라와 Stage 큐브는 처음 위치와 회전으로 돌아간다. 그 다음 DLL 안의 public이고 추상이 아닌 MonoBehaviour가 전부 Stage에 AddComponent 된다.\n" +
            "- MonoBehaviour가 하나도 없으면 public static void Main() 또는 Run()을 한 번 호출한다.\n" +
            "- Stage에 붙은 스크립트의 transform은 Stage 큐브다. 플레이어를 만들려면 스크립트 안에서 Capsule 같은 오브젝트를 새로 만들고 그걸 움직여라. 실행할 때마다 그 오브젝트는 지워지므로 Awake에서 매번 생성해야 한다.\n" +
            "- 씬에 처음부터 있는 것은 카메라, 조명, 바닥 StageFloor, 큐브 Stage뿐이다. Find로 다른 이름을 찾지 마라.\n" +
            "- 셰이더는 Universal Render Pipeline/Lit 이고 색은 _BaseColor 다. UnityEditor는 쓰지 마라.\n" +
            "- 파일 이름과 클래스 이름은 같아야 한다. Player.cs면 class Player.\n" +
            "- 새 기능은 새 .cs로 만들어도 된다. Script1만 고쳐야 하는 규칙은 없다.\n" +
            "- 모든 MonoBehaviour가 동시에 Stage에 붙는다. 기존 파일이 요청을 방해할 때만 그 파일을 고친다.\n" +
            "- 카메라 추적은 LateUpdate에서 한다. RoslynLab.RoslynIde.IsSceneCameraDriving(조작할 Camera)가 true일 때만 추적을 잠시 멈춰라. 우클릭 입력 자체로 추적을 중단하면 씬 카메라 체크가 꺼져 있거나 UI 위를 클릭했을 때도 추적이 끊긴다.\n" +
            "- 입력은 Input.GetKey와 Input.GetAxis(\"Mouse X\")를 쓴다.\n" +
            "작업 순서: list_scripts, 필요한 read_script, write_script, compile. 오류가 있으면 고치고 다시 compile. 성공하면 run.";

        static RoslynChat instance;

        readonly List<string> contents = new List<string>();

        RoslynIde ide;
        Font font;
        GameObject panel;
        GameObject tab;
        RectTransform transcriptContent;
        ScrollRect transcript;
        InputField input;
        Text status;
        Button sendButton;
        bool requestBusy;
        bool thinking = true;
        string model = GeminiClient.Model;

        public static void Create(Transform parent, Font uiFont, RoslynIde host)
        {
            if (instance != null)
                return;
            var go = new GameObject("RoslynChat", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var root = go.GetComponent<RectTransform>();
            root.anchorMin = Vector2.zero;
            root.anchorMax = Vector2.one;
            root.offsetMin = Vector2.zero;
            root.offsetMax = Vector2.zero;
            instance = go.AddComponent<RoslynChat>();
            instance.font = uiFont;
            instance.ide = host;
            instance.Build();
        }

        public static bool IsBusy
        {
            get { return instance != null && instance.requestBusy; }
        }

        public static void ClearConversation()
        {
            if (instance == null || instance.requestBusy)
                return;
            instance.contents.Clear();
            var content = instance.transcriptContent;
            if (content != null)
            {
                for (int i = content.childCount - 1; i >= 0; i--)
                    Destroy(content.GetChild(i).gameObject);
            }
            instance.AddBubble("도우미", "대화가 비었습니다.", false);
            instance.SetStatus("입력하면 이어서 대화합니다.");
        }

        public static void Toggle()
        {
            if (instance == null)
                return;
            instance.SetOpen(instance.panel == null || !instance.panel.activeSelf);
        }

        public static bool Covers(Vector2 screen)
        {
            if (instance == null)
                return false;
            if (instance.panel != null && instance.panel.activeInHierarchy && Hit(instance.panel, screen))
                return true;
            if (instance.tab != null && instance.tab.activeInHierarchy && Hit(instance.tab, screen))
                return true;
            return false;
        }

        static bool Hit(GameObject go, Vector2 screen)
        {
            var rect = go.GetComponent<RectTransform>();
            return rect != null && RectTransformUtility.RectangleContainsScreenPoint(rect, screen, null);
        }

        void SetOpen(bool open)
        {
            if (panel != null)
                panel.SetActive(open);
            if (tab != null)
                tab.SetActive(!open);
            if (!open && input != null)
                input.DeactivateInputField();
        }

        void Build()
        {
            tab = MakeButton(transform, "채팅", new Color32(14, 99, 156, 255));
            var tabRt = tab.GetComponent<RectTransform>();
            tabRt.anchorMin = new Vector2(1f, 1f);
            tabRt.anchorMax = new Vector2(1f, 1f);
            tabRt.pivot = new Vector2(1f, 1f);
            tabRt.anchoredPosition = new Vector2(-16f, -44f);
            tabRt.sizeDelta = new Vector2(72f, 28f);
            tab.GetComponent<Button>().onClick.AddListener(() => SetOpen(true));

            panel = new GameObject("ChatPanel", typeof(RectTransform));
            panel.transform.SetParent(transform, false);
            var panelRt = panel.GetComponent<RectTransform>();
            panelRt.anchorMin = new Vector2(1f, 0f);
            panelRt.anchorMax = new Vector2(1f, 1f);
            panelRt.pivot = new Vector2(1f, 0.5f);
            panelRt.offsetMin = new Vector2(-432f, 12f);
            panelRt.offsetMax = new Vector2(-12f, -12f);
            var panelImage = panel.AddComponent<Image>();
            panelImage.color = new Color32(24, 24, 24, 245);
            var layout = panel.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(10, 10, 8, 8);
            layout.spacing = 8f;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            var header = new GameObject("Header", typeof(RectTransform));
            header.transform.SetParent(panel.transform, false);
            var headerLayout = header.AddComponent<HorizontalLayoutGroup>();
            headerLayout.spacing = 6f;
            headerLayout.childAlignment = TextAnchor.MiddleLeft;
            headerLayout.childControlWidth = true;
            headerLayout.childControlHeight = true;
            headerLayout.childForceExpandWidth = false;
            headerLayout.childForceExpandHeight = true;
            var headerLe = header.AddComponent<LayoutElement>();
            headerLe.preferredHeight = 32f;
            headerLe.minHeight = 32f;
            var title = MakeText(header.transform, "채팅", 16, new Color32(220, 220, 220, 255));
            var titleLe = title.gameObject.AddComponent<LayoutElement>();
            titleLe.flexibleWidth = 1f;
            titleLe.preferredHeight = 32f;
            var close = MakeButton(header.transform, "닫기", new Color32(60, 60, 60, 255));
            close.GetComponent<LayoutElement>().preferredWidth = 64f;
            close.GetComponent<Button>().onClick.AddListener(() => SetOpen(false));

            transcript = MakeScroll(panel.transform);
            var scrollLe = transcript.gameObject.AddComponent<LayoutElement>();
            scrollLe.flexibleHeight = 1f;
            scrollLe.minHeight = 160f;
            transcriptContent = transcript.content;
            var list = transcriptContent.gameObject.AddComponent<VerticalLayoutGroup>();
            list.padding = new RectOffset(4, 4, 4, 4);
            list.spacing = 8f;
            list.childControlWidth = true;
            list.childControlHeight = true;
            list.childForceExpandWidth = true;
            list.childForceExpandHeight = false;
            var fitter = transcriptContent.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            status = MakeText(panel.transform, "제미나이에 시킬 일을 입력하세요.", 12, new Color32(157, 157, 157, 255));
            var statusLe = status.gameObject.AddComponent<LayoutElement>();
            statusLe.preferredHeight = 18f;
            statusLe.minHeight = 18f;

            var composer = new GameObject("Composer", typeof(RectTransform));
            composer.transform.SetParent(panel.transform, false);
            var composerLe = composer.AddComponent<LayoutElement>();
            composerLe.preferredHeight = 78f;
            composerLe.minHeight = 78f;
            var composerLayout = composer.AddComponent<HorizontalLayoutGroup>();
            composerLayout.spacing = 6f;
            composerLayout.childAlignment = TextAnchor.LowerLeft;
            composerLayout.childControlWidth = true;
            composerLayout.childControlHeight = true;
            composerLayout.childForceExpandWidth = false;
            composerLayout.childForceExpandHeight = true;

            input = MakeInput(composer.transform);
            var inputLe = input.GetComponent<LayoutElement>();
            inputLe.flexibleWidth = 1f;
            inputLe.preferredHeight = 78f;
            input.onEndEdit.AddListener(OnInputEnd);
            sendButton = MakeButton(composer.transform, "보내기", new Color32(14, 99, 156, 255)).GetComponent<Button>();
            sendButton.GetComponent<LayoutElement>().preferredWidth = 72f;
            sendButton.onClick.AddListener(Submit);

            AddBubble("도우미", "예: 3인칭 플레이어 이동 구현해줘", false);
            SetOpen(false);
        }

        void OnInputEnd(string value)
        {
            if (!requestBusy && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)))
                Submit();
        }

        void Submit()
        {
            if (requestBusy || input == null)
                return;
            var text = (input.text ?? "").Trim();
            if (text.Length == 0)
                return;
            var key = GeminiClient.LoadKey(out var keyError);
            if (string.IsNullOrEmpty(key))
            {
                AddBubble("도우미", keyError, false);
                return;
            }

            input.text = "";
            requestBusy = true;
            if (sendButton != null)
                sendButton.interactable = false;
            StartCoroutine(Ask(text, key));
        }

        IEnumerator Ask(string userText, string key)
        {
            AddBubble("나", userText, true);
            contents.Add("{\"role\":\"user\",\"parts\":[{\"text\":" + JsonMini.Quote(userText) + "}]}");
            SetStatus("생각 중");

            bool needsApply = false;
            bool finished = false;
            bool savedAny = false;
            for (int round = 0; round < 8; round++)
            {
                var body = GeminiClient.BuildRequest(SystemPrompt, contents, thinking);
                long code = 0;
                string payload = null;
                yield return GeminiClient.Post(key, model, body, (statusCode, text) =>
                {
                    code = statusCode;
                    payload = text;
                });

                if (code == 400 && thinking && payload != null && payload.IndexOf("thinking", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    thinking = false;
                    round--;
                    continue;
                }
                if (code < 200 || code >= 300)
                {
                    AddBubble("도우미", "요청 실패 (" + code + ")\n" + Shorten(ExtractError(payload), 500), false);
                    break;
                }

                JsonNode root;
                try
                {
                    root = JsonMini.Parse(payload);
                }
                catch (Exception ex)
                {
                    AddBubble("도우미", "응답을 읽지 못했습니다. " + ex.Message, false);
                    break;
                }

                var parts = PartsOf(root);
                if (parts == null)
                {
                    AddBubble("도우미", Shorten(ExtractError(payload), 500), false);
                    break;
                }

                var modelJson = new StringBuilder();
                var responseJson = new StringBuilder();
                modelJson.Append("{\"role\":\"model\",\"parts\":[");
                responseJson.Append("{\"role\":\"user\",\"parts\":[");
                int calls = 0;
                int texts = 0;
                int kept = 0;
                for (int i = 0; i < parts.Count; i++)
                {
                    var part = parts[i];
                    if (part == null || string.IsNullOrEmpty(part.Raw))
                        continue;
                    if (kept > 0)
                        modelJson.Append(',');
                    modelJson.Append(part.Raw);
                    kept++;

                    var thought = part.Get("thought");
                    var thinkingPart = thought != null && thought.Kind == JsonKind.Bool && thought.Bool;
                    var call = part.Get("functionCall");
                    if (call != null)
                    {
                        var name = call.Str("name");
                        var result = Dispatch(name, call.Get("args"), ref needsApply, out var saved);
                        savedAny |= saved;
                        if (calls > 0)
                            responseJson.Append(',');
                        responseJson.Append("{\"functionResponse\":{\"name\":");
                        responseJson.Append(JsonMini.Quote(name));
                        responseJson.Append(",\"response\":{\"result\":");
                        responseJson.Append(JsonMini.Quote(result));
                        responseJson.Append("}}}");
                        AddBubble("도구", ToolLine(name, result), false);
                        calls++;
                        continue;
                    }
                    if (thinkingPart)
                        continue;
                    var said = part.Str("text");
                    if (said.Trim().Length == 0)
                        continue;
                    AddBubble("도우미", said.Trim(), false);
                    texts++;
                }
                modelJson.Append("]}");
                responseJson.Append("]}");
                if (texts + calls == 0)
                {
                    AddBubble("도우미", "응답이 비어 있습니다.", false);
                    break;
                }
                contents.Add(modelJson.ToString());
                if (calls == 0)
                {
                    finished = true;
                    break;
                }
                contents.Add(responseJson.ToString());
                SetStatus("도구 실행 후 다시 생각 중");
            }

            if (needsApply)
            {
                if (finished && ide != null)
                    AddBubble("도구", ToolLine("run", ide.AgentRun()), false);
                else
                    AddBubble("도구", "코드는 저장됐지만 요청이 끝나지 않아 적용하지 않았습니다. 확인 후 실행을 누르세요.", false);
            }
            if (finished && !savedAny)
                AddBubble("도구", "이번 응답에서 저장된 코드 변경은 없습니다.", false);

            SetStatus("입력하면 이어서 대화합니다.");
            requestBusy = false;
            if (sendButton != null)
                sendButton.interactable = true;
        }

        string Dispatch(string name, JsonNode args, ref bool needsApply, out bool saved)
        {
            saved = false;
            if (ide == null)
                return "IDE가 없습니다.";
            try
            {
                switch (name)
                {
                    case "list_scripts":
                        return ide.AgentList();
                    case "read_script":
                        return ide.AgentRead(args?.Str("name"));
                    case "write_script":
                        var content = args?.Get("content");
                        if (content == null || content.Kind != JsonKind.String)
                            return "저장 실패: 파일 내용이 없습니다.";
                        var result = ide.AgentWrite(args.Str("name"), args.Str("content"), out saved);
                        needsApply |= saved;
                        return result;
                    case "compile":
                        return ide.AgentCompile();
                    case "run":
                        needsApply = false;
                        return ide.AgentRun();
                    default:
                        return "알 수 없는 도구: " + name;
                }
            }
            catch (Exception ex)
            {
                return name + " 실패: " + ex.Message;
            }
        }

        static string ToolLine(string name, string result)
        {
            if (name == "read_script")
                return "read_script  " + (result == null ? 0 : result.Length) + "자";
            if (name == "write_script")
                return result ?? "";
            var text = (name ?? "") + "\n" + (result ?? "");
            return Shorten(text, 700);
        }

        static List<JsonNode> PartsOf(JsonNode root)
        {
            var candidates = root == null ? null : root.Get("candidates");
            if (candidates == null || candidates.Items == null || candidates.Items.Count == 0)
                return null;
            var content = candidates.Items[0].Get("content");
            var parts = content == null ? null : content.Get("parts");
            return parts == null ? null : parts.Items;
        }

        static string ExtractError(string payload)
        {
            if (string.IsNullOrEmpty(payload))
                return "응답이 없습니다.";
            try
            {
                var root = JsonMini.Parse(payload);
                var error = root.Get("error");
                if (error != null && error.Str("message").Length > 0)
                    return error.Str("message");
                var feedback = root.Get("promptFeedback");
                if (feedback != null)
                    return feedback.Raw ?? payload;
            }
            catch (Exception)
            {
            }
            return payload;
        }

        static string Shorten(string text, int max)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= max)
                return text ?? "";
            return text.Substring(0, max) + "...";
        }

        void SetStatus(string value)
        {
            if (status != null)
                status.text = value ?? "";
        }

        void AddBubble(string who, string message, bool mine)
        {
            if (transcriptContent == null)
                return;
            var row = new GameObject("Bubble", typeof(RectTransform));
            row.transform.SetParent(transcriptContent, false);
            var image = row.AddComponent<Image>();
            image.color = mine ? new Color32(14, 70, 120, 255) : who == "도구" ? new Color32(45, 45, 45, 255) : new Color32(37, 37, 38, 255);
            var body = who + "\n" + (message ?? "");
            var text = MakeText(row.transform, body, 14, new Color32(230, 230, 230, 255));
            text.supportRichText = false;
            text.alignment = TextAnchor.UpperLeft;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            var field = row.AddComponent<InputField>();
            field.textComponent = text;
            field.targetGraphic = image;
            field.readOnly = true;
            field.lineType = InputField.LineType.MultiLineNewline;
            field.caretColor = Color.white;
            field.customCaretColor = true;
            field.caretWidth = 1;
            field.selectionColor = new Color(0.22f, 0.44f, 0.76f, 0.45f);
            var navigation = field.navigation;
            navigation.mode = Navigation.Mode.None;
            field.navigation = navigation;
            var textRt = text.rectTransform;
            textRt.anchorMin = Vector2.zero;
            textRt.anchorMax = Vector2.one;
            textRt.pivot = new Vector2(0.5f, 0.5f);
            textRt.offsetMin = new Vector2(8f, 6f);
            textRt.offsetMax = new Vector2(-8f, -6f);
            field.text = body;
            text.color = new Color32(230, 230, 230, 255);
            float width = 380f;
            var settings = text.GetGenerationSettings(new Vector2(width, 0f));
            float height = text.cachedTextGeneratorForLayout.GetPreferredHeight(text.text, settings) / Mathf.Max(0.01f, text.pixelsPerUnit);
            if (height < 8f)
            {
                int lines = 1;
                var value = text.text ?? "";
                for (int i = 0; i < value.Length; i++)
                {
                    if (value[i] == '\n')
                        lines++;
                }
                int wraps = Mathf.Max(1, Mathf.CeilToInt(value.Length / 26f));
                height = Mathf.Max(lines, wraps) * (text.fontSize + 6f);
            }
            var le = row.AddComponent<LayoutElement>();
            le.preferredHeight = Mathf.Max(36f, height + 16f);
            le.minHeight = le.preferredHeight;
            if (transcript != null)
            {
                Canvas.ForceUpdateCanvases();
                transcript.verticalNormalizedPosition = 0f;
            }
        }

        Text MakeText(Transform parent, string value, int size, Color color)
        {
            var go = new GameObject("Text", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.color = color;
            text.text = value ?? "";
            text.alignment = TextAnchor.MiddleLeft;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.raycastTarget = false;
            return text;
        }

        GameObject MakeButton(Transform parent, string label, Color color)
        {
            var go = new GameObject(label, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var image = go.AddComponent<Image>();
            image.color = color;
            var button = go.AddComponent<Button>();
            button.targetGraphic = image;
            var le = go.AddComponent<LayoutElement>();
            le.minWidth = 64f;
            le.preferredWidth = 72f;
            le.minHeight = 28f;
            le.preferredHeight = 28f;
            var text = MakeText(go.transform, label, 13, new Color32(243, 243, 243, 255));
            text.alignment = TextAnchor.MiddleCenter;
            var rt = text.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return go;
        }

        InputField MakeInput(Transform parent)
        {
            var go = new GameObject("Input", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var image = go.AddComponent<Image>();
            image.color = new Color32(30, 30, 30, 255);
            var field = go.AddComponent<InputField>();
            var text = MakeText(go.transform, "", 14, new Color32(220, 220, 220, 255));
            text.supportRichText = false;
            text.alignment = TextAnchor.UpperLeft;
            text.raycastTarget = false;
            var rt = text.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(8f, 6f);
            rt.offsetMax = new Vector2(-8f, -6f);
            var placeholder = MakeText(go.transform, "3인칭 플레이어 이동 구현해줘", 14, new Color32(130, 130, 130, 255));
            placeholder.alignment = TextAnchor.UpperLeft;
            var prt = placeholder.rectTransform;
            prt.anchorMin = Vector2.zero;
            prt.anchorMax = Vector2.one;
            prt.offsetMin = new Vector2(8f, 6f);
            prt.offsetMax = new Vector2(-8f, -6f);
            field.textComponent = text;
            field.placeholder = placeholder;
            field.lineType = InputField.LineType.MultiLineSubmit;
            field.targetGraphic = image;
            go.AddComponent<LayoutElement>();
            return field;
        }

        ScrollRect MakeScroll(Transform parent)
        {
            var go = new GameObject("Scroll", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var image = go.AddComponent<Image>();
            image.color = new Color32(18, 18, 18, 255);
            var scroll = go.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 28f;
            var viewport = new GameObject("Viewport", typeof(RectTransform));
            viewport.transform.SetParent(go.transform, false);
            var viewportRt = viewport.GetComponent<RectTransform>();
            viewportRt.anchorMin = Vector2.zero;
            viewportRt.anchorMax = Vector2.one;
            viewportRt.offsetMin = Vector2.zero;
            viewportRt.offsetMax = Vector2.zero;
            viewport.AddComponent<RectMask2D>();
            var content = new GameObject("Content", typeof(RectTransform));
            content.transform.SetParent(viewport.transform, false);
            var contentRt = content.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.anchoredPosition = Vector2.zero;
            contentRt.sizeDelta = new Vector2(0f, 0f);
            scroll.viewport = viewportRt;
            scroll.content = contentRt;
            return scroll;
        }
    }
}
