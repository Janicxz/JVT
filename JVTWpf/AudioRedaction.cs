using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace JVTWpf
{
    // Store positions on the source timeline. The editor displays these relative
    // to the current trim. Splitting/trimming cannot silently move a protected
    // word, and speed changes happen only after the redaction filter.
    [DataContract]
    internal sealed class AudioRedaction
    {
        internal const int Maximum = 16;
        internal static readonly string Invalid = "Audio redaction has invalid or overlapping ranges.";
        [DataMember(IsRequired = true)] public int Stream { get; set; }
        [DataMember(IsRequired = true)] public long From { get; set; }
        [DataMember(IsRequired = true)] public long To { get; set; }
        [DataMember] public bool Bleep { get; set; }

        internal static void Validate(IReadOnlyCollection<AudioRedaction> ranges)
        {
            if (ranges == null) return;
            if (ranges.Count > Maximum || ranges.Any(r => r == null || r.Stream < 0 ||
                r.From < 0 || r.To <= r.From))
                throw new InvalidDataException(UiText.Get(Invalid));
            foreach (var group in ranges.GroupBy(r => r.Stream))
            {
                long edge = 0;
                foreach (var r in group.OrderBy(r => r.From))
                {
                    if (r.From < edge) throw new InvalidDataException(UiText.Get(Invalid));
                    edge = r.To;
                }
            }
        }

        internal static string Filter(IEnumerable<AudioRedaction> ranges, int stream, TimeSpan sourceOffset)
        {
            if (ranges == null) return "";
            long offset = sourceOffset.Ticks;
            var applicable = ranges.Where(r => r.Stream == stream && r.To > offset).ToArray();
            if (applicable.Length == 0) return "";
            string Channel(int channel)
            {
                string sample = "val(" + channel + ")";
                foreach (var range in applicable.OrderByDescending(r => r.From))
                {
                    // Expand by a small guard to cover seek rounding and keep
                    // the source out of the selected interval. No ramp ever
                    // blends the original speech into the redacted window.
                    double a = Math.Max(0, (range.From - (double)offset) / TimeSpan.TicksPerSecond - .002);
                    double b = (range.To - (double)offset) / TimeSpan.TicksPerSecond + .002;
                    string Sec(double s) => s.ToString("0.0000000", CultureInfo.InvariantCulture);
                    string start = Sec(a), end = Sec(b);
                    string replacement = range.Bleep
                        ? "0.12*sin(2*PI*1000*t)*min(1\\,max(0\\,min(t-" + start + "\\," + end + "-t)*333.333333))" : "0";
                    // Fade the source only outside the guarded interval. At
                    // the boundaries it is exactly zero; the bleep ramps in
                    // from zero without mixing with the removed source.
                    string edgeGain = "min(1\\,max(0\\,max(" + start + "-t\\,t-" + end + ")*333.333333))";
                    sample = "if(gte(t\\," + start + ")*lt(t\\," + end + ")\\," + replacement + "\\,(" + sample + ")*" + edgeGain + ")";
                }
                return sample;
            }
            // Repair timestamps on the targeted stream only, including any
            // delayed start. Never derive the interval from decoded frame size.
            return ",aresample=48000:async=1:first_pts=0,aeval=exprs=" + Channel(0) + "|" + Channel(1) + ":c=stereo,pan=stereo|c0=c0|c1=c1";
        }
    }
}
