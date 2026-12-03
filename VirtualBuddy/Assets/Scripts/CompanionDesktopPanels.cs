using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

// Desktop-only adapter. The VR prefab/hand hierarchy is never rewritten on disk.
public class CompanionDesktopPanels : MonoBehaviour
{
    public bool MenuVisible => menu && menu.gameObject.activeInHierarchy;
    public bool TutorialVisible => tutorial && tutorial.activeSelf;
    public bool BlocksInput => MenuVisible || TutorialVisible;
    public Canvas MenuCanvas => menu;
    public Canvas CameraCanvas { get; private set; }
    private Canvas menu;
    private GameObject tutorial;
    private Text tutorialText, tutorialTitle, nextText;
    private Action onChanged;
    private int page;
    private Font font;
    private readonly string[] titles = { "欢迎来到 Paches 的房间", "和 Paches 聊天", "食物与玩具", "菜单与继续游戏" };
    private readonly string[] pages = {
        "WASD 移动，鼠标调整视角，Shift 加速，空格键跳跃。\n\n提示窗口会跟随相机，不再留在房间的固定位置。",
        "关闭提示后，按住 V 说话，松开即可发送。\n默认识别中文，Paches 会直接从角色身上回应。\n\n平时不会弹出对话框；Tab / Esc 仅用于调试。",
        "按 B 打开物品菜单，点击食物或玩具后自动拿在视角前方。\n移动鼠标瞄准，再点击左键向前抛出。\n\nE 也可以拿起/放下场景里的物体。",
        "B 打开/关闭物品菜单。\nTab / Esc 仅用于调试辅助，不会因聊天自动弹出。\n\nVR 保留原手部菜单和手柄操作。"
    };
    public void Configure(Camera camera, Font uiFont, Action changed)
    {
        font = uiFont ? uiFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); onChanged = changed;
        foreach (var canvas in FindObjectsOfType<Canvas>(true))
        {
            if (canvas.name == "HandCanvas") canvas.gameObject.SetActive(false);
            if (canvas.name == "menuCanvas") menu = canvas;
        }
        if (menu)
        {
            ConvertCanvas(menu, camera, new Vector2(1920, 1440), 110);
            SetMenuPage("page item");
            foreach (var button in menu.GetComponentsInChildren<Button>(true))
                if (button.name == "tutorial Button")
                { button.onClick = new Button.ButtonClickedEvent(); button.onClick.AddListener(ShowTutorial); }
            menu.gameObject.SetActive(false);
        }
        foreach (var rect in FindObjectsOfType<RectTransform>(true))
            if (rect.name == "page guidence") rect.gameObject.SetActive(false);
        var canvasObject = new GameObject("Desktop Camera Windows", typeof(RectTransform), typeof(Canvas));
        CameraCanvas = canvasObject.GetComponent<Canvas>();
        ConvertCanvas(CameraCanvas, camera, new Vector2(1280, 800), 120);
        BuildTutorial(); ShowTutorial();
    }
    private static void ConvertCanvas(Canvas canvas, Camera camera, Vector2 resolution, int order)
    {
        canvas.transform.SetParent(camera.transform, false);
        canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera;
        canvas.planeDistance = 0.4f; canvas.overrideSorting = true; canvas.sortingOrder = order;
        var scaler = canvas.GetComponent<CanvasScaler>(); if (!scaler) scaler = canvas.gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = resolution;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight; scaler.matchWidthOrHeight = 1;
        foreach (var raycaster in canvas.GetComponents<BaseRaycaster>()) raycaster.enabled = false;
        var graphic = canvas.GetComponent<GraphicRaycaster>();
        if (!graphic || graphic.GetType() != typeof(GraphicRaycaster)) graphic = canvas.gameObject.AddComponent<GraphicRaycaster>();
        graphic.enabled = true;
    }
    private void SetMenuPage(string name)
    {
        if (!menu) return;
        foreach (var rect in menu.GetComponentsInChildren<RectTransform>(true))
            if (rect.name == "page food" || rect.name == "page item" || rect.name == "page setting")
                rect.gameObject.SetActive(rect.name == name);
    }
    public void ToggleMenu()
    {
        if (!menu) return;
        bool show = !MenuVisible; HideTutorial(); menu.gameObject.SetActive(show); onChanged?.Invoke();
    }
    public void HideMenu() { if (menu) menu.gameObject.SetActive(false); onChanged?.Invoke(); }
    public void ShowTutorial()
    {
        if (menu) menu.gameObject.SetActive(false);
        page = 0; tutorial.SetActive(true); RefreshPage(); onChanged?.Invoke();
    }
    public void HideTutorial() { if (tutorial) tutorial.SetActive(false); onChanged?.Invoke(); }
    public void NextTutorialPage() { if (++page >= pages.Length) HideTutorial(); else RefreshPage(); }
    private void RefreshPage()
    { tutorialTitle.text = titles[page]; tutorialText.text = pages[page]; nextText.text = page == pages.Length - 1 ? "开始陪伴" : "下一步"; }
    private RectTransform Rect(string name, Transform parent, Vector2 size, Vector2 position)
    {
        var obj = new GameObject(name, typeof(RectTransform)); obj.layer = 5;
        var rect = obj.GetComponent<RectTransform>(); rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f); rect.sizeDelta = size; rect.anchoredPosition = position;
        return rect;
    }
    private Text Label(string name, Transform parent, Vector2 size, Vector2 position, int fontSize)
    {
        var text = Rect(name, parent, size, position).gameObject.AddComponent<Text>();
        text.font = font; text.fontSize = fontSize; text.color = Color.white; text.alignment = TextAnchor.MiddleCenter;
        text.horizontalOverflow = HorizontalWrapMode.Wrap; text.verticalOverflow = VerticalWrapMode.Overflow; text.raycastTarget = false;
        return text;
    }
    private Button Button(string name, Transform parent, Vector2 size, Vector2 position, string label, Action clicked)
    {
        var rect = Rect(name, parent, size, position);
        rect.gameObject.AddComponent<Image>().color = new Color(0.22f, 0.45f, 0.56f, 1);
        var button = rect.gameObject.AddComponent<Button>(); button.onClick.AddListener(() => clicked());
        Label(name + " Label", rect, size, Vector2.zero, 23).text = label; return button;
    }
    private void BuildTutorial()
    {
        var panel = Rect("Camera Tutorial Window", CameraCanvas.transform, new Vector2(800, 460), Vector2.zero);
        tutorial = panel.gameObject; panel.gameObject.AddComponent<Image>().color = new Color(0.07f, 0.13f, 0.18f, 0.98f);
        tutorialTitle = Label("Title", panel, new Vector2(690, 60), new Vector2(0, 160), 32);
        tutorialText = Label("Instructions", panel, new Vector2(700, 230), new Vector2(0, 10), 25);
        var next = Button("Next", panel, new Vector2(200, 55), new Vector2(210, -165), "下一步", NextTutorialPage);
        nextText = next.GetComponentInChildren<Text>();
        Button("Skip", panel, new Vector2(200, 55), new Vector2(-210, -165), "关闭提示", HideTutorial);
    }
    private void LateUpdate()
    {
        // Legacy close buttons can hide the menu directly; cursor state follows the real state.
        bool visible = BlocksInput;
        if (visible != lastVisible) { lastVisible = visible; onChanged?.Invoke(); }
    }
    private bool lastVisible;
    private void OnDestroy() { if (CameraCanvas) Destroy(CameraCanvas.gameObject); }
}
