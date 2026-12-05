using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ScrcpyGui
{
    public class EngineManager
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        private readonly object _sessionsLock = new object();
        private readonly Dictionary<string, Process> _sessionProcesses = new Dictionary<string, Process>();
        private readonly Dictionary<string, SessionInfo> _sessionInfos = new Dictionary<string, SessionInfo>();

        public Action<string, string> OnLog;
        public Action<List<SessionInfo>> OnSessionsChanged;
        public Action<AppConfig> OnWindowPositionSaved;

        private readonly AppConfig _config;

        public EngineManager(AppConfig config)
        {
            _config = config;
        }

        private void Log(string category, string message)
        {
            if (OnLog != null)
            {
                OnLog(category, message);
            }
        }

        public string GetPreferredInstallDirectory()
        {
            if (!string.IsNullOrWhiteSpace(_config.CustomEnginePath) && Directory.Exists(_config.CustomEnginePath))
            {
                return _config.CustomEnginePath;
            }

            var parentDir = Directory.GetParent(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'));
            if (parentDir != null)
            {
                var parentEngine = Path.Combine(parentDir.FullName, "engine");
                if (Directory.Exists(parentEngine) && IsDirectoryWritable(parentEngine))
                {
                    return parentEngine;
                }
            }

            var portableDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "engine");
            if (IsDirectoryWritable(AppDomain.CurrentDomain.BaseDirectory))
            {
                return portableDir;
            }

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ScrcpyGui",
                "engine");
        }

        private static bool IsDirectoryWritable(string dir)
        {
            try
            {
                var probe = Path.Combine(dir, ".write_test_" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public EngineStatus GetEngineStatus()
        {
            var status = new EngineStatus();
            var candidates = new List<string>();

            if (!string.IsNullOrWhiteSpace(_config.CustomEnginePath))
            {
                candidates.Add(_config.CustomEnginePath);
            }
            candidates.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "engine"));
            var parentDir = Directory.GetParent(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'));
            if (parentDir != null)
            {
                candidates.Add(Path.Combine(parentDir.FullName, "engine"));
            }
            candidates.Add(AppDomain.CurrentDomain.BaseDirectory);
            candidates.Add(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ScrcpyGui",
                "engine"));

            string foundDir = "";
            foreach (var dir in candidates)
            {
                if (!string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, "scrcpy.exe")))
                {
                    foundDir = dir;
                    break;
                }
            }

            if (string.IsNullOrEmpty(foundDir))
            {
                status.Ready = false;
                status.EngineDir = GetPreferredInstallDirectory();
                status.Version = "Not Installed";
                return status;
            }

            status.EngineDir = foundDir;
            status.ScrcpyPath = Path.Combine(foundDir, "scrcpy.exe");
            var adbInDir = Path.Combine(foundDir, "adb.exe");
            status.AdbPath = File.Exists(adbInDir) ? adbInDir : "adb";

            var verOut = RunCommandCapture(status.ScrcpyPath, "--version", foundDir, 4000);
            status.RawVersionOutput = verOut ?? "";
            var m = Regex.Match(status.RawVersionOutput, @"scrcpy\s+([0-9]+\.[0-9]+(?:\.[0-9]+)?)", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                status.Version = "v" + m.Groups[1].Value;
                status.Ready = true;
            }
            else if (File.Exists(status.ScrcpyPath))
            {
                status.Version = !string.IsNullOrWhiteSpace(_config.InstalledScrcpyVersion) ? _config.InstalledScrcpyVersion : "Installed";
                status.Ready = true;
            }

            return status;
        }

        private string RunCommandCapture(string exePath, string args, string workingDir, int timeoutMs)
        {
            try
            {
                var psi = new ProcessStartInfo();
                psi.FileName = exePath;
                psi.Arguments = args;
                psi.WorkingDirectory = string.IsNullOrEmpty(workingDir) ? AppDomain.CurrentDomain.BaseDirectory : workingDir;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;

                using (var proc = Process.Start(psi))
                {
                    var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                    var stderrTask = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(timeoutMs))
                    {
                        try { proc.Kill(); } catch { }
                    }
                    Task.WaitAll(new Task[] { stdoutTask, stderrTask }, 1000);
                    return (stdoutTask.Result + "\n" + stderrTask.Result).Trim();
                }
            }
            catch (Exception ex)
            {
                return "ERROR: " + ex.Message;
            }
        }

        public async Task<List<DeviceInfo>> GetDevicesAsync()
        {
            return await Task.Run(() =>
            {
                var devices = new List<DeviceInfo>();
                var status = GetEngineStatus();
                if (!status.Ready || string.IsNullOrEmpty(status.AdbPath) || !File.Exists(status.AdbPath))
                {
                    return devices;
                }

                var output = RunCommandCapture(status.AdbPath, "devices -l", status.EngineDir, 5000);
                var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var rawLine in lines)
                {
                    var line = rawLine.Trim();
                    if (line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase) ||
                        line.StartsWith("* daemon", StringComparison.OrdinalIgnoreCase) ||
                        line.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var parts = Regex.Split(line, @"\s+");
                    if (parts.Length < 2) continue;

                    var serial = parts[0];
                    var state = parts[1];
                    var dev = new DeviceInfo();
                    dev.Serial = serial;
                    dev.State = state;
                    dev.Ready = string.Equals(state, "device", StringComparison.OrdinalIgnoreCase);
                    dev.Transport = (serial.Contains(":") || serial.Contains("._adb-tls-connect.")) ? "WIFI" : "USB";

                    var modelMatch = Regex.Match(line, @"model:([^\s]+)");
                    dev.Model = modelMatch.Success ? modelMatch.Groups[1].Value.Replace('_', ' ') : serial;
                    dev.Manufacturer = "";
                    dev.DisplayName = dev.Model;

                    if (dev.Ready)
                    {
                        try
                        {
                            var mfg = RunCommandCapture(status.AdbPath, string.Format("-s \"{0}\" shell getprop ro.product.manufacturer", serial), status.EngineDir, 2000).Trim();
                            var mdl = RunCommandCapture(status.AdbPath, string.Format("-s \"{0}\" shell getprop ro.product.model", serial), status.EngineDir, 2000).Trim();
                            if (!string.IsNullOrWhiteSpace(mdl) && !mdl.StartsWith("ERROR:"))
                            {
                                dev.Model = mdl;
                            }
                            if (!string.IsNullOrWhiteSpace(mfg) && !mfg.StartsWith("ERROR:"))
                            {
                                dev.Manufacturer = mfg;
                                if (!dev.Model.StartsWith(mfg, StringComparison.OrdinalIgnoreCase))
                                {
                                    dev.DisplayName = mfg.ToLowerInvariant() + " " + dev.Model;
                                }
                                else
                                {
                                    dev.DisplayName = dev.Model;
                                }
                            }
                        }
                        catch { }
                    }
                    else
                    {
                        dev.DisplayName = dev.Model + " (" + state + ")";
                    }

                    devices.Add(dev);
                }
                return devices;
            }).ConfigureAwait(false);
        }

        public async Task<string> KillAdbAsync()
        {
            return await Task.Run(() =>
            {
                var status = GetEngineStatus();
                if (!File.Exists(status.AdbPath))
                {
                    throw new Exception("adb.exe not found in engine directory.");
                }
                Log("ADB", "Stopping ADB server (adb kill-server)...");
                var res = RunCommandCapture(status.AdbPath, "kill-server", status.EngineDir, 6000);
                Log("ADB", string.IsNullOrWhiteSpace(res) ? "ADB server stopped." : res);
                return res;
            }).ConfigureAwait(false);
        }

        public async Task<string> EnableTcpIpAsync(string serial, int port)
        {
            return await Task.Run(() =>
            {
                var status = GetEngineStatus();
                if (!File.Exists(status.AdbPath)) throw new Exception("adb.exe not found.");
                var args = string.IsNullOrWhiteSpace(serial)
                    ? "tcpip " + port
                    : string.Format("-s \"{0}\" tcpip {1}", serial, port);
                Log("ADB", "Enabling TCP/IP mode on port " + port + "...");
                var res = RunCommandCapture(status.AdbPath, args, status.EngineDir, 8000);
                Log("ADB", res);
                return res;
            }).ConfigureAwait(false);
        }

        public async Task<string> ConnectWirelessAsync(string address)
        {
            return await Task.Run(() =>
            {
                var status = GetEngineStatus();
                if (!File.Exists(status.AdbPath)) throw new Exception("adb.exe not found.");
                var cleanAddr = (address ?? "").Trim();
                if (string.IsNullOrEmpty(cleanAddr)) throw new Exception("Please enter an IP:Port (e.g. 192.168.1.50:5555).");
                if (!cleanAddr.Contains(":")) cleanAddr += ":5555";
                Log("ADB", "Connecting wirelessly to " + cleanAddr + "...");
                var res = RunCommandCapture(status.AdbPath, string.Format("connect \"{0}\"", cleanAddr), status.EngineDir, 10000);
                Log("ADB", res);
                return res;
            }).ConfigureAwait(false);
        }

        public async Task<string> PairWirelessAsync(string address, string code)
        {
            return await Task.Run(() =>
            {
                var status = GetEngineStatus();
                if (!File.Exists(status.AdbPath)) throw new Exception("adb.exe not found.");
                var cleanAddr = (address ?? "").Trim();
                var cleanCode = (code ?? "").Trim();
                if (string.IsNullOrEmpty(cleanAddr) || string.IsNullOrEmpty(cleanCode))
                {
                    throw new Exception("Both pairing IP:Port and 6-digit pairing code are required.");
                }
                Log("ADB", "Pairing with " + cleanAddr + "...");
                var res = RunCommandCapture(status.AdbPath, string.Format("pair \"{0}\" \"{1}\"", cleanAddr, cleanCode), status.EngineDir, 12000);
                Log("ADB", res);
                return res;
            }).ConfigureAwait(false);
        }

        public async Task<string> InstallOrPushFileAsync(string serial, string filePath)
        {
            return await Task.Run(() =>
            {
                var status = GetEngineStatus();
                if (!File.Exists(status.AdbPath)) throw new Exception("adb.exe not found.");
                if (!File.Exists(filePath)) throw new Exception("File not found: " + filePath);

                var serialPrefix = string.IsNullOrWhiteSpace(serial) ? "" : string.Format("-s \"{0}\" ", serial);
                var isApk = string.Equals(Path.GetExtension(filePath), ".apk", StringComparison.OrdinalIgnoreCase);
                var args = isApk
                    ? string.Format("{0}install -r \"{1}\"", serialPrefix, filePath)
                    : string.Format("{0}push \"{1}\" /sdcard/Download/", serialPrefix, filePath);

                Log("ADB", (isApk ? "Installing APK: " : "Pushing file to /sdcard/Download/: ") + Path.GetFileName(filePath));
                var res = RunCommandCapture(status.AdbPath, args, status.EngineDir, 120000);
                Log("ADB", string.IsNullOrWhiteSpace(res) ? "Transfer completed." : res);
                return res;
            }).ConfigureAwait(false);
        }

        public async Task<string> QueryScrcpyListAsync(string serial, string flag)
        {
            return await Task.Run(() =>
            {
                var status = GetEngineStatus();
                if (!status.Ready) throw new Exception("scrcpy engine is not installed.");
                var args = string.IsNullOrWhiteSpace(serial)
                    ? flag
                    : string.Format("-s \"{0}\" {1}", serial, flag);
                return RunCommandCapture(status.ScrcpyPath, args, status.EngineDir, 10000);
            }).ConfigureAwait(false);
        }

        public string BuildScrcpyArguments(LaunchOptions opts, out string recordFilePath)
        {
            recordFilePath = "";
            var args = new List<string>();

            if (!string.IsNullOrWhiteSpace(opts.Serial))
            {
                args.Add(string.Format("-s \"{0}\"", opts.Serial));
            }

            if (opts.OtgMode)
            {
                args.Add("--otg");
                if (!opts.HidKeyboard) args.Add("--keyboard=disabled");
                if (!opts.HidMouse) args.Add("--mouse=disabled");
                return string.Join(" ", args.ToArray());
            }

            var source = (opts.CaptureSource ?? "screen").ToLowerInvariant();
            if (source == "camera")
            {
                args.Add("--video-source=camera");
                if (!string.IsNullOrWhiteSpace(opts.CameraFacing) && opts.CameraFacing != "auto")
                {
                    args.Add("--camera-facing=" + opts.CameraFacing);
                }
                if (!string.IsNullOrWhiteSpace(opts.CameraSize))
                {
                    args.Add("--camera-size=" + opts.CameraSize.Trim());
                }
                if (!string.IsNullOrWhiteSpace(opts.CameraFps) && opts.CameraFps != "auto")
                {
                    args.Add("--camera-fps=" + opts.CameraFps.Trim());
                }
                if (opts.CameraTorch)
                {
                    args.Add("--camera-torch");
                }
            }
            else if (source == "desktop")
            {
                if (!string.IsNullOrWhiteSpace(opts.VirtualDisplaySize) && opts.VirtualDisplaySize != "auto")
                {
                    args.Add("--new-display=" + opts.VirtualDisplaySize.Trim());
                }
                else
                {
                    args.Add("--new-display");
                }
                if (opts.FlexDisplay)
                {
                    args.Add("--flex-display");
                }
                if (opts.KeepVirtualApps)
                {
                    args.Add("--no-vd-destroy-content");
                }
                if (!string.IsNullOrWhiteSpace(opts.StartApp))
                {
                    args.Add(string.Format("--start-app=\"{0}\"", opts.StartApp.Trim()));
                }
            }

            if (opts.HidKeyboard) args.Add("--keyboard=uhid");
            if (opts.HidMouse) args.Add("--mouse=uhid");

            if (!string.IsNullOrWhiteSpace(opts.Resolution) &&
                !string.Equals(opts.Resolution, "Original", StringComparison.OrdinalIgnoreCase) &&
                opts.Resolution != "0")
            {
                args.Add("--max-size=" + opts.Resolution.Trim());
            }

            if (!string.IsNullOrWhiteSpace(opts.Codec))
            {
                var c = opts.Codec.ToLowerInvariant().Replace(".", "");
                args.Add("--video-codec=" + c);
            }

            if (!string.IsNullOrWhiteSpace(opts.Fps) &&
                !string.Equals(opts.Fps, "Unlimited", StringComparison.OrdinalIgnoreCase) &&
                opts.Fps != "0")
            {
                args.Add("--max-fps=" + opts.Fps.Trim());
            }

            if (!string.IsNullOrWhiteSpace(opts.Rotation) && opts.Rotation != "0" && opts.Rotation != "0°")
            {
                var rot = opts.Rotation.Replace("°", "").Trim();
                args.Add("--orientation=" + rot);
            }

            if (!string.IsNullOrWhiteSpace(opts.Renderer))
            {
                var r = opts.Renderer.ToLowerInvariant();
                if (r == "d3d11va")
                {
                    args.Add("--hwdec=d3d11va");
                    args.Add("--render-driver=direct3d");
                }
                else if (r == "direct3d")
                {
                    args.Add("--render-driver=direct3d");
                }
                else if (r == "opengl")
                {
                    args.Add("--render-driver=opengl");
                }
                else if (r == "software")
                {
                    args.Add("--hwdec=disabled");
                    args.Add("--render-driver=software");
                }
            }

            if (opts.IgnoreEncoderConstraints)
            {
                args.Add("--ignore-video-encoder-constraints");
            }

            if (opts.BitrateMbps > 0)
            {
                args.Add("--video-bit-rate=" + opts.BitrateMbps + "M");
            }

            if (opts.StayAwake) args.Add("--stay-awake");
            if (opts.KeepActive) args.Add("--keep-active");
            if (opts.ScreenOff) args.Add("--turn-screen-off");

            if (!opts.ForwardAudio)
            {
                args.Add("--no-audio");
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(opts.AudioCodec) &&
                    !string.Equals(opts.AudioCodec, "automatic", StringComparison.OrdinalIgnoreCase))
                {
                    args.Add("--audio-codec=" + opts.AudioCodec.ToLowerInvariant());
                }
                if (!string.IsNullOrWhiteSpace(opts.AudioSource) &&
                    !string.Equals(opts.AudioSource, "output", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.Equals(opts.AudioSource, "playback-dup", StringComparison.OrdinalIgnoreCase))
                    {
                        args.Add("--audio-source=playback");
                        args.Add("--audio-dup");
                    }
                    else
                    {
                        args.Add("--audio-source=" + opts.AudioSource.ToLowerInvariant());
                    }
                }
            }

            if (opts.AlwaysOnTop) args.Add("--always-on-top");
            if (opts.Fullscreen) args.Add("--fullscreen");
            if (opts.Borderless) args.Add("--window-borderless");

            if (opts.RememberWindowPosition && _config.LastWindowX >= 0 && _config.LastWindowY >= 0)
            {
                args.Add("--window-x=" + _config.LastWindowX);
                args.Add("--window-y=" + _config.LastWindowY);
                if (_config.LastWindowWidth > 100 && _config.LastWindowHeight > 100)
                {
                    args.Add("--window-width=" + _config.LastWindowWidth);
                    args.Add("--window-height=" + _config.LastWindowHeight);
                }
            }

            if (opts.RecordFeed)
            {
                var recDir = !string.IsNullOrWhiteSpace(opts.RecordPath)
                    ? opts.RecordPath
                    : Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
                if (!Directory.Exists(recDir)) Directory.CreateDirectory(recDir);
                var safeSerial = Regex.Replace(opts.Serial ?? "device", @"[^a-zA-Z0-9_-]", "_");
                var fileName = string.Format("scrcpy_{0}_{1}.mp4", safeSerial, DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                recordFilePath = Path.Combine(recDir, fileName);
                args.Add(string.Format("--record=\"{0}\"", recordFilePath));
            }

            var winTitle = string.Format("SCRCPY // {0}", string.IsNullOrWhiteSpace(opts.DeviceName) ? (opts.Serial ?? "Android") : opts.DeviceName);
            args.Add(string.Format("--window-title=\"{0}\"", winTitle));

            return string.Join(" ", args.ToArray());
        }

        public SessionInfo StartMission(LaunchOptions opts)
        {
            var status = GetEngineStatus();
            if (!status.Ready)
            {
                throw new Exception("scrcpy engine is not installed. Open GitHub Hub to download scrcpy from Genymobile/scrcpy.");
            }

            string recordPath;
            var cliArgs = BuildScrcpyArguments(opts, out recordPath);
            var id = Guid.NewGuid().ToString("N").Substring(0, 8);

            Log("SYSTEM", "Initializing scrcpy session for " + (string.IsNullOrWhiteSpace(opts.Serial) ? "default device" : opts.Serial) + "...");
            Log("SYSTEM", "Starting " + (opts.CaptureSource ?? "Screen") + " Mirroring session...");
            if (!string.IsNullOrEmpty(recordPath))
            {
                Log("SYSTEM", "Recording feed to: " + recordPath);
            }
            Log("SCRCPY", "Command: scrcpy.exe " + cliArgs);

            var psi = new ProcessStartInfo();
            psi.FileName = status.ScrcpyPath;
            psi.Arguments = cliArgs;
            psi.WorkingDirectory = status.EngineDir;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            if (opts.Vsync)
            {
                psi.EnvironmentVariables["SDL_RENDER_VSYNC"] = "1";
            }

            var proc = new Process();
            proc.StartInfo = psi;
            proc.EnableRaisingEvents = true;

            proc.OutputDataReceived += (s, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data)) Log("SCRCPY", e.Data);
            };
            proc.ErrorDataReceived += (s, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data)) Log("SCRCPY", e.Data);
            };

            var info = new SessionInfo();
            info.Id = id;
            info.Serial = opts.Serial ?? "";
            info.DeviceName = opts.DeviceName ?? opts.Serial ?? "Android";
            info.CaptureSource = opts.CaptureSource ?? "screen";
            info.CommandLine = "scrcpy.exe " + cliArgs;
            info.StartedAt = DateTime.Now.ToString("HH:mm:ss");

            proc.Exited += (s, e) =>
            {
                int exitCode = 0;
                try { exitCode = proc.ExitCode; } catch { }
                lock (_sessionsLock)
                {
                    _sessionProcesses.Remove(id);
                    _sessionInfos.Remove(id);
                }
                Log("SYSTEM", string.Format("Session {0} ended (exit code {1}).", id, exitCode));
                BroadcastSessions();
                try { proc.Dispose(); } catch { }
            };

            if (!proc.Start())
            {
                throw new Exception("Failed to start scrcpy.exe process.");
            }

            info.ProcessId = proc.Id;
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            lock (_sessionsLock)
            {
                _sessionProcesses[id] = proc;
                _sessionInfos[id] = info;
            }

            if (opts.RememberWindowPosition)
            {
                StartWindowPositionTracker(id, proc);
            }

            BroadcastSessions();
            return info;
        }

        private void StartWindowPositionTracker(string sessionId, Process proc)
        {
            Task.Run(async () =>
            {
                while (true)
                {
                    await Task.Delay(1200).ConfigureAwait(false);
                    try
                    {
                        if (proc.HasExited) break;
                        proc.Refresh();
                        var hWnd = proc.MainWindowHandle;
                        if (hWnd != IntPtr.Zero)
                        {
                            RECT rect;
                            if (GetWindowRect(hWnd, out rect))
                            {
                                int w = rect.Right - rect.Left;
                                int h = rect.Bottom - rect.Top;
                                if (w > 120 && h > 120 && rect.Left > -30000 && rect.Top > -30000)
                                {
                                    _config.LastWindowX = rect.Left;
                                    _config.LastWindowY = rect.Top;
                                    _config.LastWindowWidth = w;
                                    _config.LastWindowHeight = h;
                                    if (OnWindowPositionSaved != null) OnWindowPositionSaved(_config);
                                }
                            }
                        }
                    }
                    catch
                    {
                        break;
                    }
                }
            });
        }

        public void StopMission(string sessionId)
        {
            lock (_sessionsLock)
            {
                if (string.IsNullOrWhiteSpace(sessionId))
                {
                    foreach (var kv in new List<KeyValuePair<string, Process>>(_sessionProcesses))
                    {
                        TryStopProcess(kv.Value);
                    }
                }
                else
                {
                    Process proc;
                    if (_sessionProcesses.TryGetValue(sessionId, out proc))
                    {
                        TryStopProcess(proc);
                    }
                }
            }
        }

        private static void TryStopProcess(Process proc)
        {
            try
            {
                if (!proc.HasExited)
                {
                    if (!proc.CloseMainWindow())
                    {
                        proc.Kill();
                    }
                    else if (!proc.WaitForExit(1500))
                    {
                        proc.Kill();
                    }
                }
            }
            catch { }
        }

        public List<SessionInfo> GetActiveSessions()
        {
            lock (_sessionsLock)
            {
                return new List<SessionInfo>(_sessionInfos.Values);
            }
        }

        private void BroadcastSessions()
        {
            if (OnSessionsChanged != null)
            {
                OnSessionsChanged(GetActiveSessions());
            }
        }

        public async Task<string> ExecuteShortcutAsync(string serial, string key)
        {
            return await Task.Run(() =>
            {
                var k = (key ?? "").ToUpperInvariant();
                var status = GetEngineStatus();

                // If active scrcpy session exists, try focusing window for window shortcuts (F, O, R, V)
                Process activeProc = null;
                lock (_sessionsLock)
                {
                    foreach (var kv in _sessionInfos)
                    {
                        if (string.IsNullOrWhiteSpace(serial) || kv.Value.Serial == serial)
                        {
                            _sessionProcesses.TryGetValue(kv.Key, out activeProc);
                            break;
                        }
                    }
                }

                if (k == "F" || k == "O" || k == "V")
                {
                    if (activeProc != null && !activeProc.HasExited && activeProc.MainWindowHandle != IntPtr.Zero)
                    {
                        SetForegroundWindow(activeProc.MainWindowHandle);
                        Thread.Sleep(80);
                        System.Windows.Forms.SendKeys.SendWait("%" + k.ToLowerInvariant());
                        Log("SHORTCUT", "Sent Alt+" + k + " to active scrcpy window.");
                        return "Sent Alt+" + k;
                    }
                }

                if (!File.Exists(status.AdbPath))
                {
                    return "No active session or ADB available.";
                }

                var sPrefix = string.IsNullOrWhiteSpace(serial) ? "" : string.Format("-s \"{0}\" ", serial);
                string keyCode = "";
                if (k == "H") keyCode = "KEYCODE_HOME";
                else if (k == "B") keyCode = "KEYCODE_BACK";
                else if (k == "S") keyCode = "KEYCODE_APP_SWITCH";
                else if (k == "P") keyCode = "KEYCODE_POWER";
                else if (k == "O") keyCode = "KEYCODE_SLEEP";
                else if (k == "V")
                {
                    if (activeProc != null && !activeProc.HasExited)
                    {
                        SetForegroundWindow(activeProc.MainWindowHandle);
                    }
                    keyCode = "KEYCODE_PASTE";
                }
                else if (k == "R")
                {
                    if (activeProc != null && !activeProc.HasExited && activeProc.MainWindowHandle != IntPtr.Zero)
                    {
                        SetForegroundWindow(activeProc.MainWindowHandle);
                        Thread.Sleep(80);
                        System.Windows.Forms.SendKeys.SendWait("%r");
                        Log("SHORTCUT", "Sent Alt+R (Rotate) to scrcpy window.");
                        return "Sent Alt+R";
                    }
                    var curRot = RunCommandCapture(status.AdbPath, sPrefix + "shell settings get system user_rotation", status.EngineDir, 3000).Trim();
                    int rotInt;
                    int.TryParse(curRot, out rotInt);
                    int nextRot = (rotInt + 1) % 4;
                    RunCommandCapture(status.AdbPath, sPrefix + "shell settings put system accelerometer_rotation 0", status.EngineDir, 3000);
                    RunCommandCapture(status.AdbPath, sPrefix + "shell settings put system user_rotation " + nextRot, status.EngineDir, 3000);
                    Log("SHORTCUT", "Rotated device via ADB user_rotation=" + nextRot);
                    return "Rotated device";
                }
                else if (k == "F")
                {
                    Log("SHORTCUT", "Press Alt+F or F11 inside the scrcpy window to toggle Fullscreen.");
                    return "Shortcut hint logged";
                }

                if (!string.IsNullOrEmpty(keyCode))
                {
                    var res = RunCommandCapture(status.AdbPath, sPrefix + "shell input keyevent " + keyCode, status.EngineDir, 4000);
                    Log("SHORTCUT", "Executed " + keyCode + " (" + k + ")");
                    return res;
                }
                return "Unknown shortcut";
            }).ConfigureAwait(false);
        }
    }
}
