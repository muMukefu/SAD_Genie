using Genie.Api.Data;
using Genie.Api.Enums;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services.Genie;

public sealed class GenieAgentSweepJob(GenieDbContext db, IBackgroundJobClient jobs, TimeProvider clock,
    IConfiguration configuration)
{
    internal bool Enabled => GenieAgentJob.IsEnabled(configuration);

    private const int ExamWeekWaitMinutes = 15;
    private const int HighPriorityWaitMinutes = 10;
    private const int MaxPostsPerSweep = 10;

    [DisableConcurrentExecution("genie-agent-sweep", 30)]
    public async Task SweepAsync(CancellationToken cancellationToken)
    {
        if (!Enabled) return;
        var now = clock.GetUtcNow();
        // Post.CreatedAt 按服务端本地时间保存；待办使用带偏移的时间。
        var localNow = TimeZoneInfo.ConvertTime(now, clock.LocalTimeZone).DateTime;
        var candidates = await GenieAgentJob.EligiblePosts(db)
            .Where(post => post.CreatedAt <= localNow)
            .OrderBy(post => post.CreatedAt)
            .ThenBy(post => post.Id)
            .Select(post => new { post.Id, post.AuthorId, post.CreatedAt, post.Author.IsExamWeek, post.AiPlanId, post.AiReplyDueAt,
                Delay = post.AiReplyDelayMinutes ?? post.Author.AiReplyDelayMinutes })
            .ToListAsync(cancellationToken);
        if (candidates.Count == 0)
            return;

        var authorsNeedingCheck = candidates.Where(post => post.CreatedAt.AddMinutes(post.Delay) > localNow)
            .Select(post => post.AuthorId)
            .Distinct()
            .ToArray();
        var dueTodos = await GetUpcomingWaitTimesAsync(authorsNeedingCheck, now, cancellationToken);

        var enqueued = 0;
        foreach (var post in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var wait = Wait(post.Delay, post.IsExamWeek, dueTodos.GetValueOrDefault(post.AuthorId, 120));
            if (post.CreatedAt.AddMinutes(wait) > localNow && !(post.AiReplyDueAt <= localNow))
                continue;

            jobs.Enqueue<GenieAgentJob>(agent => agent.RunAsync(post.Id, post.AiPlanId, CancellationToken.None));
            if (++enqueued == MaxPostsPerSweep)
                break;
        }
    }

    internal static int Wait(int delay, bool exam, int todo) =>
        Math.Min(delay, Math.Min(exam ? ExamWeekWaitMinutes : 120, todo));

    internal async Task<Dictionary<Guid, int>> GetUpcomingWaitTimesAsync(Guid[] authorIds, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (authorIds.Length == 0)
            return new Dictionary<Guid, int>();

        var todos = db.Todos.AsNoTracking().Where(todo => todo.Status == TodoStatus.Published
            && (todo.Priority == TodoPriority.High || todo.Type == TodoType.Exam
                || todo.Type == TodoType.Assignment || todo.Type == TodoType.Defense));

        var personal = from todo in todos
                       where todo.Scope == EventScope.Personal && todo.OwnerUserId.HasValue
                           && authorIds.Contains(todo.OwnerUserId.Value)
                       select new { UserId = todo.OwnerUserId!.Value, At = todo.DueTime ?? todo.StartTime, todo.Priority };
        var course = from enrollment in db.Enrollments.AsNoTracking()
                     join todo in todos on (Guid?)enrollment.CourseOfferingId equals todo.CourseOfferingId
                     where enrollment.IsConfirmed && enrollment.Status == EnrollmentStatus.Active && authorIds.Contains(enrollment.UserId)
                         && todo.Scope == EventScope.Course
                     select new { enrollment.UserId, At = todo.DueTime ?? todo.StartTime, todo.Priority };

        // SQLite 的 DateTimeOffset 不支持可靠的时间范围比较，在内存按绝对时间筛选。
        var items = await personal.Concat(course).ToListAsync(cancellationToken);
        var horizon = now.AddHours(24);
        return items.Where(todo => todo.At is DateTimeOffset at && at >= now && at <= horizon)
            .GroupBy(todo => todo.UserId)
            .ToDictionary(group => group.Key, group => group.Any(todo => todo.Priority == TodoPriority.High)
                ? HighPriorityWaitMinutes : ExamWeekWaitMinutes);
    }
}
