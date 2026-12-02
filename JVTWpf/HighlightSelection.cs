using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace JVTWpf
{
    internal static class HighlightSelection
    {
        internal static readonly int[] Lengths = { 15, 30, 60 };
        private static readonly double[] Speeds = { 0.5, 0.75, 1, 1.25, 1.5, 2 };
        private static string PreferencePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JVT", "highlight-length.txt"); }
        }

        internal static int LoadLength()
        {
            try
            {
                int value;
                if (File.Exists(PreferencePath) && new FileInfo(PreferencePath).Length <= 16 &&
                    int.TryParse(File.ReadAllText(PreferencePath), out value) && Array.IndexOf(Lengths, value) >= 0)
                    return value;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return 30;
        }

        internal static void SaveLength(int seconds)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PreferencePath));
                File.WriteAllText(PreferencePath, seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        internal static bool TryRange(TimeSpan duration, TimeSpan position, int seconds, out TimeSpan start, out TimeSpan end)
        {
            start = end = TimeSpan.Zero;
            if (duration <= TimeSpan.Zero || position <= TimeSpan.Zero || Array.IndexOf(Lengths, seconds) < 0)
                return false;
            end = position > duration ? duration : position;
            var span = TimeSpan.FromSeconds(seconds);
            start = end > span ? end - span : TimeSpan.Zero;
            return end > start;
        }

        internal static TimeSpan Clamp(TimeSpan position, TimeSpan duration)
        {
            if (position < TimeSpan.Zero || duration <= TimeSpan.Zero) return TimeSpan.Zero;
            return position > duration ? duration : position;
        }

        internal static double NextSpeed(double speed, int direction)
        {
            if (double.IsNaN(speed) || double.IsInfinity(speed)) return 1;
            if (direction > 0) foreach (var value in Speeds) if (value > speed + 0.0001) return value;
            if (direction < 0) for (int i = Speeds.Length - 1; i >= 0; i--) if (Speeds[i] < speed - 0.0001) return Speeds[i];
            return direction > 0 ? Speeds[Speeds.Length - 1] : direction < 0 ? Speeds[0] : 1;
        }

        internal static bool IsTextOrPicker(DependencyObject source)
        {
            for (var item = source; item != null; item = item is Visual ? VisualTreeHelper.GetParent(item) : LogicalTreeHelper.GetParent(item))
                if (item is TextBoxBase || item is PasswordBox || item is ComboBox || item is MenuItem)
                    return true;
            return false;
        }
    }
}
