import { randomBytes } from 'node:crypto'
import { API, GRAFANA, OUR_SERVICES, login, logLines, lokiQuery, mailsTo, parseJson, psql, report, wait } from './lib.mjs'

const id = process.argv[2] ?? `order-trace-${randomBytes(4).toString('hex')}`
const started = new Date(Date.now() - 2000)

const customer = await login('rt.customer@test.local')
const [productId] = psql(`SELECT p."Id" FROM products."Products" p JOIN inventory.stock s ON s.product_id = p."Id"
                          WHERE s.available_quantity > 5 ORDER BY p."Name" LIMIT 1`).split('\n')

const res = await fetch(`${API}/api/v1/orders`, {
  method: 'POST',
  headers: { Authorization: `Bearer ${customer.token}`, 'Content-Type': 'application/json', 'X-Correlation-ID': id },
  body: JSON.stringify({ items: [{ productId, quantity: 1 }] }),
})
const order = await res.json()
const orderNumber = String(order.id ?? '').replace(/-/g, '').slice(0, 8).toUpperCase()
console.log(`POST /api/v1/orders -> ${res.status}, order ${order.id}, X-Correlation-ID: ${res.headers.get('x-correlation-id')}\n`)

let email
for (let i = 0; i < 30 && !email; i++) {
  await wait(1000)
  email = (await mailsTo('rt.customer@test.local', started)).find(m => m.Subject.includes(orderNumber))
}
await wait(3000)

const events = OUR_SERVICES.flatMap(service => logLines(service, started)
  .map(parseJson)
  .filter(entry => entry?.correlationId === id)
  .map(entry => ({ ...entry, container: service })))
  .sort((a, b) => a.timestamp.localeCompare(b.timestamp))

const t0 = events.length ? Date.parse(events[0].timestamp) : 0
console.log('timeline of this one request (docker logs, filtered by correlationId):')
for (const e of events)
  console.log(`  +${String(Date.parse(e.timestamp) - t0).padStart(5)} ms  ${e.container.padEnd(18)} ${e.level.padEnd(5)} ${e.message}`)
console.log()

const has = (name, text) => events.some(e => e.container.startsWith(name) && e.message.includes(text))
report('response carries the same X-Correlation-ID', res.headers.get('x-correlation-id') === id, id)
report('order created', res.status === 201, `status ${res.status}`)
report('nginx logged the request with this id', has('nginx', 'POST /api/v1/orders'))
report('API logged the request with this id', has('api-', 'HTTP POST /api/v1/orders responded 201'))
report('inventory-service (Node, gRPC) logged ReserveItems with this id', has('inventory-service', 'ReserveItems handled'))
report('outbox published order.created with this id', has('api-', 'Published order.created'))
report('email worker received the message with this id', has('worker-', 'Received message'))
report('email worker sent the email with this id', has('worker-', 'Confirmation email for order'))
report('real-time consumer pushed the event with this id', has('api-', 'Pushed order.created'))
report('the email reached Mailpit', Boolean(email), email?.Subject ?? '')

const streams = await lokiQuery(`{service=~".+"} |= "${id}"`)
const perService = Object.fromEntries(streams.map(s => [s.stream.service, s.values.length]))
const services = Object.keys(perService).sort()
report('Loki (Grafana) finds the same journey', ['api', 'inventory', 'nginx', 'worker'].every(s => services.some(n => n.startsWith(s))), JSON.stringify(perService))

console.log(`\nGrafana: ${GRAFANA}/d/ecommerce-overview/e-commerce-overview?var-correlation_id=${id}`)
