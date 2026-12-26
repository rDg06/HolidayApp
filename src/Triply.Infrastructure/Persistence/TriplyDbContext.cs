using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Triply.Domain.Abstractions;
using Triply.Domain.Entities;
using Triply.Infrastructure.Identity;

namespace Triply.Infrastructure.Persistence;

/// <summary>
/// A base de dados do Triply (PostgreSQL). Inclui as tabelas do ASP.NET Core Identity
/// (AspNetUsers e as restantes) e as tabelas da aplicação.
/// </summary>
public sealed class TriplyDbContext(DbContextOptions<TriplyDbContext> options, ICurrentUser currentUser)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options), IDataProtectionKeyContext
{
    /// <summary>
    /// Chaves que cifram os cookies de sessão. Ficam na base de dados para as sessões
    /// sobreviverem a reinícios e funcionarem com várias instâncias da API.
    /// </summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    /// <summary>Usado pelos filtros globais: cada utilizador só vê os seus dados.</summary>
    public Guid CurrentUserId => currentUser.UserId;

    /// <summary>Entradas do calendário que não são viagens.</summary>
    public DbSet<CalendarEvent> Events => Set<CalendarEvent>();
    public DbSet<Trip> Trips => Set<Trip>();
    public DbSet<UserSettings> UserSettings => Set<UserSettings>();
    public DbSet<VacationPlan> VacationPlans => Set<VacationPlan>();
    public DbSet<VisitedPlace> VisitedPlaces => Set<VisitedPlace>();

    /// <summary>
    /// Pessoas adicionadas a viagens. Não tem filtro por utilizador, porque o dono e o membro
    /// precisam de ver a linha (o acesso é verificado em <see cref="Services.TripAccess"/>).
    /// </summary>
    public DbSet<TripMember> TripMembers => Set<TripMember>();

    /// <summary>O itinerário. Sem filtro por utilizador, tal como <see cref="TripMembers"/>.</summary>
    public DbSet<TripDay> TripDays => Set<TripDay>();
    public DbSet<TripActivity> TripActivities => Set<TripActivity>();
    public DbSet<TripAccommodation> TripAccommodations => Set<TripAccommodation>();
    public DbSet<TripBooking> TripBookings => Set<TripBooking>();
    public DbSet<TripTask> TripTasks => Set<TripTask>();
    public DbSet<TripPayment> TripPayments => Set<TripPayment>();
    public DbSet<TripExpense> TripExpenses => Set<TripExpense>();
    public DbSet<TripBudget> TripBudgets => Set<TripBudget>();

    /// <summary>
    /// Gostos e comentários nas viagens. Não têm filtro por utilizador, porque quem vê a viagem
    /// também os vê.
    /// </summary>
    public DbSet<TripLike> TripLikes => Set<TripLike>();
    public DbSet<TripComment> TripComments => Set<TripComment>();

    /// <summary>
    /// Publicações e o que lhes pertence. Sem filtro por utilizador: quem as pode ver é decidido em
    /// <see cref="Services.TripAccess.VisiblePosts"/>.
    /// </summary>
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<PostMedia> PostMedia => Set<PostMedia>();
    public DbSet<PostLike> PostLikes => Set<PostLike>();
    public DbSet<PostComment> PostComments => Set<PostComment>();

    /// <summary>Quem segue quem, incluindo os pedidos por aceitar.</summary>
    public DbSet<Follow> Follows => Set<Follow>();

    /// <summary>O que cada pessoa guardou para ver mais tarde.</summary>
    public DbSet<SavedPost> SavedPosts => Set<SavedPost>();
    public DbSet<SavedTrip> SavedTrips => Set<SavedTrip>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Primeiro as tabelas do Identity, depois as configurações da aplicação
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(TriplyDbContext).Assembly);

        // Isolamento por utilizador, aplicado automaticamente a todas as consultas
        modelBuilder.Entity<CalendarEvent>().HasQueryFilter(e => e.UserId == CurrentUserId);
        modelBuilder.Entity<Trip>().HasQueryFilter(t => t.UserId == CurrentUserId);
        modelBuilder.Entity<UserSettings>().HasQueryFilter(s => s.UserId == CurrentUserId);
        modelBuilder.Entity<VacationPlan>().HasQueryFilter(p => p.UserId == CurrentUserId);
        modelBuilder.Entity<VisitedPlace>().HasQueryFilter(p => p.UserId == CurrentUserId);
    }
}
