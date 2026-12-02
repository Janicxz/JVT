using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;

namespace JVTWpf
{
    public partial class ExportNamingWindow : Window
    {
        private readonly IList<VideoClip> clips;
        private readonly string outputFolder;
        private readonly DateTime previewTime = DateTime.Now;
        internal ExportNaming Options { get; private set; }

        internal ExportNamingWindow(ExportNaming saved, IList<VideoClip> clips, string outputFolder)
        {
            InitializeComponent();
            this.clips = clips;
            this.outputFolder = outputFolder;
            automaticNames.IsChecked = saved != null && saved.Enabled;
            nameTemplate.Text = saved?.Template ?? ExportNaming.DefaultTemplate;
            nameLabel.Text = saved?.Label ?? "";
            automaticNames.Checked += (sender, args) => RefreshPreview();
            automaticNames.Unchecked += (sender, args) => RefreshPreview();
            nameTemplate.TextChanged += (sender, args) => RefreshPreview();
            nameLabel.TextChanged += (sender, args) => RefreshPreview();
            saveNamingButton.Click += (sender, args) =>
            {
                if (RefreshPreview()) DialogResult = true;
            };
            RefreshPreview();
        }

        private bool RefreshPreview()
        {
            Options = new ExportNaming { Enabled = automaticNames.IsChecked == true,
                Template = nameTemplate.Text, Label = nameLabel.Text };
            nameTemplate.IsEnabled = nameLabel.IsEnabled = Options.Enabled;
            bool validSettings = true;
            try
            {
                if (Options.Enabled)
                {
                    validSettings = false;
                    Options.Validate();
                    validSettings = true;
                }
                var plan = ExportPlan.Create(clips, Options, outputFolder, previewTime);
                var names = clips.Where(clip => clip.Encode).Select(clip => Path.GetFileName(plan.Clips[clip])).ToList();
                if (plan.Merged != null) names.Add("Merged: " + Path.GetFileName(plan.Merged));
                namePreviewList.ItemsSource = names;
                namePreviewStatus.Text = names.Count == 0 ? "Queue a clip to preview its name."
                    : Options.Enabled ? "Preview · Existing names get a number. Date and time use the local export time."
                    : "Preview · Uses the queue filenames. Replacing an existing file requires approval.";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
                ex is InvalidDataException)
            {
                namePreviewList.ItemsSource = null;
                namePreviewStatus.Text = ex.Message;
            }
            saveNamingButton.IsEnabled = validSettings;
            return validSettings;
        }
    }
}
