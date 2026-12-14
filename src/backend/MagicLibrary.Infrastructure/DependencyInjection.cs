using MagicLibrary.Application.ConfigurationOptions;
using MagicLibrary.Application.Chat;
using MagicLibrary.Application.KeywordExtraction;
using MagicLibrary.Application.Observability;
using MagicLibrary.Application.PdfProcessing;
using MagicLibrary.Core.Repositories.Documents;
using MagicLibrary.Core.Repositories.Vectors;
using MagicLibrary.Infrastructure.Chat;
using MagicLibrary.Infrastructure.EmbeddingGeneration;
using MagicLibrary.Infrastructure.KeywordExtraction;
using MagicLibrary.Infrastructure.PdfProcessing;
using MagicLibrary.Infrastructure.Repositories.Documents;
using MagicLibrary.Infrastructure.Repositories.Vectors;
using MagicLibrary.Infrastructure.StorageSetup;
using JasperFx;
using Marten;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using OllamaSharp;
using AiEmbeddingGenerator = Microsoft.Extensions.AI.IEmbeddingGenerator<string, Microsoft.Extensions.AI.Embedding<float>>;
using ApplicationEmbeddingGenerator = MagicLibrary.Application.EmbeddingGeneration.IEmbeddingGenerator;

namespace MagicLibrary.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("MagicLibrary");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Connection string 'MagicLibrary' must be configured.");
        }

        services.AddSingleton<NpgsqlDataSource>(_ =>
        {
            var dataSourceBuilder = new NpgsqlDataSourceBuilder(connectionString);
            dataSourceBuilder.UseVector();
            return dataSourceBuilder.Build();
        });

        services.AddOptions<KeywordExtractionOptions>()
            .Bind(configuration.GetSection(KeywordExtractionOptions.SectionName))
            .Validate(options => options.MaxResults > 0,
                "KeywordExtraction:MaxResults must be greater than zero.")
            .Validate(options => options.MaxGeneratedTokens > 0,
                "KeywordExtraction:MaxGeneratedTokens must be greater than zero.")
            .ValidateOnStart();

        services.AddOptions<VectorSearchOptions>()
            .Bind(configuration.GetSection(VectorSearchOptions.SectionName))
            .Validate(options => options.TopK > 0,
                "VectorSearch:TopK must be greater than zero.")
            .ValidateOnStart();

        services.AddOptions<TextChunkingOptions>()
            .Bind(configuration.GetSection(TextChunkingOptions.SectionName))
            .Validate(options => options.MaxChunkCharacters > 0,
                "TextChunking:MaxChunkCharacters must be greater than zero.")
            .Validate(options =>
                    options.OverlapCharacters >= 0 &&
                    options.OverlapCharacters < options.MaxChunkCharacters,
                "TextChunking:OverlapCharacters must be greater than or equal to zero and less than MaxChunkCharacters.")
            .ValidateOnStart();

        services.AddOptions<EmbeddingOptions>()
            .Bind(configuration.GetSection(EmbeddingOptions.SectionName))
            .Validate(options => !string.IsNullOrWhiteSpace(options.Provider),
                "Embedding:Provider must be configured.")
            .Validate(options =>
                    Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var baseAddress) &&
                    (baseAddress.Scheme == Uri.UriSchemeHttp || baseAddress.Scheme == Uri.UriSchemeHttps),
                "Embedding:BaseUrl must be an absolute HTTP or HTTPS URL.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Model),
                "Embedding:Model must be configured.")
            .Validate(options => options.Dimensions > 0,
                "Embedding:Dimensions must be greater than zero.")
            .ValidateOnStart();

        services.AddOptions<LibraryChatOptions>()
            .Bind(configuration.GetSection(LibraryChatOptions.SectionName))
            .Validate(options => IsValidStageOptions(options.SearchTermExtraction),
                "LibraryChat:SearchTermExtraction requires positive MaxOutputTokens and a valid ReasoningEffort.")
            .Validate(options => IsValidStageOptions(options.AnswerGeneration),
                "LibraryChat:AnswerGeneration requires positive MaxOutputTokens and a valid ReasoningEffort.")
            .ValidateOnStart();

        services.AddHttpClient("OllamaEmbedding", (serviceProvider, httpClient) =>
        {
            var embeddingOptions = serviceProvider.GetRequiredService<IOptions<EmbeddingOptions>>().Value;
            httpClient.BaseAddress = new Uri(embeddingOptions.BaseUrl);
        });
        services.AddTransient<AiEmbeddingGenerator>(serviceProvider =>
        {
            var client = new OllamaApiClient(
                serviceProvider.GetRequiredService<IHttpClientFactory>().CreateClient("OllamaEmbedding"));
            client.SelectedModel = serviceProvider
                .GetRequiredService<IOptions<EmbeddingOptions>>()
                .Value.Model;
            AiEmbeddingGenerator generator = client;
            return generator.AsBuilder()
                .UseOpenTelemetry(
                    sourceName: MagicLibraryTelemetry.AiClientSourceName,
                    configure: telemetryGenerator => telemetryGenerator.EnableSensitiveData = false)
                .Build();
        });
        services.AddTransient<ApplicationEmbeddingGenerator, EmbeddingGenerator>();

        var chatBaseUrl = configuration["Chat:BaseUrl"];
        if (!Uri.TryCreate(chatBaseUrl, UriKind.Absolute, out var chatBaseAddress) ||
            (chatBaseAddress.Scheme != Uri.UriSchemeHttp && chatBaseAddress.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException(
                "Chat:BaseUrl must be an absolute HTTP or HTTPS URL.");
        }

        var chatModel = configuration["Chat:Model"];
        if (string.IsNullOrWhiteSpace(chatModel))
        {
            throw new InvalidOperationException("Chat:Model must be configured.");
        }

        var systemOneBaseUrl = configuration["SystemOne:BaseUrl"];
        if (!Uri.TryCreate(systemOneBaseUrl, UriKind.Absolute, out var systemOneBaseAddress) ||
            (systemOneBaseAddress.Scheme != Uri.UriSchemeHttp &&
             systemOneBaseAddress.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException(
                "SystemOne:BaseUrl must be an absolute HTTP or HTTPS URL.");
        }

        var systemOneModel = configuration["SystemOne:Model"];
        if (string.IsNullOrWhiteSpace(systemOneModel))
        {
            throw new InvalidOperationException("SystemOne:Model must be configured.");
        }

        var chatTimeoutSeconds = configuration.GetValue<int?>("Chat:TimeoutSeconds") ?? 90;
        if (chatTimeoutSeconds <= 0)
        {
            throw new InvalidOperationException("Chat:TimeoutSeconds must be greater than zero.");
        }

        services.AddHttpClient("OllamaChat", (_, httpClient) =>
        {
            httpClient.BaseAddress = chatBaseAddress;
            httpClient.Timeout = TimeSpan.FromSeconds(chatTimeoutSeconds);
        });
        services.AddHttpClient("OllamaSystemOne", (_, httpClient) =>
        {
            httpClient.BaseAddress = systemOneBaseAddress;
            httpClient.Timeout = TimeSpan.FromSeconds(chatTimeoutSeconds);
        });
        services.AddTransient<IChatClient>(serviceProvider =>
            CreateChatClient(serviceProvider, chatModel));
        services.AddTransient<IConversationContextSelector>(serviceProvider =>
            new ConversationContextSelector(
                serviceProvider
                    .GetRequiredService<IHttpClientFactory>()
                    .CreateClient("OllamaSystemOne"),
                systemOneModel));
        services.AddTransient<IUserMessageRelevanceEvaluator>(serviceProvider =>
            new UserMessageRelevanceEvaluator(
                serviceProvider
                    .GetRequiredService<IHttpClientFactory>()
                    .CreateClient("OllamaSystemOne"),
                systemOneModel));
        services.AddTransient<IBookSearchTermExtractor>(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<LibraryChatOptions>>().Value;
            return new BookSearchTermExtractor(
                CreateChatClient(
                    serviceProvider,
                    chatModel,
                    options.SearchTermExtraction,
                    BookSearchTermExtractor.ResponseFormat),
                serviceProvider.GetRequiredService<IOptions<KeywordExtractionOptions>>(),
                chatModel);
        });
        services.AddScoped<ILibraryChatSearch, LibraryChatSearch>();
        services.AddTransient<ILibraryChatAgent>(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<LibraryChatOptions>>().Value;
            return ActivatorUtilities.CreateInstance<LibraryChatAgent>(
                serviceProvider,
                CreateChatClient(serviceProvider, chatModel, options.AnswerGeneration),
                chatModel);
        });
        services.AddTransient<IKeywordExtractor>(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<KeywordExtractionOptions>>();
            var keywordOptions = options.Value;
            var chatClient = CreateChatClient(
                serviceProvider,
                chatModel,
                new LibraryChatStageOptions
                {
                    MaxOutputTokens = keywordOptions.MaxGeneratedTokens,
                    ReasoningEffort = ReasoningEffort.None
                },
                ChatResponseFormat.Json);
            return new KeywordExtractor(
                chatClient,
                options,
                chatModel);
        });

        services.AddMarten(options =>
            {
                options.Connection(connectionString);
                options.Schema.Include<MagicLibraryDocumentRegistry>();
                options.AutoCreateSchemaObjects = AutoCreate.CreateOrUpdate;
            })
            .UseLightweightSessions();

        services.AddScoped<IBookReadRepository, BookReadRepository>();
        services.AddScoped<IBookWriteRepository, BookWriteRepository>();
        services.AddScoped<IIndexingJobReadRepository, IndexingJobReadRepository>();
        services.AddScoped<IIndexingJobWriteRepository, IndexingJobWriteRepository>();
        services.AddScoped<IConversationReadRepository, ConversationReadRepository>();
        services.AddScoped<IConversationWriteRepository, ConversationWriteRepository>();
        services.AddScoped<IDocumentChunkReadRepository, DocumentChunkReadRepository>();
        services.AddScoped<IDocumentChunkWriteRepository, DocumentChunkWriteRepository>();
        services.AddScoped<IPdfTextExtractor, PdfPigTextExtractor>();

        return services;
    }

    private static bool IsValidStageOptions(LibraryChatStageOptions? options) =>
        options is not null &&
        options.MaxOutputTokens > 0 &&
        Enum.IsDefined(options.ReasoningEffort);

    private static IChatClient CreateChatClient(
        IServiceProvider serviceProvider,
        string model,
        LibraryChatStageOptions? options = null,
        ChatResponseFormat? responseFormat = null)
    {
        var client = new OllamaApiClient(
            serviceProvider.GetRequiredService<IHttpClientFactory>().CreateClient("OllamaChat"))
        {
            SelectedModel = model
        };
        if (options is null && responseFormat is null)
        {
            IChatClient rawClient = client;
            return rawClient.AsBuilder()
                .UseOpenTelemetry(
                    sourceName: MagicLibraryTelemetry.AiClientSourceName,
                    configure: telemetryClient => telemetryClient.EnableSensitiveData = false)
                .Build();
        }

        IChatClient chatClient = client;
        return chatClient.AsBuilder()
            .ConfigureOptions(chatOptions =>
            {
                if (options is not null)
                {
                    chatOptions.MaxOutputTokens = options.MaxOutputTokens;
                    chatOptions.Reasoning = new ReasoningOptions { Effort = options.ReasoningEffort };
                }

                if (responseFormat is not null)
                {
                    chatOptions.ResponseFormat = responseFormat;
                }
            })
            .UseOpenTelemetry(
                sourceName: MagicLibraryTelemetry.AiClientSourceName,
                configure: telemetryClient => telemetryClient.EnableSensitiveData = false)
            .Build();
    }
}
