using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace JVTWpf
{
    internal sealed class AnimationOptions
    {
        internal bool WebP;
        internal double Seconds = 3;
        internal int Width = 480, Height = 270, Fps = 12, Quality = 75, LimitMiB;
        internal bool Loop = true;
        internal string Extension { get { return WebP ? ".webp" : ".gif"; } }
        internal string Format { get { return WebP ? "WebP" : "GIF"; } }

        internal AnimationOptions Snapshot() { return (AnimationOptions)MemberwiseClone(); }

        internal double Duration(VideoClip clip)
        {
            return Math.Min(Seconds, (clip.End - clip.Start).TotalSeconds / (clip.Effects?.Speed ?? 1));
        }

        internal void Validate(VideoClip clip)
        {
            if (!(Seconds >= 0.1 && Seconds <= 12) || Width < 64 || Height < 64 || Width > 960 || Height > 960 ||
                ((Width | Height) & 1) != 0 || Fps < 2 || Fps > 24 || Quality < 1 || Quality > 100 || LimitMiB < 0 || LimitMiB > 50)
                throw new InvalidDataException("Use 0.1–12 seconds, even 64–960 px dimensions, 2–24 FPS, quality 1–100, and a 0–50 MiB cap.");
            if (Duration(clip) * Fps < 2)
                throw new InvalidDataException("This range is too short for two animation frames. Use a longer range or a higher FPS.");
        }

        internal static bool SupportsWebP(CancellationToken token)
        {
            var bytes = RecentRecordings.Run(FFmpegRuntime.GetEncoderPath(), "-hide_banner -encoders", 256 * 1024, token);
            return HasAnimatedWebP(Encoding.UTF8.GetString(bytes));
        }

        internal static bool HasAnimatedWebP(string list)
        {
            return list.Split('\n').Any(line =>
            {
                var fields = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                return fields.Length >= 2 && fields[0].StartsWith("V", StringComparison.Ordinal) && fields[1] == "libwebp_anim";
            });
        }

        internal string OutputCommand(string graph, string temporary, int quality)
        {
            if (WebP)
                return "-map 0:v:0 -vf \"" + graph + "\" -an -sn -dn -c:v libwebp_anim -quality " +
                    quality.ToString(CultureInfo.InvariantCulture) + " -compression_level 4 -loop " + (Loop ? "0" : "1") +
                    " -y \"" + temporary + "\"";
            int colors = Math.Max(16, 16 + quality * 240 / 100);
            return "-filter_complex \"[0:v:0]" + graph + ",split[frames][palin];[palin]palettegen=stats_mode=diff:max_colors=" +
                colors.ToString(CultureInfo.InvariantCulture) + "[palette];[frames][palette]paletteuse=dither=sierra2_4a[out]\" " +
                "-map \"[out]\" -an -sn -dn -loop " + (Loop ? "0" : "-1") + " -y \"" + temporary + "\"";
        }
    }
}
