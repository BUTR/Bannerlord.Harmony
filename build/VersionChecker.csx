#r "nuget: Newtonsoft.Json, 13.0.3"

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

using System.Threading.Tasks;

using Newtonsoft.Json;

// Prints 0 if a newer Harmony is available than the one last released, 2 if equal, 3 if the released one is newer, 1 on error.

public class NuGetVersions
{
    public required List<string> Versions { get; init; }
}

public class GitHubRelease
{
    [JsonProperty("tag_name")]
    public required string TagName { get; init; }
}

private static readonly string NuGet = "https://api.nuget.org/v3-flatcontainer/lib.harmony/index.json";
// The GitHub release is published by the same pipeline as the NexusMods and Steam ones
private static readonly string GitHubLatestRelease = "https://api.github.com/repos/BUTR/Bannerlord.Harmony/releases/latest";

// Only consider Harmony releases with the same major version as the one pinned in common.props
static string GetScriptDirectory([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

Version nuGetVersion;
Version releasedVersion;

try
{
    var pinnedHarmonyVersion = Version.Parse(XDocument.Load(Path.Combine(GetScriptDirectory(), "common.props")).Descendants("HarmonyVersion").First().Value);

    var client = new HttpClient();
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Bannerlord.Harmony-VersionChecker");
    var token = Environment.GetEnvironmentVariable("GITHUB_TOKEN");
    if (!string.IsNullOrEmpty(token))
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

    nuGetVersion = JsonConvert.DeserializeObject<NuGetVersions>(await client.GetStringAsync(NuGet))!.Versions
        .Where(x => !x.Contains('-'))
        .Select(Version.Parse)
        .Where(x => x.Major == pinnedHarmonyVersion.Major)
        .Max()!;
    releasedVersion = Version.Parse(JsonConvert.DeserializeObject<GitHubRelease>(await client.GetStringAsync(GitHubLatestRelease))!.TagName.TrimStart('v'));
}
catch (Exception)
{
    Console.WriteLine(1);
    return;
}

if (releasedVersion == nuGetVersion)
    Console.WriteLine(2);

if (releasedVersion > nuGetVersion)
    Console.WriteLine(3);

if (releasedVersion < nuGetVersion)
    Console.WriteLine(0);
