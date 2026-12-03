using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace JVTWpf
{
    internal static class ClipRangeEditing
    {
        internal static bool CanSplit(VideoClip clip, TimeSpan? at)
        {
            return clip != null && at.HasValue && at.Value > clip.Start && at.Value < clip.End;
        }

        internal static bool CanRemove(VideoClip clip, TimeSpan from, TimeSpan to)
        {
            return clip != null && from >= clip.Start && to <= clip.End && from < to;
        }

        internal static VideoClip[] Split(VideoClip clip, TimeSpan at, ISet<string> names)
        {
            if (!CanSplit(clip, at)) throw new ArgumentOutOfRangeException(nameof(at));
            return new[] { Fragment(clip, clip.Start, at, names), Fragment(clip, at, clip.End, names) };
        }

        internal static VideoClip[] Remove(VideoClip clip, TimeSpan from, TimeSpan to, ISet<string> names)
        {
            if (!CanRemove(clip, from, to)) throw new ArgumentOutOfRangeException(nameof(from));
            var keep = new List<VideoClip>();
            if (from > clip.Start) keep.Add(Fragment(clip, clip.Start, from, names));
            if (to < clip.End) keep.Add(Fragment(clip, to, clip.End, names));
            return keep.ToArray();
        }

        internal static VideoClip Duplicate(VideoClip clip, ISet<string> names)
        {
            var result = CloneSettings(clip);
            GiveName(clip, result, names);
            return result;
        }

        private static VideoClip Fragment(VideoClip clip, TimeSpan from, TimeSpan to, ISet<string> names)
        {
            var result = CloneSettings(clip);
            result.SetRange(from, to, from == clip.Start ? clip.thumbnail : null);
            // Loudness was measured for the original range, not this fragment.
            result.SetLoudness(null);
            if (result.Effects != null) Retime(result.Effects, clip, from, to);
            GiveName(clip, result, names);
            return result;
        }

        private static VideoClip CloneSettings(VideoClip clip)
        {
            var copy = clip.CopyForEditingOrExport();
            var audio = clip.CustomAudio;
            if (audio != null) copy.CustomAudio = new AudioMix
            {
                LimitPeaks = audio.LimitPeaks, Separate = audio.Separate, Tracks = audio.Tracks.Select(t =>
                    new AudioTrackMix { Stream = t.Stream, GainDb = t.GainDb, Muted = t.Muted, Solo = t.Solo }).ToList()
            };
            var crop = clip.Crop;
            if (crop != null) copy.Crop = new VideoCrop { X = crop.X, Y = crop.Y, Width = crop.Width,
                Height = crop.Height, OutputWidth = crop.OutputWidth, OutputHeight = crop.OutputHeight };
            var fx = clip.Effects;
            if (fx != null) copy.Effects = new VideoEffects { Speed = fx.Speed, VideoIn = fx.VideoIn, VideoOut = fx.VideoOut,
                AudioIn = fx.AudioIn, AudioOut = fx.AudioOut, Text = fx.Text, Position = fx.Position,
                SizePercent = fx.SizePercent, TextStart = fx.TextStart, TextEnd = fx.TextEnd, Masks = fx.Masks, Transform = fx.Transform, Stack = fx.Stack };
            return copy;
        }

        private static void Retime(VideoEffects fx, VideoClip original, TimeSpan from, TimeSpan to)
        {
            double length = (original.End - original.Start).TotalSeconds / fx.Speed;
            double start = (from - original.Start).TotalSeconds / fx.Speed;
            double end = (to - original.Start).TotalSeconds / fx.Speed;
            double vi = fx.VideoIn, vo = fx.VideoOut, ai = fx.AudioIn, ao = fx.AudioOut;
            VideoEffects.FitFades(ref vi, ref vo, length);
            VideoEffects.FitFades(ref ai, ref ao, length);
            // Keep only the part of each original fade window that survives the edit. The
            // exporter ramps from/to zero at the new edge (it cannot store partial gains).
            fx.VideoIn = Overlap(start, end, 0, vi);
            fx.AudioIn = Overlap(start, end, 0, ai);
            fx.VideoOut = Overlap(start, end, length - vo, length);
            fx.AudioOut = Overlap(start, end, length - ao, length);
            // Keep each mask over the same surviving source frames after a split.
            fx.Masks = fx.Masks.Where(mask => Math.Max(mask.Start, start) < Math.Min(mask.End, end))
                .Select(mask => new PrivacyMask(mask.X, mask.Y, mask.Width, mask.Height,
                    Math.Max(mask.Start, start) - start, Math.Min(mask.End, end) - start,
                    mask.Mode, mask.Strength)).ToArray();
            if (!fx.HasText) return;
            double textIn = Math.Max(start, fx.TextStart), textOut = Math.Min(end, fx.TextEnd);
            if (textOut <= textIn) { fx.Text = null; fx.TextStart = fx.TextEnd = 0; }
            else { fx.TextStart = textIn - start; fx.TextEnd = textOut - start; }
        }

        private static double Overlap(double from, double to, double start, double end)
        {
            return Math.Max(0, Math.Min(to, end) - Math.Max(from, start));
        }

        private static void GiveName(VideoClip source, VideoClip result, ISet<string> names)
        {
            string stem;
            try { stem = ExportNaming.ManualStem(source.OutputName); }
            catch (InvalidDataException) { stem = "clip"; }
            if (stem.Length > 172)
                stem = stem.Substring(0, char.IsHighSurrogate(stem[171]) ? 171 : 172).TrimEnd(' ', '.');
            string candidate;
            int index = 1;
            do { candidate = stem + "-" + (index++).ToString("00", System.Globalization.CultureInfo.InvariantCulture) + ".mp4"; }
            while (!names.Add(candidate));
            result.OutputName = candidate;
            result.forceOverwrite = false;
        }
    }
}
