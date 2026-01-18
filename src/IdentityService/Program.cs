using System.Collections.Concurrent;
using System.Security.Cryptography;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
	options.Cookie.Name = "identity.sid";
	options.Cookie.HttpOnly = true;
	options.Cookie.SameSite = SameSiteMode.Lax;
	options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
	options.IdleTimeout = TimeSpan.FromHours(8);
});

var app = builder.Build();

app.UseSession();

// ----------------------
// In-memory data stores
// ----------------------

var users = new Dictionary<string, DemoUser>(StringComparer.OrdinalIgnoreCase)
{
	// demo password: "password" (not hashed; learning only)
	["alice@example.com"] = new DemoUser("user-alice", "alice@example.com", "password", "Alice"),
	["bob@example.com"] = new DemoUser("user-bob", "bob@example.com", "password", "Bob")
};

var clients = new Dictionary<string, OAuthClient>(StringComparer.Ordinal)
{
	// Public client for Authorization Code + PKCE
	["client-app-a"] = new OAuthClient(
		ClientId: "client-app-a",
		ClientSecret: null,
		RedirectUris: ["https://localhost:7095/signin-oidc"],
		AllowedGrantTypes: ["authorization_code"],
		AllowedScopes: ["profile:read", "profile:write"],
		IsConfidential: false
	),

	// Confidential client for Client Credentials
	["client-app-b"] = new OAuthClient(
		ClientId: "client-app-b",
		ClientSecret: "client-app-b-secret",
		RedirectUris: [],
		AllowedGrantTypes: ["client_credentials"],
		AllowedScopes: ["admin:read"],
		IsConfidential: true
	)
};

var authCodes = new ConcurrentDictionary<string, AuthorizationCode>();
var accessTokens = new ConcurrentDictionary<string, AccessTokenRecord>();

// ----------------------
// Helpers
// ----------------------

static string? GetUserId(HttpContext ctx) => ctx.Session.GetString("user_id");
static void SignIn(HttpContext ctx, string userId) => ctx.Session.SetString("user_id", userId);
static void SignOut(HttpContext ctx) => ctx.Session.Remove("user_id");

static string CreateOpaqueToken(int bytes = 32)
{
	var data = RandomNumberGenerator.GetBytes(bytes);
	return Base64UrlEncode(data);
}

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

static IResult OAuthError(string redirectUri, string error, string? description = null, string? state = null)
{
	var qs = new Dictionary<string, string?>
	{
		["error"] = error,
		["error_description"] = description,
		["state"] = state
	};
	var url = Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(redirectUri, qs!);
	return Results.Redirect(url);
}

static string NormalizeScope(string? scope)
{
	if (string.IsNullOrWhiteSpace(scope)) return string.Empty;
	var parts = scope.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
	return string.Join(' ', parts.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal));
}

static bool ScopeIsSubset(string requestedScope, IReadOnlyCollection<string> allowedScopes)
{
	if (string.IsNullOrWhiteSpace(requestedScope)) return true;
	var req = requestedScope.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
	return req.All(s => allowedScopes.Contains(s, StringComparer.Ordinal));
}

static bool IsRedirectUriAllowed(string redirectUri, IReadOnlyList<string> allowedRedirectUris)
{
	if (allowedRedirectUris.Contains(redirectUri, StringComparer.Ordinal))
	{
		return true;
	}

	// Learning-friendly relaxation:
	// If the client registered a localhost redirect, accept the same host+port+path
	// even if the scheme differs (http/https). This avoids getting blocked by local
	// dev cert / launch profile differences during the tutorial.
	if (Uri.TryCreate(redirectUri, UriKind.Absolute, out var incoming) &&
		string.Equals(incoming.Host, "localhost", StringComparison.OrdinalIgnoreCase))
	{
		foreach (var allowed in allowedRedirectUris)
		{
			if (!Uri.TryCreate(allowed, UriKind.Absolute, out var reg)) continue;
			if (!string.Equals(reg.Host, "localhost", StringComparison.OrdinalIgnoreCase)) continue;

			if (incoming.Port == reg.Port &&
				string.Equals(incoming.AbsolutePath, reg.AbsolutePath, StringComparison.Ordinal))
			{
				return true;
			}
		}
	}

	return false;
}

// ----------------------
// Routes
// ----------------------

app.MapGet("/", () => Results.Text("Identity Service running. Try /authorize, /token, /introspect", "text/plain"));

// Simple login UI (demo only)
app.MapGet("/login", (HttpContext ctx, string? returnUrl) =>
{
	return Results.Content($"""
<!doctype html>
<html>
  <head><meta charset=\"utf-8\"><title>Login</title></head>
  <body>
	<h1>Identity Service Login</h1>
	<p>Demo users: <code>alice@example.com</code> / <code>password</code> and <code>bob@example.com</code> / <code>password</code></p>
	<form method=\"post\" action=\"/login\">
	  <input type=\"hidden\" name=\"returnUrl\" value=\"{System.Net.WebUtility.HtmlEncode(returnUrl ?? "/")}\" />
	  <label>Email <input name=\"email\" /></label><br />
	  <label>Password <input name=\"password\" type=\"password\" /></label><br />
	  <button type=\"submit\">Sign in</button>
	</form>
  </body>
</html>
""", "text/html");
});

app.MapPost("/login", async (HttpContext ctx) =>
{
	var form = await ctx.Request.ReadFormAsync();
	var email = form["email"].ToString();
	var password = form["password"].ToString();
	var returnUrl = form["returnUrl"].ToString();

	if (!users.TryGetValue(email, out var user) || user.Password != password)
	{
		return Results.Content("<p>Invalid credentials. <a href=\"/login\">Try again</a>.</p>", "text/html");
	}

	SignIn(ctx, user.Id);
	return Results.Redirect(string.IsNullOrWhiteSpace(returnUrl) ? "/" : returnUrl);
});

app.MapPost("/logout", (HttpContext ctx) =>
{
	SignOut(ctx);
	return Results.Redirect("/");
});

// OAuth2 Authorization Endpoint (Authorization Code + PKCE)
app.MapGet("/authorize", (HttpContext ctx) =>
{
	var q = ctx.Request.Query;

	var responseType = q["response_type"].ToString();
	var clientId = q["client_id"].ToString();
	var redirectUri = q["redirect_uri"].ToString();
	var scope = NormalizeScope(q["scope"].ToString());
	var state = q["state"].ToString();
	var codeChallenge = q["code_challenge"].ToString();
	var codeChallengeMethod = q["code_challenge_method"].ToString();

	if (!string.Equals(responseType, "code", StringComparison.Ordinal))
	{
		return Results.BadRequest(new { error = "unsupported_response_type" });
	}

	if (!clients.TryGetValue(clientId, out var client))
	{
		return Results.BadRequest(new { error = "invalid_client" });
	}

	if (!client.AllowedGrantTypes.Contains("authorization_code", StringComparer.Ordinal))
	{
		return Results.BadRequest(new { error = "unauthorized_client" });
	}

	if (!IsRedirectUriAllowed(redirectUri, client.RedirectUris))
	{
		return Results.BadRequest(new { error = "invalid_request", error_description = "redirect_uri not registered" });
	}

	if (!ScopeIsSubset(scope, client.AllowedScopes))
	{
		return OAuthError(redirectUri, "invalid_scope", "requested scope not allowed for client", state);
	}

	if (string.IsNullOrWhiteSpace(codeChallenge) || !string.Equals(codeChallengeMethod, "S256", StringComparison.Ordinal))
	{
		return OAuthError(redirectUri, "invalid_request", "PKCE required (code_challenge_method=S256)", state);
	}

	var userId = GetUserId(ctx);
	if (string.IsNullOrWhiteSpace(userId))
	{
		// Redirect to login, then come back here.
		var returnUrl = ctx.Request.Path + ctx.Request.QueryString;
		// IMPORTANT: returnUrl is a URL-ish value that will be placed into HTML later.
		// We only URL-encode here; HTML-encoding is handled in the login page.
		return Results.Redirect("/login?returnUrl=" + Uri.EscapeDataString(returnUrl));
	}

	// Consent screen (demo: a single confirm button)
	return Results.Content($"""
<!doctype html>
<html>
  <head><meta charset=\"utf-8\"><title>Consent</title></head>
  <body>
	<h1>Consent</h1>
	<p>Client <code>{System.Net.WebUtility.HtmlEncode(clientId)}</code> is requesting:</p>
	<ul>
	  {(string.IsNullOrWhiteSpace(scope) ? "<li><em>(no scopes requested)</em></li>" : string.Join("", scope.Split(' ').Select(s => $"<li><code>{System.Net.WebUtility.HtmlEncode(s)}</code></li>")))}
	</ul>
	<form method=\"post\" action=\"/authorize\">
	  <input type=\"hidden\" name=\"client_id\" value=\"{System.Net.WebUtility.HtmlEncode(clientId)}\" />
	  <input type=\"hidden\" name=\"redirect_uri\" value=\"{System.Net.WebUtility.HtmlEncode(redirectUri)}\" />
	  <input type=\"hidden\" name=\"scope\" value=\"{System.Net.WebUtility.HtmlEncode(scope)}\" />
	  <input type=\"hidden\" name=\"state\" value=\"{System.Net.WebUtility.HtmlEncode(state)}\" />
	  <input type=\"hidden\" name=\"code_challenge\" value=\"{System.Net.WebUtility.HtmlEncode(codeChallenge)}\" />
	  <button name=\"decision\" value=\"allow\" type=\"submit\">Allow</button>
	  <button name=\"decision\" value=\"deny\" type=\"submit\">Deny</button>
	</form>
  </body>
</html>
""", "text/html");
});

app.MapPost("/authorize", async (HttpContext ctx) =>
{
	var userId = GetUserId(ctx);
	if (string.IsNullOrWhiteSpace(userId))
	{
		return Results.Redirect("/login");
	}

	var form = await ctx.Request.ReadFormAsync();
	var clientId = form["client_id"].ToString();
	var redirectUri = form["redirect_uri"].ToString();
	var scope = NormalizeScope(form["scope"].ToString());
	var state = form["state"].ToString();
	var decision = form["decision"].ToString();
	var codeChallenge = form["code_challenge"].ToString();

	if (!clients.TryGetValue(clientId, out var client) || !IsRedirectUriAllowed(redirectUri, client.RedirectUris))
	{
		return Results.BadRequest(new { error = "invalid_request" });
	}

	if (!ScopeIsSubset(scope, client.AllowedScopes))
	{
		return OAuthError(redirectUri, "invalid_scope", "requested scope not allowed for client", state);
	}

	if (!string.Equals(decision, "allow", StringComparison.Ordinal))
	{
		return OAuthError(redirectUri, "access_denied", "user denied request", state);
	}

	var code = CreateOpaqueToken(bytes: 24);
	authCodes[code] = new AuthorizationCode(
		Code: code,
		ClientId: clientId,
		RedirectUri: redirectUri,
		UserId: userId,
		Scope: scope,
		CodeChallenge: codeChallenge,
		ExpiresAtUtc: DateTimeOffset.UtcNow.AddMinutes(2)
	);

	var url = Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(redirectUri, new Dictionary<string, string?>
	{
		["code"] = code,
		["state"] = state
	}!);

	return Results.Redirect(url);
});

// OAuth2 Token Endpoint
app.MapPost("/token", async (HttpContext ctx) =>
{
	var form = await ctx.Request.ReadFormAsync();
	var grantType = form["grant_type"].ToString();

	if (string.Equals(grantType, "authorization_code", StringComparison.Ordinal))
	{
		var clientId = form["client_id"].ToString();
		var code = form["code"].ToString();
		var redirectUri = form["redirect_uri"].ToString();
		var codeVerifier = form["code_verifier"].ToString();

		if (!clients.TryGetValue(clientId, out var client))
		{
			return Results.Json(new { error = "invalid_client" }, statusCode: 400);
		}

		if (!client.AllowedGrantTypes.Contains("authorization_code", StringComparer.Ordinal))
		{
			return Results.Json(new { error = "unauthorized_client" }, statusCode: 400);
		}

		if (!authCodes.TryRemove(code, out var authCode))
		{
			return Results.Json(new { error = "invalid_grant", error_description = "code not found" }, statusCode: 400);
		}

		if (authCode.ExpiresAtUtc < DateTimeOffset.UtcNow)
		{
			return Results.Json(new { error = "invalid_grant", error_description = "code expired" }, statusCode: 400);
		}

		if (!string.Equals(authCode.ClientId, clientId, StringComparison.Ordinal) ||
			!string.Equals(authCode.RedirectUri, redirectUri, StringComparison.Ordinal))
		{
			return Results.Json(new { error = "invalid_grant", error_description = "code mismatch" }, statusCode: 400);
		}

		var computedChallenge = Sha256Base64Url(codeVerifier);
		if (!string.Equals(computedChallenge, authCode.CodeChallenge, StringComparison.Ordinal))
		{
			return Results.Json(new { error = "invalid_grant", error_description = "PKCE verification failed" }, statusCode: 400);
		}

		var accessToken = CreateOpaqueToken();
		var expires = DateTimeOffset.UtcNow.AddMinutes(10);

		accessTokens[accessToken] = new AccessTokenRecord(
			Token: accessToken,
			ClientId: clientId,
			Subject: authCode.UserId,
			Scope: authCode.Scope,
			ExpiresAtUtc: expires
		);

		// Optional refresh token for learning
		var refreshToken = CreateOpaqueToken(bytes: 48);
		// For simplicity we won't implement refresh grant yet; still useful to see in the response.

		return Results.Json(new
		{
			access_token = accessToken,
			token_type = "Bearer",
			expires_in = (int)(expires - DateTimeOffset.UtcNow).TotalSeconds,
			scope = authCode.Scope,
			refresh_token = refreshToken
		});
	}

	if (string.Equals(grantType, "client_credentials", StringComparison.Ordinal))
	{
		var clientId = form["client_id"].ToString();
		var clientSecret = form["client_secret"].ToString();
		var scope = NormalizeScope(form["scope"].ToString());

		if (!clients.TryGetValue(clientId, out var client) || !client.IsConfidential)
		{
			return Results.Json(new { error = "invalid_client" }, statusCode: 401);
		}

		if (!string.Equals(client.ClientSecret, clientSecret, StringComparison.Ordinal))
		{
			return Results.Json(new { error = "invalid_client" }, statusCode: 401);
		}

		if (!client.AllowedGrantTypes.Contains("client_credentials", StringComparer.Ordinal))
		{
			return Results.Json(new { error = "unauthorized_client" }, statusCode: 400);
		}

		if (!ScopeIsSubset(scope, client.AllowedScopes))
		{
			return Results.Json(new { error = "invalid_scope" }, statusCode: 400);
		}

		var accessToken = CreateOpaqueToken();
		var expires = DateTimeOffset.UtcNow.AddMinutes(10);

		accessTokens[accessToken] = new AccessTokenRecord(
			Token: accessToken,
			ClientId: clientId,
			Subject: null,
			Scope: scope,
			ExpiresAtUtc: expires
		);

		return Results.Json(new
		{
			access_token = accessToken,
			token_type = "Bearer",
			expires_in = (int)(expires - DateTimeOffset.UtcNow).TotalSeconds,
			scope = scope
		});
	}

	return Results.Json(new { error = "unsupported_grant_type" }, statusCode: 400);
});

// Token introspection endpoint (for ProfileService)
app.MapPost("/introspect", async (HttpContext ctx) =>
{
	// Accept either form-encoded or JSON
	string? token = null;
	if (ctx.Request.HasFormContentType)
	{
		var form = await ctx.Request.ReadFormAsync();
		token = form["token"].ToString();
	}
	else
	{
		var body = await ctx.Request.ReadFromJsonAsync<IntrospectRequest>();
		token = body?.token;
	}

	if (string.IsNullOrWhiteSpace(token))
	{
		return Results.Json(new { active = false });
	}

	if (!accessTokens.TryGetValue(token, out var record) || record.ExpiresAtUtc < DateTimeOffset.UtcNow)
	{
		return Results.Json(new { active = false });
	}

	return Results.Json(new
	{
		active = true,
		client_id = record.ClientId,
		sub = record.Subject,
		scope = record.Scope,
		exp = record.ExpiresAtUtc.ToUnixTimeSeconds()
	});
});

app.Run();

// ----------------------
// Types
// ----------------------

record DemoUser(string Id, string Email, string Password, string DisplayName);

record OAuthClient(
	string ClientId,
	string? ClientSecret,
	IReadOnlyList<string> RedirectUris,
	IReadOnlyList<string> AllowedGrantTypes,
	IReadOnlyList<string> AllowedScopes,
	bool IsConfidential
);

record AuthorizationCode(
	string Code,
	string ClientId,
	string RedirectUri,
	string UserId,
	string Scope,
	string CodeChallenge,
	DateTimeOffset ExpiresAtUtc
);

record AccessTokenRecord(
	string Token,
	string ClientId,
	string? Subject,
	string Scope,
	DateTimeOffset ExpiresAtUtc
);

record IntrospectRequest(string token);
