using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Triply.Application.Validation;
using Triply.Domain.Entities;
using Triply.Infrastructure.Identity;

namespace Triply.Infrastructure.Persistence;

// Configuração Fluent API de cada tabela.
//
// Política de eliminação: apagar uma conta apaga os dados dessa conta (RGPD), por isso todas as
// tabelas com UserId têm uma foreign key para AspNetUsers com cascade. Apagar uma viagem apaga
// o plano, os membros, os gostos e os comentários dessa viagem. Não há outros cascades.

internal sealed class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public void Configure(EntityTypeBuilder<AppUser> builder)
    {
        // O Identity já define a tabela AspNetUsers e os índices únicos de email e username
        builder.Property(u => u.DisplayName).IsRequired().HasMaxLength(AccountValidator.NameMaxLength);
        builder.Property(u => u.Bio).HasMaxLength(AccountValidator.BioMaxLength);
        builder.Property(u => u.AvatarUrl).HasMaxLength(500);
        builder.Property(u => u.CountryCode).HasMaxLength(2).IsFixedLength();
        builder.Property(u => u.UserName).HasMaxLength(AccountValidator.UsernameMaxLength);
        builder.Property(u => u.NormalizedUserName).HasMaxLength(AccountValidator.UsernameMaxLength);
        builder.Property(u => u.Email).HasMaxLength(AccountValidator.EmailMaxLength);
        builder.Property(u => u.NormalizedEmail).HasMaxLength(AccountValidator.EmailMaxLength);

        // O índice de email do Identity não é único: este é, para garantir um email por conta
        builder.HasIndex(u => u.NormalizedEmail).IsUnique().HasDatabaseName("IX_AspNetUsers_NormalizedEmail_Unique");
    }
}

internal sealed class CalendarEventConfiguration : IEntityTypeConfiguration<CalendarEvent>
{
    public void Configure(EntityTypeBuilder<CalendarEvent> builder)
    {
        builder.ToTable("Events", t =>
        {
            t.HasCheckConstraint("CK_Events_Dates", "\"EndDate\" >= \"StartDate\"");
            t.HasCheckConstraint("CK_Events_NotATrip", "\"Type\" <> 'Vacation'"); // as férias estão em Trips
        });
        builder.HasKey(e => e.Id);

        builder.Property(e => e.Title).IsRequired().HasMaxLength(CalendarEventValidator.TitleMaxLength);
        builder.Property(e => e.Notes).HasMaxLength(CalendarEventValidator.NotesMaxLength);
        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(20);

        builder.HasOne<AppUser>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);

        // Consulta típica: as entradas deste utilizador neste intervalo de datas
        builder.HasIndex(e => new { e.UserId, e.StartDate, e.EndDate });
    }
}

internal sealed class TripConfiguration : IEntityTypeConfiguration<Trip>
{
    public void Configure(EntityTypeBuilder<Trip> builder)
    {
        builder.ToTable("Trips", t => t.HasCheckConstraint("CK_Trips_Dates", "\"EndDate\" >= \"StartDate\""));
        builder.HasKey(t => t.Id);

        builder.Property(t => t.Title).IsRequired().HasMaxLength(CalendarEventValidator.TitleMaxLength);
        builder.Property(t => t.Destination).HasMaxLength(TripValidator.DestinationMaxLength);
        builder.Property(t => t.CountryCode).HasMaxLength(2).IsFixedLength();
        builder.Property(t => t.Currency).IsRequired().HasMaxLength(3).IsFixedLength();
        builder.Property(t => t.Description).HasMaxLength(TripValidator.DescriptionMaxLength);
        builder.Property(t => t.Notes).HasMaxLength(CalendarEventValidator.NotesMaxLength);
        builder.Property(t => t.CoverKey).HasMaxLength(200);
        builder.Property(t => t.CoverThumbnailKey).HasMaxLength(200);
        builder.Property(t => t.Landscape).HasConversion<string>().HasMaxLength(20);

        // Cada pedido da imagem procura a viagem pela chave do ficheiro
        builder.HasIndex(t => t.CoverKey).IsUnique();
        builder.HasIndex(t => t.CoverThumbnailKey).IsUnique();

        builder.HasOne<AppUser>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);

        // O calendário e "As minhas viagens"
        builder.HasIndex(t => new { t.UserId, t.StartDate, t.EndDate });

        // O feed: viagens públicas de toda a gente, das mais recentes para as mais antigas
        builder.HasIndex(t => new { t.IsPublic, t.PublishedAtUtc });
    }
}

internal sealed class TripDayConfiguration : IEntityTypeConfiguration<TripDay>
{
    public void Configure(EntityTypeBuilder<TripDay> builder)
    {
        builder.ToTable("TripDays");
        builder.HasKey(d => d.Id);
        builder.HasIndex(d => new { d.TripId, d.Date }).IsUnique();

        builder.Property(d => d.Place).HasMaxLength(VacationPlanValidator.ShortTextMaxLength);
        builder.Property(d => d.Notes).HasMaxLength(VacationPlanValidator.DayNotesMaxLength);

        builder.HasOne<Trip>().WithMany().HasForeignKey(d => d.TripId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class TripActivityConfiguration : IEntityTypeConfiguration<TripActivity>
{
    public void Configure(EntityTypeBuilder<TripActivity> builder)
    {
        builder.ToTable("TripActivities", t =>
        {
            t.HasCheckConstraint("CK_TripActivities_Location", "(\"Latitude\" IS NULL) = (\"Longitude\" IS NULL)");
            t.HasCheckConstraint("CK_TripActivities_Times", "\"EndTime\" IS NULL OR \"StartTime\" IS NOT NULL");
            t.HasCheckConstraint("CK_TripActivities_NotLodging", "\"Kind\" <> 'Lodging'");
        });
        builder.HasKey(a => a.Id);
        builder.HasIndex(a => new { a.TripId, a.SortOrder });

        builder.Property(a => a.Title).IsRequired().HasMaxLength(VacationPlanValidator.ShortTextMaxLength);
        builder.Property(a => a.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.Notes).HasMaxLength(VacationPlanValidator.NotesMaxLength);
        builder.Property(a => a.Url).HasMaxLength(VacationPlanValidator.UrlMaxLength);

        builder.HasOne<Trip>().WithMany().HasForeignKey(a => a.TripId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class TripAccommodationConfiguration : IEntityTypeConfiguration<TripAccommodation>
{
    public void Configure(EntityTypeBuilder<TripAccommodation> builder)
    {
        builder.ToTable("TripAccommodations", t =>
        {
            t.HasCheckConstraint("CK_TripAccommodations_Location", "(\"Latitude\" IS NULL) = (\"Longitude\" IS NULL)");
            t.HasCheckConstraint("CK_TripAccommodations_Stay", "(\"CheckIn\" IS NULL) = (\"CheckOut\" IS NULL) AND \"CheckOut\" >= \"CheckIn\"");
        });
        builder.HasKey(a => a.Id);
        builder.HasIndex(a => new { a.TripId, a.SortOrder });

        builder.Property(a => a.Name).IsRequired().HasMaxLength(VacationPlanValidator.ShortTextMaxLength);
        builder.Property(a => a.Address).HasMaxLength(VacationPlanValidator.AddressMaxLength);
        builder.Property(a => a.Reference).HasMaxLength(VacationPlanValidator.ReferenceMaxLength);
        builder.Property(a => a.Url).HasMaxLength(VacationPlanValidator.UrlMaxLength);
        builder.Property(a => a.Notes).HasMaxLength(VacationPlanValidator.LodgingNotesMaxLength);
        builder.Property(a => a.Price).HasPrecision(12, 2);
        builder.Property(a => a.SplitBetween).HasDefaultValueSql("'{}'");

        builder.HasOne<Trip>().WithMany().HasForeignKey(a => a.TripId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class TripBookingConfiguration : IEntityTypeConfiguration<TripBooking>
{
    public void Configure(EntityTypeBuilder<TripBooking> builder)
    {
        builder.ToTable("TripBookings");
        builder.HasKey(b => b.Id);
        builder.HasIndex(b => new { b.TripId, b.SortOrder });

        builder.Property(b => b.Type).HasConversion<string>().HasMaxLength(20);
        builder.Property(b => b.Name).IsRequired().HasMaxLength(VacationPlanValidator.ShortTextMaxLength);
        builder.Property(b => b.Reference).HasMaxLength(VacationPlanValidator.ReferenceMaxLength);
        builder.Property(b => b.Url).HasMaxLength(VacationPlanValidator.UrlMaxLength);
        builder.Property(b => b.Notes).HasMaxLength(VacationPlanValidator.NotesMaxLength);
        builder.Property(b => b.Price).HasPrecision(12, 2);
        builder.Property(b => b.SplitBetween).HasDefaultValueSql("'{}'");

        builder.HasOne<Trip>().WithMany().HasForeignKey(b => b.TripId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class TripTaskConfiguration : IEntityTypeConfiguration<TripTask>
{
    public void Configure(EntityTypeBuilder<TripTask> builder)
    {
        builder.ToTable("TripTasks");
        builder.HasKey(t => t.Id);
        builder.HasIndex(t => new { t.TripId, t.SortOrder });
        builder.Property(t => t.Text).IsRequired().HasMaxLength(VacationPlanValidator.TaskMaxLength);

        builder.HasOne<Trip>().WithMany().HasForeignKey(t => t.TripId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(t => t.AssignedToId).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class TripPaymentConfiguration : IEntityTypeConfiguration<TripPayment>
{
    public void Configure(EntityTypeBuilder<TripPayment> builder)
    {
        builder.ToTable("TripPayments", t =>
        {
            t.HasCheckConstraint("CK_TripPayments_Amount", "\"Amount\" > 0");
            t.HasCheckConstraint("CK_TripPayments_People", "\"FromId\" <> \"ToId\"");
        });
        builder.HasKey(p => p.Id);
        builder.HasIndex(p => p.TripId);
        builder.Property(p => p.Amount).HasPrecision(14, 2);

        builder.HasOne<Trip>().WithMany().HasForeignKey(p => p.TripId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(p => p.CreatedById).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class TripExpenseConfiguration : IEntityTypeConfiguration<TripExpense>
{
    public void Configure(EntityTypeBuilder<TripExpense> builder)
    {
        builder.ToTable("TripExpenses", t =>
        {
            t.HasCheckConstraint("CK_TripExpenses_Amount", "\"Amount\" > 0");
            t.HasCheckConstraint("CK_TripExpenses_Rate", "\"Rate\" > 0");
        });
        builder.HasKey(e => e.Id);
        builder.HasIndex(e => new { e.TripId, e.Date });

        builder.Property(e => e.Category).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Description).HasMaxLength(VacationPlanValidator.ShortTextMaxLength);
        builder.Property(e => e.Amount).HasPrecision(14, 2);
        builder.Property(e => e.Currency).IsRequired().HasMaxLength(3);
        builder.Property(e => e.SplitBetween).HasDefaultValueSql("'{}'");
        builder.Property(e => e.Rate).HasPrecision(18, ExpenseValidator.RateDecimals);

        builder.HasOne<Trip>().WithMany().HasForeignKey(e => e.TripId).OnDelete(DeleteBehavior.Cascade);

        // A despesa é da viagem: fica, mesmo que a conta de quem a registou seja apagada
        builder.HasOne<AppUser>().WithMany().HasForeignKey(e => e.CreatedById).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class TripBudgetConfiguration : IEntityTypeConfiguration<TripBudget>
{
    public void Configure(EntityTypeBuilder<TripBudget> builder)
    {
        builder.ToTable("TripBudgets", t => t.HasCheckConstraint("CK_TripBudgets_Amount", "\"Amount\" >= 0"));
        builder.HasKey(b => new { b.TripId, b.Category });

        builder.Property(b => b.Category).HasConversion<string>().HasMaxLength(20);
        builder.Property(b => b.Amount).HasPrecision(14, 2);
        builder.Property(b => b.Notes).HasMaxLength(ExpenseValidator.NotesMaxLength);

        builder.HasOne<Trip>().WithMany().HasForeignKey(b => b.TripId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class VacationPlanConfiguration : IEntityTypeConfiguration<VacationPlan>
{
    public void Configure(EntityTypeBuilder<VacationPlan> builder)
    {
        builder.ToTable("VacationPlans");
        builder.HasKey(p => p.TripId);

        builder.Property(p => p.RouteMode).HasConversion<string>().HasMaxLength(20);

        // Apagar a viagem apaga o plano
        builder.HasOne<Trip>()
            .WithOne()
            .HasForeignKey<VacationPlan>(p => p.TripId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<AppUser>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class UserSettingsConfiguration : IEntityTypeConfiguration<UserSettings>
{
    public void Configure(EntityTypeBuilder<UserSettings> builder)
    {
        builder.ToTable("UserSettings");
        builder.HasKey(s => s.UserId);

        builder.Property(s => s.MunicipalHolidayName).HasMaxLength(SettingsValidator.MunicipalNameMaxLength);

        builder.HasOne<AppUser>().WithOne().HasForeignKey<UserSettings>(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class VisitedPlaceConfiguration : IEntityTypeConfiguration<VisitedPlace>
{
    public void Configure(EntityTypeBuilder<VisitedPlace> builder)
    {
        builder.ToTable("VisitedPlaces");
        builder.HasKey(p => p.Id);

        builder.Property(p => p.Name).IsRequired().HasMaxLength(VisitedPlaceValidator.NameMaxLength);
        builder.Property(p => p.Country).HasMaxLength(VisitedPlaceValidator.CountryMaxLength);

        builder.HasOne<AppUser>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(p => new { p.UserId, p.Year });
    }
}

internal sealed class TripMemberConfiguration : IEntityTypeConfiguration<TripMember>
{
    public void Configure(EntityTypeBuilder<TripMember> builder)
    {
        builder.ToTable("TripMembers");
        builder.HasKey(m => new { m.TripId, m.UserId });

        // "Viagens a que fui adicionado"
        builder.HasIndex(m => m.UserId);

        // Apagar a viagem tira as pessoas dela
        builder.HasOne<Trip>().WithMany().HasForeignKey(m => m.TripId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class TripLikeConfiguration : IEntityTypeConfiguration<TripLike>
{
    public void Configure(EntityTypeBuilder<TripLike> builder)
    {
        builder.ToTable("TripLikes");
        builder.HasKey(l => new { l.TripId, l.UserId });
        builder.HasIndex(l => l.UserId);

        // Apagar a viagem apaga os gostos dela
        builder.HasOne<Trip>().WithMany().HasForeignKey(l => l.TripId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class TripCommentConfiguration : IEntityTypeConfiguration<TripComment>
{
    public void Configure(EntityTypeBuilder<TripComment> builder)
    {
        builder.ToTable("TripComments");
        builder.HasKey(c => c.Id);

        builder.Property(c => c.Text).IsRequired().HasMaxLength(CommentValidator.TextMaxLength);

        // Os comentários de uma viagem por ordem, e "os meus comentários" (exportar e apagar a conta)
        builder.HasIndex(c => new { c.TripId, c.CreatedAtUtc });
        builder.HasIndex(c => c.UserId);

        // Apagar a viagem apaga os comentários dela
        builder.HasOne<Trip>().WithMany().HasForeignKey(c => c.TripId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PostConfiguration : IEntityTypeConfiguration<Post>
{
    public void Configure(EntityTypeBuilder<Post> builder)
    {
        builder.ToTable("Posts");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Caption).HasMaxLength(PostRules.CaptionMaxLength);

        // O feed (de toda a gente) e o perfil (de uma pessoa), das mais recentes para as mais antigas
        builder.HasIndex(p => p.CreatedAtUtc);
        builder.HasIndex(p => new { p.UserId, p.CreatedAtUtc });

        builder.HasOne<AppUser>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);

        // Apagar a viagem não apaga a publicação: só deixa de a mencionar
        builder.HasOne<Trip>().WithMany().HasForeignKey(p => p.TripId).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class PostMediaConfiguration : IEntityTypeConfiguration<PostMedia>
{
    public void Configure(EntityTypeBuilder<PostMedia> builder)
    {
        builder.ToTable("PostMedia");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.StorageKey).IsRequired().HasMaxLength(200);
        builder.Property(m => m.ThumbnailKey).IsRequired().HasMaxLength(200);

        // Uma fotografia só entra numa publicação: se duas a quiserem ao mesmo tempo, a segunda falha
        builder.Property(m => m.PostId).IsConcurrencyToken();

        // Cada pedido de um ficheiro procura-o pela chave, para verificar o acesso
        builder.HasIndex(m => m.StorageKey).IsUnique();
        builder.HasIndex(m => m.ThumbnailKey).IsUnique();
        builder.HasIndex(m => new { m.PostId, m.SortOrder });
        builder.HasIndex(m => m.UserId);

        builder.HasOne<Post>().WithMany().HasForeignKey(m => m.PostId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PostLikeConfiguration : IEntityTypeConfiguration<PostLike>
{
    public void Configure(EntityTypeBuilder<PostLike> builder)
    {
        builder.ToTable("PostLikes");
        builder.HasKey(l => new { l.PostId, l.UserId });
        builder.HasIndex(l => l.UserId);
        builder.HasOne<Post>().WithMany().HasForeignKey(l => l.PostId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PostCommentConfiguration : IEntityTypeConfiguration<PostComment>
{
    public void Configure(EntityTypeBuilder<PostComment> builder)
    {
        builder.ToTable("PostComments");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Text).IsRequired().HasMaxLength(CommentValidator.TextMaxLength);
        builder.HasIndex(c => new { c.PostId, c.CreatedAtUtc });
        builder.HasIndex(c => c.UserId);
        builder.HasOne<Post>().WithMany().HasForeignKey(c => c.PostId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class FollowConfiguration : IEntityTypeConfiguration<Follow>
{
    public void Configure(EntityTypeBuilder<Follow> builder)
    {
        builder.ToTable("Follows", t => t.HasCheckConstraint("CK_Follows_NotSelf", "\"FollowerId\" <> \"FollowingId\""));
        builder.HasKey(f => new { f.FollowerId, f.FollowingId });

        // Os seguidores de alguém e os pedidos que tem por responder
        builder.HasIndex(f => new { f.FollowingId, f.IsApproved, f.CreatedAtUtc });

        builder.HasOne<AppUser>().WithMany().HasForeignKey(f => f.FollowerId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(f => f.FollowingId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SavedPostConfiguration : IEntityTypeConfiguration<SavedPost>
{
    public void Configure(EntityTypeBuilder<SavedPost> builder)
    {
        builder.ToTable("SavedPosts");
        builder.HasKey(s => new { s.UserId, s.PostId });
        builder.HasIndex(s => s.PostId);
        builder.HasOne<Post>().WithMany().HasForeignKey(s => s.PostId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SavedTripConfiguration : IEntityTypeConfiguration<SavedTrip>
{
    public void Configure(EntityTypeBuilder<SavedTrip> builder)
    {
        builder.ToTable("SavedTrips");
        builder.HasKey(s => new { s.UserId, s.TripId });
        builder.HasIndex(s => s.TripId);
        builder.HasOne<Trip>().WithMany().HasForeignKey(s => s.TripId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<AppUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
