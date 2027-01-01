using System.Text.RegularExpressions;

namespace EasyDeX.Core;

public static class DesktopNavigation
{
    public static bool? Locked(string policy)
    {
        var match = Regex.Match(policy, @"(?im)^\s*(?:mKeyguardShowing|isStatusBarKeyguard)\s*=\s*(true|false)\b");
        if (!match.Success)
            match = Regex.Match(policy, @"(?im)^\s*KeyguardServiceDelegate:?\s+showing=(true|false)\b");
        return match.Success ? bool.Parse(match.Groups[1].Value) : null;
    }
}
