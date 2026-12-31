using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace RBX_Alt_Manager.Classes
{
    internal sealed class UpdateRelease
    {
        private const string Repository = "Ludirus/RAM-Rogue-Fix";
        private const string Prefix = "Rogue.Account.Manager.";
        private static readonly string[] Formats = { "yyyyMMddHHmmss", "yyyyMMdd-HHmmss", "yyyyMMdd'T'HHmmss'Z'", "yyyyMMddHHmm" };
        private readonly Version version;
        private readonly DateTime? timestamp;
        internal string DownloadUrl { get; private set; }
        internal long Size { get; private set; }
        internal string DisplayVersion => version.ToString(3) + (timestamp.HasValue ? timestamp.Value.ToString("-yyyyMMddHHmmss", CultureInfo.InvariantCulture) : "");

        private UpdateRelease(Version version, DateTime? timestamp)
        {
            this.version = version;
            this.timestamp = timestamp;
        }

        private static UpdateRelease Parse(string text)
        {
            var match = Regex.Match(text ?? "", @"^[vV]?(\d+\.\d+\.\d+(?:\.\d+)?)(?:[-+](.+))?$");
            if (!match.Success || !Utilities.TryParseVersion(match.Groups[1].Value, out var version)) return null;
            if (!match.Groups[2].Success) return new UpdateRelease(version, null);
            if (!DateTime.TryParseExact(match.Groups[2].Value, Formats, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var stamp)) return null;
            return new UpdateRelease(version, stamp);
        }

        internal static async Task<UpdateRelease> GetLatestAsync(HttpClient client)
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Rogue-Account-Manager");
            var json = await client.GetStringAsync($"https://api.github.com/repos/{Repository}/releases/latest");
            var current = FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location);
            return Select(json, current.ProductVersion);
        }

        internal static UpdateRelease Select(string json, string installed)
        {
            var release = JObject.Parse(json);
            if ((bool?)release["draft"] == true || (bool?)release["prerelease"] == true) return null;
            string tag = (string)release["tag_name"];
            var target = Parse(tag);
            var current = Parse(installed);
            if (target == null || current == null || !(release["assets"] is JArray assets)) return null;

            UpdateRelease latest = null;
            foreach (var asset in assets)
            {
                string name = (string)asset["name"];
                if (name == null || !name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) ||
                    !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                var candidate = Parse(name.Substring(Prefix.Length, name.Length - Prefix.Length - 4));
                if (candidate == null || candidate.version != target.version) continue;
                if (target.timestamp.HasValue && candidate.timestamp.HasValue && candidate.timestamp != target.timestamp) continue;
                if (!candidate.timestamp.HasValue) candidate = target;
                string url = (string)asset["browser_download_url"];
                if (url != $"https://github.com/{Repository}/releases/download/{tag}/{name}") continue;
                if (latest != null && (candidate.timestamp ?? DateTime.MinValue) <= (latest.timestamp ?? DateTime.MinValue)) continue;
                latest = new UpdateRelease(candidate.version, candidate.timestamp)
                {
                    DownloadUrl = url,
                    Size = (long?)asset["size"] ?? 0
                };
            }
            if (latest == null) return null;
            bool newer = latest.timestamp.HasValue && current.timestamp.HasValue
                ? latest.timestamp > current.timestamp
                : latest.version > current.version;
            return newer ? latest : null;
        }

        internal void Verify(string executable)
        {
            var actual = Parse(FileVersionInfo.GetVersionInfo(executable).ProductVersion);
            if (actual == null || actual.version != version || (timestamp.HasValue && actual.timestamp != timestamp))
                throw new InvalidDataException("The downloaded build does not match the selected release.");
        }
    }
}
