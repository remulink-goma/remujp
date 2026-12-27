#!/bin/sh
# REMUJP_CUT / REMUJP_VOL 公開版向け、最小FFmpegの自前ビルド。
# 使うソースは次の2つだけ。
#   - FFmpeg 9.1 公式リリースtarball (ffmpeg.org、PGP署名を検証)
#   - x264 公式VideoLANリポジトリの固定コミット (SHA-256を検証)
# 第三者のビルド一式や配布バイナリは使わない。パッチは当てない。
# 前提ツール: x86_64-w64-mingw32-gcc 一式、nasm、make、pkg-config、gpg、tar、xz
# 使い方: ./build.sh   (src/ にtarballが無ければ公式から取得する)
set -eu
cd "$(dirname "$0")"
ROOT=$(pwd)
FFVER=9.1
X264COMMIT=0480cb05fa188d37ae87e8f4fd8f1aea3711f7ee
X264SHA256=d0967a1348c85dfde363bb52610403be898171493100561efa0dd05d5fd1ae50
FFFPR=FCF986EA15E6E293A5644F10B4322F04D67658D8
HOST=x86_64-w64-mingw32
JOBS=${JOBS:-4}
mkdir -p src work out/cut out/vol

# ---- ソース取得と検証 ----
cd src
[ -f ffmpeg-$FFVER.tar.xz ] || curl -fLO https://ffmpeg.org/releases/ffmpeg-$FFVER.tar.xz
[ -f ffmpeg-$FFVER.tar.xz.asc ] || curl -fLO https://ffmpeg.org/releases/ffmpeg-$FFVER.tar.xz.asc
[ -f ffmpeg-devel.asc ] || curl -fLO https://ffmpeg.org/ffmpeg-devel.asc
[ -f x264-$X264COMMIT.tar.gz ] || curl -fL -o x264-$X264COMMIT.tar.gz \
  https://code.videolan.org/videolan/x264/-/archive/$X264COMMIT/x264-$X264COMMIT.tar.gz
cd "$ROOT"
mkdir -p gnupg; chmod 700 gnupg
gpg --homedir gnupg --batch --import src/ffmpeg-devel.asc 2>/dev/null || true
gpg --homedir gnupg --with-colons --fingerprint | grep -q ":$FFFPR:"
gpg --homedir gnupg --verify src/ffmpeg-$FFVER.tar.xz.asc src/ffmpeg-$FFVER.tar.xz
echo "$X264SHA256  src/x264-$X264COMMIT.tar.gz" | sha256sum -c -

# ---- 展開 (毎回まっさらから) ----
rm -rf work/ffmpeg-$FFVER work/x264-$X264COMMIT work/prefix
tar --no-same-owner -xf src/ffmpeg-$FFVER.tar.xz -C work
tar --no-same-owner -xzf src/x264-$X264COMMIT.tar.gz -C work

# ---- x264 (静的、CLIなし、CUT用のみ) ----
cd work/x264-$X264COMMIT
./configure --prefix="$ROOT/work/prefix" --host=$HOST --cross-prefix=$HOST- \
  --enable-static --disable-cli --disable-opencl
make -j$JOBS
make install
cd "$ROOT"

# ---- FFmpeg共通部 ----
# アプリの呼び出しから必要なものだけ:
#  CUT: ffprobe(json/csv), f32le測定, MKV片のコピー/境界libx264再エンコード
#       (trim/setpts), wav音声(atrim/asetpts/pan/alimiter), concat, MP4出力(AAC),
#       窓内再生(scale+rawvideo bgr24, s16le)
#  VOL: f32le測定, pan/alimiterでWAV, 映像コピー+AACでMP4
AUDIO_DEC=aac,mp3,mp3float,mp1,mp2,pcm_s16le,pcm_s24le,pcm_s32le,pcm_f32le,pcm_f64le,pcm_u8,opus,vorbis,flac,alac,ac3,eac3
FILTERS=trim,setpts,atrim,asetpts,pan,alimiter,concat,anull,null,scale,format,noformat,aformat,aresample,fps,setsar,settb,asettb,copy,acopy
COMMON="--target-os=mingw64 --arch=x86_64 --cross-prefix=$HOST- \
 --enable-static --disable-shared --disable-doc --disable-debug \
 --disable-everything --disable-network --disable-autodetect \
 --disable-iconv --disable-zlib --disable-avdevice --disable-ffplay \
 --enable-w32threads --pkg-config=pkg-config --pkg-config-flags=--static \
 --extra-ldflags=-static \
 --enable-protocol=file,pipe \
 --enable-filter=$FILTERS"

build_ffmpeg() {
  name=$1; shift
  rm -rf "work/build-$name"; mkdir -p "work/build-$name"
  cd "work/build-$name"
  # shellcheck disable=SC2086
  PKG_CONFIG_PATH="$ROOT/work/prefix/lib/pkgconfig" \
  ../../work/ffmpeg-$FFVER/configure $COMMON "$@"
  make -j$JOBS
  cd "$ROOT"
}

# ---- CUT用: libx264入り GPLv3、ffmpeg+ffprobe ----
# x264はPKG_CONFIG_PATH経由で見つける。extra-cflags/ldflagsにローカルパスを
# 書くと exe の -version 設定文字列に残るため、書かない。
# v0.1.11: LUFS測定 (loudnorm)、TS/AVI/FLV/ASF/MPEG-PS 入力、入力と同形式の出力、
# MPEG-2 (地デジTS) のデコードと境界再エンコードに必要なぶんを追加した。
# v0.1.15: VOL と足並みをそろえ、webm muxer と opus エンコーダを追加した
# (CUT 本体の WebM 入力対応は境界再エンコード用 VP9 エンコーダが別途要るため、
# この時点ではまだ有効化していない。能力だけ先に入れてある)。
# v0.1.16: MPEG-PS の部品名を正した。FFmpeg 9.1 では demuxer は "mpegps"、
# muxer は "mpeg1system" が正しい名前で、従来の "mpeg" は何も有効化して
# いなかった (このため .mpg が開けなかった)。あわせて .mpg の音声用に
# mp1/mp2 デコーダを AUDIO_DEC へ追加した。追加ビルドは build-win2.sh。
build_ffmpeg cut \
  --enable-gpl --enable-version3 --enable-libx264 \
  --enable-ffmpeg --enable-ffprobe \
  --enable-filter=loudnorm \
  --enable-demuxer=mov,matroska,wav,concat,mpegts,avi,flv,asf,mpegps,mpegvideo,h264,m4v \
  --enable-muxer=mp4,matroska,wav,rawvideo,pcm_f32le,pcm_s16le,null,mov,mpegts,avi,flv,asf,webm,mpeg1system \
  --enable-decoder=h264,mpeg2video,$AUDIO_DEC \
  --enable-encoder=libx264,aac,pcm_s16le,pcm_f32le,rawvideo,wrapped_avframe,mpeg2video,mp2,opus \
  --enable-parser=h264,aac,opus,vorbis,flac,ac3,mpegaudio,mpegvideo \
  --enable-bsf=aac_adtstoasc,h264_mp4toannexb,extract_extradata,pcm_rechunk
cp work/build-cut/ffmpeg.exe work/build-cut/ffprobe.exe out/cut/
$HOST-strip out/cut/ffmpeg.exe out/cut/ffprobe.exe

# ---- VOL用: x264なし LGPL、ffmpegのみ。入力はダイアログの拡張子ぶん ----
# v0.1.13: LUFS測定に要る loudnorm (従来ビルドに欠けていて計測が失敗して
# いた)、入力と同形式の出力 (WebM/MKV) に要る matroska/webm muxer と
# opus エンコーダを追加した。
# v0.1.14: .mpg を開けるよう mpegps demuxer と mp1/mp2 デコーダを追加した
# (読み取り側だけ。追加ビルドは build-win2.sh)。
build_ffmpeg vol \
  --enable-ffmpeg --disable-ffprobe \
  --enable-filter=loudnorm \
  --enable-demuxer=mov,matroska,avi,wav,mp3,flac,ogg,aac,mpegps,mpegvideo,h264,m4v \
  --enable-muxer=mp4,wav,pcm_f32le,null,matroska,webm \
  --enable-decoder=$AUDIO_DEC \
  --enable-encoder=aac,pcm_s16le,pcm_f32le,wrapped_avframe,opus \
  --enable-parser=h264,hevc,vp8,vp9,av1,mpeg4video,mpegvideo,mjpeg,aac,opus,vorbis,flac,ac3,mpegaudio \
  --enable-bsf=aac_adtstoasc,h264_mp4toannexb,hevc_mp4toannexb,vp9_superframe,extract_extradata,pcm_rechunk
cp work/build-vol/ffmpeg.exe out/vol/
$HOST-strip out/vol/ffmpeg.exe

ls -l out/cut out/vol
sha256sum out/cut/* out/vol/*
