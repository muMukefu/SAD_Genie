using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;

namespace Genie.Api.Services.Search;

// 进程内共享摘要。只保存结果和等待信号，不持有请求作用域内的 DbContext。
public sealed class SearchSummaryCache(IMemoryCache cache)
{
    private readonly ConcurrentDictionary<string, TaskCompletionSource<string?>> pending = new();

    internal async Task<string?> GetOrCreateAsync(string key, Func<Task<string?>> generate, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (cache.TryGetValue(key, out string? hit)) return hit;

        var owner = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var current = pending.GetOrAdd(key, owner);
        if (current != owner) return await current.Task.WaitAsync(ct);

        string? result = null;
        try
        {
            // 首次查缓存与取得生成权之间，上一请求可能刚写完缓存。
            if (!cache.TryGetValue(key, out result))
            {
                result = await generate();
                if (result != null) cache.Set(key, result, TimeSpan.FromMinutes(10));
            }
            return result;
        }
        finally
        {
            // 先唤醒等待者再移除生成权：成功时摘要已写入缓存，等待者直接复用结果；
            // 失败或取消时也能立刻拿到 null，不会在移除与唤醒的间隙触发重复生成。
            // 首请求取消或失败时，其他请求仍可返回帖子，下一次搜索可重试。
            owner.TrySetResult(result);
            pending.TryRemove(key, out _);
        }
    }
}
