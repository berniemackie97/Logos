using System.Diagnostics;
using System.Text;
using Praxis.Application.Integration;
using Xunit;
using Xunit.Abstractions;

namespace Praxis.Api.Tests.Integration;

/// <summary>
/// The work around SQLite statements, the tokenizer connection and the managed position scan observes the deadline
/// too, because an interrupt aimed at a statement is lost when none is running.
/// </summary>
public sealed class TokenizerCancellationTests(ITestOutputHelper output)
{
    [Fact]
    public void TheManagedScanObservesCancellationInsideOneDocument()
    {
        byte[] text = Encoding.UTF8.GetBytes(new string('a', TextTokens.CancellationInterval * 4) + " heron");
        using CancellationTokenSource cancelled = new();
        int classified = 0;

        Assert.Throws<OperationCanceledException>(() => TextTokens.Find(text, 1, rune =>
        {
            if (++classified == TextTokens.CancellationInterval + 10)
            {
                cancelled.Cancel();
            }

            return TokenClass.Start;
        }, cancelled.Token));

        // It stops at the next look, not at the end of the text.
        Assert.True(classified < TextTokens.CancellationInterval * 3, $"classified {classified} characters");
    }

    [Fact]
    public async Task AColdTokenizerCacheDoesNotOutliveTheDeadline()
    {
        // About 196,000 distinct code points never seen by this process: each costs statements on the tokenizer connection.
        string text = string.Concat(Enumerable.Range(0x20000, 0x30000).Select(code => char.ConvertFromUtf32(code))) + " heron\n";
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("cold.md", text));
        using Praxis.Infrastructure.Persistence.SqliteCatalog catalog = harness.Root.OpenCatalog(harness.Clock);
        HashSet<Guid> allowed = [harness.SourceId("cold.md")];

        using CancellationTokenSource deadline = new(TimeSpan.FromMilliseconds(150));
        Stopwatch watch = Stopwatch.StartNew();
        await Assert.ThrowsAsync<OperationCanceledException>(() => Task.Run(() =>
            catalog.Scoped.WithView(allowed, view => view.Match("heron", deadline.Token), deadline.Token)));
        watch.Stop();
        output.WriteLine($"cancelled after {watch.Elapsed.TotalMilliseconds:F0} ms (deadline 150 ms)");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1.5), $"cancellation took {watch.Elapsed}");
    }
}
