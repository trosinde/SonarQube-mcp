using SonarMcp.Core;
using SonarMcp.Core.Instances;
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
                sonar-mcp instance remove <name>

        add and set-token read the token from stdin (one line). Use a SonarQube user token
        with “Browse” on the wanted projects.
        """;

    public static async Task<int> RunAsync(string[] args, InstanceStore store, ServerSettings settings, TextReader input, TextWriter output, TextWriter error,
        Func<HttpMessageHandler>? handler = null, TimeProvider? time = null, CancellationToken ct = default)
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
                    var token = store.GetToken(instance);
                    var http = new SonarHttp(instance, token, settings, handler?.Invoke());
                    try
                    {
                        var (version, edition) = await SonarClient.DetectAsync(http, ct).ConfigureAwait(false);
                        var caps = ServerCapabilities.From(version, edition);
                        store.Update(instance.Id, i =>
                        {
                            i.Detected = new DetectedServer(version, edition, time.GetUtcNow());
                            i.LastAuthFailure = null;
                        });
                        var projects = await new SonarClient(http, caps).SearchProjectsAsync(ct).ConfigureAwait(false);
                        output.WriteLine($"{instance.Name}: SonarQube {caps.Version}, edition {caps.Edition ?? "unknown"}");
                        output.WriteLine($"Severity model: {caps.ModelName} – {string.Join(", ", caps.Severities)}");
                        output.WriteLine($"Accept transition: {caps.AcceptTransition} · Applications: {(caps.HasApplications ? "yes" : "no")} · Portfolios: {(caps.HasPortfolios ? "yes" : "no")}");
                        output.WriteLine($"Projects the token can browse: {projects.Count}");
                        return 0;
                    }
                    catch (SonarApiException ex)
                    {
                        if (ex.Kind == SonarErrorKind.Unauthorized)
                        {
                            store.Update(instance.Id, i => i.LastAuthFailure = time.GetUtcNow());
                        }

                        error.WriteLine(SecretScrubber.Scrub(ex.Message, token));
                        return 1;
                    }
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
