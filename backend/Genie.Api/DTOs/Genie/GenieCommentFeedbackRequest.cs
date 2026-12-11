using System.ComponentModel.DataAnnotations;
using Genie.Api.Models;

namespace Genie.Api.DTOs.Genie;

public sealed class GenieCommentFeedbackRequest
{
    [Required]
    [EnumDataType(typeof(GenieNegativeFeedbackKind))]
    public GenieNegativeFeedbackKind? Kind { get; init; }
}
