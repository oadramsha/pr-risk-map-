using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Text.Json;

if (args.Length==0) {
    Console.WriteLine("Give me a repo folder."); 
    return; 
    }
var repo=args[0];
var decay=args.Length >1 ? double.Parse(args[1]) :1000;
var bugs = args.Length > 2
    ? JsonSerializer.Deserialize<List<BugFix>>(File.ReadAllText(args[2]))
    : null;


//ead the history
var fixWords=new Regex(@"\b(fix|fixes|fixed|bug|hotfix)\b", RegexOptions.IgnoreCase);
var notBugs = new Regex(
    @"\b(typos?|spelling|capitali[sz]ation|comments?|warnings?|readme|tests?|bump\w*|bodged merge|merge conflicts?|CA\d+)\b|\w+Tests\b",
    RegexOptions.IgnoreCase);
var commits=new List<Commit>();
foreach (var line in Git("log", "--no-merges", "--name-only", "--pretty=format:@@%ct|%s"))
{
    if (line.StartsWith("@@"))
    {
        var parts=line[2..].Split('|', 2);
        var date=DateTimeOffset.FromUnixTimeSeconds(long.Parse(parts[0]));
        var isFix = fixWords.IsMatch(parts[1]) && !notBugs.IsMatch(parts[1]);
        commits.Add(new Commit(date, isFix, new List<string>()));
    }
    else if (IsSourceFile(line))
        commits[^1].Files.Add(line);
}

//current ranking
var now=DateTimeOffset.UtcNow;
var current = Git("ls-tree", "-r", "--name-only", "HEAD").Where(IsSourceFile).ToList();
Console.WriteLine("Riskiest files now:");
foreach (var file in Rank(current, commits, now).Combined.Take(10))
    Console.WriteLine($"  {file}");

//accuracy over three separate years
int tested = 0, risk = 0, count = 0, both = 0;
Console.WriteLine("\nPeriod        tested  risk  changes  combined");
for (var year = 1; year <=3; year++)
{
    var cutoff =now.AddYears(-year);
    var end =cutoff.AddYears(1);
    var sha =Git("rev-list", "-1", $"--before={cutoff.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}", "HEAD").FirstOrDefault();
    if (sha == null) continue;

    //only what was known at the cutoff
    var files=Git("ls-tree", "-r", "--name-only", sha).Where(IsSourceFile).ToList();
    var known=files.ToHashSet();
        var later = (bugs == null
        ? commits.Where(c => c.IsFix && c.Date >= cutoff && c.Date < end).SelectMany(c => c.Files)
        : bugs.Where(b => b.MergedAt >= cutoff && b.MergedAt < end).SelectMany(b => b.Files))
        .Where(known.Contains).ToList();
    if (later.Count==0) continue;

    var ranks=Rank(files, commits.Where(c => c.Date < cutoff).ToList(), cutoff);
    var size=Math.Max(1, files.Count /5); //top 20%
    int Caught(List<string> ranked) => later.Count(ranked.Take(size).ToHashSet().Contains);

    int r = Caught(ranks.Risk), c = Caught(ranks.Changes), b = Caught(ranks.Combined);
    tested += later.Count; risk += r; count += c; both += b;
    Print($"{year} year(s) ago", later.Count, r, c, b);
}
if (tested > 0) Print("All", tested, risk, count, both);
else Console.WriteLine("Not enough data.");

void Print(string name, int n, int r, int c, int b) =>
    Console.WriteLine($"{name,-13} {n,6}  {100.0 * r/n,3:F0}%  {100.0 * c/n,6:F0}%  {100.0 * b/n,7:F0}%");

(List<string> Risk, List<string> Changes, List<string> Combined) Rank(
    List<string> files, List<Commit> history, DateTimeOffset asOf)
{
    var fix=new Dictionary<string, double>();
    var changes=new Dictionary<string, int>();
    foreach (var c in history)
        foreach (var f in c.Files)
        {
            changes[f] = changes.GetValueOrDefault(f) + 1;
            if (c.IsFix)
                fix[f] = fix.GetValueOrDefault(f) + Math.Exp(-(asOf - c.Date).TotalDays / decay);
        }

    var maxFix =fix.Values.DefaultIfEmpty(1).Max();
    var maxChanges=changes.Values.DefaultIfEmpty(1).Max();

    return (
        files.OrderByDescending(f => fix.GetValueOrDefault(f)).ToList(),
        files.OrderByDescending(f => changes.GetValueOrDefault(f)).ToList(),
        files.OrderByDescending(f => fix.GetValueOrDefault(f) /maxFix
                                   + changes.GetValueOrDefault(f)/(double)maxChanges).ToList());
}

List<string> Git(params string[] gitArgs)
{
    var start = new ProcessStartInfo("git") { RedirectStandardOutput = true };
    foreach (var a in new[] { "-C", repo }.Concat(gitArgs))
        start.ArgumentList.Add(a);
    using var git=Process.Start(start)!;
    var lines =git.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
    git.WaitForExit();
    return lines;
}

bool IsSourceFile(string path)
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

record Commit(DateTimeOffset Date, bool IsFix, List<string> Files);
record BugFix(DateTimeOffset MergedAt, List<string> Files);