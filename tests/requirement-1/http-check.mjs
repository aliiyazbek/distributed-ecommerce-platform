import assert from 'node:assert/strict'
import { createHmac, randomUUID } from 'node:crypto'
import { setTimeout as wait } from 'node:timers/promises'

const API = process.env.API ?? 'http://localhost:5169'
// Prefer real login tokens. Synthetic tokens are opt-in for a local Development API only.
const sign = (role, changes = {}) => {
  assert.equal(process.env.DEV_SIGN_TOKENS, '1', 'Set ADMIN_TOKEN and CUSTOMER_TOKEN, or opt into DEV_SIGN_TOKENS=1 for a local Development API.')
  const part = value => Buffer.from(JSON.stringify(value)).toString('base64url')
  const payload = `${part({ alg: 'HS256', typ: 'JWT' })}.${part({
    sub: randomUUID(), email: 'requirement1@test.local', role,
    iss: process.env.JWT_ISSUER ?? 'ecommerce-api', aud: process.env.JWT_AUDIENCE ?? 'ecommerce-clients',
    nbf: Math.floor(Date.now() / 1000) - 5, exp: Math.floor(Date.now() / 1000) + 600,
    ...changes,
  })}`
  const key = process.env.JWT_KEY ?? 'super_secret_key_that_must_be_at_least_32_characters_long_for_hs256!'
  return `${payload}.${createHmac('sha256', key).update(payload).digest('base64url')}`
}
const admin = process.env.ADMIN_TOKEN ?? sign('Admin')
const customer = process.env.CUSTOMER_TOKEN ?? sign('Customer')
let checks = 0
async function send(path, { token, json, form, method = json || form ? 'POST' : 'GET' } = {}) {
  return fetch(`${API}${path}`, {
    method, headers: {
      'X-Correlation-ID': 'requirement-1-http',
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
      ...(json ? { 'Content-Type': 'application/json' } : {}),
    }, body: form ?? (json && JSON.stringify(json)),
  })
}
async function problem(path, options, expected) {
  const response = await send(path, options)
  const text = await response.text()
  assert.equal(response.status, expected, `${path.split('?')[0]}: ${text}`)
  assert.match(response.headers.get('content-type') ?? '', /^application\/problem\+json/)
  const body = JSON.parse(text)
  for (const key of ['type', 'title', 'detail', 'instance', 'correlationId']) assert.ok(body[key], `${path.split('?')[0]}: missing ${key}`)
  assert.equal(body.status, expected)
  assert.equal(body.instance, path.split('?')[0])
  assert.equal(body.correlationId, response.headers.get('x-correlation-id'))
  for (const [header, value] of Object.entries({
    'x-content-type-options': 'nosniff', 'x-frame-options': 'DENY', 'referrer-policy': 'no-referrer',
    'permissions-policy': 'camera=(), microphone=(), geolocation=()',
  })) assert.equal(response.headers.get(header), value, header)
  assert.ok(response.headers.get('x-instance-id'))
  if (expected === 429) assert.ok(Number(response.headers.get('retry-after')) > 0)
  console.log(`PASS ${expected} ${options?.method ?? (options?.json || options?.form ? 'POST' : 'GET')} ${path.split('?')[0]}`)
  checks++
  return body
}

await problem('/api/v1/products', {}, 401)
if (process.env.DEV_SIGN_TOKENS === '1') {
  for (const changes of [{ iss: 'wrong-issuer' }, { aud: 'wrong-audience' }, { exp: 1 }, { sub: 'malformed' }])
    await problem('/api/v1/products', { token: sign('Customer', changes) }, 401)
}
await problem('/api/v1/notifications/send', { method: 'POST' }, 401)
await problem('/api/v1/notifications/send', { method: 'POST', token: customer }, 403)
await problem('/api/v1/products', { method: 'POST', token: customer }, 403)
await problem(`/api/v1/products/${randomUUID()}`, { method: 'PUT', token: customer }, 403)
await problem('/api/v1/orders', { token: admin, json: { items: [] } }, 403)
await problem(`/api/v1/orders/${randomUUID()}/status`, { method: 'PATCH', token: customer, json: { status: 'Approved' } }, 403)
await problem('/api/v1/orders', { token: customer, json: { items: [] } }, 400)
await problem('/api/v1/orders?page=0', { token: customer }, 400)
await problem('/api/v1/products?pageSize=101', { token: customer }, 400)
await problem('/api/v1/notifications/send', { token: admin, form: new FormData() }, 400)
await problem('/api/v1/products?access_token=' + encodeURIComponent(customer), {}, 401)
await problem('/hubs/orders/negotiate?negotiateVersion=1', { method: 'POST', token: admin }, 403)
const negotiate = await send('/hubs/orders/negotiate?negotiateVersion=1&access_token=' + encodeURIComponent(customer), { method: 'POST' })
assert.equal(negotiate.status, 200, 'SignalR query-token authentication')
console.log('PASS SignalR query-token authentication')
checks++

for (const [filename, content] of [['spoof.png', '<html>bad</html>'], ['bad.svg', '<svg/>'], ['big.png', new Uint8Array(5 * 1024 * 1024 + 1)]]) {
  const form = new FormData()
  for (const [key, value] of Object.entries({ Name: 'Security check', Description: 'Rejected upload', Price: '1', Category: 'Home', AvailableQuantity: '1' })) form.set(key, value)
  form.set('Image', new Blob([content], { type: 'image/png' }), filename)
  await problem('/api/v1/products', { token: admin, form }, 400)
}
// The legacy product route must have identical authorization and validation.
await problem('/api/v1/products/CreateProduct', { token: admin, form: new FormData() }, 400)
await problem('/not-an-endpoint', { token: customer }, 404)

const swagger = await send('/swagger/v1/swagger.json')
if (swagger.ok) {
  const document = await swagger.json()
  assert.ok(document.paths['/api/v1/users/login'])
  assert.ok(document.paths['/api/v1/products'])
  assert.ok(!Object.keys(document.paths).some(path => path.includes('{version}')))
  console.log('PASS versioned OpenAPI paths without authentication')
  checks++
} else console.log('SKIP Swagger: available only in Development')

const list = await send('/api/v1/orders?pageSize=100', { token: admin })
assert.equal(list.status, 200, 'Order fixtures require a migrated database')
const orders = (await list.json()).items
const identity = JSON.parse(Buffer.from(customer.split('.')[1], 'base64url')).sub
const otherOrder = orders.find(order => order.userId !== identity)
const orderId = process.env.OTHER_ORDER_ID ?? otherOrder?.id
if (orderId) {
  await problem(`/api/v1/orders/${orderId}`, { token: customer }, 403)
  assert.equal((await send(`/api/v1/orders/${orderId}`, { token: admin })).status, 200)
  console.log('PASS Admin can read another customer order')
  checks++
} else console.log('SKIP HTTP BOLA: no other-customer order fixture (covered by the C# checks)')

// Canonical and legacy login/register share one Redis counter across instances.
await wait(11000)
const routes = ['/api/v1/users/login', '/api/users/register', '/api/v1/users/register', '/api/users/login', '/api/v1.0/users/login', '/api/users/register']
for (let i = 0; i < routes.length; i++) await problem(routes[i], { json: {} }, i < 5 ? 400 : 429)
console.log(`${checks} HTTP checks passed.`)
