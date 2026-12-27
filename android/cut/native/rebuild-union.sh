#!/bin/sh
# 合体版 (android-movie) 用: CUT試作の ffmpeg ビルド済みツリーを再利用し、
# フィルタだけを合体分 (CUT分 + VOL の loudnorm / volume) に広げて
# configure し直し、差分ビルドする。部品の正本は build-native.sh
# (こちらはフルビルド用。FILTERS 行が合体版のものになっている)。
set -eu
cd "$(dirname "$0")"
ROOT=$(pwd)
PA="$(cd ../.. && pwd)"
NDK="$PA/android/toolchain/android-ndk-r28b"
BIN="$NDK/toolchains/llvm/prebuilt/linux-x86_64/bin"
API=26
CC="$BIN/aarch64-linux-android$API-clang"
CXX="$BIN/aarch64-linux-android$API-clang++"
export CC CXX
export AR="$BIN/llvm-ar" RANLIB="$BIN/llvm-ranlib" STRIP="$BIN/llvm-strip" NM="$BIN/llvm-nm"
JOBS=${JOBS:-4}
AUDIO_DEC=aac,mp3,mp3float,pcm_s16le,pcm_s24le,pcm_s32le,pcm_f32le,pcm_f64le,pcm_u8,opus,vorbis,flac,alac,ac3,eac3
FILTERS=trim,setpts,atrim,asetpts,pan,alimiter,concat,anull,null,scale,format,noformat,aformat,aresample,fps,setsar,settb,asettb,copy,acopy,loudnorm,volume
cd work/build
PKG_CONFIG_PATH="$ROOT/work/prefix/lib/pkgconfig" PKG_CONFIG_LIBDIR="$ROOT/work/prefix/lib/pkgconfig" \
../../work/ffmpeg-9.1/configure \
  --target-os=android --arch=aarch64 --cpu=armv8-a --enable-cross-compile \
  --cc="$CC" --cxx="$CXX" --ar="$AR" --ranlib="$RANLIB" --strip="$STRIP" --nm="$NM" \
  --enable-static --disable-shared --disable-doc --disable-debug \
  --disable-everything --disable-network --disable-autodetect \
  --disable-iconv --disable-zlib --disable-avdevice --disable-ffplay \
  --pkg-config=pkg-config --pkg-config-flags=--static \
  --extra-ldflags="-Wl,-z,max-page-size=16384" \
  --enable-protocol=file,pipe \
  --enable-filter=$FILTERS \
  --enable-gpl --enable-version3 --enable-libx264 --enable-libvpx \
  --enable-ffmpeg --enable-ffprobe \
  --enable-demuxer=mov,matroska,webm,wav,concat,mpegts,avi,flv,asf,mpeg,mpegps \
  --enable-muxer=mp4,matroska,wav,rawvideo,pcm_f32le,pcm_s16le,null,mov,mpegts,avi,flv,asf,mpeg,webm,mpeg1system \
  --enable-decoder=h264,mpeg2video,vp8,vp9,$AUDIO_DEC \
  --enable-encoder=libx264,libvpx_vp8,libvpx_vp9,aac,pcm_s16le,pcm_f32le,rawvideo,wrapped_avframe,mpeg2video,mp2,opus \
  --enable-parser=h264,aac,opus,vorbis,flac,ac3,mpegaudio,mpegvideo,vp8,vp9 \
  --enable-bsf=aac_adtstoasc,h264_mp4toannexb,extract_extradata,pcm_rechunk,vp9_superframe
grep -E "CONFIG_(LOUDNORM|VOLUME|CONCAT|LIBVPX_VP9_ENCODER) " config_components.h || true
make -j$JOBS ffmpeg ffprobe
cd "$ROOT"
mkdir -p out
cp work/build/ffmpeg out/libffmpeg.so
cp work/build/ffprobe out/libffprobe.so
"$STRIP" out/libffmpeg.so out/libffprobe.so
cp out/libffmpeg.so out/libffprobe.so "$ROOT/.."
ls -l out
sha256sum out/*
