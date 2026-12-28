using LifeLink.Core.DTOs;

namespace LifeLink.Core.Interfaces;

public interface ISosService
{
    Task<SosAlertResponseDto> TriggerSosAsync(int userId, TriggerSosDto dto, CancellationToken ct = default);
    Task<SosAlertResponseDto> GetSosStatusAsync(int sosId, int callerUserId, bool isPrivileged, CancellationToken ct = default);
    Task<SosAlertResponseDto> CancelSosAsync(int sosId, int callerUserId, bool isAdmin, CancellationToken ct = default);
}
