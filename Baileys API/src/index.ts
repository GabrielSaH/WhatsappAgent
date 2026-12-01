import { config } from './config.js'
import { logger } from './utils/logger.js'
import { whatsapp } from './baileys/client.js'
import { createServer } from './api/server.js'

async function main() {
    const app = createServer()
    const server = app.listen(config.port, () => {
        logger.info({ port: config.port }, 'HTTP API listening')
    })

    await whatsapp.start()

    let shuttingDown = false
    const shutdown = async (signal: string) => {
        if (shuttingDown) return
        shuttingDown = true
        logger.info({ signal }, 'Shutting down')
        server.close()
        await whatsapp.stop()
        // Give pino a moment to flush, then exit even if sockets are lingering.
        setTimeout(() => process.exit(0), 500).unref()
    }
    process.on('SIGTERM', () => void shutdown('SIGTERM'))
    process.on('SIGINT', () => void shutdown('SIGINT'))
}

// Last-resort guards: a stray rejection inside Baileys must not take the gateway down.
process.on('unhandledRejection', (reason) => {
    logger.error({ err: reason }, 'Unhandled promise rejection')
})
process.on('uncaughtException', (err) => {
    logger.fatal({ err }, 'Uncaught exception')
    process.exit(1)
})

main().catch((err) => {
    logger.fatal({ err }, 'Failed to start')
    process.exit(1)
})
