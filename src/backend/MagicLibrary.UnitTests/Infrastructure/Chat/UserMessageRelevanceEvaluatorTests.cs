using System.Net;
using System.Text.Json;
using MagicLibrary.Core.ValueObjects;
using MagicLibrary.Infrastructure.Chat;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MagicLibrary.UnitTests.Infrastructure.Chat;

public sealed class UserMessageRelevanceEvaluatorTests
{
    private static (
        UserMessageRelevanceEvaluator Evaluator,
        CapturingResponseHandler Handler,
        HttpClient HttpClient) CreateEvaluator(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responseFactory)
    {
        var handler = new CapturingResponseHandler(responseFactory);
        var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:11435")
        };
        return (
            new UserMessageRelevanceEvaluator(
                httpClient,
                "system-one-test",
                NullLogger<UserMessageRelevanceEvaluator>.Instance),
            handler,
            httpClient);
    }

    [Theory]
    [InlineData(0.19, false)]
    [InlineData(0.2, false)]
    [InlineData(0.2001, true)]
    public async Task EvaluateAsync_UsesRetrievalThresholdAndOnlyTheProvidedMessage(
        double retrievalNeededProbability,
        bool expectedRelevance)
    {
        var latestUserMessage = Message.Create(
            MessageRole.User,
            "What does the library say about ISBNs?",
            []);
        var responseBody = JsonSerializer.Serialize(new
        {
            answers = new
            {
                requiresBookRetrieval = new
                {
                    type = "noul",
                    noul = retrievalNeededProbability
                }
            }
        });
        var (evaluator, handler, httpClient) = CreateEvaluator(
            (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody)
            }));
        using (httpClient)
        {
            var result = await evaluator.EvaluateAsync(latestUserMessage, CancellationToken.None);
            Assert.Equal(expectedRelevance, result.RequiresBookRetrieval);

            var requestBody = handler.RequestBody
                ?? throw new InvalidOperationException("The System One request was not captured.");
            using var requestDocument = JsonDocument.Parse(requestBody);
            var state = requestDocument.RootElement.GetProperty("state");

            Assert.Equal(JsonValueKind.Object, state.ValueKind);
            var message = Assert.Single(state.EnumerateObject());
            Assert.Equal("message", message.Name);
            Assert.Equal(JsonValueKind.String, message.Value.ValueKind);
            Assert.Equal(latestUserMessage.Content, message.Value.GetString());
            var questions = requestDocument.RootElement.GetProperty("questions");
            Assert.Single(questions.EnumerateObject());
            Assert.Equal("noul", questions.GetProperty("requiresBookRetrieval").GetProperty("type").GetString());
        }
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"answers":{}}""")]
    [InlineData("""{"answers":{"requiresBookRetrieval":{"type":"other","noul":0.1}}}""")]
    [InlineData("""{"answers":{"requiresBookRetrieval":{"type":"noul","noul":1.1}}}""")]
    [InlineData("""{"answers":{"requiresBookRetrieval":{"type":"noul"}}}""")]
    public async Task EvaluateAsync_UnusableResponse_UsesConservativeFallbacks(string responseBody)
    {
        var latestUserMessage = Message.Create(MessageRole.User, "A request.", []);
        var (evaluator, _, httpClient) = CreateEvaluator(
            (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody)
            }));
        using (httpClient)
        {
            var result = await evaluator.EvaluateAsync(latestUserMessage, CancellationToken.None);

            Assert.True(result.RequiresBookRetrieval);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EvaluateAsync_HttpFailure_Propagates(bool simulateTransportFailure)
    {
        var latestUserMessage = Message.Create(MessageRole.User, "A request.", []);
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responseFactory =
            simulateTransportFailure
                ? (_, _) => Task.FromException<HttpResponseMessage>(
                    new HttpRequestException("The System One transport failed."))
                : (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var (evaluator, _, httpClient) = CreateEvaluator(responseFactory);
        using (httpClient)
        {
            await Assert.ThrowsAsync<HttpRequestException>(
                () => evaluator.EvaluateAsync(latestUserMessage, CancellationToken.None));
        }
    }

    private sealed class CapturingResponseHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responseFactory)
        : HttpMessageHandler
    {
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return await responseFactory(request, cancellationToken);
        }
    }
}
