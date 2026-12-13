using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace QuicIntercom.Shared;

/// <summary>
/// QUIC always uses TLS 1.3, so the server needs a certificate.
/// Instead of shipping a .pfx file with a password in the repository,
/// the server creates a fresh self-signed certificate at every start.
/// </summary>
public static class DevCertificate
{
    public static X509Certificate2 CreateSelfSigned(string hostName = "localhost")
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={hostName}", key, HashAlgorithmName.SHA256);

        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, // server authentication
            critical: false));

        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(hostName);
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());

        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddDays(30));

        // Windows (SChannel) cannot use an ephemeral key directly, so round-trip through PFX
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), password: null);
    }

    /// <summary>SHA-256 fingerprint, e.g. "3F:A2:…", for comparing on the client.</summary>
    public static string Fingerprint(X509Certificate certificate) =>
        Format(certificate.GetCertHashString(HashAlgorithmName.SHA256));

    public static bool FingerprintMatches(X509Certificate certificate, string expected) =>
        Normalize(certificate.GetCertHashString(HashAlgorithmName.SHA256)) == Normalize(expected);

    private static string Normalize(string value) =>
        value.Replace(":", "").Replace(" ", "").Replace("-", "").ToUpperInvariant();

    private static string Format(string hex) =>
        string.Join(':', Enumerable.Range(0, hex.Length / 2).Select(i => hex.Substring(i * 2, 2)));
}
