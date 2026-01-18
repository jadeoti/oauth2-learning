using System.Security.Cryptography;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();

builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.Cookie.Name = "clienta.sid";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.IdleTimeout = TimeSpan.FromHours(8);
});

builder.Services.AddHttpClient("identity", client =>
{
    var baseUrl = (builder.Configuration["Identity:BaseUrl"] ?? "http://localhost:5229").TrimEnd('/');
    client.BaseAddress = new Uri(baseUrl);
});

builder.Services.AddHttpClient("profile", client =>
{
    var baseUrl = (builder.Configuration["Profile:BaseUrl"] ?? "https://localhost:7003").TrimEnd('/');
    client.BaseAddress = new Uri(baseUrl);
})
// Learning-only: local dev cert might be untrusted.
.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
});

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseRouting();

app.UseSession();

app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

// ----------------------
// 3-legged OAuth endpoints
// ----------------------

app.MapGet("/login", (HttpContext ctx) =>
{
    // Start Authorization Code + PKCE
    var clientId = ctx.RequestServices.GetRequiredService<IConfiguration>()["OAuth:ClientId"] ?? "client-app-a";
    var redirectUri = ctx.RequestServices.GetRequiredService<IConfiguration>()["OAuth:RedirectUri"] ?? "https://localhost:7095/signin-oidc";
    var scope = ctx.RequestServices.GetRequiredService<IConfiguration>()["OAuth:Scope"] ?? "profile:read";

    var state = Base64UrlEncode(RandomNumberGenerator.GetBytes(16));
    var codeVerifier = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    var codeChallenge = Sha256Base64Url(codeVerifier);

    ctx.Session.SetString("oauth_state", state);
    ctx.Session.SetString("pkce_verifier", codeVerifier);

    var authorizeUrl = Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(
        "/authorize",
        new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = clientId,
            ["redirect_uri"] = redirectUri,
            ["scope"] = scope,
            ["state"] = state,
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256"
        }!
    );

    // NOTE: this is relative to IdentityService base URL because we use it as the host for /authorize.
    var identityBaseUrl = (ctx.RequestServices.GetRequiredService<IConfiguration>()["Identity:BaseUrl"] ?? "http://localhost:5229").TrimEnd('/');
    return Results.Redirect(identityBaseUrl + authorizeUrl);
});

app.MapGet("/signin-oidc", async (HttpContext ctx, IHttpClientFactory httpClientFactory) =>
{
    // Callback handler for Authorization Code
    var code = ctx.Request.Query["code"].ToString();
    var state = ctx.Request.Query["state"].ToString();
    var error = ctx.Request.Query["error"].ToString();
    var errorDescription = ctx.Request.Query["error_description"].ToString();

    if (!string.IsNullOrWhiteSpace(error))
    {
        return Results.Content($"OAuth error: {System.Net.WebUtility.HtmlEncode(error)} {System.Net.WebUtility.HtmlEncode(errorDescription)}", "text/plain");
    }

    var expectedState = ctx.Session.GetString("oauth_state");
    if (string.IsNullOrWhiteSpace(expectedState) || !string.Equals(expectedState, state, StringComparison.Ordinal))
    {
        return Results.Content("State mismatch. Possible CSRF.", "text/plain");
    }

    var codeVerifier = ctx.Session.GetString("pkce_verifier");
    if (string.IsNullOrWhiteSpace(codeVerifier))
    {
        return Results.Content("Missing PKCE verifier in session.", "text/plain");
    }

    if (string.IsNullOrWhiteSpace(code))
    {
        return Results.Content("Missing authorization code.", "text/plain");
    }

    var cfg = ctx.RequestServices.GetRequiredService<IConfiguration>();
    var clientId = cfg["OAuth:ClientId"] ?? "client-app-a";
    var redirectUri = cfg["OAuth:RedirectUri"] ?? "https://localhost:7095/signin-oidc";

    var identityClient = httpClientFactory.CreateClient("identity");
    using var tokenResp = await identityClient.PostAsync("/token", new FormUrlEncodedContent(new Dictionary<string, string>
    {
        ["grant_type"] = "authorization_code",
        ["client_id"] = clientId,
        ["code"] = code,
        ["redirect_uri"] = redirectUri,
        ["code_verifier"] = codeVerifier
    }));

    var body = await tokenResp.Content.ReadAsStringAsync();
    if (!tokenResp.IsSuccessStatusCode)
    {
        return Results.Content($"Token exchange failed: HTTP {(int)tokenResp.StatusCode}\n{body}", "text/plain");
    }

    var json = JsonDocument.Parse(body).RootElement;
    var accessToken = json.GetProperty("access_token").GetString();
    var scope = json.TryGetProperty("scope", out var scopeEl) ? scopeEl.GetString() : null;

    if (string.IsNullOrWhiteSpace(accessToken))
    {
        return Results.Content("Token response missing access_token.", "text/plain");
    }

    ctx.Session.SetString("access_token", accessToken);
    if (!string.IsNullOrWhiteSpace(scope)) ctx.Session.SetString("access_scope", scope);

    // Clean up one-time values
    ctx.Session.Remove("oauth_state");
    ctx.Session.Remove("pkce_verifier");

    return Results.Redirect("/");
});

app.MapPost("/logout", (HttpContext ctx) =>
{
    ctx.Session.Remove("access_token");
    ctx.Session.Remove("access_scope");
    return Results.Redirect("/");
});

app.Run();

static string Base64UrlEncode(byte[] data)
{
    return Convert.ToBase64String(data)
        .TrimEnd('=')
        .Replace('+', '-')
        .Replace('/', '_');
}

static string Sha256Base64Url(string input)
{
    var bytes = System.Text.Encoding.ASCII.GetBytes(input);
    var hash = SHA256.HashData(bytes);
    return Base64UrlEncode(hash);
}
