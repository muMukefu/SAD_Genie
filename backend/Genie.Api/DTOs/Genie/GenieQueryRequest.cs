using System.ComponentModel.DataAnnotations;

namespace Genie.Api.DTOs.Genie;

public class GenieQueryRequest
{
    [Required, MaxLength(2000)]
    public string Question { get; set; } = string.Empty;
}
