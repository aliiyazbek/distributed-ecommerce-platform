import http from 'k6/http'
import { Counter } from 'k6/metrics'

const BASE = __ENV.BASE || 'http://nginx'
const RATE = Number(__ENV.RATE || 30)
const SECONDS = Number(__ENV.SECONDS || 180)
const ORDER_SHARE = Number(__ENV.ORDER_SHARE || 0.05)
const failed = new Counter('failed_requests')

export const options = {
  scenarios: {
    load: { executor: 'constant-arrival-rate', rate: RATE, timeUnit: '1s', duration: `${SECONDS}s`, preAllocatedVUs: 50, maxVUs: 300 },
  },
  summaryTrendStats: ['avg', 'p(95)', 'p(99)', 'max'],
}

export function setup() {
  const login = http.post(`${BASE}/api/v1/users/login`, JSON.stringify({ email: 'rt.customer@test.local', password: 'RtTest123' }),
    { headers: { 'Content-Type': 'application/json' } })
  const token = login.json('token')
  const products = http.get(`${BASE}/api/v1/products?page=1&pageSize=50`, { headers: { Authorization: `Bearer ${token}` } })
  return { token, productIds: (products.json('items') || []).filter(p => p.availableQuantity > 20).map(p => p.id) }
}

export default function (data) {
  const auth = { Authorization: `Bearer ${data.token}` }
  const roll = Math.random()
  let res
  if (roll < ORDER_SHARE && data.productIds.length) {
    const productId = data.productIds[Math.floor(Math.random() * data.productIds.length)]
    res = http.post(`${BASE}/api/v1/orders`, JSON.stringify({ items: [{ productId, quantity: 1 }] }),
      { headers: { ...auth, 'Content-Type': 'application/json' }, tags: { name: 'POST /orders' } })
  } else if (roll < 0.25) {
    res = http.get(`${BASE}/api/v1/orders?page=1&pageSize=20`, { headers: auth, tags: { name: 'GET /orders' } })
  } else {
    res = http.get(`${BASE}/api/v1/products?page=1&pageSize=10`, { headers: auth, tags: { name: 'GET /products' } })
  }
  if (res.status < 200 || res.status >= 300) failed.add(1)
}
