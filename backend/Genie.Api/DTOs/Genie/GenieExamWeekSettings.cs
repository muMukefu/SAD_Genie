using System.ComponentModel.DataAnnotations;

namespace Genie.Api.DTOs.Genie;

public sealed class GenieExamWeekSettings
{
    [Required]
    public bool? IsExamWeek { get; init; }
}
