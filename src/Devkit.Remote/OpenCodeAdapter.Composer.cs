using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Devkit.Remote;

internal sealed partial class OpenCodeAdapter
{
    private const string CommandTrigger = "/";
    private const string SkillTrigger = "@";

    public IReadOnlyList<ComposerCompletionRule> CompletionRules { get; } =
        [new(CommandTrigger, "start", " "), new(SkillTrigger, "word", " ")];

    public async Task<ComposerSuggestion[]?> ReadSuggestionsAsync(string directory, string trigger, CancellationToken token)
    {
        if (trigger == CommandTrigger)
        {
            var commands = await ReadCommandsAsync(directory, token);
            return commands?.DistinctBy(command => command.Name).Select(command =>
                new ComposerSuggestion(command.Name, CommandTrigger + command.Name, "Command", SafeText(command.Description, 500)))
                .ToArray();
        }

        var skills = await ReadSkillsAsync(directory, token);
        return skills?.DistinctBy(skill => skill.Id).Select(skill =>
            new ComposerSuggestion(SafeText(skill.Name, 256) ?? skill.Id, SkillTrigger + skill.Id, "Skill", SafeText(skill.Description, 500)))
            .ToArray();
    }

    public async Task<HttpResponseMessage> SendPromptAsync(
        string sessionId, string? directory, string text, IReadOnlyList<SessionActionEndpoints.PromptFile>? files,
        CancellationToken token, string? messageId = null)
    {
        string? commandName = null;
        if (directory is not null)
        {
            var leadingCommand = LeadingCommand().Match(text);
            if (leadingCommand.Success)
            {
                var name = leadingCommand.Groups["name"].Value;
                var commands = await ReadCommandsAsync(directory, token);
                if (commands?.Any(command => command.Name == name) == true)
                {
                    commandName = name;
                    text = text[leadingCommand.Length..];
                }
            }
        }

        NativeSkillAttachment[]? skills = null;
        var mentions = SkillMention().Matches(text);
        if (directory is not null && mentions.Count > 0)
        {
            var catalog = await ReadSkillsAsync(directory, token);
            if (catalog is not null)
            {
                var knownSkills = catalog.Select(skill => skill.Id).ToHashSet(StringComparer.Ordinal);
                skills = mentions.Where(mention => knownSkills.Contains(mention.Groups["id"].Value))
                    .Select(mention => new NativeSkillAttachment(mention.Groups["id"].Value,
                        new NativeMention(mention.Index, mention.Index + mention.Length, mention.Value)))
                    .ToArray();
            }
        }

        if (commandName is not null)
            return await SendActionAsync(sessionId, "command", HttpMethod.Post,
                new { name = commandName, text, files = files ?? [], skills = skills ?? [] }, token, HttpCompletionOption.ResponseHeadersRead);
        return await SendActionAsync(sessionId, "prompt", HttpMethod.Post,
            new NativePrompt(text, skills is { Length: > 0 } ? files ?? [] : files,
                skills is { Length: > 0 } ? skills : null, messageId), token, HttpCompletionOption.ResponseHeadersRead);
    }

    private async Task<NativeCommand[]?> ReadCommandsAsync(string directory, CancellationToken token)
    {
        var catalog = await ReadOptionalAsync<NativeResponse<NativeCommand[]>>("/api/command" + LocationQuery(directory), token);
        return catalog?.Data?.Where(command => command?.Name is { Length: > 0 } name &&
            !name.Any(char.IsWhiteSpace)).ToArray();
    }

    private async Task<NativeSkill[]?> ReadSkillsAsync(string directory, CancellationToken token)
    {
        var catalog = await ReadOptionalAsync<NativeResponse<NativeSkill[]>>("/api/skill" + LocationQuery(directory), token);
        return catalog?.Data?.Where(skill => skill?.Id is { Length: > 0 } id &&
            SkillMention().Match(SkillTrigger + id).Length == id.Length + 1).ToArray();
    }

    private static string LocationQuery(string directory) => "?location%5Bdirectory%5D=" + Uri.EscapeDataString(directory);

    [GeneratedRegex(@"^\s*/(?<name>\S+)\s*")]
    private static partial Regex LeadingCommand();

    [GeneratedRegex("""(?<![^\s()[\]{}<>"',;!?])@(?<id>[\p{L}\p{N}\p{M}_:-]+(?:\.[\p{L}\p{N}\p{M}_:-]+)*)(?=$|[\s()[\]{}<>"',;!?]|\.(?=$|\s))""")]
    private static partial Regex SkillMention();

    private sealed record NativeCommand(string Name, string? Description);
    private sealed record NativeSkill(string Id, string? Name, string? Description);
    private sealed record NativeMention(int Start, int End, string Text);
    private sealed record NativeSkillAttachment(string Id, NativeMention Mention);
    private sealed record NativePrompt(string Text, IReadOnlyList<SessionActionEndpoints.PromptFile>? Files,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NativeSkillAttachment[]? Skills,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Id);
}
