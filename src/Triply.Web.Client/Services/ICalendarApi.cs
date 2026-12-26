using Triply.Application;

namespace Triply.Web.Client.Services;

/// <summary>API client. The pages only depend on this interface.</summary>
public interface ICalendarApi
{
    Task<IReadOnlyList<HolidayDto>> GetHolidaysAsync(int year, CancellationToken ct = default);
    Task<IReadOnlyList<CalendarEventDto>> GetEventsAsync(int year, CancellationToken ct = default);
    Task<YearSummaryDto> GetSummaryAsync(int year, CancellationToken ct = default);

    Task<CalendarEventDto> CreateEventAsync(SaveCalendarEventRequest request, CancellationToken ct = default);
    Task<CalendarEventDto> UpdateEventAsync(Guid id, SaveCalendarEventRequest request, CancellationToken ct = default);
    Task DeleteEventAsync(Guid id, CancellationToken ct = default);

    /// <summary>Os dados de uma viagem que posso ver.</summary>
    Task<TripDto> GetTripAsync(Guid id, CancellationToken ct = default);
    Task<TripDto> CreateTripAsync(SaveTripRequest request, CancellationToken ct = default);
    Task<TripDto> UpdateTripAsync(Guid id, SaveTripRequest request, CancellationToken ct = default);
    Task DeleteTripAsync(Guid id, CancellationToken ct = default);

    /// <summary>Envia a fotografia de capa. Devolve a viagem com o endereço dela.</summary>
    Task<TripDto> SetTripCoverAsync(Guid id, Stream image, CancellationToken ct = default);
    Task<TripDto> RemoveTripCoverAsync(Guid id, CancellationToken ct = default);
    Task<TripDto> SetTripLandscapeAsync(Guid id, Landscape? landscape, CancellationToken ct = default);

    /// <summary>As minhas viagens e aquelas a que me adicionaram.</summary>
    Task<IReadOnlyList<VacationSummaryDto>> GetVacationsAsync(CancellationToken ct = default);
    Task<VacationPlanDto> GetPlanAsync(Guid tripId, CancellationToken ct = default);
    Task<VacationPlanDto> SavePlanAsync(Guid tripId, VacationPlanDto plan, CancellationToken ct = default);

    // As despesas e o orçamento: cada alteração grava-se logo e devolve tudo atualizado
    Task<TripExpensesDto> GetExpensesAsync(Guid tripId, CancellationToken ct = default);
    Task<TripExpensesDto> AddExpenseAsync(Guid tripId, SaveExpenseRequest request, CancellationToken ct = default);
    Task<TripExpensesDto> UpdateExpenseAsync(Guid tripId, Guid expenseId, SaveExpenseRequest request, CancellationToken ct = default);
    Task<TripExpensesDto> DeleteExpenseAsync(Guid tripId, Guid expenseId, CancellationToken ct = default);
    Task<TripExpensesDto> FillRatesAsync(Guid tripId, CancellationToken ct = default);

    /// <summary>A taxa de referência desse dia, ou null se não se conseguir saber.</summary>
    Task<ExchangeRateDto?> GetExchangeRateAsync(string from, string to, DateOnly? date, CancellationToken ct = default);
    Task<TripExpensesDto> AddPaymentAsync(Guid tripId, SavePaymentRequest request, CancellationToken ct = default);
    Task<TripExpensesDto> DeletePaymentAsync(Guid tripId, Guid paymentId, CancellationToken ct = default);
    Task<TripExpensesDto> SetBudgetAsync(Guid tripId, ExpenseCategory category, SaveBudgetRequest request, CancellationToken ct = default);

    Task<UserSettingsDto> GetSettingsAsync(CancellationToken ct = default);
    Task<UserSettingsDto> SaveSettingsAsync(UserSettingsDto settings, CancellationToken ct = default);

    Task<IReadOnlyList<VisitedPlaceDto>> GetVisitedPlacesAsync(CancellationToken ct = default);
    Task<VisitedPlaceDto> AddVisitedPlaceAsync(SaveVisitedPlaceRequest request, CancellationToken ct = default);
    Task DeleteVisitedPlaceAsync(Guid id, CancellationToken ct = default);

    /// <summary>The signed-in account.</summary>
    Task<AccountDto?> GetMeAsync(CancellationToken ct = default);

    Task<AccountDto> ChangeUsernameAsync(string username, CancellationToken ct = default);

    /// <summary>Who sees a trip (public or private, the people in it) and what I can do.</summary>
    Task<TripSharingDto> GetSharingAsync(Guid tripId, CancellationToken ct = default);
    Task<TripSharingDto> SetTripPublicAsync(Guid tripId, bool isPublic, CancellationToken ct = default);

    /// <summary>Adds someone to the trip by email or user name.</summary>
    Task<TripSharingDto> AddTripMemberAsync(Guid tripId, string person, bool canEdit, CancellationToken ct = default);
    Task<TripSharingDto> SetTripMemberAsync(Guid tripId, string username, bool canEdit, CancellationToken ct = default);

    /// <summary>The owner removes someone, or I leave the trip (my own user name).</summary>
    Task RemoveTripMemberAsync(Guid tripId, string username, CancellationToken ct = default);

    /// <summary>A page of the feed (public trips of everyone, newest first).</summary>
    Task<FeedPageDto> GetFeedAsync(int skip, string? username = null, bool following = false, CancellationToken ct = default);

    /// <summary>O perfil de alguém, ou null se não existir.</summary>
    Task<ProfileDto?> GetProfileAsync(string username, CancellationToken ct = default);

    /// <summary>Segue alguém (ou pede para seguir, se o perfil for privado), ou deixa de seguir.</summary>
    Task<FollowDto> SetFollowAsync(string username, bool follow, CancellationToken ct = default);

    Task<PeoplePageDto> GetFollowersAsync(string username, int skip, CancellationToken ct = default);
    Task<PeoplePageDto> GetFollowingAsync(string username, int skip, CancellationToken ct = default);

    /// <summary>Quem pediu para me seguir e espera resposta.</summary>
    Task<PeoplePageDto> GetFollowRequestsAsync(int skip, CancellationToken ct = default);
    Task AcceptFollowerAsync(string username, CancellationToken ct = default);

    /// <summary>Recusa um pedido, ou tira alguém dos meus seguidores.</summary>
    Task RemoveFollowerAsync(string username, CancellationToken ct = default);

    /// <summary>Muda a minha biografia e o meu país.</summary>
    Task<AccountDto> UpdateProfileAsync(UpdateProfileRequest request, CancellationToken ct = default);

    /// <summary>Muda quem vê o meu perfil e quem me encontra.</summary>
    Task<AccountDto> UpdatePrivacyAsync(PrivacyDto privacy, CancellationToken ct = default);

    /// <summary>Muda a minha fotografia de perfil (o conteúdo do ficheiro).</summary>
    Task<AccountDto> SetAvatarAsync(Stream image, CancellationToken ct = default);
    Task<AccountDto> RemoveAvatarAsync(CancellationToken ct = default);

    /// <summary>O que guardei para ver mais tarde.</summary>
    Task<FeedPageDto> GetSavedAsync(int skip, CancellationToken ct = default);

    /// <summary>Guarda, ou deixa de guardar.</summary>
    Task SetSavedAsync(FeedKind kind, Guid id, bool saved, CancellationToken ct = default);

    /// <summary>Dá ou retira o meu gosto.</summary>
    Task<LikesDto> SetLikeAsync(FeedKind kind, Guid id, bool like, CancellationToken ct = default);

    /// <summary>Todos os comentários, do mais antigo para o mais recente.</summary>
    Task<IReadOnlyList<CommentDto>> GetCommentsAsync(FeedKind kind, Guid id, CancellationToken ct = default);

    Task<CommentDto> AddCommentAsync(FeedKind kind, Guid id, string text, CancellationToken ct = default);
    Task DeleteCommentAsync(FeedKind kind, Guid id, Guid commentId, CancellationToken ct = default);

    /// <summary>Envia uma fotografia para uma publicação que ainda não foi feita.</summary>
    Task<PhotoDto> UploadPhotoAsync(Stream image, CancellationToken ct = default);

    /// <summary>Desiste de uma fotografia enviada e ainda não publicada.</summary>
    Task DeletePhotoDraftAsync(Guid id, CancellationToken ct = default);

    Task<PostDto> CreatePostAsync(CreatePostRequest request, CancellationToken ct = default);

    /// <summary>Uma publicação, ou null se não existir ou se eu não a puder ver.</summary>
    Task<PostDto?> GetPostAsync(Guid id, CancellationToken ct = default);
    Task DeletePostAsync(Guid id, CancellationToken ct = default);

    /// <summary>Volta a enviar o link de confirmação do email.</summary>
    Task SendConfirmationEmailAsync(CancellationToken ct = default);

    /// <summary>Apaga a conta e todos os dados dela.</summary>
    Task DeleteMeAsync(CancellationToken ct = default);

    Task<AccountDto> RenameMeAsync(string name, CancellationToken ct = default);
    Task ChangePasswordAsync(string current, string replacement, CancellationToken ct = default);
}

/// <summary>Error returned by the API, already with a readable message.</summary>
public sealed class ApiException(string message) : Exception(message);

/// <summary>As entradas do feed que recebem gostos e comentários.</summary>
public enum FeedKind { Trip, Post }
