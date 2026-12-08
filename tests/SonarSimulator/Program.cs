using System.Globalization;
using SonarSimulator;

// Standalone: dotnet run --project tests/SonarSimulator -- [--port 9000] [--version 10.8.0.100206] [--edition enterprise] [--bulk 0] [--latency-ms 0] [--lenient]
string Arg(string name, string fallback)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
}

if (args.Contains("--help"))
{
    Console.WriteLine("SonarQube Web API simulator. Options: --port N --version V --edition community|developer|enterprise|datacenter --bulk N --latency-ms N --lenient");
    return 0;
}

var options = new SimulatorOptions
{
    Version = Arg("--version", "10.8.0.100206"),
    Edition = Arg("--edition", "enterprise"),
    BulkIssues = int.Parse(Arg("--bulk", "0"), CultureInfo.InvariantCulture),
    Latency = TimeSpan.FromMilliseconds(int.Parse(Arg("--latency-ms", "0"), CultureInfo.InvariantCulture)),
    StrictParameters = !args.Contains("--lenient"),
};

await using var sim = await Simulator.StartAsync(options, $"http://127.0.0.1:{Arg("--port", "9000")}");
Console.WriteLine($"SonarQube simulator {options.Version} ({options.Edition}) at {sim.BaseUrl}");
Console.WriteLine($"Tokens: {SimulatorOptions.BrowseToken} (browse), {SimulatorOptions.AdminToken} (administer issues), {SimulatorOptions.NoAccessToken} (no access to OPS), {SimulatorOptions.ExpiredToken} (expired)");
Console.WriteLine("Ctrl+C to stop.");
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};
try
{
    await Task.Delay(Timeout.Infinite, stop.Token);
}
catch (OperationCanceledException)
{
}

return 0;
