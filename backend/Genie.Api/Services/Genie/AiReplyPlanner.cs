using Genie.Api.Data;
using Genie.Api.Enums;
using Genie.Api.Models;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services.Genie;

public sealed class AiReplyPlanner(GenieDbContext db, GenieAgentSweepJob sweep, IBackgroundJobClient jobs,
    TimeProvider clock, ILogger<AiReplyPlanner> logger)
{
    internal bool Enabled => sweep.Enabled;

    public async Task SaveAsync(User user, IReadOnlyList<Post> posts, CancellationToken ct)
    {
        if (!Enabled)
        {
            foreach (var post in posts)
            {
                post.AiReplyState = AiReplyState.Skipped;
                post.AiReplySkipReason = "Disabled";
                post.AiReplyEnabled = null;
                post.AiReplyDelayMinutes = null;
                post.AiReplyDueAt = null;
                post.AiJobId = null;
            }
            await db.SaveChangesAsync(ct);
            return;
        }

        var upcoming = await sweep.GetUpcomingWaitTimesAsync([user.Id], clock.GetUtcNow(), ct);
        var oldJobs = posts.Select(p => p.AiJobId).ToArray();
        foreach (var post in posts)
        {
            post.AiPlanId = Guid.NewGuid();
            post.AiJobId = null;
            post.AiReplySkipReason = post.Zone != PostZone.QnA ? "NonQnA"
                : post.HasHumanReply ? "HumanReply"
                : !(post.AiReplyEnabled ?? user.AiReplyDefaultEnabled) ? "Disabled" : null;
            var wait = GenieAgentSweepJob.Wait(post.AiReplyDelayMinutes ?? user.AiReplyDelayMinutes,
                user.IsExamWeek, upcoming.GetValueOrDefault(user.Id, 120));
            post.AiReplyState = post.AiReplySkipReason == null ? AiReplyState.Waiting : AiReplyState.Skipped;
            post.AiReplyDueAt = post.AiReplyState == AiReplyState.Waiting ? post.CreatedAt.AddMinutes(wait) : null;
        }
        // 先原子保存偏好和版本，再发布任务。即使取消失败，旧版本也不能写入评论。
        await db.SaveChangesAsync(ct);
        foreach (var job in oldJobs) Cancel(job);
        await ScheduleAsync(posts, ct);
    }

    // 内存 Hangfire 重启后任务丢失，原数字 ID 还可能被新任务复用。
    // 只恢复曾由本功能排过的任务，保留原到期时间，历史帖由扫描分批处理。
    public async Task RestoreInMemoryQueueAsync(CancellationToken ct)
    {
        if (!Enabled) return;
        await db.Posts.Where(p => p.AiJobId != null)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.AiJobId, (string?)null), ct);
        var pending = await GenieAgentJob.EligiblePosts(db)
            .Where(p => p.AiPlanId != Guid.Empty && p.AiReplyDueAt != null)
            .OrderBy(p => p.AiReplyDueAt).ToListAsync(ct);
        await ScheduleAsync(pending, ct);
    }

    private async Task ScheduleAsync(IReadOnlyList<Post> posts, CancellationToken ct)
    {
        foreach (var post in posts)
        {
            if (post.AiReplyDueAt is not DateTime due) continue;
            try
            {
                var delay = due - clock.GetLocalNow().DateTime;
                var id = delay <= TimeSpan.Zero
                    ? jobs.Enqueue<GenieAgentJob>(j => j.RunAsync(post.Id, post.AiPlanId, CancellationToken.None))
                    : jobs.Schedule<GenieAgentJob>(j => j.RunAsync(post.Id, post.AiPlanId, CancellationToken.None), delay);
                var saved = await db.Posts.Where(p => p.Id == post.Id && p.AiPlanId == post.AiPlanId
                        && p.AiReplyState == AiReplyState.Waiting)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.AiJobId, id), ct);
                if (saved == 0) Cancel(id);
                else
                {
                    var property = db.Entry(post).Property(p => p.AiJobId);
                    property.CurrentValue = id;
                    property.OriginalValue = id;
                    property.IsModified = false;
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("AI 任务未能登记，等待扫描补偿 {PostId}", post.Id);
            }
        }
    }

    public void Cancel(string? id)
    {
        if (!Enabled || id == null) return;
        try { jobs.Delete(id); }
        catch (Exception) { logger.LogWarning("旧 AI 任务取消失败，执行时将校验版本"); }
    }
}
