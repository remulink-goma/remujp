using System.Text;

namespace REMUJP;

/// <summary>
/// ドロップオープン（Oキー）の判定だけ。画面部品とWin32呼び出しから
/// 分けて、合成テストで確かめる。
///
/// 手本はPyxis（2026-12-25にエミュレーターで実操作して確認）。
/// PyxisのOは「動作中のアプリで開く」であり、登録したアプリを
/// 新しく起動する機能ではない。一覧に出るのは、その時点で動いて
/// いてファイルのドロップを受け付ける（WS_EX_ACCEPTFILES）窓の
/// タイトルだけ。選ぶと対象をその窓へドロップしたのと同じ
/// WM_DROPFILES が届き、相手が前面に出る。登録や設定保存は無い。
/// </summary>
public static class DropOpenRules
{
    /// <summary>
    /// 対象は他の操作とそろえる。見えているマークがあればその一式
    /// （表示順、フォルダも含む）、無ければカーソルの1件。
    /// 親の行 &lt;..&gt; は対象外。
    /// </summary>
    public static IReadOnlyList<FileEntry> Targets(DisplayState display) =>
        FilerCore.SelectedItems(display);

    /// <summary>列挙した窓1つの材料。一覧へ入れるかは Include で決める。</summary>
    public readonly record struct WindowInfo(
        string Title, bool Visible, bool AcceptsFiles, bool OwnProcess);

    /// <summary>
    /// 一覧へ入れるのは、見えていて、題名があり、ドロップを受け付け、
    /// 自分（REMUJP）の窓でないもの。Pyxis自身が一覧に出なかったのと
    /// 同じ線引きで、Explorerのフォルダ窓のようにドロップ受け付けで
    /// ない窓も出ない。
    /// </summary>
    public static bool Include(WindowInfo window) =>
        window.Visible && window.AcceptsFiles && !window.OwnProcess &&
        !string.IsNullOrWhiteSpace(window.Title);

    /// <summary>
    /// WM_DROPFILES で渡す DROPFILES 構造そのもの（ワイド文字）。
    /// 先頭20バイトがヘッダー（pFiles=20、座標0、fNC=0、fWide=1）、
    /// 続いてパスがヌル終端で並び、最後にもう1つヌルで閉じる。
    /// </summary>
    public static byte[] BuildDropFiles(IReadOnlyList<string> paths)
    {
        var body = new List<byte>();
        foreach (var path in paths)
        {
            body.AddRange(Encoding.Unicode.GetBytes(path));
            body.Add(0); body.Add(0);
        }
        body.Add(0); body.Add(0);
        var data = new byte[20 + body.Count];
        BitConverter.GetBytes(20).CopyTo(data, 0); // pFiles
        BitConverter.GetBytes(1).CopyTo(data, 16); // fWide
        body.CopyTo(data, 20);
        return data;
    }
}
