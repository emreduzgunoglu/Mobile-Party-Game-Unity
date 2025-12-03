using TMPro;
using UnityEngine;
using Firebase.Auth;
using DG.Tweening;
using System.Collections;
using UnityEngine.EventSystems;

public class UIManager : MonoBehaviour
{
    [Header("Screens")]
    public GameObject WelcomeScreen;
    public GameObject RoomListScreen;
    public GameObject CreateRoomScreen;
    public GameObject RoomScreen;
    public GameObject LoadingScreen;
    public GameObject EnterNickNameScreen;
    public GameObject ProfileScreen;
    public GameObject SignInSelectionScreen;
    public GameObject PopUp;

    [Header("Room List UI")]
    public GameObject RoomTemplatePrefab;

    [Header("Profile Screen UI")]
    public TMP_Text userNameText;
    private readonly GameObject SignInButton;
    private readonly GameObject LogOutButton;

    [Header("Create Room UI")]
    public TMP_InputField RoomNameInputField;
    public TMP_Dropdown NOPDropdown;

    [Header("Room UI")]
    public TMP_Text RoomNameText;
    public TMP_Text RoomIdText;
    public GameObject UserTemplatePrefab;

    [Header("PopUp UI")]
    public TMP_Text header;
    public TMP_Text message;

    public RoomManager RoomManager;
    public GameUIManager GameUIManager;

    private bool _transitionInProgress = false;
    public enum SlideDirection { Up, Down, Left, Right }

    private Coroutine _popupRoutine;
    private CanvasGroup _popupCg;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void InitTweens()
    {
        DOTween.Init(recycleAllByDefault: true, useSafeMode: true, logBehaviour: LogBehaviour.ErrorsOnly);
        DOTween.defaultAutoKill = true;
        DOTween.defaultRecyclable = true;
    }

    private void Awake()
    {
        if (WelcomeScreen != null) WelcomeScreen.SetActive(true);
        if (RoomListScreen != null) RoomListScreen.SetActive(false);
        if (CreateRoomScreen != null) CreateRoomScreen.SetActive(false);
        if (EnterNickNameScreen != null) EnterNickNameScreen.SetActive(false);
        if (RoomScreen != null) RoomScreen.SetActive(false);
        if (LoadingScreen != null) LoadingScreen.SetActive(false);
        if (ProfileScreen != null) ProfileScreen.SetActive(false);
        if (SignInSelectionScreen != null) SignInSelectionScreen.SetActive(false);

        try
        {
            if (FirebaseAuth.DefaultInstance != null)
                FirebaseAuth.DefaultInstance.StateChanged += OnAuthStateChanged;
        }
        catch { /* sessiz */ }
    }

    private void OnDestroy()
    {
        try
        {
            if (FirebaseAuth.DefaultInstance != null)
                FirebaseAuth.DefaultInstance.StateChanged -= OnAuthStateChanged;
        }
        catch { /* sessiz */ }
    }

    private void OnAuthStateChanged(object sender, System.EventArgs e)
    {
        if (ProfileScreen != null && ProfileScreen.activeInHierarchy)
            RefreshProfileUI();
    }

    public void ShowNicknameScreen()
    {
        TransitionCardPush(SignInSelectionScreen, EnterNickNameScreen, SlideDirection.Left);
    }

    public void PlayButtonPress()
    {
        if (IsAuthenticated())
        {
            if (RoomManager != null) RoomManager.ListAllRooms();
            TransitionCardPush(WelcomeScreen, RoomListScreen, SlideDirection.Left);
        }
        else
        {
            TransitionCardPush(WelcomeScreen, SignInSelectionScreen, SlideDirection.Left);
        }
    }

    public void CreateRoomButtonPress()
    {
        TransitionCrossFade(RoomListScreen, CreateRoomScreen);
    }

    public void CreateRoomBackButtonPress()
    {
        TransitionCrossFade(CreateRoomScreen, RoomListScreen);
    }

    public void JoinRoom()
    {
        TransitionCardPush(CreateRoomScreen, RoomScreen, SlideDirection.Left);
    }

    public void BackToRoomScreen()
    {
        GameUIManager.GiveAnswerScreen.SetActive(false);
        GameUIManager.GameScreen.SetActive(false);
        
        TransitionCardPush(GameUIManager.VoteScreen, RoomScreen, SlideDirection.Right);
    }

    public void JoinRoomById()
    {
        TransitionCardPush(RoomListScreen, RoomScreen, SlideDirection.Left);
    }

    public void BackToMainMenu()
    {
        TransitionCardPush(RoomListScreen, WelcomeScreen, SlideDirection.Right);
    }

    public void QuitRoom()
    {
        TransitionCardPush(RoomScreen, RoomListScreen, SlideDirection.Right);
    }

    public void ShowPopup(string headerText, string messageText)
    {
        if (!_popupCg) _popupCg = EnsureCanvasGroup(PopUp);

        header.text = headerText;
        message.text = messageText;

        if (_popupRoutine != null) StopCoroutine(_popupRoutine);
        SafeKill(_popupCg);

        PopUp.SetActive(true);
        _popupCg.alpha = 0f;
        _popupCg.blocksRaycasts = true;
        _popupCg.interactable = true;

        _popupCg.DOFade(1f, 0.15f).SetUpdate(true);
        _popupRoutine = StartCoroutine(HideAfterDelaySmooth(3f));
    }

    private IEnumerator HideAfterDelaySmooth(float delay)
    {
        yield return new WaitForSecondsRealtime(delay);
        var t = _popupCg.DOFade(0f, 0.15f).SetUpdate(true);
        yield return t.WaitForCompletion();
        PopUp.SetActive(false);
        header.text = "";
        message.text = "";
        _popupRoutine = null;
    }

    private bool IsAuthenticated()
    {
        try
        {
            return FirebaseAuth.DefaultInstance != null &&
                   FirebaseAuth.DefaultInstance.CurrentUser != null;
        }
        catch
        {
            return false;
        }
    }

    public void LoginSuccess()
    {
        TransitionCardPush(EnterNickNameScreen, RoomListScreen, SlideDirection.Left);

        if (ProfileScreen != null && ProfileScreen.activeInHierarchy)
            RefreshProfileUI();
    }

    public void OpenProfileScreen()
    {
        TransitionCardPush(WelcomeScreen, ProfileScreen, SlideDirection.Up);
        RefreshProfileUI();
    }

    public void CloseProfileScreen()
    {
        TransitionCardPush(ProfileScreen, WelcomeScreen, SlideDirection.Down);
    }

    private void RefreshProfileUI()
    {
        bool authed = IsAuthenticated();

        if (userNameText != null)
        {
            if (authed)
            {
                var cu = FirebaseAuth.DefaultInstance.CurrentUser;
                string name =
                    (!string.IsNullOrWhiteSpace(cu?.DisplayName))
                        ? cu.DisplayName
                        : PlayerPrefs.GetString("nickname", "Player");

                userNameText.text = name;
            }
            else
            {
                userNameText.text = "Not signed in";
            }
        }

        if (SignInButton != null) SignInButton.SetActive(!authed);
        if (LogOutButton != null) LogOutButton.SetActive(authed);
    }

    private bool BeginTransition()
    {
        if (_transitionInProgress) return false;
        _transitionInProgress = true;

        EventSystem.current.SetSelectedGameObject(null);
        return true;
    }

    private void EndTransition()
    {
        _transitionInProgress = false;
    }

    private static void SafeKill(object target)
    {
        if (target != null) DOTween.Kill(target, complete: false);
    }

    private static CanvasGroup EnsureCanvasGroup(GameObject go)
    {
        var cg = go.GetComponent<CanvasGroup>();
        if (!cg) cg = go.AddComponent<CanvasGroup>();
        return cg;
    }

    private static RectTransform EnsureRect(GameObject go)
    {
        var rt = go.GetComponent<RectTransform>();
        if (!rt) rt = go.AddComponent<RectTransform>();
        return rt;
    }

    private static void EnsureFullStretch(RectTransform rt)
    {
        if (rt == null) return;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    public void BasicFade(GameObject toClose, GameObject toOpen)
    {
        if (toClose) toClose.SetActive(false);
        if (toOpen) toOpen.SetActive(true);
    }

    // --- 1) Cross-fade (unscaled + guard + kill + fail-safe) ---
    public void TransitionCrossFade(GameObject toClose, GameObject toOpen)
    {
        if (toClose == null || toOpen == null) return;
        if (!BeginTransition()) return;

        var cgClose = EnsureCanvasGroup(toClose);
        var cgOpen  = EnsureCanvasGroup(toOpen);

        SafeKill(cgClose); SafeKill(cgOpen);

        toOpen.SetActive(true);
        cgOpen.alpha = 0f;
        cgOpen.blocksRaycasts = false;
        cgOpen.interactable   = false;
        cgClose.blocksRaycasts = false;

        float dur = 0.25f;
        var seq = DOTween.Sequence().SetUpdate(true);
        seq.Join(cgClose.DOFade(0f, dur).SetEase(Ease.OutCubic));
        seq.Join(cgOpen .DOFade(1f, dur).SetEase(Ease.OutCubic));

        seq.OnKill(() =>
        {
            if (cgClose != null) cgClose.alpha = 1f;
        });

        seq.OnComplete(() =>
        {
            try
            {
                toClose.SetActive(false);
                cgClose.alpha = 1f;
                cgOpen.blocksRaycasts = true;
                cgOpen.interactable   = true;
            }
            finally
            {
                EndTransition();
            }
        });
    }

    // --- 2) Kart Kaydırma (tek panel hareketi + arka plan karartma) ---
    public void TransitionCardSlide(GameObject toClose, GameObject toOpen, SlideDirection direction)
    {
        if (toClose == null || toOpen == null) return;
        if (!BeginTransition()) return;

        var rtOpen = EnsureRect(toOpen);
        var parent = toOpen.transform.parent as RectTransform;

        var cgClose = EnsureCanvasGroup(toClose);
        var cgOpen  = EnsureCanvasGroup(toOpen);

        SafeKill(rtOpen);
        SafeKill(cgClose);
        SafeKill(cgOpen);

        // İstersen tam stretch enforced (UI layoutuna uygunsa)
        // EnsureFullStretch(rtOpen);

        toOpen.SetActive(true);
        cgClose.blocksRaycasts = false;
        cgOpen.blocksRaycasts  = false;
        cgOpen.interactable    = false;

        Vector2 targetPos = rtOpen.anchoredPosition;
        float w = parent ? parent.rect.width : Screen.width;
        float h = parent ? parent.rect.height: Screen.height;

        Vector2 offset = direction switch
        {
            SlideDirection.Up    => new Vector2(0f, -h),
            SlideDirection.Down  => new Vector2(0f, +h),
            SlideDirection.Left  => new Vector2(+w, 0f),
            SlideDirection.Right => new Vector2(-w, 0f),
            _ => new Vector2(0f, -h)
        };

        rtOpen.anchoredPosition = targetPos + offset;

        float dur = 0.30f;
        var seq = DOTween.Sequence().SetUpdate(true);
        seq.Join(rtOpen.DOAnchorPos(targetPos, dur).SetEase(Ease.OutCubic));
        seq.Join(cgClose.DOFade(0.2f, dur * 0.6f).SetEase(Ease.OutCubic));

        seq.OnKill(() =>
        {
            if (cgClose != null) cgClose.alpha = 1f;
        });

        seq.OnComplete(() =>
        {
            try
            {
                toClose.SetActive(false);
                cgClose.alpha = 1f;
                cgOpen.blocksRaycasts = true;
                cgOpen.interactable   = true;
            }
            finally
            {
                EndTransition();
            }
        });
    }

    // --- 3) Kard Push (iki panel birlikte: biri girer, diğeri itilir) ---
    public void TransitionCardPush(GameObject fromScreen, GameObject toScreen, SlideDirection direction, float duration = 0.30f, Ease ease = Ease.OutCubic)
    {
        if (fromScreen == null || toScreen == null) return;
        if (!BeginTransition()) return;

        var rtFrom = EnsureRect(fromScreen);
        var rtTo   = EnsureRect(toScreen);
        var cgFrom = EnsureCanvasGroup(fromScreen);
        var cgTo   = EnsureCanvasGroup(toScreen);

        SafeKill(rtFrom); SafeKill(rtTo); SafeKill(cgFrom); SafeKill(cgTo);

        // İstersen tam stretch
        // EnsureFullStretch(rtFrom);
        // EnsureFullStretch(rtTo);

        var parent = toScreen.transform.parent as RectTransform;
        float w = parent ? parent.rect.width : Screen.width;
        float h = parent ? parent.rect.height: Screen.height;

        Vector2 enterOffset = direction switch
        {
            SlideDirection.Up    => new Vector2(0f, -h),
            SlideDirection.Down  => new Vector2(0f, +h),
            SlideDirection.Left  => new Vector2(+w, 0f),
            SlideDirection.Right => new Vector2(-w, 0f),
            _ => new Vector2(0f, -h)
        };
        Vector2 exitOffset = -enterOffset;

        Vector2 fromStart = rtFrom.anchoredPosition;
        Vector2 fromEnd   = fromStart + exitOffset;

        Vector2 toEnd   = rtTo.anchoredPosition;
        Vector2 toStart = toEnd + enterOffset;

        toScreen.SetActive(true);
        rtTo.anchoredPosition = toStart;

        cgFrom.blocksRaycasts = false; cgFrom.interactable = false;
        cgTo.blocksRaycasts   = false; cgTo.interactable   = false;

        var seq = DOTween.Sequence().SetUpdate(true);
        seq.Join(rtFrom.DOAnchorPos(fromEnd, duration).SetEase(ease));
        seq.Join(rtTo  .DOAnchorPos(toEnd,   duration).SetEase(ease));

        seq.OnKill(() =>
        {
            if (rtFrom != null) rtFrom.anchoredPosition = fromStart;
            if (cgFrom != null) cgFrom.alpha = 1f;
        });

        seq.OnComplete(() =>
        {
            try
            {
                fromScreen.SetActive(false);
                rtFrom.anchoredPosition = fromStart;
                cgTo.blocksRaycasts = true;
                cgTo.interactable   = true;
                cgFrom.alpha = 1f;
            }
            finally
            {
                EndTransition();
            }
        });
    }
}
