using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class CompanionValidation
{
    private static double playStarted;
    private static bool checkedPlay;
    private static string runtimeException;
    private static int playPhase;

    public static void RunPlayMode()
    {
        Run();
        EditorSceneManager.OpenScene("Assets/Scenes/GameStart.unity");
        SessionState.SetBool("CompanionPlayValidation", true);
        EditorApplication.isPlaying = true;
    }

    [InitializeOnLoadMethod]
    private static void ResumePlayValidation()
    {
        if (!SessionState.GetBool("CompanionPlayValidation", false)) return;
        CompanionMemory.UseValidationStore(Path.GetFullPath(Path.Combine(Application.dataPath,
            "../Library/CompanionValidation/play-" + Guid.NewGuid().ToString("N") + ".json")));
        CompanionSettings.Current.desktopMode = true;
        playStarted = EditorApplication.timeSinceStartup;
        checkedPlay = false;
        playPhase = 0;
        runtimeException = null;
        Application.logMessageReceived += CaptureException;
        EditorApplication.update += CheckPlayMode;
    }

    private static void CaptureException(string message, string stack, LogType type)
    {
        if (type == LogType.Exception) runtimeException = message;
    }

    private static void CheckPlayMode()
    {
        if (checkedPlay || !EditorApplication.isPlaying) return;
        double elapsed = EditorApplication.timeSinceStartup - playStarted;
        if (playPhase < 2)
        {
            if (elapsed < 3) return;
            try
            {
                Require(!CompanionRuntime.IsDesktopMode, "Intro room keeps VR input until F5");
                if (playPhase == 0) UnityEngine.SceneManagement.SceneManager.LoadScene("MenuRoom");
                else
                {
                    Require(!CompanionRuntime.IsDesktopMode, "Initial rooms preserve VR until F5 selection");
                    CompanionRuntime.Instance.SelectDesktopAndEnterRoom();
                }
                playPhase++; playStarted = EditorApplication.timeSinceStartup;
            }
            catch (Exception ex) { Debug.LogException(ex); EditorApplication.Exit(1); }
            return;
        }
        if (elapsed < 8) return;
        checkedPlay = true;
        SessionState.SetBool("CompanionPlayValidation", false);
        try
        {
            Require(CompanionRuntime.Instance != null, "Runtime auto bootstrap");
            Require(CompanionRuntime.Speech != null, "Local recognizer auto bootstrap");
            Require(Camera.main != null && Camera.main.name == "Desktop Camera", "Desktop camera takeover");
            Require(Camera.main.GetComponentInParent<CharacterController>() != null, "Desktop physics controller");
            var events = UnityEngine.EventSystems.EventSystem.current;
            Require(events && events.GetComponent<UnityEngine.EventSystems.StandaloneInputModule>().enabled,
                "F5 enables desktop mouse UI module in main room");
            var body = Camera.main.GetComponentInParent<CharacterController>();
            Debug.Log("Desktop player position: " + body.transform.position + "; grounded=" + body.isGrounded);
            Require(body.isGrounded, "Desktop spawn rests on scene floor");
            CompanionRuntime.Instance.HandleWindowKey(KeyCode.Tab);
            Require(CompanionRuntime.BlocksGameplay && Cursor.visible, "Tab opens chat and releases mouse");
            CompanionRuntime.Instance.HandleWindowKey(KeyCode.Escape);
            Require(!CompanionRuntime.BlocksGameplay, "Esc closes chat");
            CompanionRuntime.Instance.HandleWindowKey(KeyCode.Escape);
            Require(CompanionRuntime.BlocksGameplay, "Esc opens menu");
            CompanionRuntime.Instance.HandleWindowKey(KeyCode.Escape);
            Require(!CompanionRuntime.BlocksGameplay, "Esc closes menu");
            var nav = UnityEngine.Object.FindObjectOfType<NavPointSystem>();
            var presentation = UnityEngine.Object.FindObjectOfType<CompanionPresentation>();
            Require(nav && presentation, "LangChain presentation executor bound");
            nav.autonomousEnabled = false; nav.CancelAllActions();
            var touchEntry = nav.animator.gameObject.AddComponent<AnCtrl>();
            touchEntry.player = nav.animator; touchEntry.PlayerAn("beimomo");
            Require(nav.Current != null && nav.Current.Priority == BehaviorPriority.Physical,
                "Original AnCtrl touch entry uses physical priority; " + nav.LastOutcome +
                "; onMesh=" + nav.agent.isOnNavMesh + "; gesture=" + nav.SupportsGesture("beimomo") +
                "; executors=" + UnityEngine.Object.FindObjectsOfType<CompanionPresentation>().Length +
                "; context=" + presentation.Snapshot().recentInteraction);
            Require(presentation.Snapshot().recentInteraction.Contains("beimomo"),
                "Touch event enters LangChain context");
            nav.CancelAllActions();
            Require(runtimeException == null, "No runtime exception: " + runtimeException);
            Debug.Log("COMPANION_PLAY_VALIDATION_PASSED");
            EditorApplication.Exit(0);
        }
        catch (Exception ex) { Debug.LogException(ex); EditorApplication.Exit(1); }
    }

    public static void Run()
    {
        try
        {
            ValidateScheduler();
            ValidateActivityCycle();
            Require(LocalSpeechRecognizer.IsWakePhrase("Paches。") && LocalSpeechRecognizer.IsWakePhrase("PATCHES!"), "Standalone wake name accepts punctuation and recognizer spelling");
            Require(!LocalSpeechRecognizer.IsWakePhrase("你好 Paches") && !LocalSpeechRecognizer.IsWakePhrase("Paches go there") &&
                !LocalSpeechRecognizer.IsWakePhrase("") && !LocalSpeechRecognizer.IsWakePhrase("paches123"), "Wake name embedded in a sentence is rejected");
            ValidateMemory();
            ValidateHierarchicalRecall();
            Require(CompanionSettings.ValidateServiceUrl("https://example.com", out _), "HTTPS service allowed");
            Require(CompanionSettings.ValidateServiceUrl("http://192.168.1.20:8765", out _), "Trusted LAN service allowed");
            Require(!CompanionSettings.ValidateServiceUrl("http://example.com", out _), "Public plaintext service refused");
            Require(!CompanionSettings.ValidateServiceUrl("https://key:secret@example.com", out _), "Credentials in URL refused");
            var response = GPTClient.ParseResponse("```json\n{\"reply\":\"Hello \\\"friend\\\"!\",\"action\":\"NavTV\"}\n```");
            Require(response != null && response.reply == "Hello \"friend\"!" && response.action == "NavTV", "JSON response parsing");
            response = GPTClient.ParseResponse("{\"reply\":\"Hi\",\"action\":\"DeleteEverything\"}");
            Require(response.action == "NavSit", "Action whitelist");
            response = GPTClient.ParseResponse("{\"reply\":\"你好\",\"orchestration\":\"langchain.respond.v1\",\"destination\":\"\",\"gesture\":\"happy\"}");
            Require(response.action == "" && response.gesture == "happy", "LangChain plan does not gain legacy action");
            response = GPTClient.ParseResponse("{\"reply\":\"你好\",\"orchestration\":\"langchain.respond.v1\",\"retrieval\":{\"quotes\":[{\"id\":\"test-quote\",\"text\":\"梦话测试素材\",\"score\":2.5}]}}");
            Require(response.retrieval != null && response.retrieval.quotes.Length == 1 && response.retrieval.quotes[0].text == "梦话测试素材",
                "Server quote diagnostics survive response parsing");
            GPTClient.LogQuoteRetrieval(response);
            response = GPTClient.ParseResponse("Paches: Let's sit.\n[Action: NavSit1]");
            Require(response.reply == "Let's sit." && response.action == "NavSit1", "Legacy response compatibility");
            Require(GPTClient.ParseResponse("") == null, "Empty reply handling");
            string special = "中文\n\"quoted\"\\path\t";
            var serialized = JsonUtility.ToJson(new GPTClient.Message("user", special));
            Require(JsonUtility.FromJson<GPTClient.Message>(serialized).content == special, "JSON escaping round trip");
            var clip = AudioClip.Create("wav validation", 3200, 1, 16000, false);
            var samples = new float[3200]; samples[0] = 1; samples[1] = -1;
            clip.SetData(samples, 0);
            byte[] wav = LocalSpeechRecognizer.EncodeWav(clip, 1600);
            Require(wav.Length == 44 + 3200 && BitConverter.ToInt32(wav, 40) == 3200, "WAV length and trimming");
            Require(BitConverter.ToInt16(wav, 44) == 32767 && BitConverter.ToInt16(wav, 46) == -32767, "PCM16 conversion");
            UnityEngine.Object.DestroyImmediate(clip);
            foreach (var scene in EditorBuildSettings.scenes)
                Require(!scene.enabled || File.Exists(scene.path), "Build scene exists: " + scene.path);
            EditorSceneManager.OpenScene("Assets/Scenes/CommonScene.unity");
            Require(UnityEngine.Object.FindObjectOfType<GPTClient>() != null, "Main scene instantiates DeepSeek compatibility client");
            Require(UnityEngine.Object.FindObjectOfType<NavPointSystem>() != null, "Main scene instantiates navigation system");
            foreach (var voice in UnityEngine.Object.FindObjectsOfType<Oculus.Voice.AppVoiceExperience>(true))
                Require(!voice.enabled, "Retired cloud voice service disabled");
            Debug.Log("COMPANION_VALIDATION_PASSED");
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            EditorApplication.Exit(1);
        }
    }
    private static void ValidateScheduler()
    {
        var queue = new BehaviorScheduler<string>();
        var auto = queue.Submit("walk", BehaviorPriority.Autonomous, 0, 10, 10);
        var conversation = queue.Submit("sit", BehaviorPriority.Conversation, 1, 10, 10);
        Require(auto.State == BehaviorState.Cancelled && conversation.State == BehaviorState.Running, "Conversation preempts autonomy");
        var first = queue.Submit("eat", BehaviorPriority.Conversation, 2, 10, 10);
        var second = queue.Submit("tv", BehaviorPriority.Conversation, 3, 10, 10);
        queue.Finish(conversation.Id, BehaviorState.Completed, 4);
        Require(queue.Current == first && second.State == BehaviorState.Queued, "Equal-priority FIFO");
        var physical = queue.Submit("toy", BehaviorPriority.Physical, 5, 10, 1);
        Require(first.State == BehaviorState.Cancelled && physical.State == BehaviorState.Running, "Physical interaction preempts conversation");
        queue.Tick(6.1);
        Require(physical.State == BehaviorState.TimedOut && queue.Current == second, "Behavior deadline releases queue");
        queue.CancelThrough(BehaviorPriority.Conversation, 7);
        Require(second.State == BehaviorState.Cancelled && queue.Current == null, "Conversation cancellation");
        physical = queue.Submit("food", BehaviorPriority.Physical, 8, 10, 10);
        var expired = queue.Submit("old reply", BehaviorPriority.Conversation, 8, 1, 10);
        queue.Tick(10);
        Require(expired.State == BehaviorState.TimedOut && queue.Current == physical, "Expired queued action discarded");
        var manual = queue.Submit("user", BehaviorPriority.User, 11, 10, 10);
        queue.CancelThrough(BehaviorPriority.Conversation, 12);
        Require(manual.State == BehaviorState.Running, "Barge-in preserves higher-priority user action");
        queue.CancelAll(13);
        Require(manual.State == BehaviorState.Cancelled && queue.Current == null, "Explicit stop cancels all behavior");
        queue.Capacity = 1;
        queue.Submit("user", BehaviorPriority.User, 14, 10, 10);
        queue.Submit("first", BehaviorPriority.Conversation, 14, 10, 10);
        var rejected = queue.Submit("overflow", BehaviorPriority.Conversation, 14, 10, 10);
        Require(rejected.State == BehaviorState.Rejected && queue.PendingCount == 1, "Behavior queue is bounded");
    }
    private static void ValidateMemory()
    {
        string directory = Path.Combine(Application.dataPath, "../Library/CompanionValidation");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var store = new CompanionMemory(path);
            store.Data.nickname = "朋友"; store.Data.notes = "喜欢猫和\"星星\"\n每天散步";
            store.Data.personality.energy = 2;
            Require(store.Save(), "Memory atomic save");
            store.RecordTurn("  你好\n我喜欢乌龙茶。  ", "{\"reply\":\"你好呀\",\"action\":\"NavSit\",\"emotion\":\"happy\"}", "happy", "用户打招呼，并表示喜欢乌龙茶。");
            var loaded = new CompanionMemory(path);
            Require(loaded.Data.turnMemories.Count == 1 && loaded.Data.turnMemories[0].userOriginal == "  你好\n我喜欢乌龙茶。  " &&
                loaded.Data.turnMemories[0].aiSummary == "用户打招呼，并表示喜欢乌龙茶。", "Original input and model summary survive reload verbatim");
            for (int i = 0; i < 15; i++) loaded.RecordTurn("第" + i + "轮", "{\"reply\":\"收到\"}", "calm", "用户提供了轮次。");
            Require(loaded.Data.turnMemories.Count == 16 && loaded.RecentMessages(12).Count == 24, "Turn memory outlives recent conversation window");
            Require(loaded.TurnMemoryContext("乌龙茶").Contains("用户打招呼，并表示喜欢乌龙茶。"), "Older relevant memory reaches bounded prompt context");
            loaded.ClearTurnMemories();
            Require(new CompanionMemory(path).Data.turnMemories.Count == 0 && new CompanionMemory(path).RecentMessages(6).Count == 0,
                "Clear memory deletes originals, summaries and recent context");
            File.WriteAllText(path, "corrupt primary after turn clear");
            Require(new CompanionMemory(path).Data.turnMemories.Count == 0, "Backup cannot resurrect cleared turn memories");
            loaded.RecordTurn("你好", "{\"reply\":\"你好呀\"}", "happy", "用户打招呼。");
            loaded = new CompanionMemory(path);
            Require(loaded.Data.nickname == "朋友" && loaded.RecentMessages(6).Count == 2 && loaded.Data.emotion == "happy", "Dialogue and emotion survive store recreation");
            Require(loaded.Data.personality.energy == 1 && loaded.PromptContext().Contains("curiosity"), "Personality bounds and prompt context");
            loaded.Data.updatedUtcTicks = DateTime.UtcNow.AddHours(-2).Ticks;
            loaded.Data.emotionChangedUtcTicks = loaded.Data.updatedUtcTicks;
            loaded.RecoverEmotion(DateTime.UtcNow);
            Require(loaded.Data.emotion == "calm" && loaded.Data.valence < 0.3f, "Emotion gently recovers over elapsed time");
            loaded.Save();
            File.WriteAllText(path, "corrupt memory");
            var recovered = new CompanionMemory(path);
            Require(recovered.Data.nickname == "朋友", "Corrupt primary memory recovers from backup");
            recovered.ClearHistory();
            Require(new CompanionMemory(path).RecentMessages(6).Count == 0 && recovered.Data.notes.Length > 0, "Clear dialogue preserves explicit profile notes");
            File.WriteAllText(path, "corrupt primary after clear");
            Require(new CompanionMemory(path).RecentMessages(6).Count == 0, "Recovery backup cannot resurrect cleared dialogue");
            recovered.ResetAll();
            Require(new CompanionMemory(path).Data.nickname == "" && recovered.Data.notes == "", "Explicit memory reset clears personal data");
            File.WriteAllText(path, "corrupt primary after reset");
            Require(new CompanionMemory(path).Data.nickname == "" && new CompanionMemory(path).Data.notes == "", "Recovery backup cannot resurrect reset profile");
        }
        finally
        {
            foreach (string suffix in new[] { "", ".bak", ".tmp" }) if (File.Exists(path + suffix)) File.Delete(path + suffix);
        }
    }
    [Serializable] private class RecallCase { public string query, sentence; public bool relevant; }
    [Serializable] private class RecallCases { public RecallCase[] cases; }
    [Serializable] private class RecallMetric { public float threshold, precision, recall, f1; public int tp, fp, fn, tn; }
    [Serializable] private class RecallReport { public string scoring = "Chinese bigram query coverage + Dice; lexical, not cosine"; public RecallMetric[] metrics; }
    private static void ValidateHierarchicalRecall()
    {
        string path = Path.Combine(Application.dataPath, "../Library/CompanionValidation/hierarchical-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var store = new CompanionMemory(path);
            const string original = "我喜欢乌龙茶。不是每天喝！最近晚上不喝了。";
            store.RecordTurn(original, "{\"reply\":\"知道啦\"}", "calm", "用户喜欢乌龙茶，但最近晚上不喝。");
            var hits = new CompanionMemory(path).FindTurnMemories("乌龙茶", 0.55f);
            Require(hits.Count == 1 && hits[0].parent.userOriginal == original && hits[0].child.parentId == hits[0].parent.id,
                "Sentence recall includes complete parent, preserving negation context");
            Require(hits[0].parent.sentenceBlocks.Count == 4, "Original sentences and model summary are indexed separately");
            Require(store.FindTurnMemories("电脑显卡", 0.55f).Count == 0, "Unrelated memory is not forced into prompt");
            var samples = JsonUtility.FromJson<RecallCases>(File.ReadAllText(Path.Combine(Application.dataPath, "../..", "local-service/data/memory-recall-evaluation.json")));
            var report = new RecallReport { metrics = new RecallMetric[6] };
            for (int i = 0; i < report.metrics.Length; i++)
            {
                var metric = new RecallMetric { threshold = 0.25f + i * 0.1f };
                foreach (var sample in samples.cases)
                {
                    bool hit = CompanionMemory.RecallScore(sample.query, sample.sentence) >= metric.threshold;
                    if (hit && sample.relevant) metric.tp++;
                    else if (hit) metric.fp++;
                    else if (sample.relevant) metric.fn++;
                    else metric.tn++;
                }
                metric.precision = metric.tp / (float)Math.Max(1, metric.tp + metric.fp);
                metric.recall = metric.tp / (float)Math.Max(1, metric.tp + metric.fn);
                metric.f1 = 2 * metric.precision * metric.recall / Math.Max(0.0001f, metric.precision + metric.recall);
                report.metrics[i] = metric;
            }
            File.WriteAllText(Path.Combine(Application.dataPath, "../Library/CompanionValidation/memory-recall-report.json"), JsonUtility.ToJson(report, true));
            Require(samples.cases.Length >= 20, "Recall threshold evaluated on positive and hard-negative cases");
            Require(report.metrics[2].precision >= 0.9f && report.metrics[2].recall >= 0.9f,
                "Initial 0.45 threshold meets labeled calibration precision/recall targets");
            store.ClearTurnMemories();
            var reference = new DateTime(2026, 12, 3);
            store.RecordTurn("我昨天吃了苹果。", "{\"reply\":\"记住啦\"}", "calm", "用户说昨天吃了苹果。");
            var apple = store.Data.turnMemories[0];
            apple.recordedLocalDate = "2026-12-03"; CompanionMemory.SplitMemory(apple); store.Save();
            var episodic = new CompanionMemory(path);
            var yesterday = episodic.FindTurnMemories("我昨天干了什么？", 0.45f, reference);
            Require(yesterday.Count == 1 && yesterday[0].parent.userOriginal == "我昨天吃了苹果。" &&
                yesterday[0].child.eventLocalDate == "2026-12-02", "Yesterday activity query recalls apple episode without shared activity words");
            Require(episodic.FindTurnMemories("昨天吃了什么？", 0.45f, reference).Count == 1,
                "Food question recalls dated food episode");
            Require(episodic.FindTurnMemories("昨天干了什么？", 0.45f, reference.AddDays(1)).Count == 0,
                "Yesterday advances with query date instead of matching stale relative wording");
            Require(episodic.FindTurnMemories("前天干了什么？", 0.45f, reference.AddDays(1)).Count == 1 &&
                episodic.FindTurnMemories("2026-12-02做了什么？", 0.45f, reference.AddDays(1)).Count == 1,
                "Same episode recalls by shifted relative date and absolute date");
            episodic.RecordTurn("假如我昨天吃了香蕉。", "{\"reply\":\"假设\"}", "calm", "用户假设昨天吃了香蕉。");
            episodic.RecordTurn("我昨天打算吃梨。", "{\"reply\":\"计划\"}", "calm", "用户昨天有吃梨的计划。");
            foreach (var row in episodic.Data.turnMemories) { row.recordedLocalDate = "2026-12-03"; CompanionMemory.SplitMemory(row); }
            Require(episodic.FindTurnMemories("昨天干了什么？", 0.45f, reference).Count == 1,
                "Hypothetical and planned activities do not become completed episodes");
            episodic.RecordTurn("我昨天没有吃苹果。", "{\"reply\":\"更正\"}", "calm", "用户更正昨天没有吃苹果。");
            var correction = episodic.Data.turnMemories[episodic.Data.turnMemories.Count - 1];
            correction.recordedLocalDate = "2026-12-03"; CompanionMemory.SplitMemory(correction);
            Require(episodic.FindTurnMemories("昨天吃了什么？", 0.45f, reference).Exists(hit => hit.child.modality == "negated"),
                "Negative correction is retained as negative evidence with its full parent");
        }
        finally
        {
            foreach (string suffix in new[] { "", ".bak", ".tmp" }) if (File.Exists(path + suffix)) File.Delete(path + suffix);
        }
    }
    private static void ValidateActivityCycle()
    {
        var cycle = new CompanionActivityCycle();
        cycle.SetConversation(true, 0, 10);
        cycle.SetConversation(false, 5, 10);
        Require(cycle.IsConversation(14.99) && !cycle.IsConversation(15), "Conversation lasts ten seconds after answer ends");
        cycle.SetConversation(true, 14, 10); cycle.SetConversation(false, 18, 10);
        Require(cycle.IsConversation(27.99) && !cycle.IsConversation(28), "New exchange renews conversation hold");
        cycle.ScheduleRest(30, 60);
        Require(cycle.DecideRest(89.99, true, false, true) == CompanionRestDecision.None, "Wander interval precedes rest");
        Require(cycle.DecideRest(90, true, false, false) == CompanionRestDecision.RestHere, "Rest interrupts an ongoing navigation immediately");
        cycle.BeginRest();
        Require(cycle.Resting && cycle.DecideRest(91, true, false, true) == CompanionRestDecision.None, "Rest cannot recursively interrupt itself");
        cycle.EndRest(120, 60);
        Require(!cycle.Resting && cycle.DecideRest(179.99, true, false, true) == CompanionRestDecision.None, "Rest completion starts a new wander interval");
        Require(cycle.DecideRest(180, true, true, false) == CompanionRestDecision.StartNextWalk, "Rest due at endpoint skips current action");
        Require(cycle.DecideRest(180.1, true, false, false) == CompanionRestDecision.None, "Deferred rest waits for next walk to depart");
        Require(cycle.DecideRest(181, true, false, true) == CompanionRestDecision.RestHere, "Deferred rest interrupts the next walk");
        cycle.SetConversation(true, 182, 10);
        Require(cycle.DecideRest(183, true, false, true) == CompanionRestDecision.None, "Conversation suppresses autonomous rest");
        Require(cycle.DecideRest(999, false, false, true) == CompanionRestDecision.None, "Rest never interrupts higher priority behavior");
    }
    private static void Require(bool condition, string check)
    {
        if (!condition) throw new Exception("Validation failed: " + check);
        Debug.Log("PASS: " + check);
    }
}
