using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace SolidCraftCsvTool;

public partial class MainWindow
{
    // A private, versioned text format keeps all underlying fields (including hidden
    // dimensions and machining JSON). Unicode TSV remains available to Excel/WPS.
    const string RollerRowsFormat = "SolidCraft.Rollers.Rows.v1";

    int[] ActionRows()
    {
        int[] rows = GetSelectedRows().Select(r => table.Rows.IndexOf(r)).Where(i => i >= 0).ToArray();
        if (rows.Length == 0 && grid.CurrentCell.Item is DataRowView current)
        {
            int index = table.Rows.IndexOf(current.Row);
            if (index >= 0) return [index];
        }
        return rows;
    }

    void InitializeRowActions()
    {
        var menu = new ContextMenu();
        grid.ContextMenu = menu;
        // DataGrid's normal right click selects a single cell, even if another cell
        // of this row already belongs to a multi-row selection. Keep that range.
        grid.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (grid.IsReadOnly || e.OriginalSource is not DependencyObject source ||
                FindAncestor<TextBoxBase>(source) != null) return;
            var row = FindAncestor<DataGridRow>(source);
            if (row?.Item is not DataRowView view) return;
            if (!ActionRows().Contains(table.Rows.IndexOf(view.Row)))
                SelectInserted(table.Rows.IndexOf(view.Row), FindAncestor<DataGridCell>(source)?.Column);
            e.Handled = true;
        };
        grid.ContextMenuOpening += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject editor && FindAncestor<TextBoxBase>(editor) != null) return;
            if (grid.IsReadOnly || e.OriginalSource is DependencyObject src && FindAncestor<DataGridColumnHeader>(src) != null)
            { e.Handled = true; return; }
            int[] rows = ActionRows();
            menu.Items.Clear();
            void Entry(string label, Action action, bool enabled = true, string gesture = "")
            {
                var item = new MenuItem { Header = label, InputGestureText = gesture, IsEnabled = enabled };
                item.Click += (_, _) => Guard(action);
                menu.Items.Add(item);
            }
            bool any = rows.Length != 0;
            Entry("复制辊密封（生成副本）", () => DuplicateRows(rows, rows[^1] + 1), any);
            Entry("上方插入辊密封", () => DuplicateRows([rows[0]], rows[0]), any);
            Entry("下方插入辊密封", () => DuplicateRows([rows[^1]], rows[^1] + 1), any);
            menu.Items.Add(new Separator());
            Entry("上移辊密封", () => MoveRows(rows, -1), any && rows[0] > 0, "Ctrl+Shift+↑");
            Entry("下移辊密封", () => MoveRows(rows, 1), any && rows[^1] < table.Rows.Count-1, "Ctrl+Shift+↓");
            menu.Items.Add(new Separator());
            Entry("复制整行到剪贴板", () => CopyRows(rows), any);
            bool rich = false, plain = false;
            try { rich = Clipboard.ContainsData(RollerRowsFormat); plain = Clipboard.ContainsText(); }
            catch (System.Runtime.InteropServices.ExternalException) { /* clipboard temporarily locked */ }
            Entry("粘贴为新行", () => PasteCopiedRows(any ? rows[^1]+1 : table.Rows.Count), rich);
            Entry("复制选中单元格", () => ApplicationCommands.Copy.Execute(null, grid),
                  any && ApplicationCommands.Copy.CanExecute(null, grid));
            Entry("粘贴单元格", () => PasteCells(Clipboard.GetText()), any && plain);
            menu.Items.Add(new Separator());
            Entry("删除辊密封", () => DeleteSelected(this, new RoutedEventArgs()), any);
        };
        menu.Opened += (_, _) => { if (grid.IsReadOnly) menu.IsOpen = false; };
    }

    static string UniqueCopyId(string source, HashSet<string> used)
    {
        string id = source.Trim();
        if (id.Length == 0) id = "1";
        int end = id.Length;
        while (end > 0 && char.IsAsciiDigit(id[end-1])) end--;
        string prefix = end == id.Length ? id+"-" : id[..end];
        string digits = end == id.Length ? "1" : id[end..];
        while (true)
        {
            char[] n = digits.ToCharArray();
            int pos = n.Length - 1;
            while (pos >= 0 && n[pos] == '9') n[pos--] = '0';
            if (pos >= 0) n[pos]++;
            digits = (pos < 0 ? "1" : "") + new string(n);
            if (used.Add(prefix + digits)) return prefix + digits;
        }
    }

    void SelectInserted(int index, DataGridColumn? column = null)
    {
        column = column?.Visibility == Visibility.Visible ? column : grid.Columns[0];
        grid.UnselectAll(); grid.SelectedCells.Clear();
        var cell = new DataGridCellInfo(table.DefaultView[index], column);
        grid.CurrentCell = cell;
        if (!grid.SelectedCells.Contains(cell)) grid.SelectedCells.Add(cell);
        grid.ScrollIntoView(cell.Item,column); grid.Focus();
    }

    void InsertCopies(object[][] copies, int target, bool preserveFreeIds)
    {
        if (copies.Length == 0 || target < 0 || target > table.Rows.Count) return;
        RunUndoable(() =>
        {
            var used = table.Rows.Cast<DataRow>().Select(row => (Convert.ToString(row[0]) ?? "").Trim())
                            .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (copy, offset) in copies.Select((value,i) => (value,i)))
            {
                var row = table.NewRow();
                row.ItemArray = (object[])copy.Clone();
                string id = Convert.ToString(row[0])?.Trim() ?? "";
                if (!preserveFreeIds || id.Length == 0 || !used.Add(id)) row[0] = UniqueCopyId(id, used);
                table.Rows.InsertAt(row, target + offset);
            }
        });
        SelectInserted(target);
        SetStatus($"已插入 {copies.Length} 行。");
    }

    void DuplicateRows(int[] rows, int target)
    {
        CommitRows();
        InsertCopies(rows.Select(i => table.Rows[i].ItemArray.Cast<object>().ToArray()).ToArray(), target, false);
    }

    void MoveRows(int[] rows, int step)
    {
        if (rows.Length == 0 || (step != -1 && step != 1) ||
            rows[0]+step < 0 || rows[^1]+step >= table.Rows.Count) return;
        CommitRows();
        var cells = GetSelectedCellPositions();
        var fullRows = grid.SelectedItems.OfType<DataRowView>().Select(v=>table.Rows.IndexOf(v.Row)).ToArray();
        var col = grid.CurrentColumn ?? grid.Columns[0];
        int current = grid.CurrentCell.Item is DataRowView v ? table.Rows.IndexOf(v.Row) : -1;
        RunUndoable(() =>
        {
            foreach (int i in step < 0 ? rows : rows.Reverse())
            {
                var old = table.Rows[i].ItemArray;
                table.Rows[i].ItemArray = table.Rows[i+step].ItemArray;
                table.Rows[i+step].ItemArray = old;
            }
        });
        int focus = (rows.Contains(current) ? current : rows[0]) + step;
        grid.UnselectAll(); grid.SelectedCells.Clear();
        var target = table.DefaultView[focus];
        grid.CurrentCell = new DataGridCellInfo(target,col);
        foreach (int r in fullRows) grid.SelectedItems.Add(table.DefaultView[r+step]);
        foreach (var cell in cells)
        {
            var info = new DataGridCellInfo(table.DefaultView[cell.Row+step],grid.Columns[cell.Column]);
            if (!grid.SelectedCells.Contains(info)) grid.SelectedCells.Add(info);
        }
        if (grid.SelectedCells.Count == 0) grid.SelectedCells.Add(grid.CurrentCell);
        grid.ScrollIntoView(target, col); grid.Focus();
        SetStatus($"已{(step < 0 ? "上移" : "下移")} {rows.Length} 行。");
    }

    void CopyRows(int[] rows)
    {
        if (rows.Length == 0) return;
        Clipboard.SetDataObject(BuildRowClipboard(rows), true);
        SetStatus($"已复制 {rows.Length} 个完整参数行，可在目标行下方粘贴。");
    }

    DataObject BuildRowClipboard(int[] rows)
    {
        CommitRows();
        var records = rows.Select(i => ModelRules.Columns.Select(c => ModelRules.Flags.Contains(c)
            ? (table.Rows[i][c] is true ? "1" : "0") : Convert.ToString(table.Rows[i][c],CultureInfo.InvariantCulture) ?? "").ToArray()).ToArray();
        static string Tsv(string s) => s.IndexOfAny(['\t','\r','\n','"']) < 0 ? s : "\"" + s.Replace("\"","\"\"") + "\"";
        var data = new DataObject();
        data.SetData(RollerRowsFormat, JsonSerializer.Serialize(records), false);
        data.SetText(string.Join("\r\n",records.Select(row => string.Join("\t",row.Select(Tsv)))));
        return data;
    }

    void PasteCopiedRows(int target) => InsertClipboardRows(Clipboard.GetDataObject(), target);

    void InsertClipboardRows(IDataObject? data, int target)
    {
        if (data?.GetData(RollerRowsFormat, false) is not string payload || payload.Length > 16*1024*1024)
            throw new InvalidDataException("剪贴板中没有可用的辊密封整行。");
        string[][] records = JsonSerializer.Deserialize<string[][]>(payload) ?? [];
        if (records.Length == 0 || records.Any(r => r == null || r.Length != ModelRules.Columns.Length || r.Any(s => s == null)))
            throw new InvalidDataException("剪贴板参数行格式不匹配。");
        foreach (var row in records) _ = CustomMachining.Read(row[^1]);
        object[][] copies = records.Select(r => r.Select((s,i) => ModelRules.Flags.Contains(ModelRules.Columns[i])
            ? (object)(s switch { "1" => true, "0" => false, _ => throw new InvalidDataException("无效的勾选项。") }) : s).ToArray()).ToArray();
        InsertCopies(copies, target, true);
    }

    bool HandleRowShortcut(Key key, ModifierKeys modifiers)
    {
        if (Keyboard.FocusedElement is TextBoxBase) return false;
        var rows = ActionRows();
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key is Key.Up or Key.Down)
        {
            MoveRows(rows, key == Key.Up ? -1 : 1);
            return true;
        }
        if (modifiers != ModifierKeys.Control) return false;
        // Normal cell selections keep native Excel-compatible copy/paste.
        if (key == Key.C && rows.Length > 0 && grid.SelectedItems.Count == rows.Length) { CopyRows(rows); return true; }
        if (key == Key.V && Clipboard.ContainsData(RollerRowsFormat))
        {
            PasteCopiedRows(rows.Length > 0 ? rows[^1]+1 : table.Rows.Count);
            return true;
        }
        return false;
    }
}
