[System.Serializable]
public class PachesResponse
{
    public string reply;
    public string conversation_intent = "continue";
    public string memory_summary = "";
    public PachesRetrieval retrieval;
    public string action;
    public string emotion = "calm";
    public string voice_style = "gentle";
    public string gesture = "";
    public string destination = "";
    public float duration = 3.5f;
    public string orchestration = "";
}
[System.Serializable]
public class PachesRetrieval
{
    public PachesQuoteHit[] quotes;
}
[System.Serializable]
public class PachesQuoteHit
{
    public string id, tone, topic, text, source_id;
    public float score;
}
