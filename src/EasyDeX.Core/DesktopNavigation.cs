using System.Text.RegularExpressions;

namespace EasyDeX.Core;

public static class DesktopNavigation
{
    static bool Valid(string package) => Regex.IsMatch(package, @"\A[a-zA-Z][a-zA-Z0-9_.]+\z");

    public static string[] Packages(string output) => output.Split('\n').Where(s => s.Contains('/'))
        .Select(s => s.Trim().Split('/')[0]).Where(Valid).Distinct().ToArray();

    public static string Launch(int display, string package)
    {
        if (display <= 0) throw new ArgumentOutOfRangeException(nameof(display));
        if (!Valid(package)) throw new ArgumentException("Invalid Android package.");
        return $"am start --display {display} -a android.intent.action.MAIN -c android.intent.category.LAUNCHER -p {package}";
    }

    public static bool? Locked(string policy)
    {
        var match = Regex.Match(policy, @"(?im)^\s*(?:mKeyguardShowing|isStatusBarKeyguard)\s*=\s*(true|false)\b");
        if (!match.Success)
            match = Regex.Match(policy, @"(?im)^\s*KeyguardServiceDelegate:?\s+showing=(true|false)\b");
        return match.Success ? bool.Parse(match.Groups[1].Value) : null;
    }
}
