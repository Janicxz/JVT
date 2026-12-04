using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace JVTWpf
{
    internal static class FfmpegSetupSequence
    {
        internal enum Component { Playback, Encoder }

        internal sealed class Result
        {
            internal readonly List<Component> Completed = new List<Component>();
            internal readonly List<string> Backups = new List<string>();
            internal Component? StoppedAt;
            internal bool Cancelled;
            internal Exception Error;
        }

        private sealed class ForwardProgress<T> : IProgress<T>
        {
            private readonly Action<T> forward;
            internal ForwardProgress(Action<T> forward) { this.forward = forward; }
            public void Report(T value) => forward(value);
        }

        internal static async Task<Result> RunAsync(
            bool playback, bool encoder,
            Func<Component, IProgress<Tuple<string, int>>, CancellationToken, Task<string>> install,
            Action<Component, string, int, int> report, CancellationToken token)
        {
            var plan = new List<Component>();
            if (playback) plan.Add(Component.Playback);
            if (encoder) plan.Add(Component.Encoder);
            var result = new Result();
            for (int i = 0; i < plan.Count; i++)
            {
                var component = plan[i];
                int index = i;
                int overall(int percent) => (index * 100 + percent) * 99 / (plan.Count * 100);
                void update(string stage, int detail, int percent) => report(component, stage, detail, overall(percent));
                try
                {
                    token.ThrowIfCancellationRequested();
                    update("Starting download…", -1, 0);
                    var progress = new ForwardProgress<Tuple<string, int>>(value =>
                    {
                        int percent = value.Item2 >= 0 ? Math.Clamp(value.Item2, 0, 100) * 75 / 100 :
                            value.Item1.StartsWith("Verifying", StringComparison.Ordinal) ? 78 :
                            value.Item1.StartsWith("Extracting", StringComparison.Ordinal) ? 82 :
                            value.Item1.StartsWith("Testing", StringComparison.Ordinal) ? 89 : 95;
                        update(value.Item1, value.Item2, percent);
                    });
                    string backup = await install(component, progress, token).ConfigureAwait(false);
                    result.Completed.Add(component);
                    if (backup != null) result.Backups.Add(backup);
                    update("Component ready.", -1, 100);
                }
                catch (OperationCanceledException)
                {
                    result.StoppedAt = component;
                    result.Cancelled = true;
                    break;
                }
                catch (Exception ex) when (FfmpegDependencyInstaller.IsInstallError(ex))
                {
                    result.StoppedAt = component;
                    result.Error = ex;
                    break;
                }
            }
            return result;
        }
    }
}
