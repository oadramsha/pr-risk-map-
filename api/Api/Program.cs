using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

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

app.Run();

record AnalyzeRequest(string? Url);