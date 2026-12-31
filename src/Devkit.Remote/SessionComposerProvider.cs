namespace Devkit.Remote;

internal interface ISessionComposerProvider
{
    IReadOnlyList<ComposerCompletionRule> CompletionRules { get; }
    Task<ComposerSuggestion[]?> ReadSuggestionsAsync(string directory, string trigger, CancellationToken token);
    Task<HttpResponseMessage> SendPromptAsync(
        string sessionId, string? directory, string text, IReadOnlyList<SessionActionEndpoints.PromptFile>? files,
        CancellationToken token, string? messageId = null);
}

internal sealed record ComposerCompletionRule(string Trigger, string Position, string Suffix);
internal sealed record ComposerSuggestion(string Name, string InsertText, string Kind, string? Description);
