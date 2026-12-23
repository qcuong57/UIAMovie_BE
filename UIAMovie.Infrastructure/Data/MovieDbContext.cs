using UIAMovie.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;

namespace UIAMovie.Infrastructure.Data;

public class MovieDbContext : DbContext, IDataProtectionKeyContext
{
    public MovieDbContext(DbContextOptions<MovieDbContext> options)
        : base(options)
    {
    }

    // ── DbSets ───────────────────────────────────────────────────────────────
    public DbSet<User> Users { get; set; }
    public DbSet<UserSession> UserSessions { get; set; }
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationRead> NotificationReads => Set<NotificationRead>();
    public DbSet<Movie> Movies { get; set; }
    public DbSet<MovieVideo> MovieVideos { get; set; }
    public DbSet<MovieImage> MovieImages { get; set; }

    public DbSet<Genre> Genres { get; set; }
    public DbSet<MovieGenre> MovieGenres { get; set; }

    public DbSet<Person> Persons { get; set; }
    public DbSet<PersonImage> PersonImages { get; set; }
    public DbSet<MovieCast> MovieCasts { get; set; }
    public DbSet<MovieDirector> MovieDirectors { get; set; }

    public DbSet<Favorite> Favorites { get; set; }

    public DbSet<WatchHistory> WatchHistories { get; set; }

    // ── View counting (chuẩn Netflix) — tách biệt với WatchHistory ──
    public DbSet<MovieViewSession> MovieViewSessions { get; set; }
    public DbSet<TvShowViewSession> TvShowViewSessions { get; set; }
    public DbSet<RatingReview> RatingReviews { get; set; }
    public DbSet<ReviewReply> ReviewReplies { get; set; }

    public DbSet<TvShow> TvShows { get; set; }
    public DbSet<Season> Seasons { get; set; }
    public DbSet<Episode> Episodes { get; set; }
    public DbSet<TvShowGenre> TvShowGenres { get; set; }
    public DbSet<TvShowCast> TvShowCasts { get; set; }
    public DbSet<TvShowDirector> TvShowDirectors { get; set; }
    public DbSet<TvShowImage> TvShowImages { get; set; }
    public DbSet<TvShowVideo> TvShowVideos { get; set; }
    public DbSet<TvShowFavorite> TvShowFavorites { get; set; }

    public DbSet<UserSubscription> UserSubscriptions { get; set; }
    public DbSet<PaymentOrder> PaymentOrders { get; set; }
    public DbSet<SubscriptionPlan> SubscriptionPlans { get; set; }
    public DbSet<MovieSubtitle> MovieSubtitles { get; set; }
    public DbSet<EpisodeSubtitle> EpisodeSubtitles { get; set; }

    public DbSet<Advertisement> Advertisements { get; set; }
    public DbSet<Banner> Banners { get; set; }
    public DbSet<BannerEvent> BannerEvents { get; set; }
    public DbSet<GlobalAdSlot> GlobalAdSlots { get; set; }
    public DbSet<AdContentOverride> AdContentOverrides { get; set; }

    public DbSet<HomeSection> HomeSections { get; set; }
    public DbSet<HomeSectionItem> HomeSectionItems { get; set; }
    public DbSet<PlaybackTelemetryEvent> PlaybackTelemetryEvents { get; set; }
    public DbSet<OutboxMessage> OutboxMessages { get; set; }
    public DbSet<ProcessedViewEvent> ProcessedViewEvents { get; set; }
    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; }
    public DbSet<EmailDeliveryJob> EmailDeliveryJobs { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // ── User ─────────────────────────────────────────────────────────────
        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.Email).IsUnique();
            entity.HasIndex(e => e.Username).IsUnique();
            entity.Property(e => e.SubscriptionType).HasDefaultValue("free");
            entity.Property(e => e.Role).HasDefaultValue("User");
        });

        modelBuilder.Entity<UserSession>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasOne(e => e.User)
                .WithMany(u => u.UserSessions)
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── Notification (MỚI) ────────────────────────────────────────────────
        modelBuilder.Entity<Notification>(b =>
        {
            b.HasKey(n => n.Id);
            b.HasIndex(n => new { n.UserId, n.CreatedAt }).IsDescending(false, true);
        });

        modelBuilder.Entity<NotificationRead>(b =>
        {
            b.HasKey(nr => new { nr.NotificationId, nr.UserId });
            b.HasIndex(nr => nr.UserId);
        });

        // ── Movie ─────────────────────────────────────────────────────────────
        modelBuilder.Entity<Movie>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TitleNormalized).HasMaxLength(200).HasComputedColumnSql("immutable_unaccent(lower(\"Title\"))", stored: true);
            entity.HasIndex(e => e.TitleNormalized).HasMethod("gin").HasOperators("gin_trgm_ops");
            entity.HasIndex(e => e.TmdbId).IsUnique().HasFilter("\"TmdbId\" IS NOT NULL");
            entity.Property(e => e.ImdbRating).HasPrecision(4, 1);

            entity.HasIndex(e => e.ImdbRating);
            entity.HasIndex(e => e.ReleaseDate);
            entity.HasIndex(e => e.OriginCountry);
            entity.HasIndex(e => new { e.IsPremium, e.IsPublished });
            entity.HasIndex(e => new { e.ReleaseDate, e.ImdbRating });
        });

        modelBuilder.Entity<MovieVideo>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.StreamingType).HasMaxLength(20);
            entity.Property(e => e.Provider).HasMaxLength(50);
            entity.Property(e => e.PlaybackUrl).HasMaxLength(1000);
            entity.Property(e => e.PublicId).HasMaxLength(500);
            entity.Property(e => e.DeliveryType).HasMaxLength(20);
            entity.HasOne(e => e.Movie)
                .WithMany(m => m.MovieVideos)
                .HasForeignKey(e => e.MovieId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MovieImage>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasOne(e => e.Movie)
                .WithMany(m => m.MovieImages)
                .HasForeignKey(e => e.MovieId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MovieSubtitle>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.MovieId, e.LanguageCode }).IsUnique();

            entity.HasOne(e => e.Movie)
                .WithMany()
                .HasForeignKey(e => e.MovieId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.Property(e => e.LanguageCode).HasMaxLength(10).IsRequired();
            entity.Property(e => e.LanguageName).HasMaxLength(100).IsRequired();
            entity.Property(e => e.Source).HasMaxLength(50);
            entity.Property(e => e.Status).HasConversion<int>();
        });

        // ── TvShow ────────────────────────────────────────────────────────────────
        modelBuilder.Entity<TvShow>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TitleNormalized).HasMaxLength(120).HasComputedColumnSql("immutable_unaccent(lower(\"Title\"))", stored: true);
            entity.HasIndex(e => e.TitleNormalized).HasMethod("gin").HasOperators("gin_trgm_ops");
            entity.HasIndex(e => e.TmdbId).IsUnique().HasFilter("\"TmdbId\" IS NOT NULL");
            entity.Property(e => e.ImdbRating).HasPrecision(4, 1);

            entity.HasIndex(e => e.ImdbRating);
            entity.HasIndex(e => e.FirstAirDate);
            entity.HasIndex(e => e.OriginCountry);
            entity.HasIndex(e => e.Status);
            entity.HasIndex(e => new { e.IsPremium, e.Status });
        });

        // ── Season ────────────────────────────────────────────────────────────────
        modelBuilder.Entity<Season>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.TvShowId, e.SeasonNumber }).IsUnique();

            entity.HasOne(e => e.TvShow)
                .WithMany(t => t.Seasons)
                .HasForeignKey(e => e.TvShowId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── Episode ───────────────────────────────────────────────────────────────
        modelBuilder.Entity<Episode>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.SeasonId, e.EpisodeNumber }).IsUnique();
            entity.Property(e => e.Rating).HasPrecision(4, 1);
            entity.Property(e => e.DeliveryType).HasMaxLength(20);

            entity.HasOne(e => e.Season)
                .WithMany(s => s.Episodes)
                .HasForeignKey(e => e.SeasonId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── TvShowGenre ───────────────────────────────────────────────────────────
        modelBuilder.Entity<TvShowGenre>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.TvShowId, e.GenreId }).IsUnique();

            entity.HasOne(e => e.TvShow)
                .WithMany(t => t.TvShowGenres)
                .HasForeignKey(e => e.TvShowId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Genre)
                .WithMany()
                .HasForeignKey(e => e.GenreId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── TvShowCast ────────────────────────────────────────────────────────────
        modelBuilder.Entity<TvShowCast>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.TvShowId, e.PersonId }).IsUnique();

            entity.HasOne(e => e.TvShow)
                .WithMany(t => t.TvShowCasts)
                .HasForeignKey(e => e.TvShowId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Person)
                .WithMany()
                .HasForeignKey(e => e.PersonId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // ── TvShowDirector ────────────────────────────────────────────────────────
        modelBuilder.Entity<TvShowDirector>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.TvShowId, e.PersonId }).IsUnique();

            entity.HasOne(e => e.TvShow)
                .WithMany(t => t.TvShowDirectors)
                .HasForeignKey(e => e.TvShowId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Person)
                .WithMany()
                .HasForeignKey(e => e.PersonId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // ── TvShowImage ───────────────────────────────────────────────────────────
        modelBuilder.Entity<TvShowImage>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasOne(e => e.TvShow)
                .WithMany(t => t.TvShowImages)
                .HasForeignKey(e => e.TvShowId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── TvShowVideo ───────────────────────────────────────────────────────────
        modelBuilder.Entity<TvShowVideo>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasOne(e => e.TvShow)
                .WithMany(t => t.TvShowVideos)
                .HasForeignKey(e => e.TvShowId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── EpisodeSubtitle ───────────────────────────────────────────────────────
        modelBuilder.Entity<EpisodeSubtitle>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.EpisodeId, e.LanguageCode }).IsUnique();

            entity.HasOne(e => e.Episode)
                .WithMany()
                .HasForeignKey(e => e.EpisodeId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.Property(e => e.LanguageCode).HasMaxLength(10).IsRequired();
            entity.Property(e => e.LanguageName).HasMaxLength(100).IsRequired();
            entity.Property(e => e.Source).HasMaxLength(50);
            entity.Property(e => e.Status).HasConversion<int>();
        });

        // ── Genre ─────────────────────────────────────────────────────────────
        modelBuilder.Entity<Genre>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.TmdbGenreId).IsUnique().HasFilter("\"TmdbGenreId\" IS NOT NULL");
        });

        modelBuilder.Entity<MovieGenre>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.MovieId, e.GenreId }).IsUnique();

            entity.HasOne(e => e.Movie)
                .WithMany(m => m.MovieGenres)
                .HasForeignKey(e => e.MovieId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Genre)
                .WithMany(g => g.MovieGenres)
                .HasForeignKey(e => e.GenreId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── Person / Cast / Director ──────────────────────────────────────────
        modelBuilder.Entity<Person>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.TmdbPersonId).IsUnique().HasFilter("\"TmdbPersonId\" IS NOT NULL");
        });

        modelBuilder.Entity<PersonImage>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasOne(e => e.Person)
                .WithMany(p => p.Images)
                .HasForeignKey(e => e.PersonId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MovieCast>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.MovieId, e.PersonId }).IsUnique();

            entity.HasOne(e => e.Movie)
                .WithMany(m => m.MovieCasts)
                .HasForeignKey(e => e.MovieId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Person)
                .WithMany(p => p.MovieCasts)
                .HasForeignKey(e => e.PersonId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<MovieDirector>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.MovieId, e.PersonId }).IsUnique();

            entity.HasOne(e => e.Movie)
                .WithMany(m => m.MovieDirectors)
                .HasForeignKey(e => e.MovieId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Person)
                .WithMany(p => p.MovieDirectors)
                .HasForeignKey(e => e.PersonId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // ── Favorite ──────────────────────────────────────────────────────────
        modelBuilder.Entity<Favorite>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.UserId, e.MovieId }).IsUnique();

            entity.HasOne(e => e.User)
                .WithMany(u => u.Favorites)
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Movie)
                .WithMany(m => m.Favorites)
                .HasForeignKey(e => e.MovieId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── WatchHistory ──────────────────────────────────────────────────────
        modelBuilder.Entity<WatchHistory>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.UserId, e.MovieId }).IsUnique();

            entity.HasOne(e => e.User)
                .WithMany(u => u.WatchHistory)
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Movie)
                .WithMany(m => m.WatchHistories)
                .HasForeignKey(e => e.MovieId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── TvShowWatchHistory ────────────────────────────────────────────────
        // Postgres coi NULL là khác nhau → cần 2 unique index riêng (có episode / cấp show).
        modelBuilder.Entity<TvShowWatchHistory>(entity =>
        {
            entity.HasIndex(e => new { e.UserId, e.TvShowId, e.EpisodeId })
                .IsUnique()
                .HasFilter("\"EpisodeId\" IS NOT NULL");

            entity.HasIndex(e => new { e.UserId, e.TvShowId })
                .IsUnique()
                .HasFilter("\"EpisodeId\" IS NULL")
                .HasDatabaseName("IX_TvShowWatchHistories_UserId_TvShowId_ShowLevel");
        });

        // ── MovieViewSession / TvShowViewSession ──────────────────────────────
        modelBuilder.Entity<MovieViewSession>(entity =>
        {
            entity.HasKey(s => s.Id);

            entity.HasOne(s => s.Movie)
                .WithMany() // hoặc .WithMany(m => m.MovieViewSessions)
                .HasForeignKey(s => s.MovieId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.Property(s => s.GuestId).HasMaxLength(64);

            // Đúng MỘT trong hai: UserId / GuestId
            entity.ToTable(t => t.HasCheckConstraint(
                "CK_MovieViewSessions_UserOrGuest",
                "(\"UserId\" IS NOT NULL AND \"GuestId\" IS NULL) OR (\"UserId\" IS NULL AND \"GuestId\" IS NOT NULL)"));

            // Postgres coi NULL != NULL trong unique index → tách 2 partial unique index
            entity.HasIndex(s => new { s.UserId, s.MovieId, s.ViewDate })
                .IsUnique()
                .HasFilter("\"UserId\" IS NOT NULL")
                .HasDatabaseName("UX_MovieViewSessions_User_Movie_Date");

            entity.HasIndex(s => new { s.GuestId, s.MovieId, s.ViewDate })
                .IsUnique()
                .HasFilter("\"GuestId\" IS NOT NULL")
                .HasDatabaseName("UX_MovieViewSessions_Guest_Movie_Date");

            // Phục vụ trending: lọc IsCountedAsView + LastHeartbeatAt, group theo MovieId
            entity.HasIndex(s => new { s.MovieId, s.LastHeartbeatAt })
                .HasFilter("\"IsCountedAsView\" = TRUE")
                .HasDatabaseName("IX_MovieViewSessions_Counted_Movie_Heartbeat");
            // Trending + thống kê admin: lọc theo ViewDate, chỉ session hợp lệ, group theo MovieId
            entity.HasIndex(s => new { s.ViewDate, s.MovieId })
                .HasFilter("\"IsCountedAsView\" = TRUE")
                .HasDatabaseName("IX_MovieViewSessions_Counted_ViewDate_Movie");
        });

        modelBuilder.Entity<TvShowViewSession>(entity =>
        {
            entity.HasKey(s => s.Id);

            entity.HasOne(s => s.TvShow)
                .WithMany()
                .HasForeignKey(s => s.TvShowId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.Property(s => s.GuestId).HasMaxLength(64);

            entity.ToTable(t => t.HasCheckConstraint(
                "CK_TvShowViewSessions_UserOrGuest",
                "(\"UserId\" IS NOT NULL AND \"GuestId\" IS NULL) OR (\"UserId\" IS NULL AND \"GuestId\" IS NOT NULL)"));

            entity.HasIndex(s => new { s.UserId, s.TvShowId, s.ViewDate })
                .IsUnique()
                .HasFilter("\"UserId\" IS NOT NULL")
                .HasDatabaseName("UX_TvShowViewSessions_User_Show_Date");

            entity.HasIndex(s => new { s.GuestId, s.TvShowId, s.ViewDate })
                .IsUnique()
                .HasFilter("\"GuestId\" IS NOT NULL")
                .HasDatabaseName("UX_TvShowViewSessions_Guest_Show_Date");

            entity.HasIndex(s => new { s.TvShowId, s.LastHeartbeatAt })
                .HasFilter("\"IsCountedAsView\" = TRUE")
                .HasDatabaseName("IX_TvShowViewSessions_Counted_Show_Heartbeat");
            entity.HasIndex(s => new { s.ViewDate, s.TvShowId })
                .HasFilter("\"IsCountedAsView\" = TRUE")
                .HasDatabaseName("IX_TvShowViewSessions_Counted_ViewDate_Show");
        });

        // ── RatingReview ──────────────────────────────────────────────────────
        modelBuilder.Entity<RatingReview>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.UserId, e.MovieId });

            entity.HasOne(r => r.User)
                .WithMany(u => u.RatingReviews)
                .HasForeignKey(r => r.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(r => r.Movie)
                .WithMany(m => m.RatingReviews)
                .HasForeignKey(r => r.MovieId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── ReviewReply (MỚI) ────────────────────────────────────────────────
        modelBuilder.Entity<ReviewReply>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.RatingReviewId, e.CreatedAt });
            entity.HasIndex(e => e.UserId);

            entity.Property(e => e.ReplyText)
                .HasMaxLength(2000)
                .IsRequired();

            // Reply cha (review) bị xóa → xóa hết reply con
            entity.HasOne(e => e.RatingReview)
                .WithMany(r => r.Replies)
                .HasForeignKey(e => e.RatingReviewId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.ParentReply)
                .WithMany(p => p.Children)
                .HasForeignKey(e => e.ParentReplyId)
                .OnDelete(DeleteBehavior.NoAction); // xóa reply con bằng code (đã làm trong service)

            entity.HasIndex(e => e.ParentReplyId);
            // User bị xóa → xóa hết reply của họ (đồng bộ với RatingReview.User)
            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── UserSubscription ──────────────────────────────────────────────────
        modelBuilder.Entity<UserSubscription>(entity =>
        {
            entity.HasKey(e => e.Id);
            // Mỗi user đúng MỘT dòng gói (code luôn dùng FirstOrDefault theo UserId).
            // Trước khi migrate: xóa dòng trùng, xem README (Roadmap / Database).
            entity.HasIndex(e => e.UserId).IsUnique();

            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.Property(e => e.SubscriptionType)
                .HasMaxLength(50)
                .IsRequired();
        });

        // trong OnModelCreating, trước "Seed Admin"
        modelBuilder.Entity<SubscriptionPlan>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.PlanId).IsUnique();
            entity.HasIndex(e => new { e.IsActive, e.SortOrder });

            entity.Property(e => e.PlanId).HasMaxLength(50).IsRequired();
            entity.Property(e => e.Name).HasMaxLength(100).IsRequired();
            entity.Property(e => e.Description).HasMaxLength(500);
            entity.Property(e => e.AllowedEmailDomains).HasMaxLength(500);

            // Seed 2 gói cũ để dữ liệu đang chạy không đổi (PlanId khớp các đơn cũ)
            var seedAt = new DateTime(2026, 10, 24, 0, 0, 0, DateTimeKind.Utc);
            entity.HasData(
                new SubscriptionPlan
                {
                    Id = Guid.Parse("00000000-0000-0000-0000-0000000000a1"),
                    PlanId = "monthly_premium", Name = "Premium Tháng",
                    Description = "Xem không giới hạn trong 30 ngày",
                    PriceVnd = 69_000, DurationDays = 30, SortOrder = 1,
                    FeaturesJson = "[\"Full HD / 4K\",\"Không quảng cáo\",\"Tải về xem offline\"]",
                    CreatedAt = seedAt, UpdatedAt = seedAt
                },
                new SubscriptionPlan
                {
                    Id = Guid.Parse("00000000-0000-0000-0000-0000000000a2"),
                    PlanId = "yearly_premium", Name = "Premium Năm",
                    Description = "Tiết kiệm hơn 28% so với gói tháng",
                    PriceVnd = 599_000, DurationDays = 365, SortOrder = 2, IsMostPopular = true,
                    FeaturesJson = "[\"Full HD / 4K\",\"Không quảng cáo\",\"Tải về xem offline\",\"Ưu tiên hỗ trợ\"]",
                    CreatedAt = seedAt, UpdatedAt = seedAt
                });
        });
        // ── PaymentOrder ──────────────────────────────────────────────────────
        modelBuilder.Entity<PaymentOrder>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.OrderCode).IsUnique();

            // Phục vụ PaymentExpiryWorker, thay thế đơn Pending khi tạo đơn mới, và báo cáo doanh thu
            entity.HasIndex(e => new { e.UserId, e.Status }); // thay cho index UserId đơn lẻ
            entity.HasIndex(e => new { e.Status, e.ExpiredAt });
            entity.HasIndex(e => e.PaidAt);
            entity.HasIndex(e => e.CreatedAt);

            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.Property(e => e.Amount)
                .HasPrecision(18, 2);
        });

        // ── Seed Admin ────────────────────────────────────────────────────────
        var adminId = Guid.Parse("00000000-0000-0000-0000-000000000001");

        modelBuilder.Entity<User>().HasData(new User
        {
            Id = adminId,
            Email = "quoccuong572003@gmail.com",
            Username = "admin",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("Quoccuong572003@"),
            Role = "Admin",
            SubscriptionType = "premium",
            IsActive = true,
            CreatedAt = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            UpdatedAt = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        });

        // ── Advertisement ─────────────────────────────────────────────────────────
        modelBuilder.Entity<Advertisement>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
            entity.Property(e => e.VideoUrl).HasMaxLength(500);
            entity.Property(e => e.CloudinaryPublicId).HasMaxLength(200);
            entity.Property(e => e.ClickThroughUrl).HasMaxLength(500);
            entity.Property(e => e.BrandImageUrl).HasMaxLength(500).IsRequired();
            entity.Property(e => e.BrandImageCloudinaryPublicId).HasMaxLength(200);
        });

        // ── GlobalAdSlot ──────────────────────────────────────────────────────────
        modelBuilder.Entity<GlobalAdSlot>(entity =>
        {
            entity.HasKey(e => e.Id);

            entity.Property(e => e.AppliesTo)
                .HasConversion<string>()
                .HasMaxLength(20);
            entity.Property(e => e.Position)
                .HasConversion<string>()
                .HasMaxLength(20);

            entity.HasIndex(e => e.AppliesTo);
            entity.HasIndex(e => new { e.AppliesTo, e.IsActive });

            entity.HasOne(e => e.Advertisement)
                .WithMany(a => a.GlobalSlots)
                .HasForeignKey(e => e.AdvertisementId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── AdContentOverride ─────────────────────────────────────────────────────
        modelBuilder.Entity<AdContentOverride>(entity =>
        {
            entity.HasKey(e => e.Id);

            entity.Property(e => e.ContentType)
                .HasConversion<string>()
                .HasMaxLength(20);
            entity.Property(e => e.Position)
                .HasConversion<string>()
                .HasMaxLength(20);

            entity.HasIndex(e => new { e.ContentType, e.ContentId });
            entity.HasIndex(e => new { e.ContentType, e.ContentId, e.IsActive });

            entity.HasOne(e => e.Advertisement)
                .WithMany(a => a.Overrides)
                .HasForeignKey(e => e.AdvertisementId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ── HomeSection (khối trang chủ do admin cấu hình) ───────────────────────
        modelBuilder.Entity<HomeSection>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Title).HasMaxLength(120).IsRequired();
            entity.Property(e => e.Subtitle).HasMaxLength(250);
            entity.Property(e => e.Layout).HasMaxLength(32).IsRequired();
            entity.Property(e => e.SourceType).HasMaxLength(16).IsRequired();
            entity.Property(e => e.AutoRule).HasMaxLength(32);
            entity.Property(e => e.AutoParam).HasMaxLength(64);
            entity.Property(e => e.AutoContentType).HasMaxLength(16).IsRequired();
            entity.Property(e => e.ConfigJson).HasColumnType("jsonb");

            entity.HasIndex(e => e.SortOrder);
            entity.HasIndex(e => new { e.IsActive, e.SortOrder });

            entity.HasMany(e => e.Items)
                .WithOne(i => i.HomeSection)
                .HasForeignKey(i => i.HomeSectionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<HomeSectionItem>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.ContentType).HasMaxLength(16).IsRequired();
            entity.HasIndex(e => new { e.HomeSectionId, e.ContentType, e.ContentId }).IsUnique();
        });
        modelBuilder.Entity<Banner>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Title).HasMaxLength(150).IsRequired();
            entity.Property(e => e.Subtitle).HasMaxLength(300);
            entity.Property(e => e.CtaText).HasMaxLength(40);
            entity.Property(e => e.BadgeText).HasMaxLength(20);
            entity.Property(e => e.AltText).HasMaxLength(200);
            entity.Property(e => e.BackgroundColor).HasMaxLength(7);
            entity.Property(e => e.ImageUrl).HasMaxLength(500).IsRequired();
            entity.Property(e => e.ImageCloudinaryPublicId).HasMaxLength(200);
            entity.Property(e => e.MobileImageUrl).HasMaxLength(500);
            entity.Property(e => e.MobileImageCloudinaryPublicId).HasMaxLength(200);
            entity.Property(e => e.LinkUrl).HasMaxLength(500);
            entity.Property(e => e.PlanId).HasMaxLength(100);
            entity.Property(e => e.Placement).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Audience).HasConversion<string>().HasMaxLength(20)
                  .HasDefaultValue(BannerAudience.All); // banner cũ -> All
            entity.Property(e => e.FitMode).HasMaxLength(10).IsRequired()
                  .HasDefaultValue(BannerFitModes.Contain); // banner cũ -> contain
            entity.Property(e => e.Device).HasMaxLength(10).IsRequired()
                  .HasDefaultValue(BannerDevices.All);      // banner cũ -> mọi thiết bị
            entity.Property(e => e.TargetGenres).HasMaxLength(300);
            entity.Property(e => e.AbGroup).HasMaxLength(40);
            entity.Property(e => e.TargetPages).HasMaxLength(1000);

            entity.HasIndex(e => new { e.Placement, e.IsActive, e.DisplayOrder });
            entity.HasIndex(e => e.PlanId);
        });

        modelBuilder.Entity<BannerEvent>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Type).HasMaxLength(10).IsRequired();
            entity.Property(e => e.SessionId).HasMaxLength(64);
            entity.HasOne<Banner>().WithMany().HasForeignKey(e => e.BannerId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(e => new { e.BannerId, e.Type, e.CreatedAt });
        });

        modelBuilder.Entity<PlaybackTelemetryEvent>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.EventType).HasMaxLength(32).IsRequired();
            entity.Property(e => e.ContentType).HasMaxLength(16).IsRequired();
            entity.Property(e => e.AnonymousHash).HasMaxLength(64);
            entity.Property(e => e.SourceSessionId).HasMaxLength(128);
            entity.Property(e => e.EventKey).HasMaxLength(160);
            entity.Property(e => e.ErrorCode).HasMaxLength(64);
            entity.Property(e => e.Device).HasMaxLength(16);
            entity.Property(e => e.Browser).HasMaxLength(16);
            entity.HasIndex(e => new { e.OccurredAt, e.EventType });
            entity.HasIndex(e => new { e.ContentType, e.ContentId, e.OccurredAt });
            entity.HasIndex(e => e.EventKey).IsUnique().HasFilter("\"EventKey\" IS NOT NULL");
        });

        modelBuilder.Entity<OutboxMessage>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.EventType).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Payload).IsRequired();
            entity.Property(e => e.LastError).HasMaxLength(1000);
            entity.Property(e => e.LockOwner).HasMaxLength(64);
            entity.HasIndex(e => new { e.PublishedAtUtc, e.NextAttemptAtUtc, e.OccurredAtUtc });
        });

        modelBuilder.Entity<ProcessedViewEvent>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.ContentType).HasMaxLength(16).IsRequired();
            entity.HasIndex(e => new { e.ContentType, e.ContentId, e.ViewDate });
        });

        modelBuilder.Entity<EmailDeliveryJob>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.EventId).IsUnique();
            entity.Property(e => e.EventType).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Payload).IsRequired();
            entity.Property(e => e.LastError).HasMaxLength(128);
            entity.HasIndex(e => new { e.SentAtUtc, e.NextAttemptAtUtc, e.LockedUntilUtc, e.CreatedAtUtc });
        });

        modelBuilder.Entity<PaymentOrder>().HasIndex(o => o.BannerId);
    }
}
