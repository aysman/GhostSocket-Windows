using System;
using System.Collections.Generic;
using System.Text;

namespace GhostSocket.Core;

/// <summary>
/// Parser for Microsoft .rdp files and rdp:// URIs.
/// Handles UTF-16LE/BE, UTF-8 (with/without BOM), BOM-less UTF-16LE heuristic, and Windows-1252 fallback.
/// Deliberately ignores disk drive redirection and never imports DPAPI password 51 blobs.
/// </summary>
public static class RDPFile
{
    public static Dictionary<string, string> Parse(byte[] data) => Parse(Decode(data));

    public static Dictionary<string, string> Parse(string text)
    {
        var output = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(text)) return output;

        foreach (var raw in text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None))
        {
            var line = raw.Trim();
            var parts = line.Split(':', 3);
            if (parts.Length != 3) continue;
            var type = parts[1].ToLowerInvariant();
            if (type is not ("s" or "i" or "b")) continue;
            var name = parts[0].Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(name)) continue;
            output[name] = parts[2];
        }
        return output;
    }

    public static Dictionary<string, string>? ParseUri(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) return null;
        int sep = uri.IndexOf("://", StringComparison.Ordinal);
        if (sep < 0 || !uri[..sep].Equals("rdp", StringComparison.OrdinalIgnoreCase))
            return null;

        string body = uri[(sep + 3)..];
        if (body.EndsWith('/')) body = body[..^1];

        var sb = new StringBuilder();
        foreach (var pair in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            string decoded;
            try { decoded = Uri.UnescapeDataString(pair); }
            catch { decoded = pair; }

            int eq = decoded.IndexOf('=');
            if (eq < 0) continue;
            sb.Append(decoded[..eq]).Append(':').Append(decoded[(eq + 1)..]).Append('\n');
        }

        var settings = Parse(sb.ToString());
        return settings.Count == 0 ? null : settings;
    }

    public static (string Host, int Port)? Address(IReadOnlyDictionary<string, string> s)
    {
        string raw = s.TryGetValue("full address", out var fa) && !string.IsNullOrEmpty(fa)
            ? fa
            : (s.GetValueOrDefault("alternate full address") ?? "");
        string value = raw.Trim();
        if (string.IsNullOrEmpty(value)) return null;

        int fallbackPort = s.TryGetValue("server port", out var sp) && int.TryParse(sp, out int p) ? p : 3389;
        return SplitHostPort(value, fallbackPort);
    }

    public static (string Host, int Port) SplitHostPort(string value, int defaultPort)
    {
        if (value.StartsWith('['))
        {
            int close = value.IndexOf(']');
            if (close > 0)
            {
                string host = value[1..close];
                string rest = value[(close + 1)..];
                if (rest.StartsWith(':') && int.TryParse(rest[1..], out int bp))
                    return (host, bp);
                return (host, defaultPort);
            }
        }

        var parts = value.Split(':');
        if (parts.Length == 2 && int.TryParse(parts[1], out int p))
            return (parts[0], p);

        return (value, defaultPort);
    }

    public static bool HadPassword(IReadOnlyDictionary<string, string> s) =>
        s.TryGetValue("password 51", out var p) && !string.IsNullOrEmpty(p);

    public static MRNGNode? MakeConnection(string name, IReadOnlyDictionary<string, string> s)
    {
        var addr = Address(s);
        if (addr is null) return null;

        var (host, port) = addr.Value;
        var node = MRNGNode.MakeConnection(string.IsNullOrWhiteSpace(name) ? host : name, "RDP", host);
        var a = node.Attributes;
        a["Port"] = port.ToString();

        string user = s.GetValueOrDefault("username") ?? "";
        string domain = s.GetValueOrDefault("domain") ?? "";
        if (string.IsNullOrEmpty(domain))
        {
            int slash = user.IndexOf('\\');
            if (slash >= 0)
            {
                domain = user[..slash];
                user = user[(slash + 1)..];
            }
        }
        a["Username"] = user;
        a["Domain"] = domain;

        string gwHost = (s.GetValueOrDefault("gatewayhostname") ?? "").Trim();
        if (!string.IsNullOrEmpty(gwHost))
        {
            a["RDGatewayUsageMethod"] = s.GetValueOrDefault("gatewayusagemethod") switch
            {
                "0" or "4" => "Never",
                "2" => "Detect",
                _ => "Always"
            };
            a["RDGatewayHostname"] = gwHost;
            string gwUser = s.GetValueOrDefault("gatewayusername") ?? "";
            if (s.GetValueOrDefault("gatewaycredentialssource") == "1")
            {
                a["RDGatewayUseConnectionCredentials"] = "SmartCard";
            }
            else if (!string.IsNullOrEmpty(gwUser) || s.GetValueOrDefault("promptcredentialonce") == "0")
            {
                a["RDGatewayUseConnectionCredentials"] = "No";
                a["RDGatewayUsername"] = gwUser;
                a["RDGatewayDomain"] = s.GetValueOrDefault("gatewaydomain") ?? "";
            }
            else
            {
                a["RDGatewayUseConnectionCredentials"] = "Yes";
            }
        }

        if (s.TryGetValue("redirectprinters", out var rp)) a["RedirectPrinters"] = rp == "0" ? "false" : "true";
        if (s.TryGetValue("redirectsmartcards", out var rs)) a["RedirectSmartCards"] = rs == "0" ? "false" : "true";
        if (s.TryGetValue("redirectcomports", out var rc)) a["RedirectPorts"] = rc == "0" ? "false" : "true";

        if (s.TryGetValue("audiomode", out var am))
        {
            a["RedirectSound"] = am switch
            {
                "0" => "BringToThisComputer",
                "1" => "LeaveAtRemoteComputer",
                "2" => "DoNotPlay",
                _ => a["RedirectSound"]
            };
        }

        if (s.TryGetValue("session bpp", out var bpp))
        {
            a["Colors"] = bpp switch
            {
                "8" => "Colors256",
                "15" => "Colors15Bit",
                "16" => "Colors16Bit",
                "24" => "Colors24Bit",
                "32" => "Colors32Bit",
                _ => a["Colors"]
            };
        }

        if (s.GetValueOrDefault("screen mode id") == "2")
            a["Resolution"] = "Fullscreen";
        else if (s.GetValueOrDefault("smart sizing") == "1")
            a["Resolution"] = "SmartSize";

        if (s.TryGetValue("authentication level", out var al))
        {
            a["RDPAuthenticationLevel"] = al switch
            {
                "0" => "NoAuth",
                "1" => "AuthRequired",
                "2" => "WarnOnFailedAuth",
                _ => a["RDPAuthenticationLevel"]
            };
        }

        if (s.GetValueOrDefault("enablecredsspsupport") == "0") a["UseCredSsp"] = "false";
        if (s.GetValueOrDefault("administrative session") == "1" || s.GetValueOrDefault("connect to console") == "1")
            a["ConnectToConsole"] = "true";
        if (s.TryGetValue("loadbalanceinfo", out var lb) && !string.IsNullOrEmpty(lb))
            a["LoadBalanceInfo"] = lb;

        return node;
    }

    private static string Decode(byte[] data)
    {
        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE)
            return Encoding.Unicode.GetString(data, 2, data.Length - 2);
        if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(data, 2, data.Length - 2);
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
            return Encoding.UTF8.GetString(data, 3, data.Length - 3);

        int sampleLen = Math.Min(64, data.Length);
        if (sampleLen >= 4)
        {
            int zeroOdd = 0;
            for (int i = 1; i < sampleLen; i += 2)
                if (data[i] == 0) zeroOdd++;
            if (zeroOdd > sampleLen / 4)
                return Encoding.Unicode.GetString(data);
        }

        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(data);
        }
        catch
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1252).GetString(data);
        }
    }
}
