using Colyseus.Schema;

public class Player : Schema
{
    [Type(0, "string")]  public string id = "";
    [Type(1, "string")]  public string name = "";
    [Type(2, "boolean")] public bool   connected = true;
}

public class AnswerDTO : Schema
{
    [Type(0, "string")] public string playerId = "";
    [Type(1, "string")] public string text = "";
}

public class PrivatePrompt : Schema
{
    [Type(0, "string")]  public string  promptText = "";
    [Type(1, "boolean")] public bool    isImposter = false;
}

// **Yeni**: voteCounts için Schema nesnesi (primitive map yerine)
public class VoteCount : Schema
{
    [Type(0, "uint8")] public byte v = 0;
}

public class MyRoomState : Schema
{
    // 0
    [Type(0, "map", typeof(MapSchema<Player>))]
    public MapSchema<Player> players = new();

    // 1..4
    [Type(1, "uint8")]  public byte   phase = 0;        // 0:Lobby,1:Answer,2:Reveal,3:Vote
    [Type(2, "uint8")]  public byte   round = 0;
    [Type(3, "uint16")] public ushort phaseSeq = 0;
    [Type(4, "int64")]  public long   phaseEndsAt = 0;  // ms

    // 5
    [Type(5, "map", typeof(MapSchema<AnswerDTO>))]
    public MapSchema<AnswerDTO> revealedAnswers = new();

    // 6  (primitive yerine VoteCount)
    [Type(6, "map", typeof(MapSchema<VoteCount>))]
    public MapSchema<VoteCount> voteCounts = new();

    // 7
    [Type(7, "map", typeof(MapSchema<PrivatePrompt>))]
    public MapSchema<PrivatePrompt> privates = new();
}
