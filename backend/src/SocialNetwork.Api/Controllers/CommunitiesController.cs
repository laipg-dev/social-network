using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SocialNetwork.Application.Common.Interfaces;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Application.Common.Storage;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Application.Content.Communities.Requests;
using System.Text.RegularExpressions;

namespace SocialNetwork.Api.Controllers;

[ApiController]
[Route("api/communities")]
public sealed class CommunitiesController(
    ICommunityService communityService,
    ICommunityMemberService memberService,
    ICurrentUser currentUser,
    IRealtimeAccessRevoker realtimeRevoker,
    IStorageService storage) : ControllerBase
{
    private const long MaxImageSize = 5 * 1024 * 1024;
    private static readonly HashSet<string> AllowedImageTypes = ["image/jpeg", "image/png", "image/webp", "image/gif"];
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> GetPaged(
        [FromQuery] CommunityQueryParameters parameters,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.IsAuthenticated
            ? currentUser.UserId
            : Guid.Empty;
        return Ok(await communityService.GetPagedAsync(
            userId,
            parameters,
            cancellationToken));
    }

    [HttpGet("{id:guid}")]
    [AllowAnonymous]
    public async Task<IActionResult> GetById(
        Guid id,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.IsAuthenticated
            ? currentUser.UserId
            : Guid.Empty;
        return Ok(await communityService.GetByIdAsync(
            userId,
            id,
            cancellationToken));
    }

    [HttpPost]
    [Authorize]
    public async Task<IActionResult> Create(
        [FromBody] CreateCommunityRequest request,
        CancellationToken cancellationToken)
    {
        var result = await communityService.CreateAsync(
            currentUser.UserId,
            request,
            cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = result.Id }, result);
    }

    [HttpPost("with-media")]
    [Authorize]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(11_000_000)]
    public async Task<IActionResult> CreateWithMedia(
        [FromForm] CreateCommunityForm form,
        CancellationToken cancellationToken)
    {
        var uploadedKeys = new List<string>();
        try
        {
            var avatarKey = await UploadImageAsync(form.Avatar, "avatars", uploadedKeys, cancellationToken);
            var coverKey = await UploadImageAsync(form.Cover, "covers", uploadedKeys, cancellationToken);
            var result = await communityService.CreateAsync(currentUser.UserId, new CreateCommunityRequest
            {
                Name = form.Name,
                Description = form.Description,
                IsPublic = form.IsPublic,
                AvatarUrl = avatarKey,
                CoverUrl = coverKey
            }, cancellationToken);
            return CreatedAtAction(nameof(GetById), new { id = result.Id }, result);
        }
        catch
        {
            await DeleteUploadedAsync(uploadedKeys);
            throw;
        }
    }

    [HttpPut("{id:guid}")]
    [Authorize]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] UpdateCommunityRequest request,
        CancellationToken cancellationToken) =>
        Ok(await communityService.UpdateAsync(
            currentUser.UserId,
            id,
            request,
            cancellationToken));

    [HttpPut("{id:guid}/with-media")]
    [Authorize]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(11_000_000)]
    public async Task<IActionResult> UpdateWithMedia(
        Guid id,
        [FromForm] UpdateCommunityForm form,
        CancellationToken cancellationToken)
    {
        var current = await communityService.GetByIdAsync(currentUser.UserId, id, cancellationToken);
        var uploadedKeys = new List<string>();
        try
        {
            var avatarKey = await UploadImageAsync(form.Avatar, "avatars", uploadedKeys, cancellationToken);
            var coverKey = await UploadImageAsync(form.Cover, "covers", uploadedKeys, cancellationToken);
            var result = await communityService.UpdateAsync(currentUser.UserId, id, new UpdateCommunityRequest
            {
                Name = form.Name,
                Description = form.Description,
                IsPublic = form.IsPublic,
                AvatarUrl = avatarKey ?? current.AvatarUrl,
                CoverUrl = coverKey ?? current.CoverUrl
            }, cancellationToken);
            await DeleteReplacedAsync(current.AvatarUrl, avatarKey);
            await DeleteReplacedAsync(current.CoverUrl, coverKey);
            return Ok(result);
        }
        catch
        {
            await DeleteUploadedAsync(uploadedKeys);
            throw;
        }
    }

    [HttpPatch("{id:guid}/status")]
    [Authorize]
    public async Task<IActionResult> UpdateStatus(
        Guid id,
        [FromBody] UpdateCommunityStatusRequest request,
        CancellationToken cancellationToken)
    {
        var result = await communityService.UpdateStatusAsync(
            currentUser.UserId,
            id,
            request,
            cancellationToken);
        if (!string.Equals(result.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            await realtimeRevoker.RevokeResourceAsync("COMMUNITY", id, cancellationToken);
        return Ok(result);
    }

    [HttpDelete("{id:guid}")]
    [Authorize]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken)
    {
        await communityService.DeleteAsync(
            currentUser.UserId,
            id,
            cancellationToken);
        await realtimeRevoker.RevokeResourceAsync("COMMUNITY", id, cancellationToken);
        return NoContent();
    }

    // Keep the hip membership routes working while clients migrate to
    // /members/join and /members/me.
    [HttpPut("{id:guid}/membership")]
    [Authorize]
    public async Task<IActionResult> Join(
        Guid id,
        CancellationToken cancellationToken)
    {
        await memberService.JoinAsync(currentUser.UserId, id, cancellationToken);
        return NoContent();
    }

    [HttpDelete("{id:guid}/membership")]
    [Authorize]
    public async Task<IActionResult> Leave(
        Guid id,
        CancellationToken cancellationToken)
    {
        await memberService.LeaveAsync(currentUser.UserId, id, cancellationToken);
        await realtimeRevoker.RevokeUserResourceAsync(currentUser.UserId, "COMMUNITY", id, cancellationToken);
        return NoContent();
    }

    private async Task<string?> UploadImageAsync(IFormFile? file, string category, ICollection<string> uploadedKeys, CancellationToken cancellationToken)
    {
        if (file is null) return null;
        await ValidateImageAsync(file, cancellationToken);
        await using var stream = file.OpenReadStream();
        var stored = await storage.UploadAsync(new FileUploadRequest(stream, file.FileName, file.ContentType, file.Length), category, cancellationToken);
        uploadedKeys.Add(stored.StorageKey);
        return stored.StorageKey;
    }

    private async Task ValidateImageAsync(IFormFile file, CancellationToken cancellationToken)
    {
        if (file.Length <= 0 || file.Length > MaxImageSize)
            throw new ValidationException(new Dictionary<string, string[]> { ["image"] = ["Community images must be between 1 byte and 5 MB."] });
        if (!AllowedImageTypes.Contains(file.ContentType, StringComparer.OrdinalIgnoreCase))
            throw new ValidationException(new Dictionary<string, string[]> { ["image"] = ["Community images must be JPG, PNG, WEBP, or GIF files."] });
        var extensionType = Path.GetExtension(Path.GetFileName(file.FileName)).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            _ => null
        };
        if (!string.Equals(extensionType, file.ContentType, StringComparison.OrdinalIgnoreCase))
            throw new ValidationException(new Dictionary<string, string[]> { ["image"] = ["The file extension and MIME type must match."] });
        await using var stream = file.OpenReadStream();
        var header = new byte[12];
        var read = await stream.ReadAsync(header.AsMemory(), cancellationToken);
        var valid = file.ContentType.ToLowerInvariant() switch
        {
            "image/jpeg" => read >= 3 && header[0] == 0xff && header[1] == 0xd8 && header[2] == 0xff,
            "image/png" => read >= 8 && header.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
            "image/gif" => read >= 6 && System.Text.Encoding.ASCII.GetString(header, 0, 6) is "GIF87a" or "GIF89a",
            "image/webp" => read >= 12 && System.Text.Encoding.ASCII.GetString(header, 0, 4) == "RIFF" && System.Text.Encoding.ASCII.GetString(header, 8, 4) == "WEBP",
            _ => false
        };
        if (!valid) throw new ValidationException(new Dictionary<string, string[]> { ["image"] = ["The uploaded file is not a valid image."] });
    }

    private async Task DeleteUploadedAsync(IEnumerable<string> keys)
    {
        foreach (var key in keys)
        {
            try { await storage.DeleteAsync(key, CancellationToken.None); }
            catch { /* Best effort compensation; preserve the original failure. */ }
        }
    }

    private async Task DeleteReplacedAsync(string? previous, string? replacement)
    {
        if (string.IsNullOrWhiteSpace(previous) || string.Equals(previous, replacement, StringComparison.Ordinal) || !IsCommunityStorageKey(previous)) return;
        try { await storage.DeleteAsync(previous, CancellationToken.None); }
        catch { /* A stale object must not make a successful community update fail. */ }
    }

    private static bool IsCommunityStorageKey(string value) => Regex.IsMatch(value, "^(avatars|covers)/[0-9a-fA-F]{32}$");
}

public class CreateCommunityForm
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsPublic { get; set; } = true;
    public IFormFile? Avatar { get; set; }
    public IFormFile? Cover { get; set; }
}

public sealed class UpdateCommunityForm : CreateCommunityForm { }
