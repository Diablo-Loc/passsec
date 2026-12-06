using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Xml;

namespace PassSec
{
    public class VaultAuthException : Exception
    {
        public VaultAuthException(string message) : base(message) { }
    }

    public class VaultCorruptException : Exception
    {
        public VaultCorruptException(string message) : base(message) { }
    }

    public class VaultLockedFilesException : Exception
    {
        public List<string> LockedFiles { get; private set; }
        public VaultLockedFilesException(List<string> files)
            : base("Một số file đang mở trong phần mềm khác.")
        {
            LockedFiles = files;
        }
    }

    public class VaultEmptyDirLockedException : Exception
    {
        public VaultEmptyDirLockedException()
            : base("Kho đã được mã hóa an toàn và xóa sạch mọi tệp tin, nhưng thư mục rỗng KhoMatKhau đang được Explorer/ứng dụng khác mở.")
        {
        }
    }

    public struct VaultMetadata
    {
        public long FileSizeBytes;
        public DateTime LastModifiedLocal;
        public int Iterations;
        public bool HasRecoveryKey;
        public string PasswordHint;
    }

    public sealed class RamEntryHeader
    {
        public string ZipFullName;
        public string RelativePath;
        public string FileName;
        public string Extension;
        public long SizeBytes;
        public DateTime LastModified;
        public string CachedSearchText;
    }

    public sealed class RamVaultSession : IDisposable
    {
        private readonly object _syncLock = new object();
        private Stream _cipherStream;
        private ZipArchive _zip;
        public List<RamEntryHeader> Entries { get; private set; }

        internal RamVaultSession(Stream seekableDecryptedStream)
        {
            _cipherStream = seekableDecryptedStream;
            _zip = new ZipArchive(_cipherStream, ZipArchiveMode.Read, true, Encoding.UTF8);
            Entries = new List<RamEntryHeader>();

            foreach (ZipArchiveEntry e in _zip.Entries)
            {
                bool isDir = e.FullName.EndsWith("/", StringComparison.Ordinal) ||
                             e.FullName.EndsWith("\\", StringComparison.Ordinal);
                if (isDir && string.IsNullOrEmpty(e.Name))
                    continue;

                Entries.Add(new RamEntryHeader
                {
                    ZipFullName = e.FullName,
                    RelativePath = e.FullName.Replace('/', '\\'),
                    FileName = e.Name,
                    Extension = (Path.GetExtension(e.Name) ?? "").ToLowerInvariant(),
                    SizeBytes = e.Length,
                    LastModified = e.LastWriteTime.LocalDateTime
                });
            }

            Entries.Sort((a, b) => string.Compare(a.RelativePath, b.RelativePath, StringComparison.OrdinalIgnoreCase));
        }

        public byte[] ReadEntryBytes(string zipFullName, long maxBytes = 16 * 1024 * 1024)
        {
            lock (_syncLock)
            {
                if (_zip == null) return new byte[0];
                ZipArchiveEntry entry = _zip.GetEntry(zipFullName);
                if (entry == null || entry.Length > maxBytes) return new byte[0];
                using (var outMs = new MemoryStream((int)Math.Max(0, entry.Length)))
                using (var s = entry.Open())
                {
                    s.CopyTo(outMs);
                    byte[] result = outMs.ToArray();
                    byte[] internalBuf = outMs.GetBuffer();
                    Array.Clear(internalBuf, 0, internalBuf.Length);
                    return result;
                }
            }
        }

        public void Dispose()
        {
            lock (_syncLock)
            {
                if (_zip != null)
                {
                    try { _zip.Dispose(); } catch { }
                    _zip = null;
                }
                if (_cipherStream != null)
                {
                    try { _cipherStream.Dispose(); } catch { }
                    _cipherStream = null;
                }
            }
        }
    }

    /// <summary>
    /// Pins sensitive key bytes in physical RAM (VirtualLock) so Windows never swaps them to pagefile.sys,
    /// and zeroes them deterministically on Dispose.
    /// </summary>
    public sealed class PinnedSecret : IDisposable
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualLock(IntPtr lpAddress, UIntPtr dwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualUnlock(IntPtr lpAddress, UIntPtr dwSize);

        public byte[] Bytes { get; private set; }
        private GCHandle _handle;
        private bool _virtualLocked;
        private bool _disposed;

        public PinnedSecret(int length)
        {
            Bytes = new byte[length];
            PinAndLock();
        }

        public PinnedSecret(byte[] sourceCopyAndClear)
        {
            if (sourceCopyAndClear == null)
            {
                Bytes = new byte[0];
                return;
            }
            Bytes = new byte[sourceCopyAndClear.Length];
            PinAndLock();
            Buffer.BlockCopy(sourceCopyAndClear, 0, Bytes, 0, sourceCopyAndClear.Length);
            Array.Clear(sourceCopyAndClear, 0, sourceCopyAndClear.Length);
        }

        private void PinAndLock()
        {
            if (Bytes == null || Bytes.Length == 0) return;
            try
            {
                _handle = GCHandle.Alloc(Bytes, GCHandleType.Pinned);
                IntPtr addr = _handle.AddrOfPinnedObject();
                _virtualLocked = VirtualLock(addr, new UIntPtr((uint)Bytes.Length));
            }
            catch { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (Bytes != null && Bytes.Length > 0)
            {
                Array.Clear(Bytes, 0, Bytes.Length);
                if (_handle.IsAllocated)
                {
                    if (_virtualLocked)
                    {
                        try { VirtualUnlock(_handle.AddrOfPinnedObject(), new UIntPtr((uint)Bytes.Length)); } catch { }
                    }
                    _handle.Free();
                }
            }
        }
    }

    public sealed class RecoveryMaterial
    {
        public bool HasRecovery;
        public int Iterations;
        public byte[] RecSalt;        // 32 bytes
        public byte[] RecoveryKek;    // 32 bytes
        public byte[] RecoveryMacKey; // 32 bytes

        public byte[] Serialize()
        {
            byte[] buf = new byte[1 + 4 + 32 + 32 + 32];
            buf[0] = HasRecovery ? (byte)1 : (byte)0;
            byte[] iterBytes = BitConverter.GetBytes(Iterations);
            Buffer.BlockCopy(iterBytes, 0, buf, 1, 4);
            if (HasRecovery && RecSalt != null && RecoveryKek != null && RecoveryMacKey != null)
            {
                Buffer.BlockCopy(RecSalt, 0, buf, 5, 32);
                Buffer.BlockCopy(RecoveryKek, 0, buf, 37, 32);
                Buffer.BlockCopy(RecoveryMacKey, 0, buf, 69, 32);
            }
            return buf;
        }

        public static RecoveryMaterial Deserialize(byte[] buf)
        {
            var rm = new RecoveryMaterial();
            if (buf == null || buf.Length < 101 || buf[0] == 0)
            {
                rm.HasRecovery = false;
                return rm;
            }
            rm.HasRecovery = true;
            rm.Iterations = BitConverter.ToInt32(buf, 1);
            rm.RecSalt = new byte[32];
            rm.RecoveryKek = new byte[32];
            rm.RecoveryMacKey = new byte[32];
            Buffer.BlockCopy(buf, 5, rm.RecSalt, 0, 32);
            Buffer.BlockCopy(buf, 37, rm.RecoveryKek, 0, 32);
            Buffer.BlockCopy(buf, 69, rm.RecoveryMacKey, 0, 32);
            return rm;
        }

        public void Clear()
        {
            HasRecovery = false;
            Iterations = 0;
            if (RecSalt != null) Array.Clear(RecSalt, 0, RecSalt.Length);
            if (RecoveryKek != null) Array.Clear(RecoveryKek, 0, RecoveryKek.Length);
            if (RecoveryMacKey != null) Array.Clear(RecoveryMacKey, 0, RecoveryMacKey.Length);
        }
    }

    public static class CryptoVault
    {
        private static readonly byte[] MagicBytes = Encoding.ASCII.GetBytes("PSEC_V02");
        private const string RecoveryAlphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
        private const int SaltSize = 32;
        private const int IvSize = 16;
        private const int TagSize = 32;
        private const int Slot1CipherSize = 128;
        private const int Slot2CipherSize = 64;
        private const int FixedHeaderUpToHintLen = 367;
        private const int MaxHintByteLength = 512;
        public const int DefaultIterations = 250000; // Exceeds OWASP 210k standard for PBKDF2-HMAC-SHA512 (~180ms instant response)
        private const int BufferSize = 65536;
        public const long MaxRamPreviewFileBytes = 16 * 1024 * 1024; // 16 MB per entry in RAM preview

        [DllImport("bcrypt.dll", ExactSpelling = true)]
        private static extern int BCryptOpenAlgorithmProvider(
            out IntPtr phAlgorithm,
            [MarshalAs(UnmanagedType.LPWStr)] string pszAlgId,
            [MarshalAs(UnmanagedType.LPWStr)] string pszImplementation,
            uint dwFlags);

        [DllImport("bcrypt.dll", ExactSpelling = true)]
        private static extern int BCryptCloseAlgorithmProvider(IntPtr hAlgorithm, uint dwFlags);

        [DllImport("bcrypt.dll", ExactSpelling = true)]
        private static extern int BCryptDeriveKeyPBKDF2(
            IntPtr hPrf,
            byte[] pbPassword,
            int cbPassword,
            byte[] pbSalt,
            int cbSalt,
            ulong cIterations,
            byte[] pbDerivedKey,
            int cbDerivedKey,
            uint dwFlags);

        private const uint BCRYPT_ALG_HANDLE_HMAC_FLAG = 0x00000008;

        private static void DeriveSlotKeys(
            byte[] secretUtf8,
            byte[] salt,
            int iterations,
            string slotDomain,
            out byte[] slotEncKey,
            out byte[] slotMacKey)
        {
            if (secretUtf8 == null || secretUtf8.Length == 0)
                throw new ArgumentException("Khóa bí mật không được để trống.");

            using (var masterKey = new PinnedSecret(64))
            {
                IntPtr hAlg = IntPtr.Zero;
                try
                {
                    int status = BCryptOpenAlgorithmProvider(out hAlg, "SHA512", null, BCRYPT_ALG_HANDLE_HMAC_FLAG);
                    if (status != 0)
                        throw new CryptographicException("Không thể khởi tạo bộ mã hóa SHA512 (mã lỗi: " + status + ").");

                    status = BCryptDeriveKeyPBKDF2(
                        hAlg,
                        secretUtf8,
                        secretUtf8.Length,
                        salt,
                        salt.Length,
                        (ulong)iterations,
                        masterKey.Bytes,
                        masterKey.Bytes.Length,
                        0);

                    if (status != 0)
                        throw new CryptographicException("Lỗi dẫn xuất khóa PBKDF2 (mã lỗi: " + status + ").");

                    slotEncKey = HkdfExpand256(masterKey.Bytes, "PassSec.v2." + slotDomain + ".AES256\x01");
                    slotMacKey = HkdfExpand256(masterKey.Bytes, "PassSec.v2." + slotDomain + ".HMAC256\x01");
                }
                finally
                {
                    if (hAlg != IntPtr.Zero)
                        BCryptCloseAlgorithmProvider(hAlg, 0);
                }
            }
        }

        private static byte[] HkdfExpand256(byte[] prk, string domainLabel)
        {
            using (var hmac = new HMACSHA256(prk))
            {
                return hmac.ComputeHash(Encoding.ASCII.GetBytes(domainLabel));
            }
        }

        public static void GenerateNewRecoveryKey(out string formattedRecoveryCode, out RecoveryMaterial material, int iterations = DefaultIterations)
        {
            if (iterations < 100000) iterations = DefaultIterations;
            using (var rawEntropy = new PinnedSecret(20))
            {
                byte[] recSalt = new byte[SaltSize];
                using (var rng = new RNGCryptoServiceProvider())
                {
                    rng.GetBytes(rawEntropy.Bytes);
                    rng.GetBytes(recSalt);
                }

                char[] codeChars = new char[32];
                int bitBuffer = 0;
                int bitsInBuffer = 0;
                int charIdx = 0;

                for (int i = 0; i < rawEntropy.Bytes.Length; i++)
                {
                    bitBuffer = (bitBuffer << 8) | rawEntropy.Bytes[i];
                    bitsInBuffer += 8;
                    while (bitsInBuffer >= 5)
                    {
                        bitsInBuffer -= 5;
                        int index = (bitBuffer >> bitsInBuffer) & 0x1F;
                        codeChars[charIdx++] = RecoveryAlphabet[index];
                    }
                }

                var sb = new StringBuilder(39);
                for (int i = 0; i < 32; i++)
                {
                    if (i > 0 && (i % 4) == 0)
                        sb.Append('-');
                    sb.Append(codeChars[i]);
                }
                formattedRecoveryCode = sb.ToString();

                byte[] normalizedBytes = Encoding.ASCII.GetBytes(codeChars);
                Array.Clear(codeChars, 0, codeChars.Length);

                byte[] recKek, recMac;
                try
                {
                    DeriveSlotKeys(normalizedBytes, recSalt, iterations, "Slot2Recovery", out recKek, out recMac);
                }
                finally
                {
                    Array.Clear(normalizedBytes, 0, normalizedBytes.Length);
                }

                material = new RecoveryMaterial
                {
                    HasRecovery = true,
                    Iterations = iterations,
                    RecSalt = recSalt,
                    RecoveryKek = recKek,
                    RecoveryMacKey = recMac
                };
            }
        }

        public static byte[] NormalizeAndValidateRecoveryCode(string userCode)
        {
            if (string.IsNullOrEmpty(userCode))
                throw new VaultAuthException("Vui lòng nhập Mã Cứu Hộ gồm 32 ký tự.");

            var cleaned = new StringBuilder(32);
            for (int i = 0; i < userCode.Length; i++)
            {
                char c = userCode[i];
                if (char.IsWhiteSpace(c) || c == '-' || c == '_')
                    continue;
                char upper = char.ToUpperInvariant(c);
                if (RecoveryAlphabet.IndexOf(upper) < 0)
                {
                    throw new VaultAuthException(
                        "Ký tự '" + c + "' không hợp lệ! Mã Cứu Hộ không dùng số 0, số 1, chữ O và chữ I.");
                }
                cleaned.Append(upper);
            }

            if (cleaned.Length != 32)
            {
                throw new VaultAuthException(
                    string.Format("Mã Cứu Hộ phải đủ đúng 32 ký tự (bạn vừa nhập {0} ký tự).", cleaned.Length));
            }

            return Encoding.ASCII.GetBytes(cleaned.ToString());
        }

        public static string ValidateAndCleanHint(string password, string rawHint)
        {
            if (string.IsNullOrEmpty(rawHint))
                return "";

            string hint = rawHint.Trim();
            if (hint.Length == 0)
                return "";

            if (hint.Length > 160 || Encoding.UTF8.GetByteCount(hint) > MaxHintByteLength)
                throw new ArgumentException("Gợi ý mật khẩu quá dài (tối đa 160 ký tự).");

            if (!string.IsNullOrEmpty(password))
            {
                string pTrim = password.Trim();
                if (pTrim.Length > 0 && hint.IndexOf(pTrim, StringComparison.OrdinalIgnoreCase) >= 0)
                    throw new ArgumentException("Không an toàn: Gợi ý mật khẩu không được chứa trực tiếp mật khẩu thật!");

                if (hint.Length >= 3 && pTrim.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0 && hint.Length >= pTrim.Length - 1)
                    throw new ArgumentException("Không an toàn: Gợi ý quá giống với mật khẩu thật của bạn!");
            }

            return hint;
        }

        public static double EstimatePasswordEntropyBits(string password)
        {
            if (string.IsNullOrEmpty(password)) return 0;
            bool hasLower = false, hasUpper = false, hasDigit = false, hasSymbol = false, hasUnicode = false;
            var uniqueChars = new HashSet<char>();
            for (int i = 0; i < password.Length; i++)
            {
                char c = password[i];
                uniqueChars.Add(c);
                if (c >= 'a' && c <= 'z') hasLower = true;
                else if (c >= 'A' && c <= 'Z') hasUpper = true;
                else if (c >= '0' && c <= '9') hasDigit = true;
                else if (c > 127) hasUnicode = true;
                else hasSymbol = true;
            }
            int pool = 0;
            if (hasLower) pool += 26;
            if (hasUpper) pool += 26;
            if (hasDigit) pool += 10;
            if (hasSymbol) pool += 32;
            if (hasUnicode) pool += 64;
            if (pool == 0) pool = 10;

            // Penalize repeated characters (e.g., "aaaaaaaa")
            double effectiveLen = uniqueChars.Count + (password.Length - uniqueChars.Count) * 0.35;
            return effectiveLen * (Math.Log(pool) / Math.Log(2.0));
        }

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        public static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
                return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
                diff |= a[i] ^ b[i];
            return diff == 0;
        }

        public static byte[] PasswordToUtf8(string password)
        {
            if (string.IsNullOrEmpty(password))
                return new byte[0];
            return Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC));
        }

        public static void RecoverInterruptedBackupIfNeeded(string vaultFilePath)
        {
            try
            {
                string dir = Path.GetDirectoryName(vaultFilePath);
                string baseName = Path.GetFileName(vaultFilePath);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                    return;

                if (!File.Exists(vaultFilePath))
                {
                    string[] baks = Directory.GetFiles(dir, baseName + ".bak.*");
                    foreach (string bak in baks)
                    {
                        try
                        {
                            ReadMetadata(bak);
                            File.Move(bak, vaultFilePath);
                            break;
                        }
                        catch { }
                    }
                }

                // Sweep any interrupted temp wipe/unlock artifacts from hard power loss
                foreach (string leftoverWipe in Directory.GetDirectories(dir, "KhoMatKhau._wiping_*"))
                {
                    try { SecureDeleteDirectory(leftoverWipe); } catch { }
                }
                foreach (string leftoverUnlock in Directory.GetDirectories(dir, "KhoMatKhau._unlock_*"))
                {
                    try { SecureDeleteDirectory(leftoverUnlock); } catch { }
                }
                foreach (string leftoverTmp in Directory.GetFiles(dir, baseName + ".tmp.*"))
                {
                    try { SecureDeleteFile(leftoverTmp); } catch { }
                }
            }
            catch { }
        }

        public static VaultMetadata ReadMetadata(string vaultFilePath)
        {
            var fi = new FileInfo(vaultFilePath);
            if (!fi.Exists || fi.Length < FixedHeaderUpToHintLen + IvSize + TagSize + 16)
                throw new VaultCorruptException("File kho dữ liệu không hợp lệ hoặc bị cắt cụt.");

            using (var fs = new FileStream(vaultFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] fixedHdr = ReadExact(fs, FixedHeaderUpToHintLen);
                ValidateMagic(fixedHdr);

                int iterations = BitConverter.ToInt32(fixedHdr, 8);
                if (iterations < 10000 || iterations > 10000000)
                    throw new VaultCorruptException("Thông số mã hóa trong file không hợp lệ.");

                bool hasRec = fixedHdr[220] == 1;
                ushort hintLen = BitConverter.ToUInt16(fixedHdr, 365);
                if (hintLen > MaxHintByteLength || fs.Length < FixedHeaderUpToHintLen + hintLen + IvSize + TagSize + 16)
                    throw new VaultCorruptException("Phần đầu file kho dữ liệu bị hỏng.");

                string hint = "";
                if (hintLen > 0)
                {
                    byte[] hintBytes = ReadExact(fs, hintLen);
                    hint = Encoding.UTF8.GetString(hintBytes);
                }

                return new VaultMetadata
                {
                    FileSizeBytes = fi.Length,
                    LastModifiedLocal = fi.LastWriteTime,
                    Iterations = iterations,
                    HasRecoveryKey = hasRec,
                    PasswordHint = hint
                };
            }
        }

        public static bool VerifyAndExtractSlot1(
            string vaultFilePath,
            byte[] passwordUtf8,
            out RecoveryMaterial recoveredMaterial,
            out string passwordHint)
        {
            recoveredMaterial = null;
            passwordHint = "";

            using (var fs = new FileStream(vaultFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                ParsedHeader hdr = ReadAndParseHeader(fs);
                byte[] slot1Enc = null, slot1Mac = null;
                byte[] slot1Plain = null;
                try
                {
                    DeriveSlotKeys(passwordUtf8, hdr.PassSalt, hdr.Iterations, "Slot1Password", out slot1Enc, out slot1Mac);
                    byte[] expectedTag = ComputeSlotTag(slot1Mac, "PSEC_SLOT1", hdr.Iterations, hdr.PassSalt, hdr.Slot1IV, hdr.Slot1Cipher);
                    bool ok = FixedTimeEquals(hdr.Slot1Tag, expectedTag);
                    Array.Clear(expectedTag, 0, expectedTag.Length);
                    if (!ok)
                        return false;

                    slot1Plain = Aes256CbcNoPadTransform(slot1Enc, hdr.Slot1IV, hdr.Slot1Cipher, true);
                    var rm = new RecoveryMaterial();
                    rm.HasRecovery = hdr.HasRecoverySlot;
                    rm.Iterations = hdr.Iterations;
                    if (hdr.HasRecoverySlot)
                    {
                        rm.RecSalt = (byte[])hdr.RecSalt.Clone();
                        rm.RecoveryKek = Slice(slot1Plain, 64, 32);
                        rm.RecoveryMacKey = Slice(slot1Plain, 96, 32);
                    }
                    recoveredMaterial = rm;
                    passwordHint = hdr.PasswordHint;
                    return true;
                }
                finally
                {
                    ZeroIfNotNull(slot1Enc);
                    ZeroIfNotNull(slot1Mac);
                    ZeroIfNotNull(slot1Plain);
                }
            }
        }

        public static bool VerifyAndExtractSlot2(
            string vaultFilePath,
            string userEnteredRecoveryCode,
            out RecoveryMaterial recoveredMaterial,
            out string passwordHint)
        {
            recoveredMaterial = null;
            passwordHint = "";

            byte[] normalizedCodeBytes = NormalizeAndValidateRecoveryCode(userEnteredRecoveryCode);
            byte[] recKek = null, recMac = null;

            try
            {
                using (var fs = new FileStream(vaultFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    ParsedHeader hdr = ReadAndParseHeader(fs);
                    if (!hdr.HasRecoverySlot)
                        return false;

                    DeriveSlotKeys(normalizedCodeBytes, hdr.RecSalt, hdr.Iterations, "Slot2Recovery", out recKek, out recMac);
                    byte[] expectedSlot2Tag = ComputeSlotTag(recMac, "PSEC_SLOT2", hdr.Iterations, hdr.RecSalt, hdr.Slot2IV, hdr.Slot2Cipher);
                    bool codeOk = FixedTimeEquals(hdr.Slot2Tag, expectedSlot2Tag);
                    Array.Clear(expectedSlot2Tag, 0, expectedSlot2Tag.Length);
                    if (!codeOk)
                        return false;

                    recoveredMaterial = new RecoveryMaterial
                    {
                        HasRecovery = true,
                        Iterations = hdr.Iterations,
                        RecSalt = (byte[])hdr.RecSalt.Clone(),
                        RecoveryKek = (byte[])recKek.Clone(),
                        RecoveryMacKey = (byte[])recMac.Clone()
                    };
                    passwordHint = hdr.PasswordHint;
                    return true;
                }
            }
            finally
            {
                Array.Clear(normalizedCodeBytes, 0, normalizedCodeBytes.Length);
                ZeroIfNotNull(recKek);
                ZeroIfNotNull(recMac);
            }
        }

        /// <summary>
        /// Zero-Disk Streaming RAM Reader: Opens vault with O(1) ~64 KB RAM via seekable AES-256-CBC decryption,
        /// supporting multi-GB/TB archives without buffering the whole vault in RAM or writing a single byte to disk!
        /// </summary>
        public static RamVaultSession OpenRamSession(
            string vaultFilePath,
            byte[] passwordUtf8,
            Action<string> onProgress = null)
        {
            if (!File.Exists(vaultFilePath))
                throw new FileNotFoundException("Không tìm thấy file kho dữ liệu: " + vaultFilePath);

            byte[] slot1EncKey = null, slot1MacKey = null;
            byte[] slot1Plain = null;
            byte[] dataEncKey = null, dataMacKey = null;
            FileStream fs = null;
            SeekableAesCbcReadStream seekStream = null;

            try
            {
                fs = new FileStream(vaultFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize);
                ParsedHeader hdr = ReadAndParseHeader(fs);

                if (onProgress != null) onProgress("Đang mở khóa...");
                DeriveSlotKeys(passwordUtf8, hdr.PassSalt, hdr.Iterations, "Slot1Password", out slot1EncKey, out slot1MacKey);

                byte[] expectedSlot1Tag = ComputeSlotTag(slot1MacKey, "PSEC_SLOT1", hdr.Iterations, hdr.PassSalt, hdr.Slot1IV, hdr.Slot1Cipher);
                bool passOk = FixedTimeEquals(hdr.Slot1Tag, expectedSlot1Tag);
                Array.Clear(expectedSlot1Tag, 0, expectedSlot1Tag.Length);
                if (!passOk)
                    throw new VaultAuthException("Mật khẩu không đúng!");

                slot1Plain = Aes256CbcNoPadTransform(slot1EncKey, hdr.Slot1IV, hdr.Slot1Cipher, true);
                dataEncKey = Slice(slot1Plain, 0, 32);
                dataMacKey = Slice(slot1Plain, 32, 32);

                byte[] computedPayloadTag = ComputePayloadHmac(fs, dataMacKey, hdr.HeaderPrefixLen, hdr.TotalHeaderLen, onProgress, "Đang kiểm tra toàn vẹn");
                bool macOk = FixedTimeEquals(hdr.PayloadTag, computedPayloadTag);
                Array.Clear(computedPayloadTag, 0, computedPayloadTag.Length);
                if (!macOk)
                    throw new VaultCorruptException("File kho dữ liệu đã bị chỉnh sửa hoặc hư hỏng!");

                seekStream = new SeekableAesCbcReadStream(fs, hdr.TotalHeaderLen, dataEncKey, hdr.PayloadIV, false);
                fs = null; // ownership transferred to seekStream
                var session = new RamVaultSession(seekStream);
                seekStream = null; // ownership transferred to session
                return session;
            }
            catch
            {
                if (seekStream != null) { try { seekStream.Dispose(); } catch { } }
                if (fs != null) { try { fs.Dispose(); } catch { } }
                throw;
            }
            finally
            {
                ZeroIfNotNull(slot1EncKey);
                ZeroIfNotNull(slot1MacKey);
                ZeroIfNotNull(slot1Plain);
                ZeroIfNotNull(dataEncKey);
                ZeroIfNotNull(dataMacKey);
            }
        }

        public static bool IsLikelyBinary(byte[] rawBytes)
        {
            if (rawBytes == null || rawBytes.Length == 0) return false;
            int checkLen = Math.Min(rawBytes.Length, 1024);
            for (int i = 0; i < checkLen; i++)
            {
                if (rawBytes[i] == 0) return true;
            }
            return false;
        }

        public static string ExtractPlainTextForSearch(string extension, byte[] rawBytes)
        {
            if (rawBytes == null || rawBytes.Length == 0) return "";
            if (extension == ".docx") return ExtractDocxTextFromBytes(rawBytes);
            if (extension == ".png" || extension == ".jpg" || extension == ".jpeg" || extension == ".gif" || extension == ".webp" || extension == ".bmp")
                return "";
            if (IsLikelyBinary(rawBytes))
                return "";
            return DecodeTextSmart(rawBytes);
        }

        public static string DecodeTextSmart(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return "";
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return NormalizeNewLines(Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3));
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return NormalizeNewLines(Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2));
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return NormalizeNewLines(Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2));

            return NormalizeNewLines(Encoding.UTF8.GetString(bytes));
        }

        private static string NormalizeNewLines(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n");
        }

        private static string ExtractDocxTextFromBytes(byte[] docxBytes)
        {
            try
            {
                using (var ms = new MemoryStream(docxBytes, false))
                using (var docxZip = new ZipArchive(ms, ZipArchiveMode.Read, false, Encoding.UTF8))
                {
                    ZipArchiveEntry docXml = docxZip.GetEntry("word/document.xml");
                    if (docXml == null)
                        return "[Không tìm thấy nội dung văn bản chuẩn trong file .docx này.]";

                    var sb = new StringBuilder();
                    var settings = new XmlReaderSettings
                    {
                        DtdProcessing = DtdProcessing.Prohibit,
                        XmlResolver = null,
                        IgnoreWhitespace = false
                    };

                    using (var xmlStream = docXml.Open())
                    using (var reader = XmlReader.Create(xmlStream, settings))
                    {
                        bool inTableCell = false;
                        bool insideTextNode = false;
                        int deletedDepth = 0;
                        while (reader.Read())
                        {
                            if (reader.NodeType == XmlNodeType.Element)
                            {
                                string local = reader.LocalName;
                                if (local == "del" || local == "delText")
                                {
                                    if (!reader.IsEmptyElement) deletedDepth++;
                                    continue;
                                }
                                if (deletedDepth > 0) continue;

                                if (local == "t")
                                {
                                    if (!reader.IsEmptyElement)
                                        insideTextNode = true;
                                }
                                else if (local == "tab")
                                {
                                    sb.Append("\t");
                                }
                                else if (local == "br" || local == "cr")
                                {
                                    sb.Append("\r\n");
                                }
                                else if (local == "tc")
                                {
                                    if (inTableCell) sb.Append("  |  ");
                                    inTableCell = true;
                                }
                                else if (local == "tr")
                                {
                                    inTableCell = false;
                                }
                            }
                            else if (reader.NodeType == XmlNodeType.Text ||
                                     reader.NodeType == XmlNodeType.SignificantWhitespace ||
                                     reader.NodeType == XmlNodeType.Whitespace ||
                                     reader.NodeType == XmlNodeType.CDATA)
                            {
                                if (insideTextNode && deletedDepth == 0)
                                    sb.Append(reader.Value);
                            }
                            else if (reader.NodeType == XmlNodeType.EndElement)
                            {
                                string local = reader.LocalName;
                                if (local == "del" || local == "delText")
                                {
                                    if (deletedDepth > 0) deletedDepth--;
                                    continue;
                                }
                                if (deletedDepth > 0) continue;

                                if (local == "t")
                                {
                                    insideTextNode = false;
                                }
                                else if (local == "p")
                                {
                                    if (!inTableCell)
                                        sb.Append("\r\n");
                                    else
                                        sb.Append(" ");
                                }
                                else if (local == "tr")
                                {
                                    sb.Append("\r\n");
                                    inTableCell = false;
                                }
                            }
                        }
                    }

                    string result = sb.ToString().TrimEnd();
                    return string.IsNullOrEmpty(result) ? "(Tài liệu Word hiện đang trống)" : result;
                }
            }
            catch
            {
                return "[File .docx có định dạng đặc biệt hoặc được đặt mật khẩu riêng của Microsoft Word. Hãy bấm '📂 Bung thư mục ra sửa' để mở trực tiếp bằng Word.]";
            }
        }

        public static List<string> GetLockedFilesInFolder(string folderPath)
        {
            var locked = new List<string>();
            if (!Directory.Exists(folderPath))
                return locked;

            string rootFull = EnsureTrailingSlash(Path.GetFullPath(folderPath));
            string[] allFiles = Directory.GetFiles(folderPath, "*", SearchOption.AllDirectories);

            foreach (string file in allFiles)
            {
                string fileName = Path.GetFileName(file);
                string relPath = GetRelativePath(rootFull, file);

                if (fileName.StartsWith("~$", StringComparison.Ordinal))
                {
                    if (!CanOpenExclusiveReadWithRetry(file))
                    {
                        locked.Add(relPath + " (file nháp đang mở trong Word/Office)");
                        continue;
                    }
                }

                if (!CanOpenExclusiveReadWithRetry(file))
                {
                    locked.Add(relPath);
                }
            }
            return locked;
        }

        private static bool CanOpenExclusiveReadWithRetry(string filePath)
        {
            // Retry briefly (3 x 60ms) so transient Windows Defender / Explorer thumbnail scans don't cause false alarms,
            // while real open Word/Excel documents remain continuously locked and are caught 100%.
            for (int i = 0; i < 3; i++)
            {
                try
                {
                    using (new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.None))
                    {
                        return true;
                    }
                }
                catch
                {
                    if (i < 2) Thread.Sleep(60);
                }
            }
            return false;
        }

        public static void CountFolderItems(string folderPath, out int fileCount, out int dirCount)
        {
            fileCount = 0;
            dirCount = 0;
            if (!Directory.Exists(folderPath))
                return;
            try
            {
                fileCount = Directory.GetFiles(folderPath, "*", SearchOption.AllDirectories).Length;
                dirCount = Directory.GetDirectories(folderPath, "*", SearchOption.AllDirectories).Length;
            }
            catch { }
        }

        public static void LockFolder(
            string folderPath,
            string vaultFilePath,
            byte[] passwordUtf8,
            RecoveryMaterial recovery,
            string passwordHint,
            Action<string> onProgress = null,
            bool deleteSourceFolder = true)
        {
            if (!Directory.Exists(folderPath))
                throw new DirectoryNotFoundException("Không tìm thấy thư mục cần khóa: " + folderPath);

            if (onProgress != null) onProgress("Đang kiểm tra các file đang mở...");
            List<string> lockedFiles = GetLockedFilesInFolder(folderPath);
            if (lockedFiles.Count > 0)
                throw new VaultLockedFilesException(lockedFiles);

            long totalFolderBytes = ComputeDirectoryTotalBytes(folderPath);
            EnsureSufficientDiskSpace(vaultFilePath, totalFolderBytes + (16L * 1024L * 1024L));

            byte[] hintBytes = string.IsNullOrEmpty(passwordHint)
                ? new byte[0]
                : Encoding.UTF8.GetBytes(passwordHint.Trim());

            if (hintBytes.Length > MaxHintByteLength)
                throw new ArgumentException("Gợi ý mật khẩu vượt quá giới hạn cho phép.");

            using (var vaultMasterKey = new PinnedSecret(64))
            using (var slot1Plain = new PinnedSecret(Slot1CipherSize))
            {
                byte[] passSalt = new byte[SaltSize];
                byte[] slot1IV = new byte[IvSize];
                byte[] slot2IV = new byte[IvSize];
                byte[] payloadIV = new byte[IvSize];

                using (var rng = new RNGCryptoServiceProvider())
                {
                    rng.GetBytes(vaultMasterKey.Bytes);
                    rng.GetBytes(passSalt);
                    rng.GetBytes(slot1IV);
                    rng.GetBytes(slot2IV);
                    rng.GetBytes(payloadIV);
                }

                byte[] dataEncKey = Slice(vaultMasterKey.Bytes, 0, 32);
                byte[] dataMacKey = Slice(vaultMasterKey.Bytes, 32, 32);
                byte[] slot1EncKey = null, slot1MacKey = null;
                string tempVaultPath = vaultFilePath + ".tmp." + Guid.NewGuid().ToString("N").Substring(0, 8);

                try
                {
                    bool hasRec = recovery != null &&
                                  recovery.HasRecovery &&
                                  recovery.RecSalt != null && recovery.RecSalt.Length == SaltSize &&
                                  recovery.RecoveryKek != null && recovery.RecoveryKek.Length == 32 &&
                                  recovery.RecoveryMacKey != null && recovery.RecoveryMacKey.Length == 32;

                    int effectiveIterations = (hasRec && recovery.Iterations >= 100000)
                        ? recovery.Iterations
                        : DefaultIterations;

                    if (onProgress != null) onProgress("Đang dẫn xuất khóa PBKDF2-SHA512...");
                    DeriveSlotKeys(passwordUtf8, passSalt, effectiveIterations, "Slot1Password", out slot1EncKey, out slot1MacKey);

                    Buffer.BlockCopy(vaultMasterKey.Bytes, 0, slot1Plain.Bytes, 0, 64);
                    if (hasRec)
                    {
                        Buffer.BlockCopy(recovery.RecoveryKek, 0, slot1Plain.Bytes, 64, 32);
                        Buffer.BlockCopy(recovery.RecoveryMacKey, 0, slot1Plain.Bytes, 96, 32);
                    }

                    byte[] slot1Cipher = Aes256CbcNoPadTransform(slot1EncKey, slot1IV, slot1Plain.Bytes, false);
                    byte[] slot1Tag = ComputeSlotTag(slot1MacKey, "PSEC_SLOT1", effectiveIterations, passSalt, slot1IV, slot1Cipher);

                    byte[] recSaltToWrite = hasRec ? recovery.RecSalt : new byte[SaltSize];
                    byte[] slot2Cipher = hasRec
                        ? Aes256CbcNoPadTransform(recovery.RecoveryKek, slot2IV, vaultMasterKey.Bytes, false)
                        : new byte[Slot2CipherSize];
                    byte[] slot2Tag = hasRec
                        ? ComputeSlotTag(recovery.RecoveryMacKey, "PSEC_SLOT2", effectiveIterations, recSaltToWrite, slot2IV, slot2Cipher)
                        : new byte[TagSize];

                    int headerPrefixLen = FixedHeaderUpToHintLen + hintBytes.Length + IvSize;
                    int totalHeaderLen = headerPrefixLen + TagSize;

                    if (onProgress != null) onProgress("Đang đóng gói & mã hóa AES-256...");
                    using (var fs = new FileStream(tempVaultPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, BufferSize))
                    {
                        fs.Write(MagicBytes, 0, MagicBytes.Length);
                        fs.Write(BitConverter.GetBytes(effectiveIterations), 0, 4);

                        fs.Write(passSalt, 0, SaltSize);
                        fs.Write(slot1IV, 0, IvSize);
                        fs.Write(slot1Cipher, 0, Slot1CipherSize);
                        fs.Write(slot1Tag, 0, TagSize);

                        fs.WriteByte(hasRec ? (byte)1 : (byte)0);
                        fs.Write(recSaltToWrite, 0, SaltSize);
                        fs.Write(slot2IV, 0, IvSize);
                        fs.Write(slot2Cipher, 0, Slot2CipherSize);
                        fs.Write(slot2Tag, 0, TagSize);

                        fs.Write(BitConverter.GetBytes((ushort)hintBytes.Length), 0, 2);
                        if (hintBytes.Length > 0)
                            fs.Write(hintBytes, 0, hintBytes.Length);
                        fs.Write(payloadIV, 0, IvSize);

                        byte[] emptyTag = new byte[TagSize];
                        fs.Write(emptyTag, 0, TagSize);

                        // Compute Encrypt-then-MAC payload HMAC in a single pass while streaming ciphertext!
                        byte[] payloadTag;
                        using (var payloadHmac = new HMACSHA256(dataMacKey))
                        {
                            fs.Position = 0;
                            byte[] hdrPrefix = ReadExact(fs, headerPrefixLen);
                            payloadHmac.TransformBlock(hdrPrefix, 0, headerPrefixLen, null, 0);
                            fs.Position = totalHeaderLen;

                            using (var aes = Aes.Create())
                            {
                                aes.KeySize = 256;
                                aes.BlockSize = 128;
                                aes.Mode = CipherMode.CBC;
                                aes.Padding = PaddingMode.PKCS7;
                                aes.Key = dataEncKey;
                                aes.IV = payloadIV;

                                var nonClosing = new NonClosingStreamWrapper(fs);
                                var hmacTee = new HmacTeeWriteStream(nonClosing, payloadHmac);
                                using (var cryptoStream = new CryptoStream(hmacTee, aes.CreateEncryptor(), CryptoStreamMode.Write))
                                {
                                    var posStream = new PositionTrackingWriteStream(cryptoStream);
                                    using (var zip = new ZipArchive(posStream, ZipArchiveMode.Create, true, Encoding.UTF8))
                                    {
                                        PackDirectoryToZip(folderPath, zip, totalFolderBytes, onProgress);
                                    }
                                    cryptoStream.FlushFinalBlock();
                                }
                            }

                            payloadHmac.TransformFinalBlock(emptyTag, 0, 0);
                            payloadTag = payloadHmac.Hash;
                        }

                        fs.Position = headerPrefixLen;
                        fs.Write(payloadTag, 0, TagSize);
                        fs.Flush(true);
                    }

                    if (onProgress != null) onProgress("Đang kiểm tra toàn vẹn file khóa mới...");
                    VerifyNewlyWrittenVault(tempVaultPath, dataMacKey, headerPrefixLen, totalHeaderLen, onProgress);

                    string bakPath = vaultFilePath + ".bak." + Guid.NewGuid().ToString("N").Substring(0, 8);
                    if (File.Exists(vaultFilePath))
                    {
                        ClearSpecialAttributes(vaultFilePath);
                        File.Move(vaultFilePath, bakPath);
                        try
                        {
                            File.Move(tempVaultPath, vaultFilePath);
                        }
                        catch
                        {
                            if (!File.Exists(vaultFilePath) && File.Exists(bakPath))
                                File.Move(bakPath, vaultFilePath);
                            throw;
                        }
                        SecureDeleteFile(bakPath);
                    }
                    else
                    {
                        File.Move(tempVaultPath, vaultFilePath);
                    }

                    if (deleteSourceFolder)
                    {
                        if (onProgress != null) onProgress("Đang dọn sạch thư mục tạm...");
                        CleanWindowsRecentShortcuts(folderPath);
                        AtomicShredSourceFolder(folderPath);
                    }
                }
                catch
                {
                    if (File.Exists(tempVaultPath))
                    {
                        try { SecureDeleteFile(tempVaultPath); } catch { }
                    }
                    throw;
                }
                finally
                {
                    Array.Clear(passSalt, 0, passSalt.Length);
                    Array.Clear(slot1IV, 0, slot1IV.Length);
                    Array.Clear(slot2IV, 0, slot2IV.Length);
                    Array.Clear(payloadIV, 0, payloadIV.Length);
                    ZeroIfNotNull(dataEncKey);
                    ZeroIfNotNull(dataMacKey);
                    ZeroIfNotNull(slot1EncKey);
                    ZeroIfNotNull(slot1MacKey);
                }
            }
        }

        public static void UnlockVaultWithPassword(
            string vaultFilePath,
            string targetFolderPath,
            byte[] passwordUtf8,
            out RecoveryMaterial recoveredMaterial,
            out string passwordHint,
            Action<string> onProgress = null)
        {
            recoveredMaterial = null;
            passwordHint = "";

            EnsureTargetFolderReadyForUnlock(vaultFilePath, targetFolderPath);

            byte[] slot1EncKey = null, slot1MacKey = null;
            byte[] slot1Plain = null;
            byte[] vaultMasterKey = null;

            try
            {
                using (var fs = new FileStream(vaultFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize))
                {
                    ParsedHeader hdr = ReadAndParseHeader(fs);

                    if (onProgress != null) onProgress("Đang dẫn xuất & xác thực mật khẩu...");
                    DeriveSlotKeys(passwordUtf8, hdr.PassSalt, hdr.Iterations, "Slot1Password", out slot1EncKey, out slot1MacKey);

                    byte[] expectedSlot1Tag = ComputeSlotTag(slot1MacKey, "PSEC_SLOT1", hdr.Iterations, hdr.PassSalt, hdr.Slot1IV, hdr.Slot1Cipher);
                    bool passOk = FixedTimeEquals(hdr.Slot1Tag, expectedSlot1Tag);
                    Array.Clear(expectedSlot1Tag, 0, expectedSlot1Tag.Length);
                    if (!passOk)
                        throw new VaultAuthException("Mật khẩu không đúng! Hãy kiểm tra lại (hoặc xem Gợi ý / dùng Mã Cứu Hộ).");

                    slot1Plain = Aes256CbcNoPadTransform(slot1EncKey, hdr.Slot1IV, hdr.Slot1Cipher, true);
                    vaultMasterKey = Slice(slot1Plain, 0, 64);

                    VerifyAndExtractPayload(fs, hdr, vaultMasterKey, targetFolderPath, onProgress);

                    var rm = new RecoveryMaterial();
                    rm.HasRecovery = hdr.HasRecoverySlot;
                    rm.Iterations = hdr.Iterations;
                    if (hdr.HasRecoverySlot)
                    {
                        rm.RecSalt = (byte[])hdr.RecSalt.Clone();
                        rm.RecoveryKek = Slice(slot1Plain, 64, 32);
                        rm.RecoveryMacKey = Slice(slot1Plain, 96, 32);
                    }
                    recoveredMaterial = rm;
                    passwordHint = hdr.PasswordHint;
                }
            }
            finally
            {
                ZeroIfNotNull(slot1EncKey);
                ZeroIfNotNull(slot1MacKey);
                ZeroIfNotNull(slot1Plain);
                ZeroIfNotNull(vaultMasterKey);
            }
        }

        public static void UnlockVaultWithRecoveryKey(
            string vaultFilePath,
            string targetFolderPath,
            string userEnteredRecoveryCode,
            out RecoveryMaterial recoveredMaterial,
            out string passwordHint,
            Action<string> onProgress = null)
        {
            recoveredMaterial = null;
            passwordHint = "";

            EnsureTargetFolderReadyForUnlock(vaultFilePath, targetFolderPath);
            byte[] normalizedCodeBytes = NormalizeAndValidateRecoveryCode(userEnteredRecoveryCode);

            byte[] recKek = null, recMac = null;
            byte[] vaultMasterKey = null;

            try
            {
                using (var fs = new FileStream(vaultFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize))
                {
                    ParsedHeader hdr = ReadAndParseHeader(fs);
                    if (!hdr.HasRecoverySlot)
                        throw new VaultAuthException("Kho dữ liệu này không bật tính năng Mã Cứu Hộ.");

                    if (onProgress != null) onProgress("Đang xác thực Mã Cứu Hộ 160-bit...");
                    DeriveSlotKeys(normalizedCodeBytes, hdr.RecSalt, hdr.Iterations, "Slot2Recovery", out recKek, out recMac);

                    byte[] expectedSlot2Tag = ComputeSlotTag(recMac, "PSEC_SLOT2", hdr.Iterations, hdr.RecSalt, hdr.Slot2IV, hdr.Slot2Cipher);
                    bool codeOk = FixedTimeEquals(hdr.Slot2Tag, expectedSlot2Tag);
                    Array.Clear(expectedSlot2Tag, 0, expectedSlot2Tag.Length);
                    if (!codeOk)
                        throw new VaultAuthException("Mã Cứu Hộ không đúng! Hãy đối chiếu kỹ từng cụm 4 ký tự.");

                    vaultMasterKey = Aes256CbcNoPadTransform(recKek, hdr.Slot2IV, hdr.Slot2Cipher, true);

                    VerifyAndExtractPayload(fs, hdr, vaultMasterKey, targetFolderPath, onProgress);

                    recoveredMaterial = new RecoveryMaterial
                    {
                        HasRecovery = true,
                        Iterations = hdr.Iterations,
                        RecSalt = (byte[])hdr.RecSalt.Clone(),
                        RecoveryKek = (byte[])recKek.Clone(),
                        RecoveryMacKey = (byte[])recMac.Clone()
                    };
                    passwordHint = hdr.PasswordHint;
                }
            }
            finally
            {
                Array.Clear(normalizedCodeBytes, 0, normalizedCodeBytes.Length);
                ZeroIfNotNull(recKek);
                ZeroIfNotNull(recMac);
                ZeroIfNotNull(vaultMasterKey);
            }
        }

        private static void EnsureTargetFolderReadyForUnlock(string vaultFilePath, string targetFolderPath)
        {
            if (!File.Exists(vaultFilePath))
                throw new FileNotFoundException("Không tìm thấy file kho dữ liệu: " + vaultFilePath);

            if (Directory.Exists(targetFolderPath))
            {
                int fCount, dCount;
                CountFolderItems(targetFolderPath, out fCount, out dCount);
                if (fCount > 0 || dCount > 0)
                    throw new InvalidOperationException("Thư mục KhoMatKhau hiện đã tồn tại và có dữ liệu bên trong.");
            }
        }

        private static void VerifyAndExtractPayload(
            FileStream fs,
            ParsedHeader hdr,
            byte[] vaultMasterKey,
            string targetFolderPath,
            Action<string> onProgress)
        {
            byte[] dataEncKey = Slice(vaultMasterKey, 0, 32);
            byte[] dataMacKey = Slice(vaultMasterKey, 32, 32);
            string stagingDir = targetFolderPath + "._unlock_" + Guid.NewGuid().ToString("N").Substring(0, 8);

            try
            {
                if (onProgress != null) onProgress("Đang kiểm tra chữ ký toàn vẹn HMAC-SHA256...");
                byte[] computedPayloadTag = ComputePayloadHmac(fs, dataMacKey, hdr.HeaderPrefixLen, hdr.TotalHeaderLen, onProgress, "Đang kiểm tra toàn vẹn");
                bool macOk = FixedTimeEquals(hdr.PayloadTag, computedPayloadTag);
                Array.Clear(computedPayloadTag, 0, computedPayloadTag.Length);
                if (!macOk)
                    throw new VaultCorruptException("Cảnh báo: File kho dữ liệu đã bị chỉnh sửa hoặc hư hỏng vật lý!");

                if (onProgress != null) onProgress("Đang giải mã thư mục tài liệu...");
                Directory.CreateDirectory(stagingDir);
                try
                {
                    File.SetAttributes(stagingDir, FileAttributes.Directory | FileAttributes.Hidden | FileAttributes.NotContentIndexed);
                }
                catch { }

                // Use seekable AES-256-CBC stream so ZipArchive NEVER copies multi-GB archives into an internal MemoryStream!
                using (var seekDec = new SeekableAesCbcReadStream(fs, hdr.TotalHeaderLen, dataEncKey, hdr.PayloadIV, true))
                using (var zip = new ZipArchive(seekDec, ZipArchiveMode.Read, true, Encoding.UTF8))
                {
                    long totalExtractBytes = 0;
                    foreach (ZipArchiveEntry ze in zip.Entries)
                        totalExtractBytes += ze.Length;
                    EnsureSufficientDiskSpace(targetFolderPath, totalExtractBytes + (16L * 1024L * 1024L));

                    ExtractZipSafely(zip, stagingDir, totalExtractBytes, onProgress);
                }

                if (Directory.Exists(targetFolderPath))
                    Directory.Delete(targetFolderPath, false);

                try
                {
                    // Block Windows Search Indexer & Recall from indexing unlocked secret files
                    File.SetAttributes(stagingDir, FileAttributes.Directory | FileAttributes.NotContentIndexed);
                }
                catch { }
                Directory.Move(stagingDir, targetFolderPath);
            }
            catch
            {
                if (Directory.Exists(stagingDir))
                {
                    try { SecureDeleteDirectory(stagingDir); } catch { }
                }
                throw;
            }
            finally
            {
                ZeroIfNotNull(dataEncKey);
                ZeroIfNotNull(dataMacKey);
            }
        }

        private sealed class ParsedHeader
        {
            public int Iterations;
            public byte[] PassSalt;
            public byte[] Slot1IV;
            public byte[] Slot1Cipher;
            public byte[] Slot1Tag;
            public bool HasRecoverySlot;
            public byte[] RecSalt;
            public byte[] Slot2IV;
            public byte[] Slot2Cipher;
            public byte[] Slot2Tag;
            public string PasswordHint;
            public byte[] PayloadIV;
            public byte[] PayloadTag;
            public int HeaderPrefixLen;
            public int TotalHeaderLen;
        }

        private static ParsedHeader ReadAndParseHeader(FileStream fs)
        {
            if (fs.Length < FixedHeaderUpToHintLen + IvSize + TagSize + 16)
                throw new VaultCorruptException("File kho dữ liệu bị hỏng hoặc không đầy đủ.");

            fs.Position = 0;
            byte[] fixedHdr = ReadExact(fs, FixedHeaderUpToHintLen);
            ValidateMagic(fixedHdr);

            int iterations = BitConverter.ToInt32(fixedHdr, 8);
            if (iterations < 10000 || iterations > 10000000)
                throw new VaultCorruptException("Thông số mã hóa trong file không hợp lệ.");

            ushort hintLen = BitConverter.ToUInt16(fixedHdr, 365);
            int headerPrefixLen = FixedHeaderUpToHintLen + hintLen + IvSize;
            int totalHeaderLen = headerPrefixLen + TagSize;

            if (hintLen > MaxHintByteLength || fs.Length < totalHeaderLen + 16)
                throw new VaultCorruptException("Cấu trúc phần đầu file kho bị hư hỏng.");

            string hint = "";
            if (hintLen > 0)
            {
                byte[] hintBytes = ReadExact(fs, hintLen);
                hint = Encoding.UTF8.GetString(hintBytes);
            }

            byte[] payloadIV = ReadExact(fs, IvSize);
            byte[] payloadTag = ReadExact(fs, TagSize);

            return new ParsedHeader
            {
                Iterations = iterations,
                PassSalt = Slice(fixedHdr, 12, SaltSize),
                Slot1IV = Slice(fixedHdr, 44, IvSize),
                Slot1Cipher = Slice(fixedHdr, 60, Slot1CipherSize),
                Slot1Tag = Slice(fixedHdr, 188, TagSize),
                HasRecoverySlot = fixedHdr[220] == 1,
                RecSalt = Slice(fixedHdr, 221, SaltSize),
                Slot2IV = Slice(fixedHdr, 253, IvSize),
                Slot2Cipher = Slice(fixedHdr, 269, Slot2CipherSize),
                Slot2Tag = Slice(fixedHdr, 333, TagSize),
                PasswordHint = hint,
                PayloadIV = payloadIV,
                PayloadTag = payloadTag,
                HeaderPrefixLen = headerPrefixLen,
                TotalHeaderLen = totalHeaderLen
            };
        }

        private static byte[] Aes256CbcNoPadTransform(byte[] key, byte[] iv, byte[] data, bool decrypt)
        {
            using (var aes = Aes.Create())
            {
                aes.KeySize = 256;
                aes.BlockSize = 128;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.None;
                aes.Key = key;
                aes.IV = iv;

                using (ICryptoTransform transform = decrypt ? aes.CreateDecryptor() : aes.CreateEncryptor())
                {
                    return transform.TransformFinalBlock(data, 0, data.Length);
                }
            }
        }

        private static byte[] ComputeSlotTag(
            byte[] macKey,
            string slotLabel,
            int iterations,
            byte[] salt,
            byte[] iv,
            byte[] cipher)
        {
            using (var hmac = new HMACSHA256(macKey))
            {
                byte[] label = Encoding.ASCII.GetBytes(slotLabel);
                byte[] iterBytes = BitConverter.GetBytes(iterations);
                hmac.TransformBlock(label, 0, label.Length, null, 0);
                hmac.TransformBlock(iterBytes, 0, iterBytes.Length, null, 0);
                hmac.TransformBlock(salt, 0, salt.Length, null, 0);
                hmac.TransformBlock(iv, 0, iv.Length, null, 0);
                hmac.TransformFinalBlock(cipher, 0, cipher.Length);
                return hmac.Hash;
            }
        }

        private static void VerifyNewlyWrittenVault(string vaultPath, byte[] dataMacKey, int headerPrefixLen, int totalHeaderLen, Action<string> onProgress = null)
        {
            using (var fs = new FileStream(vaultPath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize))
            {
                ParsedHeader hdr = ReadAndParseHeader(fs);
                byte[] expectedPayloadTag = ComputePayloadHmac(fs, dataMacKey, headerPrefixLen, totalHeaderLen, onProgress, "Đang xác minh file khóa mới");
                if (!FixedTimeEquals(hdr.PayloadTag, expectedPayloadTag))
                    throw new VaultCorruptException("Lỗi đối chiếu chữ ký toàn vẹn HMAC khi lưu file kho.");
            }
        }

        private static byte[] ComputePayloadHmac(
            FileStream fs,
            byte[] dataMacKey,
            int headerPrefixLen,
            int totalHeaderLen,
            Action<string> onProgress = null,
            string progressLabel = null)
        {
            using (var hmac = new HMACSHA256(dataMacKey))
            {
                fs.Position = 0;
                byte[] headerPrefix = ReadExact(fs, headerPrefixLen);
                hmac.TransformBlock(headerPrefix, 0, headerPrefixLen, null, 0);

                fs.Position = totalHeaderLen;
                long totalPayload = Math.Max(1L, fs.Length - totalHeaderLen);
                long done = 0;
                int lastTick = Environment.TickCount;
                byte[] buffer = new byte[BufferSize];
                int read;
                while ((read = fs.Read(buffer, 0, buffer.Length)) > 0)
                {
                    hmac.TransformBlock(buffer, 0, read, null, 0);
                    done += read;
                    if (onProgress != null && totalPayload >= 8L * 1024L * 1024L)
                    {
                        int now = Environment.TickCount;
                        if (unchecked(now - lastTick) >= 150)
                        {
                            lastTick = now;
                            int pct = (int)Math.Min(99L, (done * 100L) / totalPayload);
                            onProgress(string.Format("{0}... {1}% ({2} / {3})",
                                string.IsNullOrEmpty(progressLabel) ? "Đang xác thực" : progressLabel,
                                pct, FormatBytesCompact(done), FormatBytesCompact(totalPayload)));
                        }
                    }
                }
                hmac.TransformFinalBlock(buffer, 0, 0);
                return hmac.Hash;
            }
        }

        private static readonly HashSet<string> AlreadyCompressedExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".m4v", ".flv",
            ".mp3", ".aac", ".m4a", ".ogg", ".opus", ".flac", ".wma",
            ".jpg", ".jpeg", ".png", ".webp", ".gif", ".heic", ".avif",
            ".zip", ".rar", ".7z", ".gz", ".bz2", ".xz", ".zst", ".cab",
            ".pdf", ".docx", ".xlsx", ".pptx", ".odt", ".ods", ".epub",
            ".apk", ".ipa", ".iso", ".dmg", ".jar", ".nupkg", ".lock"
        };

        private static CompressionLevel ChooseCompressionLevel(string filePath)
        {
            string ext = Path.GetExtension(filePath);
            if (!string.IsNullOrEmpty(ext) && AlreadyCompressedExts.Contains(ext))
                return CompressionLevel.NoCompression;
            return CompressionLevel.Fastest;
        }

        private static long ComputeDirectoryTotalBytes(string folderPath)
        {
            long total = 0;
            try
            {
                string[] files = Directory.GetFiles(folderPath, "*", SearchOption.AllDirectories);
                for (int i = 0; i < files.Length; i++)
                {
                    try { total += new FileInfo(files[i]).Length; } catch { }
                }
            }
            catch { }
            return total;
        }

        private static void EnsureSufficientDiskSpace(string targetPath, long requiredBytes)
        {
            try
            {
                string full = Path.GetFullPath(targetPath);
                string root = Path.GetPathRoot(full);
                if (string.IsNullOrEmpty(root) || root.StartsWith("\\\\", StringComparison.Ordinal))
                    return; // Skip DriveInfo on UNC network shares
                var drive = new DriveInfo(root);
                if (drive.IsReady && drive.AvailableFreeSpace < requiredBytes)
                {
                    throw new IOException(string.Format(
                        "Ổ đĩa {0} không đủ dung lượng trống (cần tối thiểu {1}, hiện chỉ còn {2}).",
                        root, FormatBytesCompact(requiredBytes), FormatBytesCompact(drive.AvailableFreeSpace)));
                }
            }
            catch (IOException)
            {
                throw;
            }
            catch { }
        }

        private static string FormatBytesCompact(long b)
        {
            if (b < 1024L) return b + " B";
            if (b < 1024L * 1024L) return (b / 1024.0).ToString("0.#") + " KB";
            if (b < 1024L * 1024L * 1024L) return (b / (1024.0 * 1024.0)).ToString("0.##") + " MB";
            return (b / (1024.0 * 1024.0 * 1024.0)).ToString("0.##") + " GB";
        }

        private static void PackDirectoryToZip(string rootFolder, ZipArchive zip, long totalBytes, Action<string> onProgress)
        {
            string rootFull = EnsureTrailingSlash(Path.GetFullPath(rootFolder));

            string[] allDirs = Directory.GetDirectories(rootFolder, "*", SearchOption.AllDirectories);
            foreach (string dir in allDirs)
            {
                bool hasAnyChild =
                    Directory.GetFiles(dir).Length > 0 ||
                    Directory.GetDirectories(dir).Length > 0;

                if (!hasAnyChild)
                {
                    string relDir = GetRelativePath(rootFull, dir).Replace('\\', '/');
                    if (!relDir.EndsWith("/", StringComparison.Ordinal))
                        relDir += "/";
                    zip.CreateEntry(relDir);
                }
            }

            string[] allFiles = Directory.GetFiles(rootFolder, "*", SearchOption.AllDirectories);
            byte[] copyBuf = new byte[BufferSize];
            DateTime minZipDate = new DateTime(1980, 1, 2, 0, 0, 0, DateTimeKind.Local);
            DateTime maxZipDate = new DateTime(2107, 12, 30, 0, 0, 0, DateTimeKind.Local);
            long processed = 0;
            int lastTick = Environment.TickCount;

            foreach (string file in allFiles)
            {
                string relFile = GetRelativePath(rootFull, file).Replace('\\', '/');
                var fi = new FileInfo(file);

                ZipArchiveEntry entry = zip.CreateEntry(relFile, ChooseCompressionLevel(file));
                DateTime mod = fi.LastWriteTime;
                if (mod < minZipDate) mod = minZipDate;
                if (mod > maxZipDate) mod = maxZipDate;
                entry.LastWriteTime = mod;

                using (var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize))
                using (var dst = entry.Open())
                {
                    int read;
                    while ((read = src.Read(copyBuf, 0, copyBuf.Length)) > 0)
                    {
                        dst.Write(copyBuf, 0, read);
                        processed += read;
                        if (onProgress != null && totalBytes >= 8L * 1024L * 1024L)
                        {
                            int now = Environment.TickCount;
                            if (unchecked(now - lastTick) >= 150)
                            {
                                lastTick = now;
                                int pct = (int)Math.Min(99L, (processed * 100L) / Math.Max(1L, totalBytes));
                                onProgress(string.Format("Đang mã hóa... {0}% ({1} / {2})",
                                    pct, FormatBytesCompact(processed), FormatBytesCompact(totalBytes)));
                            }
                        }
                    }
                }
            }
            Array.Clear(copyBuf, 0, copyBuf.Length);
        }

        private static void ExtractZipSafely(ZipArchive zip, string destinationRoot, long totalBytes, Action<string> onProgress)
        {
            string fullRootPrefix = EnsureTrailingSlash(Path.GetFullPath(destinationRoot));
            byte[] copyBuf = new byte[BufferSize];
            long processed = 0;
            int lastTick = Environment.TickCount;

            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                string normalizedRel = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                if (Path.IsPathRooted(normalizedRel))
                    throw new VaultCorruptException("Phát hiện đường dẫn không an toàn trong kho lưu trữ.");

                string destPath = Path.GetFullPath(Path.Combine(fullRootPrefix, normalizedRel));
                if (!destPath.StartsWith(fullRootPrefix, StringComparison.OrdinalIgnoreCase))
                    throw new VaultCorruptException("Phát hiện đường dẫn vượt ngoài thư mục đích (ZipSlip).");

                bool isDirectoryEntry = entry.FullName.EndsWith("/", StringComparison.Ordinal) ||
                                        entry.FullName.EndsWith("\\", StringComparison.Ordinal);

                if (isDirectoryEntry && string.IsNullOrEmpty(entry.Name))
                {
                    Directory.CreateDirectory(destPath);
                    try { File.SetAttributes(destPath, FileAttributes.Directory | FileAttributes.NotContentIndexed); } catch { }
                    continue;
                }

                string parentDir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(parentDir))
                {
                    Directory.CreateDirectory(parentDir);
                    try { File.SetAttributes(parentDir, FileAttributes.Directory | FileAttributes.NotContentIndexed); } catch { }
                }

                using (var src = entry.Open())
                using (var dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize))
                {
                    int read;
                    while ((read = src.Read(copyBuf, 0, copyBuf.Length)) > 0)
                    {
                        dst.Write(copyBuf, 0, read);
                        processed += read;
                        if (onProgress != null && totalBytes >= 8L * 1024L * 1024L)
                        {
                            int now = Environment.TickCount;
                            if (unchecked(now - lastTick) >= 150)
                            {
                                lastTick = now;
                                int pct = (int)Math.Min(99L, (processed * 100L) / Math.Max(1L, totalBytes));
                                onProgress(string.Format("Đang giải mã... {0}% ({1} / {2})",
                                    pct, FormatBytesCompact(processed), FormatBytesCompact(totalBytes)));
                            }
                        }
                    }
                }

                try
                {
                    File.SetAttributes(destPath, FileAttributes.Normal | FileAttributes.NotContentIndexed);
                    File.SetLastWriteTime(destPath, entry.LastWriteTime.LocalDateTime);
                }
                catch { }
            }
            Array.Clear(copyBuf, 0, copyBuf.Length);
        }

        private static void AtomicShredSourceFolder(string folderPath)
        {
            if (!Directory.Exists(folderPath))
                return;

            // Atomically rename KhoMatKhau -> KhoMatKhau._wiping_<guid> FIRST.
            // If any file was just opened mid-lock, Directory.Move fails with 0 files deleted!
            // Once moved, KhoMatKhau vanishes immediately so partial folder re-locks are impossible.
            string targetToWipe = folderPath;
            bool renamedAway = false;
            string wipeStage = folderPath + "._wiping_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            try
            {
                File.SetAttributes(folderPath, FileAttributes.Directory);
                Directory.Move(folderPath, wipeStage);
                targetToWipe = wipeStage;
                renamedAway = true;
            }
            catch
            {
                // Check if a file became locked right during encryption; if still unlocked, shred directly
                List<string> newlyLocked = GetLockedFilesInFolder(folderPath);
                if (newlyLocked.Count > 0)
                {
                    // Vault file is already safely written, and KhoMatKhau still has 100% of files untouched!
                    throw new VaultLockedFilesException(newlyLocked);
                }
            }

            try
            {
                SecureDeleteDirectory(targetToWipe);
            }
            catch
            {
                // Check whether ALL sensitive files inside were already 100% shredded and ONLY an empty directory handle remains
                bool anyFileLeft = false;
                try
                {
                    if (Directory.Exists(targetToWipe))
                        anyFileLeft = Directory.GetFiles(targetToWipe, "*", SearchOption.AllDirectories).Length > 0;
                }
                catch { anyFileLeft = true; }

                if (anyFileLeft)
                    throw;

                // All files are 100% shredded! If already renamed to ._wiping_, RecoverInterruptedBackupIfNeeded will sweep the empty shell next boot.
                if (renamedAway)
                    return;

                // Folder is now empty (0 files) and KhoDuLieu.lock is 100% verified; inform UI so it transitions cleanly to Locked mode!
                throw new VaultEmptyDirLockedException();
            }
        }

        public static void SecureDeleteDirectory(string folderPath)
        {
            if (!Directory.Exists(folderPath))
                return;

            using (var rng = new RNGCryptoServiceProvider())
            {
                string[] files = Directory.GetFiles(folderPath, "*", SearchOption.AllDirectories);
                foreach (string file in files)
                {
                    SecureDeleteFileWithRetries(file, rng);
                }
            }

            string[] dirs = Directory.GetDirectories(folderPath, "*", SearchOption.AllDirectories);
            Array.Sort(dirs, (a, b) => b.Length.CompareTo(a.Length));
            foreach (string dir in dirs)
            {
                DeleteSingleDirWithRetries(dir);
            }

            DeleteSingleDirWithRetries(folderPath);
        }

        private static void SecureDeleteFileWithRetries(string filePath, RNGCryptoServiceProvider sharedRng)
        {
            string currentPath = filePath;
            Exception lastErr = null;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    if (!File.Exists(currentPath))
                        return;
                    currentPath = SecureDeleteFileCore(currentPath, sharedRng);
                    return;
                }
                catch (Exception ex)
                {
                    lastErr = ex;
                    Thread.Sleep(80);
                }
            }
            if (File.Exists(currentPath) && lastErr != null)
                throw lastErr;
        }

        public static void SecureDeleteFile(string filePath)
        {
            if (!File.Exists(filePath))
                return;
            using (var rng = new RNGCryptoServiceProvider())
            {
                SecureDeleteFileCore(filePath, rng);
            }
        }

        private static string SecureDeleteFileCore(string filePath, RNGCryptoServiceProvider rng)
        {
            if (!File.Exists(filePath))
                return filePath;

            ClearSpecialAttributes(filePath);

            long length = new FileInfo(filePath).Length;
            if (length > 0)
            {
                long wipeBytes = Math.Min(length, 4L * 1024L * 1024L);
                int bufLen = (int)Math.Min(wipeBytes, (long)BufferSize);
                byte[] randBuf = new byte[bufLen];

                FileOptions opts = length <= 16384 ? FileOptions.WriteThrough : FileOptions.None;
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Write, FileShare.None, BufferSize, opts))
                {
                    fs.Position = 0;
                    long remaining = wipeBytes;
                    while (remaining > 0)
                    {
                        int chunk = (int)Math.Min(remaining, bufLen);
                        rng.GetBytes(randBuf);
                        fs.Write(randBuf, 0, chunk);
                        remaining -= chunk;
                    }
                    fs.Flush(false);
                    fs.SetLength(0);
                }
                Array.Clear(randBuf, 0, randBuf.Length);
            }

            string currentPath = filePath;
            string dir = Path.GetDirectoryName(filePath);
            string scrubbedPath = Path.Combine(dir ?? "", "_" + Guid.NewGuid().ToString("N").Substring(0, 12) + ".tmp");
            try
            {
                File.Move(filePath, scrubbedPath);
                currentPath = scrubbedPath;
            }
            catch { }

            File.Delete(currentPath);
            return currentPath;
        }

        private static void DeleteSingleDirWithRetries(string dirPath)
        {
            if (!Directory.Exists(dirPath))
                return;

            string currentPath = dirPath;
            try
            {
                File.SetAttributes(currentPath, FileAttributes.Directory);
                string parent = Path.GetDirectoryName(currentPath);
                if (!string.IsNullOrEmpty(parent))
                {
                    string tempDirName = Path.Combine(parent, "_" + Guid.NewGuid().ToString("N").Substring(0, 10));
                    Directory.Move(currentPath, tempDirName);
                    currentPath = tempDirName;
                }
            }
            catch { }

            for (int attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    if (!Directory.Exists(currentPath))
                        return;
                    Directory.Delete(currentPath, true);
                    return;
                }
                catch
                {
                    Thread.Sleep(80);
                }
            }

            if (Directory.Exists(currentPath))
                Directory.Delete(currentPath, true);
        }

        public static void CleanWindowsRecentShortcuts(string folderPath)
        {
            try
            {
                string recentDir = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
                if (string.IsNullOrEmpty(recentDir) || !Directory.Exists(recentDir))
                    return;

                string folderNameOnly = Path.GetFileName(folderPath.TrimEnd('\\', '/'));
                if (string.IsNullOrEmpty(folderNameOnly))
                    return;

                string fullTarget = Path.GetFullPath(folderPath);
                DateTime cutoffUtc = DateTime.UtcNow.AddDays(-7);

                foreach (string lnk in Directory.GetFiles(recentDir, "*.lnk"))
                {
                    try
                    {
                        var fi = new FileInfo(lnk);
                        if (fi.LastWriteTimeUtc < cutoffUtc || fi.Length > 65536)
                            continue;

                        byte[] raw = File.ReadAllBytes(lnk);
                        string ascii = Encoding.ASCII.GetString(raw);
                        string uni = Encoding.Unicode.GetString(raw);

                        if (ascii.IndexOf(fullTarget, StringComparison.OrdinalIgnoreCase) >= 0 ||
                            uni.IndexOf(fullTarget, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            SecureDeleteFile(lnk);
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static void ClearSpecialAttributes(string path)
        {
            try { File.SetAttributes(path, FileAttributes.Normal); } catch { }
        }

        private static void ValidateMagic(byte[] header)
        {
            for (int i = 0; i < MagicBytes.Length; i++)
            {
                if (header[i] != MagicBytes[i])
                    throw new VaultCorruptException("File không phải định dạng kho dữ liệu PassSec hợp lệ.");
            }
        }

        private static byte[] ReadExact(Stream stream, int count)
        {
            byte[] buf = new byte[count];
            int offset = 0;
            while (offset < count)
            {
                int read = stream.Read(buf, offset, count - offset);
                if (read <= 0)
                    throw new EndOfStreamException("Dữ liệu file kho bị kết thúc bất ngờ.");
                offset += read;
            }
            return buf;
        }

        private static byte[] Slice(byte[] src, int offset, int length)
        {
            byte[] dst = new byte[length];
            Buffer.BlockCopy(src, offset, dst, 0, length);
            return dst;
        }

        private static void ZeroIfNotNull(byte[] arr)
        {
            if (arr != null && arr.Length > 0)
                Array.Clear(arr, 0, arr.Length);
        }

        private static string EnsureTrailingSlash(string path)
        {
            if (path.EndsWith("\\", StringComparison.Ordinal))
                return path;
            return path + "\\";
        }

        private static string GetRelativePath(string rootWithTrailingSlash, string fullPath)
        {
            string full = Path.GetFullPath(fullPath);
            if (full.StartsWith(rootWithTrailingSlash, StringComparison.OrdinalIgnoreCase))
                return full.Substring(rootWithTrailingSlash.Length);
            return Path.GetFileName(full);
        }

        private sealed class NonClosingStreamWrapper : Stream
        {
            private readonly Stream _inner;
            public NonClosingStreamWrapper(Stream inner) { _inner = inner; }
            public override bool CanRead { get { return _inner.CanRead; } }
            public override bool CanSeek { get { return _inner.CanSeek; } }
            public override bool CanWrite { get { return _inner.CanWrite; } }
            public override long Length { get { return _inner.Length; } }
            public override long Position
            {
                get { return _inner.Position; }
                set { _inner.Position = value; }
            }
            public override void Flush() { _inner.Flush(); }
            public override int Read(byte[] buffer, int offset, int count) { return _inner.Read(buffer, offset, count); }
            public override long Seek(long offset, SeekOrigin origin) { return _inner.Seek(offset, origin); }
            public override void SetLength(long value) { _inner.SetLength(value); }
            public override void Write(byte[] buffer, int offset, int count) { _inner.Write(buffer, offset, count); }
            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);
            }
        }

        private sealed class PositionTrackingWriteStream : Stream
        {
            private readonly Stream _inner;
            private long _position;
            public PositionTrackingWriteStream(Stream inner) { _inner = inner; }
            public override bool CanRead { get { return false; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return true; } }
            public override long Length { get { return _position; } }
            public override long Position
            {
                get { return _position; }
                set { throw new NotSupportedException(); }
            }
            public override void Flush() { _inner.Flush(); }
            public override void Write(byte[] buffer, int offset, int count)
            {
                _inner.Write(buffer, offset, count);
                _position += count;
            }
            public override int Read(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
        }

        private sealed class HmacTeeWriteStream : Stream
        {
            private readonly Stream _inner;
            private readonly HMACSHA256 _hmac;

            public HmacTeeWriteStream(Stream inner, HMACSHA256 hmac)
            {
                _inner = inner;
                _hmac = hmac;
            }

            public override bool CanRead { get { return false; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return true; } }
            public override long Length { get { return _inner.Length; } }
            public override long Position
            {
                get { return _inner.Position; }
                set { throw new NotSupportedException(); }
            }
            public override void Flush() { _inner.Flush(); }
            public override void Write(byte[] buffer, int offset, int count)
            {
                if (count > 0)
                {
                    _inner.Write(buffer, offset, count);
                    _hmac.TransformBlock(buffer, offset, count, null, 0);
                }
            }
            public override int Read(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
        }

        /// <summary>
        /// O(1) constant-memory (~64 KB) random-access AES-256-CBC decrypting stream over PSEC_V02 ciphertext.
        /// Eliminates 2 GB MemoryStream limits for multi-GB/TB vaults in both Unlock and Zero-Disk RAM Viewer.
        /// </summary>
        internal sealed class SeekableAesCbcReadStream : Stream
        {
            private const int BlockSize = 16;
            private const int MaxChunkBlocks = 4096; // 64 KB max plaintext chunk

            private readonly FileStream _fs;
            private readonly long _baseOffset;
            private readonly long _plainLength;
            private readonly bool _leaveOpen;
            private readonly PinnedSecret _key;
            private readonly byte[] _payloadIV;
            private readonly Aes _aes;
            private readonly byte[] _cipherBuf;
            private readonly byte[] _plainBuf;
            private readonly byte[] _ivBuf;
            private long _position;
            private bool _disposed;

            public SeekableAesCbcReadStream(
                FileStream baseStream,
                long cipherBaseOffset,
                byte[] dataEncKey,
                byte[] payloadIV,
                bool leaveOpen)
            {
                if (baseStream == null) throw new ArgumentNullException("baseStream");
                long cipherLen = baseStream.Length - cipherBaseOffset;
                if (cipherLen < BlockSize || (cipherLen % BlockSize) != 0)
                    throw new VaultCorruptException("Kích thước dữ liệu mã hóa không hợp lệ.");

                _fs = baseStream;
                _baseOffset = cipherBaseOffset;
                _leaveOpen = leaveOpen;
                _key = new PinnedSecret(32);
                Buffer.BlockCopy(dataEncKey, 0, _key.Bytes, 0, 32);
                _payloadIV = new byte[BlockSize];
                Buffer.BlockCopy(payloadIV, 0, _payloadIV, 0, BlockSize);
                _cipherBuf = new byte[(MaxChunkBlocks + 1) * BlockSize];
                _plainBuf = new byte[MaxChunkBlocks * BlockSize];
                _ivBuf = new byte[BlockSize];

                _aes = Aes.Create();
                _aes.KeySize = 256;
                _aes.BlockSize = 128;
                _aes.Mode = CipherMode.CBC;
                _aes.Padding = PaddingMode.None;
                _aes.Key = _key.Bytes;

                try
                {
                    // Read & decrypt only the final 16-byte block to determine exact PKCS7 plaintext length in O(1)
                    long lastBlockIdx = (cipherLen >> 4) - 1;
                    int lastCipherOffset;
                    if (lastBlockIdx == 0)
                    {
                        Buffer.BlockCopy(_payloadIV, 0, _ivBuf, 0, BlockSize);
                        _fs.Position = _baseOffset;
                        ReadExactIntoCipherBuf(BlockSize);
                        lastCipherOffset = 0;
                    }
                    else
                    {
                        _fs.Position = _baseOffset + ((lastBlockIdx - 1) << 4);
                        ReadExactIntoCipherBuf(BlockSize * 2);
                        Buffer.BlockCopy(_cipherBuf, 0, _ivBuf, 0, BlockSize);
                        lastCipherOffset = BlockSize;
                    }

                    using (ICryptoTransform dec = _aes.CreateDecryptor(_key.Bytes, _ivBuf))
                    {
                        dec.TransformBlock(_cipherBuf, lastCipherOffset, BlockSize, _plainBuf, 0);
                    }

                    int pad = _plainBuf[BlockSize - 1];
                    bool padValid = pad >= 1 && pad <= BlockSize;
                    if (padValid)
                    {
                        for (int i = BlockSize - pad; i < BlockSize; i++)
                        {
                            if (_plainBuf[i] != pad) { padValid = false; break; }
                        }
                    }
                    Array.Clear(_plainBuf, 0, BlockSize);

                    if (!padValid)
                        throw new VaultCorruptException("Dữ liệu đệm AES-256 không hợp lệ.");

                    _plainLength = cipherLen - pad;
                }
                catch
                {
                    Array.Clear(_plainBuf, 0, _plainBuf.Length);
                    Array.Clear(_cipherBuf, 0, _cipherBuf.Length);
                    Array.Clear(_ivBuf, 0, _ivBuf.Length);
                    Array.Clear(_payloadIV, 0, _payloadIV.Length);
                    _aes.Dispose();
                    _key.Dispose();
                    throw;
                }
            }

            public override bool CanRead { get { return !_disposed; } }
            public override bool CanSeek { get { return !_disposed; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { return _plainLength; } }

            public override long Position
            {
                get { return _position; }
                set
                {
                    if (value < 0) throw new ArgumentOutOfRangeException("value");
                    _position = value;
                }
            }

            public override long Seek(long offset, SeekOrigin origin)
            {
                if (_disposed) throw new ObjectDisposedException("SeekableAesCbcReadStream");
                long target;
                switch (origin)
                {
                    case SeekOrigin.Begin: target = offset; break;
                    case SeekOrigin.Current: target = _position + offset; break;
                    case SeekOrigin.End: target = _plainLength + offset; break;
                    default: throw new ArgumentOutOfRangeException("origin");
                }
                if (target < 0)
                    throw new IOException("Không thể dịch chuyển trước vị trí đầu luồng.");
                _position = target;
                return _position;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (_disposed) throw new ObjectDisposedException("SeekableAesCbcReadStream");
                if (buffer == null) throw new ArgumentNullException("buffer");
                if (offset < 0 || count < 0 || offset + count > buffer.Length)
                    throw new ArgumentOutOfRangeException("count");
                if (count == 0 || _position >= _plainLength)
                    return 0;

                int totalToRead = (int)Math.Min((long)count, _plainLength - _position);
                int totalCopied = 0;

                while (totalCopied < totalToRead)
                {
                    long curPos = _position;
                    int remaining = totalToRead - totalCopied;
                    long firstBlock = curPos >> 4;
                    int innerOffset = (int)(curPos & 15L);
                    long lastBlock = (curPos + remaining - 1) >> 4;

                    int numBlocks = (int)Math.Min(lastBlock - firstBlock + 1, MaxChunkBlocks);
                    int cipherBytes = numBlocks << 4;
                    int cipherStart;

                    if (firstBlock == 0)
                    {
                        Buffer.BlockCopy(_payloadIV, 0, _ivBuf, 0, BlockSize);
                        _fs.Position = _baseOffset;
                        ReadExactIntoCipherBuf(cipherBytes);
                        cipherStart = 0;
                    }
                    else
                    {
                        _fs.Position = _baseOffset + ((firstBlock - 1) << 4);
                        ReadExactIntoCipherBuf(BlockSize + cipherBytes);
                        Buffer.BlockCopy(_cipherBuf, 0, _ivBuf, 0, BlockSize);
                        cipherStart = BlockSize;
                    }

                    using (ICryptoTransform dec = _aes.CreateDecryptor(_key.Bytes, _ivBuf))
                    {
                        int done = 0;
                        while (done < cipherBytes)
                        {
                            int step = dec.TransformBlock(_cipherBuf, cipherStart + done, cipherBytes - done, _plainBuf, done);
                            if (step <= 0)
                                throw new CryptographicException("Lỗi giải mã khối AES-256.");
                            done += step;
                        }
                    }

                    int avail = cipherBytes - innerOffset;
                    int copyNow = Math.Min(remaining, avail);
                    Buffer.BlockCopy(_plainBuf, innerOffset, buffer, offset + totalCopied, copyNow);
                    Array.Clear(_plainBuf, 0, cipherBytes);

                    _position += copyNow;
                    totalCopied += copyNow;
                }

                return totalCopied;
            }

            private void ReadExactIntoCipherBuf(int count)
            {
                int got = 0;
                while (got < count)
                {
                    int r = _fs.Read(_cipherBuf, got, count - got);
                    if (r <= 0)
                        throw new EndOfStreamException("Dữ liệu file kho kết thúc bất ngờ.");
                    got += r;
                }
            }

            public override void Flush() { }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }

            protected override void Dispose(bool disposing)
            {
                if (!_disposed)
                {
                    _disposed = true;
                    Array.Clear(_plainBuf, 0, _plainBuf.Length);
                    Array.Clear(_cipherBuf, 0, _cipherBuf.Length);
                    Array.Clear(_ivBuf, 0, _ivBuf.Length);
                    Array.Clear(_payloadIV, 0, _payloadIV.Length);
                    if (disposing)
                    {
                        try { _aes.Dispose(); } catch { }
                        try { _key.Dispose(); } catch { }
                        if (!_leaveOpen)
                        {
                            try { _fs.Dispose(); } catch { }
                        }
                    }
                }
                base.Dispose(disposing);
            }
        }
    }
}
