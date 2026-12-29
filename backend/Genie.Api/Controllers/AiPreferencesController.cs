using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Genie.Api.Data;
using Genie.Api.Enums;
using Genie.Api.Extensions;
using Genie.Api.Services.Genie;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Controllers;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AiPreferenceRequest
{
    [EnumDataType(typeof(AiProvider))]
    public required AiProvider AiProvider { get; init; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AiCredentialRequest
{
    [Required, MaxLength(512)] public required string BaseUrl { get; init; }
    [Required, MaxLength(128)] public required string Model { get; init; }
    [Required, MaxLength(2048)] public required string ApiKey { get; init; }
}

// #39 和已发布的设置页使用 PascalCase，单独固定此接口的字段名。
public sealed record AiQuotaResponse(
    [property: JsonPropertyName("Limit")] int Limit,
    [property: JsonPropertyName("Used")] int Used,
    [property: JsonPropertyName("Date")] DateOnly Date);

public sealed record AiPreferenceResponse(
    [property: JsonPropertyName("AiProvider")] AiProvider AiProvider,
    [property: JsonPropertyName("AiBaseUrl")] string? AiBaseUrl,
    [property: JsonPropertyName("AiModel")] string? AiModel,
    [property: JsonPropertyName("HasCustomCredential")] bool HasCustomCredential,
    [property: JsonPropertyName("DailyQuota")] AiQuotaResponse DailyQuota);

[ApiController, Authorize, Route("api/users/me")]
public sealed class AiPreferencesController(GenieDbContext db,
    AiCredentials credentials, TimeProvider clock) : ControllerBase
{
    [HttpGet("ai-preference")]
    [ProducesResponseType<AiPreferenceResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var id = User.GetUserId();
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var value = await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => new AiPreferenceResponse(
            u.AiProvider, u.AiBaseUrl, u.AiModel,
            u.AiApiKeyCipher != null,
            new AiQuotaResponse(AiModelUsage.Limit, u.AiDailyQuotaDate == today ? u.AiDailyQuotaUsed : 0, today)
        )).SingleAsync(ct);
        return Ok(value);
    }

    [HttpPut("ai-preference")]
    public async Task<IActionResult> Put(AiPreferenceRequest request, CancellationToken ct)
    {
        var id = User.GetUserId();
        var user = await db.Users.SingleAsync(u => u.Id == id, ct);
        user.AiProvider = request.AiProvider;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("ai-credential")]
    public async Task<IActionResult> Store(AiCredentialRequest input, CancellationToken ct)
    {
        var error = await credentials.SaveAsync(User.GetUserId(), input, ct);
        return error == null ? NoContent() : BadRequest(new { detail = error });
    }

    [HttpDelete("ai-credential")]
    public async Task<IActionResult> Delete(CancellationToken ct)
    {
        var id = User.GetUserId();
        await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.AiApiKeyCipher, (string?)null)
            .SetProperty(u => u.AiBaseUrl, (string?)null)
            .SetProperty(u => u.AiModel, (string?)null)
            .SetProperty(u => u.AiProvider, AiProvider.School), ct);
        return NoContent();
    }
}
