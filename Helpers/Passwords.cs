using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DwaarixVMS.Helpers;

/// <summary>
/// dwaarix_UsersMaster.Password currently holds plain text. Verify() accepts both plain text and the
/// PBKDF2 format "iterations.salt.hash". Set Auth:HashPasswords to true in configuration to store new and
/// changed passwords hashed and to upgrade plain-text passwords at each user's next login.
/// Leave it false while another app still reads the same column.
/// </summary>
public static class Passwords
{
    private const int Iterations = 100_000;
    private static readonly Regex HashShape = new(@"^\d{4,7}\.[A-Za-z0-9+/=]+\.[A-Za-z0-9+/=]+$", RegexOptions.Compiled);

    public static bool HashNewPasswords { get; set; }

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    /// <summary>The value to write to the Password column.</summary>
    public static string Store(string password) => HashNewPasswords ? Hash(password) : password;

    public static bool IsHashed(string? stored) => stored != null && HashShape.IsMatch(stored);

    public static bool Verify(string password, string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return false;
        if (!IsHashed(stored))
            return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(password), Encoding.UTF8.GetBytes(stored));

        var parts = stored.Split('.');
        if (!int.TryParse(parts[0], out var iterations)) return false;
        try
        {
            var salt = Convert.FromBase64String(parts[1]);
            var expected = Convert.FromBase64String(parts[2]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException) { return false; }
    }
}
