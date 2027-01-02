using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace PdfPinata.Pdf.Security;

/// <summary>
/// The algorithms of ISO 32000-2 7.6.4 the standard security handler is built on at revision 6,
/// shared by what reads a document (<see cref="AESEncryptor"/>) and what writes one
/// (<see cref="PdfStandardSecurityHandler"/>).
/// </summary>
/// <remarks>
/// At this revision the file key is random and is derived from nothing: each password wraps a copy
/// of it. So either password can be replaced without the other being known, as long as the file key
/// is, but for one thing. The owner entries are hashed over the whole of <c>/U</c>, so a new user
/// password needs new owner entries too.
/// </remarks>
internal static class Aes256Algorithms
{
    /// <summary>The revision of the standard security handler these algorithms belong to.</summary>
    internal const int Revision = 6;

    private const int FileKeyLength = 32;
    private const int SaltLength = 8;

    /// <summary>
    /// Everything a new document, or one given a new user password, needs: a new file key, and the
    /// entries that let each password open it.
    /// </summary>
    /// <param name="userPassword">The bytes of the password, as <see cref="TryPrepare"/> makes them.</param>
    /// <param name="ownerPassword">The same of the owner password.</param>
    /// <param name="permissions">The <c>/P</c> entry.</param>
    /// <param name="encryptMetadata">What the document says in <c>/EncryptMetadata</c>.</param>
    public static StandardSecurityEntries NewEntries(byte[] userPassword, byte[] ownerPassword, int permissions,
        bool encryptMetadata)
    {
        var fileKey = RandomBytes(FileKeyLength);
        var (userEntry, userKeyEntry) = PasswordEntries(userPassword, [], fileKey);
        return WithOwnerPassword(
            new StandardSecurityEntries { Revision = Revision, FileKey = fileKey, U = userEntry, UE = userKeyEntry },
            ownerPassword, permissions, encryptMetadata);
    }

    /// <summary>
    /// <paramref name="entries"/> with another owner password: the same file key, and the same user
    /// password, which need not be known.
    /// </summary>
    public static StandardSecurityEntries WithOwnerPassword(StandardSecurityEntries entries, byte[] ownerPassword,
        int permissions, bool encryptMetadata)
    {
        // Algorithm 9. The first 48 bytes are the whole of /U; some writers pad the entry with zeros.
        var (ownerEntry, ownerKeyEntry) = PasswordEntries(ownerPassword, entries.U[..48], entries.FileKey);
        return WithPermissions(entries with { O = ownerEntry, OE = ownerKeyEntry }, permissions, encryptMetadata);
    }

    /// <summary>
    /// <paramref name="entries"/> with other permissions. No key depends on them from revision 5 on;
    /// <c>/Perms</c> is a copy of them under the file key.
    /// </summary>
    public static StandardSecurityEntries WithPermissions(StandardSecurityEntries entries, int permissions,
        bool encryptMetadata) =>
        entries with { Permissions = permissions, Perms = PermsEntry(permissions, encryptMetadata, entries.FileKey) };

    /// <summary>
    /// The bytes of a password to be written (7.6.4.3.3): prepared with SASLprep, as UTF-8, cut to 127
    /// bytes. Answers false where SASLprep refuses it, and where it leaves nothing of it, because an
    /// empty password opens the document for anybody.
    /// </summary>
    public static bool TryPrepare(string password, out byte[] bytes)
    {
        bytes = null;
        if (!SaslPrep.TryPrepare(password, stored: true, out var prepared) || prepared.Length == 0 && password.Length != 0)
            return false;
        bytes = PasswordBytes(prepared);
        return true;
    }

    /// <summary>
    /// What to try of a password a document is opened with: prepared as the standard has it, and then as
    /// it stands, for a document whose writer left SASLprep out.
    /// </summary>
    public static IEnumerable<byte[]> PasswordsToTry(string password)
    {
        var asGiven = PasswordBytes(password);
        if (SaslPrep.TryPrepare(password, stored: false, out var prepared))
        {
            var bytes = PasswordBytes(prepared);
            yield return bytes;
            if (bytes.AsSpan().SequenceEqual(asGiven))
                yield break;
        }
        yield return asGiven;
    }

    /// <summary>UTF-8, cut to the 127 bytes the algorithms read.</summary>
    private static byte[] PasswordBytes(string password)
    {
        var bytes = Encoding.UTF8.GetBytes(password);
        return bytes.Length > 127 ? bytes[..127] : bytes;
    }

    /// <summary>
    /// Algorithm 8, and Algorithm 9 when <paramref name="userEntry"/> is the <c>/U</c> entry rather
    /// than empty: the 48 bytes that validate a password, and the file key wrapped under it.
    /// </summary>
    private static (byte[] Entry, byte[] KeyEntry) PasswordEntries(byte[] password, byte[] userEntry, byte[] fileKey)
    {
        var validationSalt = RandomBytes(SaltLength);
        var keySalt = RandomBytes(SaltLength);

        using var aes = FileKeyCipher();
        #pragma warning disable S3329 // Algorithms 8 and 9 prescribe an IV of zeros, under a key that is used once.
        using var encryptor = aes.CreateEncryptor(Hash(password, keySalt, userEntry), new byte[16]);
        #pragma warning restore S3329
        return ([..Hash(password, validationSalt, userEntry), ..validationSalt, ..keySalt],
            encryptor.TransformFinalBlock(fileKey, 0, fileKey.Length));
    }

    /// <summary>The file key <c>/UE</c> or <c>/OE</c> holds, which Algorithm 2.A takes out of it.</summary>
    public static byte[] UnwrapFileKey(byte[] wrappingKey, byte[] wrapped)
    {
        using var aes = FileKeyCipher();
        using var decryptor = aes.CreateDecryptor(wrappingKey, new byte[16]);
        return decryptor.TransformFinalBlock(wrapped, 0, FileKeyLength);
    }

    /// <summary>
    /// AES-256 in CBC mode with no padding, which the file key is wrapped with.
    /// </summary>
    private static Aes FileKeyCipher()
    {
        var aes = AesProvider.Create(AesProvider.Aes256);
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.None;
        return aes;
    }

    /// <summary>Algorithm 10: the permissions, and whether metadata is encrypted, under the file key.</summary>
    private static byte[] PermsEntry(int permissions, bool encryptMetadata, byte[] fileKey)
    {
        byte[] plain =
        [
            (byte)permissions, (byte)(permissions >> 8), (byte)(permissions >> 16), (byte)(permissions >> 24),
            0xFF, 0xFF, 0xFF, 0xFF,
            (byte)(encryptMetadata ? 'T' : 'F'), (byte)'a', (byte)'d', (byte)'b',
            ..RandomBytes(4)
        ];

        using var aes = AesProvider.Create(AesProvider.Aes256);
        #pragma warning disable S5542 // ECB is prescribed by Algorithm 10, for this one block alone.
        aes.Mode = CipherMode.ECB;
        #pragma warning restore S5542
        aes.Padding = PaddingMode.None;
        aes.Key = fileKey;
        using var encryptor = aes.CreateEncryptor();
        return encryptor.TransformFinalBlock(plain, 0, plain.Length);
    }

    private static byte[] RandomBytes(int count)
    {
        var bytes = new byte[count];
        RandomNumberGenerator.Fill(bytes);
        return bytes;
    }

    /// <summary>
    /// Algorithm 2.B: the hash a password is validated with, and the file key wrapped under.
    /// </summary>
    /// <param name="password">The bytes of the password, 127 at most.</param>
    /// <param name="salt">The validation salt or the key salt, 8 bytes.</param>
    /// <param name="userEntry">The 48 bytes of <c>/U</c> for an owner password, and empty for a user password.</param>
    public static byte[] Hash(byte[] password, byte[] salt, byte[] userEntry)
    {
        var data = new byte[(128 + 64 + 48) * 64];
        var block = new byte[64];
        var blockSize = 32;
        var dataLen = 0;

        // AES-128 is a step of the password hash here, but the document it opens is AES-256.
        using (var aes128 = AesProvider.Create(AesProvider.Aes256))
        {
            aes128.BlockSize = 16 * 8;
            aes128.Mode = CipherMode.CBC;
            var iv = new byte[16];
            var aesKey = new byte[16];

            // Step 1.
            SHA256.HashData([..password, ..salt, ..userEntry]).CopyTo(block, 0);

            for (var i = 0; i < 64 || i < data[dataLen * 64 - 1] + 32; i++)
            {
                dataLen = RepeatPasswordAndBlock(data, password, block, blockSize, userEntry);
                EncryptRound(aes128, data, dataLen, block, iv, aesKey);
                blockSize = NextDataBlock(data, dataLen, block);
            }
        }
        return block[..32];
    }

    /// <summary>
    /// Step 2: repeats password and data block 64 times, and answers the length of one repetition.
    /// </summary>
    private static int RepeatPasswordAndBlock(byte[] data, byte[] password, byte[] block, int blockSize,
        byte[] userEntry)
    {
        Array.Copy(password, data, password.Length);
        Array.Copy(block, 0, data, password.Length, blockSize);
        Array.Copy(userEntry, 0, data, password.Length + blockSize, userEntry.Length);
        var dataLen = password.Length + blockSize + userEntry.Length;
        for (var j = 1; j < 64; j++)
            Array.Copy(data, 0, data, j * dataLen, dataLen);
        return dataLen;
    }

    /// <summary>
    /// Step 3: encrypts data using data block as key and iv.
    /// </summary>
    private static void EncryptRound(Aes aes128, byte[] data, int dataLen, byte[] block, byte[] iv, byte[] aesKey)
    {
        // Not encryption for secrecy: ISO 32000-2 Algorithm 2.B uses AES here as a step of
        // the password hash, and prescribes this IV. A random one would compute a hash no
        // other reader agrees with, and no revision 6 password would ever match.
        Array.Copy(block, 16, iv, 0, 16);
        Array.Copy(block, 0, aesKey, 0, 16);
        #pragma warning disable S3329 // The IV is prescribed by ISO 32000-2 Algorithm 2.B; see above.
        using var aesEnc = aes128.CreateEncryptor(aesKey, iv);
        aesEnc.TransformBlock(data, 0, dataLen * 64, data, 0);
    }

    /// <summary>
    /// Steps 4 and 5: determines the SHA-2 hash size for this round and calculates the data block
    /// for the next one, answering its size.
    /// </summary>
    private static int NextDataBlock(byte[] data, int dataLen, byte[] block)
    {
        var sum = 0;
        for (var j = 0; j < 16; j++)
            sum += data[j];

        var blockSize = 32 + sum % 3 * 16;
        // The sum is never negative, so the block size is always one of these three.
        using HashAlgorithm hashAlg = blockSize switch
        {
            32 => SHA256.Create(),
            48 => SHA384.Create(),
            _ => SHA512.Create()
        };
        hashAlg.ComputeHash(data, 0, dataLen * 64).CopyTo(block, 0);
        return blockSize;
    }
}
