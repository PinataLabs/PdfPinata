using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using PdfPinata.Internal;

namespace PdfPinata.Pdf.Security;

internal class AESEncryptor : RC4Encryptor
{
    public override void InitEncryptionKey(string password)
    {
        if (rValue is not (5 or 6))
        {
            base.InitEncryptionKey(password);
            return;
        }

        foreach (var bytes in Aes256Algorithms.PasswordsToTry(password))
        {
            if (rValue == 5)
                InitVersion5(bytes);
            else
                // http://esec-lab.sogeti.com/post/The-undocumented-password-validation-algorithm-of-Adobe-Reader-X
                InitVersion6(bytes);
            if (!PasswordValid)
                continue;
            PasswordBytes = bytes;
            return;
        }
    }

    /// <summary>
    /// Pdf Reference 1.7 Extension Level 3, Chapter 3.5.2, Algorithm 3.2a
    /// </summary>
    /// <param name="pwdBytes">The bytes of the password, 127 at most.</param>
    private void InitVersion5(byte[] pwdBytes)
    {
        // split O and U into their components
        var oHash = new byte[32];
        var oValidation = new byte[8];
        var oSalt = new byte[8];
        var uHash = new byte[32];
        var uValidation = new byte[8];
        var uSalt = new byte[8];

        Array.Copy(ownerValue, oHash, 32);
        Array.Copy(ownerValue, 32, oValidation, 0, 8);
        Array.Copy(ownerValue, 40, oSalt, 0, 8);
        Array.Copy(userValue, uHash, 32);
        Array.Copy(userValue, 32, uValidation, 0, 8);
        Array.Copy(userValue, 40, uSalt, 0, 8);

        computedOwnerValue = new byte[32];
        computedUserValue = new byte[32];

        var oKeyBytes = new byte[pwdBytes.Length + 8 + 48];
        Array.Copy(pwdBytes, oKeyBytes, pwdBytes.Length);
        Array.Copy(oValidation, 0, oKeyBytes, pwdBytes.Length, 8);
        Array.Copy(userValue, 0, oKeyBytes, pwdBytes.Length + 8, 48);

        HaveOwnerPermission = PasswordMatchR5(oKeyBytes, ownerValue);
        if (HaveOwnerPermission)
        {
            PasswordValid = true;
            Array.Copy(ownerValue, computedOwnerValue, 32);
            CreateEncryptionKeyR5(oeValue, pwdBytes, oSalt, userValue);
        }
        else
        {
            oKeyBytes = new byte[pwdBytes.Length + 8];
            Array.Copy(pwdBytes, oKeyBytes, pwdBytes.Length);
            Array.Copy(uValidation, 0, oKeyBytes, pwdBytes.Length, 8);

            // if the result matches the first 32 bytes of userValue, we have the user password
            PasswordValid = PasswordMatchR5(oKeyBytes, userValue);
            if (PasswordValid)
            {
                Array.Copy(userValue, computedUserValue, 32);
                CreateEncryptionKeyR5(ueValue, pwdBytes, uSalt, null);
            }
        }
    }

    private void CreateEncryptionKeyR5(byte[] encryptedValue, byte[] password, byte[] salt, byte[] uservalue)
    {
        using var aes256Cbc = AesProvider.Create(AesProvider.Aes256);
        aes256Cbc.KeySize = 256;
        aes256Cbc.Mode = CipherMode.CBC;
        aes256Cbc.Padding = PaddingMode.None;
        var bufLen = password.Length + salt.Length + (uservalue != null ? 48 : 0);
        var buf = new byte[bufLen];
        Array.Copy(password, buf, password.Length);
        Array.Copy(salt, 0, buf, password.Length, salt.Length);
        if (uservalue != null)
            Array.Copy(uservalue, 0, buf, password.Length + salt.Length, 48);
        var shaKey = SHA256.HashData(buf);
        using (var decryptor = aes256Cbc.CreateDecryptor(shaKey, new byte[16]))
        {
            using (var ms = new MemoryStream(encryptedValue))
            {
                using (var cs = new CryptoStream(ms, decryptor, CryptoStreamMode.Read))
                {
                    encryptionKey = new byte[32];
                    StreamHelper.ReadUpTo(cs, encryptionKey, 0, 32);
                }
            }
        }
    }

    private void InitVersion6(byte[] pwdBytes)
    {
        // The owner password is hashed with the whole of /U as well.
        byte[] userEntry = [..userValue.Take(48)];

        byte[] wrapped;
        byte[] wrappingKey;
        if (CompareArrays(Aes256Algorithms.Hash(pwdBytes, ownerValue[32..40], userEntry), ownerValue, 32))
        {
            wrapped = oeValue;
            wrappingKey = Aes256Algorithms.Hash(pwdBytes, ownerValue[40..48], userEntry);
            PasswordValid = true;
            HaveOwnerPermission = true;
        }
        else if (CompareArrays(Aes256Algorithms.Hash(pwdBytes, userValue[32..40], []), userValue, 32))
        {
            wrapped = ueValue;
            wrappingKey = Aes256Algorithms.Hash(pwdBytes, userValue[40..48], []);
            PasswordValid = true;
        }
        else
            return;

        encryptionKey = Aes256Algorithms.UnwrapFileKey(wrappingKey, wrapped);
    }

    private static bool PasswordMatchR5(byte[] key, byte[] comparand)
    {
        var hash = SHA256.HashData(key);
        for (var i = 0; i < 32; i++)
        {
            if (hash[i] != comparand[i])
                return false;
        }
        return true;
    }

    /// <summary>
    /// Makes the key the object <paramref name="id"/> is decrypted with: the file key itself from
    /// revision 5 on, and before that Algorithm 1 with the AES salt.
    /// </summary>
    public override void CreateHashKey(PdfObjectID id)
    {
        if (rValue >= 5)
        {
            if (key == null || key.Length != encryptionKey.Length)
                key = new byte[encryptionKey.Length];
            Array.Copy(encryptionKey, key, encryptionKey.Length);
            return;
        }
        key = StandardSecurityAlgorithms.ObjectKey(md5, encryptionKey, id, aes: true, out keySize);
    }

    /// <summary>
    /// Decrypts a block of data
    /// </summary>
    /// <param name="bytes">Bytes to decrypt</param>
    /// <returns></returns>
    public override byte[] Encrypt(byte[] bytes)
    {
        // first 16 bytes should be an initialization vector for the encryption
        if (bytes.Length <= 16)
            return bytes;

        var iv = new byte[16];
        Array.Copy(bytes, iv, 16);
        // Pdf Reference 1.7, Section 7.6.2 :
        // "Strings and streams encrypted with AES shall use a padding scheme that is described in Internet RFC 2898, PKCS #5"
        var output = new byte[bytes.Length - 16];
        int dataLength;
        using (var aes = AesProvider.Create(rValue >= 5 ? AesProvider.Aes256 : AesProvider.Aes128))
        {
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            var decryptor = aes.CreateDecryptor(key, iv);
            try
            {
                var offset = decryptor.TransformBlock(bytes, 16, bytes.Length - 16, output, 0);
                var suffix = decryptor.TransformFinalBlock(bytes, 0, 0);
                Array.Copy(suffix, 0, output, offset, suffix.Length);
                dataLength = offset + suffix.Length;
            }
            catch (Exception ex) when (!Unrecoverable.Is(ex))
            {
                // Return the bytes unmodified: documents turn up that are only partly encrypted -
                // everything encrypted except the object streams - and the plaintext run through
                // the decryptor is what fails here. Treating that as "already decrypted" is what
                // lets those documents be read at all.
                return bytes;
            }
        }
        return [..output.Take(dataLength)];
    }

    /// <summary>
    /// Encrypts a block of data: AES in CBC mode with PKCS #5 padding, behind a random
    /// initialization vector of 16 bytes (ISO 32000-1 7.6.2).
    /// </summary>
    public override byte[] EncryptForWriting(byte[] bytes)
    {
        var iv = new byte[16];
        using (var random = RandomNumberGenerator.Create())
            random.GetBytes(iv);

        using var aes = AesProvider.Create(rValue >= 5 ? AesProvider.Aes256 : AesProvider.Aes128);
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using var encryptor = aes.CreateEncryptor(key, iv);
        var cipher = encryptor.TransformFinalBlock(bytes, 0, bytes.Length);
        return [..iv, ..cipher];
    }
}
