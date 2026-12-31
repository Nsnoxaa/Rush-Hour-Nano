using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Purchasing;

/// <summary>
/// Owns the durable Premium / No Ads entitlement.
///
/// Unity IAP is initialized manually through one IAP 5 StoreController. The
/// catalog's codeless auto-initialization is disabled so this component owns
/// the complete connect, product-fetch, purchase, and restore flow.
/// </summary>
public sealed class PremiumManager : MonoBehaviour
{
    public const string ProductId = "premium_no_ads";
    private const string AppleStoreProductId = "com.example.stuckcars.removeads";

    private const string PremiumCacheKey = "GridlockCity.Premium.NoAdsEntitlement";

    public static PremiumManager Instance { get; private set; }

    /// <summary>
    /// True when Premium is active. A cached entitlement is used immediately
    /// at launch and is reconciled with the store when purchases are fetched.
    /// </summary>
    public static bool IsPremium => Instance != null && Instance.IsPremiumInternal;

    public static event Action<bool> PremiumStateChanged;

    private StoreController _storeController;
    private IStoreService _storeService;
    private IProductService _productService;
    private IPurchaseService _purchaseService;
    private bool _iapInitializationStarted;
    private bool _productsFetchStarted;
    private bool _storeConnected;
    private bool _isPremium;
    private bool _storeInitializedLogged;
    private bool _ownershipFetchSucceeded;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private bool _developmentPremiumOverride;
#endif

    private bool IsPremiumInternal
    {
        get
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            return _developmentPremiumOverride || _isPremium;
#else
            return _isPremium;
#endif
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void CreateAtStartup()
    {
        if (Instance != null)
            return;

        var managerObject = new GameObject("PremiumManager");
        managerObject.AddComponent<PremiumManager>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        if (transform.parent != null)
            transform.SetParent(null);

        DontDestroyOnLoad(gameObject);

        _isPremium = PlayerPrefs.GetInt(PremiumCacheKey, 0) == 1;
        if (_isPremium)
        {
            Debug.Log("[Premium] Premium enabled from local entitlement cache; awaiting store verification.");
            PremiumStateChanged?.Invoke(true);
        }

        InitializeIap();
    }

    private void OnDestroy()
    {
        if (Instance != this)
            return;

        UnsubscribeFromIapServices();
        Instance = null;
    }

    private async void InitializeIap()
    {
        if (_iapInitializationStarted)
            return;

        _iapInitializationStarted = true;

        try
        {
            _storeController = UnityIAPServices.StoreController();
            _storeService = _storeController;
            _productService = _storeController;
            _purchaseService = _storeController;

            // Every callback is attached before Connect(). This avoids IAP's
            // missing-callback warnings and ensures the first store response
            // is handled by this manager.
            _storeService.OnStoreConnected += OnStoreConnected;
            _storeService.OnStoreDisconnected += OnStoreDisconnected;

            _productService.OnProductsFetched += OnProductsFetched;
            _productService.OnProductsFetchFailed += OnProductsFetchFailed;

            _purchaseService.OnPurchasePending += OnPurchasePending;
            _purchaseService.OnPurchaseConfirmed += OnPurchaseConfirmed;
            _purchaseService.OnPurchaseFailed += OnPurchaseFailed;
            _purchaseService.OnPurchaseDeferred += OnPurchaseDeferred;
            _purchaseService.OnPurchasesFetched += OnPurchasesFetched;
            _purchaseService.OnPurchasesFetchFailed += OnPurchasesFetchFailed;
            _purchaseService.OnCheckEntitlement += OnCheckEntitlement;

            Debug.Log("[IAP] Connecting to store...");
            await _storeService.Connect();
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[IAP] Unable to initialize Unity IAP services: " + exception.Message);
        }
    }

    private void OnStoreConnected()
    {
        _storeConnected = true;
        Debug.Log("[IAP] Store connected");
        FetchProducts();
    }

    private void OnStoreDisconnected(StoreConnectionFailureDescription failure)
    {
        _storeConnected = false;
        _productsFetchStarted = false;
        Debug.LogWarning("[IAP] Store disconnected: " + failure);
    }

    private void FetchProducts()
    {
        if (!_storeConnected || _productsFetchStarted || _productService == null)
            return;

        _productsFetchStarted = true;
        _productService.FetchProducts(new List<ProductDefinition>
        {
            new ProductDefinition(ProductId, StoreProductIdForCurrentPlatform(), ProductType.NonConsumable)
        });
    }

    private static string StoreProductIdForCurrentPlatform()
    {
        return Application.platform == RuntimePlatform.IPhonePlayer
            ? AppleStoreProductId
            : ProductId;
    }

    private void UnsubscribeFromIapServices()
    {
        if (_storeService != null)
        {
            _storeService.OnStoreConnected -= OnStoreConnected;
            _storeService.OnStoreDisconnected -= OnStoreDisconnected;
        }

        if (_productService != null)
        {
            _productService.OnProductsFetched -= OnProductsFetched;
            _productService.OnProductsFetchFailed -= OnProductsFetchFailed;
        }

        if (_purchaseService != null)
        {
            _purchaseService.OnPurchasePending -= OnPurchasePending;
            _purchaseService.OnPurchaseConfirmed -= OnPurchaseConfirmed;
            _purchaseService.OnPurchaseFailed -= OnPurchaseFailed;
            _purchaseService.OnPurchaseDeferred -= OnPurchaseDeferred;
            _purchaseService.OnPurchasesFetched -= OnPurchasesFetched;
            _purchaseService.OnPurchasesFetchFailed -= OnPurchasesFetchFailed;
            _purchaseService.OnCheckEntitlement -= OnCheckEntitlement;
        }
    }

    private void OnProductsFetched(List<Product> products)
    {
        try
        {
            _purchaseService?.FetchPurchases();
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[IAP] Existing purchase fetch could not start: " + exception.Message);
        }

        if (!_storeInitializedLogged)
        {
            _storeInitializedLogged = true;
            Debug.Log("[IAP] Store initialized");
        }

        Product premiumProduct = null;
        if (products != null)
        {
            for (int i = 0; i < products.Count; i++)
            {
                Product product = products[i];
                if (product != null && product.definition != null && product.definition.id == ProductId)
                {
                    premiumProduct = product;
                    break;
                }
            }
        }

        if (premiumProduct == null)
        {
            Debug.LogWarning("[IAP] Premium product was not found in the fetched store products: " + ProductId);
            return;
        }

        Debug.Log("[IAP] Premium product found");

        // This is an explicit store entitlement check in addition to the
        // purchase list callback. It helps Apple and Google re-detect a
        // durable non-consumable after reinstall or account restoration.
        try
        {
            _purchaseService?.CheckEntitlement(premiumProduct);
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[IAP] Premium entitlement check could not start: " + exception.Message);
        }
    }

    private void OnProductsFetchFailed(ProductFetchFailed failure)
    {
        _productsFetchStarted = false;
        Debug.LogWarning("[IAP] Product fetch failed: " + failure);
    }

    private void OnPurchasePending(PendingOrder order)
    {
        if (!OrderContainsPremium(order))
            return;

        // The store has accepted payment. Cache the entitlement before the
        // manual flow confirms the transaction.
        SetPremiumState(true, "purchase pending");

        try
        {
            _purchaseService?.ConfirmPurchase(order);
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[IAP] Premium confirmation failed to start: " + exception.Message);
        }
    }

    private void OnPurchaseConfirmed(Order order)
    {
        if (order is ConfirmedOrder && OrderContainsPremium(order))
        {
            SetPremiumState(true, "purchase completed");
            Debug.Log("[IAP] Premium purchase completed");
            return;
        }

        if (order is FailedOrder && OrderContainsPremium(order))
            Debug.LogWarning("[IAP] Premium purchase confirmation failed; Premium was not granted by this callback.");
    }

    private void OnPurchaseFailed(FailedOrder order)
    {
        if (OrderContainsPremium(order))
        {
            Debug.LogWarning("[IAP] Premium purchase failed: " + order.FailureReason + " - " + order.Details);
        }
    }

    private void OnPurchaseDeferred(DeferredOrder order)
    {
        if (OrderContainsPremium(order))
            Debug.Log("[IAP] Premium purchase deferred by the store; waiting for approval.");
    }

    private void OnPurchasesFetched(Orders orders)
    {
        _ownershipFetchSucceeded = true;

        bool premiumFound = false;
        if (orders != null)
        {
            premiumFound = ContainsPremium(orders.ConfirmedOrders) || ContainsPremium(orders.PendingOrders);
        }

        if (premiumFound)
        {
            SetPremiumState(true, "existing ownership restored");
            Debug.Log("[IAP] Existing Premium ownership restored");
        }
        else
        {
            // A successful purchase fetch is the store's authoritative answer
            // for a non-consumable. Do not clear a cache on a fetch failure;
            // only clear it after a successful fetch that contains no owned
            // Premium product.
            SetPremiumState(false, "store reports no ownership");
        }
    }

    private void OnPurchasesFetchFailed(PurchasesFetchFailureDescription failure)
    {
        Debug.LogWarning("[IAP] Existing purchase fetch failed; retaining the last verified local cache: " + failure);
    }

    private void OnCheckEntitlement(Entitlement entitlement)
    {
        if (entitlement == null || entitlement.Product == null || entitlement.Product.definition == null ||
            entitlement.Product.definition.id != ProductId)
        {
            return;
        }

        switch (entitlement.Status)
        {
            case EntitlementStatus.FullyEntitled:
            case EntitlementStatus.EntitledButNotFinished:
                _ownershipFetchSucceeded = true;
                SetPremiumState(true, "store entitlement verified");
                break;
            case EntitlementStatus.NotEntitled:
                _ownershipFetchSucceeded = true;
                SetPremiumState(false, "store entitlement is not active");
                break;
            default:
                Debug.Log("[IAP] Premium entitlement status is not yet known; retaining the cached state.");
                break;
        }
    }

    private bool OrderContainsPremium(Order order)
    {
        if (order == null || order.CartOrdered == null)
            return false;

        return ContainsPremium(new[] { order });
    }

    private bool ContainsPremium<T>(IEnumerable<T> orders) where T : Order
    {
        if (orders == null)
            return false;

        foreach (T order in orders)
        {
            if (order == null || order.CartOrdered == null)
                continue;

            IReadOnlyList<CartItem> items = order.CartOrdered.Items();
            if (items == null)
                continue;

            for (int i = 0; i < items.Count; i++)
            {
                CartItem item = items[i];
                if (item != null && item.Product != null && item.Product.definition != null &&
                    item.Product.definition.id == ProductId)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private void SetPremiumState(bool enabled, string reason)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (!enabled && _developmentPremiumOverride)
            return;
#endif

        bool changed = _isPremium != enabled;
        _isPremium = enabled;

        if (enabled)
        {
            PlayerPrefs.SetInt(PremiumCacheKey, 1);
            PlayerPrefs.Save();
        }
        else if (_ownershipFetchSucceeded)
        {
            PlayerPrefs.SetInt(PremiumCacheKey, 0);
            PlayerPrefs.Save();
        }

        if (changed)
        {
            Debug.Log("[Premium] Premium " + (enabled ? "enabled" : "disabled") + " (" + reason + ")");
            PremiumStateChanged?.Invoke(enabled);
        }
    }

    /// <summary>
    /// Programmatic purchase entry point for the runtime UI. This starts a
    /// store purchase; it never grants Premium by itself.
    /// </summary>
    public void PurchasePremium()
    {
        if (IsPremium)
            return;

        if (_purchaseService == null)
        {
            Debug.LogWarning("[IAP] Purchase requested before the store service was available.");
            return;
        }

        try
        {
            Product product = _productService?.GetProductById(ProductId);
            if (product == null)
            {
                Debug.LogWarning("[IAP] Purchase requested but Premium is not available yet: " + ProductId);
                return;
            }

            _purchaseService.PurchaseProduct(product);
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[IAP] Could not start Premium purchase: " + exception.Message);
        }
    }

    /// <summary>
    /// Required restore entry point for an iOS Restore Purchases button.
    /// Google Play ownership is also fetched automatically at initialization;
    /// this method is safe to expose on a cross-platform restore button.
    /// </summary>
    public void RestorePurchases()
    {
        if (_purchaseService == null)
        {
            Debug.LogWarning("[IAP] Restore requested before the store service was available.");
            return;
        }

        Debug.Log("[IAP] Restore purchases requested");
        try
        {
            _purchaseService.RestoreTransactions((success, error) =>
            {
                if (success)
                    Debug.Log("[IAP] Restore purchases request completed");
                else
                    Debug.LogWarning("[IAP] Restore purchases failed: " + error);
            });
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[IAP] Could not start restore purchases: " + exception.Message);
        }
    }

    /// <summary>
    /// Re-fetches owned purchases from the current store. Useful for a
    /// Google Play refresh button or a manual troubleshooting action.
    /// </summary>
    public void RefreshPurchases()
    {
        try
        {
            _purchaseService?.FetchPurchases();
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[IAP] Could not refresh purchases: " + exception.Message);
        }
    }

    /// <summary>
    /// The project uses the manual IAP flow, so the runtime UI always owns
    /// the purchase button.
    /// </summary>
    public static bool HasConfiguredPurchaseButton()
    {
        return false;
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [ContextMenu("DEV ONLY - Enable Premium")]
    private void EnablePremiumForDevelopment()
    {
        _developmentPremiumOverride = true;
        Debug.Log("[Premium] Development-only Premium override enabled.");
        PremiumStateChanged?.Invoke(true);
    }

    [ContextMenu("DEV ONLY - Clear Premium Override")]
    private void ClearPremiumDevelopmentOverride()
    {
        _developmentPremiumOverride = false;
        Debug.Log("[Premium] Development-only Premium override cleared.");
        PremiumStateChanged?.Invoke(IsPremiumInternal);
    }
#endif
}
