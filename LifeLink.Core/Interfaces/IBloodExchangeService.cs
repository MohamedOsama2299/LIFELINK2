using LifeLink.Core.DTOs;

namespace LifeLink.Core.Interfaces;

/// <summary>
/// Service interface for processing blood replacement / exchange transactions at hospitals.
/// </summary>
public interface IBloodExchangeService
{
    Task<BloodExchangeResponseDto> ProcessBloodExchangeAsync(
        int hospitalId,
        CreateBloodExchangeDto dto,
        CancellationToken ct = default);
}

