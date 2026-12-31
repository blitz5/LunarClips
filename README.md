# Sovereign

Instant replay and screen recording for Windows. It lives in the tray, keeps the last moments of your game, and saves a clip when you press a hotkey.

Sovereign was called Lunar for a while. Copies of Lunar update to Sovereign by themselves, and bring your clips and settings along.

## Download

**[Download Sovereign.exe](https://github.com/blitz5/LunarClips/releases/latest/download/Sovereign.exe)**: one file, nothing to install. Run it, then pick a name on the welcome screen.

- Windows 10 or 11, 64-bit
- Uses your graphics card's video encoder (NVIDIA, AMD or Intel), or the processor if there is none
- Updates itself: new versions from this page install on their own while Sovereign sits in the tray and you're not playing or recording

## Third-party software

Sovereign.exe contains **FFmpeg 9.1** (the "essentials" build by gyan.dev), which does the video and audio encoding. It is unpacked to `%LOCALAPPDATA%\Sovereign\bin` on first start.

FFmpeg is free software licensed under the [GNU General Public License v3](https://www.gnu.org/licenses/gpl-3.0.txt).
Its source code is available from [ffmpeg.org](https://ffmpeg.org/download.html), and the build used here comes from [gyan.dev](https://www.gyan.dev/ffmpeg/builds/), which links the exact source and build configuration.
FFmpeg is a trademark of Fabrice Bellard. Sovereign is not affiliated with the FFmpeg project.

The welcome voice was made with [Kokoro](https://huggingface.co/hexgrad/Kokoro-82M) (Apache License 2.0).
