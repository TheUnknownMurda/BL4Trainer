using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;

namespace BL4Trainer.Core;

public sealed class SaveFormatException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Format des .sav de Borderlands 4 (Steam) :
/// AES-256-ECB( PKCS7( zlib(yaml) + longueur(yaml) en uint32 LE ) ),
/// la clé étant une clé de base dont les 8 premiers octets sont XOR avec le Steam ID 64 bits (little-endian).
/// </summary>
public static class SaveCrypto
{
    static readonly byte[] BaseKey =
    [
        0x35, 0xEC, 0x33, 0x77, 0xF3, 0x5D, 0xB0, 0xEA,
        0xBE, 0x6B, 0x83, 0x11, 0x54, 0x03, 0xEB, 0xFB,
        0x27, 0x25, 0x64, 0x2E, 0xD5, 0x49, 0x06, 0x29,
        0x05, 0x78, 0xBD, 0x60, 0xBA, 0x4A, 0xA7, 0x87,
    ];

    public static byte[] DeriveSteamKey(ulong steamId)
    {
        var key = (byte[])BaseKey.Clone();
        Span<byte> id = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(id, steamId);
        for (int i = 0; i < 8; i++) key[i] ^= id[i];
        return key;
    }

    public static byte[] Decrypt(byte[] data, ulong steamId)
    {
        if (data.Length == 0 || data.Length % 16 != 0)
            throw new SaveFormatException($"Taille invalide ({data.Length} octets) : ce n'est pas une sauvegarde BL4 chiffrée.");

        byte[] plain;
        using (var aes = Aes.Create())
        {
            aes.Key = DeriveSteamKey(steamId);
            plain = aes.DecryptEcb(data, PaddingMode.None);
        }

        int pad = plain[^1];
        bool padOk = pad is >= 1 and <= 16;
        for (int i = plain.Length - pad; padOk && i < plain.Length; i++) padOk = plain[i] == pad;
        if (!padOk || plain.Length - pad < 10 || plain[0] != 0x78)
            throw new SaveFormatException("Déchiffrement impossible : ce fichier n'appartient pas à ce compte Steam, ou il est corrompu.");

        var body = plain.AsSpan(0, plain.Length - pad);
        uint expectedLength = BinaryPrimitives.ReadUInt32LittleEndian(body[^4..]);
        // Les 4 octets avant la longueur sont la fin du flux zlib : son adler32, en big-endian.
        uint expectedAdler = BinaryPrimitives.ReadUInt32BigEndian(body[^8..^4]);

        byte[] yaml;
        try { yaml = Inflate(body[..^4]); }
        catch (InvalidDataException ex) { throw new SaveFormatException("Données compressées corrompues.", ex); }

        if (yaml.Length != expectedLength || Adler32(yaml) != expectedAdler)
            throw new SaveFormatException("Contrôle d'intégrité échoué (adler32/longueur) : fichier corrompu.");
        return yaml;
    }

    public static byte[] Encrypt(byte[] yaml, ulong steamId)
    {
        var z = Deflate(yaml);
        var body = new byte[z.Length + 4];
        z.CopyTo(body, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(z.Length), (uint)yaml.Length);

        using var aes = Aes.Create();
        aes.Key = DeriveSteamKey(steamId);
        return aes.EncryptEcb(body, PaddingMode.PKCS7);
    }

    public static uint Adler32(ReadOnlySpan<byte> data)
    {
        const uint Mod = 65521;
        uint a = 1, b = 0;
        int i = 0;
        while (i < data.Length)
        {
            int end = i + Math.Min(5552, data.Length - i);
            for (; i < end; i++) { a += data[i]; b += a; }
            a %= Mod;
            b %= Mod;
        }
        return (b << 16) | a;
    }

    static byte[] Inflate(ReadOnlySpan<byte> zlib)
    {
        using var input = new MemoryStream(zlib.ToArray());
        using var zs = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        zs.CopyTo(output);
        return output.ToArray();
    }

    static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        // Optimal = niveau zlib par défaut (en-tête 78 9C), comme les fichiers écrits par le jeu.
        using (var zs = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
            zs.Write(data);
        return output.ToArray();
    }
}
