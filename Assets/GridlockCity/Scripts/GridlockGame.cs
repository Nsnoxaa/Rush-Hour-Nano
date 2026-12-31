using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using UnityEngine.EventSystems;

// GRIDLOCK CITY
// Dataset-backed 3D sliding traffic puzzle.
// Attach this one MonoBehaviour to a GameObject named "Game".
// The curated 1,000-board campaign is loaded from Resources/campaign1000.txt.
// Everything visual is created from code at runtime; no prefabs or art assets are required.
public sealed class GridlockGame : MonoBehaviour
{
    private const int BoardSize = 6;
    private const float CellSize = 1.55f;
    private const float VehicleY = 0.365f;

    private const string SaveUnlocked = "GridlockCity.Unlocked";
    private const string SaveCurrent = "GridlockCity.Current";
    private const string SaveCompletedPrefix = "GridlockCity.Completed.";
    private const string SaveBestPrefix = "GridlockCity.Best.";
    private const string SaveStarsPrefix = "GridlockCity.Stars.";
    private const string SaveTutorialFlowVersion = "GridlockCity.TutorialFlowVersion";

    public enum ScreenMode
    {
        MainMenu,
        LevelSelect,
        Playing,
        Won,
        DatasetMissing,
        Garage
    }

    private enum Axis
    {
        Horizontal,
        Vertical
    }

    private sealed class DatasetLevel
    {
        public int sourceIndex;
        public int optimalMoves;
        public int stateCount;
        public string board;
    }

    private sealed class VehicleDefinition
    {
        public char id;
        public Axis axis;
        public int lane;
        public int start;
        public int length;
        public bool target;
        public Color color;
    }

    private sealed class VehicleRuntime
    {
        public VehicleDefinition definition;
        public int start;
        public GameObject root;
        public BoxCollider hitbox;
        public Material bodyMaterial;
        public Transform bodyVisual;
        public readonly List<Transform> wheels = new List<Transform>();
        public float prevStart;
        public float bodyPitch;
        public float pitchVelocity;
    }

    public sealed class HeroSkinDefinition
    {
        public string id;
        public string name;
        public int requiredStars;
        public Color primaryColor;
        public Color accentColor;
        public Color emissiveColor;
        public float emissiveIntensity;
        public bool hasTaxiSign;
        public bool hasPoliceBeacon;
        public bool hasStripes;
        public string description;
    }

    private sealed class ConfettiParticle
    {
        public GameObject go;
        public Vector3 velocity;
        public Vector3 angularVelocity;
        public float lifetime;
        public float age;
    }

    private sealed class DustParticle
    {
        public GameObject go;
        public Vector3 velocity;
        public float lifetime;
        public float age;
        public Vector3 baseScale;
    }

    private sealed class SkidMarkDecal
    {
        public GameObject go;
        public float age;
        public float lifetime;
        public Material mat;
        public Color baseColor;
    }

    private sealed class ParsedPuzzle
    {
        public DatasetLevel dataset;
        public readonly List<VehicleDefinition> vehicles = new List<VehicleDefinition>();
        public readonly List<Vector2Int> walls = new List<Vector2Int>();
        public int targetRow;
    }

    private sealed class BoardSnapshot
    {
        public int[] starts;
        public int moveCount;
    }

    private struct SolverMove
    {
        public int vehicle;
        public int destination;

        public SolverMove(int vehicle, int destination)
        {
            this.vehicle = vehicle;
            this.destination = destination;
        }
    }

    private sealed class SolutionStep
    {
        public int vehicle;
        public int from;
        public int destination;

        public SolutionStep(int vehicle, int from, int destination)
        {
            this.vehicle = vehicle;
            this.from = from;
            this.destination = destination;
        }
    }

    private struct Theme
    {
        public string name;
        public Color asphalt;
        public Color ground;
        public Color curb;
        public Color accent;
        public Color sky;
        public Color building;
        public Color sunColor;
        public float sunIntensity;

        public Theme(string name, Color asphalt, Color ground, Color curb, Color accent, Color sky, Color building, Color sunColor, float sunIntensity = 1.25f)
        {
            this.name = name;
            this.asphalt = asphalt;
            this.ground = ground;
            this.curb = curb;
            this.accent = accent;
            this.sky = sky;
            this.building = building;
            this.sunColor = sunColor;
            this.sunIntensity = sunIntensity;
        }
    }

    private readonly List<DatasetLevel> levels = new List<DatasetLevel>();
    private readonly List<VehicleRuntime> vehicles = new List<VehicleRuntime>();
    private readonly Dictionary<Collider, VehicleRuntime> vehicleByCollider =
        new Dictionary<Collider, VehicleRuntime>();
    private readonly Dictionary<string, GameObject> packPrefabCache =
        new Dictionary<string, GameObject>();
    private readonly Stack<BoardSnapshot> undoStack = new Stack<BoardSnapshot>();

    private ParsedPuzzle puzzle;
    private Transform generatedRoot;
    private Camera gameCamera;
    private Light sun;
    private AudioSource audioSource;
    private AudioSource bgmSource;
    private AudioSource menuBgmSource;
    private AudioSource gameBgmSource;
    private AudioSource voiceSource;
    private int lastPlayingBiome = -1;
    private readonly Dictionary<string, AudioClip> announcerClipCache = new Dictionary<string, AudioClip>();

    // Optional custom audio slots (empty by default = complete silence)
    public AudioClip customMoveClip;
    public AudioClip customWinClip;
    public AudioClip customUiClip;
    public AudioClip customBumpClip;
    public AudioClip customGateOpenClip;
    public AudioClip customStarChimeClip;
    public AudioClip customBgmClip;
    public AudioClip customBlockedClip;
    private AudioClip fireworksClip;

    // Dynamic Camera Orbit, Zoom & Screen Shake
    private Vector3 cameraPivot = new Vector3(0.3f, 0f, 0.2f);
    private float cameraDistance = 16.90f;
    private float cameraYaw = -41.1f;
    private float cameraPitch = 42.42f;
    private float targetDistance = 16.90f;
    private float targetYaw = -41.1f;
    private float targetPitch = 42.42f;
    private const float defaultDistance = 16.90f;
    private const float defaultYaw = -41.1f;
    private const float defaultPitch = 42.42f;
    private float cameraShakeAmount;
    private Vector2 lastMousePos;
    private bool isOrbitingCamera;

    // The board is framed against the usable gameplay rectangle, not the
    // entire device width. This keeps spatial puzzles legible on both narrow
    // phones and wide tablets/landscape viewports.
    private Rect gameplayViewportPixels;
    private int lastViewportWidth = -1;
    private int lastViewportHeight = -1;
    private ScreenMode lastCameraLayoutMode = (ScreenMode)(-1);
    private float boardFitDistance = defaultDistance;

    // Exit Toll Barrier & Celebration VFX
    private Transform exitGateArm;
    private readonly List<ConfettiParticle> activeConfetti = new List<ConfettiParticle>();
    private readonly List<DustParticle> activeDust = new List<DustParticle>();
    private readonly List<SkidMarkDecal> activeSkids = new List<SkidMarkDecal>();
    private float lastDustDragPos;
    private float winTimer;
    private int winStarsRevealed;
    private bool hasTriggeredBumpThisDrag;

    // Garage & Skins Meta-Progression
    private readonly List<HeroSkinDefinition> heroSkins = new List<HeroSkinDefinition>();
    private string selectedSkinId = "classic_red";
    private Material policeRedMat;
    private Material policeBlueMat;

    // Garage showroom preview. The board stays intact but is hidden while the
    // player is browsing skins, so the garage can use a dedicated camera view.
    private Transform garagePreviewRoot;
    private Transform garageEnvironmentRoot;
    private VehicleRuntime garagePreviewVehicle;
    private bool garagePreviewActive;
    private int garagePreviewSkinIndex;
    private float garageCarRotation;
    private Vector3 garageSavedCameraPosition;
    private Quaternion garageSavedCameraRotation;
    private float garageSavedFieldOfView;
    private Rect garageSavedCameraRect;
    private Color garageSavedBackgroundColor;
    private CameraClearFlags garageSavedCameraClearFlags;
    private Vector3 garageSavedCameraPivot;
    private float garageSavedCameraDistance;
    private float garageSavedCameraYaw;
    private float garageSavedCameraPitch;
    private float garageSavedTargetDistance;
    private float garageSavedTargetYaw;
    private float garageSavedTargetPitch;
    private Color garageSavedAmbientLight;
    private float garageSavedAmbientIntensity;
    private Color garageSavedSunColor;
    private float garageSavedSunIntensity;
    private Quaternion garageSavedSunRotation;

    // Tutorial System
    private int  activeTutorialTip = 0;   // 1/2/3 = tip showing, 0 = none
    private bool tutorialDone      = false;
    private bool tutorialGuideBuilding = false;
    private int tutorialGuideStepIndex;
    private readonly List<SolutionStep> tutorialGuideSteps = new List<SolutionStep>();
    private float tutorialShowTime = 0f;
    private GameObject tutorialArrowRoot;
    private Vector3 tutArrowBasePosition;
    private Vector3 tutArrowDirection;

    // Daily Commute Challenge
    private bool isDailyMode;
    private string dailyDateString = "";
    private int dailyTargetLevel = 1;

    private ScreenMode screenMode;
    private int currentLevel = 1;
    private int unlockedLevel = 1;
    private int moveCount;
    private int levelSelectPage;
    private bool inputEnabled = true;
    private bool datasetReady;

    // Drag state
    private VehicleRuntime selected;
    private BoardSnapshot dragSnapshot;
    private Vector3 dragWorldStart;
    private int dragStart;
    private float dragPosition;
    private int dragMin;
    private int dragMax;

    // Click/tap selection fallback. This remains selected even when a drag is not active,
    // giving the player a clear way to move via keyboard or HUD arrows.
    private VehicleRuntime focusedVehicle;

    // Hint state
    private string transientMessage = "";
    private float transientUntil;

    // Solution Mode state ("Show Not Tell" visual solver)
    private bool isSolutionMode;
    private bool isAutoPlaying;
    private bool isStepAnimating;
    private int solutionStepIndex;
    private Coroutine autoPlayCoroutine;
    private GameObject solutionArrowRoot;
    private GameObject destinationPad;

    // Hint Lightbulb State (Only shown over the specific target car when HINT is clicked)
    private GameObject hintLightbulbRoot;
    private Light hintPointLight;
    private int hintVehicleIndex = -1;
    private Coroutine hintCoroutine;
    private bool hintRequestPending;
    private int hintRequestToken;
    private Vector3 arrowBasePosition;
    private Vector3 arrowDirection;

    private bool solutionCalculating;
    private Coroutine solutionCoroutine;
    private readonly List<SolutionStep> solutionSteps = new List<SolutionStep>();
    private byte[] solutionBasisStarts;
    private int solutionEntryMoveCount;
    private int[] solutionEntryStarts;
    private bool hasSolutionEntryState;
    private readonly bool[,] solverOccupied = new bool[BoardSize, BoardSize];

    // Runtime materials
    private Material roadMaterial;
    private Material groundMaterial;
    private Material curbMaterial;
    private Material lineMaterial;
    private Material accentMaterial;
    private Material wallMaterial;

    // GUI
    private GUIStyle titleStyle;
    private GUIStyle headingStyle;
    private GUIStyle bodyStyle;
    private GUIStyle smallStyle;
    private GUIStyle buttonStyle;
    private GUIStyle dangerButtonStyle;
    private GUIStyle panelStyle;
    private GUIStyle chipStyle;
    private Texture2D panelTexture;
    private Texture2D buttonTexture;
    private Texture2D buttonHoverTexture;
    private Texture2D dangerTexture;
    private Texture2D chipTexture;
    private Texture2D arrowButtonTexture;
    private Texture2D accentButtonTexture;
    private Texture2D accentButtonHoverTexture;
    private Texture2D solutionBarTexture;
    private Texture2D solutionBarBgTexture;
    private Texture2D packStarFilled;
    private Texture2D packStarUnfill;
    private Texture2D packStarBig;
    private Texture2D packMenuIcon;
    private Texture2D packBackIcon;
    private Texture2D packRedoIcon;
    private Texture2D packSettingsIcon;
    private Texture2D packTitleBg;
    private Texture2D packHeaderBg;
    private Texture2D packPurpleBg;
    private Texture2D packSquareGreen;
    private Texture2D packSquareBlue;
    private Texture2D packProgressGreen;
    private Texture2D packTrophy;
    private Texture2D packCloseIcon;
    private Texture2D packToggleOn;
    private Texture2D packToggleOff;
    private Texture2D packProgressBlue;
    private Texture2D packSliderThumb;
    private bool sfxEnabled = true;
    private float sfxVolume = 1.0f;
    private bool bgmEnabled = true;
    private float bgmVolume = 0.85f;
    private bool isSettingsOpen = false;
    private GUIStyle squareButtonStyle;
    private GUIStyle squareGreenButtonStyle;
    private GUIStyle squareBlueButtonStyle;
    private GUIStyle levelLockedStyle;
    private Font customPackFont;
    private GUIStyle arrowButtonStyle;
    private GUIStyle accentButtonStyle;
    private GUIStyle levelButtonStyle;
    private GUIStyle hudBarStyle;
    private GUIStyle hudInfoStyle;
    private GUIStyle hudMessageStyle;
    private GUIStyle hudStepStyle;
    private Texture2D hudBarTexture;
    private Texture2D modalBackdropTexture;
    private float uiScale = 1f;
    private int guiWidth = -1;
    private int guiHeight = -1;

    public static GridlockGame Instance { get; private set; }

    [Header("UI System")]
    [Tooltip("If true, modern Unity Canvas (uGUI) will be instantiated and OnGUI disabled.")]
    public bool useCanvasUI = true;

    private void Awake()
    {
        Instance = this;
        Application.targetFrameRate = 60;
        Screen.sleepTimeout = SleepTimeout.NeverSleep;

        SetupSceneInfrastructure();
        SetupAudio();
        SetupSkins();

        if (useCanvasUI && GetComponent<GridlockCanvasUI>() == null)
        {
            gameObject.AddComponent<GridlockCanvasUI>();
        }

        datasetReady = LoadDataset();

        if (!datasetReady)
        {
            screenMode = ScreenMode.DatasetMissing;
            return;
        }

        // Progressive unlock: beat a level to unlock the next.
        int savedUnlocked = PlayerPrefs.GetInt(SaveUnlocked, 1);
        int completedCount = CountCompleted();
        // Safety clamp: if unlockedLevel exceeds real completed count + 1 in early game
        if (savedUnlocked > completedCount + 1 && completedCount < 10)
        {
            savedUnlocked = Mathf.Max(1, completedCount + 1);
            PlayerPrefs.SetInt(SaveUnlocked, savedUnlocked);
            PlayerPrefs.Save();
        }
        unlockedLevel = Mathf.Clamp(savedUnlocked, 1, levels.Count);
        currentLevel = Mathf.Clamp(PlayerPrefs.GetInt(SaveCurrent, 1), 1, unlockedLevel);

        tutorialDone = PlayerPrefs.GetInt("GridlockCity.TutorialDone", 0) == 1;

        // Migrate players from the old arrow tutorial to the free solution
        // walkthrough once, even if the old tutorial flags were already set.
        if (PlayerPrefs.GetInt(SaveTutorialFlowVersion, 0) < 2)
        {
            tutorialDone = false;
            PlayerPrefs.DeleteKey("GridlockCity.TutorialSeen.1");
            PlayerPrefs.DeleteKey("GridlockCity.TutorialSeen.2");
            PlayerPrefs.DeleteKey("GridlockCity.TutorialSeen.3");
            PlayerPrefs.SetInt(SaveTutorialFlowVersion, 2);
            PlayerPrefs.Save();
        }

        // First-time player onboarding: jump straight into Level 1 with tutorial!
        if (!tutorialDone && completedCount == 0 && unlockedLevel == 1)
        {
            LoadLevel(1, true);
        }
        else
        {
            LoadLevel(currentLevel, false);
            screenMode = ScreenMode.MainMenu;
        }
    }

    private void OnApplicationPause(bool pauseStatus)
    {
        AudioListener.pause = pauseStatus;
        if (pauseStatus)
        {
            PlayerPrefs.Save();
        }
    }

    private void OnApplicationQuit()
    {
        PlayerPrefs.Save();
    }

    private void Update()
    {
        HandleGlobalBackNavigation();
        UpdateGameplayViewportAndCameraFit();
        HandleCameraControls();
        UpdateConfetti();
        UpdateDustAndSkids();

        // Turn the displayed car slowly on a full 360-degree showroom loop.
        // Use unscaled time so the animation remains smooth while the garage
        // UI is open and never depends on puzzle gameplay time.
        if (garagePreviewActive && garagePreviewVehicle != null &&
            garagePreviewVehicle.root != null)
        {
            garageCarRotation = (garageCarRotation + 22f * Time.unscaledDeltaTime) % 360f;
            garagePreviewVehicle.root.transform.localRotation =
                Quaternion.Euler(0f, -24f + garageCarRotation, 0f);
        }

        // Smoothly damp vehicle chassis pitch back to resting level
        for (int i = 0; i < vehicles.Count; i++)
        {
            VehicleRuntime v = vehicles[i];
            if (v != null && v.bodyVisual != null)
            {
                v.bodyPitch = Mathf.SmoothDamp(v.bodyPitch, 0f, ref v.pitchVelocity, 0.14f);
                v.bodyVisual.localRotation = Quaternion.Euler(0f, 0f, v.bodyPitch);
            }
        }

        // Active emergency vehicle beacon strobe
        if (policeRedMat != null && policeBlueMat != null)
        {
            bool flash = (Mathf.FloorToInt(Time.time * 7f) % 2 == 0);
            policeRedMat.SetColor("_EmissionColor", flash ? new Color(1f, 0.05f, 0.05f) * 3.5f : new Color(0.18f, 0.01f, 0.01f));
            policeBlueMat.SetColor("_EmissionColor", !flash ? new Color(0.05f, 0.4f, 1f) * 3.5f : new Color(0.01f, 0.05f, 0.2f));
        }

        if (screenMode == ScreenMode.Playing)
        {
            if (isSolutionMode)
            {
                if (!tutorialGuideBuilding)
                    UpdateSolutionMode();
            }
            else if (inputEnabled && !isSettingsOpen)
            {
                HandlePointer();
                HandleKeyboardMovement();
                UpdateTutorialGuideVisuals();
            }

            UpdateHintVisuals();
        }

        if (!string.IsNullOrEmpty(transientMessage) && Time.unscaledTime > transientUntil)
            transientMessage = "";

        SyncBgmState();
    }

    // --------------------------------------------------------------------
    // DATASET
    // --------------------------------------------------------------------

    private bool LoadDataset()
    {
        TextAsset asset = Resources.Load<TextAsset>("campaign1000");

        if (asset == null)
        {
            Debug.LogError(
                "Gridlock City: Resources/campaign1000.txt is missing. " +
                "Use Tools > Gridlock City > Build / Repair 1,000-Level Campaign in the Unity Editor."
            );
            return false;
        }

        levels.Clear();
        string[] lines = asset.text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0)
                continue;

            string[] parts = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3)
                continue;

            int moves;
            int states;
            if (!int.TryParse(parts[0], out moves))
                continue;
            if (!int.TryParse(parts[2], out states))
                continue;

            string board = parts[1].Trim();
            if (board.Length != 36)
                continue;

            DatasetLevel level = new DatasetLevel();
            level.sourceIndex = i + 1;
            level.optimalMoves = moves;
            level.board = board;
            level.stateCount = states;
            levels.Add(level);
        }

        if (levels.Count != 1000)
        {
            Debug.LogError(
                "Gridlock City: expected exactly 1000 valid dataset rows, but found " +
                levels.Count + ". Reinstall the dataset."
            );
            levels.Clear();
            return false;
        }

        // campaign1000.txt is already curated in play order by the Editor builder.
        // Preserve that exact order so difficulty and onboarding remain intentional.

        Debug.Log(
            "Gridlock City: loaded " + levels.Count +
            " curated fixed puzzles. Optimal-move range: " +
            levels[0].optimalMoves + "-" + levels[levels.Count - 1].optimalMoves + "."
        );

        return true;
    }

    private ParsedPuzzle ParsePuzzle(DatasetLevel source)
    {
        ParsedPuzzle result = new ParsedPuzzle();
        result.dataset = source;

        Dictionary<char, List<Vector2Int>> cells = new Dictionary<char, List<Vector2Int>>();

        for (int index = 0; index < source.board.Length; index++)
        {
            char c = source.board[index];
            int x = index % BoardSize;
            int y = index / BoardSize;

            if (c == 'o' || c == '.')
                continue;

            if (c == 'x')
            {
                result.walls.Add(new Vector2Int(x, y));
                continue;
            }

            if (!char.IsLetter(c))
                continue;

            List<Vector2Int> list;
            if (!cells.TryGetValue(c, out list))
            {
                list = new List<Vector2Int>();
                cells.Add(c, list);
            }

            list.Add(new Vector2Int(x, y));
        }

        List<char> ids = new List<char>(cells.Keys);
        ids.Sort();

        for (int i = 0; i < ids.Count; i++)
        {
            char id = ids[i];
            List<Vector2Int> points = cells[id];

            int minX = 99;
            int maxX = -1;
            int minY = 99;
            int maxY = -1;

            for (int p = 0; p < points.Count; p++)
            {
                minX = Mathf.Min(minX, points[p].x);
                maxX = Mathf.Max(maxX, points[p].x);
                minY = Mathf.Min(minY, points[p].y);
                maxY = Mathf.Max(maxY, points[p].y);
            }

            VehicleDefinition v = new VehicleDefinition();
            v.id = id;
            v.length = points.Count;
            v.target = id == 'A';
            v.color = VehicleColor(id);

            if (minY == maxY)
            {
                v.axis = Axis.Horizontal;
                v.lane = minY;
                v.start = minX;
            }
            else if (minX == maxX)
            {
                v.axis = Axis.Vertical;
                v.lane = minX;
                v.start = minY;
            }
            else
            {
                throw new Exception("Invalid dataset piece " + id + " in source puzzle " + source.sourceIndex);
            }

            if (v.target)
                result.targetRow = v.lane;

            result.vehicles.Add(v);
        }

        return result;
    }

    private Color VehicleColor(char id)
    {
        if (id == 'A')
            return new Color(0.94f, 0.10f, 0.10f);

        Color[] palette =
        {
            new Color(0.10f, 0.48f, 0.95f),
            new Color(0.98f, 0.68f, 0.09f),
            new Color(0.18f, 0.74f, 0.38f),
            new Color(0.73f, 0.28f, 0.91f),
            new Color(0.96f, 0.39f, 0.16f),
            new Color(0.12f, 0.78f, 0.82f),
            new Color(0.92f, 0.30f, 0.58f),
            new Color(0.56f, 0.69f, 0.16f),
            new Color(0.22f, 0.63f, 0.92f),
            new Color(0.90f, 0.53f, 0.12f),
            new Color(0.43f, 0.79f, 0.39f),
            new Color(0.60f, 0.43f, 0.90f),
            new Color(0.92f, 0.38f, 0.34f),
            new Color(0.19f, 0.72f, 0.64f),
            new Color(0.76f, 0.62f, 0.19f)
        };

        int index = Mathf.Abs((id - 'B')) % palette.Length;
        return palette[index];
    }

    // --------------------------------------------------------------------
    // LEVEL / WORLD
    // --------------------------------------------------------------------

    private void LoadLevel(int oneBasedLevel, bool switchToPlaying)
    {
        if (!datasetReady || levels.Count == 0)
            return;

        if (!isDailyMode && oneBasedLevel > unlockedLevel)
        {
            oneBasedLevel = unlockedLevel;
        }

        currentLevel = Mathf.Clamp(oneBasedLevel, 1, levels.Count);
        PlayerPrefs.SetInt(SaveCurrent, currentLevel);
        PlayerPrefs.Save();

        moveCount = 0;
        undoStack.Clear();
        selected = null;
        focusedVehicle = null;
        transientMessage = "";
        ExitSolutionMode(false);
        activeTutorialTip = 0;
        tutorialGuideBuilding = false;
        tutorialGuideStepIndex = 0;
        tutorialGuideSteps.Clear();
        inputEnabled = true;

        DatasetLevel source = levels[currentLevel - 1];
        puzzle = ParsePuzzle(source);

        RebuildWorld();

        if (switchToPlaying)
        {
            screenMode = ScreenMode.Playing;
            // Show tutorial tip for first 3 levels (once each)
            if (!tutorialDone && currentLevel >= 1 && currentLevel <= 3)
            {
                bool alreadySeen = PlayerPrefs.GetInt("GridlockCity.TutorialSeen." + currentLevel, 0) == 1;
                if (!alreadySeen)
                {
                    activeTutorialTip = currentLevel;
                    tutorialShowTime  = Time.unscaledTime;
                    PlayerPrefs.SetInt("GridlockCity.TutorialSeen." + currentLevel, 1);
                    PlayerPrefs.Save();
                    tutorialGuideBuilding = true;
                    // Compute the real solution for the arrow, but keep the
                    // player in normal gameplay with no solution controls.
                    EnterSolutionModeInternal(true);
                }
            }
        }
    }

    private void RebuildWorld()
    {
        if (generatedRoot != null)
        {
            generatedRoot.gameObject.SetActive(false);
            Destroy(generatedRoot.gameObject);
        }

        vehicles.Clear();
        vehicleByCollider.Clear();
        solutionArrowRoot = null;
        HideTutorialVisuals();
        if (tutorialArrowRoot != null)
        {
            Destroy(tutorialArrowRoot);
            tutorialArrowRoot = null;
        }
        destinationPad = null;
        HideHintVisuals();
        activeDust.Clear();
        activeSkids.Clear();
        if (hintLightbulbRoot != null)
        {
            Destroy(hintLightbulbRoot);
            hintLightbulbRoot = null;
        }
        hintVehicleIndex = -1;

        GameObject rootObject = new GameObject("Generated Level " + currentLevel);
        generatedRoot = rootObject.transform;

        Theme theme = GetTheme(currentLevel);
        ApplyStageAtmosphereAndLighting(theme, currentLevel);
        MakeWorldMaterials(theme);

        BuildBoard(theme);
        BuildBiomeEnvironment(theme, currentLevel);
        SpawnPuzzleVehicles();
        FocusFirstMovableVehicle();
    }

    private void EnterGaragePreview()
    {
        if (garagePreviewActive || gameCamera == null)
            return;

        garagePreviewActive = true;
        garageSavedCameraPosition = gameCamera.transform.position;
        garageSavedCameraRotation = gameCamera.transform.rotation;
        garageSavedFieldOfView = gameCamera.fieldOfView;
        garageSavedCameraRect = gameCamera.rect;
        garageSavedBackgroundColor = gameCamera.backgroundColor;
        garageSavedCameraClearFlags = gameCamera.clearFlags;
        garageSavedCameraPivot = cameraPivot;
        garageSavedCameraDistance = cameraDistance;
        garageSavedCameraYaw = cameraYaw;
        garageSavedCameraPitch = cameraPitch;
        garageSavedTargetDistance = targetDistance;
        garageSavedTargetYaw = targetYaw;
        garageSavedTargetPitch = targetPitch;
        garageSavedAmbientLight = RenderSettings.ambientLight;
        garageSavedAmbientIntensity = RenderSettings.ambientIntensity;
        if (sun != null)
        {
            garageSavedSunColor = sun.color;
            garageSavedSunIntensity = sun.intensity;
            garageSavedSunRotation = sun.transform.rotation;
        }

        // The garage is one consistent indoor showroom. The selected car is
        // the only thing that changes while browsing; level biomes never
        // leak into this presentation scene.
        garagePreviewSkinIndex = GetSelectedGarageSkinIndex();
        garageCarRotation = 0f;

        if (generatedRoot != null)
            generatedRoot.gameObject.SetActive(false);

        GameObject showroomObject = new GameObject("Garage_Showroom");
        garagePreviewRoot = showroomObject.transform;

        BuildGarageRoom();
        BuildGarageEnvironment();
        ApplyStageAtmosphereAndLighting(GetTheme(1), 1);
        gameCamera.clearFlags = CameraClearFlags.SolidColor;
        gameCamera.backgroundColor = new Color(0.006f, 0.010f, 0.020f, 1f);

        CreateGaragePointLight("Garage_KeyLight", new Vector3(3.5f, 5.5f, -4.5f),
            new Color(1.0f, 0.82f, 0.62f), 5.0f, 12f);
        CreateGaragePointLight("Garage_FillLight", new Vector3(-4.5f, 3.2f, -1.0f),
            new Color(0.25f, 0.62f, 1.0f), 3.5f, 10f);
        CreateGaragePointLight("Garage_RimLight", new Vector3(1.5f, 3.8f, 4.0f),
            new Color(0.55f, 0.25f, 1.0f), 4.0f, 9f);

        // Give the collectible car more visual priority in the showroom.
        gameCamera.fieldOfView = 30f;
        gameCamera.rect = new Rect(0f, 0f, 1f, 1f);
        gameCamera.transform.position = new Vector3(7.4f, 4.2f, -8.4f);
        gameCamera.transform.LookAt(new Vector3(0f, 0.45f, 0f));

        BuildGaragePreviewCar();
    }

    private int GetSelectedGarageSkinIndex()
    {
        if (heroSkins.Count == 0)
            return 0;

        for (int i = 0; i < heroSkins.Count; i++)
        {
            if (heroSkins[i].id == selectedSkinId)
                return i;
        }

        return 0;
    }

    private HeroSkinDefinition GetGaragePreviewSkin()
    {
        if (heroSkins.Count == 0)
            return null;

        garagePreviewSkinIndex = Mathf.Clamp(garagePreviewSkinIndex, 0, heroSkins.Count - 1);
        return heroSkins[garagePreviewSkinIndex];
    }

    private void BuildGarageRoom()
    {
        if (garagePreviewRoot == null)
            return;

        GameObject roomObject = new GameObject("Garage_Room");
        Transform roomRoot = roomObject.transform;
        roomRoot.SetParent(garagePreviewRoot, false);

        Material roomMaterial = MakeMaterial(new Color(0.012f, 0.020f, 0.040f), 0.35f, 0.72f);
        Material floorMaterial = MakeMaterial(new Color(0.022f, 0.030f, 0.050f), 0.22f, 0.68f);

        // Enclosed studio shell. The front stays open to the camera while
        // the back, sides, ceiling, and floor remove the visible sky/void.
        CreateBox("Garage_Room_Floor", roomRoot, new Vector3(0f, -0.17f, 0f),
            new Vector3(22f, 0.34f, 22f), floorMaterial, false);
        CreateBox("Garage_Room_BackWall", roomRoot, new Vector3(0f, 3.5f, 10.5f),
            new Vector3(22f, 8f, 0.35f), roomMaterial, false);
        CreateBox("Garage_Room_LeftWall", roomRoot, new Vector3(-10.5f, 3.5f, 0f),
            new Vector3(0.35f, 8f, 22f), roomMaterial, false);
        CreateBox("Garage_Room_RightWall", roomRoot, new Vector3(10.5f, 3.5f, 0f),
            new Vector3(0.35f, 8f, 22f), roomMaterial, false);
        CreateBox("Garage_Room_Ceiling", roomRoot, new Vector3(0f, 7.5f, 0f),
            new Vector3(22f, 0.35f, 22f), roomMaterial, false);
    }

    private GameObject SpawnGarageDecorationPrefab(
        string prefabName,
        Transform parent,
        Vector3 localPosition,
        Quaternion localRotation,
        Vector3 localScale)
    {
        GameObject prefab = GetPackPrefab(prefabName);
        if (prefab == null)
            return null;

        GameObject instance = Instantiate(prefab, parent);
        instance.name = "Garage_" + prefabName;
        instance.transform.localPosition = localPosition;
        instance.transform.localRotation = localRotation;
        instance.transform.localScale = localScale;

        Collider[] colliders = instance.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
            Destroy(colliders[i]);

        Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
        Material urpMat = GetPandaUrpMaterial();
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null)
                continue;

            Material current = renderer.sharedMaterial;
            if (current == null || current.shader == null ||
                current.shader.name == "Hidden/InternalErrorShader" ||
                current.shader.name == "Standard" ||
                !current.shader.name.Contains("Universal Render Pipeline"))
            {
                renderer.sharedMaterial = urpMat;
            }
        }

        if (prefabName.StartsWith("Tree") || prefabName.StartsWith("Bush") ||
            prefabName.StartsWith("Grass") || prefabName.StartsWith("Foliage"))
        {
            instance.AddComponent<FoliageBreeze>();
        }

        return instance;
    }

    private void BuildGarageEnvironment()
    {
        if (garagePreviewRoot == null)
            return;

        if (garageEnvironmentRoot != null)
        {
            // Disable first so a rapid biome switch can never render the old
            // biome together with the new one during the same frame.
            garageEnvironmentRoot.gameObject.SetActive(false);
            Destroy(garageEnvironmentRoot.gameObject);
            garageEnvironmentRoot = null;
        }

        GameObject environmentObject = new GameObject("Garage_Display_Props");
        garageEnvironmentRoot = environmentObject.transform;
        garageEnvironmentRoot.SetParent(garagePreviewRoot, false);

        // One neutral display bay for every car. No campaign terrain, biome
        // tile, foliage, or landscape prefab is spawned in the garage.
        Material padMaterial = MakeMaterial(new Color(0.035f, 0.050f, 0.075f), 0.28f, 0.74f);
        Material trimMaterial = MakeMaterial(new Color(0.10f, 0.14f, 0.20f), 0.40f, 0.82f);
        Material lightMaterial = MakeEmissiveMaterial(
            new Color(0.12f, 0.55f, 1.0f),
            new Color(0.08f, 0.42f, 1.0f),
            2.6f);
        Material warmLightMaterial = MakeEmissiveMaterial(
            new Color(1.0f, 0.42f, 0.12f),
            new Color(1.0f, 0.22f, 0.04f),
            1.8f);

        CreateBox("Garage_DisplayPad", garageEnvironmentRoot,
            new Vector3(0f, 0.025f, 0f), new Vector3(8.0f, 0.05f, 5.2f), padMaterial, false);
        CreateBox("Garage_DisplayPad_LeftLine", garageEnvironmentRoot,
            new Vector3(-3.75f, 0.060f, 0f), new Vector3(0.055f, 0.025f, 4.75f), lightMaterial, false);
        CreateBox("Garage_DisplayPad_RightLine", garageEnvironmentRoot,
            new Vector3(3.75f, 0.060f, 0f), new Vector3(0.055f, 0.025f, 4.75f), lightMaterial, false);
        CreateBox("Garage_DisplayPad_FrontLine", garageEnvironmentRoot,
            new Vector3(0f, 0.060f, -2.35f), new Vector3(7.55f, 0.025f, 0.055f), warmLightMaterial, false);

        // Simple wall/ceiling details make the room read as a garage without
        // adding anything tall in front of the car.
        CreateBox("Garage_BackPanel", garageEnvironmentRoot,
            new Vector3(0f, 3.35f, 10.25f), new Vector3(13.5f, 5.3f, 0.08f), trimMaterial, false);
        CreateBox("Garage_BackLight", garageEnvironmentRoot,
            new Vector3(0f, 5.65f, 10.15f), new Vector3(10.5f, 0.08f, 0.08f), lightMaterial, false);
        CreateBox("Garage_BackLight_Left", garageEnvironmentRoot,
            new Vector3(-5.4f, 3.7f, 10.15f), new Vector3(0.08f, 3.7f, 0.08f), warmLightMaterial, false);
        CreateBox("Garage_BackLight_Right", garageEnvironmentRoot,
            new Vector3(5.4f, 3.7f, 10.15f), new Vector3(0.08f, 3.7f, 0.08f), warmLightMaterial, false);
        CreateBox("Garage_CeilingBeam", garageEnvironmentRoot,
            new Vector3(0f, 6.65f, 4.8f), new Vector3(16.0f, 0.12f, 0.18f), trimMaterial, false);
    }

    private void BuildGaragePreviewCar()
    {
        if (garagePreviewRoot == null)
            return;

        VehicleDefinition previewDefinition = new VehicleDefinition
        {
            id = 'G',
            axis = Axis.Horizontal,
            lane = 2,
            start = 2,
            length = 2,
            target = true,
            color = new Color(0.96f, 0.08f, 0.08f)
        };

        Transform boardRoot = generatedRoot;
        generatedRoot = garagePreviewRoot;
        garagePreviewVehicle = CreateVehicle(previewDefinition, 0);
        generatedRoot = boardRoot;

        if (garagePreviewVehicle != null && garagePreviewVehicle.root != null)
        {
            garagePreviewVehicle.root.transform.localPosition = new Vector3(0f, VehicleY, 0f);
            garagePreviewVehicle.root.transform.localRotation =
                Quaternion.Euler(0f, -24f + garageCarRotation, 0f);
        }
    }

    private void CreateGaragePointLight(string objectName, Vector3 localPosition, Color color, float intensity, float range)
    {
        if (garagePreviewRoot == null)
            return;

        GameObject lightObject = new GameObject(objectName);
        lightObject.transform.SetParent(garagePreviewRoot, false);
        lightObject.transform.localPosition = localPosition;
        Light pointLight = lightObject.AddComponent<Light>();
        pointLight.type = LightType.Point;
        pointLight.color = color;
        pointLight.intensity = intensity;
        pointLight.range = range;
        pointLight.shadows = LightShadows.Soft;
    }

    private void RefreshGaragePreview()
    {
        if (!garagePreviewActive || garagePreviewRoot == null)
            return;

        // The showroom never rebuilds when moving between cars. It is one
        // fixed indoor garage, so only the preview vehicle needs refreshing.
        ApplyStageAtmosphereAndLighting(GetTheme(1), 1);

        RefreshGarageCar();
    }

    private void RefreshGarageCar()
    {
        if (!garagePreviewActive || garagePreviewRoot == null)
            return;

        if (garagePreviewVehicle != null && garagePreviewVehicle.root != null)
        {
            // Hide the previous car immediately before Unity destroys it so
            // rapid navigation cannot create visibly stacked car layers.
            garagePreviewVehicle.root.gameObject.SetActive(false);
            Destroy(garagePreviewVehicle.root);
        }

        garagePreviewVehicle = null;
        BuildGaragePreviewCar();
    }

    private void ExitGaragePreview()
    {
        if (!garagePreviewActive)
            return;

        garagePreviewActive = false;
        if (garagePreviewRoot != null)
        {
            garagePreviewRoot.gameObject.SetActive(false);
            Destroy(garagePreviewRoot.gameObject);
            garagePreviewRoot = null;
            garageEnvironmentRoot = null;
            garagePreviewVehicle = null;
        }

        if (generatedRoot != null)
            generatedRoot.gameObject.SetActive(true);

        RenderSettings.ambientLight = garageSavedAmbientLight;
        RenderSettings.ambientIntensity = garageSavedAmbientIntensity;
        if (sun != null)
        {
            sun.color = garageSavedSunColor;
            sun.intensity = garageSavedSunIntensity;
            sun.transform.rotation = garageSavedSunRotation;
        }
        if (gameCamera != null)
        {
            gameCamera.transform.position = garageSavedCameraPosition;
            gameCamera.transform.rotation = garageSavedCameraRotation;
            gameCamera.fieldOfView = garageSavedFieldOfView;
            gameCamera.rect = garageSavedCameraRect;
            gameCamera.backgroundColor = garageSavedBackgroundColor;
            gameCamera.clearFlags = garageSavedCameraClearFlags;
        }

        cameraPivot = garageSavedCameraPivot;
        cameraDistance = garageSavedCameraDistance;
        cameraYaw = garageSavedCameraYaw;
        cameraPitch = garageSavedCameraPitch;
        targetDistance = garageSavedTargetDistance;
        targetYaw = garageSavedTargetYaw;
        targetPitch = garageSavedTargetPitch;
        isOrbitingCamera = false;
    }

    private void SetupSceneInfrastructure()
    {
        gameCamera = Camera.main;

        if (gameCamera == null)
        {
            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            gameCamera = cameraObject.AddComponent<Camera>();
        }

        cameraPivot = new Vector3(0.3f, 0f, 0.2f);
        cameraDistance = defaultDistance;
        cameraYaw = defaultYaw;
        cameraPitch = defaultPitch;
        targetDistance = defaultDistance;
        targetYaw = defaultYaw;
        targetPitch = defaultPitch;

        gameCamera.transform.position = new Vector3(8.5f, 11.4f, -9.2f);
        gameCamera.transform.LookAt(new Vector3(0.3f, 0f, 0.2f));
        gameCamera.fieldOfView = 40f;
        gameCamera.nearClipPlane = 0.1f;
        gameCamera.farClipPlane = 140f;

        if (AdsManager.Instance == null)
        {
            AdsManager existingAds = FindAnyObjectByType<AdsManager>();
            if (existingAds == null)
            {
                // GridlockGame is a child of the scene's Game root. Create
                // the persistent ads manager as its own root GameObject.
                GameObject adsObject = new GameObject("AdsManager");
                adsObject.AddComponent<AdsManager>();
            }
        }

        sun = FindAnyObjectByType<Light>();

        if (sun == null)
        {
            GameObject lightObject = new GameObject("Sun");
            sun = lightObject.AddComponent<Light>();
        }

        sun.type = LightType.Directional;
        sun.transform.rotation = Quaternion.Euler(46f, -32f, 0f);
        sun.intensity = 1.25f;

        RenderSettings.ambientIntensity = 1.0f;
        RenderSettings.fog = false;
    }

    private void MakeWorldMaterials(Theme theme)
    {
        roadMaterial = MakeMaterial(theme.asphalt, 0.03f, 0.45f);
        groundMaterial = MakeMaterial(theme.ground, 0.00f, 0.28f);
        curbMaterial = MakeMaterial(theme.curb, 0.00f, 0.42f);
        accentMaterial = MakeMaterial(theme.accent, 0.03f, 0.48f);
        lineMaterial = MakeMaterial(new Color(0.74f, 0.77f, 0.80f), 0f, 0.30f);
        wallMaterial = MakeMaterial(new Color(0.95f, 0.36f, 0.10f), 0.0f, 0.40f);
    }

    private void BuildBoard(Theme theme)
    {
        float width = BoardSize * CellSize;
        float half = width * 0.5f;

        CreateBox("Ground", generatedRoot,
            new Vector3(0f, -0.50f, 0f),
            new Vector3(80.0f, 0.42f, 80.0f),
            groundMaterial, false);

        BuildBiomePedestal(theme, ((currentLevel - 1) / 20) % 9);

        CreateBox("Road", generatedRoot,
            new Vector3(0f, -0.17f, 0f),
            new Vector3(width + 0.34f, 0.34f, width + 0.34f),
            roadMaterial, false);

        for (int i = 1; i < BoardSize; i++)
        {
            float p = -half + i * CellSize;

            CreateBox("Grid Vertical " + i, generatedRoot,
                new Vector3(p, 0.018f, 0f),
                new Vector3(0.035f, 0.035f, width),
                lineMaterial, false);

            CreateBox("Grid Horizontal " + i, generatedRoot,
                new Vector3(0f, 0.019f, p),
                new Vector3(width, 0.035f, 0.035f),
                lineMaterial, false);
        }

        float curbHeight = 0.26f;
        float curbThickness = 0.22f;
        float edge = half + 0.15f;
        float exitZ = GridCellWorld(0, puzzle.targetRow).z;

        CreateBox("Curb Left", generatedRoot,
            new Vector3(-edge, curbHeight * 0.5f, 0f),
            new Vector3(curbThickness, curbHeight, width + 0.55f),
            curbMaterial, false);

        CreateBox("Curb Top", generatedRoot,
            new Vector3(0f, curbHeight * 0.5f, edge),
            new Vector3(width + 0.55f, curbHeight, curbThickness),
            curbMaterial, false);

        CreateBox("Curb Bottom", generatedRoot,
            new Vector3(0f, curbHeight * 0.5f, -edge),
            new Vector3(width + 0.55f, curbHeight, curbThickness),
            curbMaterial, false);

        float lowerEdge = exitZ - CellSize * 0.5f;
        float upperEdge = exitZ + CellSize * 0.5f;

        float lowerLength = lowerEdge - (-edge);
        float upperLength = edge - upperEdge;

        if (lowerLength > 0.1f)
        {
            CreateBox("Curb Right Lower", generatedRoot,
                new Vector3(edge, curbHeight * 0.5f, -edge + lowerLength * 0.5f),
                new Vector3(curbThickness, curbHeight, lowerLength),
                curbMaterial, false);
        }

        if (upperLength > 0.1f)
        {
            CreateBox("Curb Right Upper", generatedRoot,
                new Vector3(edge, curbHeight * 0.5f, upperEdge + upperLength * 0.5f),
                new Vector3(curbThickness, curbHeight, upperLength),
                curbMaterial, false);
        }

        // Triple-AAA Exit Runway: asphalt continuation, checkered finish line, glowing runway chevrons & gateway pylons
        CreateBox("Exit Road", generatedRoot,
            new Vector3(half + 2.50f, -0.13f, exitZ),
            new Vector3(5.00f, 0.25f, CellSize * 0.98f),
            roadMaterial, false);

        // Checkered finish line at board exit boundary
        Material checkWhite = MakeMaterial(new Color(0.96f, 0.96f, 0.98f), 0f, 0.40f);
        Material checkDark = MakeMaterial(new Color(0.10f, 0.11f, 0.14f), 0f, 0.40f);
        float checkX = half + 0.14f;
        int checkRows = 4;
        float checkTileH = (CellSize * 0.94f) / checkRows;
        for (int c = 0; c < checkRows; c++)
        {
            float cz = (exitZ - (CellSize * 0.47f)) + (c + 0.5f) * checkTileH;
            Material cm1 = (c % 2 == 0) ? checkWhite : checkDark;
            Material cm2 = (c % 2 == 0) ? checkDark : checkWhite;
            CreateBox("FinishCheck_A_" + c, generatedRoot, new Vector3(checkX, 0.015f, cz), new Vector3(0.11f, 0.02f, checkTileH * 0.92f), cm1, false);
            CreateBox("FinishCheck_B_" + c, generatedRoot, new Vector3(checkX + 0.12f, 0.015f, cz), new Vector3(0.11f, 0.02f, checkTileH * 0.92f), cm2, false);
        }

        // Glowing neon runway arrows pointing out (sharp, crisp directional road arrow: shaft + converging chevron arrowhead)
        Material neonGreen = MakeEmissiveMaterial(new Color(0.15f, 0.95f, 0.45f), new Color(0.15f, 1.0f, 0.50f), 2.2f);
        for (int a = 0; a < 3; a++)
        {
            float ax = half + 1.25f + a * 1.35f;

            // Straight shaft
            CreateBox("RunwayShaft_" + a, generatedRoot,
                new Vector3(ax - 0.12f, 0.02f, exitZ),
                new Vector3(0.42f, 0.025f, 0.14f),
                neonGreen, false);

            // Apex tip
            CreateBox("RunwayTip_" + a, generatedRoot,
                new Vector3(ax + 0.26f, 0.02f, exitZ),
                new Vector3(0.14f, 0.025f, 0.14f),
                neonGreen, false);

            // Upper arrowhead wing (converges into the apex at +X)
            GameObject up = CreateBox("RunwayUp_" + a, generatedRoot,
                new Vector3(ax + 0.16f, 0.02f, exitZ + 0.13f),
                new Vector3(0.32f, 0.025f, 0.12f),
                neonGreen, false);
            up.transform.rotation = Quaternion.Euler(0f, 42f, 0f);

            // Lower arrowhead wing (converges into the apex at +X)
            GameObject dn = CreateBox("RunwayDn_" + a, generatedRoot,
                new Vector3(ax + 0.16f, 0.02f, exitZ - 0.13f),
                new Vector3(0.32f, 0.025f, 0.12f),
                neonGreen, false);
            dn.transform.rotation = Quaternion.Euler(0f, -42f, 0f);
        }

        // Illuminated exit gateway portal bollards
        Material bollardBody = MakeMaterial(new Color(0.14f, 0.16f, 0.20f), 0.5f, 0.6f);
        Material greenBeacon = MakeEmissiveMaterial(new Color(0.10f, 1.0f, 0.40f), new Color(0.10f, 1.0f, 0.40f), 3.0f);
        float pylonX = half + 0.35f;
        for (int side = -1; side <= 1; side += 2)
        {
            float pz = exitZ + side * 0.68f;
            CreatePrimitive(PrimitiveType.Cylinder, "ExitPylon_" + side, generatedRoot,
                new Vector3(pylonX, 0.25f, pz), new Vector3(0.15f, 0.50f, 0.15f), bollardBody, false);
            CreatePrimitive(PrimitiveType.Sphere, "ExitBeacon_" + side, generatedRoot,
                new Vector3(pylonX, 0.53f, pz), new Vector3(0.12f, 0.12f, 0.12f), greenBeacon, false);
        }

        // Animated Toll Barrier Arm
        GameObject gatePivot = new GameObject("ExitGatePivot");
        gatePivot.transform.SetParent(generatedRoot, false);
        gatePivot.transform.position = new Vector3(pylonX, 0.42f, exitZ + 0.68f);
        exitGateArm = gatePivot.transform;

        Material barrierWhite = MakeMaterial(new Color(0.96f, 0.96f, 0.98f), 0.1f, 0.6f);
        Material barrierRed = MakeEmissiveMaterial(new Color(0.96f, 0.12f, 0.12f), new Color(1.0f, 0.1f, 0.1f), 1.5f);
        CreateBox("BarrierArm", gatePivot.transform,
            new Vector3(0f, 0f, -0.66f),
            new Vector3(0.08f, 0.08f, 1.32f),
            barrierWhite, false);

        for (int s = 0; s < 4; s++)
        {
            float sz = -0.18f - s * 0.28f;
            CreateBox("Stripe_" + s, gatePivot.transform,
                new Vector3(0f, 0f, sz),
                new Vector3(0.085f, 0.085f, 0.12f),
                barrierRed, false);
        }
        Material darkIron = MakeMaterial(new Color(0.18f, 0.18f, 0.22f), 0.8f, 0.5f);
        CreateBox("CounterWeight", gatePivot.transform,
            new Vector3(0f, 0f, 0.16f),
            new Vector3(0.14f, 0.14f, 0.22f),
            darkIron, false);

        // Triple-AAA Roadwork Obstacles (Jersey concrete barriers with hazard stripes and warning beacons)
        Material hazardOrange = MakeMaterial(new Color(0.96f, 0.42f, 0.05f), 0.05f, 0.45f);
        Material reflectiveWhite = MakeMaterial(new Color(0.96f, 0.96f, 0.98f), 0.2f, 0.85f);
        Material amberBeacon = MakeEmissiveMaterial(new Color(1.0f, 0.60f, 0.05f), new Color(1.0f, 0.65f, 0.05f), 2.5f);
        Material darkRubber = MakeMaterial(new Color(0.12f, 0.12f, 0.14f), 0.1f, 0.3f);

        for (int i = 0; i < puzzle.walls.Count; i++)
        {
            Vector2Int cell = puzzle.walls[i];
            Vector3 p = GridCellWorld(cell.x, cell.y);

            // Barrier base
            CreateBox("JerseyBarrierBase_" + i, generatedRoot,
                new Vector3(p.x, 0.12f, p.z),
                new Vector3(CellSize * 0.84f, 0.24f, CellSize * 0.84f),
                hazardOrange, false);

            // Tapered upper wall
            CreateBox("JerseyBarrierTop_" + i, generatedRoot,
                new Vector3(p.x, 0.28f, p.z),
                new Vector3(CellSize * 0.68f, 0.18f, CellSize * 0.68f),
                reflectiveWhite, false);

            // Hazard warning stripes
            for (int s = -1; s <= 1; s += 2)
            {
                CreateBox("HazardStripe_" + i + "_" + s, generatedRoot,
                    new Vector3(p.x + s * 0.22f, 0.22f, p.z),
                    new Vector3(0.09f, 0.32f, CellSize * 0.76f),
                    hazardOrange, false);
            }

            // Flashing warning beacon light on top
            CreatePrimitive(PrimitiveType.Cylinder, "BeaconBase_" + i, generatedRoot,
                new Vector3(p.x, 0.39f, p.z),
                new Vector3(0.14f, 0.05f, 0.14f),
                darkRubber, false);
            CreatePrimitive(PrimitiveType.Sphere, "WarningBeacon_" + i, generatedRoot,
                new Vector3(p.x, 0.44f, p.z),
                new Vector3(0.16f, 0.14f, 0.16f),
                amberBeacon, false);
        }
    }

    private GameObject GetPackPrefab(string prefabName)
    {
        GameObject prefab;
        if (packPrefabCache.TryGetValue(prefabName, out prefab))
            return prefab;

        // 1. Resources load (Works in Editor AND Standalone/Mobile Player builds)
        prefab = Resources.Load<GameObject>("Prefabs/" + prefabName);
        if (prefab != null)
        {
            packPrefabCache[prefabName] = prefab;
            return prefab;
        }

#if UNITY_EDITOR
        // 2. Editor AssetDatabase fallback
        string path = "Assets/Pandazole_Ultimate_Pack/Pandazole Nature Environment Pack/Prefabs/" + prefabName + ".prefab";
        prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab != null)
        {
            packPrefabCache[prefabName] = prefab;
            return prefab;
        }
#endif
        return null;
    }

    private Material pandaUrpMaterial;

    private Texture2D LoadTextureFromDiskOrEditor(string assetPath)
    {
        // 1. Resources load (Works in Editor AND Standalone/Mobile Player builds)
        string filenameNoExt = System.IO.Path.GetFileNameWithoutExtension(assetPath);
        Texture2D resTex = Resources.Load<Texture2D>("Textures/" + filenameNoExt);
        if (resTex != null)
            return resTex;

#if UNITY_EDITOR
        // 2. Editor AssetDatabase fallback
        Texture2D editorTex = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        if (editorTex != null)
            return editorTex;
#endif

        string fullPath = System.IO.Path.Combine(Application.dataPath, assetPath.StartsWith("Assets/") ? assetPath.Substring(7) : assetPath);
        if (System.IO.File.Exists(fullPath))
        {
            try
            {
                byte[] bytes = System.IO.File.ReadAllBytes(fullPath);
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (ImageConversion.LoadImage(tex, bytes))
                {
                    tex.filterMode = FilterMode.Bilinear;
                    return tex;
                }
            }
            catch (Exception)
            {
            }
        }

        return null;
    }

    private Material GetPandaUrpMaterial()
    {
        if (pandaUrpMaterial != null)
            return pandaUrpMaterial;

        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Simple Lit");
        if (shader == null)
            shader = Shader.Find("Standard");

        pandaUrpMaterial = new Material(shader);
        pandaUrpMaterial.name = "PandaMat_URP_Runtime";

        Texture2D pandaTex = LoadTextureFromDiskOrEditor("Assets/Pandazole_Ultimate_Pack/Pandazole Nature Environment Pack/Textures/PandaMat.png");
        if (pandaTex != null)
        {
            if (pandaUrpMaterial.HasProperty("_BaseMap"))
                pandaUrpMaterial.SetTexture("_BaseMap", pandaTex);
            if (pandaUrpMaterial.HasProperty("_MainTex"))
                pandaUrpMaterial.SetTexture("_MainTex", pandaTex);
        }

        if (pandaUrpMaterial.HasProperty("_Smoothness"))
            pandaUrpMaterial.SetFloat("_Smoothness", 0.15f);
        if (pandaUrpMaterial.HasProperty("_Metallic"))
            pandaUrpMaterial.SetFloat("_Metallic", 0.0f);

        return pandaUrpMaterial;
    }

    private GameObject SpawnDecorationPrefab(
        string prefabName,
        Transform parent,
        Vector3 localPosition,
        Quaternion localRotation,
        Vector3 localScale)
    {
        GameObject prefab = GetPackPrefab(prefabName);
        if (prefab != null)
        {
            GameObject instance = Instantiate(prefab, parent);
            instance.name = prefabName;
            instance.transform.localPosition = localPosition;
            instance.transform.localRotation = localRotation;
            instance.transform.localScale = localScale;

            // Strip colliders so environmental props NEVER block vehicle raycasting
            Collider[] colliders = instance.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
                Destroy(colliders[i]);

            // Fix pink shaders for URP: ensure all renderers use a valid Universal Render Pipeline shader with PandaMat atlas
            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
            Material urpMat = GetPandaUrpMaterial();
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r != null)
                {
                    Material cur = r.sharedMaterial;
                    if (cur == null || cur.shader == null ||
                        cur.shader.name == "Hidden/InternalErrorShader" ||
                        cur.shader.name == "Standard" ||
                        !cur.shader.name.Contains("Universal Render Pipeline"))
                    {
                        r.sharedMaterial = urpMat;
                    }
                }
            }

            // STRICT BOUNDS ENFORCEMENT: Never allow ANY mesh vertex/bounds inside the puzzle board or exit road
            float exitZ = GridCellWorld(0, puzzle.targetRow).z;
            const float boardClearance = 3.35f;

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;

                Bounds b = r.bounds;

                // Check board bounding box intrusion
                bool overlapsBoard = !(b.max.x < -boardClearance || b.min.x > boardClearance ||
                                       b.max.z < -boardClearance || b.min.z > boardClearance);

                // Check exit ramp corridor intrusion (x from 2.8f outward, z within exit lane ± 0.95f)
                bool overlapsExit = !(b.max.x < 2.8f || b.min.x > 8.5f ||
                                      b.max.z < (exitZ - 0.95f) || b.min.z > (exitZ + 0.95f));

                if (overlapsBoard || overlapsExit)
                {
                    Destroy(instance);
                    return null;
                }
            }

            if (prefabName.StartsWith("Tree") || prefabName.StartsWith("Bush") || prefabName.StartsWith("Grass"))
            {
                instance.AddComponent<FoliageBreeze>();
            }

            return instance;
        }

        return null;
    }

    // ========================================================================
    // PROCEDURAL ENVIRONMENTAL ARCHITECTURE & BIOME DECORATION SYSTEM
    // ========================================================================
    // Design Principles:
    // 1. Clear Ecological Identity: Each biome has its own bespoke geological rules.
    // 2. Playability Safety: Keeps the 6x6 puzzle grid and exit road 100% unobstructed.
    // 3. Stage Progression: Within each 20-level world, stages evolve from open
    //    outskirts (1-5), to deep interior (6-10), to ancient landmarks (11-15),
    //    to grand apex gateways (16-20).
    // 4. Compositional Depth: Layered across North Skyline (horizon), West Flank
    //    (narrative diorama), South Foreground (low framing), and East Runway (escape).
    // ========================================================================

    private void BuildBiomeEnvironment(Theme theme, int level)
    {
        int biomeIndex = ((level - 1) / 20) % 9;
        int stage = (level - 1) % 20; // 0 to 19 within current 20-level world
        float groundY = -0.28f;
        float exitZ = GridCellWorld(0, puzzle.targetRow).z;

        // Deterministic pseudo-random seed per level: perfectly repeatable, no visual flickering
        System.Random rnd = new System.Random(level * 48271 + 13579);
        System.Func<string[], string> Pick = delegate(string[] arr)
        {
            return (arr != null && arr.Length > 0) ? arr[rnd.Next(arr.Length)] : null;
        };
        System.Func<float, float, float> RandRange = delegate(float min, float max)
        {
            return min + (float)rnd.NextDouble() * (max - min);
        };

        System.Action<string, Vector3, float, float> PlaceProp = delegate(string prefabName, Vector3 basePos, float baseScale, float baseRotY)
        {
            if (string.IsNullOrEmpty(prefabName))
                return;

            float jitterX = RandRange(-0.14f, 0.14f);
            float jitterZ = RandRange(-0.14f, 0.14f);
            float scaleVar = RandRange(0.95f, 1.05f);
            float rotVar = RandRange(-12f, 12f);

            Vector3 finalPos = new Vector3(basePos.x + jitterX, groundY, basePos.z + jitterZ);
            Quaternion rot = Quaternion.Euler(0f, baseRotY + rotVar, 0f);
            SpawnDecorationPrefab(prefabName, generatedRoot, finalPos, rot, Vector3.one * (baseScale * scaleVar));
        };

        // Dispatch to the bespoke ecological decorator for each biome
        switch (biomeIndex)
        {
            case 0:
                BuildSpringValleyBiome(stage, groundY, exitZ, rnd, Pick, PlaceProp);
                break;
            case 1:
                BuildSaguaroDesertBiome(stage, groundY, exitZ, rnd, Pick, PlaceProp);
                break;
            case 2:
                BuildAutumnGroveBiome(stage, groundY, exitZ, rnd, Pick, PlaceProp);
                break;
            case 3:
                BuildFrostpeakWinterBiome(stage, groundY, exitZ, rnd, Pick, PlaceProp);
                break;
            case 4:
                BuildPineWildwoodBiome(stage, groundY, exitZ, rnd, Pick, PlaceProp);
                break;
            case 5:
                BuildRedRockCanyonBiome(stage, groundY, exitZ, rnd, Pick, PlaceProp);
                break;
            case 6:
                BuildMangroveBayouBiome(stage, groundY, exitZ, rnd, Pick, PlaceProp);
                break;
            case 7:
                BuildCoralCoastBiome(stage, groundY, exitZ, rnd, Pick, PlaceProp);
                break;
            default:
                BuildVolcanicRidgeBiome(stage, groundY, exitZ, rnd, Pick, PlaceProp);
                break;
        }
    }

    // ------------------------------------------------------------------------
    // BIOME 1: SPRING BLOSSOM VALLEY
    // Pastoral rolling meadows, blossoming cherry orchards, wildflower carpets
    // ------------------------------------------------------------------------
    private void BuildSpringValleyBiome(
        int stage, float groundY, float exitZ, System.Random rnd,
        System.Func<string[], string> Pick, System.Action<string, Vector3, float, float> Place)
    {
        string[] blossoms = { "Tree_19_Spring", "Tree_20_Spring", "Tree_24_Spring", "Tree_33_Spring", "Tree_37_Spring" };
        string[] companions = { "Tree_01_Spring", "Tree_02_Spring", "Tree_08_Spring", "Tree_15_Spring" };
        string[] stones = { "SoftRock_12", "SoftRock_20", "SoftRock_02", "HardRock_06" };
        string[] flowers = { "Flower_01", "Flower_02", "Flower_03", "Flower_07", "Flower_11" };
        string[] shrubs = { "Bush_01", "Bush_02", "Grass_23" };

        // North Skyline: Tiered blooming canopy
        float scaleBoost = 0.65f + (stage / 20f) * 0.15f;
        Place(Pick(blossoms), new Vector3(-6.2f, groundY, 6.4f), scaleBoost, 35f);
        Place(Pick(companions), new Vector3(-4.6f, groundY, 6.8f), scaleBoost * 0.85f, -20f);
        Place(Pick(blossoms), new Vector3(-0.4f, groundY, 6.7f), scaleBoost * 0.95f, 15f);
        Place(Pick(companions), new Vector3(1.6f, groundY, 6.5f), scaleBoost * 0.80f, -30f);
        Place(Pick(blossoms), new Vector3(5.8f, groundY, 6.4f), scaleBoost * 0.90f, 45f);
        Place(Pick(stones), new Vector3(-5.5f, groundY, 5.8f), 0.50f, 10f);
        Place(Pick(stones), new Vector3(0.5f, groundY, 5.9f), 0.46f, 75f);
        Place(Pick(stones), new Vector3(5.0f, groundY, 5.7f), 0.48f, -40f);

        // Floral Ground Layer
        Place(Pick(flowers), new Vector3(-5.0f, groundY, 5.4f), 0.38f, 0f);
        Place(Pick(flowers), new Vector3(-0.8f, groundY, 5.5f), 0.38f, 25f);
        Place(Pick(flowers), new Vector3(1.2f, groundY, 5.4f), 0.38f, -15f);
        Place(Pick(shrubs), new Vector3(-6.0f, groundY, 5.3f), 0.40f, 30f);

        // West Flank Signature Diorama: Evolving Garden Sanctuary
        if (stage < 7)
        {
            // Early Outskirts: Wildflower Meadow & Gentle Stones
            Place(Pick(blossoms), new Vector3(-6.4f, groundY, 0.8f), 0.68f, 20f);
            Place(Pick(companions), new Vector3(-6.2f, groundY, -0.9f), 0.55f, -25f);
            Place("SoftRock_20", new Vector3(-5.8f, groundY, 0.0f), 0.52f, 15f);
            Place("Bush_01", new Vector3(-6.3f, groundY, -0.2f), 0.44f, 0f);
            Place("Flower_01", new Vector3(-5.4f, groundY, 0.45f), 0.40f, 20f);
            Place("Flower_07", new Vector3(-5.4f, groundY, -0.45f), 0.40f, -20f);
        }
        else if (stage < 14)
        {
            // Mid Stage: Stone Garden Rockery & Blossom Arch
            Place("SoftRock_12", new Vector3(-6.5f, groundY, 0.5f), 0.62f, 30f);
            Place("SoftRock_20", new Vector3(-5.9f, groundY, -0.6f), 0.58f, -45f);
            Place(Pick(blossoms), new Vector3(-6.6f, groundY, 1.2f), 0.70f, 40f);
            Place("Flower_03", new Vector3(-5.4f, groundY, 0.2f), 0.42f, 0f);
            Place("Flower_11", new Vector3(-5.5f, groundY, -0.2f), 0.42f, 35f);
            Place("Bush_02", new Vector3(-5.3f, groundY, 0.7f), 0.38f, 0f);
        }
        else
        {
            // Late Stage Finale: Grand Blossom Shrine
            Place(Pick(blossoms), new Vector3(-6.6f, groundY, 0.9f), 0.78f, 15f);
            Place(Pick(blossoms), new Vector3(-6.4f, groundY, -1.0f), 0.74f, -35f);
            Place("SoftRock_02", new Vector3(-5.8f, groundY, 0.0f), 0.65f, 0f);
            Place("Flower_01", new Vector3(-5.3f, groundY, 0.4f), 0.44f, 15f);
            Place("Flower_02", new Vector3(-5.3f, groundY, -0.4f), 0.44f, -15f);
            Place("Bush_01", new Vector3(-6.0f, groundY, -0.2f), 0.46f, 0f);
        }

        // South Foreground: Low gentle floral framing
        Place(Pick(stones), new Vector3(-5.2f, groundY, -5.4f), 0.36f, 25f);
        Place(Pick(flowers), new Vector3(-4.8f, groundY, -5.5f), 0.32f, 0f);
        Place(Pick(stones), new Vector3(0.8f, groundY, -5.8f), 0.34f, -20f);
        Place(Pick(flowers), new Vector3(-0.6f, groundY, -5.7f), 0.32f, 30f);

        // East Runway Gateway: Stately stone pillars with cherry canopy
        Place("SoftRock_12", new Vector3(5.4f, groundY, exitZ + 1.85f), 0.46f, 15f);
        Place("SoftRock_20", new Vector3(5.4f, groundY, exitZ - 1.85f), 0.46f, -15f);
        Place(Pick(blossoms), new Vector3(6.7f, groundY, exitZ + 2.00f), 0.60f, 30f);
        Place(Pick(blossoms), new Vector3(6.7f, groundY, exitZ - 2.00f), 0.60f, -30f);
    }

    // ------------------------------------------------------------------------
    // BIOME 2: SUNBAKED SAGUARO DESERT
    // Vast golden sand dunes, towering saguaros, dry wash bonebeds
    // ------------------------------------------------------------------------
    private void BuildSaguaroDesertBiome(
        int stage, float groundY, float exitZ, System.Random rnd,
        System.Func<string[], string> Pick, System.Action<string, Vector3, float, float> Place)
    {
        string[] giantCacti = { "Cactus_14_A", "Cactus_15_A", "Cactus_20_A" };
        string[] smallCacti = { "Cactus_01_A", "Cactus_05_A", "Cactus_22_B", "Cactus_23_B" };
        string[] boulders = { "HardRock_02", "HardRock_04", "HardRock_14", "HardRock_18" };
        string[] blooms = { "CactusFlower_1", "CactusFlower_2", "CactusFlower_3" };
        string[] scrub = { "Grass_31", "Thorns_01" };

        // North Skyline: Natural saguaro family stands & sandstone ridges
        float cactusScale = 0.70f + (stage / 20f) * 0.18f;
        Place(Pick(giantCacti), new Vector3(-6.2f, groundY, 6.4f), cactusScale, 40f);
        Place(Pick(smallCacti), new Vector3(-5.3f, groundY, 6.1f), 0.50f, 0f);
        Place(Pick(boulders), new Vector3(-4.6f, groundY, 6.6f), 0.56f, 15f);
        Place(Pick(giantCacti), new Vector3(-0.3f, groundY, 6.7f), cactusScale * 0.95f, -25f);
        Place(Pick(boulders), new Vector3(1.2f, groundY, 6.4f), 0.52f, 80f);
        Place(Pick(giantCacti), new Vector3(6.0f, groundY, 6.3f), cactusScale * 0.88f, 30f);
        Place(Pick(smallCacti), new Vector3(5.1f, groundY, 5.9f), 0.46f, 0f);

        // Desert Ground Scrub
        Place(Pick(blooms), new Vector3(-5.1f, groundY, 5.6f), 0.36f, 0f);
        Place(Pick(scrub), new Vector3(-0.8f, groundY, 5.6f), 0.38f, 20f);
        Place(Pick(blooms), new Vector3(1.6f, groundY, 5.5f), 0.36f, -10f);

        // West Flank Signature Diorama: Geological Desert Story
        if (stage < 7)
        {
            // Early Outskirts: Solitary Saguaro & Sandstone Boulder
            Place("Cactus_14_A", new Vector3(-6.4f, groundY, 0.4f), 0.74f, 25f);
            Place("HardRock_04", new Vector3(-5.9f, groundY, -0.6f), 0.54f, 30f);
            Place("Cactus_01_A", new Vector3(-5.4f, groundY, 0.8f), 0.44f, 0f);
            Place("CactusFlower_1", new Vector3(-5.5f, groundY, -0.2f), 0.36f, 0f);
            Place("Grass_31", new Vector3(-5.3f, groundY, 0.2f), 0.38f, 0f);
        }
        else if (stage < 14)
        {
            // Mid Stage: Canyon Gulley & Beast Skull
            Place("Cactus_20_A", new Vector3(-6.6f, groundY, 0.8f), 0.78f, 35f);
            Place("HardRock_14", new Vector3(-6.2f, groundY, -0.7f), 0.58f, -20f);
            Place("Skull_01", new Vector3(-5.6f, groundY, -0.1f), 0.46f, -40f);
            Place("Cactus_22_B", new Vector3(-5.4f, groundY, 0.5f), 0.42f, 0f);
            Place("CactusFlower_2", new Vector3(-5.5f, groundY, -0.5f), 0.38f, 0f);
            Place("Thorns_01", new Vector3(-5.3f, groundY, 0.0f), 0.38f, 15f);
        }
        else
        {
            // Late Stage Finale: Ancient Dinosaur Bonebed & Giant Saguaros
            Place("Cactus_15_A", new Vector3(-6.6f, groundY, 0.9f), 0.82f, 15f);
            Place("Cactus_14_A", new Vector3(-6.4f, groundY, -0.9f), 0.78f, -30f);
            Place("Bones_01", new Vector3(-5.5f, groundY, 0.3f), 0.46f, 30f);
            Place("Skull_01", new Vector3(-5.6f, groundY, -0.3f), 0.48f, -50f);
            Place("HardRock_18", new Vector3(-6.1f, groundY, 0.0f), 0.56f, 10f);
            Place("CactusFlower_3", new Vector3(-5.3f, groundY, 0.0f), 0.40f, 0f);
        }

        // South Foreground: Low weathered sandstone & dry scrub
        Place("HardRock_02", new Vector3(-5.1f, groundY, -5.5f), 0.36f, 30f);
        Place(Pick(blooms), new Vector3(-4.7f, groundY, -5.4f), 0.32f, 0f);
        Place("HardRock_04", new Vector3(0.9f, groundY, -5.8f), 0.34f, -40f);
        Place("Grass_31", new Vector3(-0.7f, groundY, -5.6f), 0.32f, 15f);

        // East Runway Gateway: Red sandstone monoliths & desert sentinels
        Place("HardRock_14", new Vector3(5.4f, groundY, exitZ + 1.85f), 0.52f, 25f);
        Place("HardRock_18", new Vector3(5.4f, groundY, exitZ - 1.85f), 0.52f, -25f);
        Place(Pick(giantCacti), new Vector3(6.7f, groundY, exitZ + 2.05f), 0.68f, 15f);
        Place(Pick(giantCacti), new Vector3(6.7f, groundY, exitZ - 2.05f), 0.68f, -15f);
    }

    // ------------------------------------------------------------------------
    // BIOME 3: AUTUMN AMBER GROVE
    // Golden maple stands, fallen timber, thriving woodland mushrooms
    // ------------------------------------------------------------------------
    private void BuildAutumnGroveBiome(
        int stage, float groundY, float exitZ, System.Random rnd,
        System.Func<string[], string> Pick, System.Action<string, Vector3, float, float> Place)
    {
        string[] maples = { "Tree_04_Fall", "Tree_11_Fall", "Tree_18_Fall", "Tree_23_Fall", "Tree_36_Fall" };
        string[] companions = { "Tree_01_Fall", "Tree_08_Fall", "Tree_15_Fall" };
        string[] mossyRocks = { "HardRock_10", "HardRock_11", "SoftRock_08", "SoftRock_15" };
        string[] mushrooms = { "Mashroom_01", "Mashroom_02", "Mashroom_05", "Mashroom_10" };
        string[] timber = { "Log_01", "Leave_01", "Bush_04" };

        // North Skyline: Amber and scarlet autumn canopy
        float treeScale = 0.68f + (stage / 20f) * 0.14f;
        Place(Pick(maples), new Vector3(-6.2f, groundY, 6.4f), treeScale, 25f);
        Place(Pick(companions), new Vector3(-4.7f, groundY, 6.7f), treeScale * 0.85f, -15f);
        Place(Pick(mossyRocks), new Vector3(-5.4f, groundY, 5.8f), 0.50f, 40f);
        Place(Pick(maples), new Vector3(-0.4f, groundY, 6.7f), treeScale * 0.95f, -10f);
        Place(Pick(companions), new Vector3(1.4f, groundY, 6.5f), treeScale * 0.82f, 35f);
        Place(Pick(maples), new Vector3(5.9f, groundY, 6.3f), treeScale * 0.90f, 50f);
        Place(Pick(mossyRocks), new Vector3(5.1f, groundY, 5.7f), 0.48f, -25f);

        // Woodland Floor Shrooms & Fallen Leaves
        Place(Pick(mushrooms), new Vector3(-5.0f, groundY, 5.4f), 0.42f, 15f);
        Place(Pick(mushrooms), new Vector3(-0.8f, groundY, 5.5f), 0.40f, -30f);
        Place(Pick(timber), new Vector3(1.1f, groundY, 5.5f), 0.42f, 0f);

        // West Flank Signature Diorama: Forest Log & Mushroom Colony
        if (stage < 7)
        {
            // Early Outskirts: Single Fallen Log & Golden Maple
            Place("Log_01", new Vector3(-6.1f, groundY, 0.0f), 0.62f, 20f);
            Place(Pick(maples), new Vector3(-6.7f, groundY, 0.8f), 0.68f, -25f);
            Place("Mashroom_02", new Vector3(-5.5f, groundY, 0.3f), 0.46f, 10f);
            Place("SoftRock_08", new Vector3(-5.8f, groundY, -0.6f), 0.48f, 35f);
            Place("Bush_04", new Vector3(-5.3f, groundY, -0.2f), 0.38f, 0f);
        }
        else if (stage < 14)
        {
            // Mid Stage: Mossy Timber & Spotted Toadstool Cluster
            Place("Log_01", new Vector3(-6.2f, groundY, 0.2f), 0.68f, -15f);
            Place(Pick(maples), new Vector3(-6.8f, groundY, -0.8f), 0.72f, 30f);
            Place("Mashroom_01", new Vector3(-5.5f, groundY, 0.5f), 0.48f, 20f);
            Place("Mashroom_10", new Vector3(-5.5f, groundY, -0.1f), 0.46f, -35f);
            Place("HardRock_10", new Vector3(-6.0f, groundY, -0.7f), 0.52f, 50f);
            Place("Leave_01", new Vector3(-5.3f, groundY, 0.1f), 0.42f, 0f);
        }
        else
        {
            // Late Stage Finale: Great Ancient Oak & Mushroom Sanctuary
            Place(Pick(maples), new Vector3(-6.7f, groundY, 0.9f), 0.80f, 15f);
            Place(Pick(maples), new Vector3(-6.4f, groundY, -0.9f), 0.76f, -40f);
            Place("Log_01", new Vector3(-5.9f, groundY, 0.0f), 0.72f, 25f);
            Place("Mashroom_05", new Vector3(-5.4f, groundY, 0.3f), 0.50f, 0f);
            Place("Mashroom_02", new Vector3(-5.4f, groundY, -0.3f), 0.48f, -20f);
            Place("HardRock_11", new Vector3(-6.3f, groundY, 0.0f), 0.54f, 10f);
        }

        // South Foreground: Low mossy stones & woodland fungi
        Place("SoftRock_08", new Vector3(-5.2f, groundY, -5.4f), 0.36f, 15f);
        Place(Pick(mushrooms), new Vector3(-4.8f, groundY, -5.5f), 0.34f, 0f);
        Place("HardRock_10", new Vector3(0.8f, groundY, -5.8f), 0.36f, -35f);
        Place("Bush_04", new Vector3(-0.6f, groundY, -5.6f), 0.32f, 20f);

        // East Runway Gateway: Golden maple gate with mossy rock pillars
        Place("HardRock_10", new Vector3(5.4f, groundY, exitZ + 1.85f), 0.48f, 20f);
        Place("SoftRock_08", new Vector3(5.4f, groundY, exitZ - 1.85f), 0.48f, -20f);
        Place(Pick(maples), new Vector3(6.7f, groundY, exitZ + 2.00f), 0.65f, 25f);
        Place(Pick(maples), new Vector3(6.7f, groundY, exitZ - 2.00f), 0.65f, -25f);
    }

    // ------------------------------------------------------------------------
    // BIOME 4: FROSTPEAK WINTER TUNDRA
    // Subarctic alpine slopes, heavy snow-laden spruce, frosted granite
    // ------------------------------------------------------------------------
    private void BuildFrostpeakWinterBiome(
        int stage, float groundY, float exitZ, System.Random rnd,
        System.Func<string[], string> Pick, System.Action<string, Vector3, float, float> Place)
    {
        string[] snowPines = { "Tree_09_Winter", "Tree_23_Winter", "Tree_27_Winter", "Tree_30_Winter", "Tree_34_Winter" };
        string[] companions = { "Tree_01_Winter", "Tree_03_Winter", "Tree_14_Winter" };
        string[] frostRocks = { "HardRock_10", "HardRock_12", "HardRock_13", "HardRock_38" };
        string[] snowDetails = { "SoftRock_21", "Bush_06", "SoftRock_11" };

        // North Skyline: High mountain snowbreak
        float pineScale = 0.70f + (stage / 20f) * 0.16f;
        Place(Pick(snowPines), new Vector3(-6.2f, groundY, 6.4f), pineScale, 30f);
        Place(Pick(companions), new Vector3(-4.7f, groundY, 6.7f), pineScale * 0.85f, -25f);
        Place(Pick(frostRocks), new Vector3(-5.4f, groundY, 5.8f), 0.54f, 45f);
        Place(Pick(snowPines), new Vector3(-0.4f, groundY, 6.7f), pineScale * 0.95f, 10f);
        Place(Pick(companions), new Vector3(1.5f, groundY, 6.5f), pineScale * 0.80f, -35f);
        Place(Pick(snowPines), new Vector3(5.9f, groundY, 6.3f), pineScale * 0.90f, 40f);
        Place(Pick(frostRocks), new Vector3(5.1f, groundY, 5.7f), 0.50f, 75f);

        // Ground Frost Details
        Place(Pick(snowDetails), new Vector3(-5.0f, groundY, 5.4f), 0.40f, 0f);
        Place(Pick(snowDetails), new Vector3(-0.8f, groundY, 5.5f), 0.38f, 20f);
        Place("Bush_06", new Vector3(1.2f, groundY, 5.4f), 0.40f, -10f);

        // West Flank Signature Diorama: Alpine Glacial Cairn
        if (stage < 7)
        {
            // Early Outskirts: Frosted Alpine Pine & Cairn
            Place(Pick(snowPines), new Vector3(-6.4f, groundY, 0.7f), 0.72f, 20f);
            Place("HardRock_38", new Vector3(-5.8f, groundY, -0.2f), 0.54f, 40f);
            Place("Bush_06", new Vector3(-5.3f, groundY, 0.5f), 0.40f, 0f);
            Place("SoftRock_21", new Vector3(-5.4f, groundY, -0.6f), 0.42f, 15f);
        }
        else if (stage < 14)
        {
            // Mid Stage: Twin Frosted Pines & Granite Slabs
            Place(Pick(snowPines), new Vector3(-6.6f, groundY, 0.9f), 0.78f, 15f);
            Place(Pick(companions), new Vector3(-6.3f, groundY, -0.9f), 0.62f, -30f);
            Place("HardRock_12", new Vector3(-5.7f, groundY, 0.0f), 0.58f, 50f);
            Place("HardRock_38", new Vector3(-6.1f, groundY, -0.3f), 0.52f, -15f);
            Place("Bush_06", new Vector3(-5.3f, groundY, 0.3f), 0.42f, 0f);
        }
        else
        {
            // Late Stage Finale: Mountain Summit Pass
            Place(Pick(snowPines), new Vector3(-6.7f, groundY, 0.9f), 0.84f, 10f);
            Place(Pick(snowPines), new Vector3(-6.5f, groundY, -0.9f), 0.80f, -25f);
            Place("HardRock_13", new Vector3(-5.8f, groundY, 0.1f), 0.64f, 35f);
            Place("HardRock_38", new Vector3(-6.1f, groundY, -0.4f), 0.58f, -40f);
            Place("Bush_06", new Vector3(-5.3f, groundY, -0.2f), 0.44f, 10f);
        }

        // South Foreground: Low snow-covered stones & alpine shrubs
        Place("SoftRock_21", new Vector3(-5.1f, groundY, -5.4f), 0.36f, 20f);
        Place("Bush_06", new Vector3(-4.7f, groundY, -5.5f), 0.34f, 0f);
        Place("HardRock_10", new Vector3(0.9f, groundY, -5.8f), 0.36f, -30f);
        Place("SoftRock_11", new Vector3(-0.7f, groundY, -5.6f), 0.32f, 15f);

        // East Runway Gateway: Frosted stone gate & towering snow pines
        Place("HardRock_12", new Vector3(5.4f, groundY, exitZ + 1.85f), 0.50f, 20f);
        Place("HardRock_38", new Vector3(5.4f, groundY, exitZ - 1.85f), 0.50f, -20f);
        Place(Pick(snowPines), new Vector3(6.7f, groundY, exitZ + 2.05f), 0.66f, 25f);
        Place(Pick(snowPines), new Vector3(6.7f, groundY, exitZ - 2.05f), 0.66f, -25f);
    }

    // ------------------------------------------------------------------------
    // BIOME 5: DEEP PINE WILDWOOD
    // Pacific Northwest coniferous forest, mossy nurse logs, lush ferns
    // ------------------------------------------------------------------------
    private void BuildPineWildwoodBiome(
        int stage, float groundY, float exitZ, System.Random rnd,
        System.Func<string[], string> Pick, System.Action<string, Vector3, float, float> Place)
    {
        string[] conifers = { "Tree_01_Spring", "Tree_03_Spring", "Tree_09_Spring", "Tree_12_Spring", "Tree_14_Spring" };
        string[] companions = { "Tree_05_Spring", "Tree_09_Spring", "Tree_14_Spring" };
        string[] boulders = { "HardRock_08", "HardRock_20", "SoftRock_04", "SoftRock_16" };
        string[] ferns = { "Foliage_01", "Foliage_04", "Bush_03", "Bush_05" };
        string[] fallenWood = { "Log_02", "Log_03", "TreeTrunk_05" };

        // North Skyline: Deep coniferous timber wall
        float pineScale = 0.72f + (stage / 20f) * 0.16f;
        Place(Pick(conifers), new Vector3(-6.2f, groundY, 6.4f), pineScale, 30f);
        Place(Pick(companions), new Vector3(-4.7f, groundY, 6.7f), pineScale * 0.85f, -20f);
        Place(Pick(boulders), new Vector3(-5.4f, groundY, 5.8f), 0.52f, 40f);
        Place(Pick(conifers), new Vector3(-0.4f, groundY, 6.7f), pineScale * 0.95f, 15f);
        Place(Pick(companions), new Vector3(1.5f, groundY, 6.5f), pineScale * 0.80f, -30f);
        Place(Pick(conifers), new Vector3(5.9f, groundY, 6.3f), pineScale * 0.90f, 45f);
        Place(Pick(boulders), new Vector3(5.1f, groundY, 5.7f), 0.48f, 70f);

        // Forest Understory Ferns
        Place(Pick(ferns), new Vector3(-5.0f, groundY, 5.4f), 0.40f, 0f);
        Place(Pick(ferns), new Vector3(-0.8f, groundY, 5.5f), 0.38f, 25f);
        Place(Pick(ferns), new Vector3(1.2f, groundY, 5.4f), 0.38f, -15f);

        // West Flank Signature Diorama: Old-Growth Timber Clearing
        if (stage < 7)
        {
            Place(Pick(conifers), new Vector3(-6.4f, groundY, 0.7f), 0.74f, 20f);
            Place("TreeTrunk_05", new Vector3(-5.8f, groundY, -0.2f), 0.52f, 35f);
            Place("Bush_03", new Vector3(-5.3f, groundY, 0.5f), 0.42f, 0f);
            Place("SoftRock_04", new Vector3(-5.5f, groundY, -0.6f), 0.44f, 15f);
        }
        else if (stage < 14)
        {
            Place(Pick(conifers), new Vector3(-6.6f, groundY, 0.8f), 0.78f, 15f);
            Place("Log_02", new Vector3(-6.1f, groundY, -0.6f), 0.62f, -25f);
            Place("TreeTrunk_05", new Vector3(-5.7f, groundY, 0.1f), 0.56f, 40f);
            Place("Foliage_01", new Vector3(-5.3f, groundY, 0.4f), 0.40f, 0f);
            Place("HardRock_08", new Vector3(-6.0f, groundY, 0.6f), 0.50f, -10f);
        }
        else
        {
            Place(Pick(conifers), new Vector3(-6.7f, groundY, 0.9f), 0.85f, 10f);
            Place(Pick(conifers), new Vector3(-6.4f, groundY, -0.9f), 0.80f, -30f);
            Place("Log_03", new Vector3(-5.8f, groundY, 0.0f), 0.68f, 20f);
            Place("TreeTrunk_05", new Vector3(-6.2f, groundY, 0.4f), 0.60f, -15f);
            Place("Foliage_04", new Vector3(-5.3f, groundY, -0.3f), 0.42f, 0f);
        }

        // South Foreground: Low mossy boulders & wild ferns
        Place("SoftRock_04", new Vector3(-5.1f, groundY, -5.4f), 0.36f, 20f);
        Place("Foliage_01", new Vector3(-4.7f, groundY, -5.5f), 0.34f, 0f);
        Place("HardRock_08", new Vector3(0.9f, groundY, -5.8f), 0.36f, -30f);
        Place("Bush_05", new Vector3(-0.7f, groundY, -5.6f), 0.32f, 15f);

        // East Runway Gateway: Deep evergreen timber gateway
        Place("HardRock_08", new Vector3(5.4f, groundY, exitZ + 1.85f), 0.50f, 20f);
        Place("HardRock_20", new Vector3(5.4f, groundY, exitZ - 1.85f), 0.50f, -20f);
        Place(Pick(conifers), new Vector3(6.7f, groundY, exitZ + 2.05f), 0.68f, 25f);
        Place(Pick(conifers), new Vector3(6.7f, groundY, exitZ - 2.05f), 0.68f, -25f);
    }

    // ------------------------------------------------------------------------
    // BIOME 6: RED ROCK CANYON BADLANDS
    // Towering terracotta sandstone monoliths, dry briars, desert scree
    // ------------------------------------------------------------------------
    private void BuildRedRockCanyonBiome(
        int stage, float groundY, float exitZ, System.Random rnd,
        System.Func<string[], string> Pick, System.Action<string, Vector3, float, float> Place)
    {
        string[] giantMonoliths = { "HardRock_01", "HardRock_03", "HardRock_07", "HardRock_15", "HardRock_25" };
        string[] companionSlabs = { "HardRock_09", "HardRock_17", "HardRock_22" };
        string[] canyonBoulders = { "HardRock_04", "HardRock_14", "HardRock_28", "SoftRock_06" };
        string[] briars = { "Thorns_01", "Thorns_03", "Thorns_07" };
        string[] bunchGrass = { "Grass_28", "Grass_32" };

        // North Skyline: Red sandstone mountain wall
        float rockScale = 0.74f + (stage / 20f) * 0.18f;
        Place(Pick(giantMonoliths), new Vector3(-6.2f, groundY, 6.4f), rockScale, 45f);
        Place(Pick(companionSlabs), new Vector3(-4.6f, groundY, 6.7f), rockScale * 0.85f, -30f);
        Place(Pick(canyonBoulders), new Vector3(-5.3f, groundY, 5.8f), 0.54f, 15f);
        Place(Pick(giantMonoliths), new Vector3(-0.3f, groundY, 6.7f), rockScale * 0.95f, 10f);
        Place(Pick(companionSlabs), new Vector3(1.5f, groundY, 6.5f), rockScale * 0.80f, -40f);
        Place(Pick(giantMonoliths), new Vector3(5.9f, groundY, 6.3f), rockScale * 0.90f, 60f);
        Place(Pick(canyonBoulders), new Vector3(5.0f, groundY, 5.7f), 0.52f, -15f);

        // Canyon Floor Briars & Scrub
        Place(Pick(briars), new Vector3(-5.0f, groundY, 5.4f), 0.40f, 0f);
        Place(Pick(bunchGrass), new Vector3(-0.8f, groundY, 5.5f), 0.38f, 20f);
        Place(Pick(briars), new Vector3(1.2f, groundY, 5.4f), 0.38f, -10f);

        // West Flank Signature Diorama: Red Rock Spires & Dry Wash
        if (stage < 7)
        {
            Place("HardRock_01", new Vector3(-6.3f, groundY, 0.6f), 0.72f, 35f);
            Place("HardRock_04", new Vector3(-5.8f, groundY, -0.4f), 0.52f, -20f);
            Place("Thorns_03", new Vector3(-5.4f, groundY, 0.3f), 0.40f, 0f);
            Place("Grass_28", new Vector3(-5.2f, groundY, -0.1f), 0.36f, 0f);
        }
        else if (stage < 14)
        {
            Place("HardRock_15", new Vector3(-6.5f, groundY, 0.8f), 0.78f, 40f);
            Place("HardRock_07", new Vector3(-6.1f, groundY, -0.7f), 0.64f, -30f);
            Place("Thorns_07", new Vector3(-5.5f, groundY, 0.1f), 0.42f, 15f);
            Place("HardRock_14", new Vector3(-5.8f, groundY, 0.4f), 0.50f, -10f);
            Place("Grass_32", new Vector3(-5.2f, groundY, -0.3f), 0.38f, 0f);
        }
        else
        {
            Place("HardRock_25", new Vector3(-6.6f, groundY, 0.9f), 0.86f, 20f);
            Place("HardRock_01", new Vector3(-6.3f, groundY, -0.9f), 0.80f, -40f);
            Place("HardRock_03", new Vector3(-5.8f, groundY, 0.1f), 0.62f, 15f);
            Place("Thorns_01", new Vector3(-5.4f, groundY, 0.4f), 0.44f, 0f);
            Place("Thorns_03", new Vector3(-5.4f, groundY, -0.4f), 0.42f, -15f);
        }

        // South Foreground: Low sandstone slabs & dry bunchgrass
        Place("HardRock_04", new Vector3(-5.1f, groundY, -5.4f), 0.36f, 25f);
        Place("Thorns_01", new Vector3(-4.7f, groundY, -5.5f), 0.32f, 0f);
        Place("HardRock_14", new Vector3(0.9f, groundY, -5.8f), 0.36f, -35f);
        Place("Grass_28", new Vector3(-0.7f, groundY, -5.6f), 0.32f, 15f);

        // East Runway Gateway: Colossal twin red-rock towers
        Place("HardRock_01", new Vector3(5.4f, groundY, exitZ + 1.85f), 0.55f, 30f);
        Place("HardRock_15", new Vector3(5.4f, groundY, exitZ - 1.85f), 0.55f, -30f);
        Place("HardRock_03", new Vector3(6.8f, groundY, exitZ + 2.10f), 0.68f, 15f);
        Place("HardRock_25", new Vector3(6.8f, groundY, exitZ - 2.10f), 0.68f, -15f);
    }

    // ------------------------------------------------------------------------
    // BIOME 7: MANGROVE BAYOU WETLANDS
    // Tangled root buttresses, hollow swamp trunks, weeping jungle ferns
    // ------------------------------------------------------------------------
    private void BuildMangroveBayouBiome(
        int stage, float groundY, float exitZ, System.Random rnd,
        System.Func<string[], string> Pick, System.Action<string, Vector3, float, float> Place)
    {
        string[] mangroveRoots = { "TreeTrunk_22", "TreeTrunk_28", "TreeTrunk_35", "TreeTrunk_44", "TreeTrunk_50" };
        string[] swampStumps = { "TreeTrunk_08", "TreeTrunk_14", "TreeTrunk_19" };
        string[] marshStones = { "SoftRock_14", "SoftRock_18", "SoftRock_26", "HardRock_30" };
        string[] marshFoliage = { "Foliage_02", "Foliage_06", "Plant_Stem_01", "Plant_Stem_03" };
        string[] swampCover = { "Log_05", "Mashroom_04", "Grass_38" };

        // North Skyline: Tangled mangrove canopy and ancient stilt roots
        float rootScale = 0.72f + (stage / 20f) * 0.16f;
        Place(Pick(mangroveRoots), new Vector3(-6.2f, groundY, 6.4f), rootScale, 25f);
        Place(Pick(swampStumps), new Vector3(-4.7f, groundY, 6.7f), rootScale * 0.85f, -20f);
        Place(Pick(marshStones), new Vector3(-5.3f, groundY, 5.8f), 0.50f, 40f);
        Place(Pick(mangroveRoots), new Vector3(-0.4f, groundY, 6.7f), rootScale * 0.95f, 15f);
        Place(Pick(swampStumps), new Vector3(1.5f, groundY, 6.5f), rootScale * 0.80f, -30f);
        Place(Pick(mangroveRoots), new Vector3(5.9f, groundY, 6.3f), rootScale * 0.90f, 45f);
        Place(Pick(marshStones), new Vector3(5.1f, groundY, 5.7f), 0.48f, -25f);

        // Marsh Floor Ferns & Creeping Stems
        Place(Pick(marshFoliage), new Vector3(-5.0f, groundY, 5.4f), 0.40f, 0f);
        Place(Pick(swampCover), new Vector3(-0.8f, groundY, 5.5f), 0.40f, 20f);
        Place(Pick(marshFoliage), new Vector3(1.2f, groundY, 5.4f), 0.38f, -15f);

        // West Flank Signature Diorama: Gnarled Mangrove Lair
        if (stage < 7)
        {
            Place("TreeTrunk_28", new Vector3(-6.3f, groundY, 0.5f), 0.70f, 30f);
            Place("Log_05", new Vector3(-5.8f, groundY, -0.4f), 0.56f, 15f);
            Place("Foliage_02", new Vector3(-5.3f, groundY, 0.3f), 0.40f, 0f);
            Place("SoftRock_14", new Vector3(-5.5f, groundY, -0.6f), 0.44f, -20f);
        }
        else if (stage < 14)
        {
            Place("TreeTrunk_44", new Vector3(-6.5f, groundY, 0.7f), 0.76f, 35f);
            Place("TreeTrunk_22", new Vector3(-6.1f, groundY, -0.7f), 0.62f, -40f);
            Place("Log_05", new Vector3(-5.6f, groundY, 0.0f), 0.58f, 20f);
            Place("Foliage_06", new Vector3(-5.3f, groundY, 0.4f), 0.42f, 0f);
            Place("Plant_Stem_01", new Vector3(-5.4f, groundY, -0.4f), 0.40f, 25f);
            Place("Mashroom_04", new Vector3(-5.1f, groundY, -0.1f), 0.38f, 0f);
        }
        else
        {
            Place("TreeTrunk_50", new Vector3(-6.6f, groundY, 0.8f), 0.82f, 20f);
            Place("TreeTrunk_44", new Vector3(-6.4f, groundY, -0.8f), 0.78f, -30f);
            Place("TreeTrunk_35", new Vector3(-5.8f, groundY, 0.0f), 0.65f, 15f);
            Place("Log_05", new Vector3(-6.1f, groundY, 0.4f), 0.60f, -25f);
            Place("Foliage_02", new Vector3(-5.3f, groundY, -0.3f), 0.42f, 0f);
        }

        // South Foreground: Waterlogged pebbles & marsh reeds
        Place("SoftRock_18", new Vector3(-5.1f, groundY, -5.4f), 0.36f, 20f);
        Place("Grass_38", new Vector3(-4.7f, groundY, -5.5f), 0.34f, 0f);
        Place("HardRock_30", new Vector3(0.9f, groundY, -5.8f), 0.36f, -30f);
        Place("Plant_Stem_03", new Vector3(-0.7f, groundY, -5.6f), 0.32f, 15f);

        // East Runway Gateway: Stilt root buttresses framing exit
        Place("TreeTrunk_28", new Vector3(5.4f, groundY, exitZ + 1.85f), 0.52f, 25f);
        Place("TreeTrunk_44", new Vector3(5.4f, groundY, exitZ - 1.85f), 0.52f, -25f);
        Place("TreeTrunk_22", new Vector3(6.7f, groundY, exitZ + 2.05f), 0.65f, 20f);
        Place("TreeTrunk_35", new Vector3(6.7f, groundY, exitZ - 2.05f), 0.65f, -20f);
    }

    // ------------------------------------------------------------------------
    // BIOME 8: TROPICAL CORAL COAST
    // Coastal reef lagoon, branching staghorns, brain corals, beach pebbles
    // ------------------------------------------------------------------------
    private void BuildCoralCoastBiome(
        int stage, float groundY, float exitZ, System.Random rnd,
        System.Func<string[], string> Pick, System.Action<string, Vector3, float, float> Place)
    {
        string[] coralSpires = { "Coral_03", "Coral_08", "Coral_15", "Coral_22", "Coral_30" };
        string[] seaFans = { "Coral_01", "Coral_06", "Coral_12", "Coral_18" };
        string[] beachRocks = { "SoftRock_05", "SoftRock_10", "SoftRock_22", "SoftRock_28" };
        string[] lagoonDetails = { "Coral_02", "Coral_07", "Coral_14", "SoftRock_30" };

        // North Skyline: Marine coral garden reef wall
        float coralScale = 0.70f + (stage / 20f) * 0.16f;
        Place(Pick(coralSpires), new Vector3(-6.2f, groundY, 6.4f), coralScale, 30f);
        Place(Pick(seaFans), new Vector3(-4.7f, groundY, 6.7f), coralScale * 0.85f, -20f);
        Place(Pick(beachRocks), new Vector3(-5.3f, groundY, 5.8f), 0.50f, 40f);
        Place(Pick(coralSpires), new Vector3(-0.4f, groundY, 6.7f), coralScale * 0.95f, 15f);
        Place(Pick(seaFans), new Vector3(1.5f, groundY, 6.5f), coralScale * 0.80f, -30f);
        Place(Pick(coralSpires), new Vector3(5.9f, groundY, 6.3f), coralScale * 0.90f, 45f);
        Place(Pick(beachRocks), new Vector3(5.1f, groundY, 5.7f), 0.48f, 65f);

        // Lagoon Shore Details
        Place(Pick(lagoonDetails), new Vector3(-5.0f, groundY, 5.4f), 0.40f, 0f);
        Place(Pick(lagoonDetails), new Vector3(-0.8f, groundY, 5.5f), 0.38f, 25f);
        Place(Pick(seaFans), new Vector3(1.2f, groundY, 5.4f), 0.38f, -15f);

        // West Flank Signature Diorama: Coral Lagoon Sanctuary
        if (stage < 7)
        {
            Place("Coral_08", new Vector3(-6.3f, groundY, 0.5f), 0.70f, 25f);
            Place("Coral_01", new Vector3(-5.8f, groundY, -0.4f), 0.55f, -20f);
            Place("SoftRock_10", new Vector3(-5.4f, groundY, 0.2f), 0.44f, 10f);
            Place("Coral_07", new Vector3(-5.3f, groundY, -0.6f), 0.38f, 0f);
        }
        else if (stage < 14)
        {
            Place("Coral_22", new Vector3(-6.5f, groundY, 0.7f), 0.76f, 30f);
            Place("Coral_08", new Vector3(-6.1f, groundY, -0.7f), 0.64f, -35f);
            Place("Coral_03", new Vector3(-5.6f, groundY, 0.1f), 0.56f, 40f);
            Place("SoftRock_28", new Vector3(-5.4f, groundY, -0.4f), 0.46f, 15f);
            Place("Coral_14", new Vector3(-5.2f, groundY, 0.4f), 0.38f, 0f);
        }
        else
        {
            Place("Coral_30", new Vector3(-6.6f, groundY, 0.8f), 0.82f, 15f);
            Place("Coral_22", new Vector3(-6.4f, groundY, -0.8f), 0.78f, -25f);
            Place("Coral_15", new Vector3(-5.8f, groundY, 0.0f), 0.65f, 20f);
            Place("Coral_06", new Vector3(-5.4f, groundY, 0.4f), 0.44f, 0f);
            Place("SoftRock_22", new Vector3(-5.4f, groundY, -0.4f), 0.46f, -10f);
        }

        // South Foreground: Smooth sunbleached beach pebbles & sea fans
        Place("SoftRock_05", new Vector3(-5.1f, groundY, -5.4f), 0.36f, 20f);
        Place("Coral_01", new Vector3(-4.7f, groundY, -5.5f), 0.34f, 0f);
        Place("SoftRock_22", new Vector3(0.9f, groundY, -5.8f), 0.36f, -30f);
        Place("Coral_07", new Vector3(-0.7f, groundY, -5.6f), 0.32f, 15f);

        // East Runway Gateway: Staghorn coral towers framing the finish line
        Place("Coral_08", new Vector3(5.4f, groundY, exitZ + 1.85f), 0.52f, 25f);
        Place("Coral_22", new Vector3(5.4f, groundY, exitZ - 1.85f), 0.52f, -25f);
        Place("Coral_03", new Vector3(6.7f, groundY, exitZ + 2.05f), 0.65f, 20f);
        Place("Coral_30", new Vector3(6.7f, groundY, exitZ - 2.05f), 0.65f, -20f);
    }

    // ------------------------------------------------------------------------
    // BIOME 9: VOLCANIC BASALT RIDGE
    // Jagged obsidian columns, scorched timber stumps, volcanic scree
    // ------------------------------------------------------------------------
    private void BuildVolcanicRidgeBiome(
        int stage, float groundY, float exitZ, System.Random rnd,
        System.Func<string[], string> Pick, System.Action<string, Vector3, float, float> Place)
    {
        string[] basaltMonoliths = { "HardRock_48", "HardRock_52", "HardRock_55", "HardRock_58", "HardRock_60" };
        string[] companionBasalt = { "HardRock_35", "HardRock_42", "HardRock_46" };
        string[] volcanicTeeth = { "HardRock_37", "HardRock_44", "HardRock_50", "HardRock_56" };
        string[] charredStumps = { "TreeTrunk_02", "TreeTrunk_11" };
        string[] volcanicThorns = { "Thorns_05", "Thorns_10", "Thorns_12" };

        // North Skyline: Colossal basalt column ridge
        float basaltScale = 0.74f + (stage / 20f) * 0.18f;
        Place(Pick(basaltMonoliths), new Vector3(-6.2f, groundY, 6.4f), basaltScale, 45f);
        Place(Pick(companionBasalt), new Vector3(-4.6f, groundY, 6.7f), basaltScale * 0.85f, -30f);
        Place(Pick(volcanicTeeth), new Vector3(-5.3f, groundY, 5.8f), 0.54f, 15f);
        Place(Pick(basaltMonoliths), new Vector3(-0.3f, groundY, 6.7f), basaltScale * 0.95f, 10f);
        Place(Pick(companionBasalt), new Vector3(1.5f, groundY, 6.5f), basaltScale * 0.80f, -40f);
        Place(Pick(basaltMonoliths), new Vector3(5.9f, groundY, 6.3f), basaltScale * 0.90f, 60f);
        Place(Pick(volcanicTeeth), new Vector3(5.0f, groundY, 5.7f), 0.52f, -15f);

        // Ground Ash Briars & Charred Stumps
        Place(Pick(volcanicThorns), new Vector3(-5.0f, groundY, 5.4f), 0.40f, 0f);
        Place(Pick(charredStumps), new Vector3(-0.8f, groundY, 5.5f), 0.42f, 20f);
        Place(Pick(volcanicThorns), new Vector3(1.2f, groundY, 5.4f), 0.38f, -10f);

        // West Flank Signature Diorama: Caldera Outcropping & Scorched Timber
        if (stage < 7)
        {
            Place("HardRock_48", new Vector3(-6.3f, groundY, 0.6f), 0.72f, 35f);
            Place("TreeTrunk_02", new Vector3(-5.8f, groundY, -0.4f), 0.48f, 20f);
            Place("Thorns_05", new Vector3(-5.3f, groundY, 0.2f), 0.38f, 0f);
            Place("HardRock_37", new Vector3(-5.5f, groundY, -0.6f), 0.46f, -15f);
        }
        else if (stage < 14)
        {
            Place("HardRock_55", new Vector3(-6.5f, groundY, 0.8f), 0.78f, 40f);
            Place("HardRock_48", new Vector3(-6.1f, groundY, -0.7f), 0.66f, -45f);
            Place("TreeTrunk_02", new Vector3(-5.7f, groundY, 0.0f), 0.50f, 20f);
            Place("TreeTrunk_11", new Vector3(-5.4f, groundY, 0.4f), 0.44f, -15f);
            Place("Thorns_10", new Vector3(-5.2f, groundY, -0.3f), 0.38f, 10f);
        }
        else
        {
            Place("HardRock_60", new Vector3(-6.6f, groundY, 0.9f), 0.86f, 25f);
            Place("HardRock_55", new Vector3(-6.4f, groundY, -0.9f), 0.80f, -35f);
            Place("HardRock_52", new Vector3(-5.8f, groundY, 0.1f), 0.64f, 15f);
            Place("TreeTrunk_02", new Vector3(-5.4f, groundY, 0.4f), 0.50f, 0f);
            Place("Thorns_12", new Vector3(-5.3f, groundY, -0.4f), 0.42f, -20f);
        }

        // South Foreground: Low jagged basalt teeth & scorched briars
        Place("HardRock_37", new Vector3(-5.1f, groundY, -5.4f), 0.36f, 25f);
        Place("Thorns_05", new Vector3(-4.7f, groundY, -5.5f), 0.32f, 0f);
        Place("HardRock_44", new Vector3(0.9f, groundY, -5.8f), 0.36f, -35f);
        Place("TreeTrunk_02", new Vector3(-0.7f, groundY, -5.6f), 0.34f, 15f);

        // East Runway Gateway: Colossal obsidian monolith towers
        Place("HardRock_55", new Vector3(5.4f, groundY, exitZ + 1.85f), 0.56f, 30f);
        Place("HardRock_58", new Vector3(5.4f, groundY, exitZ - 1.85f), 0.56f, -30f);
        Place("HardRock_48", new Vector3(6.8f, groundY, exitZ + 2.10f), 0.70f, 20f);
        Place("HardRock_60", new Vector3(6.8f, groundY, exitZ - 2.10f), 0.70f, -20f);
    }

    private void SpawnPuzzleVehicles()
    {
        for (int i = 0; i < puzzle.vehicles.Count; i++)
        {
            VehicleDefinition definition = puzzle.vehicles[i];
            VehicleRuntime runtime = CreateVehicle(definition, i);
            vehicles.Add(runtime);
            vehicleByCollider[runtime.hitbox] = runtime;
        }
    }

    private void FocusFirstMovableVehicle()
    {
        focusedVehicle = null;

        for (int i = 0; i < vehicles.Count; i++)
        {
            int min;
            int max;
            GetRuntimeBounds(vehicles[i], out min, out max);

            if (min < vehicles[i].start || max > vehicles[i].start)
            {
                focusedVehicle = vehicles[i];
                return;
            }
        }
    }

    private void CreateDetailedWheel(Transform parent, Vector3 localPosition, Material tireMat, Material rimMat, VehicleRuntime runtime = null)
    {
        GameObject wheelPivot = new GameObject("WheelPivot");
        wheelPivot.transform.SetParent(parent, false);
        wheelPivot.transform.localPosition = localPosition;
        if (runtime != null)
            runtime.wheels.Add(wheelPivot.transform);

        // 1. Chunky Rubber Tire
        GameObject tire = CreatePrimitive(PrimitiveType.Cylinder, "Tire", wheelPivot.transform,
            Vector3.zero, new Vector3(0.38f, 0.05f, 0.38f), tireMat, false);
        tire.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

        // 2. Metallic Alloy Rim
        float signZ = localPosition.z >= 0 ? 1f : -1f;
        GameObject rim = CreatePrimitive(PrimitiveType.Cylinder, "Rim", wheelPivot.transform,
            new Vector3(0f, 0f, signZ * 0.008f),
            new Vector3(0.26f, 0.053f, 0.26f), rimMat, false);
        rim.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

        // 3. Center Hub Cap
        Material hubMat = MakeMaterial(new Color(0.14f, 0.15f, 0.18f), 0.9f, 0.6f);
        GameObject hub = CreatePrimitive(PrimitiveType.Cylinder, "HubCap", wheelPivot.transform,
            new Vector3(0f, 0f, signZ * 0.015f),
            new Vector3(0.09f, 0.056f, 0.09f), hubMat, false);
        hub.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
    }

    private void BuildHeroCar(Transform root, float length, float width, Material bodyMat, Material glassMat, Material darkMat, Material chromeMat, HeroSkinDefinition skin = null)
    {
        if (skin == null) skin = GetEquippedSkin();
        Material xenonHeadlight = MakeEmissiveMaterial(new Color(0.96f, 0.98f, 1.0f), new Color(0.90f, 0.96f, 1.0f), 2.2f);
        Material ledTaillight = MakeEmissiveMaterial(new Color(0.96f, 0.08f, 0.08f), new Color(1.0f, 0.05f, 0.05f), 2.2f);
        Material carbonRoofMat = MakeMaterial(new Color(0.06f, 0.06f, 0.08f), 0.35f, 0.85f);

        // 1. Aerodynamic Lower Splitter & Ground Effects
        CreateBox("Chassis Trim", root,
            new Vector3(0f, -0.05f, 0f),
            new Vector3(length + 0.02f, 0.10f, width * 0.96f),
            darkMat, false);

        // 2. Sculpted Lower Body
        CreateBox("Lower Body", root,
            new Vector3(0f, 0.10f, 0f),
            new Vector3(length, 0.24f, width * 0.92f),
            bodyMat, false);

        // 3. Tapered Front Hood
        CreateBox("Hood", root,
            new Vector3(length * 0.28f, 0.20f, 0f),
            new Vector3(length * 0.40f, 0.10f, width * 0.86f),
            bodyMat, false);

        // 4. Slanted Cabin (Tinted Glass)
        CreateBox("Cabin Glass", root,
            new Vector3(-length * 0.06f, 0.34f, 0f),
            new Vector3(length * 0.48f, 0.24f, width * 0.78f),
            glassMat, false);

        // 5. Sleek Contrasting Roof Cap
        CreateBox("Roof Cap", root,
            new Vector3(-length * 0.06f, 0.465f, 0f),
            new Vector3(length * 0.40f, 0.035f, width * 0.72f),
            carbonRoofMat, false);

        // 6. Shark Fin Antenna
        GameObject fin = CreateBox("Shark Fin", root,
            new Vector3(-length * 0.22f, 0.505f, 0f),
            new Vector3(0.08f, 0.065f, 0.022f),
            carbonRoofMat, false);
        fin.transform.localRotation = Quaternion.Euler(-18f, 0f, 0f);

        // 7. Sporty Rear Racing Wing (Spoiler)
        CreateBox("Wing Strut L", root,
            new Vector3(-length * 0.44f, 0.33f, width * 0.28f),
            new Vector3(0.035f, 0.22f, 0.03f),
            darkMat, false);
        CreateBox("Wing Strut R", root,
            new Vector3(-length * 0.44f, 0.33f, -width * 0.28f),
            new Vector3(0.035f, 0.22f, 0.03f),
            darkMat, false);
        CreateBox("Wing Blade", root,
            new Vector3(-length * 0.45f, 0.44f, 0f),
            new Vector3(0.12f, 0.035f, width * 0.88f),
            carbonRoofMat, false);

        // 8. Front Grille
        CreateBox("Front Grille", root,
            new Vector3(length * 0.505f, 0.10f, 0f),
            new Vector3(0.02f, 0.12f, width * 0.46f),
            darkMat, false);

        // 9. Dual Xenon LED Headlights
        float headZ = width * 0.32f;
        CreateBox("Headlight L", root,
            new Vector3(length * 0.502f, 0.16f, headZ),
            new Vector3(0.025f, 0.075f, 0.15f),
            xenonHeadlight, false);
        CreateBox("Headlight R", root,
            new Vector3(length * 0.502f, 0.16f, -headZ),
            new Vector3(0.025f, 0.075f, 0.15f),
            xenonHeadlight, false);

        // 10. Dual Crimson LED Taillights
        float tailZ = width * 0.33f;
        CreateBox("Taillight L", root,
            new Vector3(-length * 0.502f, 0.16f, tailZ),
            new Vector3(0.025f, 0.075f, 0.16f),
            ledTaillight, false);
        CreateBox("Taillight R", root,
            new Vector3(-length * 0.502f, 0.16f, -tailZ),
            new Vector3(0.025f, 0.075f, 0.16f),
            ledTaillight, false);

        // 11. Dual Chrome Exhaust Tips
        CreatePrimitive(PrimitiveType.Cylinder, "Exhaust L", root,
            new Vector3(-length * 0.506f, -0.04f, width * 0.20f),
            new Vector3(0.05f, 0.03f, 0.05f),
            chromeMat, false).transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
        CreatePrimitive(PrimitiveType.Cylinder, "Exhaust R", root,
            new Vector3(-length * 0.506f, -0.04f, -width * 0.20f),
            new Vector3(0.05f, 0.03f, 0.05f),
            chromeMat, false).transform.localRotation = Quaternion.Euler(0f, 0f, 90f);

        // 12. Side-View Mirrors
        float mirX = length * 0.12f;
        float mirZ = width * 0.45f;
        CreateBox("Mirror L", root,
            new Vector3(mirX, 0.28f, mirZ),
            new Vector3(0.07f, 0.055f, 0.065f),
            bodyMat, false);
        CreateBox("Mirror R", root,
            new Vector3(mirX, 0.28f, -mirZ),
            new Vector3(0.07f, 0.055f, 0.065f),
            bodyMat, false);

        // 13. Skin Customizations (Stripes, Taxi Sign, Police Lightbar, Underglow)
        if (skin != null)
        {
            if (skin.hasStripes)
            {
                Material stripeMat = MakeMaterial(skin.accentColor, 0.15f, 0.85f);
                CreateBox("RacingStripeL", root, new Vector3(length * 0.28f, 0.252f, width * 0.08f), new Vector3(length * 0.40f, 0.006f, width * 0.055f), stripeMat, false);
                CreateBox("RacingStripeR", root, new Vector3(length * 0.28f, 0.252f, -width * 0.08f), new Vector3(length * 0.40f, 0.006f, width * 0.055f), stripeMat, false);
            }

            if (skin.hasTaxiSign)
            {
                Material taxiMat = MakeEmissiveMaterial(new Color(1f, 0.85f, 0.1f), new Color(1f, 0.9f, 0.2f), 1.8f);
                CreateBox("TaxiSign", root, new Vector3(-length * 0.06f, 0.515f, 0f), new Vector3(0.12f, 0.075f, 0.28f), taxiMat, false);
            }

            if (skin.hasPoliceBeacon)
            {
                policeRedMat = MakeEmissiveMaterial(new Color(1f, 0.05f, 0.05f), new Color(1f, 0.05f, 0.05f), 3.5f);
                policeBlueMat = MakeEmissiveMaterial(new Color(0.05f, 0.4f, 1f), new Color(0.05f, 0.4f, 1f), 3.5f);
                CreateBox("LightbarBase", root, new Vector3(-length * 0.06f, 0.49f, 0f), new Vector3(0.09f, 0.025f, width * 0.65f), darkMat, false);
                CreatePrimitive(PrimitiveType.Cylinder, "PoliceBeaconL", root, new Vector3(-length * 0.06f, 0.52f, width * 0.20f), new Vector3(0.075f, 0.045f, 0.075f), policeRedMat, false);
                CreatePrimitive(PrimitiveType.Cylinder, "PoliceBeaconR", root, new Vector3(-length * 0.06f, 0.52f, -width * 0.20f), new Vector3(0.075f, 0.045f, 0.075f), policeBlueMat, false);
            }

            if (skin.emissiveIntensity > 0f)
            {
                Material underglowMat = MakeEmissiveMaterial(skin.emissiveColor, skin.emissiveColor, skin.emissiveIntensity);
                CreateBox("UnderglowL", root, new Vector3(0f, -0.075f, width * 0.45f), new Vector3(length * 0.85f, 0.02f, 0.04f), underglowMat, false);
                CreateBox("UnderglowR", root, new Vector3(0f, -0.075f, -width * 0.45f), new Vector3(length * 0.85f, 0.02f, 0.04f), underglowMat, false);
            }
        }

        // 14. Roof Directional Chevron for Movement Clarity
        Material chevronMat = MakeMaterial(new Color(0.96f, 0.96f, 0.98f, 0.85f), 0.2f, 0.7f);
        CreateBox("RoofChevronFwd", root, new Vector3(length * 0.08f, 0.485f, 0f), new Vector3(0.075f, 0.008f, 0.12f), chevronMat, false);
        CreateBox("RoofChevronBwd", root, new Vector3(-length * 0.20f, 0.485f, 0f), new Vector3(0.075f, 0.008f, 0.12f), chevronMat, false);
    }

    private void BuildStandardCar(Transform root, float length, float width, Material bodyMat, Material glassMat, Material darkMat, Material chromeMat)
    {
        Material warmHeadlight = MakeEmissiveMaterial(new Color(1.0f, 0.95f, 0.78f), new Color(1.0f, 0.90f, 0.65f), 2.0f);
        Material redTaillight = MakeEmissiveMaterial(new Color(0.96f, 0.08f, 0.08f), new Color(1.0f, 0.05f, 0.05f), 2.0f);

        // 1. Lower Chassis Trim & Bumpers
        CreateBox("Chassis Base", root,
            new Vector3(0f, -0.05f, 0f),
            new Vector3(length * 0.98f, 0.10f, width * 0.94f),
            darkMat, false);

        // Front & Rear Bumper Blocks
        CreateBox("Front Bumper", root,
            new Vector3(length * 0.495f, 0.02f, 0f),
            new Vector3(0.05f, 0.14f, width * 0.94f),
            darkMat, false);
        CreateBox("Rear Bumper", root,
            new Vector3(-length * 0.495f, 0.02f, 0f),
            new Vector3(0.05f, 0.14f, width * 0.94f),
            darkMat, false);

        // 2. Main Sculpted Lower Body
        CreateBox("Main Body", root,
            new Vector3(0f, 0.10f, 0f),
            new Vector3(length * 0.96f, 0.22f, width * 0.92f),
            bodyMat, false);

        // 3. Front Hood (Clean sculpted forward hood)
        CreateBox("Front Hood", root,
            new Vector3(length * 0.26f, 0.19f, 0f),
            new Vector3(length * 0.38f, 0.10f, width * 0.86f),
            bodyMat, false);

        // Front Grille
        CreateBox("Grille", root,
            new Vector3(length * 0.502f, 0.10f, 0f),
            new Vector3(0.025f, 0.12f, width * 0.44f),
            chromeMat, false);

        // 4. Rear Trunk (Clean notched trunk deck)
        CreateBox("Rear Trunk", root,
            new Vector3(-length * 0.32f, 0.18f, 0f),
            new Vector3(length * 0.28f, 0.10f, width * 0.86f),
            bodyMat, false);

        // 5. Stylized Cabin with Angled Windshields
        float cabinX = -length * 0.03f;
        float cabinLength = length * 0.46f;

        // Cabin Glass Core
        CreateBox("Glass Cabin", root,
            new Vector3(cabinX, 0.33f, 0f),
            new Vector3(cabinLength, 0.22f, width * 0.78f),
            glassMat, false);

        // Sloping Front Windshield Pane
        CreateBox("Windshield Slope", root,
            new Vector3(cabinX + cabinLength * 0.42f, 0.30f, 0f),
            new Vector3(0.12f, 0.18f, width * 0.76f),
            glassMat, false);

        // Sloping Rear Windshield Pane
        CreateBox("Rear Windshield Slope", root,
            new Vector3(cabinX - cabinLength * 0.42f, 0.30f, 0f),
            new Vector3(0.12f, 0.18f, width * 0.76f),
            glassMat, false);

        // Body-Colored Roof Cap
        CreateBox("Roof", root,
            new Vector3(cabinX, 0.445f, 0f),
            new Vector3(cabinLength * 0.80f, 0.035f, width * 0.76f),
            bodyMat, false);

        // Structural B-Pillars (Dark side pillars between windows)
        for (int s = -1; s <= 1; s += 2)
        {
            CreateBox("Pillar_B_" + s, root,
                new Vector3(cabinX, 0.33f, s * width * 0.395f),
                new Vector3(0.045f, 0.22f, 0.015f),
                darkMat, false);
        }

        // 6. Dual LED Headlights
        float headZ = width * 0.32f;
        CreateBox("Headlight L", root,
            new Vector3(length * 0.495f, 0.15f, headZ),
            new Vector3(0.025f, 0.075f, 0.14f),
            warmHeadlight, false);
        CreateBox("Headlight R", root,
            new Vector3(length * 0.495f, 0.15f, -headZ),
            new Vector3(0.025f, 0.075f, 0.14f),
            warmHeadlight, false);

        // 7. Dual LED Taillights
        float tailZ = width * 0.32f;
        CreateBox("Taillight L", root,
            new Vector3(-length * 0.495f, 0.15f, tailZ),
            new Vector3(0.025f, 0.075f, 0.14f),
            redTaillight, false);
        CreateBox("Taillight R", root,
            new Vector3(-length * 0.495f, 0.15f, -tailZ),
            new Vector3(0.025f, 0.075f, 0.14f),
            redTaillight, false);

        // 8. Side Mirrors
        float mirX = length * 0.14f;
        float mirZ = width * 0.44f;
        CreateBox("Mirror L", root,
            new Vector3(mirX, 0.26f, mirZ),
            new Vector3(0.065f, 0.055f, 0.06f),
            bodyMat, false);
        CreateBox("Mirror R", root,
            new Vector3(mirX, 0.26f, -mirZ),
            new Vector3(0.065f, 0.055f, 0.06f),
            bodyMat, false);

        // Roof Directional Chevron for Movement Clarity
        Material chevMat = MakeMaterial(new Color(0.96f, 0.96f, 0.98f, 0.75f), 0.2f, 0.7f);
        CreateBox("RoofChevronFwd", root, new Vector3(length * 0.10f, 0.465f, 0f), new Vector3(0.075f, 0.008f, 0.12f), chevMat, false);
        CreateBox("RoofChevronBwd", root, new Vector3(-length * 0.16f, 0.465f, 0f), new Vector3(0.075f, 0.008f, 0.12f), chevMat, false);
    }

    private void BuildHeavyTruckOrBus(Transform root, float length, float width, Material bodyMat, Material glassMat, Material darkMat, Material chromeMat, int index)
    {
        bool isSemiTruck = (index % 2 == 0);
        Material warmHeadlight = MakeEmissiveMaterial(new Color(1.0f, 0.95f, 0.80f), new Color(1.0f, 0.92f, 0.70f), 2.2f);
        Material redTaillight = MakeEmissiveMaterial(new Color(0.96f, 0.08f, 0.08f), new Color(1.0f, 0.05f, 0.05f), 2.2f);
        Material amberMarker = MakeEmissiveMaterial(new Color(1.0f, 0.68f, 0.10f), new Color(1.0f, 0.72f, 0.10f), 2.0f);
        Material ledSign = MakeEmissiveMaterial(new Color(1.0f, 0.84f, 0.12f), new Color(1.0f, 0.86f, 0.12f), 2.2f);

        if (isSemiTruck)
        {
            // ================================================================
            // HEAVY CARGO HIGHWAY HAULER (SEMI-TRUCK & TRAILER)
            // ================================================================

            // 1. Heavy Full-Length Undercarriage Chassis
            CreateBox("Truck Chassis", root,
                new Vector3(0f, -0.06f, 0f),
                new Vector3(length * 0.98f, 0.11f, width * 0.86f),
                darkMat, false);

            // 2. Heavy Front Bumper
            CreateBox("Front Bumper", root,
                new Vector3(length * 0.505f, 0.01f, 0f),
                new Vector3(0.06f, 0.14f, width * 0.94f),
                darkMat, false);

            // 3. Driver Cab - Lower Section
            float cabLength = length * 0.35f;
            float cabX = length * 0.31f;
            CreateBox("Cab Body", root,
                new Vector3(cabX, 0.16f, 0f),
                new Vector3(cabLength, 0.30f, width * 0.92f),
                bodyMat, false);

            // 4. Large Heavy Chrome Radiator Grille
            CreateBox("Truck Grille", root,
                new Vector3(length * 0.504f, 0.17f, 0f),
                new Vector3(0.035f, 0.28f, width * 0.56f),
                chromeMat, false);

            // 5. Driver Cab - Upper Cabin & Glass Windshield
            // Front windshield sits proudly on the cab front
            float glassX = cabX + cabLength * 0.28f;
            CreateBox("Cab Windshield", root,
                new Vector3(glassX, 0.40f, 0f),
                new Vector3(cabLength * 0.44f, 0.22f, width * 0.84f),
                glassMat, false);

            // Driver & Passenger side windows
            for (int s = -1; s <= 1; s += 2)
            {
                CreateBox("Cab SideWindow_" + s, root,
                    new Vector3(cabX + cabLength * 0.04f, 0.40f, s * width * 0.463f),
                    new Vector3(cabLength * 0.48f, 0.20f, 0.02f),
                    glassMat, false);
            }

            // 6. Cab Roof & Aerodynamic Fairing (Smoothes line into the cargo trailer)
            CreateBox("Cab Roof", root,
                new Vector3(cabX, 0.52f, 0f),
                new Vector3(cabLength * 0.92f, 0.05f, width * 0.88f),
                bodyMat, false);

            // Aero Deflector / Wind Fairing on Cab Roof
            CreateBox("Aero Deflector", root,
                new Vector3(cabX - cabLength * 0.12f, 0.58f, 0f),
                new Vector3(cabLength * 0.64f, 0.10f, width * 0.82f),
                bodyMat, false);

            // 7. Dark Sun Visor & Amber Roof Clearance Lights
            CreateBox("Sun Visor", root,
                new Vector3(cabX + cabLength * 0.45f, 0.50f, 0f),
                new Vector3(0.08f, 0.04f, width * 0.88f),
                darkMat, false);

            for (int m = -1; m <= 1; m++)
            {
                CreateBox("RoofMarker_" + m, root,
                    new Vector3(cabX + cabLength * 0.465f, 0.53f, m * width * 0.24f),
                    new Vector3(0.035f, 0.03f, 0.06f),
                    amberMarker, false);
            }

            // 8. Front Headlight Clusters (Dual xenon lights with chrome bezel)
            float headZ = width * 0.35f;
            CreateBox("Headlight L", root,
                new Vector3(length * 0.510f, 0.07f, headZ),
                new Vector3(0.025f, 0.085f, 0.14f),
                warmHeadlight, false);
            CreateBox("Headlight R", root,
                new Vector3(length * 0.510f, 0.07f, -headZ),
                new Vector3(0.025f, 0.085f, 0.14f),
                warmHeadlight, false);

            // 9. Side-View Mirrors on Cab
            float mirZ = width * 0.49f;
            for (int s = -1; s <= 1; s += 2)
            {
                CreateBox("Truck Mirror_" + s, root,
                    new Vector3(cabX + cabLength * 0.34f, 0.38f, s * mirZ),
                    new Vector3(0.055f, 0.16f, 0.045f),
                    darkMat, false);
            }

            // 10. Side Cylindrical Fuel Tanks (Under trailer gap)
            Material fuelTankMat = MakeMaterial(new Color(0.20f, 0.22f, 0.26f), 0.7f, 0.6f);
            for (int s = -1; s <= 1; s += 2)
            {
                GameObject tank = CreatePrimitive(PrimitiveType.Cylinder, "FuelTank_" + s, root,
                    new Vector3(length * 0.04f, -0.06f, s * width * 0.42f),
                    new Vector3(0.16f, length * 0.11f, 0.16f),
                    fuelTankMat, false);
                tank.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            }

            // 11. Large Freight Cargo Container
            // Clean connection: sits directly behind the cab fairing
            float cargoLength = length * 0.61f;
            float cargoX = -length * 0.175f;
            Color containerColor = Color.Lerp(bodyMat.color, new Color(0.94f, 0.95f, 0.97f), 0.42f);
            Material containerMat = MakeMaterial(containerColor, 0.08f, 0.65f);
            Material containerTrimMat = MakeMaterial(new Color(0.18f, 0.20f, 0.24f), 0.3f, 0.5f);

            CreateBox("Cargo Box", root,
                new Vector3(cargoX, 0.35f, 0f),
                new Vector3(cargoLength, 0.64f, width * 0.94f),
                containerMat, false);

            // Container Roof Reinforcement Cap
            CreateBox("Cargo Roof Cap", root,
                new Vector3(cargoX, 0.675f, 0f),
                new Vector3(cargoLength, 0.035f, width * 0.96f),
                containerTrimMat, false);

            // Subtle Architectural Side Ribs (Clean, evenly spaced structural ribs)
            Material ribMat = MakeMaterial(Color.Lerp(containerColor, Color.black, 0.16f), 0.1f, 0.5f);
            for (int r = 0; r < 5; r++)
            {
                float rx = Mathf.Lerp(cargoX - cargoLength * 0.40f, cargoX + cargoLength * 0.40f, r / 4f);
                for (int s = -1; s <= 1; s += 2)
                {
                    CreateBox("CargoRib_" + r + "_" + s, root,
                        new Vector3(rx, 0.35f, s * width * 0.472f),
                        new Vector3(0.035f, 0.58f, 0.012f),
                        ribMat, false);
                }
            }

            // 12. Rear Cargo Doors & Underrun Guard
            float rearX = -length * 0.485f;
            CreateBox("Cargo Rear Frame", root,
                new Vector3(rearX, 0.35f, 0f),
                new Vector3(0.02f, 0.58f, width * 0.88f),
                darkMat, false);

            // Vertical Door Divider Line
            CreateBox("Cargo Door Split", root,
                new Vector3(rearX - 0.005f, 0.35f, 0f),
                new Vector3(0.015f, 0.54f, 0.025f),
                chromeMat, false);

            // Rear Heavy Bumper & Vertical Taillights
            CreateBox("Rear Bumper", root,
                new Vector3(-length * 0.505f, 0.01f, 0f),
                new Vector3(0.04f, 0.12f, width * 0.92f),
                darkMat, false);

            CreateBox("Taillight L", root,
                new Vector3(-length * 0.510f, 0.18f, width * 0.36f),
                new Vector3(0.025f, 0.22f, 0.08f),
                redTaillight, false);
            CreateBox("Taillight R", root,
                new Vector3(-length * 0.510f, 0.18f, -width * 0.36f),
                new Vector3(0.025f, 0.22f, 0.08f),
                redTaillight, false);
        }
        else
        {
            // ================================================================
            // MODERN CITY METRO TRANSIT BUS
            // ================================================================

            // 1. Lower Aerodynamic Skirt / Undercarriage Trim
            CreateBox("Bus Skirt", root,
                new Vector3(0f, -0.06f, 0f),
                new Vector3(length * 0.98f, 0.10f, width * 0.94f),
                darkMat, false);

            // 2. Streamlined Bus Lower Body
            CreateBox("Bus Lower Body", root,
                new Vector3(0f, 0.13f, 0f),
                new Vector3(length * 0.98f, 0.24f, width * 0.92f),
                bodyMat, false);

            // 3. Panoramic Front Windshield - PROMINENT, WRAP-AROUND & FULLY VISIBLE
            float frontX = length * 0.485f;
            CreateBox("Bus Front Windshield", root,
                new Vector3(frontX, 0.39f, 0f),
                new Vector3(0.08f, 0.28f, width * 0.88f),
                glassMat, false);

            // Windshield Tinted Glare Band (Upper section)
            CreateBox("Windshield Sunstrip", root,
                new Vector3(frontX + 0.005f, 0.50f, 0f),
                new Vector3(0.075f, 0.04f, width * 0.86f),
                darkMat, false);

            // 4. Glowing Route Destination Display ("CITY EXPRESS")
            CreateBox("Route Display Frame", root,
                new Vector3(frontX + 0.01f, 0.56f, 0f),
                new Vector3(0.06f, 0.085f, width * 0.68f),
                darkMat, false);
            CreateBox("Route Display LED", root,
                new Vector3(frontX + 0.035f, 0.56f, 0f),
                new Vector3(0.02f, 0.065f, width * 0.62f),
                ledSign, false);

            // 5. Side Panoramic Passenger Window Strips (Left & Right)
            for (int s = -1; s <= 1; s += 2)
            {
                CreateBox("Bus Windows_" + s, root,
                    new Vector3(-length * 0.03f, 0.39f, s * width * 0.463f),
                    new Vector3(length * 0.82f, 0.25f, 0.02f),
                    glassMat, false);
            }

            // Window Bay Pillars (Dividing window glass into stylish modern passenger sections)
            for (int p = 0; p < 5; p++)
            {
                float px = Mathf.Lerp(-length * 0.38f, length * 0.32f, p / 4f);
                for (int s = -1; s <= 1; s += 2)
                {
                    CreateBox("WindowPillar_" + p + "_" + s, root,
                        new Vector3(px, 0.39f, s * width * 0.466f),
                        new Vector3(0.04f, 0.25f, 0.022f),
                        darkMat, false);
                }
            }

            // Passenger Boarding Entry Doors on curb side (s = 1)
            CreateBox("Passenger Door Frame", root,
                new Vector3(length * 0.26f, 0.25f, width * 0.465f),
                new Vector3(length * 0.16f, 0.46f, 0.02f),
                darkMat, false);
            CreateBox("Door Glass Top", root,
                new Vector3(length * 0.26f, 0.37f, width * 0.468f),
                new Vector3(length * 0.12f, 0.18f, 0.02f),
                glassMat, false);

            // 6. Rear Panoramic Window & Rear Engine Ventilation
            float rearX = -length * 0.485f;
            CreateBox("Bus Rear Window", root,
                new Vector3(rearX, 0.40f, 0f),
                new Vector3(0.06f, 0.23f, width * 0.82f),
                glassMat, false);

            CreateBox("Rear Engine Grille", root,
                new Vector3(rearX - 0.005f, 0.15f, 0f),
                new Vector3(0.04f, 0.16f, width * 0.62f),
                darkMat, false);

            // 7. Sleek Two-Tone Roof Cap (Crisp light transit roof)
            Material roofMat = MakeMaterial(new Color(0.95f, 0.96f, 0.98f), 0.1f, 0.7f);
            CreateBox("Bus Roof Cap", root,
                new Vector3(0f, 0.55f, 0f),
                new Vector3(length * 0.96f, 0.055f, width * 0.90f),
                roofMat, false);

            // 8. Rooftop Dual Aerodynamic Climate Control Units (AC Pods)
            Material acMat = MakeMaterial(new Color(0.86f, 0.89f, 0.93f), 0.25f, 0.65f);
            CreateBox("Rooftop AC Unit 1", root,
                new Vector3(-length * 0.14f, 0.61f, 0f),
                new Vector3(length * 0.34f, 0.075f, width * 0.52f),
                acMat, false);
            CreateBox("Rooftop AC Unit 2", root,
                new Vector3(length * 0.16f, 0.61f, 0f),
                new Vector3(length * 0.20f, 0.070f, width * 0.48f),
                acMat, false);

            // 9. Modern LED Headlight Clusters
            float headZ = width * 0.35f;
            CreateBox("Headlight L", root,
                new Vector3(length * 0.505f, 0.10f, headZ),
                new Vector3(0.035f, 0.09f, 0.14f),
                warmHeadlight, false);
            CreateBox("Headlight R", root,
                new Vector3(length * 0.505f, 0.10f, -headZ),
                new Vector3(0.035f, 0.09f, 0.14f),
                warmHeadlight, false);

            // Front Bumper Lower Trim
            CreateBox("Bus Front Bumper", root,
                new Vector3(length * 0.502f, 0.01f, 0f),
                new Vector3(0.04f, 0.11f, width * 0.94f),
                darkMat, false);

            // 10. Rear Tall Vertical LED Brake Light Clusters
            CreateBox("Taillight L", root,
                new Vector3(-length * 0.505f, 0.26f, width * 0.38f),
                new Vector3(0.025f, 0.30f, 0.065f),
                redTaillight, false);
            CreateBox("Taillight R", root,
                new Vector3(-length * 0.505f, 0.26f, -width * 0.38f),
                new Vector3(0.025f, 0.30f, 0.065f),
                redTaillight, false);

            // 11. High-Mount Coach Side Mirrors
            for (int s = -1; s <= 1; s += 2)
            {
                CreateBox("Bus Mirror_" + s, root,
                    new Vector3(frontX + 0.01f, 0.44f, s * width * 0.50f),
                    new Vector3(0.05f, 0.14f, 0.05f),
                    darkMat, false);
            }
        }
    }

    private VehicleRuntime CreateVehicle(VehicleDefinition definition, int index)
    {
        VehicleRuntime runtime = new VehicleRuntime();
        runtime.definition = definition;
        runtime.start = definition.start;
        runtime.prevStart = definition.start;

        GameObject root = new GameObject("Vehicle " + definition.id);
        root.transform.SetParent(generatedRoot, false);
        root.transform.rotation =
            definition.axis == Axis.Horizontal
            ? Quaternion.identity
            : Quaternion.Euler(0f, 90f, 0f);

        runtime.root = root;

        GameObject bodyVisual = new GameObject("BodyVisual");
        bodyVisual.transform.SetParent(root.transform, false);
        runtime.bodyVisual = bodyVisual.transform;

        float lengthWorld = definition.length * CellSize - 0.16f;
        float widthWorld = CellSize - 0.24f;

        BoxCollider hitbox = root.AddComponent<BoxCollider>();
        hitbox.center = new Vector3(0f, 0.24f, 0f);
        hitbox.size = new Vector3(lengthWorld, 0.72f, widthWorld);
        runtime.hitbox = hitbox;

        HeroSkinDefinition equippedSkin = definition.target
            ? (garagePreviewActive ? GetGaragePreviewSkin() : GetEquippedSkin())
            : null;
        Color bodyColor = definition.target
            ? (equippedSkin != null ? equippedSkin.primaryColor : new Color(0.96f, 0.08f, 0.08f))
            : definition.color;
        runtime.bodyMaterial = MakeMaterial(bodyColor, 0.15f, 0.85f);

        Material darkMat = MakeMaterial(new Color(0.08f, 0.08f, 0.10f), 0.20f, 0.40f);
        Material glassMat = MakeMaterial(new Color(0.12f, 0.28f, 0.46f), 0.35f, 0.95f);
        Material chromeMat = MakeMaterial(new Color(0.90f, 0.92f, 0.96f), 0.90f, 0.88f);
        Material rimMat = MakeMaterial(new Color(0.86f, 0.88f, 0.92f), 0.85f, 0.82f);

        bool longVehicle = definition.length >= 3;

        if (definition.target)
        {
            BuildHeroCar(bodyVisual.transform, lengthWorld, widthWorld, runtime.bodyMaterial, glassMat, darkMat, chromeMat, equippedSkin);
        }
        else if (longVehicle)
        {
            BuildHeavyTruckOrBus(bodyVisual.transform, lengthWorld, widthWorld, runtime.bodyMaterial, glassMat, darkMat, chromeMat, index);
        }
        else
        {
            BuildStandardCar(bodyVisual.transform, lengthWorld, widthWorld, runtime.bodyMaterial, glassMat, darkMat, chromeMat);
        }

        // Detailed Alloy Wheels with Rubber Tires
        float wz = widthWorld * 0.465f;
        float wheelY = -0.16f;
        if (longVehicle)
        {
            float fx = lengthWorld * 0.35f;
            float rx1 = -lengthWorld * 0.21f;
            float rx2 = -lengthWorld * 0.37f;

            CreateDetailedWheel(root.transform, new Vector3(fx, wheelY, wz), darkMat, rimMat, runtime);
            CreateDetailedWheel(root.transform, new Vector3(fx, wheelY, -wz), darkMat, rimMat, runtime);
            CreateDetailedWheel(root.transform, new Vector3(rx1, wheelY, wz), darkMat, rimMat, runtime);
            CreateDetailedWheel(root.transform, new Vector3(rx1, wheelY, -wz), darkMat, rimMat, runtime);
            CreateDetailedWheel(root.transform, new Vector3(rx2, wheelY, wz), darkMat, rimMat, runtime);
            CreateDetailedWheel(root.transform, new Vector3(rx2, wheelY, -wz), darkMat, rimMat, runtime);
        }
        else
        {
            float wx = lengthWorld * 0.32f;
            CreateDetailedWheel(root.transform, new Vector3(-wx, wheelY, wz), darkMat, rimMat, runtime);
            CreateDetailedWheel(root.transform, new Vector3(wx, wheelY, wz), darkMat, rimMat, runtime);
            CreateDetailedWheel(root.transform, new Vector3(-wx, wheelY, -wz), darkMat, rimMat, runtime);
            CreateDetailedWheel(root.transform, new Vector3(wx, wheelY, -wz), darkMat, rimMat, runtime);
        }

        AttachNightLighting(runtime, lengthWorld, widthWorld);
        SetVehicleWorld(runtime, runtime.start);
        return runtime;
    }

    private Vector3 GridCellWorld(float x, float y)
    {
        float origin = -((BoardSize - 1) * CellSize) * 0.5f;
        return new Vector3(origin + x * CellSize, 0f, origin + y * CellSize);
    }

    private void SetVehicleWorld(VehicleRuntime vehicle, float start)
    {
        float deltaStart = start - vehicle.prevStart;
        vehicle.prevStart = start;
        float deltaDist = deltaStart * CellSize;

        if (vehicle.wheels != null && vehicle.wheels.Count > 0 && Mathf.Abs(deltaDist) > 0.0001f)
        {
            float rotDeg = (deltaDist / 0.19f) * Mathf.Rad2Deg;
            for (int w = 0; w < vehicle.wheels.Count; w++)
            {
                if (vehicle.wheels[w] != null)
                    vehicle.wheels[w].Rotate(0f, 0f, -rotDeg, Space.Self);
            }

            // Dynamic suspension pitch tilt response
            float targetPitch = -Mathf.Clamp(deltaDist * 18f, -3.2f, 3.2f);
            vehicle.bodyPitch = Mathf.Lerp(vehicle.bodyPitch, targetPitch, 0.45f);
        }

        float offset = (vehicle.definition.length - 1) * CellSize * 0.5f;
        Vector3 p;

        if (vehicle.definition.axis == Axis.Horizontal)
        {
            p = GridCellWorld(start, vehicle.definition.lane);
            p.x += offset;
        }
        else
        {
            p = GridCellWorld(vehicle.definition.lane, start);
            p.z += offset;
        }

        p.y = VehicleY;
        vehicle.root.transform.position = p;
    }

    // --------------------------------------------------------------------
    // INPUT / MOVEMENT
    // --------------------------------------------------------------------

    private void HandlePointer()
    {
        if (isSettingsOpen)
            return;

#if ENABLE_INPUT_SYSTEM
        if (Touchscreen.current != null && Touchscreen.current.touches.Count >= 2 && Touchscreen.current.touches[1].isInProgress)
        {
            if (selected != null)
            {
                selected = null;
                dragSnapshot = null;
            }
            return;
        }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.touchCount >= 2)
        {
            if (selected != null)
            {
                selected = null;
                dragSnapshot = null;
            }
            return;
        }
#endif

        Vector2 pointer;
        bool down;
        bool held;
        bool up;

        if (!ReadPointer(out pointer, out down, out held, out up))
            return;

        // uGUI receives HUD taps through the EventSystem. Do not let the same
        // pointer press fall through into board tap-to-move input.
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            return;

        // Pointer APIs use a bottom-left origin. Only the board viewport is
        // eligible for vehicle picking; this keeps safe-area/header/dock
        // regions from changing behavior across aspect ratios.
        Rect boardViewport = GetGameplayViewportPixels();

        if (down && boardViewport.Contains(pointer))
        {
            Ray ray = gameCamera.ScreenPointToRay(pointer);
            RaycastHit[] hits = Physics.RaycastAll(ray, 120f);

            // RaycastAll makes selection resilient if another generated collider ever overlaps.
            Array.Sort(hits, delegate (RaycastHit a, RaycastHit b)
            {
                return a.distance.CompareTo(b.distance);
            });

            VehicleRuntime found = null;

            for (int i = 0; i < hits.Length; i++)
            {
                if (vehicleByCollider.TryGetValue(hits[i].collider, out found))
                    break;
                found = null;
            }

            if (found != null)
            {
                focusedVehicle = found;
                BeginDrag(found, pointer);
            }
            else
            {
                // Tap-to-move alternative input: tap an empty slot in line with the focused car
                if (focusedVehicle != null)
                {
                    Plane groundPlane = new Plane(Vector3.up, new Vector3(0f, VehicleY, 0f));
                    float enter;
                    if (groundPlane.Raycast(ray, out enter))
                    {
                        Vector3 hitPos = ray.GetPoint(enter);
                        float half = (BoardSize * CellSize) * 0.5f;
                        int cellX = Mathf.FloorToInt((hitPos.x + half) / CellSize);
                        int cellZ = Mathf.FloorToInt((hitPos.z + half) / CellSize);
                        cellX = Mathf.Clamp(cellX, 0, BoardSize - 1);
                        cellZ = Mathf.Clamp(cellZ, 0, BoardSize - 1);

                        int minBound, maxBound;
                        GetRuntimeBounds(focusedVehicle, out minBound, out maxBound);

                        if (focusedVehicle.definition.axis == Axis.Horizontal && cellZ == focusedVehicle.definition.lane)
                        {
                            int targetStart = Mathf.Clamp(cellX, minBound, maxBound);
                            if (targetStart != focusedVehicle.start)
                            {
                                BoardSnapshot snapshot = CaptureSnapshot();
                                CommitNormalMove(snapshot, focusedVehicle, targetStart);
                                inputEnabled = false;
                                StartCoroutine(SnapMove(focusedVehicle, targetStart, true));
                                return;
                            }
                        }
                        else if (focusedVehicle.definition.axis == Axis.Vertical && cellX == focusedVehicle.definition.lane)
                        {
                            int targetStart = Mathf.Clamp(cellZ, minBound, maxBound);
                            if (targetStart != focusedVehicle.start)
                            {
                                BoardSnapshot snapshot = CaptureSnapshot();
                                CommitNormalMove(snapshot, focusedVehicle, targetStart);
                                inputEnabled = false;
                                StartCoroutine(SnapMove(focusedVehicle, targetStart, true));
                                return;
                            }
                        }
                    }
                }
                focusedVehicle = null;
            }
        }

        if (selected != null && held)
            UpdateDrag(pointer);

        if (selected != null && up)
            EndDrag();
    }

    private bool ReadPointer(out Vector2 position, out bool down, out bool held, out bool up)
    {
#if ENABLE_INPUT_SYSTEM
        if (Pointer.current != null)
        {
            position = Pointer.current.position.ReadValue();
            down = Pointer.current.press.wasPressedThisFrame;
            held = Pointer.current.press.isPressed;
            up = Pointer.current.press.wasReleasedThisFrame;
            return true;
        }
#endif

#if ENABLE_LEGACY_INPUT_MANAGER
        position = Input.mousePosition;
        down = Input.GetMouseButtonDown(0);
        held = Input.GetMouseButton(0);
        up = Input.GetMouseButtonUp(0);
        return true;
#else
        position = Vector2.zero;
        down = false;
        held = false;
        up = false;
        return false;
#endif
    }

    private void BeginDrag(VehicleRuntime vehicle, Vector2 pointer)
    {
        dragSnapshot = CaptureSnapshot();
        dragStart = vehicle.start;
        dragPosition = vehicle.start;
        lastDustDragPos = vehicle.start;

        GetRuntimeBounds(vehicle, out dragMin, out dragMax);

        StartCoroutine(SelectionPulse(vehicle));

        if (dragMin == dragMax)
        {
            // Keep it focused for clear feedback / keyboard selection, but do not enter drag mode.
            selected = null;
            transientMessage = "Vehicle " + vehicle.definition.id + " is blocked right now.";
            transientUntil = Time.unscaledTime + 1.8f;
            dragSnapshot = null;
            cameraShakeAmount = 0.04f;
            PlayBlockedSFX();
            StartCoroutine(BlockedWobble(vehicle));
            return;
        }

        selected = vehicle;

        Plane plane = new Plane(Vector3.up, new Vector3(0f, VehicleY, 0f));
        Ray ray = gameCamera.ScreenPointToRay(pointer);
        float enter;

        if (plane.Raycast(ray, out enter))
            dragWorldStart = ray.GetPoint(enter);
        else
            dragWorldStart = vehicle.root.transform.position;

        transientMessage = "Selected vehicle " + vehicle.definition.id + ". Drag along its lane.";
        transientUntil = Time.unscaledTime + 1.2f;
    }

    private IEnumerator SelectionPulse(VehicleRuntime vehicle)
    {
        if (vehicle == null || vehicle.root == null)
            yield break;

        Vector3 original = vehicle.root.transform.localScale;
        Vector3 large = original * 1.035f;

        float t = 0f;
        while (t < 0.08f && vehicle == selected)
        {
            t += Time.deltaTime;
            vehicle.root.transform.localScale = Vector3.Lerp(original, large, t / 0.08f);
            yield return null;
        }

        t = 0f;
        while (t < 0.08f && vehicle != null && vehicle.root != null)
        {
            t += Time.deltaTime;
            vehicle.root.transform.localScale = Vector3.Lerp(large, original, t / 0.08f);
            yield return null;
        }

        if (vehicle != null && vehicle.root != null)
            vehicle.root.transform.localScale = original;
    }

    private IEnumerator BlockedWobble(VehicleRuntime vehicle)
    {
        if (vehicle == null || vehicle.root == null)
            yield break;

        Transform tf = vehicle.root.transform;
        Quaternion originalRot = tf.localRotation;
        float duration = 0.18f;
        float elapsed = 0f;

        while (elapsed < duration)
        {
            if (vehicle == null || vehicle.root == null)
                yield break;

            elapsed += Time.deltaTime;
            float progress = Mathf.Clamp01(elapsed / duration);
            float angle = Mathf.Sin(progress * Mathf.PI * 4f) * (1f - progress) * 3.5f;
            tf.localRotation = originalRot * Quaternion.Euler(0f, angle, 0f);
            yield return null;
        }

        if (vehicle != null && vehicle.root != null)
            vehicle.root.transform.localRotation = originalRot;
    }

    private void UpdateDrag(Vector2 pointer)
    {
        Plane plane = new Plane(Vector3.up, new Vector3(0f, VehicleY, 0f));
        Ray ray = gameCamera.ScreenPointToRay(pointer);
        float enter;

        if (!plane.Raycast(ray, out enter))
            return;

        Vector3 world = ray.GetPoint(enter);
        float delta = selected.definition.axis == Axis.Horizontal
            ? (world.x - dragWorldStart.x) / CellSize
            : (world.z - dragWorldStart.z) / CellSize;

        float targetPos = dragStart + delta;
        bool hitBound = false;

        if (targetPos < dragMin)
        {
            float over = dragMin - targetPos;
            dragPosition = dragMin - (1f - Mathf.Exp(-over * 0.45f)) * 0.28f;
            hitBound = true;
        }
        else if (targetPos > dragMax)
        {
            float over = targetPos - dragMax;
            dragPosition = dragMax + (1f - Mathf.Exp(-over * 0.45f)) * 0.28f;
            hitBound = true;
        }
        else
        {
            dragPosition = targetPos;
            hasTriggeredBumpThisDrag = false;
        }

        float deltaSinceLastDust = Mathf.Abs(dragPosition - lastDustDragPos);
        if (deltaSinceLastDust > 0.42f)
        {
            SpawnTireDustPuff(selected, dragPosition > lastDustDragPos);
            lastDustDragPos = dragPosition;
        }

        if (hitBound && !hasTriggeredBumpThisDrag)
        {
            hasTriggeredBumpThisDrag = true;
            cameraShakeAmount = 0.08f;
            PlayBumpSFX();
            SpawnTireDustPuff(selected, dragPosition < dragStart);
        }

        SetVehicleWorld(selected, dragPosition);
    }

    private void EndDrag()
    {
        if (selected == null)
            return;

        VehicleRuntime vehicle = selected;
        selected = null;

        float deltaFromStart = dragPosition - dragStart;
        int destination;

        // A short intentional swipe should still advance one cell.
        if (Mathf.Abs(deltaFromStart) > 0.12f)
            destination = deltaFromStart > 0f
                ? Mathf.CeilToInt(dragPosition)
                : Mathf.FloorToInt(dragPosition);
        else
            destination = dragStart;

        destination = Mathf.Clamp(destination, dragMin, dragMax);
        int original = vehicle.start;

        vehicle.start = destination;

        if (destination == original)
        {
            SetVehicleWorld(vehicle, original);
            dragSnapshot = null;
            return;
        }

        CommitNormalMove(dragSnapshot, vehicle, destination);
        dragSnapshot = null;

        inputEnabled = false;
        StartCoroutine(SnapMove(vehicle, destination, true));
    }

    private void CommitNormalMove(BoardSnapshot beforeMove, VehicleRuntime vehicle, int destination)
    {
        if (beforeMove == null || vehicle == null)
            return;

        // Apply the destination before checking history. If the resulting board
        // matches the state before the previous move, this move is a direct
        // reversal and both moves cancel out.
        vehicle.start = destination;

        BoardSnapshot previousMove = undoStack.Count > 0 ? undoStack.Peek() : null;
        if (previousMove != null && SnapshotMatchesCurrentState(previousMove))
        {
            undoStack.Pop();
            moveCount = Mathf.Max(0, previousMove.moveCount);
        }
        else
        {
            undoStack.Push(beforeMove);
            moveCount = Mathf.Max(0, beforeMove.moveCount) + 1;
        }

        InvalidateSolution();
        DismissTutorialTip();
    }

    private bool SnapshotMatchesCurrentState(BoardSnapshot snapshot)
    {
        if (snapshot == null || snapshot.starts == null || snapshot.starts.Length != vehicles.Count)
            return false;

        for (int i = 0; i < vehicles.Count; i++)
        {
            if (vehicles[i].start != snapshot.starts[i])
                return false;
        }

        return true;
    }

    private IEnumerator SnapMove(VehicleRuntime vehicle, int destination, bool evaluateWin)
    {
        HideHintVisuals();
        Vector3 from = vehicle.root.transform.position;
        SetVehicleWorld(vehicle, destination);
        Vector3 to = vehicle.root.transform.position;
        vehicle.root.transform.position = from;

        SpawnSkidMark(vehicle, from, to);
        SpawnTireDustPuff(vehicle, destination > vehicle.start);

        float duration = 0.095f;
        float t = 0f;

        while (t < duration)
        {
            t += Time.deltaTime;
            float p = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / duration));
            vehicle.root.transform.position = Vector3.Lerp(from, to, p);
            yield return null;
        }

        vehicle.root.transform.position = to;
        PlayMove();

        if (evaluateWin && vehicle.definition.target && IsSolved())
        {
            StartCoroutine(CompleteLevel());
            yield break;
        }

        inputEnabled = true;
    }

    private void HandleKeyboardMovement()
    {
        if (isSettingsOpen || focusedVehicle == null || selected != null || !inputEnabled)
            return;

        int direction = 0;

#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null)
        {
            if (focusedVehicle.definition.axis == Axis.Horizontal)
            {
                if (Keyboard.current.leftArrowKey.wasPressedThisFrame ||
                    Keyboard.current.aKey.wasPressedThisFrame)
                    direction = -1;
                else if (Keyboard.current.rightArrowKey.wasPressedThisFrame ||
                         Keyboard.current.dKey.wasPressedThisFrame)
                    direction = 1;
            }
            else
            {
                if (Keyboard.current.upArrowKey.wasPressedThisFrame ||
                    Keyboard.current.wKey.wasPressedThisFrame)
                    direction = -1;
                else if (Keyboard.current.downArrowKey.wasPressedThisFrame ||
                         Keyboard.current.sKey.wasPressedThisFrame)
                    direction = 1;
            }
        }
#endif

#if ENABLE_LEGACY_INPUT_MANAGER
        if (direction == 0)
        {
            if (focusedVehicle.definition.axis == Axis.Horizontal)
            {
                if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A))
                    direction = -1;
                else if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D))
                    direction = 1;
            }
            else
            {
                if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W))
                    direction = -1;
                else if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S))
                    direction = 1;
            }
        }
#endif

        if (direction != 0)
            MoveFocusedOneCell(direction);
    }

    private void MoveFocusedOneCell(int direction)
    {
        if (focusedVehicle == null || !inputEnabled)
            return;

        int min;
        int max;
        GetRuntimeBounds(focusedVehicle, out min, out max);

        int destination = Mathf.Clamp(focusedVehicle.start + direction, min, max);

        if (destination == focusedVehicle.start)
        {
            transientMessage = "Blocked in that direction.";
            transientUntil = Time.unscaledTime + 1.4f;
            cameraShakeAmount = 0.04f;
            PlayBlockedSFX();
            StartCoroutine(BlockedWobble(focusedVehicle));
            return;
        }

        BoardSnapshot snapshot = CaptureSnapshot();
        CommitNormalMove(snapshot, focusedVehicle, destination);

        focusedVehicle.start = destination;
        inputEnabled = false;
        StartCoroutine(SnapMove(focusedVehicle, destination, true));
    }

    private void GetRuntimeBounds(VehicleRuntime vehicle, out int min, out int max)
    {
        min = vehicle.start;
        max = vehicle.start;

        if (vehicle.definition.axis == Axis.Horizontal)
        {
            for (int s = vehicle.start - 1; s >= 0; s--)
            {
                if (CellBlocked(s, vehicle.definition.lane, vehicle))
                    break;
                min = s;
            }

            for (int s = vehicle.start + 1; s <= BoardSize - vehicle.definition.length; s++)
            {
                int head = s + vehicle.definition.length - 1;
                if (CellBlocked(head, vehicle.definition.lane, vehicle))
                    break;
                max = s;
            }
        }
        else
        {
            for (int s = vehicle.start - 1; s >= 0; s--)
            {
                if (CellBlocked(vehicle.definition.lane, s, vehicle))
                    break;
                min = s;
            }

            for (int s = vehicle.start + 1; s <= BoardSize - vehicle.definition.length; s++)
            {
                int head = s + vehicle.definition.length - 1;
                if (CellBlocked(vehicle.definition.lane, head, vehicle))
                    break;
                max = s;
            }
        }
    }

    private bool CellBlocked(int x, int y, VehicleRuntime ignore)
    {
        for (int i = 0; i < puzzle.walls.Count; i++)
        {
            if (puzzle.walls[i].x == x && puzzle.walls[i].y == y)
                return true;
        }

        for (int i = 0; i < vehicles.Count; i++)
        {
            VehicleRuntime other = vehicles[i];
            if (other == ignore)
                continue;

            if (other.definition.axis == Axis.Horizontal)
            {
                if (y == other.definition.lane &&
                    x >= other.start &&
                    x < other.start + other.definition.length)
                    return true;
            }
            else
            {
                if (x == other.definition.lane &&
                    y >= other.start &&
                    y < other.start + other.definition.length)
                    return true;
            }
        }

        return false;
    }

    private bool IsSolved()
    {
        for (int i = 0; i < vehicles.Count; i++)
        {
            VehicleRuntime v = vehicles[i];
            if (v.definition.target)
                return v.start >= BoardSize - v.definition.length;
        }

        return false;
    }

    private IEnumerator CompleteLevel()
    {
        inputEnabled = false;

        VehicleRuntime target = null;

        for (int i = 0; i < vehicles.Count; i++)
        {
            if (vehicles[i].definition.target)
            {
                target = vehicles[i];
                break;
            }
        }

        PlayGateOpenSFX();
        // Animate toll gate opening
        if (exitGateArm != null)
        {
            float gateT = 0f;
            Quaternion startRot = exitGateArm.localRotation;
            Quaternion openRot = Quaternion.Euler(0f, 0f, -85f);
            while (gateT < 0.28f)
            {
                gateT += Time.deltaTime;
                float p = Mathf.SmoothStep(0f, 1f, gateT / 0.28f);
                exitGateArm.localRotation = Quaternion.Slerp(startRot, openRot, p);
                yield return null;
            }
            exitGateArm.localRotation = openRot;
        }

        // Spawn celebration confetti explosion
        SpawnCelebrationConfetti();
        cameraShakeAmount = 0.14f;

        // Smoothly fade out stage background music for the win moment
        if (gameBgmSource != null && gameBgmSource.isPlaying)
            StartCoroutine(FadeOutAudioSource(gameBgmSource, 0.9f));

        // Celebratory achievement fanfare with smooth fade-out tail
        if (sfxEnabled && audioSource != null && customWinClip != null)
            audioSource.PlayOneShot(customWinClip, sfxVolume * 0.92f);

        if (target != null)
        {
            Vector3 from = target.root.transform.position;
            Vector3 to = from + Vector3.right * 7.5f;
            float duration = 0.65f;
            float t = 0f;

            while (t < duration)
            {
                t += Time.deltaTime;
                float p = Mathf.Pow(t / duration, 1.8f);
                Vector3 cur = Vector3.Lerp(from, to, p);
                float stepDist = (cur.x - target.root.transform.position.x);
                target.root.transform.position = cur;

                // Spin wheels rapidly as car accelerates away
                if (target.wheels != null && target.wheels.Count > 0)
                {
                    float rotDeg = (stepDist / 0.19f) * Mathf.Rad2Deg;
                    for (int w = 0; w < target.wheels.Count; w++)
                    {
                        if (target.wheels[w] != null)
                            target.wheels[w].Rotate(0f, 0f, -rotDeg, Space.Self);
                    }
                }
                yield return null;
            }
        }

        int oldBest = PlayerPrefs.GetInt(SaveBestPrefix + currentLevel, int.MaxValue);
        if (moveCount < oldBest)
            PlayerPrefs.SetInt(SaveBestPrefix + currentLevel, moveCount);

        int stars = StarsFor(moveCount, puzzle.dataset.optimalMoves);
        int oldStars = PlayerPrefs.GetInt(SaveStarsPrefix + currentLevel, 0);
        if (stars > oldStars)
            PlayerPrefs.SetInt(SaveStarsPrefix + currentLevel, stars);

        PlayerPrefs.SetInt(SaveCompletedPrefix + currentLevel, 1);

        if (isDailyMode)
        {
            PlayerPrefs.SetInt("GridlockCity.DailyCompleted." + dailyDateString, 1);
        }

        if (currentLevel >= 3 && !tutorialDone)
        {
            tutorialDone = true;
            PlayerPrefs.SetInt("GridlockCity.TutorialDone", 1);
        }

        if (currentLevel >= unlockedLevel && unlockedLevel < levels.Count)
        {
            unlockedLevel = currentLevel + 1;
            PlayerPrefs.SetInt(SaveUnlocked, unlockedLevel);
        }

        PlayerPrefs.Save();

        // Trigger interstitial ad sequence if configured
        if (AdsManager.Instance != null)
        {
            AdsManager.Instance.OnLevelCompleted();
        }

        winTimer = 0f;
        winStarsRevealed = 0;
        screenMode = ScreenMode.Won;
    }

    private const int PerfectStarMoveMargin = 2;

    private int StarsFor(int moves, int optimal)
    {
        if (moves <= optimal + PerfectStarMoveMargin)
            return 3;
        if (moves <= optimal + 4)
            return 2;
        return 1;
    }

    // --------------------------------------------------------------------
    // UNDO / RESET
    // --------------------------------------------------------------------

    private BoardSnapshot CaptureSnapshot()
    {
        BoardSnapshot snapshot = new BoardSnapshot();
        snapshot.starts = new int[vehicles.Count];
        snapshot.moveCount = moveCount;

        for (int i = 0; i < vehicles.Count; i++)
            snapshot.starts[i] = vehicles[i].start;

        return snapshot;
    }

    private void RestoreSnapshot(BoardSnapshot snapshot)
    {
        if (snapshot == null || snapshot.starts == null)
            return;

        HideHintVisuals();

        int count = Mathf.Min(snapshot.starts.Length, vehicles.Count);

        for (int i = 0; i < count; i++)
        {
            vehicles[i].start = snapshot.starts[i];
            SetVehicleWorld(vehicles[i], vehicles[i].start);
        }

        moveCount = snapshot.moveCount;
        selected = null;
        focusedVehicle = null;
        dragSnapshot = null;
        inputEnabled = true;
        InvalidateSolution();
    }

    private void Undo()
    {
        if (!CanUndo)
            return;

        BoardSnapshot snapshot = undoStack.Pop();
        RestoreSnapshot(snapshot);
        moveCount = Mathf.Max(0, snapshot.moveCount);
        PlayUI();
    }

    private void ResetCurrentLevel()
    {
        LoadLevel(currentLevel, true);
        PlayUI();
    }

    // --------------------------------------------------------------------
    // HINT LIGHTBULB SYSTEM (Single-car indicator without entering Solution Mode)
    // --------------------------------------------------------------------

    private void EnsureHintLightbulb()
    {
        if (hintLightbulbRoot != null)
            return;

        hintLightbulbRoot = new GameObject("Hint Lightbulb Indicator");
        if (generatedRoot != null)
            hintLightbulbRoot.transform.SetParent(generatedRoot, false);

        // Radiant warm materials
        Material bulbGlassMat = MakeEmissiveMaterial(new Color(1.0f, 0.95f, 0.28f), new Color(1.0f, 0.90f, 0.20f), 2.8f);
        Material filamentMat = MakeEmissiveMaterial(new Color(1.0f, 0.58f, 0.08f), new Color(1.0f, 0.62f, 0.10f), 4.2f);
        Material screwSocketMat = MakeMaterial(new Color(0.76f, 0.72f, 0.62f), 0.6f, 0.85f);
        Material darkContactMat = MakeMaterial(new Color(0.12f, 0.12f, 0.14f), 0.1f, 0.4f);

        // 1. Main Spherical Glass Dome
        CreatePrimitive(PrimitiveType.Sphere, "BulbGlassDome", hintLightbulbRoot.transform,
            new Vector3(0f, 0.28f, 0f),
            new Vector3(0.44f, 0.44f, 0.44f),
            bulbGlassMat, false);

        // 2. Tapered Glass Neck (transitions from bulb to screw base)
        CreatePrimitive(PrimitiveType.Cylinder, "BulbGlassNeck", hintLightbulbRoot.transform,
            new Vector3(0f, 0.12f, 0f),
            new Vector3(0.24f, 0.12f, 0.24f),
            bulbGlassMat, false);

        // 3. Glowing Incandescent Filament inside the bulb
        CreatePrimitive(PrimitiveType.Cylinder, "BulbFilament", hintLightbulbRoot.transform,
            new Vector3(0f, 0.28f, 0f),
            new Vector3(0.06f, 0.16f, 0.06f),
            filamentMat, false);

        // 4. Threaded Metal Screw Base (Socket)
        CreatePrimitive(PrimitiveType.Cylinder, "ScrewSocket", hintLightbulbRoot.transform,
            new Vector3(0f, -0.01f, 0f),
            new Vector3(0.21f, 0.11f, 0.21f),
            screwSocketMat, false);

        // 5. Screw Thread Ridges (detailed metal bands)
        CreatePrimitive(PrimitiveType.Cylinder, "ThreadRidge1", hintLightbulbRoot.transform,
            new Vector3(0f, 0.02f, 0f),
            new Vector3(0.23f, 0.025f, 0.23f),
            screwSocketMat, false);
        CreatePrimitive(PrimitiveType.Cylinder, "ThreadRidge2", hintLightbulbRoot.transform,
            new Vector3(0f, -0.03f, 0f),
            new Vector3(0.23f, 0.025f, 0.23f),
            screwSocketMat, false);

        // 6. Black Electrical Contact at the very bottom
        CreatePrimitive(PrimitiveType.Sphere, "BottomContact", hintLightbulbRoot.transform,
            new Vector3(0f, -0.08f, 0f),
            new Vector3(0.12f, 0.06f, 0.12f),
            darkContactMat, false);

        // 7. Real Unity Point Light casting warm light onto the car below!
        hintPointLight = hintLightbulbRoot.AddComponent<Light>();
        hintPointLight.type = LightType.Point;
        hintPointLight.color = new Color(1.0f, 0.92f, 0.35f);
        hintPointLight.range = 3.6f;
        hintPointLight.intensity = 2.2f;
        hintPointLight.shadows = LightShadows.None;

        hintLightbulbRoot.SetActive(false);
    }

    private void OnHintButtonTapped()
    {
        if (!CanRequestHint)
        {
            if (IsHintActive)
            {
                transientMessage = "Move the highlighted vehicle first.";
                transientUntil = Time.unscaledTime + 1.8f;
            }
            return;
        }

        PlayUI();

        int requestToken = ++hintRequestToken;
        hintRequestPending = true;
        Action grantHint = () =>
        {
            // Ignore a delayed ad callback after the player has already moved,
            // reset, or changed level.
            if (requestToken != hintRequestToken)
                return;

            hintRequestPending = false;
            if (screenMode == ScreenMode.Playing && !isSolutionMode)
                TriggerHintLightbulb();
        };

        if (AdsManager.Instance != null)
        {
            AdsManager.Instance.ShowRewardedForHint(grantHint);
        }
        else
        {
            grantHint();
        }
    }

    private void TriggerHintLightbulb()
    {
        if (isSolutionMode)
        {
            ExitSolutionMode(true);
        }

        // A hint stays visible until a valid vehicle move hides it. Repeated
        // taps must not toggle it off or start another solver request.
        if (hintCoroutine != null || (hintLightbulbRoot != null && hintLightbulbRoot.activeSelf))
        {
            transientMessage = "Move the highlighted vehicle first.";
            transientUntil = Time.unscaledTime + 1.8f;
            return;
        }

        hintCoroutine = StartCoroutine(CalculateHintMoveCoroutine());
    }

    private void HideHintVisuals()
    {
        ++hintRequestToken;
        hintRequestPending = false;

        if (hintCoroutine != null)
        {
            StopCoroutine(hintCoroutine);
            hintCoroutine = null;
        }

        if (hintLightbulbRoot != null)
            hintLightbulbRoot.SetActive(false);

        hintVehicleIndex = -1;
    }

    private void UpdateHintVisuals()
    {
        if (hintLightbulbRoot != null && hintLightbulbRoot.activeSelf)
        {
            if (hintVehicleIndex >= 0 && hintVehicleIndex < vehicles.Count)
            {
                VehicleRuntime vehicle = vehicles[hintVehicleIndex];
                float carHeight = vehicle.definition.length >= 3 ? 0.88f : 0.72f;
                float bob = Mathf.Sin(Time.time * 4.0f) * 0.10f;
                hintLightbulbRoot.transform.position = vehicle.root.transform.position + Vector3.up * (carHeight + 0.52f + bob);
                hintLightbulbRoot.transform.rotation = Quaternion.Euler(0f, Time.time * 45f, 0f);

                if (hintPointLight != null)
                {
                    hintPointLight.intensity = 2.2f + Mathf.Sin(Time.time * 6.0f) * 0.6f;
                }
            }
            else
            {
                HideHintVisuals();
            }
        }
    }

    private IEnumerator CalculateHintMoveCoroutine()
    {
        byte[] starts = new byte[vehicles.Count];
        for (int i = 0; i < vehicles.Count; i++)
        {
            starts[i] = (byte)vehicles[i].start;
        }

        int targetIndex = -1;
        for (int i = 0; i < vehicles.Count; i++)
        {
            if (vehicles[i].definition.target)
            {
                targetIndex = i;
                break;
            }
        }

        if (targetIndex < 0 || starts[targetIndex] >= BoardSize - vehicles[targetIndex].definition.length)
        {
            hintCoroutine = null;
            yield break;
        }

        ulong startCode = Encode(starts);
        Queue<ulong> queue = new Queue<ulong>();
        HashSet<ulong> visited = new HashSet<ulong>();
        Dictionary<ulong, ulong> parent = new Dictionary<ulong, ulong>();
        Dictionary<ulong, SolverMove> moveIntoState = new Dictionary<ulong, SolverMove>();

        queue.Enqueue(startCode);
        visited.Add(startCode);

        ulong solvedCode = 0UL;
        bool found = false;
        int expanded = 0;
        int nodeLimit = Mathf.Clamp(Mathf.Max(25000, puzzle.dataset.stateCount * 3), 25000, 1000000);
        byte[] positions = new byte[vehicles.Count];

        while (queue.Count > 0 && expanded < nodeLimit)
        {
            ulong code = queue.Dequeue();
            DecodeInto(code, positions);
            expanded++;

            if (positions[targetIndex] >= BoardSize - vehicles[targetIndex].definition.length)
            {
                solvedCode = code;
                found = true;
                break;
            }

            for (int i = 0; i < vehicles.Count; i++)
            {
                int min;
                int max;
                GetStateBounds(i, positions, out min, out max);
                int current = positions[i];

                for (int destination = min; destination <= max; destination++)
                {
                    if (destination == current) continue;

                    byte old = positions[i];
                    positions[i] = (byte)destination;
                    ulong next = Encode(positions);
                    positions[i] = old;

                    if (!visited.Add(next)) continue;

                    parent[next] = code;
                    moveIntoState[next] = new SolverMove(i, destination);
                    queue.Enqueue(next);
                }
            }

            if ((expanded & 127) == 0)
                yield return null;
        }

        if (!found)
        {
            transientMessage = "No hint available from this position."; transientUntil = Time.unscaledTime + 2f;
            hintCoroutine = null;
            yield break;
        }

        // Backtrack to find the very first move from the current board state
        List<SolverMove> reversed = new List<SolverMove>();
        ulong cursor = solvedCode;
        while (cursor != startCode)
        {
            SolverMove move;
            ulong prev;
            if (!moveIntoState.TryGetValue(cursor, out move) || !parent.TryGetValue(cursor, out prev))
                break;
            reversed.Add(move);
            cursor = prev;
        }

        if (reversed.Count == 0)
        {
            hintCoroutine = null;
            yield break;
        }

        reversed.Reverse();
        SolverMove nextStep = reversed[0];

        EnsureHintLightbulb();
        hintVehicleIndex = nextStep.vehicle;
        hintLightbulbRoot.SetActive(true);
        UpdateHintVisuals();

        transientMessage = "Hint: Move vehicle " + vehicles[hintVehicleIndex].definition.id + "!"; transientUntil = Time.unscaledTime + 3f;
        hintCoroutine = null;
    }

    // --------------------------------------------------------------------
    // SOLUTION MODE ("Show Not Tell" Visual Step & Auto Solver)
    // --------------------------------------------------------------------

    public void RequestSolutionPanelWithAd()
    {
        EnterSolutionMode(false);
    }

    public void OpenSolutionPanel(bool fromBeginning)
    {
        EnterSolutionMode(fromBeginning);
    }

    public void CloseSolutionPanel(bool restoreInput)
    {
        ExitSolutionMode(restoreInput);
    }

    private void InvalidateSolution()
    {
        if (solutionCoroutine != null)
        {
            StopCoroutine(solutionCoroutine);
            solutionCoroutine = null;
        }

        solutionCalculating = false;
        solutionSteps.Clear();
        solutionBasisStarts = null;

        if (isSolutionMode)
            ExitSolutionMode(true);
    }

    public void EnterSolutionMode(bool fromBeginning)
    {
        if (screenMode != ScreenMode.Playing || isSolutionMode)
            return;

        Action grantSolution = () => EnterSolutionModeInternal(fromBeginning);
        if (AdsManager.Instance != null)
            AdsManager.Instance.ShowRewardedForHint(grantSolution);
        else
            grantSolution();
    }

    private void EnterSolutionModeInternal(bool fromBeginning)
    {
        if (screenMode != ScreenMode.Playing || isSolutionMode)
            return;

        solutionEntryMoveCount = moveCount;
        solutionEntryStarts = new int[vehicles.Count];
        for (int i = 0; i < vehicles.Count; i++)
            solutionEntryStarts[i] = vehicles[i].start;
        hasSolutionEntryState = true;

        if (solutionCoroutine != null)
        {
            StopCoroutine(solutionCoroutine);
            solutionCoroutine = null;
        }

        if (autoPlayCoroutine != null)
        {
            StopCoroutine(autoPlayCoroutine);
            autoPlayCoroutine = null;
        }

        isSolutionMode = true;
        isAutoPlaying = false;
        isStepAnimating = false;
        inputEnabled = false;
        selected = null;
        focusedVehicle = null;
        solutionCalculating = true;
        solutionSteps.Clear();
        solutionStepIndex = 0;
        HideSolutionVisuals();
        HideHintVisuals();

        solutionCoroutine = StartCoroutine(BuildSolutionModeCoroutine(fromBeginning));
    }

    private IEnumerator BuildSolutionModeCoroutine(bool fromBeginning)
    {
        solutionCalculating = true;

        byte[] starts = new byte[vehicles.Count];
        for (int i = 0; i < vehicles.Count; i++)
        {
            starts[i] = (byte)(fromBeginning ? vehicles[i].definition.start : vehicles[i].start);
        }

        solutionBasisStarts = (byte[])starts.Clone();

        // When solving from the beginning, show the beginning board while the
        // solver works. The saved gameplay state is restored when the player
        // exits solution mode.
        if (fromBeginning)
        {
            for (int i = 0; i < vehicles.Count; i++)
            {
                vehicles[i].start = starts[i];
                SetVehicleWorld(vehicles[i], vehicles[i].start);
            }
        }

        int targetIndex = -1;
        for (int i = 0; i < vehicles.Count; i++)
        {
            if (vehicles[i].definition.target)
            {
                targetIndex = i;
                break;
            }
        }

        if (targetIndex < 0)
        {
            solutionCalculating = false;
            ExitSolutionMode(true);
            yield break;
        }

        ulong startCode = Encode(starts);

        if (starts[targetIndex] >= BoardSize - vehicles[targetIndex].definition.length)
        {
            solutionCalculating = false;
            ExitSolutionMode(false);
            StartCoroutine(CompleteLevel());
            yield break;
        }

        Queue<ulong> queue = new Queue<ulong>();
        HashSet<ulong> visited = new HashSet<ulong>();
        Dictionary<ulong, ulong> parent = new Dictionary<ulong, ulong>();
        Dictionary<ulong, SolverMove> moveIntoState = new Dictionary<ulong, SolverMove>();

        queue.Enqueue(startCode);
        visited.Add(startCode);

        ulong solvedCode = 0UL;
        bool found = false;
        int expanded = 0;

        int nodeLimit = Mathf.Clamp(
            Mathf.Max(25000, puzzle.dataset.stateCount * 3),
            25000,
            1000000
        );
        byte[] positions = new byte[vehicles.Count];

        while (queue.Count > 0 && expanded < nodeLimit)
        {
            ulong code = queue.Dequeue();
            DecodeInto(code, positions);
            expanded++;

            if (positions[targetIndex] >= BoardSize - vehicles[targetIndex].definition.length)
            {
                solvedCode = code;
                found = true;
                break;
            }

            for (int i = 0; i < vehicles.Count; i++)
            {
                int min;
                int max;
                GetStateBounds(i, positions, out min, out max);

                int current = positions[i];

                for (int destination = min; destination <= max; destination++)
                {
                    if (destination == current)
                        continue;

                    byte old = positions[i];
                    positions[i] = (byte)destination;
                    ulong next = Encode(positions);
                    positions[i] = old;

                    if (!visited.Add(next))
                        continue;

                    parent[next] = code;
                    moveIntoState[next] = new SolverMove(i, destination);
                    queue.Enqueue(next);
                }
            }

            if ((expanded & 127) == 0)
                yield return null;
        }

        // If not found from current state and not starting from beginning, automatically reset to start and solve
        if (!found && !fromBeginning)
        {
            for (int i = 0; i < vehicles.Count; i++)
            {
                vehicles[i].start = vehicles[i].definition.start;
                SetVehicleWorld(vehicles[i], vehicles[i].start);
            }
            yield return StartCoroutine(BuildSolutionModeCoroutine(true));
            yield break;
        }

        if (!found)
        {
            solutionCalculating = false;
            ExitSolutionMode(true);
            yield break;
        }

        List<SolverMove> reversed = new List<SolverMove>();
        ulong cursor = solvedCode;

        while (cursor != startCode)
        {
            SolverMove move;
            ulong previous;

            if (!moveIntoState.TryGetValue(cursor, out move) ||
                !parent.TryGetValue(cursor, out previous))
            {
                break;
            }

            reversed.Add(move);
            cursor = previous;
        }

        reversed.Reverse();

        byte[] simulated = (byte[])starts.Clone();
        solutionSteps.Clear();

        for (int i = 0; i < reversed.Count; i++)
        {
            SolverMove move = reversed[i];
            int from = simulated[move.vehicle];

            solutionSteps.Add(
                new SolutionStep(move.vehicle, from, move.destination)
            );

            simulated[move.vehicle] = (byte)move.destination;
        }

        solutionCalculating = false;
        solutionCoroutine = null;
        solutionStepIndex = 0;

        EnsureSolutionVisuals();
        UpdateSolutionVisuals();

        if (tutorialGuideBuilding)
        {
            tutorialGuideSteps.Clear();
            for (int i = 0; i < solutionSteps.Count; i++)
            {
                SolutionStep step = solutionSteps[i];
                tutorialGuideSteps.Add(new SolutionStep(step.vehicle, step.from, step.destination));
            }

            tutorialGuideStepIndex = 0;
            tutorialGuideBuilding = false;
            ExitSolutionMode(true);
            UpdateTutorialGuideVisuals();
        }
    }

    private void GetStateBounds(int index, byte[] positions, out int min, out int max)
    {
        bool[,] occupied = solverOccupied;
        for (int x = 0; x < BoardSize; x++)
        {
            for (int y = 0; y < BoardSize; y++)
                occupied[x, y] = false;
        }

        for (int i = 0; i < puzzle.walls.Count; i++)
            occupied[puzzle.walls[i].x, puzzle.walls[i].y] = true;

        for (int i = 0; i < vehicles.Count; i++)
        {
            if (i == index)
                continue;

            VehicleDefinition d = vehicles[i].definition;
            int start = positions[i];

            for (int k = 0; k < d.length; k++)
            {
                int x = d.axis == Axis.Horizontal ? start + k : d.lane;
                int y = d.axis == Axis.Horizontal ? d.lane : start + k;

                if (x >= 0 && x < BoardSize && y >= 0 && y < BoardSize)
                    occupied[x, y] = true;
            }
        }

        VehicleDefinition v = vehicles[index].definition;
        int current = positions[index];

        min = current;
        max = current;

        if (v.axis == Axis.Horizontal)
        {
            for (int s = current - 1; s >= 0; s--)
            {
                if (occupied[s, v.lane])
                    break;
                min = s;
            }

            for (int s = current + 1; s <= BoardSize - v.length; s++)
            {
                int head = s + v.length - 1;
                if (occupied[head, v.lane])
                    break;
                max = s;
            }
        }
        else
        {
            for (int s = current - 1; s >= 0; s--)
            {
                if (occupied[v.lane, s])
                    break;
                min = s;
            }

            for (int s = current + 1; s <= BoardSize - v.length; s++)
            {
                int head = s + v.length - 1;
                if (occupied[v.lane, head])
                    break;
                max = s;
            }
        }
    }

    private ulong Encode(byte[] positions)
    {
        ulong code = 0UL;

        for (int i = 0; i < positions.Length; i++)
            code |= ((ulong)(positions[i] & 7)) << (i * 3);

        return code;
    }

    private void DecodeInto(ulong code, byte[] positions)
    {
        for (int i = 0; i < positions.Length; i++)
            positions[i] = (byte)((code >> (i * 3)) & 7UL);
    }

    private static Mesh s_cachedArrowMesh;
    private static Mesh GetOrCreateArrowMesh()
    {
        if (s_cachedArrowMesh != null)
            return s_cachedArrowMesh;

        Mesh mesh = new Mesh();
        mesh.name = "Unified_Solution_Arrow";

        float ws = 0.10f;  // shaft half-width (width = 0.20)
        float zb = -0.42f; // shaft back
        float zh = 0.04f;  // junction where arrowhead meets shaft
        float wh = 0.28f;  // arrowhead half-width (width = 0.56)
        float zt = 0.46f;  // sharp tip point
        float hy = 0.08f;  // half-height (height = 0.16)

        // 7 perimeter vertices in 2D (XZ plane)
        Vector2[] p2d = new Vector2[]
        {
            new Vector2(-ws, zb), // 0: Shaft Base Left
            new Vector2( ws, zb), // 1: Shaft Base Right
            new Vector2( ws, zh), // 2: Junction Right
            new Vector2( wh, zh), // 3: Arrowhead Corner Right
            new Vector2(0f,  zt), // 4: Arrowhead Tip
            new Vector2(-wh, zh), // 5: Arrowhead Corner Left
            new Vector2(-ws, zh)  // 6: Junction Left
        };

        System.Collections.Generic.List<Vector3> verts = new System.Collections.Generic.List<Vector3>();
        System.Collections.Generic.List<Vector3> norms = new System.Collections.Generic.List<Vector3>();
        System.Collections.Generic.List<int> tris = new System.Collections.Generic.List<int>();

        // 1. Top Face (Y = +hy)
        int topStart = verts.Count;
        for (int i = 0; i < 7; i++)
        {
            verts.Add(new Vector3(p2d[i].x, hy, p2d[i].y));
            norms.Add(Vector3.up);
        }
        // Shaft quad: (0, 6, 2) and (0, 2, 1)
        tris.Add(topStart + 0); tris.Add(topStart + 6); tris.Add(topStart + 2);
        tris.Add(topStart + 0); tris.Add(topStart + 2); tris.Add(topStart + 1);
        // Arrowhead triangle: (5, 4, 3)
        tris.Add(topStart + 5); tris.Add(topStart + 4); tris.Add(topStart + 3);

        // 2. Bottom Face (Y = -hy)
        int botStart = verts.Count;
        for (int i = 0; i < 7; i++)
        {
            verts.Add(new Vector3(p2d[i].x, -hy, p2d[i].y));
            norms.Add(Vector3.down);
        }
        tris.Add(botStart + 0); tris.Add(botStart + 2); tris.Add(botStart + 6);
        tris.Add(botStart + 0); tris.Add(botStart + 1); tris.Add(botStart + 2);
        tris.Add(botStart + 5); tris.Add(botStart + 3); tris.Add(botStart + 4);

        // 3. Side Walls (7 quads connecting bottom to top perimeter)
        for (int i = 0; i < 7; i++)
        {
            int next = (i + 1) % 7;
            Vector3 pA = new Vector3(p2d[i].x, -hy, p2d[i].y);
            Vector3 pB = new Vector3(p2d[next].x, -hy, p2d[next].y);
            Vector3 pC = new Vector3(p2d[next].x, hy, p2d[next].y);
            Vector3 pD = new Vector3(p2d[i].x, hy, p2d[i].y);

            Vector3 edge = pB - pA;
            Vector3 sideNorm = Vector3.Cross(Vector3.up, edge).normalized;

            int sideStart = verts.Count;
            verts.Add(pA); norms.Add(sideNorm);
            verts.Add(pB); norms.Add(sideNorm);
            verts.Add(pC); norms.Add(sideNorm);
            verts.Add(pD); norms.Add(sideNorm);

            tris.Add(sideStart + 0); tris.Add(sideStart + 3); tris.Add(sideStart + 2);
            tris.Add(sideStart + 0); tris.Add(sideStart + 2); tris.Add(sideStart + 1);
        }

        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();

        s_cachedArrowMesh = mesh;
        return mesh;
    }

    private void EnsureSolutionVisuals()
    {
        if (solutionArrowRoot != null)
            return;

        solutionArrowRoot = new GameObject("Solution Arrow Indicator");
        if (generatedRoot != null)
            solutionArrowRoot.transform.SetParent(generatedRoot, false);

        Material arrowMat = MakeEmissiveMaterial(new Color(0.10f, 0.96f, 0.65f), new Color(0.15f, 1.0f, 0.70f), 1.6f);

        // Single sleek unified 3D Arrow Model (Zero duplicate parts, zero stacked arrows)
        GameObject arrowModel = new GameObject("UnifiedArrowModel");
        arrowModel.transform.SetParent(solutionArrowRoot.transform, false);

        MeshFilter mf = arrowModel.AddComponent<MeshFilter>();
        mf.sharedMesh = GetOrCreateArrowMesh();

        MeshRenderer mr = arrowModel.AddComponent<MeshRenderer>();
        mr.sharedMaterial = arrowMat;

        // Ground landing pad marker at target destination
        Material padMat = MakeMaterial(new Color(0.12f, 0.96f, 0.65f), 0.1f, 0.7f);
        destinationPad = CreatePrimitive(PrimitiveType.Cube, "DestinationPad",
            generatedRoot != null ? generatedRoot : transform,
            Vector3.zero,
            Vector3.one,
            padMat, false);
        destinationPad.SetActive(false);

        solutionArrowRoot.SetActive(false);
    }

    private void UpdateSolutionVisuals()
    {
        EnsureSolutionVisuals();

        if (!isSolutionMode || solutionCalculating || solutionSteps.Count == 0 || solutionStepIndex >= solutionSteps.Count)
        {
            HideSolutionVisuals();
            return;
        }

        SolutionStep step = solutionSteps[solutionStepIndex];
        if (step.vehicle < 0 || step.vehicle >= vehicles.Count)
        {
            HideSolutionVisuals();
            return;
        }

        VehicleRuntime vehicle = vehicles[step.vehicle];
        Vector3 dir = GetStepDirection(vehicle, step.from, step.destination);

        float carHeight = vehicle.definition.length >= 3 ? 0.88f : 0.72f;
        arrowBasePosition = vehicle.root.transform.position + Vector3.up * carHeight;
        arrowDirection = dir;

        solutionArrowRoot.transform.position = arrowBasePosition;
        solutionArrowRoot.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
        solutionArrowRoot.SetActive(true);

        UpdateDestinationPad(vehicle, step.destination);
    }

    private void HideSolutionVisuals()
    {
        if (solutionArrowRoot != null)
            solutionArrowRoot.SetActive(false);
        if (destinationPad != null)
            destinationPad.SetActive(false);
    }

    private void UpdateDestinationPad(VehicleRuntime vehicle, int destination)
    {
        if (destinationPad == null)
            return;

        float offset = (vehicle.definition.length - 1) * CellSize * 0.5f;
        Vector3 p;
        Vector3 scale;

        if (vehicle.definition.axis == Axis.Horizontal)
        {
            p = GridCellWorld(destination, vehicle.definition.lane);
            p.x += offset;
            scale = new Vector3(vehicle.definition.length * CellSize - 0.14f, 0.06f, CellSize - 0.22f);
        }
        else
        {
            p = GridCellWorld(vehicle.definition.lane, destination);
            p.z += offset;
            scale = new Vector3(CellSize - 0.22f, 0.06f, vehicle.definition.length * CellSize - 0.14f);
        }

        p.y = 0.035f;
        destinationPad.transform.position = p;
        destinationPad.transform.localScale = scale;
        destinationPad.SetActive(true);
    }

    private Vector3 GetStepDirection(VehicleRuntime vehicle, int from, int destination)
    {
        if (vehicle.definition.axis == Axis.Horizontal)
            return destination > from ? Vector3.right : -Vector3.right;
        else
            return destination > from ? Vector3.forward : -Vector3.forward;
    }

    private void UpdateSolutionMode()
    {
        bool stepBack = false;
        bool stepForward = false;
        bool toggleAuto = false;
        bool exit = false;

#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null)
        {
            if (Keyboard.current.leftArrowKey.wasPressedThisFrame || Keyboard.current.aKey.wasPressedThisFrame)
                stepBack = true;
            if (Keyboard.current.rightArrowKey.wasPressedThisFrame || Keyboard.current.dKey.wasPressedThisFrame)
                stepForward = true;
            if (Keyboard.current.spaceKey.wasPressedThisFrame)
                toggleAuto = true;
            if (Keyboard.current.escapeKey.wasPressedThisFrame)
                exit = true;
        }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A))
            stepBack = true;
        if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D))
            stepForward = true;
        if (Input.GetKeyDown(KeyCode.Space))
            toggleAuto = true;
        if (Input.GetKeyDown(KeyCode.Escape))
            exit = true;
#endif

        if (exit)
        {
            ExitSolutionMode(true);
            return;
        }

        if (toggleAuto && !solutionCalculating)
        {
            ToggleAutoPlay();
            return;
        }

        if (stepBack && !isStepAnimating && !isAutoPlaying && !solutionCalculating)
        {
            StepSolutionBackward();
        }
        else if (stepForward && !isStepAnimating && !isAutoPlaying && !solutionCalculating)
        {
            StepSolutionForward();
        }

        // Dynamic bobbing & pulsing animation for the 3D Arrow
        if (solutionArrowRoot != null && solutionArrowRoot.activeSelf && !isStepAnimating)
        {
            float bob = Mathf.Sin(Time.time * 5.5f) * 0.08f;
            float pulse = (Mathf.Sin(Time.time * 7.5f) + 1f) * 0.5f;
            solutionArrowRoot.transform.position = arrowBasePosition + Vector3.up * bob + arrowDirection * (pulse * 0.18f);
        }
    }

    private void StepSolutionForward()
    {
        if (isStepAnimating || solutionStepIndex >= solutionSteps.Count || solutionCalculating)
            return;

        StartCoroutine(ExecuteStepForwardCoroutine());
    }

    private IEnumerator ExecuteStepForwardCoroutine()
    {
        isStepAnimating = true;
        HideSolutionVisuals();

        SolutionStep step = solutionSteps[solutionStepIndex];
        VehicleRuntime vehicle = vehicles[step.vehicle];

        yield return StartCoroutine(AnimateSolutionMove(vehicle, step.from, step.destination));

        solutionStepIndex++;
        moveCount++;

        if (solutionStepIndex >= solutionSteps.Count)
        {
            if (vehicle.definition.target && IsSolved())
            {
                ExitSolutionMode(false);
                StartCoroutine(CompleteLevel());
                yield break;
            }
        }

        UpdateSolutionVisuals();
        isStepAnimating = false;
    }

    private void StepSolutionBackward()
    {
        if (isStepAnimating || solutionStepIndex <= 0 || solutionCalculating)
            return;

        StartCoroutine(ExecuteStepBackwardCoroutine());
    }

    private IEnumerator ExecuteStepBackwardCoroutine()
    {
        isStepAnimating = true;
        HideSolutionVisuals();

        solutionStepIndex--;
        SolutionStep step = solutionSteps[solutionStepIndex];
        VehicleRuntime vehicle = vehicles[step.vehicle];

        yield return StartCoroutine(AnimateSolutionMove(vehicle, step.destination, step.from));

        moveCount = Mathf.Max(0, moveCount - 1);

        UpdateSolutionVisuals();
        isStepAnimating = false;
    }

    private void ToggleAutoPlay()
    {
        if (isAutoPlaying)
        {
            isAutoPlaying = false;
            if (autoPlayCoroutine != null)
            {
                StopCoroutine(autoPlayCoroutine);
                autoPlayCoroutine = null;
            }
        }
        else
        {
            if (solutionStepIndex >= solutionSteps.Count)
            {
                ResetToSolutionStart();
            }

            isAutoPlaying = true;
            autoPlayCoroutine = StartCoroutine(AutoPlayCoroutine());
        }
    }

    private IEnumerator AutoPlayCoroutine()
    {
        while (isAutoPlaying && solutionStepIndex < solutionSteps.Count)
        {
            UpdateSolutionVisuals();

            float t = 0f;
            while (t < 0.20f)
            {
                if (!isAutoPlaying) yield break;
                t += Time.deltaTime;
                yield return null;
            }

            SolutionStep step = solutionSteps[solutionStepIndex];
            VehicleRuntime vehicle = vehicles[step.vehicle];

            HideSolutionVisuals();
            isStepAnimating = true;

            yield return StartCoroutine(AnimateSolutionMove(vehicle, step.from, step.destination));

            solutionStepIndex++;
            moveCount++;
            isStepAnimating = false;

            if (solutionStepIndex >= solutionSteps.Count)
            {
                if (vehicle.definition.target && IsSolved())
                {
                    isAutoPlaying = false;
                    ExitSolutionMode(false);
                    StartCoroutine(CompleteLevel());
                    yield break;
                }
            }

            t = 0f;
            while (t < 0.22f)
            {
                if (!isAutoPlaying) yield break;
                t += Time.deltaTime;
                yield return null;
            }
        }

        isAutoPlaying = false;
        autoPlayCoroutine = null;
        UpdateSolutionVisuals();
    }

    private IEnumerator AnimateSolutionMove(VehicleRuntime vehicle, int fromStart, int toStart)
    {
        isStepAnimating = true;
        SetVehicleWorld(vehicle, fromStart);
        Vector3 fromPos = vehicle.root.transform.position;
        SetVehicleWorld(vehicle, toStart);
        Vector3 toPos = vehicle.root.transform.position;
        vehicle.root.transform.position = fromPos;
        vehicle.start = toStart;

        float duration = 0.16f;
        float t = 0f;

        while (t < duration)
        {
            t += Time.deltaTime;
            float p = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / duration));
            vehicle.root.transform.position = Vector3.Lerp(fromPos, toPos, p);
            yield return null;
        }

        vehicle.root.transform.position = toPos;
        PlayMove();
        isStepAnimating = false;
    }

    private void ResetToSolutionStart()
    {
        if (isAutoPlaying)
        {
            isAutoPlaying = false;
            if (autoPlayCoroutine != null)
            {
                StopCoroutine(autoPlayCoroutine);
                autoPlayCoroutine = null;
            }
        }

        if (solutionBasisStarts != null && solutionBasisStarts.Length == vehicles.Count)
        {
            for (int i = 0; i < vehicles.Count; i++)
            {
                vehicles[i].start = solutionBasisStarts[i];
                SetVehicleWorld(vehicles[i], vehicles[i].start);
            }
        }
        else
        {
            for (int i = 0; i < vehicles.Count; i++)
            {
                vehicles[i].start = vehicles[i].definition.start;
                SetVehicleWorld(vehicles[i], vehicles[i].start);
            }
        }

        solutionStepIndex = 0;
        moveCount = 0;
        UpdateSolutionVisuals();
    }

    public void ExitSolutionMode(bool restorePlayInput)
    {
        tutorialGuideBuilding = false;
        isSolutionMode = false;
        isAutoPlaying = false;
        isStepAnimating = false;

        if (autoPlayCoroutine != null)
        {
            StopCoroutine(autoPlayCoroutine);
            autoPlayCoroutine = null;
        }

        if (solutionCoroutine != null)
        {
            StopCoroutine(solutionCoroutine);
            solutionCoroutine = null;
        }

        HideSolutionVisuals();

        if (restorePlayInput && hasSolutionEntryState && solutionEntryStarts != null &&
            solutionEntryStarts.Length == vehicles.Count)
        {
            for (int i = 0; i < vehicles.Count; i++)
            {
                vehicles[i].start = solutionEntryStarts[i];
                SetVehicleWorld(vehicles[i], vehicles[i].start);
            }

            moveCount = solutionEntryMoveCount;
        }

        solutionEntryStarts = null;
        hasSolutionEntryState = false;

        if (restorePlayInput && screenMode == ScreenMode.Playing)
        {
            inputEnabled = true;
            FocusFirstMovableVehicle();
        }
    }

    private void DrawSolutionModeHUD()
    {
        Rect safe = SafeRect();

        // Sleek top status bar
        float topBarH = Mathf.Clamp(54f * uiScale, 46f, 68f);
        Rect top = new Rect(safe.x, safe.y, safe.width, topBarH);
        GUI.Box(top, "", hudBarStyle);

        float btnW = Mathf.Clamp(96f * uiScale, 78f, 120f);
        float btnH = Mathf.Clamp(topBarH - 12f * uiScale, 36f, 52f);
        float btnY = safe.y + (topBarH - btnH) * 0.5f;
        int btnFont = Mathf.RoundToInt(16f * uiScale);

        // Exit Button (Top Left)
        if (DrawFittedButton(new Rect(safe.x + 10f * uiScale, btnY, btnW, btnH), "✕ EXIT", dangerButtonStyle, btnFont, 12))
        {
            PlayUI();
            ExitSolutionMode(true);
            return;
        }

        // Reset Button (Top Right)
        if (DrawFittedButton(new Rect(safe.x + safe.width - btnW - 10f * uiScale, btnY, btnW, btnH), "↺ REPLAY", buttonStyle, btnFont, 12))
        {
            PlayUI();
            ResetToSolutionStart();
            return;
        }

        // Center Step Indicator and Progress Bar
        int total = solutionSteps.Count;
        int current = Mathf.Clamp(solutionStepIndex, 0, total);
        string stepLabel = solutionCalculating
            ? "CALCULATING..."
            : (total > 0 ? "STEP " + (current < total ? (current + 1) : total) + " / " + total : "NO MOVES REQUIRED");

        float centerW = Mathf.Max(140f, safe.width - (btnW + 20f * uiScale) * 2f);
        float centerX = safe.x + (safe.width - centerW) * 0.5f;
        DrawFittedLabel(new Rect(centerX, safe.y + 4f * uiScale, centerW, topBarH * 0.50f),
            stepLabel, hudStepStyle, Mathf.RoundToInt(18f * uiScale), 13);

        float barWidth = Mathf.Min(320f * uiScale, centerW - 20f);
        float barHeight = 8f * uiScale;
        float barX = safe.x + (safe.width - barWidth) * 0.5f;
        float barY = safe.y + topBarH - barHeight - 8f * uiScale;

        if (solutionBarBgTexture != null)
            GUI.DrawTexture(new Rect(barX, barY, barWidth, barHeight), solutionBarBgTexture, ScaleMode.StretchToFill);

        if (total > 0 && accentButtonTexture != null)
        {
            float fill = (float)current / total;
            GUI.DrawTexture(new Rect(barX, barY, barWidth * fill, barHeight), accentButtonTexture, ScaleMode.StretchToFill);
        }

        if (solutionCalculating)
        {
            Rect calcRect = new Rect(safe.x + (safe.width - 240f * uiScale) * 0.5f, safe.y + (safe.height - 70f * uiScale) * 0.5f, 240f * uiScale, 70f * uiScale);
            GUI.Box(calcRect, "", chipStyle);
            DrawFittedLabel(calcRect, "FINDING ROUTE...", headingStyle, Mathf.RoundToInt(20f * uiScale), 14);
            return;
        }

        // Minimalist Bottom Dock Controller (PREV, AUTO, NEXT)
        float dockW = Mathf.Min(380f * uiScale, safe.width - 24f);
        float dockH = Mathf.Clamp(52f * uiScale, 44f, 64f);
        Rect dock = new Rect(safe.x + (safe.width - dockW) * 0.5f, safe.y + safe.height - dockH - 10f * uiScale, dockW, dockH);
        GUI.Box(dock, "", chipStyle);

        float segW = (dock.width - 20f) / 3f;
        float dockBtnH = dockH - 12f;
        float dockBtnY = dock.y + 6f;
        int dockFont = Mathf.RoundToInt(16f * uiScale);

        // Previous Step Button
        GUI.enabled = solutionStepIndex > 0 && !isStepAnimating && !isAutoPlaying;
        if (DrawFittedButton(new Rect(dock.x + 5f, dockBtnY, segW, dockBtnH), "◀ PREV", buttonStyle, dockFont, 12))
        {
            PlayUI();
            StepSolutionBackward();
        }
        GUI.enabled = true;

        // Auto-Play Toggle Button
        string autoLabel = isAutoPlaying ? "❚❚ PAUSE" : "▶ AUTO";
        GUIStyle autoStyle = isAutoPlaying ? dangerButtonStyle : accentButtonStyle;
        GUI.enabled = !isStepAnimating;
        if (DrawFittedButton(new Rect(dock.x + 10f + segW, dockBtnY, segW, dockBtnH), autoLabel, autoStyle, dockFont, 12))
        {
            PlayUI();
            ToggleAutoPlay();
        }
        GUI.enabled = true;

        // Next Step Button
        GUI.enabled = solutionStepIndex < solutionSteps.Count && !isStepAnimating && !isAutoPlaying;
        if (DrawFittedButton(new Rect(dock.x + 15f + segW * 2f, dockBtnY, segW, dockBtnH), "NEXT ▶", buttonStyle, dockFont, 12))
        {
            PlayUI();
            StepSolutionForward();
        }
        GUI.enabled = true;
    }

    private Rect SafeRect()
    {
        Rect s = Screen.safeArea;
        return new Rect(s.x, Screen.height - s.y - s.height, s.width, s.height);
    }

    private Texture2D MakeTexture(Color color)
    {
        Texture2D texture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        texture.SetPixel(0, 0, color);
        texture.Apply();
        return texture;
    }

    // --------------------------------------------------------------------
    // FACTORY / MATERIALS / THEMES
    // --------------------------------------------------------------------

    private GameObject CreateBox(
        string objectName,
        Transform parent,
        Vector3 localPosition,
        Vector3 localScale,
        Material material,
        bool keepCollider)
    {
        return CreatePrimitive(
            PrimitiveType.Cube,
            objectName,
            parent,
            localPosition,
            localScale,
            material,
            keepCollider);
    }

    private GameObject CreatePrimitive(
        PrimitiveType type,
        string objectName,
        Transform parent,
        Vector3 localPosition,
        Vector3 localScale,
        Material material,
        bool keepCollider)
    {
        GameObject obj = GameObject.CreatePrimitive(type);
        obj.name = objectName;
        obj.transform.SetParent(parent, false);
        obj.transform.localPosition = localPosition;
        obj.transform.localScale = localScale;

        Renderer renderer = obj.GetComponent<Renderer>();
        if (renderer != null && material != null)
            renderer.sharedMaterial = material;

        Collider collider = obj.GetComponent<Collider>();
        if (collider != null && !keepCollider)
        {
            collider.enabled = false;
            Destroy(collider);
        }

        return obj;
    }

    private Material MakeMaterial(Color color, float metallic, float smoothness)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");

        if (shader == null)
            shader = Shader.Find("Standard");

        if (shader == null)
            shader = Shader.Find("Unlit/Color");

        Material material = new Material(shader);
        material.color = color;

        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", color);

        if (material.HasProperty("_Metallic"))
            material.SetFloat("_Metallic", metallic);

        if (material.HasProperty("_Smoothness"))
            material.SetFloat("_Smoothness", smoothness);

        return material;
    }

    private Material MakeEmissiveMaterial(Color baseColor, Color emissionColor, float intensity = 1.0f)
    {
        Material material = MakeMaterial(baseColor, 0.1f, 0.6f);
        material.EnableKeyword("_EMISSION");
        if (material.HasProperty("_EmissionColor"))
            material.SetColor("_EmissionColor", emissionColor * intensity);
        return material;
    }

    private string BiomeName(int level)
    {
        int biomeIndex = ((level - 1) / 20) % 9;
        switch (biomeIndex)
        {
            case 0: return "SPRING VALLEY";
            case 1: return "SAGUARO DESERT";
            case 2: return "AUTUMN GROVE";
            case 3: return "FROSTPEAK WINTER";
            case 4: return "PINE WILDWOOD";
            case 5: return "RED ROCK CANYON";
            case 6: return "MANGROVE BAYOU";
            case 7: return "CORAL COAST";
            default: return "VOLCANIC RIDGE";
        }
    }

    private Theme GetTheme(int level)
    {
        int biomeIndex = ((level - 1) / 20) % 9;

        switch (biomeIndex)
        {
            case 0: // 1. Spring Blossom Valley (Temperate Spring Meadow)
                return new Theme(
                    "Spring Valley",
                    new Color(0.14f, 0.17f, 0.19f),       // asphalt: crisp dark charcoal
                    new Color(0.26f, 0.48f, 0.22f),       // ground: lush meadow green
                    new Color(0.77f, 0.79f, 0.74f),       // curb: light garden stone
                    new Color(0.98f, 0.80f, 0.18f),       // accent: dandelion yellow
                    new Color(0.48f, 0.72f, 0.90f),       // sky: sunny azure
                    new Color(0.45f, 0.58f, 0.48f),       // building
                    new Color(1.00f, 0.96f, 0.88f),       // sun: warm sunlight
                    1.28f);

            case 1: // 2. Sunbaked Saguaro Desert (Sonoran Arid Desert)
                return new Theme(
                    "Saguaro Desert",
                    new Color(0.22f, 0.18f, 0.16f),       // asphalt: dark baked clay
                    new Color(0.76f, 0.54f, 0.32f),       // ground: warm golden sand
                    new Color(0.86f, 0.76f, 0.64f),       // curb: sunbleached sandstone
                    new Color(0.98f, 0.58f, 0.14f),       // accent: desert flame orange
                    new Color(0.92f, 0.75f, 0.52f),       // sky: bright sunny desert sky
                    new Color(0.62f, 0.46f, 0.34f),       // building
                    new Color(1.00f, 0.92f, 0.75f),       // sun: brilliant desert sun
                    1.35f);

            case 2: // 3. Autumn Amber Grove (New England Fall Woodland)
                return new Theme(
                    "Autumn Grove",
                    new Color(0.16f, 0.14f, 0.13f),       // asphalt: espresso asphalt
                    new Color(0.50f, 0.28f, 0.14f),       // ground: rich copper autumn floor
                    new Color(0.76f, 0.68f, 0.58f),       // curb: autumn cobblestone
                    new Color(0.98f, 0.62f, 0.14f),       // accent: maple gold
                    new Color(0.88f, 0.58f, 0.42f),       // sky: golden hour twilight
                    new Color(0.55f, 0.40f, 0.32f),       // building
                    new Color(1.00f, 0.85f, 0.65f),       // sun: warm amber
                    1.22f);

            case 3: // 4. Frostpeak Winter (Subarctic Snowy Mountains)
                return new Theme(
                    "Frostpeak Winter",
                    new Color(0.11f, 0.12f, 0.15f),       // asphalt: icy charcoal
                    new Color(0.88f, 0.92f, 0.96f),       // ground: crisp frosted snow
                    new Color(0.70f, 0.76f, 0.84f),       // curb: frosted blue stone
                    new Color(0.22f, 0.86f, 0.94f),       // accent: glacial turquoise
                    new Color(0.58f, 0.74f, 0.88f),       // sky: arctic pale blue
                    new Color(0.42f, 0.48f, 0.58f),       // building
                    new Color(0.92f, 0.96f, 1.00f),       // sun: crisp daylight
                    1.26f);

            case 4: // 5. Deep Pine Wildwood (Pacific Northwest Evergreen Forest)
                return new Theme(
                    "Pine Wildwood",
                    new Color(0.13f, 0.15f, 0.14f),       // asphalt: dark damp asphalt
                    new Color(0.20f, 0.35f, 0.18f),       // ground: deep pine needle forest floor
                    new Color(0.56f, 0.60f, 0.52f),       // curb: mossy river stone
                    new Color(0.42f, 0.84f, 0.36f),       // accent: fresh fern green
                    new Color(0.40f, 0.62f, 0.76f),       // sky: crisp alpine mountain sky
                    new Color(0.32f, 0.44f, 0.35f),       // building
                    new Color(1.00f, 0.98f, 0.90f),       // sun: alpine sunlight
                    1.25f);

            case 5: // 6. Red Rock Canyon (Utah / Arizona Red Rock Badlands)
                return new Theme(
                    "Red Rock Canyon",
                    new Color(0.18f, 0.14f, 0.12f),       // asphalt: dark sandstone gravel
                    new Color(0.68f, 0.32f, 0.18f),       // ground: rich terracotta red rock
                    new Color(0.82f, 0.58f, 0.42f),       // curb: red canyon stone
                    new Color(0.96f, 0.38f, 0.12f),       // accent: fiery rust red
                    new Color(0.94f, 0.62f, 0.40f),       // sky: sunset canyon sky
                    new Color(0.58f, 0.36f, 0.28f),       // building
                    new Color(1.00f, 0.82f, 0.60f),       // sun: sunset gold
                    1.34f);

            case 6: // 7. Mangrove Bayou (Louisiana / Florida Wetlands & Swamp)
                return new Theme(
                    "Mangrove Bayou",
                    new Color(0.12f, 0.14f, 0.12f),       // asphalt: wet swamp blacktop
                    new Color(0.24f, 0.32f, 0.20f),       // ground: dark marsh peat & moss
                    new Color(0.48f, 0.52f, 0.42f),       // curb: weathered wetland timber/stone
                    new Color(0.35f, 0.78f, 0.45f),       // accent: bayou moss green
                    new Color(0.52f, 0.64f, 0.60f),       // sky: humid overcast swamp sky
                    new Color(0.36f, 0.42f, 0.35f),       // building
                    new Color(0.95f, 0.95f, 0.82f),       // sun: filtered marsh light
                    1.15f);

            case 7: // 8. Tropical Coral Coast (Coastal Shore & Reef Lagoon)
                return new Theme(
                    "Coral Coast",
                    new Color(0.14f, 0.18f, 0.22f),       // asphalt: coastal damp promenade
                    new Color(0.82f, 0.78f, 0.65f),       // ground: sunbleached beach sand
                    new Color(0.72f, 0.80f, 0.84f),       // curb: weathered coral seawall
                    new Color(0.18f, 0.86f, 0.88f),       // accent: vibrant tropical cyan
                    new Color(0.38f, 0.78f, 0.94f),       // sky: radiant tropical turquoise sky
                    new Color(0.40f, 0.56f, 0.65f),       // building
                    new Color(1.00f, 0.98f, 0.85f),       // sun: bright tropical sunlight
                    1.32f);

            default: // 9. Volcanic Basalt Ridge (Basalt Slopes & Lava Ashfield)
                return new Theme(
                    "Volcanic Ridge",
                    new Color(0.08f, 0.08f, 0.09f),       // asphalt: pure obsidian volcanic rock
                    new Color(0.20f, 0.18f, 0.18f),       // ground: dark volcanic ash & cinder
                    new Color(0.45f, 0.42f, 0.42f),       // curb: charred basalt stone
                    new Color(0.96f, 0.36f, 0.10f),       // accent: molten magma orange
                    new Color(0.55f, 0.42f, 0.38f),       // sky: volcanic smoke twilight
                    new Color(0.35f, 0.32f, 0.32f),       // building
                    new Color(1.00f, 0.70f, 0.45f),       // sun: warm embers glow
                    1.18f);
        }
    }

    // ========================================================================
    // AAA ATMOSPHERE, LIGHTING & VFX SYSTEM
    // ========================================================================

    private void ApplyStageAtmosphereAndLighting(Theme theme, int level)
    {
        int stage = ((level - 1) % 20) + 1; // 1 to 20
        int biomeIndex = ((level - 1) / 20) % 9;

        // Dynamic Stage Time-of-Day Progression across the 20 levels in each world:
        // Stages 1-5: Crisp Morning Dawn
        // Stages 6-12: Brilliant High Noon Zenith
        // Stages 13-17: Cinematic Golden Hour Sunset
        // Stages 18-20: Magical Twilight & Starlit Dusk (with warm glowing campfires & lanterns!)

        Color skyColor;
        Color sunColor;
        float sunIntensity;
        Quaternion sunRot;

        if (stage <= 5)
        {
            // Morning Dawn: gentle morning angle, warm apricot dawn sunlight
            float t = (stage - 1) / 4.0f;
            skyColor = Color.Lerp(new Color(0.70f, 0.78f, 0.88f), theme.sky, 0.65f + t * 0.35f);
            sunColor = Color.Lerp(new Color(1.00f, 0.88f, 0.74f), theme.sunColor, t);
            sunIntensity = Mathf.Lerp(theme.sunIntensity * 0.90f, theme.sunIntensity, t);
            sunRot = Quaternion.Euler(34f + t * 6f, -48f + t * 8f, 0f);
            RenderSettings.ambientLight = Color.Lerp(new Color(0.42f, 0.46f, 0.54f), new Color(0.55f, 0.55f, 0.58f), t);
        }
        else if (stage <= 12)
        {
            // High Noon Zenith: crisp, brilliant daylight with punchy shadows
            float t = (stage - 6) / 6.0f;
            skyColor = theme.sky;
            sunColor = theme.sunColor;
            sunIntensity = theme.sunIntensity * 1.05f;
            sunRot = Quaternion.Euler(52f - t * 4f, -28f - t * 6f, 0f);
            RenderSettings.ambientLight = new Color(0.58f, 0.58f, 0.60f);
        }
        else if (stage <= 17)
        {
            // Golden Sunset: low dramatic sun angle, long rich shadows, warm amber/coral glow
            float t = (stage - 13) / 4.0f;
            Color sunsetSkyTint = new Color(0.92f, 0.52f, 0.36f);
            skyColor = Color.Lerp(theme.sky, sunsetSkyTint, 0.45f + t * 0.45f);
            sunColor = Color.Lerp(theme.sunColor, new Color(1.00f, 0.65f, 0.35f), t);
            sunIntensity = Mathf.Lerp(theme.sunIntensity, theme.sunIntensity * 1.15f, t);
            sunRot = Quaternion.Euler(24f - t * 4f, -54f - t * 6f, 0f);
            RenderSettings.ambientLight = Color.Lerp(new Color(0.55f, 0.50f, 0.48f), new Color(0.60f, 0.42f, 0.35f), t);
        }
        else
        {
            // Magical Twilight & Starlit Dusk: deep mystical indigo sky, cool moonlight, and active warm campfires/lanterns!
            float t = (stage - 18) / 2.0f;
            skyColor = Color.Lerp(new Color(0.12f, 0.14f, 0.28f), new Color(0.06f, 0.08f, 0.16f), t);
            sunColor = Color.Lerp(new Color(0.60f, 0.75f, 0.95f), new Color(0.45f, 0.60f, 0.85f), t);
            sunIntensity = 0.65f;
            sunRot = Quaternion.Euler(20f, -68f, 0f);
            RenderSettings.ambientLight = new Color(0.22f, 0.24f, 0.35f);

            // Nighttime Warm Lanterns & Campfire Lights
            SpawnNightLights(biomeIndex, level);
        }

        if (gameCamera != null)
            gameCamera.backgroundColor = skyColor;

        if (sun != null)
        {
            sun.color = sunColor;
            sun.intensity = sunIntensity;
            sun.transform.rotation = sunRot;
        }
    }

    private void SpawnNightLights(int biomeIndex, int level)
    {
        // 1. West Narrative Campfire / Hearth Light
        GameObject campObj = new GameObject("Night_Campfire_Light");
        campObj.transform.SetParent(generatedRoot, false);
        campObj.transform.position = new Vector3(-5.8f, 0.65f, 0.0f);
        Light campLight = campObj.AddComponent<Light>();
        campLight.type = LightType.Point;
        campLight.color = new Color(1.0f, 0.62f, 0.20f);
        campLight.range = 7.5f;
        campLight.intensity = 2.4f;
        campObj.AddComponent<LightFlicker>();

        // 2. East Runway Gateway Lanterns
        float exitZ = GridCellWorld(0, puzzle.targetRow).z;
        CreateLanternPost(new Vector3(5.2f, 0.8f, exitZ + 1.6f));
        CreateLanternPost(new Vector3(5.2f, 0.8f, exitZ - 1.6f));
    }

    private void CreateLanternPost(Vector3 pos)
    {
        GameObject lantern = new GameObject("Gateway_Lantern");
        lantern.transform.SetParent(generatedRoot, false);
        lantern.transform.position = pos;
        Light l = lantern.AddComponent<Light>();
        l.type = LightType.Point;
        l.color = new Color(1.0f, 0.78f, 0.40f);
        l.range = 5.5f;
        l.intensity = 1.9f;
        lantern.AddComponent<LightFlicker>();
    }

    private void BuildBiomePedestal(Theme theme, int biomeIndex)
    {
        float width = BoardSize * CellSize;

        // Architectural Tiered Plinth (Beveled base transition)
        CreateBox("Pedestal_Tier1", generatedRoot,
            new Vector3(0f, -0.22f, 0f),
            new Vector3(width + 0.85f, 0.16f, width + 0.85f),
            curbMaterial, false);

        CreateBox("Pedestal_Tier2", generatedRoot,
            new Vector3(0f, -0.32f, 0f),
            new Vector3(width + 1.65f, 0.16f, width + 1.65f),
            curbMaterial, false);

        // Biome-specific Water / Magma / Ice Accent Foundations
        switch (biomeIndex)
        {
            case 6: // Mangrove Bayou: Murky Reflective Marsh Water
                Material bayouWater = MakeMaterial(new Color(0.12f, 0.22f, 0.16f), 0.20f, 0.92f);
                CreateBox("Bayou_Water_North", generatedRoot, new Vector3(-1.0f, -0.16f, 6.2f), new Vector3(14.0f, 0.08f, 3.2f), bayouWater, false);
                CreateBox("Bayou_Water_West", generatedRoot, new Vector3(-6.2f, -0.16f, 0.0f), new Vector3(3.2f, 0.08f, 12.0f), bayouWater, false);
                break;

            case 7: // Coral Coast: Turquoise Lagoon Shore Fringe
                Material lagoonWater = MakeMaterial(new Color(0.15f, 0.72f, 0.82f), 0.10f, 0.96f);
                CreateBox("Lagoon_Water_North", generatedRoot, new Vector3(0.0f, -0.15f, 6.5f), new Vector3(16.0f, 0.08f, 3.6f), lagoonWater, false);
                CreateBox("Lagoon_Water_West", generatedRoot, new Vector3(-6.5f, -0.15f, 0.0f), new Vector3(3.6f, 0.08f, 14.0f), lagoonWater, false);
                break;

            case 8: // Volcanic Ridge: Molten Magma Fissures
                Material magmaMat = MakeEmissiveMaterial(new Color(0.95f, 0.24f, 0.05f), new Color(1.0f, 0.45f, 0.08f), 2.8f);
                CreateBox("Magma_Vein_1", generatedRoot, new Vector3(-3.5f, -0.16f, 5.8f), new Vector3(4.5f, 0.06f, 0.45f), magmaMat, false);
                CreateBox("Magma_Vein_2", generatedRoot, new Vector3(2.5f, -0.16f, 6.0f), new Vector3(5.2f, 0.06f, 0.40f), magmaMat, false);
                CreateBox("Magma_Vein_West", generatedRoot, new Vector3(-5.8f, -0.16f, -1.2f), new Vector3(0.50f, 0.06f, 4.8f), magmaMat, false);
                break;

            case 3: // Frostpeak Winter: Glacial Ice Shelf
                Material iceMat = MakeMaterial(new Color(0.65f, 0.82f, 0.94f), 0.35f, 0.95f);
                CreateBox("Ice_Shelf_North", generatedRoot, new Vector3(0.0f, -0.16f, 6.0f), new Vector3(14.0f, 0.08f, 2.6f), iceMat, false);
                CreateBox("Ice_Shelf_West", generatedRoot, new Vector3(-6.0f, -0.16f, 0.0f), new Vector3(2.6f, 0.08f, 12.0f), iceMat, false);
                break;
        }
    }


    // ====================================================================
    // AUDIO GENERATION & PLAYBACK
    // ====================================================================

    private void SetupAudio()
    {
        sfxEnabled = PlayerPrefs.GetInt("Settings_SFX", 1) != 0;
        sfxVolume = PlayerPrefs.GetFloat("Settings_Volume", 1.0f);
        bgmEnabled = PlayerPrefs.GetInt("Settings_BGM_Enabled", 1) != 0;
        bgmVolume = PlayerPrefs.GetFloat("Settings_BGM_Volume", 0.85f);
        if (audioSource == null)
            audioSource = GetComponent<AudioSource>();
        if (audioSource == null)
            audioSource = gameObject.AddComponent<AudioSource>();

        audioSource.playOnAwake = false;
        audioSource.spatialBlend = 0f;
        audioSource.volume = sfxVolume;

        menuBgmSource = gameObject.AddComponent<AudioSource>();
        menuBgmSource.playOnAwake = false;
        menuBgmSource.spatialBlend = 0f;
        menuBgmSource.loop = true;
        menuBgmSource.volume = bgmVolume * (bgmEnabled ? 0.40f : 0f);
        menuBgmSource.mute = !bgmEnabled;

        AudioClip lobbyClip = LoadPackAudio("Bgm_Lobby_Marimba", "Assets/FREE CASUAL MUSIC PACK/OTHERS/Marimba jazz.wav");
        if (lobbyClip != null)
        {
            menuBgmSource.clip = lobbyClip;
            menuBgmSource.Play();
        }

        gameBgmSource = gameObject.AddComponent<AudioSource>();
        gameBgmSource.playOnAwake = false;
        gameBgmSource.spatialBlend = 0f;
        gameBgmSource.loop = true;
        gameBgmSource.volume = bgmVolume * (bgmEnabled ? 0.38f : 0f);
        gameBgmSource.mute = !bgmEnabled;

        if (customMoveClip == null)
            customMoveClip = LoadPackAudio("Sfx_Pop", "Assets/FREE CASUAL MUSIC PACK/BONUS 2 - SFX/POP 1.wav");

        if (customUiClip == null)
            customUiClip = LoadPackAudio("Sfx_Pop", "Assets/FREE CASUAL MUSIC PACK/BONUS 2 - SFX/POP 1.wav");

        if (customWinClip == null)
            customWinClip = LoadPackAudio("Sfx_Achievement", "Assets/GridlockCity/Resources/Audio/Sfx_Achievement.wav");

        if (customStarChimeClip == null)
            customStarChimeClip = LoadPackAudio("Sfx_StarCollect", "Assets/GridlockCity/Resources/Audio/Sfx_StarCollect.wav");

        if (fireworksClip == null)
            fireworksClip = LoadPackAudio("Sfx_Fireworks", "Assets/FREE CASUAL MUSIC PACK/BONUS 2 - SFX/FIREWORKS 3.wav");

        if (customBumpClip == null)
            customBumpClip = LoadPackAudio("Sfx_WallBump", "Assets/GridlockCity/Resources/Audio/Sfx_WallBump.wav");

        if (customBlockedClip == null)
            customBlockedClip = LoadPackAudio("Sfx_BlockedStuck", "Assets/GridlockCity/Resources/Audio/Sfx_BlockedStuck.wav");

        voiceSource = gameObject.AddComponent<AudioSource>();
        voiceSource.playOnAwake = false;
        voiceSource.spatialBlend = 0f;
        voiceSource.volume = sfxVolume * 0.95f;
    }

    private AudioClip LoadPackAudio(string resourcesName, string assetPathFallback)
    {
        AudioClip clip = Resources.Load<AudioClip>("Audio/" + resourcesName);
        if (clip != null) return clip;

#if UNITY_EDITOR
        clip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(assetPathFallback);
        if (clip != null) return clip;
#endif
        return null;
    }

    private AudioClip GetBiomeBgm(int biomeIndex)
    {
        switch (biomeIndex)
        {
            case 0: return LoadPackAudio("Bgm_Biome0_Spring", "Assets/FREE CASUAL MUSIC PACK/CASUAL THEME 3/CASUAL THEME 3 - LOOP (1).wav");
            case 1: return LoadPackAudio("Bgm_Biome1_Desert", "Assets/FREE CASUAL MUSIC PACK/OTHERS/Casual suspense.wav");
            case 2: return LoadPackAudio("Bgm_Biome2_Autumn", "Assets/FREE CASUAL MUSIC PACK/CASUAL THEME 2/CASUAL THEME 2 - LOOP 1.wav");
            case 3: return LoadPackAudio("Bgm_Biome3_Winter", "Assets/FREE CASUAL MUSIC PACK/CASUAL THEME 4/Casual theme loop 3.wav");
            case 4: return LoadPackAudio("Bgm_Biome4_Pine", "Assets/FREE CASUAL MUSIC PACK/CASUAL THEME 3/CASUAL THEME 3 - LOOP (3).wav");
            case 5: return LoadPackAudio("Bgm_Biome5_Canyon", "Assets/FREE CASUAL MUSIC PACK/RUNNING WILD/RUNNING WILD - LOOP 4.wav");
            case 6: return LoadPackAudio("Bgm_Biome6_Bayou", "Assets/FREE CASUAL MUSIC PACK/CASUAL THEME 2/CASUAL THEME 2 - LOOP 2.wav");
            case 7: return LoadPackAudio("Bgm_Biome7_Coral", "Assets/FREE CASUAL MUSIC PACK/BONUS 1 - EXTRA FULL TRACK/TROPICAL GAME.wav");
            case 8: return LoadPackAudio("Bgm_Biome8_Volcano", "Assets/FREE CASUAL MUSIC PACK/CASUAL THEME 3/CASUAL THEME 3 - LOOP (4).wav");
            default: return LoadPackAudio("Bgm_Lobby_Marimba", "Assets/FREE CASUAL MUSIC PACK/OTHERS/Marimba jazz.wav");
        }
    }

    private IEnumerator FadeOutAudioSource(AudioSource source, float duration)
    {
        if (source == null || !source.isPlaying)
            yield break;

        float targetVol = bgmVolume * 0.38f;
        float startVol = source.volume;
        float elapsed = 0f;

        while (elapsed < duration)
        {
            if (source == null)
                yield break;
            elapsed += Time.unscaledDeltaTime;
            source.volume = Mathf.Lerp(startVol, 0f, elapsed / duration);
            yield return null;
        }

        if (source != null)
        {
            source.Stop();
            source.volume = targetVol;
        }
    }

    private IEnumerator FadeInAudioSource(AudioSource source, float targetVol, float duration)
    {
        if (source == null)
            yield break;

        source.volume = 0f;
        if (!source.isPlaying)
            source.Play();

        float elapsed = 0f;
        while (elapsed < duration)
        {
            if (source == null)
                yield break;
            elapsed += Time.unscaledDeltaTime;
            source.volume = Mathf.Lerp(0f, targetVol, elapsed / duration);
            yield return null;
        }

        if (source != null)
            source.volume = targetVol;
    }

    private void SyncBgmState()
    {
        if (screenMode == ScreenMode.Won)
        {
            // Level Cleared: Keep gameplay BGM quiet so the achievement sound and win screen stay peaceful
            return;
        }

        bool inMenu = (screenMode == ScreenMode.MainMenu || screenMode == ScreenMode.LevelSelect || screenMode == ScreenMode.Garage || screenMode == ScreenMode.DatasetMissing);

        if (inMenu)
        {
            if (gameBgmSource != null && gameBgmSource.isPlaying)
            {
                gameBgmSource.Stop();
                lastPlayingBiome = -1;
            }

            if (menuBgmSource != null && bgmEnabled)
            {
                menuBgmSource.volume = bgmVolume * 0.40f;
                if (!menuBgmSource.isPlaying)
                {
                    menuBgmSource.UnPause();
                    if (!menuBgmSource.isPlaying)
                        menuBgmSource.Play();
                }
            }
        }
        else
        {
            // Gameplay: Pause menu music so it resumes exactly from current position later
            if (menuBgmSource != null && menuBgmSource.isPlaying)
            {
                menuBgmSource.Pause();
            }

            if (gameBgmSource != null && bgmEnabled)
            {
                int biome = ((currentLevel - 1) / 20) % 9;
                float targetVol = bgmVolume * 0.38f;
                if (biome != lastPlayingBiome || !gameBgmSource.isPlaying)
                {
                    lastPlayingBiome = biome;
                    AudioClip biomeClip = GetBiomeBgm(biome);
                    if (biomeClip != null && gameBgmSource.clip != biomeClip)
                    {
                        gameBgmSource.clip = biomeClip;
                        gameBgmSource.loop = true;
                        StartCoroutine(FadeInAudioSource(gameBgmSource, targetVol, 0.6f));
                    }
                    else if (!gameBgmSource.isPlaying && gameBgmSource.clip != null)
                    {
                        StartCoroutine(FadeInAudioSource(gameBgmSource, targetVol, 0.6f));
                    }
                }
            }
        }
    }

    private void PlayAnnouncerVoice(string clipName)
    {
        if (!sfxEnabled || voiceSource == null) return;
        AudioClip clip = LoadAnnouncerClip(clipName);
        if (clip != null)
        {
            voiceSource.Stop();
            voiceSource.PlayOneShot(clip, sfxVolume * 0.95f);
        }
    }

    private AudioClip LoadAnnouncerClip(string clipName)
    {
        string clean = clipName.EndsWith(".wav") ? clipName.Substring(0, clipName.Length - 4) : clipName;
        AudioClip clip;
        if (announcerClipCache.TryGetValue(clean, out clip))
            return clip;

        // 1. Try Resources first (works in build & editor)
        clip = Resources.Load<AudioClip>("Announcer/" + clean);
        if (clip != null)
        {
            announcerClipCache[clean] = clip;
            return clip;
        }

#if UNITY_EDITOR
        // 2. Direct AssetDatabase path fallback
        string path = "Assets/Casual Game Announcer/Normal/" + clean + ".wav";
        clip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        if (clip != null)
        {
            announcerClipCache[clean] = clip;
            return clip;
        }
#endif
        return null;
    }

    private void PlayBumpSFX()
    {
        if (sfxEnabled && audioSource != null && customBumpClip != null)
        {
            audioSource.pitch = UnityEngine.Random.Range(0.92f, 1.04f);
            audioSource.PlayOneShot(customBumpClip, sfxVolume * 0.95f);
        }
    }

    private void PlayBlockedSFX()
    {
        if (sfxEnabled && audioSource != null && customBlockedClip != null)
        {
            audioSource.pitch = UnityEngine.Random.Range(0.96f, 1.04f);
            audioSource.PlayOneShot(customBlockedClip, sfxVolume * 0.90f);
        }
    }

    private void PlayGateOpenSFX()
    {
        if (sfxEnabled && audioSource != null && customGateOpenClip != null)
        {
            audioSource.PlayOneShot(customGateOpenClip, sfxVolume * 0.9f);
        }
    }

    private void PlayStarChimeSFX(int starIndex)
    {
        if (sfxEnabled && audioSource != null && customStarChimeClip != null)
        {
            audioSource.pitch = 1.0f + starIndex * 0.20f;
            audioSource.PlayOneShot(customStarChimeClip, sfxVolume * 0.85f);
        }
    }

    private void SetupSkins()
    {
        heroSkins.Clear();
        heroSkins.Add(new HeroSkinDefinition
        {
            id = "classic_red",
            name = "Crimson Speedster",
            requiredStars = 0,
            primaryColor = new Color(0.96f, 0.08f, 0.08f),
            accentColor = new Color(0.96f, 0.96f, 0.98f),
            emissiveColor = Color.black,
            emissiveIntensity = 0f,
            hasStripes = true,
            hasTaxiSign = false,
            hasPoliceBeacon = false,
            description = "The classic race-tuned roadster with twin white racing stripes."
        });
        heroSkins.Add(new HeroSkinDefinition
        {
            id = "cyber_neon",
            name = "Cyber Runner 2099",
            requiredStars = 300,
            primaryColor = new Color(0.05f, 0.85f, 0.95f),
            accentColor = new Color(0.98f, 0.10f, 0.70f),
            emissiveColor = new Color(0.05f, 0.90f, 1.0f),
            emissiveIntensity = 2.5f,
            hasStripes = false,
            hasTaxiSign = false,
            hasPoliceBeacon = false,
            description = "Synthwave roadster with luminous neon cyan chassis underglow."
        });
        heroSkins.Add(new HeroSkinDefinition
        {
            id = "city_taxi",
            name = "Metro Cab Co.",
            requiredStars = 750,
            primaryColor = new Color(1.0f, 0.80f, 0.05f),
            accentColor = new Color(0.12f, 0.12f, 0.14f),
            emissiveColor = new Color(1.0f, 0.90f, 0.20f),
            emissiveIntensity = 1.0f,
            hasStripes = false,
            hasTaxiSign = true,
            hasPoliceBeacon = false,
            description = "Iconic checkerboard yellow cab with roof taxi sign."
        });
        heroSkins.Add(new HeroSkinDefinition
        {
            id = "stealth_black",
            name = "Midnight Spectre",
            requiredStars = 1200,
            primaryColor = new Color(0.08f, 0.08f, 0.10f),
            accentColor = new Color(0.95f, 0.75f, 0.18f),
            emissiveColor = Color.black,
            emissiveIntensity = 0f,
            hasStripes = false,
            hasTaxiSign = false,
            hasPoliceBeacon = false,
            description = "Matte obsidian stealth finish with forged gold alloy wheels."
        });
        heroSkins.Add(new HeroSkinDefinition
        {
            id = "turbo_flame",
            name = "Purple Hot Rod",
            requiredStars = 1800,
            primaryColor = new Color(0.48f, 0.08f, 0.75f),
            accentColor = new Color(1.0f, 0.50f, 0.05f),
            emissiveColor = new Color(0.65f, 0.15f, 1.0f),
            emissiveIntensity = 1.2f,
            hasStripes = true,
            hasTaxiSign = false,
            hasPoliceBeacon = false,
            description = "Deep candy violet with molten flame accent graphics."
        });
        heroSkins.Add(new HeroSkinDefinition
        {
            id = "police_cruiser",
            name = "Highway Interceptor",
            requiredStars = 3000,
            primaryColor = new Color(0.12f, 0.14f, 0.18f),
            accentColor = new Color(0.96f, 0.96f, 0.98f),
            emissiveColor = new Color(0.10f, 0.40f, 1.0f),
            emissiveIntensity = 3.0f,
            hasStripes = false,
            hasTaxiSign = false,
            hasPoliceBeacon = true,
            description = "Pursuit unit with active dual-flash red/blue emergency lightbar."
        });

        selectedSkinId = PlayerPrefs.GetString("GridlockCity.HeroSkin", "classic_red");
    }

    private HeroSkinDefinition GetEquippedSkin()
    {
        string id = PlayerPrefs.GetString("GridlockCity.HeroSkin", "classic_red");
        for (int i = 0; i < heroSkins.Count; i++)
        {
            if (heroSkins[i].id == id)
                return heroSkins[i];
        }
        return heroSkins.Count > 0 ? heroSkins[0] : null;
    }

    private void HandleGlobalBackNavigation()
    {
        bool backPressed = false;
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            backPressed = true;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKeyDown(KeyCode.Escape))
            backPressed = true;
#endif

        if (!backPressed)
            return;

        if (isSettingsOpen)
        {
            SaveSettings();
            isSettingsOpen = false;
            PlayUI();
            return;
        }

        if (screenMode == ScreenMode.Garage || screenMode == ScreenMode.LevelSelect)
        {
            SetScreenMode(ScreenMode.MainMenu);
            PlayUI();
            return;
        }

        if (screenMode == ScreenMode.Playing)
        {
            if (isSolutionMode)
            {
                ExitSolutionMode(true);
                PlayUI();
                return;
            }

            screenMode = ScreenMode.MainMenu;
            PlayUI();
            return;
        }
    }

    private Rect GetGameplayViewportPixels()
    {
        Rect safe = Screen.safeArea;
        if (safe.width < 1f || safe.height < 1f)
            safe = new Rect(0f, 0f, Screen.width, Screen.height);

        if (!useCanvasUI)
            return safe;

        bool landscape = Screen.width > Screen.height;
        // GridlockCanvasUI uses a 1080-wide portrait reference and a
        // 1080-high landscape reference. Match the same dimension here so
        // camera framing follows the actual HUD footprint.
        float referenceScale = landscape ? safe.height / 1080f : safe.width / 1080f;
        float topHud = 255f * referenceScale; // header + stats chip
        float bottomHud = (landscape ? 175f : 300f) * referenceScale;
        float padding = Mathf.Max(12f, 16f * referenceScale);
        float usableHeight = Mathf.Max(96f, safe.height - topHud - bottomHud - padding * 2f);

        return new Rect(
            safe.x,
            safe.y + bottomHud + padding,
            safe.width,
            usableHeight);
    }

    private void UpdateGameplayViewportAndCameraFit()
    {
        if (gameCamera == null)
            return;

        if (garagePreviewActive)
        {
            gameCamera.rect = new Rect(0f, 0f, 1f, 1f);
            return;
        }

        bool boardScreen = screenMode == ScreenMode.Playing || screenMode == ScreenMode.Won;
        if (!boardScreen)
        {
            gameCamera.rect = new Rect(0f, 0f, 1f, 1f);
            lastCameraLayoutMode = screenMode;
            return;
        }

        Rect viewport = GetGameplayViewportPixels();
        bool changed = lastCameraLayoutMode != screenMode ||
            lastViewportWidth != Screen.width || lastViewportHeight != Screen.height ||
            gameplayViewportPixels != viewport;

        gameplayViewportPixels = viewport;
        gameCamera.rect = new Rect(
            viewport.x / Mathf.Max(1f, Screen.width),
            viewport.y / Mathf.Max(1f, Screen.height),
            viewport.width / Mathf.Max(1f, Screen.width),
            viewport.height / Mathf.Max(1f, Screen.height));

        if (changed && puzzle != null)
        {
            boardFitDistance = CalculateBoardFitDistance();
            targetDistance = Mathf.Max(targetDistance, boardFitDistance);
            cameraDistance = Mathf.Max(cameraDistance, boardFitDistance);
        }

        lastViewportWidth = Screen.width;
        lastViewportHeight = Screen.height;
        lastCameraLayoutMode = screenMode;
    }

    private float CalculateBoardFitDistance()
    {
        if (gameCamera == null)
            return defaultDistance;

        float half = BoardSize * CellSize * 0.5f + 0.55f;
        Vector3[] corners = new Vector3[8];
        int index = 0;
        for (int y = 0; y < 2; y++)
        {
            float worldY = y == 0 ? -0.45f : 1.25f;
            for (int z = 0; z < 2; z++)
            {
                for (int x = 0; x < 2; x++)
                    corners[index++] = new Vector3(x == 0 ? -half : half, worldY, z == 0 ? -half : half);
            }
        }

        float low = 8f;
        float high = 40f;
        for (int i = 0; i < 16; i++)
        {
            float candidate = (low + high) * 0.5f;
            SetCameraPoseForDistance(candidate);

            bool fits = true;
            for (int c = 0; c < corners.Length; c++)
            {
                Vector3 projected = gameCamera.WorldToViewportPoint(corners[c]);
                if (projected.z <= 0f || projected.x < 0.055f || projected.x > 0.945f ||
                    projected.y < 0.055f || projected.y > 0.945f)
                {
                    fits = false;
                    break;
                }
            }

            if (fits)
                high = candidate;
            else
                low = candidate;
        }

        return high + 0.25f;
    }

    private void SetCameraPoseForDistance(float distance)
    {
        Vector3 position = cameraPivot + Quaternion.Euler(cameraPitch, cameraYaw, 0f) * (Vector3.back * distance);
        gameCamera.transform.position = position;
        gameCamera.transform.LookAt(cameraPivot);
    }

    private void HandleCameraControls()
    {
        if (gameCamera == null || isSettingsOpen || screenMode == ScreenMode.Garage) return;

        // Mobile touch gestures: 2-finger pinch-to-zoom & two-finger orbit
        bool touchGesturesActive = false;

#if ENABLE_INPUT_SYSTEM
        if (Touchscreen.current != null && Touchscreen.current.touches.Count >= 2)
        {
            var t0 = Touchscreen.current.touches[0];
            var t1 = Touchscreen.current.touches[1];
            if (t0.isInProgress && t1.isInProgress)
            {
                Vector2 p0 = t0.position.ReadValue();
                Vector2 p1 = t1.position.ReadValue();
                Vector2 delta0 = t0.delta.ReadValue();
                Vector2 delta1 = t1.delta.ReadValue();

                Vector2 prev0 = p0 - delta0;
                Vector2 prev1 = p1 - delta1;

                float curDist = Vector2.Distance(p0, p1);
                float prevDist = Vector2.Distance(prev0, prev1);
                float pinchDelta = curDist - prevDist;

                targetDistance = Mathf.Clamp(targetDistance - pinchDelta * 0.022f, 9.5f, 26f);

                Vector2 curMid = (p0 + p1) * 0.5f;
                Vector2 prevMid = (prev0 + prev1) * 0.5f;
                Vector2 panDelta = curMid - prevMid;

                targetYaw += panDelta.x * 0.24f;
                targetPitch = Mathf.Clamp(targetPitch - panDelta.y * 0.18f, 18f, 75f);
                touchGesturesActive = true;
            }
        }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if (!touchGesturesActive && Input.touchCount >= 2)
        {
            Touch t0 = Input.GetTouch(0);
            Touch t1 = Input.GetTouch(1);

            Vector2 prev0 = t0.position - t0.deltaPosition;
            Vector2 prev1 = t1.position - t1.deltaPosition;

            float curDist = Vector2.Distance(t0.position, t1.position);
            float prevDist = Vector2.Distance(prev0, prev1);
            float pinchDelta = curDist - prevDist;

            targetDistance = Mathf.Clamp(targetDistance - pinchDelta * 0.022f, 9.5f, 26f);

            Vector2 curMid = (t0.position + t1.position) * 0.5f;
            Vector2 prevMid = (prev0 + prev1) * 0.5f;
            Vector2 panDelta = curMid - prevMid;

            targetYaw += panDelta.x * 0.24f;
            targetPitch = Mathf.Clamp(targetPitch - panDelta.y * 0.18f, 18f, 75f);
            touchGesturesActive = true;
        }
#endif

#if ENABLE_INPUT_SYSTEM
        if (Mouse.current != null)
        {
            if (Mouse.current.rightButton.wasPressedThisFrame || Mouse.current.middleButton.wasPressedThisFrame)
            {
                isOrbitingCamera = true;
                lastMousePos = Mouse.current.position.ReadValue();
            }
            else if (Mouse.current.rightButton.wasReleasedThisFrame || Mouse.current.middleButton.wasReleasedThisFrame)
            {
                isOrbitingCamera = false;
            }

            if (isOrbitingCamera)
            {
                Vector2 currentMouse = Mouse.current.position.ReadValue();
                Vector2 delta = currentMouse - lastMousePos;
                lastMousePos = currentMouse;

                targetYaw += delta.x * 0.28f;
                targetPitch = Mathf.Clamp(targetPitch - delta.y * 0.22f, 18f, 75f);
            }

            float scrollY = Mouse.current.scroll.ReadValue().y;
            if (Mathf.Abs(scrollY) > 0.01f)
            {
                targetDistance = Mathf.Clamp(targetDistance - Mathf.Sign(scrollY) * 1.35f, 9.5f, 26f);
            }
        }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2))
        {
            isOrbitingCamera = true;
            lastMousePos = Input.mousePosition;
        }
        else if (Input.GetMouseButtonUp(1) || Input.GetMouseButtonUp(2))
        {
            isOrbitingCamera = false;
        }

        if (isOrbitingCamera)
        {
            Vector2 currentMouse = Input.mousePosition;
            Vector2 delta = currentMouse - lastMousePos;
            lastMousePos = currentMouse;

            targetYaw += delta.x * 0.28f;
            targetPitch = Mathf.Clamp(targetPitch - delta.y * 0.22f, 18f, 75f);
        }

        float scroll = Input.mouseScrollDelta.y;
        if (Mathf.Abs(scroll) > 0.01f)
        {
            targetDistance = Mathf.Clamp(targetDistance - scroll * 1.35f, 9.5f, 26f);
        }
#endif

        // Smooth camera damping
        cameraYaw = Mathf.Lerp(cameraYaw, targetYaw, Time.deltaTime * 10f);
        cameraPitch = Mathf.Lerp(cameraPitch, targetPitch, Time.deltaTime * 10f);
        cameraDistance = Mathf.Lerp(cameraDistance, targetDistance, Time.deltaTime * 10f);

        Vector3 camPos = cameraPivot + Quaternion.Euler(cameraPitch, cameraYaw, 0f) * (Vector3.back * cameraDistance);

        if (cameraShakeAmount > 0.001f)
        {
            camPos += UnityEngine.Random.insideUnitSphere * cameraShakeAmount;
            cameraShakeAmount = Mathf.MoveTowards(cameraShakeAmount, 0f, Time.deltaTime * 0.45f);
        }

        gameCamera.transform.position = camPos;
        gameCamera.transform.LookAt(cameraPivot);
    }

    public void ResetCameraView()
    {
        targetYaw = defaultYaw;
        targetPitch = defaultPitch;
        targetDistance = defaultDistance;
    }

    private void SpawnCelebrationConfetti()
    {
        for (int i = 0; i < activeConfetti.Count; i++)
        {
            if (activeConfetti[i].go != null)
                Destroy(activeConfetti[i].go);
        }
        activeConfetti.Clear();

        Color[] confettiColors = new[]
        {
            new Color(1f, 0.2f, 0.3f),
            new Color(0.2f, 0.8f, 1f),
            new Color(1f, 0.85f, 0.1f),
            new Color(0.3f, 1f, 0.4f),
            new Color(0.85f, 0.3f, 1f),
            new Color(1f, 0.55f, 0.1f)
        };

        float exitZ = puzzle != null ? GridCellWorld(0, puzzle.targetRow).z : 0f;
        float half = (BoardSize * CellSize) * 0.5f;
        float originX = half + 0.35f;

        for (int i = 0; i < 45; i++)
        {
            float side = (i % 2 == 0) ? 0.70f : -0.70f;
            Vector3 origin = new Vector3(originX, 0.55f, exitZ + side);

            GameObject quad = CreatePrimitive(PrimitiveType.Quad, "Confetti", generatedRoot,
                origin, new Vector3(0.12f, 0.08f, 0.12f),
                MakeMaterial(confettiColors[i % confettiColors.Length], 0.1f, 0.8f), false);

            ConfettiParticle p = new ConfettiParticle
            {
                go = quad,
                velocity = new Vector3(
                    UnityEngine.Random.Range(-1.8f, 3.8f),
                    UnityEngine.Random.Range(3.8f, 7.5f),
                    UnityEngine.Random.Range(-3.0f, 3.0f)),
                angularVelocity = new Vector3(
                    UnityEngine.Random.Range(120f, 400f),
                    UnityEngine.Random.Range(120f, 400f),
                    UnityEngine.Random.Range(120f, 400f)),
                lifetime = UnityEngine.Random.Range(2.6f, 4.2f),
                age = 0f
            };
            activeConfetti.Add(p);
        }
    }

    private void UpdateConfetti()
    {
        for (int i = activeConfetti.Count - 1; i >= 0; i--)
        {
            ConfettiParticle p = activeConfetti[i];
            if (p.go == null)
            {
                activeConfetti.RemoveAt(i);
                continue;
            }

            p.age += Time.deltaTime;
            if (p.age >= p.lifetime)
            {
                Destroy(p.go);
                activeConfetti.RemoveAt(i);
                continue;
            }

            p.velocity += Vector3.down * (5.5f * Time.deltaTime);
            p.go.transform.position += p.velocity * Time.deltaTime;
            p.go.transform.Rotate(p.angularVelocity * Time.deltaTime);
        }
    }

    private bool IsNightLevel(int level)
    {
        int stage = ((level - 1) % 20) + 1; // 1 to 20
        int biomeIndex = ((level - 1) / 20) % 9;
        return (stage >= 17) || (biomeIndex == 8) || (biomeIndex == 5) || (biomeIndex == 4);
    }

    private void AttachNightLighting(VehicleRuntime vehicle, float length, float width)
    {
        if (vehicle == null || vehicle.root == null) return;
        if (!IsNightLevel(currentLevel)) return;

        Transform rootTf = vehicle.root.transform;
        float frontX = length * 0.505f;
        float headY = 0.16f;

        // 1. Forward Projected Unity Spotlight Cone
        GameObject spotObj = new GameObject("Night_Headlight_Spot");
        spotObj.transform.SetParent(rootTf, false);
        spotObj.transform.localPosition = new Vector3(frontX, headY, 0f);
        // Vehicle forward is +X, Unity light forward is +Z. Rotate 90 deg around Y to point along +X, with 6 deg downward tilt to hit road.
        spotObj.transform.localRotation = Quaternion.Euler(6f, 90f, 0f);

        Light spot = spotObj.AddComponent<Light>();
        spot.type = LightType.Spot;
        spot.range = 5.8f;
        spot.spotAngle = 52f;
        spot.innerSpotAngle = 26f;
        spot.intensity = 2.6f;
        spot.color = new Color(1.0f, 0.96f, 0.84f);
        spot.shadows = LightShadows.None;

        // 2. Rear Ruby LED Glow Point Light
        GameObject tailGlow = new GameObject("Night_Taillight_Glow");
        tailGlow.transform.SetParent(rootTf, false);
        tailGlow.transform.localPosition = new Vector3(-frontX, headY, 0f);

        Light tailLight = tailGlow.AddComponent<Light>();
        tailLight.type = LightType.Point;
        tailLight.range = 1.4f;
        tailLight.intensity = 1.3f;
        tailLight.color = new Color(1.0f, 0.08f, 0.08f);
        tailLight.shadows = LightShadows.None;
    }

    private void SpawnTireDustPuff(VehicleRuntime vehicle, bool forward)
    {
        if (vehicle == null || vehicle.root == null) return;
        Transform vTf = vehicle.root.transform;
        float halfLen = (vehicle.definition.length * CellSize - 0.16f) * 0.32f;
        float wheelW = (CellSize - 0.24f) * 0.45f;
        float dirSign = forward ? -1f : 1f;
        Vector3 wheelOffsetL = vTf.rotation * new Vector3(halfLen * dirSign, -0.16f, wheelW);
        Vector3 wheelOffsetR = vTf.rotation * new Vector3(halfLen * dirSign, -0.16f, -wheelW);

        Vector3[] emitPoints = new Vector3[] { vTf.position + wheelOffsetL, vTf.position + wheelOffsetR };
        Color dustColor = new Color(0.85f, 0.83f, 0.78f);
        Material dustMat = MakeMaterial(dustColor, 0.1f, 0.6f);

        for (int p = 0; p < emitPoints.Length; p++)
        {
            for (int k = 0; k < 2; k++)
            {
                if (activeDust.Count >= 30)
                {
                    if (activeDust[0].go != null) Destroy(activeDust[0].go);
                    activeDust.RemoveAt(0);
                }

                Vector3 startPos = emitPoints[p] + new Vector3(
                    UnityEngine.Random.Range(-0.04f, 0.04f),
                    UnityEngine.Random.Range(0.01f, 0.04f),
                    UnityEngine.Random.Range(-0.04f, 0.04f));

                float initialSize = UnityEngine.Random.Range(0.06f, 0.11f);
                GameObject puff = CreatePrimitive(PrimitiveType.Sphere, "TireDust", generatedRoot,
                    startPos, Vector3.one * initialSize, dustMat, false);

                Vector3 kickDir = (vTf.rotation * Vector3.right) * (-dirSign * 0.6f) + Vector3.up * UnityEngine.Random.Range(0.2f, 0.5f) + UnityEngine.Random.insideUnitSphere * 0.15f;

                activeDust.Add(new DustParticle
                {
                    go = puff,
                    velocity = kickDir,
                    lifetime = UnityEngine.Random.Range(0.32f, 0.48f),
                    age = 0f,
                    baseScale = Vector3.one * initialSize
                });
            }
        }
    }

    private void SpawnSkidMark(VehicleRuntime vehicle, Vector3 fromPos, Vector3 toPos)
    {
        if (vehicle == null || vehicle.root == null) return;
        Transform vTf = vehicle.root.transform;
        float wheelW = (CellSize - 0.24f) * 0.44f;
        Vector3 latOffset = vTf.rotation * new Vector3(0f, 0f, wheelW);

        Vector3 midPos = (fromPos + toPos) * 0.5f;
        float skidLen = Vector3.Distance(fromPos, toPos);
        if (skidLen < 0.2f) return;

        Color skidColor = new Color(0.12f, 0.12f, 0.14f);
        Material skidMat = MakeMaterial(skidColor, 0.05f, 0.35f);

        Vector3[] tracks = new Vector3[] { midPos + latOffset, midPos - latOffset };

        for (int i = 0; i < tracks.Length; i++)
        {
            if (activeSkids.Count >= 24)
            {
                if (activeSkids[0].go != null) Destroy(activeSkids[0].go);
                activeSkids.RemoveAt(0);
            }

            Vector3 skidPos = new Vector3(tracks[i].x, 0.004f, tracks[i].z);
            Vector3 skidScale = vehicle.definition.axis == Axis.Horizontal
                ? new Vector3(skidLen, 0.002f, 0.065f)
                : new Vector3(0.065f, 0.002f, skidLen);

            GameObject mark = CreatePrimitive(PrimitiveType.Cube, "TireSkid", generatedRoot,
                skidPos, skidScale, skidMat, false);

            activeSkids.Add(new SkidMarkDecal
            {
                go = mark,
                lifetime = 2.4f,
                age = 0f,
                mat = skidMat,
                baseColor = skidColor
            });
        }
    }

    private void UpdateDustAndSkids()
    {
        // Update Tire Dust Particles
        for (int i = activeDust.Count - 1; i >= 0; i--)
        {
            DustParticle p = activeDust[i];
            if (p.go == null)
            {
                activeDust.RemoveAt(i);
                continue;
            }

            p.age += Time.deltaTime;
            if (p.age >= p.lifetime)
            {
                Destroy(p.go);
                activeDust.RemoveAt(i);
                continue;
            }

            p.velocity *= 0.91f;
            p.velocity += Vector3.up * (0.15f * Time.deltaTime);
            p.go.transform.position += p.velocity * Time.deltaTime;

            float progress = p.age / p.lifetime;
            p.go.transform.localScale = p.baseScale * (1f + progress * 1.9f);
        }

        // Update Skid Mark Decals (fade away in second half of lifetime)
        for (int i = activeSkids.Count - 1; i >= 0; i--)
        {
            SkidMarkDecal s = activeSkids[i];
            if (s.go == null)
            {
                activeSkids.RemoveAt(i);
                continue;
            }

            s.age += Time.deltaTime;
            if (s.age >= s.lifetime)
            {
                Destroy(s.go);
                activeSkids.RemoveAt(i);
                continue;
            }

            float fadeStart = s.lifetime * 0.55f;
            if (s.age > fadeStart && s.mat != null)
            {
                float fadeT = (s.age - fadeStart) / (s.lifetime - fadeStart);
                float alpha = Mathf.Lerp(0.35f, 0f, fadeT);
                s.mat.color = new Color(s.baseColor.r, s.baseColor.g, s.baseColor.b, alpha);
            }
        }
    }

    private void StartDailyCommute()
    {
        DateTime today = DateTime.UtcNow;
        dailyDateString = today.ToString("yyyyMMdd");
        int seed = today.Year * 10000 + today.Month * 100 + today.Day;
        System.Random rnd = new System.Random(seed);
        dailyTargetLevel = rnd.Next(1, levels.Count);
        isDailyMode = true;
        LoadLevel(dailyTargetLevel, true);
    }

    private void PlayMove()
    {
        if (sfxEnabled && audioSource != null && customMoveClip != null)
            audioSource.PlayOneShot(customMoveClip, sfxVolume * 0.85f);
    }

    private void PlayUI()
    {
        if (sfxEnabled && audioSource != null && customUiClip != null)
            audioSource.PlayOneShot(customUiClip, sfxVolume * 0.7f);
    }

    // ====================================================================
    // GUI MAIN ENTRY POINT
    // ====================================================================

    private void OnGUI()
    {
        if (useCanvasUI)
            return;

        EnsureGUI();

        switch (screenMode)
        {
            case ScreenMode.DatasetMissing:
                DrawDatasetMissing();
                return;
            case ScreenMode.MainMenu:
                DrawMainMenu();
                if (isSettingsOpen)
                    DrawSettingsModal();
                return;
            case ScreenMode.Garage:
                DrawGarage();
                return;
            case ScreenMode.LevelSelect:
                DrawLevelSelect();
                if (isSettingsOpen)
                    DrawSettingsModal();
                return;
            case ScreenMode.Playing:
                if (isSolutionMode)
                    DrawSolutionModeHUD();
                else
                    DrawHUD();

                if (activeTutorialTip > 0)
                    DrawTutorialOverlay();

                if (isSettingsOpen)
                    DrawSettingsModal();
                return;
            case ScreenMode.Won:
                DrawHUD();
                DrawWin();
                if (isSettingsOpen)
                    DrawSettingsModal();
                return;
        }
    }

    private void DrawModalBackdrop(Rect safe)
    {
        // Overscan the backdrop so it completely covers the screen, including
        // any edge gaps caused by device safe areas or aspect-ratio scaling.
        const float overscan = 64f;
        Color old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.92f);
        GUI.DrawTexture(
            new Rect(-overscan, -overscan, Screen.width + overscan * 2f, Screen.height + overscan * 2f),
            Texture2D.whiteTexture,
            ScaleMode.StretchToFill);
        GUI.color = old;
    }

    private void DrawDatasetMissing()
    {
        Rect safe = SafeRect();
        DrawModalBackdrop(safe);
        float w = Mathf.Min(620f, safe.width - 32f);
        float h = 330f;
        Rect panel = new Rect(
            safe.x + (safe.width - w) * 0.5f,
            safe.y + (safe.height - h) * 0.5f,
            w, h);

        GUI.Box(panel, "", panelStyle);
        GUI.Label(new Rect(panel.x + 24f, panel.y + 30f, panel.width - 48f, 60f),
            "DATASET NOT INSTALLED", titleStyle);

        GUI.Label(new Rect(panel.x + 34f, panel.y + 105f, panel.width - 68f, 120f),
            "In Unity, use:\nTools -> Gridlock City -> Build / Repair 1,000-Level Campaign\n\n" +
            "The Editor builder downloads the full published database and curates 1,000 fixed boards.",
            bodyStyle);

        GUI.Label(new Rect(panel.x + 34f, panel.y + 244f, panel.width - 68f, 48f),
            "Then press Play again.", headingStyle);
    }

    // ====================================================================
    // MAIN MENU (Frosted Glass Aesthetics)
    // ====================================================================

    private void DrawMainMenu()
    {
        Rect safe = SafeRect();
        DrawModalBackdrop(safe);

        float mScale = Mathf.Clamp(Mathf.Min(safe.width, safe.height) / 720f, 0.85f, 1.25f);
        float w = Mathf.Min(460f * mScale, safe.width * 0.78f);
        float h = Mathf.Min(560f * mScale, safe.height * 0.92f);
        Rect panel = new Rect(
            safe.x + (safe.width - w) * 0.5f,
            safe.y + (safe.height - h) * 0.5f,
            w, h);

        GUI.Box(panel, "", panelStyle);

        float curY = panel.y + 20f * mScale;

        // Title Header
        float titleH = 38f * mScale;
        DrawFittedLabel(new Rect(panel.x + 20f, curY, panel.width - 40f, titleH),
            "Stuck Cars! – Traffic Puzzle", titleStyle, Mathf.RoundToInt(30f * mScale), 28);
        curY += titleH + 4f * mScale;

        // Subtitle
        float subH = 22f * mScale;
        DrawFittedLabel(new Rect(panel.x + 20f, curY, panel.width - 40f, subH),
            "1,000 Curated Scientific Traffic Puzzles",
            smallStyle, Mathf.RoundToInt(14f * mScale), 11);
        curY += subH + 14f * mScale;

        // Stars & Campaign Progress Card
        int completed = CountCompleted();
        int stars = CountStars();
        float statsH = 70f * mScale;
        Rect statsRect = new Rect(panel.x + 24f * mScale, curY, panel.width - 48f * mScale, statsH);
        GUI.Box(statsRect, "", chipStyle);

        float starIconSize = Mathf.Clamp(34f * mScale, 26f, 44f);
        if (packStarBig != null)
        {
            GUI.DrawTexture(new Rect(statsRect.x + 14f * mScale, statsRect.y + (statsH - starIconSize) * 0.5f, starIconSize, starIconSize), packStarBig, ScaleMode.ScaleToFit);
        }
        float statTextX = statsRect.x + 14f * mScale + starIconSize + 10f * mScale;
        float statTextW = statsRect.width - (statTextX - statsRect.x) - 14f * mScale;

        string starText = stars + " / 3,000 STARS EARNED";
        DrawFittedLabel(new Rect(statTextX, statsRect.y + 8f * mScale, statTextW, 24f * mScale),
            starText, hudStepStyle, Mathf.RoundToInt(18f * mScale), 13);

        // Progress Bar
        float barW = statTextW;
        float barH = 12f * mScale;
        float barY = statsRect.y + 36f * mScale;
        if (solutionBarBgTexture != null)
            GUI.DrawTexture(new Rect(statTextX, barY, barW, barH), solutionBarBgTexture, ScaleMode.StretchToFill);

        float fillRatio = Mathf.Clamp01(completed / (float)levels.Count);
        if (accentButtonTexture != null && fillRatio > 0f)
            GUI.DrawTexture(new Rect(statTextX, barY, barW * fillRatio, barH), accentButtonTexture, ScaleMode.StretchToFill);

        string progressLabel = completed + " / " + levels.Count + " PUZZLES SOLVED (" + Mathf.RoundToInt(fillRatio * 100f) + "%)";
        DrawFittedLabel(new Rect(statTextX, barY + barH + 2f, barW, 16f * mScale),
            progressLabel, smallStyle, Mathf.RoundToInt(12f * mScale), 9);

        curY += statsH + 16f * mScale;

        // Action Buttons
        float btnW = Mathf.Min(340f * mScale, panel.width - 50f * mScale);
        float btnH = Mathf.Clamp(46f * mScale, 38f, 58f);
        float btnStartX = panel.x + (panel.width - btnW) * 0.5f;
        float btnGap = 8f * mScale;
        int mBtnFont = Mathf.RoundToInt(18f * mScale);

        // Play Button (Vibrant Emerald)
        if (DrawFittedButton(new Rect(btnStartX, curY, btnW, btnH),
            "▶  PLAY  •  LEVEL " + currentLevel, accentButtonStyle, mBtnFont, 13))
        {
            PlayUI();
            isDailyMode = false;
            PlayAnnouncerVoice("vo_commence_Let's_Go_01");
            LoadLevel(currentLevel, true);
        }
        curY += btnH + btnGap;

        // Daily Commute Challenge
        DateTime today = DateTime.UtcNow;
        string todayKey = today.ToString("yyyyMMdd");
        bool dailyDone = PlayerPrefs.GetInt("GridlockCity.DailyCompleted." + todayKey, 0) == 1;
        string dailyText = dailyDone ? "★  DAILY COMMUTE (" + today.ToString("MMM d") + ") • SOLVED" : "★  DAILY COMMUTE (" + today.ToString("MMM d") + ")";
        if (DrawFittedButton(new Rect(btnStartX, curY, btnW, btnH * 0.90f), dailyText, dailyDone ? buttonStyle : accentButtonStyle, Mathf.RoundToInt(mBtnFont * 0.88f), 11))
        {
            PlayUI();
            StartDailyCommute();
        }
        curY += (btnH * 0.90f) + btnGap;

        // The Garage & Skins Button
        if (DrawFittedButton(new Rect(btnStartX, curY, btnW, btnH * 0.90f),
            "★  THE GARAGE (" + CountStars() + " ★)", buttonStyle, Mathf.RoundToInt(mBtnFont * 0.88f), 11))
        {
            PlayUI();
            SetScreenMode(ScreenMode.Garage);
        }
        curY += (btnH * 0.90f) + btnGap;

        // Level Select Button (Slate Navy)
        if (DrawFittedButton(new Rect(btnStartX, curY, btnW, btnH),
            "☰  LEVEL SELECT", buttonStyle, mBtnFont, 13))
        {
            PlayUI();
            levelSelectPage = (currentLevel - 1) / 20;
            screenMode = ScreenMode.LevelSelect;
        }
        curY += btnH + btnGap;

        // Settings Button (Slate Navy)
        if (DrawFittedButton(new Rect(btnStartX, curY, btnW, btnH),
            "⚙  SETTINGS", buttonStyle, mBtnFont, 13))
        {
            PlayUI();
            isSettingsOpen = true;
        }
        curY += btnH + btnGap;

        // Reset Save Button (Muted Crimson)
        if (DrawFittedButton(new Rect(btnStartX, curY, btnW, btnH * 0.84f),
            "↺  RESET SAVE", dangerButtonStyle, Mathf.RoundToInt(mBtnFont * 0.88f), 11))
        {
            PlayUI();
            ResetSave();
        }

        float footerY = panel.y + panel.height - 22f * mScale;
        DrawFittedLabel(new Rect(panel.x + 20f, footerY, panel.width - 40f, 18f * mScale),
            "9 Earth Biomes  •  Difficulty: " + levels[0].optimalMoves + "-" + levels[levels.Count - 1].optimalMoves + " Moves",
            smallStyle, Mathf.RoundToInt(12f * mScale), 9);
    }

    // ====================================================================
    // LEVEL SELECT (Pagination, Biome Theming, Graphic Stars)
    // ====================================================================

    private void DrawLevelSelect()
    {
        Rect safe = SafeRect();
        DrawModalBackdrop(safe);

        float mScale = Mathf.Clamp(Mathf.Min(safe.width, safe.height) / 720f, 0.85f, 1.25f);
        float w = Mathf.Min(650f * mScale, safe.width * 0.84f);
        float h = Mathf.Min(550f * mScale, safe.height * 0.85f);
        Rect panel = new Rect(
            safe.x + (safe.width - w) * 0.5f,
            safe.y + (safe.height - h) * 0.5f,
            w, h);

        GUI.Box(panel, "", panelStyle);

        int first = levelSelectPage * 20 + 1;
        int worldNumber = levelSelectPage + 1;
        string worldBiome = BiomeName(first);
        string headerTitle = "WORLD " + worldNumber + "  •  " + worldBiome;

        // Header Ribbon
        float headW = Mathf.Min(420f * mScale, panel.width - 40f);
        float headH = 38f * mScale;
        if (packTitleBg != null)
        {
            GUI.DrawTexture(new Rect(panel.x + (panel.width - headW) * 0.5f, panel.y + 10f * mScale, headW, headH), packTitleBg, ScaleMode.StretchToFill);
        }
        DrawFittedLabel(new Rect(panel.x + 20f, panel.y + 10f * mScale, panel.width - 40f, headH),
            headerTitle, titleStyle, Mathf.RoundToInt(26f * mScale), 16);

        int columns = 5;
        int rows = 4;
        float gap = Mathf.Clamp(7f * mScale, 5f, 10f);
        float startX = panel.x + 16f;
        float startY = panel.y + 54f * mScale;
        float navH = Mathf.Clamp(44f * mScale, 36f, 54f);
        float backH = Mathf.Clamp(42f * mScale, 34f, 52f);
        float gridAvailH = panel.height - 56f * mScale - navH - backH - 20f * mScale;
        float cellW = (panel.width - 32f - gap * (columns - 1)) / columns;
        float cellH = Mathf.Clamp(gridAvailH / rows - gap, 48f, 82f * mScale);

        int lvlFont = Mathf.Clamp(Mathf.RoundToInt(cellH * 0.32f), 15, 24);
        int subFont = Mathf.Clamp(Mathf.RoundToInt(cellH * 0.18f), 10, 14);

        for (int i = 0; i < 20; i++)
        {
            int levelNumber = first + i;
            if (levelNumber > levels.Count)
                break;

            int col = i % columns;
            int row = i / columns;

            Rect r = new Rect(
                startX + col * (cellW + gap),
                startY + row * (cellH + gap),
                cellW, cellH);

            bool unlocked = levelNumber <= unlockedLevel;
            int stars = PlayerPrefs.GetInt(SaveStarsPrefix + levelNumber, 0);

            if (!unlocked)
            {
                GUI.Box(r, "", levelLockedStyle);
                DrawFittedLabel(new Rect(r.x + 2f, r.y + r.height * 0.16f, r.width - 4f, r.height * 0.36f),
                    "🔒", headingStyle, lvlFont, 12);
                DrawFittedLabel(new Rect(r.x + 2f, r.y + r.height * 0.55f, r.width - 4f, r.height * 0.30f),
                    "LVL " + levelNumber, smallStyle, subFont, 9);
            }
            else
            {
                bool isNextToPlay = (levelNumber == unlockedLevel && stars == 0);
                bool isCurrent = (levelNumber == currentLevel);
                GUIStyle cardStyle = isNextToPlay ? accentButtonStyle : (isCurrent ? accentButtonStyle : levelButtonStyle);

                if (GUI.Button(r, "", cardStyle))
                {
                    PlayUI();
                    LoadLevel(levelNumber, true);
                    return;
                }

                // Level Number
                DrawFittedLabel(new Rect(r.x + 2f, r.y + 4f * mScale, r.width - 4f, r.height * 0.36f),
                    levelNumber.ToString(), headingStyle, lvlFont, 12);

                // Move Target Info / Action
                if (isNextToPlay)
                {
                    DrawFittedLabel(new Rect(r.x + 2f, r.y + r.height * 0.36f, r.width - 4f, r.height * 0.24f),
                        "PLAY ▶", hudStepStyle, subFont, 9);
                }
                else
                {
                    int optimal = levels[levelNumber - 1].optimalMoves;
                    DrawFittedLabel(new Rect(r.x + 2f, r.y + r.height * 0.36f, r.width - 4f, r.height * 0.24f),
                        optimal + " MOV", hudInfoStyle, subFont, 9);
                }

                // Real Graphic Stars Row
                float starSize = Mathf.Clamp(cellH * 0.22f, 13f, 20f * mScale);
                float starGap = 2f * mScale;
                float totalStarsW = 3f * starSize + 2f * starGap;
                float starStartX = r.x + (r.width - totalStarsW) * 0.5f;
                float starY = r.y + r.height - starSize - 5f * mScale;

                for (int s = 0; s < 3; s++)
                {
                    Texture2D st = (s < stars && packStarFilled != null) ? packStarFilled : packStarUnfill;
                    if (st != null)
                    {
                        GUI.DrawTexture(new Rect(starStartX + s * (starSize + starGap), starY, starSize, starSize), st, ScaleMode.ScaleToFit);
                    }
                }
            }
        }

        int maxPage = (levels.Count - 1) / 20;
        int maxUnlockedPage = (unlockedLevel - 1) / 20;
        int maxAllowedPage = Mathf.Min(maxPage, maxUnlockedPage + 1);

        // Locked World Banner Overlay if viewing a locked world page
        if (levelSelectPage > maxUnlockedPage)
        {
            float lockOverlayW = panel.width - 40f;
            float lockOverlayH = 76f * mScale;
            float lockOverlayY = startY + (rows * (cellH + gap) - lockOverlayH) * 0.5f;
            Rect lockOverlayRect = new Rect(panel.x + 20f, lockOverlayY, lockOverlayW, lockOverlayH);
            GUI.Box(lockOverlayRect, "", chipStyle);
            DrawFittedLabel(new Rect(lockOverlayRect.x + 10f, lockOverlayRect.y + 8f * mScale, lockOverlayRect.width - 20f, 28f * mScale),
                "🔒 WORLD " + worldNumber + " IS LOCKED", headingStyle, Mathf.RoundToInt(20f * mScale), 14);
            DrawFittedLabel(new Rect(lockOverlayRect.x + 10f, lockOverlayRect.y + 38f * mScale, lockOverlayRect.width - 20f, 24f * mScale),
                "Complete World " + (worldNumber - 1) + " (Level " + (levelSelectPage * 20) + ") to unlock this biome!", smallStyle, Mathf.RoundToInt(13f * mScale), 10);
        }

        float navY = startY + rows * (cellH + gap) + 6f;
        float btnW10 = Mathf.Clamp(76f * mScale, 60f, 96f);
        float btnW1 = Mathf.Clamp(74f * mScale, 58f, 92f);
        float btnGap = Mathf.Clamp(5f * mScale, 4f, 8f);
        int pageFont = Mathf.RoundToInt(16f * mScale);
        int jumpFont = Mathf.RoundToInt(15f * mScale);

        // 1. Jump 10 Pages Back
        GUI.enabled = levelSelectPage > 0;
        if (DrawFittedButton(new Rect(panel.x + 16f, navY, btnW10, navH), "◀◀ 10", buttonStyle, jumpFont, 11))
        {
            PlayUI();
            levelSelectPage = Mathf.Max(0, levelSelectPage - 10);
        }

        // 2. Step 1 Page Back
        if (DrawFittedButton(new Rect(panel.x + 16f + btnW10 + btnGap, navY, btnW1, navH), "◀ PREV", buttonStyle, pageFont, 11))
        {
            PlayUI();
            levelSelectPage = Mathf.Max(0, levelSelectPage - 1);
        }
        GUI.enabled = true;

        // 3. Step 1 Page Forward (Only allow previewing up to next locked world, not past it)
        float rightEdge = panel.x + panel.width - 16f;
        GUI.enabled = levelSelectPage < maxAllowedPage;
        if (DrawFittedButton(new Rect(rightEdge - btnW10 - btnGap - btnW1, navY, btnW1, navH), "NEXT ▶", buttonStyle, pageFont, 11))
        {
            PlayUI();
            levelSelectPage = Mathf.Min(maxAllowedPage, levelSelectPage + 1);
        }

        // 4. Jump 10 Pages Forward (Only if within allowed unlocked range)
        GUI.enabled = (levelSelectPage + 10) <= maxAllowedPage;
        if (DrawFittedButton(new Rect(rightEdge - btnW10, navY, btnW10, navH), "10 ▶▶", buttonStyle, jumpFont, 11))
        {
            PlayUI();
            levelSelectPage = Mathf.Min(maxAllowedPage, levelSelectPage + 10);
        }
        GUI.enabled = true;

        // Center Indicator: Current Page & Level Range
        float centerLeft = panel.x + 16f + btnW10 + btnGap + btnW1 + 4f;
        float centerRight = rightEdge - btnW10 - btnGap - btnW1 - 4f;
        float centerW = centerRight - centerLeft;
        int pageFirstLvl = levelSelectPage * 20 + 1;
        int pageLastLvl = Mathf.Min(levels.Count, (levelSelectPage + 1) * 20);

        string pageText = "PAGE " + (levelSelectPage + 1) + " / " + (maxPage + 1) + "\n(LVL " + pageFirstLvl + "-" + pageLastLvl + ")";
        DrawFittedLabel(new Rect(centerLeft, navY - 2f, centerW, navH + 4f),
            pageText, headingStyle, Mathf.RoundToInt(17f * mScale), 12);

        // Back to Menu Button
        if (DrawFittedButton(new Rect(panel.x + 16f, panel.y + panel.height - backH - 10f * mScale,
            panel.width - 32f, backH), "BACK TO MENU", buttonStyle, pageFont, 13))
        {
            PlayUI();
            screenMode = ScreenMode.MainMenu;
        }
    }

    // ====================================================================
    // IN-GAME HUD (Top Floating Bar + Bottom Thumb Zone)
    // ====================================================================

    private void DrawHUD()
    {
        Rect safe = SafeRect();
        bool isPortrait = safe.width < 620f;

        float barH = Mathf.Clamp(54f * uiScale, 46f, 68f);
        Rect top = new Rect(safe.x, safe.y, safe.width, barH);
        GUI.Box(top, "", hudBarStyle);

        float iconBtnSize = Mathf.Clamp(barH - 12f * uiScale, 36f, 52f);
        float iconY = safe.y + (barH - iconBtnSize) * 0.5f;
        float gap = 6f * uiScale;

        int best = PlayerPrefs.GetInt(SaveBestPrefix + currentLevel, 0);
        string bestText = best > 0 ? best.ToString() : "-";

        if (isPortrait)
        {
            // PORTRAIT: Balanced 2-Corner Layout
            Rect menuBtnRect = new Rect(safe.x + 8f * uiScale, iconY, iconBtnSize, iconBtnSize);
            if (DrawIconButton(menuBtnRect, packMenuIcon, squareButtonStyle, 0.62f))
            {
                PlayUI();
                screenMode = ScreenMode.MainMenu;
                inputEnabled = true;
                return;
            }

            Rect settingsBtnRect = new Rect(menuBtnRect.x + iconBtnSize + gap, iconY, iconBtnSize, iconBtnSize);
            if (DrawIconButton(settingsBtnRect, packSettingsIcon, squareButtonStyle, 0.60f))
            {
                PlayUI();
                isSettingsOpen = true;
            }

            Rect resetBtnRect = new Rect(safe.x + safe.width - iconBtnSize - 8f * uiScale, iconY, iconBtnSize, iconBtnSize);
            if (DrawIconButton(resetBtnRect, packRedoIcon, squareButtonStyle, 0.60f))
            {
                ResetCurrentLevel();
            }

            Rect undoBtnRect = new Rect(resetBtnRect.x - iconBtnSize - gap, iconY, iconBtnSize, iconBtnSize);
            GUI.enabled = undoStack.Count > 0 && inputEnabled;
            if (DrawIconButton(undoBtnRect, packBackIcon, squareButtonStyle, 0.60f))
            {
                Undo();
            }
            GUI.enabled = true;

            // Camera reset button when diorama view has shifted
            bool camMoved = Mathf.Abs(cameraYaw - defaultYaw) > 2f || Mathf.Abs(cameraDistance - defaultDistance) > 0.8f;
            if (camMoved)
            {
                Rect camBtn = new Rect(undoBtnRect.x - iconBtnSize - gap, iconY, iconBtnSize, iconBtnSize);
                if (DrawFittedButton(camBtn, "CAM", buttonStyle, Mathf.RoundToInt(11f * uiScale), 8))
                {
                    PlayUI();
                    ResetCameraView();
                }
            }

            float cLeft = settingsBtnRect.x + iconBtnSize + 6f * uiScale;
            float cRight = undoBtnRect.x - 6f * uiScale;
            float cWidth = cRight - cLeft;

            if (cWidth > 80f)
            {
                string line1 = "LVL " + currentLevel + " • " + BiomeName(currentLevel);
                DrawFittedLabel(new Rect(cLeft, safe.y + 4f * uiScale, cWidth, barH * 0.50f),
                    line1, hudStepStyle, Mathf.RoundToInt(17f * uiScale), 12);

                string line2 = "MOVES " + moveCount + " / OPT " + puzzle.dataset.optimalMoves;
                DrawFittedLabel(new Rect(cLeft, safe.y + barH * 0.48f, cWidth, barH * 0.46f),
                    line2, hudInfoStyle, Mathf.RoundToInt(13f * uiScale), 10);
            }

            // Bottom Thumb Zone Action Buttons
            float thumbBtnW = Mathf.Clamp(92f * uiScale, 76f, 118f);
            float thumbBtnH = Mathf.Clamp(40f * uiScale, 34f, 48f);
            float thumbY = safe.y + safe.height - thumbBtnH - 8f * uiScale;
            int thumbFont = Mathf.RoundToInt(15f * uiScale);

            Rect solveRect = new Rect(safe.x + 8f * uiScale, thumbY, thumbBtnW, thumbBtnH);
            if (DrawFittedButton(solveRect, "SOLVE", accentButtonStyle, thumbFont, 11))
            {
                PlayUI();
                EnterSolutionMode(false);
            }

            Rect hintRect = new Rect(safe.x + safe.width - thumbBtnW - 8f * uiScale, thumbY, thumbBtnW, thumbBtnH);
            GUI.enabled = inputEnabled && !IsHintActive;
            if (DrawFittedButton(hintRect, "HINT", buttonStyle, thumbFont, 11))
            {
                OnHintButtonTapped();
            }
            GUI.enabled = true;

            float pillX = solveRect.x + thumbBtnW + 6f * uiScale;
            float pillW = (hintRect.x - 6f * uiScale) - pillX;
            if (pillW > 70f)
            {
                Rect pillRect = new Rect(pillX, thumbY, pillW, thumbBtnH);
                GUI.Box(pillRect, "", chipStyle);
                string message = string.IsNullOrEmpty(transientMessage) ? "Best: " + bestText : transientMessage;
                DrawFittedLabel(new Rect(pillRect.x + 4f, pillRect.y + 2f, pillRect.width - 8f, thumbBtnH - 4f),
                    message, hudInfoStyle, Mathf.RoundToInt(13f * uiScale), 9);
            }
        }
        else
        {
            // LANDSCAPE: Clean 3-Zone Layout
            Rect menuBtnRect = new Rect(safe.x + 10f * uiScale, iconY, iconBtnSize, iconBtnSize);
            if (DrawIconButton(menuBtnRect, packMenuIcon, squareButtonStyle, 0.62f))
            {
                PlayUI();
                screenMode = ScreenMode.MainMenu;
                inputEnabled = true;
                return;
            }

            Rect undoBtnRect = new Rect(menuBtnRect.x + iconBtnSize + gap, iconY, iconBtnSize, iconBtnSize);
            GUI.enabled = undoStack.Count > 0 && inputEnabled;
            if (DrawIconButton(undoBtnRect, packBackIcon, squareButtonStyle, 0.60f))
            {
                Undo();
            }
            GUI.enabled = true;

            Rect resetBtnRect = new Rect(undoBtnRect.x + iconBtnSize + gap, iconY, iconBtnSize, iconBtnSize);
            if (DrawIconButton(resetBtnRect, packRedoIcon, squareButtonStyle, 0.60f))
            {
                ResetCurrentLevel();
            }

            Rect settingsBtnRect = new Rect(resetBtnRect.x + iconBtnSize + gap, iconY, iconBtnSize, iconBtnSize);
            if (DrawIconButton(settingsBtnRect, packSettingsIcon, squareButtonStyle, 0.60f))
            {
                PlayUI();
                isSettingsOpen = true;
            }

            // Action Buttons (Right)
            float actBtnW = Mathf.Clamp(104f * uiScale, 80f, 130f);
            float actBtnH = iconBtnSize;
            int actBtnFont = Mathf.RoundToInt(16f * uiScale);

            Rect solveBtnRect = new Rect(safe.x + safe.width - actBtnW - 10f * uiScale, iconY, actBtnW, actBtnH);
            if (DrawFittedButton(solveBtnRect, "SOLUTION", accentButtonStyle, actBtnFont, 12))
            {
                PlayUI();
                EnterSolutionMode(false);
            }

            Rect hintBtnRect = new Rect(solveBtnRect.x - actBtnW - gap, iconY, actBtnW, actBtnH);
            GUI.enabled = inputEnabled && !IsHintActive;
            if (DrawFittedButton(hintBtnRect, "HINT", buttonStyle, actBtnFont, 12))
            {
                OnHintButtonTapped();
            }
            GUI.enabled = true;

            // Center Badge
            float centerLeft = settingsBtnRect.x + iconBtnSize + 12f * uiScale;
            float centerRight = hintBtnRect.x - 12f * uiScale;
            float centerW = centerRight - centerLeft;

            if (centerW > 120f)
            {
                string line1 = "LVL " + currentLevel + "  •  " + BiomeName(currentLevel);
                DrawFittedLabel(new Rect(centerLeft, safe.y + 4f * uiScale, centerW, barH * 0.50f),
                    line1, hudStepStyle, Mathf.RoundToInt(18f * uiScale), 13);

                string line2 = "MOVES " + moveCount + "   OPT " + puzzle.dataset.optimalMoves + "   BEST " + bestText;
                DrawFittedLabel(new Rect(centerLeft, safe.y + barH * 0.48f, centerW, barH * 0.46f),
                    line2, hudInfoStyle, Mathf.RoundToInt(14f * uiScale), 11);
            }

            // Bottom Floating Status Pill
            float pillW = Mathf.Min(safe.width - 32f, 440f * uiScale);
            float pillH = Mathf.Clamp(32f * uiScale, 26f, 42f);
            float pillY = safe.y + safe.height - pillH - 8f * uiScale;
            float pillX = safe.x + (safe.width - pillW) * 0.5f;

            Rect pillRect = new Rect(pillX, pillY, pillW, pillH);
            GUI.Box(pillRect, "", chipStyle);

            string message = string.IsNullOrEmpty(transientMessage)
                ? "Clear the route to guide the Red Car to the exit!"
                : transientMessage;

            DrawFittedLabel(new Rect(pillRect.x + 10f, pillRect.y + 2f, pillRect.width - 20f, pillH - 4f),
                message, hudInfoStyle, Mathf.RoundToInt(14f * uiScale), 10);
        }

        if (!tutorialDone && currentLevel <= 3 && activeTutorialTip == 0)
        {
            DrawTutorialHUDGuidance(safe);
        }
    }

    // ====================================================================
    // VICTORY MODAL (Graphic Stars & Performance Summary)
    // ====================================================================

    private void DrawWin()
    {
        Rect safe = SafeRect();
        DrawModalBackdrop(safe);

        float mScale = Mathf.Clamp(Mathf.Min(safe.width, safe.height) / 720f, 0.85f, 1.20f);
        float w = Mathf.Min(480f * mScale, safe.width * 0.76f);
        float h = Mathf.Min(440f * mScale, safe.height * 0.82f);

        Rect panel = new Rect(
            safe.x + (safe.width - w) * 0.5f,
            safe.y + (safe.height - h) * 0.5f,
            w, h);

        GUI.Box(panel, "", panelStyle);

        float curY = panel.y + 14f * mScale;
        float winTitleH = 46f * mScale;
        DrawFittedLabel(new Rect(panel.x + 16f, curY, panel.width - 32f, winTitleH),
            "LEVEL COMPLETE!", titleStyle, Mathf.RoundToInt(30f * mScale), 20);
        curY += winTitleH + 8f * mScale;

        winTimer += Time.unscaledDeltaTime;

        // 3 Large Graphic Victory Stars with animated sequence pop
        int stars = StarsFor(moveCount, puzzle.dataset.optimalMoves);
        float starSize = Mathf.Clamp(48f * mScale, 36f, 60f);
        float starGap = 12f * mScale;
        float totalStarsW = 3f * starSize + 2f * starGap;
        float starStartX = panel.x + (panel.width - totalStarsW) * 0.5f;

        for (int s = 0; s < 3; s++)
        {
            float revealTime = 0.20f + s * 0.25f;
            if (winTimer < revealTime)
                continue;

            if (winStarsRevealed < s + 1)
            {
                winStarsRevealed = s + 1;
                if (s < stars)
                {
                    PlayStarChimeSFX(s);
                }
            }

            float starAge = winTimer - revealTime;
            float popProgress = Mathf.Clamp01(starAge / 0.18f);
            float scale = 1f + Mathf.Sin(popProgress * Mathf.PI) * 0.35f;
            float curSize = starSize * scale;
            float curX = starStartX + s * (starSize + starGap) - (curSize - starSize) * 0.5f;
            float curYPos = curY - (curSize - starSize) * 0.5f;

            Texture2D st = (s < stars)
                ? (packStarBig != null ? packStarBig : packStarFilled)
                : packStarUnfill;

            if (st != null)
            {
                GUI.DrawTexture(new Rect(curX, curYPos, curSize, curSize), st, ScaleMode.ScaleToFit);
            }
        }
        curY += starSize + 14f * mScale;

        // Move performance card
        float cardH = 48f * mScale;
        Rect cardRect = new Rect(panel.x + 24f, curY, panel.width - 48f, cardH);
        GUI.Box(cardRect, "", chipStyle);

        string statsMsg = "Your moves: " + moveCount + "   •   Shortest route: " + puzzle.dataset.optimalMoves;
        DrawFittedLabel(new Rect(cardRect.x + 10f, cardRect.y + 4f, cardRect.width - 20f, cardH - 8f),
            statsMsg, bodyStyle, Mathf.RoundToInt(16f * mScale), 12);
        curY += cardH + 12f * mScale;

        // Action Buttons
        float btnW = Mathf.Min(340f * mScale, panel.width - 60f * mScale);
        float btnStartX = panel.x + (panel.width - btnW) * 0.5f;
        float btnH = Mathf.Clamp(50f * mScale, 40f, 64f);
        int wBtnFont = Mathf.RoundToInt(20f * mScale);

        if (currentLevel < levels.Count)
        {
            if (DrawFittedButton(new Rect(btnStartX, curY, btnW, btnH), "NEXT LEVEL ▶", accentButtonStyle, wBtnFont, 14))
            {
                PlayUI();
                LoadLevel(currentLevel + 1, true);
                return;
            }
            curY += btnH + 8f * mScale;
        }
        else
        {
            float finishH = 46f * mScale;
            DrawFittedLabel(new Rect(panel.x + 24f, curY, panel.width - 48f, finishH),
                "All 1,000 Puzzles Cleared! Congratulations!", headingStyle, Mathf.RoundToInt(20f * mScale), 14);
            curY += finishH + 8f * mScale;
        }

        if (DrawFittedButton(new Rect(btnStartX, curY, btnW, btnH * 0.90f), "LEVEL SELECT", buttonStyle, Mathf.RoundToInt(18f * mScale), 13))
        {
            PlayUI();
            levelSelectPage = (currentLevel - 1) / 20;
            screenMode = ScreenMode.LevelSelect;
        }
    }

    // ====================================================================
    // SETTINGS MODAL (SFX Toggle, Volume Slider)
    // ====================================================================

    private void DrawSettingsModal()
    {
        Rect safe = SafeRect();
        DrawModalBackdrop(safe);

        float mScale = Mathf.Clamp(Mathf.Min(safe.width, safe.height) / 720f, 0.80f, 1.15f);
        float w = Mathf.Min(500f * mScale, safe.width * 0.86f);
        float h = Mathf.Min(520f * mScale, safe.height * 0.92f);

        Rect panel = new Rect(
            safe.x + (safe.width - w) * 0.5f,
            safe.y + (safe.height - h) * 0.5f,
            w, h);

        GUI.Box(panel, "", panelStyle);

        // Header Title Ribbon
        float headW = Mathf.Min(280f * mScale, panel.width - 60f);
        float headH = 40f * mScale;
        float curY = panel.y + 12f * mScale;

        if (packTitleBg != null)
        {
            GUI.DrawTexture(new Rect(panel.x + (panel.width - headW) * 0.5f, curY, headW, headH), packTitleBg, ScaleMode.StretchToFill);
        }
        DrawFittedLabel(new Rect(panel.x + 20f, curY + 2f, panel.width - 40f, headH - 4f),
            "SETTINGS", titleStyle, Mathf.RoundToInt(24f * mScale), 16);

        // Close Button in Top-Right
        float closeBtnSize = Mathf.Clamp(34f * mScale, 26f, 42f);
        Rect closeRect = new Rect(panel.x + panel.width - closeBtnSize - 12f * mScale, panel.y + 10f * mScale, closeBtnSize, closeBtnSize);
        if (DrawIconButton(closeRect, packCloseIcon, squareButtonStyle, 0.75f))
        {
            PlayUI();
            SaveSettings();
            isSettingsOpen = false;
            return;
        }

        curY += headH + 12f * mScale;
        float rowH = 44f * mScale;
        float rowGap = 7f * mScale;
        float rowW = panel.width - 40f * mScale;
        float rowX = panel.x + 20f * mScale;

        // 1. MUSIC ON/OFF TOGGLE
        Rect rowMusicToggle = new Rect(rowX, curY, rowW, rowH);
        DrawSettingToggleRow(rowMusicToggle, "MUSIC", ref bgmEnabled, mScale);
        curY += rowH + rowGap;

        // 2. MUSIC VOLUME SLIDER
        Rect rowMusicSlider = new Rect(rowX, curY, rowW, rowH);
        DrawSettingSliderRow(rowMusicSlider, "MUSIC VOL", ref bgmVolume, mScale, bgmEnabled);
        curY += rowH + rowGap;

        // 3. SOUND EFFECTS ON/OFF TOGGLE
        Rect rowSfxToggle = new Rect(rowX, curY, rowW, rowH);
        DrawSettingToggleRow(rowSfxToggle, "SOUND EFFECTS", ref sfxEnabled, mScale);
        curY += rowH + rowGap;

        // 4. SFX VOLUME SLIDER
        Rect rowSfxSlider = new Rect(rowX, curY, rowW, rowH);
        DrawSettingSliderRow(rowSfxSlider, "SFX VOL", ref sfxVolume, mScale, sfxEnabled);
        curY += rowH + rowGap;

        // BUTTONS
        float btnW = Mathf.Min(300f * mScale, panel.width - 50f * mScale);
        float btnH = Mathf.Clamp(40f * mScale, 34f, 48f);
        float btnX = panel.x + (panel.width - btnW) * 0.5f;

        if (DrawFittedButton(new Rect(btnX, curY, btnW, btnH * 0.85f), "↺  REPLAY TUTORIAL", buttonStyle, Mathf.RoundToInt(15f * mScale), 11))
        {
            PlayUI();
            tutorialDone = false;
            activeTutorialTip = 1;
            tutorialShowTime = Time.unscaledTime;
            PlayerPrefs.DeleteKey("GridlockCity.TutorialDone");
            PlayerPrefs.DeleteKey("GridlockCity.TutorialSeen.1");
            PlayerPrefs.DeleteKey("GridlockCity.TutorialSeen.2");
            PlayerPrefs.DeleteKey("GridlockCity.TutorialSeen.3");
            PlayerPrefs.Save();
            isSettingsOpen = false;
            LoadLevel(1, true);
            return;
        }
        curY += (btnH * 0.85f) + 8f * mScale;

        if (DrawFittedButton(new Rect(btnX, curY, btnW, btnH), "APPLY & CLOSE", accentButtonStyle, Mathf.RoundToInt(17f * mScale), 12))
        {
            PlayUI();
            SaveSettings();
            isSettingsOpen = false;
        }
    }

    private void DrawSettingToggleRow(Rect rowRect, string label, ref bool isEnabled, float mScale)
    {
        GUI.Box(rowRect, "", chipStyle);
        DrawFittedLabel(new Rect(rowRect.x + 14f, rowRect.y, rowRect.width - 100f, rowRect.height),
            label, headingStyle, Mathf.RoundToInt(16f * mScale), 12);

        float toggleW = 72f * mScale;
        float toggleH = 32f * mScale;
        Rect toggleRect = new Rect(rowRect.x + rowRect.width - toggleW - 10f * mScale, rowRect.y + (rowRect.height - toggleH) * 0.5f, toggleW, toggleH);
        Texture2D toggleTex = isEnabled ? packToggleOn : packToggleOff;

        if (toggleTex != null)
        {
            if (GUI.Button(toggleRect, toggleTex, GUIStyle.none))
            {
                isEnabled = !isEnabled;
                PlayUI();
                SaveSettings();
            }
        }
        else
        {
            string tText = isEnabled ? "ON" : "OFF";
            GUIStyle tStyle = isEnabled ? accentButtonStyle : buttonStyle;
            if (GUI.Button(toggleRect, tText, tStyle))
            {
                isEnabled = !isEnabled;
                PlayUI();
                SaveSettings();
            }
        }
    }

    private void DrawSettingSliderRow(Rect rowRect, string label, ref float volume, float mScale, bool isRowEnabled)
    {
        GUI.Box(rowRect, "", chipStyle);
        string volLabel = label + "  " + (isRowEnabled ? Mathf.RoundToInt(volume * 100f) + "%" : "MUTED");
        DrawFittedLabel(new Rect(rowRect.x + 14f, rowRect.y, 130f * mScale, rowRect.height),
            volLabel, headingStyle, Mathf.RoundToInt(15f * mScale), 11);

        float sliderW = rowRect.width - 155f * mScale;
        float sliderH = 16f * mScale;
        float sliderX = rowRect.x + 142f * mScale;
        float sliderY = rowRect.y + (rowRect.height - sliderH) * 0.5f;

        // Background
        if (solutionBarBgTexture != null)
        {
            GUI.DrawTexture(new Rect(sliderX, sliderY, sliderW, sliderH), solutionBarBgTexture, ScaleMode.StretchToFill);
        }

        // Fill bar
        Texture2D volFill = packProgressBlue != null ? packProgressBlue : (packProgressGreen != null ? packProgressGreen : solutionBarTexture);
        if (volFill != null && volume > 0f && isRowEnabled)
        {
            GUI.DrawTexture(new Rect(sliderX + 2f, sliderY + 2f, (sliderW - 4f) * volume, sliderH - 4f), volFill, ScaleMode.StretchToFill);
        }

        // Handle interaction if enabled
        if (isRowEnabled)
        {
            Event ev = Event.current;
            Rect hitRect = new Rect(sliderX - 8f, sliderY - 10f, sliderW + 16f, sliderH + 20f);
            if ((ev.type == EventType.MouseDown || ev.type == EventType.MouseDrag) && hitRect.Contains(ev.mousePosition))
            {
                float newVol = Mathf.Clamp01((ev.mousePosition.x - sliderX) / sliderW);
                if (Mathf.Abs(newVol - volume) > 0.01f)
                {
                    volume = newVol;
                    SaveSettings();
                    ev.Use();
                }
            }
        }

        // Thumb handle
        float thumbSize = 20f * mScale;
        float thumbX = sliderX + (sliderW - 4f) * volume - thumbSize * 0.5f;
        float thumbY = sliderY + (sliderH - thumbSize) * 0.5f;
        if (packSliderThumb != null)
        {
            GUI.DrawTexture(new Rect(thumbX, thumbY, thumbSize, thumbSize), packSliderThumb, ScaleMode.ScaleToFit);
        }
    }

    private void SaveSettings()
    {
        PlayerPrefs.SetInt("Settings_SFX", sfxEnabled ? 1 : 0);
        PlayerPrefs.SetFloat("Settings_Volume", sfxVolume);
        PlayerPrefs.SetInt("Settings_BGM_Enabled", bgmEnabled ? 1 : 0);
        PlayerPrefs.SetFloat("Settings_BGM_Volume", bgmVolume);
        PlayerPrefs.Save();

        if (audioSource != null)
            audioSource.volume = sfxVolume;
        if (menuBgmSource != null)
        {
            menuBgmSource.mute = !bgmEnabled;
            menuBgmSource.volume = bgmVolume * (bgmEnabled ? 0.40f : 0f);
        }
        if (gameBgmSource != null)
        {
            gameBgmSource.mute = !bgmEnabled;
            gameBgmSource.volume = bgmVolume * (bgmEnabled ? 0.38f : 0f);
        }
        if (voiceSource != null)
            voiceSource.volume = sfxVolume * 0.95f;
    }

    // ====================================================================
    // GUI UTILITIES & HELPERS
    // ====================================================================

    private bool DrawIconButton(Rect rect, Texture2D icon, GUIStyle bgStyle, float iconScale = 0.65f)
    {
        bool clicked = GUI.Button(rect, "", bgStyle);
        if (icon != null)
        {
            float iconSize = Mathf.Min(rect.width, rect.height) * iconScale;
            float iconX = rect.x + (rect.width - iconSize) * 0.5f;
            float iconY = rect.y + (rect.height - iconSize) * 0.5f;
            GUI.DrawTexture(new Rect(iconX, iconY, iconSize, iconSize), icon, ScaleMode.ScaleToFit);
        }
        return clicked;
    }

    private bool DrawFittedButton(Rect rect, string text, GUIStyle style, int preferredFontSize, int minFontSize = 10)
    {
        int originalSize = style.fontSize;
        style.fontSize = FitFontSize(style, text, rect.width - 8f, rect.height - 4f, preferredFontSize, minFontSize);
        bool clicked = GUI.Button(rect, text, style);
        style.fontSize = originalSize;
        return clicked;
    }

    private void DrawFittedLabel(Rect rect, string text, GUIStyle style, int preferredFontSize, int minFontSize = 10)
    {
        int originalSize = style.fontSize;
        style.fontSize = FitFontSize(style, text, rect.width - 4f, rect.height - 2f, preferredFontSize, minFontSize);
        GUI.Label(rect, text, style);
        style.fontSize = originalSize;
    }

    private int FitFontSize(GUIStyle style, string text, float maxWidth, float maxHeight, int preferredFontSize, int minFontSize)
    {
        if (string.IsNullOrEmpty(text) || maxWidth <= 0f || maxHeight <= 0f)
            return preferredFontSize;

        for (int sz = preferredFontSize; sz >= minFontSize; sz--)
        {
            style.fontSize = sz;
            Vector2 size = style.CalcSize(new GUIContent(text));
            if (size.x <= maxWidth && size.y <= maxHeight)
                return sz;
        }
        return minFontSize;
    }

    private string StarText(int stars)
    {
        switch (stars)
        {
            case 3: return "★★★";
            case 2: return "★★☆";
            case 1: return "★☆☆";
            default: return "☆☆☆";
        }
    }

    private string DifficultyName(int optimalMoves)
    {
        if (optimalMoves <= 10) return "Beginner";
        if (optimalMoves <= 20) return "Intermediate";
        if (optimalMoves <= 35) return "Advanced";
        if (optimalMoves <= 50) return "Expert";
        return "Grandmaster";
    }

    private int CountCompleted()
    {
        int count = 0;
        for (int i = 1; i <= levels.Count; i++)
        {
            if (PlayerPrefs.GetInt(SaveStarsPrefix + i, 0) > 0)
                count++;
        }
        return count;
    }

    private int CountStars()
    {
        int count = 0;
        for (int i = 1; i <= levels.Count; i++)
            count += PlayerPrefs.GetInt(SaveStarsPrefix + i, 0);
        return count;
    }

    private void ResetSave()
    {
        PlayerPrefs.DeleteKey(SaveCurrent);
        for (int i = 1; i <= levels.Count; i++)
        {
            PlayerPrefs.DeleteKey(SaveStarsPrefix + i);
            PlayerPrefs.DeleteKey(SaveBestPrefix + i);
        }
        PlayerPrefs.Save();

        unlockedLevel = 1;
        tutorialDone = false;
        activeTutorialTip = 0;
        PlayerPrefs.DeleteKey("GridlockCity.TutorialDone");
        PlayerPrefs.DeleteKey("GridlockCity.TutorialSeen.1");
        PlayerPrefs.DeleteKey("GridlockCity.TutorialSeen.2");
        PlayerPrefs.DeleteKey("GridlockCity.TutorialSeen.3");
        PlayerPrefs.SetInt(SaveUnlocked, 1);
        currentLevel = 1;
        levelSelectPage = 0;
        LoadLevel(currentLevel, false);
    }

    private Texture2D LoadPackTexture(string relativePath)
    {
        // 1. Resources load (Works in Editor AND Standalone/Mobile Player builds)
        string pathNoExt = relativePath;
        int dotIdx = pathNoExt.LastIndexOf('.');
        if (dotIdx > 0)
            pathNoExt = pathNoExt.Substring(0, dotIdx);

        Texture2D resTex = Resources.Load<Texture2D>("ColorfulUI/" + pathNoExt);
        if (resTex != null)
            return resTex;

        Sprite resSprite = Resources.Load<Sprite>("ColorfulUI/" + pathNoExt);
        if (resSprite != null && resSprite.texture != null)
            return resSprite.texture;

#if UNITY_EDITOR
        // 2. Editor AssetDatabase fallback
        Texture2D editorTex = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Colorful_UI/colorful/" + relativePath);
        if (editorTex != null)
            return editorTex;

        Sprite sprite = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Colorful_UI/colorful/" + relativePath);
        if (sprite != null && sprite.texture != null)
            return sprite.texture;
#endif

        string fullPath = System.IO.Path.Combine(Application.dataPath, "Colorful_UI/colorful", relativePath);
        if (System.IO.File.Exists(fullPath))
        {
            try
            {
                byte[] bytes = System.IO.File.ReadAllBytes(fullPath);
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (ImageConversion.LoadImage(tex, bytes))
                {
                    tex.filterMode = FilterMode.Bilinear;
                    return tex;
                }
            }
            catch (Exception)
            {
            }
        }

        return null;
    }

    private Font LoadPackFont(string relativePath)
    {
        // 1. Resources load (Works in Editor AND Standalone/Mobile Player builds)
        string pathNoExt = relativePath;
        int dotIdx = pathNoExt.LastIndexOf('.');
        if (dotIdx > 0)
            pathNoExt = pathNoExt.Substring(0, dotIdx);

        Font resFont = Resources.Load<Font>("ColorfulUI/" + pathNoExt);
        if (resFont != null)
            return resFont;

#if UNITY_EDITOR
        // 2. Editor AssetDatabase fallback
        Font editorFont = UnityEditor.AssetDatabase.LoadAssetAtPath<Font>("Assets/Colorful_UI/colorful/" + relativePath);
        if (editorFont != null)
            return editorFont;
#endif
        return null;
    }

    private void SetAllTextStates(GUIStyle style, Color color)
    {
        style.normal.textColor = color;
        style.hover.textColor = color;
        style.active.textColor = color;
        style.focused.textColor = color;
        style.onNormal.textColor = color;
        style.onHover.textColor = color;
        style.onActive.textColor = color;
        style.onFocused.textColor = color;
    }

    private void SetStyleColors(GUIStyle style, Color normalColor, Color hoverColor, Color activeColor)
    {
        style.normal.textColor = normalColor;
        style.hover.textColor = hoverColor;
        style.active.textColor = activeColor;
        style.focused.textColor = hoverColor;
        style.onNormal.textColor = normalColor;
        style.onHover.textColor = hoverColor;
        style.onActive.textColor = activeColor;
        style.onFocused.textColor = hoverColor;
    }

    // ====================================================================
    // AAA FROSTED GLASS GUI INITIALIZATION
    // ====================================================================

    private void EnsureGUI()
    {
        if (titleStyle != null && guiWidth == Screen.width && guiHeight == Screen.height)
            return;

        guiWidth = Screen.width;
        guiHeight = Screen.height;

        float baseDimension = Mathf.Min(Screen.width, Screen.height);
        uiScale = Mathf.Clamp(baseDimension / 540f, 0.90f, 1.8f);

        int baseFont = Mathf.Clamp(Mathf.RoundToInt(18f * uiScale), 14, 26);
        int titleFont = Mathf.Clamp(Mathf.RoundToInt(30f * uiScale), 24, 46);
        int headingFont = Mathf.Clamp(Mathf.RoundToInt(22f * uiScale), 18, 34);
        int smallFont = Mathf.Clamp(Mathf.RoundToInt(14f * uiScale), 11, 20);

        Color colModalBg   = new Color(0.06f, 0.08f, 0.12f, 0.94f);
        Color colCardBg    = new Color(0.11f, 0.14f, 0.20f, 0.90f);
        Color colButton    = new Color(0.15f, 0.20f, 0.28f, 0.96f);
        Color colButtonHov = new Color(0.22f, 0.30f, 0.42f, 1.00f);
        Color colAccent    = new Color(0.08f, 0.65f, 0.45f, 0.98f);
        Color colAccentHov = new Color(0.12f, 0.78f, 0.54f, 1.00f);
        Color colDanger    = new Color(0.55f, 0.16f, 0.20f, 0.95f);
        Color colDangerHov = new Color(0.70f, 0.22f, 0.26f, 1.00f);
        Color colHudBar    = new Color(0.05f, 0.07f, 0.11f, 0.88f);

        panelTexture = MakeTexture(colModalBg);
        chipTexture = MakeTexture(colCardBg);
        buttonTexture = MakeTexture(colButton);
        buttonHoverTexture = MakeTexture(colButtonHov);
        accentButtonTexture = MakeTexture(colAccent);
        accentButtonHoverTexture = MakeTexture(colAccentHov);
        dangerTexture = MakeTexture(colDanger);
        hudBarTexture = MakeTexture(colHudBar);
        arrowButtonTexture = MakeTexture(colButton);
        solutionBarBgTexture = MakeTexture(new Color(0.08f, 0.10f, 0.15f, 0.92f));
        solutionBarTexture = MakeTexture(colAccent);

        Color textWhite   = new Color(0.96f, 0.97f, 1.00f, 1.00f);
        Color textGold    = new Color(1.00f, 0.84f, 0.20f, 1.00f);
        Color textSilver  = new Color(0.72f, 0.78f, 0.88f, 1.00f);
        Color textMuted   = new Color(0.50f, 0.56f, 0.66f, 1.00f);

        panelStyle = new GUIStyle(GUI.skin.box);
        panelStyle.normal.background = panelTexture;

        titleStyle = new GUIStyle(GUI.skin.label);
        titleStyle.fontSize = titleFont;
        titleStyle.fontStyle = FontStyle.Bold;
        titleStyle.alignment = TextAnchor.MiddleCenter;
        titleStyle.clipping = TextClipping.Overflow;
        titleStyle.wordWrap = false;
        SetAllTextStates(titleStyle, textWhite);

        headingStyle = new GUIStyle(GUI.skin.label);
        headingStyle.fontSize = headingFont;
        headingStyle.fontStyle = FontStyle.Bold;
        headingStyle.alignment = TextAnchor.MiddleCenter;
        headingStyle.clipping = TextClipping.Overflow;
        headingStyle.wordWrap = false;
        SetAllTextStates(headingStyle, textWhite);

        bodyStyle = new GUIStyle(GUI.skin.label);
        bodyStyle.fontSize = baseFont;
        bodyStyle.alignment = TextAnchor.MiddleCenter;
        bodyStyle.wordWrap = true;
        bodyStyle.clipping = TextClipping.Overflow;
        SetAllTextStates(bodyStyle, textSilver);

        smallStyle = new GUIStyle(bodyStyle);
        smallStyle.fontSize = smallFont;
        smallStyle.clipping = TextClipping.Overflow;
        SetAllTextStates(smallStyle, textMuted);

        chipStyle = new GUIStyle(GUI.skin.box);
        chipStyle.normal.background = chipTexture;
        chipStyle.clipping = TextClipping.Overflow;

        buttonStyle = new GUIStyle(GUI.skin.button);
        buttonStyle.fontSize = baseFont;
        buttonStyle.fontStyle = FontStyle.Bold;
        buttonStyle.alignment = TextAnchor.MiddleCenter;
        buttonStyle.clipping = TextClipping.Overflow;
        buttonStyle.wordWrap = false;
        buttonStyle.normal.background = buttonTexture;
        buttonStyle.hover.background = buttonHoverTexture;
        buttonStyle.active.background = buttonHoverTexture;
        buttonStyle.padding = new RectOffset(6, 6, 4, 4);
        SetStyleColors(buttonStyle, textWhite, textGold, textGold);

        accentButtonStyle = new GUIStyle(buttonStyle);
        accentButtonStyle.normal.background = accentButtonTexture;
        accentButtonStyle.hover.background = accentButtonHoverTexture;
        accentButtonStyle.active.background = accentButtonHoverTexture;
        SetStyleColors(accentButtonStyle, Color.white, textGold, textGold);

        dangerButtonStyle = new GUIStyle(buttonStyle);
        dangerButtonStyle.normal.background = dangerTexture;
        dangerButtonStyle.hover.background = MakeTexture(colDangerHov);
        dangerButtonStyle.active.background = MakeTexture(colDangerHov);
        SetStyleColors(dangerButtonStyle, new Color(1f, 0.85f, 0.85f), Color.white, Color.white);

        levelButtonStyle = new GUIStyle(buttonStyle);
        levelButtonStyle.fontSize = Mathf.Max(10, baseFont - 2);
        levelButtonStyle.wordWrap = true;
        levelButtonStyle.padding = new RectOffset(2, 2, 2, 2);
        SetStyleColors(levelButtonStyle, textWhite, textGold, textGold);

        levelLockedStyle = new GUIStyle(levelButtonStyle);
        levelLockedStyle.normal.background = MakeTexture(new Color(0.08f, 0.10f, 0.13f, 0.85f));
        SetAllTextStates(levelLockedStyle, textMuted);

        squareButtonStyle = new GUIStyle(buttonStyle);
        squareButtonStyle.padding = new RectOffset(2, 2, 2, 2);
        squareButtonStyle.alignment = TextAnchor.MiddleCenter;

        squareGreenButtonStyle = new GUIStyle(squareButtonStyle);
        squareGreenButtonStyle.normal.background = accentButtonTexture;
        squareGreenButtonStyle.hover.background = accentButtonHoverTexture;

        squareBlueButtonStyle = new GUIStyle(squareButtonStyle);

        hudBarStyle = new GUIStyle(GUI.skin.box);
        hudBarStyle.normal.background = hudBarTexture;

        hudInfoStyle = new GUIStyle(GUI.skin.label);
        hudInfoStyle.fontSize = smallFont;
        hudInfoStyle.fontStyle = FontStyle.Bold;
        hudInfoStyle.alignment = TextAnchor.MiddleCenter;
        hudInfoStyle.clipping = TextClipping.Overflow;
        hudInfoStyle.wordWrap = false;
        SetAllTextStates(hudInfoStyle, textSilver);

        hudMessageStyle = new GUIStyle(GUI.skin.label);
        hudMessageStyle.fontSize = smallFont;
        hudMessageStyle.alignment = TextAnchor.MiddleCenter;
        hudMessageStyle.clipping = TextClipping.Overflow;
        hudMessageStyle.wordWrap = true;
        SetAllTextStates(hudMessageStyle, textSilver);

        hudStepStyle = new GUIStyle(GUI.skin.label);
        hudStepStyle.fontSize = headingFont;
        hudStepStyle.fontStyle = FontStyle.Bold;
        hudStepStyle.alignment = TextAnchor.MiddleCenter;
        hudStepStyle.clipping = TextClipping.Overflow;
        SetAllTextStates(hudStepStyle, textGold);

        arrowButtonStyle = new GUIStyle(buttonStyle);
        arrowButtonStyle.fontSize = Mathf.Clamp(Mathf.RoundToInt(36f * uiScale), 24, 52);
        arrowButtonStyle.fontStyle = FontStyle.Bold;
        arrowButtonStyle.clipping = TextClipping.Overflow;
        arrowButtonStyle.padding = new RectOffset(2, 2, 2, 2);

        // Load pack icon assets
        customPackFont = LoadPackFont("font/Digitalt.ttf");
        packStarFilled = LoadPackTexture("sprites/gameUI/star_filled_icon.png");
        packStarUnfill = LoadPackTexture("sprites/gameUI/star_unfill_icon.png");
        packStarBig = LoadPackTexture("sprites/icons/star_big.png");
        packMenuIcon = LoadPackTexture("sprites/icons/menu_btn.png");
        packBackIcon = LoadPackTexture("sprites/icons/back_btn.png");
        packRedoIcon = LoadPackTexture("sprites/icons/redo_btn.png");
        packSettingsIcon = LoadPackTexture("sprites/icons/settings_btn.png");
        packCloseIcon = LoadPackTexture("sprites/icons/close_btn.png");
        packToggleOn = LoadPackTexture("sprites/toggle/on.png");
        packToggleOff = LoadPackTexture("sprites/toggle/off.png");
        packProgressBlue = LoadPackTexture("sprites/slider/blueBarFill.png");
        packProgressGreen = LoadPackTexture("sprites/slider/greenBarFill.png");
        packSliderThumb = LoadPackTexture("sprites/slider/Ellipse 18.png");

        // Apply custom font if available
        if (customPackFont != null)
        {
            titleStyle.font = customPackFont;
            headingStyle.font = customPackFont;
            bodyStyle.font = customPackFont;
            smallStyle.font = customPackFont;
            buttonStyle.font = customPackFont;
            accentButtonStyle.font = customPackFont;
            dangerButtonStyle.font = customPackFont;
            levelButtonStyle.font = customPackFont;
            levelLockedStyle.font = customPackFont;
            hudInfoStyle.font = customPackFont;
            hudStepStyle.font = customPackFont;
            hudMessageStyle.font = customPackFont;
            arrowButtonStyle.font = customPackFont;
            squareButtonStyle.font = customPackFont;
        }
    }

    private void DrawGarage()
    {
        Rect safe = SafeRect();
        DrawModalBackdrop(safe);

        float mScale = Mathf.Clamp(Mathf.Min(safe.width, safe.height) / 720f, 0.85f, 1.25f);
        float w = Mathf.Min(640f * mScale, safe.width * 0.88f);
        float h = Mathf.Min(560f * mScale, safe.height * 0.90f);

        Rect panel = new Rect(
            safe.x + (safe.width - w) * 0.5f,
            safe.y + (safe.height - h) * 0.5f,
            w, h);

        GUI.Box(panel, "", panelStyle);

        float curY = panel.y + 16f * mScale;

        // Title
        DrawFittedLabel(new Rect(panel.x + 20f, curY, panel.width - 40f, 36f * mScale),
            "THE GARAGE • HERO SKINS", titleStyle, Mathf.RoundToInt(28f * mScale), 18);
        curY += 40f * mScale;

        // Star counter card
        int totalStars = CountStars();
        Rect starRect = new Rect(panel.x + (panel.width - 240f * mScale) * 0.5f, curY, 240f * mScale, 36f * mScale);
        GUI.Box(starRect, "", chipStyle);
        if (packStarBig != null)
            GUI.DrawTexture(new Rect(starRect.x + 8f, starRect.y + 4f, 28f * mScale, 28f * mScale), packStarBig, ScaleMode.ScaleToFit);
        DrawFittedLabel(new Rect(starRect.x + 40f * mScale, starRect.y + 4f, starRect.width - 46f * mScale, 28f * mScale),
            totalStars + " / 3,000 STARS", hudStepStyle, Mathf.RoundToInt(15f * mScale), 11);
        curY += 44f * mScale;

        // 6 Skin Cards Grid (2 columns x 3 rows)
        float cardW = (panel.width - 56f * mScale) * 0.5f;
        float cardH = 96f * mScale;
        float gridStartX = panel.x + 20f * mScale;

        for (int i = 0; i < heroSkins.Count; i++)
        {
            HeroSkinDefinition skin = heroSkins[i];
            int col = i % 2;
            int row = i / 2;
            float cx = gridStartX + col * (cardW + 16f * mScale);
            float cy = curY + row * (cardH + 10f * mScale);

            Rect cRect = new Rect(cx, cy, cardW, cardH);
            bool isEquipped = skin.id == selectedSkinId;
            bool isUnlocked = totalStars >= skin.requiredStars;

            GUI.Box(cRect, "", chipStyle);

            // Color swatch preview
            Color oldC = GUI.color;
            GUI.color = skin.primaryColor;
            if (panelTexture != null)
                GUI.DrawTexture(new Rect(cRect.x + 10f, cRect.y + 10f, 22f * mScale, 22f * mScale), panelTexture, ScaleMode.StretchToFill);
            GUI.color = oldC;

            // Skin Name
            DrawFittedLabel(new Rect(cRect.x + 38f * mScale, cRect.y + 8f, cRect.width - 44f * mScale, 24f * mScale),
                skin.name, hudStepStyle, Mathf.RoundToInt(15f * mScale), 11);

            // Description
            DrawFittedLabel(new Rect(cRect.x + 10f, cRect.y + 34f * mScale, cRect.width - 20f, 24f * mScale),
                skin.description, smallStyle, Mathf.RoundToInt(11f * mScale), 9);

            // Action / Status Button
            float btnH = 26f * mScale;
            Rect btnRect = new Rect(cRect.x + 10f, cRect.y + cRect.height - btnH - 6f, cRect.width - 20f, btnH);

            if (isEquipped)
            {
                DrawFittedLabel(btnRect, "✔ EQUIPPED", hudInfoStyle, Mathf.RoundToInt(13f * mScale), 10);
            }
            else if (isUnlocked)
            {
                if (DrawFittedButton(btnRect, "EQUIP", accentButtonStyle, Mathf.RoundToInt(13f * mScale), 10))
                {
                    RequestEquipSkin(skin.id);
                }
            }
            else
            {
                DrawFittedLabel(btnRect, "🔒 UNLOCKS AT " + skin.requiredStars + " ★", smallStyle, Mathf.RoundToInt(12f * mScale), 9);
            }
        }

        // Back button
        float backBtnW = Mathf.Min(260f * mScale, panel.width - 60f);
        float backBtnH = 42f * mScale;
        Rect backRect = new Rect(panel.x + (panel.width - backBtnW) * 0.5f, panel.y + panel.height - backBtnH - 14f * mScale, backBtnW, backBtnH);
        if (DrawFittedButton(backRect, "◀ BACK", buttonStyle, Mathf.RoundToInt(17f * mScale), 12))
        {
            PlayUI();
            SetScreenMode(ScreenMode.MainMenu);
        }
    }


    // ====================================================================
    // TUTORIAL SYSTEM & INTERACTIVE GUIDANCE
    // ====================================================================

    private void DismissTutorialTip()
    {
        if (activeTutorialTip <= 0) return;
        activeTutorialTip = 0;

        bool seen1 = PlayerPrefs.GetInt("GridlockCity.TutorialSeen.1", 0) == 1;
        bool seen2 = PlayerPrefs.GetInt("GridlockCity.TutorialSeen.2", 0) == 1;
        bool seen3 = PlayerPrefs.GetInt("GridlockCity.TutorialSeen.3", 0) == 1;
        if (seen1 && seen2 && seen3)
        {
            tutorialDone = true;
            PlayerPrefs.SetInt("GridlockCity.TutorialDone", 1);
            PlayerPrefs.Save();
        }
    }

    private void DrawTutorialOverlay()
    {
        if (activeTutorialTip <= 0) return;

        // Dismiss on background tap / click after short delay
        if (Time.unscaledTime - tutorialShowTime > 0.4f)
        {
            bool tapped = false;
            if (Event.current.type == EventType.MouseDown)
                tapped = true;
#if ENABLE_INPUT_SYSTEM
            if (UnityEngine.InputSystem.Touchscreen.current != null)
            {
                foreach (var touch in UnityEngine.InputSystem.Touchscreen.current.touches)
                {
                    if (touch.phase.ReadValue() == UnityEngine.InputSystem.TouchPhase.Began)
                        tapped = true;
                }
            }
#endif
            // Only dismiss background taps outside modal card
            Rect safeRect = SafeRect();
            float mScaleRef = Mathf.Clamp(Mathf.Min(safeRect.width, safeRect.height) / 720f, 0.78f, 1.2f);
            float cardWRef  = Mathf.Min(520f * mScaleRef, safeRect.width * 0.88f);
            float cardHRef  = Mathf.Min(310f * mScaleRef, safeRect.height * 0.52f);
            Rect cardBounds = new Rect(safeRect.x + (safeRect.width - cardWRef) * 0.5f, safeRect.y + (safeRect.height - cardHRef) * 0.5f, cardWRef, cardHRef);

            if (tapped && !cardBounds.Contains(Event.current.mousePosition))
            {
                DismissTutorialTip();
                Event.current.Use();
                return;
            }
        }

        // Tip content
        string tipTitle;
        string tipBody;
        string tipSub;
        string tipBtnText;

        switch (activeTutorialTip)
        {
            case 1:
                tipTitle = "WELCOME TO STUCK CARS! 🚦";
                tipBody  = "THE MISSION:\nGuide the  RED CAR  →  right to escape through the EXIT GATE!\n\nCars can only slide along their tracks (horizontal or vertical).";
                tipSub   = "Clear a straight path and slide the Red Car out!";
                tipBtnText = "LET'S PLAY! ▶";
                break;
            case 2:
                tipTitle = "CLEAR THE PATH 🔄";
                tipBody  = "Vertical vehicles are blocking the exit lane!\nDrag them  UP  or  DOWN  to open a path for the Red Car.\n\nEvery vehicle only moves along its own lane.";
                tipSub   = "Slide blocking cars out of the way!";
                tipBtnText = "CONTINUE ▶";
                break;
            case 3:
                tipTitle = "MASTER THE MOVES ★★★";
                tipBody  = "Solve each puzzle in as few moves as possible.\n★☆☆ = Solved   ★★☆ = Great   ★★★ = Optimal Master!\n\nNeed help? Tap HINT for guidance anytime.";
                tipSub   = "Try to beat Level 3 with a 3-Star rating!";
                tipBtnText = "START LEVEL 3 ▶";
                break;
            default:
                return;
        }

        Rect safe = SafeRect();
        float pulse = (Mathf.Sin(Time.unscaledTime * 3.5f) + 1f) * 0.5f;

        // Semi-transparent full-screen dim
        Color oldColor = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.92f + pulse * 0.04f);
        const float overscan = 64f;
        GUI.DrawTexture(
            new Rect(-overscan, -overscan, Screen.width + overscan * 2f, Screen.height + overscan * 2f),
            Texture2D.whiteTexture,
            ScaleMode.StretchToFill);
        GUI.color = oldColor;

        // Card panel
        float mScale = Mathf.Clamp(Mathf.Min(safe.width, safe.height) / 720f, 0.78f, 1.2f);
        float cardW  = Mathf.Min(520f * mScale, safe.width * 0.88f);
        float cardH  = Mathf.Min(310f * mScale, safe.height * 0.52f);
        float cardX  = safe.x + (safe.width  - cardW) * 0.5f;
        float cardY  = safe.y + (safe.height - cardH) * 0.5f;

        Rect card = new Rect(cardX, cardY, cardW, cardH);
        GUI.Box(card, "", panelStyle);

        // Step indicator dots (top right of card)
        float dotR  = 7f * mScale;
        float dotGap = 5f * mScale;
        float dotsW  = 3f * (dotR * 2f) + 2f * dotGap;
        float dotY   = card.y + 14f * mScale;
        float dotStartX = card.x + card.width - dotsW - 16f * mScale;
        for (int d = 1; d <= 3; d++)
        {
            float dx = dotStartX + (d - 1) * (dotR * 2f + dotGap);
            Color dotCol = (d == activeTutorialTip)
                ? new Color(0.98f, 0.72f, 0.10f)
                : new Color(0.55f, 0.55f, 0.65f, 0.7f);
            GUI.color = dotCol;
            if (panelTexture != null)
                GUI.DrawTexture(new Rect(dx, dotY, dotR * 2f, dotR * 2f), panelTexture, ScaleMode.StretchToFill);
            GUI.color = oldColor;
        }

        float innerX = card.x + 24f * mScale;
        float innerW = card.width - 48f * mScale;
        float curY   = card.y + 16f * mScale;

        // Title
        DrawFittedLabel(new Rect(innerX, curY, innerW - dotsW - 10f, 32f * mScale),
            tipTitle, titleStyle, Mathf.RoundToInt(22f * mScale), 14);
        curY += 36f * mScale;

        // Divider line
        GUI.color = new Color(1f, 1f, 1f, 0.15f);
        if (panelTexture != null)
            GUI.DrawTexture(new Rect(innerX, curY, innerW, 1f), panelTexture);
        GUI.color = oldColor;
        curY += 10f * mScale;

        // Body
        GUIStyle wrapBody = new GUIStyle(bodyStyle);
        wrapBody.wordWrap = true;
        wrapBody.alignment = TextAnchor.UpperLeft;
        DrawFittedLabel(new Rect(innerX, curY, innerW, 82f * mScale),
            tipBody, wrapBody, Mathf.RoundToInt(15f * mScale), 11);
        curY += 86f * mScale;

        // Sub-tip
        DrawFittedLabel(new Rect(innerX, curY, innerW, 24f * mScale),
            tipSub, smallStyle, Mathf.RoundToInt(13f * mScale), 10);
        curY += 28f * mScale;

        // Action Buttons Row (Play Button & Skip Button)
        float btnH = Mathf.Clamp(46f * mScale, 38f, 54f);
        float playBtnW = Mathf.Min(240f * mScale, innerW * 0.60f);
        float playBtnX = card.x + (card.width - playBtnW) * 0.5f;

        if (DrawFittedButton(new Rect(playBtnX, curY, playBtnW, btnH), tipBtnText, accentButtonStyle, Mathf.RoundToInt(18f * mScale), 13))
        {
            PlayUI();
            DismissTutorialTip();
        }

        // Discreet Skip Tutorial link
        float skipW = 100f * mScale;
        Rect skipRect = new Rect(card.x + card.width - skipW - 16f * mScale, card.y + card.height - 28f * mScale, skipW, 22f * mScale);
        if (DrawFittedButton(skipRect, "Skip Tutorial", buttonStyle, Mathf.RoundToInt(11f * mScale), 9))
        {
            PlayUI();
            tutorialDone = true;
            activeTutorialTip = 0;
            PlayerPrefs.SetInt("GridlockCity.TutorialDone", 1);
            PlayerPrefs.Save();
            HideTutorialVisuals();
        }
    }

    private void DrawTutorialHUDGuidance(Rect safe)
    {
        float mScale = Mathf.Clamp(Mathf.Min(safe.width, safe.height) / 720f, 0.85f, 1.25f);
        float ribW = Mathf.Min(560f * mScale, safe.width - 24f);
        float ribH = Mathf.Clamp(44f * mScale, 36f, 52f);
        float ribX = safe.x + (safe.width - ribW) * 0.5f;
        float topBarH = Mathf.Clamp(58f * uiScale, 50f, 76f);
        float ribY = safe.y + topBarH + 6f;

        Rect ribRect = new Rect(ribX, ribY, ribW, ribH);
        GUI.Box(ribRect, "", chipStyle);

        string msg;
        if (currentLevel == 1)
        {
            if (IsRedCarBlocked())
                msg = "🎯 TUTORIAL: Drag blocking cars away to open the exit lane!";
            else
                msg = "🌟 PATH IS OPEN! Slide the RED CAR ➔ all the way to the EXIT GATE!";
        }
        else if (currentLevel == 2)
        {
            msg = "💡 TUTORIAL: Vertical cars slide UP and DOWN. Clear the lane!";
        }
        else
        {
            msg = "⭐ TUTORIAL: Minimize moves! Match optimal moves for 3 Stars ★★★";
        }

        float pulse = (Mathf.Sin(Time.unscaledTime * 4.5f) + 1f) * 0.5f;
        GUI.color = new Color(1f, 0.90f + pulse * 0.10f, 0.35f + pulse * 0.35f);
        DrawFittedLabel(new Rect(ribRect.x + 12f, ribRect.y + 2f, ribRect.width - 74f * mScale, ribH - 4f),
            msg, hudStepStyle, Mathf.RoundToInt(14f * mScale), 10);
        GUI.color = Color.white;

        // Small Skip Button
        float skipW = 60f * mScale;
        Rect skipRect = new Rect(ribRect.x + ribRect.width - skipW - 8f, ribRect.y + (ribH - 26f * mScale) * 0.5f, skipW, 26f * mScale);
        if (DrawFittedButton(skipRect, "SKIP", buttonStyle, Mathf.RoundToInt(11f * mScale), 8))
        {
            PlayUI();
            tutorialDone = true;
            activeTutorialTip = 0;
            PlayerPrefs.SetInt("GridlockCity.TutorialDone", 1);
            PlayerPrefs.Save();
            HideTutorialVisuals();
        }
    }

    private bool IsRedCarBlocked()
    {
        VehicleRuntime redCar = null;
        for (int i = 0; i < vehicles.Count; i++)
        {
            if (vehicles[i].definition.target)
            {
                redCar = vehicles[i];
                break;
            }
        }
        if (redCar == null) return false;

        int lane = redCar.definition.lane;
        int lead = redCar.start + redCar.definition.length;
        for (int col = lead; col < BoardSize; col++)
        {
            for (int i = 0; i < vehicles.Count; i++)
            {
                if (vehicles[i] == redCar) continue;
                var def = vehicles[i].definition;
                int st = vehicles[i].start;
                if (def.axis == Axis.Horizontal)
                {
                    if (def.lane == lane && st <= col && st + def.length > col)
                        return true;
                }
                else
                {
                    if (def.lane == col && st <= lane && st + def.length > lane)
                        return true;
                }
            }
        }
        return false;
    }

    private void EnsureTutorialVisuals()
    {
        if (tutorialArrowRoot != null) return;

        tutorialArrowRoot = new GameObject("Tutorial Arrow Indicator");
        if (generatedRoot != null)
            tutorialArrowRoot.transform.SetParent(generatedRoot, false);

        Material tutMat = MakeEmissiveMaterial(new Color(1.0f, 0.85f, 0.15f), new Color(1.0f, 0.90f, 0.20f), 2.2f);
        GameObject arrowModel = new GameObject("TutorialArrowModel");
        arrowModel.transform.SetParent(tutorialArrowRoot.transform, false);

        MeshFilter mf = arrowModel.AddComponent<MeshFilter>();
        mf.sharedMesh = GetOrCreateArrowMesh();

        MeshRenderer mr = arrowModel.AddComponent<MeshRenderer>();
        mr.sharedMaterial = tutMat;

        tutorialArrowRoot.SetActive(false);
    }

    private void UpdateTutorialGuideVisuals()
    {
        if (tutorialGuideBuilding || tutorialDone || currentLevel > 3 ||
            screenMode != ScreenMode.Playing || isSolutionMode ||
            tutorialGuideSteps.Count == 0)
        {
            HideSolutionVisuals();
            return;
        }

        while (tutorialGuideStepIndex < tutorialGuideSteps.Count)
        {
            SolutionStep completedStep = tutorialGuideSteps[tutorialGuideStepIndex];
            if (completedStep.vehicle < 0 || completedStep.vehicle >= vehicles.Count ||
                vehicles[completedStep.vehicle].start != completedStep.destination)
                break;

            tutorialGuideStepIndex++;
        }

        if (tutorialGuideStepIndex >= tutorialGuideSteps.Count)
        {
            HideSolutionVisuals();
            return;
        }

        SolutionStep step = tutorialGuideSteps[tutorialGuideStepIndex];
        if (step.vehicle < 0 || step.vehicle >= vehicles.Count)
        {
            HideSolutionVisuals();
            return;
        }

        VehicleRuntime vehicle = vehicles[step.vehicle];
        if (vehicle == null || vehicle.root == null)
        {
            HideSolutionVisuals();
            return;
        }

        EnsureSolutionVisuals();

        Vector3 dir = GetStepDirection(vehicle, step.from, step.destination);
        float carHeight = vehicle.definition.length >= 3 ? 0.88f : 0.72f;
        arrowBasePosition = vehicle.root.transform.position + Vector3.up * carHeight;
        arrowDirection = dir;

        float bob = Mathf.Sin(Time.time * 5.5f) * 0.08f;
        float pulse = (Mathf.Sin(Time.time * 7.5f) + 1f) * 0.5f;
        solutionArrowRoot.transform.position = arrowBasePosition + Vector3.up * bob + dir * (pulse * 0.18f);
        solutionArrowRoot.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
        solutionArrowRoot.SetActive(true);
        UpdateDestinationPad(vehicle, step.destination);
    }

    private void HideTutorialVisuals()
    {
        if (tutorialArrowRoot != null)
            tutorialArrowRoot.SetActive(false);
    }

    // ====================================================================
    // PUBLIC CANVAS UI API & BRIDGE
    // ====================================================================

    public ScreenMode CurrentScreenMode => screenMode;
    public int CurrentLevel => currentLevel;
    public int UnlockedLevel => unlockedLevel;
    public int MoveCount => moveCount;
    public bool CanUndo => inputEnabled && !isSolutionMode && undoStack.Count > 0;
    public bool IsHintActive => hintRequestPending || hintCoroutine != null ||
        (hintLightbulbRoot != null && hintLightbulbRoot.activeSelf);
    public bool CanRequestHint => screenMode == ScreenMode.Playing && inputEnabled &&
        !isSolutionMode && !IsHintActive;
    public int TotalLevels => levels.Count;
    public int OptimalMoves => (puzzle != null && puzzle.dataset != null) ? puzzle.dataset.optimalMoves : 0;
    public int TotalStars => CountStars();
    public bool IsSettingsOpen { get => isSettingsOpen; set => isSettingsOpen = value; }
    public bool IsSolutionMode => isSolutionMode;
    public bool IsTutorialGuideBuilding => tutorialGuideBuilding;
    public bool IsSolutionAutoPlaying => isAutoPlaying;
    public string SelectedSkinId => selectedSkinId;
    public int GarageCarIndex => garagePreviewSkinIndex;
    public int GarageCarCount => heroSkins.Count;
    public int GaragePreviewSkinIndex => garagePreviewSkinIndex;
    public bool BgmEnabled { get => bgmEnabled; set => bgmEnabled = value; }
    public bool SfxEnabled { get => sfxEnabled; set => sfxEnabled = value; }
    public float BgmVolume { get => bgmVolume; set => bgmVolume = value; }
    public float SfxVolume { get => sfxVolume; set => sfxVolume = value; }
    public IReadOnlyList<HeroSkinDefinition> HeroSkins => heroSkins;
    public int ActiveTutorialTip => activeTutorialTip;

    public void SetScreenMode(ScreenMode mode)
    {
        ScreenMode previousMode = screenMode;
        if (previousMode == ScreenMode.Garage && mode != ScreenMode.Garage)
            ExitGaragePreview();
        else if (mode == ScreenMode.Garage && previousMode != ScreenMode.Garage)
            EnterGaragePreview();

        screenMode = mode;
        if (mode == ScreenMode.MainMenu)
        {
            if (isSolutionMode) ExitSolutionMode(false);
            isSettingsOpen = false;
        }
    }

    public void RequestLoadLevel(int lvl) => LoadLevel(lvl, true);
    public void RequestUndo() => Undo();
    public void RequestReset() => ResetCurrentLevel();
    public void RequestHint() => OnHintButtonTapped();
    public void RequestEnterSolution() => EnterSolutionMode(false);
    public void RequestExitSolution() => ExitSolutionMode(true);
    public void RequestSaveSettings() => SaveSettings();
    public void RequestDismissTutorial() => DismissTutorialTip();
    public void PlayAudioClick() => PlayUI();
    public string GetCurrentBiomeName() => BiomeName(currentLevel);
    public string GetBiomeNameForLevel(int lvl) => BiomeName(lvl);
    public int GetStarsForLevel(int lvl) => PlayerPrefs.GetInt(SaveStarsPrefix + lvl, 0);
    public int GetBestMovesForLevel(int lvl) => PlayerPrefs.GetInt(SaveBestPrefix + lvl, int.MaxValue);
    public bool IsLevelCompleted(int lvl) => PlayerPrefs.GetInt(SaveCompletedPrefix + lvl, 0) == 1;
    public int CalculateStars(int moves, int optimal) => StarsFor(moves, optimal);
    public void SolutionStepForward() => StepSolutionForward();
    public void SolutionStepBackward() => StepSolutionBackward();
    public void SolutionTogglePlay() => ToggleAutoPlay();
    public (int current, int total) GetSolutionStepInfo() => (solutionStepIndex, solutionSteps.Count);

    public void UpgradeCurrentLevelToThreeStars()
    {
        PlayerPrefs.SetInt(SaveStarsPrefix + currentLevel, 3);
        PlayerPrefs.Save();
        PlayStarChimeSFX(2);
    }

    public void RequestEquipSkin(string skinId)
    {
        PlayUI();
        selectedSkinId = skinId;
        PlayerPrefs.SetString("GridlockCity.HeroSkin", selectedSkinId);
        PlayerPrefs.Save();
        if (screenMode == ScreenMode.Garage)
            RefreshGarageCar();
        else
            RebuildWorld();
    }

    public void SetGarageCar(int direction)
    {
        if (!garagePreviewActive || direction == 0)
            return;

        if (heroSkins.Count == 0)
            return;

        garagePreviewSkinIndex = (garagePreviewSkinIndex + direction) % heroSkins.Count;
        if (garagePreviewSkinIndex < 0)
            garagePreviewSkinIndex += heroSkins.Count;

        PlayUI();
        RefreshGarageCar();
    }

    private void OnDestroy()
    {
    }
}


// ============================================================================
// AAA PROCEDURAL LIFE & LIGHTING HELPERS
// ============================================================================

public class FoliageBreeze : MonoBehaviour
{
    private Quaternion initialRot;
    private float phase;
    private float speed;
    private float maxAngle;

    private void Start()
    {
        initialRot = transform.localRotation;
        phase = transform.position.x * 0.7f + transform.position.z * 1.1f;
        speed = 1.35f;
        maxAngle = 1.8f;
    }

    private void Update()
    {
        float swayX = Mathf.Sin(Time.time * speed + phase) * maxAngle;
        float swayZ = Mathf.Cos(Time.time * (speed * 0.75f) + phase) * (maxAngle * 0.65f);
        transform.localRotation = initialRot * Quaternion.Euler(swayX, 0f, swayZ);
    }
}

public class LightFlicker : MonoBehaviour
{
    private Light targetLight;
    private float baseIntensity;

    private void Start()
    {
        targetLight = GetComponent<Light>();
        if (targetLight != null) baseIntensity = targetLight.intensity;
    }

    private void Update()
    {
        if (targetLight == null) return;
        float noise = Mathf.PerlinNoise(Time.time * 7.5f, transform.position.x);
        targetLight.intensity = baseIntensity * (0.86f + noise * 0.28f);
    }
}
