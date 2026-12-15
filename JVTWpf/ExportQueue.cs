using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace JVTWpf
{
    internal sealed class ExportSnapshot
    {
        private readonly ObservableCollection<VideoClip> clips;
        private readonly ExportPreset preset;
        private readonly AnimationOptions animation;
        private readonly int clipIndex;
        private readonly ExportNaming naming;
        private readonly string hardware;
        private readonly bool retryOnCpu;
        private readonly string notice;
        private readonly bool webm;
        internal string WatchFolder { get; set; }
        internal bool WatchRemux { get; set; }
        internal WatchEntry WatchSource { get; set; }
        private readonly DateTime queuedAt = DateTime.Now;

        internal ExportSnapshot(ObservableCollection<VideoClip> snapshot, ExportPreset preset,
            ExportNaming naming, string hardware, bool retryOnCpu, string notice)
            : this(snapshot, preset, naming, hardware, retryOnCpu, notice, false) { }

        internal ExportSnapshot(ObservableCollection<VideoClip> snapshot, ExportPreset preset,
            ExportNaming naming, string hardware, bool retryOnCpu, string notice, bool webm)
        {
            this.webm = webm;
            clips = snapshot;
            this.preset = preset?.Snapshot();
            this.naming = naming == null ? null : new ExportNaming { Enabled = naming.Enabled,
                Template = naming.Template, Label = naming.Label };
            this.hardware = hardware;
            this.retryOnCpu = retryOnCpu;
            this.notice = notice;
        }

        internal ExportSnapshot(VideoClip clip, int clipIndex, AnimationOptions animation, ExportNaming naming)
            : this(new ObservableCollection<VideoClip> { clip }, null, naming, null, false, null)
        {
            this.animation = animation.Snapshot();
            this.clipIndex = clipIndex;
        }

        internal int SourceCount { get { return clips.Where(item => item.Encode || item.Merge || animation != null)
            .Select(item => item.filePath).Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase).Count(); } }
        internal bool AutomaticNames { get { return webm || animation != null || naming?.Enabled == true; } }
        internal string Title
        {
            get
            {
                return animation != null ? animation.Format + " · " + clips[0].OutputName
                    : UiText.Format("{0} · {1} clip(s)", UiText.Get(preset.Name), clips.Count(item => item.Encode || item.Merge)) +
                        (webm ? " · WebM" : "");
            }
        }
        internal ExportPlan Plan(IEnumerable<string> reserved, bool retry)
        {
            if (WatchFolder != null) return WatchRules.Plan(clips.Single(), WatchFolder, reserved ?? Enumerable.Empty<string>());
            return animation != null ? ExportPlan.CreateAnimation(clips[0], clipIndex, naming,
                ExportPlan.OutputFolder, queuedAt, reserved, animation.Extension)
                : ExportPlan.CreateVideo(clips, naming, ExportPlan.OutputFolder, queuedAt, reserved, retry, webm);
        }

        internal List<ExportResult> Run(ExportPlan plan, ISet<string> approved, CancellationToken token,
            Action<EncoderProgressEventArgs> progress, Action<ExportResult> published)
        {
            var encoder = new FFmpegEncoder(clips) {
                SoftwareCodec = H264EncoderProbe.Software(preset?.Codec), WebM = webm,
                Quality = preset?.Quality, ShareableMp4 = !webm && preset?.UsesShareableMp4 == true, HardwareCodec = hardware, RetryOnCpu = retryOnCpu, EncoderNotice = notice,
                ApprovedOverwrites = approved, OutputPlan = plan, Cancellation = token, OutputPublished = published
            };
            encoder.OnEncodingProgress += (s, e) => progress(e);
            if (WatchFolder != null)
            {
                if (!WatchRules.SafeAncestors(WatchFolder)) throw new IOException(UiText.Get("The output folder is unavailable or uses a link."));
                Directory.CreateDirectory(WatchFolder);
                var clip = clips.Single();
                using (var locked = new FileStream(clip.filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (WatchSource != null && (locked.Length != WatchSource.Bytes ||
                        File.GetLastWriteTimeUtc(clip.filePath).Ticks != WatchSource.ChangedTicks))
                        throw new IOException(UiText.Get("The recording changed before automation could process it."));
                    if (WatchRemux)
                    {
                        var result = encoder.RemuxWatchedClip(clip, plan.Clips[clip]);
                        published(result);
                        return new List<ExportResult> { result };
                    }
                    return encoder.Encode(preset.Width, preset.Height, preset.Bitrate, preset.Fps, false,
                        preset.LimitMiB * 1048576L, false);
                }
            }
            if (animation != null) return encoder.EncodeAnimation(clips[0], animation, plan.Clips[clips[0]]);
            return encoder.Encode(preset.Width, preset.Height, preset.Bitrate, preset.Fps,
                !webm && hardware != null, webm ? 0 : preset.LimitMiB * 1048576L, !webm && preset.Fast);
        }
    }

    public sealed class ExportJob : INotifyPropertyChanged
    {
        internal readonly Guid Id = Guid.NewGuid();
        internal Guid? RetryOf { get; set; }
        internal readonly CancellationTokenSource Cancellation = new CancellationTokenSource();
        internal readonly TaskCompletionSource<List<ExportResult>> Completion =
            new TaskCompletionSource<List<ExportResult>>(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly ExportSnapshot Snapshot;
        internal readonly ExportPlan Plan;
        internal readonly ISet<string> Approved;
        internal readonly List<ExportResult> Outputs = new List<ExportResult>();
        private readonly Stopwatch clock = new Stopwatch();
        private string state = "Pending";
        private string details = "";
        private double fraction;
        private double speed;
        private double eta = -1;
        public event PropertyChangedEventHandler PropertyChanged;
        public string Title { get; private set; }
        public string State { get { return state; } }
        public string Details { get { return details; } }
        public double Fraction { get { return fraction; } }
        public string Percent { get { return fraction.ToString("P0", CultureInfo.InvariantCulture); } }
        public string Speed { get { return speed > 0 ? speed.ToString("0.##", CultureInfo.InvariantCulture) + "×" : "—"; } }
        public string Elapsed { get { return Clock(clock.Elapsed.TotalSeconds); } }
        public string Remaining { get { return eta >= 0 ? Clock(eta) : "—"; } }
        internal bool CanCancel { get { return state == "Pending" || state == "Running"; } }
        internal bool CanRetry { get { return state == "Cancelled" || state == "Failed"; } }

        internal ExportJob(ExportSnapshot snapshot, ExportPlan plan, ISet<string> approved)
        {
            Snapshot = snapshot;
            Plan = plan;
            Approved = approved;
            Title = snapshot.Title;
        }

        internal void Change(string value, string description = "")
        {
            state = value;
            details = description;
            if (state == "Running") clock.Start();
            if (state == "Completed" || state == "Failed" || state == "Cancelled")
            {
                clock.Stop();
                speed = 0;
                eta = -1;
            }
            if (state == "Completed") fraction = 1;
            Notify();
        }

        internal void ShowProgress(EncoderProgressEventArgs report)
        {
            if (state != "Running") return;
            fraction = Math.Max(0, Math.Min(0.999, report.Fraction));
            speed = report.Speed;
            eta = report.RemainingSeconds;
            Notify();
        }

        internal void Notify() { PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null)); }

        private static string Clock(double seconds)
        {
            var value = TimeSpan.FromSeconds(Math.Max(0, Math.Min(seconds, TimeSpan.FromDays(365).TotalSeconds)));
            return ((long)value.TotalMinutes).ToString("00") + ":" + value.Seconds.ToString("00");
        }
    }

    internal sealed class ExportQueue
    {
        private readonly Dispatcher dispatcher;
        private readonly DispatcherTimer elapsedTimer;
        private ExportJob active;
        private const int PendingLimit = 32;
        internal static ExportQueue Shared { get; } = new ExportQueue(Dispatcher.CurrentDispatcher);
        internal readonly ObservableCollection<ExportJob> Jobs = new ObservableCollection<ExportJob>();

        private ExportQueue(Dispatcher dispatcher)
        {
            this.dispatcher = dispatcher;
            elapsedTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(1) };
            elapsedTimer.Tick += (s, e) => active?.Notify();
        }

        internal bool HasWork { get { return Jobs.Any(job => !job.Completion.Task.IsCompleted); } }

        internal IEnumerable<string> Reservations { get
        {
            return Jobs.Where(job => !job.Completion.Task.IsCompleted).SelectMany(job => job.Plan.Paths).ToArray();
        } }

        internal void VerifyCapacity(int count)
        {
            dispatcher.VerifyAccess();
            if (count < 1 || Jobs.Count(candidate => !candidate.Completion.Task.IsCompleted) + count > PendingLimit)
                throw new InvalidOperationException(UiText.Get("The export queue cannot fit this batch. Wait or select fewer outputs."));
        }

        internal ExportJob Enqueue(ExportSnapshot snapshot, ExportPlan plan, ISet<string> approved, Guid? retryOf = null)
        {
            VerifyCapacity(1);
            foreach (var old in Jobs.Where(candidate => candidate.Completion.Task.IsCompleted).Take(Math.Max(0, Jobs.Count - 99)).ToArray())
                Jobs.Remove(old);
            var job = new ExportJob(snapshot, plan, approved) { RetryOf = retryOf };
            Jobs.Add(job);
            StartNext();
            return job;
        }

        internal void Cancel(ExportJob job)
        {
            dispatcher.VerifyAccess();
            if (!job.CanCancel) return;
            job.Cancellation.Cancel();
            if (ReferenceEquals(job, active)) job.Change("Cancelling", UiText.Get("Stopping FFmpeg and cleaning up temporary files…"));
            else FinishCancelled(job);
        }

        internal ExportJob Retry(ExportJob job)
        {
            dispatcher.VerifyAccess();
            if (!job.CanRetry) return null;
            // Keep every already published file, including valid partial results from the earlier attempt.
            return Enqueue(job.Snapshot, job.Snapshot.Plan(Reservations, true),
                new HashSet<string>(StringComparer.OrdinalIgnoreCase), job.Id);
        }

        internal async Task CancelAll()
        {
            dispatcher.VerifyAccess();
            var incomplete = Jobs.Where(job => !job.Completion.Task.IsCompleted).ToArray();
            foreach (var job in incomplete) Cancel(job);
            try { await Task.WhenAll(incomplete.Select(job => job.Completion.Task)).ConfigureAwait(false); }
            catch (Exception) { } // Failures and cancellations have already been recorded per job.
        }

        private void FinishCancelled(ExportJob job)
        {
            job.Change("Cancelled", job.Outputs.Count == 0 ? UiText.Get("No files were published.") :
                UiText.Format("Kept {0} completed output(s).", job.Outputs.Count));
            ExportHistory.Shared.Record(job);
            job.Completion.TrySetCanceled();
            job.Cancellation.Dispose();
        }

        private async void StartNext()
        {
            if (active != null) return;
            var job = Jobs.FirstOrDefault(candidate => candidate.State == "Pending");
            if (job == null) { elapsedTimer.Stop(); return; }
            active = job;
            job.Change("Running");
            elapsedTimer.Start();
            var updates = Stopwatch.StartNew();
            try
            {
                var results = await Task.Run(() => job.Snapshot.Run(job.Plan, job.Approved, job.Cancellation.Token, report =>
                {
                    if (updates.ElapsedMilliseconds < 180 && report.Fraction < 1) return;
                    updates.Restart();
                    dispatcher.BeginInvoke(new Action(() => job.ShowProgress(report)), DispatcherPriority.Background);
                }, output =>
                {
                    // Preserve publication order before marking the job complete.
                    dispatcher.Invoke(() => { job.Outputs.Add(output); job.Notify(); });
                })).ConfigureAwait(false);
                await dispatcher.InvokeAsync(() =>
                {
                    job.Change("Completed", UiText.Format("{0} output(s) saved.", results.Count));
                    ExportHistory.Shared.Record(job);
                    job.Completion.TrySetResult(results);
                    job.Cancellation.Dispose();
                }).Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await dispatcher.InvokeAsync(() => FinishCancelled(job)).Task.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                await dispatcher.InvokeAsync(() =>
                {
                    job.Change("Failed", UiText.Get(ex.Message) + (job.Outputs.Count == 0 ? "" : UiText.Get(" Completed outputs were kept.")));
                    ExportHistory.Shared.Record(job);
                    job.Completion.TrySetException(ex);
                    job.Cancellation.Dispose();
                }).Task.ConfigureAwait(false);
            }
            finally
            {
                await dispatcher.InvokeAsync(() => { active = null; StartNext(); }).Task.ConfigureAwait(false);
            }
        }
    }

    internal sealed class FfmpegProgress
    {
        private long microseconds;
        private bool hasMicroseconds;
        private double speed;

        internal void Line(string line, Action<double, double> update)
        {
            if (line == null) return;
            int equals = line.IndexOf('=');
            if (equals <= 0) return;
            string key = line.Substring(0, equals);
            string value = line.Substring(equals + 1).Trim();
            long time;
            double rate;
            switch (key)
            {
                case "out_time_us":
                    if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out time))
                    {
                        microseconds = time;
                        hasMicroseconds = true;
                    }
                    break;
                case "out_time_ms": // Older FFmpeg reports microseconds despite the field name.
                    if (!hasMicroseconds && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out time))
                        microseconds = time;
                    break;
                case "speed":
                    speed = double.TryParse(value.TrimEnd('x'), NumberStyles.Float, CultureInfo.InvariantCulture, out rate) &&
                        rate > 0 && !double.IsInfinity(rate) ? rate : 0;
                    break;
                case "progress":
                    update(Math.Max(0, microseconds) / 1000000.0, speed);
                    break;
            }
        }
    }
}
