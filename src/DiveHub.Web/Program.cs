using System.Security.Claims;
using System.Threading.RateLimiting;
using DiveHub.Application;
using DiveHub.Web;
using DiveHub.Web.Components;
using DiveHub.Web.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using System.Net;

var builder = WebApplication.CreateBuilder(args);

const string WebScheme = "DiveHubWeb";

var configuredApiBaseUrl =
    builder.Configuration["Api:BaseUrl"] ??
    builder.Configuration["ApiBaseUrl"];
if (builder.Environment.IsProduction() &&
    string.IsNullOrWhiteSpace(configuredApiBaseUrl))
{
    throw new InvalidOperationException(
        "Production requires an explicit Api:BaseUrl value.");
}

configuredApiBaseUrl ??= "http://localhost:5080/";
if (!Uri.TryCreate(configuredApiBaseUrl, UriKind.Absolute, out var apiBaseUri) ||
    (apiBaseUri.Scheme != Uri.UriSchemeHttp &&
     apiBaseUri.Scheme != Uri.UriSchemeHttps))
{
    throw new InvalidOperationException(
        "Api:BaseUrl must be an absolute HTTP or HTTPS URL.");
}
if (builder.Environment.IsProduction() && apiBaseUri.Scheme != Uri.UriSchemeHttps)
    throw new InvalidOperationException(
        "Production Api:BaseUrl must use HTTPS.");

var dataProtectionKeysPath =
    builder.Configuration["DataProtection:KeysPath"]?.Trim();
if (builder.Environment.IsProduction())
{
    var allowedHosts = builder.Configuration["AllowedHosts"]?.Trim();
    if (string.IsNullOrWhiteSpace(allowedHosts) ||
        allowedHosts.Split(
            ';',
            StringSplitOptions.RemoveEmptyEntries |
            StringSplitOptions.TrimEntries)
        .Any(host => host.Contains('*', StringComparison.Ordinal)))
        throw new InvalidOperationException(
            "Production requires an explicit AllowedHosts value.");

    if (string.IsNullOrWhiteSpace(dataProtectionKeysPath) ||
        !Path.IsPathFullyQualified(dataProtectionKeysPath))
    {
        throw new InvalidOperationException(
            "Production requires an absolute DataProtection:KeysPath path.");
    }

    if (builder.Configuration.GetValue<bool>("ReverseProxy:Enabled") &&
        builder.Configuration.GetSection("ReverseProxy:KnownProxies").Get<string[]>() is not { Length: > 0 })
    {
        throw new InvalidOperationException(
            "ReverseProxy:KnownProxies is required when the production reverse proxy is enabled.");
    }
}

var dataProtection = builder.Services.AddDataProtection()
    .SetApplicationName("DiveHub.Web");
if (!string.IsNullOrWhiteSpace(dataProtectionKeysPath))
{
    if (!Path.IsPathFullyQualified(dataProtectionKeysPath))
        throw new InvalidOperationException("DataProtection:KeysPath must be absolute.");
    Directory.CreateDirectory(dataProtectionKeysPath);
    dataProtection.PersistKeysToFileSystem(
        new DirectoryInfo(dataProtectionKeysPath));
}

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders =
        ForwardedHeaders.XForwardedFor |
        ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.RequireHeaderSymmetry = true;

    foreach (var value in builder.Configuration
        .GetSection("ReverseProxy:KnownProxies")
        .Get<string[]>() ?? [])
    {
        if (!IPAddress.TryParse(value, out var address))
            throw new InvalidOperationException(
                "ReverseProxy:KnownProxies contains an invalid IP address.");
        options.KnownProxies.Add(address);
    }
});

builder.Services.AddRazorComponents();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddHttpContextAccessor();
builder.Services.AddProblemDetails();

builder.Services.AddHttpClient<DiveHubApiClient>(client =>
{
    client.BaseAddress = apiBaseUri;
    client.Timeout = TimeSpan.FromSeconds(15);
});

builder.Services.AddHttpClient<CommerceApiClient>(client =>
{
    client.BaseAddress = apiBaseUri;
    client.Timeout = TimeSpan.FromSeconds(20);
});

builder.Services.AddHttpClient<DiveSitePhotoApiClient>(client =>
{
    client.BaseAddress = apiBaseUri;
    client.Timeout = TimeSpan.FromSeconds(60);
});

builder.Services.AddHttpClient<AdminDiveSiteApiClient>(client =>
{
    client.BaseAddress = apiBaseUri;
    client.Timeout = TimeSpan.FromSeconds(15);
});

builder.Services.AddHttpClient<AdminActivityCatalogApiClient>(client =>
{
    client.BaseAddress = apiBaseUri;
    client.Timeout = TimeSpan.FromSeconds(15);
});

builder.Services.AddHttpClient<ActivityPhotoApiClient>(client =>
{
    client.BaseAddress = apiBaseUri;
    client.Timeout = TimeSpan.FromSeconds(60);
});

builder.Services.AddHttpClient<OperationsCatalogApiClient>(client =>
{
    client.BaseAddress = apiBaseUri;
    client.Timeout = TimeSpan.FromSeconds(15);
});

builder.Services.AddHttpClient<InstructorPhotoApiClient>(client =>
{
    client.BaseAddress = apiBaseUri;
    client.Timeout = TimeSpan.FromSeconds(60);
});

builder.Services.AddHttpClient<ReservationAdminApiClient>(client =>
{
    client.BaseAddress = apiBaseUri;
    client.Timeout = TimeSpan.FromSeconds(15);
});

builder.Services.AddHttpClient<CustomerBookingApiClient>(client =>
{
    client.BaseAddress = apiBaseUri;
    client.Timeout = TimeSpan.FromSeconds(15);
});

builder.Services.AddHttpClient<ReservationAvailabilityApiClient>(client =>
{
    client.BaseAddress = apiBaseUri;
    client.Timeout = TimeSpan.FromSeconds(15);
});

builder.Services.AddHttpClient<DiveLogbookApiClient>(client =>
{
    client.BaseAddress = apiBaseUri;
    client.Timeout = TimeSpan.FromSeconds(15);
});

builder.Services
    .AddAuthentication(WebScheme)
    .AddCookie(WebScheme, options =>
    {
        options.Cookie.Name = "DiveHub.Web.Session";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;

        options.Cookie.SecurePolicy =
            builder.Environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest
                : CookieSecurePolicy.Always;

        options.LoginPath = "/customer/login";
        options.AccessDeniedPath = "/customer/login";

        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = false;

        options.Events.OnRedirectToLogin = context =>
        {
            var url = context.Request.Path
                .StartsWithSegments("/admin")
                    ? "/login"
                    : "/customer/login";

            context.Response.Redirect(url);
            return Task.CompletedTask;
        };

        options.Events.OnRedirectToAccessDenied = context =>
        {
            var url = context.Request.Path
                .StartsWithSegments("/admin")
                    ? "/login?error=access"
                    : "/customer/login?error=access";

            context.Response.Redirect(url);
            return Task.CompletedTask;
        };

        options.Events.OnValidatePrincipal = async context =>
        {
            var token = context.Properties.GetTokenValue("access_token");
            if (string.IsNullOrWhiteSpace(token))
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(WebScheme);
                return;
            }

            try
            {
                var api = context.HttpContext.RequestServices
                    .GetRequiredService<DiveHubApiClient>();
                var profile = await api.GetProfileAsync(
                    token,
                    context.HttpContext.RequestAborted);
                var claimedId = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                var claimedRoles = context.Principal?.FindAll(ClaimTypes.Role)
                    .Select(x => x.Value)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
                var currentRoles = profile?.Roles?
                    .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];

                if (profile is null ||
                    !string.Equals(claimedId, profile.Id.ToString(), StringComparison.OrdinalIgnoreCase) ||
                    !claimedRoles.SetEquals(currentRoles))
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(WebScheme);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                // Preserve the local cookie during a transient API outage. Protected
                // operations still fail closed because they require the API token.
            }
        };
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy("AdminOnly", policy =>
        policy.RequireRole("Admin"))
    .AddPolicy("CustomerOnly", policy =>
        policy.RequireRole("Customer"));

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;

    options.AddPolicy("login", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

var app = builder.Build();

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler();
    app.UseHsts();
    app.UseWhen(
        context => context.Request.Path != "/health",
        branch => branch.UseHttpsRedirection());
}

app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        var headers = context.Response.Headers;
        headers.TryAdd("X-Content-Type-Options", "nosniff");
        headers.TryAdd("X-Frame-Options", "DENY");
        headers.TryAdd("Referrer-Policy", "strict-origin-when-cross-origin");
        headers.TryAdd("Permissions-Policy", "camera=(), geolocation=(), microphone=()");
        headers.TryAdd(
            "Content-Security-Policy",
            "default-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'; form-action 'self'; img-src 'self' data: blob:; font-src 'self'; style-src 'self' 'unsafe-inline'; script-src 'self'; connect-src 'self'");
        return Task.CompletedTask;
    });

    await next(context);
});

app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.Use(async (context, next) =>
{
    CommerceCartCookie.Ensure(context, app.Environment.IsDevelopment());
    await next(context);
});

app.Use(async (context, next) =>
{
    if (HttpMethods.IsGet(context.Request.Method))
    {
        var antiforgery = context.RequestServices
            .GetRequiredService<IAntiforgery>();

        var tokens = antiforgery.GetAndStoreTokens(context);

        context.Items["DiveHub.CsrfToken"] =
            tokens.RequestToken;
    }

    await next(context);
});

app.UseAntiforgery();

// ADMIN LOGIN: existing behavior preserved.
app.MapPost("/account/login", async (
    HttpContext context,
    IAntiforgery antiforgery,
    DiveHubApiClient api) =>
{
    if (!await antiforgery.IsRequestValidAsync(context))
        return Results.BadRequest("Invalid security token.");

    var form = await context.Request.ReadFormAsync();

    var email = form["Email"].ToString().Trim();
    var password = form["Password"].ToString();

    if (string.IsNullOrWhiteSpace(email) ||
        string.IsNullOrWhiteSpace(password))
    {
        return Results.Redirect("/login?error=invalid");
    }

    try
    {
        var token = await api.LoginAsync(email, password);

        if (token is null ||
            string.IsNullOrWhiteSpace(token.AccessToken))
        {
            return Results.Redirect("/login?error=invalid");
        }

        var profile = await api.GetProfileAsync(
            token.AccessToken,
            context.RequestAborted);
        if (profile is null ||
            !profile.Roles.Contains("Admin", StringComparer.OrdinalIgnoreCase))
        {
            return Results.Redirect("/login?error=access");
        }

        var claims = profile.Roles.Select(role =>
                new Claim(ClaimTypes.Role, role))
            .Prepend(new Claim(
                ClaimTypes.Email,
                profile.Email ?? email))
            .Prepend(new Claim(
                ClaimTypes.Name,
                profile.FullName ?? email))
            .Prepend(new Claim(
                ClaimTypes.NameIdentifier,
                profile.Id.ToString()))
            .ToArray();

        var identity = new ClaimsIdentity(
            claims,
            WebScheme);

        var principal = new ClaimsPrincipal(identity);

        var properties = new AuthenticationProperties
        {
            IsPersistent = false,
            AllowRefresh = false,
            ExpiresUtc = DateTimeOffset.UtcNow.AddSeconds(
                Math.Clamp(token.ExpiresIn, 1L, 28800L))
        };

        properties.StoreTokens(
        [
            new AuthenticationToken
            {
                Name = "access_token",
                Value = token.AccessToken
            }
        ]);

        await context.SignInAsync(
            WebScheme,
            principal,
            properties);

        return Results.Redirect("/admin");
    }
    catch (HttpRequestException)
    {
        return Results.Redirect("/login?error=server");
    }
    catch (TaskCanceledException)
    {
        return Results.Redirect("/login?error=server");
    }
})
.RequireRateLimiting("login");

// SHARED LOGOUT.
app.MapPost("/account/logout", async (
    HttpContext context,
    IAntiforgery antiforgery) =>
{
    if (!await antiforgery.IsRequestValidAsync(context))
        return Results.BadRequest("Invalid security token.");

    await context.SignOutAsync(WebScheme);

    return Results.Redirect("/");
})
.RequireAuthorization();

// EXISTING ADMIN SITE SETTINGS.
app.MapPost("/admin/site/save", async (
    HttpContext context,
    IAntiforgery antiforgery,
    DiveHubApiClient api) =>
{
    if (!await antiforgery.IsRequestValidAsync(context))
        return Results.BadRequest("Invalid security token.");

    var token = await context.GetTokenAsync(
        WebScheme,
        "access_token");

    if (string.IsNullOrWhiteSpace(token))
    {
        return Results.Redirect("/login?error=expired");
    }

    var form = await context.Request.ReadFormAsync();

    var request = new UpdateSiteRequest(
        Name: form["Name"].ToString(),
        Description: form["Description"].ToString(),
        Address: form["Address"].ToString(),
        Phone: form["Phone"].ToString(),
        Email: form["Email"].ToString(),
        WhatsApp: form["WhatsApp"].ToString()
    );

    if (string.IsNullOrWhiteSpace(request.Name) ||
        request.Name.Length > 160 ||
        request.Description.Length > 4000 ||
        request.Address.Length > 500 ||
        request.Phone.Length > 50 ||
        request.Email.Length > 254 ||
        request.WhatsApp.Length > 50)
    {
        return Results.Redirect("/admin?status=invalid");
    }

    try
    {
        var result = await api.UpdateSiteAsync(
            token,
            request);

        if (result == System.Net.HttpStatusCode.Unauthorized ||
            result == System.Net.HttpStatusCode.Forbidden)
        {
            return Results.Redirect("/login?error=expired");
        }

        return Results.Redirect(
            result == System.Net.HttpStatusCode.OK
                ? "/admin?status=saved"
                : "/admin?status=error");
    }
    catch (HttpRequestException)
    {
        return Results.Redirect("/admin?status=error");
    }
    catch (TaskCanceledException)
    {
        return Results.Redirect("/admin?status=error");
    }
})
.RequireAuthorization("AdminOnly");

// Existing static content and management endpoints.
app.MapStaticAssets();

DiveHub.Web.AdminDiveSiteWebEndpoints
    .MapAdminDiveSiteWebEndpoints(app);

DiveHub.Web.DiveSitePhotoWebEndpoints
    .MapDiveSitePhotoWebEndpoints(app);

DiveHub.Web.AdminActivityCatalogWebEndpoints
    .MapAdminActivityCatalogWebEndpoints(app);

DiveHub.Web.ActivityPhotoWebEndpoints
    .MapActivityPhotoWebEndpoints(app);

DiveHub.Web.OperationsCatalogWebEndpoints
    .MapOperationsCatalogWebEndpoints(app);

DiveHub.Web.InstructorPhotoWebEndpoints
    .MapInstructorPhotoWebEndpoints(app);

// NEW: Customer registration and login endpoints.
DiveHub.Web.CustomerAccountWebEndpoints
    .MapCustomerAccountWebEndpoints(app);

// Existing reservation endpoints.
DiveHub.Web.AdminReservationWebEndpoints
    .MapAdminReservationWebEndpoints(app);

DiveHub.Web.CustomerBookingWebEndpoints
    .MapCustomerBookingWebEndpoints(app);

DiveHub.Web.CommerceWebEndpoints
    .MapCommerceWebEndpoints(app);

DiveHub.Web.DiveLogbookWebEndpoints
    .MapDiveLogbookWebEndpoints(app);

app.MapGet("/health", () => Results.Ok(new
{
    status = "running",
    app = "Dive Hub Web"
}));

app.MapRazorComponents<App>();

app.Run();
