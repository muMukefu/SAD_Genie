using Genie.Api.Data;
using Genie.Api.Enums;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services.Genie;

public sealed class AiReplyGenerator(GenieDbContext db, TimeProvider clock, AiCredentials credentials,
    CustomAiClient custom, IConfiguration config)
{
    public const int Limit = 50;
    private DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    internal Task<bool> ExhaustedAsync(Guid id, bool schoolEnabled, CancellationToken ct)
    {
        var today = Today;
        return db.Users.AnyAsync(u => u.Id == id && u.AiDailyQuotaDate == today && u.AiDailyQuotaUsed >= Limit
            && (schoolEnabled || (u.AiProvider == AiProvider.Custom && u.AiApiKeyCipher != null)), ct);
    }

    // 一次有证据的外部生成（含回退）计一个名额，跨日首次调用原子清零并扣减。
    internal static async Task<bool> ReserveAsync(GenieDbContext db, Guid id, DateOnly today, CancellationToken ct)
    {
        return await db.Users.Where(u => u.Id == id &&
                (u.AiDailyQuotaDate != today || u.AiDailyQuotaUsed < Limit))
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.AiDailyQuotaUsed, u => u.AiDailyQuotaDate == today ? u.AiDailyQuotaUsed + 1 : 1)
                .SetProperty(u => u.AiDailyQuotaDate, today), ct) == 1;
    }

    internal async Task<(GeneratedAnswer Answer, string Model, string? Warning)> GenerateAsync(
        Guid id, string question, RetrievedPost[] evidence, IAnswerGenerator school, Models.GenieAgentRun run,
        CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == id, ct);
        var useCustom = user.AiProvider == AiProvider.Custom && user.AiApiKeyCipher != null;
        string? warning = null;
        if (useCustom || school.UsesExternalModel)
        {
            if (!await ReserveAsync(db, id, Today, ct))
                warning = "今日 AI 配额已用完，已使用本地抽取。";
            else
            {
                run.ModelAttempted = true;
                if (useCustom)
                {
                    try
                    {
                        var key = credentials.Key(user);
                        var response = await custom.ChatAsync(user.AiBaseUrl!, user.AiModel!, key,
                            ExternalGenieAnswerGenerator.Instructions,
                            ExternalGenieAnswerGenerator.Input(question, evidence), false, ct);
                        var parsed = ExternalGenieAnswerGenerator.Parse(response.Text, evidence);
                        if (parsed.Answer.Length > 0 && !parsed.Answer.Contains(key)) return (parsed, user.AiModel!, null);
                        warning = response.Error ?? "自备模型未返回有效引用。";
                    }
                    catch (System.Security.Cryptography.CryptographicException)
                    {
                        warning = "自备凭据不可用，请重新保存。";
                    }
                }
                if (school.UsesExternalModel)
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(Math.Clamp(config.GetValue("Genie:AgentGenerationTimeoutMs", 8000), 1, 8000));
                    try
                    {
                        var result = await school.GenerateAsync(question, evidence, timeout.Token).WaitAsync(timeout.Token);
                        if (!string.IsNullOrWhiteSpace(result.Answer) &&
                            evidence.Count(e => result.CitedPostIds?.Contains(e.PostId) == true) >= 2)
                            return (result, config["Genie:Model:ChatDeployment"] ?? "School", warning);
                        warning += "学校模型未返回有效引用。";
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested) { warning += "学校模型超时。"; }
                    catch (Exception ex) when (ex is HttpRequestException or IOException or System.Text.Json.JsonException)
                    {
                        warning += "学校模型不可用。";
                    }
                }
            }
        }
        IAnswerGenerator local = school.UsesExternalModel ? new ExtractiveAnswerGenerator() : school;
        return (await local.GenerateAsync(question, evidence, ct), "L1", warning);
    }
}
