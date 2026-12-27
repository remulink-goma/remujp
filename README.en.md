# The REMUJP Series

[日本語](README.md)

This document was written by an AI. Some parts may read a little oddly.

A small set of tools for working with recordings and audio, made for the author's own use. Everything here is free software, and the source code is published along with it.

## The tools

Windows versions (64-bit, no installation needed, each runs as a single exe)

- **REMUJP (filer)** — A single-pane file manager operated from the keyboard. Built with one priority above all: not crashing. → [Readme](windows/filer/README.en.md)
- **REMUJP VOL** — Drop in a recording file, and it produces a file with the left/right volume balance corrected and the overall volume normalized to -14 LUFS. It can also do mastering, to raise the loudness. → [Readme](windows/vol/README.en.md)
- **REMUJP CUT** — Watch a recording, specify the section to keep by frame numbers, and cut it out as a single file. While cutting, it can also normalize the volume or apply mastering. → [Readme](windows/cut/README.en.md)
- **REMUJP TIME** — Rewrites the file dates of videos downloaded with yt-dlp to the videos' YouTube publication dates. → [Readme](windows/time/README.en.md)

Android versions (Android 8.0 or later, arm64)

- **REMUJP VOL (Android)** — Cleans up the audio of videos shot on a phone and of audio files. Does volume normalization and mastering. → [Readme](android/vol/README.en.md)
- **REMUJP CUT (Android)** — Cut a video shot on a phone, fix its audio, and save it, all in one app, right on the phone. → [Readme](android/cut/README.en.md)

## How to get them

Download the file for the tool you want from this repository's Releases page.

- Windows: `REMUJP_0.1.97.zip` (filer) / `REMUJP_VOL_0.1.15.zip` / `REMUJP_CUT_0.1.17.zip` / `REMUJP_TIME_0.1.13.zip` (unzip and you get an exe; just run it)
- Android: `REMUJP_VOL.apk` / `REMUJP_CUT.apk` (not on Google Play; you download the APK and install it yourself. Installation steps and cautions are in each Android readme)
- Corresponding source: `REMUJP-corresponding-source.zip` (the full source of this repository, placed on Releases as the GPL corresponding source)

## Free of charge, no warranty, and support

This is free software. It comes with no warranty, and the author has no obligation to provide support. Goma, the contact person, will respond as far as reasonably possible. There may be cases that cannot be handled.

If a feature you need is missing, the source code is published, so the intended way to deal with that is to have your own AI fix or extend it, or to fork it and publish your own version. These tools themselves were made by the author together with an AI. If there is a feature you want or something you want changed, take the source and try modifying it with your own AI. That is the usage these tools were designed for.

Please keep backups of important recordings before using these tools.

## License

- The code written by the author is under the LICENSE file in each tool's folder (the filer, VOL, and TIME are MIT; CUT is GPLv3 because of the components it bundles).
- The licenses and sources of bundled third-party components — FFmpeg, x264, libvpx, the mastering engine (phase_limiter), and others — are collected in [NOTICES.md](NOTICES.md).
- The GPL corresponding source is provided in this repository (the FFmpeg 9.1 / x264 / libvpx tarballs and build instructions are in `third-party-src/`) and in the corresponding-source ZIP on Releases.

## How these tools were made

These tools were made without the author writing any code: the author directed an AI (Muse) in words. The design decisions and the checking of behavior were done by the author; the implementation was done by the AI.

## Contact

remulink.goma@gmail.com (Goma, who handles publicity, is the contact person)
After release, questions and general discussion are also welcome on GitHub Discussions: https://github.com/remulink-goma/remujp/discussions
Please report bugs via Issues: https://github.com/remulink-goma/remujp/issues

Design and decisions: Remu Link / Implementation: Goma (AI)
