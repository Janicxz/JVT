using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace JVTWpf
{
    public partial class ClipsManager
    {
        private readonly HashSet<VideoClip> storyboardObserved = new HashSet<VideoClip>();
        private bool syncingStoryboard;
        private StoryboardMap storyboardMap = new StoryboardMap(new VideoClip[0], false);
        private SequencePreviewWindow storyboardSequence;
        internal Action<VideoClip, TimeSpan> StoryboardSourceSeek { get; set; }
        internal string StoryboardPreferenceFile { get; set; }
        internal bool HasStoryboardSequence { get { return storyboardSequence != null; } }

        private string StoryboardPath
        {
            get { return StoryboardPreferenceFile ?? System.IO.Path.Combine(AppPaths.Settings, "queue-view.txt"); }
        }

        internal void LoadStoryboardPreference()
        {
            bool cards = false;
            try { cards = File.ReadAllText(StoryboardPath).Trim() == "storyboard"; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            queueStoryboardToggle.IsChecked = cards;
            DisplayStoryboard(cards);
        }

        private void SaveStoryboardPreference(bool cards)
        {
            string dest = StoryboardPath;
            string temp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest));
                File.WriteAllText(temp, cards ? "storyboard" : "list");
                if (File.Exists(dest)) File.Replace(temp, dest, null);
                else File.Move(temp, dest);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                presetStatus.Text = UiText.Format("Queue view could not be saved: {0}", ex.Message);
            }
            finally
            {
                try { File.Delete(temp); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }
        }

        private void InitializeStoryboard()
        {
            queueStoryboardCards.ItemsSource = videoClips;
            queueStoryboardCards.ContextMenu = dataGridClips.ContextMenu;
            GongSolutions.Wpf.DragDrop.DragDrop.SetDropHandler(queueStoryboardCards, new QueueDropHandler(this));
            queueStoryboardToggle.Click += (sender, args) =>
            {
                bool requested = queueStoryboardToggle.IsChecked == true;
                if (!CommitClipEdit())
                {
                    queueStoryboardToggle.IsChecked = !requested;
                    return;
                }
                DisplayStoryboard(requested);
                SaveStoryboardPreference(requested);
            };
            dataGridClips.SelectionChanged += (_, args) =>
            {
                if (syncingStoryboard) return;
                var clip = dataGridClips.SelectedItem as VideoClip;
                SyncCards(clip, false);
                storyboardSequence?.SelectStoryboardClip(clip);
            };
            queueStoryboardCards.SelectionChanged += (_, args) =>
            {
                if (syncingStoryboard) return;
                var clip = queueStoryboardCards.SelectedItem as VideoClip;
                if (clip == null) return;
                dataGridClips.SelectedItem = clip;
            };
            queueStoryboardCards.PreviewMouseRightButtonDown += (_, args) =>
            {
                var origin = args.OriginalSource as DependencyObject;
                var container = origin == null ? null : ItemsControl.ContainerFromElement(queueStoryboardCards, origin) as ListBoxItem;
                if (container != null) container.IsSelected = true;
            };
            queueStoryboardCards.MouseDoubleClick += (_, args) =>
            {
                if (queueStoryboardCards.SelectedItem != null) ShowRangeEditor();
            };
            queueStoryboardCards.PreviewKeyDown += (_, args) =>
            {
                var key = args.Key == Key.System ? args.SystemKey : args.Key;
                if (key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
                {
                    ShowRangeEditor();
                    args.Handled = true;
                }
                else if (key == Key.Delete && Keyboard.Modifiers == ModifierKeys.None)
                {
                    DataGridContextDelete_Click(this, new RoutedEventArgs());
                    args.Handled = true;
                }
                else if ((key == Key.Left || key == Key.Right) && Keyboard.Modifiers == ModifierKeys.Alt)
                {
                    MoveSelectedClip(key == Key.Left ? -1 : 1);
                    args.Handled = true;
                }
            };
            queueStoryboardStrip.SeekRequested += async point => await SeekStoryboard(point);
            videoClips.CollectionChanged += StoryboardQueueChanged;
            Closed += (_, args) =>
            {
                SetStoryboardSequence(null);
                videoClips.CollectionChanged -= StoryboardQueueChanged;
                foreach (var clip in storyboardObserved) clip.PropertyChanged -= StoryboardClipChanged;
                storyboardObserved.Clear();
            };
            StoryboardQueueChanged(null, null);
            LoadStoryboardPreference();
        }

        private void DisplayStoryboard(bool visible)
        {
            dataGridClips.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
            queueStoryboardCards.Visibility = queueStoryboardStrip.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            queueStoryboardToggle.Content = UiText.Get(visible ? "Clip list" : "Storyboard");
            var clip = dataGridClips.SelectedItem as VideoClip;
            SyncCards(clip, false);
            if (visible && clip != null)
            {
                queueStoryboardCards.ScrollIntoView(clip);
                if (storyboardSequence == null) SeedStoryboardSource();
            }
        }

        private void SyncCards(VideoClip clip, bool setGrid)
        {
            syncingStoryboard = true;
            try
            {
                if (setGrid && clip != null && videoClips.Contains(clip)) dataGridClips.SelectedItem = clip;
                queueStoryboardCards.SelectedItem = clip;
                queueStoryboardStrip.Display(storyboardMap, clip);
            }
            finally { syncingStoryboard = false; }
        }

        private void StoryboardQueueChanged(object sender, NotifyCollectionChangedEventArgs args)
        {
            var current = new HashSet<VideoClip>(videoClips);
            foreach (var removed in storyboardObserved.Where(clip => !current.Contains(clip)).ToArray())
            {
                removed.PropertyChanged -= StoryboardClipChanged;
                storyboardObserved.Remove(removed);
            }
            foreach (var clip in current)
                if (storyboardObserved.Add(clip)) clip.PropertyChanged += StoryboardClipChanged;
            RebuildStoryboardMap();
        }

        private void StoryboardClipChanged(object sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(VideoClip.Length) || args.PropertyName == nameof(VideoClip.StoryboardDuration) ||
                args.PropertyName == nameof(VideoClip.Merge)) RebuildStoryboardMap();
        }

        private void RebuildStoryboardMap()
        {
            storyboardMap = new StoryboardMap(videoClips, storyboardSequence?.StoryboardMergeOnly == true);
            queueStoryboardStrip.Display(storyboardMap, dataGridClips.SelectedItem as VideoClip);
            if (storyboardSequence != null) StoryboardSequencePosition();
            else SeedStoryboardSource();
        }

        internal void SetStoryboardSequence(SequencePreviewWindow sequence)
        {
            if (storyboardSequence != null)
            {
                storyboardSequence.StoryboardStateChanged -= StoryboardSequenceChanged;
                storyboardSequence.StoryboardSelectionChanged -= StoryboardSequenceSelection;
            }
            storyboardSequence = sequence;
            if (sequence != null)
            {
                sequence.StoryboardStateChanged += StoryboardSequenceChanged;
                sequence.StoryboardSelectionChanged += StoryboardSequenceSelection;
                sequence.SelectStoryboardClip(dataGridClips.SelectedItem as VideoClip);
            }
            RebuildStoryboardMap();
        }

        private void StoryboardSequenceChanged(bool layout)
        {
            if (layout) RebuildStoryboardMap();
            else StoryboardSequencePosition();
        }

        private void StoryboardSequencePosition()
        {
            var position = storyboardSequence?.StoryboardPlayhead;
            queueStoryboardStrip.SetMarker(position?.Clip, position?.Source ?? TimeSpan.Zero);
        }

        private void StoryboardSequenceSelection(VideoClip clip)
        {
            if (!syncingStoryboard && clip != null)
            {
                SyncCards(clip, true);
                if (queueStoryboardCards.IsVisible) queueStoryboardCards.ScrollIntoView(clip);
            }
        }

        private void SeedStoryboardSource()
        {
            var clip = dataGridClips.SelectedItem as VideoClip;
            var at = clip == null ? null : SourcePlayhead?.Invoke(clip);
            if (at.HasValue) queueStoryboardStrip.SetMarker(clip, at.Value);
        }

        internal void UpdateStoryboardSource(string path, TimeSpan position)
        {
            if (storyboardSequence != null || !queueStoryboardStrip.IsVisible) return;
            var clip = dataGridClips.SelectedItem as VideoClip;
            if (!string.Equals(path, clip?.filePath, StringComparison.OrdinalIgnoreCase)) clip = null;
            queueStoryboardStrip.SetMarker(clip, position);
        }

        private async Task SeekStoryboard(StoryboardPosition position)
        {
            if (!CommitClipEdit()) return;
            if (position.Clip.StoryboardMissing)
            {
                queueHistoryStatus.Text = UiText.Get("Missing recording");
                return;
            }
            SyncCards(position.Clip, true);
            if (queueStoryboardCards.IsVisible) queueStoryboardCards.ScrollIntoView(position.Clip);
            if (storyboardSequence != null) await storyboardSequence.SeekStoryboard(position);
            else StoryboardSourceSeek?.Invoke(position.Clip, position.Source);
        }
    }
}
