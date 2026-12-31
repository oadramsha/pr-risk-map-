using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

if (args.Length<2) { 
    Console.WriteLine("Use: owner repo"); 
    return; 
    }

var http = new HttpClient();
http.DefaultRequestHeaders.UserAgent.ParseAdd("pr-risk-map");
http.DefaultRequestHeaders.Authorization=
    new AuthenticationHeaderValue("Bearer", Environment.GetEnvironmentVariable("GITHUB_TOKEN"));

var query ="""
    query($owner: String!, $name: String!, $cursor: String) {
      repository(owner: $owner, name: $name) {
        pullRequests(states: MERGED, first: 25, after: $cursor,
                     orderBy: {field: CREATED_AT, direction: DESC}) {
          pageInfo { hasNextPage endCursor }
          nodes 
          {
            mergedAt
            files(first: 100) { nodes { path } }
            closingIssuesReferences(first: 10) {
              nodes { labels(first: 20) { nodes { name } } }
            }
          }
        }
      }
    }
    """;

var bugs = new List<BugFix>();
string? cursor = null;
var scanned = 0;

for (var page = 0; page<200; page++) //up to 5,000 pull requests
{
        JsonElement json = default;
    for (var attempt = 1; ; attempt++)
    {
        try
        {
            var response = await http.PostAsJsonAsync("https://api.github.com/graphql",
                new { query, variables = new { owner = args[0], name = args[1], cursor } });
            response.EnsureSuccessStatusCode();
            json = await response.Content.ReadFromJsonAsync<JsonElement>();
            break;
        }
        catch (Exception e) when (attempt < 5 && (e is HttpRequestException || e is TaskCanceledException))
        {
            Console.WriteLine($"Request failed, retrying ({attempt})...");
            await Task.Delay(attempt * 5000);
        }
    }
    if (json.TryGetProperty("errors", out var errors)) { Console.WriteLine(errors); break; }

    var prs=json.GetProperty("data").GetProperty("repository").GetProperty("pullRequests");
    foreach (var pr in prs.GetProperty("nodes").EnumerateArray())
    {
        scanned++;
        var isBug=pr.GetProperty("closingIssuesReferences").GetProperty("nodes").EnumerateArray()
            .SelectMany(i => i.GetProperty("labels").GetProperty("nodes").EnumerateArray())
            .Any(l => l.GetProperty("name").GetString()!.Contains("bug", StringComparison.OrdinalIgnoreCase));
        if (!isBug || pr.GetProperty("files").ValueKind == JsonValueKind.Null) continue;

        var files=pr.GetProperty("files").GetProperty("nodes").EnumerateArray()
            .Select(f => f.GetProperty("path").GetString()!).ToList();
        bugs.Add(new BugFix(pr.GetProperty("mergedAt").GetDateTimeOffset(), files));
    }

    Console.WriteLine($"Scanned {scanned} pull requests, found {bugs.Count} bug fixes");
    File.WriteAllText($"bugs-{args[1]}.json", JsonSerializer.Serialize(bugs));
    var info = prs.GetProperty("pageInfo");
    if (!info.GetProperty("hasNextPage").GetBoolean()) break;
    cursor = info.GetProperty("endCursor").GetString();
}


record BugFix(DateTimeOffset MergedAt, List<string> Files);