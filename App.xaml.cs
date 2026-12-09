using System.Windows;
using AlphaCheck.Core;

namespace AlphaCheck;

public partial class App : Application
{
    public bool IsLightTheme { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Any(a => a.Equals("--self-test", StringComparison.OrdinalIgnoreCase)))
        {
            string root = e.Args.SkipWhile(a => !a.Equals("--root", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault()
                          ?? AppContext.BaseDirectory;
            int code = SelfTest.RunAll(root);
            Shutdown(code);
            return;
        }

        base.OnStartup(e);
        var win = new MainWindow();
        MainWindow = win;
        win.Show();
    }

    public void SetTheme(bool light)
    {
        IsLightTheme = light;
        var dict = new ResourceDictionary
        {
            Source = new Uri(light ? "Themes/LightTheme.xaml" : "Themes/DarkTheme.xaml", UriKind.Relative),
        };
        Resources.MergedDictionaries.Clear();
        Resources.MergedDictionaries.Add(dict);
    }
}
