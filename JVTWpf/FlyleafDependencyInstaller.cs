using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace JVTWpf
{
    internal static class FlyleafDependencyInstaller
    {
        internal const string Version = "53b08558ea";
        internal const string Release = "https://github.com/SuRGeoNix/FFmpeg/releases/tag/flyleaf-20261122";
        internal const string Source = "https://github.com/SuRGeoNix/FFmpeg/commit/53b08558ea";
        private const string Package = "ffmpeg-flyleaf-" + Version + "-win64-lgpl-shared";
        internal const string Archive = "https://github.com/SuRGeoNix/FFmpeg/releases/download/flyleaf-20261122/" + Package + ".zip";
        internal const string Digest = "1ae79cbe67c969cb0bc8547de2df22de023bc7727a67a176ba1d65b851cde826";
        internal const long DownloadBytes = 39179065;
        internal const string ProbeArgument = "--validate-staged-playback";
        private const string Notice = "UPSTREAM-LICENSE.txt";
        private const string SourceRecord = "JVT-PLAYBACK-SOURCE.txt";
        private const long ExpandedLimit = 350L * 1024 * 1024;
        private static readonly Dictionary<string, string> Approved = FlyleafRuntime.NativeLibraries.ToDictionary(
            name => name, StringComparer.Ordinal);

        private static readonly Dictionary<string, string> RuntimeDigests = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "avcodec-63.dll", "c762ea7a54e9a066578cde0ee90f18afe3475d1ca827b1c34d187bf588f4b341" },
            { "avdevice-63.dll", "1650d946f9583de5465a2fed3932aa84052eba62b85b2abeed302e64411dc2bf" },
            { "avfilter-12.dll", "c1d51e97303bc0eba46f2d9929f5ee2619552d6a2b6d25f7099821bc94ed5176" },
            { "avformat-63.dll", "7172fbc52447bd3ff12ae76f71fdd23a848316d9130f63a3843b64401aa43c74" },
            { "avutil-61.dll", "c5230ee2602733abba41bd7841027ec9cfa9f68bd3c69f4f1a54d77bf44dae7d" },
            { "swresample-7.dll", "a60a13776e4ba1d9f21717491f907af81831642cb3e88391219fff0b25041877" },
            { "swscale-10.dll", "6da807e810de3c9bcf3714d0abae3b2c4b26a365a68d65fc4b9a8a3e122f649c" },
        };

        static FlyleafDependencyInstaller()
        {
            Approved.Add("LICENSE.txt", Notice);
        }

        internal static string Destination(string root) => Path.Combine(Path.GetFullPath(root), FlyleafRuntime.FolderName);

        internal static bool FilesReady(string root) => FlyleafRuntime.NativeLibraries.All(name =>
        {
            var path = Path.Combine(Destination(root), name);
            return FFmpegSetupCheck.IsNativeFile(path, false, true) && FFmpegRuntime.PlaybackMachineMatches(path, true);
        });

        internal const string InstalledProbeArgument = "--probe-installed-playback";

        internal static bool ReadyForSetup(string root, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!FilesReady(root)) return false;
            if (FlyleafRuntime.IsInitialized ||
                !string.Equals(Path.GetFullPath(root), Path.GetFullPath(FFmpegRuntime.InstallationRoot), StringComparison.OrdinalIgnoreCase))
                return true; // An external inspection root is only checked on disk, never loaded.
            try { TestPlayerInChild(root, token, installed: true); return true; }
            catch (InvalidDataException) { return false; }
        }

        internal static async Task<string> InstallAsync(string root, IProgress<Tuple<string, int>> progress, CancellationToken token)
        {
            if (!FfmpegDependencyInstaller.Supported || FlyleafRuntime.IsInitialized)
                throw new InvalidOperationException("Automatic playback repair requires Windows x64 with playback not yet loaded.");
            root = Path.GetFullPath(root);
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                limit.CancelAfter(TimeSpan.FromMinutes(6));
                try
                {
                    return await Task.Run(async () =>
                    {
                        Directory.CreateDirectory(root);
                        FfmpegDependencyInstaller.EnsureOrdinaryDirectory(root);
                        using (File.Open(Path.Combine(root, ".playback-install.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                        {
                            if (ReadyForSetup(root, limit.Token)) return null;
                            VerifyDestination(Destination(root));
                            string stage = Path.Combine(root, ".playback-stage-" + Guid.NewGuid().ToString("N"));
                            Directory.CreateDirectory(stage);
                            try
                            {
                                string zip = Path.Combine(stage, "upstream.zip");
                                await FfmpegDependencyInstaller.DownloadAsync(zip, Archive, DownloadBytes, true, progress, limit.Token).ConfigureAwait(false);
                                return InstallArchive(zip, root, stage, progress, limit.Token);
                            }
                            finally { FfmpegDependencyInstaller.Clean(stage); }
                        }
                    }, limit.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                { throw new IOException("Automatic setup timed out. Try again or use manual setup."); }
            }
        }

        internal static string InstallArchive(string zip, string root, string stage, IProgress<Tuple<string, int>> progress, CancellationToken token)
        {
            if (FlyleafRuntime.IsInitialized) throw new InvalidOperationException("Playback is already loaded.");
            FfmpegDependencyInstaller.Report(progress, "Verifying the archive checksum…");
            FfmpegDependencyInstaller.VerifyDigest(zip, Digest, token);
            string payload = Destination(stage);
            Directory.CreateDirectory(payload);
            FfmpegDependencyInstaller.Report(progress, "Extracting the approved files…");
            ExtractExact(zip, payload, token);
            if (!FilesReady(stage)) throw new InvalidDataException("The staged playback runtime is not a complete Windows x64 FFmpeg 9 set.");
            FfmpegDependencyInstaller.Report(progress, "Testing the staged playback runtime…");
            TestPlayerInChild(stage, token);
            File.WriteAllLines(Path.Combine(payload, SourceRecord), new[]
            {
                "Flyleaf-patched FFmpeg " + Version + " LGPL shared Windows x64", "Archive: " + Archive,
                "SHA-256: " + Digest, "FFmpeg source revision: " + Source, "Build provider: " + Release,
                "License: LGPL v3 or later (see UPSTREAM-LICENSE.txt)."
            });
            token.ThrowIfCancellationRequested();
            if (ReadyForSetup(root, token)) return null;
            FfmpegDependencyInstaller.Report(progress, "Activating the verified playback libraries…");
            return FfmpegDependencyInstaller.ActivateWithValidation(payload, Destination(root), VerifyDestination, installed =>
            {
                if (!FilesReady(root)) throw new InvalidDataException("The activated runtime did not pass file validation.");
            });
        }

        private static void TestPlayerInChild(string stage, CancellationToken token, bool installed = false)
        {
            using (var child = new Process())
            {
                child.StartInfo.FileName = Environment.ProcessPath;
                child.StartInfo.ArgumentList.Add(installed ? InstalledProbeArgument : ProbeArgument);
                if (!installed) child.StartInfo.ArgumentList.Add(stage);
                child.StartInfo.WorkingDirectory = stage;
                child.StartInfo.UseShellExecute = false;
                child.StartInfo.CreateNoWindow = true;
                child.StartInfo.RedirectStandardError = true;
                child.Start();
                var details = child.StandardError.ReadToEndAsync();
                try
                {
                    var elapsed = Stopwatch.StartNew();
                    while (!child.WaitForExit(150))
                    {
                        token.ThrowIfCancellationRequested();
                        if (elapsed.Elapsed >= TimeSpan.FromSeconds(30))
                            throw new IOException("The staged playback runtime did not initialize in time.");
                    }
                    token.ThrowIfCancellationRequested();
                    if (child.ExitCode != 0)
                    {
                        string error = details.GetAwaiter().GetResult().Trim();
                        throw new InvalidDataException("Flyleaf failed to initialize the staged playback libraries (exit " +
                            child.ExitCode + "). " + error);
                    }
                }
                finally
                {
                    try { if (!child.HasExited) { child.Kill(); child.WaitForExit(3000); } }
                    catch (InvalidOperationException) { }
                }
            }
        }

        internal static void ValidateProbeFiles(string stage)
        {
            stage = Path.GetFullPath(stage);
            string installation = Path.GetFullPath(FFmpegRuntime.InstallationRoot);
            if (!string.Equals(Path.GetDirectoryName(stage), installation, StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFileName(stage).StartsWith(".playback-stage-", StringComparison.Ordinal))
                throw new InvalidDataException("Staged playback must be in the local setup directory.");
            string payload = Destination(stage);
            FfmpegDependencyInstaller.EnsureOrdinaryDirectory(installation);
            FfmpegDependencyInstaller.EnsureOrdinaryDirectory(stage);
            VerifyDestination(payload);
            foreach (var file in RuntimeDigests)
                FfmpegDependencyInstaller.VerifyDigest(Path.Combine(payload, file.Key), file.Value, CancellationToken.None);
        }

        internal static void ExtractExact(string file, string payload, CancellationToken token)
        {
            using (var input = File.OpenRead(file))
            using (var zip = new ZipArchive(input, ZipArchiveMode.Read, false))
            {
                if (zip.Entries.Count > 12) throw new InvalidDataException("The archive contains too many entries.");
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var mapped = new List<ZipArchiveEntry>();
                long expanded = 0;
                foreach (var entry in zip.Entries)
                {
                    token.ThrowIfCancellationRequested();
                    string path = entry.FullName;
                    int kind = (int)((uint)entry.ExternalAttributes >> 16) & 0xF000;
                    if (!Approved.ContainsKey(path) || !names.Add(path) ||
                        (entry.ExternalAttributes & 0x400) != 0 || (kind != 0 && kind != 0x8000))
                        throw new InvalidDataException("The archive contains an unsafe, unexpected, or duplicate entry.");
                    if (entry.Length < 0 || entry.Length > ExpandedLimit - expanded)
                        throw new InvalidDataException("The expanded archive exceeds the safety limit.");
                    expanded += entry.Length;
                    if (entry.Length <= 0 || entry.Length > (path.EndsWith(".dll", StringComparison.Ordinal) ? 128L * 1024 * 1024 : 256 * 1024))
                        throw new InvalidDataException("An approved file has an invalid size.");
                    mapped.Add(entry);
                }
                if (mapped.Count != Approved.Count) throw new InvalidDataException("The archive is missing approved files.");
                foreach (var entry in mapped)
                    using (var source = entry.Open())
                    using (var output = File.Open(Path.Combine(payload, Approved[entry.FullName]), FileMode.CreateNew, FileAccess.Write, FileShare.None))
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

        private static void VerifyDestination(string destination)
        {
            if (!Directory.Exists(destination)) return;
            FfmpegDependencyInstaller.EnsureOrdinaryDirectory(destination);
            var allowed = new HashSet<string>(Approved.Values, StringComparer.OrdinalIgnoreCase) { SourceRecord, FfmpegDependencyInstaller.SetupNote };
            foreach (var name in Directory.EnumerateFileSystemEntries(destination))
                if (!allowed.Contains(Path.GetFileName(name)) ||
                    (File.GetAttributes(name) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                    throw new IOException("The playback folder contains other files or links. Use manual setup to keep them in place.");
        }
    }
}
