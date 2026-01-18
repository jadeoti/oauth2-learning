# Tutorial 03 — 3-Legged OAuth (Authorization Code + PKCE) with ClientAppA

This tutorial explains the **3-legged** OAuth story implemented across:

- `IdentityService` (passport office)
- `ClientAppA` (the user-facing travel app)
- `ProfileService` (border checkpoint)

---

## The real-world analogy 🧍🛂✈️

In 3-legged OAuth there are **three parties** involved (that's where "3-legged" comes from):

1. **The User** (resource owner)
   - the person traveling
2. **The Client App** (ClientAppA)
   - the travel app that wants permission to act for the user
3. **The Authorization Server** (IdentityService)
   - the passport office that issues passports

And then there's a fourth party we call the **Resource Server** (ProfileService):
- the border checkpoint checking passports to decide whether to let you in.

---

## Why "3-legged"?

Three trust relationships ("legs"):

1. **User ↔ Authorization Server**: The user proves identity to the passport office
2. **Client ↔ Authorization Server**: The app is registered with the passport office
3. **Client ↔ Resource Server**: The app calls the border checkpoint with the token

```
┌──────────┐      ┌─────────────┐      ┌─────────────────────┐
│   User   │ ───► │  ClientAppA │ ───► │  IdentityService    │
│ (Browser)│      │  (Web App)  │      │  (Auth Server)      │
└──────────┘      └─────────────┘      └─────────────────────┘
     │                   │                        │
     │  1. Click Login   │                        │
     │ ─────────────────►│                        │
     │                   │  2. Redirect to        │
     │ ◄─────────────────│     /authorize         │
     │                   │                        │
     │  3. Login + Consent                        │
     │ ──────────────────────────────────────────►│
     │                   │                        │
     │  4. Redirect back with code                │
     │ ◄──────────────────────────────────────────│
     │                   │                        │
     │ ─────────────────►│  5. Exchange code      │
     │                   │     for token          │
     │                   │ ──────────────────────►│
     │                   │                        │
     │                   │  6. Access token       │
     │                   │ ◄──────────────────────│
     │                   │                        │
     │                   │  7. Call ProfileService│
     │                   │ ──────────────────────►│ ProfileService
     │                   │                        │
     │  8. Show profile  │                        │
     │ ◄─────────────────│                        │
     │                   │                        │
```

---

## Why Authorization Code exists (the claim ticket concept)

The **authorization code** is like a **claim ticket** the passport office hands you after you approve the request.

- It's short-lived (2 minutes in our demo)
- It's one-time use
- It is *not* the passport (token) itself

The app later exchanges this claim ticket at the token endpoint to get the actual passport (access token).

**Why not just return the token directly?**
- Security! The authorization code is passed through the browser URL, which could be logged.
- The token exchange happens server-to-server (not visible in browser history).

---

## Why PKCE exists (proof you started the process)

**PKCE** (Proof Key for Code Exchange) protects the flow from "code interception" attacks.

### The problem without PKCE:
If an attacker intercepts the authorization code (e.g., through a malicious browser extension), they could exchange it for a token.

### How PKCE solves it:

1. When you start the login, you generate a **secret phrase** (`code_verifier`)
2. You compute a **fingerprint** of it (`code_challenge = SHA256(code_verifier)`)
3. You send only the fingerprint to `/authorize`
4. When exchanging the code, you send the original secret phrase
5. The server verifies: `SHA256(code_verifier) == stored code_challenge`

**Only the party that started the flow can finish it!**

---

## The complete flow step-by-step

### Step 1: User clicks "Login"

ClientAppA generates:
- `state` — random string to prevent CSRF attacks
- `code_verifier` — random secret (43-128 characters)
- `code_challenge` — SHA256 hash of code_verifier, base64url encoded

Then redirects the browser to:
```
http://localhost:5229/authorize
  ?response_type=code
  &client_id=client-app-a
  &redirect_uri=https://localhost:7095/signin-oidc
  &scope=profile:read
  &state=abc123
  &code_challenge=NUBxEXsyLCpFYvsp2vPAwU-HTUhnHw2aO2SgnLOLb64
  &code_challenge_method=S256
```

### Step 2: User logs in at IdentityService

IdentityService shows a login form. User enters:
- Email: `alice@example.com`
- Password: `password`

### Step 3: User consents

IdentityService shows: "ClientAppA wants to access: profile:read"
User clicks "Allow".

### Step 4: Redirect back with authorization code

IdentityService redirects to:
```
https://localhost:7095/signin-oidc
  ?code=gmJBnKo_L37_XUK-b-q94gYfOPRhB7Hp
  &state=abc123
```

### Step 5: ClientAppA verifies state

ClientAppA checks that `state=abc123` matches what it stored in session.
If it doesn't match → CSRF attack detected, abort!

### Step 6: Exchange code for token

ClientAppA makes a server-to-server call:
```http
POST http://localhost:5229/token
Content-Type: application/x-www-form-urlencoded

grant_type=authorization_code
&client_id=client-app-a
&code=gmJBnKo_L37_XUK-b-q94gYfOPRhB7Hp
&redirect_uri=https://localhost:7095/signin-oidc
&code_verifier=iqidtyJ2oKSO-x_VdIBHsex1kxGFfABSnyzhBrQxhZ4
```

Response:
```json
{
  "access_token": "h1Nl_VgUEXaR8vmOyWBuFuSRg24xvDMzWxTNXzBMwvY",
  "token_type": "Bearer",
  "expires_in": 599,
  "scope": "profile:read",
  "refresh_token": "Fg0XErsc9epqtqdvuGaQmq-..."
}
```

### Step 7: Call ProfileService

ClientAppA calls:
```http
GET https://localhost:7003/profile/me
Authorization: Bearer h1Nl_VgUEXaR8vmOyWBuFuSRg24xvDMzWxTNXzBMwvY
```

Response:
```json
{
  "id": "user-alice",
  "displayName": "user-alice",
  "note": "This is demo profile data from ProfileService."
}
```

### Step 8: Show profile to user

ClientAppA displays the profile data on the home page!

---

## Code walkthrough: ClientAppA

Open `src/ClientAppA/Program.cs`:

### `/login` endpoint (starting the flow)

```csharp
app.MapGet("/login", (HttpContext ctx) =>
{
    // Generate PKCE values
    var state = Base64UrlEncode(RandomNumberGenerator.GetBytes(16));
    var codeVerifier = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    var codeChallenge = Sha256Base64Url(codeVerifier);

    // Store in session (needed for callback)
    ctx.Session.SetString("oauth_state", state);
    ctx.Session.SetString("pkce_verifier", codeVerifier);

    // Build authorization URL and redirect
    var authorizeUrl = /* ... build URL with all parameters ... */;
    return Results.Redirect(identityBaseUrl + authorizeUrl);
});
```

### `/signin-oidc` endpoint (handling the callback)

```csharp
app.MapGet("/signin-oidc", async (HttpContext ctx, IHttpClientFactory httpClientFactory) =>
{
    // 1. Verify state matches
    var expectedState = ctx.Session.GetString("oauth_state");
    if (state != expectedState) return Results.Content("CSRF detected!");

    // 2. Get the code_verifier we stored
    var codeVerifier = ctx.Session.GetString("pkce_verifier");

    // 3. Exchange code for token
    var tokenResp = await identityClient.PostAsync("/token", new FormUrlEncodedContent(/*...*/));

    // 4. Store access token in session
    ctx.Session.SetString("access_token", accessToken);

    return Results.Redirect("/");
});
```

### Home page (`Pages/Index.cshtml.cs`)

```csharp
public async Task OnGet()
{
    var token = HttpContext.Session.GetString("access_token");
    if (token == null) return;

    // Call ProfileService with the token
    var client = _httpClientFactory.CreateClient("profile");
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    var resp = await client.GetAsync("/profile/me");
    ProfileJson = await resp.Content.ReadAsStringAsync();
}
```

---

## Important: Port and URL matching

The `redirect_uri` must **exactly match** what's registered in IdentityService:

In `src/IdentityService/Program.cs`:
```csharp
["client-app-a"] = new OAuthClient(
    ClientId: "client-app-a",
    RedirectUris: ["https://localhost:7095/signin-oidc"],  // <-- must match!
    ...
)
```

In `src/ClientAppA/appsettings.Development.json`:
```json
{
  "OAuth": {
    "RedirectUri": "https://localhost:7095/signin-oidc"  // <-- must match!
  }
}
```

---

## Differences from 2-legged flow

| Aspect | 2-Legged | 3-Legged |
|--------|----------|----------|
| User involved? | No | Yes |
| Grant type | `client_credentials` | `authorization_code` |
| Client secret needed? | Yes | No (PKCE instead) |
| Token has `sub`? | No | Yes (user ID) |
| Browser redirects? | No | Yes |

---

## Security features demonstrated

1. **PKCE** — proves the callback handler is the same party that started the flow
2. **State parameter** — prevents CSRF attacks
3. **Short-lived auth codes** — 2 minute expiry
4. **Server-to-server token exchange** — tokens never exposed in browser URLs
5. **Scope limitations** — ClientAppA can only request `profile:read` and `profile:write`

---

## Try it yourself

1. Start all services (see `00-quick-start.md`)
2. Open https://localhost:7095 in your browser
3. Click "Login (start OAuth flow)"
4. Watch the URL changes as you're redirected
5. After login, see the profile data displayed

### Experiment: Try different scopes

Edit `src/ClientAppA/appsettings.Development.json`:
```json
{
  "OAuth": {
    "Scope": "profile:read profile:write"
  }
}
```

Restart ClientAppA and log in again. The consent screen will show both scopes.

### Experiment: Deny consent

When the consent screen appears, click "Deny" instead of "Allow".
You'll see an error message about `access_denied`.
