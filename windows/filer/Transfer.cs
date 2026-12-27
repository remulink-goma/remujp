using System.ComponentModel;
using System.Runtime.InteropServices;

namespace REMUJP;

/// <summary>コピー・移動・削除の進み具合。画面はこれを表示するだけ。</summary>
internal sealed record OperationProgress(
    int ItemIndex,
    int ItemCount,
    string ItemName,
    string? CurrentName,
    long BytesDone,
    long BytesTotal,
    int FilesDone,
    int FilesTotal,
    bool Scanning,
    string? SourcePath = null,
    string? DestinationPath = null,
    long CurrentBytesDone = 0,
    long CurrentBytesTotal = 0,
    int FileIndex = 0,
    long? DiskUsed = null,
    long? DiskTotal = null,
    string Status = "");

/// <summary>進捗バーの計算と表示の言葉。画面なしで確かめられるよう分ける。</summary>
internal static class ProgressMath
{
    public static int Percent(long done, long total) => total <= 0
        ? 100 : (int)Math.Clamp(done * 100 / total, 0, 100);

    /// <summary>
    /// 削除の全体の進み。バイト量が無い操作なので、終わった項目の
    /// 割合で出す。今やっている項目はまだ終わっていないので数えない。
    /// </summary>
    public static int DeletePercent(int itemIndex, int itemCount) =>
        itemCount <= 0 ? 0
        : Percent(Math.Clamp(itemIndex - 1, 0, itemCount), itemCount);

    public static string Kilobytes(long bytes) =>
        (bytes / 1024.0).ToString("#,0", L.Culture) + " kB";

    /// <summary>長いパスは真ん中を落とし、末尾のファイル名を必ず残す。</summary>
    public static string ShortenPath(string? path, int maxChars)
    {
        if (string.IsNullOrEmpty(path) || path.Length <= maxChars) return path ?? "";
        var name = Path.GetFileName(path.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var tail = name.Length > 0 ? "…" + Path.DirectorySeparatorChar + name : "…";
        if (tail.Length >= maxChars) return "…" + tail[^(maxChars - 1)..];
        return path[..(maxChars - tail.Length)] + tail;
    }
}

/// <summary>
/// 操作の結果。一部でもできなかった項目は成功件数に入れず、
/// 理由を Problems に残す。中止は失敗とは分ける。
/// </summary>
internal sealed record OperationResult(
    int Done, IReadOnlyList<string> Problems, bool Cancelled = false,
    int Overwritten = 0, int Renamed = 0, int Skipped = 0, int Unprocessed = 0,
    IReadOnlyList<string>? CompletedPaths = null)
{
    /// <summary>
    /// コピー／移動で実際に処理できた項目を取り除いたマーク。
    /// 失敗・スキップ・未処理の項目は再試行できるよう残し、対象で
    /// なかった項目と、マークなしで操作した項目には触らない。
    /// FileTransfer.CopyOrMove 以外の結果は CompletedPaths を持たない
    /// ので、呼び出し側がこの形を使ってもマークは変わらない。
    /// </summary>
    public HashSet<string> RemainingMarks(IEnumerable<string> marks)
    {
        var remaining = new HashSet<string>(marks, FilerCore.PathComparer);
        if (CompletedPaths is not null) remaining.ExceptWith(CompletedPaths);
        return remaining;
    }

    public string Summary(string verb) => Summary(verb, null);

    /// <summary>
    /// 下の行に残す結果。0件の時は「していない」と理由をはっきり書き、
    /// 行き先がある操作では件数と行き先を一緒に出す。黙って終わらない。
    /// </summary>
    public string Summary(string verb, string? destination)
    {
        var where = string.IsNullOrWhiteSpace(destination)
            ? "" : L.F("destinationSuffix", destination);
        var head = L.F(Cancelled ? "summaryCancelled"
            : Done == 0 ? "summaryNone" : "summaryDone", verb, Done, where);
        var details = new List<string>();
        if (Overwritten > 0) details.Add(L.F("detailOverwritten", Overwritten));
        if (Renamed > 0) details.Add(L.F("detailRenamed", Renamed));
        if (Skipped > 0) details.Add(L.F("detailSkipped", Skipped));
        if (Cancelled && Unprocessed > 0) details.Add(L.F("detailUnprocessed", Unprocessed));
        if (Problems.Count > 0)
            details.Add(L.F("detailProblems", Problems.Count, Problems[0]));
        return head + (details.Count == 0 ? ""
            : L.T("listSeparator") + string.Join(L.T("listSeparator"), details));
    }
}

/// <summary>
/// 行き先に同名フォルダがある時の扱い。既定は今までどおり飛ばす。
/// 行き先ダイアログの「フォルダー統合確認」が入りなら確認してから、
/// 切りなら確認せずに統合を試みる。中の同名ファイルは上書き確認へ回す。
/// </summary>
internal enum FolderMerge
{
    Refuse,
    Confirm,
    Always,
}

/// <summary>統合してよいか本人に聞く時の材料。</summary>
internal sealed record MergeRequest(string ItemName, string Source, string Destination);

internal static class FolderMergeChoice
{
    public static FolderMerge FromConfirmCheck(bool confirm) =>
        confirm ? FolderMerge.Confirm : FolderMerge.Always;
}

/// <summary>
/// フォルダー統合確認の答え。最初に選ばれているのは前回の明示選択で、
/// 記憶が無い初回はY。Y／Nは一文字で即決定し、Enterは選ばれている方。
/// Escと×は今回だけ統合せず、前回記憶は上書きしない。明示したNと、
/// 確認から抜けただけのEsc／×を同じ好みとして覚えないため。
/// 答えはDialogResultと別に最初の1回だけ保持する。
/// </summary>
internal sealed class MergeConfirmationAnswer(bool selected)
{
    public bool Selected { get; } = selected;
    public bool? Value { get; private set; }
    public bool Remember { get; private set; }
    public bool Result => Value ?? false; // ×で閉じたら今回は統合しない

    public bool TryChoose(bool merge, bool remember = true)
    {
        if (Value is not null) return false;
        Value = merge;
        Remember = remember;
        return true;
    }

    public bool TryKey(char key) => char.ToUpperInvariant(key) switch
    {
        'Y' => TryChoose(true),
        'N' => TryChoose(false),
        '\r' or '\n' => TryChoose(Selected),
        '\x1b' => TryChoose(false, remember: false),
        _ => false,
    };
}

/// <summary>
/// 統合確認で前回明示したY／N。REMUJP_config の中の小さな状態ファイルに置き、
/// 窓位置や履歴とは分ける。無い・壊れている時は初回としてY。
/// 書けなくても確認と操作は止めない。
/// </summary>
internal static class MergeConfirmationState
{
    public const string FileName = "merge-choice.txt";

    public static bool Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return true;
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';')) continue;
            var i = line.IndexOf('=');
            if (i <= 0 || !line[..i].Trim().Equals("merge", StringComparison.OrdinalIgnoreCase))
                continue;
            return line[(i + 1)..].Trim() switch
            {
                "1" or "true" or "yes" or "Y" or "y" => true,
                "0" or "false" or "no" or "N" or "n" => false,
                _ => true,
            };
        }
        return true;
    }

    public static bool Load(string baseDir)
    {
        try
        {
            var path = ConfigFiles.PathFor(baseDir, FileName);
            return File.Exists(path)
                ? Parse(new System.Text.UTF8Encoding(false)
                    .GetString(File.ReadAllBytes(path)).TrimStart('﻿'))
                : true;
        }
        catch { return true; }
    }

    public static bool Save(string baseDir, bool merge)
    {
        var tmp = Path.Combine(ConfigFiles.DirectoryFor(baseDir), $".{FileName}.{Environment.ProcessId}.tmp");
        try
        {
            ConfigFiles.Ensure(baseDir);
            File.WriteAllText(tmp,
                "# REMUJP last folder merge choice (delete this file to forget it)\r\n" +
                "merge=" + (merge ? "1" : "0") + "\r\n",
                new System.Text.UTF8Encoding(false));
            File.Move(tmp, ConfigFiles.PathFor(baseDir, FileName), overwrite: true);
            return true;
        }
        catch
        {
            try { File.Delete(tmp); } catch { }
            return false;
        }
    }
}

/// <summary>同名ファイルの「上書き確認」で選べる方針。実画面の並びそのまま。</summary>
internal enum ConflictAction
{
    NewerOnly,       // T
    LargerOnly,      // S
    Overwrite,       // V
    RenameIncoming,  // N
    RenameExisting,  // R
    Skip,            // K
}

internal enum ConflictNameMode { Automatic, Manual }

/// <summary>
/// 上書き確認の答え。ApplyToRest が「同設定」、false が「毎回設定」。
/// 手動名は別ファイルへ流用しないため、手動＋同設定でも次の競合では
/// 方針を選んだ状態で名前だけ聞き直す。
/// </summary>
internal sealed record ConflictDecision(
    ConflictAction Action = ConflictAction.Overwrite,
    ConflictNameMode NameMode = ConflictNameMode.Automatic,
    string? ManualName = null,
    bool ApplyToRest = true,
    bool Cancelled = false)
{
    public static readonly ConflictDecision Default = new();
    public static readonly ConflictDecision Cancel = new(Cancelled: true);
}

/// <summary>上書き確認に出す材料。日時は表示側で地元時刻にする。</summary>
internal sealed record ConflictRequest(
    string FileName,
    string SourcePath,
    string DestinationPath,
    string SourceFolder,
    string DestinationFolder,
    DateTime SourceWrittenUtc,
    DateTime DestinationWrittenUtc,
    long SourceSize,
    long DestinationSize,
    string AutomaticName,
    ConflictDecision Initial);

internal static class ConflictNames
{
    /// <summary>拡張子の前に (1)、塞がっていれば (2) 以降を付けた空き名前。</summary>
    public static string Automatic(string folder, string fileName)
    {
        var extension = Path.GetExtension(fileName);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        if (stem.Length == 0) { stem = fileName; extension = ""; }
        for (var n = 1; ; n++)
        {
            var candidate = $"{stem}({n}){extension}";
            if (!FileTransfer.Exists(Path.Combine(folder, candidate))) return candidate;
        }
    }

    /// <summary>手動名として使えなければ理由、使えれば null。既存名もここで止める。</summary>
    public static string? ValidateManual(string? name, string folder)
    {
        if (string.IsNullOrWhiteSpace(name)) return L.T("nameEmpty");
        if (name != name.Trim() || name.EndsWith('.'))
            return L.T("nameSpacesOrDot");
        if (name is "." or ".." || name.Length > 255 ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.Contains('/') || name.Contains('\\'))
            return L.T("nameInvalid");
        var stem = Path.GetFileNameWithoutExtension(name).ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" ||
            (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) &&
             stem[3] is >= '1' and <= '9'))
            return L.T("nameReserved");
        return FileTransfer.Exists(Path.Combine(folder, name))
            ? L.T("nameAlsoExists") : null;
    }
}

/// <summary>
/// 合成テスト用の差し込み口だけ。実機の通常経路では全部 null。
/// 別ドライブ相当の経路、書き込み途中の失敗、段階の順序を、
/// 実物のドライブや容量不足なしで確かめるためにある。
/// </summary>
internal sealed class FileOpHooks
{
    public bool ForceCopyPath { get; set; }
    public Func<string, long, Exception?>? FailWrite { get; set; }
    public Func<string, bool>? FailDelete { get; set; }
    public Action<string, string>? Stage { get; set; }
}

/// <summary>
/// コピーと移動。一番大事なのは、失敗しても元が消えないこと。
///
/// - 行き先の名前で直接書かない。同じフォルダの中の途中用の名前へ
///   写し、大きさを照合してから、本来の名前へ付け替える。途中まで
///   しか無いものが完成品の名前で残ることはない。
/// - 同名ファイルは「上書き確認」の答えどおりにする。確認する相手が
///   いない経路では今までどおり飛ばす。上書きでも行き先へ直接書かず、
///   途中物を照合し、既存が想定と変わっていないことを直前に確かめてから
///   置き換える。型違い・リンク・同じファイルは上書きしない。
/// - 同じドライブの移動は名前変更だけ（Windowsでは MoveFileEx を
///   コピー許可なしで呼ぶので、知らないうちにコピー＋削除にならない）。
///   別ドライブは、写す、照合する、名前を確定する、元を消す、の順。
/// - フォルダは先に全部調べる。一部でも写し切れなければ元を残し、
///   成功件数にも入れない。元を消す時は写したものだけを1件ずつ消し、
///   途中で元に増えたものや変わったものは残して報告する。
/// - ジャンクション／シンボリックリンクはたどらない。コピーと
///   別ドライブ移動では扱わず、元を残して報告する
///   （同じドライブの移動はリンク自体の名前変更なのでできる）。
/// - 中止・容量不足・使用中・権限不足では、自分が作った途中物だけを
///   片付ける。既存のものは消さない。
///
/// 写すのは中身と日時と属性。代替データストリームやアクセス権は
/// 運ばない（競合のない同じドライブの移動は名前変更なので全部そのまま）。
/// </summary>
internal static class FileTransfer
{
    private sealed class Problem(string message) : Exception(message);

    private sealed record Planned(
        string Relative,
        bool IsDirectory,
        long Size,
        FileAttributes Attributes,
        DateTime CreatedUtc,
        DateTime WrittenUtc,
        DateTime AccessedUtc);

    private sealed class Context
    {
        public required int ItemCount;
        public required Action<OperationProgress>? Progress;
        public required CancellationToken Token;
        public required FileOpHooks? Hooks;
        public required FolderMerge Merge;
        public required Func<MergeRequest, bool>? ConfirmMerge;
        public required Func<ConflictRequest, ConflictDecision>? ConfirmConflict;
        public ConflictDecision? LastConflict;
        public ConflictDecision? RememberedConflict;
        public int Overwritten;
        public int Renamed;
        public int Skipped;
        public int ItemIndex;
        public string ItemName = "";
        public string? CurrentName;
        public long CompletedBytes;
        public long BytesTotal;
        public int FilesDone;
        public int FilesTotal;
        public bool Scanning;
        public string? SourcePath;
        public string? DestinationPath;
        public long CurrentBytesDone;
        public long CurrentBytesTotal;
        public bool CurrentActive;
        public int FileIndex;
        public string Status = L.T("processing");
        public string DestinationDir = "";
        public long? DiskUsed;
        public long? DiskTotal;
        private long _lastDisk;
        public readonly Dictionary<int, List<Planned>> Plans = new();
        public readonly Dictionary<int, Exception> PlanErrors = new();
        public int ItemAccounted;

        public List<Planned> CurrentPlan =>
            Plans.TryGetValue(ItemIndex, out var plan) ? plan : new List<Planned>();

        public void BeginFile(string source, string dest, long size)
        {
            SourcePath = source;
            DestinationPath = dest;
            CurrentBytesDone = 0;
            CurrentBytesTotal = size;
            CurrentActive = true;
            FileIndex = Math.Min(FilesTotal, FilesDone + 1);
            Status = L.T("processing");
            Report(force: true);
        }

        public void FinishFile(bool copied)
        {
            if (!CurrentActive) return;
            if (copied)
            {
                CompletedBytes += CurrentBytesTotal;
                CurrentBytesDone = CurrentBytesTotal;
            }
            CurrentActive = false;
            FilesDone++;
            ItemAccounted++;
            FileIndex = Math.Min(FilesTotal, Math.Max(FileIndex, FilesDone));
            Report(force: true);
        }

        /// <summary>拒否・競合・失敗で数え残した今の項目を、処理済み件数へ寄せる。</summary>
        public void AccountRestOfItem()
        {
            CurrentActive = false;
            var total = CurrentPlan.Count(x => !x.IsDirectory);
            var rest = Math.Max(0, total - ItemAccounted);
            FilesDone += rest;
            ItemAccounted += rest;
            FileIndex = Math.Min(FilesTotal, FilesDone);
            Report(force: true);
        }

        public void CompleteItemByRename(string source, string dest)
        {
            SourcePath = source;
            DestinationPath = dest;
            var files = CurrentPlan.Where(x => !x.IsDirectory).ToList();
            CompletedBytes += files.Sum(x => x.Size);
            FilesDone += Math.Max(0, files.Count - ItemAccounted);
            ItemAccounted = files.Count;
            CurrentBytesTotal = files.LastOrDefault()?.Size ?? 0;
            CurrentBytesDone = CurrentBytesTotal;
            CurrentActive = false;
            FileIndex = Math.Min(FilesTotal, FilesDone);
            Report(force: true);
        }

        public void Report(bool force = false)
        {
            if (Progress is null) return;
            _ = force; // 間引きは画面側。計算結果は途中も落とさない
            var now = Environment.TickCount64;
            if (DestinationDir.Length > 0 && now - _lastDisk >= 1000)
            {
                _lastDisk = now;
                var (free, total) = FilerCore.TryDriveBytes(DestinationDir);
                DiskTotal = total;
                DiskUsed = free is not null && total is not null ? total - free : null;
            }
            try
            {
                Progress(new OperationProgress(ItemIndex, ItemCount, ItemName,
                    CurrentName,
                    CompletedBytes + (CurrentActive ? CurrentBytesDone : 0),
                    BytesTotal, FilesDone, FilesTotal, Scanning,
                    SourcePath, DestinationPath, CurrentBytesDone, CurrentBytesTotal,
                    FileIndex, DiskUsed, DiskTotal,
                    Token.IsCancellationRequested ? L.T("cancelling") : Status));
            }
            catch { /* 表示側の都合で操作を止めない */ }
        }
    }

    public static OperationResult CopyOrMove(
        IReadOnlyList<FileEntry> items, string destDir, bool move,
        Action<OperationProgress>? progress = null,
        CancellationToken token = default,
        FileOpHooks? hooks = null,
        FolderMerge merge = FolderMerge.Refuse,
        Func<MergeRequest, bool>? confirmMerge = null,
        Func<ConflictRequest, ConflictDecision>? confirmConflict = null)
    {
        var ctx = new Context
        {
            ItemCount = items.Count, Progress = progress, Token = token, Hooks = hooks,
            Merge = merge, ConfirmMerge = confirmMerge,
            ConfirmConflict = confirmConflict,
            DestinationDir = destDir,
        };
        var problems = new List<string>();
        var completed = new List<string>();
        OperationResult Result(int done, List<string> problems, bool cancelled,
            int unprocessed = 0) => new(done, problems, cancelled,
                ctx.Overwritten, ctx.Renamed, ctx.Skipped, unprocessed,
                CompletedPaths: completed.ToArray());
        var done = 0;
        try { Prepare(ctx, items); }
        catch (OperationCanceledException)
        {
            return Result(0, problems, true, items.Count);
        }
        for (var i = 0; i < items.Count; i++)
        {
            if (token.IsCancellationRequested)
                return Result(done, problems, true, items.Count - i);
            ctx.ItemIndex = i + 1;
            ctx.ItemName = items[i].Name;
            ctx.CurrentName = null;
            ctx.ItemAccounted = 0;
            ctx.Scanning = false;
            ctx.Status = L.T("processing");
            ctx.Report(force: true);
            try
            {
                var problem = TransferOne(ctx, items[i], destDir, move);
                ctx.AccountRestOfItem();
                if (problem is null)
                {
                    done++;
                    completed.Add(items[i].FullPath);
                }
                else problems.Add(L.F("itemProblem", items[i].Name, problem));
            }
            catch (OperationCanceledException)
            {
                // ダイアログのキャンセルもここへ来る。今の項目から先が未処理。
                return Result(done, problems, true, items.Count - i);
            }
            catch (Exception ex)
            {
                ctx.AccountRestOfItem();
                problems.Add(L.F("itemProblem", items[i].Name, Reason(ex)));
            }
        }
        return Result(done, problems, token.IsCancellationRequested);
    }


    /// <summary>
    /// Pyxis式の全体バーのために、始める前に全項目を調べる。調べた計画は
    /// そのまま転送にも使うので二度は歩かない。リンクの先はたどらず、
    /// 調べ切れない項目は全体量へ入れず、順番が来た時に理由を返す。
    /// </summary>
    private static void Prepare(Context ctx, IReadOnlyList<FileEntry> items)
    {
        ctx.Scanning = true;
        ctx.Status = L.T("scanning");
        ctx.Report(force: true);
        try
        {
            for (var i = 0; i < items.Count; i++)
            {
                ctx.Token.ThrowIfCancellationRequested();
                ctx.ItemIndex = i + 1;
                ctx.ItemName = items[i].Name;
                if (items[i].IsParent) continue;
                var source = Path.GetFullPath(items[i].FullPath);
                try
                {
                    var attrs = File.GetAttributes(source);
                    var isDir = (attrs & FileAttributes.Directory) != 0;
                    var isLink = (attrs & FileAttributes.ReparsePoint) != 0;
                    // 行き先を選んでいる間に元が消えた・名前が変わった
                    // 場合は上の GetAttributes で理由になる。同じ場所に
                    // 別のものが来ていたら、黙ってそちらを処理しない。
                    // 一覧で読んだ型と作成日時で見分ける（中身の編集は
                    // 同じファイルのままなので止めない。作成日時が
                    // 読めていなかった項目は型だけで見る）。
                    if (!SourceStillSame(items[i], source, isDir))
                        throw new Problem(L.T("sourceChangedAfterScan"));
                    ctx.Plans[i + 1] = isLink
                        ? new List<Planned> { PlanOf("", source, attrs) with { IsDirectory = false, Size = 0 } }
                        : Scan(ctx, source, isDir, attrs);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { ctx.PlanErrors[i + 1] = ex; }
            }
            var files = ctx.Plans.Values.SelectMany(x => x).Where(x => !x.IsDirectory).ToList();
            ctx.FilesTotal = files.Count;
            ctx.BytesTotal = files.Sum(x => x.Size);
        }
        finally
        {
            ctx.Scanning = false;
            ctx.Status = L.T("processing");
            ctx.ItemIndex = items.Count > 0 ? 1 : 0;
            ctx.Report(force: true);
        }
    }

    /// <summary>
    /// 一覧で選んだ項目と、今その場所にあるものが同じか。型違いは
    /// 別のもの。作成日時が一覧で読めていて今も読める時は、それが
    /// 違えば置き換わったものとして扱う。読めない時は止めない
    /// （権限等の本当の失敗は転送本体が理由を出す）。
    /// </summary>
    private static bool SourceStillSame(FileEntry item, string source, bool isDir)
    {
        if (isDir != item.IsDirectory) return false;
        if (item.Created == DateTime.MinValue) return true;
        // 粗い時刻しか持たない場所と読み取り差を吸収する。数秒以内の
        // 同名再作成は時刻では見分けられないが、消えた・名前が
        // 変わった・型が替わった場合は必ず理由になる。
        try
        {
            return Math.Abs((File.GetCreationTime(source) - item.Created)
                .TotalSeconds) <= 2;
        }
        catch { return true; }
    }

    private static List<Planned> GetPlan(Context ctx, string source, bool isDir,
        FileAttributes attrs)
    {
        if (ctx.PlanErrors.TryGetValue(ctx.ItemIndex, out var error)) throw error;
        return ctx.Plans.TryGetValue(ctx.ItemIndex, out var plan)
            ? plan : Scan(ctx, source, isDir, attrs);
    }

    /// <summary>1項目。できたら null、できなければ理由。中止だけは例外で返す。</summary>
    private static string? TransferOne(Context ctx, FileEntry item, string destDir, bool move)
    {
        if (item.IsParent) return L.T("parentRowReason");
        var source = Path.GetFullPath(item.FullPath);
        // 行き先での名前は実物の末尾。item.Name は表示名で、F検索の
        // 結果では root からの相対パス（deep\file）が入っている。
        // それをそのまま行き先へ繋ぐと、行き先の下に中間フォルダが
        // 無いので確定の Move が「フォルダがありません」になり、
        // 進捗が100%まで回っても1件も届かなかった（v0.1.53実機）。
        var dest = Path.Combine(Path.GetFullPath(destDir),
            Path.GetFileName(source));
        FileAttributes attrs;
        try { attrs = File.GetAttributes(source); }
        catch (Exception ex) { return Reason(ex); }
        var isDir = (attrs & FileAttributes.Directory) != 0;
        var isLink = (attrs & FileAttributes.ReparsePoint) != 0;
        // 名前変更だけの移動や同名確認の経路でも、置き換わった
        // 別のものを黙って処理しない（Prepareの確認と対）。
        if (!SourceStillSame(item, source, isDir))
            return L.T("sourceChangedAfterScan");

        if (FilerCore.PathComparer.Equals(source, dest)) return L.T("samePlace");
        if (isDir && IsInside(dest, source)) return L.T("cannotPutInsideSelf");
        if (!Directory.Exists(destDir)) return L.T("destinationMissing");
        if (Exists(dest))
        {
            // ファイル同士だけが「上書き確認」の対象。型違いとリンクは
            // 安全側で触らない。確認する相手がいない経路は従来どおり飛ばす。
            if (!isDir && !isLink && File.Exists(dest) && !IsLink(dest))
            {
                if (ctx.ConfirmConflict is null)
                    return L.T("alreadyExistsSkipped");
                if (SameFile(source, dest))
                    return L.T("sameFileNoOverwrite");
                var planned = ctx.CurrentPlan.FirstOrDefault(x => !x.IsDirectory)
                    ?? PlanOf("", source, attrs);
                ctx.CurrentName = item.Name;
                ctx.BeginFile(source, dest, planned.Size);
                ConflictOutcome outcome;
                try { outcome = ResolveFileConflict(ctx, source, dest, planned, move); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { return L.F("reasonSourceExistingUnchanged", Reason(ex)); }
                if (!outcome.Copied) return outcome.Problem;
                if (!move) return null;
                var left = RemoveCopiedSource(source, false, new List<Planned> { planned });
                ctx.Hooks?.Stage?.Invoke("source-removed", item.Name);
                return left == 0 ? null
                    : L.T("destinationMadeChangedRemain");
            }
            if (isLink || IsLink(dest))
                return L.T("existingLinkNoOverwrite");
            if (isDir != Directory.Exists(dest))
                return L.T("existingTypeNoOverwrite");
            // 統合は、元も行き先もリンクでないフォルダ同士の時だけ。
            if (ctx.Merge == FolderMerge.Refuse)
                return L.T("alreadyExistsSkipped");
            if (ctx.Merge == FolderMerge.Confirm)
            {
                bool yes;
                ctx.Status = L.T("waitingConfirmation");
                ctx.Report(force: true);
                try
                {
                    yes = ctx.ConfirmMerge?.Invoke(
                        new MergeRequest(item.Name, source, dest)) == true;
                }
                catch { yes = false; } // 聞けなければ、いいえと同じ
                ctx.Status = L.T("processing");
                ctx.Token.ThrowIfCancellationRequested();
                if (!yes) return L.T("mergeDeclined");
            }
            return MergeFolder(ctx, item, source, dest, attrs, move);
        }

        if (move && ctx.Hooks?.ForceCopyPath != true)
        {
            // 同じドライブなら名前変更だけ。別ドライブと分かってから写す。
            try
            {
                if (TryRename(source, dest, isDir))
                {
                    ctx.CompleteItemByRename(source, dest);
                    ctx.Hooks?.Stage?.Invoke("renamed", item.Name);
                    return null;
                }
            }
            catch (Exception ex) { return Reason(ex); }
        }
        if (isLink)
            return move
                ? L.T("linkNotMovedAcross")
                : L.T("linkNotCopied");

        // 先に全部調べる。調べ切れないものは、行き先に何も作る前にやめる。
        ctx.Scanning = true;
        ctx.Report(force: true);
        List<Planned> plan;
        try { plan = GetPlan(ctx, source, isDir, attrs); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return Reason(ex); }
        finally { ctx.Scanning = false; }
        ctx.Report(force: true);

        string? temp = UniqueTemp(Path.GetFullPath(destDir));
        try
        {
            if (isDir)
                foreach (var d in plan.Where(x => x.IsDirectory))
                    Directory.CreateDirectory(Join(temp, d.Relative));

            foreach (var f in plan.Where(x => !x.IsDirectory))
            {
                ctx.Token.ThrowIfCancellationRequested();
                ctx.CurrentName = f.Relative.Length == 0 ? item.Name : f.Relative;
                ctx.BeginFile(Join(source, f.Relative, isDir),
                    Join(dest, f.Relative, isDir), f.Size);
                CopyFile(ctx, Join(source, f.Relative, isDir), Join(temp, f.Relative, isDir),
                    f, move);
                ctx.FinishFile(copied: true);
            }

            if (isDir)
                foreach (var d in plan.Where(x => x.IsDirectory)
                             .OrderByDescending(x => x.Relative.Length))
                    ApplyTimesAndAttributes(Join(temp, d.Relative), d);
            ctx.Hooks?.Stage?.Invoke("copied", item.Name);

            // 写している間に行き先が現れていたら、上書きせずにやめる。
            if (Exists(dest)) return L.T("alreadyExistsSkipped");
            if (isDir) Directory.Move(temp, dest);
            else File.Move(temp, dest);
            temp = null; // 確定した。もう片付けの対象ではない
            ctx.Hooks?.Stage?.Invoke("committed", item.Name);
        }
        catch (OperationCanceledException)
        {
            if (temp is not null) RemoveOwnTemp(temp);
            throw;
        }
        catch (Exception ex)
        {
            var cleaned = temp is null || RemoveOwnTemp(temp);
            return cleaned
                ? L.F("reasonSourceUnchanged", Reason(ex))
                : L.F("reasonTempRemains", Reason(ex), Path.GetFileName(temp));
        }
        finally
        {
            // 行き先が現れていた等の早い return でも、途中物は残さない。
            if (temp is not null) RemoveOwnTemp(temp);
        }

        if (!move) return null;

        // 行き先が完成して名前も確定してから、写したものだけを元から消す。
        var remnants = RemoveCopiedSource(source, isDir, plan);
        ctx.Hooks?.Stage?.Invoke("source-removed", item.Name);
        return remnants == 0
            ? null
            : L.T("destinationMadeChangedAddedRemain");
    }

    private sealed record ConflictOutcome(bool Copied, string? Problem = null);
    private sealed record ExistingFile(long Size, DateTime WrittenUtc, FileAttributes Attributes);

    private static ExistingFile ReadExisting(string path)
    {
        var info = new FileInfo(path);
        return new ExistingFile(info.Length, Safe(() => info.LastWriteTimeUtc),
            File.GetAttributes(path));
    }

    private static bool ExistingUnchanged(string path, ExistingFile expected)
    {
        try
        {
            return File.Exists(path) && !IsLink(path) && ReadExisting(path) == expected;
        }
        catch { return false; }
    }

    private static ConflictDecision AskConflict(Context ctx, ConflictRequest request)
    {
        var remembered = ctx.RememberedConflict;
        var manualRename = remembered is
        {
            NameMode: ConflictNameMode.Manual,
            Action: ConflictAction.RenameIncoming or ConflictAction.RenameExisting,
        };
        // 同設定でも、手動名だけは別ファイルへ流用せず聞き直す。
        if (remembered is not null && !manualRename) return remembered;
        var initial = (remembered ?? ctx.LastConflict ?? ConflictDecision.Default) with
        { ManualName = null, Cancelled = false };
        ConflictDecision decision;
        ctx.Status = L.T("waitingConfirmation");
        ctx.Report(force: true);
        try { decision = ctx.ConfirmConflict!(request with { Initial = initial }); }
        catch { throw new OperationCanceledException(); } // 聞けなければ操作全体を中止
        ctx.Status = L.T("processing");
        ctx.Report(force: true);
        ctx.Token.ThrowIfCancellationRequested();
        if (decision.Cancelled) throw new OperationCanceledException();
        ctx.LastConflict = decision;
        ctx.RememberedConflict = decision.ApplyToRest ? decision : null;
        return decision;
    }

    /// <summary>
    /// 同名ファイル1件。基本は、まず途中用の名前へ写して照合する。
    /// 上書きは既存が確認時と変わっていない時だけ置き換え、既存の
    /// 名前変更で確定に失敗したら元の名前へ戻す（戻せなければ退避先を言う）。
    /// 例外は移動＋同じドライブの上書きと受け入れ側の名前変更で、
    /// 写さずに付け替える（v0.1.71。本文の近道の所を見よ）。
    /// </summary>
    private static ConflictOutcome ResolveFileConflict(Context ctx,
        string source, string dest, Planned planned, bool move)
    {
        var folder = Path.GetDirectoryName(dest) ?? "";
        var existing = ReadExisting(dest);
        var request = new ConflictRequest(
            Path.GetFileName(dest), source, dest,
            Path.GetDirectoryName(source) ?? "", folder,
            planned.WrittenUtc, existing.WrittenUtc,
            planned.Size, existing.Size,
            ConflictNames.Automatic(folder, Path.GetFileName(dest)),
            ConflictDecision.Default);
        var decision = AskConflict(ctx, request);
        ConflictOutcome Outcome(bool copied, string? problem = null)
        {
            ctx.FinishFile(copied);
            return new ConflictOutcome(copied, problem);
        }

        string? skip = decision.Action switch
        {
            ConflictAction.Skip => L.T("skippedSameName"),
            ConflictAction.NewerOnly when planned.WrittenUtc == DateTime.MinValue ||
                existing.WrittenUtc == DateTime.MinValue ||
                planned.WrittenUtc <= existing.WrittenUtc =>
                L.T("skippedNotNewer"),
            ConflictAction.LargerOnly when planned.Size <= existing.Size =>
                L.T("skippedNotLarger"),
            _ => null,
        };
        if (skip is not null)
        {
            ctx.Skipped++;
            return Outcome(false, skip);
        }

        string? newName = null;
        if (decision.Action is ConflictAction.RenameIncoming or ConflictAction.RenameExisting)
        {
            if (decision.NameMode == ConflictNameMode.Manual)
            {
                var invalid = ConflictNames.ValidateManual(decision.ManualName, folder);
                if (invalid is not null) return Outcome(false, invalid);
                newName = decision.ManualName;
            }
            else newName = ConflictNames.Automatic(folder, Path.GetFileName(dest));
        }

        if (decision.Action == ConflictAction.RenameIncoming)
            ctx.DestinationPath = Path.Combine(folder, newName!);

        // 移動で元と行き先が同じドライブなら、写さずに付け替える
        // （v0.1.71）。上書きは置き換え付きの付け替え、受け入れ側の
        // 名前変更は新しい名前への付け替えで、どちらも一瞬で終わる。
        // 付け替えが駄目なら、今まで通りの写す経路へ落ちる。既存側の
        // 名前変更は退避と復旧が絡むので今まで通り写す。読み取り専用
        // の既存も、属性を外して戻す今の経路に任せる。コピーは元が
        // 残るので常に対象外。
        if (move && ctx.Hooks?.ForceCopyPath != true &&
            (existing.Attributes & FileAttributes.ReadOnly) == 0 &&
            decision.Action is ConflictAction.Overwrite or
                ConflictAction.RenameIncoming &&
            SameVolume(source, dest))
        {
            if (!ExistingUnchanged(dest, existing))
                return Outcome(false, L.T("existingChangedAfterConfirm"));
            var renamed = false;
            try
            {
                if (decision.Action == ConflictAction.RenameIncoming)
                {
                    var target = Path.Combine(folder, newName!);
                    if (Exists(target))
                        return Outcome(false, L.T("nameAlsoExists"));
                    renamed = TryRename(source, target, isDir: false);
                    if (renamed) ctx.Renamed++;
                }
                else
                {
                    renamed = TryRenameReplace(source, dest);
                    if (renamed) ctx.Overwritten++;
                }
            }
            catch { renamed = false; } // 付け替えで駄目なら写す経路へ
            if (renamed)
            {
                ctx.Hooks?.Stage?.Invoke("renamed", Path.GetFileName(dest));
                ctx.Hooks?.Stage?.Invoke("committed", Path.GetFileName(dest));
                return Outcome(true);
            }
        }

        string? temp = UniqueTemp(folder);
        string? movedExisting = null;
        try
        {
            CopyFile(ctx, source, temp, planned, move);
            ctx.Hooks?.Stage?.Invoke("copied", Path.GetFileName(dest));
            if (!ExistingUnchanged(dest, existing))
                return Outcome(false,
                    L.T("existingChangedAfterConfirm"));

            if (decision.Action == ConflictAction.RenameIncoming)
            {
                var target = Path.Combine(folder, newName!);
                if (Exists(target))
                    return Outcome(false, L.T("nameAlsoExists"));
                File.Move(temp, target);
                temp = null;
                ctx.Renamed++;
            }
            else if (decision.Action == ConflictAction.RenameExisting)
            {
                var target = Path.Combine(folder, newName!);
                if (Exists(target))
                    return Outcome(false, L.T("nameAlsoExists"));
                File.Move(dest, target);
                movedExisting = target;
                ctx.Hooks?.Stage?.Invoke("existing-renamed", Path.GetFileName(dest));
                if (Exists(dest))
                    throw new Problem(L.T("sameNameAppearedAfterAside"));
                File.Move(temp, dest);
                temp = null;
                movedExisting = null; // 退避先が正式な既存ファイルになった
                ctx.Renamed++;
            }
            else
            {
                ReplaceFile(temp, dest, existing.Attributes);
                temp = null;
                ctx.Overwritten++;
            }
            ctx.Hooks?.Stage?.Invoke("committed", Path.GetFileName(dest));
            return Outcome(true);
        }
        catch (Exception ex) when (movedExisting is not null)
        {
            // 既存を失わせない。まず元の名前へ戻し、戻せなければ場所を明記する。
            string note;
            try
            {
                if (Exists(dest)) throw new IOException(L.T("originalNameOccupied"));
                File.Move(movedExisting, dest);
                note = L.T("existingRestored");
            }
            catch
            {
                note = L.F("existingRemainsAs", Path.GetFileName(movedExisting));
            }
            if (ex is OperationCanceledException) throw;
            return Outcome(false, L.F("reasonWithNote", Reason(ex), note));
        }
        finally
        {
            if (temp is not null) RemoveOwnTemp(temp);
        }
    }

    internal static void ReplaceFile(string temp, string dest, FileAttributes existingAttrs)
    {
        // 読み取り専用の既存だけ、置き換えの直前に外す。失敗したら戻す。
        var wasReadOnly = (existingAttrs & FileAttributes.ReadOnly) != 0;
        if (wasReadOnly) ClearReadOnly(dest);
        try
        {
            if (OperatingSystem.IsWindows())
                File.Replace(temp, dest, null, ignoreMetadataErrors: true);
            else
                File.Move(temp, dest, overwrite: true); // 合成テスト側の原子的な rename
        }
        catch
        {
            if (wasReadOnly && File.Exists(dest))
                try { File.SetAttributes(dest, existingAttrs); } catch { }
            throw;
        }
    }

    /// <summary>同じ実体か。パスが同じ場合と、WindowsのファイルIDが同じ場合。</summary>
    private static bool SameFile(string a, string b)
    {
        if (FilerCore.PathComparer.Equals(Path.GetFullPath(a), Path.GetFullPath(b)))
            return true;
        if (!OperatingSystem.IsWindows()) return false;
        var x = WindowsFileId(a);
        return x is not null && x == WindowsFileId(b);
    }

    private static (uint Volume, uint High, uint Low)? WindowsFileId(string path)
    {
        using var handle = CreateFileW(path, 0x80, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        return GetFileInformationByHandle(handle, out var info)
            ? (info.VolumeSerialNumber, info.FileIndexHigh, info.FileIndexLow) : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(
        string fileName, uint desiredAccess, uint shareMode, IntPtr security,
        uint creationDisposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(
        Microsoft.Win32.SafeHandles.SafeFileHandle handle,
        out ByHandleFileInformation information);

    internal static bool IsLink(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch { return true; } // 分からなければ、たどる側には倒さない
    }

    /// <summary>
    /// 同名フォルダ同士の統合。全体を途中物にして付け替えることは
    /// できないので、ファイル1件ずつ、行き先フォルダの中の途中用の
    /// 名前へ写し、照合して、行き先がまだ無いことを確かめてから確定する。
    /// 同名ファイルは「上書き確認」へ回し、フォルダの場所にある
    /// ファイル／リンクはたどらずに残して報告する。既存フォルダの日時は変えない。
    /// 移動では、写し切れて照合できたファイルだけを元から消し、
    /// 競合したものと、空でないフォルダは元に残す。中止や失敗では
    /// 元を消し始めない（行き先へ確定済みの写しは、その旨を報告して残す）。
    /// </summary>
    private static string? MergeFolder(Context ctx, FileEntry item,
        string source, string dest, FileAttributes attrs, bool move)
    {
        ctx.Scanning = true;
        ctx.Report(force: true);
        List<Planned> plan;
        try { plan = GetPlan(ctx, source, true, attrs); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return Reason(ex); }
        finally { ctx.Scanning = false; }

        var conflicts = new List<string>();
        var blocked = new List<string>();
        bool UnderBlocked(string relative) => blocked.Any(b =>
            relative.StartsWith(b + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase) ||
            relative.StartsWith(b + Path.AltDirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase));

        var missingDirs = new List<Planned>();
        foreach (var d in plan.Where(x => x.IsDirectory && x.Relative.Length > 0))
        {
            if (UnderBlocked(d.Relative)) continue;
            var target = Join(dest, d.Relative);
            if (!Exists(target)) missingDirs.Add(d);
            else if (!Directory.Exists(target) || IsLink(target))
            {
                conflicts.Add(d.Relative);
                blocked.Add(d.Relative);
            }
        }
        var toCopy = plan.Where(x => !x.IsDirectory && !UnderBlocked(x.Relative)).ToList();
        ctx.Report(force: true);

        var copied = new List<Planned>();
        var createdDirs = new List<Planned>();
        try
        {
            foreach (var d in missingDirs)
            {
                ctx.Token.ThrowIfCancellationRequested();
                var target = Join(dest, d.Relative);
                if (Exists(target)) continue; // 途中で現れたものは既存として触らない
                Directory.CreateDirectory(target);
                createdDirs.Add(d);
            }
            foreach (var f in toCopy)
            {
                ctx.Token.ThrowIfCancellationRequested();
                ctx.CurrentName = f.Relative;
                var target = Join(dest, f.Relative);
                var targetDir = Path.GetDirectoryName(target) ?? dest;
                ctx.BeginFile(Join(source, f.Relative), target, f.Size);
                if (!Directory.Exists(targetDir) || IsLink(targetDir))
                {
                    conflicts.Add(f.Relative);
                    ctx.FinishFile(copied: false);
                    continue;
                }
                if (Exists(target))
                {
                    if (ctx.ConfirmConflict is null)
                    {
                        conflicts.Add(f.Relative);
                        ctx.FinishFile(copied: false);
                        continue;
                    }
                    if (!File.Exists(target) || IsLink(target))
                    {
                        conflicts.Add(L.F("itemProblem", f.Relative,
                            L.T("mergeTypeOrLink")));
                        ctx.FinishFile(copied: false);
                        continue;
                    }
                    if (SameFile(Join(source, f.Relative), target))
                    {
                        conflicts.Add(L.F("itemProblem", f.Relative, L.T("sameFileNoOverwrite")));
                        ctx.FinishFile(copied: false);
                        continue;
                    }
                    var outcome = ResolveFileConflict(
                        ctx, Join(source, f.Relative), target, f, move);
                    if (outcome.Copied) copied.Add(f);
                    else conflicts.Add(L.F("itemProblem", f.Relative, outcome.Problem));
                    continue;
                }
                string? temp = UniqueTemp(targetDir);
                try
                {
                    CopyFile(ctx, Join(source, f.Relative), temp, f, move);
                    if (Exists(target))
                    {
                        conflicts.Add(f.Relative); // 写す間に現れた。上書きしない
                        ctx.FinishFile(copied: false);
                        continue;
                    }
                    File.Move(temp, target);
                    temp = null;
                    copied.Add(f);
                    ctx.FinishFile(copied: true);
                }
                finally
                {
                    if (temp is not null) RemoveOwnTemp(temp);
                }
            }
            foreach (var d in createdDirs.OrderByDescending(x => x.Relative.Length))
                ApplyTimesAndAttributes(Join(dest, d.Relative), d);
            ctx.Hooks?.Stage?.Invoke("copied", item.Name);
            ctx.Hooks?.Stage?.Invoke("committed", item.Name);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return copied.Count > 0
                ? L.F("mergeFailureCopiedRemain", Reason(ex), copied.Count)
                : L.F("reasonSourceUnchanged", Reason(ex));
        }

        if (move)
        {
            var remnants = RemoveCopiedSource(source, isDir: true,
                copied.Concat(plan.Where(x => x.IsDirectory)).ToList());
            ctx.Hooks?.Stage?.Invoke("source-removed", item.Name);
            if (conflicts.Count == 0 && remnants > 0)
                return L.T("destinationMadeChangedAddedRemain");
        }
        return conflicts.Count == 0
            ? null
            : L.F("mergeProblems", conflicts.Count,
                  string.Join(L.T("listSeparator"), conflicts.Take(3))) +
              (move ? L.T("mergeConflictsRemain") : "");
    }

    private static List<Planned> Scan(
        Context ctx, string source, bool isDir, FileAttributes attrs)
    {
        var plan = new List<Planned>();
        if (!isDir)
        {
            plan.Add(PlanOf("", source, attrs));
            return plan;
        }

        // 親が先に来る順で調べる。リンクはたどらず、入っていたら
        // そのフォルダごとやめる（一部だけ写して成功と言わない）。
        var pending = new Stack<string>();
        pending.Push("");
        while (pending.Count > 0)
        {
            ctx.Token.ThrowIfCancellationRequested();
            var relative = pending.Pop();
            var full = Join(source, relative);
            var a = relative.Length == 0 ? attrs : File.GetAttributes(full);
            plan.Add(PlanOf(relative, full, a));
            var children = Directory.GetFileSystemEntries(full);
            Array.Sort(children, StringComparer.OrdinalIgnoreCase);
            var dirs = new List<string>();
            foreach (var child in children)
            {
                ctx.Token.ThrowIfCancellationRequested();
                var ca = File.GetAttributes(child);
                var name = Path.GetFileName(child);
                if ((ca & FileAttributes.ReparsePoint) != 0)
                    throw new Problem(L.F("linkInsideNotCopied", name));
                var rel = relative.Length == 0 ? name : Path.Combine(relative, name);
                if ((ca & FileAttributes.Directory) != 0) dirs.Add(rel);
                else plan.Add(PlanOf(rel, child, ca));
            }
            for (var i = dirs.Count - 1; i >= 0; i--) pending.Push(dirs[i]);
        }
        return plan;
    }

    private static Planned PlanOf(string relative, string full, FileAttributes attrs)
    {
        var isDir = (attrs & FileAttributes.Directory) != 0;
        FileSystemInfo info = isDir ? new DirectoryInfo(full) : new FileInfo(full);
        return new Planned(relative, isDir,
            isDir ? 0 : ((FileInfo)info).Length, attrs,
            Safe(() => info.CreationTimeUtc), Safe(() => info.LastWriteTimeUtc),
            Safe(() => info.LastAccessTimeUtc));
    }

    private static DateTime Safe(Func<DateTime> get)
    {
        try { return get(); } catch { return DateTime.MinValue; }
    }

    private static void CopyFile(
        Context ctx, string source, string temp, Planned planned, bool move)
    {
        const int bufferSize = 256 * 1024;
        long written = 0;
        using (var input = new FileStream(source, FileMode.Open, FileAccess.Read,
                   FileShare.ReadWrite | FileShare.Delete, bufferSize,
                   FileOptions.SequentialScan))
        {
            if (input.Length != planned.Size)
                throw new Problem(L.T("sourceChangedAfterScan"));
            using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, bufferSize);
            var buffer = new byte[bufferSize];
            while (true)
            {
                ctx.Token.ThrowIfCancellationRequested();
                var read = input.Read(buffer, 0, buffer.Length);
                if (read == 0) break;
                if (ctx.Hooks?.FailWrite?.Invoke(
                        planned.Relative.Length == 0 ? ctx.ItemName : planned.Relative,
                        written) is { } failure)
                    throw failure;
                output.Write(buffer, 0, read);
                written += read;
                ctx.CurrentBytesDone += read;
                ctx.Report();
            }
            ctx.Token.ThrowIfCancellationRequested();
            // 移動では、この後で元を消す。行き先がディスクへ届いてからにする。
            // コピーは元が残るので、そこまで待たせない。
            output.Flush(flushToDisk: move);
            if (output.Length != planned.Size || written != planned.Size)
                throw new Problem(L.T("copiedSizeMismatch"));
        }

        // 写している間に元が変わっていたら、古い写しを完成品にしない。
        var now = new FileInfo(source);
        if (!now.Exists || now.Length != planned.Size ||
            (planned.WrittenUtc != DateTime.MinValue &&
             Safe(() => now.LastWriteTimeUtc) != planned.WrittenUtc))
            throw new Problem(L.T("sourceChangedWhileCopying"));
        ApplyTimesAndAttributes(temp, planned);
    }

    private static void ApplyTimesAndAttributes(string path, Planned planned)
    {
        // 日時と属性は可能な範囲で。保てなくても中身の成功は取り消さない。
        // 読み取り専用を付ける前に日時を入れる。
        try
        {
            if (planned.CreatedUtc != DateTime.MinValue)
                File.SetCreationTimeUtc(path, planned.CreatedUtc);
            if (planned.WrittenUtc != DateTime.MinValue)
                File.SetLastWriteTimeUtc(path, planned.WrittenUtc);
            if (planned.AccessedUtc != DateTime.MinValue)
                File.SetLastAccessTimeUtc(path, planned.AccessedUtc);
        }
        catch { }
        try { File.SetAttributes(path, planned.Attributes); } catch { }
    }

    /// <summary>
    /// 写したものだけを元から消す。変わったファイル、途中で増えたもの、
    /// 空でないフォルダは残し、その数を返す。盲目的な再帰削除はしない。
    /// </summary>
    private static int RemoveCopiedSource(string source, bool isDir, List<Planned> plan)
    {
        var remnants = 0;
        foreach (var f in plan.Where(x => !x.IsDirectory))
        {
            var full = Join(source, f.Relative, isDir);
            try
            {
                var now = new FileInfo(full);
                if (!now.Exists) continue;
                if (now.Length != f.Size ||
                    (f.WrittenUtc != DateTime.MinValue &&
                     Safe(() => now.LastWriteTimeUtc) != f.WrittenUtc))
                {
                    remnants++;
                    continue;
                }
                ClearReadOnly(full);
                File.Delete(full);
            }
            catch { remnants++; }
        }
        if (!isDir) return remnants;
        foreach (var d in plan.Where(x => x.IsDirectory)
                     .OrderByDescending(x => x.Relative.Length))
        {
            var full = Join(source, d.Relative);
            try
            {
                if (!Directory.Exists(full)) continue;
                ClearReadOnly(full);
                Directory.Delete(full, recursive: false); // 空の時だけ
            }
            catch { remnants++; }
        }
        return remnants;
    }

    internal static void ClearReadOnly(string path)
    {
        try
        {
            var a = File.GetAttributes(path);
            if ((a & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(path, a & ~FileAttributes.ReadOnly);
        }
        catch { }
    }

    /// <summary>
    /// 自分が作った途中物だけを片付ける。中にリンクは作っていないので
    /// たどる心配はないが、念のためリンクは中へ入らずに外す。
    /// </summary>
    internal static bool RemoveOwnTemp(string temp)
    {
        try
        {
            if (File.Exists(temp)) { ClearReadOnly(temp); File.Delete(temp); }
            else if (Directory.Exists(temp)) DeleteTreeOwn(temp);
            return !Exists(temp);
        }
        catch { return false; }
    }

    private static void DeleteTreeOwn(string dir)
    {
        foreach (var entry in Directory.GetFileSystemEntries(dir))
        {
            var a = File.GetAttributes(entry);
            if ((a & FileAttributes.Directory) != 0 &&
                (a & FileAttributes.ReparsePoint) == 0)
                DeleteTreeOwn(entry);
            else if ((a & FileAttributes.Directory) != 0)
                Directory.Delete(entry, recursive: false);
            else { ClearReadOnly(entry); File.Delete(entry); }
        }
        ClearReadOnly(dir);
        Directory.Delete(dir, recursive: false);
    }

    internal static string UniqueTemp(string destDir)
    {
        // 短い名前。長い名前のファイルでも上限に当たらず、
        // 電源が落ちて残っても途中物だと分かる。
        while (true)
        {
            var temp = Path.Combine(destDir,
                ".remujp-" + Guid.NewGuid().ToString("N")[..12] + ".part");
            if (!Exists(temp)) return temp;
        }
    }

    internal static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    private static bool IsInside(string path, string folder)
    {
        var root = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return path.StartsWith(root + Path.DirectorySeparatorChar,
                   StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith(root + Path.AltDirectorySeparatorChar,
                   StringComparison.OrdinalIgnoreCase);
    }

    private static string Join(string root, string relative, bool rootIsDir = true) =>
        relative.Length == 0 || !rootIsDir ? root : Path.Combine(root, relative);

    internal static string Reason(Exception ex) => ex switch
    {
        Problem => ex.Message,
        // 使用中（共有違反）は、生のOSメッセージではなく言葉で出す。
        IOException when (uint)ex.HResult is 0x80070020 or 0x80070021
            => L.T("errorInUse"),
        FileNotFoundException => L.T("sourceMissing"),
        DirectoryNotFoundException => L.T("errorFolderMissing"),
        UnauthorizedAccessException => L.T("permissionDenied"),
        PathTooLongException => L.T("errorPathTooLong"),
        _ => ex.Message,
    };

    /// <summary>
    /// 名前変更だけを試す。別ドライブなら false（何も起きていない）。
    /// Windowsでは MoveFileEx をコピー許可なしで呼ぶ。File.Move は
    /// 別ドライブだと中でコピー＋削除してしまうので使わない。
    /// </summary>
    private static bool TryRename(string source, string dest, bool isDir)
    {
        if (OperatingSystem.IsWindows())
        {
            if (MoveFileExW(source, dest, 0)) return true;
            var code = Marshal.GetLastWin32Error();
            if (code == 17) return false; // ERROR_NOT_SAME_DEVICE
            throw new IOException(new Win32Exception(code).Message);
        }
        // Windows以外は合成テスト用。根が違えば写す経路へ。
        if (!string.Equals(Path.GetPathRoot(source), Path.GetPathRoot(dest),
                StringComparison.OrdinalIgnoreCase))
            return false;
        if (isDir) Directory.Move(source, dest);
        else File.Move(source, dest);
        return true;
    }

    /// <summary>同じドライブ（ボリューム）か。付け替えで済むかの目安。</summary>
    private static bool SameVolume(string a, string b) =>
        string.Equals(
            Path.GetPathRoot(Path.GetFullPath(a)),
            Path.GetPathRoot(Path.GetFullPath(b)),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 置き換え付きの付け替え（同じドライブでだけ意味がある）。
    /// 駄目なら false を返し、呼び出し側は写す経路へ落ちる。
    /// </summary>
    private static bool TryRenameReplace(string source, string dest)
    {
        if (OperatingSystem.IsWindows())
            return MoveFileExW(source, dest, 0x00000001); // MOVEFILE_REPLACE_EXISTING
        try { File.Move(source, dest, overwrite: true); return true; }
        catch { return false; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileExW(string existing, string @new, uint flags);

    // ---------- 表示の言葉 ----------

    public static string FormatProgress(string verb, OperationProgress p)
    {
        var head = L.F("progressHead", verb, p.ItemIndex, p.ItemCount, p.ItemName);
        if (p.Scanning) return L.F("progressScanning", head);
        var parts = new List<string> { head };
        if (p.BytesTotal > 0)
            parts.Add($"{Bytes(p.BytesDone)}/{Bytes(p.BytesTotal)} " +
                      $"({ProgressMath.Percent(p.BytesDone, p.BytesTotal)}%)");
        if (p.FilesTotal > 1) parts.Add(L.F("progressFiles", p.FilesDone, p.FilesTotal));
        else if (p.FilesTotal == 0 && p.FilesDone > 0) parts.Add(L.F("progressFilesOnly", p.FilesDone));
        return L.F("progressEsc", string.Join(" ", parts));
    }

    private static string Bytes(long n) => n switch
    {
        < 1024 => $"{n} B",
        < 1024 * 1024 => (n / 1024.0).ToString("0.0", L.Culture) + " KB",
        < 1024L * 1024 * 1024 => (n / (1024.0 * 1024)).ToString("0.0", L.Culture) + " MB",
        _ => (n / (1024.0 * 1024 * 1024)).ToString("0.00", L.Culture) + " GB",
    };
}
