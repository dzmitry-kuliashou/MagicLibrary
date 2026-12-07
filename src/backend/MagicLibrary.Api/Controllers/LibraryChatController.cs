using System.Text.Json;
using MagicLibrary.Api.Observability;
using MagicLibrary.Api.Results;
using MagicLibrary.Application.Commands;
using MagicLibrary.Application.Conversations;
using MagicLibrary.Contract.Requests;
using Microsoft.AspNetCore.Mvc;

namespace MagicLibrary.Api.Controllers;

[ApiController]
[Route("librarychat")]
public sealed class LibraryChatController(
    ILibraryConversationOrchestrator conversationOrchestrator,
    ILogger<LibraryChatController> logger) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Post([FromBody] LibraryChatRequest request)
    {
        var cancellationToken = HttpContext.RequestAborted;
        var streamResult = await conversationOrchestrator.StreamAsync(
            new LibraryChatCommand(request.ConversationId, request.Message, request.BookId),
            cancellationToken);
        if (streamResult.IsError)
        {
            return streamResult.ToActionResult(_ => new EmptyResult());
        }

        Response.ContentType = "text/event-stream";
        using var telemetry = AiRequestTelemetry.StartRequest(logger, AiRequestOperation.Chat);
        try
        {
            await foreach (var streamEvent in streamResult.Value)
            {
                var (eventName, data) = streamEvent switch
                {
                    ChatStreamEvent.Status status =>
                        ("status", JsonSerializer.Serialize(new { conversationId = status.ConversationId })),
                    ChatStreamEvent.Thinking thinking =>
                        ("thinking", JsonSerializer.Serialize(new { delta = thinking.Delta })),
                    ChatStreamEvent.Text text =>
                        ("text", JsonSerializer.Serialize(new { delta = text.Delta })),
                    ChatStreamEvent.Completed =>
                        ("completed", "{}"),
                    ChatStreamEvent.Error error =>
                        ("error", JsonSerializer.Serialize(new { message = error.Message })),
                    _ => throw new ArgumentOutOfRangeException(nameof(streamEvent), streamEvent, null)
                };

                if (streamEvent is ChatStreamEvent.Completed)
                {
                    telemetry.Complete();
                }
                else if (streamEvent is ChatStreamEvent.Error)
                {
                    telemetry.Fail();
                }

                await Response.WriteAsync($"event: {eventName}\ndata: {data}\n\n", cancellationToken);
                await Response.Body.FlushAsync(cancellationToken);
            }
        }
        catch (Exception exception)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                telemetry.Cancel();
            }
            else
            {
                telemetry.Fail(exception.GetType());
            }

            throw;
        }

        return new EmptyResult();
    }
}
