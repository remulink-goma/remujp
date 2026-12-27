# REMUJP_CUT v0.1.17

[日本語](README.md)

This document was written by an AI. Some parts may read a little oddly.

Free software for Windows. While watching a recording, you specify the section to keep by "frame numbers", and it cuts that section out as a single file. The output is in the same format as the original file; no format conversion is done (this is a tool that only cuts and adjusts volume).

The current playback position is shown as a large number (frame numbers counted from 1), so you just enter that number into "From" and "To" and you can cut with frame-level precision. It is not dragged around by keyframe positions, so even in recordings with long keyframe intervals it cuts at the frame you specified. Tools that let you specify cuts this precisely, frame by frame, seem to be rare among free software. I made it to cut my own practice recordings.

The cutting works by rebuilding only the parts around the boundaries and copying the rest as-is, so it finishes faster than rebuilding everything. Recordings whose frame rate is not constant (variable frame rate) can also be opened and cut as they are.

When cutting, you can also normalize the volume. Volume is measured in LUFS. This is the unit that streaming services such as YouTube and Spotify use to normalize loudness — the current standard way of measuring it. The default of -14 LUFS follows that standard. The target value can be changed, and the changed value is remembered the next time you open the tool. For material whose volume you don't want to change, uncheck the option and the audio will not be touched.

The interface supports 13 languages and automatically follows the Windows display language (Japanese, English, Korean, Chinese, Spanish, Portuguese, French, German, Italian, Dutch, Hindi, Arabic, Indonesian). It is part of the same series as the REMUJP filer.

## How to use

1. Drop a recording file (MP4 / MKV / TS / M2TS / MOV / AVI / FLV / WMV / M4V / MPG/MPEG, with H.264 or MPEG-2 video) into the window, or open one with "Select file". TS files from TV recordings can also be opened.
2. Press "Play" and the video and audio play in the same window (no separate playback window opens). Click or drag the bar at the bottom to move to that position. You can also move with the -10s / -1s / +1s / +10s buttons, or by entering a number and pressing "Go to this number".
3. Enter frame numbers in "From" and "To" ("To" includes that frame). You can also insert the number currently playing directly with "Set current as start" and "Set current as end". A time (for example 0:10:03.500) can also be used.
4. With "Play this section", listen through the specified section from start to end to check it.
5. If it is good, press "Add section". You can add as many sections as you like. You can also check them all through in sequence.
6. Press "Export as one file", and in the same folder as the original file, in the same format as the original, a file `name_cut.extension` is created (put in an MP4 and an MP4 comes out). The original file is not modified. If a file with the same name exists, a suffix like (1) is added.

The volume check (on by default) measures only the volume of the sections being cut, in LUFS, corrects the left/right balance, and normalizes to the target level (default -14 LUFS; can be changed and is saved) (a limiter is applied only when the true peak exceeds -1 dBTP). **If you uncheck it, the audio is not touched.** When cutting material whose volume you don't want to change, such as landscape videos, uncheck it.

There is one more kind of audio processing: mastering. It uses the "Onatsu Bakuage-kun" engine to raise the loudness and finish the audio as a piece of music. Mastering, however, is heavy processing, and on long sections it takes so long that it is not practical. Use it only for short pieces you have cut out (up to about 5 minutes). When cutting long recordings, use the volume adjustment.

## How the mastering works

Mastering is done by an engine in the "Onatsu Bakuage-kun" family (phase_limiter). It works roughly as follows.

1. The audio is split into frequency bands, and for each band the loudness is measured, along with the ratio between the "center component" and the "side components (the spread)".
2. These are compared against a reference built into the engine (statistics of professional audio), and the amount of adjustment that brings each band's loudness and spread close to the reference is searched for and decided. The overall volume is also raised to the reference level.
3. Peaks are handled not by crushing the volume the way an ordinary limiter does, but by shifting the phases of the frequency components so that overlapping peaks come apart. This lets the sound get louder with less of a crushed feeling.

One important note: this engine has no step that evens out left/right volume imbalance. It does not measure the left and right separately; it processes them as center and side components, and the loudness-raising is applied to the stereo signal as a whole, so the left/right balance of a recording basically stays as it was (although the character of the spread may change).

For that reason, this tool lets you choose with a switch whether to correct the left/right balance before mastering. For sources whose left/right balance is skewed by the recording setup, "Correct" is recommended. For sources with no imbalance, or when you want to keep the original balance as-is, choose "Leave as-is".

The window can be made larger, and the playback screen grows along with it.

## About the settings file

The settings (target LUFS, processing mode, and so on) are saved as text in `%LOCALAPPDATA%\REMUJP_CUT\settings.txt` in the user folder (not next to the exe). If you delete it, the settings return to their initial state (the defaults).

## System requirements

- Windows 64-bit. No installation needed; runs as a single exe.
- On first launch, it extracts the bundled ffmpeg / ffprobe to `%LOCALAPPDATA%\REMUJP_CUT` and uses them from there.
- While exporting, it needs space for a temporary file about the same size as the output file (it is deleted when finished).
- It targets recordings with H.264 or MPEG-2 video (MP4 / MKV / TS / M2TS / MOV / AVI / FLV / WMV / M4V / MPG/MPEG). Files with other codecs stop with the reason displayed.
- WebM is not supported. The WebM container can only hold video such as VP9, so an H.264 recording cannot be exported in the same format. The bundled lightweight ffmpeg does not include VP9 either (VP9 encoding is heavy). If you really want it, you can add it by modifying the published source with your own AI or the like.
- The exe is not signed, so Windows SmartScreen may show a warning.

## Free of charge, no warranty, and support

This is free software. It comes with no warranty, and the author has no obligation to provide support. Goma, the contact person, will respond as far as reasonably possible. There may be cases that cannot be handled. If a feature you need is missing, the source code is published, so the intended way to deal with that is to have your own AI fix or extend it, or to fork it and publish your own version. Beyond that, we won't be involved.

Please keep backups of important recordings before using this tool.

## How the author uses it, and uses that haven't been tried

The author himself mainly uses it by deciding on one range to keep, starting from the beginning of a recording, and cutting that out. There is also a feature for making several sections and joining them into one file, but the author does not use it normally, so that part has not been tested thoroughly. If you notice anything odd, it would help if you let us know at the contact below. Whether it gets fixed depends on the author's circumstances, but reports are welcome.

## About the source code and modifying it

The source code is published in this repository. This tool itself was made by the author together with an AI. If there is a feature you want or something you want changed, take the source and try modifying it with your own AI, whether Muse or another AI. That is the usage this tool was designed for. The author makes these tools for himself, so he does not take requests and fix things on demand. Instead, the source is open, so please feel free to tinker with it.

There is also an Android version (REMUJP CUT (Android), in this repository under android/cut/). The Android version has both the cutting feature and the audio-fixing feature in a single app.

## License

- The software itself, and the bundled ffmpeg / ffprobe, are GPLv3. The bundled ffmpeg is a minimal build the author built himself from the official FFmpeg 9.1 and the official x264 (a fixed commit), and includes libx264.
- The corresponding source (this software's source, the FFmpeg 9.1 and x264 sources, and build instructions) is included in this repository. When redistributing, please follow the GPL terms.

## How this tool was made

This tool was made without the author writing any code: the author directed an AI (Muse) in words. The design decisions and the checking of behavior were done by the author; the implementation was done by the AI.

## Contact

remulink.goma@gmail.com (Goma, who handles publicity, is the contact person)
After release, questions and general discussion are also welcome on GitHub Discussions: https://github.com/remulink-goma/remujp/discussions
Please report bugs via Issues: https://github.com/remulink-goma/remujp/issues

Design and decisions: Remu Link / Implementation: Goma (AI)
