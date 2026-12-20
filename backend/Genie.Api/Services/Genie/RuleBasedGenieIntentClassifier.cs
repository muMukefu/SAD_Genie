using Genie.Api.Enums;

namespace Genie.Api.Services.Genie;

/// <summary>
/// 规则版意图分类：中文概念词最优先（语义明确），随后是结构化意图（中英关键词），
/// 最后是英文概念词（what is/explain 等，仅在未命中任何结构化词时生效，
/// 避免"what is my next class"被误判为概念问题）。
/// </summary>
public class RuleBasedGenieIntentClassifier : IGenieIntentClassifier
{
    public GenieIntent Classify(string question)
    {
        var q = question.Trim();

        // 通道二：中文概念性问题（后续由 RAG + 置信度处理，当前转课程板块）。
        // 注意：不含"是什么"——"考试是什么时候"应走结构化检索。
        if (ContainsAny(q, "什么是", "怎么理解", "如何理解", "有什么区别", "区别是", "为什么",
                "定义是", "是什么意思", "什么意思", "怎么做", "介绍一下"))
            return GenieIntent.ConceptQuery;

        if (ContainsAny(q, "退课", "选课", "退选", "加课", "换课", "免修")
            && !ContainsAny(q, "课程表", "课表"))
            return GenieIntent.Unknown;

        // 个人数据：本地统计即可精确回答，避免交给模型猜测。
        if (ContainsAny(q, "发帖数", "帖子数", "多少帖子", "多少帖", "几篇帖子", "几帖",
                "发了几篇", "发了多少篇", "我的帖子", "我发的帖子"))
            return GenieIntent.MyPostCountQuery;

        if (ContainsAny(q, "调课", "停课", "改期", "教室变化", "换教室", "课程调整", "调整到", "变更",
                "class change", "reschedul", "room change", "postpon", "cancelled class", "moved"))
            return GenieIntent.ScheduleChangeQuery;

        if (ContainsAny(q, "讲座", "报告会", "学术活动", "lecture"))
            return GenieIntent.LectureQuery;

        if (ContainsAny(q, "考试", "开考", "考什么", "什么时候考", "期末", "期中", "exam"))
            return GenieIntent.ExamQuery;

        if (ContainsAny(q, "ddl", "deadline", "截止", "到期", "要交", "得交", "要上交", "提交", "作业", "任务", "due", "assignment"))
            return GenieIntent.UpcomingDDL;

        if (ContainsAny(q, "在哪里", "在哪儿", "在哪", "地点", "位置", "哪个教室", "哪间教室", "哪栋楼", "几楼", "where"))
            return GenieIntent.LocationQuery;

        if (GenieQueryService.AsksForPeriod(q) || ContainsAny(q, "下节课", "下下节课", "下下节", "再下一节", "下一节",
                "什么课", "课程表", "课表", "上什么课", "有没有课", "next class",
                "有啥课", "听哪几门", "上哪几门", "几节课", "有课吗", "有哪些课", "课程安排"))
            return GenieIntent.NextClass;

        // 选退课关键词仅限制宽泛的时间规则，保留“重修课的课表”等明确查询。
        if (GenieQueryService.HasScheduleTime(q) && q.Contains('课')
            && !ContainsAny(q, "退课", "选课", "退选", "加课", "换课", "免修", "重修"))
            return GenieIntent.NextClass;

        // 英文概念问题：仅当未命中任何结构化意图词时。
        if (ContainsAny(q, "原理", "what is", "what does", "explain", "difference between", "how to", "why",
                "meaning of", "definition of"))
            return GenieIntent.ConceptQuery;

        return GenieIntent.Unknown;
    }

    private static bool ContainsAny(string text, params string[] keywords)
        => keywords.Any(keyword => text.Contains(keyword, StringComparison.OrdinalIgnoreCase));
}
