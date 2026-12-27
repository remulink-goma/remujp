#!/bin/sh
# 合体版 REMUJP CUT+VOL (試作): FFmpeg+libx264+libvpx を NDK で arm64 静的ビルド。
# 部品リストは Windows版 REMUJP_CUT の ffmpeg-minimal/build.sh (CUT用) と同一
# (入力11形式・同形式出力・MPEG-2・concat・境界再エンコードに必要なぶん)。
# 合体版では VOL 側の音量調整・マスタリングも担うため、CUT の部品に
# loudnorm と volume フィルタを足したものが部品リストになる。
# WebM 対応 (2026-12-23、本人の希望でこの試作だけ先行): Windows版では見送った
# libvpx を追加し、webm demuxer・VP8/VP9 デコーダ・libvpx エンコーダを有効化。
# Windows版 CUT には WebM はまだ無い (本人の別途判断待ち)。
# なお Windows リストの "mpeg" は FFmpeg 9.1 では何も有効化しない (PS の
# demuxer は "mpegps"、muxer は "mpeg1system" が正しい名前で、Windows 側の
# 生成物にも両方入っていないことを生成リストで確認済み)。この試作では
# .mpg/.mpeg が実際に開けるよう、その2つだけ正しい名前で追加してある。
# ソースは ../../ffmpeg-minimal/src/ の公式物だけ (FFmpeg 9.1 PGP確認済 tarball、
# 公式VideoLAN x264 固定コミット、libvpx は webmproject 公式 GitHub の
# v1.15.2 タグ tarball)。第三者のビルド一式・配布バイナリ不使用。
# 出力は .so 名の実行ファイル (Android 10+ の W^X 対策: nativeLibraryDir から実行)。
set -eu
cd "$(dirname "$0")"
ROOT=$(pwd)
PA="$(cd ../.. && pwd)"
SRC="$PA/ffmpeg-minimal/src"
NDK="$PA/android/toolchain/android-ndk-r28b"
BIN="$NDK/toolchains/llvm/prebuilt/linux-x86_64/bin"
API=26
CC="$BIN/aarch64-linux-android$API-clang"
CXX="$BIN/aarch64-linux-android$API-clang++"
export CC CXX
export AR="$BIN/llvm-ar" RANLIB="$BIN/llvm-ranlib" STRIP="$BIN/llvm-strip" NM="$BIN/llvm-nm"
JOBS=${JOBS:-4}
FFVER=9.1
X264COMMIT=0480cb05fa188d37ae87e8f4fd8f1aea3711f7ee
VPXVER=1.15.2

echo "1a4d394ae63d190a526cd052eb4415c156b5c5e2df37efab41a7de0b8fde2433  $SRC/ffmpeg-$FFVER.tar.xz" | sha256sum -c -
echo "d0967a1348c85dfde363bb52610403be898171493100561efa0dd05d5fd1ae50  $SRC/x264-$X264COMMIT.tar.gz" | sha256sum -c -
echo "26fcd3db88045dee380e581862a6ef106f49b74b6396ee95c2993a260b4636aa  $SRC/libvpx-$VPXVER.tar.gz" | sha256sum -c -

rm -rf work out
mkdir -p work out
tar --no-same-owner -xf "$SRC/ffmpeg-$FFVER.tar.xz" -C work
tar --no-same-owner -xzf "$SRC/x264-$X264COMMIT.tar.gz" -C work
tar --no-same-owner -xzf "$SRC/libvpx-$VPXVER.tar.gz" -C work

# ---- x264 静的 ----
cd "work/x264-$X264COMMIT"
./configure --prefix="$ROOT/work/prefix" --host=aarch64-linux-android \
  --enable-static --disable-cli --disable-opencl --enable-pic \
  --extra-cflags="-O3" --extra-ldflags="-Wl,-z,max-page-size=16384"
make -j$JOBS
make install
cd "$ROOT"

# ---- libvpx 静的 (WebM の境界再エンコード用。VP8/VP9 両方) ----
# libvpx の configure は target=arm64-android-gcc で aarch64-linux-android-gcc
# という名前のツールを探す。NDK r28 は clang しか無いので、その名前で
# clang へのシンボリックリンクを並べた shim を PATH の先頭に置く。
mkdir -p work/shim
for t in gcc g++ ar as ld nm ranlib strip objcopy; do
  case $t in
    gcc)   real="$BIN/aarch64-linux-android$API-clang";;
    g++)   real="$BIN/aarch64-linux-android$API-clang++";;
    ld)    real="$BIN/ld.lld";;
    *)     real="$BIN/llvm-$t";;
  esac
  ln -sf "$real" "work/shim/aarch64-linux-android-$t"
done
cd "work/libvpx-$VPXVER"
# libvpx の configure に --extra-ldflags は無い。LDFLAGS は環境変数で渡す。
PATH="$ROOT/work/shim:$BIN:$PATH" LDFLAGS="-Wl,-z,max-page-size=16384" \
  ./configure --prefix="$ROOT/work/prefix" \
  --target=arm64-android-gcc --disable-examples --disable-tools --disable-docs \
  --disable-unit-tests --disable-shared --enable-static --enable-pic \
  --enable-vp8 --enable-vp9 \
  --extra-cflags="-O3"
PATH="$ROOT/work/shim:$BIN:$PATH" make -j$JOBS
make install
cd "$ROOT"

# ---- FFmpeg 最小 (Windows CUT と同じ部品 + VOL 分の loudnorm / volume。
#      WebM 分だけ追加: libvpx・webm demuxer・VP8/VP9 デコーダ/パーサ) ----
# 注意: --enable-encoder に書くのは configure の部品名で、libvpx の場合は
# コーデック名 (libvpx / libvpx-vp9) ではなく libvpx_vp8 / libvpx_vp9。
# コーデック名で書くと configure は黙って無視し、エンコーダが入らない
# (2026-12-23 の初回ビルドで実際に踏んだ。生成物の config_components.h で
# CONFIG_LIBVPX_VP9_ENCODER が 1 になっていることを必ず確認すること)。
AUDIO_DEC=aac,mp3,mp3float,pcm_s16le,pcm_s24le,pcm_s32le,pcm_f32le,pcm_f64le,pcm_u8,opus,vorbis,flac,alac,ac3,eac3
FILTERS=trim,setpts,atrim,asetpts,pan,alimiter,concat,anull,null,scale,format,noformat,aformat,aresample,fps,setsar,settb,asettb,copy,acopy,loudnorm,volume
mkdir -p work/build
cd work/build
PKG_CONFIG_PATH="$ROOT/work/prefix/lib/pkgconfig" PKG_CONFIG_LIBDIR="$ROOT/work/prefix/lib/pkgconfig" \
../../work/ffmpeg-$FFVER/configure \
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
make -j$JOBS
cd "$ROOT"
cp work/build/ffmpeg out/libffmpeg.so
cp work/build/ffprobe out/libffprobe.so
"$STRIP" out/libffmpeg.so out/libffprobe.so
cp out/libffmpeg.so out/libffprobe.so "$ROOT/.."
ls -l out
file out/libffmpeg.so out/libffprobe.so
sha256sum out/*
