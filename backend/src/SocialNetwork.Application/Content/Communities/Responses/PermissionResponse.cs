namespace SocialNetwork.Application.Content.Communities.Responses;

public class PermissionResponse
{
    public Guid Id { get; set; }

    public string Code { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string Category { get; set; } = "Other";

    public IReadOnlyList<string> RequiredPermissionCodes { get; set; }
        = Array.Empty<string>();

    public IReadOnlyList<string> ConflictingPermissionCodes { get; set; }
        = Array.Empty<string>();

    public IReadOnlyList<string> IncludedPermissionCodes { get; set; }
        = Array.Empty<string>();

    public IReadOnlyList<string> IncludedByPermissionCodes { get; set; }
        = Array.Empty<string>();

    public IReadOnlyList<string> OverlappingPermissionCodes { get; set; }
        = Array.Empty<string>();

    public bool IsEnforced { get; set; } = true;
}
