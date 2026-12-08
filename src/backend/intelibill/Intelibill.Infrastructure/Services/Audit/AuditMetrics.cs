using System.Diagnostics;
using System.Diagnostics.Metrics;
using Intelibill.Application.Common.Audit;

namespace Intelibill.Infrastructure.Services.Audit;

public sealed class AuditMetrics : IAuditFieldDropReporter
{
    public const string OutboxLagSecondsInstrument = "audit.outbox.lag_seconds";
    public const string ShippedEventsInstrument = "audit.shipped.events";
    public const string ShipFailuresInstrument = "audit.ship.failures";
    public const string TableSkippedInstrument = "audit.table.skipped";
    public const string ReadRecordingFailuresInstrument = "audit.read.recording_failures";
    public const string FieldsDroppedInstrument = "audit.event.fields_dropped";

    private readonly Counter<long> _shippedEvents;
    private readonly Counter<long> _shipFailures;
    private readonly Counter<long> _tableSkipped;
    private readonly Counter<long> _readRecordingFailures;
    private readonly Counter<long> _fieldsDropped;
    private readonly ObservableGauge<double> _outboxLagSeconds;
    private double _lagSeconds;

    public AuditMetrics(Meter meter)
    {
        ArgumentNullException.ThrowIfNull(meter);

        _shippedEvents = meter.CreateCounter<long>(
            ShippedEventsInstrument,
            unit: "{event}",
            description: "Total audit events shipped from the outbox to WORM Blob storage.");

        _shipFailures = meter.CreateCounter<long>(
            ShipFailuresInstrument,
            unit: "{failure}",
            description: "Audit shipping failures grouped by stage (blob, table, db).");

        _tableSkipped = meter.CreateCounter<long>(
            TableSkippedInstrument,
            unit: "{event}",
            description: "Audit events skipped from the 7-day Table search copy (out of window or lasting failure).");

        _readRecordingFailures = meter.CreateCounter<long>(
            ReadRecordingFailuresInstrument,
            unit: "{failure}",
            description: "Sensitive read requests refused because audit recording failed or was unmarked.");

        _fieldsDropped = meter.CreateCounter<long>(
            FieldsDroppedInstrument,
            unit: "{field}",
            description: "Audit event fields omitted at runtime by credential or personal-data redaction.");

        _outboxLagSeconds = meter.CreateObservableGauge(
            OutboxLagSecondsInstrument,
            observeValue: () => Volatile.Read(ref _lagSeconds),
            unit: "s",
            description: "Age in seconds of the oldest pending audit outbox event across all shops (0 when idle).");
    }

    public double CurrentOutboxLagSeconds => Volatile.Read(ref _lagSeconds);

    public void SetOutboxLagSeconds(double lagSeconds) =>
        Volatile.Write(ref _lagSeconds, Math.Max(0.0, lagSeconds));

    public void RecordShippedEvents(int count)
    {
        if (count > 0)
        {
            _shippedEvents.Add(count);
        }
    }

    public void RecordShipFailure(string stage)
    {
        TagList tags = [new("stage", stage)];
        _shipFailures.Add(1, tags);
    }

    public void RecordTableSkipped(int count)
    {
        if (count > 0)
        {
            _tableSkipped.Add(count);
        }
    }

    public void RecordReadRecordingFailure() =>
        _readRecordingFailures.Add(1);

    public void RecordFieldsDropped(int count)
    {
        if (count > 0)
        {
            _fieldsDropped.Add(count);
        }
    }
}
