using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace JVTWpf
{
    public partial class AnimationWindow : Window
    {
        private readonly bool hasWebP;
        private readonly VideoClip clip;
        internal AnimationOptions Result { get; private set; }

        internal AnimationWindow(VideoClip clip, bool hasWebP)
        {
            InitializeComponent();
            this.clip = clip;
            this.hasWebP = hasWebP;
            animSource.Text = clip.OutputName;
            animFormat.SelectedIndex = 0;
            foreach (var box in new[] { animSeconds, animWidth, animHeight, animFps, animQuality, animCap })
                box.TextChanged += (s, e) => Refresh();
            animFormat.SelectionChanged += (s, e) => Refresh();
            animLoop.Checked += (s, e) => Refresh();
            animLoop.Unchecked += (s, e) => Refresh();
            animQueue.Click += (s, e) => { if (Result != null) DialogResult = true; };
            Refresh();
        }

        private static int Read(TextBox box)
        {
            int value;
            if (int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) return value;
            throw new InvalidDataException(UiText.Get("Enter whole numbers for dimensions, FPS, quality and the size cap."));
        }

        private void Refresh()
        {
            try
            {
                double seconds;
                if (!double.TryParse(animSeconds.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds))
                    throw new InvalidDataException(UiText.Get("Enter the duration in seconds."));
                var result = new AnimationOptions { WebP = animFormat.SelectedIndex == 1, Seconds = seconds,
                    Width = Read(animWidth), Height = Read(animHeight), Fps = Read(animFps),
                    Quality = Read(animQuality), LimitMiB = Read(animCap), Loop = animLoop.IsChecked == true };
                result.Validate(clip);
                if (result.WebP && !hasWebP)
                    throw new InvalidDataException(UiText.Get("The selected FFmpeg build has no animated WebP encoder (libwebp_anim)."));
                Result = result;
                animQueue.IsEnabled = true;
                animEstimate.Text = result.Format + " · " + result.Width + " × " + result.Height + " · " +
                    result.Fps + " FPS · " + VideoEffects.N(result.Duration(clip)) + " s";
                animStatus.Text = (result.Loop ? UiText.Get("Loops forever. ") : UiText.Get("Plays once. ")) +
                    UiText.Get("No audio. ") + (result.LimitMiB == 0 ? UiText.Get("Exact size is shown after export.")
                    : UiText.Get("JVT may lower resolution or quality to fit. Oversized files are not saved."));
            }
            catch (InvalidDataException ex)
            {
                Result = null;
                animQueue.IsEnabled = false;
                animEstimate.Text = UiText.Get("Check animation settings");
                animStatus.Text = UiText.Get(ex.Message);
            }
        }
    }
}
