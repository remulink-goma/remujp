# 最小FFmpeg 自前ビルド (2026-12-17)

公開版REMUJP_CUT / REMUJP_VOLへ同梱するための、対応ソースを自分で
完結できるFFmpeg。第三者のビルド一式・配布バイナリは使っていない。
パッチなし。外部ライブラリはCUTのlibx264のみ (zlib/iconvも無効)。

## ソース (src/ にそのまま保持)
- FFmpeg 9.1 公式リリース https://ffmpeg.org/releases/ffmpeg-9.1.tar.xz
  PGP署名検証済み。鍵指紋 FCF986EA15E6E293A5644F10B4322F04D67658D8
  (ffmpeg.org公式ページ記載と一致)。SHA-256
  1a4d394ae63d190a526cd052eb4415c156b5c5e2df37efab41a7de0b8fde2433
- x264 公式VideoLAN https://code.videolan.org/videolan/x264
  master固定コミット 0480cb05fa188d37ae87e8f4fd8f1aea3711f7ee (X264_BUILD 165)
  tarball SHA-256 d0967a1348c85dfde363bb52610403be898171493100561efa0dd05d5fd1ae50
  x264側に署名付きリリースは無いため、公式リポジトリ+固定コミット+ハッシュで固定。

## ビルド
`./build.sh` 一本 (自分で書いたもの。取得・検証・x264・CUT・VOLまで)。
環境: Ubuntu 24.04、x86_64-w64-mingw32-gcc 13-win32 (13.2.0)、nasm 2.16.01。
configure行はbuild.sh内と各exeの `-version` 出力に残る。
静的リンク、DLL依存はWindows標準の bcrypt/KERNEL32/msvcrt/SHELL32 のみ。

- CUT用 (GPLv3、libx264入り): out/cut/ffmpeg.exe 9,784,320 bytes (gz 3,884,085)、
  ffprobe.exe 9,555,456 (gz 3,770,958)。従来同梱gzは各約67MB。
  入力 mov/matroska/wav/concat、H.264+通常の音声デコーダ、trim/setpts/atrim/
  asetpts/pan/alimiter/scale等、MP4/MKV/WAV/rawvideo/PCM出力。
- VOL用 (LGPL v2.1以降、--enable-gpl/--enable-version3 なし、x264なし): out/vol/ffmpeg.exe 6,965,248 bytes (gz 2,878,331)。
  入力 mov/matroska/avi/wav/mp3/flac/ogg/aac、音声デコーダ、映像コピー用パーサ、
  WAV/MP4出力。

## 追記 (2026-12-22、VOL v0.1.13 / CUT v0.1.15 用に再ビルド)

- VOL: loudnorm フィルタを追加 (従来ビルドに欠けており、VOL の音量調整
  モードの LUFS 計測が「No such filter」で失敗していた潜在バグの修正)。
  あわせて入力と同形式の出力用に matroska/webm muxer と opus エンコーダ
  を追加。out/vol/ffmpeg.exe 7,079,936 bytes
  (sha256 d16c2f63b37f85a7eefd2c3b217dceec738074ea3e9fb65e1d2aed79e0cf12d2)。
- CUT: webm muxer と opus エンコーダを追加。あわせて **concat フィルタ**
  を追加 (従来ビルドに欠けており、複数区間の音量測定
  「atrim…concat=n=N:v=0:a=1 → loudnorm」が実機で
  「No such filter: 'concat'」になっていた潜在バグの修正。concat は
  build.sh の共通フィルタ一覧へ入れたので今後の両ビルドに含まれる)。
  out/cut/ffmpeg.exe 10,601,472 bytes
  (sha256 116ef97ae250b9ce4fbd252f0f32af91c31c261391671eee7606fe29e7595980)、
  ffprobe.exe 10,372,608 bytes
  (sha256 c20973a980023b24a99b90c21f8105045b743cab3ae76e9a6220f255c821ecd0)。
  CUT だけの追加ビルド手順は build-cut2.sh (work/build-cut2 を使用)。
- 検証 (Wine 9.0): 両 exe の -muxers/-encoders/-filters が従来の上位集合
  であることを確認。VOL: H.264 MP4→.mkv (映像コピー+AAC)、VP9 WebM→
  .webm (音声を 48kHz/44.1kHz WAV から Opus 320k へ差し替え)、loudnorm
  計測、いずれも成功。CUT: 2区間 atrim→concat→loudnorm の計測形式の
  実行が成功 (従来は Filter not found)。
- 注意: ネイティブ opus エンコーダは実験扱いのため、呼び出し側で
  -strict -2 が必要 (VOL v0.1.13 の WebM 出力はそうしている)。

## 検証 (Wine 9.0上でWindows exeをそのまま実行)
- CUT芯そのまま (既存cut-test、2026-10-24生録画、検証済み3区間):
  probe、全体音量測定、境界23.8秒再エンコード+コピー、concat、MP4出力まで成功。
  出力 3,115フレームちょうど、103.833秒、H.264 1920x1080+AAC、全デコード異常なし。
  逆転・重なり・範囲外の理由表示も従来どおり。
- 窓内再生の呼び出し: scale 640x360 bgr24 rawvideo 1フレーム=691,200 bytes、
  s16le 1秒=192,000 bytes、どちらも正確。
- VOL: f32le測定、pan+alimiterでWAV、映像コピー+AAC 320kでMP4、成功。

## 残り / 注意
- 2026-12-17にアプリ本体へ差し替え済み (CUT v0.1.6 / VOL v0.1.5)。Windows実機確認は未実施。
- zlib無効のため、圧縮ヘッダのMP4やPNGカバーアートは読めない可能性がある。
- CUT入力はmkv/mp4/movのH.264前提 (アプリ自体の仕様どおり)。VOLはダイアログの
  拡張子ぶんに絞ったので、従来の巨大ビルドで読めた珍しい形式は読めないことがある。
- 公開時はこのフォルダの src/ 一式 + build.sh + 本READMEを、アプリ自体の
  ソースと一緒にリリースへ添付すれば対応ソースが完結する。
- x264はPKG_CONFIG_PATH経由で見つけるため、exeの -version 設定文字列にも
  バイナリ内の文字列にもビルド時のローカルパスは残らない (作り直して確認済み)。

## 2026-12-23 追記 (VOL v0.1.14 / CUT v0.1.16 用、build-win2.sh)

`.mpg` (MPEG-PS) が開けない問題の修正。原因は部品名の誤り 1 点と不足 2 点:
- デマルチプレクサ/マルチプレクサの指定が `mpeg` では何も有効にならない
  (表示名であって CONFIG 名ではない)。正しくは demuxer=`mpegps` /
  muxer=`mpeg1system` (どちらも `-demuxers` / `-muxers` では "mpeg" と表示される)。
- `.mpg` の音声 (MP2) 用の mp1/mp2 デコーダが無かった。
- PSM の無い PS では映像コーデック判定が「生 ES として probe」経由になるため、
  生 ES demuxer (`mpegvideo`, `h264`, `m4v`) が必要だった (無いと映像が "none")。

新バイナリ (out/cut, out/vol を差し替え済み、埋め込み gz も差し替え済み):
- out/cut/ffmpeg.exe 10,608,384 bytes
  sha256 eead3461016d3f7532f367cfdbccad6086ad4f75ed504fbfd67fe96b8c149bef
- out/cut/ffprobe.exe 10,494,464 bytes
  sha256 4c3212d8e8c0e8bb5c39cc82cf4524d47c23c73ff39860018144558d2ad166fd
- out/vol/ffmpeg.exe 7,096,832 bytes
  sha256 58b61bfe2ed3598a74c2957cb9725a79233cd325568dcde37c8a62c0f1962400

検証 (Wine): mpeg2video+mp2 の .mpg を CUT ffmpeg で probe (mpeg2video/320x240 と
正しく判定)・全デコード・映像コピー+mp2 再エンコードでの .mpg 出力まで成功。
VOL ffmpeg でも同ファイルを開けて loudnorm 計測が通ることを確認。
