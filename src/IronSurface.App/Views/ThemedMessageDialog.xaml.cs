using System.Windows;
using System.Windows.Media;

namespace IronSurface.App.Views;

public enum DialogTone
{
    Info,
    Warning,
    Error
}

public partial class ThemedMessageDialog : Window
{
    private ThemedMessageDialog(
        Window? owner,
        string title,
        string message,
        DialogTone tone,
        string primaryText,
        string? secondaryText,
        bool destructivePrimary)
    {
        InitializeComponent();
        Owner = owner;
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;

        PrimaryBtn.Content = primaryText;
        if (!string.IsNullOrEmpty(secondaryText))
        {
            SecondaryBtn.Content = secondaryText;
            SecondaryBtn.Visibility = Visibility.Visible;
        }

        if (destructivePrimary)
        {
            PrimaryBtn.Background = new SolidColorBrush(Color.FromRgb(196, 43, 28));
            PrimaryBtn.BorderBrush = new SolidColorBrush(Color.FromRgb(165, 36, 24));
            PrimaryBtn.Foreground = Brushes.White;
        }

        switch (tone)
        {
            case DialogTone.Warning:
                IconBadge.Background = new SolidColorBrush(Color.FromArgb(36, 217, 119, 6));
                IconGlyph.Text = "!";
                IconGlyph.Foreground = new SolidColorBrush(Color.FromRgb(217, 119, 6));
                break;
            case DialogTone.Error:
                IconBadge.Background = new SolidColorBrush(Color.FromArgb(36, 196, 43, 28));
                IconGlyph.Text = "!";
                IconGlyph.Foreground = new SolidColorBrush(Color.FromRgb(220, 68, 55));
                break;
            default:
                IconBadge.Background = (Brush)FindResource("AccentSoft");
                IconGlyph.Text = "i";
                IconGlyph.Foreground = (Brush)FindResource("Accent");
                break;
        }
    }

    public static void ShowInfo(Window? owner, string message, string title = "IronSurface")
    {
        new ThemedMessageDialog(owner, title, message, DialogTone.Info, "OK", null, destructivePrimary: false)
            .ShowDialog();
    }

    public static void ShowError(Window? owner, string message, string title = "Error")
    {
        new ThemedMessageDialog(owner, title, message, DialogTone.Error, "OK", null, destructivePrimary: false)
            .ShowDialog();
    }

    public static bool Confirm(
        Window? owner,
        string message,
        string title = "Confirm",
        string confirmText = "Delete",
        bool destructive = true)
    {
        var dlg = new ThemedMessageDialog(
            owner,
            title,
            message,
            DialogTone.Warning,
            confirmText,
            "Cancel",
            destructivePrimary: destructive);
        return dlg.ShowDialog() == true;
    }

    private void OnPrimaryClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
