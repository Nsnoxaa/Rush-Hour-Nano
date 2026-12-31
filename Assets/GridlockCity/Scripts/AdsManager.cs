// ============================================================================
// ADS MANAGER - UNITY LEVELPLAY (v9.5+) INTEGRATION
// ============================================================================

using System;
using UnityEngine;
using Unity.Services.LevelPlay;

public class AdsManager : MonoBehaviour
{
    public static AdsManager Instance { get; private set; }

    [Header("LevelPlay App Keys (from dashboard.unity3d.com / LevelPlay)")]
    public string appKeyAndroid = "YOUR_ID_HERE";
    public string appKeyIos     = "YOUR_ID_HERE";

    [Header("Ad Unit IDs")]
    [Tooltip("LevelPlay rewarded ad unit for Android.")]
    public string rewardedAdUnitIdAndroid = "YOUR_ID_HERE";
    [Tooltip("LevelPlay rewarded ad unit for iPhone/iPad.")]
    public string rewardedAdUnitIdIos = "YOUR_ID_HERE";
    [Tooltip("LevelPlay interstitial ad unit for Android.")]
    public string interstitialAdUnitIdAndroid = "YOUR_ID_HERE";
    [Tooltip("LevelPlay interstitial ad unit for iPhone/iPad.")]
    public string interstitialAdUnitIdIos = "YOUR_ID_HERE";

    [Header("Interstitial Pacing")]
    [Tooltip("Show an interstitial every N level completions")]
    public int interstitialEveryN = 3;

    private const float AdRetryDelaySeconds = 15f;

    private bool _adsReady;
    private bool _sdkInitStarted;
    private bool _adUnitsInitialized;
    private bool _rewardedLoading;
    private bool _interstitialLoading;
    private int _levelsSinceInterstitial;
    private Action _pendingRewardCallback;

    private LevelPlayRewardedAd _rewardedAd;
    private LevelPlayInterstitialAd _interstitialAd;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        // Managers must be root objects before they are made persistent. The
        // GridlockGame object is a child of the scene's Game root.
        if (transform.parent != null)
            transform.SetParent(null);

        DontDestroyOnLoad(gameObject);
        PremiumManager.PremiumStateChanged += OnPremiumStateChanged;
    }

    private void OnDestroy()
    {
        PremiumManager.PremiumStateChanged -= OnPremiumStateChanged;

        LevelPlay.OnInitSuccess -= OnSdkReady;
        LevelPlay.OnInitFailed -= OnSdkFailed;

        CancelInvoke(nameof(RetryLoadRewarded));
        CancelInvoke(nameof(RetryLoadInterstitial));

        if (_rewardedAd != null)
        {
            _rewardedAd.DestroyAd();
            _rewardedAd = null;
        }

        if (_interstitialAd != null)
        {
            _interstitialAd.DestroyAd();
            _interstitialAd = null;
        }

        if (Instance == this)
            Instance = null;
    }

    private void Start()
    {
        if (_sdkInitStarted)
            return;

        _sdkInitStarted = true;

        string appKey = (Application.platform == RuntimePlatform.IPhonePlayer) ? appKeyIos : appKeyAndroid;

        if (string.IsNullOrEmpty(appKey) || appKey.StartsWith("YOUR_"))
        {
            Debug.Log("[Ads] LevelPlay App Key is not configured yet. Running in offline/mock mode.");
            return;
        }

        try
        {
            // Remove first so a duplicated scene object cannot leave a stale
            // callback behind while a new manager takes ownership.
            LevelPlay.OnInitSuccess -= OnSdkReady;
            LevelPlay.OnInitSuccess += OnSdkReady;
            LevelPlay.OnInitFailed -= OnSdkFailed;
            LevelPlay.OnInitFailed += OnSdkFailed;

            LevelPlay.SetPauseGame(true);
            LevelPlay.Init(appKey);
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[Ads] LevelPlay initialization error: " + ex.Message);
        }
    }

    private void OnPremiumStateChanged(bool isPremium)
    {
        if (isPremium)
        {
            CancelInvoke(nameof(RetryLoadRewarded));
            CancelInvoke(nameof(RetryLoadInterstitial));
            return;
        }

        if (!_adsReady)
            return;

        // A stale local cache can be rejected by the store after startup.
        // In that case, resume loading ads without requiring a scene reload.
        LoadRewarded(CurrentRewardedAdUnitId());
        LoadInterstitial(CurrentInterstitialAdUnitId());
    }

    private void OnSdkReady(LevelPlayConfiguration cfg)
    {
        if (_adUnitsInitialized)
            return;

        _adsReady = true;
        _adUnitsInitialized = true;

        if (PremiumManager.IsPremium)
        {
            Debug.Log("[Ads] Premium - skipping ad unit loading.");
            return;
        }

        Debug.Log("[Ads] LevelPlay SDK ready. Initializing ad units...");
        LoadRewarded(CurrentRewardedAdUnitId());
        LoadInterstitial(CurrentInterstitialAdUnitId());
    }

    private void OnSdkFailed(LevelPlayInitError error)
    {
        Debug.LogWarning("[Ads] LevelPlay Init failed: " + error);
    }

    // ── Rewarded Ads ────────────────────────────────────────────────────
    private string CurrentRewardedAdUnitId()
    {
        return Application.platform == RuntimePlatform.IPhonePlayer
            ? rewardedAdUnitIdIos
            : rewardedAdUnitIdAndroid;
    }

    private string CurrentInterstitialAdUnitId()
    {
        return Application.platform == RuntimePlatform.IPhonePlayer
            ? interstitialAdUnitIdIos
            : interstitialAdUnitIdAndroid;
    }

    private void LoadRewarded(string adUnitId)
    {
        if (!_adsReady || PremiumManager.IsPremium)
            return;

        if (string.IsNullOrWhiteSpace(adUnitId))
        {
            Debug.LogWarning("[Ads] No rewarded ad unit configured for this platform.");
            return;
        }

        if (_rewardedAd == null)
        {
            _rewardedAd = new LevelPlayRewardedAd(adUnitId);
            _rewardedAd.OnAdLoaded += OnRewardedLoaded;
            _rewardedAd.OnAdRewarded += OnRewarded;
            _rewardedAd.OnAdClosed += OnRewardedClosed;
            _rewardedAd.OnAdLoadFailed += OnRewardedLoadFailed;
        }

        if (_rewardedAd.IsAdReady() || _rewardedLoading)
            return;

        _rewardedLoading = true;
        _rewardedAd.LoadAd();
    }

    private void OnRewardedLoaded(LevelPlayAdInfo info)
    {
        _rewardedLoading = false;
        CancelInvoke(nameof(RetryLoadRewarded));
        Debug.Log("[Ads] Rewarded loaded: " + info.AdUnitId);
    }

    private void OnRewarded(LevelPlayAdInfo info, LevelPlayReward reward)
    {
        GrantReward();
    }

    private void OnRewardedClosed(LevelPlayAdInfo info)
    {
        _rewardedLoading = false;
        _pendingRewardCallback = null;
        LoadRewarded(CurrentRewardedAdUnitId());
    }

    private void OnRewardedLoadFailed(LevelPlayAdError error)
    {
        _rewardedLoading = false;
        Debug.LogWarning("[Ads] Rewarded load failed: " + error);
        ScheduleRewardedRetry();
    }

    private void ScheduleRewardedRetry()
    {
        CancelInvoke(nameof(RetryLoadRewarded));
        if (_adsReady && !PremiumManager.IsPremium)
            Invoke(nameof(RetryLoadRewarded), AdRetryDelaySeconds);
    }

    private void RetryLoadRewarded()
    {
        LoadRewarded(CurrentRewardedAdUnitId());
    }

    private void GrantReward()
    {
        Debug.Log("[Ads] Rewarded ad watched. Granting reward callback.");
        Action callback = _pendingRewardCallback;
        _pendingRewardCallback = null;
        callback?.Invoke();
    }

    // ── Interstitial Ads ────────────────────────────────────────────────
    private void LoadInterstitial(string adUnitId)
    {
        if (!_adsReady || PremiumManager.IsPremium)
            return;

        if (string.IsNullOrWhiteSpace(adUnitId))
        {
            Debug.LogWarning("[Ads] No interstitial ad unit configured for this platform.");
            return;
        }

        if (_interstitialAd == null)
        {
            _interstitialAd = new LevelPlayInterstitialAd(adUnitId);
            _interstitialAd.OnAdLoaded += OnInterstitialLoaded;
            _interstitialAd.OnAdClosed += OnInterstitialClosed;
            _interstitialAd.OnAdLoadFailed += OnInterstitialLoadFailed;
        }

        if (_interstitialAd.IsAdReady() || _interstitialLoading)
            return;

        _interstitialLoading = true;
        _interstitialAd.LoadAd();
    }

    private void OnInterstitialLoaded(LevelPlayAdInfo info)
    {
        _interstitialLoading = false;
        CancelInvoke(nameof(RetryLoadInterstitial));
        Debug.Log("[Ads] Interstitial loaded: " + info.AdUnitId);
    }

    private void OnInterstitialClosed(LevelPlayAdInfo info)
    {
        _interstitialLoading = false;
        LoadInterstitial(CurrentInterstitialAdUnitId());
    }

    private void OnInterstitialLoadFailed(LevelPlayAdError error)
    {
        _interstitialLoading = false;
        Debug.LogWarning("[Ads] Interstitial load failed: " + error);
        ScheduleInterstitialRetry();
    }

    private void ScheduleInterstitialRetry()
    {
        CancelInvoke(nameof(RetryLoadInterstitial));
        if (_adsReady && !PremiumManager.IsPremium)
            Invoke(nameof(RetryLoadInterstitial), AdRetryDelaySeconds);
    }

    private void RetryLoadInterstitial()
    {
        LoadInterstitial(CurrentInterstitialAdUnitId());
    }

    // ── Public API (called from GridlockGame & GridlockCanvasUI) ─────────
    public void ShowRewarded(string placementName, Action onRewarded)
    {
        if (PremiumManager.IsPremium)
        {
            Debug.Log("[Ads] Premium - granting rewarded feature without ad");
            onRewarded?.Invoke();
            return;
        }

        if (_adsReady && _rewardedAd != null && _rewardedAd.IsAdReady())
        {
            _pendingRewardCallback = onRewarded;
            _rewardedAd.ShowAd(placementName);
            return;
        }

        // Graceful fallback for offline, testing, or before live IDs are configured
        Debug.Log($"[Ads] Fallback: No ad ready for '{placementName}', granting reward free.");
        onRewarded?.Invoke();
    }

    public void ShowRewardedForHint(Action onRewarded)
    {
        ShowRewarded("hint_button", onRewarded);
    }

    public void OnLevelCompleted()
    {
        if (PremiumManager.IsPremium)
        {
            Debug.Log("[Ads] Premium - skipping interstitial");
            return;
        }

        _levelsSinceInterstitial++;
        if (_levelsSinceInterstitial < interstitialEveryN) return;

        if (_adsReady && _interstitialAd != null && _interstitialAd.IsAdReady())
        {
            _levelsSinceInterstitial = 0;
            _interstitialAd.ShowAd("level_complete");
        }
    }
}
