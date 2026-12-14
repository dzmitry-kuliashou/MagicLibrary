using System.Diagnostics;
using System.Diagnostics.Metrics;
using MagicLibrary.Api.Observability;
using MagicLibrary.Application.Observability;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Xunit;

namespace MagicLibrary.UnitTests.Api.Observability;

public sealed class TelemetryRegistrationTests
{
    [Fact]
    public void Registration_EnablesMagicLibraryAndMiddlewareActivitySources()
    {
        using var provider = CreateServices("http://localhost:4317", enabled: true).BuildServiceProvider();
        using var tracerProvider = provider.GetRequiredService<TracerProvider>();
        using var stageSource = new ActivitySource(MagicLibraryTelemetry.ActivitySourceName);
        using var clientSource = new ActivitySource(MagicLibraryTelemetry.AiClientSourceName);

        using var stageActivity = stageSource.StartActivity("test-stage");
        using var clientActivity = clientSource.StartActivity("test-client");

        Assert.NotNull(stageActivity);
        Assert.NotNull(clientActivity);
    }

    [Fact]
    public void Registration_ExportsToConfiguredEndpointWhenEnabled()
    {
        using var provider = CreateServices("http://localhost:4317", enabled: true).BuildServiceProvider();

        var exporterOptions = provider.GetRequiredService<IOptionsMonitor<OtlpExporterOptions>>().CurrentValue;

        Assert.Equal(new Uri("http://localhost:4317"), exporterOptions.Endpoint);
    }

    [Fact]
    public void Registration_DisabledDoesNotRegisterOtlpExporter()
    {
        using var provider = CreateServices("http://localhost:4317", enabled: false).BuildServiceProvider();

        Assert.Empty(provider.GetServices<IConfigureOptions<OtlpExporterOptions>>());
    }

    [Fact]
    public void Registration_AddsServiceVersionToResource()
    {
        using var provider = CreateServices("http://localhost:4317", enabled: false).BuildServiceProvider();
        using var tracerProvider = provider.GetRequiredService<TracerProvider>();
        var expectedVersion = typeof(TelemetryRegistration).Assembly.GetName().Version?.ToString();

        var resource = GetResource(tracerProvider);

        Assert.Equal("MagicLibrary.Api", resource.Attributes.Single(attribute => attribute.Key == "service.name").Value);
        Assert.Equal(expectedVersion, resource.Attributes.Single(attribute => attribute.Key == "service.version").Value);
    }

    [Fact]
    public void Registration_RegistersMagicLibraryAndAiClientMeters()
    {
        var exportedNames = new List<string>();
        var services = CreateServices("http://localhost:4317", enabled: false);
        services.ConfigureOpenTelemetryMeterProvider(meters => meters.AddReader(
            new PeriodicExportingMetricReader(new NameCapturingMetricExporter(exportedNames))));
        using var provider = services.BuildServiceProvider();
        using var meterProvider = provider.GetRequiredService<MeterProvider>();

        MagicLibraryTelemetry.RequestDuration.Record(0.5);
        using var aiClientMeter = new Meter(MagicLibraryTelemetry.AiClientSourceName);
        aiClientMeter.CreateHistogram<long>("gen_ai.client.token.usage").Record(1);
        meterProvider.ForceFlush();

        Assert.Contains("magiclibrary.ai.request.duration", exportedNames);
        Assert.Contains("gen_ai.client.token.usage", exportedNames);
    }

    private sealed class NameCapturingMetricExporter(List<string> names) : BaseExporter<Metric>
    {
        public override ExportResult Export(in Batch<Metric> batch)
        {
            foreach (var metric in batch)
            {
                names.Add(metric.Name);
            }

            return ExportResult.Success;
        }
    }

    private static Resource GetResource(object provider)
    {
        var resourceAccessor = provider.GetType()
            .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            .First(method => method.ReturnType == typeof(Resource) && method.GetParameters().Length == 0);
        return (Resource)resourceAccessor.Invoke(provider, null)!;
    }

    private static ServiceCollection CreateServices(string endpoint, bool enabled)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OTEL_EXPORTER_OTLP_ENDPOINT"] = endpoint,
                ["Telemetry:Otlp:Enabled"] = enabled.ToString()
            })
            .Build();
        var services = new ServiceCollection();
        services.AddMagicLibraryTelemetry(configuration);
        return services;
    }
}
