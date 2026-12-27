package jp.remu.movie;

import android.app.*;
import android.content.*;
import android.database.Cursor;
import android.graphics.Color;
import android.graphics.Typeface;
import android.media.MediaPlayer;
import android.net.Uri;
import android.os.*;
import android.provider.DocumentsContract;
import android.provider.OpenableColumns;
import android.text.InputType;
import android.view.*;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputMethodManager;
import android.widget.*;
import java.io.*;
import java.util.*;

// 合体版 REMUJP CUT+VOL (試作): 動画を開いて、残す区間を決めて、
// 音を整えて、1本のファイルにして保存するまでを、この1本で完結させる。
// 土台は CUT試作 (区間の切り出し: CutCore) と VOL試作 (音量調整と
// マスタリング: SoundCore) で、流れは「切る → 音を整える → 仕上げる」。
// 区間を登録しなければ全体が対象 (切らずに音だけ整える使い方もできる)。
// 音の段階は「そのまま / 音量調整 (LUFS、目標は変更可) / マスタリング」
// から選ぶ。
// 仕上げは FinishService (Foreground Service + static ワーカー) で回し、
// 途中で別アプリへ切り替えても止まらない。戻ったら状態表示が追いつく。
// 終わると、結果は設定した保存先 (AutoDest) へ自動でコピーされるので、
// 「結果を保存」を押し忘れても残る。
// プレビューは端末のコーデック頼みで、形式によっては映らないことがある。
// その場合も処理自体は同梱 ffprobe/ffmpeg で行うので可能。
public final class MainActivity extends Activity {
    static final int REQ_PICK = 1, REQ_SAVE = 2, REQ_DEST = 3;

    Button pickBtn, playBtn, prevFrameBtn, nextFrameBtn;
    Button startBtn, endBtn, addSpanBtn, delSpanBtn, finishBtn, saveBtn, playResultBtn;
    Button cancelBtn;
    Button selPlayBtn;
    Button destBtn, destResetBtn;
    TextView destLabel;
    // 音の段階の選択 (そのまま / 音量調整 / マスタリング) と前バランス、
    // モード説明とエンジンのクレジット、実行中の固定表示行
    RadioGroup soundGroup;
    RadioButton soundNoneRadio, soundLevelRadio, soundMasterRadio;
    CheckBox balanceCheck;
    LinearLayout targetRow;
    EditText targetInput;
    TextView soundCaution, soundCredit, finishStatus;
    // 目標LUFS (Windows版 Level と同じ: 既定 -14、範囲 -40〜-6、小数1桁)。
    // 保存先は AutoDest と同じ SharedPreferences (movie_prefs) で、
    // キーも Windows版と同じ target_lufs。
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
    SeekBar seek;
    ProgressBar progress;
    TextView status, fileLabel, posLabel;
    // いまの選択の帯: 未選択時の案内文 (pendingMsg) と、フレーム番号を
    // 手で書き換えられる入力欄の行 (pendingRow) を切り替えて見せる
    TextView pendingMsg;
    LinearLayout pendingRow;
    EditText startField, endField;
    ListView spanList;
    ScrollView scroll;
    VideoView videoView;
    // フレーム精度のシーク用に、準備完了時に掴んだ VideoView の中の
    // MediaPlayer。VideoView.seekTo は最寄りのキーフレームへ寄って
    // しまうため、指定フレームへ正確に合わせたい箇所ではこちらへ
    // SEEK_CLOSEST で直接指示する (seekPreviewPrecise)。
    MediaPlayer previewPlayer;

    File workDir, inputFile, resultFile;
    String inputName = "";
    // 開いた動画の識別情報 (区間の記録 SpanStore の照合用)。
    // size はコピー後の実バイト数なので常時分かる。mtime は
    // プロバイダから取れた時だけ (取れなければ 0 = 照合に使わない)。
    String inputUriStr = "";
    long inputSize = -1, inputMtime = 0;
    long handledSeq = 0;
    String lastLogShown = "";
    CutCore.Info info;
    final List<double[]> spans = new ArrayList<>();
    List<double[]> shownSpans = new ArrayList<>();
    ArrayAdapter<String> spanAdapter;
    // いまの選択はフレーム番号 (0始まり) で持つ。Windows版 CUT と同じ作り:
    // ファイルを開くと全体 (最初〜最後のフレーム) が選択済みになり、
    // 「ここから」は開始フレームだけ、「ここまで」は終了フレームだけを
    // 現在フレームで書き換える。終了は「最後に含まれるフレーム」。
    Integer pendingStartFrame, pendingEndFrame;
    double[] selectedSpan;   // リストで選択中の区間 (spans の要素そのもの)
    boolean seeking;
    // 選択再生の状態。selEndSec は終了境界 (最後に含まれるフレームの
    // 次のフレームの頭) の rel 秒。selArmed は「シークが選択範囲内に
    // 届いた」印で、届く前の古い再生位置で誤って止まらないために使う。
    boolean selPlaying, selArmed;
    double selEndSec;
    final Handler ui = new Handler(Looper.getMainLooper());
    final Runnable ticker = new Runnable() {
        @Override public void run() {
            tick();
            ui.postDelayed(this, 250);
        }
    };
    // 選択再生の監視 (約30ms間隔)。通常の ticker (250ms) より細かく見て、
    // 終了境界の行き過ぎを1フレーム程度に抑える。
    final Runnable selTicker = new Runnable() {
        @Override public void run() {
            if (!selPlaying) return;
            try {
                int pos = videoView.getCurrentPosition();
                int endMs = (int) Math.round(selEndSec * 1000);
                if (!selArmed) {
                    if (pos < endMs) selArmed = true;
                } else if (pos >= endMs) {
                    stopSelectionPlayback();
                    return;
                }
            } catch (Exception ignored) {}
            ui.postDelayed(this, 30);
        }
    };

    CutCore cutCore() {
        String libDir = getApplicationInfo().nativeLibraryDir;
        return new CutCore(libDir + "/libffmpeg.so", libDir + "/libffprobe.so",
            workDir.getAbsolutePath());
    }

    SoundCore soundCore() throws IOException {
        String libDir = getApplicationInfo().nativeLibraryDir;
        File cache = new File(getFilesDir(), "sound_quality2_cache");
        if (!cache.exists()) {
            try (InputStream in = getAssets().open("sound_quality2_cache");
                 OutputStream out = new FileOutputStream(cache)) {
                copyStream(in, out);
            }
        }
        return new SoundCore(libDir + "/libffmpeg.so",
            libDir + "/libphaselimiter.so", cache.getAbsolutePath(),
            workDir.getAbsolutePath());
    }

    // Core の文言表へ、端末の言語に合った strings.xml の文言を差し込む
    void loadCoreTexts() {
        CutCore.Texts t = new CutCore.Texts();
        t.failedWhat = getString(R.string.core_failed_what_fmt);
        t.whatVideoCopy = getString(R.string.core_what_video_copy);
        t.whatReencode = getString(R.string.core_what_reencode);
        t.whatAudio = getString(R.string.core_what_audio);
        t.whatAudioJoin = getString(R.string.core_what_audio_join);
        t.whatOutput = getString(R.string.core_what_output);
        t.noVideo = getString(R.string.core_no_video);
        t.unsupportedCodec = getString(R.string.core_unsupported_codec_fmt);
        t.hevcName = getString(R.string.core_hevc_name);
        t.noAudio = getString(R.string.core_no_audio);
        t.noFrames = getString(R.string.core_no_frames);
        t.noSpans = getString(R.string.core_no_spans);
        t.spanOutOfRange = getString(R.string.core_span_out_of_range_fmt);
        t.spanEndBeforeStart = getString(R.string.core_span_end_before_start);
        t.spansOverlap = getString(R.string.core_spans_overlap);
        t.plan = getString(R.string.core_plan_fmt);
        t.joining = getString(R.string.core_joining);
        t.done = getString(R.string.core_done_fmt);
        t.noWorkdir = getString(R.string.core_no_workdir);
        CutCore.T = t;
    }

    @Override public void onCreate(Bundle saved) {
        super.onCreate(saved);
        loadCoreTexts();
        workDir = new File(getCacheDir(), "work");
        workDir.mkdirs();

        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        int pad = (int) (16 * getResources().getDisplayMetrics().density);
        root.setPadding(pad, pad, pad, pad);

        // 画面構成 (2026-12-23 本人の指摘で組み替え):
        // 本体は丸ごと1つの ScrollView に入れて、全部スクロールで
        // 届くようにする (固定ゾーン方式だと、画面の小さい端末で
        // 操作が画面外に取り残される事故が起きたため)。
        // 「1本にして出す」だけは ScrollView の外の下端固定バーに
        // 置き、常時見えて手が届くようにする。
        ScrollView pageScroll = new ScrollView(this);
        LinearLayout content = new LinearLayout(this);
        content.setOrientation(LinearLayout.VERTICAL);
        pageScroll.addView(content);
        root.addView(pageScroll, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, 0, 1));

        TextView title = new TextView(this);
        title.setText(R.string.app_title);
        title.setTextSize(20);
        content.addView(title);

        pickBtn = new Button(this);
        pickBtn.setText(R.string.pick_file);
        pickBtn.setOnClickListener(v -> {
            Intent i = new Intent(Intent.ACTION_OPEN_DOCUMENT);
            i.addCategory(Intent.CATEGORY_OPENABLE);
            i.setType("*/*");
            i.putExtra(Intent.EXTRA_MIME_TYPES, new String[]{"video/*"});
            startActivityForResult(i, REQ_PICK);
        });
        content.addView(pickBtn);

        fileLabel = new TextView(this);
        fileLabel.setText(R.string.file_none);
        content.addView(fileLabel);

        videoView = new VideoView(this);
        videoView.setVisibility(View.GONE);
        videoView.setOnPreparedListener(mp -> previewPlayer = mp);
        videoView.setOnErrorListener((mp, what, extra) -> {
            previewPlayer = null;
            say(getString(R.string.preview_unsupported));
            return true;
        });
        videoView.setOnCompletionListener(mp -> selPlaying = false);
        content.addView(videoView, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, (int) (220 * getResources().getDisplayMetrics().density)));

        seek = new SeekBar(this);
        seek.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar sb, int p, boolean fromUser) {
                if (fromUser) updatePosLabel(p / 1000.0);
            }
            @Override public void onStartTrackingTouch(SeekBar sb) { seeking = true; }
            @Override public void onStopTrackingTouch(SeekBar sb) {
                seeking = false;
                selPlaying = false;   // 手でシークしたら選択再生は解除
                if (info != null) videoView.seekTo(sb.getProgress());
            }
        });
        content.addView(seek);

        posLabel = new TextView(this);
        posLabel.setText("-");
        content.addView(posLabel);

        LinearLayout transport = new LinearLayout(this);
        playBtn = new Button(this);
        playBtn.setText(R.string.play_pause);
        playBtn.setOnClickListener(v -> {
            selPlaying = false;   // 通常の再生/一時停止に触れたら選択再生は解除
            if (videoView.isPlaying()) videoView.pause(); else videoView.start();
        });
        transport.addView(playBtn);
        prevFrameBtn = new Button(this);
        prevFrameBtn.setText(R.string.prev_frame);
        prevFrameBtn.setOnClickListener(v -> stepFrame(-1));
        transport.addView(prevFrameBtn);
        nextFrameBtn = new Button(this);
        nextFrameBtn.setText(R.string.next_frame);
        nextFrameBtn.setOnClickListener(v -> stepFrame(1));
        transport.addView(nextFrameBtn);
        content.addView(transport);

        LinearLayout spanRow = new LinearLayout(this);
        startBtn = new Button(this);
        startBtn.setText(R.string.set_start_here);
        startBtn.setOnClickListener(v -> {
            if (info == null) { say(getString(R.string.open_file_first)); return; }
            commitFrameFields();   // 入力中なら先に確定させてから書き換える
            clearPendingFocus();
            // 開始フレームだけを現在フレームで書き換える (終了はそのまま)
            pendingStartFrame = info.frameAt(currentSec());
            refreshPending();
        });
        spanRow.addView(startBtn);
        endBtn = new Button(this);
        endBtn.setText(R.string.set_end_here);
        endBtn.setOnClickListener(v -> {
            if (info == null) { say(getString(R.string.open_file_first)); return; }
            commitFrameFields();   // 入力中なら先に確定させてから書き換える
            clearPendingFocus();
            // 終了フレームだけを現在フレームで書き換える (開始はそのまま)
            pendingEndFrame = info.frameAt(currentSec());
            refreshPending();
        });
        spanRow.addView(endBtn);
        addSpanBtn = new Button(this);
        addSpanBtn.setText(R.string.add_span);
        addSpanBtn.setOnClickListener(v -> addSpan());
        spanRow.addView(addSpanBtn);
        content.addView(spanRow);

        // 選択を再生: いまの選択だけをプレビューで流して確認する
        // (Windows版 CUT の選択再生と同じ用途)。区間リストで区間を
        // タップすると選択に読み込まれるので、そのままその区間も流せる。
        selPlayBtn = new Button(this);
        selPlayBtn.setText(R.string.play_selection_btn);
        selPlayBtn.setOnClickListener(v -> playSelection());
        content.addView(selPlayBtn);

        // いまの選択はこの画面で一番大事な情報なので、地味な1行にせず
        // 帯で目立たせる: 濃い青の帯 + 白の太字・大きめ + 余白。
        // 区間リストの選択色 (水色 #B3E5FC) と同じ青系でそろえる。
        // フレーム番号は表示専用でなく入力欄: 数字を手で書き換えて
        // 微調整し、選択を再生で確かめるのが Windows版の番号方式の
        // 芯なので、帯の中の数字そのものを編集できるようにする。
        float den = getResources().getDisplayMetrics().density;
        LinearLayout pendingBand = new LinearLayout(this);
        pendingBand.setOrientation(LinearLayout.VERTICAL);
        pendingBand.setBackgroundColor(0xFF1565C0);
        pendingBand.setPadding((int) (12 * den), (int) (10 * den),
            (int) (12 * den), (int) (10 * den));
        LinearLayout.LayoutParams pendingParams = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        pendingParams.setMargins(0, (int) (8 * den), 0, (int) (8 * den));

        pendingMsg = new TextView(this);
        pendingMsg.setText(R.string.pending_none);
        pendingMsg.setTextSize(20);
        pendingMsg.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        pendingMsg.setTextColor(0xFFFFFFFF);
        pendingBand.addView(pendingMsg);

        pendingRow = new LinearLayout(this);
        pendingRow.setOrientation(LinearLayout.VERTICAL);
        TextView pendingHead = new TextView(this);
        pendingHead.setText(R.string.pending_head);
        pendingHead.setTextSize(20);
        pendingHead.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        pendingHead.setTextColor(0xFFFFFFFF);
        pendingRow.addView(pendingHead);
        LinearLayout numRow = new LinearLayout(this);
        numRow.setOrientation(LinearLayout.HORIZONTAL);
        numRow.setGravity(Gravity.CENTER_VERTICAL);
        numRow.addView(bandLabel(getString(R.string.band_frame_prefix)));
        startField = makeFrameField();
        numRow.addView(startField, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
        numRow.addView(bandLabel(getString(R.string.band_from)));
        endField = makeFrameField();
        numRow.addView(endField, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
        numRow.addView(bandLabel(getString(R.string.band_to)));
        pendingRow.addView(numRow);
        pendingBand.addView(pendingRow);
        content.addView(pendingBand, pendingParams);
        refreshPending();

        TextView spanHead = new TextView(this);
        spanHead.setText(R.string.spans_head);
        content.addView(spanHead);
        spanList = new ListView(this);
        spanAdapter = new ArrayAdapter<String>(this, android.R.layout.simple_list_item_1) {
            @Override public View getView(int pos, View convertView, ViewGroup parent) {
                View v = super.getView(pos, convertView, parent);
                boolean sel = pos < shownSpans.size() && shownSpans.get(pos) == selectedSpan;
                v.setBackgroundColor(sel ? 0xFFB3E5FC : Color.TRANSPARENT);
                return v;
            }
        };
        spanList.setAdapter(spanAdapter);
        spanList.setOnItemClickListener((parent, view, pos, id) -> {
            if (info == null || pos >= shownSpans.size()) return;
            commitFrameFields();   // 入力中なら先に確定させてから読み込む
            clearPendingFocus();
            double[] s = shownSpans.get(pos);
            selectedSpan = s;
            // Windows版と同じく、選んだ区間のフレーム番号がいまの選択に書き戻される
            pendingStartFrame = info.frameAt(s[0]);
            pendingEndFrame = endNumber(s[1]) - 1;
            refreshPending();
            spanAdapter.notifyDataSetChanged();
            delSpanBtn.setEnabled(true);
            // プレビューをその区間の先頭フレームへ移動して見せる
            selPlaying = false;
            videoView.pause();
            double t = info.relFrame(pendingStartFrame);
            seekPreviewPrecise(t);
            updatePosLabel(t);
        });
        content.addView(spanList, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, (int) (120 * getResources().getDisplayMetrics().density)));

        delSpanBtn = new Button(this);
        delSpanBtn.setText(R.string.delete_span);
        delSpanBtn.setEnabled(false);
        delSpanBtn.setOnClickListener(v -> {
            commitFrameFields();   // 数字の入力中なら先に確定させる
            if (selectedSpan == null) { say(getString(R.string.tap_span_first)); return; }
            spans.remove(selectedSpan);
            selectedSpan = null;
            refreshSpans();
            saveSpans();   // 区間を変えた瞬間に記録する (空なら記録が消える)
        });
        content.addView(delSpanBtn);

        // ---- 音の段階 (段階2) ----
        // 区間を決めた後 (または全体に対して)、音をどうするかを選ぶ。
        // 既定は「そのまま」。説明文はモードに連動して切り替わる
        // (VOL試作と同じ: マスタリングは注意文+エンジンのクレジット、
        // 音量調整は LUFS の説明)。
        TextView soundHead = new TextView(this);
        soundHead.setText(R.string.sound_head);
        soundHead.setTextSize(18);
        content.addView(soundHead);

        soundGroup = new RadioGroup(this);
        soundNoneRadio = new RadioButton(this);
        soundNoneRadio.setText(R.string.sound_none);
        soundNoneRadio.setId(View.generateViewId());
        soundLevelRadio = new RadioButton(this);
        soundLevelRadio.setText(R.string.sound_level);
        soundLevelRadio.setId(View.generateViewId());
        soundMasterRadio = new RadioButton(this);
        soundMasterRadio.setText(R.string.sound_mastering);
        soundMasterRadio.setId(View.generateViewId());
        soundGroup.addView(soundNoneRadio);
        soundGroup.addView(soundLevelRadio);
        soundGroup.addView(soundMasterRadio);
        soundGroup.check(soundNoneRadio.getId());
        content.addView(soundGroup);

        // 左右バランスの前処理はマスタリング専用。マスタリング選択の
        // 時だけ見える (音量調整では、バランスは音量調整の一部として
        // 常に行うので、スイッチ自体を出さない。Windows版と同じ切り分け)。
        // 既定オン (本人の好み)。
        balanceCheck = new CheckBox(this);
        balanceCheck.setText(R.string.balance_check);
        balanceCheck.setChecked(true);
        balanceCheck.setEnabled(false);
        balanceCheck.setVisibility(View.GONE);
        content.addView(balanceCheck);

        // 目標LUFSの入力行。音量調整選択の時だけ見える。
        // 数値を入れて確定 (フォーカスを外す / 仕上げ開始) すると検証して
        // 保存し、次回もその値になる。範囲は Windows版と同じ -40〜-6。
        targetRow = new LinearLayout(this);
        TextView targetLabel = new TextView(this);
        targetLabel.setText(R.string.target_label);
        targetRow.addView(targetLabel);
        targetInput = new EditText(this);
        targetInput.setInputType(InputType.TYPE_CLASS_NUMBER
            | InputType.TYPE_NUMBER_FLAG_DECIMAL
            | InputType.TYPE_NUMBER_FLAG_SIGNED);
        targetInput.setImeOptions(EditorInfo.IME_ACTION_DONE);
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
        content.addView(targetRow);

        soundCaution = new TextView(this);
        soundCaution.setText(R.string.caution_none);
        content.addView(soundCaution);

        soundCredit = new TextView(this);
        soundCredit.setText(R.string.credit_mastering);
        soundCredit.setVisibility(View.GONE);
        content.addView(soundCredit);

        soundGroup.setOnCheckedChangeListener((g, id) -> {
            boolean usesSound = id != soundNoneRadio.getId();
            boolean mastering = id == soundMasterRadio.getId();
            soundCaution.setText(mastering ? R.string.caution_mastering
                : usesSound ? R.string.caution_level : R.string.caution_none);
            soundCredit.setVisibility(mastering ? View.VISIBLE : View.GONE);
            updateSoundControls();
        });

        finishBtn = new Button(this);
        finishBtn.setText(R.string.finish_btn);
        finishBtn.setEnabled(false);
        finishBtn.setOnClickListener(v -> runFinish());
        // finishBtn 自体は最後に下端の固定バーへ入れる (ここでは追加しない)

        // 実行中ずっと固定表示される「今どの段階か」の行。
        // ログは流れて先頭が画面外へ行くので、専用の行を持つ (VOL試作と同じ)。
        finishStatus = new TextView(this);
        finishStatus.setTextSize(16);
        finishStatus.setVisibility(View.GONE);
        content.addView(finishStatus);

        progress = new ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal);
        progress.setMax(100);
        progress.setVisibility(View.GONE);
        content.addView(progress);

        // 処理中だけ出る「やめる」。進捗のすぐ下に置く。押したら即座に
        // ボタンを無効化し、状態行を「やめています…」に変える (押しても
        // 何も起きない、が無いように)。
        cancelBtn = new Button(this);
        cancelBtn.setText(R.string.cancel_btn);
        cancelBtn.setVisibility(View.GONE);
        cancelBtn.setOnClickListener(v -> {
            FinishService.cancel();
            cancelBtn.setEnabled(false);
            finishStatus.setText(R.string.cancelling);
            finishStatus.setVisibility(View.VISIBLE);
        });
        content.addView(cancelBtn);

        LinearLayout row = new LinearLayout(this);
        saveBtn = new Button(this);
        saveBtn.setText(R.string.save_result);
        saveBtn.setEnabled(false);
        saveBtn.setOnClickListener(v -> {
            if (resultFile == null) return;
            Intent i = new Intent(Intent.ACTION_CREATE_DOCUMENT);
            i.addCategory(Intent.CATEGORY_OPENABLE);
            i.setType(mimeOf(CutCore.extOf(resultFile.getName())));
            i.putExtra(Intent.EXTRA_TITLE, suggestName());
            startActivityForResult(i, REQ_SAVE);
        });
        row.addView(saveBtn);
        playResultBtn = new Button(this);
        playResultBtn.setText(R.string.play_result);
        playResultBtn.setEnabled(false);
        playResultBtn.setOnClickListener(v -> playResult());
        row.addView(playResultBtn);
        content.addView(row);

        TextView destHead = new TextView(this);
        destHead.setText(R.string.dest_head);
        content.addView(destHead);
        destLabel = new TextView(this);
        content.addView(destLabel);
        LinearLayout destRow = new LinearLayout(this);
        destBtn = new Button(this);
        destBtn.setText(R.string.dest_choose);
        destBtn.setOnClickListener(v -> {
            Intent i = new Intent(Intent.ACTION_OPEN_DOCUMENT_TREE);
            i.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION
                | Intent.FLAG_GRANT_WRITE_URI_PERMISSION
                | Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION);
            startActivityForResult(i, REQ_DEST);
        });
        destRow.addView(destBtn);
        destResetBtn = new Button(this);
        destResetBtn.setText(R.string.dest_reset);
        destResetBtn.setOnClickListener(v -> {
            AutoDest.clearTreeUri(this);
            refreshDestLabel();
            say(getString(R.string.dest_reset_done_fmt, AutoDest.defaultLabel(this)));
        });
        destRow.addView(destResetBtn);
        content.addView(destRow);
        refreshDestLabel();

        scroll = new ScrollView(this);
        status = new TextView(this);
        status.setTextSize(12);
        scroll.addView(status);
        content.addView(scroll, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            (int) (140 * getResources().getDisplayMetrics().density)));

        // 下端の固定バー: 書き出しボタンは常にここに居る
        LinearLayout bottomBar = new LinearLayout(this);
        bottomBar.setOrientation(LinearLayout.VERTICAL);
        bottomBar.addView(finishBtn);
        root.addView(bottomBar);

        setContentView(root);
        ui.post(ticker);
    }

    void refreshDestLabel() {
        destLabel.setText(getString(R.string.dest_label_fmt, AutoDest.describe(this)));
        destResetBtn.setEnabled(AutoDest.treeUri(this) != null);
    }

    double currentSec() {
        return videoView.getCurrentPosition() / 1000.0;
    }

    // フレーム精度のシーク。VideoView の seekTo は最寄りのキーフレーム
    // (MP4 の「塊」の頭) へ寄せてしまうため、キーフレーム間隔の長い
    // 素材では指定フレームより前から再生が始まってしまう。準備完了時
    // に掴んだ MediaPlayer へ SEEK_CLOSEST (指定位置に最も近い
    // フレームへ正確に合わせる指示、API 26+、minSdk 26 なので常時
    // 使える) で直接指示する。プレイヤーがまだ無い・指示に失敗した
    // 時は通常の seekTo に落とす。使うのはフレームを指定する箇所
    // (選択再生の開始・終了後の静止位置・前後フレーム移動) だけで、
    // シークバーのドラッグ等は従来どおり。
    void seekPreviewPrecise(double sec) {
        int ms = (int) Math.round(sec * 1000);
        if (previewPlayer != null) {
            try {
                previewPlayer.seekTo(ms, MediaPlayer.SEEK_CLOSEST);
                return;
            } catch (Exception ignored) {}
        }
        videoView.seekTo(ms);
    }

    void tick() {
        refreshFinishUi();
        if (info == null || seeking) return;
        try {
            seek.setProgress(videoView.getCurrentPosition());
            updatePosLabel(videoView.getCurrentPosition() / 1000.0);
        } catch (Exception ignored) {}
    }

    void updatePosLabel(double sec) {
        if (info == null) { posLabel.setText(CutCore.fmt(sec)); return; }
        int f = info.frameAt(sec);
        posLabel.setText(getString(R.string.pos_fmt,
            CutCore.fmt(sec), CutCore.fmt(info.duration()), f + 1, info.frames));
    }

    void stepFrame(int dir) {
        commitFrameFields();   // 数字の入力中なら、ボタン操作の前に確定させる
        if (info == null) return;
        selPlaying = false;
        videoView.pause();
        int f = info.frameAt(currentSec()) + dir;
        f = Math.max(0, Math.min(info.frames - 1, f));
        double t = info.relFrame(f);
        seekPreviewPrecise(t);   // 1フレーム移動はフレーム精度で合わせる
        updatePosLabel(t);
    }

    // 区間の終わり (境界時刻) に対応する「ここまで」の数字 =
    // 最後に含まれるフレームの番号 (1始まり)。Windows版 CUT の EndNumber と同じ
    int endNumber(double b) {
        if (info == null) return 0;
        return b >= info.duration() ? info.frames : info.frameAt(b);
    }

    // 帯の中の固定文言 (白・太字・大きめ、入力欄とそろえる)
    TextView bandLabel(String s) {
        TextView t = new TextView(this);
        t.setText(s);
        t.setTextSize(20);
        t.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        t.setTextColor(0xFFFFFFFF);
        return t;
    }

    // フレーム番号の入力欄: 数字キーボードで開き、確定 (キーボードの
    // 完了キー) かフォーカスが外れた時に確定する。フォーカス時は
    // 全選択にして、数字を打ち直す微調整をしやすくする。
    EditText makeFrameField() {
        EditText e = new EditText(this);
        e.setInputType(InputType.TYPE_CLASS_NUMBER);
        e.setImeOptions(EditorInfo.IME_ACTION_DONE);
        e.setSingleLine(true);
        e.setSelectAllOnFocus(true);
        e.setTextSize(20);
        e.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        e.setTextColor(0xFFFFFFFF);
        e.setHintTextColor(0xAAFFFFFF);
        // 帯の上でも「ここは書ける」と分かるよう、うっすら白を敷く
        e.setBackgroundColor(0x33FFFFFF);
        e.setGravity(Gravity.CENTER);
        float d = getResources().getDisplayMetrics().density;
        e.setPadding((int) (6 * d), (int) (4 * d), (int) (6 * d), (int) (4 * d));
        e.setOnEditorActionListener((v, actionId, ev) -> {
            boolean enter = ev != null && ev.getKeyCode() == KeyEvent.KEYCODE_ENTER
                && ev.getAction() == KeyEvent.ACTION_DOWN;
            if (actionId != EditorInfo.IME_ACTION_DONE && !enter) return false;
            commitField(v == startField);
            v.clearFocus();
            InputMethodManager imm =
                (InputMethodManager) getSystemService(INPUT_METHOD_SERVICE);
            if (imm != null) imm.hideSoftInputFromWindow(v.getWindowToken(), 0);
            refreshPending();
            return true;
        });
        e.setOnFocusChangeListener((v, hasFocus) -> {
            if (!hasFocus) commitField(v == startField);
        });
        return e;
    }

    // 入力欄の数字を、その場で直接いまの選択へ確定する。確定は本来
    // フォーカスが外れた時にも走るが、それだけに頼るとボタンの処理が
    // 古い値のまま始まることがある (実機報告 2026-12-23: 開始を手で
    // 書き換えて「選択を再生」を押しても古い開始から再生された)。
    // ボタン側はまずこちらを呼んで値そのものを確定させてから動く。
    // 書き換えていない欄は表示中の値がそのまま入っているので、
    // 確定しても何も変わらない。開始→終了の順に確定する
    // (相手側への丸めは commitField の従来ルールどおり)。
    void commitFrameFields() {
        if (info == null || pendingStartFrame == null || pendingEndFrame == null) return;
        commitField(true);
        commitField(false);
    }

    // 入力欄からフォーカスを外す = 入力中ならその場で確定する。
    // 「ここから」等のボタン側が選択を書き換える前に呼び、編集中の
    // 古い数字が後から選択を上書きしないようにする。
    void clearPendingFocus() {
        if (startField != null && startField.hasFocus()) startField.clearFocus();
        if (endField != null && endField.hasFocus()) endField.clearFocus();
    }

    // 短いお知らせ: ログにも残しつつ、短い Toast でも出す
    void noteShort(String s) {
        Toast.makeText(this, s, Toast.LENGTH_SHORT).show();
        say(s);
    }

    // 入力欄の数字をいまの選択へ確定する。表示は1始まり、内部は0始まり。
    // 空・数字以外は元の値へ戻して知らせる。範囲外は 1〜総フレーム数 に
    // 丸め、始まりと終わりが逆になる時は相手側に合わせて丸める
    // (どちらも画面で知らせる。黙って変な状態にはしない)。
    void commitField(boolean isStart) {
        if (info == null || pendingStartFrame == null || pendingEndFrame == null) return;
        EditText f = isStart ? startField : endField;
        int cur = isStart ? pendingStartFrame : pendingEndFrame;
        long v;
        try {
            v = Long.parseLong(f.getText().toString().trim());
        } catch (Exception e) {
            noteShort(getString(R.string.frame_not_number));
            f.setText(Integer.toString(cur + 1));
            return;
        }
        long frame = v - 1;   // 0始まりへ
        long clamped = Math.max(0, Math.min((long) info.frames - 1, frame));
        if (clamped != frame) {
            noteShort(getString(R.string.frame_range_fmt, info.frames));
            frame = clamped;
        }
        if (isStart && frame > pendingEndFrame) {
            frame = pendingEndFrame;
            noteShort(getString(R.string.start_adjusted));
        }
        if (!isStart && frame < pendingStartFrame) {
            frame = pendingStartFrame;
            noteShort(getString(R.string.end_adjusted));
        }
        if (isStart) pendingStartFrame = (int) frame; else pendingEndFrame = (int) frame;
        // 確定した欄は表示を整える (先行ゼロ等)。もう一方の欄は
        // 値が変わっている時だけ書き換える (入力中のカーソルを守る)
        syncField(startField, pendingStartFrame + 1);
        syncField(endField, pendingEndFrame + 1);
    }

    void syncField(EditText f, int v1) {
        String s = Integer.toString(v1);
        if (!f.getText().toString().equals(s)) f.setText(s);
    }

    // いまの選択は常にフレーム番号で出す (時刻では出さない)。
    // 入力欄へは、編集中 (フォーカス中) の欄を邪魔しないよう
    // 値が違う時だけ書き込む。
    void refreshPending() {
        if (pendingMsg == null) return;
        if (info == null || pendingStartFrame == null || pendingEndFrame == null) {
            pendingMsg.setVisibility(View.VISIBLE);
            pendingRow.setVisibility(View.GONE);
            return;
        }
        pendingMsg.setVisibility(View.GONE);
        pendingRow.setVisibility(View.VISIBLE);
        if (!startField.hasFocus()) syncField(startField, pendingStartFrame + 1);
        if (!endField.hasFocus()) syncField(endField, pendingEndFrame + 1);
    }

    void addSpan() {
        commitFrameFields();   // 数字を入力中なら、その値で登録する
        clearPendingFocus();
        if (info == null || pendingStartFrame == null || pendingEndFrame == null) {
            say(getString(R.string.open_file_first));
            return;
        }
        if (pendingEndFrame < pendingStartFrame) {
            say(getString(R.string.end_before_start));
            return;
        }
        // 区間は従来どおり境界時刻 (秒) で持つ。終了は「次のフレームの頭」が境界
        double[] s = new double[]{
            info.relFrame(pendingStartFrame), info.relFrame(pendingEndFrame + 1)};
        spans.add(s);
        // Windows版と同じく、追加した区間がリストで選択状態になる。
        // いまの選択 (開始/終了フレーム) はリセットしない
        selectedSpan = s;
        refreshSpans();
        saveSpans();   // 区間を変えた瞬間に記録する (Windows版と同じ)
    }

    void refreshSpans() {
        spanAdapter.clear();
        shownSpans = new ArrayList<>(spans);
        shownSpans.sort(Comparator.comparingDouble(s -> s[0]));
        for (int i = 0; i < shownSpans.size(); i++) {
            double[] s = shownSpans.get(i);
            spanAdapter.add(getString(R.string.span_item_fmt, i + 1,
                info == null ? 0 : info.frameAt(s[0]) + 1, endNumber(s[1])));
        }
        spanAdapter.notifyDataSetChanged();
        if (delSpanBtn != null)
            delSpanBtn.setEnabled(selectedSpan != null && spans.contains(selectedSpan));
        finishBtn.setEnabled(info != null && !FinishService.running);
    }

    // 区間の記録の置き場所: アプリ内ストレージ (内部ファイル領域)。
    // 元の動画の隣には置けない (SAF) ので、識別情報と一緒にここへ。
    File spanStoreFile() {
        return new File(getFilesDir(), "spans.txt");
    }

    // 区間を変えたら、その動画の分として覚える (次に開いた時に復元
    // される)。Windows版 CUT の SaveSpans と同じ役割・同じタイミング:
    // 区間の追加・削除のたびと、仕上げ開始前に呼ばれる。
    // 手入力のフレーム番号の確定 (commitFrameFields) は未登録の選択を
    // 変えるだけで、登録済みの区間は変わらないので、ここでは扱わない
    // (登録は addSpan が確定済みの値で行い、その場で保存される)。
    void saveSpans() {
        if (inputUriStr == null || inputUriStr.isEmpty()) return;
        try {
            SpanStore.saveFor(spanStoreFile(), inputUriStr, inputName,
                inputSize, inputMtime, spans);
        } catch (Exception ignored) {}
    }

    // 保存名: 元の名前 + (区間を登録して切った時だけ _cut) + 音の段階
    // (_level / _mastered)。全体を音そのままで出した時は元の名前のまま。
    String suggestName() {
        String base = inputName;
        int dot = base.lastIndexOf('.');
        if (dot > 0) base = base.substring(0, dot);
        String suffix = (spans.isEmpty() ? "" : "_cut")
            + (soundMode() == FinishService.SOUND_LEVEL ? "_level"
            : soundMode() == FinishService.SOUND_MASTERING ? "_mastered" : "");
        return base + suffix + CutCore.extOf(inputName);
    }

    static String mimeOf(String ext) {
        switch (ext) {
            case ".mp4": case ".m4v": return "video/mp4";
            case ".mov": return "video/quicktime";
            case ".mkv": return "video/x-matroska";
            case ".ts": case ".m2ts": return "video/mp2t";
            case ".mpg": case ".mpeg": return "video/mpeg";
            case ".avi": return "video/x-msvideo";
            case ".flv": return "video/x-flv";
            case ".wmv": return "video/x-ms-wmv";
            case ".webm": return "video/webm";
            default: return "video/*";
        }
    }

    void say(String s) {
        runOnUiThread(() -> {
            status.append(s + "\n");
            scroll.post(() -> scroll.fullScroll(View.FOCUS_DOWN));
        });
    }

    // 押したのに何も起きない、が一番悪い。失敗は必ず画面に出す:
    // ログ (下の方にあって見落とす) だけでなく Toast でも出す。
    void toastAndSay(String s) {
        Toast.makeText(this, s, Toast.LENGTH_LONG).show();
        say(s);
    }

    // 「結果を再生」: 結果は端末のプレイヤーで開く。
    // 以前はアプリ内 VideoView で再生していたが、端末の MediaPlayer が
    // 読めない形式 (ts/mkv 等) だとエラーが下部のログ1行で消費されて
    // 画面上は無反応に見えた。content:// (ResultProvider) + 読み取り
    // 許可付きで ACTION_VIEW し、開けない時は理由を必ず表示する。
    void playResult() {
        if (resultFile == null) {
            toastAndSay(getString(R.string.no_result_yet));
            return;
        }
        if (!resultFile.isFile()) {
            toastAndSay(getString(R.string.result_missing_fmt, resultFile.getName()));
            return;
        }
        Intent i = new Intent(Intent.ACTION_VIEW);
        i.setDataAndType(ResultProvider.uriFor(resultFile),
            mimeOf(CutCore.extOf(resultFile.getName())));
        i.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        try {
            startActivity(Intent.createChooser(i, getString(R.string.play_result)));
            say(getString(R.string.playing_result_fmt, resultFile.getName()));
        } catch (ActivityNotFoundException e) {
            toastAndSay(getString(R.string.no_player));
        } catch (Exception e) {
            toastAndSay(getString(R.string.play_open_failed_fmt, e.getMessage()));
        }
    }

    // 「選択を再生」: いまの選択 (開始〜終了フレーム) だけをプレビューで
    // 流して確認する。開始は開始フレームの頭、終了はフレーム表の境界
    // 時刻 (最後に含まれるフレームの次のフレームの頭) で判定する
    // (概算の秒数ではなく実フレーム表の時刻)。開始のシークは
    // seekPreviewPrecise (SEEK_CLOSEST) で指定フレームそのものに
    // 合わせる (通常の seekTo だと最寄りのキーフレームまで巻き戻る)。
    // 止まった後は最後に含まれるフレームの頭へ戻し、そのフレームで
    // 静止させるので、静止位置もフレーム単位で正確。
    void playSelection() {
        commitFrameFields();   // 数字を手で書き換えたら、その範囲を再生する
        clearPendingFocus();
        if (info == null || pendingStartFrame == null || pendingEndFrame == null) {
            toastAndSay(getString(R.string.open_file_first));
            return;
        }
        if (pendingEndFrame < pendingStartFrame) {
            toastAndSay(getString(R.string.end_before_start));
            return;
        }
        selEndSec = info.relFrame(pendingEndFrame + 1);
        double startSec = info.relFrame(pendingStartFrame);
        selPlaying = true;
        selArmed = false;
        videoView.setVisibility(View.VISIBLE);
        // 再生中のシークは端末によって前の位置から流れることがある
        // ので、いったん止めてから位置を合わせて流す。
        if (videoView.isPlaying()) videoView.pause();
        seekPreviewPrecise(startSec);
        videoView.start();
        updatePosLabel(startSec);
        say(getString(R.string.playing_selection_fmt,
            pendingStartFrame + 1, pendingEndFrame + 1));
        ui.removeCallbacks(selTicker);
        ui.post(selTicker);
    }

    void stopSelectionPlayback() {
        selPlaying = false;
        selArmed = false;
        videoView.pause();
        if (info != null && pendingEndFrame != null) {
            double t = info.relFrame(pendingEndFrame);
            seekPreviewPrecise(t);
            updatePosLabel(t);
        }
    }

    // 書き出しは FinishService 側のワーカーで回す。Activity は状態を読むだけ
    // なので、途中で別アプリへ行って戻ってきても表示が現在に追いつく。
    int soundMode() {
        int id = soundGroup.getCheckedRadioButtonId();
        return id == soundLevelRadio.getId() ? FinishService.SOUND_LEVEL
            : id == soundMasterRadio.getId() ? FinishService.SOUND_MASTERING
            : FinishService.SOUND_NONE;
    }

    void runFinish() {
        if (info == null || inputFile == null || FinishService.running) return;
        commitFrameFields();   // フレーム番号の手入力も開始時点で確定させる
        clearPendingFocus();
        // 入力欄に残っている目標値も、仕上げ開始のタイミングで確定させる。
        commitTargetInput();
        saveSpans();   // 仕上げ開始前にも記録する (Windows版と同じ)
        // 仕上げ開始の時点でプレビュー再生は自動で止める (本人の決定
        // 2026-12-23)。選択再生中なら解除もする。位置はそのまま
        // (ポーズ相当) で、シークはしない。
        selPlaying = false;
        selArmed = false;
        ui.removeCallbacks(selTicker);
        if (videoView.isPlaying()) videoView.pause();
        saveBtn.setEnabled(false);
        playResultBtn.setEnabled(false);
        resultFile = null;
        status.setText("");
        lastLogShown = "";
        // 区間が1つも登録されていなければ、全体を1区間として扱う
        // (切らずに音だけ整える使い方)。登録があればその区間だけ。
        List<double[]> useSpans = spans.isEmpty()
            ? new ArrayList<>(java.util.Collections.singletonList(
                new double[]{0, info.duration()}))
            : new ArrayList<>(spans);
        FinishService.Job job;
        try {
            job = new FinishService.Job(cutCore(), soundCore(),
                inputFile.getAbsolutePath(), info, useSpans, soundMode(),
                balanceCheck.isChecked(), loadTargetLufs(), workDir, suggestName());
        } catch (Exception e) {
            toastAndSay(getString(R.string.failed_fmt, e.getMessage()));
            return;
        }
        FinishService.begin(getApplicationContext(), job);
        // handledSeq は前のジョブのまま。新しい jobSeq と違うことで、
        // 終了時に refreshFinishUi の完了分岐が1回だけ拾う。
        // 通知の許可 (API 33+)。断られても書き出しは続ける (通知が出ないだけ)
        if (Build.VERSION.SDK_INT >= 33
                && checkSelfPermission("android.permission.POST_NOTIFICATIONS")
                    != android.content.pm.PackageManager.PERMISSION_GRANTED)
            requestPermissions(new String[]{"android.permission.POST_NOTIFICATIONS"}, 9);
        // API 28以下で既定の保存先 (公開 Movies 直書き) を使うには
        // 書き込み許可が要る。書き出しは時間がかかるので、始める時に
        // 頼んでおけば終わる頃には許可が間に合う。選んだフォルダ (SAF)
        // の時は不要。断られたら自動保存だけ失敗して画面に残る。
        if (Build.VERSION.SDK_INT < 29 && AutoDest.treeUri(this) == null
                && checkSelfPermission("android.permission.WRITE_EXTERNAL_STORAGE")
                    != android.content.pm.PackageManager.PERMISSION_GRANTED)
            requestPermissions(new String[]{"android.permission.WRITE_EXTERNAL_STORAGE"}, 10);
        Intent i = new Intent(this, FinishService.class);
        if (Build.VERSION.SDK_INT >= 26) startForegroundService(i); else startService(i);
        refreshFinishUi();
    }

    // FinishService の状態を画面へ反映する。再接続時 (onResume/生成直後) と
    // 250ms のタイマーから呼ばれる。
    // 実行中は、処理の意味が変わる操作を全部固定する (VOL試作の実行中
    // ロックと同じ考え方): ファイル選択、区間の編集、音の段階とバランス。
    // 選択が変わると説明文も切り替わり、今やっている処理が分からなくなる。
    void setControlsLocked(boolean locked) {
        pickBtn.setEnabled(!locked);
        startBtn.setEnabled(!locked);
        endBtn.setEnabled(!locked);
        addSpanBtn.setEnabled(!locked);
        delSpanBtn.setEnabled(!locked && selectedSpan != null
            && spans.contains(selectedSpan));
        selPlayBtn.setEnabled(!locked);
        soundNoneRadio.setEnabled(!locked);
        soundLevelRadio.setEnabled(!locked);
        soundMasterRadio.setEnabled(!locked);
        updateSoundControls();
        finishBtn.setEnabled(!locked && info != null);
    }

    // 音の段階に連動する部品の表示と有効/無効を1か所でそろえる。
    // バランススイッチはマスタリング選択の時だけ、目標入力は音量調整
    // 選択の時だけ見える。別の段階の話が混ざって見えないようにするため。
    // 実行中は両方とも無効化する (表示は選択中の段階に合わせたまま)。
    void updateSoundControls() {
        if (balanceCheck == null || targetRow == null) return;
        int mode = soundMode();
        boolean locked = FinishService.running;
        balanceCheck.setVisibility(
            mode == FinishService.SOUND_MASTERING ? View.VISIBLE : View.GONE);
        balanceCheck.setEnabled(!locked);
        targetRow.setVisibility(
            mode == FinishService.SOUND_LEVEL ? View.VISIBLE : View.GONE);
        targetInput.setEnabled(!locked);
    }

    // 保存済みの目標LUFSを読む (無ければ既定 -14)。壊れた値は丸め直す。
    double loadTargetLufs() {
        SharedPreferences p = getSharedPreferences(AutoDest.PREFS, MODE_PRIVATE);
        return sanitizeTargetLufs(p.getFloat(PREF_TARGET_LUFS,
            (float) DEFAULT_TARGET_LUFS));
    }

    static String formatTarget(double v) {
        return String.format(Locale.US, "%.1f", v);
    }

    // 目標入力の確定: 読み取って検証し、保存して表示を整形し直す。
    // 読めない入力は保存済みの値に戻す。
    void commitTargetInput() {
        if (targetInput == null) return;
        double v;
        try {
            v = Double.parseDouble(targetInput.getText().toString().trim());
        } catch (Exception e) {
            v = loadTargetLufs();
        }
        v = sanitizeTargetLufs(v);
        getSharedPreferences(AutoDest.PREFS, MODE_PRIVATE).edit()
            .putFloat(PREF_TARGET_LUFS, (float) v).apply();
        targetInput.setText(formatTarget(v));
    }

    void refreshFinishUi() {
        if (FinishService.running) {
            progress.setVisibility(View.VISIBLE);
            progress.setProgress((int) (FinishService.progress * 100));
            if (FinishService.cancelRequested) {
                finishStatus.setText(R.string.cancelling);
                cancelBtn.setEnabled(false);
            } else {
                finishStatus.setText(FinishService.stage == FinishService.STAGE_CUT
                    ? R.string.stage_cutting
                    : FinishService.stage == FinishService.STAGE_LEVEL
                    ? R.string.stage_leveling : R.string.stage_mastering);
                cancelBtn.setEnabled(true);
            }
            finishStatus.setVisibility(View.VISIBLE);
            cancelBtn.setVisibility(View.VISIBLE);
            setControlsLocked(true);
            String snap = FinishService.logSnapshot();
            if (!snap.equals(lastLogShown)) {
                lastLogShown = snap;
                status.setText(snap);
                scroll.post(() -> scroll.fullScroll(View.FOCUS_DOWN));
            }
        } else if (FinishService.finished && FinishService.jobSeq != handledSeq) {
            handledSeq = FinishService.jobSeq;
            progress.setVisibility(View.GONE);
            finishStatus.setVisibility(View.GONE);
            cancelBtn.setVisibility(View.GONE);
            setControlsLocked(false);
            String snap = FinishService.logSnapshot();
            status.setText(snap);
            if (FinishService.cancelled) {
                say(getString(R.string.cancelled_msg));
            } else if (FinishService.error == null && FinishService.resultFile != null) {
                resultFile = FinishService.resultFile;
                say(getString(R.string.done_fmt, FinishService.resultName, resultFile.length()));
                if (FinishService.autoSaveNote != null) say(FinishService.autoSaveNote);
                saveBtn.setEnabled(true);
                playResultBtn.setEnabled(true);
            } else if (FinishService.error != null) {
                say(getString(R.string.failed_fmt, FinishService.error));
            }
        }
    }

    @Override protected void onResume() {
        super.onResume();
        refreshDestLabel();
        refreshFinishUi();
    }

    void onPicked(Uri uri) {
        try {
            inputName = displayName(getContentResolver(), uri);
            // 区間の記録の照合用に、この動画の識別情報を掴んでおく
            inputUriStr = uri.toString();
            inputMtime = queryMtime(getContentResolver(), uri);
            inputSize = -1;
            if (!CutCore.isSupportedInput(inputName)) {
                fileLabel.setText(getString(R.string.unsupported_ext_fmt, inputName));
                return;
            }
            inputFile = new File(workDir, "input" + CutCore.extOf(inputName));
            try (InputStream in = getContentResolver().openInputStream(uri);
                 OutputStream out = new FileOutputStream(inputFile)) {
                copyStream(in, out);
            }
            inputSize = inputFile.length();   // 実バイト数 (照合用のサイズ)
            resultFile = null;
            selPlaying = false;
            previewPlayer = null;   // 前のファイルのプレイヤーは使い回さない
            spans.clear();
            selectedSpan = null;
            pendingStartFrame = pendingEndFrame = null;
            refreshPending();
            refreshSpans();
            fileLabel.setText(getString(R.string.probing_fmt, inputName));
            new Thread(() -> {
                try {
                    CutCore.Info inf = cutCore().probe(inputFile.getAbsolutePath());
                    info = inf;
                    runOnUiThread(() -> {
                        fileLabel.setText(getString(R.string.file_info_fmt,
                            inputName, inputFile.length(), inf.codec, inf.width,
                            inf.height, CutCore.fmt(inf.duration()), inf.frames));
                        videoView.setVisibility(View.VISIBLE);
                        videoView.setVideoPath(inputFile.getAbsolutePath());
                        seek.setMax((int) Math.round(inf.duration() * 1000));
                        // Windows版と同じく、開いた直後は全体が選択済み
                        pendingStartFrame = 0;
                        pendingEndFrame = inf.frames - 1;
                        // 前回この動画で決めた区間があれば復元する
                        // (同一ファイルと確認できた時だけ SpanStore が
                        // 返す。範囲外の区間は落とし、残りはフレーム表の
                        // 境界へそろえ直す)
                        int restored = 0;
                        List<double[]> savedSpans = SpanStore.loadFor(
                            spanStoreFile(), inputUriStr, inputName,
                            inputSize, inputMtime);
                        if (savedSpans != null) {
                            for (double[] s : savedSpans) {
                                double a = s[0], b = s[1];
                                if (a < 0 || b > inf.duration() + 0.001 || b <= a)
                                    continue;
                                double a2 = inf.relFrame(inf.frameAt(a));
                                int endF = b >= inf.duration() ? inf.frames
                                    : inf.frameAt(b);
                                double b2 = inf.relFrame(Math.min(inf.frames, endF));
                                if (b2 <= a2) continue;
                                spans.add(new double[]{a2, b2});
                                restored++;
                            }
                        }
                        refreshPending();
                        refreshSpans();
                        if (restored > 0)
                            say(getString(R.string.spans_restored_fmt, restored));
                    });
                } catch (Exception e) {
                    info = null;
                    runOnUiThread(() -> {
                        fileLabel.setText(getString(R.string.open_failed_fmt, e.getMessage()));
                        refreshPending();
                    });
                }
            }).start();
        } catch (Exception e) {
            fileLabel.setText(getString(R.string.load_failed_fmt, e.getMessage()));
        }
    }

    // 動画の更新時刻 (ミリ秒)。DocumentsProvider 系なら取れる。
    // 取れないプロバイダもあるので、その時は 0 (照合に使わない)。
    static long queryMtime(ContentResolver cr, Uri uri) {
        try (Cursor c = cr.query(uri,
                new String[]{DocumentsContract.Document.COLUMN_LAST_MODIFIED},
                null, null, null)) {
            if (c != null && c.moveToFirst()) {
                int i = c.getColumnIndex(
                    DocumentsContract.Document.COLUMN_LAST_MODIFIED);
                if (i >= 0 && !c.isNull(i)) return c.getLong(i);
            }
        } catch (Exception ignored) {}
        return 0;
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

    static void copyStream(InputStream in, OutputStream out) throws IOException {
        byte[] buf = new byte[1 << 16]; int n;
        while ((n = in.read(buf)) > 0) out.write(buf, 0, n);
    }

    @Override protected void onActivityResult(int req, int res, Intent data) {
        super.onActivityResult(req, res, data);
        if (res != RESULT_OK || data == null || data.getData() == null) return;
        Uri uri = data.getData();
        if (req == REQ_DEST) {
            int flags = data.getFlags()
                & (Intent.FLAG_GRANT_READ_URI_PERMISSION
                    | Intent.FLAG_GRANT_WRITE_URI_PERMISSION);
            try {
                getContentResolver().takePersistableUriPermission(uri, flags);
            } catch (Exception e) {
                say(getString(R.string.dest_perm_failed_fmt, e.getMessage()));
            }
            AutoDest.setTreeUri(this, uri);
            refreshDestLabel();
            say(getString(R.string.dest_set_fmt, AutoDest.describe(this)));
        } else if (req == REQ_PICK) {
            onPicked(uri);
        } else if (req == REQ_SAVE && resultFile != null) {
            try (InputStream in = new FileInputStream(resultFile);
                 OutputStream out = getContentResolver().openOutputStream(uri)) {
                copyStream(in, out);
                say(getString(R.string.saved));
            } catch (Exception e) {
                say(getString(R.string.save_failed_fmt, e.getMessage()));
            }
        }
    }
}
