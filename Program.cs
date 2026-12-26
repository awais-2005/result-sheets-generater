using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ResultSheetGenerator.Data;
using ResultSheetGenerator.Entities;
using ResultSheetGenerator.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

// ------------------------------------------------------------------ database (SQLite, code first)
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is missing from appsettings.json.");
builder.Services.AddDbContext<AppDbContext>(options => options
    .UseSqlite(connectionString)
    // New columns are added by SchemaUpgrade below, so a database that has migrations still starts.
    .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)));
builder.Services.AddScoped<TemplateStore>();
builder.Services.AddScoped<ResultStore>();

// ------------------------------------------------------------------ accounts
builder.Services
    .AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/account/login";
    options.AccessDeniedPath = "/account/denied";
    options.Cookie.Name = "rsg.auth";
    options.ExpireTimeSpan = TimeSpan.FromDays(14);
    options.SlidingExpiration = true;

    // The page's own fetch() calls get a JSON 401 instead of a redirect to the login page.
    options.Events.OnRedirectToLogin = ctx =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api"))
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return ctx.Response.WriteAsJsonAsync(new ApiError("Your session has ended. Sign in again to continue."));
        }
        ctx.Response.Redirect(ctx.RedirectUri);
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = ctx =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api"))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return ctx.Response.WriteAsJsonAsync(new ApiError("You do not have access to that."));
        }
        ctx.Response.Redirect(ctx.RedirectUri);
        return Task.CompletedTask;
    };
});

// "Continue with Google" works as soon as a client id and secret are configured (README, step 4).
var googleId = builder.Configuration["Authentication:Google:ClientId"];
var googleSecret = builder.Configuration["Authentication:Google:ClientSecret"];
if (!string.IsNullOrWhiteSpace(googleId) && !string.IsNullOrWhiteSpace(googleSecret))
{
    builder.Services.AddAuthentication().AddGoogle(options =>
    {
        options.ClientId = googleId;
        options.ClientSecret = googleSecret;
    });
}

// Everything needs a signed-in teacher unless a controller says [AllowAnonymous].
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});

// ------------------------------------------------------------------ Gemini assistant
builder.Services.Configure<GeminiOptions>(builder.Configuration.GetSection("Gemini"));
builder.Services.AddHttpClient<GeminiService>(client =>
{
    client.BaseAddress = new Uri("https://generativelanguage.googleapis.com/");
    client.Timeout = TimeSpan.FromSeconds(100);
});
builder.Services.AddScoped<AiAssistant>();

// ------------------------------------------------------------------ MVC
builder.Services
    .AddControllersWithViews(options =>
    {
        // The editors post whole objects from JavaScript; empty strings are valid values.
        options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
        options.Filters.Add<ApiExceptionFilter>();
    })
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
    .ConfigureApiBehaviorOptions(options =>
    {
        // Unreadable request bodies get the same {message, details} shape as every other API error.
        options.InvalidModelStateResponseFactory = ctx =>
        {
            var details = ctx.ModelState.Values.SelectMany(v => v.Errors)
                .Select(e => string.IsNullOrWhiteSpace(e.ErrorMessage) ? "A value has the wrong format." : e.ErrorMessage)
                .Distinct().Take(6).ToList();
            return new BadRequestObjectResult(new ApiError("The page sent data the server could not read. Reload the page and try again.", details));
        };
    });

var app = builder.Build();

app.UseForwardedHeaders();

// ------------------------------------------------------------------ create / update the database at startup
// With migrations (dotnet ef migrations add InitialCreate) the pending ones are applied; without any, the tables are created from the model.
using (var scope = app.Services.CreateScope())
{
    var log = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    try
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (db.Database.GetMigrations().Any()) db.Database.Migrate();
        else db.Database.EnsureCreated();
        SchemaUpgrade.Apply(db);
    }
    catch (Exception ex)
    {
        // Keep the app running so the browser can show a clear message instead of a crashed server.
        log.LogError(ex, "Could not create or update the database. Check that resultsheets.db is writable and that ConnectionStrings:DefaultConnection in appsettings.json is correct.");
    }
}

// ------------------------------------------------------------------ errors
app.UseExceptionHandler(errors => errors.Run(async ctx =>
{
    var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
    var (status, message, kind) = ErrorMessages.Describe(ex);
    var traceId = System.Diagnostics.Activity.Current?.Id ?? ctx.TraceIdentifier;
    if (ex != null) ctx.RequestServices.GetRequiredService<ILogger<Program>>().LogError(ex, "Unhandled error {TraceId}", traceId);

    if (ctx.Request.Path.StartsWithSegments("/api"))
    {
        ctx.Response.StatusCode = status;
        await ctx.Response.WriteAsJsonAsync(new ApiError(message));
    }
    else
    {
        ctx.Response.Redirect($"/error/{status}" + (kind != "" ? $"?kind={kind}" : ""));
    }
}));

// Pages (not API calls) get a friendly 404/403 page.
app.UseWhen(ctx => !ctx.Request.Path.StartsWithSegments("/api"), branch => branch.UseStatusCodePagesWithReExecute("/error/{0}"));

// Always revalidate UI files so a rebuilt app never serves a stale page from the browser cache.
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx => ctx.Context.Response.Headers["Cache-Control"] = "no-cache"
});

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();
