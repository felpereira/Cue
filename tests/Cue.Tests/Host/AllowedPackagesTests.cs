using System.Xml.Linq;

namespace Cue.Tests.Host;

public class AllowedPackagesTests
{
    private static readonly string[] AllowedExact =
    [
        "NAudio",
        "Whisper.net",
        "Whisper.net.Runtime",
        "Microsoft.Data.Sqlite",
        "Microsoft.Toolkit.Uwp.Notifications",
        "xunit",
        "xunit.runner.visualstudio",
        "Microsoft.NET.Test.Sdk",
    ];

    private const string AllowedPrefix = "Microsoft.Extensions.";

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Cue.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Cue.sln not found above the test output.");
    }

    private static IEnumerable<string> SourceFiles(string root, string pattern) =>
        Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    [Fact]
    public void OnlyApprovedPackagesAreReferenced()
    {
        var root = FindRepositoryRoot();
        var referenced = SourceFiles(root, "*.csproj")
            .SelectMany(file => XDocument.Load(file).Descendants("PackageReference"))
            .Select(element => (string?)element.Attribute("Include") ?? string.Empty)
            .Distinct()
            .ToList();

        Assert.NotEmpty(referenced);
        var unexpected = referenced
            .Where(name => !AllowedExact.Contains(name) && !name.StartsWith(AllowedPrefix, StringComparison.Ordinal))
            .ToList();
        Assert.Empty(unexpected);
    }

    [Fact]
    public void NetworkApisAreUsedOnlyByTheApprovedFiles()
    {
        // OllamaClient and OllamaModelTools talk to loopback only (LoopbackGuard). WhisperModelTools is the single
        // outbound exception: it runs only when the user clicks Baixar and is limited to huggingface.co over https.
        string[] approved = ["OllamaClient.cs", "OllamaModelTools.cs", "WhisperModelTools.cs"];
        var root = FindRepositoryRoot();
        var forbidden = new[] { "HttpClient", "WebClient", "TcpClient", "UdpClient", "System.Net.Sockets", "WebRequest" };

        var offenders = SourceFiles(Path.Combine(root, "src"), "*.cs")
            .Where(file => !approved.Contains(Path.GetFileName(file)))
            .Where(file => forbidden.Any(word => File.ReadAllText(file).Contains(word, StringComparison.Ordinal)))
            .Select(Path.GetFileName)
            .ToList();

        Assert.Empty(offenders);
    }
}
