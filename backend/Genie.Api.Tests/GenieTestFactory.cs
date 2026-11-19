using Genie.Api.Data;
using Genie.Api.Services.Genie;
using Microsoft.Extensions.Configuration;

namespace Genie.Api.Tests;

/// <summary>
/// 组装 Genie 全套依赖（默认配置与 appsettings 一致，可在测试中覆盖）。
/// </summary>
public static class GenieTestFactory
{
    public static IConfiguration Configuration(Dictionary<string, string?>? overrides = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["Genie:ConceptThreshold"] = "0.7",
            ["Genie:RetrievalTopK"] = "5",
            ["Genie:ConceptWeights:CourseMatch"] = "0.20",
            ["Genie:ConceptWeights:RetrievalRelevance"] = "0.25",
            ["Genie:ConceptWeights:SourceCoverage"] = "0.15",
            ["Genie:ConceptWeights:SourceFreshness"] = "0.15",
            ["Genie:ConceptWeights:SourceAgreement"] = "0.25"
        };
        if (overrides is not null)
        {
            foreach (var (key, value) in overrides)
                values[key] = value;
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    public static (GenieDbContext Db, GenieQueryService Genie, ConceptQaService Concept) Create(
        Dictionary<string, string?>? configOverrides = null)
    {
        var db = TestDb.Create();
        var config = Configuration(configOverrides);
        var matcher = new CourseMatcher(db);
        var retriever = new KeywordConceptRetriever(db);
        var calculator = new WeightedConfidenceCalculator(config);
        var generator = new ExtractiveAnswerGenerator();
        var concept = new ConceptQaService(matcher, retriever, calculator, generator, config);
        var genie = new GenieQueryService(db, new RuleBasedGenieIntentClassifier(), matcher, concept);
        return (db, genie, concept);
    }
}
