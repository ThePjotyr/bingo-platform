using System.Security.Claims;
using System.Threading.RateLimiting;
using Bingo.Api.Data;
using Bingo.Api.Domain;
using Bingo.Api.Options;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Bingo.Api.Security;

public static class AuthExtensions
{
    public const string AuthScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    public const string StampClaim = "bingo:stamp";
    public const string AuthRatePolicy = "auth";

    public static IServiceCollection AddBingoAuth(this IServiceCollection services, BingoOptions options, IWebHostEnvironment env)
    {
        var isHttpsOrigin = options.PublicOrigin.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

        services
            .AddAuthentication(AuthScheme)
            .AddCookie(AuthScheme, o =>
            {
                o.Cookie.Name = "Bingo.Auth";
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.Cookie.SecurePolicy = isHttpsOrigin ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
                o.ExpireTimeSpan = TimeSpan.FromDays(30);
                o.SlidingExpiration = true;
                o.Events = new CookieAuthenticationEvents
                {
                    OnRedirectToLogin = ctx =>
                    {
                        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return Task.CompletedTask;
                    },
                    OnRedirectToAccessDenied = ctx =>
                    {
                        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                        return Task.CompletedTask;
                    },
                    OnValidatePrincipal = async ctx =>
                    {
                        var userIdStr = ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                        var stamp = ctx.Principal?.FindFirstValue(StampClaim);
                        if (!int.TryParse(userIdStr, out var userId) || string.IsNullOrEmpty(stamp))
                        {
                            ctx.RejectPrincipal();
                            await ctx.HttpContext.SignOutAsync(AuthScheme);
                            return;
                        }

                        var db = ctx.HttpContext.RequestServices.GetRequiredService<BingoDbContext>();
                        var user = await db.Users
                            .AsNoTracking()
                            .Where(u => u.Id == userId)
                            .Select(u => new { u.SecurityStamp, u.IsDisabled })
                            .FirstOrDefaultAsync(ctx.HttpContext.RequestAborted);

                        if (user is null || user.IsDisabled || !string.Equals(user.SecurityStamp, stamp, StringComparison.Ordinal))
                        {
                            ctx.RejectPrincipal();
                            await ctx.HttpContext.SignOutAsync(AuthScheme);
                        }
                    },
                };
            });

        services.AddAuthorization();

        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(AuthRatePolicy, ctx =>
            {
                if (env.IsEnvironment("Testing"))
                {
                    return RateLimitPartition.GetNoLimiter("testing");
                }

                var key = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 20,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                });
            });
        });

        return services;
    }

    public static ClaimsPrincipal BuildPrincipal(User user)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new(ClaimTypes.Name, user.Username),
            new(StampClaim, user.SecurityStamp),
        };
        if (user.IsAdmin)
        {
            claims.Add(new Claim(ClaimTypes.Role, "Admin"));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, AuthScheme));
    }

    public static int? GetUserId(this ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(raw, out var id) ? id : null;
    }

    public static IApplicationBuilder UseBingoCsrfGuard(this IApplicationBuilder app)
    {
        return app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/api") &&
                (HttpMethods.IsPost(ctx.Request.Method) ||
                 HttpMethods.IsPut(ctx.Request.Method) ||
                 HttpMethods.IsPatch(ctx.Request.Method) ||
                 HttpMethods.IsDelete(ctx.Request.Method)))
            {
                var hasHeader =
                    ctx.Request.Headers.ContainsKey("X-Bingo-Request") ||
                    ctx.Request.Headers.ContainsKey("X-Requested-With");

                if (!hasHeader)
                {
                    ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await ctx.Response.WriteAsJsonAsync(new { error = "Missing X-Bingo-Request header." });
                    return;
                }
            }

            await next();
        });
    }
}
