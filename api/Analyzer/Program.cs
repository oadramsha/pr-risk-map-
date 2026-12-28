using System.Diagnostics;
using System.Text.RegularExpressions;

if (args.Length ==0) { 
    Console.WriteLine("Give me a repo folder."); 
    return; 
    }
var repo=args[0];

var start =new ProcessStartInfo("git") { 
    RedirectStandardOutput = true 
    };
foreach (var a in new[] { "-C", repo, "log", "--no-merges", "--name-only", "--pretty=format:@@%ct|%s" })
    start.ArgumentList.Add(a);

using var git=Process.Start(start)!;
var fixWords=new Regex(@"\b(fix|fixes|fixed|bug|hotfix)\b", RegexOptions.IgnoreCase);
var scores =new Dictionary<string, double>();
var fixes=new Dictionary<string, int>();
var now =DateTimeOffset.UtcNow;
var isFix=false;
var weight=0.0;

string? line;
while ((line = git.StandardOutput.ReadLine()) != null)
{
    if (line.StartsWith("@@"))
    {
        var parts =line[2..].Split('|', 2); //date, message
        var date=DateTimeOffset.FromUnixTimeSeconds(long.Parse(parts[0]));
        weight= Math.Exp(-(now - date).TotalDays / 90); //newer =bigger
        isFix=fixWords.IsMatch(parts[1]);
    }
    else if (isFix && IsSourceFile(line))
    {
        scores[line]=scores.GetValueOrDefault(line) +weight;
        fixes[line]=fixes.GetValueOrDefault(line)+1;
    }
}
git.WaitForExit();

Console.WriteLine("score  fixes  file");
foreach (var file in scores.OrderByDescending(f => f.Value).Take(10))
    Console.WriteLine($"{file.Value,5:F2} {fixes[file.Key],5} {file.Key}");

//C# files that still exist (not counting tests)
bool IsSourceFile(string path) =>
    path.EndsWith(".cs") &&
    !path.StartsWith("test") &&
    File.Exists(Path.Combine(repo, path));