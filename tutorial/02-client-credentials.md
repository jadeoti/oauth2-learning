# Tutorial 02 — 2-Legged OAuth (Client Credentials) with ClientAppB# Tutorial 02 — 2-Legged OAuth (Client Credentials) with ClientAppB



This tutorial completes the **2-legged** OAuth story in this repo.This tutorial completes the **2-legged** OAuth story in this repo.



If Tutorial 01 was about the **passport office** (Identity Service), this one is about a **registered organization** getting a passport-like credential to access a protected endpoint.If Tutorial 01 was about the **passport office** (Identity Service), this one is about a **registered organization** getting a passport-like credential to access a protected endpoint.



------



## The real-world analogy 🏢🛂## The real-world analogy 🏢🛂



- **Identity Service** is the **passport office**.- **Identity Service** is the **passport office**.

- **Profile Service** is a **border checkpoint**.- **Profile Service** is a **border checkpoint**.

- **ClientAppB** is a **registered organization** (like an agency).- **ClientAppB** is a **registered organization** (like an agency).



In a 2-legged flow:In a 2-legged flow:



- there is **no individual traveler** (no end-user)- there is **no individual traveler** (no end-user)

- the organization proves who it is using its **client secret**- the organization proves who it is using its **client secret**

- it receives a credential that grants it limited permissions (scopes)- it receives a credential that grants it limited permissions (scopes)



That's why this grant is called **Client Credentials**.That’s why this grant is called **Client Credentials**.



------



## Why "2-legged"?## What ClientAppB does



The term refers to the number of trust relationships:ClientAppB performs exactly two steps:



1. **Client ↔ Authorization Server**: The client proves its identity with client_id + client_secret1) **Ask Identity Service for a token**

2. **Client ↔ Resource Server**: The client uses the token to access protected resources   - using `grant_type=client_credentials`

   - sending `client_id` and `client_secret`

There's no third "leg" because there's **no user** involved!

2) **Call Profile Service**

```   - sending `Authorization: Bearer <access_token>`

┌─────────────┐                    ┌─────────────────────┐

│  ClientAppB │ ──── client_id ──► │  IdentityService    │Profile Service will:

│  (Console)  │ ──── secret ─────► │  (Auth Server)      │

│             │ ◄─── token ─────── │                     │- call Identity Service `/introspect`

└─────────────┘                    └─────────────────────┘- check the returned `scope` includes `admin:read`

       │

       │ Bearer token---

       ▼

┌─────────────────────┐## The HTTP contract (what’s actually sent)

│  ProfileService     │

│  (Resource Server)  │### 1) Token request

└─────────────────────┘

````POST {IdentityBaseUrl}/token`



---Form body:



## When to use Client Credentials- `grant_type=client_credentials`

- `client_id=client-app-b`

Use this flow when:- `client_secret=client-app-b-secret`

- A backend service needs to call another backend service- `scope=admin:read`

- There's no user context needed

- The service acts on its own behalf (not on behalf of a user)Response includes:



Examples:- `access_token` (opaque string)

- A cron job that fetches analytics data- `expires_in`

- A microservice calling another microservice- `scope`

- A batch process that needs admin access

### 2) Protected call

---

`GET {ProfileBaseUrl}/admin/metrics`

## What ClientAppB does

Header:

ClientAppB performs exactly two steps:

- `Authorization: Bearer <access_token>`

1) **Ask Identity Service for a token**

   - using `grant_type=client_credentials`If the token is active and has correct scope, the response is `200`.

   - sending `client_id` and `client_secret`

If missing/invalid token → `401`

2) **Call Profile Service**

   - sending `Authorization: Bearer <access_token>`If token missing `admin:read` scope → `403`



Profile Service will:---



- call Identity Service `/introspect`## Where it lives in the repo

- check the returned `scope` includes `admin:read`

- `src/ClientAppB/Program.cs` implements the client.

---- `src/ClientAppB/appsettings.json` holds defaults (URLs, client id/secret, scope).



## The HTTP contract (what's actually sent)---



### 1) Token request## Notes on HTTPS locally



```httpFor learning, we run:

POST http://localhost:5229/token

Content-Type: application/x-www-form-urlencoded- Identity Service over **HTTP** (`http://localhost:5229`) to avoid local TLS trust issues.

- Profile Service over **HTTPS** (`https://localhost:7003`). ClientAppB ignores the dev-cert for this call (learning-only).

grant_type=client_credentials

&client_id=client-app-bIn production you would trust certificates and never skip validation.

&client_secret=client-app-b-secret
&scope=admin:read
```

Response:
```json
{
  "access_token": "L_FdOaAcys3WPaoJiexrv4Xh91CQIYy81iuwCeWt5Q4",
  "token_type": "Bearer",
  "expires_in": 599,
  "scope": "admin:read"
}
```

### 2) Protected call

```http
GET https://localhost:7003/admin/metrics
Authorization: Bearer L_FdOaAcys3WPaoJiexrv4Xh91CQIYy81iuwCeWt5Q4
```

If the token is active and has correct scope, the response is `200`:
```json
{
  "service": "ProfileService",
  "timeUtc": "2026-01-18T10:00:52.089938+00:00",
  "message": "Metrics are protected by admin:read",
  "client_id": "client-app-b"
}
```

If missing/invalid token → `401 Unauthorized`

If token missing `admin:read` scope → `403 Forbidden`

---

## Code walkthrough: ClientAppB

Open `src/ClientAppB/Program.cs` and follow along:

### Step 1: Configuration (lines 10-20)
```csharp
var identityBaseUrl = (config["Identity:BaseUrl"] ?? "http://localhost:5229").TrimEnd('/');
var clientId = config["OAuth:ClientId"] ?? "client-app-b";
var clientSecret = config["OAuth:ClientSecret"] ?? "client-app-b-secret";
var scope = config["OAuth:Scope"] ?? "admin:read";
```
The app reads configuration for where to find IdentityService and what credentials to use.

### Step 2: Request token (lines 40-55)
```csharp
var tokenRequest = new Dictionary<string, string>
{
    ["grant_type"] = "client_credentials",
    ["client_id"] = clientId,
    ["client_secret"] = clientSecret,
    ["scope"] = scope
};
using var tokenResp = await identityHttp.PostAsync(tokenPath, new FormUrlEncodedContent(tokenRequest));
```
This is the "passport request" — the client proves its identity and requests permission.

### Step 3: Call protected resource (lines 70-85)
```csharp
profileHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
using var metricsResp = await profileHttp.GetAsync(metricsPath);
```
With the token, the client can now access the protected endpoint.

---

## Where it lives in the repo

- `src/ClientAppB/Program.cs` implements the client.
- `src/ClientAppB/appsettings.json` holds defaults (URLs, client id/secret, scope).

---

## Notes on HTTPS locally

For learning, we run:

- Identity Service over **HTTP** (`http://localhost:5229`) to avoid local TLS trust issues.
- Profile Service over **HTTPS** (`https://localhost:7003`). ClientAppB ignores the dev-cert for this call (learning-only).

In production you would trust certificates and never skip validation.

---

## Security considerations

In production:
- **Never hardcode secrets** — use environment variables or secret managers
- **Use HTTPS everywhere** — we use HTTP for IdentityService only for learning simplicity
- **Rotate secrets regularly** — treat them like passwords
- **Limit scopes** — only request what you need

---

## Try it yourself

1. Make sure IdentityService and ProfileService are running
2. Run ClientAppB: `cd src/ClientAppB && dotnet run`
3. Observe the token request and the protected API call

### Experiment: Try an invalid scope

Edit `src/ClientAppB/appsettings.json` and change the scope to `profile:read`:
```json
{
  "OAuth": {
    "Scope": "profile:read"
  }
}
```

Run again — you'll get `invalid_scope` because `client-app-b` is only allowed `admin:read`.

### Experiment: Call with wrong secret

Change `client_secret` in appsettings.json and see the `invalid_client` error.
