import { spawnSync } from 'node:child_process'
import { P, problemMessage } from '../test-5/lib.mjs'

export * from '../test-5/lib.mjs'

export const PROMETHEUS = process.env.PROMETHEUS ?? 'http://localhost:9090'
export const ALERTMANAGER = process.env.ALERTMANAGER ?? 'http://localhost:9093'
export const GRAFANA = process.env.GRAFANA ?? 'http://localhost:3000'
export const MAILPIT = process.env.MAILPIT ?? 'http://localhost:8025/api/v1'

export const OUR_SERVICES = ['nginx', 'api-1', 'api-2', 'api-3', 'inventory-service', 'worker-1', 'worker-2', 'worker-3']

export const getJson = async (url, init) => {
  const res = await fetch(url, init)
  if (!res.ok) {
    const body = await res.json().catch(() => null)
    throw new Error(`${url} -> ${res.status}: ${problemMessage(body)}`)
  }
  return res.json()
}

export const promQuery = async query =>
  (await getJson(`${PROMETHEUS}/api/v1/query?query=${encodeURIComponent(query)}`)).data.result

export const promAlerts = async () => (await getJson(`${PROMETHEUS}/api/v1/alerts`)).data.alerts

export const lokiQuery = async (query, minutes = 15) => {
  const end = Date.now() * 1e6
  const start = end - minutes * 60 * 1e9
  const url = `${GRAFANA}/api/datasources/proxy/uid/loki/loki/api/v1/query_range?limit=5000&direction=forward`
    + `&start=${start}&end=${end}&query=${encodeURIComponent(query)}`
  return (await getJson(url, { headers: { Authorization: `Basic ${Buffer.from('admin:admin').toString('base64')}` } })).data.result
}

export const mailsTo = async (address, after) => {
  const { messages } = await getJson(`${MAILPIT}/search?limit=200&query=${encodeURIComponent(`to:${address}`)}`)
  return messages.filter(m => !after || new Date(m.Created) >= after)
}

export const container = service => `${P}-${service}-1`

export const logLines = (service, since) => {
  const args = ['logs', ...(since ? ['--since', since.toISOString()] : []), container(service)]
  const out = spawnSync('docker', args, { encoding: 'utf8', maxBuffer: 512 * 1024 * 1024 })
  return `${out.stdout ?? ''}${out.stderr ?? ''}`.split('\n').filter(line => line.trim())
}

export const parseJson = line => {
  try {
    const value = JSON.parse(line)
    return value && typeof value === 'object' && !Array.isArray(value) ? value : null
  } catch {
    return null
  }
}

export const docker = (...args) => spawnSync('docker', args, { encoding: 'utf8' })

export const elapsed = started => `+${((Date.now() - started) / 1000).toFixed(0).padStart(3)} s`
