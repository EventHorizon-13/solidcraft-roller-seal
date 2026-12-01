using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace SolidCraftCsvTool;

// RefracDraft Standard OperationProgress: 0..1000, PDF 450..950, no cancellation button.
internal sealed class OperationProgressWindow : Window
{
    readonly TextBlock label = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0,0,0,8) };
    readonly TextBlock percent = new() { Text = "0%", HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, FontSize = 12 };
    readonly ProgressBar bar = new() { Minimum = 0, Maximum = 1000, Height = 19 };
    readonly int total;
    readonly bool tracksPdf;
    bool allowClose;
    internal double ProgressValue => bar.Value;

    public OperationProgressWindow(Window owner, string message, int steps, bool tracksPdf)
    {
        Owner = owner;
        Title = "正在处理";
        Width = 352; MinWidth = 320;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        DesktopChrome.Apply(this);
        this.total = Math.Max(1, steps);
        this.tracksPdf = tracksPdf;
        label.Text = message;
        AutomationProperties.SetName(bar, "任务进度");
        bar.SetResourceReference(Control.ForegroundProperty,"GridSelectionBackgroundBrush");
        bar.SetResourceReference(Control.BackgroundProperty,"DesktopRowAlternateBrush");
        percent.SetResourceReference(TextBlock.ForegroundProperty,"DesktopTextBrush");
        var panel = new StackPanel { Margin = new(16,12,16,12) };
        panel.Children.Add(label);
        var overlay = new Grid();
        overlay.Children.Add(bar);
        overlay.Children.Add(percent);
        panel.Children.Add(overlay);
        Content = panel;
    }

    internal void Report(ExportProgress progress)
    {
        if (allowClose) return;
        label.Text = progress.Message;
        int value;
        if (tracksPdf && progress.PdfDone is int done && progress.PdfTotal is int count && count > 0)
            value = 450 + 500 * Math.Clamp(done,0,count) / count;
        else
            value = (tracksPdf ? 450 : 990) * Math.Clamp(progress.Completed,0,total) / total;
        UpdateValue(Math.Max(bar.Value,value));
    }

    void UpdateValue(double value)
    {
        bar.Value = Math.Clamp(value,0,1000);
        percent.Text = $"{bar.Value / 10:0.#}%";
    }

    internal void Finish(string message)
    {
        label.Text = message;
        UpdateValue(1000);
    }

    internal void Dismiss()
    {
        allowClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!allowClose) e.Cancel = true;
        base.OnClosing(e);
    }
}
