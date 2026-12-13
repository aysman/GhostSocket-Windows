using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;

namespace GhostSocket.Core;

public sealed class ConfConsPasswordRequiredException : Exception
{
    public string ProtectedBlob { get; }
    public int Iterations { get; }

    public ConfConsPasswordRequiredException(string protectedBlob, int iterations)
        : base("Plik połączeń jest zaszyfrowany hasłem głównym.")
    {
        ProtectedBlob = protectedBlob;
        Iterations = iterations;
    }
}

public static class ConfConsParser
{
    private sealed class ParseState
    {
        public readonly Stack<MRNGNode> Stack = new();
        public readonly List<MRNGNode> Roots = new();
        public readonly HashSet<string> SeenIds = new(StringComparer.OrdinalIgnoreCase);
        public string EncryptionEngine = "AES";
        public string BlockCipherMode = "GCM";
        public int KdfIterations = 1000;
        public bool FullFileEncryption;
        public string ProtectedValue = "";
        public string ConfVersion = "";
        public bool FoundRoot;
        public StringBuilder RootText = new();
        public int RepairedDuplicateIds;
    }

    public static ConfCons ParseFile(string filePath, string password = MRNGCrypto.DefaultPassword)
    {
        byte[] data = File.ReadAllBytes(filePath);
        return Parse(data, password);
    }

    public static ConfCons Parse(byte[] data, string password = MRNGCrypto.DefaultPassword)
    {
        var header = RunXmlReader(data);
        var active = header;

        if (header.FullFileEncryption)
        {
            string blob = header.RootText.ToString().Trim();
            if (!string.IsNullOrEmpty(blob))
            {
                string? inner = MRNGCrypto.Decrypt(blob, password, header.KdfIterations);
                if (inner is null)
                {
                    throw new ConfConsPasswordRequiredException(header.ProtectedValue, header.KdfIterations);
                }

                string wrapped =
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
                    "<mrng:Connections xmlns:mrng=\"http://mremoteng.org\">" +
                    inner +
                    "</mrng:Connections>";
                active = RunXmlReader(Encoding.UTF8.GetBytes(wrapped));
            }
        }

        return new ConfCons(
            encryptionEngine: header.EncryptionEngine,
            blockCipherMode: header.BlockCipherMode,
            kdfIterations: header.KdfIterations,
            fullFileEncryption: header.FullFileEncryption,
            @protected: header.ProtectedValue,
            confVersion: header.ConfVersion,
            roots: active.Roots)
        {
            RepairedDuplicateIds = active.RepairedDuplicateIds
        };
    }

    private static ParseState RunXmlReader(byte[] data)
    {
        var state = new ParseState();
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            IgnoreWhitespace = false,
            CheckCharacters = false
        };

        using var ms = new MemoryStream(data);
        using var reader = XmlReader.Create(ms, settings);

        bool inRoot = false;
        StringBuilder? pluginBuilder = null;

        while (reader.Read())
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                {
                    string name = reader.Name;
                    bool isEmpty = reader.IsEmptyElement;

                    if (name is "mrng:Connections" or "Connections")
                    {
                        state.FoundRoot = true;
                        inRoot = true;
                        state.EncryptionEngine = reader.GetAttribute("EncryptionEngine") ?? state.EncryptionEngine;
                        state.BlockCipherMode = reader.GetAttribute("BlockCipherMode") ?? state.BlockCipherMode;
                        if (int.TryParse(reader.GetAttribute("KdfIterations"), out int iter))
                            state.KdfIterations = iter;
                        state.FullFileEncryption = string.Equals(reader.GetAttribute("FullFileEncryption"), "true", StringComparison.OrdinalIgnoreCase);
                        state.ProtectedValue = reader.GetAttribute("Protected") ?? "";
                        state.ConfVersion = reader.GetAttribute("ConfVersion") ?? "";
                        if (isEmpty) inRoot = false;
                    }
                    else if (name == "PluginData")
                    {
                        pluginBuilder = new StringBuilder();
                        if (isEmpty && state.Stack.Count > 0)
                        {
                            state.Stack.Peek().PluginData = "";
                            pluginBuilder = null;
                        }
                    }
                    else if (name == "Node")
                    {
                        var attrs = new Dictionary<string, string>(StringComparer.Ordinal);
                        if (reader.HasAttributes)
                        {
                            while (reader.MoveToNextAttribute())
                            {
                                string k = reader.Name;
                                string v = reader.Value;
                                if (v is "True" or "False") v = v.ToLowerInvariant();
                                attrs[k] = v;
                            }
                            reader.MoveToElement();
                        }

                        string id = attrs.TryGetValue("Id", out var rawId) && !string.IsNullOrWhiteSpace(rawId)
                            ? rawId
                            : Guid.NewGuid().ToString("D").ToLowerInvariant();

                        if (state.SeenIds.Contains(id))
                        {
                            id = Guid.NewGuid().ToString("D").ToLowerInvariant();
                            state.RepairedDuplicateIds++;
                        }
                        state.SeenIds.Add(id);

                        var node = new MRNGNode(
                            id: id,
                            name: attrs.TryGetValue("Name", out var n) ? n : "(no name)",
                            isContainer: (attrs.TryGetValue("Type", out var t) ? t : "") == "Container",
                            attributes: attrs);

                        if (state.Stack.Count > 0)
                        {
                            var parent = state.Stack.Peek();
                            node.Parent = parent;
                            parent.Children.Add(node);

                            bool hasOwnVault = !string.IsNullOrWhiteSpace(
                                attrs.TryGetValue(MRNGNode.CredentialIdAttribute, out var cid) ? cid : "");
                            bool hasOwnUser = !string.IsNullOrWhiteSpace(
                                attrs.TryGetValue("Username", out var u) ? u : "");
                            bool hasOwnPass = !string.IsNullOrWhiteSpace(
                                attrs.TryGetValue("Password", out var p) ? p : "");
                            bool hasExplicitInherit = attrs.ContainsKey(MRNGNode.InheritCredentialIdAttribute);
                            bool parentUsesVault = !string.IsNullOrWhiteSpace(parent.CredentialId);

                            if (!hasExplicitInherit && !hasOwnVault && (parentUsesVault || (!hasOwnUser && !hasOwnPass)))
                            {
                                node.Attributes[MRNGNode.InheritCredentialIdAttribute] = "true";
                            }
                        }
                        else
                        {
                            state.Roots.Add(node);
                        }

                        if (!isEmpty)
                        {
                            state.Stack.Push(node);
                        }
                    }
                    break;
                }

                case XmlNodeType.Text:
                case XmlNodeType.CDATA:
                case XmlNodeType.SignificantWhitespace:
                {
                    if (pluginBuilder is not null)
                    {
                        pluginBuilder.Append(reader.Value);
                    }
                    else if (inRoot && state.Stack.Count == 0)
                    {
                        state.RootText.Append(reader.Value);
                    }
                    break;
                }

                case XmlNodeType.EndElement:
                {
                    string name = reader.Name;
                    if (name is "mrng:Connections" or "Connections")
                    {
                        inRoot = false;
                    }
                    else if (name == "PluginData")
                    {
                        if (state.Stack.Count > 0)
                            state.Stack.Peek().PluginData = pluginBuilder?.ToString();
                        pluginBuilder = null;
                    }
                    else if (name == "Node" && state.Stack.Count > 0)
                    {
                        state.Stack.Pop();
                    }
                    break;
                }
            }
        }

        if (!state.FoundRoot)
            throw new InvalidDataException("Brak głównego elementu mrng:Connections w pliku XML.");

        return state;
    }
}

public static class ConfConsSerializer
{
    private static readonly string[] Order26 =
    [
        "Name", "Type", "Expanded", "Descr", "Icon", "Panel", "Id", "Username", "Domain",
        "Password", "Hostname", "Protocol", "PuttySession", "Port", "ConnectToConsole",
        "UseCredSsp", "RenderingEngine", "ICAEncryptionStrength", "RDPAuthenticationLevel",
        "RDPMinutesToIdleTimeout", "RDPAlertIdleTimeout", "LoadBalanceInfo", "Colors",
        "Resolution", "AutomaticResize", "DisplayWallpaper", "DisplayThemes",
        "EnableFontSmoothing", "EnableDesktopComposition", "CacheBitmaps", "RedirectDiskDrives",
        "RedirectDiskDrivesCustom",
        "RedirectPorts", "RedirectPrinters", "RedirectSmartCards", "RedirectSound",
        "SoundQuality", "RedirectKeys", "Connected", "PreExtApp", "PostExtApp", "MacAddress",
        "UserField", "ExtApp", "VNCCompression", "VNCEncoding", "VNCAuthMode", "VNCProxyType",
        "VNCProxyIP", "VNCProxyPort", "VNCProxyUsername", "VNCProxyPassword", "VNCColors",
        "VNCSmartSizeMode", "VNCViewOnly", "RDGatewayUsageMethod", "RDGatewayHostname",
        "RDGatewayUseConnectionCredentials", "RDGatewayUsername", "RDGatewayPassword",
        "RDGatewayDomain",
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
    ];

    private static readonly string[] Order27 =
    [
        "Name", "VmId", "UseVmId", "UseEnhancedMode", "Type", "Expanded", "Descr", "Icon",
        "Panel", "Id", "Username", "Domain", "Password", "Hostname", "Protocol", "RdpVersion",
        "SSHTunnelConnectionName", "OpeningCommand", "SSHOptions", "PuttySession", "Port",
        "ConnectToConsole", "UseCredSsp", "RenderingEngine", "RDPAuthenticationLevel",
        "RDPMinutesToIdleTimeout", "RDPAlertIdleTimeout", "LoadBalanceInfo", "Colors",
        "Resolution", "AutomaticResize", "DisplayWallpaper", "DisplayThemes",
        "EnableFontSmoothing", "EnableDesktopComposition", "DisableFullWindowDrag",
        "DisableMenuAnimations", "DisableCursorShadow", "DisableCursorBlinking", "CacheBitmaps",
        "RedirectDiskDrives", "RedirectPorts", "RedirectPrinters", "RedirectClipboard",
        "RedirectSmartCards", "RedirectSound", "SoundQuality", "RedirectAudioCapture",
        "RedirectKeys", "Connected", "PreExtApp", "PostExtApp", "MacAddress", "UserField",
        "Favorite", "ExtApp", "StartProgram", "StartProgramWorkDir", "VNCCompression",
        "VNCEncoding", "VNCAuthMode", "VNCProxyType", "VNCProxyIP", "VNCProxyPort",
        "VNCProxyUsername", "VNCProxyPassword", "VNCColors", "VNCSmartSizeMode", "VNCViewOnly",
        "RDGatewayUsageMethod", "RDGatewayHostname", "RDGatewayUseConnectionCredentials",
        "RDGatewayExternalCredentialProvider", "RDGatewayUserViaAPI", "RDGatewayUsername",
        "RDGatewayPassword", "RDGatewayDomain", "UseRCG", "UseRestrictedAdmin", "UserViaAPI",
        "EC2InstanceId", "EC2Region", "ExternalCredentialProvider", "ExternalAddressProvider",
        "InheritCacheBitmaps", "InheritColors", "InheritDescription", "InheritDisplayThemes",
        "InheritDisplayWallpaper", "InheritEnableFontSmoothing",
        "InheritEnableDesktopComposition", "InheritDisableFullWindowDrag",
        "InheritDisableMenuAnimations", "InheritDisableCursorShadow",
        "InheritDisableCursorBlinking", "InheritDomain", "InheritIcon", "InheritPanel",
        "InheritPassword", "InheritPort", "InheritProtocol", "InheritRdpVersion",
        "InheritSSHTunnelConnectionName", "InheritOpeningCommand", "InheritSSHOptions",
        "InheritPuttySession", "InheritRedirectDiskDrives", "InheritRedirectKeys",
        "InheritRedirectPorts", "InheritRedirectPrinters", "InheritRedirectClipboard",
        "InheritRedirectSmartCards", "InheritRedirectSound", "InheritSoundQuality",
        "InheritRedirectAudioCapture", "InheritResolution", "InheritAutomaticResize",
        "InheritUseConsoleSession", "InheritUseCredSsp", "InheritRenderingEngine",
        "InheritUsername", "InheritRDPAuthenticationLevel", "InheritRDPMinutesToIdleTimeout",
        "InheritRDPAlertIdleTimeout", "InheritLoadBalanceInfo", "InheritPreExtApp",
        "InheritPostExtApp", "InheritMacAddress", "InheritUserField", "InheritFavorite",
        "InheritExtApp", "InheritVNCCompression", "InheritVNCEncoding", "InheritVNCAuthMode",
        "InheritVNCProxyType", "InheritVNCProxyIP", "InheritVNCProxyPort",
        "InheritVNCProxyUsername", "InheritVNCProxyPassword", "InheritVNCColors",
        "InheritVNCSmartSizeMode", "InheritVNCViewOnly", "InheritRDGatewayUsageMethod",
        "InheritRDGatewayHostname", "InheritRDGatewayUseConnectionCredentials",
        "InheritRDGatewayUsername", "InheritRDGatewayPassword", "InheritRDGatewayDomain",
        "InheritRDGatewayExternalCredentialProvider", "InheritRDGatewayUserViaAPI",
        "InheritVmId", "InheritUseVmId", "InheritUseEnhancedMode",
        "InheritExternalCredentialProvider", "InheritUserViaAPI", "InheritUseRCG",
        "InheritUseRestrictedAdmin",
    ];

    private static readonly string[] Order28 =
    [
        "Name", "VmId", "UseVmId", "UseEnhancedMode", "Type", "Expanded", "IsRootGroup",
        "Descr", "Icon", "Panel", "TabColor", "ConnectionFrameColor", "Id", "Username",
        "Domain", "Password", "Hostname", "Protocol", "RdpVersion", "SSHTunnelConnectionName",
        "OpeningCommand", "SSHOptions", "PuttySession", "Port", "ConnectToConsole",
        "UseCredSsp", "RenderingEngine", "RDPAuthenticationLevel", "RDPMinutesToIdleTimeout",
        "RDPAlertIdleTimeout", "LoadBalanceInfo", "Colors", "Resolution", "AutomaticResize",
        "DisplayWallpaper", "DisplayThemes", "EnableFontSmoothing", "EnableDesktopComposition",
        "DisableFullWindowDrag", "DisableMenuAnimations", "DisableCursorShadow",
        "DisableCursorBlinking", "CacheBitmaps", "RedirectDiskDrives",
        "RedirectDiskDrivesCustom", "RedirectPorts", "RedirectPrinters", "RedirectClipboard",
        "RedirectSmartCards", "RedirectSound", "SoundQuality", "RedirectAudioCapture",
        "RedirectKeys", "Connected", "PreExtApp", "PostExtApp", "MacAddress", "UserField",
        "EnvironmentTags", "Favorite", "ExtApp", "StartProgram", "StartProgramWorkDir",
        "VNCCompression", "VNCEncoding", "VNCAuthMode", "VNCProxyType", "VNCProxyIP",
        "VNCProxyPort", "VNCProxyUsername", "VNCProxyPassword", "VNCColors", "VNCSmartSizeMode",
        "VNCViewOnly", "RDGatewayUsageMethod", "RDGatewayHostname",
        "RDGatewayUseConnectionCredentials", "RDGatewayExternalCredentialProvider",
        "RDGatewayUserViaAPI", "RDGatewayUsername", "RDGatewayPassword", "RDGatewayAccessToken",
        "RDGatewayDomain", "UseRCG", "UseRestrictedAdmin", "UseRedirectionServerName",
        "UserViaAPI", "EC2InstanceId", "EC2Region", "ExternalCredentialProvider",
        "ExternalAddressProvider", "VaultOpenbaoMount", "VaultOpenbaoRole",
        "VaultOpenbaoSecretEngine", "InheritCacheBitmaps", "InheritColors",
        "InheritDescription", "InheritDisplayThemes", "InheritDisplayWallpaper",
        "InheritEnableFontSmoothing", "InheritEnableDesktopComposition",
        "InheritDisableFullWindowDrag", "InheritDisableMenuAnimations",
        "InheritDisableCursorShadow", "InheritDisableCursorBlinking", "InheritDomain",
        "InheritIcon", "InheritPanel", "InheritTabColor", "InheritConnectionFrameColor",
        "InheritPassword", "InheritPort", "InheritProtocol", "InheritRdpVersion",
        "InheritSSHTunnelConnectionName", "InheritOpeningCommand", "InheritSSHOptions",
        "InheritPuttySession", "InheritRedirectDiskDrives", "InheritRedirectDiskDrivesCustom",
        "InheritRedirectKeys", "InheritRedirectPorts", "InheritRedirectPrinters",
        "InheritRedirectClipboard", "InheritRedirectSmartCards", "InheritRedirectSound",
        "InheritSoundQuality", "InheritRedirectAudioCapture", "InheritResolution",
        "InheritAutomaticResize", "InheritUseConsoleSession", "InheritUseCredSsp",
        "InheritRenderingEngine", "InheritUsername", "InheritRDPAuthenticationLevel",
        "InheritRDPMinutesToIdleTimeout", "InheritRDPAlertIdleTimeout",
        "InheritLoadBalanceInfo", "InheritPreExtApp", "InheritPostExtApp", "InheritMacAddress",
        "InheritUserField", "InheritEnvironmentTags", "InheritFavorite", "InheritExtApp",
        "InheritVNCCompression", "InheritVNCEncoding", "InheritVNCAuthMode",
        "InheritVNCProxyType", "InheritVNCProxyIP", "InheritVNCProxyPort",
        "InheritVNCProxyUsername", "InheritVNCProxyPassword", "InheritVNCColors",
        "InheritVNCSmartSizeMode", "InheritVNCViewOnly", "InheritRDGatewayUsageMethod",
        "InheritRDGatewayHostname", "InheritRDGatewayUseConnectionCredentials",
        "InheritRDGatewayUsername", "InheritRDGatewayPassword", "InheritRDGatewayAccessToken",
        "InheritRDGatewayDomain", "InheritRDGatewayExternalCredentialProvider",
        "InheritRDGatewayUserViaAPI", "InheritVmId", "InheritUseVmId", "InheritUseEnhancedMode",
        "InheritExternalCredentialProvider", "InheritUserViaAPI", "InheritUseRCG",
        "InheritUseRestrictedAdmin", "InheritUseRedirectionServerName",
    ];

    private static readonly string[] Order29 = BuildOrder29();

    private static string[] BuildOrder29()
    {
        int firstFlag = Array.FindIndex(Order28, k => k.StartsWith("Inherit", StringComparison.Ordinal));
        if (firstFlag < 0) firstFlag = Order28.Length;
        var list = new List<string>(Order28.Length + 4);
        list.AddRange(Order28[..firstFlag]);
        list.Add("TerminalBackend");
        list.Add("Color");
        list.AddRange(Order28[firstFlag..]);
        list.Add("InheritTerminalBackend");
        list.Add("InheritColor");
        return list.ToArray();
    }

    public static string? Serialize(ConfCons doc, string password = MRNGCrypto.DefaultPassword)
    {
        string version = string.IsNullOrEmpty(doc.ConfVersion) ? "2.6" : doc.ConfVersion;
        var (order, writesOffInheritance) = version switch
        {
            "2.7" => (Order27, false),
            "2.8" => (Order28, false),
            "2.9" => (Order29, false),
            _ => (Order26, true)
        };

        var bodyBuilder = new StringBuilder();
        foreach (var root in doc.Roots)
        {
            WriteNode(root, 1, order, writesOffInheritance, bodyBuilder);
        }

        string body = bodyBuilder.ToString();
        if (doc.FullFileEncryption)
        {
            string? sealedBlob = MRNGCrypto.Encrypt(body, password, doc.KdfIterations);
            if (sealedBlob is null) return null;
            body = sealedBlob;
        }

        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n");
        sb.Append("<mrng:Connections xmlns:mrng=\"http://mremoteng.org\" Name=\"Connections\"");
        sb.Append($" Export=\"false\" EncryptionEngine=\"{doc.EncryptionEngine}\"");
        sb.Append($" BlockCipherMode=\"{doc.BlockCipherMode}\" KdfIterations=\"{doc.KdfIterations}\"");
        sb.Append($" FullFileEncryption=\"{(doc.FullFileEncryption ? "true" : "false")}\" Protected=\"{Escape(doc.Protected)}\"");
        sb.Append($" ConfVersion=\"{version}\">");
        sb.Append(doc.FullFileEncryption ? body : "\n" + body);
        sb.Append("</mrng:Connections>");
        return sb.ToString();
    }

    private static void WriteNode(MRNGNode node, int indent, string[] order, bool writesOffInheritance, StringBuilder sb)
    {
        string pad = new(' ', indent * 4);
        sb.Append(pad).Append("<Node ").Append(BuildAttributeString(node.Attributes, order, writesOffInheritance));

        if (node.IsContainer || node.PluginData is not null)
        {
            sb.Append(">\n");
            if (node.PluginData is not null)
            {
                sb.Append(pad).Append("    <PluginData>").Append(Escape(node.PluginData)).Append("</PluginData>\n");
            }
            foreach (var child in node.Children)
            {
                WriteNode(child, indent + 1, order, writesOffInheritance, sb);
            }
            sb.Append(pad).Append("</Node>\n");
        }
        else
        {
            sb.Append(" />\n");
        }
    }

    private static string BuildAttributeString(Dictionary<string, string> all, string[] order, bool writesOffInheritance)
    {
        var attrs = new Dictionary<string, string>(all, StringComparer.Ordinal);
        if (!writesOffInheritance)
        {
            foreach (var kv in all)
            {
                if (kv.Key.StartsWith("Inherit", StringComparison.Ordinal) && kv.Value != "true")
                {
                    attrs.Remove(kv.Key);
                }
            }
        }

        var parts = new List<string>(attrs.Count);
        var written = new HashSet<string>(StringComparer.Ordinal);

        foreach (var key in order)
        {
            if (attrs.TryGetValue(key, out var val))
            {
                parts.Add($"{key}=\"{Escape(val)}\"");
                written.Add(key);
            }
        }

        var extraKeys = new List<string>();
        foreach (var key in attrs.Keys)
        {
            if (!written.Contains(key)) extraKeys.Add(key);
        }
        extraKeys.Sort(StringComparer.Ordinal);

        foreach (var key in extraKeys)
        {
            parts.Add($"{key}=\"{Escape(attrs[key])}\"");
        }

        return string.Join(' ', parts);
    }

    private static string Escape(string? v) => (v ?? "")
        .Replace("&", "&amp;")
        .Replace("<", "&lt;")
        .Replace(">", "&gt;")
        .Replace("\"", "&quot;")
        .Replace("'", "&apos;")
        .Replace("\r", "&#xD;")
        .Replace("\n", "&#xA;")
        .Replace("\t", "&#x9;");
}

