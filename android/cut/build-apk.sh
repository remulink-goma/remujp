#!/bin/sh
# 合体版 REMUJP CUT+VOL (試作) APK ビルド。CUT/VOL試作と同じく Gradle なし
# (javac + d8 + aapt2 + zipalign + apksigner、debug署名、個人用試作)。
# ツールチェーンは ~/workspace/practice-audio/android/toolchain を共用。
# 同梱バイナリ: libffmpeg.so / libffprobe.so は native/build-native.sh
# (合体版の部品リスト) で作る。libphaselimiter.so は VOL試作と同じ物。
set -eu
# 公開版ビルド用スクリプト。ツールチェーン（JDK 17 と Android SDK の
# build-tools / platform 34）はリポジトリに含めていないので、各自の環境に合わせて
# TC のパスを直すこと。署名は debug.keystore（無ければ自動作成）を使う。
# 配布版の署名鍵は非公開で、このリポジトリには含まれていない。

cd "$(dirname "$0")"
ROOT=$(pwd)
TC="$ROOT/../android/toolchain"
JDK="$TC/jdk-17.0.21.1+2"
BT="$TC/sdk/build-tools/android-14"
AJAR="$TC/sdk/platforms/android-34/android.jar"
export JAVA_HOME="$JDK"
PATH="$JDK/bin:$PATH"

rm -rf build
mkdir -p build/classes build/apk/lib/arm64-v8a build/gen app/assets
cp LICENSE-AND-SOURCES.md app/assets/

"$BT/aapt2" compile --dir app/res -o build/res.zip
"$BT/aapt2" link -o build/base.apk -I "$AJAR" --manifest app/AndroidManifest.xml \
  -A app/assets --auto-add-overlay --java build/gen build/res.zip

javac -encoding UTF-8 -source 17 -target 17 -cp "$AJAR" -d build/classes \
  app/src/jp/remu/movie/CutCore.java app/src/jp/remu/movie/SoundCore.java \
  app/src/jp/remu/movie/MainActivity.java app/src/jp/remu/movie/SpanStore.java \
  app/src/jp/remu/movie/FinishService.java app/src/jp/remu/movie/AutoDest.java \
  app/src/jp/remu/movie/ResultProvider.java build/gen/jp/remu/movie/R.java

"$BT/d8" --release --lib "$AJAR" --min-api 26 --output build/apk \
  $(find build/classes -name '*.class')

cp libphaselimiter.so libffmpeg.so libffprobe.so build/apk/lib/arm64-v8a/
cd build
cp base.apk unsigned.apk
cd apk
zip -q -r ../unsigned.apk classes.dex lib
cd ..
"$BT/zipalign" -f -p 4 unsigned.apk aligned.apk

if [ ! -f "$ROOT/debug.keystore" ]; then
  keytool -genkeypair -keystore "$ROOT/debug.keystore" -storepass android \
    -keypass android -alias androiddebugkey -keyalg RSA -keysize 2048 \
    -validity 10000 -dname "CN=REMUJP_CUT trial,O=personal,C=JP"
fi
"$BT/apksigner" sign --ks "$ROOT/debug.keystore" --ks-pass pass:android \
  --key-pass pass:android --out "$ROOT/REMUJP_CUT.apk" aligned.apk
"$BT/apksigner" verify --verbose "$ROOT/REMUJP_CUT.apk"
"$BT/aapt2" dump badging "$ROOT/REMUJP_CUT.apk"
ls -l "$ROOT/REMUJP_CUT.apk"
sha256sum "$ROOT/REMUJP_CUT.apk"
unzip -l "$ROOT/REMUJP_CUT.apk"
