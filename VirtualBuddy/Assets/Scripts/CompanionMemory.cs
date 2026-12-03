using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

[Serializable]
public class CompanionPersonality
{
    [Range(0, 1)] public float warmth = 0.8f;
    [Range(0, 1)] public float energy = 0.6f;
    [Range(0, 1)] public float curiosity = 0.7f;
}
[Serializable]
public class CompanionTurnMemory
{
    public string id;
    public string createdUtc;
    public string recordedLocalDate;
    public int sentenceIndexVersion;
    public string userOriginal;
    public string aiSummary;
    public List<CompanionSentenceBlock> sentenceBlocks = new List<CompanionSentenceBlock>();
}
[Serializable]
public class CompanionSentenceBlock
{
    public string id, parentId, source, text, eventLocalDate, modality;
}
[Serializable]
public class CompanionMemoryHit
{
    public float score;
    public string matchType;
    public CompanionSentenceBlock child;
    public CompanionTurnMemory parent;
}
[Serializable]
public class CompanionMemoryData
{
    public int version = 1;
    public string nickname = "";
    public string notes = "";
    public CompanionPersonality personality = new CompanionPersonality();
    public string emotion = "calm";
    public float valence = 0.2f;
    public float arousal = 0.4f;
    public float affinity = 0.3f;
    public int interactions;
    public long updatedUtcTicks = DateTime.UtcNow.Ticks;
    public long emotionChangedUtcTicks = DateTime.UtcNow.Ticks;
    public List<GPTClient.Message> messages = new List<GPTClient.Message>();
    public List<CompanionTurnMemory> turnMemories = new List<CompanionTurnMemory>();
}

// One local store shared by every scene. Only explicit user notes become pinned memory.
public sealed class CompanionMemory
{
    private static CompanionMemory current;
    public static CompanionMemory Current => current ?? (current = new CompanionMemory(Path.Combine(Application.persistentDataPath, "companion-memory.json")));
    public CompanionMemoryData Data { get; private set; }
    public string StorageError { get; private set; } = "";
    private readonly string path;
#if UNITY_EDITOR
    public static void UseValidationStore(string isolatedPath) { current = new CompanionMemory(isolatedPath); }
#endif
    public CompanionMemory(string path)
    {
        this.path = path;
        Data = Read(path) ?? Read(path + ".bak") ?? new CompanionMemoryData();
        Normalize(); RecoverEmotion(DateTime.UtcNow);
    }
    private CompanionMemoryData Read(string candidate)
    {
        if (!File.Exists(candidate)) return null;
        try
        {
            var parsed = JsonUtility.FromJson<CompanionMemoryData>(File.ReadAllText(candidate));
            if (parsed == null || parsed.version != 1) throw new InvalidDataException("Unsupported companion memory format.");
            return parsed;
        }
        catch (Exception ex)
        { StorageError = "Memory load failed; backup/default state used: " + ex.GetType().Name; return null; }
    }
    private static string Limit(string value, int count) => string.IsNullOrEmpty(value) ? "" : value.Substring(0, Math.Min(value.Length, count));
    private static float Unit(float value, float fallback)
    { return float.IsNaN(value) || float.IsInfinity(value) ? fallback : Mathf.Clamp01(value); }
    private void Normalize()
    {
        if (Data.personality == null) Data.personality = new CompanionPersonality();
        Data.personality.warmth = Unit(Data.personality.warmth, 0.8f);
        Data.personality.energy = Unit(Data.personality.energy, 0.6f);
        Data.personality.curiosity = Unit(Data.personality.curiosity, 0.7f);
        Data.valence = float.IsNaN(Data.valence) || float.IsInfinity(Data.valence) ? 0.2f : Mathf.Clamp(Data.valence, -1, 1);
        Data.arousal = Unit(Data.arousal, 0.4f); Data.affinity = Unit(Data.affinity, 0.3f);
        Data.emotion = ValidateEmotion(Data.emotion);
        Data.nickname = Limit(Data.nickname, 40); Data.notes = Limit(Data.notes, 2000);
        Data.interactions = Math.Max(0, Data.interactions);
        if (Data.messages == null) Data.messages = new List<GPTClient.Message>();
        if (Data.turnMemories == null) Data.turnMemories = new List<CompanionTurnMemory>();
        Data.turnMemories.RemoveAll(row => row == null || string.IsNullOrWhiteSpace(row.userOriginal));
        foreach (var row in Data.turnMemories)
            if (row.sentenceBlocks == null || row.sentenceBlocks.Count == 0 || row.sentenceIndexVersion != 2) SplitMemory(row);
        // Persist complete user/assistant pairs only, never executable/system instructions from disk.
        var clean = new List<GPTClient.Message>();
        for (int i = 0; i + 1 < Data.messages.Count; i += 2)
        {
            var user = Data.messages[i]; var assistant = Data.messages[i + 1];
            if (user == null || assistant == null || user.role != "user" || assistant.role != "assistant" ||
                string.IsNullOrWhiteSpace(user.content) || string.IsNullOrWhiteSpace(assistant.content)) continue;
            clean.Add(new GPTClient.Message("user", Limit(user.content, 4000)));
            clean.Add(new GPTClient.Message("assistant", Limit(assistant.content, 5000)));
        }
        Data.messages = clean;
        while (Data.messages.Count > 24) Data.messages.RemoveRange(0, 2);
    }
    public static string ValidateEmotion(string emotion)
    {
        switch (emotion) { case "happy": case "curious": case "calm": case "sad": case "angry": case "shy": case "affectionate": return emotion; default: return "calm"; }
    }
    public void RecoverEmotion(DateTime utcNow)
    {
        long ticks = Data.updatedUtcTicks;
        if (ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks) ticks = utcNow.Ticks;
        double minutes = Math.Max(0, Math.Min(1440, (utcNow.Ticks - ticks) / (double)TimeSpan.TicksPerMinute));
        float retained = (float)Math.Exp(-minutes / 30.0);
        Data.valence = Mathf.Lerp(0.2f, Data.valence, retained);
        Data.arousal = Mathf.Lerp(0.3f + Data.personality.energy * 0.2f, Data.arousal, retained);
        long emotionTicks = Data.emotionChangedUtcTicks;
        if (emotionTicks < DateTime.MinValue.Ticks || emotionTicks > utcNow.Ticks) emotionTicks = utcNow.Ticks;
        if ((utcNow.Ticks - emotionTicks) / (double)TimeSpan.TicksPerMinute > 20) Data.emotion = "calm";
        Data.updatedUtcTicks = utcNow.Ticks;
    }
    public void RecordTurn(string user, string replyJson, string emotion, string summary = "")
    {
        RecoverEmotion(DateTime.UtcNow);
        Data.messages.Add(new GPTClient.Message("user", Limit(user, 4000)));
        Data.messages.Add(new GPTClient.Message("assistant", Limit(replyJson, 5000)));
        // Keep the accepted input verbatim; the recent-message window may trim independently.
        Data.turnMemories.Add(new CompanionTurnMemory { id = Guid.NewGuid().ToString("N"),
            createdUtc = DateTime.UtcNow.ToString("o"), recordedLocalDate = DateTime.Now.ToString("yyyy-MM-dd"),
            userOriginal = user, aiSummary = Limit(summary, 600) });
        ApplyEmotion(emotion);
        Data.interactions++; Data.affinity = Mathf.Min(1, Data.affinity + 0.002f);
        Normalize(); Save();
    }
    public void RecordInteraction(bool playing)
    {
        RecoverEmotion(DateTime.UtcNow);
        ApplyEmotion(playing ? "happy" : "calm");
        Data.affinity = Mathf.Min(1, Data.affinity + 0.01f);
        Data.interactions++; Save();
    }
    private void ApplyEmotion(string emotion)
    {
        Data.emotion = ValidateEmotion(emotion);
        Data.emotionChangedUtcTicks = DateTime.UtcNow.Ticks;
        float target = Data.emotion == "sad" || Data.emotion == "angry" ? -0.4f :
            Data.emotion == "happy" || Data.emotion == "affectionate" ? 0.8f : Data.emotion == "curious" ? 0.5f : 0.2f;
        Data.valence = Mathf.Lerp(Data.valence, target, 0.3f);
        Data.arousal = Mathf.Lerp(Data.arousal, Data.emotion == "happy" || Data.emotion == "curious" ? 0.7f : 0.3f, 0.3f);
        Data.updatedUtcTicks = DateTime.UtcNow.Ticks;
    }
    public List<GPTClient.Message> RecentMessages(int turns)
    {
        int count = Math.Min(Data.messages.Count, Mathf.Clamp(turns, 1, 12) * 2);
        return Data.messages.GetRange(Data.messages.Count - count, count);
    }
    public string PromptContext()
    {
        RecoverEmotion(DateTime.UtcNow);
        return JsonUtility.ToJson(new Context { nickname = Data.nickname, user_notes = Data.notes,
            warmth = Data.personality.warmth, energy = Data.personality.energy, curiosity = Data.personality.curiosity,
            emotion = Data.emotion, valence = Data.valence, arousal = Data.arousal, affinity = Data.affinity });
    }
    public static void SplitMemory(CompanionTurnMemory row)
    {
        row.sentenceBlocks = new List<CompanionSentenceBlock>();
        row.sentenceIndexVersion = 2;
        if (!DateTime.TryParse(row.recordedLocalDate, out DateTime recorded))
        {
            recorded = DateTimeOffset.TryParse(row.createdUtc, out var utc) ? utc.LocalDateTime.Date : DateTime.Today;
            row.recordedLocalDate = recorded.ToString("yyyy-MM-dd");
        }
        foreach (var source in new[] { "userOriginal", "aiSummary" })
        {
            string content = source == "userOriginal" ? row.userOriginal : row.aiSummary;
            string inheritedDate = "";
            // Punctuation stays in each child; the parent always retains the exact original.
            foreach (Match match in Regex.Matches(content ?? "", @"[^。！？!?；;\r\n]+[。！？!?；;]*"))
            {
                string text = match.Value.Trim();
                if (text.Length == 0) continue;
                string explicitDate = ResolveMemoryDate(text, recorded);
                if (explicitDate.Length > 0) inheritedDate = explicitDate;
                string modality = Regex.IsMatch(text, "如果|假如|假设|梦见|做梦|开玩笑") ? "hypothetical" :
                    Regex.IsMatch(text, "打算|计划|准备|想要|想吃|想去|明天|后天") ? "planned" :
                    Regex.IsMatch(text, "什么|吗[？?。！!]*$|[？?]") ? "question" :
                    Regex.IsMatch(text, "没吃|没喝|没有|没去|没做|并未|不是") ? "negated" : "stated";
                bool activity = Regex.IsMatch(text, "吃|喝|买|去了|去过|看了|玩了|见了|做了|跑了|散步|上班|考试|运动|睡了");
                string eventDate = activity ? inheritedDate : "";
                if (activity && eventDate.Length == 0 && Regex.IsMatch(text, "了|过")) eventDate = recorded.ToString("yyyy-MM-dd");
                row.sentenceBlocks.Add(new CompanionSentenceBlock { id = row.id + ":" + row.sentenceBlocks.Count,
                    parentId = row.id, source = source, text = text, eventLocalDate = eventDate, modality = modality });
            }
        }
    }
    public static string ResolveMemoryDate(string text, DateTime referenceLocalDate)
    {
        var absolute = Regex.Match(text ?? "", @"(\d{4})[-年/](\d{1,2})[-月/](\d{1,2})日?");
        if (absolute.Success && DateTime.TryParse(absolute.Groups[1].Value + "-" + absolute.Groups[2].Value + "-" + absolute.Groups[3].Value, out var date))
            return date.ToString("yyyy-MM-dd");
        string[] words = { "大前天", "前天", "昨天", "昨日", "今天", "今日", "明天", "后天" };
        int[] offsets = { -3, -2, -1, -1, 0, 0, 1, 2 };
        for (int i = 0; i < words.Length; i++) if ((text ?? "").Contains(words[i])) return referenceLocalDate.Date.AddDays(offsets[i]).ToString("yyyy-MM-dd");
        return "";
    }
    private static HashSet<string> RecallTerms(string text)
    {
        text = (text ?? "").ToLowerInvariant();
        // Remove common conversational scaffolding so it cannot alone recall personal facts.
        foreach (string filler in new[] { "你还记得", "还记得", "能不能", "可不可以", "我喜欢", "我想", "请问", "告诉我", "什么", "怎么", "一下", "那个", "这个" })
            text = text.Replace(filler, " ");
        var terms = new HashSet<string>();
        foreach (Match match in Regex.Matches(text, @"[a-z0-9]+|[\u4e00-\u9fff]+"))
        {
            string part = match.Value;
            if (part[0] <= 127) { terms.Add(part); continue; }
            for (int i = 0; i + 1 < part.Length; i++) terms.Add(part.Substring(i, 2));
        }
        return terms;
    }
    public static float RecallScore(string query, string sentence)
    {
        var q = RecallTerms(query); var d = RecallTerms(sentence);
        if (q.Count == 0 || d.Count == 0) return 0;
        int overlap = q.Count(term => d.Contains(term));
        if (overlap == 0) return 0;
        // Normalized lexical score, NOT embedding cosine similarity or a probability.
        return 0.6f * overlap / q.Count + 0.4f * (2f * overlap / (q.Count + d.Count));
    }
    public List<CompanionMemoryHit> FindTurnMemories(string input, float threshold, DateTime? referenceLocalDate = null)
    {
        if (float.IsNaN(threshold) || float.IsInfinity(threshold)) threshold = 0.45f;
        threshold = Mathf.Clamp(threshold, 0.05f, 1f);
        var hits = new List<CompanionMemoryHit>();
        string targetDate = ResolveMemoryDate(input, referenceLocalDate ?? DateTime.Today);
        bool broadActivity = Regex.IsMatch(input ?? "", "干了什么|做了什么|做过什么|干过什么|发生了什么|干嘛了|干什么了");
        bool foodActivity = Regex.IsMatch(input ?? "", "吃了什么|吃过什么|吃的什么");
        foreach (var row in Data.turnMemories)
        {
            var eligible = row.sentenceBlocks.AsEnumerable();
            if (targetDate.Length > 0)
                eligible = eligible.Where(child => child.source == "userOriginal" && child.eventLocalDate == targetDate &&
                    child.modality != "hypothetical" && child.modality != "question" &&
                    (child.modality != "planned" || Regex.IsMatch(input ?? "", "打算|计划|准备")));
            var best = eligible.Select(child => new CompanionMemoryHit {
                parent = row, child = child, matchType = targetDate.Length > 0 && (broadActivity || (foodActivity && child.text.Contains("吃"))) ? "date_activity" : "lexical",
                score = targetDate.Length > 0 && (broadActivity || (foodActivity && child.text.Contains("吃"))) ?
                    1f : RecallScore(input, child.text) })
                .OrderByDescending(hit => hit.score).FirstOrDefault();
            if (best != null && best.score >= threshold) hits.Add(best);
        }
        return hits.OrderByDescending(hit => hit.score).ThenByDescending(hit => hit.parent.createdUtc).Take(3).ToList();
    }
    public string TurnMemoryContext(string input)
    {
        return JsonUtility.ToJson(new TurnContext { referenceLocalDate = DateTime.Today.ToString("yyyy-MM-dd"),
            matches = FindTurnMemories(input, CompanionSettings.Current.memoryRecallThreshold) });
    }
    [Serializable] private class TurnContext { public string referenceLocalDate; public List<CompanionMemoryHit> matches = new List<CompanionMemoryHit>(); }
    [Serializable] private class Context
    {
        public string nickname, user_notes, emotion;
        public float warmth, energy, curiosity, valence, arousal, affinity;
    }
    public bool Save()
    {
        Normalize();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonUtility.ToJson(Data, true));
            if (File.Exists(path)) File.Replace(temporary, path, path + ".bak");
            else File.Move(temporary, path);
            StorageError = ""; return true;
        }
        catch (Exception ex) { StorageError = "Memory save failed: " + ex.GetType().Name; Debug.LogWarning(StorageError); return false; }
    }
    private void SaveClearedState()
    {
        if (!Save()) return;
        // A clear/reset must sanitize the recovery copy too, otherwise old personal data
        // could reappear after a later primary-file failure.
        try { File.Copy(path, path + ".bak", true); }
        catch (Exception ex) { StorageError = "Memory cleared, but backup cleanup failed: " + ex.GetType().Name; Debug.LogWarning(StorageError); }
    }
    public void ClearHistory() { Data.messages.Clear(); SaveClearedState(); }
    public void ClearTurnMemories() { Data.turnMemories.Clear(); Data.messages.Clear(); SaveClearedState(); }
    public void ResetAll() { Data = new CompanionMemoryData(); SaveClearedState(); }
}
