import {
  ALERTMANAGER, API, container, docker, elapsed, getJson, login, mailsTo, promAlerts, promQuery, psql, report, wait,
} from './lib.mjs'

const [scenario = 'down', arg] = process.argv.slice(2)
const OPS = 'ops@ecommerce.local'
const started = Date.now()
const startedAt = new Date(started - 1000)
const log = text => console.log(`${elapsed(started)}  ${text}`)

const stop = (...services) => { for (const s of services) docker('stop', container(s)); log(`stopped ${services.join(', ')}`) }
const start = (...services) => { for (const s of services) docker('start', container(s)); log(`started ${services.join(', ')}`) }

async function until(what, check, seconds) {
  for (let i = 0; i < seconds; i++) {
    const value = await check().catch(() => null)
    if (value) return value
    await wait(1000)
  }
  log(`gave up waiting for ${what}`)
  return null
}

async function watchAlert(name, match = () => true, part = '') {
  const find = state => async () => (await promAlerts()).find(a => a.labels.alertname === name && a.state === state && match(a.labels))
  const pending = await until(`${name} pending`, find('pending'), 120)
  if (pending) log(`Prometheus: ${name} is PENDING (condition true, waiting for "for: 30s")`)
  const firing = await until(`${name} firing`, find('firing'), 120)
  if (firing) log(`Prometheus: ${name} is FIRING: ${firing.annotations.summary}`)
  const routed = await until('Alertmanager', async () =>
    (await getJson(`${ALERTMANAGER}/api/v2/alerts?active=true`)).find(a => a.labels.alertname === name && match(a.labels)), 60)
  if (routed) log(`Alertmanager received ${name} and routed it to ${routed.receivers.map(r => r.name).join(', ')}`)
  const mail = await until('the FIRING email', async () =>
    (await mailsTo(OPS, startedAt)).find(m => m.Subject.includes('FIRING') && m.Subject.includes(`${name} ${part}`.trim())), 90)
  if (mail) log(`email to ${OPS}: "${mail.Subject}"`)
  return { firing, mail }
}

async function watchResolved(name, part = '') {
  const after = new Date()
  const mail = await until('the RESOLVED email', async () =>
    (await mailsTo(OPS, after)).find(m => m.Subject.includes('RESOLVED') && m.Subject.includes(`${name} ${part}`.trim())), 180)
  if (mail) log(`email to ${OPS}: "${mail.Subject}"`)
  return mail
}

function traffic(token, products, orderShare) {
  const counts = {}
  let running = true
  const one = async () => {
    const order = Math.random() < orderShare
    const res = await fetch(order ? `${API}/api/v1/orders` : `${API}/api/v1/products?page=1&pageSize=10`, order
      ? { method: 'POST', headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
          body: JSON.stringify({ items: [{ productId: products[Math.floor(Math.random() * products.length)], quantity: 1 }] }) }
      : { headers: { Authorization: `Bearer ${token}` } }).catch(() => ({ status: 0 }))
    const key = `${order ? 'POST orders' : 'GET products'} ${res.status}`
    counts[key] = (counts[key] ?? 0) + 1
  }
  const loop = (async () => { while (running) { one(); await wait(100) } })()
  return { counts, stop: async () => { running = false; await loop } }
}

if (scenario === 'down') {
  const service = arg ?? 'worker-2'
  stop(service)
  const { firing, mail } = await watchAlert('ServiceDown', l => l.instance === service, service)
  start(service)
  const resolved = await watchResolved('ServiceDown', service)
  report(`ServiceDown fired for ${service}`, Boolean(firing))
  report('the alert email arrived', Boolean(mail), mail?.Subject ?? '')
  report('the RESOLVED email arrived after the restart', Boolean(resolved), resolved?.Subject ?? '')
}

if (scenario === 'backlog') {
  const n = Number(arg ?? 30)
  const workers = ['worker-1', 'worker-2', 'worker-3']
  stop(...workers)
  const { token } = await login('rt.customer@test.local')
  const products = psql(`SELECT p."Id" FROM products."Products" p JOIN inventory.stock s ON s.product_id = p."Id"
                         WHERE s.available_quantity > 10`).split('\n')
  const statuses = await Promise.all(Array.from({ length: n }, (_, i) => fetch(`${API}/api/v1/orders`, {
    method: 'POST', headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
    body: JSON.stringify({ items: [{ productId: products[i % products.length], quantity: 1 }] }),
  }).then(r => r.status)))
  log(`created ${statuses.filter(s => s === 201).length}/${n} orders while no worker is running`)
  const { firing, mail } = await watchAlert('QueueBacklog', l => l.queue === 'email.order-created', 'email.order-created')
  start(...workers)
  const drained = await until('the queue to drain', async () =>
    Number((await promQuery('sum(rabbitmq_detailed_queue_messages_ready{queue="email.order-created"})'))[0]?.value[1]) === 0, 60)
  if (drained) log('email.order-created is empty again')
  const resolved = await watchResolved('QueueBacklog', 'email.order-created')
  report('QueueBacklog fired', Boolean(firing), firing?.annotations.summary ?? '')
  report('the alert email arrived', Boolean(mail), mail?.Subject ?? '')
  report('the workers drained the queue after the restart', Boolean(drained))
  report('the RESOLVED email arrived', Boolean(resolved), resolved?.Subject ?? '')
}

if (scenario === 'errors') {
  const { token } = await login('rt.customer@test.local')
  const products = psql(`SELECT p."Id" FROM products."Products" p JOIN inventory.stock s ON s.product_id = p."Id"
                         WHERE s.available_quantity > 10`).split('\n')
  const load = traffic(token, products, Number(arg ?? 0.2))
  log('traffic started: 10 requests/s through Nginx (GET products, POST orders)')
  await wait(15000)
  stop('postgres')
  const { firing, mail } = await watchAlert('HighErrorRate')
  start('postgres')
  await until('the database', async () => docker('exec', container('postgres'), 'pg_isready', '-q').status === 0, 60)
  log('database is back')
  const resolved = await watchResolved('HighErrorRate')
  await load.stop()
  console.log('\nresponses during the run:', load.counts)
  const inventory = (await mailsTo(OPS, startedAt)).filter(m => m.Subject.includes('InventoryErrors')).map(m => m.Subject)
  report('HighErrorRate fired', Boolean(firing), firing?.annotations.summary ?? '')
  report('the alert email arrived', Boolean(mail), mail?.Subject ?? '')
  report('the RESOLVED email arrived after the database came back', Boolean(resolved), resolved?.Subject ?? '')
  if (inventory.length) console.log('also emailed:', inventory)
}
