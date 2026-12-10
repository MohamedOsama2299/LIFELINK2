namespace LifeLink.Core.DTOs;

/// <summary>
/// Aggregated, hospital-scoped dashboard payload.
/// One call returns the stock picture, the low-stock alerts, the batches expiring soon,
/// and today's appointment slots for a single hospital.
/// </summary>
public record HospitalDashboardSummaryDto(
    int HospitalId,
    string HospitalName,
    int TotalUnitsAvailable,
    int LowStockAlertsCount,
    int LowStockThreshold,
    int ExpiringWithinDays,
    int ExpiringBatchesCount,
    int ExpiringUnitsCount,
    int TodaysAppointmentsCount,
    int TodaysBookedAppointmentsCount,
    IReadOnlyList<BloodInventoryDto> Stocks,
    IReadOnlyList<LowStockAlertDto> LowStockAlerts,
    IReadOnlyList<BloodBatchDto> ExpiringBatches,
    IReadOnlyList<HospitalAppointmentDto> TodaysAppointments
);

/// <summary>
/// A single appointment slot scheduled for today, as shown on the hospital dashboard.
/// </summary>
public record HospitalAppointmentDto(
    int SlotId,
    DateTime SlotStartUtc,
    DateTime SlotEndUtc,
    bool IsBooked,
    string? DonorName,
    string? DonorPhone
);
