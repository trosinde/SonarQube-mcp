using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SonarMcp.Core.Sonar;

/// <summary>
/// <see cref="ISonarClient"/> over the SonarQube Web API. Read-only: only GET endpoints.
/// Translates the model-neutral <see cref="IssueQuery"/> into the parameters of the server's version.
/// </summary>
public sealed partial class SonarClient(SonarHttp http, ServerCapabilities capabilities) : ISonarClient
{
    public ServerCapabilities Capabilities { get; } = capabilities;

    public SonarHttp Http => http;

    /// <summary>Version (api/server/version) and edition (api/navigation/global) of a server.</summary>
    public static async Task<(string Version, string? Edition)> DetectAsync(SonarHttp http, CancellationToken ct)
    {
        var version = (await http.GetTextAsync("api/server/version", [], ct).ConfigureAwait(false)).Trim();
        if (ServerCapabilities.ParseVersion(version).Major == 0)
        {
            throw new SonarApiException(SonarErrorKind.InvalidResponse, $"“{http.InstanceName}” does not look like SonarQube (api/server/version answered “{Shorten(version)}”) – check the URL.");
        }

        string? edition = null;
        try
        {
            edition = (await http.GetJsonAsync("api/navigation/global", [], ct).ConfigureAwait(false))["edition"]?.GetValue<string>();
        }
        catch (SonarApiException ex) when (ex.Kind is SonarErrorKind.Forbidden or SonarErrorKind.NotFound or SonarErrorKind.InvalidResponse)
        {
            // Edition stays unknown; functions that need it are then not offered.
        }

        return (version, edition);
    }

    public async Task<IReadOnlyList<SonarProject>> SearchProjectsAsync(CancellationToken ct)
    {
        var result = new List<SonarProject>();
        for (var page = 1; page <= 100; page++)
        {
            var json = await http.GetJsonAsync("api/components/search_projects", [Q("ps", "500"), Q("p", page), Q("f", "analysisDate")], ct).ConfigureAwait(false);
            foreach (var c in Array(json["components"]))
            {
                result.Add(new SonarProject(Str(c, "key")!, Str(c, "name") ?? Str(c, "key")!, Date(Str(c, "analysisDate"))));
            }

            var total = Long(json["paging"]?["total"]) ?? result.Count;
            if (result.Count >= total || Array(json["components"]).Count == 0)
            {
                break;
            }
        }

        return result;
    }

    public async Task<IssuePage> SearchIssuesAsync(IssueQuery query, CancellationToken ct)
    {
        var json = await http.GetJsonAsync("api/issues/search", IssueParameters(query, Capabilities), ct).ConfigureAwait(false);
        var issues = Array(json["issues"]).Select(i => ParseIssue(i!, Capabilities)).ToList();
        var facets = new Dictionary<FacetKind, IReadOnlyList<FacetValue>>();
        foreach (var f in Array(json["facets"]))
        {
            var kind = FacetFromApi(Str(f, "property"));
            if (kind is null)
            {
                continue;
            }

            facets[kind.Value] = Array(f!["values"])
                .Select(v => new FacetValue(NormalizeFacetValue(kind.Value, Str(v, "val") ?? ""), Long(v!["count"]) ?? 0))
                .Where(v => v.Count > 0)
                .ToList();
        }

        var total = Long(json["paging"]?["total"]) ?? Long(json["total"]) ?? issues.Count;
        return new IssuePage(total, issues, facets);
    }

    public async Task<RuleInfo> GetRuleAsync(string ruleKey, CancellationToken ct)
    {
        var json = await http.GetJsonAsync("api/rules/show", [Q("key", ruleKey)], ct).ConfigureAwait(false);
        return ParseRule(json["rule"] ?? throw new SonarApiException(SonarErrorKind.InvalidResponse, $"Rule {ruleKey}: answer without “rule”."), Capabilities);
    }

    public async Task<IReadOnlyList<SourceLine>> GetSourceLinesAsync(string component, int from, int to, string? branch, string? pullRequest, CancellationToken ct)
    {
        var json = await http.GetJsonAsync("api/sources/lines",
            [Q("key", component), Q("from", Math.Max(1, from)), Q("to", Math.Max(1, to)), Q("branch", branch), Q("pullRequest", pullRequest)], ct).ConfigureAwait(false);
        return Array(json["sources"]).Select(s => new SourceLine((int)(Long(s!["line"]) ?? 0), HtmlText.Code(Str(s, "code")))).ToList();
    }

    public async Task<IReadOnlyList<BranchInfo>> ListBranchesAsync(string project, CancellationToken ct)
    {
        var json = await http.GetJsonAsync("api/project_branches/list", [Q("project", project)], ct).ConfigureAwait(false);
        return Array(json["branches"]).Select(b => new BranchInfo(
            Str(b, "name") ?? "",
            b!["isMain"]?.GetValue<bool>() ?? false,
            Str(b, "type"),
            Str(b!["status"], "qualityGateStatus"),
            Date(Str(b, "analysisDate")),
            b["excludedFromPurge"]?.GetValue<bool>())).ToList();
    }

    public async Task<IReadOnlyList<PullRequestInfo>> ListPullRequestsAsync(string project, CancellationToken ct)
    {
        var json = await http.GetJsonAsync("api/project_pull_requests/list", [Q("project", project)], ct).ConfigureAwait(false);
        return Array(json["pullRequests"]).Select(p => new PullRequestInfo(
            Str(p, "key") ?? "",
            Str(p, "title"),
            Str(p, "branch"),
            Str(p, "base"),
            Str(p!["status"], "qualityGateStatus"),
            Date(Str(p, "analysisDate")))).ToList();
    }

    public async Task<IReadOnlyList<ChangelogEntry>> GetChangelogAsync(string issueKey, CancellationToken ct)
    {
        var json = await http.GetJsonAsync("api/issues/changelog", [Q("issue", issueKey)], ct).ConfigureAwait(false);
        return Array(json["changelog"]).Select(c => new ChangelogEntry(
            Date(Str(c, "creationDate")),
            Str(c, "userName") ?? Str(c, "user"),
            Array(c!["diffs"]).Select(d => new ChangelogDiff(Str(d, "key") ?? "", Str(d, "oldValue"), Str(d, "newValue"))).ToList())).ToList();
    }

    // ---- translation -------------------------------------------------------------------------

    internal static List<KeyValuePair<string, string?>> IssueParameters(IssueQuery q, ServerCapabilities caps)
    {
        var mqr = caps.Model == SeverityModel.Mqr;
        var p = new List<KeyValuePair<string, string?>>
        {
            Q("projects", Join(q.Projects)),
            Q("rules", Join(q.Rules)),
            Q("issues", Join(q.IssueKeys)),
            Q(mqr ? "impactSoftwareQualities" : "types", Join(q.Categories.Select(c => c.ApiValue(caps.Model)))),
            Q(mqr ? "impactSeverities" : "severities", Join(q.Severities.Select(s => s.ToUpperInvariant()))),
            Q("branch", q.Branch),
            Q("pullRequest", q.PullRequest),
            Q("ps", Math.Clamp(q.PageSize, 1, IssuePage.MaxPageSize)),
            Q("p", Math.Max(1, q.Page)),
        };

        if (q.OnlyOpen)
        {
            p.Add(caps.HasIssueStatuses ? Q("issueStatuses", "OPEN,CONFIRMED") : Q("resolved", "false"));
        }
        else if (q.OnlyResolvedByUser)
        {
            p.Add(caps.HasIssueStatuses ? Q("issueStatuses", "ACCEPTED,FALSE_POSITIVE") : Q("resolutions", "WONTFIX,FALSE-POSITIVE"));
        }

        if (q.Facets.Count > 0)
        {
            p.Add(Q("facets", string.Join(",", q.Facets.Select(f => FacetToApi(f, caps.Model)))));
        }

        if (q.SortByFileLine)
        {
            p.Add(Q("s", "FILE_LINE"));
            p.Add(Q("asc", "true"));
        }

        var additional = new List<string>();
        if (q.WithComments)
        {
            additional.Add("comments");
        }

        if (q.WithTransitions)
        {
            additional.Add("transitions");
        }

        if (additional.Count > 0)
        {
            p.Add(Q("additionalFields", string.Join(",", additional)));
        }

        return p;
    }

    internal static string FacetToApi(FacetKind kind, SeverityModel model) => (kind, model) switch
    {
        (FacetKind.Severity, SeverityModel.Mqr) => "impactSeverities",
        (FacetKind.Severity, _) => "severities",
        (FacetKind.Category, SeverityModel.Mqr) => "impactSoftwareQualities",
        (FacetKind.Category, _) => "types",
        (FacetKind.Rule, _) => "rules",
        (FacetKind.Project, _) => "projects",
        _ => "files",
    };

    private static FacetKind? FacetFromApi(string? property) => property switch
    {
        "impactSeverities" or "severities" => FacetKind.Severity,
        "impactSoftwareQualities" or "types" => FacetKind.Category,
        "rules" => FacetKind.Rule,
        "projects" => FacetKind.Project,
        "files" => FacetKind.File,
        _ => null,
    };

    private static string NormalizeFacetValue(FacetKind kind, string value) =>
        kind == FacetKind.Category && Categories.Parse(value) is { } c ? c.ToString() : value;

    internal static SonarIssue ParseIssue(JsonNode i, ServerCapabilities caps)
    {
        var impacts = Array(i["impacts"])
            .Select(x => Categories.Parse(Str(x, "softwareQuality")) is { } c ? new IssueImpact(c, Str(x, "severity") ?? "") : null)
            .Where(x => x is not null)
            .Select(x => x!)
            .ToList();

        string? severity;
        if (caps.Model == SeverityModel.Mqr && impacts.Count > 0)
        {
            severity = impacts.OrderBy(x => caps.Rank(x.Severity)).First().Severity;
        }
        else
        {
            severity = Str(i, "severity");
            if (caps.Model == SeverityModel.Legacy && impacts.Count == 0 && Categories.Parse(Str(i, "type")) is { } t && severity is not null)
            {
                impacts.Add(new IssueImpact(t, severity));
            }
        }

        var range = i["textRange"];
        return new SonarIssue
        {
            Key = Str(i, "key") ?? "",
            Rule = Str(i, "rule") ?? "",
            Project = Str(i, "project") ?? (Str(i, "component") ?? "").Split(':')[0],
            Component = Str(i, "component") ?? "",
            Branch = Str(i, "branch"),
            PullRequest = Str(i, "pullRequest"),
            Line = (int?)Long(i["line"]) ?? (int?)Long(range?["startLine"]),
            EndLine = (int?)Long(range?["endLine"]),
            Message = Str(i, "message") ?? "",
            Severity = severity,
            Impacts = impacts,
            Status = Str(i, "issueStatus") ?? Str(i, "status"),
            Resolution = Str(i, "resolution"),
            CreationDate = Date(Str(i, "creationDate")),
            UpdateDate = Date(Str(i, "updateDate")),
            Author = Str(i, "author"),
            Tags = Array(i["tags"]).Select(t => t?.GetValue<string>() ?? "").Where(t => t.Length > 0).ToList(),
            Comments = Array(i["comments"]).Select(c => new IssueComment(
                Date(Str(c, "createdAt")),
                Str(c, "login"),
                Str(c, "markdown") ?? HtmlText.Description(Str(c, "htmlText")))).ToList(),
            Transitions = Array(i["transitions"]).Select(t => t?.GetValue<string>() ?? "").Where(t => t.Length > 0).ToList(),
        };
    }

    internal static RuleInfo ParseRule(JsonNode r, ServerCapabilities caps)
    {
        var sections = Array(r["descriptionSections"])
            .Select(s => (Key: Str(s, "key") ?? "", Html: Str(s, "content") ?? ""))
            .Where(s => s.Html.Length > 0)
            .ToList();
        string description;
        if (sections.Count > 0)
        {
            description = string.Join("\n\n", sections.Select(s =>
                (s.Key is "" or "default" ? "" : "## " + SectionTitle(s.Key) + "\n\n") + HtmlText.Description(s.Html)));
        }
        else
        {
            description = HtmlText.Description(Str(r, "htmlDesc")) is { Length: > 0 } d ? d : Str(r, "mdDesc") ?? "";
        }

        var impacts = Array(r["impacts"])
            .Select(x => Categories.Parse(Str(x, "softwareQuality")) is { } c ? new IssueImpact(c, Str(x, "severity") ?? "") : null)
            .Where(x => x is not null)
            .Select(x => x!)
            .ToList();
        if (impacts.Count == 0 && Categories.Parse(Str(r, "type")) is { } t)
        {
            impacts.Add(new IssueImpact(t, Str(r, "severity") ?? ""));
        }

        var severity = caps.Model == SeverityModel.Mqr && impacts.Count > 0
            ? impacts.OrderBy(x => caps.Rank(x.Severity)).First().Severity
            : Str(r, "severity");

        return new RuleInfo
        {
            Key = Str(r, "key") ?? "",
            Name = Str(r, "name") ?? "",
            Language = Str(r, "langName") ?? Str(r, "lang"),
            Description = description,
            Impacts = impacts,
            Severity = severity,
        };
    }

    private static string SectionTitle(string key) => key switch
    {
        "introduction" => "Introduction",
        "root_cause" => "Why is this an issue?",
        "assess_the_problem" => "Assess the risk",
        "how_to_fix" => "How to fix it",
        "resources" => "Resources",
        _ => key.Replace('_', ' '),
    };

    // ---- JSON helpers --------------------------------------------------------------------------

    internal static KeyValuePair<string, string?> Q(string key, string? value) => new(key, value);

    internal static KeyValuePair<string, string?> Q(string key, int value) => new(key, value.ToString(CultureInfo.InvariantCulture));

    private static string? Join(IEnumerable<string> values)
    {
        var list = values.Where(v => !string.IsNullOrWhiteSpace(v)).ToList();
        return list.Count == 0 ? null : string.Join(",", list);
    }

    internal static IReadOnlyList<JsonNode?> Array(JsonNode? node) => node is JsonArray a ? a.ToList() : [];

    internal static string? Str(JsonNode? node, string name)
    {
        var v = node?[name];
        return v is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : v?.ToString();
    }

    internal static long? Long(JsonNode? node) =>
        node is JsonValue v ? (v.TryGetValue<long>(out var l) ? l : v.TryGetValue<int>(out var i) ? i : v.TryGetValue<string>(out var s) && long.TryParse(s, CultureInfo.InvariantCulture, out l) ? l : null) : null;

    /// <summary>SonarQube dates look like "2013-05-13T17:55:39+0200" (offset without colon).</summary>
    internal static DateTimeOffset? Date(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var fixedOffset = OffsetWithoutColon().Replace(value.Trim(), "$1:$2");
        return DateTimeOffset.TryParse(fixedOffset, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
    }

    private static string Shorten(string s) => s.Length <= 60 ? s : s[..60] + "…";

    [GeneratedRegex(@"([+-]\d{2})(\d{2})$")]
    private static partial Regex OffsetWithoutColon();
}
