using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace SonarSimulator;

/// <summary>One write the simulator accepted: endpoint, keys, transition and comment (test data only).</summary>
public sealed record SimWrite(string Endpoint, IReadOnlyList<string> Keys, string? Transition, string? Comment, string? TokenProfile);

/// <summary>One request the simulator answered (the token itself is never recorded).</summary>
public sealed record SimRequest(string Path, string Query, int Status, string? TokenProfile);

/// <summary>
/// SonarQube Web API simulator (GET endpoints the MCP server uses), as an ASP.NET Minimal API.
/// Behaves like the real server where the MCP server depends on it: authentication with a user token
/// (Basic with the token as user name, or Bearer), visibility per token, version- and edition-dependent
/// parameters and fields, facets, paging with the 10,000 limit, branches and pull requests. Faults on demand.
/// </summary>
public sealed class Simulator : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentQueue<SimRequest> _requests = new();
    private readonly ConcurrentQueue<SimWrite> _writes = new();
    private readonly object _dataGate = new();
    private int _clock;

    private Simulator(WebApplication app, SimulatorOptions options, SimData data)
    {
        _app = app;
        Options = options;
        Data = data;
    }

    public SimulatorOptions Options { get; }

    public SimData Data { get; }

    public FaultSchedule Faults { get; } = new();

    /// <summary>http://127.0.0.1:port/ – with trailing slash.</summary>
    public Uri BaseUrl { get; private set; } = new("http://127.0.0.1/");

    public IReadOnlyList<SimRequest> Requests => _requests.ToArray();

    public void ClearRequests() => _requests.Clear();

    /// <summary>Writes accepted by add_comment, do_transition and bulk_change.</summary>
    public IReadOnlyList<SimWrite> Writes => _writes.ToArray();

    public void ClearWrites() => _writes.Clear();

    /// <summary>Simulates someone changing a finding in SonarQube (new comment, new update date).</summary>
    public void Touch(string key) => Change(key, i => i, "max.muster", "Edited in SonarQube.");

    public static async Task<Simulator> StartAsync(SimulatorOptions? options = null, string url = "http://127.0.0.1:0", CancellationToken ct = default)
    {
        options ??= new SimulatorOptions();
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(url);
        var app = builder.Build();
        var sim = new Simulator(app, options, SimData.Sample(options.BulkIssues));
        sim.Map();
        await app.StartAsync(ct).ConfigureAwait(false);
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        sim.BaseUrl = new Uri(address.TrimEnd('/') + "/");
        return sim;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync().ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
    }

    // ---- pipeline --------------------------------------------------------------------------------

    private void Map()
    {
        _app.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path.Value ?? "";
            if (!path.StartsWith("/api/", StringComparison.Ordinal))
            {
                await next(ctx).ConfigureAwait(false);
                return;
            }

            if (Options.Latency > TimeSpan.Zero)
            {
                await Task.Delay(Options.Latency, ctx.RequestAborted).ConfigureAwait(false);
            }

            string? profile = null;
            try
            {
                if (Faults.Take(path) is { } fault && !await ApplyFaultAsync(ctx, fault).ConfigureAwait(false))
                {
                    return;
                }

                var isWrite = HttpMethods.IsPost(ctx.Request.Method) && path is "/api/issues/add_comment" or "/api/issues/do_transition" or "/api/issues/bulk_change";
                if (!HttpMethods.IsGet(ctx.Request.Method) && !isWrite)
                {
                    await Error(ctx, 405, "This simulator serves GET and the three issue write endpoints (POST) only.").ConfigureAwait(false);
                    return;
                }

                if (path != "/api/server/version")
                {
                    var token = Token(ctx.Request);
                    if (token is null || !Options.Tokens.TryGetValue(token, out var p) || p == TokenProfile.Expired)
                    {
                        await Error(ctx, 401, "").ConfigureAwait(false);
                        return;
                    }

                    profile = p.ToString();
                    ctx.Items["token"] = token;
                    ctx.Items["profile"] = p;
                }

                await next(ctx).ConfigureAwait(false);
            }
            finally
            {
                _requests.Enqueue(new SimRequest(path, ctx.Request.QueryString.Value ?? "", ctx.Response.StatusCode, profile));
            }
        });

        _app.MapGet("/api/server/version", () => Results.Text(Options.Version, "text/plain"));
        _app.MapGet("/api/navigation/global", () => Json(new JsonObject
        {
            ["edition"] = Options.Edition,
            ["version"] = Options.Version,
            ["productionDatabase"] = true,
        }));
        _app.MapGet("/api/components/search_projects", SearchProjects);
        _app.MapGet("/api/issues/search", SearchIssues);
        _app.MapGet("/api/issues/changelog", Changelog);
        _app.MapGet("/api/rules/show", ShowRule);
        _app.MapGet("/api/sources/lines", SourceLines);
        _app.MapGet("/api/project_branches/list", ListBranches);
        _app.MapGet("/api/project_pull_requests/list", ListPullRequests);
        _app.MapPost("/api/issues/add_comment", (Func<HttpContext, Task<IResult>>)AddCommentAsync);
        _app.MapPost("/api/issues/do_transition", (Func<HttpContext, Task<IResult>>)DoTransitionAsync);
        _app.MapPost("/api/issues/bulk_change", (Func<HttpContext, Task<IResult>>)BulkChangeAsync);
        _app.Map("/api/{**rest}", (HttpContext ctx) => ErrorResult(404, $"Unknown url : {ctx.Request.Path}"));

        // Control endpoints for tests that drive the simulator out of process.
        _app.MapPost("/_sim/faults", async (HttpContext ctx) =>
        {
            var fault = await JsonSerializer.DeserializeAsync<Fault>(ctx.Request.Body, JsonOptions, ctx.RequestAborted).ConfigureAwait(false);
            if (fault is null)
            {
                return Results.BadRequest();
            }

            Faults.Enqueue(fault);
            return Results.NoContent();
        });
        _app.MapDelete("/_sim/faults", () =>
        {
            Faults.Clear();
            return Results.NoContent();
        });
        _app.MapGet("/_sim/requests", () => Results.Json(Requests, JsonOptions));
        _app.MapGet("/_sim/writes", () => Results.Json(Writes, JsonOptions));
        _app.MapDelete("/_sim/writes", () =>
        {
            ClearWrites();
            return Results.NoContent();
        });
        _app.MapPost("/_sim/touch/{key}", (string key) =>
        {
            Touch(key);
            return Results.NoContent();
        });
        _app.MapDelete("/_sim/requests", () =>
        {
            ClearRequests();
            return Results.NoContent();
        });
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    /// <summary>Returns true when the request should continue normally afterwards.</summary>
    private static async Task<bool> ApplyFaultAsync(HttpContext ctx, Fault fault)
    {
        switch (fault.Kind)
        {
            case FaultKind.Slow:
                await Task.Delay(fault.DelayMilliseconds, ctx.RequestAborted).ConfigureAwait(false);
                return true;
            case FaultKind.Abort:
                ctx.Abort();
                return false;
            case FaultKind.TooManyRequests:
            case FaultKind.Unavailable:
                ctx.Response.Headers.RetryAfter = fault.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
                await Error(ctx, fault.Kind == FaultKind.TooManyRequests ? 429 : 503, "Simulated overload").ConfigureAwait(false);
                return false;
            default:
                var status = fault.Kind switch
                {
                    FaultKind.Unauthorized => 401,
                    FaultKind.Forbidden => 403,
                    _ => 404,
                };
                await Error(ctx, status, status == 403 ? "Insufficient privileges" : status == 404 ? "Not found" : "").ConfigureAwait(false);
                return false;
        }
    }

    private static string? Token(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        if (header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header[6..].Trim()));
                var colon = decoded.IndexOf(':', StringComparison.Ordinal);
                return colon < 0 ? decoded : decoded[..colon];
            }
            catch (FormatException)
            {
                return null;
            }
        }

        return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : null;
    }

    // ---- visibility ------------------------------------------------------------------------------

    private bool CanBrowse(HttpContext ctx, string project) =>
        !(ctx.Items["token"] as string == SimulatorOptions.NoAccessToken && Options.NoAccessProjects.Contains(project));

    private static bool IsAdmin(HttpContext ctx) => ctx.Items["profile"] is TokenProfile.Admin;

    // ---- endpoints -------------------------------------------------------------------------------

    private IResult SearchProjects(HttpContext ctx)
    {
        if (Check(ctx, ["ps", "p", "f", "filter", "facets", "s", "asc"]) is { } bad)
        {
            return bad;
        }

        var (ps, p, pagingError) = Paging(ctx, 100, 500);
        if (pagingError is not null)
        {
            return pagingError;
        }

        var visible = Data.Projects.Where(x => CanBrowse(ctx, x.Key)).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var withDate = (Q(ctx, "f") ?? "").Split(',').Contains("analysisDate");
        var components = new JsonArray(visible.Skip((p - 1) * ps).Take(ps).Select(x =>
        {
            var o = new JsonObject { ["key"] = x.Key, ["name"] = x.Name, ["qualifier"] = "TRK", ["visibility"] = "private" };
            if (withDate && x.AnalysisDate is not null)
            {
                o["analysisDate"] = x.AnalysisDate;
            }

            return (JsonNode)o;
        }).ToArray());
        return Json(new JsonObject
        {
            ["paging"] = new JsonObject { ["pageIndex"] = p, ["pageSize"] = ps, ["total"] = visible.Count },
            ["components"] = components,
        });
    }

    private IResult SearchIssues(HttpContext ctx)
    {
        var known = new List<string>
        {
            "projects", "componentKeys", "components", "rules", "issues", "types", "severities", "resolved", "statuses", "resolutions",
            "branch", "pullRequest", "ps", "p", "facets", "s", "asc", "additionalFields", "tags", "languages", "createdAfter", "inNewCodePeriod", "assignees",
        };
        if (Options.HasImpacts)
        {
            known.AddRange(["impactSoftwareQualities", "impactSeverities", "cleanCodeAttributeCategories"]);
        }

        if (Options.HasIssueStatuses)
        {
            known.Add("issueStatuses");
        }

        if (Check(ctx, known) is { } bad)
        {
            return bad;
        }

        var impactSeverities = Options.HasBlockerInfoImpacts ? new[] { "INFO", "LOW", "MEDIUM", "HIGH", "BLOCKER" } : ["LOW", "MEDIUM", "HIGH"];
        var checks = new (string Param, string[] Allowed)[]
        {
            ("impactSeverities", impactSeverities),
            ("impactSoftwareQualities", ["MAINTAINABILITY", "RELIABILITY", "SECURITY"]),
            ("severities", ["INFO", "MINOR", "MAJOR", "CRITICAL", "BLOCKER"]),
            ("types", ["CODE_SMELL", "BUG", "VULNERABILITY", "SECURITY_HOTSPOT"]),
            ("issueStatuses", ["OPEN", "CONFIRMED", "FALSE_POSITIVE", "ACCEPTED", "FIXED"]),
            ("statuses", ["OPEN", "CONFIRMED", "REOPENED", "RESOLVED", "CLOSED"]),
            ("resolved", ["true", "false", "yes", "no"]),
        };
        foreach (var (param, allowed) in checks)
        {
            foreach (var v in List(ctx, param))
            {
                if (!allowed.Contains(v, StringComparer.Ordinal))
                {
                    return ErrorResult(400, $"Value of parameter '{param}' ({v}) must be one of: [{string.Join(", ", allowed)}]");
                }
            }
        }

        var facetNames = new List<string> { "projects", "files", "rules", "types", "severities", "tags", "languages", "statuses", "resolutions", "assignees" };
        if (Options.HasImpacts)
        {
            facetNames.AddRange(["impactSoftwareQualities", "impactSeverities"]);
        }

        if (Options.HasIssueStatuses)
        {
            facetNames.Add("issueStatuses");
        }

        var facets = List(ctx, "facets");
        if (facets.FirstOrDefault(f => !facetNames.Contains(f)) is { } badFacet)
        {
            return ErrorResult(400, $"Value of parameter 'facets' ({badFacet}) must be one of: [{string.Join(", ", facetNames)}]");
        }

        // Like SonarQube: the file facet needs a project filter.
        if (facets.Contains("files") && List(ctx, "projects").Count + List(ctx, "componentKeys").Count + List(ctx, "components").Count == 0)
        {
            return ErrorResult(400, "Facet(s) 'files' require to also filter by project");
        }

        var (ps, p, pagingError) = Paging(ctx, 100, 500);
        if (pagingError is not null)
        {
            return pagingError;
        }

        if ((long)p * ps > 10_000)
        {
            return ErrorResult(400, $"Can return only the first 10000 results. {(long)p * ps}th result asked.");
        }

        // Scope: branch / pull request.
        var projects = List(ctx, "projects").Concat(List(ctx, "componentKeys")).Concat(List(ctx, "components")).ToList();
        var branch = Q(ctx, "branch");
        var pullRequest = Q(ctx, "pullRequest");
        if (branch == "main")
        {
            branch = null;
        }

        var unknownRef = false;
        foreach (var project in projects)
        {
            if (Data.Projects.All(x => x.Key != project))
            {
                return ErrorResult(404, $"Component key '{project}' not found");
            }

            // Like SonarQube 2026.x: an unknown branch or pull request is no 404, the search is just empty.
            unknownRef |= (branch is not null && !(Options.HasBranches && Data.Branches.GetValueOrDefault(project, []).Contains(branch)))
                || (pullRequest is not null && !(Options.HasBranches && Data.PullRequests.GetValueOrDefault(project, []).Contains(pullRequest)));
        }

        if (unknownRef && facets.Contains("files"))
        {
            return ErrorResult(400, "Facet(s) 'files' require to also filter by project");
        }

        IEnumerable<SimIssue> all = unknownRef ? [] : Data.Issues.Where(i => CanBrowse(ctx, i.Project));
        all = unknownRef ? all
            : pullRequest is not null ? all.Where(i => i.PullRequest == pullRequest)
            : branch is not null ? all.Where(i => i.Branch == branch || (i.Branch is null && i.PullRequest is null))
            : all.Where(i => i.Branch is null && i.PullRequest is null);

        var filters = new List<Func<SimIssue, bool>>();
        void Filter(string param, Func<SimIssue, IEnumerable<string>> values)
        {
            var wanted = List(ctx, param);
            if (wanted.Count > 0)
            {
                filters.Add(i => values(i).Any(wanted.Contains));
            }
        }

        Filter("projects", i => [i.Project]);
        Filter("componentKeys", i => [i.Project]);
        Filter("components", i => [i.Project, i.Component]);
        Filter("rules", i => [i.Rule]);
        Filter("issues", i => [i.Key]);
        Filter("types", i => [i.LegacyType]);
        Filter("severities", i => [i.LegacySeverity]);
        Filter("statuses", i => [i.Status]);
        Filter("issueStatuses", i => [i.IssueStatus]);
        Filter("resolutions", i => i.Resolution is null ? [] : [i.Resolution]);
        // Like SonarQube: with a quality filter, severities only count impacts of those qualities.
        var qualities = List(ctx, "impactSoftwareQualities");
        IEnumerable<SimImpact> Impacts(SimIssue i) => i.Impacts.Where(x => qualities.Count == 0 || qualities.Contains(x.Quality));
        Filter("impactSoftwareQualities", i => i.Impacts.Select(x => x.Quality));
        Filter("impactSeverities", i => Impacts(i).Select(x => ImpactSeverity(x.Severity)));
        if (Q(ctx, "resolved") is { } resolved)
        {
            var wantResolved = resolved is "true" or "yes";
            filters.Add(i => i.IsOpen != wantResolved);
        }

        var matching = all.Where(i => filters.All(f => f(i))).ToList();
        matching = Q(ctx, "s") == "FILE_LINE"
            ? matching.OrderBy(i => i.Component, StringComparer.Ordinal).ThenBy(i => i.Line).ToList()
            : matching.OrderBy(i => i.Key, StringComparer.Ordinal).ToList();
        if (Q(ctx, "asc") == "false")
        {
            matching.Reverse();
        }

        var additional = List(ctx, "additionalFields");
        var body = new JsonObject
        {
            ["total"] = matching.Count,
            ["p"] = p,
            ["ps"] = ps,
            ["paging"] = new JsonObject { ["pageIndex"] = p, ["pageSize"] = ps, ["total"] = matching.Count },
            ["issues"] = new JsonArray(matching.Skip((p - 1) * ps).Take(ps)
                .Select(i => (JsonNode)IssueJson(ctx, i, branch, additional.Contains("comments") || additional.Contains("_all"), additional.Contains("transitions") || additional.Contains("_all")))
                .ToArray()),
            ["components"] = new JsonArray(),
            ["facets"] = new JsonArray(facets.Select(f => (JsonNode)Facet(f, matching, impactSeverities, Impacts)).ToArray()),
        };
        return Json(body);
    }

    private JsonObject Facet(string property, List<SimIssue> issues, string[] impactSeverities, Func<SimIssue, IEnumerable<SimImpact>> impacts)
    {
        IEnumerable<(string Value, long Count)> values = property switch
        {
            "impactSeverities" => impactSeverities.Reverse().Select(s => (s, (long)issues.Count(i => impacts(i).Any(x => ImpactSeverity(x.Severity) == s)))),
            "impactSoftwareQualities" => new[] { "SECURITY", "RELIABILITY", "MAINTAINABILITY" }.Select(q => (q, (long)issues.Count(i => i.Impacts.Any(x => x.Quality == q)))),
            "severities" => Count(issues, i => i.LegacySeverity),
            "types" => Count(issues, i => i.LegacyType),
            "issueStatuses" => Count(issues, i => i.IssueStatus),
            "statuses" => Count(issues, i => i.Status),
            "rules" => Count(issues, i => i.Rule),
            "projects" => Count(issues, i => i.Project),
            "files" => Count(issues, i => i.File),
            "languages" => Count(issues, i => i.Rule.Split(':')[0]),
            _ => [],
        };
        return new JsonObject
        {
            ["property"] = property,
            ["values"] = new JsonArray(values.Select(v => (JsonNode)new JsonObject { ["val"] = v.Value, ["count"] = v.Count }).ToArray()),
        };
    }

    private static IEnumerable<(string, long)> Count(IEnumerable<SimIssue> issues, Func<SimIssue, string> key) =>
        issues.GroupBy(key).Select(g => (g.Key, (long)g.Count())).OrderByDescending(x => x.Item2).ThenBy(x => x.Key, StringComparer.Ordinal).Take(100);

    /// <summary>Impact severity as the simulated version reports it (BLOCKER/INFO only from 10.8).</summary>
    private string ImpactSeverity(string severity) =>
        Options.HasBlockerInfoImpacts ? severity : severity switch { "BLOCKER" => "HIGH", "INFO" => "LOW", _ => severity };

    private JsonObject IssueJson(HttpContext ctx, SimIssue i, string? branch, bool comments, bool transitions)
    {
        var o = new JsonObject
        {
            ["key"] = i.Key,
            ["rule"] = i.Rule,
            ["severity"] = i.LegacySeverity,
            ["component"] = i.Component,
            ["project"] = i.Project,
            ["line"] = i.Line,
            ["hash"] = Convert.ToHexString(Encoding.UTF8.GetBytes(i.Key)).ToLowerInvariant(),
            ["textRange"] = new JsonObject { ["startLine"] = i.Line, ["endLine"] = i.Line, ["startOffset"] = 8, ["endOffset"] = 40 },
            ["flows"] = new JsonArray(),
            ["status"] = i.Status,
            ["message"] = i.Message,
            ["effort"] = "10min",
            ["author"] = "max.muster@example.local",
            ["tags"] = new JsonArray(i.Rule == "java:S2077" ? ["cwe", "sql"] : Array.Empty<JsonNode>()),
            ["creationDate"] = "2026-11-02T09:30:00+0000",
            ["updateDate"] = i.UpdateDate,
            ["type"] = i.LegacyType,
            ["scope"] = "MAIN",
        };
        if (i.Resolution is { } r)
        {
            o["resolution"] = r;
        }

        if (branch is not null)
        {
            o["branch"] = branch;
        }

        if (i.PullRequest is not null)
        {
            o["pullRequest"] = i.PullRequest;
        }

        if (Options.HasImpacts)
        {
            o["cleanCodeAttribute"] = "CONVENTIONAL";
            o["cleanCodeAttributeCategory"] = "CONSISTENT";
            o["impacts"] = new JsonArray(i.Impacts.Select(x => (JsonNode)new JsonObject { ["softwareQuality"] = x.Quality, ["severity"] = ImpactSeverity(x.Severity) }).ToArray());
        }

        if (Options.HasIssueStatuses)
        {
            o["issueStatus"] = i.IssueStatus;
        }

        if (comments)
        {
            o["comments"] = new JsonArray(Data.Comments.GetValueOrDefault(i.Key, []).Select((c, n) => (JsonNode)new JsonObject
            {
                ["key"] = $"{i.Key}-c{n + 1}",
                ["login"] = c.Login,
                ["htmlText"] = "<p>" + WebUtility.HtmlEncode(c.Markdown) + "</p>",
                ["markdown"] = c.Markdown,
                ["updatable"] = false,
                ["createdAt"] = c.CreatedAt,
            }).ToArray());
        }

        if (transitions)
        {
            o["transitions"] = new JsonArray(Transitions(ctx, i).Select(t => (JsonNode)t).ToArray());
        }

        return o;
    }

    // ---- writes (Phase 2) ------------------------------------------------------------------------

    /// <summary>Transitions the token may apply: like SonarQube, only with Administer Issues.</summary>
    private string[] Transitions(HttpContext ctx, SimIssue i) =>
        !IsAdmin(ctx) ? []
        : i.IsOpen ? [i.IssueStatus == "OPEN" ? "confirm" : "unconfirm", Options.HasIssueStatuses ? "accept" : "wontfix", "falsepositive"]
        : i.IssueStatus is "ACCEPTED" or "FALSE_POSITIVE" ? ["reopen"]
        : [];

    private static string StatusAfter(string transition) => transition switch
    {
        "accept" or "wontfix" => "ACCEPTED",
        "falsepositive" => "FALSE_POSITIVE",
        "confirm" => "CONFIRMED",
        _ => "OPEN",
    };

    /// <summary>Applies a change and/or a comment to a finding with a new update date.</summary>
    private void Change(string key, Func<SimIssue, SimIssue> change, string? login, string? comment)
    {
        lock (_dataGate)
        {
            var index = Data.Issues.FindIndex(x => x.Key == key);
            if (index < 0)
            {
                return;
            }

            var date = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(Interlocked.Increment(ref _clock))
                .ToString("yyyy-MM-dd'T'HH:mm:ss'+0000'", CultureInfo.InvariantCulture);
            Data.Issues[index] = change(Data.Issues[index]) with { UpdateDate = date };
            if (comment is not null)
            {
                if (!Data.Comments.TryGetValue(key, out var list))
                {
                    Data.Comments[key] = list = [];
                }

                list.Add(new SimComment(login ?? "sim", comment, date));
            }
        }
    }

    private SimIssue? Writable(HttpContext ctx, string? key) =>
        Data.Issues.FirstOrDefault(i => i.Key == key && CanBrowse(ctx, i.Project));

    private static string Login(HttpContext ctx) => ctx.Items["profile"] is TokenProfile.Admin ? "admin" : "browse";

    private async Task<IResult> AddCommentAsync(HttpContext ctx)
    {
        var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted).ConfigureAwait(false);
        var issue = Writable(ctx, form["issue"]);
        var text = form["text"].ToString();
        if (issue is null)
        {
            return ErrorResult(404, $"Issue with key '{form["issue"]}' does not exist");
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return ErrorResult(400, "The 'text' parameter is missing");
        }

        Change(issue.Key, i => i, Login(ctx), text);
        _writes.Enqueue(new SimWrite("add_comment", [issue.Key], null, text, ctx.Items["profile"]?.ToString()));
        return Json(new JsonObject { ["issue"] = IssueJson(ctx, Writable(ctx, issue.Key)!, issue.Branch, false, true) });
    }

    private async Task<IResult> DoTransitionAsync(HttpContext ctx)
    {
        var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted).ConfigureAwait(false);
        var issue = Writable(ctx, form["issue"]);
        var transition = form["transition"].ToString();
        if (issue is null)
        {
            return ErrorResult(404, $"Issue with key '{form["issue"]}' does not exist");
        }

        if (!IsAdmin(ctx))
        {
            return ErrorResult(403, "Insufficient privileges");
        }

        if (!Transitions(ctx, issue).Contains(transition))
        {
            return ErrorResult(400, $"Transition from state {issue.IssueStatus} does not exist: {transition}");
        }

        Change(issue.Key, i => i with { IssueStatus = StatusAfter(transition) }, Login(ctx), null);
        _writes.Enqueue(new SimWrite("do_transition", [issue.Key], transition, null, ctx.Items["profile"]?.ToString()));
        return Json(new JsonObject { ["issue"] = IssueJson(ctx, Writable(ctx, issue.Key)!, issue.Branch, false, true) });
    }

    private async Task<IResult> BulkChangeAsync(HttpContext ctx)
    {
        var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted).ConfigureAwait(false);
        var keys = form["issues"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (keys.Length == 0)
        {
            return ErrorResult(400, "The 'issues' parameter is missing");
        }

        if (keys.Length > 500)
        {
            return ErrorResult(400, $"'issues' can contains only 500 values, got {keys.Length}");
        }

        var transition = form["do_transition"].ToString() is { Length: > 0 } t ? t : null;
        var comment = form["comment"].ToString() is { Length: > 0 } c ? c : null;
        var success = 0;
        foreach (var key in keys)
        {
            var issue = Writable(ctx, key);
            if (issue is null || (transition is not null && !Transitions(ctx, issue).Contains(transition)))
            {
                continue;
            }

            Change(key, i => transition is null ? i : i with { IssueStatus = StatusAfter(transition) }, Login(ctx), comment);
            success++;
        }

        _writes.Enqueue(new SimWrite("bulk_change", keys, transition, comment, ctx.Items["profile"]?.ToString()));
        return Json(new JsonObject { ["total"] = keys.Length, ["success"] = success, ["ignored"] = keys.Length - success, ["failures"] = 0 });
    }

    private IResult Changelog(HttpContext ctx)
    {
        if (Check(ctx, ["issue"]) is { } bad)
        {
            return bad;
        }

        var key = Q(ctx, "issue");
        var issue = Data.Issues.FirstOrDefault(i => i.Key == key);
        if (issue is null || !CanBrowse(ctx, issue.Project))
        {
            return ErrorResult(404, $"Issue with key '{key}' does not exist");
        }

        var field = Options.HasIssueStatuses ? "issueStatus" : "status";
        return Json(new JsonObject
        {
            ["changelog"] = new JsonArray(Data.Changelogs.GetValueOrDefault(issue.Key, []).Select(c => (JsonNode)new JsonObject
            {
                ["user"] = c.User,
                ["userName"] = c.UserName,
                ["creationDate"] = c.CreatedAt,
                ["diffs"] = new JsonArray(new JsonObject { ["key"] = field, ["oldValue"] = c.OldValue, ["newValue"] = c.NewValue }),
            }).ToArray()),
        });
    }

    private IResult ShowRule(HttpContext ctx)
    {
        if (Check(ctx, ["key", "actives", "organization"]) is { } bad)
        {
            return bad;
        }

        var key = Q(ctx, "key");
        if (key is null)
        {
            return ErrorResult(400, "The 'key' parameter is missing");
        }

        if (!Data.Rules.TryGetValue(key, out var rule))
        {
            return ErrorResult(404, $"Rule not found: {key}");
        }

        var legacy = new SimIssue("", "", "", 0, "", "", rule.Impacts);
        var o = new JsonObject
        {
            ["key"] = rule.Key,
            ["repo"] = rule.Language,
            ["name"] = rule.Name,
            ["lang"] = rule.Language,
            ["langName"] = rule.LanguageName,
            ["severity"] = legacy.LegacySeverity,
            ["type"] = legacy.LegacyType,
            ["status"] = "READY",
        };
        if (Options.AtLeast(9, 6))
        {
            o["descriptionSections"] = new JsonArray(rule.Sections.Select(s => (JsonNode)new JsonObject { ["key"] = s.Key, ["content"] = s.Html }).ToArray());
        }
        else
        {
            o["htmlDesc"] = string.Concat(rule.Sections.Select(s => s.Html));
        }

        if (Options.HasImpacts)
        {
            o["impacts"] = new JsonArray(rule.Impacts.Select(x => (JsonNode)new JsonObject { ["softwareQuality"] = x.Quality, ["severity"] = ImpactSeverity(x.Severity) }).ToArray());
        }

        return Json(new JsonObject { ["rule"] = o });
    }

    private IResult SourceLines(HttpContext ctx)
    {
        if (Check(ctx, ["key", "uuid", "from", "to", "branch", "pullRequest"]) is { } bad)
        {
            return bad;
        }

        var key = Q(ctx, "key") ?? "";
        var project = key.Split(':')[0];
        if (Data.Projects.All(p => p.Key != project) || !key.Contains(':', StringComparison.Ordinal))
        {
            return ErrorResult(404, $"Component key '{key}' not found");
        }

        if (!CanBrowse(ctx, project))
        {
            return ErrorResult(403, "Insufficient privileges");
        }

        if (Q(ctx, "branch") is { } branch && branch != "main" && !(Options.HasBranches && Data.Branches.GetValueOrDefault(project, []).Contains(branch)))
        {
            return ErrorResult(404, $"Component '{key}' on branch '{branch}' not found");
        }

        var lines = Data.Source(key);
        var from = Math.Max(1, Int(ctx, "from") ?? 1);
        var to = Math.Min(lines.Length, Int(ctx, "to") ?? lines.Length);
        return Json(new JsonObject
        {
            ["sources"] = new JsonArray(Enumerable.Range(from, Math.Max(0, to - from + 1)).Select(n => (JsonNode)new JsonObject
            {
                ["line"] = n,
                ["code"] = Highlight(lines[n - 1]),
                ["scmAuthor"] = "max.muster@example.local",
                ["scmDate"] = "2026-10-01T12:00:00+0000",
                ["duplicated"] = false,
                ["isNew"] = false,
            }).ToArray()),
        });
    }

    /// <summary>Like the real server: HTML-escaped code with syntax spans.</summary>
    private static string Highlight(string code) =>
        WebUtility.HtmlEncode(code).Replace("return ", "<span class=\"k\">return</span> ", StringComparison.Ordinal);

    private IResult ListBranches(HttpContext ctx)
    {
        if (Check(ctx, ["project"]) is { } bad)
        {
            return bad;
        }

        var project = Q(ctx, "project") ?? "";
        if (Data.Projects.FirstOrDefault(p => p.Key == project) is not { } proj)
        {
            return ErrorResult(404, $"Project '{project}' not found");
        }

        if (!CanBrowse(ctx, project))
        {
            return ErrorResult(403, "Insufficient privileges");
        }

        var list = new List<JsonNode>
        {
            new JsonObject
            {
                ["name"] = "main",
                ["isMain"] = true,
                ["type"] = "BRANCH",
                ["status"] = new JsonObject { ["qualityGateStatus"] = project == "SHOP" ? "ERROR" : "OK" },
                ["analysisDate"] = proj.AnalysisDate,
                ["excludedFromPurge"] = true,
            },
        };
        if (Options.HasBranches)
        {
            list.AddRange(Data.Branches.GetValueOrDefault(project, []).Select(b => (JsonNode)new JsonObject
            {
                ["name"] = b,
                ["isMain"] = false,
                ["type"] = "BRANCH",
                ["status"] = new JsonObject { ["qualityGateStatus"] = "OK" },
                ["analysisDate"] = "2026-12-02T08:00:00+0000",
                ["excludedFromPurge"] = false,
            }));
        }

        return Json(new JsonObject { ["branches"] = new JsonArray(list.ToArray()) });
    }

    private IResult ListPullRequests(HttpContext ctx)
    {
        if (Check(ctx, ["project"]) is { } bad)
        {
            return bad;
        }

        var project = Q(ctx, "project") ?? "";
        if (Data.Projects.All(p => p.Key != project))
        {
            return ErrorResult(404, $"Project '{project}' not found");
        }

        if (!CanBrowse(ctx, project))
        {
            return ErrorResult(403, "Insufficient privileges");
        }

        var prs = Options.HasBranches ? Data.PullRequests.GetValueOrDefault(project, []) : [];
        return Json(new JsonObject
        {
            ["pullRequests"] = new JsonArray(prs.Select(k => (JsonNode)new JsonObject
            {
                ["key"] = k,
                ["title"] = "Parameterize order queries",
                ["branch"] = "feature/orders",
                ["base"] = "main",
                ["status"] = new JsonObject { ["qualityGateStatus"] = "ERROR" },
                ["analysisDate"] = "2026-12-03T08:00:00+0000",
            }).ToArray()),
        });
    }

    // ---- helpers ---------------------------------------------------------------------------------

    private IResult? Check(HttpContext ctx, IReadOnlyCollection<string> known)
    {
        if (!Options.StrictParameters)
        {
            return null;
        }

        var unknown = ctx.Request.Query.Keys.FirstOrDefault(k => !known.Contains(k));
        return unknown is null ? null : ErrorResult(400, $"Unknown parameter '{unknown}' for SonarQube {Options.Version} (simulator is strict)");
    }

    private static (int Ps, int P, IResult? Error) Paging(HttpContext ctx, int defaultSize, int max)
    {
        var ps = Int(ctx, "ps") ?? defaultSize;
        var p = Int(ctx, "p") ?? 1;
        if (ps < 1 || ps > max)
        {
            return (0, 0, ErrorResult(400, $"'ps' value ({ps}) must be less than {max}"));
        }

        return p < 1 ? (0, 0, ErrorResult(400, $"'p' value ({p}) must be greater than 0")) : (ps, p, null);
    }

    private static string? Q(HttpContext ctx, string name) =>
        ctx.Request.Query.TryGetValue(name, out var v) && v.ToString() is { Length: > 0 } s ? s : null;

    private static List<string> List(HttpContext ctx, string name) =>
        (Q(ctx, name) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static int? Int(HttpContext ctx, string name) =>
        int.TryParse(Q(ctx, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : null;

    private static IResult Json(JsonObject body) => Results.Content(body.ToJsonString(), "application/json");

    private static IResult ErrorResult(int status, string message) =>
        Results.Content(new JsonObject { ["errors"] = new JsonArray(new JsonObject { ["msg"] = message }) }.ToJsonString(), "application/json", Encoding.UTF8, status);

    private static async Task Error(HttpContext ctx, int status, string message)
    {
        ctx.Response.StatusCode = status;
        if (message.Length > 0)
        {
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync(new JsonObject { ["errors"] = new JsonArray(new JsonObject { ["msg"] = message }) }.ToJsonString()).ConfigureAwait(false);
        }
    }
}
