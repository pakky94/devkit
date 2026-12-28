using System.Text.Json;
using static ManagedAssets;
using static ProjectFiles;

internal static class Doctor
{
    private static readonly string[] Manifests =
    [
        ".devkit/project.json",
        ".devkit/mcp.json",
        ".devkit/jira-mcp.json",
        ".devkit/codemode-mcp.json"
    ];

    internal static int Run()
    {
        var root = RequireGitRoot();
        var problems = 0;
        var warnings = 0;
        var warnedUnusedTargets = new HashSet<string>(StringComparer.Ordinal);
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
                    string actual;
                    if (relative is ".devkit/mcp.json" or ".devkit/jira-mcp.json" or ".devkit/codemode-mcp.json")
                    {
                        var integration = relative switch
                        {
                            ".devkit/mcp.json" => McpIntegrations.Name,
                            ".devkit/jira-mcp.json" => McpIntegrations.JiraName,
                            _ => "codemode"
                        };
                        var path = asset.Name == ".mcp.json"
                            ? new[] { "mcpServers", integration }
                            : new[] { "mcp", "servers", integration };
                        actual = OpenCodeJson.Find(text, path) is { } entry
                            ? McpIntegrations.EntryFingerprint(entry)
                            : Fingerprint("");
                    }
                    else
                        actual = asset.Name == "AGENTS.md"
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
                if (relative == ".devkit/project.json" &&
                    manifest.TryGetProperty("harnesses", out var harnesses) &&
                    harnesses.ValueKind == JsonValueKind.Array)
                {
                    var selected = harnesses.EnumerateArray()
                        .Where(item => item.ValueKind == JsonValueKind.String)
                        .Select(item => item.GetString())
                        .ToHashSet(StringComparer.Ordinal);
                    if (selected.Count == 0 || selected.Any(item => !HarnessSupport.All.Contains(item, StringComparer.Ordinal)))
                    {
                        Report("ERROR", $"{relative}: invalid or empty harness selection");
                        problems++;
                    }
                    foreach (var asset in assets.EnumerateObject())
                    {
                        var harness = HarnessSupport.TargetHarness(asset.Name);
                        if (harness is not null && !selected.Contains(harness) && warnedUnusedTargets.Add(asset.Name))
                        {
                            Report("WARN", $"{asset.Name}: retained setup may be unused because {harness} is not selected");
                            warnings++;
                        }
                        else if (asset.Name == ".mcp.json" &&
                                 !selected.Contains(HarnessSupport.Claude) && !selected.Contains(HarnessSupport.Copilot) &&
                                 warnedUnusedTargets.Add(asset.Name))
                        {
                            Report("WARN", ".mcp.json: retained setup may be unused because Claude Code and GitHub Copilot are not selected");
                            warnings++;
                        }
                    }
                }
            }
            catch (JsonException)
            {
                Report("ERROR", $"{relative}: invalid JSON");
                problems++;
            }
        }

        var officeImoMode = ProjectSetup.McpMode(root, McpIntegrations.Name);
        if ((officeImoMode is "direct" or "codemode" or "both") &&
            (McpIntegrations.IsProjectManaged(root) || officeImoMode is "codemode" or "both"))
        {
            try
            {
                if (McpIntegrations.ProjectRootsProblem(root) is { } problem)
                {
                    Report("ERROR", problem);
                    problems++;
                }
            }
            catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException or JsonException)
            {
                Report("ERROR", $"OfficeIMO folder settings are invalid: {error.Message}");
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

        if (problems == 0 && warnings == 0)
            Console.WriteLine($"OK: no Devkit project problems found in {root}");
        else if (problems == 0)
            Console.WriteLine($"Found {warnings} warning(s) and no errors.");
        else
            Console.WriteLine($"Found {problems} problem(s).");
        return problems == 0 ? 0 : 1;
    }

    private static void Report(string level, string message) => Console.WriteLine($"{level}: {message}");
}
