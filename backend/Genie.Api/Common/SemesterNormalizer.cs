namespace Genie.Api.Common;

/// <summary>
/// 学期写法归一：教务导入用数字（"1"/"2"/"3"），手动建课历史上用中文（"第一学期"）。
/// 统一存成数字，前端仍用 semesterLabel 显示中文，避免同一学期被当成两个学期。
/// </summary>
public static class SemesterNormalizer
{
    /// <summary>归一为数字学期；无法识别的写法原样返回（不丢用户数据）。</summary>
    public static string Normalize(string? semester)
    {
        var value = semester?.Trim() ?? string.Empty;
        return value switch
        {
            "" => "",
            "1" or "01" or "第一学期" or "第1学期" or "一" => "1",
            "2" or "02" or "第二学期" or "第2学期" or "二" => "2",
            "3" or "03" or "第三学期" or "第3学期" or "三" => "3",
            "4" or "04" or "第四学期" or "第4学期" or "四" => "4",
            _ => value,
        };
    }

    /// <summary>两个学期写法是否指向同一学期（用于历史数据与新数据的比较）。</summary>
    public static bool Same(string? left, string? right)
        => Normalize(left) == Normalize(right);
}
