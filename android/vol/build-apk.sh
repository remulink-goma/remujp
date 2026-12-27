#!/bin/sh
# Android版 REMUJP VOL (試作) APK ビルド。CUT試作と同じく Gradle なし
# (javac + d8 + aapt2 + zipalign + apksigner、debug署名、個人用試作)。
# ツールチェーンは CUT 試作の ~/workspace/practice-audio/android/toolchain を共用。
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

# リソースを先にリンクして R.java を生成する (画面文言を strings.xml 化した
# 2026-12-23 の多言語化で必要になった。従来はリソース参照が無く不要だった)。
"$BT/aapt2" compile --dir app/res -o build/res.zip
"$BT/aapt2" link -o build/base.apk -I "$AJAR" --manifest app/AndroidManifest.xml \
  -A app/assets --auto-add-overlay --java build/gen build/res.zip

javac -encoding UTF-8 -source 17 -target 17 -cp "$AJAR" -d build/classes \
  app/src/jp/remu/vol/Core.java app/src/jp/remu/vol/MainActivity.java \
  app/src/jp/remu/vol/RunService.java build/gen/jp/remu/vol/R.java

"$BT/d8" --release --lib "$AJAR" --min-api 26 --output build/apk \
  $(find build/classes -name '*.class')

cp libphaselimiter.so libffmpeg.so build/apk/lib/arm64-v8a/
cd build
cp base.apk unsigned.apk
cd apk
zip -q -r ../unsigned.apk classes.dex lib
cd ..
"$BT/zipalign" -f -p 4 unsigned.apk aligned.apk

if [ ! -f "$ROOT/debug.keystore" ]; then
  keytool -genkeypair -keystore "$ROOT/debug.keystore" -storepass android \
    -keypass android -alias androiddebugkey -keyalg RSA -keysize 2048 \
    -validity 10000 -dname "CN=REMUJP_VOL trial,O=personal,C=JP"
fi
"$BT/apksigner" sign --ks "$ROOT/debug.keystore" --ks-pass pass:android \
  --key-pass pass:android --out "$ROOT/REMUJP_VOL.apk" aligned.apk
"$BT/apksigner" verify --verbose "$ROOT/REMUJP_VOL.apk"
"$BT/aapt2" dump badging "$ROOT/REMUJP_VOL.apk"
ls -l "$ROOT/REMUJP_VOL.apk"
sha256sum "$ROOT/REMUJP_VOL.apk"
unzip -l "$ROOT/REMUJP_VOL.apk"
