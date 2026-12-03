using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;

namespace JVTWpf
{
    public partial class ExportQueueWindow : Window
    {
        private readonly ExportQueue queue;
        private Window dockedOwner;
        internal FrameworkElement TakeContentForDock(Window owner)
        {
            dockedOwner = owner;
            var view = (FrameworkElement)Content;
            Content = null;
            return view;
        }
        private ExportJob selected;

        internal ExportQueueWindow(ExportQueue queue)
        {
            InitializeComponent();
            this.queue = queue;
            jobRows.ItemsSource = queue.Jobs;
            jobRows.SelectionChanged += (sender, args) => Select(jobRows.SelectedItem as ExportJob);
            cancelJob.Click += (sender, args) => { if (selected != null) queue.Cancel(selected); };
            retryJob.Click += (sender, args) =>
            {
                if (selected == null) return;
                try
                {
                    var retry = queue.Retry(selected);
                    if (retry == null) return;
                    jobRows.SelectedItem = retry;
                    jobRows.ScrollIntoView(retry);
                    // The queue displays failures. Observe exception even without an export caller.
                    retry.Completion.Task.ContinueWith(task => GC.KeepAlive(task.Exception),
                        System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException ||
                    ex is ArgumentException || ex is InvalidOperationException || ex is UnauthorizedAccessException)
                { jobDetails.Text = UiText.Get(ex.Message); }
            };
            jobOutputs.Click += (sender, args) =>
            {
                if (selected == null || selected.Outputs.Count == 0) return;
                new ExportResultsWindow(selected.Outputs.ToArray()) { Owner = dockedOwner ?? this }.ShowDialog();
            };
            Closed += (sender, args) => Select(null);
            if (queue.Jobs.Count > 0) jobRows.SelectedIndex = queue.Jobs.Count - 1;
            Refresh(null, null);
        }

        private void Select(ExportJob job)
        {
            if (selected != null) selected.PropertyChanged -= Refresh;
            selected = job;
            if (selected != null) selected.PropertyChanged += Refresh;
            Refresh(null, null);
        }

        private void Refresh(object sender, PropertyChangedEventArgs args)
        {
            cancelJob.IsEnabled = selected?.CanCancel == true;
            retryJob.IsEnabled = selected?.CanRetry == true;
            jobOutputs.IsEnabled = selected != null && selected.Outputs.Count > 0;
            jobDetails.Text = UiText.Get(selected?.Details ?? "No export selected.");
            jobBar.Value = selected?.Fraction ?? 0;
        }
    }
}
