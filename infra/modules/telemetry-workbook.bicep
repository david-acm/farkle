// #224 — the canonical usage / diagnostics / performance workbook, provisioned next to the
// Application Insights component it reads.
//
// The KQL is NOT written here: every query is loaded from docs/telemetry/queries/*.kql, the same
// files the catalogue (docs/telemetry/README.md) documents, so the saved queries and the workbook
// cannot drift (tests/scripts/telemetry-queries.test.sh checks the wiring). To change a query,
// edit its .kql file; to add one, add the file, document it, and add a kqlItem(...) below.
//
// Azure Verified Modules has no workbook module, so this is a native resource (as the resource
// group in main.bicep is).

@description('Azure region for the workbook.')
param location string

@description('Resource ID of the Application Insights component the workbook queries.')
param applicationInsightsResourceId string

@description('Name shown in the portal under Application Insights → Workbooks.')
param displayName string = 'HotDice telemetry'

// --- Workbook item builders (the serialized Azure Workbooks schema) ------------------------------

@description('A markdown text item.')
func textItem(name string, markdown string) object => {
  type: 1
  name: name
  content: { json: markdown }
}

@description('A log query item against the Application Insights component, bound to the workbook time range.')
func kqlItem(name string, title string, query string, visualization string) object => {
  type: 3
  name: name
  content: {
    version: 'KqlItem/1.0'
    title: title
    query: query
    size: 0
    timeContextFromParameter: 'TimeRange'
    queryType: 0
    resourceType: 'microsoft.insights/components'
    visualization: visualization
  }
}

@description('A group of items shown only while its tab is selected.')
func tabGroup(tab string, items array) object => {
  type: 12
  name: 'group-${tab}'
  content: {
    version: 'NotebookGroup/1.0'
    groupType: 'editable'
    items: items
  }
  conditionalVisibility: {
    parameterName: 'selectedTab'
    comparison: 'isEqualTo'
    value: tab
  }
}

@description('One tab in the tab strip; selecting it sets the selectedTab parameter.')
func tabLink(tab string, label string) object => {
  id: guid('hotdice-telemetry-workbook', 'tab', tab)
  cellValue: 'selectedTab'
  linkTarget: 'parameter'
  linkLabel: label
  subTarget: tab
  style: 'link'
}

// --- The three jobs -------------------------------------------------------------------------------

var usageItems = [
  textItem('usage-intro', 'Who is playing and how far they get. Server figures come from the command endpoints; browser figures from the `UI.*` intent events. Games, their outcome and the completion rate come from the server-side `HotDice.*` domain events.')
  kqlItem('usage-01', 'Custom events by name over time', loadTextContent('../../docs/telemetry/queries/usage-01-custom-events-by-name.kql'), 'timechart')
  kqlItem('usage-02', 'Game funnel — server (command endpoints)', loadTextContent('../../docs/telemetry/queries/usage-02-game-funnel-server.kql'), 'table')
  kqlItem('usage-03', 'Game funnel — browser (UI intents)', loadTextContent('../../docs/telemetry/queries/usage-03-game-funnel-ui.kql'), 'table')
  kqlItem('usage-04', 'Per-seat breakdown', loadTextContent('../../docs/telemetry/queries/usage-04-per-seat-breakdown.kql'), 'table')
  kqlItem('usage-05', 'Games and players per day', loadTextContent('../../docs/telemetry/queries/usage-05-games-and-players-per-day.kql'), 'table')
  kqlItem('usage-06', 'Page views by route', loadTextContent('../../docs/telemetry/queries/usage-06-page-views.kql'), 'table')
  kqlItem('usage-07', 'Feedback submissions per day', loadTextContent('../../docs/telemetry/queries/usage-07-feedback-submissions.kql'), 'table')
  kqlItem('usage-08', 'Game funnel — per game, with outcome', loadTextContent('../../docs/telemetry/queries/usage-08-game-funnel-per-game.kql'), 'table')
  kqlItem('usage-09', 'Game funnel — completion and abandonment rates', loadTextContent('../../docs/telemetry/queries/usage-09-game-funnel-rates.kql'), 'table')
  kqlItem('usage-10', 'Domain events by name over time', loadTextContent('../../docs/telemetry/queries/usage-10-domain-events-by-name.kql'), 'timechart')
  kqlItem('usage-11', 'Completion rate', loadTextContent('../../docs/telemetry/queries/usage-11-completion-rate.kql'), 'table')
]

var diagnosticsItems = [
  textItem('diagnostics-intro', 'What went wrong, for players and for the server. Rejected commands are counted by endpoint and status code, and by the name of the rule that rejected them.')
  kqlItem('diagnostics-01', 'Rejected commands (HTTP 4xx)', loadTextContent('../../docs/telemetry/queries/diagnostics-01-rejected-commands.kql'), 'table')
  kqlItem('diagnostics-02', 'Server failures (HTTP 5xx)', loadTextContent('../../docs/telemetry/queries/diagnostics-02-server-failures.kql'), 'table')
  kqlItem('diagnostics-03', 'Exceptions — server and browser', loadTextContent('../../docs/telemetry/queries/diagnostics-03-exceptions.kql'), 'table')
  kqlItem('diagnostics-04', 'UI actions that threw', loadTextContent('../../docs/telemetry/queries/diagnostics-04-failed-ui-intents.kql'), 'table')
  kqlItem('diagnostics-05', 'Real-time connection health', loadTextContent('../../docs/telemetry/queries/diagnostics-05-realtime-connection-health.kql'), 'table')
  kqlItem('diagnostics-06', 'Rage clicks by page', loadTextContent('../../docs/telemetry/queries/diagnostics-06-rage-clicks.kql'), 'table')
  kqlItem('diagnostics-07', 'Connection health per player', loadTextContent('../../docs/telemetry/queries/diagnostics-07-connection-health-by-player.kql'), 'table')
  kqlItem('diagnostics-08', 'Missed-broadcast recoveries', loadTextContent('../../docs/telemetry/queries/diagnostics-08-missed-broadcast-recoveries.kql'), 'timechart')
  kqlItem('diagnostics-09', 'Rejected rules by name', loadTextContent('../../docs/telemetry/queries/diagnostics-09-rejected-rules.kql'), 'table')
]

var performanceItems = [
  textItem('performance-intro', 'How fast the game responds: the server endpoints, PostgreSQL (the only store), the browser, and the hop to the other players\' screens. All durations are milliseconds.')
  kqlItem('performance-01', 'Request duration percentiles by endpoint', loadTextContent('../../docs/telemetry/queries/performance-01-request-duration-percentiles.kql'), 'table')
  kqlItem('performance-02', 'Command p95 over time', loadTextContent('../../docs/telemetry/queries/performance-02-request-duration-over-time.kql'), 'timechart')
  kqlItem('performance-03', 'PostgreSQL latency by request', loadTextContent('../../docs/telemetry/queries/performance-03-postgres-latency.kql'), 'table')
  kqlItem('performance-04', 'Game read (GET) latency and misses', loadTextContent('../../docs/telemetry/queries/performance-04-get-game-read.kql'), 'table')
  kqlItem('performance-05', 'Command to other players\' screens', loadTextContent('../../docs/telemetry/queries/performance-05-command-to-other-screens.kql'), 'table')
  kqlItem('performance-06', 'API latency seen by the browser', loadTextContent('../../docs/telemetry/queries/performance-06-browser-api-calls.kql'), 'table')
  kqlItem('performance-07', 'Wolverine messaging metrics', loadTextContent('../../docs/telemetry/queries/performance-07-wolverine-messaging.kql'), 'table')
  kqlItem('performance-08', 'Broadcast transit latency (skew-corrected)', loadTextContent('../../docs/telemetry/queries/performance-08-broadcast-transit-latency.kql'), 'table')
  kqlItem('performance-09', 'Broadcast apply time on the client', loadTextContent('../../docs/telemetry/queries/performance-09-broadcast-apply-time.kql'), 'table')
]

var workbookContent = {
  version: 'Notebook/1.0'
  items: [
    textItem('title', '# HotDice telemetry\nUsage, diagnostics and performance, from the saved queries in `docs/telemetry/queries`. Each tile\'s query can be opened in Logs from its menu.')
    {
      type: 9
      name: 'parameters'
      content: {
        version: 'KqlParameterItem/1.0'
        style: 'pills'
        queryType: 0
        resourceType: 'microsoft.insights/components'
        parameters: [
          {
            id: guid('hotdice-telemetry-workbook', 'parameter', 'TimeRange')
            version: 'KqlParameterItem/1.0'
            name: 'TimeRange'
            label: 'Time range'
            type: 4
            isRequired: true
            value: { durationMs: 86400000 }
            typeSettings: {
              selectableValues: [
                { durationMs: 3600000 }
                { durationMs: 14400000 }
                { durationMs: 86400000 }
                { durationMs: 259200000 }
                { durationMs: 604800000 }
                { durationMs: 2592000000 }
              ]
              allowCustom: true
            }
          }
          {
            // Hidden: holds the selected tab, and defaults it so the workbook opens on Usage.
            id: guid('hotdice-telemetry-workbook', 'parameter', 'selectedTab')
            version: 'KqlParameterItem/1.0'
            name: 'selectedTab'
            type: 1
            isHiddenWhenLocked: true
            value: 'usage'
          }
        ]
      }
    }
    {
      type: 11
      name: 'tabs'
      content: {
        version: 'LinkItem/1.0'
        style: 'tabs'
        links: [
          tabLink('usage', 'Usage')
          tabLink('diagnostics', 'Diagnostics')
          tabLink('performance', 'Performance')
        ]
      }
    }
    tabGroup('usage', usageItems)
    tabGroup('diagnostics', diagnosticsItems)
    tabGroup('performance', performanceItems)
  ]
  fallbackResourceIds: [ applicationInsightsResourceId ]
}

// A workbook's resource name must be a GUID; derive a stable one so redeploys update in place.
resource workbook 'Microsoft.Insights/workbooks@2023-06-01' = {
  name: guid(resourceGroup().id, 'hotdice-telemetry-workbook')
  location: location
  kind: 'shared'
  properties: {
    displayName: displayName
    category: 'workbook'
    sourceId: applicationInsightsResourceId
    serializedData: string(workbookContent)
    version: '1.0'
  }
}

@description('Resource ID of the telemetry workbook.')
output resourceId string = workbook.id
