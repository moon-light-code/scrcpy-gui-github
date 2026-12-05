using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace ScrcpyGui
{
    public class GitHubService
    {
        private readonly HttpClient _http;
        private string _token;

        static GitHubService()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        public GitHubService(string token)
        {
            _token = token ?? "";
            var handler = new HttpClientHandler();
            handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            _http = new HttpClient(handler);
            _http.Timeout = TimeSpan.FromSeconds(120);
            _http.DefaultRequestHeaders.UserAgent.Clear();
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("ScrcpyGui-Desktop/4.2.0");
            _http.DefaultRequestHeaders.Accept.Clear();
            _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        }

        public void SetToken(string token)
        {
            _token = token ?? "";
        }

        private async Task<string> GetStringAsync(string url)
        {
            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                if (!string.IsNullOrWhiteSpace(_token))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token.Trim());
                }
                using (var resp = await _http.SendAsync(req).ConfigureAwait(false))
                {
                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                    {
                        if ((int)resp.StatusCode == 403 || (int)resp.StatusCode == 429)
                        {
                            throw new Exception("GitHub API rate limit reached (HTTP " + (int)resp.StatusCode + "). Add an optional GitHub token in GitHub Hub Settings or retry shortly.");
                        }
                        throw new Exception("GitHub API error HTTP " + (int)resp.StatusCode + ": " + resp.ReasonPhrase);
                    }
                    return body;
                }
            }
        }

        public async Task<List<GitHubReleaseInfo>> GetRepoReleasesAsync(string ownerRepo, int perPage)
        {
            var url = string.Format("https://api.github.com/repos/{0}/releases?per_page={1}", ownerRepo, perPage);
            var json = await GetStringAsync(url).ConfigureAwait(false);
            var rawList = JsonHelper.Deserialize<List<Dictionary<string, object>>>(json);
            var result = new List<GitHubReleaseInfo>();

            if (rawList == null)
            {
                return result;
            }

            foreach (var item in rawList)
            {
                var rel = new GitHubReleaseInfo();
                rel.TagName = JsonHelper.GetString(item, "tag_name", "");
                rel.Name = JsonHelper.GetString(item, "name", rel.TagName);
                rel.Body = JsonHelper.GetString(item, "body", "");
                rel.HtmlUrl = JsonHelper.GetString(item, "html_url", "");
                rel.PublishedAt = JsonHelper.GetString(item, "published_at", "");
                rel.Prerelease = JsonHelper.GetBool(item, "prerelease", false);
                rel.ExpectedWin64Sha256 = ExtractWin64Sha256(rel.Body, rel.TagName);

                object assetsObj;
                if (item.TryGetValue("assets", out assetsObj) && assetsObj is System.Collections.ArrayList)
                {
                    var assetsList = (System.Collections.ArrayList)assetsObj;
                    foreach (var assetRaw in assetsList)
                    {
                        var assetDict = assetRaw as Dictionary<string, object>;
                        if (assetDict == null) continue;
                        var asset = new GitHubAssetInfo();
                        asset.Name = JsonHelper.GetString(assetDict, "name", "");
                        asset.DownloadUrl = JsonHelper.GetString(assetDict, "browser_download_url", "");
                        asset.ContentType = JsonHelper.GetString(assetDict, "content_type", "");
                        var digest = JsonHelper.GetString(assetDict, "digest", "");
                        if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                        {
                            asset.Sha256 = digest.Substring(7).Trim().ToLowerInvariant();
                            if (asset.Name.IndexOf("win64", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                asset.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                            {
                                rel.ExpectedWin64Sha256 = asset.Sha256;
                            }
                        }
                        else
                        {
                            asset.Sha256 = "";
                        }
                        long sizeVal = 0;
                        if (assetDict.ContainsKey("size") && assetDict["size"] != null)
                        {
                            long.TryParse(Convert.ToString(assetDict["size"]), out sizeVal);
                        }
                        asset.Size = sizeVal;
                        asset.DownloadCount = JsonHelper.GetInt(assetDict, "download_count", 0);
                        rel.Assets.Add(asset);
                    }
                }
                result.Add(rel);
            }

            return result;
        }

        private static string ExtractWin64Sha256(string body, string tagName)
        {
            if (string.IsNullOrWhiteSpace(body)) return "";
            var lines = body.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                if (line.IndexOf("win64", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var m = Regex.Match(line, @"\b([0-9a-fA-F]{64})\b");
                    if (m.Success)
                    {
                        return m.Groups[1].Value.ToLowerInvariant();
                    }
                }
            }
            return "";
        }

        public async Task<List<GitHubRepoInfo>> SearchRepositoriesAsync(string query)
        {
            var encoded = Uri.EscapeDataString(string.IsNullOrWhiteSpace(query) ? "scrcpy gui android" : query.Trim());
            var url = string.Format("https://api.github.com/search/repositories?q={0}&sort=stars&order=desc&per_page=15", encoded);
            var json = await GetStringAsync(url).ConfigureAwait(false);
            var root = JsonHelper.DeserializeDict(json);
            var list = new List<GitHubRepoInfo>();

            object itemsObj;
            if (root != null && root.TryGetValue("items", out itemsObj) && itemsObj is System.Collections.ArrayList)
            {
                var items = (System.Collections.ArrayList)itemsObj;
                foreach (var obj in items)
                {
                    var d = obj as Dictionary<string, object>;
                    if (d == null) continue;
                    var repo = new GitHubRepoInfo();
                    repo.FullName = JsonHelper.GetString(d, "full_name", "");
                    repo.Name = JsonHelper.GetString(d, "name", "");
                    repo.Description = JsonHelper.GetString(d, "description", "");
                    repo.HtmlUrl = JsonHelper.GetString(d, "html_url", "");
                    repo.Language = JsonHelper.GetString(d, "language", "N/A");
                    repo.Stars = JsonHelper.GetInt(d, "stargazers_count", 0);
                    repo.Forks = JsonHelper.GetInt(d, "forks_count", 0);
                    repo.UpdatedAt = JsonHelper.GetString(d, "updated_at", "");
                    repo.DefaultBranch = JsonHelper.GetString(d, "default_branch", "main");
                    repo.Category = "search";
                    list.Add(repo);
                }
            }
            return list;
        }

        public async Task<GitHubRepoInfo> GetRepoInfoAsync(string ownerRepo, string category)
        {
            var url = string.Format("https://api.github.com/repos/{0}", ownerRepo);
            var json = await GetStringAsync(url).ConfigureAwait(false);
            var d = JsonHelper.DeserializeDict(json);
            var repo = new GitHubRepoInfo();
            repo.FullName = JsonHelper.GetString(d, "full_name", ownerRepo);
            repo.Name = JsonHelper.GetString(d, "name", ownerRepo);
            repo.Description = JsonHelper.GetString(d, "description", "");
            repo.HtmlUrl = JsonHelper.GetString(d, "html_url", "https://github.com/" + ownerRepo);
            repo.Language = JsonHelper.GetString(d, "language", "");
            repo.Stars = JsonHelper.GetInt(d, "stargazers_count", 0);
            repo.Forks = JsonHelper.GetInt(d, "forks_count", 0);
            repo.UpdatedAt = JsonHelper.GetString(d, "updated_at", "");
            repo.DefaultBranch = JsonHelper.GetString(d, "default_branch", "main");
            repo.Category = category;
            return repo;
        }

        public async Task DownloadFileAsync(string url, string destinationPath, Action<int, long, long, string> onProgress)
        {
            var dir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                using (var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
                {
                    if (!resp.IsSuccessStatusCode)
                    {
                        throw new Exception("Download failed HTTP " + (int)resp.StatusCode + ": " + resp.ReasonPhrase);
                    }

                    long totalBytes = resp.Content.Headers.ContentLength.HasValue ? resp.Content.Headers.ContentLength.Value : -1;
                    long totalRead = 0;
                    var buffer = new byte[81920];
                    var lastTick = Environment.TickCount;

                    using (var stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var fs = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        int read;
                        while ((read = await stream.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
                        {
                            await fs.WriteAsync(buffer, 0, read).ConfigureAwait(false);
                            totalRead += read;
                            var now = Environment.TickCount;
                            if (now - lastTick > 100 || totalRead == totalBytes)
                            {
                                lastTick = now;
                                int pct = totalBytes > 0 ? (int)((totalRead * 100L) / totalBytes) : 0;
                                if (onProgress != null)
                                {
                                    onProgress(pct, totalRead, totalBytes, "downloading");
                                }
                            }
                        }
                    }
                }
            }
        }

        public static string ComputeSha256(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(filePath))
            {
                var hash = sha.ComputeHash(fs);
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }

        public async Task<string> DownloadAndInstallScrcpyAsync(
            string downloadUrl,
            string tagName,
            string expectedSha256,
            string targetEngineDir,
            Action<int, long, long, string> onProgress,
            Action<string> onLog,
            Action stopActiveEngineProcesses)
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "ScrcpyGui_Update_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            var zipPath = Path.Combine(tempRoot, "scrcpy.zip");
            var extractDir = Path.Combine(tempRoot, "extracted");

            try
            {
                if (onLog != null) onLog("Downloading " + tagName + " from GitHub...");
                await DownloadFileAsync(downloadUrl, zipPath, onProgress).ConfigureAwait(false);

                if (onProgress != null) onProgress(100, 0, 0, "verifying");
                var actualSha = ComputeSha256(zipPath);
                if (onLog != null) onLog("Computed SHA-256: " + actualSha);

                if (!string.IsNullOrWhiteSpace(expectedSha256))
                {
                    if (!string.Equals(actualSha, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        throw new Exception("SHA-256 verification failed! Expected " + expectedSha256 + " but got " + actualSha);
                    }
                    if (onLog != null) onLog("SHA-256 verified against GitHub release checksum.");
                }

                if (onProgress != null) onProgress(100, 0, 0, "extracting");
                if (onLog != null) onLog("Preparing target engine directory: " + targetEngineDir);

                if (stopActiveEngineProcesses != null)
                {
                    stopActiveEngineProcesses();
                }

                // Kill adb/scrcpy processes running out of targetEngineDir so DLLs/EXEs are unlocked
                KillProcessesInDirectory(targetEngineDir);
                await Task.Delay(350).ConfigureAwait(false);

                ZipFile.ExtractToDirectory(zipPath, extractDir);

                var sourceDir = extractDir;
                if (!File.Exists(Path.Combine(sourceDir, "scrcpy.exe")))
                {
                    var subDirs = Directory.GetDirectories(extractDir);
                    if (subDirs.Length == 1 && File.Exists(Path.Combine(subDirs[0], "scrcpy.exe")))
                    {
                        sourceDir = subDirs[0];
                    }
                }

                if (!File.Exists(Path.Combine(sourceDir, "scrcpy.exe")))
                {
                    throw new Exception("Extracted archive did not contain scrcpy.exe.");
                }

                Directory.CreateDirectory(targetEngineDir);
                CopyDirectoryOverwrite(sourceDir, targetEngineDir);

                if (onProgress != null) onProgress(100, 0, 0, "complete");
                if (onLog != null) onLog("Installed scrcpy " + tagName + " successfully to " + targetEngineDir);
                return actualSha;
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
                }
                catch { }
            }
        }

        private static void KillProcessesInDirectory(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            var fullDir = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
            foreach (var name in new[] { "scrcpy", "adb" })
            {
                try
                {
                    var procs = Process.GetProcessesByName(name);
                    foreach (var p in procs)
                    {
                        try
                        {
                            var path = p.MainModule != null ? p.MainModule.FileName : "";
                            if (!string.IsNullOrEmpty(path) &&
                                path.StartsWith(fullDir, StringComparison.OrdinalIgnoreCase))
                            {
                                p.Kill();
                                p.WaitForExit(2000);
                            }
                        }
                        catch { }
                        finally { p.Dispose(); }
                    }
                }
                catch { }
            }
        }

        private static void CopyDirectoryOverwrite(string sourceDir, string targetDir)
        {
            Directory.CreateDirectory(targetDir);
            foreach (var file in Directory.GetFiles(sourceDir))
            {
                var dest = Path.Combine(targetDir, Path.GetFileName(file));
                File.Copy(file, dest, true);
            }
            foreach (var subDir in Directory.GetDirectories(sourceDir))
            {
                var destSub = Path.Combine(targetDir, Path.GetFileName(subDir));
                CopyDirectoryOverwrite(subDir, destSub);
            }
        }
    }
}
