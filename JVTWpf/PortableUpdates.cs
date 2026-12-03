using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace JVTWpf
{
    [DataContract]
    internal sealed class UpdateAsset
    {
        [DataMember(Name = "name")] internal string Name;
        [DataMember(Name = "size")] internal long Size;
        [DataMember(Name = "digest")] internal string Digest;
        [DataMember(Name = "browser_download_url")] internal string Url;
    }

    [DataContract]
    internal sealed class UpdateRelease
    {
        [DataMember(Name = "tag_name")] internal string Tag;
        [DataMember(Name = "target_commitish")] internal string Commit;
        [DataMember(Name = "draft")] internal bool Draft;
        [DataMember(Name = "prerelease")] internal bool Prerelease;
        [DataMember(Name = "body")] internal string Notes;
        [DataMember(Name = "assets")] internal UpdateAsset[] Assets;
        internal Version Version { get { return PortableUpdates.StableVersion(Tag); } }
    }

    internal sealed class UpdateResult
    {
        internal readonly UpdateRelease Installed;
        internal readonly UpdateRelease Latest;
        internal UpdateResult(UpdateRelease installed, UpdateRelease latest) { Installed = installed; Latest = latest; }
        internal bool Newer { get { return Installed != null && Latest != null && Latest.Version > Installed.Version; } }
    }

    internal static class PortableUpdates
    {
        private const string Repository = "https://github.com/Janicxz/JVT";
        private const string ReleaseApi = "https://api.github.com/repos/Janicxz/JVT/releases?per_page=100";
        internal const string ZipName = "JVT-Windows-Portable.zip";
        internal const string ChecksumName = "SHA256SUMS.txt";
        internal const string BuildName = "JVT-BUILD.txt";
        internal const long ZipLimit = 96 * 1024 * 1024;
        private const long ExpandedLimit = 256 * 1024 * 1024;
        private static readonly Regex TagPattern = new Regex(@"\Av(0|[1-9][0-9]{0,8})\.(0|[1-9][0-9]{0,8})\.(0|[1-9][0-9]{0,8})\z", RegexOptions.CultureInvariant);
        private static readonly Regex CommitPattern = new Regex(@"\A[a-fA-F0-9]{40}\z", RegexOptions.CultureInvariant);
        private static readonly Regex DigestPattern = new Regex(@"\Asha256:([a-fA-F0-9]{64})\z", RegexOptions.CultureInvariant);
        private static readonly Regex ChecksumPattern = new Regex(@"\A([a-fA-F0-9]{64})[\t ]+\*?JVT-Windows-Portable\.zip\z", RegexOptions.CultureInvariant);
        private static readonly Regex ReservedWindowsName = new Regex(@"\A(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|\z)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static string PreferencePath { get { return Path.Combine(AppPaths.Settings, "check-updates-at-startup"); } }
        internal static string StagingRoot { get { return Path.Combine(AppPaths.Settings, "updates"); } }

        internal static bool StartupEnabled()
        {
            try { return File.Exists(PreferencePath) && File.ReadAllText(PreferencePath).Trim() == "yes"; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
        }

        internal static void SetStartupEnabled(bool enabled)
        {
            if (!enabled) { File.Delete(PreferencePath); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(PreferencePath));
            if (File.Exists(PreferencePath)) return;
            using (var file = new FileStream(PreferencePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] setting = Encoding.ASCII.GetBytes("yes");
                file.Write(setting, 0, setting.Length);
            }
        }

        internal static Version StableVersion(string tag)
        {
            var match = TagPattern.Match(tag ?? "");
            if (!match.Success) return null;
            return new Version(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
                int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture),
                int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture));
        }

        internal static bool IsCommit(string value) { return CommitPattern.IsMatch(value ?? ""); }

        internal static string InstalledCommit()
        {
            try
            {
                string path = Path.Combine(AppPaths.Root, BuildName);
                if (new FileInfo(path).Length > 80) return null;
                string commit = File.ReadAllText(path).Trim();
                return IsCommit(commit) ? commit : null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }

        internal static UpdateResult Parse(byte[] body, string installedCommit)
        {
            UpdateRelease[] source;
            using (var stream = new MemoryStream(body, false))
                source = (UpdateRelease[])new DataContractJsonSerializer(typeof(UpdateRelease[])).ReadObject(stream);
            var stable = (source ?? new UpdateRelease[0]).Where(r => r != null && !r.Draft && !r.Prerelease && r.Version != null)
                .OrderByDescending(r => r.Version).ToArray();
            var installed = IsCommit(installedCommit) ? stable.FirstOrDefault(r =>
                string.Equals(r.Commit, installedCommit, StringComparison.OrdinalIgnoreCase)) : null;
            return new UpdateResult(installed, stable.FirstOrDefault());
        }

        internal static async Task<UpdateResult> CheckAsync(CancellationToken token)
        {
            using (var http = Client())
            using (var result = await http.GetAsync(new Uri(ReleaseApi), HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
            using (var content = new MemoryStream())
            {
                RequireSuccess(result);
                await CopyAsync(result.Content, content, 4 * 1024 * 1024, token).ConfigureAwait(false);
                return Parse(content.ToArray(), InstalledCommit());
            }
        }

        internal static string ReleaseUrl(UpdateRelease release)
        {
            return release?.Version == null ? Repository + "/releases" : Repository + "/releases/tag/" + release.Tag;
        }

        internal static UpdateAsset OfficialAsset(UpdateRelease release, string name, long sizeLimit)
        {
            if (release?.Version == null || release.Draft || release.Prerelease ||
                (name != ZipName && name != ChecksumName)) return null;
            var choices = (release.Assets ?? new UpdateAsset[0]).Where(a => a != null && a.Name == name).ToArray();
            if (choices.Length != 1) return null;
            var result = choices[0];
            string url = Repository + "/releases/download/" + release.Tag + "/" + name;
            return result.Url == url && result.Size > 0 && result.Size <= sizeLimit && DigestPattern.IsMatch(result.Digest ?? "")
                ? result : null;
        }

        internal static async Task<string> StageAsync(UpdateRelease release, string destination, CancellationToken token)
        {
            using (var http = Client())
                return await StageFilesAsync(release, destination, token, (url, size, sink, stop) =>
                    DownloadAsync(http, url, size, sink, stop)).ConfigureAwait(false);
        }

        internal static async Task<string> StageFilesAsync(UpdateRelease release, string destination, CancellationToken token,
            Func<string, long, Stream, CancellationToken, Task> download)
        {
            token.ThrowIfCancellationRequested();
            var zip = OfficialAsset(release, ZipName, ZipLimit);
            var sums = OfficialAsset(release, ChecksumName, 64 * 1024);
            if (zip == null || sums == null || !IsCommit(release.Commit))
                throw new InvalidDataException(UiText.Get("No compatible, verifiable portable package is available."));
            string directory = Path.GetFullPath(destination);
            RejectLinkedDirectories(directory);
            Directory.CreateDirectory(directory);
            RejectLinkedDirectories(directory);
            string output = Path.Combine(directory, "JVT-" + release.Tag + "-Windows-Portable.zip");
            var drive = new DriveInfo(Path.GetPathRoot(directory));
            if (drive.AvailableFreeSpace < zip.Size + 1024 * 1024)
                throw new IOException(UiText.Get("Not enough disk space for the portable update."));
            if (File.Exists(output)) throw new IOException(UiText.Get("This version is already staged. Existing files are not replaced."));
            string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".partial");
            try
            {
                using (var checksum = new MemoryStream())
                {
                    await download(sums.Url, sums.Size, checksum, token).ConfigureAwait(false);
                    if (checksum.Length != sums.Size)
                        throw new InvalidDataException(UiText.Get("The download size does not match the release."));
                    checksum.Position = 0;
                    VerifyDigest(checksum, sums.Digest);
                    string line = Encoding.UTF8.GetString(checksum.ToArray()).TrimStart('\ufeff').Trim();
                    var match = ChecksumPattern.Match(line);
                    if (!match.Success || !string.Equals("sha256:" + match.Groups[1].Value, zip.Digest, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException(UiText.Get("The release checksums do not agree."));
                }
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    await download(zip.Url, zip.Size, file, token).ConfigureAwait(false);
                    if (file.Length != zip.Size)
                        throw new InvalidDataException(UiText.Get("The download size does not match the release."));
                    file.Position = 0;
                    VerifyDigest(file, zip.Digest);
                    file.Position = 0;
                    ValidateArchive(file, release.Commit);
                }
                token.ThrowIfCancellationRequested();
                File.Move(temporary, output);
                return output;
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        private static HttpClient Client()
        {
            var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            {
                Timeout = TimeSpan.FromSeconds(35)
            };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("JVT-portable-updates/1.0");
            return http;
        }

        private static void RequireSuccess(HttpResponseMessage response)
        {
            if (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429)
                throw new HttpRequestException(UiText.Get("GitHub rate limited the request. Try again later."));
            response.EnsureSuccessStatusCode();
        }

        private static bool IsDownloadRedirect(Uri uri)
        {
            return uri != null && uri.IsAbsoluteUri && uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
                (uri.Host == "release-assets.githubusercontent.com" || uri.Host == "objects.githubusercontent.com");
        }

        private static async Task DownloadAsync(HttpClient client, string address, long size, Stream sink, CancellationToken token)
        {
            var uri = new Uri(address);
            for (int attempt = 0; attempt < 4; attempt++)
            {
                using (var result = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                {
                    int status = (int)result.StatusCode;
                    if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308)
                    {
                        uri = result.Headers.Location;
                        if (!IsDownloadRedirect(uri)) throw new InvalidDataException(UiText.Get("GitHub returned an unexpected download location."));
                        continue;
                    }
                    RequireSuccess(result);
                    long count = await CopyAsync(result.Content, sink, size, token).ConfigureAwait(false);
                    if (count != size) throw new InvalidDataException(UiText.Get("The download size does not match the release."));
                    return;
                }
            }
            throw new InvalidDataException(UiText.Get("GitHub returned too many download redirects."));
        }

        private static async Task<long> CopyAsync(HttpContent content, Stream sink, long limit, CancellationToken token)
        {
            var advertised = content.Headers.ContentLength;
            if (advertised.HasValue && advertised.Value > limit)
                throw new InvalidDataException(UiText.Get("The update download exceeded its expected size."));
            var buffer = new byte[32768];
            long total = 0;
            using (var source = await content.ReadAsStreamAsync().ConfigureAwait(false))
            {
                int count;
                while ((count = await source.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) != 0)
                {
                    total += count;
                    if (total > limit) throw new InvalidDataException(UiText.Get("The update download exceeded its expected size."));
                    await sink.WriteAsync(buffer, 0, count, token).ConfigureAwait(false);
                }
            }
            return total;
        }

        internal static void VerifyDigest(Stream stream, string digest)
        {
            using (var hash = SHA256.Create())
            {
                string value = "sha256:" + BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "");
                if (!DigestPattern.IsMatch(digest ?? "") || !string.Equals(value, digest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(UiText.Get("The downloaded file did not match its SHA-256 checksum."));
            }
        }

        private static void RejectLinkedDirectories(string directory)
        {
            for (var item = new DirectoryInfo(directory); item != null; item = item.Parent)
                if (item.Exists && (item.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException(UiText.Get("Update staging cannot use a linked folder."));
        }

        internal static void ValidateArchive(Stream stream, string commit)
        {
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, true))
            {
                if (zip.Entries.Count > 500) throw InvalidPackage();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                long total = 0;
                foreach (var entry in zip.Entries)
                {
                    var path = entry.FullName.Replace('\\', '/');
                    bool directory = path.EndsWith("/", StringComparison.Ordinal);
                    string name = directory ? path.Substring(0, path.Length - 1) : path;
                    var parts = name.Split('/');
                    if (name.Length == 0 || name.Length > 240 || parts.Any(part => part.Length == 0 || part == "." || part == ".." ||
                        part.EndsWith(".", StringComparison.Ordinal) || part.EndsWith(" ", StringComparison.Ordinal) ||
                        part.Any(ch => ch < 32 || "<>:\"\\|?*".IndexOf(ch) >= 0) || ReservedWindowsName.IsMatch(part)) ||
                        !seen.Add(name) || ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000 ||
                        (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                        throw InvalidPackage();
                    if (entry.Length > ExpandedLimit - total) throw InvalidPackage();
                    total += entry.Length;
                }
                foreach (var path in seen)
                {
                    int slash = path.LastIndexOf('/');
                    while (slash > 0)
                    {
                        string parent = path.Substring(0, slash);
                        if (seen.Contains(parent) && !zip.Entries.Any(e => e.FullName.Replace('\\', '/').Equals(parent + "/", StringComparison.OrdinalIgnoreCase)))
                            throw InvalidPackage();
                        slash = parent.LastIndexOf('/');
                    }
                }
                var marker = zip.GetEntry(BuildName);
                var app = zip.GetEntry("JVTWpf.exe");
                if (zip.GetEntry("JVT.portable") == null || app == null || app.Length == 0 || marker == null || marker.Length < 40 || marker.Length > 80)
                    throw InvalidPackage();
                using (var reader = new StreamReader(marker.Open(), Encoding.UTF8, true))
                {
                    var chars = new char[81];
                    int length = reader.ReadBlock(chars, 0, chars.Length);
                    if (length == chars.Length || !IsCommit(commit) ||
                        !string.Equals(new string(chars, 0, length).Trim(), commit, StringComparison.OrdinalIgnoreCase))
                        throw InvalidPackage();
                }
            }
        }

        private static Exception InvalidPackage()
        {
            return new InvalidDataException(UiText.Get("The ZIP is not a compatible JVT portable package."));
        }
    }
}
