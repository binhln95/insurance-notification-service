# insurance-notification-service

Sends the platform's e-mails, SMS and push notifications. Other services publish business events (a payment succeeded,
a policy was issued, a claim was approved); this service turns each into a message from a versioned template,
respects the recipient's preferences, delivers it with retries, and keeps a record of every attempt.

Domain rules: [doc/insurance-notification-service-business-domain.md](doc/insurance-notification-service-business-domain.md).
Deployment: [deploy/DEPLOYMENT.md](deploy/DEPLOYMENT.md).

```
SNS (payment, policy, claims, ...) ─► SQS inbox ─► event processor ─► Notification (PENDING) ─► delivery worker ─► SES / SNS SMS / push
                                       ▲                 │ idempotent per event                     │ retries 0s, 30s, 2m, 10m, 30m
SES feedback (Delivery/Bounce/Complaint)┘                └─ template + preferences + address         └─ SENT ─► DELIVERED | FAILED
GraphQL (via the gateway): queries, sendNotification, retry/cancel, templates, preferences, recipients
```

## Stack

.NET 8 (built with the SDK in `global.json`), Clean Architecture: `Domain` → `Application` (MediatR, FluentValidation) →
`Infrastructure` (EF Core + PostgreSQL, AWS SQS/SES/SNS) → `Api` (Hot Chocolate + Apollo Federation, JWT).

| Project | Contents |
|---|---|
| `NotificationService.Domain` | `Notification` aggregate (status machine, attempts, retry policy), `NotificationTemplate` (versioned, `{{Variable}}` rendering), preferences, recipient directory |
| `NotificationService.Application` | commands and queries, `NotificationComposer` (template → render → preferences → address), event handling, ports |
| `NotificationService.Infrastructure` | `NotificationDbContext` (schema `notification`), inbox consumer, delivery worker (`FOR UPDATE SKIP LOCKED` + lease), providers, default templates |
| `NotificationService.Api` | GraphQL schema, authorization policies, dev authentication, health checks, OpenTelemetry |

## Run it

```bash
make up            # API + Postgres + LocalStack (SNS, SQS, SES) in Docker → http://localhost:5009/graphql
make deps && make run   # or: only the dependencies in Docker, the API from source (F5 in VS Code works too)
make help          # every shortcut
```

Ports: API 5009, Postgres 15439, LocalStack 4571. With `Auth:Disabled` (the local default) no token is needed: the
`X-Tenant-Id`, `X-User-Id`, `X-Customer-Id` and `X-Permissions` headers play the caller.

Try the whole flow locally:

```bash
# 1. Tell the service where the customer is reachable (events carry ids only)
curl -s localhost:5009/graphql -H 'content-type: application/json' -d '{"query":"mutation { upsertNotificationRecipient(input: { recipientId: \"8e494130-a010-462a-b06c-1c3024eb118a\", displayName: \"Jane Tan\", email: \"jane@example.com\" }) { recipientId } }"}'
# 2. Play Claims: publish ClaimApproved to the claims topic
make publish SOURCE=claims TYPE=ClaimApproved DATA='{"claimNumber":"CLM-2027-000001","customerId":"8e494130-a010-462a-b06c-1c3024eb118a","approvedAmount":"7500.00","currency":"SGD"}'
# 3. Read the e-mail LocalStack SES received, then confirm delivery as SES would
make emails
make feedback MESSAGE=<providerMessageId from getNotifications> KIND=Delivery
```

## Events consumed

Configured in `Notifications:EventMappings` (`appsettings.json`); a mapping also names the only producer allowed to
send that event type. The AWS subscriptions (`CONSUMED_EVENTS` in the infrastructure's `notification.stack.ts`) and
`scripts/localstack/init-aws.sh` must list the same types.

| Producer (`source`) | Event | Template | Recipient |
|---|---|---|---|
| identity | `UserRegistered`, `PasswordResetRequested` | `EmailVerification`, `PasswordReset` (mandatory: ignore opt-outs) | `userId`, address from `email` in the event |
| customer | `CustomerRegistered` | `WelcomeEmail` | `customerId` |
| payment | `PaymentSucceeded`, `PaymentFailed` | `PaymentConfirmation`, `PaymentFailure` | `customerId` |
| policy | `PolicyIssued`, `PolicyExpired`, `PolicyRenewalReminder` | same names | `customerId` |
| claims | `ClaimSubmitted`, `ClaimDocumentsRequested`, `ClaimApproved`, `ClaimRejected`, `ClaimSettled` | same names; `ClaimSettled` → `ClaimPayoutConfirmation` | `customerId` |

Every field of the event's `data` becomes a template variable (PascalCase), plus `RecipientName`, `EventType` and
`OccurredAt`. A redelivered event creates nothing new. Without a known address the notification is kept as `FAILED`
(`recipient.unresolved`) with its rendered content: register the recipient, then `retryNotification`.

## GraphQL

| Operation | Policy | |
|---|---|---|
| `getNotification`, `getNotifications`, `getNotificationDeliveries` | ViewNotifications | a customer sees only its own |
| `getNotificationTemplate(s)` | ViewTemplates | platform defaults + the tenant's own |
| `getNotificationStatistics` | ManageNotifications | counts by status, channel, type; success rate |
| `getNotificationPreferences`, `updateNotificationPreference` | ManagePreferences | a customer only its own |
| `getNotificationRecipient`, `upsertNotificationRecipient` | ManageRecipients | the address directory |
| `sendNotification` | SendNotification | template-based only, idempotent on `idempotencyKey` |
| `retryNotification`, `cancelNotification`, `create/update/activate/deactivateNotificationTemplate` | ManageNotifications | |

`Customer.notifications` extends the Customer entity of the customer subgraph. Updating a platform default template
creates the tenant's own copy; template versions are immutable and only one per code/channel/language is active.

## Permissions

| Permission | Grants |
|---|---|
| `notification:read` | view notifications and templates |
| `notification:send` | `sendNotification`, view templates, manage recipients (internal services) |
| `notification:manage` | everything: templates, retry/cancel, statistics, any recipient's preferences |
| `notification:preference` | a customer's own preferences |

These codes are **not yet in Identity's permission catalog**: add them there before callers with real tokens can use
the API. A service that calls `sendNotification` and wants to read the result needs `notification:read` too.

## Tests

```bash
make test   # unit + architecture tests, and integration tests on PostgreSQL in Docker (Testcontainers)
```
