using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace CleanerChan.App.Views;

/// <summary>The bar at the bottom of a page that leads to the preview.</summary>
internal sealed partial class StartBar : UserControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<StartBar, string?>(nameof(Title));

    public static readonly StyledProperty<string?> HintProperty =
        AvaloniaProperty.Register<StartBar, string?>(nameof(Hint));

    public static readonly StyledProperty<ICommand?> BackProperty =
        AvaloniaProperty.Register<StartBar, ICommand?>(nameof(Back));

    public StartBar() => InitializeComponent();

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Hint
    {
        get => GetValue(HintProperty);
        set => SetValue(HintProperty, value);
    }

    /// <summary>Without a command there is no button for it.</summary>
    public ICommand? Back
    {
        get => GetValue(BackProperty);
        set => SetValue(BackProperty, value);
    }
}
