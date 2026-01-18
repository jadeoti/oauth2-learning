# Tutorial 01 — Understanding the Identity Service (OAuth2 Authorization Server)

This note explains what we already implemented in `src/IdentityService/Program.cs`.

If you come back to this later, read it with the repo open — it will map directly to the code.

---

## The real-world analogy 🛂 (passport office)

Think of the **Identity Service** as the **passport office**.

- A **passport office**:
  - verifies who you are
  - issues passports
  - can confirm whether a passport is still valid

In our OAuth2 demo:

- The **passport office** = **Identity Service** (Authorization Server)
- A **passport** = **Access Token**
- The **passport number** printed on a passport = an **opaque token string** (random ID)
- A **country’s border checkpoint** = **Profile Service** (Resource Server)
- The **traveler** = the **user** (only in 3-legged flow)
- A **tour company / app** that requests the passport = the **OAuth client application**

### App registrations (client-app-a / client-app-b)

Imagine organizations can register with the passport office.

- **client-app-a** and **client-app-b** are like **two registered applications** at the passport office.
- Each registration defines:
  - what type of passports they’re allowed to request (grant types)
  - where the passport office is allowed to send the traveler after approval (redirect URIs)
  - what permissions they can ask for (scopes)

---

## What the Identity Service does (OAuth terms)

In official OAuth terms, `IdentityService` is an **Authorization Server**.

It implements:

- A basic **login** for users (demo auth)
- An **authorization endpoint**: `GET /authorize`
- A **token endpoint**: `POST /token`
- A **token introspection endpoint**: `POST /introspect`

We are using:

- **Opaque access tokens** (random strings) + **introspection**
  - meaning resource servers can’t decode tokens, they must ask the passport office

---

## The “in-memory database” (what we store)

Everything is stored in memory for learning. Restarting the service clears it all.

### 1) Users (travelers)

Two demo users exist:

- `alice@example.com / password` → `user-alice`
- `bob@example.com / password` → `user-bob`

This is like the passport office having a tiny demo citizen registry.

### 2) Clients (app registrations)

Two OAuth clients are registered.

#### Client A: `client-app-a` (3-legged)

- **Public client** (no secret)
- Allowed grant type: `authorization_code`
- Allowed redirect URI: `https://localhost:7095/signin-oidc`
- Allowed scopes: `profile:read`, `profile:write`

Analogy: a consumer-facing app can *ask you to go to the passport office*, but it can’t keep a secret safe.

#### Client B: `client-app-b` (2-legged)

- **Confidential client** (has a client secret)
- Allowed grant type: `client_credentials`
- Allowed scopes: `admin:read`

Analogy: a government agency (server-to-server) can prove its identity with a secret.

### 3) Authorization codes (the “claim ticket”)

When the user approves access, we issue an **authorization code**.

It’s stored with:

- which client requested it
- which redirect URI
- which user approved
- requested scopes
- PKCE `code_challenge`
- expiration (2 minutes)

Analogy: an authorization code is like a **claim ticket** you get at a counter.

- It’s short-lived.
- It’s one-time use.
- By itself it’s not the passport yet.

### 4) Access tokens (the “passport numbers”)

When `/token` succeeds, we generate a random token string and store it with:

- `client_id`
- `sub` (user id) for 3-legged; **null** for 2-legged
- `scope`
- expiry time

Analogy: an opaque token is like a passport number in the passport office database.

- A border agent can’t read the database from the passport number.
- They call the passport office to check validity.

---

## Endpoint walkthrough (what each route does)

### `GET /login` and `POST /login` (demo authentication)

We use session cookies and a tiny HTML form.

- Successful login sets session `user_id`

Analogy: proving who you are to the clerk at the passport office.

> Not OAuth-specific — just a demo login so the Authorization Server knows who the user is.

---

## `GET /authorize` (Authorization Endpoint)

This is where **3-legged OAuth** begins.

Expected query parameters:

- `response_type=code`
- `client_id`
- `redirect_uri`
- `scope`
- `state`
- `code_challenge`
- `code_challenge_method=S256`

What it validates:

- The client exists.
- The client is allowed to use `authorization_code`.
- The redirect URI matches what the client registered.
- The requested scopes are allowed.
- PKCE is present and uses S256.

What happens next:

- If the user is not logged in → redirect to `/login` and then return.
- If logged in → show a “consent page” listing scopes.

Analogy:

- The traveler shows up at the passport office with a form from a travel company.
- The office checks the form is real, the company is registered, and the destination address is approved.
- The traveler is asked: “Do you approve this company to act on your behalf?”

---

## `POST /authorize` (Consent submit)

- If user clicks **Allow**:
  - create an authorization code
  - store it (expires quickly)
  - redirect back to `redirect_uri?code=...&state=...`

- If user clicks **Deny**:
  - redirect back with `error=access_denied`

Analogy:

- The clerk stamps a short-lived claim ticket.
- The travel company uses that claim ticket at a different counter to get the passport.

---

## `POST /token` (Token Endpoint)

This endpoint issues passports.

### Flow A: `grant_type=authorization_code` (3-legged)

Inputs:

- `client_id`
- `code`
- `redirect_uri`
- `code_verifier`

Validations:

- the auth code exists and is not expired
- it belongs to the same client and redirect uri
- **PKCE verification** passes:
  - the server computes `SHA256(code_verifier)` and compares it to the stored `code_challenge`

Result:

- issues an **access token** (opaque string)
- stores it with `sub = userId` and `scope`
- returns JSON response

Analogy:

- The claim ticket is exchanged for the passport.
- PKCE is like proving you’re the same party that started the process.

### Flow B: `grant_type=client_credentials` (2-legged)

Inputs:

- `client_id`
- `client_secret`
- `scope`

Validations:

- client exists and is confidential
- secret matches
- allowed scopes

Result:

- an access token with **no user** (no traveler), just the organization

Analogy:

- An agency requests a work visa for official business using their official credentials.

---

## `POST /introspect` (Token Introspection)

This is how other services verify opaque tokens.

Input:

- `token`

Output:

- `{ active: false }` if unknown/expired
- otherwise includes `client_id`, `sub`, `scope`, `exp`

Analogy:

- The border checkpoint phones the passport office:
  - “Is passport number X valid?”
  - “Who is it for?”
  - “What’s it allowed to do?”

---

## What’s intentionally missing (for now)

We kept this minimal so you can understand the core flow first.

Not implemented yet:

- Refresh token grant (`grant_type=refresh_token`)
- Persisted storage (database)
- JWT signing / JWK publishing
- Revocation endpoint
- Full OIDC (ID token)

---

## What we’ll do next

Next we’ll build **Profile Service** (the border checkpoint):

- It will require `Authorization: Bearer <token>`
- It will call Identity Service `/introspect`
- It will enforce:
  - `admin:read` for `/admin/metrics`
  - later `profile:read` for `/profile/me`

