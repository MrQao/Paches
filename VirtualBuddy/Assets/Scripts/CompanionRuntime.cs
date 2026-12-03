using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR;

// One runtime host makes the existing build scenes usable without manual scene wiring.
public class CompanionRuntime : MonoBehaviour
{
    public static CompanionRuntime Instance { get; private set; }
    public static LocalSpeechRecognizer Speech => Instance ? Instance.speech : null;
    public static bool BlocksGameplay => Instance && (Instance.chatOpen || Instance.menuOpen || (Instance.desktopPanels && Instance.desktopPanels.BlocksInput));
    public static bool IsDesktopMode => Instance && Instance.desktop;
    public static Camera PlayerCamera => Instance ? (Instance.desktopCamera ? Instance.desktopCamera : Camera.main) : Camera.main;
    public CompanionDesktopPanels DesktopPanels => desktopPanels;
    public CompanionServiceConnection Service => connection;
    public bool DebugConversationVisible => chatOpen;
    public bool ConversationActive => navigation && navigation.InConversation && !navigation.ConversationDismissed;
    public string LastHeardText { get; private set; } = "";
    public bool IsIntroScene => SceneManager.GetActiveScene().name == "GameStart" || SceneManager.GetActiveScene().name == "MenuRoom";
    public bool HasDesktopPlayer => desktop && body;
    public Vector3 DesktopPosition => body ? body.transform.position : Vector3.zero;
    public int MovementInputFrames { get; private set; }
    public int MouseInputFrames { get; private set; }
    public bool CanEnterMainRoom => desktop && !gameplay && !enteringRoom &&
        (SceneManager.GetActiveScene().name == "GameStart" || SceneManager.GetActiveScene().name == "MenuRoom");
    private LocalSpeechRecognizer speech;
    private CompanionWakeListener wakeListener;
    private GPTClient client;
    private CharacterController body;
    private Camera desktopCamera;
    private GameObject desktopRoot;
    private Rigidbody heldObject;
    private bool heldGravity;
    private bool heldKinematic;
    private int heldFrame;
    [SerializeField] private float itemThrowSpeed = 7f;
    [SerializeField, Min(0f)] private float jumpHeight = 1.2f;
    private bool chatOpen, menuOpen, gameplay, focused = true;
    private bool desktop;
    private bool enteringRoom;
    private bool typingText;
    private bool modeChosen, forceDesktopOnStart;
    private Coroutine xrStartup;
    private CompanionDesktopPanels desktopPanels;
    private CompanionServiceConnection connection;
    private float pitch, falling;
    private Vector3 movement;
    private string draft = "", serviceUrl = "", serviceToken = "";
    private Vector2 chatScroll;
    private Font uiFont;
    private string transcript = "";
    private string settingsStatus = "";
    private string nickname = "", notes = "", lastEmotion = "";
    private float warmth, energy, curiosity;
    private double emotionUpdateAt;
    private double attentionUntil;
    private double subtitleUntil;
    private bool userSubtitle;
    private CompanionPresentation presentation;
    private Vector2 menuScroll;
    private NavPointSystem navigation;
    private CharacterExpressionManager expressions;
    private const float EyeHeight = 1.65f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Install()
    {
        if (Instance) return;
        var root = new GameObject("Companion Runtime");
        DontDestroyOnLoad(root);
        root.AddComponent<CompanionRuntime>();
    }
    private void Awake()
    {
        Instance = this;
        bool forceDesktop = false;
#if UNITY_EDITOR
        forceDesktop = UnityEditor.SessionState.GetBool("Paches.ForceDesktopNextPlay", false);
        UnityEditor.SessionState.SetBool("Paches.ForceDesktopNextPlay", false);
#endif
        desktop = forceDesktop;
        modeChosen = forceDesktop; forceDesktopOnStart = forceDesktop;
        connection = gameObject.AddComponent<CompanionServiceConnection>();
        speech = gameObject.AddComponent<LocalSpeechRecognizer>();
        wakeListener = gameObject.AddComponent<CompanionWakeListener>();
        speech.OnTranscription.AddListener(OnTranscription);
        speech.RecordingStarted += InterruptConversation;
        LoadPersonalityFields();
        uiFont = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC", "Arial" }, 16);
        serviceUrl = CompanionSettings.Current.serviceUrl;
        serviceToken = CompanionSettings.Current.serviceToken;
        SceneManager.sceneLoaded += SceneLoaded;

    }
    private System.Collections.IEnumerator StartPCVR()
    {
        var manager = UnityEngine.XR.Management.XRGeneralSettings.Instance.Manager;
        if (!manager.activeLoader) yield return manager.InitializeLoader();
        if (manager.activeLoader) manager.StartSubsystems();
        else Debug.LogWarning("未检测到 PC VR 运行环境。请连接头显，或在初始房间按 F5 使用键鼠模式。");
    }
    private void SceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (wakeListener) wakeListener.SetAvailable(false);
        speech.Cancel(); ReleaseHeld(false);
        if (!modeChosen) { desktop = !IsIntroScene && (Application.isEditor || !Application.isMobilePlatform) && CompanionSettings.Current.desktopMode; modeChosen = true; }
        if (desktopPanels) Destroy(desktopPanels);
        desktopPanels = null;
        if (desktopRoot) Destroy(desktopRoot);
        body = null; desktopCamera = null; gameplay = false;
        enteringRoom = false;
        chatOpen = false; menuOpen = false; draft = ""; transcript = MemoryTranscript();
        // Stop the old cloud recognizer on both desktop and Quest.
        foreach (var voice in FindObjectsOfType<Oculus.Voice.AppVoiceExperience>(true))
        { voice.Deactivate(); voice.enabled = false; }
        client = FindObjectOfType<GPTClient>();
        var nav = FindObjectOfType<NavPointSystem>();
        navigation = nav; expressions = FindObjectOfType<CharacterExpressionManager>(); lastEmotion = "";
        if (nav) nav.ConversationEnded += ConversationEnded;
        gameplay = nav || client || scene.name == "CommonScene";
        if (!client && gameplay) client = new GameObject("DeepSeek Companion").AddComponent<GPTClient>();
        if (client)
        {
            client.ReplyReceived += Reply;
            client.navSystem = nav;
            if (!FindObjectOfType<TTSManager>()) client.gameObject.AddComponent<TTSManager>();
        }
        if (nav && client)
        {
            client.tts = FindObjectOfType<TTSManager>();
            presentation = client.gameObject.AddComponent<CompanionPresentation>();
            presentation.Configure(nav, client.tts); client.presentation = presentation;
        }
        if (gameplay) foreach (var legacy in FindObjectsOfType<MessageBoxController>(true))
        {
            legacy.enabled = false;
            if (legacy.messageBox) legacy.messageBox.gameObject.SetActive(false);
            var canvas = legacy.GetComponentInParent<Canvas>(); if (canvas) canvas.enabled = false;
        }
        if (desktop)
        {
            foreach (var movement in FindObjectsOfType<FirstPersonMovement>()) movement.enabled = false;
            foreach (var look in FindObjectsOfType<FirstPersonLook>()) look.enabled = false;
            foreach (var legacy in FindObjectsOfType<NavClick>()) legacy.enabled = false;
            foreach (var legacy in FindObjectsOfType<ThirdPersonController>()) legacy.enabled = false;
            if (gameplay) CreateDesktopPlayer();
            ConfigureDesktopUI();
            if (gameplay)
            {
                desktopPanels = gameObject.AddComponent<CompanionDesktopPanels>();
                desktopPanels.Configure(desktopCamera, uiFont, UpdateCursor);
            }
        }
        else if (!Application.isMobilePlatform && xrStartup == null) xrStartup = StartCoroutine(StartPCVR());
        UpdateCursor();
        if (forceDesktopOnStart && IsIntroScene) { forceDesktopOnStart = false; EnterMainRoom(); }
    }
    private void CreateDesktopPlayer()
    {
        XRSettings.enabled = false;
        Camera source = Camera.main;
        Vector3 eye = source ? source.transform.position : new Vector3(0, EyeHeight, 0);
        float yaw = source ? source.transform.eulerAngles.y : 0;
        foreach (var camera in FindObjectsOfType<Camera>())
        {
            if (camera.targetTexture) continue;
            camera.enabled = false;
            var listener = camera.GetComponent<AudioListener>();
            if (listener) listener.enabled = false;
        }
        // Old first-person scripts must not compete with the new input/cursor controller.
        foreach (var movement in FindObjectsOfType<FirstPersonMovement>()) movement.enabled = false;
        foreach (var look in FindObjectsOfType<FirstPersonLook>()) look.enabled = false;
        desktopRoot = new GameObject("Desktop Player");
        desktopRoot.tag = "Player";
        Vector3 spawn = eye - Vector3.up * EyeHeight;
        // XR cameras may be at tracking origin (zero eye height) before a headset is active.
        // Use the baked walkable floor instead of treating that pose as an eye position.
        if (UnityEngine.AI.NavMesh.SamplePosition(eye, out var floor, 5f, UnityEngine.AI.NavMesh.AllAreas))
            spawn = floor.position + Vector3.up * 0.05f;
        else
        {
            var hits = Physics.RaycastAll(eye + Vector3.up * 2, Vector3.down, 10f, ~0, QueryTriggerInteraction.Ignore);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var hit in hits)
                if (hit.normal.y > 0.5f && hit.point.y <= eye.y + 0.5f && !hit.collider.GetComponentInParent<CharacterController>()
                    && (!hit.rigidbody || hit.rigidbody.isKinematic))
                { spawn = hit.point + Vector3.up * 0.05f; break; }
        }
        desktopRoot.transform.position = spawn;
        desktopRoot.transform.rotation = Quaternion.Euler(0, yaw, 0);
        body = desktopRoot.AddComponent<CharacterController>();
        body.height = 1.8f; body.radius = 0.25f; body.center = Vector3.up * 0.9f;
        body.skinWidth = 0.025f; body.minMoveDistance = 0f;
        var head = new GameObject("Desktop Camera");
        head.tag = "MainCamera";
        head.transform.SetParent(desktopRoot.transform, false);
        head.transform.localPosition = Vector3.up * EyeHeight;
        desktopCamera = head.AddComponent<Camera>();
        desktopCamera.nearClipPlane = 0.05f;
        head.AddComponent<AudioListener>();
        pitch = 0; falling = 0; movement = Vector3.zero;
    }
    private void ConfigureDesktopUI()
    {
        var events = EventSystem.current;
        if (!events) events = new GameObject("Desktop EventSystem").AddComponent<EventSystem>();
        foreach (var module in events.GetComponents<BaseInputModule>()) module.enabled = false;
        var standalone = events.GetComponent<StandaloneInputModule>();
        if (!standalone) standalone = events.gameObject.AddComponent<StandaloneInputModule>();
        standalone.enabled = true;
        Camera uiCamera = desktopCamera ? desktopCamera : Camera.main;
        foreach (var canvas in FindObjectsOfType<Canvas>())
            if (canvas.renderMode != RenderMode.ScreenSpaceOverlay) canvas.worldCamera = uiCamera;
    }
    public void HandleWindowKey(KeyCode key)
    {
        if (key == KeyCode.Escape)
        {
            if (desktopPanels && desktopPanels.TutorialVisible) { desktopPanels.HideTutorial(); UpdateCursor(); return; }
            if (desktopPanels && desktopPanels.MenuVisible) { desktopPanels.HideMenu(); UpdateCursor(); return; }
            if (chatOpen) chatOpen = false; else menuOpen = !menuOpen;
            speech.StopRecording(); UpdateCursor();
        }
        else if (key == KeyCode.Tab && gameplay)
        {
            if (desktopPanels) { desktopPanels.HideTutorial(); desktopPanels.HideMenu(); }
            chatOpen = !chatOpen; menuOpen = false; UpdateCursor();
        }
        else if (key == KeyCode.B && gameplay && desktopPanels)
        { chatOpen = false; menuOpen = false; desktopPanels.ToggleMenu(); UpdateCursor(); }
    }
    public void SelectDesktopAndEnterRoom()
    {
        if (!IsIntroScene || enteringRoom || (!Application.isEditor && Application.isMobilePlatform)) return;
        desktop = true; modeChosen = true;
        if (xrStartup != null) { StopCoroutine(xrStartup); xrStartup = null; }
        var settings = UnityEngine.XR.Management.XRGeneralSettings.Instance;
        if (settings && settings.Manager && settings.Manager.activeLoader)
        { settings.Manager.StopSubsystems(); settings.Manager.DeinitializeLoader(); }
        EnterMainRoom();
    }
    public void EnterMainRoom()
    {
        if (!CanEnterMainRoom) return;
        if (!Application.CanStreamedLevelBeLoaded("CommonScene"))
        { settingsStatus = "CommonScene is missing from Build Settings."; menuOpen = true; return; }
        enteringRoom = true;
        StartCoroutine(LoadMainRoom());
    }
    private System.Collections.IEnumerator LoadMainRoom()
    {
        yield return null;
        SceneManager.LoadScene("CommonScene");
    }
    private void OnTranscription(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        LastHeardText = text; userSubtitle = true;
        transcript += "You: " + text + "\n\n";
        subtitleUntil = Time.realtimeSinceStartupAsDouble + 8;
        if (client) client.TrySend(text);
    }
    private void Reply(string text)
    {
        userSubtitle = false;
        attentionUntil = Time.realtimeSinceStartupAsDouble + 2;
        subtitleUntil = Time.realtimeSinceStartupAsDouble + Mathf.Clamp(text.Length * 0.2f, 5, 15);
        transcript += "Paches: " + text + "\n\n";
        if (transcript.Length > 12000) transcript = transcript.Substring(transcript.Length - 10000);
        chatScroll.y = float.MaxValue;
    }
    public SpeechTicket AcknowledgeWake()
    {
        if (navigation) navigation.ResumeConversation();
        return client ? client.Announce("我在，你说吧。") : null;
    }
    private void ConversationEnded()
    {
        if (wakeListener) wakeListener.EndConversationSession();
        if (client) client.Announce("好，那我先去转转，有事再叫我。");
    }
    public void EndConversationFromIntent()
    {
        if (wakeListener) wakeListener.EndConversationSession();
        if (navigation) navigation.DismissConversation(false);
    }
    private void Send()
    {
        if (!client || string.IsNullOrWhiteSpace(draft) || !client.TrySend(draft)) return;
        transcript += "You: " + draft + "\n\n";
        draft = "";
        chatScroll.y = float.MaxValue;
    }
    private void Update()
    {
        if (wakeListener) wakeListener.SetAvailable(gameplay && focused && !BlocksGameplay);
        if (Time.realtimeSinceStartupAsDouble >= emotionUpdateAt)
        { CompanionMemory.Current.RecoverEmotion(DateTime.UtcNow); emotionUpdateAt = Time.realtimeSinceStartupAsDouble + 15; }
        string emotion = CompanionMemory.Current.Data.emotion;
        if (navigation && navigation.Facing)
        {
            Transform player = desktopCamera ? desktopCamera.transform : (Camera.main ? Camera.main.transform : null);
            bool conversing = (!speech.IsWakeListening &&
                ((speech.IsRecording && (!speech.IsAutomatic || speech.HasDetectedVoice)) || speech.IsBusy)) ||
                (wakeListener && wakeListener.Armed) || (client && client.IsVoiceTurnActive);
            navigation.SetConversationActive(conversing);
            navigation.SetConversationPlayer(player);
            navigation.Facing.SetConversationTarget(player, navigation.InConversation || chatOpen);
        }

        if (IsIntroScene && (Application.isEditor || !Application.isMobilePlatform) && Input.GetKeyDown(KeyCode.F5))
        { SelectDesktopAndEnterRoom(); return; }
        if (!desktop)
        {
            // Existing scenes have broken/null UnityEvent targets for these buttons.
            // Read the Quest A button here so local speech works without manual rebinding.
            if (gameplay && OVRInput.GetDown(OVRInput.Button.One)) speech.StartRecording();
            if (OVRInput.GetUp(OVRInput.Button.One)) speech.StopRecording();
            return;
        }
        if (!focused) { movement = Vector3.zero; return; }
        if (Input.GetKeyDown(KeyCode.Escape)) HandleWindowKey(KeyCode.Escape);
        if (Input.GetKeyDown(KeyCode.Tab)) HandleWindowKey(KeyCode.Tab);
        if (Input.GetKeyDown(KeyCode.B) && !typingText) HandleWindowKey(KeyCode.B);
        if (CanEnterMainRoom && !BlocksGameplay && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)))
        { EnterMainRoom(); return; }
        // Release is checked even after a window opened so the microphone cannot get stuck.
        if (Input.GetKeyUp(KeyCode.V)) speech.StopRecording();
        if (!gameplay || BlocksGameplay || !body) { movement = Vector3.zero; return; }
        if (Input.GetKeyDown(KeyCode.V)) speech.StartRecording();
        float sensitivity = 2f;
        if (Mathf.Abs(Input.GetAxisRaw("Mouse X")) + Mathf.Abs(Input.GetAxisRaw("Mouse Y")) > 0.01f) MouseInputFrames++;
        desktopRoot.transform.Rotate(0, Input.GetAxisRaw("Mouse X") * sensitivity, 0);
        pitch = Mathf.Clamp(pitch - Input.GetAxisRaw("Mouse Y") * sensitivity, -85, 85);
        desktopCamera.transform.localRotation = Quaternion.Euler(pitch, 0, 0);
        Vector3 input = Vector3.ClampMagnitude(new Vector3(Input.GetAxisRaw("Horizontal"), 0, Input.GetAxisRaw("Vertical")), 1);
        if (input.sqrMagnitude > 0.01f) MovementInputFrames++;
        float speed = Input.GetKey(KeyCode.LeftShift) ? 5f : 2.5f;
        movement = desktopRoot.transform.TransformDirection(input) * speed;
        if (!typingText && Input.GetKeyDown(KeyCode.Space) && body.isGrounded && falling <= 0f)
            falling = Mathf.Sqrt(2f * Mathf.Max(0f, -Physics.gravity.y) * jumpHeight);
        if (Input.GetKeyDown(KeyCode.E))
        {
            if (heldObject) ReleaseHeld(false);
            else if (Physics.Raycast(desktopCamera.transform.position, desktopCamera.transform.forward, out var hit, 2.5f))
            {
                var candidate = hit.rigidbody;
                if (candidate && !candidate.isKinematic && (candidate.CompareTag("Food") || candidate.CompareTag("Toy")))
                { HoldItem(candidate); }
            }
        }
        if (Input.GetMouseButtonDown(0) && heldObject && Time.frameCount > heldFrame) ReleaseHeld(true);
    }
    public void HoldSpawnedItem(GameObject item)
    {
        if (!desktop || !desktopCamera || !item) return;
        var candidate = item.GetComponent<Rigidbody>();
        if (!candidate) candidate = item.GetComponentInChildren<Rigidbody>();
        if (!candidate) candidate = item.AddComponent<Rigidbody>();
        HoldItem(candidate);
        if (desktopPanels) desktopPanels.HideMenu();
        UpdateCursor();
    }
    private void HoldItem(Rigidbody candidate)
    {
        ReleaseHeld(false);
        heldObject = candidate;
        heldGravity = candidate.useGravity;
        heldKinematic = candidate.isKinematic;
        heldFrame = Time.frameCount;
        if (!candidate.isKinematic)
        {
            candidate.velocity = Vector3.zero;
            candidate.angularVelocity = Vector3.zero;
        }
        candidate.useGravity = false;
        candidate.isKinematic = true;
        candidate.position = desktopCamera.transform.position + desktopCamera.transform.forward * 1.2f;
    }
    private void LateUpdate()
    {
        if (heldObject && desktopCamera)
            heldObject.transform.position = desktopCamera.transform.position + desktopCamera.transform.forward * 1.2f;
    }
    private void FixedUpdate()
    {
        if (desktop && body)
        {
            if (body.isGrounded && falling < 0) falling = -2;
            falling += Physics.gravity.y * Time.fixedDeltaTime;
            CollisionFlags collisions = body.Move((movement + Vector3.up * falling) * Time.fixedDeltaTime);
            if ((collisions & CollisionFlags.Below) != 0 && falling < 0f) falling = -2f;
            if ((collisions & CollisionFlags.Above) != 0 && falling > 0f) falling = 0f;
        }
    }
    private void ReleaseHeld(bool throwing)
    {
        if (!heldObject) return;
        heldObject.useGravity = heldGravity;
        heldObject.isKinematic = throwing ? false : heldKinematic;
        if (throwing && desktopCamera) heldObject.velocity = desktopCamera.transform.forward * itemThrowSpeed;
        heldObject = null;
    }
    private void UpdateCursor()
    {
        if (!desktop) return;
        if (BlocksGameplay || !focused) movement = Vector3.zero;
        bool locked = gameplay && !BlocksGameplay && focused;
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }
    private void OnApplicationFocus(bool value)
    { focused = value; if (!value) { if (wakeListener) wakeListener.SetAvailable(false); speech.StopRecording(); ReleaseHeld(false); movement = Vector3.zero; } UpdateCursor(); }
    private void OnGUI()
    {
        if (!desktop && (!IsIntroScene || (!Application.isEditor && Application.isMobilePlatform))) return;
        var previousMatrix = GUI.matrix;
        var previousFont = GUI.skin.font;
        try { DrawDesktopGUI(); }
        finally
        {
            typingText = (chatOpen || menuOpen) && !string.IsNullOrEmpty(GUI.GetNameOfFocusedControl());
            GUI.matrix = previousMatrix; GUI.skin.font = previousFont;
        }
    }
    private void DrawDesktopGUI()
    {
        if (uiFont) GUI.skin.font = uiFont;
        float scale = Mathf.Clamp(Screen.height / 800f, 0.7f, 1.8f);
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
        float width = Screen.width / scale, height = Screen.height / scale;
        if (IsIntroScene && !menuOpen)
        {
            GUILayout.BeginArea(new Rect(Mathf.Max(10, (width - 540) / 2), Mathf.Max(10, height - 140), Mathf.Min(540, width - 20), 125), GUI.skin.box);
            GUILayout.Label("当前为 VR 初始房间：沿用原手柄/手部操作。");
            if (GUILayout.Button("F5 · 切换键鼠模式并进入主房间", GUILayout.Height(42))) SelectDesktopAndEnterRoom();
            GUILayout.Label("键鼠：WASD / 鼠标 / 空格跳跃 / V 说话 / B 物品菜单 / Tab / Esc 调试。");
            GUILayout.EndArea();
        }
        if (!desktop) return;
        if (gameplay && !BlocksGameplay)
        {
            GUI.Label(new Rect(16, 16, width - 32, 28), "WASD 移动 · 空格跳跃 · 按住 V 说话 · B 物品菜单 · E 拿取");
            if (navigation && navigation.InConversation)
                GUI.Label(new Rect(16, 72, width - 32, 28), navigation.ConversationDistanceStatus);
            if (CompanionSettings.Current.wakeWordEnabled && wakeListener && (speech.IsWakeListening || wakeListener.Armed))
                GUI.Label(new Rect(16, 44, width - 32, 28), wakeListener.Status);
            else if (speech.IsRecording) GUI.Label(new Rect(16, 44, width - 32, 28), "正在听你说话…松开 V 发送");
            else if (speech.IsBusy) GUI.Label(new Rect(16, 44, width - 32, 28), "正在识别…");
            else if (connection && !connection.Ready) GUI.Label(new Rect(16, 44, width - 32, 28), connection.Status);
            if (CompanionSettings.Current.showSubtitles && Time.realtimeSinceStartupAsDouble < subtitleUntil)
                GUI.Label(new Rect(Mathf.Max(16, width * 0.15f), height - 85, width * 0.7f, 70),
                    !userSubtitle && client ? "Paches：" + client.LastReply : "你：" + LastHeardText,
                    new GUIStyle(GUI.skin.label) { wordWrap = true, alignment = TextAnchor.MiddleCenter });
            GUI.Label(new Rect(width / 2 - 5, height / 2 - 10, 20, 20), "+");
        }
        if (chatOpen)
        {
            GUILayout.BeginArea(new Rect(Mathf.Max(10, (width - 620) / 2), 70, Mathf.Min(620, width - 20), height - 100), GUI.skin.box);
            GUILayout.Label("调试辅助 · 对话与决策（Tab / Esc 关闭）");
            chatScroll = GUILayout.BeginScrollView(chatScroll, GUILayout.ExpandHeight(true));
            GUILayout.Label(transcript, new GUIStyle(GUI.skin.label) { wordWrap = true });
            GUILayout.EndScrollView();
            GUILayout.Label(speech.Status + " | " + (client ? client.Status + "（等待 " + client.PendingCount + "）" : "Companion unavailable"));
            GUILayout.Label("当前心情：" + EmotionLabel(CompanionMemory.Current.Data.emotion));
            if (presentation) GUILayout.Label("LangChain：" + presentation.LastPlan);
            GUI.SetNextControlName("ChatDraft");
            draft = GUILayout.TextArea(draft, 4000, GUILayout.Height(65));
            GUILayout.BeginHorizontal();
            GUI.enabled = client && client.PendingCount < 3 && !speech.IsBusy;
            if (GUILayout.Button("发送")) Send();
            GUI.enabled = !speech.IsBusy;
            if (GUILayout.Button(speech.IsRecording ? "停止录音" : "语音输入")) speech.ToggleRecording();
            GUI.enabled = true;
            if (GUILayout.Button("停止回复")) InterruptConversation();
            if (GUILayout.Button("关闭")) { chatOpen = false; speech.StopRecording(); UpdateCursor(); }
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }
        if (menuOpen)
        {
            GUILayout.BeginArea(new Rect(Mathf.Max(10, (width - 520) / 2), 50, Mathf.Min(520, width - 20), Mathf.Min(680, height - 70)), GUI.skin.box);
            menuScroll = GUILayout.BeginScrollView(menuScroll);
            GUILayout.Label("调试辅助 · 语音与角色设置");
            GUILayout.Label("识别语言（默认中文原文，不翻译）");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("中文")) CompanionSettings.Current.language = "zh";
            if (GUILayout.Button("自动检测")) CompanionSettings.Current.language = "auto";
            if (GUILayout.Button("English")) CompanionSettings.Current.language = "en";
            GUILayout.EndHorizontal();
            GUILayout.Label("当前：" + CompanionSettings.Current.language);
            CompanionSettings.Current.showSubtitles = GUILayout.Toggle(CompanionSettings.Current.showSubtitles, "显示对话字幕");
            CompanionSettings.Current.wakeWordEnabled = GUILayout.Toggle(CompanionSettings.Current.wakeWordEnabled, "单独呼叫 Paches 唤醒语音（使用麦克风）");
            GUILayout.Label("服务地址"); GUI.SetNextControlName("ServiceUrl"); serviceUrl = GUILayout.TextField(serviceUrl);
            GUILayout.Label("服务访问令牌（仅本机连接时可留空）"); GUI.SetNextControlName("ServiceToken"); serviceToken = GUILayout.PasswordField(serviceToken, '*');
            if (GUILayout.Button("保存语音设置")) SaveSettings();
            GUILayout.Label(settingsStatus);
            if (connection)
            {
                GUILayout.Label(connection.Status);
                if (GUILayout.Button("重试语音服务连接")) connection.Retry();
            }
            if (GUILayout.Button(gameplay ? "继续游戏" : "返回角色选择")) { menuOpen = false; UpdateCursor(); }
            if (CanEnterMainRoom && GUILayout.Button("进入房间（键鼠模式）")) EnterMainRoom();
            if (GUILayout.Button("停止所有互动")) StopAllInteraction();
            GUILayout.Label("角色人格与记忆");
            GUILayout.Label("你的称呼"); GUI.SetNextControlName("Nickname"); nickname = GUILayout.TextField(nickname, 40);
            GUILayout.Label("希望记住的事（本地保存，会随对话发送）"); GUI.SetNextControlName("Notes"); notes = GUILayout.TextArea(notes, 2000, GUILayout.Height(65));
            GUILayout.Label("亲切程度 " + Mathf.RoundToInt(warmth * 100)); warmth = GUILayout.HorizontalSlider(warmth, 0, 1);
            GUILayout.Label("活跃程度 " + Mathf.RoundToInt(energy * 100)); energy = GUILayout.HorizontalSlider(energy, 0, 1);
            GUILayout.Label("好奇程度 " + Mathf.RoundToInt(curiosity * 100)); curiosity = GUILayout.HorizontalSlider(curiosity, 0, 1);
            if (GUILayout.Button("保存人格与记忆")) SavePersonality();
            GUILayout.Label("当前心情：" + EmotionLabel(CompanionMemory.Current.Data.emotion));
            if (navigation) GUILayout.Label("角色活动：" + navigation.ActivityMode + " · " + navigation.LastOutcome);
            if (!string.IsNullOrEmpty(CompanionMemory.Current.StorageError)) GUILayout.Label(CompanionMemory.Current.StorageError);
            if (GUILayout.Button("清空对话记录")) { if (client) client.ClearConversation(); else CompanionMemory.Current.ClearHistory(); transcript = ""; }
            GUILayout.Label("本地对话记忆：" + CompanionMemory.Current.Data.turnMemories.Count + " 条（用户原话与 AI 总结）");
            GUILayout.Label("记忆检索阈值：" + CompanionSettings.Current.memoryRecallThreshold.ToString("F2") + "（越高越严格）");
            CompanionSettings.Current.memoryRecallThreshold = GUILayout.HorizontalSlider(CompanionSettings.Current.memoryRecallThreshold, 0.05f, 1f);
            if (GUILayout.Button("保存记忆检索阈值")) SaveSettings();
            if (GUILayout.Button("清除对话记忆（原文与总结）")) ClearTurnMemories();
            if (GUILayout.Button("重置全部记忆、人格与情绪"))
            { StopAllInteraction(); CompanionMemory.Current.ResetAll(); LoadPersonalityFields(); transcript = ""; }
            if (GUILayout.Button("退出")) Application.Quit();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }
    }
    public void InterruptConversation()
    {
        if (client) client.CancelRequests();
        else { var tts = FindObjectOfType<TTSManager>(); if (tts) tts.StopSpeaking(); }
        if (navigation) navigation.CancelConversationActions();
    }
    public void ClearTurnMemories()
    {
        StopAllInteraction();
        CompanionMemory.Current.ClearTurnMemories();
        transcript = ""; draft = ""; LastHeardText = ""; subtitleUntil = 0;
    }
    public void StopAllInteraction()
    {
        speech.Cancel(); InterruptConversation();
        if (navigation) navigation.CancelAllActions();
    }
    private void LoadPersonalityFields()
    {
        var data = CompanionMemory.Current.Data;
        nickname = data.nickname; notes = data.notes;
        warmth = data.personality.warmth; energy = data.personality.energy; curiosity = data.personality.curiosity;
    }
    private void SavePersonality()
    {
        var memory = CompanionMemory.Current; var data = memory.Data;
        data.nickname = nickname; data.notes = notes;
        data.personality.warmth = warmth; data.personality.energy = energy; data.personality.curiosity = curiosity;
        settingsStatus = memory.Save() ? "人格与记忆已保存。" : memory.StorageError;
    }
    private static string EmotionLabel(string emotion)
    { switch (emotion) { case "happy": return "开心"; case "curious": return "好奇"; case "sad": return "低落"; default: return "平静"; } }
    private static string MemoryTranscript()
    {
        string text = "";
        foreach (var message in CompanionMemory.Current.RecentMessages(6))
        {
            string content = message.content;
            if (message.role == "assistant")
                try { var reply = GPTClient.ParseResponse(content); if (reply != null) content = reply.reply; } catch (Exception) { }
            text += (message.role == "user" ? "You: " : "Paches: ") + content + "\n\n";
        }
        return text;
    }
    private void SaveSettings()
    {
        if (!CompanionSettings.ValidateServiceUrl(serviceUrl, out string error))
        { settingsStatus = error; return; }
        CompanionSettings.Current.serviceUrl = serviceUrl.TrimEnd('/');
        CompanionSettings.Current.serviceToken = serviceToken;
        try
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(Application.persistentDataPath, "companion-settings.json"), JsonUtility.ToJson(CompanionSettings.Current, true));
            settingsStatus = "Saved. New requests use this connection.";
            if (connection) connection.Retry();
        }
        catch (Exception ex) { settingsStatus = "Could not save: " + ex.Message; }
    }
    private void OnApplicationPause(bool paused)
    {
        if (!paused) return;
        if (speech) StopAllInteraction();
        CompanionMemory.Current.Save();
    }
    private void OnApplicationQuit() { CompanionMemory.Current.Save(); }
    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= SceneLoaded;
        if (Instance == this) Instance = null;
    }
}
