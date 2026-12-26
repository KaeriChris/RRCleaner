using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using RRCleaner.App.ViewModels;
using RRCleaner.Core.Backups;

namespace RRCleaner.App.Views;

internal sealed partial class BackupsView : UserControl
{
    public BackupsView() => InitializeComponent();

    private async void OnSave(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BackupsViewModel backups && TopLevel.GetTopLevel(this) is { } window)
        {
            var chosen = await window.StorageProvider.OpenFolderPickerAsync(
                new FolderPickerOpenOptions { Title = "Ordner für die Sicherung wählen" });
            if (chosen.Count > 0 && chosen[0].TryGetLocalPath() is { } path)
            {
                await backups.SaveAsync(path);
            }
        }
    }

    private async void OnOpen(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BackupsViewModel backups && TopLevel.GetTopLevel(this) is { } window)
        {
            var chosen = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Sicherung wählen",
                FileTypeFilter = [new FilePickerFileType("RRCleaner-Sicherung") { Patterns = ["*" + BrowserBackups.FileEnding] }],
            });
            if (chosen.Count > 0 && chosen[0].TryGetLocalPath() is { } path)
            {
                await backups.OpenAsync(path);
            }
        }
    }
}
