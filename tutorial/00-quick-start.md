# Tutorial 00 — Quick Start Guide

This guide shows you how to run all the OAuth2 demos and verify both flows work.

---

## Prerequisites

- .NET 10 SDK installed
- A terminal (zsh, bash, etc.)

---

## Step 1: Start IdentityService (Authorization Server)

Open **Terminal 1**:

```bash
cd src/IdentityService
dotnet run --launch-profile http
```

You should see:
```
Now listening on: http://localhost:5229
```

**Verify**: Open http://localhost:5229 in a browser — you should see "Identity Service running".

---

## Step 2: Start ProfileService (Resource Server)

Open **Terminal 2**:

```bash
cd src/ProfileService
dotnet run --launch-profile https
```

You should see:
```
Now listening on: https://localhost:7003
```

**Verify**: Run `curl -sk https://localhost:7003` — you should see "Profile Service running".

---

## Step 3: Test the 2-Legged Flow (Client Credentials)

This flow is for **server-to-server** communication. No user is involved.

Open **Terminal 3**:

```bash
cd src/ClientAppB
dotnet run
```

**Expected output**:
```
ClientAppB (2-legged OAuth / Client Credentials)
Identity: http://localhost:5229/token
Profile:  https://localhost:7003/admin/metrics
ClientId: client-app-b
Scope:    admin:read

✅ Got access token
expires_in: 599
token:      <random-token-string>

Calling ProfileService /admin/metrics...
HTTP 200 OK
{"service":"ProfileService","timeUtc":"...","message":"Metrics are protected by admin:read","client_id":"client-app-b"}
```

🎉 **2-legged flow works!** The app authenticated itself (no user) and accessed a protected endpoint.

---

## Step 4: Start ClientAppA (3-Legged Web App)

Open **Terminal 4**:

```bash
cd src/ClientAppA
dotnet run --launch-profile https
```

You should see:
```
Now listening on: https://localhost:7095
```

---

## Step 5: Test the 3-Legged Flow (Authorization Code + PKCE)

This flow involves a **user** who logs in and grants permission.

1. Open https://localhost:7095 in your browser
2. Click **"Login (start OAuth flow)"**
3. You'll be redirected to the Identity Service login page
4. Enter credentials:
   - Email: `alice@example.com`
   - Password: `password`
5. Click **"Sign in"**
6. On the consent screen, click **"Allow"**
7. You'll be redirected back to ClientAppA
8. The page now shows your profile data from ProfileService!

**Expected result on the home page**:
```json
{"id":"user-alice","displayName":"user-alice","note":"This is demo profile data from ProfileService."}
```

🎉 **3-legged flow works!** The user authenticated, granted consent, and the app accessed their profile.

---

## Summary: What Each Service Does

| Service | Role | Port | Purpose |
|---------|------|------|---------|
| IdentityService | Authorization Server | 5229 | Issues tokens, authenticates users |
| ProfileService | Resource Server | 7003 | Hosts protected APIs, validates tokens |
| ClientAppA | Public Client (3-legged) | 7095 | User-facing web app with OAuth login |
| ClientAppB | Confidential Client (2-legged) | N/A (console app) | Server-to-server access |

---

## Common Issues

### "Connection refused" errors

Make sure all required services are running. Check the terminals.

### Certificate warnings in browser

The HTTPS dev certificate may not be trusted. You can:
- Click "Advanced" → "Proceed" in Chrome
- Or run `dotnet dev-certs https --trust`

### Token exchange fails

- Make sure you're using the same `redirect_uri` that's registered
- Check that the authorization code hasn't expired (2 minutes)

---

## Next Steps

- Read `01-identity-service.md` to understand how the Authorization Server works
- Read `02-client-credentials.md` to understand the 2-legged flow
- Read `03-authorization-code-pkce.md` to understand the 3-legged flow
