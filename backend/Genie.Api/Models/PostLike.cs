using System.ComponentModel.DataAnnotations.Schema;

namespace Genie.Api.Models;

/// <summary>
/// 帖子点赞记录。UserId + PostId 联合主键，同一用户对同一帖子只存一条：
/// 已存在再点 = 取消（删除），不存在 = 点赞（插入），天然幂等。
/// </summary>
public sealed class PostLike
{
    [ForeignKey(nameof(User))]
    public Guid UserId { get; set; }

    [ForeignKey(nameof(Post))]
    public Guid PostId { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public User User { get; set; } = null!;
    public Post Post { get; set; } = null!;
}
