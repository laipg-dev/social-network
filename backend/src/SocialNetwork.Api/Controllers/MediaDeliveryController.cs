using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SocialNetwork.Application.Common.Storage;

namespace SocialNetwork.Api.Controllers;

[ApiController]
[Route("api/media/{category}/{objectId}")]
public sealed class MediaDeliveryController(IStorageService storage) : ControllerBase
{
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> Get(string category, string objectId, [FromQuery] long expires, [FromQuery] string token, CancellationToken cancellationToken)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(category, "^[a-z0-9-]{1,32}$") || !Guid.TryParseExact(objectId, "N", out _))
            return NotFound();
        try
        {
            var stream = await storage.OpenSignedReadAsync($"{category}/{objectId}", expires, token, cancellationToken);
            try
            {
                var metadata = await storage.GetMetadataAsync($"{category}/{objectId}", cancellationToken);
                var contentType = System.Net.Http.Headers.MediaTypeHeaderValue.TryParse(metadata?.ContentType, out var parsed)
                    ? parsed.MediaType ?? "application/octet-stream"
                    : "application/octet-stream";
                return File(stream, contentType, enableRangeProcessing: true);
            }
            catch
            {
                await stream.DisposeAsync();
                throw;
            }
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
        catch (FileNotFoundException)
        {
            return NotFound();
        }
        catch (ArgumentException)
        {
            return NotFound();
        }
    }
}
