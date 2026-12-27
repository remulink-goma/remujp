package jp.remu.movie;

import android.content.*;
import android.content.pm.PackageManager;
import android.database.Cursor;
import android.net.Uri;
import android.os.Build;
import android.os.Environment;
import android.os.storage.StorageManager;
import android.os.storage.StorageVolume;
import android.provider.DocumentsContract;
import android.provider.MediaStore;
import android.provider.OpenableColumns;
import java.io.*;
import java.util.*;

// 書き出し結果の自動保存先。
// 完了したら「結果を保存」を押さなくても、決めたフォルダへ結果が残る
// ようにするためのもの (時間がかかる処理ほど、終わった頃には保存を
// 忘れているし、アプリを消したら一時置きの結果も消えるため)。
//
// 保存先は設定で選べる:
//  - SAF のフォルダピッカー (ACTION_OPEN_DOCUMENT_TREE) で一度選ぶ。
//    URI は SharedPreferences に残し、権限は永続化 (takePersistableUriPermission)
//    して保持する。選んだフォルダがあれば常にそちらが優先。
//  - 未設定なら既定の Movies/REMUJP_CUT。ただし本体の Movies を
//    汚したくないという本人の希望 (2026-12-23) で、取り外し可能な
//    SDカードがあればそちらの Movies/REMUJP_CUT を優先する
//    (API 29+ は MediaStore の SD ボリューム、API 26-28 は直書き)。
// 選んだフォルダや SD が使えなくなっていたら (権限が剥がれた・
// フォルダが消えた・SD が抜かれた・書き込み失敗) 次の保存先へ落とし、
// その旨を呼び出し側へ返す。
public final class AutoDest {
    static final String PREFS = "movie_prefs";
    static final String KEY_TREE_URI = "dest_tree_uri";
    public static final String DEFAULT_LABEL = "Movies/REMUJP_CUT";

    public static final class Result {
        // 実際に置いた場所の表示名 (例: "Movies/REMUJP_CUT/xxx_cut.mp4")
        public final String placedLabel;
        // 当初の保存先が使えず別の場所へ落ちた理由 (落ちていないなら null)。
        // 例: "選んだ保存先が使えなかったため" / "SDカードが使えなかったため"
        public final String fallbackReason;
        Result(String placedLabel, String fallbackReason) {
            this.placedLabel = placedLabel; this.fallbackReason = fallbackReason;
        }
    }

    // 既定への保存の結果 (実際に使った既定先の表示名つき)
    static final class DefaultOutcome {
        final String label;
        final String name;
        final String fallbackReason;
        DefaultOutcome(String label, String name, String fallbackReason) {
            this.label = label; this.name = name;
            this.fallbackReason = fallbackReason;
        }
    }

    // ---- 設定の読み書き ----
    public static Uri treeUri(Context ctx) {
        String s = ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            .getString(KEY_TREE_URI, null);
        if (s == null || s.isEmpty()) return null;
        try { return Uri.parse(s); } catch (Exception e) { return null; }
    }

    public static void setTreeUri(Context ctx, Uri uri) {
        ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit()
            .putString(KEY_TREE_URI, uri == null ? null : uri.toString()).apply();
    }

    public static void clearTreeUri(Context ctx) {
        Uri old = treeUri(ctx);
        if (old != null) {
            try {
                ctx.getContentResolver().releasePersistableUriPermission(old,
                    Intent.FLAG_GRANT_READ_URI_PERMISSION
                        | Intent.FLAG_GRANT_WRITE_URI_PERMISSION);
            } catch (Exception ignored) {}
        }
        setTreeUri(ctx, null);
    }

    // 永続化した書き込み権限がまだ生きているか
    static boolean hasPersistedWrite(Context ctx, Uri tree) {
        try {
            for (UriPermission p : ctx.getContentResolver().getPersistedUriPermissions())
                if (p.getUri().equals(tree) && p.isWritePermission()) return true;
        } catch (Exception ignored) {}
        return false;
    }

    // 選んだフォルダの表示名。ドキュメントIDのパス部分 (例: "Movies/フォルダ名")
    // を優先し、取れなければドキュメントの表示名、それも無ければ汎用の文言。
    static String treeLabel(Context ctx, Uri tree) {
        try {
            String docId = DocumentsContract.getTreeDocumentId(tree);
            int colon = docId.indexOf(':');
            String path = colon >= 0 ? docId.substring(colon + 1) : docId;
            if (path != null && !path.isEmpty()) return path;
        } catch (Exception ignored) {}
        try {
            Uri doc = DocumentsContract.buildDocumentUriUsingTree(tree,
                DocumentsContract.getTreeDocumentId(tree));
            try (Cursor c = ctx.getContentResolver().query(doc,
                    new String[]{OpenableColumns.DISPLAY_NAME}, null, null, null)) {
                if (c != null && c.moveToFirst() && c.getString(0) != null)
                    return c.getString(0);
            }
        } catch (Exception ignored) {}
        return ctx.getString(R.string.chosen_folder);
    }

    // ---- SDカード (既定の保存先は SD を優先) ----

    // マウント済みの取り外し可能ボリューム (SDカード)。無ければ null。
    static StorageVolume sdVolume(Context ctx) {
        try {
            StorageManager sm = (StorageManager)
                ctx.getSystemService(Context.STORAGE_SERVICE);
            if (sm == null) return null;
            for (StorageVolume v : sm.getStorageVolumes()) {
                if (!v.isPrimary() && v.isRemovable()
                        && Environment.MEDIA_MOUNTED.equals(v.getState()))
                    return v;
            }
        } catch (Exception ignored) {}
        return null;
    }

    // SDカードの MediaStore ボリューム名 (API 29+)。SD が無い/取れない
    // 場合は null。
    static String sdVolumeName(Context ctx) {
        if (sdVolume(ctx) == null) return null;
        if (Build.VERSION.SDK_INT >= 30) {
            try {
                String n = sdVolume(ctx).getMediaStoreVolumeName();
                if (n != null && !n.isEmpty()) return n;
            } catch (Exception ignored) {}
            return null;
        }
        // API 29: StorageVolume からボリューム名を取る公開APIが無いので、
        // MediaStore の外部ボリューム名一覧から本体以外を採る。
        try {
            for (String n : MediaStore.getExternalVolumeNames(ctx))
                if (!MediaStore.VOLUME_EXTERNAL_PRIMARY.equals(n)) return n;
        } catch (Exception ignored) {}
        return null;
    }

    // 表示用の SD の呼び名 (端末のロケールで "SDカード" 等)。
    // 取れなければ固定文言。
    static String sdLabel(Context ctx) {
        StorageVolume v = sdVolume(ctx);
        if (v != null) {
            try {
                String d = v.getDescription(ctx);
                if (d != null && !d.isEmpty()) return d;
            } catch (Exception ignored) {}
        }
        return ctx.getString(R.string.sd_card_name);
    }

    // API 26-28 用: SDカードのルートフォルダ。getExternalMediaDirs の
    // 2つ目以降 (本体以外) のうち取り外し可能ボリューム上のものを採り、
    // "<root>/Android/media/<pkg>" から root を逆算する。無ければ null。
    static File sdRootDir(Context ctx) {
        try {
            File[] dirs = ctx.getExternalMediaDirs();
            if (dirs == null) return null;
            StorageManager sm = (StorageManager)
                ctx.getSystemService(Context.STORAGE_SERVICE);
            for (int i = 1; i < dirs.length; i++) {
                File d = dirs[i];
                if (d == null) continue;
                if (sm != null) {
                    try {
                        StorageVolume v = sm.getStorageVolume(d);
                        if (v == null || !v.isRemovable()) continue;
                    } catch (Exception ignored) {}
                }
                File root = d.getParentFile();              // Android/media
                if (root != null) root = root.getParentFile(); // Android
                if (root != null) root = root.getParentFile(); // ルート
                if (root != null && root.isDirectory()) return root;
            }
        } catch (Exception ignored) {}
        return null;
    }

    // 現在の既定の保存先の表示名。SD があれば SD 側と分かる形にする。
    public static String defaultLabel(Context ctx) {
        boolean sd = Build.VERSION.SDK_INT >= 29
            ? sdVolumeName(ctx) != null
            : sdRootDir(ctx) != null;
        return sd ? ctx.getString(R.string.sd_movies_fmt, sdLabel(ctx), DEFAULT_LABEL)
            : DEFAULT_LABEL;
    }

    // 設定欄に出す現在の保存先 (実際に使われる方)。
    // 選んだフォルダの権限が失われていたら既定として表示する。
    public static String describe(Context ctx) {
        Uri tree = treeUri(ctx);
        if (tree != null && hasPersistedWrite(ctx, tree)) return treeLabel(ctx, tree);
        return ctx.getString(R.string.dest_default_fmt, defaultLabel(ctx));
    }

    // ---- 保存本体 ----
    // 結果ファイルを現在の保存先へコピーする。選んだフォルダが使えなければ
    // 既定へ落ちる。既定も含めて失敗したら例外 (メッセージは画面表示用)。
    public static Result saveResult(Context ctx, File src, String desiredName)
            throws Exception {
        Uri tree = treeUri(ctx);
        if (tree != null) {
            try {
                String name = saveViaTree(ctx, tree, src, desiredName);
                return new Result(treeLabel(ctx, tree) + "/" + name, null);
            } catch (Exception e) {
                // 選んだフォルダが使えない → 既定へ落とす
                DefaultOutcome o = saveToDefault(ctx, src, desiredName);
                return new Result(o.label + "/" + o.name,
                    ctx.getString(R.string.fallback_chosen));
            }
        }
        DefaultOutcome o = saveToDefault(ctx, src, desiredName);
        return new Result(o.label + "/" + o.name, o.fallbackReason);
    }

    static String saveViaTree(Context ctx, Uri tree, File src, String desiredName)
            throws Exception {
        if (!hasPersistedWrite(ctx, tree))
            throw new Exception(ctx.getString(R.string.err_dest_no_permission));
        ContentResolver cr = ctx.getContentResolver();
        String docId = DocumentsContract.getTreeDocumentId(tree);
        Uri parent = DocumentsContract.buildDocumentUriUsingTree(tree, docId);
        String name = uniqueName(desiredName, childNames(ctx, tree, docId));
        Uri created = DocumentsContract.createDocument(cr, parent,
            MainActivity.mimeOf(CutCore.extOf(desiredName)), name);
        if (created == null) throw new Exception(ctx.getString(R.string.err_dest_create));
        try (InputStream in = new FileInputStream(src);
             OutputStream out = cr.openOutputStream(created)) {
            if (out == null) throw new Exception(ctx.getString(R.string.err_dest_open));
            MainActivity.copyStream(in, out);
        } catch (Exception e) {
            try { DocumentsContract.deleteDocument(cr, created); }
            catch (Exception ignored) {}
            throw e;
        }
        // プロバイダ側で改名された場合に備え、実際の表示名を取り直す
        try (Cursor c = cr.query(created,
                new String[]{OpenableColumns.DISPLAY_NAME}, null, null, null)) {
            if (c != null && c.moveToFirst() && c.getString(0) != null)
                return c.getString(0);
        } catch (Exception ignored) {}
        return name;
    }

    static Set<String> childNames(Context ctx, Uri tree, String docId) {
        Set<String> names = new HashSet<>();
        try {
            Uri children = DocumentsContract.buildChildDocumentsUriUsingTree(tree, docId);
            try (Cursor c = ctx.getContentResolver().query(children,
                    new String[]{DocumentsContract.Document.COLUMN_DISPLAY_NAME},
                    null, null, null)) {
                if (c != null) while (c.moveToNext()) {
                    String n = c.getString(0);
                    if (n != null) names.add(n);
                }
            }
        } catch (Exception ignored) {
            // 取れなければ希望名のまま進む (プロバイダ側の重複回避に任せる)
        }
        return names;
    }

    // 既定への保存。SD があれば SD 側を先に試し、使えなければ本体へ落とす
    // (理由は DefaultOutcome.fallbackReason で呼び出し側へ返す)。
    static DefaultOutcome saveToDefault(Context ctx, File src, String desiredName)
            throws Exception {
        if (Build.VERSION.SDK_INT >= 29) {
            String vol = sdVolumeName(ctx);
            if (vol != null) {
                try {
                    String name = saveViaMediaStore(ctx, src, desiredName, vol);
                    return new DefaultOutcome(
                        ctx.getString(R.string.sd_movies_fmt,
                            sdLabel(ctx), DEFAULT_LABEL), name, null);
                } catch (Exception e) {
                    // 確認後に SD が抜かれた等 → 本体へ落とす
                    String name = saveViaMediaStore(ctx, src, desiredName,
                        MediaStore.VOLUME_EXTERNAL_PRIMARY);
                    return new DefaultOutcome(DEFAULT_LABEL, name,
                        ctx.getString(R.string.fallback_sd));
                }
            }
            String name = saveViaMediaStore(ctx, src, desiredName,
                MediaStore.VOLUME_EXTERNAL_PRIMARY);
            return new DefaultOutcome(DEFAULT_LABEL, name, null);
        }
        // API 26-28: 直書き。SD があればそちらを先に試す
        File sdRoot = sdRootDir(ctx);
        if (sdRoot != null) {
            try {
                String name = saveViaLegacyFile(ctx, src, desiredName,
                    new File(sdRoot, "Movies"));
                return new DefaultOutcome(
                    ctx.getString(R.string.sd_movies_fmt,
                        sdLabel(ctx), DEFAULT_LABEL), name, null);
            } catch (Exception e) {
                String name = saveViaLegacyFile(ctx, src, desiredName, null);
                return new DefaultOutcome(DEFAULT_LABEL, name,
                    ctx.getString(R.string.fallback_sd));
            }
        }
        String name = saveViaLegacyFile(ctx, src, desiredName, null);
        return new DefaultOutcome(DEFAULT_LABEL, name, null);
    }

    static String saveViaMediaStore(Context ctx, File src, String desiredName,
            String volumeName) throws Exception {
        ContentResolver cr = ctx.getContentResolver();
        Uri collection = MediaStore.Video.Media.getContentUri(volumeName);
        Set<String> existing = new HashSet<>();
        try (Cursor c = cr.query(collection,
                new String[]{MediaStore.Video.Media.DISPLAY_NAME},
                MediaStore.Video.Media.RELATIVE_PATH + "=? OR "
                    + MediaStore.Video.Media.RELATIVE_PATH + "=?",
                new String[]{DEFAULT_LABEL + "/", DEFAULT_LABEL}, null)) {
            if (c != null) while (c.moveToNext()) {
                String n = c.getString(0);
                if (n != null) existing.add(n);
            }
        } catch (Exception ignored) {
            // 取れなければ希望名のまま進む
        }
        String name = uniqueName(desiredName, existing);
        ContentValues v = new ContentValues();
        v.put(MediaStore.Video.Media.DISPLAY_NAME, name);
        v.put(MediaStore.Video.Media.MIME_TYPE,
            MainActivity.mimeOf(CutCore.extOf(desiredName)));
        v.put(MediaStore.Video.Media.RELATIVE_PATH, DEFAULT_LABEL);
        v.put(MediaStore.Video.Media.IS_PENDING, 1);
        Uri item = cr.insert(collection, v);
        if (item == null) throw new Exception(ctx.getString(R.string.err_storage_create));
        try (InputStream in = new FileInputStream(src);
             OutputStream out = cr.openOutputStream(item)) {
            if (out == null) throw new Exception(ctx.getString(R.string.err_storage_open));
            MainActivity.copyStream(in, out);
            ContentValues done = new ContentValues();
            done.put(MediaStore.Video.Media.IS_PENDING, 0);
            cr.update(item, done, null, null);
        } catch (Exception e) {
            try { cr.delete(item, null, null); } catch (Exception ignored) {}
            throw e;
        }
        return name;
    }

    // API 26-28: 公開 Movies フォルダへ直書き (WRITE_EXTERNAL_STORAGE が要る)。
    // moviesDir が null なら本体の公開 Movies、そうでなければその Movies
    // フォルダ (SD の "<root>/Movies") の下に REMUJP_CUT を作る。
    static String saveViaLegacyFile(Context ctx, File src, String desiredName,
            File moviesDir) throws Exception {
        if (ctx.checkSelfPermission("android.permission.WRITE_EXTERNAL_STORAGE")
                != PackageManager.PERMISSION_GRANTED)
            throw new Exception(ctx.getString(R.string.err_save_permission));
        File movies = moviesDir != null ? moviesDir
            : Environment.getExternalStoragePublicDirectory(
                Environment.DIRECTORY_MOVIES);
        File dir = new File(movies, "REMUJP_CUT");
        if (!dir.isDirectory() && !dir.mkdirs())
            throw new Exception(ctx.getString(R.string.err_folder_create));
        Set<String> existing = new HashSet<>();
        String[] list = dir.list();
        if (list != null) existing.addAll(Arrays.asList(list));
        String name = uniqueName(desiredName, existing);
        File dst = new File(dir, name);
        try (InputStream in = new FileInputStream(src);
             OutputStream out = new FileOutputStream(dst)) {
            MainActivity.copyStream(in, out);
        }
        // ギャラリー等からも見えるようスキャンさせる
        try {
            android.media.MediaScannerConnection.scanFile(ctx,
                new String[]{dst.getAbsolutePath()},
                new String[]{MainActivity.mimeOf(CutCore.extOf(desiredName))}, null);
        } catch (Exception ignored) {}
        return name;
    }

    static String uniqueName(String desired, Set<String> existing) {
        if (!existing.contains(desired)) return desired;
        int dot = desired.lastIndexOf('.');
        String base = dot > 0 ? desired.substring(0, dot) : desired;
        String ext = dot > 0 ? desired.substring(dot) : "";
        for (int i = 2; ; i++) {
            String cand = base + " (" + i + ")" + ext;
            if (!existing.contains(cand)) return cand;
        }
    }
}
