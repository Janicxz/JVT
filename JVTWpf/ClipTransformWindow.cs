using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace JVTWpf
{
    internal sealed class ClipTransformWindow : Window
    {
        private readonly double duration;
        private readonly int width, height;
        private readonly List<TransformKeyframe> frames;
        private readonly ListBox keys = new ListBox { Height = 115 };
        private readonly TextBox[] fields = Enumerable.Range(0, 4).Select(i => new TextBox()).ToArray();
        private readonly Slider previewTime = new Slider { Minimum = 0 };
        private readonly ComboBox interpolation = new ComboBox();
        private readonly TextBlock status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) };
        private readonly Border picture;
        private readonly Border viewport;
        private readonly Button apply, add, remove;
        private bool updating;
        private Point? dragStart;
        private TransformKeyframe dragFrame;
        internal ClipTransform Result { get; private set; }

        internal ClipTransformWindow(BitmapSource bitmap, int width, int height, double duration, ClipTransform previous)
        {
            this.width = width; this.height = height; this.duration = duration;
            frames = previous == null ? new List<TransformKeyframe> { new TransformKeyframe(0, 1, .5, .5) } : previous.Keyframes.ToList();
            Width = 900; Height = 540; MinWidth = 640; MinHeight = 430;
            Title = UiText.Get("Zoom and pan");
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "UiCanvas");

            var root = new DockPanel { Margin = new Thickness(14) };
            var intro = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            intro.Children.Add(new TextBlock { Text = Title, FontSize = 21, FontWeight = FontWeights.SemiBold });
            intro.Children.Add(new TextBlock { Text = UiText.Get("Frame a gameplay detail. Use one keyframe for a static zoom, or add another at the preview time."),
                TextWrapping = TextWrapping.Wrap });
            DockPanel.SetDock(intro, Dock.Top); root.Children.Add(intro);

            var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            footer.Children.Add(new TextBlock { Text = UiText.Get("Preview time") });
            previewTime.Maximum = duration;
            footer.Children.Add(previewTime); footer.Children.Add(status);
            var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            actions.Children.Add(apply = Make("Apply framing", () =>
            {
                var transform = new ClipTransform(frames, interpolation.SelectedIndex == 1);
                Result = transform.IsIdentity ? null : transform;
                DialogResult = true;
            }));
            actions.Children.Add(new Button { Content = UiText.Get("Cancel"), IsCancel = true, Margin = new Thickness(4) });
            footer.Children.Add(actions);
            DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);

            var controls = new StackPanel { Width = 255, Margin = new Thickness(12, 0, 0, 0) };
            controls.Children.Add(new TextBlock { Text = UiText.Get("Transform keyframes"), FontWeight = FontWeights.SemiBold });
            controls.Children.Add(keys);
            var edits = new WrapPanel();
            edits.Children.Add(add = Make("Add at preview time", AddKey));
            edits.Children.Add(remove = Make("Remove", () =>
            {
                if (keys.SelectedIndex < 0 || frames.Count <= 1) return;
                int index = keys.SelectedIndex; frames.RemoveAt(index); Rebuild(Math.Min(index, frames.Count - 1));
            }));
            edits.Children.Add(Make("Reset framing", () =>
            {
                frames.Clear(); frames.Add(new TransformKeyframe(0, 1, .5, .5));
                interpolation.SelectedIndex = 0; Rebuild(0);
            }));
            controls.Children.Add(edits);
            var form = new Grid();
            form.ColumnDefinitions.Add(new ColumnDefinition());
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            string[] headings = { "Time (s)", "Zoom (%)", "Center X (%)", "Center Y (%)" };
            for (int i = 0; i < fields.Length; i++) AddField(form, i, headings[i], fields[i]);
            interpolation.Items.Add(UiText.Get("Linear"));
            interpolation.Items.Add(UiText.Get("Ease in/out"));
            interpolation.SelectedIndex = previous?.Ease == true ? 1 : 0;
            AddField(form, fields.Length, "Interpolation", interpolation);
            controls.Children.Add(form);
            var scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = controls };
            DockPanel.SetDock(scroller, Dock.Right); root.Children.Add(scroller);

            picture = new Border { Width = width, Height = height, Background = Brushes.Black,
                Child = new Image { Source = bitmap, Stretch = Stretch.Uniform } };
            viewport = new Border { Width = width, Height = height, ClipToBounds = true, Background = Brushes.Black, Child = picture };
            root.Children.Add(new Viewbox { Child = viewport, Stretch = Stretch.Uniform });
            Content = root;

            NameScope.SetNameScope(this, new NameScope());
            RegisterName("zoomPreviewTime", previewTime);
            RegisterName("zoomValue", fields[1]);
            RegisterName("addTransformKey", add);
            RegisterName("transformKeys", keys);
            RegisterName("applyTransform", apply);
            keys.SelectionChanged += (s, e) => { if (!updating) LoadSelection(true); };
            foreach (var box in fields) box.TextChanged += (s, e) => CommitFields();
            previewTime.ValueChanged += (s, e) => Draw();
            interpolation.SelectionChanged += (s, e) => Draw();
            viewport.MouseLeftButtonDown += StartDrag;
            viewport.MouseMove += MoveDrag;
            viewport.MouseLeftButtonUp += (s, e) => viewport.ReleaseMouseCapture();
            viewport.LostMouseCapture += (s, e) => { dragStart = null; dragFrame = null; };
            Rebuild(0);
        }

        private static Button Make(string caption, Action handler)
        {
            var button = new Button { Content = UiText.Get(caption), Margin = new Thickness(4) };
            button.Click += (s, e) => handler();
            return button;
        }

        private static void AddField(Grid grid, int row, string caption, Control input)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = UiText.Get(caption), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(label, row); grid.Children.Add(label);
            input.Margin = new Thickness(0, 2, 0, 2);
            Grid.SetRow(input, row); Grid.SetColumn(input, 1); grid.Children.Add(input);
            System.Windows.Automation.AutomationProperties.SetName(input, UiText.Get(caption));
        }

        private void UpdateKeyList(int index)
        {
            updating = true;
            keys.ItemsSource = frames.Select((f, i) => (i + 1) + " · " + VideoEffects.N(f.At) + " s · " +
                VideoEffects.N(f.Zoom * 100) + "%").ToArray();
            keys.SelectedIndex = index; updating = false;
        }

        private void Rebuild(int index)
        {
            UpdateKeyList(index);
            LoadSelection(true);
        }

        private void LoadSelection(bool seek)
        {
            if (keys.SelectedIndex < 0) return;
            updating = true;
            var frame = frames[keys.SelectedIndex];
            var v = new[] { frame.At, frame.Zoom * 100, frame.X * 100, frame.Y * 100 };
            for (int i = 0; i < v.Length; i++) fields[i].Text = VideoEffects.N(v[i]);
            if (seek) previewTime.Value = Math.Min(duration, frame.At);
            updating = false;
            remove.IsEnabled = frames.Count > 1;
            apply.IsEnabled = true; Draw();
        }

        private void CommitFields()
        {
            if (updating || keys.SelectedIndex < 0) return;
            var values = new double[4];
            for (int i = 0; i < values.Length; i++)
                if (!double.TryParse(fields[i].Text, NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])) { Invalid(); return; }
            double at = Math.Round(values[0], 6);
            if (!(at >= 0 && at <= duration + .000001) || frames.Where((frame, i) => i != keys.SelectedIndex).Any(f => Math.Abs(f.At - at) < .000001))
            { Invalid(); return; }
            var changed = new TransformKeyframe(at, values[1] / 100, values[2] / 100, values[3] / 100);
            try { new ClipTransform(new[] { changed }, false); }
            catch (InvalidDataException) { Invalid(); return; }
            frames[keys.SelectedIndex] = changed; frames.Sort((a, b) => a.At.CompareTo(b.At));
            UpdateKeyList(frames.IndexOf(changed));
            apply.IsEnabled = true;
            previewTime.Value = Math.Min(duration, at);
            Draw();
        }

        private void Invalid()
        {
            apply.IsEnabled = add.IsEnabled = false;
            status.Text = UiText.Get("Use distinct keyframe times, zoom 100–300%, and centers within the picture.");
        }

        private void AddKey()
        {
            if (frames.Count >= ClipTransform.Maximum) return;
            var at = Math.Round(previewTime.Value, 6);
            if (frames.Any(f => Math.Abs(f.At - at) < .000001)) return;
            var v = new ClipTransform(frames, interpolation.SelectedIndex == 1).Evaluate(at);
            var key = new TransformKeyframe(at, v.Zoom, v.X, v.Y);
            frames.Add(key); frames.Sort((a, b) => a.At.CompareTo(b.At));
            Rebuild(frames.IndexOf(key));
        }

        private void Draw()
        {
            var state = new ClipTransform(frames, interpolation.SelectedIndex == 1).Evaluate(previewTime.Value);
            double w = Math.Ceiling(width * state.Zoom / 2) * 2, h = Math.Ceiling(height * state.Zoom / 2) * 2;
            double left = Math.Floor(Math.Max(0, Math.Min(w - width, w * state.X - width / 2d)));
            double top = Math.Floor(Math.Max(0, Math.Min(h - height, h * state.Y - height / 2d)));
            picture.RenderTransform = new MatrixTransform(w / width, 0, 0, h / height, -left, -top);
            add.IsEnabled = apply.IsEnabled && frames.Count < ClipTransform.Maximum && !frames.Any(f => Math.Abs(f.At - previewTime.Value) < .000001);
            if (apply.IsEnabled) status.Text = VideoEffects.N(previewTime.Value) + " / " + VideoEffects.N(duration) + " s · " +
                UiText.Get("Still framing preview. Drag at a selected keyframe to pan.");
        }

        private void StartDrag(object sender, MouseButtonEventArgs e)
        {
            if (keys.SelectedIndex < 0 || !apply.IsEnabled) return;
            var frame = frames[keys.SelectedIndex];
            if (Math.Abs(previewTime.Value - frame.At) >= .000001 || frame.Zoom <= 1) return;
            dragStart = e.GetPosition(viewport); dragFrame = frame; viewport.CaptureMouse(); e.Handled = true;
        }

        private void MoveDrag(object sender, MouseEventArgs e)
        {
            if (!dragStart.HasValue || e.LeftButton != MouseButtonState.Pressed || keys.SelectedIndex < 0) return;
            var p = e.GetPosition(viewport);
            double x = Math.Max(0, Math.Min(1, dragFrame.X - (p.X - dragStart.Value.X) / (width * dragFrame.Zoom)));
            double y = Math.Max(0, Math.Min(1, dragFrame.Y - (p.Y - dragStart.Value.Y) / (height * dragFrame.Zoom)));
            frames[keys.SelectedIndex] = new TransformKeyframe(dragFrame.At, dragFrame.Zoom, x, y);
            LoadSelection(false);
        }
    }
}
