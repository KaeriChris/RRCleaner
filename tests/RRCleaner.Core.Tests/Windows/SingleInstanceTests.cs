using RRCleaner.Core.Windows;
using Xunit;

namespace RRCleaner.Core.Tests.Windows;

public class SingleInstanceTests
{
    [Fact]
    public void Only_one_can_run_at_a_time()
    {
        var name = $"RRCleaner.Tests.{Guid.NewGuid():N}";
        using (var first = SingleInstance.TryStart(name))
        {
            Assert.NotNull(first);
            Assert.Null(SingleInstance.TryStart(name));
            using var other = SingleInstance.TryStart(name + "2");
            Assert.NotNull(other);
        }

        using var next = SingleInstance.TryStart(name);
        Assert.NotNull(next);
    }
}
