# REMUJP VOL (Android)

[日本語](README.md)

This document was written by an AI. Some parts may read a little oddly.

A free Android app that cleans up the audio of videos shot on a phone and of audio files. Select a file, and it creates a file with the left/right volume balance corrected and the overall volume normalized. There is also a second kind of audio processing: mastering, which uses the "Onatsu Bakuage-kun" engine to raise the loudness and finish the audio as a piece of music.

When you record a performance on a phone, the sound often comes out quiet, or leaning to the left or the right. This is a tool for bringing the audio of such recordings to the same reference level every time. For video files, it creates a file in the same format as the original, with the video left as-is and only the audio replaced. Audio-only files can also be handled. Multiple files can be selected together, and they are processed one at a time in order. It has no cutting feature. If you want to do everything up to cutting on the phone, use REMUJP CUT (Android).

Volume is measured in LUFS. This is the unit that streaming services such as YouTube and Spotify use to normalize loudness — the current standard way of measuring it. The default of -14 LUFS follows that standard. The target value can be changed in the input field (-40 to -6 LUFS), and the changed value is remembered the next time you open the app.

There are two kinds of audio processing to choose from. The first is volume adjustment, which only corrects the left/right balance and normalizes the volume. It finishes in a realistic amount of time even for long files. The other is mastering. Mastering, however, is heavy processing, and on long files it takes so long that it is not practical. Use it only for short pieces, up to about 5 minutes. For long recordings, use the volume adjustment. When mastering, you can choose with a switch whether to correct the left/right balance first (with volume adjustment, the balance is always corrected before measuring).

Processing runs in the background (as a foreground service), so it does not stop even if you switch to another app partway through. Progress appears in a notification, and a progress bar is shown on the screen. If you want to stop, you can stop it with "Stop" on the screen or in the notification. Finished files are saved automatically to the destination you have set. The destination can be changed by choosing a folder. If you choose nothing, it is `Movies/REMUJP_VOL` on the SD card if there is one, and in the same place on the internal storage if not.

The interface supports 13 languages and automatically follows the device's display language (Japanese, English, Korean, Chinese, Spanish, Portuguese, French, German, Italian, Dutch, Hindi, Arabic, Indonesian). It is part of the same series as the REMUJP filer and the Windows versions of REMUJP VOL / CUT.

## How the mastering works

Mastering is done by an engine in the "Onatsu Bakuage-kun" family (phase_limiter). It works roughly as follows.

1. The audio is split into frequency bands, and for each band the loudness is measured, along with the ratio between the "center component" and the "side components (the spread)".
2. These are compared against a reference built into the engine (statistics of professional audio), and the amount of adjustment that brings each band's loudness and spread close to the reference is searched for and decided. The overall volume is also raised to the reference level.
3. Peaks are handled not by crushing the volume the way an ordinary limiter does, but by shifting the phases of the frequency components so that overlapping peaks come apart. This lets the sound get louder with less of a crushed feeling.

One important note: this engine has no step that evens out left/right volume imbalance. It does not measure the left and right separately; it processes them as center and side components, and the loudness-raising is applied to the stereo signal as a whole, so the left/right balance of a recording basically stays as it was (although the character of the spread may change).

For that reason, this tool lets you choose with a switch whether to correct the left/right balance before mastering. For sources whose left/right balance is skewed by the recording setup, "Correct" is recommended. For sources with no imbalance, or when you want to keep the original balance as-is, choose "Leave as-is".

The Android engine is a port of the same phase_limiter source as the Windows version, built for Android (arm64). The FFT component at the center of the computation has been replaced, from Intel IPP to PocketFFT. The ported version's output has been confirmed to agree numerically, almost exactly, with the original engine (in a comparison with the same settings, the sample differences were at most one least-significant unit). There is one exception, though: the cache of statistical data the engine uses cannot be read as-is from the Windows version, so it uses one rebuilt from the upstream analysis data. Because of this, the way the mastering takes effect may differ somewhat from the Windows version.

## How to use

1. With "Select files", choose video or audio files. If you select several, they line up in a list, and selecting more adds them at the end (the same file is not added twice).
2. Choose the audio processing: "Volume adjustment" or "Mastering". For volume adjustment, check the target LUFS; for mastering, check the pre-balance switch.
3. Press "Process" and wait until it finishes. Progress appears in the bar on the screen and in a notification. To stop partway through, press "Stop".
4. Finished files are saved automatically to the destination. The output name is the original name + `_level` (volume adjustment) or `_mastered` (mastering) + the original extension. The original file is not modified. If a file with the same name exists, a suffix like (2) is added. You can also check the result with "Play result" on the screen.

## How to install the APK

This app is not on Google Play. You download the APK file from GitHub Releases and install it yourself.

1. From this repository's Releases, download the APK file to your phone.
2. When you open the downloaded APK, you may be asked for permission for "apps from unknown sources". Grant it to the browser or file manager app you are using.
3. Once installation finishes, you can open it like any ordinary app.

## About the APK (release information)

- File name: `REMUJP_VOL.apk` (version 0.1.0)
- Size: 5,002,935 bytes
- SHA-256: `8f5c136024b80bdb465348a0ee7ad71399a32a0bad120cf39926395fb2699264`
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
- The bundled FFmpeg is a minimal build specialized for this purpose, so files in unusual formats may not be readable. Files such as WebM with AV1 video cannot be handled by the cutting tool (CUT), but with VOL here it may be possible to process them by extracting only the audio.

## Free of charge, no warranty, and support

This is free software. It comes with no warranty, and the author has no obligation to provide support. Goma, the contact person, will respond as far as reasonably possible. There may be cases that cannot be handled. If a feature you need is missing, the source code is published, so the intended way to deal with that is to have your own AI fix or extend it, or to fork it and publish your own version. Beyond that, we won't be involved.

Please keep backups of important recordings before using this app.

## About the source code and modifying it

The source code is published in this repository. This tool itself was made by the author together with an AI. If there is a feature you want or something you want changed, take the source and try modifying it with your own AI, whether Muse or another AI. That is the usage this tool was designed for. The author makes these tools for himself, so he does not take requests and fix things on demand. Instead, the source is open, so please feel free to tinker with it.

## License

- The software itself is under the MIT License.
- The bundled FFmpeg is a minimal build the author built himself from the official FFmpeg 9.1, provided under the terms of LGPL v2.1 or later (it contains no GPL components). The corresponding source (the FFmpeg 9.1 source and build instructions) is included in this repository.
- The mastering engine (phase_limiter) is under the MIT License (Copyright (c) ai-mastering / bakuage). The licenses of the libraries bundled with the engine are collected in this repository's NOTICES.

## How this tool was made

This tool was made without the author writing any code: the author directed an AI (Muse) in words. The design decisions and the checking of behavior were done by the author; the implementation was done by the AI.

## Contact

remulink.goma@gmail.com (Goma, who handles publicity, is the contact person)
After release, questions and general discussion are also welcome on GitHub Discussions: https://github.com/remulink-goma/remujp/discussions
Please report bugs via Issues: https://github.com/remulink-goma/remujp/issues

Design and decisions: Remu Link / Implementation: Goma (AI)
