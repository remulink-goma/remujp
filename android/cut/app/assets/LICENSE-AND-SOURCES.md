# REMUJP CUT (Android試作) — ライセンスと出典

個人用試作。公開・配布はしていない（Google Play / ADC 登録、支払い、本人確認、
アップロードは一切なし）。

CUT試作と VOL試作を1本に合わせた合体版。同梱物は両試作の合体になる。

- アプリ本体（`app/src/jp/remu/movie/`）と同梱 FFmpeg/libx264 を合わせた全体は
  **GPLv3 方向**で扱う。libx264 を含むため、もし将来配布するなら GPLv3 の条件
  （対応ソースの提供等）を満たすこと。

## FFmpeg (libffmpeg.so / libffprobe.so)

- FFmpeg 9.1 公式リリース https://ffmpeg.org/releases/ffmpeg-9.1.tar.xz
  PGP 署名検証済み（鍵指紋 FCF986EA15E6E293A5644F10B4322F04D67658D8）、
  SHA-256 1a4d394ae63d190a526cd052eb4415c156b5c5e2df37efab41a7de0b8fde2433。
  tarball は `../ffmpeg-minimal/src/` に保持（Windows 版と共通、未改変・パッチなし）。
- x264 公式 VideoLAN https://code.videolan.org/videolan/x264 固定コミット
  0480cb05fa188d37ae87e8f4fd8f1aea3711f7ee、tarball SHA-256
  d0967a1348c85dfde363bb52610403be898171493100561efa0dd05d5fd1ae50。
  同じく `../ffmpeg-minimal/src/` に保持。
- libvpx 公式 webmproject https://github.com/webmproject/libvpx v1.15.2 タグ
  tarball、SHA-256 26fcd3db88045dee380e581862a6ef106f49b74b6396ee95c2993a260b4636aa。
  同じく `../ffmpeg-minimal/src/` に保持。ライセンスは BSD 式（tarball 内 LICENSE）。
  WebM（VP8/VP9）の境界再エンコード用にのみ使う。
- FFmpeg の有効部品は合体分: CUT試作の構成（入力11形式+WebM・同形式出力・
  MPEG-2・concat・境界再エンコード用 libx264・mpegps/mpeg1system）に、
  VOL試作側の音量調整に要る loudnorm と volume フィルタを足したもの。
  部品リストの正本は `native/build-native.sh`。
- 第三者のビルド一式、配布バイナリ、コミュニティ製 FFmpegKit フォーク等は
  一切使っていない。ビルド手順は `native/build-native.sh`（フルビルド）と
  `native/rebuild-union.sh`（CUT のビルド済みツリーからの差分再構成）、
  `build-apk.sh`。

## phase_limiter (マスタリングエンジン, libphaselimiter.so)

- ai-mastering/phaselimiter (engine v0.5.0, upstream HEAD fce6f4e) の Android arm64 移植。
  VOL試作と同一バイナリ。
- ライセンス: MIT License (Copyright (c) ai-mastering / bakuage)。全文はエンジン同梱の
  `licenses/` 一式とリポジトリの LICENSE を参照。
- 移植にあたっての変更: DSP/FFT バックエンドを Intel IPP から PocketFFT (BSD 3-Clause)
  へ置換、Android (bionic) 向けの小修正。詳細は `../android-mastering-poc/FEASIBILITY.md`。
- 同梱ライブラリのライセンス (上流バンドルの licenses/ と同一構成):
  Boost (Boost Software License 1.0), Eigen (MPL2), oneTBB (Apache 2.0),
  libsndfile (LGPL 2.1), libpng (libpng license / zlib), libjpeg-turbo (IJG / BSD),
  zlib (zlib license), gflags (BSD 3-Clause), Armadillo (Apache 2.0),
  PocketFFT (BSD 3-Clause), libcmaes / optim (上流 licenses/ 参照)。

## sound_quality2_cache

- 上流 phaselimiter の analysis_data (568 JSON) から再生成したキャッシュ。
  Windows 製番キャッシュは Boost バイナリアーカイブの long サイズ違い (LLP64/LP64) で
  LP64 環境では読めないため。生成手順は `../android-mastering-poc/FEASIBILITY.md` に記載。
  **注意: 再生成キャッシュは Windows 製番キャッシュより小さい近傍モデルで、
  マスタリングの効き方が Windows版と多少違うことがある**（VOL試作からの継続事項）。

## ツールチェーン（ビルド用のみ、APK には入らない）

- Eclipse Temurin JDK 17（Adoptium 公式 API から取得）
- Android NDK r28b、commandlinetools、build-tools r34、platform-34
  （いずれも dl.google.com 公式配布。取得物と SHA-256 は `../android/toolchain/dl/` 参照）
- FFmpeg のライセンス文はソース tarball 内（COPYING.GPLv3 等）、x264 は GPLv2 以降
  （tarball 内 COPYING）。APK 内 assets にもこの記録のコピーを入れる。
