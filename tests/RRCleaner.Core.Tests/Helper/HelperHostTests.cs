using System.IO.Pipes;
using RRCleaner.Core.Helper;
using RRCleaner.Core.Windows;
using Xunit;

namespace RRCleaner.Core.Tests.Helper;

public class HelperHostTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // C6
    [Fact]
    public async Task Connects_to_the_interface_without_lending_it_any_rights()
    {
        await using var pipe = SystemHelper.CreatePipe(Environment.ProcessId);
        var waiting = pipe.WaitForConnectionAsync(Token);

        await using var connection = await HelperHost.ConnectAsync(Environment.ProcessId, Token);
        await waiting;

        Assert.NotNull(connection);
        Assert.Equal(Environment.ProcessId, PipeProcess.FindClient(pipe.SafePipeHandle));

        // Windows only allows to act as the other side after something was read from it.
        var writing = connection.WriteAsync(new byte[1], Token);
        await pipe.ReadExactlyAsync(new byte[1], Token);
        await writing;

        // Asked before, because .NET cannot load the DLL for this while it acts as the other side.
        var ownName = Environment.UserName;
        var name = "";
        try
        {
            pipe.RunAsClient(() => name = Environment.UserName);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Windows may refuse it altogether.
        }

        Assert.NotEqual(ownName, name);
    }

    // T36
    [Fact]
    public async Task Refuses_the_connection_of_another_process()
    {
        // This process takes the place of an interface with another ID.
        const int OtherProcess = 1;
        await using var pipe = SystemHelper.CreatePipe(OtherProcess);
        var waiting = pipe.WaitForConnectionAsync(Token);

        Assert.Null(await HelperHost.ConnectAsync(OtherProcess, Token));
        await waiting;
    }

    [Fact]
    public async Task There_can_be_only_one_pipe()
    {
        const int OtherProcess = 2;
        await using var pipe = SystemHelper.CreatePipe(OtherProcess);

        Assert.ThrowsAny<Exception>(() => SystemHelper.CreatePipe(OtherProcess));
        Assert.ThrowsAny<Exception>(() => new NamedPipeServerStream(HelperProtocol.GetPipeName(OtherProcess)));
    }

    // T15
    [Theory]
    [InlineData(@"C:\Windows\Temp")]
    [InlineData("windows.temp")]
    [InlineData("")]
    public async Task Ends_at_any_parameter(string parameter) => Assert.Equal(1, await HelperHost.RunAsync([parameter]));

    [Fact]
    public void Finds_the_parent()
    {
        using var parent = ParentProcess.Find();

        Assert.NotNull(parent);
        Assert.NotEqual(Environment.ProcessId, parent.Id);
    }
}
