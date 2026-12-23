using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GhostSocket.Core;

public sealed record ResolvedVaultSecret(string Username, string Domain, string Password);

/// <summary>
/// Węzeł w drzewie połączeń: Container (folder) albo Connection (sesja).
/// </summary>
public sealed class MRNGNode
{
    public const string CredentialIdAttribute = "NXTCredentialId";
    public const string InheritCredentialIdAttribute = "InheritNXTCredentialId";
    public const string JumpConnectionAttribute = "NXTJumpConnectionId";
    public const string SshKeyPathAttribute = "NXTSSHKeyPath";
    public const string InheritSshKeyPathAttribute = "NXTInheritSSHKeyPath";
    public const string OobEnabledAttribute = "NXTOOBEnabled";
    public const string InheritOobAttribute = "NXTInheritOOB";
    public const string OobCredentialIdAttribute = "NXTOOBCredentialId";
    public const string OobUsernameAttribute = "NXTOOBUsername";
    public const string OobPasswordAttribute = "NXTOOBPassword";

    public static Func<Guid, ResolvedVaultSecret?>? CredentialResolver { get; set; }

    public string Id { get; }
    public bool IsContainer { get; }
    public Dictionary<string, string> Attributes { get; }
    public MRNGNode? Parent { get; internal set; }
    public List<MRNGNode> Children { get; } = new();
    public string? PluginData { get; set; }

    public string Name => Attributes.TryGetValue("Name", out var n) ? n : "(no name)";

    public MRNGNode(string id, string name, bool isContainer, Dictionary<string, string> attributes)
    {
        Id = id;
        IsContainer = isContainer;
        Attributes = new Dictionary<string, string>(attributes, StringComparer.Ordinal);
        Attributes["Name"] = name;
        Attributes["Id"] = id;
    }

    public void AddChild(MRNGNode node, int? index = null)
    {
        node.Parent?.Children.Remove(node);
        node.Parent = this;
        if (index.HasValue && index.Value >= 0 && index.Value <= Children.Count)
            Children.Insert(index.Value, node);
        else
            Children.Add(node);
    }

    public void RemoveFromParent()
    {
        Parent?.Children.Remove(this);
        Parent = null;
    }

    public bool IsDescendantOf(MRNGNode ancestor)
    {
        var p = Parent;
        while (p is not null)
        {
            if (ReferenceEquals(p, ancestor)) return true;
            p = p.Parent;
        }
        return false;
    }

    public void SetAttribute(string key, string value) => Attributes[key] = value;

    public void InheritAllSettingsFromParent()
    {
        foreach (var key in Attributes.Keys.Where(k => k.StartsWith("Inherit", StringComparison.Ordinal)).ToList())
        {
            Attributes[key] = "true";
        }
        Attributes[InheritCredentialIdAttribute] = "true";
    }

    public MRNGNode DeepCopy(string? name = null)
    {
        var copiedAttrs = new Dictionary<string, string>(Attributes, StringComparer.Ordinal);
        string copiedName = name ?? Name;
        copiedAttrs["Name"] = copiedName;
        var copied = new MRNGNode(Guid.NewGuid().ToString("D").ToLowerInvariant(), copiedName, IsContainer, copiedAttrs)
        {
            PluginData = PluginData
        };
        foreach (var child in Children)
        {
            copied.AddChild(child.DeepCopy());
        }
        return copied;
    }

    public IEnumerable<MRNGNode> SelfAndDescendants()
    {
        yield return this;
        foreach (var child in Children)
        {
            foreach (var desc in child.SelfAndDescendants())
                yield return desc;
        }
    }

    public static MRNGNode MakeConnection(string name, string protocolType = "RDP", string hostname = "")
    {
        var a = DefaultAttributes(container: false);
        a["Name"] = name;
        a["Protocol"] = protocolType;
        a["Hostname"] = hostname;
        a["Port"] = DefaultPort(protocolType)?.ToString() ?? "";
        return new MRNGNode(Guid.NewGuid().ToString("D").ToLowerInvariant(), name, isContainer: false, a);
    }

    public static MRNGNode MakeContainer(string name)
    {
        var a = DefaultAttributes(container: true);
        a["Name"] = name;
        return new MRNGNode(Guid.NewGuid().ToString("D").ToLowerInvariant(), name, isContainer: true, a);
    }

    public static int? DefaultPort(string protocolType) => protocolType switch
    {
        "SSH1" or "SSH2" or "SFTP" => 22,
        "Telnet" => 23,
        "RDP" => 3389,
        "VNC" => 5900,
        "HTTP" => 80,
        "HTTPS" => 443,
        "Rlogin" => 513,
        _ => null
    };

    private static Dictionary<string, string> DefaultAttributes(bool container)
    {
        var a = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Type"] = container ? "Container" : "Connection",
            ["Expanded"] = container ? "true" : "false",
            ["Descr"] = "", ["Icon"] = "mRemoteNG", ["Panel"] = "General",
            ["Username"] = "", ["Domain"] = "", ["Password"] = "", ["Hostname"] = "",
            ["Protocol"] = "RDP", ["PuttySession"] = "Default Settings", ["Port"] = "3389",
            ["ConnectToConsole"] = "false", ["UseCredSsp"] = "true", ["RenderingEngine"] = "IE",
            ["ICAEncryptionStrength"] = "EncrBasic", ["RDPAuthenticationLevel"] = "NoAuth",
            ["RDPMinutesToIdleTimeout"] = "0", ["RDPAlertIdleTimeout"] = "false", ["LoadBalanceInfo"] = "",
            ["Colors"] = "Colors16Bit", ["Resolution"] = "FitToWindow", ["AutomaticResize"] = "true",
            ["DisplayWallpaper"] = "false", ["DisplayThemes"] = "false", ["EnableFontSmoothing"] = "false",
            ["EnableDesktopComposition"] = "false", ["CacheBitmaps"] = "false", ["RedirectDiskDrives"] = "false",
            ["RedirectPorts"] = "false", ["RedirectPrinters"] = "false", ["RedirectSmartCards"] = "false",
            ["RedirectSound"] = "DoNotPlay", ["SoundQuality"] = "Dynamic", ["RedirectKeys"] = "false",
            ["Connected"] = "false", ["PreExtApp"] = "", ["PostExtApp"] = "", ["MacAddress"] = "",
            ["UserField"] = "", ["ExtApp"] = "", ["VNCCompression"] = "CompNone", ["VNCEncoding"] = "EncHextile",
            ["VNCAuthMode"] = "AuthVNC", ["VNCProxyType"] = "ProxyNone", ["VNCProxyIP"] = "",
            ["VNCProxyPort"] = "0", ["VNCProxyUsername"] = "", ["VNCProxyPassword"] = "", ["VNCColors"] = "ColNormal",
            ["VNCSmartSizeMode"] = "SmartSAspect", ["VNCViewOnly"] = "false", ["RDGatewayUsageMethod"] = "Never",
            ["RDGatewayHostname"] = "", ["RDGatewayUseConnectionCredentials"] = "Yes", ["RDGatewayUsername"] = "",
            ["RDGatewayPassword"] = "", ["RDGatewayDomain"] = "",
            ["NXTCredentialId"] = "",
        };

        string[] inheritFalse =
        [
            "InheritCacheBitmaps", "InheritColors", "InheritDescription", "InheritDisplayThemes",
            "InheritDisplayWallpaper", "InheritEnableFontSmoothing", "InheritEnableDesktopComposition",
            "InheritDomain", "InheritIcon", "InheritPanel", "InheritPassword", "InheritPort",
            "InheritProtocol", "InheritPuttySession", "InheritRedirectDiskDrives",
            "InheritRedirectDiskDrivesCustom", "InheritRedirectKeys",
            "InheritRedirectPorts", "InheritRedirectPrinters", "InheritRedirectSmartCards",
            "InheritRedirectSound", "InheritSoundQuality", "InheritResolution", "InheritAutomaticResize",
            "InheritUseConsoleSession", "InheritUseCredSsp", "InheritRenderingEngine", "InheritUsername",
            "InheritICAEncryptionStrength", "InheritRDPAuthenticationLevel",
            "InheritRDPMinutesToIdleTimeout", "InheritRDPAlertIdleTimeout", "InheritLoadBalanceInfo",
            "InheritPreExtApp", "InheritPostExtApp", "InheritMacAddress", "InheritUserField",
            "InheritExtApp", "InheritVNCCompression", "InheritVNCEncoding", "InheritVNCAuthMode",
            "InheritVNCProxyType", "InheritVNCProxyIP", "InheritVNCProxyPort", "InheritVNCProxyUsername",
            "InheritVNCProxyPassword", "InheritVNCColors", "InheritVNCSmartSizeMode", "InheritVNCViewOnly",
            "InheritRDGatewayUsageMethod", "InheritRDGatewayHostname",
            "InheritRDGatewayUseConnectionCredentials", "InheritRDGatewayUsername",
            "InheritRDGatewayPassword", "InheritRDGatewayDomain",
            "InheritNXTCredentialId",
        ];

        foreach (var k in inheritFalse) a[k] = "false";
        return a;
    }

    public string? Resolved(string key, string inheritKey)
    {
        if (Attributes.TryGetValue(inheritKey, out var inh) && inh == "true" && Parent is not null)
        {
            return Parent.Resolved(key, inheritKey);
        }
        return Attributes.TryGetValue(key, out var val) ? val : null;
    }

    public string ProtocolType => Resolved("Protocol", "InheritProtocol") ?? "RDP";
    public string Hostname => (Attributes.TryGetValue("Hostname", out var h) ? h : "").Trim();
    public int Port => int.TryParse(Resolved("Port", "InheritPort"), out var p) ? p : (DefaultPort(ProtocolType) ?? 0);

    public string CredentialId => Resolved(CredentialIdAttribute, InheritCredentialIdAttribute) ?? "";

    public MRNGNode? ResolvedVaultSourceNode
    {
        get
        {
            if (Attributes.TryGetValue(InheritCredentialIdAttribute, out var inh) && inh == "true" && Parent is not null)
                return Parent.ResolvedVaultSourceNode;
            var raw = (Attributes.TryGetValue(CredentialIdAttribute, out var c) ? c : "").Trim();
            return string.IsNullOrEmpty(raw) ? null : this;
        }
    }

    public void PropagateVaultInheritanceToChildren()
    {
        foreach (var child in Children)
        {
            bool childOwnVault = !string.IsNullOrWhiteSpace(
                child.Attributes.TryGetValue(CredentialIdAttribute, out var cid) ? cid : "");
            bool explicitlyDisabled =
                (child.Attributes.TryGetValue(InheritCredentialIdAttribute, out var inh) && inh == "false") && childOwnVault;

            if (!explicitlyDisabled && !childOwnVault)
            {
                child.Attributes[InheritCredentialIdAttribute] = "true";
                child.Attributes["InheritUsername"] = "true";
                child.Attributes["InheritDomain"] = "true";
                child.Attributes["InheritPassword"] = "true";
                child.Attributes["Username"] = "";
                child.Attributes["Domain"] = "";
                child.Attributes["Password"] = "";
            }
            child.PropagateVaultInheritanceToChildren();
        }
    }

    public ResolvedVaultSecret? ResolvedVaultCredential
    {
        get
        {
            var raw = CredentialId.Trim();
            if (string.IsNullOrEmpty(raw) || !Guid.TryParse(raw, out var guid)) return null;
            return CredentialResolver?.Invoke(guid);
        }
    }

    public string Username => !string.IsNullOrWhiteSpace(CredentialId)
        ? (ResolvedVaultCredential?.Username ?? "")
        : (Resolved("Username", "InheritUsername") ?? "");

    public string Domain => !string.IsNullOrWhiteSpace(CredentialId)
        ? (ResolvedVaultCredential?.Domain ?? "")
        : (Resolved("Domain", "InheritDomain") ?? "");

    public string EncryptedPassword => Resolved("Password", "InheritPassword") ?? "";
    public string PuttySession => Resolved("PuttySession", "InheritPuttySession") ?? "";

    public bool RedirectDiskDrives
    {
        get
        {
            var v = Resolved("RedirectDiskDrives", "InheritRedirectDiskDrives") ?? "false";
            return v is "true" or "All" or "Local" or "Custom";
        }
    }

    public string RedirectDiskDrivesCustom
    {
        get
        {
            var raw = (Resolved("RedirectDiskDrivesCustom", "InheritRedirectDiskDrivesCustom") ?? "").Trim();
            if (string.IsNullOrEmpty(raw)) return "";
            if (raw.StartsWith("~/", StringComparison.Ordinal) || raw == "~")
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                return raw == "~" ? home : Path.Combine(home, raw[2..]);
            }
            return raw;
        }
    }

    public string Resolution => Resolved("Resolution", "InheritResolution") ?? "FitToWindow";
    public string RdpAuthenticationLevel => Resolved("RDPAuthenticationLevel", "InheritRDPAuthenticationLevel") ?? "NoAuth";
    public bool AutomaticResize => (Resolved("AutomaticResize", "InheritAutomaticResize") ?? "true") != "false";
    public string GatewayUsageMethod => Resolved("RDGatewayUsageMethod", "InheritRDGatewayUsageMethod") ?? "Never";
    public string GatewayHostname => (Resolved("RDGatewayHostname", "InheritRDGatewayHostname") ?? "").Trim();
    public string GatewayUseConnectionCredentials => Resolved("RDGatewayUseConnectionCredentials", "InheritRDGatewayUseConnectionCredentials") ?? "Yes";
    public string GatewayUsername => Resolved("RDGatewayUsername", "InheritRDGatewayUsername") ?? "";
    public string GatewayDomain => Resolved("RDGatewayDomain", "InheritRDGatewayDomain") ?? "";
    public string GatewayEncryptedPassword => Resolved("RDGatewayPassword", "InheritRDGatewayPassword") ?? "";

    public bool OobEnabled => Resolved(OobEnabledAttribute, InheritOobAttribute) == "true";

    public string OobCredentialId =>
        (Attributes.TryGetValue(InheritOobAttribute, out var inh) && inh == "true")
            ? (Parent?.OobCredentialId ?? "")
            : (Attributes.TryGetValue(OobCredentialIdAttribute, out var val) ? val : "");

    public ResolvedVaultSecret? ResolvedOobVaultCredential
    {
        get
        {
            var raw = OobCredentialId.Trim();
            if (string.IsNullOrEmpty(raw) || !Guid.TryParse(raw, out var guid)) return null;
            return CredentialResolver?.Invoke(guid);
        }
    }

    public string OobUsername
    {
        get
        {
            if (Attributes.TryGetValue(InheritOobAttribute, out var inh) && inh == "true")
                return Parent?.OobUsername ?? "";
            if (!string.IsNullOrWhiteSpace(OobCredentialId))
                return ResolvedOobVaultCredential?.Username ?? "";
            return Attributes.TryGetValue(OobUsernameAttribute, out var u) ? u : "";
        }
    }

    public string OobEncryptedPassword =>
        (Attributes.TryGetValue(InheritOobAttribute, out var inh) && inh == "true")
            ? (Parent?.OobEncryptedPassword ?? "")
            : (Attributes.TryGetValue(OobPasswordAttribute, out var p) ? p : "");

    public string JumpConnectionId => Attributes.TryGetValue(JumpConnectionAttribute, out var j) ? j : "";

    public string SshKeyPath
    {
        get
        {
            var raw = (Resolved(SshKeyPathAttribute, InheritSshKeyPathAttribute) ?? "").Trim();
            if (string.IsNullOrEmpty(raw)) return "";
            if (raw.StartsWith("~/", StringComparison.Ordinal) || raw.StartsWith("~\\", StringComparison.Ordinal) || raw == "~")
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                return raw == "~" ? home : Path.Combine(home, raw[2..]);
            }
            return raw;
        }
    }

    public List<MRNGNode> JumpChain(Func<string, MRNGNode?> resolve)
    {
        var chain = new List<MRNGNode>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Id };
        var next = JumpConnectionId;

        while (!string.IsNullOrEmpty(next) && !seen.Contains(next))
        {
            var hop = resolve(next);
            if (hop is null || hop.IsContainer) break;
            chain.Add(hop);
            seen.Add(next);
            next = hop.JumpConnectionId;
        }

        chain.Reverse();
        return chain;
    }

    public string Descr => Resolved("Descr", "InheritDescription") ?? "";
    public string Icon => Resolved("Icon", "InheritIcon") ?? "mRemoteNG";
    public string Panel => Resolved("Panel", "InheritPanel") ?? "";
    public bool Expanded => Attributes.TryGetValue("Expanded", out var e) && e == "true";
    public string ExternalApp => Resolved("ExtApp", "InheritExtApp") ?? "";
}

public sealed class ConfCons
{
    public string EncryptionEngine { get; set; }
    public string BlockCipherMode { get; set; }
    public int KdfIterations { get; set; }
    public bool FullFileEncryption { get; set; }
    public string Protected { get; set; }
    public string ConfVersion { get; set; }
    public List<MRNGNode> Roots { get; set; }
    public int RepairedDuplicateIds { get; set; }

    public ConfCons(
        string encryptionEngine = "AES",
        string blockCipherMode = "GCM",
        int kdfIterations = 1000,
        bool fullFileEncryption = false,
        string @protected = "",
        string confVersion = "2.6",
        List<MRNGNode>? roots = null)
    {
        EncryptionEngine = encryptionEngine;
        BlockCipherMode = blockCipherMode;
        KdfIterations = kdfIterations;
        FullFileEncryption = fullFileEncryption;
        Protected = @protected;
        ConfVersion = confVersion;
        Roots = roots ?? new List<MRNGNode>();
    }

    public List<MRNGNode> AllNodes()
    {
        var list = new List<MRNGNode>();
        foreach (var root in Roots)
            list.AddRange(root.SelfAndDescendants());
        return list;
    }
}
