using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace JVTWpf
{
    internal sealed class QuickStartGuide : Window
    {
        internal QuickStartGuide(Action startTour)
        {
            Title = UiText.Get("Quick-start guide");
            Width = Math.Min(700, SystemParameters.WorkArea.Width);
            Height = Math.Min(650, SystemParameters.WorkArea.Height);
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "UiCanvas");
            SetResourceReference(ForegroundProperty, "UiText");
            var root = new DockPanel { Margin = new Thickness(18) };
            Content = root;
            var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 7, 0, 0) };
            DockPanel.SetDock(actions, Dock.Bottom);
            root.Children.Add(actions);
            actions.Children.Add(GuideButton("Start interactive tour", () => { Close(); startTour(); }));
            actions.Children.Add(GuideButton("Close", Close));
            var article = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
            root.Children.Add(new ScrollViewer { Content = article, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            article.Children.Add(Label("Make your first clip", 24, true));
            article.Children.Add(Label("This guide is available without an internet connection.", 13));
            foreach (var section in Sections())
            {
                article.Children.Add(Label(section.Key, 17, true));
                article.Children.Add(Label(section.Value, 13));
            }
        }

        private static IEnumerable<KeyValuePair<string, string>> Sections()
        {
            yield return Section("1. Check FFmpeg", "Open Help → Setup wizard or FFmpeg setup and repair. Playback uses a compatible shared runtime; exporting uses standalone FFmpeg and ffprobe from the same package. Inspect existing folders and recheck after changes. Restart JVT after replacing the playback DLLs.");
            yield return Section("2. Open a recording", "Drop a finished video onto the editor, or use File → Open recording. Choose Simple to keep the core controls in view. Load newest finds the latest finished recording in folders you approve in setup.");
            yield return Section("3. Mark and add a clip", "Play or scrub to the first frame you want. Choose Mark in, then scrub to the end and choose Mark out. Press Add clip to put that range in the queue. Space toggles playback when you are not typing.");
            yield return Section("4. Review and reorder", "Open Show queue. Select a row and use Move up or Move down. Enable Encode for individual exports or Merge to combine clips in queue order. You can rename and trim queued clips without changing the source file.");
            yield return Section("5. Add effects and preview", "Switch to Advanced and select a queued clip. Open the inspector from View, then choose Effects. Add and reorder filters, or bypass a filter without removing it. Render this frame checks an effects edit before you apply it; Rendered preview checks more of the clip.");
            yield return Section("6. Export and share", "Pick an export preset and use Quick export queue. If the queue is empty, marking a shorter range enables Export marked range without adding a clip. Check progress and find finished files in Advanced → Exports, or use Export queue and Export history from the menus.");
            yield return Section("If something does not work", "If the preview cannot open a recording, verify that it has finished writing and that the playback runtime supports its codec. If export fails, check the job details and run FFmpeg setup again. If Fast copy requires encoding, check whether you applied effects, crop or audio edits, or marked non-keyframe boundaries.");
        }

        private static KeyValuePair<string, string> Section(string title, string body) { return new KeyValuePair<string, string>(title, body); }

        private static TextBlock Label(string text, double size, bool bold = false)
        {
            return new TextBlock { Text = UiText.Get(text), FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, bold ? 9 : 0, 0, 5) };
        }

        internal static Button GuideButton(string caption, Action handler)
        {
            var button = new Button { Content = UiText.Get(caption), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 4) };
            button.Click += (sender, args) => handler();
            return button;
        }
    }
}
