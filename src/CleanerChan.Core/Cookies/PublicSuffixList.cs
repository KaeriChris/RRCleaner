using System.Globalization;
using System.Net;

namespace CleanerChan.Core.Cookies;

/// <summary>
/// Finds the site that a host belongs to, using the list from https://publicsuffix.org. It names all endings under
/// which different owners can register domains, such as "de", "co.uk" and "github.io".
/// </summary>
internal sealed class PublicSuffixList
{
    private static readonly Lazy<PublicSuffixList> LazyDefault = new(Load);

    private readonly HashSet<string> _rules = new(StringComparer.Ordinal);

    public PublicSuffixList(TextReader reader)
    {
        // The list has international names in Unicode, browsers store them in ASCII.
        var idn = new IdnMapping();
        while (reader.ReadLine() is { } line)
        {
            var rule = line.Trim();
            if (rule.Length > 0 && !rule.StartsWith("//", StringComparison.Ordinal))
            {
                // "*." and "!" are not part of the name.
                var prefix = rule[0] == '!' ? "!" : rule.StartsWith("*.", StringComparison.Ordinal) ? "*." : "";
                _rules.Add(prefix + idn.GetAscii(rule[prefix.Length..]).ToLowerInvariant());
            }
        }
    }

    public static PublicSuffixList Default => LazyDefault.Value;

    /// <summary>
    /// Returns the main domain of a host, such as "amazon.de" for ".www.amazon.de". A host that has none is returned
    /// without its leading dot: an IP address, "localhost" or a public suffix itself.
    /// </summary>
    public string GetSite(string host)
    {
        var name = (host.StartsWith('.') ? host[1..] : host).ToLowerInvariant();
        var labels = name.Split('.');
        if (labels.Contains("") || IPAddress.TryParse(name, out _))
        {
            return name;
        }

        var suffixLength = GetSuffixLength(labels);
        return suffixLength < labels.Length ? Join(labels.Length - suffixLength - 1) : name;

        string Join(int start) => string.Join('.', labels[start..]);
    }

    // From the longest candidate to the shortest, because the longest matching rule wins.
    private int GetSuffixLength(string[] labels)
    {
        for (var start = 0; start < labels.Length; start++)
        {
            var candidate = string.Join('.', labels[start..]);
            if (_rules.Contains("!" + candidate))
            {
                // An exception to a "*." rule: the suffix is one label shorter.
                return labels.Length - start - 1;
            }

            if (_rules.Contains(candidate)
                || (start + 1 < labels.Length && _rules.Contains("*." + string.Join('.', labels[(start + 1)..]))))
            {
                return labels.Length - start;
            }
        }

        // Unknown endings count as one label.
        return 1;
    }

    private static PublicSuffixList Load()
    {
        using var stream = typeof(PublicSuffixList).Assembly.GetManifestResourceStream("public_suffix_list.dat")!;
        using var reader = new StreamReader(stream);
        return new PublicSuffixList(reader);
    }
}
