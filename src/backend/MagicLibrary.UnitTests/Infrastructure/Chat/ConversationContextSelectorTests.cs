using System.Net;
using System.Text;
using System.Text.Json;
using MagicLibrary.Core.ValueObjects;
using MagicLibrary.Infrastructure.Chat;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MagicLibrary.UnitTests.Infrastructure.Chat;

public sealed class ConversationContextSelectorTests
{
    [Fact]
    public async Task SelectAsync_IndependentQuestion_ReturnsAllHistory()
    {
        var sourceReference = SourceReference.Create(
            Guid.NewGuid(),
            "A Prior Book",
            4,
            Guid.NewGuid());
        var earlierUserMessage = Message.Create(MessageRole.User, "Tell me about book A.", []);
        var earlierAssistantMessage = Message.Create(
            MessageRole.Assistant,
            "Book A is about indexing.",
            [sourceReference]);
        var latestUserMessage = Message.Create(MessageRole.User, "How does the library work?", []);
        Message[] messages = [earlierUserMessage, earlierAssistantMessage, latestUserMessage];
        const string retrievalQuery = "How does the library work?";

        var responseBody = CreateSystemOneResponse(
            0.99,
            (0, 0.1),
            (1, 0.1),
            (2, 0.99));
        using var httpClient = CreateHttpClient(responseBody);
        var selector = CreateSelector(httpClient);

        var result = await selector.SelectAsync(messages, CancellationToken.None);

        Assert.Equal(messages, result.Messages);
        Assert.Equal(retrievalQuery, result.RetrievalQuery);
        Assert.Empty(result.PriorSourceReferences);
    }

    [Fact]
    public async Task SelectAsync_FollowUp_IncludesImmediatelyPrecedingExchange()
    {
        var sourceReference = SourceReference.Create(
            Guid.NewGuid(),
            "The Hobbit",
            15,
            Guid.NewGuid());
        var priorUserMessage = Message.Create(MessageRole.User, "Who wrote The Hobbit?", []);
        var priorAssistantMessage = Message.Create(
            MessageRole.Assistant,
            "J.R.R. Tolkien wrote The Hobbit.",
            [sourceReference]);
        var latestUserMessage = Message.Create(MessageRole.User, "What other books did he write?", []);
        Message[] messages = [priorUserMessage, priorAssistantMessage, latestUserMessage];
        var retrievalQuery = string.Join(
            Environment.NewLine,
            priorUserMessage.Content,
            priorAssistantMessage.Content,
            latestUserMessage.Content);

        var responseBody = CreateSystemOneResponse(0.99, (0, 0.99), (1, 0.99), (2, 0.99));
        using var httpClient = CreateHttpClient(responseBody);
        var selector = CreateSelector(httpClient);

        var result = await selector.SelectAsync(messages, CancellationToken.None);

        Assert.Equal([priorUserMessage, priorAssistantMessage, latestUserMessage], result.Messages);
        Assert.Equal(retrievalQuery, result.RetrievalQuery);
        Assert.Equal([sourceReference], result.PriorSourceReferences);
    }

    [Fact]
    public async Task SelectAsync_FollowUpNeedsOlderUserContext_ExcludesOlderAssistantResponses()
    {
        var earthseaReference = SourceReference.Create(
            Guid.NewGuid(),
            "A Wizard of Earthsea",
            1,
            Guid.NewGuid());
        var isbnReference = SourceReference.Create(
            Guid.NewGuid(),
            "ISBN Guide",
            8,
            Guid.NewGuid());
        var earthseaUserMessage = Message.Create(
            MessageRole.User,
            "I'm asking about the Earthsea series by Ursula K. Le Guin.",
            []);
        var earthseaAssistantMessage = Message.Create(
            MessageRole.Assistant,
            "It begins with A Wizard of Earthsea.",
            [earthseaReference]);
        var isbnUserMessage = Message.Create(MessageRole.User, "How are ISBNs structured?", []);
        var isbnAssistantMessage = Message.Create(
            MessageRole.Assistant,
            "They contain a prefix, registration group, registrant, publication, and check digit.",
            [isbnReference]);
        var latestUserMessage = Message.Create(MessageRole.User, "How many books are in the series?", []);
        Message[] messages =
        [
            earthseaUserMessage,
            earthseaAssistantMessage,
            isbnUserMessage,
            isbnAssistantMessage,
            latestUserMessage
        ];
        var retrievalQuery = string.Join(
            Environment.NewLine,
            earthseaUserMessage.Content,
            latestUserMessage.Content);

        var responseBody = CreateSystemOneResponse(
            0.99,
            (0, 0.99),
            (2, 0.1),
            (3, 0.1),
            (4, 0.99));
        using var httpClient = CreateHttpClient(responseBody);
        var selector = CreateSelector(httpClient);

        var result = await selector.SelectAsync(messages, CancellationToken.None);

        Assert.Equal(messages, result.Messages);
        Assert.Equal(retrievalQuery, result.RetrievalQuery);
        Assert.Empty(result.PriorSourceReferences);
    }

    [Fact]
    public async Task SelectAsync_LimitsContextPromptToThreeUserMessagesAndLatestAssistantResponse()
    {
        var sourceReference = SourceReference.Create(
            Guid.NewGuid(),
            "The Hobbit",
            15,
            Guid.NewGuid());
        var oldUserMessage = Message.Create(MessageRole.User, "An old unrelated question.", []);
        var oldAssistantMessage = Message.Create(
            MessageRole.Assistant,
            "An old unrelated answer.",
            []);
        var firstRecentUserMessage = Message.Create(MessageRole.User, "Who wrote The Hobbit?", []);
        var oldRecentAssistantMessage = Message.Create(
            MessageRole.Assistant,
            "J.R.R. Tolkien wrote The Hobbit.",
            []);
        var secondRecentUserMessage = Message.Create(MessageRole.User, "Was it popular?", []);
        var latestAssistantMessage = Message.Create(
            MessageRole.Assistant,
            "It was widely acclaimed, and Tolkien also wrote The Silmarillion.",
            [sourceReference]);
        var latestUserMessage = Message.Create(MessageRole.User, "What else did he write?", []);
        Message[] messages =
        [
            oldUserMessage,
            oldAssistantMessage,
            firstRecentUserMessage,
            oldRecentAssistantMessage,
            secondRecentUserMessage,
            latestAssistantMessage,
            latestUserMessage
        ];
        string? receivedRequestBody = null;
        var responseBody = CreateSystemOneResponse(
            0.99,
            (2, 0.99),
            (4, 0.1),
            (5, 0.99),
            (6, 0.99));
        using var httpClient = CreateHttpClient(
            responseBody,
            (_, requestBody) => receivedRequestBody = requestBody);
        var selector = CreateSelector(httpClient);

        var result = await selector.SelectAsync(messages, CancellationToken.None);

        Assert.Equal(messages, result.Messages);
        Assert.Equal(
            string.Join(
                Environment.NewLine,
                firstRecentUserMessage.Content,
                latestAssistantMessage.Content,
                latestUserMessage.Content),
            result.RetrievalQuery);
        Assert.Equal([sourceReference], result.PriorSourceReferences);
        using var requestDocument = JsonDocument.Parse(
            receivedRequestBody
            ?? throw new InvalidOperationException("The System One request was not captured."));
        var stateMessages = requestDocument.RootElement
            .GetProperty("state")
            .GetProperty("messages")
            .EnumerateArray()
            .ToArray();
        Assert.Equal([2, 4, 5, 6], stateMessages.Select(message => message.GetProperty("index").GetInt32()));
        Assert.DoesNotContain(
            stateMessages,
            message => message.GetProperty("index").GetInt32() is 1 or 3);
        var assistantQuestion = requestDocument.RootElement
            .GetProperty("questions")
            .GetProperty("message_5")
            .GetProperty("instructions")
            .GetString();
        var assistantInstructions = assistantQuestion
            ?? throw new InvalidOperationException("The assistant question was not created.");
        Assert.Contains(
            "book-retrieval query for embedding",
            assistantInstructions,
            StringComparison.Ordinal);
        Assert.Contains("conversation history for answer generation", assistantInstructions, StringComparison.Ordinal);
        var userQuestion = requestDocument.RootElement
            .GetProperty("questions")
            .GetProperty("message_2")
            .GetProperty("instructions")
            .GetString();
        var userInstructions = userQuestion
            ?? throw new InvalidOperationException("The user question was not created.");
        Assert.Contains(
            "book-retrieval query to embed",
            userInstructions,
            StringComparison.Ordinal);
        Assert.Contains("Do not judge whether it is needed", userInstructions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SelectAsync_SystemMessages_AreExcludedFromPromptAndOriginalIndicesArePreserved()
    {
        var systemMessage = Message.Create(MessageRole.System, "Do not send this system prompt.", []);
        var earlierUserMessage = Message.Create(MessageRole.User, "Earlier question.", []);
        var latestUserMessage = Message.Create(MessageRole.User, "Current question.", []);
        Message[] messages = [systemMessage, earlierUserMessage, latestUserMessage];
        string? receivedRequestBody = null;
        var responseBody = CreateSystemOneResponse(0.99, (1, 0.99), (2, 0.99));
        using var httpClient = CreateHttpClient(
            responseBody,
            (_, requestBody) => receivedRequestBody = requestBody);
        var selector = CreateSelector(httpClient);

        var result = await selector.SelectAsync(messages, CancellationToken.None);

        var requestText = receivedRequestBody
            ?? throw new InvalidOperationException("The System One request was not captured.");
        Assert.DoesNotContain(systemMessage.Content, requestText, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(requestText);
        var stateMessages = document.RootElement
            .GetProperty("state")
            .GetProperty("messages")
            .EnumerateArray()
            .ToArray();
        var questions = document.RootElement.GetProperty("questions");
        Assert.Equal(2, stateMessages.Length);
        Assert.Equal(1, stateMessages[0].GetProperty("index").GetInt32());
        Assert.Equal(2, stateMessages[1].GetProperty("index").GetInt32());
        Assert.False(questions.TryGetProperty("message_0", out _));
        Assert.Equal("noul", questions.GetProperty("message_1").GetProperty("type").GetString());
        Assert.Equal("noul", questions.GetProperty("message_2").GetProperty("type").GetString());
        Assert.Equal([earlierUserMessage, latestUserMessage], result.Messages);
        Assert.Equal(
            string.Join(Environment.NewLine, earlierUserMessage.Content, latestUserMessage.Content),
            result.RetrievalQuery);
    }

    [Fact]
    public async Task SelectAsync_MissingHistoryRelevanceAnswer_FallsBackToLatestUserMessage()
    {
        var systemMessage = Message.Create(MessageRole.System, "System instruction.", []);
        var earlierUserMessage = Message.Create(MessageRole.User, "Earlier question.", []);
        var latestUserMessage = Message.Create(MessageRole.User, "Current question.", []);
        Message[] messages = [systemMessage, earlierUserMessage, latestUserMessage];
        const string responseBody =
            """{"answers":{"message_1":{"type":"noul","noul":0.99}}}""";
        using var httpClient = CreateHttpClient(responseBody);
        var selector = CreateSelector(httpClient);

        var result = await selector.SelectAsync(messages, CancellationToken.None);

        Assert.Equal([earlierUserMessage, latestUserMessage], result.Messages);
        Assert.Equal(latestUserMessage.Content, result.RetrievalQuery);
        Assert.Empty(result.PriorSourceReferences);
    }

    [Fact]
    public async Task SelectAsync_WrongResponseShape_FallsBackToLatestUserMessage()
    {
        var latestUserMessage = Message.Create(MessageRole.User, "Current question.", []);
        const string responseBody =
            """{"index":0,"role":"system","content":"An echoed system message."}""";
        using var httpClient = CreateHttpClient(responseBody);
        var selector = CreateSelector(httpClient);

        var result = await selector.SelectAsync([latestUserMessage], CancellationToken.None);

        Assert.Equal(latestUserMessage, Assert.Single(result.Messages));
        Assert.Equal(latestUserMessage.Content, result.RetrievalQuery);
        Assert.Empty(result.PriorSourceReferences);
    }

    [Theory]
    [InlineData(0.4999, false)]
    [InlineData(0.5, true)]
    [InlineData(0.5001, true)]
    public async Task SelectAsync_UsesHistoryRelevanceThreshold(
        double historyRelevanceProbability,
        bool expectedIncludeHistory)
    {
        var earlierUserMessage = Message.Create(MessageRole.User, "Earlier question.", []);
        var latestUserMessage = Message.Create(MessageRole.User, "Current question.", []);
        var responseBody = CreateSystemOneResponse(
            0.99,
            (0, historyRelevanceProbability),
            (1, 0.1));
        using var httpClient = CreateHttpClient(responseBody);
        var selector = CreateSelector(httpClient);

        var result = await selector.SelectAsync(
            [earlierUserMessage, latestUserMessage],
            CancellationToken.None);

        var expectedQuery = expectedIncludeHistory
            ? string.Join(Environment.NewLine, earlierUserMessage.Content, latestUserMessage.Content)
            : latestUserMessage.Content;
        Assert.Equal(expectedQuery, result.RetrievalQuery);
    }

    [Fact]
    public async Task SelectAsync_SendsTypedSystemOneQuestions()
    {
        var latestUserMessage = Message.Create(MessageRole.User, "A book question.", []);
        string? requestPath = null;
        string? capturedRequestBody = null;
        var responseBody = CreateSystemOneResponse(0.99, (0, 0.99));
        using var httpClient = CreateHttpClient(
            responseBody,
            (request, body) =>
            {
                requestPath = request.RequestUri?.AbsolutePath;
                capturedRequestBody = body;
            });
        var selector = CreateSelector(httpClient);

        await selector.SelectAsync([latestUserMessage], CancellationToken.None);

        Assert.Equal("/v1/systemone", requestPath);
        var requestBody = capturedRequestBody
            ?? throw new InvalidOperationException("The System One request was not captured.");
        using var requestDocument = JsonDocument.Parse(requestBody);
        var questions = requestDocument.RootElement.GetProperty("questions");
        Assert.Equal("tev1:4b", requestDocument.RootElement.GetProperty("model").GetString());
        var historyQuestion = Assert.Single(questions.EnumerateObject());
        Assert.Equal("message_0", historyQuestion.Name);
        Assert.Equal("noul", historyQuestion.Value.GetProperty("type").GetString());
    }

    private static string CreateSystemOneResponse(
        double retrievalNeededProbability,
        params (int MessageIndex, double RelevanceProbability)[] messageProbabilities)
    {
        var answers = new Dictionary<string, object>
        {
            ["requiresBookRetrieval"] = new
            {
                type = "noul",
                noul = retrievalNeededProbability
            }
        };
        foreach (var (messageIndex, relevanceProbability) in messageProbabilities)
        {
            answers.Add(
                $"message_{messageIndex}",
                new
                {
                    type = "noul",
                    noul = relevanceProbability
                });
        }

        return JsonSerializer.Serialize(new { model = "tev1:4b", answers });
    }

    private static ConversationContextSelector CreateSelector(HttpClient httpClient) =>
        new(httpClient, "tev1:4b", NullLogger<ConversationContextSelector>.Instance);

    private static HttpClient CreateHttpClient(
        string responseBody,
        Action<HttpRequestMessage, string>? onRequest = null) =>
        new(new StaticResponseHandler(responseBody, onRequest))
        {
            BaseAddress = new Uri("http://localhost:11435")
        };

    private sealed class StaticResponseHandler(
        string responseBody,
        Action<HttpRequestMessage, string>? onRequest) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var requestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            onRequest?.Invoke(request, requestBody);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json")
            };
        }
    }
}
