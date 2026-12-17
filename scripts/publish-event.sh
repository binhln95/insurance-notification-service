#!/usr/bin/env bash
# Plays a producer: publishes one platform event envelope to that producer's topic on this stack's LocalStack.
#
#   scripts/publish-event.sh <source> <eventType> <tenantId> '<data json>'
#   scripts/publish-event.sh claims ClaimApproved 00000000-0000-0000-0000-00000000d001 \
#     '{"claimId":"...","claimNumber":"CLM-2027-000001","customerId":"...","approvedAmount":"7500.00","currency":"SGD"}'
#
# source: payment | policy | claims | identity | customer. The recipient must be known: register it first with
# the upsertNotificationRecipient mutation, or put its e-mail in the data (identity events: "email").
set -euo pipefail
[ $# -eq 4 ] || { sed -n '2,9p' "$0"; exit 1; }
source_name="$1" type="$2" tenant="$3" data="$4"
container="${LOCALSTACK_CONTAINER:-insurance-notification-localstack}"
region=ap-southeast-1
id="$(uuidgen | tr 'A-Z' 'a-z')"

message=$(jq -cn --arg id "$id" --arg type "$type" --arg src "$source_name" --arg tenant "$tenant" \
  --arg at "$(date -u +%Y-%m-%dT%H:%M:%SZ)" --argjson data "$data" \
  '{eventId:$id, eventType:$type, schemaVersion:1, occurredAt:$at, source:$src, tenantId:$tenant, correlationId:$id, data:$data}')

docker exec "$container" awslocal sns publish --region "$region" \
  --topic-arn "arn:aws:sns:${region}:000000000000:insurance-local-${source_name}-events" \
  --message "$message" \
  --message-attributes "{\"eventType\":{\"DataType\":\"String\",\"StringValue\":\"$type\"}}" >/dev/null

echo "published $type ($id) from $source_name"
