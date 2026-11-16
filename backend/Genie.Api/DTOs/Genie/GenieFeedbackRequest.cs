using System.ComponentModel.DataAnnotations;

namespace Genie.Api.DTOs.Genie;

public class GenieFeedbackRequest
{
    /// <summary>
    /// true 点赞 / false 点踩。
    /// </summary>
    [Required]
    public bool? Liked { get; set; }
}
