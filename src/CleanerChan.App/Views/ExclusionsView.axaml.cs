using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using CleanerChan.App.ViewModels;
using CleanerChan.Core.Exclusions;

namespace CleanerChan.App.Views;

internal sealed partial class ExclusionsView : UserControl
{
    public ExclusionsView() => InitializeComponent();

    private async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ExclusionsViewModel exclusions || TopLevel.GetTopLevel(this) is not { } window)
        {
            return;
        }

        IReadOnlyList<IStorageItem> chosen = exclusions.Kind == ExclusionKind.Folder
            ? await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Ordner wählen" })
            : await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Datei wählen" });
        if (chosen.Count > 0 && chosen[0].TryGetLocalPath() is { } path)
        {
            exclusions.Input = path;
        }
    }
}
