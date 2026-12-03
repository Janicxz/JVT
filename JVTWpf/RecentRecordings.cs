using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace JVTWpf
{
    [DataContract]
    internal sealed class RecordingFolders
    {
        [DataMember] public List<string> Paths { get; set; }
        [DataMember] public bool LoadOnStartup { get; set; }
        internal static string DefaultPath
        {
            get { return Path.Combine(AppPaths.Settings, "recording-folders.json"); }
        }

        internal static RecordingFolders Load(string file)
        {
            try
            {
                if (File.Exists(file) && new FileInfo(file).Length <= 65536)
                {
                    using (var stream = File.OpenRead(file))
                    {
                        var settings = (RecordingFolders)new DataContractJsonSerializer(typeof(RecordingFolders)).ReadObject(stream);
                        if (settings != null && settings.Paths != null)
                        {
                            settings.Paths = settings.Paths.Where(path => !string.IsNullOrWhiteSpace(path) && Path.IsPathRooted(path))
                                .Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList();
                            return settings;
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SerializationException || ex is System.Xml.XmlException || ex is ArgumentException) { }
            return new RecordingFolders { Paths = new List<string>() };
        }

        internal void Save(string file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = File.Create(temp))
                    new DataContractJsonSerializer(typeof(RecordingFolders)).WriteObject(stream, this);
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    internal sealed class RecordingItem : INotifyPropertyChanged
    {
        internal RecordingItem(FileInfo file)
        {
            Path = file.FullName;
            Name = file.Name;
            ModifiedUtc = file.LastWriteTimeUtc;
            Bytes = file.Length;
        }
        public string Path { get; private set; }
        public string Name { get; private set; }
        public DateTime ModifiedUtc { get; private set; }
        public string Recorded { get { return ModifiedUtc.ToLocalTime().ToString("MMM d, yyyy  HH:mm"); } }
        public long Bytes { get; private set; }
        public string Length { get; private set; } = "…";
        public BitmapSource Thumbnail { get; private set; }
        internal bool MetadataRequested { get; set; }
        public event PropertyChangedEventHandler PropertyChanged = delegate { };

        internal void SetDetails(RecordingDetails details)
        {
            Thumbnail = details.Thumbnail;
            Length = details.Duration > TimeSpan.Zero
                ? ((int)details.Duration.TotalHours > 0 ? details.Duration.ToString(@"h\:mm\:ss") : details.Duration.ToString(@"m\:ss"))
                : "—";
            PropertyChanged(this, new PropertyChangedEventArgs("Thumbnail"));
            PropertyChanged(this, new PropertyChangedEventArgs("Length"));
        }
    }

    internal sealed class RecordingDetails
    {
        public TimeSpan Duration { get; set; }
        public bool HasAudio { get; set; }
        public BitmapSource Thumbnail { get; set; }
    }

    internal static class RecentRecordings
    {
        private static readonly HashSet<string> Extensions = new HashSet<string>(
            new[] { ".mp4", ".mkv", ".mov", ".webm", ".avi", ".m4v", ".ts" }, StringComparer.OrdinalIgnoreCase);
        private static readonly SemaphoreSlim MetadataSlots = new SemaphoreSlim(2);
        internal const int SettleMilliseconds = 2400;

        internal static bool Supported(string path)
        {
            return !string.IsNullOrWhiteSpace(path) && Extensions.Contains(Path.GetExtension(path));
        }

        internal static bool Ready(string path)
        {
            try
            {
                if (!Supported(path)) return false;
                var file = new FileInfo(path);
                if (!file.Exists || file.Length == 0 || DateTime.UtcNow - file.LastWriteTimeUtc < TimeSpan.FromMilliseconds(SettleMilliseconds))
                    return false;
                using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
                    return stream.Length == file.Length;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) { return false; }
        }

        internal static List<RecordingItem> Scan(IEnumerable<string> roots)
        {
            var results = new Dictionary<string, RecordingItem>(StringComparer.OrdinalIgnoreCase);
            var pending = new Queue<Tuple<string, int>>(roots.Select(path => Tuple.Create(path, 0)));
            int folders = 0, entries = 0;
            while (pending.Count > 0 && folders++ < 250 && entries < 8000)
            {
                var next = pending.Dequeue();
                try
                {
                    foreach (string file in Directory.EnumerateFiles(next.Item1))
                    {
                        if (++entries > 8000) break;
                        if (!Supported(file) || results.ContainsKey(file)) continue;
                        try
                        {
                            var info = new FileInfo(file);
                            if (info.Exists && info.Length > 0)
                                results.Add(file, new RecordingItem(info));
                        }
                        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
                    }
                    if (next.Item2 < 5)
                        foreach (var sub in Directory.EnumerateDirectories(next.Item1).Take(250))
                            if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) == 0)
                                pending.Enqueue(Tuple.Create(sub, next.Item2 + 1));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) { }
            }
            return results.Values.OrderByDescending(item => item.ModifiedUtc)
                .ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
                .Where(item => Ready(item.Path)).Take(80).ToList();
        }

        internal static async Task<RecordingDetails> DetailsAsync(string path, bool thumbnail, CancellationToken token)
        {
            await MetadataSlots.WaitAsync(token).ConfigureAwait(false);
            try
            {
                return await Task.Run(() => ReadDetails(path, thumbnail, token), token).ConfigureAwait(false);
            }
            finally { MetadataSlots.Release(); }
        }

        private static RecordingDetails ReadDetails(string path, bool thumbnail, CancellationToken token)
        {
            var result = new RecordingDetails();
            if (!Ready(path)) return result;
            try
            {
                string ffmpeg = FFmpegRuntime.GetEncoderPath();
                string probe = Path.Combine(Path.GetDirectoryName(ffmpeg), "ffprobe.exe");
                if (File.Exists(probe))
                {
                    byte[] data = Run(probe, "-v error -show_entries stream=codec_type:format=duration -of default=nw=1 " +
                        Quote(path), 8192, token);
                    foreach (var line in Encoding.UTF8.GetString(data).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        double seconds;
                        if (line == "codec_type=audio") result.HasAudio = true;
                        if (line.StartsWith("duration=", StringComparison.Ordinal) &&
                            double.TryParse(line.Substring(9), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) &&
                            seconds > 0 && seconds < TimeSpan.MaxValue.TotalSeconds)
                            result.Duration = TimeSpan.FromSeconds(seconds);
                    }
                }
                if (thumbnail)
                {
                    byte[] data = Run(ffmpeg, "-nostdin -v error -ss 0 -i " + Quote(path) +
                        " -map 0:v:0 -frames:v 1 -vf scale=160:90:force_original_aspect_ratio=decrease,pad=160:90:(ow-iw)/2:(oh-ih)/2 -threads 1 -c:v png -f image2pipe pipe:1",
                        256 * 1024, token);
                    if (data.Length > 0)
                    {
                        using (var stream = new MemoryStream(data))
                        {
                            var bitmap = new BitmapImage();
                            bitmap.BeginInit();
                            bitmap.CacheOption = BitmapCacheOption.OnLoad;
                            bitmap.StreamSource = stream;
                            bitmap.EndInit();
                            bitmap.Freeze();
                            result.Thumbnail = bitmap;
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is Win32Exception ||
                ex is InvalidOperationException || ex is FormatException || ex is NotSupportedException) { }
            return result;
        }

        internal static byte[] Run(string program, string args, int limit, CancellationToken token, string workingDirectory = null, int timeoutMilliseconds = 6000)
        {
            token.ThrowIfCancellationRequested();
            using (var process = Process.Start(new ProcessStartInfo
            {
                FileName = program, Arguments = args, CreateNoWindow = true, UseShellExecute = false,
                WorkingDirectory = workingDirectory ?? "",
                RedirectStandardOutput = true, RedirectStandardError = true
            }))
            using (var output = new MemoryStream())
            {
                var read = Drain(process.StandardOutput.BaseStream, output, limit);
                var error = process.StandardError.ReadToEndAsync();
                using (token.Register(() => { try { process.Kill(); } catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception) { } }))
                {
                    if (!process.WaitForExit(timeoutMilliseconds))
                    {
                        try { process.Kill(); } catch (InvalidOperationException) { }
                        return new byte[0];
                    }
                    token.ThrowIfCancellationRequested();
                    read.GetAwaiter().GetResult();
                    error.GetAwaiter().GetResult();
                    return process.ExitCode == 0 ? output.ToArray() : new byte[0];
                }
            }
        }

        private static async Task Drain(Stream source, Stream destination, int limit)
        {
            var buffer = new byte[8192];
            int count;
            while ((count = await source.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
                if (destination.Length + count <= limit) destination.Write(buffer, 0, count);
        }

        internal static VideoClip BuildClip(string path, RecordingDetails details, IEnumerable<string> queued)
        {
            if (details.Duration <= TimeSpan.Zero)
                throw new InvalidOperationException("Couldn't read the recording duration. Put ffprobe.exe beside ffmpeg.exe, or open the recording and mark a clip in the player.");
            string stem = Path.GetFileNameWithoutExtension(path);
            string name = stem + ".mp4";
            int suffix = 2;
            var used = new HashSet<string>(queued, StringComparer.OrdinalIgnoreCase);
            while (used.Contains(name) || File.Exists(Path.Combine(AppPaths.Output, name)))
                name = stem + " (" + suffix++ + ").mp4";
            return new VideoClip { filePath = path, OutputName = name, Start = TimeSpan.Zero,
                End = details.Duration, Length = details.Duration, HasAudio = details.HasAudio,
                Encode = true, Volume = 100, thumbnail = details.Thumbnail, forceOverwrite = false };
        }

        private static string Quote(string value) { return "\"" + value + "\""; }
    }
}
