package jp.remu.vol;

import android.app.*;
import android.content.*;
import android.content.pm.PackageManager;
import android.content.pm.ServiceInfo;
import android.database.Cursor;
import android.media.MediaScannerConnection;
import android.net.Uri;
import android.os.*;
import android.os.storage.StorageManager;
import android.os.storage.StorageVolume;
import android.provider.DocumentsContract;
import android.provider.MediaStore;
import java.io.*;
import java.util.*;

// 処理 (マスタリング / 音量調整) を Activity から切り離して実行する
// フォアグラウンドサービス。
//
// 経緯: 旧実装は Activity のスレッドでエンジンを回していたため、実行中に
// 他アプリへ切り替えると Android (特に Samsung の電池管理) にプロセスごと
// 止められ、戻ってくると処理が途中で消えていた (2026-12-23 実機報告)。
// フォアグラウンドサービス + 実行中通知 + WakeLock で実行を生かし続ける。
// 状態は static に持ち、Activity は onResume でここから表示を復元する
// (Activity が作り直されても、同じプロセスにいる限り状態は残る)。
public final class RunService extends Service {
    // ---- Activity と共有する実行状態 ----
    public static volatile boolean running = false;
    // cancelRequested = 「やめる」が押された (UI の「やめています…」用)。
    // cancelled = ワーカーが実際に中止で終わった (最終表示の振り分け用)。
    public static volatile boolean cancelRequested = false;
    public static volatile boolean cancelled = false;
    // 通知の「やめる」アクションが配達してくる Intent の action
    static final String ACTION_CANCEL = "jp.remu.vol.CANCEL_RUN";
    public static volatile boolean mastering = true;
    public static volatile boolean finished = false;
    public static volatile String error = null;
    public static volatile File resultFile = null;
    public static volatile String inputName = "";
    public static volatile String inputPath = null;
    public static volatile long startAtMs = 0;
    public static volatile double progressFrac = -1;   // エンジンの progression (不明なら -1)
    public static volatile int logVersion = 0;
    static final StringBuilder logBuf = new StringBuilder();

    // ---- 自動保存 (完了時に結果を届く場所へ置く) の状態 ----
    // 保存先は設定で選べる (SharedPreferences の dest_tree_uri に SAF の
    // ツリー URI)。未設定なら既定の保存先で、SDカードがあれば SDカード側の
    // Movies/REMUJP_VOL、無ければ本体の Movies/REMUJP_VOL (本人の希望:
    // 本体のムービーには溜めたくない、2026-12-23)。選んだフォルダーが
    // 使えなくなっていたら既定へフォールバックし、その旨を UI に出す。
    static final String PREF_DEST_URI = "dest_tree_uri";
    // パスそのものは言語に依らない (フォルダー名)。表示は sd_place_label で組む。
    static final String DEFAULT_PLACE_LABEL = "Movies/REMUJP_VOL";
    public static volatile boolean autoSaved = false;
    public static volatile boolean autoSaveFallback = false;  // 選択先が使えず既定に保存した
    public static volatile String autoSaveName = null;        // 実際に保存されたファイル名
    public static volatile String autoSavePlace = null;       // 表示用の保存先
    public static volatile String autoSaveError = null;       // 自動保存できなかった理由
    public static volatile String autoSaveNote = null;        // 付記 (例: SDが使えず本体に保存した)

    // ---- 一括処理 (複数ファイルを順番に処理) の状態 ----
    // batchMode は「最後の実行が一括だった」ことも兼ね、Activity が
    // まとめ表示と単一表示を切り替えるのに使う。次の選択/実行でリセット。
    public static volatile boolean batchMode = false;
    public static volatile int batchTotal = 0;
    public static volatile int batchIndex = 0;          // 処理中の番号 (1始まり)
    public static volatile String batchCurrentName = "";
    public static volatile int batchDoneCount = 0;
    public static volatile List<String> batchFailedNames = new ArrayList<>();
    // 失敗したファイル名 + 理由 (どの段階で落ちたか)。まとめ表示と完了通知は
    // こちらを使い、名前だけでは終わらせない (理由が見えることが大事)。
    public static volatile List<String> batchFailedDetails = new ArrayList<>();

    static final int NOTIF_ID = 1;
    static final int DONE_NOTIF_ID = 2;
    static final String CHANNEL_ID = "run";

    NotificationManager nm;
    PowerManager.WakeLock wakeLock;
    final Handler notifHandler = new Handler(Looper.getMainLooper());
    final Runnable notifTick = new Runnable() {
        @Override public void run() {
            if (!running) return;
            if (nm != null) nm.notify(NOTIF_ID, buildRunNotification());
            notifHandler.postDelayed(this, 1000);
        }
    };

    public static String logSnapshot() {
        synchronized (logBuf) { return logBuf.toString(); }
    }

    // 「やめる」。画面のボタンと通知のアクション (onStartCommand 経由)
    // の両方から呼ばれる。実行中の外部プロセスを実際に止め (Core 側が
    // destroy する)、ワーカーは Core.Cancelled でほどけて、片付けと
    // 「やめました」表示に入る。一括処理では現在のファイルで止まり、
    // 残りのキューは処理しない。
    public static void requestCancel() {
        if (!running) return;
        cancelRequested = true;
        Core.requestCancel();
    }

    // やめた時に、処理中だったファイルの作りかけを作業フォルダーから
    // 消す。一括で既に自動保存済みの分や、batch_results への退避分
    // (完了扱いのファイル) には触らない。
    static void deletePartials(File workDir) {
        String[] names = { "level.mp4", "level.m4a", "mastered.mp4",
            "mastered.wav", "src.wav", "balanced.wav", "level-src.wav" };
        for (String n : names) {
            try { new File(workDir, n).delete(); } catch (Exception ignored) { }
        }
    }

    // Core の進捗リスナーも、Activity のローカル表示も、ここへ集める。
    public static void appendLog(String s) {
        synchronized (logBuf) {
            logBuf.append(s).append('\n');
            if (logBuf.length() > 200_000) logBuf.delete(0, logBuf.length() - 200_000);
        }
        logVersion++;
        // エンジンの進捗行 "progression: 0.42" を拾う (Windows版と同じ見方)。
        int k = s.indexOf("progression:");
        if (k >= 0) {
            try {
                String rest = s.substring(k + "progression:".length()).trim().split("\\s+")[0];
                double v = Double.parseDouble(rest);
                if (v >= 0 && v <= 1) progressFrac = v;
            } catch (Exception ignored) { }
        }
    }

    public static void startRun(Context ctx, boolean masteringMode, boolean balanceFirst,
                                double targetLufs, File input, String name) {
        Intent i = new Intent(ctx, RunService.class);
        i.putExtra("mastering", masteringMode);
        i.putExtra("balance", balanceFirst);
        i.putExtra("target_lufs", targetLufs);
        i.putExtra("input", input.getAbsolutePath());
        i.putExtra("inputName", name);
        if (Build.VERSION.SDK_INT >= 26) ctx.startForegroundService(i);
        else ctx.startService(i);
    }

    // 一括処理の開始。設定 (モード/バランス/目標LUFS) は全ファイル共通で1セット。
    public static void startBatch(Context ctx, boolean masteringMode, boolean balanceFirst,
                                  double targetLufs, List<File> inputs, List<String> names) {
        Intent i = new Intent(ctx, RunService.class);
        i.putExtra("mastering", masteringMode);
        i.putExtra("balance", balanceFirst);
        i.putExtra("target_lufs", targetLufs);
        ArrayList<String> paths = new ArrayList<>();
        for (File f : inputs) paths.add(f.getAbsolutePath());
        i.putStringArrayListExtra("batchPaths", paths);
        i.putStringArrayListExtra("batchNames", new ArrayList<>(names));
        if (Build.VERSION.SDK_INT >= 26) ctx.startForegroundService(i);
        else ctx.startService(i);
    }

    Core createCore(File workDir) throws IOException {
        String libDir = getApplicationInfo().nativeLibraryDir;
        File cache = new File(getFilesDir(), "sound_quality2_cache");
        if (!cache.exists()) {
            try (InputStream in = getAssets().open("sound_quality2_cache");
                 OutputStream out = new FileOutputStream(cache)) {
                byte[] buf = new byte[65536]; int n;
                while ((n = in.read(buf)) > 0) out.write(buf, 0, n);
            }
        }
        return new Core(libDir + "/libffmpeg.so", libDir + "/libphaselimiter.so",
            cache.getAbsolutePath(), workDir.getAbsolutePath());
    }

    void createChannel() {
        if (Build.VERSION.SDK_INT >= 26) {
            NotificationChannel ch = new NotificationChannel(
                CHANNEL_ID, getString(R.string.channel_name),
                NotificationManager.IMPORTANCE_LOW);
            ch.setDescription(getString(R.string.channel_desc));
            nm.createNotificationChannel(ch);
        }
    }

    Notification buildRunNotification() {
        Intent open = new Intent(this, MainActivity.class);
        open.setFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP | Intent.FLAG_ACTIVITY_CLEAR_TOP);
        PendingIntent pi = PendingIntent.getActivity(this, 0, open,
            PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
        long elapsed = Math.max(0, (System.currentTimeMillis() - startAtMs) / 1000);
        String elapsedText = getString(R.string.notif_elapsed,
            String.format(Locale.US, "%d:%02d", elapsed / 60, elapsed % 60));
        String text = elapsedText;
        if (batchMode && batchTotal > 0) {
            // 一括の時は「何件目/何件中か + 現在のファイル名」を出す。
            text = getString(R.string.batch_progress,
                batchIndex, batchTotal, batchCurrentName) + "  " + elapsedText;
        }
        Notification.Builder b = Build.VERSION.SDK_INT >= 26
            ? new Notification.Builder(this, CHANNEL_ID)
            : new Notification.Builder(this);
        b.setSmallIcon(getApplicationInfo().icon)
         .setContentTitle(getString(mastering
             ? R.string.running_mastering : R.string.running_level))
         .setContentText(text)
         .setContentIntent(pi)
         .setOngoing(true)
         .setOnlyAlertOnce(true);
        // 「やめる」アクション (アプリを開かずに止める)
        Intent cancelIntent = new Intent(this, RunService.class);
        cancelIntent.setAction(ACTION_CANCEL);
        PendingIntent cancelPi = PendingIntent.getService(this, 2, cancelIntent,
            PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
        b.addAction(android.R.drawable.ic_menu_close_clear_cancel,
            getString(R.string.cancel_btn), cancelPi);
        if (batchMode && batchTotal > 0 && batchIndex > 0 && progressFrac >= 0) {
            double overall = (batchIndex - 1 + progressFrac) / batchTotal;
            b.setProgress(100, (int) (overall * 100), false);
        }
        else if (progressFrac >= 0) b.setProgress(100, (int) (progressFrac * 100), false);
        else b.setProgress(0, 0, true);
        return b.build();
    }

    // 終了後は実行中通知を消し、完了/失敗の通知を1つ残す (タップで消える)。
    void postDoneNotification() {
        Intent open = new Intent(this, MainActivity.class);
        open.setFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP | Intent.FLAG_ACTIVITY_CLEAR_TOP);
        PendingIntent pi = PendingIntent.getActivity(this, 1, open,
            PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
        Notification.Builder b = Build.VERSION.SDK_INT >= 26
            ? new Notification.Builder(this, CHANNEL_ID)
            : new Notification.Builder(this);
        String doneText;
        if (cancelled) {
            doneText = batchMode
                ? getString(R.string.batch_cancelled_fmt, batchDoneCount)
                : inputName;
        }
        else if (batchMode) {
            doneText = getString(R.string.batch_summary,
                batchDoneCount, batchFailedNames.size());
            List<String> fails = !batchFailedDetails.isEmpty()
                ? batchFailedDetails : batchFailedNames;
            if (!fails.isEmpty()) {
                doneText += "  " + getString(R.string.batch_failed_label,
                    android.text.TextUtils.join(", ", fails));
            }
        }
        else if (!finished) doneText = String.valueOf(error);
        else if (autoSaved) doneText = getString(R.string.notif_done_saved,
            autoSaveName, autoSavePlace);
        else if (resultFile != null) doneText = getString(
            R.string.notif_done_autosave_failed, resultFile.getName());
        else doneText = "";
        b.setSmallIcon(getApplicationInfo().icon)
         .setContentTitle(getString(cancelled ? R.string.cancelled_msg
             : finished ? R.string.notif_done_title : R.string.notif_failed_title))
         .setContentText(doneText)
         .setContentIntent(pi)
         .setAutoCancel(true);
        nm.notify(DONE_NOTIF_ID, b.build());
    }

    @Override public int onStartCommand(Intent intent, int flags, int startId) {
        if (intent == null) { stopSelf(); return START_NOT_STICKY; }
        // 通知の「やめる」アクション。サービスは foreground で走って
        // いるので、この Intent の配達で onStartCommand が呼ばれる。
        if (ACTION_CANCEL.equals(intent.getAction())) {
            requestCancel();
            return START_NOT_STICKY;
        }
        if (running) return START_NOT_STICKY;   // 二重起動は無視する
        final boolean m = intent.getBooleanExtra("mastering", true);
        final boolean bal = intent.getBooleanExtra("balance", true);
        final double tgt = MainActivity.sanitizeTargetLufs(
            intent.getDoubleExtra("target_lufs", MainActivity.DEFAULT_TARGET_LUFS));
        final ArrayList<String> batchPaths = intent.getStringArrayListExtra("batchPaths");
        final ArrayList<String> batchNames = intent.getStringArrayListExtra("batchNames");
        final boolean isBatch = batchPaths != null && !batchPaths.isEmpty()
            && batchNames != null && batchNames.size() == batchPaths.size();
        final File input = isBatch ? null : new File(intent.getStringExtra("input"));
        mastering = m;
        batchMode = isBatch;
        batchTotal = isBatch ? batchPaths.size() : 0;
        batchIndex = 0;
        batchCurrentName = "";
        batchDoneCount = 0;
        batchFailedNames = new ArrayList<>();
        batchFailedDetails = new ArrayList<>();
        if (isBatch) {
            // 最初の通知から進み具合が見えるよう、先頭のファイルで初期化する。
            batchIndex = 1;
            batchCurrentName = batchNames.get(0);
            inputName = batchNames.get(0);
            inputPath = batchPaths.get(0);
        } else {
            inputName = intent.getStringExtra("inputName");
            inputPath = input.getAbsolutePath();
        }
        finished = false; error = null; resultFile = null;
        cancelRequested = false; cancelled = false;
        Core.resetCancel();
        autoSaved = false; autoSaveFallback = false;
        autoSaveName = null; autoSavePlace = null; autoSaveError = null;
        autoSaveNote = null;
        progressFrac = -1;
        synchronized (logBuf) { logBuf.setLength(0); }
        logVersion++;
        startAtMs = System.currentTimeMillis();
        running = true;

        nm = (NotificationManager) getSystemService(NOTIFICATION_SERVICE);
        createChannel();
        // フォアグラウンド化は startForegroundService から 5 秒以内が必須。
        // 種別は dataSync。本来は mediaProcessing (API 35+) が意味的に正しいが、
        // コンパイル SDK 34 の aapt2 がその値を知らず manifest に宣言できない
        // ため、ツールチェーンを SDK 35 に上げるまでは dataSync で代替する
        // (起動は常に前面の画面からなので、dataSync の背景起動制限には当たらない)。
        if (Build.VERSION.SDK_INT >= 29) {
            startForeground(NOTIF_ID, buildRunNotification(),
                ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC);
        } else {
            startForeground(NOTIF_ID, buildRunNotification());
        }
        notifHandler.postDelayed(notifTick, 1000);

        // 画面オフで CPU が眠るとエンジンが進まなくなるので、実行中だけ
        // 部分 WakeLock を持つ (上限 3 時間の安全弁付き、終了時に解放)。
        PowerManager pm = (PowerManager) getSystemService(POWER_SERVICE);
        wakeLock = pm.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "remuvol:run");
        wakeLock.setReferenceCounted(false);
        wakeLock.acquire(3 * 60 * 60 * 1000L);

        new Thread(() -> {
            try {
                File workDir = new File(getCacheDir(), "work");
                workDir.mkdirs();
                Core core = createCore(workDir);
                if (isBatch) {
                    runBatch(core, workDir, m, bal, tgt, batchPaths, batchNames);
                } else {
                    try {
                        File out = processOne(core, workDir, input, m, bal, tgt);
                        resultFile = out;
                        autoSaveResult(out);   // 失敗しても結果そのものは手動保存用に残す
                        finished = true;
                    } catch (Core.Cancelled c) {
                        // やめた時は失敗扱いにしない。作りかけは片付け、
                        // 結果ファイルは無いものとして画面をほどく。
                        cancelled = true;
                        resultFile = null;
                        deletePartials(workDir);
                        appendLog(getString(R.string.cancelled_msg));
                    }
                }
            } catch (Exception e) {
                error = e.getMessage();
                appendLog(getString(R.string.log_failed, e.getMessage()));
            } finally {
                running = false;
                notifHandler.removeCallbacks(notifTick);
                postDoneNotification();
                stopForeground(STOP_FOREGROUND_REMOVE);
                if (wakeLock != null && wakeLock.isHeld()) wakeLock.release();
                stopSelf();
            }
        }).start();
        return START_NOT_STICKY;
    }

    // 1ファイル分の処理 (エンジン実行+完了ログ)。単一実行と一括で共用。
    File processOne(Core core, File workDir, File in, boolean m, boolean bal,
                    double targetLufs) throws Exception {
        File out = m
            ? core.mastering(in, workDir, bal, RunService::appendLog)
            : core.level(in, workDir, targetLufs, RunService::appendLog);
        appendLog(getString(R.string.log_done, out.getName(), out.length()));
        return out;
    }

    // 一括処理: 順番に1つずつ処理し、終わったものから自動保存する。
    // 個別ファイルの失敗では全体を止めず、失敗したファイル名を記録する。
    // 処理できても自動保存できなかったファイルは、次のファイルで
    // workDir の出力が上書きされる前に batch_results へ退避し、
    // 失敗として数える (まとめに名前が出る)。
    void runBatch(Core core, File workDir, boolean m, boolean bal, double targetLufs,
                  List<String> paths, List<String> names) {
        List<String> failed = new ArrayList<>();
        List<String> failedDetails = new ArrayList<>();
        int done = 0;
        for (int i = 0; i < paths.size(); i++) {
            // 「やめる」が押されていたら、次のファイルには進まない
            if (cancelRequested) { cancelled = true; break; }
            batchIndex = i + 1;
            batchCurrentName = names.get(i);
            inputName = names.get(i);
            inputPath = paths.get(i);
            progressFrac = -1;
            autoSaved = false; autoSaveFallback = false;
            autoSaveName = null; autoSavePlace = null;
            autoSaveError = null; autoSaveNote = null;
            appendLog(getString(R.string.log_batch_item,
                batchIndex, batchTotal, batchCurrentName));
            try {
                File out = processOne(core, workDir, new File(paths.get(i)), m, bal, targetLufs);
                autoSaveResult(out);
                if (autoSaved) {
                    done++;
                } else {
                    File kept = preserveBatchResult(out);
                    appendLog(getString(R.string.log_batch_kept,
                        kept != null ? kept.getName() : out.getName()));
                    failed.add(names.get(i));
                    // 理由も一緒に残す (自動保存のどこで落ちたか)。
                    String reason = autoSaveError != null
                        ? autoSaveError : "auto-save failed";
                    failedDetails.add(names.get(i) + " (" + reason + ")");
                }
            } catch (Core.Cancelled c) {
                // やめた時は失敗に数えない。現在のファイルの作りかけを
                // 片付けて、残りのキューは処理せずに終わる。完了済みの
                // 分 (自動保存済み) はそのまま残る。
                cancelled = true;
                deletePartials(workDir);
                appendLog(getString(R.string.cancelled_msg));
                break;
            } catch (Exception e) {
                appendLog(getString(R.string.log_failed, e.getMessage()));
                failed.add(names.get(i));
                failedDetails.add(names.get(i) + " ("
                    + String.valueOf(e.getMessage()) + ")");
            }
        }
        batchDoneCount = done;
        batchFailedNames = failed;
        batchFailedDetails = failedDetails;
        resultFile = null;
        finished = done > 0;
        if (!finished && !cancelled) {
            error = getString(R.string.batch_summary, done, failed.size());
        }
        if (cancelled) {
            appendLog(getString(R.string.batch_cancelled_fmt, done));
        } else {
            appendLog(getString(R.string.batch_summary, done, failed.size()));
        }
        if (!failedDetails.isEmpty()) {
            appendLog(getString(R.string.batch_failed_label,
                android.text.TextUtils.join(", ", failedDetails)));
        }
    }

    // 自動保存できなかった一括の結果を、アプリ内に退避する (名前は
    // 自動保存と同じ規則: 入力名 + モード + 拡張子、重なれば連番)。
    File preserveBatchResult(File out) {
        try {
            File dir = new File(getCacheDir(), "work/batch_results");
            if (!dir.exists()) dir.mkdirs();
            String ext = out.getName().substring(out.getName().lastIndexOf('.'));
            Set<String> existing = new HashSet<>();
            String[] list = dir.list();
            if (list != null) for (String n : list)
                existing.add(n.toLowerCase(Locale.US));
            File dest = new File(dir, uniqueName(resultBaseName(), ext, existing));
            try (InputStream in = new FileInputStream(out);
                 OutputStream os = new FileOutputStream(dest)) {
                copyStream(in, os);
            }
            return dest;
        } catch (Exception e) {
            return null;
        }
    }

    // ---- 自動保存 ----
    // 結果はキャッシュ領域 (cacheDir/work) にできるので、完了したら届く場所へ
    // コピーする。保存先が設定されていればそこへ、ダメなら既定へ落とす。
    // 既定は SDカード優先 (SD の Movies/REMUJP_VOL、無ければ・使えなければ
    // 本体の Movies/REMUJP_VOL)。どちらもダメな時だけ autoSaveError に
    // 理由を残し、結果ファイル自体は手動保存用にそのまま残す。

    static String mimeOf(String ext) {
        switch (ext.toLowerCase(Locale.US)) {
            case ".mp4": return "video/mp4";
            case ".m4a": return "audio/mp4";
            case ".wav": return "audio/wav";
            default: return "application/octet-stream";
        }
    }

    // 保存名: 入力名 + モード (_mastered / _level) + 結果の拡張子。
    // 手動保存の suggestName と同じ規則。
    String resultBaseName() {
        String base = (inputName == null || inputName.isEmpty()) ? "result" : inputName;
        int dot = base.lastIndexOf('.');
        if (dot > 0) base = base.substring(0, dot);
        base = base.replaceAll("[\\\\/:*?\"<>|]", "_");
        return base + (mastering ? "_mastered" : "_level");
    }

    static String uniqueName(String base, String ext, Set<String> existingLower) {
        String name = base + ext;
        int n = 2;
        while (existingLower.contains(name.toLowerCase(Locale.US))) {
            name = base + " (" + n + ")" + ext;
            n++;
        }
        return name;
    }

    static void copyStream(InputStream in, OutputStream out) throws IOException {
        byte[] buf = new byte[65536]; int n;
        while ((n = in.read(buf)) > 0) out.write(buf, 0, n);
    }

    void autoSaveResult(File out) {
        String name = out.getName();
        String ext = name.substring(name.lastIndexOf('.'));
        String base = resultBaseName();
        String mime = mimeOf(ext);
        String pref = getSharedPreferences("settings", MODE_PRIVATE)
            .getString(PREF_DEST_URI, null);
        autoSaveNote = null;
        if (pref != null && !pref.isEmpty()) {
            try {
                String folder = copyToTree(Uri.parse(pref), out, base, ext, mime);
                autoSaved = true;
                autoSavePlace = getString(R.string.folder_place, folder);
                appendLog(getString(R.string.log_autosave,
                    autoSavePlace, autoSaveName));
                return;
            } catch (Exception e) {
                autoSaveFallback = true;
                appendLog(getString(R.string.log_chosen_unusable,
                    e.getMessage(), defaultPlaceLabel(this)));
            }
        }
        try {
            copyToDefault(out, base, ext, mime);   // autoSavePlace は実際に使った先
            autoSaved = true;
            appendLog(getString(R.string.log_autosave,
                autoSavePlace, autoSaveName));
        } catch (Exception e) {
            autoSaveError = e.getMessage();
            appendLog(getString(R.string.log_autosave_failed, e.getMessage()));
        }
    }

    // SAF で選ばれたフォルダーへ DocumentsContract 経由で書く
    // (androidx.documentfile は使わない)。戻り値はフォルダーの表示名。
    String copyToTree(Uri treeUri, File out, String base, String ext, String mime)
            throws Exception {
        ContentResolver cr = getContentResolver();
        String treeDocId = DocumentsContract.getTreeDocumentId(treeUri);
        Uri docUri = DocumentsContract.buildDocumentUriUsingTree(treeUri, treeDocId);
        String folderName = null;
        try (Cursor c = cr.query(docUri,
                new String[]{DocumentsContract.Document.COLUMN_DISPLAY_NAME},
                null, null, null)) {
            if (c != null && c.moveToFirst()) folderName = c.getString(0);
            else throw new IllegalStateException(getString(R.string.err_folder_not_found));
        }
        Set<String> existing = new HashSet<>();
        Uri children = DocumentsContract.buildChildDocumentsUriUsingTree(treeUri, treeDocId);
        try (Cursor c = cr.query(children,
                new String[]{DocumentsContract.Document.COLUMN_DISPLAY_NAME},
                null, null, null)) {
            if (c != null) while (c.moveToNext()) {
                String n = c.getString(0);
                if (n != null) existing.add(n.toLowerCase(Locale.US));
            }
        }
        String name = uniqueName(base, ext, existing);
        Uri created = DocumentsContract.createDocument(cr, docUri, mime, name);
        if (created == null)
            throw new IllegalStateException(getString(R.string.err_create_failed));
        try (InputStream in = new FileInputStream(out);
             OutputStream os = cr.openOutputStream(created)) {
            if (os == null)
                throw new IllegalStateException(getString(R.string.err_open_write_failed));
            copyStream(in, os);
        } catch (Exception e) {
            try { DocumentsContract.deleteDocument(cr, created); } catch (Exception ignored) { }
            throw e;
        }
        // プロバイダが名前を変えた場合に備え、実際の表示名を読み直して報告する。
        try (Cursor c = cr.query(created,
                new String[]{DocumentsContract.Document.COLUMN_DISPLAY_NAME},
                null, null, null)) {
            if (c != null && c.moveToFirst() && c.getString(0) != null) name = c.getString(0);
        } catch (Exception ignored) { }
        autoSaveName = name;
        return folderName;
    }

    // ---- 既定の保存先 (SDカード優先) ----
    // 本人の希望 (2026-12-23): 本体のムービーには溜めたくないので、保存先を
    // 選んでいない時は、SDカードがあれば SD の Movies/REMUJP_VOL を既定に
    // する。SD が保存時に抜けていた等で使えなければ、本体の
    // Movies/REMUJP_VOL へ落とし、その旨を完了表示に出す (autoSaveNote)。

    // リムーバブルで非プライマリなマウント済みボリューム (= SDカード) を探す。
    static StorageVolume findSdVolume(Context ctx) {
        try {
            StorageManager sm =
                (StorageManager) ctx.getSystemService(Context.STORAGE_SERVICE);
            if (sm == null) return null;
            for (StorageVolume v : sm.getStorageVolumes()) {
                if (v.isRemovable() && !v.isPrimary()
                        && Environment.MEDIA_MOUNTED.equals(v.getState()))
                    return v;
            }
        } catch (Exception ignored) { }
        return null;
    }

    // SDカードの MediaStore ボリューム名 (API 29+ でだけ呼ばれる)。
    // 無ければ null。API 30+ は StorageVolume から取れる。29 は
    // StorageVolume に名前が無いので、MediaStore のボリューム一覧から
    // プライマリ以外を選ぶ。
    static String sdVolumeName(Context ctx) {
        StorageVolume sd = findSdVolume(ctx);
        if (sd == null) return null;
        if (Build.VERSION.SDK_INT >= 30) {
            try {
                String n = sd.getMediaStoreVolumeName();
                if (n != null) return n;
            } catch (Exception ignored) { }
        }
        try {
            for (String n : MediaStore.getExternalVolumeNames(ctx)) {
                if (!MediaStore.VOLUME_EXTERNAL_PRIMARY.equals(n)) return n;
            }
        } catch (Exception ignored) { }
        return null;
    }

    // API 28 以下の直接書き用: SDカード直下の Movies/REMUJP_VOL。
    // アプリ専用フォルダーのパスからボリュームのルートを取り出す。
    // SD が無ければ null。
    static File sdMoviesDir(Context ctx) {
        try {
            StorageManager sm =
                (StorageManager) ctx.getSystemService(Context.STORAGE_SERVICE);
            if (sm == null) return null;
            File[] dirs = ctx.getExternalFilesDirs(null);
            if (dirs == null) return null;
            for (int i = 1; i < dirs.length; i++) {
                if (dirs[i] == null) continue;
                StorageVolume v = sm.getStorageVolume(dirs[i]);
                if (v == null || !v.isRemovable() || v.isPrimary()) continue;
                String path = dirs[i].getAbsolutePath();
                int k = path.indexOf("/Android/data/");
                if (k < 0) continue;
                return new File(new File(path.substring(0, k), "Movies"), "REMUJP_VOL");
            }
        } catch (Exception ignored) { }
        return null;
    }

    // 未設定時の既定が実際にどこになるか (表示用)。SD が使える時は SD の表示。
    public static String defaultPlaceLabel(Context ctx) {
        boolean sd = Build.VERSION.SDK_INT >= 29
            ? sdVolumeName(ctx) != null
            : sdMoviesDir(ctx) != null;
        return sd ? sdPlaceLabel(ctx) : DEFAULT_PLACE_LABEL;
    }

    // SDカード側の保存先の表示名 (文言はリソース、パス部分は言語に依らない)。
    static String sdPlaceLabel(Context ctx) {
        return ctx.getString(R.string.sd_place_label, DEFAULT_PLACE_LABEL);
    }

    // 既定の保存先へ書く。SD があれば先に SD を試し、ダメなら本体へ落とす。
    // autoSavePlace には実際に使った先の表示名が入る。
    // API 29+ は MediaStore (権限不要)、26–28 は共有フォルダーへ直接
    // (WRITE_EXTERNAL_STORAGE が要る。無い時は例外にして手動保存に委ねる)。
    void copyToDefault(File out, String base, String ext, String mime) throws Exception {
        if (Build.VERSION.SDK_INT >= 29) {
            String vn = sdVolumeName(this);
            if (vn != null) {
                try {
                    copyViaMediaStore(vn, out, base, ext, mime);
                    autoSavePlace = sdPlaceLabel(this);
                    return;
                } catch (Exception e) {
                    appendLog(getString(R.string.log_sd_failed,
                        e.getMessage(), DEFAULT_PLACE_LABEL));
                    autoSaveNote = getString(R.string.autosave_note_sd);
                }
            }
            copyViaMediaStore(MediaStore.VOLUME_EXTERNAL_PRIMARY, out, base, ext, mime);
            autoSavePlace = DEFAULT_PLACE_LABEL;
        } else {
            if (checkSelfPermission(android.Manifest.permission.WRITE_EXTERNAL_STORAGE)
                    != PackageManager.PERMISSION_GRANTED)
                throw new IllegalStateException(
                    getString(R.string.err_no_storage_permission));
            File sdDir = sdMoviesDir(this);
            if (sdDir != null) {
                try {
                    copyDirect(sdDir, out, base, ext, mime);
                    autoSavePlace = sdPlaceLabel(this);
                    return;
                } catch (Exception e) {
                    appendLog(getString(R.string.log_sd_failed,
                        e.getMessage(), DEFAULT_PLACE_LABEL));
                    autoSaveNote = getString(R.string.autosave_note_sd);
                }
            }
            File dir = new File(Environment.getExternalStoragePublicDirectory(
                Environment.DIRECTORY_MOVIES), "REMUJP_VOL");
            copyDirect(dir, out, base, ext, mime);
            autoSavePlace = DEFAULT_PLACE_LABEL;
        }
    }

    // MediaStore 経由で volumeName のボリュームの Movies/REMUJP_VOL へ書く
    // (API 29+、権限不要)。
    void copyViaMediaStore(String volumeName, File out, String base, String ext,
                           String mime) throws Exception {
        ContentResolver cr = getContentResolver();
        Uri collection = mime.startsWith("video/")
            ? MediaStore.Video.Media.getContentUri(volumeName)
            : MediaStore.Audio.Media.getContentUri(volumeName);
        Set<String> existing = new HashSet<>();
        try (Cursor c = cr.query(collection,
                new String[]{MediaStore.MediaColumns.DISPLAY_NAME},
                MediaStore.MediaColumns.RELATIVE_PATH + " LIKE ?",
                new String[]{"Movies/REMUJP_VOL%"}, null)) {
            if (c != null) while (c.moveToNext()) {
                String n = c.getString(0);
                if (n != null) existing.add(n.toLowerCase(Locale.US));
            }
        }
        String name = uniqueName(base, ext, existing);
        ContentValues v = new ContentValues();
        v.put(MediaStore.MediaColumns.DISPLAY_NAME, name);
        v.put(MediaStore.MediaColumns.MIME_TYPE, mime);
        v.put(MediaStore.MediaColumns.RELATIVE_PATH, "Movies/REMUJP_VOL");
        v.put(MediaStore.MediaColumns.IS_PENDING, 1);
        Uri item = cr.insert(collection, v);
        if (item == null)
            throw new IllegalStateException(getString(R.string.err_mediastore_failed));
        try (InputStream in = new FileInputStream(out);
             OutputStream os = cr.openOutputStream(item)) {
            if (os == null)
                throw new IllegalStateException(getString(R.string.err_open_write_failed));
            copyStream(in, os);
        } catch (Exception e) {
            try { cr.delete(item, null, null); } catch (Exception ignored) { }
            throw e;
        }
        v.clear();
        v.put(MediaStore.MediaColumns.IS_PENDING, 0);
        cr.update(item, v, null, null);
        autoSaveName = name;
    }

    // 共有フォルダーへ直接書く (API 28 以下)。
    void copyDirect(File dir, File out, String base, String ext, String mime)
            throws Exception {
        if (!dir.exists() && !dir.mkdirs())
            throw new IllegalStateException(getString(R.string.err_mkdir_failed));
        Set<String> existing = new HashSet<>();
        String[] list = dir.list();
        if (list != null) for (String n : list) existing.add(n.toLowerCase(Locale.US));
        File dest = new File(dir, uniqueName(base, ext, existing));
        try (InputStream in = new FileInputStream(out);
             OutputStream os = new FileOutputStream(dest)) {
            copyStream(in, os);
        }
        MediaScannerConnection.scanFile(this,
            new String[]{dest.getAbsolutePath()}, new String[]{mime}, null);
        autoSaveName = dest.getName();
    }

    @Override public IBinder onBind(Intent intent) { return null; }

    @Override public void onDestroy() {
        notifHandler.removeCallbacks(notifTick);
        if (wakeLock != null && wakeLock.isHeld()) wakeLock.release();
        super.onDestroy();
    }
}
