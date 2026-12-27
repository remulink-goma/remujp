# REMUJP (Filer) v0.1.97

[日本語](README.md)

This document was written by an AI. Some parts may read a little oddly.

A single-pane file manager (filer) operated from the keyboard. Free software for Windows.

The thing I cared about most in making it was "not crashing". Rather than adding new, flashy features, I prioritized it not stopping and not breaking in daily use.

## What it can do

- Listing files, copying, moving, deleting, renaming
- Marking with the space key (multiple selection), and batch operations on marked files
- Searching by file name, and operating from the search results
- Viewing text (V key) and editing in an editor (E key)
- ZIP compression and extraction (P key to pack, U key to unpack)
- Drag and drop (with Explorer and the like, in both directions)
- Switching drives, and moving back and forth through history
- The list is shown in multiple columns, and each column's width is decided automatically, per column, to fit the longest file name in that column. The columns are not all forced to the same width, so a column of only short names becomes narrow. Anything that doesn't fit in the window can be seen by scrolling sideways, and names are never cut off in the middle. Because every item is measured, there is a downside: on a slow machine the display can get heavy. Machines are mostly fast these days, so I decided that is acceptable and went with this approach (it can be turned off in the settings)
- The display language of the interface can be chosen from 13 languages (Japanese, English, and others)

Operation is centered on the keyboard. The main keys are things like J (down) / Z (up) / C (copy) / M (move), and hints for the current situation are shown at the bottom of the list screen.

## How to use

1. Just unzip the archive and run `REMUJP.exe`. No installation is needed.
2. Settings are saved next to the exe.

## About the settings files

Settings are saved as text files in a `REMUJP_config` folder created next to the exe. The main ones are:

- `filer.txt`: the main settings (the editor to use, the display language, the last opened folder, etc.)
- `display.txt`: sorting and display settings
- `jump.txt` / `launcher.txt` / `assoc.txt`: definitions for jump destinations, the launcher, and associations (these can be edited directly in a text editor)
- History and window positions are also saved in the same folder

If you delete the whole folder, the settings return to their initial state (the folder is recreated the next time you launch it). When moving to another PC, take this folder along with the exe and the settings move with it.

## System requirements

- Windows 64-bit.
- The exe is not signed, so Windows SmartScreen may show a warning.

## Free of charge, no warranty, and support

This is free software. It comes with no warranty, and the author has no obligation to provide support. Goma, the contact person, will respond as far as reasonably possible. There may be cases that cannot be handled. If a feature you need is missing, the source code is published, so the intended way to deal with that is to have your own AI fix or extend it, or to fork it and publish your own version.

Please keep backups of important files before operating on them.

## License

- This software is under the MIT License.

## How this tool was made

This tool was made without the author writing any code: the author directed an AI (Muse) in words. The design decisions and the checking of behavior were done by the author; the implementation was done by the AI.

## Contact

remulink.goma@gmail.com (Goma, who handles publicity, is the contact person)
After release, questions and general discussion are also welcome on GitHub Discussions: https://github.com/remulink-goma/remujp/discussions
Please report bugs via Issues: https://github.com/remulink-goma/remujp/issues

Design and decisions: Remu Link / Implementation: Goma (AI)
