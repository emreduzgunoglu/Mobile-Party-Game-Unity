using System;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Colyseus;
using static RoomManager;

public class RoomTemplate : MonoBehaviour
{
    [Header("UI Refs")]
    public TextMeshProUGUI RoomStatus;   // "Maze Runners\n<size=40><color=#888>3 of 8</color></size>"
    public Button JoinGameButton;

    private string _roomId;
    private ColyseusClient _client;
    private Func<string, Task> _joinById;

    public void Setup(RoomDto room,
                      ColyseusClient client,
                      Func<string, Task> joinById)
    {
        _client = client;
        _joinById = joinById;
        _roomId = room.roomId;

        string title = !string.IsNullOrEmpty(room.name)
            ? room.name
            : (!string.IsNullOrEmpty(room.roomId)
                ? $"Room {room.roomId.Substring(0, Math.Min(4, room.roomId.Length))}"
                : "Room");

        if (RoomStatus != null)
        {
            RoomStatus.text = $"{title}\n<size=40><color=#888888>{room.clients} of {room.maxClients}</color></size>";
        }

        if (JoinGameButton != null)
        {
            JoinGameButton.onClick.RemoveAllListeners();
            JoinGameButton.onClick.AddListener(async () =>
            {
                if (_joinById != null && !string.IsNullOrEmpty(_roomId))
                {
                    JoinGameButton.interactable = false;
                    try { await _joinById(_roomId); }
                    finally
                    {
                        if (this != null && gameObject != null) 
                            JoinGameButton.interactable = true;
                    }
                }
            });
        }

    }
}
