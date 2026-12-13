using System;
using System.IO;
using System.Text;
using GhostSocket.Core;
using Xunit;

namespace GhostSocket.Tests;

public class GhostSocketCoreTests
{
    [Fact]
    public void MRNGCrypto_RoundTrip_MatchesMRemoteNG_AesGcm()
    {
        const string secret = "SuperTajneHaslo#2026!";
        const string master = "MasterPass123";
        const int iterations = 1000;

        string? encrypted = MRNGCrypto.Encrypt(secret, master, iterations);
        Assert.NotNull(encrypted);

        string? decrypted = MRNGCrypto.Decrypt(encrypted!, master, iterations);
        Assert.Equal(secret, decrypted);

        // Błędne hasło musi zwrócić null (weryfikacja tagu GCM)
        Assert.Null(MRNGCrypto.Decrypt(encrypted!, "ZleHaslo", iterations));
    }

    [Fact]
    public void ConfCons_SerializeAndParse_PreservesHierarchyAndInheritance()
    {
        var folder = MRNGNode.MakeContainer("DataCenter-WAW");
        folder.SetAttribute("Username", "admin_net");
        folder.SetAttribute("Domain", "CORP");

        var sw = MRNGNode.MakeConnection("Core-Switch-01", "SSH2", "10.10.0.1");
        sw.SetAttribute("InheritUsername", "true");
        sw.SetAttribute("InheritDomain", "true");
        folder.AddChild(sw);

        var doc = new ConfCons(
            kdfIterations: 1000,
            fullFileEncryption: false,
            @protected: MRNGCrypto.MakeProtected(MRNGCrypto.DefaultPassword, 1000)!,
            confVersion: "2.8",
            roots: [folder]);

        string? xml = ConfConsSerializer.Serialize(doc);
        Assert.NotNull(xml);

        var parsed = ConfConsParser.Parse(Encoding.UTF8.GetBytes(xml!));
        Assert.Single(parsed.Roots);
        var parsedSw = parsed.Roots[0].Children[0];
        Assert.Equal("Core-Switch-01", parsedSw.Name);
        Assert.Equal("10.10.0.1", parsedSw.Hostname);
        Assert.Equal("admin_net", parsedSw.Username);
        Assert.Equal("CORP", parsedSw.Domain);
    }

    [Fact]
    public void JumpChain_DetectsCycles_AndOrdersOutermostFirst()
    {
        var bastion1 = MRNGNode.MakeConnection("Bastion-EU", "SSH2", "bastion1.example.com");
        var bastion2 = MRNGNode.MakeConnection("Bastion-DC", "SSH2", "bastion2.example.com");
        var target = MRNGNode.MakeConnection("Internal-Router", "SSH2", "192.168.100.1");

        bastion2.SetAttribute(MRNGNode.JumpConnectionAttribute, bastion1.Id);
        target.SetAttribute(MRNGNode.JumpConnectionAttribute, bastion2.Id);

        var lookup = new System.Collections.Generic.Dictionary<string, MRNGNode>
        {
            [bastion1.Id] = bastion1,
            [bastion2.Id] = bastion2,
            [target.Id] = target
        };

        var chain = target.JumpChain(id => lookup.GetValueOrDefault(id));
        Assert.Equal(2, chain.Count);
        Assert.Equal("Bastion-EU", chain[0].Name);
        Assert.Equal("Bastion-DC", chain[1].Name);

        // Wprowadzenie cyklu bastion1 -> bastion2 nie może zawiesić pętli
        bastion1.SetAttribute(MRNGNode.JumpConnectionAttribute, bastion2.Id);
        var safeChain = target.JumpChain(id => lookup.GetValueOrDefault(id));
        Assert.Equal(2, safeChain.Count);
    }

    [Fact]
    public void VaultStore_DpapiAndMasterPassword_WorksEndToEnd()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "GhostSocketTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            var vault = new VaultStore(tempDir);
            var cred = new VaultCredential
            {
                Name = "Cisco ISE Admin",
                Username = "iseadmin",
                Domain = "LAB",
                Password = "P@ssw0rd!2026"
            };
            vault.Upsert(cred);
            Assert.Equal("iseadmin", vault.GetCredential(cred.Id)?.Username);

            vault.SetMasterPassword("VaultSecret#99");
            Assert.True(vault.HasMasterPassword);
            Assert.False(vault.IsLocked);

            vault.Lock();
            Assert.True(vault.IsLocked);
            Assert.Null(vault.GetCredential(cred.Id));

            Assert.Throws<UnauthorizedAccessException>(() => vault.Unlock("WrongPass"));

            vault.Unlock("VaultSecret#99");
            Assert.False(vault.IsLocked);
            Assert.Equal("P@ssw0rd!2026", vault.GetCredential(cred.Id)?.Password);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }
}
