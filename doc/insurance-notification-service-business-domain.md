# Insurance Notification Service — Business & Technical Requirements

## 1. Overview

`insurance-notification-service` is responsible for managing and delivering notifications across the insurance platform.

It consumes business events from other microservices, transforms them into notification requests, renders notification templates, and delivers messages through external communication providers.

The service supports multiple communication channels:

- Email
- SMS
- Push Notification

The initial implementation should prioritize Email delivery, with SMS and Push Notification designed as extensible channels.

### 1.1 Goals

- Centralize notification delivery across the insurance platform.
- Support event-driven notification processing.
- Manage reusable notification templates.
- Support multiple delivery channels.
- Track notification delivery status.
- Handle retries and delivery failures.
- Provide an extensible notification provider architecture.
- Prevent duplicate notifications.
- Provide delivery history and operational monitoring.

### 1.2 Out of Scope

Notification Service does not own:

- Customer management.
- User authentication and authorization.
- Policy management.
- Payment processing.
- Claim processing.
- Business workflow orchestration.
- Customer communication preferences as a complete business profile.

Business services remain responsible for publishing business events. Notification Service is responsible for delivering notifications based on those events.

---

## 2. Position in the Insurance Platform

Notification Service is a cross-cutting infrastructure-oriented business capability consumed by multiple business services.

### 2.1 Integration Overview

| Source Service | Business Event | Notification Purpose |
|---|---|---|
| Identity Service | UserRegistered | Email verification |
| Identity Service | PasswordResetRequested | Password reset |
| Customer Service | CustomerCreated | Welcome notification |
| Payment Service | PaymentSucceeded | Payment confirmation |
| Payment Service | PaymentFailed | Payment failure |
| Policy Service | PolicyIssued | Policy confirmation |
| Policy Service | PolicyExpired | Policy expiration reminder |
| Policy Service | PolicyRenewalReminder | Renewal reminder |
| Claims Service | ClaimSubmitted | Claim submission confirmation |
| Claims Service | ClaimDocumentsRequested | Request additional documents |
| Claims Service | ClaimApproved | Claim approval notification |
| Claims Service | ClaimRejected | Claim rejection notification |
| Claims Service | ClaimPayoutCompleted | Claim payout confirmation |

The source services must not directly integrate with Email or SMS providers.

They publish business events, and Notification Service handles delivery.

---

## 3. Core Business Concepts

### 3.1 Notification

A Notification represents a message that the platform intends to deliver to a recipient.

Suggested attributes:

| Field | Description |
|---|---|
| Id | Notification identifier |
| NotificationType | Business notification type |
| RecipientId | Customer or user reference |
| RecipientAddress | Email address or phone number |
| Channel | Email, SMS, Push |
| Subject | Message subject, primarily for Email |
| Content | Rendered message content |
| TemplateId | Template reference |
| Status | Current delivery status |
| Priority | Delivery priority |
| CorrelationId | Related business workflow |
| CreatedAt | Creation timestamp |
| SentAt | Delivery submission timestamp |
| DeliveredAt | Confirmed delivery timestamp |

A notification can have multiple delivery attempts.

For example, an Email delivery may fail due to a temporary provider error and subsequently succeed after retry.

### 3.2 Notification Type

NotificationType identifies the business purpose of a notification.

Examples:

- WelcomeEmail
- EmailVerification
- PasswordReset
- PaymentConfirmation
- PolicyIssued
- PolicyRenewalReminder
- ClaimSubmitted
- ClaimApproved
- ClaimRejected

NotificationType should be represented as a stable identifier rather than tightly coupled to source-service implementation details.

### 3.3 Notification Channel

A channel represents the communication medium.

| Channel | Description | Example Provider |
|---|---|---|
| Email | Email delivery | Amazon SES |
| SMS | Text message delivery | AWS End User Messaging SMS or external provider |
| Push | Mobile push notification | Firebase Cloud Messaging / APNs |

Implement a provider abstraction to avoid coupling application logic to a specific vendor.

### 3.4 Notification Template

A Notification Template defines the structure and content of a notification.

Example Email template:

Subject:

`Your insurance policy has been issued`

Body:

```html
<h2>Hello {{CustomerName}},</h2>

<p>Your insurance policy has been successfully issued.</p>

<p>Policy Number: {{PolicyNumber}}</p>

<p>Effective Date: {{EffectiveDate}}</p>

<p>Thank you for choosing our insurance service.</p>
```

Template variables are populated using event payload data and, when necessary, approved recipient information.

Suggested attributes:

| Field | Description |
|---|---|
| Id | Template identifier |
| Code | Unique template code |
| Name | Template name |
| Channel | Notification channel |
| SubjectTemplate | Subject template |
| BodyTemplate | Message body template |
| Language | Template language |
| Version | Template version |
| Status | Active / Inactive |
| CreatedAt | Creation timestamp |
| UpdatedAt | Last update timestamp |

Templates should be versioned so existing notifications can be traced to the exact template used when they were generated.

### 3.5 Notification Delivery

A Notification Delivery represents an attempt to send a notification through a provider.

A notification can have multiple delivery attempts.

Example:

1. Notification created.
2. First Email attempt fails due to provider timeout.
3. Retry is scheduled.
4. Second attempt succeeds.
5. Delivery status is updated.

Suggested attributes:

| Field | Description |
|---|---|
| Id | Delivery identifier |
| NotificationId | Notification reference |
| Provider | Delivery provider |
| ProviderMessageId | External provider message identifier |
| AttemptNumber | Attempt sequence |
| Status | Attempt status |
| ErrorCode | Provider error code |
| ErrorMessage | Failure details |
| AttemptedAt | Attempt timestamp |
| CompletedAt | Completion timestamp |

### 3.6 Recipient Preferences

Customers may have preferences for different notification channels.

Examples:

- Email enabled.
- SMS enabled.
- Push notifications enabled.
- Marketing notifications disabled.

Distinguish between:

**Transactional Notifications**

Messages required for operational or contractual communication, such as payment confirmation or claim status updates.

**Marketing Notifications**

Promotional messages, product campaigns, and offers.

Marketing preferences and consent must be enforced separately from transactional notification rules.

For the initial implementation, notification preferences can be kept simple. A full customer communication preference management capability can be introduced later if required.

---

## 4. Notification Lifecycle

### 4.1 Notification Status

Suggested statuses:

| Status | Description |
|---|---|
| Pending | Notification created and waiting for processing |
| Processing | Notification is being processed |
| Sent | Provider accepted the delivery request |
| Delivered | Delivery confirmed by provider, where supported |
| Failed | Delivery permanently failed |
| Cancelled | Notification cancelled before delivery |

Important distinction:

`Sent` does not necessarily mean `Delivered`.

For example, Amazon SES accepting an email request does not prove that the recipient received or opened the email.

Delivery confirmation depends on provider capabilities and delivery feedback mechanisms.

### 4.2 Delivery Lifecycle

```text
Pending
   |
   v
Processing
   |
   |-----------------------|
   v                       v
Sent                    Failed
   |                       |
   v                       v
Delivered              Retry Scheduled
                           |
                           v
                       Processing
```

For permanent failures, transition to `Failed` without further retries.

For temporary failures, schedule a retry according to the retry policy.

### 4.3 Retry Policy

Suggested initial retry strategy:

| Attempt | Retry Delay |
|---|---|
| 1 | Immediate |
| 2 | 30 seconds |
| 3 | 2 minutes |
| 4 | 10 minutes |
| 5 | 30 minutes |

Use exponential backoff with jitter in production rather than relying only on fixed delays.

Classify failures:

**Transient failures**

- Provider timeout.
- Temporary provider unavailability.
- Network errors.
- Rate limiting.

These can be retried.

**Permanent failures**

- Invalid email address.
- Invalid phone number.
- Unsupported recipient.
- Invalid template configuration.
- Provider rejection caused by invalid request data.

These should generally not be retried automatically.

---

## 5. Database Design

Recommended database: PostgreSQL.

### 5.1 notifications

Stores the main notification record.

| Column | Type | Description |
|---|---|---|
| id | UUID | Primary key |
| notification_type | VARCHAR | Notification type |
| recipient_id | UUID | Customer/User reference |
| recipient_address | VARCHAR | Email or phone |
| channel | VARCHAR | Email / SMS / Push |
| template_id | UUID | Template reference |
| template_version | INT | Template version |
| subject | VARCHAR | Rendered subject |
| content | TEXT | Rendered content |
| status | VARCHAR | Notification status |
| priority | INT | Processing priority |
| correlation_id | VARCHAR | Business correlation ID |
| source_event_id | VARCHAR | Source event identifier |
| created_at | TIMESTAMPTZ | Creation timestamp |
| sent_at | TIMESTAMPTZ | Sent timestamp |
| delivered_at | TIMESTAMPTZ | Delivery timestamp |

Recommended indexes:

- Index on `(recipient_id, created_at)`.
- Index on `(status, created_at)`.
- Index on `(notification_type, created_at)`.
- Unique idempotency constraint based on the source event and notification purpose, where appropriate.

### 5.2 notification_templates

| Column | Type | Description |
|---|---|---|
| id | UUID | Primary key |
| code | VARCHAR | Unique template code |
| name | VARCHAR | Template name |
| channel | VARCHAR | Notification channel |
| subject_template | TEXT | Subject template |
| body_template | TEXT | Body template |
| language | VARCHAR | Language code |
| version | INT | Template version |
| status | VARCHAR | Active / Inactive |
| created_at | TIMESTAMPTZ | Creation timestamp |
| updated_at | TIMESTAMPTZ | Update timestamp |

Use a unique constraint on `(code, channel, language, version)`.

### 5.3 notification_deliveries

| Column | Type | Description |
|---|---|---|
| id | UUID | Primary key |
| notification_id | UUID | Notification reference |
| provider | VARCHAR | Provider name |
| provider_message_id | VARCHAR | External message identifier |
| attempt_number | INT | Attempt sequence |
| status | VARCHAR | Delivery attempt status |
| error_code | VARCHAR | Error code |
| error_message | TEXT | Error details |
| attempted_at | TIMESTAMPTZ | Attempt timestamp |
| completed_at | TIMESTAMPTZ | Completion timestamp |

### 5.4 notification_preferences

| Column | Type | Description |
|---|---|---|
| id | UUID | Primary key |
| recipient_id | UUID | Customer/User reference |
| notification_type | VARCHAR | Notification type |
| channel | VARCHAR | Channel |
| is_enabled | BOOLEAN | Preference state |
| updated_at | TIMESTAMPTZ | Update timestamp |

This table is an initial implementation option. The platform should define a clear source of truth for communication preferences to avoid duplicating Customer Service responsibilities.

### 5.5 notification_event_inbox

Stores consumed event identifiers to support idempotent event processing.

| Column | Type | Description |
|---|---|---|
| id | UUID | Primary key |
| event_id | VARCHAR | Unique source event identifier |
| event_type | VARCHAR | Event type |
| processed_at | TIMESTAMPTZ | Processing timestamp |
| status | VARCHAR | Processing status |

Use a unique constraint on `event_id` or on the appropriate event-consumer identity combination.

### 5.6 Database Relationship

```mermaid
erDiagram
    NOTIFICATIONS ||--o{ NOTIFICATION_DELIVERIES : has
    NOTIFICATION_TEMPLATES ||--o{ NOTIFICATIONS : renders
    NOTIFICATION_PREFERENCES }o--|| NOTIFICATIONS : configures

    NOTIFICATIONS {
        uuid id PK
        string notification_type
        uuid recipient_id
        string channel
        uuid template_id FK
        string status
    }

    NOTIFICATION_TEMPLATES {
        uuid id PK
        string code
        string channel
        int version
        string status
    }

    NOTIFICATION_DELIVERIES {
        uuid id PK
        uuid notification_id FK
        string provider
        int attempt_number
        string status
    }

    NOTIFICATION_PREFERENCES {
        uuid id PK
        uuid recipient_id
        string notification_type
        string channel
        boolean is_enabled
    }
```

Note: `notification_event_inbox` is an independent messaging reliability table and is not shown in the main relationship diagram.

---

## 6. Event-Driven Integration

Notification Service should consume business events from other microservices through AWS SNS/SQS.

### 6.1 Architecture

```text
Identity Service --------|
Customer Service --------|
Payment Service ---------|
Policy Service ----------|----> AWS SNS
Claims Service ----------|          |
                                   |
                     -----------------------------
                     |             |             |
                    SQS           SQS           SQS
                     |             |             |
                     --------------------------------
                                   |
                         Notification Service
                                   |
                         Notification Processor
                                   |
                         Template Rendering
                                   |
                         Delivery Provider
                                   |
                         Email / SMS / Push
```

### 6.2 Event Contract

Example `PaymentSucceeded` event:

```json
{
  "eventId": "event-123",
  "eventType": "PaymentSucceeded",
  "schemaVersion": 1,
  "occurredAt": "2026-12-17T10:00:00Z",
  "aggregateId": "payment-123",
  "correlationId": "correlation-123",
  "payload": {
    "paymentId": "payment-123",
    "customerId": "customer-123",
    "customerEmail": "customer@example.com",
    "amount": 100.00,
    "currency": "USD"
  }
}
```

The actual event contract must be versioned and owned by the publishing service.

Avoid making Notification Service depend on internal database models or domain entity structures from source services.

### 6.3 Event Consumers

Suggested consumers:

| Event | Notification |
|---|---|
| UserRegistered | Email verification |
| PasswordResetRequested | Password reset |
| PaymentSucceeded | Payment confirmation |
| PaymentFailed | Payment failure |
| PolicyIssued | Policy confirmation |
| PolicyExpired | Expiration notification |
| ClaimSubmitted | Claim confirmation |
| ClaimApproved | Claim approval |
| ClaimRejected | Claim rejection |
| ClaimPayoutCompleted | Payout confirmation |

### 6.4 Reliability

- Use SQS queues for durable message consumption.
- Configure Dead Letter Queues.
- Implement idempotent event consumers.
- Use `eventId` to detect duplicate events.
- Configure visibility timeout appropriately.
- Handle poison messages.
- Monitor queue depth and message age.
- Do not assume exactly-once delivery.
- Keep event handlers short and move delivery work to background processing where appropriate.

---

## 7. Notification Provider Architecture

Use the Strategy Pattern and Dependency Inversion to support multiple providers.

### 7.1 Provider Abstraction

Example:

```csharp
public interface INotificationProvider
{
    NotificationChannel Channel { get; }

    Task<NotificationDeliveryResult> SendAsync(
        NotificationMessage message,
        CancellationToken cancellationToken);
}
```

Email implementation:

```csharp
public sealed class EmailNotificationProvider
    : INotificationProvider
{
    public NotificationChannel Channel
        => NotificationChannel.Email;

    public async Task<NotificationDeliveryResult> SendAsync(
        NotificationMessage message,
        CancellationToken cancellationToken)
    {
        // Integrate with Amazon SES.
    }
}
```

SMS implementation:

```csharp
public sealed class SmsNotificationProvider
    : INotificationProvider
{
    public NotificationChannel Channel
        => NotificationChannel.Sms;

    public async Task<NotificationDeliveryResult> SendAsync(
        NotificationMessage message,
        CancellationToken cancellationToken)
    {
        // Integrate with an SMS provider.
    }
}
```

### 7.2 Provider Selection

The application layer should resolve the provider based on the notification channel.

```text
Notification Application
          |
          v
Notification Provider Factory
          |
     -------------
     |     |     |
   Email  SMS   Push
     |     |     |
    SES  Provider FCM
```

Provider-specific SDKs must remain inside Infrastructure.

### 7.3 Initial Provider Recommendation

| Channel | Initial Provider |
|---|---|
| Email | Amazon SES |
| SMS | AWS End User Messaging SMS or external provider |
| Push | Firebase Cloud Messaging |

Start with Amazon SES for the first implementation.

---

## 8. GraphQL API Design

All platform services expose GraphQL APIs through the unified API Gateway.

Notification Service should expose APIs for administrative management and notification history.

Event-driven processing remains the primary integration mechanism for business events.

### 8.1 Queries

| Query | Description |
|---|---|
| getNotification | Get notification details |
| getNotifications | Search notification history |
| getNotificationDeliveries | Get delivery attempts |
| getNotificationTemplate | Get template details |
| getNotificationTemplates | List templates |
| getNotificationStatistics | Get delivery statistics |

### 8.2 Mutations

| Mutation | Description |
|---|---|
| sendNotification | Submit a manual notification request |
| createNotificationTemplate | Create a template |
| updateNotificationTemplate | Update template configuration |
| activateNotificationTemplate | Activate a template |
| deactivateNotificationTemplate | Deactivate a template |
| retryNotification | Retry an eligible failed notification |
| updateNotificationPreference | Update notification preferences |

Manual notification operations should be restricted to authorized internal users or services.

Do not allow public clients to submit arbitrary content to arbitrary recipients without authorization and abuse protection.

### 8.3 Authorization

| Role | Permissions |
|---|---|
| Customer | View own notification history and manage eligible preferences |
| SupportAgent | View notification delivery status |
| NotificationAdministrator | Manage templates and retry failed notifications |
| InternalService | Submit authorized notification requests |

Always enforce recipient ownership and tenant boundaries where applicable.

---

## 9. Domain-Driven Design

### 9.1 Bounded Context

Notification Service owns the Notification bounded context.

Its ubiquitous language includes:

- Notification
- Notification Type
- Notification Channel
- Notification Template
- Recipient
- Delivery
- Delivery Attempt
- Provider
- Retry Policy
- Delivery Status

### 9.2 Suggested Aggregates

**Notification Aggregate**

Responsible for:

- Notification identity.
- Recipient and channel information.
- Rendered content reference.
- Notification lifecycle.
- Delivery state coordination.

**Notification Template Aggregate**

Responsible for:

- Template identity.
- Template content.
- Channel configuration.
- Language.
- Versioning.
- Activation state.

Delivery attempts can be modeled as entities associated with Notification, or as a separate aggregate if their lifecycle and write volume justify it.

### 9.3 Domain Events

Suggested events:

- NotificationCreatedDomainEvent
- NotificationSentDomainEvent
- NotificationDeliveredDomainEvent
- NotificationFailedDomainEvent
- NotificationRetryScheduledDomainEvent

Distinguish in-process domain events from integration events.

Notification Service should not republish every consumed source event as a new business event. Publish notification lifecycle events only when other components have a legitimate need to consume them.

### 9.4 Suggested Domain Structure

```text
Domain/
├── Common/
│   ├── AggregateRoot.cs
│   ├── Entity.cs
│   ├── ValueObject.cs
│   └── DomainEvent.cs
│
├── Notifications/
│   ├── Notification.cs
│   ├── NotificationId.cs
│   ├── NotificationType.cs
│   ├── NotificationStatus.cs
│   ├── NotificationChannel.cs
│   ├── NotificationRecipient.cs
│   ├── NotificationDelivery.cs
│   └── Events/
│
├── Templates/
│   ├── NotificationTemplate.cs
│   ├── TemplateId.cs
│   ├── TemplateCode.cs
│   └── TemplateVersion.cs
│
└── Exceptions/
```

---

## 10. Clean Architecture Project Structure

```text
insurance-notification-service/
│
├── src/
│   ├── Insurance.Notification.Domain/
│   │   ├── Common/
│   │   ├── Notifications/
│   │   ├── Templates/
│   │   └── Exceptions/
│   │
│   ├── Insurance.Notification.Application/
│   │   ├── Notifications/
│   │   │   ├── Commands/
│   │   │   ├── Queries/
│   │   │   └── DTOs/
│   │   ├── Templates/
│   │   ├── Interfaces/
│   │   └── Behaviors/
│   │
│   ├── Insurance.Notification.Infrastructure/
│   │   ├── Persistence/
│   │   ├── Messaging/
│   │   ├── Providers/
│   │   │   ├── Email/
│   │   │   ├── Sms/
│   │   │   └── Push/
│   │   ├── TemplateEngine/
│   │   ├── BackgroundJobs/
│   │   └── ExternalServices/
│   │
│   └── Insurance.Notification.Api/
│       ├── GraphQL/
│       │   ├── Queries/
│       │   ├── Mutations/
│       │   └── Types/
│       ├── Authorization/
│       ├── Middleware/
│       └── Program.cs
│
├── tests/
│   ├── Insurance.Notification.UnitTests/
│   ├── Insurance.Notification.IntegrationTests/
│   └── Insurance.Notification.ArchitectureTests/
│
├── deploy/
│   └── aws/
│       └── deployment.yaml
│
├── Dockerfile
└── README.md
```

The event consumer and background delivery processor may run as separate hosted workers or deployment processes while sharing the same Application and Infrastructure layers.

---

## 11. Non-Functional Requirements

| Area | Requirement |
|---|---|
| Authentication | SSO token validation for API access |
| Authorization | Role-based and resource-level authorization |
| Messaging | AWS SNS/SQS |
| Reliability | Retry and Dead Letter Queue |
| Idempotency | Prevent duplicate event processing and duplicate delivery requests |
| Delivery | Asynchronous background processing |
| Observability | OpenTelemetry and structured logging |
| Resilience | Timeout, retry, circuit breaker |
| Scalability | Independent worker scaling |
| Security | Protect recipient addresses and message content |
| Privacy | Avoid sensitive data in logs |
| Rate Limiting | Protect providers and prevent abuse |
| Template Versioning | Preserve the template version used for each notification |

### 11.1 Security

- Never log authentication tokens.
- Avoid logging complete email or SMS content unless strictly necessary.
- Encrypt sensitive data at rest and in transit.
- Store provider credentials in AWS Secrets Manager or an appropriate secure configuration service.
- Restrict template-management permissions.
- Validate template variables.
- Protect against HTML/script injection in rendered content.
- Implement recipient-level access controls.

### 11.2 Observability

Recommended metrics:

- Notifications created.
- Notifications sent.
- Notifications delivered.
- Notifications failed.
- Delivery success rate.
- Average delivery latency.
- Retry count.
- SQS queue depth.
- Dead-letter message count.
- Provider error rate.

Use correlation IDs to trace a notification from the originating business event through provider delivery.

---

## 12. Implementation Roadmap

### Phase 1 — Core Notification

- Define Notification Aggregate.
- Define Notification lifecycle.
- Implement notification persistence.
- Implement notification queries.
- Implement manual notification submission.
- Add unit and integration tests.

### Phase 2 — Email Integration

- Integrate Amazon SES.
- Implement Email provider abstraction.
- Implement template rendering.
- Implement Email delivery.
- Track provider response and delivery status.
- Handle provider errors.

### Phase 3 — Event-Driven Processing

- Integrate AWS SNS/SQS.
- Consume events from Payment, Policy, Claims, and Identity.
- Implement event inbox/idempotency.
- Add background processing.
- Configure retry and DLQ.

### Phase 4 — Template Management

- Implement template CRUD.
- Implement template versioning.
- Support multiple languages.
- Implement template activation/deactivation.
- Add template preview and validation.

### Phase 5 — Multi-channel Support

- Integrate SMS provider.
- Integrate Push Notification provider.
- Implement provider selection.
- Add channel preferences.
- Add delivery statistics.

Do not implement all channels simultaneously. Start with Email and establish a reliable delivery pipeline before expanding.

---

## 13. Acceptance Criteria

- [ ] Business services can publish events consumed by Notification Service.
- [ ] Notification Service can process events asynchronously.
- [ ] Duplicate events do not create duplicate notification requests.
- [ ] Notification templates can be created and managed.
- [ ] Templates support versioning.
- [ ] Email notifications can be delivered through Amazon SES.
- [ ] Notification delivery attempts are persisted.
- [ ] Failed deliveries follow the retry policy.
- [ ] Permanent failures are not retried indefinitely.
- [ ] Dead-letter messages can be monitored and replayed safely.
- [ ] Notification delivery status can be queried.
- [ ] Customers can view their own notification history.
- [ ] Administrative operations are protected by authorization.
- [ ] Unit and integration tests are available.
- [ ] AWS deployment configuration is provided.
- [ ] Logs, metrics, and traces support operational troubleshooting.

---

## 14. Architecture Decisions

| Decision | Recommendation |
|---|---|
| API | GraphQL |
| Architecture | Clean Architecture + DDD |
| Database | PostgreSQL |
| Messaging | AWS SNS + SQS |
| Initial channel | Email |
| Email provider | Amazon SES |
| SMS provider | AWS End User Messaging SMS or external provider |
| Push provider | Firebase Cloud Messaging |
| Processing | Background workers |
| Template engine | Pluggable template rendering |
| Reliability | Idempotent consumer + retry + DLQ |
| Observability | OpenTelemetry |
| Deployment | AWS EC2 + Docker |

### Important Architectural Boundaries

1. Notification Service owns notification delivery, not business workflows.
2. Source services own their business events.
3. Notification Service must not query every source service synchronously for every notification.
4. Event payloads should contain sufficient information to process the notification, or provide stable references for retrieving required data.
5. Notification Service owns template rendering and provider integration.
6. External providers must be isolated behind abstractions.
7. Delivery must be asynchronous and resilient to temporary provider failures.
8. `Sent` and `Delivered` must remain distinct states.
9. Event consumption and delivery processing must be idempotent.
10. Transactional and marketing notifications must follow different preference and consent rules.

---

## 15. Recommended Next Step

After Notification Service, prioritize platform-wide integration rather than immediately introducing another business microservice.

Recommended integration milestones:

1. Connect Payment, Policy, Claims, and Identity events to Notification Service.
2. Establish shared event contracts and schema versioning.
3. Implement SNS/SQS infrastructure and DLQs.
4. Test eventual consistency and duplicate message handling.
5. Implement end-to-end business flows.
6. Integrate observability across all services.
7. Validate deployment and operational recovery on AWS.

The objective is to move from independently implemented microservices to a fully integrated, event-driven insurance platform.