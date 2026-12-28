using System.Diagnostics;
using System.Text.RegularExpressions;

if (args.Length == 0) { Console.WriteLine("Give me a repo folder."); return; }

var start = new ProcessStartInfo("git") { RedirectStandardOutput = true };
foreach (var a in new[] { "-C", args[0], "log", "--no-merges", "--name-only", "--pretty=format:@@%s" })
    start.ArgumentList.Add(a);

using var git = Process.Start(start)!;
var fixWords = new Regex(@"\b(fix|fixes|fixed|bug|hotfix)\b", RegexOptions.IgnoreCase);
var counts = new Dictionary<string, int>();
var isFix = false;

string? line;
while ((line = git.StandardOutput.ReadLine()) != null)
{
    if (line.StartsWith("@@"))          // a commit message
        isFix = fixWords.IsMatch(line);
    else if (isFix && line.Length > 0)  // a file changed by a fix
        counts[line] = counts.GetValueOrDefault(line) + 1;
}
git.WaitForExit();

foreach (var file in counts.OrderByDescending(f => f.Value).Take(10))
    Console.WriteLine($"{file.Value,4}  {file.Key}");