using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace JVTWpf
{
    internal sealed class AudioRedactionWindow : Window
    {
        private readonly List<AudioRedaction> ranges;
        private readonly int stream;
        private readonly VideoClip clip;
        private readonly ListBox list = new ListBox { MinHeight = 120 };
        private readonly TextBox from = new TextBox { MinWidth = 88 };
        private readonly TextBox to = new TextBox { MinWidth = 88 };
        private readonly ComboBox mode = new ComboBox { MinWidth = 100 };
        private readonly TextBlock status = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 36 };
        internal List<AudioRedaction> Result { get; private set; }
        internal TimeSpan? PreviewPoint { get; private set; }

        internal AudioRedactionWindow(VideoClip clip, int stream, string name, IEnumerable<AudioRedaction> saved)
        {
            this.clip = clip;
            this.stream = stream;
            ranges = saved.ToList();
            Title = UiText.Format("Timed redactions: {0}", name);
            Width = 560; MinWidth = 470; MinHeight = 410; Height = 470;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            SetResourceReference(BackgroundProperty, "UiCanvas");
            SetResourceReference(ForegroundProperty, "UiText");
            var panel = new DockPanel { Margin = new Thickness(18), LastChildFill = true };
            Content = panel;
            var heading = new TextBlock
            {
                Text = UiText.Get("Enter seconds from the start of the trimmed clip, before speed changes. Use Preview audio or Rendered preview to check the redaction. Live playback is unchanged."),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
            };
            DockPanel.SetDock(heading, Dock.Top); panel.Children.Add(heading);
            AutomationProperties.SetName(list, UiText.Get("Timed redaction ranges"));
            var bottom = new StackPanel();
            DockPanel.SetDock(bottom, Dock.Bottom); panel.Children.Add(bottom);
            var fields = new WrapPanel { Margin = new Thickness(0, 12, 0, 5) };
            bottom.Children.Add(fields);
            void Field(string label, Control target)
            {
                var group = new StackPanel { Margin = new Thickness(0, 0, 9, 0) };
                group.Children.Add(new Label { Content = UiText.Get(label), Target = target, Padding = new Thickness(0, 0, 0, 5) });
                AutomationProperties.SetName(target, UiText.Get(label));
                group.Children.Add(target);
                fields.Children.Add(group);
            }
            mode.Items.Add(UiText.Get("Mute range"));
            mode.Items.Add(UiText.Get("Replace with bleep"));
            mode.SelectedIndex = 0;
            Field("Start (seconds)", from); Field("End (seconds)", to); Field("Redaction", mode);
            var edit = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) }; bottom.Children.Add(edit);
            void Button(Panel parent, string caption, Action run, bool cancel = false)
            {
                var button = new Button { Content = UiText.Get(caption), Margin = new Thickness(0, 0, 6, 3), IsCancel = cancel };
                if (run != null) button.Click += (sender, args) => run();
                parent.Children.Add(button);
            }
            Button(edit, "Add range", () => EditRange(false));
            Button(edit, "Update selected range", () => EditRange(true));
            Button(edit, "Remove selected range", () =>
            {
                if (list.SelectedItem is Row row) { ranges.Remove(row.Range); Refresh(); }
            });
            bottom.Children.Add(status);
            var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            bottom.Children.Add(actions);
            Button(actions, "Cancel", null, true);
            Button(actions, "Use ranges", () =>
            {
                Result = ranges.Count == 0 ? null : ranges.ToList();
                if (list.SelectedItem is Row selected)
                    PreviewPoint = TimeSpan.FromTicks(Math.Max(clip.Start.Ticks, Math.Min(selected.Range.From, clip.End.Ticks - 1) - TimeSpan.TicksPerSecond / 2));
                DialogResult = true;
            });
            list.SelectionChanged += (sender, args) =>
            {
                if (!(list.SelectedItem is Row row)) return;
                from.Text = Seconds(row.Range.From - clip.Start.Ticks);
                to.Text = Seconds(row.Range.To - clip.Start.Ticks);
                mode.SelectedIndex = row.Range.Bleep ? 1 : 0;
                status.Text = row.Range.To <= clip.Start.Ticks || row.Range.From >= clip.End.Ticks
                    ? UiText.Get("This range is outside the current trim and remains anchored to the source recording.") : "";
            };
            panel.Children.Add(list);
            Refresh();
        }

        private sealed class Row
        {
            internal AudioRedaction Range;
            internal string Caption;
            public override string ToString() => Caption;
        }

        private static string Seconds(long ticks) => (ticks / (double)TimeSpan.TicksPerSecond).ToString("0.#######", CultureInfo.CurrentCulture);

        private void Refresh(AudioRedaction select = null)
        {
            var visible = ranges.Where(r => r.Stream == stream).OrderBy(r => r.From).Select(r => new Row
            {
                Range = r,
                Caption = UiText.Format("{0}–{1} s · {2}", Seconds(r.From - clip.Start.Ticks),
                    Seconds(r.To - clip.Start.Ticks), UiText.Get(r.Bleep ? "Replace with bleep" : "Mute range"))
            }).ToArray();
            list.ItemsSource = visible;
            list.SelectedItem = visible.FirstOrDefault(r => r.Range == select) ?? visible.FirstOrDefault();
            status.Text = visible.Length == 0 ? UiText.Get("No timed redactions on this track.") : status.Text;
        }

        private void EditRange(bool replace)
        {
            var previous = replace ? (list.SelectedItem as Row)?.Range : null;
            if (replace && previous == null) return;
            if (!ReadTime(from.Text, out long a) || !ReadTime(to.Text, out long b) ||
                a < 0 || b <= a || b > clip.End.Ticks - clip.Start.Ticks)
            {
                status.Text = UiText.Get("Enter a start and end within the current clip, in seconds.");
                return;
            }
            var next = new AudioRedaction { Stream = stream, From = a + clip.Start.Ticks,
                To = b + clip.Start.Ticks, Bleep = mode.SelectedIndex == 1 };
            try { AudioRedaction.Validate(ranges.Where(r => r != previous).Append(next).ToArray()); }
            catch (InvalidDataException ex) { status.Text = ex.Message; return; }
            if (previous != null) ranges.Remove(previous);
            ranges.Add(next);
            Refresh(next);
        }

        private static bool ReadTime(string text, out long ticks)
        {
            ticks = 0;
            if ((!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double value) &&
                !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) ||
                !double.IsFinite(value) || value < 0 || value > 8640000) return false;
            ticks = (long)Math.Round(value * TimeSpan.TicksPerSecond, MidpointRounding.AwayFromZero);
            return true;
        }
    }
}
