using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace JVTWpf
{
    // Reviewed v1 catalog. The independently invoked encoder is the only
    // automatic package, including in the isolated Flyleaf build.
    internal static class FfmpegDependencyInstaller
    {
        internal const string Provider = "Gyan.dev";
        internal const string Version = "9.1";
        internal const string BuildToken = "9.1-essentials_build-www.gyan.dev";
        internal const string ArchiveUrl = "https://www.gyan.dev/ffmpeg/builds/packages/ffmpeg-9.1-essentials_build.zip";
        internal const string SourceUrl = "https://github.com/GyanD/codexffmpeg/releases/tag/9.1";
        internal const string SourceRevision = "https://github.com/FFmpeg/FFmpeg/commit/74e4393595";
        internal const string LicenseUrl = "https://ffmpeg.org/legal.html";
        internal const string Digest = "b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd";
        internal const long DownloadBytes = 119467219;
        internal const string SetupNote = "SETUP.txt";
        private const long ExpandedLimit = 400L * 1024 * 1024;
        private const string Prefix = "ffmpeg-9.1-essentials_build/";
        private static readonly Dictionary<string, string> Selected = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { Prefix + "bin/ffmpeg.exe", "ffmpeg.exe" }, { Prefix + "bin/ffprobe.exe", "ffprobe.exe" },
            { Prefix + "LICENSE", "UPSTREAM-LICENSE.txt" }, { Prefix + "README.txt", "UPSTREAM-README.txt" }
        };

        internal static bool Supported =>
            string.Equals(Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432") ??
                Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE"), "AMD64", StringComparison.OrdinalIgnoreCase);

        internal static string Destination(string root) { return Path.Combine(Path.GetFullPath(root), "encoder"); }
        internal static bool IsInstallError(Exception ex) =>
            ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
            ex is InvalidOperationException || ex is Win32Exception || ex is HttpRequestException ||
            ex is CryptographicException || ex is NotSupportedException;

        internal static async Task<string> InstallAsync(string root, IProgress<Tuple<string, int>> progress, CancellationToken token)
        {
            if (!Supported) throw new InvalidOperationException("The automatic package is for Windows x64 only.");
            root = Path.GetFullPath(root);
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                limit.CancelAfter(TimeSpan.FromMinutes(6));
                try
                {
                    return await Task.Run(async () =>
                    {
                        Directory.CreateDirectory(root);
                        EnsureOrdinaryDirectory(root);
                        using (File.Open(Path.Combine(root, ".encoder-install.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                        {
                            string destination = Destination(root);
                            VerifyDestination(destination);
                            if (WorkingPair(root, limit.Token)) return null;
                            string stage = Path.Combine(root, ".encoder-stage-" + Guid.NewGuid().ToString("N"));
                            Directory.CreateDirectory(stage);
                            try
                            {
                                string zip = Path.Combine(stage, "upstream.zip");
                                await DownloadAsync(zip, ArchiveUrl, DownloadBytes, false, progress, limit.Token).ConfigureAwait(false);
                                return InstallArchive(zip, root, stage, progress, limit.Token);
                            }
                            finally { Clean(stage); }
                        }
                    }, limit.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                { throw new IOException("Automatic setup timed out. Try again or use manual setup."); }
            }
        }

        internal static async Task DownloadAsync(string target, string url, long expected, bool allowGitHubAssetRedirect,
            IProgress<Tuple<string, int>> progress, CancellationToken token)
        {
            using (var handler = new HttpClientHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.None, UseCookies = false })
            using (var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan })
            {
                Uri uri = new Uri(url);
                int redirects = 0, retries = 0;
                while (true)
                using (var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                {
                    if (allowGitHubAssetRedirect && redirects == 0 && response.StatusCode == HttpStatusCode.Found &&
                        uri.Host == "github.com" && IsGitHubAssetRedirect(response.Headers.Location))
                    {
                        uri = response.Headers.Location;
                        redirects++;
                        continue;
                    }
                    if (retries < 2 && (response.StatusCode == HttpStatusCode.BadGateway ||
                        response.StatusCode == HttpStatusCode.ServiceUnavailable || response.StatusCode == HttpStatusCode.GatewayTimeout))
                    {
                        response.Dispose();
                        await Task.Delay(TimeSpan.FromSeconds(2 * ++retries), token).ConfigureAwait(false);
                        continue;
                    }
                    if (response.StatusCode != HttpStatusCode.OK)
                        throw new IOException("The approved provider returned HTTP " + (int)response.StatusCode + ". Retry or use manual setup.");
                    if (response.Content.Headers.ContentLength.HasValue && response.Content.Headers.ContentLength.Value != expected)
                        throw new InvalidDataException("The upstream archive size does not match the reviewed catalog.");
                    using (var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
                    using (var file = File.Open(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    using (token.Register(() => source.Dispose()))
                    {
                        try { await CopyDownloadAsync(source, file, expected, progress, token).ConfigureAwait(false); }
                        catch (Exception ex) when (token.IsCancellationRequested && (ex is IOException || ex is ObjectDisposedException))
                        { throw new OperationCanceledException(token); }
                    }
                    return;
                }
            }
        }

        internal static bool IsGitHubAssetRedirect(Uri uri) =>
            uri != null && uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
            uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 &&
            uri.Host == "release-assets.githubusercontent.com" &&
            uri.AbsolutePath.StartsWith("/github-production-release-asset/", StringComparison.Ordinal);

        internal static async Task CopyDownloadAsync(Stream source, Stream output, long expected,
            IProgress<Tuple<string, int>> progress, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            byte[] buffer = new byte[128 * 1024];
            long total = 0;
            int last = -1;
            while (true)
            {
                int count = await source.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false);
                if (count == 0) break;
                total += count;
                if (total > expected) throw new InvalidDataException("The download exceeded its catalog size.");
                await output.WriteAsync(buffer, 0, count, token).ConfigureAwait(false);
                int percent = (int)(100 * total / expected);
                if (percent != last) { Report(progress, "Downloading… {0}%", percent); last = percent; }
            }
            if (total != expected) throw new InvalidDataException("The download was incomplete.");
        }

        // ZIP is rechecked here even when passed by the test harness; no native
        // process executes before hash, mapping, bounds and PE checks pass.
        internal static string InstallArchive(string zip, string root, string stage,
            IProgress<Tuple<string, int>> progress, CancellationToken token)
        {
            Report(progress, "Verifying the archive checksum…");
            VerifyDigest(zip, Digest, token);
            string payload = Path.Combine(stage, "payload");
            Directory.CreateDirectory(payload);
            Report(progress, "Extracting the approved files…");
            ExtractExact(zip, payload, token);
            Report(progress, "Testing FFmpeg and FFprobe…");
            ValidatePair(payload, stage, token);
            File.WriteAllText(Path.Combine(payload, "JVT-ENCODER-SOURCE.txt"),
                string.Join(Environment.NewLine, "Gyan.dev FFmpeg " + Version + " Essentials x64",
                    "Archive: " + ArchiveUrl, "SHA-256: " + Digest, "Build provider: " + SourceUrl, "FFmpeg source revision: " + SourceRevision, "License information: " + LicenseUrl));
            token.ThrowIfCancellationRequested();
            string target = Destination(root);
            if (WorkingPair(root, token)) return null;
            token.ThrowIfCancellationRequested();
            Report(progress, "Activating the verified encoder pair…");
            return Activate(payload, target, _ => { });
        }

        internal static void VerifyDigest(string file, string expected, CancellationToken token)
        {
            using (var input = File.OpenRead(file))
            using (var sha = SHA256.Create())
            {
                var buffer = new byte[128 * 1024];
                int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    token.ThrowIfCancellationRequested();
                    sha.TransformBlock(buffer, 0, count, buffer, 0);
                }
                sha.TransformFinalBlock(new byte[0], 0, 0);
                token.ThrowIfCancellationRequested();
                if (!string.Equals(BitConverter.ToString(sha.Hash).Replace("-", ""), expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("SHA-256 mismatch. No files were installed.");
            }
        }

        private static bool CatalogEntry(string path, bool directory)
        {
            if (directory) return path == Prefix || path == Prefix + "bin/" || path == Prefix + "doc/" || path == Prefix + "presets/";
            if (Selected.ContainsKey(path) || path == Prefix + "bin/ffplay.exe") return true;
            return (path.StartsWith(Prefix + "doc/", StringComparison.Ordinal) ||
                path.StartsWith(Prefix + "presets/", StringComparison.Ordinal)) &&
                path.Substring(Prefix.Length).Count(c => c == '/') == 1;
        }

        internal static void ExtractExact(string file, string payload, CancellationToken token)
        {
            using (var input = File.OpenRead(file))
            using (var zip = new ZipArchive(input, ZipArchiveMode.Read, false))
            {
                if (zip.Entries.Count > 128) throw new InvalidDataException("The archive contains too many entries.");
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var mapped = new List<ZipArchiveEntry>();
                long expanded = 0;
                foreach (var entry in zip.Entries)
                {
                    token.ThrowIfCancellationRequested();
                    string path = entry.FullName;
                    bool directory = path.EndsWith("/", StringComparison.Ordinal);
                    var segments = path.TrimEnd('/').Split('/');
                    int kind = (int)((uint)entry.ExternalAttributes >> 16) & 0xF000;
                    if (path.Length > 256 || path.IndexOfAny(new[] { '\\', ':', '\0' }) >= 0 ||
                        segments.Any(x => x.Length == 0 || x == "." || x == ".." || x.EndsWith(" ", StringComparison.Ordinal) ||
                            x.EndsWith(".", StringComparison.Ordinal) || x.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) ||
                        (entry.ExternalAttributes & 0x400) != 0 || (kind != 0 && kind != (directory ? 0x4000 : 0x8000)) ||
                        !names.Add(path.TrimEnd('/')) || !CatalogEntry(path, directory) || (directory && entry.Length != 0))
                        throw new InvalidDataException("The archive contains an unsafe, unexpected, or duplicate entry.");
                    if (entry.Length < 0 || entry.Length > ExpandedLimit - expanded)
                        throw new InvalidDataException("The expanded archive exceeds the safety limit.");
                    expanded += entry.Length;
                    if (Selected.ContainsKey(path))
                    {
                        long entryLimit = path.EndsWith(".exe", StringComparison.Ordinal) ? 128L * 1024 * 1024 : 256 * 1024;
                        if (entry.Length <= 0 || entry.Length > entryLimit) throw new InvalidDataException("An approved file has an invalid size.");
                        mapped.Add(entry);
                    }
                }
                if (mapped.Count != Selected.Count) throw new InvalidDataException("The archive is missing approved files.");
                foreach (var entry in mapped)
                    using (var source = entry.Open())
                    using (var output = File.Open(Path.Combine(payload, Selected[entry.FullName]), FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        var buffer = new byte[128 * 1024];
                        long total = 0;
                        int count;
                        while ((count = source.Read(buffer, 0, buffer.Length)) != 0)
                        {
                            token.ThrowIfCancellationRequested();
                            total += count;
                            if (total > entry.Length) throw new InvalidDataException("Extracted data exceeds its verified length.");
                            output.Write(buffer, 0, count);
                        }
                        if (total != entry.Length) throw new InvalidDataException("Extracted file was incomplete.");
                    }
            }
        }

        internal static void ValidatePair(string payload, string scratch, CancellationToken token)
        {
            string ffmpeg = Path.Combine(payload, "ffmpeg.exe"), ffprobe = Path.Combine(payload, "ffprobe.exe");
            foreach (var file in new[] { ffmpeg, ffprobe })
                if (!FFmpegSetupCheck.IsNativeFile(file, false, false) || !FFmpegRuntime.PlaybackMachineMatches(file, true))
                    throw new InvalidDataException("The approved encoder package must contain x64 Windows executables.");
            if (!string.Equals(FFmpegRuntime.CheckBinary(ffmpeg, "ffmpeg", token), BuildToken, StringComparison.Ordinal) ||
                !string.Equals(FFmpegRuntime.CheckBinary(ffprobe, "ffprobe", token), BuildToken, StringComparison.Ordinal))
                throw new InvalidDataException("FFmpeg and FFprobe do not match the reviewed build.");
            string clip = Path.Combine(scratch, "encoder-check.mp4");
            RecentRecordings.Run(ffmpeg, "-nostdin -v error -f lavfi -i color=c=black:s=128x128:r=25 -frames:v 2 -an -c:v libx264 -f mp4 \"" + clip + "\"",
                4096, token, scratch, 15000);
            if (!File.Exists(clip)) throw new InvalidDataException("The staged encoder could not create the test clip.");
            var probe = RecentRecordings.Run(ffprobe, "-v error -select_streams v:0 -show_entries stream=codec_name,nb_frames -of default=nw=1 \"" + clip + "\"",
                4096, token, scratch, 15000);
            string output = Encoding.UTF8.GetString(probe);
            if (!output.Contains("codec_name=h264") || !output.Contains("nb_frames=2"))
                throw new InvalidDataException("FFprobe could not verify the staged encoder's two-frame test clip.");
        }

        internal static bool WorkingPair(string root, CancellationToken token)
        {
            try
            {
                string encoder = FFmpegRuntime.EncoderPath(root);
                string probe = Path.Combine(Path.GetDirectoryName(encoder), "ffprobe.exe");
                return FFmpegSetupCheck.IsNativeFile(encoder, false, false) && FFmpegSetupCheck.IsNativeFile(probe, false, false) &&
                    string.Equals(FFmpegRuntime.CheckBinary(encoder, "ffmpeg", token),
                        FFmpegRuntime.CheckBinary(probe, "ffprobe", token), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (IsInstallError(ex)) { return false; }
        }

        internal static void EnsureOrdinaryDirectory(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Automatic setup will not follow a redirected installation folder.");
        }

        private static void VerifyDestination(string destination)
        {
            if (!Directory.Exists(destination)) return;
            EnsureOrdinaryDirectory(destination);
            var allowed = new HashSet<string>(Selected.Values, StringComparer.OrdinalIgnoreCase) { "JVT-ENCODER-SOURCE.txt", SetupNote };
            foreach (var name in Directory.EnumerateFileSystemEntries(destination))
            {
                if (!allowed.Contains(Path.GetFileName(name)) ||
                    (File.GetAttributes(name) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                    throw new IOException("The encoder folder contains other files or links. Use manual setup to keep them in place.");
            }
        }

        internal static string Activate(string payload, string destination, Action<string> afterActivation)
        {
            return ActivateWithValidation(payload, destination, VerifyDestination, afterActivation);
        }

        internal static string ActivateWithValidation(string payload, string destination, Action<string> verifyDestination, Action<string> afterActivation)
        {
            verifyDestination(destination);
            string backup = null;
            if (Directory.Exists(destination))
            {
                // Both portable dependency folders ship with this help file.
                // Keep it in the active directory and in the retained backup.
                var setupNote = Path.Combine(destination, SetupNote);
                if (File.Exists(setupNote)) File.Copy(setupNote, Path.Combine(payload, SetupNote));
                backup = destination + ".backup-" + Guid.NewGuid().ToString("N");
                MoveDirectoryAfterProbe(destination, backup);
            }
            bool activated = false;
            try
            {
                MoveDirectoryAfterProbe(payload, destination); // only the complete validated pair becomes visible
                activated = true;
                afterActivation(destination);
                return backup;
            }
            catch
            {
                if (activated) MoveDirectoryAfterProbe(destination, payload);
                if (backup != null) MoveDirectoryAfterProbe(backup, destination);
                throw;
            }
        }

        // A scanner can briefly hold the freshly verified executables after the
        // child has exited. Keep the same atomic move and rethrow permanent errors.
        private static void MoveDirectoryAfterProbe(string source, string destination)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { Directory.Move(source, destination); return; }
                catch (Exception ex) when (attempt < 5 && IsTemporaryMoveError(ex))
                { Thread.Sleep(200 * (attempt + 1)); }
            }
        }

        private static bool IsTemporaryMoveError(Exception ex)
        {
            int code = ex.HResult & 0xFFFF;
            return (ex is IOException || ex is UnauthorizedAccessException) && (code == 5 || code == 32 || code == 33);
        }

        internal static void Clean(string stage)
        {
            try { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        internal static void Report(IProgress<Tuple<string, int>> progress, string key, int value = -1) =>
            progress?.Report(Tuple.Create(key, value));
    }
}
