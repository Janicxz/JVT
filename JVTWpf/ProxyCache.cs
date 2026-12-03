using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace JVTWpf
{
    internal sealed class ProxyOptions
    {
        internal readonly string Root;
        internal readonly int Height, Crf, GiB;
        internal ProxyOptions(string root, int height, int crf, int gib)
        {
            if (string.IsNullOrWhiteSpace(root) || !Path.IsPathRooted(root))
                throw new InvalidDataException("Choose an absolute cache folder.");
            Root = Path.GetFullPath(root);
            if (Root.StartsWith(@"\\", StringComparison.Ordinal) || height != 360 && height != 540 && height != 720 ||
                crf != 20 && crf != 24 && crf != 28 || gib < 1 || gib > 64)
                throw new InvalidDataException("Use a local cache folder and a budget of 1–64 GiB.");
            Height = height; Crf = crf; GiB = gib;
        }
        internal long Limit { get { return GiB * 1073741824L; } }
        internal string DirectoryPath { get { return Path.Combine(Root, "JVT-proxy-v1"); } }
        internal static string SettingsPath { get { return Path.Combine(AppPaths.Settings, "playback-proxy.txt"); } }
        internal static ProxyOptions Load()
        {
            try
            {
                if (new FileInfo(SettingsPath).Length <= 8192)
                {
                    var lines = File.ReadAllLines(SettingsPath);
                    if (lines.Length == 4) return new ProxyOptions(lines[0], int.Parse(lines[1], CultureInfo.InvariantCulture),
                        int.Parse(lines[2], CultureInfo.InvariantCulture), int.Parse(lines[3], CultureInfo.InvariantCulture));
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is ArgumentException ||
                ex is UnauthorizedAccessException || ex is FormatException || ex is OverflowException) { }
            return new ProxyOptions(Path.Combine(AppPaths.Settings, "preview-cache"), 720, 24, 10);
        }
        internal void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
            string temp = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllLines(temp, new[] { Root, Height.ToString(CultureInfo.InvariantCulture),
                    Crf.ToString(CultureInfo.InvariantCulture), GiB.ToString(CultureInfo.InvariantCulture) });
                if (File.Exists(SettingsPath)) File.Replace(temp, SettingsPath, null);
                else File.Move(temp, SettingsPath);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    internal static class ProxyCache
    {
        private const long MinFreeBytes = 256L * 1024 * 1024;
        private const int MaxTimestamps = 5000000;
        private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
        private static readonly object CacheLock = new object();
        private static readonly HashSet<string> Active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private const string FormatVersion = "1";
        internal const string PrecisionFailure = "Proxy rejected: source and proxy timestamps could not be matched reliably.";

        internal static void Pin(string path) { lock (CacheLock) Active.Add(path); }
        internal static void Unpin(string path) { lock (CacheLock) Active.Remove(path); }

        internal static string Find(string original, ProxyOptions options)
        {
            if (!File.Exists(original) || !Directory.Exists(options.DirectoryPath)) return null;
            RefuseUnsafeFolder(options.DirectoryPath);
            var expected = Path.Combine(options.DirectoryPath, SourceKey(original, options) + ".mp4");
            if (!Managed(expected)) return null;
            File.SetLastAccessTimeUtc(expected + ".jvt-proxy", DateTime.UtcNow);
            return expected;
        }

        internal static string Create(string original, ProxyOptions options, CancellationToken token, Action<string> stage)
        {
            token.ThrowIfCancellationRequested();
            string folder = options.DirectoryPath;
            original = Path.GetFullPath(original);
            RefuseUnsafeFolder(folder);
            if (original.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Original recordings cannot be stored inside the managed proxy folder.");
            string key = SourceKey(original, options);
            var hit = Find(original, options);
            if (hit != null) return hit;
            Directory.CreateDirectory(folder);
            RefuseUnsafeFolder(folder);
            // Separate process locks prevent simultaneous generation or clear in this cache.
            using (var access = Lock(folder))
            {
                hit = Find(original, options);
                if (hit != null) return hit;
                var free = new DriveInfo(Path.GetPathRoot(folder));
                if (free.AvailableFreeSpace < MinFreeBytes)
                    throw new IOException("Not enough free space for a proxy.");
                var ffmpeg = FFmpegRuntime.GetEncoderPath();
                var probe = Path.Combine(Path.GetDirectoryName(ffmpeg), "ffprobe.exe");
                if (!File.Exists(probe)) throw new FileNotFoundException("Put ffprobe.exe beside the standalone ffmpeg.exe.");
                stage("Inspecting original timestamps…");
                var reference = Inspect(probe, original, token);
                if (reference.Any(stream => stream.Type == "audio" && stream.Codec != "aac"))
                    throw new InvalidDataException("Only AAC or silent recordings can currently be proxied without changing audio timing.");
                string partial = Path.Combine(folder, ".jvt-proxy-" + Guid.NewGuid().ToString("N") + ".tmp.mp4");
                string final = Path.Combine(folder, key + ".mp4");
                string manifest = final + ".jvt-proxy";
                try
                {
                    long bytesInUse = Trim(folder, options.Limit, 0, false).Remaining;
                    stage("Generating proxy…");
                    Run(ffmpeg, "-nostdin -hide_banner -v error -copyts -i " + Quote(original) +
                        " -map 0:v:0 -map 0:a? -vf \"scale=-2:min(ih\\," + options.Height.ToString(Culture) + "),format=yuv420p\"" +
                        " -c:v libx264 -preset ultrafast -crf " + options.Crf.ToString(Culture) +
                        " -bf 0 -g 24 -fps_mode passthrough -enc_time_base demux -video_track_timescale 1000000" +
                        " -c:a copy -map_metadata -1 -map_chapters -1 -avoid_negative_ts disabled -movflags +faststart -n " + Quote(partial),
                        token, _ => { }, () =>
                        {
                            if (free.AvailableFreeSpace < MinFreeBytes) throw new IOException("Not enough free space for a proxy.");
                            if (File.Exists(partial) && new FileInfo(partial).Length > options.Limit - bytesInUse)
                            {
                                bytesInUse = Trim(folder, options.Limit, new FileInfo(partial).Length, false).Remaining;
                                if (new FileInfo(partial).Length > options.Limit - bytesInUse)
                                    throw new IOException("This proxy does not fit within the cache budget.");
                            }
                        });
                    stage("Verifying A/V timestamps and seek…");
                    Verify(probe, ffmpeg, original, partial, reference, token);
                    if (!StringComparer.OrdinalIgnoreCase.Equals(key, SourceKey(original, options)))
                        throw new IOException("The original changed during proxy creation.");
                    token.ThrowIfCancellationRequested();
                    long proxySize = new FileInfo(partial).Length;
                    if (Trim(folder, options.Limit, proxySize, false).Remaining > options.Limit - proxySize)
                        throw new IOException("This proxy does not fit within the cache budget.");
                    if (File.Exists(final) || File.Exists(manifest))
                        throw new IOException("That cache entry is invalid. Choose a different cache folder.");
                    File.Move(partial, final);
                    try
                    {
                        File.WriteAllLines(manifest, new[] { FormatVersion, proxySize.ToString(Culture),
                            File.GetLastWriteTimeUtc(final).Ticks.ToString(Culture) });
                    }
                    catch
                    {
                        File.Delete(final);
                        throw;
                    }
                    return final;
                }
                finally { if (File.Exists(partial)) File.Delete(partial); }
            }
        }

        internal static int Clear(ProxyOptions options)
        {
            if (!Directory.Exists(options.DirectoryPath)) return 0;
            RefuseUnsafeFolder(options.DirectoryPath);
            using (Lock(options.DirectoryPath))
                return Trim(options.DirectoryPath, 0, 0, true).Removed;
        }

        private sealed class CacheState { internal long Remaining; internal int Removed; }
        private static CacheState Trim(string folder, long max, long reserve, bool clear)
        {
            lock (CacheLock)
            {
                var files = new DirectoryInfo(folder).EnumerateFiles("*.jvt-proxy")
                    .Where(file => IsOwnedManifest(file.FullName)).OrderBy(file => file.LastAccessTimeUtc).ToArray();
                var state = new CacheState();
                foreach (var manifest in files)
                {
                    string video = manifest.FullName.Substring(0, manifest.FullName.Length - ".jvt-proxy".Length);
                    if (File.Exists(video) && !IsLink(video)) state.Remaining += new FileInfo(video).Length;
                }
                foreach (var manifest in files)
                {
                    if (!clear && state.Remaining <= max - reserve) break;
                    string video = manifest.FullName.Substring(0, manifest.FullName.Length - ".jvt-proxy".Length);
                    if (Active.Contains(video) || IsLink(video) || File.Exists(video) && !Managed(video)) continue;
                    try
                    {
                        long bytes = File.Exists(video) ? new FileInfo(video).Length : 0;
                        if (File.Exists(video))
                        {
                            using (new FileStream(video, FileMode.Open, FileAccess.Read, FileShare.None)) { }
                            File.Delete(video);
                        }
                        manifest.Delete();
                        state.Remaining -= bytes;
                        state.Removed++;
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                return state;
            }
        }

        private static FileStream Lock(string folder)
        {
            string path = Path.Combine(folder, ".jvt-cache.lock");
            if (IsLink(path)) throw new IOException("A proxy cache lock cannot be a shortcut or link.");
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }

        private static bool IsLink(string path)
        {
            return (File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }

        private static void RefuseUnsafeFolder(string folder)
        {
            for (var directory = new DirectoryInfo(folder); directory != null; directory = directory.Parent)
                if (IsLink(directory.FullName)) throw new IOException("The proxy cache cannot be stored beneath a shortcut or link.");
        }

        private static bool IsOwnedManifest(string path)
        {
            string name = Path.GetFileName(path);
            if (name.Length != 64 + ".mp4.jvt-proxy".Length ||
                !name.EndsWith(".mp4.jvt-proxy", StringComparison.Ordinal) || name.Take(64).Any(c => !Uri.IsHexDigit(c)) || IsLink(path))
                return false;
            var info = new FileInfo(path);
            if (!info.Exists || info.Length < 4 || info.Length > 96) return false;
            try
            {
                var lines = File.ReadAllLines(path);
                long length, stamp;
                return lines.Length == 3 && lines[0] == FormatVersion && long.TryParse(lines[1], out length) && length > 0 &&
                    long.TryParse(lines[2], out stamp) && stamp > 0;
            }
            catch (IOException) { return false; }
        }

        private static bool Managed(string path)
        {
            var info = new FileInfo(path);
            if (!info.Exists || IsLink(path) || !IsOwnedManifest(path + ".jvt-proxy")) return false;
            var lines = File.ReadAllLines(path + ".jvt-proxy");
            return lines[1] == info.Length.ToString(Culture) && lines[2] == info.LastWriteTimeUtc.Ticks.ToString(Culture);
        }

        private static string SourceKey(string path, ProxyOptions options)
        {
            var info = new FileInfo(path);
            if (!info.Exists) throw new FileNotFoundException("The original recording is missing.", path);
            var bytes = new byte[65536];
            using (var hash = SHA256.Create())
            using (var input = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var metadata = Encoding.UTF8.GetBytes(string.Join("|", FormatVersion, info.FullName.ToUpperInvariant(),
                    info.Length.ToString(Culture), info.LastWriteTimeUtc.Ticks.ToString(Culture),
                    options.Height.ToString(Culture), options.Crf.ToString(Culture)));
                hash.TransformBlock(metadata, 0, metadata.Length, metadata, 0);
                int count = input.Read(bytes, 0, bytes.Length);
                hash.TransformBlock(bytes, 0, count, bytes, 0);
                input.Position = Math.Max(0, input.Length - bytes.Length);
                count = input.Read(bytes, 0, bytes.Length);
                hash.TransformFinalBlock(bytes, 0, count);
                return BitConverter.ToString(hash.Hash).Replace("-", "").ToLowerInvariant();
            }
        }

        private sealed class StreamDetails
        {
            internal string Codec, Type;
            internal double Start, Duration;
        }
        private static List<StreamDetails> Inspect(string probe, string path, CancellationToken token)
        {
            var streams = new List<StreamDetails>();
            Run(probe, "-v error -show_entries stream=codec_type,codec_name,start_time,duration:format=start_time,duration -of compact=print_section=1:nokey=0 " +
                Quote(path), token, line =>
            {
                if (!line.StartsWith("stream|", StringComparison.Ordinal) && !line.StartsWith("format|", StringComparison.Ordinal)) return;
                var fields = line.Split('|').Skip(1).Where(f => f.Contains("=")).Select(f => f.Split(new[] { '=' }, 2))
                    .ToLookup(f => f[0], f => f[1]);
                string type = line.StartsWith("format|", StringComparison.Ordinal) ? "format" : fields["codec_type"].FirstOrDefault();
                if (type != "audio" && type != "video" && type != "format") return;
                double start, duration;
                if (!double.TryParse(fields["start_time"].FirstOrDefault(), NumberStyles.Float, Culture, out start) ||
                    double.IsNaN(start) || double.IsInfinity(start)) throw new InvalidDataException(PrecisionFailure);
                if (!double.TryParse(fields["duration"].FirstOrDefault(), NumberStyles.Float, Culture, out duration))
                    duration = double.NaN;
                streams.Add(new StreamDetails { Codec = fields["codec_name"].FirstOrDefault(), Type = type, Start = start, Duration = duration });
            });
            var format = streams.LastOrDefault(s => s.Type == "format");
            if (format == null || double.IsNaN(format.Duration) || double.IsInfinity(format.Duration) || format.Duration <= 0 ||
                Math.Abs(format.Start) > .001 || streams.Count(s => s.Type == "video") != 1 || streams.Count > 10)
                throw new InvalidDataException(PrecisionFailure);
            return streams.OrderBy(s => s.Type == "video" ? 0 : s.Type == "audio" ? 1 : 2).ToList();
        }

        private static long[] Packets(string probe, string input, string select, bool audio, CancellationToken token)
        {
            var times = new List<long>();
            Run(probe, "-v error -select_streams " + select + " -show_entries packet=" +
                (audio ? "pts_time,duration_time" : "pts_time") + " -of compact=p=0:nk=1 " + Quote(input), token, line =>
            {
                if (line.Length == 0) return;
                var values = line.Split('|');
                if (times.Count >= MaxTimestamps || !TryTicks(values[0], out long pts))
                    throw new InvalidDataException(PrecisionFailure);
                times.Add(pts);
                if (audio)
                {
                    if (values.Length < 2 || !TryTicks(values[1], out long duration)) throw new InvalidDataException(PrecisionFailure);
                    times.Add(duration);
                }
            });
            if (times.Count == 0) throw new InvalidDataException(PrecisionFailure);
            if (!audio) times.Sort();
            return times.ToArray();
        }

        private static bool TryTicks(string text, out long ticks)
        {
            double seconds;
            ticks = 0;
            if (!double.TryParse(text, NumberStyles.Float, Culture, out seconds) ||
                !(seconds > -TimeSpan.MaxValue.TotalSeconds && seconds < TimeSpan.MaxValue.TotalSeconds)) return false;
            ticks = (long)Math.Round(seconds * TimeSpan.TicksPerSecond);
            return true;
        }

        private static void Verify(string probe, string ffmpeg, string source, string proxy, List<StreamDetails> reference, CancellationToken token)
        {
            var found = Inspect(probe, proxy, token);
            if (reference.Count != found.Count || found[0].Codec != "h264") throw new InvalidDataException(PrecisionFailure);
            for (int i = 0; i < reference.Count; i++)
            {
                if (reference[i].Type != found[i].Type || Math.Abs(reference[i].Start - found[i].Start) > .001 ||
                    !double.IsNaN(reference[i].Duration) && !double.IsNaN(found[i].Duration) &&
                    Math.Abs(reference[i].Duration - found[i].Duration) > .01) throw new InvalidDataException(PrecisionFailure);
                if (reference[i].Type == "format") continue;
                bool audio = i > 0;
                string stream = audio ? "a:" + (i - 1).ToString(Culture) : "v:0";
                var original = Packets(probe, source, stream, audio, token);
                var converted = Packets(probe, proxy, stream, audio, token);
                if (original.Length != converted.Length) throw new InvalidDataException(PrecisionFailure);
                for (int n = 0; n < original.Length; n++)
                    if (Math.Abs((double)original[n] - converted[n]) > TimeSpan.TicksPerMillisecond ||
                        !audio && n > 0 && original[n] <= original[n - 1])
                        throw new InvalidDataException(PrecisionFailure);
                if (audio) continue;
                foreach (int point in new[] { original.Length / 4, original.Length * 3 / 4 }.Distinct())
                {
                    double seek = original[point] / (double)TimeSpan.TicksPerSecond;
                    double observed = double.NaN;
                    Run(ffmpeg, "-nostdin -hide_banner -v info -ss " + Math.Max(0, seek - .0005).ToString("0.000000", Culture) +
                        " -copyts -i " + Quote(proxy) + " -vf showinfo -frames:v 1 -an -sn -f null -", token,
                        _ => { }, null, line =>
                        {
                            const string marker = "pts_time:";
                            int at = line.IndexOf(marker, StringComparison.Ordinal);
                            if (at < 0 || !double.IsNaN(observed)) return;
                            string field = line.Substring(at + marker.Length).TrimStart().Split(' ')[0];
                            if (double.TryParse(field, NumberStyles.Float, Culture, out double result)) observed = result;
                        });
                    if (double.IsNaN(observed) || Math.Abs(observed - seek) > .002)
                        throw new InvalidDataException(PrecisionFailure);
                }
            }
        }

        private static void Run(string program, string args, CancellationToken token, Action<string> line,
            Action guard = null, Action<string> errorLine = null)
        {
            token.ThrowIfCancellationRequested();
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var process = Process.Start(new ProcessStartInfo
            {
                FileName = program, Arguments = args, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            }))
            {
                limit.CancelAfter(TimeSpan.FromMinutes(45));
                using (limit.Token.Register(() => FFmpegEncoder.TryStop(process)))
                {
                    var stdout = Task.Run(() => ReadLines(process.StandardOutput, line, limit.Token));
                    var stderr = Task.Run(() => ReadLines(process.StandardError, errorLine ?? (_ => { }), limit.Token));
                    try
                    {
                        while (!process.WaitForExit(200))
                        {
                            limit.Token.ThrowIfCancellationRequested();
                            if (stdout.IsFaulted) stdout.GetAwaiter().GetResult();
                            if (stderr.IsFaulted) stderr.GetAwaiter().GetResult();
                            guard?.Invoke();
                        }
                        limit.Token.ThrowIfCancellationRequested();
                        stdout.GetAwaiter().GetResult();
                        stderr.GetAwaiter().GetResult();
                        guard?.Invoke();
                        if (process.ExitCode != 0) throw new InvalidDataException(PrecisionFailure);
                    }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested)
                    {
                        throw new IOException("Proxy processing reached its time limit.");
                    }
                    finally
                    {
                        if (!process.HasExited) FFmpegEncoder.TryStop(process);
                        try { Task.WaitAll(new[] { stdout, stderr }, 2000); } catch (AggregateException) { }
                    }
                }
            }
        }
        private static void ReadLines(StreamReader reader, Action<string> accept, CancellationToken token)
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                token.ThrowIfCancellationRequested();
                accept(line);
            }
        }
        private static string Quote(string path) { return "\"" + path + "\""; }
    }
}
