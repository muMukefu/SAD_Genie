using Genie.Api.Enums;
using Genie.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Data;

public class GenieDbContext : DbContext
{
    protected GenieDbContext(DbContextOptions options) : base(options) { }
    public GenieDbContext(DbContextOptions<GenieDbContext> options) : base(options) { }

    public DbSet<DeepSeekBudget> DeepSeekBudgets => Set<DeepSeekBudget>();
    public DbSet<User> Users => Set<User>();
    public DbSet<ForumReport> ForumReports => Set<ForumReport>();
    public DbSet<AdminAction> AdminActions => Set<AdminAction>();
    public DbSet<CourseOffering> CourseOfferings => Set<CourseOffering>();
    public DbSet<Enrollment> Enrollments => Set<Enrollment>();
    public DbSet<CourseSchedule> CourseSchedules => Set<CourseSchedule>();
    public DbSet<Todo> Todos => Set<Todo>();
    public DbSet<EventSubscription> EventSubscriptions => Set<EventSubscription>();
    public DbSet<ReminderRule> ReminderRules => Set<ReminderRule>();
    public DbSet<ClassReminderDelivery> ClassReminderDeliveries => Set<ClassReminderDelivery>();
    public DbSet<ReminderDelivery> ReminderDeliveries => Set<ReminderDelivery>();
    public DbSet<CourseBoard> CourseBoards => Set<CourseBoard>();
    public DbSet<CourseFollow> CourseFollows => Set<CourseFollow>();
    public DbSet<PostHighlight> PostHighlights => Set<PostHighlight>();
    public DbSet<ForumActivity> ForumActivities => Set<ForumActivity>();
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<PostFavorite> PostFavorites => Set<PostFavorite>();
    public DbSet<PostLike> PostLikes => Set<PostLike>();
    public DbSet<Comment> Comments => Set<Comment>();

    // 历史 AI 评论仍存档，交流区的回复数和热度只统计可见的人工回复。
    internal IQueryable<Comment> VisibleReplies => Comments.Where(c =>
        !c.IsHidden && !c.IsAIAnswer && !c.IsGenieGuidance && c.NegativeCount < 2
        && c.AuthorType != AuthorType.Ai && c.AuthorType != AuthorType.Guidance);

    // 楼层列表保留删除占位，正文查询和互动只能使用有效评论。
    internal IQueryable<Comment> ActiveComments => VisibleReplies.Where(c => !c.IsDeleted && c.AuthorId != null);

    public DbSet<GenieCommentFeedback> GenieCommentFeedbacks => Set<GenieCommentFeedback>();
    public DbSet<GenieAgentRun> GenieAgentRuns => Set<GenieAgentRun>();
    public DbSet<ImportHistory> ImportHistories => Set<ImportHistory>();
    public DbSet<QueryLog> QueryLogs => Set<QueryLog>();
    public DbSet<TermCalendar> TermCalendars => Set<TermCalendar>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DeepSeekBudget>().HasData(new DeepSeekBudget { Id = 1 });
        modelBuilder.Entity<ForumReport>(entity =>
        {
            entity.HasIndex(r => new { r.State, r.CreatedUtc });
            entity.HasIndex(r => new { r.ReporterId, r.PostId }).IsUnique().HasFilter(Database.IsNpgsql() ? "\"CommentId\" IS NULL" : "CommentId IS NULL");
            entity.HasIndex(r => new { r.ReporterId, r.CommentId }).IsUnique().HasFilter(Database.IsNpgsql() ? "\"CommentId\" IS NOT NULL" : "CommentId IS NOT NULL");
        });
        modelBuilder.Entity<User>(entity =>
        {
            entity.Property(user => user.InAppRemindersEnabled).HasDefaultValue(true).HasSentinel(true);
            entity.Property(user => user.LocalNotificationsEnabled).HasDefaultValue(true).HasSentinel(true);
            entity.Property(user => user.ClassReminderOffsetMinutes).HasDefaultValue(15);
            entity.Property(user => user.ClassReminderChannel).HasDefaultValue(ReminderChannel.InApp).HasSentinel(ReminderChannel.InApp);
            entity.HasIndex(user => user.Email).IsUnique();
            entity.HasIndex(user => user.StudentId).IsUnique().HasFilter(Database.IsNpgsql() ? "\"StudentId\" IS NOT NULL" : "StudentId IS NOT NULL");
        });

        modelBuilder.Entity<CourseOffering>(entity =>
        {
            entity.Property(course => course.Status)
                .HasDefaultValue(CourseStatus.Confirmed)
                .HasSentinel((CourseStatus)(-1));
            entity.Property(c => c.Code).IsRequired();
            entity.HasIndex(c => c.Code).IsUnique();
            entity.HasMany(c => c.OfficialSlots).WithOne().HasForeignKey(s => s.CourseOfferingId);
            entity.HasOne(course => course.CourseBoard)
                .WithOne(board => board.CourseOffering)
                .HasForeignKey<CourseBoard>(board => board.CourseOfferingId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OfficialSlot>().HasIndex(s => new
            { s.CourseOfferingId, s.Week, s.DayOfWeek, s.StartPeriod, s.EndPeriod }).IsUnique();
        modelBuilder.Entity<Enrollment>().HasOne(e => e.Snapshot).WithOne()
            .HasForeignKey<ImportSnapshot>(s => s.EnrollmentId);
        modelBuilder.Entity<Todo>().HasOne(t => t.LinkedEnrollment).WithMany()
            .HasForeignKey(t => t.LinkedEnrollmentId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Todo>().HasQueryFilter(t => !t.IsDeleted);

        modelBuilder.Entity<Enrollment>(entity =>
        {
            entity.HasIndex(enrollment => new { enrollment.UserId, enrollment.CourseOfferingId }).IsUnique();
            entity.HasOne(enrollment => enrollment.User)
                .WithMany(user => user.Enrollments)
                .HasForeignKey(enrollment => enrollment.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(enrollment => enrollment.CourseOffering)
                .WithMany(course => course.Enrollments)
                .HasForeignKey(enrollment => enrollment.CourseOfferingId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CourseSchedule>(entity =>
        {
            entity.HasQueryFilter(s => !s.IsDeleted);
            entity.HasIndex(s => new { s.EnrollmentId, s.DayOfWeek, s.StartPeriod });
            entity.HasOne(schedule => schedule.Enrollment)
                .WithMany(course => course.Schedules)
                .HasForeignKey(schedule => schedule.EnrollmentId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Todo>(entity =>
        {
            entity.HasIndex(campusEvent => new { campusEvent.Type, campusEvent.StartTime, campusEvent.DueTime });
            entity.HasIndex(campusEvent => campusEvent.CourseOfferingId);
            entity.HasIndex(campusEvent => campusEvent.OwnerUserId);
            entity.HasOne(campusEvent => campusEvent.CourseOffering)
                .WithMany(course => course.Events)
                .HasForeignKey(campusEvent => campusEvent.CourseOfferingId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(campusEvent => campusEvent.Owner)
                .WithMany(user => user.OwnedEvents)
                .HasForeignKey(campusEvent => campusEvent.OwnerUserId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(campusEvent => campusEvent.CreatedBy)
                .WithMany(user => user.CreatedEvents)
                .HasForeignKey(campusEvent => campusEvent.CreatedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<EventSubscription>(entity =>
        {
            entity.HasIndex(subscription => new { subscription.EventId, subscription.UserId }).IsUnique();
            entity.HasOne(subscription => subscription.Event)
                .WithMany(campusEvent => campusEvent.Subscriptions)
                .HasForeignKey(subscription => subscription.EventId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(subscription => subscription.User)
                .WithMany(user => user.EventSubscriptions)
                .HasForeignKey(subscription => subscription.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ReminderRule>(entity =>
        {
            entity.HasIndex(rule => new { rule.UserId, rule.Type, rule.OffsetMinutes, rule.Channel }).IsUnique();
            entity.HasOne(rule => rule.User)
                .WithMany(user => user.ReminderRules)
                .HasForeignKey(rule => rule.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ReminderDelivery>(entity =>
        {
            entity.HasIndex(delivery => new { delivery.EventId, delivery.UserId, delivery.ScheduledTime, delivery.Channel }).IsUnique();
            entity.HasOne(delivery => delivery.Event)
                .WithMany(campusEvent => campusEvent.ReminderDeliveries)
                .HasForeignKey(delivery => delivery.EventId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(delivery => delivery.User)
                .WithMany(user => user.ReminderDeliveries)
                .HasForeignKey(delivery => delivery.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(delivery => delivery.ReminderRule)
                .WithMany()
                .HasForeignKey(delivery => delivery.ReminderRuleId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ClassReminderDelivery>(entity =>
        {
            entity.HasIndex(item => new { item.ScheduleId, item.UserId, item.ClassStartTime, item.Channel }).IsUnique();
            entity.HasOne(item => item.Schedule).WithMany().HasForeignKey(item => item.ScheduleId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.User).WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CourseBoard>(entity =>
        {
            entity.HasIndex(board => board.CourseOfferingId).IsUnique();
        });

        modelBuilder.Entity<CourseFollow>(entity =>
        {
            entity.HasKey(f => new { f.UserId, f.CourseOfferingId });
            entity.HasOne<User>().WithMany().HasForeignKey(f => f.UserId);
            entity.HasOne<CourseOffering>().WithMany().HasForeignKey(f => f.CourseOfferingId);
        });
        modelBuilder.Entity<PostHighlight>(entity =>
        {
            entity.HasKey(h => h.PostId);
            entity.HasOne<Post>().WithOne(p => p.Highlight).HasForeignKey<PostHighlight>(h => h.PostId);
        });
        modelBuilder.Entity<ForumActivity>(entity =>
        {
            entity.HasIndex(a => new { a.PostId, a.ReadAt, a.CreatedAt });
            entity.HasIndex(a => new { a.RecipientId, a.CreatedAt, a.Id });
            entity.HasOne(a => a.Comment).WithMany().HasForeignKey(a => a.CommentId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<PostCourseTag>(entity =>
        {
            entity.HasKey(t => new { t.PostId, t.CourseOfferingId });
            entity.HasIndex(t => new { t.CourseOfferingId, t.PostId });
            entity.HasOne(t => t.CourseOffering).WithMany().HasForeignKey(t => t.CourseOfferingId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Post>(entity =>
        {
            entity.HasIndex(p => new { p.BoardId, p.CreatedAt, p.Id });
            entity.HasOne(post => post.Board)
                .WithMany(board => board.Posts)
                .HasForeignKey(post => post.BoardId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(post => post.Author)
                .WithMany(user => user.Posts)
                .HasForeignKey(post => post.AuthorId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PostLike>(entity =>
        {
            // 同一用户对同一帖子只存一条：幂等点赞/取消的基础。
            entity.HasKey(like => new { like.UserId, like.PostId });
            entity.HasIndex(like => like.PostId);
            entity.HasOne(like => like.User)
                .WithMany()
                .HasForeignKey(like => like.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(like => like.Post)
                .WithMany(post => post.Likes)
                .HasForeignKey(like => like.PostId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PostFavorite>(entity =>
        {
            entity.HasKey(item => new { item.UserId, item.PostId });
            entity.HasIndex(item => item.PostId);
            entity.HasOne(item => item.User).WithMany().HasForeignKey(item => item.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(item => item.Post).WithMany().HasForeignKey(item => item.PostId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Comment>(entity =>
        {
            entity.HasIndex(comment => comment.PostId);
            entity.HasIndex(comment => new { comment.PostId, comment.ParentId, comment.CreatedAt });
            entity.HasIndex(comment => new { comment.PostId, comment.IsGenieGuidance }, "IX_Comments_PostId_Genie")
                .IsUnique()
                .HasFilter("\"IsAIAnswer\" OR \"IsGenieGuidance\"");

            entity.HasOne(comment => comment.Post)
                .WithMany(post => post.Comments)
                .HasForeignKey(comment => comment.PostId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(comment => comment.Author)
                .WithMany(user => user.Comments)
                .HasForeignKey(comment => comment.AuthorId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<GenieCommentFeedback>(entity =>
        {
            // 点踩和举报共用同一个键，同一用户的重试或换类型提交只计一次。
            entity.HasKey(feedback => new { feedback.CommentId, feedback.UserId });
            entity.HasOne<Comment>().WithMany().HasForeignKey(feedback => feedback.CommentId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<User>().WithMany().HasForeignKey(feedback => feedback.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<GenieAgentRun>().HasIndex(run => run.StartedAtUtc);

        modelBuilder.Entity<ImportHistory>(entity =>
        {
            entity.HasOne(history => history.User)
                .WithMany(user => user.ImportHistories)
                .HasForeignKey(history => history.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<QueryLog>(entity =>
        {
            entity.HasIndex(log => new { log.UserId, log.CreatedAt });
            entity.HasOne(log => log.User)
                .WithMany(user => user.QueryLogs)
                .HasForeignKey(log => log.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 每个用户每个学期只有一个教学周锚点
        modelBuilder.Entity<TermCalendar>(entity =>
        {
            entity.HasIndex(calendar => new { calendar.UserId, calendar.AcademicYear, calendar.Semester })
                .IsUnique();
            entity.HasOne(calendar => calendar.User)
                .WithMany()
                .HasForeignKey(calendar => calendar.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
