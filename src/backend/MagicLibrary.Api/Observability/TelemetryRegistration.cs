using MagicLibrary.Application.Observability;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace MagicLibrary.Api.Observability;

public static class TelemetryRegistration
{
    public static IServiceCollection AddMagicLibraryTelemetry(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var exportEnabled = configuration.GetValue("Telemetry:Otlp:Enabled", true);
        var endpoint = configuration["Telemetry:Otlp:Endpoint"];
        var otlpEndpoint = exportEnabled && !string.IsNullOrWhiteSpace(endpoint)
            ? new Uri(endpoint, UriKind.Absolute)
            : null;

        services.AddLogging(logging => logging.AddOpenTelemetry(options =>
        {
            options.IncludeFormattedMessage = true;
            options.IncludeScopes = true;
            if (otlpEndpoint is not null)
            {
                options.AddOtlpExporter(exporterOptions => exporterOptions.Endpoint = otlpEndpoint);
            }
        }));

        var openTelemetry = services.AddOpenTelemetry();
        openTelemetry.ConfigureResource(resource => resource.AddService("MagicLibrary.Api"));
        openTelemetry.WithMetrics(metrics =>
        {
            metrics.AddAspNetCoreInstrumentation();
            metrics.AddMeter(MagicLibraryTelemetry.MeterName);
            metrics.AddView(
                "magiclibrary.ai.request.duration",
                new ExplicitBucketHistogramConfiguration
                {
                    Boundaries = MagicLibraryTelemetry.RequestDurationHistogramBoundariesSeconds.ToArray(),
                });
            metrics.AddView(
                "magiclibrary.ai.stage.duration",
                new ExplicitBucketHistogramConfiguration
                {
                    Boundaries = MagicLibraryTelemetry.StageDurationHistogramBoundariesSeconds.ToArray(),
                });
            metrics.AddView(
                "magiclibrary.ai.books.retrieved",
                new ExplicitBucketHistogramConfiguration
                {
                    Boundaries = MagicLibraryTelemetry.BooksRetrievedHistogramBoundaries.ToArray(),
                });

            if (otlpEndpoint is not null)
            {
                metrics.AddOtlpExporter(exporterOptions => exporterOptions.Endpoint = otlpEndpoint);
            }
        });

        openTelemetry.WithTracing(tracing =>
        {
            tracing.AddAspNetCoreInstrumentation();
            tracing.AddSource(MagicLibraryTelemetry.ActivitySourceName);

            if (otlpEndpoint is not null)
            {
                tracing.AddOtlpExporter(exporterOptions => exporterOptions.Endpoint = otlpEndpoint);
            }
        });

        return services;
    }
}
