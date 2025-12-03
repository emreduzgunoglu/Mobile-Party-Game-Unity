using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Colyseus.Schema;

public class GameUIManager : MonoBehaviour
{
    [Header("Screens")]
    public GameObject GiveAnswerScreen;
    public GameObject GameScreen;
    public GameObject VoteScreen;

    [Header("GiveAnswerScreen UI")]
    public TMP_Text       QuestionText;
    public TMP_InputField AnswerInputField;
    public TMP_Text       GiveAnswerRoomNameHeader;

    [Header("GameScreen UI")]
    public Transform  GameContent;           // Scroll Content
    public GameObject UserInGamePrefab;      // children: "Username", "UserAnswer" (fallback: "userinput")
    public TMP_Text   GameScreenRoomNameHeader;

    [Header("VoteScreen UI")]
    public Transform  VoteContent;
    public GameObject UserVotePrefab;        // children: "Username", "VoteCount", "voteUserButton"
    public TMP_Text   VoteScreenRoomNameHeader;

    [Header("Popup (optional)")]
    public UIManager coreUI;                 

    // cache for vote rows
    private readonly Dictionary<string, TMP_Text> voteCountLabelByPlayerId = new();

    public void SetRoomName(string roomName)
    {
        GiveAnswerRoomNameHeader.SetText(roomName);
        GameScreenRoomNameHeader.SetText(roomName);
        VoteScreenRoomNameHeader.SetText(roomName);
    }

    public void ShowGiveAnswerScreen()
    {
        // Yeni tura girerken input reset + aç
        ClearAnswerInput();
        SetAnswerInputInteractable(true);
        //SwitchTo(GiveAnswerScreen);
        coreUI.TransitionCardPush(VoteScreen, GiveAnswerScreen, UIManager.SlideDirection.Left);
    }

    public void BackToGameScreen()
    {
        SwitchTo(GameScreen);
    }

    public void HideAllGameScreens()
    {
        if (GiveAnswerScreen) GiveAnswerScreen.SetActive(false);
        if (GameScreen)       GameScreen.SetActive(false);
        if (VoteScreen)       VoteScreen.SetActive(false);
    }

    public void SetPrompt(string text, bool isHint)
    {
        if (QuestionText != null)
            QuestionText.text = isHint
                ? $"<b>You are the imposter!</b>\n<size=90%>{text}</size>"
                : text;
    }

    public void SetAnswerInputInteractable(bool value)
    {
        if (AnswerInputField != null)
        {
            AnswerInputField.interactable = value;
            if (AnswerInputField.TryGetComponent<CanvasGroup>(out var cg)) cg.alpha = value ? 1f : 0.6f; // hafif görsel feedback
        }
    }

    public string GetTypedAnswer() => (AnswerInputField.text ?? "").Trim();
    public void   ClearAnswerInput() => AnswerInputField.SetTextWithoutNotify("");

    public void ShowGameScreenWithAnswers(MapSchema<AnswerDTO> answers, Func<string,string> resolveName)
    {
        ClearChildren(GameContent);

        if (answers != null && UserInGamePrefab != null && GameContent != null)
        {
            ((ISchemaCollection)answers).ForEach((keyObj, valObj) =>
            {
                var playerId = keyObj as string;
                if (string.IsNullOrEmpty(playerId) || valObj is not AnswerDTO dto) return;

                var go = Instantiate(UserInGamePrefab, GameContent);

                // Username
                TMP_Text username = null;
                var usernameTf = go.transform.Find("Username");
                if (usernameTf) username = usernameTf.GetComponent<TMP_Text>();
                if (username == null) username = go.GetComponentInChildren<TMP_Text>(true);

                // UserAnswer (fallback: "userinput")
                TMP_Text userAnswer = null;
                var answerTf = go.transform.Find("UserAnswer");
                if (answerTf) userAnswer = answerTf.GetComponent<TMP_Text>();
                if (userAnswer == null)
                {
                    var fallbackTf = go.transform.Find("userinput");
                    if (fallbackTf) userAnswer = fallbackTf.GetComponent<TMP_Text>();
                }

                string name = resolveName?.Invoke(playerId) ?? playerId;
                if (username)   username.text   = name;
                if (userAnswer) userAnswer.text = "Answer: " + (dto.text ?? "");
            });
        }
        //SwitchTo(GameScreen);
        coreUI.TransitionCardPush(VoteScreen, GameScreen, UIManager.SlideDirection.Left);
    }

    public void ShowVoteScreenWithList(MapSchema<Player> players, IDictionary<string,int> counts, Action<string> onVote, Func<string,string> resolveName)
    {
        voteCountLabelByPlayerId.Clear();
        ClearChildren(VoteContent);

        if (players != null && UserVotePrefab != null && VoteContent != null)
        {
            ((ISchemaCollection)players).ForEach((keyObj, valObj) =>
            {
                var pid = keyObj as string;
                if (string.IsNullOrEmpty(pid) || valObj is not Player p) return;

                var go = Instantiate(UserVotePrefab, VoteContent);

                var usernameTf  = go.transform.Find("Username");
                var voteCountTf = go.transform.Find("VoteCount");
                var buttonTf    = go.transform.Find("voteUserButton");

                var username  = usernameTf  ? usernameTf.GetComponent<TMP_Text>() : go.GetComponentInChildren<TMP_Text>(true);
                var voteCount = voteCountTf ? voteCountTf.GetComponent<TMP_Text>() : null;
                var btn       = buttonTf    ? buttonTf.GetComponent<Button>()      : go.GetComponentInChildren<Button>(true);

                string name = !string.IsNullOrEmpty(p.name) ? p.name : (resolveName?.Invoke(pid) ?? pid);
                if (username) username.text = name;

                int c = 0; if (counts != null && counts.TryGetValue(pid, out var cc)) c = cc;
                if (voteCount) voteCount.text = c.ToString();

                if (btn != null) btn.onClick.AddListener(() => onVote?.Invoke(pid));

                if (voteCount) voteCountLabelByPlayerId[pid] = voteCount;
            });
        }
        //SwitchTo(VoteScreen);
        coreUI.TransitionCardPush(GameScreen, VoteScreen, UIManager.SlideDirection.Left);
    }

    public void UpdateVoteCounts(IDictionary<string,int> counts)
    {
        if (counts == null) return;
        foreach (var kv in counts)
            if (voteCountLabelByPlayerId.TryGetValue(kv.Key, out var label) && label != null)
                label.text = kv.Value.ToString();
    }

    public void ShowResultPopup(bool win, string imposterName, string topVotedName)
    {
        string header  = win ? "Kazandınız" : "Kaybettiniz";
        string message = win ? $"Imposter: {imposterName}" : $"Imposter {imposterName} idi. En çok oy: {topVotedName}";
        coreUI?.ShowPopup(header, message);
    }

    // ---- helpers ----
    private void SwitchTo(GameObject target)
    {
        if (GiveAnswerScreen) GiveAnswerScreen.SetActive(target == GiveAnswerScreen);
        if (GameScreen)       GameScreen.SetActive(target == GameScreen);
        if (VoteScreen)       VoteScreen.SetActive(target == VoteScreen);
    }

    private void ClearChildren(Transform t)
    {
        if (!t) return;
        for (int i = t.childCount - 1; i >= 0; i--)
            Destroy(t.GetChild(i).gameObject);
    }
}
