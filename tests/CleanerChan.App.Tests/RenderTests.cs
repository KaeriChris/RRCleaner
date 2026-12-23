using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CleanerChan.App.ViewModels;
using CleanerChan.App.Views;
using CleanerChan.Core.Analysis;
using CleanerChan.Core.Browsers;
using CleanerChan.Core.Cleaning;
using CleanerChan.Core.Cookies;
using CleanerChan.Core.Exclusions;
using Xunit;

namespace CleanerChan.App.Tests;

/// <summary>Draws every page and saves it as a picture in the output folder, for a look at the design.</summary>
public class RenderTests
{
    [Fact]
    public Task All_pages_can_be_drawn() => TestApp.RunAsync(async () =>
    {
        var computer = new FakeComputer
        {
            Saved = [Exclusion.ForSite("sparkasse.de"), Exclusion.ForFile($@"{FakeComputer.Temp}\installer.log")],
        };
        computer.Running.Add(Browser.Firefox);
        computer.AddOtherBrowsers();
        computer.Problems["Kim"] = CookieProblem.NotShutDownCleanly;
        var main = new MainViewModel(computer);
        var window = new MainWindow { DataContext = main };
        window.Show();
        Draw(window, "selection", "Was soll weg?");

        await ViewModelTests.SelectSitesAsync(main, Browser.Brave, "amazon.de", "bahn.de");
        await main.Browsers.ShowAsync(ViewModelTests.Find(main, Browser.Brave));
        main.ShowBrowsers.Execute(null);
        await ViewModelTests.Find(main, Browser.Brave).LoadAsync();
        Draw(window, "browsers", "amazon.de");

        await main.Browsers.ShowAsync(ViewModelTests.Find(main, Browser.Firefox));
        Draw(window, "browser-running", "Firefox läuft noch.");

        await main.Browsers.ShowAsync(ViewModelTests.Find(main, Browser.Chrome));
        Draw(window, "cookie-problem", "Chrome wurde nicht richtig beendet. Starte den Browser einmal und schließe ihn wieder.");

        var preview = await ViewModelTests.PreviewAsync(main);
        preview.Groups[0].IsOpen = true;
        Draw(window, "preview", "Das bleibt stehen");

        main.Selection.IsRecycleBinSelected = true;
        preview = await ViewModelTests.PreviewAsync(main);
        preview.Groups.Single(group => group.Name == "Papierkorb").IsOpen = true;
        Draw(window, "recycle-bin", @"C:\Users\Kim\Desktop\Fotos alt");

        using var pause = new ManualResetEventSlim();
        computer.CleanerResults["user.temp"] = (items, _) =>
        {
            pause.Wait(TestContext.Current.CancellationToken);
            return new CleaningResult(212, 14, 612 << 20, [new SkippedItem(items[0].Location, SkipReason.InUse)], false);
        };
        preview.Delete.Execute(null);
        Draw(window, "cleaning", "Räume auf");
        pause.Set();
        while (!main.CanNavigate)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Draw(window, "result", "Übersprungen");

        main.ShowExclusions.Execute(null);
        Draw(window, "exclusions", "sparkasse.de");

        window.DataContext = new ElevatedViewModel();
        Draw(window, "elevated", "Bitte ohne Adminrechte starten");
        window.Close();
    });

    private static void Draw(MainWindow window, string name, string expectedText)
    {
        Dispatcher.UIThread.RunJobs();
        using var picture = window.CaptureRenderedFrame();
        Assert.NotNull(picture);
        var folder = Directory.CreateDirectory(Path.Join(AppContext.BaseDirectory, "screenshots"));
        picture.Save(Path.Join(folder.FullName, $"{name}.png"), PngBitmapEncoderOptions.Default);
        Assert.Contains(
            window.GetVisualDescendants().OfType<TextBlock>(),
            text => text.IsEffectivelyVisible && text.Text == expectedText);
    }
}
