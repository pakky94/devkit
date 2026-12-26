using System.Text.Json;
using static ManagedAssets;
using static ProjectFiles;

internal static class Doctor
{
    private static readonly string[] Manifests =
    [
        ".devkit/project.json",
        ".devkit/mcp.json",
        ".devkit/jira-mcp.json"
    ];

    internal static int Run()
    {
        var root = RequireGitRoot();
        var problems = 0;
        foreach (var relative in Manifests)
        {
            var file = FileTarget(root, relative);
            if (!File.Exists(file))
                continue;

            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(file));
                var manifest = document.RootElement;
                if (!manifest.TryGetProperty("schema", out var schema) || schema.GetInt32() != 1 ||
                    !manifest.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Object)
                {
                    Report("ERROR", $"{relative}: invalid or unsupported manifest");
                    problems++;
                    continue;
                }

                foreach (var asset in assets.EnumerateObject())
                {
                    var target = FileTarget(root, asset.Name);
                    if (!File.Exists(target))
                    {
                        Report("ERROR", $"{asset.Name}: tracked file is missing");
                        problems++;
                        continue;
                    }

                    var text = FileText.Read(target).Text;
                    var actual = asset.Name == "AGENTS.md"
                        ? Fingerprint(NormalizeLines(FindInstructionsBlock(text) is { } block
                            ? text.Substring(block.Start, block.Length)
                            : string.Empty))
                        : Fingerprint(NormalizeLines(text));
                    if (asset.Value.GetString() != actual)
                    {
                        Report("ERROR", $"{asset.Name}: tracked file has local edits");
                        problems++;
                    }
                }
            }
            catch (JsonException)
            {
                Report("ERROR", $"{relative}: invalid JSON");
                problems++;
            }
        }

        var kbSetting = FileTarget(root, KbSetting);
        if (File.Exists(kbSetting))
        {
            try
            {
                var kbPath = ConfiguredKbPath(root)!;
                if (!Directory.Exists(Path.Combine(root, kbPath)))
                {
                    Report("ERROR", $"configured KB directory is missing: {kbPath}");
                    problems++;
                }
            }
            catch (IOException error)
            {
                Report("ERROR", $"invalid KB path: {error.Message}");
                problems++;
            }
        }

        if (problems == 0)
            Console.WriteLine($"OK: no Devkit project problems found in {root}");
        else
            Console.WriteLine($"Found {problems} problem(s).");
        return problems == 0 ? 0 : 1;
    }

    private static void Report(string level, string message) => Console.WriteLine($"{level}: {message}");
}
