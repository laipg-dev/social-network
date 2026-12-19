using System.Text.RegularExpressions;

namespace SocialNetwork.Application.Content.Messaging.RoomMessages;

public sealed record AiSecretaryRequest(Guid RoomId, Guid UserId, Guid OriginalMessageId, string Question);

public interface IAiSecretaryQueue
{
    bool TryEnqueue(AiSecretaryRequest request);
}

public interface IAiSecretaryService
{
    Task<string> GenerateAsync(Guid roomId, string question, CancellationToken ct);
}

public static partial class AiMention
{
    [GeneratedRegex(@"(?<![\w@])@ai(?=\s|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    public static bool TryExtract(string? content, out string question)
    {
        question = string.Empty;
        if (string.IsNullOrWhiteSpace(content)) return false;
        var match = Pattern().Match(content);
        if (!match.Success) return false;
        question = content[(match.Index + match.Length)..].Trim();
        return true;
    }
}
