using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;

namespace JVTWpf
{
    internal enum EditorCommand
    {
        None, Undo, Redo, LoadNewest, QuickExport, MarkHighlight, ExportHighlight, MarkIn, MarkOut,
        AddClip, TogglePlayback, StepBack, StepForward, JumpIn, JumpOut, SeekBackward, SeekForward,
        JumpStart, JumpEnd, Faster, Slower, NormalSpeed
    }

    internal sealed class ShortcutGesture
    {
        internal readonly Key Key;
        internal readonly ModifierKeys Modifiers;

        internal ShortcutGesture(Key key, ModifierKeys modifiers)
        {
            Key = key;
            Modifiers = modifiers;
        }

        internal bool Matches(Key key, ModifierKeys modifiers) { return Key == key && Modifiers == modifiers; }

        internal string Caption
        {
            get
            {
                string key;
                if (Key >= Key.D0 && Key <= Key.D9) key = ((int)Key - (int)Key.D0).ToString();
                else if (Key >= Key.NumPad0 && Key <= Key.NumPad9) key = "Num " + ((int)Key - (int)Key.NumPad0);
                else switch (Key)
                {
                    case Key.Left: key = "←"; break;
                    case Key.Right: key = "→"; break;
                    case Key.Up: key = "↑"; break;
                    case Key.Down: key = "↓"; break;
                    case Key.Subtract: key = "Num −"; break;
                    case Key.Add: key = "Num +"; break;
                    case Key.OemPlus: key = "+"; break;
                    case Key.OemMinus: key = "−"; break;
                    case Key.Space: key = UiText.Get("Space"); break;
                    case Key.Enter: key = "Enter"; break;
                    default: key = Key.ToString(); break;
                }
                return ((Modifiers & ModifierKeys.Control) != 0 ? "Ctrl+" : "")
                    + ((Modifiers & ModifierKeys.Alt) != 0 ? "Alt+" : "")
                    + ((Modifiers & ModifierKeys.Shift) != 0 ? "Shift+" : "") + key;
            }
        }
    }

    internal enum ShortcutProfile { Jvt, Premiere }

    internal sealed class ShortcutMap
    {
        private const string LegacyHeader = "JVT-shortcuts-1";
        private const string Header = "JVT-shortcuts-2";
        internal static readonly ShortcutProfile[] Profiles = { ShortcutProfile.Jvt, ShortcutProfile.Premiere };
        internal static readonly EditorCommand[] Commands = Enum.GetValues(typeof(EditorCommand))
            .Cast<EditorCommand>().Where(command => command != EditorCommand.None).ToArray();
        private static readonly Dictionary<EditorCommand, ShortcutGesture[]> Original = Defaults();
        internal static event Action Changed = delegate { };
        internal static ShortcutMap Current { get; private set; } = Load(PreferencePath);
        internal static string PreferencePath { get { return Path.Combine(AppPaths.Settings, "shortcuts.txt"); } }

        private readonly Dictionary<ShortcutProfile, Dictionary<EditorCommand, ShortcutGesture[]>> maps;
        private Dictionary<EditorCommand, ShortcutGesture[]> Map { get { return maps[Profile]; } }
        internal ShortcutProfile Profile { get; private set; }

        private ShortcutMap(Dictionary<ShortcutProfile, Dictionary<EditorCommand, ShortcutGesture[]>> maps,
            ShortcutProfile profile = ShortcutProfile.Jvt)
        { this.maps = maps; Profile = profile; }

        internal static string ProfileName(ShortcutProfile profile)
        { return UiText.Get(profile == ShortcutProfile.Jvt ? "JVT" : "Premiere-style"); }

        internal void SelectProfile(ShortcutProfile profile)
        {
            if (!maps.ContainsKey(profile)) throw new ArgumentOutOfRangeException(nameof(profile));
            Profile = profile;
        }

        internal void ResetProfile() { maps[Profile] = ProfileDefaults(Profile); }

        private static Dictionary<EditorCommand, ShortcutGesture[]> ProfileDefaults(ShortcutProfile profile)
        {
            var defaults = Defaults();
            if (profile == ShortcutProfile.Premiere)
            {
                defaults[EditorCommand.MarkIn] = new[] { G(Key.I) };
                defaults[EditorCommand.MarkOut] = new[] { G(Key.O) };
                defaults[EditorCommand.JumpIn] = new[] { G(Key.I, ModifierKeys.Shift) };
                defaults[EditorCommand.JumpOut] = new[] { G(Key.O, ModifierKeys.Shift) };
                defaults[EditorCommand.Redo] = new[] { G(Key.Z, ModifierKeys.Control | ModifierKeys.Shift) };
            }
            return defaults;
        }

        private static ShortcutGesture G(Key key, ModifierKeys modifiers = ModifierKeys.None)
        { return new ShortcutGesture(key, modifiers); }

        private static Dictionary<EditorCommand, ShortcutGesture[]> Defaults()
        {
            const ModifierKeys ctrl = ModifierKeys.Control, shift = ModifierKeys.Shift, alt = ModifierKeys.Alt;
            return new Dictionary<EditorCommand, ShortcutGesture[]>
            {
                { EditorCommand.Undo, new[] { G(Key.Z, ctrl) } },
                { EditorCommand.Redo, new[] { G(Key.Y, ctrl), G(Key.Z, ctrl | shift) } },
                { EditorCommand.LoadNewest, new[] { G(Key.R, ctrl) } },
                { EditorCommand.QuickExport, new[] { G(Key.Enter, ctrl) } },
                { EditorCommand.MarkHighlight, new[] { G(Key.H, alt) } },
                { EditorCommand.ExportHighlight, new[] { G(Key.Enter, ctrl | shift) } },
                { EditorCommand.MarkIn, new[] { G(Key.I), G(Key.Left, ctrl) } },
                { EditorCommand.MarkOut, new[] { G(Key.O), G(Key.Right, ctrl) } },
                { EditorCommand.AddClip, new[] { G(Key.X) } },
                { EditorCommand.TogglePlayback, new[] { G(Key.Space) } },
                { EditorCommand.StepBack, new[] { G(Key.Left) } },
                { EditorCommand.StepForward, new[] { G(Key.Right) } },
                { EditorCommand.JumpIn, new[] { G(Key.Left, shift) } },
                { EditorCommand.JumpOut, new[] { G(Key.Right, shift) } },
                { EditorCommand.SeekBackward, new[] { G(Key.Down) } },
                { EditorCommand.SeekForward, new[] { G(Key.Up) } },
                { EditorCommand.JumpStart, new[] { G(Key.Home) } },
                { EditorCommand.JumpEnd, new[] { G(Key.End) } },
                { EditorCommand.Faster, new[] { G(Key.Add), G(Key.Add, shift), G(Key.OemPlus), G(Key.OemPlus, shift) } },
                { EditorCommand.Slower, new[] { G(Key.Subtract), G(Key.OemMinus) } },
                { EditorCommand.NormalSpeed, new[] { G(Key.D0), G(Key.NumPad0) } }
            };
        }

        internal static string Name(EditorCommand command)
        {
            string label;
            switch (command)
            {
                case EditorCommand.LoadNewest: label = "Load newest recording"; break;
                case EditorCommand.QuickExport: label = "Quick export"; break;
                case EditorCommand.MarkHighlight: label = "Mark last highlight"; break;
                case EditorCommand.ExportHighlight: label = "Export last highlight"; break;
                case EditorCommand.MarkIn: label = "Mark in"; break;
                case EditorCommand.MarkOut: label = "Mark out"; break;
                case EditorCommand.AddClip: label = "Add clip"; break;
                case EditorCommand.TogglePlayback: label = "Play or pause"; break;
                case EditorCommand.StepBack: label = "Previous frame"; break;
                case EditorCommand.StepForward: label = "Next frame"; break;
                case EditorCommand.JumpIn: label = "Jump to marked start"; break;
                case EditorCommand.JumpOut: label = "Jump to marked end"; break;
                case EditorCommand.SeekBackward: label = "Seek one second back"; break;
                case EditorCommand.SeekForward: label = "Seek one second forward"; break;
                case EditorCommand.JumpStart: label = "Jump to recording start"; break;
                case EditorCommand.JumpEnd: label = "Jump to recording end"; break;
                case EditorCommand.Faster: label = "Increase playback speed"; break;
                case EditorCommand.Slower: label = "Decrease playback speed"; break;
                case EditorCommand.NormalSpeed: label = "Reset playback speed"; break;
                default: label = command.ToString(); break;
            }
            return UiText.Get(label);
        }

        internal static ShortcutMap DefaultMap() { return new ShortcutMap(Profiles.ToDictionary(profile => profile, ProfileDefaults)); }

        internal ShortcutMap Copy()
        {
            // Gestures are immutable; edits replace arrays rather than modifying them.
            return new ShortcutMap(maps.ToDictionary(entry => entry.Key,
                entry => entry.Value.ToDictionary(binding => binding.Key, binding => binding.Value)), Profile);
        }
        internal string Describe(EditorCommand command) { return string.Join(" / ", Map[command].Select(g => g.Caption)); }
        internal string Label(EditorCommand command)
        {
            string shortcuts = Describe(command);
            return shortcuts.Length == 0 ? Name(command) : Name(command) + " (" + shortcuts + ")";
        }

        internal string PrimaryLabel(EditorCommand command)
        {
            var first = Map[command].FirstOrDefault();
            return first == null ? Name(command) : Name(command) + " (" + first.Caption + ")";
        }

        internal EditorCommand Find(Key key, ModifierKeys modifiers, DependencyObject focused = null, DependencyObject source = null)
        {
            if (HighlightSelection.IsTextOrPicker(focused) || HighlightSelection.IsTextOrPicker(source)) return EditorCommand.None;
            foreach (var command in Commands)
                if (Map[command].Any(gesture => gesture.Matches(key, modifiers))) return command;
            return EditorCommand.None;
        }

        internal EditorCommand Find(KeyEventArgs e)
        {
            return Find(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers,
                Keyboard.FocusedElement as DependencyObject, e.OriginalSource as DependencyObject);
        }

        internal void Replace(EditorCommand command, Key key, ModifierKeys modifiers)
        { Map[command] = new[] { G(key, modifiers) }; }

        internal void Clear(EditorCommand command) { Map[command] = new ShortcutGesture[0]; }
        internal void Reset(EditorCommand command) { Map[command] = ProfileDefaults(Profile)[command]; }

        internal string Problem(EditorCommand command)
        {
            return Problem(Map, command);
        }

        private static string Problem(Dictionary<EditorCommand, ShortcutGesture[]> bindings, EditorCommand command)
        {
            var gestures = bindings[command];
            foreach (var gesture in gestures)
            {
                if (!Allowed(command, gesture)) return UiText.Get("Reserved or unsupported shortcut");
                foreach (var other in Commands)
                    if (command != other && bindings[other].Any(g => g.Matches(gesture.Key, gesture.Modifiers)))
                        return UiText.Format("Conflicts with {0}", Name(other));
            }
            return null;
        }

        private static bool Allowed(EditorCommand command, ShortcutGesture gesture)
        {
            Key key = gesture.Key;
            ModifierKeys modifiers = gesture.Modifiers;
            const ModifierKeys allowedModifiers = ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift;
            if (Original[command].Any(g => g.Matches(key, modifiers))) return true;
            if ((modifiers & ~allowedModifiers) != 0 || (modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) ==
                (ModifierKeys.Control | ModifierKeys.Alt)) return false; // AltGr must remain available for entering text.
            if ((modifiers & ModifierKeys.Alt) != 0 && (key == Key.F4 || key == Key.Space ||
                key == Key.F || key == Key.H || key == Key.N || key == Key.V || key == Key.S || key == Key.A || key == Key.F10)) return false;
            if (key == Key.F10 || ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0 && key >= Key.F1 && key <= Key.F12))
                return false;
            bool letter = key >= Key.A && key <= Key.Z;
            bool digit = (key >= Key.D0 && key <= Key.D9) || (key >= Key.NumPad0 && key <= Key.NumPad9);
            bool navigation = key == Key.Left || key == Key.Right || key == Key.Up || key == Key.Down ||
                key == Key.Home || key == Key.End || key == Key.Space;
            bool punctuation = key == Key.Add || key == Key.Subtract || key == Key.OemPlus || key == Key.OemMinus;
            return letter || digit || navigation || punctuation || (key >= Key.F1 && key <= Key.F12) ||
                key == Key.Enter && modifiers != ModifierKeys.None;
        }

        internal ShortcutProfile? InvalidProfile
        {
            get
            {
                foreach (var profile in Profiles)
                    if (Commands.Any(command => Problem(maps[profile], command) != null)) return profile;
                return null;
            }
        }

        internal bool IsValid { get { return !InvalidProfile.HasValue; } }

        internal void Save(string path)
        {
            if (!IsValid) throw new InvalidDataException(UiText.Get("Resolve shortcut conflicts before saving."));
            string destination = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            string temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var lines = new List<string> { Header, "Profile=" + Profile };
                foreach (var profile in Profiles)
                {
                    lines.Add("[" + profile + "]");
                    foreach (var command in Commands)
                        lines.Add(command + "=" + string.Join(";", maps[profile][command]
                            .Select(gesture => (int)gesture.Modifiers + ":" + gesture.Key)));
                }
                File.WriteAllLines(temp, lines);
                if (File.Exists(destination)) File.Replace(temp, destination, null);
                else File.Move(temp, destination);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal static ShortcutMap Load(string path)
        {
            var result = DefaultMap();
            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length > 8192) return result;
                var lines = File.ReadAllLines(path);
                if (lines.Length == Commands.Length + 1 && lines[0] == LegacyHeader)
                {
                    if (!ReadBindings(lines.Skip(1), result.maps[ShortcutProfile.Jvt])) return DefaultMap();
                }
                else
                {
                    const string selectedPrefix = "Profile=";
                    if (lines.Length != 2 + Profiles.Length * (1 + Commands.Length) || lines[0] != Header ||
                        !lines[1].StartsWith(selectedPrefix, StringComparison.Ordinal)) return DefaultMap();
                    string selected = lines[1].Substring(selectedPrefix.Length);
                    if (!Profiles.Any(profile => selected == profile.ToString())) return DefaultMap();
                    result.SelectProfile((ShortcutProfile)Enum.Parse(typeof(ShortcutProfile), selected));
                    int offset = 2;
                    foreach (var profile in Profiles)
                    {
                        if (lines[offset++] != "[" + profile + "]" ||
                            !ReadBindings(lines.Skip(offset).Take(Commands.Length), result.maps[profile])) return DefaultMap();
                        offset += Commands.Length;
                    }
                }
                return result.IsValid ? result : DefaultMap();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return DefaultMap(); }
        }

        private static bool ReadBindings(IEnumerable<string> lines, Dictionary<EditorCommand, ShortcutGesture[]> bindings)
        {
            var seen = new HashSet<EditorCommand>();
            foreach (var line in lines)
            {
                var pair = line.Split('=');
                EditorCommand command;
                if (pair.Length != 2 || !Enum.TryParse(pair[0], out command) || !Commands.Contains(command) || !seen.Add(command))
                    return false;
                var gestures = new List<ShortcutGesture>();
                foreach (var value in pair[1].Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = value.Split(':');
                    int modifiers;
                    Key key;
                    if (parts.Length != 2 || !int.TryParse(parts[0], out modifiers) || !Enum.TryParse(parts[1], out key) ||
                        !Enum.IsDefined(typeof(Key), key) || gestures.Count >= 4 || gestures.Any(g => g.Matches(key, (ModifierKeys)modifiers)))
                        return false;
                    gestures.Add(G(key, (ModifierKeys)modifiers));
                }
                bindings[command] = gestures.ToArray();
            }
            return seen.Count == Commands.Length;
        }

        internal static void Apply(ShortcutMap shortcuts)
        {
            if (!shortcuts.IsValid) throw new InvalidDataException(UiText.Get("Resolve shortcut conflicts before saving."));
            Current = shortcuts.Copy();
            Changed();
        }
    }
}
