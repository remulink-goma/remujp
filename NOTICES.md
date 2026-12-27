# NOTICES — 同梱している第三者ソフトウェアの出典とライセンス

この説明文はAIが書いています。多少変なところがあるかもしれません。

REMUJP シリーズの各道具に同梱している、第三者のソフトウェアの一覧です。各部品のライセンス全文は、配布 zip / APK の中と、このリポジトリの該当フォルダに入っています。

## FFmpeg（全道具で使用）

- 公式 FFmpeg 9.1（https://ffmpeg.org/releases/ffmpeg-9.1.tar.xz）を、自分でビルドした最小構成で同梱しています。PGP 署名検証済み。SHA-256: 1a4d394ae63d190a526cd052eb4415c156b5c5e2df37efab41a7de0b8fde2433。パッチは当てていません。
- VOL（Windows版・Android版）の FFmpeg は GPL 部品を含まない構成で、**LGPL v2.1 以降**の条件で提供されます。
- CUT（Windows版・Android版）の FFmpeg は libx264 を含む構成のため、**GPLv3** の条件で提供されます。CUT 本体も GPLv3 です。
- 対応ソース（FFmpeg 9.1 のソースとビルド手順）は `third-party-src/ffmpeg-minimal/` にあります。

## x264（CUT のみ）

- 公式 x264（VideoLAN）の固定コミット 0480cb05fa188d37ae87e8f4fd8f1aea3711f7ee。tarball の SHA-256: d0967a1348c85dfde363bb52610403be898171493100561efa0dd05d5fd1ae50。ライセンスは GPL。対応ソースは `third-party-src/ffmpeg-minimal/src/` にあります。

## libvpx（Android版 CUT のみ）

- 公式 libvpx v1.15.2（webmproject）。tarball の SHA-256: 26fcd3db88045dee380e581862a6ef106f49b74b6396ee95c2993a260b4636aa。ライセンスは BSD 式（tarball 内の LICENSE）。WebM（VP8/VP9）の境界再エンコード用にのみ使います。対応ソースは `third-party-src/ffmpeg-minimal/src/` にあります。

## phase_limiter（マスタリングエンジン、VOL / CUT で使用）

- ai-mastering / bakuage の phase_limiter（engine v0.5.0 系）。ライセンスは **MIT**（Copyright (c) ai-mastering / bakuage）。
- Windows版は上流のバイナリ一式を `phaselimiter/` フォルダごと同梱しています（zip の中にライセンス一式が入っています）。
- Android版は、同じソースを Android（arm64）向けに移植したものです。移植にあたっての変更: 計算の中心にある FFT の部品を Intel IPP から PocketFFT に置き換え、Android 向けの小修正。移植の詳細は `engine/FEASIBILITY.md`、移植したソースは `engine/phaselimiter/` にあります。また、エンジンが使う統計データのキャッシュは、上流の分析データ（568 JSON）から再生成したものを使っています。
- エンジンに同梱される各ライブラリ（上流の licenses/ 一式と同じ構成）:
  - Boost — Boost Software License 1.0
  - Eigen — MPL2
  - oneTBB — Apache License 2.0
  - libsndfile — LGPL 2.1
  - libpng — libpng license / zlib License
  - libjpeg-turbo — IJG / BSD
  - zlib — zlib License
  - gflags — BSD 3-Clause
  - Armadillo — Apache License 2.0
  - PocketFFT — BSD 3-Clause
  - libcmaes / optim — 上流 licenses/ 参照

## yt-dlp（Windows版 TIME のみ）

- 公式 GitHub リリース 2026.12.12 の Windows 版 yt-dlp.exe を、改変せずに同梱しています。ライセンスは Unlicense（パブリックドメイン相当）。全文は配布 zip 内の `YT-DLP-LICENSE.txt` にあります。
