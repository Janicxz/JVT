using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace JVTWpf
{
    internal sealed class ShortcutWindow : Window
    {
        private readonly ShortcutMap draft;
        private readonly TextBox search;
        private readonly ListView rows;
        private readonly TextBox capture;
        private readonly TextBlock message;
        private readonly Button save;
        private readonly string preferencePath;
        private bool capturing;
        private bool rebuilding;

        internal ShortcutWindow(ShortcutMap current, string preferencePath)
        {
            draft = current.Copy();
            this.preferencePath = preferencePath;
            Title = UiText.Get("Keyboard shortcuts");
            Width = 690;
            Height = Math.Min(650, SystemParameters.WorkArea.Height);
            MinWidth = 480;
            MinHeight = 370;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "UiCanvas");
            SetResourceReference(ForegroundProperty, "UiText");
            var panel = new DockPanel { Margin = new Thickness(20) };
            var header = new StackPanel();
            header.Children.Add(new TextBlock { Text = Title, FontSize = 23, FontWeight = FontWeights.SemiBold });
            var profiles = new ComboBox
            {
                ItemsSource = ShortcutMap.Profiles.Select(profile => new ComboBoxItem
                { Content = ShortcutMap.ProfileName(profile), Tag = profile }).ToArray(),
                SelectedIndex = Array.IndexOf(ShortcutMap.Profiles, draft.Profile),
                HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 210, Margin = new Thickness(0, 0, 0, 4)
            };
            System.Windows.Automation.AutomationProperties.SetName(profiles, UiText.Get("Shortcut profile"));
            System.Windows.Automation.AutomationProperties.SetAutomationId(profiles, "shortcutProfile");
            header.Children.Add(new TextBlock { Text = UiText.Get("Shortcut profile"), Margin = new Thickness(0, 9, 0, 4) });
            header.Children.Add(profiles);
            header.Children.Add(new TextBlock
            {
                Text = UiText.Get("Preview the bindings below. The profile only changes when you save; each profile keeps its own edits."),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 3)
            });
            header.Children.Add(new TextBlock { Text = UiText.Get("Search commands"), Margin = new Thickness(0, 9, 0, 4) });
            search = new TextBox { Margin = new Thickness(0, 0, 0, 8) };
            System.Windows.Automation.AutomationProperties.SetName(search, UiText.Get("Search commands"));
            header.Children.Add(search);
            DockPanel.SetDock(header, Dock.Top);
            panel.Children.Add(header);

            var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            footer.Children.Add(new TextBlock { Text = UiText.Get("Select a command, then capture a new shortcut. Changing it replaces all previous bindings for that command."),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 5) });
            capture = new TextBox { IsReadOnly = true, MinHeight = 26, Margin = new Thickness(0, 0, 0, 6), IsTabStop = false };
            System.Windows.Automation.AutomationProperties.SetName(capture, UiText.Get("Shortcut capture"));
            footer.Children.Add(capture);
            message = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
            message.SetResourceReference(TextBlock.ForegroundProperty, "UiMuted");
            footer.Children.Add(message);
            var actions = new WrapPanel();
            actions.Children.Add(MakeButton("Capture shortcut", BeginCapture));
            actions.Children.Add(MakeButton("Clear shortcut", () => EditSelected(draft.Clear)));
            actions.Children.Add(MakeButton("Reset selected", () => EditSelected(draft.Reset)));
            actions.Children.Add(MakeButton("Reset this profile", () =>
            {
                var selection = SelectedCommand;
                draft.ResetProfile();
                Refresh(selection);
            }));
            actions.Children.Add(MakeButton("Cancel", Close));
            save = MakeButton("Save", Save);
            save.SetResourceReference(StyleProperty, "UiPrimaryButton");
            actions.Children.Add(save);
            footer.Children.Add(actions);
            DockPanel.SetDock(footer, Dock.Bottom);
            panel.Children.Add(footer);

            rows = new ListView { SelectionMode = SelectionMode.Single };
            var view = new GridView();
            view.Columns.Add(Column("Action", "Action", 215));
            view.Columns.Add(Column("Current shortcut", "Shortcut", 210));
            view.Columns.Add(Column("Status", "Status", 193));
            rows.View = view;
            panel.Children.Add(rows);
            Content = panel;

            profiles.SelectionChanged += (sender, args) =>
            {
                if (profiles.SelectedItem is ComboBoxItem item && item.Tag is ShortcutProfile profile)
                {
                    draft.SelectProfile(profile);
                    Refresh(SelectedCommand);
                }
            };
            search.TextChanged += (sender, args) => Refresh(SelectedCommand);
            rows.SelectionChanged += (sender, args) => { if (!rebuilding) ShowSelection(); };
            capture.PreviewKeyDown += OnCaptureKey;
            capture.LostKeyboardFocus += (sender, args) => { capturing = false; ShowSelection(); };
            Refresh(EditorCommand.MarkIn);
        }

        private sealed class Row
        {
            internal EditorCommand Command;
            public string Action { get; set; }
            public string Shortcut { get; set; }
            public string Status { get; set; }
        }

        private static GridViewColumn Column(string header, string binding, double width)
        {
            return new GridViewColumn { Header = UiText.Get(header), Width = width, DisplayMemberBinding = new Binding(binding) };
        }

        private static Button MakeButton(string caption, Action handler)
        {
            var button = new Button { Content = UiText.Get(caption), Margin = new Thickness(0, 0, 6, 4) };
            button.Click += (sender, args) => handler();
            return button;
        }

        private EditorCommand SelectedCommand { get { return (rows.SelectedItem as Row)?.Command ?? EditorCommand.None; } }

        private void Refresh(EditorCommand selection)
        {
            capturing = false;
            string filter = search.Text.Trim();
            var items = ShortcutMap.Commands.Select(command =>
            {
                string keys = draft.Describe(command);
                return new Row { Command = command, Action = ShortcutMap.Name(command),
                    Shortcut = keys.Length == 0 ? UiText.Get("Unassigned") : keys,
                    Status = draft.Problem(command) ?? UiText.Get("Ready") };
            }).Where(row => row.Action.IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                           row.Shortcut.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
            rebuilding = true;
            rows.ItemsSource = items;
            rows.SelectedItem = items.FirstOrDefault(row => row.Command == selection) ?? items.FirstOrDefault();
            rebuilding = false;
            ShowSelection();
            var invalid = draft.InvalidProfile;
            save.IsEnabled = !invalid.HasValue;
            message.Text = invalid.HasValue
                ? UiText.Format("Resolve shortcut conflicts in {0} before saving.", ShortcutMap.ProfileName(invalid.Value))
                : "";
        }

        private void EditSelected(Action<EditorCommand> action)
        {
            var selected = SelectedCommand;
            if (selected == EditorCommand.None) return;
            action(selected);
            Refresh(selected);
        }

        private void ShowSelection()
        {
            if (capturing) return;
            var selected = SelectedCommand;
            capture.Text = selected == EditorCommand.None ? "" : draft.Label(selected);
        }

        private void BeginCapture()
        {
            if (SelectedCommand == EditorCommand.None) return;
            capture.Focus();
            capturing = capture.IsKeyboardFocused;
            if (capturing) capture.Text = UiText.Get("Press the shortcut now (Esc cancels)");
        }

        private void OnCaptureKey(object sender, KeyEventArgs e)
        {
            if (!capturing) return;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            e.Handled = true;
            if (key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftAlt || key == Key.RightAlt ||
                key == Key.LeftShift || key == Key.RightShift || key == Key.LWin || key == Key.RWin) return;
            if (key != Key.Escape)
                EditSelected(command => draft.Replace(command, key, Keyboard.Modifiers));
            capturing = false;
            ShowSelection();
            rows.Focus();
        }

        private void Save()
        {
            try
            {
                draft.Save(preferencePath);
                ShortcutMap.Apply(draft);
                DialogResult = true;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            { message.Text = UiText.Get("Could not save keyboard shortcuts.") + " " + ex.Message; }
        }
    }
}
