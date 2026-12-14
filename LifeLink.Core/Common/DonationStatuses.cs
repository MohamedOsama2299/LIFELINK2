namespace LifeLink.Core.Common;

/// <summary>
/// Canonical status values for <see cref="Entities.BloodDonation"/> lifecycle transitions.
/// </summary>
public static class DonationStatuses
{
    public const string Pending = "Pending";
    public const string Scheduled = "Scheduled";
    public const string InTransit = "In-Transit";
    public const string Active = "Active";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";

    public static readonly string[] ActiveStatuses =
    [
        Pending,
        Scheduled,
        InTransit,
        Active
    ];

    public static bool IsActive(string? status) =>
        !string.IsNullOrWhiteSpace(status) &&
        ActiveStatuses.Contains(status.Trim(), StringComparer.OrdinalIgnoreCase);
}
