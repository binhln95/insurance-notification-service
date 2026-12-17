#!/bin/bash
# LocalStack "ready" hook: creates what NotificationStack creates on AWS (insurance-platform-infrastructure), with local names.
#
#   Topics:  insurance-local-{payment,policy,claims,identity,customer}-events
#              stand-ins for the producers' topics; scripts/publish-event.sh publishes to them
#            insurance-local-notification-ses-events   (SES Delivery / Bounce / Complaint feedback)
#   Inbox:   insurance-local-notification-inbox  <- every topic above, filtered on the eventType attribute, raw delivery
#            insurance-local-notification-inbox-dlq  (after 5 failed receives)
#   SES:     verified sender no-reply@insurance.local; sent mail is readable at /_aws/ses (make emails)
set -euo pipefail

REGION="${AWS_DEFAULT_REGION:-ap-southeast-1}"
ACCOUNT=000000000000
PREFIX=insurance-local
INBOX="${PREFIX}-notification-inbox"

topic_arn() { echo "arn:aws:sns:${REGION}:${ACCOUNT}:${PREFIX}-$1"; }
queue_arn() { echo "arn:aws:sqs:${REGION}:${ACCOUNT}:$1"; }

for topic in payment-events policy-events claims-events identity-events customer-events notification-ses-events; do
  awslocal sns create-topic --region "$REGION" --name "${PREFIX}-${topic}" >/dev/null
done

awslocal sqs create-queue --region "$REGION" --queue-name "${INBOX}-dlq" >/dev/null
awslocal sqs create-queue --region "$REGION" --queue-name "$INBOX" --attributes "$(printf \
  '{"VisibilityTimeout":"60","ReceiveMessageWaitTimeSeconds":"20","RedrivePolicy":"{\\"deadLetterTargetArn\\":\\"%s\\",\\"maxReceiveCount\\":\\"5\\"}"}' \
  "$(queue_arn "${INBOX}-dlq")")" >/dev/null

subscribe() { # topic [filter-json]
  local attributes='{"RawMessageDelivery":"true"}'
  if [ -n "${2:-}" ]; then
    attributes="{\"RawMessageDelivery\":\"true\",\"FilterPolicy\":$(printf '%s' "$2" | python3 -c 'import json,sys;print(json.dumps(sys.stdin.read()))')}"
  fi
  awslocal sns subscribe --region "$REGION" --topic-arn "$(topic_arn "$1")" --protocol sqs \
    --notification-endpoint "$(queue_arn "$INBOX")" --attributes "$attributes" >/dev/null
}

# Only the event types mapped in appsettings.json (Notifications:EventMappings).
subscribe payment-events  '{"eventType":["PaymentSucceeded","PaymentFailed"]}'
subscribe policy-events   '{"eventType":["PolicyIssued","PolicyExpired","PolicyRenewalReminder"]}'
subscribe claims-events   '{"eventType":["ClaimSubmitted","ClaimDocumentsRequested","ClaimApproved","ClaimRejected","ClaimSettled"]}'
subscribe identity-events '{"eventType":["UserRegistered","PasswordResetRequested"]}'
subscribe customer-events '{"eventType":["CustomerRegistered"]}'
# SES publishes JSON without message attributes: no filter.
subscribe notification-ses-events

awslocal ses verify-email-identity --region "$REGION" --email-address no-reply@insurance.local

echo "notification AWS resources ready in ${REGION}"
