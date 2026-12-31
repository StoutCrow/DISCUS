using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace DiscusDesktop.Core.Flick;

public sealed record PairedPhone(string Device, string Name, string TokenHash);

/// <summary>What the PC keeps about flicking: its id, its certificate and the phones it has paired with. The certificate's
/// private key lives in the Windows key store (made non-exportable); the file holds only the certificate itself, so the
/// fingerprint stays the same after a restart, and a hash of each phone's token.</summary>
[SupportedOSPlatform("windows")]
public sealed class FlickStore
{
    private sealed record Contents(string Id, string Certificate, List<PairedPhone> Phones, int Port = 0);

    private readonly string _path;
    private readonly object _gate = new();
    private readonly List<PairedPhone> _phones;

    private int _port;

    public string Id { get; }
    public X509Certificate2 Certificate { get; }
    public string KeyName { get; }

    /// <summary>SHA-256 of the whole DER certificate: what a phone pins.</summary>
    public string Fingerprint => Base64Url(SHA256.HashData(Certificate.RawData));

    /// <summary>Loads the store in this folder, or makes a new one (new id and certificate, no phones).</summary>
    public FlickStore(string folder)
    {
        _path = Path.Combine(folder, "flick.json");
        // one key per settings folder, so a test never touches the real one
        KeyName = "DiscusDesktop.Flick." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(folder).ToUpperInvariant())))[..16];
        var saved = Read(_path);
        if (saved is not null && CngKey.Exists(KeyName))
        {
            using var key = CngKey.Open(KeyName);
            using var ecdsa = new ECDsaCng(key);
            using var bare = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(saved.Certificate));
            try
            {
                Certificate = bare.CopyWithPrivateKey(ecdsa);
                Id = saved.Id;
                _phones = saved.Phones;
                _port = saved.Port;
                return;
            }
            catch (ArgumentException)
            {
                // the key is not this certificate's: start again below, and phones pair again
            }
        }
        var options = new CngKeyCreationParameters { ExportPolicy = CngExportPolicies.None, KeyCreationOptions = CngKeyCreationOptions.OverwriteExistingKey };
        using (var key = CngKey.Create(CngAlgorithm.ECDsaP256, KeyName, options))
        {
            using var ecdsa = new ECDsaCng(key);
            var request = new CertificateRequest("CN=Discus Desktop", ecdsa, HashAlgorithmName.SHA256);
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
            Certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddYears(30));
        }
        Id = Guid.NewGuid().ToString();
        _phones = [];
        Save();
    }

    /// <summary>The port listened on last (0 before the first time), so a phone can find this PC again after a restart
    /// even where the network keeps discovery from working.</summary>
    public int Port
    {
        get
        {
            lock (_gate)
                return _port;
        }
        set
        {
            lock (_gate)
            {
                if (_port == value)
                    return;
                _port = value;
                Save();
            }
        }
    }

    public IReadOnlyList<PairedPhone> Phones
    {
        get
        {
            lock (_gate)
                return [.. _phones];
        }
    }

    public void Pair(string device, string name, string token)
    {
        lock (_gate)
        {
            _phones.RemoveAll(p => p.Device == device); // one token per phone
            _phones.Add(new PairedPhone(device, name, Hash(token)));
            Save();
        }
    }

    public void Unpair(string device)
    {
        lock (_gate)
        {
            if (_phones.RemoveAll(p => p.Device == device) > 0)
                Save();
        }
    }

    /// <summary>The phone, when the token is the one it was given; compared in constant time.</summary>
    public PairedPhone? Check(string device, string token)
    {
        lock (_gate)
            return _phones.Find(p => p.Device == device) is { } phone
                && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(phone.TokenHash), Encoding.ASCII.GetBytes(Hash(token)))
                ? phone : null;
    }

    /// <summary>Removes the private key from Windows (tests clean up after themselves).</summary>
    public static void DeleteKey(string name)
    {
        if (CngKey.Exists(name))
        {
            using var key = CngKey.Open(name);
            key.Delete();
        }
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static Contents? Read(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<Contents>(File.ReadAllText(path)) is { Id.Length: > 0, Certificate.Length: > 0, Phones: not null } c ? c : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + ".new";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new Contents(Id, Convert.ToBase64String(Certificate.RawData), _phones, _port)));
        File.Move(temporary, _path, true);
    }
}
