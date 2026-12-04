# Flyleaf playback on Windows x64

See the [user guide](../../README.md#ffmpeg-setup) for installing compatible libraries and the [developer guide](../../DEVELOPMENT.md) for building the normal editor. Flyleaf is used for source, sequence and rendered previews. The standalone encoder goes in its own folder and may be updated separately. Changing the native playback ABI requires updating the managed bindings and re-running decoded playback tests.

CI runs the Windows editor with software decoding/WARP and audio output disabled, and uses a known-color fixture to check decoded seek and frame-step identity. It checks the native-window keyboard route, detach/redock, sequence/rendered preview and reopening. Hardware decoding, real recordings, audio output, and two physical displays should still be exercised on a regular Windows PC. Flyleaf draws into a native WPF-owned window; undocking moves only the video and the main editor controls remain available while detached.
