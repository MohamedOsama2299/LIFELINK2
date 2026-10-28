namespace LifeLink.Core.Enums;

/// <summary>
/// Strongly-typed blood group enum representing all 8 standard blood groups.
/// </summary>
public enum BloodGroup
{
    APositive = 1,   // A+
    ANegative = 2,   // A-
    BPositive = 3,   // B+
    BNegative = 4,   // B-
    ABPositive = 5,  // AB+
    ABNegative = 6,  // AB-
    OPositive = 7,   // O+
    ONegative = 8    // O-
}

public static class BloodGroupExtensions
{
    public static string ToDisplayString(this BloodGroup bloodGroup) =>
        bloodGroup switch
        {
            BloodGroup.APositive => "A+",
            BloodGroup.ANegative => "A-",
            BloodGroup.BPositive => "B+",
            BloodGroup.BNegative => "B-",
            BloodGroup.ABPositive => "AB+",
            BloodGroup.ABNegative => "AB-",
            BloodGroup.OPositive => "O+",
            BloodGroup.ONegative => "O-",
            _ => bloodGroup.ToString()
        };

    public static BloodGroup ParseBloodGroup(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            throw new ArgumentException("Blood group input cannot be empty.", nameof(input));
        }

        var normalized = input.Trim().ToUpperInvariant()
            .Replace(" ", "")
            .Replace("_", "");

        return normalized switch
        {
            "A+" or "APOSITIVE" or "1" => BloodGroup.APositive,
            "A-" or "ANEGATIVE" or "2" => BloodGroup.ANegative,
            "B+" or "BPOSITIVE" or "3" => BloodGroup.BPositive,
            "B-" or "BNEGATIVE" or "4" => BloodGroup.BNegative,
            "AB+" or "ABPOSITIVE" or "5" => BloodGroup.ABPositive,
            "AB-" or "ABNEGATIVE" or "6" => BloodGroup.ABNegative,
            "O+" or "OPOSITIVE" or "7" => BloodGroup.OPositive,
            "O-" or "ONEGATIVE" or "8" => BloodGroup.ONegative,
            _ => throw new ArgumentException($"Invalid blood group string: '{input}'. Valid types: A+, A-, B+, B-, AB+, AB-, O+, O-.", nameof(input))
        };
    }

    public static bool TryParseBloodGroup(string? input, out BloodGroup bloodGroup)
    {
        try
        {
            bloodGroup = ParseBloodGroup(input);
            return true;
        }
        catch
        {
            bloodGroup = default;
            return false;
        }
    }
}
