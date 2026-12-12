#!/usr/bin/env bash
#
# Post-deploy telemetry link (#231/#235; shared by the web and mobile smokes, #345): write the smoke
# window, the KQL, and an Application Insights Logs deep link scoped to that window into the job
# summary, so a failed smoke lands in the same telemetry view whichever client drove it.
#
# Never fails the job: the live counts need Monitoring Reader, which the least-privilege app-release
# identity may lack, and with no Azure login at all the window + KQL are still printed to paste in.
#
# Inputs (env):
#   BASE_URL              the deployed app (shown in the summary)
#   AZURE_RESOURCE_GROUP  the workload resource group holding the App Insights component
#   TENANT_ID             Azure tenant (for the portal deep link)
#   START_EPOCH           smoke start (unix seconds); empty → the end time (the smoke died early)
#   END_EPOCH             smoke end (unix seconds); empty → now
#   SMOKE_LABEL           optional heading prefix — default "Post-deploy"
#
# Tested with a stubbed az in tests/scripts/post-deploy.test.sh.
#
set -uo pipefail

BASE_URL="${BASE_URL:-}"
AZURE_RESOURCE_GROUP="${AZURE_RESOURCE_GROUP:-}"
TENANT_ID="${TENANT_ID:-}"
SMOKE_LABEL="${SMOKE_LABEL:-Post-deploy}"
END_EPOCH="${END_EPOCH:-$(date -u +%s)}"
START_EPOCH="${START_EPOCH:-$END_EPOCH}"
SUMMARY="${GITHUB_STEP_SUMMARY:-/dev/stdout}"

# Pad the window for ingestion latency (telemetry lands minutes after the action).
start=$(date -u -d "@$((START_EPOCH-120))" +%Y-%m-%dT%H:%M:%S.000Z)
stop=$(date -u -d "@$((END_EPOCH+300))" +%Y-%m-%dT%H:%M:%S.000Z)

# #235 — resolve the App Insights component via `az monitor app-insights` (which the deploy identity
# CAN read), NOT `az resource list` (the generic resource list returns empty under this
# least-privilege RBAC, so that call silently produced no deep link).
az extension add -n application-insights -y >/dev/null 2>&1 || true
ai_id=$(az monitor app-insights component show -g "$AZURE_RESOURCE_GROUP" \
  --query "[0].id" -o tsv 2>/dev/null || true)

KQL=$'union requests, pageViews, customEvents, exceptions, dependencies\n| order by timestamp desc\n| project timestamp, itemType, name, operation_Id, client_Type, cloud_RoleName'

{
  echo "## ${SMOKE_LABEL} telemetry (App Insights)"
  echo ""
  echo "- Deployed app: ${BASE_URL}"
  echo "- Window (UTC, padded for ingestion): \`${start}\` → \`${stop}\`"
  echo ""
  echo '```kusto'
  echo "$KQL"
  echo '```'
} >> "$SUMMARY"

if [ -n "$ai_id" ]; then
  enc_id=$(printf '%s' "$ai_id" | jq -sRr @uri)
  enc_q=$(printf '%s' "$KQL" | gzip -c | base64 -w0 | jq -sRr @uri)
  link="https://portal.azure.com#@${TENANT_ID}/blade/Microsoft_Azure_Monitoring_Logs/LogsBlade/resourceId/${enc_id}/source/LogsBlade.AnalyticsShareLinkToQuery/q/${enc_q}/timespan/${start}%2F${stop}"
  {
    echo ""
    echo "▶️ **[Open this run's telemetry in App Insights Logs](${link})**"
  } >> "$SUMMARY"

  # Best-effort live counts — needs Monitoring Reader; never fails the job.
  app_id=$(az monitor app-insights component show --ids "$ai_id" --query appId -o tsv 2>/dev/null || true)
  if [ -n "$app_id" ]; then
    {
      echo ""
      echo "### Live counts (best-effort)"
      echo '```'
    } >> "$SUMMARY"
    # Use -o tsv: `-o table` silently drops single-result rows from the AI query API.
    az monitor app-insights query --apps "$app_id" \
      --analytics-query "union requests, pageViews, customEvents, exceptions | where timestamp between (datetime(${start}) .. datetime(${stop})) | summarize count() by itemType" \
      -o tsv >> "$SUMMARY" 2>&1 \
      || echo "(query unavailable — identity likely lacks Monitoring Reader)" >> "$SUMMARY"
    echo '```' >> "$SUMMARY"
  fi
else
  {
    echo ""
    echo "_App Insights resource not resolvable with the deploy identity — paste the query above into the Logs blade and set the time range manually._"
  } >> "$SUMMARY"
fi
exit 0
