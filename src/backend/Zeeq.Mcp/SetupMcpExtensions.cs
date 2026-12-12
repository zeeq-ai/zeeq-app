using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Zeeq.Mcp;

/// <summary>
/// Service registration extensions for the Zeeq MCP server.
/// </summary>
public static class SetupMcpExtensions
{
    /// <summary>
    /// Adds the Zeeq MCP server and tool discovery.
    /// </summary>
    public static IServiceCollection AddZeeqMcp(
        this IServiceCollection services,
        IHostEnvironment environment
    )
    {
        var name = environment.IsDevelopment() ? "Zeeq MCP (local dev)" : "Zeeq MCP";

        services
            .AddZeeqCodeReviewToolset()
            .AddScoped<RepositoryPromptRenderer>()
            .AddScoped<IDynamicPromptsService, DynamicPromptsService>()
            .AddMcpServer(options =>
            {
                options.ServerInfo = new()
                {
                    Name = name,
                    Description =
                        "Zeeq model context protocol (MCP) server for canonical docs, code reviews, and telemetry",
                    Version = "1.0.0", // TODO: Make this driven by release process.
                    Icons =
                    [
                        new()
                        {
                            Source = "https://zeeq.ai/android-chrome-192x192.png",
                            MimeType = "image/png",
                            Sizes = ["192x192"],
                        },
                        new()
                        {
                            Source = "https://zeeq.ai/favicon.svg",
                            MimeType = "image/svg+xml",
                            Sizes = ["any"],
                        },
                    ],
                    WebsiteUrl = "https://zeeq.ai",
                };

                options.ServerInstructions = """
                    Zeeq provides:
                    - Search and read canonical documentation to produce high quality code
                    - Code review tools to run expert code reviews efficiently and retrieve findings

                    Prefer working in known library to scope tool usage.

                    <session_bootstrap>
                    Call `list_documents` once near session start / first research for the compact knowledge index; `list_libraries` only when library scope is unknown.
                    </session_bootstrap>

                    <research_flow>
                    Zeeq has a library of canonical documentation available
                    zeeq:// path prefixes are requests to use the Zeeq MCP to read a document in the library

                    1. `search_sections` for guidance/rationale/constraints/edge cases;
                    2. `search_code_snippets` for local patterns/boilerplate/tests/API shapes;
                    3. `read_document_by_path` for full docs context;
                    4. `search_documents` for efficient full-text search.
                    </research_flow>

                    <document_authoring>
                    Documents are canonical. Change them deliberately.
                    - Read metadata before editing. Synced documents must be edited at their origin.
                    - Change guidance only when it is wrong, stale, or missing; never to make a task pass.
                    - Show the user the diff or draft and get approval before writing.
                    - Match the document's tone, voice, style, headings, terminology and formatting.
                    - Created documents are live and agent-authored; tell the user their path.
                    </document_authoring>

                    <code_review_usage>
                    <agent_review>
                    - `expert_code_review`: review a diff and follow up on fixes;
                    </agent_review>
                    <pr_findings>
                    - `get_review_findings`: retrieve the latest findings for a PR or branch;
                    - `get_cart_findings`: retrieve a human reviewer's saved findings when asked.
                    </pr_findings>
                    After either flow, use `triage_review_finding` to propose or clear a finding disposition. Set confirmed=true only after explicit user confirmation of that specific disposition, and supply the exact confirmation quote. Otherwise surface the web confirmation URL.
                    </code_review_usage>

                    Pay attention to tool trigger conditions <tool_name.triggers> and <tool_name.flow> to know when and how to use the tool effectively.
                    """;
            })
            .WithHttpTransport(options =>
            {
                options.Stateless = true;
            })
            // Observe authorization failures as well as argument and library guards.
            .WithRequestFilters(filters =>
            {
                filters.AddCallToolFilter(next =>
                    (context, token) =>
                        McpCallTelemetry.MeasureAsync(context.Params, token, () =>
                            next(context, token)
                        )
                );
            })
            .AddAuthorizationFilters()
            .WithZeeqMcpFilters()
            .WithZeeqDynamicPrompts()
            .WithToolsFromAssembly(typeof(SetupMcpExtensions).Assembly);

        return services;
    }
}
