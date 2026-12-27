using System.IO.Compression;
using System.Text;

namespace REMUJP;

/// <summary>
/// 簡易ZIPだけのパック（P）と解凍（U）。本格的な書庫仕事は
/// 7-Zipの領分で、ここは「7-Zipを起動するまでもない時」の分だけ。
/// 7z／rar／lzh、パスワード、分割、書庫内閲覧は作らない。
/// .NET標準のZIPだけを使い、外部DLLは呼ばない。大容量とZIP64は
/// 標準実装のままストリームで扱う。
///
/// 安全の考え方はコピー・移動と同じ。
/// - パックは先に全部調べ、同じフォルダの途中用の名前へ書いて、
///   開き直して件数を照合してから本来の名前へ付ける。既存ZIPは
///   上書きせず、中止・失敗では途中物を消し、元には触らない。
///   リンクが入っていたらたどらず、その場でやめる。
/// - 解凍は指定先の下にアーカイブ名（拡張子なし）のフォルダを作り、
///   複数ZIPでもそれぞれその中へ出す。書き始める前にZIPの中身を全部見る。展開先の外へ出る
///   名前（../、絶対パス、ドライブ、代替データストリーム等）や
///   リンク・特殊ファイルが1つでもあれば、そのZIPは1件も出さない。
///   展開先の下にあるリンクフォルダもたどらない。
/// - 同名ファイルはコピーと同じ上書き確認（T/S/V/N/R/K）へ回し、
///   確認する相手がいない経路では飛ばす。どの方針でも途中用の
///   名前へ出して大きさを照合してから確定する。
/// - 壊れたZIP、対応しない圧縮、容量不足でも本体は落とさず、
///   理由を結果に残す。中止では途中物だけを片付け、すでに
///   展開し切れたものはその旨を言って残す。
/// </summary>
internal static class Archive
{
    private sealed class Problem(string message) : Exception(message);

    private sealed record Planned(
        string Source, string EntryName, bool IsDirectory, long Size,
        DateTime WrittenUtc, FileAttributes Attributes);

    private sealed record ZipEntryPlan(
        int Index, string FullName, string SourceName, string Relative, bool IsDirectory,
        long Size, DateTime WrittenUtc, FileAttributes Attributes);

    private sealed record ZipPlan(
        FileEntry Item, IReadOnlyList<ZipEntryPlan> Entries, string? Error);

    /// <summary>Pyxis式進捗窓へ渡す今の値。転送側と同じ形にそろえる。</summary>
    private sealed class Context
    {
        public required int ItemCount;
        public required Action<OperationProgress>? Progress;
        public required CancellationToken Token;
        public required FileOpHooks? Hooks;
        public required string DestinationDir;
        public Func<ConflictRequest, ConflictDecision>? ConfirmConflict;
        public ConflictDecision? LastConflict;
        public ConflictDecision? RememberedConflict;
        public int Overwritten;
        public int Renamed;
        public int Skipped;
        public int ExtractedFiles;
        public int ItemIndex;
        public string ItemName = "";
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
        public string Status = L.T("processing");
        private long? _diskUsed;
        private long? _diskTotal;
        private long _lastDisk;

        public void BeginFile(string source, string dest, long size)
        {
            SourcePath = source;
            DestinationPath = dest;
            CurrentBytesDone = 0;
            CurrentBytesTotal = size;
            CurrentActive = true;
            Status = L.T("processing");
            Report();
        }

        public void FinishFile(bool done)
        {
            if (!CurrentActive) return;
            if (done)
            {
                CompletedBytes = SaturatingAdd(CompletedBytes, CurrentBytesTotal);
                CurrentBytesDone = CurrentBytesTotal;
            }
            CurrentActive = false;
            FilesDone++;
            Report();
        }

        public void Report()
        {
            if (Progress is null) return;
            var now = Environment.TickCount64;
            if (DestinationDir.Length > 0 && now - _lastDisk >= 1000)
            {
                _lastDisk = now;
                var (free, total) = FilerCore.TryDriveBytes(DestinationDir);
                _diskTotal = total;
                _diskUsed = free is not null && total is not null ? total - free : null;
            }
            try
            {
                Progress(new OperationProgress(ItemIndex, ItemCount, ItemName, null,
                    SaturatingAdd(CompletedBytes, CurrentActive ? CurrentBytesDone : 0),
                    BytesTotal, FilesDone, FilesTotal, Scanning,
                    SourcePath, DestinationPath, CurrentBytesDone, CurrentBytesTotal,
                    Math.Min(FilesTotal, FilesDone + (CurrentActive ? 1 : 0)),
                    _diskUsed, _diskTotal,
                    Token.IsCancellationRequested ? L.T("cancelling") : Status));
            }
            catch { /* 表示側の都合で操作を止めない */ }
        }
    }

    private static long SaturatingAdd(long a, long b) =>
        a > long.MaxValue - b ? long.MaxValue : a + b;

    public static bool IsZipName(string name) =>
        Path.GetExtension(name).Equals(".zip", StringComparison.OrdinalIgnoreCase);

    // ---------- 名前 ----------

    /// <summary>
    /// Pの最初の名前。1件ならその名前、複数なら今のフォルダの名前。
    /// すでにある名前は最初から避けるので、Enterだけでも進める。
    /// </summary>
    public static string DefaultPackName(IReadOnlyList<FileEntry> items, string folder)
    {
        var stem = items.Count == 1
            ? items[0].IsDirectory ? items[0].Name
                : Path.GetFileNameWithoutExtension(items[0].Name)
            : Path.GetFileName(folder.TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(stem))
            stem = items.Count == 1 ? items[0].Name : "archive";
        var name = stem + ".zip";
        return FileTransfer.Exists(Path.Combine(folder, name))
            ? ConflictNames.Automatic(folder, name) : name;
    }

    /// <summary>
    /// 書かれたZIP名を、今のフォルダの中の1ファイル名として確かめる。
    /// .zipが無ければ足し、パス・使えない文字・既存名は理由を返す。
    /// </summary>
    public static (string? Name, string? Error) NormalizePackName(string? text, string folder)
    {
        var name = text?.Trim() ?? "";
        if (name.Length == 0) return (null, L.T("nameEmpty"));
        if (!IsZipName(name)) name += ".zip";
        var invalid = ConflictNames.ValidateManual(name, folder);
        return invalid is null ? (name, null) : (null, invalid);
    }

    /// <summary>
    /// ZIPの中の名前を、展開先の下だけに収まる相対パスへ直す。
    /// 収まらない・Windowsで作れない名前は null。円マークは区切りと
    /// して扱う（古いZIP対策と、区切りのつもりで外へ出させないため）。
    /// </summary>
    public static string? SafeRelativePath(string? entryName)
    {
        if (string.IsNullOrEmpty(entryName)) return null;
        var name = entryName.Replace('\\', '/');
        if (name.StartsWith('/') || name.Contains(':')) return null;
        var parts = new List<string>();
        foreach (var part in name.Split('/'))
        {
            if (part.Length == 0 || part == ".") continue;
            if (part == ".." || part.Length > 255 ||
                part.EndsWith('.') || part.EndsWith(' ') ||
                part.IndexOfAny(new[] { '<', '>', ':', '"', '|', '?', '*' }) >= 0 ||
                part.Any(char.IsControl))
                return null;
            var stem = Path.GetFileNameWithoutExtension(part).ToUpperInvariant();
            if (stem is "CON" or "PRN" or "AUX" or "NUL" ||
                (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) &&
                 stem[3] is >= '1' and <= '9'))
                return null;
            parts.Add(part);
        }
        return parts.Count == 0 ? null : string.Join(Path.DirectorySeparatorChar, parts);
    }

    private static bool IsInside(string path, string folder)
    {
        var root = Path.GetFullPath(folder).TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var full = Path.GetFullPath(path);
        return FilerCore.PathComparer.Equals(full, root) ||
               full.StartsWith(root + Path.DirectorySeparatorChar,
                   StringComparison.OrdinalIgnoreCase);
    }

    // ---------- パック ----------

    public static OperationResult Pack(
        IReadOnlyList<FileEntry> items, string destination,
        Action<OperationProgress>? progress = null,
        CancellationToken token = default,
        FileOpHooks? hooks = null)
    {
        destination = Path.GetFullPath(destination);
        var folder = Path.GetDirectoryName(destination) ?? "";
        var ctx = new Context
        {
            ItemCount = items.Count, Progress = progress, Token = token,
            Hooks = hooks, DestinationDir = folder,
        };
        OperationResult Fail(string reason) =>
            new(0, new[] { reason }, token.IsCancellationRequested);

        List<Planned> plan;
        try
        {
            if (items.Count == 0) return Fail(L.T("noTarget"));
            if (FileTransfer.Exists(destination)) return Fail(L.T("nameExists"));
            if (!Directory.Exists(folder)) return Fail(L.T("destinationMissing"));
            ctx.Scanning = true;
            ctx.Status = L.T("scanning");
            ctx.Report();
            plan = ScanPack(ctx, items, destination);
        }
        catch (OperationCanceledException)
        {
            return new OperationResult(0, Array.Empty<string>(), true, Unprocessed: items.Count);
        }
        catch (Exception ex) { return Fail(Reason(ex)); }

        ctx.Scanning = false;
        ctx.FilesTotal = plan.Count(x => !x.IsDirectory);
        ctx.BytesTotal = plan.Where(x => !x.IsDirectory)
            .Aggregate(0L, (a, x) => SaturatingAdd(a, x.Size));
        string? temp = FileTransfer.UniqueTemp(folder);
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew,
                       FileAccess.Write, FileShare.None, 256 * 1024))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create,
                       leaveOpen: false))
            {
                foreach (var planned in plan)
                {
                    token.ThrowIfCancellationRequested();
                    ctx.ItemName = planned.EntryName;
                    if (planned.IsDirectory)
                    {
                        var dir = zip.CreateEntry(planned.EntryName + "/",
                            CompressionLevel.NoCompression);
                        dir.LastWriteTime = ZipTime(planned.WrittenUtc);
                        dir.ExternalAttributes =
                            (int)(planned.Attributes | FileAttributes.Directory);
                        continue;
                    }
                    ctx.BeginFile(planned.Source, destination, planned.Size);
                    var entry = zip.CreateEntry(planned.EntryName, CompressionLevel.Optimal);
                    entry.LastWriteTime = ZipTime(planned.WrittenUtc);
                    entry.ExternalAttributes = (int)planned.Attributes;
                    using (var input = new FileStream(planned.Source, FileMode.Open,
                               FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                               256 * 1024, FileOptions.SequentialScan))
                    {
                        if (input.Length != planned.Size)
                            throw new Problem(L.T("sourceChangedAfterScan"));
                        using var output = entry.Open();
                        CopyStream(ctx, input, output, planned.EntryName);
                    }
                    var now = new FileInfo(planned.Source);
                    if (!now.Exists || now.Length != planned.Size ||
                        (planned.WrittenUtc != DateTime.MinValue &&
                         Safe(() => now.LastWriteTimeUtc) != planned.WrittenUtc))
                        throw new Problem(L.T("sourceChangedWhileCopying"));
                    ctx.FinishFile(true);
                }
            }

            // 完成品の名前へ付ける前に、開き直して件数だけ照合する。
            using (var check = ZipFile.OpenRead(temp))
                if (check.Entries.Count != plan.Count)
                    throw new Problem(L.T("copiedSizeMismatch"));
            if (FileTransfer.Exists(destination))
                throw new Problem(L.T("nameExists"));
            File.Move(temp, destination);
            temp = null;
            return new OperationResult(1, Array.Empty<string>());
        }
        catch (OperationCanceledException)
        {
            return new OperationResult(0, Array.Empty<string>(), true, Unprocessed: items.Count);
        }
        catch (Exception ex) { return Fail(Reason(ex)); }
        finally
        {
            if (temp is not null) FileTransfer.RemoveOwnTemp(temp);
        }
    }

    private static List<Planned> ScanPack(
        Context ctx, IReadOnlyList<FileEntry> items, string destination)
    {
        var plan = new List<Planned>();
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < items.Count; i++)
        {
            ctx.Token.ThrowIfCancellationRequested();
            var item = items[i];
            ctx.ItemIndex = i + 1;
            ctx.ItemName = item.Name;
            ctx.Report();
            if (item.IsParent) throw new Problem(L.T("parentRowReason"));
            if (!roots.Add(item.Name))
                throw new Problem(L.F("zipDuplicateName", item.Name));
            var source = Path.GetFullPath(item.FullPath);
            var attrs = File.GetAttributes(source);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
                throw new Problem(L.F("zipLinkNotPacked", item.Name));
            var isDir = (attrs & FileAttributes.Directory) != 0;
            if (isDir ? IsInside(destination, source)
                      : FilerCore.PathComparer.Equals(destination, source))
                throw new Problem(L.T("zipOutputInside"));
            if (!isDir)
            {
                plan.Add(PlanOf(source, item.Name, attrs));
                continue;
            }

            // 親が先に来る順で調べる。リンクはたどらず、入っていたら
            // ZIPごとやめる（一部だけ入れて成功と言わない）。
            var pending = new Stack<(string Full, string Entry)>();
            pending.Push((source, item.Name));
            while (pending.Count > 0)
            {
                ctx.Token.ThrowIfCancellationRequested();
                var (full, entry) = pending.Pop();
                plan.Add(PlanOf(full, entry, File.GetAttributes(full)));
                var children = Directory.GetFileSystemEntries(full);
                Array.Sort(children, StringComparer.OrdinalIgnoreCase);
                var dirs = new List<(string, string)>();
                foreach (var child in children)
                {
                    ctx.Token.ThrowIfCancellationRequested();
                    var ca = File.GetAttributes(child);
                    var name = Path.GetFileName(child);
                    if ((ca & FileAttributes.ReparsePoint) != 0)
                        throw new Problem(L.F("zipLinkNotPacked", name));
                    if ((ca & FileAttributes.Directory) != 0) dirs.Add((child, entry + "/" + name));
                    else plan.Add(PlanOf(child, entry + "/" + name, ca));
                }
                for (var d = dirs.Count - 1; d >= 0; d--) pending.Push(dirs[d]);
            }
        }
        return plan;
    }

    private static Planned PlanOf(string full, string entry, FileAttributes attrs)
    {
        var isDir = (attrs & FileAttributes.Directory) != 0;
        FileSystemInfo info = isDir ? new DirectoryInfo(full) : new FileInfo(full);
        return new Planned(full, entry, isDir,
            isDir ? 0 : ((FileInfo)info).Length,
            Safe(() => info.LastWriteTimeUtc), attrs);
    }

    /// <summary>ZIPのDOS日時に収まる範囲へ寄せる。範囲外で落とさない。</summary>
    private static DateTimeOffset ZipTime(DateTime utc)
    {
        var min = new DateTime(1980, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var max = new DateTime(2107, 12, 31, 23, 59, 58, DateTimeKind.Utc);
        var value = utc == DateTime.MinValue ? min
            : DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        return new DateTimeOffset(value < min ? min : value > max ? max : value);
    }

    // ---------- 解凍 ----------

    public static OperationResult Unpack(
        IReadOnlyList<FileEntry> items, string destinationDir,
        Action<OperationProgress>? progress = null,
        CancellationToken token = default,
        FileOpHooks? hooks = null,
        Func<ConflictRequest, ConflictDecision>? confirmConflict = null)
    {
        destinationDir = Path.GetFullPath(destinationDir);
        var ctx = new Context
        {
            ItemCount = items.Count, Progress = progress, Token = token,
            Hooks = hooks, DestinationDir = destinationDir,
            ConfirmConflict = confirmConflict,
        };
        OperationResult Result(int done, List<string> problems, bool cancelled,
            int unprocessed = 0) => new(done, problems, cancelled,
                ctx.Overwritten, ctx.Renamed, ctx.Skipped, unprocessed);
        var problems = new List<string>();
        if (File.Exists(destinationDir))
            return Result(0, new List<string> { L.T("zipDestIsFile") }, false);

        // 進捗の分母と安全確認のため、書き始める前に全部のZIPを見る。
        ctx.Scanning = true;
        ctx.Status = L.T("scanning");
        ctx.Report();
        var plans = new List<ZipPlan>();
        try
        {
            for (var i = 0; i < items.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                ctx.ItemIndex = i + 1;
                ctx.ItemName = items[i].Name;
                ctx.Report();
                plans.Add(ScanZip(items[i]));
            }
        }
        catch (OperationCanceledException)
        {
            return Result(0, problems, true, items.Count);
        }
        ctx.Scanning = false;
        var files = plans.Where(x => x.Error is null)
            .SelectMany(x => x.Entries).Where(x => !x.IsDirectory).ToArray();
        ctx.FilesTotal = files.Length;
        ctx.BytesTotal = files.Aggregate(0L, (a, x) => SaturatingAdd(a, x.Size));

        var done = 0;
        var extracted = 0;
        for (var i = 0; i < plans.Count; i++)
        {
            if (token.IsCancellationRequested)
            {
                if (extracted > 0) problems.Add(L.F("zipExtractedRemain", extracted));
                return Result(done, problems, true, plans.Count - i);
            }
            var plan = plans[i];
            ctx.ItemIndex = i + 1;
            ctx.ItemName = plan.Item.Name;
            ctx.Status = L.T("processing");
            ctx.Report();
            if (plan.Error is not null)
            {
                problems.Add(L.F("itemProblem", plan.Item.Name, plan.Error));
                continue;
            }
            try
            {
                var (ok, count, entryProblems) = ExtractZip(ctx, plan,
                    ArchiveDestination(destinationDir, plan.Item.Name));
                extracted += count;
                problems.AddRange(entryProblems.Select(
                    x => L.F("itemProblem", plan.Item.Name, x)));
                if (ok) done++;
            }
            catch (OperationCanceledException)
            {
                if (ctx.ExtractedFiles > 0)
                    problems.Add(L.F("zipExtractedRemain", ctx.ExtractedFiles));
                return Result(done, problems, true, plans.Count - i);
            }
            catch (Exception ex)
            {
                problems.Add(L.F("itemProblem", plan.Item.Name, Reason(ex)));
            }
        }
        return Result(done, problems, token.IsCancellationRequested);
    }

    private static ZipPlan ScanZip(FileEntry item)
    {
        ZipPlan Bad(string error) => new(item, Array.Empty<ZipEntryPlan>(), error);
        if (item.IsParent) return Bad(L.T("parentRowReason"));
        if (item.IsDirectory || !IsZipName(item.Name)) return Bad(L.T("zipNotZip"));
        try
        {
            using var zip = OpenZip(item.FullPath);
            var fallbackNames = FallbackNames(item.FullPath);
            var entries = new List<ZipEntryPlan>();
            for (var i = 0; i < zip.Entries.Count; i++)
            {
                var entry = zip.Entries[i];
                // .NET 8は指定した古いコードページをUTF-8印付きにも
                // 使ってしまう。まず印どおりに読み、置換文字になった
                // 名前だけ古いコードページ側の同じ項目から取る。
                var fullName = entry.FullName.Contains('�') &&
                    i < fallbackNames.Count && !fallbackNames[i].Contains('�')
                        ? fallbackNames[i] : entry.FullName;
                var relative = SafeRelativePath(fullName);
                if (relative is null)
                    return Bad(L.F("zipUnsafe", Short(fullName)));
                var external = entry.ExternalAttributes;
                var unixType = (external >> 16) & 0xF000;
                var attrs = (FileAttributes)(external & 0xFF);
                if (unixType == 0xA000 || (attrs & FileAttributes.ReparsePoint) != 0 ||
                    unixType is not (0 or 0x8000 or 0x4000))
                    return Bad(L.F("zipLink", Short(fullName)));
                var isDir = fullName.EndsWith('/') ||
                            fullName.EndsWith('\\') ||
                            (attrs & FileAttributes.Directory) != 0 || unixType == 0x4000;
                entries.Add(new ZipEntryPlan(i, fullName, entry.FullName, relative, isDir,
                    isDir ? 0 : entry.Length, entry.LastWriteTime.UtcDateTime, attrs));
            }
            return entries.Count == 0 ? Bad(L.T("zipEmpty")) : new ZipPlan(item, entries, null);
        }
        catch (InvalidDataException) { return Bad(L.T("zipBroken")); }
        catch (NotSupportedException) { return Bad(L.T("zipUnsupported")); }
        catch (Exception ex) { return Bad(Reason(ex)); }
    }

    private static string Short(string name) =>
        name.Length <= 80 ? name : name[..77] + "…";

    /// <summary>
    /// UTF-8の印がある名前はUTF-8、無い古い名前は表示言語の昔の
    /// コードページ（日本語ならCP932）で読む。取れなければUTF-8。
    /// </summary>
    private static Encoding FallbackEncoding() =>
        ViewerText.LegacyEncoding(437);

    private static ZipArchive OpenZip(string path, Encoding? encoding = null) => new(
        new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 256 * 1024,
            FileOptions.SequentialScan),
        ZipArchiveMode.Read, leaveOpen: false, encoding);

    private static IReadOnlyList<string> FallbackNames(string path)
    {
        try
        {
            using var zip = OpenZip(path, FallbackEncoding());
            return zip.Entries.Select(x => x.FullName).ToArray();
        }
        catch { return Array.Empty<string>(); }
    }

    /// <summary>
    /// 指定された展開先の下に、アーカイブ名（拡張子なし）のフォルダを
    /// 用意する。すでにある通常フォルダはそのまま使い、中の同名は
    /// 既存の上書き確認へ回す。同名ファイルやリンクはたどらず理由を返す。
    /// </summary>
    private static string ArchiveDestination(string baseDir, string zipName)
    {
        var stem = Path.GetFileNameWithoutExtension(zipName).TrimEnd('.', ' ');
        if (stem.Length == 0) stem = zipName;
        Directory.CreateDirectory(baseDir);
        var destination = Path.Combine(baseDir, stem);
        if (File.Exists(destination)) throw new Problem(L.T("zipDestIsFile"));
        if (Directory.Exists(destination) && FileTransfer.IsLink(destination))
            throw new Problem(L.F("zipLink", stem));
        Directory.CreateDirectory(destination);
        if (File.Exists(destination)) throw new Problem(L.T("zipDestIsFile"));
        if (FileTransfer.IsLink(destination))
            throw new Problem(L.F("zipLink", stem));
        return destination;
    }

    private static (bool Ok, int Extracted, List<string> Problems) ExtractZip(
        Context ctx, ZipPlan plan, string destinationDir)
    {
        var problems = new List<string>();
        var hard = false;
        var extracted = 0;
        var folderTimes = new List<(string Path, DateTime WrittenUtc)>();
        Directory.CreateDirectory(destinationDir);
        using var zip = OpenZip(plan.Item.FullPath);
        if (zip.Entries.Count != plan.Entries.Count)
            throw new Problem(L.T("sourceChangedAfterScan"));

        foreach (var planned in plan.Entries)
        {
            ctx.Token.ThrowIfCancellationRequested();
            var entry = zip.Entries[planned.Index];
            if (entry.FullName != planned.SourceName ||
                (!planned.IsDirectory && entry.Length != planned.Size))
                throw new Problem(L.T("sourceChangedAfterScan"));
            var dest = Path.GetFullPath(Path.Combine(destinationDir, planned.Relative));
            if (!IsInside(dest, destinationDir))
                throw new Problem(L.F("zipUnsafe", Short(planned.FullName)));

            if (planned.IsDirectory)
            {
                var error = EnsureFolder(destinationDir, planned.Relative);
                if (error is not null)
                {
                    hard = true;
                    problems.Add(L.F("itemProblem", planned.Relative, error));
                }
                else folderTimes.Add((dest, planned.WrittenUtc));
                continue;
            }

            ctx.BeginFile(plan.Item.FullPath, dest, planned.Size);
            try
            {
                var parent = Path.GetDirectoryName(planned.Relative) ?? "";
                var error = parent.Length == 0 ? null : EnsureFolder(destinationDir, parent);
                if (error is not null)
                {
                    hard = true;
                    problems.Add(L.F("itemProblem", planned.Relative, error));
                    ctx.FinishFile(false);
                    continue;
                }
                var (done, problem, failed) = ExtractFile(ctx, entry, planned, dest, plan.Item.Name);
                if (done) { extracted++; ctx.ExtractedFiles++; }
                if (failed) hard = true;
                if (problem is not null)
                    problems.Add(L.F("itemProblem", planned.Relative, problem));
                ctx.FinishFile(done);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                hard = true;
                problems.Add(L.F("itemProblem", planned.Relative, Reason(ex)));
                ctx.FinishFile(false);
            }
        }

        // フォルダの日時は中身を入れた後で。深い方から当てる。
        foreach (var (path, written) in folderTimes
                     .OrderByDescending(x => x.Path.Length))
            try
            {
                if (written != DateTime.MinValue)
                    Directory.SetLastWriteTimeUtc(path, written);
            }
            catch { }
        return (!hard, extracted, problems);
    }

    /// <summary>
    /// 展開先の下のフォルダを用意する。途中や最後がリンク・ファイルなら
    /// たどらずに理由を返す（リンク越しに外へ書かない）。
    /// </summary>
    private static string? EnsureFolder(string destinationDir, string relative)
    {
        var current = destinationDir;
        foreach (var part in relative.Split(Path.DirectorySeparatorChar))
        {
            if (part.Length == 0) continue;
            current = Path.Combine(current, part);
            if (File.Exists(current)) return L.T("zipEntryType");
            if (Directory.Exists(current))
            {
                if (FileTransfer.IsLink(current)) return L.F("zipLink", part);
                continue;
            }
            Directory.CreateDirectory(current);
        }
        return null;
    }

    private static (bool Done, string? Problem, bool Failed) ExtractFile(
        Context ctx, ZipArchiveEntry entry, ZipEntryPlan planned, string dest,
        string zipName)
    {
        var folder = Path.GetDirectoryName(dest) ?? "";
        if (Directory.Exists(dest)) return (false, L.T("zipEntryType"), true);
        if (!File.Exists(dest))
        {
            string? temp = FileTransfer.UniqueTemp(folder);
            try
            {
                WriteEntry(ctx, entry, planned, temp);
                if (FileTransfer.Exists(dest)) return (false, L.T("nameAlsoExists"), true);
                File.Move(temp, dest);
                temp = null;
                return (true, null, false);
            }
            finally { if (temp is not null) FileTransfer.RemoveOwnTemp(temp); }
        }

        if (FileTransfer.IsLink(dest))
            return (false, L.T("existingLinkNoOverwrite"), true);
        if (ctx.ConfirmConflict is null)
        {
            ctx.Skipped++;
            return (false, L.T("alreadyExistsSkipped"), false);
        }

        var info = new FileInfo(dest);
        var existing = (info.Length, Safe(() => info.LastWriteTimeUtc),
            File.GetAttributes(dest));
        var request = new ConflictRequest(
            Path.GetFileName(dest), planned.FullName, dest,
            zipName, folder,
            planned.WrittenUtc, existing.Item2, planned.Size, existing.Length,
            ConflictNames.Automatic(folder, Path.GetFileName(dest)),
            ConflictDecision.Default);
        var decision = AskConflict(ctx, request);

        string? skip = decision.Action switch
        {
            ConflictAction.Skip => L.T("skippedSameName"),
            ConflictAction.NewerOnly when planned.WrittenUtc == DateTime.MinValue ||
                existing.Item2 == DateTime.MinValue ||
                planned.WrittenUtc <= existing.Item2 => L.T("skippedNotNewer"),
            ConflictAction.LargerOnly when planned.Size <= existing.Length =>
                L.T("skippedNotLarger"),
            _ => null,
        };
        if (skip is not null)
        {
            ctx.Skipped++;
            return (false, skip, false);
        }

        string? newName = null;
        if (decision.Action is ConflictAction.RenameIncoming or ConflictAction.RenameExisting)
        {
            if (decision.NameMode == ConflictNameMode.Manual)
            {
                var invalid = ConflictNames.ValidateManual(decision.ManualName, folder);
                if (invalid is not null) return (false, invalid, true);
                newName = decision.ManualName;
            }
            else newName = ConflictNames.Automatic(folder, Path.GetFileName(dest));
        }
        if (decision.Action == ConflictAction.RenameIncoming)
            ctx.DestinationPath = Path.Combine(folder, newName!);

        string? temp2 = FileTransfer.UniqueTemp(folder);
        string? movedExisting = null;
        try
        {
            WriteEntry(ctx, entry, planned, temp2);
            var now = new FileInfo(dest);
            if (!now.Exists || FileTransfer.IsLink(dest) ||
                (now.Length, Safe(() => now.LastWriteTimeUtc), File.GetAttributes(dest)) != existing)
                return (false, L.T("existingChangedAfterConfirm"), true);

            if (decision.Action == ConflictAction.RenameIncoming)
            {
                var target = Path.Combine(folder, newName!);
                if (FileTransfer.Exists(target)) return (false, L.T("nameAlsoExists"), true);
                File.Move(temp2, target);
                temp2 = null;
                ctx.Renamed++;
            }
            else if (decision.Action == ConflictAction.RenameExisting)
            {
                var target = Path.Combine(folder, newName!);
                if (FileTransfer.Exists(target)) return (false, L.T("nameAlsoExists"), true);
                File.Move(dest, target);
                movedExisting = target;
                if (FileTransfer.Exists(dest))
                    throw new Problem(L.T("sameNameAppearedAfterAside"));
                File.Move(temp2, dest);
                temp2 = null;
                movedExisting = null;
                ctx.Renamed++;
            }
            else
            {
                FileTransfer.ReplaceFile(temp2, dest, existing.Item3);
                temp2 = null;
                ctx.Overwritten++;
            }
            return (true, null, false);
        }
        catch (Exception ex) when (movedExisting is not null)
        {
            string note;
            try
            {
                if (FileTransfer.Exists(dest))
                    throw new IOException(L.T("originalNameOccupied"));
                File.Move(movedExisting, dest);
                note = L.T("existingRestored");
            }
            catch { note = L.F("existingRemainsAs", Path.GetFileName(movedExisting)); }
            if (ex is OperationCanceledException) throw;
            return (false, L.F("reasonWithNote", Reason(ex), note), true);
        }
        finally { if (temp2 is not null) FileTransfer.RemoveOwnTemp(temp2); }
    }

    private static ConflictDecision AskConflict(Context ctx, ConflictRequest request)
    {
        var remembered = ctx.RememberedConflict;
        var manualRename = remembered is
        {
            NameMode: ConflictNameMode.Manual,
            Action: ConflictAction.RenameIncoming or ConflictAction.RenameExisting,
        };
        if (remembered is not null && !manualRename) return remembered;
        var initial = (remembered ?? ctx.LastConflict ?? ConflictDecision.Default) with
        { ManualName = null, Cancelled = false };
        ConflictDecision decision;
        ctx.Status = L.T("waitingConfirmation");
        ctx.Report();
        try { decision = ctx.ConfirmConflict!(request with { Initial = initial }); }
        catch { throw new OperationCanceledException(); }
        ctx.Status = L.T("processing");
        ctx.Report();
        ctx.Token.ThrowIfCancellationRequested();
        if (decision.Cancelled) throw new OperationCanceledException();
        ctx.LastConflict = decision;
        ctx.RememberedConflict = decision.ApplyToRest ? decision : null;
        return decision;
    }

    private static void WriteEntry(
        Context ctx, ZipArchiveEntry entry, ZipEntryPlan planned, string temp)
    {
        using (var input = entry.Open())
        using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write,
                   FileShare.None, 256 * 1024))
        {
            CopyStream(ctx, input, output, planned.Relative);
            output.Flush();
            if (output.Length != planned.Size)
                throw new Problem(L.T("copiedSizeMismatch"));
        }
        // 日時と属性は可能な範囲で。読み取り専用を付ける前に日時を入れる。
        try
        {
            if (planned.WrittenUtc != DateTime.MinValue)
                File.SetLastWriteTimeUtc(temp, planned.WrittenUtc);
        }
        catch { }
        try
        {
            var attrs = planned.Attributes &
                (FileAttributes.ReadOnly | FileAttributes.Hidden |
                 FileAttributes.System | FileAttributes.Archive);
            if (attrs != 0) File.SetAttributes(temp, attrs);
        }
        catch { }
    }

    private static void CopyStream(Context ctx, Stream input, Stream output, string name)
    {
        var buffer = new byte[256 * 1024];
        long written = 0;
        while (true)
        {
            ctx.Token.ThrowIfCancellationRequested();
            var read = input.Read(buffer, 0, buffer.Length);
            if (read == 0) break;
            if (ctx.Hooks?.FailWrite?.Invoke(name, written) is { } failure)
                throw failure;
            output.Write(buffer, 0, read);
            written += read;
            ctx.CurrentBytesDone += read;
            ctx.Report();
        }
        ctx.Token.ThrowIfCancellationRequested();
    }

    private static DateTime Safe(Func<DateTime> get)
    {
        try { return get(); } catch { return DateTime.MinValue; }
    }

    private static string Reason(Exception ex) => ex switch
    {
        Problem => ex.Message,
        InvalidDataException => L.T("zipBroken"),
        NotSupportedException => L.T("zipUnsupported"),
        _ => FileTransfer.Reason(ex),
    };
}
