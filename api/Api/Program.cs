using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

var builder=WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<AppDb>(o => o.UseSqlServer(
    builder.Configuration.GetConnectionString("Db"), s => s.EnableRetryOnFailure()));
var app=builder.Build();

//creates the database and tables the first time
using (var scope =app.Services.CreateScope())
    scope.ServiceProvider.GetRequiredService<AppDb>().Database.EnsureCreated();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapPost("/api/analyze",async (AnalyzeRequest request, AppDb db) =>
{
    var url = (request.Url ?? "").TrimEnd('/');
    if (url.Length > 200 || !Regex.IsMatch(url, @"^https://github\.com/[\w.-]+/[\w.-]+$"))
        return Results.BadRequest("Use a link like https://github.com/owner/repo");

    var dayAgo=DateTime.UtcNow.AddHours(-24);
    var saved =await db.Analyses.Include(a => a.Files)
        .Where(a => a.Url ==url && a.AnalyzedAt > dayAgo)
        .OrderByDescending(a => a.AnalyzedAt)
        .FirstOrDefaultAsync();
    var cached = saved != null;

    if (saved ==null)
    {
        try
        {
            var files=await Analyzer.AnalyzeAsync(url);
            saved =new Analysis
            {
                Url=url,
                AnalyzedAt = DateTime.UtcNow,
                Files=files.Select(f => new FileResult
                    { Path =f.Path, Changes =f.Changes,Fixes=f.Fixes,Score = f.Score }).ToList()
            };
            db.Analyses.Add(saved);
            await db.SaveChangesAsync();
        }
        catch (InvalidOperationException) { return Results.BadRequest("Could not read that repo."); }
    }

    return Results.Ok(new
    {
        url,
        cached,
        saved.AnalyzedAt,
        files=saved.Files.OrderByDescending(f => f.Score)
            .Select(f => new RankedFile(f.Path, f.Changes, f.Fixes, f.Score))
    });
});

var github = new HttpClient { BaseAddress = new Uri("https://api.github.com/") };
github.DefaultRequestHeaders.UserAgent.ParseAdd("pr-risk-map");

app.MapGet("/api/pull", async (string url, int number, AppDb db) =>
{
    url =url.TrimEnd('/');
    var match=Regex.Match(url, @"^https://github\.com/([\w.-]+)/([\w.-]+)$");
    var saved=await db.Analyses.Include(a => a.Files)
        .Where(a => a.Url == url)
        .OrderByDescending(a => a.AnalyzedAt)
        .FirstOrDefaultAsync();
    if (!match.Success || saved==null) return Results.BadRequest("Analyze the repo first.");

    //position of each file in the ranking (0 means most risky)
    var ranked = saved.Files.OrderByDescending(f => f.Score)
        .Select((file, position) => (file, position))
        .ToDictionary(x => x.file.Path);

    var result = new List<PullFile>();
    for (var page = 1; page <= 3; page++) //first 300 files
    {
        var response = await github.GetAsync(
            $"repos/{match.Groups[1]}/{match.Groups[2]}/pulls/{number}/files?per_page=100&page={page}");
        if (!response.IsSuccessStatusCode)
            return Results.BadRequest("Could not load that pull request. Check the number, or try again later.");

        var changed = await response.Content.ReadFromJsonAsync<JsonElement>();
        foreach (var item in changed.EnumerateArray())
        {
            var path = item.GetProperty("filename").GetString()!;
            var oldPath = item.TryGetProperty("previous_filename", out var p) ? p.GetString()! : path;

            if (ranked.TryGetValue(oldPath,out var found))
            {
                var share =(double)found.position /ranked.Count;
                var risk=share < 0.1 ? "High" : share<0.3 ? "Medium" : "Low";
                result.Add(new PullFile(path, risk, found.file.Score, found.file.Fixes));
            }
            else result.Add(new PullFile(path, "Not scored", null, null));
        }
        if (changed.GetArrayLength()<100) break;
    }
    return Results.Ok(result.OrderByDescending(f =>f.Score));
});

app.Run();

record AnalyzeRequest(string? Url);

record PullFile(string Path, string Risk, double? Score, int? Fixes);