using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MagicLibrary.Infrastructure.Chat;

public abstract class SystemOneClassifierBase(HttpClient httpClient, string model)
{
    private static readonly JsonSerializerOptions SerializerOptions =
        new(JsonSerializerDefaults.Web);

    protected string ModelName => model;

    protected async Task<SystemOneResponse?> SendAsync(
        object state,
        IReadOnlyDictionary<string, SystemOneQuestion> questions,
        CancellationToken cancellationToken)
    {
        var request = new SystemOneRequest(ModelName, state, questions);
        using var response = await httpClient.PostAsJsonAsync(
            "v1/systemone",
            request,
            SerializerOptions,
            cancellationToken);
        response.EnsureSuccessStatusCode();

        try
        {
            return await response.Content.ReadFromJsonAsync<SystemOneResponse>(
                SerializerOptions,
                cancellationToken);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    protected static bool TryGetProbability(
        SystemOneResponse? response,
        string questionKey,
        out double probability)
    {
        if (response?.Answers is { } answers &&
            answers.TryGetValue(questionKey, out var answer) &&
            answer is not null &&
            string.Equals(answer.Type, "noul", StringComparison.Ordinal) &&
            answer.Noul is { } value &&
            double.IsFinite(value) &&
            value is >= 0 and <= 1)
        {
            probability = value;
            return true;
        }

        probability = default;
        return false;
    }

    protected sealed record SystemOneRequest(
        [property: JsonPropertyName("model")]
        string Model,
        [property: JsonPropertyName("state")]
        object State,
        [property: JsonPropertyName("questions")]
        IReadOnlyDictionary<string, SystemOneQuestion> Questions);

    protected sealed record SystemOneQuestion(
        [property: JsonPropertyName("type")]
        string Type,
        [property: JsonPropertyName("instructions")]
        string Instructions);

    protected sealed record SystemOneResponse(
        [property: JsonPropertyName("answers")]
        Dictionary<string, SystemOneAnswer?>? Answers,
        [property: JsonPropertyName("usage")]
        SystemOneUsage? Usage);

    protected sealed record SystemOneUsage(
        [property: JsonPropertyName("input_tokens")]
        long? InputTokens,
        [property: JsonPropertyName("output_tokens")]
        long? OutputTokens);

    protected sealed record SystemOneAnswer(
        [property: JsonPropertyName("type")]
        string? Type,
        [property: JsonPropertyName("noul")]
        double? Noul);
}
