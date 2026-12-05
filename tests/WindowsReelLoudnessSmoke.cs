using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using JVTWpf;

internal static partial class WindowsFFmpegSmoke
{
    private static void TestNormalizeReelAudio()
    {
        string source = Path.Combine(Environment.CurrentDirectory, "loudness-fixture.mkv");
        string folder = Path.Combine(Environment.CurrentDirectory, "reel-loudness");
        Directory.CreateDirectory(folder);
        var quiet = FastClip(source, "quiet-reel-clip.mp4", 0.1, 2.7, false);
        var hot = FastClip(source, "hot-reel-clip.mp4", 0.1, 2.7, false);
        var other = FastClip(source, "individual-only.mp4", 0.1, 2.7, false);
        var silent = FastClip(source, "silent-reel-clip.mp4", 0.1, 2.7, true);
        var shortClip = FastClip(source, "short-reel-clip.mp4", 0, 0.2, true);
        var separate = FastClip(source, "separate-reel-clip.mp4", 0.1, 2.7, true);
        SetLoudnessTracks(quiet, false, 1);
        SetLoudnessTracks(hot, false, 2);
        SetLoudnessTracks(other, false, 2);
        SetLoudnessTracks(silent, false, 3);
        SetLoudnessTracks(shortClip, false, 1);
        SetLoudnessTracks(separate, true, 1, 2);
        quiet.Encode = hot.Encode = silent.Encode = shortClip.Encode = separate.Encode = false;

        // Leave an earlier adjustment stale, then exercise the normal UI, not an engine-only path.
        var stale = new ClipLoudness { SourceKey = "earlier-audio-mix", Target = -20, Ceiling = -4, Gains = new[] { 1.0 } };
        hot.SetLoudness(stale);
        var history = new ClipEditHistory();
        var queue = new EditingQueue(history, new[] { quiet, hot, other });
        var manager = new ClipsManager(queue, Path.Combine(folder, "presets.json"));
        manager.Show();
        try
        {
            manager.SetCompactExportToolbar(true);
            var button = (Button)manager.FindName("normalizeReelButton");
            if (!button.IsVisible || button.IsEnabled) throw new Exception("Reel action must be discoverable but disabled without Merge clips.");
            quiet.Merge = hot.Merge = true;
            queue.Add(silent);
            queue.Add(shortClip);
            queue.Add(separate);
            WaitForDispatcher(() => button.IsEnabled, "reel action after marking clips for merge");

            Exception error = null;
            bool began = false, applied = false;
            int attempts = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            timer.Tick += (sender, args) =>
            {
                var dialog = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.Title == "Normalize reel audio");
                if (dialog == null) return;
                try
                {
                    if (!began)
                    {
                        began = true;
                        if (((TextBox)dialog.FindName("loudnessTarget")).Text != "-16" ||
                            ((TextBox)dialog.FindName("loudnessCeiling")).Text != "-1" ||
                            ((Button)dialog.FindName("applyLoudness")).IsEnabled)
                            throw new Exception("The reel default target/ceiling were not shown, or gain was applyable before analysis.");
                        ClickHistoryButton(dialog, "runLoudness");
                        return;
                    }
                    if (!((Button)dialog.FindName("applyLoudness")).IsEnabled)
                    {
                        if (++attempts < 600) return;
                        throw new Exception("No reel loudness proposal appeared.");
                    }
                    var rows = ((DataGrid)dialog.FindName("loudnessRows")).Items.OfType<ClipLoudness.Result>().ToArray();
                    if (rows.Any(row => row.Name == other.OutputName) ||
                        !rows.Any(row => row.Status.StartsWith("Silent", StringComparison.Ordinal)) ||
                        !rows.Any(row => row.Status.StartsWith("Too short", StringComparison.Ordinal)) ||
                        !rows.Any(row => row.Status.StartsWith("Saved gain is out of date", StringComparison.Ordinal)) ||
                        !rows.Any(row => row.Status.StartsWith("Reels use one audio track", StringComparison.Ordinal)) ||
                        rows.Count(row => !string.IsNullOrEmpty(row.Estimated)) != 2 ||
                        quiet.Loudness != null || !ReferenceEquals(hot.Loudness, stale))
                        throw new Exception("Reel selection, proposed gain, or measurement status is incorrect.");
                    CapturePresetWindow(dialog, "jvt-issue-134.png");
                    timer.Stop();
                    ClickHistoryButton(dialog, "applyLoudness");
                    applied = true;
                }
                catch (Exception ex) { error = ex; timer.Stop(); dialog.Close(); }
            };
            timer.Start();
            try { ClickHistoryButton(manager, "normalizeReelButton"); }
            finally { timer.Stop(); }
            if (error != null) throw error;
            if (!applied || quiet.Loudness?.Gains.Single() <= 10 || hot.Loudness?.Gains.Single() >= -1 ||
                hot.Loudness?.SourceKey == stale.SourceKey || quiet.Loudness == null || hot.Loudness == null ||
                other.Loudness != null || silent.Loudness != null || shortClip.Loudness != null || separate.Loudness != null)
                throw new Exception("Only successfully measured Merge clips should get new gain.");
            ClickHistoryButton(manager, "undoQueueButton");
            if (quiet.Loudness != null || !ReferenceEquals(hot.Loudness, stale)) throw new Exception("Reel gain is not a single reversible action.");
            ClickHistoryButton(manager, "redoQueueButton");
            if (quiet.Loudness == null || hot.Loudness == null || ReferenceEquals(hot.Loudness, stale))
                throw new Exception("Reel normalization redo did not restore the approved gain.");

            var exporter = new FFmpegEncoder(new ObservableCollection<VideoClip> { quiet, hot }) { OutputFolderOverride = folder };
            string export = exporter.Encode(160, 96, 700, 24, false, 0L, false).Single().Path;
            if (AudioMixer.Probe(export, CancellationToken.None).Length != 1)
                throw new Exception("The merged reel did not preserve the intended single audio mix.");
            double Measure(double start)
            {
                string stats = ClipLoudness.MeasureOutput("-ss " + start.ToString(CultureInfo.InvariantCulture) + " -i \"" + export +
                    "\" -t 1.7 -map 0:a:0 -af loudnorm=print_format=json", CancellationToken.None);
                if (!ClipLoudness.TryMeasurement(stats, out var lufs, out var peak) || peak > -0.5)
                    throw new Exception("Reel segment did not decode at a usable level or exceeded the peak allowance.");
                return lufs;
            }
            double first = Measure(0.35), second = Measure(2.95);
            if (Math.Abs(first - second) > 2.5 || Math.Abs(first + 16) > 3.0)
                throw new Exception($"Normalized clips still jump in loudness: {first:F2} LUFS vs {second:F2} LUFS.");
        }
        finally { manager.Close(); }
        Console.WriteLine("Normalize reel audio verified: discoverable Merge-only action, reversible gain, silence/short/stale/multiple-track warnings, and measured decoded reel.");
    }
}
