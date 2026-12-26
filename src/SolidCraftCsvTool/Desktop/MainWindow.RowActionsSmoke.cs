using System.Data;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows;

namespace SolidCraftCsvTool;

public partial class MainWindow
{
    // Runs inside the packaged WPF app on Windows, exercising the real grid,
    // editable table, undo history and clipboard formats without changing the
    // host user's clipboard.
    void VerifyRowActions()
    {
        var original = CaptureTableSnapshot();
        try
        {
            table.Rows.Clear();
            foreach (var id in new[]{"A01","A02","A03","A04","A05"}) AddRow(ModelRules.DefaultRow(id));
            table.Rows[1]["子头宽"]="37";
            table.Rows[1]["左半圆"]=true;
            table.Rows[1]["孔距"]="60,120*4,60";
            table.Rows[1][CustomMachining.Column]="{}";
            var before=CaptureTableSnapshot();
            InitializeUndoRedo();
            void Require(bool ok,string what) { if (!ok) throw new InvalidOperationException("行操作回归："+what); }
            string Order()=>string.Join(",",table.Rows.Cast<DataRow>().Select(r=>r[0]));
            bool SameFields(int i,object[] src)=>table.Rows[i].ItemArray.Skip(1).SequenceEqual(src.Skip(1));
            void Choose(params int[] rows)
            {
                SelectInserted(rows[0],grid.Columns[1]);
                foreach(int i in rows.Skip(1))
                    grid.SelectedCells.Add(new DataGridCellInfo(table.DefaultView[i],grid.Columns[1]));
            }
            Choose(1,3);
            Require(HandleRowShortcut(Key.Up,ModifierKeys.Control|ModifierKeys.Shift),"移动快捷键");
            Require(Order()=="A02,A01,A04,A03,A05" && SameFields(0,before[1]) &&
                    ActionRows().SequenceEqual(new[]{0,2}),"不连续多选上移，选区及所有列完整");
            int count=undoHistory.Count;
            MoveRows(ActionRows(),-1);Require(undoHistory.Count==count,"首行上移应无效");
            MoveRows(ActionRows(),1);Require(SnapshotsEqual(before,CaptureTableSnapshot()),"多选下移");
            UndoSpreadsheet();Require(Order()=="A02,A01,A04,A03,A05","整步撤销");
            RedoSpreadsheet();Require(SnapshotsEqual(before,CaptureTableSnapshot()),"整步重做");
            Choose(1,2); MoveRows(ActionRows(),1);
            Require(Order()=="A01,A04,A02,A03,A05" && SameFields(2,before[1]),"连续多选保持内部顺序");
            UndoSpreadsheet();
            DuplicateRows([1],1);
            Require(Order()=="A01,A06,A02,A03,A04,A05" && SameFields(1,before[1]),"上方插入继承参数与补零编号");
            UndoSpreadsheet(); DuplicateRows([1,3],4);
            Require(Order()=="A01,A02,A03,A04,A06,A07,A05" && SameFields(4,before[1]),"就地复制多行");
            UndoSpreadsheet();
            var data=BuildRowClipboard([1,3]);
            Require(data.GetText().Contains('\t') && data.GetText().Contains("A04"),"Excel/WPS 纯文本");
            InsertClipboardRows(data,0);
            Require(Order()=="A06,A07,A01,A02,A03,A04,A05" && SameFields(0,before[1]),"整行剪贴板粘贴");
            UndoSpreadsheet();
            SelectInserted(0,grid.Columns[4]); PasteCells("123\t124");
            Require(Equals(table.Rows[0]["高度"],"123") && Equals(table.Rows[0]["宽度"],"124"),"普通单元格粘贴仍覆盖单元格");
            UndoSpreadsheet();Require(SnapshotsEqual(before,CaptureTableSnapshot()),"普通粘贴撤销");
            table.Rows.Clear();InsertClipboardRows(data,0);
            Require(Order()=="A02,A04" && SameFields(0,before[1]),"空表粘贴保留空闲编号");
        }
        finally { RestoreTableSnapshot(original);InitializeUndoRedo(); }
    }
}
