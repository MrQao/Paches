using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using UnityEngine;
using UnityEngine.Networking;

[Serializable]
public class CompanionSettings
{
    public string serviceUrl = "http://127.0.0.1:8765";
    public string serviceToken = "";
    public string language = "zh";
    public int speechLanguageVersion = 1;
    public bool showSubtitles = true;
    public bool wakeWordEnabled = true;
    public bool desktopMode = true;
    public float memoryRecallThreshold = 0.45f;
    private static CompanionSettings current;
    public static CompanionSettings Current
    {
        get
        {
            if (current != null) return current;
            current = new CompanionSettings();
            string path = Path.Combine(Application.persistentDataPath, "companion-settings.json");
            try
            {
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path);
                    JsonUtility.FromJsonOverwrite(json, current);
                    // Migrate the old automatic detector to Chinese-first; explicit English stays available.
                    if (!json.Contains("\"speechLanguageVersion\"") && (current.language == "auto" || string.IsNullOrEmpty(current.language)))
                        current.language = "zh";
                    current.speechLanguageVersion = 1;
                }
                else File.WriteAllText(path, JsonUtility.ToJson(current, true));
            }
            catch (Exception ex) { Debug.LogWarning("Companion settings: " + ex.Message); }
            return current;
        }
    }
    public static bool ValidateServiceUrl(string value, out string error)
    {
        error = "Use HTTPS outside localhost or a trusted private LAN.";
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "http" && uri.Scheme != "https") || !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) return false;
        if (uri.Scheme == "https") { error = ""; return true; }
        bool local = uri.IsLoopback || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
        if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip))
        {
            byte[] bytes = ip.GetAddressBytes();
            if (ip.AddressFamily == AddressFamily.InterNetwork)
                local |= bytes[0] == 10 || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) || (bytes[0] == 192 && bytes[1] == 168);
            else local |= ip.IsIPv6LinkLocal || (bytes[0] & 0xfe) == 0xfc;
        }
        if (!local) return false;
        error = ""; return true;
    }
    public static UnityWebRequest Post(string route, byte[] body, string contentType)
    {
        if (!ValidateServiceUrl(Current.serviceUrl, out string error)) throw new InvalidOperationException(error);
        if (string.IsNullOrEmpty(route) || !route.StartsWith("/") || route.StartsWith("//")) throw new ArgumentException("Invalid service route.");
        var request = new UnityWebRequest(Current.serviceUrl.TrimEnd('/') + route, "POST");
        request.redirectLimit = 0;
        request.uploadHandler = new UploadHandlerRaw(body);
        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Content-Type", contentType);
        if (!string.IsNullOrEmpty(Current.serviceToken))
            request.SetRequestHeader("Authorization", "Bearer " + Current.serviceToken);
        request.timeout = 90;
        return request;
    }
}
