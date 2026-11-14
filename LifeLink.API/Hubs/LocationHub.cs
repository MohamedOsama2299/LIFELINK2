using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;

namespace LifeLink.API.Hubs;

/// <summary>
/// Alias forwarding to LifeLink.BLL.Hubs.LocationHub.
/// </summary>
[Authorize]
public class LocationHub : LifeLink.BLL.Hubs.LocationHub
{
    public LocationHub(IUnitOfWork unitOfWork) : base(unitOfWork)
    {
    }
}

