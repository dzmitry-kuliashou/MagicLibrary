using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using MagicLibrary.Application.Chat;
using MagicLibrary.Application.ConfigurationOptions;
using MagicLibrary.Application.Observability;
using MagicLibrary.Core.ValueObjects;
using MagicLibrary.Infrastructure.Chat;
using MagicLibrary.Infrastructure.EmbeddingGeneration;
using MagicLibrary.Infrastructure.KeywordExtraction;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;
using AiEmbeddingGenerator = Microsoft.Extensions.AI.IEmbeddingGenerator<string, Microsoft.Extensions.AI.Embedding<float>>;

namespace MagicLibrary.UnitTests.Observability;

public sealed class TokenUsageInstrumentationTests
{
    private const string TokenInstrumentName = "magiclibrary.ai.tokens";
    private static readonly (string Operation, string Component)[] TokenUsageComponents =
    [
        (MagicLibraryTelemetry.ChatOperation, MagicLibraryTelemetry.SystemOneClassifierComponent),
        (MagicLibraryTelemetry.ChatOperation, MagicLibraryTelemetry.ConversationContextComponent),
        (MagicLibraryTelemetry.ChatOperation, MagicLibraryTelemetry.SearchTermExtractionComponent),
        (MagicLibraryTelemetry.IndexingOperation, MagicLibraryTelemetry.KeywordExtractionComponent),
        (MagicLibraryTelemetry.ChatOperation, MagicLibraryTelemetry.RagComponent),
        (MagicLibraryTelemetry.IndexingOperation, MagicLibraryTelemetry.EmbeddingComponent)
    ];

    [Fact]
    public async Task ReportedUsage_RecordsInputOutputByComponent()
    {
        var measurements = await RecordProviderUsageAsync(CreateUsageDetails());

        Assert.Equal(TokenUsageComponents.Length * 2, measurements.Count);
        foreach (var (operation, component) in TokenUsageComponents)
        {
            AssertTokenMeasurement(measurements, operation, component, MagicLibraryTelemetry.InputTokenType, 17);
            AssertTokenMeasurement(measurements, operation, component, MagicLibraryTelemetry.OutputTokenType, 5);
        }
    }

    [Fact]
    public async Task MissingUsage_DoesNotRecordEstimatedCounts()
    {
        var measurements = await RecordProviderUsageAsync(null);

        Assert.Empty(measurements);
    }

    [Fact]
    public async Task ReportedUsage_RecordsRequestModelOnTokenMetrics()
    {
        var measurements = await RecordProviderUsageAsync(CreateUsageDetails());

        foreach (var component in new[]
                 {
                     MagicLibraryTelemetry.SystemOneClassifierComponent,
                     MagicLibraryTelemetry.RagComponent
                 })
        {
            Assert.Contains(
                measurements,
                measurement =>
                    Equals(measurement.Tags[MagicLibraryTelemetry.ComponentTag], component) &&
                    Equals(measurement.Tags[MagicLibraryTelemetry.RequestModelTag], "test-model"));
        }
    }

    [Fact]
    public async Task SystemOneStage_SetsRequestModelAndUsageOnStageSpan()
    {
        using var telemetry = new TelemetryListenerFixture();
        var userMessage = Message.Create(
            MessageRole.User,
            "Find The Left Hand of Darkness by Ursula K. Le Guin.",
            []);
        using var httpClient = CreateSystemOneClient(CreateUsageDetails());
        var evaluator = new UserMessageRelevanceEvaluator(httpClient, "test-model");

        await evaluator.EvaluateAsync(userMessage, CancellationToken.None);

        var stageActivity = Assert.Single(
            telemetry.Activities,
            activity => activity.OperationName == MagicLibraryTelemetry.ClassifyQueryStage);
        Assert.Equal("test-model", stageActivity.GetTagItem(MagicLibraryTelemetry.RequestModelTag));
        Assert.Equal(17L, stageActivity.GetTagItem(MagicLibraryTelemetry.UsageInputTokensTag));
        Assert.Equal(5L, stageActivity.GetTagItem(MagicLibraryTelemetry.UsageOutputTokensTag));
    }

    private static async Task<IReadOnlyCollection<TelemetryMeasurement>> RecordProviderUsageAsync(
        UsageDetails? usage)
    {
        using var telemetry = new TelemetryListenerFixture();
        var userMessage = Message.Create(
            MessageRole.User,
            "Find The Left Hand of Darkness by Ursula K. Le Guin.",
            []);

        using (var httpClient = CreateSystemOneClient(usage))
        {
            var evaluator = new UserMessageRelevanceEvaluator(
                httpClient,
                "test-model");
            await evaluator.EvaluateAsync(userMessage, CancellationToken.None);
        }

        using (var httpClient = CreateSystemOneClient(usage))
        {
            var selector = new ConversationContextSelector(
                httpClient,
                "test-model");
            await selector.SelectAsync([userMessage], CancellationToken.None);
        }

        var searchTermClient = new Mock<IChatClient>();
        searchTermClient
            .Setup(client => client.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateChatResponse(
                """{"exactTitleTerms":["The Left Hand of Darkness"],"exactAuthorTerms":["Ursula K. Le Guin"],"keywordPhrases":["science fiction"]}""",
                usage));
        var searchTermExtractor = new BookSearchTermExtractor(
            searchTermClient.Object,
            Options.Create(new KeywordExtractionOptions { MaxResults = 3 }),
            "test-model");
        await searchTermExtractor.ExtractAsync(userMessage.Content, CancellationToken.None);

        var keywordClient = new Mock<IChatClient>();
        keywordClient
            .Setup(client => client.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateChatResponse("""{"keywords":["science fiction"]}""", usage));
        var keywordExtractor = new KeywordExtractor(
            keywordClient.Object,
            Options.Create(new KeywordExtractionOptions
            {
                MaxResults = 3,
                MaxGeneratedTokens = 32
            }),
            "test-model");
        await keywordExtractor.ExtractAsync("Source text.", CancellationToken.None);

        var ragClient = new Mock<IChatClient>();
        ragClient
            .Setup(client => client.GetStreamingResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Returns((IEnumerable<ChatMessage> _, ChatOptions? _, CancellationToken _) =>
                GetUpdates(CreateStreamingChatResponseUpdate(usage)));
        var relevanceEvaluator = new Mock<IUserMessageRelevanceEvaluator>();
        relevanceEvaluator
            .Setup(evaluator => evaluator.EvaluateAsync(
                It.IsAny<Message>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserMessageEvaluation(false));
        var agent = new LibraryChatAgent(
            ragClient.Object,
            Mock.Of<ILibraryChatSearch>(),
            Mock.Of<IConversationContextSelector>(),
            relevanceEvaluator.Object,
            "test-model");
        await foreach (var _ in agent.StreamAsync([userMessage], null, CancellationToken.None))
        {
        }

        var embeddingClient = new Mock<AiEmbeddingGenerator>();
        embeddingClient
            .Setup(generator => generator.GenerateAsync(
                It.IsAny<IEnumerable<string>>(),
                It.IsAny<EmbeddingGenerationOptions?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateEmbeddings([0.1f, 0.2f, 0.3f], usage));
        var embeddingGenerator = new EmbeddingGenerator(
            embeddingClient.Object,
            Options.Create(new EmbeddingOptions { Dimensions = 3 }));
        using (var indexingActivity = new Activity("test-index-page").Start())
        {
            indexingActivity.SetTag(
                MagicLibraryTelemetry.OperationTag,
                MagicLibraryTelemetry.IndexingOperation);
            await embeddingGenerator.GenerateAsync("Indexed text.", MagicLibraryTelemetry.IndexingOperation, CancellationToken.None);
        }

        return GetTokenMeasurements(telemetry);
    }

    private static UsageDetails CreateUsageDetails() =>
        new()
        {
            InputTokenCount = 17,
            OutputTokenCount = 5
        };

    private static ChatResponse CreateChatResponse(
        string responseText,
        UsageDetails? usage) =>
        new(new ChatMessage(ChatRole.Assistant, responseText))
        {
            Usage = usage
        };

    private static ChatResponseUpdate CreateStreamingChatResponseUpdate(
        UsageDetails? usage)
    {
        var contents = new List<AIContent> { new TextContent("Answer.") };
        if (usage is not null)
        {
            contents.Add(new UsageContent(usage));
        }

        return new ChatResponseUpdate(ChatRole.Assistant, contents);
    }

    private static HttpResponseMessage CreateSystemOneResponse(UsageDetails? usage)
    {
        var response = new Dictionary<string, object>
        {
            ["answers"] = new
            {
                requiresBookRetrieval = new
                {
                    type = "noul",
                    noul = 0.99
                },
                message_0 = new
                {
                    type = "noul",
                    noul = 0.99
                }
            }
        };
        if (usage is not null)
        {
            response["usage"] = new
            {
                input_tokens = usage.InputTokenCount,
                output_tokens = usage.OutputTokenCount
            };
        }

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(response),
                Encoding.UTF8,
                "application/json")
        };
    }

    private static HttpClient CreateSystemOneClient(UsageDetails? usage) =>
        new(new StaticResponseHandler(() => CreateSystemOneResponse(usage)))
        {
            BaseAddress = new Uri("http://localhost:11435")
        };

    private static void AssertTokenMeasurement(
        IReadOnlyCollection<TelemetryMeasurement> measurements,
        string operation,
        string component,
        string tokenType,
        long expectedValue)
    {
        Assert.Contains(
            measurements,
            measurement =>
                measurement.Value.Equals(expectedValue) &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.OperationTag],
                    operation) &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.ComponentTag],
                    component) &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.TokenTypeTag],
                    tokenType));
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> GetUpdates(
        ChatResponseUpdate update)
    {
        yield return update;
        await Task.Yield();
    }

    private static GeneratedEmbeddings<Embedding<float>> CreateEmbeddings(
        float[] vector,
        UsageDetails? usage)
    {
        var embeddings = new GeneratedEmbeddings<Embedding<float>>(
            [new Embedding<float>(vector)]);
        embeddings.Usage = usage;
        return embeddings;
    }

    private static IReadOnlyCollection<TelemetryMeasurement> GetTokenMeasurements(
        TelemetryListenerFixture telemetry) =>
        telemetry.Measurements
            .Where(measurement => measurement.InstrumentName == TokenInstrumentName)
            .ToArray();

    private sealed class StaticResponseHandler(Func<HttpResponseMessage> responseFactory)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(responseFactory());
    }
}
