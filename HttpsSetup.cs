using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

static class HttpsSetup
{
    public static string[] CurrentAddresses()
    {
        try
        {
            return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address)
            .Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
            .Select(a => a.ToString()).Distinct().ToArray();
        }
        catch (System.Net.NetworkInformation.NetworkInformationException)
        {
            Console.Error.WriteLine("Network adapter discovery unavailable. Using DNS names.");
            return [];
        }
    }
    public static string MachineName()
    {
        var configured = Environment.GetEnvironmentVariable("MOCKLAB_HOST")?.Trim().TrimEnd('.');
        if (!string.IsNullOrEmpty(configured))
        {
            if (Uri.CheckHostName(configured) != UriHostNameType.Dns) throw new ArgumentException("MOCKLAB_HOST must be a DNS name");
            return configured;
        }
        var name = Dns.GetHostName().TrimEnd('.');
        if (name.Contains('.')) return name;
        try
        {
            var domain = IPGlobalProperties.GetIPGlobalProperties().DomainName.Trim('.');
            if (domain.Length != 0 && domain != "(none)" && Uri.CheckHostName(name + "." + domain) == UriHostNameType.Dns) return name + "." + domain;
            var canonical = Dns.GetHostEntry(name).HostName;
            if (canonical.Contains('.')) return canonical.TrimEnd('.');
        }
        catch (Exception ex) when (ex is NetworkInformationException or System.Net.Sockets.SocketException or PlatformNotSupportedException) { }
        return name;
    }

    public static X509Certificate2 Load(string data, string[] names, string[] addresses, bool renew = false)
    {
        var custom = Environment.GetEnvironmentVariable("MOCKLAB_PFX");
        if (!string.IsNullOrWhiteSpace(custom))
        {
            var cert = X509CertificateLoader.LoadPkcs12FromFile(custom, Environment.GetEnvironmentVariable("MOCKLAB_PFX_PASSWORD"));
            if (!cert.HasPrivateKey) throw new InvalidOperationException("MOCKLAB_PFX must include the private key");
            foreach (var name in names.Where(n => n != "localhost"))
                if (!cert.MatchesHostname(name)) Console.Error.WriteLine($"Certificate does not cover {name}");
            return cert;
        }
        var dir = Path.Combine(data, "tls");
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(dir);
        else Directory.CreateDirectory(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var path = Path.Combine(dir, "mocklab.pfx");
        if (!renew && File.Exists(path))
        {
            var existing = X509CertificateLoader.LoadPkcs12FromFile(path, "");
            if (existing.NotAfter.ToUniversalTime() > DateTime.UtcNow.AddDays(7) && names.All(n => existing.MatchesHostname(n))) return existing;
            existing.Dispose();
        }
        using var key = RSA.Create(2048);
        var req = new CertificateRequest("CN=MockLab", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        foreach (var n in names) san.AddDnsName(n);
        foreach (var ip in addresses) san.AddIpAddress(IPAddress.Parse(ip));
        san.AddIpAddress(IPAddress.Loopback);
        san.AddIpAddress(IPAddress.IPv6Loopback);
        req.CertificateExtensions.Add(san.Build());
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, true));
        using var generated = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-10), DateTimeOffset.UtcNow.AddDays(365));
        var bytes = generated.Export(X509ContentType.Pfx, "");
        File.WriteAllBytes(path + ".new", bytes);
        File.Move(path + ".new", path, true);
        return X509CertificateLoader.LoadPkcs12(bytes, "");
    }
}
