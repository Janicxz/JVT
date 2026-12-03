using System;
using System.Windows;

namespace JVTWpf
{
    public partial class MainWindow
    {
        private QuickStartGuide quickStartGuide;
        private EditorTourWindow editorTour;

        private void ShowQuickStartGuide()
        {
            if (quickStartGuide != null) { quickStartGuide.Activate(); return; }
            quickStartGuide = new QuickStartGuide(ShowEditorTour) { Owner = this };
            quickStartGuide.Closed += (s, e) => quickStartGuide = null;
            quickStartGuide.Show();
        }

        private FrameworkElement TourManagerTarget(string name)
        {
            return managerWindow?.FindName(name) as FrameworkElement;
        }

        private void ShowEditorTour()
        {
            if (editorTour != null) { editorTour.Activate(); return; }
            var frames = new[]
            {
                new EditorTourStep("Check your setup", "If preview or export tools are missing, open Help → Setup wizard. You can skip recording discovery and still open a file by hand.",
                    "In the main window, open Help for setup and repair.", () => null),
                new EditorTourStep("Open a recording", "Drop a finished video on the editor, or choose Open recording from File. Opening a recording does not add it to the export queue.",
                    "Switch to the Editor tab or use File → Open recording.", () => emptyOpenVideo.IsVisible ? (FrameworkElement)emptyOpenVideo : fileMenu),
                new EditorTourStep("Pick the start", "Scrub to where your clip should start, then click Mark in. Pause first if you want to inspect a frame.",
                    "Use the Editor player. In a separate window, use the player controls under the video.", () => buttonClipStart),
                new EditorTourStep("Pick the end", "Scrub to the last part you want and click Mark out. The markers define the clip; playback will not change the original recording.",
                    "Return to the source preview to see Mark out.", () => buttonClipEnd),
                new EditorTourStep("Add the range", "Click Add clip to put the marked range into the queue. Then mark another clip if you like.",
                    "Return to the Editor to find Add clip. Open a recording first if it is unavailable.", () => buttonClipAdd),
                new EditorTourStep("Review and reorder", "Open the queue and select a clip. Move up and Move down change the sequence order; they do not reorder the source file.",
                    "Use Show queue in the Editor, or Queue/Encode to open the separate clip window.", () => TourManagerTarget("moveClipUpButton")),
                new EditorTourStep("Edit a clip’s effects", "Select a queued clip, open Effects, and add or reorder filters. Use Render this frame before applying.",
                    "In Simple, switch to Advanced and show the inspector from View. In separate windows, select a clip in the queue window.", () => TourManagerTarget("effectsClipButton")),
                new EditorTourStep("Render and find your output", "Choose an export preset, then click Quick export. With an empty queue, a shorter marked range can export on its own. Find finished files in Exports or Export history.",
                    "Use the Editor footer or open the separate queue window. The tour never starts an export for you.", () => TourManagerTarget("quickExportButton"))
            };
            var work = SystemParameters.WorkArea;
            editorTour = new EditorTourWindow(frames) { Owner = this,
                Left = Math.Max(work.Left, Math.Min(Left + ActualWidth - 428, work.Right - 428)),
                Top = Math.Max(work.Top, Math.Min(Top + 72, work.Bottom - 330)) };
            editorTour.Closed += (s, e) => editorTour = null;
            editorTour.Show();
        }
    }
}
