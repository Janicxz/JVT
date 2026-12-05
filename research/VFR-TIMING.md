# Mixed-rate recording timing regression (#131)

The Windows FFmpeg smoke suite generates its own short recordings, invokes the production MP4 encoder with marked ranges and queued merges, and probes the exported files. The sources include a 60 Hz time grid with intentionally skipped frames, 30 and 60 fps CFR, a two-track MP4 with timestamps starting near two seconds, delayed audio, and a silent segment. No personal recordings are needed.

## Regression found

When copied clips could not be joined by stream copy, the fallback normalized video and audio independently. Rebasing audio to its own first timestamp erased a real 400 ms audio lead-in in a copied VFR clip. With the synthetic source, FFmpeg 7.1.5 produced audible content at about **22 ms** before the fix and **400 ms** after preserving both inputs' common time origin. The final marker in a 4.5-second, three-clip reel sounded at about **3.409 s** (expected 3.400 s), and the intervening silent clip remained silent.

Accurate merge fallback now starts the video FPS filter and timestamp-aware audio resampler at the same demuxed zero point, retaining genuine audio lead-in with silence rather than moving the sound forward. Successful video stream copy does not use these filters, so VFR spacing stays variable. Off-keyframe cuts and incompatible stream signatures retain their existing explanations; multi-track Fast merge still refuses an Accurate merge that would discard extra tracks.

## Checks and boundaries

- Probe real frame presentation timestamps and packet decoding timestamps, not nominal FPS metadata. Verify variable spacing on an actual copied clip and strictly increasing decode timestamps on supported outputs.
- For synthetic marks and joins, allow 60–80 ms audio error to accommodate frame rounding, source edits, and AAC priming. Container durations are checked within 85 ms; visual joins are checked immediately before and after each boundary.
- Verify a silent segment, the original inputs' SHA-256, two tracks after an off-keyframe clip fallback, and final bytes after a size-limited render.
- These CPU/software fixtures are not a claim about every OBS, NVIDIA, or capture-card configuration. Physical capture playback and hardware encoder A/V behavior are not covered by the synthetic checks.
