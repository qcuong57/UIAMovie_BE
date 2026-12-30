using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using FluentValidation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using StackExchange.Redis;
using UIAMovie.API.Services;
using UIAMovie.Controllers;
using UIAMovie.Filter;
using UIAMovie.Hubs;
using UIAMovie.Services;
using UIAMovie.Application.AI.Intent;
using UIAMovie.Application.AI.Orchestration;
using UIAMovie.Application.AI.Retrieval;
using UIAMovie.Application.AI.Resolution;
using UIAMovie.Application.AI.Tools;
using UIAMovie.Application.AutoRules;
using UIAMovie.Application.Interfaces;
using UIAMovie.Application.Interfaces.IRepositories;
using UIAMovie.Application.Interfaces.IServices;
using UIAMovie.Application.Options;
using UIAMovie.Application.Security;
using UIAMovie.Application.Services;
using UIAMovie.Application.Validators;
using UIAMovie.Domain.Entities;
using UIAMovie.Infrastructure.AI.Providers;
using UIAMovie.Infrastructure.AI.Resilience;
using UIAMovie.Infrastructure.Caching;
using UIAMovie.Infrastructure.Configuration;
using UIAMovie.Infrastructure.Data;
using UIAMovie.Infrastructure.Data.Repositories;
using UIAMovie.Infrastructure.Email;
using UIAMovie.Infrastructure.Messaging;
using UIAMovie.Infrastructure.Repositories;
using UIAMovie.Infrastructure.Security;
using UIAMovie.Infrastructure.Services;
using UIAMovie.Infrastructure.Translation;
using UIAMovie.Middleware;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<RabbitMqConnectionProvider>();
builder.Services.AddHealthChecks().AddCheck<RabbitMqHealthCheck>("rabbitmq", tags: new[] { "rabbitmq" });
if (!string.IsNullOrWhiteSpace(builder.Configuration["RabbitMq:Uri"]))
{
    builder.Services.AddHostedService<OutboxPublisherWorker>();
    builder.Services.AddHostedService<OutboxCleanupWorker>();
    builder.Services.AddHostedService<ViewRecordedConsumerWorker>();
    builder.Services.AddHostedService<EmailOutboxConsumerWorker>();
    builder.Services.AddHostedService<PaymentConfirmedConsumerWorker>();
    builder.Services.AddHostedService<SubscriptionCancelledConsumerWorker>();
}

// Không đặt MaxRequestBodySize toàn cục: các endpoint upload đã có [RequestSizeLimit] riêng.

// Database
builder.Services.AddDbContext<MovieDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));
var dataProtection = builder.Services.AddDataProtection()
    .SetApplicationName("UIAMovie")
    .PersistKeysToDbContext<MovieDbContext>();
var protectionCertificatePath = builder.Configuration["DataProtection:CertificatePath"];
var protectionCertificatePassword = builder.Configuration["DataProtection:CertificatePassword"];
if (!string.IsNullOrWhiteSpace(protectionCertificatePath))
{
    if (!Path.IsPathFullyQualified(protectionCertificatePath) || !File.Exists(protectionCertificatePath))
        throw new InvalidOperationException("DataProtection:CertificatePath must be an existing absolute path.");
    var certificateFile = File.ReadAllBytes(protectionCertificatePath);
    byte[] certificateBytes;
    if (certificateFile.Length > 0 && certificateFile[0] == 0x30)
    {
        certificateBytes = certificateFile;
    }
    else
    {
        try
        {
            certificateBytes = Convert.FromBase64String(System.Text.Encoding.UTF8.GetString(certificateFile).Trim());
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException("Data Protection certificate file must contain a PFX or its Base64 text.", ex);
        }
    }
    var protectionCertificate = new X509Certificate2(certificateBytes, protectionCertificatePassword,
        X509KeyStorageFlags.EphemeralKeySet);
    if (!protectionCertificate.HasPrivateKey)
        throw new InvalidOperationException("The Data Protection certificate must include its private key.");
    dataProtection.ProtectKeysWithCertificate(protectionCertificate);
}
else if (builder.Environment.IsProduction())
{
    throw new InvalidOperationException("DataProtection:CertificatePath is required in Production to protect the key ring.");
}

// Redis
var redisUrl = builder.Configuration["Redis:ConnectionString"];
builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
{
    var uri = new Uri(redisUrl!);
    var host = uri.Host;
    var port = uri.Port;
    var pass = Uri.UnescapeDataString(uri.UserInfo.Split(':')[1]);

    var options = new ConfigurationOptions
    {
        EndPoints = { { host, port } },
        Password = pass,
        Ssl = true,
        SslProtocols = System.Security.Authentication.SslProtocols.Tls12,
        AbortOnConnectFail = false,
        ConnectRetry = 5,
        ConnectTimeout = 10000,
        SyncTimeout = 10000,
    };

    return ConnectionMultiplexer.Connect(options);
});

builder.Services.AddScoped<ICacheService, RedisCacheService>();

// Repositories
builder.Services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<IMovieRepository, MovieRepository>();
builder.Services.AddScoped<ITvShowRepository, TvShowRepository>();
builder.Services.AddScoped<INotificationRepository, NotificationRepository>();
builder.Services.AddScoped<IRepository<Person>, Repository<Person>>();
builder.Services.AddScoped<IRepository<MovieCast>, Repository<MovieCast>>();
builder.Services.AddScoped<IRepository<MovieDirector>, Repository<MovieDirector>>();
builder.Services.AddScoped<IRepository<MovieImage>, Repository<MovieImage>>();
builder.Services.AddScoped<IViewSessionRepository, ViewSessionRepository>(); // Infrastructure.Data.Repositories
builder.Services.AddScoped<IViewStatsRepository, ViewStatsRepository>();

builder.Services.AddSingleton<TmdbImportJobs>();

// Authentication
builder.Services.AddScoped<IJwtTokenGenerator, JwtTokenGenerator>();
builder.Services.AddScoped<ITwoFactorAuthProvider, TwoFactorAuthProvider>();
builder.Services.AddScoped<IEmailService, EmailService>();
builder.Services.AddSingleton<IValidateOptions<EmailOptions>, EmailOptionsValidator>();
builder.Services.AddOptions<EmailOptions>()
    .Bind(builder.Configuration.GetSection(EmailOptions.SectionName))
    .PostConfigure(options =>
    {
        var legacySenderName = builder.Configuration["Email:SenderName"];
        var legacySenderEmail = builder.Configuration["Email:SenderEmail"];
        var legacyResendApiKey = builder.Configuration["Email:ResendApiKey"];
        var nestedSenderName = builder.Configuration["Email:Providers:Resend:SenderName"];
        if (string.IsNullOrWhiteSpace(nestedSenderName) && !string.IsNullOrWhiteSpace(legacySenderName))
            options.Providers.Resend.SenderName = legacySenderName;
        if (string.IsNullOrWhiteSpace(options.Providers.Resend.SenderEmail))
            options.Providers.Resend.SenderEmail = legacySenderEmail ?? string.Empty;
        if (string.IsNullOrWhiteSpace(options.Providers.Resend.ApiKey))
            options.Providers.Resend.ApiKey = legacyResendApiKey ?? string.Empty;
    })
    .ValidateOnStart();
builder.Services.AddHttpClient<ResendEmailTransport>(client =>
    client.BaseAddress = new Uri("https://api.resend.com/"));
builder.Services.AddTransient<IEmailProviderTransport>(services => services.GetRequiredService<ResendEmailTransport>());
builder.Services.AddScoped<IEmailProviderTransport, GmailApiEmailTransport>();
builder.Services.AddScoped<IEmailTransport, EmailProviderResolver>();

builder.Services.AddScoped<IEmailQueue, EmailOutboxQueue>();

// Dọn UserSession hết hạn định kỳ
builder.Services.AddHostedService<SessionCleanupWorker>();

// ── SignalR & Realtime Notification (Đăng ký tại đây) ────────────────────────
builder.Services.AddSignalR();
builder.Services.AddScoped<IRealtimeNotificationSender, RealtimeNotificationSender>();
builder.Services.AddScoped<INotificationService, NotificationService>();

// Services
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IMovieService, MovieService>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<ITokenRevocationService, TokenRevocationService>();
builder.Services.AddValidatorsFromAssemblyContaining(typeof(RegisterValidator));
builder.Services.AddScoped<ICloudinaryService, CloudinaryService>();
builder.Services.AddHttpClient();

// HttpClient riêng cho TMDB: tự retry khi SSL bị reset / timeout / 5xx / 429.
// Timeout 60s là tổng thời gian cho cả các lần retry của 1 request.
builder.Services.AddTransient<TmdbRetryHandler>();
builder.Services.AddHttpClient("tmdb", c => c.Timeout = TimeSpan.FromSeconds(60))
    .AddHttpMessageHandler<TmdbRetryHandler>();

// HttpClient riêng cho dịch thuật: KHÔNG retry (retry 429 sẽ dội thêm request vào Google và bị chặn lâu hơn)
// và không tự theo redirect (Google chuyển sang /sorry khi nghi ngờ bot).
builder.Services.AddHttpClient("translate", c => c.Timeout = TimeSpan.FromSeconds(30))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

builder.Services.AddScoped<ITmdbService, TmdbService>();
builder.Services.AddScoped<IRatingReviewService, RatingReviewService>();
builder.Services.AddScoped<IGenreService, GenreService>();
builder.Services.AddScoped<ISubscriptionPlanService, SubscriptionPlanService>();


// AI
builder.Services.Configure<GroqOptions>(builder.Configuration.GetSection("Groq"));
builder.Services.Configure<TranslationOptions>(builder.Configuration.GetSection("Translation"));
builder.Services.AddSingleton<IAiRateLimiter>(sp => new RedisAiRateLimiter(
    sp.GetRequiredService<IConnectionMultiplexer>(),
    sp.GetRequiredService<IOptions<GroqOptions>>().Value.RateLimitPermitsPerMinute,
    sp.GetRequiredService<ILogger<RedisAiRateLimiter>>()));
builder.Services.AddHttpClient<IAiProvider, GroqProvider>();
builder.Services.AddHttpClient<ITranslationProvider, DeepLTranslationProvider>(client =>
    client.Timeout = TimeSpan.FromSeconds(30));


builder.Services.AddScoped<IMovieRetriever, MovieRetriever>();
builder.Services.AddScoped<ITvShowRetriever, TvShowRetriever>();
builder.Services.AddScoped<IMediaEntityResolver, MediaEntityResolver>();
builder.Services.AddScoped<ISiteKnowledgeRetriever, SiteKnowledgeRetriever>();
builder.Services.AddScoped<IUserContextRetriever, UserContextRetriever>();
builder.Services.AddScoped<IAiRouter, AiRouter>();
builder.Services.AddScoped<MediaCompareTool>();
builder.Services.AddScoped<ReviewSummaryTool>();
builder.Services.AddScoped<IAiAssistantService, AiAssistantService>();
builder.Services.AddScoped<ITranslationService, TranslationService>();
builder.Services.AddScoped<IGroqService, GroqService>(); // không dùng typed HttpClient: GroqService gọi AI qua IAiProvider
builder.Services.AddScoped<ITvShowService, TvShowService>();
builder.Services.AddScoped<IRepository<TvShowVideo>, Repository<TvShowVideo>>();
builder.Services.AddScoped<IRepository<TvShowImage>, Repository<TvShowImage>>();
builder.Services.AddScoped<IRepository<TvShowGenre>, Repository<TvShowGenre>>();
builder.Services.AddScoped<IRepository<TvShowCast>, Repository<TvShowCast>>();
builder.Services.AddScoped<IPersonRepository, PersonRepository>();
builder.Services.AddScoped<IPersonService, PersonService>();
builder.Services.AddScoped<IRepository<TvShowDirector>, Repository<TvShowDirector>>();
builder.Services.AddScoped<ISubtitleRepository, SubtitleRepository>();
builder.Services.AddScoped<IEpisodeSubtitleRepository, EpisodeSubtitleRepository>();
builder.Services.AddScoped<ISubtitleService, SubtitleService>();
builder.Services.AddScoped<IEpisodeSubtitleService, EpisodeSubtitleService>();
builder.Services.AddScoped<IRepository<Season>, Repository<Season>>();
builder.Services.AddScoped<IRepository<Episode>, Repository<Episode>>();
builder.Services.AddScoped<IPlaybackTelemetryRepository, PlaybackTelemetryRepository>();
builder.Services.AddScoped<ISubscriptionChecker, SubscriptionChecker>();
builder.Services.AddScoped<IAdRepository, AdRepository>();
builder.Services.AddScoped<IAdService, AdService>();
builder.Services.AddScoped<IBannerRepository, BannerRepository>();
builder.Services.AddScoped<IBannerService, BannerService>();
builder.Services.AddScoped<IBannerContextProvider, BannerContextProvider>(); // Infrastructure.Data
builder.Services.AddScoped<IPaymentService, PaymentService>();
builder.Services.AddScoped<IVnpayPaymentService, VnpayPaymentService>();
builder.Services.AddScoped<IPlaybackService, PlaybackService>();
builder.Services.AddScoped<IPlaySessionService, PlaySessionService>();
builder.Services.AddScoped<IViewTrackingService, ViewTrackingService>();
builder.Services.AddScoped<IPlaybackTelemetryService, PlaybackTelemetryService>();
builder.Services.AddScoped<IViewStatsService, ViewStatsService>();
builder.Services.AddScoped<IPaymentOrderRepository, PaymentOrderRepository>();
builder.Services.AddScoped<IRevenueService, RevenueService>();
builder.Services.AddScoped<IHomeSectionRepository, HomeSectionRepository>();
builder.Services.AddScoped<IHomeSectionService, HomeSectionService>();
builder.Services.AddScoped<IAutoRule, TrendingRule>();
builder.Services.AddScoped<IAutoRule, LatestRule>();
builder.Services.AddScoped<IAutoRule, TopRatedRule>();
builder.Services.AddScoped<IAutoRule, GenreRule>();
builder.Services.AddScoped<IAutoRule, UpcomingRule>();
builder.Services.AddScoped<IAutoRule, YearRule>();
builder.Services.AddScoped<IAutoRule, CountryRule>();
builder.Services.AddHostedService<PaymentExpiryWorker>();

// Biên nhận: PaymentConfirmed Outbox -> RabbitMQ -> durable EmailDeliveryJobs -> configured email provider.
builder.Services.AddScoped<IPaymentReceiptNotifier, PaymentReceiptOutboxWriter>();
builder.Services.AddScoped<PaymentReceiptEmailSender>();
builder.Services.AddScoped<ISubscriptionCancellationNotifier, SubscriptionCancellationOutboxWriter>();
builder.Services.AddScoped<SubscriptionCancellationEmailSender>();
builder.Services.AddHostedService<PaymentReceiptDeliveryWorker>();
builder.Services.Configure<SepayOptions>(builder.Configuration.GetSection("Sepay"));
builder.Services.AddScoped<ISepayPaymentService, SepayPaymentService>();
builder.Services.AddSingleton<IClock, VnClock>(); // "hôm nay" theo giờ VN cho ViewDate/thống kê/trending
builder.Services.AddMemoryCache();
builder.Services.AddScoped<IContentMetaProvider, ContentMetaProvider>(); // cache metadata nhẹ cho heartbeat
builder.Services.Configure<VnpayOptions>(builder.Configuration.GetSection("VNPay"));

// JWT Configuration & SignalR Token Extraction
var jwtSettings = builder.Configuration.GetSection("Jwt");
var jwtKeyBytes = System.Text.Encoding.UTF8.GetBytes(
    jwtSettings["SecretKey"] ?? throw new InvalidOperationException("Thiếu cấu hình Jwt:SecretKey"));
if (jwtKeyBytes.Length < 32)
    throw new InvalidOperationException("Jwt:SecretKey phải dài ít nhất 32 byte (HS256)");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new()
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtSettings["Issuer"],
            ValidAudience = jwtSettings["Audience"],
            IssuerSigningKey = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(jwtKeyBytes),
            ClockSkew = TimeSpan.Zero
        };

        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                var path = context.HttpContext.Request.Path;
                if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
                {
                    context.Token = accessToken;
                }

                return Task.CompletedTask;
            },

            // Token còn hạn nhưng user đã bị khóa/xóa/đổi role/đổi mật khẩu: từ chối nếu token phát hành trước mốc thu hồi.
            // Redis lỗi thì coi như chưa bị thu hồi (fail-open, không làm sập toàn bộ API).
            OnTokenValidated = async context =>
            {
                var idClaim = context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (!Guid.TryParse(idClaim, out var uid)) return;

                long.TryParse(context.Principal!.FindFirst("iat")?.Value, out var iat);

                var revocation = context.HttpContext.RequestServices.GetRequiredService<ITokenRevocationService>();
                if (await revocation.IsRevokedAsync(uid, iat))
                    context.Fail("Token đã bị thu hồi");
            }
        };
    });

// CORS: Whitelist domain
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
                     ?? new[]
                     {
                         "http://localhost:3000",
                         "http://localhost:5173",
                         "https://uiamovie.vercel.app"
                     };

// Cùng danh sách này được AuthController dùng để kiểm tra Origin của /auth/refresh-token
builder.Services.AddSingleton(new AllowedOriginList(allowedOrigins));

builder.Services.AddCors(options =>
{
    options.AddPolicy("Default", policy =>
        policy.WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials()
            .WithExposedHeaders("X-Cache-Invalidated"));
});

// Built-in Rate Limiter
// Lưu ý: limiter lưu trong bộ nhớ từng instance. Chạy N instance thì limit thực tế nhân N.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (ctx, ct) =>
    {
        // Đếm 429 theo policy (tag whitelist theo tên policy đã khai báo → không bùng nổ series)
        var policy = ctx.HttpContext.GetEndpoint()?.Metadata
            .GetMetadata<EnableRateLimitingAttribute>()?.PolicyName ?? "unknown";
        AppMetrics.RateLimited.Add(1, new KeyValuePair<string, object?>("policy", policy));

        if (ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
            ctx.HttpContext.Response.Headers.RetryAfter = ((int)retry.TotalSeconds).ToString();
        ctx.HttpContext.Response.ContentType = "application/json";
        await ctx.HttpContext.Response.WriteAsync(
            "{\"message\":\"Bạn thao tác quá nhanh, vui lòng thử lại sau.\",\"statusCode\":429}", ct);
    };

    static string Ip(HttpContext c) => c.Connection.RemoteIpAddress?.ToString() ?? "anonymous";
    static string? UserId(HttpContext c) =>
        c.User.Identity?.IsAuthenticated == true
            ? (c.User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? c.User.FindFirst("sub")?.Value)
            : null;
    static FixedWindowRateLimiterOptions Fixed(int permit) => new()
        { PermitLimit = permit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 };

    options.AddPolicy("auth-strict", c =>
        RateLimitPartition.GetFixedWindowLimiter(Ip(c), _ => Fixed(10)));

    // Mỗi lần mở tab/reload đều gọi refresh (giai đoạn 4) nên thoáng hơn auth-strict
    options.AddPolicy("auth-refresh", c =>
        RateLimitPartition.GetFixedWindowLimiter(Ip(c), _ => Fixed(60)));

    options.AddPolicy("ai", c => UserId(c) is { } uid
        ? RateLimitPartition.GetFixedWindowLimiter("u:" + uid, _ => Fixed(20))
        : RateLimitPartition.GetFixedWindowLimiter("ip:" + Ip(c), _ => Fixed(5)));

    options.AddPolicy("playback", c => UserId(c) is { } uid
        ? RateLimitPartition.GetFixedWindowLimiter("u:" + uid, _ => Fixed(30))
        : RateLimitPartition.GetFixedWindowLimiter("ip:" + Ip(c), _ => Fixed(30)));

    // User đăng nhập: theo userId. Guest: theo IP (guest id do client gửi nên giả được, không dùng làm khóa).
    // ~4 beat/phút/tab: 20/phút/user là dư; 240/phút/IP ≈ 50 tab cùng IP (NAT, ký túc xá).
    options.AddPolicy("heartbeat", c => UserId(c) is { } uid
        ? RateLimitPartition.GetFixedWindowLimiter("u:" + uid, _ => Fixed(20))
        : RateLimitPartition.GetFixedWindowLimiter("ip:" + Ip(c), _ => Fixed(240)));

    // Tracking view/click banner (FE gom lô bằng sendBeacon). Guest theo IP (thoáng hơn vì NAT dùng chung).
    options.AddPolicy("banner-events", c => UserId(c) is { } uid
        ? RateLimitPartition.GetFixedWindowLimiter("u:" + uid, _ => Fixed(60))
        : RateLimitPartition.GetFixedWindowLimiter("ip:" + Ip(c), _ => Fixed(120)));

    // Telemetry hiệu năng từ client (player QoE, Web Vitals, thời gian API). Gom lô bằng sendBeacon.
    options.AddPolicy("telemetry", c => UserId(c) is { } uid
        ? RateLimitPartition.GetFixedWindowLimiter("u:" + uid, _ => Fixed(30))
        : RateLimitPartition.GetFixedWindowLimiter("ip:" + Ip(c), _ => Fixed(10)));
});

// Chạy sau reverse proxy (Render): chỉ tin X-Forwarded-* từ proxy trong mạng riêng,
// nên client ngoài internet không giả được X-Forwarded-For.
// .NET 10: KnownNetworks đổi tên thành KnownIPNetworks và dùng System.Net.IPNetwork.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
    options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(System.Net.IPAddress.Parse("10.0.0.0"), 8));
    options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(System.Net.IPAddress.Parse("172.16.0.0"), 12));
    options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(System.Net.IPAddress.Parse("192.168.0.0"), 16));
    options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(System.Net.IPAddress.Parse("fc00::"), 7));
    options.ForwardLimit = null; // đọc XFF từ phải sang trái, dừng ở IP đầu tiên không tin cậy
});

builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = ValidationErrorFilter.Handler;
    })
    .AddJsonOptions(options => { options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()); });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Số liệu cho trang admin Telemetry (gom trong bộ nhớ, theo từng instance):
//  - player: QoE + Web Vitals theo giờ (nếu đã có dòng AddSingleton<IPlayerTelemetryService> ở trên thì xoá một dòng)
//  - hệ thống: CPU, RAM, độ trễ API, database theo phút
builder.Services.AddSingleton<IPlayerTelemetryService, PlayerTelemetryService>();
builder.Services.AddSingleton<SystemMetricsService>();
builder.Services.AddSingleton<ISystemMetricsService>(sp => sp.GetRequiredService<SystemMetricsService>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<SystemMetricsService>());

// ── OpenTelemetry ────────────────────────────────────────────────────────────
// Chỉ bật exporter khi có OTEL_EXPORTER_OTLP_ENDPOINT. Thiếu biến này (vd. chạy local) mà vẫn gắn
// exporter thì SDK cố gửi tới localhost:4317 và log lỗi liên tục.
var otlpEnabled = !string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);

builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService(
        "uiamovie-api",
        serviceInstanceId: builder.Configuration["OTEL_SERVICE_INSTANCE_ID"]
            ?? $"{Environment.MachineName}:{Environment.ProcessId}"))
    .WithMetrics(m =>
    {
        m.AddAspNetCoreInstrumentation()
         .AddHttpClientInstrumentation()
         .AddRuntimeInstrumentation()
         .AddProcessInstrumentation() // CPU, RAM, thread của process (package OpenTelemetry.Instrumentation.Process)
         // "Npgsql": metric database (thời gian truy vấn, số kết nối đang dùng / rảnh, lỗi)
         .AddMeter(PlayerMetrics.MeterName, AppMetrics.MeterName, MessagingMetrics.MeterName, "Npgsql")
         // Bucket riêng để p95 của startup/stall có ý nghĩa
         .AddView("player.startup", new ExplicitBucketHistogramConfiguration
             { Boundaries = new double[] { 250, 500, 1000, 2000, 3000, 5000, 8000, 15000, 30000 } })
         .AddView("player.stall_duration", new ExplicitBucketHistogramConfiguration
             { Boundaries = new double[] { 200, 500, 1000, 2000, 5000, 10000 } })
         .AddView("player.rebuffer_ratio", new ExplicitBucketHistogramConfiguration
             { Boundaries = new double[] { 0.005, 0.01, 0.02, 0.05, 0.1, 0.25 } });
        if (otlpEnabled) m.AddOtlpExporter();
    })
    .WithTracing(t =>
    {
        t.AddAspNetCoreInstrumentation(o =>
             o.Filter = ctx => ctx.Request.Path != "/" && !ctx.Request.Path.StartsWithSegments("/api/telemetry"))
         .AddHttpClientInstrumentation()
         .AddNpgsql()
         .AddRedisInstrumentation(); // lấy IConnectionMultiplexer singleton đã đăng ký ở trên
        if (otlpEnabled) t.AddOtlpExporter();
    });

var app = builder.Build();

app.MapHealthChecks("/health/rabbitmq", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("rabbitmq")
});

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseForwardedHeaders(); // phải đứng đầu pipeline, trước UseHttpsRedirection
app.UseHttpsRedirection();

// Security Headers
app.Use(async (context, next) =>
{
    // Dùng indexer (ghi đè) thay vì Append để header không bị lặp nếu nơi khác đã đặt.
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    // Đã bỏ X-XSS-Protection (lỗi thời; trình duyệt hiện đại bỏ qua, bản cũ còn có thể gây lỗi).
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";

    if (!app.Environment.IsDevelopment())
    {
        context.Response.Headers["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";

        // CSP cho API (chỉ trả JSON): không cho tải/chạy gì cả. Bỏ qua ở Development vì Swagger UI cần script.
        // CSP của giao diện (React) nằm ở vercel.json, vì HTML do Vercel phục vụ chứ không phải backend này.
        context.Response.Headers["Content-Security-Policy"] =
            "default-src 'none'; frame-ancestors 'none'; base-uri 'none'";
    }

    await next();
});

app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseCors("Default");
app.UseAuthentication();
app.UseRateLimiter(); // sau Authentication để policy đọc được userId
app.UseAuthorization();

app.MapControllers();
app.MapHub<NotificationHub>("/hubs/notifications"); // Map SignalR Route
app.MapGet("/", () => "UIAMovie API running");

app.Run();
