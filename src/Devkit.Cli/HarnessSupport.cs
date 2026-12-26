using System.Text.RegularExpressions;

internal static class HarnessSupport
{
    internal const string OpenCode = "opencode";
    internal const string Claude = "claude";
    internal const string Copilot = "copilot";
    internal static readonly string[] All = [OpenCode, Claude, Copilot];

    internal static string DisplayName(string harness) => harness switch
    {
        OpenCode => "OpenCode",
        Claude => "Claude Code",
        Copilot => "GitHub Copilot",
        _ => harness
    };

    internal static string SkillTarget(string harness, string name) => $"{SkillRoot(harness)}/{name}/SKILL.md";
    internal static string SkillLicenseTarget(string harness, string name) => $"{SkillRoot(harness)}/{name}/LICENSE";

    internal static string SkillRoot(string harness) => harness switch
    {
        OpenCode => ".agents/skills",
        Claude => ".claude/skills",
        Copilot => ".github/skills",
        _ => throw new ArgumentException($"Unknown harness: {harness}")
    };

    internal static string AgentTarget(string harness, string name) => harness switch
    {
        OpenCode => $".opencode/agents/{name}.md",
        Claude => $".claude/agents/{name}.md",
        Copilot => $".github/agents/{name}.agent.md",
        _ => throw new ArgumentException($"Unknown harness: {harness}")
    };

    internal static string InstructionsTarget(string harness) => harness switch
    {
        Claude => "CLAUDE.md",
        OpenCode or Copilot => "AGENTS.md",
        _ => throw new ArgumentException($"Unknown harness: {harness}")
    };

    internal static string? TargetHarness(string target)
    {
        if (target.StartsWith(".opencode/", StringComparison.Ordinal) ||
            target.StartsWith(".agents/skills/", StringComparison.Ordinal))
            return OpenCode;
        if (target.StartsWith(".claude/", StringComparison.Ordinal) || target == "CLAUDE.md")
            return Claude;
        if (target.StartsWith(".github/", StringComparison.Ordinal))
            return Copilot;
        return null;
    }

    internal static string AdaptSkillInstructions(string text, string harness)
    {
        var oldPath = ".agents/skills/";
        var newPath = SkillRoot(harness) + "/";
        return text.Replace(oldPath, newPath, StringComparison.Ordinal);
    }

    internal static string AdaptAgent(string text, string harness, string name = "kb-manager")
    {
        var match = Regex.Match(text, @"\A---\r?\n(?<front>[\s\S]*?)\r?\n---(?<body>[\s\S]*)\z");
        if (!match.Success || harness == OpenCode)
            return text;

        var frontmatter = match.Groups["front"].Value
            .Split('\n')
            .Where(line => !line.TrimStart().StartsWith("mode:", StringComparison.Ordinal))
            .ToList();
        if ((harness is Claude or Copilot) && frontmatter.All(line => !line.StartsWith("name:", StringComparison.Ordinal)))
        {
            frontmatter.Insert(0, $"name: {name}");
        }
        return "---\n" + string.Join('\n', frontmatter) + "\n---" + match.Groups["body"].Value;
    }
}
