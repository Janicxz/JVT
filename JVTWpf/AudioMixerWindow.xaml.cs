using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.IO;
using System.Linq;
using System.Media;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace JVTWpf
{
    public sealed class AudioMixerRow : INotifyPropertyChanged
    {
        private int gainDb;
        private bool muted;
        private bool solo;
        public string Name { get; internal set; }
        public string Layout { get; internal set; }
        public int Stream { get; internal set; }
        public bool Muted { get { return muted; } set { Set(ref muted, value); } }
        public bool Solo { get { return solo; } set { Set(ref solo, value); } }
        public event PropertyChangedEventHandler PropertyChanged;

        private void Set<T>(ref T field, T value, [CallerMemberName] string property = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
        }
        public int GainDb
        {
            get { return gainDb; }
            set
            {
                if (value < -24 || value > 12) throw new ArgumentOutOfRangeException(nameof(value), UiText.Get("Gain must be −24 to +12 dB."));
                Set(ref gainDb, value);
            }
        }
    }

    public partial class AudioMixerWindow : Window
    {
        private readonly VideoClip clip;
        private readonly AudioStream[] streams;
        private readonly List<AudioMixerRow> rows;
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private SoundPlayer playback;
        private Stream previewStream;
        private bool closing;
        private List<AudioRedaction> redactions;
        private TimeSpan? previewPoint;
        internal AudioMix Result { get; private set; }
        internal bool LoudnessChanged { get; private set; }
        internal ClipLoudness LoudnessResult { get; private set; }

        internal AudioMixerWindow(VideoClip clip, AudioStream[] streams)
        {
            InitializeComponent();
            this.clip = clip;
            this.streams = streams;
            mixSource.Text = UiText.Format(streams.Length == 1 ? "{0} · {1} audio track" : "{0} · {1} audio tracks",
                Path.GetFileName(clip.filePath), streams.Length);
            var previous = clip.CustomAudio;
            redactions = previous?.Redactions?.ToList() ?? new List<AudioRedaction>();
            var settings = previous?.Tracks.ToDictionary(track => track.Stream);
            rows = streams.Select(track =>
            {
                AudioTrackMix saved = null;
                settings?.TryGetValue(track.Index, out saved);
                return new AudioMixerRow { Name = track.Label, Layout = track.Layout, Stream = track.Index,
                    Muted = saved?.Muted ?? (previous != null), Solo = saved?.Solo ?? false, GainDb = saved?.GainDb ?? 0 };
            }).ToList();
            trackRows.ItemsSource = rows;
            if (rows.Count > 0) trackRows.SelectedIndex = 0;
            mixMode.SelectedIndex = previous?.Separate == true ? 1 : 0;
            mixLimiter.IsChecked = previous?.LimitPeaks ?? true;
            mixPreview.IsEnabled = rows.Count != 0;
            mixReset.IsEnabled = previous != null;
            mixStatus.Text = streams.Length == 0 ? UiText.Get("This recording has no audio streams. It exports as video only.")
                : settings != null && settings.Keys.Any(index => !rows.Any(row => row.Stream == index))
                ? UiText.Get("Some saved tracks are missing. Review this list before applying.")
                : UiText.Get("Solo overrides other enabled tracks. Preview plays the first 8 seconds of this clip.");
            mixLoudness.IsEnabled = streams.Length != 0;
            mixRedactions.IsEnabled = streams.Length != 0;
            mixRedactions.Click += (sender, args) =>
            {
                if (!(trackRows.SelectedItem is AudioMixerRow selected)) return;
                StopPreview();
                var dialog = new AudioRedactionWindow(clip, selected.Stream, selected.Name, redactions) { Owner = this };
                if (dialog.ShowDialog() != true) return;
                redactions = dialog.Result ?? new List<AudioRedaction>();
                previewPoint = dialog.PreviewPoint;
                mixReset.IsEnabled = previous != null;
                mixStatus.Text = UiText.Get("Apply the mixer to save the ranges. Preview audio plays near the selected range.");
            };
            if (redactions.Count > 0 && !redactions.Any(r => !rows.Any(row => row.Stream == r.Stream)))
                mixStatus.Text = UiText.Get("Timed redactions apply to processed preview and export, not live playback.");

            mixLoudness.Click += (sender, args) =>
            {
                var mix = ReadSettings();
                if (mix == null) return;
                StopPreview();
                var input = clip.CopyForEditingOrExport();
                input.CustomAudio = mix;
                if (LoudnessChanged) input.SetLoudness(LoudnessResult);
                var dialog = new LoudnessWindow(new[] { input }) { Owner = this };
                if (dialog.ShowDialog() == true && dialog.Changes.TryGetValue(input, out var adjustment))
                {
                    LoudnessChanged = true;
                    LoudnessResult = adjustment;
                    mixStatus.Text = UiText.Get("Apply the mixer to save the mix and loudness adjustment together.");
                }
            };
            mixPreview.Click += async (sender, args) => await PreviewAsync();
            mixStop.Click += (sender, args) => StopPreview();
            mixApply.Click += (sender, args) =>
            {
                var mix = ReadSettings();
                if (mix == null) return;
                if (mix.Separate && clip.Merge && mix.Active(streams).Length > 1)
                {
                    mixStatus.Text = UiText.Get("Merged videos need one audio track. Choose Mix or turn off Merge for this clip.");
                    return;
                }
                if (LoudnessChanged && LoudnessResult != null)
                {
                    var updated = clip.CopyForEditingOrExport();
                    updated.CustomAudio = mix;
                    try
                    {
                        if (LoudnessResult.SourceKey != ClipLoudness.Key(updated))
                        {
                            mixStatus.Text = UiText.Get("Audio or the clip range changed. Re-analyze loudness or clear its saved adjustment.");
                            return;
                        }
                    }
                    catch (IOException ex) { mixStatus.Text = ex.Message; return; }
                    catch (UnauthorizedAccessException ex) { mixStatus.Text = ex.Message; return; }
                }
                Result = mix;
                DialogResult = true;
            };
            mixReset.Click += (sender, args) =>
            {
                if (redactions.Count > 0 && MessageBox.Show(this,
                    UiText.Get("Resetting will remove all timed redactions from this clip. The original audio may then be exported. Reset anyway?"),
                    UiText.Get("Audio mixer"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return;
                Result = null;
                LoudnessChanged = clip.Loudness != null || LoudnessChanged;
                LoudnessResult = null;
                DialogResult = true;
            };
            Closed += (sender, args) =>
            {
                closing = true;
                lifetime.Cancel();
                StopPreview();
                lifetime.Dispose();
            };
        }

        private AudioMix ReadSettings()
        {
            if (!trackRows.CommitEdit(DataGridEditingUnit.Cell, true) ||
                !trackRows.CommitEdit(DataGridEditingUnit.Row, true))
            {
                mixStatus.Text = UiText.Get("Correct the gain value before continuing (−24 to +12 dB).");
                return null;
            }
            if (redactions.Any(r => !rows.Any(row => row.Stream == r.Stream)))
            {
                mixStatus.Text = UiText.Get("A redacted audio track is missing. Review the audio mixer before exporting.");
                return null;
            }
            return new AudioMix { Redactions = redactions.Count == 0 ? null : redactions.ToList(), Separate = mixMode.SelectedIndex == 1, LimitPeaks = mixLimiter.IsChecked == true,
                Tracks = rows.Select(row => new AudioTrackMix { Stream = row.Stream, Muted = row.Muted,
                    Solo = row.Solo, GainDb = row.GainDb }).ToList() };
        }

        internal Task<byte[]> RenderCurrentPreviewAsync()
        {
            var mix = ReadSettings();
            if (mix == null) throw new InvalidDataException(UiText.Get("Correct the gain value before previewing."));
            var selected = trackRows.SelectedItem as AudioMixerRow;
            if (mix.Separate && selected == null) throw new InvalidDataException(UiText.Get("Select the audio track you want to audition."));
            int? audition = mix.Separate ? (int?)selected.Stream : null;
            var token = lifetime.Token;
            var start = previewPoint ?? clip.Start;
            return Task.Run(() => AudioMixer.RenderPreview(clip, mix, streams, audition, start, token), token);
        }

        private async Task PreviewAsync()
        {
            StopPreview();
            mixPreview.IsEnabled = false;
            mixStatus.Text = UiText.Get("Preparing preview…");
            try
            {
                bool separate = mixMode.SelectedIndex == 1;
                var bytes = await RenderCurrentPreviewAsync().ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() =>
                {
                    if (closing) return;
                    previewStream = new MemoryStream(bytes, false);
                    playback = new SoundPlayer(previewStream);
                    playback.Load();
                    playback.Play();
                    mixStop.IsEnabled = true;
                    mixStatus.Text = separate
                        ? UiText.Get("Auditioning the selected track. Export keeps enabled tracks separate.")
                        : UiText.Get("Playing a short preview using the same audio mix as export.");
                }).Task.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException ||
                ex is System.ComponentModel.Win32Exception || ex is OperationCanceledException || ex is TimeoutException)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (!closing) mixStatus.Text = UiText.Get(ex.Message);
                }).Task.ConfigureAwait(false);
            }
            finally
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (!closing) mixPreview.IsEnabled = true;
                }).Task.ConfigureAwait(false);
            }
        }

        private void StopPreview()
        {
            playback?.Stop();
            playback?.Dispose();
            playback = null;
            previewStream?.Dispose();
            previewStream = null;
            mixStop.IsEnabled = false;
        }
    }
}
