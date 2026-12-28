using Genie.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services.Genie;

/// <summary>搜索摘要与 Genie 问答共用的模型可用性检查和每日配额。</summary>
internal static class AiModelUsage
{
    public const int Limit = 50;

    internal static bool CustomReady(Models.User user) => user.AiApiKeyCipher != null
        && !string.IsNullOrWhiteSpace(user.AiBaseUrl) && !string.IsNullOrWhiteSpace(user.AiModel);

    // 一次外部生成（含失败后的本地兜底）计一个名额，跨日首次调用原子清零并扣减。
    internal static async Task<bool> ReserveAsync(GenieDbContext db, Guid id, DateOnly today, CancellationToken ct)
    {
        return await db.Users.Where(u => u.Id == id &&
                (u.AiDailyQuotaDate != today || u.AiDailyQuotaUsed < Limit))
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.AiDailyQuotaUsed, u => u.AiDailyQuotaDate == today ? u.AiDailyQuotaUsed + 1 : 1)
                .SetProperty(u => u.AiDailyQuotaDate, today), ct) == 1;
    }
}
