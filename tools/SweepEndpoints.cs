#:property PublishAot=false

// Runs every endpoint in src/Catalog/endpoints.json through the built CLI with --dry-run, sending
// the spec's own example body, and checks that each builds the expected method and URL. Free and
// offline: --dry-run sends nothing. Build first, then from the repo root:
//
//   dotnet run tools/SweepEndpoints.cs

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

var root = Directory.GetCurrentDirectory();
var exe = Path.Combine(root, "src", "bin", "Debug", "net10.0", OperatingSystem.IsWindows() ? "DataForSeo.Console.exe" : "DataForSeo.Console");
if (!File.Exists(exe)) { Console.Error.WriteLine($"Build first: {exe} is missing."); return 1; }

var endpoints = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "src", "Catalog", "endpoints.json")))!["endpoints"]!.AsArray();
var listing = JsonNode.Parse(Run(["endpoints", "--json"]).Stdout)!["endpoints"]!.AsArray();
var commands = listing.ToDictionary(e => e!["path"]!.GetValue<string>(), e => e!["command"]!.GetValue<string>());

var temp = Directory.CreateTempSubdirectory("dataforseo-sweep");
var failures = new ConcurrentBag<string>();

Parallel.ForEach(endpoints, new ParallelOptions { MaxDegreeOfParallelism = 8 }, node =>
{
    var e = node!.AsObject();
    var path = e["path"]!.GetValue<string>();
    var method = e["method"]!.GetValue<string>();

    // Merged commands (locations [COUNTRY]) are listed under the path that has the parameter.
    var command = commands.GetValueOrDefault(path) ?? commands.GetValueOrDefault(path + "/{country}");
    if (command is null) { failures.Add($"{path}: not listed by 'endpoints'"); return; }

    var args = command.Split(' ').Skip(1).Where(w => !w.StartsWith('<') && !w.StartsWith('[')).ToList();
    var expected = path;
    foreach (var p in e["pathParams"]?.AsArray() ?? [])
    {
        args.Add("XYZ123");
        expected = expected.Replace("{" + p!["name"]!.GetValue<string>() + "}", "XYZ123");
    }
    args.AddRange(["--dry-run", "--json"]);

    if (method == "POST" && e["example"] is JsonNode example)
    {
        var file = Path.Combine(temp.FullName, Guid.NewGuid() + ".json");
        File.WriteAllText(file, example.ToJsonString());
        args.AddRange(["--data", "@" + file]);
    }

    var (exit, stdout, stderr) = Run(args);
    if (exit != 0) { failures.Add($"{path}: exit {exit}: {stderr.Trim()}"); return; }

    var got = JsonNode.Parse(stdout)!;
    if (got["method"]!.GetValue<string>() != method || !got["url"]!.GetValue<string>().EndsWith("/v3/" + expected))
        failures.Add($"{path}: built {got["method"]} {got["url"]}");
});

temp.Delete(recursive: true);
Console.WriteLine($"{endpoints.Count} endpoints, {failures.Count} failures");
foreach (var f in failures.Order()) Console.WriteLine(f);
return failures.IsEmpty ? 0 : 1;

(int Exit, string Stdout, string Stderr) Run(IEnumerable<string> arguments)
{
    var info = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
    foreach (var a in arguments) info.ArgumentList.Add(a);
    using var process = Process.Start(info)!;
    var stdout = process.StandardOutput.ReadToEndAsync();
    var stderr = process.StandardError.ReadToEndAsync();
    process.WaitForExit();
    return (process.ExitCode, stdout.Result, stderr.Result);
}
