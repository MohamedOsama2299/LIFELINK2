namespace LifeLink.Core.Enums;

/// <summary>
/// Represents biological gender of a user/donor.
/// </summary>
public enum Gender
{
    Male = 1,
    Female = 2
}

public static class GenderExtensions
{
    public static string ToDisplayString(this Gender gender) =>
        gender switch
        {
            Gender.Male => "Male",
            Gender.Female => "Female",
            _ => gender.ToString()
        };

    public static Gender ParseGender(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            throw new ArgumentException("Gender input cannot be empty.", nameof(input));
        }

        var normalized = input.Trim().ToLowerInvariant();

        return normalized switch
        {
            "male" or "m" or "1" => Gender.Male,
            "female" or "f" or "2" => Gender.Female,
            _ => throw new ArgumentException($"Invalid gender value '{input}'. Valid values are: Male, Female.", nameof(input))
        };
    }

    public static bool TryParseGender(string? input, out Gender gender)
    {
        try
        {
            gender = ParseGender(input);
            return true;
        }
        catch
        {
            gender = default;
            return false;
        }
    }
}
