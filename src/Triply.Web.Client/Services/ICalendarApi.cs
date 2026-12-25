using Triply.Application;

namespace Triply.Web.Client.Services;

/// <summary>API client. The pages only depend on this interface.</summary>
public interface ICalendarApi
{
    Task<IReadOnlyList<HolidayDto>> GetHolidaysAsync(int year, CancellationToken ct = default);
    Task<IReadOnlyList<CalendarEventDto>> GetEventsAsync(int year, CancellationToken ct = default);
    Task<YearSummaryDto> GetSummaryAsync(int year, CancellationToken ct = default);

    Task<CalendarEventDto> GetEventAsync(Guid id, CancellationToken ct = default);
    Task<CalendarEventDto> CreateEventAsync(SaveCalendarEventRequest request, CancellationToken ct = default);
    Task<CalendarEventDto> UpdateEventAsync(Guid id, SaveCalendarEventRequest request, CancellationToken ct = default);
    Task DeleteEventAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<VacationSummaryDto>> GetVacationsAsync(CancellationToken ct = default);
    Task<VacationPlanDto> GetPlanAsync(Guid eventId, CancellationToken ct = default);
    Task<VacationPlanDto> SavePlanAsync(Guid eventId, VacationPlanDto plan, CancellationToken ct = default);

    Task<UserSettingsDto> GetSettingsAsync(CancellationToken ct = default);
    Task<UserSettingsDto> SaveSettingsAsync(UserSettingsDto settings, CancellationToken ct = default);

    Task<IReadOnlyList<VisitedPlaceDto>> GetVisitedPlacesAsync(CancellationToken ct = default);
    Task<VisitedPlaceDto> AddVisitedPlaceAsync(SaveVisitedPlaceRequest request, CancellationToken ct = default);
    Task DeleteVisitedPlaceAsync(Guid id, CancellationToken ct = default);

    /// <summary>The signed-in account.</summary>
    Task<AccountDto?> GetMeAsync(CancellationToken ct = default);

    Task<AccountDto> ChangeUsernameAsync(string username, CancellationToken ct = default);

    /// <summary>Who sees a trip (public or private, the people in it) and what I can do.</summary>
    Task<TripSharingDto> GetSharingAsync(Guid eventId, CancellationToken ct = default);
    Task<TripSharingDto> SetTripPublicAsync(Guid eventId, bool isPublic, CancellationToken ct = default);

    /// <summary>Adds someone to the trip by email or user name.</summary>
    Task<TripSharingDto> AddTripMemberAsync(Guid eventId, string person, bool canEdit, CancellationToken ct = default);
    Task<TripSharingDto> SetTripMemberAsync(Guid eventId, string username, bool canEdit, CancellationToken ct = default);

    /// <summary>The owner removes someone, or I leave the trip (my own user name).</summary>
    Task RemoveTripMemberAsync(Guid eventId, string username, CancellationToken ct = default);

    /// <summary>A page of the feed (public trips of everyone, newest first).</summary>
    Task<FeedPageDto> GetFeedAsync(int skip, string? username = null, CancellationToken ct = default);

    /// <summary>O perfil de alguém, ou null se não existir.</summary>
    Task<ProfileDto?> GetProfileAsync(string username, CancellationToken ct = default);

    /// <summary>Muda a minha biografia e o meu país.</summary>
    Task<AccountDto> UpdateProfileAsync(UpdateProfileRequest request, CancellationToken ct = default);

    /// <summary>Muda quem vê o meu perfil e quem me encontra.</summary>
    Task<AccountDto> UpdatePrivacyAsync(PrivacyDto privacy, CancellationToken ct = default);

    /// <summary>Muda a minha fotografia de perfil (o conteúdo do ficheiro).</summary>
    Task<AccountDto> SetAvatarAsync(Stream image, CancellationToken ct = default);
    Task<AccountDto> RemoveAvatarAsync(CancellationToken ct = default);

    /// <summary>Likes (or unlikes) a trip.</summary>
    Task<TripLikesDto> SetLikeAsync(Guid eventId, bool like, CancellationToken ct = default);

    /// <summary>All the comments on a trip, oldest first.</summary>
    Task<IReadOnlyList<TripCommentDto>> GetCommentsAsync(Guid eventId, CancellationToken ct = default);

    Task<TripCommentDto> AddCommentAsync(Guid eventId, string text, CancellationToken ct = default);
    Task DeleteCommentAsync(Guid eventId, Guid commentId, CancellationToken ct = default);

    /// <summary>Deletes the account and all its data.</summary>
    /// <summary>Volta a enviar o link de confirmação do email.</summary>
    Task SendConfirmationEmailAsync(CancellationToken ct = default);

    Task DeleteMeAsync(CancellationToken ct = default);

    Task<AccountDto> RenameMeAsync(string name, CancellationToken ct = default);
    Task ChangePasswordAsync(string current, string replacement, CancellationToken ct = default);
}

/// <summary>Error returned by the API, already with a readable message.</summary>
public sealed class ApiException(string message) : Exception(message);
