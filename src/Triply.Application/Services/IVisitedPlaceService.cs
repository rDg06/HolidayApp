using Triply.Domain.Abstractions;
using Triply.Domain.Entities;
using Triply.Application;

namespace Triply.Application.Services;

/// <summary>Places you have been to, added by hand ("Where I've been" map).</summary>
public interface IVisitedPlaceService
{
    Task<IReadOnlyList<VisitedPlaceDto>> GetAllAsync(CancellationToken ct = default);
    Task<VisitedPlaceDto> AddAsync(SaveVisitedPlaceRequest request, CancellationToken ct = default);
    Task<bool> DeleteAsync(Guid id, CancellationToken ct = default);
}
