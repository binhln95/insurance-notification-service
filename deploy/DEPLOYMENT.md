# Deployment guide: insurance-notification-service

NotificationService.Api runs on dev as one ECS container on the platform's shared EC2 instance. It has **no public
port**: other containers reach it as `http://notification:8080`, and clients reach it only through the GraphQL gateway.

The platform part (stack `Insurance-dev-Notification`) belongs to **insurance-platform-infrastructure**. This repository
owns the task definition (`deploy/service.yaml` + `deploy/environments/dev.yaml`) and deploys new versions on its own.

```
SNS insurance-dev-payment-events ─(PaymentSucceeded, PaymentFailed)──────────────────────┐
SNS insurance-dev-policy-events  ─(PolicyIssued, PolicyExpired, PolicyRenewalReminder)───┤
SNS insurance-dev-claims-events  ─(ClaimSubmitted, ...Approved, ...Rejected, ...Settled)─┼─► SQS insurance-dev-notification-inbox
SNS insurance-dev-notification-ses-events (SES Delivery / Bounce / Complaint) ───────────┘        │  after 5 failed receives
                                                                                                   │  └─► ...-notification-inbox-dlq
gateway ─► http://notification:8080/graphql ─► NotificationService.Api ◄──────────────────────────┘
                                                │   └─► RDS PostgreSQL, database "notification" (TLS)
                                                ├─► SES SendEmail (configuration set ─► ses-events topic)
                                                └─► SNS Publish to a phone number (SMS)
```

Identity and Customer do not publish SNS events yet. When they do, add their topics to the Notification stack: the
event mappings (`UserRegistered`, `PasswordResetRequested`, `CustomerRegistered`) are already in `appsettings.json`.

## 1. First deployment

There are two different orders:

- **Stacks: Billing, Policy and Claims before Notification.** The Notification stack subscribes its inbox to their
  topics, found through SSM `/insurance/dev/<producer>/events-topic-arn`, and fails if one does not exist. The list of
  producers and event types is `CONSUMED_EVENTS` in `lib/stacks/services/notification.stack.ts`.
- **Before the stack: the sender address.** Set `notification.senderAddress` in `lib/config/dev.config.ts` to a
  mailbox you can open; the committed value is a placeholder.
- **Applications: Identity before Notification, gateway last.** ECS Service Connect gives a container only the names
  that existed when it started, and Notification calls `http://identity:8080` for signing keys.

1. Create the infrastructure:
   ```bash
   cd ../insurance-platform-infrastructure
   npx cdk deploy Insurance-dev-Ecr Insurance-dev-GithubOidc Insurance-dev-Notification
   ```
2. **SES sender.** The stack creates the SES identity for the sender address in `lib/config/dev.config.ts`
   (`notification.senderAddress`). SES mails a verification link to that address: open it once. While the account is in
   the **SES sandbox**, recipients must be verified too; request production access to send to anyone.
3. Deploy this service (section 2), then commit the gateway's `notification` subgraph
   (`subgraphs/notification.graphql`, `supergraph/supergraph.graphql`) and deploy the gateway.
4. Grant the permissions: Identity's role catalog needs `notification:read`, `notification:send`, `notification:manage`
   and `notification:preference` (see the README) before anyone but a dev header caller can use the API.
5. Check it from inside the platform:
   ```bash
   aws ecs describe-services --cluster insurance-dev --services notification --query 'services[0].[status,runningCount,deployments[0].rolloutState]'
   aws logs tail /insurance/dev/notification --since 10m
   ```

## 2. Deploying a new version

Push to `main`. `.github/workflows/ci-cd.yml` builds, tests and, when both pass, calls the infrastructure's reusable
workflow `deploy-service.yml`, which:

1. assumes `insurance-dev-deploy-notification` through GitHub OIDC (trusted for this repository's `main` branch only),
2. builds the Docker image and pushes it to ECR `insurance/notification` with the commit SHA as tag,
3. renders `deploy/service.yaml` + `deploy/environments/dev.yaml` into a task definition (resolving `{{ssm:...}}`),
4. updates the ECS service `notification` and waits until it is stable.

The service applies its EF Core migrations at startup (`Database__ApplyMigrationsOnStartup`); it creates the database
`notification` the first time, then adds the platform default templates that are missing.

A manual run (**Actions → CI/CD → Run workflow** on `main`) redeploys the current commit, e.g. after an SSM value changed.

Repository variable `AWS_ACCOUNT_ID` overrides the default dev account.

## 3. Configuration

| Setting | Where | Value on dev |
|---|---|---|
| `ConnectionStrings__NotificationDb` | entry point of `service.yaml` | assembled from `DB_HOST`, `DB_PORT`, `DB_NAME`, `DB_USER`, `DB_PASSWORD` (secret) |
| `Jwt__Authority` | `dev.yaml` | `http://identity:8080` |
| `Messaging__Sqs__QueueUrl` | `dev.yaml` | SSM `/insurance/dev/notification/inbox-queue-url` |
| `Providers__Email__FromAddress` | `dev.yaml` | SSM `/insurance/dev/notification/sender-address` |
| `Providers__Email__ConfigurationSetName` | `dev.yaml` | SSM `/insurance/dev/notification/ses-configuration-set` |
| `Providers__Sms__Provider`, `Providers__Push__Provider` | `dev.yaml` | `sns`, `none` |
| `Notifications__EventMappings` | `appsettings.json` | which event creates which notification, from which producer |
| `Notifications__Retry` | `appsettings.json` | delays 0 s, 30 s, 2 min, 10 min, 30 min, ±20 % jitter |
| `Messaging__Delivery__*` | `appsettings.json` | worker poll interval, batch size, parallelism, lease |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | `dev.yaml` (commented) | unset: no trace/metric export |

AWS credentials come from the task role, which the Notification stack grants: consume the inbox, `ses:SendEmail` /
`ses:SendRawEmail` from the sender identity, and `sns:Publish` for SMS.

## 4. Operations

- **A message in the inbox DLQ** (`insurance-dev-notification-inbox-dlq`, alarm on its depth): it was not an event
  envelope, or failed 5 times for a technical reason. Business rejections (no tenant, a producer that may not send that
  event type) are not retried: they are recorded in `notification.notification_event_inbox` with
  `status = 'rejected'` and the reason in `error`.
- **A notification failed**: `getNotification(id)` shows `failureCode` and every attempt in `deliveries`.
  `recipient.unresolved` means the service knew no address: register it with `upsertNotificationRecipient`, then call
  `retryNotification`. `delivery.retries_exhausted` and provider codes (`ses.*`, `sns.*`) are retried the same way once
  the cause is fixed. A permanent SES bounce or complaint also ends as `FAILED`.
- **Stuck in PROCESSING**: a worker died mid-send; the lease (`Messaging__Delivery__LeaseSeconds`, 2 minutes) expires
  and another worker picks the notification up again.
- **Metrics** (meter `NotificationService`): `notifications.created`, `notifications.delivery_attempts`,
  `notifications.events_consumed`.

## 5. Rollback

Redeploy an earlier task definition revision:
```bash
aws ecs update-service --cluster insurance-dev --service notification --task-definition <family>:<revision>
```
A migration is not rolled back by this; write a new migration instead.
