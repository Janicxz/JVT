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
using System.Windows.Shapes;

namespace JVTWpf
{
    internal sealed class PrivacyMaskWindow : Window
    {
        private readonly List<PrivacyMask> masks;
        private readonly double duration;
        private readonly int width, height;
        private readonly Canvas canvas;
        private readonly ComboBox mode = new ComboBox();
        private readonly ListBox list = new ListBox { Height = 108 };
        private readonly Slider time = new Slider { Minimum = 0 };
        private readonly TextBlock status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        private readonly TextBox[] fields = Enumerable.Range(0, 7).Select(i => new TextBox()).ToArray();
        private readonly Button apply, add, remove;
        private bool updating;
        private Point? dragOrigin;
        private PrivacyMask dragMask;
        private bool resize;
        internal PrivacyMask[] Result { get; private set; }

        internal PrivacyMaskWindow(BitmapSource bitmap, int width, int height, double duration, PrivacyMask[] previous, ClipTransform framing = null)
        {
            this.width = width; this.height = height; this.duration = duration;
            masks = previous.ToList();
            Width = 900; Height = 555; MinWidth = 640; MinHeight = 430;
            Title = UiText.Get("Privacy masks");
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "UiCanvas");
            var root = new DockPanel { Margin = new Thickness(14) };
            var title = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            title.Children.Add(new TextBlock { Text = Title, FontSize = 21, FontWeight = FontWeights.SemiBold });
            title.Children.Add(new TextBlock { Text = UiText.Get("Review the full time range. Blur and pixelation may leave details recognizable."), TextWrapping = TextWrapping.Wrap });
            DockPanel.SetDock(title, Dock.Top); root.Children.Add(title);
            var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            footer.Children.Add(new TextBlock { Text = UiText.Get("Preview time") });
            time.Maximum = duration;
            time.Value = duration / 2;
            footer.Children.Add(time); footer.Children.Add(status);
            var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            actions.Children.Add(apply = Make("Apply masks", () => { Result = masks.ToArray(); DialogResult = true; }));
            actions.Children.Add(new Button { Content = UiText.Get("Cancel"), IsCancel = true, Margin = new Thickness(4) });
            footer.Children.Add(actions);
            DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);

            var controls = new StackPanel { Width = 242, Margin = new Thickness(12, 0, 0, 0) };
            controls.Children.Add(list);
            var editing = new WrapPanel();
            editing.Children.Add(add = Make("Add mask", () =>
            {
                if (masks.Count >= PrivacyMask.Maximum) return;
                masks.Add(new PrivacyMask(.25, .25, .5, .25, 0, duration, "Solid", 16)); Rebuild(masks.Count - 1);
            }));
            editing.Children.Add(remove = Make("Remove", () =>
            {
                if (list.SelectedIndex < 0) return;
                int index = list.SelectedIndex; masks.RemoveAt(index); Rebuild(Math.Min(index, masks.Count - 1));
            }));
            editing.Children.Add(Make("Reset masks", () => { masks.Clear(); Rebuild(-1); }));
            controls.Children.Add(editing);
            var form = new Grid();
            form.ColumnDefinitions.Add(new ColumnDefinition());
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(94) });
            mode.ItemTemplate = new DataTemplate();
            var label = new FrameworkElementFactory(typeof(TextBlock));
            label.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding { Converter = new UiTextConverter() });
            mode.ItemTemplate.VisualTree = label;
            mode.ItemsSource = PrivacyMask.Modes;
            AddField(form, 0, "Mask mode", mode);
            string[] headings = { "Left (%)", "Top (%)", "Width (%)", "Height (%)", "From (s)", "To (s)", "Mask strength" };
            for (var i = 0; i < fields.Length; i++) AddField(form, i + 1, headings[i], fields[i]);
            controls.Children.Add(form);
            var scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = controls };
            DockPanel.SetDock(scroller, Dock.Right); root.Children.Add(scroller);

            var picture = new Grid { Width = width, Height = height, Background = Brushes.Black, ClipToBounds = true };
            var preview = new Image { Source = bitmap, Stretch = Stretch.Uniform };
            picture.Children.Add(preview);
            void UpdateFraming()
            {
                if (framing == null || framing.IsIdentity) return;
                var state = framing.Evaluate(time.Value);
                double w = Math.Ceiling(width * state.Zoom / 2) * 2, h = Math.Ceiling(height * state.Zoom / 2) * 2;
                double left = Math.Floor(Math.Max(0, Math.Min(w - width, w * state.X - width / 2d)));
                double top = Math.Floor(Math.Max(0, Math.Min(h - height, h * state.Y - height / 2d)));
                preview.RenderTransform = new MatrixTransform(w / width, 0, 0, h / height, -left, -top);
            }
            UpdateFraming();
            canvas = new Canvas { Background = Brushes.Transparent, ClipToBounds = true };
            picture.Children.Add(canvas);
            root.Children.Add(new Viewbox { Child = picture, Stretch = Stretch.Uniform });
            Content = root;
            NameScope.SetNameScope(this, new NameScope());
            RegisterName("addPrivacyMask", add);
            RegisterName("applyPrivacyMasks", apply);
            RegisterName("privacyMaskPreview", canvas);

            list.SelectionChanged += (s, e) => LoadSelection();
            foreach (var field in fields) field.TextChanged += (s, e) => CommitFields();
            mode.SelectionChanged += (s, e) => CommitFields();
            time.ValueChanged += (s, e) => { UpdateFraming(); Draw(); };
            canvas.MouseLeftButtonDown += StartDrag;
            canvas.MouseMove += MoveDrag;
            canvas.MouseLeftButtonUp += (s, e) => EndDrag();
            canvas.LostMouseCapture += (s, e) => { dragOrigin = null; dragMask = null; };
            Rebuild(masks.Count == 0 ? -1 : 0);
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

        private void Rebuild(int index)
        {
            updating = true;
            list.ItemsSource = masks.Select((mask, i) => (i + 1) + " · " + UiText.Get(mask.Mode) + " · " +
                VideoEffects.N(mask.Start) + "–" + VideoEffects.N(mask.End) + " s").ToArray();
            list.SelectedIndex = index; updating = false;
            LoadSelection();
        }

        private void LoadSelection()
        {
            if (updating) return;
            updating = true;
            int index = list.SelectedIndex;
            remove.IsEnabled = index >= 0;
            add.IsEnabled = masks.Count < PrivacyMask.Maximum;
            foreach (var field in fields) field.IsEnabled = index >= 0;
            mode.IsEnabled = index >= 0;
            if (index >= 0)
            {
                var m = masks[index];
                var values = new[] { m.X * 100, m.Y * 100, m.Width * 100, m.Height * 100, m.Start, m.End, m.Strength };
                for (int i = 0; i < fields.Length; i++) fields[i].Text = VideoEffects.N(values[i]);
                mode.SelectedItem = m.Mode;
            }
            else
            {
                foreach (var field in fields) field.Text = "";
                mode.SelectedIndex = -1;
            }
            updating = false;
            apply.IsEnabled = true;
            Draw();
        }

        private void CommitFields()
        {
            if (updating || list.SelectedIndex < 0) return;
            var numbers = new double[6];
            int strength;
            try
            {
                for (int i = 0; i < numbers.Length; i++)
                    if (!double.TryParse(fields[i].Text, NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]))
                        throw new InvalidDataException(UiText.Get("Use an in-bounds mask, a valid time range, and strength 1–40."));
                if (!int.TryParse(fields[6].Text, out strength) || numbers[5] > duration + .000001)
                    throw new InvalidDataException(UiText.Get("Use an in-bounds mask, a valid time range, and strength 1–40."));
                var changed = new PrivacyMask(numbers[0] / 100, numbers[1] / 100, numbers[2] / 100, numbers[3] / 100,
                    numbers[4], numbers[5], mode.SelectedItem as string, strength);
                changed.Validate();
                int index = list.SelectedIndex;
                masks[index] = changed;
                updating = true;
                list.ItemsSource = masks.Select((m, i) => (i + 1) + " · " + UiText.Get(m.Mode) + " · " + VideoEffects.N(m.Start) + "–" + VideoEffects.N(m.End) + " s").ToArray();
                list.SelectedIndex = index;
                updating = false;
                apply.IsEnabled = true;
                Draw();
            }
            catch (InvalidDataException ex) { apply.IsEnabled = false; status.Text = ex.Message; }
        }

        private void Draw()
        {
            canvas.Children.Clear();
            if (apply.IsEnabled) status.Text = VideoEffects.N(time.Value) + " / " + VideoEffects.N(duration) + " s · " +
                UiText.Get("Drag the selected mask to move it. Drag its lower-right corner to resize. Blur and pixelation are shown schematically.");
            for (int i = 0; i < masks.Count; i++)
            {
                var m = masks[i];
                bool selected = i == list.SelectedIndex;
                bool active = m.Start <= time.Value && time.Value < m.End;
                if (!selected && !active) continue;
                double x = Math.Floor(width * m.X), y = Math.Floor(height * m.Y);
                var rect = new Rectangle { Width = Math.Max(1, Math.Ceiling(width * Math.Min(1, m.X + m.Width)) - x),
                    Height = Math.Max(1, Math.Ceiling(height * Math.Min(1, m.Y + m.Height)) - y),
                    Stroke = selected ? Brushes.Cyan : Brushes.White, StrokeThickness = Math.Max(2, height / 180d),
                    Fill = !active ? Brushes.Transparent : m.Mode == "Solid" ? Brushes.Black : new SolidColorBrush(Color.FromArgb(150, 43, 48, 101)),
                    IsHitTestVisible = false };
                Canvas.SetLeft(rect, x); Canvas.SetTop(rect, y); canvas.Children.Add(rect);
                if (selected)
                {
                    double size = Math.Max(10, height / 45d);
                    var handle = new Rectangle { Fill = Brushes.Cyan, Width = size, Height = size, IsHitTestVisible = false };
                    Canvas.SetLeft(handle, x + rect.Width - size); Canvas.SetTop(handle, y + rect.Height - size);
                    canvas.Children.Add(handle);
                }
            }
        }

        private void StartDrag(object sender, MouseButtonEventArgs e)
        {
            var point = e.GetPosition(canvas);
            var p = new Point(point.X / width, point.Y / height);
            int i = list.SelectedIndex;
            if (i < 0 || !Inside(p, masks[i])) return;
            dragOrigin = p; dragMask = masks[i];
            resize = p.X > dragMask.X + dragMask.Width - Math.Max(10, height / 45d) / width &&
                p.Y > dragMask.Y + dragMask.Height - Math.Max(10, height / 45d) / height;
            canvas.CaptureMouse(); e.Handled = true;
        }

        private static bool Inside(Point p, PrivacyMask m)
        {
            return p.X >= m.X && p.X <= m.X + m.Width && p.Y >= m.Y && p.Y <= m.Y + m.Height;
        }

        private void MoveDrag(object sender, MouseEventArgs e)
        {
            if (!dragOrigin.HasValue || list.SelectedIndex < 0 || e.LeftButton != MouseButtonState.Pressed) return;
            var q = e.GetPosition(canvas);
            double dx = q.X / width - dragOrigin.Value.X, dy = q.Y / height - dragOrigin.Value.Y;
            var m = dragMask;
            double x = resize ? m.X : Math.Max(0, Math.Min(1 - m.Width, m.X + dx));
            double y = resize ? m.Y : Math.Max(0, Math.Min(1 - m.Height, m.Y + dy));
            double w = resize ? Math.Max(.005, Math.Min(1 - x, m.Width + dx)) : m.Width;
            double h = resize ? Math.Max(.005, Math.Min(1 - y, m.Height + dy)) : m.Height;
            masks[list.SelectedIndex] = new PrivacyMask(x, y, w, h, m.Start, m.End, m.Mode, m.Strength);
            LoadSelection();
        }

        private void EndDrag()
        {
            if (!dragOrigin.HasValue) return;
            dragOrigin = null; dragMask = null;
            canvas.ReleaseMouseCapture();
        }
    }
}
