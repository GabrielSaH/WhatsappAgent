#!/usr/bin/env node
/**
 * Mock of the financial DB API: serves the snapshot contract the FinanceAgent API requests,
 * so the "with user data" flow works before the real DB API exists. No dependencies.
 *
 *   GET /users/{phone}/financial-snapshot      (the agent's default request)
 *   GET /financial-snapshot?phone={phone}      (alternative, if FINANCIAL_DATA_PATH uses a query string)
 *   GET /health
 *
 * {phone} is digits only with country code, e.g. 5547999999999. Data comes from users.json:
 * an entry keyed by that phone, otherwise the "default" entry (remove it to get 404 for unknown numbers).
 *
 * Env: MOCK_DB_PORT (default 8080), MOCK_DB_API_KEY (optional: then required as X-Api-Key or Bearer token).
 * Contract: "Agent API/docs/INTEGRATION_CONTRACTS.md", section 3.
 */
import { createServer } from 'node:http'
import { readFileSync } from 'node:fs'
import { timingSafeEqual, createHash } from 'node:crypto'

const port = Number(process.env.MOCK_DB_PORT || 8080)
const apiKey = process.env.MOCK_DB_API_KEY?.trim() || ''
const dataFile = new URL('./users.json', import.meta.url)

/** Re-read on every request, so edits to users.json apply without a restart. */
function loadUsers() {
    return JSON.parse(readFileSync(dataFile, 'utf8'))
}

function authorized(req) {
    if (!apiKey) return true
    const bearer = /^Bearer\s+(.+)$/i.exec(req.headers.authorization ?? '')?.[1]
    const provided = String(req.headers['x-api-key'] ?? bearer ?? '')
    const digest = (s) => createHash('sha256').update(s).digest()
    return timingSafeEqual(digest(provided), digest(apiKey))
}

/** Fills the fields that depend on "now", so the snapshot always looks current. */
function buildSnapshot(template, phone) {
    const now = new Date()
    const firstOfMonth = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), 1)).toISOString().slice(0, 10)
    const snapshot = structuredClone(template)
    snapshot.userId = phone
    snapshot.asOf = now.toISOString()
    if (snapshot.currentMonth && !snapshot.currentMonth.month) snapshot.currentMonth.month = firstOfMonth
    if (snapshot.market && !snapshot.market.asOf) snapshot.market.asOf = now.toISOString().slice(0, 10)
    return snapshot
}

function send(res, status, body) {
    res.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8' })
    res.end(body === undefined ? '' : JSON.stringify(body))
}

const server = createServer((req, res) => {
    const url = new URL(req.url ?? '/', 'http://localhost')
    res.on('finish', () => console.log(`${req.method} ${url.pathname}${url.search} -> ${res.statusCode}`))

    if (req.method !== 'GET') return send(res, 405, { error: 'Method not allowed' })
    if (url.pathname === '/health') return send(res, 200, { status: 'ok' })
    if (!authorized(req)) return send(res, 401, { error: 'Unauthorized' })

    const phone =
        /^\/users\/([^/]+)\/financial-snapshot\/?$/.exec(url.pathname)?.[1] ??
        (url.pathname.replace(/\/$/, '') === '/financial-snapshot' ? url.searchParams.get('phone') : null)
    if (phone === null) return send(res, 404, { error: 'Not found' })

    const digits = decodeURIComponent(phone)
    if (!/^\d{8,15}$/.test(digits)) return send(res, 400, { error: 'phone must be 8-15 digits with country code' })

    let users
    try {
        users = loadUsers()
    } catch (err) {
        console.error(`Cannot read users.json: ${err.message}`)
        return send(res, 500, { error: 'Invalid users.json' })
    }
    const template = users[digits] ?? users.default
    if (!template) return send(res, 404, { error: `No financial data for ${digits}` })
    return send(res, 200, buildSnapshot(template, digits))
})

server.listen(port, () => {
    console.log(`Mock financial DB API on http://localhost:${port}  (GET /users/{phone}/financial-snapshot)`)
})
for (const signal of ['SIGINT', 'SIGTERM']) process.on(signal, () => server.close(() => process.exit(0)))
