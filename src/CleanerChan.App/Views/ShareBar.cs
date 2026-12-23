using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CleanerChan.App.ViewModels;

namespace CleanerChan.App.Views;

/// <summary>Draws the sizes of the groups as parts of one bar.</summary>
internal sealed class ShareBar : Control
{
    public static readonly StyledProperty<IReadOnlyList<Share>?> SharesProperty =
        AvaloniaProperty.Register<ShareBar, IReadOnlyList<Share>?>(nameof(Shares));

    private const double Gap = 2;
    private const double MinimumWidth = 3;

    static ShareBar() => AffectsRender<ShareBar>(SharesProperty);

    public IReadOnlyList<Share>? Shares
    {
        get => GetValue(SharesProperty);
        set => SetValue(SharesProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Shares is not { Count: > 0 } shares)
        {
            return;
        }

        double total = shares.Sum(share => share.Size);
        var free = Math.Max(0, Bounds.Width - (Gap * (shares.Count - 1)) - (MinimumWidth * shares.Count));
        double x = 0;
        foreach (var share in shares)
        {
            var width = MinimumWidth + (free * share.Size / total);
            context.FillRectangle(share.Brush, new Rect(x, 0, width, Bounds.Height));
            x += width + Gap;
        }
    }
}
