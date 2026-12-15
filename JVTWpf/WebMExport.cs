using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace JVTWpf
{
    internal static class WebMExport
    {
        internal const string Extension = ".webm";
        internal const string Unavailable = "WebM export requires an FFmpeg build with the WebM muxer, libvpx-vp9, and libopus. Change the encoder in FFmpeg setup or choose MP4.";

        internal static bool Supports(CancellationToken token)
        {
            string executable = FFmpegRuntime.GetEncoderPath();
            string encoders = Read(executable, "-hide_banner -encoders", token);
            string muxers = Read(executable, "-hide_banner -muxers", token);
            return HasCapabilities(encoders, muxers);
        }

        internal static bool HasCapabilities(string encoders, string muxers)
        {
            return Regex.IsMatch(encoders, @"(?m)^\s*V[.A-Z]{5}\s+libvpx-vp9(?:\s|$)") &&
                Regex.IsMatch(encoders, @"(?m)^\s*A[.A-Z]{5}\s+libopus(?:\s|$)") &&
                Regex.IsMatch(muxers, @"(?m)^\s*E\s+webm(?:\s|$)");
        }

        internal static void Require(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            try { if (Supports(token)) return; }
            catch (Exception ex) when (FfmpegDependencyInstaller.IsInstallError(ex))
            { throw new InvalidDataException(UiText.Get(Unavailable), ex); }
            throw new InvalidDataException(UiText.Get(Unavailable));
        }

        private static string Read(string executable, string args, CancellationToken token) =>
            Encoding.UTF8.GetString(RecentRecordings.Run(executable, args, 256 * 1024, token, null, 12000));
    }
}
