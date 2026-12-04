using MediaLib.Web.Components;
using MediaLib.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Components.Authorization;

var builder = WebApplication.CreateBuilder(args);
var urlApi = builder.Configuration["Api:Url"] ?? "http://localhost:5032";

builder.Services.AddRazorComponents().AddInteractiveServerComponents();

// Authentification côté Blazor : l'état vient du JWT de l'API, pas d'un cookie.
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAuthorization();
builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, AutorisationGereeParBlazor>();
builder.Services.AddScoped<MediaLibAuthStateProvider>();
builder.Services.AddScoped<AuthenticationStateProvider>(sp => sp.GetRequiredService<MediaLibAuthStateProvider>());

builder.Services.AddHttpClient("api", c => c.BaseAddress = new Uri(urlApi));
builder.Services.AddHttpClient<ApiClient>(c => c.BaseAddress = new Uri(urlApi));

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}
// En-têtes de sécurité et CSP : scripts du site uniquement ; polices Google ; SignalR (WebSocket) vers le même site.
app.Use(async (http, suite) =>
{
    var h = http.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "strict-origin-when-cross-origin";
    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    h["Content-Security-Policy"] =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; " +
        "font-src 'self' https://fonts.gstatic.com; img-src 'self' data: https:; connect-src 'self' ws: wss:; " +
        "frame-ancestors 'none'; base-uri 'self'; form-action 'self'; object-src 'none'";
    await suite();
});
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();

/// <summary>
/// Le jeton vit dans le navigateur : la requête HTTP initiale ne le porte pas. Les pages [Authorize] sont donc
/// laissées passer ici, et c'est AuthorizeRouteView (côté Blazor) qui applique les rôles et redirige vers la connexion.
/// </summary>
internal sealed class AutorisationGereeParBlazor : IAuthorizationMiddlewareResultHandler
{
    public Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult) => next(context);
}
