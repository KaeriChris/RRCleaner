using CleanerChan.Core.Analysis;
using CleanerChan.Core.Browsers;

namespace CleanerChan.Core.Cookies;

/// <summary>The cookies of one browser profile, grouped by site.</summary>
/// <param name="Sites">Sorted by name. Empty if there are no cookies or if <paramref name="Problem"/> is set.</param>
/// <param name="Version">
/// Lets a later deletion check that the database is still the same. Null if there is no database or if
/// <paramref name="Problem"/> is set.
/// </param>
/// <param name="Problem">Why the cookies could not be read, or null if they were.</param>
public sealed record ProfileCookies(
    BrowserProfile Profile,
    IReadOnlyList<CookieSite> Sites,
    ItemVersion? Version = null,
    CookieProblem? Problem = null);

/// <summary>All cookies that belong to one site, such as those of "www.amazon.de" and ".amazon.de".</summary>
/// <param name="Name">
/// The main domain, such as "amazon.de". Hosts without one, such as IP addresses, form a group of their own under
/// their own name. The name is empty for cookies without a host. International names are in their ASCII form ("xn--").
/// </param>
/// <param name="Hosts">Exactly the hosts that a deletion of this site may affect.</param>
public sealed record CookieSite(string Name, IReadOnlyList<CookieHost> Hosts)
{
    public int CookieCount => Hosts.Sum(host => host.CookieCount);
}

/// <param name="Host">As stored by the browser. A leading dot means that the cookies apply to subdomains too.</param>
public sealed record CookieHost(string Host, int CookieCount);

public enum CookieProblem
{
    /// <summary>The browser is running, or the database changed while it was read.</summary>
    InUse,

    /// <summary>
    /// The browser did not shut down properly and has to finish its last changes first.
    /// Starting and closing it once should help.
    /// </summary>
    NotShutDownCleanly,

    /// <summary>The database or a folder above it is a junction or link. It is never followed.</summary>
    Redirected,

    /// <summary>The database is damaged, locked or has an unknown structure.</summary>
    Unreadable,
}
