using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace GhostSocket.Core;

public enum HighlightTokenKind
{
    Default,
    IpAddress,
    InterfaceName,
    StateUp,
    StateDown,
    StateWarning,
    Prompt,
    Keyword,
    ErrorText
}

public sealed record HighlightSpan(int Start, int Length, HighlightTokenKind Kind);

/// <summary>
/// Rozpoznawanie wzorców wyjścia CLI urządzeń sieciowych (Cisco IOS/ASA/NX-OS, FortiGate, Juniper, Linux).
/// </summary>
public static partial class NetworkSyntaxHighlighter
{
    [GeneratedRegex(@"\b(?:(?:25[0-5]|2[0-4]\d|[01]?\d\d?)\.){3}(?:25[0-5]|2[0-4]\d|[01]?\d\d?)(?:/\d{1,2})?\b")]
    private static partial Regex Ipv4Regex();

    [GeneratedRegex(@"\b(?:GigabitEthernet|TenGigabitEthernet|FortyGigE|HundredGigE|FastEthernet|Ethernet|Port-channel|Loopback|Vlan|Tunnel|mgmt|wan\d*|lan\d*|port\d+|eth\d+|ens\d+|bond\d+)[\w./:-]*", RegexOptions.IgnoreCase)]
    private static partial Regex InterfaceRegex();

    [GeneratedRegex(@"\b(?:up|established|active|connected|forwarding|online|healthy|synchronized|reach(?:able)?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex UpStateRegex();

    [GeneratedRegex(@"\b(?:down|administratively down|err-disabled|disconnected|failed|error|critical|offline|denied|blocked|dropped)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DownStateRegex();

    [GeneratedRegex(@"\b(?:init|exstart|exchange|loading|standby|degraded|warning|timeout|retrying|pending)\b", RegexOptions.IgnoreCase)]
    private static partial Regex WarnStateRegex();

    public static List<HighlightSpan> AnalyzeLine(string line)
    {
        var spans = new List<HighlightSpan>();
        if (string.IsNullOrEmpty(line)) return spans;

        AddMatches(spans, line, DownStateRegex(), HighlightTokenKind.StateDown);
        AddMatches(spans, line, UpStateRegex(), HighlightTokenKind.StateUp);
        AddMatches(spans, line, WarnStateRegex(), HighlightTokenKind.StateWarning);
        AddMatches(spans, line, Ipv4Regex(), HighlightTokenKind.IpAddress);
        AddMatches(spans, line, InterfaceRegex(), HighlightTokenKind.InterfaceName);

        spans.Sort((a, b) => a.Start.CompareTo(b.Start));
        return spans;
    }

    private static void AddMatches(List<HighlightSpan> target, string line, Regex regex, HighlightTokenKind kind)
    {
        foreach (Match m in regex.Matches(line))
        {
            if (m.Success && m.Length > 0)
                target.Add(new HighlightSpan(m.Index, m.Length, kind));
        }
    }
}
