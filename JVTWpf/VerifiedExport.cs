using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace JVTWpf
{
    internal sealed class ExportResult
    {
        internal ExportResult(string path, long bytes, int attempts)
        {
            Path = path;
            Bytes = bytes;
            Attempts = attempts;
        }

        public string Path { get; private set; }
        public long Bytes { get; private set; }
        internal DateTime PublishedUtc { get; } = DateTime.UtcNow;
        public int Attempts { get; private set; }
        public string Mode { get; private set; }

        internal ExportResult WithMode(string mode)
        {
            Mode = mode;
            return this;
        }

        public string Summary
        {
            get
            {
                var displayMode = UiText.Language == UiText.English || Mode == null ? Mode
                    : string.Join(" · ", Mode.Split(new[] { " · " }, StringSplitOptions.None).Select(UiText.Get));
                return UiText.Format("{0}    {1:N2} MiB ({2:N0} bytes)    {3}",
                    System.IO.Path.GetFileName(Path), Bytes / 1048576d, Bytes, displayMode);
            }
        }
    }

    internal static class VerifiedExport
    {
        private const int MinimumVideo = 32;
        private const int MinimumAudio = 32;
        private const int MaxAttempts = 4;

        internal static ExportResult Write(string path, bool overwrite, long maxBytes, double seconds,
            int requestedVideo, int requestedAudio, Action<string, int, int> encode)
        {
            return WriteWithAudioTracks(path, overwrite, maxBytes, seconds, requestedVideo, requestedAudio, 1, encode);
        }

        internal static ExportResult WriteWithAudioTracks(string path, bool overwrite, long maxBytes, double seconds,
            int requestedVideo, int requestedAudio, int trackCount, Action<string, int, int> encode,
            CancellationToken cancellation = default(CancellationToken))
        {
            cancellation.ThrowIfCancellationRequested();
            path = Path.GetFullPath(path);
            if (maxBytes < 0 || seconds <= 0 || requestedVideo <= 0 || requestedAudio < 0 || trackCount < 1)
                throw new ArgumentOutOfRangeException("export settings", "Duration and video bitrate must be positive.");
            if (!overwrite && File.Exists(path))
                throw new IOException("An export already exists: " + path);

            int video = requestedVideo;
            int audio = requestedAudio;
            if (maxBytes > 0)
            {
                double budget = maxBytes * 8d * 0.94 / (1000d * seconds);
                if (audio > 0)
                    audio = Math.Min(audio, (int)Math.Max(MinimumAudio, Math.Min(128, budget / (3 * trackCount))));
                video = Math.Min(video, (int)Math.Max(MinimumVideo, Math.Min(int.MaxValue, budget - audio * trackCount)));
            }

            // Use the same volume and extension as the final output to preserve muxer selection and permit atomic publication.
            string temporary = Path.Combine(Path.GetDirectoryName(path),
                ".jvt-" + Guid.NewGuid().ToString("N") + Path.GetExtension(path));
            long bytes = 0;
            try
            {
                for (int attempt = 1; attempt <= (maxBytes == 0 ? 1 : MaxAttempts); attempt++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (File.Exists(temporary)) File.Delete(temporary);
                    encode(temporary, video, audio);
                    cancellation.ThrowIfCancellationRequested();
                    bytes = new FileInfo(temporary).Length;
                    if (bytes == 0) throw new IOException("FFmpeg produced an empty export.");
                    if (maxBytes == 0 || bytes <= maxBytes)
                    {
                        if (overwrite && File.Exists(path))
                            File.Replace(temporary, path, null);
                        else
                            File.Move(temporary, path);
                        return new ExportResult(path, bytes, attempt);
                    }

                    double factor = Math.Min(0.85, 0.91 * maxBytes / bytes);
                    int nextVideo = Math.Min(video, Math.Max(MinimumVideo, (int)(video * factor)));
                    int nextAudio = Math.Min(audio, Math.Max(MinimumAudio, (int)(audio * factor)));
                    if (nextVideo == video && nextAudio == audio) break;
                    video = nextVideo;
                    audio = nextAudio;
                }
                throw new InvalidOperationException(string.Format(
                    "Couldn't fit {0} under {1:N0} bytes (last attempt: {2:N0} bytes). Try a shorter clip, a lower resolution, or a higher limit. No oversized file was saved.",
                    Path.GetFileName(path), maxBytes, bytes));
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
