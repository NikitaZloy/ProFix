using System.Windows;
using NetFix.Services;

namespace NetFix;

public partial class MainWindow
{
    private async void SpotifyCheck_Click(object sender, RoutedEventArgs e)
    {
        SpotifyCheckButton.IsEnabled = false;
        SpotifyStatus.Text = "Проверяю плеер, вход и CDN аудио…";
        try
        {
            var results = await DashboardProbe.CheckSpotifyAsync();
            SpotifyStatus.Text = string.Join("\n", results);
            AppendLog($"Spotify: {string.Join(" | ", results)}", "info");
        }
        catch (Exception ex)
        {
            SpotifyStatus.Text = "Ошибка проверки Spotify. Подробности в журнале.";
            AppendLog($"Spotify: {ex.Message}", "warn");
        }
        finally
        {
            SpotifyCheckButton.IsEnabled = true;
        }
    }
}
