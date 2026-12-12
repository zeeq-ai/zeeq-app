using Microsoft.Extensions.Hosting;

namespace Zeeq.Core.Llm;

/// <summary>
/// Names OpenTelemetry sources emitted by the shared LLM client pipeline.
/// </summary>
public static class LlmTelemetry
{
    /// <summary>
    /// Activity source used by Microsoft.Extensions.AI chat-client instrumentation.
    /// </summary>
    public const string ActivitySourceName = "Zeeq.Llm";

    /// <summary>Capture message content by default only on a development host.</summary>
    public static bool CaptureContent(IServiceProvider services)
    {
        var development =
            services.GetService(typeof(IHostEnvironment)) is IHostEnvironment host
            && host.IsDevelopment();
        var setting = Environment.GetEnvironmentVariable("ZEEQ_LLM_CONTENT");
        if (development && setting is null)
        {
            setting = Environment.GetEnvironmentVariable("ZEEQ_LOCAL_LLM_CONTENT");
        }
        return setting is null
            ? development
            : setting == "1" || string.Equals(setting, "true", StringComparison.OrdinalIgnoreCase);
    }
}
