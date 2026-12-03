using System;
using System.Collections;
using System.IO;
using System.Net.Sockets;
using UnityEngine;
using UnityEngine.Networking;

// Health checks run before recording/uploading. Only the Editor may launch the project service.
public class CompanionServiceConnection : MonoBehaviour
{
    public bool Ready { get; private set; }
    public bool Checking { get; private set; }
    public string Status { get; private set; } = "正在检查本地语音服务…";
    private UnityWebRequest health;
    private bool launchAttempted;
    private double readyAt;
#if UNITY_EDITOR_WIN
    private System.Diagnostics.Process ownedService;
#endif
    [Serializable] private class Health { public string status; public bool asr_loaded, chat_configured, tts_loaded; }
    public IEnumerator EnsureReady()
    {
        if (Ready && Time.realtimeSinceStartupAsDouble - readyAt < 8) yield break;
        if (Checking) { while (Checking) yield return null; yield break; }
        Checking = true; Ready = false;
        try
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 25;
            while (true)
            {
                string error;
                if (!CompanionSettings.ValidateServiceUrl(CompanionSettings.Current.serviceUrl, out error))
                { Status = error; yield break; }
                bool portOpen = true;
                if (CanLaunchEditorService())
                {
                    // Do not spam Unity's Curl errors while the local worker is still starting.
                    using (var probe = new TcpClient())
                    {
                        System.Threading.Tasks.Task connect = null;
                        try { connect = probe.ConnectAsync(new Uri(CompanionSettings.Current.serviceUrl).Host, 8765); } catch (Exception) { }
                        double probeDeadline = Time.realtimeSinceStartupAsDouble + 0.5;
                        while (connect != null && !connect.IsCompleted && Time.realtimeSinceStartupAsDouble < probeDeadline) yield return null;
                        portOpen = connect != null && connect.IsCompleted && !connect.IsFaulted && !connect.IsCanceled;
                        if (connect != null && connect.IsFaulted) { var ignored = connect.Exception; }
                    }
                }
                if (portOpen) using (health = UnityWebRequest.Get(CompanionSettings.Current.serviceUrl.TrimEnd('/') + "/health"))
                {
                    health.timeout = 2; health.redirectLimit = 0;
                    if (!string.IsNullOrEmpty(CompanionSettings.Current.serviceToken))
                        health.SetRequestHeader("Authorization", "Bearer " + CompanionSettings.Current.serviceToken);
                    yield return health.SendWebRequest();
                    if (health.result == UnityWebRequest.Result.Success)
                    {
                        Health data = null;
                        try { data = JsonUtility.FromJson<Health>(health.downloadHandler.text); } catch (Exception) { }
                        if (data != null && data.status == "ok")
                        {
                            Ready = true; readyAt = Time.realtimeSinceStartupAsDouble;
                            Status = !data.chat_configured ? "语音服务已连接；DeepSeek Key 未配置。" :
                                !data.tts_loaded ? "服务已连接；本地播音尚未加载。" : "语音服务已就绪";
                            yield break;
                        }
                    }
                    if (health.responseCode == 401 || health.responseCode == 403)
                    { Status = "本地服务访问令牌不匹配，请在 Esc 设置中检查。"; yield break; }
                }
                health = null;
                if (!launchAttempted && CanLaunchEditorService())
                {
                    launchAttempted = true;
                    Status = "正在启动本地 Whisper / Piper 服务…";
                    if (!LaunchEditorService()) yield break;
                }
                else if (!launchAttempted || Time.realtimeSinceStartupAsDouble >= deadline)
                { Status = "本地语音服务未连接，请启动 local-service/start.ps1，或在 Esc 设置中检查地址。"; yield break; }
                yield return new WaitForSecondsRealtime(0.5f);
            }
        }
        finally { if (health != null) { health.Dispose(); health = null; } Checking = false; }
    }
    private bool CanLaunchEditorService()
    {
#if UNITY_EDITOR_WIN
        return Uri.TryCreate(CompanionSettings.Current.serviceUrl, UriKind.Absolute, out var uri) &&
            uri.IsLoopback && uri.Port == 8765 && uri.Scheme == "http";
#else
        return false;
#endif
    }
    private bool LaunchEditorService()
    {
#if UNITY_EDITOR_WIN
        string script = Path.GetFullPath(Path.Combine(Application.dataPath, "../../local-service/start.ps1"));
        if (!File.Exists(script)) { Status = "未找到本地服务启动脚本。"; return false; }
        try
        {
            var start = new System.Diagnostics.ProcessStartInfo("powershell.exe",
                "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\"") {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                WorkingDirectory = Path.GetDirectoryName(script)
            };
            ownedService = System.Diagnostics.Process.Start(start);
            return ownedService != null;
        }
        catch (Exception ex) { Status = "自动启动服务失败：" + ex.GetType().Name + "。请运行 start.ps1。"; return false; }
#else
        Status = "请在服务电脑启动 local-service/start.ps1。"; return false;
#endif
    }
    public void Retry() { Ready = false; launchAttempted = false; if (!Checking) StartCoroutine(EnsureReady()); }
    public void MarkOffline() { Ready = false; }
    private void Start() { StartCoroutine(EnsureReady()); }
    private void OnDestroy()
    {
        if (health != null) { health.Abort(); health.Dispose(); health = null; }
#if UNITY_EDITOR_WIN
        if (ownedService != null)
        {
            try
            {
                if (!ownedService.HasExited)
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("taskkill.exe",
                        "/PID " + ownedService.Id + " /T /F") { UseShellExecute = false, CreateNoWindow = true, WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden });
                ownedService.Dispose();
            }
            catch (Exception) { }
        }
#endif
    }
}
