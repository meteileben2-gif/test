using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace GrannyMP
{
    /// <summary>Small code-UI helpers shared by lobby/chat/touch. No prefabs needed.</summary>
    public static class MpUIUtil
    {
        private static Font cachedFont;
        private static bool fontTried;

        public static Font GetFont()
        {
            if (cachedFont != null || fontTried) return cachedFont;
            fontTried = true;
            string[] names = new string[] { "Arial.ttf", "LegacyRuntime.ttf", "LiberationSans.ttf" };
            foreach (string n in names)
            {
                try
                {
                    Font f = Resources.GetBuiltinResource<Font>(n);
                    if (f != null) { cachedFont = f; return f; }
                }
                catch (Exception) { }
            }
            return null;
        }

        private static EventSystem ownEventSystem;

        public static void DedupeEventSystems()
        {
            if (ownEventSystem == null) return;
            EventSystem[] all = FindObjectsOfType<EventSystem>();
            foreach (EventSystem es in all)
            {
                if (es != null && es != ownEventSystem)
                {
                    // The scene brought its own EventSystem - ours is redundant.
                    UnityEngine.Object.Destroy(ownEventSystem.gameObject);
                    ownEventSystem = null;
                    return;
                }
            }
        }

        public static void EnsureEventSystem()
        {
            EventSystem es = FindObjectOfType<EventSystem>();
            if (es == null)
            {
                GameObject go = new GameObject("MP_EventSystem");
                es = go.AddComponent<EventSystem>();
                go.AddComponent<StandaloneInputModule>();
                ownEventSystem = es;
                DontDestroyOnLoad(go);
            }
            if (es.GetComponent<TouchInputModule>() == null && es.GetComponent<StandaloneInputModule>() != null)
            {
                // Android taps need the touch module alongside the stand-alone one.
                try { es.gameObject.AddComponent<TouchInputModule>(); } catch (Exception) { }
            }
        }

        public static RectTransform MakeRect(Transform parent, string name, Vector2 size, Vector2 anchorMinMax, Vector2 anchoredPos, Color bgColor)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.sizeDelta = size;
            rt.anchorMin = anchorMinMax;
            rt.anchorMax = anchorMinMax;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = anchoredPos;
            return rt;
        }

        public static Text MakeText(Transform parent, string name, Vector2 size, Vector2 anchor, Vector2 anchoredPos, int fontSize, Color color, TextAnchor alignment)
        {
            RectTransform rt = MakeRect(parent, name, size, anchor, anchoredPos, color);
            Text t = rt.gameObject.AddComponent<Text>();
            t.font = GetFont();
            t.fontSize = fontSize;
            t.color = color;
            t.alignment = alignment;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            t.raycastTarget = false;
            return t;
        }

        public static Button MakeButton(Transform parent, Sprite sprite, string label, Vector2 anchor, Vector2 anchoredPos, Vector2 size, Color tint, Action onClick)
        {
            RectTransform rt = MakeRect(parent, "Btn_" + label, size, anchor, anchoredPos, tint);
            Image img = rt.gameObject.AddComponent<Image>();
            if (sprite != null) img.sprite = sprite;
            img.color = new Color(0.08f, 0.08f, 0.10f, 0.62f);
            img.raycastTarget = true;
            Button btn = rt.gameObject.AddComponent<Button>();
            if (onClick != null) btn.onClick.AddListener(delegate { onClick(); });

            Text t = MakeText(rt, "Label", size, new Vector2(0.5f, 0.5f), Vector2.zero, Mathf.RoundToInt(Mathf.Min(size.x, size.y) * 0.22f), Color.white, TextAnchor.MiddleCenter);
            t.text = label;
            return btn;
        }

        public static InputField MakeInput(Transform parent, string name, Vector2 size, Vector2 anchor, Vector2 anchoredPos, string placeholder, string initial)
        {
            RectTransform rt = MakeRect(parent, name, size, anchor, anchoredPos, new Color(0.05f, 0.05f, 0.06f, 0.9f));
            Image img = rt.gameObject.AddComponent<Image>();
            img.color = new Color(0.05f, 0.05f, 0.06f, 0.9f);
            InputField field = rt.gameObject.AddComponent<InputField>();

            Text ph = MakeText(rt, "Placeholder", size, new Vector2(0.5f, 0.5f), Vector2.zero, 22, new Color(0.6f, 0.6f, 0.6f), TextAnchor.MiddleLeft);
            ph.text = placeholder;
            ph.fontStyle = FontStyle.Italic;

            Text tx = MakeText(rt, "Text", size, new Vector2(0.5f, 0.5f), Vector2.zero, 22, Color.white, TextAnchor.MiddleLeft);
            tx.horizontalOverflow = HorizontalWrapMode.Wrap;

            field.placeholder = ph;
            field.textComponent = tx;
            field.text = initial ?? "";
            field.lineType = InputField.LineType.SingleLine;
            return field;
        }

        public static Sprite MakeDiscSprite(int size, float hardness)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Vector2 centre = new Vector2(size * 0.5f, size * 0.5f);
            float radius = size * 0.48f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), centre);
                    float a = 0f;
                    if (d < radius)
                    {
                        float edge = Mathf.Clamp01((radius - d) / (radius * (1f - hardness) + 0.001f));
                        a = edge;
                    }
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }
    }

    /// <summary>
    /// Main-menu multiplayer lobby (host / join over ZeroTier), created in code.
    /// Visible only in the Menu scene. Host shows its IP candidates (ZeroTier
    /// interfaces first) so friends know what to type.
    /// </summary>
    public class MpLobbyUI : MonoBehaviour
    {
        private NetManager net;
        private GameObject root;
        private InputField nameField;
        private InputField ipField;
        private InputField portField;
        private Text statusText;
        private Text rosterText;
        private Text ipListText;
        private Text colorPreviewText;
        private Image colorPreviewImage;
        private Button hostButton;
        private Button joinButton;
        private Button startButton;
        private Button leaveButton;
        private Sprite discSprite;

        public static MpLobbyUI Create(NetManager manager)
        {
            GameObject go = new GameObject("MP_LobbyUI");
            DontDestroyOnLoad(go);
            MpLobbyUI ui = go.AddComponent<MpLobbyUI>();
            ui.net = manager;
            ui.Build(manager);
            return ui;
        }

        private void Build(NetManager manager)
        {
            MpUIUtil.EnsureEventSystem();
            discSprite = MpUIUtil.MakeDiscSprite(128, 0.98f);

            root = new GameObject("LobbyRoot");
            root.transform.SetParent(transform);
            Canvas canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            CanvasScaler scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;
            root.AddComponent<GraphicRaycaster>();

            // Dim background panel.
            RectTransform panel = MpUIUtil.MakeRect(root.transform, "Panel", new Vector2(760f, 700f),
                new Vector2(0.5f, 0.5f), new Vector2(300f, 0f), new Color(0.05f, 0.05f, 0.07f, 0.92f));
            Image panelImg = panel.gameObject.AddComponent<Image>();
            panelImg.color = new Color(0.05f, 0.05f, 0.07f, 0.92f);

            Text title = MpUIUtil.MakeText(panel, "Title", new Vector2(700f, 54f), new Vector2(0.5f, 1f), new Vector2(0f, -44f), 34, Color.white, TextAnchor.MiddleCenter);
            title.text = "GRANNY CO-OP  (ZeroTier Multiplayer)";

            Text nameLbl = MpUIUtil.MakeText(panel, "NameLbl", new Vector2(200f, 34f), new Vector2(0f, 1f), new Vector2(120f, -115f), 22, Color.white, TextAnchor.MiddleLeft);
            nameLbl.text = "Your name:";
            nameField = MpUIUtil.MakeInput(panel, "NameInput", new Vector2(400f, 44f), new Vector2(0f, 1f), new Vector2(420f, -115f), "Player name", manager.LocalName);
            nameField.onEndEdit.AddListener(delegate(string v) { ApplyName(v); });

            // Colour picker.
            Text colLbl = MpUIUtil.MakeText(panel, "ColLbl", new Vector2(200f, 34f), new Vector2(0f, 1f), new Vector2(120f, -175f), 22, Color.white, TextAnchor.MiddleLeft);
            colLbl.text = "Your colour:";
            GameObject swatch = new GameObject("ColorSwatch");
            swatch.transform.SetParent(panel);
            colorPreviewImage = swatch.AddComponent<Image>();
            RectTransform swRt = colorPreviewImage.rectTransform;
            swRt.sizeDelta = new Vector2(90f, 40f);
            swRt.anchorMin = new Vector2(0f, 1f); swRt.anchorMax = new Vector2(0f, 1f);
            swRt.pivot = new Vector2(0.5f, 0.5f);
            swRt.anchoredPosition = new Vector2(300f, -175f);
            MpUIUtil.MakeButton(panel, discSprite, "<", new Vector2(0f, 1f), new Vector2(210f, -175f), new Vector2(54f, 44f), Color.white, delegate { CycleColor(-1); });
            MpUIUtil.MakeButton(panel, discSprite, ">", new Vector2(0f, 1f), new Vector2(395f, -175f), new Vector2(54f, 44f), Color.white, delegate { CycleColor(1); });

            hostButton = MpUIUtil.MakeButton(panel, discSprite, "HOST GAME", new Vector2(0f, 1f), new Vector2(190f, -235f), new Vector2(300f, 56f), Color.white,
                delegate { OnHostClicked(); });

            Text ipLbl = MpUIUtil.MakeText(panel, "IpLbl", new Vector2(700f, 30f), new Vector2(0f, 1f), new Vector2(380f, -300f), 20, new Color(0.8f, 0.85f, 0.9f), TextAnchor.MiddleLeft);
            ipLbl.text = "Host IP (share your ZeroTier IP with friends):";
            ipListText = MpUIUtil.MakeText(panel, "IpList", new Vector2(700f, 66f), new Vector2(0f, 1f), new Vector2(380f, -345f), 22, new Color(0.55f, 0.95f, 0.65f), TextAnchor.UpperLeft);
            ipListText.text = BuildIpText();

            MpUIUtil.MakeButton(panel, discSprite, "REFRESH IPs", new Vector2(0f, 1f), new Vector2(610f, -235f), new Vector2(220f, 56f), Color.white,
                delegate { ipListText.text = BuildIpText(); });

            Text joinLbl = MpUIUtil.MakeText(panel, "JoinLbl", new Vector2(700f, 30f), new Vector2(0f, 1f), new Vector2(380f, -425f), 20, Color.white, TextAnchor.MiddleLeft);
            joinLbl.text = "Join a host (host's ZeroTier IP):";
            ipField = MpUIUtil.MakeInput(panel, "IpInput", new Vector2(340f, 44f), new Vector2(0f, 1f), new Vector2(300f, -462f), "192.168.192.x", PlayerPrefs.GetString("MPLastIP", ""));
            portField = MpUIUtil.MakeInput(panel, "PortInput", new Vector2(130f, 44f), new Vector2(0f, 1f), new Vector2(540f, -462f), "7777", "7777");
            portField.contentType = InputField.ContentType.IntegerNumber;
            joinButton = MpUIUtil.MakeButton(panel, discSprite, "JOIN", new Vector2(0f, 1f), new Vector2(680f, -462f), new Vector2(150f, 52f), Color.white,
                delegate { OnJoinClicked(); });

            startButton = MpUIUtil.MakeButton(panel, discSprite, "START GAME (host)", new Vector2(0f, 1f), new Vector2(250f, -535f), new Vector2(340f, 56f), Color.white,
                delegate { net.HostStartGame(); });
            leaveButton = MpUIUtil.MakeButton(panel, discSprite, "LEAVE", new Vector2(0f, 1f), new Vector2(470f, -535f), new Vector2(180f, 56f), Color.white,
                delegate { net.LeaveSession(true); });

            statusText = MpUIUtil.MakeText(panel, "Status", new Vector2(370f, 90f), new Vector2(0f, 1f), new Vector2(565f, -635f), 20, new Color(1f, 0.85f, 0.4f), TextAnchor.UpperLeft);
            statusText.text = "Single-player by default. Host or join to play co-op.";

            rosterText = MpUIUtil.MakeText(panel, "Roster", new Vector2(360f, 110f), new Vector2(0f, 1f), new Vector2(200f, -635f), 21, Color.white, TextAnchor.UpperLeft);

            RefreshColorSwatch();
            Refresh();
        }

        private string BuildIpText()
        {
            List<string> ips = NetManager.GetLocalIpCandidates();
            if (ips.Count == 0) return "(no network IPs found - join a ZeroTier network first)";
            string s = "";
            foreach (string ip in ips) s += ip + "   ";
            return s.Trim();
        }

        private void ApplyName(string v)
        {
            string clean = MpMsg.SanitizeName(v, "Player");
            if (net != null)
            {
                net.LocalName = clean;
                PlayerPrefs.SetString("MPName", clean);
                PlayerPrefs.Save();
            }
            if (nameField != null && nameField.text != clean) nameField.text = clean;
        }

        private void CycleColor(int dir)
        {
            if (net == null) return;
            int c = net.LocalColorIndex + dir;
            c = ((c % MpPlayerModel.PaletteSize) + MpPlayerModel.PaletteSize) % MpPlayerModel.PaletteSize;
            net.LocalColorIndex = c;
            PlayerPrefs.SetInt("MPColorIndex", c);
            PlayerPrefs.Save();
            RefreshColorSwatch();
        }

        private void RefreshColorSwatch()
        {
            if (colorPreviewImage != null && net != null)
                colorPreviewImage.color = MpPlayerModel.GetColor(net.LocalColorIndex);
        }

        private int ParsePort(string s, int fallback)
        {
            int v;
            if (int.TryParse(s, out v) && v > 0 && v < 65536) return v;
            return fallback;
        }

        private void OnHostClicked()
        {
            if (net == null) return;
            ApplyName(nameField != null ? nameField.text : net.LocalName);
            int port = ParsePort(portField != null ? portField.text : "7777", NetManager.DefaultPort);
            string err = net.StartHost(port);
            if (!string.IsNullOrEmpty(err)) RefreshStatus(err);
            ipListText.text = BuildIpText();
            Refresh();
        }

        private void OnJoinClicked()
        {
            if (net == null) return;
            ApplyName(nameField != null ? nameField.text : net.LocalName);
            string ip = ipField != null ? ipField.text.Trim() : "";
            int port = ParsePort(portField != null ? portField.text : "7777", NetManager.DefaultPort);
            if (!string.IsNullOrEmpty(ip)) { PlayerPrefs.SetString("MPLastIP", ip); PlayerPrefs.Save(); }
            RefreshStatus("Connecting to " + ip + ":" + port + " ...");
            net.ConnectToHost(ip, port);
        }

        public void RefreshStatus(string text)
        {
            if (statusText != null) statusText.text = text;
        }

        public void Refresh()
        {
            if (root == null || net == null) return;
            bool inMenu = net.CurrentScene == NetManager.MenuSceneName;
            root.SetActive(inMenu);
            if (!inMenu) return;

            if (startButton != null) startButton.gameObject.SetActive(net.IsHost);
            if (leaveButton != null) leaveButton.gameObject.SetActive(net.Connected);
            if (hostButton != null) hostButton.gameObject.SetActive(!net.Connected);
            if (joinButton != null) joinButton.gameObject.SetActive(!net.Connected);

            if (statusText != null)
            {
                if (net.IsHost) statusText.text = "Hosting on port " + net.BoundPort + ". Press START GAME when everyone joined.";
                else if (net.IsClient) statusText.text = "Connected to " + net.HostName + ". Waiting for the host to start...";
                else if (statusText.text == null) statusText.text = "";
            }

            if (rosterText != null)
            {
                if (net.Players.Count == 0) rosterText.text = "";
                else
                {
                    string s = "Players (" + net.Players.Count + "):\n";
                    List<MpPlayerInfo> list = new List<MpPlayerInfo>(net.Players.Values);
                    list.Sort(delegate(MpPlayerInfo a, MpPlayerInfo b) { return a.Id.CompareTo(b.Id); });
                    foreach (MpPlayerInfo info in list)
                    {
                        s += "- " + info.Name + (info.IsLocal ? " (you)" : "") + (info.Spectator ? " [SPEC]" : "") + "\n";
                    }
                    rosterText.text = s;
                }
            }
            RefreshColorSwatch();
        }

        private void Update()
        {
            if (root == null || net == null) return;
            bool inMenu = net.CurrentScene == NetManager.MenuSceneName;
            if (root.activeSelf != inMenu) Refresh();
        }
    }

    /// <summary>
    /// In-game chat: message log (bottom left), toggleable input box, big toast
    /// messages for catches/escapes, and a black fade overlay used for respawns.
    /// </summary>
    public class MpChatUI : MonoBehaviour
    {
        private NetManager net;
        private GameObject root;
        private Text logText;
        private InputField inputField;
        private GameObject inputRow;
        private Text toastText;
        private float toastUntil;
        private Image fadeImage;
        private readonly List<string> lines = new List<string>();
        private bool inputOpen;
        private bool chatCursorMode;
        private Sprite discSprite;

        public static MpChatUI Create(NetManager manager)
        {
            GameObject go = new GameObject("MP_ChatUI");
            DontDestroyOnLoad(go);
            MpChatUI ui = go.AddComponent<MpChatUI>();
            ui.net = manager;
            ui.Build();
            return ui;
        }

        private void Build()
        {
            MpUIUtil.EnsureEventSystem();
            discSprite = MpUIUtil.MakeDiscSprite(128, 0.98f);

            root = new GameObject("ChatRoot");
            root.transform.SetParent(transform);
            Canvas canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 60;
            CanvasScaler scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;
            root.AddComponent<GraphicRaycaster>();

            // Fade-to-black overlay (starts transparent).
            GameObject fadeGo = new GameObject("Fade");
            fadeGo.transform.SetParent(root.transform);
            fadeImage = fadeGo.AddComponent<Image>();
            fadeImage.color = new Color(0f, 0f, 0f, 0f);
            fadeImage.raycastTarget = false;
            RectTransform frt = fadeImage.rectTransform;
            frt.anchorMin = Vector2.zero; frt.anchorMax = Vector2.one;
            frt.offsetMin = Vector2.zero; frt.offsetMax = Vector2.zero;

            // Chat log bottom-left.
            logText = MpUIUtil.MakeText(root.transform, "ChatLog", new Vector2(560f, 190f),
                new Vector2(0f, 0f), new Vector2(290f, 215f), 20, Color.white, TextAnchor.LowerLeft);
            logText.rectTransform.pivot = new Vector2(0.5f, 0.5f);

            // Input row (hidden until toggled).
            inputRow = new GameObject("InputRow");
            inputRow.transform.SetParent(root.transform);
            inputRow.AddComponent<RectTransform>();
            RectTransform irt = inputRow.GetComponent<RectTransform>();
            irt.anchorMin = new Vector2(0f, 0f); irt.anchorMax = new Vector2(0f, 0f);
            irt.pivot = new Vector2(0.5f, 0.5f);
            irt.anchoredPosition = new Vector2(340f, 95f);
            irt.sizeDelta = new Vector2(640f, 52f);

            inputField = MpUIUtil.MakeInput(inputRow.transform, "ChatInput", new Vector2(440f, 48f),
                new Vector2(0f, 0.5f), new Vector2(240f, 0f), "Type a message...", "");
            MpUIUtil.MakeButton(inputRow.transform, discSprite, "SEND", new Vector2(0f, 0.5f), new Vector2(540f, 0f), new Vector2(130f, 48f), Color.white,
                delegate { SubmitChat(); });
            inputRow.SetActive(false);

            // Chat toggle button (bottom right, above touch buttons area is crowded; put top-left under safe area).
            MpUIUtil.MakeButton(root.transform, discSprite, "CHAT", new Vector2(0f, 1f), new Vector2(70f, -150f), new Vector2(110f, 56f), Color.white,
                delegate { ToggleChatInput(); });

            // Leave button (top-left corner).
            MpUIUtil.MakeButton(root.transform, discSprite, "LEAVE MP", new Vector2(0f, 1f), new Vector2(70f, -60f), new Vector2(130f, 48f), Color.white,
                delegate
                {
                    if (net != null)
                    {
                        net.LeaveSession(true);
                        UnityEngine.SceneManagement.SceneManager.LoadScene(NetManager.MenuSceneName);
                    }
                });

            // Toast (centre big text).
            toastText = MpUIUtil.MakeText(root.transform, "Toast", new Vector2(900f, 90f),
                new Vector2(0.5f, 0.5f), new Vector2(0f, 120f), 40, Color.white, TextAnchor.MiddleCenter);
            toastText.text = "";
            toastText.fontStyle = FontStyle.Bold;
            toastText.enabled = false;

            AttachVisibility();
        }

        public void AttachToScene(NetManager manager)
        {
            net = manager;
            AttachVisibility();
        }

        private void AttachVisibility()
        {
            if (root == null || net == null) return;
            bool inGame = net.IsInGameScene;
            root.SetActive(inGame || net.Connected);
        }

        public void AddChat(int fromId, string fromName, string body)
        {
            string prefix = "";
            if (net != null)
            {
                MpPlayerInfo info;
                if (net.Players.TryGetValue(fromId, out info))
                    prefix = "<color=" + ColorToHex(MpPlayerModel.GetColor(info.ColorIndex)) + ">";
            }
            AddLine(prefix + fromName + ":<color=white> " + body);
        }

        private static string ColorToHex(Color c)
        {
            int r = Mathf.RoundToInt(c.r * 255f);
            int g = Mathf.RoundToInt(c.g * 255f);
            int b = Mathf.RoundToInt(c.b * 255f);
            return string.Format("#{0:X2}{1:X2}{2:X2}", r, g, b);
        }

        public void AddSystem(string text)
        {
            AddLine("<color=#FFD24A>[MP] " + text + "</color>");
        }

        private void AddLine(string line)
        {
            lines.Add(line);
            while (lines.Count > 9) lines.RemoveAt(0);
            if (logText != null) logText.text = string.Join("\n", lines.ToArray());
        }

        public void ShowToast(string text)
        {
            if (toastText == null) return;
            toastText.text = text;
            toastText.enabled = true;
            toastUntil = Time.unscaledTime + 2.6f;
        }

        public IEnumerator FadeBlack(float targetAlphaIn, float duration)
        {
            // Used as: FadeBlack(1, 0.35) to fade in, then FadeBlack(0, 0.6) via
            // a second call that must override - simply animate toward target.
            float t = 0f;
            Color c0 = fadeImage != null ? fadeImage.color : Color.black;
            float a0 = c0.a;
            while (t < 1f && fadeImage != null)
            {
                t += Time.unscaledDeltaTime / Mathf.Max(0.01f, duration);
                float a = Mathf.Lerp(a0, targetAlphaIn, Mathf.Clamp01(t));
                fadeImage.color = new Color(0f, 0f, 0f, a);
                yield return null;
            }
            if (fadeImage != null) fadeImage.color = new Color(0f, 0f, 0f, targetAlphaIn);
        }

        public void ToggleChatInput()
        {
            SetChatInput(!inputOpen);
        }

        public void SetChatInput(bool open)
        {
            inputOpen = open;
            if (inputRow != null) inputRow.SetActive(open);
            if (open)
            {
                if (inputField != null) inputField.ActivateInputField();
                SetChatCursorMode(true);
            }
            else
            {
                if (inputField != null) inputField.DeactivateInputField();
                SetChatCursorMode(false);
            }
        }

        private void SetChatCursorMode(bool chatOpen)
        {
            chatCursorMode = chatOpen;
            if (!chatOpen)
            {
                // Hand the cursor back to the FPS MouseLook next frame.
                return;
            }
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            // Stop MouseLook from immediately re-locking while typing.
            try
            {
                MonoBehaviour[] all = FindObjectsOfType<MonoBehaviour>();
                foreach (MonoBehaviour mb in all)
                {
                    if (mb == null) continue;
                    System.Reflection.FieldInfo f = mb.GetType().GetField("m_MouseLook",
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                    if (f == null) continue;
                    object ml = f.GetValue(mb);
                    if (ml == null) continue;
                    System.Reflection.FieldInfo lf = ml.GetType().GetField("lockCursor",
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                    if (lf != null) lf.SetValue(ml, false);
                }
            }
            catch (Exception) { }
        }

        private void RestoreMouseLookLock()
        {
            try
            {
                MonoBehaviour[] all = FindObjectsOfType<MonoBehaviour>();
                foreach (MonoBehaviour mb in all)
                {
                    if (mb == null) continue;
                    System.Reflection.FieldInfo f = mb.GetType().GetField("m_MouseLook",
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                    if (f == null) continue;
                    object ml = f.GetValue(mb);
                    if (ml == null) continue;
                    System.Reflection.FieldInfo lf = ml.GetType().GetField("lockCursor",
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                    if (lf != null) lf.SetValue(ml, true);
                }
            }
            catch (Exception) { }
        }

        private void SubmitChat()
        {
            if (inputField == null) return;
            string text = inputField.text;
            inputField.text = "";
            if (net != null && !string.IsNullOrEmpty(text.Trim())) net.SendChat(text);
            SetChatInput(false);
            RestoreMouseLookLock();
        }

        private void Update()
        {
            // Visibility follows scene/connection state.
            if (net != null && root != null)
            {
                bool should = net.IsInGameScene || net.Connected;
                if (root.activeSelf != should) root.SetActive(should);
            }

            if (toastText != null && toastText.enabled && Time.unscaledTime > toastUntil)
                toastText.enabled = false;

            if (inputOpen)
            {
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) SubmitChat();
                else if (Input.GetKeyDown(KeyCode.Escape)) { SetChatInput(false); RestoreMouseLookLock(); }
                // Keep cursor free while typing.
                if (chatCursorMode && Cursor.lockState != CursorLockMode.None)
                {
                    Cursor.visible = true;
                    Cursor.lockState = CursorLockMode.None;
                }
            }
            else if (net != null && net.IsInGameScene && Input.GetKeyDown(KeyCode.Return))
            {
                ToggleChatInput();
            }
        }
    }
}
