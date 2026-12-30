using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace RBX_Alt_Manager.Classes
{
    internal static class ChromiumInstaller
    {
        private const string VersionsUrl = "https://googlechromelabs.github.io/chrome-for-testing/last-known-good-versions-with-downloads.json";
        private const string CatalogHost = "googlechromelabs.github.io";
        private const string ManifestFile = "version.json";
        private const string ArchiveFile = "download.zip";

        private static readonly string[] ArchiveHosts = { "storage.googleapis.com", "edgedl.me.gvt1.com" };
        private static readonly (string Name, long MinSize)[] RequiredFiles =
        {
            ("chrome.exe", 1024 * 1024),
            ("chrome.dll", 20 * 1024 * 1024),
            ("resources.pak", 1024 * 1024),
            ("icudtl.dat", 1024 * 1024),
            ("v8_context_snapshot.bin", 100 * 1024)
        };

        private static readonly SemaphoreSlim InstallLock = new SemaphoreSlim(1, 1);

        public static string ChromiumDir => Path.Combine(Environment.CurrentDirectory, "chromium");
        public static string ProfilesDir => Path.Combine(Environment.CurrentDirectory, "chromium-profiles");

        public static string GetCachedBinary()
        {
            return InstalledBinaryIn(ChromiumDir);
        }

        public static async Task<string> ResolveBrowserBinaryAsync(string manualPath = null, IProgress<float> progress = null, CancellationToken cancellationToken = default)
        {
            if (!string.IsNullOrWhiteSpace(manualPath))
            {
                string trimmed = manualPath.Trim();

                if (File.Exists(trimmed))
                    return trimmed;

                throw new Exception($"The custom browser path is not a valid file: {trimmed}");
            }

            try
            {
                return await EnsureChromiumAsync(progress, false, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                string systemBrowser = FindSystemChromium();

                if (!string.IsNullOrEmpty(systemBrowser))
                    return systemBrowser;

                throw new Exception($"{ex.Message} Check your internet connection or antivirus, or install Google Chrome / Microsoft Edge.", ex);
            }
        }

        public static async Task<string> EnsureChromiumAsync(IProgress<float> progress = null, bool forceReinstall = false, CancellationToken cancellationToken = default)
        {
            if (!forceReinstall)
            {
                string cached = GetCachedBinary();

                if (!string.IsNullOrEmpty(cached))
                    return cached;
            }

            await InstallLock.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                if (!forceReinstall)
                {
                    string cached = GetCachedBinary();

                    if (!string.IsNullOrEmpty(cached))
                        return cached;
                }
                else if (Directory.Exists(ChromiumDir))
                {
                    Directory.Delete(ChromiumDir, true);
                }

                Directory.CreateDirectory(ChromiumDir);

                (string version, string downloadUrl) = await ResolveDownloadAsync(cancellationToken).ConfigureAwait(false);

                if (!IsAllowedHost(downloadUrl, ArchiveHosts))
                    throw new Exception("The browser download address is not an official Chrome for Testing URL.");

                string versionDir = Path.Combine(ChromiumDir, version);
                string readyBinary = BinaryPath(versionDir);

                if (string.IsNullOrEmpty(InstallationProblem(readyBinary)))
                {
                    WriteManifest(ChromiumDir, version, readyBinary);
                    return readyBinary;
                }

                string archivePath = Path.Combine(ChromiumDir, ArchiveFile);

                try
                {
                    await DownloadArchiveAsync(downloadUrl, archivePath, progress, cancellationToken).ConfigureAwait(false);
                    return InstallFromArchive(ChromiumDir, version, archivePath);
                }
                finally
                {
                    if (File.Exists(archivePath))
                        try { File.Delete(archivePath); } catch { }
                }
            }
            finally
            {
                InstallLock.Release();
            }
        }

        public static string FindSystemChromium()
        {
            string[] relativePaths =
            {
                @"Google\Chrome\Application\chrome.exe",
                @"Chromium\Application\chrome.exe",
                @"BraveSoftware\Brave-Browser\Application\brave.exe",
                @"Microsoft\Edge\Application\msedge.exe"
            };

            string[] rootVars = { "ProgramFiles", "ProgramFiles(x86)", "LOCALAPPDATA" };
            List<string> roots = rootVars
                .Select(Environment.GetEnvironmentVariable)
                .Where(p => !string.IsNullOrEmpty(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (string relative in relativePaths)
            {
                foreach (string root in roots)
                {
                    string candidate = Path.Combine(root, relative);

                    if (File.Exists(candidate))
                        return candidate;
                }
            }

            return null;
        }

        private static string PlatformKey() => Environment.Is64BitOperatingSystem ? "win64" : "win32";

        private static string BinaryPath(string versionDir) => Path.Combine(versionDir, $"chrome-{PlatformKey()}", "chrome.exe");

        private static string InstalledBinaryIn(string dir)
        {
            string manifestPath = Path.Combine(dir, ManifestFile);

            if (!File.Exists(manifestPath))
                return null;

            Manifest manifest;

            try
            {
                manifest = JsonConvert.DeserializeObject<Manifest>(File.ReadAllText(manifestPath));
            }
            catch
            {
                return null;
            }

            if (manifest == null || string.IsNullOrEmpty(manifest.Version))
                return null;

            string recorded = string.IsNullOrEmpty(manifest.Binary)
                ? string.Empty
                : (Path.IsPathRooted(manifest.Binary) ? manifest.Binary : Path.Combine(dir, manifest.Binary));
            string standard = BinaryPath(Path.Combine(dir, manifest.Version));

            if (!string.IsNullOrEmpty(recorded) && string.IsNullOrEmpty(InstallationProblem(recorded)))
                return recorded;

            if (string.IsNullOrEmpty(InstallationProblem(standard)))
                return standard;

            return null;
        }

        private static string InstallationProblem(string binary)
        {
            if (string.IsNullOrEmpty(binary) || !File.Exists(binary))
                return "chrome.exe is missing";

            string folder = Path.GetDirectoryName(binary);

            if (string.IsNullOrEmpty(folder))
                return "chrome.exe is missing";

            foreach ((string name, long minSize) in RequiredFiles)
            {
                string filePath = Path.Combine(folder, name);

                if (!File.Exists(filePath))
                    return $"{name} is missing";

                FileInfo info = new FileInfo(filePath);

                if (info.Length < minSize)
                    return $"{name} is incomplete";
            }

            return null;
        }

        private static bool IsAllowedHost(string url, params string[] allowedHosts)
        {
            if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out Uri uri))
                return false;

            if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
                return false;

            if (!string.IsNullOrEmpty(uri.UserInfo))
                return false;

            return allowedHosts.Any(h => string.Equals(h, uri.Host, StringComparison.OrdinalIgnoreCase));
        }

        private static async Task<(string Version, string Url)> ResolveDownloadAsync(CancellationToken cancellationToken)
        {
            using HttpClientHandler handler = new HttpClientHandler { AllowAutoRedirect = false };
            using HttpClient client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };

            string lastError = "Could not reach browser download service.";

            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (attempt > 0)
                    await Task.Delay(400 * (1 << (attempt - 1)), cancellationToken).ConfigureAwait(false);

                try
                {
                    if (!IsAllowedHost(VersionsUrl, CatalogHost))
                        throw new Exception("Browser version catalog address is invalid.");

                    using HttpResponseMessage response = await client.GetAsync(VersionsUrl, cancellationToken).ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();

                    string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    JObject catalog = JObject.Parse(json);
                    JToken stable = catalog["channels"]?["Stable"];
                    string version = stable?["version"]?.Value<string>();
                    string platform = PlatformKey();
                    JArray downloads = stable?["downloads"]?["chrome"] as JArray;
                    string url = downloads?
                        .FirstOrDefault(item => item["platform"]?.Value<string>() == platform)?["url"]?
                        .Value<string>();

                    if (!string.IsNullOrEmpty(version) && !string.IsNullOrEmpty(url))
                        return (version, url);

                    lastError = "No browser build is available for this platform.";
                }
                catch (Exception ex) when (!(ex is OperationCanceledException))
                {
                    lastError = $"Could not reach browser download service: {ex.Message}";
                }
            }

            throw new Exception(lastError);
        }

        private static async Task DownloadArchiveAsync(string url, string targetPath, IProgress<float> progress, CancellationToken cancellationToken)
        {
            using HttpClientHandler handler = new HttpClientHandler { AllowAutoRedirect = false };
            using HttpClient client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };

            string currentUrl = url;

            for (int hops = 0; hops < 10; hops++)
            {
                if (!IsAllowedHost(currentUrl, ArchiveHosts))
                    throw new Exception("The browser download address is not an official Chrome for Testing URL.");

                using HttpResponseMessage response = await client.GetAsync(currentUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
                int status = (int)response.StatusCode;

                if (status >= 300 && status < 400 && response.Headers.Location != null)
                {
                    Uri nextUri = response.Headers.Location.IsAbsoluteUri
                        ? response.Headers.Location
                        : new Uri(new Uri(currentUrl), response.Headers.Location);
                    currentUrl = nextUri.ToString();
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                    throw new Exception($"Browser download failed (status {status}).");

                long? contentLength = response.Content.Headers.ContentLength;

                using Stream download = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                using FileStream file = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None);

                if (progress == null || !contentLength.HasValue || contentLength.Value <= 0)
                {
                    await download.CopyToAsync(file, 81920, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    byte[] buffer = new byte[81920];
                    long totalRead = 0;
                    int bytesRead;

                    while ((bytesRead = await download.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        await file.WriteAsync(buffer, 0, bytesRead, cancellationToken).ConfigureAwait(false);
                        totalRead += bytesRead;
                        progress.Report((float)totalRead / contentLength.Value);
                    }

                    progress.Report(1f);
                }

                await file.FlushAsync(cancellationToken).ConfigureAwait(false);
                return;
            }

            throw new Exception("Too many redirects while downloading browser.");
        }

        private static string InstallFromArchive(string dir, string version, string archivePath)
        {
            string stagingDir = Path.Combine(dir, $"{version}.tmp");

            if (Directory.Exists(stagingDir))
                Directory.Delete(stagingDir, true);

            try
            {
                ZipFile.ExtractToDirectory(archivePath, stagingDir);

                string versionDir = Path.Combine(dir, version);

                if (Directory.Exists(versionDir))
                    Directory.Delete(versionDir, true);

                Directory.Move(stagingDir, versionDir);

                string binary = BinaryPath(versionDir);
                string problem = InstallationProblem(binary);

                if (!string.IsNullOrEmpty(problem))
                {
                    try { Directory.Delete(versionDir, true); } catch { }
                    throw new Exception($"The browser download is incomplete: {problem}");
                }

                WriteManifest(dir, version, binary);
                return binary;
            }
            catch
            {
                if (Directory.Exists(stagingDir))
                    try { Directory.Delete(stagingDir, true); } catch { }

                throw;
            }
        }

        private static void WriteManifest(string dir, string version, string binary)
        {
            Manifest manifest = new Manifest { Version = version, Binary = binary };
            File.WriteAllText(Path.Combine(dir, ManifestFile), JsonConvert.SerializeObject(manifest, Formatting.Indented));
        }

        private sealed class Manifest
        {
            [JsonProperty("version")]
            public string Version { get; set; }

            [JsonProperty("binary")]
            public string Binary { get; set; }
        }
    }
}
