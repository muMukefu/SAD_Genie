using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Genie.Api.Models;

/// <summary>
/// 共享课程板块（与 CourseOffering 1:1）
/// </summary>
public class CourseBoard
{
    [Key]
    public Guid Id { get; set; }

    [ForeignKey(nameof(CourseOffering))]
    public Guid CourseOfferingId { get; set; }

    /// <summary>
    /// 板块名（默认取课程名）
    /// </summary>
    [Required]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    // 导航属性
    public CourseOffering CourseOffering { get; set; } = null!;
    public ICollection<Post> Posts { get; set; } = new List<Post>();
}
