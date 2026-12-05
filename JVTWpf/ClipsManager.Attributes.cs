using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace JVTWpf
{
    [Flags]
    internal enum AttributeParts { Crop = 1, Audio = 2, Fades = 4, Text = 8, Speed = 16, All = 31 }

    [DataContract]
    internal sealed class ClipAttributes
    {
        [DataMember] public VideoCrop Crop;
        [DataMember] public AudioMix Mix;
        [DataMember] public int Volume;
        [DataMember] public bool Combine;
        [DataMember] public VideoEffects Effects;

        internal static T Clone<T>(T value) where T : class
        {
            if (value == null) return null;
            var serializer = new DataContractJsonSerializer(typeof(T));
            using (var stream = new MemoryStream())
            {
                serializer.WriteObject(stream, value);
                stream.Position = 0;
                return (T)serializer.ReadObject(stream);
            }
        }

        internal static ClipAttributes Capture(VideoClip clip)
        {
            return new ClipAttributes { Crop = Clone(clip.Crop), Mix = Clone(clip.CustomAudio),
                Volume = clip.Volume, Combine = clip.MergeAudioTracks, Effects = Clone(clip.Effects) };
        }

        internal void Validate()
        {
            Crop?.Validate();
            Mix?.Validate();
            Effects?.Validate();
            if (Volume < 0 || Volume > 250) throw new InvalidDataException(UiText.Get("Invalid clip attributes."));
        }

        internal ClipAttributes Prepare(VideoClip clip, AttributeParts parts, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var value = Capture(clip);
            if ((parts & AttributeParts.Crop) != 0)
            {
                value.Crop = Clone(Crop);
                if (value.Crop != null)
                {
                    var media = CropMedia.Probe(clip.filePath, token);
                    value.Crop.ValidateFor(media.Width, media.Height);
                }
            }
            if ((parts & AttributeParts.Audio) != 0)
            {
                if (value.Mix?.HasRedactions == true || Mix?.HasRedactions == true)
                    throw new InvalidDataException(UiText.Get("Timed redactions are specific to a recording. Edit them in Audio mixer instead."));
                value.Volume = Volume;
                value.Combine = Combine;
                value.Mix = Clone(Mix);
                if (Mix != null || Combine)
                {
                    var streams = AudioMixer.Probe(clip.filePath, token);
                    if (Combine && streams.Length < 2)
                        throw new InvalidDataException(UiText.Get("The destination does not have two audio tracks to combine."));
                    if (Mix != null)
                    {
                        var indices = new HashSet<int>(streams.Select(track => track.Index));
                        if (Mix.Tracks.Any(track => !indices.Contains(track.Stream)))
                            throw new InvalidDataException(UiText.Get("An audio track in the copied mix is missing from this clip."));
                    }
                }
            }
            if ((parts & (AttributeParts.Fades | AttributeParts.Text | AttributeParts.Speed)) != 0)
            {
                var old = value.Effects ?? new VideoEffects();
                var source = Effects ?? new VideoEffects();
                if ((parts & AttributeParts.Speed) != 0)
                {
                    var timeScale = old.Speed / source.Speed;
                    old.Masks = old.Masks.Select(mask => new PrivacyMask(mask.X, mask.Y, mask.Width, mask.Height,
                        mask.Start * timeScale, mask.End * timeScale, mask.Mode, mask.Strength)).ToArray();
                    old.Speed = source.Speed;
                }
                if ((parts & AttributeParts.Fades) != 0)
                {
                    old.VideoIn = source.VideoIn; old.VideoOut = source.VideoOut;
                    old.AudioIn = source.AudioIn; old.AudioOut = source.AudioOut;
                }
                if ((parts & AttributeParts.Text) != 0)
                {
                    old.Text = source.Text; old.Position = source.Position; old.SizePercent = source.SizePercent;
                    old.TextStart = source.TextStart; old.TextEnd = source.TextEnd;
                }
                if (old.HasText && old.TextStart >= (clip.End - clip.Start).TotalSeconds / old.Speed)
                    throw new InvalidDataException(UiText.Get("The text overlay starts after the end of this clip."));
                value.Effects = old.IsIdentity ? null : old;
            }
            value.Validate();
            return value;
        }

        internal void Apply(VideoClip clip)
        {
            var history = clip.History;
            clip.History = null;
            try
            {
                clip.Crop = Clone(Crop);
                clip.CustomAudio = Clone(Mix);
                clip.Volume = Volume;
                clip.MergeAudioTracks = Combine;
                clip.Effects = Clone(Effects);
            }
            finally { clip.History = history; }
        }
    }

    [DataContract]
    internal sealed class EffectPresetEntry
    {
        [DataMember] public string Name { get; set; }
        [DataMember] public ClipAttributes Value { get; set; }
    }

    [DataContract]
    internal sealed class EffectPresetStore
    {
        [DataMember] public int Version = 1;
        [DataMember] public List<EffectPresetEntry> Items = new List<EffectPresetEntry>();
        internal static string DefaultPath { get { return Path.Combine(AppPaths.Settings, "effect-presets.json"); } }
        private static readonly DataContractJsonSerializer Serializer = new DataContractJsonSerializer(typeof(EffectPresetStore));

        private void Validate()
        {
            if (Version != 1 || Items == null || Items.Count > 64 ||
                Items.Any(item => item == null || item.Value == null || !ValidName(item.Name)) ||
                Items.Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Items.Count)
                throw new InvalidDataException(UiText.Get("Invalid effect presets file."));
            foreach (var item in Items) item.Value.Validate();
        }

        internal static bool ValidName(string name) { return !string.IsNullOrWhiteSpace(name) && name.Length <= 48 && !name.Any(char.IsControl); }
        internal static EffectPresetStore Load(string path)
        {
            if (!File.Exists(path)) return new EffectPresetStore();
            using (var stream = File.OpenRead(path))
            {
                if (stream.Length > 2097152) throw new InvalidDataException(UiText.Get("Invalid effect presets file."));
                var value = (EffectPresetStore)Serializer.ReadObject(stream);
                if (value == null) throw new InvalidDataException(UiText.Get("Invalid effect presets file."));
                value.Validate();
                return value;
            }
        }

        internal void Save(string path)
        {
            Validate();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = File.Create(temp)) Serializer.WriteObject(stream, this);
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    public partial class ClipsManager
    {
        private ClipAttributes attributeClipboard;
        internal string EffectPresetsPath { get; set; }
        private Window attributesDialog;
        private TextBlock selectionSummary;
        private TextBlock inspectorSelectionSummary;

        private void AttachAttributeInspector(Panel panel)
        {
            if (selectionSummary == null) return;
            inspectorSelectionSummary = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 7) };
            panel.Children.Insert(0, inspectorSelectionSummary);
            RefreshAttributeSelection();
        }

        private void ReleaseAttributeInspector(Panel panel)
        {
            if (inspectorSelectionSummary == null) return;
            panel.Children.Remove(inspectorSelectionSummary);
            inspectorSelectionSummary = null;
        }

        private void SetupAttributes()
        {
            if (editHistory == null) return;
            dataGridClips.SelectionMode = DataGridSelectionMode.Extended;
            selectionSummary = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 7, 0) };
            DockPanel.SetDock(selectionSummary, Dock.Right);
            historyBar.Children.Insert(historyBar.Children.IndexOf(workspaceQueueTitle) + 1, selectionSummary);
            var menu = dataGridClips.ContextMenu;
            var copy = new MenuItem { Header = UiText.Get("Copy attributes") };
            copy.Click += (sender, args) => CopyAttributes();
            var edit = new MenuItem { Header = UiText.Get("Paste attributes / effect presets…") };
            edit.Click += (sender, args) => ShowAttributes();
            menu.Items.Add(new Separator());
            menu.Items.Add(copy);
            menu.Items.Add(edit);
            menu.Opened += (sender, args) =>
            {
                copy.IsEnabled = dataGridClips.SelectedItems.Count == 1;
                edit.IsEnabled = dataGridClips.SelectedItems.Count > 0;
            };
            var button = new Button { Content = UiText.Get("Attributes…"), Margin = new Thickness(0, 0, 7, 0) };
            historyBar.Children.Insert(historyBar.Children.IndexOf(workspaceQueueTitle), button);
            button.Click += (sender, args) => ShowAttributes();
            dataGridClips.SelectionChanged += (sender, args) => RefreshAttributeSelection();
            RefreshAttributeSelection();
        }

        private VideoClip[] AttributeSelection() { return dataGridClips.SelectedItems.OfType<VideoClip>().ToArray(); }

        private static string AttributeSignature<T>(T value) where T : class
        {
            if (value == null) return "";
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(T)).WriteObject(stream, value);
                return Convert.ToBase64String(stream.ToArray());
            }
        }

        private void RefreshAttributeSelection()
        {
            var selected = AttributeSelection();
            selectionSummary.Text = selected.Length > 1 ? UiText.Format("{0} selected", selected.Length) : "";
            var mixed = new List<string>();
            if (selected.Select(x => x.Volume).Distinct().Count() > 1 ||
                selected.Select(x => x.MergeAudioTracks).Distinct().Count() > 1 ||
                selected.Select(x => AttributeSignature(x.CustomAudio)).Distinct().Count() > 1) mixed.Add(UiText.Get("Audio gain / mix"));
            if (selected.Select(x => AttributeSignature(x.Crop)).Distinct().Count() > 1) mixed.Add(UiText.Get("Crop"));
            if (selected.Select(x => AttributeSignature(x.Effects)).Distinct().Count() > 1) mixed.Add(UiText.Get("Effects"));
            selectionSummary.ToolTip = mixed.Count == 0 ? null : UiText.Get("Mixed values: ") + string.Join(", ", mixed);
            if (inspectorSelectionSummary != null)
            {
                inspectorSelectionSummary.Visibility = selected.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
                inspectorSelectionSummary.Text = selectionSummary.Text +
                    (selectionSummary.ToolTip is string summary ? Environment.NewLine + summary : "");
            }
        }

        private void CopyAttributes()
        {
            if (AttributeSelection().Length != 1 || !CommitClipEdit()) return;
            attributeClipboard = ClipAttributes.Capture(AttributeSelection()[0]);
            presetStatus.Text = UiText.Get("Clip attributes copied.");
        }

        private async Task ApplyAttributesAsync(ClipAttributes source, VideoClip[] clips, AttributeParts parts, CancellationToken token)
        {
            if (parts == 0) throw new InvalidDataException(UiText.Get("Choose at least one attribute."));
            var snapshots = clips.Select(clip => clip.CopyForEditingOrExport()).ToArray();
            var after = await Task.Run(() => snapshots.Select(clip =>
            {
                try { return source.Prepare(clip, parts, token); }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException)
                {
                    throw new InvalidDataException(clip.OutputName + ": " + UiText.Get(ex.Message), ex);
                }
            }).ToArray(), token).ConfigureAwait(false);
            await Dispatcher.InvokeAsync(() =>
            {
                token.ThrowIfCancellationRequested();
                for (int i = 0; i < clips.Length; i++)
                    if (!videoClips.Contains(clips[i]) || clips[i].filePath != snapshots[i].filePath ||
                        clips[i].Start != snapshots[i].Start || clips[i].End != snapshots[i].End)
                        throw new InvalidOperationException(UiText.Get("The selection changed; try again."));
                var before = clips.Select(ClipAttributes.Capture).ToArray();
                Action<ClipAttributes[]> apply = batch =>
                {
                    for (int i = 0; i < clips.Length; i++) batch[i].Apply(clips[i]);
                    RefreshAttributeSelection();
                };
                apply(after);
                editHistory.Record("Paste clip attributes", () => apply(before), () => apply(after));
            }).Task.ConfigureAwait(false);
        }

        private void ShowAttributes()
        {
            if (editHistory == null || attributesDialog != null || !CommitClipEdit()) return;
            var selected = AttributeSelection();
            if (selected.Length == 0) return;
            string path = EffectPresetsPath ?? EffectPresetStore.DefaultPath;
            EffectPresetStore store;
            try { store = EffectPresetStore.Load(path); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is SerializationException)
            {
                presetStatus.Text = UiText.Get("Effect presets could not be opened: ") + ex.Message;
                return;
            }

            var panel = new StackPanel { Margin = new Thickness(14) };
            var headline = new TextBlock { Text = UiText.Format("{0} selected · one undo step per paste", selected.Length),
                FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
            panel.Children.Add(headline);
            if (selectionSummary.ToolTip is string summary)
                panel.Children.Add(new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
            var choices = new ComboBox { Margin = new Thickness(0, 0, 0, 8), DisplayMemberPath = "Name", Name = "effectPresetPicker" };
            var copied = new EffectPresetEntry { Name = UiText.Get("Copied clip attributes"), Value = attributeClipboard };
            Action<EffectPresetEntry> reload = item =>
            {
                var entries = store.Items.ToList();
                if (copied.Value != null) entries.Insert(0, copied);
                choices.ItemsSource = entries;
                choices.SelectedItem = item ?? entries.FirstOrDefault();
            };
            panel.Children.Add(choices);
            var tb = new TextBox { Margin = new Thickness(0, 0, 0, 5), MaxLength = 48, Name = "effectPresetName" };
            panel.Children.Add(new TextBlock { Text = UiText.Get("Preset name") });
            panel.Children.Add(tb);
            var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            panel.Children.Add(tools);
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
            Action<Action> editPreset = operation =>
            {
                var previous = store.Items.ToList();
                try { operation(); }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is SerializationException)
                {
                    store.Items = previous;
                    status.Text = UiText.Get(ex.Message);
                    reload(null);
                }
            };
            var copyButton = new Button { Content = UiText.Get("Copy attributes"), IsEnabled = selected.Length == 1, Margin = new Thickness(0, 0, 4, 4) };
            copyButton.Click += (sender, args) =>
            {
                attributeClipboard = ClipAttributes.Capture(selected[0]);
                copied.Value = attributeClipboard;
                reload(copied);
            };
            tools.Children.Add(copyButton);
            Func<string, bool> available = name => EffectPresetStore.ValidName(name) &&
                !store.Items.Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            var save = new Button { Content = UiText.Get("Save effect preset"), IsEnabled = selected.Length == 1, Margin = new Thickness(0, 0, 4, 4), Name = "saveEffectPreset" };
            save.Click += (sender, args) => editPreset(() =>
            {
                string name = tb.Text.Trim();
                if (!available(name)) throw new InvalidDataException(UiText.Get("Use a new, non-empty preset name."));
                var preset = ClipAttributes.Capture(selected[0]);
                if (preset.Mix?.HasRedactions == true) preset.Mix.Redactions = null;
                var item = new EffectPresetEntry { Name = name, Value = preset };
                store.Items.Add(item);
                store.Save(path);
                reload(item);
            });
            tools.Children.Add(save);
            var rename = new Button { Content = UiText.Get("Rename preset"), Margin = new Thickness(0, 0, 4, 4) };
            rename.Click += (sender, args) => editPreset(() =>
            {
                var item = choices.SelectedItem as EffectPresetEntry;
                string name = tb.Text.Trim();
                if (item == null || item == copied) return;
                if (!available(name)) throw new InvalidDataException(UiText.Get("Use a new, non-empty preset name."));
                var updated = new EffectPresetEntry { Name = name, Value = item.Value };
                store.Items[store.Items.IndexOf(item)] = updated;
                store.Save(path);
                reload(updated);
            });
            tools.Children.Add(rename);
            var delete = new Button { Content = UiText.Get("Delete preset"), Margin = new Thickness(0, 0, 4, 4) };
            delete.Click += (sender, args) => editPreset(() =>
            {
                var item = choices.SelectedItem as EffectPresetEntry;
                if (item == null || item == copied || MessageBox.Show(attributesDialog,
                    UiText.Get("Delete this saved effect preset?"), UiText.Get("Delete preset"), MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                store.Items.Remove(item);
                store.Save(path);
                reload(null);
            });
            tools.Children.Add(delete);
            var flags = new[] { AttributeParts.Crop, AttributeParts.Audio, AttributeParts.Fades, AttributeParts.Text, AttributeParts.Speed };
            var names = new[] { "Crop and aspect ratio", "Audio gain / mix", "Fades", "Text overlay", "Playback speed" };
            var checks = names.Select(name => new CheckBox { Content = UiText.Get(name), IsChecked = true, Margin = new Thickness(0, 0, 0, 4) }).ToArray();
            foreach (var control in checks) panel.Children.Add(control);
            panel.Children.Add(status);
            var apply = new Button { Content = UiText.Get("Apply selected attributes"), HorizontalAlignment = HorizontalAlignment.Right, Name = "applyClipAttributes" };
            panel.Children.Add(apply);
            choices.SelectionChanged += (sender, args) =>
            {
                var item = choices.SelectedItem as EffectPresetEntry;
                apply.IsEnabled = item != null;
                rename.IsEnabled = delete.IsEnabled = item != null && item != copied;
            };
            reload(null);
            apply.IsEnabled = choices.SelectedItem != null;
            rename.IsEnabled = delete.IsEnabled = choices.SelectedItem != null && choices.SelectedItem != copied;
            var window = new Window { Owner = DialogOwner, Title = UiText.Get("Paste attributes"), Width = 480,
                SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            window.SetResourceReference(Window.BackgroundProperty, "UiCanvas");
            window.Content = panel;
            var scope = new NameScope();
            NameScope.SetNameScope(panel, scope);
            foreach (var control in new FrameworkElement[] { apply, choices, tb, save }) scope.RegisterName(control.Name, control);
            attributesDialog = window;
            var cancel = new CancellationTokenSource();
            window.Closed += (sender, args) => { cancel.Cancel(); attributesDialog = null; };
            apply.Click += async (sender, args) =>
            {
                var item = choices.SelectedItem as EffectPresetEntry;
                if (item == null) return;
                var parts = (AttributeParts)0;
                for (int i = 0; i < flags.Length; i++) if (checks[i].IsChecked == true) parts |= flags[i];
                panel.IsEnabled = false;
                status.Text = UiText.Get("Checking clip compatibility…");
                try
                {
                    await ApplyAttributesAsync(item.Value, selected, parts, cancel.Token);
                    if (!cancel.IsCancellationRequested)
                    {
                        presetStatus.Text = UiText.Format("Applied attributes to {0} clip(s).", selected.Length);
                        window.Close();
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException || ex is OperationCanceledException)
                {
                    if (!cancel.IsCancellationRequested) { status.Text = ex.Message; panel.IsEnabled = true; }
                }
            };
            try { window.ShowDialog(); }
            finally { cancel.Dispose(); }
        }
    }
}
