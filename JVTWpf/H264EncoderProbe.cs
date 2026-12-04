using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace JVTWpf
{
    internal sealed class H264EncoderOption
    {
        internal H264EncoderOption(string id, string label, bool ready, string detail) : this(id, label, ready, detail, false) { }

        internal H264EncoderOption(string id, string label, bool ready, string detail, bool qualityReady)
        {
            Id = id;
            Label = label;
            Ready = ready;
            Detail = detail;
            QualityReady = qualityReady;
        }

        public string Id { get; private set; }
        public string Label { get; private set; }
        public bool Ready { get; private set; }
        public bool QualityReady { get; private set; }
        public string Detail { get; private set; }
    }

    internal static class H264EncoderProbe
    {
        internal const string Cpu = "libx264";
        private static readonly string[] Ids = { Cpu, "h264_nvenc", "h264_amf", "h264_qsv" };
        private static readonly string[] Labels = { "Software (libx264)", "NVIDIA NVENC", "AMD AMF", "Intel Quick Sync" };

        private static readonly string[] Hevc = { "libx265", "hevc_nvenc", "hevc_amf", "hevc_qsv" };
        private static readonly string[] Av1 = { "libaom-av1", "av1_nvenc", "av1_amf", "av1_qsv" };
        internal static string[] Encoders(string codec) { return codec == "AV1" ? Av1 : codec == "HEVC" ? Hevc : Ids; }
        internal static string Software(string codec) { return Encoders(codec)[0]; }
        internal static bool IsHardware(string id) { return IsKnown(id) && !id.StartsWith("lib", StringComparison.Ordinal); }
        internal static string EncoderOptions(string id)
        {
            if (id == "libaom-av1") return "-pix_fmt yuv420p -cpu-used 6 -row-mt 1 -threads 4 ";
            if (id == "libx265") return "-pix_fmt yuv420p -preset medium ";
            return IsHardware(id) ? "-pix_fmt " + PixelFormat(id) + " " : "-preset medium ";
        }

        internal static bool IsKnown(string id) { return Ids.Concat(Hevc).Concat(Av1).Contains(id, StringComparer.Ordinal); }
        internal static string Label(string id)
        {
            int index = Array.IndexOf(Ids, id);
            if (index >= 0) return Labels[index];
            if (id == "libx265") return "Software (libx265)";
            if (id == "libaom-av1") return "Software (libaom AV1)";
            if (id.EndsWith("_nvenc", StringComparison.Ordinal)) return "NVIDIA NVENC";
            if (id.EndsWith("_amf", StringComparison.Ordinal)) return "AMD AMF";
            if (id.EndsWith("_qsv", StringComparison.Ordinal)) return "Intel Quick Sync";
            return id;
        }

        internal static string PixelFormat(string id) { return id.EndsWith("_qsv", StringComparison.Ordinal) || id.EndsWith("_amf", StringComparison.Ordinal) ? "nv12" : "yuv420p"; }

        internal static async Task<H264EncoderOption[]> DetectAsync(string executable)
        {
            return await DetectAsync(executable, Run).ConfigureAwait(false);
        }

        internal static async Task<H264EncoderOption[]> DetectAsync(string executable,
            Func<string, string, Tuple<int, string, string>> run)
        {
            return await DetectSetAsync(executable, run, Ids).ConfigureAwait(false);
        }

        private static readonly object CacheLock = new object();
        private static string cachedProbePath;
        private static DateTime cachedProbeStamp;
        private static long cachedProbeSize;
        private static Task<H264EncoderOption[]> cachedProbe;
        internal static Task<H264EncoderOption[]> DetectAllAsync(string executable)
        {
            var binary = new FileInfo(executable);
            lock (CacheLock)
            {
                if (cachedProbe == null || cachedProbe.IsFaulted ||
                    cachedProbePath != binary.FullName || cachedProbeStamp != binary.LastWriteTimeUtc ||
                    cachedProbeSize != binary.Length)
                {
                    cachedProbePath = binary.FullName;
                    cachedProbeStamp = binary.LastWriteTimeUtc;
                    cachedProbeSize = binary.Length;
                    cachedProbe = DetectSetAsync(executable, Run, Ids.Concat(Hevc).Concat(Av1).ToArray());
                }
                return cachedProbe;
            }
        }

        private static async Task<H264EncoderOption[]> DetectSetAsync(string executable,
            Func<string, string, Tuple<int, string, string>> run, string[] ids)
        {
            var listing = await Task.Run(() => run(executable, "-encoders")).ConfigureAwait(false);
            if (listing.Item1 != 0)
                return ids.Select(id => new H264EncoderOption(id, Label(id), false, Reason(listing.Item3))).ToArray();
            var registered = new HashSet<string>(listing.Item2.Split(new[] { '\r', '\n' },
                StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split((char[])null,
                    StringSplitOptions.RemoveEmptyEntries)).Where(parts => parts.Length > 1 &&
                    parts[0].Length == 6 && parts[0][0] == 'V').Select(parts => parts[1]), StringComparer.Ordinal);

            return await Task.WhenAll(ids.Select(id => Task.Run(() =>
            {
                if (!registered.Contains(id)) return new H264EncoderOption(id, Label(id), false, "Not included in this FFmpeg build.");
                // A tiny software fixture may be below a hardware encoder’s minimum frame size.
                string sample = IsHardware(id) ? "640x480" : "128x128";
                string fixture = "-f lavfi -i color=c=black:s=" + sample + ":r=30 -frames:v 2 -an -c:v ";
                string temp = Path.Combine(Path.GetTempPath(), "jvt-codec-probe-" + Guid.NewGuid().ToString("N") + ".mp4");
                Tuple<int, string, string> result;
                try
                {
                    result = run(executable, fixture + id + " " +
                        EncoderOptions(id) + " -b:v 1000k -f mp4 \"" + temp + "\"");
                }
                finally
                {
                    try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
                bool qualityReady = result.Item1 == 0 && (!IsHardware(id) ||
                    Ids.Contains(id, StringComparer.Ordinal) &&
                    run(executable, fixture + id + " " + EncoderOptions(id) + FFmpegEncoder.QualityOptions(id, 23) + " -f null -").Item1 == 0);
                return new H264EncoderOption(id, Label(id), result.Item1 == 0,
                    result.Item1 == 0 ? "Test encode passed." : Reason(result.Item3), qualityReady);
            }))).ConfigureAwait(false);
        }

        private static string Reason(string text)
        {
            var lines = (text ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return lines.Length == 0 ? "FFmpeg could not initialize this encoder." : string.Join(Environment.NewLine, lines.Take(5));
        }

        private static Tuple<int, string, string> Run(string executable, string arguments)
        {
            try
            {
                using (var process = Process.Start(new ProcessStartInfo
                {
                    FileName = executable, WorkingDirectory = Path.GetDirectoryName(executable),
                    Arguments = "-nostdin -hide_banner -loglevel error " + arguments,
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true
                }))
                {
                    var output = process.StandardOutput.ReadToEndAsync();
                    var error = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(6000))
                    {
                        try { process.Kill(); } catch (InvalidOperationException) { }
                        return Tuple.Create(-1, "", "The encoder test timed out.");
                    }
                    return Tuple.Create(process.ExitCode, output.GetAwaiter().GetResult(), error.GetAwaiter().GetResult());
                }
            }
            catch (Exception ex) when (ex is Win32Exception || ex is IOException)
            {
                return Tuple.Create(-1, "", ex.Message);
            }
        }
    }

    internal sealed class FfmpegProcessException : InvalidOperationException
    {
        internal FfmpegProcessException(string message) : base(message) { }
    }
}
