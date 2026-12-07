using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using MagicLibrary.Application.Observability;

namespace MagicLibrary.UnitTests.Observability;

internal sealed class TelemetryListenerFixture : IDisposable
{
    private readonly ConcurrentQueue<Activity> _activities = new();
    private readonly ConcurrentQueue<TelemetryMeasurement> _measurements = new();
    private readonly ActivityListener _activityListener;
    private readonly MeterListener _meterListener;

    public TelemetryListenerFixture()
    {
        _activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == MagicLibraryTelemetry.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => _activities.Enqueue(activity)
        };
        ActivitySource.AddActivityListener(_activityListener);

        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == MagicLibraryTelemetry.MeterName)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            }
        };
        _meterListener.SetMeasurementEventCallback<long>(RecordMeasurement);
        _meterListener.SetMeasurementEventCallback<double>(RecordMeasurement);
        _meterListener.Start();
    }

    public IReadOnlyCollection<Activity> Activities => _activities.ToArray();

    public IReadOnlyCollection<TelemetryMeasurement> Measurements => _measurements.ToArray();

    public void Dispose()
    {
        _activityListener.Dispose();
        _meterListener.Dispose();
    }

    private void RecordMeasurement<T>(
        Instrument instrument,
        T value,
        ReadOnlySpan<KeyValuePair<string, object?>> tags,
        object? state)
        where T : struct
    {
        _measurements.Enqueue(new TelemetryMeasurement(
            instrument.Name,
            value,
            tags.ToArray().ToDictionary(tag => tag.Key, tag => tag.Value)));
    }
}

internal sealed record TelemetryMeasurement(
    string InstrumentName,
    object Value,
    IReadOnlyDictionary<string, object?> Tags);
