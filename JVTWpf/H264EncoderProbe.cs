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

        internal static bool IsKnown(string id) { return Ids.Contains(id, StringComparer.Ordinal); }
        internal static string Label(string id)
        {
            int index = Array.IndexOf(Ids, id);
            return index < 0 ? id : Labels[index];
        }

        internal static string PixelFormat(string id) { return id == "h264_qsv" ? "nv12" : "yuv420p"; }

        internal static async Task<H264EncoderOption[]> DetectAsync(string executable)
        {
            return await DetectAsync(executable, Run).ConfigureAwait(false);
        }

        internal static async Task<H264EncoderOption[]> DetectAsync(string executable,
            Func<string, string, Tuple<int, string, string>> run)
        {
            var listing = await Task.Run(() => run(executable, "-encoders")).ConfigureAwait(false);
            if (listing.Item1 != 0)
                return Ids.Select(id => new H264EncoderOption(id, Label(id), false, Reason(listing.Item3))).ToArray();
            var registered = new HashSet<string>(listing.Item2.Split(new[] { '\r', '\n' },
                StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split((char[])null,
                    StringSplitOptions.RemoveEmptyEntries)).Where(parts => parts.Length > 1 &&
                    parts[0].Length == 6 && parts[0][0] == 'V').Select(parts => parts[1]), StringComparer.Ordinal);

            return await Task.WhenAll(Ids.Select(id => Task.Run(() =>
            {
                if (!registered.Contains(id)) return new H264EncoderOption(id, Label(id), false, "Not included in this FFmpeg build.");
                string command = "-f lavfi -i color=c=black:s=128x128:r=30 -frames:v 2 -an -pix_fmt " +
                    PixelFormat(id) + " -c:v " + id + " ";
                var result = run(executable, command + "-f null -");
                bool qualityReady = id == Cpu || result.Item1 == 0 &&
                    run(executable, command + FFmpegEncoder.QualityOptions(id, 23) + " -f null -").Item1 == 0;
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
