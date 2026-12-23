using System;
using System.Collections.Generic;
using System.Linq;

namespace GhostSocket.Core;

/// <summary>
/// Validates SSH/SFTP target components and jump hops against option injection (-oProxyCommand=...)
/// and whitespace/control-character smuggling.
/// </summary>
public static class SSHArgumentValidator
{
    public static string? ValidateComponent(string value, string label)
    {
        if (string.IsNullOrEmpty(value)) return null;
        if (value.StartsWith('-'))
            return $"Blocked {label}: cannot start with '-' (SSH option injection protection).";

        foreach (char ch in value)
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch))
                return $"Blocked {label}: contains whitespace or control characters.";
        }
        return null;
    }

    public static string? ValidateTarget(string hostname, string username, IEnumerable<string> jumpSpecs)
    {
        if (string.IsNullOrEmpty(hostname))
            return "Missing target hostname.";

        var err = ValidateComponent(hostname, "hostname") ?? ValidateComponent(username, "username");
        if (err is not null) return err;

        foreach (var spec in jumpSpecs)
        {
            err = ValidateComponent(spec, "jump host");
            if (err is not null) return err;
            if (spec.Contains(','))
                return "Blocked jump host: cannot contain ','.";
        }
        return null;
    }
}

/// <summary>
/// Prompt classifier for interactive SSH, Telnet, and two-stage OOB serial consoles.
/// </summary>
public static class TerminalPromptDetector
{
    public static string ExtractLastLine(string tail)
    {
        if (string.IsNullOrEmpty(tail)) return "";
        int idx = tail.LastIndexOfAny(['\r', '\n']);
        return (idx >= 0 ? tail[(idx + 1)..] : tail).Trim();
    }

    public static bool IsShellPrompt(string tail, string lastLine) =>
        tail.Contains("Last login:", StringComparison.Ordinal) ||
        lastLine.EndsWith('$') ||
        lastLine.EndsWith('#') ||
        lastLine.EndsWith('>');

    public static bool IsReturnToStartPrompt(string lowerLastLine) =>
        lowerLastLine.Contains("press return to get started", StringComparison.Ordinal) ||
        lowerLastLine.Contains("press enter to continue", StringComparison.Ordinal);

    public static bool IsAuthenticationFailure(string lowerLastLine) =>
        lowerLastLine.Contains("permission denied", StringComparison.Ordinal) ||
        lowerLastLine.Contains("authentication failed", StringComparison.Ordinal);

    public static bool IsUsernamePrompt(string lastLine, string lowerLastLine)
    {
        if (lastLine.Length > 120) return false;
        return lowerLastLine is "username:" or "login:" or "login as:" or "user:" or "user name:" ||
               lowerLastLine.EndsWith(" username:", StringComparison.Ordinal) ||
               lowerLastLine.EndsWith(" login:", StringComparison.Ordinal) ||
               lowerLastLine.EndsWith(" login as:", StringComparison.Ordinal) ||
               lowerLastLine.EndsWith(" user:", StringComparison.Ordinal);
    }

    public static bool IsPasswordPrompt(string lastLine, string lowerLastLine)
    {
        if (lastLine.Length > 120 || lowerLastLine.Contains("passphrase", StringComparison.Ordinal))
            return false;
        return lowerLastLine is "password:" or "passcode:" ||
               lowerLastLine.EndsWith("'s password:", StringComparison.Ordinal) ||
               lowerLastLine.EndsWith(" password:", StringComparison.Ordinal) ||
               lowerLastLine.EndsWith(" passcode:", StringComparison.Ordinal);
    }
}

public enum SSHTransportMode
{
    System,
    IpQoSDisabled
}

public sealed record TerminalCommandSpec(string ExecutableName, IReadOnlyList<string> Arguments);

public static class TerminalCommandBuilder
{
    public static IReadOnlyList<string> IpQoSArguments(SSHTransportMode mode) =>
        mode == SSHTransportMode.IpQoSDisabled ? ["-o", "IPQoS=none"] : [];

    public static IReadOnlyList<string> IdentityArguments(string? identityFile)
    {
        var trimmed = identityFile?.Trim();
        return string.IsNullOrEmpty(trimmed) ? [] : ["-i", trimmed];
    }

    public static IReadOnlyList<string> JumpArguments(IReadOnlyList<string> jumpSpecs, string? knownHostsPath = null)
    {
        if (jumpSpecs.Count == 0) return [];
        if (string.IsNullOrEmpty(knownHostsPath))
            return ["-J", string.Join(',', jumpSpecs)];

        string quotedKH = MacroExpander.QuoteArg(knownHostsPath);
        string proxyCmd = "";
        for (int i = 0; i < jumpSpecs.Count; i++)
        {
            var (target, port) = SplitJumpSpec(jumpSpecs[i]);
            string quotedTarget = MacroExpander.QuoteArg(target);
            string portFlag = port.HasValue ? $" -p {port.Value}" : "";
            string nestedProxy = i > 0 ? $" -o ProxyCommand={MacroExpander.QuoteArg(proxyCmd)}" : "";
            proxyCmd = $"ssh{portFlag}{nestedProxy} -o UserKnownHostsFile={quotedKH} -o StrictHostKeyChecking=accept-new -o KexAlgorithms=+diffie-hellman-group14-sha1 -o HostKeyAlgorithms=+ssh-rsa -o PubkeyAcceptedAlgorithms=+ssh-rsa -W %h:%p -- {quotedTarget}";
        }
        return ["-o", $"ProxyCommand={proxyCmd}"];
    }

    public static string TransportCacheKey(string protocolLabel, string hostname, int port, string username, IReadOnlyList<string> jumpSpecs)
    {
        string userHost = string.IsNullOrEmpty(username) ? hostname : $"{username}@{hostname}";
        return $"{protocolLabel}|{userHost}:{port}|{string.Join(',', jumpSpecs)}";
    }

    public static TerminalCommandSpec SshCommand(
        string hostname,
        int port,
        string username,
        bool hasPassword,
        string? identityFile,
        IReadOnlyList<string> jumpSpecs,
        string knownHostsPath,
        SSHTransportMode transportMode = SSHTransportMode.System)
    {
        string target = string.IsNullOrEmpty(username) ? hostname : $"{username}@{hostname}";
        bool hasIdentity = !string.IsNullOrWhiteSpace(identityFile);
        string pubkeyAuth = (hasIdentity || !hasPassword) ? "yes" : "no";

        var args = new List<string> { "-p", port.ToString() };
        args.AddRange(IpQoSArguments(transportMode));
        args.AddRange(JumpArguments(jumpSpecs, knownHostsPath));
        args.AddRange(IdentityArguments(identityFile));
        args.AddRange([
            "-o", "IdentitiesOnly=yes",
            "-o", $"PubkeyAuthentication={pubkeyAuth}",
            "-o", $"UserKnownHostsFile={knownHostsPath}",
            "-o", "StrictHostKeyChecking=accept-new",
            "-o", "KexAlgorithms=+diffie-hellman-group14-sha1",
            "-o", "HostKeyAlgorithms=+ssh-rsa",
            "-o", "PubkeyAcceptedAlgorithms=+ssh-rsa",
            "--",
            target
        ]);
        return new TerminalCommandSpec("ssh", args);
    }

    public static TerminalCommandSpec SftpCommand(
        string hostname,
        int port,
        string username,
        string? identityFile,
        IReadOnlyList<string> jumpSpecs,
        string knownHostsPath,
        SSHTransportMode transportMode = SSHTransportMode.System)
    {
        string target = string.IsNullOrEmpty(username) ? hostname : $"{username}@{hostname}";
        var args = new List<string> { "-P", port.ToString() };
        args.AddRange(IpQoSArguments(transportMode));
        args.AddRange(JumpArguments(jumpSpecs, knownHostsPath));
        args.AddRange(IdentityArguments(identityFile));
        args.AddRange([
            "-o", $"UserKnownHostsFile={knownHostsPath}",
            "-o", "StrictHostKeyChecking=accept-new",
            "-o", "KexAlgorithms=+diffie-hellman-group14-sha1",
            "-o", "HostKeyAlgorithms=+ssh-rsa",
            "-o", "PubkeyAcceptedAlgorithms=+ssh-rsa",
            "--",
            target
        ]);
        return new TerminalCommandSpec("sftp", args);
    }

    private static (string Target, int? Port) SplitJumpSpec(string spec)
    {
        int bracketEnd = spec.LastIndexOf(']');
        if (bracketEnd >= 0)
        {
            if (bracketEnd + 1 < spec.Length && spec[bracketEnd + 1] == ':' &&
                int.TryParse(spec[(bracketEnd + 2)..], out int bp))
            {
                return (spec[..(bracketEnd + 1)], bp);
            }
            return (spec, null);
        }

        int colon = spec.LastIndexOf(':');
        if (colon > 0 && !spec[..colon].Contains(':') && int.TryParse(spec[(colon + 1)..], out int p))
            return (spec[..colon], p);

        return (spec, null);
    }
}
