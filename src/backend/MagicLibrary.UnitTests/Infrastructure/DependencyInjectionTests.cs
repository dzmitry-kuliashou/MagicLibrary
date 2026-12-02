using System.Net;
using System.Text;
using System.Text.Json;
using MagicLibrary.Application.Chat;
using MagicLibrary.Core.ValueObjects;
using MagicLibrary.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace MagicLibrary.UnitTests.Infrastructure;

public sealed class DependencyInjectionTests
{
    [Fact]
    public async Task AddInfrastructure_UsesConfiguredContextSelectionModel()
    {
        var configuration = CreateConfiguration("tev1:4b");
        var request = await CaptureRequestAsync(configuration);

        Assert.Equal("tev1:4b", request.Model);
        Assert.Equal("/v1/systemone", request.Path);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task AddInfrastructure_FallsBackToChatModelWhenContextSelectionModelIsMissingOrBlank(
        string? contextSelectionModel)
    {
        var configuration = CreateConfiguration(contextSelectionModel);
        var request = await CaptureRequestAsync(configuration);

        Assert.Equal("qwen3:4b", request.Model);
        Assert.Equal("/v1/systemone", request.Path);
    }

    private static IConfiguration CreateConfiguration(string? contextSelectionModel) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:MagicLibrary"] =
                    "Host=localhost;Database=magiclibrary;Username=test;Password=test",
                ["Chat:BaseUrl"] = "http://localhost:11435",
                ["Chat:Model"] = "qwen3:4b",
                ["LibraryChat:ContextSelection:Model"] = contextSelectionModel,
                ["LibraryChat:ContextSelection:MaxOutputTokens"] = "128",
                ["LibraryChat:ContextSelection:ReasoningEffort"] = "None",
                ["LibraryChat:SearchTermExtraction:MaxOutputTokens"] = "128",
                ["LibraryChat:SearchTermExtraction:ReasoningEffort"] = "None",
                ["LibraryChat:AnswerGeneration:MaxOutputTokens"] = "128",
                ["LibraryChat:AnswerGeneration:ReasoningEffort"] = "None"
            })
            .Build();

    private static async Task<(string? Model, string? Path)> CaptureRequestAsync(
        IConfiguration configuration)
    {
        var handler = new CapturingOllamaHandler();
        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:11435")
        };
        var httpClientFactory = new Mock<IHttpClientFactory>();
        httpClientFactory
            .Setup(factory => factory.CreateClient("OllamaSystemOne"))
            .Returns(httpClient);

        var services = new ServiceCollection();
        services.AddInfrastructure(configuration);
        services.AddSingleton(httpClientFactory.Object);
        using var serviceProvider = services.BuildServiceProvider();
        var selector = serviceProvider.GetRequiredService<IConversationContextSelector>();

        await selector.SelectAsync(
            [Message.Create(MessageRole.User, "A book question.", [])],
            CancellationToken.None);

        return (handler.RequestedModel, handler.RequestPath);
    }

    private sealed class CapturingOllamaHandler : HttpMessageHandler
    {
        public string? RequestedModel { get; private set; }

        public string? RequestPath { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var requestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            using var requestDocument = JsonDocument.Parse(requestBody);
            RequestedModel = requestDocument.RootElement.GetProperty("model").GetString();
            RequestPath = request.RequestUri?.AbsolutePath;

            const string responseBody =
                """{"model":"tev1:4b","answers":{"requiresBookRetrieval":{"type":"noul","noul":0.99},"message_0":{"type":"noul","noul":0.99}},"usage":{"input_tokens":10,"output_tokens":2}}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json")
            };
        }
    }
}
