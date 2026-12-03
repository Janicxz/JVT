using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace JVTWpf
{
    public class VideoClip : INotifyPropertyChanged
    {
        private string _filePath;
        private string _outputName;
        private bool _encode;
        private bool _merge;
        private bool _multiTrackAudio;
        private bool _mergeAudioTracks;
        public bool HasAudio = false;
        private int _volume;
        private int _bitrate;
        private TimeSpan _start;
        private TimeSpan _end;
        private TimeSpan _length;
        private BitmapSource _thumbnail;
       // public BitmapSource ThumbnailStart;
        public BitmapSource thumbnail
        {
            get
            {
              //  if (_thumbnail == null)
              //      return ThumbnailStart;
              //  else
                    return _thumbnail;
            }
            set
            {
                _thumbnail = value;
                NotifyPropertyChanged("thumbnail");
            }
        }

        public int bitRate
        {
            get { return _bitrate; }
            set
            {
                EditSetting(_bitrate, value, "Change clip bitrate", next =>
                {
                    _bitrate = next;
                    NotifyPropertyChanged("bitRate");
                });
            }
        }
        public string filePath
        {
            get { return _filePath; }
            set
            {
                _filePath = value;
                NotifyPropertyChanged("filePath");
                NotifyPropertyChanged(nameof(StoryboardMissing));
            }
        }
        public string OutputName
        {
            get { return _outputName; }
            set
            {
                EditSetting(_outputName, value, "Rename clip", next =>
                {
                    _outputName = next;
                    NotifyPropertyChanged("OutputName");
                });
            }
        }
        public bool Merge
        {
            get { return _merge; }
            set
            {
                EditSetting(_merge, value, "Change merge setting", next =>
                {
                    _merge = next;
                    NotifyPropertyChanged("Merge");
                });
            }
        }
        public bool Encode
        {
            get { return _encode; }
            set
            {
                EditSetting(_encode, value, "Change encode setting", next =>
                {
                    _encode = next;
                    NotifyPropertyChanged("Encode");
                });
            }
        }
        public bool MultiTrackAudio
        {
            get { return _multiTrackAudio; }
            set
            {
                _multiTrackAudio = value;
                NotifyPropertyChanged("MultiTrackAudio");
            }
        }
        public bool MergeAudioTracks
        {
            get { return _mergeAudioTracks; }
            set
            {
                EditSetting(_mergeAudioTracks, value, "Change audio track setting", next =>
                {
                    _mergeAudioTracks = next;
                    NotifyPropertyChanged("MergeAudioTracks");
                });
            }
        }
        public int Volume
        {
            get { return _volume; }
            set
            {
                if (History != null && (value < 0 || value > 250))
                    throw new ArgumentOutOfRangeException(nameof(value), "Volume must be between 0 and 250.");
                EditSetting(_volume, value, "Change clip volume", next =>
                {
                    _volume = next;
                    NotifyPropertyChanged("Volume");
                });
            }
        }
        public TimeSpan Start
        {
            get { return _start; }
            set
            {
                if (History != null) EditRange(value, _end, thumbnail, null);
                else { _start = value; NotifyPropertyChanged("Start"); }
            }
        }
        public TimeSpan End
        {
            get { return _end; }
            set
            {
                if (History != null) EditRange(_start, value, thumbnail, null);
                else { _end = value; NotifyPropertyChanged("End"); }
            }
        }
        public TimeSpan Length
        {
            get { return _length; }
            set
            {
                _length = value;
                NotifyPropertyChanged("Length");
            }
        }

        private AudioMix customAudio;
        internal AudioMix CustomAudio
        {
            get { return customAudio; }
            set
            {
                value?.Validate();
                EditSetting(customAudio, value, "Change audio mix", next =>
                {
                    customAudio = next;
                    NotifyPropertyChanged(nameof(AudioMixSummary));
                });
            }
        }

        internal void ApplyMixAndLoudness(AudioMix nextMix, ClipLoudness nextLoudness)
        {
            nextMix?.Validate();
            nextLoudness?.Validate();
            var oldMix = customAudio;
            var oldLoudness = loudness;
            Action<AudioMix, ClipLoudness> set = (mix, gain) =>
            {
                customAudio = mix;
                SetLoudness(gain);
            };
            set(nextMix, nextLoudness);
            History?.Record("Change clip loudness", () => set(oldMix, oldLoudness), () => set(nextMix, nextLoudness));
        }

        public string AudioMixSummary
        {
            get { return customAudio == null ? "Legacy" : customAudio.Separate ? "Separate" : "Mixed"; }
        }

        private VideoCrop crop;
        internal VideoCrop Crop
        {
            get { return crop; }
            set
            {
                value?.Validate();
                EditSetting(crop, value, "Change crop", next =>
                {
                    crop = next;
                    NotifyPropertyChanged(nameof(CropSummary));
                });
            }
        }

        public string CropSummary { get { return crop == null ? "" : crop.OutputWidth + "×" + crop.OutputHeight; } }

        private VideoEffects effects;
        internal VideoEffects Effects
        {
            get { return effects; }
            set
            {
                value?.Validate();
                EditSetting(effects, value, "Change clip effects", next =>
                {
                    effects = next;
                    NotifyPropertyChanged(nameof(EffectsSummary));
                    NotifyPropertyChanged(nameof(StoryboardDuration));
                });
            }
        }

        public string StoryboardDuration
        {
            get
            {
                if (Start < TimeSpan.Zero || End <= Start) return "—";
                var span = End - Start;
                return SequencePreviewWindow.Clock(TimeSpan.FromTicks((long)Math.Min(long.MaxValue - 4096,
                    span.Ticks / (Effects?.Speed ?? 1))));
            }
        }

        public bool StoryboardMissing { get { return !System.IO.File.Exists(filePath); } }

        public string EffectsSummary { get { return effects == null ? "" : "Effects"; } }

        private ClipLoudness loudness;
        internal ClipLoudness Loudness
        {
            get { return loudness; }
            set
            {
                value?.Validate();
                EditSetting(loudness, value, "Change clip loudness", SetLoudness);
            }
        }

        internal void SetLoudness(ClipLoudness value)
        {
            loudness = value;
            NotifyPropertyChanged(nameof(AudioMixSummary));
        }

        internal ClipEditHistory History { get; set; }

        private void EditSetting<T>(T previous, T next, string name, Action<T> apply)
        {
            if (EqualityComparer<T>.Default.Equals(previous, next)) return;
            apply(next);
            History?.Record(name, () => apply(previous), () => apply(next));
        }

        internal bool EditRange(TimeSpan start, TimeSpan end, BitmapSource preview, ClipEditHistory draftHistory,
            Action<VideoClip> showDraft = null)
        {
            if (start < TimeSpan.Zero || end <= start)
                throw new ArgumentException("The clip end must be after its non-negative start.");
            if (_start == start && _end == end) return false;
            var oldStart = _start;
            var oldEnd = _end;
            var oldPreview = thumbnail;
            SetRange(start, end, preview);
            (History ?? draftHistory)?.Record("Trim clip", () =>
            {
                SetRange(oldStart, oldEnd, oldPreview);
                showDraft?.Invoke(this);
            }, () =>
            {
                SetRange(start, end, preview);
                showDraft?.Invoke(this);
            });
            return true;
        }

        internal void SetRange(TimeSpan start, TimeSpan end, BitmapSource preview)
        {
            _start = start;
            _end = end;
            _length = end - start;
            _thumbnail = preview;
            NotifyPropertyChanged(nameof(Start));
            NotifyPropertyChanged(nameof(End));
            NotifyPropertyChanged(nameof(Length));
            NotifyPropertyChanged(nameof(StoryboardDuration));
            NotifyPropertyChanged(nameof(thumbnail));
        }

        internal VideoClip CopyForEditingOrExport()
        {
            var copy = (VideoClip)MemberwiseClone();
            copy.History = null;
            copy.PropertyChanged = null;
            return copy;
        }

        public string inputFileCodec = "";

        public bool forceOverwrite = false;

        public event PropertyChangedEventHandler PropertyChanged;
        private void NotifyPropertyChanged([CallerMemberName] String propertyName = "")
        {
            forceOverwrite = true;
            if(PropertyChanged != null)
            {
                PropertyChanged(this, new PropertyChangedEventArgs(propertyName));
            }
        }
    }
}
