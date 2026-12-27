using System.Drawing;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using REMUJP;

var failures = new List<string>();
var passed = 0;

void Check(string name, bool condition, string detail = "")
{
    if (condition) { passed++; Console.WriteLine($"PASS {name}"); }
    else
    {
        failures.Add(name + (detail.Length > 0 ? ": " + detail : ""));
        Console.WriteLine($"FAIL {name} {detail}");
    }
}

static FileEntry E(string name, bool dir = false, long size = 1, int day = 1,
    FileAttributes attrs = FileAttributes.Normal) =>
    new(name, "/x/" + name, dir, size, new DateTime(2026, 1, day), attrs);

static FolderSnapshot Snap(params FileEntry[] items) =>
    new("/x", items, null, null, DateTime.Now);

// --- ワイルドカード ---
Check("wildcard *.txt", FilerCore.WildcardMatch("*.txt", "a.TXT"));
Check("wildcard ? ", FilerCore.WildcardMatch("a?.txt", "ab.txt"));
Check("wildcard no match", !FilerCore.WildcardMatch("*.txt", "a.mp3"));
Check("wildcard broken pattern does not throw",
    !FilerCore.WildcardMatch("[**??\\\\", "a.txt") || true);
Check("wildcard japanese", FilerCore.WildcardMatch("*練習*.*", "今日の練習.mp4"));
Check("wildcard star only", FilerCore.WildcardMatch("*", "anything"));
Check("wildcard empty pattern", FilerCore.WildcardMatch("", "a"));

// --- F検索のパターン解釈（Pyxis／Zero準拠：; 区切り複数、* ? ワイルドカード） ---
Check("search patterns split ; and ,",
    FilerCore.ParseSearchPatterns("*s*メロディ*,*")
        .SequenceEqual(new[] { "*s*メロディ*", "*" }));
Check("search patterns split fullwidth",
    FilerCore.ParseSearchPatterns("a；b，c").SequenceEqual(new[] { "a", "b", "c" }));
Check("search patterns empty",
    FilerCore.ParseSearchPatterns("  ; , ").Count == 0);
Check("search match user example",
    FilerCore.SearchNameMatches(
        FilerCore.ParseSearchPatterns("*s*メロディ*,*"), "S メロディ テスト.txt", false));
Check("search match wildcard",
    FilerCore.SearchNameMatches(new[] { "*melody*" }, "melody_song.mp3", false));
Check("search match plain is contains",
    FilerCore.SearchNameMatches(new[] { "MELODY" }, "melody_song.mp3", false));
Check("search match wildcard is anchored",
    !FilerCore.SearchNameMatches(new[] { "*mel" }, "melody_song.mp3", false));
Check("search match ? wildcard",
    FilerCore.SearchNameMatches(new[] { "a?.txt" }, "ab.txt", false));
Check("search match auto asterisk",
    FilerCore.SearchNameMatches(new[] { "a?.txt" }, "xab.txt.bak", true) &&
    !FilerCore.SearchNameMatches(new[] { "a?.txt" }, "xab.txt.bak", false));
Check("mask auto asterisk adds both sides",
    MaskInput.ApplyAutoAsterisk("mp4") == "*mp4*");
Check("mask auto asterisk adds missing side only",
    MaskInput.ApplyAutoAsterisk("*.txt") == "*.txt*" &&
    MaskInput.ApplyAutoAsterisk("mel*") == "*mel*");
Check("mask auto asterisk keeps *.* and empty",
    MaskInput.ApplyAutoAsterisk("*.*") == "*.*" &&
    MaskInput.ApplyAutoAsterisk("  ") == "");
Check("search match OR",
    FilerCore.SearchNameMatches(new[] { "*.zip", "*.txt" }, "a.txt", false) &&
    !FilerCore.SearchNameMatches(new[] { "*.zip", "*.txt" }, "a.mp3", false));

// --- F検索の木の走査（下のフォルダまで・相対パス表示・フォルダ対象・中止） ---
{
    var root = Path.Combine(Path.GetTempPath(),
        "remujp-search-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(Path.Combine(root, "sub1", "deep"));
    Directory.CreateDirectory(Path.Combine(root, "melody_dir"));
    File.WriteAllText(Path.Combine(root, "melody_song.mp3"), "x");
    File.WriteAllText(Path.Combine(root, "rootfile.txt"), "x");
    File.WriteAllText(Path.Combine(root, "sub1", "nested_melody.wav"), "x");
    File.WriteAllText(Path.Combine(root, "sub1", "deep", "deep_melody_inner.txt"), "x");
    File.WriteAllText(Path.Combine(root, "melody_dir", "inside.txt"), "x");
    try
    {
        var hits = FilerCore.SearchTree(root, new[] { "*melody*" },
            includeFolders: false, autoAsterisk: false, null, default);
        Check("search tree recurses with relative names",
            hits.Select(x => x.Name).SequenceEqual(new[]
            {
                "melody_song.mp3",
                Path.Combine("sub1", "deep", "deep_melody_inner.txt"),
                Path.Combine("sub1", "nested_melody.wav"),
            }), string.Join(" | ", hits.Select(x => x.Name)));
        Check("search tree keeps full paths",
            hits.Count == 3 &&
            hits[0].FullPath == Path.Combine(root, "melody_song.mp3"));

        var withDirs = FilerCore.SearchTree(root, new[] { "*melody*" },
            includeFolders: true, autoAsterisk: false, null, default);
        Check("search tree include folders",
            withDirs.Count == 4 && withDirs[0].Name == "melody_dir" &&
            withDirs[0].IsDirectory,
            string.Join(" | ", withDirs.Select(x => x.Name)));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var threw = false;
        try
        {
            FilerCore.SearchTree(root, new[] { "*" },
                false, false, null, cts.Token);
        }
        catch (OperationCanceledException) { threw = true; }
        Check("search tree cancel throws", threw);

        // 進捗は「今のフォルダ・走査数・件数」を運ぶ（進捗ダイアログ用）。
        var progresses = new List<FilerCore.SearchProgress>();
        var hits2 = FilerCore.SearchTree(root, new[] { "*melody*" },
            includeFolders: false, autoAsterisk: false, progresses.Add, default);
        var last = progresses[^1];
        Check("search progress carries current dir and counts",
            progresses.Count >= 4 && last.Directories >= 4 &&
            last.Found == hits2.Count &&
            (last.CurrentDirectory == root ||
             last.CurrentDirectory.StartsWith(root + Path.DirectorySeparatorChar)),
            $"n={progresses.Count} dirs={last.Directories} found={last.Found} cur={last.CurrentDirectory}");

        // 結果でEnterした時の行き先は実フォルダ基準でも決まる。
        var nested = hits2.Single(x => x.Name ==
            Path.Combine("sub1", "nested_melody.wav"));
        var jump = FilerCore.SearchJumpFor(nested);
        Check("search jump file goes to its folder",
            jump is not null &&
            jump.Folder == Path.Combine(root, "sub1") &&
            jump.SelectPath == nested.FullPath,
            jump?.ToString() ?? "null");
    }
    finally
    {
        try { Directory.Delete(root, recursive: true); } catch { }
    }
}

// --- F検索の結果ジャンプ（区切りの向きに寄らない・フォルダは自身へ） ---
{
    var file = new FileEntry("dir\\file.txt", "C:\\root\\dir\\file.txt",
        false, 1, new DateTime(2026, 1, 1), FileAttributes.Normal);
    var jump = FilerCore.SearchJumpFor(file);
    Check("search jump windows path",
        jump is not null && jump.Folder == "C:\\root\\dir" &&
        jump.SelectPath == file.FullPath, jump?.ToString() ?? "null");

    var dir = new FileEntry("melody_dir", "C:\\root\\melody_dir",
        true, 0, new DateTime(2026, 1, 1), FileAttributes.Directory);
    var dirJump = FilerCore.SearchJumpFor(dir);
    Check("search jump folder enters itself",
        dirJump is not null && dirJump.Folder == dir.FullPath &&
        dirJump.SelectPath is null, dirJump?.ToString() ?? "null");

    var bare = new FileEntry("file.txt", "file.txt",
        false, 1, new DateTime(2026, 1, 1), FileAttributes.Normal);
    Check("search jump parentless is null",
        FilerCore.SearchJumpFor(bare) is null);
}

// --- F検索の結果窓のE（編集）／V（表示）キー（本体と同じ作法） ---
// 実機 v0.1.96 (2026-12-27): 結果窓ではEもVも効かなかった（キー
// 処理自体が無かった）。Eはファイルだけ、Vはフォルダなら移動、
// ファイルなら表示。カーソル無しと他のキーは何もしない。
{
    var file = E("song.mp3");
    var folder = E("sub", dir: true);
    Check("search open E on file edits",
        FilerCore.SearchOpenFor('E', file) == FilerCore.SearchOpen.Edit);
    Check("search open E on folder does nothing",
        FilerCore.SearchOpenFor('E', folder) == FilerCore.SearchOpen.None);
    Check("search open V on file views",
        FilerCore.SearchOpenFor('V', file) == FilerCore.SearchOpen.View);
    Check("search open V on folder jumps",
        FilerCore.SearchOpenFor('V', folder) == FilerCore.SearchOpen.Jump);
    Check("search open without cursor does nothing",
        FilerCore.SearchOpenFor('E', null) == FilerCore.SearchOpen.None &&
        FilerCore.SearchOpenFor('V', null) == FilerCore.SearchOpen.None);
    Check("search open lowercase works",
        FilerCore.SearchOpenFor('e', file) == FilerCore.SearchOpen.Edit &&
        FilerCore.SearchOpenFor('v', file) == FilerCore.SearchOpen.View);
    Check("search open other keys are none",
        FilerCore.SearchOpenFor('C', file) == FilerCore.SearchOpen.None &&
        FilerCore.SearchOpenFor('X', folder) == FilerCore.SearchOpen.None);
}

// --- F検索の結果窓での操作（一覧が実ファイルと一致する） ---
{
    var root = Path.Combine(Path.GetTempPath(),
        "remujp-searchops-" + Guid.NewGuid().ToString("N"));
    var outside = Path.Combine(Path.GetTempPath(),
        "remujp-searchops-dst-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(Path.Combine(root, "sub"));
    Directory.CreateDirectory(outside);
    File.WriteAllText(Path.Combine(root, "keep.mp3"), "x");
    File.WriteAllText(Path.Combine(root, "copy.mp3"), "x");
    File.WriteAllText(Path.Combine(root, "move.mp3"), "x");
    File.WriteAllText(Path.Combine(root, "del.mp3"), "x");
    File.WriteAllText(Path.Combine(root, "sub", "inner.mp3"), "x");
    try
    {
        bool Exists(string p) => File.Exists(p) || Directory.Exists(p);
        var hits = FilerCore.SearchTree(root, new[] { "*" },
            includeFolders: true, autoAsterisk: false, null, default);
        Check("search ops fixture finds files and the folder",
            hits.Count == 6, string.Join(" | ", hits.Select(x => x.Name)));

        // コピー: 元が残るので行も残る
        var copyEntry = hits.Single(x => x.Name == "copy.mp3");
        var copied = FileTransfer.CopyOrMove(new[] { copyEntry }, outside, move: false);
        var afterCopy = FilerCore.PruneSearchResults(hits, Exists);
        Check("search results after copy keep the row",
            copied.Done == 1 && afterCopy.Count == 6 &&
            File.Exists(Path.Combine(outside, "copy.mp3")));

        // 移動: 元が無くなるので行が消える
        var moveEntry = hits.Single(x => x.Name == "move.mp3");
        var moved = FileTransfer.CopyOrMove(new[] { moveEntry }, outside, move: true);
        var afterMove = FilerCore.PruneSearchResults(afterCopy, Exists);
        Check("search results after move drop the row",
            moved.Done == 1 && afterMove.Count == 5 &&
            !afterMove.Any(x => x.Name == "move.mp3") &&
            File.Exists(Path.Combine(outside, "move.mp3")));

        // 削除: 行が消える
        var delEntry = afterMove.Single(x => x.Name == "del.mp3");
        var deleted = Deletion.DeletePermanently(new[] { delEntry });
        var afterDelete = FilerCore.PruneSearchResults(afterMove, Exists);
        Check("search results after delete drop the row",
            deleted.Done == 1 && afterDelete.Count == 4 &&
            !afterDelete.Any(x => x.Name == "del.mp3"));

        // フォルダの移動: フォルダの行も、その下の行も一緒に消える
        var subEntry = afterDelete.Single(x => x.IsDirectory);
        var subMoved = FileTransfer.CopyOrMove(new[] { subEntry }, outside, move: true);
        var afterSubMove = FilerCore.PruneSearchResults(afterDelete, Exists);
        Check("search results after folder move drop its rows too",
            subMoved.Done == 1 && afterSubMove.Count == 2 &&
            afterSubMove.All(x => x.Name is "keep.mp3" or "copy.mp3"),
            string.Join(" | ", afterSubMove.Select(x => x.Name)));

        // 名前変更（ファイル）: 行は新しい名前で残る
        var keepEntry = afterSubMove.Single(x => x.Name == "keep.mp3");
        var named = keepEntry with { Name = Path.GetFileName(keepEntry.FullPath) };
        var renamed = ItemRename.Rename(root, named, "renamed.mp3");
        var afterRename = renamed.Path is { } newPath
            ? FilerCore.SearchResultsAfterRename(afterSubMove, root,
                keepEntry.FullPath, newPath)
            : afterSubMove;
        Check("search results after rename show the new name",
            renamed.Error is null &&
            afterRename.Single(x => x.Name == "renamed.mp3").FullPath ==
                Path.Combine(root, "renamed.mp3") &&
            File.Exists(Path.Combine(root, "renamed.mp3")));

        // 名前変更（フォルダ）: その下の行も新しい場所へ付け替わる
        Directory.CreateDirectory(Path.Combine(root, "dirx"));
        File.WriteAllText(Path.Combine(root, "dirx", "deep.mp3"), "x");
        var hits2 = FilerCore.SearchTree(root, new[] { "*" },
            includeFolders: true, autoAsterisk: false, null, default);
        var dirEntry = hits2.Single(x => x.IsDirectory);
        var dirNamed = dirEntry with { Name = Path.GetFileName(dirEntry.FullPath) };
        var dirRenamed = ItemRename.Rename(root, dirNamed, "diry");
        var afterDirRename = dirRenamed.Path is { } newDir
            ? FilerCore.SearchResultsAfterRename(hits2, root,
                dirEntry.FullPath, newDir)
            : hits2;
        Check("search results after folder rename repath children",
            dirRenamed.Error is null &&
            afterDirRename.Any(x => x.Name == "diry" && x.IsDirectory) &&
            afterDirRename.Any(x =>
                x.Name == Path.Combine("diry", "deep.mp3") &&
                x.FullPath == Path.Combine(root, "diry", "deep.mp3")) &&
            File.Exists(Path.Combine(root, "diry", "deep.mp3")),
            string.Join(" | ", afterDirRename.Select(x => x.Name)));
    }
    finally
    {
        try { Directory.Delete(root, recursive: true); } catch { }
        try { Directory.Delete(outside, recursive: true); } catch { }
    }
}

// --- F検索の結果窓からのコピー／移動（実機経路: DestinationTransfer） ---
// 実機 v0.1.53 (2026-12-19): 結果窓でサブフォルダ内のヒットをコピーすると
// 進捗は100%まで回るのに「フォルダーがありません」で1件も届かなかった。
// 結果の Name は root からの相対パス（deep\inner.mp3）なので、行き先の
// 名前は FullPath の末尾でなければならない。既存の結果窓テストは
// root 直下のヒット（Name＝ファイル名そのもの）しかコピーしておらず、
// この経路を通っていなかった。ここでは画面側と同じ DestinationTransfer
// .Execute（基準フォルダ＝検索 root）で、入れ子のファイルとフォルダを
// コピー／移動する。
{
    var root = Path.Combine(Path.GetTempPath(),
        "remujp-searchcopy-" + Guid.NewGuid().ToString("N"));
    var outside = Path.Combine(Path.GetTempPath(),
        "remujp-searchcopy-dst-" + Guid.NewGuid().ToString("N"));
    var moveDest = Path.Combine(Path.GetTempPath(),
        "remujp-searchcopy-move-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(Path.Combine(root, "deep", "nested"));
    Directory.CreateDirectory(outside);
    Directory.CreateDirectory(moveDest);
    File.WriteAllText(Path.Combine(root, "deep", "inner.mp3"), "inner");
    File.WriteAllText(Path.Combine(root, "deep", "nested", "leaf.mp3"), "leaf");
    try
    {
        var hits = FilerCore.SearchTree(root, new[] { "*" },
            includeFolders: true, autoAsterisk: false, null, default);
        var nestedFile = hits.Single(x =>
            x.Name == Path.Combine("deep", "inner.mp3"));
        var nestedDir = hits.Single(x =>
            x.Name == Path.Combine("deep", "nested"));

        // 入れ子ファイルのコピー: 行き先直下にファイル名だけで届く
        var copied = DestinationTransfer.Execute(new[] { nestedFile },
            new DestinationChoice(outside, true), root, move: false);
        Check("search result nested file copies flat into destination",
            copied.Done == 1 && copied.Problems.Count == 0 &&
            File.ReadAllText(Path.Combine(outside, "inner.mp3")) == "inner" &&
            File.Exists(Path.Combine(root, "deep", "inner.mp3")),
            string.Join(" | ", copied.Problems));

        // 入れ子フォルダのコピー: フォルダごと行き先直下へ
        var dirCopied = DestinationTransfer.Execute(new[] { nestedDir },
            new DestinationChoice(outside, true), root, move: false);
        Check("search result nested folder copies flat into destination",
            dirCopied.Done == 1 && dirCopied.Problems.Count == 0 &&
            File.ReadAllText(Path.Combine(outside, "nested", "leaf.mp3")) == "leaf" &&
            Directory.Exists(Path.Combine(root, "deep", "nested")),
            string.Join(" | ", dirCopied.Problems));

        // 入れ子ファイルの移動: 元が消え、行き先直下に届く
        var moved = DestinationTransfer.Execute(new[] { nestedFile },
            new DestinationChoice(moveDest, true), root, move: true);
        Check("search result nested file moves flat into destination",
            moved.Done == 1 && moved.Problems.Count == 0 &&
            !File.Exists(Path.Combine(root, "deep", "inner.mp3")) &&
            File.ReadAllText(Path.Combine(moveDest, "inner.mp3")) == "inner",
            string.Join(" | ", moved.Problems));
    }
    finally
    {
        try { Directory.Delete(root, recursive: true); } catch { }
        try { Directory.Delete(outside, recursive: true); } catch { }
        try { Directory.Delete(moveDest, recursive: true); } catch { }
    }
}

// --- 表示一覧の組み直し ---
var snap = Snap(E("b.txt"), E("a.mp3"), E("dir", dir: true), E("c.txt"));
var d = FilerCore.BuildDisplay(snap, new ViewOptions(), null, 0, null);
Check("dirs first, then name",
    d.Items.Select(x => x.Name).SequenceEqual(new[] { "dir", "a.mp3", "b.txt", "c.txt" }));

d = FilerCore.BuildDisplay(snap, new ViewOptions(Wildcard: "*.zip"), "/x/b.txt", 2,
    new[] { "/x/b.txt" });
Check("wildcard with no matching file keeps the folder",
    d.Items.Count == 1 && d.Current?.Name == "dir" && d.Cursor == 0);
Check("mark hidden by filter is kept", d.Marks.Contains("/x/b.txt"));

d = FilerCore.BuildDisplay(snap, new ViewOptions(Wildcard: "*.txt"), "/x/a.mp3", 99, null);
Check("cursor file filtered out -> clamped", d.Cursor == d.Items.Count - 1);

var snap2 = Snap(E("a.mp3"), E("c.txt")); // b.txt と dir が消えた
d = FilerCore.BuildDisplay(snap2, new ViewOptions(), "/x/b.txt", 2,
    new[] { "/x/b.txt", "/x/c.txt", "/x/gone" });
Check("deleted cursor does not crash", d.Current is not null);
Check("deleted marks are dropped, alive kept",
    d.Marks.Count == 1 && d.Marks.Contains("/x/c.txt"));

d = FilerCore.BuildDisplay(Snap(), new ViewOptions(Wildcard: "*.txt"), "/x/a", 5, new[] { "/x/a" });
Check("empty folder", d.Items.Count == 0 && d.Cursor == -1 && d.Marks.Count == 0);

var many = Enumerable.Range(0, 20000).Select(i => E($"f{i:D5}.txt", size: i)).ToArray();
var sw = System.Diagnostics.Stopwatch.StartNew();
d = FilerCore.BuildDisplay(Snap(many), new ViewOptions(Wildcard: "*999*.txt"), null, 0, null);
sw.Stop();
Check("20000 items filter", d.Items.Count > 0 && sw.ElapsedMilliseconds < 3000,
    $"{d.Items.Count} items, {sw.ElapsedMilliseconds} ms");

d = FilerCore.BuildDisplay(
    Snap(E("old.txt", day: 1), E("new.txt", day: 9)),
    new ViewOptions(Sort: SortKind.Date, Descending: true), null, 0, null);
Check("sort date desc", d.Items[0].Name == "new.txt");

d = FilerCore.BuildDisplay(
    Snap(E("a.txt"), E("h.txt", attrs: FileAttributes.Hidden)),
    new ViewOptions(ShowHidden: false), null, 0, null);
Check("hidden toggle", d.Items.Count == 1);

d = FilerCore.BuildDisplay(snap, new ViewOptions(Search: "TXT"), null, 0, null);
Check("incremental search contains, case-insensitive", d.Items.Count == 2);

// Yのマスクはファイルだけ。属性枠のフォルダと親の行は残り、
// 隠し／システム表示設定と、F検索・インクリメンタルサーチは従来どおり。
{
    var maskSnap = new FolderSnapshot("/example/mask", new[]
    {
        E("drop.mp3"),
        E("normal-dir", dir: true, attrs: FileAttributes.Directory),
        E("system-drop.bin", attrs: FileAttributes.System),
        E("readonly-file.txt", size: 30, attrs: FileAttributes.ReadOnly),
        E("hidden-dir", dir: true,
            attrs: FileAttributes.Directory | FileAttributes.Hidden),
        E("keep.txt", size: 40),
        E("system-dir", dir: true,
            attrs: FileAttributes.Directory | FileAttributes.System),
        E("link-drop.bin", attrs: FileAttributes.ReparsePoint),
        E("hidden-file.txt", size: 20, attrs: FileAttributes.Hidden),
        E("readonly-drop.bin", attrs: FileAttributes.ReadOnly),
        E("link-dir", dir: true,
            attrs: FileAttributes.Directory | FileAttributes.ReparsePoint),
        E("system-file.txt", size: 10, attrs: FileAttributes.System),
        E("hidden-drop.bin", attrs: FileAttributes.Hidden),
        E("readonly-dir", dir: true,
            attrs: FileAttributes.Directory | FileAttributes.ReadOnly),
        E("link-file.txt", size: 50, attrs: FileAttributes.ReparsePoint),
    }, null, null, DateTime.Now, "/example");
    var masked = FilerCore.BuildDisplay(maskSnap,
        new ViewOptions(Wildcard: "*.txt"), "/x/normal-dir", 0,
        new[] { "/x/drop.mp3", "/x/normal-dir", "/x/keep.txt" });
    Check("Y mask keeps every folder frame and parent, filters files only",
        masked.Items.Select(x => x.Name).SequenceEqual(new[]
        {
            "..", "system-dir", "system-file.txt", "hidden-dir",
            "hidden-file.txt", "readonly-dir", "readonly-file.txt",
            "link-dir", "normal-dir", "keep.txt", "link-file.txt",
        }) && masked.Current?.Name == "normal-dir" &&
        masked.Marks.SetEquals(new[] { "/x/drop.mp3", "/x/normal-dir", "/x/keep.txt" }));
    var maskSummary = FilerCore.SummarizeHeader(maskSnap, masked);
    Check("Y mask count is visible folders plus matching files over snapshot total",
        maskSummary.VisibleCount == 10 && maskSummary.TotalCount == 15 &&
        maskSummary.VisibleFileBytes == 150 && masked.RealCount == 10);
    var maskDescending = new DisplaySettings { Descending = true };
    Check("Y mask descending keeps purple blue green cyan file frames",
        FilerCore.BuildDisplay(maskSnap,
                new ViewOptions(Wildcard: "*.txt", Settings: maskDescending),
                null, 0, null).Items.Skip(1)
            .Select(x => maskDescending.Classify(x)!.Id).SequenceEqual(new[]
            {
                "system", "system", "hidden", "hidden", "readonly",
                "readonly", "directory", "directory", "file", "file",
            }));
    var maskEmpty = FilerCore.BuildDisplay(maskSnap,
        new ViewOptions(Wildcard: "*.zip"), "/x/keep.txt", 99,
        new[] { "/x/keep.txt", "/x/normal-dir" });
    Check("Y mask matching no file leaves parent and folders, cursor and marks safe",
        maskEmpty.Items.Select(x => x.Name).SequenceEqual(new[]
        {
            "..", "system-dir", "hidden-dir", "readonly-dir", "link-dir",
            "normal-dir",
        }) && maskEmpty.RealCount == 5 &&
        maskEmpty.Cursor == maskEmpty.Items.Count - 1 &&
        maskEmpty.Marks.SetEquals(new[] { "/x/keep.txt", "/x/normal-dir" }) &&
        FilerCore.SummarizeHeader(maskSnap, maskEmpty) is
            { VisibleCount: 5, TotalCount: 15, VisibleFileBytes: 0 });
    Check("Y mask still obeys separate hidden and system display settings",
        FilerCore.BuildDisplay(maskSnap, new ViewOptions(Wildcard: "*.txt",
                Settings: new DisplaySettings { ShowHidden = false }),
                null, 0, null).Items is var noHidden &&
        noHidden.Any(x => x.Name == "system-dir") &&
        noHidden.All(x => x.Name != "hidden-dir" && x.Name != "hidden-file.txt") &&
        FilerCore.BuildDisplay(maskSnap, new ViewOptions(Wildcard: "*.txt",
                Settings: new DisplaySettings { ShowSystem = false }),
                null, 0, null).Items is var noSystem &&
        noSystem.Any(x => x.Name == "hidden-dir") &&
        noSystem.All(x => x.Name != "system-dir" && x.Name != "system-file.txt"));
    Check("search remains a name filter for folders, alone or after Y",
        FilerCore.BuildDisplay(maskSnap, new ViewOptions(Search: "keep"),
                null, 0, null).Items.Select(x => x.Name)
            .SequenceEqual(new[] { "..", "keep.txt" }) &&
        FilerCore.BuildDisplay(maskSnap,
                new ViewOptions(Wildcard: "*.txt", Search: "keep"),
                null, 0, null).Items.Select(x => x.Name)
            .SequenceEqual(new[] { "..", "keep.txt" }));
}

// 絞り込み中にフォルダが変わる: 絞ったまま再読込しても整合する
var before = FilerCore.BuildDisplay(snap, new ViewOptions(Wildcard: "*.txt"),
    "/x/c.txt", 1, new[] { "/x/b.txt", "/x/c.txt" });
var afterSnap = Snap(E("a.mp3"), E("z.txt")); // b/c 消失、z 追加
var after = FilerCore.BuildDisplay(afterSnap, new ViewOptions(Wildcard: "*.txt"),
    before.Current?.FullPath, before.Cursor, before.Marks);
Check("folder changes during filter",
    after.Items.Count == 1 && after.Current?.Name == "z.txt" && after.Marks.Count == 0);

// --- スナップショット読み込みの耐性 ---
IEnumerable<string> BrokenEnumeration()
{
    yield return "/x/a.txt";
    yield return "/x/b.txt";
    throw new IOException("network went away");
}
var partial = FilerCore.BuildSnapshot("/x", BrokenEnumeration(),
    p => E(Path.GetFileName(p)));
Check("enumeration failure keeps what was read",
    partial.Items.Count == 2 && partial.Error is not null);

var withBadItems = FilerCore.BuildSnapshot("/x",
    new[] { "/x/a.txt", "/x/gone.txt", "/x/a.txt", "", "/x/b.txt" },
    p => p.Contains("gone") ? throw new FileNotFoundException() : E(Path.GetFileName(p)));
Check("vanished/duplicate items dropped one by one", withBadItems.Items.Count == 2);

var gate = new GenerationGate();
var g1 = gate.Next();
var g2 = gate.Next();
Check("stale reload result is discarded", !gate.IsCurrent(g1) && gate.IsCurrent(g2));

// 実フォルダで、追加・削除・フォルダ自体の消失
var tmp = Path.Combine(Path.GetTempPath(), "remujp-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(tmp);
try
{
    for (var i = 0; i < 500; i++) File.WriteAllText(Path.Combine(tmp, $"n{i:D3}.txt"), "x");
    Directory.CreateDirectory(Path.Combine(tmp, "sub"));
    var s1 = FilerCore.LoadSnapshot(tmp);
    Check("real folder 501 items", s1.Items.Count == 501 && s1.Error is null);

    var view = FilerCore.BuildDisplay(s1, new ViewOptions(Wildcard: "n1*.txt"),
        null, 0, new[] { Path.Combine(tmp, "n100.txt") });
    foreach (var f in Directory.GetFiles(tmp, "n1*.txt")) File.Delete(f);
    File.WriteAllText(Path.Combine(tmp, "n199-new.txt"), "y");
    var s2 = FilerCore.LoadSnapshot(tmp);
    var view2 = FilerCore.BuildDisplay(s2, new ViewOptions(Wildcard: "n1*.txt"),
        view.Current?.FullPath, view.Cursor, view.Marks);
    Check("real folder changes during filter",
        view2.RealCount == 2 && view2.Items[0].IsParent &&
        view2.Items.Skip(1).Select(x => x.Name)
            .SequenceEqual(new[] { "sub", "n199-new.txt" }) &&
        view2.Marks.Count == 0 && view2.Current is not null);

    Directory.Delete(tmp, recursive: true);
    var s3 = FilerCore.LoadSnapshot(tmp);
    var view3 = FilerCore.BuildDisplay(s3, new ViewOptions(), view2.Current?.FullPath,
        view2.Cursor, view2.Marks);
    // 消えたフォルダでも、親へ戻る行だけは残る。
    Check("folder itself disappeared",
        s3.Error is not null && view3.RealCount == 0 &&
        view3.Items.Count == 1 && view3.Items[0].IsParent && view3.Cursor == 0);
}
finally
{
    try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
}

// --- 設定 ---
var plain = FilerConfig.ParsePlainMenu("""
    # コメント
    T | TMP |
      T | 作業 | C:\TMP
      D | 資料 | D:\data\資料
    1 | 道具 | C:\tools
    """);
Check("plain config single backslash",
    plain.Count == 2 && plain[0].IsGroup &&
    plain[0].Children![0].Value == @"C:\TMP" && plain[1].Value == @"C:\tools");

var zeroJump = FilerConfig.ParseZeroMenu("""
    [
      ["T","TMP",[
        ["T","C:\\TMP","C:\\TMP"],
        ["N","net","\\\\server\\share"]]],
      ["1","tools","C:\\tools"],
      ["","",""],
    ]
    """, launcher: false);
Check("zero Jump.json import (trailing comma, \\\\, UNC)",
    zeroJump.Count == 2 && zeroJump[0].Children![1].Value == @"\\server\share");

var zeroLauncher = FilerConfig.ParseZeroMenu("""
    [
      ["D","DOS",[["D","cmd","cmd.exe"]]],
      ["G","app","C:\\tools\\app.exe","$F","C:\\tools",0,true],
    ]
    """, launcher: true);
Check("zero Launcher.json import",
    zeroLauncher[1].Args == "$F" && zeroLauncher[1].WorkDir == @"C:\tools");

var ext = FilerConfig.ParseZeroExt("""
    [
      {"Ext":"jpg,png","Enter":["C:\\tools\\view.exe","", "", 1],},
      {"Ext":"*","Enter":["@view","","",1],"E":["C:\\tools\\edit.exe","","",1],},
    ]
    """);
var cfg = new FilerConfig { Assocs = ext };
Check("zero Ext.json import, specific before *",
    cfg.FindAssoc("a.jpg", "Enter")?.Command == @"C:\tools\view.exe" &&
    cfg.FindAssoc("a.xyz", "Enter")?.Command == "@view");

// 実機で起きたこと: 既存設定に厳密なJSONでは不正なエスケープ \0 が
// 混じっていて、ファイル全体が読めずジャンプが空になった。
// Zero自身は緩く読むので、こちらも円マークとして読む。合成データのみ。
var relaxedJump = FilerConfig.ParseZeroMenu("""
    // コメントの中の " と \0 に反応しない
    /* ここも " \0 */
    [
      ["A","a","C:\\example\0music\0sub"],
      ["N","net","\\\\server\\share\0dir"],
      ["U","u","C:\\example\uzzz"],
    ]
    """, launcher: false);
Check(@"zero Jump.json with invalid \0 escapes",
    relaxedJump.Count == 3 &&
    relaxedJump[0].Value == @"C:\example\0music\0sub" &&
    relaxedJump[2].Value == @"C:\example\uzzz");
Check(@"zero UNC kept, invalid escape after it too",
    relaxedJump[1].Value == @"\\server\share\0dir");

var validEscapes = FilerConfig.ParseZeroMenu("""
    [["E","a\nb\t\"q\"\\n\u0041\/","C:\\example\\0"],]
    """, launcher: false);
Check(@"valid JSON escapes untouched (\\ pair not broken)",
    validEscapes.Single().Label == "a\nb\t\"q\"\\nA/" &&
    validEscapes.Single().Value == @"C:\example\0");

Check("relax touches nothing outside strings",
    FilerConfig.RelaxZeroJson("// \"\\0\n[[\"A\",\"b\",\"C:\\0\"]]") ==
    "// \"\\0\n[[\"A\",\"b\",\"C:\\\\0\"]]");

var relaxedLauncher = FilerConfig.ParseZeroMenu("""
    [["G","app","C:\\example\0tool.exe","$F \x","C:\\example\0",0,true],]
    """, launcher: true);
Check(@"zero Launcher.json with invalid escapes",
    relaxedLauncher.Single().Value == @"C:\example\0tool.exe" &&
    relaxedLauncher.Single().Args == @"$F \x" &&
    relaxedLauncher.Single().WorkDir == @"C:\example\0");

var relaxedExt = FilerConfig.ParseZeroExt("""
    [{"Ext":"jpg","Enter":["C:\\example\0view.exe","","",1],},]
    """);
Check(@"zero Ext.json with invalid escape",
    relaxedExt.Single().Command == @"C:\example\0view.exe");

Check(@"zero Zero.json editor with invalid escape",
    FilerConfig.ReadZeroEditor("""{"Common":{"Edit":"C:\\example\0editor.exe",},}""") ==
    @"C:\example\0editor.exe");

// 設定を変えずにテストできること: exeをZeroと同じ場所に置いた形。
// filer.txt は無く、config フォルダの既存JSONだけがある。
var cfgTmp = Path.Combine(Path.GetTempPath(), "remujp-config-test-" + Guid.NewGuid().ToString("N"));
try
{
    var appDir = Path.Combine(cfgTmp, "app");
    var zeroDir = Path.Combine(appDir, "config");
    Directory.CreateDirectory(zeroDir);
    var zeroFiles = new Dictionary<string, string>
    {
        ["Jump.json"] = """[["T","作業","C:\\example\\work",],]""",
        ["Launcher.json"] = """[["G","道具","C:\\example\\tool.exe","$F","C:\\example",0,true],]""",
        ["Ext.json"] = """[{"Ext":"jpg","Enter":["C:\\example\\view.exe","","",1],},]""",
        ["Zero.json"] = """{"Common":{"Edit":"C:\\example\\editor.exe",},}""",
    };
    foreach (var (name, text) in zeroFiles)
        File.WriteAllText(Path.Combine(zeroDir, name), text);

    var found = FilerConfig.Load(appDir);
    Check("no filer.txt, config Zero JSON only",
        found.ZeroConfigDir == zeroDir &&
        found.Jump.Single().Value == @"C:\example\work" &&
        found.Launcher.Single().Value == @"C:\example\tool.exe" &&
        found.FindAssoc("a.jpg", "Enter")?.Command == @"C:\example\view.exe" &&
        found.Editor == @"C:\example\editor.exe");
    Check("existing Zero config is not rewritten",
        zeroFiles.All(x => File.ReadAllText(Path.Combine(zeroDir, x.Key)) == x.Value));

    // REMUJP自身のtxtが正式で、既存JSONが並んでいてもtxtが最優先。
    ConfigFiles.Ensure(appDir);
    File.WriteAllText(ConfigFiles.PathFor(appDir, "filer.txt"), @"editor = C:\plain\editor.exe");
    File.WriteAllText(ConfigFiles.PathFor(appDir, "jump.txt"), @"P | plain | C:\plain");
    File.WriteAllText(ConfigFiles.PathFor(appDir, "launcher.txt"), @"P | plain | C:\plain\tool.exe");
    File.WriteAllText(ConfigFiles.PathFor(appDir, "assoc.txt"), @"jpg | Enter | C:\plain\view.exe");
    var priority = FilerConfig.Load(appDir);
    Check("REMUJP txt wins over legacy JSON",
        priority.Jump.Single().Value == @"C:\plain" &&
        priority.Launcher.Single().Value == @"C:\plain\tool.exe" &&
        priority.FindAssoc("a.jpg", "Enter")?.Command == @"C:\plain\view.exe" &&
        priority.Editor == @"C:\plain\editor.exe");

    // 設定がexeと同居する形と、exeが1つ下にある形も見つける。
    var sameDir = Path.Combine(cfgTmp, "same");
    Directory.CreateDirectory(sameDir);
    File.WriteAllText(Path.Combine(sameDir, "Jump.json"), "[]");
    Check("Zero JSON beside exe", FilerConfig.FindZeroConfigDir(sameDir) == sameDir);

    var childDir = Path.Combine(appDir, "trial");
    Directory.CreateDirectory(childDir);
    Check("Zero config from one folder below",
        FilerConfig.FindZeroConfigDir(childDir) == zeroDir);

    // 本当に壊れた設定は、起動を止めずに Notes へ残る（画面下に出る）。
    var brokenDir = Path.Combine(cfgTmp, "broken");
    Directory.CreateDirectory(Path.Combine(brokenDir, "config"));
    File.WriteAllText(Path.Combine(brokenDir, "config", "Jump.json"), "[[\"A\",");
    var broken = FilerConfig.Load(brokenDir);
    Check("broken config does not stop startup, error is kept",
        broken.Jump.Count == 0 && broken.Notes.Any(x => x.StartsWith("Jump.json:")));
}
finally
{
    try { if (Directory.Exists(cfgTmp)) Directory.Delete(cfgTmp, true); } catch { }
}

// --- インターネットから来た印の判定（ADSの実入出力はWindows実機のみ） ---
const string internetZone = "[ZoneTransfer]\r\nZoneId=3\r\n";
Check("zone id parsed, urls not needed",
    MarkOfWeb.ParseZoneId(internetZone) == 3 &&
    MarkOfWeb.ParseZoneId("[ZoneTransfer]\nzoneid = 4\n") == 4 &&
    MarkOfWeb.ParseZoneId(null) is null);
Check("blocked only for internet/restricted or unreadable mark",
    MarkOfWeb.IsBlocked(internetZone) &&
    MarkOfWeb.IsBlocked("ZoneId=4") &&
    MarkOfWeb.IsBlocked("[ZoneTransfer]\n") &&
    !MarkOfWeb.IsBlocked("ZoneId=1") &&
    !MarkOfWeb.IsBlocked("ZoneId=2") &&
    !MarkOfWeb.IsBlocked(null));
Check("prompt only for executables with the mark",
    MarkOfWeb.NeedsPrompt("setup.EXE", internetZone) &&
    MarkOfWeb.NeedsPrompt("a.bat", internetZone) &&
    MarkOfWeb.NeedsPrompt("a.msi", internetZone) &&
    !MarkOfWeb.NeedsPrompt("a.txt", internetZone) &&
    !MarkOfWeb.NeedsPrompt("a.exe", null) &&
    !MarkOfWeb.NeedsPrompt("a.exe.txt", internetZone) &&
    !MarkOfWeb.NeedsPrompt("noext", internetZone));
Check("zone stream is that one file only",
    MarkOfWeb.ZoneStreamPath(@"C:\example\a.exe") == @"C:\example\a.exe:Zone.Identifier");

var hist = FilerCore.PushHistory(new[] { "/a", "/b", "/a" }, "/b", limit: 2);
Check("history dedupe and limit", hist.SequenceEqual(new[] { "/b", "/a" }));

// --- 関連付けの優先順位（ここが曖昧だとファイラーとして使えない） ---
// 合成設定だけ。個別指定がある拡張子と、* の内蔵表示／エディタがある形。
var assocCfg = new FilerConfig
{
    Assocs = new[]
    {
        new AssocDef("webm", "Enter", @"C:\example\player.exe"),
        new AssocDef("jpg,png", "Enter", @"C:\example\image.exe"),
        new AssocDef("zip", "V", @"C:\example\archive.exe"),
        new AssocDef("*", "Enter", "@view"),
        new AssocDef("*", "V", "@view"),
        new AssocDef("*", "E", @"C:\example\editor.exe"),
        new AssocDef("*", "ShiftEnter", @"C:\example\editor.exe"),
    },
};
Check("specific and fallback are told apart",
    assocCfg.FindSpecificAssoc("a.webm", "Enter")?.Command == @"C:\example\player.exe" &&
    assocCfg.FindSpecificAssoc("a.ts", "Enter") is null &&
    assocCfg.FindFallbackAssoc("Enter")?.Command == "@view" &&
    assocCfg.FindSpecificAssoc("noext", "Enter") is null);
Check("enter: no specific + star + windows association -> windows (ts case)",
    assocCfg.DecideOpen("movie.ts", "Enter", windowsHasAssociation: true).Route == OpenRoute.Windows &&
    assocCfg.DecideOpen("movie.TS", "Enter", windowsHasAssociation: true).Route == OpenRoute.Windows);
Check("enter: specific wins over windows (webm/image case)",
    assocCfg.DecideOpen("a.webm", "Enter", true) is
        { Route: OpenRoute.SpecificAssoc, Assoc.Command: @"C:\example\player.exe" } &&
    assocCfg.DecideOpen("a.PNG", "Enter", true) is
        { Route: OpenRoute.SpecificAssoc, Assoc.Command: @"C:\example\image.exe" });
Check("enter: no windows association -> star view, not a dead end",
    assocCfg.DecideOpen("a.unknownext", "Enter", windowsHasAssociation: false) is
        { Route: OpenRoute.FallbackAssoc, Assoc.Command: "@view" } &&
    new FilerConfig().DecideOpen("a.unknownext", "Enter", false).Route == OpenRoute.BuiltInView &&
    new FilerConfig().DecideOpen("a.ts", "Enter", true).Route == OpenRoute.Windows);
Check("v: specific, else star view; never windows",
    assocCfg.DecideOpen("a.zip", "V", true) is
        { Route: OpenRoute.SpecificAssoc, Assoc.Command: @"C:\example\archive.exe" } &&
    assocCfg.DecideOpen("movie.ts", "V", true) is
        { Route: OpenRoute.FallbackAssoc, Assoc.Command: "@view" } &&
    new FilerConfig().DecideOpen("a.txt", "V", true).Route == OpenRoute.BuiltInView);
Check("e and shift+enter stay on the editor",
    assocCfg.DecideOpen("movie.ts", "E", true) is
        { Route: OpenRoute.FallbackAssoc, Assoc.Command: @"C:\example\editor.exe" } &&
    assocCfg.DecideOpen("movie.ts", "ShiftEnter", true) is
        { Route: OpenRoute.FallbackAssoc, Assoc.Command: @"C:\example\editor.exe" } &&
    new FilerConfig().DecideOpen("a.txt", "E", true).Route == OpenRoute.Editor &&
    new FilerConfig { Assocs = new[] { new AssocDef("*", "E", "@view") } }
        .DecideOpen("a.txt", "E", true).Route == OpenRoute.Editor);

// --- カーソルのループ ---
Check("cursor wraps top to bottom and bottom to top",
    FilerCore.WrapCursor(0, 5, -1) == 4 &&
    FilerCore.WrapCursor(4, 5, 1) == 0 &&
    FilerCore.WrapCursor(2, 5, 1) == 3 &&
    FilerCore.WrapCursor(2, 5, -1) == 1);
Check("cursor wrap: empty, single, stale index",
    FilerCore.WrapCursor(0, 0, 1) == -1 &&
    FilerCore.WrapCursor(-1, 0, -1) == -1 &&
    FilerCore.WrapCursor(0, 1, 1) == 0 &&
    FilerCore.WrapCursor(0, 1, -1) == 0 &&
    FilerCore.WrapCursor(99, 5, 1) == 0 &&
    FilerCore.WrapCursor(-1, 5, -1) == 4);
Check("space mark at the bottom wraps to the top (one-line move)",
    FilerCore.WrapCursor(4, 5, 1) == 0);
Check("page move stops at the ends, never wraps",
    FilerCore.ClampCursor(3, 10, 20) == 9 &&
    FilerCore.ClampCursor(3, 10, -20) == 0 &&
    FilerCore.ClampCursor(9, 10, 5) == 9 &&
    FilerCore.ClampCursor(0, 0, 5) == -1 &&
    FilerCore.ClampCursor(0, 1, 5) == 0);

// --- 窓の場所（解析と画面内への収め直し。実窓はWindows実機のみ） ---
var savedWin = new SavedWindowPlacement(new WindowRect(-1200, 80, 1100, 760), true);
Check("window state roundtrip, maximized keeps normal bounds",
    WindowPlacement.Parse(WindowPlacement.Format(savedWin)) == savedWin);
Check("broken window state is just no state",
    WindowPlacement.Parse(null) is null &&
    WindowPlacement.Parse("") is null &&
    WindowPlacement.Parse("x=abc\ny=1\nwidth=800\nheight=600") is null &&
    WindowPlacement.Parse("x=1\ny=2\nwidth=0\nheight=600") is null &&
    WindowPlacement.Parse("x=1\ny=2\nwidth=800") is null &&
    WindowPlacement.Parse("garbage\n===\nx=1\ny=2\nwidth=800\nheight=600\nunknown=9")
        == new SavedWindowPlacement(new WindowRect(1, 2, 800, 600), false));
var primary = new WindowRect(0, 0, 1920, 1040);
var leftMonitor = new WindowRect(-1920, 0, 1920, 1040);
Check("window on screen is left exactly where it was",
    WindowPlacement.FitToWorkAreas(new WindowRect(100, 50, 1100, 760),
        new[] { primary }) == new WindowRect(100, 50, 1100, 760) &&
    WindowPlacement.FitToWorkAreas(new WindowRect(-1500, 50, 1100, 760),
        new[] { primary, leftMonitor }) == new WindowRect(-1500, 50, 1100, 760) &&
    // わざと少し画面外へ出した窓も、見えている間は寄せ直さない
    WindowPlacement.FitToWorkAreas(new WindowRect(1800, 50, 800, 600),
        new[] { primary }) == new WindowRect(1800, 50, 800, 600));
Check("window left on a removed monitor comes back into view",
    WindowPlacement.FitToWorkAreas(new WindowRect(-1500, 50, 1100, 760),
        new[] { primary }) == new WindowRect(0, 50, 1100, 760) &&
    WindowPlacement.FitToWorkAreas(new WindowRect(5000, 4000, 1100, 760),
        new[] { primary }) == new WindowRect(820, 280, 1100, 760) &&
    // 細い切れ端だけ見えているものも、見える場所とは言わない
    WindowPlacement.FitToWorkAreas(new WindowRect(1900, 50, 800, 600),
        new[] { primary }) == new WindowRect(1120, 50, 800, 600));
Check("window size is kept sane against the work area",
    WindowPlacement.FitToWorkAreas(new WindowRect(0, 0, 9000, 9000),
        new[] { primary }) == new WindowRect(0, 0, 1920, 1040) &&
    WindowPlacement.FitToWorkAreas(new WindowRect(-5000, -5000, 10000, 10000),
        new[] { primary }) == new WindowRect(0, 0, 1920, 1040) &&
    WindowPlacement.FitToWorkAreas(new WindowRect(100, 100, 10, 10),
        new[] { primary }) == new WindowRect(100, 100,
            WindowPlacement.MinWidth, WindowPlacement.MinHeight) &&
    WindowPlacement.FitToWorkAreas(new WindowRect(7, 8, 900, 700),
        Array.Empty<WindowRect>()) == new WindowRect(7, 8, 900, 700));

// --- H／Y／Fの入力履歴（合成データだけ） ---
var histDir = Path.Combine(Path.GetTempPath(), "remujp-hist-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(histDir);
try
{
    // 種類ごとに別ファイルで、混ざらない
    InputHistory.Save(histDir, InputHistoryKind.Folder, new[] { "/example/b", "/example/a" });
    InputHistory.Save(histDir, InputHistoryKind.Wildcard, new[] { "*.txt" });
    InputHistory.Save(histDir, InputHistoryKind.Search, new[] { "見本" });
    Check("h/y/f histories are separate files",
        new[]
        {
            InputHistory.FileName(InputHistoryKind.Folder),
            InputHistory.FileName(InputHistoryKind.Wildcard),
            InputHistory.FileName(InputHistoryKind.Search),
        }.Distinct().Count() == 3 &&
        InputHistory.Load(histDir, InputHistoryKind.Folder)
            .SequenceEqual(new[] { "/example/b", "/example/a" }) &&
        InputHistory.Load(histDir, InputHistoryKind.Wildcard)
            .SequenceEqual(new[] { "*.txt" }) &&
        InputHistory.Load(histDir, InputHistoryKind.Search)
            .SequenceEqual(new[] { "見本" }));

    // 実行した入力が新しい順に残り、次回読み直しても同じ
    var wild = InputHistory.Load(histDir, InputHistoryKind.Wildcard);
    wild = InputHistory.Record(wild, "*.mp3");
    wild = InputHistory.Record(wild, "*見本*.*");
    InputHistory.Save(histDir, InputHistoryKind.Wildcard, wild);
    Check("history save and reload, newest first, japanese kept",
        InputHistory.Load(histDir, InputHistoryKind.Wildcard)
            .SequenceEqual(new[] { "*見本*.*", "*.mp3", "*.txt" }) &&
        // ワイルドカードを書いてもフォルダ履歴は変わらない
        InputHistory.Load(histDir, InputHistoryKind.Folder)
            .SequenceEqual(new[] { "/example/b", "/example/a" }));

    // 壊れた保存: 不正なバイト列、NUL、空行、重複が混じっても落ちない
    File.WriteAllBytes(InputHistory.PathFor(histDir, InputHistoryKind.Search),
        new byte[] { 0xFF, 0xFE, 0x00, (byte)'\n' }
            .Concat(System.Text.Encoding.UTF8.GetBytes("abc\0\n\n   \nABC\ndef\nabc\n"))
            .ToArray());
    var broken = InputHistory.Load(histDir, InputHistoryKind.Search);
    Check("broken history keeps usable lines only",
        broken.Contains("abc") && broken.Contains("def") &&
        broken.Count(x => string.Equals(x, "abc", StringComparison.OrdinalIgnoreCase)) == 1 &&
        broken.All(x => !x.Contains('\0') && !string.IsNullOrWhiteSpace(x)));

    // 無い、ファイルの場所がフォルダ、書けない場所でも止まらない
    var oddDir = Path.Combine(histDir, "odd");
    Directory.CreateDirectory(ConfigFiles.PathFor(oddDir, InputHistory.FileName(InputHistoryKind.Search)));
    var fileAsDir = Path.Combine(histDir, "not-a-folder");
    File.WriteAllText(fileAsDir, "x");
    Check("missing or unwritable history does not stop anything",
        InputHistory.Load(Path.Combine(histDir, "none"), InputHistoryKind.Folder).Count == 0 &&
        InputHistory.Load(oddDir, InputHistoryKind.Search).Count == 0 &&
        !InputHistory.Save(oddDir, InputHistoryKind.Search, new[] { "abc" }) &&
        !InputHistory.Save(fileAsDir, InputHistoryKind.Wildcard, new[] { "*.txt" }) &&
        InputHistory.Load(fileAsDir, InputHistoryKind.Wildcard).Count == 0);
}
finally { try { Directory.Delete(histDir, recursive: true); } catch { } }

Check("history duplicate moves to front and limit holds",
    InputHistory.Record(new[] { "c", "b", "a" }, "a").SequenceEqual(new[] { "a", "c", "b" }) &&
    InputHistory.Record(new[] { "*.TXT", "*.mp3" }, "*.txt")
        .SequenceEqual(new[] { "*.txt", "*.mp3" }) &&
    InputHistory.Record(new[] { "c", "b", "a" }, "d", limit: 3)
        .SequenceEqual(new[] { "d", "c", "b" }) &&
    InputHistory.Parse(string.Join("\n", Enumerable.Range(0, 500).Select(i => "x" + i))).Count
        == InputHistory.Limit);
Check("empty input is not recorded",
    InputHistory.Record(new[] { "a" }, "").SequenceEqual(new[] { "a" }) &&
    InputHistory.Record(new[] { "a" }, "   ").SequenceEqual(new[] { "a" }) &&
    InputHistory.Record(new[] { "a" }, null).SequenceEqual(new[] { "a" }) &&
    InputHistory.Parse(null).Count == 0 && InputHistory.Parse("").Count == 0 &&
    // 検索語の前後の空白は意味があることがあるので落とさない
    InputHistory.Parse(InputHistory.Format(new[] { " 見本 " }))
        .SequenceEqual(new[] { " 見本 " }));

// 入力欄と履歴の間の上下（画面そのものはWindows実機のみ）
var hc = new HistoryCursor(new[] { "newest", "older", "oldest" }, "typed");
Check("history cursor: down into history, up back to typed text",
    hc.Move(1, "typed") == "newest" && hc.Index == 0 &&
    hc.Move(1, "newest") == "older" &&
    hc.Move(1, "older") == "oldest" &&
    hc.Move(1, "oldest") == "oldest" &&          // 一番古い所で止まる
    hc.Move(-1, "oldest") == "older" &&
    hc.Move(-1, "older") == "newest" &&
    hc.Move(-1, "newest") == "typed" && hc.Index == -1 &&
    hc.Move(-1, "typed") == "typed");
var hc2 = new HistoryCursor(
    Enumerable.Range(0, 30).Select(i => "h" + i).ToArray(), "");
Check("history cursor: page, empty, edited recall is not lost",
    hc2.Move(10, "") == "h9" && hc2.Move(10, "h9") == "h19" &&
    hc2.Move(10, "h19") == "h29" && hc2.Move(-10, "h29") == "h19" &&
    new HistoryCursor(Array.Empty<string>(), "x").Move(1, "x") == "x" &&
    new HistoryCursor(Array.Empty<string>(), "").Move(-1, "") == "");
var hc3 = new HistoryCursor(new[] { "newest", "older" }, "");
hc3.Move(1, "");
hc3.Edited("newest-edited");
Check("history cursor: rewriting a recalled entry keeps the rewrite",
    hc3.Index == -1 && hc3.Move(1, "newest-edited") == "newest" &&
    hc3.Move(-1, "newest") == "newest-edited" &&
    hc3.Select(1, "newest-edited") == "older" &&
    hc3.Select(99, "older") == "older");

// --- 親の行 <..>（合成データだけ） ---
Check("parent of child, root has none",
    FilerCore.ParentOf(@"C:\example\sub") == @"C:\example" &&
    FilerCore.ParentOf(@"C:\example") == @"C:\" &&
    FilerCore.ParentOf(@"C:\") is null &&
    FilerCore.ParentOf(@"\\server\share\dir") == @"\\server\share" &&
    FilerCore.ParentOf(@"\\server\share") is null &&
    FilerCore.ParentOf("/a/b") == "/a" && FilerCore.ParentOf("/a") == "/" &&
    FilerCore.ParentOf("/") is null && FilerCore.ParentOf("") is null &&
    FilerCore.ParentOf(@"C:\example\sub\") == @"C:\example");

var childSnap = new FolderSnapshot("/example/sub",
    new[] { E("b.txt", day: 9), E("a.mp3", day: 1), E("dir", dir: true, day: 5) },
    null, null, DateTime.Now, "/example");
var pd = FilerCore.BuildDisplay(childSnap, new ViewOptions(), null, -1, null);
Check("parent row on top, enter target is the parent, file name is ..",
    pd.Items[0].IsParent && pd.Items[0].Name == ".." &&
    pd.Items[0].FullPath == "/example" && pd.Items[0].IsDirectory &&
    pd.Cursor == 0); // 入った直後は点点
Check("parent row stays on top in any sort, not counted",
    FilerCore.BuildDisplay(childSnap,
        new ViewOptions(Sort: SortKind.Date, Descending: true), null, 0, null)
        .Items[0].IsParent &&
    FilerCore.BuildDisplay(childSnap,
        new ViewOptions(Sort: SortKind.Size, Descending: true), null, 0, null)
        .Items[0].IsParent &&
    pd.RealCount == 3 && pd.Items.Count == 4);
var filtered = FilerCore.BuildDisplay(childSnap, new ViewOptions(Wildcard: "*.zip"),
    "/x/b.txt", 2, new[] { "/x/b.txt" });
Check("wildcard no matching file: parent and folder remain, no crash",
    filtered.Items.Count == 2 && filtered.Items[0].IsParent &&
    filtered.Items[1].Name == "dir" && filtered.RealCount == 1 &&
    filtered.Cursor == 1 && filtered.Marks.Contains("/x/b.txt"));
Check("root has no parent row, empty child has only the parent",
    FilerCore.BuildDisplay(Snap(E("a.txt")), new ViewOptions(), null, -1, null)
        .Items.All(x => !x.IsParent) &&
    FilerCore.BuildDisplay(
        new FolderSnapshot("/example/sub", Array.Empty<FileEntry>(), null, null,
            DateTime.Now, "/example"),
        new ViewOptions(), null, -1, null) is { Cursor: 0, RealCount: 0 });
Check("cursor restore can land on the parent row",
    FilerCore.BuildDisplay(childSnap, new ViewOptions(), "/example", 3, null).Cursor == 0);
Check("parent row is never an operation target",
    FilerCore.SelectedItems(pd with { Cursor = 0 }).Count == 0 &&
    FilerCore.SelectedItems(pd with
    {
        Cursor = 0,
        Marks = new HashSet<string> { "/example", "/x/b.txt" },
    }).Select(x => x.Name).SequenceEqual(new[] { "b.txt" }) &&
    FilerCore.SelectedItems(pd with { Cursor = 1 }).Count == 1);
Check("icon key is folder or extension only",
    FilerCore.IconKey(FilerCore.ParentEntry("/example")) == "<dir>" &&
    FilerCore.IconKey(E("dir", dir: true)) == "<dir>" &&
    FilerCore.IconKey(E("a.TS")) == ".ts" &&
    FilerCore.IconKey(E("b.ts")) == ".ts" &&
    FilerCore.IconKey(E("noext")) == "<file>");
Check("own icon only for programs and shortcuts",
    FilerCore.HasOwnIcon(E("a.exe")) && FilerCore.HasOwnIcon(E("a.EXE")) &&
    FilerCore.HasOwnIcon(E("a.com")) && FilerCore.HasOwnIcon(E("a.scr")) &&
    FilerCore.HasOwnIcon(E("a.lnk")) &&
    !FilerCore.HasOwnIcon(E("a.bat")) && !FilerCore.HasOwnIcon(E("a.txt")) &&
    !FilerCore.HasOwnIcon(E("dir.exe", dir: true)) &&
    !FilerCore.HasOwnIcon(FilerCore.ParentEntry("/example")));

// --- 親へ戻ったら出てきたフォルダへカーソル（合成データだけ） ---
FileEntry W(string name, bool dir = false, long size = 1, int day = 1,
    FileAttributes attrs = FileAttributes.Normal) =>
    new(name, @"C:\example\" + name, dir, size, new DateTime(2026, 1, day),
        dir ? attrs | FileAttributes.Directory : attrs);
var parentItems = new[]
{
    W("zulu.a", dir: true, size: 20, day: 9),
    W("note.txt", size: 99, day: 7),
    W("Sub", dir: true, size: 10, day: 5),
    W("alpha.z", dir: true, size: 30, day: 1),
};
var parentSnap = new FolderSnapshot(@"C:\example", parentItems, null, null,
    DateTime.Now, @"C:\");
// 大文字小文字、末尾の区切り、区切りの向きが全部違う今の場所。
var moveBack = FilerCore.ParentMoveFrom("c:/EXAMPLE/sub/")!;
var moveEnter = FilerCore.ParentMoveFromRow(
    FilerCore.ParentEntry(@"C:\example"), "c:/EXAMPLE/sub/")!;
Check("backspace and parent row enter are the same parent move",
    moveBack == moveEnter &&
    FilerCore.SamePath(moveBack.ParentPath, @"C:\example") &&
    FilerCore.ParentMoveFromRow(W("Sub", dir: true), @"C:\example\Sub") is null);
var backDisplay = FilerCore.BuildDisplay(parentSnap, new ViewOptions(),
    moveBack.ChildPath, -1, null);
Check("parent move selects the folder just left, not the first item",
    backDisplay.Current?.Name == "Sub" && backDisplay.Cursor == 2 &&
    FilerCore.BuildDisplay(parentSnap, new ViewOptions(),
        moveEnter.ChildPath, -1, null).Current?.Name == "Sub");
Check("parent move selection survives every sort and direction",
    new[] { SortKind.Name, SortKind.Date, SortKind.Size, SortKind.Extension }
        .All(kind => new[] { false, true }.All(desc =>
            FilerCore.BuildDisplay(parentSnap,
                new ViewOptions(Sort: kind, Descending: desc),
                moveBack.ChildPath, -1, null).Current?.Name == "Sub")));
Check("folder just left is gone: dot-dot row, no crash",
    FilerCore.BuildDisplay(
        parentSnap with { Items = parentItems.Where(x => x.Name != "Sub").ToArray() },
        new ViewOptions(), moveBack.ChildPath, -1, null)
        is { Cursor: 0, Current: { IsParent: true } });
var hiddenSnap = parentSnap with
{
    Items = parentItems.Select(x => x.Name == "Sub"
        ? x with { Attributes = x.Attributes | FileAttributes.Hidden }
        : x).ToArray(),
};
Check("folder just left hidden by toggle or search; wildcard keeps it",
    FilerCore.BuildDisplay(hiddenSnap, new ViewOptions(ShowHidden: false),
        moveBack.ChildPath, -1, null).Current is { IsParent: true } &&
    FilerCore.BuildDisplay(parentSnap, new ViewOptions(Wildcard: "*.txt"),
        moveBack.ChildPath, -1, null).Current?.Name == "Sub" &&
    FilerCore.BuildDisplay(parentSnap, new ViewOptions(Search: "zulu"),
        moveBack.ChildPath, -1, null).Current is { IsParent: true });
Check("empty parent listing: parent row; empty root: no cursor",
    FilerCore.BuildDisplay(parentSnap with { Items = Array.Empty<FileEntry>() },
        new ViewOptions(), moveBack.ChildPath, -1, null) is
        { Cursor: 0, Current: { IsParent: true } } &&
    FilerCore.BuildDisplay(
        new FolderSnapshot(@"C:\", Array.Empty<FileEntry>(), null, null, DateTime.Now),
        new ViewOptions(), @"C:\example", -1, null).Cursor == -1);
Check("root and unc share have no parent move",
    FilerCore.ParentMoveFrom(@"C:\") is null &&
    FilerCore.ParentMoveFrom(@"\\server\share\") is null &&
    FilerCore.ParentMoveFromRow(FilerCore.ParentEntry(@"C:\"), @"C:\") is null);
var toRoot = FilerCore.ParentMoveFrom(@"C:\EXAMPLE\")!;
var rootSnap = new FolderSnapshot(@"C:\", new[]
{
    new FileEntry("example", @"C:\example", true, 0, new DateTime(2026, 1, 5),
        FileAttributes.Directory),
    new FileEntry("aaa", @"C:\aaa", true, 0, new DateTime(2026, 1, 1),
        FileAttributes.Directory),
}, null, null, DateTime.Now);
Check("moving up to the root selects the folder just left",
    toRoot.ParentPath == @"C:\" &&
    FilerCore.BuildDisplay(rootSnap, new ViewOptions(), toRoot.ChildPath, -1, null)
        is { Cursor: 1, Current: { Name: "example" } });

// 一度だけの指定。画面側は現在の世代の結果でだけ取り出す。
var pending = new PendingSelection();
var selectionGate = new GenerationGate();
var staleGeneration = selectionGate.Next();
var currentGeneration = selectionGate.Next();
pending.Set(@"C:\example", @"C:\example\Sub");
var staleTake = selectionGate.IsCurrent(staleGeneration) ? pending.Take(@"C:\example") : null;
var otherTake = pending.Take(@"C:\other");
var currentTake = selectionGate.IsCurrent(currentGeneration) ? pending.Take(@"c:\EXAMPLE\") : null;
Check("stale or other-folder reload neither steals nor loses the selection",
    staleTake is null && otherTake is null && currentTake == @"C:\example\Sub" &&
    pending.Take(@"C:\example") is null); // 適用は一度だけ。後の更新は今のカーソルから
pending.Set(@"C:\example", @"C:\example\Sub");
pending.Set(@"C:\other", null); // 別の場所への普通の移動
Check("a later ordinary move drops the pending selection",
    pending.Take(@"C:\example") is null && pending.Take(@"C:\other") is null);

// --- 数字キーのドライブ移動 ---
Check("plain digits 1-9 are drive roots A-I",
    Enumerable.Range(1, 9).Select(n => DriveKeys.RootForDigit(n)).SequenceEqual(
        new[] { @"A:\", @"B:\", @"C:\", @"D:\", @"E:\", @"F:\", @"G:\", @"H:\", @"I:\" }));
Check("0 and out-of-range digits have no invented drive",
    DriveKeys.RootForDigit(0) is null && DriveKeys.RootForDigit(10) is null &&
    DriveKeys.RootForDigit(-1) is null);
Check("modified digits are never hijacked from numbered jumps",
    Enumerable.Range(1, 9).All(n =>
        DriveKeys.RootForDigit(n, ctrl: true) is null &&
        DriveKeys.RootForDigit(n, shift: true) is null &&
        DriveKeys.RootForDigit(n, alt: true) is null &&
        DriveKeys.RootForDigit(n, ctrl: true, shift: true) is null));
var logicalDrives = new[] { @"c:\", "D:", @"\\server\share", "", @"9:\" };
Check("listed drive letters match in any notation",
    DriveKeys.IsListed(@"C:\", logicalDrives) &&
    DriveKeys.IsListed(@"D:\", logicalDrives));
Check("unavailable drive is not listed, empty or missing list is safe",
    !DriveKeys.IsListed(DriveKeys.RootForDigit(5)!, logicalDrives) &&
    !DriveKeys.IsListed(@"C:\", Array.Empty<string>()) &&
    !DriveKeys.IsListed(@"C:\", null));

// --- コピー・移動・削除の安全策（実フォルダ、合成データだけ） ---
var opTmp = Path.Combine(Path.GetTempPath(), "remujp-ops-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(opTmp);
string Dir(string name)
{
    var d = Path.Combine(opTmp, name);
    Directory.CreateDirectory(d);
    return d;
}
FileEntry Real(string path) => FilerCore.TryReadEntry(path)!;
bool NoPart(string dir) =>
    !Directory.GetFileSystemEntries(dir).Any(x => x.Contains(".remujp-"));
try
{
    var src = Dir("src");
    var dst = Dir("dst");
    var stamp = new DateTime(2020, 1, 2, 3, 4, 6, DateTimeKind.Utc);
    var a = Path.Combine(src, "a.txt");
    File.WriteAllText(a, "hello");
    File.SetLastWriteTimeUtc(a, stamp);
    var r = FileTransfer.CopyOrMove(new[] { Real(a) }, dst, move: false);
    Check("copy: content, time, source kept, no partial left",
        r.Done == 1 && File.ReadAllText(Path.Combine(dst, "a.txt")) == "hello" &&
        File.GetLastWriteTimeUtc(Path.Combine(dst, "a.txt")) == stamp &&
        File.Exists(a) && NoPart(dst));

    File.WriteAllText(a, "changed");
    r = FileTransfer.CopyOrMove(new[] { Real(a) }, dst, move: false);
    Check("existing destination is never overwritten",
        r.Done == 0 && r.Problems.Count == 1 &&
        File.ReadAllText(Path.Combine(dst, "a.txt")) == "hello" && NoPart(dst));

    var stages = new List<string>();
    var b = Path.Combine(src, "b.txt");
    File.WriteAllText(b, "b");
    r = FileTransfer.CopyOrMove(new[] { Real(b) }, dst, move: true,
        hooks: new FileOpHooks { Stage = (s, _) => stages.Add(s) });
    Check("same drive move is a rename",
        r.Done == 1 && stages.SequenceEqual(new[] { "renamed" }) &&
        !File.Exists(b) && File.Exists(Path.Combine(dst, "b.txt")));

    // 別ドライブ相当: 写す、照合、名前を確定、その後で元を消す
    stages.Clear();
    var sourceAliveAtCommit = false;
    var c = Path.Combine(src, "c.bin");
    File.WriteAllBytes(c, new byte[700_000]);
    r = FileTransfer.CopyOrMove(new[] { Real(c) }, dst, move: true,
        hooks: new FileOpHooks
        {
            ForceCopyPath = true,
            Stage = (s, _) =>
            {
                stages.Add(s);
                if (s == "committed") sourceAliveAtCommit = File.Exists(c);
            },
        });
    Check("cross drive move order: copy, commit, then remove source",
        r.Done == 1 &&
        stages.SequenceEqual(new[] { "copied", "committed", "source-removed" }) &&
        sourceAliveAtCommit && !File.Exists(c) &&
        new FileInfo(Path.Combine(dst, "c.bin")).Length == 700_000 && NoPart(dst));

    var d1 = Path.Combine(src, "d.bin");
    File.WriteAllBytes(d1, new byte[700_000]);
    var diskFull = new FileOpHooks
    {
        ForceCopyPath = true,
        FailWrite = (_, written) => written > 0 ? new IOException("disk full") : null,
    };
    r = FileTransfer.CopyOrMove(new[] { Real(d1) }, dst, move: true, hooks: diskFull);
    Check("write failure during move: source intact, no destination, no partial",
        r.Done == 0 && r.Problems.Count == 1 &&
        new FileInfo(d1).Length == 700_000 &&
        !File.Exists(Path.Combine(dst, "d.bin")) && NoPart(dst));

    using var cts = new CancellationTokenSource();
    r = FileTransfer.CopyOrMove(new[] { Real(d1) }, dst, move: false,
        token: cts.Token,
        hooks: new FileOpHooks
        {
            FailWrite = (_, written) => { if (written > 0) cts.Cancel(); return null; },
        });
    Check("cancel during copy: source intact, no destination, no partial",
        r.Cancelled && r.Done == 0 && new FileInfo(d1).Length == 700_000 &&
        !File.Exists(Path.Combine(dst, "d.bin")) && NoPart(dst));

    // 写している間に元が変わったら、古い写しを完成品にしない
    var e1 = Path.Combine(src, "e.bin");
    File.WriteAllBytes(e1, new byte[700_000]);
    var grew = false;
    r = FileTransfer.CopyOrMove(new[] { Real(e1) }, dst, move: true,
        hooks: new FileOpHooks
        {
            ForceCopyPath = true,
            FailWrite = (_, _) =>
            {
                if (!grew) { grew = true; File.AppendAllText(e1, "more"); }
                return null;
            },
        });
    Check("source changes during copy: not committed, source kept",
        r.Done == 0 && File.Exists(e1) &&
        !File.Exists(Path.Combine(dst, "e.bin")) && NoPart(dst));

    var tree = Dir("src/tree");
    Directory.CreateDirectory(Path.Combine(tree, "sub", "empty"));
    File.WriteAllText(Path.Combine(tree, "one.txt"), "1");
    File.WriteAllText(Path.Combine(tree, "sub", "two.txt"), "2");
    r = FileTransfer.CopyOrMove(new[] { Real(tree) }, dst, move: false);
    Check("folder copy keeps nesting and empty folders",
        r.Done == 1 &&
        File.ReadAllText(Path.Combine(dst, "tree", "sub", "two.txt")) == "2" &&
        Directory.Exists(Path.Combine(dst, "tree", "sub", "empty")) && NoPart(dst));

    var tree2 = Dir("src/tree2");
    File.WriteAllText(Path.Combine(tree2, "good.txt"), "g");
    File.WriteAllBytes(Path.Combine(tree2, "bad.bin"), new byte[700_000]);
    r = FileTransfer.CopyOrMove(new[] { Real(tree2) }, dst, move: true,
        hooks: new FileOpHooks
        {
            ForceCopyPath = true,
            FailWrite = (name, written) =>
                name.Contains("bad") && written > 0 ? new IOException("disk full") : null,
        });
    Check("folder partly failed: not a success, source whole, no destination",
        r.Done == 0 && r.Problems.Count == 1 &&
        File.Exists(Path.Combine(tree2, "good.txt")) &&
        File.Exists(Path.Combine(tree2, "bad.bin")) &&
        !Directory.Exists(Path.Combine(dst, "tree2")) && NoPart(dst));

    // 移動の最中に元へ増えたものは、写していないので消さない
    var tree3 = Dir("src/tree3");
    File.WriteAllText(Path.Combine(tree3, "one.txt"), "1");
    r = FileTransfer.CopyOrMove(new[] { Real(tree3) }, dst, move: true,
        hooks: new FileOpHooks
        {
            ForceCopyPath = true,
            Stage = (s, _) =>
            {
                if (s == "committed")
                    File.WriteAllText(Path.Combine(tree3, "new.txt"), "n");
            },
        });
    Check("file added to source during move is left and reported",
        r.Done == 0 && r.Problems.Count == 1 &&
        File.Exists(Path.Combine(dst, "tree3", "one.txt")) &&
        File.Exists(Path.Combine(tree3, "new.txt")) &&
        !File.Exists(Path.Combine(tree3, "one.txt")));

    r = FileTransfer.CopyOrMove(new[] { Real(tree) }, Path.Combine(tree, "sub"),
        move: false);
    Check("copy into its own subtree is refused", r.Done == 0 && r.Problems.Count == 1);
    r = FileTransfer.CopyOrMove(new[] { FilerCore.ParentEntry(src) }, dst, move: false);
    Check("parent row refused by the engine too", r.Done == 0 && r.Problems.Count == 1);

    var ro = Path.Combine(src, "ro.txt");
    File.WriteAllText(ro, "r");
    File.SetAttributes(ro, FileAttributes.ReadOnly);
    r = FileTransfer.CopyOrMove(new[] { Real(ro) }, dst, move: true,
        hooks: new FileOpHooks { ForceCopyPath = true });
    Check("read-only file can move, attribute kept",
        r.Done == 1 && !File.Exists(ro) &&
        (File.GetAttributes(Path.Combine(dst, "ro.txt")) & FileAttributes.ReadOnly) != 0);

    Check("progress words show what, how much, and how to stop",
        FileTransfer.FormatProgress("コピー",
            new OperationProgress(2, 5, "x.bin", "x.bin",
                5 * 1024 * 1024, 10 * 1024 * 1024, 1, 1, false))
            is var words &&
        words.Contains("2/5") && words.Contains("50%") && words.Contains("Esc"));

    // リンクはたどらない（作れない環境では飛ばす）
    var target = Dir("target");
    File.WriteAllText(Path.Combine(target, "keep.txt"), "k");
    var linkMade = false;
    try
    {
        Directory.CreateSymbolicLink(Path.Combine(src, "linkdir"), target);
        File.CreateSymbolicLink(Path.Combine(src, "link.txt"),
            Path.Combine(target, "keep.txt"));
        linkMade = true;
    }
    catch { Console.WriteLine("SKIP symlink tests (cannot create links here)"); }
    if (linkMade)
    {
        r = FileTransfer.CopyOrMove(new[] { Real(Path.Combine(src, "link.txt")) },
            dst, move: false);
        var withLink = Dir("src/withlink");
        File.WriteAllText(Path.Combine(withLink, "one.txt"), "1");
        Directory.CreateSymbolicLink(Path.Combine(withLink, "inside"), target);
        var r2 = FileTransfer.CopyOrMove(new[] { Real(withLink) }, dst, move: true,
            hooks: new FileOpHooks { ForceCopyPath = true });
        Check("links are not followed by copy or cross drive move",
            r.Done == 0 && r2.Done == 0 &&
            File.Exists(Path.Combine(target, "keep.txt")) &&
            File.Exists(Path.Combine(withLink, "one.txt")) &&
            !Directory.Exists(Path.Combine(dst, "withlink")));

        var del = Deletion.DeletePermanently(
            new[] { Real(Path.Combine(src, "linkdir")) });
        Check("deleting a folder link removes the link, never the target",
            del.Done == 1 && !Directory.Exists(Path.Combine(src, "linkdir")) &&
            File.ReadAllText(Path.Combine(target, "keep.txt")) == "k");
    }

    // --- 削除確認の一文字と完全削除 ---
    Check("delete keys: y permanent, r recycle, n and esc cancel",
        Deletion.FromKey('Y') == DeleteChoice.Permanent &&
        Deletion.FromKey('y') == DeleteChoice.Permanent &&
        Deletion.FromKey('R') == DeleteChoice.RecycleBin &&
        Deletion.FromKey('r') == DeleteChoice.RecycleBin &&
        Deletion.FromKey('N') == DeleteChoice.Cancel &&
        Deletion.FromKey('\x1b') == DeleteChoice.Cancel &&
        Deletion.FromKey('x') == DeleteChoice.None &&
        Deletion.FromKey('\r') == DeleteChoice.None);

    var gone = Dir("src/gone");
    Directory.CreateDirectory(Path.Combine(gone, "sub"));
    File.WriteAllText(Path.Combine(gone, "sub", "x.txt"), "x");
    var roDel = Path.Combine(src, "ro-del.txt");
    File.WriteAllText(roDel, "r");
    File.SetAttributes(roDel, FileAttributes.ReadOnly);
    var dr = Deletion.DeletePermanently(new[] { Real(gone), Real(roDel) });
    Check("permanent delete: folder tree and read-only file",
        dr.Done == 2 && !Directory.Exists(gone) && !File.Exists(roDel));

    var partly = Dir("src/partly");
    File.WriteAllText(Path.Combine(partly, "good.txt"), "g");
    File.WriteAllText(Path.Combine(partly, "bad.txt"), "b");
    dr = Deletion.DeletePermanently(new[] { Real(partly) },
        hooks: new FileOpHooks { FailDelete = name => name == "bad.txt" });
    Check("permanent delete partly failed: not a success, remainder kept",
        dr.Done == 0 && dr.Problems.Count == 1 &&
        File.Exists(Path.Combine(partly, "bad.txt")) &&
        !File.Exists(Path.Combine(partly, "good.txt")));
    dr = Deletion.DeletePermanently(new[] { FilerCore.ParentEntry(src) });
    Check("parent row is never deleted",
        dr.Done == 0 && dr.Problems.Count == 1 && Directory.Exists(src));

    // 削除の進捗窓が要る材料（何件中の何件目か、今の項目の場所）が
    // 進捗に乗って届くこと。窓そのものは画面の都合でここでは開かない。
    var progA = Path.Combine(src, "prog-a.txt");
    var progB = Path.Combine(src, "prog-b.txt");
    File.WriteAllText(progA, "a");
    File.WriteAllText(progB, "b");
    var delSeen = new List<OperationProgress>();
    dr = Deletion.DeletePermanently(new[] { Real(progA), Real(progB) },
        progress: delSeen.Add);
    Check("delete progress carries item position and full path for the window",
        dr.Done == 2 && delSeen.Count >= 2 &&
        delSeen[0].ItemIndex == 1 && delSeen[0].ItemCount == 2 &&
        delSeen[0].SourcePath == progA &&
        delSeen[^1].ItemIndex == 2 && delSeen[^1].ItemCount == 2 &&
        delSeen[^1].SourcePath == progB);

    Check("delete overall percent counts finished items only",
        ProgressMath.DeletePercent(1, 5) == 0 &&
        ProgressMath.DeletePercent(3, 5) == 40 &&
        ProgressMath.DeletePercent(5, 5) == 80 &&
        ProgressMath.DeletePercent(6, 5) == 100 &&
        ProgressMath.DeletePercent(1, 1) == 0 &&
        ProgressMath.DeletePercent(1, 0) == 0);
}
finally
{
    try
    {
        foreach (var f in Directory.EnumerateFiles(opTmp, "*", SearchOption.AllDirectories))
            try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
        Directory.Delete(opTmp, recursive: true);
    }
    catch { }
}


// --- コピー・移動先（合成データだけ） ---
Check("destination enter: empty opens picker, typed path is used",
    DestinationSelection.DecideEnter("") == DestinationEnter.Picker &&
    DestinationSelection.DecideEnter("   ") == DestinationEnter.Picker &&
    DestinationSelection.DecideEnter(null) == DestinationEnter.Picker &&
    DestinationSelection.DecideEnter(@"D:\example") == DestinationEnter.Typed);

var destHistDir = Path.Combine(Path.GetTempPath(),
    "remujp-dest-hist-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(destHistDir);
try
{
    InputHistory.Save(destHistDir, InputHistoryKind.Folder, new[] { "/example/folder" });
    var destinations = InputHistory.Record(Array.Empty<string>(), "/example/one");
    destinations = InputHistory.Record(destinations, "/example/two");
    destinations = InputHistory.Record(destinations, "/EXAMPLE/ONE");
    InputHistory.Save(destHistDir, InputHistoryKind.Destination, destinations);
    Check("destination history is its own file, persistent, duplicate to front",
        InputHistory.FileName(InputHistoryKind.Destination) == "history-destination.txt" &&
        InputHistory.Load(destHistDir, InputHistoryKind.Destination)
            .SequenceEqual(new[] { "/EXAMPLE/ONE", "/example/two" }) &&
        InputHistory.Load(destHistDir, InputHistoryKind.Folder)
            .SequenceEqual(new[] { "/example/folder" }));

    File.WriteAllBytes(InputHistory.PathFor(destHistDir, InputHistoryKind.Destination),
        new byte[] { 0xFF, 0x00, (byte)'\n' }
            .Concat(System.Text.Encoding.UTF8.GetBytes("/example/ok\0\n\n/EXAMPLE/OK\n"))
            .ToArray());
    var oddDest = Path.Combine(destHistDir, "odd");
    Directory.CreateDirectory(ConfigFiles.PathFor(oddDest,
        InputHistory.FileName(InputHistoryKind.Destination)));
    Check("broken or unwritable destination history does not block",
        InputHistory.Load(destHistDir, InputHistoryKind.Destination)
            .Count(x => string.Equals(x, "/example/ok",
                StringComparison.OrdinalIgnoreCase)) == 1 &&
        InputHistory.Load(oddDest, InputHistoryKind.Destination).Count == 0 &&
        !InputHistory.Save(oddDest, InputHistoryKind.Destination,
            new[] { "/example/x" }));
}
finally { try { Directory.Delete(destHistDir, recursive: true); } catch { } }

var pickerDir = new FileEntry("sub", "/example/sub", true, 0,
    DateTime.Now, FileAttributes.Directory);
var pickerFile = new FileEntry("run.exe", "/example/run.exe", false, 1,
    DateTime.Now, FileAttributes.Normal);
Check("shift+return selects displayed folder, never cursor item",
    DestinationSelection.Selected("/example", pickerDir) == "/example" &&
    DestinationSelection.Selected("/example", pickerFile) == "/example" &&
    DestinationSelection.Selected("/example", null) == "/example");
Check("picker enter: folder and parent move, file is never executed",
    DestinationSelection.Enter(pickerDir, "/example") == new PickerMove("/example/sub") &&
    DestinationSelection.Enter(pickerFile, "/example") is null &&
    DestinationSelection.Enter(null, "/example") is null &&
    DestinationSelection.Enter(FilerCore.ParentEntry("/"), "/example")
        == new PickerMove("/", "/example"));

var pickerParentSnap = new FolderSnapshot("/example",
    new[]
    {
        new FileEntry("aaa", "/example/aaa", true, 0, DateTime.Now,
            FileAttributes.Directory),
        pickerDir,
        pickerFile,
    },
    null, null, DateTime.Now, "/");
var pickerBack = DestinationSelection.Parent("/example/sub");
var pickerDisplay = FilerCore.BuildDisplay(pickerParentSnap, new ViewOptions(),
    pickerBack?.SelectPath, -1, null);
Check("picker parent move lands cursor on folder just left",
    pickerBack == new PickerMove("/example", "/example/sub") &&
    pickerDisplay.Current?.FullPath == "/example/sub" &&
    DestinationSelection.Parent("/") is null);
Check("picker keys: almost the normal window, nested transfer and run absent",
    DestinationSelection.Letter('J') == PickerLetter.Jump &&
    DestinationSelection.Letter('l') == PickerLetter.DriveMenu &&
    DestinationSelection.Letter('H') == PickerLetter.FolderInput &&
    DriveKeys.RootForDigit(3) == @"C:\" && DriveKeys.RootForDigit(4) == @"D:\" &&
    DestinationSelection.Letter('S') == PickerLetter.Sort &&
    DestinationSelection.Letter('y') == PickerLetter.Wildcard &&
    DestinationSelection.Letter('K') == PickerLetter.NewFolder &&
    DestinationSelection.Letter('F') == PickerLetter.Search &&
    DestinationSelection.Letter('I') == PickerLetter.IncrementalSearch &&
    DestinationSelection.Letter('D') == PickerLetter.Delete &&
    DestinationSelection.Letter('N') == PickerLetter.Rename &&
    DestinationSelection.Letter('V') == PickerLetter.View &&
    DestinationSelection.Letter('E') == PickerLetter.Edit &&
    DestinationSelection.Letter('A') == PickerLetter.Attributes &&
    DestinationSelection.Letter('B') == PickerLetter.ClipboardNames &&
    DestinationSelection.Letter('Q') == PickerLetter.CloseWindow &&
    "CMRZXPU".All(k => DestinationSelection.Letter(k) == PickerLetter.None) &&
    DestinationSelection.Letter('J', ctrl: true) == PickerLetter.None &&
    DestinationSelection.Letter('J', shift: true) == PickerLetter.None &&
    DestinationSelection.Letter('L', alt: true) == PickerLetter.None &&
    DriveKeys.RootForDigit(3, shift: true) is null);


// --- 実画面に合わせた行き先と親の行（合成データだけ） ---
Check("destination dialog shortcuts are alt only, typing is never hijacked",
    DestinationSelection.DialogKey('Z', alt: true) == DestinationDialogKey.OpenWindows &&
    DestinationSelection.DialogKey('j', alt: true) == DestinationDialogKey.Jump &&
    DestinationSelection.DialogKey('B', alt: true) == DestinationDialogKey.Browse &&
    DestinationSelection.DialogKey('M', alt: true) == DestinationDialogKey.MergeConfirm &&
    "ZJBM".All(k => DestinationSelection.DialogKey(k) == DestinationDialogKey.None) &&
    DestinationSelection.DialogKey('J', alt: true, ctrl: true) == DestinationDialogKey.None &&
    DestinationSelection.DialogKey('J', alt: true, shift: true) == DestinationDialogKey.None &&
    DestinationSelection.DialogKey('X', alt: true) == DestinationDialogKey.None);
Check("open window folders keep order, drop blanks and same place twice",
    DestinationSelection.OpenWindowFolders(new string?[]
        { @"C:\example", "", null, "c:/EXAMPLE/", @"D:\other", @"C:\example\sub" })
        .SequenceEqual(new[] { @"C:\example", @"D:\other", @"C:\example\sub" }) &&
    DestinationSelection.OpenWindowFolders(null).Count == 0);
Check("merge check on asks, off tries without asking",
    FolderMergeChoice.FromConfirmCheck(true) == FolderMerge.Confirm &&
    FolderMergeChoice.FromConfirmCheck(false) == FolderMerge.Always);

var parentStamp = new DateTime(2026, 11, 11, 8, 44, 10);
var metaSnap = new FolderSnapshot("/example/sub",
    new[]
    {
        new FileEntry("a.txt", "/example/sub/a.txt", false, 100, DateTime.Now,
            FileAttributes.Normal),
        new FileEntry("b.bin", "/example/sub/b.bin", false, 23, DateTime.Now,
            FileAttributes.Normal),
        new FileEntry("dir", "/example/sub/dir", true, 999, DateTime.Now,
            FileAttributes.Directory),
    },
    null, 2L * 1024 * 1024 * 1024, DateTime.Now, "/example",
    4L * 1024 * 1024 * 1024, parentStamp,
    FileAttributes.Directory | FileAttributes.Hidden | FileAttributes.System);
var metaDisplay = FilerCore.BuildDisplay(metaSnap, new ViewOptions(), null, -1, null);
var metaFiltered = FilerCore.BuildDisplay(metaSnap,
    new ViewOptions(Wildcard: "*.txt"), null, -1, null);
Check("parent row shows displayed file total and parent date and attributes",
    metaDisplay.Items[0] is { IsParent: true, Size: 123 } &&
    metaDisplay.Items[0].Modified == parentStamp &&
    (metaDisplay.Items[0].Attributes & FileAttributes.System) != 0 &&
    metaFiltered.Items[0].Size == 100 &&
    metaDisplay.RealCount == 3 &&
    metaDisplay.Items.Where(x => !x.IsParent && !x.IsDirectory).Sum(x => x.Size) == 123 &&
    FilerCore.SelectedItems(metaDisplay with { Cursor = 0 }).Count == 0);
Check("parent info unavailable is blank values, no crash",
    FilerCore.ParentEntry("/example") is
        { IsParent: true, Size: 0, Attributes: 0 } blankParent &&
    blankParent.Modified == DateTime.MinValue);
Check("picker opens on parent row, root keeps its cursor",
    DestinationSelection.InitialCursor(metaDisplay) == 0 &&
    metaDisplay.Cursor == 0 && // 主画面の入り直後も点点
    DestinationSelection.InitialCursor(
        FilerCore.BuildDisplay(Snap(E("a.txt")), new ViewOptions(), null, -1, null)) == 0 &&
    DestinationSelection.InitialCursor(
        FilerCore.BuildDisplay(Snap(), new ViewOptions(), null, -1, null)) == -1 &&
    pickerDisplay.Current?.FullPath == "/example/sub"); // 親へ戻る選択は壊れない
Check("capacity words need both free and total",
    FilerCore.FormatCapacity(2L * 1024 * 1024 * 1024, 4L * 1024 * 1024 * 1024)
        == "空き容量 2 GB / 4 GB" &&
    FilerCore.FormatCapacity(null, 4) == "" &&
    FilerCore.FormatCapacity(2, null) == "");

// --- フォルダー統合（実フォルダ、合成データだけ） ---
var mergeTmp = Path.Combine(Path.GetTempPath(),
    "remujp-merge-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(mergeTmp);
string MDir(string name)
{
    var d = Path.Combine(mergeTmp, name);
    Directory.CreateDirectory(d);
    return d;
}
bool NoPartAnywhere(string dir) => !Directory
    .EnumerateFileSystemEntries(dir, "*", SearchOption.AllDirectories)
    .Any(x => x.Contains(".remujp-"));
try
{
    MDir("src");
    var mDst = MDir("dst");
    var tree = MDir("src/tree");
    Directory.CreateDirectory(Path.Combine(tree, "sub", "empty"));
    File.WriteAllText(Path.Combine(tree, "same.txt"), "source");
    File.WriteAllText(Path.Combine(tree, "new.txt"), "new");
    File.WriteAllText(Path.Combine(tree, "sub", "deep.txt"), "deep");
    var dstTree = MDir("dst/tree");
    File.WriteAllText(Path.Combine(dstTree, "same.txt"), "keep");
    File.WriteAllText(Path.Combine(dstTree, "only-dest.txt"), "dest");

    // 既定（貼り付け等）は今までどおり統合しない
    var mr = FileTransfer.CopyOrMove(new[] { Real(tree) }, mDst, move: false);
    Check("merge is off by default, existing folder is skipped whole",
        mr.Done == 0 && mr.Problems.Count == 1 &&
        !File.Exists(Path.Combine(dstTree, "new.txt")) &&
        File.ReadAllText(Path.Combine(dstTree, "same.txt")) == "keep");

    var asked = 0;
    mr = FileTransfer.CopyOrMove(new[] { Real(tree) }, mDst, move: false,
        merge: FolderMerge.Confirm,
        confirmMerge: request =>
        {
            asked++;
            return request.ItemName != "tree"; // いいえ
        });
    Check("merge confirm no does nothing at all",
        asked == 1 && mr.Done == 0 && mr.Problems.Count == 1 &&
        !File.Exists(Path.Combine(dstTree, "new.txt")) &&
        !Directory.Exists(Path.Combine(dstTree, "sub")) &&
        File.ReadAllText(Path.Combine(tree, "new.txt")) == "new" &&
        NoPartAnywhere(mDst));

    mr = FileTransfer.CopyOrMove(new[] { Real(tree) }, mDst, move: false,
        merge: FolderMerge.Confirm, confirmMerge: _ => true);
    Check("merge copy adds missing, never overwrites same name, reports it",
        mr.Done == 0 && mr.Problems.Count == 1 &&
        mr.Problems[0].Contains("same.txt") &&
        File.ReadAllText(Path.Combine(dstTree, "same.txt")) == "keep" &&
        File.ReadAllText(Path.Combine(dstTree, "only-dest.txt")) == "dest" &&
        File.ReadAllText(Path.Combine(dstTree, "new.txt")) == "new" &&
        File.ReadAllText(Path.Combine(dstTree, "sub", "deep.txt")) == "deep" &&
        Directory.Exists(Path.Combine(dstTree, "sub", "empty")) &&
        File.ReadAllText(Path.Combine(tree, "same.txt")) == "source" &&
        NoPartAnywhere(mDst));

    // 確認なしの移動統合。写し切れたものだけ元から消え、競合は元に残る
    var moveTree = MDir("src/movetree");
    Directory.CreateDirectory(Path.Combine(moveTree, "sub"));
    File.WriteAllText(Path.Combine(moveTree, "same.txt"), "source");
    File.WriteAllText(Path.Combine(moveTree, "sub", "go.txt"), "go");
    var dstMove = MDir("dst/movetree");
    File.WriteAllText(Path.Combine(dstMove, "same.txt"), "keep");
    mr = FileTransfer.CopyOrMove(new[] { Real(moveTree) }, mDst, move: true,
        merge: FolderMerge.Always);
    Check("merge move removes only copied source, conflict stays both sides",
        mr.Done == 0 && mr.Problems.Count == 1 &&
        File.ReadAllText(Path.Combine(dstMove, "same.txt")) == "keep" &&
        File.ReadAllText(Path.Combine(dstMove, "sub", "go.txt")) == "go" &&
        File.ReadAllText(Path.Combine(moveTree, "same.txt")) == "source" &&
        !File.Exists(Path.Combine(moveTree, "sub", "go.txt")) &&
        NoPartAnywhere(mDst));

    var cleanTree = MDir("src/clean");
    File.WriteAllText(Path.Combine(cleanTree, "a.txt"), "a");
    var dstClean = MDir("dst/clean");
    File.WriteAllText(Path.Combine(dstClean, "b.txt"), "b");
    mr = FileTransfer.CopyOrMove(new[] { Real(cleanTree) }, mDst, move: true,
        merge: FolderMerge.Always);
    Check("merge move without conflicts finishes and source is gone",
        mr.Done == 1 && mr.Problems.Count == 0 &&
        !Directory.Exists(cleanTree) &&
        File.ReadAllText(Path.Combine(dstClean, "a.txt")) == "a" &&
        File.ReadAllText(Path.Combine(dstClean, "b.txt")) == "b");

    // フォルダの場所にファイルがある所はたどらず、その下も写さない
    var blockedTree = MDir("src/blocked");
    Directory.CreateDirectory(Path.Combine(blockedTree, "sub"));
    File.WriteAllText(Path.Combine(blockedTree, "sub", "x.txt"), "x");
    File.WriteAllText(Path.Combine(blockedTree, "top.txt"), "t");
    var dstBlocked = MDir("dst/blocked");
    File.WriteAllText(Path.Combine(dstBlocked, "sub"), "a file");
    mr = FileTransfer.CopyOrMove(new[] { Real(blockedTree) }, mDst, move: true,
        merge: FolderMerge.Always);
    Check("merge does not go through a file where a folder should be",
        mr.Done == 0 && mr.Problems.Count == 1 &&
        File.ReadAllText(Path.Combine(dstBlocked, "sub")) == "a file" &&
        File.ReadAllText(Path.Combine(dstBlocked, "top.txt")) == "t" &&
        File.Exists(Path.Combine(blockedTree, "sub", "x.txt")) &&
        !File.Exists(Path.Combine(blockedTree, "top.txt")));

    // 同名ファイルへのフォルダ、フォルダへの同名ファイルは統合しない
    var shapeTree = MDir("src/shape");
    File.WriteAllText(Path.Combine(shapeTree, "a.txt"), "a");
    File.WriteAllText(Path.Combine(mDst, "shape"), "file");
    mr = FileTransfer.CopyOrMove(new[] { Real(shapeTree) }, mDst, move: false,
        merge: FolderMerge.Always);
    Check("merge is folder to folder only",
        mr.Done == 0 && File.ReadAllText(Path.Combine(mDst, "shape")) == "file" &&
        File.Exists(Path.Combine(shapeTree, "a.txt")));

    // 書き込み失敗と中止では元を消し始めず、途中物も残さない
    var failTree = MDir("src/failtree");
    File.WriteAllBytes(Path.Combine(failTree, "bad.bin"), new byte[700_000]);
    var dstFail = MDir("dst/failtree");
    File.WriteAllText(Path.Combine(dstFail, "keep.txt"), "keep");
    mr = FileTransfer.CopyOrMove(new[] { Real(failTree) }, mDst, move: true,
        hooks: new FileOpHooks
        {
            FailWrite = (name, written) =>
                name.Contains("bad") && written > 0 ? new IOException("disk full") : null,
        },
        merge: FolderMerge.Always);
    Check("merge write failure keeps source whole and leaves no partial",
        mr.Done == 0 && mr.Problems.Count == 1 &&
        new FileInfo(Path.Combine(failTree, "bad.bin")).Length == 700_000 &&
        !File.Exists(Path.Combine(dstFail, "bad.bin")) &&
        File.ReadAllText(Path.Combine(dstFail, "keep.txt")) == "keep" &&
        NoPartAnywhere(mDst));

    using var mergeCts = new CancellationTokenSource();
    mr = FileTransfer.CopyOrMove(new[] { Real(failTree) }, mDst, move: true,
        token: mergeCts.Token,
        hooks: new FileOpHooks
        {
            FailWrite = (_, written) => { if (written > 0) mergeCts.Cancel(); return null; },
        },
        merge: FolderMerge.Always);
    Check("merge cancel keeps source whole and leaves no partial",
        mr.Cancelled && mr.Done == 0 &&
        new FileInfo(Path.Combine(failTree, "bad.bin")).Length == 700_000 &&
        !File.Exists(Path.Combine(dstFail, "bad.bin")) &&
        NoPartAnywhere(mDst));
}
finally
{
    try { Directory.Delete(mergeTmp, recursive: true); } catch { }
}


// --- Shift+Returnから実コピー／移動まで（実フォルダ、合成データだけ） ---
var routeTmp = Path.Combine(Path.GetTempPath(),
    "remujp-route-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(routeTmp);
try
{
    var routeSrc = Path.Combine(routeTmp, "src");
    var routeDst = Path.Combine(routeTmp, "dst");
    var routeOther = Path.Combine(routeTmp, "other");
    Directory.CreateDirectory(routeSrc);
    Directory.CreateDirectory(routeDst);
    Directory.CreateDirectory(routeOther);
    var routeFile = Path.Combine(routeSrc, "song.txt");
    File.WriteAllText(routeFile, "actual bytes");

    // 画面の DialogResult ではなく、最初に確定した答えだけが残る
    var latch = new DestinationCompletion();
    Check("modal completion keeps first choice, cancel cannot erase it",
        latch.TryChoose(routeDst, confirmMerge: false) &&
        !latch.TryCancel() && !latch.TryChoose(routeOther) &&
        latch.Choice == new DestinationChoice(routeDst, false));
    var cancelled = new DestinationCompletion();
    Check("modal completion cancel is also one time only",
        cancelled.TryCancel() && !cancelled.TryChoose(routeDst) &&
        cancelled.Choice is null && cancelled.Finished);

    // カーソルが別フォルダでも、Shift+Returnの表示中フォルダへ実コピー
    var pickerCompletion = new DestinationCompletion();
    pickerCompletion.TryChoose(DestinationSelection.Selected(routeDst,
        new FileEntry("other", routeOther, true, 0, DateTime.Now,
            FileAttributes.Directory)));
    var dialogCompletion = new DestinationCompletion();
    dialogCompletion.TryChoose(pickerCompletion.Choice!.Path,
        confirmMerge: true);
    string? recorded = null;
    var routeResult = DestinationTransfer.Execute(
        new[] { Real(routeFile) }, dialogCompletion.Choice!, routeSrc, move: false,
        usableDestination: x => recorded = x);
    Check("shift+return choice reaches actual copy and records destination",
        routeResult.Done == 1 && routeResult.Problems.Count == 0 &&
        recorded == routeDst &&
        File.ReadAllText(Path.Combine(routeDst, "song.txt")) == "actual bytes" &&
        File.Exists(routeFile) &&
        routeResult.Summary("コピー", routeDst).Contains("コピーしました: 1 件") &&
        routeResult.Summary("コピー", routeDst).Contains(routeDst));

    // 同じ場所・同名既存は、0件と理由が結果に残る
    var same = DestinationTransfer.Execute(new[] { Real(routeFile) },
        new DestinationChoice(routeSrc, true), routeSrc, move: false);
    var existing = DestinationTransfer.Execute(new[] { Real(routeFile) },
        new DestinationChoice(routeDst, true), routeSrc, move: false);
    Check("same place and existing destination say why zero",
        same.Done == 0 && same.Summary("コピー", routeSrc).Contains("コピーしていません: 0 件") &&
        same.Summary("コピー", routeSrc).Contains("同じ場所") &&
        existing.Done == 0 &&
        existing.Summary("コピー", routeDst).Contains("行き先にすでにある") &&
        File.ReadAllText(Path.Combine(routeDst, "song.txt")) == "actual bytes");

    // 実機2026-12-16: 存在しない相対名「mmmmm」でReturnしたら、今表示して
    // いるフォルダの下に作ってそこへ入れる。無言で何も起きないのが問題だった。
    string? createdRecorded = null;
    string? createdResolved = null;
    var relCopy = DestinationTransfer.Execute(new[] { Real(routeFile) },
        new DestinationChoice("mmmmm", true), routeSrc, move: false,
        usableDestination: x => createdRecorded = x,
        resolvedDestination: x => createdResolved = x);
    var mmmmm = Path.Combine(routeSrc, "mmmmm");
    Check("typed relative new folder is created under displayed folder and copied into",
        relCopy.Done == 1 && relCopy.Problems.Count == 0 &&
        createdRecorded == mmmmm && createdResolved == mmmmm &&
        File.ReadAllText(Path.Combine(mmmmm, "song.txt")) == "actual bytes" &&
        File.Exists(routeFile));

    // 相対の多段も一度に作る。移動でも同じ。
    var deepFile = Path.Combine(routeSrc, "deep.txt");
    File.WriteAllText(deepFile, "deep move");
    var sep = Path.DirectorySeparatorChar;
    string? deepRecorded = null;
    var relMove = DestinationTransfer.Execute(new[] { Real(deepFile) },
        new DestinationChoice($"a{sep}b{sep}c", true), routeSrc, move: true,
        usableDestination: x => deepRecorded = x);
    var deepDest = Path.Combine(routeSrc, "a", "b", "c");
    Check("typed relative multi-level folder is created and moved into",
        relMove.Done == 1 && !File.Exists(deepFile) && deepRecorded == deepDest &&
        File.ReadAllText(Path.Combine(deepDest, "deep.txt")) == "deep move");

    // 相対の .. も表示中フォルダ基準で、無い段は作る
    var upCopy = DestinationTransfer.Execute(new[] { Real(routeFile) },
        new DestinationChoice($"..{sep}beside", true), routeSrc, move: false);
    Check("relative parent destination resolves from displayed folder",
        upCopy.Done == 1 &&
        File.Exists(Path.Combine(routeTmp, "beside", "song.txt")));

    // 絶対パスで無いフォルダも同じ考えで作る（多段、履歴にも入る）
    var missingPath = Path.Combine(routeTmp, "missing", "inner");
    string? missingRecorded = null;
    var missing = DestinationTransfer.Execute(new[] { Real(routeFile) },
        new DestinationChoice(missingPath, true), routeSrc, move: false,
        usableDestination: x => missingRecorded = x);
    Check("missing absolute destination is created, copied into and recorded",
        missing.Done == 1 && missingRecorded == missingPath &&
        File.ReadAllText(Path.Combine(missingPath, "song.txt")) == "actual bytes");

    // 同名ファイルがある・途中の段がファイル・使えない名前・予約名は、
    // 無言で終わらず理由が返り、元も相手も無傷で、履歴にも入らない。
    // 画面側はこの理由で書いた文字を残したまま入力へ戻す。
    var blocker = Path.Combine(routeSrc, "blocker");
    File.WriteAllText(blocker, "i am a file");
    string? fileError = null; var fileRecorded = false;
    var fileClash = DestinationTransfer.Execute(new[] { Real(routeFile) },
        new DestinationChoice("blocker", true), routeSrc, move: false,
        usableDestination: _ => fileRecorded = true,
        preparationFailed: e => fileError = e);
    string? innerError = null;
    var innerClash = DestinationTransfer.Execute(new[] { Real(routeFile) },
        new DestinationChoice($"blocker{sep}inner", true), routeSrc, move: true,
        preparationFailed: e => innerError = e);
    Check("destination blocked by a file says why and touches nothing",
        fileClash.Done == 0 && !fileRecorded &&
        fileError is not null && fileError.Contains("同名のファイル") &&
        innerClash.Done == 0 &&
        innerError is not null && innerError.Contains("同名のファイル") &&
        File.ReadAllText(blocker) == "i am a file" && File.Exists(routeFile));

    string? badError = null; string? reservedError = null;
    var badName = DestinationTransfer.Execute(new[] { Real(routeFile) },
        new DestinationChoice("bad|name", true), routeSrc, move: false,
        preparationFailed: e => badError = e);
    var reserved = DestinationTransfer.Execute(new[] { Real(routeFile) },
        new DestinationChoice("CON", true), routeSrc, move: true,
        preparationFailed: e => reservedError = e);
    Check("invalid and reserved destination names say why and touch nothing",
        badName.Done == 0 && badError is not null &&
        badError.Contains("作れませんでした") && badError.Contains("bad|name") &&
        reserved.Done == 0 && reservedError is not null &&
        reservedError.Contains("Windowsで使えない名前") &&
        !Directory.Exists(Path.Combine(routeSrc, "CON")) &&
        File.Exists(routeFile));

    // 自分の下への移動ガードは、行き先を作るようになっても効く
    var selfTree = Path.Combine(routeSrc, "selftree");
    Directory.CreateDirectory(selfTree);
    File.WriteAllText(Path.Combine(selfTree, "x.txt"), "x");
    var selfMove = DestinationTransfer.Execute(new[] { Real(selfTree) },
        new DestinationChoice($"selftree{sep}new", true), routeSrc, move: true);
    Check("move into own newly created folder is still refused",
        selfMove.Done == 0 &&
        selfMove.Summary("移動", Path.Combine(selfTree, "new"))
            .Contains("自分の下へは入れられない") &&
        File.ReadAllText(Path.Combine(selfTree, "x.txt")) == "x");

    // 移動も選択結果から同じ経路で走る
    var moveFile = Path.Combine(routeSrc, "move.txt");
    File.WriteAllText(moveFile, "move me");
    var moveCompletion = new DestinationCompletion();
    moveCompletion.TryChoose(DestinationSelection.Selected(routeOther, null));
    var moved = DestinationTransfer.Execute(new[] { Real(moveFile) },
        moveCompletion.Choice!, routeSrc, move: true);
    Check("shift+return choice reaches actual move",
        moved.Done == 1 && !File.Exists(moveFile) &&
        File.ReadAllText(Path.Combine(routeOther, "move.txt")) == "move me" &&
        moved.Summary("移動", routeOther).Contains("移動しました: 1 件"));

    var notice = new OperationNotice();
    notice.Show(existing.Summary("コピー", routeDst));
    notice.Reloaded();
    notice.Reloaded();
    Check("operation result survives watcher reloads until explicit clear",
        notice.Text.Contains("コピーしていません: 0 件") &&
        notice.Text.Contains("行き先にすでにある"));
    notice.Clear();
    Check("operation notice clears only when told", notice.Text == "");
}
finally
{
    try { Directory.Delete(routeTmp, recursive: true); } catch { }
}



// --- 操作の失敗は止めずに進め、最後にまとめて報告される（実フォルダ） ---
// 実機2026-12-18: AviUtlで開いているファイルの移動が無言で終わった。
// 本人の決め: 処理は失敗しても止めずに最後まで進め、終わってから
// 失敗したファイル名と理由を一覧で1回だけ表示する。
var failTmp = Path.Combine(Path.GetTempPath(),
    "remujp-fail-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(failTmp);
try
{
    var failSrc = Path.Combine(failTmp, "src");
    var failDst = Path.Combine(failTmp, "dst");
    Directory.CreateDirectory(failSrc);
    Directory.CreateDirectory(failDst);
    // 行き先に同名のフォルダ（中身あり）があるファイルは移動できない
    var blockedFile = Path.Combine(failSrc, "blocked.txt");
    File.WriteAllText(blockedFile, "keep me");
    var blockerDir = Path.Combine(failDst, "blocked.txt");
    Directory.CreateDirectory(blockerDir);
    File.WriteAllText(Path.Combine(blockerDir, "inner.txt"), "inner");
    var okFile = Path.Combine(failSrc, "ok.txt");
    File.WriteAllText(okFile, "fine");

    var mixed = FileTransfer.CopyOrMove(
        new[] { Real(blockedFile), Real(okFile) }, failDst, move: true);
    Check("move continues past a failure and reports it at the end",
        mixed.Done == 1 && mixed.Problems.Count == 1 &&
        mixed.Problems[0].Contains("blocked.txt") &&
        File.Exists(blockedFile) &&
        File.ReadAllText(Path.Combine(failDst, "ok.txt")) == "fine" &&
        mixed.Summary("移動", failDst).Contains("blocked.txt"));

    // 行き先が無い移動では、理由が名前と一緒に残る（無言で終わらない）
    var victim = Path.Combine(failSrc, "victim.txt");
    File.WriteAllText(victim, "victim");
    var denied = FileTransfer.CopyOrMove(new[] { Real(victim) },
        Path.Combine(failTmp, "no-such-dst"), move: true);
    Check("move to a missing destination reports the reason with the name",
        denied.Done == 0 && denied.Problems.Count == 1 &&
        denied.Problems[0].Contains("victim.txt") &&
        File.Exists(victim));

    // 使用中（共有違反）は、生のOSメッセージではなく言葉で出す
    Check("sharing violation reason is said in words",
        FileTransfer.Reason(new IOException("raw", unchecked((int)0x80070020)))
            == L.T("errorInUse") &&
        FileTransfer.Reason(new IOException("raw", unchecked((int)0x80070021)))
            == L.T("errorInUse"));
}
finally
{
    try { Directory.Delete(failTmp, recursive: true); } catch { }
}



// --- 同名ファイルの上書き確認（実フォルダ、合成データだけ） ---
var conflictTmp = Path.Combine(Path.GetTempPath(),
    "remujp-conflict-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(conflictTmp);
(string Src, string Dst) Case(string name)
{
    var src = Path.Combine(conflictTmp, name, "src");
    var dst = Path.Combine(conflictTmp, name, "dst");
    Directory.CreateDirectory(src);
    Directory.CreateDirectory(dst);
    return (src, dst);
}
string Put(string folder, string name, string text, DateTime? utc = null)
{
    var path = Path.Combine(folder, name);
    File.WriteAllText(path, text);
    if (utc is not null) File.SetLastWriteTimeUtc(path, utc.Value);
    return path;
}
ConflictDecision Decide(ConflictAction action, bool apply = true) =>
    new(action, ApplyToRest: apply);
try
{
    var oldTime = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    var newTime = oldTime.AddDays(1);

    var c = Case("t-newer");
    var f = Put(c.Src, "a.txt", "new", newTime);
    Put(c.Dst, "a.txt", "old", oldTime);
    ConflictRequest? seen = null;
    var cr = FileTransfer.CopyOrMove(new[] { Real(f) }, c.Dst, false,
        confirmConflict: q => { seen = q; return Decide(ConflictAction.NewerOnly); });
    Check("conflict T: newer source overwrites, request has screen material",
        cr.Done == 1 && cr.Overwritten == 1 &&
        File.ReadAllText(Path.Combine(c.Dst, "a.txt")) == "new" &&
        seen is { FileName: "a.txt", AutomaticName: "a(1).txt" } &&
        seen.SourceSize == 3 && seen.DestinationSize == 3 &&
        seen.Initial == ConflictDecision.Default && NoPart(c.Dst));

    var tSkips = true;
    foreach (var (name, sourceTime) in new[] { ("t-older", oldTime), ("t-equal", newTime) })
    {
        c = Case(name);
        f = Put(c.Src, "a.txt", "source", sourceTime);
        Put(c.Dst, "a.txt", "keep", newTime);
        cr = FileTransfer.CopyOrMove(new[] { Real(f) }, c.Dst, false,
            confirmConflict: _ => Decide(ConflictAction.NewerOnly));
        tSkips &= cr.Done == 0 && cr.Skipped == 1 &&
            File.ReadAllText(Path.Combine(c.Dst, "a.txt")) == "keep" && File.Exists(f);
    }
    Check("conflict T: older and equal are skipped", tSkips);

    c = Case("s-larger");
    f = Put(c.Src, "a.txt", "larger");
    Put(c.Dst, "a.txt", "x");
    cr = FileTransfer.CopyOrMove(new[] { Real(f) }, c.Dst, false,
        confirmConflict: _ => Decide(ConflictAction.LargerOnly));
    Check("conflict S: larger source overwrites",
        cr.Done == 1 && File.ReadAllText(Path.Combine(c.Dst, "a.txt")) == "larger");

    var sSkips = true;
    foreach (var (name, text) in new[] { ("s-smaller", "x"), ("s-equal", "keep") })
    {
        c = Case(name);
        f = Put(c.Src, "a.txt", text);
        Put(c.Dst, "a.txt", "keep");
        cr = FileTransfer.CopyOrMove(new[] { Real(f) }, c.Dst, false,
            confirmConflict: _ => Decide(ConflictAction.LargerOnly));
        sSkips &= cr.Done == 0 && cr.Skipped == 1 &&
            File.ReadAllText(Path.Combine(c.Dst, "a.txt")) == "keep";
    }
    Check("conflict S: smaller and equal are skipped", sSkips);

    c = Case("v");
    f = Put(c.Src, "a.txt", "x", oldTime);
    Put(c.Dst, "a.txt", "longer", newTime);
    cr = FileTransfer.CopyOrMove(new[] { Real(f) }, c.Dst, false,
        confirmConflict: _ => Decide(ConflictAction.Overwrite));
    var conflictNotice = new OperationNotice();
    conflictNotice.Show(cr.Summary("コピー", c.Dst));
    conflictNotice.Reloaded();
    Check("conflict V: unconditional, count survives reload",
        cr.Done == 1 && File.ReadAllText(Path.Combine(c.Dst, "a.txt")) == "x" &&
        conflictNotice.Text.Contains("上書き 1 件"));

    c = Case("n-auto");
    f = Put(c.Src, "a.txt", "incoming");
    Put(c.Dst, "a.txt", "keep");
    Put(c.Dst, "a(1).txt", "one");
    cr = FileTransfer.CopyOrMove(new[] { Real(f) }, c.Dst, false,
        confirmConflict: _ => Decide(ConflictAction.RenameIncoming));
    Check("conflict N automatic: occupied (1) becomes (2)",
        cr.Done == 1 && cr.Renamed == 1 &&
        File.ReadAllText(Path.Combine(c.Dst, "a.txt")) == "keep" &&
        File.ReadAllText(Path.Combine(c.Dst, "a(1).txt")) == "one" &&
        File.ReadAllText(Path.Combine(c.Dst, "a(2).txt")) == "incoming");

    c = Case("n-manual");
    f = Put(c.Src, "a.txt", "incoming");
    Put(c.Dst, "a.txt", "keep");
    cr = FileTransfer.CopyOrMove(new[] { Real(f) }, c.Dst, false,
        confirmConflict: _ => new ConflictDecision(ConflictAction.RenameIncoming,
            ConflictNameMode.Manual, "別名.txt"));
    Check("conflict N manual: incoming uses typed name",
        cr.Done == 1 && File.ReadAllText(Path.Combine(c.Dst, "別名.txt")) == "incoming" &&
        File.ReadAllText(Path.Combine(c.Dst, "a.txt")) == "keep");
    Check("conflict manual validation: empty, invalid and existing stop safely",
        ConflictNames.ValidateManual("", c.Dst) is not null &&
        ConflictNames.ValidateManual("a/b.txt", c.Dst) is not null &&
        ConflictNames.ValidateManual("a.txt", c.Dst) is not null &&
        ConflictNames.ValidateManual("free.txt", c.Dst) is null);

    c = Case("r-auto");
    f = Put(c.Src, "a.txt", "incoming");
    Put(c.Dst, "a.txt", "existing");
    cr = FileTransfer.CopyOrMove(new[] { Real(f) }, c.Dst, false,
        confirmConflict: _ => Decide(ConflictAction.RenameExisting));
    Check("conflict R automatic: existing moves aside, incoming keeps name",
        cr.Done == 1 && File.ReadAllText(Path.Combine(c.Dst, "a.txt")) == "incoming" &&
        File.ReadAllText(Path.Combine(c.Dst, "a(1).txt")) == "existing");

    c = Case("r-manual");
    f = Put(c.Src, "a.txt", "incoming");
    Put(c.Dst, "a.txt", "existing");
    cr = FileTransfer.CopyOrMove(new[] { Real(f) }, c.Dst, false,
        confirmConflict: _ => new ConflictDecision(ConflictAction.RenameExisting,
            ConflictNameMode.Manual, "前.txt"));
    Check("conflict R manual: existing uses typed name",
        cr.Done == 1 && File.ReadAllText(Path.Combine(c.Dst, "a.txt")) == "incoming" &&
        File.ReadAllText(Path.Combine(c.Dst, "前.txt")) == "existing");

    c = Case("k-move");
    f = Put(c.Src, "a.txt", "source");
    Put(c.Dst, "a.txt", "keep");
    cr = FileTransfer.CopyOrMove(new[] { Real(f) }, c.Dst, true,
        confirmConflict: _ => Decide(ConflictAction.Skip));
    Check("conflict K move: skipped source remains",
        cr.Done == 0 && cr.Skipped == 1 && File.Exists(f) &&
        File.ReadAllText(Path.Combine(c.Dst, "a.txt")) == "keep" &&
        cr.Summary("移動", c.Dst).Contains("スキップ 1 件"));

    c = Case("same-setting");
    var f1 = Put(c.Src, "a.txt", "A2");
    var f2 = Put(c.Src, "b.txt", "B2");
    Put(c.Dst, "a.txt", "A1"); Put(c.Dst, "b.txt", "B1");
    var asks = 0;
    cr = FileTransfer.CopyOrMove(new[] { Real(f1), Real(f2) }, c.Dst, false,
        confirmConflict: _ => { asks++; return Decide(ConflictAction.RenameIncoming); });
    Check("conflict same setting: asked once, automatic names recalculated",
        asks == 1 && cr.Done == 2 && cr.Renamed == 2 &&
        File.ReadAllText(Path.Combine(c.Dst, "a(1).txt")) == "A2" &&
        File.ReadAllText(Path.Combine(c.Dst, "b(1).txt")) == "B2");

    c = Case("every-time");
    f1 = Put(c.Src, "a.txt", "A2"); f2 = Put(c.Src, "b.txt", "B2");
    Put(c.Dst, "a.txt", "A1"); Put(c.Dst, "b.txt", "B1");
    asks = 0;
    cr = FileTransfer.CopyOrMove(new[] { Real(f1), Real(f2) }, c.Dst, false,
        confirmConflict: _ => Decide(++asks == 1
            ? ConflictAction.Overwrite : ConflictAction.Skip, apply: false));
    Check("conflict every time: each conflict is asked",
        asks == 2 && cr.Done == 1 && cr.Skipped == 1 &&
        File.ReadAllText(Path.Combine(c.Dst, "a.txt")) == "A2" &&
        File.ReadAllText(Path.Combine(c.Dst, "b.txt")) == "B1");

    c = Case("manual-same");
    f1 = Put(c.Src, "a.txt", "A2"); f2 = Put(c.Src, "b.txt", "B2");
    Put(c.Dst, "a.txt", "A1"); Put(c.Dst, "b.txt", "B1");
    asks = 0;
    cr = FileTransfer.CopyOrMove(new[] { Real(f1), Real(f2) }, c.Dst, false,
        confirmConflict: q =>
        {
            asks++;
            return new ConflictDecision(ConflictAction.RenameIncoming,
                ConflictNameMode.Manual, q.FileName == "a.txt" ? "x.txt" : "y.txt");
        });
    Check("conflict manual plus same setting: name is asked per file",
        asks == 2 && cr.Done == 2 &&
        File.ReadAllText(Path.Combine(c.Dst, "x.txt")) == "A2" &&
        File.ReadAllText(Path.Combine(c.Dst, "y.txt")) == "B2");

    c = Case("cancel");
    var doneFile = Put(c.Src, "done.txt", "done");
    f1 = Put(c.Src, "a.txt", "A2");
    var later = Put(c.Src, "later.txt", "later");
    Put(c.Dst, "a.txt", "A1");
    cr = FileTransfer.CopyOrMove(
        new[] { Real(doneFile), Real(f1), Real(later) }, c.Dst, false,
        confirmConflict: _ => ConflictDecision.Cancel);
    Check("conflict cancel: whole operation stops, done and unprocessed are exact",
        cr.Cancelled && cr.Done == 1 && cr.Unprocessed == 2 &&
        File.Exists(Path.Combine(c.Dst, "done.txt")) &&
        !File.Exists(Path.Combine(c.Dst, "later.txt")) &&
        File.ReadAllText(Path.Combine(c.Dst, "a.txt")) == "A1" &&
        cr.Summary("コピー", c.Dst).Contains("未処理 2 件"));

    c = Case("merge-conflict");
    var mergeSrc = Path.Combine(c.Src, "tree");
    var mergeDst = Path.Combine(c.Dst, "tree");
    Directory.CreateDirectory(Path.Combine(mergeSrc, "sub"));
    Directory.CreateDirectory(Path.Combine(mergeDst, "sub"));
    Put(mergeSrc, "same.txt", "new");
    Put(Path.Combine(mergeSrc, "sub"), "deep.txt", "deep");
    Put(mergeDst, "same.txt", "old");
    cr = FileTransfer.CopyOrMove(new[] { Real(mergeSrc) }, c.Dst, true,
        merge: FolderMerge.Always,
        confirmConflict: _ => Decide(ConflictAction.Overwrite));
    Check("conflict inside folder merge: overwritten and move source removed",
        cr.Done == 1 && cr.Overwritten == 1 && !Directory.Exists(mergeSrc) &&
        File.ReadAllText(Path.Combine(mergeDst, "same.txt")) == "new" &&
        File.ReadAllText(Path.Combine(mergeDst, "sub", "deep.txt")) == "deep");

    c = Case("paste-shape");
    f = Put(c.Src, "a.txt", "new");
    Put(c.Dst, "a.txt", "old");
    cr = FileTransfer.CopyOrMove(new[] { Real(f) }, c.Dst, false,
        merge: FolderMerge.Refuse,
        confirmConflict: _ => Decide(ConflictAction.Overwrite));
    Check("conflict paste path: folder merge off still asks for files",
        cr.Done == 1 && File.ReadAllText(Path.Combine(c.Dst, "a.txt")) == "new");

    c = Case("unsafe-shapes");
    f = Put(c.Src, "shape", "source");
    Directory.CreateDirectory(Path.Combine(c.Dst, "shape"));
    asks = 0;
    cr = FileTransfer.CopyOrMove(new[] { Real(f) }, c.Dst, false,
        confirmConflict: _ => { asks++; return Decide(ConflictAction.Overwrite); });
    var samePlace = FileTransfer.CopyOrMove(new[] { Real(f) }, c.Src, false,
        confirmConflict: _ => { asks++; return Decide(ConflictAction.Overwrite); });
    var linkOk = true;
    try
    {
        var keep = Put(c.Dst, "keep.txt", "keep");
        File.CreateSymbolicLink(Path.Combine(c.Dst, "link.txt"), keep);
        var linkSource = Put(c.Src, "link.txt", "source");
        var linkResult = FileTransfer.CopyOrMove(new[] { Real(linkSource) }, c.Dst, false,
            confirmConflict: _ => { asks++; return Decide(ConflictAction.Overwrite); });
        linkOk = linkResult.Done == 0 && File.ReadAllText(keep) == "keep";
    }
    catch { Console.WriteLine("SKIP conflict symlink check (cannot create links here)"); }
    Check("conflict type mismatch, link and same file are never prompted or overwritten",
        asks == 0 && cr.Done == 0 && samePlace.Done == 0 && linkOk &&
        Directory.Exists(Path.Combine(c.Dst, "shape")) && File.Exists(f));

    c = Case("write-failure");
    f = Path.Combine(c.Src, "a.bin");
    File.WriteAllBytes(f, new byte[700_000]);
    Put(c.Dst, "a.bin", "existing");
    cr = FileTransfer.CopyOrMove(new[] { Real(f) }, c.Dst, true,
        hooks: new FileOpHooks
        {
            // 写す経路の失敗を試すテストなので、付け替え近道は切る
            // （v0.1.71で移動＋同ドライブの上書きは付け替えになった）。
            ForceCopyPath = true,
            FailWrite = (_, written) => written > 0 ? new IOException("disk full") : null,
        },
        confirmConflict: _ => Decide(ConflictAction.Overwrite));
    Check("conflict write failure: existing and source remain, no partial",
        cr.Done == 0 && File.Exists(f) &&
        File.ReadAllText(Path.Combine(c.Dst, "a.bin")) == "existing" && NoPart(c.Dst));

    c = Case("fast-overwrite");
    f = Put(c.Src, "a.txt", "source");
    Put(c.Dst, "a.txt", "existing");
    cr = FileTransfer.CopyOrMove(new[] { Real(f) }, c.Dst, true,
        confirmConflict: _ => Decide(ConflictAction.Overwrite));
    Check("conflict move overwrite same drive: renamed into place",
        cr.Done == 1 && !File.Exists(f) &&
        File.ReadAllText(Path.Combine(c.Dst, "a.txt")) == "source" && NoPart(c.Dst));

    // 空き容量バー: 段階は空き割合（3割以上=余裕、1割未満=わずか、
    // 黄色の帯は広めが本人の希望）、全体が取れなければ不明。
    // 使用割合はその裏返し。
    Check("drive space level: thresholds and unknown",
        FilerCore.FreeLevel(50, 100) == 1 && FilerCore.FreeLevel(30, 100) == 1 &&
        FilerCore.FreeLevel(29, 100) == 2 && FilerCore.FreeLevel(20, 100) == 2 &&
        FilerCore.FreeLevel(10, 100) == 2 &&
        FilerCore.FreeLevel(9, 100) == 3 && FilerCore.FreeLevel(0, 100) == 3 &&
        FilerCore.FreeLevel(null, 100) == 0 && FilerCore.FreeLevel(10, null) == 0 &&
        FilerCore.FreeLevel(10, 0) == 0);
    Check("drive space used fraction",
        FilerCore.UsedFraction(25, 100) == 0.75 &&
        FilerCore.UsedFraction(100, 100) == 0.0 &&
        FilerCore.UsedFraction(0, 100) == 1.0 &&
        FilerCore.UsedFraction(null, 100) is null &&
        FilerCore.UsedFraction(10, 0) is null);
    // 容量は固定ドライブ以外でも取る（本人の希望）。この実行環境の
    // 一時フォルダでも、空きと全体が取れて辻褄が合うこと。
    var (probeFree, probeTotal) = FilerCore.TryDriveBytes(Path.GetTempPath());
    Check("drive bytes: obtained for the temp folder",
        probeFree is { } pf && probeTotal is { } pt && pt > 0 && pf >= 0 && pf <= pt);

    c = Case("fast-rename-incoming");
    f = Put(c.Src, "a.txt", "source");
    Put(c.Dst, "a.txt", "existing");
    cr = FileTransfer.CopyOrMove(new[] { Real(f) }, c.Dst, true,
        confirmConflict: _ => Decide(ConflictAction.RenameIncoming));
    Check("conflict move rename-incoming same drive: renamed, existing kept",
        cr.Done == 1 && !File.Exists(f) &&
        File.ReadAllText(Path.Combine(c.Dst, "a.txt")) == "existing" &&
        File.ReadAllText(Path.Combine(c.Dst, "a(1).txt")) == "source" && NoPart(c.Dst));

    c = Case("existing-changed");
    f = Put(c.Src, "a.txt", "source");
    Put(c.Dst, "a.txt", "before");
    cr = FileTransfer.CopyOrMove(new[] { Real(f) }, c.Dst, false,
        confirmConflict: _ =>
        {
            File.WriteAllText(Path.Combine(c.Dst, "a.txt"), "changed meanwhile");
            return Decide(ConflictAction.Overwrite);
        });
    Check("conflict existing changed after confirmation: not replaced",
        cr.Done == 0 &&
        File.ReadAllText(Path.Combine(c.Dst, "a.txt")) == "changed meanwhile" &&
        NoPart(c.Dst));

    c = Case("r-rollback");
    f = Put(c.Src, "a.txt", "source");
    Put(c.Dst, "a.txt", "existing");
    cr = FileTransfer.CopyOrMove(new[] { Real(f) }, c.Dst, true,
        hooks: new FileOpHooks
        {
            Stage = (stage, _) =>
            {
                if (stage == "existing-renamed") throw new IOException("commit failed");
            },
        },
        confirmConflict: _ => Decide(ConflictAction.RenameExisting));
    Check("conflict R commit failure: existing restored and source remains",
        cr.Done == 0 && File.Exists(f) &&
        File.ReadAllText(Path.Combine(c.Dst, "a.txt")) == "existing" &&
        !File.Exists(Path.Combine(c.Dst, "a(1).txt")) && NoPart(c.Dst));
}
finally
{
    try { Directory.Delete(conflictTmp, recursive: true); } catch { }
}


// --- Pyxis式進捗、ドライブ種別、メニュー表示 ---
{
    var root = Path.Combine(Path.GetTempPath(),
        "remujp-progress-" + Guid.NewGuid().ToString("N"));
    var src = Path.Combine(root, "src");
    var dst = Path.Combine(root, "dst");
    Directory.CreateDirectory(src); Directory.CreateDirectory(dst);
    FileEntry Real2(string path) => new(Path.GetFileName(path), path,
        Directory.Exists(path), File.Exists(path) ? new FileInfo(path).Length : 0,
        DateTime.Now, File.GetAttributes(path));
    try
    {
        var a = Path.Combine(src, "a.bin"); File.WriteAllBytes(a, new byte[300_000]);
        var b = Path.Combine(src, "b.bin"); File.WriteAllBytes(b, new byte[600_000]);
        var seen = new List<OperationProgress>();
        var r = FileTransfer.CopyOrMove(new[] { Real2(a), Real2(b) }, dst, false,
            progress: seen.Add);
        var midway = seen.FirstOrDefault(p => p.SourcePath == b &&
            p.CurrentBytesDone == 256 * 1024);
        Check("progress file and overall bars are separate and exact midway",
            r.Done == 2 && midway is not null &&
            midway.CurrentBytesTotal == 600_000 &&
            midway.BytesDone == 300_000 + 256 * 1024 && midway.BytesTotal == 900_000 &&
            ProgressMath.Percent(midway.CurrentBytesDone, midway.CurrentBytesTotal) == 43 &&
            ProgressMath.Percent(midway.BytesDone, midway.BytesTotal) == 62 &&
            midway.FileIndex == 2 && midway.FilesTotal == 2 &&
            midway.DestinationPath == Path.Combine(dst, "b.bin"));
        Check("progress multiple files finish at exact total",
            seen[^1].BytesDone == 900_000 && seen[^1].BytesTotal == 900_000 &&
            seen[^1].FilesDone == 2 && seen[^1].FilesTotal == 2);

        var emptySrc = Path.Combine(root, "empty-src");
        var emptyDst = Path.Combine(root, "empty-dst");
        Directory.CreateDirectory(emptySrc); Directory.CreateDirectory(emptyDst);
        var empty = Path.Combine(emptySrc, "empty.txt"); File.WriteAllBytes(empty, []);
        seen.Clear();
        r = FileTransfer.CopyOrMove(new[] { Real2(empty) }, emptyDst, false, progress: seen.Add);
        Check("progress zero byte does not divide by zero",
            r.Done == 1 && File.Exists(Path.Combine(emptyDst, "empty.txt")) &&
            seen[^1].FilesDone == 1 && seen[^1].BytesTotal == 0 &&
            ProgressMath.Percent(0, 0) == 100);

        var skipSrc = Path.Combine(root, "skip-src");
        var skipDst = Path.Combine(root, "skip-dst");
        Directory.CreateDirectory(skipSrc); Directory.CreateDirectory(skipDst);
        var skipped = Path.Combine(skipSrc, "same.bin"); File.WriteAllBytes(skipped, new byte[400]);
        var copied = Path.Combine(skipSrc, "new.bin"); File.WriteAllBytes(copied, new byte[600]);
        File.WriteAllText(Path.Combine(skipDst, "same.bin"), "keep");
        seen.Clear();
        r = FileTransfer.CopyOrMove(new[] { Real2(skipped), Real2(copied) }, skipDst, false,
            progress: seen.Add,
            confirmConflict: _ => new ConflictDecision(ConflictAction.Skip));
        Check("progress skip keeps denominator and advances file count",
            r.Skipped == 1 && seen[^1].BytesTotal == 1000 && seen[^1].BytesDone == 600 &&
            seen[^1].FilesDone == 2 && seen[^1].FilesTotal == 2 && seen[^1].FileIndex == 2);
        Check("progress confirmation status is reported",
            seen.Any(p => p.Status == "確認待ち"));

        seen.Clear();
        r = FileTransfer.CopyOrMove(new[] { Real2(copied) }, @"\\server\share\dest",
            false, progress: seen.Add);
        Check("progress without disk info does not fail",
            r.Done == 0 && seen.Count > 0 && seen.All(p => p.DiskUsed is null && p.DiskTotal is null));

        var cancelDst = Path.Combine(root, "cancel-dst"); Directory.CreateDirectory(cancelDst);
        using var cts = new CancellationTokenSource();
        r = FileTransfer.CopyOrMove(new[] { Real2(b) }, cancelDst, true,
            progress: p => { if (p.CurrentBytesDone > 0) cts.Cancel(); },
            token: cts.Token, hooks: new FileOpHooks { ForceCopyPath = true });
        Check("progress cancel keeps source and removes partial",
            r.Cancelled && File.Exists(b) && Directory.GetFiles(cancelDst).Length == 0);
        Check("progress long path keeps file name",
            ProgressMath.ShortenPath(@"C:\one\two\three\four\five\important.txt", 24)
                .EndsWith("important.txt"));
    }
    finally { try { Directory.Delete(root, recursive: true); } catch { } }

    Check("drive kinds map to Windows stock icons",
        DriveIconMap.StockIconId(DriveIconMap.FromWindowsType(2)) == 7 &&
        DriveIconMap.StockIconId(DriveIconMap.FromWindowsType(3)) == 8 &&
        DriveIconMap.StockIconId(DriveIconMap.FromWindowsType(4)) == 9 &&
        DriveIconMap.StockIconId(DriveIconMap.FromWindowsType(5)) == 11 &&
        DriveIconMap.StockIconId(DriveIconMap.FromWindowsType(6)) == 12);
    Check("drive unknown and no-root fall back safely",
        DriveIconMap.FromWindowsType(0) == DriveKind.Unknown &&
        DriveIconMap.FromWindowsType(1) == DriveKind.Unknown &&
        DriveIconMap.StockIconId(DriveIconMap.FromWindowsType(99)) == 38);

    var jumpText = MenuText.Display(new MenuDef("A", "練習", @"C:\hidden\target"));
    var launcherText = MenuText.Display(new MenuDef("B", "道具",
        @"C:\hidden\tool.exe", "--secret", @"C:\hidden"));
    Check("menu jump and launcher show label only",
        jumpText == "A  練習" && launcherText == "B  道具" &&
        !jumpText.Contains("hidden") && !launcherText.Contains("tool.exe") &&
        !launcherText.Contains("secret"));
    Check("menu group, history, sort and drive are not duplicated",
        MenuText.Display(new MenuDef("G", "束", Children: new[] { new MenuDef("A", "中") })) == "G  束  >" &&
        MenuText.Display(new MenuDef("", "履歴の場所", "履歴の場所")) == "履歴の場所" &&
        MenuText.Display(new MenuDef("N", "名前", "name")) == "N  名前" &&
        MenuText.Display(new MenuDef("R", "逆順にする／戻す", "reverse")) == "R  逆順にする／戻す" &&
        MenuText.Display(new MenuDef("C", @"C:\", @"C:\")) == @"C:\");

    var nestedLeaf = new MenuDef("N", "奥", @"C:\hidden\deep");
    var nested = NestedMenu.Build(new[]
    {
        new MenuDef("T", "作業", @"C:\hidden\work"),
        new MenuDef("N", "束", Children: new[]
        {
            new MenuDef("N", "中の一つ目", @"C:\hidden\one"),
            new MenuDef("N", "中の束", Children: new[] { nestedLeaf }),
            new MenuDef("N", "中の三つ目", @"C:\hidden\three"),
        }),
        new MenuDef("T", "同じキーの後ろ", @"C:\hidden\later"),
    });
    Check("nested menu keeps parent, children, order and duplicate keys",
        nested.Count == 3 && nested[1].IsGroup && nested[1].Children.Count == 3 &&
        nested[1].Children[1].IsGroup &&
        nested[1].Children[1].Children.Single().Source == nestedLeaf &&
        nested[0].Text.StartsWith("&T: ") && nested[2].Text.StartsWith("&T: ") &&
        nested[1].Children.All(x => x.Text.StartsWith("&N: ")));
    Check("nested menu text is underlined key and label only",
        NestedMenu.Text(new MenuDef("A", "練習", @"C:\hidden\target")) == "&A: 練習" &&
        NestedMenu.Text(new MenuDef("B", "道具", @"C:\hidden\tool.exe",
            "--secret", @"C:\hidden")) == "&B: 道具" &&
        NestedMenu.Text(new MenuDef("1", "数字", @"C:\hidden")) == "&1: 数字" &&
        NestedMenu.Text(new MenuDef("C", "A&B", @"C:\hidden")) == "&C: A&&B" &&
        NestedMenu.Text(new MenuDef("&", "記号", @"C:\hidden")) == "&&: 記号" &&
        NestedMenu.Text(new MenuDef("AB", "複数文字", @"C:\hidden")) == "AB: 複数文字" &&
        NestedMenu.Text(new MenuDef("", "キーなし", @"C:\hidden")) == "キーなし");
    Check("nested menu selection is the original leaf, never a group",
        ReferenceEquals(NestedMenu.Select(nested[1].Children[1].Children.Single()),
            nestedLeaf) &&
        NestedMenu.Select(nested[1]) is null &&
        NestedMenu.Select(nested[1].Children[1]) is null);

    var oddNested = NestedMenu.Build(new[]
    {
        new MenuDef("E", "空の束", Children: Array.Empty<MenuDef>()),
        new MenuDef("X", "値のない葉"),
        new MenuDef("", new string('長', 500), @"C:\hidden\long"),
    });
    var manyNested = NestedMenu.Build(Enumerable.Range(0, 500)
        .Select(i => new MenuDef("M", "項目" + i, @"C:\hidden\" + i)).ToArray());
    Check("nested menu empty group, no value, long label and many items are safe",
        oddNested[0].IsGroup && oddNested[0].Children.Single().Text == "（空）" &&
        !oddNested[0].Children.Single().Enabled &&
        NestedMenu.Select(oddNested[0].Children.Single()) is null &&
        !oddNested[1].Enabled && NestedMenu.Select(oddNested[1]) is null &&
        oddNested[2].Text.Length == 500 && NestedMenu.Select(oddNested[2]) is not null &&
        manyNested.Count == 500 && manyNested[499].Text == "&M: 項目499");

    MenuDef Deep(int depth) => depth == 0
        ? new MenuDef("D", "底", @"C:\hidden\bottom")
        : new MenuDef("D", "束" + depth, Children: new[] { Deep(depth - 1) });
    var deepNode = NestedMenu.Build(new[] { Deep(20) }).Single();
    var deepLevels = 0;
    while (deepNode.IsGroup && deepNode.Children.Count == 1)
    {
        deepLevels++;
        deepNode = deepNode.Children.Single();
    }
    var capped = NestedMenu.Build(new[] { Deep(100) }).Single();
    while (capped.Children.Count == 1) capped = capped.Children.Single();
    Check("nested menu deep nesting works and extreme depth stops",
        deepLevels == 20 && NestedMenu.Select(deepNode)?.Label == "底" &&
        capped.IsGroup && !capped.Enabled && capped.Children.Count == 0);

    var parsedNested = NestedMenu.Build(FilerConfig.ParseZeroMenu("""
        [
          ["N", "外の束", [
            ["N", "中の束", [["A", "奥", "C:\\hidden\\deep"]]],
            ["E", "空", []]
          ]]
        ]
        """, launcher: false));
    Check("nested menu comes from existing JSON without flattening",
        parsedNested.Single().Children.Count == 2 &&
        parsedNested.Single().Children[0].Children.Single().Text == "&A: 奥" &&
        NestedMenu.Select(parsedNested.Single().Children[0].Children.Single())?.Value ==
            @"C:\hidden\deep" &&
        parsedNested.Single().Children[1].Children.Single().Text == "（空）");
}



// --- REMUJP自身の設定書式 ---
{
    var notes = new List<string>();
    var jump = FilerConfig.ParsePlainMenu("""
        # コメント

        T | C:\TMP
        W | 仕事 | D:\My Work\資料
        N | NET DRIVE
          N | \\server\c
          N | 同じキーの束
            X | 深い | E:\deep
        | キーなし | F:\no key
        E | 空の束 |
        """, notes: notes);
    Check("txt jump short form, labels, nesting, duplicate and empty keys",
        notes.Count == 0 && jump.Count == 5 &&
        jump[0].Label == @"C:\TMP" && jump[0].Value == @"C:\TMP" &&
        jump[1].Label == "仕事" && jump[1].Value == @"D:\My Work\資料" &&
        jump[2].Children!.Count == 2 && jump[2].Children![0].Value == @"\\server\c" &&
        jump[2].Children![1].Key == "N" &&
        jump[2].Children![1].Children!.Single().Value == @"E:\deep" &&
        jump[3].Key == "" && jump[4].Children is { Count: 0 });

    var launcher = FilerConfig.ParsePlainMenu("""
        C | cmd.exe
        E | エディタ | C:\tools\editor.exe | $F
        W | 作業 | C:\tools\app.exe |  | D:\My Work
        P | a\|b | C:\tools\pipe.exe | x\|y \\| z | C:\tools
        """, launcher: true, notes: notes, fileName: "launcher.txt");
    Check("txt launcher args and workdir are unambiguous, pipe is lossless",
        launcher[0].Label == "cmd.exe" && launcher[0].Args is null &&
        launcher[1].Args == "$F" && launcher[1].WorkDir is null &&
        launcher[2].Args is null && launcher[2].WorkDir == @"D:\My Work" &&
        launcher[3].Label == "a|b" && launcher[3].Args == @"x|y \| z");

    var badNotes = new List<string>();
    var bad = FilerConfig.ParsePlainMenu("""
        A | C:\a
        broken
        B | 名前 | C:\b | 余分
        C | C:\c
        """, notes: badNotes);
    var badAssocNotes = new List<string>();
    var assocs = FilerConfig.ParseAssocs("""
        jpg,png | Enter | C:\tools\view.exe | $F\|x
        txt | Nope | C:\tools\editor.exe
        * | V | @view
        """, badAssocNotes);
    Check("one broken txt line keeps the rest and reports its line number",
        bad.Select(x => x.Key).SequenceEqual(new[] { "A", "C" }) &&
        badNotes.Any(x => x.StartsWith("jump.txt:2:")) &&
        badNotes.Any(x => x.StartsWith("jump.txt:3:")) &&
        assocs.Count == 2 && assocs[0].Args == "$F|x" &&
        badAssocNotes.Single().StartsWith("assoc.txt:2:"));
}


// --- 多国語 ---
{
    static string[] Placeholders(string text) =>
        System.Text.RegularExpressions.Regex.Matches(text, @"\{\d+(?::[^}]+)?\}")
            .Select(m => m.Value).OrderBy(x => x).ToArray();
    var ja = L.Catalog("ja");
    Check("13 languages, same keys, no empty text",
        L.Codes.Length == 13 && L.Codes.Distinct().Count() == 13 &&
        L.Codes.All(c => L.Catalog(c).Keys.OrderBy(x => x)
                .SequenceEqual(ja.Keys.OrderBy(x => x)) &&
            L.Catalog(c).Values.All(v => !string.IsNullOrWhiteSpace(v))));
    Check("placeholders match japanese in every language",
        L.Codes.All(c => ja.All(kv =>
            Placeholders(L.Catalog(c)[kv.Key]).SequenceEqual(Placeholders(kv.Value)))));
    Check("language automatic, explicit and english fallback",
        L.Resolve(null, "ja-JP") == "ja" && L.Resolve(null, "de-DE") == "de" &&
        L.Resolve(null, "zh-TW") == "zh" && L.Resolve(null, "ru-RU") == "en" &&
        L.Resolve("fr", "ja-JP") == "fr" && L.Resolve("pt_BR", "ja-JP") == "pt" &&
        L.Resolve("unknown", "ja-JP") == "en" && L.Resolve("", null) == "en");
    Check("japanese wording stays as before",
        ja["copy"] == "コピー" && ja["deleteHint"].StartsWith("Y: 完全削除") &&
        ja["overwriteTitle"] == "上書き確認" &&
        ja["keysPlain"].Contains("\nC   ") && ja["emptyMenu"] == "（空）");
    var safety = new[]
    {
        ("deletePermanentButton", "Y"), ("deleteRecycleButton", "R"),
        ("deleteCancelButton", "N"), ("conflictNewer", "T"),
        ("conflictLarger", "S"), ("conflictOverwrite", "V"),
        ("conflictRenameIncoming", "N"), ("conflictRenameExisting", "R"),
        ("conflictSkip", "K"), ("nameAutomatic", "B"), ("nameManual", "M"),
        ("sameSetting", "A"), ("everyTime", "E"),
    };
    Check("safety dialog keys stay visible in every language",
        L.Codes.All(c => safety.All(x => L.Catalog(c)[x.Item1].Contains(x.Item2)) &&
            new[] { "C", "M", "J" }.All(k => L.Catalog(c)["keysPlain"].Contains(k))));
    L.Use("de");
    var german = L.T("copy");
    L.Use("ar");
    var rtl = L.IsRightToLeft;
    L.Use("ja");
    Check("explicit language switch and arabic rtl flag",
        german.Length > 0 && rtl && !L.IsRightToLeft && L.T("copy") == "コピー");
}

// --- 上部・右下のファイル情報 ---
{
    L.Use("ja");
    var hs = Snap(E("a.mp3", size: 4_698_446), E("b.txt", size: 152),
        E("dir", dir: true, size: 999_999), E("c.mp3", size: 1_000));
    var hd = FilerCore.BuildDisplay(hs, new ViewOptions(Wildcard: "*.txt"),
        null, 0, new[] { "/x/a.mp3", "/x/b.txt", "/x/dir" });
    var h = FilerCore.SummarizeHeader(hs, hd);
    Check("header marks include hidden, folder counted without recursive size",
        h.MarkedCount == 3 && h.MarkedFileBytes == 4_698_598 && h.MarkedFolders == 1 &&
        h.VisibleCount == 2 && h.TotalCount == 4 && h.VisibleFileBytes == 152 &&
        FilerCore.FormatMarkedHeader(h) == "[マーク 3 = 4,698 kB + フォルダ 1]");
    var none = FilerCore.SummarizeHeader(hs,
        FilerCore.BuildDisplay(hs, new ViewOptions(), null, 0, null));
    Check("header zero marks and visible file total",
        none.MarkedCount == 0 && FilerCore.FormatMarkedHeader(none) == "[マーク 0 = 0 B]" &&
        none.VisibleCount == 4 && none.VisibleFileBytes == 4_699_598);
    var gone = FilerCore.SummarizeHeader(Snap(E("b.txt", size: 152)),
        FilerCore.BuildDisplay(Snap(E("b.txt", size: 152)), new ViewOptions(),
            null, 0, new[] { "/x/a.mp3", "/x/b.txt" }));
    Check("header dropped deleted mark", gone.MarkedCount == 1 && gone.MarkedFileBytes == 152);
    Check("header byte units are decimal and truncated",
        FilerCore.FormatHeaderBytes(999) == "999 B" &&
        FilerCore.FormatHeaderBytes(12_691_463) == "12,691 kB" &&
        FilerCore.FormatHeaderBytes(100_000_000) == "100 MB" &&
        FilerCore.FormatHeaderBytes(746_330_000_000) == "746 GB" &&
        FilerCore.FormatHeaderBytes(-5) == "0 B");
    Check("header free percent is free, not used",
        FilerCore.FormatFreeHeader(746_330_000_000, 4_000_000_000_000) ==
            "空き 746 GB / 4,000 GB (18%)" &&
        FilerCore.FormatFreeHeader(null, 4_000) == "" &&
        FilerCore.FormatFreeHeader(2_000, 0) == "空き 2 kB");
    var hugeSnap = Snap(E("h1", size: long.MaxValue - 10), E("h2", size: 100));
    var huge = FilerCore.SummarizeHeader(hugeSnap, new DisplayState(
        hugeSnap.Items, 0, new HashSet<string> { "/x/h1", "/x/h2" }));
    Check("header totals saturate instead of overflowing",
        huge.MarkedFileBytes == long.MaxValue && huge.VisibleFileBytes == long.MaxValue);
    var file = new FileEntry("a.mp3", "/x/a.mp3", false, 4_698_446,
        new DateTime(2026, 10, 9, 1, 52, 54), FileAttributes.Archive);
    var folder = new FileEntry("dir", "/x/dir", true, 999,
        new DateTime(2026, 10, 8, 1, 48, 1),
        FileAttributes.Directory | FileAttributes.ReadOnly);
    Check("selected file exact bytes date attributes",
        FilerCore.FormatSelectedDetails(file) == "4,698,446 B  2026-10-09 01:52:54  ---A-");
    Check("selected folder parent and empty do not invent size",
        FilerCore.FormatSelectedDetails(folder) == "<DIR>  2026-10-08 01:48:01  --D-R" &&
        FilerCore.FormatSelectedDetails(FilerCore.ParentEntry("/", 12_691_463,
            new DateTime(2026, 10, 8, 1, 48, 1), FileAttributes.Directory))
            == "<DIR>  2026-10-08 01:48:01  --D--" &&
        FilerCore.FormatSelectedDetails(null) == "");
    L.Use("de");
    var germanBytes = FilerCore.FormatHeaderBytes(12_691_463);
    L.Use("ja");
    Check("header number separators follow language", germanBytes == "12.691 kB");
}

// --- Home / Ctrl+A トグル ---
{
    var ts = Snap(E("a.txt"), E("b.mp3"), E("dir", dir: true));
    var td = FilerCore.BuildDisplay(ts, new ViewOptions(), null, 0, new[] { "/x/dir" });
    var m = FilerCore.ToggleVisibleMarks(td, filesOnly: true);
    Check("Home marks files only and keeps folder mark",
        m.SetEquals(new[] { "/x/a.txt", "/x/b.mp3", "/x/dir" }));
    m = FilerCore.ToggleVisibleMarks(td with { Marks = m }, filesOnly: true);
    Check("Home again clears files only", m.SetEquals(new[] { "/x/dir" }));
    var togglePartial = FilerCore.ToggleVisibleMarks(
        td with { Marks = new HashSet<string> { "/x/a.txt" } }, filesOnly: false);
    Check("Ctrl+A togglePartial marks everything except parent",
        togglePartial.SetEquals(new[] { "/x/a.txt", "/x/b.mp3", "/x/dir" }));
    Check("Ctrl+A again clears everything",
        FilerCore.ToggleVisibleMarks(td with { Marks = togglePartial }, filesOnly: false).Count == 0);
    var toggleFiltered = FilerCore.BuildDisplay(ts, new ViewOptions(Wildcard: "*.txt"),
        null, 0, new[] { "/x/a.txt", "/x/b.mp3", "/x/dir" });
    Check("toggle under filter touches visible targets only",
        FilerCore.ToggleVisibleMarks(toggleFiltered, filesOnly: false)
            .SetEquals(new[] { "/x/b.mp3" }));
    Check("shift reverse remains individual",
        FilerCore.ToggleVisibleMarks(td with { Marks = new HashSet<string> { "/x/a.txt", "/x/dir" } },
            filesOnly: true, reverse: true).SetEquals(new[] { "/x/b.mp3", "/x/dir" }) &&
        FilerCore.ToggleVisibleMarks(td with { Marks = new HashSet<string> { "/x/a.txt" } },
            filesOnly: false, reverse: true).SetEquals(new[] { "/x/b.mp3", "/x/dir" }));
}

// --- フォルダー選択窓の大きさ（解析・収め直し・保存。実窓はWindows実機のみ） ---
{
    var pickerPrimary = new WindowRect(0, 0, 1920, 1040);
    var pickerLeft = new WindowRect(-1920, 0, 1920, 1040);
    Check("picker first size is the old slightly smaller default",
        FolderPickerWindow.DefaultSize(1100, 760) == new WindowRect(0, 0, 1020, 700) &&
        FolderPickerWindow.DefaultSize(900, 640) == new WindowRect(0, 0, 820, 580) &&
        FolderPickerWindow.DefaultSize(3000, 2000) == new WindowRect(0, 0, 1400, 950) &&
        FolderPickerWindow.DefaultSize(400, 300) == new WindowRect(0, 0, 820, 560));
    // 自分で既定より小さく・大きくした大きさに、初回の下限・上限を掛けない
    Check("picker saved size is kept, not pulled back to the default range",
        FolderPickerWindow.Restore(
            WindowPlacement.Format(new SavedWindowPlacement(
                new WindowRect(100, 50, 700, 500), false)),
            new[] { pickerPrimary }) == new WindowRect(100, 50, 700, 500) &&
        FolderPickerWindow.Restore(
            WindowPlacement.Format(new SavedWindowPlacement(
                new WindowRect(10, 10, 1800, 1000), false)),
            new[] { pickerPrimary }) == new WindowRect(10, 10, 1800, 1000));
    Check("picker on a removed monitor comes back into view, size kept",
        FolderPickerWindow.Restore(
            WindowPlacement.Format(new SavedWindowPlacement(
                new WindowRect(-1500, 50, 700, 500), false)),
            new[] { pickerPrimary, pickerLeft }) == new WindowRect(-1500, 50, 700, 500) &&
        FolderPickerWindow.Restore(
            WindowPlacement.Format(new SavedWindowPlacement(
                new WindowRect(-1500, 50, 700, 500), false)),
            new[] { pickerPrimary }) == new WindowRect(0, 50, 700, 500));
    Check("picker tiny, huge and small work area stay sane",
        FolderPickerWindow.Restore("x=100\ny=100\nwidth=10\nheight=10",
            new[] { pickerPrimary }) == new WindowRect(100, 100,
                WindowPlacement.MinWidth, WindowPlacement.MinHeight) &&
        FolderPickerWindow.Restore("x=0\ny=0\nwidth=9000\nheight=9000",
            new[] { pickerPrimary }) == new WindowRect(0, 0, 1920, 1040) &&
        FolderPickerWindow.Restore("x=0\ny=0\nwidth=700\nheight=500",
            new[] { new WindowRect(0, 0, 300, 200) }) == new WindowRect(0, 0, 300, 200));
    Check("broken picker state is just no state",
        FolderPickerWindow.Restore(null, new[] { pickerPrimary }) is null &&
        FolderPickerWindow.Restore("", new[] { pickerPrimary }) is null &&
        FolderPickerWindow.Restore("x=abc\ny=1\nwidth=700\nheight=500",
            new[] { pickerPrimary }) is null &&
        FolderPickerWindow.Restore("x=1\ny=2\nwidth=0\nheight=500",
            new[] { pickerPrimary }) is null &&
        FolderPickerWindow.Restore("x=1\ny=2\nwidth=700",
            new[] { pickerPrimary }) is null);
    var normal = new NormalWindowBounds();
    normal.Observe(new WindowRect(100, 50, 700, 500), normal: true);
    normal.Observe(new WindowRect(0, 0, 1920, 1040), normal: false);   // 最大化中
    normal.Observe(new WindowRect(-32000, -32000, 160, 28), normal: false); // 最小化中
    normal.Observe(new WindowRect(100, 50, 0, 0), normal: true);
    var keptNormal = normal.Current;
    normal.Observe(new WindowRect(120, 60, 900, 640), normal: true);
    Check("maximized and minimized bounds never destroy the normal picker size",
        keptNormal == new WindowRect(100, 50, 700, 500) &&
        normal.Current == new WindowRect(120, 60, 900, 640));

    var pickerStateDir = Path.Combine(Path.GetTempPath(),
        "remujp-picker-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(pickerStateDir);
    try
    {
        // 主窓の window.txt は、選択窓の保存で中身も書式も触らない
        var mainText = WindowPlacement.Format(
            new SavedWindowPlacement(new WindowRect(5, 6, 1100, 760), true));
        ConfigFiles.Ensure(pickerStateDir);
        File.WriteAllText(ConfigFiles.PathFor(pickerStateDir, "window.txt"), mainText);
        Check("picker size roundtrip leaves window.txt untouched",
            FolderPickerWindow.Load(pickerStateDir, new[] { pickerPrimary }) is null &&
            FolderPickerWindow.Save(pickerStateDir, new WindowRect(100, 50, 700, 500)) &&
            FolderPickerWindow.Load(pickerStateDir, new[] { pickerPrimary })
                == new WindowRect(100, 50, 700, 500) &&
            File.ReadAllText(ConfigFiles.PathFor(pickerStateDir, "window.txt")) == mainText &&
            WindowPlacement.Parse(mainText)
                == new SavedWindowPlacement(new WindowRect(5, 6, 1100, 760), true));
        Check("picker last save wins",
            FolderPickerWindow.Save(pickerStateDir, new WindowRect(200, 80, 1200, 800)) &&
            FolderPickerWindow.Load(pickerStateDir, new[] { pickerPrimary })
                == new WindowRect(200, 80, 1200, 800));
        File.WriteAllText(ConfigFiles.PathFor(pickerStateDir, FolderPickerWindow.FileName),
            "garbage\nwidth=\0");
        Check("broken picker file falls back to no state",
            FolderPickerWindow.Load(pickerStateDir, new[] { pickerPrimary }) is null);
        // 書けない場所（フォルダのつもりがファイル）でも例外にしない
        var notDir = Path.Combine(pickerStateDir, "a-file");
        File.WriteAllText(notDir, "x");
        Check("unwritable picker state does not block",
            !FolderPickerWindow.Save(notDir, new WindowRect(0, 0, 700, 500)) &&
            FolderPickerWindow.Load(notDir, new[] { pickerPrimary }) is null &&
            !FolderPickerWindow.Save(pickerStateDir, new WindowRect(0, 0, 0, 500)));
    }
    finally { try { Directory.Delete(pickerStateDir, recursive: true); } catch { } }
}

// --- 検索結果窓の大きさ（解析・収め直し・保存。実窓はWindows実機のみ） ---
{
    var searchPrimary = new WindowRect(0, 0, 1920, 1040);
    Check("search results first size is the old fixed size",
        SearchResultsWindowPlacement.DefaultBounds == new WindowRect(0, 0, 820, 520));
    Check("search results saved size is kept as saved",
        SearchResultsWindowPlacement.Restore(
            WindowPlacement.Format(new SavedWindowPlacement(
                new WindowRect(120, 60, 640, 400), false)),
            new[] { searchPrimary }) == new WindowRect(120, 60, 640, 400) &&
        SearchResultsWindowPlacement.Restore(
            WindowPlacement.Format(new SavedWindowPlacement(
                new WindowRect(10, 10, 1800, 1000), false)),
            new[] { searchPrimary }) == new WindowRect(10, 10, 1800, 1000));
    Check("broken search results state is just no state",
        SearchResultsWindowPlacement.Restore(null, new[] { searchPrimary }) is null &&
        SearchResultsWindowPlacement.Restore("x=abc\ny=1\nwidth=700\nheight=500",
            new[] { searchPrimary }) is null);
    var searchStateDir = Path.Combine(Path.GetTempPath(),
        "remujp-searchwin-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(searchStateDir);
    try
    {
        // 主窓・行き先窓の状態ファイルとは別のファイルに書く
        Check("search results size roundtrip uses its own file",
            SearchResultsWindowPlacement.Load(searchStateDir, new[] { searchPrimary }) is null &&
            SearchResultsWindowPlacement.Save(searchStateDir, new WindowRect(90, 40, 900, 600)) &&
            SearchResultsWindowPlacement.Load(searchStateDir, new[] { searchPrimary })
                == new WindowRect(90, 40, 900, 600) &&
            File.Exists(ConfigFiles.PathFor(searchStateDir,
                SearchResultsWindowPlacement.FileName)) &&
            !File.Exists(ConfigFiles.PathFor(searchStateDir, "window.txt")) &&
            !File.Exists(ConfigFiles.PathFor(searchStateDir, "window-picker.txt")));
        Check("search results save rejects empty bounds",
            !SearchResultsWindowPlacement.Save(searchStateDir, new WindowRect(0, 0, 0, 500)));
    }
    finally { try { Directory.Delete(searchStateDir, recursive: true); } catch { } }
}

// --- 全窓の位置記憶（2026-12-19の原則: 窓は全部覚える） ---
// v0.1.54で残りの窓・ダイアログも1窓1ファイル（window-*.txt）で
// 同じ読み書き（WindowStateFile）へ寄せた。ここでは共通部の往復と、
// FileNames に載った窓ファイル全部が実際に使えることを確かめる。
{
    var stateDir = Path.Combine(Path.GetTempPath(),
        "remujp-allwindows-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(stateDir);
    var allWinPrimary = new WindowRect(0, 0, 1920, 1040);
    try
    {
        var windowNames = ConfigFiles.FileNames
            .Where(n => n.StartsWith("window-")).ToArray();
        Check("every window has its own state file name",
            windowNames.Length == 20 &&
            windowNames.Distinct().Count() == windowNames.Length,
            string.Join(" | ", windowNames));
        Check("window state file roundtrips for every window",
            windowNames.All(n =>
                WindowStateFile.Load(stateDir, n, new[] { allWinPrimary }) is null &&
                WindowStateFile.Save(stateDir, n, new WindowRect(120, 90, 800, 600)) &&
                WindowStateFile.Load(stateDir, n, new[] { allWinPrimary })
                    == new WindowRect(120, 90, 800, 600) &&
                File.Exists(ConfigFiles.PathFor(stateDir, n))));
        Check("window state file rejects empty bounds and broken text",
            !WindowStateFile.Save(stateDir, "window-progress.txt",
                new WindowRect(0, 0, 0, 400)) &&
            WindowStateFile.Load(stateDir, "window-no-such.txt",
                new[] { allWinPrimary }) is null);
        File.WriteAllText(ConfigFiles.PathFor(stateDir, "window-progress.txt"),
            "x=abc\ny=1\nwidth=700\nheight=500");
        Check("broken window state is just no state",
            WindowStateFile.Load(stateDir, "window-progress.txt",
                new[] { allWinPrimary }) is null);
        // 画面外の保存は、見える作業領域へ寄せて返る（主窓と同じ収め直し）
        WindowStateFile.Save(stateDir, "window-progress.txt",
            new WindowRect(5000, 90, 800, 600));
        Check("off-screen window state is fitted into the work area",
            WindowStateFile.Load(stateDir, "window-progress.txt",
                new[] { allWinPrimary }) is { } fitted &&
            fitted.X >= 0 && fitted.Right <= allWinPrimary.Right &&
            fitted.Y >= 0 && fitted.Bottom <= allWinPrimary.Bottom);
    }
    finally { try { Directory.Delete(stateDir, recursive: true); } catch { } }
}

// --- 統合確認の前回選択と、入れ子の確認窓配置（実窓はWindows実機のみ） ---
{
    var first = new MergeConfirmationAnswer(MergeConfirmationState.Parse(null));
    Check("merge first choice is Y and Enter uses it",
        first.Selected && first.TryKey('\r') && first.Result && first.Remember);
    var rememberedNo = new MergeConfirmationAnswer(MergeConfirmationState.Parse("merge=0\n"));
    Check("merge remembered N is selected and Enter uses it",
        !rememberedNo.Selected && rememberedNo.TryKey('\r') &&
        !rememberedNo.Result && rememberedNo.Remember);
    var explicitYes = new MergeConfirmationAnswer(false);
    var explicitNo = new MergeConfirmationAnswer(true);
    Check("merge Y and N decide at once and are remembered",
        explicitYes.TryKey('y') && explicitYes.Result && explicitYes.Remember &&
        explicitNo.TryKey('n') && !explicitNo.Result && explicitNo.Remember &&
        !explicitYes.TryKey('N') && explicitYes.Result); // 最初の答えだけ
    var escaped = new MergeConfirmationAnswer(true);
    var closed = new MergeConfirmationAnswer(true);
    Check("merge Esc and close decline only this time",
        escaped.TryKey('\x1b') && !escaped.Result && !escaped.Remember &&
        closed.Value is null && !closed.Result && !closed.Remember &&
        !new MergeConfirmationAnswer(true).TryKey('x'));
    Check("merge broken state falls back to first Y",
        MergeConfirmationState.Parse("") && MergeConfirmationState.Parse("garbage") &&
        MergeConfirmationState.Parse("merge=maybe") &&
        MergeConfirmationState.Parse("# note\nmerge=1") &&
        !MergeConfirmationState.Parse("merge = 0"));
    Check("merge keys stay visible in every language",
        L.Codes.All(c => L.Catalog(c)["mergeYesButton"].Contains("Y") &&
            L.Catalog(c)["mergeNoButton"].Contains("N") &&
            L.Catalog(c)["mergeHint"].Contains("Enter") &&
            L.Catalog(c)["mergeHint"].Contains("Esc")));

    var mergeStateDir = Path.Combine(Path.GetTempPath(),
        "remujp-merge-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(mergeStateDir);
    try
    {
        var windowText = WindowPlacement.Format(
            new SavedWindowPlacement(new WindowRect(5, 6, 1100, 760), false));
        ConfigFiles.Ensure(mergeStateDir);
        File.WriteAllText(ConfigFiles.PathFor(mergeStateDir, "window.txt"), windowText);
        Check("merge choice roundtrip is separate from window state",
            MergeConfirmationState.Load(mergeStateDir) &&
            MergeConfirmationState.Save(mergeStateDir, false) &&
            !MergeConfirmationState.Load(mergeStateDir) &&
            MergeConfirmationState.Save(mergeStateDir, true) &&
            MergeConfirmationState.Load(mergeStateDir) &&
            File.ReadAllText(ConfigFiles.PathFor(mergeStateDir, "window.txt")) == windowText);
        File.WriteAllText(ConfigFiles.PathFor(mergeStateDir, MergeConfirmationState.FileName),
            "garbage\0");
        var mergeNotDir = Path.Combine(mergeStateDir, "a-file");
        File.WriteAllText(mergeNotDir, "x");
        Check("broken or unwritable merge state does not block",
            MergeConfirmationState.Load(mergeStateDir) &&
            !MergeConfirmationState.Save(mergeNotDir, false) &&
            MergeConfirmationState.Load(mergeNotDir));
    }
    finally { try { Directory.Delete(mergeStateDir, recursive: true); } catch { } }

    var nestedPrimary = new WindowRect(0, 0, 1920, 1040);
    var nestedLeft = new WindowRect(-1920, 0, 1920, 1040);
    Check("nested prompt is offset from the progress window, parent strip visible",
        NestedWindowPlacement.Place(new WindowRect(345, 338, 966, 513),
            780, 470, new[] { nestedPrimary }) == new WindowRect(401, 394, 780, 470));
    Check("nested prompt flips its offset at the right and bottom edges",
        NestedWindowPlacement.Place(new WindowRect(1180, 100, 700, 500),
            780, 470, new[] { nestedPrimary }) == new WindowRect(1124, 156, 780, 470) &&
        NestedWindowPlacement.Place(new WindowRect(100, 600, 900, 430),
            780, 470, new[] { nestedPrimary }) == new WindowRect(156, 544, 780, 470));
    var corner = NestedWindowPlacement.Place(new WindowRect(1700, 850, 220, 190),
        780, 470, new[] { nestedPrimary });
    Check("nested prompt in a corner stays wholly in the work area",
        corner == new WindowRect(1140, 570, 780, 470) &&
        corner.X >= 0 && corner.Y >= 0 && corner.Right <= 1920 && corner.Bottom <= 1040);
    Check("nested prompt follows the owner monitor and fits a small work area",
        NestedWindowPlacement.Place(new WindowRect(-1500, 100, 900, 500),
            780, 470, new[] { nestedPrimary, nestedLeft })
            == new WindowRect(-1444, 156, 780, 470) &&
        NestedWindowPlacement.Place(new WindowRect(0, 0, 300, 200),
            900, 700, new[] { new WindowRect(0, 0, 300, 200) })
            == new WindowRect(0, 0, 300, 200) &&
        NestedWindowPlacement.Place(new WindowRect(10, 20, 900, 500),
            780, 470, Array.Empty<WindowRect>()) == new WindowRect(66, 76, 780, 470));
}

// --- 黒い入れ子メニューの色と矢印（実窓はWindows実機のみ） ---
{
    Check("menu backgrounds are all dark, no system white",
        MenuTheme.Background == Color.Black &&
        MenuTheme.BackgroundFor(dropDown: true) == Color.Black &&
        MenuTheme.BackgroundFor(dropDown: false) == Color.FromArgb(45, 45, 45) &&
        MenuTheme.BackgroundColors.All(c => c.A == 255 &&
            Math.Max(c.R, Math.Max(c.G, c.B)) <= 90));
    var normal = MenuTheme.Item(enabled: true, selected: false);
    var selected = MenuTheme.Item(enabled: true, selected: true);
    var bar = MenuTheme.Item(enabled: true, selected: false, dropDown: false);
    Check("menu normal and selected rows match the black list and its cursor",
        normal == new MenuItemColors(Color.Black, Color.White, Color.Yellow,
            Color.Aqua, null) &&
        selected.Background == Color.FromArgb(40, 40, 90) &&
        selected.Text == Color.White && selected.Key == Color.Yellow &&
        selected.Arrow == Color.Aqua && selected.Border == Color.Aqua &&
        bar.Background == MenuTheme.BarBackground && bar.Border is null);
    Check("menu disabled row never takes the selected color",
        MenuTheme.Item(enabled: false, selected: false) ==
            MenuTheme.Item(enabled: false, selected: true) &&
        MenuTheme.Item(enabled: false, selected: true) is
            { Background: var disabledBack, Text: var disabledText,
              Key: var disabledKey, Arrow: var disabledArrow, Border: null } &&
        disabledBack == Color.Black && disabledText == Color.Gray &&
        disabledKey == Color.Gray && disabledArrow == Color.Gray);

    static double Contrast(Color a, Color b)
    {
        static double Luminance(Color c)
        {
            static double Channel(byte v)
            {
                var s = v / 255.0;
                return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) +
                0.0722 * Channel(c.B);
        }
        var (hi, lo) = Luminance(a) >= Luminance(b)
            ? (Luminance(a), Luminance(b)) : (Luminance(b), Luminance(a));
        return (hi + 0.05) / (lo + 0.05);
    }
    Check("menu text key arrow and disabled text stay readable on dark",
        Contrast(normal.Text, normal.Background) > 12 &&
        Contrast(normal.Key, normal.Background) > 12 &&
        Contrast(selected.Text, selected.Background) > 7 &&
        Contrast(selected.Key, selected.Background) > 7 &&
        Contrast(selected.Arrow, selected.Background) > 7 &&
        Contrast(MenuTheme.Disabled, MenuTheme.Background) > 4.5 &&
        Contrast(MenuTheme.Border, MenuTheme.Background) > 4.5);
    Check("menu key color is only the leading underlined key",
        MenuTheme.LeadingMnemonic(NestedMenu.Text(
            new MenuDef("T", "束", Children: new[] { new MenuDef("A", "中", "/x") }))) == "&T" &&
        MenuTheme.LeadingMnemonic(NestedMenu.Text(new MenuDef("1", "数字", "/x"))) == "&1" &&
        MenuTheme.LeadingMnemonic(NestedMenu.Text(new MenuDef("", "キーなし", "/x"))) is null &&
        MenuTheme.LeadingMnemonic(NestedMenu.Text(new MenuDef("AB", "複数", "/x"))) is null &&
        MenuTheme.LeadingMnemonic(NestedMenu.Text(new MenuDef("&", "記号", "/x"))) is null &&
        MenuTheme.LeadingMnemonic("A&&B") is null &&
        MenuTheme.LeadingMnemonic("&") is null &&
        MenuTheme.LeadingMnemonic(null) is null);

    var arrowBounds = new Rectangle(10, 20, 16, 18);
    var arrows = Enum.GetValues<MenuArrow>()
        .ToDictionary(x => x, x => MenuTheme.ArrowPoints(arrowBounds, x));
    Check("menu group and scroll arrows point the right way inside their box",
        arrows.Values.All(points => points.Length == 3 && points.All(p =>
            p.X >= arrowBounds.Left && p.X < arrowBounds.Right &&
            p.Y >= arrowBounds.Top && p.Y < arrowBounds.Bottom)) &&
        arrows[MenuArrow.Right][1].X > arrows[MenuArrow.Right][0].X &&
        arrows[MenuArrow.Left][0].X < arrows[MenuArrow.Left][1].X &&
        arrows[MenuArrow.Up][0].Y < arrows[MenuArrow.Up][1].Y &&
        arrows[MenuArrow.Down][2].Y > arrows[MenuArrow.Down][0].Y);
    Check("menu arrows survive tiny and empty boxes",
        MenuTheme.ArrowPoints(new Rectangle(0, 0, 3, 3), MenuArrow.Right).Length == 3 &&
        MenuTheme.ArrowPoints(new Rectangle(0, 0, 1, 1), MenuArrow.Down).Length == 3 &&
        MenuTheme.ArrowPoints(Rectangle.Empty, MenuArrow.Up).Length == 0 &&
        MenuTheme.ArrowPoints(new Rectangle(0, 0, 0, 16), MenuArrow.Left).Length == 0);
}

// --- 選ばれたアイコン（黒地に水色R＋黄色＞）のICO ---
{
    static string? FindIcon()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "src", "REMUJP", "REMUJP.ico");
                if (File.Exists(candidate)) return candidate;
            }
        return null;
    }

    var iconPath = FindIcon();
    var icon = iconPath is null ? Array.Empty<byte>() : File.ReadAllBytes(iconPath);
    var count = icon.Length >= 6 ? BitConverter.ToUInt16(icon, 4) : 0;
    var entries = Enumerable.Range(0, count)
        .Where(i => icon.Length >= 6 + (i + 1) * 16)
        .Select(i =>
        {
            var at = 6 + i * 16;
            return (Width: icon[at] == 0 ? 256 : icon[at],
                Height: icon[at + 1] == 0 ? 256 : icon[at + 1],
                Bits: BitConverter.ToUInt16(icon, at + 6),
                Size: BitConverter.ToInt32(icon, at + 8),
                Offset: BitConverter.ToInt32(icon, at + 12));
        }).ToArray();
    Check("icon ico carries 16 to 256 px square png images",
        icon.Length > 6 && BitConverter.ToUInt16(icon, 0) == 0 &&
        BitConverter.ToUInt16(icon, 2) == 1 &&
        entries.Select(x => x.Width).Order().SequenceEqual(
            new[] { 16, 24, 32, 48, 64, 128, 256 }) &&
        entries.All(x => x.Width == x.Height && x.Bits == 32 && x.Size > 8 &&
            x.Offset >= 6 + count * 16 && x.Offset + x.Size <= icon.Length &&
            icon.AsSpan(x.Offset, 8).SequenceEqual(
                new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })));
}

// --- 並べ方・分類・色・表示設定（合成データだけ） ---
{
    var settings = new DisplaySettings();
    var items = new[]
    {
        E("normal.bin"), E("b.zip"), E("a.zip"), E("tool.exe"),
        E("folder", dir: true, attrs: FileAttributes.Directory),
        E("old.tmp"), E("hidden.zip", attrs: FileAttributes.Hidden),
        E("system.bin", attrs: FileAttributes.System),
        E("locked.bin", attrs: FileAttributes.ReadOnly),
        E("index.lst"), E("help.hlp"),
    };
    var snapSort = new FolderSnapshot("/example/sub", items, null, null,
        DateTime.Now, "/example");
    DisplayState Sorted(DisplaySettings x, string? cursor = null,
        string? wildcard = null, IEnumerable<string>? marks = null) =>
        FilerCore.BuildDisplay(snapSort,
            new ViewOptions(Wildcard: wildcard, Settings: x), cursor, 0, marks);

    Check("default frames: system hidden readonly folder archive program normal tmp",
        Sorted(settings).Items.Skip(1).Select(x => x.Name).SequenceEqual(new[]
        {
            "system.bin", "hidden.zip", "locked.bin", "folder", "a.zip", "b.zip",
            "tool.exe", "index.lst", "help.hlp", "normal.bin", "old.tmp",
        }) && Sorted(settings).Items[0].IsParent);
    var folderFirst = settings.Clone();
    folderFirst.AttributeOrder = AttributeOrder.DirectoryFirst;
    Check("legacy directory-first cannot move fixed frames",
        Sorted(folderFirst).Items.Skip(1).Take(4).Select(x => x.Name)
            .SequenceEqual(new[] { "system.bin", "hidden.zip", "locked.bin", "folder" }));
    var mixed = settings.Clone();
    mixed.FolderFirst = false;
    Check("folder first off keeps category frames, folder mixes with normal files",
        Sorted(mixed).Items[0].IsParent &&
        Sorted(mixed).Items.Skip(1).Select(x => x.Name).SequenceEqual(new[]
        {
            "system.bin", "hidden.zip", "locked.bin", "a.zip", "b.zip",
            "tool.exe", "index.lst", "help.hlp", "folder", "normal.bin", "old.tmp",
        }));
    Check("folder first off incremental candidates follow display order",
        FilerCore.IncrementalMatch(Sorted(mixed).Items, "f") == 9);
    var mixedDesc = mixed.Clone();
    mixedDesc.Descending = true;
    Check("folder first off descending keeps frame order, reverses inside frames",
        Sorted(mixedDesc).Items[0].IsParent &&
        Sorted(mixedDesc).Items.Skip(1).Select(x => x.Name).SequenceEqual(new[]
        {
            "system.bin", "hidden.zip", "locked.bin", "b.zip", "a.zip",
            "tool.exe", "index.lst", "help.hlp", "normal.bin", "folder", "old.tmp",
        }));
    var categoriesOff = settings.Clone();
    categoriesOff.Classification = false;
    Check("classification off keeps only folders first",
        Sorted(categoriesOff).Items.Skip(1).Select(x => x.Name).SequenceEqual(new[]
        {
            "folder", "a.zip", "b.zip", "help.hlp", "hidden.zip", "index.lst",
            "locked.bin", "normal.bin", "old.tmp", "system.bin", "tool.exe",
        }));
    var bothOff = mixed.Clone();
    bothOff.Classification = false;
    Check("both switches off is the whole name order, parent stays",
        Sorted(bothOff).Items[0].IsParent &&
        Sorted(bothOff).Items.Skip(1).Select(x => x.Name).SequenceEqual(new[]
        {
            "a.zip", "b.zip", "folder", "help.hlp", "hidden.zip", "index.lst",
            "locked.bin", "normal.bin", "old.tmp", "system.bin", "tool.exe",
        }));
    bothOff.Descending = true;
    Check("both switches off descending reverses the whole order after parent",
        Sorted(bothOff).Items[0].IsParent &&
        Sorted(bothOff).Items[1].Name == "tool.exe" &&
        Sorted(bothOff).Items[^1].Name == "a.zip");
    var mixedFrames = mixed.Clone();
    mixedFrames.Sort = SortKind.Attributes;
    Check("categories only with folder first off still mixes normal folders",
        Sorted(mixedFrames).Items.Skip(1).Take(4).Select(x => x.Name)
            .SequenceEqual(new[] { "system.bin", "hidden.zip", "locked.bin", "a.zip" }));
    var categoriesOnlyOff = categoriesOff.Clone();
    categoriesOnlyOff.Sort = SortKind.Attributes;
    Check("categories only uses categories even if the switch is off",
        Sorted(categoriesOnlyOff).Items.Skip(1).Take(4).Select(x => x.Name)
            .SequenceEqual(new[] { "system.bin", "hidden.zip", "locked.bin", "folder" }));
    Check("folder first off keeps cursor and marks",
        Sorted(mixed, "/x/folder", null, new[] { "/x/a.zip" })
            is { Current.Name: "folder", Marks.Count: 1 });
    Check("old display.txt without the switches keeps both on",
        DisplaySettings.Parse("sort=name\nframe_order=2\n")
            is { FolderFirst: true, Classification: true });
    Check("both switches round-trip and sort rewrite preserves them",
        DisplaySettings.Parse(bothOff.Serialize())
            is { FolderFirst: false, Classification: false } &&
        DisplaySettings.RewriteSort(bothOff.Serialize(), SortKind.Date, true)
            is var rewrittenSwitches &&
        rewrittenSwitches.Contains("folder_first=false") &&
        rewrittenSwitches.Contains("classification=false"));

    // 分類枠と通常項目だけの合成。フォルダ優先を切っても読み取り
    // 専用とプログラムは前に残り、通常フォルダは通常ファイルと
    // 名前・日時・サイズ・拡張子のどれでも同じ場所で混ざる。
    var switchItems = new[]
    {
        E("zzz.exe", size: 999, day: 28),
        E("adir", dir: true, size: 0, day: 2, attrs: FileAttributes.Directory),
        E("b.txt", size: 20, day: 3),
        E("cdir", dir: true, size: 0, day: 4, attrs: FileAttributes.Directory),
        E("d.dat", size: 10, day: 5),
        E("qlocked.txt", size: 30, day: 6, attrs: FileAttributes.ReadOnly),
    };
    var switchSnap = new FolderSnapshot("/example/switches", switchItems, null,
        null, DateTime.Now, "/example");
    string[] SwitchNames(SortKind kind, bool desc = false)
    {
        var x = mixed.Clone(); x.Sort = kind; x.Descending = desc;
        return FilerCore.BuildDisplay(switchSnap,
            new ViewOptions(Settings: x), null, 0, null).Items.Skip(1)
            .Select(i => i.Name).ToArray();
    }
    Check("folder off: readonly and program frames stay before mixed name order",
        SwitchNames(SortKind.Name).SequenceEqual(new[]
            { "qlocked.txt", "zzz.exe", "adir", "b.txt", "cdir", "d.dat" }));
    Check("folder off: date mixes folders and files after the frames",
        SwitchNames(SortKind.Date).SequenceEqual(new[]
            { "qlocked.txt", "zzz.exe", "adir", "b.txt", "cdir", "d.dat" }) &&
        SwitchNames(SortKind.Date, true).SequenceEqual(new[]
            { "qlocked.txt", "zzz.exe", "d.dat", "cdir", "b.txt", "adir" }));
    Check("folder off: size puts zero folders before sized normal files",
        SwitchNames(SortKind.Size).SequenceEqual(new[]
            { "qlocked.txt", "zzz.exe", "adir", "cdir", "d.dat", "b.txt" }));
    Check("folder off: extension puts extensionless folders before normal files",
        SwitchNames(SortKind.Extension).SequenceEqual(new[]
            { "qlocked.txt", "zzz.exe", "adir", "cdir", "d.dat", "b.txt" }));
    var descending = settings.Clone();
    descending.Descending = true;
    var descNames = Sorted(descending).Items.Skip(1).Select(x => x.Name).ToArray();
    Check("descending reverses inside categories, not category places",
        descNames[2] == "locked.bin" && descNames[3] == "folder" &&
        descNames[4] == "b.zip" && descNames[5] == "a.zip" &&
        descNames[^1] == "old.tmp");
    var none = settings.Clone();
    none.Sort = SortKind.None;
    Check("no sorting keeps loaded order inside fixed frames, parent stays",
        Sorted(none).Items[0].IsParent &&
        Sorted(none).Items.Skip(1).Select(x => x.Name).SequenceEqual(new[]
        {
            "system.bin", "hidden.zip", "locked.bin", "folder", "b.zip", "a.zip",
            "tool.exe", "index.lst", "help.hlp", "normal.bin", "old.tmp",
        }));
    none.Descending = true;
    Check("no sorting descending reverses loaded order inside frames only",
        Sorted(none).Items.Skip(1).Select(x => x.Name).SequenceEqual(new[]
        {
            "system.bin", "hidden.zip", "locked.bin", "folder", "a.zip", "b.zip",
            "tool.exe", "index.lst", "help.hlp", "normal.bin", "old.tmp",
        }));
    var attributesOnly = settings.Clone();
    attributesOnly.Sort = SortKind.Attributes;
    attributesOnly.Descending = true;
    Check("categories only is stable by name inside a category",
        Sorted(attributesOnly).Items.Skip(1).ElementAt(4).Name == "b.zip");
    Check("sort keeps cursor file and marks during a filter",
        Sorted(descending, "/x/b.zip", "*.zip", new[] { "/x/a.zip", "/x/tool.exe" })
            is { Current.Name: "b.zip", Marks.Count: 2 });

    // 合成の属性だけ。名前・日時・サイズ・拡張子が枠と逆向きでも、
    // 紫・青・緑・シアン・ファイルの順は全方法・両方向で不変。
    var frameItems = new[]
    {
        E("a-normal.txt", size: 1, day: 1),
        E("a-folder", dir: true, size: 2, day: 2, attrs: FileAttributes.Directory),
        E("z-readonly-folder", dir: true, size: 3, day: 3,
            attrs: FileAttributes.Directory | FileAttributes.ReadOnly),
        E("y-readonly.zip", size: 4, day: 4, attrs: FileAttributes.ReadOnly),
        E("x-hidden", dir: true, size: 5, day: 5,
            attrs: FileAttributes.Directory | FileAttributes.Hidden |
                   FileAttributes.ReadOnly),
        E("w-system.bin", size: 6, day: 6,
            attrs: FileAttributes.System | FileAttributes.Hidden |
                   FileAttributes.ReadOnly),
        E("b-tool.exe", size: 7, day: 7),
        E("c-archive.zip", size: 8, day: 8),
    };
    var frameSnap = new FolderSnapshot("/example/frames", frameItems, null, null,
        DateTime.Now, "/example");
    string[] FrameIds(DisplaySettings x) => FilerCore.BuildDisplay(frameSnap,
            new ViewOptions(Settings: x), null, 0, null).Items.Skip(1)
        .Select(i => x.Classify(i)!.Id).ToArray();
    Check("all sort kinds and directions keep purple blue green cyan files",
        Enum.GetValues<SortKind>().All(kind => new[] { false, true }.All(desc =>
        {
            var x = settings.Clone(); x.Sort = kind; x.Descending = desc;
            var state = FilerCore.BuildDisplay(frameSnap,
                new ViewOptions(Settings: x), null, 0, null);
            return state.Items[0].IsParent && FrameIds(x).SequenceEqual(new[]
            {
                "system", "hidden", "readonly", "readonly", "directory",
                "archive", "executable", "file",
            });
        })));
    Check("readonly folder and file are green before cyan; system hidden purple",
        settings.Classify(frameItems[2])!.Id == "readonly" &&
        settings.ColorOf(frameItems[2]) == Color.Lime &&
        settings.Classify(frameItems[3])!.Id == "readonly" &&
        settings.ColorOf(frameItems[3]) == Color.Lime &&
        settings.Classify(frameItems[4])!.Id == "hidden" &&
        settings.Classify(frameItems[5])!.Id == "system" &&
        settings.Rank(frameItems[2]) < settings.Rank(frameItems[1]));
    var dateDesc = settings.Clone();
    dateDesc.Sort = SortKind.Date; dateDesc.Descending = true;
    Check("date descending works inside readonly frame only",
        FilerCore.BuildDisplay(frameSnap, new ViewOptions(Settings: dateDesc),
                null, 0, null).Items.Skip(1).Take(5).Select(x => x.Name)
            .SequenceEqual(new[]
            {
                "w-system.bin", "x-hidden", "y-readonly.zip",
                "z-readonly-folder", "a-folder",
            }));
    var legacyDisplay = DisplaySettings.Parse(
        "sort=date\norder=descending\nattribute_order=directory\n" +
        "category.system=back | 1,1,1 | \n" +
        "category.hidden=off | 2,2,2 | \n" +
        "category.readonly=back | 0,255,255 | \n" +
        "category.directory=off | 3,3,3 | \n" +
        "category.user3=back | 4,5,6 | ABC\n");
    Check("old display.txt migrates fixed frames once, keeps other settings",
        FrameIds(legacyDisplay).Take(5).SequenceEqual(new[]
            { "system", "hidden", "readonly", "readonly", "directory" }) &&
        legacyDisplay.Category("system").Color == settings.Category("system").Color &&
        legacyDisplay.Category("hidden").Color == settings.Category("hidden").Color &&
        legacyDisplay.Category("readonly").Color == Color.Lime &&
        legacyDisplay.Category("directory").Color == Color.Aqua &&
        legacyDisplay.Sort == SortKind.Date && legacyDisplay.Descending &&
        legacyDisplay.Category("user3").Color == Color.FromArgb(4, 5, 6) &&
        legacyDisplay.Serialize().Contains("frame_order=2") &&
        !legacyDisplay.Serialize().Contains("attribute_order="));
    var recolored = DisplaySettings.Parse(
        "frame_order=2\ncategory.readonly=back | 10,220,90 | \n");
    Check("after migration frame color stays editable, place stays fixed",
        recolored.Category("readonly").Color == Color.FromArgb(10, 220, 90) &&
        FrameIds(recolored).Take(5).SequenceEqual(new[]
            { "system", "hidden", "readonly", "readonly", "directory" }));
    Check("fixed frame colors are bright and distinct on black",
        settings.Category("system").Color == Color.FromArgb(205, 110, 255) &&
        settings.Category("hidden").Color == Color.Blue &&
        settings.Category("readonly").Color == Color.Lime &&
        settings.Category("directory").Color == Color.Aqua &&
        new[] { "system", "hidden", "readonly", "directory" }
            .Select(id => settings.Category(id).Color).Distinct().Count() == 4);

    var archiveColor = Color.FromArgb(160, 160, 255);
    Check("archive color is shared, ZIP function remains separate",
        new[] { "a.zip", "a.7z", "a.rar", "a.lzh", "a.ZIP" }
            .All(x => settings.ColorOf(E(x)) == archiveColor) &&
        Archive.IsZipName("a.zip") && !Archive.IsZipName("a.7z") &&
        !Archive.IsZipName("a.rar"));
    Check("category color priority: system hidden readonly folder archive",
        settings.ColorOf(E("a.zip", attrs: FileAttributes.System)) ==
            settings.Category("system").Color &&
        settings.ColorOf(E("a.zip", attrs: FileAttributes.Hidden)) ==
            settings.Category("hidden").Color &&
        settings.ColorOf(E("a.zip", dir: true,
            attrs: FileAttributes.Directory)) == Color.Aqua &&
        settings.ColorOf(E("a.zip", attrs: FileAttributes.ReadOnly)) == Color.Lime &&
        settings.ColorOf(E("a.tmp")) == Color.Gray);
    static double Contrast2(Color a, Color b)
    {
        static double Lum(Color c)
        {
            static double F(int x)
            {
                var v = x / 255.0;
                return v <= .03928 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4);
            }
            return .2126 * F(c.R) + .7152 * F(c.G) + .0722 * F(c.B);
        }
        var (x, y) = (Lum(a), Lum(b));
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }
    Check("archive color readable on black and cursor",
        Contrast2(archiveColor, Color.Black) > 7 &&
        Contrast2(archiveColor, MenuTheme.SelectedBackground) > 4.5);

    var changed = settings.Clone();
    changed.Sort = SortKind.Date;
    changed.Descending = true;
    changed.AttributeOrder = AttributeOrder.DirectoryFirst;
    changed.NameByFullPath = true;
    changed.CreatedDate = true;
    changed.ColumnAttributes = true;
    changed.SeparateExtension = false;
    changed.NameMax = 123;
    changed.ViewerWrap = false;
    changed.FontSize = 20;
    changed.Category("user3").Place = CategoryPlace.Back;
    changed.Category("user3").Color = Color.FromArgb(1, 2, 3);
    changed.Category("user3").Extensions = new List<string> { "ABC", "DEF" };
    var notes = new List<string>();
    var round = DisplaySettings.Parse(
        changed.Serialize() + "\nbroken line\nsort=sideways\ncategory.nope=front | 1,2,3 | X\n",
        notes);
    Check("display.txt round trip, broken lines reported and skipped",
        round.Sort == SortKind.Date && round.Descending && round.NameByFullPath &&
        round.CreatedDate && round.ColumnAttributes && !round.SeparateExtension &&
        round.NameMax == 123 && !round.ViewerWrap && round.FontSize == 20 &&
        round.Category("user3").Place == CategoryPlace.Back &&
        round.Category("user3").Color == Color.FromArgb(1, 2, 3) &&
        round.Category("user3").Extensions.SequenceEqual(new[] { "ABC", "DEF" }) &&
        round.Categories.Count == 20 && notes.Count == 3);
    Check("viewer wrap and list font size: defaults, round trip, ranges",
        settings.ViewerWrap && settings.FontSize == 12 &&
        DisplaySettings.Parse("viewer_wrap=off\n").ViewerWrap == false &&
        DisplaySettings.Parse("viewer_wrap=on\n").ViewerWrap &&
        DisplaySettings.Parse("font_size=8\n").FontSize == 8 &&
        DisplaySettings.Parse("font_size=32\n").FontSize == 32 &&
        DisplaySettings.Parse("font_size=7\n").FontSize == 12 &&
        DisplaySettings.Parse("font_size=33\n").FontSize == 12 &&
        DisplaySettings.Parse("font_size=big\n").FontSize == 12 &&
        settings.Serialize().Contains("viewer_wrap=true") &&
        settings.Serialize().Contains("\nfont_size=12") &&
        DisplaySettings.Parse("viewer_wrap=false\nfont_size=20\n").Serialize()
            .Contains("viewer_wrap=false"));
    Check("chosen defaults are explicit: LST only, tmp back, columns",
        settings.Category("list").Extensions.SequenceEqual(new[] { "LST" }) &&
        settings.Category("user12").Place == CategoryPlace.Back &&
        settings.Categories.Where(x => x.Id != "user12")
            .All(x => x.Place == CategoryPlace.Front) &&
        settings.ColumnSize && settings.ModifiedDate && settings.ModifiedTime &&
        !settings.CreatedDate && !settings.ColumnAttributes &&
        settings.NameMax == 200 && settings.ExtensionMax == 200);
    var parts = settings.Clone();
    parts.NameMax = 5;
    parts.ExtensionMax = 2;
    Check("separate extension and character limits, no folder suffix",
        parts.NameParts(E("longname.zip")) == ("longn", "zi") &&
        settings.NameParts(E("folder", dir: true,
            attrs: FileAttributes.Directory)) == ("folder", "") &&
        settings.NameParts(FilerCore.ParentEntry("/example")) == ("<..>", ""));
    var legacyNotes = new List<string>();
    var legacySuffix = DisplaySettings.Parse("folder_suffix=-\n", legacyNotes);
    Check("legacy folder_suffix hyphen ignored without error or resave",
        legacyNotes.Count == 0 &&
        legacySuffix.NameParts(E("folder", dir: true,
            attrs: FileAttributes.Directory)) == ("folder", "") &&
        !legacySuffix.Serialize().Contains("folder_suffix"));
    var hiddenOnly = settings.Clone();
    hiddenOnly.ShowHidden = false;
    var systemOnly = settings.Clone();
    systemOnly.ShowSystem = false;
    Check("hidden and system display are separate",
        Sorted(hiddenOnly).Items.Any(x => x.Name == "system.bin") &&
        Sorted(hiddenOnly).Items.All(x => x.Name != "hidden.zip") &&
        Sorted(systemOnly).Items.Any(x => x.Name == "hidden.zip") &&
        Sorted(systemOnly).Items.All(x => x.Name != "system.bin"));
}

// --- 簡易ZIP（合成ファイルだけ） ---
{
    var root = Path.Combine(Path.GetTempPath(),
        "remujp-zip-test-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    FileEntry ZipReal(string path) => FilerCore.TryReadEntry(path)!;
    string ZipDir(string name)
    {
        var path = Path.Combine(root, name);
        Directory.CreateDirectory(path);
        return path;
    }
    void MakeZip(string path, params (string Name, string Text, int External)[] entries)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, text, external) in entries)
        {
            var entry = zip.CreateEntry(name);
            entry.ExternalAttributes = external;
            if (!name.EndsWith('/'))
            {
                using var w = new StreamWriter(entry.Open());
                w.Write(text);
            }
        }
    }
    bool NoParts(string folder) => !Directory.Exists(folder) ||
        !Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Any(x => Path.GetFileName(x).EndsWith(".part", StringComparison.Ordinal));

    try
    {
        L.Use("ja");
        var source = ZipDir("source");
        var folder = Path.Combine(source, "日本語フォルダ");
        Directory.CreateDirectory(Path.Combine(folder, "空"));
        Directory.CreateDirectory(Path.Combine(folder, "中"));
        var textPath = Path.Combine(folder, "中", "メモ.txt");
        File.WriteAllText(textPath, "本文");
        var stamp = new DateTime(2024, 3, 4, 5, 6, 8, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(textPath, stamp);
        var single = Path.Combine(source, "単体.bin");
        File.WriteAllBytes(single, Enumerable.Range(0, 300000)
            .Select(i => (byte)(i % 251)).ToArray());

        Check("zip default and edited names, existing and path refused",
            Archive.DefaultPackName(new[] { ZipReal(folder) }, source) == "日本語フォルダ.zip" &&
            Archive.DefaultPackName(new[] { ZipReal(single) }, source) == "単体.zip" &&
            Archive.NormalizePackName("new", source).Name == "new.zip" &&
            Archive.NormalizePackName("a/b", source).Name is null);

        var packed = Path.Combine(source, "まとめ.zip");
        var pack = Archive.Pack(new[] { ZipReal(folder), ZipReal(single) }, packed);
        var outDir = Path.Combine(root, "out");
        var unpack = Archive.Unpack(new[] { ZipReal(packed) }, outDir);
        Check("zip round trip: japanese, nested, empty, timestamp, originals",
            pack.Done == 1 && unpack.Done == 1 &&
            File.ReadAllText(Path.Combine(outDir, "まとめ", "日本語フォルダ", "中", "メモ.txt")) == "本文" &&
            Directory.Exists(Path.Combine(outDir, "まとめ", "日本語フォルダ", "空")) &&
            File.GetLastWriteTimeUtc(Path.Combine(outDir, "まとめ", "日本語フォルダ", "中", "メモ.txt")) == stamp &&
            File.Exists(textPath) && File.Exists(single) &&
            new FileInfo(Path.Combine(outDir, "まとめ", "単体.bin")).Length == 300000,
            $"pack={pack.Done} {string.Join("/", pack.Problems)} unpack={unpack.Done} " +
            $"{string.Join("/", unpack.Problems)} time=" +
            (File.Exists(Path.Combine(outDir, "まとめ", "日本語フォルダ", "中", "メモ.txt"))
                ? File.GetLastWriteTimeUtc(Path.Combine(outDir, "まとめ", "日本語フォルダ", "中", "メモ.txt")).ToString("o")
                : "missing"));
        var beforeZip = File.ReadAllBytes(packed);
        Check("existing zip is never overwritten",
            Archive.Pack(new[] { ZipReal(single) }, packed).Done == 0 &&
            File.ReadAllBytes(packed).SequenceEqual(beforeZip) &&
            Archive.NormalizePackName("まとめ.zip", source).Name is null);

        // 古いCP932名。UTF-8の印がない名前だけ表示言語の昔の表で読む。
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var cp932 = Path.Combine(root, "cp932.zip");
        using (var stream = File.Create(cp932))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, false,
                   Encoding.GetEncoding(932)))
        {
            using var w = new StreamWriter(zip.CreateEntry("古い名前.txt").Open());
            w.Write("ok");
        }
        var cpOut = Path.Combine(root, "cp-out");
        Check("old CP932 zip name",
            Archive.Unpack(new[] { ZipReal(cp932) }, cpOut).Done == 1 &&
            File.Exists(Path.Combine(cpOut, "cp932", "古い名前.txt")));

        foreach (var (label, entry) in new[]
        {
            ("dotdot", "../escape.txt"), ("absolute", "/escape.txt"),
            ("drive", "C:/escape.txt"), ("ads", "a.txt:stream"),
            ("reserved", "CON.txt"), ("backslash", "..\\escape.txt"),
        })
        {
            var bad = Path.Combine(root, label + ".zip");
            MakeZip(bad, ("good.txt", "good", 0), (entry, "bad", 0));
            var dest = Path.Combine(root, label + "-out");
            var result = Archive.Unpack(new[] { ZipReal(bad) }, dest);
            Check("zip slip refused whole archive: " + label,
                result.Done == 0 && result.Problems.Count > 0 &&
                !File.Exists(Path.Combine(dest, label, "good.txt")) &&
                !File.Exists(Path.Combine(root, "escape.txt")));
        }
        var linkZip = Path.Combine(root, "link.zip");
        MakeZip(linkZip, ("good.txt", "good", 0),
            ("link", "target", unchecked((int)0xA1FF0000)));
        var specialZip = Path.Combine(root, "special.zip");
        MakeZip(specialZip, ("fifo", "", unchecked((int)0x11FF0000)));
        Check("zip symlink and special entries refused",
            Archive.Unpack(new[] { ZipReal(linkZip) }, Path.Combine(root, "link-out")).Done == 0 &&
            Archive.Unpack(new[] { ZipReal(specialZip) }, Path.Combine(root, "special-out")).Done == 0 &&
            !File.Exists(Path.Combine(root, "link-out", "link", "good.txt")));

        var broken = Path.Combine(root, "broken.zip");
        File.WriteAllText(broken, "not a zip");
        var empty = Path.Combine(root, "empty.zip");
        using (ZipFile.Open(empty, ZipArchiveMode.Create)) { }
        var notZip = Path.Combine(root, "a.7z");
        File.WriteAllText(notZip, "x");
        Check("broken empty and non-zip leave reasons, no crash",
            Archive.Unpack(new[] { ZipReal(broken) }, Path.Combine(root, "x1")).Problems.Count == 1 &&
            Archive.Unpack(new[] { ZipReal(empty) }, Path.Combine(root, "x2")).Problems.Count == 1 &&
            Archive.Unpack(new[] { ZipReal(notZip) }, Path.Combine(root, "x3")).Problems.Count == 1);

        // 同名: 確認なしは飛ばし、K/V/N/T/Sと同設定はコピーと同じ。
        var conflictZip = Path.Combine(root, "conflict.zip");
        MakeZip(conflictZip, ("a.txt", "newer-and-longer", 0), ("b.txt", "B", 0));
        var conflictDir = ZipDir("conflict-out");
        var conflictFolder = Path.Combine(conflictDir, "conflict");
        Directory.CreateDirectory(conflictFolder);
        File.WriteAllText(Path.Combine(conflictFolder, "a.txt"), "old");
        var noAsk = Archive.Unpack(new[] { ZipReal(conflictZip) }, conflictDir);
        Check("zip conflict without a prompt skips existing",
            noAsk.Skipped == 1 &&
            File.ReadAllText(Path.Combine(conflictFolder, "a.txt")) == "old" &&
            File.Exists(Path.Combine(conflictFolder, "b.txt")));
        File.Delete(Path.Combine(conflictFolder, "b.txt"));
        var asks = 0;
        var renamed = Archive.Unpack(new[] { ZipReal(conflictZip) }, conflictDir,
            confirmConflict: _ =>
            {
                asks++;
                return new ConflictDecision(ConflictAction.RenameIncoming);
            });
        Check("zip conflict automatic rename",
            renamed.Renamed == 1 && asks == 1 &&
            File.ReadAllText(Path.Combine(conflictFolder, "a.txt")) == "old" &&
            File.ReadAllText(Path.Combine(conflictFolder, "a(1).txt")) == "newer-and-longer");
        var overwrite = Archive.Unpack(new[] { ZipReal(conflictZip) }, conflictDir,
            confirmConflict: _ => new ConflictDecision(ConflictAction.Overwrite));
        Check("zip conflict explicit overwrite and same setting",
            overwrite.Overwritten == 2 &&
            File.ReadAllText(Path.Combine(conflictFolder, "a.txt")) == "newer-and-longer");
        File.WriteAllText(Path.Combine(conflictFolder, "a.txt"),
            "much longer existing content");
        var larger = Archive.Unpack(new[] { ZipReal(conflictZip) }, conflictDir,
            confirmConflict: _ => new ConflictDecision(ConflictAction.LargerOnly));
        Check("zip conflict larger-only can skip",
            larger.Skipped >= 1 &&
            File.ReadAllText(Path.Combine(conflictFolder, "a.txt")) ==
                "much longer existing content");

        // 展開先の下のリンクフォルダと、ファイル／フォルダの食い違い。
        var outside = ZipDir("outside");
        var linkDest = ZipDir("link-dest");
        var madeLink = false;
        try
        {
            Directory.CreateDirectory(Path.Combine(linkDest, "sub"));
            Directory.CreateSymbolicLink(Path.Combine(linkDest, "sub", "sub"), outside);
            madeLink = true;
        }
        catch { }
        var subZip = Path.Combine(root, "sub.zip");
        MakeZip(subZip, ("sub/a.txt", "x", 0));
        Check("extraction does not follow a link folder",
            !madeLink || Archive.Unpack(new[] { ZipReal(subZip) }, linkDest).Done == 0 &&
                !File.Exists(Path.Combine(outside, "a.txt")));
        var typeDest = ZipDir("type-dest");
        Directory.CreateDirectory(Path.Combine(typeDest, "type", "a.txt"));
        var typeZip = Path.Combine(root, "type.zip");
        MakeZip(typeZip, ("a.txt", "x", 0));
        Check("extraction file-folder mismatch is not overwritten",
            Archive.Unpack(new[] { ZipReal(typeZip) }, typeDest).Done == 0 &&
            Directory.Exists(Path.Combine(typeDest, "type", "a.txt")));

        // リンク入りフォルダはパックしない。
        var linkSource = ZipDir("link-source");
        File.WriteAllText(Path.Combine(linkSource, "a.txt"), "a");
        var sourceLink = false;
        try
        {
            File.CreateSymbolicLink(Path.Combine(linkSource, "link.txt"),
                Path.Combine(linkSource, "a.txt"));
            sourceLink = true;
        }
        catch { }
        var linkPack = Path.Combine(root, "link-pack.zip");
        Check("pack refuses links instead of following them",
            !sourceLink || Archive.Pack(new[] { ZipReal(linkSource) }, linkPack).Done == 0 &&
                !File.Exists(linkPack));

        // 中止と書込み失敗。完成品にも途中物にもしない。
        var cancelPack = Path.Combine(root, "cancel.zip");
        using (var cts = new CancellationTokenSource())
        {
            var result = Archive.Pack(new[] { ZipReal(single) }, cancelPack,
                p => { if (p.CurrentBytesDone > 0) cts.Cancel(); }, cts.Token);
            Check("pack cancellation leaves no final or partial zip",
                result.Cancelled && result.Done == 0 && !File.Exists(cancelPack) &&
                NoParts(root));
        }
        var failPack = Path.Combine(root, "fail.zip");
        Check("pack write failure leaves no final or partial zip",
            Archive.Pack(new[] { ZipReal(single) }, failPack, hooks: new FileOpHooks
            {
                FailWrite = (_, _) => new IOException("synthetic"),
            }).Done == 0 && !File.Exists(failPack) && NoParts(root));

        var twoZip = Path.Combine(root, "two.zip");
        MakeZip(twoZip, ("first.txt", "first", 0),
            ("second.bin", new string('x', 300000), 0));
        var cancelOut = Path.Combine(root, "cancel-out");
        using (var cts = new CancellationTokenSource())
        {
            var result = Archive.Unpack(new[] { ZipReal(twoZip) }, cancelOut,
                p => { if (p.CurrentBytesDone > 0 &&
                           p.DestinationPath?.EndsWith("second.bin") == true) cts.Cancel(); },
                cts.Token);
            Check("extract cancellation cleans partial and says what remains",
                result.Cancelled && File.Exists(Path.Combine(cancelOut, "two", "first.txt")) &&
                !File.Exists(Path.Combine(cancelOut, "two", "second.bin")) &&
                result.Problems.Count > 0 && NoParts(cancelOut));
        }
        var failOut = Path.Combine(root, "fail-out");
        Check("extract write failure cleans partial",
            Archive.Unpack(new[] { ZipReal(twoZip) }, failOut, hooks: new FileOpHooks
            {
                FailWrite = (name, _) => name == "second.bin"
                    ? new IOException("synthetic") : null,
            }).Done == 0 && NoParts(failOut));


        // 指定先の下にアーカイブ名フォルダ。複数でも混ぜず、既存フォルダは
        // 中の同名確認へ回し、同名ファイル・リンクは理由を出して止める。
        var alphaZip = Path.Combine(root, "alpha.zip");
        var betaZip = Path.Combine(root, "beta.tar.zip");
        MakeZip(alphaZip, ("a.txt", "alpha", 0));
        MakeZip(betaZip, ("a.txt", "beta", 0));
        var multiOut = Path.Combine(root, "chosen", "base");
        Check("multiple zips extract into archive-name folders under chosen base",
            Archive.Unpack(new[] { ZipReal(alphaZip), ZipReal(betaZip) }, multiOut).Done == 2 &&
            File.ReadAllText(Path.Combine(multiOut, "alpha", "a.txt")) == "alpha" &&
            File.ReadAllText(Path.Combine(multiOut, "beta.tar", "a.txt")) == "beta" &&
            !File.Exists(Path.Combine(multiOut, "a.txt")));
        File.WriteAllText(Path.Combine(multiOut, "alpha", "keep.txt"), "keep");
        var existingAsks = 0;
        var existingResult = Archive.Unpack(new[] { ZipReal(alphaZip) }, multiOut,
            confirmConflict: _ =>
            {
                existingAsks++;
                return new ConflictDecision(ConflictAction.Overwrite);
            });
        Check("existing archive folder is reused with same-name confirmation",
            existingResult.Done == 1 && existingAsks == 1 &&
            existingResult.Overwritten == 1 &&
            File.ReadAllText(Path.Combine(multiOut, "alpha", "keep.txt")) == "keep");
        var blockedZip = Path.Combine(root, "blocked.zip");
        MakeZip(blockedZip, ("a.txt", "new", 0));
        var blockedOut = ZipDir("blocked-out");
        File.WriteAllText(Path.Combine(blockedOut, "blocked"), "old file");
        var blockedResult = Archive.Unpack(new[] { ZipReal(blockedZip) }, blockedOut);
        Check("archive-name file is reported and left untouched",
            blockedResult.Done == 0 && blockedResult.Problems.Count == 1 &&
            File.ReadAllText(Path.Combine(blockedOut, "blocked")) == "old file");
        var linkedZip = Path.Combine(root, "linked.zip");
        MakeZip(linkedZip, ("a.txt", "new", 0));
        var linkedOut = ZipDir("linked-out");
        var madeArchiveLink = false;
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(linkedOut, "linked"), outside);
            madeArchiveLink = true;
        }
        catch { }
        var linkedResult = madeArchiveLink
            ? Archive.Unpack(new[] { ZipReal(linkedZip) }, linkedOut) : null;
        Check("archive-name link folder is reported and not followed",
            !madeArchiveLink || linkedResult!.Done == 0 &&
                linkedResult.Problems.Count == 1 &&
                !File.Exists(Path.Combine(outside, "a.txt")));

        // 小さいが本物のZIP64（ZIP64拡張・終端・ロケーター付き）。
        var zip64 = Path.Combine(root, "zip64.zip");
        {
            static uint Crc(byte[] data)
            {
                var crc = 0xFFFFFFFFu;
                foreach (var b in data)
                {
                    crc ^= b;
                    for (var i = 0; i < 8; i++)
                        crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
                }
                return ~crc;
            }
            var name = Encoding.UTF8.GetBytes("zip64.txt");
            var data = Encoding.UTF8.GetBytes("ok");
            var crc = Crc(data);
            using var stream = File.Create(zip64);
            using var w = new BinaryWriter(stream);
            void Extra()
            {
                w.Write((ushort)1); w.Write((ushort)16);
                w.Write((ulong)data.Length); w.Write((ulong)data.Length);
            }
            w.Write(0x04034b50u); w.Write((ushort)45); w.Write((ushort)0x800);
            w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)33);
            w.Write(crc); w.Write(0xFFFFFFFFu); w.Write(0xFFFFFFFFu);
            w.Write((ushort)name.Length); w.Write((ushort)20);
            w.Write(name); Extra(); w.Write(data);
            var cd = stream.Position;
            w.Write(0x02014b50u); w.Write((ushort)45); w.Write((ushort)45);
            w.Write((ushort)0x800); w.Write((ushort)0); w.Write((ushort)0);
            w.Write((ushort)33); w.Write(crc);
            w.Write(0xFFFFFFFFu); w.Write(0xFFFFFFFFu);
            w.Write((ushort)name.Length); w.Write((ushort)20); w.Write((ushort)0);
            w.Write((ushort)0); w.Write((ushort)0); w.Write(0u); w.Write(0u);
            w.Write(name); Extra();
            var cdSize = stream.Position - cd;
            var eocd64 = stream.Position;
            w.Write(0x06064b50u); w.Write(44UL);
            w.Write((ushort)45); w.Write((ushort)45);
            w.Write(0u); w.Write(0u); w.Write(1UL); w.Write(1UL);
            w.Write((ulong)cdSize); w.Write((ulong)cd);
            w.Write(0x07064b50u); w.Write(0u); w.Write((ulong)eocd64); w.Write(1u);
            w.Write(0x06054b50u); w.Write((ushort)0); w.Write((ushort)0);
            w.Write((ushort)0xFFFF); w.Write((ushort)0xFFFF);
            w.Write(0xFFFFFFFFu); w.Write(0xFFFFFFFFu); w.Write((ushort)0);
        }
        var zip64Out = Path.Combine(root, "zip64-out");
        Check("real small ZIP64 archive extracts",
            Archive.Unpack(new[] { ZipReal(zip64) }, zip64Out).Done == 1 &&
            File.ReadAllText(Path.Combine(zip64Out, "zip64", "zip64.txt")) == "ok");
    }
    finally
    {
        try { Directory.Delete(root, true); } catch { }
    }
}



// --- ドラッグ＆ドロップ判定 ---
{
    var display = new DisplayState(new[]
    {
        FilerCore.ParentEntry("/example"), E("a.txt"), E("b.txt"),
        E("folder", dir: true, attrs: FileAttributes.Directory),
    }, 1, new HashSet<string>());
    Check("drag threshold ignores a click-sized move",
        !DragDropRules.ShouldStart(new Point(10, 10), new Point(12, 11), new Size(8, 8)) &&
        DragDropRules.ShouldStart(new Point(10, 10), new Point(14, 10), new Size(8, 8)));
    Check("drag cursor row, marked set, parent excluded",
        DragDropRules.Items(display, 2).Select(x => x.Name).SequenceEqual(new[] { "b.txt" }) &&
        DragDropRules.Items(display with
        {
            Marks = new HashSet<string> { "/x/a.txt", "/x/folder" },
        }, 2).Select(x => x.Name).SequenceEqual(new[] { "a.txt", "folder" }) &&
        DragDropRules.Items(display, 0).Count == 0);
    Check("drop destination: folder and parent rows, otherwise current",
        DragDropRules.Destination("/example/sub", display.Items[3]) == "/x/folder" &&
        DragDropRules.Destination("/example/sub", display.Items[0]) == "/example" &&
        DragDropRules.Destination("/example/sub", display.Items[1]) == "/example/sub" &&
        DragDropRules.Destination("/example/sub", null) == "/example/sub");
    Check("drop windows convention: same move, other copy, ctrl shift",
        DragDropRules.Action(new[] { @"C:\a.txt" }, @"C:\sub", 1, 3) == DropAction.Move &&
        DragDropRules.Action(new[] { @"D:\a.txt" }, @"C:\sub", 1, 3) == DropAction.Copy &&
        DragDropRules.Action(new[] { @"C:\a.txt", @"D:\b.txt" }, @"C:\sub", 1, 3) == DropAction.Copy &&
        DragDropRules.Action(new[] { @"C:\a.txt" }, @"C:\sub", 1 | 8, 3) == DropAction.Copy &&
        DragDropRules.Action(new[] { @"D:\a.txt" }, @"C:\sub", 1 | 4, 3) == DropAction.Move &&
        DragDropRules.Action(new[] { @"\\server\share\a.txt" }, @"\\server\share\sub", 1, 3) == DropAction.Move);
    Check("drop shortcut and disallowed effect are not accepted",
        DragDropRules.Action(new[] { @"C:\a.txt" }, @"C:\sub", 1 | 4 | 8, 7) == DropAction.None &&
        DragDropRules.Action(new[] { @"C:\a.txt" }, @"C:\sub", 1 | 8, 2) == DropAction.None);
    var root = Path.Combine(Path.GetTempPath(),
        "remujp-drop-test-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        var file = Path.Combine(root, "a.txt");
        File.WriteAllText(file, "a");
        var read = DragDropRules.ReadExisting(new[]
            { file, file, Path.Combine(root, "gone.txt") });
        Check("drop duplicates and vanished files do not crash",
            read.Items.Count == 1 && read.Missing.SequenceEqual(new[] { "gone.txt" }));
        Check("drop onto same folder goes through safe transfer and changes nothing",
            FileTransfer.CopyOrMove(read.Items, root, false).Done == 0 &&
            File.ReadAllText(file) == "a");
    }
    finally { try { Directory.Delete(root, true); } catch { } }
}


// --- ドロップオープン（PyxisのO。動作中のアプリへ渡す） ---
{
    var display = new DisplayState(new[]
    {
        FilerCore.ParentEntry("/example"), E("a.txt"), E("b.txt"),
        E("folder", dir: true, attrs: FileAttributes.Directory),
    }, 1, new HashSet<string>());
    Check("drop open target is the cursor row",
        DropOpenRules.Targets(display).Select(x => x.Name)
            .SequenceEqual(new[] { "a.txt" }));
    Check("drop open targets are the marks in display order, folders included",
        DropOpenRules.Targets(display with
        {
            Marks = new HashSet<string> { "/x/folder", "/x/b.txt" },
        }).Select(x => x.Name).SequenceEqual(new[] { "b.txt", "folder" }));
    Check("drop open on the parent row has no target",
        DropOpenRules.Targets(display with { Cursor = 0 }).Count == 0);

    DropOpenRules.WindowInfo Win(string title = "App", bool visible = true,
        bool accepts = true, bool own = false) => new(title, visible, accepts, own);
    Check("drop open lists running drop-accepting apps only",
        DropOpenRules.Include(Win()) &&
        !DropOpenRules.Include(Win(visible: false)) &&
        !DropOpenRules.Include(Win(accepts: false)) &&
        !DropOpenRules.Include(Win(own: true)) &&
        !DropOpenRules.Include(Win(title: "")) &&
        !DropOpenRules.Include(Win(title: "  ")));

    var one = DropOpenRules.BuildDropFiles(new[] { @"C:\a.txt" });
    Check("drop files structure header is wide with offset 20",
        one.Length == 20 + (8 + 1) * 2 + 2 &&
        BitConverter.ToInt32(one, 0) == 20 &&
        BitConverter.ToInt32(one, 4) == 0 &&
        BitConverter.ToInt32(one, 16) == 1);
    Check("drop files payload is null-terminated wide paths plus final null",
        Encoding.Unicode.GetString(one, 20, one.Length - 20) == "C:\\a.txt\0\0");
    var two = DropOpenRules.BuildDropFiles(new[] { @"C:\a.txt", @"D:\フォルダ\b.txt" });
    Check("drop files carries every path in order",
        Encoding.Unicode.GetString(two, 20, two.Length - 20) ==
            "C:\\a.txt\0D:\\フォルダ\\b.txt\0\0");
    Check("drop files with no paths is just the terminator",
        DropOpenRules.BuildDropFiles(Array.Empty<string>()).Length == 22);
}


// --- ドライブバーの幅と現在ドライブ ---
{
    // 96DPI、アイコン16、太字の "C:" が16x15 の時。
    // 枠2+余白3+絵16+間隔3+字16+余白3+枠2 = 45。バーは左右1ずつで47。
    var m = DriveBarRules.Layout(96, 16, 15, 16, 16);
    Check("drive bar tight at 96dpi, no spare on the right",
        m.ButtonWidth == 45 && m.BarWidth == 47 && m.ButtonHeight == 34 &&
        m.BarWidth < 78,
        $"button {m.ButtonWidth}, bar {m.BarWidth}");
    Check("drive bar content fits inside the current border",
        m.IconX >= m.CurrentBorder &&
        m.TextX + m.TextWidth <= m.ButtonWidth - m.CurrentBorder &&
        m.CurrentBorder > m.Border);
    // DPIが上がれば文字と絵の実測も大きくなる。余白だけ換算し、切れない。
    foreach (var (dpi, tw, th, iw) in new[]
             { (96, 16, 15, 16), (120, 20, 19, 20), (144, 24, 23, 24),
               (192, 32, 30, 32), (288, 48, 45, 48) })
    {
        var x = DriveBarRules.Layout(dpi, tw, th, iw, iw);
        Check($"drive bar fits at {dpi}dpi",
            x.IconX >= x.CurrentBorder &&
            x.IconX + x.IconSlot <= x.TextX &&
            x.TextX + tw <= x.ButtonWidth - x.CurrentBorder &&
            x.ButtonHeight >= th + 2 * x.CurrentBorder &&
            x.ButtonHeight >= iw + 2 * x.CurrentBorder &&
            x.BarWidth == x.ButtonWidth + 2 * x.SideMargin,
            $"button {x.ButtonWidth}x{x.ButtonHeight}, bar {x.BarWidth}");
    }
    Check("drive bar wider font widens only by the text",
        DriveBarRules.Layout(96, 26, 15, 16, 16).ButtonWidth == m.ButtonWidth + 10);
    Check("drive bar without icons keeps no icon slot",
        DriveBarRules.Layout(96, 16, 15, 0, 0).ButtonWidth == 26);
    Check("drive bar huge text still fits and stays clickable",
        DriveBarRules.Layout(96, 16, 60, 16, 16).ButtonHeight >= 64 &&
        m.ButtonHeight >= 34);
    Check("drive bar scrollbar width only when it does not fit",
        !DriveBarRules.NeedsScrollbar(6, m, 600) &&
        DriveBarRules.NeedsScrollbar(20, m, 600) &&
        !DriveBarRules.NeedsScrollbar(0, m, 600) &&
        DriveBarRules.Layout(96, 16, 15, 16, 16, 17).BarWidth == m.BarWidth + 17 &&
        DriveBarRules.Layout(96, 16, 15, 16, 16, 17).ButtonWidth == m.ButtonWidth);

    var drives = new[] { @"C:\", @"D:\", @"E:\", @"Z:\" };
    Check("current drive from folder, root, case and slashes",
        DriveBarRules.CurrentIndex(drives, @"C:\work\sub") == 0 &&
        DriveBarRules.CurrentIndex(drives, @"d:\") == 1 &&
        DriveBarRules.CurrentIndex(drives, "E:/work") == 2 &&
        DriveBarRules.CurrentIndex(drives, @"Z:") == 3 &&
        DriveBarRules.CurrentIndex(drives, @"\\?\D:\long") == 1);
    Check("unc and rootless paths have no current drive",
        DriveBarRules.CurrentIndex(drives, @"\\server\share\sub") == -1 &&
        DriveBarRules.CurrentIndex(drives, @"\\?\UNC\server\share") == -1 &&
        DriveBarRules.CurrentIndex(drives, "//server/share") == -1 &&
        DriveBarRules.CurrentIndex(drives, @"\work") == -1 &&
        DriveBarRules.CurrentIndex(drives, "relative") == -1 &&
        DriveBarRules.CurrentIndex(drives, "") == -1 &&
        DriveBarRules.CurrentIndex(drives, null) == -1 &&
        DriveBarRules.CurrentIndex(drives, @"Q:\gone") == -1);
    // 移動の追従は、今の場所から毎回作り直す判定そのもの。
    // ジャンプ・H・数字・L・親移動・UNC・戻り、の順に場所が変わる想定。
    var moves = new[]
    {
        @"C:\start", @"E:\jumped", @"D:\typed", @"C:\", @"Z:\logdisk",
        @"Z:\a\b", @"Z:\a", @"\\server\share\a", @"\\server\share",
        @"C:\back",
    };
    Check("current drive follows every kind of move",
        moves.Select(x => DriveBarRules.CurrentIndex(drives, x))
            .SequenceEqual(new[] { 0, 2, 1, 0, 3, 3, 3, -1, -1, 0 }));
    Check("exactly one current drive, or none on unc",
        drives.Count(x => DriveBarRules.IsCurrent(x, @"d:\x")) == 1 &&
        drives.Count(x => DriveBarRules.IsCurrent(x, @"\\s\share")) == 0);
}


// --- 列の詰め方、更新日時、B／Ctrl+Bの文字（合成データだけ） ---
{
    L.Use("ja");
    var stamp = new DateTime(2026, 12, 16, 23, 51, 30);
    var sample = new FileEntry("long.mp4", "/x/long.mp4", false,
        1_234_567_890, stamp, FileAttributes.Archive,
        Created: stamp, Accessed: stamp);
    var columns = new DisplaySettings();
    Check("column defaults are exactly the old fixed widths and formats",
        columns.Columns().Select(x => (x.Id, x.Width)).SequenceEqual(new[]
        {
            ("size", 138), ("modifiedDate", 108), ("modifiedTime", 86),
        }) &&
        columns.Columns().Select(x => x.Text(sample)).SequenceEqual(new[]
            { "1,234,567,890", "2026-12-16", "23:51:30" }) &&
        columns.ExtensionWidth == 90 && columns.AttributesWidth == 76);
    var autoOff = new DisplaySettings { AutoAdjust = false };
    Check("column auto adjust: on by default, off saved and read back",
        columns.AutoAdjust &&
        DisplaySettings.Parse("auto_adjust=false\n").AutoAdjust == false &&
        DisplaySettings.Parse("auto_adjust=off\n").AutoAdjust == false &&
        DisplaySettings.Parse("sort=name\n").AutoAdjust &&
        autoOff.Serialize().Contains("auto_adjust=false") &&
        DisplaySettings.Parse(autoOff.Serialize()).AutoAdjust == false &&
        DisplaySettings.Parse(columns.Serialize()).AutoAdjust);
    Check("auto adjust off: fixed widths only, name takes the remainder",
        autoOff.Columns().Select(x => (x.Id, x.Width)).SequenceEqual(new[]
        {
            ("size", 138), ("modifiedDate", 108), ("modifiedTime", 86),
        }) &&
        autoOff.NameWidth(1000, 52, autoOff.ExtensionWidth) ==
            columns.NameWidth(1000, 52, columns.ExtensionWidth) &&
        autoOff.NameParts(sample) == columns.NameParts(sample));
    var compact = columns.Clone();
    compact.ExtensionWidth = 77;
    compact.ApplyCompactColumns();
    Check("one compact choice shortens size date time and gives name 90px",
        compact.Columns().Select(x => x.Width).SequenceEqual(new[] { 96, 88, 58 }) &&
        compact.Columns().Select(x => x.Text(sample)).SequenceEqual(new[]
            { "1,234 MB", "26-12-16", "23:51" }) &&
        compact.NameWidth(1000, 52, 54) - columns.NameWidth(1000, 52, 54) == 90 &&
        compact.ExtensionWidth == 77);
    var every = compact.Clone();
    every.CreatedDate = every.CreatedTime = true;
    every.AccessedDate = every.AccessedTime = true;
    every.ColumnAttributes = true;
    Check("created accessed and attributes use the same compact columns",
        every.Columns().Select(x => x.Width)
            .SequenceEqual(new[] { 96, 88, 58, 88, 58, 88, 58, 58 }) &&
        every.Columns().Skip(3).Select(x => x.Text(sample)).SequenceEqual(new[]
            { "26-12-16", "23:51", "26-12-16", "23:51", "---A-" }) &&
        compact.Columns()[0].Text(E("folder", dir: true)) == L.T("dirMarker") &&
        compact.Columns()[0].Text(FilerCore.ParentEntry("/x", 1_234_567_890)) ==
            "1,234 MB");
    var custom = compact.Clone();
    custom.CompactTime = false;
    custom.SizeWidth = 101; custom.DateWidth = 92; custom.TimeWidth = 89;
    custom.AttributesWidth = 61; custom.ExtensionWidth = 73;
    var customRound = DisplaySettings.Parse(custom.Serialize());
    Check("column formats and widths round trip through display.txt",
        customRound.CompactSize && customRound.CompactDate &&
        !customRound.CompactTime && customRound.SizeWidth == 101 &&
        customRound.DateWidth == 92 && customRound.TimeWidth == 89 &&
        customRound.AttributesWidth == 61 && customRound.ExtensionWidth == 73);
    var columnNotes = new List<string>();
    var brokenColumns = DisplaySettings.Parse(
        "size_format=tiny\nsize_width=0\ndate_width=wide\ntime_width=501\n",
        columnNotes);
    Check("broken column settings are reported and defaults stay",
        columnNotes.Count == 4 && !brokenColumns.CompactSize &&
        brokenColumns.SizeWidth == 138 && brokenColumns.DateWidth == 108 &&
        brokenColumns.TimeWidth == 86);
    custom.ApplyStandardColumns();
    Check("standard columns restore old formats and every width",
        !custom.CompactSize && !custom.CompactDate && !custom.CompactTime &&
        custom.SizeWidth == 138 && custom.DateWidth == 108 &&
        custom.TimeWidth == 86 && custom.AttributesWidth == 76 &&
        custom.ExtensionWidth == 90);

    Check("timestamp input is exact local date and time, seconds optional",
        FileTimestamp.TryParse("2026-12-16 23:51:30", out var parsed) &&
        parsed == stamp && parsed.Kind == DateTimeKind.Local &&
        FileTimestamp.TryParse("2026/2/3 4:05", out var shortParsed) &&
        shortParsed == new DateTime(2026, 2, 3, 4, 5, 0) &&
        FileTimestamp.FormatInput(stamp) == "2026-12-16 23:51:30");
    Check("timestamp input refuses impossible ambiguous and old dates",
        !FileTimestamp.TryParse("2026-02-30 12:00:00", out _) &&
        !FileTimestamp.TryParse("2026-12-16 24:00:00", out _) &&
        !FileTimestamp.TryParse("12/16/2026 23:51:30", out _) &&
        !FileTimestamp.TryParse("1600-12-31 23:59:59", out _) &&
        !FileTimestamp.TryParse("", out _));

    var root = Path.Combine(Path.GetTempPath(),
        "remujp-time-test-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        var a = Path.Combine(root, "a.txt");
        var b = Path.Combine(root, "b.txt");
        var folder = Path.Combine(root, "folder");
        var child = Path.Combine(folder, "child.txt");
        File.WriteAllText(a, "a"); File.WriteAllText(b, "b");
        Directory.CreateDirectory(folder); File.WriteAllText(child, "c");
        var old = new DateTime(2020, 1, 2, 3, 4, 6, DateTimeKind.Local);
        File.SetLastWriteTime(child, old);
        var wanted = new DateTime(2026, 12, 16, 23, 51, 30, DateTimeKind.Local);
        FileEntry TimeReal(string path) => FilerCore.TryReadEntry(path)!;
        var changed = FileTimestamp.Change(
            new[] { TimeReal(a), TimeReal(folder), FilerCore.ParentEntry(root) },
            wanted, _ => { }, CancellationToken.None);
        Check("timestamp changes file and folder itself, never child or parent row",
            changed.Done == 2 && changed.Problems.Count == 0 &&
            File.GetLastWriteTime(a) == wanted &&
            Directory.GetLastWriteTime(folder) == wanted &&
            File.GetLastWriteTime(child) == old);
        var missing = TimeReal(b) with { FullPath = Path.Combine(root, "gone.txt") };
        var partialTime = FileTimestamp.Change(new[] { missing, TimeReal(b) },
            wanted.AddMinutes(1), _ => { }, CancellationToken.None);
        Check("timestamp missing item is reported and the rest still changes",
            partialTime.Done == 1 && partialTime.Problems.Count == 1 &&
            partialTime.Problems[0].Contains("b.txt") &&
            File.GetLastWriteTime(b) == wanted.AddMinutes(1));
        var denied = FileTimestamp.Change(new[] { TimeReal(a), TimeReal(b) }, wanted,
            _ => { }, CancellationToken.None,
            (path, _, value) =>
            {
                if (path == a) throw new UnauthorizedAccessException();
                File.SetLastWriteTime(path, value);
            });
        Check("timestamp permission failure is reported without stopping rest",
            denied.Done == 1 && denied.Problems.Count == 1 &&
            denied.Problems[0].Contains(L.T("permissionDenied")));
        var link = Path.Combine(root, "link.txt");
        File.CreateSymbolicLink(link, a);
        var beforeTime = File.GetLastWriteTime(a);
        var linked = FileTimestamp.Change(new[] { TimeReal(link) },
            wanted.AddDays(1), _ => { }, CancellationToken.None);
        Check("timestamp does not follow a link",
            linked.Done == 0 && linked.Problems.Count == 1 &&
            linked.Problems[0].Contains(L.T("timestampLink")) &&
            File.GetLastWriteTime(a) == beforeTime);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelled = FileTimestamp.Change(new[] { TimeReal(a), TimeReal(b) },
            wanted.AddDays(2), _ => { }, cts.Token);
        Check("timestamp cancellation reports unprocessed items",
            cancelled.Cancelled && cancelled.Done == 0 &&
            cancelled.Unprocessed == 2);
    }
    finally { Directory.Delete(root, true); }

    var parent = FilerCore.ParentEntry("/x");
    var one = E("one.txt"); var two = E("two.txt"); var cursor = E("cursor.txt");
    var markedState = new DisplayState(new[] { parent, one, two, cursor }, 3,
        new HashSet<string> { one.FullPath, two.FullPath });
    var markedItems = FilerCore.SelectedItems(markedState);
    Check("B marked names and Ctrl+B marked full paths are one per line",
        SelectionText.ForItems(markedItems, false) == "one.txt\r\ntwo.txt" &&
        SelectionText.ForItems(markedItems, true) == "/x/one.txt\r\n/x/two.txt");
    Check("B without marks uses cursor and parent row has no target",
        SelectionText.ForItems(FilerCore.SelectedItems(
            new DisplayState(new[] { parent, cursor }, 1,
                new HashSet<string>())), false) == "cursor.txt" &&
        FilerCore.SelectedItems(new DisplayState(
            new[] { parent, cursor }, 0, new HashSet<string>())).Count == 0 &&
        SelectionText.ForItems(new[] { parent }, true) == "");
    Check("clipboard notice closes with Enter Esc Space only",
        ClipboardNoticeRules.ClosesWith('\r') &&
        ClipboardNoticeRules.ClosesWith('\x1b') &&
        ClipboardNoticeRules.ClosesWith(' ') &&
        !ClipboardNoticeRules.ClosesWith('B') &&
        !ClipboardNoticeRules.ClosesWith('\0'));
    Check("clipboard notice title and hint exist in every language",
        L.Codes.All(c => L.Catalog(c)["clipboardTitle"].Length > 0 &&
            L.Catalog(c)["clipboardCloseHint"].Contains("Enter") &&
            L.Catalog(c)["clipboardCloseHint"].Contains("Esc")));
    Check("status line puts result and reason before sort",
        StatusLine.Compose("", "notice", "message", "config",
            new[] { "filter" }, "sort") ==
            "notice    message    config    filter    sort" &&
        StatusLine.Compose("working", "", "", "",
            Array.Empty<string>(), "sort") == "working    sort" &&
        StatusLine.Compose("", "", "", "", Array.Empty<string>(), "sort") == "sort");
    Check("status summary yields full width to any result or reason",
        StatusLine.ShowSummary("", "", "", "") &&
        !StatusLine.ShowSummary("x", "", "", "") &&
        !StatusLine.ShowSummary("", "x", "", "") &&
        !StatusLine.ShowSummary("", "", "x", "") &&
        !StatusLine.ShowSummary("", "", "", "x"));
    Check("execute window only for the old direct executable set",
        new[] { "a.exe", "a.COM", "a.bat", "a.cmd", "a.msi", "a.lnk" }
            .All(RunCommandLine.IsDirectExecutable) &&
        !new[] { "a.txt", "a.mp4", "a.ps1", "a.js", "a", "a.exe.txt" }
            .Any(RunCommandLine.IsDirectExecutable));
    Check("execute window keeps quoted spaces and adds arguments",
        RunCommandLine.Initial("/x/my app.exe") == "\"/x/my app.exe\"" &&
        RunCommandLine.TryParse("\"/x/my app.exe\" -a \"b c\"", "/x",
            out var runFile, out var runArgs) &&
        runFile == "/x/my app.exe" && runArgs == "-a \"b c\"" &&
        RunCommandLine.TryParse("\"/x/my app.exe\"", "/x",
            out var plainFile, out var plainArgs) &&
        plainFile == "/x/my app.exe" && plainArgs == "");
    Check("execute window edited relative name and bad lines",
        RunCommandLine.TryParse("other.exe /q", "/x",
            out var relFile, out var relArgs) &&
        relFile == "/x/other.exe" && relArgs == "/q" &&
        !RunCommandLine.TryParse("", "/x", out _, out _) &&
        !RunCommandLine.TryParse("\"/x/unclosed.exe", "/x", out _, out _) &&
        !RunCommandLine.TryParse("\"\"", "/x", out _, out _));
    // 実行窓の状態ファイルは exe の隣へ。表示中フォルダへ書くと
    // 関係ないフォルダに REMUJP_config ができる（v0.1.56 実機）。
    // 状態の保存先（exe側）と相対パスの解決先（表示中フォルダ）が
    // 別々の引数であることを、規則と読み書きの往復で固定する。
    {
        var splitRoot = Path.Combine(Path.GetTempPath(),
            "remujp-exec-split-" + Guid.NewGuid().ToString("N"));
        var exeHome = Path.Combine(splitRoot, "exe-home");
        var viewing = Path.Combine(splitRoot, "youtube-download");
        Directory.CreateDirectory(exeHome);
        Directory.CreateDirectory(viewing);
        try
        {
            Check("execute window state path is beside the exe",
                ExecutePromptRules.StateFileName == "window-execute.txt" &&
                ConfigFiles.FileNames.Contains(ExecutePromptRules.StateFileName) &&
                ExecutePromptRules.StateFilePath(exeHome) ==
                    Path.Combine(exeHome, "REMUJP_config", "window-execute.txt"));
            Check("execute window state roundtrips beside the exe only",
                WindowStateFile.Save(exeHome, ExecutePromptRules.StateFileName,
                    new WindowRect(120, 90, 800, 600)) &&
                File.Exists(ExecutePromptRules.StateFilePath(exeHome)) &&
                WindowStateFile.Load(exeHome, ExecutePromptRules.StateFileName,
                    new[] { new WindowRect(0, 0, 1920, 1040) }) ==
                    new WindowRect(120, 90, 800, 600) &&
                !Directory.Exists(Path.Combine(viewing, "REMUJP_config")) &&
                RunCommandLine.TryParse("other.exe /q", viewing,
                    out var splitFile, out _) &&
                splitFile == Path.Combine(viewing, "other.exe"));
        }
        finally { try { Directory.Delete(splitRoot, recursive: true); } catch { } }
    }
    Check("execute window words exist in every language",
        L.Codes.All(c => L.Catalog(c)["executeTitle"].Length > 0 &&
            L.Catalog(c)["executeLabel"].Length > 0 &&
            L.Catalog(c)["executeHint"].Contains("Enter") &&
            L.Catalog(c)["executeMissing"].Contains("{0}")));
    Check("keys list shows B Ctrl+B and Ctrl+T in every language",
        L.Codes.All(c => L.Catalog(c)["keysPlain"].Contains("\nB   ") &&
            L.Catalog(c)["keysCtrl"].Contains("Ctrl+B") &&
            L.Catalog(c)["keysCtrl"].Contains("Ctrl+T")));
}


// --- Nの名前変更の初期選択（窓そのものはWindows実機のみ） ---
Check("rename selects file stem only, last dot wins",
    RenameSelection.Length("song.txt", false) == 4 &&
    RenameSelection.Length("a.b.c.txt", false) == 5 &&
    RenameSelection.Length(".config.json", false) == 7 &&
    RenameSelection.Length("今日の練習.mp4", false) == 5);
Check("rename selects all without a real extension",
    RenameSelection.Length("README", false) == 6 &&
    RenameSelection.Length(".txt", false) == 4 &&
    RenameSelection.Length("name.", false) == 5 &&
    RenameSelection.Length("", false) == 0 &&
    RenameSelection.Length(null, false) == 0);
Check("rename folder is never cut at a dot",
    RenameSelection.Length("my.folder", true) == 9 &&
    RenameSelection.Length("folder", true) == 6);

// --- プロパティ（Alt+Enter／メニュー。窓そのものはWindows実機のみ） ---
{
    var parent = new FileEntry("..", "/", true, 0, new DateTime(2026, 1, 1),
        FileAttributes.Directory, IsParent: true);
    var a = E("a.mp4"); var b = E("b.txt"); var dir = E("dir", dir: true);
    var items = new[] { parent, dir, a, b };
    bool All(string _) => true;
    Check("properties key is Alt+Enter only",
        FilePropertiesRules.IsKey(true, false, false, true, false) &&
        !FilePropertiesRules.IsKey(false, false, false, true, false) &&
        !FilePropertiesRules.IsKey(true, true, false, true, false) &&
        !FilePropertiesRules.IsKey(true, false, true, true, false) &&
        !FilePropertiesRules.IsKey(true, false, false, false, false));
    Check("properties key never fires in incremental search",
        !FilePropertiesRules.IsKey(true, false, false, true, true));
    Check("properties cursor file and folder",
        FilePropertiesRules.Plan(new DisplayState(items, 2, new HashSet<string>()), All)
            .Paths.SequenceEqual(new[] { "/x/a.mp4" }) &&
        FilePropertiesRules.Plan(new DisplayState(items, 1, new HashSet<string>()), All)
            .Paths.SequenceEqual(new[] { "/x/dir" }));
    Check("properties parent row and empty list have no target",
        FilePropertiesRules.Plan(new DisplayState(items, 0, new HashSet<string>()), All)
            .Paths.Count == 0 &&
        FilePropertiesRules.Plan(new DisplayState(
            Array.Empty<FileEntry>(), -1, new HashSet<string>()), All).Paths.Count == 0);
    var marked = FilePropertiesRules.Plan(new DisplayState(items, 0,
        new HashSet<string> { "/x/a.mp4", "/x/b.txt", "/" }), All);
    Check("properties marks win, stay in list order, parent excluded",
        marked.IsMulti && marked.Paths.SequenceEqual(new[] { "/x/a.mp4", "/x/b.txt" }));
    var gone = FilePropertiesRules.Plan(new DisplayState(items, 2,
        new HashSet<string> { "/x/a.mp4", "/x/b.txt" }), x => x.EndsWith("b.txt"));
    Check("properties missing local item is dropped and counted",
        !gone.IsMulti && gone.Missing == 1 &&
        gone.Paths.SequenceEqual(new[] { "/x/b.txt" }) &&
        FilePropertiesRules.Plan(new DisplayState(items, 2, new HashSet<string>()),
            _ => false) is { Paths.Count: 0, Missing: 1 });
    var unc = new FileEntry("song.mp4", @"\\server\share\song.mp4", false, 1,
        new DateTime(2026, 1, 1), FileAttributes.Normal);
    Check("properties UNC is not probed for existence",
        FilePropertiesRules.IsUnc(unc.FullPath) && FilePropertiesRules.IsUnc("//s/h") &&
        !FilePropertiesRules.IsUnc("/x/a") && !FilePropertiesRules.IsUnc(null) &&
        FilePropertiesRules.Plan(new DisplayState(new[] { unc }, 0,
            new HashSet<string>()), _ => throw new IOException("must not ask"))
            .Paths.Count == 1);
    Check("properties uncheckable local item is left to Windows",
        FilePropertiesRules.Plan(new DisplayState(items, 2, new HashSet<string>()),
            _ => throw new IOException("synthetic")).Paths.Count == 1);
    Check("properties words and key exist in every language",
        L.Codes.All(c => L.Catalog(c)["menuProperties"].Contains("Alt+Enter") &&
            L.Catalog(c)["propertiesGone"].Length > 0 &&
            L.Catalog(c)["propertiesSkipped"].Contains("{0}") &&
            L.Catalog(c)["propertiesFailed"].Length > 0 &&
            L.Catalog(c)["propertiesFailedReason"].Contains("{0}") &&
            L.Catalog(c)["keysPlain"].Contains("Alt+Enter")));
}

// --- プロパティを出す進め方（窓そのものはWindows実機のみ） ---
{
    // 相互運用の定数。SHOP_FILEPATH の取り違え（0x1を渡して
    // プリンター名扱いにした）で窓が出なかったので、値を固定する。
    Check("properties verb and mask constants are the shell's values",
        ShellProperties.PropertiesVerb == "properties" &&
        ShellProperties.SeeMaskInvokeIdList == 0x0000000C);
    Check("properties execute info layout is the x64 size",
        IntPtr.Size != 8 ||
        Marshal.SizeOf<ShellProperties.ShellExecuteInfo>() == 112);

    var oneCalls = new List<string>();
    var multiCalls = 0;
    bool OkOne(IntPtr _, string path, out string? error)
    { error = null; oneCalls.Add(path); return true; }
    bool FailOne(IntPtr _, string path, out string? error)
    { error = "one failed: " + path; oneCalls.Add(path); return false; }
    bool OkMulti(IReadOnlyList<string> _, out string? error)
    { error = null; multiCalls++; return true; }
    bool FailMulti(IReadOnlyList<string> _, out string? error)
    { error = "multi failed"; multiCalls++; return false; }

    oneCalls.Clear(); multiCalls = 0;
    Check("properties single goes straight to the one-item route",
        ShellProperties.TryShow(IntPtr.Zero, new[] { "/x/a.mp4" },
            OkOne, OkMulti, out var singleError) &&
        singleError is null && multiCalls == 0 &&
        oneCalls.SequenceEqual(new[] { "/x/a.mp4" }));
    Check("properties single failure keeps its reason",
        !ShellProperties.TryShow(IntPtr.Zero, new[] { "/x/a.mp4" },
            FailOne, OkMulti, out var singleFailError) &&
        singleFailError == "one failed: /x/a.mp4");
    Check("properties empty target shows nothing and fails",
        !ShellProperties.TryShow(IntPtr.Zero, Array.Empty<string>(),
            OkOne, OkMulti, out _));
    oneCalls.Clear(); multiCalls = 0;
    Check("properties multi uses the combined window when it works",
        ShellProperties.TryShow(IntPtr.Zero, new[] { "/x/a.mp4", "/x/b.txt" },
            OkOne, OkMulti, out var multiError) &&
        multiError is null && multiCalls == 1 && oneCalls.Count == 0);
    oneCalls.Clear(); multiCalls = 0;
    Check("properties multi falls back to one by one and succeeds",
        ShellProperties.TryShow(IntPtr.Zero, new[] { "/x/a.mp4", "/x/b.txt" },
            OkOne, FailMulti, out var fallbackError) &&
        fallbackError is null && multiCalls == 1 &&
        oneCalls.SequenceEqual(new[] { "/x/a.mp4", "/x/b.txt" }));
    bool SecondFails(IntPtr _, string path, out string? error)
    {
        oneCalls.Add(path);
        error = path.EndsWith("b.txt") ? "one failed: " + path : null;
        return error is null;
    }
    oneCalls.Clear(); multiCalls = 0;
    Check("properties multi partial fallback fails with the reason",
        !ShellProperties.TryShow(IntPtr.Zero, new[] { "/x/a.mp4", "/x/b.txt" },
            SecondFails, FailMulti, out var partialError) &&
        partialError == "one failed: /x/b.txt" &&
        oneCalls.SequenceEqual(new[] { "/x/a.mp4", "/x/b.txt" }));
}

// --- 開始フォルダ（引数 → filer.txt の start → 今までどおり） ---
{
    Check("start folder argument wins over filer.txt",
        StartFolder.Choose(new[] { "/arg", "/config" }, "/home", _ => true)
            is { Path: "/arg", Rejected: null });
    Check("start folder empty keeps the old place",
        StartFolder.Choose(new string?[] { null, "  " }, "/home", _ => true)
            is { Path: "/home", Rejected: null });
    Check("start folder missing argument falls to config with the reason",
        StartFolder.Choose(new[] { "/gone", "/config" }, "/home",
            x => x == "/config") is { Path: "/config", Rejected: "/gone" });
    Check("start folder unreadable or gone falls to the old place",
        StartFolder.Choose(new[] { "/gone", "/locked" }, "/home", _ => false)
            is { Path: "/home", Rejected: "/gone" } &&
        StartFolder.Choose(new[] { "/x" }, "/home",
            _ => throw new IOException("synthetic")).Path == "/home");
    var uncWatch = System.Diagnostics.Stopwatch.StartNew();
    var uncChoice = StartFolder.Choose(new[] { @"\\silent\share" }, "/home",
        _ => { Thread.Sleep(5000); return true; },
        TimeSpan.FromMilliseconds(150));
    uncWatch.Stop();
    Check("start folder silent UNC does not hold up startup",
        uncChoice.Path == "/home" && uncChoice.Rejected is not null &&
        uncWatch.ElapsedMilliseconds < 3000);
    Check("start folder answering UNC is used",
        StartFolder.Choose(new[] { @"\\server\share" }, "/home", _ => true)
            .Path == @"\\server\share");
    Check("start folder quotes, relative and empty",
        StartFolder.Normalize("  \"/x/my folder\" ", "/base") == "/x/my folder" &&
        StartFolder.Normalize("sub", "/base") == "/base/sub" &&
        StartFolder.Normalize(" ", "/base") is null &&
        StartFolder.Normalize(null, "/base") is null);
    var filer = "# note\r\neditor = e.exe\r\n# start = /old-comment\r\n" +
        "start = /old\r\nlanguage = ja\r\nstart = /dup\r\n";
    var rewritten = StartFolder.Rewrite(filer, "/new");
    Check("filer.txt start replaced in place, other lines kept",
        rewritten.Contains("# note") && rewritten.Contains("editor = e.exe") &&
        rewritten.Contains("# start = /old-comment") &&
        rewritten.Contains("language = ja") &&
        rewritten.Split("start = /new").Length == 2 &&
        !rewritten.Contains("/dup") &&
        rewritten.IndexOf("start = /new") < rewritten.IndexOf("language"));
    Check("filer.txt start cleared, appended and created",
        !StartFolder.Rewrite(filer, "").Contains("start = /old\r") &&
        StartFolder.Rewrite("editor = e.exe\r\n", "/x")
            .EndsWith("start = /x\r\n") &&
        StartFolder.Rewrite(null, "/x") == "start = /x\r\n" &&
        StartFolder.Rewrite(null, "") == "");
    var startDir = Path.Combine(Path.GetTempPath(),
        "remujp-start-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(startDir);
    try
    {
        Check("start folder save creates, rereads and keeps other lines",
            StartFolder.Save(startDir, "", out _) &&
            !File.Exists(ConfigFiles.PathFor(startDir, "filer.txt")) &&
            StartFolder.Save(startDir, "/x/start", out _) &&
            FilerConfig.Load(startDir).StartPath == "/x/start");
        File.AppendAllText(ConfigFiles.PathFor(startDir, "filer.txt"), "language = ja\r\n");
        Check("start folder save again and clear",
            StartFolder.Save(startDir, "/y", out _) &&
            FilerConfig.Load(startDir).StartPath == "/y" &&
            File.ReadAllText(ConfigFiles.PathFor(startDir, "filer.txt"))
                .Contains("language = ja") &&
            StartFolder.Save(startDir, null, out _) &&
            FilerConfig.Load(startDir).StartPath is null);
        Check("start folder can open a real empty folder only",
            StartFolder.CanOpen(startDir) &&
            !StartFolder.CanOpen(Path.Combine(startDir, "missing")));
    }
    finally { try { Directory.Delete(startDir, true); } catch { } }
    Check("start folder words exist in every language",
        L.Codes.All(c => L.Catalog(c)["settingsStartFolder"].Length > 0 &&
            L.Catalog(c)["startFolderCurrent"].Length > 0 &&
            L.Catalog(c)["startFolderHint"].Contains("filer.txt") &&
            L.Catalog(c)["startFolderFailed"].Contains("{0}") &&
            L.Catalog(c)["startFolderSaveFailed"].Contains("{0}")));
}

// --- 移動直後のカーソルは点点（親へ戻る時だけ例外） ---
{
    var dotSnap = new FolderSnapshot("/example/sub",
        new[] { E("b.txt", day: 9), E("a.mp3", day: 1), E("dir", dir: true) },
        null, null, DateTime.Now, "/example");
    Check("just entered, jumped or started: dot-dot row in any sort",
        new[] { SortKind.Name, SortKind.Date, SortKind.Size, SortKind.None }
            .All(kind => new[] { false, true }.All(desc =>
                FilerCore.BuildDisplay(dotSnap,
                    new ViewOptions(Sort: kind, Descending: desc), null, -1, null)
                    is { Cursor: 0, Current: { IsParent: true } })));
    Check("root without dot-dot: first item, empty root no cursor",
        FilerCore.BuildDisplay(Snap(E("b.txt"), E("a.txt")), new ViewOptions(),
            null, -1, null) is { Cursor: 0, Current: { Name: "a.txt" } } &&
        FilerCore.BuildDisplay(Snap(), new ViewOptions(), null, -1, null).Cursor == -1);
    Check("reload and watcher keep the cursor item, not the top",
        FilerCore.BuildDisplay(dotSnap, new ViewOptions(), "/x/b.txt", 3, null)
            .Current?.Name == "b.txt" &&
        FilerCore.BuildDisplay(dotSnap with
            { Items = dotSnap.Items.Concat(new[] { E("c.txt") }).ToArray() },
            new ViewOptions(), "/x/b.txt", 3, null).Current?.Name == "b.txt");
    Check("cursor item deleted on reload: near place, not the top",
        FilerCore.BuildDisplay(dotSnap with
            { Items = dotSnap.Items.Where(x => x.Name != "b.txt").ToArray() },
            new ViewOptions(), "/x/b.txt", 3, null).Cursor == 2);
    Check("sort and filter keep the cursor item",
        FilerCore.BuildDisplay(dotSnap,
            new ViewOptions(Sort: SortKind.Date, Descending: true),
            "/x/b.txt", 3, null).Current?.Name == "b.txt" &&
        FilerCore.BuildDisplay(dotSnap, new ViewOptions(Wildcard: "*.txt"),
            "/x/b.txt", 3, null).Current?.Name == "b.txt" &&
        FilerCore.BuildDisplay(dotSnap, new ViewOptions(Search: "b"),
            "/x/b.txt", 3, null).Current?.Name == "b.txt");
    Check("parent move still lands on the folder just left",
        FilerCore.BuildDisplay(dotSnap, new ViewOptions(), "/x/dir", -1, null)
            .Current?.Name == "dir");
}

// --- 上部3行と長い名前（名前へ窓いっぱい、超長名だけ中略） ---
{
    // 合成フォント: 半角8px、全角16px。実機の名前は使わない。
    static int Measure(string s) =>
        s.EnumerateRunes().Sum(r => r.Value < 128 ? 8 : 16);
    Check("header is three rows: path, name only, details",
        HeaderLayout.RowCount == 3 && HeaderLayout.Height == 78 &&
        HeaderLayout.PathRow == 0 && HeaderLayout.FileRow == 1 &&
        HeaderLayout.DetailsRow == 2 && HeaderLayout.FullWidthSpan == 3);
    var longName = "File  合成の長い名前です 材質と形と改造の説明を並べた題名 その２解説.txt";
    Check("long japanese name fits the full name row untouched",
        Measure(longName) <= 1064 &&
        HeaderText.Fit(longName, 1064, Measure) == longName);
    var ultra = "File  " + string.Concat(Enumerable.Repeat("あいうえお", 40)) +
        " その２解説.mp4";
    var fitted = HeaderText.Fit(ultra, 640, Measure);
    Check("ultra long name keeps the start and the important end",
        Measure(fitted) <= 640 && fitted.StartsWith("File  あいうえお") &&
        fitted.Contains("…") && fitted.EndsWith(" その２解説.mp4"), fitted);
    var narrow = HeaderText.Fit(ultra, 160, Measure);
    Check("narrow window still keeps the extension",
        Measure(narrow) <= 160 && narrow.Contains("…") &&
        narrow.EndsWith(".mp4"), narrow);
    var path = @"Path  X:\" + string.Join(@"\",
        Enumerable.Repeat("合成の長いフォルダ名", 12)) + @"\今のフォルダ";
    var fittedPath = HeaderText.Fit(path, 640, Measure);
    Check("long path keeps the drive and the current folder",
        Measure(fittedPath) <= 640 && fittedPath.StartsWith(@"Path  X:\") &&
        fittedPath.EndsWith(@"\今のフォルダ"), fittedPath);
    Check("header text exact fit, empty and no width",
        HeaderText.Fit("あい", 32, Measure) == "あい" &&
        HeaderText.Fit("", 640, Measure) == "" &&
        HeaderText.Fit(null, 640, Measure) == "" &&
        HeaderText.Fit(longName, 0, Measure) == "" &&
        HeaderText.Fit(longName, 8, Measure) == "");
    var emoji = HeaderText.Fit(
        string.Concat(Enumerable.Repeat("🎸", 30)) + " その３.mp4", 240, Measure);
    Check("middle ellipsis never splits a surrogate pair",
        Measure(emoji) <= 240 && emoji.EndsWith(" その３.mp4") &&
        emoji.EnumerateRunes().All(r => r.Value != 0xFFFD), emoji);
    // カーソルを動かしても、名前行はその1件の名前だけを全幅で受ける。
    // 一覧の列設定2種は一覧側だけの話で、名前行の幅は変わらない。
    var names = new[]
    {
        "合成の長い名前です 材質と形と改造の説明を並べた題名 その２解説.txt",
        "別の合成の長い名前です 部品と寸法と手順を並べた題名 その５.mp4",
    };
    var state = FilerCore.BuildDisplay(
        Snap(E(names[0]), E(names[1], day: 2)), new ViewOptions(), null, -1, null);
    var standard = new DisplaySettings();
    var compact = standard.Clone();
    compact.ApplyCompactColumns();
    Check("cursor move and both column settings keep the full name row",
        Enumerable.Range(0, state.Items.Count).All(i =>
            HeaderText.Fit("File  " + state.Items[i].Name, 1064, Measure) ==
                "File  " + state.Items[i].Name) &&
        compact.NameWidth(1080, 52, 54) > standard.NameWidth(1080, 52, 54) &&
        HeaderLayout.FullWidthSpan == 3);
}


// --- 並びを覚える（移動・新しい窓・再起動で名前順へ戻らない） ---
{
    // 窓の設定は移動で作り直されない。同じ設定のまま、入ったフォルダ・
    // ジャンプ先・別ドライブのルート相当を組み直しても日付順のまま。
    // 属性枠の固定順と移動直後の点点も一緒に見る。
    var window = new DisplaySettings { Sort = SortKind.Date, Descending = true };
    static FolderSnapshot At(string path, string? parent) => new(path, new[]
    {
        E("old.txt", day: 1), E("new.txt", day: 9), E("mid.txt", day: 5),
        E("dir", dir: true, day: 2),
        E("ro.txt", day: 3, attrs: FileAttributes.ReadOnly),
        E("hid.txt", day: 4, attrs: FileAttributes.Hidden),
        E("sys.txt", day: 6, attrs: FileAttributes.System),
    }, null, null, DateTime.Now, parent);
    static DisplayState Show(FolderSnapshot snap, DisplaySettings set) =>
        FilerCore.BuildDisplay(snap,
            new ViewOptions(Sort: set.Sort, Descending: set.Descending,
                Settings: set), null, -1, null);
    var entered = Show(At("/example/sub", "/example"), window);
    var jumped = Show(At("/elsewhere/jump", "/elsewhere"), window);
    var drive = Show(At("/other-drive", null), window);
    string[] dateDesc = { "sys.txt", "hid.txt", "ro.txt", "dir",
        "new.txt", "mid.txt", "old.txt" };
    Check("date descending follows folder, jump and drive, frames fixed",
        entered.Items.Skip(1).Select(x => x.Name).SequenceEqual(dateDesc) &&
        jumped.Items.Skip(1).Select(x => x.Name).SequenceEqual(dateDesc) &&
        drive.Items.Select(x => x.Name).SequenceEqual(dateDesc) &&
        entered.Current is { IsParent: true } &&
        jumped.Current is { IsParent: true } && drive.Cursor == 0);
    window.Sort = SortKind.Name;
    window.Descending = false;
    Check("name sort also follows the next folder",
        Show(At("/example/sub", "/example"), window).Items.Skip(5)
            .Select(x => x.Name)
            .SequenceEqual(new[] { "mid.txt", "new.txt", "old.txt" }));

    // 新しい窓は開いた窓の写し。その後は窓ごとに別々にできる。
    var source = new DisplaySettings { Sort = SortKind.Date, Descending = true };
    var opened = source.Clone();
    opened.Sort = SortKind.Size;
    opened.Descending = false;
    Check("new window inherits the sort, then windows stay independent",
        source.Sort == SortKind.Date && source.Descending &&
        opened.Sort == SortKind.Size && !opened.Descending);

    var handwritten = "# my notes\r\nsort = name\r\nsize_width=111\r\n" +
        "sort=size\r\n# order=ascending\r\ncategory.file=front | 1,2,3 | \r\n";
    var rewritten = DisplaySettings.RewriteSort(handwritten,
        SortKind.Date, descending: true);
    var reparsed = DisplaySettings.Parse(rewritten);
    Check("sort rewrite keeps other lines, dedupes and adds order",
        reparsed.Sort == SortKind.Date && reparsed.Descending &&
        reparsed.SizeWidth == 111 &&
        reparsed.Category("file").Color == Color.FromArgb(1, 2, 3) &&
        rewritten.Contains("# my notes") &&
        rewritten.Contains("# order=ascending") &&
        rewritten.Split("\r\n").Count(x => x.StartsWith("sort=")) == 1 &&
        rewritten.Split("\r\n").Count(x => x.StartsWith("order=")) == 1);
    Check("every sort kind and direction round-trips through the text",
        Enum.GetValues<SortKind>().All(kind => new[] { false, true }.All(desc =>
            DisplaySettings.Parse(DisplaySettings.RewriteSort(null, kind, desc))
                is { } back && back.Sort == kind && back.Descending == desc)));

    var ffHandwritten = "# my notes\r\nfolder_first=false\r\nsort=name\r\n" +
        "folder_first=true\r\n";
    var ffRewritten = DisplaySettings.RewriteFolderFirst(ffHandwritten, false);
    Check("folder-first rewrite keeps other lines and dedupes",
        !DisplaySettings.Parse(ffRewritten).FolderFirst &&
        DisplaySettings.Parse(ffRewritten).Sort == SortKind.Name &&
        ffRewritten.Contains("# my notes") &&
        ffRewritten.Split("\r\n").Count(x => x.StartsWith("folder_first=")) == 1);
    Check("folder-first rewrite adds the line when missing and round-trips",
        new[] { false, true }.All(v =>
            DisplaySettings.Parse(DisplaySettings.RewriteFolderFirst(
                "sort=size\r\n", v)).FolderFirst == v &&
            DisplaySettings.Parse(DisplaySettings.RewriteFolderFirst(null, v))
                .FolderFirst == v));

    var nameOnlyBase = new DisplaySettings
    {
        Sort = SortKind.Date, Descending = true,
        FolderFirst = true, Classification = true,
    };
    nameOnlyBase.ToggleNameOnly();
    Check("name-only mode drops folder-first and classification, name ascending",
        nameOnlyBase is { NameOnly: true, Sort: SortKind.Name, Descending: false,
            FolderFirst: false, Classification: false });
    var nameOnlyBack = DisplaySettings.Parse(nameOnlyBase.Serialize());
    Check("name-only state and the saved sort round-trip through the text",
        nameOnlyBack is { NameOnly: true, SavedSort: SortKind.Date,
            SavedDescending: true, SavedFolderFirst: true,
            SavedClassification: true });
    nameOnlyBack.ToggleNameOnly();
    Check("leaving name-only mode restores the saved sort exactly",
        nameOnlyBack is { NameOnly: false, Sort: SortKind.Date, Descending: true,
            FolderFirst: true, Classification: true });

    var sortDir = Path.Combine(Path.GetTempPath(),
        "remujp-sort-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(sortDir);
    try
    {
        var displayPath = ConfigFiles.PathFor(sortDir, "display.txt");
        // display.txt が無い所でキーだけ押しても、次回起動に残る。
        Check("key sort creates display.txt and the next start reads it",
            new DisplaySettings { Sort = SortKind.Date, Descending = true }
                .SaveSort(displayPath, out _) &&
            FilerConfig.Load(sortDir).Display is
                { Sort: SortKind.Date, Descending: true });
        // 設定窓の保存（全体を書く経路）でも並びが残り、その後の
        // キー保存は設定窓で決めた列や色を巻き戻さない。
        var fromDialog = FilerConfig.Load(sortDir).Display.Clone();
        fromDialog.Sort = SortKind.Size;
        fromDialog.Descending = true;
        fromDialog.SizeWidth = 111;
        fromDialog.Category("file").Color = Color.FromArgb(1, 2, 3);
        fromDialog.Save(displayPath);
        Check("settings window sort survives the next start",
            FilerConfig.Load(sortDir).Display is
                { Sort: SortKind.Size, Descending: true, SizeWidth: 111 });
        Check("key sort after the settings window keeps columns and colours",
            new DisplaySettings { Sort = SortKind.Date }
                .SaveSort(displayPath, out _) &&
            FilerConfig.Load(sortDir).Display is
                { Sort: SortKind.Date, Descending: false, SizeWidth: 111 } &&
            FilerConfig.Load(sortDir).Display.Category("file").Color ==
                Color.FromArgb(1, 2, 3));
        // 窓が複数あっても、ファイルに残るのは最後に変えたもの。
        var first = new DisplaySettings { Sort = SortKind.Date, Descending = true };
        var second = new DisplaySettings { Sort = SortKind.Extension };
        Check("last changed window wins the saved sort",
            first.SaveSort(displayPath, out _) &&
            second.SaveSort(displayPath, out _) &&
            FilerConfig.Load(sortDir).Display is
                { Sort: SortKind.Extension, Descending: false } &&
            first.Sort == SortKind.Date && first.Descending);
        // 書けない場所（フォルダのつもりがファイル）でも落ちない。
        var blocker = Path.Combine(sortDir, "blocker");
        File.WriteAllText(blocker, "x");
        Check("unwritable sort save reports a reason instead of throwing",
            !first.SaveSort(Path.Combine(blocker, "display.txt"), out var why) &&
            !string.IsNullOrEmpty(why) && first.Sort == SortKind.Date);
    }
    finally { try { Directory.Delete(sortDir, true); } catch { } }
}

// --- 起動は前回閉じたフォルダ中心（引数 → 前回 → 開始設定 → 既定） ---
{
    Check("startup explicit argument wins over last and configured",
        StartFolder.ChooseStartup("/arg", "/last", "/config", "/home", _ => true)
            is { Path: "/arg", Rejected: null, Source: StartFolder.Source.Argument });
    Check("startup last folder wins over configured start",
        StartFolder.ChooseStartup(null, "/last", "/config", "/home", _ => true)
            is { Path: "/last", Rejected: null, Source: StartFolder.Source.Last });
    Check("startup without a last record uses configured, then the old place",
        StartFolder.ChooseStartup(null, null, "/config", "/home", _ => true)
            is { Path: "/config", Source: StartFolder.Source.Configured } &&
        StartFolder.ChooseStartup(" ", "", null, "/home", _ => true)
            is { Path: "/home", Rejected: null, Source: StartFolder.Source.Fallback });
    Check("startup gone last folder falls to configured with its reason",
        StartFolder.ChooseStartup(null, "/gone", "/config", "/home",
            x => x == "/config") is
            { Path: "/config", Rejected: "/gone",
              RejectedSource: StartFolder.Source.Last,
              Source: StartFolder.Source.Configured });
    Check("startup gone last and configured falls home, last reason kept",
        StartFolder.ChooseStartup(null, "/gone", "/locked", "/home", _ => false) is
            { Path: "/home", Rejected: "/gone",
              RejectedSource: StartFolder.Source.Last } &&
        StartFolder.ChooseStartup("/bad-arg", "/last", "/config", "/home",
            x => x == "/last") is
            { Path: "/last", Rejected: "/bad-arg",
              RejectedSource: StartFolder.Source.Argument });
    var probes = 0;
    var silentWatch = System.Diagnostics.Stopwatch.StartNew();
    var silent = StartFolder.ChooseStartup(null, @"\\silent\share",
        @"\\SILENT\share", "/home",
        _ => { Interlocked.Increment(ref probes); Thread.Sleep(5000); return true; },
        TimeSpan.FromMilliseconds(150));
    silentWatch.Stop();
    Check("startup silent last UNC is cut off once and does not hold startup",
        silent.Path == "/home" && silent.RejectedSource == StartFolder.Source.Last &&
        probes == 1 && silentWatch.ElapsedMilliseconds < 3000 &&
        StartFolder.ChooseStartup(null, @"\\server\share", "/config", "/home",
            _ => true).Path == @"\\server\share");

    var lastDir = Path.Combine(Path.GetTempPath(),
        "remujp-last-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(lastDir);
    try
    {
        var filerPath = ConfigFiles.PathFor(lastDir, "filer.txt");
        ConfigFiles.Ensure(lastDir);
        File.WriteAllText(filerPath,
            "# my notes\r\neditor = e.exe\r\n# last_folder = /comment\r\n" +
            "start = /configured\r\nlast_folder = /old\r\n" +
            "language = ja\r\nlast_folder = /dup\r\n");
        // 窓を2つ閉じた相当。後から閉じた窓のフォルダだけが残り、
        // 手書きの行・コメント・開始フォルダ設定は壊れない。
        Check("last closed window wins and filer.txt other lines stay",
            StartFolder.SaveLast(lastDir, "/first-closed", out _) &&
            StartFolder.SaveLast(lastDir, "/last-closed", out _) &&
            FilerConfig.Load(lastDir) is
                { LastPath: "/last-closed", StartPath: "/configured" } &&
            File.ReadAllText(filerPath) is { } kept &&
            kept.Contains("# my notes") && kept.Contains("editor = e.exe") &&
            kept.Contains("# last_folder = /comment") &&
            kept.Contains("language = ja") && !kept.Contains("/dup") &&
            kept.Split("last_folder = /last-closed").Length == 2 &&
            kept.IndexOf("start = /configured") <
                kept.IndexOf("last_folder = /last-closed"));
        var blocker = Path.Combine(lastDir, "blocker");
        File.WriteAllText(blocker, "x");
        Check("unwritable last-folder save reports a reason instead of throwing",
            !StartFolder.SaveLast(blocker, "/last", out var why) &&
            !string.IsNullOrEmpty(why));
    }
    finally { try { Directory.Delete(lastDir, true); } catch { } }
    Check("last-folder explanation and failure words exist in every language",
        L.Codes.All(c => L.Catalog(c)["startFolderHint"].Contains("filer.txt") &&
            L.Catalog(c)["startFolderHint"].Length > 50 &&
            L.Catalog(c)["lastFolderFailed"].Contains("{0}")) &&
        L.Catalog("ja")["startFolderHint"].Contains("前回終了したフォルダ") &&
        L.Catalog("ja")["startFolderHint"].Contains("記録が無い時・開けない時"));
}



// --- 自前メニュー（対象の決め方と項目の組み立て。表示そのものは
//     主窓の標準ポップアップで、Windows実機のみ） ---
{
    var parent = new FileEntry("..", "/", true, 0, new DateTime(2026, 1, 1),
        FileAttributes.Directory, IsParent: true);
    var items = new[] { parent, E("dir", dir: true), E("a.mp4"), E("b.txt") };
    bool All(string _) => true;
    var marked = new DisplayState(items, 3,
        new HashSet<string> { "/x/a.mp4", "/x/b.txt", "/x/hidden", "/" });
    Check("context menu right click moves the cursor, empty space keeps it",
        ContextMenuRules.CursorFor(marked, 2) == 2 &&
        ContextMenuRules.CursorFor(marked, 0) == 0 &&
        ContextMenuRules.CursorFor(marked, -1) == 3 &&
        ContextMenuRules.CursorFor(marked, 99) == 3);
    Check("context menu marked row takes visible marks only, in list order",
        ContextMenuRules.Plan(marked, "/x", 2, All) is
            { Kind: ContextMenuKind.Items, Missing: 0 } plan &&
        plan.Paths.SequenceEqual(new[] { "/x/a.mp4", "/x/b.txt" }) &&
        marked.Marks.Count == 4);
    Check("context menu unmarked row is that one item and marks stay",
        ContextMenuRules.Plan(marked, "/x", 1, All).Paths
            .SequenceEqual(new[] { "/x/dir" }) &&
        marked.Marks.Contains("/x/a.mp4"));
    Check("context menu parent row, empty space and empty list are the folder background",
        ContextMenuRules.Plan(marked, "/x", 0, All) is
            { Kind: ContextMenuKind.Background } bg &&
        bg.Paths.SequenceEqual(new[] { "/x" }) &&
        ContextMenuRules.Plan(marked, "/x", -1, All).Kind == ContextMenuKind.Background &&
        ContextMenuRules.Plan(new DisplayState(Array.Empty<FileEntry>(), -1,
            new HashSet<string>()), "/x", -1, All).Kind == ContextMenuKind.Background);
    Check("context menu missing local items are dropped and counted",
        ContextMenuRules.Plan(marked, "/x", 2, x => x.EndsWith("b.txt")) is
            { Missing: 1 } gone && gone.Paths.SequenceEqual(new[] { "/x/b.txt" }) &&
        ContextMenuRules.Plan(marked, "/x", 2, _ => false) is
            { Paths.Count: 0, Missing: 2 } &&
        ContextMenuRules.Plan(marked, "/x", -1, _ => false).Paths.Count == 0);
    var unc = new FileEntry("song.mp4", @"\\server\share\song.mp4", false, 1,
        new DateTime(2026, 1, 1), FileAttributes.Normal);
    Check("context menu UNC is not probed and uncheckable local is kept",
        ContextMenuRules.Plan(new DisplayState(new[] { unc }, 0,
            new HashSet<string>()), @"\\server\share", 0,
            _ => throw new IOException("must not ask")).Paths.Count == 1 &&
        ContextMenuRules.Plan(marked, "/x", 1,
            _ => throw new IOException("synthetic")).Paths.Count == 1);
    Check("context menu key is Menu or Shift+F10, never in search",
        ContextMenuRules.IsKey(true, false, false, false, false, false) &&
        ContextMenuRules.IsKey(true, false, false, true, false, false) &&
        ContextMenuRules.IsKey(false, true, false, true, false, false) &&
        !ContextMenuRules.IsKey(false, true, false, false, false, false) &&
        !ContextMenuRules.IsKey(false, false, false, false, false, false) &&
        !ContextMenuRules.IsKey(true, false, true, false, false, false) &&
        !ContextMenuRules.IsKey(true, false, false, false, true, false) &&
        !ContextMenuRules.IsKey(true, false, false, false, false, true));
    // 項目の組み立て。編集と閲覧と名前変更は1件の時だけ（キー操作が
    // カーソルの1件を見るため）。解凍はファイルの種類によらず常時
    // 出す（2026-12-19本人の設計簡素化）。押した時に解凍できるか
    // どうかはUキーと同じ本体が判断し、メニュー側は対象ごとに
    // 項目を変えない。フォルダでは編集・閲覧は出ない。
    Check("own menu single file always has unpack after pack",
        ContextMenuRules.ItemsMenu(ContextMenuRules.Describe(
            new[] { E("a.mp4") })).SequenceEqual(new[]
        {
            OwnMenuAction.Open, OwnMenuAction.Edit, OwnMenuAction.View,
            OwnMenuAction.Copy, OwnMenuAction.Move,
            OwnMenuAction.CreateShortcut, OwnMenuAction.Pack,
            OwnMenuAction.Unpack,
            OwnMenuAction.CopyName, OwnMenuAction.CopyFullPath,
            OwnMenuAction.Rename, OwnMenuAction.Delete,
            OwnMenuAction.Properties,
        }));
    Check("own menu single zip has the same items as any file",
        ContextMenuRules.ItemsMenu(ContextMenuRules.Describe(
            new[] { E("a.zip") })).SequenceEqual(new[]
        {
            OwnMenuAction.Open, OwnMenuAction.Edit, OwnMenuAction.View,
            OwnMenuAction.Copy, OwnMenuAction.Move,
            OwnMenuAction.CreateShortcut, OwnMenuAction.Pack,
            OwnMenuAction.Unpack,
            OwnMenuAction.CopyName, OwnMenuAction.CopyFullPath,
            OwnMenuAction.Rename, OwnMenuAction.Delete,
            OwnMenuAction.Properties,
        }));
    Check("own menu single folder drops edit and view, keeps unpack",
        ContextMenuRules.ItemsMenu(ContextMenuRules.Describe(
            new[] { E("dir", dir: true) })).SequenceEqual(new[]
        {
            OwnMenuAction.Open,
            OwnMenuAction.Copy, OwnMenuAction.Move,
            OwnMenuAction.CreateShortcut, OwnMenuAction.Pack,
            OwnMenuAction.Unpack,
            OwnMenuAction.CopyName, OwnMenuAction.CopyFullPath,
            OwnMenuAction.Rename, OwnMenuAction.Delete,
            OwnMenuAction.Properties,
        }));
    Check("own menu multiple drops single-only items, unpack always present",
        ContextMenuRules.ItemsMenu(ContextMenuRules.Describe(
            new[] { E("a.mp4"), E("b.txt") })).SequenceEqual(new[]
        {
            OwnMenuAction.Open,
            OwnMenuAction.Copy, OwnMenuAction.Move,
            OwnMenuAction.CreateShortcut, OwnMenuAction.Pack,
            OwnMenuAction.Unpack,
            OwnMenuAction.CopyName, OwnMenuAction.CopyFullPath,
            OwnMenuAction.Delete, OwnMenuAction.Properties,
        }) &&
        ContextMenuRules.ItemsMenu(ContextMenuRules.Describe(
            new[] { E("a.mp4"), E("b.zip"), E("dir", dir: true) })).SequenceEqual(new[]
        {
            OwnMenuAction.Open,
            OwnMenuAction.Copy, OwnMenuAction.Move,
            OwnMenuAction.CreateShortcut, OwnMenuAction.Pack,
            OwnMenuAction.Unpack,
            OwnMenuAction.CopyName, OwnMenuAction.CopyFullPath,
            OwnMenuAction.Delete, OwnMenuAction.Properties,
        }));
    Check("own menu with no targets is empty, describe reads count and folder",
        ContextMenuRules.ItemsMenu(ContextMenuRules.Describe(
            Array.Empty<FileEntry>())).Count == 0 &&
        ContextMenuRules.Describe(new[] { E("a.zip") }) ==
            new OwnMenuTargets(1, false) &&
        ContextMenuRules.Describe(new[] { E("dir", dir: true), E("a.zip") })
            .SingleIsDirectory == false &&
        ContextMenuRules.Describe(new[] { E("dir", dir: true) })
            .SingleIsDirectory);
    Check("own menu background is new folder and properties, paste only with files",
        ContextMenuRules.BackgroundMenu(false).SequenceEqual(new[]
            { OwnMenuAction.NewFolder, OwnMenuAction.Properties }) &&
        ContextMenuRules.BackgroundMenu(true).SequenceEqual(new[]
            { OwnMenuAction.NewFolder, OwnMenuAction.Paste,
              OwnMenuAction.Properties }));
    Check("own menu words and keys exist in every language",
        L.Codes.All(c => L.Catalog(c)["contextMenuGone"].Length > 0 &&
            L.Catalog(c)["contextMenuSkipped"].Contains("{0}") &&
            L.Catalog(c)["menuViewFile"].Contains("(V)") &&
            L.Catalog(c)["menuCopyName"].Contains("(B)") &&
            L.Catalog(c)["menuCopyPath"].Contains("(Shift+B)") &&
            L.Catalog(c)["menuPaste"].Contains("(Ctrl+V)") &&
            L.Catalog(c)["keysShift"].Contains("Shift+F10")));
    // Gのショートカット作成。名前はExplorerと同じ形で、同名は
    // 連番にして既存を上書きしない。ドット始まりは拡張子扱いしない。
    Check("shortcut link names follow explorer, never overwrite",
        ShortcutRules.NewLinkPath("/x", "REMUJP-update.bat", false,
            _ => false) == "/x/REMUJP-update - ショートカット.lnk" &&
        ShortcutRules.NewLinkPath("/x", "docs", true, _ => false)
            == "/x/docs - ショートカット.lnk" &&
        ShortcutRules.NewLinkPath("/x", ".gitignore", false, _ => false)
            == "/x/.gitignore - ショートカット.lnk" &&
        ShortcutRules.NewLinkPath("/x", "a.txt", false,
            p => p.EndsWith("a - ショートカット.lnk") ||
                 p.EndsWith("a - ショートカット (2).lnk"))
            == "/x/a - ショートカット (3).lnk");
    Check("shortcut words and G key exist in every language",
        L.Codes.All(c => L.Catalog(c)["createShortcut"].Length > 0 &&
            L.Catalog(c)["menuShortcut"].Contains("(G)") &&
            L.Catalog(c)["keysPlain"].Contains("\nG   ")));
}

// --- 解凍の常時表示（構造）: メニュー側に対象で出し分ける判定が
//     残っていないことと、メニューの解凍がUキーと同じ本体
//     （UnpackZipRun）へ入ることを確かめる ---
{
    string? FindSource(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 10 && dir is not null; i++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "REMUJP", name);
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        return null;
    }
    var rules = FindSource("ContextMenuRules.cs");
    Check("own menu keeps no per-target condition for unpack",
        rules is not null && !rules.Contains("AnyZip") &&
        !rules.Contains("IsZipName"));
    var mainForm = FindSource("MainForm.cs");
    Check("menu unpack and U key enter the same handler",
        mainForm is not null &&
        mainForm.Contains(
            "case OwnMenuAction.Unpack: UnpackZipRun(targets);") &&
        mainForm.Contains(
            "private void UnpackZip() => UnpackZipRun(Selected());") &&
        mainForm.Contains("case Keys.U: UnpackZip();"));
}


// --- REMUJP_config（設定と状態31ファイルを1フォルダへ。旧置き場所
//     からの移行は条件つきで、他のソフトの同名ファイルは奪わない） ---
{
    var root = Path.Combine(Path.GetTempPath(),
        "remujp-config-folder-" + Guid.NewGuid().ToString("N"));
    string App(string name)
    {
        var dir = Path.Combine(root, name, "app");
        Directory.CreateDirectory(dir);
        return dir;
    }
    try
    {
        // フォルダが無い状態から。作られて、設定なしで起動でき、
        // 保存は全部その中へ行き、exeの隣には何も散らからない。
        var fresh = App("fresh");
        var made = ConfigFiles.Prepare(fresh);
        var empty = FilerConfig.Load(fresh);
        Check("REMUJP_config is created, no settings still starts",
            made.Count == 0 && Directory.Exists(ConfigFiles.DirectoryFor(fresh)) &&
            empty.Jump.Count == 0 && empty.Launcher.Count == 0 &&
            empty.Editor == "notepad.exe" && empty.Notes.Count == 0 &&
            ConfigFiles.FileNames.Length == 31 &&
            ConfigFiles.FileNames.Distinct().Count() == 31 &&
            ConfigFiles.FileNames.All(n =>
                ConfigFiles.PathFor(fresh, n) ==
                    Path.Combine(fresh, "REMUJP_config", n) &&
                !n.StartsWith("REMUJP_")));
        Check("history window merge display and filer all save inside REMUJP_config",
            InputHistory.Save(fresh, InputHistoryKind.Folder, new[] { "/a" }) &&
            InputHistory.Save(fresh, InputHistoryKind.Wildcard, new[] { "*.txt" }) &&
            InputHistory.Save(fresh, InputHistoryKind.Search, new[] { "x" }) &&
            InputHistory.Save(fresh, InputHistoryKind.Destination, new[] { "/b" }) &&
            FolderPickerWindow.Save(fresh, new WindowRect(1, 2, 700, 500)) &&
            MergeConfirmationState.Save(fresh, false) &&
            StartFolder.SaveLast(fresh, "/last", out _) &&
            new DisplaySettings().SaveSort(
                ConfigFiles.PathFor(fresh, "display.txt"), out _) &&
            new[]
            {
                "history.txt", "history-wildcard.txt", "history-search.txt",
                "history-destination.txt", "window-picker.txt",
                "merge-choice.txt", "filer.txt", "display.txt",
            }.All(n => File.Exists(ConfigFiles.PathFor(fresh, n)) &&
                !File.Exists(Path.Combine(fresh, n))) &&
            !Directory.EnumerateFiles(ConfigFiles.DirectoryFor(fresh))
                .Any(x => x.EndsWith(".tmp")));

        // 旧置き場所の実物相当。印のある設定（壊れた行入り）・表示・
        // 窓位置と、印の無い履歴まで全部写り、旧ファイルと既存の
        // config フォルダはそのまま残る。
        var old = App("old");
        Directory.CreateDirectory(Path.Combine(old, "config"));
        File.WriteAllText(Path.Combine(old, "config", "keep.txt"), "other app");
        var oldFiles = new Dictionary<string, string>
        {
            ["jump.txt"] = "# REMUJP jump.txt\nT | C:\\example\\work\nbroken line\n",
            ["launcher.txt"] = "# REMUJP launcher.txt\nC | cmd.exe\n",
            ["assoc.txt"] = "# REMUJP assoc.txt\njpg | Enter | C:\\example\\view.exe\n",
            ["filer.txt"] = "# REMUJP filer.txt\neditor = C:\\example\\e.exe\nlast_folder = /was-here\n",
            ["display.txt"] = new DisplaySettings { Sort = SortKind.Date }.Serialize(),
            ["history.txt"] = "/example/b\r\n/example/a",
            ["history-wildcard.txt"] = "*.mp3",
            ["history-search.txt"] = "見本",
            ["history-destination.txt"] = "/example/dest",
            ["window.txt"] = WindowPlacement.Format(
                new SavedWindowPlacement(new WindowRect(5, 6, 1100, 760), false)),
            ["window-picker.txt"] = WindowPlacement.Format(
                new SavedWindowPlacement(new WindowRect(7, 8, 700, 500), false)),
            ["merge-choice.txt"] =
                "# REMUJP last folder merge choice\r\nmerge=0\r\n",
        };
        foreach (var (name, text) in oldFiles)
            File.WriteAllText(Path.Combine(old, name), text);
        var moved = ConfigFiles.Prepare(old);
        var loaded = FilerConfig.Load(old);
        Check("old marked settings histories and windows all move, old files stay",
            moved.Count == 12 &&
            oldFiles.All(x =>
                File.ReadAllText(Path.Combine(old, x.Key)) == x.Value &&
                File.ReadAllText(ConfigFiles.PathFor(old, x.Key)) == x.Value) &&
            File.ReadAllText(Path.Combine(old, "config", "keep.txt")) == "other app" &&
            loaded.Jump.Single().Value == @"C:\example\work" &&
            loaded.Launcher.Count == 1 && loaded.Assocs.Count == 1 &&
            loaded.LastPath == "/was-here" &&
            loaded.Display.Sort == SortKind.Date &&
            InputHistory.Load(old, InputHistoryKind.Folder)
                .SequenceEqual(new[] { "/example/b", "/example/a" }) &&
            !MergeConfirmationState.Load(old) &&
            loaded.Notes.Any(x => x.StartsWith(@"REMUJP_config\jump.txt:3:")));
        Check("migration runs once and never overwrites the new side",
            ConfigFiles.Prepare(old).Count == 0);
        File.WriteAllText(ConfigFiles.PathFor(old, "jump.txt"), "N | C:\\new\n");
        Check("a newer REMUJP_config file wins over the old place",
            ConfigFiles.Prepare(old).Count == 0 &&
            FilerConfig.Load(old).Jump.Single().Value == @"C:\new" &&
            File.Exists(Path.Combine(old, "jump.txt")));

        // 確かなものが1つも無い場所では、同名ファイルが並んでいても
        // 何も奪わない（他のソフトのフォルダにexeを置いただけ）。
        var other = App("other");
        File.WriteAllText(Path.Combine(other, "jump.txt"),
            "[jump]\nC:\\somewhere\nD:\\elsewhere\n");
        File.WriteAllText(Path.Combine(other, "history.txt"), "someone else\n");
        File.WriteAllText(Path.Combine(other, "filer.txt"), "editor = other.exe\n");
        File.WriteAllText(Path.Combine(other, "display.txt"), "sort=date\n");
        File.WriteAllText(Path.Combine(other, "window.txt"),
            "x=1\ny=2\nwidth=800\nheight=600\n");
        Check("another app's same-name files are not taken without an anchor",
            ConfigFiles.Prepare(other).Count == 0 &&
            !Directory.EnumerateFiles(ConfigFiles.DirectoryFor(other)).Any() &&
            FilerConfig.Load(other).Jump.Count == 0);

        // 確かなファイルがあっても、書式に合わない同名ファイルは
        // 写さない。印の無い手書きでも、きれいに読めるものは写す。
        var mixed = App("mixed");
        File.WriteAllText(Path.Combine(mixed, "window.txt"), WindowPlacement.Format(
            new SavedWindowPlacement(new WindowRect(1, 2, 900, 640), false)));
        File.WriteAllText(Path.Combine(mixed, "jump.txt"), "C:\\plain\nD:\\paths\n");
        File.WriteAllText(Path.Combine(mixed, "assoc.txt"), "not a config\n");
        File.WriteAllText(Path.Combine(mixed, "history.txt"),
            string.Join("\n", Enumerable.Range(0, 101).Select(i => "/x" + i)));
        File.WriteAllText(Path.Combine(mixed, "launcher.txt"), "C | cmd.exe\n");
        var mixedMoved = ConfigFiles.Prepare(mixed);
        Check("with an anchor only files that fit the format move",
            mixedMoved.OrderBy(x => x).SequenceEqual(
                new[] { "launcher.txt", "window.txt" }) &&
            File.Exists(Path.Combine(mixed, "jump.txt")));

        // 印の無い filer.txt でも、REMUJPが残す last_folder があれば
        // それと履歴が運ばれる（設定ファイルなしで使い始めた人）。
        var bare = App("bare");
        File.WriteAllText(Path.Combine(bare, "filer.txt"), "last_folder = /here\r\n");
        File.WriteAllText(Path.Combine(bare, "history.txt"), "/here");
        Check("unmarked last_folder still carries the history over",
            ConfigFiles.Prepare(bare).Count == 2 &&
            FilerConfig.Load(bare).LastPath == "/here" &&
            InputHistory.Load(bare, InputHistoryKind.Folder)
                .SequenceEqual(new[] { "/here" }));

        // REMUJP_config の場所がファイルで塞がっている／書けない所
        // でも、起動も保存の失敗も例外にしない。
        var blocked = App("blocked");
        File.WriteAllText(ConfigFiles.DirectoryFor(blocked), "x");
        File.WriteAllText(Path.Combine(blocked, "jump.txt"),
            "# REMUJP jump.txt\nT | C:\\a\n");
        Check("unwritable REMUJP_config does not stop startup or saves",
            ConfigFiles.Prepare(blocked).Count == 0 &&
            FilerConfig.Load(blocked).Notes.Count == 0 &&
            !InputHistory.Save(blocked, InputHistoryKind.Folder, new[] { "/a" }) &&
            !FolderPickerWindow.Save(blocked, new WindowRect(0, 0, 700, 500)) &&
            !MergeConfirmationState.Save(blocked, false) &&
            !StartFolder.SaveLast(blocked, "/last", out var blockedWhy) &&
            !string.IsNullOrEmpty(blockedWhy));
    }
    finally { try { Directory.Delete(root, true); } catch { } }
    Check("settings words name REMUJP_config in every language",
        L.Codes.All(c =>
            L.Catalog(c)["startFolderHint"].Contains(@"REMUJP_config\filer.txt") &&
            L.Catalog(c)["settingsHint"].Contains(@"REMUJP_config\display.txt") &&
            L.Catalog(c)["settingsSaved"].Contains(@"REMUJP_config\display.txt")));
}


// --- インクリメンタルサーチ（絞らずカーソルが飛ぶ） ---
{
    var items = new[]
    {
        new FileEntry("..", "/x", true, 0, default, FileAttributes.Directory, true),
        E("apple.txt"), E("apricot.txt"), E("banana.txt"),
        E("Berry.txt"), E("xapple.txt"), E("zebra.txt"),
    };
    Check("incremental prefix jumps, list untouched",
        FilerCore.IncrementalMatch(items, "b") == 3);
    Check("incremental is prefix only, not substring",
        FilerCore.IncrementalMatch(items, "pp") == -1);
    Check("incremental longer input narrows the jump",
        FilerCore.IncrementalMatch(items, "apr") == 2);
    Check("incremental tab goes to next, case-insensitive",
        FilerCore.IncrementalMatch(items, "b", 3) == 4);
    Check("incremental tab wraps to the top",
        FilerCore.IncrementalMatch(items, "b", 4) == 3);
    Check("incremental no match is rejected",
        FilerCore.IncrementalMatch(items, "aprq") == -1 &&
        FilerCore.IncrementalMatch(items, "") == -1);
    Check("incremental never lands on the parent row",
        FilerCore.IncrementalMatch(items, ".") == -1);
}


// --- インクリメンタルサーチの一致部分（反転の範囲） ---
{
    var settings = new DisplaySettings(); // 拡張子分離あり、字数上限なし相当
    Check("search highlight is the matched prefix of the name",
        settings.SearchHighlight(E("apple.txt"), "ap") == (2, 0) &&
        settings.SearchHighlight(E("apple.txt"), "AP") == (2, 0) &&
        settings.SearchHighlight(E("apple.txt"), "apple") == (5, 0));
    Check("search highlight crosses the dot into the extension",
        settings.SearchHighlight(E("apple.txt"), "apple.t") == (5, 1) &&
        settings.SearchHighlight(E("apple.txt"), "apple.txt") == (5, 3));
    Check("search highlight is empty without a prefix match",
        settings.SearchHighlight(E("apple.txt"), "apples") == (0, 0) &&
        settings.SearchHighlight(E("xapple.txt"), "apple") == (0, 0) &&
        settings.SearchHighlight(E("apple.txt"), "") == (0, 0));
    Check("search highlight never lands on the parent row",
        settings.SearchHighlight(
            new FileEntry("..", "/x", true, 0, default,
                FileAttributes.Directory, true), ".") == (0, 0));
    Check("search highlight on a folder stays in the name",
        settings.SearchHighlight(E("images", dir: true), "im") == (2, 0));
    var joined = new DisplaySettings { SeparateExtension = false };
    Check("search highlight stays in the name when not separated",
        joined.SearchHighlight(E("apple.txt"), "apple.t") == (7, 0));
    var cut = new DisplaySettings { NameMax = 3 };
    Check("search highlight does not leak past a truncated stem",
        cut.SearchHighlight(E("apple.txt"), "appl") == (3, 0) &&
        cut.SearchHighlight(E("apple.txt"), "apple") == (3, 0) &&
        cut.SearchHighlight(E("apple.txt"), "apple.t") == (3, 1));
}


// --- テキスト表示（別プロセスの中身。窓なし） ---
{
    L.Use("ja");
    Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    var sjis = Encoding.GetEncoding(932);
    Check("viewer utf-8 without BOM",
        ViewerText.Decode(new UTF8Encoding(false).GetBytes("日本語\n2行目"))
            is { Binary: false, EncodingName: "UTF-8" } u &&
        u.Text == "日本語\r\n2行目");
    Check("viewer utf-8 BOM is not shown",
        ViewerText.Decode(new UTF8Encoding(true).GetBytes("あ")).Text == "あ");
    Check("viewer utf-16 LE and BE BOM",
        ViewerText.Decode(Encoding.Unicode.GetPreamble()
                .Concat(Encoding.Unicode.GetBytes("あい")).ToArray()).Text == "あい" &&
        ViewerText.Decode(Encoding.BigEndianUnicode.GetPreamble()
                .Concat(Encoding.BigEndianUnicode.GetBytes("あい")).ToArray()).Text == "あい");
    Check("viewer shift_jis falls back to CP932, not mojibake",
        ViewerText.Decode(sjis.GetBytes("日本語のテキスト\r\n2行目"))
            is { Binary: false, EncodingName: "Shift_JIS" } j &&
        j.Text == "日本語のテキスト\r\n2行目");
    Check("viewer binary with NUL is not shown",
        ViewerText.Decode(new byte[] { 0x4D, 0x5A, 0, 1, 2 }).Binary &&
        ViewerText.Decode(Encoding.Unicode.GetPreamble()
            .Concat(Encoding.Unicode.GetBytes("a\0b")).ToArray()).Binary);
    Check("viewer empty file is empty text",
        ViewerText.Decode(Array.Empty<byte>()) is { Binary: false, Text: "" });
    var cut = new UTF8Encoding(false).GetBytes("あいう");
    Check("viewer truncated utf-8 keeps whole characters",
        ViewerText.Decode(cut[..^1], truncated: true)
            is { EncodingName: "UTF-8", Text: "あい", Truncated: true });
    Check("viewer broken bytes do not throw",
        ViewerText.Decode(new byte[] { 0x82, 0x20, 0xFF, 0x41 }).Text is not null);
    Check("viewer newlines are made one kind",
        ViewerText.Normalize("a\rb\nc\r\nd") == "a\r\nb\r\nc\r\nd");

    var root = Path.Combine(Path.GetTempPath(),
        "remujp-viewer-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        var small = Path.Combine(root, "small.txt");
        File.WriteAllText(small, "最後まで\n読める", new UTF8Encoding(false));
        Check("viewer reads a whole file",
            ViewerText.Read(small) is { Truncated: false } w &&
            w.Text == "最後まで\r\n読める");
        var big = Path.Combine(root, "big.txt");
        File.WriteAllBytes(big, new UTF8Encoding(false)
            .GetBytes(new string('あ', 100)));
        var part = ViewerText.Read(big, limit: 30);
        Check("viewer safety limit is explicit, not silent",
            part.Truncated && part.Text == new string('あ', 10));
        Check("viewer file exactly at the limit is whole",
            !ViewerText.Read(big, limit: 300).Truncated);
    }
    finally { try { Directory.Delete(root, true); } catch { } }

    const string body = "cat Cat cat";
    Check("viewer find next is case-insensitive",
        ViewerText.Find(body, "CAT", 1, true) == 4);
    Check("viewer find wraps at both ends",
        ViewerText.Find(body, "cat", 9, true) == 0 &&
        ViewerText.Find(body, "cat", 0, false) == 8);
    Check("viewer find previous and not found",
        ViewerText.Find(body, "cat", 8, false) == 4 &&
        ViewerText.Find(body, "dog", 0, true) == -1 &&
        ViewerText.Find(body, "", 0, true) == -1 &&
        ViewerText.Find("", "cat", 0, false) == -1);
    Check("viewer line jump clamps to the last line",
        ViewerText.LineStart("a\r\nbb\r\nccc", 1) == 0 &&
        ViewerText.LineStart("a\r\nbb\r\nccc", 2) == 3 &&
        ViewerText.LineStart("a\r\nbb\r\nccc", 99) == 7 &&
        ViewerText.LineStart("", 5) == 0);

    // フォント設定。行が無い古いdisplay.txt、壊れた大きさ、往復。
    Check("viewer font absent in old display.txt keeps defaults",
        DisplaySettings.Parse("sort=name\nframe_order=2\n")
            is { ViewerFont: "", ViewerFontSize: 12 });
    var notes = new List<string>();
    var brokenFont = DisplaySettings.Parse(
        "frame_order=2\nviewer_font_size=999\n", notes);
    Check("viewer broken font size is noted and defaulted",
        brokenFont.ViewerFontSize == 12 && notes.Count == 1);
    var fontSettings = DisplaySettings.Parse(
        "frame_order=2\nviewer_font=Consolas\nviewer_font_size=14\n");
    Check("viewer font settings roundtrip",
        DisplaySettings.Parse(fontSettings.Serialize())
            is { ViewerFont: "Consolas", ViewerFontSize: 14 });
    var wrapSettings = DisplaySettings.Parse(
        "frame_order=2\nviewer_wrap=false\n");
    Check("viewer wrap defaults on and roundtrips",
        DisplaySettings.Parse("frame_order=2\n").ViewerWrap &&
        !wrapSettings.ViewerWrap &&
        !DisplaySettings.Parse(wrapSettings.Serialize()).ViewerWrap);
    // Shift+Returnは本体のShift+Enterと同じ判定。@viewでもエディター。
    var viewerCfg = new FilerConfig
    {
        Assocs = new[] { new AssocDef("*", "ShiftEnter", "@view") },
    };
    Check("viewer shift+return uses the one editor setting",
        viewerCfg.DecideOpen("a.txt", "ShiftEnter", true).Route ==
            OpenRoute.Editor);
    Check("viewer words in every language",
        L.Codes.All(c => L.Catalog(c)["viewerKeys"].Contains("Shift+Return") &&
            L.Catalog(c)["viewerKeys"].Contains("R") &&
            L.Catalog(c)["viewerFirstOnly"].Contains("{0}") &&
            L.Catalog(c)["settingsViewer"].Length > 0));
}


// --- F1キー一覧（既存のヘルプ一覧を直接出すだけ） ---
{
    Check("key list is plain F1 only, never in search or an operation",
        KeyListRules.IsKey(true, false, false, false, false, false) &&
        !KeyListRules.IsKey(false, false, false, false, false, false) &&
        !KeyListRules.IsKey(true, true, false, false, false, false) &&
        !KeyListRules.IsKey(true, false, true, false, false, false) &&
        !KeyListRules.IsKey(true, false, false, true, false, false) &&
        !KeyListRules.IsKey(true, false, false, false, true, false) &&
        !KeyListRules.IsKey(true, false, false, false, false, true));
    Check("key list shows F1, I/@ and text-view keys in every language",
        L.Codes.All(c => L.Catalog(c)["keysPlain"].Contains("\nF1 ") &&
            L.Catalog(c)["keysPlain"].Contains("I/@") &&
            L.Catalog(c)["keysPlain"].Contains("Return/Esc/Q") &&
            L.Catalog(c)["keysShift"].Contains("Shift+Return")));
    // 実機2026-12-18: 一覧の「Shift+メニュー」が何のキーか分からず、
    // Shift+F10も効かなかった。一覧は実在するキー名で、Shift+F10と
    // メニューキーを1行にまとめる。v0.1.59で自前メニューになり、
    // Shift付きの拡張項目の区別は無くなったので、一覧の文言も
    // Explorerのメニューではなく自前メニューと言う。
    Check("key list names the menu key plainly and merges Shift+F10 in every language",
        L.Codes.All(c =>
            (L.Catalog(c)["keysShift"].Contains("Shift+F10 /") ||
             L.Catalog(c)["keysShift"].Contains("Shift+F10／")) &&
            !L.Catalog(c)["keysShift"].Contains("\nShift+Menu") &&
            !L.Catalog(c)["keysShift"].Contains("\nShift+メニュー")) &&
        L.Catalog("ja")["keysPlain"].Contains("メニューキー") &&
        L.Catalog("ja")["keysPlain"].Contains("自前メニュー") &&
        L.Catalog("ja")["keysShift"].Contains("自前メニュー") &&
        L.Catalog("en")["keysPlain"].Contains("Menu key") &&
        L.Catalog("en")["keysPlain"].Contains("Own menu") &&
        L.Catalog("en")["keysShift"].Contains("Own menu"));
}


// --- 行き先窓のS／Y／K（2026-12-17実機の指摘、合成データだけ） ---
{
    var st = new DisplaySettings();
    Check("sort key: every method and both orders, cancel changes nothing",
        st.ApplySortKey('D') && st.Sort == SortKind.Date && !st.Descending &&
        st.ApplySortKey('B') && st.Descending && st.Sort == SortKind.Date &&
        st.ApplySortKey('E') && st.Sort == SortKind.Extension && st.Descending &&
        st.ApplySortKey('F') && !st.Descending &&
        st.ApplySortKey('S') && st.Sort == SortKind.Size &&
        st.ApplySortKey('A') && st.Sort == SortKind.Attributes &&
        st.ApplySortKey('C') && st.Sort == SortKind.None &&
        st.ApplySortKey('N') && st.Sort == SortKind.Name &&
        !st.ApplySortKey(null) && !st.ApplySortKey('Z') &&
        st.Sort == SortKind.Name && !st.Descending);
    st.ToggleSort(SortKind.Date);
    var toggled = st.Sort == SortKind.Date && !st.Descending;
    st.ToggleSort(SortKind.Date);
    Check("sort F5/F6/F7 toggle: other ascending, same reverse",
        toggled && st.Descending);

    var t0 = new DateTime(2026, 1, 1);
    var pickerSnap = new FolderSnapshot("/example",
        new[]
        {
            new FileEntry("b-dir", "/example/b-dir", true, 0, t0.AddDays(2),
                FileAttributes.Directory),
            new FileEntry("a-dir", "/example/a-dir", true, 0, t0,
                FileAttributes.Directory),
            new FileEntry("new.txt", "/example/new.txt", false, 1, t0.AddDays(3),
                FileAttributes.Normal),
            new FileEntry("old.bin", "/example/old.bin", false, 9, t0.AddDays(1),
                FileAttributes.Normal),
        }, null, null, DateTime.Now, "/");
    var ps = new DisplaySettings();
    var byName = FilerCore.BuildDisplay(pickerSnap,
        new ViewOptions(Settings: ps), "/example/old.bin", -1, null);
    ps.ApplySortKey('D'); ps.ApplySortKey('B');
    var byDate = FilerCore.BuildDisplay(pickerSnap, new ViewOptions(Settings: ps),
        byName.Current?.FullPath, byName.Cursor, null);
    Check("picker sort date descending keeps cursor item and parent first",
        byDate.Items[0].IsParent &&
        byDate.Current?.FullPath == "/example/old.bin" &&
        byDate.Items.Where(x => !x.IsParent).Select(x => x.Name)
            .SequenceEqual(new[] { "b-dir", "a-dir", "new.txt", "old.bin" }));
    var emptySnap = new FolderSnapshot("/example/empty",
        Array.Empty<FileEntry>(), null, null, DateTime.Now, "/example");
    Check("picker sort and mask on empty folder do not crash",
        FilerCore.BuildDisplay(emptySnap,
            new ViewOptions(Wildcard: "*.txt", Settings: ps), null, 5, null)
            is { Cursor: 0 } e && e.Items.Count == 1 && e.Items[0].IsParent &&
        FilerCore.BuildDisplay(
            new FolderSnapshot("/", Array.Empty<FileEntry>(), null, null,
                DateTime.Now),
            new ViewOptions(Settings: ps), null, 3, null).Cursor == -1);

    var masked = FilerCore.BuildDisplay(pickerSnap,
        new ViewOptions(Wildcard: "*.zzz", Settings: new DisplaySettings()),
        "/example/old.bin", 3, null);
    Check("picker mask with zero files keeps folders, parent, destination",
        masked.Items.All(x => x.IsDirectory || x.IsParent) &&
        masked.Items.Count == 3 && masked.Cursor >= 0 &&
        DestinationSelection.Enter(
            masked.Items.First(x => x.Name == "a-dir"), "/example")
            == new PickerMove("/example/a-dir") &&
        DestinationSelection.Selected("/example", masked.Current) == "/example" &&
        MaskInput.Normalize("  *.txt ") == "*.txt" &&
        MaskInput.Normalize("") is null && MaskInput.Normalize("*.*") is null);

    var done = new DestinationCompletion();
    Check("picker close conflict: first choice or cancel only wins",
        done.TryChoose("/example") && !done.TryCancel() &&
        !done.TryChoose("/other") && done.Choice?.Path == "/example");

    var pickerTmp = Path.Combine(Path.GetTempPath(),
        "remujp-picker-k-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(pickerTmp);
    try
    {
        var made = FolderCreation.Create(pickerTmp, "  made  ");
        File.WriteAllText(Path.Combine(pickerTmp, "a.txt"), "x");
        var shown = FilerCore.BuildDisplay(FilerCore.LoadSnapshot(pickerTmp),
            new ViewOptions(Wildcard: "*.zzz"), made.Path, -1, null);
        Check("picker K creates in displayed folder, cursor lands under mask",
            made.Error is null && Directory.Exists(Path.Combine(pickerTmp, "made")) &&
            shown.Current?.Name == "made");
        Check("picker K cancel and blank do nothing",
            FolderCreation.Create(pickerTmp, null) is { Path: null, Error: null } &&
            FolderCreation.Create(pickerTmp, "  ") is { Path: null, Error: null });
        Check("picker K same name, file name and bad names are reasons",
            FolderCreation.Create(pickerTmp, "made").Error is not null &&
            FolderCreation.Create(pickerTmp, "a.txt").Error is not null &&
            FolderCreation.Create(pickerTmp, "a|b").Error is not null &&
            FolderCreation.Create(pickerTmp, "CON").Error is not null &&
            FolderCreation.Create(pickerTmp, "..").Error is not null &&
            FolderCreation.Create(pickerTmp, @"C:\elsewhere").Error is not null &&
            !Directory.Exists(Path.Combine(pickerTmp, "a|b")));
        Check("picker K unwritable place is a reason, no crash",
            FolderCreation.Create(Path.Combine(pickerTmp, "a.txt"), "sub").Error
                is not null);
        var keep = new DisplaySettings { Sort = SortKind.Date, Descending = true };
        var displayTxt = Path.Combine(pickerTmp, "display.txt");
        File.WriteAllText(displayTxt, "# mine\nsort=name\nviewer_font_size=14\n");
        Check("picker sort persists like main, other display lines untouched",
            keep.SaveSort(displayTxt, out _) &&
            File.ReadAllText(displayTxt).Contains("# mine") &&
            File.ReadAllText(displayTxt).Contains("viewer_font_size=14") &&
            DisplaySettings.Parse(File.ReadAllText(displayTxt))
                is { Sort: SortKind.Date, Descending: true });
    }
    finally { try { Directory.Delete(pickerTmp, recursive: true); } catch { } }
}


// --- 行き先窓を普通の窓にほぼそろえる（合成データだけ） ---
{
    Check("picker esc: operation, search, filter, window in that order",
        DestinationSelection.Escape(true, true, true) == PickerEscape.CancelOperation &&
        DestinationSelection.Escape(false, true, true) == PickerEscape.ExitSearch &&
        DestinationSelection.Escape(false, false, true) == PickerEscape.ClearFilter &&
        DestinationSelection.Escape(false, false, false) == PickerEscape.CancelWindow &&
        KeyListRules.IsKey(true, false, false, false, false, false) &&
        !KeyListRules.IsKey(true, false, false, false, true, false) &&
        !KeyListRules.IsKey(true, false, false, false, false, true));

    var almostT0 = new DateTime(2026, 1, 1);
    var almostSnap = new FolderSnapshot("/example",
        new[]
        {
            new FileEntry("alpha", "/example/alpha", true, 0, almostT0,
                FileAttributes.Directory),
            new FileEntry("alps.txt", "/example/alps.txt", false, 1, almostT0,
                FileAttributes.Normal),
            new FileEntry("beta.txt", "/example/beta.txt", false, 2, almostT0,
                FileAttributes.Normal),
        }, null, null, DateTime.Now, "/");
    var searched = FilerCore.BuildDisplay(almostSnap,
        new ViewOptions(Search: "alp"), null, -1, null);
    var noHit = FilerCore.BuildDisplay(almostSnap,
        new ViewOptions(Search: "zzz"), "/example/beta.txt", 3, null);
    var rootNoHit = FilerCore.BuildDisplay(
        almostSnap with { Path = "/", ParentPath = null },
        new ViewOptions(Search: "zzz"), null, 2, null);
    Check("picker F search: folders filtered too, empty keeps way back and destination",
        searched.Items.Where(x => !x.IsParent).Select(x => x.Name)
            .SequenceEqual(new[] { "alpha", "alps.txt" }) &&
        noHit.Items.Count == 1 && noHit.Items[0].IsParent &&
        DestinationSelection.Enter(noHit.Items[0], "/example") is not null &&
        rootNoHit.Items.Count == 0 && rootNoHit.Cursor == -1 &&
        DestinationSelection.Selected("/", rootNoHit.Current) == "/" &&
        FilerCore.BuildDisplay(almostSnap, new ViewOptions(), null, -1, null)
            .Items.Count == 4); // 解除すればそのまま戻る

    var almostPlain = FilerCore.BuildDisplay(almostSnap, new ViewOptions(), null, -1, null);
    var first = FilerCore.IncrementalMatch(almostPlain.Items, "alp");
    var next = FilerCore.IncrementalMatch(almostPlain.Items, "alp", first);
    Check("picker incremental: prefix, tab to next, no match rejected",
        almostPlain.Items[first].Name == "alpha" &&
        almostPlain.Items[next].Name == "alps.txt" &&
        FilerCore.IncrementalMatch(almostPlain.Items, "alpz") < 0 &&
        FilerCore.IncrementalMatch(almostPlain.Items, "") < 0);

    var settings = new DisplaySettings();
    var marked = FilerCore.BuildDisplay(almostSnap, new ViewOptions(Settings: settings),
        "/example/beta.txt", -1, new[] { "/example/alps.txt", "/example/gone" });
    settings.ApplySortKey('D'); settings.ApplySortKey('B');
    var resorted = FilerCore.BuildDisplay(almostSnap,
        new ViewOptions(Search: "txt", Settings: settings),
        marked.Current?.FullPath, marked.Cursor, marked.Marks);
    Check("picker marks survive sort and filter, vanished mark drops, cursor kept",
        marked.Marks.Count == 1 &&
        resorted.Marks.Contains("/example/alps.txt") &&
        resorted.Current?.FullPath == "/example/beta.txt" &&
        FilerCore.SelectedItems(resorted).Select(x => x.Name)
            .SequenceEqual(new[] { "alps.txt" }));

    Check("picker delete confirmation is the main one, cancel deletes nothing",
        Deletion.FromKey('Y') == DeleteChoice.Permanent &&
        Deletion.FromKey('R') == DeleteChoice.RecycleBin &&
        Deletion.FromKey('N') == DeleteChoice.Cancel &&
        Deletion.FromKey('\x1b') == DeleteChoice.Cancel &&
        Deletion.FromKey('Z') == DeleteChoice.None);

    var almostTmp = Path.Combine(Path.GetTempPath(),
        "remujp-picker-almost-" + Guid.NewGuid().ToString("N"));
    var almostSrc = Path.Combine(almostTmp, "almostSrc");
    var almostDst = Path.Combine(almostTmp, "almostDst");
    Directory.CreateDirectory(almostSrc);
    Directory.CreateDirectory(almostDst);
    try
    {
        File.WriteAllText(Path.Combine(almostSrc, "a.txt"), "a");
        File.WriteAllText(Path.Combine(almostSrc, "b.txt"), "b");
        var a = FilerCore.TryReadEntry(Path.Combine(almostSrc, "a.txt"))!;
        var renamed = ItemRename.Rename(almostSrc, a, "  c.txt ");
        Check("picker rename: shared rule, silent cancel, existing and missing reasons",
            renamed.Error is null && File.Exists(Path.Combine(almostSrc, "c.txt")) &&
            ItemRename.Rename(almostSrc, a, null) is { Path: null, Error: null } &&
            ItemRename.Rename(almostSrc, a, "a.txt") is { Path: null, Error: null } &&
            ItemRename.Rename(almostSrc,
                FilerCore.TryReadEntry(Path.Combine(almostSrc, "c.txt"))!, "b.txt")
                .Error is not null &&
            ItemRename.Rename(almostSrc, a, "d.txt").Error is not null &&
            File.ReadAllText(Path.Combine(almostSrc, "b.txt")) == "b");

        // 大文字小文字だけの変更は、自分自身を「同名がある」で
        // 断らない（Windowsでは存在判定が自分を拾う。2026-12-19調査）。
        File.WriteAllText(Path.Combine(almostSrc, "Case.txt"), "case");
        var caseEntry = FilerCore.TryReadEntry(Path.Combine(almostSrc, "Case.txt"))!;
        var caseRenamed = ItemRename.Rename(almostSrc, caseEntry, "case.txt");
        Directory.CreateDirectory(Path.Combine(almostSrc, "REMUJP"));
        var dirEntry2 = FilerCore.TryReadEntry(Path.Combine(almostSrc, "REMUJP"))!;
        var dirCaseRenamed = ItemRename.Rename(almostSrc, dirEntry2, "remujp");
        Check("rename case-only change goes through",
            caseRenamed.Error is null &&
            File.Exists(Path.Combine(almostSrc, "case.txt")) &&
            !File.Exists(Path.Combine(almostSrc, "Case.txt")) &&
            dirCaseRenamed.Error is null &&
            Directory.Exists(Path.Combine(almostSrc, "remujp")));

        // Windowsで使えない名前は、OSの例外ではなく理由で先に断る。
        Check("rename rejects windows-invalid names with a reason",
            ItemRename.Rename(almostSrc, caseEntry, "CON").Error is not null &&
            ItemRename.Rename(almostSrc, caseEntry, "name.").Error is not null &&
            ItemRename.Rename(almostSrc, caseEntry, "aux.txt").Error is not null &&
            File.Exists(Path.Combine(almostSrc, "case.txt")));

        // 行き先を選んでいる間に元が消えた・名前が変わった。
        var gone = FilerCore.TryReadEntry(Path.Combine(almostSrc, "b.txt"))!;
        File.Move(Path.Combine(almostSrc, "b.txt"), Path.Combine(almostSrc, "moved.txt"));
        var missing = FileTransfer.CopyOrMove(new[] { gone }, almostDst, move: false);
        Check("source renamed away while choosing: reason, nothing made",
            missing.Done == 0 && missing.Problems.Count == 1 &&
            !File.Exists(Path.Combine(almostDst, "b.txt")) &&
            File.Exists(Path.Combine(almostSrc, "moved.txt")));

        // 同じ場所に別のファイルが来ていたら、コピーでも
        // 名前変更だけの移動でも、黙ってそちらを処理しない。
        var now = FilerCore.TryReadEntry(Path.Combine(almostSrc, "c.txt"))!;
        var stale = now with { Created = now.Created.AddDays(-1) };
        var copyReplaced = FileTransfer.CopyOrMove(new[] { stale }, almostDst, move: false);
        var moveReplaced = FileTransfer.CopyOrMove(new[] { stale }, almostDst, move: true);
        Check("source replaced by another file: copy and move both refuse",
            copyReplaced.Done == 0 && copyReplaced.Problems.Count == 1 &&
            moveReplaced.Done == 0 && moveReplaced.Problems.Count == 1 &&
            !File.Exists(Path.Combine(almostDst, "c.txt")) &&
            File.ReadAllText(Path.Combine(almostSrc, "c.txt")) == "a");

        // 中身を編集しただけの同じファイルはそのまま写る。
        File.WriteAllText(Path.Combine(almostSrc, "c.txt"), "edited");
        var edited = FileTransfer.CopyOrMove(new[] { now }, almostDst, move: false);
        Check("same source edited while choosing still copies",
            edited.Done == 1 &&
            File.ReadAllText(Path.Combine(almostDst, "c.txt")) == "edited");

        // 型まで替わっていたら作成日時が読めていなくても止める。
        File.WriteAllText(Path.Combine(almostSrc, "d.txt"), "d");
        var wasFile = FilerCore.TryReadEntry(Path.Combine(almostSrc, "d.txt"))!
            with { Created = DateTime.MinValue };
        File.Delete(Path.Combine(almostSrc, "d.txt"));
        Directory.CreateDirectory(Path.Combine(almostSrc, "d.txt"));
        var typeChanged = FileTransfer.CopyOrMove(new[] { wasFile }, almostDst, move: true);
        Check("source replaced by a folder: refused, folder untouched",
            typeChanged.Done == 0 && typeChanged.Problems.Count == 1 &&
            Directory.Exists(Path.Combine(almostSrc, "d.txt")) &&
            !Directory.Exists(Path.Combine(almostDst, "d.txt")));

        // 行き先窓の削除本体（確認を通った後の経路）。
        File.WriteAllText(Path.Combine(almostDst, "junk.txt"), "j");
        var junk = FilerCore.TryReadEntry(Path.Combine(almostDst, "junk.txt"))!;
        var deleted = Deletion.DeletePermanently(new[] { junk });
        var cancelled = Deletion.DeletePermanently(new[] { junk },
            token: new CancellationToken(canceled: true));
        Check("picker cleanup delete works, cancelled operation does nothing",
            deleted.Done == 1 && !File.Exists(Path.Combine(almostDst, "junk.txt")) &&
            cancelled.Cancelled && cancelled.Done == 0);
    }
    finally { try { Directory.Delete(almostTmp, recursive: true); } catch { } }
}


// --- F1キー一覧窓の大きさ ---
Check("key list: large screen keeps measured size, centred on owner",
    KeyListWindow.Place(1500, 800, new WindowRect(460, 170, 1000, 700),
        new WindowRect(0, 0, 1920, 1040)) == new WindowRect(210, 120, 1500, 800));
Check("key list: small screen stops at work area, text scrolls instead",
    KeyListWindow.Place(1700, 900, new WindowRect(100, 50, 900, 600),
        new WindowRect(0, 0, 1366, 728)) == new WindowRect(0, 0, 1366, 728) &&
    KeyListWindow.Place(1200, 700, new WindowRect(100, 50, 900, 600),
        new WindowRect(0, 0, 1366, 728)) is { Width: 1200, Height: 700 });
Check("key list: owner at edge of second monitor stays in that work area",
    KeyListWindow.Place(1000, 600, new WindowRect(3200, 600, 400, 300),
        new WindowRect(1920, 0, 1536, 824)) == new WindowRect(2456, 224, 1000, 600));
Check("key list: negative, tiny and extreme values do not crash",
    KeyListWindow.Place(-5, 0, new WindowRect(0, 0, 0, 0),
        new WindowRect(10, 20, 200, 150)) == new WindowRect(10, 20, 200, 150) &&
    KeyListWindow.Place(1, 1, new WindowRect(0, 0, 800, 600),
        new WindowRect(0, 0, 1920, 1040)) is
        { Width: KeyListWindow.MinWidth, Height: KeyListWindow.MinHeight } &&
    KeyListWindow.Place(int.MaxValue, int.MinValue,
        new WindowRect(0, 0, 800, 600), new WindowRect(0, 0, 0, 0)) is
        { Width: > 0, Height: KeyListWindow.MinHeight });

Check("key list states: four checkboxes states in every language",
    KeyListRules.StringKey(false, false) == "keysPlain" &&
    KeyListRules.StringKey(true, false) == "keysCtrl" &&
    KeyListRules.StringKey(false, true) == "keysShift" &&
    KeyListRules.StringKey(true, true) == "keysCtrlShift" &&
    L.Codes.All(c => KeyListRules.StringKeys.All(k =>
        L.Catalog(c)[k].Split('\n').Length ==
            L.Catalog("ja")[k].Split('\n').Length) &&
        L.Catalog(c)["keysNone"].Length > 0));
Check("key list states: representative keys only in their state",
    L.Codes.All(c =>
    {
        var plain = L.Catalog(c)["keysPlain"];
        var ctrl = L.Catalog(c)["keysCtrl"];
        var shift = L.Catalog(c)["keysShift"];
        var both = L.Catalog(c)["keysCtrlShift"];
        return plain.Contains("\nC   ") && plain.Contains("\nJ   ") &&
            plain.Contains("Alt+Enter") && plain.Contains("Alt+Z") &&
            !plain.Contains("Ctrl+R") && !plain.Contains("Shift+J") &&
            ctrl.Contains("Ctrl+R") && !ctrl.Contains("Shift+J") &&
            !ctrl.Contains("Ctrl+Shift+A") &&
            shift.Contains("Shift+J") && shift.Contains("Shift+Home") &&
            !shift.Contains("Ctrl+R") && !shift.Contains("Ctrl+Shift+A") &&
            both.Contains("Ctrl+Shift+A") && both.Contains("Ctrl+Shift+V") &&
            !both.Contains("Ctrl+R") && !both.Contains("Alt+Enter");
    }));
Check("key list empty state shows a note, not a blank window",
    KeyListRules.Display("", "(none)") == "(none)" &&
    KeyListRules.Display("  ", "(none)") == "(none)" &&
    KeyListRules.Display(null, "(none)") == "(none)" &&
    KeyListRules.Display("C", "(none)") == "C");

Check("timestamp fields: split fields keep untouched parts and milliseconds",
    FileTimestamp.Fields(new DateTime(2021, 3, 4, 5, 6, 8, 7))
        .SequenceEqual(new[] { "2021", "3", "4", "5", "6", "8", "007" }) &&
    FileTimestamp.TryAssemble(
        new[] { "2021", "3", "4", "9", "6", "8", "007" },
        out var assembled, out _) &&
    assembled == new DateTime(2021, 3, 4, 9, 6, 8, 7) &&
    assembled.Kind == DateTimeKind.Local);
Check("timestamp fields: leap year, impossible and boundary fields",
    FileTimestamp.TryAssemble(new[] { "2024", "2", "29", "0", "0", "0", "0" },
        out _, out _) &&
    !FileTimestamp.TryAssemble(new[] { "2026", "2", "30", "0", "0", "0", "0" },
        out _, out var badDay) && badDay == 2 &&
    !FileTimestamp.TryAssemble(new[] { "2026", "2", "29", "0", "0", "0", "0" },
        out _, out _) &&
    !FileTimestamp.TryAssemble(new[] { "2026", "1", "1", "24", "0", "0", "0" },
        out _, out var badHour) && badHour == 3 &&
    !FileTimestamp.TryAssemble(new[] { "1600", "12", "31", "23", "59", "59", "999" },
        out _, out var badYear) && badYear == 0 &&
    FileTimestamp.TryAssemble(new[] { "1601", "1", "1", "0", "0", "0", "0" },
        out _, out _) &&
    !FileTimestamp.TryAssemble(new[] { "2026", "13", "1", "0", "0", "0", "0" },
        out _, out var badMonth) && badMonth == 1 &&
    !FileTimestamp.TryAssemble(new[] { "2026", "", "1", "0", "0", "0", "0" },
        out _, out _) &&
    !FileTimestamp.TryAssemble(new[] { "202x", "1", "1", "0", "0", "0", "0" },
        out _, out _) &&
    !FileTimestamp.TryAssemble(null, out _, out _));
Check("timestamp fields: current time fills every field, labels in 13 languages",
    FileTimestamp.TryAssemble(FileTimestamp.Fields(DateTime.Now), out _, out _) &&
    L.Codes.All(c => L.Catalog(c)["timestampFields"].Split('|').Length == 7 &&
        L.Catalog(c)["timestampHint"].Contains("Tab")));


// --- 複数列表示（純粋計算、合成の実測幅だけ） ---
// フォント実測の前提: 半角1文字8px、全角1文字16px、名前の余白8px。
// 前置き50px、拡張子54px、詳細は既定のサイズ138＋更新日108＋
// 更新時刻86=332px、列間隔16px、行高22px、横バー17px。
// 実機フォントでは数px動きうるので、ここは形の合格条件を見る。
{
    const int prefix = 50, extW = 54, details = 332, gap = 16;
    int Pitch(int name, int e = extW, int d = details) =>
        ListLayout.ColumnPitch(prefix, name, e, d, gap);
    ListLayout Lay(int w, int count, int column, int h = 600) =>
        ListLayout.Compute(w, h, 22, 17, count, column);

    Check("columns: pitch is prefix+name+extension+details+gap, never stretched to window",
        Pitch(104) == 556 && Lay(1084, 1023, Pitch(104)).ColumnWidth == 556 &&
        Lay(2000, 1023, Pitch(104)).ColumnWidth == 556 &&
        Lay(400, 1023, Pitch(104)).ColumnWidth == 556);
    Check("columns: one extreme name decides the width, no outlier removal",
        ListLayout.RequiredWidth(
            Enumerable.Repeat(96, 999).Append(800), padding: 8, minimum: 40) == 808 &&
        ListLayout.RequiredWidth(Array.Empty<int>(), padding: 8, minimum: 40) == 40);

    // 短い名前だけ（8文字）: 詳細付き2列が完全に収まり、3列目も顔を出す
    var shortOnly = Lay(1084, 1023, Pitch(8 * 8 + 8));
    Check("columns: short names only, two full columns plus a partial third (8px/char)",
        shortOnly.ColumnWidth == 524 && shortOnly.FullColumns == 2 &&
        shortOnly.VisibleColumns(0) == (0, 2) && shortOnly.NeedsScrollBar);

    // 実例1の形: 1,023件、短い写真名相当（12文字）、約1084px。
    // 空白が増えるのではなく次列が出て、その名前まで読める。
    var photos = Lay(1084, 1023, Pitch(12 * 8 + 8));
    Check("columns: 1023 short photo names at 1084px show the next column, not blank space",
        photos.ColumnWidth == 556 && photos.VisibleColumns(0) == (0, 1) &&
        photos.ColumnX(1, 0) == 556 &&
        556 + prefix + (12 * 8 + 8) <= 1084 && photos.Rows == 26 &&
        photos.TotalColumns == 40);

    // 実例2の形: 1,324件、短い名前大半＋約35文字が少し。長い方が
    // 列幅を決め、詳細付き2列は完全には収まらないが、次列の名前が
    // 見えて詳細は窓の外。「完全に収まる時だけ2列」では出ない形。
    var mixedName = ListLayout.RequiredWidth(
        Enumerable.Repeat(12 * 8, 1300).Concat(Enumerable.Repeat(35 * 8, 24)),
        padding: 8, minimum: 40);
    var mixed = Lay(1084, 1324, Pitch(mixedName));
    var mixedNarrower = Lay(1069, 1324, Pitch(mixedName));
    Check("columns: 1324 mixed names at 1084px, long names set width and next name shows",
        mixedName == 288 && mixed.ColumnWidth == 740 && mixed.FullColumns == 1 &&
        mixed.VisibleColumns(0) == (0, 1) &&
        740 + prefix + mixedName <= 1084 &&          // 次列の名前は最後まで
        740 + prefix + mixedName + extW > 1084 &&     // 詳細は窓の外
        mixed.NeedsScrollBar && mixed.PageItems == mixed.Rows &&
        mixedNarrower.VisibleColumns(0) == (0, 1) &&
        740 + prefix < 1069);

    // 実例3の形: 650件、長い日本語名（全角50文字相当の実測幅）。
    // 名前は省略記号なしで最後まで出て、詳細と次列は横送り側。
    // ピクセル単位で送れば詳細に届く（列吸着だけにしない）。
    var longJp = Lay(1084, 650, Pitch(50 * 16 + 8));
    Check("columns: 650 long fullwidth names, name fits whole and details reachable by scrolling",
        longJp.ColumnWidth == 1260 && prefix + (50 * 16 + 8) <= 1084 &&
        longJp.VisibleColumns(0) == (0, 0) && longJp.NeedsScrollBar &&
        longJp.FullColumns == 1 && longJp.MaxScroll >= 1260 - 1084 &&
        longJp.ColumnX(longJp.TotalColumns - 1, longJp.MaxScroll) +
            longJp.ColumnWidth == 1084 &&
        longJp.VisibleColumns(176).First == 0);

    // 字数上限そのものは無効化しない。切った後の表示文字列を測る。
    var capped = new DisplaySettings();
    var cappedParts = capped.NameParts(new FileEntry(
        new string('a', 300) + ".txt", "/x/f.txt", false, 1,
        new DateTime(2026, 1, 1), FileAttributes.Normal));
    Check("columns: name_max still caps characters before measuring",
        capped.NameMax == 200 && cappedParts.Name.Length == 200 &&
        cappedParts.Extension == "txt" &&
        Pitch(ListLayout.RequiredWidth(new[] { cappedParts.Name.Length * 8 },
            padding: 8, minimum: 40)) == Pitch(1608));

    Check("columns: no extension and details off both narrow the column",
        Pitch(104, e: 0) == 502 && Lay(1084, 500, Pitch(104, e: 0)).FullColumns == 2 &&
        Pitch(104, d: 0) == 224 && Lay(1084, 500, Pitch(104, d: 0)).FullColumns == 4 &&
        Pitch(104, d: 332 + 108 + 86 + 76) > Pitch(104));
    Check("columns: narrow and wide windows",
        Lay(400, 500, 300).FullColumns == 1 &&
        Lay(400, 500, 300).VisibleColumns(0) == (0, 1) &&
        Lay(2000, 500, 300).FullColumns == 6 &&
        Lay(2000, 500, 300).PageItems == Lay(2000, 500, 300).Rows * 6);

    // 境界: ちょうど収まれば横バーなし、1px狭ければ出て行数が減る
    var exact = Lay(1000, 40, 500, h: 440);
    var oneLess = Lay(999, 40, 500, h: 440);
    Check("columns: exact fit has no bar, one pixel less has a bar and fewer rows",
        !exact.NeedsScrollBar && exact.Rows == 20 && exact.TotalColumns == 2 &&
        exact.MaxScroll == 0 && oneLess.NeedsScrollBar && oneLess.Rows == 19 &&
        oneLess.VisibleColumns(0).Last >= 1);
    Check("columns: next column starting outside the window is not drawn",
        longJp.VisibleColumns(0) == (0, 0) && Lay(1084, 10, 556).TotalColumns == 1);

    // カーソル追随。途中列へ入るとページ切替ではなく1列分だけずれる
    var grid = Lay(1084, 1000, 300);
    Check("columns: entering a partial column shifts by exactly one column",
        grid.Rows == 26 && grid.FullColumns == 3 && grid.PageItems == 78 &&
        grid.VisibleColumns(0) == (0, 3) &&
        grid.ScrollToShow(78, 0) == 300 &&
        grid.ScrollToShow(77, 0) == 0 &&
        grid.ScrollToShow(0, 300) == 0 &&
        grid.ScrollToShow(52, 300) == 300); // 完全に見えていれば手動位置のまま
    Check("columns: down from a column bottom lands on the next column top",
        grid.ColumnOf(77) == 2 && grid.RowOf(77) == 25 &&
        grid.ColumnOf(78) == 3 && grid.RowOf(78) == 0 &&
        grid.ScrollToShow(78, grid.ScrollToShow(77, 0)) == 300 &&
        grid.RowOf(0) == 0 && grid.ColumnOf(0) == 0); // 親の行も1件
    Check("columns: left/right one column, page excludes partial, ends clamp",
        FilerCore.ClampCursor(10, 1000, grid.Rows) == 36 &&
        FilerCore.ClampCursor(36, 1000, -grid.Rows) == 10 &&
        FilerCore.ClampCursor(10, 1000, grid.PageItems) == 88 &&
        FilerCore.ClampCursor(77, 100, 26) == 99 &&   // 最後の不完全列は最後の1件へ
        FilerCore.ClampCursor(5, 100, -26) == 0 &&
        grid.ScrollToShow(999, 0) == grid.MaxScroll);

    // 窓より広い列: 手動横スクロールを壊さず、掛かっていなければ列の頭へ
    Check("columns: wide column keeps manual scroll, right key puts next column at left edge",
        longJp.ScrollToShow(0, 176) == 176 &&
        longJp.ScrollToShow(5, 500) == 500 &&
        longJp.ScrollToShow(26, 0) == 1260 &&
        longJp.ColumnX(1, longJp.ScrollToShow(26, 0)) == 0 &&
        longJp.ScrollToShow(0, 1260) == 0);

    // リサイズ後もカーソルが見える
    var resized = Lay(650, 1000, 300);
    var resizedScroll = resized.ScrollToShow(200, grid.ScrollToShow(200, 0));
    Check("columns: cursor stays fully visible after resize",
        resized.ColumnX(resized.ColumnOf(200), resizedScroll) >= 0 &&
        resized.ColumnX(resized.ColumnOf(200), resizedScroll) + 300 <= 650 &&
        Lay(1084, 1000, 300).ScrollToShow(200, resizedScroll) >= 0);

    // 座標判定
    var hit = Lay(1084, 100, 300);
    Check("columns: hit testing by column and row, scrolled or not",
        hit.IndexAt(0, 0, 0) == 0 && hit.IndexAt(299, 21, 0) == 0 &&
        hit.IndexAt(300, 22, 0) == 27 && grid.IndexAt(0, 0, 300) == 26 &&
        grid.IndexAt(150, 0, 150) == 26);
    Check("columns: remainder below, empty cells and outside are -1",
        hit.IndexAt(0, 26 * 22, 0) == -1 &&
        hit.IndexAt(0, 599, 0) == -1 &&
        hit.IndexAt(900, 22 * 22, 0) == -1 &&   // 最後の列の空きセル
        hit.IndexAt(-1, 0, 0) == -1 && hit.IndexAt(1084, 0, 0) == -1 &&
        Lay(1500, 20, 300).IndexAt(400, 0, 0) == -1);

    var empty = Lay(1084, 0, 556);
    var huge = Lay(1084, 200000, 556);
    Check("columns: empty, one item and huge counts do not crash",
        empty.TotalColumns == 0 && empty.VisibleColumns(0) == (0, -1) &&
        empty.IndexAt(0, 0, 0) == -1 && empty.ScrollToShow(0, 99) == 0 &&
        !Lay(1084, 1, 556).NeedsScrollBar &&
        Lay(1084, 1, 1260).NeedsScrollBar && Lay(1084, 1, 1260).MaxScroll == 176 &&
        huge.TotalColumns == 7693 && huge.ScrollToShow(199999, 0) == huge.MaxScroll &&
        huge.IndexAt(0, 0, huge.MaxScroll) >= 0);
    Check("columns: picker-sized narrow window stays one visible column with a bar",
        Lay(700, 500, 740).FullColumns == 1 &&
        Lay(700, 500, 740).VisibleColumns(0) == (0, 0) &&
        Lay(700, 500, 740).NeedsScrollBar &&
        Lay(700, 500, 740).PageItems == Lay(700, 500, 740).Rows);
    Check("columns: key list says one column and one screen in every language",
        L.Catalog("ja")["keysPlain"].Contains("1列移動") &&
        L.Codes.All(c => L.Catalog(c)["keysPlain"].Contains("← →") &&
            L.Catalog(c)["keysPlain"].Contains("PgUp PgDn")));
}

// --- 複数列表示・列ごとの列幅（v0.1.45、純粋計算） ---
// 前提は上のブロックと同じ: 半角1文字8px、前置き50px、拡張子54px、
// 詳細332px、列間隔16px、行高22px、横バー17px。名前幅は列ごとに
// 「その列の最長＋余白8px（最低40px）」、ピッチは固定部452px＋名前幅。
// 詳細332pxの内訳は容量138＋日付108＋時刻86。容量は実測130pxの
// 項目ばかり（130＋余白8＝138）として渡し、日付・時刻の194pxは
// 固定分として渡すので、合計は従来どおり332pxになる。
{
    const int prefix = 50, extW = 54, details = 332, gap = 16;
    ListLayout Per(int w, IReadOnlyList<int> names, int h = 600) =>
        ListLayout.Compute(w, h, 22, 17, names, prefix, extW,
            details - 138, names.Select(_ => 130).ToArray(), gap);

    // 78件。バー込みで行数26→ちょうど3列。長い名前（35文字相当
    // 280px）は2列目（索引30）にだけある。
    var names78 = Enumerable.Repeat(96, 78).ToArray();
    names78[30] = 280;
    var per = Per(1084, names78);
    Check("columns per-column: only the column with the long name is wide",
        per.PerColumn && per.Rows == 26 && per.TotalColumns == 3 &&
        per.PitchAt(0) == 556 && per.PitchAt(1) == 740 && per.PitchAt(2) == 556 &&
        per.NameWidthAt(0) == 104 && per.NameWidthAt(1) == 288 &&
        per.NameWidthAt(2) == 104);
    Check("columns per-column: total is narrower than folder-wide uniform",
        per.ContentWidth == 556 + 740 + 556 && per.ContentWidth < 3 * 740 &&
        per.NeedsScrollBar && per.MaxScroll == per.ContentWidth - 1084);
    Check("columns per-column: starts accumulate, visible range follows widths",
        per.ColumnStart(0) == 0 && per.ColumnStart(1) == 556 &&
        per.ColumnStart(2) == 1296 && per.ColumnStart(3) == per.ContentWidth &&
        per.VisibleColumns(0) == (0, 1) &&
        per.ColumnX(2, per.MaxScroll) + per.PitchAt(2) == 1084);
    Check("columns per-column: widths do not change while scrolling",
        per.ColumnX(1, 0) - per.ColumnX(0, 0) == 556 &&
        per.ColumnX(1, 100) - per.ColumnX(0, 100) == 556 &&
        per.ColumnX(2, 500) - per.ColumnX(1, 500) == 740 &&
        per.PitchAt(1) == 740);
    Check("columns per-column: page is the fully fitting columns from the front",
        per.FullColumns == 1 && per.PageItems == per.Rows);
    Check("columns per-column: cursor follow across unequal columns",
        per.ScrollToShow(26, 0) == 556 &&       // 2列目の頭が左端へ
        per.ColumnX(1, per.ScrollToShow(26, 0)) == 0 &&
        per.ScrollToShow(0, 556) == 0 &&
        per.ScrollToShow(52, 0) == per.MaxScroll &&  // 最終列は右端が窓端
        per.ColumnX(2, per.ScrollToShow(52, 0)) + per.PitchAt(2) == 1084 &&
        per.ScrollToShow(25, 0) == 0);           // 完全に見えていれば動かない
    Check("columns per-column: hit testing uses each column's own width",
        per.IndexAt(555, 0, 0) == 0 && per.IndexAt(556, 0, 0) == 26 &&
        per.IndexAt(600, 22, 0) == 27 &&
        per.IndexAt(528, 0, per.MaxScroll) == 52 &&
        per.IndexAt(1083, 0, per.MaxScroll) == 52);

    // リサイズ（高さ変更）で行数が変われば、列の組み直しと再計算
    var shorter = Per(1084, names78, h: 300);
    Check("columns per-column: resize regroups columns and recomputes widths",
        shorter.Rows == 12 && shorter.TotalColumns == 7 &&
        shorter.PitchAt(2) == 740 && shorter.PitchAt(0) == 556 &&
        shorter.PitchAt(6) == 556);
    // 広い窓ではバーが消えて行数が戻り、幅の並びは同じ考え方
    var wide = Per(2000, names78);
    Check("columns per-column: wide window drops the bar and regroups",
        !wide.NeedsScrollBar && wide.Rows == 27 && wide.TotalColumns == 3 &&
        wide.PitchAt(1) == 740 && wide.MaxScroll == 0 &&
        wide.VisibleColumns(0) == (0, 2));
    // 名前が全部同じなら、列ごとの幅は均一幅と同じ並びになる
    var allSame = Per(1084, Enumerable.Repeat(96, 78).ToArray());
    var uniform = ListLayout.Compute(1084, 600, 22, 17, 78, 556);
    Check("columns per-column: equal names match the uniform layout",
        allSame.PitchAt(0) == 556 && allSame.PitchAt(1) == 556 &&
        allSame.PitchAt(2) == 556 &&
        allSame.Rows == uniform.Rows &&
        allSame.ContentWidth == uniform.ContentWidth &&
        allSame.VisibleColumns(0) == uniform.VisibleColumns(0) &&
        allSame.ScrollToShow(52, 0) == uniform.ScrollToShow(52, 0));
    // 字数上限で切った後の実測が対象（上限そのものは無効化しない）
    var cappedOne = Per(1084, new[] { 200 * 8, 100 });
    Check("columns per-column: capped name width decides its column",
        cappedOne.TotalColumns == 1 && cappedOne.NameWidthAt(0) == 1608 &&
        cappedOne.PitchAt(0) == 452 + 1608 &&
        cappedOne.ScrollToShow(1, 300) == 300); // 窓より広い列は手動位置を壊さない
    // 容量だけ列ごと（v0.1.50）: 大きい容量のある列だけ容量欄が
    // 広がり、他の列はその列の最長で締まる。日付・時刻は固定のまま。
    var sizeWidths = Enumerable.Repeat(60, 78).ToArray();
    sizeWidths[30] = 200;
    var perSize = ListLayout.Compute(1084, 600, 22, 17, names78,
        prefix, extW, 194, sizeWidths, gap);
    Check("columns per-column: size width follows its own column only",
        perSize.SizeWidthAt(0) == 68 && perSize.SizeWidthAt(1) == 208 &&
        perSize.SizeWidthAt(2) == 68 &&
        perSize.PitchAt(0) ==
            ListLayout.ColumnPitch(prefix, 104, extW, 194 + 68, gap) &&
        perSize.PitchAt(1) ==
            ListLayout.ColumnPitch(prefix, 288, extW, 194 + 208, gap));
    // 容量欄がなければ、詳細は固定分の合計のまま
    var noSize = ListLayout.Compute(1084, 600, 22, 17, names78,
        prefix, extW, details, null, gap);
    Check("columns per-column: no size column keeps the fixed details total",
        noSize.SizeWidthAt(0) == 0 &&
        noSize.PitchAt(0) ==
            ListLayout.ColumnPitch(prefix, 104, extW, details, gap) &&
        noSize.PitchAt(1) ==
            ListLayout.ColumnPitch(prefix, 288, extW, details, gap));
    // 空とピッカー寸法の狭い窓
    var none = Per(1084, Array.Empty<int>());
    var picker = Per(700, names78);
    Check("columns per-column: empty and picker-sized windows do not crash",
        none.TotalColumns == 0 && none.VisibleColumns(0) == (0, -1) &&
        none.IndexAt(0, 0, 0) == -1 && none.ScrollToShow(0, 99) == 0 &&
        picker.FullColumns == 1 && picker.NeedsScrollBar &&
        picker.PageItems == picker.Rows);
}

// --- コピー・移動先をHの履歴にも入れる（合成フォルダーだけ） ---
{
    var histTmp = Path.Combine(Path.GetTempPath(),
        "remujp-hist-" + Guid.NewGuid().ToString("N"));
    var src = Path.Combine(histTmp, "src");
    var dst = Path.Combine(histTmp, "dst");
    var other = Path.Combine(histTmp, "other");
    Directory.CreateDirectory(src);
    Directory.CreateDirectory(dst);
    Directory.CreateDirectory(other);
    try
    {
        IReadOnlyList<string> folder = new[] { src };
        IReadOnlyList<string> destination = Array.Empty<string>();
        string? lastCurrent = src;
        void Usable(string path) =>
            (folder, destination) = InputHistory.RecordDestination(folder, destination, path);
        string PutHist(string name, string text = "x")
        {
            var p = Path.Combine(src, name);
            File.WriteAllText(p, text);
            return p;
        }

        var copied = DestinationTransfer.Execute(new[] { Real(PutHist("a.txt")) },
            new DestinationChoice(dst, true), src, move: false, usableDestination: Usable);
        InputHistory.Save(histTmp, InputHistoryKind.Folder, folder);
        Check("history: after copy the destination heads the H history and is saved",
            copied.Done == 1 && folder[0] == dst && destination[0] == dst &&
            InputHistory.Load(histTmp, InputHistoryKind.Folder)[0] == dst);

        // コピー後の読み直し・監視更新で現在地が先頭へ戻らない
        (folder, lastCurrent) = InputHistory.RecordCurrent(folder, src, lastCurrent);
        (folder, lastCurrent) = InputHistory.RecordCurrent(folder, src, lastCurrent);
        Check("history: reloads of the same folder do not push the copy target back",
            folder[0] == dst && folder.Count(x => x == src) == 1);

        var moved = DestinationTransfer.Execute(new[] { Real(PutHist("b.txt")) },
            new DestinationChoice(other, true), src, move: true, usableDestination: Usable);
        Check("history: after move the destination heads the H history",
            moved.Done == 1 && folder[0] == other && destination[0] == other);

        DestinationTransfer.Execute(new[] { Real(PutHist("c.txt")) },
            new DestinationChoice(dst, true), src, move: false, usableDestination: Usable);
        Check("history: a repeated destination moves to the head without duplicating",
            folder[0] == dst && folder.Count(x => x == dst) == 1 &&
            destination.Count(x => x == dst) == 1);

        // 相対指定と新規作成は解決後の実際のフォルダー
        DestinationTransfer.Execute(new[] { Real(PutHist("d.txt")) },
            new DestinationChoice("made", true), src, move: false, usableDestination: Usable);
        Check("history: relative newly created destination is the resolved folder",
            folder[0] == Path.Combine(src, "made") && Directory.Exists(folder[0]));

        var beforeCancel = folder;
        var cancelledChoice = new DestinationCompletion();
        cancelledChoice.TryCancel();
        if (cancelledChoice.Choice is { } never)
            DestinationTransfer.Execute(new[] { Real(PutHist("e.txt")) }, never, src,
                move: false, usableDestination: Usable);
        var blocker = PutHist("blocker");
        var unusable = DestinationTransfer.Execute(new[] { Real(PutHist("f.txt")) },
            new DestinationChoice("blocker", true), src, move: false,
            usableDestination: Usable);
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        DestinationTransfer.Execute(new[] { Real(PutHist("g.txt")) },
            new DestinationChoice(other, true), src, move: false,
            token: stopped.Token, usableDestination: Usable);
        Check("history: cancel, unusable destination and pre-cancel add nothing",
            unusable.Done == 0 && ReferenceEquals(beforeCancel, folder) &&
            File.Exists(blocker));

        // 行き先専用履歴と同じ時点（準備できた時）なので、全件スキップと
        // 転送の途中中止でも、実際に使えた行き先は残る。
        File.WriteAllText(Path.Combine(other, "h.txt"), "old");
        DestinationTransfer.Execute(new[] { Real(PutHist("h.txt", "new")) },
            new DestinationChoice(other, true), src, move: false,
            confirmConflict: _ => new ConflictDecision(ConflictAction.Skip),
            usableDestination: Usable);
        var afterSkip = folder[0];
        File.WriteAllText(Path.Combine(dst, "i.txt"), "old");
        DestinationTransfer.Execute(new[] { Real(PutHist("i.txt", "new")) },
            new DestinationChoice(dst, true), src, move: false,
            confirmConflict: _ => ConflictDecision.Cancel,
            usableDestination: Usable);
        Check("history: all-skipped and mid-transfer cancel keep the usable destination",
            afterSkip == other && folder[0] == dst && destination[0] == dst);

        // 移動して戻ってきた時は現在地が改めて先頭へ入る。
        // 開けなかった場所は入らないが、そこから戻れば元の場所が入る。
        (folder, lastCurrent) = InputHistory.RecordCurrent(folder, other, lastCurrent);
        var wentAway = folder[0];
        (folder, lastCurrent) = InputHistory.RecordCurrent(folder, src, lastCurrent);
        var cameBack = folder[0];
        (folder, lastCurrent) = InputHistory.RecordCurrent(
            folder, Path.Combine(histTmp, "gone"), lastCurrent, usable: false);
        var afterFailure = folder[0];
        (folder, lastCurrent) = InputHistory.RecordCurrent(folder, other, lastCurrent);
        Check("history: going away and coming back records again, failures do not",
            wentAway == other && cameBack == src && afterFailure == src &&
            folder[0] == other && !folder.Any(x => x.EndsWith("gone")));
    }
    finally { try { Directory.Delete(histTmp, recursive: true); } catch { } }
}

// --- C／M完了後のマーク解除（合成フォルダーだけ） ---
{
    var markTmp = Path.Combine(Path.GetTempPath(),
        "remujp-marks-" + Guid.NewGuid().ToString("N"));
    var src = Path.Combine(markTmp, "src");
    var dst = Path.Combine(markTmp, "dst");
    var cancelDst = Path.Combine(markTmp, "cancel-dst");
    Directory.CreateDirectory(src);
    Directory.CreateDirectory(dst);
    Directory.CreateDirectory(cancelDst);
    string PutMark(string name, string text = "x")
    {
        var path = Path.Combine(src, name);
        File.WriteAllText(path, text);
        return path;
    }
    try
    {
        var keep = PutMark("keep.txt", "keep");
        var copyA = PutMark("copy-a.txt", "a");
        var copyB = PutMark("copy-b.txt", "b");
        var copyMarks = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { copyA, copyB, keep };
        // ピッカーで表示中フォルダを選ぶ経路。カーソル位置ではなく dst が答え。
        var pickerChoice = new DestinationChoice(
            DestinationSelection.Selected(dst, Real(keep)), true);
        var copied = DestinationTransfer.Execute(
            new[] { Real(copyA), Real(copyB) }, pickerChoice, src, move: false);
        var afterCopyDisplay = FilerCore.BuildDisplay(
            FilerCore.LoadSnapshot(src), new ViewOptions(), null, 0,
            copied.RemainingMarks(copyMarks));
        Check("marks: picker copy clears all completed targets and keeps other marks",
            copied.Done == 2 && copied.CompletedPaths is not null &&
            copied.CompletedPaths.ToHashSet(StringComparer.OrdinalIgnoreCase)
                .SetEquals(new[] { copyA, copyB }) &&
            copied.RemainingMarks(copyMarks).SetEquals(new[] { keep }) &&
            afterCopyDisplay.Marks.SetEquals(new[] { keep }) &&
            File.Exists(Path.Combine(dst, "copy-a.txt")) &&
            File.Exists(Path.Combine(dst, "copy-b.txt")));

        // 直接書いた相対パスも、解決後のフォルダーへ移動して同じく解除する。
        var moveA = PutMark("move-a.txt", "a");
        var moveB = PutMark("move-b.txt", "b");
        var moveMarks = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { moveA, moveB, keep };
        var typedMove = DestinationTransfer.Execute(
            new[] { Real(moveA), Real(moveB) },
            new DestinationChoice("moved-here", true), src, move: true);
        var typedDest = Path.Combine(src, "moved-here");
        Check("marks: typed relative move clears all completed targets",
            typedMove.Done == 2 &&
            typedMove.RemainingMarks(moveMarks).SetEquals(new[] { keep }) &&
            !File.Exists(moveA) && !File.Exists(moveB) &&
            File.Exists(Path.Combine(typedDest, "move-a.txt")) &&
            File.Exists(Path.Combine(typedDest, "move-b.txt")));

        // マークなしの単体操作では、無関係なマークを消したり増やしたりしない。
        var single = PutMark("single.txt", "single");
        var unrelatedMarks = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { keep };
        var singleResult = FileTransfer.CopyOrMove(
            new[] { Real(single) }, dst, move: false);
        Check("marks: unmarked single operation leaves unrelated marks unchanged",
            singleResult.Done == 1 &&
            singleResult.RemainingMarks(unrelatedMarks).SetEquals(unrelatedMarks));

        // 開始前に中止された転送は、対象マークを一切変えない。
        var cancelTarget = PutMark("cancel-target.txt", "cancel");
        var cancelMarks = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { cancelTarget, keep };
        using var preCancelled = new CancellationTokenSource();
        preCancelled.Cancel();
        var notStarted = DestinationTransfer.Execute(
            new[] { Real(cancelTarget) }, new DestinationChoice(dst, true), src,
            move: false, token: preCancelled.Token);
        Check("marks: transfer cancelled before starting changes no marks",
            notStarted.Cancelled && notStarted.Done == 0 &&
            notStarted.RemainingMarks(cancelMarks).SetEquals(cancelMarks) &&
            File.Exists(cancelTarget));

        // 部分失敗: 成功だけ解除し、同名スキップと失敗は再試行用に残す。
        var good = PutMark("good.txt", "good");
        var skip = PutMark("skip.txt", "new");
        File.WriteAllText(Path.Combine(dst, "skip.txt"), "old");
        var fail = PutMark("fail.txt", "fail");
        var failEntry = Real(fail);
        File.Delete(fail);
        var partialMarks = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { good, skip, fail, keep };
        var partialCopy = FileTransfer.CopyOrMove(
            new[] { Real(skip), Real(good), failEntry }, dst, move: false);
        Check("marks: partial copy clears success only, skip and failure remain",
            partialCopy.Done == 1 && partialCopy.Problems.Count == 2 &&
            partialCopy.RemainingMarks(partialMarks)
                .SetEquals(new[] { skip, fail, keep }) &&
            File.ReadAllText(Path.Combine(dst, "good.txt")) == "good" &&
            File.ReadAllText(Path.Combine(dst, "skip.txt")) == "old");

        var moveGood = PutMark("move-good.txt", "good");
        var moveSkip = PutMark("move-skip.txt", "new");
        File.WriteAllText(Path.Combine(dst, "move-skip.txt"), "old");
        var partialMoveMarks = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { moveGood, moveSkip, keep };
        var partialMove = FileTransfer.CopyOrMove(
            new[] { Real(moveSkip), Real(moveGood) }, dst, move: true);
        Check("marks: partial move clears success only, skipped source and mark remain",
            partialMove.Done == 1 && partialMove.Problems.Count == 1 &&
            partialMove.RemainingMarks(partialMoveMarks)
                .SetEquals(new[] { moveSkip, keep }) &&
            !File.Exists(moveGood) && File.Exists(moveSkip) &&
            File.ReadAllText(Path.Combine(dst, "move-skip.txt")) == "old");

        // 途中中止: 終わった項目は解除し、今の項目と未処理は残す。
        var first = PutMark("first.txt", "first");
        var second = PutMark("second.txt", "second");
        var stagedMarks = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { first, second, keep };
        using var cts = new CancellationTokenSource();
        var staged = FileTransfer.CopyOrMove(
            new[] { Real(first), Real(second) }, cancelDst, move: false,
            token: cts.Token,
            hooks: new FileOpHooks
            {
                Stage = (stage, name) =>
                {
                    if (stage == "committed" && name == "first.txt") cts.Cancel();
                },
            });
        Check("marks: mid-transfer cancel clears completed item and keeps unprocessed item",
            staged.Cancelled && staged.Done == 1 && staged.Unprocessed == 1 &&
            staged.RemainingMarks(stagedMarks).SetEquals(new[] { second, keep }) &&
            File.Exists(Path.Combine(cancelDst, "first.txt")) &&
            !File.Exists(Path.Combine(cancelDst, "second.txt")));
    }
    finally { try { Directory.Delete(markTmp, recursive: true); } catch { } }
}


// --- マーク集計の分割と差分（連続マークの高速化） ---
{
    var mkSnap = Snap(E("a.mp3", size: 4_698_446), E("b.txt", size: 152),
        E("dir", dir: true, size: 999_999), E("c.mp3", size: 1_000),
        E("d.mp3", size: 777));
    var disp = FilerCore.BuildDisplay(mkSnap, new ViewOptions(Wildcard: "*.txt"),
        null, 0, new[] { "/x/a.mp3", "/x/b.txt", "/x/dir", "/x/gone.mp3" });
    var whole = FilerCore.SummarizeHeader(mkSnap, disp);
    var visible = FilerCore.SummarizeVisible(mkSnap, disp);
    var markedPart = FilerCore.SummarizeMarked(
        FilerCore.BuildPathIndex(mkSnap.Items), disp.Marks);
    Check("mark summary split equals whole",
        whole.MarkedCount == markedPart.Count &&
        whole.MarkedFileBytes == markedPart.FileBytes &&
        whole.MarkedFolders == markedPart.Folders &&
        whole.VisibleCount == visible.VisibleCount &&
        whole.TotalCount == visible.TotalCount &&
        whole.VisibleFileBytes == visible.VisibleFileBytes);

    // 差分を積み重ねた結果が、直接の集計と一致すること（付け外し混在）
    var index = FilerCore.BuildPathIndex(mkSnap.Items);
    var running = new FilerCore.MarkedSummary(0, 0, 0);
    var set = new HashSet<string>(FilerCore.PathComparer);
    foreach (var (name, add) in new[]
    {
        ("a.mp3", true), ("dir", true), ("b.txt", true), ("a.mp3", false),
        ("c.mp3", true), ("dir", false), ("d.mp3", true),
    })
    {
        var item = mkSnap.Items.First(x => x.Name == name);
        if (add) set.Add(item.FullPath); else set.Remove(item.FullPath);
        running = FilerCore.AdjustMarked(running, item, add);
    }
    var direct = FilerCore.SummarizeMarked(index, set);
    Check("mark summary delta equals direct",
        running == direct && set.Count == 3,
        $"running={running} direct={direct}");

    // 親の行は差分でも数えない
    var parent = new FileEntry("..", "/x", true, 0,
        new DateTime(2026, 1, 1), FileAttributes.Directory, IsParent: true);
    Check("mark summary delta ignores parent",
        FilerCore.AdjustMarked(running, parent, true) == running);
}

// --- 連続マークが打鍵ごとに全件処理を繰り返さないこと（構造） ---
{
    string? FindSource(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 10 && dir is not null; i++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "REMUJP", name);
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        return null;
    }
    static string MethodBody(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        if (start < 0) return "";
        var next = source.IndexOf("\n    private ", start + signature.Length,
            StringComparison.Ordinal);
        return next < 0 ? source[start..] : source[start..next];
    }
    var mainForm = FindSource("MainForm.cs");
    Check("source MainForm.cs found for structure checks", mainForm is not null);
    if (mainForm is not null)
    {
        var body = MethodBody(mainForm, "private void ToggleMark()");
        Check("main ToggleMark commits state once per keypress",
            body.Length > 0 && !body.Contains("SetMarks(") &&
            !body.Contains("MoveCursor(") && body.Contains("AdjustMarked"));
    }
    var picker = FindSource("DestinationPicker.cs");
    if (picker is not null)
    {
        var body = MethodBody(picker, "private void ToggleMark()");
        Check("picker ToggleMark commits state once per keypress",
            body.Length > 0 && !body.Contains("SetMarks(") &&
            !body.Contains("SetCursor("));
    }
    var listControl = FindSource("FileListControl.cs");
    Check("list layout is cached across mark/cursor-only changes",
        listControl is not null && listControl.Contains("_cachedLayout") &&
        listControl.Contains("ReferenceEquals(_cachedLayoutMetrics, metrics)"));
}

// --- 計測（合否ではなく目安）: 5000件フォルダでの集計コスト ---
{
    var manyItems = Enumerable.Range(0, 5000)
        .Select(i => E($"f{i:D5}.mp3", size: 1000 + i)).ToArray();
    var bigSnap = Snap(manyItems);
    var bigDisp = new DisplayState(bigSnap.Items, 0,
        new HashSet<string>(manyItems.Take(2500).Select(x => x.FullPath),
            FilerCore.PathComparer));
    var benchSw = System.Diagnostics.Stopwatch.StartNew();
    for (var i = 0; i < 200; i++) _ = FilerCore.SummarizeHeader(bigSnap, bigDisp);
    benchSw.Stop();
    var oldMs = benchSw.Elapsed.TotalMilliseconds / 200;
    var idx = FilerCore.BuildPathIndex(bigSnap.Items);
    var baseSummary = FilerCore.SummarizeMarked(idx, bigDisp.Marks);
    benchSw.Restart();
    for (var i = 0; i < 200; i++)
        _ = FilerCore.AdjustMarked(baseSummary, manyItems[2500 + (i % 100)], i % 2 == 0);
    benchSw.Stop();
    var newMs = benchSw.Elapsed.TotalMilliseconds / 200;
    Console.WriteLine(
        $"計測 mark summary 5000件: 全件集計 {oldMs:F3} ms/回, 差分 {newMs:F4} ms/回");
}

Console.WriteLine();
Console.WriteLine(failures.Count == 0
    ? $"ALL PASS: {passed} checks"
    : $"FAILED: {failures.Count} / {passed + failures.Count}");
foreach (var f in failures) Console.WriteLine("  " + f);
return failures.Count == 0 ? 0 : 1;
