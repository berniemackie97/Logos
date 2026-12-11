using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Praxis.Architecture.Tests.Quarantine;

/// <summary>
/// Compiles the given projects with Roslyn and reports every use, from a file outside the
/// quarantined set, of a type declared inside it. Working on bound symbols covers using and
/// global using directives, aliases, qualified and <c>global::</c> names, inferred types and
/// extension methods; comments and strings never bind. Reflection by name is not detected,
/// and an edge records a type, so using a further member of an already listed type is not new.
/// Compilation errors fail the analysis, because an unbound name would be a silent gap.
/// </summary>
internal static class DependencyAnalyzer
{
    // Source generators do not run here, so [GeneratedRegex] partial methods have no body.
    private const string MissingGeneratedImplementation = "CS8795";

    private static readonly string[] SdkUsings =
    [
        "System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http",
        "System.Threading", "System.Threading.Tasks"
    ];

    private static readonly string[] WebUsings =
    [
        "System.Net.Http.Json", "Microsoft.AspNetCore.Builder", "Microsoft.AspNetCore.Hosting",
        "Microsoft.AspNetCore.Http", "Microsoft.AspNetCore.Routing", "Microsoft.Extensions.Configuration",
        "Microsoft.Extensions.DependencyInjection", "Microsoft.Extensions.Hosting", "Microsoft.Extensions.Logging"
    ];

    private static readonly CSharpParseOptions ParseOptions =
        new(LanguageVersion.Latest, DocumentationMode.None);

    private static readonly Lazy<MetadataReference[]> Platform = new(() =>
        [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(path => !Path.GetFileName(path).StartsWith("Praxis.", StringComparison.Ordinal))
            .Select(path => MetadataReference.CreateFromFile(path))]);

    /// <summary>Takes projects ordered so that every project follows the ones it references.</summary>
    internal static IReadOnlySet<DependencyEdge> Analyze(
        IEnumerable<SourceProject> projects, IReadOnlySet<string> quarantinedFiles)
    {
        Dictionary<string, CSharpCompilation> compiled = new(StringComparer.Ordinal);
        Dictionary<string, SourceProject> sources = new(StringComparer.Ordinal);
        HashSet<DependencyEdge> edges = [];
        foreach (SourceProject project in projects)
        {
            sources.Add(project.Name, project);
            CSharpCompilation compilation = Compile(project, sources, compiled);
            compiled.Add(project.Name, compilation);
            foreach (SyntaxTree tree in compilation.SyntaxTrees.Where(tree => tree.FilePath.Length > 0))
            {
                if (!quarantinedFiles.Contains(tree.FilePath))
                {
                    Collect(compilation.GetSemanticModel(tree), tree, quarantinedFiles, edges);
                }
            }
        }

        return edges;
    }

    private static CSharpCompilation Compile(SourceProject project,
        IReadOnlyDictionary<string, SourceProject> sources, IReadOnlyDictionary<string, CSharpCompilation> compiled)
    {
        IEnumerable<string> usings = project.IsWeb ? [.. SdkUsings, .. WebUsings] : SdkUsings;
        List<SyntaxTree> trees = [.. project.Files.Select(file =>
            CSharpSyntaxTree.ParseText(file.Text, ParseOptions, file.Path))];
        bool executable = trees.Any(tree => tree.GetRoot().ChildNodes().OfType<GlobalStatementSyntax>().Any());
        trees.Add(CSharpSyntaxTree.ParseText(
            string.Concat(usings.Select(name => $"global using global::{name};\n")), ParseOptions));

        CSharpCompilation compilation = CSharpCompilation.Create(
            project.Name,
            trees,
            [.. Platform.Value, .. Closure(project, sources).Select(name => compiled[name].ToMetadataReference())],
            new CSharpCompilationOptions(
                executable ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));

        Diagnostic[] errors = [.. compilation.GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Where(diagnostic => diagnostic.Id != MissingGeneratedImplementation)];
        return errors.Length == 0
            ? compilation
            : throw new InvalidOperationException(
                $"{project.Name} did not compile for dependency analysis:\n{string.Join('\n', errors.Take(10))}");
    }

    // MSBuild passes project references transitively to the compiler.
    private static HashSet<string> Closure(SourceProject project, IReadOnlyDictionary<string, SourceProject> sources)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        Stack<string> pending = new(project.References);
        while (pending.TryPop(out string? name))
        {
            if (names.Add(name))
            {
                foreach (string next in sources[name].References)
                {
                    pending.Push(next);
                }
            }
        }

        return names;
    }

    private static void Collect(SemanticModel model, SyntaxTree tree,
        IReadOnlySet<string> quarantinedFiles, HashSet<DependencyEdge> edges)
    {
        foreach (SyntaxNode node in tree.GetRoot().DescendantNodes())
        {
            if (node is SimpleNameSyntax name)
            {
                SymbolInfo info = model.GetSymbolInfo(name);
                Add(model.GetAliasInfo(name)?.Target);
                Add(info.Symbol ?? info.CandidateSymbols.FirstOrDefault());
            }

            if (node is ExpressionSyntax expression)
            {
                Add(model.GetTypeInfo(expression).Type);
            }
        }

        void Add(ISymbol? symbol)
        {
            switch (symbol)
            {
                case INamedTypeSymbol type:
                    Record(type.OriginalDefinition);
                    foreach (ITypeSymbol argument in type.TypeArguments)
                    {
                        Add(argument);
                    }

                    break;
                case IArrayTypeSymbol array:
                    Add(array.ElementType);
                    break;
                case IMethodSymbol method:
                    Add((method.ReducedFrom ?? method).ContainingType);
                    foreach (ITypeSymbol argument in method.TypeArguments)
                    {
                        Add(argument);
                    }

                    break;
                case IPropertySymbol or IFieldSymbol or IEventSymbol:
                    Add(symbol.ContainingType);
                    break;
            }
        }

        void Record(INamedTypeSymbol type)
        {
            string[] declaredIn = [.. type.DeclaringSyntaxReferences.Select(reference => reference.SyntaxTree.FilePath)];
            if (declaredIn.Any(quarantinedFiles.Contains) && !declaredIn.Contains(tree.FilePath))
            {
                edges.Add(new DependencyEdge(tree.FilePath, type.ToDisplayString(TypeName)));
            }
        }
    }

    private static readonly SymbolDisplayFormat TypeName = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces);
}
