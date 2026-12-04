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
        internal const string Version = "9.1-7-gb19b76de55";
        internal const string Release = "https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/tag/autobuild-2026-12-03-12-48";
        internal const string Source = "https://github.com/FFmpeg/FFmpeg/commit/b19b76de55";
        private const string Package = "ffmpeg-n" + Version + "-win64-lgpl-shared-9.1";
        internal const string Archive = "https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/autobuild-2026-12-03-12-48/" + Package + ".zip";
        internal const string Digest = "17ded4428c0897adc2fb114ef399bd98a2f8ef6d2047ed2656042e92bda31a9b";
        internal const long DownloadBytes = 82802100;
        internal const string ProbeArgument = "--validate-staged-playback";
        private const string Notice = "UPSTREAM-LICENSE.txt";
        private const string SourceRecord = "JVT-PLAYBACK-SOURCE.txt";
        private const long ExpandedLimit = 350L * 1024 * 1024;
        private static readonly Dictionary<string, string> Approved = FlyleafRuntime.NativeLibraries.ToDictionary(
            name => Package + "/bin/" + name, StringComparer.Ordinal);

        private static readonly Dictionary<string, string> RuntimeDigests = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "avcodec-63.dll", "853bb9cdc32aac0798e622f764d4cdd974f1b5642fc5c9b6e55ff67c6439fa1a" },
            { "avdevice-63.dll", "1b2cc4111a1efba09630de9577111f966319030b5b9c2260252a8f2dd609ab0a" },
            { "avfilter-12.dll", "a7fb62157ac498cadea630108c6228ef411f4cf4458c3e16a7589bbb0c1d8c56" },
            { "avformat-63.dll", "35745595f87f02d675360394fc6a098e97076e7e45d8f7c527e6f1384f297ce5" },
            { "avutil-61.dll", "4ddafd68b2072870786178fd7f9ddad4ab95ec7fb1bd25b151319ba0357d6212" },
            { "swresample-7.dll", "a5394172c4bb545f28c4581bf44d9acc6da9786f54b225930611da8f5a0e4338" },
            { "swscale-10.dll", "a887632a1bc82b90760f4b431eb99a6e46bd3cb5bb2e28c9fcf52e233c57f795" },
        };

        static FlyleafDependencyInstaller()
        {
            Approved.Add(Package + "/LICENSE.txt", Notice);
        }

        internal static string Destination(string root) => Path.Combine(Path.GetFullPath(root), FlyleafRuntime.FolderName);

        internal static bool FilesReady(string root) => FlyleafRuntime.NativeLibraries.All(name =>
        {
            var path = Path.Combine(Destination(root), name);
            return FFmpegSetupCheck.IsNativeFile(path, false, true) && FFmpegRuntime.PlaybackMachineMatches(path, true);
        });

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
                            if (FilesReady(root)) return null;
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
                "FFmpeg-Builds FFmpeg " + Version + " LGPL shared Windows x64", "Archive: " + Archive,
                "SHA-256: " + Digest, "FFmpeg source revision: " + Source, "Build provider: " + Release,
                "License: LGPL v3 or later (see UPSTREAM-LICENSE.txt)."
            });
            token.ThrowIfCancellationRequested();
            if (FilesReady(root)) return null;
            FfmpegDependencyInstaller.Report(progress, "Activating the verified playback libraries…");
            return FfmpegDependencyInstaller.ActivateWithValidation(payload, Destination(root), VerifyDestination, installed =>
            {
                if (!FilesReady(root)) throw new InvalidDataException("The activated runtime did not pass file validation.");
            });
        }

        private static void TestPlayerInChild(string stage, CancellationToken token)
        {
            using (var child = new Process())
            {
                child.StartInfo.FileName = Environment.ProcessPath;
                child.StartInfo.ArgumentList.Add(ProbeArgument);
                child.StartInfo.ArgumentList.Add(stage);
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

        private static bool CatalogEntry(string path, string[] segments, bool directory)
        {
            if (segments.Length == 1) return directory;
            string section = segments[1];
            if (section == "bin")
                return (segments.Length == 2 && directory) || (!directory && segments.Length == 3 &&
                    (Approved.ContainsKey(path) || segments[2] == "ffmpeg.exe" || segments[2] == "ffprobe.exe" || segments[2] == "ffplay.exe"));
            return Approved.ContainsKey(path) && !directory || section == "doc" || section == "include" ||
                section == "lib" || section == "presets";
        }

        internal static void ExtractExact(string file, string payload, CancellationToken token)
        {
            using (var input = File.OpenRead(file))
            using (var zip = new ZipArchive(input, ZipArchiveMode.Read, false))
            {
                if (zip.Entries.Count > 256) throw new InvalidDataException("The archive contains too many entries.");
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
                        segments[0] != Package || segments.Any(x => x.Length == 0 || x == "." || x == ".." ||
                            x.EndsWith(" ", StringComparison.Ordinal) || x.EndsWith(".", StringComparison.Ordinal) ||
                            x.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) || !names.Add(path.TrimEnd('/')) ||
                        (entry.ExternalAttributes & 0x400) != 0 || (kind != 0 && kind != (directory ? 0x4000 : 0x8000)) ||
                        (directory && entry.Length != 0) || !CatalogEntry(path, segments, directory))
                        throw new InvalidDataException("The archive contains an unsafe, unexpected, or duplicate entry.");
                    if (entry.Length < 0 || entry.Length > ExpandedLimit - expanded)
                        throw new InvalidDataException("The expanded archive exceeds the safety limit.");
                    expanded += entry.Length;
                    if (!directory && Approved.ContainsKey(path))
                    {
                        if (entry.Length <= 0 || entry.Length > (path.EndsWith(".dll", StringComparison.Ordinal) ? 128L * 1024 * 1024 : 256 * 1024))
                            throw new InvalidDataException("An approved file has an invalid size.");
                        mapped.Add(entry);
                    }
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
