using Ecoex_Academy_Api.Services.Activity;
using Ecoex_Academy_Api.Services.Access;
using Ecoex_Academy_Api.Services.Admin;
using Ecoex_Academy_Api.Services.Academy;
using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Services;
using Ecoex_Academy_Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using QuestPDF.Infrastructure;
using System.Text;
using Hangfire;
var builder = WebApplication.CreateBuilder(args);


// ============================================================
// CONTROLLERS
// ============================================================
// Every admin call is also checked against the permissions in the database.
builder.Services.AddScoped<AccessService>();
builder.Services.AddSingleton<ActivityLogger>();
builder.Services.AddScoped<ActivityInterceptor>();
builder.Services.AddControllers(options =>
{
    options.Filters.Add<PermissionFilter>();
    options.Filters.Add<ActivityResultFilter>();
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();


// ============================================================
// HTTP CONTEXT ACCESSOR
// ============================================================

builder.Services.AddHttpContextAccessor();


// ============================================================
// APPLICATION SERVICES
// ============================================================

builder.Services.AddScoped<
    IEmail_Services,
    Email_Services
>();

builder.Services.AddScoped<
    ICertificateServices,
    CertificateServices
>();
// Academy site: sign-in tokens, Google check, order links and payment screenshots.
builder.Services.AddSingleton<StudentTokens>();
builder.Services.AddSingleton<OrderLink>();
builder.Services.AddSingleton<IGoogleIdentity, GoogleIdentity>();
builder.Services.AddScoped<IFileUploadService, FileUploadService>();

builder.Services.AddScoped<AdminPurchaseService>();
builder.Services.AddScoped<SessionMailer>();
builder.Services.AddScoped<WebinarMailer>();
builder.Services.AddSingleton<Ecoex_Academy_Api.Services.Mailing.EmailFooterService>();
builder.Services.AddSingleton<Ecoex_Academy_Api.Services.Mailing.EmailImages>();
builder.Services.AddScoped<ReminderService>();
builder.Services.AddScoped<KnowledgeImageService>();
builder.Services.AddScoped<KnowledgeHtmlService>();

builder.Services.AddScoped<CertificateBackgroundService>();

// ============================================================
// HTTP CLIENT
// ============================================================

builder.Services.AddHttpClient();


// ============================================================
// DATABASE
// ============================================================

builder.Services.AddDbContext<AppDbContext>((services, options) =>
{
    // Records every change in the activity log.
    options.AddInterceptors(services.GetRequiredService<ActivityInterceptor>());
    options.UseSqlServer(
        builder.Configuration.GetConnectionString(
            "DefaultConnection"
        ),
        sqlOptions =>
        {
            sqlOptions.EnableRetryOnFailure(
                maxRetryCount: 5,
                maxRetryDelay: TimeSpan.FromSeconds(10),
                errorNumbersToAdd: null
            );
        }
    );
});


// ============================================================
// JWT AUTHENTICATION
// ============================================================

builder.Services
    .AddAuthentication(
        JwtBearerDefaults.AuthenticationScheme
    )
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters =
            new TokenValidationParameters
            {
                // Validate issuer
                ValidateIssuer = true,

                // Validate audience
                ValidateAudience = true,

                // Validate token expiry
                ValidateLifetime = true,

                // Validate signing key
                ValidateIssuerSigningKey = true,

                // Issuer
                ValidIssuer = builder.Configuration["Jwt:Issuer"],
                ValidAudience = builder.Configuration["Jwt:Audience"],

                IssuerSigningKey = new SymmetricSecurityKey(
    Encoding.UTF8.GetBytes(
        builder.Configuration["Jwt:Key"]!
    )
)
            };
    });

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders =
        ForwardedHeaders.XForwardedFor |
        ForwardedHeaders.XForwardedProto;
});
// ============================================================
// AUTHORIZATION
// ============================================================

// Every endpoint requires a logged-in admin unless it is marked [AllowAnonymous].
// Second token type, for Academy users. Its audience is different from the admin one.
builder.Services.AddAuthentication().AddJwtBearer(StudentTokens.Scheme, options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = builder.Configuration["Jwt:Issuer"],
        ValidAudience = StudentTokens.Audience(builder.Configuration),
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"]!))
    };
});

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .RequireRole("Admin")
        .Build();
});



builder.Services.AddCors(options =>
{
    options.AddPolicy("AngularApp", policy =>
    {
        policy
            .AllowAnyOrigin()
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});


QuestPDF.Settings.License = LicenseType.Community;


// The mail queue and the scheduled reminders are kept in SQL Server (Hangfire). Dashboard: /hangfire
builder.Services.AddHangfire(config =>
    config.UseSqlServerStorage(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddHangfireServer(o => o.WorkerCount = 5);
// OTP emails have their own workers, so they never wait behind a large send.
builder.Services.AddHangfireServer(o => { o.Queues = new[] { "otp" }; o.WorkerCount = 2; });
builder.Services.AddScoped<Ecoex_Academy_Api.Services.Mailing.MailQueue>();
builder.Services.AddScoped<Ecoex_Academy_Api.Services.Mailing.MailJobs>();
// ============================================================
// BUILD APPLICATION
// ============================================================

var app = builder.Build();

app.UseForwardedHeaders();

// Emails and background jobs appear in the activity log.
MailDelivery.Activity = app.Services.GetRequiredService<ActivityLogger>();
MailDelivery.Footer = app.Services.GetRequiredService<Ecoex_Academy_Api.Services.Mailing.EmailFooterService>();
Hangfire.GlobalJobFilters.Filters.Add(new ActivityJobFilter(app.Services.GetRequiredService<IHttpContextAccessor>(), app.Services.GetRequiredService<ActivityLogger>()));

// Before authentication, so refused requests are recorded too.
app.UseMiddleware<ActivityMiddleware>();
app.UseSwagger();
app.UseSwaggerUI();

// ============================================================
// HTTPS
// ============================================================

app.UseHttpsRedirection();

// Public images uploaded for the Knowledge module.
app.UseStaticFiles();

app.UseHangfireDashboard("/hangfire");

app.UseCors("AngularApp");

// ============================================================
// AUTHENTICATION
// ============================================================

app.UseAuthentication();

// ============================================================
// AUTHORIZATION
// ============================================================

app.UseAuthorization();

// ============================================================
// CONTROLLERS
// ============================================================

app.MapControllers();

// ============================================================
// RUN
// ============================================================

app.Run();