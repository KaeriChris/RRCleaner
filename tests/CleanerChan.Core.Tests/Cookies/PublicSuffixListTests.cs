using CleanerChan.Core.Cookies;
using Xunit;

namespace CleanerChan.Core.Tests.Cookies;

public class PublicSuffixListTests
{
    [Theory]
    [InlineData("amazon.de", "amazon.de")]
    [InlineData(".amazon.de", "amazon.de")]
    [InlineData("www.Amazon.de", "amazon.de")]
    [InlineData("notamazon.de", "notamazon.de")]
    [InlineData("amazon.de.example.com", "example.com")]
    [InlineData("www.amazon.co.uk", "amazon.co.uk")]
    [InlineData("a.alice.github.io", "alice.github.io")]
    [InlineData("a.b.example.unlisted", "example.unlisted")]
    public void Finds_the_main_domain(string host, string site)
    {
        Assert.Equal(site, PublicSuffixList.Default.GetSite(host));
    }

    // Taken from the tests that come with the list.
    [Theory]
    [InlineData("a.b.c.mm", "b.c.mm")]
    [InlineData("a.b.c.kobe.jp", "b.c.kobe.jp")]
    [InlineData("www.city.kobe.jp", "city.kobe.jp")]
    [InlineData("a.b.test.ck", "b.test.ck")]
    [InlineData("www.www.ck", "www.ck")]
    [InlineData("www.test.k12.ak.us", "test.k12.ak.us")]
    [InlineData("www.xn--85x722f.xn--55qx5d.cn", "xn--85x722f.xn--55qx5d.cn")]
    [InlineData("www.xn--85x722f.xn--fiqs8s", "xn--85x722f.xn--fiqs8s")]
    public void Follows_wildcards_exceptions_and_international_names(string host, string site)
    {
        Assert.Equal(site, PublicSuffixList.Default.GetSite(host));
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("192.168.178.1")]
    [InlineData("[::1]")]
    [InlineData("::1")]
    [InlineData("co.uk")]
    [InlineData("github.io")]
    [InlineData("amazon.de.")]
    [InlineData("a..de")]
    [InlineData("")]
    public void Keeps_hosts_without_a_main_domain(string host)
    {
        Assert.Equal(host, PublicSuffixList.Default.GetSite(host));
    }
}
