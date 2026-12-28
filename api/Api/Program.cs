using System.Text.RegularExpressions;

var app=WebApplication.CreateBuilder(args).Build();

app.MapPost("/api/analyze", async (AnalyzeRequest request) =>
{
    if (!Regex.IsMatch(request.Url ?? "", @"^https://github\.com/[\w.-]+/[\w.-]+$"))
        return Results.BadRequest("Use a link like https://github.com/owner/repo");

    try { return Results.Ok(await Analyzer.AnalyzeAsync(request.Url!)); }
    catch (InvalidOperationException) { return Results.BadRequest("Could not read that repo."); }
});

app.Run();

record AnalyzeRequest(string? Url);