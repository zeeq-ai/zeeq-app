using System.Diagnostics;
using OpenTelemetry;

namespace Zeeq.Runtime.Server.Setup;

/// <summary>Remove raw payloads while preserving failed spans and exception events.</summary>
internal sealed class OperationalTracePrivacy : BaseProcessor<Activity>
{
    public override void OnEnd(Activity activity)
    {
        foreach (var tag in activity.TagObjects)
        {
            if (
                tag.Key
                is "request_params"
                    or "request.body"
                    or "response.body"
                    or "url.full"
                    or "url.query"
                    or "http.url"
                    or "db.statement"
                    or "db.query.text"
                    or "query"
                    or "search.query"
                    or "http.request.header.authorization"
                    or "http.request.header.cookie"
                    or "http.response.header.set-cookie"
            )
            {
                activity.SetTag(tag.Key, null);
            }
        }
    }
}
