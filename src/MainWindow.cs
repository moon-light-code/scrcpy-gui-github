using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ScrcpyGui
{
    public class MainWindow : Window
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private readonly WebView2 _webView;
        private readonly string _configPath;
        private readonly AppConfig _config;
        private readonly EngineManager _engine;
        private readonly GitHubService _github;
        private readonly Dictionary<string, FileStream> _uploadStreams = new Dictionary<string, FileStream>();
        private readonly Dictionary<string, string> _uploadPaths = new Dictionary<string, string>();
        private readonly List<string> _consoleHistory = new List<string>();
        private readonly object _logLock = new object();

        private HashSet<string> _knownSerials = new HashSet<string>();
        private bool _adbPollingPaused = false;
        private CancellationTokenSource _pollCts;

        public MainWindow()
        {
            Title = "SCRCPY GUI // GitHub Edition";
            Width = Math.Min(1360, SystemParameters.WorkArea.Width - 20);
            Height = Math.Min(860, SystemParameters.WorkArea.Height - 20);
            MinWidth = 460;
            MinHeight = 460;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = System.Windows.Media.Brushes.Black;

            var appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScrcpyGui");
            Directory.CreateDirectory(appDataDir);
            _configPath = Path.Combine(appDataDir, "config.json");
            _config = LoadConfig(_configPath);
            if (string.IsNullOrWhiteSpace(_config.RecordPath))
            {
                _config.RecordPath = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            }

            _engine = new EngineManager(_config);
            _github = new GitHubService(_config.GitHubToken);

            _engine.OnLog = (cat, msg) => EmitLog(cat, msg);
            _engine.OnSessionsChanged = (sessions) => EmitEvent("sessions", sessions);
            _engine.OnWindowPositionSaved = (cfg) => SaveConfigSafe();

            _webView = new WebView2();
            _webView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 9, 9, 13);
            Content = _webView;

            SourceInitialized += OnSourceInitialized;
            Loaded += OnLoaded;
            Closing += OnClosing;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                int useDark = 1;
                if (DwmSetWindowAttribute(hwnd, 20, ref useDark, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(hwnd, 19, ref useDark, sizeof(int));
                }
            }
            catch { }
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var userDataDir = Path.Combine(localAppData, "ScrcpyGui", "WebView2Cache");
                var uiDir = Path.Combine(localAppData, "ScrcpyGui", "ui");
                Directory.CreateDirectory(userDataDir);
                Directory.CreateDirectory(uiDir);

                ExtractEmbeddedUi(uiDir);

                var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
                await _webView.EnsureCoreWebView2Async(env);

                _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                _webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
                _webView.CoreWebView2.Settings.IsZoomControlEnabled = false;

                _webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "app.scrcpygui.local",
                    uiDir,
                    CoreWebView2HostResourceAccessKind.Allow);

                _webView.CoreWebView2.NavigationStarting += (s, args) =>
                {
                    if (!string.IsNullOrEmpty(args.Uri) &&
                        !args.Uri.StartsWith("https://app.scrcpygui.local/", StringComparison.OrdinalIgnoreCase) &&
                        !args.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
                    {
                        args.Cancel = true;
                    }
                };

                _webView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
                _webView.CoreWebView2.NavigationCompleted += (s, navArgs) =>
                {
                    try
                    {
                        var diagPath = Path.Combine(localAppData, "ScrcpyGui", "startup.log");
                        File.WriteAllText(diagPath, "WebView2 NavigationCompleted: IsSuccess=" + navArgs.IsSuccess + " Status=" + navArgs.WebErrorStatus + " Time=" + DateTime.Now.ToString("o"));
                    }
                    catch { }
                };
                _webView.CoreWebView2.Navigate("https://app.scrcpygui.local/index.html");

                StartDevicePolling();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Failed to initialize WebView2 UI:\n" + ex.Message +
                    "\n\nMake sure Microsoft Edge WebView2 Runtime is installed.",
                    "SCRCPY GUI Startup Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_pollCts != null)
            {
                _pollCts.Cancel();
            }
            SaveConfigSafe();
        }

        private static void ExtractEmbeddedUi(string uiDir)
        {
            var asm = Assembly.GetExecutingAssembly();
            using (var stream = asm.GetManifestResourceStream("ScrcpyGui.ui.index.html"))
            {
                if (stream == null)
                {
                    throw new Exception("Embedded UI resource ScrcpyGui.ui.index.html not found.");
                }
                var target = Path.Combine(uiDir, "index.html");
                using (var fs = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                {
                    stream.CopyTo(fs);
                }
            }
        }

        private static AppConfig LoadConfig(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    var json = File.ReadAllText(path);
                    var cfg = JsonHelper.Deserialize<AppConfig>(json);
                    if (cfg != null)
                    {
                        if (cfg.UiSettings == null) cfg.UiSettings = new Dictionary<string, object>();
                        return cfg;
                    }
                }
            }
            catch { }
            return new AppConfig();
        }

        private void SaveConfigSafe()
        {
            try
            {
                var json = JsonHelper.Serialize(_config);
                File.WriteAllText(_configPath, json);
            }
            catch { }
        }

        private void EmitEvent(string eventName, object data)
        {
            try
            {
                var payload = JsonHelper.Serialize(new Dictionary<string, object>
                {
                    { "type", "event" },
                    { "event", eventName },
                    { "data", data }
                });
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (_webView != null && _webView.CoreWebView2 != null)
                        {
                            _webView.CoreWebView2.PostWebMessageAsJson(payload);
                        }
                    }
                    catch { }
                }));
            }
            catch { }
        }

        private void EmitLog(string category, string message)
        {
            var timestamp = DateTime.Now.ToString("HH:mm:ss");
            var line = string.Format("{0} [{1}] {2}", timestamp, category, message);
            lock (_logLock)
            {
                _consoleHistory.Add(line);
                if (_consoleHistory.Count > 500)
                {
                    _consoleHistory.RemoveAt(0);
                }
            }
            EmitEvent("log", new Dictionary<string, object>
            {
                { "time", timestamp },
                { "category", category },
                { "message", message }
            });
        }

        private void SendReply(string id, bool ok, object data, string error)
        {
            var payload = JsonHelper.Serialize(new Dictionary<string, object>
            {
                { "type", "reply" },
                { "id", id },
                { "ok", ok },
                { "data", data },
                { "error", error }
            });
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (_webView != null && _webView.CoreWebView2 != null)
                    {
                        _webView.CoreWebView2.PostWebMessageAsJson(payload);
                    }
                }
                catch { }
            }));
        }

        private void StartDevicePolling()
        {
            _pollCts = new CancellationTokenSource();
            var token = _pollCts.Token;
            Task.Run(async () =>
            {
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        await Task.Delay(3500, token).ConfigureAwait(false);
                        if (_adbPollingPaused) continue;
                        var status = _engine.GetEngineStatus();
                        if (!status.Ready) continue;

                        var devices = await _engine.GetDevicesAsync().ConfigureAwait(false);
                        var currentSerials = new HashSet<string>(devices.Select(d => d.Serial + "|" + d.State));
                        if (!currentSerials.SetEquals(_knownSerials))
                        {
                            foreach (var d in devices)
                            {
                                if (!_knownSerials.Contains(d.Serial + "|" + d.State) && d.Ready)
                                {
                                    EmitLog("SYSTEM", "New device discovered: " + d.Serial + " (" + d.DisplayName + ")");
                                }
                            }
                            _knownSerials = currentSerials;
                            EmitEvent("devices", devices);
                        }
                    }
                    catch (OperationCanceledException) { break; }
                    catch { }
                }
            }, token);
        }

        private async void OnWebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            string id = "";
            try
            {
                var raw = e.TryGetWebMessageAsString();
                var req = JsonHelper.DeserializeDict(raw);
                id = JsonHelper.GetString(req, "id", "");
                var action = JsonHelper.GetString(req, "action", "");
                Dictionary<string, object> payload = null;
                if (req.ContainsKey("payload") && req["payload"] is Dictionary<string, object>)
                {
                    payload = (Dictionary<string, object>)req["payload"];
                }
                if (payload == null) payload = new Dictionary<string, object>();

                var result = await HandleActionAsync(action, payload);
                SendReply(id, true, result, null);
            }
            catch (Exception ex)
            {
                SendReply(id, false, null, ex.Message);
            }
        }

        private async Task<object> HandleActionAsync(string action, Dictionary<string, object> payload)
        {
            switch (action)
            {
                case "init":
                {
                    var status = _engine.GetEngineStatus();
                    List<DeviceInfo> devices = new List<DeviceInfo>();
                    if (status.Ready)
                    {
                        devices = await _engine.GetDevicesAsync();
                        _knownSerials = new HashSet<string>(devices.Select(d => d.Serial + "|" + d.State));
                        foreach (var d in devices)
                        {
                            if (d.Ready) EmitLog("SYSTEM", "Device ready: " + d.Serial + " (" + d.DisplayName + ")");
                        }
                    }
                    else
                    {
                        EmitLog("SYSTEM", "scrcpy engine not detected locally. Open GitHub Hub to download from Genymobile/scrcpy.");
                    }
                    return new Dictionary<string, object>
                    {
                        { "appVersion", "V4.3.0" },
                        { "config", _config },
                        { "engineStatus", status },
                        { "devices", devices },
                        { "sessions", _engine.GetActiveSessions() },
                        { "defaultRecordPath", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos) }
                    };
                }

                case "refreshEngine":
                {
                    var status = _engine.GetEngineStatus();
                    EmitEvent("engine_status", status);
                    return status;
                }

                case "refreshDevices":
                {
                    _adbPollingPaused = false;
                    var devices = await _engine.GetDevicesAsync();
                    _knownSerials = new HashSet<string>(devices.Select(d => d.Serial + "|" + d.State));
                    EmitLog("ADB", "Device scan completed: " + devices.Count + " device(s) found.");
                    return devices;
                }

                case "killAdb":
                {
                    _adbPollingPaused = true;
                    var res = await _engine.KillAdbAsync();
                    _knownSerials.Clear();
                    return new Dictionary<string, object>
                    {
                        { "output", res },
                        { "devices", new List<DeviceInfo>() }
                    };
                }

                case "enableTcpIp":
                {
                    _adbPollingPaused = false;
                    var serial = JsonHelper.GetString(payload, "serial", "");
                    var port = JsonHelper.GetInt(payload, "port", 5555);
                    return await _engine.EnableTcpIpAsync(serial, port);
                }

                case "connectWireless":
                {
                    _adbPollingPaused = false;
                    var addr = JsonHelper.GetString(payload, "address", "");
                    var output = await _engine.ConnectWirelessAsync(addr);
                    var devices = await _engine.GetDevicesAsync();
                    _knownSerials = new HashSet<string>(devices.Select(d => d.Serial + "|" + d.State));
                    return new Dictionary<string, object> { { "output", output }, { "devices", devices } };
                }

                case "pairWireless":
                {
                    _adbPollingPaused = false;
                    var addr = JsonHelper.GetString(payload, "address", "");
                    var code = JsonHelper.GetString(payload, "code", "");
                    return await _engine.PairWirelessAsync(addr, code);
                }

                case "previewCommand":
                {
                    var opts = ParseLaunchOptions(payload);
                    string rec;
                    return "scrcpy.exe " + _engine.BuildScrcpyArguments(opts, out rec);
                }

                case "startMission":
                {
                    _adbPollingPaused = false;
                    var opts = ParseLaunchOptions(payload);
                    return _engine.StartMission(opts);
                }

                case "stopMission":
                {
                    var sessionId = JsonHelper.GetString(payload, "sessionId", "");
                    _engine.StopMission(sessionId);
                    return _engine.GetActiveSessions();
                }

                case "listCameras":
                {
                    var serial = JsonHelper.GetString(payload, "serial", "");
                    return await _engine.QueryScrcpyListAsync(serial, "--list-cameras");
                }

                case "listApps":
                {
                    var serial = JsonHelper.GetString(payload, "serial", "");
                    return await _engine.QueryScrcpyListAsync(serial, "--list-apps");
                }

                case "shortcutAction":
                {
                    var serial = JsonHelper.GetString(payload, "serial", "");
                    var key = JsonHelper.GetString(payload, "key", "");
                    return await _engine.ExecuteShortcutAsync(serial, key);
                }

                case "pickAndFlashFile":
                {
                    var serial = JsonHelper.GetString(payload, "serial", "");
                    var dlg = new Microsoft.Win32.OpenFileDialog();
                    dlg.Title = "Select APK to Install or File to Push";
                    dlg.Filter = "Android APKs & All Files (*.apk;*.*)|*.apk;*.*|Android Package (*.apk)|*.apk|All Files (*.*)|*.*";
                    dlg.Multiselect = true;
                    if (dlg.ShowDialog(this) == true)
                    {
                        var results = new List<string>();
                        foreach (var file in dlg.FileNames)
                        {
                            var outStr = await _engine.InstallOrPushFileAsync(serial, file);
                            results.Add(Path.GetFileName(file) + ": " + outStr);
                        }
                        return string.Join("\n", results.ToArray());
                    }
                    return "Cancelled";
                }

                case "dropUploadStart":
                {
                    var uploadId = Guid.NewGuid().ToString("N");
                    var fileName = Path.GetFileName(JsonHelper.GetString(payload, "fileName", "upload.bin"));
                    var tempDir = Path.Combine(Path.GetTempPath(), "ScrcpyGui_Drop", uploadId);
                    Directory.CreateDirectory(tempDir);
                    var fullPath = Path.Combine(tempDir, fileName);
                    _uploadStreams[uploadId] = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.None);
                    _uploadPaths[uploadId] = fullPath;
                    return uploadId;
                }

                case "dropUploadChunk":
                {
                    var uploadId = JsonHelper.GetString(payload, "uploadId", "");
                    var base64 = JsonHelper.GetString(payload, "base64", "");
                    FileStream fs;
                    if (!_uploadStreams.TryGetValue(uploadId, out fs)) throw new Exception("Upload session expired.");
                    var bytes = Convert.FromBase64String(base64);
                    await fs.WriteAsync(bytes, 0, bytes.Length);
                    return bytes.Length;
                }

                case "dropUploadFinish":
                {
                    var uploadId = JsonHelper.GetString(payload, "uploadId", "");
                    var serial = JsonHelper.GetString(payload, "serial", "");
                    FileStream fs;
                    if (_uploadStreams.TryGetValue(uploadId, out fs))
                    {
                        fs.Close();
                        fs.Dispose();
                        _uploadStreams.Remove(uploadId);
                    }
                    string fullPath;
                    if (!_uploadPaths.TryGetValue(uploadId, out fullPath)) throw new Exception("Upload path missing.");
                    _uploadPaths.Remove(uploadId);
                    try
                    {
                        return await _engine.InstallOrPushFileAsync(serial, fullPath);
                    }
                    finally
                    {
                        try { Directory.Delete(Path.GetDirectoryName(fullPath), true); } catch { }
                    }
                }

                case "pickFolder":
                {
                    var initial = JsonHelper.GetString(payload, "initialPath", "");
                    var target = JsonHelper.GetString(payload, "target", "record");
                    using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
                    {
                        dlg.Description = target == "engine"
                            ? "Select Folder Containing scrcpy.exe"
                            : "Select Recording Output Folder";
                        if (!string.IsNullOrWhiteSpace(initial) && Directory.Exists(initial))
                        {
                            dlg.SelectedPath = initial;
                        }
                        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                        {
                            if (target == "record")
                            {
                                _config.RecordPath = dlg.SelectedPath;
                                SaveConfigSafe();
                            }
                            else if (target == "engine")
                            {
                                _config.CustomEnginePath = dlg.SelectedPath;
                                SaveConfigSafe();
                                EmitEvent("engine_status", _engine.GetEngineStatus());
                            }
                            return dlg.SelectedPath;
                        }
                    }
                    return null;
                }

                case "openFolder":
                {
                    var path = JsonHelper.GetString(payload, "path", "");
                    if (string.IsNullOrWhiteSpace(path))
                    {
                        path = _engine.GetEngineStatus().EngineDir;
                    }
                    if (!Directory.Exists(path))
                    {
                        Directory.CreateDirectory(path);
                    }
                    Process.Start("explorer.exe", "\"" + path + "\"");
                    return true;
                }

                case "saveConfig":
                {
                    if (payload.ContainsKey("AccentColor")) _config.AccentColor = JsonHelper.GetString(payload, "AccentColor", _config.AccentColor);
                    if (payload.ContainsKey("ThemeMode")) _config.ThemeMode = JsonHelper.GetString(payload, "ThemeMode", _config.ThemeMode);
                    if (payload.ContainsKey("Language")) _config.Language = JsonHelper.GetString(payload, "Language", _config.Language);
                    if (payload.ContainsKey("RecordPath")) _config.RecordPath = JsonHelper.GetString(payload, "RecordPath", _config.RecordPath);
                    if (payload.ContainsKey("RememberWindowPosition")) _config.RememberWindowPosition = JsonHelper.GetBool(payload, "RememberWindowPosition", _config.RememberWindowPosition);
                    if (payload.ContainsKey("GitHubToken"))
                    {
                        _config.GitHubToken = JsonHelper.GetString(payload, "GitHubToken", "");
                        _github.SetToken(_config.GitHubToken);
                    }
                    if (payload.ContainsKey("UiSettings") && payload["UiSettings"] is Dictionary<string, object>)
                    {
                        _config.UiSettings = (Dictionary<string, object>)payload["UiSettings"];
                    }
                    SaveConfigSafe();
                    return true;
                }

                case "getScrcpyReleases":
                {
                    EmitLog("GITHUB", "Fetching Genymobile/scrcpy releases from GitHub API...");
                    var releases = await _github.GetRepoReleasesAsync("Genymobile/scrcpy", 15);
                    if (releases.Count > 0)
                    {
                        EmitLog("GITHUB", "Latest Genymobile/scrcpy release on GitHub: " + releases[0].TagName);
                    }
                    return releases;
                }

                case "installScrcpyFromGitHub":
                {
                    var url = JsonHelper.GetString(payload, "downloadUrl", "");
                    var tagName = JsonHelper.GetString(payload, "tagName", "");
                    var sha = JsonHelper.GetString(payload, "expectedSha256", "");
                    var targetDir = _engine.GetPreferredInstallDirectory();

                    var actualSha = await _github.DownloadAndInstallScrcpyAsync(
                        url,
                        tagName,
                        sha,
                        targetDir,
                        (pct, bytes, total, stage) =>
                        {
                            EmitEvent("github_progress", new Dictionary<string, object>
                            {
                                { "percent", pct },
                                { "downloadedBytes", bytes },
                                { "totalBytes", total },
                                { "stage", stage },
                                { "tagName", tagName }
                            });
                        },
                        msg => EmitLog("GITHUB", msg),
                        () => _engine.StopMission(""));

                    _config.InstalledScrcpyVersion = tagName;
                    SaveConfigSafe();
                    var newStatus = _engine.GetEngineStatus();
                    EmitEvent("engine_status", newStatus);
                    return new Dictionary<string, object>
                    {
                        { "sha256", actualSha },
                        { "engineStatus", newStatus }
                    };
                }

                case "getCuratedRepos":
                {
                    var curated = new[]
                    {
                        new { repo = "Genymobile/scrcpy", cat = "Engine" },
                        new { repo = "barry-ran/QtScrcpy", cat = "Scrcpy GUI" },
                        new { repo = "SimonAKing/scrcpy-gui", cat = "Scrcpy GUI" },
                        new { repo = "NetrisTV/ws-scrcpy", cat = "Web Scrcpy" },
                        new { repo = "topjohnwu/Magisk", cat = "Android Tool" },
                        new { repo = "termux/termux-app", cat = "Android App" },
                        new { repo = "F-Droid/fdroidclient", cat = "Android App" },
                        new { repo = "revanced/revanced-manager", cat = "Android Tool" }
                    };
                    var list = new List<GitHubRepoInfo>();
                    foreach (var item in curated)
                    {
                        try
                        {
                            var info = await _github.GetRepoInfoAsync(item.repo, item.cat);
                            list.Add(info);
                        }
                        catch
                        {
                            list.Add(new GitHubRepoInfo
                            {
                                FullName = item.repo,
                                Name = item.repo.Split('/')[1],
                                Description = "GitHub repository " + item.repo,
                                HtmlUrl = "https://github.com/" + item.repo,
                                Category = item.cat,
                                Language = "GitHub"
                            });
                        }
                    }
                    return list;
                }

                case "searchGitHubRepos":
                {
                    var q = JsonHelper.GetString(payload, "query", "scrcpy");
                    EmitLog("GITHUB", "Searching GitHub repositories for: " + q);
                    return await _github.SearchRepositoriesAsync(q);
                }

                case "getRepoReleases":
                {
                    var ownerRepo = JsonHelper.GetString(payload, "fullName", "");
                    if (string.IsNullOrWhiteSpace(ownerRepo)) throw new Exception("Repository name required.");
                    return await _github.GetRepoReleasesAsync(ownerRepo, 8);
                }

                case "downloadGitHubAsset":
                {
                    var url = JsonHelper.GetString(payload, "downloadUrl", "");
                    var fileName = Path.GetFileName(JsonHelper.GetString(payload, "fileName", "asset.bin"));
                    var flashToPhone = JsonHelper.GetBool(payload, "flashToPhone", false);
                    var serial = JsonHelper.GetString(payload, "serial", "");

                    var downloadsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "ScrcpyGui_GitHub");
                    Directory.CreateDirectory(downloadsDir);
                    var destPath = Path.Combine(downloadsDir, fileName);

                    EmitLog("GITHUB", "Downloading asset " + fileName + " from GitHub...");
                    await _github.DownloadFileAsync(url, destPath, (pct, bytes, total, stage) =>
                    {
                        EmitEvent("github_progress", new Dictionary<string, object>
                        {
                            { "percent", pct },
                            { "downloadedBytes", bytes },
                            { "totalBytes", total },
                            { "stage", stage },
                            { "tagName", fileName }
                        });
                    });
                    EmitLog("GITHUB", "Saved asset to: " + destPath);

                    string flashOutput = "";
                    if (flashToPhone && string.Equals(Path.GetExtension(destPath), ".apk", StringComparison.OrdinalIgnoreCase))
                    {
                        flashOutput = await _engine.InstallOrPushFileAsync(serial, destPath);
                    }

                    return new Dictionary<string, object>
                    {
                        { "path", destPath },
                        { "flashOutput", flashOutput }
                    };
                }

                case "openExternalUrl":
                {
                    var url = JsonHelper.GetString(payload, "url", "");
                    if (!string.IsNullOrWhiteSpace(url) &&
                        (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                         url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
                    {
                        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                        return true;
                    }
                    throw new Exception("Invalid URL scheme.");
                }

                case "exportReport":
                {
                    var status = _engine.GetEngineStatus();
                    List<string> lines;
                    lock (_logLock)
                    {
                        lines = new List<string>(_consoleHistory);
                    }
                    var reportText = string.Join("\r\n", new[]
                    {
                        "=== SCRCPY GUI DIAGNOSTIC REPORT ===",
                        "Timestamp: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                        "Engine Dir: " + status.EngineDir,
                        "Scrcpy Version: " + status.Version,
                        "--- Console History ---",
                        string.Join("\r\n", lines.ToArray())
                    });

                    var dlg = new Microsoft.Win32.SaveFileDialog();
                    dlg.Title = "Save Diagnostic Report";
                    dlg.Filter = "Text Report (*.txt)|*.txt|Log File (*.log)|*.log";
                    dlg.FileName = "scrcpy_gui_report_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt";
                    if (dlg.ShowDialog(this) == true)
                    {
                        File.WriteAllText(dlg.FileName, reportText);
                        EmitLog("SYSTEM", "Diagnostic report saved to: " + dlg.FileName);
                        return dlg.FileName;
                    }
                    return "Cancelled";
                }

                default:
                    throw new Exception("Unknown action: " + action);
            }
        }

        private LaunchOptions ParseLaunchOptions(Dictionary<string, object> p)
        {
            var o = new LaunchOptions();
            o.Serial = JsonHelper.GetString(p, "serial", "");
            o.DeviceName = JsonHelper.GetString(p, "deviceName", "");
            o.CaptureSource = JsonHelper.GetString(p, "captureSource", "screen");
            o.HidKeyboard = JsonHelper.GetBool(p, "hidKeyboard", false);
            o.HidMouse = JsonHelper.GetBool(p, "hidMouse", false);
            o.OtgMode = JsonHelper.GetBool(p, "otgMode", false);
            o.Resolution = JsonHelper.GetString(p, "resolution", "Original");
            o.Codec = JsonHelper.GetString(p, "codec", "H.264");
            o.Fps = JsonHelper.GetString(p, "fps", "120");
            o.Rotation = JsonHelper.GetString(p, "rotation", "0°");
            o.Renderer = JsonHelper.GetString(p, "renderer", "Auto");
            o.Vsync = JsonHelper.GetBool(p, "vsync", false);
            o.IgnoreEncoderConstraints = JsonHelper.GetBool(p, "ignoreEncoderConstraints", false);
            o.BitrateMbps = JsonHelper.GetInt(p, "bitrateMbps", 40);

            o.CameraFacing = JsonHelper.GetString(p, "cameraFacing", "back");
            o.CameraSize = JsonHelper.GetString(p, "cameraSize", "");
            o.CameraFps = JsonHelper.GetString(p, "cameraFps", "auto");
            o.CameraTorch = JsonHelper.GetBool(p, "cameraTorch", false);

            o.VirtualDisplaySize = JsonHelper.GetString(p, "virtualDisplaySize", "1920x1080/320");
            o.StartApp = JsonHelper.GetString(p, "startApp", "");
            o.FlexDisplay = JsonHelper.GetBool(p, "flexDisplay", true);
            o.KeepVirtualApps = JsonHelper.GetBool(p, "keepVirtualApps", false);

            o.StayAwake = JsonHelper.GetBool(p, "stayAwake", false);
            o.KeepActive = JsonHelper.GetBool(p, "keepActive", false);
            o.ScreenOff = JsonHelper.GetBool(p, "screenOff", false);
            o.ForwardAudio = JsonHelper.GetBool(p, "forwardAudio", true);
            o.AudioCodec = JsonHelper.GetString(p, "audioCodec", "AUTOMATIC");
            o.AudioSource = JsonHelper.GetString(p, "audioSource", "output");
            o.AlwaysOnTop = JsonHelper.GetBool(p, "alwaysOnTop", false);
            o.Fullscreen = JsonHelper.GetBool(p, "fullscreen", false);
            o.Borderless = JsonHelper.GetBool(p, "borderless", false);
            o.RememberWindowPosition = JsonHelper.GetBool(p, "rememberWindowPosition", true);
            o.RecordFeed = JsonHelper.GetBool(p, "recordFeed", false);
            o.RecordPath = JsonHelper.GetString(p, "recordPath", _config.RecordPath);
            return o;
        }
    }
}
