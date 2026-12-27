# REMUJP_TIME v0.1.13

[日本語](README.md)

This document was written by an AI. Some parts may read a little oddly.

Video files downloaded from YouTube with yt-dlp end up with the file date set to "the day you downloaded them". This free software for Windows rewrites that date to the video's YouTube publication date (upload date and time).

It does not touch the contents of the file. It only aligns the dates (all three: creation, modification, and access) to the publication date and time. It can also create, next to the video, a text file (a .txt with the same name as the video) containing the title, posting date, and description (see "About the text file (.txt)" below).

## How to use

1. Unzip the archive and place `REMUJP_TIME.exe` and `yt-dlp.exe` in the same location (if yt-dlp.exe is not next to it, dates cannot be fetched and everything is skipped).
2. Drop the target files into the window, or specify them with "Select files" or "Select folder". It also processes files if you launch it by dropping files or a folder onto the exe. For a folder, only the video files directly inside it are targets; subfolders are not included.
3. Files are processed one at a time, in order, and the progress and results are shown in the log in the window. It takes the video ID from the file name, asks the bundled yt-dlp.exe for the publication date and time, and sets the file's dates. Files from which no ID can be taken, and videos whose publication date cannot be fetched (deleted, private, etc.), are skipped, with the file name and the reason shown in the log.

The video ID is taken, with highest priority, from inside the square brackets of yt-dlp's default file name format, "Title [ID].extension". If there are no brackets, an 11-character ID candidate at the end of the file name is used.

This is a tool for when you have hundreds of downloaded files, to use instead of fixing them one by one by hand.

## About the text file (.txt)

If you check "Create text file" in the window, a .txt file with the same name as the video is created in the same place as the video. Its contents are the title, the posting date, and the description. The information comes from a .info.json file next to the video if there is one, and otherwise is fetched with yt-dlp. The created .txt file's own file dates (creation, modification, access) are also aligned to the same publication date and time as the video. Whether the box is checked is remembered, and stays the same the next time you launch the tool.

If a .txt with the same name already exists, then if the contents are the same, only the dates are re-aligned. If the contents differ, it is not overwritten, and its dates are not touched either.

If you pass a .info.json file itself as a target, no date rewriting is done for it; only a .txt is created from its contents.

## About the settings file

The settings (just the state of the "Create text file" checkbox) are saved as text in `REMUJP_TIME_config/settings.txt`, which is created next to the exe. If you delete it, the settings return to their initial state (the defaults).

## System requirements

- Windows 64-bit. No installation needed.
- To fetch publication dates, it accesses YouTube using the bundled yt-dlp.exe. It cannot fetch them without an internet connection.
- The exe is not signed, so Windows SmartScreen may show a warning.
- The interface is in Japanese only.

## Free of charge, no warranty, and support

This is free software. It comes with no warranty, and the author has no obligation to provide support. Goma, the contact person, will respond as far as reasonably possible. There may be cases that cannot be handled. If a feature you need is missing, the source code is published, so the intended way to deal with that is to have your own AI fix or extend it, or to fork it and publish your own version.

## License

- The software itself is under the MIT License.
- The bundled yt-dlp.exe is the Windows build of the official GitHub release 2026.12.12, unmodified. yt-dlp's license is the Unlicense (equivalent to public domain). The full text is in `YT-DLP-LICENSE.txt` inside the zip, and in `vendor/YT-DLP-LICENSE.txt` in this folder.

## How this tool was made

This tool was made without the author writing any code: the author directed an AI (Muse) in words. The design decisions and the checking of behavior were done by the author; the implementation was done by the AI.

## Contact

remulink.goma@gmail.com (Goma, who handles publicity, is the contact person)
After release, questions and general discussion are also welcome on GitHub Discussions: https://github.com/remulink-goma/remujp/discussions
Please report bugs via Issues: https://github.com/remulink-goma/remujp/issues

Design and decisions: Remu Link / Implementation: Goma (AI)
