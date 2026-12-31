using System.Diagnostics;
using System.Text.RegularExpressions;

public record RankedFile(string Path, int Changes, int Fixes, double Score);

public static class Analyzer
{
    static readonly Regex FixWords=new(@"\b(fix|fixes|fixed|bug|hotfix)\b", RegexOptions.IgnoreCase);
    static readonly Regex NotBugs=new(
        @"\b(typos?|spelling|capitali[sz]ation|comments?|warnings?|readme|tests?|bump\w*|bodged merge|merge conflicts?|CA\d+)\b|\w+Tests\b",
        RegexOptions.IgnoreCase);

    public static async Task<List<RankedFile>> AnalyzeAsync(string url)
    {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        try
        {
            await Git("clone", "--bare", "--quiet", "--", url, folder);
            var log = await Git("-C", folder, "log", "--no-merges", "--name-only", "--pretty=format:@@%ct|%s");

            var changes=new Dictionary<string, int>();
            var fixes =new Dictionary<string, int>();
            var recent =new Dictionary<string, double>();
            var isFix =false;
            var weight =0.0;

            foreach (var line in log)
            {
                if (line.StartsWith("@@"))
                {
                    var parts = line[2..].Split('|', 2);
                    var date = DateTimeOffset.FromUnixTimeSeconds(long.Parse(parts[0]));
                    weight = Math.Exp(-(DateTimeOffset.UtcNow - date).TotalDays / 1000);
                    isFix = FixWords.IsMatch(parts[1]) && !NotBugs.IsMatch(parts[1]);
                }
                else if (IsSourceFile(line))
                {
                    changes[line]=changes.GetValueOrDefault(line)+1;
                    if (!isFix) continue;
                    fixes[line]=fixes.GetValueOrDefault(line) +1;
                    recent[line] =recent.GetValueOrDefault(line)+weight;
                }
            }

            var maxRecent=recent.Values.DefaultIfEmpty(1).Max();
            var maxChanges=changes.Values.DefaultIfEmpty(1).Max();
            var current=await Git("-C", folder, "ls-tree", "-r", "--name-only", "HEAD");

            return current.Where(IsSourceFile)
                .Select(f => new RankedFile(f,
                    changes.GetValueOrDefault(f),
                    fixes.GetValueOrDefault(f),
                    Math.Round(recent.GetValueOrDefault(f)/maxRecent
                             +changes.GetValueOrDefault(f)/(double)maxChanges, 3)))
                .OrderByDescending(f => f.Score)
                .Take(10)
                .ToList();
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

        static bool IsSourceFile(string path)
    {
        var name = path.Split('/').Last();
        string[] extensions = [".cs", ".js", ".jsx", ".ts", ".tsx", ".py", ".java"];
        string[] skipFolders = ["test", "tests", "__tests__", "spec", "benchmarks", "node_modules", "vendor", "dist"];

        return extensions.Any(name.EndsWith)
            && !path.StartsWith("bench")
            && !path.Split('/').Any(p => skipFolders.Contains(p) || p.EndsWith(".Test") || p.EndsWith(".Tests"))
            //test files
            && !Regex.IsMatch(name, @"\.(test|spec)\.[jt]sx?$|^test_.*\.py$|_test\.py$|^conftest\.py$|Tests?\.java$")
            //generated files
            && !Regex.IsMatch(name, @"\.Designer\.cs$|\.g\.cs$|^SharedVersion\.cs$|AssemblyInfo\.cs$|\.min\.js$|\.d\.ts$|_pb2\.py$");
    }

    static async Task<string[]> Git(params string[] args)
    {
        var start=new ProcessStartInfo("git") { RedirectStandardOutput = true };
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";   // never ask for a password
        foreach (var a in args) start.ArgumentList.Add(a);

        using var git=Process.Start(start)!;
        var output=await git.StandardOutput.ReadToEndAsync();
        await git.WaitForExitAsync();
        if (git.ExitCode != 0) throw new InvalidOperationException("Git failed.");
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }
}