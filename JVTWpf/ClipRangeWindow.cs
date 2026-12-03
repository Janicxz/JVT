using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace JVTWpf
{
    internal sealed class ClipRangeWindow : Window
    {
        private readonly VideoClip clip;
        private readonly TimeSpan? playhead;
        private readonly TextBox from = new TextBox(), to = new TextBox();
        private readonly TextBlock preview = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 9, 0, 6) };
        private readonly Button remove, split;
        private readonly Grid rangeBar = new Grid { Height = 14, Margin = new Thickness(0, 5, 0, 2) };
        internal string Operation { get; private set; }
        internal TimeSpan From { get; private set; }
        internal TimeSpan To { get; private set; }

        internal ClipRangeWindow(VideoClip clip, TimeSpan? playhead)
        {
            this.clip = clip;
            this.playhead = playhead;
            Title = UiText.Get("Quick clip editing");
            SizeToContent = SizeToContent.Height;
            Width = 530;
            MinWidth = 350;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "UiCanvas");
            SetResourceReference(ForegroundProperty, "UiText");
            NameScope.SetNameScope(this, new NameScope());
            var main = new StackPanel { Margin = new Thickness(18) };
            main.Children.Add(new TextBlock { Text = Title, FontSize = 21, FontWeight = FontWeights.SemiBold });
            main.Children.Add(new TextBlock { Text = clip.OutputName, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) });
            main.Children.Add(new TextBlock { Text = UiText.Format("Source bounds: {0}–{1} s", Seconds(clip.Start), Seconds(clip.End)), TextWrapping = TextWrapping.Wrap });
            main.Children.Add(new TextBlock { Text = playhead.HasValue ? UiText.Format("Playhead: {0} s", Seconds(playhead.Value)) :
                UiText.Get("Return to source preview and load this clip to split at the playhead."),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6) });
            var fields = new WrapPanel();
            var initial = ClipRangeEditing.CanSplit(clip, playhead) ? playhead.Value : clip.Start;
            AddField(fields, from, "removeFrom", "Remove from (s)", initial);
            AddField(fields, to, "removeTo", "Remove to (s)", initial);
            main.Children.Add(fields);
            main.Children.Add(rangeBar);
            main.Children.Add(preview);
            var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            split = AddAction(actions, "splitAtPlayhead", "Split at playhead", "split");
            remove = AddAction(actions, "removeMarkedRange", "Remove range & close gap", "remove");
            AddAction(actions, "duplicateSelectedClip", "Duplicate clip", "duplicate");
            var close = new Button { Content = UiText.Get("Cancel"), IsCancel = true, Padding = new Thickness(10, 4, 10, 4) };
            actions.Children.Add(close);
            main.Children.Add(actions);
            main.Children.Add(new TextBlock { Text = UiText.Get("These edits affect the clip queue, never the source file. Each action can be undone."),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 9, 0, 0) });
            Content = main;
            from.TextChanged += (sender, args) => Refresh();
            to.TextChanged += (sender, args) => Refresh();
            Refresh();
        }

        private void AddField(Panel fields, TextBox input, string name, string label, TimeSpan value)
        {
            var entry = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            entry.Children.Add(new TextBlock { Text = UiText.Get(label) });
            input.Text = Seconds(value);
            input.MinWidth = 115;
            input.Name = name;
            RegisterName(name, input);
            AutomationProperties.SetName(input, UiText.Get(label));
            entry.Children.Add(input);
            fields.Children.Add(entry);
        }

        private Button AddAction(Panel actions, string name, string label, string operation)
        {
            var button = new Button { Name = name, Content = UiText.Get(label), Margin = new Thickness(0, 0, 6, 4),
                Padding = new Thickness(10, 4, 10, 4) };
            RegisterName(name, button);
            button.Click += (sender, args) =>
            {
                if (operation == "remove" && !remove.IsEnabled || operation == "split" && !split.IsEnabled) return;
                Operation = operation;
                DialogResult = true;
            };
            actions.Children.Add(button);
            return button;
        }

        private string Seconds(TimeSpan value)
        {
            return value.TotalSeconds.ToString("0.#######", CultureInfo.GetCultureInfo(UiText.Language));
        }

        private static bool TrySeconds(string text, out TimeSpan result)
        {
            result = TimeSpan.Zero;
            decimal seconds;
            var styles = NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite |
                NumberStyles.AllowTrailingWhite | NumberStyles.AllowLeadingSign;
            if (!(decimal.TryParse(text, styles, CultureInfo.GetCultureInfo(UiText.Language), out seconds) ||
                  decimal.TryParse(text, styles, CultureInfo.InvariantCulture, out seconds)) ||
                seconds < 0 || seconds >= (decimal)long.MaxValue / TimeSpan.TicksPerSecond) return false;
            result = TimeSpan.FromTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond));
            return true;
        }

        private void Refresh()
        {
            TimeSpan start, end;
            split.IsEnabled = ClipRangeEditing.CanSplit(clip, playhead);
            end = TimeSpan.Zero;
            remove.IsEnabled = TrySeconds(from.Text, out start) && TrySeconds(to.Text, out end) &&
                ClipRangeEditing.CanRemove(clip, start, end);
            rangeBar.Children.Clear();
            rangeBar.ColumnDefinitions.Clear();
            if (remove.IsEnabled)
            {
                From = start; To = end;
                AddRangeSegment(start - clip.Start, false);
                AddRangeSegment(end - start, true);
                AddRangeSegment(clip.End - end, false);
                double speed = clip.Effects?.Speed ?? 1;
                double kept = ((clip.End - clip.Start) - (end - start)).TotalSeconds / speed;
                preview.Text = UiText.Format("Marked range: {0}–{1} s · Resulting playback: {2:0.###} s",
                    Seconds(start), Seconds(end), kept);
            }
            else
            {
                AddRangeSegment(clip.End - clip.Start, false);
                preview.Text = UiText.Get("Enter a non-empty range inside the source bounds.");
            }
        }

        private void AddRangeSegment(TimeSpan span, bool removed)
        {
            if (span <= TimeSpan.Zero) return;
            int column = rangeBar.ColumnDefinitions.Count;
            rangeBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(span.Ticks, GridUnitType.Star) });
            var segment = new Border { CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 2, 0),
                ToolTip = UiText.Get(removed ? "Remove" : "Keep") };
            segment.SetResourceReference(Border.BackgroundProperty, removed ? "UiAccent" : "UiBorder");
            Grid.SetColumn(segment, column);
            rangeBar.Children.Add(segment);
        }
    }
}
