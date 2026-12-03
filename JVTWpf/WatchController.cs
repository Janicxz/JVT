using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace JVTWpf
{
    internal sealed class WatchController : IDisposable
    {
        private readonly string path;
        private readonly string presetPath;
        private readonly Dispatcher dispatcher;
        private readonly Func<string, RecordingDetails, bool> queueClip;
        private readonly Func<bool> canAccept;
        private readonly DispatcherTimer timer;
        private readonly Dictionary<Guid, ExportJob> active = new Dictionary<Guid, ExportJob>();
        private HashSet<string> firstSight = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private CancellationTokenSource poll;
        private FileStream lockFile;
        private bool disposed;
        internal WatchRules Rules { get; private set; } = new WatchRules();
        internal string Warning { get; private set; }
        internal bool CanEdit { get { return lockFile != null && !disposed; } }
        internal event EventHandler Changed = delegate { };

        internal WatchController(string path, string presetPath, Dispatcher dispatcher,
            Func<string, RecordingDetails, bool> queueClip, Func<bool> canAccept)
        {
            this.path = path;
            this.presetPath = presetPath;
            this.dispatcher = dispatcher;
            this.queueClip = queueClip;
            this.canAccept = canAccept;
            timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(5) };
            timer.Tick += async (s, e) => await Poll();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
                lockFile = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                Rules = WatchRules.Load(path);
                if (Rules.Running) timer.Start();
            }
            catch (Exception ex) when (CanReport(ex))
            {
                lockFile?.Dispose(); lockFile = null;
                Warning = UiText.Get("Watch rules could not start. Check the settings or close the other JVT instance.");
            }
        }

        internal bool Apply(WatchRules next)
        {
            dispatcher.VerifyAccess();
            if (!CanEdit) return false;
            next.Validate();
            try { next.Save(path); }
            catch (Exception ex) when (CanReport(ex))
            {
                PauseAfterWriteFailure();
                return false;
            }
            // Drop old observations when configuration changes. A new pattern or output
            // destination must be rechecked against two consecutive stable polls.
            poll?.Cancel();
            firstSight.Clear();
            Rules = next;
            Warning = null;
            if (next.Running) timer.Start(); else timer.Stop();
            Changed(this, EventArgs.Empty);
            return true;
        }

        internal void Stop(bool cancelExports)
        {
            dispatcher.VerifyAccess();
            timer.Stop();
            poll?.Cancel();
            var next = Rules.Copy();
            next.Running = false;
            Apply(next);
            if (cancelExports)
                foreach (var job in active.Values.ToArray())
                    ExportQueue.Shared.Cancel(job);
        }

        private void PauseAfterWriteFailure()
        {
            timer.Stop();
            poll?.Cancel();
            Rules.Running = false;
            Warning = UiText.Get("Watch rules paused because the log could not be saved.");
            Changed(this, EventArgs.Empty);
        }

        private bool Checkpoint()
        {
            try { Rules.Save(path); return true; }
            catch (Exception ex) when (CanReport(ex)) { PauseAfterWriteFailure(); return false; }
        }

        internal Task<List<WatchEntry>> Preview(WatchRules draft, WatchRule rule, CancellationToken token)
        {
            draft.Validate();
            return Task.Run(() =>
            {
                var results = draft.Candidates(rule, token);
                foreach (var row in results)
                {
                    if (rule.Action == WatchRule.Queue) row.Output = UiText.Get("Clip queue; no file is written");
                    else
                    {
                        var clip = new VideoClip { filePath = row.Path, OutputName = WatchRules.OutputName(row.Path) };
                        var plan = WatchRules.Plan(clip, rule.Destination, Enumerable.Empty<string>());
                        row.Output = plan.Clips[clip];
                    }
                }
                return results;
            }, token);
        }

        internal async Task Poll()
        {
            dispatcher.VerifyAccess();
            if (!CanEdit || !canAccept() || !Rules.Running || poll != null || active.Count >= 6) return;
            var scan = new CancellationTokenSource();
            poll = scan;
            try
            {
                var snapshot = Rules.Copy();
                var candidates = await Task.Run(() => snapshot.Candidates(null, scan.Token), scan.Token).ConfigureAwait(false);
                var pending = await dispatcher.InvokeAsync(() =>
                {
                    if (scan.IsCancellationRequested || !Rules.Running || disposed) return new WatchEntry[0];
                    var stable = candidates.Where(row => firstSight.Contains(row.Identity)).Take(3).ToArray();
                    firstSight = new HashSet<string>(candidates.Select(row => row.Identity), StringComparer.OrdinalIgnoreCase);
                    return stable;
                }).Task.ConfigureAwait(false);
                foreach (var row in pending)
                {
                    var rule = await dispatcher.InvokeAsync(() =>
                    {
                        if (scan.IsCancellationRequested || !CanEdit || !Rules.Running || !canAccept() || active.Count >= 6 ||
                            ExportQueue.Shared.Jobs.Count(job => !job.Completion.Task.IsCompleted) >= 24) return null;
                        if (Rules.Entries.Count >= WatchRules.MaximumEntries)
                        {
                            timer.Stop();
                            Rules.Running = false;
                            Checkpoint();
                            Warning = UiText.Get("Watch rules paused: the 3,000-entry duplicate protection log is full.");
                            Changed(this, EventArgs.Empty);
                            return null;
                        }
                        return Rules.Rules.FirstOrDefault(item => item.Id == row.RuleId && item.Enabled)?.Copy();
                    }).Task.ConfigureAwait(false);
                    if (rule != null) await Submit(row, rule, false, scan.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                await dispatcher.InvokeAsync(() =>
                {
                    poll = null;
                    scan.Dispose();
                }).Task.ConfigureAwait(false);
            }
        }

        internal async Task Retry(Guid id)
        {
            dispatcher.VerifyAccess();
            if (!CanEdit || !canAccept() || active.Count >= 6) return;
            var entry = Rules.Entries.FirstOrDefault(row => row.Id == id && CanRetry(row));
            var rule = entry == null ? null : Rules.Rules.FirstOrDefault(row => row.Id == entry.RuleId && row.Enabled);
            if (rule == null)
            {
                Warning = UiText.Get("Enable the original rule before retrying.");
                Changed(this, EventArgs.Empty);
                return;
            }
            await Submit(entry.Copy(), rule.Copy(), true, CancellationToken.None);
        }

        internal static bool CanRetry(WatchEntry entry)
        {
            return entry != null && (entry.State == "Failed" || entry.State == "Cancelled" || entry.State == "Interrupted");
        }

        private async Task Submit(WatchEntry candidate, WatchRule rule, bool retry, CancellationToken token)
        {
            // Reserve the identity first. A crash, pause, or terminal failure never
            // silently reprocesses a claimed version of a recording on restart.
            bool reserved = await dispatcher.InvokeAsync(() =>
            {
                if (!CanEdit || !canAccept() || token.IsCancellationRequested || Rules.IsOutput(candidate.Path) ||
                    (!retry && (!Rules.Running || Rules.Entries.Any(row => row.Identity.Equals(candidate.Identity, StringComparison.OrdinalIgnoreCase)))))
                    return false;
                var current = Rules.Rules.FirstOrDefault(item => item.Id == rule.Id);
                if (current == null || !current.Enabled || !WatchRules.Under(candidate.Path, current.Source) ||
                    !current.Matches(candidate.Path)) return false;
                var prior = Rules.Entries.FirstOrDefault(row => row.Id == candidate.Id);
                if (retry && !CanRetry(prior)) return false;
                if (prior != null) candidate.PreviousOutput = prior.Output ?? prior.PreviousOutput;
                candidate.Output = null;
                candidate.TimeUtc = DateTime.UtcNow;
                candidate.State = "Scheduled";
                if (prior != null) Rules.Entries.Remove(prior);
                Rules.Entries.Add(candidate);
                bool ok = Checkpoint();
                Changed(this, EventArgs.Empty);
                return ok;
            }).Task.ConfigureAwait(false);
            if (!reserved) return;

            try
            {
                var details = await RecentRecordings.DetailsAsync(candidate.Path, false, token).ConfigureAwait(false);
                var current = await Task.Run(() => WatchRules.SafeAncestors(rule.Source)
                    ? WatchRules.Inspect(candidate.Path, candidate.RuleId) : null, token).ConfigureAwait(false);
                await dispatcher.InvokeAsync(() =>
                {
                    if (disposed || !canAccept() || token.IsCancellationRequested)
                    {
                        Complete(candidate.Id, "Cancelled", null);
                        return;
                    }
                    if (current == null || !candidate.Identity.Equals(current.Identity, StringComparison.OrdinalIgnoreCase) || details.Duration <= TimeSpan.Zero)
                    {
                        Complete(candidate.Id, "Failed", null);
                        return;
                    }

                    if (rule.Action == WatchRule.Queue)
                    {
                        Complete(candidate.Id, queueClip(candidate.Path, details) ? "Queued" : "Failed", null);
                        return;
                    }

                    string warning;
                    var preset = ExportPresets.Load(presetPath, out warning).Items.Single(row => row.Name ==
                        (rule.Action == WatchRule.Remux ? "Fast / lossless" : rule.Preset));
                    var clip = new VideoClip { filePath = candidate.Path, OutputName = WatchRules.OutputName(candidate.Path),
                        Start = TimeSpan.Zero, End = details.Duration, Length = details.Duration, Volume = 100,
                        Encode = true, HasAudio = details.HasAudio };
                    var snapshot = new ExportSnapshot(new System.Collections.ObjectModel.ObservableCollection<VideoClip> { clip },
                        preset, null, null, false, null) { WatchFolder = rule.Destination, WatchRemux = rule.Action == WatchRule.Remux, WatchSource = candidate };
                    var queue = ExportQueue.Shared;
                    var plan = snapshot.Plan(queue.Reservations, true);
                    candidate.Output = plan.Paths.Single();
                    var currentEntry = Rules.Entries.SingleOrDefault(row => row.Id == candidate.Id);
                    if (currentEntry != null) currentEntry.Output = candidate.Output;
                    if (!Checkpoint()) return;
                    var job = queue.Enqueue(snapshot, plan, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                    active.Add(candidate.Id, job);
                    Observe(candidate.Id, job);
                }).Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            { await dispatcher.InvokeAsync(() => Complete(candidate.Id, "Cancelled", null)).Task.ConfigureAwait(false); }
            catch (Exception ex) when (CanReport(ex) || ex is InvalidOperationException || ex is ArgumentException || ex is System.ComponentModel.Win32Exception)
            { await dispatcher.InvokeAsync(() => Complete(candidate.Id, "Failed", null)).Task.ConfigureAwait(false); }
        }

        private async void Observe(Guid id, ExportJob job)
        {
            string state, output = null;
            try
            {
                var files = await job.Completion.Task.ConfigureAwait(false);
                state = "Completed";
                output = files.FirstOrDefault()?.Path;
            }
            catch (OperationCanceledException) { state = "Cancelled"; }
            catch (Exception) { state = "Failed"; }
            if (!dispatcher.HasShutdownStarted)
                await dispatcher.InvokeAsync(() =>
                {
                    active.Remove(id);
                    Complete(id, state, output);
                }).Task.ConfigureAwait(false);
        }

        private void Complete(Guid id, string state, string output)
        {
            if (disposed) return;
            var row = Rules.Entries.FirstOrDefault(item => item.Id == id);
            if (row == null) return;
            row.State = state;
            if (output != null) row.Output = output;
            Checkpoint();
            Changed(this, EventArgs.Empty);
        }

        internal static bool CanReport(Exception ex)
        {
            return ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
                ex is SerializationException || ex is System.Xml.XmlException || ex is SecurityException;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            timer.Stop();
            poll?.Cancel();
            lockFile?.Dispose();
            lockFile = null;
        }
    }
}
