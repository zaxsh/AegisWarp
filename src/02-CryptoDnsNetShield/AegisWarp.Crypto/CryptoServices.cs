using System.Security.Cryptography;
using AegisWarp.Crypto.Contracts;
using Autofac;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;

namespace AegisWarp.Crypto;

public sealed class ZeroizingBuffer : IDisposable
{
    private readonly byte[] _buffer;

    public ZeroizingBuffer(int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        _buffer = new byte[length];
    }

    public Span<byte> Span => _buffer;
    public byte[] UnsafeRaw => _buffer;

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(_buffer);
    }
}

public sealed class X25519KeyGenerator : IKeyPairGenerator
{
    public X25519KeyPair GenerateX25519()
    {
        var generator = new X25519KeyPairGenerator();
        generator.Init(new X25519KeyGenerationParameters(new SecureRandom()));
        var pair = generator.GenerateKeyPair();

        var privateKey = ((X25519PrivateKeyParameters)pair.Private).GetEncoded();
        var publicKey = ((X25519PublicKeyParameters)pair.Public).GetEncoded();
        return new X25519KeyPair(privateKey, publicKey);
    }
}

public sealed class CryptoModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<X25519KeyGenerator>().As<IKeyPairGenerator>().SingleInstance();
    }
}
