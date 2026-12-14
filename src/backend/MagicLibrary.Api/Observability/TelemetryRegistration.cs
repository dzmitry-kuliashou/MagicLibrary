using MagicLibrary.Application.Observability;
using OpenTelemetry;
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
        var serviceVersion = typeof(TelemetryRegistration).Assembly.GetName().Version?.ToString() ?? "unknown";

        var openTelemetry = services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService("MagicLibrary.Api", serviceVersion: serviceVersion))
            .WithLogging(
                configureBuilder: _ => { },
                configureOptions: options =>
                {
                    options.IncludeFormattedMessage = true;
                    options.IncludeScopes = true;
                })
            .WithMetrics(metrics =>
            {
                metrics.AddAspNetCoreInstrumentation();
                metrics.AddRuntimeInstrumentation();
                // UseOpenTelemetry(sourceName) names both the ActivitySource and the Meter of the AI client middleware.
                metrics.AddMeter(MagicLibraryTelemetry.MeterName, MagicLibraryTelemetry.AiClientSourceName);
            })
            .WithTracing(tracing =>
            {
                tracing.AddAspNetCoreInstrumentation();
                tracing.AddHttpClientInstrumentation();
                tracing.AddSource(MagicLibraryTelemetry.ActivitySourceName, MagicLibraryTelemetry.AiClientSourceName);
            });

        // Cumulative points all carry the process start as their start time, so a series first recorded minutes
        // after startup has no zero baseline inside a rate() window. Delta points start at the previous export,
        // and the Collector's delta_to_cumulative processor turns that into a per-series start time close to the
        // first measurement. The short interval keeps that baseline within Grafana's minimum $__rate_interval.
        services.Configure<MetricReaderOptions>(options =>
        {
            options.TemporalityPreference = MetricReaderTemporalityPreference.Delta;
            options.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds = 15_000;
        });

        if (exportEnabled)
        {
            openTelemetry.UseOtlpExporter();
        }

        return services;
    }
}
