using System.Security.Cryptography;
using CryBits.Client.Login;

namespace CryBits.Client.Tests.Login;

public sealed class LoginTrustStoreTests
{
    [Fact]
    public void Endpoint_keys_are_canonical_and_never_share_across_ports_or_aliases()
    {
        Assert.Equal("example.org:7778", LoginTrustStore.CanonicalEndpointKey(" Example.ORG. ", 7778));
        Assert.NotEqual(
            LoginTrustStore.CanonicalEndpointKey("example.org", 7778),
            LoginTrustStore.CanonicalEndpointKey("example.org", 7779)
        );
        Assert.Equal("[2001:db8::1]:7778", LoginTrustStore.CanonicalEndpointKey("2001:DB8::1", 7778));
        Assert.Equal("[2001:db8::1]:7778", LoginTrustStore.CanonicalEndpointKey("[2001:db8::1]", 7778));
    }

    [Fact]
    public void Store_persists_owner_only_records_atomically_and_reloads_them()
    {
        var directory = Directory.CreateTempSubdirectory("crybits-trust-");
        try
        {
            var path = Path.Combine(directory.FullName, "store", "trust.txt");
            var store = new LoginTrustStore(path);
            var key = LoginTrustStore.CanonicalEndpointKey("game.example.org", 7778);
            store.Store(key, new LoginTrustRecord(LoginTrustMode.Pinned, new string('a', 64)));

            Assert.True(File.Exists(path));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp-*"));
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                    File.GetUnixFileMode(Path.GetDirectoryName(path)!)
                );
            }

            var reloaded = new LoginTrustStore(path);
            Assert.True(reloaded.TryGet(key, out var record));
            Assert.Equal(LoginTrustMode.Pinned, record.Mode);
            Assert.Equal(new string('a', 64), record.Pin);
            Assert.False(reloaded.TryGet(LoginTrustStore.CanonicalEndpointKey("game.example.org", 7779), out _));

            reloaded.Store(
                LoginTrustStore.CanonicalEndpointKey("ca.example.org", 7778),
                new LoginTrustRecord(LoginTrustMode.Ca, null)
            );
            reloaded.Remove(key);
            var third = new LoginTrustStore(path);
            Assert.False(third.TryGet(key, out _));
            Assert.True(third.TryGet(LoginTrustStore.CanonicalEndpointKey("ca.example.org", 7778), out var ca));
            Assert.Equal(LoginTrustMode.Ca, ca.Mode);
            Assert.Null(ca.Pin);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Malformed_or_tampered_store_fails_closed()
    {
        var directory = Directory.CreateTempSubdirectory("crybits-trust-bad-");
        try
        {
            var path = Path.Combine(directory.FullName, "trust.txt");
            File.WriteAllText(path, "example.org:7778 Pinned not-a-64-hex-pin\n");
            Assert.Throws<InvalidOperationException>(() => new LoginTrustStore(path));
            File.WriteAllText(path, "garbage\n");
            Assert.Throws<InvalidOperationException>(() => new LoginTrustStore(path));
            File.WriteAllText(path, "example.org:7778 Other abc\n");
            Assert.Throws<InvalidOperationException>(() => new LoginTrustStore(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Records_validate_their_mode_and_pin_shape()
    {
        var store = new LoginTrustStore();
        var key = LoginTrustStore.CanonicalEndpointKey("example.org", 7778);

        Assert.Throws<InvalidOperationException>(() =>
            store.Store(key, new LoginTrustRecord(LoginTrustMode.Ca, new string('a', 64)))
        );
        Assert.Throws<InvalidOperationException>(() =>
            store.Store(key, new LoginTrustRecord(LoginTrustMode.Pinned, null))
        );
        Assert.Throws<InvalidOperationException>(() =>
            store.Store(key, new LoginTrustRecord(LoginTrustMode.Pinned, new string('A', 64)))
        );
        Assert.False(LoginTrustStore.IsValidPin(new string('a', 63)));
        Assert.False(LoginTrustStore.IsValidPin(new string('a', 65)));
    }

    [Fact]
    public void Entered_fingerprints_accept_grouping_and_case_but_match_all_64_digits()
    {
        var der = "leaf-der-bytes"u8.ToArray();
        var fingerprint = Convert.ToHexString(SHA256.HashData(der)).ToLowerInvariant();

        Assert.Equal(fingerprint, LoginTrustStore.NormalizeEnteredPin(fingerprint.ToUpperInvariant()));
        Assert.Equal(fingerprint, LoginTrustStore.NormalizeEnteredPin(LoginCertificateGrouped(fingerprint)));
        Assert.Null(LoginTrustStore.NormalizeEnteredPin(new string('g', 64)));
        Assert.Null(LoginTrustStore.NormalizeEnteredPin(fingerprint[..63]));

        Assert.True(LoginTrustStore.FingerprintMatches(der, fingerprint));
        Assert.False(LoginTrustStore.FingerprintMatches(der, new string('0', 64)));
        Assert.False(LoginTrustStore.FingerprintMatches(der, fingerprint.ToUpperInvariant()));
        Assert.False(LoginTrustStore.FingerprintMatches(der, null));
    }

    private static string LoginCertificateGrouped(string fingerprint) =>
        string.Join(
            ':',
            Enumerable.Range(0, fingerprint.Length / 4).Select(index => fingerprint.Substring(index * 4, 4))
        );
}
