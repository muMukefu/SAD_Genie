using Genie.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Data;

/// <summary>
/// 数据库上下文
/// </summary>
public class GenieDbContext : DbContext
{
    public GenieDbContext(DbContextOptions<GenieDbContext> options) : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<DDL> DDLs => Set<DDL>();
    public DbSet<CourseBoard> CourseBoards => Set<CourseBoard>();
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<Comment> Comments => Set<Comment>();
    public DbSet<ReminderLog> ReminderLogs => Set<ReminderLog>();
    public DbSet<ImportHistory> ImportHistories => Set<ImportHistory>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // ===== User =====
        modelBuilder.Entity<User>(e =>
        {
            e.HasIndex(u => u.Email).IsUnique();  // 邮箱唯一
        });

        // ===== Course =====
        modelBuilder.Entity<Course>(e =>
        {
            e.HasOne(c => c.User)
             .WithMany(u => u.Courses)
             .HasForeignKey(c => c.UserId)
             .OnDelete(DeleteBehavior.Cascade);

            // 一个课程对应一个板块（1:1）
            e.HasOne(c => c.CourseBoard)
             .WithOne(cb => cb.Course)
             .HasForeignKey<CourseBoard>(cb => cb.CourseId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        // ===== CourseBoard =====
        modelBuilder.Entity<CourseBoard>(e =>
        {
            e.HasIndex(cb => cb.CourseId).IsUnique();  // CourseId 唯一
        });

        // ===== DDL =====
        modelBuilder.Entity<DDL>(e =>
        {
            e.HasOne(d => d.Course)
             .WithMany(c => c.DDLs)
             .HasForeignKey(d => d.CourseId)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(d => d.User)
             .WithMany()
             .HasForeignKey(d => d.UserId)
             .OnDelete(DeleteBehavior.Restrict);
        });

        // ===== Post =====
        modelBuilder.Entity<Post>(e =>
        {
            e.HasOne(p => p.Board)
             .WithMany(b => b.Posts)
             .HasForeignKey(p => p.BoardId)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(p => p.Author)
             .WithMany(u => u.Posts)
             .HasForeignKey(p => p.AuthorId)
             .OnDelete(DeleteBehavior.Restrict);
        });

        // ===== Comment =====
        modelBuilder.Entity<Comment>(e =>
        {
            e.HasOne(c => c.Post)
             .WithMany(p => p.Comments)
             .HasForeignKey(c => c.PostId)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(c => c.Author)
             .WithMany(u => u.Comments)
             .HasForeignKey(c => c.AuthorId)
             .OnDelete(DeleteBehavior.Restrict);
        });

        // ===== ReminderLog =====
        modelBuilder.Entity<ReminderLog>(e =>
        {
            e.HasOne(r => r.User)
             .WithMany(u => u.ReminderLogs)
             .HasForeignKey(r => r.UserId)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(r => r.Course)
             .WithMany(c => c.ReminderLogs)
             .HasForeignKey(r => r.CourseId)
             .OnDelete(DeleteBehavior.SetNull);

            e.HasOne(r => r.DDL)
             .WithMany(d => d.ReminderLogs)
             .HasForeignKey(r => r.DDLId)
             .OnDelete(DeleteBehavior.SetNull);
        });

        // ===== ImportHistory =====
        modelBuilder.Entity<ImportHistory>(e =>
        {
            e.HasOne(i => i.User)
             .WithMany(u => u.ImportHistories)
             .HasForeignKey(i => i.UserId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        base.OnModelCreating(modelBuilder);
    }
}
