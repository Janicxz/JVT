using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;

namespace JVTWpf
{
    [DataContract]
    internal enum VideoEffectKind
    {
        [EnumMember] Brightness, [EnumMember] Contrast, [EnumMember] Saturation,
        [EnumMember] Grayscale, [EnumMember] Sharpen, [EnumMember] Blur, [EnumMember] Vignette
    }

    [DataContract]
    internal sealed class VideoEffectEntry
    {
        [DataMember] internal VideoEffectKind Kind { get; private set; }
        [DataMember] internal double Amount { get; private set; }
        [DataMember] internal bool Enabled { get; private set; }

        internal VideoEffectEntry(VideoEffectKind kind, double amount, bool enabled = true)
        {
            Kind = kind;
            Amount = amount;
            Enabled = enabled;
        }

        internal const int Maximum = 12;
        internal static readonly VideoEffectKind[] Kinds = (VideoEffectKind[])Enum.GetValues(typeof(VideoEffectKind));

        internal static string Name(VideoEffectKind kind)
        {
            switch (kind)
            {
                case VideoEffectKind.Grayscale: return "Grayscale";
                case VideoEffectKind.Sharpen: return "Sharpen";
                case VideoEffectKind.Blur: return "Blur";
                case VideoEffectKind.Vignette: return "Vignette";
                case VideoEffectKind.Saturation: return "Saturation";
                case VideoEffectKind.Contrast: return "Contrast";
                case VideoEffectKind.Brightness: return "Brightness";
                default: throw new InvalidDataException(UiText.Get("Unknown video effect."));
            }
        }

        internal static string FilterName(VideoEffectKind kind)
        {
            switch (kind)
            {
                case VideoEffectKind.Sharpen: return "unsharp";
                case VideoEffectKind.Blur: return "gblur";
                case VideoEffectKind.Vignette: return "vignette";
                case VideoEffectKind.Brightness:
                case VideoEffectKind.Contrast:
                case VideoEffectKind.Saturation:
                case VideoEffectKind.Grayscale: return "eq";
                default: throw new InvalidDataException(UiText.Get("Unknown video effect."));
            }
        }

        internal static bool HasAmount(VideoEffectKind kind) { return kind != VideoEffectKind.Grayscale; }
        internal static double Min(VideoEffectKind kind)
        {
            switch (kind)
            {
                case VideoEffectKind.Brightness: return -0.5;
                case VideoEffectKind.Blur: return 0.1;
                case VideoEffectKind.Vignette: return 0.05;
                default: return 0;
            }
        }
        internal static double Max(VideoEffectKind kind)
        {
            switch (kind)
            {
                case VideoEffectKind.Brightness: return 0.5;
                case VideoEffectKind.Blur: return 12;
                case VideoEffectKind.Vignette: return 1.4;
                default: return 2;
            }
        }

        internal static double Default(VideoEffectKind kind)
        {
            switch (kind)
            {
                case VideoEffectKind.Brightness: return 0.1;
                case VideoEffectKind.Blur: return 2;
                case VideoEffectKind.Vignette: return 0.6;
                case VideoEffectKind.Sharpen: return 0.75;
                case VideoEffectKind.Grayscale: return 0;
                default: return 1.25;
            }
        }

        internal void Validate()
        {
            string name = Name(Kind);
            if (!(Amount >= Min(Kind) && Amount <= Max(Kind)) || (!HasAmount(Kind) && Amount != 0))
                throw new InvalidDataException(string.Format(UiText.Get("{0}: use an amount from {1} to {2}."),
                    UiText.Get(name), VideoEffects.N(Min(Kind)), VideoEffects.N(Max(Kind))));
        }

        internal string ToFilter()
        {
            Validate();
            string amount = VideoEffects.N(Amount);
            switch (Kind)
            {
                case VideoEffectKind.Brightness: return "eq=brightness=" + amount;
                case VideoEffectKind.Contrast: return "eq=contrast=" + amount;
                case VideoEffectKind.Saturation: return "eq=saturation=" + amount;
                case VideoEffectKind.Grayscale: return "eq=saturation=0";
                case VideoEffectKind.Sharpen: return "unsharp=5:5:" + amount;
                case VideoEffectKind.Blur: return "gblur=sigma=" + amount;
                case VideoEffectKind.Vignette: return "vignette=angle=" + amount;
                default: throw new InvalidDataException(UiText.Get("Unknown video effect."));
            }
        }

        internal static HashSet<string> ParseFilters(string output)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            foreach (string line in output.Split('\n'))
            {
                var fields = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                // FFmpeg 8+ removed the command-support column; older builds list three flags.
                if (fields.Length >= 3 && (fields[0].Length == 2 || fields[0].Length == 3) && fields[0].All(c => ".TSC".IndexOf(c) >= 0)
                    && fields[2] == "V->V") result.Add(fields[1]);
            }
            return result;
        }

        internal static HashSet<string> Probe(CancellationToken token)
        {
            return ParseFilters(Encoding.UTF8.GetString(RecentRecordings.Run(FFmpegRuntime.GetEncoderPath(),
                "-nostdin -hide_banner -filters", 1024 * 1024, token)));
        }

        internal static void RequireSupported(IEnumerable<VideoEffectEntry> entries, CancellationToken token)
        {
            var enabled = entries.Where(entry => entry.Enabled).ToArray();
            if (enabled.Length != 0) RequireSupported(enabled, Probe(token));
        }

        internal static void RequireSupported(IEnumerable<VideoEffectEntry> entries, ISet<string> supported)
        {
            var missing = entries.Where(entry => entry.Enabled && !supported.Contains(FilterName(entry.Kind)))
                .Select(entry => UiText.Get(Name(entry.Kind))).Distinct().ToArray();
            if (missing.Length != 0)
                throw new InvalidDataException(string.Format(UiText.Get("This FFmpeg build lacks: {0}. Bypass or remove those effects, or select a different FFmpeg build."),
                    string.Join(", ", missing)));
        }
    }
}
