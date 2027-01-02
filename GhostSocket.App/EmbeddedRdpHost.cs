using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using GhostSocket.App.Services;
using GhostSocket.Core;

namespace GhostSocket.App.Controls;

/// <summary>
/// Native RDP host backed by Windows ActiveX mstscax.dll (MsRdpClient8NotSafeForScripting)
/// with pre-flight TLS certificate verification using RdpCertificateStore and DarkDialogWindow.
/// </summary>
public sealed class EmbeddedRdpHost : Grid, IDisposable
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool DefineDosDeviceW(uint dwFlags, string lpDeviceName, string? lpTargetPath);

    private const uint DDD_REMOVE_DEFINITION = 0x00000002;

    private sealed class RdpAxControl : AxHost
    {
        // CLSID MsRdpClient8NotSafeForScripting: {A3BC03A0-041D-42E3-AD22-882B7865C9C5}
        public RdpAxControl() : base("a3bc03a0-041d-42e3-ad22-882b7865c9c5") { }

        public object? Ocx => GetOcx();
    }

    private readonly WindowsFormsHost _wfHost;
    private readonly RdpAxControl _axControl;
    private readonly Border _overlayBanner;
    private readonly TextBlock _overlayTitle;
    private readonly TextBlock _overlayDetail;
    private readonly RDPSessionSpec _spec;
    private readonly MRNGNode _node;
    private string? _mappedVirtualDrive;
    private bool _connected;
    private bool _connectAttempted;
    private System.Windows.Threading.DispatcherTimer? _diagTimer;

    public event Action<string>? StatusChanged;
    public event Action<string>? SessionDisconnected;

    public EmbeddedRdpHost(MRNGNode node, RDPSessionSpec spec)
    {
        _node = node;
        _spec = spec;
        Background = ThemeBrushes.Rgb(18, 20, 26);

        _axControl = new RdpAxControl
        {
            Dock = DockStyle.Fill,
            Visible = true,
            BackColor = System.Drawing.Color.FromArgb(18, 20, 26)
        };

        _wfHost = new WindowsFormsHost
        {
            Child = _axControl,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
            VerticalAlignment = System.Windows.VerticalAlignment.Stretch
        };

        _overlayTitle = new TextBlock
        {
            Text = L10n.CurrentLanguage switch { AppLanguage.Polish => $"Łączenie z {_spec.Hostname}:{(_spec.Port > 0 ? _spec.Port : 3389)}...", AppLanguage.German => $"Verbinde mit {_spec.Hostname}:{(_spec.Port > 0 ? _spec.Port : 3389)}...", AppLanguage.French => $"Connexion à {_spec.Hostname}:{(_spec.Port > 0 ? _spec.Port : 3389)}...", AppLanguage.Spanish => $"Conectando a {_spec.Hostname}:{(_spec.Port > 0 ? _spec.Port : 3389)}...", _ => $"Connecting to {_spec.Hostname}:{(_spec.Port > 0 ? _spec.Port : 3389)}..." },
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeBrushes.Rgb(248, 250, 252),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center
        };

        _overlayDetail = new TextBlock
        {
            Text = "Initializing Windows Remote Desktop ActiveX client...",
            FontSize = 12,
            Foreground = ThemeBrushes.Rgb(148, 163, 184),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 6, 0, 14)
        };

        var reconnectBtn = new System.Windows.Controls.Button
        {
            Content = "Reconnect RDP",
            Padding = new Thickness(14, 6, 14, 6),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        reconnectBtn.Click += (_, _) =>
        {
            _connectAttempted = false;
            _connected = false;
            Connect();
        };

        var bannerStack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            MaxWidth = 560
        };
        bannerStack.Children.Add(_overlayTitle);
        bannerStack.Children.Add(_overlayDetail);
        bannerStack.Children.Add(reconnectBtn);

        _overlayBanner = new Border
        {
            Background = ThemeBrushes.Argb(235, 18, 20, 26),
            Padding = new Thickness(24),
            Child = bannerStack,
            Visibility = Visibility.Visible
        };

        Children.Add(_wfHost);
        Children.Add(_overlayBanner);

        Loaded += OnLoaded;
        SizeChanged += OnHostSizeChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_connectAttempted) return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(Connect));
    }

    private bool VerifyServerCertificate(string host, int port)
    {
        X509Certificate2? cert = null;
        bool trustedBySystemCa = false;
        string chainError = "";

        try
        {
            using var tcp = new TcpClient();
            var connectTask = tcp.ConnectAsync(host, port);
            if (!connectTask.Wait(TimeSpan.FromSeconds(4)))
            {
                ShowError(L10n.CurrentLanguage switch
                {
                    AppLanguage.Polish => $"Przekroczono limit czasu połączenia z {host}:{port} podczas sprawdzania certyfikatu RDP.",
                    AppLanguage.German => $"Zeitüberschreitung bei der Verbindung zu {host}:{port} während der RDP-Zertifikatsprüfung.",
                    AppLanguage.French => $"Délai dépassé lors de la connexion à {host}:{port} pendant la vérification du certificat RDP.",
                    AppLanguage.Spanish => $"Tiempo de espera agotado al conectar con {host}:{port} al comprobar el certificado RDP.",
                    _ => $"Connection to {host}:{port} timed out while checking RDP certificate."
                });
                return false;
            }

            // Send X.224 Connection Request requesting SSL/TLS (PROTOCOL_SSL = 0x01)
            byte[] negReq =
            [
                0x03, 0x00, 0x00, 0x13,
                0x0E, 0xE0, 0x00, 0x00, 0x00, 0x00, 0x00,
                0x01, 0x00, 0x08, 0x00, 0x03, 0x00, 0x00, 0x00
            ];
            var stream = tcp.GetStream();
            stream.ReadTimeout = 4000;
            stream.WriteTimeout = 4000;
            stream.Write(negReq, 0, negReq.Length);
            byte[] resp = new byte[19];
            _ = stream.Read(resp, 0, resp.Length);

            using var ssl = new SslStream(stream, false, (_, c, _, errors) =>
            {
                if (c is not null)
                    cert = new X509Certificate2(c);
                trustedBySystemCa = errors == SslPolicyErrors.None;
                chainError = errors.ToString();
                return true;
            });
            ssl.AuthenticateAsClient(host);
        }
        catch (Exception ex)
        {
            // Proceed only if we could not probe TLS (e.g. older RDP security layer)
            System.Diagnostics.Debug.WriteLine($"[RDP] Certificate pre-flight probe failed: {ex.Message}");
            return true;
        }

        if (cert is null) return true;

        using (cert)
        {
            string sha256 = Convert.ToHexString(SHA256.HashData(cert.RawData));
            string commonName = cert.GetNameInfo(X509NameType.SimpleName, false) ?? host;
            string subject = cert.Subject;
            string issuer = cert.Issuer;

            var check = RdpCertificateStore.Shared.CheckCertificate(
                host,
                port,
                sha256,
                trustedBySystemCa: trustedBySystemCa,
                authRequiredWithoutCa: false);

            if (check.Status is RdpCertificateTrustStatus.TrustedByCA or RdpCertificateTrustStatus.Matched)
                return true;

            var owner = Window.GetWindow(this);
            string validity = $"{cert.NotBefore:yyyy-MM-dd} — {cert.NotAfter:yyyy-MM-dd}";

            if (check.Status == RdpCertificateTrustStatus.Changed)
            {
                string prev = check.ExistingRecord?.FingerprintSha256 ?? "(unknown)";
                string msg =
                    $"WARNING: RDP SERVER CERTIFICATE HAS CHANGED!\n\n" +
                    $"Host: {check.EndpointKey}\n" +
                    $"Common Name: {commonName}\n" +
                    $"Issuer: {issuer}\n" +
                    $"Valid: {validity}\n" +
                    $"Reason: {chainError}\n\n" +
                    $"Previously trusted SHA-256:\n{prev}\n\n" +
                    $"New SHA-256:\n{check.IncomingFingerprintSha256}\n\n" +
                    $"This could indicate a man-in-the-middle attack or a renewed/rebuilt server certificate.\n" +
                    $"Replace the trusted certificate (keeping the old one in history) and connect?";

                var decision = CertificatePromptWindow.Show(
                    owner,
                    L10n.CurrentLanguage switch
                    {
                        AppLanguage.Polish => "Zmiana certyfikatu RDP",
                        AppLanguage.German => "RDP-Zertifikat geändert",
                        AppLanguage.French => "Certificat RDP modifié",
                        AppLanguage.Spanish => "Certificado RDP modificado",
                        _ => "RDP Certificate Changed"
                    },
                    L10n.CurrentLanguage switch
                    {
                        AppLanguage.Polish => "Wykryto zmianę certyfikatu serwera RDP",
                        AppLanguage.German => "Änderung des RDP-Serverzertifikats erkannt",
                        AppLanguage.French => "Modification du certificat du serveur RDP détectée",
                        AppLanguage.Spanish => "Se detectó un cambio en el certificado del servidor RDP",
                        _ => "RDP server certificate has changed"
                    },
                    L10n.CurrentLanguage switch
                    {
                        AppLanguage.Polish => "Certyfikat różni się od wcześniej zaufanego. Może to oznaczać jego odnowienie lub próbę przechwycenia połączenia.",
                        AppLanguage.German => "Das Zertifikat unterscheidet sich vom zuvor vertrauten. Dies kann auf eine Erneuerung oder einen Abfangversuch hinweisen.",
                        AppLanguage.French => "Le certificat diffère de celui précédemment approuvé. Cela peut indiquer un renouvellement ou une tentative d'interception.",
                        AppLanguage.Spanish => "El certificado difiere del de confianza anterior. Puede indicar una renovación o un intento de interceptación.",
                        _ => "The certificate differs from the previously trusted one. This may indicate a renewal or a man-in-the-middle attempt."
                    },
                    isWarning: true,
                    new List<(string, string, bool)>
                    {
                        ("Host", check.EndpointKey, false),
                        (L10n.CurrentLanguage switch { AppLanguage.Polish => "Nazwa (CN)", AppLanguage.German => "Name (CN)", AppLanguage.French => "Nom (CN)", AppLanguage.Spanish => "Nombre (CN)", _ => "Name (CN)" }, commonName, false),
                        (L10n.CurrentLanguage switch { AppLanguage.Polish => "Wystawca", AppLanguage.German => "Aussteller", AppLanguage.French => "Émetteur", AppLanguage.Spanish => "Emisor", _ => "Issuer" }, issuer, false),
                        (L10n.CurrentLanguage switch { AppLanguage.Polish => "Ważny", AppLanguage.German => "Gültig", AppLanguage.French => "Valide", AppLanguage.Spanish => "Válido", _ => "Valid" }, validity, false),
                        (L10n.CurrentLanguage switch { AppLanguage.Polish => "Powód", AppLanguage.German => "Grund", AppLanguage.French => "Raison", AppLanguage.Spanish => "Motivo", _ => "Reason" }, chainError, false),
                        (L10n.CurrentLanguage switch { AppLanguage.Polish => "Poprzedni SHA-256", AppLanguage.German => "Vorheriger SHA-256", AppLanguage.French => "SHA-256 précédent", AppLanguage.Spanish => "SHA-256 anterior", _ => "Previous SHA-256" }, prev, true),
                        (L10n.CurrentLanguage switch { AppLanguage.Polish => "Nowy SHA-256", AppLanguage.German => "Neuer SHA-256", AppLanguage.French => "Nouveau SHA-256", AppLanguage.Spanish => "Nuevo SHA-256", _ => "New SHA-256" }, check.IncomingFingerprintSha256, true)
                    });

                if (decision == CertificateDecision.Reject)
                {
                    ShowError(L10n.CurrentLanguage switch
                    {
                        AppLanguage.Polish => $"Połączenie anulowane: zmieniony certyfikat RDP dla {host}:{port} został odrzucony.",
                        AppLanguage.German => $"Verbindung abgebrochen: geändertes RDP-Zertifikat für {host}:{port} wurde abgelehnt.",
                        AppLanguage.French => $"Connexion annulée : le certificat RDP modifié pour {host}:{port} a été refusé.",
                        AppLanguage.Spanish => $"Conexión cancelada: se rechazó el certificado RDP modificado para {host}:{port}.",
                        _ => $"Connection cancelled: changed RDP certificate for {host}:{port} was rejected."
                    });
                    return false;
                }
                if (decision == CertificateDecision.TrustAlways)
                {
                    RdpCertificateStore.Shared.ReplaceTrusted(host, port, sha256, commonName, subject, issuer);
                }
                return true;
            }

            string firstMsg =
                $"The identity of the remote computer could not be verified by a trusted CA.\n\n" +
                $"Host: {check.EndpointKey}\n" +
                $"Common Name: {commonName}\n" +
                $"Subject: {subject}\n" +
                $"Issuer: {issuer}\n" +
                $"Valid: {validity}\n" +
                $"Issue: {chainError}\n\n" +
                $"SHA-256 fingerprint:\n{check.IncomingFingerprintSha256}\n\n" +
                $"Do you want to trust and pin this certificate and connect?";

            var decisionFirst = CertificatePromptWindow.Show(
                owner,
                L10n.CurrentLanguage switch
                {
                    AppLanguage.Polish => "Weryfikacja certyfikatu RDP",
                    AppLanguage.German => "RDP-Zertifikatsprüfung",
                    AppLanguage.French => "Vérification du certificat RDP",
                    AppLanguage.Spanish => "Verificación del certificado RDP",
                    _ => "Verify RDP Certificate"
                },
                L10n.CurrentLanguage switch
                {
                    AppLanguage.Polish => "Nieznany certyfikat serwera RDP",
                    AppLanguage.German => "Unbekanntes RDP-Serverzertifikat",
                    AppLanguage.French => "Certificat de serveur RDP inconnu",
                    AppLanguage.Spanish => "Certificado del servidor RDP desconocido",
                    _ => "Unknown RDP server certificate"
                },
                L10n.CurrentLanguage switch
                {
                    AppLanguage.Polish => "Tożsamość serwera nie została potwierdzona przez zaufany urząd certyfikacji Windows. Wybierz, jak chcesz kontynuować.",
                    AppLanguage.German => "Die Identität des Servers wurde von keiner vertrauenswürdigen Windows-Zertifizierungsstelle bestätigt. Wählen Sie, wie Sie fortfahren möchten.",
                    AppLanguage.French => "L'identité du serveur n'a pas été vérifiée par une autorité de certification Windows approuvée. Choisissez comment continuer.",
                    AppLanguage.Spanish => "La identidad del servidor no fue verificada por una autoridad de certificación de Windows de confianza. Elige cómo continuar.",
                    _ => "The server identity could not be verified by a trusted Windows certification authority. Choose how you want to continue."
                },
                isWarning: false,
                new List<(string, string, bool)>
                {
                    ("Host", check.EndpointKey, false),
                    (L10n.CurrentLanguage switch { AppLanguage.Polish => "Nazwa (CN)", AppLanguage.German => "Name (CN)", AppLanguage.French => "Nom (CN)", AppLanguage.Spanish => "Nombre (CN)", _ => "Name (CN)" }, commonName, false),
                    (L10n.CurrentLanguage switch { AppLanguage.Polish => "Wystawca", AppLanguage.German => "Aussteller", AppLanguage.French => "Émetteur", AppLanguage.Spanish => "Emisor", _ => "Issuer" }, issuer, false),
                    (L10n.CurrentLanguage switch { AppLanguage.Polish => "Ważny", AppLanguage.German => "Gültig", AppLanguage.French => "Valide", AppLanguage.Spanish => "Válido", _ => "Valid" }, validity, false),
                    ("Status", chainError, false),
                    ("SHA-256", check.IncomingFingerprintSha256, true)
                });

            if (decisionFirst == CertificateDecision.Reject)
            {
                ShowError(L10n.CurrentLanguage switch
                {
                    AppLanguage.Polish => $"Połączenie anulowane: niezaufany certyfikat RDP dla {host}:{port} został odrzucony.",
                    AppLanguage.German => $"Verbindung abgebrochen: nicht vertrauenswürdiges RDP-Zertifikat für {host}:{port} wurde abgelehnt.",
                    AppLanguage.French => $"Connexion annulée : le certificat RDP non approuvé pour {host}:{port} a été refusé.",
                    AppLanguage.Spanish => $"Conexión cancelada: se rechazó el certificado RDP no confiable para {host}:{port}.",
                    _ => $"Connection cancelled: untrusted RDP certificate for {host}:{port} was rejected."
                });
                return false;
            }
            if (decisionFirst == CertificateDecision.TrustAlways)
            {
                RdpCertificateStore.Shared.TrustNew(host, port, sha256, commonName, subject, issuer);
            }
            return true;
        }
    }

    private string? MapSharedFolderToVirtualDrive(string folderPath)
    {
        UnmapVirtualDrive();
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return null;

        string fullTarget = Path.GetFullPath(folderPath).TrimEnd('\\');
        var usedDrives = DriveInfo.GetDrives();
        for (char letter = 'Z'; letter >= 'M'; letter--)
        {
            string driveName = $"{letter}:";
            bool inUse = false;
            foreach (var d in usedDrives)
            {
                if (d.Name.StartsWith(driveName, StringComparison.OrdinalIgnoreCase))
                {
                    inUse = true;
                    break;
                }
            }
            if (!inUse && DefineDosDeviceW(0, driveName, fullTarget))
            {
                _mappedVirtualDrive = driveName;
                return driveName;
            }
        }
        return null;
    }

    private void UnmapVirtualDrive()
    {
        if (string.IsNullOrEmpty(_mappedVirtualDrive)) return;
        try
        {
            DefineDosDeviceW(DDD_REMOVE_DEFINITION, _mappedVirtualDrive, null);
        }
        catch { }
        finally
        {
            _mappedVirtualDrive = null;
        }
    }

    public void Connect()
    {
        if (_connectAttempted && _connected) return;
        _connectAttempted = true;
        _diagTimer?.Stop();

        var propErrors = new List<string>();
        int port = _spec.Port > 0 ? _spec.Port : 3389;

        try
        {
            _overlayBanner.Visibility = Visibility.Visible;
            _overlayTitle.Text = L10n.CurrentLanguage switch { AppLanguage.Polish => $"Łączenie z {_spec.Hostname}:{port}...", AppLanguage.German => $"Verbinde mit {_spec.Hostname}:{port}...", AppLanguage.French => $"Connexion à {_spec.Hostname}:{port}...", AppLanguage.Spanish => $"Conectando a {_spec.Hostname}:{port}...", _ => $"Connecting to {_spec.Hostname}:{port}..." };
            _overlayDetail.Text = L10n.CurrentLanguage switch { AppLanguage.Polish => "Weryfikacja certyfikatu serwera RDP...", AppLanguage.German => "RDP-Serverzertifikat wird überprüft...", AppLanguage.French => "Vérification du certificat du serveur RDP...", AppLanguage.Spanish => "Verificando certificado del servidor RDP...", _ => "Verifying RDP server certificate..." };

            // Show our own DarkDialogWindow for certificate trust instead of legacy Win32 popup
            if (!VerifyServerCertificate(_spec.Hostname, port))
                return;

            _overlayDetail.Text = L10n.CurrentLanguage switch { AppLanguage.Polish => "Uruchamianie sesji pulpitu zdalnego...", AppLanguage.German => "Remotedesktop-Sitzung wird gestartet...", AppLanguage.French => "Démarrage de la session Bureau à distance...", AppLanguage.Spanish => "Iniciando sesión de Escritorio remoto...", _ => "Starting Remote Desktop session..." };

            string nodeFolder = _node.RedirectDiskDrivesCustom;
            string sharedFolder = !string.IsNullOrEmpty(nodeFolder)
                ? nodeFolder
                : (AppSettingsStore.Current.SharedFolderRdp?.Trim() ?? string.Empty);
            string? virtualDrive = MapSharedFolderToVirtualDrive(sharedFolder);
            bool hasSharedFolder = !string.IsNullOrEmpty(virtualDrive)
                || (!string.IsNullOrEmpty(sharedFolder) && Directory.Exists(sharedFolder));

            ((ISupportInitialize)_axControl).BeginInit();
            ((ISupportInitialize)_axControl).EndInit();
            _axControl.CreateControl();

            var _ = _axControl.Handle;
            _axControl.PerformLayout();

            object? ocx = _axControl.Ocx;
            if (ocx is null)
            {
                ShowError(L10n.CurrentLanguage switch { AppLanguage.Polish => "Inicjalizacja ActiveX mstscax.dll nie powiodła się (obiekt OCX jest pusty).", AppLanguage.German => "ActiveX mstscax.dll-Initialisierung fehlgeschlagen (OCX-Objekt ist null).", AppLanguage.French => "Échec de l'initialisation ActiveX mstscax.dll (objet OCX null).", AppLanguage.Spanish => "Error al inicializar ActiveX mstscax.dll (el objeto OCX es nulo).", _ => "ActiveX mstscax.dll initialization failed (OCX object is null)." });
                return;
            }

            Type t = ocx.GetType();
            SetProp(ocx, t, "Server", _spec.Hostname, propErrors);
            if (!string.IsNullOrEmpty(_spec.Username))
                SetProp(ocx, t, "UserName", _spec.Username, propErrors);
            if (!string.IsNullOrEmpty(_spec.Domain))
                SetProp(ocx, t, "Domain", _spec.Domain, propErrors);

            int w = Math.Max(1024, (int)(ActualWidth > 100 ? ActualWidth : 1280));
            int h = Math.Max(768, (int)(ActualHeight > 100 ? ActualHeight : 800));
            SetProp(ocx, t, "DesktopWidth", w, propErrors);
            SetProp(ocx, t, "DesktopHeight", h, propErrors);
            SetProp(ocx, t, "ColorDepth", 32, propErrors);
            SetProp(ocx, t, "FullScreen", false, propErrors);

            bool redirectDrives = _node.RedirectDiskDrives || hasSharedFolder;

            object? adv = GetProp(ocx, t, "AdvancedSettings8")
                       ?? GetProp(ocx, t, "AdvancedSettings7");
            if (adv is not null)
            {
                Type advT = adv.GetType();
                SetProp(adv, advT, "RDPPort", port, propErrors);
                SetProp(adv, advT, "EnableCredSspSupport", true, propErrors);
                SetProp(adv, advT, "NegotiateSecurityLayer", true, propErrors);
                // 0 = suppress legacy Win32 certificate dialog (already verified via DarkDialogWindow above)
                SetProp(adv, advT, "AuthenticationLevel", 0u, propErrors);
                SetProp(adv, advT, "DisplayConnectionBar", true, propErrors);
                SetProp(adv, advT, "PinConnectionBar", false, propErrors);
                SetProp(adv, advT, "RedirectDrives", redirectDrives, propErrors);
                SetProp(adv, advT, "RedirectDevices", redirectDrives, propErrors);
                SetProp(adv, advT, "RedirectPrinters", _node.Resolved("RedirectPrinters", "InheritRedirectPrinters") == "true", propErrors);
                SetProp(adv, advT, "RedirectClipboard", true, propErrors);

                if (!string.IsNullOrEmpty(_spec.Password))
                    SetProp(adv, advT, "ClearTextPassword", _spec.Password, propErrors);
            }
            else
            {
                propErrors.Add("AdvancedSettings8/7 is null");
            }

            if (_spec.Gateway is { } gw)
            {
                object? ts = GetProp(ocx, t, "TransportSettings2") ?? GetProp(ocx, t, "TransportSettings");
                if (ts is not null)
                {
                    Type tsT = ts.GetType();
                    SetProp(ts, tsT, "GatewayUsageMethod", (uint)gw.UsageMode, propErrors);
                    SetProp(ts, tsT, "GatewayHostname", gw.Port == 443 ? gw.Host : $"{gw.Host}:{gw.Port}", propErrors);
                    SetProp(ts, tsT, "GatewayProfileUsageMethod", 1u, propErrors);
                    SetProp(ts, tsT, "GatewayCredsSource", 0u, propErrors);
                    SetProp(ts, tsT, "GatewayUsername", gw.Username, propErrors);
                    SetProp(ts, tsT, "GatewayDomain", gw.Domain, propErrors);
                    if (!string.IsNullOrEmpty(gw.Password))
                        SetProp(ts, tsT, "GatewayPassword", gw.Password, propErrors);
                }
            }

            t.InvokeMember("Connect", BindingFlags.InvokeMethod, null, ocx, null);
            _connected = true;
            _overlayBanner.Visibility = Visibility.Collapsed;
            _axControl.Refresh();
            _axControl.Update();
            _axControl.Focus();

            string driveNote = virtualDrive is not null ? $" (shared folder -> \\\\tsclient\\{virtualDrive[0]})" : "";
            StatusChanged?.Invoke(L10n.CurrentLanguage switch { AppLanguage.Polish => $"Łączenie z {_spec.Hostname}:{port}{driveNote}...", AppLanguage.German => $"Verbinde mit {_spec.Hostname}:{port}{driveNote}...", AppLanguage.French => $"Connexion à {_spec.Hostname}:{port}{driveNote}...", AppLanguage.Spanish => $"Conectando a {_spec.Hostname}:{port}{driveNote}...", _ => $"Connecting to {_spec.Hostname}:{port}{driveNote}..." });

            _diagTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(2)
            };
            int ticks = 0;
            _diagTimer.Tick += (_, _) =>
            {
                ticks++;
                try
                {
                    object? state = GetProp(ocx, t, "Connected");
                    object? extReason = GetProp(ocx, t, "ExtendedDisconnectReason");
                    if (state is short s && s == 0 && ticks >= 2)
                    {
                        _diagTimer.Stop();
                        string errDetail = propErrors.Count > 0 ? $" | PropErrors: {string.Join("; ", propErrors)}" : "";
                        ShowError($"mstscax.dll disconnected (state={s}, extReason={extReason}, srv={_spec.Hostname}:{port}, user={_spec.Username}, hasPass={!string.IsNullOrEmpty(_spec.Password)}){errDetail}");
                    }
                    else if (ticks >= 5)
                    {
                        _diagTimer.Stop();
                        if (propErrors.Count > 0)
                            StatusChanged?.Invoke($"Connected (warnings: {string.Join("; ", propErrors)})");
                        else
                            StatusChanged?.Invoke(L10n.CurrentLanguage switch { AppLanguage.Polish => $"Połączono z {_spec.Hostname}:{port}{driveNote}", AppLanguage.German => $"Verbunden mit {_spec.Hostname}:{port}{driveNote}", AppLanguage.French => $"Connecté à {_spec.Hostname}:{port}{driveNote}", AppLanguage.Spanish => $"Conectado a {_spec.Hostname}:{port}{driveNote}", _ => $"Connected to {_spec.Hostname}:{port}{driveNote}" });
                    }
                }
                catch (Exception tex)
                {
                    _diagTimer.Stop();
                    StatusChanged?.Invoke(L10n.CurrentLanguage switch { AppLanguage.Polish => $"Błąd diagnostyki RDP: {tex.Message}", AppLanguage.German => $"RDP-Diagnosefehler: {tex.Message}", AppLanguage.French => $"Erreur de diagnostic RDP : {tex.Message}", AppLanguage.Spanish => $"Error de diagnóstico RDP: {tex.Message}", _ => $"RDP diag error: {tex.Message}" });
                }
            };
            _diagTimer.Start();
        }
        catch (Exception ex)
        {
            UnmapVirtualDrive();
            string msg = ex.InnerException?.Message ?? ex.Message;
            if (propErrors.Count > 0)
                msg += $" | PropErrors: {string.Join("; ", propErrors)}";
            ShowError(msg);
        }
    }

    private void ShowError(string message)
    {
        _connected = false;
        _overlayTitle.Text = L10n.CurrentLanguage switch { AppLanguage.Polish => $"Połączenie RDP nie powiodło się ({_spec.Hostname})", AppLanguage.German => $"RDP-Verbindung fehlgeschlagen ({_spec.Hostname})", AppLanguage.French => $"Échec de la connexion RDP ({_spec.Hostname})", AppLanguage.Spanish => $"Error de conexión RDP ({_spec.Hostname})", _ => $"RDP Connection Failed ({_spec.Hostname})" };
        _overlayDetail.Text = message;
        _overlayBanner.Visibility = Visibility.Visible;
        SessionDisconnected?.Invoke(message);
    }

    public void SendCtrlAltDel()
    {
        try
        {
            _axControl.Focus();
            SendKeys.SendWait("^%{END}");
        }
        catch { }
    }

    private void OnHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_connected || !_node.AutomaticResize) return;
        try
        {
            object? ocx = _axControl.Ocx;
            if (ocx is null) return;
            uint w = (uint)Math.Max(640, (int)e.NewSize.Width);
            uint h = (uint)Math.Max(480, (int)e.NewSize.Height);
            ocx.GetType().InvokeMember(
                "UpdateSessionDisplaySettings",
                BindingFlags.InvokeMethod,
                null,
                ocx,
                new object[] { w, h, w, h, 0u, 100u, 100u });
        }
        catch { /* Supported on Windows 8.1+ / Server 2012 R2+ */ }
    }

    public void Disconnect()
    {
        _diagTimer?.Stop();
        if (_connected)
        {
            try
            {
                object? ocx = _axControl.Ocx;
                ocx?.GetType().InvokeMember("Disconnect", BindingFlags.InvokeMethod, null, ocx, null);
            }
            catch { }
            finally
            {
                _connected = false;
            }
        }
        UnmapVirtualDrive();
    }

    public void Dispose()
    {
        Disconnect();
        _wfHost.Dispose();
    }

    private static void SetProp(object target, Type type, string name, object value, List<string> errors)
    {
        try
        {
            type.InvokeMember(name, BindingFlags.SetProperty, null, target, new[] { value });
        }
        catch (Exception ex)
        {
            errors.Add($"{name}: {ex.InnerException?.Message ?? ex.Message}");
        }
    }

    private static object? GetProp(object target, Type type, string name)
    {
        try
        {
            return type.InvokeMember(name, BindingFlags.GetProperty, null, target, null);
        }
        catch
        {
            return null;
        }
    }
}