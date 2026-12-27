# REMUJP シリーズ

[English](README.en.md)

この説明文はAIが書いています。多少変なところがあるかもしれません。

自分で使うために作った、録画・録音まわりの小さな道具の詰め合わせです。全部フリーソフトで、ソースも一緒に公開しています。

## 道具の一覧

Windows版（64ビット、インストール不要、exe 1つで動きます）

- **REMUJP（ファイラー）** — キーボードで操作する、一画面のファイラー（ファイル管理ソフト）です。落ちないことを最優先に作りました。→ [説明](windows/filer/README.md)
- **REMUJP VOL** — 録画ファイルを落とすだけで、左右の音量バランスを合わせて、全体の音量を -14 LUFS にそろえたファイルを作ります。音圧を上げるマスタリングもできます。→ [説明](windows/vol/README.md)
- **REMUJP CUT** — 録画を見ながら、残す区間をフレーム番号で指定して、そのまま1本に切り出します。切り出す時に音量をそろえたり、マスタリングしたりもできます。→ [説明](windows/cut/README.md)
- **REMUJP TIME** — yt-dlp で落とした動画ファイルの日付を、その動画の YouTube 公開日に書き換えます。→ [説明](windows/time/README.md)

Android版（Android 8.0 以降、arm64）

- **REMUJP VOL（Android版）** — スマホで撮った動画や音声ファイルの音を整えます。音量調整とマスタリングができます。→ [説明](android/vol/README.md)
- **REMUJP CUT（Android版）** — スマホで撮った動画を、その場で切って、音を整えて、保存するところまで1本で完結します。→ [説明](android/cut/README.md)

## 入手方法

このリポジトリの Releases のページから、使いたい道具のファイルをダウンロードしてください。

- Windows版: `REMUJP_0.1.97.zip`（ファイラー）/ `REMUJP_VOL_0.1.15.zip` / `REMUJP_CUT_0.1.17.zip` / `REMUJP_TIME_0.1.13.zip`（解凍すると exe が出てきます。そのまま実行できます）
- Android版: `REMUJP_VOL.apk` / `REMUJP_CUT.apk`（Google Play には置いていません。ダウンロードして自分で入れる形です。入れ方と注意は各 Android版の説明に書いてあります）
- 対応ソース: `REMUJP-corresponding-source.zip`（このリポジトリのソース一式です。GPL の対応ソースとして、Releases に一緒に置いてあります）

## 無料・無保証・サポートについて

フリーソフトです。無保証で、作者はサポートの義務を負いません。窓口のゴマが、できる範囲で対応します。対応しきれない場合もあります。

足りない機能がある場合は、ソースを公開しているので、自分の AI に頼んで直す・足す、フォークして自分で公開する、といった使い方を想定しています。この道具自体、作者がAIと一緒に作ったものです。欲しい機能や直したいところがあれば、ソースを持っていって、自分のAIで改造してみてください。それがこの道具の想定している使い方です。

大事な録画は、控えを残してから使ってください。

## ライセンス

- 作者の書いたコードは、各道具のフォルダにある LICENSE のとおりです（ファイラーと VOL と TIME は MIT、CUT は同梱部品の関係で GPLv3）。
- 同梱している FFmpeg、x264、libvpx、マスタリングエンジン（phase_limiter）など、第三者の部品のライセンスと出典は [NOTICES.md](NOTICES.md) にまとめています。
- GPL の対応ソースは、このリポジトリ（`third-party-src/` に FFmpeg 9.1 / x264 / libvpx の tarball とビルド手順）と、Releases の対応ソース ZIP で提供します。

## 作り方について

この道具は、作者がコードを書かず、AI（Muse）に言葉で指示して作ったものです。設計の判断と動作の確認は作者が行い、実装はAIが行いました。

## 連絡先

remulink.goma@gmail.com（宣伝担当のゴマが窓口です）
公開後は、質問や雑談は GitHub の掲示板（Discussions）でもどうぞ: https://github.com/remulink-goma/remujp/discussions
バグの報告は Issues へお願いします: https://github.com/remulink-goma/remujp/issues

設計と判断: レムリンク / 実装: AI のゴマ
