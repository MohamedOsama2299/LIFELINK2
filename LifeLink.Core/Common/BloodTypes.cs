namespace LifeLink.Core.Common;

/// <summary>
/// Blood type constants and validation helpers.
/// </summary>
public static class BloodTypes
{
    public const string APositive = "A+";
    public const string ANegative = "A-";
    public const string BPositive = "B+";
    public const string BNegative = "B-";
    public const string ABPositive = "AB+";
    public const string ABNegative = "AB-";
    public const string OPositive = "O+";
    public const string ONegative = "O-";

    public static readonly string[] All =
    [
        APositive,
        ANegative,
        BPositive,
        BNegative,
        ABPositive,
        ABNegative,
        OPositive,
        ONegative
    ];

    public static bool IsValid(string? bloodType) =>
        !string.IsNullOrWhiteSpace(bloodType) && All.Contains(bloodType.Trim().ToUpperInvariant());

    public static string Normalize(string bloodType) =>
        bloodType.Trim().ToUpperInvariant();
}
