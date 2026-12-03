using System;
using System.IO;
using System.Threading;
using System.Windows.Media.Imaging;

namespace JVTWpf
{
    internal sealed class FrameCapture
    {
        internal readonly byte[] Png;
        internal readonly BitmapSource Image;

        private FrameCapture(byte[] png)
        {
            Png = png;
            using (var stream = new MemoryStream(png, false))
            {
                Image = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                Image.Freeze();
            }
        }

        internal static FrameCapture Read(VideoClip clip, TimeSpan position, ExportPreset preset, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!File.Exists(clip.filePath)) throw new FileNotFoundException(UiText.Get("The recording is missing."));
            if (position < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(position));
            string directory = null;
            try
            {
                bool rendered = preset != null;
                if (rendered && (position < clip.Start || position >= clip.End))
                    throw new InvalidDataException(UiText.Get("Move the playhead inside the marked clip to render a frame."));
                var start = rendered ? clip.Start : position;
                string graph = null;
                if (rendered)
                {
                    preset.Validate();
                    clip.Crop?.Validate();
                    clip.Effects?.Validate();
                    if (clip.Effects != null) VideoEffectEntry.RequireSupported(clip.Effects.Stack, token);
                    string geometry = clip.Crop?.Geometry() ??
                        "scale=" + preset.Width + ":" + preset.Height + ":force_original_aspect_ratio=decrease,pad=" +
                        preset.Width + ":" + preset.Height + ":(ow-iw)/2:(oh-ih)/2,setsar=1";
                    var fx = clip.Effects ?? new VideoEffects();
                    string title = null;
                    if (fx.HasText)
                    {
                        directory = Path.Combine(Path.GetTempPath(), "JVT-frame-" + Guid.NewGuid().ToString("N"));
                        Directory.CreateDirectory(directory);
                        title = VideoEffects.CreateTextAsset(directory, 0, fx.Text);
                    }
                    graph = fx.VideoGraphWithCanvas((clip.End - clip.Start).TotalSeconds, geometry, clip.Crop?.OutputWidth ?? preset.Width, clip.Crop?.OutputHeight ?? preset.Height, title) +
                        ",select='gte(t," + VideoEffects.N((position - clip.Start).TotalSeconds / fx.Speed) + ")'";
                }
                // Accurate input seeking (transcoding, not stream copy) drops frames before the requested timestamp.
                string args = "-nostdin -v error -ss " + VideoEffects.N(start.TotalSeconds) + " -i \"" + clip.filePath +
                    "\" -map 0:V:0 -an -sn -dn " + (graph == null ? "" : "-vf \"" + graph + "\" ") +
                    "-frames:v 1 -c:v png -threads:v 1 -f image2pipe pipe:1";
                byte[] png = RecentRecordings.Run(FFmpegRuntime.GetEncoderPath(), args, 128 * 1024 * 1024, token, directory, 25000);
                if (png.Length < 8) throw new InvalidDataException(UiText.Get("No frame was decoded at this time. Try an earlier frame."));
                return new FrameCapture(png);
            }
            finally
            {
                if (directory != null)
                    try { Directory.Delete(directory, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        internal string SaveWithoutOverwrite(string path)
        {
            string stem = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFileNameWithoutExtension(path));
            for (int i = 1; i <= 10000; i++)
            {
                string candidate = stem + (i == 1 ? "" : " (" + i + ")") + ".png";
                FileStream stream;
                try { stream = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
                catch (IOException) when (File.Exists(candidate)) { continue; }
                try { using (stream) stream.Write(Png, 0, Png.Length); }
                catch
                {
                    try { File.Delete(candidate); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    throw;
                }
                return candidate;
            }
            throw new IOException(UiText.Get("Could not find an unused PNG name."));
        }
    }
}
