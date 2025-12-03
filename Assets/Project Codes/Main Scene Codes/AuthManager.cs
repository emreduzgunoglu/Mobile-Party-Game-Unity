using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using Firebase;
using Firebase.Auth;
using Firebase.Firestore;
using UnityEngine.UI;

public class AuthManager : MonoBehaviour
{
    private static readonly WaitForSeconds _waitForSeconds2 = new(2f);

    [Header("Enter Nick Name UI ")]
    [SerializeField] private TMP_InputField nickNameInputField;
    [SerializeField] private TMP_Text statusText;

    [Header("Welcome UI")]
    [SerializeField] private TMP_Text welcomeUserText;
    [SerializeField] private bool updateWelcomeOnStart = true;

    [Header("Sign In Selection UI")]
    [SerializeField] private Button guestSignInButton; // “Play as guest” butonu
    private bool _signInInProgress = false;

    private static AuthManager _instance;
    private static bool _printedInitOnce;

    private FirebaseApp app;
    private FirebaseAuth auth;
    private FirebaseFirestore db;

    private bool firebaseReady;
    private bool _isQuitting;
    private readonly SemaphoreSlim _initLock = new(1, 1);

    public UIManager uiManager;

    private void Awake()
    {
        // Tekil + kalıcı
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }
        _instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private async void Start()
    {
        await EnsureFirebase();

        if (firebaseReady && updateWelcomeOnStart && IsAuthenticated())
        {
            await UpdateWelcomeTextAsync();
        }
    }

    private async void OnApplicationQuit()
    {
        _isQuitting = true;
        await DisposeFirebaseAsync();
    }

    private async void OnDestroy()
    {
        if (_isQuitting) return; // OnApplicationQuit zaten dispose etti
        await DisposeFirebaseAsync();
    }

    public async void AnonymousSignInButtonPress()
    {
        if (_isQuitting) return;
        if (_signInInProgress) return;

        _signInInProgress = true;
        if (guestSignInButton != null) guestSignInButton.interactable = false;

        SetStatus("Signing in as guest...");
        try
        {
            await EnsureFirebase();
            if (!firebaseReady) { SetStatus("Firebase not ready"); return; }

            if (auth.CurrentUser == null)
            {
                var result = await auth.SignInAnonymouslyAsync();
                Debug.Log("[Auth] Guest signed in: " + result.User.UserId);
            }

            // giriş sonrası Nickname ekranına geç
            uiManager.ShowNicknameScreen();
            SetStatus("Signed in as guest");
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[Auth] Guest sign-in error: " + ex.Message);
            SetStatus("Sign-in failed");
        }
        finally
        {
            if (guestSignInButton != null) guestSignInButton.interactable = true;
            _signInInProgress = false;
        }
    }

    // -------- CONFIRM BUTTON --------
    public async void OnConfirmNicknameButton()
    {
        if (_isQuitting) return;

        SetStatus("Processing...");
        try
        {
            await EnsureFirebase();
            if (!firebaseReady) { SetStatus("Firebase not ready"); return; }

            // 1) Nickname oku / doğrula
            string raw = (nickNameInputField?.text ?? "").Trim();
            if (string.IsNullOrEmpty(raw))
            {
                SetStatus("nickname required");
                return;
            }

            string nickname = raw.ToLowerInvariant();

            // 2) nickname benzersiz mi?
            var nameRef = db.Collection("usernames").Document(nickname);
            var existing = await nameRef.GetSnapshotAsync();
            if (existing.Exists)
            {
                SetStatus("already taken");
                return;
            }

            // 3) Auth yoksa (olasılıkla Guest) → güvence
            if (auth.CurrentUser == null)
            {
                var signIn = await auth.SignInAnonymouslyAsync();
                Debug.Log("[Auth] Auto sign-in for nickname " + signIn.User.UserId);
            }

            string uid = auth.CurrentUser.UserId;

            // 4) kullanıcı verilerini kaydet
            await db.Collection("Users").Document(uid).SetAsync(new { nickname = raw });
            await nameRef.SetAsync(new { uid = uid });

            // 5) PlayerPrefs + UI
            PlayerPrefs.SetString("nickname", raw);
            PlayerPrefs.Save();

            SetStatus("Nickname saved!");
            if (welcomeUserText != null) welcomeUserText.text = "Welcome " + raw;

            RunLoginSuccessIn2s();
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[Nickname] Error: " + ex);
            SetStatus("Error: " + ex.Message);
        }
    }

    public void RunLoginSuccessIn2s()
    {
        StartCoroutine(LoginSuccessAfter2s());
    }

    private System.Collections.IEnumerator LoginSuccessAfter2s()
    {
        yield return _waitForSeconds2;
        uiManager.LoginSuccess();
    }

    // -------- Helpers --------
    private async Task EnsureFirebase()
    {
        if (firebaseReady || _isQuitting) return;

        await _initLock.WaitAsync();
        try
        {
            if (firebaseReady || _isQuitting) return;

            var deps = await FirebaseApp.CheckAndFixDependenciesAsync();
            if (deps != DependencyStatus.Available)
            {
                Debug.LogError("[Firebase] Dependencies not available: " + deps);
                firebaseReady = false; return;
            }

            app = FirebaseApp.DefaultInstance;
            auth = FirebaseAuth.DefaultInstance;
            db = FirebaseFirestore.DefaultInstance;

            firebaseReady = true;

            if (!_printedInitOnce)
            {
                Debug.Log("firebase succesfully initialized");
                _printedInitOnce = true;
            }
        }
        finally
        {
            _initLock.Release();
        }
    }

    private async Task DisposeFirebaseAsync()
    {
        if (!firebaseReady) return;

        firebaseReady = false;

        try
        {
            // Firestore'i kapatmaya çalış (destekliyorsa)
            try { if (db != null) await db.TerminateAsync(); } catch { }
            db = null;

            auth = null;

            // Bir frame ver ki pending callback'ler işlensin
            await Task.Yield();

            try { app?.Dispose(); } catch { }
            app = null;
        }
        catch { /* swallow */ }
    }

    private bool IsAuthenticated()
    {
        try { return auth != null && auth.CurrentUser != null; }
        catch { return false; }
    }

    private async Task UpdateWelcomeTextAsync()
    {
        string name = await GetPreferredDisplayNameAsync();
        if (string.IsNullOrEmpty(name)) name = "Player";
        if (welcomeUserText != null) welcomeUserText.text = "Welcome " + name;
    }

    private async Task<string> GetPreferredDisplayNameAsync()
    {
        if (!IsAuthenticated()) return null;

        var dn = auth.CurrentUser.DisplayName;
        if (!string.IsNullOrWhiteSpace(dn)) return dn;

        try
        {
            var snap = await db.Collection("Users").Document(auth.CurrentUser.UserId).GetSnapshotAsync();
            if (snap.Exists && snap.ContainsField("nickname"))
            {
                var nn = snap.GetValue<string>("nickname");
                if (!string.IsNullOrWhiteSpace(nn)) return nn;
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[AuthManager] Read nickname warning: " + ex.Message);
        }

        var pp = PlayerPrefs.GetString("nickname", "");
        if (!string.IsNullOrWhiteSpace(pp)) return pp;

        return null;
    }

    // -------- SIGN OUT BUTTON --------
    public async void OnSignOutButton()
    {
        if (_isQuitting) return;

        try
        {
            SetStatus("Signing out...");
            await EnsureFirebase();
            if (!firebaseReady) { SetStatus("Firebase not ready"); return; }

            // Firebase Auth'tan çıkış
            auth?.SignOut();

            // Yerel takma adı temizle
            PlayerPrefs.DeleteKey("nickname");
            PlayerPrefs.Save();

            // UI temizliği
            if (welcomeUserText != null) welcomeUserText.text = string.Empty;
            SetStatus("Signed out");

            // İstersen burada giriş ekranına dön vs. tetikleyebilirsin:
            // uiManager?.ShowWelcomeScreen();  // (varsa)
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("[Auth] SignOut error: " + ex.Message);
            SetStatus("Sign out failed");
        }
    }

    private void SetStatus(string msg)
    {
        if (statusText != null) statusText.text = msg;
        else Debug.Log("[Status] " + msg);
    }

    /// <summary>
    /// DocId için güvenli, case-insensitive key üretir (max 24).
    /// Örn: "Efendi DüZgünoğlu" -> "efendi-duzgunglu"
    /// </summary>
    private static string NormalizeForKey(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "user";
        string s = input.Trim().ToLowerInvariant();

        string formD = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        for (int i = 0; i < formD.Length; i++)
        {
            var uc = formD[i];
            var cat = CharUnicodeInfo.GetUnicodeCategory(uc);
            if (cat != UnicodeCategory.NonSpacingMark) sb.Append(uc);
        }
        s = sb.ToString().Normalize(NormalizationForm.FormC);

        s = Regex.Replace(s, @"\s+", "-");
        s = Regex.Replace(s, @"[^a-z0-9\-_]", "");
        s = Regex.Replace(s, @"-+", "-").Trim('-');

        if (s.Length == 0) s = "user";
        if (s.Length > 24) s = s.Substring(0, 24);
        return s;
    }
}
