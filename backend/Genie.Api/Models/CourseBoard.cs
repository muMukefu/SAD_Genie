using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Genie.Api.Models;

/// <summary>
/// 课程板块（课程确认时自动生成，与 Course 1:1）
/// </summary>
public class CourseBoard
{
    [Key]
    public Guid Id { get; set; }

    [ForeignKey(nameof(Course))]
    public Guid CourseId { get; set; }

    /// <summary>
    /// 板块名（默认取课程名）
    /// </summary>
    [Required]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    // 导航属性
    public Course Course { get; set; } = null!;
    public ICollection<Post> Posts { get; set; } = new List<Post>();
}
