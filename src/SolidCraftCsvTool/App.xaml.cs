using System.IO;
using Microsoft.Win32;
using System.Windows.Media;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace SolidCraftCsvTool;

internal enum AppearanceMode { Automatic, Dark, Light }

public partial class DesktopApp : Application
{
    // Microsoft documents ThemeMode as the Fluent theme entry point; .NET 10 still marks the API as evaluation.
#pragma warning disable WPF0001
    static AppearanceMode selectedAppearance=AppearanceMode.Automatic;
    internal static void SetAppearance(AppearanceMode mode)
    {
        selectedAppearance=mode;
        Current.ThemeMode=SystemParameters.HighContrast ? System.Windows.ThemeMode.System : mode switch
        {
            AppearanceMode.Dark=>System.Windows.ThemeMode.Dark,
            AppearanceMode.Light=>System.Windows.ThemeMode.Light,
            _=>System.Windows.ThemeMode.System
        };
        ApplySelectionPalette();
    }

    static void ApplySelectionPalette()
    {
        bool dark=selectedAppearance==AppearanceMode.Dark ||
            selectedAppearance==AppearanceMode.Automatic && SystemUsesDarkApps();
        SetBrush("DesktopBackgroundBrush", "#F3F3F3", "#111318", SystemColors.WindowBrush);
        SetBrush("DesktopSurfaceBrush", "#FFFFFF", "#1A1D23", SystemColors.WindowBrush);
        SetBrush("DesktopRowAlternateBrush", "#F8FAFC", "#20242B", SystemColors.WindowBrush);
        SetBrush("DesktopGridCheckMarkBrush", "#FFFFFF", "#111318", SystemColors.HighlightTextBrush);
        SetBrush("DesktopHeaderBrush", "#F8F8F8", "#1D2027", SystemColors.WindowBrush);
        SetBrush("DesktopTextBrush", "#202124", "#E5E7EB", SystemColors.WindowTextBrush);
        SetBrush("DesktopSecondaryBrush", "#565C66", "#ADB5C2", SystemColors.WindowTextBrush);
        SetBrush("DesktopBorderBrush", "#D8DCE1", "#343940", SystemColors.WindowTextBrush);
        SetBrush("DesktopDrawingBackground", "#FFFFFF", "#14171D", SystemColors.WindowBrush);
        SetBrush("DesktopDrawingInk", "#212733", "#E5E7EB", SystemColors.WindowTextBrush);
        SetBrush("DesktopDrawingDimensions", "#355579", "#9EC9FF", SystemColors.WindowTextBrush);
        SetBrush("GridSelectionBackgroundBrush", "#DDEBFA", "#394759", SystemColors.HighlightBrush);
        SetBrush("GridSelectionForegroundBrush", "#18283D", "#F4F7FC", SystemColors.HighlightTextBrush);
        SetBrush("GridSelectionBorderBrush", "#9CB7D4", "#62758B", SystemColors.HighlightTextBrush);
        SetBrush("GridCurrentCellBorderBrush", "#0067C0", "#8DD6FF", SystemColors.HighlightBrush);
        SetBrush("GridCellBorderBrush", "#D1D8E0", "#4B5159", SystemColors.WindowTextBrush);
        SetBrush("GridActionBackgroundBrush", "#FFFFFF", "#242830", SystemColors.ControlBrush);
        SetBrush("GridActionForegroundBrush", "#333333", "#E5E7EB", SystemColors.ControlTextBrush);
        SetBrush("TabSelectedBackgroundBrush", "#DDEBFA", "#394759", SystemColors.HighlightBrush);
        SetBrush("TabUnselectedForegroundBrush", "#343A40", "#D1D8E2", SystemColors.WindowTextBrush);
        SetBrush("TabSelectedBorderBrush", "#9CB7D4", "#62758B", SystemColors.HighlightTextBrush);
        SetBrush("TabIndicatorBrush", "#0078D4", "#58C8FF", SystemColors.HotTrackBrush);
        SetBrush("TabHoverBackgroundBrush", "#EEF5FC", "#2D3239", SystemColors.ControlBrush);

        void SetBrush(string key, string light, string night, Brush contrast) =>
            Current.Resources[key] = SystemParameters.HighContrast ? contrast :
                new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? night : light));
    }

    static bool SystemUsesDarkApps()
    {
        try
        {
            return Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme",1) is int value && value==0;
        }
        catch{return false;}
    }
#pragma warning restore WPF0001
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        // System theme changes update WPF automatically; keep custom selection brushes synchronized.
        SystemEvents.UserPreferenceChanged+=(_,_)=>Dispatcher.BeginInvoke(new Action(()=>
        {
            SetAppearance(selectedAppearance);
        }));
        if(e.Args.Length==4&&e.Args[0]=="--apply-update")
        {try{Shutdown(UpdateInstaller.Apply(e.Args));}catch(Exception ex){MessageBox.Show(ex.Message,"更新失败");Shutdown(1);}return;}
        if(e.Args.Length==3&&e.Args[0]=="--cleanup-update")UpdateInstaller.CleanupStage(e.Args);
        try
        {
            var settings=DesktopSettings.Load();SetAppearance(settings.Appearance);
            var window=new MainWindow(settings);MainWindow=window;
            DispatcherUnhandledException+=(_,args)=>
            {
                if(e.Args.Contains("--smoke-test")){File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"smoke-error.txt"),args.Exception.ToString());Shutdown(1);}
                else DesktopChrome.Notice(window, "操作失败", args.Exception.Message, warning: true);
                args.Handled=true;
            };
            if(e.Args.Contains("--smoke-test"))window.Loaded+=async(_,_)=>
            {
                try{await DesktopSmoke.Run(window,e.Args);Shutdown(0);}
                catch(Exception ex){File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"smoke-error.txt"),ex.ToString());Shutdown(1);}
            };
            window.Show();
        }
        catch(Exception ex)
        {
            if(e.Args.Contains("--smoke-test"))File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"smoke-error.txt"),ex.ToString());
            else MessageBox.Show(ex.Message,"启动失败");Shutdown(1);
        }
    }
}

internal sealed class DesktopSettings
{
    public string output {get;set;}=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"SolidCraft输出");
    public double windowWidth {get;set;}=1360;
    public double windowHeight {get;set;}=860;
    public bool combined {get;set;}=true;
    public bool taskCsv {get;set;}=true;
    public bool overwrite {get;set;}
    public bool openDxf {get;set;}
    public bool exportPdf {get;set;}
    public string themeMode {get;set;}="Automatic";
    public string? outputBase {get;set;}
    public bool topmost {get;set;}
    public string? dxfBase {get;set;}
    public string? stepBase {get;set;}
    public DrawingOptions drawing {get;set;}=new();
    [System.Text.Json.Serialization.JsonIgnore]
    public AppearanceMode Appearance=>Enum.TryParse<AppearanceMode>(themeMode,out var mode)&&Enum.IsDefined(mode)?mode:AppearanceMode.Automatic;
    static string SettingsPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SolidCraft","csv-tool","settings.json");
    public static DesktopSettings Load()
    {
        try{return File.Exists(SettingsPath)?JsonSerializer.Deserialize<DesktopSettings>(File.ReadAllText(SettingsPath))??new():new();}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){return new();}
    }
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        string stage=SettingsPath+".tmp";File.WriteAllText(stage,JsonSerializer.Serialize(this));File.Move(stage,SettingsPath,true);
    }
}
