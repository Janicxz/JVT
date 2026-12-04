# JVT

[Suomenkielinen pikaopas](README.fi.md)

JVT is a Windows desktop tool for turning longer recordings into short MP4 clips. Drop in a recording, mark the moments you want to keep, and export them individually or combine them into one video. For uploads with a size limit, JVT can verify that the finished file fits before saving it.

**Choose how JVT opens.** On first launch, choose **Simple** for quick clipping or **Advanced** for more editing controls. Change modes from the header without losing your edits or moving the playhead. The separate-window preference is independent of the mode. Drop finished recordings onto the editor to open the first supported file; additional supported recordings are saved as project references, not queued clips. In Advanced, use the project source picker to switch among them.

**Export a marked range without adding it to the queue.** With an empty queue, adjust the in or out point to mark a shorter range, then use **Export marked range** (or Ctrl+Enter). JVT exports that selection using the active preset without adding a clip. With clips in the queue, Quick export uses enabled clips and does not fall back to the marked range. An unmarked recording is never exported automatically.

**Setup wizard.** On a fresh installation, JVT checks the playback runtime and standalone tools first. You can skip the optional recording setup or choose the apps you use and approve suggested folders. Drive search runs only if you select drives and start it. You decide whether approved folders appear in Recent recordings, are indexed, are watched for finished clips, or supply a recording at startup. Watching folders does not enable automatic exports. Run it again from **Help → Setup wizard…**.

Open **Help → Quick-start guide…** for offline instructions on setting up FFmpeg and making a clip. **Help → Interactive tour…** highlights real editor controls in order. You can stop or restart it at any time; following the tour never edits or exports anything on its own.

**Switching sources.** In Advanced, use the source picker or search Project media to reopen a recording already in the project. JVT remembers the draft range and playback position for sources you switch between during the current editing session. Project references are not queued clips and removing a reference does not delete the recording.

To export a different range without touching queued clips, choose **File → Export current marked range**. **File → Export entire recording…** uses the original full duration and the active preset, without queue edits. JVT asks before exporting an entire recording of ten minutes or longer.

## Get started

1. Download the Windows ZIP from [Releases](https://github.com/Janicxz/JVT/releases) and extract it to a writable folder.
2. Follow the [FFmpeg setup](#ffmpeg-setup) below, then open `JVTWpf.exe`.
3. Drag a local video onto the player. Scrub or play to the first frame you want and select **Mark in** (`I`). Select **Mark out** (`O`) at the end, then **Add clip** (`X`). Repeat for each clip.
4. Review the **Clip queue** and check **Merge** on the clips to include in a single video. If you use separate windows, select **Encode** to open the Clip Manager first. Choose a preset or open **Settings…**, then select **Export…** or **Quick export**. For a quick export in the unified workspace, check progress in **Export queue** and use **Export history** or **Advanced → Exports** to find the verified output. Detailed exports can also show the results window.

**Max size (MiB)** applies to each output, including the merged video. Use `0` for no cap. If an export is too large, JVT retries at a lower bitrate. If it still cannot fit, JVT reports the failure and leaves any existing copy of that output intact.

The arrow keys let you nudge the playhead, and **Space** pauses or resumes preview. Use software encoding if the NVIDIA option isn’t available.

## Where to find things

| What you want to do | Where to go |
| --- | --- |
| Open, seek, mark and add a clip | **Editor**; in Simple, these are already visible |
| Reorder, trim, duplicate, split, or remove queued clips | **Show queue**, then select a row or use its context menu |
| Set crop, framing, effects, privacy masks, audio, or animation | **Advanced → Editor**, select a clip, then show the inspector from **View** |
| Find and switch project sources or browse indexed recordings | **Advanced → Media**, or **Library → Media library** |
| Set presets, codec, quality, output names or size caps | **Settings…** beside the export preset, or **Advanced → Settings** |
| Check jobs, retry, or share finished files | **Advanced → Exports**, **Export queue**, or **Library → Export history** |
| Save, recover, or relink a project | **File** menu |
| Change language, preview layout or shortcuts | **View** and **Settings** menus |
| Install or repair FFmpeg or learn the editor | **Help** menu |

## Capture a gameplay screenshot

Pause on the source preview and choose **Frame…** beside the playback controls. **Source frame** decodes the video itself, not a screenshot of the editor. It selects the first picture at or after the captured playhead time, including on variable-frame-rate recordings. At the end of a recording there may be no later picture; step back one frame.

**Rendered clip frame** uses the marked clip's crop, speed, timed text and fades, or the current export resolution when there is no crop. Move the playhead inside the marked range for this mode. This is a single-clip image, not the assembled sequence or a simulation of compression. Use **Copy image** or **Save PNG…**. Saving adds a suffix rather than replacing an existing PNG. Neither mode edits the recording or moves the player.

## Hide part of a clip before export

Open **Effects… → Privacy masks…**. Add up to eight masks, drag each rectangle or its resize handle, and set its start and end in seconds **after** the speed change. Set the position and size as percentages for precise placement. A mask is active from its start up to, but not including, its end. Later masks cover earlier masks where they overlap.

Masks are placed on the final clip canvas after crop, scale, padding, fades and text. The still editor shows the same rectangle geometry; blur and pixelation are schematic. Review the full exported interval, especially if the area moves. Weak blur or pixelation does not guarantee anonymization. Use **Solid** when details must be covered. Masks are saved with the session, are undoable as one effect edit and require re-encoding. An encoder missing a required filter fails instead of producing an unmasked export.

## Zoom and pan a clip

Open **Effects… → Zoom and pan…**. One keyframe gives fixed framing. Move the preview-time slider and use **Add at preview time** for animation. Change zoom or drag to pan on the selected keyframe; the editable center percentages refer to the picture after crop and padding. Use linear interpolation or a softer ease in/out. The first and last keyframes hold outside their time range.

Keyframe times follow the output clip after the speed change. The still preview shows the framing rather than the live recording. Export keeps the canvas dimensions unchanged and applies framing before fades, text, and any privacy masks. Frame transformations are non-destructive and require re-encoding. If very high resolution and zoom exceed the render limit, reduce one of them.

## Preview a clip as it will be rendered

Select a queue row and choose **Rendered preview…** beside the preview controls. Enter an output start time and preview length up to 12 seconds, or choose **Cut to next clip** to see a short section on each side of the next queue cut. It uses the actual crop, framing, effects, and audio mix. The source player, queue, and originals stay unchanged. Settings, source, or queue edits mark a completed preview stale.

The preview uses a temporary accurate encode. It does not simulate Fast stream copy or size-cap retries. To bound time and space, the preview is limited to the first 90 output seconds of a clip, up to 4K and 120 FPS, and cancels after 45 seconds. Use **Export** for a longer clip or later cut. Closing the preview removes the temporary video.

## Interface language

Choose **View → Language → English** or **Suomi**. JVT saves the setting and applies it the next time it opens. English is the default. Changing the interface language does not rename presets, clips, source files, or outputs.

## Share completed exports

In **Export results**, select one or more files with Ctrl or Shift. **Copy video file** (or **Ctrl+C** while the results list has focus) places a Windows file list on the clipboard, without loading the videos into memory. You can also drag a selected row to another application to copy all selected files. Pasting and dropping work only in apps that accept Windows file data. Use **Copy output path** for plain text or **Open output folder** to share through Explorer.

## Workspace layout

A fresh layout gives most of the window to the video. The playhead and transport sit below it, with the export preset and **Quick export** still visible at the bottom. Open **Queue** to see your clips, **View → Show inspector** for selected-clip tools, or **Editing tools** for highlights, sessions, and precise trimming. Switch between **Source preview** and **Sequence preview** above the player.

Drag the dividers to resize the queue and inspector. **View** can hide either panel, reveal the detailed queue columns, or reset to the video-first layout. Choose **View → Workspace layout → Separate windows** for the classic player and Clip Manager. Switch back to **Unified workspace** from the same menu. JVT remembers the layout and panel sizes. If a sequence preview, clip tool or export is still active, finish it before switching.

Choose **View → Undock source preview…** to move the active source preview to another display while editing in the main window. The separate window displays the same video and audio. Keep using the controls in the main editor, or use playback keyboard shortcuts in the detached window. **Dock source preview**, Escape, or closing the window returns it to the editor. Switching to Sequence preview docks the source again. Rendered Preview continues to open its own window.

## Split, remove a range, or duplicate a clip

Select a queued clip and choose **Edit clip…** above the queue or on the visual timeline. You can also use its context menu. To split, move the source playhead strictly inside the selected clip, then choose **Split at playhead**. To remove part of a clip, enter its start and end in source seconds and choose **Remove range & close gap**. The editor previews the resulting duration, accounting for clip speed. Both remaining pieces are kept in order; an edge cut leaves one piece, and removing the full range removes the queue item. **Duplicate clip** inserts a separately editable copy. New clips receive unused MP4 names.

These commands never change the recording. Each is one undoable edit and also works with separate windows. Split and range removal retain crop, audio mix and speed. Timed text is clipped and shifted to the new clip's playback clock. Only the surviving parts of fades are retained; a fade cut in progress ramps from or to zero at the new edge. JVT does not yet support keyframed effects.

## Undo and redo

Use **Undo** or **Redo** in the player or Clip Manager, or press **Ctrl+Z** to undo and **Ctrl+Y** or **Ctrl+Shift+Z** to redo. Both windows share the same history. You can undo trims, clip settings, adding or removing clips, and clearing or reordering the queue. To reorder, drag a row or use **Move up** and **Move down**.

A new edit clears redo. Opening or recovering a session starts a fresh history. Undo never changes your source recordings or touches exported files.

## Save and reopen an editing session

Use **Save session…** to create a `.jvt.json` file with your queue, clip ranges and settings, current selection, and the active export preset. It stores references to local source recordings, not copies of the videos. Use **Open session…** to continue editing. If a recording moved, **Relink missing…** lets you point its clips to the new location without changing their cuts.

JVT autosaves unfinished edits locally by default. After a crash or restart, **Restore edit** reopens the active recording, marks, paused playhead, queue and clip settings. **Not now** keeps the copy under **File → Recover** and pauses autosave so it cannot overwrite that copy. To turn autosave off, clear **Autosave recovery** under the editing tools; JVT remembers the choice. Autosave never replaces a named session or your source video.

## Highlight and playback shortcuts

Choose **15, 30, or 60 seconds** in the Highlight bar. **Alt+H** marks that much video ending at the playhead, or as much as exists before it. **Ctrl+Shift+Enter** exports only that highlight using the saved active export preset. It leaves the existing queue and outputs alone.

| Keys | Action |
| --- | --- |
| I / O, X | Mark in / out, then add a clip to the queue |
| Space | Play or pause |
| Left / Right | Pause and step back or forward one frame where supported |
| Shift+Left / Right | Jump to marked start / end |
| Ctrl+Left / Right | Set the start / end at the playhead |
| Up / Down | Seek one second forward / back |
| Home / End | Jump to the start / end of the recording |
| − / +, 0 | Slower / faster playback, or reset to 1× |
| Ctrl+Enter | Quick-export the whole queue |
| Ctrl+R | Open the newest finished recording |

## Recent recordings

Open **Recent recordings…** and add the folders where OBS, NVIDIA, Steam, or another recorder saves regular video files. You can add multiple folders. JVT shows the newest finished recordings first, skips files still being written, and refreshes the list when folders change. Thumbnails load for visible rows; put `ffprobe.exe` beside `ffmpeg.exe` to see durations and queue full recordings.

Press **Ctrl+R** or click **Load newest** to open the newest finished recording. You can also enable startup loading in the browser. Double-click a row to open it, or use **Queue full clip** or drag the row into an open Clip Manager to queue the entire recording without changing the source.

## Export presets and quick export

Choose **Fast / lossless**, **Discord Free**, **Discord Nitro Basic**, **Discord Nitro**, **High quality**, or **Custom** in the Clip Manager. Change resolution, FPS, bitrate, codec or cap and select **Save preset** to keep your changes. JVT remembers the last selected preset and shows the effective export settings below the controls.

Discord’s [published attachment limits](https://support.discord.com/hc/en-us/articles/25444343291031-File-Attachments-FAQ) are 20 MB for Free, 50 MB for Nitro Basic and 1 GB for Nitro. JVT starts slightly below those limits at **19, 47, and 953 MiB**, respectively. These are editable defaults, not a live check of your Discord account.

Press **Ctrl+Enter** from the player or Clip Manager, or click **Quick export** to export the queued clips with the displayed settings. Quick export never replaces an existing output. Use **Export…** if you want to approve a replacement.

## Thumbnail and waveform timeline

Select **Timeline** in the player to show thumbnails, the first audio track's waveform, and the current cut boundaries. Click or drag to seek. Use **+**, **−**, the arrows, and **Fit** to zoom or pan without changing the cut. The regular keyboard shortcuts still work.

Long views use sampled audio windows; zoom in to see the waveform continuously across the visible range. Timeline previews are generated on demand, cached in memory, and canceled when you switch recordings. Source files are never modified.

## Preview a sequence

In Clip Manager, select **Sequence preview…** to play through the queue without rendering a video. When clips are marked for merge, the preview starts in merge-only mode; turn that off to review the whole queue. Use the combined seek bar, or select a clip and choose **Jump to clip**. The timeline shows each cut's start in the sequence and its length.

Drag a row or use **Move up** / **Move down** to reorder. Select a row to remove it or edit its in/out points in seconds. These are queue edits, so Undo and Redo work as usual. The player’s clipping shortcuts remain unchanged.

Missing and unreadable recordings are skipped. Cutting between different files can pause briefly while JVT loads the next recording. Preview uses the source video and audio, not the export preset or custom audio mix; it does not change recordings or create an output file.

## Loop and keyframes

Turn on **Loop range** to review the marked in/out while playing. Pause to inspect any frame, including outside the marked range. **Previous key** and **Next key** go to indexed keyframes; the visual timeline shows them as purple diamonds. **Snap to keyframes** is off by default. When on, the in/out controls show the requested and applied point. An unavailable index does not prevent accurate cutting.

**Check Fast** uses the actual Fast clip checks and the active preset's encoding constraints. A compatible source and in-point are not a guarantee: output validation and any stream compatibility for merging still happen at export. Accurate exports use the current marked points as shown.

## Storyboard queue

Choose **Storyboard** above the clip queue to switch from the table to thumbnail cards. Cards show clip order, edited duration, and export and merge flags. Missing recordings and unavailable frames use placeholders. Select a card, drag it to reorder, or use **Alt+← / →**. Press **Enter**, double-click, or use the context menu to edit, trim, split, or remove a range. These actions use the same queue and undo history as the clip list.

The duration strip uses edited playback durations, including speed changes. Click a segment to seek within that clip. In sequence preview the strip tracks its playhead and follows the merge-only switch; the preview plays the original source speed, so the strip translates the position to the equivalent source frame. Choose **Clip list** to restore the table. Your choice is saved and works with either workspace layout.

## Playback proxies

Open **Settings → Playback performance** (or click the **Original / Proxy** badge) to set resolution, quality, cache folder and budget. Generate a proxy for the open recording, then choose **Use proxy**. Switch back to **Use original** at any time. Generation can be cancelled. Cache clearing removes only unused verified JVT cache entries; it does not delete source recordings.

Proxies are for source preview, not exported video, clip/session paths, source thumbnails, visual timeline sampling or sequence preview. JVT verifies source and proxy packet timestamps (including variable frame timing), duration and two decoded seeks. It rejects unsupported or mismatched recordings rather than showing an unreliable timeline. Current generation requires a modern standalone FFmpeg/ffprobe with passthrough timestamps and supports AAC audio or silent recordings. Source files modified after generation need a new proxy.

## Multi-track audio

In Clip Manager, select a clip and choose **Audio mixer…**. JVT lists the recording's audio streams and their layouts. Mute or solo tracks and set their gain from −24 to +12 dB. **Limit peaks** reduces clipping, and **Preview audio** plays up to eight seconds starting at the clip's in-point.

Use **Mix into one stereo track** for sharing and merged videos. **Keep as separate stereo tracks** makes one MP4 audio track per enabled source stream; select a row to audition it. Most players play just one separate audio track at a time. If all tracks are muted or the source has none, the individual clip exports without audio. Mixed or separate tracks use accurate encoding and replace the old Volume and Combine audio tracks settings for that clip. Use **Use legacy settings** to restore those controls.

Mixer settings save with editing sessions. To inspect tracks and generate previews, put `ffprobe.exe` beside the standalone `ffmpeg.exe`.

## Match clip loudness

In the clip inspector or Audio mixer, choose **Analyze loudness…**. Use **Analyze queue loudness…** to measure all clips marked for export or merge. Set a target from −30 to −10 LUFS and a true-peak ceiling from −9 to −1 dBTP. Review the measured loudness, true peak, and proposed gain before applying. In the mixer, use **Apply to clip** to save both the mix and its gain. You can cancel measurement, undo applied gain, or clear it in the analyzer.

JVT measures the clip range after the selected mix, audio fades, and speed effects, then applies constant gain to each output track. It leaves 1.5 dB of AAC headroom and checks the decoded clip before publishing. Quiet or peaky clips may fall short of the target instead of receiving compression. Silent or gated tracks and clips below 0.4 seconds may not yield usable measurements; separate exports support up to 16 measured tracks and merges still require a single audio output per clip. The adjustment requires re-encoding, leaves source files alone, and is saved in editing sessions. Re-analyze or clear the setting if the source, clip range, or mix changes.

## Animated GIF and WebP

Select a queued clip and choose **GIF / WebP…**. Pick the format, duration (up to 12 seconds), dimensions, frame rate, quality, and whether it loops. The animation uses the clip's in-point, crop and video effects, but has no audio. WebP is available when the standalone FFmpeg build includes `libwebp_anim`.

Animated exports run in the background queue. Open **Show outputs…** to see verified file sizes. If you set a size cap, JVT can reduce resolution or quality, and it won't publish a file that exceeds the limit.

## Clip effects

For a queued clip, select **Effects…** to set constant speed from 0.25× to 4×, add separate audio and video fades, or place a timed text overlay. Overlay times and fade lengths are measured in the exported clip after changing speed. Fades shorten proportionally when they would overlap, and audio tempo changes with video speed without a deliberate pitch shift.

Use **Effect stack → Add effect** to layer brightness, contrast, saturation, grayscale, sharpen, blur, or vignette. JVT only offers filters supported by the selected standalone FFmpeg. Use **Move up** / **Move down** to change the order, adjust each effect's amount, or turn off **Effect enabled** to keep an effect without applying it.

The stack runs top to bottom after trim, speed, crop and framing. Video fades follow the stack, then text, then privacy masks. Audio effects keep their own order. Choose **Render this frame** to see the current edits with the same filters as export, or apply and use **Rendered Preview** to watch the clip. The quick still preview does not show stack effects.

Active effects require encoding instead of Fast copy. A bypassed stack alone does not force encoding. The source stays unchanged; **Remove effects** clears all effects on the clip. A speed ramp is not included.

## Crop and aspect ratio

Select a clip in Clip Manager and open **Crop…**. Choose **Original**, **16:9**, **9:16**, **1:1**, or a custom width:height. Drag inside the box to move it or drag its bottom-right corner to resize it. **Allow padding / free crop** lets the selected area have a different shape from the output canvas; black edges in the output preview show where padding will appear.

The dialog shows the source crop and the even-pixel output resolution, based on the current export preset's maximum dimensions. Applying a crop saves those dimensions for the individual clip. A merged video still uses the export preset's common resolution, padding clips as needed. Cropping requires re-encoding and does not change the original recording.

## Background export queue

**Export…** and **Quick export** add a snapshot of the current clips and settings to a single-worker queue. You can continue editing or queue another export. Open **Export queue…** in Clip Manager to view pending, running, completed, failed, or cancelled jobs. Running jobs show progress, elapsed time, speed, and an estimated time remaining when FFmpeg can report it.

Cancel a pending or running job, or retry a failed or cancelled one. Cancelling removes temporary files but keeps outputs that already finished. Retries reuse the original settings and pick unused names to protect those files.

## Export history

Open **Library → Export history** to find exports from previous runs. Search by name or path, filter by job state or date, and click a column heading to sort. Open an output in the Windows default app, copy the file or path, or open its folder. Missing files stay listed. Failed and cancelled jobs can have partially completed outputs; retry outputs get a separate entry.

History is stored locally with your JVT settings (including in a portable install). It keeps the newest 500 entries, recording actual output sizes and how many source recordings were used, not their names or locations. **Forget selected** and **Forget entries older than 30 days** remove history entries without deleting any media.

## Media library

Open **Library → Media library** to browse the exports and any local recording folders you explicitly add. Search filenames or tags, mark favorites, and filter by date and duration. Visible recordings get thumbnails when FFmpeg can decode them. Choose **Read durations** to fill the duration filter for more recordings. Select a video and choose **Open clip** or **Queue full clip**.

Same-size files are only candidates. **Verify duplicates** compares full SHA-256 hashes and marks exact matches separately. It checks at most 256 files and reads up to 4 GiB per pass. Use **Compare matches** to review paths and open files separately. Before moving a file, choose **Remember exact identity** (or verify it in a duplicate group). To restore a missing entry, select it and choose **Relink moved clip…**; JVT checks the full hash before carrying over tags and favorites.

The local cache keeps up to 1,000 clips from at most 16 chosen folders plus known exports. Refresh to detect file changes. Removing a folder or hiding an index entry never deletes files. No media or library metadata leaves the computer.

## Watch-folder automation

Open **Automation → Watch rules…**. Choose a local input folder, enter a filename pattern such as `replay_*.mkv`, and select **Queue full recording**, **Remux to MP4**, or **Convert with preset**. Export actions require a separate output folder. Try **Dry-run preview** before enabling the rule, save it, and select **Start watching**. Watching is off by default and respects the last global setting when JVT restarts.

Rules check the selected folder itself, not its subfolders. A recording must be old enough, unlocked, and unchanged on two polls. The first matching enabled rule wins; JVT skips its output folders and never overwrites existing files. Remux verifies H.264/AAC stream copying and fails rather than converting incompatible sources. Conversion uses the chosen preset and the shared export queue.

**Pause watching** stops new work. **Stop and cancel automatic exports** also cancels this automation's running or queued exports without cancelling manual work. Retries are explicit in the watch log. JVT remembers source path, size and modification time to prevent repeats across restarts and pauses when the 3,000-entry protection limit is reached. Interrupted jobs are not retried automatically.

## Automatic output filenames

In Clip Manager, select **Output names…** to preview both individual and merged filenames. Enable a template to use `{source}` (recording name), `{index}` (position in the queue), `{date}` (YYYY-MM-DD), `{time}` (local HHmmss), and an optional `{label}`. For example, `{source}-{label}-{index}` with the label `ranked` gives `capture-ranked-01.mp4`.

The template changes output names only, not the queue or source recordings. JVT sanitizes the names, adds `_merged` to the combined output, and numbers collisions without overwriting. With templates off, JVT uses the queue filenames and asks before replacing an existing file in a normal export. Quick export never replaces a file.

## H.264 hardware encoding

JVT tests the encoders included in your installed FFmpeg before listing a hardware option. If the short test encode works, you can select **NVIDIA NVENC**, **AMD AMF**, or **Intel Quick Sync**; otherwise select **Software (libx264)**. Hover over the availability status to see why an option is unavailable. JVT remembers the selection.

**Retry on CPU if hardware fails** retries just the failed output with the same resolution, FPS, bitrate target and size cap. The export results show when that happened. Turn this off if you prefer a clear error instead. HEVC still uses software (libx265).

## Fast or Accurate export

**Accurate** is the default: it re-encodes to your selected resolution, FPS, bitrate, and size limit. **Fast export when possible** copies compatible H.264/AAC streams without re-encoding, preserving source settings and audio tracks. Start must land on a verified keyframe and the end may vary slightly. Include `ffprobe.exe` from the same package as your encoder to use Fast.

A size cap, audio edit, non-keyframe start, or incompatible streams can switch an output to Accurate. Check the export results for the mode and reason. If fallback merging would drop extra audio tracks, JVT stops instead of doing so silently.

## Portable folder and Explorer

Download **JVT-Windows-Portable.zip** from [Releases](https://github.com/Janicxz/JVT/releases/latest) or the Windows workflow artifacts, then extract the entire folder somewhere writable. Keep the application files together. The included **JVT.portable** marker keeps preferences and recovery files in the local **settings** folder. Without that marker, existing installations continue to use Local AppData. Exports go to **videos** beside the executable, regardless of how JVT was started.

For optional per-user integration, open **Explorer…** in JVT and choose **Add / update**. On Windows 11 the video command may be under **Show more options**. It does not change the default player and requires no administrator access. Use **Remove** before deleting the folder, or **Add / update** after moving it. You can also launch a recording with \`JVTWpf.exe --open "C:\Recordings\match clip.mp4"\`.

## FFmpeg setup

The standard editor runs on Windows x64 with .NET 10 included in the portable ZIP. Double-click `JVTWpf.exe` once playback is set up. JVT uses two separate FFmpeg sets:

| Folder beside `JVTWpf.exe` | What goes there |
| --- | --- |
| `ffmpeg/playback-flyleaf-x64/` | Copy the seven matching **x64 FFmpeg 9 shared DLLs** from the `FFmpeg` folder of the [Flyleaf 3.11.3 archive](https://github.com/SuRGeoNix/Flyleaf/releases/tag/v3.11.3). The archive SHA-256 is `1280cb89c6c5bc6d7d776152274167651c92a0b83fc1507e7106c6cdee3b1d18`. Do not copy the upstream player, plugins, or old 32-bit DLLs. |
| `ffmpeg/encoder/` | Standalone Windows x64 `ffmpeg.exe` and `ffprobe.exe` from the same package, with `libx264`. The app can install the verified pair on request. |

Upgrading from an older portable JVT? Extract the new ZIP to a fresh folder and copy your existing `settings` and `videos` folders if you want to keep them. The old playback DLLs are not compatible; install the Flyleaf set above. You can reuse a working standalone encoder pair. The shared libraries and standalone tools aren't bundled with the editor.

![JVT video preview and clip controls](https://github.com/user-attachments/assets/b47825cf-9d6f-4971-bd3e-dd2d130b4e1f)

![JVT clip list and export settings](https://github.com/user-attachments/assets/a75c56b1-d3c9-4613-a1d6-4984f8a44a34)

Building from source? See the [developer guide](DEVELOPMENT.md).

### FFmpeg setup assistant

If JVT cannot load its playback DLLs, the setup assistant opens with the startup error. You can also use **Help → FFmpeg setup and repair…** while JVT is open. The checklist distinguishes the playback DLL set, the standalone encoder and its accompanying probe. **Inspect extracted folder…** checks an extracted local folder without running any of its programs. **Recheck installed tools** checks the expected locations and runs the installed encoder and probe to read their versions.

For a missing or incomplete **encoder pair** on Windows x64, the Dependencies tab offers **Download and install encoder tools**. After you confirm, JVT downloads the pinned Gyan.dev ZIP directly, verifies its checksum, tests both tools, then installs them together. A working pair is left alone. No downloads run in the background. **Download and install playback libraries** offers the pinned Flyleaf-patched FFmpeg Windows x64 LGPL shared build for missing or incomplete playback DLLs. JVT loads the verified candidate in a separate process before installing it; restart JVT to start using it. Manual/offline setup remains available. To roll back an encoder repair, close JVT and restore the reported backup folder. See the [dependency catalog and notices](research/DEPENDENCY-CATALOG.md).


### Apply attributes to multiple clips

Select one clip and use **Copy attributes** from its context menu. Select the destination clips with Ctrl-click or Shift-click, then open **Attributes…** and choose which settings to apply. A single undo restores the entire selection. The inspector reports mixed settings instead of treating one clip's settings as common.

You can also save a named effect preset from a single clip. Effect presets have their own list and file, separate from export presets. Crop and audio settings are checked against the destination recordings before changes are made. Fades and text timings stay relative to each edited clip, and a text overlay that starts after a clip ends is rejected. A failed validation leaves all selected clips unchanged.

### Keyboard shortcuts

Open **Settings → Keyboard shortcuts…** to search and rebind the editor's existing commands. Select a row and choose **Capture shortcut**; the new binding replaces that command's former bindings. Use **Reset selected** to restore a single command and its aliases, or **Reset defaults** for the whole editor. Changes apply when you save and are kept in the current portable or standard settings location.

Duplicate, reserved, and unsupported bindings are flagged before saving. Text fields, combo boxes, and menus retain their normal keyboard behavior. The same shortcuts are used in both workspace layouts; command availability still depends on the active editor.

### Quality-based encoding

In export settings, enable **Quality-based encoding** instead of targeting a fixed bitrate. Lower values usually preserve more detail and produce larger files. The number means CRF for libx264/libx265, CQ for NVENC, QP for AMF, or ICQ for Quick Sync. These scales are not equivalent, and CPU retries use the value as CRF. JVT tests hardware quality mode before using it.

A nonzero maximum size takes priority: JVT switches to its bounded bitrate retries and verifies the actual output size. Compatible Fast stream copies retain source quality; the chosen rate control only applies if encoding is required.

### HEVC and AV1 exports

H.264 remains the default for broad playback compatibility. In export settings, HEVC and AV1 can now use a validated NVIDIA, AMD or Intel encoder when available, or their software encoder. JVT performs short MP4 test encodes; a listed encoder may still fail with a particular source or resolution. **Retry on CPU if hardware fails** retries with the same codec, not H.264. The verified size limit applies to all supported codecs. Current outputs are MP4; H.264 is the only Fast stream-copy option. Older players, including the current JVT preview runtime, may be unable to play some HEVC and AV1 recordings.

### Batch export

Use **Batch export…** in Recent recordings for selected full recordings, or **Multiple formats…** on the selected range in Clip Manager. Choose an MP4 preset and independent settings for GIF and WebP. An animation is a bounded excerpt from the start of each selected range, not a conversion of the entire recording. The dialog shows the job count and destination; outputs receive unique names and never replace existing files. Each output is a separate export job, so you can cancel or retry it without discarding other completed files.

### Checking for updates

**Help → Check for updates…** opens the official JVT release check. Checks at startup are off unless you opt in. JVT compares stable versions, matches the installed build to its published release when available, and shows release notes and download size. Older/unpublished builds can appear as unknown.

After saving your edit and finishing exports, you can explicitly download and stage a compatible portable ZIP. JVT checks the ZIP against GitHub's published SHA-256 digest and the release's checksum file. Both are published through the same repository; this is not independent code signing. JVT does not extract, run or replace the staged archive.

To install, close JVT and extract into a **new folder**. Copy your existing portable `settings` and compatible native FFmpeg files into the new installation as needed; non-portable settings stay in their normal location. Keep existing sessions, outputs and the old JVT folder untouched. Start the new copy only after reviewing the release; if it does not work, reopen your old copy.
