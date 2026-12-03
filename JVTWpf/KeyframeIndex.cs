using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace JVTWpf
{
    internal static class KeyframeIndex
    {
        private const int CacheCapacity = 6;
        private const int MaxKeys = 60000;
        private static readonly object CacheLock = new object();
        private static readonly LinkedList<KeyValuePair<string, long[]>> Cache =
            new LinkedList<KeyValuePair<string, long[]>>();
        private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

        internal static long[] Load(string path, string probe, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!File.Exists(probe)) throw new FileNotFoundException("ffprobe.exe");
            string identity = Identity(path, probe);
            lock (CacheLock)
            {
                var node = Cache.First;
                while (node != null)
                {
                    if (StringComparer.OrdinalIgnoreCase.Equals(node.Value.Key, identity))
                    {
                        Cache.Remove(node);
                        Cache.AddFirst(node);
                        return node.Value.Value;
                    }
                    node = node.Next;
                }
            }

            var origin = new List<string>();
            Probe(probe, "-show_entries format=start_time -of csv=p=0", path, line =>
            {
                if (origin.Count == 0) origin.Add(line);
            }, token);
            double offset;
            if (origin.Count == 0 || !double.TryParse(origin[0], NumberStyles.Float, Culture, out offset))
                throw new InvalidDataException("Unknown source time base.");
            var keys = new List<long>();
            Probe(probe, "-select_streams v:0 -skip_frame nokey -show_frames " +
                "-show_entries frame=best_effort_timestamp_time -of compact=p=0:nk=1", path, line =>
            {
                double timestamp;
                if (!double.TryParse(line.Split('|')[0], NumberStyles.Float, Culture, out timestamp)) return;
                double seconds = timestamp - offset;
                if (seconds < -0.001 || seconds >= TimeSpan.MaxValue.TotalSeconds || double.IsNaN(seconds)) return;
                if (keys.Count == MaxKeys) throw new InvalidDataException("Keyframe index exceeded its safety limit.");
                keys.Add((long)Math.Round(Math.Max(0, seconds) * TimeSpan.TicksPerSecond));
            }, token);
            token.ThrowIfCancellationRequested();
            if (keys.Count == 0 || identity != Identity(path, probe))
                throw new InvalidDataException("No stable keyframes were indexed.");
            var result = keys.Distinct().OrderBy(x => x).ToArray();
            lock (CacheLock)
            {
                Cache.AddFirst(new KeyValuePair<string, long[]>(identity, result));
                while (Cache.Count > CacheCapacity) Cache.RemoveLast();
            }
            return result;
        }

        private static string Identity(string path, string probe)
        {
            var file = new FileInfo(path);
            if (!file.Exists) throw new FileNotFoundException("Recording is missing.", path);
            return file.FullName + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks + "|" + probe;
        }

        private static void Probe(string probe, string args, string path, Action<string> accept, CancellationToken token)
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var process = Process.Start(new ProcessStartInfo
            {
                FileName = probe, Arguments = "-v error " + args + " \"" + path + "\"",
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            }))
            {
                limit.CancelAfter(TimeSpan.FromSeconds(30));
                using (limit.Token.Register(() => FFmpegEncoder.TryStop(process)))
                {
                    try
                    {
                        var errorDrain = process.StandardError.ReadToEndAsync();
                        string line;
                        while ((line = process.StandardOutput.ReadLine()) != null)
                        {
                            limit.Token.ThrowIfCancellationRequested();
                            accept(line);
                        }
                        process.WaitForExit();
                        token.ThrowIfCancellationRequested();
                        if (limit.IsCancellationRequested || process.ExitCode != 0)
                            throw new InvalidDataException("FFprobe could not index keyframes.");
                        errorDrain.GetAwaiter().GetResult();
                    }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested)
                    {
                        throw new InvalidDataException("FFprobe keyframe indexing reached its time limit.");
                    }
                    finally { if (!process.HasExited) FFmpegEncoder.TryStop(process); }
                }
            }
        }

        internal static long? Nearest(long[] keys, long requested, long lower, long upper)
        {
            if (keys == null || keys.Length == 0 || upper < lower) return null;
            int split = Array.BinarySearch(keys, requested);
            if (split < 0) split = ~split;
            long? before = split > 0 && keys[split - 1] >= lower && keys[split - 1] <= upper
                ? (long?)keys[split - 1] : null;
            long? after = split < keys.Length && keys[split] >= lower && keys[split] <= upper
                ? (long?)keys[split] : null;
            if (before == null) return after;
            if (after == null) return before;
            return requested - before.Value <= after.Value - requested ? before : after;
        }

        internal static long? Adjacent(long[] keys, long requested, bool forward)
        {
            if (keys == null) return null;
            const long tolerance = TimeSpan.TicksPerMillisecond * 2;
            int at = Array.BinarySearch(keys, requested + (forward ? tolerance : -tolerance));
            at = at < 0 ? (forward ? ~at : ~at - 1) : at + (forward ? 1 : -1);
            return at >= 0 && at < keys.Length ? (long?)keys[at] : null;
        }
    }
}
