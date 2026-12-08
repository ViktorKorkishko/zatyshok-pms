using System.Text.RegularExpressions;

namespace Zatyshok.Tests.Architecture;

/// <summary>
/// Users read the messages of the API, so the codes of the specification (FR-…, UC-…, NFR-…) stay in the
/// comments and in the Swagger descriptions and never get into a string of the code.
/// </summary>
public partial class UserMessageTests
{
    [Fact]
    public void StringsOfTheCodeCarryNoSpecificationCodes()
    {
        var found = SourceFiles()
            .SelectMany(file => File.ReadLines(file).Select((line, index) => (file, line, number: index + 1)))
            .Where(l => !IsComment(l.line))
            .SelectMany(l => StringLiteral().Matches(l.line)
                .Where(m => SpecificationCode().IsMatch(m.Value))
                .Select(m => $"{Path.GetRelativePath(RepositoryRoot, l.file)}:{l.number} {m.Value}"))
            .ToList();

        Assert.Empty(found);
    }

    private static bool IsComment(string line)
    {
        var text = line.TrimStart();
        return text.StartsWith("//", StringComparison.Ordinal) || text.StartsWith('*');
    }

    private static IEnumerable<string> SourceFiles()
        => Directory.EnumerateFiles(Path.Combine(RepositoryRoot, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj" or "Migrations"));

    [GeneratedRegex("\"(?:[^\"\\\\]|\\\\.)*\"")]
    private static partial Regex StringLiteral();

    [GeneratedRegex(@"\b(?:UC|FR|NFR)-\d+")]
    private static partial Regex SpecificationCode();

    /// <summary>The folder with Zatyshok.sln, found upwards from the test output folder.</summary>
    private static string RepositoryRoot { get; } = FindRepositoryRoot();

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Zatyshok.sln")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Zatyshok.sln not found above " + AppContext.BaseDirectory);
    }
}
