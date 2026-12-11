using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ProFix.Setup;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--verify-payload", var output])
        {
            try
            {
                File.WriteAllText(output, InstallerEngine.VerifyPayload());
                Shutdown();
            }
            catch (Exception ex)
            {
                File.WriteAllText(output, ex.ToString());
                Shutdown(1);
            }
            return;
        }

        var window = new SetupWindow();
        if (e.Args is ["--snapshot", var destination])
        {
            var surface = window.Surface;
            window.FreezeBackground();
            var size = new Size(window.Width, window.Height);
            surface.Measure(size);
            surface.Arrange(new Rect(size));
            surface.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)size.Width * 2, (int)size.Height * 2, 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(surface);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(destination);
            encoder.Save(stream);
            Shutdown();
            return;
        }

        ShutdownMode = ShutdownMode.OnMainWindowClose;
        MainWindow = window;
        window.Show();
    }
}
