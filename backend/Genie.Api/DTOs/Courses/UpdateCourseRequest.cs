using System.ComponentModel.DataAnnotations;

namespace Genie.Api.DTOs.Courses;

/// <summary>
/// 更新课程（部分更新）：所有字段可选，null 或空白表示不修改。
/// 仅已选课成员可更新。
/// </summary>
public class UpdateCourseRequest
{
    private string? _teacherNote;
    [System.Text.Json.Serialization.JsonIgnore] public bool HasTeacherNote { get; private set; }
    public string? TeacherNote { get => _teacherNote; set { _teacherNote = value; HasTeacherNote = true; } }
    private string? _displayName;
    [System.Text.Json.Serialization.JsonIgnore] public bool HasDisplayName { get; private set; }
    public string? DisplayName { get => _displayName; set { _displayName = value; HasDisplayName = true; } }
    [MaxLength(100)]
    public string? Name { get; set; }

    [MaxLength(20)]
    public string? Code { get; set; }

    [MaxLength(100)]
    public string? Teacher { get; set; }

    [MaxLength(9)]
    public string? AcademicYear { get; set; }

    [MaxLength(20)]
    public string? Semester { get; set; }
}
