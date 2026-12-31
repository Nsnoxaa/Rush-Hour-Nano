// ============================================================================
// GRIDLOCK CITY - AUTOMATED RUNTIME CANVAS (uGUI) SYSTEM
// ============================================================================
// Automatically creates a modern, high-performance Unity Canvas (uGUI) with
// responsive CanvasScaler, EventSystem, and Colorful_UI styling.
// Completely replaces legacy IMGUI OnGUI with 0 draw call overhead.

using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

public class GridlockCanvasUI : MonoBehaviour
{
    public static GridlockCanvasUI Instance { get; private set; }

    // ── Asset References (Loaded from Resources/ColorfulUI) ─────────────
    private Font uiFont;
    private Font readableFont;

    // The original UI was authored with tiny reference-resolution sizes. Keep
    // the arcade display font for headings, but give body copy and controls a
    // genuinely readable size and a wider font face.
    private const float BodyTextScale = 1.50f;
    private const float DisplayTextScale = 1.16f;
    private const int BodyTextCutoff = 28;
    private Sprite sprHeaderBg;
    private Sprite sprPanelBg;
    private Sprite sprCardBg;
    private Sprite sprCardBg2;
    private Sprite sprCardBg3;
    private Sprite sprPurpleBg;
    private Sprite sprYellowBg;
    private Sprite sprBtnGreen;
    private Sprite sprBtnYellow;
    private Sprite sprBtnBlue;
    private Sprite sprBtnPurple;
    private Sprite sprBtnPink;
    private Sprite sprIconHome;
    private Sprite sprIconSettings;
    private Sprite sprIconClose;
    private Sprite sprIconRedo;
    private Sprite sprIconBack;
    private Sprite sprStarFilled;
    private Sprite sprStarUnfilled;
    private Sprite sprStarBig;
    private Sprite sprToggleOn;
    private Sprite sprToggleOff;

    // ── Root Canvas & Infrastructure ────────────────────────────────────
    private Canvas canvas;
    private CanvasScaler scaler;
    private GraphicRaycaster raycaster;

    // ── Screen Panels ───────────────────────────────────────────────────
    private GameObject pnlMainMenu;
    private GameObject pnlHUD;
    private GameObject pnlLevelSelect;
    private GameObject pnlVictoryModal;
    private GameObject pnlSettingsModal;
    private GameObject pnlGarageModal;
    private GameObject pnlSolutionHUD;
    private GameObject pnlTutorial;

    // ── Dynamic HUD Widgets ─────────────────────────────────────────────
    private Text txtHudLevelTitle;
    private Text txtHudBiomePill;
    private Text txtHudMoves;
    private Text txtHudParBest;
    private Image[] imgHudStars = new Image[3];
    private Button btnHudUndo;
    private Button btnHudHint;

    // ── Dynamic Level Select Widgets ────────────────────────────────────
    private Text txtLevelSelectWorld;
    private Text txtLevelSelectPage;
    private Transform gridLevelContainer;
    private Button btnLevelSelectPrevious;
    private Button btnLevelSelectNext;
    private int levelSelectPage;
    private readonly List<GameObject> levelGridButtons = new List<GameObject>();

    private const int LevelsPerLevelSelectPage = 20;

    // ── Dynamic Victory Modal Widgets ───────────────────────────────────
    private Text txtVictoryStats;
    private Image[] imgVictoryStars = new Image[3];
    private Button btnVictoryNext;
    private Button btnVictoryFillStars;
    private Coroutine victoryAnimationCoroutine;

    // ── Dynamic Settings Widgets ────────────────────────────────────────
    private Slider sldSettingMusic;
    private Slider sldSettingSfx;

    // ── Dynamic Garage Widgets ──────────────────────────────────────────
    private Text txtGarageStars;
    private Text txtGarageCar;
    private Button btnGaragePrevious;
    private Button btnGarageNext;
    private Text txtGarageSkinPage;
    private Transform gridGarageContainer;
    private int currentGarageSkinIndex;

    // ── Dynamic Solution Widgets ────────────────────────────────────────
    private Text txtSolutionStepTitle;
    private Text txtSolutionPlayPause;

    // ── Dynamic Tutorial Widgets ────────────────────────────────────────
    private Text txtTutorialMessage;
    private RectTransform tutorialCardRect;
    private bool tutorialLayoutInitialized;
    private bool lastTutorialLandscape;

    // ── Main Menu Widgets ───────────────────────────────────────────────
    private Text txtMainMenuStars;
    private Button btnMainContinue;
    private Button btnMainPremium;

    private bool hudLayoutInitialized;
    private bool lastHudLandscape;
    private bool uiOrientationInitialized;
    private bool lastUiLandscape;

    // ── Premium / IAP Widgets ───────────────────────────────────────────
    private GameObject premiumPromoRoot;
    private Sprite sprPremiumPromo;
    private Text txtPremiumStatus;
    private Button btnPremiumPurchase;
    private Button btnPremiumRestore;
    private Button btnGameplayPremium;
    private bool premiumUiStateInitialized;
    private bool lastPremiumUiState;

    // ── Initialization ──────────────────────────────────────────────────
    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        RemoveStaleRuntimeCanvasRoots();
        LoadAssets();
        EnsureEventSystem();
        BuildCanvasRoot();
        BuildMainMenuPanel();
        BuildHUDPanel();
        BuildLevelSelectPanel();
        BuildVictoryModal();
        BuildSettingsModal();
        BuildGarageModal();
        BuildSolutionHUD();
        BuildTutorialPanel();
        BuildPremiumPromo();
    }

    private void Start()
    {
        PremiumManager.PremiumStateChanged += OnPremiumStateChanged;
        UpdateScalerOrientation();
        RefreshAllScreens();
        RefreshPremiumUi();
    }

    private void OnDestroy()
    {
        PremiumManager.PremiumStateChanged -= OnPremiumStateChanged;
        if (Instance == this)
            Instance = null;
    }

    private void OnPremiumStateChanged(bool isPremium)
    {
        RefreshPremiumUi();
    }

    private void Update()
    {
        UpdateScalerOrientation();
        UpdateHudLayoutForOrientation();
        UpdateTutorialLayoutForOrientation();

        bool landscape = Screen.width > Screen.height;
        if (!uiOrientationInitialized)
        {
            uiOrientationInitialized = true;
            lastUiLandscape = landscape;
        }
        else if (landscape != lastUiLandscape)
        {
            lastUiLandscape = landscape;
            RefreshAllScreens();
        }

        SyncStateWithGame();
    }

    private void UpdateHudLayoutForOrientation()
    {
        if (pnlHUD == null)
            return;

        bool landscape = Screen.width > Screen.height;
        UpdateGameplayPremiumPromoLayout();
        if (hudLayoutInitialized && landscape == lastHudLandscape)
            return;

        hudLayoutInitialized = true;
        lastHudLandscape = landscape;

        Transform bottomBar = pnlHUD.transform.Find("BottomBar");
        if (bottomBar == null)
            return;

        RectTransform barRect = bottomBar.GetComponent<RectTransform>();
        barRect.sizeDelta = new Vector2(0f, landscape ? 175f : 300f);

        float buttonWidth = landscape ? 300f : 420f;
        float buttonHeight = landscape ? 100f : 92f;
        SetHudButtonLayout(bottomBar.Find("Btn_Undo"), landscape ? new Vector2(0.14f, 0.5f) : new Vector2(0.25f, 0.68f), buttonWidth, buttonHeight);
        SetHudButtonLayout(bottomBar.Find("Btn_Reset"), landscape ? new Vector2(0.38f, 0.5f) : new Vector2(0.75f, 0.68f), buttonWidth, buttonHeight);
        SetHudButtonLayout(bottomBar.Find("Btn_Hint"), landscape ? new Vector2(0.62f, 0.5f) : new Vector2(0.25f, 0.32f), buttonWidth, buttonHeight);
        SetHudButtonLayout(bottomBar.Find("Btn_Solve"), landscape ? new Vector2(0.86f, 0.5f) : new Vector2(0.75f, 0.32f), buttonWidth, buttonHeight);
    }

    private void SetHudButtonLayout(Transform button, Vector2 anchor, float width, float height)
    {
        if (button == null)
            return;

        RectTransform rect = button.GetComponent<RectTransform>();
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = Vector2.zero;
    }

    // ── Asset Loading ───────────────────────────────────────────────────
    private void LoadAssets()
    {
        uiFont = Resources.Load<Font>("ColorfulUI/font/Digitalt");
        if (uiFont == null)
            uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        readableFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (readableFont == null)
            readableFont = uiFont;

        sprHeaderBg       = Resources.Load<Sprite>("ColorfulUI/sprites/gameUI/header_bg");
        sprPanelBg        = Resources.Load<Sprite>("ColorfulUI/sprites/gameUI/panel_bg");
        sprCardBg         = Resources.Load<Sprite>("ColorfulUI/sprites/gameUI/card_bg");
        sprCardBg2        = Resources.Load<Sprite>("ColorfulUI/sprites/gameUI/card_bg_2");
        sprCardBg3        = Resources.Load<Sprite>("ColorfulUI/sprites/gameUI/card_bg_3");
        sprPurpleBg       = Resources.Load<Sprite>("ColorfulUI/sprites/gameUI/purpleBg");
        sprYellowBg       = Resources.Load<Sprite>("ColorfulUI/sprites/gameUI/yellow_bg");

        sprBtnGreen       = Resources.Load<Sprite>("ColorfulUI/sprites/button/emptyButtons/greenButton");
        sprBtnYellow      = Resources.Load<Sprite>("ColorfulUI/sprites/button/emptyButtons/yellowButton");
        sprBtnBlue        = Resources.Load<Sprite>("ColorfulUI/sprites/button/emptyButtons/blueButton");
        sprBtnPurple      = Resources.Load<Sprite>("ColorfulUI/sprites/button/emptyButtons/purpleButton");
        sprBtnPink        = Resources.Load<Sprite>("ColorfulUI/sprites/button/emptyButtons/pinkButton");

        sprIconHome       = Resources.Load<Sprite>("ColorfulUI/sprites/icons/home_btn");
        sprIconSettings   = Resources.Load<Sprite>("ColorfulUI/sprites/icons/settings_btn");
        sprIconClose      = Resources.Load<Sprite>("ColorfulUI/sprites/icons/close_btn");
        sprIconRedo       = Resources.Load<Sprite>("ColorfulUI/sprites/icons/redo_btn");
        sprIconBack       = Resources.Load<Sprite>("ColorfulUI/sprites/icons/back_btn");

        sprStarFilled     = Resources.Load<Sprite>("ColorfulUI/sprites/gameUI/star_filled_icon");
        sprStarUnfilled   = Resources.Load<Sprite>("ColorfulUI/sprites/gameUI/star_unfill_icon");
        sprStarBig        = Resources.Load<Sprite>("ColorfulUI/sprites/icons/star_big");

        sprToggleOn       = Resources.Load<Sprite>("ColorfulUI/sprites/toggle/on");
        sprToggleOff      = Resources.Load<Sprite>("ColorfulUI/sprites/toggle/off");

        // The project asset is named movie.webp, but it is a static promo
        // image. Support either Sprite or Texture2D import settings.
        sprPremiumPromo = Resources.Load<Sprite>("movie");
        if (sprPremiumPromo == null)
        {
            Texture2D promoTexture = Resources.Load<Texture2D>("movie");
            if (promoTexture != null)
            {
                sprPremiumPromo = Sprite.Create(
                    promoTexture,
                    new Rect(0f, 0f, promoTexture.width, promoTexture.height),
                    new Vector2(0.5f, 0.5f),
                    100f);
            }
        }
    }

    private void EnsureEventSystem()
    {
        if (FindAnyObjectByType<EventSystem>() == null)
        {
            var esGo = new GameObject("EventSystem");
            esGo.AddComponent<EventSystem>();
#if ENABLE_INPUT_SYSTEM
            esGo.AddComponent<InputSystemUIInputModule>();
#elif ENABLE_LEGACY_INPUT_MANAGER
            esGo.AddComponent<StandaloneInputModule>();
#endif
        }
    }

    private void BuildCanvasRoot()
    {
        var canvasGo = new GameObject("GridlockCanvas_Root");
        canvasGo.transform.SetParent(transform, false);

        canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 150;

        scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080, 1920);
        scaler.matchWidthOrHeight = 0.5f;

        raycaster = canvasGo.AddComponent<GraphicRaycaster>();
    }

    private void RemoveStaleRuntimeCanvasRoots()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            Transform child = transform.GetChild(i);
            if (child.name != "GridlockCanvas_Root")
                continue;

            // Disable immediately so an old generated HUD cannot render on top
            // of the new one while Unity waits to finish Destroy this frame.
            child.gameObject.SetActive(false);
            if (Application.isPlaying)
                Destroy(child.gameObject);
            else
                DestroyImmediate(child.gameObject);
        }
    }

    private void AddOversizedBlackBackdrop(GameObject screenPanel, string name, float alpha)
    {
        // Runtime-only background: no imported sprite, so there are no
        // transparent rounded corners or texture edges to leak the scene through.
        var backdrop = new GameObject(name, typeof(RectTransform), typeof(Image));
        backdrop.transform.SetParent(screenPanel.transform, false);

        var rect = backdrop.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(-0.12f, -0.25f);
        rect.anchorMax = new Vector2(1.12f, 1.12f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = Vector2.zero;
        rect.anchoredPosition = Vector2.zero;

        var image = backdrop.GetComponent<Image>();
        image.sprite = null;
        image.color = new Color(0f, 0f, 0f, alpha);
        image.type = Image.Type.Simple;

        // Keep the backdrop visual-only so it never interferes with menu input.
        image.raycastTarget = false;
        backdrop.transform.SetAsFirstSibling();
    }

    private void UpdateScalerOrientation()
    {
        if (scaler == null) return;
        bool isLandscape = Screen.width > Screen.height;
        scaler.referenceResolution = isLandscape ? new Vector2(1920, 1080) : new Vector2(1080, 1920);
        scaler.matchWidthOrHeight = isLandscape ? 1.0f : 0.0f;
    }

    // ── View Synchronization ────────────────────────────────────────────
    private GridlockGame.ScreenMode lastScreenMode = (GridlockGame.ScreenMode)(-1);
    private bool lastSettingsOpen = false;
    private bool lastSolutionMode = false;
    private int lastLevel = -1;

    private void SyncStateWithGame()
    {
        if (GridlockGame.Instance == null) return;

        RefreshPremiumUi();

        var game = GridlockGame.Instance;
        var mode = game.CurrentScreenMode;
        bool settingsOpen = game.IsSettingsOpen;

        if (mode != lastScreenMode || settingsOpen != lastSettingsOpen ||
            game.IsSolutionMode != lastSolutionMode || game.CurrentLevel != lastLevel)
        {
            lastScreenMode = mode;
            lastSettingsOpen = settingsOpen;
            lastSolutionMode = game.IsSolutionMode;
            lastLevel = game.CurrentLevel;
            RefreshAllScreens();
        }

        // Live HUD updates while playing
        if (mode == GridlockGame.ScreenMode.Playing && pnlHUD.activeSelf)
        {
            txtHudMoves.text = $"MOVES: {game.MoveCount}";
            if (btnHudUndo != null)
                btnHudUndo.interactable = game.CanUndo;
            if (btnHudHint != null)
                btnHudHint.interactable = game.CanRequestHint;

            // Live star indicator update
            int optimal = game.OptimalMoves;
            int currentStars = game.MoveCount > 0
                ? game.CalculateStars(game.MoveCount, optimal)
                : 0;
            for (int i = 0; i < 3; i++)
            {
                if (imgHudStars[i] != null)
                    imgHudStars[i].sprite = (i < currentStars) ? sprStarFilled : sprStarUnfilled;
            }
        }

        if (mode == GridlockGame.ScreenMode.Garage && pnlGarageModal.activeSelf)
        {
            UpdateGarageCarHeader(game);
            if (currentGarageSkinIndex != game.GaragePreviewSkinIndex)
            {
                currentGarageSkinIndex = game.GaragePreviewSkinIndex;
                PopulateGarageGrid();
            }
        }

        // Live Solution HUD updates
        if (game.IsSolutionMode && pnlSolutionHUD.activeSelf)
        {
            var (cur, total) = game.GetSolutionStepInfo();
            txtSolutionStepTitle.text = $"SOLUTION: STEP {cur} / {total}";
            txtSolutionPlayPause.text = game.IsSolutionAutoPlaying ? "PAUSE ⏸" : "AUTO PLAY";
        }
    }

    private void RefreshAllScreens()
    {
        if (GridlockGame.Instance == null) return;
        var game = GridlockGame.Instance;
        var mode = game.CurrentScreenMode;
        bool garageWasVisible = pnlGarageModal != null && pnlGarageModal.activeSelf;
        bool levelSelectWasVisible = pnlLevelSelect != null && pnlLevelSelect.activeSelf;

        pnlMainMenu.SetActive(mode == GridlockGame.ScreenMode.MainMenu);
        pnlHUD.SetActive(mode == GridlockGame.ScreenMode.Playing &&
            (!game.IsSolutionMode || game.IsTutorialGuideBuilding));
        pnlSolutionHUD.SetActive(mode == GridlockGame.ScreenMode.Playing &&
            game.IsSolutionMode && !game.IsTutorialGuideBuilding);
        pnlLevelSelect.SetActive(mode == GridlockGame.ScreenMode.LevelSelect);
        pnlGarageModal.SetActive(mode == GridlockGame.ScreenMode.Garage);
        pnlVictoryModal.SetActive(mode == GridlockGame.ScreenMode.Won);
        pnlSettingsModal.SetActive(game.IsSettingsOpen);

        // Tutorial
        if (mode == GridlockGame.ScreenMode.Playing && !game.IsSettingsOpen &&
            (!game.IsSolutionMode || game.IsTutorialGuideBuilding) && game.ActiveTutorialTip > 0)
        {
            pnlTutorial.SetActive(true);
            UpdateTutorialTipContent(game.ActiveTutorialTip);
        }
        else
        {
            pnlTutorial.SetActive(false);
        }

        if (mode == GridlockGame.ScreenMode.MainMenu)
        {
            txtMainMenuStars.text = $"{game.TotalStars} STARS EARNED";
            SetButtonLabel(btnMainContinue, $"CONTINUE  —  LEVEL {game.UnlockedLevel}");
            SetButtonLabel(btnMainPremium, PremiumManager.IsPremium ? "PREMIUM ✓" : "REMOVE ADS");
        }
        else if (mode == GridlockGame.ScreenMode.Playing)
        {
            txtHudLevelTitle.text = $"LEVEL {game.CurrentLevel}";
            txtHudBiomePill.text = game.GetCurrentBiomeName().ToUpper();
            int best = game.GetBestMovesForLevel(game.CurrentLevel);
            string bestStr = (best == int.MaxValue) ? "-" : best.ToString();
            txtHudParBest.text = $"3★ ≤ {game.OptimalMoves}  |  BEST: {bestStr}";
        }
        else if (mode == GridlockGame.ScreenMode.LevelSelect)
        {
            if (!levelSelectWasVisible)
            {
                int maxPage = Mathf.Max(0, (game.TotalLevels - 1) / LevelsPerLevelSelectPage);
                levelSelectPage = Mathf.Clamp((game.CurrentLevel - 1) / LevelsPerLevelSelectPage, 0, maxPage);
            }
            PopulateLevelGrid();
        }
        else if (mode == GridlockGame.ScreenMode.Garage)
        {
            if (!garageWasVisible)
                currentGarageSkinIndex = game.GaragePreviewSkinIndex;

            txtGarageStars.text = $"{game.TotalStars} / {game.TotalLevels * 3} STARS";
            UpdateGarageCarHeader(game);
            PopulateGarageGrid();
        }
        else if (mode == GridlockGame.ScreenMode.Won)
        {
            if (victoryAnimationCoroutine != null) StopCoroutine(victoryAnimationCoroutine);
            victoryAnimationCoroutine = StartCoroutine(AnimateVictoryStars());
        }

        if (game.IsSettingsOpen)
        {
            SyncSettingsValues();
            pnlSettingsModal.transform.SetAsLastSibling();
        }
        else if (mode == GridlockGame.ScreenMode.Won)
        {
            pnlVictoryModal.transform.SetAsLastSibling();
        }
    }

    // ── 1. MAIN MENU PANEL ──────────────────────────────────────────────
    private void BuildMainMenuPanel()
    {
        pnlMainMenu = CreatePanel(canvas.transform, "Panel_MainMenu", null, new Color(0.01f, 0.015f, 0.025f, 1f),
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
        AddOversizedBlackBackdrop(pnlMainMenu, "MainMenu_BlackBackdrop", 0.90f);

        // Header Logo Banner
        var headerObj = CreatePanel(pnlMainMenu.transform, "HeaderBanner", sprHeaderBg, Color.white,
            new Vector2(0.5f, 0.82f), new Vector2(0.5f, 0.82f), new Vector2(0.5f, 0.5f), new Vector2(820f, 210f), Vector2.zero);

        var txtTitle = CreateText(headerObj.transform, "TitleText", "Stuck Cars! – Traffic Puzzle", 48, new Color(1.0f, 0.88f, 0.25f),
            TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(0, 15f));
        AddDropShadow(txtTitle.gameObject, new Color(0.12f, 0.02f, 0.02f, 0.85f), new Vector2(3f, -4f));

        var txtSub = CreateText(headerObj.transform, "SubtitleText", "1,000 PUZZLE 3D DIORAMA ESCAPE", 24, new Color(0.85f, 0.95f, 1.0f),
            TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(0, -35f));

        // Commerce belongs to normal navigation, never above gameplay or a
        // modal. This small entry is intentionally quiet and can also show
        // the owned state without taking over the home screen.
        btnMainPremium = CreateButton(pnlMainMenu.transform, "Btn_MainPremium", "REMOVE ADS", 18,
            sprBtnPurple, Color.white,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.IsSettingsOpen = true;
            },
            new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(190f, 58f), new Vector2(-42f, -42f));

        // Center Buttons Column
        float startY = 60f;
        float btnW = 560f;
        float btnH = 110f;
        float gap = 24f;

        btnMainContinue = CreateButton(pnlMainMenu.transform, "Btn_Play", "CONTINUE", 38, sprBtnGreen, Color.white,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.RequestLoadLevel(GridlockGame.Instance.UnlockedLevel);
            },
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(btnW, btnH), new Vector2(0, startY));

        CreateButton(pnlMainMenu.transform, "Btn_LevelSelect", "LEVEL SELECT", 36, sprBtnBlue, Color.white,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.SetScreenMode(GridlockGame.ScreenMode.LevelSelect);
            },
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(btnW, btnH), new Vector2(0, startY - (btnH + gap)));

        CreateButton(pnlMainMenu.transform, "Btn_Garage", "THE GARAGE", 36, sprBtnYellow, Color.black,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.SetScreenMode(GridlockGame.ScreenMode.Garage);
            },
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(btnW, btnH), new Vector2(0, startY - 2f * (btnH + gap)));

        CreateButton(pnlMainMenu.transform, "Btn_Settings", "SETTINGS", 36, sprBtnPurple, Color.white,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.IsSettingsOpen = true;
            },
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(btnW, btnH), new Vector2(0, startY - 3f * (btnH + gap)));

        // Progress card at the bottom. Keep the purpose visible instead of
        // presenting an unexplained resource count.
        var starsCard = CreatePanel(pnlMainMenu.transform, "StarsCard", sprCardBg, Color.white,
            new Vector2(0.5f, 0.10f), new Vector2(0.5f, 0.10f), new Vector2(0.5f, 0.5f), new Vector2(420f, 75f), Vector2.zero);

        CreateImage(starsCard.transform, "StarIcon", sprStarBig, Color.white,
            new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(54f, 54f), new Vector2(45f, 0));

        txtMainMenuStars = CreateText(starsCard.transform, "StarsCountText", "0 STARS EARNED", 24, new Color(1.0f, 0.88f, 0.25f),
            TextAnchor.MiddleLeft, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0f, 0.5f), new Vector2(-130f, 0), new Vector2(90f, 0));
        AddTextStroke(txtMainMenuStars.gameObject, new Color(0.03f, 0.06f, 0.12f, 0.95f), new Vector2(3f, -3f));
    }

    // ── 2. IN-GAME HUD PANEL ────────────────────────────────────────────
    private void BuildHUDPanel()
    {
        pnlHUD = new GameObject("Panel_HUD", typeof(RectTransform));
        pnlHUD.transform.SetParent(canvas.transform, false);
        var rt = pnlHUD.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.sizeDelta = Vector2.zero;

        // Top Navigation Bar
        var topBar = CreatePanel(pnlHUD.transform, "TopBar", null, new Color(0.01f, 0.015f, 0.025f, 0.96f),
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 175f), Vector2.zero);

        // Home Button (Top Left)
        CreateIconButton(topBar.transform, "Btn_Home", sprIconHome, sprBtnBlue,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.SetScreenMode(GridlockGame.ScreenMode.MainMenu);
            },
            new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(95f, 95f), new Vector2(75f, 0f));

        // Settings Button (Top Right)
        CreateIconButton(topBar.transform, "Btn_Settings", sprIconSettings, sprBtnPurple,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.IsSettingsOpen = true;
            },
            new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(95f, 95f), new Vector2(-75f, 0f));

        // Center Level Title & Biome Badge
        txtHudLevelTitle = CreateText(topBar.transform, "Txt_LevelTitle", "LEVEL 1", 38, Color.white,
            TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(500f, 48f), new Vector2(0f, 26f));
        AddDropShadow(txtHudLevelTitle.gameObject, new Color(0, 0, 0, 0.7f), new Vector2(2f, -2f));

        txtHudBiomePill = CreateText(topBar.transform, "Txt_BiomePill", "SPRING VALLEY", 22, new Color(0.12f, 0.85f, 0.65f),
            TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(500f, 32f), new Vector2(0f, -22f));

        // Stats Floating Chip under Top Bar
        var statsBar = CreatePanel(pnlHUD.transform, "StatsBar", null, new Color(0.015f, 0.02f, 0.035f, 0.94f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(860f, 65f), new Vector2(0f, -190f));

        txtHudMoves = CreateText(statsBar.transform, "Txt_Moves", "MOVES: 0", 24, new Color(1.0f, 0.88f, 0.25f),
            TextAnchor.MiddleLeft, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(290f, 55f), new Vector2(25f, 0f));

        // Mini 3-Stars in Center of Stats Bar
        var starsRoot = new GameObject("StarsCenter", typeof(RectTransform));
        starsRoot.transform.SetParent(statsBar.transform, false);
        var rtStars = starsRoot.GetComponent<RectTransform>();
        rtStars.anchorMin = new Vector2(0.5f, 0.5f);
        rtStars.anchorMax = new Vector2(0.5f, 0.5f);
        rtStars.sizeDelta = new Vector2(140f, 45f);
        rtStars.anchoredPosition = Vector2.zero;

        for (int i = 0; i < 3; i++)
        {
            float sx = (i - 1) * 44f;
            imgHudStars[i] = CreateImage(starsRoot.transform, $"Star_{i}", sprStarUnfilled, Color.white,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(38f, 38f), new Vector2(sx, 0f));
        }

        txtHudParBest = CreateText(statsBar.transform, "Txt_ParBest", "3★ ≤ 10  |  BEST: -", 22, new Color(0.75f, 0.85f, 0.95f),
            TextAnchor.MiddleRight, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(350f, 55f), new Vector2(-25f, 0f));

        // Bottom Action Bar (Thumb Zone). Keep all four actions visible as
        // requested, with a consistent semantic color role for each one.
        bool landscapeLayout = Screen.width > Screen.height;
        var bottomBar = CreatePanel(pnlHUD.transform, "BottomBar", null, new Color(0.01f, 0.015f, 0.025f, 0.96f),
            new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, landscapeLayout ? 175f : 300f), Vector2.zero);

        float bW = landscapeLayout ? 220f : 420f;
        float bH = landscapeLayout ? 100f : 92f;
        Vector2 undoAnchor = landscapeLayout ? new Vector2(0.14f, 0.5f) : new Vector2(0.25f, 0.68f);
        Vector2 resetAnchor = landscapeLayout ? new Vector2(0.38f, 0.5f) : new Vector2(0.75f, 0.68f);
        Vector2 hintAnchor = landscapeLayout ? new Vector2(0.62f, 0.5f) : new Vector2(0.25f, 0.32f);
        Vector2 solveAnchor = landscapeLayout ? new Vector2(0.86f, 0.5f) : new Vector2(0.75f, 0.32f);

        // Undo
        btnHudUndo = CreateButton(bottomBar.transform, "Btn_Undo", "UNDO", 28, sprBtnBlue, Color.white,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.RequestUndo();
            },
            undoAnchor, undoAnchor, new Vector2(0.5f, 0.5f), new Vector2(bW, bH), Vector2.zero);

        CreateButton(bottomBar.transform, "Btn_Reset", "RESET", 28, sprBtnYellow, Color.black,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.RequestReset();
            },
            resetAnchor, resetAnchor, new Vector2(0.5f, 0.5f), new Vector2(bW, bH), Vector2.zero);

        // Hint
        btnHudHint = CreateButton(bottomBar.transform, "Btn_Hint", "HINT", 28, sprBtnGreen, Color.white,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.RequestHint();
            },
            hintAnchor, hintAnchor, new Vector2(0.5f, 0.5f), new Vector2(bW, bH), Vector2.zero);

        CreateButton(bottomBar.transform, "Btn_Solve", "SOLVE", 28, sprBtnPurple, Color.white,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.RequestEnterSolution();
            },
            solveAnchor, solveAnchor, new Vector2(0.5f, 0.5f), new Vector2(bW, bH), Vector2.zero);
    }

    // ── 3. LEVEL SELECT PANEL ───────────────────────────────────────────
    private void BuildLevelSelectPanel()
    {
        pnlLevelSelect = CreatePanel(canvas.transform, "Panel_LevelSelect", null, new Color(0.01f, 0.015f, 0.025f, 1f),
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
        AddOversizedBlackBackdrop(pnlLevelSelect, "LevelSelect_BlackBackdrop", 0.90f);

        // Header Card. World is the meaningful container; the player sees
        // campaign progress rather than an implementation-oriented page
        // number.
        var topCard = CreatePanel(pnlLevelSelect.transform, "TopHeader", null, new Color(0.03f, 0.05f, 0.08f, 0.98f),
            new Vector2(0.5f, 0.92f), new Vector2(0.5f, 0.92f), new Vector2(0.5f, 0.5f), new Vector2(920f, 130f), Vector2.zero);

        txtLevelSelectWorld = CreateText(topCard.transform, "Txt_WorldTitle", "WORLD 1 | SPRING BLOSSOM VALLEY", 32, new Color(1.0f, 0.88f, 0.25f),
            TextAnchor.MiddleCenter, new Vector2(0.5f, 0.66f), new Vector2(0.5f, 0.66f), new Vector2(0.5f, 0.5f), new Vector2(850f, 48f), Vector2.zero);

        txtLevelSelectPage = CreateText(topCard.transform, "Txt_Progress", "LEVEL 1 / 1,000", 22, new Color(0.72f, 0.84f, 0.95f),
            TextAnchor.MiddleCenter, new Vector2(0.5f, 0.28f), new Vector2(0.5f, 0.28f), new Vector2(0.5f, 0.5f), new Vector2(850f, 34f), Vector2.zero);

        // One page contains 20 levels. Keeping only the current page in the
        // hierarchy avoids creating 1,000 buttons every time this screen opens.
        var viewport = CreatePanel(pnlLevelSelect.transform, "LevelViewport", null,
            new Color(0f, 0f, 0f, 0.01f),
            new Vector2(0.5f, 0.18f), new Vector2(0.5f, 0.84f), new Vector2(0.5f, 0.5f),
            new Vector2(900f, 0f), Vector2.zero);
        viewport.GetComponent<Image>().raycastTarget = true;
        var mask = viewport.AddComponent<Mask>();
        mask.showMaskGraphic = false;

        var content = new GameObject("LevelProgressionContent", typeof(RectTransform));
        content.transform.SetParent(viewport.transform, false);
        gridLevelContainer = content.transform;
        var rtGrid = content.GetComponent<RectTransform>();
        rtGrid.anchorMin = new Vector2(0.5f, 1f);
        rtGrid.anchorMax = new Vector2(0.5f, 1f);
        rtGrid.pivot = new Vector2(0.5f, 1f);
        rtGrid.sizeDelta = new Vector2(900f, 760f);
        rtGrid.anchoredPosition = new Vector2(0f, -24f);

        btnLevelSelectPrevious = CreateButton(pnlLevelSelect.transform, "Btn_LevelPrevious", "< PREV", 26,
            sprBtnBlue, Color.white, () => ChangeLevelSelectPage(-1),
            new Vector2(0.28f, 0.105f), new Vector2(0.28f, 0.105f), new Vector2(0.5f, 0.5f),
            new Vector2(250f, 62f), Vector2.zero);
        btnLevelSelectNext = CreateButton(pnlLevelSelect.transform, "Btn_LevelNext", "NEXT >", 26,
            sprBtnBlue, Color.white, () => ChangeLevelSelectPage(1),
            new Vector2(0.72f, 0.105f), new Vector2(0.72f, 0.105f), new Vector2(0.5f, 0.5f),
            new Vector2(250f, 62f), Vector2.zero);

        // Back to Menu Button
        CreateButton(pnlLevelSelect.transform, "Btn_BackToMenu", "< MAIN MENU", 32, sprBtnYellow, Color.black,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.SetScreenMode(GridlockGame.ScreenMode.MainMenu);
            },
            new Vector2(0.5f, 0.025f), new Vector2(0.5f, 0.025f), new Vector2(0.5f, 0.5f), new Vector2(450f, 64f), Vector2.zero);
    }

    private void PopulateLevelGrid()
    {
        if (GridlockGame.Instance == null || gridLevelContainer == null) return;
        var game = GridlockGame.Instance;

        // Clear previous buttons
        for (int i = 0; i < levelGridButtons.Count; i++)
        {
            if (levelGridButtons[i] != null) Destroy(levelGridButtons[i]);
        }
        levelGridButtons.Clear();

        int worldNum = ((game.CurrentLevel - 1) / 100) + 1;
        txtLevelSelectWorld.text = $"CAMPAIGN | WORLD {worldNum} · {game.GetBiomeNameForLevel(game.CurrentLevel).ToUpper()}";

        int completedCount = 0;
        for (int i = 1; i <= game.TotalLevels; i++)
        {
            if (game.IsLevelCompleted(i))
                completedCount++;
        }
        int maxPage = Mathf.Max(0, (game.TotalLevels - 1) / LevelsPerLevelSelectPage);
        levelSelectPage = Mathf.Clamp(levelSelectPage, 0, maxPage);
        int firstLevel = levelSelectPage * LevelsPerLevelSelectPage + 1;
        int lastLevel = Mathf.Min(game.TotalLevels, firstLevel + LevelsPerLevelSelectPage - 1);
        txtLevelSelectPage.text = $"PAGE {levelSelectPage + 1} / {maxPage + 1}   •   LEVELS {firstLevel}-{lastLevel}   •   {completedCount} SOLVED";

        if (btnLevelSelectPrevious != null)
            btnLevelSelectPrevious.interactable = levelSelectPage > 0;
        if (btnLevelSelectNext != null)
            btnLevelSelectNext.interactable = levelSelectPage < maxPage;

        bool landscapeLayout = Screen.width > Screen.height;
        int columns = landscapeLayout ? 6 : 4;
        float cellW = landscapeLayout ? 135f : 185f;
        float cellH = landscapeLayout ? 105f : 116f;
        float gapX = landscapeLayout ? 10f : 18f;
        float gapY = landscapeLayout ? 14f : 16f;
        float gridWidth = columns * cellW + (columns - 1) * gapX;
        float startX = -(gridWidth * 0.5f) + cellW * 0.5f;
        float topPadding = 34f;
        int pageLevelCount = Mathf.Max(0, lastLevel - firstLevel + 1);
        int rows = Mathf.CeilToInt(pageLevelCount / (float)columns);
        float contentHeight = topPadding + rows * cellH + Mathf.Max(0, rows - 1) * gapY + 34f;
        var contentRect = gridLevelContainer.GetComponent<RectTransform>();
        contentRect.sizeDelta = new Vector2(gridWidth, contentHeight);

        for (int lvl = firstLevel; lvl <= lastLevel; lvl++)
        {
            int idx = lvl - firstLevel;
            int col = idx % columns;
            int row = idx / columns;
            float px = startX + col * (cellW + gapX);
            float py = -topPadding - cellH * 0.5f - row * (cellH + gapY);

            bool isUnlocked = lvl <= game.UnlockedLevel;
            bool isCompleted = game.IsLevelCompleted(lvl);
            int stars = game.GetStarsForLevel(lvl);

            Sprite btnSprite = isCompleted ? sprBtnGreen : (isUnlocked ? sprBtnYellow : sprCardBg);
            Color labelColor = isUnlocked
                ? (isCompleted ? Color.white : Color.black)
                : new Color(0.5f, 0.5f, 0.5f);

            int targetLvl = lvl;
            string levelLabel = isUnlocked ? lvl.ToString() : $"LOCKED\nLVL {lvl}";
            int levelLabelSize = isUnlocked ? 38 : 24;
            var btn = CreateButton(gridLevelContainer, $"LvlBtn_{lvl}", levelLabel, levelLabelSize, btnSprite, labelColor,
                () => {
                    if (targetLvl <= GridlockGame.Instance.UnlockedLevel)
                    {
                        GridlockGame.Instance.PlayAudioClick();
                        GridlockGame.Instance.RequestLoadLevel(targetLvl);
                    }
                },
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(cellW, cellH), new Vector2(px, py));

            levelGridButtons.Add(btn.gameObject);

            if (!isUnlocked)
            {
                // Locked stages use a plain runtime card instead of the imported
                // decorative panel sprite.
                Image lockedImage = btn.GetComponent<Image>();
                lockedImage.sprite = null;
                lockedImage.color = new Color(0.10f, 0.13f, 0.18f, 1f);
                btn.interactable = false;
            }

            if (lvl == game.CurrentLevel)
            {
                var outline = btn.gameObject.AddComponent<Outline>();
                outline.effectColor = new Color(0.20f, 1.0f, 0.82f, 1f);
                outline.effectDistance = new Vector2(4f, 4f);

            }

            // Mini 3-stars under number if unlocked
            if (isUnlocked && isCompleted)
            {
                var starsSubRoot = new GameObject("StarsMini", typeof(RectTransform));
                starsSubRoot.transform.SetParent(btn.transform, false);
                var rtS = starsSubRoot.GetComponent<RectTransform>();
                rtS.anchorMin = new Vector2(0.5f, 0f);
                rtS.anchorMax = new Vector2(0.5f, 0f);
                rtS.sizeDelta = new Vector2(100f, 30f);
                rtS.anchoredPosition = new Vector2(0f, 20f);

                for (int s = 0; s < 3; s++)
                {
                    float sx = (s - 1) * 26f;
                    CreateImage(starsSubRoot.transform, $"StarMini_{s}", (s < stars) ? sprStarFilled : sprStarUnfilled, Color.white,
                        new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(22f, 22f), new Vector2(sx, 0f));
                }
            }
        }

        Canvas.ForceUpdateCanvases();
    }

    private void ChangeLevelSelectPage(int delta)
    {
        var game = GridlockGame.Instance;
        if (game == null || game.TotalLevels <= 0)
            return;

        int maxPage = Mathf.Max(0, (game.TotalLevels - 1) / LevelsPerLevelSelectPage);
        int nextPage = Mathf.Clamp(levelSelectPage + delta, 0, maxPage);
        if (nextPage == levelSelectPage)
            return;

        game.PlayAudioClick();
        levelSelectPage = nextPage;
        PopulateLevelGrid();
    }

    // ── 4. VICTORY MODAL ────────────────────────────────────────────────
    private void BuildVictoryModal()
    {
        pnlVictoryModal = CreatePanel(canvas.transform, "Modal_Victory", null, new Color(0f, 0f, 0f, 0.75f),
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

        // Center Victory Card
        var card = CreatePanel(pnlVictoryModal.transform, "VictoryCard", null, new Color(0.03f, 0.05f, 0.08f, 0.98f),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(780f, 930f), Vector2.zero);

        // Text-only completion heading. The old complete banner image was visually
        // inconsistent with the rest of the modal, so keep this screen readable
        // with the same typography used throughout the UI.
        var victoryTitle = CreateText(card.transform, "VictoryTitle", "LEVEL COMPLETE!", 58,
            new Color(1.0f, 0.88f, 0.25f), TextAnchor.MiddleCenter,
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(620f, 110f), new Vector2(0f, -45f));
        AddDropShadow(victoryTitle.gameObject, new Color(0.12f, 0.02f, 0.02f, 0.85f), new Vector2(3f, -4f));

        // 3 Large Victory Stars Row
        var starsRow = new GameObject("VictoryStarsRow", typeof(RectTransform));
        starsRow.transform.SetParent(card.transform, false);
        var rtS = starsRow.GetComponent<RectTransform>();
        rtS.anchorMin = new Vector2(0.5f, 0.65f);
        rtS.anchorMax = new Vector2(0.5f, 0.65f);
        rtS.sizeDelta = new Vector2(460f, 130f);
        rtS.anchoredPosition = Vector2.zero;

        for (int i = 0; i < 3; i++)
        {
            float sx = (i - 1) * 140f;
            imgVictoryStars[i] = CreateImage(starsRow.transform, $"VicStar_{i}", sprStarBig, Color.white,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(110f, 110f), new Vector2(sx, 0f));
        }

        // Stats Box
        var statsBox = CreatePanel(card.transform, "StatsBox", null, new Color(0.08f, 0.12f, 0.18f, 1f),
            new Vector2(0.5f, 0.50f), new Vector2(0.5f, 0.50f), new Vector2(0.5f, 0.5f), new Vector2(650f, 110f), Vector2.zero);

        txtVictoryStats = CreateText(statsBox.transform, "Txt_Stats", "YOUR MOVES: 12\nSHORTEST POSSIBLE: 10", 24, Color.white,
            TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

        // Fill to 3 Stars Rewarded Ad Button (shown if player earned < 3 stars)
        btnVictoryFillStars = CreateButton(card.transform, "Btn_FillStars", "FILL TO 3 STARS (WATCH AD)", 28, sprBtnYellow, Color.black,
            null,
            new Vector2(0.5f, 0.36f), new Vector2(0.5f, 0.36f), new Vector2(0.5f, 0.5f), new Vector2(600f, 95f), Vector2.zero);

        // Action Buttons
        btnVictoryNext = CreateButton(card.transform, "Btn_NextLevel", "NEXT LEVEL >", 38, sprBtnGreen, Color.white,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.RequestLoadLevel(GridlockGame.Instance.CurrentLevel + 1);
            },
            new Vector2(0.5f, 0.22f), new Vector2(0.5f, 0.22f), new Vector2(0.5f, 0.5f), new Vector2(560f, 100f), Vector2.zero);

        CreateButton(card.transform, "Btn_Replay", "REPLAY", 30, sprBtnYellow, Color.black,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.RequestLoadLevel(GridlockGame.Instance.CurrentLevel);
            },
            new Vector2(0.28f, 0.09f), new Vector2(0.28f, 0.09f), new Vector2(0.5f, 0.5f), new Vector2(260f, 80f), Vector2.zero);

        CreateButton(card.transform, "Btn_Levels", "LEVELS", 30, sprBtnBlue, Color.white,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.SetScreenMode(GridlockGame.ScreenMode.LevelSelect);
            },
            new Vector2(0.72f, 0.09f), new Vector2(0.72f, 0.09f), new Vector2(0.5f, 0.5f), new Vector2(260f, 80f), Vector2.zero);
    }

    private IEnumerator AnimateVictoryStars()
    {
        var game = GridlockGame.Instance;
        int earnedStars = game.CalculateStars(game.MoveCount, game.OptimalMoves);
        int currentSavedStars = game.GetStarsForLevel(game.CurrentLevel);
        if (currentSavedStars >= 3)
            earnedStars = 3;

        txtVictoryStats.text = game.MoveCount <= game.OptimalMoves
            ? $"PERFECT! {game.MoveCount} MOVES\nSHORTEST POSSIBLE: {game.OptimalMoves}"
            : $"YOUR MOVES: {game.MoveCount}\nSHORTEST POSSIBLE: {game.OptimalMoves}";

        // Setup Fill to 3 Stars button
        if (btnVictoryFillStars != null)
        {
            if (earnedStars < 3)
            {
                btnVictoryFillStars.gameObject.SetActive(true);
                SetButtonLabel(btnVictoryFillStars, PremiumManager.IsPremium
                    ? "FILL TO 3 STARS"
                    : "FILL TO 3 STARS (WATCH AD)");
                btnVictoryFillStars.onClick.RemoveAllListeners();
                btnVictoryFillStars.onClick.AddListener(() =>
                {
                    GridlockGame.Instance.PlayAudioClick();
                    if (AdsManager.Instance != null)
                    {
                        AdsManager.Instance.ShowRewarded("fill_stars", () =>
                        {
                            OnFillStarsGranted();
                        });
                    }
                    else
                    {
                        OnFillStarsGranted();
                    }
                });
            }
            else
            {
                btnVictoryFillStars.gameObject.SetActive(false);
            }
        }

        // Initially hide/scale down all stars
        for (int i = 0; i < 3; i++)
        {
            imgVictoryStars[i].transform.localScale = Vector3.zero;
            imgVictoryStars[i].sprite = (i < earnedStars) ? sprStarBig : sprStarUnfilled;
        }

        yield return new WaitForSecondsRealtime(0.25f);

        for (int i = 0; i < 3; i++)
        {
            if (i < earnedStars)
            {
                // Pop animation with bouncy overshoot
                float elapsed = 0f;
                float dur = 0.24f;
                while (elapsed < dur)
                {
                    elapsed += Time.unscaledDeltaTime;
                    float t = elapsed / dur;
                    float scale = Mathf.Sin(t * Mathf.PI * 0.75f) * 1.35f;
                    imgVictoryStars[i].transform.localScale = Vector3.one * scale;
                    yield return null;
                }
                imgVictoryStars[i].transform.localScale = Vector3.one;
                yield return new WaitForSecondsRealtime(0.12f);
            }
            else
            {
                imgVictoryStars[i].transform.localScale = Vector3.one * 0.85f;
            }
        }
    }

    private void OnFillStarsGranted()
    {
        if (GridlockGame.Instance == null) return;
        GridlockGame.Instance.UpgradeCurrentLevelToThreeStars();
        if (btnVictoryFillStars != null)
            btnVictoryFillStars.gameObject.SetActive(false);
        StartCoroutine(AnimateUpgradeToThreeStars());
    }

    private IEnumerator AnimateUpgradeToThreeStars()
    {
        txtVictoryStats.text = "PERFECT 3-STAR VICTORY ACHIEVED! ⭐⭐⭐";

        for (int i = 0; i < 3; i++)
        {
            if (imgVictoryStars[i] != null)
            {
                imgVictoryStars[i].sprite = sprStarBig;
                float elapsed = 0f;
                float dur = 0.22f;
                while (elapsed < dur)
                {
                    elapsed += Time.unscaledDeltaTime;
                    float t = elapsed / dur;
                    float scale = Mathf.Sin(t * Mathf.PI * 0.75f) * 1.45f;
                    imgVictoryStars[i].transform.localScale = Vector3.one * scale;
                    yield return null;
                }
                imgVictoryStars[i].transform.localScale = Vector3.one;
                yield return new WaitForSecondsRealtime(0.10f);
            }
        }

        if (txtMainMenuStars != null && GridlockGame.Instance != null)
            txtMainMenuStars.text = $"{GridlockGame.Instance.TotalStars} STARS";
    }

    // ── 5. SETTINGS MODAL ───────────────────────────────────────────────
    private void BuildSettingsModal()
    {
        pnlSettingsModal = CreatePanel(canvas.transform, "Modal_Settings", null, new Color(0f, 0f, 0f, 0.75f),
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

        var card = CreatePanel(pnlSettingsModal.transform, "SettingsCard", null, new Color(0.93f, 0.95f, 0.98f, 1f),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(740f, 1000f), Vector2.zero);

        // Header Title
        CreateText(card.transform, "TitleText", "SETTINGS", 48, Color.black,
            TextAnchor.MiddleCenter, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(500f, 80f), new Vector2(0f, -40f));

        // Row 1: Music Slider (0 = OFF)
        float rowStartY = -150f;
        float rowH = 110f;
        float rowGap = 20f;

        var rowMusic = CreatePanel(card.transform, "Row_Music", null, new Color(0.99f, 0.99f, 1f, 1f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(640f, rowH), new Vector2(0f, rowStartY));

        CreateText(rowMusic.transform, "Lbl_Music", "MUSIC", 30, Color.black,
            TextAnchor.MiddleLeft, new Vector2(0f, 0.65f), new Vector2(0f, 0.65f), new Vector2(0f, 0.5f), new Vector2(200f, 40f), new Vector2(30f, 0f));

        sldSettingMusic = CreateSlider(rowMusic.transform, "Sld_Music",
            (GridlockGame.Instance != null && GridlockGame.Instance.BgmEnabled) ? GridlockGame.Instance.BgmVolume : 0f,
            val => {
                var g = GridlockGame.Instance;
                g.BgmVolume = val;
                g.BgmEnabled = val > 0.001f;
                g.RequestSaveSettings();
            },
            new Vector2(0.5f, 0.25f), new Vector2(0.5f, 0.25f), new Vector2(0.5f, 0.5f), new Vector2(580f, 32f), Vector2.zero);

        // Row 2: SFX Slider (0 = OFF)
        var rowSfx = CreatePanel(card.transform, "Row_SFX", null, new Color(0.99f, 0.99f, 1f, 1f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(640f, rowH), new Vector2(0f, rowStartY - (rowH + rowGap)));

        CreateText(rowSfx.transform, "Lbl_SFX", "SOUND EFFECTS", 30, Color.black,
            TextAnchor.MiddleLeft, new Vector2(0f, 0.65f), new Vector2(0f, 0.65f), new Vector2(0f, 0.5f), new Vector2(280f, 40f), new Vector2(30f, 0f));

        sldSettingSfx = CreateSlider(rowSfx.transform, "Sld_SFX",
            (GridlockGame.Instance != null && GridlockGame.Instance.SfxEnabled) ? GridlockGame.Instance.SfxVolume : 0f,
            val => {
                var g = GridlockGame.Instance;
                g.SfxVolume = val;
                g.SfxEnabled = val > 0.001f;
                g.RequestSaveSettings();
            },
            new Vector2(0.5f, 0.25f), new Vector2(0.5f, 0.25f), new Vector2(0.5f, 0.5f), new Vector2(580f, 32f), Vector2.zero);

        // Premium / No Ads row. PremiumManager owns the manual IAP flow, so
        // this runtime UI provides the single purchase entry point.
        var rowPremium = CreatePanel(card.transform, "Row_Premium", null, new Color(0.99f, 0.99f, 1f, 1f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(640f, 150f),
            new Vector2(0f, rowStartY - 2f * (rowH + rowGap)));

        CreateText(rowPremium.transform, "Lbl_Premium", "PREMIUM / NO ADS", 18, Color.black,
            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 0.5f),
            new Vector2(300f, 34f), new Vector2(30f, -34f));

        txtPremiumStatus = CreateText(rowPremium.transform, "Txt_PremiumStatus", "NOT PURCHASED", 14,
            new Color(0.25f, 0.30f, 0.38f), TextAnchor.MiddleLeft,
            new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 0.5f),
            new Vector2(330f, 34f), new Vector2(30f, -78f));
        SetReadableTextSize(txtPremiumStatus, 20, false);

        if (!PremiumManager.HasConfiguredPurchaseButton())
        {
            btnPremiumPurchase = CreateButton(rowPremium.transform, "Btn_PremiumPurchase", "REMOVE ADS", 16,
                sprBtnGreen, Color.white,
                () => PremiumManager.Instance?.PurchasePremium(),
                new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(180f, 54f), new Vector2(-120f, 34f));
            SetReadableTextSize(btnPremiumPurchase.GetComponentInChildren<Text>(), 20, true);
        }

        btnPremiumRestore = CreateButton(rowPremium.transform, "Btn_PremiumRestore", "RESTORE PURCHASES", 16,
            sprBtnBlue, Color.white,
            () => PremiumManager.Instance?.RestorePurchases(),
            new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(220f, 54f), new Vector2(-120f, -34f));
        SetReadableTextSize(btnPremiumRestore.GetComponentInChildren<Text>(), 20, true);

        // Preferences apply as the player changes them. One predictable exit
        // action is enough; there is no separate save/discard ambiguity.
        CreateButton(card.transform, "Btn_Done", "DONE", 32, sprBtnGreen, Color.white,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.RequestSaveSettings();
                GridlockGame.Instance.IsSettingsOpen = false;
            },
            new Vector2(0.5f, 0.10f), new Vector2(0.5f, 0.10f), new Vector2(0.5f, 0.5f), new Vector2(420f, 85f), Vector2.zero);
    }

    private void SyncSettingsValues()
    {
        if (GridlockGame.Instance == null) return;
        var g = GridlockGame.Instance;

        sldSettingMusic.value = g.BgmEnabled ? g.BgmVolume : 0f;
        sldSettingSfx.value = g.SfxEnabled ? g.SfxVolume : 0f;
    }

    private void RefreshPremiumUi()
    {
        bool isPremium = PremiumManager.IsPremium;
        bool showGameplayPromo = false;
        if (GridlockGame.Instance != null)
        {
            var game = GridlockGame.Instance;
            showGameplayPromo = !isPremium &&
                game.CurrentScreenMode == GridlockGame.ScreenMode.Playing &&
                !game.IsSolutionMode && !game.IsSettingsOpen;
        }

        // Premium is intentionally contextual: it only appears as a small
        // gameplay card, never on the lobby or above a modal/blocker.
        if (premiumPromoRoot != null)
            premiumPromoRoot.SetActive(showGameplayPromo);

        if (btnGameplayPremium != null)
        {
            btnGameplayPremium.gameObject.SetActive(!isPremium);
            SetButtonLabel(btnGameplayPremium, "REMOVE ADS");
        }

        if (premiumUiStateInitialized && lastPremiumUiState == isPremium)
        {
            SetButtonLabel(btnVictoryFillStars, isPremium ? "FILL TO 3 STARS" : "FILL TO 3 STARS (WATCH AD)");
            return;
        }

        premiumUiStateInitialized = true;
        lastPremiumUiState = isPremium;

        if (txtPremiumStatus != null)
            txtPremiumStatus.text = isPremium ? "OWNED" : "NO ADS + UNLIMITED HINTS";
        if (btnPremiumPurchase != null)
            btnPremiumPurchase.gameObject.SetActive(!isPremium);
        SetButtonLabel(btnMainPremium, isPremium ? "PREMIUM ✓" : "REMOVE ADS");
        SetButtonLabel(btnVictoryFillStars, isPremium ? "FILL TO 3 STARS" : "FILL TO 3 STARS (WATCH AD)");
    }

    private void BuildPremiumPromo()
    {
        // Contextual commerce belongs in gameplay, never on the lobby and
        // never as a blocking global overlay. Keep the movie artwork as the
        // visual hook, but leave the board and four bottom actions usable.
        premiumPromoRoot = CreatePanel(pnlHUD.transform, "GameplayPremiumPromo", null,
            new Color(0.025f, 0.045f, 0.085f, 0.97f),
            new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0.5f, 0.5f),
            new Vector2(420f, 126f), Vector2.zero);
        premiumPromoRoot.SetActive(false);

        CreateImage(premiumPromoRoot.transform, "MovieArt", sprPremiumPromo, Color.white,
            new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(92f, 92f), new Vector2(58f, 0f));

        CreateText(premiumPromoRoot.transform, "PromoTitle", "REMOVE ADS", 18, Color.white,
            TextAnchor.MiddleLeft, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(165f, 34f), new Vector2(112f, 24f));

        var promoSubtitle = CreateText(premiumPromoRoot.transform, "PromoSubtitle", "NO INTERRUPTIONS", 12,
            new Color(0.65f, 0.80f, 0.95f), TextAnchor.MiddleLeft,
            new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(165f, 26f), new Vector2(112f, -10f));
        SetReadableTextSize(promoSubtitle, 16, false);

        btnGameplayPremium = CreateButton(premiumPromoRoot.transform, "Btn_GameplayPremium", "REMOVE ADS", 16,
            sprBtnGreen, Color.white, OnPremiumPromoClicked,
            new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(132f, 50f), new Vector2(-66f, -22f));
        SetReadableTextSize(btnGameplayPremium.GetComponentInChildren<Text>(), 20, true);

        UpdateGameplayPremiumPromoLayout();
    }

    private void UpdateGameplayPremiumPromoLayout()
    {
        if (premiumPromoRoot == null)
            return;

        bool landscape = Screen.width > Screen.height;
        float width = landscape ? 480f : 420f;
        float height = landscape ? 118f : 126f;

        RectTransform rootRect = premiumPromoRoot.GetComponent<RectTransform>();
        rootRect.anchorMin = new Vector2(1f, 1f);
        rootRect.anchorMax = new Vector2(1f, 1f);
        rootRect.pivot = new Vector2(1f, 1f);
        rootRect.sizeDelta = new Vector2(width, height);
        rootRect.anchoredPosition = new Vector2(-18f, -(255f + 14f));
    }

    private void OnPremiumPromoClicked()
    {
        if (PremiumManager.IsPremium)
            return;

        PremiumManager.Instance?.PurchasePremium();
    }

    private void SetButtonLabel(Button button, string label)
    {
        if (button == null)
            return;

        Text text = button.GetComponentInChildren<Text>();
        if (text != null)
            text.text = label;
    }

    // ── 6. GARAGE SCREEN ────────────────────────────────────────────────
    private void BuildGarageModal()
    {
        // Full-screen garage layer. One consistent indoor showroom and the
        // currently selected car remain visible behind this readable UI.
        pnlGarageModal = CreatePanel(canvas.transform, "Screen_Garage", null, new Color(0.005f, 0.012f, 0.024f, 0.30f),
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

        CreateText(pnlGarageModal.transform, "GarageTitle", "THE GARAGE", 42, new Color(1.0f, 0.88f, 0.25f),
            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 0.5f),
            new Vector2(430f, 70f), new Vector2(260f, -48f));

        txtGarageStars = CreateText(pnlGarageModal.transform, "Txt_GarageStars", "0 / 3,000 STARS", 24,
            new Color(1.0f, 0.88f, 0.25f), TextAnchor.MiddleRight,
            new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0.5f),
            new Vector2(430f, 60f), new Vector2(-42f, -48f));
        AddTextStroke(txtGarageStars.gameObject, new Color(0.03f, 0.06f, 0.12f, 0.95f), new Vector2(3f, -3f));

        CreateButton(pnlGarageModal.transform, "Btn_GarageBack", "< BACK", 24, sprBtnYellow, Color.black,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.SetScreenMode(GridlockGame.ScreenMode.MainMenu);
            },
            new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0.5f, 0.5f),
            new Vector2(170f, 62f), new Vector2(118f, -48f));

        bool landscapeLayout = Screen.width > Screen.height;
        float garageArrowInset = landscapeLayout ? 145f : 65f;

        btnGaragePrevious = CreateButton(pnlGarageModal.transform, "Btn_GaragePrevious", "<", 40, sprBtnBlue, Color.white,
            () => GridlockGame.Instance.SetGarageCar(-1),
            new Vector2(0f, 0.58f), new Vector2(0f, 0.58f), new Vector2(0.5f, 0.5f),
            new Vector2(100f, 100f), new Vector2(garageArrowInset, 0f));

        btnGarageNext = CreateButton(pnlGarageModal.transform, "Btn_GarageNext", ">", 40, sprBtnBlue, Color.white,
            () => GridlockGame.Instance.SetGarageCar(1),
            new Vector2(1f, 0.58f), new Vector2(1f, 0.58f), new Vector2(0.5f, 0.5f),
            new Vector2(100f, 100f), new Vector2(-garageArrowInset, 0f));

        txtGarageCar = CreateText(pnlGarageModal.transform, "Txt_GarageCar", "CAR 1 / 6", 30,
            new Color(0.86f, 0.94f, 1.0f), TextAnchor.MiddleCenter,
            new Vector2(0.5f, 0.58f), new Vector2(0.5f, 0.58f), new Vector2(0.5f, 0.5f),
            new Vector2(520f, 86f), Vector2.zero);

        // Compact bottom carousel: show one current car at a time so the
        // authored biome remains the focus of the garage screen.
        var collectionRail = CreatePanel(pnlGarageModal.transform, "GarageCollectionRail", null,
            new Color(0.015f, 0.030f, 0.060f, 0.94f),
            new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, landscapeLayout ? 330f : 360f), Vector2.zero);

        CreateText(collectionRail.transform, "CollectionTitle", "CAR COLLECTION", 26,
            new Color(0.78f, 0.88f, 1.0f), TextAnchor.MiddleCenter,
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f),
            new Vector2(600f, 44f), new Vector2(0f, -28f));

        txtGarageSkinPage = CreateText(collectionRail.transform, "GarageSkinPage", "1 / 6", 22,
            new Color(0.60f, 0.72f, 0.86f), TextAnchor.MiddleCenter,
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f),
            new Vector2(160f, 34f), new Vector2(0f, -70f));

        var gridObj = new GameObject("Grid_Skins", typeof(RectTransform));
        gridObj.transform.SetParent(collectionRail.transform, false);
        gridGarageContainer = gridObj.transform;
        var rtGrid = gridObj.GetComponent<RectTransform>();
        rtGrid.anchorMin = new Vector2(0.5f, 0.35f);
        rtGrid.anchorMax = new Vector2(0.5f, 0.35f);
        rtGrid.sizeDelta = new Vector2(landscapeLayout ? 1120f : 900f, landscapeLayout ? 190f : 220f);
        rtGrid.anchoredPosition = new Vector2(0f, 0f);
    }

    private void UpdateGarageCarHeader(GridlockGame game)
    {
        if (game == null)
            return;

        if (txtGarageCar != null)
            txtGarageCar.text = $"CAR {game.GarageCarIndex + 1} / {game.GarageCarCount}";

        if (btnGaragePrevious != null)
            btnGaragePrevious.interactable = true;
        if (btnGarageNext != null)
            btnGarageNext.interactable = true;
    }

    private void PopulateGarageGrid()
    {
        if (GridlockGame.Instance == null || gridGarageContainer == null) return;
        var game = GridlockGame.Instance;

        foreach (Transform child in gridGarageContainer)
            Destroy(child.gameObject);

        var skins = game.HeroSkins;
        int totalStars = game.TotalStars;

        if (skins == null || skins.Count == 0)
            return;

        currentGarageSkinIndex = Mathf.Clamp(currentGarageSkinIndex, 0, skins.Count - 1);
        if (txtGarageSkinPage != null)
            txtGarageSkinPage.text = $"{currentGarageSkinIndex + 1} / {skins.Count}";

        var skin = skins[currentGarageSkinIndex];
        bool landscapeLayout = Screen.width > Screen.height;
        float cW = landscapeLayout ? 1120f : 900f;
        float cH = landscapeLayout ? 190f : 220f;
        RectTransform garageGridRect = gridGarageContainer.GetComponent<RectTransform>();
        garageGridRect.sizeDelta = new Vector2(cW, cH);

        var skinCard = CreatePanel(gridGarageContainer, $"Skin_{skin.id}", null, new Color(0.07f, 0.105f, 0.16f, 1f),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(cW, cH), Vector2.zero);

        CreatePanel(skinCard.transform, "ColorSwatch", null, skin.primaryColor,
            new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0.5f, 0.5f),
            new Vector2(52f, 52f), new Vector2(34f, -42f));

        CreateText(skinCard.transform, "SkinName", skin.name, landscapeLayout ? 38 : 30, Color.white,
            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 0.5f),
            new Vector2(landscapeLayout ? 650f : 440f, 52f), new Vector2(106f, -42f));

        CreateText(skinCard.transform, "SkinDesc", skin.description, landscapeLayout ? 20 : 16, new Color(0.7f, 0.8f, 0.9f),
            TextAnchor.MiddleLeft, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(landscapeLayout ? 720f : 480f, 56f), new Vector2(34f, -54f));

        bool isEquipped = skin.id == game.SelectedSkinId;
        bool isUnlocked = totalStars >= skin.requiredStars;
        float statusW = landscapeLayout ? 300f : 240f;
        float statusOffset = -(statusW * 0.5f + 40f);

        if (isEquipped)
        {
            var status = CreateButton(skinCard.transform, "Btn_Status", "EQUIPPED", 30, sprBtnGreen, Color.white,
                null, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(statusW, 52f), new Vector2(statusOffset, 8f));
            status.interactable = false;
        }
        else if (isUnlocked)
        {
            string targetSkinId = skin.id;
            CreateButton(skinCard.transform, "Btn_Equip", "EQUIP", 30, sprBtnGreen, Color.white,
                () => {
                    GridlockGame.Instance.RequestEquipSkin(targetSkinId);
                    PopulateGarageGrid();
                },
                new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(statusW, 52f), new Vector2(statusOffset, 8f));
        }
        else
        {
            var status = CreateButton(skinCard.transform, "Btn_Status", "NOT UNLOCKED", 25, sprBtnBlue, Color.white,
                null, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(statusW, 52f), new Vector2(-190f, 8f));
            status.interactable = false;

            var unlockRequirement = CreateText(skinCard.transform, "UnlockRequirement", $"{skin.requiredStars} STARS REQUIRED", 16,
                new Color(0.60f, 0.65f, 0.75f), TextAnchor.MiddleCenter,
                new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(statusW, 26f), new Vector2(statusOffset, -50f));
            SetReadableTextSize(unlockRequirement, 18, false);
        }
    }

    // ── 7. SOLUTION HUD PANEL ───────────────────────────────────────────
    private void BuildSolutionHUD()
    {
        pnlSolutionHUD = new GameObject("Panel_SolutionHUD", typeof(RectTransform));
        pnlSolutionHUD.transform.SetParent(canvas.transform, false);
        var rt = pnlSolutionHUD.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.sizeDelta = Vector2.zero;

        // Top Solution Step Bar
        var topBar = CreatePanel(pnlSolutionHUD.transform, "SolutionTopBar", null, new Color(0.01f, 0.015f, 0.025f, 0.96f),
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 140f), Vector2.zero);

        txtSolutionStepTitle = CreateText(topBar.transform, "Txt_SolutionStep", "SOLUTION MODE: STEP 0 / 0", 36, new Color(1.0f, 0.88f, 0.25f),
            TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

        CreateButton(topBar.transform, "Btn_ExitSolution", "< EXIT", 24, sprBtnYellow, Color.black,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.RequestExitSolution();
            },
            new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(190f, 72f), new Vector2(130f, 0f));

        // Bottom Navigation Bar
        var btmBar = CreatePanel(pnlSolutionHUD.transform, "SolutionBtmBar", null, new Color(0.01f, 0.015f, 0.025f, 0.96f),
            new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 175f), Vector2.zero);

        float bW = 230f;
        float bH = 100f;

        CreateButton(btmBar.transform, "Btn_SolPrev", "< PREV", 28, sprBtnBlue, Color.white,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.SolutionStepBackward();
            },
            new Vector2(0.18f, 0.5f), new Vector2(0.18f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(bW, bH), Vector2.zero);

        var btnPlay = CreateButton(btmBar.transform, "Btn_SolPlay", "AUTO PLAY", 26, sprBtnGreen, Color.white,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.SolutionTogglePlay();
            },
            new Vector2(0.50f, 0.5f), new Vector2(0.50f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(bW, bH), Vector2.zero);
        txtSolutionPlayPause = btnPlay.GetComponentInChildren<Text>();

        CreateButton(btmBar.transform, "Btn_SolNext", "NEXT >", 28, sprBtnBlue, Color.white,
            () => {
                GridlockGame.Instance.PlayAudioClick();
                GridlockGame.Instance.SolutionStepForward();
            },
            new Vector2(0.82f, 0.5f), new Vector2(0.82f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(bW, bH), Vector2.zero);

    }

    // ── 8. TUTORIAL PANEL ───────────────────────────────────────────────
    private void BuildTutorialPanel()
    {
        pnlTutorial = new GameObject("Panel_Tutorial", typeof(RectTransform));
        pnlTutorial.transform.SetParent(canvas.transform, false);
        var rt = pnlTutorial.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.sizeDelta = Vector2.zero;

        var tipCard = CreatePanel(pnlTutorial.transform, "TipCard", sprCardBg, new Color(0.08f, 0.12f, 0.18f, 0.98f),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f), new Vector2(760f, 250f), Vector2.zero);
        tutorialCardRect = tipCard.GetComponent<RectTransform>();

        txtTutorialMessage = CreateText(tipCard.transform, "Txt_Tip", "Swipe cars to clear the exit route!", 22, Color.white,
            TextAnchor.MiddleCenter, new Vector2(0.08f, 0.43f), new Vector2(0.92f, 0.90f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
        SetReadableTextSize(txtTutorialMessage, 30, false);
        AddDropShadow(txtTutorialMessage.gameObject, new Color(0f, 0f, 0f, 0.75f), new Vector2(2f, -2f));

        var btnDismiss = CreateButton(tipCard.transform, "Btn_DismissTutorial", "GOT IT", 22, sprBtnGreen, Color.white,
            () => {
                GridlockGame.Instance.RequestDismissTutorial();
                pnlTutorial.SetActive(false);
            },
            new Vector2(0.5f, 0.14f), new Vector2(0.5f, 0.14f), new Vector2(0.5f, 0.5f), new Vector2(260f, 58f), Vector2.zero);
        SetReadableTextSize(btnDismiss.GetComponentInChildren<Text>(), 24, true);

        UpdateTutorialLayoutForOrientation();
    }

    private void UpdateTutorialLayoutForOrientation()
    {
        if (tutorialCardRect == null)
            return;

        bool landscape = Screen.width > Screen.height;
        if (tutorialLayoutInitialized && landscape == lastTutorialLandscape)
            return;

        tutorialLayoutInitialized = true;
        lastTutorialLandscape = landscape;

        float bottomBarHeight = landscape ? 175f : 300f;
        float cardWidth = landscape ? 900f : 760f;
        float cardHeight = landscape ? 220f : 250f;

        tutorialCardRect.anchorMin = new Vector2(0.5f, 0f);
        tutorialCardRect.anchorMax = new Vector2(0.5f, 0f);
        tutorialCardRect.pivot = new Vector2(0.5f, 0.5f);
        tutorialCardRect.sizeDelta = new Vector2(cardWidth, cardHeight);
        tutorialCardRect.anchoredPosition = new Vector2(0f, bottomBarHeight + cardHeight * 0.5f + 24f);
    }

    private void UpdateTutorialTipContent(int tip)
    {
        if (txtTutorialMessage == null) return;
        switch (tip)
        {
            case 1:
                txtTutorialMessage.text = "Follow the glowing arrow and swipe the highlighted vehicle\nalong its track to clear the exit gate for the Red Car!";
                break;
            case 2:
                txtTutorialMessage.text = "Follow the glowing arrow. Horizontal cars slide Left & Right;\nvertical trucks slide Up & Down!";
                break;
            case 3:
                txtTutorialMessage.text = "Follow the glowing arrow for the next move, then plan ahead\nto minimize your moves and achieve a 3-Star perfect score!";
                break;
            default:
                txtTutorialMessage.text = "Follow the glowing arrow to clear the route to the exit gate!";
                break;
        }
    }

    // ── UI GENERATION HELPERS ───────────────────────────────────────────
    private GameObject CreatePanel(Transform parent, string name, Sprite bg, Color color,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 sizeDelta, Vector2 anchoredPos)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.pivot = pivot;
        rt.sizeDelta = sizeDelta;
        rt.anchoredPosition = anchoredPos;

        var img = go.GetComponent<Image>();
        img.sprite = bg;
        img.color = color;
        img.type = (bg != null) ? Image.Type.Simple : Image.Type.Simple;
        return go;
    }

    private Image CreateImage(Transform parent, string name, Sprite sprite, Color color,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 sizeDelta, Vector2 anchoredPos)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.pivot = pivot;
        rt.sizeDelta = sizeDelta;
        rt.anchoredPosition = anchoredPos;

        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        img.preserveAspect = true;
        return img;
    }

    private Text CreateText(Transform parent, string name, string content, int fontSize, Color color,
        TextAnchor align, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 sizeDelta, Vector2 anchoredPos)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.pivot = pivot;
        rt.sizeDelta = sizeDelta;
        rt.anchoredPosition = anchoredPos;

        var txt = go.GetComponent<Text>();
        bool bodyText = fontSize <= BodyTextCutoff;
        txt.font = bodyText ? readableFont : uiFont;
        txt.fontSize = Mathf.Max(24, Mathf.RoundToInt(fontSize * (bodyText ? BodyTextScale : DisplayTextScale)));
        txt.fontStyle = bodyText ? FontStyle.Bold : FontStyle.Normal;
        txt.text = content;
        txt.color = color;
        txt.alignment = align;
        txt.lineSpacing = 1.05f;
        txt.horizontalOverflow = HorizontalWrapMode.Wrap;
        txt.verticalOverflow = VerticalWrapMode.Overflow;
        return txt;
    }

    private Button CreateButton(Transform parent, string name, string label, int fontSize, Sprite bg, Color textColor,
        Action onClick, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 sizeDelta, Vector2 anchoredPos)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.pivot = pivot;
        rt.sizeDelta = sizeDelta;
        rt.anchoredPosition = anchoredPos;

        var img = go.GetComponent<Image>();
        img.sprite = bg;
        img.type = Image.Type.Simple;

        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;
        if (onClick != null)
            btn.onClick.AddListener(() => onClick());

        if (!string.IsNullOrEmpty(label))
        {
            var txt = CreateText(go.transform, "Label", label, fontSize, textColor, TextAnchor.MiddleCenter,
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            AddDropShadow(txt.gameObject, new Color(0, 0, 0, 0.65f), new Vector2(2f, -2f));
        }

        return btn;
    }

    private Button CreateIconButton(Transform parent, string name, Sprite icon, Sprite bg, Action onClick,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 sizeDelta, Vector2 anchoredPos)
    {
        var btn = CreateButton(parent, name, "", 0, bg, Color.white, onClick, anchorMin, anchorMax, pivot, sizeDelta, anchoredPos);
        if (icon != null)
        {
            CreateImage(btn.transform, "Icon", icon, Color.white,
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), new Vector2(-22f, -22f), Vector2.zero);
        }
        return btn;
    }

    private Slider CreateSlider(Transform parent, string name, float initialVal, Action<float> onValueChanged,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 sizeDelta, Vector2 anchoredPos)
    {
        var sliderGo = new GameObject(name, typeof(RectTransform), typeof(Slider));
        sliderGo.transform.SetParent(parent, false);
        var rtSlider = sliderGo.GetComponent<RectTransform>();
        rtSlider.anchorMin = anchorMin;
        rtSlider.anchorMax = anchorMax;
        rtSlider.pivot = pivot;
        rtSlider.sizeDelta = sizeDelta;
        rtSlider.anchoredPosition = anchoredPos;

        var slider = sliderGo.GetComponent<Slider>();
        slider.minValue = 0f;
        slider.maxValue = 1f;
        slider.value = initialVal;

        // Runtime-only solid bar. Do not use the imported slider sprites here:
        // they contain decorative framing that does not fit this settings panel.
        // Keep the interaction surface transparent; a visible grey track makes
        // the ends of the settings bar look like stray blocks.
        var bgObj = CreateImage(sliderGo.transform, "Background", null, Color.clear,
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
        bgObj.preserveAspect = false;

        // Fill Area
        var fillArea = new GameObject("Fill Area", typeof(RectTransform));
        fillArea.transform.SetParent(sliderGo.transform, false);
        var rtFillArea = fillArea.GetComponent<RectTransform>();
        rtFillArea.anchorMin = Vector2.zero;
        rtFillArea.anchorMax = Vector2.one;
        rtFillArea.sizeDelta = Vector2.zero;

        var fillImg = CreateImage(fillArea.transform, "Fill", null, new Color(0.10f, 0.72f, 0.42f, 1f),
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
        fillImg.preserveAspect = false;
        slider.fillRect = fillImg.GetComponent<RectTransform>();

        // Handle Area
        var handleArea = new GameObject("Handle Slide Area", typeof(RectTransform));
        handleArea.transform.SetParent(sliderGo.transform, false);
        var rtHandleArea = handleArea.GetComponent<RectTransform>();
        rtHandleArea.anchorMin = Vector2.zero;
        rtHandleArea.anchorMax = Vector2.one;
        rtHandleArea.sizeDelta = Vector2.zero;

        var handleImg = CreateImage(handleArea.transform, "Handle", null, new Color(0.98f, 0.78f, 0.18f, 1f),
            new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(40f, 40f), Vector2.zero);
        handleImg.preserveAspect = false;
        handleImg.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.35f);
        slider.handleRect = handleImg.GetComponent<RectTransform>();
        slider.targetGraphic = handleImg;

        if (onValueChanged != null)
            slider.onValueChanged.AddListener(val => onValueChanged(val));

        return slider;
    }

    private void AddDropShadow(GameObject target, Color shadowColor, Vector2 distance)
    {
        var shadow = target.AddComponent<Shadow>();
        shadow.effectColor = shadowColor;
        shadow.effectDistance = distance;
    }

    private void AddTextStroke(GameObject target, Color strokeColor, Vector2 distance)
    {
        var outline = target.GetComponent<Outline>();
        if (outline == null)
            outline = target.AddComponent<Outline>();

        outline.effectColor = strokeColor;
        outline.effectDistance = distance;
        outline.useGraphicAlpha = true;
    }

    private void SetReadableTextSize(Text text, int size, bool bold)
    {
        if (text == null)
            return;

        text.font = readableFont != null ? readableFont : uiFont;
        text.fontSize = size;
        text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        text.lineSpacing = 1.0f;
    }
}
