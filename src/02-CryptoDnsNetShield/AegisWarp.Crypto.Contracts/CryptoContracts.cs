namespace AegisWarp.Crypto.Contracts;

public sealed record X25519KeyPair(byte[] PrivateKey, byte[] PublicKey)
{
    public string PublicKeyBase64 => Convert.ToBase64String(PublicKey);
    public string PrivateKeyBase64 => Convert.ToBase64String(PrivateKey);
}

public interface IKeyPairGenerator
{
    X25519KeyPair GenerateX25519();
}

public interface IProtectedKeyStore
{
    Task<X25519KeyPair> GetOrCreateEphemeralKeyPairAsync(string keyId, CancellationToken ct = default);
    Task DeleteKeyPairAsync(string keyId, CancellationToken ct = default);
}
