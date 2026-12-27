# REMUJP CUT (Android)

[日本語](README.md)

This document was written by an AI. Some parts may read a little oddly.

Free software for Android that does everything in a single app: cut a video shot on a phone, right there, fix its audio, and save it. It is a tool for removing the step of moving the video to a PC before editing it.

The flow is a single line: "open a video → decide the sections to keep → fix the audio → finish". Sections are specified by frame numbers, so you can pin down "from here" and "to here" exactly, as numbers. For the audio, you choose from three options: leave as-is, volume adjustment, or mastering. Mastering uses the "Onatsu Bakuage-kun" engine to raise the loudness and finish the audio as a piece of music. With this one app, you can go from recording a performance on your phone all the way to a form you can upload to a video site as-is.

The cutting works by rebuilding only the parts around the boundaries and copying the rest as-is, so it finishes faster than rebuilding everything. The output is in the same format as the original file; no format conversion is done. Recordings whose frame rate is not constant (variable frame rate) can also be opened and cut as they are.

The interface supports 13 languages and automatically follows the device's display language (Japanese, English, Korean, Chinese, Spanish, Portuguese, French, German, Italian, Dutch, Hindi, Arabic, Indonesian). It is part of the same series as the REMUJP filer and the Windows versions of REMUJP CUT / VOL. On Windows, CUT (cutting) and VOL (fixing audio) are two separate tools, but the Android CUT has both in this single app. If you only want to fix the audio, then if you register no sections the whole file is the target as it is; and if you prefer a tool for audio only, there is also REMUJP VOL (Android).

## How to use

1. Open a video with "Select file". Right after opening, the whole video is in a selected state.
2. **Cut (step 1)**: While playing, bring "From here" and "To here" to the current playback position to set the ends of a section. The current selection is shown as a blue band with frame numbers, and the numbers can also be typed in by hand for fine adjustment. With "Play selection", you can play just the selected range to check it. If it is good, register it with "Add section". You can add as many sections as you like. If you tap a registered section, its numbers come back and it is cued up. **If you register no sections at all, the whole video is the target** (you can also use it to fix only the audio, without cutting).
   - The sections you decide are remembered by the app, for that video. When you open the same video again, if the file can be confirmed to be the same one, the previous sections come back. If you delete all the sections, the record is deleted too.
3. **Fix the audio (step 2)**: Choose from three options.
   - **Leave as-is**: the audio is not touched. For material whose volume you don't want to change, such as landscape videos, use this.
   - **Volume adjustment**: after correcting the left/right balance, the overall volume is normalized to the target level. Volume is measured in LUFS. This is the unit that streaming services such as YouTube and Spotify use to normalize loudness — the current standard way of measuring it. The default of -14 LUFS follows that standard. The target can be changed within -40 to -6 LUFS, and the changed value is remembered the next time you open the app.
   - **Mastering**: raises the loudness with the "Onatsu Bakuage-kun" engine. Before that, you can choose with a switch whether to correct the left/right balance (this switch appears only when mastering is selected). The processing is heavy, so use it only for short pieces (up to about 5 minutes).
4. **Finish**: Press the button fixed at the bottom of the screen, and the sections are joined, the chosen audio processing is applied, and a single file in the same format as the original is created. Processing runs in the background (as a foreground service), so it does not stop even if you switch to another app partway through. The notification shows which stage it is in and the progress. If you want to stop, you can stop it with "Stop" on the screen or in the notification (no half-made file is left behind).
5. Finished files are saved automatically to the destination you have set. The output name is the original name + (`_cut` only when you registered sections and cut) + (`_level` for volume adjustment, `_mastered` for mastering) + the original extension. The original file is not modified. If a file with the same name exists, a suffix like (2) is added. "Play result" on the screen opens it in the device's player. "Save result" is for exporting it again to a different place.

The destination can be changed by choosing a folder. If you choose nothing, it is `Movies/REMUJP_CUT` on the SD card if there is one, and in the same place on the internal storage if not. If the destination you chose has become unusable, the file is exported to a different destination, and that fact is shown in the completion display.

## How the mastering works

Mastering is done by an engine in the "Onatsu Bakuage-kun" family (phase_limiter). It works roughly as follows.

1. The audio is split into frequency bands, and for each band the loudness is measured, along with the ratio between the "center component" and the "side components (the spread)".
2. These are compared against a reference built into the engine (statistics of professional audio), and the amount of adjustment that brings each band's loudness and spread close to the reference is searched for and decided. The overall volume is also raised to the reference level.
3. Peaks are handled not by crushing the volume the way an ordinary limiter does, but by shifting the phases of the frequency components so that overlapping peaks come apart. This lets the sound get louder with less of a crushed feeling.

One important note: this engine has no step that evens out left/right volume imbalance. It does not measure the left and right separately; it processes them as center and side components, and the loudness-raising is applied to the stereo signal as a whole, so the left/right balance of a recording basically stays as it was (although the character of the spread may change).

For that reason, this tool lets you choose with a switch whether to correct the left/right balance before mastering. For sources whose left/right balance is skewed by the recording setup, "Correct" is recommended. For sources with no imbalance, or when you want to keep the original balance as-is, choose "Leave as-is".

The Android engine is a port of the same phase_limiter source as the Windows version, built for Android (arm64). The FFT component at the center of the computation has been replaced, from Intel IPP to PocketFFT. The ported version's output has been confirmed to agree numerically, almost exactly, with the original engine (in a comparison with the same settings, the sample differences were at most one least-significant unit). There is one exception, though: the cache of statistical data the engine uses cannot be read as-is from the Windows version, so it uses one rebuilt from the upstream analysis data. Because of this, the way the mastering takes effect may differ somewhat from the Windows version.

## How to install the APK

This app is not on Google Play. You download the APK file from GitHub Releases and install it yourself.

1. From this repository's Releases, download the APK file to your phone.
2. When you open the downloaded APK, you may be asked for permission for "apps from unknown sources". Grant it to the browser or file manager app you are using.
3. Once installation finishes, you can open it like any ordinary app.

## About the APK (release information)

- File name: `REMUJP_CUT.apk` (version 0.1.0)
- Size: 12,158,744 bytes
- SHA-256: `3647129c4631264f48e814fab0d715f72f8497417daf61838c5078f2620f4e34`
- Signing certificate fingerprint (SHA-256): `7A:3E:4F:D2:E1:F7:3B:AA:A7:34:12:B8:70:28:1E:17:50:BC:6C:B8:62:E2:99:92:54:05:1A:BD:CB:FF:79:08:7`
  (Future updates will always be signed with the same key. An APK whose fingerprint differs from this was signed with a different key.)
- Supported Android: Android 8.0 (API 26) or later, arm64 devices
- Permissions the app uses, and why:
  - Foreground service (data sync): to keep processing running in the background
  - Posting notifications: to report progress and completion
  - Wake Lock: so the device does not fall asleep and stop during processing
  - Writing to storage (up to Android 9): to write finished files to the destination
- How to update: when a new version comes out, download the new APK from Releases and install it over the old one. There is no automatic updating.
- When installing, a warning about "apps from unknown sources" may appear. This always appears for apps installed from outside Google Play, and cannot be avoided. Whether to install is your own responsibility.

## System requirements

- Android 8.0 or later (arm64 devices). It is designed with the assumption that you will handle videos shot on the phone as they are.
- It targets videos with H.264 / MPEG-2 / VP8 / VP9 video (WebM can also be opened). Files with other codecs stop with the reason displayed.
- Files with AV1 video are not supported. If you only want to fix the audio of an AV1 file, it may be possible to process it with REMUJP VOL (Android).

## Free of charge, no warranty, and support

This is free software. It comes with no warranty, and the author has no obligation to provide support. Goma, the contact person, will respond as far as reasonably possible. There may be cases that cannot be handled. If a feature you need is missing, the source code is published, so the intended way to deal with that is to have your own AI fix or extend it, or to fork it and publish your own version. Beyond that, we won't be involved.

Please keep backups of important recordings before using this app.

## About the source code and modifying it

The source code is published in this repository. This tool itself was made by the author together with an AI. If there is a feature you want or something you want changed, take the source and try modifying it with your own AI, whether Muse or another AI. That is the usage this tool was designed for. The author makes these tools for himself, so he does not take requests and fix things on demand. Instead, the source is open, so please feel free to tinker with it.

## License

- The software itself, and the bundled FFmpeg / ffprobe, are GPLv3. The bundled FFmpeg is a minimal build the author built himself from the official FFmpeg 9.1 and the official x264 (a fixed commit), plus libvpx for WebM, and includes libx264.
- The corresponding source (this software's source, the FFmpeg 9.1 and x264 sources, and build instructions) is included in this repository. When redistributing, please follow the GPL terms.
- The mastering engine (phase_limiter) is under the MIT License (Copyright (c) ai-mastering / bakuage). The licenses of the libraries bundled with the engine, and of libvpx, are collected in this repository's NOTICES.

## How this tool was made

This tool was made without the author writing any code: the author directed an AI (Muse) in words. The design decisions and the checking of behavior were done by the author; the implementation was done by the AI.

## Contact

remulink.goma@gmail.com (Goma, who handles publicity, is the contact person)
After release, questions and general discussion are also welcome on GitHub Discussions: https://github.com/remulink-goma/remujp/discussions
Please report bugs via Issues: https://github.com/remulink-goma/remujp/issues

Design and decisions: Remu Link / Implementation: Goma (AI)
