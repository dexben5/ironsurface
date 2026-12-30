using System.Windows;
using IronSurface.App.ViewModels;
using IronSurface.App.Views;
using IronSurface.Data;

namespace IronSurface.App;

public partial class App : Application
{
    private MainViewModel? _mainViewModel;

    public static void ApplyTheme(bool isDarkMode)
    {
        if (Current == null) return;
        var merged = Current.Resources.MergedDictionaries;
        var uri = new Uri(isDarkMode ? "Themes/ColorsDark.xaml" : "Themes/ColorsLight.xaml", UriKind.Relative);
        var nextPalette = new ResourceDictionary { Source = uri };

        if (merged.Count > 0)
            merged[0] = nextPalette;
        else
            merged.Insert(0, nextPalette);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var db = new GymDatabase();
        db.Initialize();
        var repo = new ExerciseRepository(db);

        _mainViewModel = new MainViewModel(db, repo);
        ApplyTheme(_mainViewModel.IsDarkMode);

        var window = new MainWindow(_mainViewModel);
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mainViewModel?.SaveSettings();
        base.OnExit(e);
    }
}
