using System.Net.Http.Headers;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

// Config: where to introspect tokens
builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
{
	// Default assumes IdentityService runs locally. Use HTTP by default to avoid dev-cert trust issues.
	["Identity:BaseUrl"] = builder.Configuration["Identity:BaseUrl"] ?? "http://localhost:5229"
});

builder.Services.AddHttpClient("identity", client =>
{
	var baseUrl = builder.Configuration["Identity:BaseUrl"]!.TrimEnd('/');
	client.BaseAddress = new Uri(baseUrl);
})
;

var app = builder.Build();

app.MapGet("/", () => Results.Text("Profile Service running. Protected endpoints: /admin/metrics, /profile/me", "text/plain"));

// ----------------------
// Protected endpoints
// ----------------------

app.MapGet("/admin/metrics", async (HttpContext ctx, IHttpClientFactory httpClientFactory) =>
{
	var principal = await AuthenticateAsync(ctx, httpClientFactory);
	if (principal is null)
	{
		return Results.Unauthorized();
	}

	if (!principal.HasScope("admin:read"))
	{
		return Results.Forbid();
	}

	return Results.Json(new
	{
		service = "ProfileService",
		timeUtc = DateTimeOffset.UtcNow,
		message = "Metrics are protected by admin:read",
		client_id = principal.ClientId
	});
});

app.MapGet("/profile/me", async (HttpContext ctx, IHttpClientFactory httpClientFactory) =>
{
	var principal = await AuthenticateAsync(ctx, httpClientFactory);
	if (principal is null)
	{
		return Results.Unauthorized();
	}

	if (!principal.HasScope("profile:read"))
	{
		return Results.Forbid();
	}

	if (string.IsNullOrWhiteSpace(principal.Subject))
	{
		return Results.BadRequest(new { error = "no_subject", error_description = "profile endpoints require a user (sub)" });
	}

	// Demo data (in a real service you'd load from a DB)
	return Results.Json(new
	{
		id = principal.Subject,
		displayName = principal.Subject,
		note = "This is demo profile data from ProfileService."
	});
});

app.MapPut("/profile/me", async (HttpContext ctx, IHttpClientFactory httpClientFactory) =>
{
	var principal = await AuthenticateAsync(ctx, httpClientFactory);
	if (principal is null)
	{
		return Results.Unauthorized();
	}

	if (!principal.HasScope("profile:write"))
	{
		return Results.Forbid();
	}

	if (string.IsNullOrWhiteSpace(principal.Subject))
	{
		return Results.BadRequest(new { error = "no_subject", error_description = "profile endpoints require a user (sub)" });
	}

	var update = await ctx.Request.ReadFromJsonAsync<ProfileUpdate>();
	if (update is null || string.IsNullOrWhiteSpace(update.displayName))
	{
		return Results.BadRequest(new { error = "invalid_request", error_description = "displayName is required" });
	}

	// Demo: just echo what would have been saved.
	return Results.Json(new
	{
		id = principal.Subject,
		displayName = update.displayName,
		saved = true
	});
});

app.Run();

// ----------------------
// Auth helpers
// ----------------------

static async Task<TokenPrincipal?> AuthenticateAsync(HttpContext ctx, IHttpClientFactory httpClientFactory)
{
	if (!ctx.Request.Headers.TryGetValue("Authorization", out var authHeaders))
	{
		return null;
	}

	if (!AuthenticationHeaderValue.TryParse(authHeaders.ToString(), out var headerValue))
	{
		return null;
	}

	if (!string.Equals(headerValue.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase))
	{
		return null;
	}

	var token = headerValue.Parameter;
	if (string.IsNullOrWhiteSpace(token))
	{
		return null;
	}

	var client = httpClientFactory.CreateClient("identity");

	// Introspect opaque token
	using var content = new FormUrlEncodedContent(new Dictionary<string, string>
	{
		["token"] = token
	});

	HttpResponseMessage resp;
	try
	{
		resp = await client.PostAsync("/introspect", content);
	}
	catch
	{
		// Identity service unreachable.
		return null;
	}

	if (!resp.IsSuccessStatusCode)
	{
		return null;
	}

	var json = await resp.Content.ReadAsStringAsync();
	var doc = JsonDocument.Parse(json);
	var root = doc.RootElement;

	if (!root.TryGetProperty("active", out var activeEl) || activeEl.ValueKind != JsonValueKind.True)
	{
		return null;
	}

	var clientId = root.TryGetProperty("client_id", out var cidEl) ? cidEl.GetString() : null;
	var sub = root.TryGetProperty("sub", out var subEl) ? subEl.GetString() : null;
	var scope = root.TryGetProperty("scope", out var scopeEl) ? scopeEl.GetString() : string.Empty;

	if (string.IsNullOrWhiteSpace(clientId))
	{
		return null;
	}

	return new TokenPrincipal(clientId, sub, scope ?? string.Empty);
}

record TokenPrincipal(string ClientId, string? Subject, string Scope)
{
	public bool HasScope(string requiredScope)
	{
		if (string.IsNullOrWhiteSpace(requiredScope)) return true;
		var scopes = Scope.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		return scopes.Contains(requiredScope, StringComparer.Ordinal);
	}
}

record ProfileUpdate(string displayName);
