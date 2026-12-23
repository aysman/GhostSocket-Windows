using System;
using System.IO;
using GhostSocket.Core;
using Xunit;

namespace GhostSocket.Tests;

public class RdpCertificateStoreTests : IDisposable
{
    private readonly string _tempFile = Path.Combine(Path.GetTempPath(), $"rdp_certs_{Guid.NewGuid():N}.dat");

    [Fact]
    public void TofuFlow_TracksFirstSeenMatchedChangedAndHistory()
    {
        var store = new RdpCertificateStore(_tempFile);

        var first = store.CheckCertificate("srv01.local", 3389, "aa:bb:cc");
        Assert.Equal(RdpCertificateTrustStatus.FirstSeen, first.Status);

        store.TrustNew("srv01.local", 3389, "aa:bb:cc", "srv01", "CN=srv01", "Self");

        var matched = store.CheckCertificate("srv01.local", 3389, "AABBCC");
        Assert.Equal(RdpCertificateTrustStatus.Matched, matched.Status);

        var changed = store.CheckCertificate("srv01.local", 3389, "dd:ee:ff");
        Assert.Equal(RdpCertificateTrustStatus.Changed, changed.Status);
        Assert.Equal("AABBCC", changed.ExistingRecord!.FingerprintSha256);

        store.ReplaceTrusted("srv01.local", 3389, "dd:ee:ff", "srv01", "CN=srv01", "Self");

        var reloaded = new RdpCertificateStore(_tempFile);
        var afterReplace = reloaded.CheckCertificate("srv01.local", 3389, "DDEEFF");
        Assert.Equal(RdpCertificateTrustStatus.Matched, afterReplace.Status);
        Assert.Single(afterReplace.ExistingRecord!.History);
        Assert.Equal("AABBCC", afterReplace.ExistingRecord.History[0].FingerprintSha256);
    }

    [Fact]
    public void TrustedByCaAndRejectedStatesWork()
    {
        var store = new RdpCertificateStore(_tempFile);
        Assert.Equal(
            RdpCertificateTrustStatus.TrustedByCA,
            store.CheckCertificate("ca.local", 3389, "1122", trustedBySystemCa: true).Status);
        Assert.Equal(
            RdpCertificateTrustStatus.Rejected,
            store.CheckCertificate("noca.local", 3389, "1122", authRequiredWithoutCa: true).Status);
    }

    public void Dispose()
    {
        if (File.Exists(_tempFile)) File.Delete(_tempFile);
    }
}