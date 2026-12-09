using SonarMcp.Core;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Permissions;
using SonarMcp.Core.Sonar;

namespace SonarMcp.Server;

/// <summary>
/// sonar-mcp instance … – sets up instances and tokens without the Manager (Change 1: configuration
/// by file and CLI). The token is read from stdin and stored with DPAPI; it is never printed.
/// </summary>
internal static class InstanceCommand
{
    public const string Usage = """
        Usage:  sonar-mcp instance list
                sonar-mcp instance add <name> <url> [--default] [--allow-http] [--expires yyyy-mm-dd]
                sonar-mcp instance set-token <name>
                sonar-mcp instance test <name>
                sonar-mcp instance hide <name> <projectKey>
                sonar-mcp instance unhide <name> <projectKey>
                sonar-mcp instance write <name> <projectKey> allowed|ask|blocked
                sonar-mcp instance remove <name>

        add and set-token read the token from stdin (one line). Use a SonarQube user token
        with “Browse” on the wanted projects. write sets the mode of the groups Comments and
        Status for one project (default Blocked: writing is off until switched on).
        """;

    public static async Task<int> RunAsync(string[] args, InstanceStore store, ServerSettings settings, TextReader input, TextWriter output, TextWriter error,
        Func<HttpMessageHandler>? handler = null, TimeProvider? time = null, CancellationToken ct = default, PermissionStore? permissions = null)
    {
        var rest = args.SkipWhile(a => a != "instance").Skip(1).ToList();
        var verb = rest.FirstOrDefault();
        var positional = rest.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        string Option(string name) => rest.SkipWhile(a => a != name).Skip(1).FirstOrDefault() ?? "";
        time ??= TimeProvider.System;

        try
        {
            switch (verb)
            {
                case "list":
                {
                    var all = store.GetAll();
                    if (all.Count == 0)
                    {
                        output.WriteLine("No instance configured.");
                        return 0;
                    }

                    foreach (var i in all)
                    {
                        var caps = i.Detected?.Capabilities;
                        output.WriteLine($"{i.Name}{(i.IsDefault ? " (default)" : "")}  {i.Url}  "
                            + (caps is null ? "not tested yet" : $"SonarQube {caps.Version} {caps.Edition} · model {caps.ModelName}")
                            + $"  · token {(store.HasToken(i) ? "stored" : "missing")}");
                    }

                    return 0;
                }

                case "add" when positional.Count >= 2:
                {
                    var instance = new Instance
                    {
                        Name = positional[0],
                        Url = positional[1],
                        IsDefault = rest.Contains("--default") || store.GetAll().Count == 0,
                        AllowHttp = rest.Contains("--allow-http"),
                        TokenExpiresAt = DateTimeOffset.TryParse(Option("--expires"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var exp) ? exp : null,
                    };
                    store.Save(instance, null);
                    output.WriteLine($"Instance {instance.Name} saved.");
                    return ReadAndStoreToken(store, instance, input, output, error);
                }

                case "set-token" when positional.Count >= 1:
                {
                    var instance = Find(store, positional[0]);
                    return ReadAndStoreToken(store, instance, input, output, error);
                }

                case "test" when positional.Count >= 1:
                {
                    var instance = Find(store, positional[0]);
                    var result = await new ConnectionTester(store, settings, time, handler).TestAsync(instance, ct: ct).ConfigureAwait(false);
                    if (!result.Ok)
                    {
                        error.WriteLine(result.Error);
                        return 1;
                    }

                    var caps = result.Capabilities!;
                    output.WriteLine($"{instance.Name}: SonarQube {caps.Version}, edition {caps.Edition ?? "unknown"}");
                    output.WriteLine($"Severity model: {caps.ModelName} – {string.Join(", ", caps.Severities)}");
                    output.WriteLine($"Accept transition: {caps.AcceptTransition} · Applications: {(caps.HasApplications ? "yes" : "no")} · Portfolios: {(caps.HasPortfolios ? "yes" : "no")}");
                    output.WriteLine($"Projects the token can browse: {result.Projects.Count}");
                    var writable = result.Rights.Count(r => r.Value.Write == RightValue.Yes);
                    var readOnly = result.Rights.Count(r => r.Value.Write == RightValue.No);
                    output.WriteLine($"Rights: may change the status in {writable}, read only in {readOnly}, without open findings {result.Rights.Count - writable - readOnly}");
                    return 0;
                }

                case "hide" or "unhide" when positional.Count >= 2:
                {
                    var instance = Find(store, positional[0]);
                    var key = positional[1];
                    store.Update(instance.Id, i =>
                    {
                        i.HiddenProjects.RemoveAll(p => p.Equals(key, StringComparison.OrdinalIgnoreCase));
                        if (verb == "hide")
                        {
                            i.HiddenProjects.Add(key);
                        }
                    });
                    output.WriteLine(verb == "hide" ? $"{key} is now not visible on {instance.Name}." : $"{key} is visible again on {instance.Name}.");
                    return 0;
                }

                case "write" when permissions is not null && positional.Count >= 3 && WriteMode(positional[2]) is { } mode:
                {
                    var instance = Find(store, positional[0]);
                    var key = positional[1];
                    permissions.Update(s =>
                    {
                        var p = s.ForProject(PermissionSettings.ProjectKey(instance.Id, key));
                        p.Groups[ToolGroup.Comments] = mode;
                        p.Groups[ToolGroup.Status] = mode;
                    });
                    var rights = instance.RightsFor(key);
                    output.WriteLine(mode switch
                    {
                        PermissionMode.Allowed => $"Writing in {key} on {instance.Name} is Allowed – sonar_comment and sonar_set_status run without asking.",
                        PermissionMode.Ask => $"Writing in {key} on {instance.Name} is Ask – every write needs approval in SonarQube MCP Manager.",
                        _ => $"Writing in {key} on {instance.Name} is Blocked.",
                    });
                    if (mode != PermissionMode.Blocked && rights.Write == RightValue.No)
                    {
                        output.WriteLine($"Note: the token may not change the status in {key} (Administer Issues missing); only comments are possible.");
                    }

                    return 0;
                }

                case "remove" when positional.Count >= 1:
                    if (!store.Remove(positional[0]))
                    {
                        error.WriteLine($"Unknown instance “{positional[0]}”.");
                        return 1;
                    }

                    output.WriteLine($"Instance {positional[0]} and its token removed.");
                    return 0;

                default:
                    error.WriteLine(Usage);
                    return 2;
            }
        }
        catch (Exception ex) when (ex is ConfigurationException or SecretUnreadableException or PlatformNotSupportedException)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static PermissionMode? WriteMode(string value) => value.ToLowerInvariant() switch
    {
        "allowed" => PermissionMode.Allowed,
        "ask" => PermissionMode.Ask,
        "blocked" => PermissionMode.Blocked,
        _ => null,
    };

    private static Instance Find(InstanceStore store, string name) =>
        store.Find(name) ?? throw new ConfigurationException($"Unknown instance “{name}”. Configured: {string.Join(", ", store.GetAll().Select(i => i.Name))}.");

    private static int ReadAndStoreToken(InstanceStore store, Instance instance, TextReader input, TextWriter output, TextWriter error)
    {
        if (!OperatingSystem.IsWindows())
        {
            output.WriteLine($"Tokens can only be stored on Windows (DPAPI). Here, set {InstanceStore.TokenVariable(instance)} in the environment.");
            return 0;
        }

        error.Write($"Token for {instance.Name} (input is not shown in the log): ");
        var token = input.ReadLine()?.Trim();
        if (string.IsNullOrEmpty(token))
        {
            error.WriteLine("No token entered – set it later with: sonar-mcp instance set-token " + instance.Name);
            return 1;
        }

        store.SetToken(instance, token);
        output.WriteLine($"Token for {instance.Name} stored encrypted. Check with: sonar-mcp instance test {instance.Name}");
        return 0;
    }
}
