using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using SocialNetwork.Application.Common.Interfaces;
using SocialNetwork.Application.Content.Messaging.RoomMessages;

namespace SocialNetwork.Api.Controllers;

[ApiController, Authorize]
[Route("api/rooms/{roomId:guid}/messages")]
public sealed class RoomMessagesController(IRoomMessageService messages, ICurrentUser currentUser) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> History(Guid roomId, [FromQuery] string? before, [FromQuery] int limit = 50, CancellationToken ct = default)
    {
        if (!TryParseCursor(before, out var time, out var id)) return BadRequest(new { message = "The message cursor is invalid." });
        return Ok(await messages.HistoryAsync(currentUser.UserId, roomId, time, id, limit, ct));
    }

    [HttpGet("{messageId:guid}")]
    public async Task<IActionResult> Get(Guid roomId, Guid messageId, CancellationToken ct) => Ok(await messages.GetAsync(currentUser.UserId, roomId, messageId, ct));

    [HttpPost]
    public async Task<IActionResult> CreateText(Guid roomId, [FromBody] CreateRoomMessageRequest request, CancellationToken ct) =>
        Ok(await messages.CreateAsync(currentUser.UserId, roomId, request, [], ct));

    [HttpPost("with-images")]
    [RequestSizeLimit(55 * 1024 * 1024)]
    public async Task<IActionResult> Create(Guid roomId, [FromForm] string? content, [FromForm] Guid? replyToMessageId, [FromForm] List<IFormFile>? images, CancellationToken ct)
    {
        var uploads = new List<RoomMessageImage>();
        if (images is not null)
            foreach (var file in images)
            {
                uploads.Add(new(file.OpenReadStream(), file.FileName));
            }
        try { return Ok(await messages.CreateAsync(currentUser.UserId, roomId, new CreateRoomMessageRequest(content, replyToMessageId), uploads, ct)); }
        finally { foreach (var upload in uploads) await upload.Content.DisposeAsync(); }
    }

    [HttpGet("attachments/{attachmentId:guid}/media-url")]
    public async Task<IActionResult> GetMediaUrl(Guid roomId, Guid attachmentId, CancellationToken ct) =>
        Ok(new { url = await messages.GetAttachmentUrlAsync(currentUser.UserId, attachmentId, new Uri($"{Request.Scheme}://{Request.Host}"), ct) });

    [HttpPut("{messageId:guid}")]
    public async Task<IActionResult> Edit(Guid roomId, Guid messageId, [FromBody] UpdateRoomMessageRequest request, CancellationToken ct) =>
        Ok(await messages.EditAsync(currentUser.UserId, messageId, request, ct));

    [HttpDelete("{messageId:guid}")]
    public async Task<IActionResult> Delete(Guid roomId, Guid messageId, CancellationToken ct)
    { await messages.DeleteAsync(currentUser.UserId, messageId, ct); return NoContent(); }

    [HttpPut("{messageId:guid}/reaction")]
    public async Task<IActionResult> SetReaction(Guid roomId, Guid messageId, [FromBody] SetRoomReactionRequest request, CancellationToken ct)
    { await messages.SetReactionAsync(currentUser.UserId, messageId, request.Type, ct); return NoContent(); }

    [HttpDelete("{messageId:guid}/reaction")]
    public async Task<IActionResult> RemoveReaction(Guid roomId, Guid messageId, CancellationToken ct)
    { await messages.SetReactionAsync(currentUser.UserId, messageId, null, ct); return NoContent(); }

    [HttpPut("{messageId:guid}/pin")]
    public async Task<IActionResult> Pin(Guid roomId, Guid messageId, CancellationToken ct)
    { await messages.PinAsync(currentUser.UserId, messageId, true, ct); return NoContent(); }

    [HttpDelete("{messageId:guid}/pin")]
    public async Task<IActionResult> Unpin(Guid roomId, Guid messageId, CancellationToken ct)
    { await messages.PinAsync(currentUser.UserId, messageId, false, ct); return NoContent(); }

    [HttpGet("pins")]
    public async Task<IActionResult> Pins(Guid roomId, CancellationToken ct) => Ok(await messages.GetPinsAsync(currentUser.UserId, roomId, ct));

    [HttpPut("read-state/{messageId:guid}")]
    public async Task<IActionResult> MarkRead(Guid roomId, Guid messageId, CancellationToken ct)
    { await messages.MarkReadAsync(currentUser.UserId, roomId, messageId, ct); return NoContent(); }

    [HttpGet("unread-count")]
    public async Task<IActionResult> Unread(Guid roomId, CancellationToken ct) => Ok(new { count = await messages.UnreadCountAsync(currentUser.UserId, roomId, ct) });

    [HttpGet("search")]
    public async Task<IActionResult> Search(Guid roomId, [FromQuery] string q, [FromQuery] string? before, [FromQuery] int limit = 50, CancellationToken ct = default)
    {
        if (!TryParseCursor(before, out var time, out var id)) return BadRequest(new { message = "The search cursor is invalid." });
        return Ok(await messages.SearchAsync(currentUser.UserId, roomId, q, time, id, limit, ct));
    }

    [HttpPost("{messageId:guid}/restore")]
    public async Task<IActionResult> Restore(Guid roomId, Guid messageId, CancellationToken ct)
    { await messages.RestoreAsync(currentUser.UserId, messageId, ct); return NoContent(); }

    private static bool TryParseCursor(string? cursor, out DateTime? time, out Guid? id)
    {
        time = null; id = null;
        if (string.IsNullOrWhiteSpace(cursor)) return true;
        try
        {
            var parts = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(cursor)).Split('|', 2);
            if (parts.Length != 2) return false;
            time = DateTime.Parse(parts[0], null, System.Globalization.DateTimeStyles.RoundtripKind);
            id = Guid.Parse(parts[1]); return true;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException) { return false; }
    }
}
