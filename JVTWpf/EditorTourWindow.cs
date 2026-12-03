using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace JVTWpf
{
    internal sealed class EditorTourStep
    {
        internal readonly string Title, Text, Fallback;
        internal readonly Func<FrameworkElement> Target;
        internal EditorTourStep(string title, string text, string fallback, Func<FrameworkElement> target)
        { Title = title; Text = text; Fallback = fallback; Target = target; }
    }

    internal sealed class EditorTourWindow : Window
    {
        private readonly EditorTourStep[] steps;
        private readonly TextBlock counter, heading, body, fallback;
        private readonly Button back, next;
        private readonly DispatcherTimer tracker = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        private AdornerLayer layer;
        private TourOutline outline;
        private FrameworkElement highlighted;
        private int index;
        internal FrameworkElement HighlightedControl { get { return highlighted; } }

        internal EditorTourWindow(EditorTourStep[] steps)
        {
            if (steps == null || steps.Length == 0) throw new ArgumentException("Tour requires steps.");
            this.steps = steps;
            Title = UiText.Get("Interactive tour");
            Width = Math.Min(418, SystemParameters.WorkArea.Width);
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.Manual;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            SetResourceReference(BackgroundProperty, "UiCanvas");
            SetResourceReference(ForegroundProperty, "UiText");
            NameScope.SetNameScope(this, new NameScope());
            var root = new StackPanel { Margin = new Thickness(16) };
            Content = root;
            counter = AddText(root, "tourCounter", 12, false);
            heading = AddText(root, "tourHeading", 20, true);
            body = AddText(root, "tourBody", 14, false);
            fallback = AddText(root, "tourFallback", 12, false);
            fallback.SetResourceReference(TextBlock.ForegroundProperty, "UiMuted");
            var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            root.Children.Add(actions);
            back = AddButton(actions, "Back", "tourBack", () => Move(index - 1));
            next = AddButton(actions, "Next", "tourNext", () => { if (index == steps.Length - 1) Close(); else Move(index + 1); });
            AddButton(actions, "Restart tour", "tourRestart", () => Move(0));
            AddButton(actions, "Skip tour", "tourSkip", Close);
            tracker.Tick += (s, e) => UpdateHighlight();
            Loaded += (s, e) => { Move(0); tracker.Start(); next.Focus(); };
            Closed += (s, e) => { tracker.Stop(); ClearHighlight(); };
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { e.Handled = true; Close(); }
                else if (e.Key == Key.Left && back.IsEnabled) { e.Handled = true; Move(index - 1); }
                else if (e.Key == Key.Right && index < steps.Length - 1) { e.Handled = true; Move(index + 1); }
                else if (e.Key == Key.Home) { e.Handled = true; Move(0); }
            };
        }

        private TextBlock AddText(Panel root, string name, double size, bool bold)
        {
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = size,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, 0, 0, 6) };
            RegisterName(name, text);
            root.Children.Add(text);
            return text;
        }

        private Button AddButton(Panel panel, string caption, string name, Action handler)
        {
            var button = QuickStartGuide.GuideButton(caption, handler);
            RegisterName(name, button);
            System.Windows.Automation.AutomationProperties.SetAutomationId(button, name);
            panel.Children.Add(button);
            return button;
        }

        private void Move(int step)
        {
            index = Math.Max(0, Math.Min(steps.Length - 1, step));
            counter.Text = UiText.Format("Step {0} of {1} · ←/→ to navigate", index + 1, steps.Length);
            heading.Text = UiText.Get(steps[index].Title);
            body.Text = UiText.Get(steps[index].Text);
            back.IsEnabled = index > 0;
            next.Content = UiText.Get(index == steps.Length - 1 ? "Finish" : "Next");
            ClearHighlight();
            UpdateHighlight();
        }

        private void UpdateHighlight()
        {
            var step = steps[index];
            var target = step.Target?.Invoke();
            if (target == null || !target.IsVisible || target.ActualWidth <= 0 || target.ActualHeight <= 0)
            {
                ClearHighlight();
                fallback.Text = UiText.Get(step.Fallback);
                return;
            }
            if (ReferenceEquals(target, highlighted)) return;
            ClearHighlight();
            layer = AdornerLayer.GetAdornerLayer(target);
            if (layer == null) { fallback.Text = UiText.Get(step.Fallback); return; }
            highlighted = target;
            outline = new TourOutline(target);
            layer.Add(outline);
            fallback.Text = UiText.Get("The highlighted control is in the editor.");
        }

        private void ClearHighlight()
        {
            if (layer != null && outline != null) layer.Remove(outline);
            layer = null;
            outline = null;
            highlighted = null;
        }

        private sealed class TourOutline : Adorner
        {
            private static readonly Brush Blue = new SolidColorBrush(Color.FromRgb(25, 82, 214));
            internal TourOutline(UIElement target) : base(target) { IsHitTestVisible = false; }
            protected override void OnRender(DrawingContext dc)
            {
                var size = AdornedElement.RenderSize;
                if (size.Width < 4 || size.Height < 4) return;
                dc.DrawRoundedRectangle(null, new Pen(Brushes.White, 5), new Rect(1, 1, size.Width - 2, size.Height - 2), 5, 5);
                dc.DrawRoundedRectangle(null, new Pen(Blue, 2.5), new Rect(1, 1, size.Width - 2, size.Height - 2), 5, 5);
            }
        }
    }
}
