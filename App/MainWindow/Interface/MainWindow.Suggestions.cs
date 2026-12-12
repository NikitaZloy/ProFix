using System.Windows;
using NetFix.Views;

namespace NetFix;

public partial class MainWindow
{
    private void SuggestImprovement_Click(object sender, RoutedEventArgs e)
    {
        var editor = new ImprovementEditor
        {
            MaxHeight = Math.Clamp(ActualHeight - 190, 200, 470)
        };
        ShowDialogCard("Предложить улучшение", "Опиши, что изменить, и при желании добавь скриншот.",
            "LucidePencil", DialogTone.Normal, "Готово", editor.SaveDraft, secondaryText: null,
            onDismiss: editor.SaveDraft, wideContent: editor, width: Math.Clamp(ActualWidth - 44, 310, 540));
    }
}
