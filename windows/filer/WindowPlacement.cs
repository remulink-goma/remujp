using System.Globalization;
using System.Text;

namespace REMUJP;

/// <summary>画面上の矩形。WinFormsに寄せないので、どこでもテストできる。</summary>
public readonly record struct WindowRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsValid => Width > 0 && Height > 0;
}

/// <summary>
/// 保存する窓の状態。通常時の位置・大きさと、最大化していたかどうかだけ。
/// 最大化・最小化中の座標はここへ入れない。
/// </summary>
public sealed record SavedWindowPlacement(WindowRect NormalBounds, bool Maximized);

/// <summary>
/// 前回と同じ場所に窓を出すための、解析と画面内への収め直しだけ。
/// 実際の読み書きと窓の操作はWindows側（MainForm）。
///
/// 保存先はREMUJP自身の状態ファイルで、既存Zeroの設定には触らない。
/// 壊れた状態ファイルは「保存なし」として扱い、起動を止めない。
/// </summary>
public static class WindowPlacement
{
    // これより小さい保存値は、壊れたか掴めない窓なので下限まで戻す。
    public const int MinWidth = 320;
    public const int MinHeight = 240;

    // 画面にこれだけ見えていれば「見える場所にある」とみなして動かさない。
    // わざと少し画面外へ出したり、モニターの境目に置いたりした窓を、
    // 起動のたびに勝手に寄せ直さないため。
    private const int VisibleWidth = 100;
    private const int VisibleHeight = 40;

    /// <summary>キー=値 の素朴なテキスト。手で消しても直しても壊れない。</summary>
    public static string Format(SavedWindowPlacement state) =>
        string.Join("\r\n",
            "# REMUJP window position (delete this file to forget it)",
            "x=" + state.NormalBounds.X.ToString(CultureInfo.InvariantCulture),
            "y=" + state.NormalBounds.Y.ToString(CultureInfo.InvariantCulture),
            "width=" + state.NormalBounds.Width.ToString(CultureInfo.InvariantCulture),
            "height=" + state.NormalBounds.Height.ToString(CultureInfo.InvariantCulture),
            "maximized=" + (state.Maximized ? "1" : "0")) + "\r\n";

    /// <summary>
    /// 読む。欠けている・数でない・大きさが正でないものは全部 null
    /// （＝保存なしとして既定の場所に出す）。知らない行は飛ばす。
    /// </summary>
    public static SavedWindowPlacement? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        int? x = null, y = null, width = null, height = null;
        var maximized = false;

        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';')) continue;
            var i = line.IndexOf('=');
            if (i <= 0) continue;
            var key = line[..i].Trim().ToLowerInvariant();
            var value = line[(i + 1)..].Trim();
            if (key == "maximized")
            {
                maximized = value is "1" or "true" or "yes";
                continue;
            }
            if (!int.TryParse(value, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var n)) continue;
            switch (key)
            {
                case "x": x = n; break;
                case "y": y = n; break;
                case "width": width = n; break;
                case "height": height = n; break;
            }
        }

        if (x is null || y is null || width is null || height is null) return null;
        var bounds = new WindowRect(x.Value, y.Value, width.Value, height.Value);
        return bounds.IsValid ? new SavedWindowPlacement(bounds, maximized) : null;
    }

    private static WindowRect Intersect(WindowRect a, WindowRect b)
    {
        var x = Math.Max(a.X, b.X);
        var y = Math.Max(a.Y, b.Y);
        var right = Math.Min(a.Right, b.Right);
        var bottom = Math.Min(a.Bottom, b.Bottom);
        return new WindowRect(x, y, Math.Max(0, right - x), Math.Max(0, bottom - y));
    }

    /// <summary>
    /// 保存位置を今のモニター構成に合わせる。
    /// workAreas はプライマリを先頭にした作業領域（タスクバーを除いた範囲）。
    ///
    /// - 十分に見えている窓はそのまま。大きさだけ、乗っている作業領域を
    ///   大きくはみ出す分と、掴めないほど小さい分を収める。
    /// - モニターが減る等で画面外（または細い切れ端だけ）になった窓は、
    ///   一番近い作業領域の中へ丸ごと入れる。どこにも重なっていなければ
    ///   プライマリへ。
    /// - 作業領域が1つも分からなければ、保存値をそのまま返す。
    /// </summary>
    public static WindowRect FitToWorkAreas(
        WindowRect bounds, IReadOnlyList<WindowRect> workAreas)
    {
        var areas = workAreas.Where(a => a.IsValid).ToArray();
        if (areas.Length == 0 || !bounds.IsValid) return bounds;

        // 一番大きく重なっている作業領域。重なりが無ければプライマリ。
        var target = areas[0];
        var best = new WindowRect(0, 0, 0, 0);
        long bestArea = 0;
        foreach (var area in areas)
        {
            var hit = Intersect(bounds, area);
            var size = (long)hit.Width * hit.Height;
            if (size > bestArea) { bestArea = size; best = hit; target = area; }
        }

        var width = Math.Clamp(bounds.Width, Math.Min(MinWidth, target.Width), target.Width);
        var height = Math.Clamp(bounds.Height, Math.Min(MinHeight, target.Height), target.Height);

        // 大きさを収めた後の矩形で見直す。巨大な窓は、縮めた途端に
        // 左上だけ画面外に残ることがあるため。
        var resized = new WindowRect(bounds.X, bounds.Y, width, height);
        best = Intersect(resized, target);
        var visibleEnough =
            best.Width >= Math.Min(VisibleWidth, width) &&
            best.Height >= Math.Min(VisibleHeight, height);
        if (visibleEnough) return resized;

        // 見えない場所には出さない。作業領域の中へ丸ごと寄せる。
        var x = Math.Clamp(bounds.X, target.X, target.Right - width);
        var y = Math.Clamp(bounds.Y, target.Y, target.Bottom - height);
        return new WindowRect(x, y, width, height);
    }
}

/// <summary>
/// 操作中の確認窓を、進捗窓や親窓の次の段として少しずらして重ねる配置。
///
/// 画面中央へ無関係に出したり、親をぴったり覆ったりせず、まず親の
/// 左上から右下へずらす。画面端で入らなければ、ずらす向きを替えて
/// 親の帯が見える置き方を探し、それでも無理な大きさなら作業領域の
/// 中へ収めた候補のうち、親を一番覆わないものを選ぶ。窓が作業領域
/// より大きければ、作業領域へ入る大きさまで縮める。
/// </summary>
public static class NestedWindowPlacement
{
    public const int Offset = 56;

    public static WindowRect Place(WindowRect owner, int width, int height,
        IReadOnlyList<WindowRect> workAreas)
    {
        if (width <= 0 || height <= 0) return new WindowRect(owner.X, owner.Y, width, height);
        var areas = workAreas.Where(a => a.IsValid).ToArray();
        if (areas.Length == 0)
            return new WindowRect(owner.X + Offset, owner.Y + Offset, width, height);

        // 親が一番大きく乗っている作業領域。どこにも乗っていなければ
        // 先頭（呼び出し側がプライマリを先頭にする）。
        var target = areas[0];
        long bestOverlap = 0;
        foreach (var area in areas)
        {
            var overlap = IntersectionArea(owner, area);
            if (overlap > bestOverlap) { bestOverlap = overlap; target = area; }
        }

        width = Math.Min(width, target.Width);
        height = Math.Min(height, target.Height);
        var candidates = new[]
        {
            (X: (long)owner.X + Offset, Y: (long)owner.Y + Offset),
            (X: (long)owner.X - Offset, Y: (long)owner.Y + Offset),
            (X: (long)owner.X + Offset, Y: (long)owner.Y - Offset),
            (X: (long)owner.X - Offset, Y: (long)owner.Y - Offset),
        };
        bool Inside((long X, long Y) p) =>
            p.X >= target.X && p.Y >= target.Y &&
            p.X + width <= (long)target.X + target.Width &&
            p.Y + height <= (long)target.Y + target.Height;
        foreach (var p in candidates)
            if (Inside(p)) return new WindowRect((int)p.X, (int)p.Y, width, height);

        WindowRect? best = null;
        long bestCovered = long.MaxValue;
        foreach (var p in candidates)
        {
            var placed = new WindowRect(
                (int)Math.Clamp(p.X, target.X, (long)target.X + target.Width - width),
                (int)Math.Clamp(p.Y, target.Y, (long)target.Y + target.Height - height),
                width, height);
            var covered = IntersectionArea(owner, placed);
            if (covered < bestCovered) { bestCovered = covered; best = placed; }
        }
        return best!.Value;
    }

    private static long IntersectionArea(WindowRect a, WindowRect b)
    {
        var width = Math.Min((long)a.X + a.Width, (long)b.X + b.Width) -
            Math.Max((long)a.X, b.X);
        var height = Math.Min((long)a.Y + a.Height, (long)b.Y + b.Height) -
            Math.Max((long)a.Y, b.Y);
        return width <= 0 || height <= 0 ? 0 : width * height;
    }
}

/// <summary>
/// 通常時の矩形だけを覚える。最大化・最小化中の座標や、大きさのない
/// 矩形では上書きしないので、そのまま閉じても通常時の大きさが残る。
/// </summary>
public sealed class NormalWindowBounds
{
    public WindowRect? Current { get; private set; }

    public void Observe(WindowRect bounds, bool normal)
    {
        if (normal && bounds.IsValid) Current = bounds;
    }
}

/// <summary>
/// 窓ごとの位置ファイルの読み書き（共通部）。本人の原則
/// （2026-12-19）: 窓は全部、前回の場所を覚えて同じ所へ出す。
///
/// 主窓の window.txt とは別に、窓ごとに1ファイル置く。主窓は
/// 移動のたびに window.txt を丸ごと書き直すので、同じファイルへ
/// 項目を足すと互いの保存で消し合う経路ができる。書式は全部主窓と
/// 同じキー=値 で、壊れていたら保存なしとして既定の場所へ落とす。
/// 収め直し（画面外へ出た窓を見える作業領域へ寄せる）も主窓と同じ。
/// 書けなくても、その窓の操作自体は止めない。同じ窓が複数あっても、
/// 最後に保存したものが残るだけの単純な規則にする。
/// </summary>
public static class WindowStateFile
{
    public static WindowRect? Load(string baseDir, string fileName,
        IReadOnlyList<WindowRect> workAreas)
    {
        try
        {
            var path = ConfigFiles.PathFor(baseDir, fileName);
            if (!File.Exists(path)) return null;
            // 壊れたバイト列でも置換文字にして読み、例外にしない。
            var text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path))
                .TrimStart('﻿');
            return WindowPlacement.Parse(text) is { } saved
                ? WindowPlacement.FitToWorkAreas(saved.NormalBounds, workAreas)
                : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// 一時ファイルへ書いてから置き換える。書いている途中で落ちたり、
    /// 別プロセスと重なったりしても、半端な状態ファイルを残しにくい。
    /// 書けなくても false を返すだけで、操作は止めない。
    /// </summary>
    public static bool Save(string baseDir, string fileName, WindowRect bounds)
    {
        if (!bounds.IsValid) return false;
        var tmp = Path.Combine(ConfigFiles.DirectoryFor(baseDir),
            $".{fileName}.{Environment.ProcessId}.tmp");
        try
        {
            ConfigFiles.Ensure(baseDir);
            // 覚えるのは通常時の矩形だけ（最大化の記憶は主窓だけ）。
            File.WriteAllText(tmp,
                WindowPlacement.Format(new SavedWindowPlacement(bounds, false)),
                new UTF8Encoding(false));
            File.Move(tmp, ConfigFiles.PathFor(baseDir, fileName), overwrite: true);
            return true;
        }
        catch
        {
            try { File.Delete(tmp); } catch { }
            return false;
        }
    }
}

/// <summary>
/// コピー・移動先のフォルダー選択窓の、通常時の位置と大きさ。
/// 読み書きは WindowStateFile へ寄せ、ここには初回の大きさだけ残す。
/// </summary>
public static class FolderPickerWindow
{
    public const string FileName = "window-picker.txt";

    /// <summary>
    /// 保存が無い初回の大きさ。今までどおり、親の窓より少し小さい
    /// 程度で、大きすぎる親や小さい親でも普通に一覧が見える範囲。
    /// 保存された大きさにはこの下限・上限を掛けない。自分で小さく
    /// したり大きくしたりした大きさが、次回に勝手に戻らないため。
    /// </summary>
    public static WindowRect DefaultSize(int ownerWidth, int ownerHeight) =>
        new(0, 0,
            Math.Clamp(ownerWidth - 80, 820, 1400),
            Math.Clamp(ownerHeight - 60, 560, 950));

    /// <summary>
    /// 保存値を今のモニター構成へ合わせる。壊れた・欠けた保存は null
    /// （＝既定の大きさで親の中央）。モニターが減って画面外になった
    /// ものは見える作業領域へ寄せ、掴めないほど小さい分と、作業領域を
    /// 大きくはみ出す分だけを収める（主窓と同じ収め直し）。
    /// </summary>
    public static WindowRect? Restore(string? text,
        IReadOnlyList<WindowRect> workAreas) =>
        WindowPlacement.Parse(text) is { } saved
            ? WindowPlacement.FitToWorkAreas(saved.NormalBounds, workAreas)
            : null;

    public static WindowRect? Load(string baseDir,
        IReadOnlyList<WindowRect> workAreas) =>
        WindowStateFile.Load(baseDir, FileName, workAreas);

    public static bool Save(string baseDir, WindowRect bounds) =>
        WindowStateFile.Save(baseDir, FileName, bounds);
}

/// <summary>
/// F検索の結果窓の、通常時の位置と大きさ。行き先窓と同じく主窓の
/// window.txt とは別ファイルに置き、書式も読み書きの流儀も揃える。
/// 保存が無い初回は v0.1.52 までの固定の大きさ（820x520）で親の
/// 中央へ。保存された大きさには下限・上限を掛けない（自分で変えた
/// 大きさが次回に勝手に戻らないため。収め直しは主窓と同じ）。
/// 書けなくても検索の操作は止めない。
/// </summary>
public static class SearchResultsWindowPlacement
{
    public const string FileName = "window-search.txt";

    /// <summary>保存が無い初回の大きさ。v0.1.52までの固定値。</summary>
    public static WindowRect DefaultBounds => new(0, 0, 820, 520);

    public static WindowRect? Restore(string? text,
        IReadOnlyList<WindowRect> workAreas) =>
        WindowPlacement.Parse(text) is { } saved
            ? WindowPlacement.FitToWorkAreas(saved.NormalBounds, workAreas)
            : null;

    public static WindowRect? Load(string baseDir,
        IReadOnlyList<WindowRect> workAreas) =>
        WindowStateFile.Load(baseDir, FileName, workAreas);

    public static bool Save(string baseDir, WindowRect bounds) =>
        WindowStateFile.Save(baseDir, FileName, bounds);
}

/// <summary>
/// F1キー一覧窓の置き方。中身を測った希望の大きさはWindows側から
/// 受け取り、ここでは作業領域へ収めて親の中央へ寄せるだけ。
/// 入り切らない時は文字を縮めず、窓を作業領域いっぱいまでで止めて
/// 中身のスクロールに任せる。大きさ自体は記憶しない（毎回測る）が、
/// 表示位置は window-keys.txt で他の窓と同じく覚える。
/// </summary>
public static class KeyListWindow
{
    public const int MinWidth = 320;
    public const int MinHeight = 240;

    public static WindowRect Place(int desiredWidth, int desiredHeight,
        WindowRect owner, WindowRect workArea)
    {
        // 測り間違いや極端な値でも、掴めない窓や桁あふれにはしない。
        long width = Math.Clamp((long)desiredWidth, MinWidth, 16384);
        long height = Math.Clamp((long)desiredHeight, MinHeight, 16384);
        if (workArea.IsValid)
        {
            width = Math.Min(width, workArea.Width);
            height = Math.Min(height, workArea.Height);
        }

        var anchor = owner.IsValid ? owner : workArea;
        long x = anchor.IsValid
            ? anchor.X + (anchor.Width - width) / 2 : 0;
        long y = anchor.IsValid
            ? anchor.Y + (anchor.Height - height) / 2 : 0;
        if (workArea.IsValid)
        {
            x = Math.Clamp(x, workArea.X,
                (long)workArea.X + workArea.Width - width);
            y = Math.Clamp(y, workArea.Y,
                (long)workArea.Y + workArea.Height - height);
        }
        return new WindowRect((int)x, (int)y, (int)width, (int)height);
    }
}
