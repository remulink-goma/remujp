package jp.remu.movie;

import android.content.ContentProvider;
import android.content.ContentValues;
import android.database.Cursor;
import android.database.MatrixCursor;
import android.net.Uri;
import android.os.ParcelFileDescriptor;
import android.provider.OpenableColumns;
import java.io.File;
import java.io.FileNotFoundException;

// 書き出し結果 (アプリ内キャッシュの work フォルダにある output.*) を、
// 端末の動画プレイヤーへ ACTION_VIEW で渡すための最小 ContentProvider。
// androidx の FileProvider は使えない (Gradle なしの素のビルド) ので、
// 読み取り専用・ファイル名指定だけの自前実装にする。
// 公開範囲は work フォルダ直下のファイル名のみ。パスの遡りは受け付けない。
public final class ResultProvider extends ContentProvider {
    public static final String AUTHORITY = "jp.remu.movie.resultprovider";

    public static Uri uriFor(File f) {
        return new Uri.Builder()
            .scheme("content")
            .authority(AUTHORITY)
            .appendPath(f.getName())
            .build();
    }

    File resolve(Uri uri) throws FileNotFoundException {
        String name = uri.getLastPathSegment();
        if (name == null || name.contains("/") || name.contains(".."))
            throw new FileNotFoundException("bad uri: " + uri);
        File dir = new File(getContext().getCacheDir(), "work");
        File f = new File(dir, name);
        try {
            if (!f.getCanonicalPath().startsWith(dir.getCanonicalPath() + File.separator))
                throw new FileNotFoundException("outside work dir: " + uri);
        } catch (java.io.IOException e) {
            throw new FileNotFoundException("cannot resolve: " + uri);
        }
        if (!f.isFile()) throw new FileNotFoundException("not found: " + uri);
        return f;
    }

    @Override public boolean onCreate() { return true; }

    @Override public ParcelFileDescriptor openFile(Uri uri, String mode)
            throws FileNotFoundException {
        if (!"r".equals(mode)) throw new FileNotFoundException("read only: " + mode);
        return ParcelFileDescriptor.open(resolve(uri),
            ParcelFileDescriptor.MODE_READ_ONLY);
    }

    @Override public String getType(Uri uri) {
        String name = uri.getLastPathSegment();
        return name == null ? "video/*" : MainActivity.mimeOf(CutCore.extOf(name));
    }

    @Override public Cursor query(Uri uri, String[] projection, String selection,
            String[] selectionArgs, String sortOrder) {
        try {
            File f = resolve(uri);
            MatrixCursor c = new MatrixCursor(new String[]{
                OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE});
            c.addRow(new Object[]{f.getName(), f.length()});
            return c;
        } catch (FileNotFoundException e) {
            return null;
        }
    }

    @Override public Uri insert(Uri uri, ContentValues values) { return null; }
    @Override public int delete(Uri uri, String s, String[] a) { return 0; }
    @Override public int update(Uri uri, ContentValues v, String s, String[] a) {
        return 0;
    }
}
