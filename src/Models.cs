using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace ScrcpyGui
{
    public static class JsonHelper
    {
        private static JavaScriptSerializer CreateSerializer()
        {
            var serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = 64 * 1024 * 1024;
            return serializer;
        }

        public static string Serialize(object obj)
        {
            return CreateSerializer().Serialize(obj);
        }

        public static T Deserialize<T>(string json)
        {
            return CreateSerializer().Deserialize<T>(json);
        }

        public static Dictionary<string, object> DeserializeDict(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return new Dictionary<string, object>();
            }
            return CreateSerializer().Deserialize<Dictionary<string, object>>(json);
        }

        public static string GetString(Dictionary<string, object> dict, string key, string fallback)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null)
            {
                return fallback;
            }
            return Convert.ToString(dict[key]);
        }

        public static bool GetBool(Dictionary<string, object> dict, string key, bool fallback)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null)
            {
                return fallback;
            }
            bool parsed;
            if (bool.TryParse(Convert.ToString(dict[key]), out parsed))
            {
                return parsed;
            }
            return fallback;
        }

        public static int GetInt(Dictionary<string, object> dict, string key, int fallback)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null)
            {
                return fallback;
            }
            int parsed;
            if (int.TryParse(Convert.ToString(dict[key]), out parsed))
            {
                return parsed;
            }
            return fallback;
        }
    }

    public class AppConfig
    {
        public string AccentColor { get; set; }
        public string ThemeMode { get; set; }
        public string Language { get; set; }
        public string CustomEnginePath { get; set; }
        public string InstalledScrcpyVersion { get; set; }
        public string RecordPath { get; set; }
        public string GitHubToken { get; set; }
        public bool RememberWindowPosition { get; set; }
        public int LastWindowX { get; set; }
        public int LastWindowY { get; set; }
        public int LastWindowWidth { get; set; }
        public int LastWindowHeight { get; set; }
        public Dictionary<string, object> UiSettings { get; set; }

        public AppConfig()
        {
            AccentColor = "purple";
            ThemeMode = "dark";
            Language = "en";
            CustomEnginePath = "";
            InstalledScrcpyVersion = "";
            RecordPath = "";
            GitHubToken = "";
            RememberWindowPosition = true;
            LastWindowX = -1;
            LastWindowY = -1;
            LastWindowWidth = 0;
            LastWindowHeight = 0;
            UiSettings = new Dictionary<string, object>();
        }
    }

    public class EngineStatus
    {
        public bool Ready { get; set; }
        public string EngineDir { get; set; }
        public string ScrcpyPath { get; set; }
        public string AdbPath { get; set; }
        public string Version { get; set; }
        public string RawVersionOutput { get; set; }
        public string AdbVersion { get; set; }
    }

    public class DeviceInfo
    {
        public string Serial { get; set; }
        public string State { get; set; }
        public string Model { get; set; }
        public string Manufacturer { get; set; }
        public string DisplayName { get; set; }
        public string Transport { get; set; }
        public bool Ready { get; set; }
    }

    public class SessionInfo
    {
        public string Id { get; set; }
        public string Serial { get; set; }
        public string DeviceName { get; set; }
        public string CaptureSource { get; set; }
        public string CommandLine { get; set; }
        public int ProcessId { get; set; }
        public string StartedAt { get; set; }
    }

    public class LaunchOptions
    {
        public string Serial { get; set; }
        public string DeviceName { get; set; }
        public string CaptureSource { get; set; }
        public bool HidKeyboard { get; set; }
        public bool HidMouse { get; set; }
        public bool OtgMode { get; set; }
        public string Resolution { get; set; }
        public string Codec { get; set; }
        public string Fps { get; set; }
        public string Rotation { get; set; }
        public string Renderer { get; set; }
        public bool Vsync { get; set; }
        public bool IgnoreEncoderConstraints { get; set; }
        public int BitrateMbps { get; set; }

        public string CameraFacing { get; set; }
        public string CameraSize { get; set; }
        public string CameraFps { get; set; }
        public bool CameraTorch { get; set; }

        public string VirtualDisplaySize { get; set; }
        public string StartApp { get; set; }
        public bool FlexDisplay { get; set; }
        public bool KeepVirtualApps { get; set; }

        public bool StayAwake { get; set; }
        public bool KeepActive { get; set; }
        public bool ScreenOff { get; set; }
        public bool ForwardAudio { get; set; }
        public string AudioCodec { get; set; }
        public string AudioSource { get; set; }
        public bool AlwaysOnTop { get; set; }
        public bool Fullscreen { get; set; }
        public bool Borderless { get; set; }
        public bool RememberWindowPosition { get; set; }
        public bool RecordFeed { get; set; }
        public string RecordPath { get; set; }
    }

    public class GitHubAssetInfo
    {
        public string Name { get; set; }
        public string DownloadUrl { get; set; }
        public long Size { get; set; }
        public int DownloadCount { get; set; }
        public string ContentType { get; set; }
        public string Sha256 { get; set; }
    }

    public class GitHubReleaseInfo
    {
        public string TagName { get; set; }
        public string Name { get; set; }
        public string Body { get; set; }
        public string HtmlUrl { get; set; }
        public string PublishedAt { get; set; }
        public bool Prerelease { get; set; }
        public string ExpectedWin64Sha256 { get; set; }
        public List<GitHubAssetInfo> Assets { get; set; }

        public GitHubReleaseInfo()
        {
            Assets = new List<GitHubAssetInfo>();
        }
    }

    public class GitHubRepoInfo
    {
        public string FullName { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string HtmlUrl { get; set; }
        public string Language { get; set; }
        public int Stars { get; set; }
        public int Forks { get; set; }
        public string UpdatedAt { get; set; }
        public string DefaultBranch { get; set; }
        public string Category { get; set; }
    }
}
