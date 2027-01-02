using System;
using System.Net.Sockets;
using GhostSocket.App.Services;

namespace GhostSocket.App;

public static class ConnectionErrorFormatter
{
    public static string Format(Exception ex)
    {
        // 1. Check SocketException first (network-level errors)
        var socketEx = FindSocketException(ex);
        if (socketEx is not null)
        {
            return socketEx.SocketErrorCode switch
            {
                SocketError.TimedOut => L(
                    "Connection timed out. The host did not respond (check IP, firewall, or power state).",
                    "Przekroczono limit czasu połączenia. Host nie odpowiada (sprawdź adres IP, zaporę lub czy jest włączony).",
                    "Zeitüberschreitung der Verbindung. Der Host antwortet nicht (IP, Firewall oder Stromstatus prüfen).",
                    "Délai de connexion dépassé. L'hôte ne répond pas (vérifiez l'IP, le pare-feu ou l'alimentation).",
                    "Tiempo de espera agotado. El host no responde (comprueba la IP, el firewall o el estado)."),

                SocketError.ConnectionRefused => L(
                    "Connection refused. The host is reachable, but the port is closed or the service is not running.",
                    "Połączenie odrzucone. Host jest osiągalny, ale port jest zamknięty lub usługa nie działa.",
                    "Verbindung abgelehnt. Der Host ist erreichbar, aber der Port ist geschlossen oder der Dienst läuft nicht.",
                    "Connexion refusée. L'hôte est joignable, mais le port est fermé ou le service est arrêté.",
                    "Conexión rechazada. El host responde, pero el puerto está cerrado o el servicio no se está ejecutando."),

                SocketError.HostNotFound => L(
                    "Host not found. Check the hostname or DNS settings.",
                    "Nie znaleziono hosta. Sprawdź nazwę domenową lub ustawienia DNS.",
                    "Host nicht gefunden. Hostnamen oder DNS-Einstellungen prüfen.",
                    "Hôte introuvable. Vérifiez le nom d'hôte ou les paramètres DNS.",
                    "Host no encontrado. Comprueba el nombre de host o la configuración DNS."),

                SocketError.NetworkUnreachable or SocketError.HostUnreachable => L(
                    "Network or host unreachable. Check your network connection, VPN, or routing.",
                    "Sieć lub host są nieosiągalne. Sprawdź połączenie sieciowe, VPN lub routing.",
                    "Netzwerk oder Host nicht erreichbar. Netzwerkverbindung, VPN oder Routing prüfen.",
                    "Réseau ou hôte inaccessible. Vérifiez votre connexion réseau, VPN ou routage.",
                    "Red o host inaccesible. Comprueba tu conexión de red, VPN o enrutamiento."),

                SocketError.ConnectionReset or SocketError.ConnectionAborted => L(
                    "Connection was closed unexpectedly by the remote host.",
                    "Połączenie zostało nieoczekiwanie zerwane przez zdalny host.",
                    "Die Verbindung wurde unerwartet vom Remote-Host getrennt.",
                    "La connexion a été fermée de manière inattendue par l'hôte distant.",
                    "La conexión fue cerrada inesperadamente por el host remoto."),

                _ => FormatMessage(ex.Message)
            };
        }

        // 2. Check library-level exceptions (e.g. SSH.NET SshConnectionException, SshOperationTimeoutException, TimeoutException)
        string typeName = ex.GetType().Name;
        string msg = ex.Message ?? "";

        if (ex is TimeoutException ||
            typeName.Contains("Timeout", StringComparison.OrdinalIgnoreCase))
        {
            return L(
                "Connection timed out. The host did not respond (check IP, firewall, or power state).",
                "Przekroczono limit czasu połączenia. Host nie odpowiada (sprawdź adres IP, zaporę lub czy jest włączony).",
                "Zeitüberschreitung der Verbindung. Der Host antwortet nicht (IP, Firewall oder Stromstatus prüfen).",
                "Délai de connexion dépassé. L'hôte ne répond pas (vérifiez l'IP, le pare-feu ou l'alimentation).",
                "Tiempo de espera agotado. El host no responde (comprueba la IP, el firewall o el estado).");
        }

        var translated = FormatMessage(msg);
        if (!string.IsNullOrWhiteSpace(translated))
            return translated;

        return L(
            "Connection failed.",
            "Nie udało się nawiązać połączenia.",
            "Verbindung fehlgeschlagen.",
            "Échec de la connexion.",
            "Error al conectar.");
    }

    public static string FormatReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return L("Connection closed.", "Połączenie zamknięte.", "Verbindung geschlossen.", "Connexion fermée.", "Conexión cerrada.");

        return FormatMessage(reason);
    }

    private static string FormatMessage(string? msg)
    {
        if (string.IsNullOrWhiteSpace(msg))
            return string.Empty;

        if (msg.Contains("aborted by the server", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("connection was aborted", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("connection was reset", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("forcibly closed by the remote host", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("socket connection was aborted", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("connection closed by the server", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("client not connected", StringComparison.OrdinalIgnoreCase))
        {
            return L(
                "An established connection was aborted by the server.",
                "Nawiązane połączenie zostało przerwane przez serwer.",
                "Eine bestehende Verbindung wurde vom Server abgebrochen.",
                "Une connexion établie a été interrompue par le serveur.",
                "Una conexión establecida fue interrumpida por el servidor.");
        }

        if (msg.Contains("timed out", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("timeout", StringComparison.OrdinalIgnoreCase))
        {
            return L(
                "Connection timed out. The host did not respond (check IP, firewall, or power state).",
                "Przekroczono limit czasu połączenia. Host nie odpowiada (sprawdź adres IP, zaporę lub czy jest włączony).",
                "Zeitüberschreitung der Verbindung. Der Host antwortet nicht (IP, Firewall oder Stromstatus prüfen).",
                "Délai de connexion dépassé. L'hôte ne répond pas (vérifiez l'IP, le pare-feu ou l'alimentation).",
                "Tiempo de espera agotado. El host no responde (comprueba la IP, el firewall o el estado).");
        }

        if (msg.Contains("Host key could not be verified", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("Host key verification failed", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("Key exchange negotiation failed", StringComparison.OrdinalIgnoreCase) && msg.Contains("host key", StringComparison.OrdinalIgnoreCase))
        {
            return L(
                "Connection cancelled: the SSH host key could not be verified or was rejected.",
                "Połączenie anulowane: klucz hosta SSH nie mógł zostać zweryfikowany lub został odrzucony.",
                "Verbindung abgebrochen: Der SSH-Hostschlüssel konnte nicht überprüft werden oder wurde abgelehnt.",
                "Connexion annulée : la clé d'hôte SSH n'a pas pu être vérifiée ou a été refusée.",
                "Conexión cancelada: la clave del host SSH no se pudo verificar o fue rechazada.");
        }

        if (msg.Contains("Permission denied", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("authentication", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("private key", StringComparison.OrdinalIgnoreCase))
        {
            return L(
                "Authentication failed. Check your username, password, or SSH key.",
                "Błąd uwierzytelniania. Sprawdź nazwę użytkownika, hasło lub klucz SSH.",
                "Authentifizierung fehlgeschlagen. Benutzername, Passwort oder SSH-Schlüssel prüfen.",
                "Échec de l'authentification. Vérifiez le nom d'utilisateur, le mot de passe ou la clé SSH.",
                "Error de autenticación. Comprueba el usuario, la contraseña o la clave SSH.");
        }

        if (msg.Contains("Key exchange negotiation failed", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("No suitable authentication method", StringComparison.OrdinalIgnoreCase))
        {
            return L(
                "SSH key exchange failed. The server uses incompatible encryption algorithms.",
                "Błąd negocjacji kluczy SSH. Serwer używa niekompatybilnych algorytmów szyfrowania.",
                "SSH-Schlüsselaustausch fehlgeschlagen. Der Server verwendet inkompatible Verschlüsselungsalgorithmen.",
                "Échec de l'échange de clés SSH. Le serveur utilise des algorithmes de chiffrement incompatibles.",
                "Error en el intercambio de claves SSH. El servidor utiliza algoritmos de cifrado incompatibles.");
        }

        if (msg.Contains("Server response does not contain SSH protocol identification", StringComparison.OrdinalIgnoreCase))
        {
            return L(
                "The remote host did not respond with a valid SSH banner (wrong port or non-SSH service).",
                "Zdalny host nie odpowiedział poprawnym nagłówkiem SSH (błędny port lub inna usługa).",
                "Der Remote-Host hat kein gültiges SSH-Banner gesendet (falscher Port oder anderer Dienst).",
                "L'hôte distant n'a pas répondu avec une bannière SSH valide (mauvais port ou autre service).",
                "El host remoto no respondió con un banner SSH válido (puerto incorrecto u otro servicio).");
        }

        if (msg.Contains("Connection refused", StringComparison.OrdinalIgnoreCase))
        {
            return L(
                "Connection refused. The host is reachable, but the port is closed or the service is not running.",
                "Połączenie odrzucone. Host jest osiągalny, ale port jest zamknięty lub usługa nie działa.",
                "Verbindung abgelehnt. Der Host ist erreichbar, aber der Port ist geschlossen oder der Dienst läuft nicht.",
                "Connexion refusée. L'hôte est joignable, mais le port est fermé ou le service est arrêté.",
                "Conexión rechazada. El host responde, pero el puerto está cerrado o el servicio no se está ejecutando.");
        }

        if (msg.Contains("No such host", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("host not found", StringComparison.OrdinalIgnoreCase))
        {
            return L(
                "Host not found. Check the hostname or DNS settings.",
                "Nie znaleziono hosta. Sprawdź nazwę domenową lub ustawienia DNS.",
                "Host nicht gefunden. Hostnamen oder DNS-Einstellungen prüfen.",
                "Hôte introuvable. Vérifiez le nom d'hôte ou les paramètres DNS.",
                "Host no encontrado. Comprueba el nombre de host o la configuración DNS.");
        }

        if (msg.Contains("channel was closed", StringComparison.OrdinalIgnoreCase) ||
            msg.Equals("Session closed", StringComparison.OrdinalIgnoreCase) ||
            msg.Equals("Telnet connection closed.", StringComparison.OrdinalIgnoreCase))
        {
            return L("Session closed.", "Sesja zakończona.", "Sitzung beendet.", "Session fermée.", "Sesión cerrada.");
        }

        return msg;
    }

    private static SocketException? FindSocketException(Exception ex)
    {
        Exception? cur = ex;
        while (cur is not null)
        {
            if (cur is SocketException se) return se;
            cur = cur.InnerException;
        }
        return null;
    }

    private static string L(string en, string pl, string de, string fr, string es) =>
        L10n.CurrentLanguage switch
        {
            AppLanguage.Polish => pl,
            AppLanguage.German => de,
            AppLanguage.French => fr,
            AppLanguage.Spanish => es,
            _ => en
        };
}
