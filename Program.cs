using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.IdentityModel.Tokens;
using System.Security.Claims;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

// ── Authentication ──────────────────────────────────────────────────────────
// Cookie auth (primary, for the web app) + JWT Bearer (for other API purposes).
// The JWT scheme is also registered, which is what triggers the bug:
// after a reconnect the SignalR JS client sends the Azure-SignalR-issued JWT
// to *this* server's /negotiate endpoint, and JwtBearer picks it up and
// rejects it (wrong audience), producing a 401.
builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    })
    .AddCookie(options =>
    {
        options.LoginPath = "/login";
        options.Cookie.Name = "ReproAuth";

        options.ForwardDefaultSelector = context =>
        {
            string? auth = context.Request.Headers.Authorization;
            if (!string.IsNullOrEmpty(auth) && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                return JwtBearerDefaults.AuthenticationScheme;
            return null; // fall through to cookies
        };
    })
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = "https://my-app.example.com",
            ValidateAudience = true,
            ValidAudience = "https://my-app.example.com",
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes("super-secret-key-that-is-long-enough-for-hmac-sha-256!!")),
            ValidateLifetime = true,
        };

        // Surface the failure reason in the response so it's easy to diagnose.
        options.Events = new JwtBearerEvents
        {
            OnAuthenticationFailed = ctx =>
            {
                Console.WriteLine($"[JwtBearer] Authentication failed: {ctx.Exception.Message}");
                return Task.CompletedTask;
            },
            OnMessageReceived = ctx =>
            {
                Console.WriteLine($"[JwtBearer] Token received on {ctx.Request.Path}");
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization();

// ── SignalR + Azure SignalR ──────────────────────────────────────────────────
builder.Services
    .AddSignalR()
    .AddAzureSignalR(options =>
    {
        // Connection string goes here or in config.
        // e.g. "Endpoint=https://my-signalr-service.service.signalr.net;AccessKey=...;Version=1.0;"
        // You can also set it via the Azure:SignalR:ConnectionString config key.
    });

var app = builder.Build();

app.UseStaticFiles();

app.UseAuthentication();
app.UseAuthorization();

// ── Minimal login endpoint (cookie) ─────────────────────────────────────────
app.MapGet("/login", async (HttpContext ctx) =>
{
    var claims = new List<Claim>
    {
        new(ClaimTypes.Name, "cookie-user"),
        new(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
    };
    var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
    await ctx.SignInAsync(
        CookieAuthenticationDefaults.AuthenticationScheme,
        new ClaimsPrincipal(identity));
    ctx.Response.Redirect("/");
});

app.MapGet("/logout", async (HttpContext ctx) =>
{
    await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    ctx.Response.Redirect("/login");
});

// ── Hub ─────────────────────────────────────────────────────────────────────
app.MapHub<MyHub>("/myhub");

app.MapFallbackToFile("index.html").RequireAuthorization();

app.Run();

// ── Hub implementation ──────────────────────────────────────────────────────
[Authorize]
public class MyHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        Console.WriteLine($"[Hub] Client connected: {Context.ConnectionId}");
        await Clients.Caller.SendAsync("Welcome", $"Hello, {Context.User?.Identity?.Name ?? "anonymous"}!");
        await base.OnConnectedAsync();
    }

    public async Task Ping(string message)
    {
        Console.WriteLine($"[Hub] Ping from {Context.ConnectionId}: {message}");
        await Clients.Caller.SendAsync("Pong", $"Echo: {message} @ {DateTime.UtcNow:O}");
    }
}
