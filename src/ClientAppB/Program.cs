using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

// ClientAppB (2-legged OAuth / Client Credentials)
//
// This app represents a *confidential client* (server-to-server).
// It authenticates itself to IdentityService with client_id + client_secret,
// receives an access token, then calls ProfileService /admin/metrics.

var config = new ConfigurationBuilder()
	.SetBasePath(AppContext.BaseDirectory)
	.AddJsonFile("appsettings.json", optional: true)
	.AddEnvironmentVariables()
	.AddCommandLine(args)
	.Build();

var identityBaseUrl = (config["Identity:BaseUrl"] ?? "http://localhost:5229").TrimEnd('/');
var tokenPath = config["Identity:TokenPath"] ?? "/token";

var profileBaseUrl = (config["Profile:BaseUrl"] ?? "https://localhost:7003").TrimEnd('/');
var metricsPath = config["Profile:MetricsPath"] ?? "/admin/metrics";

var clientId = config["OAuth:ClientId"] ?? "client-app-b";
var clientSecret = config["OAuth:ClientSecret"] ?? "client-app-b-secret";
var scope = config["OAuth:Scope"] ?? "admin:read";

using var identityHttp = new HttpClient
{
	BaseAddress = new Uri(identityBaseUrl)
};

// ProfileService is HTTPS in our dev setup; the dev cert might be untrusted.
// Learning-only: ignore cert errors for the local https endpoint.
using var profileHttp = new HttpClient(new HttpClientHandler
{
	ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
})
{
	BaseAddress = new Uri(profileBaseUrl)
};

Console.WriteLine("ClientAppB (2-legged OAuth / Client Credentials)");
Console.WriteLine($"Identity: {identityBaseUrl}{tokenPath}");
Console.WriteLine($"Profile:  {profileBaseUrl}{metricsPath}");
Console.WriteLine($"ClientId: {clientId}");
Console.WriteLine($"Scope:    {scope}");
Console.WriteLine();

// 1) Request token
var tokenRequest = new Dictionary<string, string>
{
	["grant_type"] = "client_credentials",
	["client_id"] = clientId,
	["client_secret"] = clientSecret,
	["scope"] = scope
};

using var tokenResp = await identityHttp.PostAsync(tokenPath, new FormUrlEncodedContent(tokenRequest));
var tokenBody = await tokenResp.Content.ReadAsStringAsync();

if (!tokenResp.IsSuccessStatusCode)
{
	Console.Error.WriteLine("Token request failed:");
	Console.Error.WriteLine($"HTTP {(int)tokenResp.StatusCode} {tokenResp.ReasonPhrase}");
	Console.Error.WriteLine(tokenBody);
	return 1;
}

var tokenJson = JsonDocument.Parse(tokenBody).RootElement;
var accessToken = tokenJson.GetProperty("access_token").GetString();
var expiresIn = tokenJson.TryGetProperty("expires_in", out var expEl) ? expEl.GetInt32() : (int?)null;

if (string.IsNullOrWhiteSpace(accessToken))
{
	Console.Error.WriteLine("Token response did not include access_token.");
	Console.Error.WriteLine(tokenBody);
	return 1;
}

Console.WriteLine("✅ Got access token");
Console.WriteLine($"expires_in: {expiresIn}");
Console.WriteLine($"token:      {accessToken}");
Console.WriteLine();

// 2) Call resource server
profileHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
try
{
	using var metricsResp = await profileHttp.GetAsync(metricsPath);
	var metricsBody = await metricsResp.Content.ReadAsStringAsync();

	Console.WriteLine("Calling ProfileService /admin/metrics...");
	Console.WriteLine($"HTTP {(int)metricsResp.StatusCode} {metricsResp.ReasonPhrase}");
	Console.WriteLine(metricsBody);

	return metricsResp.IsSuccessStatusCode ? 0 : 2;
}
catch (HttpRequestException ex)
{
	Console.Error.WriteLine("Failed to call ProfileService.");
	Console.Error.WriteLine($"Target: {profileBaseUrl}{metricsPath}");
	Console.Error.WriteLine($"Error: {ex.Message}");
	Console.Error.WriteLine("Make sure ProfileService is running (https://localhost:7003 by default). ");
	return 3;
}
