using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NetFix.Services;
using Clipboard = System.Windows.Clipboard;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using UserControl = System.Windows.Controls.UserControl;

namespace NetFix.Views;

public partial class ImprovementEditor : UserControl
{
    private const int PreviewEdge = 2000;
    private const long MaxImagePixels = 32_000_000;
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private bool _restoring = true;
    private bool _dirty;
    private byte[]? _screenshot;

    public ImprovementEditor()
    {
        InitializeComponent();
        _saveTimer.Tick += (_, _) => SaveDraft();
        Unloaded += (_, _) => SaveDraft();
        Loaded += (_, _) => IdeaTitle.Focus();
        OpenIssueButton.Visibility = UpdateService.NewIssueUrl is null ? Visibility.Collapsed : Visibility.Visible;

        RunEditorAction(() =>
        {
            var draft = ImprovementDraft.Load();
            IdeaTitle.Text = draft.Title;
            IdeaDescription.Text = draft.Description;
            if (draft.Screenshot is { } screenshot)
            {
                using var stream = new MemoryStream(screenshot);
                var image = ReadBitmap(stream);
                _screenshot = screenshot;
                ScreenshotPreview.Source = image;
            }
        }, "Не удалось открыть сохранённый черновик.");

        _restoring = false;
        UpdateButtons();
    }

    internal void SaveDraft()
    {
        _saveTimer.Stop();
        if (!_dirty) return;
        RunEditorAction(() =>
        {
            CurrentDraft().Save();
            _dirty = false;
        }, "Не удалось сохранить черновик.");
    }

    private ImprovementDraft CurrentDraft() => new(IdeaTitle.Text, IdeaDescription.Text, _screenshot);

    private void FieldsChanged(object sender, TextChangedEventArgs e)
    {
        if (!_restoring) MarkChanged();
    }

    private void MarkChanged()
    {
        _dirty = true;
        _saveTimer.Stop();
        _saveTimer.Start();
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        CopyIdeaButton.IsEnabled = ExportIdeaButton.IsEnabled = CurrentDraft().HasText;
        var imageState = _screenshot is null ? Visibility.Collapsed : Visibility.Visible;
        ScreenshotPreview.Visibility = CopyScreenshotButton.Visibility = RemoveScreenshotButton.Visibility = imageState;
    }

    private void Voice_Click(object sender, RoutedEventArgs e)
    {
        VoiceHint.Visibility = Visibility.Visible;
        IdeaDescription.Focus();
        Keyboard.Focus(IdeaDescription);
        IdeaDescription.CaretIndex = IdeaDescription.Text.Length;
    }

    private void ChooseScreenshot_Click(object sender, RoutedEventArgs e)
    {
        RunEditorAction(() =>
        {
            var dialog = new OpenFileDialog
            {
                Title = "Выбрать скриншот",
                Filter = "Изображения (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp",
                CheckFileExists = true
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            using var stream = File.OpenRead(dialog.FileName);
            if (stream.Length is 0 or > ImprovementDraft.ScreenshotLimit)
                throw new InvalidDataException("Выберите изображение размером до 12 МБ.");
            AttachScreenshot(ReadBitmap(stream));
        }, "Не удалось открыть скриншот.");
    }

    private void PasteScreenshot_Click(object sender, RoutedEventArgs e)
    {
        RunEditorAction(() =>
        {
            if (Clipboard.GetImage() is { } image)
                AttachScreenshot(image);
            else
                EditorStatus.Text = "В буфере обмена сейчас нет изображения.";
        }, "Не удалось вставить изображение.");
    }

    private static BitmapFrame ReadBitmap(Stream stream)
    {
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        var frame = decoder.Frames[0];
        CheckDimensions(frame);
        stream.Position = 0;
        return BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    }

    private static void CheckDimensions(BitmapSource image)
    {
        if ((long)image.PixelWidth * image.PixelHeight > MaxImagePixels)
            throw new InvalidDataException("Скриншот слишком большой. Попробуй уменьшить его размер.");
    }

    private void AttachScreenshot(BitmapSource image)
    {
        CheckDimensions(image);
        var scale = Math.Min(1, (double)PreviewEdge / Math.Max(image.PixelWidth, image.PixelHeight));
        BitmapSource preview = scale < 1 ? new TransformedBitmap(image, new ScaleTransform(scale, scale)) : image;
        using var buffer = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(preview));
        encoder.Save(buffer);
        if (buffer.Length > ImprovementDraft.ScreenshotLimit)
            throw new InvalidDataException("Скриншот слишком большой.");
        _screenshot = buffer.ToArray();
        ScreenshotPreview.Source = preview;
        MarkChanged();
        EditorStatus.Text = "Скриншот прикреплён.";
    }

    private void RemoveScreenshot_Click(object sender, RoutedEventArgs e)
    {
        _screenshot = null;
        ScreenshotPreview.Source = null;
        EditorStatus.Text = "Скриншот убран.";
        MarkChanged();
    }

    private void CopyScreenshot_Click(object sender, RoutedEventArgs e)
    {
        RunEditorAction(() =>
        {
            if (ScreenshotPreview.Source is not BitmapSource image) return;
            Clipboard.SetImage(image);
            EditorStatus.Text = "Скриншот скопирован. Его можно вставить в GitHub через Ctrl + V.";
        }, "Не удалось скопировать скриншот.");
    }

    private void CopyIdea_Click(object sender, RoutedEventArgs e)
    {
        RunEditorAction(() =>
        {
            Clipboard.SetText(CurrentDraft().ToMarkdown(embedScreenshot: false));
            EditorStatus.Text = "Текст предложения скопирован.";
        }, "Не удалось скопировать предложение.");
    }

    private void ExportIdea_Click(object sender, RoutedEventArgs e)
    {
        RunEditorAction(() =>
        {
            var dialog = new SaveFileDialog
            {
                Title = "Сохранить предложение",
                Filter = "ZIP-архив (*.zip)|*.zip",
                FileName = $"ProFix-предложение-{DateTime.Now:yyyyMMdd}.zip",
                AddExtension = true
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            CurrentDraft().Export(dialog.FileName);
            EditorStatus.Text = "Предложение сохранено в ZIP.";
        }, "Не удалось сохранить ZIP.");
    }

    private void OpenIssue_Click(object sender, RoutedEventArgs e)
    {
        RunEditorAction(() =>
        {
            if (UpdateService.NewIssueUrl is { } url) UserLauncher.Open(url);
        }, "Не удалось открыть GitHub.");
    }

    private void RunEditorAction(Action action, string error)
    {
        try { action(); }
        catch (Exception ex)
        {
            EditorStatus.Text = ex is InvalidDataException ? ex.Message : error;
            ServiceDebugLog.Write("feedback", $"{error} {ex.Message}");
        }
    }
}
