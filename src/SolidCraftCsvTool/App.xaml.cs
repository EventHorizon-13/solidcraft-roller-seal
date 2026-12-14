using System.IO;
using Microsoft.Win32;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace SolidCraftCsvTool;

internal enum AppearanceMode { Automatic, Dark, Light }

public partial class DesktopApp : Application
{
    // Microsoft documents ThemeMode as the Fluent theme entry point; .NET 10 still marks the API as evaluation.
#pragma warning disable WPF0001
    static AppearanceMode selectedAppearance;
    static string selectedTheme = ThemePalette.Default;
    static ResourceDictionary? palette;

    internal static void SetAppearance(AppearanceMode mode) => SetAppearance(mode, selectedTheme);

    internal static void SetAppearance(AppearanceMode mode, string theme)
    {
        selectedAppearance = mode;
        selectedTheme = ThemePalette.Resolve(theme).Id;
        bool highContrast = SystemParameters.HighContrast;
        Current.ThemeMode = highContrast ? System.Windows.ThemeMode.System : mode switch
        {
            AppearanceMode.Dark => System.Windows.ThemeMode.Dark,
            AppearanceMode.Light => System.Windows.ThemeMode.Light,
            _ => System.Windows.ThemeMode.System
        };
        bool dark = mode == AppearanceMode.Dark || mode == AppearanceMode.Automatic && SystemUsesDarkApps();
        var next = ThemeResources.Create(selectedTheme, dark, highContrast);
        var dictionaries = Current.Resources.MergedDictionaries;
        int index = palette == null ? -1 : dictionaries.IndexOf(palette);
        if (index < 0) dictionaries.Add(next);
        else dictionaries[index] = next;
        palette = next;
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
        // System theme changes update WPF automatically; keep the selected palette synchronized.
        SystemEvents.UserPreferenceChanged+=(_,_)=>Dispatcher.BeginInvoke(new Action(()=>
        {
            SetAppearance(selectedAppearance);
        }));
        if(e.Args.Length==4&&e.Args[0]=="--apply-update")
        {try{Shutdown(UpdateInstaller.Apply(e.Args));}catch(Exception ex){MessageBox.Show(ex.Message,"更新失败");Shutdown(1);}return;}
        if(e.Args.Length==3&&e.Args[0]=="--cleanup-update")UpdateInstaller.CleanupStage(e.Args);
        try
        {
            var settings=DesktopSettings.Load();SetAppearance(settings.Appearance, settings.theme);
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
    // Files saved before themes were introduced did not have this key; keep their original Fluent look.
    public string theme {get;set;} = ThemePalette.Classic;
    public string? outputBase {get;set;}
    public bool topmost {get;set;}
    public string? dxfBase {get;set;}
    public string? stepBase {get;set;}
    public DrawingOptions drawing {get;set;}=new();
    [System.Text.Json.Serialization.JsonIgnore]
    public AppearanceMode Appearance=>Enum.TryParse<AppearanceMode>(themeMode,out var mode)&&Enum.IsDefined(mode)?mode:AppearanceMode.Automatic;
    static string SettingsPath => Environment.GetCommandLineArgs().Contains("--smoke-test")
        ? Path.Combine(AppContext.BaseDirectory, "smoke-settings.json")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SolidCraft","csv-tool","settings.json");
    public static DesktopSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath) && JsonSerializer.Deserialize<DesktopSettings>(File.ReadAllText(SettingsPath)) is { } settings)
            {
                settings.theme = ThemePalette.Resolve(settings.theme).Id;
                return settings;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new() { theme = ThemePalette.Default };
    }
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        string stage=SettingsPath+".tmp";File.WriteAllText(stage,JsonSerializer.Serialize(this));File.Move(stage,SettingsPath,true);
    }
}
