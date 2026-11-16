using Genie.Api.Enums;

namespace Genie.Api.Services.Genie;

/// <summary>
/// 意图分类可插拔：当前为规则版；后续可替换为 LLM 分类器（大模型只做意图识别，
/// 时间/地点/DDL 事实必须来自数据库，不允许模型补全）。
/// </summary>
public interface IGenieIntentClassifier
{
    GenieIntent Classify(string question);
}
