using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Lunapack.Cli.Sources.Oci;

namespace Lunapack.Cli.UnitTests.Sources.Oci;

public sealed class OciDistributionRegistryClientTlsTests
{
    [Test]
    public async Task DefaultTrust_WhenNoCustomTestCaIsProvided_UsesPlatformValidation()
    {
        using var handler = OciDistributionRegistryClient.CreateDefaultHandler(
            allowAutoRedirect: true,
            customTestCaPath: null
        );

        await Assert.That(handler.SslOptions.RemoteCertificateValidationCallback).IsNull();
        await Assert.That(handler.SslOptions.CertificateChainPolicy).IsNull();
        await Assert.That(handler.UseProxy).IsTrue();
    }

    [Test]
    public async Task CustomTestCa_WhenServerIsIssuedByRoot_AcceptsCertificate()
    {
        using var root = CreateRootCertificate();
        using var leaf = CreateServerCertificate(root);
        var caPath = WriteCertificate(root);
        try
        {
            using var handler = OciDistributionRegistryClient.CreateDefaultHandler(
                allowAutoRedirect: true,
                customTestCaPath: caPath
            );
            var policy = handler.SslOptions.CertificateChainPolicy!;

            await Assert.That(handler.SslOptions.RemoteCertificateValidationCallback).IsNull();
            await Assert.That(handler.UseProxy).IsFalse();
            await Assert.That(BuildWithPolicy(leaf, policy)).IsTrue();
        }
        finally
        {
            File.Delete(caPath);
        }
    }

    [Test]
    public async Task CustomTestCa_UsesNativeChainAndNameValidation()
    {
        using var root = CreateRootCertificate();
        var caPath = WriteCertificate(root);
        try
        {
            using var handler = OciDistributionRegistryClient.CreateDefaultHandler(
                allowAutoRedirect: true,
                customTestCaPath: caPath
            );
            var policy = handler.SslOptions.CertificateChainPolicy!;

            await Assert.That(handler.SslOptions.RemoteCertificateValidationCallback).IsNull();
            await Assert.That(policy.TrustMode).IsEqualTo(X509ChainTrustMode.CustomRootTrust);
            await Assert.That(policy.CustomTrustStore).Contains(root);
            await Assert.That(policy.VerificationFlags).IsEqualTo(X509VerificationFlags.NoFlag);
            await Assert.That(policy.RevocationMode).IsEqualTo(X509RevocationMode.NoCheck);
            await Assert.That(policy.DisableCertificateDownloads).IsTrue();
        }
        finally
        {
            File.Delete(caPath);
        }
    }

    [Test]
    public async Task CustomTestCa_WhenServerUsesAnotherRoot_RejectsCertificate()
    {
        using var trustedRoot = CreateRootCertificate("trusted.test");
        using var untrustedRoot = CreateRootCertificate("untrusted.test");
        using var leaf = CreateServerCertificate(untrustedRoot);
        var caPath = WriteCertificate(trustedRoot);
        try
        {
            using var handler = OciDistributionRegistryClient.CreateDefaultHandler(
                allowAutoRedirect: true,
                customTestCaPath: caPath
            );

            await Assert
                .That(BuildWithPolicy(leaf, handler.SslOptions.CertificateChainPolicy!))
                .IsFalse();
        }
        finally
        {
            File.Delete(caPath);
        }
    }

    private static bool BuildWithPolicy(X509Certificate2 leaf, X509ChainPolicy policy)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = policy.TrustMode;
        chain.ChainPolicy.CustomTrustStore.AddRange(policy.CustomTrustStore);
        chain.ChainPolicy.RevocationMode = policy.RevocationMode;
        chain.ChainPolicy.RevocationFlag = policy.RevocationFlag;
        chain.ChainPolicy.DisableCertificateDownloads = policy.DisableCertificateDownloads;
        chain.ChainPolicy.VerificationFlags = policy.VerificationFlags;
        return chain.Build(leaf);
    }

    private static X509Certificate2 CreateRootCertificate(string name = "fixture.test")
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={name} root",
            key,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1
        );
        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(
                certificateAuthority: true,
                hasPathLengthConstraint: false,
                pathLengthConstraint: 0,
                critical: true
            )
        );
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(
                X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign,
                critical: true
            )
        );
        request.CertificateExtensions.Add(
            new X509SubjectKeyIdentifierExtension(request.PublicKey, false)
        );
        return request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddDays(2)
        );
    }

    private static X509Certificate2 CreateServerCertificate(X509Certificate2 root)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=localhost",
            key,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1
        );
        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(
                certificateAuthority: false,
                hasPathLengthConstraint: false,
                pathLengthConstraint: 0,
                critical: true
            )
        );
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(
                X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
                critical: true
            )
        );
        request.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension(
                new OidCollection { new("1.3.6.1.5.5.7.3.1") },
                critical: true
            )
        );
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        request.CertificateExtensions.Add(names.Build());
        return request.Create(
            root,
            DateTimeOffset.UtcNow.AddHours(-1),
            DateTimeOffset.UtcNow.AddDays(1),
            RandomNumberGenerator.GetBytes(16)
        );
    }

    private static string WriteCertificate(X509Certificate2 certificate)
    {
        var path = Path.Combine(Path.GetTempPath(), $"lunapack-oci-ca-{Guid.NewGuid():N}.pem");
        File.WriteAllText(path, certificate.ExportCertificatePem());
        return path;
    }
}
