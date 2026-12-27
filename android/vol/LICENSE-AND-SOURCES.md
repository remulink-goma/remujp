# REMUJP VOL (Android試作) — ライセンスと出典

この試作 APK には次の第三者ソフトウェアが含まれます。

## phase_limiter (マスタリングエンジン)

- ai-mastering/phaselimiter (engine v0.5.0, upstream HEAD fce6f4e) の Android arm64 移植。
- ライセンス: MIT License (Copyright (c) ai-mastering / bakuage)。全文はエンジン同梱の
  `licenses/` 一式とリポジトリの LICENSE を参照。
- 移植にあたっての変更: DSP/FFT バックエンドを Intel IPP から PocketFFT (BSD 3-Clause)
  へ置換、Android (bionic) 向けの小修正。詳細は FEASIBILITY.md。
- 同梱ライブラリのライセンス (上流バンドルの licenses/ と同一構成):
  Boost (Boost Software License 1.0), Eigen (MPL2), oneTBB (Apache 2.0),
  libsndfile (LGPL 2.1), libpng (libpng license / zlib), libjpeg-turbo (IJG / BSD),
  zlib (zlib license), gflags (BSD 3-Clause), Armadillo (Apache 2.0),
  PocketFFT (BSD 3-Clause), libcmaes / optim (上流 licenses/ 参照)。

## FFmpeg (libffmpeg.so)

- FFmpeg 9.1 を NDK で arm64 ビルドしたもの。LGPL version 2.1 or later。
- GPL 部品は無効 (libx264 等は含まない)。有効な部品は REMUJP_VOL Windows版の
  同梱 ffmpeg と同じ構成 + volume フィルタ。
- ソース: https://ffmpeg.org/releases/ffmpeg-9.1.tar.xz

## sound_quality2_cache

- 上流 phaselimiter の analysis_data (568 JSON) から再生成したキャッシュ。
  Windows 製番キャッシュは Boost バイナリアーカイブの long サイズ違い (LLP64/LP64) で
  LP64 環境では読めないため。生成手順は FEASIBILITY.md に記載。
