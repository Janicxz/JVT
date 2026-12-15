using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using JVTWpf;

internal static partial class WindowsFFmpegSmoke
{
    private static void TestExportCompletionNotifications()
    {
        string folder = Path.Combine(Path.GetTempPath(), "jvt-toast-" + Guid.NewGuid().ToString("N"));
        string settings = Path.Combine(folder, "toast.txt");
        var grid = new Grid();
        var input = new TextBox { Text = "Editor input", VerticalAlignment = VerticalAlignment.Bottom };
        grid.Children.Add(input);
        var window = new Window { Width = 700, Height = 300, Title = "Export notification smoke", Content = grid };
        bool foreground = true;
        var clock = DateTime.UtcNow;
        var outcome = ExportShellOutcome.Accepted;
        var system = new List<string>();
        window.Show();
        try
        {
            using (var service = new ExportCompletionNotifications(grid, window.Dispatcher, settings,
                () => foreground, (title, body) => { system.Add(title + "|" + body); return outcome; }, () => clock))
            {
                if (!service.Enabled || !service.PreferWindows || !ExportCompletionNotifications.ReadPreference(settings))
                    throw new Exception("JVT notifications aren't default-on.");
                window.Activate();
                input.Focus();
                var focusBefore = Keyboard.FocusedElement;
                var first = new ExportResult(Path.Combine(folder, "first.mp4"), 1048576, 2);
                var second = new ExportResult(Path.Combine(folder, "second.webm"), 2097152, 1);
                service.Submit(new[] { first }, ExportClipboardOutcome.NotRequested);
                service.Flush();
                if (service.InAppVisible || system.Count != 1 || !system.Single().Contains("first.mp4") ||
                    !ReferenceEquals(Keyboard.FocusedElement, focusBefore))
                    throw new Exception("Foreground export didn't exclusively use the Windows corner without moving focus.");
                clock = clock.AddSeconds(6);
                outcome = ExportShellOutcome.Suppressed;
                service.Submit(new[] { first }, ExportClipboardOutcome.NotRequested);
                service.Flush();
                if (service.InAppVisible || system.Count != 2)
                    throw new Exception("An OS suppression was bypassed with an editor toast.");
                clock = clock.AddSeconds(6);
                outcome = ExportShellOutcome.Unavailable;
                service.Submit(new[] { first }, ExportClipboardOutcome.NotRequested);
                service.Flush();
                if (!service.InAppVisible || system.Count != 3)
                    throw new Exception("An unavailable Windows shell didn't fall back in the active editor.");
                service.Hide();
                service.SavePreferWindows(false);
                if (service.PreferWindows || ExportCompletionNotifications.ReadPreference(Path.ChangeExtension(settings, ".corner.txt")) || !service.Enabled)
                    throw new Exception("Corner preference didn't persist independently of completion notifications.");
                system.Clear();
                outcome = ExportShellOutcome.Accepted;
                service.Submit(new[] { first }, ExportClipboardOutcome.NotRequested, false);
                service.Submit(Array.Empty<ExportResult>(), ExportClipboardOutcome.NotRequested);
                service.Flush();
                if (service.InAppVisible || system.Count != 0)
                    throw new Exception("Automation or empty output produced success feedback.");
                service.Submit(new[] { first }, ExportClipboardOutcome.NotRequested);
                service.Submit(new[] { second }, ExportClipboardOutcome.Copied);
                service.Flush();
                if (!service.InAppVisible || service.LastHeading != "Export complete" ||
                    !service.LastDetail.StartsWith("2 ", StringComparison.Ordinal) || system.Count != 0 ||
                    !ReferenceEquals(Keyboard.FocusedElement, focusBefore))
                    throw new Exception("Foreground notification coalescing, focus, or clipboard text is wrong.");
                service.Hide();
                service.Submit(new[] { first }, ExportClipboardOutcome.Failed);
                service.Flush();
                if (!service.RetryCopyVisible || !service.LastHeading.Contains("Couldn't copy") ||
                    !service.LastDetail.Contains("first.mp4"))
                    throw new Exception("Clipboard failure isn't accurately reported with a manual Copy action.");
                service.Hide();
                foreground = false;
                service.Submit(new[] { second }, ExportClipboardOutcome.Copied);
                service.Flush();
                if (service.InAppVisible || system.Count != 1 || !system.Single().Contains("Copied to clipboard"))
                    throw new Exception("Background completion did not route exactly once to the shell adapter.");
                service.Submit(new[] { first }, ExportClipboardOutcome.NotRequested);
                service.Flush();
                if (system.Count != 1) throw new Exception("Background notification was not rate-limited.");
                service.SaveEnabled(false);
                foreground = true;
                service.Submit(new[] { second }, ExportClipboardOutcome.NotRequested);
                service.Flush();
                if (service.InAppVisible || system.Count != 1 || ExportCompletionNotifications.ReadPreference(settings))
                    throw new Exception("Opt-out was not persisted or suppressed pending notifications.");
                service.SaveEnabled(true);
                if (!ExportCompletionNotifications.ReadPreference(settings)) throw new Exception("Opt-in did not persist.");
                service.Submit(new[] { second }, ExportClipboardOutcome.NotRequested);
                service.Flush();
                if (!service.InAppVisible) throw new Exception("Re-enabled notifications did not show.");
                WaitForDispatcher(() => !service.InAppVisible, "the completion toast to dismiss automatically");
            }
        }
        finally { window.Close(); if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        Console.WriteLine("Notification foreground focus, truthful clipboard strings, coalescing, shell routing, default/persistent state and dismissal passed.");
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            string sample = Path.GetFullPath(args[0]);
            if (args.Length == 3)
            {
                if (new FileInfo(args[1]).Length > PortableUpdates.ZipLimit)
                    throw new Exception("The published portable ZIP exceeds the updater's download limit.");
                using (var zip = File.OpenRead(args[1]))
                    PortableUpdates.ValidateArchive(zip, args[2]);
                Console.WriteLine("The actual portable ZIP meets the updater's integrity and size checks.");
            }
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri("/JVTWpf;component/Styles/Modern.xaml", UriKind.Relative) });
            FlyleafRuntime.Initialize();
            TestPortableSetup(sample);
            TestPortableUpdates();
            TestFFmpegSetupAssistant(dir);
            TestVerifiedDependencyInstall(dir);
            TestCombinedFfmpegSetup();
            TestPlaybackDependencyArchive();
            TestRecordingSetupWizard(dir, sample);
            TestShortcutPreferences(sample);
            TestExportCompletionNotifications();
            TestPlaybackArchitecture(dir);

            TestFrameCaptureDecode(dir);
            TestRenderedPreview(dir, sample);
            TestLocalizedWorkspace(sample);
            TestJapaneseLanguageCatalog(sample);
            TestTimelinePreferences(sample);
            TestWorkspaceModes(sample);
            TestUnifiedWorkspace(sample, dir);
            TestStoryboard(sample);
            TestClipRangeEdits(sample, dir);
            TestLoudness(dir);
            TestNormalizeReelAudio();
            var window = LegacyMainWindow();
            typeof(MainWindow).GetProperty("InitialRecording", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(window, sample, null);
            var player = ShowFixtureSource(window, "legacy highlight workspace");
            TestHighlightUi(window, player, dir);
            TestEditorHelp(window, "legacy", "en");
            TestVisualTimeline(window, player, dir, sample);
            TestPrecision(window, player, dir, sample);
            TestPlaybackProxies(window, player, dir, sample);
            TestEditingSessions(window, player, sample);
            TestClipEditingHistory(window, player, sample);
            CloseFixtureSource(window);
            TestWaveformTracks(dir);

            var clips = new ObservableCollection<VideoClip>();
            for (int i = 1; i <= 2; i++)
                clips.Add(new VideoClip { filePath = sample, OutputName = "segment-" + i + ".mp4",
                    Start = TimeSpan.FromSeconds(i - 1), End = TimeSpan.FromSeconds(i),
                    Volume = 100, HasAudio = true, Merge = true, Encode = true });
            var encoderType = typeof(VideoClip).Assembly.GetType("JVTWpf.FFmpegEncoder", true);
            var encoder = Activator.CreateInstance(encoderType, new object[] { clips });
            var encode = encoderType.GetMethod("Encode");
            var unlimited = (IList)encode.Invoke(encoder, new object[] { 320, 240, 1000, 24, false, 0L, false });
            if (unlimited.Count != 3) throw new Exception("Unlimited export did not return all 3 outputs.");
            var approved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var result in unlimited) approved.Add((string)result.GetType().GetProperty("Path").GetValue(result));
            encoderType.GetProperty("ApprovedOverwrites", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(encoder, approved);
            const long limit = 60000;
            var results = (IList)encode.Invoke(encoder, new object[] { 320, 240, 1000, 24, false, limit, false });
            if (results.Count != 3) throw new Exception("Capped export did not return all 3 outputs.");
            foreach (var result in results)
            {
                var type = result.GetType();
                var path = (string)type.GetProperty("Path").GetValue(result);
                long bytes = (long)type.GetProperty("Bytes").GetValue(result);
                if (bytes != new FileInfo(path).Length || bytes > limit)
                    throw new Exception("Recorded size did not match the output or exceeded the cap: " + path);
            }
            TestVerifiedRetries(typeof(VideoClip).Assembly);
            TestCopyPath(typeof(VideoClip).Assembly, results);
            TestShareExportFiles(typeof(VideoClip).Assembly, results);
            TestQuickClipboardPreference();

            foreach (var name in new[] { "segment-1.mp4", "segment-2.mp4", "segment-1.mp4_merged.mp4" })
            {
                var file = new FileInfo(Path.Combine(AppPaths.Output, name));
                if (!file.Exists || file.Length < 1000) throw new Exception("Missing output: " + name);
                using (var probe = Process.Start(new ProcessStartInfo {
                    FileName = Path.Combine(dir, @"ffmpeg\encoder\ffmpeg.exe"),
                    Arguments = "-hide_banner -loglevel error -i \"" + file.FullName +
                        "\" -map 0:v:0 -map 0:a:0 -f null NUL",
                    UseShellExecute = false }))
                {
                    probe.WaitForExit();
                    if (probe.ExitCode != 0) throw new Exception("Cannot decode video and audio in " + name);
                }
            }
            Console.WriteLine("Each clip and the merged MP4 have decodable video and audio.");
            TestFastExports(dir, sample, clips, encoder, encode);
            TestMixedRateTiming(dir);
            TestPresetUi(dir, sample);
            TestDiscordCompatibility(dir, sample);
            TestBatchExport(dir, sample);
            TestWebMExport(dir, sample);
            TestModernCodecExport(dir, sample);
            TestQualityRateControl(dir, sample);
            TestBulkAttributes(sample);
            TestOutputNaming(dir, sample);
            TestBackgroundExportQueue(dir, sample);
            TestExportHistory(dir, sample);
            TestVideoCrop(dir, sample);
            TestPrivacyMaskOutput(dir);
            TestClipTransformOutput(dir);
            TestClipEffects(dir);
            TestEffectStack(dir);
            TestAnimatedExports(dir, sample);
            TestSequencePreview(dir, sample);
            TestAudioMixer(dir);
            TestAudioRedaction(dir);
            TestHardwareEncoders(dir, sample);
            TestRecentRecordings(dir, sample);
            TestWatchRules(dir, sample);
            TestLocalMediaLibrary(sample);
            app.Shutdown();
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void TestDiscordCompatibility(string bin, string sample)
    {
        string ffmpeg = Path.Combine(bin, "ffmpeg", "encoder", "ffmpeg.exe");
        string ffprobe = Path.Combine(bin, "ffmpeg", "encoder", "ffprobe.exe");
        string folder = Path.Combine(Path.GetTempPath(), "jvt-discord-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string highDepth = Path.Combine(folder, "high-depth.mp4");
            RunDiscordFixtureTool(ffmpeg, "-y", "-i", sample, "-t", "1.5", "-c:v", "libx264",
                "-pix_fmt", "yuv420p10le", "-c:a", "aac", highDepth);
            string originalDigest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(highDepth)));
            string silent = Path.Combine(folder, "silent.mp4");
            RunDiscordFixtureTool(ffmpeg, "-y", "-i", highDepth, "-c:v", "copy", "-an", silent);
            var presets = ExportPresets.Defaults().Items.Where(preset => preset.IsDiscord).ToArray();
            if (presets.Length != 3 || presets.Any(preset => !preset.UsesShareableMp4 || preset.HasDiscordCompatibilityWarning))
                throw new Exception("Discord defaults are not configured as share-compatible, capped H.264.");
            var custom = presets[0].Snapshot();
            custom.Codec = "HEVC";
            custom.Validate(); // Non-blocking, intentionally advanced configuration.
            if (!custom.HasDiscordCompatibilityWarning || !custom.DiscordCompatibilityWarning(true).Contains("one audio track"))
                throw new Exception("Custom Discord codec or separate tracks were not explained.");
            string preference = Path.Combine(folder, "language.txt");
            UiText.SavePreference(UiText.Finnish, preference);
            UiText.LoadPreference(preference);
            try
            {
                if (!custom.DiscordCompatibilityWarning(true).Contains("ääniraidan") ||
                    !custom.DiscordCompatibilityWarning(false, true).Contains("tiedostokokorajaa"))
                    throw new Exception("Discord MP4 and WebM guardrails were not localized.");
            }
            finally
            {
                UiText.SavePreference(UiText.English, preference);
                UiText.LoadPreference(preference);
            }

            var editor = new ClipsManager(new ObservableCollection<VideoClip>(), Path.Combine(folder, "presets.json"));
            try
            {
                editor.Show();
                var picker = (ComboBox)editor.FindName("presetPicker");
                var codec = (ComboBox)editor.FindName("codecPicker");
                var warning = (TextBlock)editor.FindName("discordCompatibilityWarning");
                var restore = (Button)editor.FindName("restoreDiscordDefaults");
                picker.SelectedItem = "Discord Free";
                codec.SelectedIndex = 1;
                if (!warning.Text.Contains("HEVC") || !restore.IsVisible || editor.SessionPreset().Codec != "HEVC")
                    throw new Exception("Discord compatibility guidance was missing or disallowed an intentional codec.");
                CapturePresetWindow(editor, "jvt-issue-130.png");
                restore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (editor.SessionPreset().Codec != "H.264" || editor.SessionPreset().LimitMiB != 19 || restore.IsVisible)
                    throw new Exception("Discord defaults could not be restored.");
                var format = (ComboBox)editor.FindName("videoFormatPicker");
                format.SelectedIndex = 1;
                if (!warning.Text.Contains("WebM") || !warning.Text.Contains("size cap") ||
                    warning.Text.Contains("HEVC") || !restore.IsVisible || format.SelectedIndex != 1)
                    throw new Exception("Discord WebM advisory was missing or altered intentional format selection.");
                CapturePresetWindow(editor, "jvt-issue-130-webm.png");
                restore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (format.SelectedIndex != 0 || editor.SessionPreset().Codec != "H.264" ||
                    editor.SessionPreset().LimitMiB != 19 || restore.IsVisible)
                    throw new Exception("Restoring Discord defaults did not return WebM to capped H.264 MP4.");
                format.SelectedIndex = 1;
                picker.SelectedItem = "Custom";
                if (restore.IsVisible || warning.Text.Length != 0)
                    throw new Exception("Unrestricted WebM inherited Discord compatibility guidance.");
                format.SelectedIndex = 0;
                codec.SelectedIndex = 1;
                if (restore.IsVisible || editor.SessionPreset().Codec != "HEVC")
                    throw new Exception("Discord guardrails affected an unrestricted custom export.");
            }
            finally { editor.Close(); }

            var batchPresets = ExportPresets.Defaults();
            batchPresets.Active = "Discord Free";
            var batchDiscord = batchPresets.Items.Single(preset => preset.Name == batchPresets.Active);
            batchDiscord.Codec = "AV1";
            var batchDialog = new BatchExportWindow(new[] { new VideoClip { filePath = sample, OutputName = "discord-clip.mp4",
                End = TimeSpan.FromSeconds(1), Encode = true } }, batchPresets, true, true);
            try
            {
                batchDialog.Show();
                var panel = (StackPanel)((ScrollViewer)batchDialog.Content).Content;
                var webm = panel.Children.OfType<CheckBox>().Single(box => Equals(box.Content, "WebM (.webm)"));
                var restore = panel.Children.OfType<Button>().Single(button => Equals(button.Content, "Use Discord MP4 defaults"));
                var caption = panel.Children.OfType<TextBlock>().Single(label => label.Text.Contains("AV1 MP4 may not play inline"));
                webm.IsChecked = true;
                if (!caption.Text.Contains("WebM may not play inline") || !restore.IsVisible || webm.IsChecked != true)
                    throw new Exception("Batch export did not show a nonblocking Discord WebM advisory.");
                restore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (webm.IsChecked == true || restore.IsVisible || batchDiscord.Codec != "AV1")
                    throw new Exception("Restoring Discord batch defaults did not keep saved values intact.");
            }
            finally { batchDialog.Close(); }

            var hardware = H264EncoderProbe.DetectAllAsync(ffmpeg).GetAwaiter().GetResult()
                .Where(option => option.Id.StartsWith("h264_", StringComparison.Ordinal)).ToArray();
            foreach (var adapter in new[] { (string)null }.Concat(hardware.Where(option => option.Ready).Select(option => option.Id)))
            {
                foreach (var (preset, index) in presets.Select((value, index) => (value, index)))
                {
                    if (adapter != null && index != 0) continue;
                    bool reel = index == 2 || adapter != null;
                    string tag = "discord-" + (adapter ?? "cpu") + "-" + index;
                    var clips = new ObservableCollection<VideoClip>();
                    for (int i = 0; i < (reel ? 6 : 1); i++)
                    {
                        bool hasAudio = index != 1 && (!reel || i % 2 == 0);
                        clips.Add(new VideoClip { filePath = hasAudio ? highDepth : silent, HasAudio = hasAudio,
                            End = TimeSpan.FromSeconds(1.25), OutputName = tag + "-" + i + ".mp4",
                            Encode = !reel, Merge = reel, Volume = 100 });
                    }
                    var snapshot = new ExportSnapshot(clips, preset, null, adapter, false, null);
                    var plan = ExportPlan.Create(clips, null, folder, DateTime.Now);
                    var watch = Stopwatch.StartNew();
                    var output = snapshot.Run(plan, new HashSet<string>(), CancellationToken.None, _ => { }, _ => { }).Single();
                    watch.Stop();
                    if (output.Bytes > preset.LimitMiB * 1048576L || output.Attempts < 1)
                        throw new Exception("Discord fixture violated the cap or did not report attempts.");
                    CheckDiscordFixtureMedia(ffmpeg, ffprobe, output.Path, index != 1, reel ? 7.5 : 1.25);
                    Console.WriteLine("Discord fixture {0}: {1:N0} ms, {2} attempt(s), {3:N0} bytes",
                        tag, watch.ElapsedMilliseconds, output.Attempts, output.Bytes);
                }
            }
            foreach (var option in hardware.Where(option => !option.Ready))
                Console.WriteLine("Discord compatibility fixture skipped {0}: {1}", option.Id, option.Detail);
            if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(highDepth))) != originalDigest)
                throw new Exception("JVT changed the source file during a preset export.");
        }
        finally { Directory.Delete(folder, true); }
    }

    private static string RunDiscordFixtureTool(string executable, params string[] arguments)
    {
        var info = new ProcessStartInfo { FileName = executable, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info);
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(45000)) { process.Kill(true); throw new Exception("Discord media probe timed out."); }
        if (process.ExitCode != 0) throw new Exception("Discord media fixture failed: " + stderr.GetAwaiter().GetResult());
        return stdout.GetAwaiter().GetResult();
    }

    private static void CheckDiscordFixtureMedia(string ffmpeg, string ffprobe, string path, bool audioExpected, double seconds)
    {
        using var json = System.Text.Json.JsonDocument.Parse(RunDiscordFixtureTool(ffprobe, "-v", "error", "-show_entries",
            "stream=codec_type,codec_name,pix_fmt,channels,sample_rate:format=start_time,duration", "-of", "json", path));
        var streams = json.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        var video = streams.Single(stream => stream.GetProperty("codec_type").GetString() == "video");
        if (video.GetProperty("codec_name").GetString() != "h264" || video.GetProperty("pix_fmt").GetString() != "yuv420p")
            throw new Exception("Discord fixture did not produce 8-bit H.264.");
        var audio = streams.Where(stream => stream.GetProperty("codec_type").GetString() == "audio").ToArray();
        if (audio.Length != (audioExpected ? 1 : 0) || (audioExpected &&
            (audio[0].GetProperty("codec_name").GetString() != "aac" || audio[0].GetProperty("channels").GetInt32() != 2 ||
                audio[0].GetProperty("sample_rate").GetString() != "48000")))
            throw new Exception("Discord fixture lost audio, added audio to a silent single clip, or did not use stereo AAC.");
        var format = json.RootElement.GetProperty("format");
        double time(string name) => double.Parse(format.GetProperty(name).GetString(), System.Globalization.CultureInfo.InvariantCulture);
        if (Math.Abs(time("start_time")) > 0.1 || Math.Abs(time("duration") - seconds) > 0.45)
            throw new Exception("Discord fixture did not preserve the expected start or duration.");
        using var file = File.OpenRead(path);
        using var atoms = new BinaryReader(file);
        bool hasMoov = false, hasMdat = false;
        while (file.Position + 8 <= file.Length)
        {
            long start = file.Position;
            long length = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(atoms.ReadBytes(4));
            string kind = System.Text.Encoding.ASCII.GetString(atoms.ReadBytes(4));
            if (length == 1) length = checked((long)System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(atoms.ReadBytes(8)));
            else if (length == 0) length = file.Length - start;
            if (length < file.Position - start || length > file.Length - start) throw new Exception("Invalid MP4 atom.");
            if (kind == "moov") hasMoov = true;
            if (kind == "mdat") { hasMdat = true; break; }
            file.Position = start + length;
        }
        if (!hasMoov || !hasMdat) throw new Exception("Discord MP4 was not arranged for fast start.");
        RunDiscordFixtureTool(ffmpeg, "-v", "error", "-xerror", "-i", path, "-map", "0:v:0", "-map", "0:a:0?", "-f", "null", "NUL");
    }

    private static void TestVerifiedRetries(Assembly assembly)
    {
        var method = assembly.GetType("JVTWpf.VerifiedExport", true).GetMethod("Write",
            BindingFlags.Static | BindingFlags.NonPublic);
        string directory = Path.Combine(Path.GetTempPath(), "jvt-retry-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string output = Path.Combine(directory, "retry.mp4");
        try
        {
            var rates = new List<int>();
            Action<string, int, int> retry = (temp, video, audio) =>
            {
                rates.Add(video);
                File.WriteAllBytes(temp, new byte[rates.Count == 1 ? 1800 : 1000]);
            };
            var result = method.Invoke(null, new object[] { output, true, 1000L, 0.02, 250, 96, retry });
            if (rates.Count != 2 || rates[1] >= rates[0] || new FileInfo(output).Length != 1000 ||
                (int)result.GetType().GetProperty("Attempts").GetValue(result) != 2)
                throw new Exception("Retry did not lower the bitrate or honor the exact byte limit.");

            File.WriteAllText(output, "previous good output");
            int attempts = 0;
            Action<string, int, int> oversized = (temp, video, audio) =>
            {
                attempts++;
                File.WriteAllBytes(temp, new byte[1500]);
            };
            try
            {
                method.Invoke(null, new object[] { output, true, 1000L, 0.008, 400, 96, oversized });
                throw new Exception("Unreachable cap unexpectedly succeeded.");
            }
            catch (TargetInvocationException ex)
            {
                if (!(ex.InnerException is InvalidOperationException)) throw;
            }
            if (attempts < 2 || attempts > 4 || File.ReadAllText(output) != "previous good output" ||
                Directory.GetFiles(directory).Length != 1)
                throw new Exception("Failure did not preserve the old output, stop retrying, or clean up its temporary file.");
            Console.WriteLine("Capped export: retry, exact boundary, and preservation tests passed.");
        }
        finally { Directory.Delete(directory, true); }
    }

    private static void TestCopyPath(Assembly assembly, IList results)
    {
        var type = assembly.GetType("JVTWpf.ExportResultsWindow", true);
        var dialog = (Window)Activator.CreateInstance(type, new object[] { results });
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var list = (ListBox)type.GetField("Outputs", flags).GetValue(dialog);
        var copy = (Button)type.GetField("CopyPath", flags).GetValue(dialog);
        list.SelectedIndex = 1;
        var selected = list.SelectedItem;
        string expected = (string)selected.GetType().GetProperty("Path").GetValue(selected);
        copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (Clipboard.GetText() != expected) throw new Exception("Copy output path did not copy the selected output.");
        dialog.Close();
        Console.WriteLine("Copy output path copied the selected file to the Windows clipboard.");
    }


    private static void TestQuickClipboardPreference()
    {
        string root = Path.Combine(Path.GetTempPath(), "JVT quick share " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string pref = Path.Combine(root, "copy-quick-exports.txt");
            if (QuickExportClipboardPreference.Load(pref)) throw new Exception("New installations must not replace the clipboard.");
            QuickExportClipboardPreference.Save(pref, true);
            if (!QuickExportClipboardPreference.Load(pref)) throw new Exception("Clipboard opt-in did not persist.");
            QuickExportClipboardPreference.Save(pref, false);
            if (QuickExportClipboardPreference.Load(pref)) throw new Exception("Clipboard opt-out did not persist.");

            string one = Path.Combine(root, "First ä.mp4"), two = Path.Combine(root, "Second file.mp4");
            File.WriteAllBytes(one, new byte[10]);
            File.WriteAllBytes(two, new byte[20]);
            var files = new[] { new ExportResult(one, 10, 1), new ExportResult(two, 20, 1) };
            var row = new QuickExportShareRow();
            Clipboard.SetText("Keep this clipboard value");
            if (row.ShowOutputs(files, false) != QuickExportClipboardOutcome.NotRequested)
                throw new Exception("Opt-out sharing reported a clipboard attempt.");
            if (Clipboard.GetText() != "Keep this clipboard value") throw new Exception("Disabled automatic copy changed the clipboard.");
            if (row.ShowOutputs(files, true) != QuickExportClipboardOutcome.Copied)
                throw new Exception("A successful file copy did not report its outcome.");
            AssertFileClipboard(new[] { one, two });
            if (row.Copy(_ => throw new System.Runtime.InteropServices.ExternalException("busy")) != QuickExportClipboardOutcome.Failed)
                throw new Exception("A busy clipboard did not report its failure.");
            AssertFileClipboard(new[] { one, two });
            File.AppendAllText(two, "changed");
            bool copiedChanged = false;
            if (row.Copy(_ => copiedChanged = true) != QuickExportClipboardOutcome.Failed || copiedChanged)
                throw new Exception("A changed result was published to the clipboard or reported success.");
            File.Delete(two);
            if (row.Copy(_ => copiedChanged = true) != QuickExportClipboardOutcome.Failed || copiedChanged)
                throw new Exception("A missing result was published to the clipboard or reported success.");
            Console.WriteLine("Quick sharing: default-off persistence, opt-out, actual Windows FileDrop with multiple paths, busy clipboard, and stale/missing results passed.");
        }
        finally { Directory.Delete(root, true); }
    }

    private static void TestShareExportFiles(Assembly assembly, IList results)
    {
        var type = assembly.GetType("JVTWpf.ExportResultsWindow", true);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var sourceType = results[0].GetType();
        var copiedResults = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(sourceType));
        string directory = Path.Combine(Path.GetTempPath(), "JVT share test " + Guid.NewGuid().ToString("N"));
        string[] names = { "Yöpelin huippuhetki äö 漢字.mp4", "Aavikon paluu.mp4", "Kohokohdat yhdistetty.mp4" };
        string[] paths = new string[names.Length];
        Directory.CreateDirectory(directory);
        Window dialog = null;
        try
        {
            for (int i = 0; i < names.Length; i++)
            {
                string original = (string)sourceType.GetProperty("Path").GetValue(results[i]);
                paths[i] = Path.Combine(directory, names[i]);
                File.Copy(original, paths[i]);
                copiedResults.Add(Activator.CreateInstance(sourceType, flags, null,
                    new object[] { paths[i], new FileInfo(paths[i]).Length, 1 }, null));
            }
            dialog = (Window)Activator.CreateInstance(type, new object[] { copiedResults });
            var list = (ListBox)type.GetField("Outputs", flags).GetValue(dialog);
            var copy = (Button)type.GetField("CopyFiles", flags).GetValue(dialog);
            var status = (TextBlock)type.GetField("status", flags).GetValue(dialog);
            dialog.Show();
            dialog.UpdateLayout();

            // File sharing starts with one selected published result, not a string or bitmap.
            list.SelectedIndex = 0;
            copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AssertFileClipboard(new[] { paths[0] });
            CapturePresetWindow(dialog, "jvt-issue-53.png");

            list.SelectedItems.Add(copiedResults[1]);
            copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AssertFileClipboard(new[] { paths[0], paths[1] });

            // Drive the same selection and distance gate as the WPF mouse handlers.
            // Substitute only the OLE drop target, which CI cannot interactively automate.
            var row = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
            var remember = type.GetMethod("RememberDrag", flags);
            var drag = type.GetMethod("TryDragFiles", flags);
            var finish = type.GetMethod("FinishSelection", flags);
            IList<string> dragged = null;
            DragDropEffects effects = DragDropEffects.None;
            Func<DataObject, DragDropEffects, DragDropEffects> transfer = (payload, allowed) =>
            {
                dragged = (string[])payload.GetData(DataFormats.FileDrop, false);
                effects = allowed;
                return DragDropEffects.Copy;
            };
            var origin = new Point(5, 5);
            if (!(bool)remember.Invoke(dialog, new object[] { row, origin, ModifierKeys.None }))
                throw new Exception("Mouse-down discarded a multi-file drag selection.");
            if ((bool)drag.Invoke(dialog, new object[] { origin, true, transfer }) || dragged != null)
                throw new Exception("Drag began before moving past the Windows threshold.");
            if (!(bool)drag.Invoke(dialog, new object[] { new Point(100, 100), true, transfer }) ||
                effects != DragDropEffects.Copy || dragged == null || dragged.Count != 2 ||
                !dragged.Contains(paths[0]) || !dragged.Contains(paths[1]))
                throw new Exception("The extended selection did not drag both Unicode paths with copy semantics.");

            if (!(bool)remember.Invoke(dialog, new object[] { row, origin, ModifierKeys.None }))
                throw new Exception("Drag altered the selected rows.");
            finish.Invoke(dialog, new object[0]);
            if (list.SelectedItems.Count != 1 || list.SelectedItem != copiedResults[0])
                throw new Exception("A simple click did not collapse the multi-selection.");

            // A missing file neither reaches a drag recipient nor overwrites the clipboard.
            list.SelectedItems.Add(copiedResults[1]);
            File.Delete(paths[1]);
            copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!status.Text.Contains(names[1])) throw new Exception("Missing-output warning was not visible.");
            AssertFileClipboard(new[] { paths[0], paths[1] });
            dragged = null;
            remember.Invoke(dialog, new object[] { row, origin, ModifierKeys.None });
            drag.Invoke(dialog, new object[] { new Point(100, 100), true, transfer });
            if (dragged != null || !status.Text.Contains(names[1]))
                throw new Exception("A stale export reached the drag recipient.");

            // A truncated/overwritten result is not eligible even if it still exists.
            list.SelectedItems.Clear();
            list.SelectedItem = copiedResults[0];
            File.AppendAllText(paths[0], "changed");
            copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!status.Text.Contains("changed since export"))
                throw new Exception("Sharing accepted a file whose published size changed.");
            AssertFileClipboard(new[] { paths[0], paths[1] });

            Console.WriteLine("Shared real exports through Windows FileDrop: Unicode, extended drag selection, copy-only flag, and missing/changed file rejection.");
        }
        finally
        {
            if (dialog != null) dialog.Close();
            Clipboard.Clear();
            Directory.Delete(directory, true);
        }
    }

    private static void AssertFileClipboard(IList<string> expected)
    {
        var data = Clipboard.GetDataObject();
        var files = data == null ? null : data.GetData(DataFormats.FileDrop, false) as string[];
        if (files == null || files.Length != expected.Count || data.GetDataPresent(DataFormats.UnicodeText, false))
            throw new Exception("The Windows clipboard did not contain exactly the expected file-drop format.");
        foreach (var path in expected)
            if (Array.IndexOf(files, path) < 0) throw new Exception("Clipboard lost or changed a Unicode file path.");
    }

    private static void TestFastExports(string dir, string sample, ObservableCollection<VideoClip> clips,
        object encoder, MethodInfo encode)
    {
        string ffmpeg = Path.Combine(dir, @"ffmpeg\encoder\ffmpeg.exe");
        string multi = Path.Combine(Environment.CurrentDirectory, "jvt-two-tracks.mp4");
        string alternate = Path.Combine(Environment.CurrentDirectory, "jvt-different-resolution.mp4");
        RunFfmpeg(ffmpeg, "-i \"" + sample + "\" -map 0:v:0 -map 0:a:0 -map 0:a:0 -c copy -y \"" + multi + "\"");
        RunFfmpeg(ffmpeg, "-i \"" + sample + "\" -vf scale=160:120 -c:v libx264 -bf 0 -g 24 -c:a copy -y \"" + alternate + "\"");
        clips.Clear();
        clips.Add(FastClip(multi, "fast-ith.mp4", 0, 1, true));
        clips.Add(FastClip(multi, "fast-second.mp4", 1, 2, true));
        var results = (IList)encode.Invoke(encoder, new object[] { 320, 240, 1000, 24, false, 0L, true });
        if (results.Count != 3 || !FastMode(results[0]).StartsWith("Fast") ||
            !FastMode(results[1]).StartsWith("Fast") || !FastMode(results[2]).StartsWith("Fast"))
            throw new Exception("Expected two copied clips and a copied merge, got: " +
                FastMode(results[0]) + " / " + FastMode(results[1]) + " / " + FastMode(results[2]));
        foreach (var result in results)
        {
            string path = (string)result.GetType().GetProperty("Path").GetValue(result);
            RunFfmpeg(ffmpeg, "-i \"" + path + "\" -map 0:v:0 -map 0:a:0 -map 0:a:1 -f null NUL");
        }
        clips.Clear();
        clips.Add(FastClip(sample, "off-keyframe.mp4", 0.25, 1.25, false));
        results = (IList)encode.Invoke(encoder, new object[] { 320, 240, 1000, 24, false, 0L, true });
        if (!FastMode(results[0]).Contains("keyframe")) throw new Exception("Non-keyframe cut did not fall back to Accurate.");
        clips.Clear();
        clips.Add(FastClip(sample, "mismatch-wide.mp4", 0, 1, true));
        clips.Add(FastClip(alternate, "mismatch-narrow.mp4", 0, 1, true));
        results = (IList)encode.Invoke(encoder, new object[] { 320, 240, 1000, 24, false, 0L, true });
        if (!FastMode(results[2]).Contains("different")) throw new Exception("Incompatible streams did not fall back to Accurate merge.");
        RunFfmpeg(ffmpeg, "-i \"" + (string)results[2].GetType().GetProperty("Path").GetValue(results[2]) +
            "\" -map 0:v:0 -map 0:a:0 -f null NUL");
        Console.WriteLine("Fast exported two audio tracks through merge; off-keyframe cuts and incompatible streams fell back.");
    }

    private static VideoClip FastClip(string file, string name, double start, double end, bool merge)
    {
        return new VideoClip { filePath = file, OutputName = name, Start = TimeSpan.FromSeconds(start),
            End = TimeSpan.FromSeconds(end), HasAudio = true, Volume = 100, Encode = true, Merge = merge };
    }

    private static string FastMode(object result)
    {
        return (string)result.GetType().GetProperty("Mode").GetValue(result);
    }

    private static void RunFfmpeg(string ffmpeg, string args)
    {
        using (var process = Process.Start(new ProcessStartInfo { FileName = ffmpeg,
            Arguments = "-hide_banner -loglevel error " + args, UseShellExecute = false }))
        {
            process.WaitForExit();
            if (process.ExitCode != 0) throw new Exception("FFmpeg smoke command failed: " + args);
        }
    }

    private static ClipsManager OpenPresetManager(ObservableCollection<VideoClip> clips, string path)
    {
        return (ClipsManager)Activator.CreateInstance(typeof(ClipsManager),
            BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { clips, path }, null);
    }

    private static void TestBulkAttributes(string sample)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var assembly = typeof(VideoClip).Assembly;
        var historyType = assembly.GetType("JVTWpf.ClipEditHistory", true);
        var queueType = assembly.GetType("JVTWpf.EditingQueue", true);
        var partsType = assembly.GetType("JVTWpf.AttributeParts", true);
        var history = Activator.CreateInstance(historyType, true);
        var source = FastClip(sample, "source.mp4", 0, 2, false);
        var first = FastClip(sample, "target one.mp4", 0, 2, false);
        var second = FastClip(sample, "target two.mp4", 0, 2, false);
        var effectsProperty = typeof(VideoClip).GetProperty("Effects", hidden);
        var sourceEffects = Activator.CreateInstance(effectsProperty.PropertyType, true);
        sourceEffects.GetType().GetProperty("Speed").SetValue(sourceEffects, 2d, null);
        effectsProperty.SetValue(source, sourceEffects, null);
        source.Volume = 82;
        first.Volume = 55;
        second.Volume = 72;
        var clips = (ObservableCollection<VideoClip>)Activator.CreateInstance(queueType, hidden, null,
            new object[] { history, new[] { source, first, second } }, null);
        string folder = Path.Combine(Path.GetTempPath(), "JVT bulk attributes " + Guid.NewGuid().ToString("N"));
        var manager = OpenPresetManager(clips, Path.Combine(folder, "export-presets.json"));
        typeof(ClipsManager).GetProperty("EffectPresetsPath", hidden).SetValue(manager,
            Path.Combine(folder, "effect-presets.json"), null);
        manager.Show();
        var grid = (DataGrid)manager.FindName("dataGridClips");
        if (grid.SelectionMode != DataGridSelectionMode.Extended) throw new Exception("Queue does not support extended selection.");
        var copy = typeof(ClipsManager).GetMethod("CopyAttributes", hidden);
        grid.SelectedItem = source;
        copy.Invoke(manager, null);
        grid.SelectedItems.Clear();
        grid.SelectedItems.Add(first);
        grid.SelectedItems.Add(second);
        var show = typeof(ClipsManager).GetMethod("ShowAttributes", hidden);
        Exception error = null;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (sender, args) =>
        {
            var dialog = (Window)typeof(ClipsManager).GetField("attributesDialog", hidden).GetValue(manager);
            if (dialog == null || !dialog.IsVisible) return;
            timer.Stop();
            try { CapturePresetWindow(dialog, "jvt-issue-47.png"); }
            catch (Exception ex) { error = ex; }
            finally { dialog.Close(); }
        };
        timer.Start();
        try { show.Invoke(manager, null); }
        finally { timer.Stop(); }
        if (error != null) throw error;
        var clipboard = typeof(ClipsManager).GetField("attributeClipboard", hidden).GetValue(manager);
        var apply = typeof(ClipsManager).GetMethod("ApplyAttributesAsync", hidden);
        var work = (Task)apply.Invoke(manager, new object[] { clipboard, new[] { first, second },
            Enum.Parse(partsType, "Audio, Speed"), System.Threading.CancellationToken.None });
        WaitForDispatcher(() => work.IsCompleted, "bulk attribute paste validation");
        work.GetAwaiter().GetResult();
        var firstFx = effectsProperty.GetValue(first, null);
        var secondFx = effectsProperty.GetValue(second, null);
        if (first.Volume != 82 || second.Volume != 82 || firstFx == null || secondFx == null ||
            object.ReferenceEquals(firstFx, secondFx) || object.ReferenceEquals(firstFx, sourceEffects))
            throw new Exception("Bulk paste did not apply independently cloned attributes.");
        historyType.GetMethod("Undo", hidden).Invoke(history, null);
        if (first.Volume != 55 || second.Volume != 72 || effectsProperty.GetValue(first, null) != null)
            throw new Exception("One undo did not restore both clips.");
        historyType.GetMethod("Redo", hidden).Invoke(history, null);
        if (first.Volume != 82 || second.Volume != 82)
            throw new Exception("One redo did not reapply both clips.");
        manager.Close();
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Console.WriteLine("Bulk attributes: extended selection, WPF attribute dialog, independent copies, undo and redo passed.");
    }

    private static void TestQualityRateControl(string dir, string sample)
    {
        const BindingFlags staticPrivate = BindingFlags.Static | BindingFlags.NonPublic;
        var encoder = typeof(VideoClip).Assembly.GetType("JVTWpf.FFmpegEncoder");
        var options = encoder.GetMethod("QualityOptions", staticPrivate);
        string[] ids = { "libx264", "libx265", "h264_nvenc", "h264_amf", "h264_qsv" };
        string[] expected = { "-crf 23", "-crf 23", "-rc vbr -cq 23 -b:v 0",
            "-rc cqp -qp_i 23 -qp_p 23 -qp_b 23", "-global_quality 23" };
        for (int i = 0; i < ids.Length; i++)
            if ((string)options.Invoke(null, new object[] { ids[i], 23 }) != expected[i])
                throw new Exception("Incorrect quality option for " + ids[i]);
        try
        {
            options.Invoke(null, new object[] { "copy", 23 });
            throw new Exception("An unsupported encoder accepted a quality option.");
        }
        catch (TargetInvocationException ex)
        {
            if (!(ex.InnerException is InvalidOperationException)) throw;
        }
        var probe = typeof(VideoClip).Assembly.GetType("JVTWpf.H264EncoderProbe");
        var detect = probe.GetMethod("DetectAsync", staticPrivate, null,
            new[] { typeof(string), typeof(Func<string, string, Tuple<int, string, string>>) }, null);
        Func<string, string, Tuple<int, string, string>> probeFixture = (file, args) =>
        {
            if (args == "-encoders") return Tuple.Create(0, " V..... libx264\n V..... h264_amf\n V..... h264_nvenc\n", "");
            if (args.Contains("-c:v h264_nvenc ") && !args.Contains("s=640x480:r=30"))
                return Tuple.Create(1, "", "Frame Dimension less than the minimum supported value.");
            if (args.Contains("-rc cqp")) return Tuple.Create(1, "", "Quality mode unavailable");
            return Tuple.Create(0, "", "");
        };
        var detected = ProbeResults((Task)detect.Invoke(null, new object[] { "ffmpeg.exe", probeFixture }));
        if (!IsReady(detected, "h264_amf")) throw new Exception("Failed quality probe hid an otherwise working encoder.");
        if (!IsReady(detected, "h264_nvenc")) throw new Exception("The hardware geometry probe hid a working NVENC encoder.");
        foreach (var option in detected)
        {
            var id = (string)option.GetType().GetProperty("Id").GetValue(option, null);
            if (id == "h264_nvenc" && !(bool)option.GetType().GetProperty("QualityReady").GetValue(option, null))
                throw new Exception("NVENC quality mode must use the same hardware-compatible probe geometry.");
            if (id != "h264_amf") continue;
            if ((bool)option.GetType().GetProperty("QualityReady").GetValue(option, null))
                throw new Exception("An encoder without working quality mode was flagged ready for quality.");
        }
        var rate = encoder.GetMethod("RateOptions", staticPrivate);
        if ((string)rate.Invoke(null, new object[] { 512, 123000L, 23, "-c:v h264_nvenc " }) !=
            "-b:v 512k -maxrate 512k -bufsize 1024k")
            throw new Exception("Size cap did not override hardware quality.");
        string name = "quality-control-smoke.mp4";
        string target = Path.Combine(AppPaths.Output, name);
        string path = Path.Combine(Environment.CurrentDirectory, "quality-rate-control", "export-presets.json");
        if (File.Exists(target)) File.Delete(target);
        var clips = new ObservableCollection<VideoClip> { FastClip(sample, name, 0, 1, false) };
        clips[0].Length = TimeSpan.FromSeconds(1);
        var manager = OpenPresetManager(clips, path);
        manager.Height = 650;
        manager.Show();
        ((ComboBox)manager.FindName("presetPicker")).SelectedItem = "Custom";
        ((ComboBox)manager.FindName("comboBoxResolution")).Text = "320x240";
        ((ComboBox)manager.FindName("comboBoxFPS")).Text = "24";
        var quality = (CheckBox)manager.FindName("qualityMode");
        if (quality.IsChecked == true) throw new Exception("Old presets should default to bitrate.");
        quality.IsChecked = true;
        var targetValue = (TextBox)manager.FindName("qualityValue");
        targetValue.Text = "27";
        ClickHistoryButton(manager, "savePresetButton");
        byte[] settings = File.ReadAllBytes(path);
        targetValue.Text = "52";
        ClickHistoryButton(manager, "savePresetButton");
        if (!System.Linq.Enumerable.SequenceEqual(settings, File.ReadAllBytes(path)))
            throw new Exception("Invalid quality unexpectedly replaced saved settings.");
        manager.Close();

        manager = OpenPresetManager(clips, path);
        manager.Height = 650;
        manager.Show();
        if (((CheckBox)manager.FindName("qualityMode")).IsChecked != true ||
            ((TextBox)manager.FindName("qualityValue")).Text != "27")
            throw new Exception("Quality controls were not restored with the preset.");
        CapturePresetWindow(manager, "jvt-issue-63.png");
        var command = (RoutedUICommand)((Button)manager.FindName("quickExportButton")).Command;
        var state = (TextBlock)manager.FindName("presetStatus");
        RunQuickCommand(manager, command, () => File.Exists(target) && state.Text.Contains("output(s) saved"));
        RunFfmpeg(Path.Combine(dir, @"ffmpeg\encoder\ffmpeg.exe"), "-c:v h264 -i \"" + target + "\" -map 0:v:0 -f null NUL");
        manager.Close();
        Console.WriteLine("Quality rate control: codec-specific flags, cap precedence, preset persistence and real CRF H.264 encode passed.");
    }

    private static void TestModernCodecExport(string dir, string sample)
    {
        string ffmpeg = Path.Combine(dir, @"ffmpeg\encoder\ffmpeg.exe");
        string input = Path.Combine(Environment.CurrentDirectory, "10-bit AV1 input fixture.mkv");
        RunFfmpeg(ffmpeg, "-y -i \"" + sample + "\" -t 1 -pix_fmt yuv420p10le -c:v libx265 -preset ultrafast -c:a aac \"" + input + "\"");
        string name = "av1-software-smoke.mp4";
        string output = Path.Combine(AppPaths.Output, name);
        if (File.Exists(output)) File.Delete(output);
        var clips = new ObservableCollection<VideoClip> { FastClip(input, name, 0, 0.8, false) };
        clips[0].Length = TimeSpan.FromSeconds(0.8);
        var path = Path.Combine(Environment.CurrentDirectory, "av1-export-test", "export-presets.json");
        var manager = OpenPresetManager(clips, path);
        manager.Height = 650;
        manager.Show();
        ((ComboBox)manager.FindName("presetPicker")).SelectedItem = "Custom";
        ((ComboBox)manager.FindName("comboBoxResolution")).Text = "320x240";
        ((ComboBox)manager.FindName("comboBoxFPS")).Text = "24";
        ((ComboBox)manager.FindName("comboBoxBitrate")).Text = "1000";
        ((ComboBox)manager.FindName("comboBoxFileSizeMax")).Text = "1";
        ((ComboBox)manager.FindName("codecPicker")).SelectedIndex = 2;
        var probe = (TextBlock)manager.FindName("hardwareStatus");
        WaitForDispatcher(() => !probe.Text.StartsWith("Checking", StringComparison.Ordinal), "codec availability probes");
        var options = (ComboBox)manager.FindName("h264EncoderPicker");
        if (ReadId(options.SelectedItem) != "libaom-av1" || !ReadReady(options.SelectedItem) ||
            ((CheckBox)manager.FindName("checkBoxFastExport")).IsEnabled)
            throw new Exception("AV1 software availability or Fast eligibility was not reflected: " + (options.SelectedItem == null ? "no encoder" : ReadId(options.SelectedItem) + " / " + ReadReady(options.SelectedItem) + " / " + options.SelectedItem.GetType().GetProperty("Detail").GetValue(options.SelectedItem, null)) + " / Fast enabled: " + ((CheckBox)manager.FindName("checkBoxFastExport")).IsEnabled);
        if (!((TextBlock)manager.FindName("effectiveSettings")).Text.Contains("may not decode this codec"))
            throw new Exception("AV1 compatibility warning was not visible.");
        CapturePresetWindow(manager, "jvt-issue-60.png");
        var state = (TextBlock)manager.FindName("presetStatus");
        RunQuickCommand(manager, (RoutedUICommand)((Button)manager.FindName("quickExportButton")).Command,
            () => File.Exists(output) && state.Text.Contains("output(s) saved"));
        if (new FileInfo(output).Length > 1048576L) throw new Exception("AV1 export exceeded the cap.");
        RunFfmpeg(ffmpeg, "-c:v libaom-av1 -i \"" + output + "\" -map 0:v:0 -map 0:a:0 -f null NUL");
        manager.Close();
        Console.WriteLine("AV1 capability probe, 10-bit HEVC input, capped MP4 export and real A/V decode passed.");
    }

    private static void TestBatchExport(string dir, string sample)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var assembly = typeof(VideoClip).Assembly;
        var choiceType = assembly.GetType("JVTWpf.BatchExportChoice", true);
        var animation = assembly.GetType("JVTWpf.AnimationOptions", true);
        var windowType = assembly.GetType("JVTWpf.BatchExportWindow", true);
        string name = "batch-clip-shared.mp4";
        string output = Path.Combine(AppPaths.Output, name);
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        File.WriteAllText(output, "previous output");
        var first = FastClip(sample, name, 0, 0.9, false);
        var second = FastClip(sample, name, 0.2, 1, false);
        var clips = new ObservableCollection<VideoClip> { first, second };
        var manager = OpenPresetManager(clips, Path.Combine(Path.GetTempPath(), "jvt-batch-smoke-" + Guid.NewGuid().ToString("N"), "presets.json"));
        manager.Show();
        ((ComboBox)manager.FindName("comboBoxResolution")).Text = "320x240";
        ((ComboBox)manager.FindName("comboBoxFPS")).Text = "24";
        ((ComboBox)manager.FindName("comboBoxBitrate")).Text = "800";
        ((ComboBox)manager.FindName("comboBoxFileSizeMax")).Text = "1";
        var mp4 = typeof(ClipsManager).GetMethod("SessionPreset", hidden).Invoke(manager, null);
        var choice = Activator.CreateInstance(choiceType, true);
        choiceType.GetField("Mp4", hidden).SetValue(choice, mp4);
        choiceType.GetField("WebM", hidden).SetValue(choice, mp4);
        var gif = Activator.CreateInstance(animation, true);
        animation.GetField("LimitMiB", hidden).SetValue(gif, 1);
        choiceType.GetField("Gif", hidden).SetValue(choice, gif);
        var webp = Activator.CreateInstance(animation, true);
        animation.GetField("WebP", hidden).SetValue(webp, true);
        animation.GetField("LimitMiB", hidden).SetValue(webp, 1);
        choiceType.GetField("WebP", hidden).SetValue(choice, webp);
        var presets = typeof(ClipsManager).GetField("presets", hidden).GetValue(manager);
        var dialog = (Window)Activator.CreateInstance(windowType, hidden, null, new object[] { new[] { first, second }, presets, true, true }, null);
        dialog.Owner = manager;
        dialog.Show();
        var panel = (StackPanel)((ScrollViewer)dialog.Content).Content;
        foreach (var box in panel.Children.OfType<CheckBox>()) box.IsChecked = true;
        CapturePresetWindow(dialog, "jvt-issue-57.png");
        CapturePresetWindow(dialog, "jvt-issue-126.png");
        dialog.Close();
        var enqueue = typeof(ClipsManager).GetMethod("QueueBatch", hidden);
        animation.GetField("Width", hidden).SetValue(gif, 13);
        try
        {
            enqueue.Invoke(manager, new object[] { new[] { first, second }, choice });
            throw new Exception("Batch accepted invalid animation dimensions.");
        }
        catch (TargetInvocationException ex)
        {
            if (!(ex.InnerException is InvalidDataException)) throw;
        }
        animation.GetField("Width", hidden).SetValue(gif, 480);
        var jobs = (IList)enqueue.Invoke(manager, new object[] { new[] { first, second }, choice });
        if (jobs.Count != 8) throw new Exception("Batch job count did not match selected formats and ranges.");
        mp4.GetType().GetProperty("Width").SetValue(mp4, 3, null);
        animation.GetField("Width", hidden).SetValue(gif, 13);
        second.End = TimeSpan.Zero;
        var tasks = new List<Task>();
        foreach (var job in jobs)
        {
            object source = job.GetType().GetField("Completion", hidden).GetValue(job);
            tasks.Add((Task)source.GetType().GetProperty("Task").GetValue(source, null));
        }
        WaitForDispatcher(() => tasks.All(task => task.IsCompleted), "batch MP4/WebM/GIF/WebP encode");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var task in tasks)
        {
            task.GetAwaiter().GetResult();
            var results = (IList)task.GetType().GetProperty("Result").GetValue(task, null);
            if (results.Count != 1) throw new Exception("Each batch job should publish one output.");
            var file = (string)results[0].GetType().GetProperty("Path").GetValue(results[0], null);
            bool isWebM = file.EndsWith(".webm", StringComparison.OrdinalIgnoreCase);
            if (!names.Add(file) || !File.Exists(file) || (!isWebM && new FileInfo(file).Length > 1048576L))
                throw new Exception("Batch output collided, was missing, or violated its independent cap.");
            if (isWebM) CheckWebM(Path.Combine(dir, @"ffmpeg\encoder\ffprobe.exe"), file, true, .85);
        }
        if (names.Count(path => path.EndsWith(".webm", StringComparison.OrdinalIgnoreCase)) != 2 ||
            File.ReadAllText(output) != "previous output" || clips.Count != 2 || first.OutputName != name)
            throw new Exception("The batch modified a pre-existing output or editor queue.");
        manager.Close();
        Console.WriteLine("Batch export: eight independent MP4/WebM/GIF/WebP outputs, caps, frozen selections and collision protection verified.");
    }

    private static void TestWebMExport(string dir, string sample)
    {
        const string codecs = " V..... libvpx-vp9 decoder or encoder details\n A..... libopus Opus";
        if (!WebMExport.HasCapabilities(codecs, "  E  webm WebM") ||
            WebMExport.HasCapabilities(codecs.Replace("libopus", "opus"), "  E  webm WebM") ||
            WebMExport.HasCapabilities(codecs, "  E  matroska Matroska") ||
            WebMExport.HasCapabilities(codecs.Replace("libvpx-vp9", "libvpx-vp9-other"), "  E  webm WebM"))
            throw new Exception("WebM output capability matching was not exact.");
        if (!WebMExport.Supports(CancellationToken.None))
            throw new Exception("The pinned Windows FFmpeg build does not support WebM, VP9, and Opus.");

        string ffmpeg = Path.Combine(dir, @"ffmpeg\encoder\ffmpeg.exe");
        string ffprobe = Path.Combine(dir, @"ffmpeg\encoder\ffprobe.exe");
        string root = Path.Combine(Path.GetTempPath(), "JVT WebM smoke " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string existing = Path.Combine(root, "match.webm");
            File.WriteAllText(existing, "preserve");
            var a = FastClip(sample, "match.mp4", .25, 1.20, true);
            a.Volume = 65;
            var clips = new ObservableCollection<VideoClip> { a };
            var encoder = new FFmpegEncoder(clips) { WebM = true, OutputFolderOverride = root };
            var outputs = encoder.Encode(160, 96, 450, 24, false, 0, false);
            if (outputs.Count != 2 || outputs[0].Path == existing || File.ReadAllText(existing) != "preserve")
                throw new Exception("WebM unexpectedly overwrote a file or failed to publish clip and merge outputs.");
            foreach (var output in outputs) CheckWebM(ffprobe, output.Path, true, .95);
            RunFfmpeg(ffmpeg, "-i \""+outputs[1].Path+"\" -map 0:v:0 -map 0:a:0 -f null NUL");

            string silentSource = Path.Combine(root, "silent input.webm");
            RunFfmpeg(ffmpeg, "-i \""+outputs[0].Path+"\" -an -c:v copy \""+silentSource+"\"");
            var silent = FastClip(silentSource, "silent output.mp4", 0, .68, true);
            silent.HasAudio = false;
            var silence = new FFmpegEncoder(new ObservableCollection<VideoClip> { silent }) { WebM = true, OutputFolderOverride = root, Quality = 31 };
            foreach (var output in silence.Encode(160, 96, 450, 24, false, 0, false))
                CheckWebM(ffprobe, output.Path, false, .68);
            using (var stop = new CancellationTokenSource())
            {
                stop.Cancel();
                encoder.Cancellation = stop.Token;
                ExpectInstallFailure(() => encoder.Encode(160, 96, 450, 24, false, 0, false), typeof(OperationCanceledException));
            }
            if (Directory.EnumerateFiles(root, ".jvt-*").Any())
                throw new Exception("Cancelled WebM left staging output.");

            var uiClip = FastClip(sample, "webm-format-picker-" + Guid.NewGuid().ToString("N") + ".mp4", .3, 1.15, false);
            var view = OpenPresetManager(new ObservableCollection<VideoClip> { uiClip }, Path.Combine(root, "preset.json"));
            view.Show();
            try
            {
                var format = (ComboBox)view.FindName("videoFormatPicker");
                if (format.SelectedIndex != 0) throw new Exception("MP4 is not the default output.");
                ((ComboBox)view.FindName("presetPicker")).SelectedItem = "Discord Free";
                ((ComboBox)view.FindName("comboBoxResolution")).Text = "160x96";
                ((ComboBox)view.FindName("comboBoxFPS")).Text = "24";
                ((ComboBox)view.FindName("comboBoxBitrate")).Text = "450";
                var size = (ComboBox)view.FindName("comboBoxFileSizeMax");
                var fast = (CheckBox)view.FindName("checkBoxFastExport");
                format.SelectedIndex = 1;
                if (size.IsEnabled || fast.IsEnabled || size.Text != "19")
                    throw new Exception("WebM must disable cap and Fast without changing the saved preset.");
                var job = view.ExportCurrentAsync(true);
                WaitForDispatcher(() => job.IsCompleted, "WebM chosen in the editor");
                var file = job.GetAwaiter().GetResult().Single().Path;
                try { CheckWebM(ffprobe, file, true, .85); }
                finally { File.Delete(file); }
                format.SelectedIndex = 0;
                if (!size.IsEnabled || !fast.IsEnabled || size.Text != "19")
                    throw new Exception("Returning to MP4 did not restore the preset controls.");
                format.SelectedIndex = 1;
                CapturePresetWindow(view, "jvt-issue-126-editor.png");
            }
            finally { view.Close(); }
        }
        finally { Directory.Delete(root, true); }
        Console.WriteLine("WebM: real VP9/Opus trimmed clip and reel, silent WebM input/output, capabilities, cancellation, and collision checks.");
    }

    private static void CheckWebM(string probe, string path, bool audio, double seconds)
    {
        var data = RecentRecordings.Run(probe,
            "-v error -show_entries format=format_name,duration:stream=codec_name,codec_type -of json \"" + path + "\"",
            16384, CancellationToken.None);
        using (var json = System.Text.Json.JsonDocument.Parse(data))
        {
            var root = json.RootElement;
            var format = root.GetProperty("format");
            double duration = double.Parse(format.GetProperty("duration").GetString(), System.Globalization.CultureInfo.InvariantCulture);
            var streams = root.GetProperty("streams").EnumerateArray().ToArray();
            if (!path.EndsWith(".webm", StringComparison.OrdinalIgnoreCase) ||
                !format.GetProperty("format_name").GetString().Split(',').Contains("webm") ||
                Math.Abs(duration - seconds) > .16 ||
                streams.Count(s => s.GetProperty("codec_type").GetString() == "audio") != (audio ? 1 : 0) ||
                !streams.Any(s => s.GetProperty("codec_name").GetString() == "vp9") ||
                (audio && !streams.Any(s => s.GetProperty("codec_name").GetString() == "opus")))
                throw new Exception("Unexpected WebM tracks, duration, or container: " + json.RootElement);
        }
        byte[] header = new byte[128];
        using (var f = File.OpenRead(path)) f.ReadExactly(header);
        if (!System.Text.Encoding.ASCII.GetString(header).Contains("webm"))
            throw new Exception("The actual EBML header does not identify WebM.");
    }

    private static void TestPresetUi(string dir, string sample)
    {
        string path = Path.Combine(Environment.CurrentDirectory, "test-config", "export-presets.json");
        var clips = new ObservableCollection<VideoClip>();
        clips.Add(FastClip(sample, "gameplay-highlight.mp4", 0, 1, false));
        clips[0].Length = TimeSpan.FromSeconds(1);
        var manager = OpenPresetManager(clips, path);
        var picker = (ComboBox)manager.FindName("presetPicker");
        picker.SelectedItem = "Discord Free";
        var limit = (ComboBox)manager.FindName("comboBoxFileSizeMax");
        if (limit.Text != "19") throw new Exception("Discord Free should have the conservative 19 MiB default.");
        CapturePresetWindow(manager, "jvt-preset-discord-free.png");
        picker.SelectedItem = "Discord Nitro";
        if (limit.Text != "953") throw new Exception("Discord Nitro should allow the higher cap.");
        CapturePresetWindow(manager, "jvt-preset-discord-nitro.png");
        picker.SelectedItem = "Discord Nitro Basic";
        if (limit.Text != "47") throw new Exception("Discord Nitro Basic preset is missing or incorrect.");

        picker.SelectedItem = "Custom";
        ((ComboBox)manager.FindName("comboBoxResolution")).Text = "320x240";
        var fps = (ComboBox)manager.FindName("comboBoxFPS");
        fps.Text = "24";
        ((ComboBox)manager.FindName("comboBoxBitrate")).Text = "1000";
        limit.Text = "1";
        ((ComboBox)manager.FindName("codecPicker")).SelectedIndex = 1;
        var save = (Button)manager.FindName("savePresetButton");
        save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        byte[] firstSettings = File.ReadAllBytes(path);
        fps.Text = "0";
        save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (!System.Linq.Enumerable.SequenceEqual(firstSettings, File.ReadAllBytes(path)))
            throw new Exception("Invalid preset unexpectedly replaced saved settings.");
        manager.Close();

        manager = OpenPresetManager(clips, path);
        manager.Show();
        if ((string)((ComboBox)manager.FindName("presetPicker")).SelectedItem != "Custom" ||
            ((ComboBox)manager.FindName("comboBoxFPS")).Text != "24" ||
            ((ComboBox)manager.FindName("comboBoxFileSizeMax")).Text != "1" ||
            ((ComboBox)manager.FindName("codecPicker")).SelectedIndex != 1)
            throw new Exception("Active preset and edits did not persist.");
        WaitForDispatcher(() => !((TextBlock)manager.FindName("hardwareStatus")).Text.StartsWith("Checking", StringComparison.Ordinal),
            "HEVC software encoding probe");
        if (ShortcutCommand(Key.Enter, ModifierKeys.Control, null) != "QuickExport")
            throw new Exception("Ctrl+Enter is not bound to quick export.");
        var command = (RoutedUICommand)((Button)manager.FindName("quickExportButton")).Command;
        string output = Path.Combine(AppPaths.Output, "gameplay-highlight.mp4");
        var state = (TextBlock)manager.FindName("presetStatus");
        RunQuickCommand(manager, command, () => File.Exists(output) && state.Text.Contains("output(s) saved"));
        byte[] bytes = File.ReadAllBytes(output);
        if (bytes.LongLength > 1048576L) throw new Exception("Quick export skipped the cap.");
        var ffmpeg = Path.Combine(dir, @"ffmpeg\encoder\ffmpeg.exe");
        RunFfmpeg(ffmpeg, "-c:v hevc -i \"" + output + "\" -map 0:v:0 -map 0:a:0 -f null NUL");
        RunQuickCommand(manager, command, () => state.Text.Contains("already exists"));
        if (!System.Linq.Enumerable.SequenceEqual(bytes, File.ReadAllBytes(output)))
            throw new Exception("Quick export overwrote an output.");
        manager.Close();

        File.WriteAllText(path, "{invalid json}");
        manager = OpenPresetManager(clips, path);
        if ((string)((ComboBox)manager.FindName("presetPicker")).SelectedItem != "High quality" ||
            !((TextBlock)manager.FindName("presetStatus")).Text.Contains("Defaults"))
            throw new Exception("Corrupt presets did not recover to defaults.");
        manager.Close();
        Console.WriteLine("Preset defaults, persistence, invalid input, Ctrl+Enter HEVC export and overwrite refusal passed.");
    }

    private static void TestAudioMixer(string dir)
    {
        const BindingFlags internalInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        var assembly = typeof(VideoClip).Assembly;
        var ffmpeg = Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe");
        string source = Path.Combine(Environment.CurrentDirectory, "Audio mixer sample.mkv");
        RunFfmpeg(ffmpeg, "-y -f lavfi -i testsrc2=s=320x240:r=24 -f lavfi -i sine=f=250:r=48000 " +
            "-f lavfi -i sine=f=1000:r=48000 -filter_complex \"[2:a]pan=stereo|c0=c0|c1=c0[voice]\" " +
            "-map 0:v:0 -map 1:a:0 -map \"[voice]\" -t 2 -c:v libx264 -c:a aac " +
            "-metadata:s:a:0 title=\"Game audio\" -metadata:s:a:1 title=\"Voice chat\" \"" + source + "\"");
        byte[] sourceBytes = File.ReadAllBytes(source);
        var mixed = FastClip(source, "mixer-mixed.mp4", 0.2, 1.4, false);
        var separate = FastClip(source, "mixer-separate.mp4", 0.2, 1.4, false);
        var muted = FastClip(source, "mixer-muted.mp4", 0.2, 1.4, false);
        var balanced = FastClip(source, "mixer-both.mp4", 0.2, 1.4, false);
        var clips = new ObservableCollection<VideoClip> { mixed, separate, muted, balanced };
        var manager = OpenPresetManager(clips, Path.Combine(Environment.CurrentDirectory, "mixer-config", "export-presets.json"));
        manager.Show();
        var queue = (DataGrid)manager.FindName("dataGridClips");

        byte[] preview = ApplyAudioMixer(manager, queue, mixed, delegate(Window dialog, AudioMixerRow game, AudioMixerRow voice)
        {
            if (game.Name != "Game audio" || game.Layout != "Mono" || voice.Name != "Voice chat" || voice.Layout != "Stereo")
                throw new Exception("Mixer did not show tagged mono and stereo streams.");
            game.Solo = true;
            game.GainDb = -6;
            voice.Muted = true;
            CapturePresetWindow(dialog, "jvt-audio-mixer.png");
        }, true);
        ApplyAudioMixer(manager, queue, separate, delegate(Window dialog, AudioMixerRow game, AudioMixerRow voice)
        {
            ((ComboBox)dialog.FindName("mixMode")).SelectedIndex = 1;
            game.GainDb = -6;
        }, false);
        ApplyAudioMixer(manager, queue, muted, delegate(Window dialog, AudioMixerRow game, AudioMixerRow voice)
        {
            game.Muted = true;
            voice.Muted = true;
        }, false);
        ApplyAudioMixer(manager, queue, balanced, delegate(Window dialog, AudioMixerRow game, AudioMixerRow voice)
        {
            game.GainDb = -6;
            voice.GainDb = -6;
        }, false);

        var clipSettings = typeof(VideoClip).GetProperty("CustomAudio", internalInstance);
        if (mixed.AudioMixSummary != "Mixed" || separate.AudioMixSummary != "Separate")
            throw new Exception("Applying mixer settings did not update the clip.");
        var sessionClip = assembly.GetType("JVTWpf.SessionClip", true);
        object sessionEntry = sessionClip.GetMethod("FromClip", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { separate });
        var restored = (VideoClip)sessionClip.GetMethod("ToClip", internalInstance).Invoke(sessionEntry, new object[0]);
        if (restored.AudioMixSummary != "Separate" || clipSettings.GetValue(restored) == null)
            throw new Exception("Mixer settings did not survive the editing session model.");

        ((ComboBox)manager.FindName("presetPicker")).SelectedItem = "Custom";
        ((ComboBox)manager.FindName("comboBoxResolution")).Text = "320x240";
        ((ComboBox)manager.FindName("comboBoxFPS")).Text = "24";
        ((ComboBox)manager.FindName("comboBoxBitrate")).Text = "1000";
        ((ComboBox)manager.FindName("comboBoxFileSizeMax")).Text = "1";
        var type = assembly.GetType("JVTWpf.AudioMixer", true);
        var probe = type.GetMethod("Probe", BindingFlags.Static | BindingFlags.NonPublic);
        var probeArgs = System.Threading.CancellationToken.None;
        var export = typeof(ClipsManager).GetMethod("ExportCurrentAsync", internalInstance);
        separate.Merge = true;
        var rejected = (Task)export.Invoke(manager, new object[] { true });
        WaitForDispatcher(() => rejected.IsCompleted);
        try { rejected.GetAwaiter().GetResult(); throw new Exception("Multi-track merged export was accepted."); }
        catch (InvalidDataException ex) { if (!ex.Message.Contains("merged videos need one audio track")) throw; }
        separate.Merge = false;

        var exportTask = (Task)export.Invoke(manager, new object[] { true });
        WaitForDispatcher(() => exportTask.IsCompleted);
        exportTask.GetAwaiter().GetResult();
        var folder = AppPaths.Output;
        string mixedPath = Path.Combine(folder, mixed.OutputName);
        string separatePath = Path.Combine(folder, separate.OutputName);
        string mutedPath = Path.Combine(folder, muted.OutputName);
        string bothPath = Path.Combine(folder, balanced.OutputName);
        foreach (var item in new[] { mixedPath, separatePath, mutedPath, bothPath })
            if (!File.Exists(item) || new FileInfo(item).Length > 1048576L)
                throw new Exception("Mixer export was missing or exceeded the cap: " + item);
        if (((Array)probe.Invoke(null, new object[] { mixedPath, probeArgs })).Length != 1 ||
            ((Array)probe.Invoke(null, new object[] { separatePath, probeArgs })).Length != 2 ||
            ((Array)probe.Invoke(null, new object[] { mutedPath, probeArgs })).Length != 0 ||
            ((Array)probe.Invoke(null, new object[] { bothPath, probeArgs })).Length != 1)
            throw new Exception("Mix, separate track, or video-only export had the wrong audio stream count.");

        string previewPath = Path.Combine(Environment.CurrentDirectory, "mixer-preview.wav");
        File.WriteAllBytes(previewPath, preview);
        double previewGame = AudioStrength(ffmpeg, previewPath, 0, 250);
        double mixedGame = AudioStrength(ffmpeg, mixedPath, 0, 250);
        if (mixedGame < 100 || Math.Abs(mixedGame / previewGame - 1) > 0.15 ||
            AudioStrength(ffmpeg, mixedPath, 0, 1000) > mixedGame * 0.06 ||
            AudioStrength(ffmpeg, separatePath, 0, 250) < 100 ||
            AudioStrength(ffmpeg, separatePath, 1, 1000) < 100 ||
            AudioStrength(ffmpeg, bothPath, 0, 250) < 100 ||
            AudioStrength(ffmpeg, bothPath, 0, 1000) < 100)
            throw new Exception("Decoded output did not match the preview, mute/solo, or separate settings.");
        var missing = FastClip(mutedPath, "mixer-missing-track.mp4", 0, 0.8, false);
        clipSettings.SetValue(missing, clipSettings.GetValue(mixed));
        clips.Clear();
        clips.Add(missing);
        var missingTask = (Task)export.Invoke(manager, new object[] { true });
        WaitForDispatcher(() => missingTask.IsCompleted);
        try { missingTask.GetAwaiter().GetResult(); throw new Exception("A missing enabled track was ignored."); }
        catch (InvalidDataException ex) { if (!ex.Message.Contains("enabled audio track is missing")) throw; }
        if (File.Exists(Path.Combine(folder, missing.OutputName)) ||
            !System.Linq.Enumerable.SequenceEqual(sourceBytes, File.ReadAllBytes(source)))
            throw new Exception("Audio mixing changed the original file or published a missing-track result.");
        manager.Close();
        Console.WriteLine("Audio mixer verified: named mono/stereo streams, rendered preview, gain/mute/solo, mixed+separate audio, no audio, and missing-track rejection.");
    }

    private static byte[] ApplyAudioMixer(ClipsManager manager, DataGrid queue, VideoClip clip,
        Action<Window, AudioMixerRow, AudioMixerRow> configure, bool render)
    {
        queue.SelectedItem = clip;
        bool applied = false;
        byte[] preview = null;
        Exception error = null;
        var timeout = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (s, e) =>
        {
            var dialog = System.Linq.Enumerable.FirstOrDefault(
                System.Linq.Enumerable.Cast<Window>(Application.Current.Windows), w => w.Title == "Audio mixer");
            if (dialog == null)
            {
                if (timeout.Elapsed.TotalSeconds > 25) { timer.Stop(); error = new Exception("Mixer did not open."); }
                return;
            }
            timer.Stop();
            try
            {
                var rows = (DataGrid)dialog.FindName("trackRows");
                if (rows.Items.Count != 2) throw new Exception("The mixer did not probe both audio tracks.");
                configure(dialog, (AudioMixerRow)rows.Items[0], (AudioMixerRow)rows.Items[1]);
                if (render)
                {
                    var method = dialog.GetType().GetMethod("RenderCurrentPreviewAsync", BindingFlags.Instance | BindingFlags.NonPublic);
                    var renderTask = (Task<byte[]>)method.Invoke(dialog, new object[0]);
                    WaitForDispatcher(() => renderTask.IsCompleted);
                    preview = renderTask.GetAwaiter().GetResult();
                    if (preview.Length < 4096) throw new Exception("The preview produced no WAV samples.");
                }
                ClickHistoryButton(dialog, "mixApply");
                if (dialog.IsVisible) throw new Exception("The mixer did not accept valid settings.");
                applied = true;
            }
            catch (Exception ex) { error = ex; dialog.Close(); }
        };
        timer.Start();
        ClickHistoryButton(manager, "audioMixerButton");
        WaitForDispatcher(() => (applied && ((Button)manager.FindName("audioMixerButton")).IsEnabled) || error != null);
        timer.Stop();
        if (error != null) throw error;
        return preview;
    }

    private static void TestAudioRedaction(string dir)
    {
        string ffmpeg = Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe");
        string scratch = Path.Combine(Environment.CurrentDirectory, "redaction-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            string source = Path.Combine(scratch, "Audio privacy test.mkv");
            RunFfmpeg(ffmpeg, "-y -f lavfi -i testsrc2=s=320x240:r=24 -f lavfi -i sine=f=250:r=48000 " +
                "-f lavfi -i sine=f=580:r=48000 -map 0:v:0 -map 1:a:0 -map 2:a:0 -t 4 -c:v libx264 -c:a pcm_s16le " +
                "-metadata:s:a:0 title=Game -metadata:s:a:1 title=Voice " + "\"" + source + "\"");
            byte[] original = File.ReadAllBytes(source);
            var clip = FastClip(source, "audited-redaction.mp4", .4, 3.4, false);
            var streams = AudioMixer.Probe(source, CancellationToken.None);
            long Ticks(double s) => TimeSpan.FromSeconds(s).Ticks;
            var ranges = new List<AudioRedaction>
            {
                new AudioRedaction { Stream = streams[1].Index, From = Ticks(.9), To = Ticks(1.5) },
                new AudioRedaction { Stream = streams[1].Index, From = Ticks(1.8), To = Ticks(2.4), Bleep = true }
            };
            var edit = new AudioRedactionWindow(clip, streams[1].Index, "Voice", ranges);
            edit.Show();
            CapturePresetWindow(edit, "jvt-issue-133.png");
            edit.Close();
            clip.CustomAudio = new AudioMix { Separate = true, LimitPeaks = false, Redactions = ranges,
                Tracks = streams.Select(s => new AudioTrackMix { Stream = s.Index }).ToList() };
            var preset = ExportPresets.Defaults().Items.First();
            var session = EditingSession.Capture(new[] { clip }, null, TimeSpan.Zero, preset);
            string sessionFile = Path.Combine(scratch, "private-edit.jvt.json");
            session.Save(sessionFile);
            var loaded = EditingSession.Load(sessionFile).Clips.Single().ToClip();
            if (session.Version != 2 || loaded.CustomAudio.Redactions.Count != 2 ||
                !loaded.CustomAudio.Redactions[1].Bleep || loaded.CustomAudio.Redactions[0].From != Ticks(.9))
                throw new Exception("Timed redaction did not survive the session round trip.");
            var names = new HashSet<string>();
            var split = ClipRangeEditing.Split(loaded, TimeSpan.FromSeconds(.8), names);
            var fragment = split.Last();
            if (fragment.CustomAudio.Redactions == loaded.CustomAudio.Redactions ||
                fragment.CustomAudio.Redactions[0].From != Ticks(.9) ||
                string.IsNullOrEmpty(FastStreamCopy.EncodingReason(fragment, 0)))
                throw new Exception("Splitting moved protected source audio, shared range state, or allowed stream-copy.");

            var results = new FFmpegEncoder(new ObservableCollection<VideoClip> { clip })
                { OutputFolderOverride = scratch }.Encode(320, 240, 1200, 24, false, 0, true);
            string encoded = results.Single().Path;
            double Voice(string path, int track, double start) => AudioStrength(ffmpeg, path, track, 580, start, .20);
            double Game(string path, int track, double start) => AudioStrength(ffmpeg, path, track, 250, start, .20);
            double Bleep(string path, int track, double start) => AudioStrength(ffmpeg, path, track, 1000, start, .20);
            if (Voice(encoded, 1, .12) < 500 || Voice(encoded, 1, .62) > 40 ||
                Voice(encoded, 1, 1.53) > 40 || Bleep(encoded, 1, 1.53) < 500 ||
                Game(encoded, 0, .62) < 500 || Game(encoded, 0, 1.53) < 500)
                throw new Exception("Decoded separate-track export leaked target audio or modified the unaffected track.");

            clip.CustomAudio.Separate = false;
            var webm = new FFmpegEncoder(new ObservableCollection<VideoClip> { clip })
                { OutputFolderOverride = scratch, WebM = true }.Encode(320, 240, 1200, 24, false, 0, false).Single().Path;
            CheckWebM(Path.Combine(dir, @"ffmpeg\encoder\ffprobe.exe"), webm, true, 3.0);
            if (Voice(webm, 0, .12) < 450 || Voice(webm, 0, .62) > 65 ||
                Voice(webm, 0, 1.53) > 65 || Bleep(webm, 0, 1.53) < 450 ||
                Game(webm, 0, .62) < 450 || Game(webm, 0, 1.53) < 450)
                throw new Exception("WebM output leaked the redacted source track or removed unaffected audio.");

            fragment.Effects = new VideoEffects { Speed = 1.25 };
            var next = FastClip(source, "redaction-following.mp4", 2.5, 3.4, true);
            fragment.Merge = next.Merge = true;
            fragment.Encode = next.Encode = false;
            var pair = new ObservableCollection<VideoClip> { fragment, next };
            var reelFolder = Path.Combine(scratch, "reel");
            // Refuse to silently drop the separate redacted stream for a reel.
            ExpectInstallFailure(() => new FFmpegEncoder(pair) { OutputFolderOverride = reelFolder }
                .Encode(320, 240, 1200, 24, false, 0, true), typeof(InvalidDataException));
            if (Directory.EnumerateFiles(reelFolder).Any())
                throw new Exception("A rejected separate-track merge still published a reel.");

            // This reel explicitly mixes both tracks on every source clip.
            // Otherwise a fast copy of an untouched source may keep two tracks,
            // which the accurate single-track merge correctly refuses to drop.
            fragment.CustomAudio.Separate = false;
            next.CustomAudio = new AudioMix
            {
                Tracks = streams.Select(s => new AudioTrackMix { Stream = s.Index }).ToList()
            };
            var merged = new FFmpegEncoder(pair) { OutputFolderOverride = reelFolder }
                .Encode(320, 240, 1200, 24, false, 0, true).Single().Path;
            // Original 0.9–1.5 mute moves to 0.08–0.56; use its interior after re-encoding.
            if (Voice(merged, 0, .18) > 55 || Game(merged, 0, .18) < 400 ||
                Voice(merged, 0, .94) > 60 || Bleep(merged, 0, .94) < 400)
                throw new Exception("The mixed-speed merge did not honor source-anchored redaction.");

            var preview = new RenderedPreview(new[] { clip }, preset, null, false, null, .58, .50, false);
            string rendered = preview.Run(Path.Combine(scratch, "preview"), CancellationToken.None, _ => { });
            if (Voice(rendered, 0, .10) > 45 || Game(rendered, 0, .10) < 500)
                throw new Exception("Rendered preview differs from the redacted export graph.");

            int badStream = streams.Last().Index + 50;
            clip.CustomAudio.Tracks.Add(new AudioTrackMix { Stream = badStream, Muted = true });
            clip.CustomAudio.Redactions.Add(new AudioRedaction { Stream = badStream, From = Ticks(.9), To = Ticks(1.5) });
            clip.OutputName = "redaction-missing-track.mp4";
            ExpectInstallFailure(() => new FFmpegEncoder(new ObservableCollection<VideoClip> { clip })
                { OutputFolderOverride = scratch }.Encode(320, 240, 1200, 24, false, 0, true), typeof(InvalidDataException));
            if (File.Exists(Path.Combine(scratch, clip.OutputName)) || !original.SequenceEqual(File.ReadAllBytes(source)))
                throw new Exception("Invalid audio redaction published a file or changed the source.");
        }
        finally { Directory.Delete(scratch, true); }
        Console.WriteLine("Timed audio redaction verified from real decoded MP4 and WebM exports: mute, replacing bleep, unaffected track, trim/speed/merge, processed preview, session, and no publication for a missing track.");
    }

    private static double AudioStrength(string ffmpeg, string source, int stream, double frequency, double start = 0.1, double length = 0.5)
    {
        string raw = Path.Combine(Environment.CurrentDirectory, "mixer-analysis.raw");
        RunFfmpeg(ffmpeg, "-y -i \"" + source + "\" -map 0:a:" + stream +
            " -ss " + VideoEffects.N(start) + " -t " + VideoEffects.N(length) + " -ar 48000 -ac 1 -c:a pcm_s16le -f s16le \"" + raw + "\"");
        var samples = File.ReadAllBytes(raw);
        if (samples.Length != (int)Math.Round(96000 * length)) throw new Exception("The audio signal was too short to analyze.");
        double sin = 0, cos = 0;
        for (int i = 0; i < samples.Length / 2; i++)
        {
            var sample = BitConverter.ToInt16(samples, i * 2);
            var phase = 2 * Math.PI * frequency * i / 48000;
            sin += sample * Math.Sin(phase);
            cos += sample * Math.Cos(phase);
        }
        return Math.Sqrt(sin * sin + cos * cos) / (samples.Length / 4.0);
    }

    private static void TestPlaybackArchitecture(string dir)
    {
        const BindingFlags staticInternal = BindingFlags.Static | BindingFlags.NonPublic;
        var runtime = typeof(VideoClip).Assembly.GetType("JVTWpf.FFmpegRuntime", true);
        var matches = runtime.GetMethod("PlaybackMachineMatches", staticInternal);
        var dll = Path.Combine(dir, "ffmpeg", FlyleafRuntime.FolderName, "avcodec-63.dll");
        if (!(bool)matches.Invoke(null, new object[] { dll, true }) ||
            (bool)matches.Invoke(null, new object[] { dll, false }))
            throw new Exception("Playback ABI guard did not distinguish the x64 DLL from x86.");
        string invalid = Path.Combine(Environment.CurrentDirectory, "test-not-a-pe.dll");
        File.WriteAllBytes(invalid, new byte[64]);
        try
        {
            if ((bool)matches.Invoke(null, new object[] { invalid, true }))
                throw new Exception("Playback ABI guard accepted a non-PE file.");
        }
        finally { File.Delete(invalid); }
        Console.WriteLine("Playback architecture gate accepted x64 and rejected wrong or invalid native binaries.");
    }

    private static void TestPortableSetup(string sample)
    {
        const BindingFlags staticInternal = BindingFlags.Static | BindingFlags.NonPublic;
        var assembly = typeof(VideoClip).Assembly;
        var paths = assembly.GetType("JVTWpf.AppPaths", true);
        string root = AppDomain.CurrentDomain.BaseDirectory;
        string marker = Path.Combine(root, "JVT.portable");
        if (File.Exists(marker)) throw new Exception("Test expected an unmarked application build.");
        var config = paths.GetProperty("Settings", staticInternal);
        var before = (string)config.GetValue(null);
        string knownVideos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        string installedOutput = string.IsNullOrEmpty(knownVideos) ? Path.Combine(before, "videos") : Path.Combine(knownVideos, "JVT");
        if (!string.Equals(AppPaths.Output, installedOutput, StringComparison.OrdinalIgnoreCase) ||
            AppPaths.Output.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new Exception("Installed mode did not keep default output outside the application folder.");
        File.WriteAllText(marker, "temporary portable test marker");
        try
        {
            if ((string)config.GetValue(null) != Path.Combine(root, "settings") ||
                (string)paths.GetProperty("Output", staticInternal).GetValue(null) != Path.Combine(root, "videos") ||
                string.Equals(Environment.CurrentDirectory, root, StringComparison.OrdinalIgnoreCase))
                throw new Exception("Portable paths did not resolve independently of the working directory.");
        }
        finally { File.Delete(marker); }
        if ((string)config.GetValue(null) != before || AppPaths.Output != installedOutput)
            throw new Exception("Removing the marker did not restore the normal settings and export folders.");

        string spaced = Path.Combine(Environment.CurrentDirectory, "test recording with spaces.mp4");
        File.Copy(sample, spaced, true);
        var startup = paths.GetMethod("StartupRecording", staticInternal);
        if ((string)startup.Invoke(null, new object[] { new[] { "--open", spaced } }) != spaced)
            throw new Exception("Startup command did not accept a single path containing spaces.");

        var explorer = assembly.GetType("JVTWpf.ExplorerIntegration", true);
        var install = explorer.GetMethod("Install", staticInternal);
        var remove = explorer.GetMethod("Remove", staticInternal);
        var registered = explorer.GetMethod("RegisteredCopy", staticInternal);
        string sandbox = @"Software\JVT-Shell-Test-" + Guid.NewGuid().ToString("N");
        string executable = Path.Combine(Environment.CurrentDirectory, "Portable directory with spaces", "JVTWpf.exe");
        try
        {
            using (var registry = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(sandbox))
            {
                using (var foreign = registry.CreateSubKey(@"Applications\JVTWpf.exe"))
                    foreign.SetValue("Owner", "Not JVT");
                try
                {
                    install.Invoke(null, new object[] { registry, executable });
                    throw new Exception("Explorer integration overwrote a foreign registration.");
                }
                catch (TargetInvocationException ex) { if (!(ex.InnerException is InvalidOperationException)) throw; }
                registry.DeleteSubKeyTree(@"Applications\JVTWpf.exe");
                install.Invoke(null, new object[] { registry, executable });
                const string commandKey = @"SystemFileAssociations\video\shell\JVT.Open\command";
                string command;
                using (var direct = registry.OpenSubKey(commandKey))
                    command = direct.GetValue("") as string;
                if (command != "\"" + executable + "\" --open \"%1\"" ||
                    (string)registered.Invoke(null, new object[] { registry }) != executable)
                    throw new Exception("The actual per-user registry entry did not quote both paths.");
                remove.Invoke(null, new object[] { registry, executable + ".old" });
                if ((string)registered.Invoke(null, new object[] { registry }) != executable)
                    throw new Exception("A different portable copy removed this registration.");
                remove.Invoke(null, new object[] { registry, executable });
                using (var direct = registry.OpenSubKey(commandKey))
                    if (direct != null || registered.Invoke(null, new object[] { registry }) != null)
                        throw new Exception("Explorer integration did not remove the two owned entries.");
            }
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(sandbox, false); }
        var dialog = (Window)Activator.CreateInstance(assembly.GetType("JVTWpf.ExplorerSetupWindow", true), true);
        CapturePresetWindow(dialog, "jvt-portable-explorer.png");
        dialog.Close();
        Console.WriteLine("Portable paths and per-user Explorer registration verified, including quoting, collision protection and clean removal.");
    }

    private static void TestAnimatedExports(string dir, string sample)
    {
        const BindingFlags nonpublic = BindingFlags.Instance | BindingFlags.NonPublic;
        var clip = FastClip(sample, "loop-reaction.mp4", 0.1, 0.75, false);
        var source = File.ReadAllBytes(sample);
        var manager = OpenPresetManager(new ObservableCollection<VideoClip> { clip },
            Path.Combine(Environment.CurrentDirectory, "animation-tests", "export-presets.json"));
        manager.Show();
        var grid = (DataGrid)manager.FindName("dataGridClips");
        grid.SelectedItem = clip;
        var assembly = typeof(VideoClip).Assembly;
        var type = assembly.GetType("JVTWpf.AnimationOptions", true);
        var probe = type.GetMethod("HasAnimatedWebP", BindingFlags.Static | BindingFlags.NonPublic);
        if ((bool)probe.Invoke(null, new object[] { " V..... libwebp still encoder" }) ||
            !(bool)probe.Invoke(null, new object[] { " V..... libwebp_anim animation encoder" }))
            throw new Exception("Animated WebP encoder probe accepted a still encoder or rejected animation.");
        var windowType = assembly.GetType("JVTWpf.AnimationWindow", true);
        var noWebP = (Window)Activator.CreateInstance(windowType, nonpublic, null, new object[] { clip, false }, null);
        ((ComboBox)noWebP.FindName("animFormat")).SelectedIndex = 1;
        if (((Button)noWebP.FindName("animQueue")).IsEnabled ||
            !((TextBlock)noWebP.FindName("animStatus")).Text.Contains("no animated WebP"))
            throw new Exception("Missing WebP encoder was not visible in the actual dialog.");
        ((ComboBox)noWebP.FindName("animFormat")).SelectedIndex = 0;
        ((TextBox)noWebP.FindName("animFps")).Text = "2";
        if (((Button)noWebP.FindName("animQueue")).IsEnabled)
            throw new Exception("An animation shorter than two frames was not rejected.");
        noWebP.Close();

        string folder = AppPaths.Output;
        byte[] existing = { 7, 11, 15 };
        File.WriteAllBytes(Path.Combine(folder, "loop-reaction.gif"), existing);
        var gif = QueueAnimation(manager, false);
        if (gif.State != "Completed") throw new Exception("GIF export failed: " + gif.Details);
        var gifPath = Path.Combine(folder, "loop-reaction (2).gif");
        var gifBytes = File.ReadAllBytes(gifPath);
        var marker = System.Text.Encoding.ASCII.GetString(gifBytes).IndexOf("NETSCAPE2.0", StringComparison.Ordinal);
        if (marker < 0 || BitConverter.ToUInt16(gifBytes, marker + 13) != 0 ||
            BitConverter.ToUInt16(gifBytes, 6) != 160 || BitConverter.ToUInt16(gifBytes, 8) != 96 ||
            !System.Linq.Enumerable.SequenceEqual(existing, File.ReadAllBytes(Path.Combine(folder, "loop-reaction.gif"))))
            throw new Exception("GIF dimensions, endless loop, or collision protection were wrong.");
        RunFfmpeg(Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe"), "-i \"" + gifPath + "\" -map 0:v:0 -f null NUL");

        var webp = QueueAnimation(manager, true);
        if (webp.State != "Completed") throw new Exception("WebP export failed: " + webp.Details);
        string webpPath = Path.Combine(folder, "loop-reaction.webp");
        var webpBytes = File.ReadAllBytes(webpPath);
        int chunks = 0, loop = -1, width = 0, height = 0;
        if (System.Text.Encoding.ASCII.GetString(webpBytes, 0, 4) != "RIFF" ||
            System.Text.Encoding.ASCII.GetString(webpBytes, 8, 4) != "WEBP")
            throw new Exception("WebP output did not have a WebP container.");
        for (int i = 12; i + 8 <= webpBytes.Length;)
        {
            string tag = System.Text.Encoding.ASCII.GetString(webpBytes, i, 4);
            var length = BitConverter.ToInt32(webpBytes, i + 4);
            if (length < 0 || (long)i + 8 + length > webpBytes.Length) throw new Exception("Invalid WebP chunk.");
            if (tag == "ANIM" && length >= 6) loop = BitConverter.ToUInt16(webpBytes, i + 12);
            if (tag == "ANMF") chunks++;
            if (tag == "VP8X" && length >= 10)
            {
                width = 1 + webpBytes[i + 12] + (webpBytes[i + 13] << 8) + (webpBytes[i + 14] << 16);
                height = 1 + webpBytes[i + 15] + (webpBytes[i + 16] << 8) + (webpBytes[i + 17] << 16);
            }
            i += 8 + length + (length & 1);
        }
        if (chunks < 2 || loop != 1 || width != 160 || height != 96 || webpBytes.LongLength > 1048576 ||
            !System.Linq.Enumerable.SequenceEqual(source, File.ReadAllBytes(sample)))
            throw new Exception("WebP short animation, dimensions, play-once setting, cap, or source protection failed.");
        var outputProperty = (IList)typeof(ExportJob).GetField("Outputs", nonpublic).GetValue(webp);
        var result = outputProperty[0];
        if ((long)result.GetType().GetProperty("Bytes").GetValue(result) != webpBytes.LongLength)
            throw new Exception("The animation result did not report the actual file size.");
        var activeJobs = typeof(ClipsManager).GetProperty("IsExporting", nonpublic);
        WaitForDispatcher(() => !(bool)activeJobs.GetValue(manager), "the animation queue to settle");
        manager.Close();
        Console.WriteLine("Animated exports verified: actual GIF palette, GIF/WebP loop metadata, short WebP frames, encoder unavailable UI, collision protection, and verified size.");
    }

    private static ExportJob QueueAnimation(ClipsManager manager, bool webp)
    {
        Exception error = null;
        bool queued = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (s, e) =>
        {
            var dialog = System.Linq.Enumerable.FirstOrDefault(
                System.Linq.Enumerable.Cast<Window>(Application.Current.Windows), w => w.Title == "Animated export");
            if (dialog == null) return;
            timer.Stop();
            try
            {
                ((ComboBox)dialog.FindName("animFormat")).SelectedIndex = webp ? 1 : 0;
                ((TextBox)dialog.FindName("animSeconds")).Text = "0.5";
                ((TextBox)dialog.FindName("animWidth")).Text = "160";
                ((TextBox)dialog.FindName("animHeight")).Text = "96";
                ((TextBox)dialog.FindName("animFps")).Text = "12";
                ((CheckBox)dialog.FindName("animLoop")).IsChecked = !webp;
                ((TextBox)dialog.FindName("animCap")).Text = webp ? "1" : "0";
                if (webp) CapturePresetWindow(dialog, "jvt-animated-exports.png");
                var queueButton = (Button)dialog.FindName("animQueue");
                if (!queueButton.IsEnabled) throw new Exception(((TextBlock)dialog.FindName("animStatus")).Text);
                ClickHistoryButton(dialog, "animQueue");
                if (dialog.IsVisible) throw new Exception("Animation dialog did not submit.");
                queued = true;
            }
            catch (Exception ex) { error = ex; dialog.Close(); }
        };
        timer.Start();
        ClickHistoryButton(manager, "animationClipButton");
        try { WaitForDispatcher(() => error != null || (queued && ((Button)manager.FindName("animationClipButton")).IsEnabled),
            "the animation settings and queue submission"); }
        finally { timer.Stop(); }
        if (error != null) throw error;
        var window = System.Linq.Enumerable.Single(
            System.Linq.Enumerable.Cast<Window>(Application.Current.Windows), w => w.Title == "Export queue");
        var rows = (DataGrid)window.FindName("jobRows");
        var job = (ExportJob)rows.Items[rows.Items.Count - 1];
        WaitForDispatcher(() => job.State == "Completed" || job.State == "Failed", "the animated export worker");
        return job;
    }

    private static void TestPrivacyMaskOutput(string dir)
    {
        const BindingFlags all = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var assembly = typeof(VideoClip).Assembly;
        var maskType = assembly.GetType("JVTWpf.PrivacyMask", true);
        var fxType = assembly.GetType("JVTWpf.VideoEffects", true);
        var masks = Array.CreateInstance(maskType, 3);
        string[] labels = { "Blur", "Pixelate", "Solid" };
        for (int i = 0; i < labels.Length; i++)
            masks.SetValue(Activator.CreateInstance(maskType, all, null, new object[] { .11d, .17d, .62d, .53d, .2d, .5d, labels[i], 20 }, null), i);
        var fx = Activator.CreateInstance(fxType, true);
        fxType.GetProperty("Masks", all).SetValue(fx, masks, null);
        if ((bool)fxType.GetProperty("IsIdentity", all).GetValue(fx, null))
            throw new Exception("Privacy masks must disable fast stream copy.");
        fxType.GetProperty("Speed", all).SetValue(fx, 2d, null);
        fxType.GetMethod("Validate", all).Invoke(fx, new object[0]);
        var clone = (Array)fxType.GetProperty("Masks", all).GetValue(fx, null);
        clone.SetValue(null, 0);
        if (((Array)fxType.GetProperty("Masks", all).GetValue(fx, null)).GetValue(0) == null)
            throw new Exception("Mask arrays were not copied across export snapshots.");

        string tmp = Path.Combine(Path.GetTempPath(), "JVT masks " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            string path = Path.Combine(tmp, "effects.jvt.json");
            var clip = new VideoClip { filePath = Path.Combine(tmp, "recording.mp4"), OutputName = "mask.mp4",
                Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(2), Encode = true };
            typeof(VideoClip).GetProperty("Effects", all).SetValue(clip, fx, null);
            var presets = assembly.GetType("JVTWpf.ExportPresets", true);
            var defaults = presets.GetMethod("Defaults", all).Invoke(null, new object[0]);
            var preset = ((IList)presets.GetProperty("Items", all).GetValue(defaults, null))[0];
            var sessions = assembly.GetType("JVTWpf.EditingSession", true);
            var editing = sessions.GetMethod("Capture", all).Invoke(null, new object[] { new[] { clip }, clip, TimeSpan.Zero, preset });
            sessions.GetMethod("Save", all).Invoke(editing, new object[] { path });
            var loaded = sessions.GetMethod("Load", all).Invoke(null, new object[] { path });
            var savedClips = (IList)sessions.GetProperty("Clips", all).GetValue(loaded, null);
            var restored = (VideoClip)savedClips[0].GetType().GetMethod("ToClip", all).Invoke(savedClips[0], new object[0]);
            var restoredFx = typeof(VideoClip).GetProperty("Effects", all).GetValue(restored, null);
            if (((Array)fxType.GetProperty("Masks", all).GetValue(restoredFx, null)).Length != 3)
                throw new Exception("Mask settings did not survive session round trip.");
            string graph = (string)fxType.GetMethod("VideoGraph", all).Invoke(restoredFx, new object[] { 2d, "scale=160:96", 96, null });
            string rgb = Path.Combine(tmp, "pixels.rgb");
            RunFfmpeg(Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe"),
                "-y -f lavfi -i color=red:s=160x96:r=20:d=2 -vf \"" + graph + ",fps=10\" -an -c:v rawvideo -threads:v 1 -pix_fmt rgb24 -f rawvideo \"" + rgb + "\"");
            byte[] data = File.ReadAllBytes(rgb);
            int bytesPerFrame = 160 * 96 * 3;
            int center = (48 * 160 + 48) * 3;
            if (data.Length < 7 * bytesPerFrame || data[center] < 180 || data[bytesPerFrame * 3 + center] > 45 ||
                data[bytesPerFrame * 3] < 180 || data[bytesPerFrame * 6 + center] < 180)
                throw new Exception("Timed render did not cover the expected pixels in the expected output interval.");
            Console.WriteLine("Privacy masks verified through FFmpeg: overlap, timed bounds after speed, red outside, black inside and saved-session round trip.");
        }
        finally { Directory.Delete(tmp, true); }
    }

    private static void CapturePrivacyMaskEditor(Window effects)
    {
        Exception error = null;
        bool passed = false;
        int visits = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (s, e) =>
        {
            Window dialog = null;
            foreach (Window entry in Application.Current.Windows)
                if (entry.Title == "Privacy masks") { dialog = entry; break; }
            visits++;
            if (dialog == null)
            {
                if (visits > 80) timer.Stop();
                return;
            }
            timer.Stop();
            try
            {
                ClickHistoryButton(dialog, "addPrivacyMask");
                if (((Canvas)dialog.FindName("privacyMaskPreview")).Children.Count < 2)
                    throw new Exception("Mask preview did not display the editable rectangle and its handle.");
                CapturePresetWindow(dialog, "jvt-issue-51.png");
                dialog.Close();
                passed = true;
            }
            catch (Exception ex) { error = ex; dialog.Close(); }
        };
        timer.Start();
        try { ClickHistoryButton(effects, "fxMasks"); }
        finally { timer.Stop(); }
        if (error != null) throw error;
        if (!passed) throw new Exception("Privacy mask settings did not open.");
    }

    private static void TestClipTransformOutput(string dir)
    {
        const BindingFlags all = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var assembly = typeof(VideoClip).Assembly;
        var keyType = assembly.GetType("JVTWpf.TransformKeyframe", true);
        var transformType = assembly.GetType("JVTWpf.ClipTransform", true);
        var fxType = assembly.GetType("JVTWpf.VideoEffects", true);
        var keys = Array.CreateInstance(keyType, 2);
        keys.SetValue(Activator.CreateInstance(keyType, all, null, new object[] { 0d, 2d, 0d, .5d }, null), 0);
        keys.SetValue(Activator.CreateInstance(keyType, all, null, new object[] { 1d, 2.5d, 1d, .5d }, null), 1);
        var transform = Activator.CreateInstance(transformType, all, null, new object[] { keys, true }, null);
        var quarter = transformType.GetMethod("Evaluate", all).Invoke(transform, new object[] { .25d });
        if (Math.Abs((double)keyType.GetProperty("X", all).GetValue(quarter, null) - .15625) > .00001)
            throw new Exception("Zoom framing ease interpolation did not match the preview.");
        var fx = Activator.CreateInstance(fxType, true);
        fxType.GetProperty("Transform", all).SetValue(fx, transform, null);
        if ((bool)fxType.GetProperty("IsIdentity", all).GetValue(fx, null))
            throw new Exception("Zoom framing did not require accurate encoding.");
        fxType.GetProperty("Speed", all).SetValue(fx, 2d, null);

        string temp = Path.Combine(Path.GetTempPath(), "JVT framing " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var clip = new VideoClip { filePath = Path.Combine(temp, "recording.mp4"), OutputName = "zoom.mp4",
                Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(4), Encode = true };
            typeof(VideoClip).GetProperty("Effects", all).SetValue(clip, fx, null);
            var presets = assembly.GetType("JVTWpf.ExportPresets", true);
            var defaults = presets.GetMethod("Defaults", all).Invoke(null, new object[0]);
            var preset = ((IList)presets.GetProperty("Items", all).GetValue(defaults, null))[0];
            var sessions = assembly.GetType("JVTWpf.EditingSession", true);
            string settings = Path.Combine(temp, "zoom.jvt.json");
            var editing = sessions.GetMethod("Capture", all).Invoke(null, new object[] { new[] { clip }, clip, TimeSpan.Zero, preset });
            sessions.GetMethod("Save", all).Invoke(editing, new object[] { settings });
            var loaded = sessions.GetMethod("Load", all).Invoke(null, new object[] { settings });
            var savedClips = (IList)sessions.GetProperty("Clips", all).GetValue(loaded, null);
            var reopened = (VideoClip)savedClips[0].GetType().GetMethod("ToClip", all).Invoke(savedClips[0], new object[0]);
            var restored = typeof(VideoClip).GetProperty("Effects", all).GetValue(reopened, null);
            var rt = fxType.GetProperty("Transform", all).GetValue(restored, null);
            if (((Array)transformType.GetProperty("Keyframes", all).GetValue(rt, null)).Length != 2)
                throw new Exception("Framing keyframes did not survive a saved session.");

            string graph = (string)fxType.GetMethod("VideoGraphWithCanvas", all).Invoke(restored,
                new object[] { 4d, "scale=96:160", 96, 160, null });
            string rgb = Path.Combine(temp, "zoom.rgb");
            RunFfmpeg(Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe"),
                "-y -f lavfi -i color=red:s=96x160:r=20:d=4 -vf \"drawbox=x=48:y=0:w=48:h=160:color=blue:t=fill," +
                graph + ",fps=10\" -an -c:v rawvideo -threads:v 1 -pix_fmt rgb24 -f rawvideo \"" + rgb + "\"");
            byte[] data = File.ReadAllBytes(rgb);
            int bytesPerFrame = 96 * 160 * 3, center = (80 * 96 + 48) * 3;
            if (data.Length != 20 * bytesPerFrame || data[center] < 180 || data[12 * bytesPerFrame + center + 2] < 180 ||
                data[12 * bytesPerFrame + center] > 45)
                throw new Exception("Framing export changed output dimensions or did not pan from red to blue after speed adjustment.");
            Console.WriteLine("Framing verified through FFmpeg: fixed portrait canvas, bounded dynamic zoom/pan, speed-adjusted timing and session reload.");
        }
        finally { Directory.Delete(temp, true); }
    }

    private static void CaptureTransformEditor(Window effects)
    {
        Exception error = null;
        bool passed = false;
        int visits = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (s, e) =>
        {
            Window dialog = null;
            foreach (Window entry in Application.Current.Windows)
                if (entry.Title == "Zoom and pan") { dialog = entry; break; }
            visits++;
            if (dialog == null)
            {
                if (visits > 80) timer.Stop();
                return;
            }
            timer.Stop();
            try
            {
                ((TextBox)dialog.FindName("zoomValue")).Text = "150";
                var preview = (Slider)dialog.FindName("zoomPreviewTime");
                preview.Value = preview.Maximum / 2;
                ClickHistoryButton(dialog, "addTransformKey");
                ((TextBox)dialog.FindName("zoomValue")).Text = "200";
                if (((ListBox)dialog.FindName("transformKeys")).Items.Count != 2 ||
                    !((Button)dialog.FindName("applyTransform")).IsEnabled)
                    throw new Exception("Framing editor could not add a timed keyframe.");
                CapturePresetWindow(dialog, "jvt-issue-50.png");
                dialog.Close();
                passed = true;
            }
            catch (Exception ex) { error = ex; dialog.Close(); }
        };
        timer.Start();
        try { ClickHistoryButton(effects, "fxFraming"); }
        finally { timer.Stop(); }
        if (error != null) throw error;
        if (!passed) throw new Exception("Framing dialog did not open.");
    }

    private static void TestClipEffects(string dir)
    {
        const BindingFlags nonpublic = BindingFlags.Instance | BindingFlags.NonPublic;
        var ffmpeg = Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe");
        var ffprobe = Path.Combine(dir, "ffmpeg", "encoder", "ffprobe.exe");
        string source = Path.Combine(Environment.CurrentDirectory, "effects-source.mp4");
        RunFfmpeg(ffmpeg, "-y -f lavfi -i color=c=blue:s=320x240:r=24 -f lavfi -i sine=f=500:r=48000 " +
            "-t 2 -c:v libx264 -c:a aac \"" + source + "\"");
        byte[] sourceBytes = File.ReadAllBytes(source);
        var clip = FastClip(source, "effects-test.mp4", 0, 2, false);
        var clips = new ObservableCollection<VideoClip> { clip };
        var manager = OpenPresetManager(clips, Path.Combine(Environment.CurrentDirectory, "effects-tests", "export-presets.json"));
        manager.Show();
        ((ComboBox)manager.FindName("presetPicker")).SelectedItem = "Custom";
        ((ComboBox)manager.FindName("comboBoxResolution")).Text = "320x240";
        ((ComboBox)manager.FindName("comboBoxFPS")).Text = "24";
        ((ComboBox)manager.FindName("comboBoxBitrate")).Text = "1000";
        ((CheckBox)manager.FindName("checkBoxFastExport")).IsChecked = true;
        ((DataGrid)manager.FindName("dataGridClips")).SelectedItem = clip;
        Exception error = null;
        bool applied = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (s, e) =>
        {
            var dialog = System.Linq.Enumerable.FirstOrDefault(
                System.Linq.Enumerable.Cast<Window>(Application.Current.Windows), w => w.Title == "Clip effects");
            if (dialog == null) return;
            timer.Stop();
            try
            {
                var speed = (TextBox)dialog.FindName("fxSpeed");
                speed.Text = "5";
                if (((Button)dialog.FindName("fxApply")).IsEnabled) throw new Exception("Invalid speed was accepted.");
                speed.Text = "2";
                foreach (var name in new[] { "fxVideoIn", "fxVideoOut", "fxAudioIn", "fxAudioOut" })
                    ((TextBox)dialog.FindName(name)).Text = "0.75"; // Intentionally overlap on a one-second export.
                ((TextBox)dialog.FindName("fxText")).Text = "Jani's 100%: [%{pts}];";
                ((ComboBox)dialog.FindName("fxPosition")).SelectedItem = "Center";
                ((TextBox)dialog.FindName("fxSize")).Text = "10";
                ((TextBox)dialog.FindName("fxStart")).Text = "0.25";
                ((TextBox)dialog.FindName("fxEnd")).Text = "0.75";
                var slider = (Slider)dialog.FindName("fxPreviewTime");
                slider.Value = 0.1;
                var overlay = (TextBlock)dialog.FindName("fxOverlay");
                if (overlay.Visibility != Visibility.Collapsed) throw new Exception("Overlay appeared before its timer.");
                slider.Value = 0.5;
                if (overlay.Visibility != Visibility.Visible || !overlay.Text.Contains("%{pts}") ||
                    Math.Abs(slider.Maximum - 1) > 0.01)
                    throw new Exception("Overlay preview or speed-adjusted timing was wrong.");
                CapturePresetWindow(dialog, "jvt-clip-effects.png");
                CaptureTransformEditor(dialog);
                CapturePrivacyMaskEditor(dialog);
                ClickHistoryButton(dialog, "fxApply");
                if (dialog.IsVisible) throw new Exception("The effects dialog did not save its settings.");
                applied = true;
            }
            catch (Exception ex) { error = ex; dialog.Close(); }
        };
        timer.Start();
        ClickHistoryButton(manager, "effectsClipButton");
        try { WaitForDispatcher(() => (applied && ((Button)manager.FindName("effectsClipButton")).IsEnabled) || error != null,
            "the per-clip effects dialog"); }
        finally { timer.Stop(); }
        if (error != null) throw error;

        var export = typeof(ClipsManager).GetMethod("ExportCurrentAsync", nonpublic);
        var task = (Task)export.Invoke(manager, new object[] { true });
        WaitForDispatcher(() => task.IsCompleted, "the encoded fades, tempo and text overlay");
        task.GetAwaiter().GetResult();
        var results = (IList)task.GetType().GetProperty("Result").GetValue(task);
        if (!FastMode(results[0]).Contains("effects require encoding"))
            throw new Exception("Effects did not force accurate encoding.");
        string folder = AppPaths.Output;
        string output = Path.Combine(folder, clip.OutputName);
        using (var process = Process.Start(new ProcessStartInfo { FileName = ffprobe,
            Arguments = "-v error -show_entries format=duration -of csv=p=0 \"" + output + "\"",
            UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true }))
        {
            var text = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            double duration = double.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
            if (Math.Abs(duration - 1) > 0.12) throw new Exception("Speed did not shorten the exported clip.");
        }
        byte[] early = ReadEffectFrame(ffmpeg, output, "0.10");
        byte[] middle = ReadEffectFrame(ffmpeg, output, "0.48");
        byte[] late = ReadEffectFrame(ffmpeg, output, "0.88");
        if (CountWhite(early) > 5 || CountWhite(late) > 5 || CountWhite(middle) < 70 ||
            middle[2] < early[2] * 2 || middle[2] < late[2] * 2)
            throw new Exception("Exported video did not show the timed overlay and overlapping fades correctly.");
        double quiet = MeasureEffectAudio(ffmpeg, output, "0.03");
        double loud = MeasureEffectAudio(ffmpeg, output, "0.44");
        if (loud < 200 || quiet > loud * 0.45 || !System.Linq.Enumerable.SequenceEqual(sourceBytes, File.ReadAllBytes(source)) ||
            Directory.GetDirectories(folder, ".jvt-merge-*").Length != 0)
            throw new Exception("Audio fade, retained source, or temporary overlay cleanup failed.");
        manager.Close();
        Console.WriteLine("Clip effects verified: literal special-character overlay, timing, bounded overlapping fades, 2x duration/audio, and untouched original.");
    }

    private static void TestEffectStack(string dir)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags stat = BindingFlags.Static | BindingFlags.NonPublic;
        var assembly = typeof(VideoClip).Assembly;
        var ffmpeg = Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe");
        string source = Path.Combine(Environment.CurrentDirectory, "stack-source.mp4");
        RunFfmpeg(ffmpeg, "-y -f lavfi -i testsrc2=s=320x240:r=24 -t 2 -c:v libx264 -g 24 -pix_fmt yuv420p \"" + source + "\"");
        var clip = FastClip(source, "stack-normal.mp4", 0, 2, false);
        clip.HasAudio = false;
        var historyType = assembly.GetType("JVTWpf.ClipEditHistory", true);
        var history = Activator.CreateInstance(historyType, true);
        typeof(VideoClip).GetProperty("History", hidden).SetValue(clip, history, null);
        var clips = new ObservableCollection<VideoClip> { clip };
        var manager = OpenPresetManager(clips, Path.Combine(Environment.CurrentDirectory, "stack-tests", "export-presets.json"));
        manager.Show();
        ((ComboBox)manager.FindName("presetPicker")).SelectedItem = "Custom";
        ((ComboBox)manager.FindName("comboBoxResolution")).Text = "320x240";
        ((ComboBox)manager.FindName("comboBoxFPS")).Text = "24";
        ((ComboBox)manager.FindName("comboBoxBitrate")).Text = "1000";
        ((DataGrid)manager.FindName("dataGridClips")).SelectedItem = clip;
        var effectsProperty = typeof(VideoClip).GetProperty("Effects", hidden);
        var button = (Button)manager.FindName("effectsClipButton");
        Exception error = null;
        bool applied = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (s, e) =>
        {
            var dialog = Application.Current.Windows.Cast<Window>().FirstOrDefault(w => w.Title == "Clip effects");
            if (dialog == null) return;
            timer.Stop();
            try
            {
                var menu = (ComboBox)dialog.FindName("fxAvailable");
                var list = (ListBox)dialog.FindName("fxStack");
                if (menu.Items.Count != 7) throw new Exception("Bundled FFmpeg did not expose the seven tested effects.");
                menu.SelectedIndex = 0;
                ClickHistoryButton(dialog, "fxAdd");
                ((Slider)dialog.FindName("fxAmount")).Value = 0.25;
                menu.SelectedIndex = 1;
                ClickHistoryButton(dialog, "fxAdd");
                ((Slider)dialog.FindName("fxAmount")).Value = 1.5;
                ClickHistoryButton(dialog, "fxUp");
                if (!object.Equals(list.Items[0], "Contrast")) throw new Exception("Move up did not reorder the stack.");
                ClickHistoryButton(dialog, "fxDown");
                var enabled = (CheckBox)dialog.FindName("fxEnabled");
                enabled.IsChecked = false;
                if (!list.Items[1].ToString().Contains("Bypassed")) throw new Exception("Effect bypass was not shown.");
                enabled.IsChecked = true;
                menu.SelectedIndex = 3;
                ClickHistoryButton(dialog, "fxAdd");
                ClickHistoryButton(dialog, "fxRemove");
                if (list.Items.Count != 2 || !object.Equals(list.Items[0], "Brightness"))
                    throw new Exception("Adding, removing or reordering lost the stack.");
                ((Slider)dialog.FindName("fxPreviewTime")).Value = 0.75;
                ClickHistoryButton(dialog, "fxRender");
                var label = (TextBlock)dialog.FindName("fxPreviewLabel");
                var render = (Button)dialog.FindName("fxRender");
                WaitForDispatcher(() => render.IsEnabled, "stacked FFmpeg frame rendering");
                if (!label.Text.StartsWith("Rendered frame")) throw new Exception("No rendered stack frame: " + label.Text);
                var actual = (BitmapSource)((Image)dialog.FindName("fxImage")).Source;
                if (actual.PixelWidth != 320 || actual.PixelHeight != 240) throw new Exception("Unexpected rendered stack frame dimensions.");
                CapturePresetWindow(dialog, "jvt-issue-74.png");
                ClickHistoryButton(dialog, "fxApply");
                if (dialog.IsVisible) throw new Exception("The stack was not applied.");
                applied = true;
            }
            catch (Exception ex) { error = ex; dialog.Close(); }
        };
        timer.Start();
        ClickHistoryButton(manager, "effectsClipButton");
        try { WaitForDispatcher(() => (applied && button.IsEnabled) || error != null, "the stack editor"); }
        finally { timer.Stop(); }
        if (error != null) throw error;
        var normal = effectsProperty.GetValue(clip, null);
        if (normal == null) throw new Exception("Stack was not saved to the clip.");
        historyType.GetMethod("Undo", hidden).Invoke(history, null);
        if (effectsProperty.GetValue(clip, null) != null) throw new Exception("Stack undo lost original state.");
        historyType.GetMethod("Redo", hidden).Invoke(history, null);
        if (!object.ReferenceEquals(normal, effectsProperty.GetValue(clip, null))) throw new Exception("Stack redo lost edited state.");

        var fxType = effectsProperty.PropertyType;
        var stackProp = fxType.GetProperty("Stack", hidden);
        var entries = (Array)stackProp.GetValue(normal, null);
        var reversed = Activator.CreateInstance(fxType, true);
        var inverse = (Array)entries.Clone();
        Array.Reverse(inverse);
        stackProp.SetValue(reversed, inverse, null);
        var entryType = entries.GetType().GetElementType();
        var parsed = (ISet<string>)entryType.GetMethod("ParseFilters", stat).Invoke(null, new object[] {
            "Filters:\r\n T.. = Timeline support\r\n T.C eq V->V old\r\n TS gblur V->V new\r\n .. audio A->A no"
        });
        if (!parsed.SetEquals(new[] { "eq", "gblur" })) throw new Exception("Filter discovery did not handle both FFmpeg listing formats.");
        var require = entryType.GetMethod("RequireSupported", stat, null,
            new[] { typeof(IEnumerable<>).MakeGenericType(entryType), typeof(ISet<string>) }, null);
        try
        {
            require.Invoke(null, new object[] { entries, new HashSet<string> { "gblur" } });
            throw new Exception("Unavailable filter was accepted.");
        }
        catch (TargetInvocationException ex) { if (!(ex.InnerException is InvalidDataException)) throw; }
        var bypass = Activator.CreateInstance(fxType, true);
        var disabled = Array.CreateInstance(entryType, entries.Length);
        for (int i = 0; i < entries.Length; i++)
        {
            object row = entries.GetValue(i);
            disabled.SetValue(Activator.CreateInstance(entryType, hidden, null, new object[] {
                entryType.GetProperty("Kind", hidden).GetValue(row, null), entryType.GetProperty("Amount", hidden).GetValue(row, null), false
            }, null), i);
        }
        stackProp.SetValue(bypass, disabled, null);
        require.Invoke(null, new object[] { disabled, new HashSet<string>() });
        var reason = assembly.GetType("JVTWpf.FastStreamCopy", true).GetMethod("EncodingReason", stat);
        effectsProperty.SetValue(clip, bypass, null);
        if (reason.Invoke(null, new object[] { clip, 0L }) != null) throw new Exception("Entirely bypassed stack blocked Fast copy.");
        effectsProperty.SetValue(clip, normal, null);

        var preset = typeof(ClipsManager).GetMethod("SessionPreset", hidden).Invoke(manager, null);
        var sessionType = assembly.GetType("JVTWpf.EditingSession", true);
        var session = sessionType.GetMethod("Capture", stat).Invoke(null, new object[] { clips, clip, TimeSpan.Zero, preset });
        string sessionPath = Path.Combine(Environment.CurrentDirectory, "effect-stack.jvt.json");
        sessionType.GetMethod("Save", hidden).Invoke(session, new object[] { sessionPath });
        var restored = sessionType.GetMethod("Load", stat).Invoke(null, new object[] { sessionPath });
        var restoredEntry = sessionType.GetProperty("Selection").GetValue(restored, null);
        var restoredClip = (VideoClip)restoredEntry.GetType().GetMethod("ToClip", hidden).Invoke(restoredEntry, null);
        var graph = fxType.GetMethod("VideoGraphWithCanvas", hidden);
        var graphArgs = new object[] { 2d, "setsar=1", 320, 240, null };
        if (!object.Equals(graph.Invoke(normal, graphArgs), graph.Invoke(effectsProperty.GetValue(restoredClip, null), graphArgs)))
            throw new Exception("Session did not restore the effects and order.");
        var reverseClip = FastClip(source, "stack-reverse.mp4", 0, 2, false);
        reverseClip.HasAudio = false;
        effectsProperty.SetValue(reverseClip, reversed, null);
        clips.Add(reverseClip);
        var encoderType = assembly.GetType("JVTWpf.FFmpegEncoder", true);
        var encoder = Activator.CreateInstance(encoderType, new object[] { clips });
        string output = Path.Combine(Environment.CurrentDirectory, "stack-output");
        encoderType.GetProperty("OutputFolderOverride", hidden).SetValue(encoder, output, null);
        var results = (IList)encoderType.GetMethod("Encode").Invoke(encoder, new object[] { 320, 240, 1000, 24, false, 0L, true });
        if (results.Count != 2 || !FastMode(results[0]).Contains("effects require encoding") ||
            !FastMode(results[1]).Contains("effects require encoding"))
            throw new Exception("Active effects did not fall back from Fast copy to encoding.");
        byte[] first = ReadEffectFrame(ffmpeg, Path.Combine(output, "stack-normal.mp4"), "0.75");
        byte[] second = ReadEffectFrame(ffmpeg, Path.Combine(output, "stack-reverse.mp4"), "0.75");
        int difference = first.Zip(second, (a, b) => Math.Abs(a - b) >= 8 ? 1 : 0).Sum();
        if (difference < first.Length / 5) throw new Exception("Reversing the stack did not change encoded pixels as expected.");
        manager.Close();
        Console.WriteLine("Effect stack verified: supported filters, add/remove/reorder/bypass, rendered still, session round trip, undo/redo, and distinct encoded output.");
    }

    private static byte[] ReadEffectFrame(string ffmpeg, string source, string time)
    {
        string raw = Path.Combine(Environment.CurrentDirectory, "effects-frame.rgb");
        RunFfmpeg(ffmpeg, "-y -ss " + time + " -i \"" + source +
            "\" -frames:v 1 -pix_fmt rgb24 -f rawvideo \"" + raw + "\"");
        var bytes = File.ReadAllBytes(raw);
        if (bytes.Length != 320 * 240 * 3) throw new Exception("Effects output could not be decoded.");
        return bytes;
    }

    private static int CountWhite(byte[] frame)
    {
        int count = 0;
        for (int i = 0; i + 2 < frame.Length; i += 3)
            if (frame[i] > 170 && frame[i + 1] > 170 && frame[i + 2] > 170) count++;
        return count;
    }

    private static double MeasureEffectAudio(string ffmpeg, string source, string time)
    {
        string raw = Path.Combine(Environment.CurrentDirectory, "effects-test-audio.raw");
        RunFfmpeg(ffmpeg, "-y -i \"" + source + "\" -map 0:a:0 -ss " + time +
            " -t 0.07 -ar 48000 -ac 1 -c:a pcm_s16le -f s16le \"" + raw + "\"");
        var bytes = File.ReadAllBytes(raw);
        if (bytes.Length < 1000) throw new Exception("Missing decoded effects audio.");
        double total = 0;
        for (int i = 0; i + 1 < bytes.Length; i += 2) total += Math.Abs((int)BitConverter.ToInt16(bytes, i));
        return total / (bytes.Length / 2);
    }

    private static void TestVideoCrop(string dir, string sample)
    {
        const BindingFlags nonpublic = BindingFlags.Instance | BindingFlags.NonPublic;
        var ffmpeg = Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe");
        var ffprobe = Path.Combine(dir, "ffmpeg", "encoder", "ffprobe.exe");
        var odd = Path.Combine(Environment.CurrentDirectory, "odd-portrait.mkv");
        RunFfmpeg(ffmpeg, "-y -f lavfi -i testsrc=s=241x321:r=24 -t 1.5 -c:v ffv1 -pix_fmt bgr0 \"" + odd + "\"");
        byte[] landscapeBytes = File.ReadAllBytes(sample);
        byte[] portraitBytes = File.ReadAllBytes(odd);
        var landscape = FastClip(sample, "crop-landscape.mp4", 0.1, 0.7, true);
        var portrait = FastClip(odd, "crop-portrait.mp4", 0.1, 0.7, true);
        portrait.HasAudio = false;
        var clips = new ObservableCollection<VideoClip> { landscape, portrait };
        var manager = OpenPresetManager(clips, Path.Combine(Environment.CurrentDirectory, "crop-tests", "export-presets.json"));
        manager.Show();
        ((ComboBox)manager.FindName("presetPicker")).SelectedItem = "Custom";
        ((ComboBox)manager.FindName("comboBoxResolution")).Text = "320x240";
        ((ComboBox)manager.FindName("comboBoxFPS")).Text = "24";
        ((ComboBox)manager.FindName("comboBoxBitrate")).Text = "1000";
        ((CheckBox)manager.FindName("checkBoxFastExport")).IsChecked = true;
        var grid = (DataGrid)manager.FindName("dataGridClips");
        ApplyCrop(manager, grid, landscape, dialog =>
        {
            var ratio = (ComboBox)dialog.FindName("cropRatio");
            var status = (TextBlock)dialog.FindName("cropStatus");
            ratio.SelectedIndex = 2;
            if (!((TextBlock)dialog.FindName("cropSize")).Text.Contains("180") ||
                !status.Text.Contains("Re-encodes"))
                throw new Exception("Portrait crop did not show the expected resolution or warning.");
            var surface = (CropSurface)dialog.FindName("cropSurface");
            var bounds = typeof(CropSurface).GetField("Bounds", nonpublic);
            var prior = (Int32Rect)bounds.GetValue(surface);
            typeof(CropSurface).GetField("origin", nonpublic).SetValue(surface, prior);
            typeof(CropSurface).GetMethod("Adjust", nonpublic).Invoke(surface, new object[] { 500d, -350d });
            var moved = (Int32Rect)bounds.GetValue(surface);
            if (moved.X <= prior.X || moved.X + moved.Width != 320 || (moved.X & 1) != 0)
                throw new Exception("Dragged crop did not clamp and align to the edge of the source.");
            // Capture a centered portrait crop with the live output preview visible.
            ClickHistoryButton(dialog, "cropCenter");
            CapturePresetWindow(dialog, "jvt-aspect-crop.png");
        });
        ApplyCrop(manager, grid, portrait, dialog =>
        {
            var ratio = (ComboBox)dialog.FindName("cropRatio");
            var surface = (CropSurface)dialog.FindName("cropSurface");
            ratio.SelectedIndex = 0;
            ((CheckBox)dialog.FindName("cropPad")).IsChecked = true;
            var bounds = (Int32Rect)typeof(CropSurface).GetField("Bounds", nonpublic).GetValue(surface);
            if (bounds.Width != 240 || bounds.Height != 320)
                throw new Exception("Odd source dimensions were not aligned safely.");
            ratio.SelectedIndex = 4;
            var custom = (TextBox)dialog.FindName("cropCustom");
            custom.Text = "0:9";
            if (((Button)dialog.FindName("cropApply")).IsEnabled) throw new Exception("Invalid custom ratio was accepted.");
            custom.Text = "4:3";
            if (((Image)dialog.FindName("croppedPreview")).Source == null)
                throw new Exception("The padded crop did not render a preview.");
        });
        string square = landscape.CropSummary;
        if (!square.StartsWith("180", StringComparison.Ordinal) || !portrait.CropSummary.StartsWith("320", StringComparison.Ordinal))
            throw new Exception("The selected crop and resolution were not applied to each queued clip.");

        var export = typeof(ClipsManager).GetMethod("ExportCurrentAsync", nonpublic);
        var task = (Task)export.Invoke(manager, new object[] { true });
        WaitForDispatcher(() => task.IsCompleted, "actual crop and merged exports");
        task.GetAwaiter().GetResult();
        var results = (IList)task.GetType().GetProperty("Result").GetValue(task);
        if (results.Count != 3 || !FastMode(results[0]).Contains("crop requires encoding"))
            throw new Exception("Fast export did not fall back for the crop.");
        var folder = AppPaths.Output;
        CheckVideoSize(ffprobe, Path.Combine(folder, landscape.OutputName), "180,320");
        CheckVideoSize(ffprobe, Path.Combine(folder, portrait.OutputName), "320,240");
        CheckVideoSize(ffprobe, Path.Combine(folder, landscape.OutputName + "_merged.mp4"), "320,240");
        RunFfmpeg(ffmpeg, "-i \"" + Path.Combine(folder, landscape.OutputName + "_merged.mp4") + "\" -map 0:v:0 -f null NUL");
        if (!System.Linq.Enumerable.SequenceEqual(landscapeBytes, File.ReadAllBytes(sample)) ||
            !System.Linq.Enumerable.SequenceEqual(portraitBytes, File.ReadAllBytes(odd)))
            throw new Exception("Crop preview or export changed a source recording.");
        manager.Close();
        Console.WriteLine("Crop verified: portrait preset, aligned odd input, drag bounds, custom ratio/padding, actual output dimensions and merged normalization.");
    }

    private static void ApplyCrop(ClipsManager manager, DataGrid grid, VideoClip clip, Action<Window> configure)
    {
        grid.SelectedItem = clip;
        Exception error = null;
        bool applied = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (s, e) =>
        {
            var dialog = System.Linq.Enumerable.FirstOrDefault(
                System.Linq.Enumerable.Cast<Window>(Application.Current.Windows), w => w.Title == "Crop and aspect ratio");
            if (dialog == null) return;
            timer.Stop();
            try
            {
                configure(dialog);
                ClickHistoryButton(dialog, "cropApply");
                if (dialog.IsVisible) throw new Exception("The crop dialog did not apply the settings.");
                applied = true;
            }
            catch (Exception ex) { error = ex; dialog.Close(); }
        };
        timer.Start();
        ClickHistoryButton(manager, "cropClipButton");
        try
        {
            WaitForDispatcher(() => (applied && ((Button)manager.FindName("cropClipButton")).IsEnabled) || error != null,
                "the crop dialog for " + clip.OutputName);
        }
        finally { timer.Stop(); }
        if (error != null) throw error;
    }

    private static void CheckVideoSize(string ffprobe, string path, string expected)
    {
        using (var process = Process.Start(new ProcessStartInfo { FileName = ffprobe,
            Arguments = "-v error -select_streams v:0 -show_entries stream=width,height -of csv=p=0 \"" + path + "\"",
            UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true }))
        {
            var size = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            if (size != expected || process.ExitCode != 0)
                throw new Exception("Wrong output geometry at " + path + ": wanted " + expected + ", got " + size);
        }
    }

    private static void TestBackgroundExportQueue(string dir, string sample)
    {
        const BindingFlags nonpublic = BindingFlags.Instance | BindingFlags.NonPublic;
        var assembly = typeof(VideoClip).Assembly;
        var parserType = assembly.GetType("JVTWpf.FfmpegProgress", true);
        var parser = Activator.CreateInstance(parserType, true);
        var line = parserType.GetMethod("Line", nonpublic);
        double seconds = -1, speed = -1;
        Action<double, double> read = (time, rate) => { seconds = time; speed = rate; };
        foreach (var value in new[] { "out_time_ms=1250000", "speed=2.5x", "progress=continue" })
            line.Invoke(parser, new object[] { value, read });
        if (seconds != 1.25 || speed != 2.5) throw new Exception("FFmpeg old-style clock and speed were parsed incorrectly.");
        foreach (var value in new[] { "out_time_us=3500000", "out_time_ms=9999999", "speed=N/A", "progress=end" })
            line.Invoke(parser, new object[] { value, read });
        if (seconds != 3.5 || speed != 0) throw new Exception("FFmpeg microsecond progress did not take precedence.");

        string ffmpeg = Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe");
        string input = Path.Combine(Environment.CurrentDirectory, "cancellable-input.mp4");
        RunFfmpeg(ffmpeg, "-y -f lavfi -i testsrc2=s=320x240:r=30 -t 12 -c:v libx264 -preset ultrafast \"" + input + "\"");
        byte[] source = File.ReadAllBytes(input);
        string folder = AppPaths.Output;
        var clip = FastClip(input, "queue-cancel.mp4", 0, 11, false);
        clip.HasAudio = false;
        var clips = new ObservableCollection<VideoClip> { clip };
        var manager = OpenPresetManager(clips, Path.Combine(Environment.CurrentDirectory, "background-queue-tests", "export-presets.json"));
        manager.Show();
        ((ComboBox)manager.FindName("presetPicker")).SelectedItem = "Custom";
        ((ComboBox)manager.FindName("comboBoxResolution")).Text = "2560x1440";
        ((ComboBox)manager.FindName("comboBoxFPS")).Text = "60";
        ((ComboBox)manager.FindName("comboBoxBitrate")).Text = "5000";
        var export = typeof(ClipsManager).GetMethod("ExportCurrentAsync", nonpublic);
        var running = (Task)export.Invoke(manager, new object[] { true });

        clip.filePath = sample;
        clip.Start = TimeSpan.Zero;
        clip.End = TimeSpan.FromSeconds(0.6);
        clip.OutputName = "queue-snapshot.mp4";
        clip.HasAudio = true;
        ((ComboBox)manager.FindName("comboBoxResolution")).Text = "320x240";
        ((ComboBox)manager.FindName("comboBoxFPS")).Text = "24";
        var pending = (Task)export.Invoke(manager, new object[] { true });
        clip.OutputName = "queue-pending-cancel.mp4";
        var dropped = (Task)export.Invoke(manager, new object[] { true });
        clip.OutputName = "not-in-the-snapshot.mp4";
        ((ComboBox)manager.FindName("comboBoxResolution")).Text = "640x360";
        if (!((DataGrid)manager.FindName("dataGridClips")).IsEnabled)
            throw new Exception("Background export disabled editing.");

        ClickHistoryButton(manager, "exportQueueButton");
        var window = System.Linq.Enumerable.Single(
            System.Linq.Enumerable.Cast<Window>(Application.Current.Windows), w => w.Title == "Export queue");
        var rows = (DataGrid)window.FindName("jobRows");
        var active = (ExportJob)rows.Items[rows.Items.Count - 3];
        var queued = (ExportJob)rows.Items[rows.Items.Count - 2];
        var pendingCancel = (ExportJob)rows.Items[rows.Items.Count - 1];
        if (active.State != "Running" || queued.State != "Pending" || pendingCancel.State != "Pending")
            throw new Exception("The export queue ran more than one job at a time.");
        rows.SelectedItem = pendingCancel;
        ClickHistoryButton(window, "cancelJob");
        if (pendingCancel.State != "Cancelled") throw new Exception("Pending cancellation did not update its state.");
        rows.SelectedItem = active;
        rows.ScrollIntoView(active);
        WaitForDispatcher(() => active.Fraction > 0 && active.Speed != "—", "real FFmpeg time and speed progress");
        CapturePresetWindow(window, "jvt-background-export-queue.png");
        ClickHistoryButton(window, "cancelJob");
        WaitForDispatcher(() => running.IsCompleted && pending.IsCompleted && dropped.IsCompleted,
            "a running export to cancel and the next pending job to finish");
        if (!running.IsCanceled || !dropped.IsCanceled || active.State != "Cancelled" || queued.State != "Completed")
            throw new Exception("The running and pending cancellations or queue recovery were not recorded.");
        pending.GetAwaiter().GetResult();
        string output = Path.Combine(folder, "queue-snapshot.mp4");
        if (!File.Exists(output) || File.Exists(Path.Combine(folder, "queue-cancel.mp4")) ||
            File.Exists(Path.Combine(folder, "queue-pending-cancel.mp4")) ||
            File.Exists(Path.Combine(folder, "not-in-the-snapshot.mp4")) ||
            Directory.GetFiles(folder, ".jvt-*").Length != 0)
            throw new Exception("Cancelled export left files or a later edit affected a queued snapshot.");
        RunFfmpeg(ffmpeg, "-i \"" + output + "\" -map 0:v:0 -vf crop=320:240 -f null NUL");
        var probe = Path.Combine(dir, "ffmpeg", "encoder", "ffprobe.exe");
        using (var process = Process.Start(new ProcessStartInfo { FileName = probe,
            Arguments = "-v error -select_streams v:0 -show_entries stream=width,height -of csv=p=0 \"" + output + "\"",
            UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true }))
        {
            var size = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            if (size != "320,240") throw new Exception("The export did not use the queued resolution.");
        }

        string bad = Path.Combine(Environment.CurrentDirectory, "recoverable-queue-input.mp4");
        File.WriteAllText(bad, "intentionally not video");
        clip.filePath = bad;
        clip.OutputName = "queue-retry.mp4";
        var failure = (Task)export.Invoke(manager, new object[] { true });
        WaitForDispatcher(() => failure.IsCompleted, "FFmpeg nonzero exit to reach the queue");
        var failed = (ExportJob)rows.Items[rows.Items.Count - 1];
        if (!failure.IsFaulted || failed.State != "Failed" || !failed.Details.Contains("FFmpeg exited"))
            throw new Exception("A nonzero FFmpeg exit was not reported.");
        GC.KeepAlive(failure.Exception);
        File.Copy(sample, bad, true);
        byte[] protectedOutput = File.ReadAllBytes(output);
        byte[] protectedRetry = new byte[] { 6, 8, 3 };
        File.WriteAllBytes(Path.Combine(folder, "queue-retry.mp4"), protectedRetry);
        rows.SelectedItem = failed;
        ClickHistoryButton(window, "retryJob");
        var retry = (ExportJob)rows.Items[rows.Items.Count - 1];
        WaitForDispatcher(() => retry.State == "Completed" || retry.State == "Failed", "retry of the failed snapshot");
        if (retry.State != "Completed" || !File.Exists(Path.Combine(folder, "queue-retry (2).mp4")) ||
            !System.Linq.Enumerable.SequenceEqual(protectedRetry, File.ReadAllBytes(Path.Combine(folder, "queue-retry.mp4"))) ||
            !System.Linq.Enumerable.SequenceEqual(protectedOutput, File.ReadAllBytes(output)) ||
            !System.Linq.Enumerable.SequenceEqual(source, File.ReadAllBytes(input)))
            throw new Exception("Retry overwrote a good file or did not use a new name: " + retry.Details);
        window.Close();
        manager.Close();
        Console.WriteLine("Background queue verified: single worker, machine-readable progress, pending and running cancellation, snapshots, failure, retry and output protection.");
    }

    private static void TestPrecision(MainWindow window, IEditorPlayback player, string dir, string sample)
    {
        const BindingFlags own = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags shared = BindingFlags.Static | BindingFlags.NonPublic;
        var index = typeof(VideoClip).Assembly.GetType("JVTWpf.KeyframeIndex", true);
        var load = index.GetMethod("Load", shared);
        var adjacent = index.GetMethod("Adjacent", shared);
        var nearest = index.GetMethod("Nearest", shared);
        var shouldLoop = typeof(MainWindow).GetMethod("ShouldLoop", shared);
        string probe = Path.Combine(dir, "ffmpeg", "encoder", "ffprobe.exe");
        var token = System.Threading.CancellationToken.None;
        var known = (long[])load.Invoke(null, new object[] { sample, probe, token });
        if (known.Length != 3 || Math.Abs(known[1] - TimeSpan.TicksPerSecond) > TimeSpan.TicksPerMillisecond ||
            adjacent.Invoke(null, new object[] { known, 0L, false }) != null ||
            adjacent.Invoke(null, new object[] { known, known[2], true }) != null ||
            (long)nearest.Invoke(null, new object[] { known, 15000000L, 0L, 30000000L }) != known[1] ||
            (long)nearest.Invoke(null, new object[] { known, 15000000L, 10000001L, 30000000L }) != known[2])
            throw new Exception("Verified keyframe positions, navigation boundaries, or nearest legal key were wrong.");
        if (!(bool)shouldLoop.Invoke(null, new object[] { true, true, 20L, 10L, 20L }) ||
            (bool)shouldLoop.Invoke(null, new object[] { true, false, 20L, 10L, 20L }) ||
            (bool)shouldLoop.Invoke(null, new object[] { true, true, 20L, 20L, 20L }))
            throw new Exception("Loop boundary, pause, or empty-range behavior is wrong.");
        try
        {
            load.Invoke(null, new object[] { sample, probe + ".missing", token });
            throw new Exception("An unavailable ffprobe should not produce a verified index.");
        }
        catch (TargetInvocationException ex) { if (!(ex.InnerException is FileNotFoundException)) throw; }
        using (var cancelled = new System.Threading.CancellationTokenSource())
        {
            cancelled.Cancel();
            try
            {
                load.Invoke(null, new object[] { sample, probe, cancelled.Token });
                throw new Exception("A cancelled index must not return cached data.");
            }
            catch (TargetInvocationException ex) { if (!(ex.InnerException is OperationCanceledException)) throw; }
        }

        string ffmpeg = Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe");
        string vfr = Path.Combine(Environment.CurrentDirectory, "precision-vfr.mp4");
        RunFfmpeg(ffmpeg, "-y -f lavfi -i testsrc2=s=96x64:r=10 -t 125 -vf \"select='not(mod(n,3))+not(mod(n,7))'\" " +
            "-fps_mode vfr -c:v libx264 -preset ultrafast -g 200 -keyint_min 1 -sc_threshold 0 -force_key_frames \"expr:gte(t,n_forced*17.3)\" \"" + vfr + "\"");
        var vfrKeys = (long[])load.Invoke(null, new object[] { vfr, probe, token });
        if (vfrKeys.Length < 7 || vfrKeys[vfrKeys.Length - 1] < TimeSpan.FromSeconds(110).Ticks ||
            !object.ReferenceEquals(vfrKeys, load.Invoke(null, new object[] { vfr, probe, token })))
            throw new Exception("Long VFR keyframes were truncated or not reused from cache.");

        var clip = (VideoClip)typeof(MainWindow).GetField("currentClip", own).GetValue(window);
        var toggle = (System.Windows.Controls.Primitives.ToggleButton)window.FindName("visualTimelineToggle");
        var snap = (CheckBox)window.FindName("snapKeys");
        var loop = (CheckBox)window.FindName("loopRange");
        var status = (TextBlock)window.FindName("fastStatus");
        var presetField = typeof(MainWindow).GetField("sessionPreset", own);
        var previousPreset = presetField.GetValue(window);
        var presetType = typeof(VideoClip).Assembly.GetType("JVTWpf.ExportPresets", true);
        var defaults = presetType.GetMethod("Defaults", shared).Invoke(null, new object[0]);
        var presetsForTest = (IList)presetType.GetProperty("Items").GetValue(defaults, null);
        // Earlier integration cases persist a Discord preset with a size cap.
        // Pin the compatible, unlimited Fast preset so this checks keyframe gating.
        presetField.SetValue(window, presetsForTest[0]);
        toggle.IsChecked = true;
        WaitForDispatcher(() => snap.IsEnabled, "keyframe indexing in the source timeline");
        var raw = player.SeekReadyAsync(TimeSpan.FromSeconds(1.34), () => player.IsOpen);
        WaitForDispatcher(() => raw.GetAwaiter().IsCompleted && Math.Abs(player.Position.TotalSeconds - 1.34) < 0.13,
            "an off-keyframe seek before precision marking");
        snap.IsChecked = false;
        ClickHistoryButton(window, "buttonClipStart");
        if (Math.Abs(clip.Start.TotalSeconds - 1.34) > 0.13)
            throw new Exception("An accurate cut was moved without opting into snapping.");
        WaitForDispatcher(() => status.Text.Contains("Accurate preserves"), "Fast fallback at an off-keyframe in-point");
        snap.IsChecked = true;
        ClickHistoryButton(window, "buttonClipStart");
        if (Math.Abs(clip.Start.TotalSeconds - 1) > 0.001 ||
            !((TextBlock)window.FindName("precisionCut")).Text.Contains("keyframe"))
            throw new Exception("The opted-in cut was not snapped and explained.");
        WaitForDispatcher(() => status.Text.Contains("Fast start verified"), "the shared Fast source and in-point check");
        ClickHistoryButton(window, "nextKey");
        WaitForDispatcher(() => Math.Abs(player.Position.TotalSeconds - 2) < 0.13, "Next Key navigation");
        ClickHistoryButton(window, "buttonClipEnd");
        if (Math.Abs(clip.End.TotalSeconds - 2) > 0.001) throw new Exception("The out point was not snapped.");
        loop.IsChecked = true;
        CheckPausedLoop(player);
        ClickHistoryButton(window, "previousKey");
        WaitForDispatcher(() => Math.Abs(player.Position.TotalSeconds - 1) < 0.13, "Previous Key navigation");
        var play = player.PlayAsync();
        WaitForDispatcher(() => play.GetAwaiter().IsCompleted && player.IsPlaying && player.Position.TotalSeconds > 1.65,
            "playback moving toward the loop endpoint");
        WaitForDispatcher(() => player.IsPlaying && player.Position.TotalSeconds >= 0.94 && player.Position.TotalSeconds < 1.4,
            "real playback returning to the loop in-point");
        var pause = player.PauseAsync();
        WaitForDispatcher(() => pause.GetAwaiter().IsCompleted && player.IsPaused, "pause after verifying the loop");
        CapturePresetWindow(window, "jvt-issue-45.png");
        loop.IsChecked = snap.IsChecked = toggle.IsChecked = false;
        presetField.SetValue(window, previousPreset);
        Console.WriteLine("Precision controls: long VFR index/cache, missing probe, cancellation, exact vs snapped cuts, Fast fallback, and playback loop passed.");
    }

    private static void CheckPausedLoop(IEditorPlayback player)
    {
        var clock = Stopwatch.StartNew();
        WaitForDispatcher(() => clock.ElapsedMilliseconds >= 180, "idle time with loop enabled while paused");
        if (!player.IsPaused || Math.Abs(player.Position.TotalSeconds - 2) > 0.13)
            throw new Exception("Loop altered a paused playhead.");
    }


    private static void TestExportHistory(string dir, string sample)
    {
        const BindingFlags visible = BindingFlags.Instance | BindingFlags.Public;
        const BindingFlags internalInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        var assembly = typeof(VideoClip).Assembly;
        var historyType = assembly.GetType("JVTWpf.ExportHistory", true);
        var shared = historyType.GetProperty("Shared", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null, null);
        var read = historyType.GetMethod("Read", internalInstance);
        var record = historyType.GetMethod("Record", internalInstance);
        var sharedEntries = (IList)read.Invoke(shared, new object[0]);
        object retry = null;
        foreach (var row in sharedEntries)
        {
            var output = (string)row.GetType().GetProperty("Path", visible).GetValue(row, null);
            if (Path.GetFileName(output) == "queue-retry (2).mp4" &&
                row.GetType().GetProperty("RetryOf", visible).GetValue(row, null) != null)
                retry = row;
        }
        if (retry == null) throw new Exception("Retried output was not persisted with its predecessor.");

        string testPath = Path.Combine(Path.GetTempPath(), "JVT history " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(testPath);
        var historyWindowType = assembly.GetType("JVTWpf.ExportHistoryWindow", true);
        string badInput = Path.Combine(testPath, "private-recording-not-media.mp4");
        File.WriteAllText(badInput, "not a recording");
        string partialName = "history-partial-äö.mp4";
        string fullOutput = Path.Combine(AppPaths.Output, partialName);
        if (File.Exists(fullOutput)) File.Delete(fullOutput);
        var clips = new ObservableCollection<VideoClip>
        {
            FastClip(sample, partialName, 0, 0.6, false),
            FastClip(badInput, "history-failed.mp4", 0, 0.6, false)
        };
        var manager = OpenPresetManager(clips, Path.Combine(testPath, "presets.json"));
        manager.Show();
        ((ComboBox)manager.FindName("comboBoxResolution")).Text = "320x240";
        ((ComboBox)manager.FindName("comboBoxFPS")).Text = "24";
        var export = typeof(ClipsManager).GetMethod("ExportCurrentAsync", internalInstance);
        var failure = (Task)export.Invoke(manager, new object[] { true });
        WaitForDispatcher(() => failure.IsCompleted, "partial history export");
        if (!failure.IsFaulted || !File.Exists(fullOutput))
            throw new Exception("The first output did not survive a real second-output failure.");
        GC.KeepAlive(failure.Exception);
        ClickHistoryButton(manager, "exportQueueButton");
        var queueWindow = System.Linq.Enumerable.Single(
            System.Linq.Enumerable.Cast<Window>(Application.Current.Windows), w => w.Title == "Export queue");
        var queueRows = (DataGrid)queueWindow.FindName("jobRows");
        var partialJob = (ExportJob)queueRows.Items[queueRows.Items.Count - 1];
        var jobId = (Guid)typeof(ExportJob).GetField("Id", internalInstance).GetValue(partialJob);
        queueWindow.Close();
        manager.Close();

        Window window = null;
        try
        {
            var path = Path.Combine(testPath, "history.json");
            var isolated = Activator.CreateInstance(historyType, internalInstance, null, new object[] { path }, null);
            // Seed 500 old records without 500 disk writes, then record a real partial job.
            var date = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var firstOld = Guid.NewGuid();
            var seed = new string[500];
            for (int i = 0; i < seed.Length; i++)
            {
                string id = (i == 0 ? firstOld : Guid.NewGuid()).ToString();
                seed[i] = ("{'Id':'" + id + "','JobId':'" + id +
                    "','CreatedUtc':'/Date(1577836800000)/','State':'Failed','SourceCount':1,'Bytes':0}").Replace((char)39, (char)34);
            }
            File.WriteAllText(path, "{'Version':1,'Entries':[".Replace((char)39, (char)34) + string.Join(",", seed) + "]}");
            record.Invoke(isolated, new object[] { partialJob });
            var reopened = Activator.CreateInstance(historyType, internalInstance, null, new object[] { path }, null);
            var persisted = (IList)read.Invoke(reopened, new object[0]);
            if (persisted.Count != 500 || File.ReadAllText(path).Contains("private-recording-not-media"))
                throw new Exception("History exceeded retention or saved sensitive source names.");
            object saved = persisted[0];
            var entry = saved.GetType();
            if ((Guid)entry.GetProperty("JobId", visible).GetValue(saved, null) != jobId ||
                !(bool)entry.GetProperty("IsPartial", visible).GetValue(saved, null) ||
                (long)entry.GetProperty("Bytes", visible).GetValue(saved, null) != new FileInfo(fullOutput).Length ||
                (int)entry.GetProperty("SourceCount", visible).GetValue(saved, null) != 2)
                throw new Exception("Partial history omitted the latest actual-size output or source count.");

            // Unknown versions are not overwritten.
            string futurePath = Path.Combine(testPath, "future.json");
            string future = "{'Version':99,'Entries':[]}".Replace((char)39, (char)34);
            File.WriteAllText(futurePath, future);
            var futureHistory = Activator.CreateInstance(historyType, internalInstance, null, new object[] { futurePath }, null);
            record.Invoke(futureHistory, new object[] { partialJob });
            if (File.ReadAllText(futurePath) != future) throw new Exception("History overwrote an unknown schema version.");

            var removeBefore = historyType.GetMethod("RemoveBefore", internalInstance);
            if (!(bool)removeBefore.Invoke(reopened, new object[] { date.AddDays(1) }) ||
                ((IList)read.Invoke(reopened, new object[0])).Count != 1 || !File.Exists(fullOutput))
                throw new Exception("Age-based history removal retained old metadata or deleted the output.");

            // Open a populated real Windows view and check filter/search plus system file clipboard.
            window = (Window)Activator.CreateInstance(historyWindowType, internalInstance, null, new[] { shared }, null);
            window.Show();
            var rows = (DataGrid)historyWindowType.GetField("Rows", internalInstance).GetValue(window);
            var search = (TextBox)historyWindowType.GetField("Search", internalInstance).GetValue(window);
            var state = (ComboBox)historyWindowType.GetField("StateFilter", internalInstance).GetValue(window);
            var dateFilter = (ComboBox)historyWindowType.GetField("DateFilter", internalInstance).GetValue(window);
            var copy = (Button)historyWindowType.GetField("CopyFile", internalInstance).GetValue(window);
            search.Text = "history-partial";
            state.SelectedIndex = 4;
            dateFilter.SelectedIndex = 2;
            if (rows.Items.Count != 1) throw new Exception("Search, partial status or date filter returned the wrong rows.");
            rows.SelectedIndex = 0;
            copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var files = Clipboard.GetFileDropList();
            if (files.Count != 1 || files[0] != fullOutput) throw new Exception("History did not copy the Unicode output as a native file.");
            search.Text = "";
            state.SelectedIndex = 0;
            rows.SelectedIndex = 0;
            CapturePresetWindow(window, "jvt-issue-54.png");

            var remove = historyType.GetMethod("Remove", internalInstance);
            if (!(bool)remove.Invoke(reopened, new object[] { new[] { (Guid)entry.GetProperty("Id", visible).GetValue(saved, null) } }) ||
                ((IList)read.Invoke(reopened, new object[0])).Count != 0 || !File.Exists(fullOutput))
                throw new Exception("Forgetting the selected history record deleted media or retained the entry.");

            // Simulate someone removing the output from Explorer, not from JVT.
            File.Delete(fullOutput);
            state.SelectedIndex = 5;
            search.Text = "history-partial";
            if (rows.Items.Count != 1 || !(bool)entry.GetProperty("Missing", visible).GetValue(rows.Items[0], null))
                throw new Exception("Removed output was not marked as missing or lost its history entry.");
        }
        finally
        {
            if (window != null) window.Close();
            if (File.Exists(fullOutput)) File.Delete(fullOutput);
            Directory.Delete(testPath, true);
        }
        Console.WriteLine("Export history verified: terminal partial/retry records, Unicode clipboard, filters, missing files, retention and metadata-only removal.");
    }

    private static void TestLocalMediaLibrary(string sample)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags publicProp = BindingFlags.Instance | BindingFlags.Public;
        var assembly = typeof(VideoClip).Assembly;
        var type = assembly.GetType("JVTWpf.MediaLibrary", true);
        var itemType = assembly.GetType("JVTWpf.LibraryItem", true);
        var pathOf = itemType.GetProperty("Path", publicProp);
        var kind = itemType.GetProperty("DuplicateKind", publicProp);
        var flag = itemType.GetProperty("Favorite", publicProp);
        var tags = itemType.GetProperty("Tags", publicProp);
        var duration = itemType.GetProperty("DurationTicks", publicProp);
        var scan = type.GetMethod("Scan", hidden);
        var list = type.GetField("Items", hidden);
        var verify = type.GetMethod("VerifyDuplicates", hidden);
        var folders = type.GetField("Folders", hidden);
        var token = System.Threading.CancellationToken.None;
        string root = Path.Combine(Path.GetTempPath(), "JVT catalog " + Guid.NewGuid().ToString("N"));
        string captures = Path.Combine(root, "Selected recordings");
        string offLimits = Path.Combine(root, "Not selected");
        string large = Path.Combine(root, "Large");
        Directory.CreateDirectory(captures);
        Directory.CreateDirectory(offLimits);
        Directory.CreateDirectory(large);
        Window window = null;
        try
        {
            string first = Path.Combine(captures, "library-smoke ranked yö.mp4");
            string identical = Path.Combine(captures, "library-smoke identical.mp4");
            string falseCandidate = Path.Combine(captures, "library-smoke same size.mp4");
            string outside = Path.Combine(offLimits, "not-opted-in.mp4");
            foreach (var output in new[] { first, identical, falseCandidate, outside })
            {
                File.Copy(sample, output);
                File.SetLastWriteTimeUtc(output, DateTime.UtcNow.AddMinutes(-2));
            }
            // Keep a deterministic sub-millisecond NTFS timestamp. DateTime JSON
            // would round it down, making an unchanged file look newly modified.
            var stamp = File.GetLastWriteTimeUtc(first);
            long exactTicks = stamp.Ticks - stamp.Ticks % TimeSpan.TicksPerMillisecond + 1234;
            File.SetLastWriteTimeUtc(first, new DateTime(exactTicks, DateTimeKind.Utc));
            exactTicks = File.GetLastWriteTimeUtc(first).Ticks;
            using (var stream = new FileStream(falseCandidate, FileMode.Open, FileAccess.ReadWrite))
            {
                stream.Seek(-1, SeekOrigin.End);
                int last = stream.ReadByte();
                stream.Seek(-1, SeekOrigin.End);
                stream.WriteByte((byte)(last ^ 1));
            }
            File.SetLastWriteTimeUtc(falseCandidate, DateTime.UtcNow.AddMinutes(-2));
            var index = Activator.CreateInstance(type, true);
            ((IList)folders.GetValue(index)).Add(captures);
            scan.Invoke(index, new object[] { new string[0], token });
            var items = (IList)list.GetValue(index);
            if (items.Count != 3) throw new Exception("Opt-in indexing did not respect the selected folder.");
            var edited = FindLibraryItem(items, pathOf, first);
            var candidate = FindLibraryItem(items, pathOf, falseCandidate);
            if ((int)kind.GetValue(edited, null) != 1 || (int)kind.GetValue(candidate, null) != 1)
                throw new Exception("Same-size files must start as possible duplicate candidates only.");
            verify.Invoke(index, new object[] { token });
            if ((int)kind.GetValue(edited, null) != 2 || (int)kind.GetValue(candidate, null) != 1 ||
                (int)kind.GetValue(FindLibraryItem(items, pathOf, identical), null) != 2)
                throw new Exception("Full hashing confused a same-size mismatch with byte-identical copies.");
            flag.SetValue(edited, true, null);
            tags.SetValue(edited, "Ranked, Boss fight", null);
            duration.SetValue(edited, TimeSpan.FromSeconds(3).Ticks, null);

            string config = Path.Combine(root, "index.json");
            var save = type.GetMethod("Save", hidden);
            var load = type.GetMethod("Load", BindingFlags.Static | BindingFlags.NonPublic);
            save.Invoke(index, new object[] { config });
            var reloaded = load.Invoke(null, new object[] { config });
            scan.Invoke(reloaded, new object[] { new[] { identical }, token });
            edited = FindLibraryItem((IList)list.GetValue(reloaded), pathOf, first);
            if (!(bool)flag.GetValue(edited, null) || (string)tags.GetValue(edited, null) != "Ranked, Boss fight" ||
                (long)duration.GetValue(edited, null) != TimeSpan.FromSeconds(3).Ticks ||
                (long)itemType.GetProperty("ModifiedUtcTicks").GetValue(edited, null) != exactTicks)
                throw new Exception("A fresh scan did not reuse saved tags, favorites and valid cached duration at full timestamp precision.");

            // Relink an actual move inside a chosen folder; the new path already exists in the index.
            string moved = Path.Combine(captures, "library-smoke moved yö.mp4");
            File.Move(first, moved);
            scan.Invoke(reloaded, new object[] { new string[0], token });
            edited = FindLibraryItem((IList)list.GetValue(reloaded), pathOf, first);
            if (!(bool)itemType.GetProperty("Missing").GetValue(edited, null))
                throw new Exception("A tagged identity did not remain relinkable after its source moved.");
            var relink = type.GetMethod("Relink", hidden);
            if (relink.Invoke(reloaded, new object[] { edited, falseCandidate, token }) != null)
                throw new Exception("Relink accepted different bytes with the same size.");
            var linked = relink.Invoke(reloaded, new object[] { edited, moved, token });
            if (linked == null || !(bool)flag.GetValue(linked, null) || (string)tags.GetValue(linked, null) != "Ranked, Boss fight" ||
                File.Exists(first) || !File.Exists(moved))
                throw new Exception("Verified relink did not preserve user labels or touched the source files.");
            save.Invoke(reloaded, new object[] { config });

            // Prove bounds and cooperative cancellation without parsing a thousand videos.
            for (int c = 0; c < 1012; c++) File.WriteAllText(Path.Combine(large, c + ".mp4"), "index-only fixture");
            var bounded = Activator.CreateInstance(type, true);
            ((IList)folders.GetValue(bounded)).Add(large);
            scan.Invoke(bounded, new object[] { new string[0], token });
            if (((IList)list.GetValue(bounded)).Count != 1000)
                throw new Exception("Large library retained more than its documented limit.");
            ((IList)folders.GetValue(bounded)).Clear();
            scan.Invoke(bounded, new object[] { new[] { outside }, token });
            if (((IList)list.GetValue(bounded)).Count != 1)
                throw new Exception("Folder removal did not drop old rows or a known export could not be indexed.");
            using (var cancel = new System.Threading.CancellationTokenSource())
            {
                cancel.Cancel();
                try
                {
                    scan.Invoke(bounded, new object[] { new[] { outside }, cancel.Token });
                    throw new Exception("Library scan did not honor cancellation.");
                }
                catch (TargetInvocationException ex) { if (!(ex.InnerException is OperationCanceledException)) throw; }
            }

            var uiType = assembly.GetType("JVTWpf.MediaLibraryWindow", true);
            string queued = null;
            Func<string, bool, Task> action = (path, queueOnly) =>
            {
                if (!window.Dispatcher.CheckAccess()) throw new InvalidOperationException("Library actions must run on the UI dispatcher.");
                if (queueOnly) queued = path;
                return Task.FromResult(true);
            };
            window = (Window)Activator.CreateInstance(uiType, hidden, null, new object[] { config, action }, null);
            var rows = (DataGrid)uiType.GetField("Rows", hidden).GetValue(window);
            var search = (TextBox)uiType.GetField("Search", hidden).GetValue(window);
            var favorites = (ComboBox)uiType.GetField("Favorites", hidden).GetValue(window);
            var lengths = (ComboBox)uiType.GetField("Lengths", hidden).GetValue(window);
            window.Show();
            search.Text = "boss fight";
            favorites.SelectedIndex = 1;
            lengths.SelectedIndex = 1;
            WaitForDispatcher(() => rows.Items.Count == 1, "the searchable, favorite/duration-filtered media library");
            rows.SelectedIndex = 0;
            var queue = (Button)uiType.GetField("queue", hidden).GetValue(window);
            // The handler must dispatch explicitly even when called without a WPF synchronization context.
            var context = System.Threading.SynchronizationContext.Current;
            System.Threading.SynchronizationContext.SetSynchronizationContext(null);
            try { queue.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
            finally { System.Threading.SynchronizationContext.SetSynchronizationContext(context); }
            var libraryStatus = (TextBlock)uiType.GetField("status", hidden).GetValue(window);
            WaitForDispatcher(() => queued != null || libraryStatus.Text.Contains("still being written") ||
                libraryStatus.Text.Contains("could not be opened"), "queue full clip from the library");
            if (queued != moved) throw new Exception("Library did not queue the selected moved clip: " +
                (queued ?? libraryStatus.Text));
            search.Text = "library-smoke";
            favorites.SelectedIndex = 0;
            lengths.SelectedIndex = 0;
            rows.SelectedIndex = 0;
            CapturePresetWindow(window, "jvt-issue-55.png");
        }
        finally
        {
            if (window != null) window.Close();
            Directory.Delete(root, true);
        }
        Console.WriteLine("Media library verified: opt-in and known files, cache and bounds, real duplicate hashing, mismatch/moved-file handling, filters and full-clip queuing.");
    }

    private static object FindLibraryItem(IList items, PropertyInfo pathOf, string path)
    {
        foreach (var item in items)
            if (string.Equals((string)pathOf.GetValue(item, null), path, StringComparison.OrdinalIgnoreCase)) return item;
        throw new Exception("Library was missing " + path);
    }

    private static void TestWatchRules(string dir, string sample)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var assembly = typeof(VideoClip).Assembly;
        var rulesType = assembly.GetType("JVTWpf.WatchRules", true);
        var ruleType = assembly.GetType("JVTWpf.WatchRule", true);
        var controllerType = assembly.GetType("JVTWpf.WatchController", true);
        var modelOf = controllerType.GetProperty("Rules", hidden);
        var rules = rulesType.GetField("Rules", hidden);
        var running = rulesType.GetField("Running", hidden);
        var entries = rulesType.GetField("Entries", hidden);
        var apply = controllerType.GetMethod("Apply", hidden);
        var poll = controllerType.GetMethod("Poll", hidden);
        var stop = controllerType.GetMethod("Stop", hidden);
        var clone = rulesType.GetMethod("Copy", hidden);
        string root = Path.Combine(Path.GetTempPath(), "JVT watched " + Guid.NewGuid().ToString("N"));
        string input = Path.Combine(root, "OBS input");
        string output = Path.Combine(input, "automatic output");
        string latest = Path.Combine(input, "replay-yö.mp4");
        string unfinished = Path.Combine(input, "replay-writing.mp4");
        string firstOutput = Path.Combine(output, "watched-replay-yö.mp4");
        string expected = Path.Combine(output, "watched-replay-yö (2).mp4");
        string settings = Path.Combine(root, "watch.json");
        string presetPath = Path.Combine(root, "presets.json");
        Directory.CreateDirectory(output);
        IDisposable controller = null;
        Window window = null;
        try
        {
            foreach (var name in new[] { latest, unfinished })
            {
                File.Copy(sample, name);
                File.SetLastWriteTimeUtc(name, DateTime.UtcNow.AddMinutes(-2));
            }
            File.WriteAllText(firstOutput, "existing user file");
            File.Copy(sample, Path.Combine(output, "replay-output-loop.mp4"));
            Func<bool> accept = () => true;
            Func<IDisposable> start = () => (IDisposable)Activator.CreateInstance(controllerType, hidden, null,
                new object[] { settings, presetPath, Dispatcher.CurrentDispatcher, null, accept }, null);
            controller = start();
            var model = modelOf.GetValue(controller, null);
            if ((bool)running.GetValue(model)) throw new Exception("Watch rules must start disabled.");
            var remux = CreateWatchRule(ruleType, input, "replay-*.mp4", output, "Remux to MP4", "High quality");
            var overlap = CreateWatchRule(ruleType, input, "replay-*.mp4", output, "Convert with preset", "Discord Free");
            var draft = clone.Invoke(model, new object[0]);
            ((IList)rules.GetValue(draft)).Add(remux);
            ((IList)rules.GetValue(draft)).Add(overlap);
            if (!(bool)apply.Invoke(controller, new[] { draft })) throw new Exception("Could not save opted-in watch rules.");

            // This recording looks old enough but remains locked by its writer.
            using (var locked = new FileStream(unfinished, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var preview = (Task)controllerType.GetMethod("Preview", hidden).Invoke(controller,
                    new[] { draft, remux, (object)System.Threading.CancellationToken.None });
                AwaitTestTask(preview, "watch-rules dry run");
                var matched = (IList)preview.GetType().GetProperty("Result").GetValue(preview, null);
                if (matched.Count != 1 || File.Exists(expected) ||
                    (string)matched[0].GetType().GetProperty("Output").GetValue(matched[0], null) != expected)
                    throw new Exception("Dry run wrote an output, included an unfinished/exported file, or failed to avoid a collision.");

                running.SetValue(draft, true);
                apply.Invoke(controller, new[] { draft });
                AwaitTestTask((Task)poll.Invoke(controller, new object[0]), "first stable sighting");
                if (((IList)entries.GetValue(modelOf.GetValue(controller, null))).Count != 0)
                    throw new Exception("Automation processed a file before two stable sightings.");
                AwaitTestTask((Task)poll.Invoke(controller, new object[0]), "second stable sighting");
                WaitForDispatcher(() => WatchEntryState(entries, modelOf.GetValue(controller, null), latest) == "Completed",
                    "real remux through the Windows export queue");
                if (File.ReadAllText(firstOutput) != "existing user file" || !File.Exists(expected) ||
                    ((IList)entries.GetValue(modelOf.GetValue(controller, null))).Count != 1)
                    throw new Exception("Remux overwrote an output or overlapping rules ran twice.");
            }

            stop.Invoke(controller, new object[] { false });
            controller.Dispose();
            controller = start();
            model = modelOf.GetValue(controller, null);
            if ((bool)running.GetValue(model) || WatchEntryState(entries, model, latest) != "Completed")
                throw new Exception("Pause or durable deduplication did not survive a fresh controller.");
            // File version recorded on disk remains claimed across restarts.
            File.Move(unfinished, Path.ChangeExtension(unfinished, ".tmp"));
            draft = clone.Invoke(model, new object[0]);
            running.SetValue(draft, true);
            apply.Invoke(controller, new[] { draft });
            AwaitTestTask((Task)poll.Invoke(controller, new object[0]), "watch restart");
            AwaitTestTask((Task)poll.Invoke(controller, new object[0]), "watch duplicate check after restart");
            if (Directory.GetFiles(output, "*yö*.mp4").Length != 2)
                throw new Exception("Restart processed an already claimed recording again.");

            // Confirm real decode and no source mutation before exercise of stop.
            RunFfmpeg(Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe"),
                "-v error -i \"" + expected + "\" -map 0:v:0 -f null NUL");
            if (!System.Linq.Enumerable.SequenceEqual(File.ReadAllBytes(latest), File.ReadAllBytes(sample)))
                throw new Exception("Watch-remux altered the source recording.");

            string convert = Path.Combine(input, "convert-yö.mp4");
            File.Copy(sample, convert);
            File.SetLastWriteTimeUtc(convert, DateTime.UtcNow.AddMinutes(-2));
            var conversion = CreateWatchRule(ruleType, input, "convert-*.mp4", output, "Convert with preset", "Discord Free");
            draft = clone.Invoke(modelOf.GetValue(controller, null), new object[0]);
            ((IList)rules.GetValue(draft)).Add(conversion);
            apply.Invoke(controller, new[] { draft });
            AwaitTestTask((Task)poll.Invoke(controller, new object[0]), "conversion first sighting");
            AwaitTestTask((Task)poll.Invoke(controller, new object[0]), "conversion second sighting");
            WaitForDispatcher(() => WatchEntryState(entries, modelOf.GetValue(controller, null), convert) == "Completed", "preset conversion");
            if (!File.Exists(Path.Combine(output, "watched-convert-yö.mp4"))) throw new Exception("Preset export was not written.");

            // Stop a real long export after it is admitted; verify no files published.
            string cancelled = Path.Combine(input, "cancel-watch.mp4");
            RunFfmpeg(Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe"),
                "-stream_loop 5 -i \"" + sample + "\" -c copy \"" + cancelled + "\"");
            File.SetLastWriteTimeUtc(cancelled, DateTime.UtcNow.AddMinutes(-2));
            var slow = CreateWatchRule(ruleType, input, "cancel-*.mp4", output, "Convert with preset", "Discord Nitro");
            draft = clone.Invoke(modelOf.GetValue(controller, null), new object[0]);
            ((IList)rules.GetValue(draft)).Add(slow);
            apply.Invoke(controller, new[] { draft });
            AwaitTestTask((Task)poll.Invoke(controller, new object[0]), "cancel fixture first sighting");
            AwaitTestTask((Task)poll.Invoke(controller, new object[0]), "cancel fixture second sighting");
            stop.Invoke(controller, new object[] { true });
            WaitForDispatcher(() => WatchEntryState(entries, modelOf.GetValue(controller, null), cancelled) == "Cancelled",
                "stop cancelling only the automatic export");
            if (File.Exists(Path.Combine(output, "watched-cancel-watch.mp4")) || !File.Exists(cancelled))
                throw new Exception("Stop published a cancelled output or damaged its source.");

            // Interrupted journal entries must not automatically run again.
            var interrupted = ((IList)entries.GetValue(modelOf.GetValue(controller, null)))[0];
            interrupted.GetType().GetProperty("State").SetValue(interrupted, "Scheduled", null);
            rulesType.GetMethod("Save", hidden).Invoke(modelOf.GetValue(controller, null), new object[] { settings });
            controller.Dispose();
            controller = start();
            if (WatchEntryState(entries, modelOf.GetValue(controller, null), latest) != "Interrupted")
                throw new Exception("An interrupted claim was not available for explicit retry after restart.");
            var uiType = assembly.GetType("JVTWpf.WatchRulesWindow", true);
            window = (Window)Activator.CreateInstance(uiType, hidden, null, new object[] { controller }, null);
            window.Show();
            var grid = (DataGrid)uiType.GetField("RuleRows", hidden).GetValue(window);
            grid.SelectedIndex = 0;
            CapturePresetWindow(window, "jvt-issue-56.png");
        }
        finally
        {
            if (window != null) window.Close();
            if (controller != null) controller.Dispose();
            Directory.Delete(root, true);
        }
        Console.WriteLine("Watch rules verified: locked and overlapping inputs, non-writing preview, collision-safe remux/convert, durable dedup, cancellation and interrupted recovery.");
    }

    private static object CreateWatchRule(Type type, string folder, string pattern, string output, string action, string preset)
    {
        var rule = Activator.CreateInstance(type, true);
        var values = new Dictionary<string, object> { { "Id", Guid.NewGuid() }, { "Source", folder },
            { "Pattern", pattern }, { "Destination", output }, { "Action", action }, { "Preset", preset }, { "Enabled", true } };
        foreach (var value in values) type.GetProperty(value.Key).SetValue(rule, value.Value, null);
        return rule;
    }

    private static string WatchEntryState(FieldInfo field, object model, string path)
    {
        foreach (var entry in (IList)field.GetValue(model))
        {
            var type = entry.GetType();
            if (string.Equals((string)type.GetProperty("Path").GetValue(entry, null), path, StringComparison.OrdinalIgnoreCase))
                return (string)type.GetProperty("State").GetValue(entry, null);
        }
        return null;
    }

    private static void AwaitTestTask(Task task, string context)
    {
        WaitForDispatcher(() => task.IsCompleted, context);
        task.GetAwaiter().GetResult();
    }

    private static void TestPlaybackProxies(MainWindow window, IEditorPlayback player, string dir, string sample)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags methods = BindingFlags.Static | BindingFlags.NonPublic;
        var assembly = typeof(VideoClip).Assembly;
        var type = assembly.GetType("JVTWpf.ProxyOptions", true);
        string root = Path.Combine(Environment.CurrentDirectory, "test proxies");
        var options = Activator.CreateInstance(type, members, null, new object[] { root, 360, 24, 1 }, null);
        var originalOptions = typeof(MainWindow).GetField("proxyOptions", members);
        var previousOptions = originalOptions.GetValue(window);
        originalOptions.SetValue(window, options);
        var cache = assembly.GetType("JVTWpf.ProxyCache", true);
        var create = cache.GetMethod("Create", methods);
        var find = cache.GetMethod("Find", methods);
        var clear = cache.GetMethod("Clear", methods);
        var token = System.Threading.CancellationToken.None;
        var silence = new Action<string>(delegate { });
        var optsArgs = new object[] { options };
        string work = Path.Combine(root, "JVT-proxy-v1");
        Directory.CreateDirectory(work);
        string unrelated = Path.Combine(work, "unrelated-media.mp4");
        File.Copy(sample, unrelated, true);
        var current = (VideoClip)typeof(MainWindow).GetField("currentClip", members).GetValue(window);
        var currentQueue = (IList)typeof(MainWindow).GetField("videoClips", members).GetValue(window);
        int queueCount = currentQueue.Count;
        byte[] sourceBytes = File.ReadAllBytes(sample);
        var dialogType = assembly.GetType("JVTWpf.ProxySettingsWindow", true);
        var dialog = (Window)Activator.CreateInstance(dialogType, members, null, new object[] { window }, null);
        dialog.Show();
        ClickHistoryButton(dialog, "proxyGenerate");
        var status = (TextBlock)dialog.FindName("proxyState");
        var proxyButton = (Button)dialog.FindName("proxySwitch");
        WaitForDispatcher(() => proxyButton.IsEnabled, "verified cache publication for the preview proxy");
        string path = (string)find.Invoke(null, new object[] { sample, options });
        if (path == null || !File.Exists(path) || !status.Text.Contains("validated proxy"))
            throw new Exception("The validated preview proxy was not published.");
        var seek = player.SeekReadyAsync(TimeSpan.FromSeconds(1.31), () => player.IsOpen);
        WaitForDispatcher(() => seek.GetAwaiter().IsCompleted && player.IsPaused && !player.IsSeeking &&
            Math.Abs((player.ActualPosition).TotalSeconds - 1.31) < 0.10,
            "a known decoded original frame before opening the proxy");
        seek.GetAwaiter().GetResult();
        var originalPosition = player.ActualPosition;
        ClickHistoryButton(dialog, "proxySwitch");
        WaitForDispatcher(() => status.Text.Contains("Proxy · exports") && player.IsPaused && !player.IsSeeking &&
            Math.Abs(((player.ActualPosition) - originalPosition).TotalSeconds) <= 0.11,
            "the proxy switch preserving the original decoded playhead and paused state");
        if (!string.Equals(player.MediaPath, path, StringComparison.OrdinalIgnoreCase))
            throw new Exception("The validated preview proxy was not the file opened.");
        if (!object.ReferenceEquals(current, typeof(MainWindow).GetField("currentClip", members).GetValue(window)) ||
            current.filePath != sample)
            throw new Exception("Switching preview altered the authoritative clip.");
        ClickHistoryButton(window, "buttonClipAdd");
        if (currentQueue.Count != queueCount + 1 || ((VideoClip)currentQueue[currentQueue.Count - 1]).filePath != sample ||
            ((VideoClip)typeof(MainWindow).GetField("currentClip", members).GetValue(window)).filePath != sample)
            throw new Exception("Adding a clip during preview used the proxy as its original.");
        currentQueue.RemoveAt(currentQueue.Count - 1);
        if ((int)clear.Invoke(null, optsArgs) != 0 || !File.Exists(path) || !File.Exists(unrelated))
            throw new Exception("Cache clear touched an active proxy or an unrelated file.");

        CapturePresetWindow(dialog, "jvt-issue-62.png");
        ClickHistoryButton(dialog, "proxySwitch");
        WaitForDispatcher(() => !status.Text.Contains("Switching") && player.IsPaused &&
            string.Equals(player.MediaPath, sample, StringComparison.OrdinalIgnoreCase),
            "restoring the original source after preview");
        dialog.Close();
        originalOptions.SetValue(window, previousOptions);
        string ffmpeg = Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe");
        string vfr = Path.Combine(root, "delay-free variable frame timing.mp4");
        RunFfmpeg(ffmpeg, "-y -f lavfi -i testsrc2=s=160x96:r=24 -t 3 -vf \"select='not(mod(n,3))+not(mod(n,7))'\" " +
            "-fps_mode vfr -c:v libx264 -preset ultrafast -an \"" + vfr + "\"");
        string vfrProxy = (string)create.Invoke(null, new object[] { vfr, options, token, silence });
        if (!File.Exists(vfrProxy)) throw new Exception("The compatible VFR proxy did not pass actual seek verification.");
        File.SetLastWriteTimeUtc(vfr, File.GetLastWriteTimeUtc(vfr).AddMinutes(-4));
        if (find.Invoke(null, new object[] { vfr, options }) != null)
            throw new Exception("A modified source incorrectly reused a proxy.");
        File.Delete(vfr);
        if (find.Invoke(null, new object[] { vfr, options }) != null)
            throw new Exception("A missing source incorrectly reused a proxy.");

        string cancelledSource = Path.Combine(root, "cancel me.mp4");
        File.Copy(sample, cancelledSource, true);
        using (var cancellation = new System.Threading.CancellationTokenSource())
        {
            Action<string> cancel = stage => { if (stage == "Generating proxy…") cancellation.Cancel(); };
            try
            {
                create.Invoke(null, new object[] { cancelledSource, options, cancellation.Token, cancel });
                throw new Exception("A cancelled proxy was published.");
            }
            catch (TargetInvocationException ex) { if (!(ex.InnerException is OperationCanceledException)) throw; }
        }
        if (Directory.GetFiles(work, "*.tmp.mp4").Length != 0 ||
            find.Invoke(null, new object[] { cancelledSource, options }) != null)
            throw new Exception("A cancelled proxy left a finished entry or partial output.");

        string shifted = Path.Combine(root, "positive time origin.mp4");
        RunFfmpeg(ffmpeg, "-y -i \"" + sample + "\" -map 0:v:0 -an -c copy -output_ts_offset 2 \"" + shifted + "\"");
        try
        {
            create.Invoke(null, new object[] { shifted, options, token, silence });
            throw new Exception("A nonzero timeline offset was accepted without normalization evidence.");
        }
        catch (TargetInvocationException ex) { if (!(ex.InnerException is InvalidDataException)) throw; }
        var trim = cache.GetMethod("Trim", methods);
        var pin = cache.GetMethod("Pin", methods);
        var unpin = cache.GetMethod("Unpin", methods);
        pin.Invoke(null, new object[] { path });
        try
        {
            trim.Invoke(null, new object[] { work, new FileInfo(path).Length, 0L, false });
            if (!File.Exists(path) || File.Exists(vfrProxy))
                throw new Exception("Budget eviction did not keep the active proxy and discard the unused one.");
        }
        finally { unpin.Invoke(null, new object[] { path }); }
        if ((int)clear.Invoke(null, optsArgs) != 1 || File.Exists(path) || File.Exists(vfrProxy) || !File.Exists(unrelated) ||
            !System.Linq.Enumerable.SequenceEqual(sourceBytes, File.ReadAllBytes(sample)))
            throw new Exception("Clearing the cache did not protect original or unrelated files.");
        Console.WriteLine("Proxy preview verified: actual source swap and resume position, export references retained, VFR seek validation, rejection, cancellation and safe clear.");
    }

    private static void TestVisualTimeline(MainWindow window, IEditorPlayback player, string dir, string sample)
    {
        const BindingFlags nonpublic = BindingFlags.Instance | BindingFlags.NonPublic;
        var toggle = (System.Windows.Controls.Primitives.ToggleButton)window.FindName("visualTimelineToggle");
        var surface = (TimelineSurface)window.FindName("timelineSurface");
        var status = (TextBlock)window.FindName("timelineStatus");
        var previewField = typeof(TimelineSurface).GetField("Preview", nonpublic);
        toggle.IsChecked = true;
        WaitForDispatcher(() => previewField.GetValue(surface) != null, "the visual timeline FFmpeg preview");
        var preview = previewField.GetValue(surface);
        var frames = (Array)preview.GetType().GetField("Frames", nonpublic).GetValue(preview);
        var peaks = (float[])preview.GetType().GetField("Peaks", nonpublic).GetValue(preview);
        if (frames.Length != 8 || frames.GetValue(0) == null ||
            !System.Linq.Enumerable.Any(peaks, value => value > 0.02))
            throw new Exception("The timeline did not populate thumbnails and audio peaks.");
        var begin = typeof(TimelineSurface).GetMethod("StartPointer", nonpublic);
        var endPointer = typeof(TimelineSurface).GetMethod("EndPointer", nonpublic);
        Action<double> seek = fraction =>
        {
            double x = surface.ActualWidth * fraction;
            begin.Invoke(surface, new object[] { x, null });
            endPointer.Invoke(surface, new object[] { x });
        };
        surface.UpdateLayout();
        seek(0.48);
        WaitForDispatcher(() => Math.Abs(player.Position.TotalSeconds - 1.44) < 0.15,
            "a timeline click to seek through the real player");
        ClickHistoryButton(window, "buttonClipStart");
        long marker = (long)typeof(TimelineSurface).GetField("InTicks", nonpublic).GetValue(surface);
        if (Math.Abs(TimeSpan.FromTicks(marker).TotalSeconds - player.Position.TotalSeconds) > 0.075)
            throw new Exception("The visual timeline did not update its trim marker.");
        ClickHistoryButton(window, "timelineZoomIn");
        WaitForDispatcher(() => previewField.GetValue(surface) != null, "the zoomed timeline preview");
        long start = (long)typeof(TimelineSurface).GetField("ViewStart", nonpublic).GetValue(surface);
        long end = (long)typeof(TimelineSurface).GetField("ViewEnd", nonpublic).GetValue(surface);
        if (start <= 0 || Math.Abs(TimeSpan.FromTicks(end - start).TotalSeconds - 1.5) > 0.03)
            throw new Exception("The timeline did not zoom around the playhead.");
        seek(0.75);
        double expected = TimeSpan.FromTicks(start + (end - start) * 3 / 4).TotalSeconds;
        WaitForDispatcher(() => Math.Abs(player.Position.TotalSeconds - expected) < 0.15,
            "a timeline seek in the zoomed viewport");
        ClickHistoryButton(window, "timelineFit");
        WaitForDispatcher(() => object.ReferenceEquals(previewField.GetValue(surface), preview),
            "the original viewport to be reused from cache");
        if (!status.Text.Contains("click") && !status.Text.Contains("Click"))
            throw new Exception("The visual timeline did not report it was ready.");
        CapturePresetWindow(window, "jvt-visual-timeline.png");
        toggle.IsChecked = false;
        if (previewField.GetValue(surface) != null) throw new Exception("Closing the timeline kept stale samples.");

        var sampler = typeof(VideoClip).Assembly.GetType("JVTWpf.TimelineSampler", true);
        const BindingFlags staticInternal = BindingFlags.Static | BindingFlags.NonPublic;
        var map = sampler.GetMethod("TimeAt", staticInternal);
        if ((long)map.Invoke(null, new object[] { -30d, 150d, 250L, 400L }) != 250L ||
            (long)map.Invoke(null, new object[] { 95d, 150d, 250L, 400L }) != 345L ||
            (long)map.Invoke(null, new object[] { 180d, 150d, 250L, 400L }) != 400L)
            throw new Exception("Timeline seek mapping did not clamp or offset the viewport.");
        Console.WriteLine("Visual timeline UI seek, trim, zoom and screenshot passed.");
        string silent = Path.Combine(Environment.CurrentDirectory, "timeline-silent.mp4");
        RunFfmpeg(Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe"),
            "-y -f lavfi -i testsrc2=s=160x96:r=24 -f lavfi -i anullsrc=r=8000:cl=mono " +
            "-t 1.2 -c:v libx264 -c:a aac \"" + silent + "\"");
        byte[] sourceBytes = File.ReadAllBytes(silent);
        var load = sampler.GetMethod("Load", staticInternal);
        var args = new object[] { silent, 0L, TimeSpan.FromSeconds(1).Ticks, true, System.Threading.CancellationToken.None };
        var first = LoadTimelineFixture(load, args);
        var silence = (float[])first.GetType().GetField("Peaks", nonpublic).GetValue(first);
        if (!System.Linq.Enumerable.Any(silence, value => value == 0) ||
            System.Linq.Enumerable.Any(silence, value => value > 0.001))
            throw new Exception("Silent audio was not distinguished from a missing waveform.");
        if (!object.ReferenceEquals(first, LoadTimelineFixture(load, args)))
            throw new Exception("The timeline failed to reuse an unchanged source.");
        File.SetLastWriteTimeUtc(silent, File.GetLastWriteTimeUtc(silent).AddSeconds(3));
        if (object.ReferenceEquals(first, LoadTimelineFixture(load, args)) ||
            !System.Linq.Enumerable.SequenceEqual(sourceBytes, File.ReadAllBytes(silent)))
            throw new Exception("Cache did not invalidate after source identity changed.");
        using (var cancel = new System.Threading.CancellationTokenSource())
        {
            cancel.Cancel();
            args[4] = cancel.Token;
            try { load.Invoke(null, args); throw new Exception("The timeline ignored cancellation."); }
            catch (TargetInvocationException ex) { if (!(ex.InnerException is OperationCanceledException)) throw; }
        }
        Console.WriteLine("Visual timeline verified: real thumbnails and waveform, zoom and seek, trim markers, silent audio, cache invalidation, and cancellation.");
    }

    private static void TestWaveformTracks(string dir)
    {
        const BindingFlags nonpublic = BindingFlags.Instance | BindingFlags.NonPublic;
        var folder = Path.Combine(Path.GetTempPath(), "JVT waveforms " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        MainWindow window = null;
        try
        {
            var ffmpeg = Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe");
            var source = Path.Combine(folder, "two tracks.mp4");
            var noAudio = Path.Combine(folder, "no audio.mp4");
            RunFfmpeg(ffmpeg, "-y -f lavfi -i color=navy:s=160x96:r=24:d=4 " +
                "-f lavfi -i \"aevalsrc=0.1*sin(2*PI*440*t)*lt(t\\,1):s=8000:d=4\" " +
                "-itsoffset 2 -f lavfi -i \"aevalsrc=0.8*sin(2*PI*660*t):s=8000:d=2\" " +
                "-map 0:v -map 1:a -map 2:a -metadata:s:a:0 handler_name=Game -metadata:s:a:1 handler_name=Mic " +
                "-c:v libx264 -c:a aac \"" + source + "\"");
            RunFfmpeg(ffmpeg, "-y -i \"" + source + "\" -an -c:v copy \"" + noAudio + "\"");
            var streams = AudioMixer.Probe(source, CancellationToken.None);
            if (!streams.Select(track => track.Index).SequenceEqual(new[] { 1, 2 }))
                throw new Exception("Waveform test fixture does not have the expected global stream indices.");

            window = LegacyMainWindow();
            typeof(MainWindow).GetProperty("InitialRecording", nonpublic).SetValue(window, source);
            var player = ShowFixtureSource(window, "separate waveform tracks");
            var pause = player.PauseAsync();
            WaitForDispatcher(() => pause.IsCompleted && player.IsPaused, "pause before changing waveform");
            pause.GetAwaiter().GetResult();

            var toggle = (System.Windows.Controls.Primitives.ToggleButton)window.FindName("visualTimelineToggle");
            var surface = (TimelineSurface)window.FindName("timelineSurface");
            var selector = (ComboBox)window.FindName("timelineWaveformTrack");
            var current = (VideoClip)typeof(MainWindow).GetField("currentClip", nonpublic).GetValue(window);
            var customMix = current.CustomAudio;
            var markIn = current.Start;
            var markOut = current.End;
            var playhead = player.Position;
            toggle.IsChecked = true;
            WaitForDispatcher(() => selector.IsVisible && selector.Items.Count == 2 && surface.Preview != null,
                "discovered two named source audio tracks");
            if (selector.SelectedIndex != 0 ||
                selector.Items[0].GetType().GetProperty("Label")?.GetValue(selector.Items[0])?.ToString() != "#1 · Game" ||
                selector.Items[1].GetType().GetProperty("Label")?.GetValue(selector.Items[1])?.ToString() != "#2 · Mic")
                throw new Exception("Waveform track labels or the first-stream default were wrong.");

            var first = surface.Preview;
            if (first.Peaks.Take(48).Max() < .05f || first.Peaks.Skip(160).Max() > .02f)
                throw new Exception("First waveform did not show the short game audio at the start.");
            long start = surface.ViewStart, end = surface.ViewEnd;
            window.Activate();
            selector.Focus();
            var down = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(selector),
                Environment.TickCount, Key.Down) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            selector.RaiseEvent(down);
            if (down.Handled) throw new Exception("The editor stole an arrow key from the waveform track picker.");
            selector.SelectedIndex = 1;
            selector.SelectedIndex = 0;
            selector.SelectedIndex = 1;
            WaitForDispatcher(() => surface.Preview != null && !ReferenceEquals(surface.Preview, first), "last requested track wins");
            var second = surface.Preview;
            if (second.Peaks.Take(96).Any(p => p < 0 || p > .02f) || second.Peaks.Skip(160).Max() < .3f ||
                !ReferenceEquals(first.Frames, second.Frames))
                throw new Exception("The microphone waveform was misaligned, sampled the wrong stream, or redecoded thumbnails.");
            if (start != surface.ViewStart || end != surface.ViewEnd || current.Start != markIn || current.End != markOut ||
                current.CustomAudio != customMix || !player.IsPaused || Math.Abs((player.Position - playhead).TotalMilliseconds) > 40)
                throw new Exception("Waveform selection changed the viewport, edit, export mix, or playback.");
            CapturePresetWindow(window, "jvt-issue-132.png");
            selector.SelectedIndex = 0;
            WaitForDispatcher(() => ReferenceEquals(surface.Preview, first), "first audio waveform reused from track-aware cache");
            selector.SelectedIndex = 1;
            typeof(MainWindow).GetMethod("OpenVideo", nonpublic).Invoke(window, new object[] { noAudio, true });
            WaitForDispatcher(() => !selector.IsVisible && selector.Items.Count == 0 && surface.Preview != null &&
                surface.Preview.Peaks.All(p => p < 0), "switch to a silent source without retaining stale waveform tracks");
            if (ReferenceEquals(surface.Preview, second) || ReferenceEquals(surface.Preview, first))
                throw new Exception("Switching sources reused a previous track's waveform.");
            Console.WriteLine("Waveform track selector: metadata, default, delayed-signal alignment, rapid selection, visualization only, cache and source invalidation passed.");
        }
        finally
        {
            if (window != null) CloseFixtureSource(window);
            Directory.Delete(folder, true);
        }
    }

    private static object LoadTimelineFixture(MethodInfo load, object[] args)
    {
        // Use the same background execution model as the application and keep pumping WPF.
        var task = Task.Run(() => load.Invoke(null, args));
        WaitForDispatcher(() => task.IsCompleted, "the background timeline cache test");
        return task.GetAwaiter().GetResult();
    }

    private static void TestFrameCaptureDecode(string dir)
    {
        const BindingFlags all = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        string folder = Path.Combine(Path.GetTempPath(), "JVT frame " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string source = Path.Combine(folder, "kuvakaappaus ä.mp4");
            string ffmpeg = Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe");
            RunFfmpeg(ffmpeg, "-y -f lavfi -i color=red:s=160x96:r=5:d=2 -vf \"drawbox=color=blue:t=fill:enable='gte(t,1)',select='not(eq(n,2))'\" " +
                "-fps_mode vfr -an -c:v libx264 -bf 0 \"" + source + "\"");
            var clip = new VideoClip { filePath = source, OutputName = "untouched.mp4", Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(2) };
            var assembly = typeof(VideoClip).Assembly;
            var captureType = assembly.GetType("JVTWpf.FrameCapture", true);
            var read = captureType.GetMethod("Read", all);
            var token = System.Threading.CancellationToken.None;
            var sourceResult = read.Invoke(null, new object[] { clip, TimeSpan.FromSeconds(.85), null, token });
            var imageField = captureType.GetField("Image", all);
            var image = (BitmapSource)imageField.GetValue(sourceResult);
            var pixels = new byte[4];
            var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            bgra.CopyPixels(new Int32Rect(20, 20, 1, 1), pixels, 4, 0);
            if (image.PixelWidth != 160 || image.PixelHeight != 96 || pixels[0] < 180 || pixels[2] > 45)
                throw new Exception("Frame capture did not select the first decoded frame after the requested time.");
            var cropType = assembly.GetType("JVTWpf.VideoCrop", true);
            var crop = Activator.CreateInstance(cropType, true);
            foreach (var item in new[] { "Width", "Height", "OutputWidth", "OutputHeight" })
                cropType.GetProperty(item, all).SetValue(crop, 64, null);
            typeof(VideoClip).GetProperty("Crop", all).SetValue(clip, crop, null);
            var presets = assembly.GetType("JVTWpf.ExportPresets", true);
            var defaults = presets.GetMethod("Defaults", all).Invoke(null, new object[0]);
            var preset = ((IList)presets.GetProperty("Items", all).GetValue(defaults, null))[0];
            var cropped = read.Invoke(null, new object[] { clip, TimeSpan.FromSeconds(.85), preset, token });
            var rendered = (BitmapSource)imageField.GetValue(cropped);
            if (rendered.PixelWidth != 64 || rendered.PixelHeight != 64)
                throw new Exception("Rendered frame ignored the stored clip crop.");

            string dest = Path.Combine(folder, "still.png");
            File.WriteAllText(dest, "keep");
            string saved = (string)captureType.GetMethod("SaveWithoutOverwrite", all).Invoke(cropped, new object[] { dest });
            if (saved == dest || File.ReadAllText(dest) != "keep")
                throw new Exception("PNG save replaced an existing file.");
            byte[] png = File.ReadAllBytes(saved);
            if (png.Length < 8 || png[0] != 137 || png[1] != 80 || png[2] != 78 || png[3] != 71)
                throw new Exception("Saved screenshot did not contain PNG image bytes.");
            Console.WriteLine("Frame capture verified next decoded frame, stored crop, Unicode path and collision-safe PNG output.");
        }
        finally { Directory.Delete(folder, true); }
    }

    private static void TestFrameCaptureDialog(MainWindow window, IEditorPlayback player)
    {
        var before = player.ActualPosition;
        Exception error = null;
        bool passed = false;
        int visits = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (s, e) =>
        {
            Window dialog = null;
            foreach (Window entry in Application.Current.Windows)
                if (entry.Title == "Capture video frame") { dialog = entry; break; }
            visits++;
            if (dialog == null || ((Image)dialog.FindName("frameImage")).Source == null)
            {
                if (visits < 280) return;
                timer.Stop();
                error = new Exception("Frame preview did not decode.");
                if (dialog != null) dialog.Close();
                return;
            }
            timer.Stop();
            try
            {
                CapturePresetWindow(dialog, "jvt-issue-49.png");
                ClickHistoryButton(dialog, "copyFrameButton");
                if (!Clipboard.ContainsImage() ||
                    !((TextBlock)dialog.FindName("frameDetails")).Text.Contains("Image copied."))
                    throw new Exception("Frame copy did not put a native image on the Windows clipboard.");
                var data = Clipboard.GetData("PNG") as Stream;
                if (data == null || data.ReadByte() != 137 || data.ReadByte() != 80)
                    throw new Exception("The actual Windows clipboard did not provide PNG image bytes.");
                passed = true;
            }
            catch (Exception ex) { error = ex; }
            finally { dialog.Close(); }
        };
        timer.Start();
        try { ClickHistoryButton(window, "captureFrameButton"); }
        finally { timer.Stop(); }
        if (error != null) throw error;
        if (!passed || (player.ActualPosition) != before || !player.IsPaused)
            throw new Exception("Frame capture did not open or changed the source playhead.");
    }

    private static void TestRenderedPreview(string dir, string sample)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        string folder = Path.Combine(Path.GetTempPath(), "JVT preview fixture " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string ffmpeg = Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe");
            string red = Path.Combine(folder, "left.mp4"), blue = Path.Combine(folder, "right.mp4");
            RunFfmpeg(ffmpeg, "-y -f lavfi -i color=red:s=160x96:r=24:d=4 -f lavfi -i sine=f=440:d=4 -c:v libx264 -c:a aac \"" + red + "\"");
            RunFfmpeg(ffmpeg, "-y -f lavfi -i color=blue:s=160x96:r=24:d=2 -f lavfi -i sine=f=880:d=2 -c:v libx264 -c:a aac \"" + blue + "\"");
            var left = FastClip(red, "left.mp4", 0, 4, false);
            var right = FastClip(blue, "right.mp4", 0, 2, false);
            var assembly = typeof(VideoClip).Assembly;
            var effects = assembly.GetType("JVTWpf.VideoEffects", true);
            var fx = Activator.CreateInstance(effects, true);
            effects.GetProperty("Speed", all).SetValue(fx, 2d, null);
            effects.GetProperty("VideoIn", all).SetValue(fx, 1d, null);
            typeof(VideoClip).GetProperty("Effects", all).SetValue(left, fx, null);
            var presets = assembly.GetType("JVTWpf.ExportPresets", true);
            IList defaults = (IList)presets.GetProperty("Items", all).GetValue(presets.GetMethod("Defaults", all).Invoke(null, new object[0]), null);
            var preset = defaults[0];
            foreach (var value in new[] { "Width=160", "Height=96", "Bitrate=850", "Fps=24" })
            {
                var parts = value.Split('=');
                preset.GetType().GetProperty(parts[0], all).SetValue(preset, int.Parse(parts[1]), null);
            }
            var preview = assembly.GetType("JVTWpf.RenderedPreview", true);
            var snapshot = Activator.CreateInstance(preview, all, null, new object[] { new[] { left }, preset, null, false, null, .65d, .7d, false }, null);
            var token = System.Threading.CancellationToken.None;
            var render = preview.GetMethod("Run", all);
            string path = (string)render.Invoke(snapshot, new object[] { Path.Combine(folder, "private"), token, new Action<double>(delegate { }) });
            string rgb = Path.Combine(folder, "frame.rgb");
            RunFfmpeg(ffmpeg, "-y -i \"" + path + "\" -frames:v 1 -an -c:v rawvideo -threads:v 1 -pix_fmt rgb24 -f rawvideo \"" + rgb + "\"");
            byte[] data = File.ReadAllBytes(rgb);
            if (data.Length != 160 * 96 * 3 || data[0] < 105 || data[0] > 230)
                throw new Exception("Rendered seek restarted the clip fade instead of sampling its original effect time.");
            RunFfmpeg(ffmpeg, "-i \"" + path + "\" -map 0:a:0 -f null NUL");
            var cut = Activator.CreateInstance(preview, all, null, new object[] { new[] { left, right }, preset, null, false, null, 0d, .65d, true }, null);
            string cutFile = (string)render.Invoke(cut, new object[] { Path.Combine(folder, "private-cut"), token, new Action<double>(delegate { }) });
            RunFfmpeg(ffmpeg, "-y -i \"" + cutFile + "\" -an -c:v rawvideo -threads:v 1 -pix_fmt rgb24 -f rawvideo \"" + rgb + "\"");
            data = File.ReadAllBytes(rgb);
            if (data.Length < 20 * 160 * 96 * 3 || data[0] < 180 || data[data.Length - 1] < 180)
                throw new Exception("Rendered cut did not include both sources.");
            using (var cancelled = new System.Threading.CancellationTokenSource())
            {
                cancelled.Cancel();
                string aborted = Path.Combine(folder, "aborted");
                try
                {
                    render.Invoke(cut, new object[] { aborted, cancelled.Token, new Action<double>(delegate { }) });
                    throw new Exception("Cancelled preview rendered media.");
                }
                catch (TargetInvocationException ex) { if (!(ex.InnerException is OperationCanceledException)) throw; }
                if (Directory.Exists(aborted)) throw new Exception("Cancelled preview created a folder.");
            }

            var clip = FastClip(sample, "do-not-export-rendered-preview.mp4", 0, 2, false);
            var queue = new ObservableCollection<VideoClip> { clip };
            var manager = OpenPresetManager(queue, Path.Combine(folder, "local-presets.json"));
            manager.Show();
            ((ComboBox)manager.FindName("comboBoxResolution")).Text = "320x240";
            ((ComboBox)manager.FindName("comboBoxFPS")).Text = "24";
            ((DataGrid)manager.FindName("dataGridClips")).SelectedItem = clip;
            ClickHistoryButton(manager, "renderedPreviewButton");
            Window dialog = null;
            foreach (Window entry in Application.Current.Windows)
                if (entry.Title == "Rendered preview") { dialog = entry; break; }
            if (dialog == null) throw new Exception("Rendered preview dialog did not open.");
            ((TextBox)dialog.FindName("renderedPreviewLength")).Text = "1.5";
            ClickHistoryButton(dialog, "renderedPreviewRender");
            var status = (TextBlock)dialog.FindName("renderedPreviewStatus");
            WaitForDispatcher(() => status.Text.StartsWith("Ready"), "the rendered preview's actual video decoder");
            var player = PlaybackOf(dialog, "player");
            BitmapSource renderedFrame = null;
            // The decoded frame and Flyleaf's public video metadata can become
            // available on different dispatcher turns. Wait for both, not just
            // the first frame; still require a paused native 320px preview.
            if (!TryWaitForDispatcher(() => player.IsOpen && player.HasVideo && player.IsPaused &&
                (renderedFrame = player.Snapshot())?.PixelWidth == 320 && player.VideoWidth == 320, 10000))
                throw new Exception($"Rendered preview should show the paused 320px frame: open={player.IsOpen}, video={player.HasVideo}, paused={player.IsPaused}, width={player.VideoWidth}, snapshot={renderedFrame?.PixelWidth}.");
            if (queue.Count != 1 || clip.End != TimeSpan.FromSeconds(2))
                throw new Exception("Rendered preview changed the clip queue.");
            // The Windows runner intentionally has no audio output. Decode the
            // actual rendered file's audio instead of relying on the audio renderer.
            RunFfmpeg(ffmpeg, "-i \"" + player.MediaPath + "\" -map 0:a:0 -f null NUL");
            CapturePresetWindow(dialog, "jvt-issue-61.png");
            clip.End = TimeSpan.FromSeconds(1.75);
            WaitForDispatcher(() => status.Text.Contains("stale"), "the preview to detect a changed selected clip");
            string staging = (string)dialog.GetType().GetField("currentFolder", all).GetValue(dialog);
            dialog.Close();
            WaitForDispatcher(() => !Directory.Exists(staging), "rendered preview to remove its temporary media");
            manager.Close();
            Console.WriteLine("Rendered preview verified with the production encoder: speed/fade offset, audio decode, adjacent cut, cancellation, stale state and cleanup.");
        }
        finally { Directory.Delete(folder, true); }
    }

    private static void TestLocalizedWorkspace(string sample)
    {
        const BindingFlags helpers = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        const BindingFlags internalInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        var uiText = typeof(MainWindow).Assembly.GetType("JVTWpf.UiText", true);
        var save = uiText.GetMethod("SavePreference", helpers);
        var load = uiText.GetMethod("LoadPreference", helpers);
        var get = uiText.GetMethod("Get", helpers);
        string folder = Path.Combine(Path.GetTempPath(), "jvt-localization-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string language = Path.Combine(folder, "language.txt");
        string settings = Path.Combine(folder, "workspace.txt");
        Window window = null;
        try
        {
            load.Invoke(null, new object[] { language });
            if ((string)get.Invoke(null, new object[] { "Source preview" }) != "Source preview")
                throw new Exception("Missing preferences did not fall back to English.");
            save.Invoke(null, new object[] { "fi", language });
            load.Invoke(null, new object[] { language });
            if ((string)get.Invoke(null, new object[] { "Source preview" }) == "Source preview" ||
                (string)get.Invoke(null, new object[] { "__untranslated_fixture__" }) != "__untranslated_fixture__")
                throw new Exception("The saved Finnish locale or English fallback did not load.");

            var main = LayoutWindow(settings);
            window = main;
            typeof(MainWindow).GetProperty("LanguagePreferenceFile", internalInstance).SetValue(main, language, null);
            typeof(MainWindow).GetProperty("InitialRecording", internalInstance).SetValue(main, sample, null);
            var player = ShowFixtureSource(window, "Finnish workspace");
            TestEditorHelp(main, "unified", "fi");
            ClickHistoryButton(window, "buttonPauseToggle");
            WaitForDispatcher(() => player.IsPaused, "Finnish workspace pause");
            var source = (RadioButton)window.FindName("sourceTab");
            var add = (Button)window.FindName("buttonClipAdd");
            var manager = (ClipsManager)typeof(MainWindow).GetField("managerWindow", internalInstance).GetValue(window);
            var quick = (Button)manager.FindName("quickExportButton");
            if ((string)source.Content != "Lähde-esikatselu" ||
                (string)add.Content == "Add clip (X)" || !((string)quick.Content).StartsWith("Pikavienti") ||
                !((MenuItem)window.FindName("finnishLanguageMenu")).IsChecked)
                throw new Exception("The Finnish workspace did not localize its actual WPF controls.");
            add.ApplyTemplate();
            if (!(add.Template.FindName("Chrome", add) is Border))
                throw new Exception("The modern button template was not loaded.");
            ClickHistoryButton(window, "buttonClipAdd");
            var queue = (IList)typeof(MainWindow).GetField("videoClips", internalInstance).GetValue(window);
            if (queue.Count != 1 || ((VideoClip)queue[0]).OutputName != Path.GetFileName(sample))
                throw new Exception("Localization changed a clip name or broke clip creation.");
            ((DataGrid)manager.FindName("dataGridClips")).SelectedItem = queue[0];
            CapturePresetWindow(window, "jvt-modern-finnish.png");
            var englishMenu = (MenuItem)window.FindName("englishLanguageMenu");
            englishMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            if (File.ReadAllText(language).Trim() != "en" || !englishMenu.IsChecked ||
                (string)source.Content != "Lähde-esikatselu" || queue.Count != 1)
                throw new Exception("View language did not save or disturbed the active workspace before restart.");
            CloseFixtureSource(window);
            window = null;

            load.Invoke(null, new object[] { language });
            if ((string)get.Invoke(null, new object[] { "Source preview" }) != "Source preview")
                throw new Exception("The saved English preference did not round-trip.");
            File.WriteAllText(language, "unknown-language");
            load.Invoke(null, new object[] { language });
            if ((string)get.Invoke(null, new object[] { "Source preview" }) != "Source preview")
                throw new Exception("An invalid locale did not fall back to English.");
        }
        finally
        {
            if (window != null) CloseFixtureSource(window);
            Directory.Delete(folder, true);
            load.Invoke(null, new object[] { language });
        }
        Console.WriteLine("Localization verified: saved English/Finnish preferences, English fallback, actual Finnish WPF controls, modern styles and clip creation.");
    }

    private static void TestTimelinePreferences(string sample)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        string folder = Path.Combine(Path.GetTempPath(), "jvt-timeline-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string layout = Path.Combine(folder, "workspace.txt");
        File.WriteAllLines(layout, new[] { "JVT-workspace-1", "unified", "visible", "hidden", "250", "155" });
        string legacy = File.ReadAllText(layout);
        MainWindow window = null;
        Action<WorkspaceMode> switchMode = mode =>
            typeof(MainWindow).GetMethod("ChangeWorkspaceMode", members).Invoke(window, new object[] { mode });
        Action<bool> toggle = show =>
            ((System.Windows.Controls.Primitives.ToggleButton)window.FindName("visualTimelineToggle")).IsChecked = show;
        Action<bool, string> assertTimeline = (show, label) =>
        {
            bool isChecked = ((System.Windows.Controls.Primitives.ToggleButton)window.FindName("visualTimelineToggle")).IsChecked == true;
            var timeline = (FrameworkElement)window.FindName("visualTimelinePanel");
            var slider = (FrameworkElement)window.FindName("playerTimeSliderCustom");
            if (isChecked != show || (timeline.Visibility == Visibility.Visible) != show ||
                (slider.Visibility == Visibility.Visible) == show)
                throw new Exception("Wrong timeline or replaced slider: " + label);
        };
        try
        {
            window = new MainWindow(layout, WorkspaceMode.Simple) { InitialRecording = sample };
            ShowFixtureSource(window, "timeline settings fixture");
            assertTimeline(false, "Simple default");
            CapturePresetWindow(window, "jvt-issue-115-simple.png");
            switchMode(WorkspaceMode.Advanced);
            assertTimeline(true, "Advanced default");
            CapturePresetWindow(window, "jvt-issue-115-advanced.png");
            switchMode(WorkspaceMode.Simple);
            assertTimeline(false, "Simple default after switching");
            if (Directory.GetFiles(folder, "*-timeline-*.txt").Length != 0)
                throw new Exception("Applying mode defaults wrote an explicit preference.");
            toggle(true);
            switchMode(WorkspaceMode.Advanced);
            assertTimeline(true, "Advanced unchanged by Simple override");
            toggle(false);
            switchMode(WorkspaceMode.Simple);
            assertTimeline(true, "Simple explicit preference");
            switchMode(WorkspaceMode.Advanced);
            assertTimeline(false, "Advanced explicit preference");
            CloseFixtureSource(window);
            window = null;
            window = new MainWindow(layout, WorkspaceMode.Advanced) { InitialRecording = sample };
            ShowFixtureSource(window, "reopened timeline settings fixture");
            assertTimeline(false, "Advanced preference after reopening");
            switchMode(WorkspaceMode.Simple);
            assertTimeline(true, "Simple preference after reopening");
            if (File.ReadAllText(layout) != legacy)
                throw new Exception("Timeline preferences overwrote an existing workspace layout.");
            // Updating an explicit preference must replace the old value without
            // changing the other mode's saved override.
            toggle(false);
            switchMode(WorkspaceMode.Advanced);
            assertTimeline(false, "Advanced preference after changing Simple");
            toggle(true);
            switchMode(WorkspaceMode.Simple);
            assertTimeline(false, "Simple updated override after switching back");
            switchMode(WorkspaceMode.Advanced);
            assertTimeline(true, "Advanced updated override after switching back");
            Console.WriteLine("Timeline visibility passed: per-mode defaults, slider replacement, both saved overrides restored, and safe updates.");
        }
        finally
        {
            if (window != null) CloseFixtureSource(window);
            Directory.Delete(folder, true);
        }
    }

    private static void TestWorkspaceModes(string sample)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags stat = BindingFlags.Static | BindingFlags.NonPublic;
        var assembly = typeof(MainWindow).Assembly;
        var pickerType = assembly.GetType("JVTWpf.WorkspaceModePicker", true);
        var modeType = assembly.GetType("JVTWpf.WorkspaceMode", true);
        var uiText = assembly.GetType("JVTWpf.UiText", true);
        var loadLanguage = uiText.GetMethod("LoadPreference", stat);
        string folder = Path.Combine(Environment.CurrentDirectory, "workspace-modes");
        Directory.CreateDirectory(folder);
        string pref = Path.Combine(folder, "workspace-mode.txt");
        string language = Path.Combine(folder, "language.txt");
        string layout = Path.Combine(folder, "workspace.txt");
        File.WriteAllLines(layout, new[] { "JVT-workspace-1", "unified", "visible", "hidden", "250", "155" });
        var picker = (Window)Activator.CreateInstance(pickerType, hidden, null, new object[] { pref }, null);
        picker.Show();
        if (!((RadioButton)picker.FindName("welcomeSimpleMode")).IsChecked.GetValueOrDefault())
            throw new Exception("Fresh chooser did not recommend Simple.");
        CapturePresetWindow(picker, "jvt-issue-91-welcome-en.png");
        picker.Close();
        if (File.Exists(pref)) throw new Exception("Dismissing the chooser saved an unconfirmed choice.");

        File.WriteAllText(language, "fi");
        try
        {
            loadLanguage.Invoke(null, new object[] { language });
            picker = (Window)Activator.CreateInstance(pickerType, hidden, null, new object[] { pref }, null);
            Exception failure = null;
            picker.Loaded += (s, e) => picker.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (picker.Title == "Welcome to JVT") throw new Exception("Chooser title did not localize.");
                    CapturePresetWindow(picker, "jvt-issue-91-welcome-fi.png");
                    ((RadioButton)picker.FindName("welcomeAdvancedMode")).IsChecked = true;
                    ClickHistoryButton(picker, "confirmWorkspaceMode");
                }
                catch (Exception ex) { failure = ex; picker.Close(); }
            }));
            bool? confirmed = picker.ShowDialog();
            if (failure != null) throw failure;
            if (confirmed != true) throw new Exception("Advanced could not be confirmed in the modal.");
        }
        finally
        {
            File.WriteAllText(language, "en");
            loadLanguage.Invoke(null, new object[] { language });
        }
        var modeLoad = assembly.GetType("JVTWpf.WorkspaceModePreference", true).GetMethod("Load", stat);
        if (!object.Equals(modeLoad.Invoke(null, new object[] { pref }), Enum.Parse(modeType, "Advanced")))
            throw new Exception("Confirmed Advanced mode did not round-trip.");

        string dropped = Path.Combine(folder, "dropped video.mp4");
        string alternate = Path.Combine(folder, "second video.mp4");
        File.Copy(sample, dropped, true);
        File.Copy(sample, alternate, true);
        File.SetLastWriteTimeUtc(dropped, DateTime.UtcNow.AddSeconds(-10));
        File.SetLastWriteTimeUtc(alternate, DateTime.UtcNow.AddSeconds(-10));
        var window = (MainWindow)Activator.CreateInstance(typeof(MainWindow), hidden, null,
            new object[] { layout, Enum.Parse(modeType, "Simple") }, null);
        window.Width = 1366;
        window.Height = 768;
        typeof(MainWindow).GetProperty("InitialRecording", hidden).SetValue(window, sample, null);
        var player = ShowFixtureSource(window, "Simple workspace");
        TestEditorHelp(window, "simple", "en");
        try
        {
            var queue = (IList)typeof(MainWindow).GetField("videoClips", hidden).GetValue(window);
            var project = (ComboBox)window.FindName("projectSourcePicker");
            var manager = (ClipsManager)typeof(MainWindow).GetField("managerWindow", hidden).GetValue(window);
            var quick = (Button)manager.FindName("quickExportButton");
            if (window.FindName("inspectorHost") is FrameworkElement &&
                ((FrameworkElement)window.FindName("inspectorHost")).Visibility != Visibility.Collapsed)
                throw new Exception("Simple showed the advanced inspector.");
            ClickHistoryButton(window, "buttonPauseToggle");
            WaitForDispatcher(() => player.IsPaused, "Simple pause before marking");
            RaiseShortcut((Button)window.FindName("buttonClipStart"), Key.I);
            var positionBeforeOut = player.Position;
            typeof(MainWindow).GetMethod("SeekClamped", hidden).Invoke(window, new object[] { TimeSpan.FromSeconds(0.9) });
            WaitForDispatcher(() => Math.Abs((player.ActualPosition).TotalSeconds - 0.9) < 0.15,
                "the keyboard workflow playhead to reach the out-point");
            RaiseShortcut((Button)window.FindName("buttonClipEnd"), Key.O);
            RaiseShortcut((Button)window.FindName("buttonClipAdd"), Key.X);
            if (queue.Count != 1 || !quick.IsVisible) throw new Exception("Simple lost its clip queue or Quick export.");
            var keyboardClip = (VideoClip)queue[0];
            if (keyboardClip.Start <= TimeSpan.Zero || Math.Abs((keyboardClip.Start - positionBeforeOut).TotalSeconds) > 0.15 ||
                Math.Abs(keyboardClip.End.TotalSeconds - 0.9) > 0.2)
                throw new Exception("I/O/X did not queue the selected source range.");
            var queued = queue[0];
            ClickHistoryButton(window, "quickQueueToggle");
            if (((FrameworkElement)window.FindName("queueHost")).Visibility != Visibility.Visible)
                throw new Exception("Simple queue did not expand.");
            CapturePresetWindow(window, "jvt-issue-91-simple.png");
            ClickHistoryButton(window, "quickQueueToggle");
            window.Width = 910; window.Height = 512; window.UpdateLayout();
            var root = (FrameworkElement)window.Content;
            var footer = (FrameworkElement)window.FindName("exportHost");
            var video = (FrameworkElement)window.FindName("dockPanelPlayerContainer");
            var footerBottom = footer.TranslatePoint(new Point(0, footer.ActualHeight), root).Y;
            if (!quick.IsVisible || video.ActualHeight < 120 || footerBottom > root.ActualHeight + 1)
                throw new Exception("Core controls do not fit the compact logical viewport.");
            CapturePresetWindow(window, "jvt-issue-91-compact-logical.png");
            window.Width = 1366; window.Height = 768; window.UpdateLayout();
            ClickHistoryButton(window, "quickQueueToggle");

            var simple = (RadioButton)window.FindName("simpleModeButton");
            var advanced = (RadioButton)window.FindName("advancedModeButton");
            var pausedPosition = player.Position;
            var parsedModeAdvanced = Enum.Parse(modeType, "Advanced");
            advanced.IsChecked = true;
            if (!object.Equals(modeLoad.Invoke(null, new object[] { pref }), parsedModeAdvanced) ||
                !player.IsPaused || player.Position != pausedPosition || !object.ReferenceEquals(queued, queue[0]) ||
                ((FrameworkElement)window.FindName("inspectorHost")).Visibility != Visibility.Visible ||
                ((FrameworkElement)window.FindName("queueHost")).Visibility != Visibility.Collapsed)
                throw new Exception("Mode switch changed playback/edit state or ignored the saved Advanced layout.");
            CapturePresetWindow(window, "jvt-issue-91-advanced.png");
            var navigation = window.FindName("advancedNavigation") as FrameworkElement;
            if (navigation == null || !navigation.IsVisible) throw new Exception("Advanced workspace tabs are missing.");
            var editorTab = (RadioButton)window.FindName("editorWorkspace");
            var mediaTab = (RadioButton)window.FindName("mediaWorkspace");
            var exportsTab = (RadioButton)window.FindName("exportsWorkspace");
            var settingsTab = (RadioButton)window.FindName("settingsWorkspace");
            var host = (ContentControl)window.FindName("advancedWorkspaceHost");
            mediaTab.IsChecked = true;
            if (!(host.Content is TabControl) || !host.IsVisible)
                throw new Exception("Media did not open inside the workspace.");
            var media = host.Content;
            typeof(MainWindow).GetMethod("ImportIntoProjectMedia", hidden).Invoke(window, new object[] { new[] { alternate } });
            if (!window.Title.EndsWith(Path.GetFileName(sample)) || queue.Count != 1)
                throw new Exception("Adding a project source from Media reopened playback or queued a clip.");
            var filter = (TextBox)typeof(MainWindow).GetField("projectMediaSearch", hidden).GetValue(window);
            var projectRows = (ListBox)typeof(MainWindow).GetField("projectMediaRows", hidden).GetValue(window);
            filter.Text = "second video";
            if (projectRows.Items.Count != 1 || project.Items.Count != 2)
                throw new Exception("Project media search changed the independent source picker.");
            filter.Clear();
            CapturePresetWindow(window, "jvt-issue-91-media.png");
            exportsTab.IsChecked = true;
            var exports = host.Content as TabControl;
            if (exports == null || exports.Items.Count != 2)
                throw new Exception("Exports did not dock jobs and history.");
            CapturePresetWindow(window, "jvt-issue-91-exports.png");
            settingsTab.IsChecked = true;
            if (!(host.Content is ScrollViewer)) throw new Exception("Settings did not open inside the workspace.");
            CapturePresetWindow(window, "jvt-issue-91-settings.png");
            mediaTab.IsChecked = true;
            if (!object.ReferenceEquals(media, host.Content)) throw new Exception("Navigating recreated Media unnecessarily.");
            editorTab.IsChecked = true;
            if (host.Content != null || !player.IsPaused || player.Position != pausedPosition || !object.ReferenceEquals(queued, queue[0]))
                throw new Exception("Advanced navigation did not preserve paused media and edits.");
            simple.IsChecked = true;
            if (((FrameworkElement)window.FindName("queueHost")).Visibility != Visibility.Visible)
                throw new Exception("Returning to Simple lost its independent queue preference.");
            ClickHistoryButton(window, "undoEditButton");
            if (queue.Count != 0) throw new Exception("Mode switching reset undo history.");
            ClickHistoryButton(window, "redoEditButton");

            typeof(MainWindow).GetMethod("OpenDroppedProjectSources", hidden).Invoke(window,
                new object[] { new[] { Path.Combine(folder, "missing.mp4"), dropped, alternate, dropped } });
            WaitForDispatcher(() => window.Title.EndsWith("dropped video.mp4"), "the first valid dropped project source");
            if (queue.Count != 1 || !object.ReferenceEquals(queued, queue[0]) || project.Items.Count != 3)
                throw new Exception("Drop duplicated sources, altered the queue, or failed to register all valid files.");
            var snapshot = typeof(MainWindow).GetMethod("SnapshotSession", hidden).Invoke(window, null);
            var sources = (IList)snapshot.GetType().GetProperty("ProjectSources").GetValue(snapshot, null);
            if (!sources.Contains(alternate)) throw new Exception("Project sources were not retained in the session snapshot.");
            var exportCommand = Enum.Parse(assembly.GetType("JVTWpf.EditorCommand", true), "QuickExport");
            Action requestExport = () => typeof(MainWindow).GetMethod("HandleEditorShortcut", hidden).Invoke(window,
                new object[] { exportCommand, Key.Enter, false });
            var queueType = assembly.GetType("JVTWpf.ExportQueue", true);
            var shared = queueType.GetProperty("Shared", stat).GetValue(null, null);
            var jobs = (IList)queueType.GetField("Jobs", hidden).GetValue(shared);
            int before = jobs.Count;
            var queuedClip = (VideoClip)queue[0];
            queuedClip.Encode = false;
            requestExport();
            if (jobs.Count != before) throw new Exception("A disabled queue unexpectedly fell back to the source.");
            queue.Clear();
            requestExport();
            if (jobs.Count != before) throw new Exception("An unmarked full recording exported unexpectedly.");
            WaitForDispatcher(() => player.IsPlaying && player.Position >= TimeSpan.FromSeconds(0.55), "the dropped clip to reach an in-range mark");
            ClickHistoryButton(window, "buttonPauseToggle");
            WaitForDispatcher(() => player.IsPaused, "pause before marked-range export");
            ClickHistoryButton(window, "buttonClipEnd");
            var markedRange = (VideoClip)typeof(MainWindow).GetMethod("MarkedRangeForQuickExport", hidden).Invoke(window, null);
            if (markedRange == null) throw new Exception("The explicitly marked range is not exportable from Simple.");
            if (!object.Equals(quick.Content, "Export marked range"))
                throw new Exception("The explicitly marked range is exportable but the footer did not update: " + quick.Content);
            ((ComboBox)manager.FindName("presetPicker")).SelectedItem = "Custom";
            ((ComboBox)manager.FindName("comboBoxResolution")).Text = "320x240";
            ((ComboBox)manager.FindName("comboBoxFPS")).Text = "24";
            ((ComboBox)manager.FindName("comboBoxBitrate")).Text = "1000";
            var notifications = (ExportCompletionNotifications)typeof(MainWindow)
                .GetField("exportNotifications", hidden).GetValue(window);
            var priorCorner = notifications.PreferWindows;
            // Keep exercising in-editor feedback independently of shell preferences.
            notifications.SavePreferWindows(false);
            requestExport();
            WaitForDispatcher(() => jobs.Count > before, "the marked-range export to be submitted");
            var job = (ExportJob)jobs[jobs.Count - 1];
            if (job.State != "Pending" && job.State != "Running")
                throw new Exception("The export was not active when testing workspace switches.");
            advanced.IsChecked = true;
            exportsTab.IsChecked = true;
            if (!(host.Content is TabControl) || !object.ReferenceEquals(job, jobs[jobs.Count - 1]) || queue.Count != 0)
                throw new Exception("Navigating during export lost the active job or altered the queue.");
            WaitForDispatcher(() => job.State == "Completed" || job.State == "Failed", "the marked-range export to finish");
            editorTab.IsChecked = true;
            simple.IsChecked = true;
            string output = Path.Combine(AppPaths.Output, markedRange.OutputName);
            if (job.State != "Completed" || !File.Exists(output) || queue.Count != 0)
                throw new Exception("The marked range did not render without altering the queue: " + job.Details);
            window.Activate();
            if (window.IsActive)
            {
                var oldFocus = Keyboard.FocusedElement;
                // Do not enqueue synthetic feedback: this is the one toast from
                // the real export command, including its verified output name.
                WaitForDispatcher(() => notifications.InAppVisible, "the actual marked-range export toast");
                if (!notifications.LastDetail.Contains(Path.GetFileName(output)) ||
                    !ReferenceEquals(Keyboard.FocusedElement, oldFocus))
                    throw new Exception("The single editor toast lost its output name or moved keyboard focus.");
                CapturePresetWindow(window, "jvt-issue-144.png");
                notifications.Hide();
            }
            notifications.SavePreferWindows(priorCorner);
            var ffmpeg = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg", "encoder", "ffmpeg.exe");
            RunFfmpeg(ffmpeg, "-i \"" + output + "\" -map 0:v:0 -f null NUL");
            var ffprobe = Path.ChangeExtension(Path.Combine(Path.GetDirectoryName(ffmpeg), "ffprobe"), ".exe");
            using (var probe = Process.Start(new ProcessStartInfo { FileName = ffprobe, UseShellExecute = false,
                RedirectStandardOutput = true, CreateNoWindow = true,
                Arguments = "-v error -show_entries format=duration -of csv=p=0 \"" + output + "\"" }))
            {
                string raw = probe.StandardOutput.ReadToEnd().Trim();
                probe.WaitForExit();
                double duration;
                if (probe.ExitCode != 0 || !double.TryParse(raw, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out duration) ||
                    Math.Abs(duration - (markedRange.End - markedRange.Start).TotalSeconds) > 0.11)
                    throw new Exception("Quick export did not encode the marked duration: " + raw);
            }
            CapturePresetWindow(window, "jvt-issue-91-marked-range.png");
            var drop = typeof(MainWindow).GetMethod("OpenDroppedProjectSources", hidden);
            drop.Invoke(window, new object[] { new[] { alternate } });
            WaitForDispatcher(() => window.Title.EndsWith("second video.mp4"), "the second project source");
            drop.Invoke(window, new object[] { new[] { dropped } });
            if (!TryWaitForDispatcher(() => window.Title.EndsWith("dropped video.mp4") && player.IsPaused &&
                Math.Abs(((player.ActualPosition) - markedRange.End).TotalSeconds) < 0.18, 25000))
                throw new Exception("Restored draft did not settle. Title: " + window.Title +
                    ", paused: " + player.IsPaused + ", playhead: " + (player.ActualPosition) + ", expected near: " + markedRange.End);
            var resumedDraft = (VideoClip)typeof(MainWindow).GetMethod("MarkedRangeForQuickExport", hidden).Invoke(window, null);
            if (resumedDraft == null || resumedDraft.Start != markedRange.Start || resumedDraft.End != markedRange.End || queue.Count != 0)
                throw new Exception("Switching sources lost the earlier draft marks or changed the queue.");
            var full = (VideoClip)typeof(MainWindow).GetMethod("FullRecordingForExport", hidden).Invoke(window, null);
            if (full == null || full.Start != TimeSpan.Zero || full.End <= resumedDraft.End)
                throw new Exception("The explicit whole-recording export inherited the shorter draft range.");
            int beforeWhole = jobs.Count;
            var wholeMenu = (MenuItem)window.FindName("explicitFullExportMenu");
            wholeMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            WaitForDispatcher(() => jobs.Count > beforeWhole, "the explicitly requested whole recording to enqueue");
            var wholeJob = (ExportJob)jobs[jobs.Count - 1];
            WaitForDispatcher(() => wholeJob.State == "Completed" || wholeJob.State == "Failed", "the whole recording to finish");
            string wholeOutput = Path.Combine(AppPaths.Output, full.OutputName);
            if (wholeJob.State != "Completed" || !File.Exists(wholeOutput) || queue.Count != 0)
                throw new Exception("Whole-recording export altered the queue or did not finish: " + wholeJob.Details);
            var editedClip = FastClip(dropped, "mode-equivalence-advanced.mp4", 0.1, 1.8, false);
            var effectsProperty = typeof(VideoClip).GetProperty("Effects", hidden);
            var effects = Activator.CreateInstance(effectsProperty.PropertyType, true);
            effects.GetType().GetProperty("Speed").SetValue(effects, 1.5d, null);
            effects.GetType().GetProperty("VideoIn").SetValue(effects, 0.2d, null);
            effectsProperty.SetValue(editedClip, effects, null);
            queue.Add(editedClip);
            Action<string> exportAndCheck = name =>
            {
                editedClip.OutputName = name;
                int priorJobs = jobs.Count;
                requestExport();
                WaitForDispatcher(() => jobs.Count > priorJobs, "the current mode's edited clip export");
                var modeJob = (ExportJob)jobs[jobs.Count - 1];
                WaitForDispatcher(() => modeJob.State == "Completed" || modeJob.State == "Failed", "the edited clip to finish");
                if (modeJob.State != "Completed") throw new Exception("The edited clip could not be exported: " + modeJob.Details);
            };
            advanced.IsChecked = true;
            editorTab.IsChecked = true;
            exportAndCheck("mode-equivalence-advanced.mp4");
            simple.IsChecked = true;
            if (!((Button)window.FindName("workspaceAdvancedEdits")).IsVisible)
                throw new Exception("Simple hid the indication that this clip has advanced edits.");
            exportAndCheck("mode-equivalence-simple.mp4");
            string outputFolder = AppPaths.Output;
            string advancedFrames = Path.Combine(folder, "advanced.md5");
            string simpleFrames = Path.Combine(folder, "simple.md5");
            RunFfmpeg(ffmpeg, "-y -i \"" + Path.Combine(outputFolder, "mode-equivalence-advanced.mp4") + "\" -map 0:v:0 -f framemd5 \"" + advancedFrames + "\"");
            RunFfmpeg(ffmpeg, "-y -i \"" + Path.Combine(outputFolder, "mode-equivalence-simple.mp4") + "\" -map 0:v:0 -f framemd5 \"" + simpleFrames + "\"");
            var advancedHashes = File.ReadAllLines(advancedFrames).Where(line => !line.StartsWith("#", StringComparison.Ordinal)).ToArray();
            var simpleHashes = File.ReadAllLines(simpleFrames).Where(line => !line.StartsWith("#", StringComparison.Ordinal)).ToArray();
            if (advancedHashes.Length == 0 || !advancedHashes.SequenceEqual(simpleHashes) || queue.Count != 1)
                throw new Exception("The advanced edit's exported frames or queue changed in Simple.");
        }
        finally { CloseFixtureSource(window); }
        Console.WriteLine("Workspace modes verified: chooser dismissal, confirmed preference, Finnish UI, paused state and undo across mode switches, and multi-file drops.");
    }

    private static void TestEditorHelp(MainWindow main, string layout, string language)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var editor = typeof(MainWindow);
        var queue = (IList)editor.GetField("videoClips", hidden).GetValue(main);
        int startCount = queue.Count;
        var guideMenu = (MenuItem)main.FindName("quickStartGuideMenu");
        guideMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var guide = (Window)editor.GetField("quickStartGuide", hidden).GetValue(main);
        if (guide == null || !guide.IsVisible || guide.Title != (language == "fi" ? "Pikaopas" : "Quick-start guide"))
            throw new Exception("Help did not open the localized offline guide.");
        if (layout != "legacy") CapturePresetWindow(guide, "jvt-issue-77-guide-" + language + ".png");
        guide.Close();

        var tourMenu = (MenuItem)main.FindName("interactiveTourMenu");
        tourMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var tour = (Window)editor.GetField("editorTour", hidden).GetValue(main);
        if (tour == null || !tour.IsVisible || tour.Title != (language == "fi" ? "Opastettu kierros" : "Interactive tour"))
            throw new Exception("Help did not open the localized interactive tour.");
        var selected = tour.GetType().GetProperty("HighlightedControl", hidden);
        var counter = (TextBlock)tour.FindName("tourCounter");
        if (!counter.Text.Contains("1")) throw new Exception("Tour did not start at the setup step.");
        if (language == "fi" && (!object.Equals(((Button)tour.FindName("tourBack")).Content, "Takaisin") ||
            !object.Equals(((Button)tour.FindName("tourNext")).Content, "Seuraava")))
            throw new Exception("Tour navigation did not localize.");
        ClickHistoryButton(tour, "tourNext");
        ClickHistoryButton(tour, "tourNext");
        WaitForDispatcher(() => object.ReferenceEquals(selected.GetValue(tour, null), main.FindName("buttonClipStart")),
            "the real Mark in control to receive the tour outline");
        if (layout == "simple") CapturePresetWindow(main, "jvt-issue-77-highlight.png");
        if (layout != "legacy") CapturePresetWindow(tour, "jvt-issue-77-tour-" + language + ".png");
        ClickHistoryButton(tour, "tourBack");
        if (!counter.Text.Contains("2")) throw new Exception("Tour Back did not work.");
        ClickHistoryButton(tour, "tourRestart");
        if (!counter.Text.Contains("1") || ((Button)tour.FindName("tourBack")).IsEnabled)
            throw new Exception("Tour Restart did not return to setup.");
        ClickHistoryButton(tour, "tourSkip");
        if (tour.IsVisible || selected.GetValue(tour, null) != null || queue.Count != startCount)
            throw new Exception("Skipping the tour left an outline or altered the editing queue.");
        Console.WriteLine("Help and tour verified in " + layout + " (" + language + ").");
    }

    private static void TestClipRangeEdits(string sample, string dir)
    {
        const BindingFlags internals = BindingFlags.Instance | BindingFlags.NonPublic;
        var mainType = typeof(MainWindow);
        var fixture = Path.Combine(Environment.CurrentDirectory, "range-edit-fixture");
        Directory.CreateDirectory(fixture);
        var window = LayoutWindow(Path.Combine(fixture, "workspace.txt"));
        mainType.GetProperty("InitialRecording", internals).SetValue(window, sample, null);
        var sourceBytes = File.ReadAllBytes(sample);
        var player = ShowFixtureSource(window, "range-edit workspace");
        ClickHistoryButton(window, "buttonPauseToggle");
        WaitForDispatcher(() => player.IsPaused, "paused range fixture");
        var manager = (ClipsManager)mainType.GetField("managerWindow", internals).GetValue(window);
        var grid = (DataGrid)manager.FindName("dataGridClips");
        var queue = (IList)mainType.GetField("videoClips", internals).GetValue(window);
        var original = FastClip(sample, "range-fixture.mp4", 0, 3, true);
        var effectsProperty = typeof(VideoClip).GetProperty("Effects", internals);
        var effectsType = effectsProperty.PropertyType;
        var effects = Activator.CreateInstance(effectsType, true);
        effectsType.GetProperty("Speed").SetValue(effects, 2.0, null);
        effectsType.GetProperty("Text").SetValue(effects, "Late overlay", null);
        effectsType.GetProperty("TextStart").SetValue(effects, 0.35, null);
        effectsType.GetProperty("TextEnd").SetValue(effects, 1.4, null);
        effectsType.GetProperty("VideoIn").SetValue(effects, 0.4, null);
        effectsType.GetProperty("VideoOut").SetValue(effects, 0.4, null);
        effectsProperty.SetValue(original, effects, null);
        queue.Add(original);
        grid.SelectedItem = original;

        var editing = typeof(VideoClip).Assembly.GetType("JVTWpf.ClipRangeEditing", true);
        var canSplit = editing.GetMethod("CanSplit", BindingFlags.Static | BindingFlags.NonPublic);
        if ((bool)canSplit.Invoke(null, new object[] { original, TimeSpan.Zero }) ||
            (bool)canSplit.Invoke(null, new object[] { original, TimeSpan.FromSeconds(3) }))
            throw new Exception("Invalid endpoint splits were accepted.");

        var seek = player.SeekReadyAsync(TimeSpan.FromSeconds(1.5), () => player.IsOpen);
        WaitForDispatcher(() => seek.GetAwaiter().IsCompleted && !player.IsSeeking &&
            Math.Abs((player.ActualPosition).TotalSeconds - 1.5) <= 0.15, "interior source playhead");
        var splitMenu = (MenuItem)manager.FindName("splitClipMenu");
        splitMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (queue.Count != 2) throw new Exception("Queue context menu did not split at the source playhead.");
        var left = (VideoClip)queue[0];
        var right = (VideoClip)queue[1];
        var leftFx = effectsProperty.GetValue(left, null);
        var rightFx = effectsProperty.GetValue(right, null);
        if (left.Start != original.Start || right.End != original.End || left.End != right.Start ||
            left.filePath != sample || right.filePath != sample || left.OutputName == right.OutputName ||
            object.ReferenceEquals(leftFx, rightFx) || object.ReferenceEquals(rightFx, effects))
            throw new Exception("Split did not create ordered, independently editable clips.");
        if ((double)effectsType.GetProperty("Speed").GetValue(rightFx, null) != 2.0 ||
            Math.Abs((double)effectsType.GetProperty("TextStart").GetValue(rightFx, null)) > 0.001 ||
            Math.Abs((double)effectsType.GetProperty("TextEnd").GetValue(leftFx, null) - left.Length.TotalSeconds / 2) > 0.001 ||
            (double)effectsType.GetProperty("VideoIn").GetValue(rightFx, null) != 0 ||
            (double)effectsType.GetProperty("VideoOut").GetValue(leftFx, null) != 0)
            throw new Exception("Clip speed, overlay timing, or edge fades did not survive split.");
        ClickHistoryButton(manager, "undoQueueButton");
        if (queue.Count != 1 || !object.ReferenceEquals(queue[0], original)) throw new Exception("Split was not one reversible edit.");
        ClickHistoryButton(manager, "redoQueueButton");
        if (queue.Count != 2 || !object.ReferenceEquals(queue[1], right)) throw new Exception("Split redo did not restore original fragments.");
        ClickHistoryButton(manager, "undoQueueButton");
        grid.SelectedItem = original;

        ((System.Windows.Controls.Primitives.ToggleButton)window.FindName("visualTimelineToggle")).IsChecked = true;
        EditClipRangeDialog(window, "timelineEditClip", "0.8", "2.1", true);
        if (queue.Count != 2 || ((VideoClip)queue[0]).End != TimeSpan.FromSeconds(0.8) ||
            ((VideoClip)queue[1]).Start != TimeSpan.FromSeconds(2.1))
            throw new Exception("Removing the marked interior did not retain both edges in sequence order.");
        ClickHistoryButton(manager, "undoQueueButton");
        grid.SelectedItem = original;

        EditClipRangeDialog(manager, "editSelectedRange", "0", "0.6", false);
        if (queue.Count != 1 || ((VideoClip)queue[0]).Start != TimeSpan.FromSeconds(0.6))
            throw new Exception("Range deletion at the start did not retain the right edge.");
        ClickHistoryButton(manager, "undoQueueButton");
        grid.SelectedItem = original;
        EditClipRangeDialog(manager, "editSelectedRange", "0", "3", false);
        if (queue.Count != 0) throw new Exception("Deleting a full range did not remove the queue item.");
        ClickHistoryButton(manager, "undoQueueButton");
        grid.SelectedItem = original;

        var switchLayout = mainType.GetMethod("RequestWorkspaceLayout", internals);
        if (!(bool)switchLayout.Invoke(window, new object[] { false, false })) throw new Exception("Legacy layout unavailable.");
        string folder = AppPaths.Output;
        Directory.CreateDirectory(folder);
        string collision = Path.Combine(folder, "range-fixture-01.mp4");
        File.WriteAllBytes(collision, new byte[] { 1 });
        ((MenuItem)manager.FindName("duplicateClipMenu")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (queue.Count != 2 || ((VideoClip)queue[1]).OutputName != "range-fixture-02.mp4")
            throw new Exception("Legacy duplicate did not give an unused output name.");
        var duplicate = (VideoClip)queue[1];
        if (object.ReferenceEquals(effectsProperty.GetValue(duplicate, null), effects) || duplicate.Length != original.Length)
            throw new Exception("Duplicate shared mutable effect settings or lost the range.");
        ClickHistoryButton(manager, "undoQueueButton");
        if (queue.Count != 1) throw new Exception("Duplicate was not one reversible edit.");
        ClickHistoryButton(manager, "redoQueueButton");
        if (!(bool)switchLayout.Invoke(window, new object[] { true, false })) throw new Exception("Cannot return to unified layout.");
        string session = Path.Combine(fixture, "clip-range.jvt.json");
        mainType.GetMethod("SaveSessionTo", internals).Invoke(window, new object[] { session });
        mainType.GetMethod("OpenSessionFrom", internals).Invoke(window, new object[] { session });
        queue = (IList)mainType.GetField("videoClips", internals).GetValue(window);
        if (queue.Count != 2 || ((VideoClip)queue[1]).OutputName != duplicate.OutputName ||
            effectsProperty.GetValue(queue[1], null) == null)
            throw new Exception("Duplicate/range settings did not survive session restore.");
        if (!System.Linq.Enumerable.SequenceEqual(sourceBytes, File.ReadAllBytes(sample)) ||
            File.ReadAllBytes(collision)[0] != 1)
            throw new Exception("An edit modified a recording or existing export.");
        File.Delete(collision);
        CloseFixtureSource(window);
        Console.WriteLine("Range editing verified: split, remove interior/edge/full, speed/fades/timing, duplicate, collision checks, undo/redo and session restore in both layouts.");
    }

    private static void EditClipRangeDialog(Window route, string button, string from, string to, bool screenshot)
    {
        Exception failure = null;
        bool handled = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (sender, args) =>
        {
            var dialog = System.Linq.Enumerable.FirstOrDefault(
                System.Linq.Enumerable.Cast<Window>(Application.Current.Windows), w => w.Title == "Quick clip editing");
            if (dialog == null) return;
            timer.Stop();
            try
            {
                ((TextBox)dialog.FindName("removeFrom")).Text = from;
                ((TextBox)dialog.FindName("removeTo")).Text = to;
                if (screenshot) CapturePresetWindow(dialog, "jvt-issue-44.png");
                ClickHistoryButton(dialog, "removeMarkedRange");
                handled = true;
            }
            catch (Exception ex) { failure = ex; dialog.Close(); }
        };
        timer.Start();
        try { ClickHistoryButton(route, button); }
        finally { timer.Stop(); }
        if (failure != null) throw failure;
        if (!handled) throw new Exception("Range editor did not open.");
    }

    private static void TestRecordingSetupWizard(string dir, string sample)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags stat = BindingFlags.Static | BindingFlags.NonPublic;
        var assembly = typeof(MainWindow).Assembly;
        var type = assembly.GetType("JVTWpf.RecordingSetupWizard", true);
        var candidateType = assembly.GetType("JVTWpf.RecordingFolderCandidate", true);
        var discovery = assembly.GetType("JVTWpf.RecordingDiscovery", true);
        var startup = assembly.GetType("JVTWpf.App", true).GetMethod("ShouldOfferRecordingSetup", stat);
        string folder = Path.Combine(Environment.CurrentDirectory, "setup-wizard-smoke");
        string fixture = Path.Combine(folder, "Video clips");
        string excluded = Path.Combine(folder, "Windows");
        Directory.CreateDirectory(fixture);
        Directory.CreateDirectory(excluded);
        File.Copy(sample, Path.Combine(fixture, "example.mp4"), true);
        File.Copy(sample, Path.Combine(excluded, "ignored.mp4"), true);
        string preference = Path.Combine(folder, "recording-setup.json");
        string recent = Path.Combine(folder, "recording-folders.json");
        string library = Path.Combine(folder, "media-library.json");
        if (!(bool)startup.Invoke(null, new object[] { folder })) throw new Exception("Fresh setup did not offer onboarding.");
        string existing = Path.Combine(folder, "workspace.txt");
        File.WriteAllText(existing, "old user config");
        if ((bool)startup.Invoke(null, new object[] { folder })) throw new Exception("Upgrade incorrectly forced setup.");
        File.Delete(existing);
        var parse = discovery.GetMethod("ParseObsFolders", stat);
        var fromObs = (IEnumerable<string>)parse.Invoke(null, new object[] { new[] {
            "[SimpleOutput]", "FilePath=" + fixture, "[AdvOut]", "RecFilePath=not-a-local-path", "FFFilePath=" + fixture
        } });
        if (fromObs.Count() != 2 || fromObs.Any(p => p != fixture)) throw new Exception("Nonstandard OBS location parsing failed.");
        var search = discovery.GetMethod("Search", stat);
        var hits = (IList)search.Invoke(null, new object[] { new[] { folder, folder }, new[] { "OBS Studio", "Xbox Game Bar" }, null,
            System.Threading.CancellationToken.None });
        if (hits.Count != 1 || !object.Equals(hits[0].GetType().GetProperty("Folder").GetValue(hits[0], null), fixture))
            throw new Exception("Discovery failed to deduplicate roots or skip the protected folder.");
        try
        {
            search.Invoke(null, new object[] { new[] { folder }, new string[0], null, new System.Threading.CancellationToken(true) });
            throw new Exception("Cancelled discovery continued.");
        }
        catch (TargetInvocationException ex) { if (!(ex.InnerException is OperationCanceledException)) throw; }

        var make = new Func<string, Window>(runtime => (Window)Activator.CreateInstance(type, hidden, null,
            new object[] { runtime, preference, recent, library, null }, null));
        var wizard = make(Path.Combine(folder, "missing-runtime"));
        wizard.Show();
        var next = (Button)wizard.FindName("nextRecordingSetup");
        if (next.IsEnabled || ((Button)wizard.FindName("skipRecordingSetup")).IsEnabled)
            throw new Exception("Missing dependencies did not gate optional setup.");
        wizard.Close();
        if (File.Exists(preference)) throw new Exception("Cancelling persisted setup choices.");

        wizard = make(Path.Combine(dir, "ffmpeg"));
        Exception failure = null;
        var deadline = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (s, e) =>
        {
            if (!((Button)wizard.FindName("nextRecordingSetup")).IsEnabled)
            {
                if (deadline.ElapsedMilliseconds < 18000) return;
                timer.Stop();
                failure = new Exception("Timed out checking the setup wizard's installed dependencies.");
                wizard.Close();
                return;
            }
            timer.Stop();
            try
            {
                CapturePresetWindow(wizard, "jvt-issue-95-dependencies.png");
                ClickHistoryButton(wizard, "nextRecordingSetup");
                var apps = (IList)type.GetField("appChoices", hidden).GetValue(wizard);
                ((CheckBox)apps[0]).IsChecked = true;
                ((CheckBox)apps[3]).IsChecked = true;
                CapturePresetWindow(wizard, "jvt-issue-95-apps.png");
                ClickHistoryButton(wizard, "nextRecordingSetup");
                var driveRows = (IList)type.GetField("driveChoices", hidden).GetValue(wizard);
                if (driveRows.Cast<CheckBox>().Any(row => row.IsChecked == true))
                    throw new Exception("Setup selected a drive without approval.");
                var selected = Activator.CreateInstance(candidateType, hidden, null, new object[] { fixture, "Test folder" }, null);
                type.GetMethod("AddCandidate", hidden).Invoke(wizard, new object[] { selected, true });
                type.GetMethod("AddCandidate", hidden).Invoke(wizard, new object[] { selected, true });
                CapturePresetWindow(wizard, "jvt-issue-95-locations.png");
                ClickHistoryButton(wizard, "nextRecordingSetup");
                ((CheckBox)type.GetField("library", hidden).GetValue(wizard)).IsChecked = true;
                CapturePresetWindow(wizard, "jvt-issue-95-review.png");
                ClickHistoryButton(wizard, "nextRecordingSetup");
                if (wizard.IsVisible) throw new Exception("Setup did not apply reviewed folders.");
            }
            catch (Exception ex) { failure = ex; wizard.Close(); }
        };
        timer.Start();
        try { wizard.ShowDialog(); }
        finally { timer.Stop(); }
        if (failure != null) throw failure;
        if ((bool)startup.Invoke(null, new object[] { folder }) || !File.Exists(recent) || !File.Exists(library))
            throw new Exception("Setup did not preserve completion and approved stores.");
        var recordingsType = assembly.GetType("JVTWpf.RecordingFolders", true);
        var settings = recordingsType.GetMethod("Load", stat).Invoke(null, new object[] { recent });
        var paths = (IList)recordingsType.GetProperty("Paths").GetValue(settings, null);
        if (paths.Count != 1 || !paths.Contains(fixture) || (bool)recordingsType.GetProperty("LoadOnStartup").GetValue(settings, null))
            throw new Exception("Reviewed folders were duplicated or playback-on-startup was enabled without a choice.");
        Console.WriteLine("Recording setup verified: startup and upgrade gates, cancel, two apps, approved stores, no implicit scan, and protected traversal.");
    }

    private static void TestCombinedFfmpegSetup()
    {
        var playback = FfmpegSetupSequence.Component.Playback;
        var encoder = FfmpegSetupSequence.Component.Encoder;
        var invoked = new List<FfmpegSetupSequence.Component>();
        var totals = new List<int>();
        var healthy = new HashSet<FfmpegSetupSequence.Component>();
        var attempts = 0;
        var result = FfmpegSetupSequence.RunAsync(true, true, (component, progress, token) =>
        {
            invoked.Add(component);
            progress.Report(Tuple.Create("Downloading… {0}%", 50));
            progress.Report(Tuple.Create("Verifying the archive checksum…", -1));
            if (component == encoder && attempts++ == 0) throw new InvalidDataException("SHA-256 mismatch");
            healthy.Add(component);
            return Task.FromResult((string)null);
        }, (_, _, _, overall) => totals.Add(overall), CancellationToken.None).GetAwaiter().GetResult();
        if (!invoked.SequenceEqual(new[] { playback, encoder }) || !result.Completed.SequenceEqual(new[] { playback }) ||
            result.StoppedAt != encoder || !(result.Error is InvalidDataException) || !totals.SequenceEqual(totals.OrderBy(n => n)) || totals.Max() >= 100)
            throw new Exception("Combined setup did not retain playback after encoder checksum failure or completed before validation.");
        invoked.Clear();
        result = FfmpegSetupSequence.RunAsync(!healthy.Contains(playback), !healthy.Contains(encoder),
            (component, _, _) => { invoked.Add(component); healthy.Add(component); return Task.FromResult((string)null); },
            (_, _, _, _) => { }, CancellationToken.None).GetAwaiter().GetResult();
        if (!invoked.SequenceEqual(new[] { encoder }) || !result.Completed.SequenceEqual(invoked) || healthy.Count != 2)
            throw new Exception("Retry attempted to replace working playback, or did not finish the encoder.");
        invoked.Clear();
        using (var cancellation = new CancellationTokenSource())
        {
            result = FfmpegSetupSequence.RunAsync(true, true, (component, _, token) =>
            {
                invoked.Add(component);
                cancellation.Cancel();
                token.ThrowIfCancellationRequested();
                return Task.FromResult((string)null);
            }, (_, _, _, _) => { }, cancellation.Token).GetAwaiter().GetResult();
        }
        if (!invoked.SequenceEqual(new[] { playback }) || !result.Cancelled || result.StoppedAt != playback || result.Completed.Count != 0)
            throw new Exception("Cancellation started another download or claimed to install an unfinished component.");
        invoked.Clear();
        result = FfmpegSetupSequence.RunAsync(true, false,
            (component, _, _) => { invoked.Add(component); throw new System.Net.Http.HttpRequestException("offline"); },
            (_, _, _, _) => { }, CancellationToken.None).GetAwaiter().GetResult();
        if (!invoked.SequenceEqual(new[] { playback }) || !(result.Error is System.Net.Http.HttpRequestException) || result.Completed.Count != 0)
            throw new Exception("Combined setup did not isolate a playback network failure with an already healthy encoder.");
        Console.WriteLine("Combined FFmpeg setup: partial success, only-missing retry, checksum and network failures, cancellation, and monotonic progress.");
    }

    private static void TestFFmpegSetupAssistant(string bin)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        var assembly = typeof(MainWindow).Assembly;
        var inspect = assembly.GetType("JVTWpf.FFmpegSetupCheck", true).GetMethod("Inspect",
            BindingFlags.Static | BindingFlags.NonPublic);
        string root = Path.Combine(bin, "ffmpeg");
        string scratch = Path.Combine(Path.GetTempPath(), "JVT setup test " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            var missing = (string[])inspect.Invoke(null, new object[] { scratch, false, System.Threading.CancellationToken.None });
            if (missing.Length != 3 || !missing[0].StartsWith("Missing") ||
                missing[1] != "Missing ffmpeg.exe" || missing[2] != "Missing ffprobe.exe")
                throw new Exception("Clean setup did not identify each missing FFmpeg component.");
            File.WriteAllText(Path.Combine(scratch, "avcodec-63.dll"), "not a PE file");
            File.WriteAllText(Path.Combine(scratch, "ffmpeg.exe"), "not a PE file");
            var corrupt = (string[])inspect.Invoke(null, new object[] { scratch, false, System.Threading.CancellationToken.None });
            if (!corrupt[0].StartsWith("Incompatible x64 DLL") || !corrupt[1].StartsWith("Incompatible Windows executable"))
                throw new Exception("Setup did not identify incompatible local binaries.");

            string imported = Path.Combine(scratch, "bin");
            Directory.CreateDirectory(imported);
            File.Copy(Path.Combine(root, "encoder", "ffmpeg.exe"), Path.Combine(imported, "ffmpeg.exe"));
            var candidate = (string[])inspect.Invoke(null, new object[] { scratch, false, System.Threading.CancellationToken.None });
            if (candidate[1] != "Incompatible Windows executable: ffmpeg.exe")
                throw new Exception("A corrupt top-level encoder was hidden by a different bin candidate.");
            File.Delete(Path.Combine(scratch, "ffmpeg.exe"));
            candidate = (string[])inspect.Invoke(null, new object[] { scratch, false, System.Threading.CancellationToken.None });
            if (candidate[1] != "File found · not executed" || candidate[2] != "Missing ffprobe.exe")
                throw new Exception("Inspecting extracted files did not preserve the no-execution boundary.");

            using (var cancellation = new System.Threading.CancellationTokenSource())
            {
                cancellation.Cancel();
                try
                {
                    inspect.Invoke(null, new object[] { root, true, cancellation.Token });
                    throw new Exception("Setup ignored cancellation.");
                }
                catch (TargetInvocationException ex)
                {
                    if (!(ex.InnerException is OperationCanceledException)) throw;
                }
            }

            var runtime = (string[])inspect.Invoke(null, new object[] { root, true, System.Threading.CancellationToken.None });
            if (!runtime[0].StartsWith("Files found") || !runtime[1].StartsWith("Verified") || !runtime[2].StartsWith("Verified"))
                throw new Exception("Expected compatible playback, encoder, and ffprobe: " + string.Join(" / ", runtime));

            var type = assembly.GetType("JVTWpf.FFmpegSetupWindow", true);
            string empty = Path.Combine(scratch, "fresh");
            Directory.CreateDirectory(empty);
            var fresh = new FFmpegSetupWindow(empty);
            fresh.Show();
            try
            {
                var primary = (Button)type.GetField("installRequired", members).GetValue(fresh);
                var separate = (Button)type.GetField("playbackInstallButton", members).GetValue(fresh);
                WaitForDispatcher(() => primary.IsVisible && primary.IsEnabled, "combined install button");
                if (separate.IsVisible) throw new Exception("Individual install button escaped the collapsed advanced controls.");
                CapturePresetWindow(fresh, "jvt-issue-127.png");
            }
            finally { fresh.Close(); }

            var modal = (Window)Activator.CreateInstance(type, members, null, new object[] { root, null }, null);
            modal.Show();
            try
            {
                var ready = (Button)type.GetField("recheck", members).GetValue(modal);
                var probe = (TextBlock)type.GetField("probeStatus", members).GetValue(modal);
                WaitForDispatcher(() => ready.IsEnabled && probe.Text.StartsWith("Verified"), "FFmpeg setup assistant recheck");
                CapturePresetWindow(modal, "jvt-issue-58.png");
            }
            finally { modal.Close(); }
        }
        finally { Directory.Delete(scratch, true); }
        Console.WriteLine("FFmpeg setup verified: missing/corrupt dependencies, local file-only inspection, cancellation, real installed tool checks and WPF checklist.");
    }

    private static void TestPlaybackDependencyArchive()
    {
        const BindingFlags hidden = BindingFlags.Static | BindingFlags.NonPublic;
        var assembly = typeof(MainWindow).Assembly;
        var extract = assembly.GetType("JVTWpf.FlyleafDependencyInstaller", true).GetMethod("ExtractExact", hidden);
        var redirect = assembly.GetType("JVTWpf.FfmpegDependencyInstaller", true).GetMethod("IsGitHubAssetRedirect", hidden);
        foreach (var uri in new[] { "https://github.com/elsewhere", "http://release-assets.githubusercontent.com/github-production-release-asset/x",
            "https://release-assets.githubusercontent.com:8443/github-production-release-asset/x",
            "https://release-assets.githubusercontent.com.example.test/github-production-release-asset/x" })
            if ((bool)redirect.Invoke(null, new object[] { new Uri(uri) })) throw new Exception("Unexpected asset redirect allowed.");
        if (!(bool)redirect.Invoke(null, new object[] { new Uri("https://release-assets.githubusercontent.com/github-production-release-asset/x") }))
            throw new Exception("Expected GitHub asset redirect was rejected.");

        var root = Path.Combine(Path.GetTempPath(), "JVT playback archive " + Guid.NewGuid().ToString("N"));
        var payload = Path.Combine(root, "payload");
        Directory.CreateDirectory(payload);
        var archive = Path.Combine(root, "fixture.zip");
        Action<string, int, bool> make = (extra, flags, omitLibrary) =>
        {
            using (var stream = File.Create(archive))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                foreach (var name in FlyleafRuntime.NativeLibraries.Skip(omitLibrary ? 1 : 0).Concat(new[] { "LICENSE.txt" }))
                    using (var entry = zip.CreateEntry(name).Open()) entry.WriteByte(42);
                if (extra != null)
                {
                    var item = zip.CreateEntry(extra);
                    item.ExternalAttributes = flags;
                    using (var entry = item.Open()) entry.WriteByte(42);
                }
            }
        };
        try
        {
            foreach (var bad in new[] { "../outside.dll", "avcodec-63.dll", "unrelated.dll", "LICENSE.txt" })
            {
                make(bad, bad == "LICENSE.txt" ? unchecked((int)0xa0000000) : 0, false);
                ExpectInstallFailure(() => extract.Invoke(null, new object[] { archive, payload, CancellationToken.None }), typeof(InvalidDataException));
                if (Directory.GetFiles(payload).Length != 0) throw new Exception("Rejected playback ZIP wrote files.");
            }
            make(null, 0, true);
            ExpectInstallFailure(() => extract.Invoke(null, new object[] { archive, payload, CancellationToken.None }), typeof(InvalidDataException));
            make(null, 0, false);
            ExpectInstallFailure(() => extract.Invoke(null, new object[] { archive, payload, new CancellationToken(true) }), typeof(OperationCanceledException));
            extract.Invoke(null, new object[] { archive, payload, CancellationToken.None });
            if (Directory.GetFiles(payload).Length != 8 || File.Exists(Path.Combine(payload, "ffmpeg.exe")) ||
                !File.Exists(Path.Combine(payload, "UPSTREAM-LICENSE.txt")))
                throw new Exception("The playback extractor did not retain only the native library set and license.");
        }
        finally { Directory.Delete(root, true); }
        Console.WriteLine("Playback ZIP checks passed: exact output mapping, missing DLL, unexpected DLL, traversal, duplicates, links, cancellation, and restricted redirects.");
    }

    private static void TestVerifiedDependencyInstall(string bin)
    {
        const BindingFlags hidden = BindingFlags.Static | BindingFlags.NonPublic;
        var assembly = typeof(MainWindow).Assembly;
        var type = assembly.GetType("JVTWpf.FfmpegDependencyInstaller", true);
        var extract = type.GetMethod("ExtractExact", hidden);
        var copy = type.GetMethod("CopyDownloadAsync", hidden);
        var activate = type.GetMethod("Activate", hidden);
        var token = CancellationToken.None;
        const string prefix = "ffmpeg-9.1-essentials_build/";
        string root = Path.Combine(Path.GetTempPath(), "JVT catalog test " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string zip = Path.Combine(root, "fixture.zip"), payload = Path.Combine(root, "payload");
            Directory.CreateDirectory(payload);
            Action<string, int, bool> archive = (extra, flags, omitProbe) =>
            {
                if (File.Exists(zip)) File.Delete(zip);
                using (var stream = File.Create(zip))
                using (var z = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    foreach (var name in new[] { "bin/ffmpeg.exe", "bin/ffprobe.exe", "LICENSE", "README.txt" })
                    {
                        if (omitProbe && name.EndsWith("ffprobe.exe")) continue;
                        using (var entry = z.CreateEntry(prefix + name).Open()) entry.WriteByte(42);
                    }
                    if (extra != null)
                    {
                        var e = z.CreateEntry(extra);
                        e.ExternalAttributes = flags;
                        using (var entry = e.Open()) entry.WriteByte(3);
                    }
                }
            };
            foreach (var bad in new[] { prefix + "../escape.exe", prefix + "bin/FFMPEG.EXE", prefix + "bin/not-approved.exe",
                "C:/escape.exe", prefix + "doc/link.html" })
            {
                archive(bad, bad.EndsWith("link.html") ? unchecked((int)0xa0000000) : 0, false);
                ExpectInstallFailure(() => extract.Invoke(null, new object[] { zip, payload, token }), typeof(InvalidDataException));
                if (Directory.GetFiles(payload).Length != 0) throw new Exception("Unsafe ZIP wrote a file before validation.");
            }
            archive(null, 0, true);
            ExpectInstallFailure(() => extract.Invoke(null, new object[] { zip, payload, token }), typeof(InvalidDataException));
            archive(null, 0, false);
            var digest = type.GetMethod("VerifyDigest", hidden);
            ExpectInstallFailure(() => digest.Invoke(null, new object[] { zip, new string('0', 64), token }), typeof(InvalidDataException));
            extract.Invoke(null, new object[] { zip, payload, token });
            if (Directory.GetFiles(payload).Length != 4) throw new Exception("Approved extraction did not retain both source notices.");
            var validate = type.GetMethod("ValidatePair", hidden);
            ExpectInstallFailure(() => validate.Invoke(null, new object[] { payload, root, token }), typeof(InvalidDataException));
            File.Copy(Path.Combine(bin, "ffmpeg", FlyleafRuntime.FolderName, "avcodec-63.dll"), Path.Combine(payload, "ffmpeg.exe"), true);
            ExpectInstallFailure(() => validate.Invoke(null, new object[] { payload, root, token }), typeof(InvalidDataException));

            var old = Path.Combine(root, "encoder");
            Directory.CreateDirectory(old);
            string preserved = Path.Combine(old, "ffmpeg.exe");
            File.WriteAllText(preserved, "prior");
            ExpectInstallFailure(() => activate.Invoke(null, new object[] { payload, old,
                new Action<string>(_ => { throw new IOException("Simulated activation failure."); }) }), typeof(IOException));
            if (File.ReadAllText(preserved) != "prior" || !Directory.Exists(payload))
                throw new Exception("Activation rollback failed to return the old encoder and staged directory.");
            var unrelated = Path.Combine(old, "keep-me.dat");
            File.WriteAllText(unrelated, "unrelated");
            ExpectInstallFailure(() => activate.Invoke(null, new object[] { payload, old, new Action<string>(_ => { }) }), typeof(IOException));
            if (File.ReadAllText(unrelated) != "unrelated") throw new Exception("Activation touched unrelated contents.");
            string blocked = Path.Combine(root, "blocked-target");
            File.WriteAllText(blocked, "not a directory");
            ExpectInstallFailure(() => activate.Invoke(null, new object[] { payload, blocked, new Action<string>(_ => { }) }), typeof(IOException));

            using (var cancelled = new CancellationTokenSource())
            {
                Action<int, long, CancellationToken> copyBytes = (size, expected, cancellation) =>
                {
                    using (var from = new MemoryStream(new byte[size]))
                    using (var to = new MemoryStream())
                        ((Task)copy.Invoke(null, new object[] { from, to, expected, null, cancellation })).GetAwaiter().GetResult();
                };
                ExpectInstallFailure(() => copyBytes(4, 5L, token), typeof(InvalidDataException));
                ExpectInstallFailure(() => copyBytes(6, 5L, token), typeof(InvalidDataException));
                cancelled.Cancel();
                ExpectInstallFailure(() => copyBytes(5, 5L, cancelled.Token), typeof(OperationCanceledException));
                copyBytes(5, 5L, token);
            }

            var uiType = assembly.GetType("JVTWpf.FFmpegSetupWindow", true);
            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
            string viewRoot = Path.Combine(root, "missing");
            var view = (Window)Activator.CreateInstance(uiType, members, null, new object[] { viewRoot, null }, null);
            view.Show();
            try
            {
                var primary = (Button)uiType.GetField("installRequired", members).GetValue(view);
                var button = (Button)uiType.GetField("installButton", members).GetValue(view);
                WaitForDispatcher(() => primary.IsVisible && primary.IsEnabled, "combined setup with missing tools");
                if (button.IsVisible) throw new Exception("Separate encoder repair should be hidden initially.");
                var advanced = ((StackPanel)((ScrollViewer)view.Content).Content).Children.OfType<Expander>().Single();
                advanced.IsExpanded = true;
                WaitForDispatcher(() => button.IsVisible && button.IsEnabled, "advanced encoder repair with missing tools");
                if (Directory.Exists(viewRoot)) throw new Exception("Opening setup modified the filesystem without approval.");
                CapturePresetWindow(view, "jvt-issue-110-install.png");
            }
            finally { view.Close(); }

            if (Environment.GetEnvironmentVariable("JVT_INSTALLER_ONLINE") == "1")
            {
                File.Delete(unrelated);
                var install = type.GetMethod("InstallAsync", hidden);
                using (var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4)))
                {
                    var first = (Task<string>)install.Invoke(null, new object[] { root, null, timeout.Token });
                    string backup = first.GetAwaiter().GetResult();
                    if (backup == null || File.ReadAllText(Path.Combine(backup, "ffmpeg.exe")) != "prior" ||
                        !File.Exists(Path.Combine(old, "ffprobe.exe")) || !File.Exists(Path.Combine(old, "UPSTREAM-LICENSE.txt")) ||
                        !File.Exists(Path.Combine(old, "JVT-ENCODER-SOURCE.txt")))
                        throw new Exception("The verified real package failed to install or retain the old setup and source notices.");
                    var stamp = File.GetLastWriteTimeUtc(preserved);
                    var keep = (Task<string>)install.Invoke(null, new object[] { root, null, timeout.Token });
                    if (keep.GetAwaiter().GetResult() != null || File.GetLastWriteTimeUtc(preserved) != stamp)
                        throw new Exception("Setup attempted to replace a working pair.");
                    if (Directory.GetDirectories(root, ".encoder-stage-*").Length != 0)
                        throw new Exception("Temporary installer files were left after installation.");
                }
                Console.WriteLine("Approved Gyan.dev encoder downloaded, digest verified, x64 FFmpeg and FFprobe tested, staged and installed; backup and working-pair preservation verified.");
            }
        }
        finally { Directory.Delete(root, true); }
        Console.WriteLine("Dependency installer verified: staged allowlist, path traversal and link rejection, wrong architecture, checksum, incomplete and oversized downloads, cancellation, rollback, protected files, paths with spaces, and opt-in setup UI.");
    }

    private static void ExpectInstallFailure(Action action, Type type)
    {
        try { action(); }
        catch (Exception ex)
        {
            var failure = ex is TargetInvocationException ? ex.InnerException : ex;
            if (type.IsInstanceOfType(failure)) return;
            throw;
        }
        throw new Exception("Expected installer failure: " + type.Name);
    }

    private static void TestLoudness(string dir)
    {
        const BindingFlags internals = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags staticInternal = BindingFlags.Static | BindingFlags.NonPublic;
        string ffmpeg = Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe");
        string source = Path.Combine(Environment.CurrentDirectory, "loudness-fixture.mkv");
        RunFfmpeg(ffmpeg, "-y -f lavfi -i testsrc2=s=160x96:r=24 -f lavfi -i sine=frequency=700:sample_rate=48000 " +
            "-f lavfi -i sine=frequency=1000:sample_rate=48000 -f lavfi -i anullsrc=r=48000:cl=mono " +
            "-filter_complex \"[1:a]volume=0.25[quiet];[2:a]volume=7[hot]\" " +
            "-map 0:v:0 -map \"[quiet]\" -map \"[hot]\" -map 3:a:0 -t 3 -c:v libx264 -c:a pcm_s16le \"" + source + "\"");
        var assembly = typeof(VideoClip).Assembly;
        var engine = assembly.GetType("JVTWpf.ClipLoudness", true);
        var analyze = engine.GetMethod("Analyze", staticInternal);
        var read = engine.GetMethod("TryMeasurement", staticInternal);
        var meter = engine.GetMethod("MeasureOutput", staticInternal);
        var setting = typeof(VideoClip).GetProperty("Loudness", internals);
        var clip = FastClip(source, "loudness-verified.mp4", 0.15, 2.85, false);
        var shortClip = FastClip(source, "loudness-short.mp4", 0, 0.2, false);
        var silence = FastClip(source, "loudness-silent.mp4", 0, 2.7, false);
        SetLoudnessTracks(silence, false, 3);
        SetLoudnessTracks(clip, true, 1, 2);
        var rowsType = typeof(List<>).MakeGenericType(engine.GetNestedType("Result", BindingFlags.NonPublic));
        var token = System.Threading.CancellationToken.None;
        if (analyze.Invoke(null, new object[] { shortClip, -16.0, -1.0, Activator.CreateInstance(rowsType), token }) != null ||
            analyze.Invoke(null, new object[] { silence, -16.0, -1.0, Activator.CreateInstance(rowsType), token }) != null)
            throw new Exception("Short or silent audio unexpectedly produced gain.");
        using (var canceled = new System.Threading.CancellationTokenSource())
        {
            canceled.Cancel();
            try
            {
                analyze.Invoke(null, new object[] { clip, -16.0, -1.0, Activator.CreateInstance(rowsType), canceled.Token });
                throw new Exception("Canceled analysis executed.");
            }
            catch (TargetInvocationException ex) { if (!(ex.InnerException is OperationCanceledException)) throw; }
        }

        using (var canceled = new System.Threading.CancellationTokenSource())
        {
            canceled.CancelAfter(300);
            try
            {
                meter.Invoke(null, new object[] { "-re -f lavfi -i sine=frequency=500:duration=30 -af loudnorm=print_format=json", canceled.Token });
                throw new Exception("A cancellation did not stop the running FFmpeg analysis.");
            }
            catch (TargetInvocationException ex) { if (!(ex.InnerException is OperationCanceledException)) throw; }
        }
        var combined = FastClip(source, "loudness-mixed.mp4", 0.2, 2.8, false);
        SetLoudnessTracks(combined, false, 1, 2);
        var mixSettings = analyze.Invoke(null, new object[] { combined, -16.0, -6.0, Activator.CreateInstance(rowsType), token });
        if (mixSettings == null || ((double[])engine.GetProperty("Gains").GetValue(mixSettings, null)).Length != 1)
            throw new Exception("Mixed tracks were not measured as a single output.");
        string fixture = Path.Combine(Environment.CurrentDirectory, "loudness-session");
        Directory.CreateDirectory(fixture);
        var main = LayoutWindow(Path.Combine(fixture, "workspace.txt"));
        main.Show();
        var queue = (IList)typeof(MainWindow).GetField("videoClips", internals).GetValue(main);
        var manager = (ClipsManager)typeof(MainWindow).GetField("managerWindow", internals).GetValue(main);
        queue.Add(clip);
        queue.Add(shortClip);
        Exception error = null;
        bool applied = false, started = false;
        int elapsed = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (sender, args) =>
        {
            var dialog = System.Linq.Enumerable.FirstOrDefault(
                System.Linq.Enumerable.Cast<Window>(Application.Current.Windows), w => w.Title == "Analyze loudness");
            if (dialog == null) return;
            try
            {
                if (!started)
                {
                    started = true;
                    ((TextBox)dialog.FindName("loudnessTarget")).Text = "-16";
                    ((TextBox)dialog.FindName("loudnessCeiling")).Text = "-6";
                    ClickHistoryButton(dialog, "runLoudness");
                    return;
                }
                if (!((Button)dialog.FindName("applyLoudness")).IsEnabled)
                {
                    if (++elapsed < 600) return;
                    throw new Exception("No loudness proposal appeared.");
                }
                var rows = (DataGrid)dialog.FindName("loudnessRows");
                if (rows.Items.Count != 3) throw new Exception("Batch analysis did not list both separate tracks and the short clip.");
                CapturePresetWindow(dialog, "jvt-issue-48.png");
                timer.Stop();
                ClickHistoryButton(dialog, "applyLoudness");
                applied = true;
            }
            catch (Exception ex) { error = ex; timer.Stop(); dialog.Close(); }
        };
        timer.Start();
        try { ClickHistoryButton(manager, "loudnessQueueButton"); }
        finally { timer.Stop(); }
        if (error != null) throw error;
        if (!applied || setting.GetValue(clip, null) == null || setting.GetValue(shortClip, null) != null)
            throw new Exception("Analysis changed skipped clips or did not save its proposal.");
        var gains = (double[])engine.GetProperty("Gains").GetValue(setting.GetValue(clip, null), null);
        if (gains.Length != 2 || gains[0] < 10 || gains[1] > -2)
            throw new Exception("Separate track gains did not match the known quiet/near-peak fixture.");
        ClickHistoryButton(manager, "undoQueueButton");
        if (setting.GetValue(clip, null) != null) throw new Exception("Batch loudness could not be undone once.");
        ClickHistoryButton(manager, "redoQueueButton");
        if (setting.GetValue(clip, null) == null) throw new Exception("Loudness redo lost the proposal.");

        var normalized = new ObservableCollection<VideoClip> { clip };
        var encoderType = assembly.GetType("JVTWpf.FFmpegEncoder", true);
        var encoder = Activator.CreateInstance(encoderType, new object[] { normalized });
        var encode = encoderType.GetMethod("Encode");
        var output = (IList)encode.Invoke(encoder, new object[] { 160, 96, 700, 24, false, 0L, true });
        if (output.Count != 1 || !FastMode(output[0]).Contains("loudness normalization requires encoding"))
            throw new Exception("Export silently copied a clip with loudness adjustment.");
        var file = (string)output[0].GetType().GetProperty("Path").GetValue(output[0], null);
        for (int i = 0; i < 2; i++)
        {
            var measured = (string)meter.Invoke(null, new object[] { "-i \"" + file + "\" -map 0:a:" + i + " -af loudnorm=print_format=json", token });
            object[] values = { measured, 0.0, 0.0 };
            if (!(bool)read.Invoke(null, values) || (double)values[2] > -6.0 ||
                (i == 0 && Math.Abs((double)values[1] + 16) > 2.0))
                throw new Exception("Decoded output missed the target or violated the peak ceiling.");
        }
        queue.Remove(shortClip);
        string session = Path.Combine(fixture, "normalized.jvt.json");
        typeof(MainWindow).GetMethod("SaveSessionTo", internals).Invoke(main, new object[] { session });
        typeof(MainWindow).GetMethod("OpenSessionFrom", internals).Invoke(main, new object[] { session });
        queue = (IList)typeof(MainWindow).GetField("videoClips", internals).GetValue(main);
        if (setting.GetValue(queue[0], null) == null) throw new Exception("Session did not restore loudness gain.");
        main.Close();
        Console.WriteLine("Loudness verified: real separate FFmpeg tracks, ceiling and decoded output, short/silent/cancel, undo and session.");
    }

    private static void SetLoudnessTracks(VideoClip clip, bool separate, params int[] indices)
    {
        var property = typeof(VideoClip).GetProperty("CustomAudio", BindingFlags.Instance | BindingFlags.NonPublic);
        var mixType = property.PropertyType;
        var trackType = typeof(VideoClip).Assembly.GetType("JVTWpf.AudioTrackMix", true);
        var tracks = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(trackType));
        foreach (int i in indices)
        {
            object row = Activator.CreateInstance(trackType, true);
            trackType.GetProperty("Stream").SetValue(row, i, null);
            tracks.Add(row);
        }
        object mix = Activator.CreateInstance(mixType, true);
        mixType.GetProperty("Tracks").SetValue(mix, tracks, null);
        mixType.GetProperty("Separate").SetValue(mix, separate, null);
        property.SetValue(clip, mix, null);
    }

    private static void TestStoryboard(string sample)
    {
        const BindingFlags internals = BindingFlags.Instance | BindingFlags.NonPublic;
        var mainType = typeof(MainWindow);
        var fixture = Path.Combine(Environment.CurrentDirectory, "storyboard-fixture");
        Directory.CreateDirectory(fixture);
        var path = Path.Combine(fixture, "workspace.txt");
        var pref = Path.Combine(fixture, "view.txt");
        if (File.Exists(pref)) File.Delete(pref);
        var window = LayoutWindow(path);
        mainType.GetProperty("InitialRecording", internals).SetValue(window, sample, null);
        var player = ShowFixtureSource(window, "storyboard source playback");
        ClickHistoryButton(window, "buttonPauseToggle");
        WaitForDispatcher(() => player.IsPaused, "paused storyboard source");
        ClickHistoryButton(window, "buttonEncode"); // Open the collapsed queue as a user would.
        window.UpdateLayout();
        var queueHost = (FrameworkElement)window.FindName("queueHost");
        WaitForDispatcher(() => queueHost.IsVisible && queueHost.ActualHeight >= 94,
            "the opened queue to complete layout before using the storyboard");
        var manager = (ClipsManager)mainType.GetField("managerWindow", internals).GetValue(window);
        var queue = (IList)mainType.GetField("videoClips", internals).GetValue(window);
        var grid = (DataGrid)manager.FindName("dataGridClips");
        var cards = (ListBox)manager.FindName("queueStoryboardCards");
        var toggle = (System.Windows.Controls.Primitives.ToggleButton)manager.FindName("queueStoryboardToggle");
        typeof(ClipsManager).GetProperty("StoryboardPreferenceFile", internals).SetValue(manager, pref, null);
        var first = FastClip(sample, "01 · Opening.mp4", 0, 1, true);
        var second = FastClip(sample, "02 · Best moment.mp4", 0.5, 2.5, false);
        var third = FastClip(Path.Combine(fixture, "missing.mp4"), "03 · Missing source.mp4", 0, 0.5, true);
        var fourth = FastClip(sample, "04 · Finish.mp4", 1, 2.5, true);
        var fx = typeof(VideoClip).GetProperty("Effects", internals);
        var speed = Activator.CreateInstance(fx.PropertyType, true);
        fx.PropertyType.GetProperty("Speed").SetValue(speed, 2.0, null);
        fx.SetValue(second, speed, null);
        var thumbnail = (BitmapSource)mainType.GetMethod("CapturePlayerThumbnail", internals).Invoke(window, new object[0]);
        first.thumbnail = second.thumbnail = fourth.thumbnail = thumbnail;
        queue.Add(first); queue.Add(second); queue.Add(third); queue.Add(fourth);

        toggle.IsChecked = true;
        toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        window.UpdateLayout();
        WaitForDispatcher(() => cards.IsVisible && !grid.IsVisible,
            "the storyboard to replace the clip list in the opened queue");
        if (cards.Items.Count != 4 || !object.ReferenceEquals(cards.ItemsSource, grid.ItemsSource))
            throw new Exception("Storyboard did not use the single shared four-clip queue.");
        if (!File.Exists(pref) || File.ReadAllText(pref).Trim() != "storyboard")
            throw new Exception("Storyboard did not save its selected queue view.");
        if (first.StoryboardMissing || !third.StoryboardMissing || first.StoryboardDuration != second.StoryboardDuration)
            throw new Exception("Storyboard did not report source presence and speed-adjusted clip durations.");
        cards.SelectedItem = second;
        if (!object.ReferenceEquals(grid.SelectedItem, second)) throw new Exception("Card did not select its queue item.");
        ClickHistoryButton(manager, "moveClipUpButton");
        if (queue[0] != second || cards.Items[0] != second) throw new Exception("Existing reorder did not affect storyboard.");
        ClickHistoryButton(manager, "undoQueueButton");
        if (queue[0] != first || cards.Items[0] != first) throw new Exception("Undo did not restore storyboard order.");

        var mapField = typeof(ClipsManager).GetField("storyboardMap", internals);
        object map = mapField.GetValue(manager);
        var hit = map.GetType().GetMethod("AtFraction", internals);
        var duration = map.GetType().GetProperty("Duration", internals);
        if (Math.Abs((double)duration.GetValue(map, null) - 4.0) > 0.001)
            throw new Exception("Storyboard total did not adjust for clip speed.");
        object point = hit.Invoke(map, new object[] { 0.375 });
        if (point.GetType().GetField("Clip", internals).GetValue(point) != second ||
            (TimeSpan)point.GetType().GetField("Source", internals).GetValue(point) != TimeSpan.FromSeconds(1.5))
            throw new Exception("Duration strip did not translate a speed-adjusted position back to source time.");

        var seek = typeof(ClipsManager).GetMethod("SeekStoryboard", internals);
        var sourceSeek = (Task)seek.Invoke(manager, new[] { point });
        WaitForDispatcher(() => sourceSeek.IsCompleted && !player.IsSeeking &&
            Math.Abs((player.ActualPosition).TotalSeconds - 1.5) <= 0.15, "storyboard strip source seek");
        sourceSeek.GetAwaiter().GetResult();
        CapturePresetWindow(window, "jvt-issue-52.png");

        ClickHistoryButton(manager, "sequencePreviewButton");
        var sequence = (Window)mainType.GetField("dockedSequence", internals).GetValue(window);
        var mergeOnly = (CheckBox)sequence.FindName("sequenceMergeOnly");
        if (mergeOnly.IsChecked != true || Math.Abs((double)duration.GetValue(mapField.GetValue(manager), null) - 3.0) > 0.001)
            throw new Exception("Merge-only sequence did not narrow the duration strip.");
        mergeOnly.IsChecked = false;
        if (Math.Abs((double)duration.GetValue(mapField.GetValue(manager), null) - 4.0) > 0.001)
            throw new Exception("Turning merge-only off did not restore the full duration strip.");
        var previewRows = (ListBox)sequence.FindName("sequenceRows");
        previewRows.SelectedIndex = 3;
        if (!object.ReferenceEquals(grid.SelectedItem, fourth) || !object.ReferenceEquals(cards.SelectedItem, fourth))
            throw new Exception("Sequence selection did not synchronize with both queue presentations.");
        ((RadioButton)window.FindName("sourceTab")).IsChecked = true;
        var released = (Task)mainType.GetField("sequenceRelease", internals).GetValue(window);
        WaitForDispatcher(() => released.IsCompleted, "closing storyboard sequence");
        released.GetAwaiter().GetResult();

        while (queue.Count < 184) queue.Add(FastClip(sample, "Extra " + queue.Count + ".mp4", 0, 0.75, false));
        manager.UpdateLayout();
        window.UpdateLayout();
        if (cards.Items.Count != 184 || cards.ItemContainerGenerator.ContainerFromIndex(183) != null)
            throw new Exception("A long storyboard did not virtualize offscreen cards.");
        var latest = hit.Invoke(mapField.GetValue(manager), new object[] { 1.0 });
        if (latest.GetType().GetField("Clip", internals).GetValue(latest) != queue[183])
            throw new Exception("Far edge of a long storyboard did not map to the final clip.");

        var change = mainType.GetMethod("RequestWorkspaceLayout", internals);
        if (!(bool)change.Invoke(window, new object[] { false, false }) || !cards.IsVisible || Window.GetWindow(cards) != manager)
            throw new Exception("Storyboard was not preserved in separate windows.");
        toggle.IsChecked = false;
        toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        if (!grid.IsVisible || cards.IsVisible || File.ReadAllText(pref).Trim() != "list")
            throw new Exception("Separate-window queue could not return to the saved list view.");
        File.WriteAllText(pref, "storyboard");
        typeof(ClipsManager).GetMethod("LoadStoryboardPreference", internals).Invoke(manager, new object[0]);
        if (!cards.IsVisible || !toggle.IsChecked.Value) throw new Exception("Saved storyboard choice did not reload.");
        window.Close();
        Console.WriteLine("Storyboard verified: shared selection/reorder/undo, virtualization, duration scaling, source seek, merge-only sync, missing frames and saved view.");
    }

    private static string ShortcutCommand(Key key, ModifierKeys modifiers, DependencyObject focused)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(MainWindow).Assembly.GetType("JVTWpf.ShortcutMap", true);
        var map = type.GetProperty("Current", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null, null);
        return type.GetMethod("Find", members, null,
            new[] { typeof(Key), typeof(ModifierKeys), typeof(DependencyObject), typeof(DependencyObject) }, null)
            .Invoke(map, new object[] { key, modifiers, focused, null }).ToString();
    }

    private static void TestShortcutPreferences(string sample)
    {
        const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic;
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        var assembly = typeof(MainWindow).Assembly;
        var type = assembly.GetType("JVTWpf.ShortcutMap", true);
        var commandType = assembly.GetType("JVTWpf.EditorCommand", true);
        var defaultMap = type.GetMethod("DefaultMap", statics);
        var apply = type.GetMethod("Apply", statics);
        var replace = type.GetMethod("Replace", members);
        var problem = type.GetMethod("Problem", members);
        var draft = defaultMap.Invoke(null, new object[0]);
        object undo = Enum.Parse(commandType, "Undo");
        object add = Enum.Parse(commandType, "AddClip");
        replace.Invoke(draft, new object[] { add, Key.O, ModifierKeys.None });
        if (!((string)problem.Invoke(draft, new[] { add })).Contains("Conflicts"))
            throw new Exception("Shortcut validation accepted a duplicate key.");
        replace.Invoke(draft, new object[] { add, Key.F4, ModifierKeys.Alt });
        if (!((string)problem.Invoke(draft, new[] { add })).Contains("Reserved"))
            throw new Exception("Shortcut validation accepted an OS shortcut.");
        replace.Invoke(draft, new object[] { add, Key.E, ModifierKeys.Control | ModifierKeys.Alt });
        if (problem.Invoke(draft, new[] { add }) == null)
            throw new Exception("Shortcut validation accepted AltGr-equivalent text entry.");
        replace.Invoke(draft, new object[] { add, Key.F7, ModifierKeys.None });
        replace.Invoke(draft, new object[] { undo, Key.F8, ModifierKeys.None });

        string dir = Path.Combine(Path.GetTempPath(), "JVT-shortcuts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "shortcuts.txt");
        Window modal = null;
        try
        {
            type.GetMethod("Save", members).Invoke(draft, new object[] { file });
            var loaded = type.GetMethod("Load", statics).Invoke(null, new object[] { file });
            apply.Invoke(null, new[] { loaded });
            if (ShortcutCommand(Key.F7, ModifierKeys.None, null) != "AddClip" ||
                ShortcutCommand(Key.X, ModifierKeys.None, null) != "None" ||
                ShortcutCommand(Key.F7, ModifierKeys.None, new TextBox()) != "None" ||
                ShortcutCommand(Key.F8, ModifierKeys.None, new ComboBox()) != "None")
                throw new Exception("Shortcut round-trip or the text-editor bypass did not work.");

            var modalType = assembly.GetType("JVTWpf.ShortcutWindow", true);
            modal = (Window)Activator.CreateInstance(modalType, members, null, new [] { loaded, (object)file }, null);
            modal.Show();
            CapturePresetWindow(modal, "jvt-issue-46.png");
            modal.Close();
            modal = null;

            TestShortcutDispatch(sample, dir, true);
            TestShortcutDispatch(sample, dir, false);
            TestShortcutProfiles(file);
            File.WriteAllText(file, "bad shortcut file");
            var recovered = type.GetMethod("Load", statics).Invoke(null, new object[] { file });
            apply.Invoke(null, new[] { recovered });
            if (ShortcutCommand(Key.X, ModifierKeys.None, null) != "AddClip" ||
                ShortcutCommand(Key.Z, ModifierKeys.Control | ModifierKeys.Shift, null) != "Redo")
                throw new Exception("Corrupt preferences failed to restore all default shortcuts.");
        }
        finally
        {
            if (modal != null) modal.Close();
            apply.Invoke(null, new[] { defaultMap.Invoke(null, new object[0]) });
            Directory.Delete(dir, true);
        }
        Console.WriteLine("Custom shortcuts verified: duplicate/reserved validation, round-trip, both layouts, text input and default recovery.");
    }

    private static void TestShortcutProfiles(string file)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        var defaults = ShortcutMap.DefaultMap();
        if (defaults.Profile != ShortcutProfile.Jvt ||
            defaults.Find(Key.Left, ModifierKeys.Shift) != EditorCommand.JumpIn)
            throw new Exception("New installations must use the original JVT shortcut profile.");

        // Genuine v1 shape, preserving every installed binding and one legacy customization.
        defaults.Replace(EditorCommand.AddClip, Key.F7, ModifierKeys.None);
        defaults.Save(file);
        var saved = File.ReadAllLines(file);
        File.WriteAllLines(file, new[] { "JVT-shortcuts-1" }.Concat(saved.Skip(3).Take(ShortcutMap.Commands.Length)));
        var migrated = ShortcutMap.Load(file);
        if (migrated.Profile != ShortcutProfile.Jvt || migrated.Find(Key.F7, ModifierKeys.None) != EditorCommand.AddClip)
            throw new Exception("Profile migration lost the older customized JVT bindings.");

        ShortcutMap.Apply(migrated);
        var modal = new ShortcutWindow(ShortcutMap.Current, file);
        try
        {
            modal.Show();
            var selector = FindShortcutProfileControl(modal);
            if (selector == null || selector.SelectedIndex != 0)
                throw new Exception("Shortcut settings do not show the current JVT profile.");
            selector.SelectedIndex = 1;
            var rows = (ListView)typeof(ShortcutWindow).GetField("rows", members).GetValue(modal);
            var jumpToIn = rows.Items.Cast<object>().FirstOrDefault(row =>
                (string)row.GetType().GetProperty("Shortcut").GetValue(row) == "Shift+I");
            if (jumpToIn == null)
                throw new Exception("Premiere-style bindings are not shown on preview.");
            if (ShortcutMap.Current.Profile != ShortcutProfile.Jvt)
                throw new Exception("Previewing another profile must not activate it.");
            rows.SelectedItem = jumpToIn;
            rows.ScrollIntoView(jumpToIn);
            CapturePresetWindow(modal, "jvt-issue-113-premiere-profile.png");
        }
        finally { modal.Close(); }

        migrated.SelectProfile(ShortcutProfile.Premiere);
        if (!migrated.IsValid || migrated.Find(Key.I, ModifierKeys.Shift) != EditorCommand.JumpIn ||
            migrated.Find(Key.O, ModifierKeys.Shift) != EditorCommand.JumpOut ||
            migrated.Find(Key.Space, ModifierKeys.None) != EditorCommand.TogglePlayback ||
            migrated.Find(Key.Left, ModifierKeys.None) != EditorCommand.StepBack ||
            migrated.Find(Key.I, ModifierKeys.Shift, new TextBox()) != EditorCommand.None ||
            migrated.Find(Key.O, ModifierKeys.Shift, source: new ComboBox()) != EditorCommand.None)
            throw new Exception("Premiere-style gestures conflict, fail to dispatch, or interfere with typing.");

        migrated.Replace(EditorCommand.AddClip, Key.I, ModifierKeys.None);
        if (migrated.IsValid || migrated.InvalidProfile != ShortcutProfile.Premiere)
            throw new Exception("Premiere profile conflict was not detected.");
        migrated.SelectProfile(ShortcutProfile.Jvt);
        if (migrated.IsValid || migrated.InvalidProfile != ShortcutProfile.Premiere)
            throw new Exception("Switching the preview hid an invalid unsaved profile.");
        migrated.SelectProfile(ShortcutProfile.Premiere);
        migrated.Reset(EditorCommand.AddClip);
        migrated.Replace(EditorCommand.MarkOut, Key.F9, ModifierKeys.None);
        migrated.Save(file);
        var reopened = ShortcutMap.Load(file);
        if (reopened.Profile != ShortcutProfile.Premiere || reopened.Find(Key.F9, ModifierKeys.None) != EditorCommand.MarkOut)
            throw new Exception("Selected profile or its customized binding did not survive reloading.");
        reopened.ResetProfile();
        if (reopened.Find(Key.O, ModifierKeys.None) != EditorCommand.MarkOut)
            throw new Exception("Reset did not restore the selected profile defaults.");
        reopened.SelectProfile(ShortcutProfile.Jvt);
        if (reopened.Find(Key.F7, ModifierKeys.None) != EditorCommand.AddClip)
            throw new Exception("Editing or resetting Premiere-style overwrote the original JVT profile.");
        Console.WriteLine("Shortcut profiles verified: v1 migration, preview before applying, conflicts, typing, persistence, independent reset.");
    }

    private static ComboBox FindShortcutProfileControl(DependencyObject parent)
    {
        if (parent is ComboBox box && System.Windows.Automation.AutomationProperties.GetAutomationId(box) == "shortcutProfile")
            return box;
        foreach (var child in LogicalTreeHelper.GetChildren(parent))
            if (child is DependencyObject node)
            {
                var control = FindShortcutProfileControl(node);
                if (control != null) return control;
            }
        return null;
    }

    private static void TestShortcutDispatch(string sample, string dir, bool unified)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        string config = Path.Combine(dir, unified ? "unified-test.txt" : "legacy-test.txt");
        if (!unified)
            File.WriteAllLines(config, new[] { "JVT-workspace-1", "separate", "visible", "visible", "250", "155" });
        var main = LayoutWindow(config);
        typeof(MainWindow).GetProperty("InitialRecording", members).SetValue(main, sample, null);
        var queue = (IList)typeof(MainWindow).GetField("videoClips", members).GetValue(main);
        var add = (Button)main.FindName("buttonClipAdd");
        ClipsManager manager = null;
        try
        {
            var player = ShowFixtureSource(main, unified ? "unified shortcut workspace" : "legacy shortcut workspace");
            TestSourceScrubbing(main, player, unified);
            main.Activate();
            add.Focus();
            RaiseShortcut(add, Key.F7);
            if (queue.Count != 1 || !((string)add.Content).Contains("F7"))
                throw new Exception("The rebound Add Clip shortcut did not update or reach the editor.");
            if (!unified)
            {
                ClickHistoryButton(main, "buttonEncode");
                manager = (ClipsManager)typeof(MainWindow).GetField("managerWindow", members).GetValue(main);
                var clear = (Button)manager.FindName("buttonClearClips");
                manager.Activate();
                clear.Focus();
                RaiseShortcut(clear, Key.F8);
            }
            else RaiseShortcut(add, Key.F8);
            if (queue.Count != 0) throw new Exception("The rebound Undo shortcut did not reach the workspace.");
        }
        finally
        {
            if (manager != null) manager.Close();
            CloseFixtureSource(main);
        }
    }

    private static void TestSourceScrubbing(MainWindow main, IEditorPlayback player, bool unified)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        var begin = typeof(MainWindow).GetMethod("BeginSourceScrub", members);
        var move = typeof(MainWindow).GetMethod("MoveSourceScrub", members);
        var session = typeof(MainWindow).GetField("sourceScrub", members);
        var toggle = (System.Windows.Controls.Primitives.ToggleButton)main.FindName("visualTimelineToggle");
        // Advanced now defaults to Timeline. Switch to the actual seek bar
        // before sending keyboard events to its controls; test Timeline below.
        toggle.IsChecked = false;
        main.UpdateLayout();
        var sliderHost = (UserControl)main.FindName("playerTimeSliderCustom");
        WaitForDispatcher(() => sliderHost.IsVisible && PresentationSource.FromVisual(sliderHost) != null,
            "the standard seek bar to attach before routing shortcuts");
        var slider = (Slider)sliderHost.FindName("CurrentSlider");
        var start = (Slider)sliderHost.FindName("StartSlider");
        var end = (Slider)sliderHost.FindName("EndSlider");
        var inMark = start.Value;
        var outMark = end.Value;
        Func<double, bool> near = seconds => !player.IsSeeking &&
            Math.Abs((player.ActualPosition).TotalSeconds - seconds) < 0.15;
        Action<string> waitForScrub = description =>
            WaitForDispatcher(() => session.GetValue(main) == null, description);

        // Don't overlap the first native pause with Flyleaf's autoplay initialization.
        WaitForDispatcher(() => player.IsPlaying && player.Position.TotalSeconds > 0.4,
            "the source to settle into steady playback before a drag");
        // Exercise the gesture controller wired to the slider and the real decoder.
        begin.Invoke(main, new object[] { TimeSpan.FromSeconds(0.7) });
        WaitForDispatcher(() => player.IsPaused && near(0.7), "pause and seek during scrub");
        move.Invoke(main, new object[] { TimeSpan.FromSeconds(1.2), true });
        move.Invoke(main, new object[] { TimeSpan.FromSeconds(1.5), false });
        waitForScrub("final seek and resume");
        if (!player.IsPlaying || player.Position.TotalSeconds < 1.35)
            throw new Exception("Scrubbing interrupted playback or ignored the final target.");

        main.Activate();
        slider.Focus();
        RaiseShortcut(slider, Key.Space);
        WaitForDispatcher(() => player.IsPaused, "Space pauses the preview");
        var protectedSpace = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(slider),
            Environment.TickCount, Key.Space) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        ((Button)main.FindName("buttonClipAdd")).RaiseEvent(protectedSpace);
        if (protectedSpace.Handled || !player.IsPaused)
            throw new Exception("The workspace stole Space from a button.");

        begin.Invoke(main, new object[] { TimeSpan.FromSeconds(0.9) });
        move.Invoke(main, new object[] { TimeSpan.FromSeconds(0.9), false });
        waitForScrub("paused track click");
        if (!player.IsPaused || !near(0.9)) throw new Exception("A paused track click did not stay paused at its target.");

        begin.Invoke(main, new object[] { TimeSpan.FromSeconds(0.3) });
        move.Invoke(main, new object[] { TimeSpan.FromSeconds(3.9), false });
        begin.Invoke(main, new object[] { TimeSpan.FromSeconds(2.1) });
        move.Invoke(main, new object[] { TimeSpan.FromSeconds(2.1), false });
        waitForScrub("rapid scrub replacement");
        if (!player.IsPaused || !near(2.1) || start.Value != inMark || end.Value != outMark)
            throw new Exception("Rapid scrubbing lost the newest target, pause state, or clip markers.");
        if (unified) CapturePresetWindow(main, "jvt-issue-72.png");

        var surface = (TimelineSurface)main.FindName("timelineSurface");
        var timelinePanel = (FrameworkElement)main.FindName("visualTimelinePanel");
        toggle.IsChecked = true;
        main.UpdateLayout();
        if (sliderHost.Visibility != Visibility.Collapsed || !timelinePanel.IsVisible ||
            !((Button)main.FindName("buttonClipAdd")).IsVisible || !near(2.1))
            throw new Exception("Timeline mode left a duplicate bar, hid transport, or changed the preview position.");

        var timelineBegin = typeof(TimelineSurface).GetMethod("StartPointer", members);
        var timelineMove = typeof(TimelineSurface).GetMethod("MovePointer", members);
        var timelineEnd = typeof(TimelineSurface).GetMethod("EndPointer", members);
        double width = surface.ActualWidth;
        timelineBegin.Invoke(surface, new object[] { width * 0.2, null });
        timelineMove.Invoke(surface, new object[] { width * 0.4 });
        timelineEnd.Invoke(surface, new object[] { width * 0.5 });
        waitForScrub("visual timeline final seek");
        if (!player.IsPaused || !near(1.5) || start.Value != inMark || end.Value != outMark)
            throw new Exception("Visual timeline scrubbing changed playback state or clip markers.");

        timelineBegin.Invoke(surface, new object[] { 0d, true });
        timelineMove.Invoke(surface, new object[] { width * 0.25 });
        if (start.Value != inMark) throw new Exception("Mark drag changed the clip before release.");
        timelineEnd.Invoke(surface, new object[] { width * 0.25 });
        if (!player.IsPaused || !near(1.5) || Math.Abs(start.Value - 750) > 40 || end.Value != outMark)
            throw new Exception("Moving the in handle changed playback, the out mark, or did not commit on release.");
        if (unified) CapturePresetWindow(main, "jvt-issue-73.png");

        toggle.IsChecked = false;
        main.UpdateLayout();
        if (!sliderHost.IsVisible || timelinePanel.IsVisible || !player.IsPaused || !near(1.5) ||
            Math.Abs(slider.Value - 1500) > 160 || Math.Abs(start.Value - 750) > 40)
            throw new Exception("Returning to the standard seek bar lost shared state.");
        Type windowType = typeof(MainWindow);
        windowType.GetMethod("resetInterface", members).Invoke(main, new object[0]);
        // Keep the surrounding Add/Undo shortcut test independent of the trim edit.
        var history = windowType.GetField("editHistory", members).GetValue(main);
        history.GetType().GetMethod("Clear", BindingFlags.Public | members).Invoke(history, new object[0]);
        slider.Focus();
        RaiseShortcut(slider, Key.Space);
        WaitForDispatcher(() => player.IsPlaying, "Space resumes the preview");
        Console.WriteLine("Scrub and Space verified through the " + (unified ? "unified" : "legacy") + " preview.");
    }

    private static void RaiseShortcut(FrameworkElement source, Key key)
    {
        var evt = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(source), Environment.TickCount, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        source.RaiseEvent(evt);
    }

    private static void TestPortableUpdates()
    {
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags methods = BindingFlags.Static | BindingFlags.NonPublic;
        const string installed = "1111111111111111111111111111111111111111";
        const string newer = "2222222222222222222222222222222222222222";
        var assembly = typeof(MainWindow).Assembly;
        var updates = assembly.GetType("JVTWpf.PortableUpdates", true);
        var parse = updates.GetMethod("Parse", methods);
        var validate = updates.GetMethod("ValidateArchive", methods);
        var stage = updates.GetMethod("StageFilesAsync", methods);

        const string oldRelease = "{\"tag_name\":\"v1.3.0\",\"target_commitish\":\"" + installed + "\"}";
        const string previews = ",{\"tag_name\":\"v2.0.0-rc.1\",\"prerelease\":true},{\"tag_name\":\"v9.0.0\",\"draft\":true}";
        var old = parse.Invoke(null, new object[] { System.Text.Encoding.UTF8.GetBytes("[" + oldRelease + previews + "]"), installed });
        var resultType = old.GetType();
        var isNewer = resultType.GetProperty("Newer", fields);
        if ((bool)isNewer.GetValue(old, null)) throw new Exception("Draft/prerelease was offered as a stable update.");
        var zip = UpdateFixtureZip(assembly, newer, null);
        byte[] sums = System.Text.Encoding.ASCII.GetBytes(UpdateDigest(zip).Substring(7) + "  JVT-Windows-Portable.zip\n");
        string assets = UpdateFixtureAsset("JVT-Windows-Portable.zip", zip) + "," + UpdateFixtureAsset("SHA256SUMS.txt", sums);
        string latest = "{\"tag_name\":\"v1.10.0\",\"target_commitish\":\"" + newer
            + "\",\"body\":\"A new portable JVT release with editor improvements.\",\"assets\":[" + assets + "]}";
        var info = parse.Invoke(null, new object[]
        { System.Text.Encoding.UTF8.GetBytes("[" + oldRelease + previews + "," + latest + "]"), installed });
        if (!(bool)isNewer.GetValue(info, null)) throw new Exception("A newer numeric version was not detected.");
        object release = resultType.GetField("Latest", fields).GetValue(info);
        validate.Invoke(null, new object[] { new MemoryStream(zip), newer });

        foreach (string forbidden in new[] { "../JVTWpf.exe", "..\\escape.dll", "C:/bad", "licenses/CON.txt", "JVTWPF.EXE" })
        {
            try
            {
                validate.Invoke(null, new object[] { new MemoryStream(UpdateFixtureZip(assembly, newer, forbidden)), newer });
                throw new Exception("Unsafe archive entry was accepted: " + forbidden);
            }
            catch (TargetInvocationException ex) { if (!(ex.InnerException is InvalidDataException)) throw; }
        }
        try
        {
            validate.Invoke(null, new object[] { new MemoryStream(UpdateFixtureZip(assembly, installed, null)), newer });
            throw new Exception("A ZIP for a different build was accepted.");
        }
        catch (TargetInvocationException ex) { if (!(ex.InnerException is InvalidDataException)) throw; }

        string root = Path.Combine(Path.GetTempPath(), "JVT-update-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var guard = Path.Combine(root, "unchanged-settings.txt");
            File.WriteAllText(guard, "settings stay here");
            Func<string, long, Stream, System.Threading.CancellationToken, Task> complete = (url, size, sink, token) =>
            {
                byte[] bytes = url.EndsWith(".txt", StringComparison.Ordinal) ? sums : zip;
                return sink.WriteAsync(bytes, 0, bytes.Length, token);
            };
            Func<string, long, Stream, System.Threading.CancellationToken, Task> interrupted = (url, size, sink, token) =>
            {
                if (url.EndsWith(".txt", StringComparison.Ordinal)) return complete(url, size, sink, token);
                sink.WriteByte(80);
                throw new OperationCanceledException();
            };
            Func<string, long, Stream, System.Threading.CancellationToken, Task> wrongDigest = (url, size, sink, token) =>
            {
                if (url.EndsWith(".txt", StringComparison.Ordinal)) return complete(url, size, sink, token);
                var other = (byte[])zip.Clone();
                other[0] ^= 0x40;
                return sink.WriteAsync(other, 0, other.Length, token);
            };

            try
            {
                InvokeStage(stage, release, root, interrupted);
                throw new Exception("An interrupted update was staged.");
            }
            catch (OperationCanceledException) { }
            try
            {
                InvokeStage(stage, release, root, wrongDigest);
                throw new Exception("An invalid SHA-256 update was staged.");
            }
            catch (InvalidDataException) { }
            if (Directory.GetFiles(root).Length != 1)
                throw new Exception("Update failure left a partial file or changed existing settings.");
            string staged = InvokeStage(stage, release, root, complete);
            if (!System.Linq.Enumerable.SequenceEqual(File.ReadAllBytes(staged), zip) || File.ReadAllText(guard) != "settings stay here")
                throw new Exception("Staging modified verified bytes or existing files.");
            try
            {
                InvokeStage(stage, release, root, wrongDigest);
                throw new Exception("Duplicate staging replaced an existing update.");
            }
            catch (IOException) { }
        }
        finally { Directory.Delete(root, true); }

        var dialogType = assembly.GetType("JVTWpf.PortableUpdateWindow", true);
        var window = (Window)Activator.CreateInstance(dialogType, fields, null, new object[] { new Func<bool>(() => false), info }, null);
        window.Show();
        try { CapturePresetWindow(window, "jvt-issue-64.png"); }
        finally { window.Close(); }
        Console.WriteLine("Portable update checks verified: stable versions, path validation, archive identity, checksums, interrupted cleanup and inert staging.");
    }

    private static string InvokeStage(MethodInfo method, object release, string root,
        Func<string, long, Stream, System.Threading.CancellationToken, Task> download)
    {
        var task = (Task<string>)method.Invoke(null, new object[] { release, root, System.Threading.CancellationToken.None, download });
        return task.GetAwaiter().GetResult();
    }

    private static string UpdateDigest(byte[] bytes)
    {
        using (var sha = System.Security.Cryptography.SHA256.Create())
            return "sha256:" + BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
    }

    private static string UpdateFixtureAsset(string name, byte[] bytes)
    {
        return "{\"name\":\"" + name + "\",\"size\":" + bytes.Length + ",\"digest\":\"" + UpdateDigest(bytes)
            + "\",\"browser_download_url\":\"https://github.com/Janicxz/JVT/releases/download/v1.10.0/" + name + "\"}";
    }

    private static byte[] UpdateFixtureZip(Assembly assembly, string commit, string extra)
    {
        // The workflow deliberately compiles the smoke executable without a Compression reference.
        var dependency = System.Linq.Enumerable.Single(assembly.GetReferencedAssemblies(), name => name.Name == "System.IO.Compression");
        var compression = Assembly.Load(dependency);
        var archiveType = compression.GetType("System.IO.Compression.ZipArchive", true);
        var mode = Enum.ToObject(compression.GetType("System.IO.Compression.ZipArchiveMode", true), 1);
        using (var bytes = new MemoryStream())
        {
            using (var archive = (IDisposable)Activator.CreateInstance(archiveType, new object[] { bytes, mode, true }))
            {
                AddUpdateEntry(archiveType, archive, "JVTWpf.exe", "fixture executable payload, never launched");
                AddUpdateEntry(archiveType, archive, "JVT.portable", "portable marker");
                AddUpdateEntry(archiveType, archive, "JVT-BUILD.txt", commit);
                if (extra != null) AddUpdateEntry(archiveType, archive, extra, "fixture");
            }
            return bytes.ToArray();
        }
    }

    private static void AddUpdateEntry(Type archiveType, object archive, string name, string content)
    {
        var entry = archiveType.GetMethod("CreateEntry", new[] { typeof(string) }).Invoke(archive, new object[] { name });
        using (var stream = (Stream)entry.GetType().GetMethod("Open").Invoke(entry, new object[0]))
        {
            var data = System.Text.Encoding.UTF8.GetBytes(content);
            stream.Write(data, 0, data.Length);
        }
    }

    private static MainWindow LayoutWindow(string path)
    {
        return (MainWindow)Activator.CreateInstance(typeof(MainWindow),
            BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { path }, null);
    }

    private static IEditorPlayback PlaybackOf(Window owner, string field = "sourcePlayback")
    {
        var type = owner is MainWindow ? typeof(MainWindow) : owner.GetType();
        return (IEditorPlayback)type.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner);
    }

    private static void CloseSourceWindow(MainWindow window)
    {
        bool closed = false;
        window.Closed += (sender, args) => { closed = true; };
        window.Close();
        WaitForDispatcher(() => closed, "native source playback release and window close");
        var player = PlaybackOf(window);
        if (player.IsOpen) throw new Exception("Closing the editor left the native source open.");
    }

    private static MainWindow LegacyMainWindow()
    {
        var path = Path.Combine(Path.GetTempPath(), "jvt-layout-smoke-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllLines(path, new[] { "JVT-workspace-1", "separate", "visible", "visible", "250", "155" });
        try { return LayoutWindow(path); }
        finally { File.Delete(path); }
    }

    private static IEditorPlayback ShowFixtureSource(Window window, string label)
    {
        var player = PlaybackOf(window);
        bool ready = false;
        EventHandler observed = (sender, args) => { ready = true; };
        player.Ready += observed;
        try
        {
            window.Show();
            WaitForDispatcher(() => ready && player.IsOpen && player.VideoWidth > 0, label + " Ready and decoded video format");
            Func<bool> advancing = () => player.IsPlaying && player.Position >= TimeSpan.FromMilliseconds(120);
            if (!TryWaitForDispatcher(advancing, 1600))
            {
                Console.WriteLine(label + ": autoplay did not advance after Ready; playing explicitly. " +
                    "Paused=" + player.IsPaused + ", playing=" + player.IsPlaying + ", position=" + player.Position);
                // Ready can precede Flyleaf's native startup command. Never
                // enqueue Play during open; give automatic playback time to run.
                if (!player.IsPlaying || player.HasEnded)
                {
                    var play = player.PlayAsync();
                    WaitForDispatcher(() => play.GetAwaiter().IsCompleted, label + " explicit Flyleaf Play");
                }
            }
            WaitForDispatcher(advancing, label + " real playback to advance");
            Console.WriteLine(label + ": decoded " + player.VideoWidth + "px video and advanced to " + player.Position);
            return player;
        }
        finally { player.Ready -= observed; }
    }

    private static void CloseFixtureSource(Window window)
    {
        var main = window as MainWindow;
        if (main != null) { CloseSourceWindow(main); return; }
        var player = PlaybackOf(window);
        if (player.IsOpen)
        {
            var close = player.CloseAsync();
            WaitForDispatcher(() => close.GetAwaiter().IsCompleted && !player.IsOpen,
                "native fixture playback to close before opening another source");
        }
        bool closed = false;
        window.Closed += (sender, args) => { closed = true; };
        window.Close();
        WaitForDispatcher(() => closed, "the source fixture window to close");
    }

    private static void TestDetachedPreview(MainWindow window, IEditorPlayback player)
    {
        var item = (MenuItem)window.FindName("detachSourceMenu");
        var originalHost = player.View.Parent;
        if (!item.IsEnabled) throw new Exception("Source preview could not be undocked after opening video.");
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        if (!player.IsNativeDetached || player.View.Parent != originalHost || !player.IsOpen)
            throw new Exception("Undocking replaced or lost the native playback surface.");
        var seek = player.SeekReadyAsync(TimeSpan.FromSeconds(1.25), () => player.IsOpen);
        WaitForDispatcher(() => seek.IsCompleted && player.IsPaused &&
            Math.Abs(player.ActualPosition.TotalMilliseconds - 1250) < 150,
            "a detached preview seek to reach the original decoder");
        if (!seek.GetAwaiter().GetResult() || player.Snapshot() == null)
            throw new Exception("The detached decoder could not produce a frame.");
        var native = (FlyleafLib.Controls.WPF.FlyleafHost)player.View;
        native.Surface.Close();
        WaitForDispatcher(() => !player.IsNativeDetached, "closing the native window redocks it");
        if (player.View.Parent != originalHost || !player.IsPaused ||
            Math.Abs(player.ActualPosition.TotalMilliseconds - 1250) >= 150)
            throw new Exception("Closing detached preview lost or restarted the source.");
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        if (!player.IsNativeDetached) throw new Exception("Could not reopen the detached preview.");
        var previousShortcuts = ShortcutMap.Current;
        try
        {
            var profile = ShortcutMap.DefaultMap();
            profile.SelectProfile(ShortcutProfile.Premiere);
            profile.Replace(EditorCommand.JumpStart, Key.F6, ModifierKeys.None);
            ShortcutMap.Apply(profile);
            native.Surface.Activate();
            Keyboard.ClearFocus();
            RaiseShortcut(native.Surface, Key.F6);
            WaitForDispatcher(() => Math.Abs(player.ActualPosition.TotalMilliseconds) < 150 && !player.IsSeeking,
                "a customized Premiere-style shortcut from the detached preview");
        }
        finally { ShortcutMap.Apply(previousShortcuts); }
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        if (player.IsNativeDetached || !player.IsPaused) throw new Exception("Dock back did not restore the main preview.");
        Console.WriteLine("Detached Flyleaf preview sought with one player and docked without losing playback.");
    }

    private static void TestVideoFirstLayout(MainWindow window)
    {
        var video = (FrameworkElement)window.FindName("dockPanelPlayerContainer");
        var slider = (FrameworkElement)window.FindName("playerTimeSliderCustom");
        var timeline = (FrameworkElement)window.FindName("visualTimelinePanel");
        var options = (System.Windows.Controls.Primitives.ToggleButton)window.FindName("sourceDetailsToggle");
        var timelineToggle = (System.Windows.Controls.Primitives.ToggleButton)window.FindName("visualTimelineToggle");
        var transport = (Button)window.FindName("buttonClipAdd");
        var previewSize = (Grid)window.FindName("sourcePanel");
        window.UpdateLayout();
        if (((FrameworkElement)window.FindName("inspectorHost")).IsVisible ||
            ((FrameworkElement)window.FindName("queueHost")).IsVisible ||
            ((FrameworkElement)window.FindName("highlightToolbar")).IsVisible || !options.IsVisible)
            throw new Exception("Fresh workspace did not start with the video-first layout.");

        double previousWidth = window.Width, previousHeight = window.Height;
        window.Width = 1366;
        window.Height = 768;
        // The large-viewport test exercises the standard seek bar explicitly.
        // Timeline defaults are checked separately, and compact Timeline below.
        timelineToggle.IsChecked = false;
        window.UpdateLayout();
        if (!slider.IsVisible || !transport.IsVisible || video.ActualHeight < previewSize.ActualHeight * 0.65)
            throw new Exception("At 1366×768 the video was not the main editor area.");
        CapturePresetWindow(window, "jvt-issue-75.png");

        // Test a representative compact logical viewport as well as a large one.
        window.Width = 900;
        window.Height = 650;
        timelineToggle.IsChecked = true;
        window.UpdateLayout();
        if (!timeline.IsVisible || slider.IsVisible || !transport.IsVisible ||
            video.ActualHeight < 195 || timeline.ActualHeight < 70)
            throw new Exception("Resizing or enabling the timeline squeezed out video or transport.");
        timelineToggle.IsChecked = false;
        options.IsChecked = true;
        if (!((FrameworkElement)window.FindName("sessionToolbar")).IsVisible ||
            !((FrameworkElement)window.FindName("precisionToolbar")).IsVisible)
            throw new Exception("Editing tools were not available when expanded.");
        var reset = (MenuItem)window.FindName("resetWorkspaceMenu");
        reset.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, reset));
        if (options.IsChecked == true || ((FrameworkElement)window.FindName("sessionToolbar")).IsVisible)
            throw new Exception("Reset did not restore the video-first layout.");
        window.Width = previousWidth;
        window.Height = previousHeight;
        window.UpdateLayout();
        Console.WriteLine("Video-first defaults, reset, and compact timeline layout verified on Windows.");
    }

    private static void TestUnifiedWorkspace(string sample, string dir)
    {
        const BindingFlags nonpublic = BindingFlags.Instance | BindingFlags.NonPublic;
        var path = Path.Combine(Environment.CurrentDirectory, "unified-config", "workspace.txt");
        if (File.Exists(path)) File.Delete(path);
        var window = LayoutWindow(path);
        typeof(MainWindow).GetProperty("InitialRecording", nonpublic).SetValue(window, sample, null);
        var switchLayout = typeof(MainWindow).GetMethod("RequestWorkspaceLayout", nonpublic);
        window.Width = Math.Min(1240, SystemParameters.WorkArea.Width);
        window.Height = Math.Min(737, SystemParameters.WorkArea.Height);
        var player = ShowFixtureSource(window, "unified workspace");
        TestVideoFirstLayout(window);
        var inspectorOption = (MenuItem)window.FindName("toggleInspectorMenu");
        inspectorOption.IsChecked = true;
        inspectorOption.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, inspectorOption));
        ClickHistoryButton(window, "buttonEncode");
        ClickHistoryButton(window, "buttonPauseToggle");
        WaitForDispatcher(() => player.IsPaused, "unified source pause");
        TestDetachedPreview(window, player);
        TestFrameCaptureDialog(window, player);
        var parent = player.View.Parent;
        var mgrField = typeof(MainWindow).GetField("managerWindow", nonpublic);
        var manager = (ClipsManager)mgrField.GetValue(window);
        var grid = (DataGrid)manager.FindName("dataGridClips");
        if (manager.IsVisible || Window.GetWindow(grid) != window ||
            !((MenuItem)window.FindName("unifiedLayoutMenu")).IsChecked)
            throw new Exception("A fresh layout did not host the queue in its main window.");

        var queue = (IList)typeof(MainWindow).GetField("videoClips", nonpublic).GetValue(window);
        ClickHistoryButton(window, "buttonClipAdd");
        ClickHistoryButton(window, "buttonClipAdd");
        if (queue.Count != 2) throw new Exception("Unified Add clip did not use the shared queue.");
        var first = (VideoClip)queue[0];
        var second = (VideoClip)queue[1];
        first.OutputName = "01 Opening clip.mp4";
        second.OutputName = "02 Best moment.mp4";
        grid.SelectedItem = second;
        ClickHistoryButton(manager, "moveClipUpButton");
        if (queue[0] != second) throw new Exception("Unified queue did not reorder.");
        var inspector = (ContentControl)window.FindName("inspectorHost");
        window.UpdateLayout();
        if (Window.GetWindow((Button)manager.FindName("audioMixerButton")) != window || inspector.ActualWidth < 180)
            throw new Exception("Clip tools are not in the docked inspector.");
        var volume = (DataGridColumn)manager.FindName("Volume");
        var detailed = (MenuItem)window.FindName("detailedQueueMenu");
        if (volume.Visibility != Visibility.Collapsed) throw new Exception("Unified queue did not start in compact mode.");
        detailed.IsChecked = true;
        detailed.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (volume.Visibility != Visibility.Visible) throw new Exception("Detailed queue columns cannot be restored.");
        detailed.IsChecked = false;
        detailed.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var mixerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        bool correctMixer = false;
        mixerTimer.Tick += (s, e) =>
        {
            foreach (Window dialog in Application.Current.Windows)
            {
                if (dialog.Title != "Audio mixer") continue;
                correctMixer = dialog.Owner == window && ((DataGrid)dialog.FindName("trackRows")).Items.Count == 1;
                dialog.Close();
                mixerTimer.Stop();
                break;
            }
        };
        mixerTimer.Start();
        try
        {
            ClickHistoryButton(manager, "audioMixerButton");
            WaitForDispatcher(() => correctMixer && ((Button)manager.FindName("audioMixerButton")).IsEnabled,
                "audio mixer opened and probed on the main workspace owner");
        }
        finally { mixerTimer.Stop(); }

        var inspectorSplitter = (GridSplitter)window.FindName("inspectorSplitter");
        var inspectorColumn = (ColumnDefinition)window.FindName("inspectorColumn");
        inspectorColumn.Width = new GridLength(278);
        window.UpdateLayout();
        var resized = new System.Windows.Controls.Primitives.DragCompletedEventArgs(28, 0, false);
        resized.RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragCompletedEvent;
        inspectorSplitter.RaiseEvent(resized);
        var exportHost = (ContentControl)window.FindName("exportHost");
        var compactQueue = (MenuItem)window.FindName("toggleQueueMenu");
        compactQueue.IsChecked = false;
        compactQueue.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (((ContentControl)window.FindName("queueHost")).IsVisible || !exportHost.IsVisible)
            throw new Exception("Hiding the queue also hid the export controls.");
        compactQueue.IsChecked = true;
        compactQueue.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        CapturePresetWindow(window, "jvt-unified-source.png");
        ClickHistoryButton(manager, "sequencePreviewButton");
        var sequence = (Window)typeof(MainWindow).GetField("dockedSequence", nonpublic).GetValue(window);
        var sequencePlayer = PlaybackOf(sequence, "playback");
        if (sequence.IsVisible || Window.GetWindow(sequencePlayer.View) != window || player.View.Parent != parent)
            throw new Exception("Sequence preview launched a window or moved the native source control.");
        ClickHistoryButton(sequence, "sequenceJump");
        WaitForDispatcher(() => sequencePlayer.VideoWidth == 320 && !sequencePlayer.IsSeeking &&
            ((TextBlock)sequence.FindName("sequenceActive")).Text.Contains("Best moment"), "docked sequence decoding and seeking");
        CapturePresetWindow(window, "jvt-unified-sequence.png");
        ((RadioButton)window.FindName("sourceTab")).IsChecked = true;
        var released = (Task)typeof(MainWindow).GetField("sequenceRelease", nonpublic).GetValue(window);
        WaitForDispatcher(() => released.IsCompleted && !sequencePlayer.IsOpen, "docked sequence cleanup");
        released.GetAwaiter().GetResult();
        if (player.View.Parent != parent || !player.IsOpen) throw new Exception("Changing preview destroyed the source.");

        var preset = (ComboBox)manager.FindName("presetPicker");
        preset.SelectedItem = "Discord Free";
        if (!(bool)switchLayout.Invoke(window, new object[] { false, true }) || !manager.IsVisible ||
            Window.GetWindow(grid) != manager || !object.ReferenceEquals(grid.SelectedItem, second))
            throw new Exception("Legacy fallback did not preserve the queue and selection.");
        if (!(bool)switchLayout.Invoke(window, new object[] { true, true }) || manager.IsVisible ||
            !object.ReferenceEquals(manager, mgrField.GetValue(window)) || Window.GetWindow(grid) != window ||
            !object.ReferenceEquals(grid.SelectedItem, second) || !((string)preset.SelectedItem).Equals("Discord Free") ||
            player.View.Parent != parent || !player.IsOpen)
            throw new Exception("Round-trip switch replaced the queue/preset/source.");
        ClickHistoryButton(window, "undoEditButton");
        if (queue[0] != first) throw new Exception("Layout switching lost undo history.");

        var settings = (System.Windows.Controls.Primitives.ToggleButton)manager.FindName("exportSettingsToggle");
        settings.IsChecked = true;
        ((ComboBox)manager.FindName("comboBoxResolution")).Text = "320x240";
        ((ComboBox)manager.FindName("comboBoxFPS")).Text = "24";
        ((ComboBox)manager.FindName("comboBoxBitrate")).Text = "600";
        ((ComboBox)manager.FindName("comboBoxFileSizeMax")).Text = "0";
        settings.IsChecked = false;
        string output = Path.Combine(AppPaths.Output, first.OutputName);
        if (File.Exists(output)) File.Delete(output);
        string secondOutput = Path.Combine(AppPaths.Output, second.OutputName);
        if (File.Exists(secondOutput)) File.Delete(secondOutput);
        var quick = (Button)manager.FindName("quickExportButton");
        ((RoutedCommand)quick.Command).Execute(null, quick);
        var jobActive = typeof(ClipsManager).GetProperty("IsExporting", nonpublic);
        if (!(bool)jobActive.GetValue(manager, null) ||
            (bool)switchLayout.Invoke(window, new object[] { false, false }))
            throw new Exception("Layout switch was not deferred during a real export.");
        WaitForDispatcher(() => !(bool)jobActive.GetValue(manager, null) && File.Exists(output) && File.Exists(secondOutput),
            "the unified export producing both clip files");
        if (Window.GetWindow(grid) != window) throw new Exception("A blocked switch moved the queue.");
        if (!(bool)switchLayout.Invoke(window, new object[] { false, true }))
            throw new Exception("Switch did not become available after export.");

        var restored = LayoutWindow(path);
        if (!((MenuItem)restored.FindName("separateLayoutMenu")).IsChecked) throw new Exception("Fallback was not saved.");
        if (!(bool)switchLayout.Invoke(restored, new object[] { true, false }) ||
            Math.Abs(((ColumnDefinition)restored.FindName("inspectorColumn")).Width.Value - 278) > 2)
            throw new Exception("Workspace did not reload its saved splitter width.");
        ((ClipsManager)mgrField.GetValue(restored)).Close();
        restored.Close();
        if (!(bool)switchLayout.Invoke(window, new object[] { true, false }))
            throw new Exception("Could not return to the unified workspace for session recovery.");
        var session = Path.Combine(Path.GetDirectoryName(path), "single-window.jvt.json");
        typeof(MainWindow).GetMethod("SaveSessionTo", nonpublic).Invoke(window, new object[] { session });
        typeof(MainWindow).GetMethod("OpenSessionFrom", nonpublic).Invoke(window, new object[] { session });
        var reopened = (ClipsManager)mgrField.GetValue(window);
        var reopenedGrid = (DataGrid)reopened.FindName("dataGridClips");
        window.UpdateLayout();
        if (reopened.IsVisible || Window.GetWindow(reopenedGrid) != window || reopenedGrid.Items.Count != 2 ||
            ((VideoClip)reopenedGrid.Items[0]).OutputName != first.OutputName)
            throw new Exception("Opening a saved session lost its clips or undocked the queue.");
        CloseFixtureSource(window);
        Console.WriteLine("Unified workspace verified: default dock, playback, queue, sequence, inspector, live fallback, active export safety, undo, session reopen and persisted layout.");
    }

    private static void TestSequencePreview(string dir, string sample)
    {
        string alternate = Path.Combine(Environment.CurrentDirectory, "sequence-alternate.mp4");
        RunFfmpeg(Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe"),
            "-y -f lavfi -i smptebars=s=384x216:r=24 -t 3 -c:v libx264 -pix_fmt yuv420p \"" + alternate + "\"");
        byte[] sourceBytes = File.ReadAllBytes(sample);
        byte[] alternateBytes = File.ReadAllBytes(alternate);
        var first = FastClip(sample, "01 ranked opener.mp4", 0.25, 1.15, true);
        var missing = FastClip(Path.Combine(Environment.CurrentDirectory, "removed-source.mp4"), "02 missing recording.mp4", 0, 0.4, true);
        var second = FastClip(alternate, "03 second angle.mp4", 0.5, 2.6, true);
        var spare = FastClip(sample, "04 not marked for merge.mp4", 0.1, 0.6, false);
        var clips = new ObservableCollection<VideoClip> { first, missing, second, spare };
        var manager = OpenPresetManager(clips, Path.Combine(Environment.CurrentDirectory, "sequence-config", "export-presets.json"));
        manager.Show();
        ClickHistoryButton(manager, "sequencePreviewButton");
        // A Flyleaf native video window can share its editor window's title.
        var preview = (SequencePreviewWindow)typeof(ClipsManager)
            .GetField("sequenceWindow", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(manager);
        if (preview == null || !preview.IsVisible) throw new Exception("Sequence preview window did not open.");
        var rows = (ListBox)preview.FindName("sequenceRows");
        var seek = (Slider)preview.FindName("sequenceSeek");
        var player = PlaybackOf(preview, "playback");
        var active = (TextBlock)preview.FindName("sequenceActive");
        var status = (TextBlock)preview.FindName("sequenceStatus");
        if (rows.Items.Count != 3 || Math.Abs(seek.Maximum - 3.4) > 0.01 || !status.Text.Contains("1 missing"))
            throw new Exception("Sequence did not list merge cuts, compute duration, or report a missing recording.");
        ClickHistoryButton(preview, "sequenceJump");
        WaitForDispatcher(() => active.Text.Contains("ranked opener"), "the first real sequence recording (" + status.Text + ")");
        WaitForDispatcher(() => player.VideoWidth == 320 && !player.IsSeeking &&
            Math.Abs((player.ActualPosition).TotalSeconds - 0.25) <= 0.15, "the first sequence frame at the source in-point");
        CapturePresetWindow(preview, "jvt-sequence-preview.png");

        ClickHistoryButton(preview, "sequencePlay");
        WaitForDispatcher(() => active.Text.Contains("second angle") && player.IsPlaying && player.Position.TotalSeconds > 0.52,
            "automatic playback across the missing clip to the second source");
        if (player.VideoWidth != 384 || !status.Text.Contains("Skipped"))
            throw new Exception("Cross-source playback did not keep resolution or report the skipped clip.");
        ClickHistoryButton(preview, "sequencePlay");
        WaitForDispatcher(() => !player.IsPlaying, "sequence pause");
        seek.Value = 1.8;
        WaitForDispatcher(() => active.Text.Contains("second angle") && !player.IsSeeking &&
            Math.Abs((player.ActualPosition).TotalSeconds - 1.0) < 0.15, "combined timeline seek into the second source");

        rows.SelectedIndex = 2;
        ClickHistoryButton(preview, "sequenceUp");
        if (!object.ReferenceEquals(clips[1], second) || !object.ReferenceEquals(clips[2], missing))
            throw new Exception("Moving a timeline row did not reorder the live queue.");
        ((TextBox)preview.FindName("sequenceStart")).Text = "0.75";
        ((TextBox)preview.FindName("sequenceEnd")).Text = "2";
        ClickHistoryButton(preview, "sequenceTrim");
        if (second.Start != TimeSpan.FromSeconds(0.75) || second.End != TimeSpan.FromSeconds(2) ||
            Math.Abs(seek.Maximum - 2.55) > 0.01)
            throw new Exception("Trimming did not update the clip and sequence duration.");
        rows.SelectedIndex = 2;
        ClickHistoryButton(preview, "sequenceRemove");
        if (clips.Contains(missing) || rows.Items.Count != 2)
            throw new Exception("Removing a timeline row did not remove the queued clip.");
        ((CheckBox)preview.FindName("sequenceMergeOnly")).IsChecked = false;
        if (rows.Items.Count != 3) throw new Exception("Turning off merge-only did not show the full queue.");
        if (!System.Linq.Enumerable.SequenceEqual(sourceBytes, File.ReadAllBytes(sample)) ||
            !System.Linq.Enumerable.SequenceEqual(alternateBytes, File.ReadAllBytes(alternate)))
            throw new Exception("Sequence preview modified source media.");
        preview.Close();
        manager.Close();
        Console.WriteLine("Sequence preview verified: actual multi-source playback, missing media, combined seek, reorder, trim, remove, and unchanged originals.");
    }

    private static void TestOutputNaming(string dir, string sample)
    {
        string config = Path.Combine(Environment.CurrentDirectory, "test-names", "export-presets.json");
        string folder = AppPaths.Output;
        // Lowercase occupied path collides case-insensitively with the template result.
        string occupied = Path.Combine(folder, "ranked_final.mp4");
        string occupiedMerge = Path.Combine(folder, "ranked_final_merged.mp4");
        byte[] marker = new byte[] { 1, 7, 9 };
        byte[] original = File.ReadAllBytes(sample);
        File.WriteAllBytes(occupied, marker);
        File.WriteAllBytes(occupiedMerge, marker);
        var clips = new ObservableCollection<VideoClip>();
        clips.Add(FastClip(sample, "queue-one.mp4", 0, 0.6, true));
        clips.Add(FastClip(sample, "queue-two.mp4", 0.6, 1.2, false));
        var mergeOnly = FastClip(sample, "queue-three.mp4", 1.2, 1.8, true);
        mergeOnly.Encode = false;
        clips.Add(mergeOnly);
        var manager = OpenPresetManager(clips, config);
        manager.Show();
        bool saved = false;
        Exception previewFailure = null;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        timer.Tick += (s, e) =>
        {
            var dialog = System.Linq.Enumerable.FirstOrDefault(
                System.Linq.Enumerable.Cast<Window>(Application.Current.Windows), w => w.Title == "Output filenames");
            if (dialog == null) return;
            timer.Stop();
            try
            {
                var preview = (ListBox)dialog.FindName("namePreviewList");
                var template = (TextBox)dialog.FindName("nameTemplate");
                var label = (TextBox)dialog.FindName("nameLabel");
                var save = (Button)dialog.FindName("saveNamingButton");
                if (!preview.Items.Contains("queue-one.mp4")) throw new Exception("Manual naming preview was wrong.");
                ((CheckBox)dialog.FindName("automaticNames")).IsChecked = true;
                template.Text = "{unknown}";
                if (save.IsEnabled) throw new Exception("Unknown placeholders were accepted.");
                template.Text = "CON.txt";
                if (!preview.Items.Contains("_CON.txt.mp4")) throw new Exception("Reserved Windows device name was not sanitized.");
                template.Text = "{source}-{index}-{date}-{time}";
                var pattern = @"^jvt-sample-01-\d{4}-\d{2}-\d{2}-\d{6}\.mp4$";
                if (!System.Text.RegularExpressions.Regex.IsMatch((string)preview.Items[0], pattern))
                    throw new Exception("Source, index, date, and time were not expanded.");
                template.Text = "{label}";
                label.Text = "../../Ranked:Final";
                if (preview.Items.Count != 3 || !preview.Items.Contains("Ranked_Final (2).mp4") ||
                    !preview.Items.Contains("Ranked_Final (3).mp4") ||
                    !preview.Items.Contains("Merged: Ranked_Final_merged (2).mp4"))
                    throw new Exception("Invalid characters, traversal, or filename collisions were not resolved.");
                // Capture a readable representative template without changing the collision-test settings.
                template.Text = "{source}-{label}-{index}";
                label.Text = "Ranked highlights";
                CapturePresetWindow(dialog, "jvt-output-filename-templates.png");
                template.Text = "{label}";
                label.Text = "Ranked:Final";
                ClickHistoryButton(dialog, "saveNamingButton");
                saved = true;
            }
            catch (Exception ex) { previewFailure = ex; dialog.Close(); }
        };
        timer.Start();
        ClickHistoryButton(manager, "outputNamingButton");
        timer.Stop();
        if (previewFailure != null) throw previewFailure;
        if (!saved) throw new Exception("The output naming settings were not saved.");
        manager.Close();

        manager = OpenPresetManager(clips, config);
        manager.Show();
        if (!((Button)manager.FindName("outputNamingButton")).Content.ToString().Contains("template"))
            throw new Exception("Automatic output naming did not persist.");
        ((ComboBox)manager.FindName("presetPicker")).SelectedItem = "Custom";
        ((ComboBox)manager.FindName("comboBoxResolution")).Text = "320x240";
        ((ComboBox)manager.FindName("comboBoxFPS")).Text = "24";
        ((ComboBox)manager.FindName("comboBoxBitrate")).Text = "1000";
        var cmd = (RoutedUICommand)((Button)manager.FindName("quickExportButton")).Command;
        string[] names = { "Ranked_Final (2).mp4", "Ranked_Final (3).mp4", "Ranked_Final_merged (2).mp4" };
        var state = (TextBlock)manager.FindName("presetStatus");
        var sharePreference = (CheckBox)manager.FindName("copyQuickExports");
        if (sharePreference.IsChecked == true) throw new Exception("Quick sharing must be opt-in.");
        sharePreference.IsChecked = true;
        try
        {
            RunQuickCommand(manager, cmd, () => state.Text.Contains("3 output(s) saved") &&
                manager.LatestQuickExport.Outputs.Count == 3);
            AssertFileClipboard(names.Select(name => Path.Combine(folder, name)).ToArray());
            CapturePresetWindow(manager, "jvt-issue-129.png");
        }
        finally { sharePreference.IsChecked = false; }
        foreach (var name in names)
            RunFfmpeg(Path.Combine(dir, "ffmpeg", "encoder", "ffmpeg.exe"),
                "-i \"" + Path.Combine(folder, name) + "\" -map 0:v:0 -map 0:a:0 -f null NUL");
        if (!System.Linq.Enumerable.SequenceEqual(marker, File.ReadAllBytes(occupied)) ||
            !System.Linq.Enumerable.SequenceEqual(marker, File.ReadAllBytes(occupiedMerge)) ||
            !System.Linq.Enumerable.SequenceEqual(original, File.ReadAllBytes(sample)) ||
            Directory.GetDirectories(folder, ".jvt-merge-*").Length != 0 ||
            clips[0].OutputName != "queue-one.mp4" || File.Exists(Path.Combine(folder, mergeOnly.OutputName)))
            throw new Exception("Naming changed a queue filename, overwrote a file, or leaked a merge input.");
        manager.Close();
        Console.WriteLine("Output naming passed in JVT: persisted template, preview, Windows sanitization and collisions, and decodable individual and combined exports.");
    }

    private static void RunQuickCommand(ClipsManager manager, RoutedUICommand command, Func<bool> finished)
    {
        command.Execute(null, manager);
        WaitForDispatcher(finished, "quick export completion");
    }

    private static void CapturePresetWindow(Window window, string name)
    {
        string folder = Environment.GetEnvironmentVariable("JVT_PRESET_SCREENSHOTS");
        if (string.IsNullOrEmpty(folder)) return;
        Directory.CreateDirectory(folder);
        if (!window.IsVisible) window.Show();
        window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
        window.UpdateLayout();
        var view = (FrameworkElement)window.Content;
        var bounds = new Rect(0, 0, view.ActualWidth, view.ActualHeight);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width), (int)Math.Ceiling(bounds.Height), 96, 96, PixelFormats.Pbgra32);
        var backdrop = new DrawingVisual();
        using (var draw = backdrop.RenderOpen())
        {
            draw.DrawRectangle(SystemColors.WindowBrush, null, bounds);
            draw.DrawRectangle(new VisualBrush(view), null, bounds);
        }
        bitmap.Render(backdrop);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(Path.Combine(folder, name))) png.Save(stream);
    }

    private static void TestHardwareEncoders(string dir, string sample)
    {
        var assembly = typeof(VideoClip).Assembly;
        var probe = assembly.GetType("JVTWpf.H264EncoderProbe", true);
        var methods = BindingFlags.Static | BindingFlags.NonPublic;
        var fakeMethod = probe.GetMethod("DetectAsync", methods, null,
            new[] { typeof(string), typeof(Func<string, string, Tuple<int, string, string>>) }, null);
        Func<string, string, Tuple<int, string, string>> fake = (exe, args) =>
        {
            if (args == "-encoders") return Tuple.Create(0, " V..... libx264\n V..... h264_nvenc\n V..... h264_amf\n", "");
            if (args.Contains("h264_nvenc")) return Tuple.Create(1, "", "Cannot load nvcuda.dll");
            if (args.Contains("h264_qsv")) throw new Exception("Unregistered QSV must not be initialized.");
            return Tuple.Create(0, "", "");
        };
        var simulated = ProbeResults((Task)fakeMethod.Invoke(null, new object[] { "ffmpeg.exe", fake }));
        if (!IsReady(simulated, "libx264") || IsReady(simulated, "h264_nvenc") ||
            !IsReady(simulated, "h264_amf") || IsReady(simulated, "h264_qsv"))
            throw new Exception("Probe did not distinguish a working encoder, driver failure, and missing encoder.");
        string ffmpeg = Path.Combine(dir, @"ffmpeg\encoder\ffmpeg.exe");
        var realMethod = probe.GetMethod("DetectAsync", methods, null, new[] { typeof(string) }, null);
        var actual = ProbeResults((Task)realMethod.Invoke(null, new object[] { ffmpeg }));
        if (!IsReady(actual, "libx264") || actual.Length != 4) throw new Exception("Real software probe did not pass.");

        var clips = new ObservableCollection<VideoClip>();
        clips.Add(FastClip(sample, "hardware-fallback.mp4", 0, 1, false));
        clips[0].Length = TimeSpan.FromSeconds(1);
        var unavailable = System.Linq.Enumerable.FirstOrDefault(System.Linq.Enumerable.Cast<object>(actual),
            option => !ReadReady(option));
        if (unavailable != null)
        {
            string id = ReadId(unavailable);
            var encoderType = assembly.GetType("JVTWpf.FFmpegEncoder", true);
            var encoder = Activator.CreateInstance(encoderType, new object[] { clips });
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            encoderType.GetProperty("HardwareCodec", flags).SetValue(encoder, id);
            var retry = encoderType.GetProperty("RetryOnCpu", flags);
            var encode = encoderType.GetMethod("Encode");
            object[] settings = { 320, 240, 1000, 24, true, 1048576L, false };
            retry.SetValue(encoder, false);
            try
            {
                encode.Invoke(encoder, settings);
                throw new Exception("Unavailable hardware succeeded with fallback disabled.");
            }
            catch (TargetInvocationException ex)
            {
                if (!ex.InnerException.Message.Contains("enable CPU fallback")) throw;
            }
            string output = Path.Combine(AppPaths.Output, "hardware-fallback.mp4");
            if (File.Exists(output)) throw new Exception("Failed hardware left a final file.");
            retry.SetValue(encoder, true);
            var results = (IList)encode.Invoke(encoder, settings);
            if (!FastMode(results[0]).Contains("CPU fallback") || new FileInfo(output).Length > 1048576L)
                throw new Exception("Actual FFmpeg hardware failure did not produce a verified CPU fallback.");
            RunFfmpeg(ffmpeg, "-i \"" + output + "\" -map 0:v:0 -map 0:a:0 -f null NUL");
            Console.WriteLine("Actual FFmpeg failure on " + id + " refused without fallback and decoded on libx264 with fallback.");
        }

        string path = Path.Combine(Environment.CurrentDirectory, "hardware-test", "export-presets.json");
        var manager = OpenPresetManager(clips, path);
        manager.Show();
        var status = (TextBlock)manager.FindName("hardwareStatus");
        WaitForDispatcher(() => !status.Text.StartsWith("Checking", StringComparison.Ordinal), "the hardware encoder probe");
        var picker = (ComboBox)manager.FindName("h264EncoderPicker");
        if (ReadId(picker.SelectedItem) != "libx264" || picker.Items.Count !=
            System.Linq.Enumerable.Count(System.Linq.Enumerable.Cast<object>(actual), ReadReady))
            throw new Exception("The UI did not list only working encoders with software selected by default.");
        CapturePresetWindow(manager, "jvt-h264-encoders.png");
        var checkbox = (CheckBox)manager.FindName("retryH264OnCpu");
        checkbox.IsChecked = false;
        manager.Close();

        string persisted = File.ReadAllText(path);
        string preferred = unavailable == null ? "h264_nvenc" : ReadId(unavailable);
        File.WriteAllText(path, persisted.Insert(1, "\"PreferredH264Encoder\":\"" + preferred + "\","));
        manager = OpenPresetManager(clips, path);
        manager.Show();
        var restored = (TextBlock)manager.FindName("hardwareStatus");
        WaitForDispatcher(() => !restored.Text.StartsWith("Checking", StringComparison.Ordinal), "the restored hardware encoder probe");
        if (((CheckBox)manager.FindName("retryH264OnCpu")).IsChecked != false ||
            ReadId(((ComboBox)manager.FindName("h264EncoderPicker")).SelectedItem) != preferred)
            throw new Exception("H.264 encoder and fallback preferences were not restored.");
        manager.Close();
        Console.WriteLine("Probe availability, real CPU export and fallback, and encoder/fallback persistence passed.");
    }

    private static Array ProbeResults(Task task)
    {
        task.GetAwaiter().GetResult();
        return (Array)task.GetType().GetProperty("Result").GetValue(task);
    }
    private static string ReadId(object x) { return (string)x.GetType().GetProperty("Id").GetValue(x); }
    private static bool ReadReady(object x) { return (bool)x.GetType().GetProperty("Ready").GetValue(x); }
    private static bool IsReady(Array xs, string id)
    {
        return ReadReady(System.Linq.Enumerable.Single(System.Linq.Enumerable.Cast<object>(xs), x => ReadId(x) == id));
    }
    private static void WaitForDispatcher(Func<bool> done, string operation = "a Windows UI condition")
    {
        if (!TryWaitForDispatcher(done, 25000))
            throw new Exception("Timed out waiting for " + operation + ".");
    }

    private static bool TryWaitForDispatcher(Func<bool> done, int milliseconds)
    {
        if (done()) return true;
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        var elapsed = Stopwatch.StartNew();
        timer.Tick += (s, e) => { if (done() || elapsed.ElapsedMilliseconds >= milliseconds) frame.Continue = false; };
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        return done();
    }

    private static void TestRecentRecordings(string dir, string sample)
    {
        var path = Path.Combine(Environment.CurrentDirectory, "recent-tests", "recording-folders.json");
        var root = Path.Combine(Path.GetDirectoryName(path), "Gameplay captures");
        var nvidia = Path.Combine(root, "NVIDIA");
        Directory.CreateDirectory(nvidia);
        string obs = Path.Combine(root, "OBS - Ranked match.mp4");
        string replay = Path.Combine(nvidia, "NVIDIA - Last round.mp4");
        string locked = Path.Combine(root, "Recording in progress.mp4");
        string young = Path.Combine(root, "Recording just saved.mp4");
        File.Copy(sample, obs);
        File.Copy(sample, replay);
        File.Copy(sample, locked);
        File.Copy(sample, young);
        File.SetLastWriteTimeUtc(obs, DateTime.UtcNow.AddMinutes(-11));
        File.SetLastWriteTimeUtc(replay, DateTime.UtcNow.AddMinutes(-7));
        File.SetLastWriteTimeUtc(locked, DateTime.UtcNow.AddMinutes(-2));
        File.SetLastWriteTimeUtc(young, DateTime.UtcNow.AddHours(1));
        var assembly = typeof(VideoClip).Assembly;
        var flags = BindingFlags.Static | BindingFlags.NonPublic;
        var settings = assembly.GetType("JVTWpf.RecordingFolders", true);
        var loadSettings = settings.GetMethod("Load", flags);
        var config = loadSettings.Invoke(null, new object[] { path });
        var folders = (IList)settings.GetProperty("Paths").GetValue(config);
        folders.Add(root);
        settings.GetProperty("LoadOnStartup").SetValue(config, true);
        settings.GetMethod("Save", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(config, new object[] { path });
        var saved = loadSettings.Invoke(null, new object[] { path });
        if (!(bool)settings.GetProperty("LoadOnStartup").GetValue(saved) ||
            !((IList)settings.GetProperty("Paths").GetValue(saved)).Contains(root))
            throw new Exception("Folders and startup preference did not persist.");
        var catalog = assembly.GetType("JVTWpf.RecentRecordings", true);
        var scan = catalog.GetMethod("Scan", flags);
        var options = new object[] { new[] { root, nvidia } };
        using (var write = File.Open(locked, FileMode.Open, FileAccess.Write, FileShare.Read))
        {
            var entries = (IList)scan.Invoke(null, options);
            if (entries.Count != 2 || ReadRecordingPath(entries[0]) != replay)
                throw new Exception("Scan must sort newest first, deduplicate nested roots, and skip young/locked recordings.");
            string opened = null;
            VideoClip queued = null;
            Action<string> open = file => opened = file;
            Func<string, Task> queue = async file =>
            {
                var meta = (Task)catalog.GetMethod("DetailsAsync", flags).Invoke(null,
                    new object[] { file, true, System.Threading.CancellationToken.None });
                await meta.ConfigureAwait(false);
                var result = meta.GetType().GetProperty("Result").GetValue(meta);
                queued = (VideoClip)catalog.GetMethod("BuildClip", flags).Invoke(null,
                    new object[] { file, result, new[] { Path.GetFileName(file) } });
            };
            var window = (Window)Activator.CreateInstance(typeof(RecentRecordingsWindow),
                BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { path, open, queue }, null);
            window.Show();
            var list = (ListView)window.FindName("recordingList");
            WaitForDispatcher(() => list.Items.Count == 2 && list.Items[0].GetType().GetProperty("Thumbnail").GetValue(list.Items[0]) != null);
            string duration = (string)list.Items[0].GetType().GetProperty("Length").GetValue(list.Items[0]);
            if (duration != "0:03") throw new Exception("Expected the real FFprobe duration, got " + duration);
            CapturePresetWindow(window, "jvt-recent-recordings.png");
            var rules = BindingFlags.Instance | BindingFlags.NonPublic;
            list.SelectedIndex = 0;
            window.GetType().GetMethod("OpenSelected", rules).Invoke(window, new object[] { null, new RoutedEventArgs() });
            if (opened != replay) throw new Exception("Open selected did not route the latest selected recording.");
            window.GetType().GetMethod("QueueSelected", rules).Invoke(window, new object[] { null, new RoutedEventArgs() });
            var status = (TextBlock)window.FindName("status");
            WaitForDispatcher(() => status.Text.StartsWith("Queued ", StringComparison.Ordinal));
            if (queued == null || queued.Length.TotalSeconds < 2.9 || !queued.HasAudio ||
                queued.OutputName != "NVIDIA - Last round (2).mp4")
                throw new Exception("Full clip queueing did not preserve the duration/audio and avoid a name collision.");

            string later = Path.Combine(root, "Steam - New highlight.mp4");
            File.Copy(sample, later);
            File.SetLastWriteTimeUtc(later, DateTime.UtcNow.AddMinutes(-4));
            WaitForDispatcher(() => list.Items.Count == 3 && ReadRecordingPath(list.Items[0]) == later);
            window.Close();
        }
        if (ShortcutCommand(Key.R, ModifierKeys.Control, null) != "LoadNewest")
            throw new Exception("Ctrl+R is not bound to Load newest.");
        Console.WriteLine("Recording folders, filtering and ordering, real thumbnails and duration, opening, queueing, and watcher refresh passed.");
    }

    private static string ReadRecordingPath(object item)
    {
        return (string)item.GetType().GetProperty("Path").GetValue(item);
    }

    private static void TestHighlightUi(MainWindow window, IEditorPlayback player, string dir)
    {
        var flags = BindingFlags.Static | BindingFlags.NonPublic;
        var utility = typeof(VideoClip).Assembly.GetType("JVTWpf.HighlightSelection", true);
        var range = utility.GetMethod("TryRange", flags);
        CheckHighlightRange(range, 120, 110, 30, true, 80, 110);
        CheckHighlightRange(range, 9, 20, 60, true, 0, 9);
        CheckHighlightRange(range, 0, 10, 15, false, 0, 0);
        CheckHighlightRange(range, 40, 0, 30, false, 0, 0);
        CheckHighlightRange(range, 90, 50, 15, true, 35, 50);
        var input = utility.GetMethod("IsTextOrPicker", flags);
        if (!(bool)input.Invoke(null, new object[] { new TextBox() }) ||
            !(bool)input.Invoke(null, new object[] { new ComboBox() }) ||
            (bool)input.Invoke(null, new object[] { new Button() }))
            throw new Exception("Text/picker input is not protected from playback shortcuts.");

        var unloaded = LegacyMainWindow();
        ((Button)unloaded.FindName("markHighlightButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (!((TextBlock)unloaded.FindName("highlightStatus")).Text.Contains("Open a recording"))
            throw new Exception("An unloaded highlight did not show a useful message.");
        unloaded.Close();

        var pause = player.PauseAsync();
        WaitForDispatcher(() => pause.GetAwaiter().IsCompleted, "the Flyleaf Pause command");
        if (!pause.GetAwaiter().GetResult()) throw new Exception("Flyleaf rejected Pause.");
        WaitForDispatcher(() => player.IsPaused, "Flyleaf paused state");
        Console.WriteLine("Highlight preview paused after playback advanced.");
        var seek = player.SeekReadyAsync(TimeSpan.FromSeconds(1.75), () => player.IsOpen);
        WaitForDispatcher(() => seek.GetAwaiter().IsCompleted, "the highlight seek command");
        if (!seek.GetAwaiter().GetResult()) throw new Exception("Flyleaf rejected the highlight seek.");
        WaitForDispatcher(() => Math.Abs(player.Position.TotalSeconds - 1.75) < 0.15,
            "the highlight preview frame at 1.75 seconds");
        Console.WriteLine("Highlight preview reached the requested in-point.");
        ((ComboBox)window.FindName("highlightLength")).SelectedIndex = 0;
        ((Button)window.FindName("markHighlightButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var state = (TextBlock)window.FindName("highlightStatus");
        var fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var clip = (VideoClip)typeof(MainWindow).GetField("currentClip", fields).GetValue(window);
        if (!state.Text.StartsWith("Marked", StringComparison.Ordinal) || clip.Start != TimeSpan.Zero ||
            clip.End != player.Position || clip.Length < TimeSpan.FromSeconds(1))
            throw new Exception("The actual player did not mark and clamp the highlight to its playhead.");
        var speed = typeof(MainWindow).GetMethod("ChangeSpeed", fields);
        speed.Invoke(window, new object[] { 1 });
        if (Math.Abs(player.Speed - 1.25) > 0.02) throw new Exception("Playback speed did not change.");
        speed.Invoke(window, new object[] { 0 });
        if (Math.Abs(player.Speed - 1) > 0.02) throw new Exception("Playback speed did not reset.");
        TimeSpan position = player.Position;
        window.Dispatcher.BeginInvoke(new Action(() => typeof(MainWindow).GetMethod("StepFrame", fields)
            .Invoke(window, new object[] { true })));
        WaitForDispatcher(() => player.Position > position, "a frame advance after the JVT step command");
        CapturePresetWindow(window, "jvt-highlight-shortcuts.png");

        var queue = (IList)typeof(MainWindow).GetField("videoClips", fields).GetValue(window);
        int size = queue.Count;
        ClipsManager shareManager = null;
        ((Button)window.FindName("exportHighlightButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitForDispatcher(() =>
        {
            shareManager = (ClipsManager)typeof(MainWindow).GetField("highlightManager", fields).GetValue(window);
            return shareManager?.LatestQuickExport.Outputs.Count == 1;
        }, "the isolated-highlight latest export row");
        string output = shareManager.LatestQuickExport.Outputs[0].Path;
        if (!File.Exists(output) || queue.Count != size) throw new Exception("Highlight export should save one file without changing the queue.");
        RunFfmpeg(Path.Combine(dir, @"ffmpeg\encoder\ffmpeg.exe"),
            "-i \"" + output + "\" -map 0:v:0 -map 0:a:0 -f null NUL");
        var manager = (Window)typeof(MainWindow).GetField("highlightManager", fields).GetValue(window);
        if (manager != null) manager.Close();
        Console.WriteLine("Highlight range edges, text input, real WPF frame/speed controls and isolated preset export passed.");
    }

    private static void CheckHighlightRange(MethodInfo range, double duration, double position, int seconds,
        bool expected, double start, double end)
    {
        object[] args = { TimeSpan.FromSeconds(duration), TimeSpan.FromSeconds(position), seconds, TimeSpan.Zero, TimeSpan.Zero };
        if ((bool)range.Invoke(null, args) != expected || (TimeSpan)args[3] != TimeSpan.FromSeconds(start) ||
            (TimeSpan)args[4] != TimeSpan.FromSeconds(end))
            throw new Exception("Incorrect clamped highlight range.");
    }

    private static void TestClipEditingHistory(MainWindow window, IEditorPlayback player, string sample)
    {
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var queue = (IList)typeof(MainWindow).GetField("videoClips", fields).GetValue(window);
        byte[] source = File.ReadAllBytes(sample);
        ClickHistoryButton(window, "buttonEncode");
        var manager = (ClipsManager)typeof(MainWindow).GetField("managerWindow", fields).GetValue(window);
        var grid = (DataGrid)manager.FindName("dataGridClips");
        var undo = (Button)manager.FindName("undoQueueButton");
        var redo = (Button)manager.FindName("redoQueueButton");

        ClickHistoryButton(manager, "buttonClearClips");
        if (queue.Count != 0 || !undo.IsEnabled || redo.IsEnabled) throw new Exception("Queue clear was not recorded.");
        ClickHistoryButton(manager, "undoQueueButton");
        if (queue.Count != 2 || undo.IsEnabled || !redo.IsEnabled) throw new Exception("Queue clear was not one reversible edit.");
        ClickHistoryButton(manager, "redoQueueButton");

        var current = (VideoClip)typeof(MainWindow).GetField("currentClip", fields).GetValue(window);
        var priorEnd = current.End;
        var seek = player.SeekReadyAsync(TimeSpan.FromSeconds(1.25), () => player.IsOpen);
        WaitForDispatcher(() => seek.GetAwaiter().IsCompleted && Math.Abs(player.Position.TotalSeconds - 1.25) < 0.12);
        ClickHistoryButton(window, "buttonClipEnd");
        var trimmedEnd = current.End;
        if (trimmedEnd == priorEnd || current.Length != current.End - current.Start)
            throw new Exception("Player trim did not change the range.");
        ClickHistoryButton(manager, "undoQueueButton");
        if (current.End != priorEnd) throw new Exception("Clip Manager undo did not restore the player trim.");
        ClickHistoryButton(window, "redoEditButton");
        if (current.End != trimmedEnd) throw new Exception("Player redo did not restore the trim.");

        ClickHistoryButton(window, "buttonClipAdd");
        ClickHistoryButton(window, "buttonClipAdd");
        if (queue.Count != 2) throw new Exception("Adding two clips did not populate the queue.");
        var first = (VideoClip)queue[0];
        var second = (VideoClip)queue[1];
        ClickHistoryButton(window, "undoEditButton");
        if (queue.Count != 1 || !redo.IsEnabled) throw new Exception("Undo add did not remove the last clip.");
        ClickHistoryButton(manager, "redoQueueButton");
        if (queue.Count != 2 || !object.ReferenceEquals(queue[1], second))
            throw new Exception("Redo add lost the original clip.");

        grid.SelectedItem = second;
        ClickHistoryButton(manager, "moveClipUpButton");
        if (!object.ReferenceEquals(queue[0], second)) throw new Exception("Move up did not reorder the queue.");
        ClickHistoryButton(manager, "undoQueueButton");
        if (!object.ReferenceEquals(queue[0], first)) throw new Exception("Undo did not reverse the move.");
        ClickHistoryButton(manager, "redoQueueButton");
        if (!object.ReferenceEquals(queue[0], second)) throw new Exception("Redo did not replay the move.");

        manager.Activate();
        grid.UpdateLayout();
        var column = System.Linq.Enumerable.Single(grid.Columns, col => (string)col.Header == "Volume (0-250)");
        grid.SelectedItem = second;
        grid.ScrollIntoView(second, column);
        grid.CurrentCell = new DataGridCellInfo(second, column);
        var display = column.GetCellContent(second);
        if (display != null && display.Parent is DataGridCell) ((DataGridCell)display.Parent).Focus();
        if (!grid.BeginEdit()) throw new Exception("Could not start the actual volume cell editor.");
        var editor = (TextBox)column.GetCellContent(second);
        int oldVolume = second.Volume;
        editor.Text = "72";
        if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true) || second.Volume != 72)
            throw new Exception("The actual WPF volume cell did not commit.");
        for (int i = 0; i < 3; i++)
        {
            ClickHistoryButton(manager, "undoQueueButton");
            if (second.Volume != oldVolume) throw new Exception("Undo did not restore the volume.");
            ClickHistoryButton(manager, "redoQueueButton");
            if (second.Volume != 72) throw new Exception("Redo did not restore the edited volume.");
        }
        ClickHistoryButton(manager, "undoQueueButton");
        CapturePresetWindow(manager, "jvt-clip-edit-history.png");
        second.Volume = oldVolume; // A no-op should preserve redo.
        if (!redo.IsEnabled) throw new Exception("A no-op wrongly cleared redo.");

        var remove = (MenuItem)grid.ContextMenu.Items[0];
        remove.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (queue.Count != 1 || redo.IsEnabled) throw new Exception("A new remove did not invalidate redo.");
        ClickHistoryButton(manager, "undoQueueButton");
        if (queue.Count != 2 || !object.ReferenceEquals(queue[0], second))
            throw new Exception("Undo remove did not restore the correct clip and position.");
        if (!System.Linq.Enumerable.SequenceEqual(source, File.ReadAllBytes(sample)))
            throw new Exception("Editing history modified the source recording.");
        manager.Close();
        Console.WriteLine("Undo/redo verified through JVT: shared player trim, add, remove, reorder, clear, WPF volume edit, and redo invalidation.");
    }

    private static void ClickHistoryButton(Window window, string name)
    {
        var control = (Button)window.FindName(name);
        if (control == null || !control.IsEnabled) throw new Exception("Expected an enabled " + name + ".");
        control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void TestEditingSessions(MainWindow window, IEditorPlayback player, string sample)
    {
        var fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var queueField = typeof(MainWindow).GetField("videoClips", fields);
        var queue = (IList)queueField.GetValue(window);
        var current = (VideoClip)typeof(MainWindow).GetField("currentClip", fields).GetValue(window);
        string dir = Path.Combine(Environment.CurrentDirectory, "editing-session-test");
        Directory.CreateDirectory(dir);
        string missing = Path.Combine(dir, "Moved recording.mp4");
        var first = FastClip(sample, "first.mp4", 0.25, 1.5, true);
        first.Volume = 67;
        first.MergeAudioTracks = true;
        first.MultiTrackAudio = true;
        var second = FastClip(missing, "second.mp4", 0.5, 2, false);
        second.Encode = false;
        queue.Add(first);
        queue.Add(second);
        current.Start = TimeSpan.FromSeconds(0.25);
        current.End = TimeSpan.FromSeconds(1.75);
        current.Length = current.End - current.Start;
        var presetType = typeof(VideoClip).Assembly.GetType("JVTWpf.ExportPresets", true);
        var defaults = presetType.GetMethod("Defaults", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[0]);
        var presets = (IList)presetType.GetProperty("Items").GetValue(defaults);
        var preset = System.Linq.Enumerable.Single(System.Linq.Enumerable.Cast<object>(presets),
            item => (string)item.GetType().GetProperty("Name").GetValue(item) == "Discord Free");
        preset.GetType().GetProperty("LimitMiB").SetValue(preset, 17);
        var active = typeof(MainWindow).GetField("sessionPreset", fields);
        active.SetValue(window, preset);

        var save = typeof(MainWindow).GetMethod("SaveSessionTo", fields);
        var open = typeof(MainWindow).GetMethod("OpenSessionFrom", fields);
        string path = Path.Combine(dir, "Ranked highlights.jvt.json");
        var original = File.ReadAllBytes(sample);
        save.Invoke(window, new object[] { path });
        save.Invoke(window, new object[] { path });
        byte[] before = File.ReadAllBytes(path);
        if (Directory.GetFiles(dir, "*.tmp").Length != 0) throw new Exception("Atomic save leaked its temporary file.");
        try
        {
            save.Invoke(window, new object[] { sample });
            throw new Exception("Session save was allowed to overwrite a recording.");
        }
        catch (TargetInvocationException ex) { if (!(ex.InnerException is InvalidDataException)) throw; }
        if (!System.Linq.Enumerable.SequenceEqual(original, File.ReadAllBytes(sample)))
            throw new Exception("The source changed while saving.");

        queue.Clear();
        open.Invoke(window, new object[] { path });
        queue = (IList)queueField.GetValue(window);
        if (((Button)window.FindName("undoEditButton")).IsEnabled || ((Button)window.FindName("redoEditButton")).IsEnabled)
            throw new Exception("Opening another session retained the previous editing history.");
        var loadedFirst = (VideoClip)queue[0];
        var loadedSecond = (VideoClip)queue[1];
        if (queue.Count != 2 || loadedFirst.OutputName != "first.mp4" || loadedSecond.OutputName != "second.mp4" ||
            loadedFirst.Start != first.Start || loadedFirst.End != first.End || loadedFirst.Volume != 67 ||
            !loadedFirst.Merge || !loadedFirst.MergeAudioTracks || loadedSecond.Encode || loadedSecond.filePath != missing)
            throw new Exception("The session did not restore clip order, time ranges, or settings.");
        var reopened = active.GetValue(window);
        if ((string)reopened.GetType().GetProperty("Name").GetValue(reopened) != "Discord Free" ||
            (int)reopened.GetType().GetProperty("LimitMiB").GetValue(reopened) != 17)
            throw new Exception("The session did not restore the preset snapshot.");
        var selection = (VideoClip)typeof(MainWindow).GetField("currentClip", fields).GetValue(window);
        if (selection.Start != TimeSpan.FromSeconds(0.25) || selection.End != TimeSpan.FromSeconds(1.75))
            throw new Exception("Reopening the same media did not restore the current selection.");

        var status = (TextBlock)window.FindName("sessionStatus");
        if (!status.Text.Contains("1 missing")) throw new Exception("Missing media was not reported.");
        CapturePresetWindow(window, "jvt-editing-session.png");
        var relinkType = typeof(VideoClip).Assembly.GetType("JVTWpf.RelinkSourcesWindow", true);
        var relinkWindow = (Window)Activator.CreateInstance(relinkType, fields, null, new object[] { new[] { missing } }, null);
        CapturePresetWindow(relinkWindow, "jvt-relink-sources.png");
        relinkWindow.Close();

        string originalBad = Path.Combine(dir, "invalid.jvt.json");
        File.WriteAllText(originalBad, "{invalid json}");
        try
        {
            open.Invoke(window, new object[] { originalBad });
            throw new Exception("Invalid session was accepted.");
        }
        catch (TargetInvocationException ex) { if (!(ex.InnerException is InvalidDataException)) throw; }
        if (!object.ReferenceEquals(queue, queueField.GetValue(window)) ||
            !System.Linq.Enumerable.SequenceEqual(before, File.ReadAllBytes(path)))
            throw new Exception("Invalid recovery changed the active queue or saved session.");

        typeof(MainWindow).GetMethod("ApplySessionRelinks", fields).Invoke(window,
            new object[] { new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { missing, sample } } });
        if (loadedSecond.filePath != sample || loadedSecond.Start != second.Start || loadedSecond.End != second.End)
            throw new Exception("Relinking did not preserve the cut.");
        typeof(MainWindow).GetMethod("WriteRecovery", fields).Invoke(window, new object[0]);
        var recover = (Button)window.FindName("recoverSessionButton");
        if (!recover.IsEnabled) throw new Exception("Recovery copy was not created.");
        var sessionType = typeof(VideoClip).Assembly.GetType("JVTWpf.EditingSession", true);
        var recoveryPath = (string)sessionType.GetProperty("RecoveryPath", BindingFlags.Static | BindingFlags.NonPublic)
            .GetValue(null, null);
        var recovery = sessionType.GetMethod("Load", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { recoveryPath });
        var recoveryWindowType = typeof(VideoClip).Assembly.GetType("JVTWpf.SessionRecoveryWindow", true);
        var recoveryWindow = (Window)Activator.CreateInstance(recoveryWindowType, fields, null, new[] { recovery }, null);
        recoveryWindow.Owner = window;
        CapturePresetWindow(recoveryWindow, "jvt-issue-107-recovery.png");
        recoveryWindow.Close();
        Console.WriteLine("Editing session, preset snapshot, missing-source recovery, source safety, and invalid-session rollback passed.");
    }
}
