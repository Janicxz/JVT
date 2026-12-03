using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;

namespace JVTWpf
{
    [DataContract]
    internal sealed class VideoEffects
    {
        internal static readonly string[] Positions = { "Top left", "Top center", "Top right", "Center", "Bottom left", "Bottom center", "Bottom right" };
        [DataMember] public double Speed { get; set; } = 1;
        [DataMember] public double VideoIn { get; set; }
        [DataMember] public double VideoOut { get; set; }
        [DataMember] public double AudioIn { get; set; }
        [DataMember] public double AudioOut { get; set; }
        [DataMember] public string Text { get; set; }
        [DataMember] public string Position { get; set; } = "Bottom center";
        [DataMember] public int SizePercent { get; set; } = 8;
        [DataMember] public double TextStart { get; set; }
        [DataMember] public double TextEnd { get; set; }

        [DataMember(Name = "Masks", EmitDefaultValue = false)]
        private PrivacyMask[] masks;
        internal PrivacyMask[] Masks
        {
            get { return masks == null ? new PrivacyMask[0] : (PrivacyMask[])masks.Clone(); }
            set { masks = value == null || value.Length == 0 ? null : (PrivacyMask[])value.Clone(); }
        }

        [DataMember(Name = "Stack", EmitDefaultValue = false)]
        private VideoEffectEntry[] stack;
        internal VideoEffectEntry[] Stack
        {
            get { return stack == null ? new VideoEffectEntry[0] : (VideoEffectEntry[])stack.Clone(); }
            set { stack = value == null || value.Length == 0 ? null : (VideoEffectEntry[])value.Clone(); }
        }

        internal bool HasStack { get { return stack != null && stack.Length > 0; } }
        internal bool HasText { get { return !string.IsNullOrWhiteSpace(Text); } }
        internal bool RequiresEncoding { get { return Speed != 1 || VideoIn != 0 || VideoOut != 0 || AudioIn != 0 || AudioOut != 0 || HasText ||
            (masks != null && masks.Length > 0) || (Transform != null && !Transform.IsIdentity) ||
            (stack != null && stack.Any(entry => entry.Enabled)); } }
        internal bool IsIdentity { get { return !HasStack && !RequiresEncoding; } }
        [DataMember(EmitDefaultValue = false)] public ClipTransform Transform { get; set; }

        internal void Validate()
        {
            if (!(Speed >= 0.25 && Speed <= 4) || !new[] { VideoIn, VideoOut, AudioIn, AudioOut }.All(n => n >= 0 && n <= 10))
                throw new InvalidDataException("Use 0.25–4× speed and fade lengths from 0 to 10 seconds.");
            if (masks != null)
            {
                if (masks.Length > PrivacyMask.Maximum || masks.Any(mask => mask == null))
                    throw new InvalidDataException(UiText.Get("Use at most eight privacy masks per clip."));
                foreach (var mask in masks) mask.Validate();
            }
            Transform?.Validate();
            if (stack != null)
            {
                if (stack.Length > VideoEffectEntry.Maximum || stack.Any(entry => entry == null))
                    throw new InvalidDataException(UiText.Get("Use at most 12 video effects per clip."));
                foreach (var entry in stack) entry.Validate();
            }
            if (!HasText) return;
            if (Text.Length > 160 || Text.Any(c => char.IsControl(c) && c != '\n') || !Positions.Contains(Position) ||
                SizePercent < 3 || SizePercent > 20 || !(TextStart >= 0 && TextEnd > TextStart) || double.IsInfinity(TextEnd))
                throw new InvalidDataException("Use up to 160 printable characters, a valid position, 3–20% size, and a start before the end.");
        }

        internal static void FitFades(ref double fadeIn, ref double fadeOut, double duration)
        {
            if (fadeIn + fadeOut > duration && fadeIn + fadeOut > 0)
            {
                double scale = duration / (fadeIn + fadeOut);
                fadeIn *= scale; fadeOut *= scale;
            }
        }

        internal string VideoGraph(double sourceSeconds, string geometry, int outputHeight, string titleFile)
        {
            return VideoGraphWithCanvas(sourceSeconds, geometry, 0, outputHeight, titleFile);
        }

        internal string VideoGraphWithCanvas(double sourceSeconds, string geometry, int outputWidth, int outputHeight, string titleFile)
        {
            var filters = new List<string> { "trim=duration=" + N(sourceSeconds), "setpts=(PTS-STARTPTS)/" + N(Speed), geometry };
            if (Transform != null && !Transform.IsIdentity) filters.Add(Transform.Filter(outputWidth, outputHeight));
            if (stack != null)
                foreach (var entry in stack)
                    if (entry.Enabled) filters.Add(entry.ToFilter());
            double duration = sourceSeconds / Speed, fadeIn = VideoIn, fadeOut = VideoOut;
            FitFades(ref fadeIn, ref fadeOut, duration);
            if (fadeIn > 0) filters.Add("fade=t=in:st=0:d=" + N(fadeIn));
            if (fadeOut > 0) filters.Add("fade=t=out:st=" + N(duration - fadeOut) + ":d=" + N(fadeOut));
            if (titleFile != null && TextStart < duration)
            {
                string x = Position.EndsWith("left", StringComparison.Ordinal) ? "w*0.04" :
                    Position.EndsWith("right", StringComparison.Ordinal) ? "max(0,w-tw-w*0.04)" : "max(0,(w-tw)/2)";
                string y = Position.StartsWith("Top", StringComparison.Ordinal) ? "h*0.06" :
                    Position.StartsWith("Bottom", StringComparison.Ordinal) ? "max(0,h-th-h*0.06)" : "max(0,(h-th)/2)";
                filters.Add("drawtext=fontfile=font.ttf:textfile=" + titleFile + ":expansion=none:fontsize=" +
                    Math.Max(2, outputHeight * SizePercent / 100).ToString(CultureInfo.InvariantCulture) +
                    ":fontcolor=white:borderw=2:bordercolor=black:x='" + x + "':y='" + y +
                    "':enable='between(t," + N(TextStart) + "," + N(Math.Min(TextEnd, duration)) + ")'");
            }
            string graph = string.Join(",", filters);
            if (masks == null || masks.Length == 0) return graph;
            graph += ",format=yuv444p";
            for (int i = 0; i < masks.Length; i++)
                if (masks[i].Start < duration) graph += masks[i].ApplyFilter(i, duration);
            return graph + ",format=yuv420p";

        }

        internal string AudioFilter(double sourceSeconds)
        {
            double duration = sourceSeconds / Speed, fadeIn = AudioIn, fadeOut = AudioOut;
            FitFades(ref fadeIn, ref fadeOut, duration);
            var filters = new List<string> { "atrim=duration=" + N(sourceSeconds), "asetpts=PTS-STARTPTS" };
            double remaining = Speed;
            while (remaining > 2) { filters.Add("atempo=2"); remaining /= 2; }
            while (remaining < 0.5) { filters.Add("atempo=0.5"); remaining *= 2; }
            if (remaining != 1) filters.Add("atempo=" + N(remaining));
            if (fadeIn > 0) filters.Add("afade=t=in:st=0:d=" + N(fadeIn));
            if (fadeOut > 0) filters.Add("afade=t=out:st=" + N(duration - fadeOut) + ":d=" + N(fadeOut));
            return string.Join(",", filters);
        }

        internal static string CreateTextAsset(string directory, int number, string text)
        {
            string font = Path.Combine(directory, "font.ttf");
            if (!File.Exists(font))
            {
                string fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
                var existing = new[] { "arial.ttf", "segoeui.ttf", "tahoma.ttf" }
                    .Select(candidate => Path.Combine(fonts, candidate)).FirstOrDefault(File.Exists);
                if (existing == null) throw new FileNotFoundException("No supported Windows font was found for the overlay.");
                File.Copy(existing, font);
            }
            // Only our generated relative basename goes into the filter graph. User text is literal UTF-8 data.
            string name = "title-" + number.ToString(CultureInfo.InvariantCulture) + ".txt";
            File.WriteAllText(Path.Combine(directory, name), text, new UTF8Encoding(false));
            return name;
        }

        internal static string N(double value) { return value.ToString("0.######", CultureInfo.InvariantCulture); }
    }
}
