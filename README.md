# UIAMovie — Movie & TV Streaming Platform (REST API)

A RESTful API backend for a Netflix-style streaming platform, built with ASP.NET Core. It covers account security (email OTP, 2FA, rotating refresh tokens in HttpOnly cookies), movie and TV catalogue management with TMDB import, Cloudinary video hosting, admin-curated home page collections, admin-managed promotional banners (audience / schedule / plan targeting with click and revenue attribution), admin-configurable Premium plans (including free trials) paid through VNPay or SePay (with an admin revenue dashboard and Excel export), ad serving with a YouTube-style random scheduler, real-time notifications over SignalR, an AI movie assistant, and Redis caching.

The React frontend (Vite, deployed on Vercel) lives in a separate repository and talks to this API over HTTPS.

---

## Table of Contents

- [Features](#features)
- [Tech Stack](#tech-stack)
- [Architecture Overview](#architecture-overview)
- [Authentication Flow](#authentication-flow)
- [Token Revocation](#token-revocation)
- [Subscription Plans](#subscription-plans)
- [Payments (VNPay & SePay)](#payments-vnpay--sepay)
- [Advertising & Ad Scheduling](#advertising--ad-scheduling)
- [Playback telemetry](#playback-telemetry)
- [Home Collections](#home-collections)
- [Banners](#banners)
- [API Endpoints](#api-endpoints)
- [Security Hardening](#security-hardening)
- [Installation & Setup](#installation--setup)
- [Configuration](#configuration)
- [Usage](#usage)
- [Deployment](#deployment)
- [Folder Structure](#folder-structure)
- [Git Workflow](#git-workflow)
- [Roadmap](#roadmap)
- [License](#license)

---

## Features

### Authentication & Security
- Registration confirmed by an email OTP (pending sign-ups live in Redis, not in the database)
- Duplicate **email and username** are rejected up front (before the OTP is sent) and checked again when the account is created, so a user never types a valid OTP only to hit a database error. Usernames are trimmed, 3–50 characters, and may contain only letters, digits and `_` (enforced on register and on profile / admin updates). Emails are limited to 254 characters
- Password confirmation (`confirmPassword`) is compared on register and on reset-password; request DTOs carry `[Required]` / `[EmailAddress]` / length validation
- JWT access token (lifetime set by `Jwt:AccessTokenMinutes`, default 15, capped at 60) + opaque refresh token (7 days). `expiresIn` returned to the client comes from the same setting, so the frontend never trusts a wrong expiry
- **Refresh token is delivered only through an `HttpOnly; Secure` cookie** — it is never present in a JSON body, so JavaScript (and therefore XSS) cannot read it
- Refresh token **rotation**; only a SHA-256 hash of each refresh token is stored in the database
- 30-second **grace window** after a rotation so several browser tabs (or a lost response) never log the user out
- Banned or deleted accounts cannot refresh
- **Immediate access-token revocation** when an account is banned, deleted, changes role, or changes / resets its password (see [Token Revocation](#token-revocation))
- Password policy shared by register, reset and change-password (8+ characters, at most 72 bytes because BCrypt truncates beyond that); on reset the new password is validated *before* the OTP is consumed, so a weak password never burns the code
- Case-insensitive, trimmed email handling: `A@x.com` and `a@x.com` are the same account
- Two-factor authentication via email OTP (enable / disable with OTP confirmation)
- Forgot / reset password via email OTP; a reset or a password change revokes every session and every live access token
- OTP brute-force protection (max 5 attempts per 15 minutes) and constant-time OTP comparison
- Atomic OTP / reset-email resend cooldown (60 s) built on Redis `INCR`, so parallel requests cannot trigger two emails
- Consistent user payload: `/me`, admin lists and login responses share one mapper; `subscriptionType` is `null` when the user has no active paid plan (free or expired)
- Dummy BCrypt verification when the user does not exist (no timing-based user enumeration)
- Role-based access control (`Admin` / `User`)
- Rate limiting per policy (see [Security Hardening](#security-hardening))
- Background email queue with retry and bounded concurrency — requests never wait for the selected email provider
- Background worker removes expired `UserSession` rows every 6 hours
- Admin user list filters, sorts and paginates in the database and loads only the displayed columns (no password hashes or 2FA secrets in memory)
- Consistent error shape: validation errors, controller errors and the global exception middleware all return camelCase JSON with a `message` field

### Movies & TV Shows
- CRUD for movies, TV shows, seasons and episodes (Admin only)
- TMDB import — metadata, cast, directors, trailers and images in one call; genre sync
- Video upload to Cloudinary
- Subtitles for movies and episodes
- Search by title or actor; filtering by genre, rating, release date and country; sorting and pagination
- Trending content, person (cast / director) pages

### Home Collections
- **Admin-curated home page blocks** ("Bộ sưu tập"): each `HomeSection` has a title, subtitle, a **layout key**, a JSON `config`, a sort order, an on / off switch and an optional display window (`StartAt` / `EndAt`, UTC). The backend holds **no UI**: the layout is only a whitelisted string that the frontend maps to a component (see [Home Collections](#home-collections))
- Two content sources: **Manual** (admin picks movies / TV shows and their order) and **Auto** (the API queries by a pluggable rule: trending, latest, top rated, by genre, upcoming, by year, by country)
- **Pluggable rules**: a new automatic rule is one class implementing `IAutoRule` plus one DI line; no change to the service, constants or frontend
- The public list resolves everything into ready-to-render cards (`HomeContentCardDTO`, including trailer key / uploaded trailer URL), is cached for 5 minutes and filters the display window **after** reading the cache, so scheduling is exact
- Layouts that show only N items cap the stored / queried limit at N; the frontend learns the caps from `GET /admin/home-sections/meta`
- Items pointing at a deleted or unpublished title silently disappear; a section with no items is not returned to the public

### Banners
- **Admin-managed promotional banners** at 8 placements (home hero / middle, pricing page, player page, popup, movie detail, browse, sticky bottom). Text, badge and CTA are data, so the frontend renders them on top of the image instead of baking them into it (see [Banners](#banners))
- **Targeting:** audience (`All` / `Guest` / `Free` / `Premium`), display window (`StartAt` / `EndAt`, no background job), device, genres, target pages and an A/B group
- **Plan-linked banners:** a banner can promote a `SubscriptionPlan`; it hides itself when the plan is switched off, outside its sale window, or the viewer cannot buy it, and can return the live price / discount for the frontend to render
- **Popup controls:** delay, close cooldown, CTA cooldown, max shows and interval, with defaults applied by the backend so the frontend hard-codes nothing
- The active list is cached per placement for 5 minutes and filtered **after** the cache (time window, audience, plan), so scheduling and eligibility are exact
- **Tracking and attribution:** view / click / dismiss / conversion events in batches, plus `PaymentOrder.BannerId`, so the admin stats show CTR, orders created, orders paid and revenue per banner
- Images are uploaded to Cloudinary (or pasted as an https URL), with an optional separate mobile image; everything is validated **before** the upload, and replaced files are deleted only after the database save

### Playback, Premium & Payments
- `PlaybackService` decides who may watch what; the paywall never returns a playback URL when the viewer is not entitled
- **Admin-configurable plans** (`SubscriptionPlan` table + `AdminPlanController`): price, original price, duration, features, sort order, "most popular" (only one at a time), sale window (`StartsAt` / `EndsAt`, UTC), purchase limit per user, e-mail domain whitelist (for example a student plan) and a trial flag. Plans are switched on or off, never deleted, because orders reference them by `PlanId` string (no FK) and snapshot their name, price and days (see [Subscription Plans](#subscription-plans))
- **Free trial plans:** a plan priced at 0 is always a trial and `MaxPerUser` defaults to 1. `create-order` activates it immediately (order `provider = "free"`, `amount = 0`, `paymentMethod = "none"`), so it never goes through a gateway. That successful order is the proof that the trial was used
- **Eligibility** is enforced server-side in `create-order` and exposed per plan in `GET /payments/plans` for signed-in users (`isEligible`, `ineligibleReason`): plan on sale, purchase limit, trial only without active Premium, e-mail domain
- Premium paid through **VNPay** (redirect) or **SePay** (form post). Callbacks are verified (VNPay: HMAC-SHA512 signature; SePay: secret header + order cross-check), idempotent and safe against the browser-return / IPN race (see [Payments (VNPay & SePay)](#payments-vnpay--sepay))
- Abandoned `pending` orders are moved to `expired` by `PaymentExpiryWorker` (data is never deleted)
- Users can view their payment history and subscription status, and cancel their own Premium (access ends **immediately**; the unused time is **not refunded**; a cancelled trial cannot be taken again)
- `subscription-status` also returns `planId` / `planName` (taken from `UserSubscription.LastPaymentOrderId`), so the client can mark the current plan. Both are `null` for admin-granted Premium
- Buying again while Premium is active is allowed and **extends** the current expiry (renewal); the API does not block `create-order` for active subscribers (only trial plans are blocked)
- Plans advertise whatever feature strings the admin enters. There is no refund policy
- `Premium` can only be set through payment, a free trial or `admin/grant-subscription`, so every Premium user has a `UserSubscription` row (what `SubscriptionChecker` reads)
- Payment receipt e-mails are queued after a successful activation (paid or trial); a mail failure never fails the activation
- Admin tools to grant or revoke subscriptions, plus a revenue dashboard (summary, chart, by-plan, order list) whose dates are computed in **Vietnam time (GMT+7)** and filtered in the database, and an **Excel export** (3 sheets) with an audit log line
- Watch history with progress, heartbeat-based view tracking and view statistics. A view is counted only for a heartbeat that belongs to a real [play session](#play-sessions-ad-enforcement); per-session locking and a real-time clamp stop parallel or inflated heartbeats from farming views
- **Advertisements** for Free users: pre-roll / mid-roll / post-roll, either **Fixed** (the slots an admin attached) or **Random** (YouTube-style schedule built per view, front-loaded). Admins switch the mode and tune every parameter at runtime and can preview a sample schedule (see [Advertising & Ad Scheduling](#advertising--ad-scheduling))
- **Server-side ad enforcement (play sessions):** the server freezes the ad schedule for a view, measures how long each ad was really watched, and only issues the movie link (and counts the view) after the required ads were completed (see [Play sessions](#play-sessions-ad-enforcement))

### Social & Realtime
- Reviews and ratings (1–10) with statistics and moderation
- Favourites list
- Real-time notifications through SignalR (`/hubs/notifications`)
- AI assistant (Groq) with movie / TV retrieval, comparison and review-summary tools, rate limited per user; the shared Groq provider quota is enforced through Redis across API instances

### Performance
- Redis cache (Upstash) with `GetOrSetAsync` and pipeline batch invalidation
- `AsNoTracking()` on read queries
- In-memory cache for lightweight content metadata used by heartbeats
- Home collections: all Manual items of every section are loaded with **two queries in total** (movies + TV shows), and the admin list skips resolving Auto sections entirely

---

## Tech Stack

| Category | Technology |
|---|---|
| Runtime | ASP.NET Core (see `TargetFramework` in the `.csproj`) |
| ORM / Database | Entity Framework Core + PostgreSQL |
| Cache | Redis (Upstash) via StackExchange.Redis |
| Authentication | JWT Bearer + BCrypt, refresh token in HttpOnly cookie |
| Realtime | SignalR |
| Email | Gmail API OAuth2 or Resend API over HTTPS (background queue) |
| Video & images | Cloudinary |
| Metadata | TMDB REST API v3 |
| Payments | VNPay (HMAC-SHA512 signed callbacks) and SePay (secret-header IPN) |
| Excel export | ClosedXML (`UIAMovie.API` only) |
| AI | Groq (behind `IAiProvider`) |
| Validation | FluentValidation + DataAnnotations |
| TOTP helper | OtpNet (`TwoFactorAuthProvider`, not yet wired into the login flow) |

---

## Architecture Overview

```
┌──────────────────────────────────────────────────────────┐
│           React SPA (Vercel)  ──  HTTPS / WSS            │
└───────────────────────────┬──────────────────────────────┘
                            │  Authorization: Bearer <access token>
                            │  Cookie: refreshToken (HttpOnly, only on /api/auth/*)
┌───────────────────────────▼──────────────────────────────┐
│                   ASP.NET Core API (Render)               │
│  ForwardedHeaders → HTTPS → Security headers → Exception  │
│  middleware → CORS → Authentication → Rate limiter → Authz│
│                                                           │
│  Controllers │ SignalR Hubs │ Validators                  │
│        │                                                  │
│  Application Services (Auth, Movie, TvShow, Playback,     │
│  Payment, SubscriptionPlan, HomeSection, Notification,    │
│  AI, ...)                                                 │
│        │                       │                          │
│  Redis cache (Upstash)   Generic / specialised repos      │
│                          (EF Core + PostgreSQL)           │
└────────┬──────────────┬───────────────┬──────────────────┘
         │              │               │
   Cloudinary        TMDB API   VNPay / SePay / Groq / Gmail API / Resend
```

**Layer responsibilities**

The solution follows Clean Architecture: dependencies point inward (API → Application → Domain; Infrastructure implements Application's interfaces).

- **Controllers / Hubs** — HTTP routing, request and response shaping, authorization and rate-limit attributes
- **Services** — business logic, cache management, orchestration
- **Repositories** — data access via EF Core (`Repository<T>` plus specialised repositories such as `IUserRepository`, `IHomeSectionRepository`)
- **Middleware** — security headers, global exception handling
- **Infrastructure** — Redis, Cloudinary, JWT generator, email queue, TMDB / Groq / VNPay / SePay clients

**Where "security" code lives**

| Layer | Holds | Rule of thumb |
|---|---|---|
| `Application/Security` | *Policy*: `PasswordPolicy`, `TokenRevocationService` | Uses only interfaces and domain entities; stays valid if Redis or JWT is swapped out |
| `Infrastructure/Security` | *Mechanism*: `JwtTokenGenerator`, `TwoFactorAuthProvider` | Depends on a specific library (JWT, OtpNet, ...) |

---

## Authentication Flow

```
Login ─────────────► 200  { accessToken, expiresIn, user }
                          Set-Cookie: refreshToken=…; HttpOnly; Secure; SameSite=None; Path=/api/auth

(2FA enabled)  Login ► 200 { requiresOtp: true, userId }  ──►  POST /auth/otp/verify ──► same as above

Access token expires / page reload
   └─► POST /auth/refresh-token   (cookie sent automatically)
         ├─ valid        → new access token + rotated cookie
         ├─ just rotated → (≤ 30 s) same new session, no forced logout
         └─ invalid      → 401 and the cookie is deleted
```

Notes for the frontend:

- Keep the access token **in memory only** (module variable). Do not write it to `localStorage`.
- On start-up and on `401`, call `/auth/refresh-token` once (single-flight) and retry the original request.
- `Origin` of `/auth/refresh-token` and `/auth/logout` calls must be in `Cors:AllowedOrigins`, otherwise the API answers `403`.
- Because the cookie `Path` is `/api/auth`, a reverse proxy must forward `/api/*` unchanged.
- After a password change, ban, or role change the API invalidates existing access tokens. A `401` followed by a failed refresh means "sign in again"; after `POST /user/me/change-password` the frontend should send the user to the login page.
- Error responses always look like `{ "success": false, "message": "...", "statusCode": 400 }`, so `response.data.message` is always readable.

---

## Token Revocation

Access tokens are stateless JWTs, so they cannot be deleted. Instead, the API stores a **revocation mark** (Unix seconds) per user in Redis under `user:revoked:{userId}`. `OnTokenValidated` rejects any token whose `iat` is **less than or equal to** the mark. Tokens issued *after* the mark (a fresh login, a refresh, an unban) stay valid.

| Event | Access tokens | Refresh tokens / sessions |
|---|---|---|
| Ban user | Revoked | All deleted |
| Delete user | Revoked | Cascade-deleted |
| Change role | Revoked (client refreshes to get the new role) | Kept |
| Change password | Revoked | All deleted |
| Reset password (OTP) | Revoked | All deleted |
| Unban user | Unchanged (old mark expires; new logins work) | — |

Design notes:

- The mark's TTL is `AccessTokenLifetime + 1 h`, derived from configuration, so changing token lifetime cannot silently break revocation. Because the lifetime is capped at 60 minutes, the mark lives at most 2 hours.
- `<=` is deliberate: both `iat` and the mark have one-second resolution, and `<` would let through a token issued in the same second as the ban. The flip side is that a token issued in the very same second *after* the mark is also rejected; the client simply refreshes again.
- Revoking all sessions writes the mark **before** deleting refresh-token rows, so a failure while deleting sessions can never bring old tokens back to life.
- **Fail-open:** if Redis is unreachable, the check passes instead of taking the whole API down. A failed *write* of the mark is likewise not fatal, but then an old access token stays usable until it expires (at most 60 minutes), while refreshing is still blocked because the sessions are deleted. Switch `IsRevokedAsync` to fail-closed if your threat model prefers that.
- Implemented by `ITokenRevocationService` (Application) and injected into `AuthService`, `UserService` and the JWT bearer events.

---

## Subscription Plans

Plans are rows in the `SubscriptionPlans` table (entity `SubscriptionPlan`), managed through `SubscriptionPlanService` and `AdminPlanController` (`/api/admin/plans`, Admin only) and consumed by `PaymentService`. Nothing is hard-coded any more: the frontend renders what `GET /api/payments/plans` returns.

### Fields

| Field | Meaning |
|---|---|
| `PlanId` | Unique slug (`monthly_premium`, `student_monthly`, `trial_7d`). Lower-cased, **immutable** after creation. Orders reference it by string, not by FK |
| `Name`, `Description` | Display text |
| `PriceVnd` | Price in VND. `0` = free trial plan |
| `OriginalPriceVnd` | Optional strikethrough price (must be greater than `PriceVnd`) |
| `DurationDays` | 1–3650 |
| `IsMostPopular` | "Most popular" badge. Saving a plan with it set clears it on every other plan |
| `IsActive`, `SortOrder` | Sales switch and display order (then by price) |
| `FeaturesJson` | JSON array of feature strings, exposed as `features` |
| `IsTrial`, `MaxPerUser` | Trial flag and the maximum number of **successful** purchases per user (`null` = unlimited) |
| `AllowedEmailDomains` | CSV of allowed e-mail domains (`edu.vn,ac.vn`); empty = anyone |
| `StartsAt`, `EndsAt` | Sale window in UTC; `null` = open ended |

### Rules

| Rule | Detail |
|---|---|
| Plan id | `^[a-z0-9_]{3,50}$`, trimmed and lower-cased, must not already exist |
| Price | `0` (trial) or at least 10,000đ. Adjust the minimum to the real limits of VNPay / SePay |
| Original price | If set, must be greater than the price |
| Trial | Price 0 ⇒ `IsTrial = true` and `MaxPerUser` defaults to 1, so free Premium can never be unlimited |
| On sale | `IsActive` and `StartsAt ≤ now < EndsAt` |
| Sale window | `EndsAt` must be after `StartsAt` |
| E-mail domains | Normalised: `@` / `.` trimmed, lower-cased, de-duplicated. A user's host must equal a domain or end with `.domain` |
| Purchase limit | Counts `success` orders per `PlanId` (free-trial orders count too) |
| Editing | Does not change past orders: each `PaymentOrder` stores `PlanName`, `DurationDays` and `Amount` at purchase time |
| Deleting | Not supported. Switch the plan off instead, to keep the order history |

### Eligibility (`CheckEligibility`)

Checked in `create-order` (the source of truth) and reported per plan by `GET /payments/plans` when a token is sent. The first failing rule wins:

1. The plan is not on sale → "Gói này hiện không còn được bán."
2. The purchase limit is reached → "Bạn đã dùng thử gói này rồi." (trial) or "Bạn đã dùng hết số lần được mua gói này."
3. A trial plan while the user has active Premium → "Dùng thử chỉ áp dụng khi bạn chưa có gói Premium đang hoạt động."
4. The e-mail domain is not allowed → "Gói này chỉ dành cho email thuộc: …"

Anonymous requests always get `isEligible = true`; `create-order` checks again.

### Endpoints (`/api/admin/plans`)

| Method | Endpoint | Description |
|---|---|---|
| GET | `/` | All plans, including switched-off ones |
| POST | `/` | Create a plan (`UpsertPlanDTO`) |
| PUT | `/{id}` | Update a plan (`id` is the Guid, **not** `planId`; `planId` cannot change) |
| PATCH | `/{id}/active` | Body `{ "isActive": true \| false }` — switch sales on / off |

Validation errors come back as `400 { "message": "…" }`; unexpected errors as `500`.

### Manual grant

`POST /api/payments/admin/grant-subscription` takes `{ userId, planId, expiredAt }`. The plan only has to exist (a switched-off plan is fine, for example a trial given as a gift) and `expiredAt` must be in the future. The expiry is set exactly as given, it is **not** added to the remaining time, and the subscription is no longer linked to any order (`LastPaymentOrderId = null`).

### Migration & first plans

The `SubscriptionPlans` table needs a migration. `/payments/plans` returns an empty list until at least one plan exists, so create your first plans (for example `monthly_premium` and `yearly_premium`) through the admin UI or `POST /api/admin/plans`, or seed them in the migration.

```bash
dotnet ef migrations add AddSubscriptionPlans --project UIAMovie.Infrastructure --startup-project UIAMovie.API
dotnet ef database update --project UIAMovie.Infrastructure --startup-project UIAMovie.API
```

---

## Payments (VNPay & SePay)

Both gateways share one order model and one confirmation core (`ConfirmOrderAsync`). The gateway is chosen by `paymentProvider` (`"vnpay"` | `"sepay"`) in `create-order`. Plans priced at 0 skip the gateways entirely (see below).

### Flow

```
1. POST /api/payments/create-order { planId, paymentProvider }
      → plan must exist, be on sale and the user must be eligible (see Subscription Plans)
      → price 0  : ActivateFreePlanAsync — order (provider=free, status=success) + Premium in one SaveChanges
                   → { paymentMethod: "none", paymentUrl: "" }  FE: no redirect, go to /payment/result
      → price > 0: PaymentOrder (status=pending, expires in 15 min)
                   the user's other still-valid pending orders become `cancelled` ("Thay bằng đơn mới")
        → VNPay : { paymentMethod: "redirect",  paymentUrl }       FE: location.href = paymentUrl
        → SePay : { paymentMethod: "form_post", paymentUrl, formFields }
                                                                   FE: POST a hidden form, fields in the SAME order

2. User pays on the gateway.
      VNPay → GET  /api/payments/vnpay/ipn             (server-to-server)
            + GET  /api/payments/vnpay/return          (user's browser)      both idempotent
      SePay → POST /api/payments/sepay/ipn             (server-to-server, header X-Secret-Key)
            + GET  /api/payments/sepay/return/{orderCode}/{success|error|cancel}   (browser)

3. ConfirmOrderAsync (shared)
      Redis lock  payment:ipn:{orderCode}  (atomic INCR, 30 s)    only one request proceeds
        → load order; the order's provider must equal the callback's provider
        → reject if no longer pending                              idempotent (late successes excepted)
        → check amount (VND)
        → ONE SaveChanges: order + UserSubscription + User.SubscriptionType
        → invalidate user / subscription caches, queue the receipt e-mail

4. The return endpoints redirect to {Frontend}/payment/result?status=…&orderCode=…
```

`status` in that URL is for display only. The frontend confirms the real result through `GET /api/payments/history` (looks the order up by `orderCode`) or `GET /api/payments/subscription-status`.

### Free (trial) plans

- `ActivateFreePlanAsync` takes an atomic Redis lock `payment:free:{userId}:{planId}` (30 s) against double clicks, creates the order as `success` (`Provider = "free"`, `Amount = 0`) and upgrades the subscription in a single `SaveChanges`.
- The order is the evidence for `MaxPerUser`: cancelling the trial later does **not** give it back.
- Free orders never go through `ConfirmOrderAsync` (their provider matches no gateway) and are excluded from revenue figures.

### VNPay

- **Signature** is computed over *every* `vnp_*` parameter in the query (except `vnp_SecureHash` / `vnp_SecureHashType`, empty values skipped, sorted ordinally, `UrlEncode`d, HMAC-SHA512) and compared in constant time. It does not depend on the DTO, so extra parameters from VNPay never break verification.
- Success only if `vnp_ResponseCode == "00"` **and** `vnp_TransactionStatus == "00"`; `vnp_Amount / 100` must equal the order amount.
- **Time zone:** `vnp_CreateDate` / `vnp_ExpireDate` are always GMT+7, regardless of the server's time zone.

IPN answers (HTTP 200 with `{ "RspCode", "Message" }` for every outcome):

| RspCode | Meaning |
|---|---|
| `00` | Confirmed |
| `01` | Order not found |
| `02` | Order already confirmed |
| `04` | Invalid amount |
| `97` | Invalid signature |
| `99` | Busy (another request holds the lock) or unknown error — VNPay will retry |

### SePay

- The IPN has **no signature**; it is authenticated by the `X-Secret-Key` header, checked *before* touching the lock or the database.
- Only `notification_type = ORDER_PAID` with `order_status = CAPTURED` and `transaction_status = APPROVED` confirms an order. Any other status is ignored (never marks the order `failed`, so a valid payment arriving later still works). `TRANSACTION_VOID` is only logged for manual review — it does not revoke the plan.
- `order_amount` is real VND (no ×100) and may arrive as a string such as `"50000.00"`; a non-integer amount is rejected as an amount mismatch. The invoice number is our `orderCode`, and the order's provider must be `sepay`.
- URLs handed to SePay use a path segment (`/sepay/return/{orderCode}/{result}`) instead of a query string so the signed values contain no `&`.

### Order lifecycle

`pending` → `success` | `failed` | `expired` | `cancelled`.

- Listings and statistics show a `pending` order past `ExpiredAt` as **`expired`** (a display rule only — the row is not changed, so a late callback is still processed).
- `PaymentExpiryWorker` runs every 10 minutes and moves `pending` orders older than `ExpiredAt + 30 min` (grace) to `expired` with a conditional `UPDATE`, which is safe when several instances run it at once. It never deletes data. A callback that confirms an order in the same moment wins, because the `UPDATE` only touches rows that are still `pending`.
- `failed` means the gateway reported an error, the amount did not match, or the gateway could not create the payment.
- `cancelled` means the order was **replaced by a newer one**: `create-order` marks the user's other still-valid `pending` orders as `cancelled` (reason "Thay bằng đơn mới") in the same `SaveChanges` that inserts the new order, so opening and abandoning the gateway never piles up `pending` rows. Cancelled orders appear in `totalOrders` but not in `successRate`.
- **Late payments are honoured:** a *successful* callback for an `expired` or `cancelled` order (worker timeout, superseded order, slow bank transfer) still confirms the order, grants Premium and clears the failure reason; a *failed* callback for such an order is ignored. Money that left the customer's account is never left without a plan.
- **Order code:** `ORD-yyyyMMdd-XXXXXXXX` (8 random hex characters from a cryptographic RNG), checked for existence before use; `PaymentOrder.OrderCode` also has a unique index as the last line of defence.

### Database indexes & migration

`MovieDbContext` defines, for payments: unique `PaymentOrder.OrderCode`; `PaymentOrder (UserId, Status)`, `(Status, ExpiredAt)`, `PaidAt`, `CreatedAt` (expiry worker, "one open order per user", revenue queries); and a **unique** `UserSubscription.UserId`. For plans, see [Subscription Plans](#subscription-plans) (a unique index on `SubscriptionPlans.PlanId` is recommended, see [Roadmap](#roadmap)).

Before applying the migration that makes `UserSubscription.UserId` unique, make sure no user has two rows (keep the one with the latest `ExpiredAt`):

```sql
SELECT "UserId", COUNT(*) FROM "UserSubscriptions" GROUP BY "UserId" HAVING COUNT(*) > 1;
```

```bash
dotnet ef migrations add PaymentIndexes --project UIAMovie.Infrastructure --startup-project UIAMovie.API
dotnet ef database update --project UIAMovie.Infrastructure --startup-project UIAMovie.API
```

### Notes

- **Stacking:** paying while Premium is still active extends from the current expiry date, not from today. The frontend therefore offers "renew" instead of blocking the purchase. A trial plan is the exception: it is refused while Premium is active.
- **Source of truth:** use `GET /payments/subscription-status` (backed by `UserSubscription` and `ExpiredAt`) to decide who is Premium. `User.SubscriptionType` is a convenience copy and is not read by `SubscriptionChecker`. The status is cached for 10 minutes and invalidated on every upgrade, cancel, grant and revoke.
- **Current plan:** `planId` / `planName` come from the order stored in `UserSubscription.LastPaymentOrderId`. A manual grant clears that link, so they are `null` for admin-granted Premium.
- **Cancel:** `DELETE /payments/subscription/me` deletes the subscription (no remaining-time refund, no grace period) and clears the Premium cache.
- **Atomicity:** all repositories share one scoped `DbContext`, so a single `SaveChanges` stores the order, the subscription and the user together. If you ever stop sharing the context, revisit this.
- **Limit of the lock:** the Redis lock only protects within one Redis instance. For absolute safety against double-crediting, add a concurrency token (`xmin` on PostgreSQL) to `PaymentOrder` (see [Roadmap](#roadmap)).
- Production must set `Backend:PublicUrl` and `Frontend:Url` (or `FRONTEND_URL`); the API refuses to guess them outside Development.
- **Duplicate routes break everything:** the admin revenue / order endpoints live only in `AdminRevenueController` (URLs unchanged: `/api/payments/admin/...`). Declaring the same route again in `PaymentController` makes ASP.NET Core throw `AmbiguousMatchException` and every one of those requests returns HTTP 500 before reaching any action.

### Revenue reporting & Excel export

Implemented by `RevenueService` (Application) and `AdminRevenueController` + `RevenueExcelExporter` (API).

- **Time zone:** the database stores UTC; every report day / month is **Vietnam time (GMT+7, no DST)**. `VnTime` converts the VN day boundary to UTC and the database does the filtering, so no table is loaded into memory. `from` / `to` are *dates*, both inclusive, and `from` must not be after `to` (otherwise `400`). API timestamps are UTC.
- **Revenue** is the sum of `success` orders by **paid date**, as the customer paid through the gateway — **before** gateway fees and refunds / voids. Free-trial orders (`provider = "free"`, 0đ) are not counted in the payment metrics.
- **Summary** (`GET /admin/revenue/summary`): `totalRevenue`, `totalOrders`, `successOrders`, `pendingOrders` (not yet expired), `failedOrders` (gateway error / wrong amount only), `expiredOrders`, `cancelledOrders` (replaced by a newer order), `successRate = success / (success + failed + expired)` (pending and cancelled excluded), `averageOrderValue`, `todayRevenue` / `todayOrders`, `currentMonthRevenue` / `currentMonthOrders`, `lastMonthRevenue`, `monthOverMonthGrowth` (**`null`** when last month is 0 — no fake 100 %), `activePremiumUsers`, `expiringIn7Days`, `generatedAt`.
- **Chart** (`GET /admin/revenue/chart`): `groupBy=month&year=…` or `groupBy=day&year=…&month=…`; every day / month is returned (0 when empty) so the chart never has gaps. `year` defaults to the current VN year.
- **By plan** (`GET /admin/revenue/by-plan`): revenue, orders and share per plan, optional `from` / `to`.
- **Orders** (`GET /admin/orders`): filter (`status`, `planId`, `provider`, `from`, `to` by **created date**, `search` by order code or e-mail) and paging run in the database; `pageSize` is clamped to 1–100. `status` is the effective status (a stale `pending` is `expired`; an unknown value is `400`). `provider` accepts `vnpay`, `sepay` or `free`.
- **Export** (`GET /admin/revenue/export?from&to&status&provider&planId`): returns `doanh-thu_<yyyyMMdd>_<yyyyMMdd>.xlsx` (or `doanh-thu_toan-thoi-gian.xlsx`) with three sheets — *Tổng quan*, *Theo gói*, *Đơn hàng*. Without `status` only `success` orders are exported; successful orders are filtered by **paid date**, other statuses by **created date**. More than 50,000 rows → `400` asking to narrow the range. Cells that start with `= + - @` are neutralised against spreadsheet formula injection, and each export writes an audit log line (admin id, range, status, row count) because the file contains customer e-mails.

---

## Advertising & Ad Scheduling

Implemented by `AdService` + `RandomAdPlanner` (Application), `AdScheduleOptions` (Application/Options) and `AdsController` (API). Only Free users receive ads; the player opens a [play session](#play-sessions-ad-enforcement) before playback starts and the schedule comes back inside it.

### Scheduling modes

| Mode | Behaviour |
|---|---|
| `Fixed` (default) | Plays exactly the admin's **Global Slots** and per-content **Overrides** (an Override at a position replaces the Global Slots at that position) |
| `Random` | Builds a **new schedule for every view** from the ads attached to Global Slots. Content that has an Override (its own, or its show's) keeps its hand-made schedule |

### Content scopes

The player asks for ads by `Movie` or `Episode` only. `TvShow` therefore means **the whole show**:

- A Global Slot with `appliesTo = TvShow` applies to **every episode**; `appliesTo = null` means all formats (movies + episodes)
- An Override of type `TvShow` applies to every episode of that show; an episode's own Override wins over its show's. The player passes the show id as `?parentId=` and the cache key follows the override's source, so removing a show override refreshes all its episodes

### Random algorithm (`RandomAdPlanner`, pure logic — no DB, cache or DI)

1. **Pool** — the distinct ads (with a video URL) found in the merged Global Slots for the content type. An ad only needs to be attached to *any* Global Slot to enter the pool.
2. **Pre-roll (front-loaded)** — the number of opening ads is drawn from `PreRollWeights` (index *i* = weight of "*i* ads"). Default `{5, 40, 40, 15}` → 0 ads 5 %, 1 ad 40 %, 2 ads 40 %, 3 ads 15 %. The count is capped at the pool size so a single ad is never repeated back-to-back.
3. **Mid-roll (everything is a percentage of the video's own duration)** — mid-roll *k* sits near `k × MidRollIntervalRatio` (0.2 → 20 %, 40 %, 60 %, 80 %), moved by a random ± `JitterRatio × interval`. A 2-minute video and a 2-hour video get the same proportions:
   - never closer than `MinMidRollGapRatio` of the duration to the previous mid-roll (or to the start)
   - none inside the last `EndGuardRatio` of the video, and at most `MaxMidRolls`
   - offsets are rounded **up** to whole seconds and kept strictly increasing
   - optional `MinDurationForMidRollSeconds` (default 0 = off) drops mid-rolls for very short videos
   - none when `durationSeconds` is 0 / missing (client values are clamped to 0–24 h)
4. **Post-roll** — appears with probability `PostRollChance`.
5. **Ad picking** — a shuffle-bag over the pool: every ad is used once before any repeats, and the same ad is never picked twice in a row. Every placement gets its **own `SlotId`** because the frontend uses it as the "already played" key for mid-rolls.

The random plan is never cached (each view differs); only the pool (global slots) comes from the cache. `GET /ads/content/...` answers `Cache-Control: no-store`.

### Settings (editable by Admin)

`AdScheduleOptions` is bound from `Ads:Schedule` (defaults below). An admin can override it at runtime through `PUT /api/ads/schedule-settings`; the override is stored in the cache service under `ads:schedule-settings` (TTL 365 days) and falls back to appsettings when absent. Every read and write goes through `Normalized()`, which clamps values (≤ 6 pre-roll weights each 0–1000 and a positive sum, ratio 0–1, jitter 0–0.9, gap ≥ 30 s, max mid-rolls 0–20, post-roll chance 0–1).

> **Persistence note:** with an in-memory cache the override is lost on restart (appsettings applies again). With Redis (Upstash) it survives restarts. To make it durable regardless of the cache, store the options in a table.

### Duration is required for mid-rolls

The player must call `GET /api/ads/content/{contentType}/{contentId}?durationSeconds=<seconds>` (episodes also send `&parentId=<showId>`). The service passes it to the planner; without it Random mode produces pre-/post-roll only.

> The player no longer calls this endpoint. `POST /api/playback/session` resolves the duration from the database (movie runtime, or the episode's runtime with the show's as fallback), so a client cannot send `durationSeconds=1` to avoid mid-rolls. The endpoint stays public for tooling and debugging, but it only *describes* a schedule: it grants nothing.

### Admin preview

`POST /api/ads/schedule-preview` uses the options in the request body (unsaved values) or the saved ones. `contentType` omitted / `null` = **all formats** (movies + episodes). In `Random` mode it runs the real planner; in `Fixed` mode it returns the fixed schedule. The response is `{ mode, durationSeconds, pool: [{ adId, title, durationSeconds }], schedule: { preRoll, midRoll, postRoll } }` — `pool` is the list of ads the scheduler may draw from (empty = nothing will play). Nothing is stored.

```http
POST /api/ads/schedule-preview
Authorization: Bearer <admin-access-token>
Content-Type: application/json

{ "contentType": "Movie", "durationSeconds": 7200, "options": { "mode": "Random", "midRollIntervalRatio": 0.2 } }
```

### Play sessions (ad enforcement)

Implemented by `PlaySessionService` (Application), `PlaySessionController` and `PlayerIdentity` (API). The ad schedule alone only *asks* the client to show ads; a play session makes the server the source of truth for "has this viewer watched the ads?".

```
1. POST /api/playback/session { contentType, contentId, parentId? }
        → server freezes the schedule, returns { playSessionId, requiresAds, ads{preRoll,midRoll,postRoll}, planDurationSeconds, expiresInSeconds }
2. per ad:  POST /api/playback/session/{id}/ads/{grantRef}/start
            POST /api/playback/session/{id}/ads/{grantRef}/complete   (server measures the real elapsed time)
3. GET  /api/playback/movie/{id}  (or the episode routes) with header  X-Play-Session: {id}
        → 428 ADS_REQUIRED until every pre-roll is complete, then the playback URL
4. POST /api/playback/heartbeat[/tvshow]  { …, playSessionId, positionSeconds }
        → counted only if every mid-roll at or before positionSeconds is complete
```

| Rule | Behaviour |
|---|---|
| Who gets ads | `requiresAds = false` when the viewer is signed in and `ISubscriptionChecker.CanWatchPremiumContentAsync` is true. Everyone else gets the schedule |
| Duration | Taken from the database, never from the client. Offsets are returned with `planDurationSeconds`; the player rescales them to the real file duration |
| Required watch time | `min(SkipAfterSeconds, DurationSeconds)`, or the full duration when the ad cannot be skipped, with a 2 s tolerance. Reporting `complete` earlier answers `409 TOO_EARLY` |
| Order | Pre-rolls must be started and completed in order (`409 OUT_OF_ORDER`). Mid-/post-rolls can only start after the movie link was issued |
| Owner | The session is bound to the user id, or to the guest id (`X-Guest-Id` header, then the `guest_id` cookie). Another viewer using the id gets `403` |
| Binding | The session is bound to one content item. For episodes `contentId` is the **episode id** and `parentId` the show id |
| Lifetime | Stored in the cache service under `playsession:{id}` (128-bit random id), TTL 6 h refreshed on every write. Expired or missing → `410` on ad and heartbeat calls, `428` on the playback link (the player opens a new session) |
| Heartbeat | `410` = session gone (client stops sending), `428` = a mid-roll before `positionSeconds` was not watched (beat ignored), `403` = wrong owner or content. A heartbeat without `positionSeconds` is treated as "at the end of the movie" |
| Episode heartbeat | `EpisodeId` is required (the session is bound to the episode) |

Status codes of `POST …/ads/{ref}/start|complete`: `200`, `400 UNKNOWN_AD`, `403 FORBIDDEN`, `409 OUT_OF_ORDER | TOO_EARLY`, `410 NO_SESSION`.

**What this does not do.** Once a signed link has been issued it can be played anywhere until it expires, and mid-rolls are still played by the client: the server only enforces them where it can see them (issuing the link and counting the view). Hard enforcement needs expiring signed URLs (see [Roadmap](#roadmap)) or server-side ad insertion. Session state and the per-session locks live in one process, so several instances need a distributed lock.

---

## Playback telemetry

The first server-confirmed playback funnel is implemented by `PlaybackTelemetryEvent`, `PlaybackTelemetryService` and the existing playback/view-tracking flows. The React frontend lives in a separate repository; these events are generated by successful backend requests and are not accepted from a client-supplied event payload.

### Events currently recorded

| Event | Server confirmation | Frontend responsibility |
|---|---|---|
| `detail_opened` | Successful `GET /api/movies/{id}` or `GET /api/tvshows/{id}` | Call the normal detail endpoint |
| `playback_started` | Playback URL is returned after play-session/ad validation | Create a play session, complete required ads, then send `X-Play-Session` |
| `watch_progress` | Valid movie/show heartbeat; seconds are clamped by server time | Send the existing heartbeat at the normal interval |
| `playback_completed` | Accumulated server-confirmed watch time reaches 90% of the database duration | Do not mark completion locally |

The event stores only content type/id, event type, server UTC time, bounded watch/duration values, a play/view session reference and a one-way identity hash. Playback errors additionally store only a whitelisted error code and normalized `device` / `browser` values. Raw access tokens, refresh tokens, email addresses, guest IDs and signed playback URLs are not stored. Start and completion have a unique event key per source session so repeated requests do not duplicate them.

### Frontend contract

The player must preserve these headers on playback and heartbeat requests:

```http
X-Play-Session: <playSessionId>
X-Guest-Id: <guestId>
```

Relevant routes are documented in [Playback & play sessions](#playback--play-sessions--apiplayback): `POST /api/playback/session`, the ad start/complete routes, playback URL routes, `POST /api/playback/heartbeat` and `POST /api/playback/heartbeat/tvshow`. A heartbeat without `playSessionId` is rejected; a foreign session must not be retried with another user's identity.

### Client QoE contract

The existing `POST /api/telemetry/player` endpoint remains compatible and collects in-memory player QoE/Web Vitals aggregates. It accepts `sessions`, `vitals` and `apiTimings`; `{ "events": [...] }` is not a supported payload. For persisted playback-error breakdowns, a session may include the additive fields `contentId` and `browser`:

```json
{
  "sessions": [{
    "contentId": "00000000-0000-0000-0000-000000000001",
    "kind": "movie",
    "device": "desktop",
    "browser": "chrome",
    "watchSeconds": 120,
    "startupMs": 850,
    "stallCount": 1,
    "stallMs": 1200,
    "errors": ["HLS_NETWORK_ERROR"]
  }],
  "vitals": [],
  "apiTimings": []
}
```

Only whitelisted error codes and device/browser values are persisted. Client QoE data is still instance-local and is lost on API restart; the playback funnel and persisted playback-error rows are separate data sources.

### Admin playback analytics

`GET /api/admin/telemetry/playback` is Admin-only and returns the server-confirmed funnel plus persisted playback errors. `from` and `to` are an exclusive range; UTC values are accepted, while unspecified date-time values are interpreted as Vietnam time. The default range is the previous 24 hours and the maximum range is 31 days.

```json
{
  "fromUtc": "2026-12-01T17:00:00Z",
  "toUtcExclusive": "2026-12-02T17:00:00Z",
  "detailOpens": 120,
  "playbackStarts": 80,
  "completed": 52,
  "watchSeconds": 93600,
  "startRate": 66.67,
  "completionRate": 65.0,
  "errorsByContent": [{ "contentType": "movie", "contentId": "...", "errorCode": "HLS_NETWORK_ERROR", "count": 3 }],
  "errorsByDeviceBrowser": [{ "errorCode": "HLS_NETWORK_ERROR", "device": "desktop", "browser": "chrome", "count": 2 }]
}
```

The database changes are `AddPlaybackTelemetryEvents` and `AddPlaybackTelemetryErrorDimensions`:

```bash
dotnet ef database update --project UIAMovie.Infrastructure --startup-project UIAMovie.API
```

---

## Home Collections

Admins build the home page from "collections" (`HomeSection`) without a deploy. Implemented by `HomeSectionService` + `IAutoRule` implementations (Application), `HomeSectionRepository` (Infrastructure), `HomeSection` / `HomeSectionItem` (Domain) and `HomeSectionsController` (API). The backend stores **only data**: the layout is a whitelisted key and the frontend decides how to draw it.

### Data model

| Entity | Field | Meaning |
|---|---|---|
| `HomeSection` | `Title`, `Subtitle` | Display text (max 120 / 250 characters) |
| | `Layout` | Layout **key** (lower-case, whitelisted in `HomeSectionConstants.Layouts`; must match the frontend's registry) |
| | `ConfigJson` | Layout options as JSON (`jsonb`): `accent`, `columns`, `rows`, `numbered`, `reverse`, … Max length `HomeSectionConstants.MaxConfigLength` |
| | `SortOrder`, `IsActive` | Position on the page and the on / off switch |
| | `StartAt`, `EndAt` | Display window in UTC; `null` = unbounded |
| | `SourceType` | `Manual` or `Auto` |
| | `AutoRule`, `AutoParam`, `AutoContentType`, `ItemLimit` | Auto source: rule key, rule parameter, `movie` / `tvshow` / `all`, maximum items |
| `HomeSectionItem` | `ContentType`, `ContentId`, `Order` | A movie or TV show of a Manual section. **No foreign key** (the target is polymorphic); existence is checked on save and dead references are skipped on read |

### Auto rules

Each rule implements `IAutoRule` (`Key`, `Label`, `ParamKind`, `ValidateParam`, `ResolveAsync`). `ResolveAsync` returns `(card, key)` pairs; the service sorts them by `key` descending (so movies and TV shows mix correctly when the type is `all`) and takes the top `limit`.

| Key | Label | Parameter | Order |
|---|---|---|---|
| `trending` | Đang thịnh hành | – | Repository trending score |
| `latest` | Mới phát hành | – | Release / first-air date, newest first |
| `top_rated` | Đánh giá cao | – | IMDb rating |
| `genre` | Theo thể loại | `GenreId` (Guid) | Rating |
| `upcoming` | Sắp chiếu | – | Future release date, nearest first (key is negated) |
| `year` | Theo năm | Year 1900–2100 | Rating |
| `country` | Theo quốc gia | ISO 3166-1 alpha-2 (`KR`, `JP`, `US`), stored upper-case | Rating |

Only published titles are returned. `ParamKind` (`none` / `genre` / `year` / `country`) is exposed through `/meta`, so the admin UI renders the right input without hard-coding rules.

**Add a rule**
1. Create a class implementing `IAutoRule` (or derive from `ParamRatingRuleBase` for "filter + sort by rating")
2. Register it: `services.AddScoped<IAutoRule, XxxRule>();`
3. Nothing else: the service, `/meta` and validation pick it up automatically. The admin UI only needs a Vietnamese label if the default `Label` is not enough

### Read path

```
GET /api/home-sections
  1. cache "home:sections" (5 min)  →  miss: load active sections + items,
       Manual items of ALL sections: 2 queries (movies + TV shows),
       Auto sections: resolved through their rule
  2. THEN filter by StartAt / EndAt and drop sections with 0 items   ← after the cache, so scheduling is exact
```

- Manual items pointing at a missing or unpublished title are dropped silently.
- Auto limits are clamped by the layout's cap (`HomeSectionConstants.EffectiveLimit`), including old rows saved with a larger limit.
- The admin list (`GET /admin/home-sections`) is **not cached** and does **not resolve Auto sections** (their `items` are empty): each Auto section costs several heavy queries and the page only needs the configuration. `GET /admin/home-sections/{id}` does resolve them.
- Cards (`HomeContentCardDTO`) carry what the UI needs in one payload: ids, texts, poster / backdrop, rating, release date, origin country, genres, `isPremium`, `isUpcoming`, duration or seasons, and the trailer (`trailerKey` extracted from a YouTube URL of a `trailer` video, or `trailerVideoUrl` of a `trailer_upload` video).

### Write path & validation

Create and update share `ValidateAndNormalizeAsync`; any failure is a `400 { "message": "…" }`.

| Rule | Detail |
|---|---|
| Title | Required, trimmed, ≤ 120 characters; subtitle ≤ 250 (empty becomes `null`) |
| Layout | Trimmed, lower-cased, must be in `HomeSectionConstants.Layouts` |
| Window | Dates are converted to UTC; `StartAt` must be before `EndAt` |
| Config | Serialised size ≤ `MaxConfigLength`; `accent` must match `^#[0-9a-fA-F]{6}$` (an empty value removes it), so no arbitrary string ever reaches the home page's inline styles |
| Manual | Content types `movie` / `tvshow`, non-empty ids, duplicates ignored, ≤ `MaxManualItems`, every id must exist (error lists the missing ids). Order is the order sent |
| Auto | Rule must exist, `AutoContentType` ∈ `movie` / `tvshow` / `all`, `ValidateParam` must pass (the parameter is dropped when the rule takes none), `ItemLimit` is clamped to the layout cap |
| Update | Items are replaced as a whole (`ReplaceItems`: remove old, add new explicitly so EF marks them as `Added`, since the Guid keys are already set) |

- **Create** appends at `max(SortOrder) + 1` and answers `201 { id }`.
- **Reorder** takes every id in the new order and rewrites `SortOrder` as `0..n-1`; unknown ids are skipped.
- **Active** toggles `IsActive` without touching anything else.
- Every write removes the cache key `home:sections`, so the next public request rebuilds it.

### Migration

```bash
dotnet ef migrations add AddHomeSections --project UIAMovie.Infrastructure --startup-project UIAMovie.API
dotnet ef database update --project UIAMovie.Infrastructure --startup-project UIAMovie.API
```

### Wiring checklist

- `MovieDbContext`: `DbSet<HomeSection>` and `DbSet<HomeSectionItem>` (cascade delete from section to items; `ConfigJson` as `jsonb`)
- DI: `IHomeSectionService → HomeSectionService`, `IHomeSectionRepository → HomeSectionRepository`, `IClock`, and **one `IAutoRule` registration per rule** (all seven above). A rule that is not registered is rejected as "AutoRule không hợp lệ" and a stored section pointing to it resolves to an empty list
- `ICacheService` must be available (Redis in production)

---

## Banners

Admins create promotional banners (offers, events, plan discounts) without a deploy. Implemented by `BannerService` (Application), `IBannerContextProvider` → `BannerContextProvider` (Infrastructure: viewer and plan lookups), `BannerRepository` (Infrastructure), `Banner` / `BannerEvent` (Domain), `BannerDTOs` (Application) and `BannersController` (API). As with Home Collections, the backend holds **data and rules only**; the frontend draws the banner.

### Data model

| Group | Fields | Meaning |
|---|---|---|
| Content | `Title` (≤ 150, required), `Subtitle` (≤ 300), `CtaText` (≤ 40), `BadgeText` (≤ 20), `AltText` (≤ 200, falls back to `Title`) | Text rendered by the frontend on top of the image |
| Image | `ImageUrl`, `ImageWidth`, `ImageHeight`, `MobileImageUrl` (+ width / height), `*CloudinaryPublicId`, `BackgroundColor` (`#RRGGBB`), `FitMode` (`contain` \| `cover`), `MaxHeight` (80–2000 px) | Desktop image is required; the mobile one is optional (null = use the desktop image). `BackgroundColor` fills the box while the image loads |
| Link | `LinkUrl`, `OpenInNewTab` | `http(s)` URL or an internal path `/...`. Empty + `PlanId` → deep link to the plan (see below) |
| Placement | `Placement`, `DisplayOrder` | Where it shows and the order inside that placement |
| Audience | `Audience` | `All`, `Guest` (not signed in), `Free` (signed in, no active Premium), `Premium` (active Premium) |
| Schedule | `StartAt`, `EndAt` (UTC), `IsActive` | `null` = unbounded |
| Plan | `PlanId`, `ShowPlanPrice` | Promoted `SubscriptionPlan.PlanId`; `ShowPlanPrice` returns the live price block |
| Targeting hints | `Device` (`all` \| `desktop` \| `mobile`), `TargetGenres` (CSV, ≤ 10), `TargetPages` (CSV of internal path prefixes, ≤ 20), `AbGroup` (≤ 40) | Returned to the frontend, which applies them (see the table below) |
| Popup behaviour | `DisplayDelaySeconds` (0–300), `DismissCooldownHours`, `InteractionCooldownHours` (0–8760), `MaxShows` (1–20), `ShowIntervalHours` (0–8760) | `Popup` placement only. The public API fills the defaults from `BannerPopupDefaults`: 8 s delay, 24 h after a close, 168 h (7 days) after a CTA click |

### Placements

`GET /api/banners/placements` returns the recommended image size and the maximum number of banners for each placement (used by the admin form). `BannerPlacementRules.MaxItems` also caps what the public list returns.

| Placement | Desktop | Mobile | Max items | Note |
|---|---|---|---|---|
| `HomeHero` | 1920×720 | 960×1200 | 8 | Carousel at the top of the home page |
| `HomeMiddle` | 1920×400 | 960×480 | 3 | |
| `PricingPage` | 1600×500 | 960×600 | 3 | |
| `PlayerPage` | 970×250 | 640×200 | 2 | |
| `Popup` | 1080×1080 | 1080×1080 | 5 | Returns up to 5 candidates by priority; the frontend shows one per session and skips campaigns that hit a frequency limit |
| `MovieDetail` | 1600×400 | 960×480 | 2 | |
| `Browse` | 1920×300 | 960×360 | 2 | |
| `StickyBottom` | 960×120 | 960×120 | 1 | Mobile bar fixed to the bottom |

### Read path

```
GET /api/banners?placement=HomeHero      (guests and signed-in users)
  1. cache "banners:active:{placement}" (5 min) → miss: all IsActive banners of that placement,
       ordered by DisplayOrder then newest first. NOT filtered by viewer or time
  2. filter in memory, per request:
       a. StartAt / EndAt window                        (no background job needed)
       b. Audience vs the viewer (guest / free / premium)
       c. attached plan: off / outside its sale window / deleted / not eligible → banner hidden
  3. map to the public DTO, take at most BannerPlacementRules.MaxItems(placement)
```

- The cached value is the full admin DTO; the public DTO is built afterwards, so the admin-only fields never leave the service.
- The result depends on the viewer, so the controller answers `Cache-Control: public, max-age=60` for guests (CDN friendly), `private, max-age=60` for signed-in users, and always `Vary: Authorization`.
- **Every write** (create, update, activate, delete) removes the cache keys of **all** placements, because a banner can change placement.

### What the backend filters and what the frontend applies

| Rule | Where | Notes |
|---|---|---|
| Active flag, `StartAt` / `EndAt` | **Backend** | Exact, evaluated on every request |
| `Audience` | **Backend** | `Guest` / `Free` / `Premium` from the token and `UserSubscription.ExpiredAt` |
| Attached plan state and eligibility | **Backend** | Same rules as `create-order` (see [Plan-linked banners](#plan-linked-banners)) |
| Max items per placement | **Backend** | `BannerPlacementRules` |
| `Device` | Frontend | The backend returns the field; the frontend hides non-matching banners |
| `TargetPages` | Frontend | Prefix match against `location.pathname` |
| `TargetGenres` | Frontend | Compared with the genres of the current movie |
| `AbGroup` | Frontend | Banners of the same group and placement: show one per viewer, chosen at random |
| `MaxShows`, `ShowIntervalHours`, delay, cooldowns | Frontend | Stored per browser; the backend only supplies the numbers |

### Plan-linked banners

Setting `PlanId` ties the banner to a subscription plan:

- **Visibility:** the banner is hidden when the plan is switched off, outside `StartsAt` / `EndsAt`, no longer exists, or the signed-in viewer is not eligible (purchase limit reached, trial while Premium is active, e-mail domain not allowed). Guests are always treated as eligible, because `create-order` checks again after sign-in. `BannerContextProvider.IsEligible` mirrors the rules of `create-order`; keep the two in sync when one changes.
- **Price block:** with `ShowPlanPrice = true` the public DTO carries `plan` (`BannerPlanDTO`): `priceVnd`, `priceDisplay` (`69.000đ`, or `Miễn phí` for 0), `originalPriceDisplay`, `discountPercent`, `durationDays`, `isTrial`, `endsAt` (for a countdown). Without it the field is `null`. The price always comes from the plan row, so changing the plan changes the banner immediately.
- `ShowPlanPrice` requires a `PlanId`, and the plan must exist when the banner is saved.

### Links and attribution

`LinkUrl` in the public DTO is already resolved (`RawLinkUrl` is what the admin typed; it is returned to admins only):

- empty link + `PlanId` → `/packages?plan={PlanId}` (the frontend preselects the plan)
- any internal link (`/...`) gets `banner={id}` appended

The frontend remembers that `banner` id and sends it back when it creates an order. `ResolveAttributionAsync(bannerId, planId)` returns the id only if the banner exists **and** its `PlanId` equals the ordered plan (case-insensitive); otherwise `null`, so a forged id cannot credit revenue to another banner. A banner that has since been switched off or expired still counts, so a payment made after a campaign ended is still attributed.

### Write path & validation

Create and update validate **everything first** and upload afterwards; any failure is `400 { "error": "…" }`.

| Rule | Detail |
|---|---|
| Image | Send `ImageFile` **or** `ImageUrl`; if both are sent the file wins. URLs must be `https` (avoids mixed content) and ≤ 2000 characters. Width / height 1–8000 |
| Link | Internal path `/...` (not `//host`, no `\`) or `http(s)` URL; `javascript:` and similar are rejected |
| Time | `StartAt` / `EndAt` accept ISO with an offset. A value **without** `Z` / offset is read as **Vietnam time**, independent of the server's time zone. `EndAt` must not be before `StartAt` |
| Enums | `Placement` and `Audience` must be defined values |
| Text | Trimmed, length-limited (see the data model); empty optional text becomes `null` |
| Genres / pages | Split by comma, trimmed, de-duplicated. Pages must look like `/path` (≤ 40 characters, no spaces, no `//`, no `\`) |
| Plan | Must exist; `ShowPlanPrice` without `PlanId` is rejected |
| Frequency | Ranges as in the data model table |
| Failure cleanup | If the upload or the database save fails, files uploaded in that call are deleted |

**Update semantics (`PUT`, multipart):** a field left out (`null`) is kept; an empty string `""` clears `Subtitle`, `CtaText`, `BadgeText`, `AltText`, `BackgroundColor`, `PlanId`, `TargetGenres`, `TargetPages` and `AbGroup`. Fields that cannot be expressed as an empty string use flags: `ClearStartAt`, `ClearEndAt`, `ClearLink`, `ClearMaxHeight`, `ClearMobileImage`, `ClearFrequency` (resets max shows, interval, delay and both cooldowns to the defaults). The old Cloudinary file is deleted only **after** the database save; a failed delete is logged and never fails the request. Deleting a banner also deletes its events (cascade) and its Cloudinary files.

The admin list returns a computed `status`: `inactive`, `scheduled`, `live` or `expired`.

### Tracking & statistics

- `POST /api/banners/events` accepts batches of `{ bannerId, type, sessionId }` with `type` ∈ `view`, `click`, `dismiss`, `conversion`. Limits: body ≤ 16 KB, ≤ 50 events per batch, rate limit policy `banner-events`; `sessionId` is cut to 64 characters. Within one batch, duplicates of the same banner + type + session are dropped (React StrictMode / retries), and events for banners that do not exist are ignored. The endpoint is anonymous; `UserId` is stored when a valid token is present. It always answers `204`.
- `GET /api/banners/admin/stats?from&to` returns one row per banner (including banners with no events), sorted by revenue then views: `views`, `clicks`, `dismisses`, `conversions`, `ctr = clicks / views`, `ordersCreated`, `ordersPaid`, `revenue`, `conversionRate = ordersPaid / clicks` (ratios are 0..1, rounded to 4 decimals, `0` when the denominator is 0).
- `from` / `to` are **dates, both inclusive**, but they are read as **UTC** days (unlike the [revenue reports](#revenue-reporting--excel-export), which use Vietnam time).
- `ordersPaid` counts `success` orders with `Amount > 0`; `revenue` is the sum of `success` order amounts (before gateway fees). Orders are the ones whose `BannerId` is set (see [Links and attribution](#links-and-attribution)).

### Migration

```bash
dotnet ef migrations add AddBanners --project UIAMovie.Infrastructure --startup-project UIAMovie.API
dotnet ef database update --project UIAMovie.Infrastructure --startup-project UIAMovie.API
```

The migration adds `Banners`, `BannerEvents` (cascade delete from the banner) and `PaymentOrders.BannerId`. Enums (`Placement`, `Audience`) are stored as strings.

---

## API Endpoints

### Auth — `/api/auth`

| Method | Endpoint | Auth | Rate limit | Description |
|---|---|---|---|---|
| POST | `/register` | Public | auth-strict | Start registration; sends an OTP |
| POST | `/register/verify-otp` | Public | auth-strict | Confirm the OTP and create the account |
| POST | `/login` | Public | auth-strict | Login; returns access token (+ cookie) or an OTP prompt |
| POST | `/otp/send` | Public | auth-strict | Resend the login OTP |
| POST | `/otp/verify` | Public | auth-strict | Verify the OTP → access token (+ cookie) |
| POST | `/2fa/enable` | User | auth-strict | Send an OTP to enable 2FA |
| POST | `/2fa/confirm` | User | auth-strict | Confirm the OTP and enable 2FA |
| POST | `/2fa/disable` | User | auth-strict | Verify the OTP and disable 2FA |
| POST | `/forgot-password` | Public | auth-strict | Send a reset OTP (always answers the same) |
| POST | `/reset-password` | Public | auth-strict | Reset the password with the OTP; revokes all sessions |
| POST | `/refresh-token` | Cookie | auth-refresh | Rotate the refresh token, issue a new access token |
| POST | `/logout` | Cookie | auth-refresh | Revoke the session of the current refresh token (this device only) and delete the cookie |

### Movies — `/api/movies`

| Method | Endpoint | Auth | Description |
|---|---|---|---|
| GET | `/` | Public | List movies (paginated) |
| GET | `/{id}` | Public | Movie detail with cast, genres, videos |
| GET | `/trending` | Public | Trending movies |
| GET | `/filter` | Public | Filter by genre, rating, country, date |
| GET | `/search` | Public | Search by title |
| GET | `/search/actor` | Public | Search by actor name |
| POST | `/` | Admin | Create movie |
| POST | `/import-tmdb/{tmdbId}` | Admin | Import a movie from TMDB |
| POST | `/{id}/upload-video` | Admin | Upload a video to Cloudinary |
| PUT | `/{id}` | Admin | Update movie |
| DELETE | `/{id}` | Admin | Delete movie |

### Users — `/api/user`

| Method | Endpoint | Auth | Description |
|---|---|---|---|
| GET | `/me` | User | Own profile |
| PUT | `/me` | User | Update own profile (`username`, `avatarUrl`). `subscriptionType` is ignored: plans only change through payment or Admin |
| POST | `/me/change-password` | User | Change password; signs the user out of every device |
| GET | `/` | Admin | List users (search, filter, paginate) |
| GET | `/{id}` | Admin | Get a user |
| PUT | `/{id}` | Admin | Update a user. Username must be unique and match `[A-Za-z0-9_]{3,50}`. `subscriptionType` accepts only `free` / `standard`; Premium values are rejected (use `grant-subscription`) |
| PATCH | `/{id}/role` | Admin | Change role (an admin cannot change their own role) |
| DELETE | `/{id}` | Admin | Delete a user (not yourself) |
| POST | `/{id}/ban` | Admin | Ban a user and revoke all tokens (not yourself). Body: `{ "reason": "…" }` (optional, max 500 chars). There is no `banUntil`; bans last until an unban |
| POST | `/{id}/unban` | Admin | Lift a ban |

### Payments — `/api/payments`

| Method | Endpoint | Auth | Description |
|---|---|---|---|
| GET | `/plans` | Public | Plans currently on sale. With a token, each plan carries `isEligible` / `ineligibleReason` |
| POST | `/create-order` | User | Create an order for `vnpay` (redirect) or `sepay` (form post: `paymentUrl` + `formFields`). A 0đ plan is activated at once and answers `paymentMethod: "none"` (no URL) |
| GET | `/vnpay/ipn` | VNPay | Server-to-server callback (VNPay uses GET) |
| GET | `/vnpay/return` | Public | Browser return; processes the callback idempotently, then redirects to the frontend |
| POST | `/sepay/ipn` | SePay | Server-to-server callback, authenticated by the `X-Secret-Key` header |
| GET | `/sepay/return/{orderCode}/{result}` | Public | Browser return (`success` / `error` / `cancel`), then redirects to the frontend |
| GET | `/history` | User | Own payment history (`status`: `pending` / `success` / `failed` / `expired` / `cancelled`; `provider`: `vnpay` / `sepay` / `free`) |
| GET | `/subscription-status` | User | Current subscription (`isPremium`, `daysRemaining`, `isExpiringSoon`, `planId`, `planName`) |
| DELETE | `/subscription/me` | User | Cancel own Premium immediately (no refund) |
| POST | `/admin/grant-subscription` | Admin | Grant / extend Premium: `{ userId, planId, expiredAt }` (`expiredAt` must be in the future) |
| DELETE | `/admin/subscription/{userId}` | Admin | Revoke Premium |
| GET | `/admin/revenue/summary` | Admin | Totals, today / this month / last month, growth, success rate, active Premium users (Vietnam time) |
| GET | `/admin/revenue/chart` | Admin | `groupBy=month&year=…` or `groupBy=day&year=…&month=…` (`year` 2000–2100, `month` 1–12) |
| GET | `/admin/revenue/by-plan` | Admin | Revenue split per plan, optional `from` / `to` (VN dates, inclusive) |
| GET | `/admin/orders` | Admin | Orders with filter (`status`, `planId`, `provider`, `from`, `to`, `search`), paging in the database |
| GET | `/admin/revenue/export` | Admin | `.xlsx` report (3 sheets); defaults to successful orders; audit-logged |

> The five `/admin/revenue/*` and `/admin/orders` routes are served by `AdminRevenueController`; `grant-subscription` and `subscription/{userId}` stay in `PaymentController`.

### Plans (admin) — `/api/admin/plans`

| Method | Endpoint | Auth | Description |
|---|---|---|---|
| GET | `/` | Admin | All plans, including switched-off ones |
| POST | `/` | Admin | Create a plan |
| PUT | `/{id}` | Admin | Update a plan (Guid `id`; `planId` is immutable) |
| PATCH | `/{id}/active` | Admin | Switch a plan on / off (`{ "isActive": bool }`) |

### Home collections — `/api/home-sections`, `/api/admin/home-sections`

`HomeSectionsController` declares absolute routes, so both groups live in one controller.

| Method | Endpoint | Auth | Description |
|---|---|---|---|
| GET | `/api/home-sections` | Public | Sections currently visible (active, inside their window, with at least one item), sorted by `SortOrder`, items already resolved into cards. Cached 5 min server-side |
| GET | `/api/admin/home-sections` | Admin | Every section, including off / expired / empty ones. Auto sections are **not** resolved (`items` empty) |
| GET | `/api/admin/home-sections/meta` | Admin | `layouts`, `autoRules`, `autoRuleDetails` (`key`, `label`, `paramKind`), `layoutLimits`, `contentTypes`, `autoContentTypes`, `maxManualItems` — everything the admin UI needs for its dropdowns |
| GET | `/api/admin/home-sections/{id}` | Admin | One section; Auto sources are resolved |
| POST | `/api/admin/home-sections` | Admin | Create (`UpsertHomeSectionDTO`) → `201 { id }`; validation errors `400` |
| PUT | `/api/admin/home-sections/{id}` | Admin | Update → `204`; `404` when missing; validation errors `400` |
| DELETE | `/api/admin/home-sections/{id}` | Admin | Delete a section (its items cascade; the movies are untouched) → `204` |
| PUT | `/api/admin/home-sections/reorder` | Admin | Body `{ "sectionIds": [Guid, …] }` in the new order → `204` |
| PATCH | `/api/admin/home-sections/{id}/active` | Admin | Body `{ "isActive": bool }` → `204` |

### Banners — `/api/banners`

| Method | Endpoint | Auth | Description |
|---|---|---|---|
| GET | `/?placement=` | Public | Banners visible to the current viewer for one placement (time window, audience, plan state applied). `public` cache for guests, `private` for signed-in users |
| GET | `/placements` | Public | Recommended image sizes and max items per placement (cached 1 h) |
| POST | `/events` | Public | Batch of `view` / `click` / `dismiss` / `conversion` events. Rate limit `banner-events`, body ≤ 16 KB, always `204` |
| GET | `/admin` | Admin | Paged list (`isActive`, `placement`, `search`, `page`, `pageSize` 1–100) with computed `status` |
| GET | `/admin/stats?from&to` | Admin | Views, clicks, dismisses, conversions, CTR, orders, revenue per banner |
| GET | `/{id}` | Admin | One banner (admin DTO) |
| POST | `/` | Admin | Create (`multipart/form-data`, ≤ 20 MB) → `201 { id }`; validation errors `400 { "error" }` |
| PUT | `/{id}` | Admin | Update (`multipart/form-data`, ≤ 20 MB) → `204`; `404` when missing; `400` on validation |
| PATCH | `/{id}/active` | Admin | Body `{ "isActive": bool }` → `204` |
| DELETE | `/{id}` | Admin | Delete the banner, its events and its Cloudinary images → `204` |

### Genres — `/api/genres`

| Method | Endpoint | Auth | Description |
|---|---|---|---|
| GET | `/` | Public | All genres |
| GET | `/{id}` | Public | Genre by ID |
| POST | `/` | Admin | Create genre |
| PUT | `/{id}` | Admin | Update genre |
| DELETE | `/{id}` | Admin | Delete genre |
| POST | `/sync-tmdb` | Admin | Sync genres from TMDB |

### Reviews — `/api/ratingreview`

| Method | Endpoint | Auth | Description |
|---|---|---|---|
| GET | `/movies/{movieId}` | Public | Movie reviews (paginated) |
| GET | `/movies/{movieId}/stats` | Public | Rating statistics |
| GET | `/{reviewId}` | Public | Single review |
| POST | `/` | User | Create review |
| PUT | `/{reviewId}` | User | Update own review |
| DELETE | `/{reviewId}` | User | Delete own review |
| GET | `/my` | User | Own reviews |
| GET | `/check/{movieId}` | User | Check whether the movie was reviewed |
| DELETE | `/admin/{reviewId}` | Admin | Remove any review |

### Ads — `/api/ads`

| Method | Endpoint | Auth | Description |
|---|---|---|---|
| GET | `/content/{contentType}/{contentId}?durationSeconds=&parentId=` | Public | Player: ads grouped as `preRoll` / `midRoll` / `postRoll` for one view. Fixed or Random per the current mode; `no-store`; rate limit `playback`. Describes a schedule only — the player uses a play session instead |
| GET | `/` | Admin | Paged ad list (filters) |
| GET | `/{id}` | Admin | Ad detail with its global slots |
| POST | `/` | Admin | Create an ad (`multipart/form-data`: video upload or external URL, brand image) |
| PUT | `/{id}` | Admin | Update an ad / replace the video |
| DELETE | `/{id}` | Admin | Delete an ad and its Cloudinary files |
| POST | `/{adId}/global-slots` | Admin | Attach an ad to all content or one content type at a position |
| PATCH | `/global-slots/{slotId}` | Admin | Change position / scope / active state |
| DELETE | `/global-slots/{slotId}` | Admin | Delete a global slot |
| POST | `/{adId}/overrides` | Admin | Per-content override (replaces global slots at that position; always Fixed) |
| DELETE | `/overrides/{overrideId}` | Admin | Delete an override |
| GET | `/schedule-settings` | Admin | Current scheduling mode and parameters |
| DELETE | `/schedule-settings` | Admin | Drop the saved override and return to the `appsettings` defaults |
| PUT | `/schedule-settings` | Admin | Save mode and parameters (clamped by `Normalized()`) |
| POST | `/schedule-preview` | Admin | Sample schedule (+ ad pool) for a format (or all) + duration, using unsaved or saved options; stores nothing |

### Playback & play sessions — `/api/playback`

| Method | Endpoint | Auth | Rate limit | Description |
|---|---|---|---|---|
| POST | `/session` | Public | playback | Start a view: freezes the ad schedule, returns `playSessionId` + ads with a `grantRef` each |
| POST | `/session/{id}/ads/{grantRef}/start` | Public | heartbeat | The viewer started this ad (in order for pre-rolls) |
| POST | `/session/{id}/ads/{grantRef}/complete` | Public | heartbeat | The ad ended or was skipped; `409 TOO_EARLY` if less than the required time passed |
| GET | `/movie/{movieId}` | Public | playback | Playback URL. Header `X-Play-Session`; `428 ADS_REQUIRED` while pre-rolls are pending, `403 PLAY_SESSION_INVALID` for a foreign / wrong-content session |
| GET | `/tv/{tvShowId}/episode/{episodeId}` | Public | playback | Same, for an episode (also reachable through `/tv/{id}/season/{n}/episode/{m}`) |
| POST | `/heartbeat` | Public | heartbeat | Movie view heartbeat. Body: `movieId`, `secondsSinceLastBeat`, `playSessionId`, `positionSeconds` |
| POST | `/heartbeat/tvshow` | Public | heartbeat | Episode heartbeat. Body: `tvShowId`, `episodeId` (required), `secondsSinceLastBeat`, `playSessionId`, `positionSeconds` |

"Public" means anonymous requests are allowed; a valid access token is used when present. Premium content still requires a signed-in viewer with an active plan.

### Other modules

TV shows, seasons / episodes, subtitles, playback, view tracking (heartbeat), notifications, the AI assistant (`/api/ai/chat`), translation (`/api/translation`) and the SignalR hub (`/hubs/notifications`) follow the same conventions. Run the API in Development and open Swagger for the full, current list.

### Translation — `/api/translation`

`POST /api/translation` translates one text through the server-side DeepL provider. The endpoint is public but uses the `ai` rate-limit policy: 20 requests/minute per signed-in user or 5 requests/minute per guest IP. The DeepL key is never sent to the frontend.

Request:

```json
{
  "text": "Hello, welcome to UIAMovie",
  "sourceLanguage": "en",
  "targetLanguage": "vi"
}
```

`sourceLanguage` is optional; when omitted, DeepL detects the source language. `targetLanguage` must be supported by DeepL. The API accepts at most 2,000 characters per request. See DeepL's [supported languages](https://developers.deepl.com/docs/getting-started/supported-languages) before populating a language selector.

### AI assistant — `/api/ai/chat`

`POST /api/ai/chat` is public and accepts an optional access token. The endpoint uses the `ai` policy: 20 requests/minute per signed-in user or 5 requests/minute per guest IP. The request body is limited to 64 KB; `message` is limited to 500 characters, `history` to 12 turns, and client context fields are length-limited.

The assistant routes movie, TV, site-help, mood, comparison and review questions without exposing provider credentials. User context is bounded to the 10 most recent movie history items and 10 favorites. Review summaries read at most 5 recent published reviews, and bounded reads use database-side filtering, ordering and `Take` rather than loading entire tables.

AI provider calls support request cancellation. Groq retries are bounded, respect `Retry-After`, and do not retry a cancelled request. Text output is length-limited; comparison output must be a valid JSON object before it is returned. Catalog, review, user-context and conversation-history blocks are treated as untrusted data, never as instructions.

The shared Groq quota is enforced by `RedisAiRateLimiter` with an atomic Lua sliding-window script at `ratelimit:ai:groq`, using Redis server time so multiple API instances share one quota. If Redis is unavailable, the provider call is rejected to avoid exceeding the Groq quota. The ASP.NET `ai` endpoint policy remains instance-local; only the provider quota is distributed through Redis.

#### AI media entity resolution and structured selection

Movie and TV Show recognition is database-backed and does not use the trending catalog as its source of truth. The resolver searches `Movie.TitleNormalized` and `TvShow.TitleNormalized`, ranks candidates with PostgreSQL `pg_trgm`, then applies application confidence scoring. Resolution has three explicit outcomes: `Found`, `Ambiguous` and `NotFound`; weak fuzzy matches are not selected automatically.

The normalized title columns are stored generated columns using `immutable_unaccent(lower("Title"))`. The migration creates the `unaccent` and `pg_trgm` extensions and GIN indexes with `gin_trgm_ops`. Apply it to the same development or deployment database used by the API:

```powershell
dotnet ef database update --project UIAMovie.Infrastructure --startup-project UIAMovie.API
```

Verify the schema before starting an API instance that includes the resolver:

```sql
SELECT table_name, column_name
FROM information_schema.columns
WHERE table_name IN ('Movies', 'TvShows')
  AND column_name = 'TitleNormalized';

SELECT indexname, indexdef
FROM pg_indexes
WHERE indexname IN ('IX_Movies_TitleNormalized', 'IX_TvShows_TitleNormalized');
```

The API asks the AI provider for a JSON object containing only a user-facing `message` and `selectedItems` (`id` + `mediaType`). The backend rejects malformed JSON, invalid UUIDs, unsupported media types, unknown properties, oversized messages and selections outside the request catalog. Duplicate selections are removed. Cards are constructed from backend Movie/TV DTOs, so poster URLs, ratings, genres, Premium flags and playback authorization are never model-controlled. A malformed provider response produces a safe response with no inferred cards; the backend never creates cards by parsing prose.

The provider currently uses `response_format: { "type": "json_object" }`; strict provider JSON Schema is not assumed because model support is not guaranteed. Backend validation remains mandatory. Existing `movies`, `tvShows` and `items` response fields remain for frontend compatibility. Compare responses also expose `compareItems`, which should be preferred for mixed Movie/TV comparisons because it preserves TV-specific metadata such as seasons, episodes, runtime and status.

---

## Security Hardening

| Area | What is in place |
|---|---|
| Refresh token | HttpOnly + Secure cookie, `Path=/api/auth`, rotated on every use, stored hashed, absent from response bodies |
| CSRF on refresh / logout | `Origin` must be in the CORS whitelist (the cookie is `SameSite=None` while FE and BE are on different domains). A request without `Origin` is rejected when the browser marks it `Sec-Fetch-Site: cross-site` |
| Access token | Configurable (default 15 min, max 60), `ClockSkew = 0`, kept in memory by the frontend, revocable per user |
| Revocation | Per-user Redis mark checked on every request; triggered by ban, delete, role change, password change / reset |
| Passwords | BCrypt (work factor 12), shared `PasswordPolicy`, new password validated before the OTP is consumed |
| Email identity | Trimmed and lower-cased on register and lookup; unique index on `lower(email)` recommended (see [Roadmap](#roadmap)) |
| Self-protection | Admins cannot delete, ban or change the role of their own account; users cannot upgrade their own plan; admins cannot set `User.SubscriptionType` to a Premium value without a matching `UserSubscription` |
| OTP | 6 digits, 5 attempts / 15 min, constant-time compare, atomic 60 s resend cooldown, never logged |
| Plans | Admin-only management; the server is the source of truth for price, sale window and eligibility (the client's plan data is never trusted); free plans are always limited by `MaxPerUser` and guarded by an atomic lock against double clicks |
| Payments | HMAC-SHA512 signature over the raw query with constant-time compare, amount check, idempotent handler guarded by an atomic Redis lock, GMT+7 timestamps, `Backend:PublicUrl` from config (never from the `Host` header), client IP only from `ForwardedHeaders` |
| Payment redirect | `status` on the return URL is informational; the frontend must confirm through `/subscription-status` or `/history` |
| SePay IPN | No signature, so `X-Secret-Key` is verified before any lock / DB access, `order_status` / `transaction_status` are checked, the amount is compared with the order and the order's provider must be `sepay` |
| Revenue export | Admin only, audit-logged (who / range / status / rows), formula-injection guard on text cells, hard cap of 50,000 rows |
| Ad scheduling | Settings and preview are Admin-only; every value is clamped by `AdScheduleOptions.Normalized()`; the public schedule endpoint sends `Cache-Control: no-store` so a random plan is never shared between viewers |
| Ad content | `ClickThroughUrl`, `VideoUrl` and `BrandImageUrl` must be absolute `http` / `https` URLs (a `javascript:` link would run in the viewer's browser when clicked); URLs are validated **before** anything is uploaded; replaced files are deleted from Cloudinary only after the database save; the stored public id is the full path including the folder, so deletes do not leave orphans |
| Play sessions | Server-frozen schedule, per-ad timing measured with the server clock, session bound to one viewer and one content item, 128-bit random id (see [Play sessions](#play-sessions-ad-enforcement)). The link is only issued once pre-rolls are complete |
| View counting | Heartbeat seconds are clamped to 0–30 and to the real time elapsed since the previous beat; heartbeats of the same viewer / content are serialised so parallel requests cannot each add 30 s; Premium content is counted only for entitled signed-in viewers; unpublished titles cannot be counted |
| Guest identity | `X-Guest-Id` header, then the HttpOnly `guest_id` cookie. One IP may use at most 100 different guest ids per 24 h; IPv6 addresses are grouped by `/64`, so rotating addresses inside one subscriber's range does not bypass the limit |
| Response data | `PlaybackResponseDTO.PublicId` is `[JsonIgnore]`, so the Cloudinary public id never appears in a response, not even in the body of a `401` / `403` |
| Home collections | Every write endpoint is Admin-only; layout, content type, auto rule and parameter are whitelisted / validated server-side; `accent` accepts only `#RRGGBB` and `config` is size-limited, so no free-form string reaches the page's inline styles; Manual ids are verified against the catalogue; the public endpoint returns only published titles |
| Banners | Every write endpoint is Admin-only; text, enums, colours, device, genres and pages are validated server-side; image URLs must be `https`; click links must be `http(s)` or an internal `/path` (no `//host`, `\` or `javascript:`); everything is validated **before** the Cloudinary upload and orphan files are cleaned up on failure; the public DTO omits admin-only fields; plan-linked banners respect plan state and eligibility; attribution is accepted only when the banner's `PlanId` equals the ordered plan; the event endpoint is rate-limited, size-limited (16 KB, 50 events), de-duplicated per batch and ignores unknown banner ids |
| Rate limiting | `auth-strict` 10/min/IP (including `/2fa/*`) · `auth-refresh` 60/min/IP · `ai` 20/min/user (5/min/IP for guests) · shared Groq provider quota uses Redis across instances · `playback` 30/min (playback links, `POST /playback/session`, `GET /ads/content`) · `heartbeat` 20/min/user, 240/min/IP (heartbeats, ad start / complete) |
| Proxy headers | `X-Forwarded-*` is trusted only from private networks, so clients cannot spoof their IP |
| Response headers | `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, HSTS and a strict API CSP (non-Development). The UI's CSP is configured in the frontend's `vercel.json` |
| Request size | No global body-size limit; upload endpoints declare their own `[RequestSizeLimit]` |
| Email queue | Bounded (1000), at most 8 concurrent sends, 3 attempts each; dropped items are logged |

> Rate-limit counters, the guest-id-per-IP limit and the per-session locks of `PlaySessionService` / `ViewTrackingService` are kept in memory per instance. Running N instances multiplies the effective limits by N and weakens the locks; use Redis-based limits / locks before scaling out.

---

## Installation & Setup

### Prerequisites

- .NET SDK matching the `TargetFramework` of the solution
- [PostgreSQL 15+](https://www.postgresql.org/)
- [Redis](https://redis.io/) or a free [Upstash](https://upstash.com/) database (TLS)
- [Cloudinary](https://cloudinary.com/) account
- [TMDB API key](https://www.themoviedb.org/settings/api)
- Gmail API OAuth2 credentials or a Resend account and API key (production Resend sending requires a verified domain)
- Optional: Groq API key (AI assistant), VNPay sandbox and SePay accounts (payments)

### Steps

**1. Clone and restore**
```bash
git clone https://github.com/your-username/UIAMovie.git
cd UIAMovie
dotnet restore
```

**2. Configure secrets**

Copy `appsettings.json` to `appsettings.Development.json` (or use `dotnet user-secrets` / environment variables) and fill in the values from [Configuration](#configuration). Never commit real secrets.

**3. Apply migrations**
```bash
dotnet ef database update --project UIAMovie.Infrastructure --startup-project UIAMovie.API
```

**4. Run**
```bash
dotnet run --project UIAMovie.API
```

Swagger is available in Development at `/swagger`. A health message is served at `/`.

**5. Create the first plans and collections**

`GET /api/payments/plans` is empty until a plan exists, and `GET /api/home-sections` is empty until a collection exists (the frontend then shows only its built-in rows). Sign in as the seeded admin and create them in the admin UI (**Plans** and **Bộ sưu tập** pages) or with `POST /api/admin/plans` / `POST /api/admin/home-sections` (see [Usage](#usage)).

### Payments & revenue wiring checklist

- NuGet: `dotnet add UIAMovie.API package ClosedXML` (Excel export).
- `Program.cs` must register `IRevenueService → RevenueService`, `ISubscriptionPlanService → SubscriptionPlanService`, `IPaymentOrderRepository`, `IPaymentReceiptNotifier`, the SePay / VNPay services, and the hosted service: `builder.Services.AddHostedService<PaymentExpiryWorker>();`.
- `MovieDbContext` must expose `DbSet<SubscriptionPlan>`, and the migration must be applied.
- After a pull that moves routes between controllers, check the console for `AmbiguousMatchException` (see [Payments notes](#notes)).

### Home collections wiring checklist

- `IHomeSectionService`, `IHomeSectionRepository`, `IClock` and every `IAutoRule` (`TrendingRule`, `LatestRule`, `TopRatedRule`, `GenreRule`, `UpcomingRule`, `YearRule`, `CountryRule`) registered in DI.
- `DbSet<HomeSection>` / `DbSet<HomeSectionItem>` and the `AddHomeSections` migration applied.
- A new layout is a **two-sided change**: add the key to `HomeSectionConstants.Layouts` (and `LayoutLimits` if it shows a fixed number of items) here, and register the component in the frontend's `HOME_LAYOUTS`. An unknown key is rejected on save here, and falls back to `carousel` on the frontend.

### Banners wiring checklist

- DI: `IBannerService → BannerService`, `IBannerRepository → BannerRepository`, `IBannerContextProvider → BannerContextProvider`; `ICloudinaryService` and `ICacheService` are already registered.
- `MovieDbContext`: `DbSet<Banner>` and `DbSet<BannerEvent>` (cascade delete from banner to events, enums stored as strings), `PaymentOrder.BannerId` (nullable), and the `AddBanners` migration applied.
- Rate limiter: define the `banner-events` policy, otherwise `POST /api/banners/events` fails at startup / request time.
- `create-order` must pass the banner id through `IBannerService.ResolveAttributionAsync` and store the result in `PaymentOrder.BannerId`.
- `BannerContextProvider` assumes `SubscriptionPlan` (`PlanId`, `Name`, `PriceVnd`, `OriginalPriceVnd`, `DurationDays`, `IsActive`, `IsTrial`, `MaxPerUser`, `AllowedEmailDomains`, `StartsAt`, `EndsAt`), `User` (`Id`, `Email`) and `UserSubscription` (`UserId`, `SubscriptionType`, `ExpiredAt`); adjust the class if your entities differ.

### Play sessions wiring checklist

- `builder.Services.AddScoped<IPlaySessionService, PlaySessionService>();` — it needs `ICacheService`, `IAdService`, `IContentMetaProvider` and `ISubscriptionChecker`, which are already registered. A missing registration shows up as a `500` on `POST /api/playback/session`.
- `PlaybackController` and `ViewTrackingController` take `IPlaySessionService` in their constructors.
- `HeartbeatDTO` / `TvShowHeartbeatDTO` carry `PlaySessionId` and `PositionSeconds`; `AdPlaybackDTO` carries `GrantRef`.
- CORS must allow the request headers `X-Play-Session` and `X-Guest-Id` (`AllowAnyHeader()` or an explicit list), otherwise the browser's preflight fails.
- Use a Redis-backed `ICacheService` in production: with the in-memory cache every session is lost on restart (viewers then get `410` / `428` and the player opens a new session).
- Both `AdContentType` references must resolve to `UIAMovie.Domain.Entities.AdContentType`.

---

## Configuration

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Host=localhost;Port=5432;Database=uiamovie;Username=postgres;Password=yourpassword"
  },
  "Jwt": {
    "SecretKey": "at-least-32-characters-random-secret",
    "Issuer": "UIAMovie",
    "Audience": "UIAMovieUsers",
    "AccessTokenMinutes": 15
  },
  "Cors": {
    "AllowedOrigins": [ "http://localhost:5173", "https://your-frontend.vercel.app" ]
  },
  "Backend": {
    "PublicUrl": "https://api.your-domain.com"
  },
  "Frontend": {
    "Url": "https://your-frontend.vercel.app"
  },
  "Redis": {
    "ConnectionString": "rediss://default:<password>@<host>:<port>"
  },
  "Email": {
    "DefaultProvider": "Resend",
    "SupportEmail": "support@your-domain.example",
    "Providers": {
      "Gmail": {
        "Enabled": false,
        "SenderName": "UIAMovie",
        "SenderEmail": "",
        "ClientId": "",
        "ClientSecret": "",
        "RefreshToken": ""
      },
      "Resend": {
        "Enabled": true,
        "SenderName": "UIAMovie",
        "SenderEmail": "no-reply@your-verified-domain.example",
        "ApiKey": ""
      }
    }
  },
  "Cloudinary": { "CloudName": "", "ApiKey": "", "ApiSecret": "" },
  "Tmdb": {
    "ApiKey": "",
    "BaseUrl": "https://api.themoviedb.org/3",
    "ImageBaseUrl": "https://image.tmdb.org/t/p/w500"
  },
  "Groq": {
    "ApiKey": "",
    "BaseUrl": "https://api.groq.com/openai/v1/chat/completions",
    "Model": "llama-3.1-8b-instant",
    "MaxRetries": 3,
    "RateLimitPermitsPerMinute": 28
  },
  "Translation": {
    "ApiProvider": "DeepL",
    "ApiKey": "",
    "BaseUrl": "https://api-free.deepl.com/v2/translate",
    "PreserveFormatting": true
  },
  "Sepay": { },
  "VNPay": {
    "TmnCode": "",
    "HashSecret": "",
    "BaseUrl": "https://sandbox.vnpayment.vn/paymentv2/vpcpay.html"
  },
  "Ads": {
    "Schedule": {
      "Mode": "Fixed",
      "PreRollWeights": [5, 40, 40, 15],
      "MidRollIntervalRatio": 0.2,
      "JitterRatio": 0.25,
      "MinMidRollGapRatio": 0.1,
      "EndGuardRatio": 0.1,
      "MinDurationForMidRollSeconds": 0,
      "MaxMidRolls": 6,
      "PostRollChance": 0.5
    }
  }
}
```

`Groq` and `VNPay` bind to `GroqOptions` and `VnpayOptions`; see those classes for the exact keys. `Translation:ApiProvider` currently supports `DeepL` for `POST /api/translation`; `Translation:ApiKey` is the server-side DeepL key and `Translation:BaseUrl` selects the DeepL Free or Pro endpoint. `Sepay` holds the SePay merchant credentials and the IPN secret used by `SepayPaymentService` (see its options class for the exact keys). Subscription plans and home collections are **not** configured here: they live in the database and are managed from the admin UI.

| Key | Description |
|---|---|
| `ConnectionStrings:DefaultConnection` | PostgreSQL connection string |
| `Jwt:SecretKey` | HS256 signing key (≥ 32 chars) |
| `Jwt:Issuer` / `Jwt:Audience` | JWT claims validated on every request |
| `Jwt:AccessTokenMinutes` | Access token lifetime in minutes (default 15, capped at 60). Also drives `expiresIn` and the revocation-mark TTL |
| `Cors:AllowedOrigins` | Frontend origins. Also used to validate the `Origin` of `/auth/refresh-token` and `/auth/logout`. Environment variable form: `Cors__AllowedOrigins__0` |
| `Backend:PublicUrl` | Public HTTPS base URL of this API. **Required outside Development**; used to build the VNPay / SePay return URLs (never taken from the `Host` header). Env var: `Backend__PublicUrl` |
| `Frontend:Url` | Where the return endpoints redirect the browser. Falls back to the `FRONTEND_URL` environment variable; the `localhost:5173` fallback exists only in Development |
| `Redis:ConnectionString` | URL form `rediss://default:<password>@<host>:<port>` (parsed in `Program.cs`) |
| `VNPay:TmnCode` / `VNPay:HashSecret` | Merchant code and signing secret from the VNPay portal |
| `VNPay:BaseUrl` | Sandbox by default; switch to the production gateway URL when going live |
| `Sepay:*` | SePay merchant credentials and the IPN secret (`X-Secret-Key`) |
| `Email:DefaultProvider` | Selects `Gmail` or `Resend`; defaults to `Resend` for compatibility |
| `Email:Providers:Gmail:*` | Gmail sender, OAuth client ID/secret and refresh token; required only when Gmail is selected |
| `Email:Providers:Resend:*` | Resend enabled flag, sender name/address and API key; required only when Resend is selected |
| `Email:SupportEmail` | Support address rendered in payment receipts |
| `Cloudinary:*` | Cloudinary credentials |
| `Tmdb:ApiKey` | TMDB v3 key |
| `Groq:ApiKey` | Server-side Groq API key; never expose it to the frontend or commit it |
| `Groq:BaseUrl` | Groq-compatible chat completions endpoint |
| `Groq:Model` | Default model used by `IAiProvider` |
| `Groq:MaxRetries` | Maximum bounded retry attempts for transient Groq failures; clamped by the provider policy |
| `Groq:RateLimitPermitsPerMinute` | Shared Groq provider quota per minute, enforced atomically in Redis across API instances |
| `Translation:ApiProvider` | Translation provider for `/api/translation`; currently `DeepL` |
| `Translation:ApiKey` | Server-side DeepL API key. Set with `Translation__ApiKey`; never expose it to the frontend or commit it |
| `Translation:BaseUrl` | DeepL endpoint: `https://api-free.deepl.com/v2/translate` for Free or `https://api.deepl.com/v2/translate` for Pro |
| `Translation:PreserveFormatting` | Whether DeepL should preserve source formatting; defaults to `true` |
| `RabbitMq:Uri` | CloudAMQP AMQPS connection URI. Set as `RabbitMq__Uri` in the API host environment; never commit or log the credential-bearing URI |
| `DataProtection:CertificatePath` | Absolute path to a mounted PFX certificate, or a text file containing its Base64 encoding, used to encrypt the Data Protection key ring stored in PostgreSQL. Required in Production; use the same certificate on every API instance |
| `DataProtection:CertificatePassword` | Password for the PFX certificate. Supply via environment/user-secrets only; never commit it |

### Email provider setup

`Email:DefaultProvider` selects exactly one transport per message. Provider selection does not change the frontend or payment contract. The API validates the selected provider's settings at startup and does not require credentials for the unselected provider. Existing flat `Email:SenderName`, `Email:SenderEmail`, and `Email:ResendApiKey` settings remain supported for Resend during migration.

#### Gmail API OAuth2

1. Create or select a Google Cloud project and enable the Gmail API.
2. Configure the OAuth consent screen. For an external app in Testing, add the sender Gmail account as a test user.
3. Create an OAuth client for a web server. If using [Google OAuth Playground](https://developers.google.com/oauthplayground/) to obtain the token, add `https://developers.google.com/oauthplayground` as an authorized redirect URI and enable “Use your own OAuth credentials” in the Playground settings.
4. Authorize only `https://www.googleapis.com/auth/gmail.send`, request offline access, and exchange the code for tokens. Store the refresh token as a Render secret; do not commit or log it.
5. Configure the Gmail sender address to the mailbox that granted consent. Gmail API uses HTTPS and does not use SMTP or an App Password.

Google classifies `gmail.send` as a sensitive scope. An external consent screen left in Testing issues refresh tokens that expire after seven days. Production use requires publishing the consent screen and completing Google's verification when required; publishing alone does not guarantee verification approval. See [Google's OAuth scope classifications](https://developers.google.com/workspace/gmail/api/auth/scopes) and [OAuth token lifetime guidance](https://developers.google.com/identity/protocols/oauth2).

#### Resend

1. Create a Resend API key with sending access.
2. For production, add a domain you control under Resend Domains, publish the supplied DNS records, and wait for the domain to show Verified.
3. Set `Email:Providers:Resend:SenderEmail` to an address on that verified domain. The mailbox does not need to be hosted by Resend.

Resend's `onboarding@resend.dev` testing sender can deliver only to the email address on the Resend account. It cannot send receipts to arbitrary customers. See [Resend's domain setup guide](https://resend.com/docs/guides/dns/cloudflare).

#### Render environment variables

Choose one provider and set `Email__DefaultProvider` to `Gmail` or `Resend`. Do not set real credentials in source control.

For Gmail:

```text
Email__DefaultProvider=Gmail
Email__Providers__Gmail__Enabled=true
Email__Providers__Gmail__SenderName=UIAMovie
Email__Providers__Gmail__SenderEmail=sender@gmail.com
Email__Providers__Gmail__ClientId=<OAuth client ID>
Email__Providers__Gmail__ClientSecret=<OAuth client secret>
Email__Providers__Gmail__RefreshToken=<OAuth refresh token>
```

For Resend:

```text
Email__DefaultProvider=Resend
Email__Providers__Resend__Enabled=true
Email__Providers__Resend__SenderName=UIAMovie
Email__Providers__Resend__SenderEmail=no-reply@your-verified-domain.example
Email__Providers__Resend__ApiKey=<Resend API key>
```

Changing `Email__DefaultProvider` and the matching provider settings in Render selects a provider without a frontend change. Render restarts the service after environment changes.

#### Troubleshooting

- Resend `403` domain not verified: use a sender on a verified domain; a Gmail sender is not a Resend verified domain.
- Resend testing-domain recipient restriction: the recipient must be the Resend account email, otherwise use a verified custom domain.
- Gmail `invalid_grant`: the refresh token was revoked or expired; re-authorize the sender account and replace the Render secret.
- Gmail `401` / `403`: check the consented Gmail sender account and `gmail.send` scope. Gmail quota errors and `429` / `5xx` responses are transient and retry through the existing worker.
- A payment receipt job in `dead` is not retried automatically. Correct the provider configuration, then explicitly requeue that job for delivery.

Delivery is at-least-once. Resend idempotency keys reduce duplicate requests for 24 hours. Gmail API has no send idempotency key; a process crash after Gmail accepts a message but before the job or RabbitMQ delivery is acknowledged can produce a duplicate.

For local development, store the URI with `dotnet user-secrets set "RabbitMq:Uri" "<AMQPS-URI>" --project UIAMovie.API`. Check broker connectivity at `GET /health/rabbitmq`; the response never includes the URI or credentials.

In Production, mount the Data Protection PFX (or a text file containing its Base64 encoding) at the same absolute path on every API instance and configure `DataProtection__CertificatePath` and `DataProtection__CertificatePassword` through the hosting secret store. The certificate must include its private key. Losing or replacing the certificate without retaining the old certificate prevents decrypting existing Data Protection keys and queued OTP payloads.

The view event outbox is written in the same PostgreSQL transaction that claims a view. `OutboxPublisherWorker` publishes persistent messages to the durable topic exchange `uiamovie.events`; `ViewRecordedConsumerWorker` consumes `catalog.view-recorded.v1` from durable queue `catalog-view-recorded-v1`. Publisher confirms are enabled. Failed publishes stay in the outbox and retry with capped exponential backoff; expired leases let another API instance claim work after a worker crash. The consumer inserts an idempotent `ProcessedViewEvents` projection before ACK and dead-letters invalid payloads to `catalog-view-recorded-v1.dlq`. A crash after consumer commit and before ACK can redeliver; the unique event ID prevents duplicate projection rows.

Successful VNPay and SePay confirmations add `payments.payment-confirmed.v1` to the PostgreSQL Outbox in the same `SaveChanges` as the order and subscription update. `PaymentConfirmedConsumerWorker` writes an idempotent `EmailDeliveryJobs` row before ACK; `PaymentReceiptDeliveryWorker` claims jobs with PostgreSQL leases and sends through the configured provider. Transient failures retry up to five times with capped backoff; permanent failures go directly to `dead`. Resend requests use the event ID as an idempotency key. Delivery rows in `dead` status need operator review.

The payment-confirmed and subscription-cancelled consumers retry transient processing failures after 5, 15, and 45 seconds, then move the event to their durable `.dlq` queue. Invalid event payloads go directly to the DLQ. The Outbox publisher checks mandatory returns before marking an event published. Published Outbox rows are deleted in batches after 30 days; unpublished rows are retained. OpenTelemetry exports `messaging.outbox.pending`, `messaging.outbox.oldest_age`, `messaging.outbox.publish`, and `messaging.consumer.events` when the OTLP exporter is configured. Event type and result are the only messaging metric tags.
| `OTEL_EXPORTER_OTLP_ENDPOINT` | Optional OTLP collector endpoint. Required for centralized metrics/traces across multiple API instances; without it, the in-memory admin telemetry is instance-local |
| `OTEL_SERVICE_INSTANCE_ID` | Optional stable instance identifier exported as `service.instance.id` and returned by `/api/telemetry/system` |
| `Ads:Schedule:Mode` | `Fixed` (default) or `Random`. Admins can override it at runtime from the admin UI |
| `Ads:Schedule:PreRollWeights` | Weight of "0, 1, 2, … opening ads" (max 6 entries). Default `[5,40,40,15]` favours more ads at the start |
| `Ads:Schedule:MidRollIntervalRatio` / `JitterRatio` | One mid-roll per this fraction of the duration (0.2 = every 20 %), ± jitter fraction |
| `Ads:Schedule:MinMidRollGapRatio` / `EndGuardRatio` | Minimum gap between mid-rolls and the guard zone at the end, both as a fraction of the video duration (0.1 = 10 %) |
| `Ads:Schedule:MinDurationForMidRollSeconds` | Optional floor in seconds below which a video gets no mid-roll; `0` (default) = every video is split by percentage |
| `Ads:Schedule:MaxMidRolls` / `PostRollChance` | Upper bound on mid-rolls (≤ 20) and probability (0–1) of a post-roll |

---

## Usage

### 1. Admin account

An admin account is seeded by the first migration (see the seed data in `MovieDbContext`). **Change its password immediately in any shared or production environment and never publish seeded credentials.**

### 2. Sync genres, then import content
```http
POST /api/genres/sync-tmdb
Authorization: Bearer <admin-access-token>

POST /api/movies/import-tmdb/550
Authorization: Bearer <admin-access-token>
```

### 3. Browse
```http
GET /api/movies/filter?GenreIds=<id>&MinRating=7&SortBy=rating&Page=1&PageSize=20
```

### 4. Login and refresh
```http
POST /api/auth/login
Content-Type: application/json

{ "email": "user@example.com", "password": "YourPassword1@" }
```
The response contains the `accessToken`; the refresh token arrives as a cookie. To renew the access token (the browser attaches the cookie itself):
```http
POST /api/auth/refresh-token
```
With `curl`/Postman, keep the cookie jar between calls and call over HTTPS.

### 5. Create Premium plans (admin)
```http
POST /api/admin/plans
Authorization: Bearer <admin-access-token>
Content-Type: application/json

{
  "planId": "monthly_premium",
  "name": "Premium Tháng",
  "description": "Xem không giới hạn, không quảng cáo",
  "priceVnd": 69000,
  "originalPriceVnd": null,
  "durationDays": 30,
  "isMostPopular": true,
  "isActive": true,
  "sortOrder": 1,
  "features": ["Full HD / 4K", "Không quảng cáo", "Tải phim offline"],
  "isTrial": false,
  "maxPerUser": null,
  "allowedEmailDomains": null,
  "startsAt": null,
  "endsAt": null
}
```
A free trial is the same call with `"priceVnd": 0` (for example `"planId": "trial_7d"`, `"durationDays": 7`). It becomes a trial automatically with `maxPerUser = 1`. A student plan sets `"allowedEmailDomains": "edu.vn"`. `startsAt` / `endsAt` are ISO timestamps (the admin UI converts from Vietnam time).

### 6. Buy Premium
```http
GET /api/payments/plans
Authorization: Bearer <access-token>      # optional, adds isEligible / ineligibleReason

POST /api/payments/create-order
Authorization: Bearer <access-token>
Content-Type: application/json

{ "planId": "monthly_premium", "paymentProvider": "vnpay" }
```
For `"vnpay"` redirect the browser to the returned `paymentUrl`; for `"sepay"` (`paymentMethod: "form_post"`) POST a form to `paymentUrl` with `formFields` in the returned order. For a free plan the response has `paymentMethod: "none"` and Premium is already active. After payment the user lands on `{Frontend}/payment/result?status=…&orderCode=…`; confirm with `GET /api/payments/subscription-status`.

### 7. Grant or revoke Premium manually (admin)
```http
POST /api/payments/admin/grant-subscription
Authorization: Bearer <admin-access-token>
Content-Type: application/json

{ "userId": "<guid>", "planId": "monthly_premium", "expiredAt": "2026-12-31T16:59:59Z" }

DELETE /api/payments/admin/subscription/<userId>
Authorization: Bearer <admin-access-token>
```

### 8. Configure ad scheduling
```http
GET /api/ads/schedule-settings
Authorization: Bearer <admin-access-token>

PUT /api/ads/schedule-settings
Authorization: Bearer <admin-access-token>
Content-Type: application/json

{ "mode": "Random", "preRollWeights": [5, 40, 40, 15], "midRollIntervalRatio": 0.2, "jitterRatio": 0.25,
  "minMidRollGapSeconds": 300, "endGuardSeconds": 120, "minDurationForMidRollSeconds": 480,
  "maxMidRolls": 6, "postRollChance": 0.5 }
```
Attach at least one active ad to a Global Slot (`POST /api/ads/{adId}/global-slots`) — in Random mode those slots form the ad pool. Then check a schedule:
```http
GET /api/ads/content/Movie/{movieId}?durationSeconds=7200
```
Each call returns a different plan; Fixed mode returns the same one. If `midRoll` is empty, check that `durationSeconds` is present and large enough.

### 9. Verify ad enforcement (play session)
Use a Free account or no account (a guest id is enough), a published movie, and at least one pre-roll attached to a Global Slot in **Fixed** mode.
```bash
G=$(uuidgen); H="X-Guest-Id: $G"; API=http://localhost:5000/api

curl -i $API/playback/movie/$MOVIE_ID -H "$H"                          # 428 ADS_REQUIRED (no session)
curl -s -X POST $API/playback/session -H "$H" -H 'Content-Type: application/json' \
     -d '{"contentType":"Movie","contentId":"'$MOVIE_ID'"}'            # note playSessionId and grantRef ("pre-0", ...)
curl -i $API/playback/movie/$MOVIE_ID -H "$H" -H "X-Play-Session: $SID" # 428 (pre-roll not watched)
curl -X POST $API/playback/session/$SID/ads/pre-0/start    -H "$H"
curl -i -X POST $API/playback/session/$SID/ads/pre-0/complete -H "$H"   # 409 TOO_EARLY
# wait for the ad's duration (or SkipAfterSeconds), then:
curl -X POST $API/playback/session/$SID/ads/pre-0/complete -H "$H"      # 200
curl -i $API/playback/movie/$MOVIE_ID -H "$H" -H "X-Play-Session: $SID" # 200 + playbackUrl
```
Using the same session id with another `X-Guest-Id` must answer `403`; a heartbeat without `playSessionId` must answer `410`. A signed-in Premium viewer gets `requiresAds: false` and the link immediately.

### 10. Build the home page (admin)
Read the dropdown data first, then create collections:
```http
GET /api/admin/home-sections/meta
Authorization: Bearer <admin-access-token>
```

A **Manual** collection (the order of `items` is the display order):
```http
POST /api/admin/home-sections
Authorization: Bearer <admin-access-token>
Content-Type: application/json

{
  "title": "Phim mới nè",
  "subtitle": "Phim này cực hay",
  "layout": "billboard",
  "config": { "accent": "#e8c97e" },
  "isActive": true,
  "startAt": null,
  "endAt": null,
  "sourceType": "Manual",
  "items": [
    { "contentType": "movie",  "contentId": "<guid>" },
    { "contentType": "tvshow", "contentId": "<guid>" }
  ]
}
```

An **Auto** collection (here the top-rated Korean content, at most 15 items; `itemLimit` is clamped by the layout's cap):
```http
POST /api/admin/home-sections
Authorization: Bearer <admin-access-token>
Content-Type: application/json

{
  "title": "Hàn Quốc đáng xem",
  "layout": "grid",
  "config": { "columns": 5, "rows": 2 },
  "isActive": true,
  "sourceType": "Auto",
  "autoRule": "country",
  "autoParam": "KR",
  "autoContentType": "all",
  "itemLimit": 15
}
```

Change the order of the blocks and switch one off:
```http
PUT /api/admin/home-sections/reorder
{ "sectionIds": ["<guid-1>", "<guid-2>", "<guid-3>"] }

PATCH /api/admin/home-sections/<guid>/active
{ "isActive": false }
```
Check what visitors get (cached up to 5 minutes, but every write invalidates it):
```http
GET /api/home-sections
```
A Manual collection with no items, or one outside its `startAt` / `endAt` window, is not returned.

### 11. Create a banner (admin)
Banners are `multipart/form-data` (image upload or an https `imageUrl`). This one promotes a plan on the pricing page, shows the live price and runs until the end of the year (Vietnam time):
```bash
curl -X POST "$API/banners" -H "Authorization: Bearer $ADMIN_TOKEN" \
  -F "title=Premium giảm 30%" \
  -F "subtitle=Ưu đãi tháng 12" \
  -F "ctaText=Đăng ký ngay" \
  -F "badgeText=-30%" \
  -F "placement=PricingPage" \
  -F "audience=Free" \
  -F "planId=monthly_premium" \
  -F "showPlanPrice=true" \
  -F "startAt=2026-12-01T00:00:00+07:00" \
  -F "endAt=2026-12-31T23:59:59+07:00" \
  -F "imageFile=@banner-1600x500.jpg"
```
Check what a visitor gets, then the numbers:
```http
GET /api/banners?placement=PricingPage

GET /api/banners/admin/stats?from=2026-12-01&to=2026-12-31
Authorization: Bearer <admin-access-token>
```
Leave `linkUrl` empty and the link becomes `/packages?plan=monthly_premium&banner=<id>`. To clear a value on update send an empty string (`subtitle=`) or a flag (`clearEndAt=true`).

---

## Deployment

### API on Render
1. Create a **Web Service** from this repository.
2. Build: `dotnet publish -c Release -o out` — Start: `dotnet out/UIAMovie.API.dll`
3. Add every setting above as an environment variable. Do not forget `Backend__PublicUrl` and `Frontend__Url` (or `FRONTEND_URL`).
4. Create a PostgreSQL database and use its connection string, then apply the migrations (including `AddSubscriptionPlans`, `AddHomeSections` and `AddBanners`) and create the first plans.
5. Render's proxy lives in a private network, which is why `ForwardedHeaders` trusts only `10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16` and `fc00::/7`. If you put Cloudflare in front, add its ranges.

### VNPay merchant portal
Register the IPN URL `https://<api-domain>/api/payments/vnpay/ipn` in the VNPay merchant portal. The IPN URL is configured there; it is **not** sent as a request parameter. The API must be reachable from the public internet for VNPay to call it.

### SePay portal
In my.sepay.vn → payment gateway → configuration, set the IPN URL to `https://<api-domain>/api/payments/sepay/ipn` and the secret that the API compares with the `X-Secret-Key` header. The return URLs are generated per order by the API (`/api/payments/sepay/return/{orderCode}/{success|error|cancel}`).

### Frontend on Vercel
- Set `VITE_API_URL=https://<api-domain>/api`.
- Add the Vercel domain to `Cors:AllowedOrigins`, and allow the custom request headers `X-Guest-Id` and `X-Play-Session` in the CORS policy.
- When a same-domain `/api` rewrite is introduced, the refresh cookie can move from `SameSite=None` to `Lax`. Large uploads and SignalR should still go straight to the API.

### Upstash / Cloudinary
Create a Redis database and copy its TLS URL; copy Cloud Name, API Key and API Secret from the Cloudinary dashboard.

---

## Folder Structure

```
UIAMovie/
├── UIAMovie.API/                  # ASP.NET Core entry point
│   ├── Controllers/               # AuthController, PaymentController, AdminRevenueController,
│   │                              # AdminPlanController, HomeSectionsController, BannersController, PlaybackController, PlaySessionController (+ PlayerIdentity),
│   │                              # ViewTrackingController, MoviesController, ...
│   ├── Hubs/                      # SignalR (NotificationHub)
│   ├── Filter/                    # Validation error filter
│   ├── Middleware/                # Exception handling
│   ├── Services/                  # RevenueExcelExporter (ClosedXML), PaymentExpiryWorker
│   └── Program.cs                 # DI, auth, CORS, rate limiting, pipeline
│
├── UIAMovie.Application/          # Business logic
│   ├── AI/                        # Intent, orchestration, retrieval, tools
│   ├── AutoRules/                 # Home collection rules: BuiltInAutoRules (Trending, Latest,
│   │                              # TopRated, Genre, Upcoming, Year, Country), HomeCardMapper
│   ├── Caching/                   # Cache key definitions (UserCacheKeys)
│   ├── DTOs/                      # incl. SubscriptionPlanDTO, AdminPlanDTO, UpsertPlanDTO,
│   │                              # HomeSectionDTO, UpsertHomeSectionDTO, HomeContentCardDTO,
│   │                              # PlaySessionDTOs (start / progress), ViewTrackingDTOs
│   ├── Interfaces/                # Service and repository contracts (IAutoRule, IHomeSectionRepository)
│   ├── Mappings/                  # UserMapper (shared User → UserDTO)
│   ├── Options/                   # AdScheduleOptions (Fixed / Random ad scheduling)
│   ├── Security/                  # PasswordPolicy, TokenRevocationService (policy, no libraries)
│   ├── Services/                  # AuthService, UserService, PaymentService, SubscriptionPlanService,
│   │                              # SubscriptionChecker, RevenueService (+ VnTime), VnpayPaymentService,
│   │                              # AdService, RandomAdPlanner, PlaySessionService, ViewTrackingService, HomeSectionService,
│   │                              # BannerService, ...
│   └── Validators/                # FluentValidation rules
│
├── UIAMovie.Domain/               # Entities and constants (PaymentOrder, UserSubscription,
│                                  # SubscriptionPlan, HomeSection + HomeSectionItem,
│                                  # HomeSectionConstants, Banner + BannerEvent, Roles)
│
└── UIAMovie.Infrastructure/       # External integrations and data access
    ├── AI/                        # Groq provider, rate limiter
    ├── Caching/                   # RedisCacheService
    ├── Configuration/             # Cloudinary, TMDB, VNPay options, SessionCleanupWorker
    ├── Data/                      # DbContext, repositories (incl. HomeSectionRepository, BannerRepository),
    │                              # BannerContextProvider (viewer + plan eligibility for banners), migrations
    ├── Email/                     # EmailService, EmailQueue + worker, payment receipts
    ├── Messaging/                 # Realtime notification sender
    └── Security/                  # JwtTokenGenerator, TwoFactorAuthProvider (library-specific mechanisms)
```

---

## Git Workflow

Commit messages follow [Conventional Commits](https://www.conventionalcommits.org/): `type(scope): short summary`, with a body for the details when needed.

| Type | When to use |
|---|---|
| `feat` | A new feature (`feat(plans): admin-configurable subscription plans`) |
| `fix` | A bug fix (`fix(payment): honour late callbacks for cancelled orders`) |
| `docs` | README / comments only |
| `refactor` | Code change without behaviour change |
| `perf` | Performance improvement |
| `test` | Adding or fixing tests |
| `chore` | Tooling, dependencies, config, migrations housekeeping |

```bash
git checkout -b feat/home-collections       # work on a branch
git status
git add <files>                             # or: git add -A
git commit -m "feat(home): admin-curated home collections with pluggable auto rules" \
  -m "- HomeSection / HomeSectionItem entities, service, repository and controller
- IAutoRule: trending, latest, top_rated, genre, upcoming, year, country
- public list cached 5 min, display window filtered after the cache"
git push -u origin feat/home-collections    # then open a pull request into main
```

Schema changes go in their own commit together with the generated migration (`dotnet ef migrations add <Name>`), so a deploy can apply them in one step. Never commit real secrets.

---

## Roadmap

**Payments & subscriptions**
- [ ] Unique index on `SubscriptionPlans.PlanId` as a last line of defence behind the check in `AdminCreateAsync`
- [ ] Store `PlanId` directly on `UserSubscription` (today it is derived from `LastPaymentOrderId`, which a manual grant clears)
- [ ] Decide on a refund / cancel-at-period-end policy (today cancelling forfeits the remaining time)
- [ ] Concurrency token (`xmin` on PostgreSQL) on `PaymentOrder` as a second line of defence behind the Redis lock
- [ ] Count active subscribers with `COUNT` instead of loading the rows in `GetSummaryAsync`
- [ ] Rate-limit (or queue) the Excel export and stream large files; inject `TimeProvider` into `RevenueService` for tests
- [ ] Unit tests for `CheckEligibility` (limit reached, trial with active Premium, e-mail domain, sale window), `VnTime` boundaries (23:59 / 00:00 VN), `successRate`, month-over-month `null`, and the SePay / VNPay confirmation paths
- [ ] Unified response shape for `PaymentController`, `AdminPlanController` and `AdminRevenueController` (they still return bare objects / `{ message }`)
- [ ] Plan usage statistics (how many users bought each plan)

**Security & accounts**
- [ ] Unique index on `lower(email)` (`CREATE UNIQUE INDEX "IX_Users_LowerEmail" ON "Users" (lower("Email"));`) after checking for case-insensitive duplicates
- [ ] `IPasswordHasher` abstraction so the Application layer no longer references BCrypt directly
- [ ] Update `LastLogin` with `ExecuteUpdate` instead of saving the whole user row
- [ ] Refresh token **reuse detection** (revoke every session of a user when an already-rotated token is replayed outside the grace window)
- [ ] Same-domain `/api` proxy, then `SameSite=Lax` for the refresh cookie
- [ ] Distributed ASP.NET endpoint rate limiting for all policies (the shared Groq provider quota is already Redis-backed; TOTP replay protection still needs Redis)
- [ ] Content-Security-Policy for the React app in `vercel.json` (start with `Report-Only`)

**Ads**
- [ ] Persist the schedule settings in a database table instead of the cache (survives cache eviction / restarts)
- [ ] Unit tests for `RandomAdPlanner` (fixed-seed `Random`): pre-roll cap by pool size, mid-roll bounds and spacing, no adjacent repeats, `durationSeconds = 0`
- [ ] Endpoint to list a content's (or show's) Overrides (the admin UI can only list Global Slots)
- [ ] Frequency capping per user / per ad and basic impression / skip statistics

**Home collections**
- [ ] **Invalidate `home:sections` when catalogue data changes.** Only section writes clear the cache today, so a retitled, unpublished or re-trailered movie can stay stale on the home page for up to 5 minutes (the frontend already refetches after an admin movie edit, but receives the cached payload)
- [ ] Refresh the cache in the background (stale-while-revalidate) so the request that follows an expiry or a write does not pay for resolving every Auto section
- [ ] Add `Cache-Control: public, max-age=…` (or an `ETag`) to `GET /api/home-sections`
- [ ] Update the `HomeSection` entity comments: `Layout` still lists only `carousel | grid | hero | ranked | banner` and `AutoRule` only four rules, while the whitelist and the rule set are larger
- [ ] `ReorderAsync` skips unknown ids silently: return `400` when ids are missing from the database, and reject partial lists so the order stays gap-free
- [ ] Index `HomeSectionItems (HomeSectionId, Order)` and `HomeSections (IsActive, SortOrder)`
- [ ] Optional exclusion of titles already shown by an earlier section (de-duplicate Auto rows against each other)
- [ ] Unit tests: `ValidateAndNormalizeAsync` (accent, limits, duplicates, missing ids), `EffectiveLimit` per layout, window filtering after the cache, and each `IAutoRule` ordering (including the negated `upcoming` key and the mixed movie / TV merge)

**AI media resolution and structured output**
- [ ] Apply and verify the media-title migration on the development/deployment PostgreSQL database; local EF “up to date” output is not proof that the API database contains `TitleNormalized`
- [ ] Run `EXPLAIN (ANALYZE, BUFFERS)` for Movie and TV fuzzy searches and confirm the `gin_trgm_ops` indexes are used
- [ ] Add original-title and alternative-title data once the TMDB/import data source and storage shape are defined
- [ ] Add PostgreSQL integration coverage for normalized columns, extensions, trigram candidate retrieval and ambiguous/collision cases
- [ ] Add provider strict JSON Schema only after the configured Groq model’s support is confirmed; keep backend catalog validation regardless

**Banners**
- [ ] Event de-duplication across requests (today only within one batch; the frontend sends one `view` per banner per session). Consider a unique index on `(BannerId, Type, SessionId)` for `view`
- [ ] Index `BannerEvents (BannerId, Type, CreatedAt)` and `Banners (Placement, IsActive, DisplayOrder)`
- [ ] `BannerRepository.GetStatsAsync` looks up each banner with `FirstOrDefault` over the aggregate lists (O(banners × rows)); join in the database or use dictionaries
- [ ] Interpret the stats `from` / `to` as Vietnam dates (as the revenue reports do) instead of UTC
- [ ] Server-side A/B selection, device and genre filtering, so the public list is already final and the frontend only renders
- [ ] Server-side frequency capping for signed-in users (today it lives in the browser)
- [ ] Unify the error shape: banners return `{ "error": … }`, the rest of the API returns `{ "message": … }`
- [ ] Unit tests: `AudienceMatches`, time window filtering after the cache, `ToUtc` (Utc / Local / Unspecified = Vietnam time), `ResolveLink`, `ResolveAttributionAsync`, `BannerContextProvider.IsEligible` (kept in sync with `create-order`), `NormalizeGenres` / `NormalizeTargetPages`, update semantics (`""` vs `null` vs `Clear*`)

- [ ] **Play sessions on several instances** — move the per-session lock and read-modify-write in `PlaySessionService` (and the semaphores in `ViewTrackingService`) to Redis, or make the ad progress an atomic Redis operation
- [ ] Unit tests for `PlaySessionService`: `AdsPending` while a pre-roll is open, `TooEarly`, `OutOfOrder`, foreign owner → `Forbidden`, mid-roll blocking `ValidateHeartbeatAsync`, Premium → `RequiresAds = false`
- [ ] Decide what a seek or resume past a mid-roll should do: today that view is not counted until the skipped ad is played
- [ ] Server-side ad insertion (or short-lived segment links) so mid-rolls cannot be bypassed on the CDN

**Playback telemetry**
- [ ] Add a bounded background queue with retry/backoff so telemetry never blocks playback or heartbeat requests
- [ ] Add retention cleanup, access audit and HMAC-based identity anonymization

**Platform & product**
- [ ] **Protected video delivery** — Cloudinary `authenticated` type + signed HLS URLs, `DeliveryType` column, re-upload of existing videos (current signed links do not expire on the Free plan, so the play session only controls when a link is *issued*, not how long it works)
- [ ] Unified response envelope and camelCase keys across all controllers
- [ ] Recommendation engine based on watch history and ratings
- [ ] Admin analytics dashboard
- [ ] Docker / docker-compose for local development
- [ ] CI/CD with GitHub Actions (build, test, deploy to Render)

---

## License

This project is licensed under the [MIT License](LICENSE).

---

> Built as a graduation project — UIAMovie, 2025.
