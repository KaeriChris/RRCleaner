using CleanerChan.Core.Analysis;
using CleanerChan.Core.Browsers;
using CleanerChan.Core.Cleaning;
using CleanerChan.Core.Cookies;
using CleanerChan.Core.Exclusions;

namespace CleanerChan.App.Services;

/// <summary>Everything the interface needs from the computer. Tests replace it.</summary>
internal interface IComputer
{
    IReadOnlyList<BrowserProfile> FindProfiles(Browser browser);

    bool IsRunning(Browser browser);

    /// <summary>Blocks the calling thread.</summary>
    IReadOnlyList<ProfileCookies> ReadCookies(Browser browser);

    IReadOnlyList<IAnalyzer> GetAnalyzers();

    IReadOnlyList<ICleaner> GetCleaners();

    /// <exception cref="IOException">The exclusions exist but cannot be read.</exception>
    IReadOnlyList<Exclusion> LoadExclusions();

    /// <exception cref="IOException">The exclusions cannot be saved.</exception>
    void SaveExclusions(IEnumerable<Exclusion> exclusions);
}
