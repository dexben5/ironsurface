using System.Windows;
using IronSurface.App.ViewModels;
using IronSurface.App.Views;
using IronSurface.Data;

namespace IronSurface.App;

public partial class App : Application
{
    private MainViewModel? _mainViewModel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var db = new GymDatabase();
        db.Initialize();
        var repo = new ExerciseRepository(db);

        _mainViewModel = new MainViewModel(db, repo);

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
