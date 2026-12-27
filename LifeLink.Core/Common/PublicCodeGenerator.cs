using System.Security.Cryptography;

namespace LifeLink.Core.Common;

/// <summary>
/// Generates random 6-digit numeric public codes for newly created records.
/// </summary>
public static class PublicCodeGenerator
{
    /// <summary>
    /// Generates a cryptographically random 6-digit numeric string (100000–999999).
    /// </summary>
    public static string Generate() =>
        RandomNumberGenerator.GetInt32(100000, 1000000).ToString();

    /// <summary>
    /// Generates a unique 6-digit public code by checking against existing records.
    /// </summary>
    public static async Task<string> GenerateUniqueAsync(
        Func<string, Task<bool>> existsAsync,
        int maxAttempts = 10)
    {
        ArgumentNullException.ThrowIfNull(existsAsync);

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            var candidate = Generate();
            if (!await existsAsync(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Unable to generate a unique 6-digit public code after multiple attempts.");
    }
}
