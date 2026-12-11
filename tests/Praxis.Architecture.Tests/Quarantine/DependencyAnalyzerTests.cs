using Xunit;

namespace Praxis.Architecture.Tests.Quarantine;

/// <summary>Negative and false-positive fixtures for the quarantine analysis.</summary>
public sealed class DependencyAnalyzerTests
{
    private const string Runtime = "src/App/Agents/Runtime.cs";
    private const string Registry = "src/App/Agents/Registry.cs";

    private static readonly (string, string)[] Fixture =
    [
        (Runtime, "namespace App.Agents; public static class Runtime { public static void Start() { } " +
            "public static void Extend(this string value) { } }"),
        (Registry, "namespace App.Agents; public sealed class Registry { public static Registry Open() => new(); }"),
        ("src/App/Inference/IChatModel.cs", "namespace App.Inference; public interface IChatModel { }")
    ];

    [Theory]
    [InlineData("using App.Agents; class C { void M() => Runtime.Start(); }")]
    [InlineData("class C { void M() => App.Agents.Runtime.Start(); }")]
    [InlineData("class C { void M() => global::App.Agents.Runtime.Start(); }")]
    [InlineData("using R = App.Agents.Runtime; class C { void M() => R.Start(); }")]
    [InlineData("using static App.Agents.Runtime; class C { void M() => Start(); }")]
    [InlineData("using App.Agents; class C { void M() => \"x\".Extend(); }")]
    [InlineData("namespace App.Agents.Memory; class C { void M() => Runtime.Start(); }")]
    public void ProhibitedDependencyInACleanFileIsReported(string source) =>
        Assert.Equal(["src/App/Knowledge/C.cs -> App.Agents.Runtime"],
            Edges(("src/App/Knowledge/C.cs", source)));

    [Fact]
    public void InferredTypeThatIsNeverNamedIsReported() =>
        Assert.Contains("src/App/Knowledge/C.cs -> App.Agents.Registry", Edges(
            ("src/App/Knowledge/Factory.cs", "class Factory { public static App.Agents.Registry Make() => null!; }"),
            ("src/App/Knowledge/C.cs", "class C { void M() { var made = Factory.Make(); } }")));

    [Theory]
    [InlineData("global using App.Agents;", "class C { void M() => Runtime.Start(); }")]
    [InlineData("global using R = App.Agents.Runtime;", "class C { void M() => R.Start(); }")]
    public void GlobalUsingAndAliasDoNotHideAUse(string globals, string source) =>
        Assert.Contains("src/App/Knowledge/C.cs -> App.Agents.Runtime",
            Edges(("src/App/Globals.cs", globals), ("src/App/Knowledge/C.cs", source)));

    [Fact]
    public void UseThroughAReferencingProjectIsReported()
    {
        IReadOnlySet<DependencyEdge> edges = DependencyAnalyzer.Analyze(
            [
                new SourceProject("App", Fixture, []),
                new SourceProject("Host", [("src/Host/C.cs", "class C { void M() => App.Agents.Runtime.Start(); }")], ["App"])
            ],
            new HashSet<string> { Runtime, Registry });
        Assert.Equal("src/Host/C.cs -> App.Agents.Runtime", Assert.Single(edges).ToString());
    }

    [Theory]
    [InlineData("src/App/BrandNewArea/Deep/C.cs")]
    [InlineData("src/App/Agents/NewBesidePlatformCode.cs")]
    public void NewFilesAreRetainedCodeUnlessListed(string path) =>
        Assert.Single(Edges((path, "class C { void M() => App.Agents.Runtime.Start(); }")));

    [Fact]
    public void AnAdditionalDependencyInAListedFileFails()
    {
        string[] baseline = ["src/App/Knowledge/C.cs -> App.Agents.Runtime"];
        (string[] added, string[] stale) = Ratchet.Compare(Analyze(("src/App/Knowledge/C.cs",
            "using App.Agents; class C { void M() { Runtime.Start(); Registry.Open(); } }")), baseline);
        Assert.Equal(["src/App/Knowledge/C.cs -> App.Agents.Registry"], added);
        Assert.Empty(stale);
    }

    [Fact]
    public void ARemovedDependencyMakesItsBaselineLineStale()
    {
        string[] baseline = ["src/App/Knowledge/C.cs -> App.Agents.Runtime"];
        (string[] added, string[] stale) = Ratchet.Compare(
            Analyze(("src/App/Knowledge/C.cs", "class C { }")), baseline);
        Assert.Empty(added);
        Assert.Equal(baseline, stale);
    }

    [Fact]
    public void RetainedDependenciesAreAllowed() =>
        Assert.Empty(Edges(("src/App/Knowledge/C.cs",
            "using App.Inference; class C(IChatModel model) { IChatModel M() => model; }")));

    [Fact]
    public void CommentsAndStringsAreNotDependencies() =>
        Assert.Empty(Edges(("src/App/Knowledge/C.cs", """
            // using App.Agents;
            /// <see cref="App.Agents.Runtime"/>
            class C
            {
                /* App.Agents.Runtime.Start(); */
                string M() => "using App.Agents; App.Agents.Runtime.Start();";
            }
            """)));

    [Fact]
    public void UncompilableSourceFailsInsteadOfPassingSilently() =>
        Assert.Throws<InvalidOperationException>(() =>
            Analyze(("src/App/Knowledge/C.cs", "class C { Missing M() => null!; }")));

    private static IReadOnlySet<DependencyEdge> Analyze(params (string, string)[] files) =>
        DependencyAnalyzer.Analyze(
            [new SourceProject("App", [.. Fixture, .. files], [])],
            new HashSet<string> { Runtime, Registry });

    private static string[] Edges(params (string, string)[] files) =>
        [.. Analyze(files).Select(edge => edge.ToString()).Order(StringComparer.Ordinal)];
}
