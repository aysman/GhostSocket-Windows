using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace GhostSocket.Core;

public sealed record ConnectionHop(string User, string Host, int Port, string Password, string? PrivateKeyPath = null)
{
    public string Spec
    {
        get
        {
            string literal = Host.Contains(':') ? $"[{Host}]" : Host;
            string hostPort = Port == 22 ? literal : $"{literal}:{Port}";
            return string.IsNullOrEmpty(User) ? hostPort : $"{User}@{hostPort}";
        }
    }
}

public static class ConnectionHopResolver
{
    public static List<ConnectionHop> HopsFor(
        MRNGNode node,
        Func<string, MRNGNode?> resolveNode,
        Func<MRNGNode, string> decryptPassword)
    {
        if (node.ProtocolType is not ("SSH1" or "SSH2" or "SFTP")) return new();
        return node.JumpChain(resolveNode)
            .Select(hop => new ConnectionHop(
                hop.Username,
                hop.Hostname,
                hop.Port,
                decryptPassword(hop),
                string.IsNullOrWhiteSpace(hop.SshKeyPath) ? null : hop.SshKeyPath))
            .ToList();
    }
}

public static class MacroExpander
{
    public static string QuoteArg(string value)
    {
        if (string.IsNullOrEmpty(value)) return "\"\"";
        return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    public static bool ContainsPasswordMacro(string template) =>
        template.Contains("%password%", StringComparison.OrdinalIgnoreCase);

    public static Dictionary<string, string> SanitizedEnvironment(IDictionary<string, string>? source = null)
    {
        var allowedExact = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "PATH", "PATHEXT", "SYSTEMROOT", "WINDIR", "COMSPEC",
            "USERPROFILE", "HOME", "HOMEDRIVE", "HOMEPATH", "USERNAME",
            "TEMP", "TMP", "APPDATA", "LOCALAPPDATA", "TERM", "COLORTERM",
            "LANG", "SSH_AUTH_SOCK"
        };
        string[] secretFragments =
        [
            "TOKEN", "SECRET", "PASSWORD", "PASSWD",
            "CREDENTIAL", "API_KEY", "APIKEY", "PRIVATE_KEY",
            "AWS_", "GITHUB_", "OPENAI_", "ANTHROPIC_", "GEMINI_"
        ];

        var clean = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (source is not null)
        {
            foreach (var kv in source)
            {
                if (secretFragments.Any(f => kv.Key.Contains(f, StringComparison.OrdinalIgnoreCase)))
                    continue;
                if (allowedExact.Contains(kv.Key) || kv.Key.StartsWith("LC_", StringComparison.OrdinalIgnoreCase))
                    clean[kv.Key] = kv.Value;
            }
        }
        else
        {
            foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
            {
                if (entry.Key is not string key || entry.Value is not string val) continue;
                if (secretFragments.Any(f => key.Contains(f, StringComparison.OrdinalIgnoreCase)))
                    continue;
                if (allowedExact.Contains(key) || key.StartsWith("LC_", StringComparison.OrdinalIgnoreCase))
                    clean[key] = val;
            }
        }

        clean.TryAdd("TERM", "xterm-256color");
        return clean;
    }

    public static string SubstituteMacros(string template, MRNGNode node)
    {
        string uri = string.IsNullOrEmpty(node.Hostname)
            ? ""
            : $"{node.ProtocolType.ToLowerInvariant()}://{node.Hostname}:{node.Port}";

        var map = new (string Key, string Value)[]
        {
            ("%hostname%", node.Hostname),
            ("%host%", node.Hostname),
            ("%username%", node.Username),
            ("%user%", node.Username),
            ("%port%", node.Port.ToString()),
            ("%domain%", node.Domain),
            ("%name%", node.Name),
            ("%description%", node.Descr),
            ("%uri%", uri),
            ("%macaddress%", node.Attributes.GetValueOrDefault("MacAddress") ?? ""),
            ("%userfield%", node.Attributes.GetValueOrDefault("UserField") ?? "")
        };

        var result = new StringBuilder(template.Length + 32);
        int i = 0;
        char? quoteState = null;

        while (i < template.Length)
        {
            char ch = template[i];

            if (ch == '\\' && quoteState != '\'')
            {
                result.Append(ch);
                if (i + 1 < template.Length)
                {
                    result.Append(template[i + 1]);
                    i += 2;
                }
                else
                {
                    i++;
                }
                continue;
            }

            if (ch is '\'' or '"')
            {
                if (quoteState is null) quoteState = ch;
                else if (quoteState == ch) quoteState = null;
                result.Append(ch);
                i++;
                continue;
            }

            if (ch == '%')
            {
                string? matchedKey = null;
                string? matchedVal = null;
                var remaining = template.AsSpan(i);
                foreach (var (key, value) in map)
                {
                    if (remaining.StartsWith(key, StringComparison.OrdinalIgnoreCase))
                    {
                        matchedKey = key;
                        matchedVal = value;
                        break;
                    }
                }

                if (matchedKey is not null && matchedVal is not null)
                {
                    result.Append(quoteState switch
                    {
                        '"' => matchedVal.Replace("\\", "\\\\").Replace("\"", "\\\""),
                        '\'' => matchedVal.Replace("'", "''"),
                        _ => matchedVal.Contains(' ') ? QuoteArg(matchedVal) : matchedVal
                    });
                    i += matchedKey.Length;
                    continue;
                }
            }

            result.Append(ch);
            i++;
        }

        return result.ToString();
    }
}

public sealed record RDGatewaySpec(
    string Host,
    int Port,
    int UsageMode,
    bool SameCredentials,
    string Username,
    string Domain,
    string Password);

public sealed record RDPSessionSpec(
    string Hostname,
    int Port,
    string Username,
    string Domain,
    string Password,
    int AuthenticationLevelCode,
    RDGatewaySpec? Gateway)
{
    public static (string Domain, string Username) SplitDomainUser(string rawUser, string rawDomain)
    {
        if (string.IsNullOrEmpty(rawDomain))
        {
            int idx = rawUser.IndexOf('\\');
            if (idx >= 0)
            {
                return (rawUser[..idx], rawUser[(idx + 1)..]);
            }
        }
        return (rawDomain, rawUser);
    }

    public static (string Host, int Port) SplitHostPort(string raw, int defaultPort)
    {
        int colon = raw.LastIndexOf(':');
        if (colon > 0 && !raw.Contains(']') && int.TryParse(raw[(colon + 1)..], out int p))
        {
            return (raw[..colon], p);
        }
        return (raw, defaultPort);
    }

    public static int GetAuthenticationLevelCode(string level) => level switch
    {
        "AuthRequired" => 2,
        "WarnOnAuthFailure" => 1,
        _ => 0
    };

    public static RDPSessionSpec Resolve(MRNGNode node, string password, string gatewayPassword)
    {
        var (domain, user) = SplitDomainUser(node.Username, node.Domain);
        int authCode = GetAuthenticationLevelCode(node.RdpAuthenticationLevel);

        RDGatewaySpec? gatewaySpec = null;
        string usage = node.GatewayUsageMethod;
        if (usage is "Always" or "Detect" && !string.IsNullOrWhiteSpace(node.GatewayHostname))
        {
            var (gwHost, gwPort) = SplitHostPort(node.GatewayHostname, 443);
            bool same = node.GatewayUseConnectionCredentials == "Yes";
            string rawGwUser = same ? user : node.GatewayUsername;
            string rawGwDomain = same ? domain : node.GatewayDomain;
            var (gwDomain, gwUser) = SplitDomainUser(rawGwUser, rawGwDomain);

            gatewaySpec = new RDGatewaySpec(
                Host: gwHost,
                Port: gwPort,
                UsageMode: usage == "Detect" ? 2 : 1,
                SameCredentials: same,
                Username: gwUser,
                Domain: gwDomain,
                Password: same ? password : gatewayPassword);
        }

        return new RDPSessionSpec(
            Hostname: node.Hostname,
            Port: node.Port,
            Username: user,
            Domain: domain,
            Password: password,
            AuthenticationLevelCode: authCode,
            Gateway: gatewaySpec);
    }
}

public static class RoyalTSImporter
{
    public sealed record ImportResult(
        List<MRNGNode> Roots,
        string DocumentName,
        int Connections,
        int PasswordsNotImported,
        Dictionary<string, int> Skipped);

    public static ImportResult Load(string filePath)
    {
        XDocument doc = ReadXml(filePath);
        var root = doc.Root;
        if (root is null || root.Name.LocalName != "RTSZDocument")
            throw new InvalidDataException("To nie jest prawidłowy dokument Royal TS (brak elementu RTSZDocument).");

        var elements = root.Elements().ToList();
        var byId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int passwordsNotImported = 0;

        foreach (var el in elements.Where(e => e.Name.LocalName == "RoyalCredential"))
        {
            string user = el.Element("UserName")?.Value ?? "";
            string id = el.Element("ID")?.Value ?? "";
            string name = el.Element("Name")?.Value ?? "";
            if (!string.IsNullOrEmpty(id)) byId.TryAdd(id, user);
            if (!string.IsNullOrEmpty(name)) byName.TryAdd(name, user);
            if (!string.IsNullOrEmpty(el.Element("Password")?.Value)) passwordsNotImported++;
        }

        var nodes = new Dictionary<string, MRNGNode>(StringComparer.OrdinalIgnoreCase);
        var parentOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var positionOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        var trash = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var skipped = new Dictionary<string, int>(StringComparer.Ordinal);
        string documentName = "Royal TS";

        foreach (var el in elements)
        {
            string tag = el.Name.LocalName;
            string id = el.Element("ID")?.Value ?? "";

            if (tag == "RoyalDocument")
            {
                string n = el.Element("Name")?.Value ?? "";
                if (!string.IsNullOrEmpty(n)) documentName = n;
                continue;
            }
            if (tag == "RoyalTrash")
            {
                if (!string.IsNullOrEmpty(id)) trash.Add(id);
                continue;
            }
            if (tag == "RoyalCredential" || string.IsNullOrEmpty(id)) continue;

            var node = MakeNode(tag, el, byId, byName);
            if (node is null)
            {
                skipped[tag] = skipped.GetValueOrDefault(tag) + 1;
                continue;
            }

            if (!string.IsNullOrEmpty(el.Element("CredentialPassword")?.Value)) passwordsNotImported++;
            nodes[id] = node;
            parentOf[id] = el.Element("ParentID")?.Value ?? "";
            positionOf[id] = int.TryParse(el.Element("PositionNr")?.Value, out int pos) ? pos : 0;
            order.Add(id);
        }

        var roots = new List<MRNGNode>();
        foreach (string id in order.OrderBy(k => positionOf.GetValueOrDefault(k)).ThenBy(k => k, StringComparer.Ordinal))
        {
            if (!nodes.TryGetValue(id, out var node)) continue;
            string parentId = parentOf.GetValueOrDefault(id) ?? "";
            if (trash.Contains(parentId)) continue;
            if (nodes.TryGetValue(parentId, out var parentNode))
                parentNode.AddChild(node);
            else
                roots.Add(node);
        }

        int connections = roots.SelectMany(r => r.SelfAndDescendants()).Count(n => !n.IsContainer);
        return new ImportResult(roots, documentName, connections, passwordsNotImported, skipped);
    }

    private static MRNGNode? MakeNode(
        string tag,
        XElement el,
        Dictionary<string, string> byId,
        Dictionary<string, string> byName)
    {
        string name = el.Element("Name")?.Value ?? "";

        if (tag == "RoyalFolder")
        {
            var folder = MRNGNode.MakeContainer(string.IsNullOrEmpty(name) ? "Folder" : name);
            folder.Attributes["Expanded"] = (el.Element("IsExpanded")?.Value ?? "True") == "True" ? "true" : "false";
            ApplyCommon(folder, el, byId, byName);
            return folder;
        }

        string proto;
        string portField = "Port";
        switch (tag)
        {
            case "RoyalRDSConnection":
                proto = "RDP";
                portField = "RDPPort";
                break;
            case "RoyalSSHConnection":
                proto = (el.Element("IsTelnetConnection")?.Value == "True") ? "Telnet" : "SSH2";
                break;
            case "RoyalWebConnection":
                proto = (el.Element("URI")?.Value ?? "").StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? "HTTP" : "HTTPS";
                break;
            case "RoyalVNCConnection":
                proto = "VNC";
                break;
            default:
                return null;
        }

        string uri = el.Element("URI")?.Value ?? "";
        string host = proto is "HTTP" or "HTTPS" ? uri : StripSchemeAndPath(uri);
        var node = MRNGNode.MakeConnection(string.IsNullOrEmpty(name) ? uri : name, proto, host);

        if (int.TryParse(el.Element(portField)?.Value, out int port) && port > 0)
            node.Attributes["Port"] = port.ToString();

        ApplyCommon(node, el, byId, byName);
        return node;
    }

    private static void ApplyCommon(
        MRNGNode node,
        XElement el,
        Dictionary<string, string> byId,
        Dictionary<string, string> byName)
    {
        string descr = el.Element("Description")?.Value ?? "";
        if (!string.IsNullOrEmpty(descr)) node.Attributes["Descr"] = descr;

        if (el.Element("CredentialFromParent")?.Value == "True")
        {
            node.Attributes["InheritUsername"] = "true";
            node.Attributes["InheritDomain"] = "true";
            node.Attributes["InheritPassword"] = "true";
            return;
        }

        string user = el.Element("CredentialUsername")?.Value ?? "";
        if ((el.Element("CredentialMode")?.Value ?? "") != "2")
        {
            string credId = el.Element("CredentialId")?.Value ?? "";
            string credName = el.Element("CredentialName")?.Value ?? "";
            if (byId.TryGetValue(credId, out var u1)) user = u1;
            else if (byName.TryGetValue(credName, out var u2)) user = u2;
        }

        int slash = user.IndexOf('\\');
        if (slash >= 0)
        {
            node.Attributes["Domain"] = user[..slash];
            user = user[(slash + 1)..];
        }
        if (!string.IsNullOrEmpty(user)) node.Attributes["Username"] = user;
    }

    private static string StripSchemeAndPath(string uri)
    {
        int idx = uri.IndexOf("://", StringComparison.Ordinal);
        string rest = idx >= 0 ? uri[(idx + 3)..] : uri;
        int slash = rest.IndexOf('/');
        return slash >= 0 ? rest[..slash] : rest;
    }

    private static XDocument ReadXml(string filePath)
    {
        using var fs = File.OpenRead(filePath);
        Span<byte> magic = stackalloc byte[2];
        int read = fs.Read(magic);
        fs.Position = 0;

        if (read == 2 && magic[0] == (byte)'P' && magic[1] == (byte)'K')
        {
            using var archive = new ZipArchive(fs, ZipArchiveMode.Read);
            var entry = archive.GetEntry("Document.rtsz")
                        ?? archive.Entries.FirstOrDefault(e => e.Name.EndsWith(".rtsz", StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidDataException("Archiwum .rtsz nie zawiera pliku Document.rtsz.");
            using var entryStream = entry.Open();
            return XDocument.Load(entryStream, LoadOptions.PreserveWhitespace);
        }

        return XDocument.Load(fs, LoadOptions.PreserveWhitespace);
    }
}

public static class BackupManager
{
    private const int TimestampLength = 17; // yyyy-MM-dd_HHmmss

    public static void CreateRollingBackup(string sourceXmlPath, int maxBackups = 10)
    {
        if (maxBackups <= 0 || !File.Exists(sourceXmlPath)) return;

        string dir = Path.Combine(Path.GetDirectoryName(sourceXmlPath) ?? ".", "Backups");
        Directory.CreateDirectory(dir);

        string baseName = Path.GetFileNameWithoutExtension(sourceXmlPath);
        string stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmmss");
        string dest = Path.Combine(dir, $"{baseName}-{stamp}.xml");
        File.Copy(sourceXmlPath, dest, overwrite: true);

        string prefix = baseName + "-";
        var files = new DirectoryInfo(dir)
            .GetFiles($"{baseName}-*.xml")
            .Where(f => IsBackupFileName(f.Name, prefix))
            .OrderByDescending(f => f.Name, StringComparer.Ordinal)
            .Skip(maxBackups);

        foreach (var old in files)
        {
            try { old.Delete(); } catch { /* ignore */ }
        }
    }

    private static bool IsBackupFileName(string fileName, string prefix)
    {
        if (!fileName.StartsWith(prefix, StringComparison.Ordinal) ||
            !fileName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            return false;

        int stampLen = fileName.Length - prefix.Length - 4;
        if (stampLen != TimestampLength) return false;
        string stamp = fileName.Substring(prefix.Length, TimestampLength);
        return DateTime.TryParseExact(stamp, "yyyy-MM-dd_HHmmss",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out _);
    }
}
