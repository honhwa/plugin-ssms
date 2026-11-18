using System;
using System.Security.Cryptography;
using System.Text;

namespace SsmsQuickTools.Features.QuickConnect
{
    /// <summary>
    /// 使用 DPAPI（CurrentUser 范围）加密/解密 SQL 连接的密码：只有写入该密码的 Windows 账户
    /// 在该计算机上才能解密。若文件被复制到其他账户或其他计算机，<see cref="Unprotect"/> 返回 null，
    /// 并会重新要求输入密码（不会破坏目录的加载）。
    /// </summary>
    internal static class SecretProtector
    {
        /// <summary>前缀，用于区分由我们加密的值与手动写入的值。</summary>
        public const string Prefix = "dpapi:";

        public static string Protect(string plainText)
        {
            if (string.IsNullOrEmpty(plainText))
            {
                return null;
            }

            var cipher = ProtectedData.Protect(
                Encoding.UTF8.GetBytes(plainText),
                optionalEntropy: null,
                scope: DataProtectionScope.CurrentUser);
            return Prefix + Convert.ToBase64String(cipher);
        }

        /// <summary>
        /// 返回明文密码；若值为空或无法解密则返回 null。
        /// 不带 <see cref="Prefix"/> 的值将原样返回：这允许在 connections.json 中手动写入密码
        /// （下次通过 UI 保存时会被加密）。
        /// </summary>
        public static string Unprotect(string storedValue)
        {
            if (string.IsNullOrEmpty(storedValue))
            {
                return null;
            }

            if (!storedValue.StartsWith(Prefix, StringComparison.Ordinal))
            {
                return storedValue;
            }

            try
            {
                var cipher = Convert.FromBase64String(storedValue.Substring(Prefix.Length));
                var plain = ProtectedData.Unprotect(cipher, optionalEntropy: null, scope: DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(plain);
            }
            catch (FormatException)
            {
                return null;
            }
            catch (CryptographicException)
            {
                // 由其他用户/计算机保存，或密文已损坏。
                return null;
            }
        }
    }
}
