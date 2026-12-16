import { randomBytes } from 'node:crypto'
import { API, OUR_SERVICES, PASS, listen, logLines, login, negotiate, parseJson, register, report, wait } from './lib.mjs'

const started = new Date(Date.now() - 2000)
const email = `secrets.${randomBytes(3).toString('hex')}@test.local`
const wrongPassword = `Wrong-${randomBytes(4).toString('hex')}`
const typedSecret = `Hunter2-${randomBytes(4).toString('hex')}`

const registered = await register(email)
const { token } = await login(email)
const failed = await fetch(`${API}/api/v1/users/login`, {
  method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ email, password: wrongPassword }),
})
const orders = await fetch(`${API}/api/v1/orders?page=1&pageSize=5`, { headers: { Authorization: `Bearer ${token}` } })
const tampered = await fetch(`${API}/api/v1/orders`, { headers: { Authorization: `Bearer ${token.slice(0, -4)}AAAA` } })
const negotiated = await negotiate('orders', token)
const hub = await listen('orders', token)
hub.close()
const search = await fetch(`${API}/api/v1/products?page=1&pageSize=5&category=${encodeURIComponent(`password=${typedSecret}`)}`,
  { headers: { Authorization: `Bearer ${token}` } })
await wait(3000)

console.log(`register ${registered.status}, login ${token ? 'ok' : 'failed'}, wrong password ${failed.status}, orders ${orders.status}, `
  + `tampered token ${tampered.status}, SignalR negotiate ${negotiated}, products search ${search.status}\n`)

const lines = OUR_SERVICES.flatMap(service => logLines(service, started).map(line => ({ service, line })))
const count = text => lines.filter(l => l.line.includes(text)).length

const secrets = {
  'the account password': PASS,
  'the wrong password typed at login': wrongPassword,
  'the JWT itself': token,
  'any JWT (starts with eyJhbGciOi)': 'eyJhbGciOi',
  'the signature part of the JWT': token.split('.')[2],
  'the database password': 'ecommerce_password',
  'the replication password': 'replicator_password',
  'the secret typed into a search field': typedSecret,
}
for (const [name, value] of Object.entries(secrets))
  report(`logs never contain ${name}`, count(value) === 0, `${count(value)} matches in ${lines.length} lines`)

const entries = lines.map(l => ({ ...parseJson(l.line), container: l.service }))
const find = (name, text) => entries.find(e => e.container.startsWith(name) && e.message?.includes(text))
const masked = find('api-', 'Fetching products (Category: password=***')
report('the typed secret was masked, not dropped', Boolean(masked), masked?.message ?? '')
report('the login with the right password is logged without it', Boolean(find('api-', 'HTTP POST /api/v1/users/login responded 200')))
report('the wrong-password login is logged without it', Boolean(find('api-', 'HTTP POST /api/v1/users/login responded 401')))
const hubLine = find('nginx', '/hubs/orders')
report('nginx logs the hub path without ?access_token=', Boolean(hubLine) && !hubLine.path.includes('?'), hubLine ? `path: ${hubLine.path}` : '')
