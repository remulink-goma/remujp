package jp.remu.vol;

import android.app.*;
import android.content.*;
import android.content.pm.PackageManager;
import android.database.Cursor;
import android.media.MediaPlayer;
import android.net.Uri;
import android.os.*;
import android.provider.DocumentsContract;
import android.provider.OpenableColumns;
import android.view.*;
import android.widget.*;
import java.io.*;
import java.util.*;

// Android版 REMUJP VOL (試作): ファイルを選んで、音量調整かマスタリングをして、
// 結果を保存/再生するだけの最小UI。製品機能は入れない (エンジン移植の実機テスト用)。
// 処理そのものは RunService (フォアグラウンドサービス) が実行し、この画面は
// その共有状態を表示するだけ。他アプリへ切り替えて戻っても、実行中表示・
// ログ・結果は RunService の状態から復元される。
public final class MainActivity extends Activity {
    static final int REQ_PICK = 1, REQ_SAVE = 2, REQ_NOTIF = 3, REQ_FOLDER = 4, REQ_STORAGE = 5;
    // 目標LUFS (Windows版 Level と同じ: 既定 -14、範囲 -40〜-6、小数1桁)。
    // 設定 (SharedPreferences "settings") のキーも Windows版と同じ target_lufs。
    static final String PREF_TARGET_LUFS = "target_lufs";
    static final double DEFAULT_TARGET_LUFS = -14.0;
    static final double MIN_TARGET_LUFS = -40.0;
    static final double MAX_TARGET_LUFS = -6.0;

    // Windows版 Level.SanitizeTarget と同じ: 範囲外・壊れた値は既定へ戻し、
    // 有効な値は小数1桁に丸める。
    static double sanitizeTargetLufs(double v) {
        if (!Double.isFinite(v) || v < MIN_TARGET_LUFS || v > MAX_TARGET_LUFS)
            return DEFAULT_TARGET_LUFS;
        return Math.round(v * 10) / 10.0;
    }

    Button pickBtn, runBtn, saveBtn, playBtn;
    Button cancelBtn;
    TextView destLabel, autoSaveLabel;
    SharedPreferences prefs;
    RadioGroup modeGroup;
    RadioButton masteringRadio, levelRadio;
    CheckBox balanceCheck;
    LinearLayout targetRow;
    EditText targetInput;
    TextView cautionLabel;
    TextView creditLabel;
    TextView runStatus;
    ProgressBar progress;
    TextView status, fileLabel;
    ScrollView scroll;

    File workDir, inputFile, resultFile;
    String inputName = "";
    // 複数選択されたファイルの待ち行列 (コピー済みの実ファイルと表示名)。
    // 1件だけの時は従来の単一処理と同じ対象を指し、inputFile/inputName
    // にも同じものを入れる (結果の保存/再生の既存の流れを壊さないため)。
    final ArrayList<File> queueFiles = new ArrayList<>();
    final ArrayList<String> queueNames = new ArrayList<>();
    // 重複判定用に、取り込み元の URI とサイズも待ち行列と並べて持つ
    // (復元で入れた分は URI が分からないので空文字、サイズは実ファイル長)。
    final ArrayList<String> queueUris = new ArrayList<>();
    final ArrayList<Long> queueSizes = new ArrayList<>();
    TextView queueLabel;
    Button clearQueueBtn;
    TextView batchLabel;
    boolean resultMastering = true;   // resultFile を作った実行のモード (保存名用)
    MediaPlayer player;
    VideoView videoView;

    int seenLogVersion = -1;
    final Handler uiHandler = new Handler(Looper.getMainLooper());
    boolean uiPolling = false;
    final Runnable uiTick = new Runnable() {
        @Override public void run() {
            refreshState();
            if (uiPolling) uiHandler.postDelayed(this, 500);
        }
    };

    @Override public void onCreate(Bundle saved) {
        super.onCreate(saved);
        workDir = new File(getCacheDir(), "work");
        workDir.mkdirs();

        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        int pad = (int) (16 * getResources().getDisplayMetrics().density);
        root.setPadding(pad, pad, pad, pad);

        TextView title = new TextView(this);
        title.setText(R.string.title_text);
        title.setTextSize(20);
        root.addView(title);

        pickBtn = new Button(this);
        pickBtn.setText(R.string.pick_file);
        pickBtn.setOnClickListener(v -> {
            Intent i = new Intent(Intent.ACTION_OPEN_DOCUMENT);
            i.addCategory(Intent.CATEGORY_OPENABLE);
            i.setType("*/*");
            i.putExtra(Intent.EXTRA_MIME_TYPES, new String[]{"audio/*", "video/*"});
            // 複数選択可 (Windows版VOLと同じ「まとめて処理」の性格にする)。
            // 1件だけ選んだ場合は従来の単一処理の流れになる。
            i.putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true);
            startActivityForResult(i, REQ_PICK);
        });
        root.addView(pickBtn);

        fileLabel = new TextView(this);
        fileLabel.setText(R.string.not_selected);
        root.addView(fileLabel);

        // 複数選択した時の一覧 (ファイル名を番号付きで並べる) と、
        // 開始前に待ち行列を空にするボタン。
        queueLabel = new TextView(this);
        queueLabel.setVisibility(View.GONE);
        root.addView(queueLabel);

        clearQueueBtn = new Button(this);
        clearQueueBtn.setText(R.string.clear_queue);
        clearQueueBtn.setVisibility(View.GONE);
        clearQueueBtn.setOnClickListener(v -> clearQueue());
        root.addView(clearQueueBtn);

        // 自動保存の保存先設定。完了した結果は、ここで選んだフォルダーへ
        // (未設定なら既定: SDカードがあれば SD の、無ければ本体の
        // Movies/REMUJP_VOL へ) RunService が自動で置く。
        // 「結果を保存」を押し忘れても結果が残るようにするため (2026-12-23)。
        prefs = getSharedPreferences("settings", MODE_PRIVATE);
        destLabel = new TextView(this);
        root.addView(destLabel);
        LinearLayout destRow = new LinearLayout(this);
        Button destBtn = new Button(this);
        destBtn.setText(R.string.dest_choose);
        destBtn.setOnClickListener(v -> {
            Intent i = new Intent(Intent.ACTION_OPEN_DOCUMENT_TREE);
            i.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION
                | Intent.FLAG_GRANT_WRITE_URI_PERMISSION
                | Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION);
            startActivityForResult(i, REQ_FOLDER);
        });
        // 長い言語でも2つのボタンが画面に収まるよう、行内は等分する。
        destRow.addView(destBtn, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
        Button destResetBtn = new Button(this);
        destResetBtn.setText(R.string.dest_reset);
        destResetBtn.setOnClickListener(v -> {
            String old = prefs.getString(RunService.PREF_DEST_URI, null);
            if (old != null) {
                try {
                    getContentResolver().releasePersistableUriPermission(Uri.parse(old),
                        Intent.FLAG_GRANT_READ_URI_PERMISSION
                            | Intent.FLAG_GRANT_WRITE_URI_PERMISSION);
                } catch (Exception ignored) { }
            }
            prefs.edit().remove(RunService.PREF_DEST_URI).apply();
            updateDestLabel();
        });
        destRow.addView(destResetBtn, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
        root.addView(destRow);
        updateDestLabel();

        modeGroup = new RadioGroup(this);
        masteringRadio = new RadioButton(this);
        masteringRadio.setText(R.string.mode_mastering_label);
        masteringRadio.setId(View.generateViewId());
        levelRadio = new RadioButton(this);
        levelRadio.setText(R.string.mode_level_label);
        levelRadio.setId(View.generateViewId());
        modeGroup.addView(masteringRadio);
        modeGroup.addView(levelRadio);
        modeGroup.check(masteringRadio.getId());
        root.addView(modeGroup);

        // マスタリング専用の前バランス。マスタリング選択の時だけ見える
        // (音量調整では、バランスは音量調整の一部として常に行うので、
        // スイッチ自体を出さない。Windows版と同じ切り分け)。
        // 既定オン (本人の好み)。試作アプリはこのスイッチを保存しないので、
        // 起動のたびにオンに戻る。
        balanceCheck = new CheckBox(this);
        balanceCheck.setText(R.string.balance_check);
        balanceCheck.setChecked(true);
        root.addView(balanceCheck);

        // 目標LUFSの入力行。音量調整選択の時だけ見える (Windows版VOLは
        // マスタリング時に無効化するが、ここでは「混ざって見える」という
        // 本人の指摘を受けて、そもそも出さない形にそろえる)。
        // 数値を入れて確定 (フォーカスを外す / 実行) すると検証して保存し、
        // 次回もその値になる。範囲は Windows版と同じ -40〜-6。
        targetRow = new LinearLayout(this);
        TextView targetLabel = new TextView(this);
        targetLabel.setText(R.string.target_label);
        targetRow.addView(targetLabel);
        targetInput = new EditText(this);
        targetInput.setInputType(android.text.InputType.TYPE_CLASS_NUMBER
            | android.text.InputType.TYPE_NUMBER_FLAG_DECIMAL
            | android.text.InputType.TYPE_NUMBER_FLAG_SIGNED);
        targetInput.setImeOptions(android.view.inputmethod.EditorInfo.IME_ACTION_DONE);
        targetInput.setText(formatTarget(loadTargetLufs()));
        targetInput.setOnEditorActionListener((v, actionId, ev) -> {
            commitTargetInput();
            return false;
        });
        targetInput.setOnFocusChangeListener((v, hasFocus) -> {
            if (!hasFocus) commitTargetInput();
        });
        targetRow.addView(targetInput, new LinearLayout.LayoutParams(
            (int) (110 * getResources().getDisplayMetrics().density),
            ViewGroup.LayoutParams.WRAP_CONTENT));
        TextView targetUnit = new TextView(this);
        targetUnit.setText(R.string.target_unit);
        targetRow.addView(targetUnit);
        targetRow.setVisibility(View.GONE);
        root.addView(targetRow);

        // モードごとの説明文。マスタリング側は Windows版VOLのドロップ表示
        // (dropHintMastering) の注意文そのまま。音量調整側は README-VOL の
        // LUFS説明 (YouTube/Spotify が使う標準の測り方) を1行に縮めたもの。
        // 既定はマスタリング選択なので、初期表示は注意文。
        cautionLabel = new TextView(this);
        cautionLabel.setText(R.string.caution_mastering);
        root.addView(cautionLabel);

        // マスタリングエンジンのクレジット。文言は README-VOL (出版用) の
        // 「マスタリングの仕組み」冒頭の一文そのまま。マスタリング選択時のみ表示。
        creditLabel = new TextView(this);
        creditLabel.setText(R.string.credit_mastering);
        root.addView(creditLabel);

        modeGroup.setOnCheckedChangeListener((g, id) -> {
            boolean mastering = id == masteringRadio.getId();
            // バランススイッチはマスタリング専用、目標入力は音量調整専用。
            // 関係ないモードでは無効化でなく非表示にして、別のモードの
            // 話が混ざって見えないようにする。
            balanceCheck.setVisibility(mastering ? View.VISIBLE : View.GONE);
            targetRow.setVisibility(mastering ? View.GONE : View.VISIBLE);
            cautionLabel.setText(mastering
                ? R.string.caution_mastering
                : R.string.caution_level);
            creditLabel.setVisibility(mastering ? View.VISIBLE : View.GONE);
        });

        runBtn = new Button(this);
        runBtn.setText(R.string.run_button);
        runBtn.setEnabled(false);
        runBtn.setOnClickListener(v -> runProcess());
        root.addView(runBtn);

        // 実行中ずっと固定表示される「今何をやっているか」の表示。
        // ログ (status) は流れて先頭が画面外へ行くので、専用の行を持つ。
        runStatus = new TextView(this);
        runStatus.setTextSize(16);
        runStatus.setVisibility(View.GONE);
        root.addView(runStatus);

        progress = new ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal);
        progress.setIndeterminate(true);
        progress.setMax(100);
        progress.setVisibility(View.GONE);
        root.addView(progress);

        // 処理中だけ出る「やめる」。進捗のすぐ下に置く。押したら即座に
        // ボタンを無効化し、状態行を「やめています…」に変える (押しても
        // 何も起きない、が無いように)。
        cancelBtn = new Button(this);
        cancelBtn.setText(R.string.cancel_btn);
        cancelBtn.setVisibility(View.GONE);
        cancelBtn.setOnClickListener(v -> {
            RunService.requestCancel();
            cancelBtn.setEnabled(false);
            runStatus.setText(R.string.cancelling);
            runStatus.setVisibility(View.VISIBLE);
        });
        root.addView(cancelBtn);

        videoView = new VideoView(this);
        videoView.setVisibility(View.GONE);
        root.addView(videoView, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, (int) (240 * getResources().getDisplayMetrics().density)));

        LinearLayout row = new LinearLayout(this);
        saveBtn = new Button(this);
        saveBtn.setText(R.string.save_result);
        saveBtn.setEnabled(false);
        saveBtn.setOnClickListener(v -> {
            if (resultFile == null) return;
            Intent i = new Intent(Intent.ACTION_CREATE_DOCUMENT);
            i.addCategory(Intent.CATEGORY_OPENABLE);
            i.setType(resultFile.getName().endsWith(".wav") ? "audio/wav"
                    : resultFile.getName().endsWith(".m4a") ? "audio/mp4" : "video/mp4");
            i.putExtra(Intent.EXTRA_TITLE, suggestName());
            startActivityForResult(i, REQ_SAVE);
        });
        row.addView(saveBtn, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
        playBtn = new Button(this);
        playBtn.setText(R.string.play_result);
        playBtn.setEnabled(false);
        playBtn.setOnClickListener(v -> playResult());
        row.addView(playBtn, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
        root.addView(row);

        // 自動保存の結果表示 (どこに置いたか / 失敗したか)。refreshState が
        // RunService の状態から書き換える。
        autoSaveLabel = new TextView(this);
        autoSaveLabel.setVisibility(View.GONE);
        root.addView(autoSaveLabel);

        // 一括処理のまとめ表示 (完了 n件 / 失敗 m件 + 失敗したファイル名)。
        // refreshState が RunService のバッチ状態から書き換える。
        batchLabel = new TextView(this);
        batchLabel.setVisibility(View.GONE);
        root.addView(batchLabel);

        scroll = new ScrollView(this);
        status = new TextView(this);
        status.setTextSize(12);
        scroll.addView(status);
        root.addView(scroll, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, 0, 1));

        setContentView(root);
        refreshState();
    }

    // 保存先設定の表示。未設定なら既定 (SDカードがあれば SD の
    // Movies/REMUJP_VOL、無ければ本体の Movies/REMUJP_VOL)。
    void updateDestLabel() {
        String uriStr = prefs.getString(RunService.PREF_DEST_URI, null);
        if (uriStr == null || uriStr.isEmpty()) {
            destLabel.setText(getString(R.string.dest_label_default,
                RunService.defaultPlaceLabel(this)));
        } else {
            destLabel.setText(getString(R.string.dest_label_folder,
                getString(R.string.folder_place, folderNameOf(Uri.parse(uriStr)))));
        }
    }

    // SAF ツリー URI からフォルダーの表示名を引く。取れなければ汎用の言い方。
    String folderNameOf(Uri treeUri) {
        try {
            String docId = DocumentsContract.getTreeDocumentId(treeUri);
            Uri docUri = DocumentsContract.buildDocumentUriUsingTree(treeUri, docId);
            try (Cursor c = getContentResolver().query(docUri,
                    new String[]{DocumentsContract.Document.COLUMN_DISPLAY_NAME},
                    null, null, null)) {
                if (c != null && c.moveToFirst() && c.getString(0) != null)
                    return c.getString(0);
            }
        } catch (Exception ignored) { }
        return getString(R.string.chosen_folder_generic);
    }

    String suggestName() {
        String base = inputName;
        int dot = base.lastIndexOf('.');
        if (dot > 0) base = base.substring(0, dot);
        String suffix = resultMastering ? "_mastered" : "_level";
        String ext = resultFile.getName().substring(resultFile.getName().lastIndexOf('.'));
        return base + suffix + ext;
    }

    void say(String s) {
        // ログは RunService 側に集約し、表示は refreshState が同期する。
        // (画面が作り直されても、保存/再生の表示が消えないように。)
        RunService.appendLog(s);
        refreshState();
    }

    // Activity が作り直された時 (他アプリから戻った時など) に、サービスの
    // 共有状態から入力ファイル・結果ファイルを引き継ぐ。
    void restoreRunState() {
        if (RunService.batchMode) return;   // 一括の入力は単一用に復元しない
        if (inputFile == null && RunService.inputPath != null) {
            File f = new File(RunService.inputPath);
            if (f.exists()) {
                inputFile = f;
                inputName = RunService.inputName;
                fileLabel.setText(getString(R.string.file_size,
                    inputName, inputFile.length()));
                if (queueFiles.isEmpty()) {
                    queueFiles.add(inputFile);
                    queueNames.add(inputName);
                    queueUris.add("");
                    queueSizes.add(inputFile.length());
                    updateQueueViews();
                }
            }
        }
        if (RunService.resultFile != null) {
            resultFile = RunService.resultFile;
            resultMastering = RunService.mastering;
        }
    }

    // RunService の状態をそのまま画面に映す。実行中なら固定表示+全ロック、
    // 終わっていれば結果の保存/再生を有効にする。
    void refreshState() {
        restoreRunState();
        if (RunService.logVersion != seenLogVersion) {
            seenLogVersion = RunService.logVersion;
            status.setText(RunService.logSnapshot());
            scroll.post(() -> scroll.fullScroll(View.FOCUS_DOWN));
        }
        if (RunService.running) {
            String modeText = getString(RunService.mastering
                ? R.string.running_mastering : R.string.running_level);
            if (RunService.batchMode && RunService.batchTotal > 0) {
                modeText += " " + getString(R.string.batch_progress,
                    RunService.batchIndex, RunService.batchTotal,
                    RunService.batchCurrentName);
            }
            runStatus.setText(modeText);
            runStatus.setVisibility(View.VISIBLE);
            progress.setVisibility(View.VISIBLE);
            // 画面のバーにもエンジンの progression を映す。取れている時は
            // 実進捗で伸ばし、取れない段階 (音量調整の計測中など) は
            // 不定のままにする。一括処理では通知と同じ全体進捗
            // (済んだ本数 + 今の1本の進み) で映す。
            double frac = RunService.progressFrac;
            if (RunService.batchMode && RunService.batchTotal > 0
                    && RunService.batchIndex > 0 && frac >= 0) {
                frac = (RunService.batchIndex - 1 + frac) / RunService.batchTotal;
            }
            if (frac >= 0) {
                progress.setIndeterminate(false);
                progress.setMax(100);
                progress.setProgress((int) (frac * 100));
            } else {
                progress.setIndeterminate(true);
            }
            if (RunService.cancelRequested) {
                runStatus.setText(R.string.cancelling);
                cancelBtn.setEnabled(false);
            } else {
                cancelBtn.setEnabled(true);
            }
            cancelBtn.setVisibility(View.VISIBLE);
            // 実行中はモードもバランスも変えられないように固定する。
            // 選択が変わると説明文 (cautionLabel) も連動して切り替わり、
            // 今やっている処理が分からなくなるため。ファイル選択も、
            // 実行中の入力ファイルを上書きしてしまうので固定する。
            masteringRadio.setEnabled(false);
            levelRadio.setEnabled(false);
            balanceCheck.setEnabled(false);
            targetInput.setEnabled(false);
            pickBtn.setEnabled(false);
            clearQueueBtn.setEnabled(false);
            runBtn.setEnabled(false);
            saveBtn.setEnabled(false);
            playBtn.setEnabled(false);
        } else {
            cancelBtn.setVisibility(View.GONE);
            if (RunService.cancelled) {
                // やめた時は「やめました」を行に残す (ただ消えるだけにしない)
                runStatus.setText(R.string.cancelled_msg);
                runStatus.setVisibility(View.VISIBLE);
            } else {
                runStatus.setVisibility(View.GONE);
            }
            progress.setVisibility(View.GONE);
            masteringRadio.setEnabled(true);
            levelRadio.setEnabled(true);
            balanceCheck.setEnabled(true);
            targetInput.setEnabled(true);
            pickBtn.setEnabled(true);
            clearQueueBtn.setEnabled(true);
            runBtn.setEnabled(!queueFiles.isEmpty());
            saveBtn.setEnabled(resultFile != null);
            playBtn.setEnabled(resultFile != null);
        }
        // 自動保存の結果表示。実行が終わっている時だけ意味を持つ。
        // 一括処理の時は個別の自動保存表示ではなく、まとめを出す。
        if (RunService.batchMode) {
            autoSaveLabel.setVisibility(View.GONE);
            if (!RunService.running && RunService.batchTotal > 0) {
                String s = RunService.cancelled
                    ? getString(R.string.batch_cancelled_fmt,
                        RunService.batchDoneCount)
                    : getString(R.string.batch_summary,
                        RunService.batchDoneCount, RunService.batchFailedNames.size());
                // 失敗は名前だけでなく理由 (どの段階で落ちたか) も出す。
                java.util.List<String> fails = !RunService.batchFailedDetails.isEmpty()
                    ? RunService.batchFailedDetails : RunService.batchFailedNames;
                if (!fails.isEmpty()) {
                    s += "\n" + getString(R.string.batch_failed_label,
                        android.text.TextUtils.join(", ", fails));
                }
                batchLabel.setText(s);
                batchLabel.setVisibility(View.VISIBLE);
            } else {
                batchLabel.setVisibility(View.GONE);
            }
        } else if (RunService.autoSaved) {
            batchLabel.setVisibility(View.GONE);
            autoSaveLabel.setText(getString(R.string.autosave_saved,
                (RunService.autoSaveFallback
                    ? getString(R.string.autosave_chosen_unusable_prefix) : "")
                + (RunService.autoSaveNote != null ? RunService.autoSaveNote : "")
                + RunService.autoSavePlace,
                RunService.autoSaveName));
            autoSaveLabel.setVisibility(View.VISIBLE);
        } else if (RunService.autoSaveError != null) {
            batchLabel.setVisibility(View.GONE);
            autoSaveLabel.setText(getString(R.string.autosave_failed,
                RunService.autoSaveError));
            autoSaveLabel.setVisibility(View.VISIBLE);
        } else {
            batchLabel.setVisibility(View.GONE);
            autoSaveLabel.setVisibility(View.GONE);
        }
        // クレジット表示はモードに連動させる。画面が作り直された時は
        // 実行中ならサービスのモード、そうでなければ選択中のラジオに合わせる。
        // バランススイッチ (マスタリング専用) と目標入力 (音量調整専用) の
        // 表示も同じ基準でそろえる。
        boolean uiMastering = RunService.running
            ? RunService.mastering
            : modeGroup.getCheckedRadioButtonId() == masteringRadio.getId();
        creditLabel.setVisibility(uiMastering ? View.VISIBLE : View.GONE);
        balanceCheck.setVisibility(uiMastering ? View.VISIBLE : View.GONE);
        targetRow.setVisibility(uiMastering ? View.GONE : View.VISIBLE);
    }

    // 保存済みの目標LUFSを読む (無ければ既定 -14)。壊れた値は丸め直す。
    double loadTargetLufs() {
        if (prefs == null) return DEFAULT_TARGET_LUFS;
        return sanitizeTargetLufs(prefs.getFloat(PREF_TARGET_LUFS,
            (float) DEFAULT_TARGET_LUFS));
    }

    static String formatTarget(double v) {
        return String.format(java.util.Locale.US, "%.1f", v);
    }

    // 目標入力の確定: 読み取って検証し、保存して表示を整形し直す。
    // 読めない入力は保存済みの値に戻す。
    void commitTargetInput() {
        if (targetInput == null || prefs == null) return;
        double v;
        try {
            v = Double.parseDouble(targetInput.getText().toString().trim());
        } catch (Exception e) {
            v = loadTargetLufs();
        }
        v = sanitizeTargetLufs(v);
        prefs.edit().putFloat(PREF_TARGET_LUFS, (float) v).apply();
        targetInput.setText(formatTarget(v));
    }

    void runProcess() {
        if (queueFiles.isEmpty() || RunService.running) return;
        // 通知許可 (API 33+)。拒否されてもフォアグラウンドサービス自体は
        // 動く (通知が見えないだけ) ので、実行は止めずに進める。
        if (Build.VERSION.SDK_INT >= 33
                && checkSelfPermission(android.Manifest.permission.POST_NOTIFICATIONS)
                    != PackageManager.PERMISSION_GRANTED) {
            try {
                requestPermissions(
                    new String[]{android.Manifest.permission.POST_NOTIFICATIONS}, REQ_NOTIF);
            } catch (Exception ignored) { }
        }
        // API 28 以下で既定の自動保存先を使う場合だけ、共有フォルダーへの
        // 書き込み権限が要る。実行は止めずに求める (無いと自動保存だけ失敗し、
        // その旨が画面に出る)。
        if (Build.VERSION.SDK_INT <= 28
                && prefs.getString(RunService.PREF_DEST_URI, null) == null
                && checkSelfPermission(android.Manifest.permission.WRITE_EXTERNAL_STORAGE)
                    != PackageManager.PERMISSION_GRANTED) {
            try {
                requestPermissions(
                    new String[]{android.Manifest.permission.WRITE_EXTERNAL_STORAGE},
                    REQ_STORAGE);
            } catch (Exception ignored) { }
        }
        boolean mastering = modeGroup.getCheckedRadioButtonId() == masteringRadio.getId();
        // 入力欄に残っている目標値も、実行のタイミングで確定させる。
        commitTargetInput();
        double target = loadTargetLufs();
        if (queueFiles.size() == 1) {
            // 1件だけの時は従来の単一処理 (結果の保存/再生が使える流れ)。
            RunService.cancelled = false;   // 前回の「やめました」表示を持ち越さない
            RunService.startRun(this, mastering, balanceCheck.isChecked(), target,
                queueFiles.get(0), queueNames.get(0));
        } else {
            // 2件以上は一括処理。設定は全ファイル共通で1セット。
            RunService.cancelled = false;   // 前回の「やめました」表示を持ち越さない
            RunService.startBatch(this, mastering, balanceCheck.isChecked(), target,
                queueFiles, queueNames);
        }
        refreshState();
    }

    @Override protected void onResume() {
        super.onResume();
        uiPolling = true;
        uiHandler.post(uiTick);
    }

    @Override protected void onPause() {
        uiPolling = false;
        uiHandler.removeCallbacks(uiTick);
        super.onPause();
    }

    void playResult() {
        if (resultFile == null) return;
        try {
            if (resultFile.getName().endsWith(".mp4")) {
                videoView.setVisibility(View.VISIBLE);
                videoView.setVideoPath(resultFile.getAbsolutePath());
                videoView.setMediaController(new MediaController(this));
                videoView.start();
            } else {
                if (player != null) { player.release(); }
                player = new MediaPlayer();
                player.setDataSource(resultFile.getAbsolutePath());
                player.prepare();
                player.start();
                say(getString(R.string.playing_restart_hint));
            }
        } catch (Exception e) {
            say(getString(R.string.play_failed, e.getMessage()));
        }
    }

    static String displayName(ContentResolver cr, Uri uri) {
        try (Cursor c = cr.query(uri, null, null, null, null)) {
            if (c != null && c.moveToFirst()) {
                int i = c.getColumnIndex(OpenableColumns.DISPLAY_NAME);
                if (i >= 0) return c.getString(i);
            }
        }
        return "input";
    }

    static String extOf(String name) {
        int dot = name.lastIndexOf('.');
        return dot > 0 ? name.substring(dot) : ".bin";
    }

    static void copyStream(InputStream in, OutputStream out) throws IOException {
        byte[] buf = new byte[1 << 16]; int n;
        while ((n = in.read(buf)) > 0) out.write(buf, 0, n);
    }

    @Override protected void onActivityResult(int req, int res, Intent data) {
        super.onActivityResult(req, res, data);
        if (res != RESULT_OK || data == null) return;
        // 複数選択の結果は getData() が null で ClipData に入ることがあるので、
        // ファイル選択だけは先に分ける。
        if (req == REQ_PICK) { handlePick(data); return; }
        if (data.getData() == null) return;
        Uri uri = data.getData();
        if (req == REQ_FOLDER) {
            try {
                getContentResolver().takePersistableUriPermission(uri,
                    Intent.FLAG_GRANT_READ_URI_PERMISSION
                        | Intent.FLAG_GRANT_WRITE_URI_PERMISSION);
                prefs.edit().putString(RunService.PREF_DEST_URI, uri.toString()).apply();
            } catch (Exception e) {
                say(getString(R.string.dest_set_failed, e.getMessage()));
            }
            updateDestLabel();
            return;
        }
        if (req == REQ_SAVE && resultFile != null) {
            try (InputStream in = new FileInputStream(resultFile);
                 OutputStream out = getContentResolver().openOutputStream(uri)) {
                copyStream(in, out);
                say(getString(R.string.saved));
            } catch (Exception e) {
                say(getString(R.string.save_failed, e.getMessage()));
            }
        }
    }

    // ファイル選択の結果を取り込む。選ばれたものを全部コピーして
    // 待ち行列へ「追加」する (選び直しても前の選択は消えない。やり直しは
    // 「一覧をクリア」で行う)。既に待ち行列にあるものと同じファイルは
    // 二重に登録しない (URI が同じ、または名前とサイズが同じものを重複と
    // みなす)。合計1件なら従来どおり inputFile/inputName にも反映し、
    // 単一処理 (結果の保存/再生) の流れにする。
    void handlePick(Intent data) {
        ArrayList<Uri> uris = new ArrayList<>();
        if (data.getClipData() != null) {
            for (int i = 0; i < data.getClipData().getItemCount(); i++)
                uris.add(data.getClipData().getItemAt(i).getUri());
        } else if (data.getData() != null) {
            uris.add(data.getData());
        }
        if (uris.isEmpty()) return;
        int added = 0, skipped = 0;
        try {
            for (Uri uri : uris) {
                String uriStr = uri.toString();
                String name = displayName(getContentResolver(), uri);
                long size = querySize(getContentResolver(), uri);
                if (queueUris.contains(uriStr)
                        || isDuplicateNameSize(name, size)) {
                    skipped++;
                    continue;
                }
                File f = uniqueInputFile(name);
                try (InputStream in = getContentResolver().openInputStream(uri);
                     OutputStream out = new FileOutputStream(f)) {
                    copyStream(in, out);
                }
                if (size < 0) size = f.length();
                // サイズが事前に取れなかったものは、コピー後の長さで
                // もう一度重複を見て、当たればコピーを捨てる。
                if (isDuplicateNameSize(name, size)) {
                    f.delete();
                    skipped++;
                    continue;
                }
                queueFiles.add(f);
                queueNames.add(name);
                queueUris.add(uriStr);
                queueSizes.add(size);
                added++;
            }
            if (added > 0) {
                // 待ち行列の中身が変わったので、前回の実行結果にまつわる
                // 状態は消す (結果は古い待ち行列に対するものになるため)。
                resetPickedState();
                if (queueFiles.size() == 1) {
                    inputFile = queueFiles.get(0);
                    inputName = queueNames.get(0);
                    RunService.inputPath = inputFile.getAbsolutePath();
                    RunService.inputName = inputName;
                    fileLabel.setText(getString(R.string.file_size,
                        inputName, inputFile.length()));
                } else {
                    inputFile = null;
                    inputName = "";
                    // 単一処理用の復元情報が残っていると、画面の作り直しで
                    // 1件だけ復元されてしまうので消しておく。
                    RunService.inputPath = null;
                    RunService.inputName = "";
                    fileLabel.setText(getString(R.string.files_selected_count,
                        queueFiles.size()));
                }
                updateQueueViews();
            }
            if (skipped > 0)
                say(getString(R.string.duplicate_skipped, skipped));
            refreshState();
        } catch (Exception e) {
            fileLabel.setText(getString(R.string.load_failed, e.getMessage()));
            updateQueueViews();
            refreshState();
        }
    }

    // 名前とサイズの両方が既存の待ち行列のどれかと一致すれば重複。
    // サイズが分からない (負の) ものは重複とみなさない。
    boolean isDuplicateNameSize(String name, long size) {
        if (size < 0) return false;
        for (int i = 0; i < queueNames.size(); i++) {
            if (queueNames.get(i).equals(name) && queueSizes.get(i) == size)
                return true;
        }
        return false;
    }

    // 作業フォルダ内でまだ使われていない入力ファイル名を作る
    // (追加のたびに input0 から探すので、既存分とぶつからない)。
    File uniqueInputFile(String name) {
        String ext = extOf(name);
        int n = 0;
        File f;
        do {
            f = new File(workDir, "input" + (n++) + ext);
        } while (f.exists());
        return f;
    }

    // 取り込み元コンテンツのサイズ。取れなければ -1。
    static long querySize(ContentResolver cr, Uri uri) {
        try (Cursor c = cr.query(uri, null, null, null, null)) {
            if (c != null && c.moveToFirst()) {
                int i = c.getColumnIndex(OpenableColumns.SIZE);
                if (i >= 0 && !c.isNull(i)) return c.getLong(i);
            }
        } catch (Exception ignored) { }
        return -1;
    }

    // 新しい選択で、前回の実行結果にまつわるサービス側の状態を消す。
    void resetPickedState() {
        resultFile = null;
        RunService.resultFile = null;
        RunService.finished = false;
        RunService.error = null;
        RunService.autoSaved = false;
        RunService.autoSaveFallback = false;
        RunService.autoSaveName = null;
        RunService.autoSavePlace = null;
        RunService.autoSaveError = null;
        RunService.autoSaveNote = null;
        RunService.batchMode = false;
        RunService.batchTotal = 0;
        RunService.batchIndex = 0;
        RunService.batchCurrentName = "";
        RunService.batchDoneCount = 0;
        RunService.batchFailedNames = new ArrayList<>();
        RunService.batchFailedDetails = new ArrayList<>();
        RunService.cancelRequested = false;
        RunService.cancelled = false;
    }

    void clearQueueFiles() {
        for (File f : queueFiles) {
            try { f.delete(); } catch (Exception ignored) { }
        }
        queueFiles.clear();
        queueNames.clear();
        queueUris.clear();
        queueSizes.clear();
    }

    // 開始前に待ち行列を空にする (「一覧をクリア」)。
    void clearQueue() {
        if (RunService.running) return;
        clearQueueFiles();
        inputFile = null;
        inputName = "";
        RunService.inputPath = null;
        RunService.inputName = "";
        fileLabel.setText(R.string.not_selected);
        updateQueueViews();
        refreshState();
    }

    void updateQueueViews() {
        if (queueFiles.size() >= 2) {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < queueNames.size(); i++) {
                if (i > 0) sb.append('\n');
                sb.append(i + 1).append(". ").append(queueNames.get(i));
            }
            queueLabel.setText(sb.toString());
            queueLabel.setVisibility(View.VISIBLE);
        } else {
            queueLabel.setVisibility(View.GONE);
        }
        clearQueueBtn.setVisibility(
            queueFiles.isEmpty() ? View.GONE : View.VISIBLE);
    }

    @Override protected void onDestroy() {
        if (player != null) player.release();
        // RunService はここでは止めない (画面を離れても処理を続けるのが目的)。
        super.onDestroy();
    }
}
