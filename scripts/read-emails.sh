#!/usr/bin/env bash
# Lists the e-mails the API sent through this stack's LocalStack SES (newest last), then forgets them with CLEAR=1.
set -euo pipefail
url="http://localhost:${LOCALSTACK_PORT:-4571}/_aws/ses"
curl -fsS "$url" | jq -r '.messages[] | "\(.Timestamp)  \(.Id)\n  to: \(.Destination.ToAddresses | join(", "))\n  subject: \(.Subject)\n  \(.Body.text_part // "" | gsub("\n"; "\n  "))\n"'
if [ "${CLEAR:-0}" = "1" ]; then curl -fsS -X DELETE "$url" >/dev/null && echo "cleared"; fi
