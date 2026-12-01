import { timingSafeEqual, createHash } from 'node:crypto'
import express, { type ErrorRequestHandler, type RequestHandler } from 'express'
import swaggerUi from 'swagger-ui-express'
import { config } from '../config.js'
import { whatsapp } from '../baileys/client.js'
import { logger } from '../utils/logger.js'
import { messageRouter } from './routes/message.routes.js'
import { openApiSpec } from './openapi.js'

const log = logger.child({ module: 'http' })

/** Compares digests so the comparison is constant-time regardless of input length. */
function safeEqual(a: string, b: string): boolean {
    const digest = (s: string) => createHash('sha256').update(s).digest()
    return timingSafeEqual(digest(a), digest(b))
}

const requireApiKey: RequestHandler = (req, res, next) => {
    const header = req.get('authorization') ?? ''
    const [scheme, token] = header.split(' ')
    if (scheme?.toLowerCase() !== 'bearer' || !token || !safeEqual(token, config.botApiKey)) {
        res.status(401).json({ success: false, error: 'Unauthorized' })
        return
    }
    next()
}

const errorHandler: ErrorRequestHandler = (err, _req, res, _next) => {
    // Malformed JSON bodies from express.json()
    if (err?.type === 'entity.parse.failed') {
        res.status(400).json({ success: false, error: 'Invalid JSON body' })
        return
    }
    if (err?.type === 'entity.too.large') {
        res.status(413).json({ success: false, error: 'Request body too large' })
        return
    }
    log.error({ err }, 'Unhandled API error')
    res.status(500).json({ success: false, error: 'Internal server error' })
}

export function createServer() {
    const app = express()
    app.disable('x-powered-by')
    app.use((req, res, next) => {
        const start = Date.now()
        res.on('finish', () => {
            const entry = { method: req.method, path: req.originalUrl, status: res.statusCode, ms: Date.now() - start }
            // Health probes (Docker, the root launcher) arrive every few seconds: keep them out of the info log.
            if (req.path === '/health') log.debug(entry, 'request')
            else log.info(entry, 'request')
        })
        next()
    })
    app.use(express.json({ limit: '100kb' }))

    // Unauthenticated so Docker / orchestrators can probe it. Returns 503 until WhatsApp is connected.
    app.get('/health', (_req, res) => {
        const ready = whatsapp.isReady()
        res.status(ready ? 200 : 503).json({ status: ready ? 'ok' : 'degraded', whatsapp: whatsapp.connectionState })
    })

    // Interactive API docs ("Try it out" in the browser). The page itself is public; the
    // endpoints it calls still require the API key.
    app.get('/openapi.json', (_req, res) => res.json(openApiSpec))
    app.use('/docs', swaggerUi.serve, swaggerUi.setup(openApiSpec, { swaggerOptions: { persistAuthorization: true } }))

    app.use('/api/messages', requireApiKey, messageRouter)

    app.use((_req, res) => {
        res.status(404).json({ success: false, error: 'Not found' })
    })
    app.use(errorHandler)

    return app
}
