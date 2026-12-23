using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cleaning;

namespace RRCleaner.Core.Helper;

/// <summary>
/// A running helper with administrator rights. It must be disposed, which ends it.
/// It works on one thing at a time.
/// </summary>
public interface ISystemHelper : IDisposable
{
    /// <summary>One for each of <see cref="SystemTargets.All"/>.</summary>
    IReadOnlyList<IAnalyzer> Analyzers { get; }

    /// <summary>
    /// One for each of <see cref="SystemTargets.All"/>. The helper takes no paths. So a cleaner deletes everything that the
    /// last analysis has found, or nothing at all if an exclusion covers any of it. After a cancellation, the helper ends.
    /// </summary>
    IReadOnlyList<ICleaner> Cleaners { get; }

    /// <summary>Completes when the helper has ended, for example after 15 minutes without a command.</summary>
    Task Ended { get; }
}
