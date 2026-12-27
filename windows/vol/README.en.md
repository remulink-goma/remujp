# REMUJP_VOL v0.1.15

[日本語](README.md)

This document was written by an AI. Some parts may read a little oddly.

Free software for Windows. Drop in a recording file (or select one), and it creates a WAV with the left/right volume balance corrected and the overall volume normalized to -14 LUFS.

This is a tool for bringing the volume of practice recordings to the same reference level every time. For files that have video, it can also create, alongside the WAV, a video file in the same format as the original, with the video left as-is and only the audio replaced. It has no cutting feature. If you need to cut as well, use REMUJP_CUT.

Volume is measured in LUFS. This is the unit that streaming services such as YouTube and Spotify use to normalize loudness — the current standard way of measuring it. The default of -14 LUFS follows that standard. The target value can be changed in the input field in the window, and the changed value is remembered the next time you open the tool.

There are two kinds of audio processing to choose from. The first is the volume adjustment described above, which only normalizes the volume. It finishes in a realistic amount of time even for long files. The other is mastering, which uses the "Onatsu Bakuage-kun" engine to raise the loudness and finish the audio as a piece of music. Mastering, however, is heavy processing, and on long files it takes so long that it is not practical. Use it only for short pieces, up to about 5 minutes. For something long, like a 40-minute practice recording, use the volume adjustment. Whichever processing you choose is also remembered the next time you open the tool.

The interface supports 13 languages and automatically follows the Windows display language (Japanese, English, Korean, Chinese, Spanish, Portuguese, French, German, Italian, Dutch, Hindi, Arabic, Indonesian). It is part of the same series as the REMUJP filer.

## How the mastering works

Mastering is done by an engine in the "Onatsu Bakuage-kun" family (phase_limiter). It works roughly as follows.

1. The audio is split into frequency bands, and for each band the loudness is measured, along with the ratio between the "center component" and the "side components (the spread)".
2. These are compared against a reference built into the engine (statistics of professional audio), and the amount of adjustment that brings each band's loudness and spread close to the reference is searched for and decided. The overall volume is also raised to the reference level.
3. Peaks are handled not by crushing the volume the way an ordinary limiter does, but by shifting the phases of the frequency components so that overlapping peaks come apart. This lets the sound get louder with less of a crushed feeling.

One important note: this engine has no step that evens out left/right volume imbalance. It does not measure the left and right separately; it processes them as center and side components, and the loudness-raising is applied to the stereo signal as a whole, so the left/right balance of a recording basically stays as it was (although the character of the spread may change).

For that reason, this tool lets you choose with a switch whether to correct the left/right balance before mastering. For sources whose left/right balance is skewed by the recording setup, "Correct" is recommended. For sources with no imbalance, or when you want to keep the original balance as-is, choose "Leave as-is".

## How to use

1. Drop recording files into the window, or select them with "Select files". Multiple files can be processed together. It also works if you drop files directly onto the exe.
2. If you don't need the video-carrying file, uncheck "Also create a video file (same format as the original, video copied)" (you will get the WAV only).
3. Wait until it finishes. The output is created in the same folder as the original file, as `name_level.wav` / `name_level.(original extension)` (if the original is WebM you get `name_level.webm`, if MP4 then `name_level.mp4` — the video-carrying file keeps the original format). The original file is not modified. If a file with the same name exists, a suffix like (1) is added.

## Specifications

- Measurement is done at 48 kHz stereo. First the RMS of the left and right channels is measured, and the balance is corrected so the left and right volumes become equal. Next, the overall volume is measured in LUFS (using the method of the international standards ITU-R BS.1770 / EBU R128, measured with ffmpeg's loudnorm), and a gain equal to the difference from the target level is applied to the whole. The target level defaults to -14 LUFS, can be changed within -40 to -6 LUFS, and the setting is saved.
- If, after the gain is applied, the true peak (the actual peak estimated from the digital waveform) exceeds -1 dBTP, the gain is first held down to that ceiling. Only if the peak still exceeds -1 dBFS is a look-ahead limiter applied to that part.
- In video-carrying files, the video is copied without re-encoding, and the audio is made AAC 320 kbps (or Opus 320 kbps for WebM).
- Supported formats are those shown in the file selection dialog (mkv / mp4 / mov / avi / webm / wav / m4a / mp3, and so on). The bundled FFmpeg is a minimal build specialized for this purpose, so some files, such as MP4s with compressed headers or unusual formats, may not be readable.

## About the settings file

The settings (target level and processing mode) are saved as text in `REMUJP_VOL_config/settings.txt`, which is created next to the exe. If you delete it, the settings return to their initial state (the defaults).

## System requirements

- Windows 64-bit. No installation needed; runs as a single exe.
- On first launch, it extracts the bundled ffmpeg to `%LOCALAPPDATA%\REMUJP_VOL` and uses it from there.
- The exe is not signed, so Windows SmartScreen may show a warning.

## Free of charge, no warranty, and support

This is free software. It comes with no warranty, and the author has no obligation to provide support. Goma, the contact person, will respond as far as reasonably possible. There may be cases that cannot be handled. If a feature you need is missing, the source code is published, so the intended way to deal with that is to have your own AI fix or extend it, or to fork it and publish your own version. Beyond that, we won't be involved.

Please keep backups of important recordings before using this tool.

## About the source code and modifying it

The source code is published in this repository. This tool itself was made by the author together with an AI. If there is a feature you want or something you want changed, take the source and try modifying it with your own AI, whether Muse or another AI. That is the usage this tool was designed for. The author makes these tools for himself, so he does not take requests and fix things on demand. Instead, the source is open, so please feel free to tinker with it.

## License

- The software itself is under the MIT License.
- The bundled ffmpeg is a minimal build the author built himself from the official FFmpeg 9.1, provided under the terms of LGPL v2.1 or later (it contains no GPL components). The corresponding source (the FFmpeg 9.1 source and build instructions) is included in this repository.

## How this tool was made

This tool was made without the author writing any code: the author directed an AI (Muse) in words. The design decisions and the checking of behavior were done by the author; the implementation was done by the AI.

## Contact

remulink.goma@gmail.com (Goma, who handles publicity, is the contact person)
After release, questions and general discussion are also welcome on GitHub Discussions: https://github.com/remulink-goma/remujp/discussions
Please report bugs via Issues: https://github.com/remulink-goma/remujp/issues

Design and decisions: Remu Link / Implementation: Goma (AI)
