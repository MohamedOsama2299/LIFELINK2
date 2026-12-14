namespace LifeLink.Core.Common;

/// <summary>
/// Static ABO/Rh blood compatibility lookup table.
/// </summary>
public static class BloodCompatibility
{
    private static readonly IReadOnlyDictionary<string, (IReadOnlyList<string> CanDonateTo, IReadOnlyList<string> CanReceiveFrom)> Table =
        new Dictionary<string, (IReadOnlyList<string>, IReadOnlyList<string>)>(StringComparer.OrdinalIgnoreCase)
        {
            [BloodTypes.ONegative] = (
                BloodTypes.All,
                [BloodTypes.ONegative]),
            [BloodTypes.OPositive] = (
                [BloodTypes.OPositive, BloodTypes.APositive, BloodTypes.BPositive, BloodTypes.ABPositive],
                [BloodTypes.OPositive, BloodTypes.ONegative]),
            [BloodTypes.ANegative] = (
                [BloodTypes.APositive, BloodTypes.ANegative, BloodTypes.ABPositive, BloodTypes.ABNegative],
                [BloodTypes.ANegative, BloodTypes.ONegative]),
            [BloodTypes.APositive] = (
                [BloodTypes.APositive, BloodTypes.ABPositive],
                [BloodTypes.APositive, BloodTypes.ANegative, BloodTypes.OPositive, BloodTypes.ONegative]),
            [BloodTypes.BNegative] = (
                [BloodTypes.BPositive, BloodTypes.BNegative, BloodTypes.ABPositive, BloodTypes.ABNegative],
                [BloodTypes.BNegative, BloodTypes.ONegative]),
            [BloodTypes.BPositive] = (
                [BloodTypes.BPositive, BloodTypes.ABPositive],
                [BloodTypes.BPositive, BloodTypes.BNegative, BloodTypes.OPositive, BloodTypes.ONegative]),
            [BloodTypes.ABNegative] = (
                [BloodTypes.ABPositive, BloodTypes.ABNegative],
                [BloodTypes.ABNegative, BloodTypes.ANegative, BloodTypes.BNegative, BloodTypes.ONegative]),
            [BloodTypes.ABPositive] = (
                [BloodTypes.ABPositive],
                BloodTypes.All)
        };

    public static bool TryGetCompatibility(
        string? bloodType,
        out string normalizedBloodType,
        out IReadOnlyList<string> canDonateTo,
        out IReadOnlyList<string> canReceiveFrom)
    {
        if (BloodTypes.IsValid(bloodType))
        {
            normalizedBloodType = BloodTypes.Normalize(bloodType!);
            if (Table.TryGetValue(normalizedBloodType, out var entry))
            {
                canDonateTo = entry.CanDonateTo;
                canReceiveFrom = entry.CanReceiveFrom;
                return true;
            }
        }

        normalizedBloodType = string.Empty;
        canDonateTo = [];
        canReceiveFrom = [];
        return false;
    }

    public static bool IsRbcCompatible(string? donorBloodType, string? recipientBloodType)
    {
        if (!TryGetCompatibility(donorBloodType, out _, out var canDonateTo, out _) ||
            !BloodTypes.IsValid(recipientBloodType))
        {
            return false;
        }

        var normalizedRecipient = BloodTypes.Normalize(recipientBloodType!);
        return canDonateTo.Contains(normalizedRecipient, StringComparer.OrdinalIgnoreCase);
    }
}
