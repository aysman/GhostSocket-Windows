using System;
using System.Collections.Generic;
using System.Linq;

namespace GhostSocket.Core;

public enum MRemoteNGExportCredentialsOption
{
    Keep,
    ExcludeUsername,
    ExcludePassword,
    ExcludeUsernameAndPassword
}

public sealed record MRemoteNGExportOptions(
    MRemoteNGExportCredentialsOption CredentialsOption = MRemoteNGExportCredentialsOption.Keep,
    bool MRemoteNGCompatible = true);

/// <summary>
/// Exports a ConfCons document compatible with Windows mRemoteNG (schema 2.6, strips NXT* attributes,
/// fills required attributes to prevent NullReferenceException in mRemoteNG's XML deserializer).
/// </summary>
public static class MRemoteNGExporter
{
    private static readonly HashSet<string> StandardProtocols = new(StringComparer.Ordinal)
    {
        "RDP", "SSH1", "SSH2", "SFTP", "Telnet", "VNC", "HTTP", "HTTPS", "Rlogin", "IntApp"
    };

    private static readonly string[] UsernameKeys =
    [
        "Username", "RDGatewayUsername", "VNCProxyUsername", MRNGNode.OobUsernameAttribute
    ];

    private static readonly string[] PasswordKeys =
    [
        "Password", "RDGatewayPassword", "VNCProxyPassword", MRNGNode.OobPasswordAttribute
    ];

    private static readonly string[] VaultReferenceKeys =
    [
        MRNGNode.CredentialIdAttribute, MRNGNode.OobCredentialIdAttribute
    ];

    private static readonly string[] GhostSocketOnlyAttributes =
    [
        MRNGNode.JumpConnectionAttribute,
        MRNGNode.SshKeyPathAttribute,
        MRNGNode.InheritSshKeyPathAttribute,
        MRNGNode.CredentialIdAttribute,
        MRNGNode.InheritCredentialIdAttribute,
        MRNGNode.OobEnabledAttribute,
        MRNGNode.InheritOobAttribute,
        MRNGNode.OobCredentialIdAttribute,
        MRNGNode.OobUsernameAttribute,
        MRNGNode.OobPasswordAttribute
    ];

    private static readonly (string Key, string DefaultValue)[] RequiredMRemoteNGAttributes =
    [
        ("Descr", ""), ("Icon", "mRemoteNG"), ("Panel", "General"),
        ("Username", ""), ("Password", ""), ("Domain", ""), ("Hostname", ""),
        ("Protocol", "RDP"), ("Port", "3389"), ("ConnectToConsole", "false"),
        ("UseCredSsp", "true"), ("RenderingEngine", "IE"), ("ICAEncryptionStrength", "EncrBasic"),
        ("RDPAuthenticationLevel", "NoAuth"), ("LoadBalanceInfo", ""), ("Colors", "Colors16Bit"),
        ("Resolution", "FitToWindow"), ("AutomaticResize", "true"), ("DisplayWallpaper", "false"),
        ("DisplayThemes", "false"), ("EnableFontSmoothing", "false"), ("EnableDesktopComposition", "false"),
        ("CacheBitmaps", "false"), ("RedirectDiskDrives", "false"), ("RedirectPorts", "false"),
        ("RedirectPrinters", "false"), ("RedirectSmartCards", "false"), ("RedirectSound", "DoNotPlay"),
        ("SoundQuality", "Dynamic"), ("RedirectKeys", "false"), ("Connected", "false"),
        ("PreExtApp", ""), ("PostExtApp", ""), ("ExtApp", ""),
        ("VNCCompression", "CompNone"), ("VNCEncoding", "EncHextile"), ("VNCAuthMode", "AuthVNC"),
        ("VNCProxyType", "ProxyNone"), ("VNCProxyIP", ""), ("VNCProxyPort", "0"),
        ("VNCProxyUsername", ""), ("VNCProxyPassword", ""), ("VNCColors", "ColNormal"),
        ("VNCSmartSizeMode", "SmartSAspect"), ("VNCViewOnly", "false"),
        ("RDGatewayUsageMethod", "Never"), ("RDGatewayHostname", ""),
        ("RDGatewayUseConnectionCredentials", "Yes"), ("RDGatewayUsername", ""),
        ("RDGatewayPassword", ""), ("RDGatewayDomain", ""),
        ("InheritCacheBitmaps", "false"), ("InheritColors", "false"), ("InheritDescription", "false"),
        ("InheritDisplayThemes", "false"), ("InheritDisplayWallpaper", "false"),
        ("InheritEnableFontSmoothing", "false"), ("InheritEnableDesktopComposition", "false"),
        ("InheritDomain", "false"), ("InheritIcon", "false"), ("InheritPanel", "false"),
        ("InheritPassword", "false"), ("InheritPort", "false"), ("InheritProtocol", "false"),
        ("InheritRedirectDiskDrives", "false"), ("InheritRedirectKeys", "false"),
        ("InheritRedirectPorts", "false"), ("InheritRedirectPrinters", "false"),
        ("InheritRedirectSmartCards", "false"), ("InheritRedirectSound", "false"),
        ("InheritSoundQuality", "false"), ("InheritResolution", "false"),
        ("InheritUseConsoleSession", "false"), ("InheritUseCredSsp", "false"),
        ("InheritRenderingEngine", "false"), ("InheritICAEncryptionStrength", "false"),
        ("InheritRDPAuthenticationLevel", "false"), ("InheritLoadBalanceInfo", "false"),
        ("InheritPreExtApp", "false"), ("InheritPostExtApp", "false"), ("InheritExtApp", "false"),
        ("InheritVNCCompression", "false"), ("InheritVNCEncoding", "false"),
        ("InheritVNCAuthMode", "false"), ("InheritVNCProxyType", "false"),
        ("InheritVNCProxyIP", "false"), ("InheritVNCProxyPort", "false"),
        ("InheritVNCProxyUsername", "false"), ("InheritVNCProxyPassword", "false"),
        ("InheritVNCColors", "false"), ("InheritVNCSmartSizeMode", "false"),
        ("InheritVNCViewOnly", "false"), ("InheritRDGatewayUsageMethod", "false"),
        ("InheritRDGatewayHostname", "false"), ("InheritRDGatewayUseConnectionCredentials", "false"),
        ("InheritRDGatewayUsername", "false"), ("InheritRDGatewayPassword", "false"),
        ("InheritRDGatewayDomain", "false"), ("InheritUsername", "false"),
        ("InheritAutomaticResize", "false")
    ];

    public static ConfCons MakeExportDocument(ConfCons source, MRemoteNGExportOptions options)
    {
        MRNGNode CloneNode(MRNGNode node, MRNGNode? parent)
        {
            var copy = new MRNGNode(node.Id, node.Name, node.IsContainer, node.Attributes)
            {
                Parent = parent,
                PluginData = options.MRemoteNGCompatible ? null : node.PluginData
            };

            switch (options.CredentialsOption)
            {
                case MRemoteNGExportCredentialsOption.Keep:
                    break;
                case MRemoteNGExportCredentialsOption.ExcludeUsername:
                    ClearKeys(UsernameKeys, copy);
                    break;
                case MRemoteNGExportCredentialsOption.ExcludePassword:
                    ClearKeys(PasswordKeys, copy);
                    break;
                case MRemoteNGExportCredentialsOption.ExcludeUsernameAndPassword:
                    ClearKeys(UsernameKeys.Concat(PasswordKeys).Concat(VaultReferenceKeys), copy);
                    break;
            }

            if (options.MRemoteNGCompatible)
                SanitizeForMRemoteNG(copy);

            foreach (var child in node.Children)
                copy.Children.Add(CloneNode(child, copy));

            return copy;
        }

        var clonedRoots = source.Roots.Select(r => CloneNode(r, null)).ToList();
        string targetVersion = options.MRemoteNGCompatible ? "2.6" : source.ConfVersion;

        return new ConfCons(
            encryptionEngine: source.EncryptionEngine,
            blockCipherMode: source.BlockCipherMode,
            kdfIterations: source.KdfIterations,
            fullFileEncryption: source.FullFileEncryption,
            @protected: source.Protected,
            confVersion: targetVersion,
            roots: clonedRoots);
    }

    private static void ClearKeys(IEnumerable<string> keys, MRNGNode node)
    {
        foreach (var key in keys)
            node.Attributes[key] = "";
    }

    private static void SanitizeForMRemoteNG(MRNGNode node)
    {
        foreach (var key in GhostSocketOnlyAttributes)
            node.Attributes.Remove(key);

        foreach (var (key, defaultValue) in RequiredMRemoteNGAttributes)
        {
            if (!node.Attributes.ContainsKey(key))
                node.Attributes[key] = defaultValue;
        }

        if (node.IsContainer)
        {
            node.Attributes["Hostname"] = "";
            node.Attributes["Type"] = "Container";
            node.Attributes.TryAdd("Expanded", "true");
        }
        else
        {
            node.Attributes["Type"] = "Connection";
            if (node.Attributes.TryGetValue("Protocol", out var proto) &&
                !string.IsNullOrEmpty(proto) &&
                !StandardProtocols.Contains(proto))
            {
                node.Attributes["Protocol"] = "RDP";
                if (string.IsNullOrEmpty(node.Attributes.GetValueOrDefault("Port")))
                    node.Attributes["Port"] = "3389";
            }
        }

        if (node.Attributes.TryGetValue("RedirectDiskDrivesCustom", out var customPath) &&
            customPath.StartsWith('/'))
        {
            node.Attributes["RedirectDiskDrivesCustom"] = "";
            if (node.Attributes.GetValueOrDefault("RedirectDiskDrives") == "Custom")
                node.Attributes["RedirectDiskDrives"] = "false";
        }
    }
}
