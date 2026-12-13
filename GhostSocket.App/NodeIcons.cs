using Brushes = System.Windows.Media.Brushes;
using Point = System.Windows.Point;
using Pen = System.Windows.Media.Pen;
using FontFamily = System.Windows.Media.FontFamily;
using FlowDirection = System.Windows.FlowDirection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using GhostSocket.Core;

namespace GhostSocket.App;

public sealed record NodeIconOption(string Key, string Label, ImageSource Icon);

public static class NodeIconCatalog
{
    private static readonly Dictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static readonly IReadOnlyList<NodeIconOption> All = BuildCatalog();

    private static IReadOnlyList<NodeIconOption> BuildCatalog()
    {
        var specs = new (string Key, string Label)[]
        {
            ("", "Protocol Default"),
            ("Folder", "Folder"),
            ("Windows", "Windows Server / Workstation"),
            ("RDP", "Remote Desktop (RDP)"),
            ("CiscoISE", "Cisco ISE (Identity Services Engine)"),
            ("Cisco", "Cisco IOS / NX-OS / ASA"),
            ("F5", "F5 BIG-IP / LTM"),
            ("FortiGate", "FortiGate / FortiOS"),
            ("Switch", "Network Switch"),
            ("Router", "Core / Edge Router"),
            ("Firewall", "Firewall / Security Appliance"),
            ("Linux", "Linux / UNIX Host"),
            ("SSH", "SSH Terminal"),
            ("Bastion", "Bastion / Jump Host"),
            ("Cloud", "Cloud / Azure / AWS"),
            ("VPN", "VPN Concentrator / Gateway"),
            ("Database", "Database Server"),
            ("Storage", "NAS / SAN Storage"),
            ("Web", "Web / Management UI (HTTP/S)"),
            ("Console", "OOB Serial / Console Server")
        };

        var list = new List<NodeIconOption>(specs.Length);
        foreach (var (key, label) in specs)
        {
            var img = CreateColoredVectorIcon(string.IsNullOrEmpty(key) ? "Default" : key);
            Cache[string.IsNullOrEmpty(key) ? "Default" : key] = img;
            list.Add(new NodeIconOption(key, label, img));
        }
        return list;
    }

        public static ImageSource ResolveImage(MRNGNode node)
    {
        bool inheritIcon = string.Equals(
            node.Attributes.GetValueOrDefault("InheritIcon"),
            "true",
            StringComparison.OrdinalIgnoreCase);

        string ownIcon = node.Attributes.GetValueOrDefault("Icon") ?? "";

        // 1. Use explicit icon on this node if set and not explicitly overridden by InheritIcon
        if (!inheritIcon && !string.IsNullOrWhiteSpace(ownIcon) && Cache.TryGetValue(ownIcon, out var explicitImg))
            return explicitImg;

        // 2. Walk up parent folders to inherit the nearest configured folder icon
        var ancestor = node.Parent;
        while (ancestor is not null)
        {
            string ancIcon = ancestor.Attributes.GetValueOrDefault("Icon") ?? "";
            if (!string.IsNullOrWhiteSpace(ancIcon) && Cache.TryGetValue(ancIcon, out var inheritedImg))
                return inheritedImg;

            bool ancInherit = string.Equals(
                ancestor.Attributes.GetValueOrDefault("InheritIcon"),
                "true",
                StringComparison.OrdinalIgnoreCase);

            // Stop walking if ancestor explicitly chose default folder icon (not inheriting)
            if (!ancInherit && string.IsNullOrWhiteSpace(ancIcon))
                break;

            ancestor = ancestor.Parent;
        }

        // 3. Fallback to protocol/folder default
        if (node.IsContainer)
            return Cache["Folder"];

        string protoKey = node.ProtocolType switch
        {
            "RDP" => "RDP",
            "SSH1" or "SSH2" => "SSH",
            "Telnet" => "Console",
            "HTTP" or "HTTPS" => "Web",
            "VNC" => "Windows",
            _ => "Default"
        };
        return Cache.TryGetValue(protoKey, out var protoImg) ? protoImg : Cache["Default"];
    }
    public static ImageSource GetByKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return Cache["Default"];
        return Cache.TryGetValue(key, out var img) ? img : Cache["Default"];
    }

    private static DrawingImage CreateColoredVectorIcon(string key)
    {
        var group = new DrawingGroup();
        // Transparent 16x16 bounds anchor so all icons render at identical 16x16 aspect
        group.Children.Add(new GeometryDrawing(
            Brushes.Transparent,
            null,
            new RectangleGeometry(new Rect(0, 0, 16, 16))));

        switch (key)
        {
            case "Folder":
                AddRoundedRect(group, "#F59E0B", 1, 2.5, 6.2, 3, 1.2);
                AddRoundedRect(group, "#FBBF24", 1, 4.2, 14, 9.5, 1.8);
                AddRoundedRect(group, "#FDE68A", 1, 5.2, 14, 1.2, 0.5);
                break;

            case "Windows":
                // Crisp 4-pane colorful Windows Server / Workstation logo (no missing Unicode glyph!)
                AddRoundedRect(group, "#00A4EF", 1.5, 1.5, 6.0, 6.0, 0.8);
                AddRoundedRect(group, "#38BDF8", 8.5, 1.5, 6.0, 6.0, 0.8);
                AddRoundedRect(group, "#0284C7", 1.5, 8.5, 6.0, 6.0, 0.8);
                AddRoundedRect(group, "#60A5FA", 8.5, 8.5, 6.0, 6.0, 0.8);
                break;

            case "RDP":
                AddRoundedRect(group, "#2563EB", 1.5, 2, 13, 9.5, 1.6);
                AddRoundedRect(group, "#93C5FD", 3, 3.5, 10, 6.5, 0.6);
                AddRoundedRect(group, "#64748B", 6, 11.5, 4, 1.5, 0.3);
                AddRoundedRect(group, "#94A3B8", 4.5, 13, 7, 1.2, 0.5);
                // Bidirectional arrows inside screen
                AddLine(group, "#1E3A8A", 1.4, 5, 5.8, 11, 5.8);
                AddLine(group, "#1E3A8A", 1.4, 5, 7.8, 11, 7.8);
                break;

            case "CiscoISE":
                // Cisco ISE — Teal/Emerald Identity Shield with gold access key dot
                var shieldGeo = Geometry.Parse("M 8,1.2 L 14,3.5 L 14,8.2 C 14,11.8 11.3,14.2 8,15.0 C 4.7,14.2 2,11.8 2,8.2 L 2,3.5 Z");
                group.Children.Add(new GeometryDrawing(CreateBrush("#0D9488"), CreatePen("#5EEAD4", 0.8), shieldGeo));
                group.Children.Add(new GeometryDrawing(CreateBrush("#FBBF24"), null, new EllipseGeometry(new Point(8, 6.5), 2.1, 2.1)));
                AddRoundedRect(group, "#FEF08A", 7.1, 8.2, 1.8, 3.6, 0.5);
                break;

            case "F5":
                // F5 BIG-IP — Signature crimson-red sphere with crisp white "f5"
                group.Children.Add(new GeometryDrawing(
                    CreateBrush("#E11D48"),
                    CreatePen("#FDA4AF", 0.7),
                    new EllipseGeometry(new Point(8, 8), 6.8, 6.8)));
                var f5Text = new FormattedText(
                    "f5",
                    System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                    8.5,
                    Brushes.White,
                    1.0);
                group.Children.Add(new GeometryDrawing(Brushes.White, null, f5Text.BuildGeometry(new Point(4.1, 2.5))));
                break;

            case "Cisco":
                // Cisco bridge waves in signature cyan-blue
                AddRoundedRect(group, "#0284C7", 1.2, 2.2, 13.6, 11.6, 2.2);
                AddLine(group, "#E0F2FE", 1.3, 3.2, 10.5, 3.2, 7.5);
                AddLine(group, "#E0F2FE", 1.3, 5.6, 10.5, 5.6, 5.2);
                AddLine(group, "#FFFFFF", 1.5, 8.0, 10.5, 8.0, 4.0);
                AddLine(group, "#E0F2FE", 1.3, 10.4, 10.5, 10.4, 5.2);
                AddLine(group, "#E0F2FE", 1.3, 12.8, 10.5, 12.8, 7.5);
                break;

            case "FortiGate":
                // FortiGate red/white/dark security blocks
                AddRoundedRect(group, "#DC2626", 1.5, 1.5, 13, 13, 2.0);
                AddRoundedRect(group, "#FFFFFF", 3.2, 3.2, 2.6, 2.6, 0.3);
                AddRoundedRect(group, "#FFFFFF", 6.7, 3.2, 2.6, 2.6, 0.3);
                AddRoundedRect(group, "#FFFFFF", 10.2, 3.2, 2.6, 2.6, 0.3);
                AddRoundedRect(group, "#FFFFFF", 3.2, 6.7, 2.6, 2.6, 0.3);
                AddRoundedRect(group, "#FCA5A5", 6.7, 6.7, 2.6, 2.6, 0.3);
                AddRoundedRect(group, "#FFFFFF", 3.2, 10.2, 2.6, 2.6, 0.3);
                break;

            case "Switch":
                AddRoundedRect(group, "#059669", 1.2, 3.5, 13.6, 9, 1.8);
                AddLine(group, "#ECFDF5", 1.3, 3.2, 6.2, 12.8, 6.2);
                AddLine(group, "#A7F3D0", 1.3, 3.2, 9.8, 12.8, 9.8);
                group.Children.Add(new GeometryDrawing(Brushes.White, null, Geometry.Parse("M 11,4.6 L 13.2,6.2 L 11,7.8 Z")));
                group.Children.Add(new GeometryDrawing(Brushes.White, null, Geometry.Parse("M 5,8.2 L 2.8,9.8 L 5,11.4 Z")));
                break;

            case "Router":
                group.Children.Add(new GeometryDrawing(CreateBrush("#2563EB"), CreatePen("#93C5FD", 0.8), new EllipseGeometry(new Point(8, 8), 6.8, 6.8)));
                AddLine(group, "#FFFFFF", 1.3, 4.2, 8, 11.8, 8);
                AddLine(group, "#FFFFFF", 1.3, 8, 4.2, 8, 11.8);
                break;

            case "Firewall":
                AddRoundedRect(group, "#EA580C", 1.5, 2, 13, 12, 1.6);
                AddLine(group, "#FED7AA", 1.0, 1.5, 6, 14.5, 6);
                AddLine(group, "#FED7AA", 1.0, 1.5, 10, 14.5, 10);
                AddLine(group, "#FED7AA", 1.0, 6, 2, 6, 6);
                AddLine(group, "#FED7AA", 1.0, 10, 6, 10, 10);
                AddLine(group, "#FED7AA", 1.0, 6, 10, 6, 14);
                break;

            case "Linux":
                AddRoundedRect(group, "#334155", 1.8, 1.8, 12.4, 12.4, 3.0);
                group.Children.Add(new GeometryDrawing(CreateBrush("#FACC15"), null, new EllipseGeometry(new Point(8, 9.2), 4.2, 4.5)));
                group.Children.Add(new GeometryDrawing(CreateBrush("#0F172A"), null, new EllipseGeometry(new Point(8, 5.2), 3.1, 2.8)));
                group.Children.Add(new GeometryDrawing(Brushes.White, null, new EllipseGeometry(new Point(6.9, 4.8), 0.7, 0.9)));
                group.Children.Add(new GeometryDrawing(Brushes.White, null, new EllipseGeometry(new Point(9.1, 4.8), 0.7, 0.9)));
                AddRoundedRect(group, "#F97316", 6.6, 5.8, 2.8, 1.2, 0.5);
                break;

            case "SSH":
                AddRoundedRect(group, "#1E293B", 1.5, 2, 13, 12, 2.0);
                group.Children.Add(new GeometryDrawing(null, CreatePen("#4ADE80", 1.6), Geometry.Parse("M 4.2,5.5 L 7.2,8.0 L 4.2,10.5")));
                AddLine(group, "#38BDF8", 1.6, 8.2, 10.5, 11.8, 10.5);
                break;

            case "Bastion":
                AddRoundedRect(group, "#7C3AED", 2.2, 2.0, 11.6, 12.0, 1.8);
                AddRoundedRect(group, "#DDD6FE", 4.0, 4.2, 8.0, 2.0, 0.4);
                AddRoundedRect(group, "#C4B5FD", 6.2, 7.5, 3.6, 6.5, 0.8);
                break;

            case "Cloud":
                var cloudGeo = Geometry.Parse("M 4.5,12.5 L 11.8,12.5 C 13.6,12.5 14.8,11.2 14.8,9.6 C 14.8,8.1 13.7,6.9 12.2,6.7 C 11.7,4.5 9.8,3.0 7.5,3.0 C 4.9,3.0 2.8,5.0 2.7,7.5 C 1.7,8.0 1.2,9.0 1.2,10.1 C 1.2,11.5 2.6,12.5 4.5,12.5 Z");
                group.Children.Add(new GeometryDrawing(CreateBrush("#38BDF8"), CreatePen("#BAE6FD", 0.7), cloudGeo));
                break;

            case "VPN":
                AddRoundedRect(group, "#16A34A", 3.0, 7.0, 10.0, 7.2, 1.5);
                group.Children.Add(new GeometryDrawing(null, CreatePen("#86EFAC", 1.6), Geometry.Parse("M 5.0,7.0 L 5.0,4.8 C 5.0,3.1 6.3,1.8 8.0,1.8 C 9.7,1.8 11.0,3.1 11.0,4.8 L 11.0,7.0")));
                group.Children.Add(new GeometryDrawing(Brushes.White, null, new EllipseGeometry(new Point(8, 10.4), 1.2, 1.2)));
                break;

            case "Database":
                group.Children.Add(new GeometryDrawing(CreateBrush("#6366F1"), null, new RectangleGeometry(new Rect(2.5, 3.8, 11, 8.6))));
                group.Children.Add(new GeometryDrawing(CreateBrush("#A5B4FC"), CreatePen("#E0E7FF", 0.6), new EllipseGeometry(new Point(8, 3.8), 5.5, 2.0)));
                group.Children.Add(new GeometryDrawing(CreateBrush("#4F46E5"), CreatePen("#C7D2FE", 0.6), new EllipseGeometry(new Point(8, 12.4), 5.5, 2.0)));
                break;

            case "Storage":
                AddRoundedRect(group, "#0891B2", 2, 2.5, 12, 4.5, 1.0);
                AddRoundedRect(group, "#0E7490", 2, 8.5, 12, 4.5, 1.0);
                group.Children.Add(new GeometryDrawing(CreateBrush("#4ADE80"), null, new EllipseGeometry(new Point(11.5, 4.7), 1.0, 1.0)));
                group.Children.Add(new GeometryDrawing(CreateBrush("#38BDF8"), null, new EllipseGeometry(new Point(11.5, 10.7), 1.0, 1.0)));
                break;

            case "Web":
                group.Children.Add(new GeometryDrawing(CreateBrush("#0284C7"), CreatePen("#7DD3FC", 0.8), new EllipseGeometry(new Point(8, 8), 6.6, 6.6)));
                group.Children.Add(new GeometryDrawing(null, CreatePen("#E0F2FE", 0.9), new EllipseGeometry(new Point(8, 8), 3.1, 6.4)));
                AddLine(group, "#E0F2FE", 0.9, 1.6, 8, 14.4, 8);
                break;

            case "Console":
                AddRoundedRect(group, "#D97706", 1.5, 3.0, 13, 10, 1.6);
                AddRoundedRect(group, "#1E293B", 3.2, 4.8, 9.6, 4.2, 0.6);
                AddLine(group, "#FBBF24", 1.2, 4.5, 6.9, 8.5, 6.9);
                group.Children.Add(new GeometryDrawing(CreateBrush("#4ADE80"), null, new EllipseGeometry(new Point(4.2, 11.2), 0.9, 0.9)));
                group.Children.Add(new GeometryDrawing(CreateBrush("#38BDF8"), null, new EllipseGeometry(new Point(7.0, 11.2), 0.9, 0.9)));
                break;

            default:
                AddRoundedRect(group, "#3B82F6", 2, 2, 12, 12, 2.5);
                group.Children.Add(new GeometryDrawing(Brushes.White, null, new EllipseGeometry(new Point(8, 8), 2.6, 2.6)));
                break;
        }

        var img = new DrawingImage(group);
        img.Freeze();
        return img;
    }

    private static SolidColorBrush CreateBrush(string hex)
    {
        var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        b.Freeze();
        return b;
    }

    private static Pen CreatePen(string hex, double thickness)
    {
        var p = new Pen(CreateBrush(hex), thickness);
        p.Freeze();
        return p;
    }

    private static void AddRoundedRect(DrawingGroup g, string hex, double x, double y, double w, double h, double r)
    {
        g.Children.Add(new GeometryDrawing(CreateBrush(hex), null, new RectangleGeometry(new Rect(x, y, w, h), r, r)));
    }

    private static void AddLine(DrawingGroup g, string hex, double thickness, double x1, double y1, double x2, double y2)
    {
        g.Children.Add(new GeometryDrawing(null, CreatePen(hex, thickness), new LineGeometry(new Point(x1, y1), new Point(x2, y2))));
    }
}



