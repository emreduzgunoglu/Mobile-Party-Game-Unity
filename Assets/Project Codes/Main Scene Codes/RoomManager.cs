using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using Colyseus;
using Colyseus.Schema;
using Firebase.Auth;
using DG.Tweening;
using UnityEngine.UI;
using System.Globalization;

public class RoomManager : MonoBehaviour
{
    [Header("Colyseus")]
    [SerializeField] private string endpointWss = "wss://de-fra-b1c5e3fe.colyseus.cloud";

    [Header("Room List UI")]
    [Tooltip("RoomListScreen → RoomScrollView → Viewport → Content")]
    public Transform RoomsContent;
    public GameObject RoomTemplatePrefab;

    [Header("Room UI - Players")]
    [Tooltip("RoomScreen → RoomUserScrollView → Viewport → Content")]
    [SerializeField] private Transform RoomUserScrollViewContent;
    [Tooltip("Opsiyonel: UIManager.UserTemplatePrefab boşsa bunu kullan")]
    [SerializeField] private GameObject UserTemplatePrefabOverride;

    [Header("Game")]
    [SerializeField] private GameController gameController;

    [Header("Create Room Controls")]
    [SerializeField] private Button CreateRoomConfirmButton;  // CreateRoomScreen'deki “Create / Confirm” butonu

    public UIManager uiManager;

    private ColyseusClient _client;
    private ColyseusRoom<MyRoomState> _currentRoom;

    private readonly Dictionary<string, RoomDto> _liveRooms = new();
    private readonly Dictionary<string, GameObject> _roomItems = new();
    private readonly Dictionary<string, GameObject> _userItems = new();

    // Reconcile için: UI'da bildiğimiz oyuncular
    private readonly Dictionary<string, string> _knownPlayers = new();

    public async void ListAllRooms()
    {
        await EnsureClient();

        var list = await FetchRoomsViaHttp();
        ApplyDiffToUI(list);
    }

    private void SetCreateRoomUIInteractable(bool enabled)
    {
        if (CreateRoomConfirmButton != null)
            CreateRoomConfirmButton.interactable = enabled;

        if (uiManager != null)
        {
            if (uiManager.RoomNameInputField != null)
                uiManager.RoomNameInputField.interactable = enabled;

            if (uiManager.NOPDropdown != null)
                uiManager.NOPDropdown.interactable = enabled;
        }
    }

    public async void CreateRoomAndJoin()
    {
        SetCreateRoomUIInteractable(false);

        try
        {
            await EnsureClient();

            string roomName = uiManager.RoomNameInputField.text;
            roomName = ToTitleCaseTr(roomName);

            if (string.IsNullOrEmpty(roomName))
            {
                Debug.LogWarning("Oda adı boş olamaz.");
                uiManager.ShowPopup("Oda oluşturulamadı", "Oda adı boş olamaz.");
                return; // finally UI’yı geri açacak
            }

            int maxClients = 8;
            if (uiManager != null && uiManager.NOPDropdown != null)
            {
                maxClients = uiManager.NOPDropdown.value + 3;
            }

            string token;
            try
            {
                token = await GetFirebaseTokenRequired();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Create] Auth gerekli: " + ex.Message);
                uiManager?.ShowPopup("Giriş gerekli", "Oda oluşturmak için giriş yapmalısın.");
                return; // finally UI’yı geri açacak
            }

            var roomOptions = new Dictionary<string, object>
            {
                ["roomName"] = roomName,
                ["maxClients"] = maxClients,
                ["firebaseToken"] = token
            };

            try
            {
                _currentRoom = await _client.Create<MyRoomState>("quick", roomOptions);
                Debug.Log($"[Create] quick oda oluşturuldu ve join edildi. id={_currentRoom.RoomId} name={roomName} max={maxClients}");

                HookRoomEvents(_currentRoom);
                string displayNameForGame = roomName;
                gameController.Setup(_currentRoom, displayNameForGame);

                if (uiManager != null)
                {
                    uiManager.JoinRoom();
                    uiManager.RoomNameText.SetText(roomName);
                    uiManager.RoomIdText.SetText("Room ID: " + _currentRoom.RoomId);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Create] Oda oluşturma/katılma başarısız: " + ex.Message);
                uiManager?.ShowPopup("Oda oluşturulamadı", ex.Message);
            }
        }
        finally
        {
            // Başarılı/hatalı her durumda UI’yı geri aç
            SetCreateRoomUIInteractable(true);
        }
    }

    private async Task JoinById(string roomId)
    {
        await EnsureClient();

        string token;
        try { token = await GetFirebaseTokenRequired(); }
        catch (Exception ex)
        {
            Debug.LogWarning("[Join] Auth gerekli: " + ex.Message);
            uiManager.ShowPopup("Giriş gerekli", "Odaya katılmak için giriş yapmalısın.");
            return;
        }

        var joinOpts = new Dictionary<string, object> { ["firebaseToken"] = token };

        try
        {
            _currentRoom = await _client.JoinById<MyRoomState>(roomId, joinOpts);
            Debug.Log($"[Join] quick oda join OK. id={roomId}");

            HookRoomEvents(_currentRoom);

            // Oda adı (varsa /rooms listesinden), yoksa Room XXXX
            string displayNameForGame =
                (_liveRooms.TryGetValue(roomId, out var dto) && !string.IsNullOrEmpty(dto?.name))
                    ? dto.name
                    : ("Room " + roomId.Substring(0, Math.Min(4, roomId.Length)));

            gameController.Setup(_currentRoom, displayNameForGame);

            uiManager.JoinRoomById(); // sadece butona basan tarafta çalışır
            uiManager.RoomNameText.SetText(displayNameForGame);
            uiManager.RoomIdText.SetText("Room ID: " + _currentRoom.RoomId);

        }
        catch (Exception ex)
        {
            Debug.LogWarning("[Join] JoinById başarısız: " + ex.Message);
            uiManager.ShowPopup("Odaya katılamadın", ex.Message);
            ListAllRooms();
        }
    }

    private async Task<string> GetFirebaseTokenRequired()
    {
        var user = (FirebaseAuth.DefaultInstance?.CurrentUser) ?? throw new Exception("not_signed_in");
        var token = await user.TokenAsync(true);
        if (string.IsNullOrEmpty(token)) throw new Exception("token_empty");
        return token;
    }

    public async void QuitRoomPress()
    {
        if (_currentRoom == null)
        {
            Debug.Log("[Quit] Çıkılacak aktif bir oda yok.");
            return;
        }

        var room = _currentRoom;
        var roomId = room.RoomId;
        _currentRoom = null;

        try { await room.Leave(true); Debug.Log($"[Quit] Odadan çıkıldı. id={roomId}"); }
        catch (Exception ex)
        {
            Debug.LogWarning($"[Quit] Leave sırasında hata: {ex.Message}. Zorla ayrılmayı deneyeceğim...");
            try { await room.Leave(false); } catch { }
        }

        // UI & callback temizliği
        ClearUsersUI();
        _knownPlayers.Clear();

        try
        {
            if (uiManager != null && uiManager.RoomListScreen != null)
            {
                uiManager.QuitRoom();
                ListAllRooms();
            }
        }
        catch { }
    }

    private void HookRoomEvents(ColyseusRoom<MyRoomState> room)
    {
        room.OnStateChange += (state, isFirst) =>
        {
            ReconcilePlayersUI(state);
            int playersCount = state?.players?.Count ?? 0;
            Debug.Log($"[State] patch (first={isFirst}) players={playersCount}");
        };
    }

    // ----------- ODA İÇİ KULLANICI LİSTESİ UI -----------
    private void ReconcilePlayersUI(MyRoomState state)
    {
        if (state?.players == null) return;

        var currentKeys = new HashSet<string>();

        // MapSchema<T> IEnumerable değildir; ISchemaCollection.ForEach ile gezilir
        ((ISchemaCollection)state.players).ForEach((keyObj, valueObj) =>
        {
            var id = keyObj as string;
            if (string.IsNullOrEmpty(id) || valueObj is not Player p) return;

            currentKeys.Add(id);

            var newName = p.name ?? "Player";
            if (!_knownPlayers.TryGetValue(id, out var oldName))
            {
                AddPlayerItem(id, newName);
                _knownPlayers[id] = newName;
            }
            else if (oldName != newName)
            {
                UpdatePlayerItem(id, newName);
                _knownPlayers[id] = newName;
            }
        });

        // çıkmış olanlar
        foreach (var id in _knownPlayers.Keys.ToList())
        {
            if (!currentKeys.Contains(id))
            {
                RemovePlayerItem(id);
                _knownPlayers.Remove(id);
            }
        }
    }

    private void AddPlayerItem(string sessionId, string name)
    {
        if (RoomUserScrollViewContent == null)
        {
            Debug.LogWarning("[UsersUI] RoomUserScrollViewContent atanmadı (RoomScreen → RoomUserScrollView → Viewport → Content).");
            return;
        }
        if (_userItems.ContainsKey(sessionId)) return;

        var prefab = UserTemplatePrefabOverride != null
            ? UserTemplatePrefabOverride
            : (uiManager != null ? uiManager.UserTemplatePrefab : null);

        if (prefab == null)
        {
            Debug.LogWarning("[UsersUI] UserTemplate prefab atanmadı (UserTemplatePrefabOverride ya da UIManager.UserTemplatePrefab).");
            return;
        }

        var go = Instantiate(prefab, RoomUserScrollViewContent);

        if (!go.transform.Find("UserName").TryGetComponent<TMP_Text>(out var label))
            label = go.GetComponentInChildren<TMP_Text>();
        if (label != null) label.text = name;

        _userItems[sessionId] = go;

        AnimateAppear(go);
    }

    private void RemovePlayerItem(string sessionId)
    {
        if (_userItems.TryGetValue(sessionId, out var go) && go != null)
        {
            AnimateDisappearAndDestroy(go, () =>
            {
                _userItems.Remove(sessionId);
            });
        }
        else
        {
            _userItems.Remove(sessionId);
        }
    }

    private void AnimateAndDestroyUserItem(GameObject go, string sessionId)
    {
        // Transform & tween guard
        if (go == null)
        {
            _userItems.Remove(sessionId);
            return;
        }

        var t = go.transform as RectTransform;
        if (t == null)
        {
            Destroy(go);
            _userItems.Remove(sessionId);
            return;
        }

        // Aynı objeye bağlı önceki animasyonları durdur
        t.DOKill(true);

        if (!go.TryGetComponent<CanvasGroup>(out var cg)) cg = go.AddComponent<CanvasGroup>();

        cg.interactable = false;
        cg.blocksRaycasts = false;

        // Küçülerek yok olma + fade out
        // küçük bir yumuşatma: önce hafif 0.95'e, sonra 0'a
        var seq = DOTween.Sequence();
        seq.Append(t.DOScale(0.95f, 0.08f).SetEase(Ease.InOutSine));
        seq.Append(
            t.DOScale(0.0f, 0.18f).SetEase(Ease.InBack) // InBack: hoş bir içe çekilme etkisi
        );
        seq.Join(cg.DOFade(0f, 0.18f));                 // aynı anda fade out

        seq.OnComplete(() =>
        {
            if (go != null) Destroy(go);
            _userItems.Remove(sessionId);
        });
    }

    private void UpdatePlayerItem(string sessionId, string name)
    {
        if (_userItems.TryGetValue(sessionId, out var go) && go != null)
        {
            var label = go.transform.Find("UserName")?.GetComponent<TMP_Text>()
                        ?? go.GetComponentInChildren<TMP_Text>();
            if (label != null) label.text = name;
        }
    }

    private void ClearUsersUI()
    {
        foreach (var go in _userItems.Values)
            if (go != null) Destroy(go);
        _userItems.Clear();
    }

    private void ApplyDiffToUI(List<RoomDto> newList)
    {
        if (newList == null) newList = new List<RoomDto>();

        foreach (var dto in newList)
        {
            _liveRooms[dto.roomId] = dto;

            if (!_roomItems.TryGetValue(dto.roomId, out var go) || go == null)
            {
                go = Instantiate(RoomTemplatePrefab, RoomsContent);
                _roomItems[dto.roomId] = go;

                AnimateAppear(go);
            }

            if (go.TryGetComponent<RoomTemplate>(out var tpl))
            {
                tpl.Setup(dto, _client, JoinById);
            }
        }

        var toRemove = new List<KeyValuePair<string, GameObject>>();  

        foreach (var kv in _roomItems)
        {
            bool exists = newList.Any(r => r.roomId == kv.Key);
            if (!exists)
            {
                toRemove.Add(new KeyValuePair<string, GameObject>(kv.Key, kv.Value)); 
                _liveRooms.Remove(kv.Key);
            }
        }

        // Animasyonla kaldır ve sözlük temizliği
        foreach (var pair in toRemove)  
        {
            var id = pair.Key;          
            var go = pair.Value;

            AnimateDisappearAndDestroy(go, () =>
            {
                _roomItems.Remove(id);
            });
        }

    }

    [Serializable]
    public class RoomDto
    {
        public string roomId;
        public string name;
        public int clients;
        public int maxClients;
        public Dictionary<string, object> metadata;
    }
    [Serializable] public class RoomListWrapper { public RoomDto[] items; }

    private string WrapArrayForJsonUtility(string rawJsonArray)
    {
        if (!string.IsNullOrEmpty(rawJsonArray) && rawJsonArray.TrimStart().StartsWith("["))
            return $"{{\"items\":{rawJsonArray}}}";
        return rawJsonArray;
    }

    private async Task<List<RoomDto>> FetchRoomsViaHttp()
    {
        try
        {
            string json = await _client.Http.Get("/rooms");
            string wrapped = WrapArrayForJsonUtility(json);
            var list = JsonUtility.FromJson<RoomListWrapper>(wrapped);

            var items = (list != null && list.items != null) ? list.items.ToList() : new List<RoomDto>();
            int count = items.Count;
            if (count > 0)
            {
                int fullCount = items.Count(r => r.maxClients > 0 && r.clients >= r.maxClients);
                Debug.Log($"[HTTP] Rooms listesi boş değil (dolu). Toplam: {count}, Tam dolu oda: {fullCount}");
            }
            else
            {
                Debug.Log("[HTTP] Şu an listede oda yok (boş).");
            }
            return items;
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[HTTP] /rooms çekilemedi: " + ex.Message);
            return new List<RoomDto>();
        }
    }

    private async Task EnsureClient()
    {
        if (_client != null) return;
        _client = new ColyseusClient(endpointWss);
        Debug.Log("Client: " + _client);
        await Task.Yield();
    }

    private static CanvasGroup EnsureCanvasGroup(GameObject go)
    {
        if (!go.TryGetComponent<CanvasGroup>(out var cg)) cg = go.AddComponent<CanvasGroup>();
        return cg;
    }

    private void AnimateAppear(GameObject go)
    {
        if (go == null) return;

        var t = go.transform as RectTransform;
        if (t == null) return;

        // Çakışan tween'leri öldür
        t.DOKill(complete: false);

        var cg = EnsureCanvasGroup(go);

        // Başlangıç durumu
        t.localScale = Vector3.zero;
        cg.alpha = 0f;
        cg.interactable = false;
        cg.blocksRaycasts = false;

        // Giriş sekansı
        var seq = DOTween.Sequence();
        seq.Append(t.DOScale(0.95f, 0.18f).SetEase(Ease.OutBack));
        seq.Join(cg.DOFade(1f, 0.18f));
        seq.Append(t.DOScale(1.00f, 0.08f).SetEase(Ease.InOutSine));
        seq.OnComplete(() =>
        {
            cg.interactable = true;
            cg.blocksRaycasts = true;
        });
    }

    // 1.00 → 0.95 (0.08, InOutSine) → 0.00 (0.18, InBack) + eş zamanlı fade-out (1 → 0)
    // bitince GameObject'i yok eder; opsiyonel callback ile dictionary temizliği yapabilirsin
    private void AnimateDisappearAndDestroy(GameObject go, Action onAfterDestroy = null)
    {
        if (go == null) { onAfterDestroy?.Invoke(); return; }

        var t = go.transform as RectTransform;
        if (t == null) { Destroy(go); onAfterDestroy?.Invoke(); return; }

        t.DOKill(complete: false);
        var cg = EnsureCanvasGroup(go);

        // Etkileşimi kapat
        cg.interactable = false;
        cg.blocksRaycasts = false;

        var seq = DOTween.Sequence();
        seq.Append(t.DOScale(0.95f, 0.08f).SetEase(Ease.InOutSine));
        seq.Append(t.DOScale(0.0f, 0.18f).SetEase(Ease.InBack));
        seq.Join(cg.DOFade(0f, 0.18f));
        seq.OnComplete(() =>
        {
            if (go != null) Destroy(go);
            onAfterDestroy?.Invoke();
        });
    }

    private static string ToTitleCaseTr(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;

        var culture = new CultureInfo("tr-TR");             // Türkçe kuralları
        var ti = culture.TextInfo;

        // Birden fazla boşluğu teke indir, baş/son boşlukları kırp
        var parts = input.Trim()
                         .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

        for (int i = 0; i < parts.Length; i++)
        {
            var w = parts[i];
            if (w.Length == 1)
            {
                parts[i] = ti.ToUpper(w);
            }
            else
            {
                // İlk harf büyük, kalanlar küçük (Türkçe'ye göre)
                var first = ti.ToUpper(w.Substring(0, 1));
                var rest = ti.ToLower(w.Substring(1));
                parts[i] = first + rest;
            }
        }

        return string.Join(" ", parts);
    }

    void OnApplicationFocus(bool hasFocus)
    {
        if (hasFocus && _currentRoom != null)
        {
            try { _currentRoom.Send("get_sync"); } catch { }
        }
    }

    void OnApplicationPause(bool paused)
    {
        if (!paused && _currentRoom != null)
        {
            try { _currentRoom.Send("get_sync"); } catch { }
        }
    }

}
