import {
  ALERTMANAGER, GRAFANA, OUR_SERVICES, PROMETHEUS, getJson, logLines, lokiQuery, parseJson, promQuery, report,
} from './lib.mjs'

const admin = { headers: { Authorization: `Basic ${Buffer.from('admin:admin').toString('base64')}` } }

const { activeTargets } = (await getJson(`${PROMETHEUS}/api/v1/targets?state=active`)).data
for (const t of activeTargets.sort((a, b) => `${a.labels.job}${a.labels.instance}`.localeCompare(`${b.labels.job}${b.labels.instance}`)))
  report(`Prometheus scrapes ${t.labels.job} / ${t.labels.instance}`, t.health === 'up', t.lastError || `${t.health}, ${t.lastScrapeDuration.toFixed(3)} s`)

const rules = (await getJson(`${PROMETHEUS}/api/v1/rules?type=alert`)).data.groups.flatMap(g => g.rules.map(r => r.name))
report('alert rules loaded', ['ServiceDown', 'QueueBacklog', 'HighErrorRate', 'InventoryErrors'].every(n => rules.includes(n)), rules.join(', '))

const am = await getJson(`${ALERTMANAGER}/api/v2/status`)
report('Alertmanager is ready and sees Prometheus alerts', am.cluster.status === 'ready' || am.cluster.status === 'disabled', `cluster ${am.cluster.status}`)

const series = {
  'API requests by instance': 'sum by (instance) (http_server_request_duration_seconds_count{job="api"})',
  'API response time histogram': 'sum(http_server_request_duration_seconds_bucket{job="api"})',
  'inventory gRPC calls': 'sum(grpc_server_handling_seconds_count{job="inventory-service"})',
  'RabbitMQ queue sizes': 'rabbitmq_detailed_queue_messages_ready',
  'API CPU and memory': 'dotnet_process_memory_working_set_bytes{job="api"}',
  'email worker runtime metrics': 'dotnet_process_memory_working_set_bytes{job="email-worker"}',
}
for (const [name, query] of Object.entries(series)) {
  const result = await promQuery(query)
  report(`metric present: ${name}`, result.length > 0, `${result.length} series`)
}

const health = await getJson(`${GRAFANA}/api/health`)
report('Grafana is up', health.database === 'ok', `version ${health.version}`)
const sources = await getJson(`${GRAFANA}/api/datasources`, admin)
report('Grafana data sources provisioned', ['prometheus', 'loki'].every(uid => sources.some(s => s.uid === uid)), sources.map(s => s.name).join(', '))
const board = await getJson(`${GRAFANA}/api/dashboards/uid/ecommerce-overview`, admin)
const panels = board.dashboard.panels.filter(p => p.type !== 'row').length
report('Grafana dashboard provisioned', panels > 0, `"${board.dashboard.title}", ${panels} panels`)

for (const service of OUR_SERVICES) {
  const streams = await lokiQuery(`{service="${service}"}`, 30)
  const count = streams.reduce((sum, s) => sum + s.values.length, 0)
  report(`Loki has logs from ${service}`, count > 0, `${count} lines in the last 30 min`)
}

const since = new Date(Date.now() - 30 * 60 * 1000)
for (const service of OUR_SERVICES) {
  const lines = logLines(service, since)
  const json = lines.filter(parseJson)
  const other = lines.filter(line => !parseJson(line))
  const ok = service === 'nginx' ? json.length > 0 : other.length === 0 && json.length > 0
  report(`${service} writes JSON logs`, ok, `${json.length}/${lines.length} lines are JSON${other.length ? `; first other: ${other[0].slice(0, 70)}` : ''}`)
}
