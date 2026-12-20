using System.Security.Cryptography;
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

    // 一次外部生成（含失败后的本地兜底）计一个名额，跨日首次调用原子清零并扣减。
    internal static async Task<bool> ReserveAsync(GenieDbContext db, Guid id, DateOnly today, CancellationToken ct)
    {
        return await db.Users.Where(u => u.Id == id &&
                (u.AiDailyQuotaDate != today || u.AiDailyQuotaUsed < Limit))
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.AiDailyQuotaUsed, u => u.AiDailyQuotaDate == today ? u.AiDailyQuotaUsed + 1 : 1)
                .SetProperty(u => u.AiDailyQuotaDate, today), ct) == 1;
    }

    // 严格按用户设置的提供者调用一次：自备 API 与学校 API 之间不互相回退。
    // 置信度不参与是否调用的判断，只有调用失败（未配置/超时/报错）才回退本地抽取并标注“本地兜底”。
    internal async Task<(GeneratedAnswer Answer, string Model, string? Warning)> GenerateAsync(
        Guid id, string question, RetrievedPost[] evidence, IAnswerGenerator school, Models.GenieAgentRun run,
        CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == id, ct);
        var useCustom = user.AiProvider == AiProvider.Custom;
        if (!useCustom && !school.UsesExternalModel)
            return (await LocalAsync(school, question, evidence, ct), "L1", null);
        if (useCustom && !CustomReady(user))
            return (await LocalAsync(school, question, evidence, ct), "L1", Fallback("自备模型尚未配置"));
        if (!await ReserveAsync(db, id, Today, ct))
            return (await LocalAsync(school, question, evidence, ct), "L1", Fallback("今日 AI 配额已用完"));

        run.ModelAttempted = true;
        var (answer, model, failure) = useCustom
            ? await CallCustomAsync(user, question, evidence, ct)
            : await CallSchoolAsync(question, evidence, school, ct);
        return answer is not null
            ? (answer, model, null)
            : (await LocalAsync(school, question, evidence, ct), "L1", Fallback(failure ?? "模型未返回有效回答"));
    }

    internal static bool CustomReady(Models.User user) => user.AiApiKeyCipher != null
        && !string.IsNullOrWhiteSpace(user.AiBaseUrl) && !string.IsNullOrWhiteSpace(user.AiModel);

    private static string Fallback(string reason) => $"{reason}，已使用本地兜底。";

    private static IAnswerGenerator Local(IAnswerGenerator school) =>
        school.UsesExternalModel ? new ExtractiveAnswerGenerator() : school;

    private static Task<GeneratedAnswer> LocalAsync(IAnswerGenerator school, string question,
        RetrievedPost[] evidence, CancellationToken ct) => Local(school).GenerateAsync(question, evidence, ct);

    private async Task<(GeneratedAnswer? Answer, string Model, string? Failure)> CallCustomAsync(
        Models.User user, string question, RetrievedPost[] evidence, CancellationToken ct)
    {
        try
        {
            var key = credentials.Key(user);
            var response = await custom.ChatAsync(user.AiBaseUrl!, user.AiModel!, key,
                ExternalGenieAnswerGenerator.InstructionsFor(evidence.Length),
                ExternalGenieAnswerGenerator.Input(question, evidence), false, ct);
            var parsed = ExternalGenieAnswerGenerator.Parse(response.Text, evidence);
            return parsed.Answer.Length > 0 && !parsed.Answer.Contains(key)
                ? (parsed, user.AiModel!, null)
                : (null, "L1", response.Error ?? "自备模型未返回有效回答");
        }
        catch (CryptographicException)
        {
            return (null, "L1", "自备凭据不可用，请重新保存");
        }
    }

    private async Task<(GeneratedAnswer? Answer, string Model, string? Failure)> CallSchoolAsync(
        string question, RetrievedPost[] evidence, IAnswerGenerator school, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Math.Clamp(config.GetValue("Genie:AgentGenerationTimeoutMs", 8000), 1, 8000));
        try
        {
            var result = await school.GenerateAsync(question, evidence, timeout.Token).WaitAsync(timeout.Token);
            return string.IsNullOrWhiteSpace(result.Answer)
                ? (null, "L1", "学校模型未返回有效回答")
                : (result, config["Genie:Model:ChatDeployment"] ?? "School", null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (null, "L1", "学校模型超时");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or System.Text.Json.JsonException)
        {
            return (null, "L1", "学校模型不可用");
        }
    }
}
