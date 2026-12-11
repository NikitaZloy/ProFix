using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace ProFix.Setup;

public partial class SetupWindow : Window
{
    private bool _busy;
    private string? _installedPath;

    public SetupWindow()
    {
        InitializeComponent();
        Destination.Text = InstallerEngine.DefaultDestination;
        VersionLabel.Text = "v" + typeof(SetupWindow).Assembly.GetName().Version!.ToString(3);
    }

    internal void FreezeBackground() => Winter.MotionEnabled = false;

    private void DragWindow(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed) DragMove();
    }

    private void ChooseDestination(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog
        {
            Title = "Выберите папку для установки ProFix",
            InitialDirectory = Directory.Exists(Destination.Text) ? Destination.Text : null
        };
        if (picker.ShowDialog(this) == true) Destination.Text = picker.FolderName;
    }

    private async void InstallClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_installedPath is not null)
        {
            try
            {
                Process.Start(new ProcessStartInfo(Path.Combine(_installedPath, "ProFix.exe"))
                {
                    WorkingDirectory = _installedPath,
                    UseShellExecute = true
                })?.Dispose();
                Close();
            }
            catch (Win32Exception ex) { Status.Text = $"Не удалось открыть ProFix. {ex.Message}"; }
            return;
        }

        var request = new InstallRequest(Destination.Text.Trim(),
            DesktopShortcut.IsChecked == true, StartShortcut.IsChecked == true);
        _busy = true;
        Options.IsEnabled = false;
        InstallButton.IsEnabled = false;
        CloseButton.IsEnabled = false;
        Progress.Value = 0;
        Options.Visibility = Visibility.Collapsed;
        Headline.Text = "Установка ProFix";
        InstallButton.Content = "Установка…";
        Progress.Visibility = Visibility.Visible;
        var progress = new Progress<InstallProgress>(item =>
        {
            Progress.Value = item.Percentage;
            Status.Text = item.Message;
        });

        try
        {
            string warnings = await Task.Run(() => InstallerEngine.Install(request, progress));
            _installedPath = Path.GetFullPath(request.Destination);
            Headline.Text = "ProFix установлен";
            Intro.Text = "Файлы сохранены в папке";
            InstalledFolder.Text = _installedPath;
            InstalledFolder.Visibility = Visibility.Visible;
            Options.Visibility = Visibility.Collapsed;
            InstallButton.Content = "Открыть ProFix";
            Status.Text = warnings.Length == 0 ? "Готово. Для управления службами Windows может запросить права администратора." : warnings;
        }
        catch (Exception ex)
        {
            Progress.Visibility = Visibility.Collapsed;
            Headline.Text = "Готов к установке";
            InstallButton.Content = "Установить";
            Options.Visibility = Visibility.Visible;
            Status.Text = ex.Message;
        }
        finally
        {
            _busy = false;
            Options.IsEnabled = true;
            CloseButton.IsEnabled = true;
            InstallButton.IsEnabled = true;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = _busy;
        base.OnClosing(e);
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
