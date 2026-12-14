using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using MagicLibrary.Application.Chat;
using MagicLibrary.Application.ConfigurationOptions;
using MagicLibrary.Application.KeywordExtraction;
using MagicLibrary.Application.Observability;
using MagicLibrary.Core.ValueObjects;
using MagicLibrary.Infrastructure;
using MagicLibrary.Infrastructure.KeywordExtraction;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace MagicLibrary.UnitTests.Infrastructure;

public sealed class DependencyInjectionTests
{
    [Fact]
    public async Task AddInfrastructure_UsesConfiguredSystemOneModelAndBaseUrl()
    {
        const string model = "tev1:4b";
        const string baseUrl = "https://system-one.test:8443";
        var configuration = CreateConfiguration(model, baseUrl);
        var request = Assert.Single(await CaptureRequestsAsync(configuration));

        Assert.Equal(model, request.Model);
        Assert.Equal("/v1/systemone", request.Path);
        Assert.Equal($"{baseUrl}/v1/systemone", request.Url);
    }

    [Fact]
    public async Task AddInfrastructure_RegistersUserMessageRelevanceEvaluatorWithConfiguredSystemOneModel()
    {
        const string model = "system-one-model";
        const string baseUrl = "http://system-one.test:1234";
        var configuration = CreateConfiguration(model, baseUrl);
        var requests = await CaptureRequestsAsync(configuration, includeEvaluator: true);

        Assert.Equal(2, requests.Count);
        Assert.All(requests, request =>
        {
            Assert.Equal(model, request.Model);
            Assert.Equal("/v1/systemone", request.Path);
            Assert.StartsWith(baseUrl, request.Url, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData(null, "http://system-one.test:1234", "SystemOne:Model")]
    [InlineData("", "http://system-one.test:1234", "SystemOne:Model")]
    [InlineData("   ", "http://system-one.test:1234", "SystemOne:Model")]
    [InlineData("system-one-model", null, "SystemOne:BaseUrl")]
    [InlineData("system-one-model", "", "SystemOne:BaseUrl")]
    [InlineData("system-one-model", "not-an-absolute-url", "SystemOne:BaseUrl")]
    [InlineData("system-one-model", "ftp://system-one.test", "SystemOne:BaseUrl")]
    public void AddInfrastructure_RequiresSystemOneConfiguration(
        string? systemOneModel,
        string? systemOneBaseUrl,
        string expectedSetting)
    {
        var configuration = CreateConfiguration(systemOneModel, systemOneBaseUrl);
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(
            () => services.AddInfrastructure(configuration));

        Assert.Contains(expectedSetting, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task KeywordChatClient_RecordsMaxOutputTokensOnSpanUnderStageWithoutContent()
    {
        const string sourceText = "Source text.";
        var configuration = CreateConfiguration("system-one-model", "http://system-one.test:1234");
        var services = new ServiceCollection();
        services.AddInfrastructure(configuration);
        services.AddHttpClient("OllamaChat")
            .ConfigurePrimaryHttpMessageHandler(() => new StaticOllamaChatHandler());
        using var serviceProvider = services.BuildServiceProvider();
        var maxGeneratedTokens = serviceProvider
            .GetRequiredService<IOptions<KeywordExtractionOptions>>()
            .Value
            .MaxGeneratedTokens;
        var stoppedActivities = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source =>
                source.Name is MagicLibraryTelemetry.ActivitySourceName or MagicLibraryTelemetry.AiClientSourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => stoppedActivities.Add(activity)
        };
        ActivitySource.AddActivityListener(listener);
        var keywordExtractor = serviceProvider.GetRequiredService<IKeywordExtractor>();

        await keywordExtractor.ExtractAsync(sourceText, CancellationToken.None);

        var stageActivity = Assert.Single(
            stoppedActivities,
            activity => activity.OperationName == MagicLibraryTelemetry.ExtractKeywordsStage);
        var clientActivity = Assert.Single(
            stoppedActivities,
            activity =>
                activity.Source.Name == MagicLibraryTelemetry.AiClientSourceName &&
                activity.ParentSpanId == stageActivity.SpanId);
        Assert.Equal(maxGeneratedTokens, clientActivity.GetTagItem("gen_ai.request.max_tokens"));
        string[] sensitiveContentKeys =
        [
            "gen_ai.input.messages",
            "gen_ai.output.messages",
            "gen_ai.system_instructions",
            "gen_ai.tool.definitions"
        ];
        Assert.DoesNotContain(
            clientActivity.TagObjects,
            tag => sensitiveContentKeys.Contains(tag.Key));
        Assert.DoesNotContain(
            clientActivity.TagObjects,
            tag => tag.Value is string value && value.Contains(sourceText, StringComparison.Ordinal));
    }

    private static IConfiguration CreateConfiguration(string? systemOneModel, string? systemOneBaseUrl) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:MagicLibrary"] =
                    "Host=localhost;Database=magiclibrary;Username=test;Password=test",
                ["Chat:BaseUrl"] = "http://chat.test:5678",
                ["Chat:Model"] = "qwen3:4b",
                ["SystemOne:BaseUrl"] = systemOneBaseUrl,
                ["SystemOne:Model"] = systemOneModel,
                ["LibraryChat:SearchTermExtraction:MaxOutputTokens"] = "128",
                ["LibraryChat:SearchTermExtraction:ReasoningEffort"] = "None",
                ["LibraryChat:AnswerGeneration:MaxOutputTokens"] = "128",
                ["LibraryChat:AnswerGeneration:ReasoningEffort"] = "None"
            })
            .Build();

    private static async Task<IReadOnlyList<CapturedRequest>> CaptureRequestsAsync(
        IConfiguration configuration,
        bool includeEvaluator = false)
    {
        var handler = new CapturingOllamaHandler();
        var services = new ServiceCollection();
        services.AddInfrastructure(configuration);
        services.AddHttpClient("OllamaSystemOne")
            .ConfigurePrimaryHttpMessageHandler(() => handler);
        using var serviceProvider = services.BuildServiceProvider();
        var selector = serviceProvider.GetRequiredService<IConversationContextSelector>();

        await selector.SelectAsync(
            [Message.Create(MessageRole.User, "A book question.", [])],
            CancellationToken.None);
        if (includeEvaluator)
        {
            var evaluator = serviceProvider.GetRequiredService<IUserMessageRelevanceEvaluator>();
            await evaluator.EvaluateAsync(
                Message.Create(MessageRole.User, "A book question.", []),
                CancellationToken.None);
        }

        return handler.Requests;
    }

    private sealed class StaticOllamaChatHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            const string responseBody =
                """{"model":"qwen3:4b","message":{"role":"assistant","content":"{\"keywords\":[\"science fiction\"]}"},"done":true}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class CapturingOllamaHandler : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var requestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            using var requestDocument = JsonDocument.Parse(requestBody);
            Requests.Add(new(
                requestDocument.RootElement.GetProperty("model").GetString(),
                request.RequestUri?.AbsolutePath,
                request.RequestUri?.AbsoluteUri));

            const string responseBody =
                """{"model":"tev1:4b","answers":{"requiresBookRetrieval":{"type":"noul","noul":0.99},"message_0":{"type":"noul","noul":0.99}},"usage":{"input_tokens":10,"output_tokens":2}}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed record CapturedRequest(string? Model, string? Path, string? Url);
}
