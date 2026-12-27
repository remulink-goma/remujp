package jp.remu.movie;

import android.app.*;
import android.content.*;
import android.content.pm.ServiceInfo;
import android.os.*;
import java.io.*;
import java.util.*;

// 「仕上げる」全体 (区間をつなぐ → 音を整える → 保存先へ自動保存) を
// Activity の寿命から切り離すための受け皿。CUT試作の ExportService と
// VOL試作の RunService の作りを合わせたもの:
// 実作業はこのクラスの static なワーカー thread が持ち、Activity は
// 状態 (進行・ログ・結果) を読み直して表示するだけ。そのため、処理中に
// 別アプリへ切り替えて Activity が破棄されても、戻ってきた時に現在の
// 状態へ再接続できる。
// Foreground Service 本体は「プロセスを殺されにくくする＋通知を出す」殻。
// 種別は試作群と同じ dataSync (manifest 宣言と一致。理由は CUT試作の
// ExportService のコメント参照)。foreground 化に失敗したら Service は
// 静かに降りて、処理自体はプロセス内で続ける (処理は止めない)。
public final class FinishService extends Service {
    static final int NOTIF_ID = 1;
    static final String CHANNEL = "finish";
    // 通知の「やめる」アクションが配達してくる Intent の action
    static final String ACTION_CANCEL = "jp.remu.movie.CANCEL_FINISH";

    public static final int SOUND_NONE = 0, SOUND_LEVEL = 1, SOUND_MASTERING = 2;
    public static final int STAGE_CUT = 1, STAGE_LEVEL = 2, STAGE_MASTERING = 3;

    // ---- ジョブと状態 (プロセス内で共有。Activity が読み直す) ----
    public static final class Job {
        public final CutCore cutCore; public final SoundCore soundCore;
        public final String src; public final CutCore.Info info;
        public final List<double[]> spans; public final int soundMode;
        public final boolean balance; public final double targetLufs;
        public final File workDir; public final String outName;
        public Job(CutCore cutCore, SoundCore soundCore, String src,
                   CutCore.Info info, List<double[]> spans, int soundMode,
                   boolean balance, double targetLufs, File workDir,
                   String outName) {
            this.cutCore = cutCore; this.soundCore = soundCore; this.src = src;
            this.info = info; this.spans = spans; this.soundMode = soundMode;
            this.balance = balance; this.targetLufs = targetLufs;
            this.workDir = workDir; this.outName = outName;
        }
    }

    public static volatile boolean running = false;
    public static volatile boolean finished = false;
    // cancelRequested = 「やめる」が押された (UI の「やめています…」用)。
    // cancelled = ワーカーが実際に中止で終わった (最終表示の振り分け用)。
    public static volatile boolean cancelRequested = false;
    public static volatile boolean cancelled = false;
    public static volatile double progress = 0;
    public static volatile int stage = STAGE_CUT;
    public static volatile long startAtMs = 0;
    public static volatile String error = null;
    public static volatile File resultFile = null;
    public static volatile String resultName = "";
    // 自動保存の結果表示 (画面に出す1文)。未実施なら null
    public static volatile String autoSaveNote = null;
    public static volatile long jobSeq = 0;
    static final StringBuilder logBuf = new StringBuilder();
    static PowerManager.WakeLock wakeLock;

    public static String logSnapshot() {
        synchronized (logBuf) { return logBuf.toString(); }
    }
    static void appendLog(String s) {
        synchronized (logBuf) {
            logBuf.append(s).append('\n');
            if (logBuf.length() > 200_000)
                logBuf.delete(0, logBuf.length() - 200_000);
        }
    }

    // 仕上げ開始。ワーカー thread と WakeLock はここが持つ
    // (Service が foreground 化に失敗しても処理は続く)。
    public static synchronized void begin(Context ctx, Job job) {
        if (running) return;
        running = true; finished = false; progress = 0;
        cancelRequested = false; cancelled = false;
        CutCore.resetCancel();
        stage = STAGE_CUT;
        startAtMs = System.currentTimeMillis();
        error = null; resultFile = null; resultName = job.outName;
        autoSaveNote = null;
        synchronized (logBuf) { logBuf.setLength(0); }
        jobSeq++;
        try {
            PowerManager pm = (PowerManager) ctx.getSystemService(Context.POWER_SERVICE);
            wakeLock = pm.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "remujp-movie:finish");
            wakeLock.acquire(3 * 60 * 60 * 1000L); // 上限の保険。正常時は終わりに解放
        } catch (Exception e) { wakeLock = null; }
        final Context appCtx = ctx.getApplicationContext();
        Thread t = new Thread(() -> {
            try {
                runPipeline(appCtx, job);
            } catch (Exception e) {
                error = e.getMessage();
            } finally {
                running = false; finished = true;
                if (wakeLock != null && wakeLock.isHeld()) wakeLock.release();
                wakeLock = null;
            }
        }, "movie-finish");
        t.start();
    }

    // 「やめる」。画面のボタンと通知のアクション (onStartCommand 経由)
    // の両方から呼ばれる。実行中の外部プロセスを実際に止め、ワーカーは
    // CutCore.Cancelled でほどけて片付けと「やめました」表示に入る。
    public static void cancel() {
        if (!running) return;
        cancelRequested = true;
        CutCore.requestCancel();
    }

    // やめた時に、作りかけの作業ファイルを残さないための片付け。
    // 入力のコピー (input*) と区間の記録には触らない。自動保存は
    // 成功時にしか走らないので、保存先に中途半端な成果物は残らない。
    static void cleanupPartials(Job job) {
        String ext = CutCore.extOf(job.outName);
        String[] names = { "joined" + ext, "output" + ext,
            "src.wav", "balanced.wav", "mastered.wav", "level-src.wav",
            "audio.wav", "alist.txt", "vlist.txt" };
        for (String n : names) {
            try { new File(job.workDir, n).delete(); } catch (Exception ignored) { }
        }
        // 切り出しの片 (v<区間>_<節>.mkv) と音声の片 (a<区間>.wav)
        File[] files = job.workDir.listFiles();
        if (files != null) for (File f : files) {
            if (f.getName().matches("[va]\\d+(_\\d+)?\\.(mkv|wav)")) {
                try { f.delete(); } catch (Exception ignored) { }
            }
        }
    }

    static void runPipeline(Context appCtx, Job job) throws Exception {
        String ext = CutCore.extOf(job.outName);
        File result;
        try {
            // 段階1: 区間をつなぐ (区間が無ければ全体が1区間として渡ってくる)
            stage = STAGE_CUT;
            File joined = new File(job.workDir, "joined" + ext);
            if (joined.exists()) joined.delete();
            final boolean hasSound = job.soundMode != SOUND_NONE;
            job.cutCore.cut(job.src, job.info, job.spans, job.workDir, joined,
                new CutCore.Listener() {
                    @Override public void say(String s) { appendLog(s); }
                    @Override public void progress(double p) {
                        progress = hasSound ? p * 0.55 : p;
                    }
                });
            result = joined;
            CutCore.throwIfCancelled();
            // 段階2: 音を整える
            if (hasSound) {
                stage = job.soundMode == SOUND_LEVEL ? STAGE_LEVEL : STAGE_MASTERING;
                File out = new File(job.workDir, "output" + ext);
                if (out.exists()) out.delete();
                if (job.soundMode == SOUND_LEVEL) {
                    progress = 0.6;
                    // 音量調整のバランスは常時 (スイッチはマスタリング専用)。
                    job.soundCore.level(joined, out, job.targetLufs,
                        FinishService::appendLog);
                } else {
                    job.soundCore.mastering(joined, out, job.balance, s -> {
                        // エンジンの進捗行 "progression: 0.42" を全体の進捗へ写す
                        int k = s.indexOf("progression:");
                        if (k >= 0) {
                            try {
                                String rest = s.substring(k + "progression:".length())
                                    .trim().split("\\s+")[0];
                                double v = Double.parseDouble(rest);
                                if (v >= 0 && v <= 1) progress = 0.55 + 0.45 * v;
                            } catch (Exception ignored) {}
                        }
                        appendLog(s);
                    });
                }
                result = out;
            }
            // 自動保存の直前にも確認する (やめたのに保存だけ走る、を防ぐ)
            CutCore.throwIfCancelled();
        } catch (CutCore.Cancelled c) {
            cancelled = true;
            resultFile = null;
            cleanupPartials(job);
            appendLog(appCtx.getString(R.string.cancelled_msg));
            return;
        }
        progress = 1;
        resultFile = result;
        // 「結果を保存」を押し忘れても残るよう、設定した保存先へ自動で
        // コピーする。失敗しても仕上げ自体は成功扱いで、手動保存に委ねる
        // (文言だけ画面へ残す)。
        try {
            AutoDest.Result r = AutoDest.saveResult(appCtx, result, job.outName);
            autoSaveNote = r.fallbackReason != null
                ? appCtx.getString(R.string.autosave_fallback_fmt,
                    r.fallbackReason, r.placedLabel)
                : appCtx.getString(R.string.autosave_fmt, r.placedLabel);
        } catch (Exception e) {
            autoSaveNote = appCtx.getString(R.string.autosave_failed_fmt,
                e.getMessage());
        }
    }

    // ---- Service 本体 (foreground 化と通知の更新だけ) ----
    final Handler ui = new Handler(Looper.getMainLooper());
    final Runnable updater = new Runnable() {
        @Override public void run() {
            NotificationManager nm = (NotificationManager) getSystemService(Context.NOTIFICATION_SERVICE);
            if (running) {
                nm.notify(NOTIF_ID, buildNotification(stageText(), (int) (progress * 100), true));
                ui.postDelayed(this, 500);
            } else {
                // 終わったら最終状態を1回出して降りる
                if (finished)
                    nm.notify(NOTIF_ID, buildNotification(
                        getString(cancelled ? R.string.cancelled_msg
                            : error == null ? R.string.notif_done : R.string.notif_failed),
                        -1, false));
                stopForeground(false);
                stopSelf();
            }
        }
    };

    String stageText() {
        long elapsed = Math.max(0, (System.currentTimeMillis() - startAtMs) / 1000);
        String base = getString(stage == STAGE_CUT ? R.string.notif_cutting
            : stage == STAGE_LEVEL ? R.string.notif_leveling
            : R.string.notif_mastering);
        return getString(R.string.notif_elapsed_fmt, base,
            String.format(Locale.US, "%d:%02d", elapsed / 60, elapsed % 60));
    }

    @Override public void onCreate() {
        super.onCreate();
        NotificationManager nm = (NotificationManager) getSystemService(Context.NOTIFICATION_SERVICE);
        nm.createNotificationChannel(new NotificationChannel(
            CHANNEL, getString(R.string.channel_finish), NotificationManager.IMPORTANCE_LOW));
    }

    @Override public int onStartCommand(Intent intent, int flags, int startId) {
        // 通知の「やめる」アクション。サービスは既に foreground で
        // 走っているので、この Intent の配達で onStartCommand が呼ばれる。
        if (intent != null && ACTION_CANCEL.equals(intent.getAction())) {
            cancel();
            return START_NOT_STICKY;
        }
        if (!running && !finished) { stopSelf(); return START_NOT_STICKY; }
        boolean fg = false;
        try {
            if (Build.VERSION.SDK_INT >= 29) {
                startForeground(NOTIF_ID, buildNotification(stageText(), 0, true),
                    ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC);
            } else {
                startForeground(NOTIF_ID, buildNotification(stageText(), 0, true));
            }
            fg = true;
        } catch (Throwable t) {
            fg = false;
        }
        if (!fg) { stopSelf(); return START_NOT_STICKY; }
        ui.removeCallbacks(updater);
        ui.post(updater);
        return START_NOT_STICKY;
    }

    Notification buildNotification(String text, int pct, boolean ongoing) {
        Intent open = new Intent(this, MainActivity.class);
        open.setFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP);
        PendingIntent pi = PendingIntent.getActivity(this, 0, open,
            PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
        Notification.Builder b = new Notification.Builder(this, CHANNEL)
            .setSmallIcon(getApplicationInfo().icon)
            .setContentTitle(getString(R.string.app_name))
            .setContentText(text)
            .setOngoing(ongoing)
            .setContentIntent(pi);
        if (pct >= 0) b.setProgress(100, pct, false);
        if (ongoing) {
            // 実行中だけ「やめる」アクションを付ける (アプリを開かずに止める)
            Intent ci = new Intent(this, FinishService.class);
            ci.setAction(ACTION_CANCEL);
            PendingIntent cpi = PendingIntent.getService(this, 1, ci,
                PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
            b.addAction(android.R.drawable.ic_menu_close_clear_cancel,
                getString(R.string.cancel_btn), cpi);
        }
        if (!ongoing) b.setAutoCancel(true);
        return b.build();
    }

    @Override public void onDestroy() {
        ui.removeCallbacks(updater);
        super.onDestroy();
    }

    @Override public IBinder onBind(Intent intent) { return null; }
}
