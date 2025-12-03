using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Colyseus;
using Colyseus.Schema;

public class GameController : MonoBehaviour
{
    [Header("Refs")]
    public GameUIManager ui;

    public ColyseusRoom<MyRoomState> room;
    public string roomDisplayName;

    private string boundRoomId;
    private readonly Dictionary<string, int> liveVoteCounts = new();

    private int _prevPhase = int.MinValue;
    private ushort _lastPromptSeq = 0;   // Faz başına prompt once
    private bool _answeredThisPhase = false;

    // ✨ spectator & timer
    private bool _isSpectator = false;
    private long _serverDeltaMs = 0;   // serverTime - clientNow
    private long _phaseEndsAtMs = 0;
    private Coroutine _countdownCo;

    private static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    // Odayı enjekte
    public void Setup(ColyseusRoom<MyRoomState> r, string displayName)
    {
        room = r;
        roomDisplayName = string.IsNullOrWhiteSpace(displayName) ? ("Room " + r.RoomId) : displayName;

        ui.SetRoomName(roomDisplayName);
        BindRoom(room);
    }

    void Start()
    {
        if (room != null && string.IsNullOrWhiteSpace(boundRoomId))
        {
            if (string.IsNullOrWhiteSpace(roomDisplayName))
                roomDisplayName = "Room " + room.RoomId;

            ui.SetRoomName(roomDisplayName);
            BindRoom(room);
        }
    }

    // === UI Buttons ===
    public void UI_ClickPlay()
    {
        if (room == null)
        {
            ui.coreUI.ShowPopup("Hata", "Oda bağlantısı yok.");
            Debug.LogWarning("Oda bağlantısı yok.");
            return;
        }
        room.Send("play"); // ACK bilgi amaçlı; ekran geçişi state'ten gelir
    }

    public void UI_ClickConfirmAnswer()
    {
        if (_isSpectator) { TryPopup("Seyirci Modu", "Bu tur yalnızca izleyebilirsin."); return; }
        if (_answeredThisPhase) return; // guard

        string a = ui.GetTypedAnswer() ?? "";
        room.Send("submit_answer", new { text = a });

        _answeredThisPhase = true;
        ui.SetAnswerInputInteractable(false);
    }

    public void UI_ClickGoVote()
    {
        if (_isSpectator) { TryPopup("Seyirci Modu", "Bu tur yalnızca izleyebilirsin."); return; }
        room.Send("go_vote");
    }

    public void UI_CastVote(string targetId)
    {
        if (_isSpectator) { TryPopup("Seyirci Modu", "Bu tur yalnızca izleyebilirsin."); return; }
        if (string.IsNullOrEmpty(targetId)) return;
        room.Send("cast_vote", new { targetId });
    }

    private void TryPopup(string title, string msg)
    {
        try { ui.coreUI.ShowPopup(title, msg); } catch { }
    }

    // === Wire events ===
    private void BindRoom(ColyseusRoom<MyRoomState> r)
    {
        if (r == null || boundRoomId == r.RoomId) return;
        boundRoomId = r.RoomId;

        // temiz başlangıç
        _lastPromptSeq = 0;
        _prevPhase     = int.MinValue;
        _answeredThisPhase = false;
        _isSpectator   = false;
        _serverDeltaMs = 0;
        _phaseEndsAtMs = 0;
        if (_countdownCo != null) { StopCoroutine(_countdownCo); _countdownCo = null; }

        liveVoteCounts.Clear();

        // Oy sayıları snapshot yöntemiyle
        WireVoteCounts(r.State);

        // State patch’leri → sadece FAZ GEÇİŞLERİ UI'ı yönetir
        r.OnStateChange += (state, first) =>
        {
            if (state == null) return;

            // HER patch’te voteCounts’ı tazele
            RefreshVoteCounts(state);

            // Faz değişimiyle ekran akışı
            if (_prevPhase == state.phase) return;
            int oldPhase = _prevPhase;
            _prevPhase = state.phase;

            switch (state.phase)
            {
                case 0: // Lobby
                    ui.SetRoomName(roomDisplayName);
                    if (oldPhase != int.MinValue && oldPhase != 0)
                    {
                        ui.HideAllGameScreens();
                        ui.coreUI.BackToRoomScreen();
                    }
                    break;

                case 1: // Answer
                    ui.SetRoomName(roomDisplayName);
                    _answeredThisPhase = false; // yeni tur: yeniden cevaplanabilir
                    break;

                case 2: // Reveal
                    ui.SetRoomName(roomDisplayName);
                    ui.ShowGameScreenWithAnswers(state.revealedAnswers, ResolvePlayerName);
                    break;

                case 3: // Vote
                    ui.SetRoomName(roomDisplayName);
                    ui.ShowVoteScreenWithList(state.players, liveVoteCounts, UI_CastVote, ResolvePlayerName);
                    break;
            }
        };

        // Sonuç popup
        r.OnMessage<object>("result", msgObj =>
        {
            bool win = false;
            string imposterId = "";
            string topVotedId = "";
            if (msgObj is IDictionary<string, object> dict)
            {
                var w = dict.ContainsKey("win") ? dict["win"] : null;
                win = w != null && (w.ToString().Equals("true", StringComparison.OrdinalIgnoreCase) || w.ToString() == "1");
                imposterId = dict.ContainsKey("imposterId") ? dict["imposterId"]?.ToString() : "";
                topVotedId = dict.ContainsKey("topVotedId") ? dict["topVotedId"]?.ToString() : "";
            }
            ui.ShowResultPopup(win, ResolvePlayerName(imposterId), ResolvePlayerName(topVotedId));
        });

        r.OnMessage<object>("play_ack", msgObj =>
        {
            bool ok = false; string reason = ""; int need = 0, have = 0;
            if (msgObj is IDictionary<string, object> d)
            {
                ok = d.ContainsKey("ok") && d["ok"] != null &&
                    (d["ok"].ToString().Equals("true", StringComparison.OrdinalIgnoreCase) ||
                    d["ok"].ToString() == "1" || d["ok"].ToString() == "True");

                if (d.TryGetValue("reason", out var rsn) && rsn != null) reason = rsn.ToString();
                if (d.TryGetValue("need", out var nd) && nd != null) int.TryParse(nd.ToString(), out need);
                if (d.TryGetValue("have", out var hv) && hv != null) int.TryParse(hv.ToString(), out have);
            }

            if (ok)
            {
                ui.coreUI.ShowPopup("Başlıyor", "Oyun birazdan başlayacak...");
            }
            else
            {
                switch (reason)
                {
                    case "only_host": ui.coreUI.ShowPopup("Başlatılamadı", "Sadece oda kurucu başlatabilir."); break;
                    case "not_enough_players": ui.coreUI.ShowPopup("Başlatılamadı", $"Yetersiz oyuncu. Gerekli: {need}, mevcut: {have}."); break;
                    case "not_in_lobby": ui.coreUI.ShowPopup("Başlatılamadı", "Oyun zaten başlamış veya lobby dışında."); break;
                    default: ui.coreUI.ShowPopup("Başlatılamadı", "Oyun başlatılırken bir hata oluştu."); break;
                }
            }
        });

        // SYNC snapshot → sadece zaman/spectator ve SEQ guardlı answer-açılış
        r.OnMessage<object>("sync", msgObj =>
        {
            if (msgObj is IDictionary<string, object> dict)
                ApplySyncDigest(dict);
        });

        // Garanti senkron
        try { r.Send("get_sync"); } catch { }
    }

    private string ResolvePlayerName(string playerId)
    {
        var s = room?.State;
        if (s != null && s.players != null && s.players.ContainsKey(playerId))
        {
            var p = s.players[playerId];
            if (!string.IsNullOrEmpty(p != null ? p.name : null)) return p.name;
        }
        if (string.IsNullOrEmpty(playerId)) return "Unknown";
        return "user_" + playerId.Substring(0, Math.Min(5, playerId.Length));
    }

    private void WireVoteCounts(MyRoomState state)
    {
        RefreshVoteCounts(state);
    }

    private void RefreshVoteCounts(MyRoomState state)
    {
        liveVoteCounts.Clear();
        var map = state?.voteCounts;
        if (map != null)
        {
            ((ISchemaCollection)map).ForEach((kObj, vObj) =>
            {
                var id = kObj as string;
                if (string.IsNullOrEmpty(id)) return;

                if (vObj is VoteCount vc) liveVoteCounts[id] = vc.v;
            });
        }
        ui.UpdateVoteCounts(liveVoteCounts);
    }

    private static int ReadInt(IDictionary<string, object> d, string k, int def = 0)
    {
        if (d != null && d.TryGetValue(k, out var v) && v != null && int.TryParse(v.ToString(), out var i)) return i;
        return def;
    }
    private static long ReadLong(IDictionary<string, object> d, string k, long def = 0)
    {
        if (d != null && d.TryGetValue(k, out var v) && v != null && long.TryParse(v.ToString(), out var l)) return l;
        return def;
    }
    private static bool ReadBool(IDictionary<string, object> d, string k, bool def = false)
    {
        if (d != null && d.TryGetValue(k, out var v) && v != null)
        {
            var s = v.ToString();
            if (bool.TryParse(s, out var b)) return b;
            if (s == "1") return true;
            if (s == "0") return false;
        }
        return def;
    }

    public void ApplySyncDigest(IDictionary<string, object> d)
    {
        if (d == null) return;

        int  phase    = ReadInt(d, "phase", -1);
        int  phaseSeq = ReadInt(d, "phaseSeq", -1);
        long endsAt   = ReadLong(d, "phaseEndsAt", 0);
        bool spectator = ReadBool(d, "spectator", false);
        long serverTime = ReadLong(d, "serverTime", 0);

        // voteCounts (opsiyonel snapshot güncellemesi)
        if (d.TryGetValue("voteCounts", out var vcObj) && vcObj is IDictionary<string, object> vcDict)
        {
            liveVoteCounts.Clear();
            foreach (var kv in vcDict)
                if (kv.Value != null && int.TryParse(kv.Value.ToString(), out var c))
                    liveVoteCounts[kv.Key] = c;

            ui.UpdateVoteCounts(liveVoteCounts);
        }

        // ✨ spectator UI guard
        if (_isSpectator != spectator)
        {
            _isSpectator = spectator;
            TryInvokeUI("SetSpectatorMode", _isSpectator);
            if (_isSpectator) ui.SetAnswerInputInteractable(false);
        }

        // ✨ zaman senkronu ve geri sayım
        if (serverTime > 0) _serverDeltaMs = serverTime - NowMs();
        if (endsAt > 0) _phaseEndsAtMs = endsAt;
        EnsureCountdownLoop();

        // ✨ Answer ekranını SADECE faz başında (seq değiştiyse) aç
        if (phase == 1 && phaseSeq >= 0 && _lastPromptSeq != (ushort)phaseSeq)
        {
            // prompt varsa uygula
            if (d.TryGetValue("prompt", out var pObj) && pObj is IDictionary<string, object> p)
            {
                string text = p.TryGetValue("text", out var t) ? (t != null ? t.ToString() : "") : "";
                bool isImp  = p.TryGetValue("isImposter", out var ii) &&
                              (ii != null) &&
                              (ii.ToString() == "1" || ii.ToString().Equals("true", StringComparison.OrdinalIgnoreCase));

                ui.ClearAnswerInput();
                ui.SetPrompt(text, isImp);
                ui.SetAnswerInputInteractable(!_isSpectator && !_answeredThisPhase);
                ui.ShowGiveAnswerScreen();
            }

            _lastPromptSeq = (ushort)phaseSeq; // faz başı tek sefer
        }

        // ✨ SYNC ACK — garantili teslim
        try { if (phaseSeq >= 0) room.Send("sync_ack", new { seq = phaseSeq }); } catch { }
    }

    private void EnsureCountdownLoop()
    {
        if (_countdownCo == null) _countdownCo = StartCoroutine(CountdownLoop());
    }

    private IEnumerator CountdownLoop()
    {
        var wait = new WaitForSeconds(0.2f);
        while (true)
        {
            if (_phaseEndsAtMs > 0)
            {
                long now = NowMs() + _serverDeltaMs;
                long left = _phaseEndsAtMs - now;
                if (left < 0) left = 0;
                int seconds = Mathf.CeilToInt(left / 1000f);
                TryInvokeUI("SetPhaseCountdown", seconds);
            }
            yield return wait;
        }
    }

    private void TryInvokeUI(string methodName, params object[] args)
    {
        try
        {
            var m = ui.GetType().GetMethod(methodName);
            m?.Invoke(ui, args);
        }
        catch { /* yoksa sessizce geç */ }
    }
}
