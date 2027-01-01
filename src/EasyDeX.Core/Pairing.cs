using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace EasyDeX.Core;

public sealed class Pairing
{
    public string Service { get; } = "studio-" + RandomNumberGenerator.GetHexString(12, true);
    public string Password { get; } = RandomNumberGenerator.GetHexString(24, true);
    public string Payload => $"WIFI:T:ADB;S:{Service};P:{Password};;";

    public string? FindPairingEndpoint(string services) =>
        Discover(services, "_adb-tls-pairing._tcp").FirstOrDefault(s => s.Name == Service).Endpoint;

    public static string? FindConnection(string services, string pairingEndpoint, string pairResult)
    {
        var address = Bridge.Endpoint(pairingEndpoint).Split(':')[0];
        var guid = Regex.Match(pairResult, @"\[guid=([^\]]+)\]").Groups[1].Value;
        var matches = Discover(services, "_adb-tls-connect._tcp")
            .Where(s => s.Endpoint.StartsWith(address + ":", StringComparison.Ordinal))
            .Where(s => guid == "" || s.Name == guid)
            .Select(s => s.Endpoint).Distinct().ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    static IEnumerable<(string Name, string Endpoint)> Discover(string services, string type)
    {
        foreach (var line in services.Split('\n'))
        {
            var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != 3 || fields[1].TrimEnd('.') != type) continue;
            string address;
            try { address = Bridge.Endpoint(fields[2]); }
            catch (ArgumentException) { continue; }
            yield return (fields[0], address);
        }
    }
}
