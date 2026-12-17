#!/usr/bin/env bash
# Plays SES: publishes a Delivery, Bounce or Complaint record for a sent message to the SES events topic,
# as an SES configuration set does on AWS. The message id is the delivery's providerMessageId.
#
#   scripts/ses-feedback.sh <providerMessageId> [Delivery|Bounce|Complaint]
set -euo pipefail
[ $# -ge 1 ] || { sed -n '2,5p' "$0"; exit 1; }
message_id="$1" kind="${2:-Delivery}"
container="${LOCALSTACK_CONTAINER:-insurance-notification-localstack}"
region=ap-southeast-1
now="$(date -u +%Y-%m-%dT%H:%M:%SZ)"

case "$kind" in
  Delivery)  detail=$(jq -cn --arg at "$now" '{delivery:{timestamp:$at}}') ;;
  Bounce)    detail=$(jq -cn --arg at "$now" '{bounce:{bounceType:"Permanent", bounceSubType:"General", timestamp:$at}}') ;;
  Complaint) detail=$(jq -cn --arg at "$now" '{complaint:{complaintFeedbackType:"abuse", timestamp:$at}}') ;;
  *) echo "kind must be Delivery, Bounce or Complaint" >&2; exit 1 ;;
esac
message=$(jq -cn --arg kind "$kind" --arg id "$message_id" --argjson detail "$detail" '{eventType:$kind, mail:{messageId:$id}} + $detail')

docker exec "$container" awslocal sns publish --region "$region" \
  --topic-arn "arn:aws:sns:${region}:000000000000:insurance-local-notification-ses-events" \
  --message "$message" >/dev/null

echo "published SES $kind for $message_id"
