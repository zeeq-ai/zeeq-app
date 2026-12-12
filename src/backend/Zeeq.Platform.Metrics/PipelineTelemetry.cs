using System.Diagnostics.Metrics;
using Zeeq.Telemetry;

namespace Zeeq.Platform.Metrics;

/// <summary>Metrics ingestion diagnostics are independent of the product meter.</summary>
[TelemetryManifest]
public static partial class PipelineTelemetryManifest;

[TelemetryRoot("zeeq.pipeline")]
internal static partial class PipelineTelemetry
{
    [Metric(Name = "captured", Unit = "{sample}")]
    internal static partial Counter<long> Captured { get; }

    [Metric(Name = "published", Unit = "{sample}")]
    internal static partial Counter<long> Published { get; }

    [Metric(Name = "failed", Unit = "{sample}")]
    internal static partial Counter<long> Failed { get; }

    [Metric(Name = "dropped", Unit = "{sample}")]
    internal static partial Counter<long> Dropped { get; }
}
