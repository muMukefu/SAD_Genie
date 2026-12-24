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
    public bool? AiReplyDefaultEnabled { get; init; }
    [Range(0, 120), JsonNumberHandling(JsonNumberHandling.Strict)]
    public int? AiReplyDelayMinutes { get; init; }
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

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AiReplyPatch
{
    private bool? enabled;
    private int? delay;
    [JsonIgnore] public bool HasEnabled { get; private set; }
    [JsonIgnore] public bool HasDelay { get; private set; }
    public bool? AiReplyEnabled { get => enabled; init { enabled = value; HasEnabled = true; } }
    [Range(0, 120), JsonNumberHandling(JsonNumberHandling.Strict)]
    public int? AiReplyDelayMinutes { get => delay; init { delay = value; HasDelay = true; } }
}

// #39 和已发布的设置页使用 PascalCase，单独固定此接口的字段名。
public sealed record AiQuotaResponse(
    [property: JsonPropertyName("Limit")] int Limit,
    [property: JsonPropertyName("Used")] int Used,
    [property: JsonPropertyName("Date")] DateOnly Date);

public sealed record AiPreferenceResponse(
    [property: JsonPropertyName("AgentEnabled")] bool AgentEnabled,
    [property: JsonPropertyName("AiReplyDefaultEnabled")] bool AiReplyDefaultEnabled,
    [property: JsonPropertyName("AiReplyDelayMinutes")] int AiReplyDelayMinutes,
    [property: JsonPropertyName("AiProvider")] AiProvider AiProvider,
    [property: JsonPropertyName("AiBaseUrl")] string? AiBaseUrl,
    [property: JsonPropertyName("AiModel")] string? AiModel,
    [property: JsonPropertyName("HasCustomCredential")] bool HasCustomCredential,
    [property: JsonPropertyName("DailyQuota")] AiQuotaResponse DailyQuota);

[ApiController, Authorize, Route("api/users/me")]
public sealed class AiPreferencesController(GenieDbContext db, AiReplyPlanner planner,
    AiCredentials credentials, TimeProvider clock) : ControllerBase
{
    [HttpGet("ai-preference")]
    [ProducesResponseType<AiPreferenceResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var id = User.GetUserId();
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var enabled = planner.Enabled;
        var value = await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => new AiPreferenceResponse(
            enabled, u.AiReplyDefaultEnabled, u.AiReplyDelayMinutes, u.AiProvider, u.AiBaseUrl, u.AiModel,
            u.AiApiKeyCipher != null,
            new AiQuotaResponse(AiReplyGenerator.Limit, u.AiDailyQuotaDate == today ? u.AiDailyQuotaUsed : 0, today)
        )).SingleAsync(ct);
        return Ok(value);
    }

    [HttpPut("ai-preference")]
    public async Task<IActionResult> Put(AiPreferenceRequest request, CancellationToken ct)
    {
        var id = User.GetUserId();
        var user = await db.Users.SingleAsync(u => u.Id == id, ct);
        user.AiProvider = request.AiProvider;
        if (!planner.Enabled || (request.AiReplyDefaultEnabled == null && request.AiReplyDelayMinutes == null))
        {
            await db.SaveChangesAsync(ct);
            return NoContent();
        }

        user.AiReplyDefaultEnabled = request.AiReplyDefaultEnabled ?? user.AiReplyDefaultEnabled;
        user.AiReplyDelayMinutes = request.AiReplyDelayMinutes ?? user.AiReplyDelayMinutes;
        var pending = await db.Posts.Where(p => p.AuthorId == id && !p.HasHumanReply
            && p.Zone == PostZone.QnA && p.AiReplyState != AiReplyState.Answered
            && (p.AiReplyEnabled == null || p.AiReplyDelayMinutes == null)
            && !p.Comments.Any()).ToListAsync(ct);
        return await Save(user, pending, ct);
    }

    [HttpPatch("/api/posts/{postId:guid}/ai-reply")]
    public async Task<IActionResult> Patch(Guid postId, AiReplyPatch patch, CancellationToken ct)
    {
        var post = await db.Posts.Include(p => p.Author).SingleOrDefaultAsync(p => p.Id == postId, ct);
        if (post == null) return NotFound();
        if (post.AuthorId != User.GetUserId()) return Forbid();
        if (!planner.Enabled) return NoContent();
        if (post.AiReplyState == AiReplyState.Answered ||
            await db.Comments.AnyAsync(c => c.PostId == postId && (c.IsAIAnswer || c.IsGenieGuidance), ct))
            return Conflict(new { detail = "Genie 已回复此帖。" });
        if (patch.HasEnabled) post.AiReplyEnabled = patch.AiReplyEnabled;
        if (patch.HasDelay) post.AiReplyDelayMinutes = patch.AiReplyDelayMinutes;
        return await Save(post.Author, [post], ct);
    }

    private async Task<IActionResult> Save(Models.User user, List<Models.Post> posts, CancellationToken ct)
    {
        try { await planner.SaveAsync(user, posts, ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(new { detail = "回复状态已变化，请刷新。" }); }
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
