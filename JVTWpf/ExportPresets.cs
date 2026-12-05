using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace JVTWpf
{
    [DataContract]
    internal sealed class ExportPreset
    {
        [DataMember] public string Name { get; set; }
        [DataMember] public int Width { get; set; }
        [DataMember] public int Height { get; set; }
        [DataMember] public int Fps { get; set; }
        [DataMember] public int Bitrate { get; set; }
        [DataMember] public int LimitMiB { get; set; }
        [DataMember] public string Codec { get; set; }
        [DataMember] public bool Fast { get; set; }

        [DataMember(EmitDefaultValue = false)] public int? Quality { get; set; }

        internal bool IsDiscord => Name == "Discord Free" || Name == "Discord Nitro Basic" || Name == "Discord Nitro";
        internal bool UsesShareableMp4 => IsDiscord && Codec == "H.264";
        private int DiscordDefaultLimit => Name == "Discord Free" ? 19 : Name == "Discord Nitro Basic" ? 47 : 953;
        internal bool HasDiscordCompatibilityWarning => IsDiscord &&
            (Codec != "H.264" || LimitMiB == 0 || LimitMiB > DiscordDefaultLimit);

        internal string DiscordCompatibilityWarning(bool separateTracks, bool webm = false)
        {
            if (!IsDiscord) return "";
            var warnings = new List<string>();
            if (webm) warnings.Add(UiText.Get("WebM may not play inline in Discord or other chat apps and does not use this preset’s size cap."));
            else
            {
                AddDiscordMp4Warnings(warnings);
            }
            if (separateTracks)
                warnings.Add(UiText.Get("Chat apps may play only one audio track. Select Mix in Audio mixer if all tracks should be heard."));
            return string.Join(" ", warnings);
        }

        private void AddDiscordMp4Warnings(List<string> warnings)
        {
            if (Codec != "H.264")
                warnings.Add(UiText.Format("{0} MP4 may not play inline in Discord or other chat apps.", Codec));
            if (Fast && LimitMiB == 0)
                warnings.Add(UiText.Get("Fast copy keeps the source format and may not play inline."));
            if (LimitMiB == 0)
                warnings.Add(UiText.Get("No size cap is set for this Discord preset."));
            else if (LimitMiB > DiscordDefaultLimit)
                warnings.Add(UiText.Get("This size cap is higher than the Discord preset default."));
        }

        internal ExportPreset Snapshot() { return (ExportPreset)MemberwiseClone(); }

        internal void Validate()
        {
            if (string.IsNullOrWhiteSpace(Name) || Width < 2 || Height < 2 ||
                Width > 8192 || Height > 8192 || Width % 2 != 0 || Height % 2 != 0 ||
                Fps < 1 || Fps > 240 || Bitrate < 16 || Bitrate > 250000 ||
                LimitMiB < 0 || LimitMiB > 102400 ||
                (Codec != "H.264" && Codec != "HEVC" && Codec != "AV1"))
                throw new InvalidDataException(UiText.Get("Use even dimensions from 2 to 8192, 1–240 FPS, 16–250000 kb/s, and a size limit of 0–102400 MiB."));
            if (Quality.HasValue && (Quality.Value < 1 || Quality.Value > 51))
                throw new InvalidDataException(UiText.Get("Quality must be a whole number from 1 to 51."));
            if (Fast && Codec != "H.264")
                throw new InvalidDataException(UiText.Get("Fast stream copy currently supports H.264. Choose H.264 or turn Fast off."));
        }

        internal string Describe(string encoder)
        {
            string encode = string.Format(CultureInfo.InvariantCulture, "{0} × {1} · {2} FPS · {3} · {4}{5} · {6}",
                Width, Height, Fps, Quality.HasValue && LimitMiB == 0 ? UiText.Get("Quality target") + " " + Quality.Value
                    : Bitrate.ToString("N0", CultureInfo.InvariantCulture) + " kb/s", Codec, string.IsNullOrEmpty(encoder) ? "" : " / " + encoder,
                LimitMiB == 0 ? UiText.Get("No size cap") : UiText.Format("{0} MiB per output", LimitMiB));
            return Fast && LimitMiB == 0 ? UiText.Get("Fast: keep source settings when compatible. Accurate fallback: ") + encode
                : UiText.Get("Accurate: ") + encode + (Fast ? UiText.Get(" (cap requires encoding)") : "");
        }
    }

    [DataContract]
    internal sealed class ExportPresets
    {
        [DataMember] public int Version { get; set; }
        [DataMember] public string Active { get; set; }
        [DataMember] public List<ExportPreset> Items { get; set; }
        [DataMember(EmitDefaultValue = false)] public string PreferredH264Encoder { get; set; }
        [DataMember(EmitDefaultValue = false)] public string PreferredHevcEncoder { get; set; }
        [DataMember(EmitDefaultValue = false)] public string PreferredAv1Encoder { get; set; }
        internal string PreferredEncoder(string codec)
        {
            return codec == "AV1" ? PreferredAv1Encoder : codec == "HEVC" ? PreferredHevcEncoder : PreferredH264Encoder;
        }
        internal void PreferEncoder(string codec, string value)
        {
            if (codec == "AV1") PreferredAv1Encoder = value;
            else if (codec == "HEVC") PreferredHevcEncoder = value;
            else PreferredH264Encoder = value;
        }

        [DataMember(EmitDefaultValue = false)] public bool? RetryH264OnCpu { get; set; }
        [DataMember(EmitDefaultValue = false)] public ExportNaming Naming { get; set; }

        internal static string DefaultPath
        {
            get { return Path.Combine(AppPaths.Settings, "export-presets.json"); }
        }

        internal static ExportPresets Defaults()
        {
            return new ExportPresets { Version = 1, Active = "High quality", Items = new List<ExportPreset>
            {
                new ExportPreset { Name = "Fast / lossless", Width = 1920, Height = 1080, Fps = 60, Bitrate = 12000, Codec = "H.264", Fast = true },
                // Conservative integer MiB equivalents of Discord's published 20 MB, 50 MB and 1 GB.
                new ExportPreset { Name = "Discord Free", Width = 1280, Height = 720, Fps = 30, Bitrate = 4500, LimitMiB = 19, Codec = "H.264" },
                new ExportPreset { Name = "Discord Nitro Basic", Width = 1920, Height = 1080, Fps = 60, Bitrate = 8500, LimitMiB = 47, Codec = "H.264" },
                new ExportPreset { Name = "Discord Nitro", Width = 1920, Height = 1080, Fps = 60, Bitrate = 16000, LimitMiB = 953, Codec = "H.264" },
                new ExportPreset { Name = "High quality", Width = 1920, Height = 1080, Fps = 60, Bitrate = 12000, Codec = "H.264" },
                new ExportPreset { Name = "Custom", Width = 1920, Height = 1080, Fps = 60, Bitrate = 12000, Codec = "H.264" }
            }};
        }

        private void Validate()
        {
            if (Version != 1 || Items == null || Items.Count != 6 ||
                !Items.Select(item => item == null ? "" : item.Name).SequenceEqual(Defaults().Items.Select(item => item.Name)) ||
                !Items.Any(item => item.Name == Active))
                throw new InvalidDataException("The saved export presets are invalid.");
            foreach (var item in Items) item.Validate();
            if (Naming?.Enabled == true) Naming.Validate();
            foreach (var codec in new[] { "H.264", "HEVC", "AV1" })
            {
                var preferred = PreferredEncoder(codec);
                if (preferred != null && !H264EncoderProbe.Encoders(codec).Contains(preferred))
                    throw new InvalidDataException(UiText.Get("The saved codec encoder preference is invalid."));
            }
        }

        internal static ExportPresets Load(string path, out string warning)
        {
            warning = "";
            if (!File.Exists(path)) return Defaults();
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    if (stream.Length > 65536) throw new InvalidDataException("The preset file is too large.");
                    var result = (ExportPresets)new DataContractJsonSerializer(typeof(ExportPresets)).ReadObject(stream);
                    if (result == null) throw new InvalidDataException("The preset file is empty.");
                    result.Validate();
                    return result;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is SerializationException || ex is System.Xml.XmlException)
            {
                warning = UiText.Get("Saved presets could not be loaded. Defaults are shown. ") + ex.Message;
                return Defaults();
            }
        }

        internal void Save(string path)
        {
            Validate();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = File.Create(temporary))
                    new DataContractJsonSerializer(typeof(ExportPresets)).WriteObject(stream, this);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
