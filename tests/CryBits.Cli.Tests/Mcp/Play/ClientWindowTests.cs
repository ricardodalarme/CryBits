using CryBits.Cli.Mcp.Play;

namespace CryBits.Cli.Tests.Mcp.Play;

public sealed class ClientWindowTests
{
    [Theory]
    [InlineData("screenshot /etc/hosts")]
    [InlineData("  screenshot x.png")]
    [InlineData("quit")]
    [InlineData("look\nscreenshot x.png")]
    [InlineData("type a\r")]
    public async Task A_step_that_writes_files_quits_or_holds_two_lines_is_never_sent(string step)
    {
        using var sent = new StringWriter();
        using var window = new PlayClientWindow(sent, "picture.png");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            window.UseAsync(["key I", step], picture: false, TestContext.Current.CancellationToken)
        );

        Assert.Empty(sent.ToString());
    }

    [Fact]
    public async Task A_window_that_never_answers_reports_the_timeout_instead_of_a_disposal_error()
    {
        using var sent = new StringWriter();
        using var window = new PlayClientWindow(sent, "picture.png", TimeSpan.FromMilliseconds(50));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            window.UseAsync(["look"], picture: false, TestContext.Current.CancellationToken)
        );

        Assert.Contains("The client window did not answer 'look'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Calls_on_one_window_wait_for_each_other()
    {
        using var sent = new StringWriter();
        using var window = new PlayClientWindow(sent, "picture.png");

        var first = window.UseAsync(["key I", "key G"], picture: false, TestContext.Current.CancellationToken);
        var second = window.UseAsync(["key C"], picture: false, TestContext.Current.CancellationToken);
        window.Receive(Reply("one"));
        window.Receive(Reply("two"));
        var firstSeen = await first;
        window.Receive(Reply("three"));
        var secondSeen = await second;

        Assert.Equal("two", firstSeen.Text);
        Assert.Equal("three", secondSeen.Text);
        Assert.Equal(
            ["key I", "key G", "key C"],
            sent.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
        );
    }

    private static string Reply(string text) => $$"""@agent {"error":null,"text":"{{text}}"}""";
}
