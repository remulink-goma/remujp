package jp.remu.movie;

import java.io.File;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;

// 動画ごとのカット区間の記憶。Windows版 REMUJP_CUT の SpanStore と
// 同じ考え方で、「失敗だった、数字を少し変えたい」時に区間を
// 入れ直さずに済むよう、決めた区間を動画ごとに覚える。
//
// 置き場所: Windows版は動画の隣のサイドカーファイルへ書くが、
// Android は SAF のコンテンツ URI で開くため、元の動画の隣に
// ファイルを置けないことが多い。代わりにアプリ内ストレージ
// (内部ファイル領域) の1ファイルに、動画の識別情報と一緒に
// まとめて記録する。呼び出し側 (MainActivity) が置き場所を決める。
//
// 考え方は Windows版とそろえる:
//  - 保存は「区間を変えた瞬間」(呼び出し側が追加・削除のたびと、
//    仕上げ開始前に呼ぶ)
//  - 復元は、同一ファイルと確認できた時だけ。URI が一致し、
//    サイズが両方とも分かればサイズも一致し、更新時刻が両方とも
//    分かれば更新時刻も一致すること (差し替え・別ファイルには出さない)
//  - 区間が空になった動画の記録は消す。記録が1件も無くなれば
//    ファイル自体も消す
// 形式は Windows版の [file] 形式のテキストとほぼ同じ。
// このクラスは Android API を使わない (ホスト側で検証できるように)。
public final class SpanStore {
    static final int MAX_ENTRIES = 50;

    public static final class Entry {
        public String uri = "", name = "";
        public long size = -1, mtime = 0;
        public final List<double[]> spans = new ArrayList<>();
    }

    static String f(double x) { return String.format(Locale.US, "%.6f", x); }

    // 形式を壊す文字 (改行) は記録時に落とす
    static String clean(String s) {
        return s == null ? "" : s.replace('\n', ' ').replace('\r', ' ');
    }

    public static List<Entry> loadAll(File store) {
        List<Entry> all = new ArrayList<>();
        try {
            if (!store.isFile()) return all;
            Entry cur = null;
            for (String raw : Files.readAllLines(store.toPath(), StandardCharsets.UTF_8)) {
                String line = raw.trim();
                if (line.equals("[file]")) {
                    cur = new Entry();
                    all.add(cur);
                    continue;
                }
                if (line.startsWith("#") || line.isEmpty() || cur == null) continue;
                int eq = line.indexOf('=');
                if (eq < 0) continue;
                String key = line.substring(0, eq).trim();
                String val = line.substring(eq + 1).trim();
                switch (key) {
                    case "uri": cur.uri = val; break;
                    case "name": cur.name = val; break;
                    case "size":
                        try { cur.size = Long.parseLong(val); } catch (Exception ignored) {}
                        break;
                    case "mtime":
                        try { cur.mtime = Long.parseLong(val); } catch (Exception ignored) {}
                        break;
                    case "spans":
                        for (String part : val.split(";")) {
                            String[] ab = part.trim().split("-");
                            if (ab.length == 2) {
                                try {
                                    cur.spans.add(new double[]{
                                        Double.parseDouble(ab[0]), Double.parseDouble(ab[1])});
                                } catch (Exception ignored) {}
                            }
                        }
                        break;
                    default: break;
                }
            }
        } catch (Exception ignored) {}
        all.removeIf(e -> e.uri.isEmpty());
        return all;
    }

    static void writeAll(File store, List<Entry> all) {
        try {
            if (all.isEmpty()) {
                // 記録が1件も無くなればファイル自体も消す
                if (store.isFile()) store.delete();
                return;
            }
            File parent = store.getParentFile();
            if (parent != null) parent.mkdirs();
            StringBuilder sb = new StringBuilder("# REMUJP_CUT spans (Android)\n");
            for (Entry e : all) {
                sb.append("[file]\n");
                sb.append("uri=").append(clean(e.uri)).append('\n');
                sb.append("name=").append(clean(e.name)).append('\n');
                sb.append("size=").append(e.size).append('\n');
                sb.append("mtime=").append(e.mtime).append('\n');
                sb.append("spans=");
                for (int i = 0; i < e.spans.size(); i++) {
                    if (i > 0) sb.append(';');
                    sb.append(f(e.spans.get(i)[0])).append('-').append(f(e.spans.get(i)[1]));
                }
                sb.append('\n');
            }
            Files.write(store.toPath(), sb.toString().getBytes(StandardCharsets.UTF_8));
        } catch (Exception ignored) {}
    }

    // 同一ファイルかどうかの照合。URI が主キー。サイズが両方とも
    // 分かれば一致が必須。取れなかった時は表示名でも照合する。
    // 更新時刻は両方とも分かった時だけ照合する (取れないプロバイダも
    // あるため。取れているのに違うなら差し替えとみなして出さない)。
    static boolean matches(Entry e, String uri, String name, long size, long mtime) {
        if (!e.uri.equals(uri)) return false;
        if (e.size >= 0 && size >= 0) {
            if (e.size != size) return false;
        } else if (!e.name.equals(name)) {
            return false;
        }
        return e.mtime <= 0 || mtime <= 0 || e.mtime == mtime;
    }

    /// その動画の前回の区間。同一ファイルと確認できなければ null。
    public static List<double[]> loadFor(File store, String uri, String name,
                                         long size, long mtime) {
        for (Entry e : loadAll(store)) {
            if (matches(e, uri, name, size, mtime)) {
                if (e.spans.isEmpty()) return null;
                List<double[]> out = new ArrayList<>();
                for (double[] s : e.spans) out.add(new double[]{s[0], s[1]});
                return out;
            }
        }
        return null;
    }

    /// その動画の区間を覚える (空ならその動画の記録を消す)。
    /// 同じ URI の古い記録は新しいもので置き換える。
    public static void saveFor(File store, String uri, String name,
                               long size, long mtime, List<double[]> spans) {
        if (uri == null || uri.isEmpty()) return;
        List<Entry> all = loadAll(store);
        all.removeIf(e -> e.uri.equals(uri));
        if (!spans.isEmpty()) {
            Entry e = new Entry();
            e.uri = uri;
            e.name = name;
            e.size = size;
            e.mtime = mtime;
            for (double[] s : spans) e.spans.add(new double[]{s[0], s[1]});
            all.add(0, e);
            while (all.size() > MAX_ENTRIES) all.remove(all.size() - 1);
        }
        writeAll(store, all);
    }
}
