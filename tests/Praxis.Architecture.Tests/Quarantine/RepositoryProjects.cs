using System.Xml.Linq;

namespace Praxis.Architecture.Tests.Quarantine;

/// <summary>Every production and tool project in the repository, in dependency order.</summary>
internal static class RepositoryProjects
{
    internal static IReadOnlyList<SourceProject> Load()
    {
        Dictionary<string, SourceProject> projects = new[] { "src", "tools" }
            .SelectMany(folder => Directory.EnumerateFiles(
                Path.Combine(SourceTree.Root, folder), "*.csproj", SearchOption.AllDirectories))
            .Select(Read)
            .ToDictionary(project => project.Name, StringComparer.Ordinal);

        List<SourceProject> ordered = [];
        HashSet<string> visited = new(StringComparer.Ordinal);
        foreach (string name in projects.Keys.Order(StringComparer.Ordinal))
        {
            Visit(name);
        }

        return ordered;

        void Visit(string name)
        {
            if (visited.Add(name))
            {
                foreach (string reference in projects[name].References)
                {
                    Visit(reference);
                }

                ordered.Add(projects[name]);
            }
        }
    }

    private static SourceProject Read(string projectFile)
    {
        string directory = Path.GetDirectoryName(projectFile)!;
        XElement project = XDocument.Load(projectFile).Root!;
        return new SourceProject(
            Path.GetFileNameWithoutExtension(projectFile),
            [.. Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
                .Where(path => !Path.GetRelativePath(directory, path).Replace('\\', '/').Split('/')
                    .Any(segment => segment is "bin" or "obj"))
                .Order(StringComparer.Ordinal)
                .Select(path => (Path.GetRelativePath(SourceTree.Root, path).Replace('\\', '/'), File.ReadAllText(path)))],
            [.. project.Descendants("ProjectReference")
                .Select(reference => Path.GetFileNameWithoutExtension(
                    reference.Attribute("Include")!.Value.Replace('\\', '/')))],
            project.Attribute("Sdk")?.Value == "Microsoft.NET.Sdk.Web");
    }
}
