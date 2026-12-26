using Triply.Domain.Entities;
using Triply.Application;
using Triply.Application.Validation;

namespace Triply.Application.Services;

/// <summary>Public or private trips and the people added to each trip.</summary>
public interface ITripSharingService
{
    /// <summary>Who sees the trip (null if I cannot see it).</summary>
    Task<TripSharingDto?> GetAsync(Guid tripId, CancellationToken ct = default);

    /// <summary>Public or private (owner only).</summary>
    Task<SharingResult> SetPublicAsync(Guid tripId, bool isPublic, CancellationToken ct = default);

    /// <summary>Adds someone by email or user name (owner only).</summary>
    Task<SharingResult> AddMemberAsync(Guid tripId, string? person, bool canEdit, CancellationToken ct = default);

    /// <summary>"Can edit" or "view only" (owner only).</summary>
    Task<SharingResult> SetMemberAsync(Guid tripId, string username, bool canEdit, CancellationToken ct = default);

    /// <summary>The owner removes someone, or someone leaves the trip (their own user name).</summary>
    Task<SharingResult> RemoveMemberAsync(Guid tripId, string username, CancellationToken ct = default);
}

public enum SharingStatus { Ok, NotFound, Forbidden, Invalid, Conflict }

/// <summary>Result of a change: the new state, or why it was not done (message ready to show).</summary>
public sealed record SharingResult(SharingStatus Status, TripSharingDto? Sharing = null, string? Error = null)
{
    public static SharingResult NotFound { get; } = new(SharingStatus.NotFound);
    public static SharingResult OnlyOwner { get; } = new(SharingStatus.Forbidden, Error: "Só quem criou a viagem pode fazer isto.");
    public static SharingResult Invalid(string error) => new(SharingStatus.Invalid, Error: error);
}
