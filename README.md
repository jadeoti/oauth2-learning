# OAuth2 Learning Project

A hands-on learning project to understand OAuth2 by implementing a minimal but realistic ecosystem with **2-legged** and **3-legged** flows.

## 🎯 What You'll Learn

- What each OAuth2 role does (Authorization Server, Resource Server, Client)
- How **authorization** differs from **authentication**
- Why **scopes** are used and how they map to endpoint permissions
- How **3-legged OAuth** (user-involved) differs from **2-legged OAuth** (server-to-server)
- How tokens are validated using introspection

## 🏗️ Architecture

```
┌─────────────────────────────────────────────────────────────────────────────┐
│                              OAuth2 Ecosystem                                │
├─────────────────────────────────────────────────────────────────────────────┤
│                                                                              │
│  ┌─────────────────┐         ┌─────────────────┐         ┌────────────────┐ │
│  │  IdentityService│         │  ProfileService │         │   ClientAppA   │ │
│  │  (Auth Server)  │◄───────►│ (Resource Server)│◄───────►│  (3-legged)   │ │
│  │  Port: 5229     │         │  Port: 7003     │         │  Port: 7095    │ │
│  └────────┬────────┘         └─────────────────┘         └────────────────┘ │
│           │                          ▲                                       │
│           │                          │                                       │
│           │                  ┌───────┴────────┐                              │
│           └─────────────────►│   ClientAppB   │                              │
│                              │   (2-legged)   │                              │
│                              │  Console App   │                              │
│                              └────────────────┘                              │
│                                                                              │
└─────────────────────────────────────────────────────────────────────────────┘
```

| Service | Role | Port | Description |
|---------|------|------|-------------|
| **IdentityService** | Authorization Server | 5229 | Issues tokens, authenticates users |
| **ProfileService** | Resource Server | 7003 | Hosts protected APIs, validates tokens |
| **ClientAppA** | Public Client (3-legged) | 7095 | User-facing web app with OAuth login |
| **ClientAppB** | Confidential Client (2-legged) | N/A | Server-to-server console app |

## 🚀 Quick Start

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download) or later
- A terminal (zsh, bash, PowerShell, etc.)

### Run the Services

```bash
# Terminal 1: Start Identity Service (Authorization Server)
cd src/IdentityService
dotnet run --launch-profile http

# Terminal 2: Start Profile Service (Resource Server)
cd src/ProfileService
dotnet run --launch-profile https

# Terminal 3: Test 2-legged flow
cd src/ClientAppB
dotnet run

# Terminal 4: Start 3-legged web app
cd src/ClientAppA
dotnet run --launch-profile https
# Then open https://localhost:7095 in your browser
```

### Demo Credentials

| User | Email | Password |
|------|-------|----------|
| Alice | `alice@example.com` | `password` |
| Bob | `bob@example.com` | `password` |

## 📚 Tutorials

Start here to understand the concepts:

1. **[Quick Start Guide](tutorial/00-quick-start.md)** — Run everything and see it work
2. **[Identity Service](tutorial/01-identity-service.md)** — Understanding the Authorization Server
3. **[Client Credentials (2-legged)](tutorial/02-client-credentials.md)** — Server-to-server OAuth
4. **[Authorization Code + PKCE (3-legged)](tutorial/03-authorization-code-pkce.md)** — User-involved OAuth

## 🔐 OAuth2 Flows Demonstrated

### 2-Legged Flow (Client Credentials)

For **server-to-server** communication where no user is involved.

```
ClientAppB ──── client_id + secret ────► IdentityService
ClientAppB ◄──────── access_token ────── IdentityService
ClientAppB ──── Bearer token ──────────► ProfileService
```

**Use case**: Background jobs, microservice-to-microservice calls, admin APIs

### 3-Legged Flow (Authorization Code + PKCE)

For **user-facing** applications where the user grants permission.

```
User ────► ClientAppA ────► IdentityService (login + consent)
User ◄──── ClientAppA ◄──── IdentityService (redirect with code)
           ClientAppA ────► IdentityService (exchange code for token)
           ClientAppA ────► ProfileService (call with token)
User ◄──── ClientAppA (show profile data)
```

**Use case**: Web apps, mobile apps, any app acting on behalf of a user

## 🛡️ Scopes (Permissions)

| Scope | Description | Used By |
|-------|-------------|---------|
| `profile:read` | Read user profile | ClientAppA |
| `profile:write` | Update user profile | ClientAppA |
| `admin:read` | Read admin metrics | ClientAppB |

## 📁 Project Structure

```
oauth2/
├── README.md                 # This file
├── .gitignore               # Git ignore rules
├── oauth2.slnx              # Solution file
├── src/
│   ├── IdentityService/     # Authorization Server
│   ├── ProfileService/      # Resource Server
│   ├── ClientAppA/          # 3-legged web app
│   └── ClientAppB/          # 2-legged console app
└── tutorial/
    ├── 00-quick-start.md
    ├── 01-identity-service.md
    ├── 02-client-credentials.md
    └── 03-authorization-code-pkce.md
```

## ⚠️ Disclaimer

This project is for **learning purposes only**. It intentionally simplifies many aspects:

- Passwords are stored in plain text (use hashing in production)
- Tokens are stored in-memory (use a database in production)
- HTTP is used for some services (use HTTPS everywhere in production)
- No rate limiting or advanced security features

## 📖 Further Reading

- [OAuth 2.0 RFC 6749](https://tools.ietf.org/html/rfc6749)
- [PKCE RFC 7636](https://tools.ietf.org/html/rfc7636)
- [OAuth 2.0 Security Best Practices](https://tools.ietf.org/html/draft-ietf-oauth-security-topics)

## 📝 License

MIT License — feel free to use this for learning and teaching!
