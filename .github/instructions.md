# OAuth2 Learning Spec (Identity + Profile + Two Client Apps)

Date: January 17, 2026

This repo is a learning project to understand OAuth2 by implementing a minimal but realistic ecosystem:

- **Identity Service**: OAuth2 Authorization Server that authenticates users and issues tokens.
- **Profile Service**: OAuth2 Resource Server that exposes protected endpoints and enforces permissions (scopes).
- **Client App A (3-legged)**: user-facing app that uses Authorization Code + PKCE to obtain tokens and call Profile Service.
- **Client App B (2-legged)**: server-to-server app that uses Client Credentials to obtain tokens and call a protected admin endpoint.

The goal is to build and run these services locally and observe the differences between OAuth2 flows.

> Tutorial notes live in `tutorial/` (start with `tutorial/01-identity-service.md`).

---

## 0) Learning Goals

By the end of the build you should understand:

- What each OAuth2 role does (Authorization Server, Resource Server, Client).
- How **authorization** differs from **authentication**.
- Why **scopes** are used and how they map to endpoint permissions.
- How **3-legged** OAuth differs from **2-legged** OAuth.
- How tokens are validated (JWT verification vs introspection).

---

## 1) System Overview

### Components

1. **Identity Service** (Authorization Server)
   - Issues access tokens.
   - Issues refresh tokens for 3-legged flow.
   - Maintains client registrations.
   - Maintains users / login.

2. **Profile Service** (Resource Server)
   - Hosts protected profile APIs.
   - Validates access tokens.
   - Enforces scope/permission checks.

3. **Client App A (3-legged)**
   - Web app that redirects user to Identity Service.
   - Handles callback.
   - Exchanges authorization code for tokens.
   - Uses access token to call Profile Service `/profile/me`.

4. **Client App B (2-legged)**
   - No user.
   - Uses client ID/secret to obtain token.
   - Calls Profile Service `/admin/metrics`.

### Terminology

- **Client**: the app requesting access (Client App A or B).
- **Resource Owner**: the end user (only in 3-legged flow).
- **Authorization Server**: Identity Service.
- **Resource Server**: Profile Service.

---

## 2) Permissions Model (Scopes)

Scopes represent permissions granted to a token:

| Scope | Meaning |
|------|---------|
| `profile:read` | Read current user profile |
| `profile:write` | Update current user profile |
| `admin:read` | Read admin metrics (server-to-server demo) |

### Scope Rules

- A token’s scope set is the **intersection** of:
  - what the client is allowed to request
  - what the user consented to (3-legged)
  - what the grant type is allowed to obtain

---

## 3) Identity Service Spec (Authorization Server)

### Responsibilities

- Register OAuth clients and their allowed grant types.
- Authenticate users (for 3-legged flow).
- Handle consent and issue authorization codes.
- Exchange authorization code for tokens.
- Issue client-credentials tokens.
- Provide token validation mechanism:
  - **Option A (recommended for learning)**: token introspection (`/introspect`)
  - Option B: JWT + JWKs (`/.well-known/jwks.json`)

### Actors

- End user (browser)
- Client App A (public client; no secret)
- Client App B (confidential client; uses secret)

### Endpoints

#### `GET /authorize`

Starts authorization flow (3-legged).

**Required query params**
- `response_type=code`
- `client_id`
- `redirect_uri`
- `scope` (space-separated)
- `state`
- `code_challenge`
- `code_challenge_method=S256`

**Behavior**
- Validate `client_id` exists.
- Validate `redirect_uri` is registered for the client.
- Validate requested scopes are allowed for that client.
- Prompt for login if user not authenticated.
- Prompt for consent.
- Issue a short-lived authorization code.
- Redirect back to `redirect_uri?code=...&state=...`.

**Error cases**
- Invalid client / redirect URI: `error=invalid_request`
- Unsupported response type: `error=unsupported_response_type`
- Invalid scope: `error=invalid_scope`

#### `POST /token`

Issues tokens.

**Grant: Authorization Code + PKCE (3-legged)**

Request body (form data)
- `grant_type=authorization_code`
- `client_id`
- `code`
- `redirect_uri`
- `code_verifier`

Response
- `access_token`
- `token_type=Bearer`
- `expires_in`
- `scope`
- `refresh_token` (optional but recommended for teaching)

Validation rules
- Authorization code must exist and be unexpired.
- Authorization code must match `client_id` and `redirect_uri`.
- PKCE verifier must match stored code challenge.

**Grant: Client Credentials (2-legged)**

Request body (form data)
- `grant_type=client_credentials`
- `client_id`
- `client_secret`
- `scope` (optional; must be subset of allowed scopes)

Response
- `access_token`
- `token_type=Bearer`
- `expires_in`
- `scope`

Validation rules
- `client_id` and `client_secret` must match.
- Requested scope must be subset of client’s allowed scopes.

#### `POST /introspect` (recommended)

Validates tokens for Resource Servers.

Request body (form data)
- `token`

Response
- `active`: boolean
- `client_id`
- `sub` (user id, if applicable)
- `scope`
- `exp` (unix timestamp)

Behavior
- Return `active=false` if unknown/expired/revoked.

#### `GET /.well-known/jwks.json` (optional)

If tokens are JWTs, publish public keys for signature verification.

### Data Models (conceptual)

- **User**: `id`, `email`, `password_hash`
- **Client**: `id`, `secret?`, `redirect_uris[]`, `grant_types[]`, `allowed_scopes[]`, `is_confidential`
- **AuthorizationCode**: `code`, `client_id`, `redirect_uri`, `user_id`, `scope`, `expires_at`, `code_challenge`
- **Token**: `access_token`, `refresh_token?`, `client_id`, `user_id?`, `scope`, `expires_at`

### Security Notes

- Enforce PKCE for public clients.
- Do not allow wildcard redirect URIs.
- Keep authorization codes short-lived (e.g., 60–120s).
- Keep access tokens short-lived (e.g., 5–15m) for demo.

---

## 4) Profile Service Spec (Resource Server)

### Responsibilities

- Expose protected APIs.
- Validate access tokens.
- Enforce scope checks per endpoint.

### Token Validation Strategy

Pick one for implementation:

**Option A (simpler to reason about): Introspection**
- Profile Service calls Identity Service `/introspect` on each request (or caches briefly).

**Option B (more realistic for scale): JWT verification**
- Profile Service validates token signature using Identity Service JWKs.

### Endpoints

#### `GET /profile/me`

Returns a user’s profile.

- Requires: `Authorization: Bearer <access_token>`
- Requires scope: `profile:read`
- Uses `sub` from token to locate the user profile.

Responses
- `200` profile JSON
- `401` missing/invalid/expired token
- `403` token missing required scope

#### `PUT /profile/me`

Updates a user’s profile.

- Requires scope: `profile:write`

#### `GET /admin/metrics`

Admin-only endpoint for the 2-legged demo.

- Requires scope: `admin:read`
- In 2-legged flow, token may have no `sub`.

### Scope Enforcement

- `profile:read` required for GET profile.
- `profile:write` required for PUT profile.
- `admin:read` required for metrics.

---

## 5) Client App A Spec (3-Legged: Authorization Code + PKCE)

### Responsibilities

- Provide a “Login” button.
- Start Authorization Code + PKCE flow.
- Store `state` to prevent CSRF.
- Handle callback (`/callback`) with `code` and `state`.
- Exchange code for tokens using `/token`.
- Call Profile Service `/profile/me` with Bearer token.

### Flow Steps

1. Generate:
   - `code_verifier`
   - `code_challenge = BASE64URL(SHA256(code_verifier))`
   - `state`
2. Redirect user to Identity `/authorize` with required params.
3. User logs in and consents.
4. Identity redirects back to client `redirect_uri` with `code` and `state`.
5. Client verifies returned `state` matches stored value.
6. Client POSTs to Identity `/token` with `code_verifier` to obtain tokens.
7. Client uses access token to call Profile Service.

### Error Cases

- State mismatch → fail login.
- Token exchange fails → show error.
- Profile call returns 401/403 → show error.

---

## 6) Client App B Spec (2-Legged: Client Credentials)

### Responsibilities

- Authenticate as a confidential client.
- Obtain an access token from Identity `/token` using `client_credentials`.
- Call Profile Service `/admin/metrics` with Bearer token.

### Flow Steps

1. POST `/token` with `grant_type=client_credentials`, `client_id`, `client_secret`, and `scope=admin:read`.
2. Receive access token.
3. Call Profile Service `/admin/metrics`.

### Notes

- No user.
- Token likely has no `sub`.

---

## 7) Acceptance Criteria (Definition of Done)

- 3-legged client:
  - can login and obtain token
  - can call `GET /profile/me` successfully
- 2-legged client:
  - can obtain token via client credentials
  - can call `GET /admin/metrics` successfully
- Profile service:
  - returns `401` for missing/invalid token
  - returns `403` when token lacks required scope

---

## 8) Suggested Minimal Tests

1. Authorization Code exchange succeeds when PKCE verifier matches.
2. Authorization Code exchange fails when verifier is wrong.
3. Client credentials succeeds only with correct secret.
4. Scope enforcement returns 403 when scope missing.
5. Expired token returns 401.

---

## 9) Implementation Checkpoints (2-hour build)

1. Identity Service: client registry + `/token` for client credentials.
2. Profile Service: `/admin/metrics` protected by `admin:read`.
3. Identity Service: `/authorize` + auth code storage.
4. Client App A: PKCE + callback + token exchange.
5. Profile Service: `/profile/me` with `profile:read`.
6. Add refresh token (optional enhancement).

---

## 10) Clarifying Choices (to decide before coding)

- Language/framework (Node/Express, Python/FastAPI, Go, etc.)
- Token type:
  - opaque + introspection (simplest to start)
  - JWT + JWKs (more realistic)
- Where to store data for the demo:
  - in-memory maps (fastest)
  - SQLite (more realistic)
