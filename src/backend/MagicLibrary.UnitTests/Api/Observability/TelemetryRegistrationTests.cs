using System.Reflection;
using MagicLibrary.Api.Observability;
using MagicLibrary.Application.Observability;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenTelemetry.Logs;
using Xunit;

namespace MagicLibrary.UnitTests.Api.Observability;

public sealed class TelemetryRegistrationTests
{
    [Fact]
    public void HistogramBoundariesCoverLongRequestsAndBookCountResolution()
    {
        Assert.Contains(1800d, MagicLibraryTelemetry.RequestDurationHistogramBoundariesSeconds);
        Assert.Contains(900d, MagicLibraryTelemetry.StageDurationHistogramBoundariesSeconds);
        Assert.Equal(
            new double[] { 0, 1, 2, 3, 4, 5, 10, 20, 50 },
            MagicLibraryTelemetry.BooksRetrievedHistogramBoundaries);
    }

    [Fact]
    public void OpenTelemetryRegistration_EndpointEnablesAllSignals()
    {
        var services = CreateServices("http://localhost:4317");
        var servicesWithoutEndpoint = CreateServices(null);
        using var provider = services.BuildServiceProvider();
        using var providerWithoutEndpoint = servicesWithoutEndpoint.BuildServiceProvider();
        var loggerOptions = provider
            .GetRequiredService<IOptionsMonitor<OpenTelemetryLoggerOptions>>()
            .CurrentValue;
        var loggerOptionsWithoutEndpoint = providerWithoutEndpoint
            .GetRequiredService<IOptionsMonitor<OpenTelemetryLoggerOptions>>()
            .CurrentValue;

        Assert.Equal(
            1,
            GetProcessorFactoryCount(loggerOptions) -
            GetProcessorFactoryCount(loggerOptionsWithoutEndpoint));
        Assert.Equal(
            1,
            GetBuilderConfigurationCount(
                services,
                "OpenTelemetry.Metrics.IConfigureMeterProviderBuilder") -
            GetBuilderConfigurationCount(
                servicesWithoutEndpoint,
                "OpenTelemetry.Metrics.IConfigureMeterProviderBuilder"));
        Assert.Equal(
            1,
            GetBuilderConfigurationCount(
                services,
                "OpenTelemetry.Trace.IConfigureTracerProviderBuilder") -
            GetBuilderConfigurationCount(
                servicesWithoutEndpoint,
                "OpenTelemetry.Trace.IConfigureTracerProviderBuilder"));
    }

    [Fact]
    public void OpenTelemetryRegistration_MissingEndpointDoesNotExport()
    {
        var services = CreateServices(null);

        AssertNoExporterRegistrations(services);
    }

    [Fact]
    public void OpenTelemetryRegistration_DisabledOverridesConfiguredEndpoint()
    {
        var services = CreateServices("http://localhost:4317", enabled: false);

        AssertNoExporterRegistrations(services);
    }

    private static ServiceCollection CreateServices(string? endpoint, bool? enabled = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Telemetry:Otlp:Endpoint"] = endpoint
        };
        if (enabled is { } exporterEnabled)
        {
            settings["Telemetry:Otlp:Enabled"] = exporterEnabled.ToString();
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();
        var services = new ServiceCollection();
        services.AddMagicLibraryTelemetry(configuration);
        return services;
    }

    private static void AssertNoExporterRegistrations(ServiceCollection services)
    {
        using var provider = services.BuildServiceProvider();
        var loggerOptions = provider
            .GetRequiredService<IOptionsMonitor<OpenTelemetryLoggerOptions>>()
            .CurrentValue;

        Assert.Equal(0, GetProcessorFactoryCount(loggerOptions));
        Assert.Equal(
            8,
            GetBuilderConfigurationCount(
                services,
                "OpenTelemetry.Metrics.IConfigureMeterProviderBuilder"));
        Assert.Equal(
            6,
            GetBuilderConfigurationCount(
                services,
                "OpenTelemetry.Trace.IConfigureTracerProviderBuilder"));
    }

    private static int GetProcessorFactoryCount(OpenTelemetryLoggerOptions options)
    {
        var field = typeof(OpenTelemetryLoggerOptions).GetField(
            "ProcessorFactories",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var processorFactories = field.GetValue(options);
        Assert.NotNull(processorFactories);

        var count = processorFactories.GetType().GetProperty("Count")?.GetValue(processorFactories);
        return Assert.IsType<int>(count);
    }

    private static int GetBuilderConfigurationCount(
        ServiceCollection services,
        string serviceTypeName) =>
        services.Count(descriptor => descriptor.ServiceType.FullName == serviceTypeName);
}
