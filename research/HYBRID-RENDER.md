# Hybrid H.264 trimming feasibility (issue #21)

**Decision: Do not add a Smart export option yet.** The experiment shows that a carefully matched H.264 splice can copy the middle without changing its decoded frames and still trim at exact frame indices. It does not show that the result is faster end to end or that it works on typical gameplay captures. JVT's existing Accurate and Fast paths are unchanged.

Run the fixture study with Python 3 and FFmpeg/FFprobe from the same build:

~~~text
python research/hybrid_render.py --ffmpeg path/to/ffmpeg --ffprobe path/to/ffprobe
~~~

It generates synthetic videos in a disposable directory and prints JSON. It never writes to the edit queue or a user's recording. The same study runs on Windows CI with the independently installed standalone encoder.

## What qualifies

- Exactly one MP4 avc1 8-bit 4:2:0 H.264 video stream. This narrow experiment requires zero-start, monotonic constant 25 FPS, bounded input length, and no B-frames, audio, subtitles, or data tracks.
- Require two interior keyframes and verify their first Annex B NALs include an actual IDR. A container keyframe flag alone is insufficient. Re-encode the prefix and tail with a fixed closed-GOP x264 profile; stream-copy only the middle.
- All pieces must have matching codec, profile, pixel format, dimensions, color metadata, frame rate, container time base, and SHA-256 of the codec extradata (including SPS/PPS). Include the encoder time base explicitly: even an otherwise identical encoder setting produced a different SPS timing field until this was pinned.
- After concatenation, verify decode, exact count, zero-start contiguous timestamps, and identical decoded frame hashes for the copied portion. For the synthetic fixture, compare per-frame SSIM against the requested source range, including both boundaries.
- If an audio stream, reordered frames, or incompatible codec parameters are found, the harness reports the reason and demonstrates a full-encode fallback. It does **not** substitute a silent or potentially corrupt hybrid. AAC fallback verifies both streams decode and compares start time and duration.

FFmpeg's [concat demuxer](https://ffmpeg.org/ffmpeg-formats.html#concat) requires compatible streams. Its [H.264 bitstream filter](https://ffmpeg.org/ffmpeg-bitstream-filters.html#h264_005fmp4toannexb) is used for inspecting the IDR rather than inferring it from a container flag.

## Example result

Synthetic 480×270, 25 FPS H.264 source; requested frames 13 through 286. Measured on Linux with FFmpeg 7.1.5; Windows CI produces its own values.

| Path | Accuracy and integrity | Wall time |
| --- | --- | --- |
| Accurate full encode | 274 decoded frames; minimum per-frame SSIM 0.99619 | 0.442 s encode |
| Direct stream copy | 287 decoded frames, started before the requested frame | 0.063 s encode |
| Hybrid | 274 frames; 200 copied frames matched original decoded hashes, 74 boundary frames were re-encoded; minimum per-frame SSIM 0.99661 | 2.583 s including verification |

The fallback for the AAC fixture decoded both streams and had a 1 ms start-or-duration difference. The B-frame and mismatched codec configuration fixtures also fell back. This is a timed example rather than a speed guarantee: the hybrid measurement includes probes and verification, while the baseline times are encode-only. The extra verification is part of the current safety cost.

## Before enabling a production option

Test long recordings captured by OBS, NVIDIA, AMD and Intel; differing x264 revisions; variable rates; B-frames and open GOPs; keyframe spacing; actual audio offset and gapless joins; and representative hardware timings. Measure both encoding-only and verified end-to-end times. Never label the whole file lossless: the middle can be copied, but boundary frames are re-encoded. Keep Accurate as the fallback for anything that misses the gate or fails validation.
