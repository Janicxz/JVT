"""Research-only H.264 smart-cut feasibility harness. No changes to JVT's export path."""
import argparse
import json
import re
import shutil
import subprocess
import tempfile
import time
from fractions import Fraction
from pathlib import Path


FPS = 25
GOP = 50
START = 13
END = 287  # End is exclusive.
TIMESCALE = 90000
SIGNATURE_FIELDS = (
    "codec_name", "codec_tag_string", "profile", "level", "width", "height",
    "pix_fmt", "r_frame_rate", "time_base", "color_range", "color_space",
    "color_transfer", "color_primaries", "field_order", "extradata_hash",
)


class Unsupported(ValueError):
    """The gated prototype cannot guarantee a valid splice for this input."""


class Study:
    def __init__(self, encoder, probe, folder):
        self.encoder, self.probe, self.folder = encoder, probe, folder

    @staticmethod
    def sec(frame):
        return f"{frame / FPS:.6f}"

    def run(self, exe, args):
        command = [exe, *map(str, args)]
        result = subprocess.run(command, cwd=self.folder, capture_output=True, check=False, timeout=100)
        if result.returncode:
            raise RuntimeError(f"{Path(exe).name} failed: {result.stderr.decode(errors='replace')[-1800:]}")
        return result.stdout

    def encode(self, *args):
        return self.run(self.encoder, ("-v", "error", "-nostdin", "-y", *args))

    def json_probe(self, *args):
        return json.loads(self.run(self.probe, ("-v", "error", "-of", "json", *args)))

    def streams(self, path):
        return self.json_probe("-show_streams", "-show_data_hash", "sha256", path)["streams"]

    def frames(self, path):
        return self.json_probe("-select_streams", "v:0", "-show_frames", "-show_entries",
                               "frame=best_effort_timestamp,key_frame,pict_type", path)["frames"]

    def frame_hashes(self, path):
        out = self.encode("-xerror", "-i", path, "-map", "0:v:0", "-vf", "format=yuv420p",
                          "-fps_mode", "passthrough", "-f", "framemd5", "-")
        return [line.rsplit(",", 1)[-1].strip()
                for line in out.decode().splitlines() if line and not line.startswith("#")]

    def stream_signature(self, path):
        stream = self.streams(path)[0]
        if not stream.get("extradata_hash"):
            raise Unsupported("Missing codec extradata hash")
        return tuple(stream.get(field) for field in SIGNATURE_FIELDS)

    def verify_frames(self, path, length):
        frames = self.frames(path)
        tb = Fraction(self.streams(path)[0]["time_base"])
        if len(frames) != length:
            raise Unsupported(f"Frame count {len(frames)} did not match {length}")
        ticks = [int(frame["best_effort_timestamp"]) for frame in frames]
        if any(Fraction(tick) * tb != Fraction(index, FPS) for index, tick in enumerate(ticks)):
            raise Unsupported("Output timestamps were not zero-based, contiguous CFR")
        return frames

    def parameters(self, profile="high", bframes=0):
        return ("-c:v", "libx264", "-threads", "1", "-preset", "veryfast", "-crf", "18",
                "-profile:v", profile, "-level:v", "3.1", "-pix_fmt", "yuv420p",
                "-g", str(GOP), "-keyint_min", str(GOP), "-sc_threshold", "0", "-bf", str(bframes),
                "-x264-params", "open-gop=0:repeat-headers=0", "-video_track_timescale", str(TIMESCALE),
                "-r", str(FPS), "-fps_mode", "cfr", "-enc_time_base", f"1:{FPS}",
                "-color_range", "tv", "-colorspace", "bt709", "-color_trc", "bt709", "-color_primaries", "bt709")

    def fixture(self, path, audio=False, bframes=0, size="480x270"):
        args = ["-f", "lavfi", "-i", f"testsrc2=s={size}:r={FPS}"]
        if audio:
            args += ["-f", "lavfi", "-i", "sine=f=430:r=48000", "-map", "0:v:0", "-map", "1:a:0", "-c:a", "aac"]
        else:
            args += ["-an"]
        self.encode(*args, "-t", self.sec(320), *self.parameters(bframes=bframes), path)

    def accurate(self, src, dst, start, end, keep_audio=False, seek_from=0, profile="high"):
        args = ["-ss", self.sec(seek_from), "-i", src, "-map", "0:v:0",
                "-vf", f"trim=start_frame={start - seek_from}:end_frame={end - seek_from},setpts=PTS-STARTPTS"]
        if keep_audio:
            args += ["-map", "0:a:0?", "-af", f"atrim=start={self.sec(start - seek_from)}:end={self.sec(end - seek_from)},asetpts=PTS-STARTPTS", "-c:a", "aac"]
        else:
            args += ["-an"]
        self.encode(*args, *self.parameters(profile=profile), dst)

    def copy(self, src, dst, start, end):
        self.encode("-ss", self.sec(start), "-i", src, "-t", self.sec(end - start), "-map", "0:v:0",
                    "-c:v", "copy", "-avoid_negative_ts", "make_zero", "-an", dst)

    def idr(self, src, frame):
        raw = self.encode("-ss", self.sec(frame), "-i", src, "-map", "0:v:0", "-frames:v", "1",
                          "-c:v", "copy", "-bsf:v", "h264_mp4toannexb", "-f", "h264", "-")
        units = re.split(b"\0\0(?:\0)?\1", raw)
        return any(unit and unit[0] & 31 == 5 for unit in units)

    def gate(self, src):
        streams = self.streams(src)
        if any(stream["codec_type"] == "audio" for stream in streams):
            raise Unsupported("Audio requires the full encode path; splice audio is not proven")
        if len(streams) != 1:
            raise Unsupported("Must have exactly one video stream; no subtitle or data tracks")
        stream = streams[0]
        if (stream.get("codec_name"), stream.get("codec_tag_string"), stream.get("pix_fmt")) != ("h264", "avc1", "yuv420p"):
            raise Unsupported("Only MP4 avc1 8-bit 4:2:0 H.264 is admitted")
        if stream.get("has_b_frames", 0) != 0:
            raise Unsupported("B-frames make decode order unsafe for this prototype")
        if Fraction(stream["r_frame_rate"]) != FPS or stream.get("start_pts") != 0:
            raise Unsupported("Fixture must start at zero and use the exact prototype frame rate")
        frames = self.frames(src)
        if len(frames) > 2500 or any(frame.get("pict_type") == "B" for frame in frames):
            raise Unsupported("Frame count or reorder depth is outside the experiment")
        self.verify_frames(src, len(frames))
        return frames

    def hybrid(self, src, dst, start, end, boundary_profile="high"):
        frames = self.gate(src)
        keys = [index for index, frame in enumerate(frames) if frame["key_frame"]]
        inside = [key for key in keys if start < key < end]
        if not 0 <= start < end <= len(frames) or len(inside) < 2:
            raise Unsupported("Need two interior keyframes and a range inside the source")
        first, last = inside[0], inside[-1]
        if not self.idr(src, first) or not self.idr(src, last):
            raise Unsupported("A boundary is a flagged keyframe but not an H.264 IDR")
        parts = [self.folder / name for name in ("lead.mp4", "core.mp4", "tail.mp4")]
        self.accurate(src, parts[0], start, first, seek_from=max(key for key in keys if key <= start),
                      profile=boundary_profile)
        self.copy(src, parts[1], first, last)
        self.accurate(src, parts[2], last, end, seek_from=last, profile=boundary_profile)
        seen = self.stream_signature(src)
        for part, count in zip(parts, (first - start, last - first, end - last)):
            if self.stream_signature(part) != seen:
                raise Unsupported("Boundary encoder SPS/PPS hash or stream signature differs")
            self.verify_frames(part, count)
        manifest = self.folder / "splice.ffconcat"
        manifest.write_text("ffconcat version 1.0\n" + "".join(f"file '{part.name}'\n" for part in parts), encoding="ascii")
        self.encode("-f", "concat", "-safe", "1", "-i", manifest, "-map", "0:v:0", "-c:v", "copy", dst)
        self.verify_frames(dst, end - start)
        original = self.frame_hashes(src)
        stitched = self.frame_hashes(dst)
        if original[first:last] != stitched[first - start:last - start]:
            raise Unsupported("Unmodified middle frames were not identical after decoding")
        return first, last

    def compare_boundaries(self, src, dst, label):
        stats = self.folder / f"{label}-ssim.txt"
        graph = (f"[0:v]trim=start_frame={START}:end_frame={END},setpts=PTS-STARTPTS[ref];"
                 f"[1:v]setpts=PTS-STARTPTS[cut];[ref][cut]ssim=stats_file={stats.name}:shortest=1")
        self.encode("-xerror", "-i", src, "-i", dst, "-filter_complex", graph, "-an", "-f", "null", "-")
        values = [float(value) for value in re.findall(r"All:([0-9.]+)", stats.read_text(encoding="ascii"))]
        if len(values) != END - START:
            raise RuntimeError("Boundary similarity report was missing frames")
        return round(min(values), 5)

    def safe_cut(self, src, dst, profile="high"):
        try:
            self.hybrid(src, dst, START, END, boundary_profile=profile)
            return "hybrid", None
        except (Unsupported, RuntimeError) as error:
            if dst.exists():
                dst.unlink()
            self.accurate(src, dst, START, END, keep_audio=True)
            self.verify_frames(dst, END - START)
            self.frame_hashes(dst)
            return "accurate fallback", str(error)

    def av_delta(self, path):
        streams = self.streams(path)
        video = next(s for s in streams if s["codec_type"] == "video")
        audio = next(s for s in streams if s["codec_type"] == "audio")
        fields = ("start_time", "duration")
        delta = max(abs(float(audio[field]) - float(video[field])) for field in fields)
        self.encode("-xerror", "-i", path, "-map", "0:v:0", "-map", "0:a:0", "-f", "null", "-")
        return round(delta, 5)


def timed(action):
    start = time.perf_counter()
    result = action()
    return result, round(time.perf_counter() - start, 3)


def experiment(study):
    paths = {name: study.folder / f"{name}.mp4" for name in (
        "fixture", "hybrid", "accurate", "copy", "audio-src", "audio-cut", "bframe-src", "bframe-cut", "signature-cut")}
    s, p = study, paths
    s.fixture(p["fixture"])
    (first, last), hybrid_time = timed(lambda: s.hybrid(p["fixture"], p["hybrid"], START, END))
    _, full_time = timed(lambda: s.accurate(p["fixture"], p["accurate"], START, END))
    _, copy_time = timed(lambda: s.copy(p["fixture"], p["copy"], START, END))
    s.verify_frames(p["accurate"], END - START)
    reference = s.frame_hashes(p["fixture"])
    copied = s.frame_hashes(p["copy"])
    if not copied or copied[0] == reference[START]:
        raise RuntimeError("Stream-copy control unexpectedly started on the requested non-keyframe")
    s.fixture(p["audio-src"], audio=True)
    audio_mode, audio_reason = s.safe_cut(p["audio-src"], p["audio-cut"])
    delta = s.av_delta(p["audio-cut"])
    s.fixture(p["bframe-src"], bframes=2)
    b_mode, b_reason = s.safe_cut(p["bframe-src"], p["bframe-cut"])
    cfg_mode, cfg_reason = s.safe_cut(p["fixture"], p["signature-cut"], profile="baseline")
    min_hybrid = s.compare_boundaries(p["fixture"], p["hybrid"], "hybrid")
    min_full = s.compare_boundaries(p["fixture"], p["accurate"], "accurate")
    if min_hybrid < 0.96 or min_full < 0.96 or delta > 0.08:
        raise RuntimeError("Decoded cut quality or fallback A/V timing missed the research threshold")
    if (audio_mode != "accurate fallback" or "Audio requires" not in audio_reason or
            b_mode != "accurate fallback" or "B-frames" not in b_reason or
            cfg_mode != "accurate fallback" or "signature differs" not in cfg_reason):
        raise RuntimeError("A prohibited fixture was not explicitly rejected before splicing")
    return {
        "requested_frames": END - START,
        "hybrid": {"copied_frames": last - first, "reencoded_frames": END - START - (last - first),
                   "minimum_frame_ssim": min_hybrid, "validated_seconds": hybrid_time},
        "accurate": {"frames": END - START, "minimum_frame_ssim": min_full, "encode_seconds": full_time},
        "copy": {"frames": len(copied), "first_frame_exact": False, "encode_seconds": copy_time},
        "fallbacks": {"aac": audio_reason, "aac_start_or_duration_delta_seconds": delta,
                      "b_frames": b_reason, "different_codec_parameters": cfg_reason},
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--ffmpeg", default="ffmpeg")
    parser.add_argument("--ffprobe", default="ffprobe")
    args = parser.parse_args()
    binaries = [shutil.which(value) for value in (args.ffmpeg, args.ffprobe)]
    if not all(binaries):
        parser.error("FFmpeg (with libx264) and FFprobe are both required")
    with tempfile.TemporaryDirectory(prefix="jvt-hybrid-research-") as directory:
        study = Study(*(str(Path(path).resolve()) for path in binaries), Path(directory))
        print(json.dumps(experiment(study), indent=2))


if __name__ == "__main__":
    main()
